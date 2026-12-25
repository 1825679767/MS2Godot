using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIInteriorBuildDialog (uiinteriorbuilddialog.cpp, UI 0x4ee8): the box a UGCMapPackage item opens, its use checks
/// (OnUseItem @0x140f4bc40) and the yes / no answers (OnMessage @0x140f4b5f0), the package reader (LoadExportedUGCMap
/// @0x1408b9cb0), and the movie run by its own ActionScript on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class InteriorBuildDialogTests
{
    const long Uid = 0x1122334455;

    static Item Package(string arg = "pkg", string movie = "m.swf")
    {
        var d = new ItemData { Movie = movie, FunctionName = "UGCMapPackage" };
        if (arg != null) d.FunctionArgs.Add(arg);
        var it = Item.Create(d, 1); it.Uid = Uid; return it;
    }

    sealed class Rig
    {
        public readonly List<(int Id, int Type, bool Listener, string Tag)> Boxes = new();
        public readonly List<(long Uid, string Arg)> Used = new();
        public readonly InteriorBuildDialogController C;
        public Rig(Item item, string package = "10x5x10", string plot = "10x5x10", int w = 10, int l = 10, bool empty = true,
            bool home = true, bool owner = true)
        {
            C = new InteriorBuildDialogController
            {
                Find = uid => uid == Uid ? item : null,
                PackageIndoorSize = n => n == "pkg" ? package : null,
                FieldIsHome = () => home,
                OwnsHouse = () => owner,
                PlotIndoorSize = () => plot,
                HouseSize = () => (w, l),
                HouseEmpty = () => empty,
                UseItem = (u, a) => Used.Add((u, a)),
                ShowCommon = (id, type, li, tag) => Boxes.Add((id, type, li != null, tag)),
                Text = id => "t" + id.ToString("x") + (id == 0x6ed || id == 0x6f0 ? " {0}" : ""),
                ItemName = _ => "name",
            };
            C.SetItem(Uid);
        }
    }

    static IEnumerable<TestCaseData> Refusals()
    {
        yield return new TestCaseData(new Rig(Package(), home: false), 0xb8e).SetName("NotAHomeField");
        yield return new TestCaseData(new Rig(Package(null)), 0xb8f).SetName("NoArgument");
        yield return new TestCaseData(new Rig(Package("")), 0xb8f).SetName("EmptyPackageName");
        yield return new TestCaseData(new Rig(Package("other")), 0xb8f).SetName("NoPackage");
        yield return new TestCaseData(new Rig(Package(), owner: false), 0xb90).SetName("NotTheOwner");
        yield return new TestCaseData(new Rig(Package(), plot: null), 0xb92).SetName("NoUgcMapOrGroupOne");
        yield return new TestCaseData(new Rig(Package(), plot: ""), 0xb93).SetName("GroupOneWithoutIndoorSize");
    }

    [TestCaseSource(nameof(Refusals))]
    public void ARefusedUseShowsItsBoxAndSendsNothing(object rig, int box)
    {
        var r = (Rig)rig;
        Assert.That(r.C.OnCallback("OnUseItem", Array.Empty<object>()), Is.True);
        Assert.That((r.Boxes.Single(), r.Used.Count, r.C.ItemUid), Is.EqualTo(((box, 0, false, ""), 0, Uid)));
    }

    [Test]
    public void TheChecksRunInTheClientsOrder()
    {
        var r = new Rig(Package("other"), home: false, owner: false, plot: null);
        r.C.OnUseItem();
        Assert.That(r.Boxes.Single().Id, Is.EqualTo(0xb8e), "the home field first");
        r = new Rig(Package("other"), owner: false, plot: null);
        r.C.OnUseItem();
        Assert.That(r.Boxes.Single().Id, Is.EqualTo(0xb8f), "the package before the owner");
        r = new Rig(Package(), owner: false, plot: null);
        r.C.OnUseItem();
        Assert.That(r.Boxes.Single().Id, Is.EqualTo(0xb90), "the owner before the map");
    }

    [TestCase("10x5", 10, 10, TestName = "FewerThanThreeParts")]
    [TestCase("11x5x10", 10, 10, TestName = "WiderThanTheHouse")]
    [TestCase("10x5x11", 10, 10, TestName = "LongerThanTheHouse")]
    [TestCase("10x5x10", 265, 10, TestName = "TheWidthIsAByte")]
    public void ASizeThatDoesNotFitAsksYesOrNo(string package, int w, int l)
    {
        var r = new Rig(Package(), package: package, w: w, l: l);
        r.C.OnUseItem();
        Assert.That((r.Boxes.Single(), r.Used.Count), Is.EqualTo(((0xb9d, 1, true, "indoorSizeDifferent"), 0)));
    }

    [Test]
    public void AHouseWithCubesAsksYesOrNoAndAFittingEmptyOneUsesTheItemWithFalse()
    {
        var r = new Rig(Package(), package: "8x5x9", empty: false);
        r.C.OnUseItem();
        Assert.That(r.Boxes.Single(), Is.EqualTo((0xb9e, 1, true, "indoorEmpty")), "the middle part is not compared");
        r = new Rig(Package(), package: "8x99x9");
        r.C.OnUseItem();
        Assert.That((r.Boxes.Count, r.Used.Single()), Is.EqualTo((0, (Uid, "false"))));
        Assert.That(new Rig(null).C.OnCallback("onuseitem", Array.Empty<object>()), Is.True, "compared without case");
    }

    [TestCase(0, "indoorSizeDifferent", true)]
    [TestCase(0, "indoorEmpty", true)]
    [TestCase(1, "indoorEmpty", false)]
    [TestCase(0, "other", false)]
    public void TheYesOfASizeBoxUsesTheItemWithTrueAndAnyAnswerCloses(int button, string tag, bool used)
    {
        var r = new Rig(Package());
        Assert.That(r.C.OnMessageBox(null, button, tag), Is.False, "the box closes");
        Assert.That((r.Used.Count == 1 && r.Used[0] == (Uid, "true"), r.C.ItemUid), Is.EqualTo((used, 0L)));
    }

    [Test]
    public void SetDataFormatsTheNameAndTheSizeAndNeedsThePackage()
    {
        var r = new Rig(Package(), package: "10x5x10");
        Assert.That(r.C.Data(), Is.EqualTo(("m.swf", "t6ed name", "t6ee", "t6ef", "t6f0 10x5x10")));
        Assert.That(new Rig(Package("other")).C.Data(), Is.Null);
    }

    [Test]
    public void ThePackageReaderTakesTheRootsIndoorSize()
    {
        static byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);
        Assert.That(UgcMapPackages.Parse(B("<ugcmap indoorSizeType=\"10x5x10\"><cube/></ugcmap>")), Is.EqualTo("10x5x10"));
        Assert.That(UgcMapPackages.Parse(B("<ugcmap/>")), Is.EqualTo(""), "no attribute: empty");
        Assert.That(UgcMapPackages.Parse(B("<other indoorSizeType=\"1x1x1\"/>")), Is.Null, "no ugcmap root");
        Assert.That(InteriorBuildDialogController.Split("10xx5x 3"), Is.EqualTo(new[] { 10, 5, 3 }));
    }

    // ---- the data and the movie -------------------------------------------------------------------------------------------------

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

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static (ItemData Item, string Size) RealPackage(PackSet packs, GameTables tables)
    {
        var reader = new UgcMapPackages(packs);
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (tables.Items.Get(id) is { HasFunction: true, FunctionName: "UGCMapPackage" } d && d.FunctionArgs.Count > 0
                && reader.IndoorSizeType(d.FunctionArgs[0]) is { Length: > 0 } size)
                return (d, size);
        return (null, null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ARealPackageItemOpensTheMovieWithItsSizeAndTheUseSendsFalse(string set)
    {
        var (packs, src) = Data();
        var tables = new GameTables(packs, "en");
        var (data, size) = RealPackage(packs, tables);
        Assert.That(data, Is.Not.Null, "a UGCMapPackage item whose exported package has an indoor size");
        Assert.That(InteriorBuildDialogController.Split(size).Count, Is.GreaterThanOrEqualTo(3), size);
        var item = Item.Create(data, 1); item.Uid = Uid;
        var used = new List<(long, string)>();
        var reader = new UgcMapPackages(packs);
        var c = new InteriorBuildDialogController
        {
            Find = uid => uid == Uid ? item : null,
            PackageIndoorSize = reader.IndoorSizeType,
            FieldIsHome = () => true,
            OwnsHouse = () => true,
            PlotIndoorSize = () => size,
            HouseSize = () => (99, 99),
            HouseEmpty = () => true,
            UseItem = (u, a) => used.Add((u, a)),
            ItemName = _ => "pkg",
        };
        c.SetItem(Uid);
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, "setData runs without an error");
        var d = c.Data().Value;
        Assert.That(d.InstallDesc, Does.Contain(size), "installDesc carries the package size");
        Assert.That(d.PackageName, Does.Contain("pkg"));

        Assert.That(c.OnCallback("OnUseItem", Array.Empty<object>()), Is.True);
        Assert.That(used.Single(), Is.EqualTo((Uid, "false")));
        for (int i = 0; i < 60; i++) p.Tick();   // the close tween
        Assert.That((c.IsClosed, c.ItemUid), Is.EqualTo((true, 0L)));
        Assert.That(c.OnCallback("OnOther", Array.Empty<object>()), Is.False);
    }

    [Test]
    [GameData]
    public void DefaultItemNameUsesClientFormatForUgcLook()
    {
        // UIInteriorBuildDialog::FUN_140f4b4c0 (uiinteriorbuilddialog.cpp:179) formats packageName with spItem->FUN_140527b10()
        // (ItemTooltip.FormatName), which returns a UGC look's custom item name when m_n30 and an item/ or blueprint/ url are set.
        var (packs, src) = Data();
        var tables = new GameTables(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var data = new ItemData { Id = 20000001, Movie = "m.swf", FunctionName = "UGCMapPackage" };
        data.FunctionArgs.Add("pkg");
        var item = Item.Create(data, 1);
        item.Uid = Uid;
        item.Record = new Ms2.Net.Packets.EquipItem
        {
            Id = data.Id,
            Uid = Uid,
            HasUgc = true,
            Ugc = new Ms2.Net.Packets.UgcLook { ItemName = "Custom Home", Flag30 = 1, Url = "blueprint/ms2/01/0/1.m2u" },
        };
        var c = new InteriorBuildDialogController
        {
            Find = uid => uid == Uid ? item : null,
            PackageIndoorSize = n => n == "pkg" ? "10x5x10" : null,
            Text = id => id == 0x6ed ? "pkg {0}" : "t",
        };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        c.SetItem(Uid);
        var d = c.Data().Value;
        Assert.That(d.PackageName, Is.EqualTo("pkg Custom Home"));
    }
}
