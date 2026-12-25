using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIInteriorPreviewDialog (uiinteriorpreviewdialog.cpp, UI 0x4ee3): the package reader's cube rows (LoadExportedUGCMap
/// @0x1408b9cb0, FUN_1408b9ab0), the open and refresh rule (FUN_140f4cd90 / FUN_140f4ce70), SetData (@0x140f4d110) on a real
/// package run by the movie's own ActionScript, the close (vfunc_67), and the merat market's onClickPreview (@0x141301710), on
/// the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class InteriorPreviewDialogTests
{
    static byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Test]
    public void ThePackageReadsEachCubeRowsItemAndCountsRowsNotItemCount()
    {
        var p = UgcMapPackages.ParsePackage(B(
            "<ugcmap indoorSizeType=\"4x4x4\"><cube itemID=\"50400001\" itemCount=\"9\"/><cube itemID=\"50400002\"/>"
            + "<cube itemID=\"50400001\"/><cube/></ugcmap>"));
        Assert.That(p.IndoorSizeType, Is.EqualTo("4x4x4"));
        Assert.That(p.CubeItemIds, Is.EqualTo(new[] { 50400001, 50400002, 50400001, 0 }));
        Assert.That((p.CountOf(50400001), p.CountOf(50400002), p.CountOf(7)), Is.EqualTo((2, 1, 0)));
        Assert.That(UgcMapPackages.ParsePackage(B("<other/>")), Is.Null);
        Assert.That(UgcMapPackages.Parse(B("<ugcmap><cube itemID=\"1\"/></ugcmap>")), Is.EqualTo(""));
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    /// <summary>Two UGCMapPackage items whose packages hold cube rows with item data.</summary>
    static List<ItemData> RealPackages(PackSet packs, GameTables tables, UgcMapPackages reader)
    {
        var found = new List<ItemData>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (tables.Items.Get(id) is { HasFunction: true, FunctionName: "UGCMapPackage" } d && d.FunctionArgs.Count > 0
                && reader.Get(d.FunctionArgs[0]) is { } pkg && pkg.CubeItemIds.Any(c => tables.Items.Get(c) != null))
            {
                found.Add(d);
                if (found.Count == 2) break;
            }
        return found;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ARealPackageListsItsCubesOnceEachWithTheRowCountAndTheCloseReleasesThem(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        var reader = new UgcMapPackages(packs);
        var items = RealPackages(packs, tables, reader);
        Assert.That(items, Is.Not.Empty, "a UGCMapPackage item whose package has cubes");
        var data = items[0];
        var pkg = reader.Get(data.FunctionArgs[0]);
        var expected = pkg.CubeItemIds.Distinct().Where(id => Item.Create(tables.Items, id, 0) != null).ToList();

        var c = new InteriorPreviewDialogController { Tables = tables, Package = reader.Get, Common = id => id == 0x56c ? "Size" : "" };
        int asked = 0;
        c.OpenAsked += () => asked++;
        Assume.That(tables.Items.Get(int.MaxValue), Is.Null);
        c.PreviewAt(int.MaxValue, 5, 5);
        Assert.That((asked, c.ItemId), Is.EqualTo((0, 0)), "an item without data is ignored");
        c.PreviewAt(data.Id, 120, 40);
        c.PreviewAt(data.Id, 130, 50);
        Assert.That((asked, c.ItemId, c.HasPlace, c.X), Is.EqualTo((1, data.Id, true, 130f)), "closed: the open is asked once per new item, the place kept");

        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join(",", rt.Missing));
        p.Tick();
        p.AdvanceTime(400); p.Tick();      // past the open tweens (160 + 80 ms back to the set y)
        Assert.That(rt.Errors, Is.Empty, "setData runs without an error");
        // OnLoadComplete (@0x140f4cf60) places the dialog after UIDialog::OnLoadComplete started the open tween, so x stays while
        // the tween (OpenCloseTween.startOpenAni) takes y back to the y it started from, as in the client; only x is the place's.
        Assert.That((Rt.ToNumber(host.Get(host.Entity, "x")), c.HasPlace), Is.EqualTo((130.0, false)));
        Assert.That(host.Get(host.Child("m_itemName"), "text"), Is.EqualTo(tables.ItemName(data.Id) ?? ""));
        Assert.That(host.Get(host.Child("m_cubeSize"), "text"), Is.EqualTo("Size " + pkg.IndoorSizeType));
        var dp = host.Get(host.Child("m_packageItemList"), "dataProvider");
        Assert.That(Rt.ToNumber(host.Get(dp, "length")), Is.EqualTo(expected.Count), "one row per distinct cube item");
        Assert.That(c.Binds, Has.Count.EqualTo(expected.Count));
        for (int i = 0; i < expected.Count; i++)
        {
            var slot = model.ItemSlots[$"InteriorPreviewDialog.{i + 1}"];
            Assert.That((slot.Item.ItemId, (int)slot.Item.Count, slot.Index, slot.IconType, slot.Flags),
                Is.EqualTo((expected[i], Math.Min(pkg.CountOf(expected[i]), (int)slot.Item.Data.SlotMax), i + 1, 0x415, 0x800)));
            var row = host.Get(dp, i.ToString());
            Assert.That(host.Get(row, "binding"), Is.EqualTo($"InteriorPreviewDialog.{i + 1}"));
        }

        // open: another item refreshes in place without asking the open again
        if (items.Count > 1)
        {
            c.Preview(items[1].Id);
            Assert.That((asked, c.ItemId), Is.EqualTo((1, items[1].Id)));
            Assert.That(host.Get(host.Child("m_itemName"), "text"), Is.EqualTo(tables.ItemName(items[1].Id) ?? ""));
        }

        Assert.That(c.DialogCallback("OnCloseDialog"), Is.True, "the movie's OnCloseDialog is UIDialog's close");
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That((c.IsClosed, c.ItemId, c.Binds.Count), Is.EqualTo((true, 0, 0)));
        Assert.That(model.ItemSlots.Keys.Where(k => k.StartsWith("InteriorPreviewDialog.")), Is.Empty, "vfunc_67 releases the slots");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMeratMarketPreviewTakesTheItemIdTextOfAPackageItem(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        var reader = new UgcMapPackages(packs);
        var data = RealPackages(packs, tables, reader).First();
        var opened = new List<int>();
        var c = new MeratMarketDialogController { OpenInteriorPreview = opened.Add };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 60_000_000);
        p.StageW = 1600; p.StageH = 1200;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        string id = data.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(c.OnCallback("onClickPreview", new object[] { "0_1", id, 10.0, 20.0 }), Is.True);
        Assert.That(c.OnCallback("onClickPreview", new object[] { "0_1", (double)data.Id, 10.0, 20.0 }), Is.True);
        Assert.That(c.OnCallback("onClickPreview", new object[] { "0_1", "11000000", 10.0, 20.0 }), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { data.Id }), "only the text id of a UGCMapPackage item opens the preview");
    }
}
