using System;
using System.Collections.Generic;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CUGCBuildValidatorCli as FUN_1410ae380 (@0x1410ae380, cubecraft_2.cpp:1336-1404) reaches it: vfunc_36 (build, @0x140880a00,
/// ugcbuildvalidator.cpp:250-279) and vfunc_38 (replace, @0x140880e30, :312-339). One test per error code: the house below
/// passes every rule, each test breaks one.
/// </summary>
[DataFixture]
public class CubeBuildValidatorTests
{
    const long Acct = 1001, Other = 2002;
    // a ground floor item (subtype 3: kind 1), an object (subtype 5: kind 4), a building (subtype 4: kind 2)
    const int Floor = 50100001, Obj = 50200001, Building = 50300001, Unknown = 50999999;
    const int NpcObj = 7001, TriggerObj = 7002, DollObj = 7003, BankObj = 7004, BreedObj = 7005, FarmObj = 7006, NurtureObj = 7007, InstallNpcObj = 7008;

    Dictionary<int, ItemData> items;
    Dictionary<int, ObjectData> objects;
    CubeCellMap map;
    CubeBuildContext c;
    string housingXml, priceXml;

    static ItemData Data(int id, int subtype, int space = 3, int type = 0) =>
        new() { Id = id, Type = type, Subtype = subtype, InstallSpace = space };

    static ObjectData Object(int controlType, int uiFunction = 0)
    {
        var o = new ObjectData();
        o.Cube.Enabled = true;
        o.Cube.ControlType = controlType;
        o.Cube.UiFunction = uiFunction;
        return o;
    }

    static CubeItemInfo Item(int id, long uid = 0) => new() { ItemId = id, InstanceId = uid, Count = 1 };

    [SetUp]
    public void SetUp()
    {
        items = new Dictionary<int, ItemData>
        {
            [Floor] = Data(Floor, 3),
            [Obj] = Data(Obj, 5),
            [Building] = Data(Building, 4),
        };
        objects = new Dictionary<int, ObjectData>
        {
            [NpcObj] = Object(4),
            [TriggerObj] = Object(3, 1),
            [DollObj] = Object(3, 2),
            [BankObj] = Object(3, 4),
            [BreedObj] = Object(7),
            [FarmObj] = Object(8),
            [NurtureObj] = Object(0xd),
            [InstallNpcObj] = Object(0xb),
        };
        map = new CubeCellMap { ItemDataOf = Get };
        // a 10 x 10 house floor at z 0, group 1, floor 0, owned by the pc
        for (int x = 0; x < 10; x++)
            for (int y = 0; y < 10; y++)
                map.AddMapCube((x, y, 0), new Vector3(x * 150, y * 150, 0), new CubeTraits { Kind = 1, Group = 1, Stackable = 7 });
        map.SetHome(Acct, 10, 5, hasInfo: true);
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Acct) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        var housing = new HousingState();
        housing.Apply(new ResponseCubeHouseOwner(Acct, Acct, 0, 0), Acct);
        housingXml = $"<housing id=\"{Floor}\"/><housing id=\"{Obj}\"/><housing id=\"{Building}\"/>";
        priceXml = $"<key id=\"{Floor}\" ugcHousingBuy=\"1\"/><key id=\"{Obj}\" ugcHousingBuy=\"1\"/><key id=\"{Building}\" ugcHousingBuy=\"1\"/>";
        c = new CubeBuildContext
        {
            HasLocalPc = true,
            AccountId = Acct,
            HasCraft = true,
            CraftMode = 0,
            Cubes = map,
            ItemDataOf = Get,
            ObjectDataOf = id => objects.TryGetValue(id, out var o) ? o : null,
            HasField = true,
            IndoorMask = 2,
            FieldIsHome = true,
            Housing = housing,
            ConstructionUnlocked = false,
        };
        Reload();
    }

    ItemData Get(int id) => items.TryGetValue(id, out var d) ? d : null;

    // the housing and price tables from housingXml / priceXml, the lock reading the same housing table
    void Reload(string extraHousing = "", string extraPrice = "")
    {
        var t = new HousingTable(XDocument.Parse($"<ms2>{housingXml}{extraHousing}</ms2>"), XDocument.Parse($"<ms2>{priceXml}{extraPrice}</ms2>"));
        c.Table = t;
        c.Locks = new CubeLock { Housing = t, State = c.Housing };
    }

    // an item of the given install object
    int AddFunctionItem(int id, int objCode, int maid = 0, int space = 3)
    {
        items[id] = new ItemData { Id = id, Subtype = 5, InstallSpace = space, InstallObjCode = objCode, MaidElementId = maid };
        housingXml += $"<housing id=\"{id}\"/>";
        priceXml += $"<key id=\"{id}\" ugcHousingBuy=\"1\"/>";
        Reload();
        return id;
    }

    void Place((int X, int Y, int Z) cell, int itemId, int group = 1, int house = 0, float rotation = 0) =>
        Assert.That(map.Place(CubeCell.Key(cell.X, cell.Y, cell.Z), Item(itemId), id => items.ContainsKey(id), rotation, group, 0, house), Is.True);

    static readonly (int, int, int) Cell = (2, 2, 1);

    static void IsFail(CubeBuildResult r, int code, bool certain = true)
    {
        Assert.That(r.Outcome, Is.EqualTo(CubeBuildOutcome.Fail), r.ToString());
        Assert.That(r.Code, Is.EqualTo(code), r.ToString());
        Assert.That(r.CodeCertain, Is.EqualTo(certain), r.ToString());
    }

    static void IsOpen(CubeBuildResult r, string reason)
    {
        Assert.That(r.Outcome, Is.EqualTo(CubeBuildOutcome.Open), r.ToString());
        Assert.That(r.OpenReason, Is.SameAs(reason));
    }

    // ---- the house passes ----

    [Test]
    public void AnObjectOnTheOwnFloorPasses()
    {
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Outcome, Is.EqualTo(CubeBuildOutcome.Pass));
        Assert.That(CubeBuildValidator.Build(c, (9, 9, 1), Item(Floor)).Outcome, Is.EqualTo(CubeBuildOutcome.Pass));
    }

    // ---- vfunc_1: 0x2a, 3, 0x33 ----

    [Test]
    public void NoItemIs0x2a()
    {
        IsFail(CubeBuildValidator.Build(c, Cell, null), 0x2a);
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), null), 0x2a);
    }

    [Test]
    public void NoItemDataIs3()
    {
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Unknown)), 3);
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Unknown)), 3);
    }

    [Test]
    public void NoLocalPcIs0x33()
    {
        c.HasLocalPc = false;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x33);
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor)), 0x33);
    }

    // ---- vfunc_36: 2 and 7; vfunc_38: 0x1c ----

    [Test]
    public void ABuildOnAHeldCellIs2()
    {
        IsFail(CubeBuildValidator.Build(c, (2, 2, 0), Item(Obj)), 2);
    }

    [Test]
    public void ABuildWithNothingToStandOnIs7()
    {
        // FUN_1410b8790 looks height + 1 cells down (z 8 .. 3 here): no cube with a group
        IsFail(CubeBuildValidator.Build(c, (2, 2, 8), Item(Obj)), 7);
        // and off the floor
        IsFail(CubeBuildValidator.Build(c, (20, 20, 1), Item(Obj)), 7);
    }

    [Test]
    public void AReplaceOnAnEmptyCellIs0x1c()
    {
        IsFail(CubeBuildValidator.Replace(c, Cell, Item(Obj)), 0x1c);
    }

    // ---- vfunc_10 / vfunc_11: 8 ----

    [Test]
    public void AnotherOwnersPlotIs8()
    {
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Other) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 8);
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor)), 8);
        // a massive construction passes
        c.Massive = true;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
    }

    [Test]
    public void TheHouseOwnersPlotPasses()
    {
        // IsHousingOwner: in a house whose owner is the plot's owner
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Other) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        c.Housing.Apply(new ResponseCubeHouseOwner(Acct, Other, 0, 0), Acct);
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
    }

    [Test]
    public void TheSecondOwnerOutsideTheOwnersHouseIsOpenWithoutTheUgcMaps()
    {
        // FUN_140930d20 counts only in an admin-only group (FUN_1410d55d0); no table: open
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Other) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        c.Housing.Apply(new ResponseCubeSecondOwner(Acct, Other), Acct);
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenAdminOnly);
    }

    const int Field = 2000001, HouseMap = 62000000;

    // the field's groups 1 (admin-only) and 2, and the house map's group 1 (not)
    void UgcMaps(bool group1Admin = true) => c.UgcMaps = new UgcMapTable(new Dictionary<int, XDocument>
    {
        [Field] = XDocument.Parse($"<ugcmap><group no=\"1\" adminOnly=\"{(group1Admin ? 1 : 0)}\"/><group no=\"2\" adminOnly=\"0\"/></ugcmap>"),
        [HouseMap] = XDocument.Parse("<ugcmap><group no=\"1\" adminOnly=\"0\"/></ugcmap>"),
    });

    [Test]
    public void TheSecondOwnerPassesInAnAdminOnlyGroupAndElseIs8()
    {
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Other) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        c.Housing.Apply(new ResponseCubeSecondOwner(Acct, Other), Acct);
        UgcMaps();
        // outdoors the field's group of the cube under the cell (group 1, admin-only)
        c.IndoorMask = 1;
        c.FieldId = Field;
        { var r0 = CubeBuildValidator.Build(c, Cell, Item(Obj)); Assert.That(r0.Passes, Is.True, r0.ToString()); }
        UgcMaps(group1Admin: false);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 8);
        // indoors the house's own pair (f1b8, f1b4), not the cube's group
        UgcMaps();
        c.IndoorMask = 2;
        c.HomeUgcMap = Field;
        c.HomeUgcGroup = 2;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 8);
        c.HomeUgcGroup = 1;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
    }

    [Test]
    public void TheAdminOnlyGroupIsTheHousesPairIndoorsAndTheFieldsGroupOutdoors()
    {
        Assert.That(c.IsAdminOnlyGroup(1), Is.Null, "no table");
        UgcMaps();
        c.IndoorMask = 1;
        c.FieldId = Field;
        Assert.That(c.IsAdminOnlyGroup(1), Is.True);
        Assert.That(c.IsAdminOnlyGroup(2), Is.False);
        Assert.That(c.IsAdminOnlyGroup(3), Is.False, "no group");
        c.IndoorMask = 4;
        c.HomeUgcMap = HouseMap;
        c.HomeUgcGroup = 1;
        Assert.That(c.IsAdminOnlyGroup(1), Is.False, "indoors the house's pair");
        c.HomeUgcMap = Field;
        Assert.That(c.IsAdminOnlyGroup(2), Is.True, "indoors the group argument is not read");
    }

    [Test]
    public void TheReplaceReadsTheOwnerOfTheCubeAtTheCell()
    {
        // vfunc_11: the cube at the cell's group 2 (another owner), not the floor under it
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(2, 0, "", Other) }, Array.Empty<LoadCubesPlots.PlotSale>()));
        Place(Cell, Obj, group: 2);
        IsFail(CubeBuildValidator.Replace(c, Cell, Item(Building)), 8);
    }

    // ---- vfunc_32: 0x62 ----

    [Test]
    public void ATextureItemWithoutAnUploadedLookIs0x62()
    {
        items[Obj].UccMesh = "ucc.nif";
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x62);
        var withLook = Item(Obj);
        withLook.Look = new UgcLook { Uid = 5, Value34 = (int)Acct };
        Assert.That(CubeBuildValidator.Build(c, Cell, withLook).Passes, Is.True);
    }

    // ---- vfunc_3: 0x5b ----

    [Test]
    public void AnItemWithoutAHousingRowIs0x5b()
    {
        items[NpcObj] = Data(NpcObj, 5);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(NpcObj)), 0x5b);
    }

    [Test]
    public void AnItemWithoutAPriceLeavesTheStockOpen()
    {
        priceXml = "";
        Reload();
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenStock);
        c.Table = null;
        c.Locks = null;
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenHousingTable);
    }

    [Test]
    public void AnItemWithoutAPriceNeedsOnePieceMoreThanStands()
    {
        priceXml = "";
        Reload();
        var stock = c.Stock = new Hud.FurnishingStock();
        FurnishingStorage Stored(long uid) => new(3, 0, Obj, uid, 1, 0, new EquipItem { Amount = 1 }, 0);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5b);
        // one in the storage, none placed
        stock.Apply(Stored(70));
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Fails, Is.False);
        // it is placed: the storage has none left, the stock counts the one that stands
        stock.Apply(new FurnishingStorage(4, 0, 0, 70, 0, 0, null, 0));
        stock.Apply(new FurnishingInventory(1, Obj, 71, 1, false, null, 0));
        map.Place(CubeCell.Key(7, 7, 1), Item(Obj), _ => true);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5b);
        // a second one bought
        stock.Apply(Stored(72));
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Fails, Is.False);
        int counts = c.Furnishings.Counts;
        for (int i = 0; i < 50; i++) CubeBuildValidator.Build(c, Cell, Item(Obj));
        Assert.That(c.Furnishings.Counts, Is.EqualTo(counts), "counted again only after a change");
        stock.Clear();
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5b);
    }

    // ---- vfunc_6: 0x5f ----

    [TestCase(TriggerObj, 0)]
    [TestCase(DollObj, 0)]
    [TestCase(BankObj, 0)]
    [TestCase(BreedObj, 0)]
    [TestCase(FarmObj, 0)]
    [TestCase(NpcObj, 9)]
    public void AFunctionCubeInAMassiveConstructionIs0x5f(int objCode, int maid)
    {
        int id = AddFunctionItem(60000000 + objCode, objCode, maid);
        c.Massive = true;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(id)), 0x5f);
        // outside one the admin-only group flag decides; without the table it is open
        c.Massive = false;
        var r = CubeBuildValidator.Build(c, Cell, Item(id));
        Assert.That(r.Outcome, Is.Not.EqualTo(CubeBuildOutcome.Pass));
        Assert.That(r.OpenReason, Is.SameAs(CubeBuildValidator.OpenAdminOnly));
    }

    [Test]
    public void AFunctionCubeInAnAdminOnlyGroupIs0x5f()
    {
        int id = AddFunctionItem(60000000 + TriggerObj, TriggerObj);
        UgcMaps();
        c.IndoorMask = 1;
        c.FieldId = Field;
        // the cube under the cell is group 1 (admin-only)
        IsFail(CubeBuildValidator.Build(c, Cell, Item(id)), 0x5f);
        UgcMaps(group1Admin: false);
        // past the area rule; outdoors the next stop is the install quota (FUN_1410d27c0): the group's row allows none
        IsFail(CubeBuildValidator.Build(c, Cell, Item(id)), 0x4b);
        // the replace: FUN_1410b8790 from the cell finds the cell's own cube, so its group decides
        UgcMaps();
        Place(Cell, Obj, group: 1);
        IsFail(CubeBuildValidator.Replace(c, Cell, Item(id)), 0x5f);
    }

    [Test]
    public void ANpcCubeWithoutAMaidIsNoFunctionCubeForTheArea()
    {
        int id = AddFunctionItem(60000001, NpcObj, maid: 0);
        c.Massive = true;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(id)).Passes, Is.True);
    }

    // ---- vfunc_4: 6 ----

    [Test]
    public void AnItemWhoseSpaceLacksTheFieldsIs6()
    {
        items[Obj].InstallSpace = 1;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 6);
        items[Obj].InstallSpace = 3;
        c.HasField = false;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 6);
    }

    [Test]
    public void NoServerChannelOutsideAHomeIs6()
    {
        c.NoServerChannel = true;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
        c.FieldIsHome = false;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 6);
    }

    // ---- vfunc_8: 0x2c ----

    [Test]
    public void ACellOutsideTheAreaIs0x2c()
    {
        // a map cube past the area box (added after the box was set) to stand on; the support search (FUN_1410b8790)
        // takes only map cubes (f2b8)
        map.AddMapCube((15, 2, 0), new Vector3(15 * 150, 2 * 150, 0), new CubeTraits { Kind = 1, Group = 1 });
        IsFail(CubeBuildValidator.Build(c, (15, 2, 1), Item(Obj)), 0x2c);
        IsFail(CubeBuildValidator.Replace(c, (15, 2, 0), Item(Floor)), 0x2c);
    }

    // ---- vfunc_7: 0x2b ----

    [Test]
    public void ACellAboveTheBuildHeightIs0x2b()
    {
        // a map object cube (not ground) 5 under the cell: the support, and its cell one lower is 6 under it
        map.AddMapCube((3, 3, 1), new Vector3(3 * 150, 3 * 150, 150), new CubeTraits { Kind = 4, Group = 1 });
        IsFail(CubeBuildValidator.Build(c, (3, 3, 6), Item(Obj)), 0x2b);
        Assert.That(CubeBuildValidator.Build(c, (3, 3, 5), Item(Obj)).Passes, Is.True);
        // a placed cube is no support (FUN_1410b8790 tests f2b8): the search from z 7 goes the house height (5) + 1 cells
        // down past the placed cube at z 2 and finds nothing, so vfunc_34 fails (7)
        Place((3, 3, 2), Obj);
        IsFail(CubeBuildValidator.Build(c, (3, 3, 7), Item(Obj)), 7);
    }

    [Test]
    public void TheOutdoorHeightIsOpenWithoutTheUgcMaps()
    {
        c.IndoorMask = 1;
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenHeight);
    }

    [Test]
    public void TheOutdoorHeightIsTheFieldGroupsHeightLimit()
    {
        // the house height (5) is indoors only; outdoors the field's group 1 limit (2), and no limit (0) passes
        c.IndoorMask = 1;
        c.FieldId = Field;
        c.UgcMaps = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [Field] = XDocument.Parse("<ugcmap><group no=\"1\" heightLimit=\"2\"/></ugcmap>"),
        });
        Assert.That(CubeBuildValidator.Build(c, (3, 3, 2), Item(Obj)).Passes, Is.True);
        IsFail(CubeBuildValidator.Build(c, (3, 3, 3), Item(Obj)), 0x2b);
        c.UgcMaps = new UgcMapTable(new Dictionary<int, XDocument> { [Field] = XDocument.Parse("<ugcmap><group no=\"1\"/></ugcmap>") });
        Assert.That(CubeBuildValidator.Build(c, (3, 3, 3), Item(Obj)).Passes, Is.True);
        // no map for the field: 0, passes
        c.FieldId = Field + 1;
        Assert.That(CubeBuildValidator.Build(c, (3, 3, 3), Item(Obj)).Passes, Is.True);
    }

    // ---- vfunc_29 / vfunc_31: 0x3d / 0x3f ----

    [Test]
    public void ACannotStackAttachItemUnderAnAttachableCubeIs0x3dOr0x3f()
    {
        items[Building].InstallAttachable = 4;
        Place((2, 2, 2), Building);
        items[Obj].InstallCannotStackAttach = 1;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x3d);
        // the replace: an attachable cube above a floor cell, a floor item that stacks everything (vfunc_13's 0x1f
        // comes before vfunc_31) and cannot stack-attach
        map.AddMapCube(CubeCell.Key(4, 4, 1), new CubeTraits { Kind = 1, Group = 1, Attachable = 1 });
        items[Floor].InstallStackable = 7;
        Assert.That(CubeBuildValidator.Replace(c, (4, 4, 0), Item(Floor)).Passes, Is.True);
        items[Floor].InstallCannotStackAttach = 1;
        IsFail(CubeBuildValidator.Replace(c, (4, 4, 0), Item(Floor)), 0x3f);
    }

    // ---- vfunc_13 (replace): 0x1d, 0x3a, 0x1e, 0x1f ----

    [Test]
    public void AReplaceOfAnotherKindIs0x1d()
    {
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Obj)), 0x1d);
    }

    [Test]
    public void AnUnchangeableCubeOrItemIs0x3a()
    {
        items[Floor].InstallUnchangeable = 1;
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor)), 0x3a);
        items[Floor].InstallUnchangeable = 0;
        map.AddMapCube(CubeCell.Key(4, 4, 1), new CubeTraits { Kind = 1, Group = 1, Unchangeable = 1 });
        IsFail(CubeBuildValidator.Replace(c, (4, 4, 1), Item(Floor)), 0x3a);
    }

    [Test]
    public void AWallWithAttachedCubesNeedsAWallItemTheyAttachTo()
    {
        int wall = CubeCell.Key(5, 5, 1);
        map.AddMapCube(wall, new CubeTraits { Kind = 2, Group = 1, Wall = 1, Stackable = 7 });
        items[Obj].InstallAttachable = 1;   // attaches to ground only
        Place((5, 6, 1), Obj, house: wall);
        Assert.That(map.HasAttached(wall), Is.True);
        IsFail(CubeBuildValidator.Replace(c, (5, 5, 1), Item(Building)), 0x1e);
        items[Building].InstallWall = 1;
        IsFail(CubeBuildValidator.Replace(c, (5, 5, 1), Item(Building)), 0x1e);
        // an attached cube that attaches to buildings passes
        items[Obj].InstallAttachable = 2;
        Assert.That(map.RemoveCube(CubeCell.Key(5, 6, 1), keep: false), Is.True);
        Place((5, 6, 1), Obj, house: wall);
        Assert.That(CubeBuildValidator.Replace(c, (5, 5, 1), Item(Building)).Passes, Is.True);
    }

    [Test]
    public void APlayersAttachableCubeIsNotReplaced()
    {
        items[Obj].InstallAttachable = 1;
        Place(Cell, Obj);
        int other = AddFunctionItem(60000002, 0);
        IsFail(CubeBuildValidator.Replace(c, Cell, Item(other)), 0x1d);
    }

    [Test]
    public void ACubeAboveThatDoesNotStackIs0x1f()
    {
        Place(Cell, Obj);
        // the floor item stacks buildings only; an object stands above the floor cell
        items[Floor].InstallStackable = 2;
        IsFail(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor)), 0x1f);
        items[Floor].InstallStackable = 4;
        Assert.That(CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor)).Passes, Is.True);
    }

    /// <summary>
    /// Every item of the data whose stackable or stackableD differs, against the file's own two values: the GMS2 client takes
    /// stackableD on a field of indoor type 2 (ItemInstallData @0x140352990 with side 4, ugcbuildvalidator.cpp:616-621), stackable
    /// elsewhere; the KMS client has stackable only.
    /// </summary>
    [Test, GameData]
    public void WhatMayStandOnAnItemFollowsTheFieldsKind()
    {
        var packs = TestData.Packs(DataSets.Dir());
        bool gms2 = !DataSets.HoldsKmsData;
        var table = GameTables.Shared(packs, "en").Items;
        var rows = new List<(int Id, int Stackable, int StackableD, XElement Install)>();
        foreach (var entry in packs.List("Xml").Where(e => e.EndsWith(".xml", StringComparison.Ordinal)
                     && (gms2 ? e.StartsWith("item/5/", StringComparison.Ordinal) : e.StartsWith("itemdata/50", StringComparison.Ordinal))))
        {
            var raw = packs.Read("Xml", entry);
            if (!System.Text.Encoding.UTF8.GetString(raw).Contains("stackable")) continue;
            foreach (var e in GameStrings.Parse(raw).Descendants("install"))
            {
                int S(string a) => int.TryParse((string)e.Attribute(a), out int v) ? v : 0;
                int id = gms2 ? int.Parse(System.IO.Path.GetFileNameWithoutExtension(entry)) : int.Parse((string)e.Ancestors().First(x => x.Attribute("id") != null).Attribute("id"));
                if (S("stackable") != S("stackableD")) rows.Add((id, S("stackable"), S("stackableD"), e));
            }
        }
        TestContext.Progress.WriteLine($"stackable is not stackableD ({DataSets.Name}): {rows.Count} items");
        Assert.That(rows, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var (id, stackable, stackableD, install) in rows)
            {
                if (table.Get(id) is { } read) Assert.That(read.InstallStackable, Is.EqualTo(stackable), $"item {id}");
                SetUp();
                // the item's own install block on a floor item that every other rule passes
                var d = ItemData.Load(Floor, new XElement("e", install));
                d.Subtype = 3; d.InstallSpace = 7; d.InstallUnchangeable = 0;
                if (gms2) d.FillGms2File();
                items[Floor] = d;
                Place(Cell, Obj);   // an object: kind 4
                foreach (int mask in new[] { 2, 4 })
                {
                    c.IndoorMask = mask;
                    bool stacks = ((gms2 && mask == 4 ? stackableD : stackable) & 4) != 0;
                    var r = CubeBuildValidator.Replace(c, (2, 2, 0), Item(Floor));
                    Assert.That((r.Passes, r.Outcome == CubeBuildOutcome.Fail ? r.Code : 0), Is.EqualTo((stacks, stacks ? 0 : 0x1f)), $"item {id}, field mask {mask}: {r}");
                }
            }
        });
    }

    // ---- vfunc_9: quotas, plot modes 1 and 3 ----

    [Test]
    public void WithoutTheUgcMapTableTheInstallQuotasAreOpen()
    {
        items[Obj].Type = 6;
        items[Obj].Subtype = 4;
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenQuota);
    }

    // the house map's row with the same limit for every kind, the field the house
    void HouseLimits(int limit)
    {
        c.UgcMaps = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [HouseMap] = XDocument.Parse($"<ugcmap><group no=\"1\" adminOnly=\"0\" installableBuildingCount=\"{limit}\" "
                + $"maidCount=\"{limit}\" triggerCount=\"{limit}\" installNpcCount=\"{limit}\"/></ugcmap>"),
        });
        c.FieldId = c.HomeUgcMap = HouseMap;
        c.HomeUgcGroup = 1;
    }

    int Limited(string kind)
    {
        switch (kind)
        {
            case "building":
                items[Building].Type = 6;
                return Building;
            case "maid": return AddFunctionItem(60000011, NpcObj, maid: 3);
            case "trigger tool": return AddFunctionItem(60000012, TriggerObj);
            default: return AddFunctionItem(60000013, InstallNpcObj);
        }
    }

    // CMIS FUN_1410d27c0 through vfunc_9 (:610-632) and vfunc_25 (:1089-1094): room only while the limit is above the count
    [TestCase("building", 0x2d)]
    [TestCase("maid", 0x40)]
    [TestCase("trigger tool", 0x4b)]
    [TestCase("install npc", 99)]
    public void AtThePlotsLimitTheKindIsRefused(string kind, int code)
    {
        int id = Limited(kind);
        HouseLimits(2);
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(id)), Is.EqualTo(1), "none placed");
        Place((5, 5, 1), id);
        Place((7, 7, 1), Obj);
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(id)), Is.EqualTo(1), "one of two placed");
        Place((6, 5, 1), id);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(id)), code);
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(id)), Is.EqualTo(0), "the guide takes the refused look");
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.EqualTo(1), "another kind still has room");
        Assert.That(map.RemoveCube(CubeCell.Key(5, 5, 1), keep: false), Is.True);
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(id)), Is.EqualTo(1), "one left the plot");
        HouseLimits(0);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(id)), code);
    }

    // every answer that changes what stands on the plot moves the count (scenestategame.cpp's OnResponseCube 0xa, 0xc, 0xf and
    // OnLoadCubes 0), whoever asked for it: a builder's undo, a loaded design and another player's step are these same answers
    [TestCase("building")]
    [TestCase("maid")]
    [TestCase("trigger tool")]
    [TestCase("install npc")]
    public void EachAnswerThatChangesThePlotMovesTheCount(string kind)
    {
        int id = Limited(kind);
        HouseLimits(2);
        int mode = kind switch { "building" => CubePlaceLimits.Building, "maid" => CubePlaceLimits.Maid,
            "trigger tool" => CubePlaceLimits.TriggerTool, _ => CubePlaceLimits.InstallNpc };
        bool? Room() => c.Limits.HasRoom(c, mode);
        int a = CubeCell.Key(5, 5, 1), b = CubeCell.Key(6, 5, 1);
        Place((5, 5, 1), id);
        Place((6, 5, 1), Obj);
        Assert.That(Room(), Is.True, "one of two");
        Assert.That(map.Replace(b, Item(id), items.ContainsKey), Is.True);
        Assert.That(Room(), Is.False, "another cube became the kind");
        Assert.That(map.Replace(a, Item(Obj), items.ContainsKey), Is.True);
        Assert.That(Room(), Is.True, "one of the kind became another cube");
        Assert.That(map.Replace(a, Item(id), items.ContainsKey), Is.True);
        Assert.That(Room(), Is.False, "the replace undone");
        Place((7, 5, 1), id);
        Assert.That(Room(), Is.False, "above the limit (three of two)");
        Assert.That(map.RemoveCube(b), Is.True);
        Assert.That(Room(), Is.False, "back at the limit");
        Assert.That(map.RemoveCube(a), Is.True);
        Assert.That(Room(), Is.True);
        Place((5, 5, 1), id);
        Assert.That(Room(), Is.False, "the removal undone");
        // the plot of another account, the account's own again
        c.AccountId = Other;
        Assert.That(Room(), Is.False, "no own plot");
        Assert.That(map.RemoveCube(a), Is.True);
        c.AccountId = Acct;
        Assert.That(Room(), Is.True);
        // a wider area moves no cube and no group
        Assert.That(map.Apply(new ResponseCubeResize(ResponseCubeResize.ModeArea, 0, 12, null)), Is.True);
        Assert.That(Room(), Is.True);
        // another field's cubes
        c.Cubes = new CubeCellMap { ItemDataOf = Get };
        Assert.That(Room(), Is.False);
        c.Cubes = map;
        Assert.That(Room(), Is.True);
    }

    // fd8 holds a std::set<int>: a column with two of the group's cubes is counted from the lower one, whichever the map gave first
    [Test]
    public void AColumnIsCountedFromItsLowestCube()
    {
        int maid = Limited("maid");
        HouseLimits(1);
        map.AddMapCube((20, 20, 2), new Vector3(3000, 3000, 300), new CubeTraits { Kind = 1, Group = 1 });
        map.AddMapCube((20, 20, 0), new Vector3(3000, 3000, 0), new CubeTraits { Kind = 1, Group = 1 });
        Place((20, 20, 7), maid);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.True, "five cells above the ground end at 5");
        Place((20, 20, 1), maid);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.False);
    }

    // the housing window's numbers (uiugchousingpointdialog.cpp:335-337) are the same walk, not every cube of the field: a maid
    // on another plot and one above the build height do not count
    [TestCase("maid")]
    [TestCase("trigger tool")]
    [TestCase("install npc")]
    public void TheHousingWindowCountsTheOwnPlotAlone(string kind)
    {
        int id = Limited(kind);
        HouseLimits(3);
        int mode = kind switch { "maid" => CubePlaceLimits.Maid, "trigger tool" => CubePlaceLimits.TriggerTool, _ => CubePlaceLimits.InstallNpc };
        map.AddMapCube((40, 40, 0), new Vector3(6000, 6000, 0), new CubeTraits { Kind = 1, Group = 2 });
        Place((5, 5, 1), id);
        Place((6, 5, 1), id);
        Place((5, 5, 9), id);
        Place((40, 40, 1), id);
        (int, int) Of(long account) => CubePlaceLimits.CountOf(map, c.UgcMaps, account, c.FieldId, c.CubeMapId, c.IsIndoor, c.ItemDataOf, c.ObjectDataOf, mode);
        Assert.That(map.PlacedKeys, Has.Count.EqualTo(4));
        Assert.That(Of(Acct), Is.EqualTo((2, 3)));
        Assert.That(Of(Other), Is.EqualTo((0, 0)), "a visitor has no plot here");
        Assert.That(CubePlaceLimits.CountOf(null, c.UgcMaps, Acct, c.FieldId, c.CubeMapId, true, c.ItemDataOf, c.ObjectDataOf, mode), Is.EqualTo((0, 0)));
    }

    [Test]
    public void AMaidNeedsTheGroundRightUnderIt()
    {
        int maid = Limited("maid");
        HouseLimits(2);
        items[Obj].InstallStackable = 7;
        Place(Cell, Obj);
        IsFail(CubeBuildValidator.Build(c, (2, 2, 2), Item(maid)), 0x41);
        // an install npc without a maid id may stand there
        Assert.That(CubeBuildValidator.Build(c, (2, 2, 2), Item(Limited("install npc"))).Passes, Is.True);
    }

    [Test]
    public void AGuideStepWithoutAMapChangeCountsNothingAndAllocatesNothing()
    {
        int maid = Limited("maid");
        HouseLimits(2);
        var item = Item(maid);
        Place((5, 5, 1), maid);
        Assert.That(CubeBuildValidator.Check(c, Cell, item), Is.EqualTo(1));
        int walks = c.Limits.Walks;
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) CubeBuildValidator.Check(c, (i % 10, 3, 1), item);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
        Assert.That(c.Limits.Walks, Is.EqualTo(walks), "no walk without a change");
        // each kind of change is seen: a cube in, a cube hidden, the owner gone
        Place((6, 5, 1), maid);
        Assert.That(CubeBuildValidator.Check(c, Cell, item), Is.EqualTo(0));
        Assert.That(c.Limits.Walks, Is.EqualTo(walks + 1));
        Assert.That(map.SendAway(CubeCell.Key(6, 5, 1), 5000, 0), Is.True);
        Assert.That(CubeBuildValidator.Check(c, Cell, item), Is.EqualTo(1), "GetCubeAtCell misses a hidden cube");
        Assert.That(map.TickAway(6000), Is.EqualTo(1));
        Assert.That(CubeBuildValidator.Check(c, Cell, item), Is.EqualTo(0));
        map.SetHome(Acct, 10, 0, hasInfo: true);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.True, "no height, no cell counted");
        map.SetHome(Acct, 10, 5, hasInfo: true);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.False);
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeStates, new[] { (1, (byte)1) },
            Array.Empty<LoadCubesPlots.PlotOwner>(), Array.Empty<LoadCubesPlots.PlotSale>()));
        Assert.That(map.RemoveCube(CubeCell.Key(6, 5, 1), keep: false), Is.True);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.True);
        Assert.That(map.Plots.RemoveOwner(1, 0, _ => true), Is.True);
        Assert.That(c.Limits.HasRoom(c, CubePlaceLimits.Maid), Is.False, "no own plot, no room");
    }

    [Test]
    public void PlotMode1RefusesNpcsAndNurturingCubes()
    {
        map.SetHome(Acct, 10, 5, hasInfo: true, plotMode: 1);
        int npc = AddFunctionItem(60000003, NpcObj, maid: 3);
        // the npc's area rule (not kept) ran first, so its code is not certain
        IsFail(CubeBuildValidator.Build(c, Cell, Item(npc)), 0x5d, certain: false);
        int nurture = AddFunctionItem(60000004, NurtureObj);
        IsFail(CubeBuildValidator.Build(c, Cell, Item(nurture)), 0x65);
    }

    [Test]
    public void PlotMode3RefusesBlueprintItems()
    {
        map.SetHome(Acct, 10, 5, hasInfo: true, plotMode: 3);
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
        // doNotInstallBlueprint
        housingXml = $"<housing id=\"{Obj}\" doNotInstallBlueprint=\"true\"/>";
        Reload();
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5c);
        // not sold (ugcHousingBuy 0): the stock is open first, then 0x5c
        housingXml = $"<housing id=\"{Obj}\"/>";
        priceXml = $"<key id=\"{Obj}\" ugcHousingBuy=\"0\"/>";
        Reload();
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5c, certain: false);
        // no price row: IsHousingBuyable is already false, so 0x5c comes before 0x6b
        priceXml = "";
        Reload();
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x5c, certain: false);
        // a trophy
        housingXml = $"<housing id=\"{Obj}\" trophyID=\"23\"/>";
        priceXml = $"<key id=\"{Obj}\" ugcHousingBuy=\"1\"/>";
        Reload();
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 0x6c);
    }

    [Test]
    public void PlotMode3RefusesAnotherAccountsLook()
    {
        map.SetHome(Acct, 10, 5, hasInfo: true, plotMode: 3);
        var look = Item(Obj);
        look.Look = new UgcLook { Uid = 9, Value34 = (int)Other };
        IsFail(CubeBuildValidator.Build(c, Cell, look), 0x6f);
        look.Look.Value34 = (int)Acct;
        Assert.That(CubeBuildValidator.Build(c, Cell, look).Passes, Is.True);
    }

    // ---- vfunc_25: 0x40 ----

    [Test]
    public void AnNpcCubeOutdoorsOrOutsideAHomeIs0x40()
    {
        int npc = AddFunctionItem(60000005, NpcObj, space: 7);
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(npc)).Passes, Is.True);
        c.FieldIsHome = false;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(npc)), 0x40);
        c.FieldIsHome = true;
        c.IndoorMask = 4;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(npc)).Passes, Is.True);
        // outdoors the height is open first
        c.IndoorMask = 1;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(npc)), 0x40, certain: false);
        int installNpc = AddFunctionItem(60000006, InstallNpcObj, space: 7);
        c.IndoorMask = 2;
        c.FieldIsHome = false;
        var r = CubeBuildValidator.Build(c, Cell, Item(installNpc));
        Assert.That((r.Outcome, r.Code), Is.EqualTo((CubeBuildOutcome.Fail, 0x40)));
    }

    // ---- vfunc_2: 4 ----

    [Test]
    public void ALockedItemIs4()
    {
        // the housing level feature on and the item's interior level above the owner's grade
        housingXml = $"<housing id=\"{Obj}\" interiorLevel=\"3\"/>";
        Reload();
        c.Locks.IsFeatureEnabled = f => f == CubeLock.HousingLevelFeature;
        IsFail(CubeBuildValidator.Build(c, Cell, Item(Obj)), 4);
        c.ConstructionUnlocked = true;
        Assert.That(CubeBuildValidator.Build(c, Cell, Item(Obj)).Passes, Is.True);
        c.ConstructionUnlocked = null;
        IsOpen(CubeBuildValidator.Build(c, Cell, Item(Obj)), CubeBuildValidator.OpenLock);
    }

    // ---- FUN_1410ae380: the guide's m_nCheck ----

    [Test]
    public void CheckPicksBuildReplaceOrSame()
    {
        // no cube: build
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.EqualTo(1));
        Assert.That(CubeBuildValidator.Check(c, (2, 2, 8), Item(Obj)), Is.EqualTo(0));
        // another item: replace (kind 4 over the floor's kind 1)
        Assert.That(CubeBuildValidator.Check(c, (2, 2, 0), Item(Obj)), Is.EqualTo(0));
        Assert.That(CubeBuildValidator.Check(c, (2, 2, 0), Item(Floor)), Is.EqualTo(1));
        // the same item: 0
        Place(Cell, Obj);
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.EqualTo(0));
    }

    [Test]
    public void CheckKeepsItsValueWithoutDataOrWhenOpen()
    {
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Unknown)), Is.Null);
        c.ConstructionUnlocked = null;
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.Null);
        c.HasLocalPc = false;
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.Null);
    }

    [Test]
    public void CheckInLiftModeIsAlways1AndOtherModes0()
    {
        c.CraftMode = 2;
        Assert.That(CubeBuildValidator.Check(c, (2, 2, 8), Item(Unknown)), Is.EqualTo(1));
        c.CraftMode = 1;
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.EqualTo(0));
        c.CraftMode = 3;
        Assert.That(CubeBuildValidator.Check(c, Cell, Item(Obj)), Is.EqualTo(0));
    }

    [Test]
    public void ACheckAllocatesNothing()
    {
        var obj = Item(Obj);
        var floor = Item(Floor);
        Place((4, 4, 1), Obj);
        for (int i = 0; i < 3; i++)
        {
            CubeBuildValidator.Check(c, Cell, obj);
            CubeBuildValidator.Check(c, (2, 2, 0), floor);
            CubeBuildValidator.Check(c, (4, 4, 1), obj);
        }
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                CubeBuildValidator.Check(c, (i % 10, 2, 1), obj);
                CubeBuildValidator.Check(c, (i % 10, 3, 0), floor);
                CubeBuildValidator.Check(c, (4, 4, 1), obj);
            }
        }), Is.Zero);
    }

    // ---- the craft's guide: FUN_1410ae380 and CreateGuide ----

    sealed class Pc : ICubeCraftOwner
    {
        public ICubeCells Map;
        public bool IsLocal { get; set; } = true;
        public System.Numerics.Vector3 Point { get; set; }
        public float RotZ { get; set; }
        public float TargetYaw { get; set; }
        public int StateId { get; set; } = 1;
        public ICubeCells Cubes => Map;
    }

    // a pc standing on the floor at (1, 2) facing +x: the craft's cell is (2, 2, 1)
    CubeCraftState GuideCraft(Pc pc, int craftMode, int itemId)
    {
        var s = new CubeCraftState { Owner = pc, BuildContext = c, Locks = c.Locks, ConstructionUnlockOnEnter = () => false };
        pc.Map = map;
        pc.Point = new System.Numerics.Vector3(150f, 300f, 160f);
        pc.RotZ = 90f;
        s.NewPc();
        s.ModelAttached();
        s.Set(2, craftMode, Item(itemId), dead: false);
        return s;
    }

    [Test]
    public void TheGuideLookFollowsTheCheck()
    {
        var s = GuideCraft(new Pc(), 0, Obj);
        Assert.That(CubeCell.Of(s.Current.Cell), Is.EqualTo((2, 2, 1)));
        Assert.That(s.Current.Check, Is.EqualTo(1));
        Assert.That(s.Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Build));
        c.FieldIsHome = false;
        c.NoServerChannel = true; // 6
        var refused = GuideCraft(new Pc(), 0, Obj);
        Assert.That(refused.Current.Check, Is.EqualTo(0));
        Assert.That(refused.Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Move));
        // craft mode 2 (lift) is always 1, mode 1 is the inventory look, mode 3 has no guide
        Assert.That(GuideCraft(new Pc(), 2, Obj).Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Build));
        Assert.That(GuideCraft(new Pc(), 1, Obj).Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Inventory));
        Assert.That(GuideCraft(new Pc(), 3, Obj).Current.GuideAsset, Is.EqualTo(CubeGuideAsset.None));
        Assert.That(GuideCraft(new Pc { IsLocal = false }, 0, Obj).Current.GuideAsset, Is.EqualTo(CubeGuideAsset.None), "only the own pc's guide");
    }

    [Test]
    public void AnUndecidedCheckKeepsTheLook()
    {
        var s = GuideCraft(new Pc(), 0, Unknown); // no item data: m_nCheck stays 1
        Assert.That(s.Current.Check, Is.EqualTo(1));
        Assert.That(s.Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Build));
        var none = new CubeCraftState { Owner = new Pc { Map = map, Point = new System.Numerics.Vector3(150f, 300f, 160f), RotZ = 90f } };
        none.NewPc();
        none.ModelAttached();
        none.Set(2, 0, Item(Obj), dead: false);
        Assert.That(none.Current.Check, Is.EqualTo(1), "no build context: the check is not decided");
        // the lock rule open (the construction unlock unknown): a pass is undecided, a later refusal still refuses
        var open = GuideCraft(new Pc(), 0, Obj);
        open.ConstructionUnlockOnEnter = null;
        open.Set(0, 0, null, dead: false);
        open.Set(2, 0, Item(Obj), dead: false);
        Assert.That(open.ConstructionUnlocked, Is.Null);
        Assert.That(open.Current.Check, Is.EqualTo(1));
        c.FieldIsHome = false;
        c.NoServerChannel = true;
        open.Update();
        Assert.That(open.Current.Check, Is.EqualTo(0));
    }

    [Test]
    public void UpdateRebuildsTheGuideWhenTheCheckChanges()
    {
        var pc = new Pc();
        var s = GuideCraft(pc, 0, Obj);
        int builds = s.Current.GuideBuilds;
        s.Update();
        Assert.That(s.Current.GuideBuilds, Is.EqualTo(builds), "same check: no new guide");
        c.FieldIsHome = false;
        c.NoServerChannel = true;
        s.Update();
        Assert.That(s.Current.Check, Is.EqualTo(0));
        Assert.That(s.Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Move));
        Assert.That(s.Current.GuideBuilds, Is.EqualTo(builds + 1));
        c.FieldIsHome = true;
        // the check reads the cell before the move (cubecraft_2.cpp:1568-1573): the cell outside the area is checked one
        // update later
        map.AddMapCube(CubeCell.Key(10, 2, 0), new CubeTraits { Kind = 1, Group = 1 });
        pc.Point = new System.Numerics.Vector3(1350f, 300f, 160f); // in front: (10, 2, 1)
        s.Update();
        Assert.That(CubeCell.Of(s.Current.Cell), Is.EqualTo((10, 2, 1)));
        Assert.That(s.Current.Check, Is.EqualTo(1), "the old cell (2, 2, 1) was checked");
        s.Update();
        Assert.That(s.Current.Check, Is.EqualTo(0), "0x2c at (10, 2, 1)");
    }

    [Test]
    public void TheGuideFollowsTheCursorAtZeroBytesAFrame()
    {
        var pc = new Pc();
        var s = GuideCraft(pc, 0, Obj);
        for (int i = 0; i < 8; i++) { pc.RotZ = i % 4 * 90f; s.Update(); } // warm up
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 1000; i++) { pc.RotZ = i % 4 * 90f; s.Update(); } }), Is.Zero);
    }

    // ---- the drawn guide: CubeGuidePose ----

    [Test]
    public void TheDrawnGuideTakesTheLookCellAndYawOnlyWhenTheyChange()
    {
        var pose = new CubeGuidePose();
        Assert.That(pose.Follow(null), Is.EqualTo(CubeGuidePose.Change.None), "no craft, nothing drawn");
        var s = GuideCraft(new Pc(), 0, Obj);
        Assert.That(pose.Follow(s.Current), Is.EqualTo(CubeGuidePose.Change.Look | CubeGuidePose.Change.Place | CubeGuidePose.Change.Shown));
        Assert.That((pose.Look, pose.Cell, pose.Yaw, pose.Shown), Is.EqualTo((CubeGuideAsset.Build, s.Current.Cell, s.Current.GuideYaw, true)));
        Assert.That(pose.Follow(s.Current), Is.EqualTo(CubeGuidePose.Change.None), "a still guide sets nothing");
        var pc = (Pc)s.Owner;
        pc.Point += new System.Numerics.Vector3(0f, 150f, 0f);
        s.Update();
        Assert.That(pose.Follow(s.Current), Is.EqualTo(CubeGuidePose.Change.Place));
        Assert.That(pose.Cell, Is.EqualTo(s.Current.Cell));
        s.Current.SetGuideVisible(false);
        Assert.That(pose.Follow(s.Current), Is.EqualTo(CubeGuidePose.Change.Shown));
        Assert.That(pose.Shown, Is.False, "m_bVisible false hides it (vfunc_6)");
    }

    [Test]
    public void TheDrawnGuideSwapsTheLookWithTheCheckAndDropsForAnotherPc()
    {
        var pose = new CubeGuidePose();
        pose.Follow(GuideCraft(new Pc(), 0, Obj).Current);
        c.FieldIsHome = false;
        c.NoServerChannel = true; // the check gives 6: m_nCheck 0
        Assert.That(pose.Follow(GuideCraft(new Pc(), 0, Obj).Current) & CubeGuidePose.Change.Look, Is.EqualTo(CubeGuidePose.Change.Look));
        Assert.That(pose.Look, Is.EqualTo(CubeGuideAsset.Move));
        Assert.That(pose.Follow(GuideCraft(new Pc { IsLocal = false }, 0, Obj).Current), Is.EqualTo(CubeGuidePose.Change.Look | CubeGuidePose.Change.Shown));
        Assert.That((pose.Look, pose.Shown), Is.EqualTo((CubeGuideAsset.None, false)), "only the own pc's guide is drawn");
        Assert.That(CubeGuidePose.ResourceKey(CubeGuideAsset.Build), Is.EqualTo("cubeMarkEnable"));
        Assert.That(CubeGuidePose.ResourceKey(CubeGuideAsset.Move), Is.EqualTo("cubeMarkDisable"));
        Assert.That(CubeGuidePose.ResourceKey(CubeGuideAsset.Inventory), Is.EqualTo("cubeMarkEmpty"));
    }

    [Test]
    public void TheDrawnGuideFollowsTheCursorAtZeroBytesAFrame()
    {
        var pc = new Pc();
        var s = GuideCraft(pc, 0, Obj);
        var pose = new CubeGuidePose();
        var start = pc.Point;
        int moves = 0;
        for (int i = 0; i < 8; i++) { pc.Point = start + new System.Numerics.Vector3(0f, i % 2 * 150f, 0f); s.Update(); pose.Follow(s.Current); } // warm up
        long bytes = Alloc.Least(() =>
        {
            moves = 0;
            for (int i = 0; i < 1000; i++)
            {
                pc.Point = start + new System.Numerics.Vector3(0f, i % 2 * 150f, 0f);
                s.Update();
                if ((pose.Follow(s.Current) & CubeGuidePose.Change.Place) != 0) moves++;
            }
        });
        Assert.That(bytes, Is.Zero);
        Assert.That(moves, Is.EqualTo(1000), "each frame moved a cell");
    }
}
