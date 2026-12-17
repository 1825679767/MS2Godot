using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// G17 — individual drop boxes (D16): GMS2 replaces individualitemdrop_final.xml with twelve flat files; box 310000070 in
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
}
