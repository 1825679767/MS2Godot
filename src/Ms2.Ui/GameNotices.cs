using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CGameRule's scrolling notice texts (commonfiles/gamerule.cpp:2374-2425): the map of event id to text (m_c18) with its change flag
/// (m_c60), and the link a click on the notice opens (m_c68). It is fed by the game event list's three notice events:
/// GameEventStringBoardCli (gameeventcli.cpp:900-921: the StringBoardText table's text of a non-zero string id, else the text sent;
/// an empty text stays out), GameEventSAHotTime and GameEventPCBangSAHotTime (their text, gameevent.cpp:715-731) and
/// GameEventStringBoardLink (gameeventstringboard.cpp:109-138, the link). Each text goes in under its event's id on OnStart (FUN_14047d820:
/// the literal "\n" becomes a space) and out on vfunc_6 (FUN_14047d900); both set the flag. UIUpperHudDialog pulls the joined
/// text once the flag is set (<see cref="TryTakePending"/>, FUN_14047d970) when the game events changed (OnGameEventChanged,
/// uiupperhuddialog.cpp:598). The client's map iterates in hash order (<see cref="AtlUintMap{TValue}"/>: bins of a 17-bin CAtlMap<unsigned, CStringW>, a new
/// id at the head of its bin), so the joined text is in that order, not the order the events came in.
/// </summary>
public sealed class GameNotices
{
    readonly Func<int, string> boardText;
    readonly AtlUintMap<string> texts = new();   // m_c18 CAtlMap<unsigned, CStringW>
    readonly HashSet<int> held = new();          // GameEventManagerCli m_events: one id map over every notice event type
    readonly HashSet<int> linkIds = new();       // which of the held ids is the link event
    bool dirty;

    /// <param name="boardText">CStringTable::FUN_141811980(0x40, id): the StringBoardText table's text ("" without one).</param>
    public GameNotices(Func<int, string> boardText) { this.boardText = boardText ?? (_ => ""); }

    /// <summary>CGameRule m_c68 (FUN_14047db50): the address a click on the notice opens, "" without one.</summary>
    public string Link { get; private set; } = "";

    /// <summary>The notice texts held (m_c18 count).</summary>
    public int Count => texts.Count;

    /// <summary>Raised after a change that set the flag (GameEventManagerCli's NotifyGameEventChanged).</summary>
    public event Action Changed;

    /// <summary>FUN_14047d970 (gamerule.cpp:2402): false while nothing changed since the last take; else the flag falls and the
    /// notice is every text followed by seven spaces ("" when none is held, which hides the notice).</summary>
    public bool TryTakePending(out string notice)
    {
        notice = "";
        if (!dirty) return false;
        dirty = false;
        var sb = new System.Text.StringBuilder();
        foreach (var kv in texts.InOrder()) sb.Append(kv.Value).Append("       ");
        notice = sb.ToString();
        return true;
    }

    /// <summary>GameEventManagerCli::Dispatch (gameeventmanagercli.cpp:77-95) for the notice events of one message: kinds 0 and 1 start
    /// the ones not held, 2 ends the held ones, 3 ends the held one and starts the new one.</summary>
    public void Apply(GameEventMessage m)
    {
        bool changed = false;
        switch (m.Kind)
        {
            case 0:
            case 1:
                // Add (gameeventmanagercli.cpp:211): an id held by any event type is rejected, a text-less event still holds its id
                foreach (var e in m.EventContexts)
                    if (e is StringBoardEvent { } b && held.Add(b.Id)) changed |= Start(b);
                    else if (e is StringBoardLinkEvent { } l && held.Add(l.Id)) changed |= Start(l);
                foreach (var h in m.HotTimes)
                    if (held.Add(h.Id)) changed |= SetText(h.Id, h.Text);
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                    if (held.Remove(id)) changed |= End(id);   // Packet2 removes only what m_events holds
                break;
            case 3:
                foreach (var e in m.EventContexts)
                    if (e is StringBoardEvent b) { changed |= End(b.Id); held.Add(b.Id); changed |= Start(b); }
                    else if (e is StringBoardLinkEvent l) { changed |= End(l.Id); held.Add(l.Id); changed |= Start(l); }
                foreach (var h in m.HotTimes) { changed |= End(h.Id); held.Add(h.Id); changed |= SetText(h.Id, h.Text); }
                break;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>GameEventManagerCli::Clear (:98-107): every event's vfunc_6.</summary>
    public void Clear()
    {
        bool had = texts.Count > 0;
        texts.RemoveAll();
        held.Clear();
        linkIds.Clear();
        Link = "";
        if (had) { dirty = true; Changed?.Invoke(); }
    }

    bool Start(StringBoardEvent e)
    {
        // GameEventStringBoardCli::OnStart (:907): a non-zero string id takes the table's text
        string text = e.StringId != 0 ? boardText(e.StringId) : e.Text;
        return SetText(e.Id, text);
    }

    bool Start(StringBoardLinkEvent e)
    {
        linkIds.Add(e.Id);
        Link = e.Link ?? "";   // OnStart: FUN_14047dae0(m_68)
        return false;
    }

    bool End(int id)
    {
        if (linkIds.Remove(id)) Link = "";   // vfunc_6: FUN_14047dae0("")
        return RemoveText(id);
    }

    /// <summary>CGameRule::FUN_14047d820 (:2376): the literal "\n" becomes a space; an empty text is not stored.</summary>
    bool SetText(int id, string text)
    {
        string t = (text ?? "").Replace("\\n", " ");
        if (t.Length == 0) return false;
        texts.SetAt((uint)id, t);
        dirty = true;
        return true;
    }

    /// <summary>CGameRule::FUN_14047d900 (:2392).</summary>
    bool RemoveText(int id)
    {
        if (!texts.RemoveKey((uint)id)) return false;
        dirty = true;
        return true;
    }
}
