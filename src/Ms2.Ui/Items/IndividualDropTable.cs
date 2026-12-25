using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>One entry GetBoxItems and GetUniqueBoxItems emit (ItemDropResult, itemdroptable.cpp:945); <paramref name="Tradable"/> is the row's
/// tradableCountDeduction (IsTradableCountDeduction, ItemDropData::Load :220); <paramref name="LifeType"/> is the kind of life the
/// item gets (ItemDropItemLife: 1 minutes, 2 an end date, 3 weekly, 4 monthly), 0 for none.</summary>
public sealed record ItemDropEntry(int ItemId, int Count, int Rank, int Enchant, int Tooltip, bool Tradable = false, int MaxCount = 0, int LifeType = 0);

/// <summary>
/// ItemDropTable's individual boxes (ms2/commonfiles/itemdroptable.cpp), the part the select-item-box dialog lists.
/// LoadIndividualBoxes (@0x1402ed0a0) reads table/individualItemDrop_Final.xml: each available &lt;dropBox&gt; keeps its
/// available &lt;group&gt;s (ItemDropIndividualBox::Load @0x1402e8f80; a box without a group is dropped) and each group keeps
/// its available &lt;v&gt; items (ItemDropIndividualGroup::Load @0x1402e8a20; a group without an item is dropped).
/// Each entry exposes both <see cref="ItemDropEntry.Count"/> (minCount) and <see cref="ItemDropEntry.MaxCount"/> (maxCount)
/// for client preview UI (random draws are server-side); CShutdownEventDropBox::AddShutdown (@0x1407d0150,
/// shopeventmanager.cpp:222) has no client callers in gameevent.cpp.
/// <para>The GMS2 data has no individualItemDrop_Final.xml: it writes one flat &lt;individualDropBox individualDropBoxID
/// dropGroup item item2 minCount maxCount enchantLevel showTooltip smartDropRate isApplySmartGenderDrop PackageUIShowGrade&gt;
/// per item over eleven table/individualitemdrop*.xml files, each from the region folder (table/na/) when it holds the file.
/// <see cref="Gms2Boxes"/> reads them as the same boxes: the rows of a box and dropGroup are one group, in the order they
/// come, the groups in ascending dropGroup, a group's flags from its first row (isApplySmartGenderDrop is written True/TRUE/0), and PackageUIShowGrade into
/// Rank (GMS2 IndividualDropBox row loader @0x140272db0 -> +0x28 @0x140272e05, emitted by GetBoxItems/GetUniqueBoxItems
/// @0x1402762c4).</para>
/// </summary>
public sealed class IndividualDropTable
{
    sealed record Item(int ItemId, int ItemId2, int Rank, int Enchant, int Count, int Tooltip, bool Tradable, bool ShowIconOnGachaUI = true, int MaxCount = 0, int LifeType = 0);
    sealed record Group(bool SmartGender, int SmartDropRate, List<Item> Items);

    readonly PackSet packs;
    Dictionary<int, List<Group>> boxes;
    /// <summary>The data has the flat GMS2 rows (no individualItemDrop_Final.xml).</summary>
    bool gms2;

    public static readonly IndividualDropTable Empty = new(null);

    public IndividualDropTable(PackSet packs) { this.packs = packs; }

    Dictionary<int, List<Group>> Boxes() => boxes ??= LoadBoxes();

    // built whole, then published by one write: a thread that finds it set reads every row (GameTables.Shared)
    Dictionary<int, List<Group>> LoadBoxes()
    {
        var boxes = new Dictionary<int, List<Group>>();
        if (packs == null) return boxes;
        if (!packs.Exists("Xml", "table/individualitemdrop_final.xml")) { gms2 = true; return Gms2Boxes(boxes); }
        foreach (var b in GameStrings.Parse(packs.Read("Xml", "table/individualitemdrop_final.xml")).Root.Elements("dropBox"))
        {
            if (!FeatureElements.IsAvailable(packs, b)) continue;
            var groups = new List<Group>();
            foreach (var g in b.Elements("group"))
            {
                if (!FeatureElements.IsAvailable(packs, g)) continue;
                var items = new List<Item>();
                foreach (var v in g.Elements("v"))
                {
                    if (!FeatureElements.IsAvailable(packs, v)) continue;
                    int min = v.Attribute("minCount") != null ? ItemData.Atoi((string)v.Attribute("minCount")) : 1;
                    int max = Math.Max(min, ItemData.Atoi((string)v.Attribute("maxCount") ?? "0"));
                    items.Add(new Item(
                        ItemData.Atoi((string)v.Attribute("itemID") ?? "0"),
                        ItemData.Atoi((string)v.Attribute("itemID2") ?? "0"),
                        ItemData.Atoi((string)v.Attribute("uiItemRank") ?? "0"),
                        ItemData.Atoi((string)v.Attribute("enchantLevel") ?? "0"),
                        min,
                        ItemData.Atoi((string)v.Attribute("showTooltip") ?? "0"),
                        Bool(v, "tradableCountDeduction"),
                        GachaIcon(v),
                        max,
                        LifeType(v)));
                }
                if (items.Count == 0) continue;
                groups.Add(new Group(ItemData.Atoi((string)g.Attribute("isApplySmartGenderDrop") ?? "0") != 0,
                    ItemData.Atoi((string)g.Attribute("smartDropRate") ?? "0"), items));
            }
            if (groups.Count == 0) continue;
            boxes[ItemData.Atoi((string)b.Attribute("dropBoxID") ?? "0")] = groups;
        }
        return boxes;
    }

    /// <summary>The files of the GMS2 table in the order the client loads them (LoadIndividualBoxes, GMS2 @0x140277810).</summary>
    static readonly string[] Gms2Files =
    {
        "individualitemdrop.xml", "individualitemdrop_monster.xml", "individualitemdrop_gacha.xml", "individualitemdrop_event.xml",
        "individualitemdrop_eventnpc.xml", "individualitemdrop_charge.xml", "individualitemdrop_quest_obj.xml", "individualitemdrop_quest_mob.xml",
        "individualitemdrop_pet.xml", "individualitemdrop_gearbox.xml", "individualitemdrop_newgacha.xml",
    };

    /// <summary>The experience item, whose GMS2 rows give their counts in units of <see cref="Gms2ExpUnit"/>.</summary>
    const int Gms2ExpItem = 90000008;
    const float Gms2ExpUnit = 10000f;

    /// <summary>
    /// The GMS2 data's flat rows as boxes (LoadIndividualBoxes, GMS2 @0x140277810). A row's counts are floats, 0 when missing, the
    /// experience item's times 10000, then cut to whole numbers (CItemDropInitParam::Load @0x1402730c0). Its item id is "item", or
    /// "itemCode" when the row has one (@0x140272db0, after @0x140272fd0). A box keeps its groups in a map, so they list in ascending
    /// dropGroup, whatever the file's order; a group whose dropCount and dropCountProbability lists differ in length does not load
    /// (@0x140274bc0) and the row that would have made it is lost.
    /// </summary>
    Dictionary<int, List<Group>> Gms2Boxes(Dictionary<int, List<Group>> into)
    {
        var groupsOf = new Dictionary<int, SortedDictionary<uint, Group>>();
        foreach (var file in Gms2Files)
        {
            var name = TablePath.Resolve(packs, file);
            if (name == null) continue;
            foreach (var e in GameStrings.Parse(packs.Read("Xml", name)).Root.Elements("individualDropBox"))
            {
                if (!FeatureElements.IsAvailable(packs, e)) continue;
                int box = Int(e, "individualDropBoxID");
                uint groupId = (uint)Int(e, "dropGroup");
                if (!groupsOf.TryGetValue(box, out var groups)) groupsOf[box] = groups = new();
                if (!groups.TryGetValue(groupId, out var group))
                {
                    if (Tokens(e, "dropCount") != Tokens(e, "dropCountProbability")) continue;
                    groups[groupId] = group = new Group(Bool(e, "isApplySmartGenderDrop"), Int(e, "smartDropRate"), new List<Item>());
                }
                int id = Int(e, "itemCode") is var code && code != 0 ? code : Int(e, "item");
                group.Items.Add(new Item(id, Int(e, "item2"), Int(e, "PackageUIShowGrade"), Int(e, "enchantLevel"), Gms2Count(e, "minCount", id),
                    Int(e, "showTooltip"), Bool(e, "tradableCountDeduction"), GachaIcon(e), Gms2Count(e, "maxCount", id), LifeType(e)));
            }
        }
        foreach (var (box, groups) in groupsOf) into[box] = groups.Values.ToList();
        return into;
    }

    static int Gms2Count(XElement e, string a, int item)
    {
        float v = float.TryParse((string)e.Attribute(a), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0;
        return (int)(item == Gms2ExpItem ? v * Gms2ExpUnit : v);
    }

    static int Tokens(XElement e, string a) => ((string)e.Attribute(a) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length;

    static int Int(XElement e, string a) => ItemData.Atoi((string)e.Attribute(a) ?? "0");

    /// <summary>XmlQuery(showIconOnGachaUI) (itemdroptable.cpp:224): true unless the attribute says otherwise (the
    /// ItemDropDataIndividual ctor's m_showIconOnGachaUI(true), :939).</summary>
    static bool GachaIcon(XElement e) => e.Attribute("showIconOnGachaUI") == null || Bool(e, "showIconOnGachaUI");

    /// <summary>ItemDropItemLife::LoadFromXml (@0x14026f290, commonstruct_wa.cpp:574): itemLifeType when the row's life loads (1
    /// needs an itemLifeValue, 2 an itemLifeDateTime of six parts), else 0. A life that loads is valid (IsValid, :623).</summary>
    static int LifeType(XElement e) => Int(e, "itemLifeType") switch
    {
        1 when Int(e, "itemLifeValue") != 0 => 1,
        2 when ((string)e.Attribute("itemLifeDateTime") ?? "").Split('-', StringSplitOptions.RemoveEmptyEntries).Length == 6 => 2,
        3 => 3,
        4 => 4,
        _ => 0,
    };

    static bool Bool(XElement e, string a) =>
        ((string)e.Attribute(a) ?? "") is var v && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || ItemData.Atoi(v) != 0);

    /// <summary>The ids of the loaded boxes.</summary>
    public IEnumerable<int> BoxIds => Boxes().Keys;

    /// <summary>True when the table holds the box.</summary>
    public bool Has(int boxId) => Boxes().ContainsKey(boxId);

    /// <summary>
    /// GetBoxItems (@0x1402eaf10): false for a missing box. Per item: skipped when its data is unknown; when
    /// <paramref name="skipHidden"/> and showTooltip is 2; when the group applies the smart gender drop and the item's
    /// gender does not allow <paramref name="gender"/>; when the group's smartDropRate is above 0 and the item does not
    /// recommend <paramref name="job"/>. An itemID2 adds a second entry of the same count, rank and enchant.
    /// </summary>
    public bool GetBoxItems(ItemDataTable items, int boxId, int job, int gender, bool skipHidden, List<ItemDropEntry> output)
    {
        if (!Boxes().TryGetValue(boxId, out var groups)) return false;
        foreach (var g in groups)
            foreach (var i in g.Items)
            {
                var data = items.Get(i.ItemId);
                if (data == null) continue;
                if (skipHidden && i.Tooltip == 2) continue;
                if (g.SmartGender && !data.IsGenderAllowed(gender)) continue;
                if (g.SmartDropRate > 0 && !data.IsJobRecommended(job)) continue;
                output.Add(new ItemDropEntry(i.ItemId, i.Count, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType));
                if (i.ItemId2 != 0) output.Add(new ItemDropEntry(i.ItemId2, i.Count, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType));
            }
        return true;
    }

    /// <summary>ItemDropTable::IsGlobalBox (@0x1402ec060): the ids below 10000000 are global boxes, not individual ones.</summary>
    public static bool IsGlobalBox(int boxId) => (uint)boxId < 10000000;

    /// <summary>
    /// GetUniqueBoxItems (@0x1402eb730, itemdroptable.cpp:1294-1345), what the dungeon room's reward preview lists: false for a global
    /// box or an unknown one. Per item, in group order: skipped when its data is unknown, when its id was already emitted (by this call:
    /// the client's set lives in the call, so a second box of the preview may list it again), when showTooltip is 2, when the group applies
    /// the smart gender drop and the item's gender does not allow <paramref name="gender"/>, or when the group's smartDropRate is above 0
    /// and the item does not recommend <paramref name="job"/>. The first entry has count 1; an itemID2 adds a second one with the row's
    /// count, and marks that id seen too. Both carry the row's rank, enchant, showTooltip and tradable flag. The client's first test,
    /// ShutdownDropBox()->IsShutdown(box) (:1298), is left out: that list is only filled by CShutdownEventDropBox::AddShutdown
    /// (@0x1407d0150), which no client code calls, so it never refuses a box.
    /// <para>The GMS2 client (@0x140276f80) lists the rows with showTooltip 2 too, and asks for the gender and the job in every
    /// group, whatever its smart drop settings are.</para>
    /// </summary>
    public bool GetUniqueBoxItems(ItemDataTable items, int boxId, int job, int gender, List<ItemDropEntry> output)
    {
        if (IsGlobalBox(boxId) || !Boxes().TryGetValue(boxId, out var groups)) return false;
        var seen = new HashSet<int>();
        foreach (var g in groups)
            foreach (var i in g.Items)
            {
                var data = items.Get(i.ItemId);
                if (data == null || seen.Contains(i.ItemId) || (!gms2 && i.Tooltip == 2)) continue;
                if ((gms2 || g.SmartGender) && !data.IsGenderAllowed(gender)) continue;
                if ((gms2 || g.SmartDropRate > 0) && !data.IsJobRecommended(job)) continue;
                output.Add(new ItemDropEntry(i.ItemId, 1, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType));
                seen.Add(i.ItemId);
                if (i.ItemId2 != 0)
                {
                    output.Add(new ItemDropEntry(i.ItemId2, i.Count, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType));
                    seen.Add(i.ItemId2);
                }
            }
        return true;
    }

    /// <summary>
    /// GetBoxItems(nBoxId, out) (itemdroptable.cpp:1171), the overload the gacha dialog lists: false for a missing box; every
    /// item of every group, no data, job, gender or tooltip filter, with its showIconOnGachaUI; an itemID2 adds a second
    /// entry of the same count, rank and enchant whose flag is the ItemDropResult ctor's true (:951).
    /// </summary>
    public bool GetBoxItems(int boxId, List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)> output)
    {
        if (!Boxes().TryGetValue(boxId, out var groups)) return false;
        foreach (var g in groups)
            foreach (var i in g.Items)
            {
                output.Add((new ItemDropEntry(i.ItemId, i.Count, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType), i.ShowIconOnGachaUI));
                if (i.ItemId2 != 0) output.Add((new ItemDropEntry(i.ItemId2, i.Count, i.Rank, i.Enchant, i.Tooltip, i.Tradable, i.MaxCount, i.LifeType), true));
            }
        return true;
    }
}
