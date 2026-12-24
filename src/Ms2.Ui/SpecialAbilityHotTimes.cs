using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CGameRule's special ability hot time sums (commonfiles/gamerule.cpp:782-812, :2897-2919), fed by the game event list's
/// GameEventSAHotTime and GameEventPCBangSAHotTime events (commonfiles/gameevent.cpp:653-726): OnStart adds the event's
/// rates under its id (AddHotTimeEvent), vfunc_6 takes them off (RemoveHotTimeEvent), and each change rebuilds the sums
/// (FUN_14047f9d0): a PC bang event's rates into one sum, every other event's into the other. The ids are kept per
/// hot time event here; GameEventManagerCli keeps one map over every event type, so an id another type holds is not added
/// again there (Add, gameeventmanagercli.cpp:211-220).
/// </summary>
public sealed class SpecialAbilityHotTimes
{
    readonly Func<int, bool> perMille;
    readonly AtlUintMap<(bool PcBang, Dictionary<int, int> Rates, string Text, Dictionary<int, (float Rate, float Flat)> Added)> events = new();   // m_38, a CAtlMap: its walks follow the bins
    readonly Dictionary<int, int> normal = new();    // m_b0
    readonly Dictionary<int, int> pcBang = new();    // m_c0
    readonly Dictionary<(bool PcBang, int Type), (float Rate, float Flat)> added = new();   // GMS2: both columns of every ability

    /// <param name="perMille">FUN_14081dcd0 (specialability.cpp:467): whether the special ability's valueType is 2, a rate
    /// the event value gives in units (stored times 1000).</param>
    public SpecialAbilityHotTimes(Func<int, bool> perMille) { this.perMille = perMille ?? (_ => false); }

    /// <summary>The number of hot time events held (CGameRule m_38).</summary>
    public int Count => events.Count;

    /// <summary>A change counter for readers that keep a <see cref="Total"/>: it moves on every rebuild of the sums (an
    /// <see cref="Apply"/> that changed the events, and <see cref="Clear"/>). Not a client field.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// GameEventSAHotTime::vfunc_2 @0x1403bba50 (gameevent.cpp:671-688): the ids (FUN_140274fc0, commonstruct_wc.cpp:189:
    /// the "," tokens, empty ones skipped, each through _wtoi) and the values (ParseFloatList, commonutil.cpp:1676: each
    /// token through _wtof as a float). Counts that differ store nothing; else per id the value times 1000 for a valueType 2
    /// ability (FUN_14081dcd0), else the value, truncated; a repeated id keeps its last value (std::map operator[]).
    /// <para>GMS2 (@0x1402bb170): a list of rates and a list of flat values in place of the one list, and all three must
    /// count the same. The client sums both kinds per ability (@0x140304850); the one number an ability has here takes the
    /// column of its own kind: the rate for a valueType 2 ability, the flat value for any other.</para>
    /// </summary>
    public Dictionary<int, int> Parse(SpecialAbilityHotTimeEvent e)
    {
        var rates = new Dictionary<int, int>();
        var ids = Tokens(e.Ids);
        var values = Tokens(e.Values);
        if (ids.Count != values.Count) return rates;
        var flats = e.Flats == null ? values : Tokens(e.Flats);
        if (ids.Count != flats.Count) return rates;
        for (int i = 0; i < ids.Count; i++)
        {
            int id = Ms2.Ui.Skills.Xml.Atoi(ids[i]);   // _wtoi
            bool rate = perMille(id);
            float v = (float)Ms2.Formats.Text.ArgumentFormat.Atof((rate ? values : flats)[i]);
            rates[id] = rate ? (int)(float)(v * 1000.0f) : (int)v;
        }
        return rates;
    }

    /// <summary>Both columns of a GMS2 event (@0x1402bb170) per ability; empty for a Korean event or lists that do not count the same.</summary>
    static Dictionary<int, (float Rate, float Flat)> ParseAdded(SpecialAbilityHotTimeEvent e)
    {
        var both = new Dictionary<int, (float, float)>();
        if (e.Flats == null) return both;
        List<string> ids = Tokens(e.Ids), rates = Tokens(e.Values), flats = Tokens(e.Flats);
        if (ids.Count != rates.Count || ids.Count != flats.Count) return both;
        for (int i = 0; i < ids.Count; i++)
            both[Ms2.Ui.Skills.Xml.Atoi(ids[i])] = ((float)Ms2.Formats.Text.ArgumentFormat.Atof(rates[i]), (float)Ms2.Formats.Text.ArgumentFormat.Atof(flats[i]));
        return both;
    }

    // CStringW::Tokenize(L",") until an empty token: runs of delimiters are skipped
    static List<string> Tokens(string s)
    {
        var list = new List<string>();
        foreach (var t in (s ?? "").Split(',')) if (t.Length != 0) list.Add(t);
        return list;
    }

    /// <summary>GameEventManagerCli::Dispatch (gameeventmanagercli.cpp:77-95) for the hot time events of one message.</summary>
    public void Apply(GameEventMessage m)
    {
        bool changed = false;
        switch (m.Kind)
        {
            case 0:
            case 1:
                // Packet0 / Packet1 -> Add (:211-220): an id already held is not added again; else OnStart (:715-724)
                foreach (var e in m.HotTimes)
                {
                    if (events.ContainsKey((uint)e.Id)) continue;
                    events.SetAt((uint)e.Id, Held(e));
                    changed = true;
                }
                break;
            case 2:
                // Packet2 -> Remove (:171-185, :223-233): vfunc_6 (:728) -> RemoveHotTimeEvent
                foreach (int id in m.RemovedIds) changed |= events.RemoveKey((uint)id);
                break;
            case 3:
                // Packet3 -> Update (:236-242): vfunc_7 (gameeventbase.cpp:202-207) runs the old one's vfunc_6, then OnStart
                foreach (var e in m.HotTimes)
                {
                    // the old one's RemoveHotTimeEvent, then the new one's AddHotTimeEvent: the id leaves its bin and comes back at the head
                    events.RemoveKey((uint)e.Id);
                    events.SetAt((uint)e.Id, Held(e));
                    changed = true;
                }
                break;
        }
        if (changed) Rebuild();
    }

    /// <summary>The context OnStart makes (gameevent.cpp:715-724): the rates and the tooltip text (m_e0: m_80 with the literal
    /// "\n" turned into a line break, set by vfunc_2 only when the ids and the values count the same, :687-688).</summary>
    (bool, Dictionary<int, int>, string, Dictionary<int, (float Rate, float Flat)>) Held(SpecialAbilityHotTimeEvent e)
    {
        int n = Tokens(e.Ids).Count;
        bool counted = n == Tokens(e.Values).Count && (e.Flats == null || n == Tokens(e.Flats).Count);
        return (e.PcBang, Parse(e), counted ? (e.Text ?? "").Replace("\\n", "\n") : "", ParseAdded(e));
    }

    /// <summary>CGameRule::HasHotTime @0x140477640 (gamerule.cpp:822): a hot time event runs (m_d0), or with
    /// <paramref name="pcBang"/> a PC bang one does (m_d4). The flags are the held events' kinds, whatever rates they carry.</summary>
    public bool HasHotTime(bool pcBang)
    {
        foreach (var kv in events.InOrder()) if (!kv.Value.PcBang || pcBang) return true;
        return false;
    }

    /// <summary>UIUpperHudDialog::GetHotTimeTooltip @0x141358b20 (uiupperhuddialog.cpp:877): the held events' texts in their order,
    /// a PC bang event's only for a PC bang player, empty ones skipped, a line break after each but the last event of the list
    /// (also when that one is skipped). "" when there is no text (the client shows no tooltip). The order is the client's
    /// CAtlMap order (<see cref="AtlUintMap{TValue}"/>), so the last node is the one without a break.</summary>
    public string Tooltip(bool pcBang)
    {
        var text = new System.Text.StringBuilder();
        int i = 0, last = events.Count - 1;
        foreach (var kv in events.InOrder())
        {
            var (pc, _, t, _) = kv.Value;
            bool tail = i++ == last;
            if (pc && !pcBang) continue;
            if (t.Length == 0) continue;
            text.Append(t);
            if (!tail) text.Append('\n');
        }
        return text.ToString();
    }

    /// <summary>GameEventManagerCli::Clear (:98-107): every event's vfunc_6.</summary>
    public void Clear()
    {
        events.RemoveAll();
        Rebuild();
    }

    /// <summary>CGameRule::FUN_14047f9d0 @0x14047f9d0 (gamerule.cpp:2897): the sums over the held events.</summary>
    void Rebuild()
    {
        Version = unchecked(Version + 1);
        normal.Clear();
        pcBang.Clear();
        added.Clear();
        foreach (var kv in events.InOrder())
        {
            var (pc, rates, _, both) = kv.Value;
            var sum = pc ? pcBang : normal;
            foreach (var (k, v) in rates) sum[k] = (sum.TryGetValue(k, out int x) ? x : 0) + v;
            foreach (var (k, v) in both)
            {
                var x = added.GetValueOrDefault((pc, k));
                added[(pc, k)] = (x.Rate + v.Rate, x.Flat + v.Flat);
            }
        }
    }

    /// <summary>The global client's two sums of an ability, the rate (@0x1402fbb90) and the flat value (@0x1404774a0): the events for everybody,
    /// plus the PC bang ones when <paramref name="all"/>.</summary>
    public (float Rate, float Flat) Added(int type, bool all)
    {
        var n = added.GetValueOrDefault((false, type));
        if (!all) return n;
        var pc = added.GetValueOrDefault((true, type));
        return (n.Rate + pc.Rate, n.Flat + pc.Flat);
    }

    /// <summary>CGameRule::FUN_1404774a0 @0x1404774a0 (gamerule.cpp:805): the non PC bang sum of the ability, plus the PC
    /// bang sum when <paramref name="all"/> (the wearer's PC::FUN_141658f30, a PC bang grade above 0).</summary>
    public int Total(int type, bool all)
    {
        int n = normal.TryGetValue(type, out int a) ? a : 0;
        if (all && pcBang.TryGetValue(type, out int b)) n += b;
        return n;
    }
}
