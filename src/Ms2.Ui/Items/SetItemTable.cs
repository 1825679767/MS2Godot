using System.Xml.Linq;
using Ms2.Quest;

namespace Ms2.Ui.Items;

/// <summary>
/// SetItemTable (GetXmlPath("Table", "SetItemInfo.xml"), setitemtable.cpp:104): the available &lt;set&gt; rows, one per id
/// (FUN_14028faa0), each a SetItemInfo (setiteminfo.cpp:40): id, showEffectIfItsSetItemMotion, isDisableTooltip, the
/// itemIDs list and the available &lt;part&gt;s by count (SetItemOptionPart::Load, setitemoptionpart.cpp:33). LoadSets stops at
/// the first bad row (a set id of 0 or one already read, a part count of 0 or one already read, unequal additionalEffectID
/// and additionalEffectLevel lists), keeping the sets read before it. Per item id the sets that list it, in file order
/// (the std::multimap m_byItem). GMS2 has no &lt;part&gt; in a set: its optionID names an &lt;option id&gt; row of
/// table/setitemoption.xml that holds the parts, their values as &lt;name&gt;_value_base and &lt;name&gt;_rate_base (the rate in
/// the KMS rows' thousandths: pen_rate_base 0.02 is KMS's pen 20). GMS2 CSetItemTable::LoadSetItemOption (@0x140452c30)
/// reads all 35 stats (0..0x22, @0x140453020..0x1404530ed) and special abilities (@0x1404530f3..0x140453277), remapping
/// sgi / sgi_boss by sgi_target / sgi_boss_target via jump table @0x4535e4 (@0x14045313b..0x140453175: 1-&gt;9 sgi,
/// 2-&gt;10 sgi_leader, 3|7-&gt;11 sgi_elite, 4|6-&gt;12 sgi_boss, 5-&gt;unchanged). It holds a set's items by id, so they are listed in
/// that order; the KMS client in the file's.
/// </summary>
public sealed class SetItemTable
{
    public static readonly SetItemTable Empty = new(null, null, null, null, null);
    const string ValueBase = "_value_base", RateBase = "_rate_base";

    /// <summary>The 16 stats SetItemOptionPart::Load reads by their option name (DAT_1439f48d0).</summary>
    static readonly int[] StatKeys = { 0, 1, 2, 3, 4, 13, 14, 15, 16, 17, 20, 23, 24, 25, 26, 31 };
    /// <summary>The 4 specials it reads by their option name (DAT_1439f4910).</summary>
    static readonly int[] SpecialKeys = { 7, 11, 12, 25 };

    /// <summary>SetItemOptionPart: the bonus at a piece count.</summary>
    public sealed class Part
    {
        public int Count;
        /// <summary>additionalEffectID with additionalEffectLevel.</summary>
        public readonly List<(int Id, ushort Level)> Effects = new();
        /// <summary>m_stats / m_specials (std::map, so walked in key order): the non-zero values.</summary>
        public readonly SortedDictionary<int, int> Stats = new(), Specials = new();
        /// <summary>animationPrefix, setEffect and groundAttribute (setitemoptionpart.cpp:47-49; GetAnimationPrefix
        /// @0x1407bce70, GetSetEffect @0x1407bce90): "" without the attribute.</summary>
        public string AnimationPrefix = "", SetEffect = "", GroundAttribute = "";
    }

    /// <summary>SetItemInfo.</summary>
    public sealed class Set
    {
        public int Id;
        public bool ShowEffect, DisableTooltip;
        public readonly List<int> ItemIds = new();
        /// <summary>m_parts by count (GetOptionPart).</summary>
        public readonly Dictionary<int, Part> Parts = new();
    }

    readonly Dictionary<int, Set> sets = new();
    readonly Dictionary<int, List<Set>> byItem = new();

    /// <param name="collect">FUN_14028faa0: the available child rows of a name, one per key value.</param>
    /// <param name="available">IsElementAvailable, for the parts.</param>
    /// <param name="statName">GetStatName: a stat's option name.</param>
    /// <param name="specialName">FUN_14081d380: a special's option name.</param>
    /// <param name="optionDoc">GMS2's table/setitemoption.xml, null when the data has none.</param>
    public SetItemTable(XDocument doc, Func<XElement, string, string, IEnumerable<XElement>> collect, Func<XElement, bool> available,
        Func<int, string> statName, Func<int, string> specialName, XDocument optionDoc = null)
    {
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2" || collect == null) return;
        var options = new Dictionary<int, XElement>();
        Dictionary<string, int> gms2Stats = null, gms2Specials = null;
        if (optionDoc?.Root is { } optionRoot && optionRoot.Name.LocalName == "ms2")
        {
            foreach (var o in collect(optionRoot, "option", "id"))
                options.TryAdd(I(o, "id"), o);
            if (options.Count > 0)
            {
                gms2Stats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int k = 0; k < 0x23; k++)
                    if (statName(k) is { Length: > 0 } sn) gms2Stats.TryAdd(sn, k);
                gms2Specials = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int k = 1; k < 0xcf; k++)
                    if (specialName(k) is { Length: > 0 } sp) gms2Specials.TryAdd(sp, k);
            }
        }
        foreach (var e in collect(root, "set", "id"))
        {
            var s = new Set { Id = I(e, "id"), ShowEffect = Flag(e, "showEffectIfItsSetItemMotion"), DisableTooltip = Flag(e, "isDisableTooltip") };
            s.ItemIds.AddRange(Tokens(e, "itemIDs"));
            if (options.Count > 0) s.ItemIds.Sort((a, b) => ((uint)a).CompareTo((uint)b));   // SetItemTable::LoadSets @0x140452610 keeps them in a std::set
            var partRows = e.Elements("part").ToList();
            bool fromOption = false;
            if (partRows.Count == 0 && options.TryGetValue(I(e, "optionID"), out var option))
            {
                fromOption = true;
                partRows = option.Elements("part").Select(KmsPart).ToList();
            }
            foreach (var pe in partRows)
            {
                if (!available(pe)) continue;
                var p = new Part { Count = I(pe, "count"), AnimationPrefix = S(pe, "animationPrefix"), SetEffect = S(pe, "setEffect"),
                    GroundAttribute = S(pe, "groundAttribute") };
                if (p.Count == 0) return;
                var ids = Tokens(pe, "additionalEffectID");
                var levels = Tokens(pe, "additionalEffectLevel");
                if (ids.Count != levels.Count) return;
                for (int i = 0; i < ids.Count; i++) p.Effects.Add((ids[i], (ushort)levels[i]));
                if (fromOption)
                    ReadGms2PartStatsAndSpecials(pe, p, gms2Stats, gms2Specials);
                else
                {
                    foreach (int k in StatKeys)
                        if (I(pe, statName(k)) is var v && v != 0) p.Stats[k] = v;
                    foreach (int k in SpecialKeys)
                        if (I(pe, specialName(k)) is var v && v != 0) p.Specials[k] = v;
                }
                if (p.Count < 1 || s.Parts.ContainsKey(p.Count)) return;    // AddOptionPart
                s.Parts[p.Count] = p;
            }
            if (s.Id == 0 || sets.ContainsKey(s.Id)) return;
            foreach (int id in s.ItemIds)
            {
                if (!byItem.TryGetValue(id, out var list)) byItem[id] = list = new();
                list.Add(s);
            }
            sets[s.Id] = s;
        }
    }

    /// <summary>HasSetItem: some set lists the item.</summary>
    public bool HasSetItem(int itemId) => byItem.ContainsKey(itemId);

    /// <summary>GetSetItemInfos: the sets that list the item, in file order.</summary>
    public IReadOnlyList<Set> SetsOf(int itemId) => byItem.TryGetValue(itemId, out var l) ? l : Array.Empty<Set>();

    /// <summary>Every set, in no order.</summary>
    public IReadOnlyCollection<Set> All => sets.Values;
    /// <summary>GetSetItemInfo: the set of an id, null when none.</summary>
    public Set Get(int setId) => sets.TryGetValue(setId, out var s) ? s : null;

    /// <summary>IsShowEffect (@0x1407c5160, setitemtable.cpp:170): the set's showEffectIfItsSetItemMotion, false without the set.</summary>
    public bool IsShowEffect(int setId) => Get(setId)?.ShowEffect ?? false;

    /// <summary>GMS2 CSetItemTable::LoadSetItemOption (@0x140453020..0x140453277): reads all 35 stats and special abilities
    /// case-insensitively, remapping sgi/sgi_boss by sgi_target/sgi_boss_target via jump table @0x4535e4 (@0x14045313b..0x140453175).</summary>
    static void ReadGms2PartStatsAndSpecials(XElement pe, Part p, Dictionary<string, int> stats, Dictionary<string, int> specials)
    {
        foreach (var a in pe.Attributes())
        {
            string n = a.Name.LocalName;
            if (!int.TryParse(a.Value, out int v) || v == 0) continue;
            if (stats.TryGetValue(n, out int sk)) { p.Stats[sk] = v; continue; }
            if (!specials.TryGetValue(n, out int spk)) continue;
            if (spk == 9) spk = Gms2SgiTargetKey(spk, I(pe, "sgi_target"));
            else if (spk == 12) spk = Gms2SgiTargetKey(spk, I(pe, "sgi_boss_target"));
            p.Specials[spk] = v;
        }
    }

    static int Gms2SgiTargetKey(int baseKey, int target) => target switch
    {
        1 => 9,         // sgi (normal)
        2 => 10,        // sgi_leader
        3 or 7 => 11,   // sgi_elite
        4 or 6 => 12,   // sgi_boss
        _ => baseKey,   // 0, 5, or unset
    };

    /// <summary>A GMS2 option part in the KMS part's shape: &lt;name&gt;_value_base as &lt;name&gt;, &lt;name&gt;_rate_base as
    /// &lt;name&gt; in thousandths, rounded; the other attributes as they are.</summary>
    static XElement KmsPart(XElement pe)
    {
        var part = new XElement("part");
        foreach (var a in pe.Attributes())
        {
            string n = a.Name.LocalName;
            bool rate = n.EndsWith(RateBase, StringComparison.Ordinal);
            if (!rate && !n.EndsWith(ValueBase, StringComparison.Ordinal)) { part.SetAttributeValue(n, a.Value); continue; }
            if (!double.TryParse(a.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)) continue;
            double v = Math.Round(rate ? x * 1000 : x);
            if (v <= int.MaxValue && v >= int.MinValue)
                part.SetAttributeValue(n[..^(rate ? RateBase.Length : ValueBase.Length)], ((int)v).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return part;
    }

    /// <summary>XmlQuery(..., bool&amp;) (setiteminfo.cpp:44-46, tinyxmlhelper.cpp:211): "true", "yes" or "1" in any case; the
    /// data writes "true".</summary>
    static bool Flag(XElement e, string name)
    {
        bool v = false;
        QuestTable.QueryBool(e, name, ref v);
        return v;
    }

    /// <summary>XmlGetAttr into an int: 0 without the attribute.</summary>
    static int I(XElement e, string name) => !string.IsNullOrEmpty(name) && int.TryParse((string)e.Attribute(name), out int v) ? v : 0;

    /// <summary>XmlGetAttr into a string: "" without the attribute.</summary>
    static string S(XElement e, string name) => (string)e.Attribute(name) ?? "";

    /// <summary>XmlTokenList: the comma separated numbers.</summary>
    static List<int> Tokens(XElement e, string name)
    {
        var list = new List<int>();
        foreach (var s in ((string)e.Attribute(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(s, out int v)) list.Add(v);
        return list;
    }
}
