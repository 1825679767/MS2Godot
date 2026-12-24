using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// G17 — individual drop boxes (D16): GMS2 replaces individualitemdrop_final.xml with flat files; box 310000070 in
/// table/individualitemdrop.xml holds 30000063, 30000064, 39000001, ... KMS box 20001001 group 1 keeps item 30000448 ×5.
/// </summary>
[DataFixture]
public class RcG17IndividualDropTests
{
    [Test]
    [GameData("kms")]
    public void TheKmsDropBoxKeepsItsItems()
    {
        using var packs = new PackSet(RcGap.KmsData());
        var t = new IndividualDropTable(packs);
        Assert.That(t.Has(20001001), Is.True, "kms table/individualitemdrop_final.xml");
        var list = new List<ItemDropEntry>();
        Assert.That(t.GetBoxItems(new ItemDataTable(packs), 20001001, 10, 0, false, list), Is.True);
        Assert.That(list, Does.Contain(new ItemDropEntry(30000448, 5, 0, 0, 0, MaxCount: 5)));
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2DropBoxReadsItsFlatRows()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new IndividualDropTable(packs);
        Assert.That(t.Has(310000070), Is.True, "gms table/individualitemdrop.xml");
        var list = new List<ItemDropEntry>();
        Assert.That(t.GetBoxItems(new ItemDataTable(packs), 310000070, 10, 0, false, list), Is.True);
        Assert.That(list.Select(e => e.ItemId), Does.Contain(30000063));
        Assert.That(list.Select(e => e.ItemId), Does.Contain(30000064));
    }

    /// <summary>GMS2 PackageUIShowGrade populates ItemDropResult.Rank (KMS companion: <see cref="TheKmsDropBoxKeepsItsItems"/>).</summary>
    [Test]
    [GameData("gms2")]
    public void TheGms2DropBoxesKeepPackageUiShowGradeAsRank()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = new IndividualDropTable(packs);
        var ranks = new HashSet<int>();
        int ranked = 0;
        var list = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        foreach (int boxId in t.BoxIds)
        {
            list.Clear();
            t.GetBoxItems(boxId, list);
            foreach (var (e, _) in list)
            {
                if (e.Rank <= 0) continue;
                ranked++;
                ranks.Add(e.Rank);
            }
        }
        Assert.That(ranked, Is.GreaterThan(10000), "GMS2 PackageUIShowGrade populates ItemDropResult.Rank (@0x140272db0 -> +0x28)");
        Assert.That(ranks, Is.SupersetOf(new[] { 1, 2, 3, 4, 5, 6 }));
    }

    static readonly string[] ClientFiles =
    {
        "", "_monster", "_gacha", "_event", "_eventnpc", "_charge", "_quest_obj", "_quest_mob", "_pet", "_gearbox", "_newgacha",
    };

    /// <summary>
    /// Every row of the GMS2 files against the table (LoadIndividualBoxes @0x140277810, CItemDropInitParam::Load @0x1402730c0): the
    /// counts are whole parts of floats (0.036 times 10000 is 359), the experience item's (90000008) times 10000, a box lists its groups in ascending dropGroup and a
    /// group's rows in file order. The KMS file has its own structure (<see cref="TheKmsDropBoxKeepsItsItems"/>).
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void EveryGms2RowKeepsItsCountsAndItsGroupsPlace()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var rows = new Dictionary<int, List<(int Group, int Item, int Second, float Min, float Max)>>();
        int read = 0, cut = 0, exp = 0;
        foreach (var f in ClientFiles)
        {
            var name = TablePath.Resolve(packs, "individualitemdrop" + f + ".xml");
            if (name == null) continue;
            foreach (var e in GameStrings.Parse(packs.Read("Xml", name)).Root.Elements("individualDropBox"))
            {
                if (!FeatureElements.IsAvailable(packs, e)) continue;
                int N(string a) => int.TryParse((string)e.Attribute(a), out int v) ? v : 0;
                float D(string a) => float.TryParse((string)e.Attribute(a), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
                Assert.That(N("itemCode"), Is.Zero, "the data names its items by item alone");
                Assert.That(((string)e.Attribute("dropCount") ?? "").Split(',').Length, Is.EqualTo(((string)e.Attribute("dropCountProbability") ?? "").Split(',').Length),
                    "no group of the data fails to load");
                float min = D("minCount"), max = D("maxCount");
                if (min != MathF.Truncate(min) || max != MathF.Truncate(max)) cut++;
                if (N("item") == 90000008) { min *= 10000; max *= 10000; exp++; }
                int box = N("individualDropBoxID");
                if (!rows.TryGetValue(box, out var l)) rows[box] = l = new();
                l.Add((N("dropGroup"), N("item"), N("item2"), min, max));
                read++;
            }
        }
        var t = new IndividualDropTable(packs);
        Assert.That(t.BoxIds, Is.EquivalentTo(rows.Keys));
        int reordered = 0;
        var wrong = new List<string>();
        var got = new List<(ItemDropEntry Entry, bool)>();
        foreach (var (box, l) in rows)
        {
            var sorted = l.OrderBy(r => r.Group).ToList();
            if (!sorted.Select(r => r.Group).SequenceEqual(l.Select(r => r.Group))) reordered++;
            var want = new List<(int, int, int)>();
            foreach (var r in sorted)
            {
                want.Add((r.Item, (int)r.Min, (int)r.Max));
                if (r.Second != 0) want.Add((r.Second, (int)r.Min, (int)r.Max));
            }
            got.Clear();
            t.GetBoxItems(box, got);
            if (!got.Select(g => (g.Entry.ItemId, g.Entry.Count, g.Entry.MaxCount)).SequenceEqual(want)) wrong.Add($"{box}: {string.Join(" ", got.Select(g => (g.Entry.ItemId, g.Entry.Count, g.Entry.MaxCount)).Except(want))} for {string.Join(" ", want.Except(got.Select(g => (g.Entry.ItemId, g.Entry.Count, g.Entry.MaxCount))))}");
        }
        TestContext.Out.WriteLine($"{read} rows, {rows.Count} boxes, {cut} rows with a fraction, {exp} experience rows, {reordered} boxes whose file order is not the group order; wrong {wrong.Count}");
        Assert.That(wrong, Is.Empty);
        Assert.That(cut + exp, Is.GreaterThan(0));
        Assert.That(reordered, Is.GreaterThan(0));
    }

    /// <summary>
    /// The unique list (the dungeon reward preview) of every box: the GMS2 client (@0x140276f80) lists the rows whose showTooltip is 2 and
    /// checks the gender and the job in every group; the KMS client (@0x1402eb730) passes those rows over and checks only the groups with a
    /// smart drop.
    /// </summary>
    [Test]
    [GameData]
    public void TheUniqueListFollowsTheClientOfTheData()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var items = GameTables.Shared(packs, "en").Items;
        bool gms2 = !packs.Exists("Xml", "table/individualitemdrop_final.xml");
        var t = new IndividualDropTable(packs);
        int hidden = 0, notRecommended = 0;
        var got = new List<ItemDropEntry>();
        foreach (int box in t.BoxIds)
        {
            if (IndividualDropTable.IsGlobalBox(box)) continue;
            got.Clear();
            t.GetUniqueBoxItems(items, box, 10, 0, got);
            foreach (var e in got)
            {
                if (e.Tooltip == 2) hidden++;
                if (e.Count == 1 && items.Get(e.ItemId) is { } d && (!d.IsJobRecommended(10) || !d.IsGenderAllowed(0))) notRecommended++;
            }
        }
        TestContext.Out.WriteLine($"gms2 {gms2}: {hidden} hidden rows listed, {notRecommended} items of another job or gender");
        if (gms2) Assert.That((hidden > 0, notRecommended == 0), Is.EqualTo((true, true)));
        else Assert.That((hidden == 0, notRecommended > 0), Is.EqualTo((true, true)));
    }
}
