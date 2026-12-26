using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The lifts that are placed cubes: CubeMapInformationService::FUN_1410cf5c0 (@0x1410cf5c0, cubemapinformationservice_3.cpp:5689-5696)
/// binds the lift named "%d_%d" to the entity of a cube with the liftable byte (CLiftableObject::BindEntity @0x141447410,
/// liftableobject.cpp:180-212), and the entity's end takes the lift (worldservice_1.cpp:3526-3533).
/// </summary>
public class CubeLiftsTests
{
    const int Item = 50100001;
    static readonly int Key = CubeCell.Key(2, -1, 1);
    // subtype 4 is an object cube: kind FunctionCubes.ObjCodeOf(4)
    static ItemData Data(int id) => new() { Id = id, Subtype = 4 };
    static string Name => FunctionCubes.Key(FunctionCubes.ObjCodeOf(4), Key);

    static CubeCellMap Cells() => new() { ItemDataOf = Data };
    static LiftableUpdate Add(string name) => new(LiftableUpdate.ModeAdd, new[] { new LiftableEntry(name, false, 1, 0, "", "", "", "", true) });
    static LiftableUpdate Update(string name, int state, bool enabled = true) =>
        new(LiftableUpdate.ModeUpdate, new[] { new LiftableEntry(name, enabled, 1, (byte)state, "", "", "", "", true) });
    static ResponseCubePlace Put(bool lift, int key) => new(ResponseCubePlace.ModePlace, 0, 7, key, 0, new CubeItemInfo { ItemId = Item }, lift);

    /// <summary>The server's order for a lift put down: the lift by name, its cube, then its state.</summary>
    [Test]
    public void ALiftPutDownCanBeLiftedAgain()
    {
        var cells = Cells();
        var lifts = new LiftableObjects();
        var marked = new List<(string, int)>();
        lifts.FieldLiftAdded = l => marked.Add((l.Name, l.ItemId));
        var bind = new CubeLifts(cells, lifts, _ => 200f);
        lifts.Apply(Add(Name));
        Assert.That(cells.Apply(Put(true, Key), _ => true), Is.True);
        lifts.Apply(Update(Name, 0));
        Assert.That(marked, Is.EqualTo(new[] { (Name, Item) }));
        var l = lifts.Find(Name);
        Assert.That((l.HasEntity, l.CubeKey, l.ItemId, l.Range, l.Position), Is.EqualTo((true, (int?)Key, Item, 200f, new Vec3(300, -150, 150))));
        Assert.That(lifts.Poll(new Vec3(300, -150 - 120, 150)), Is.True, "in reach of the put down lift");
        Assert.That(lifts.Polled, Is.EqualTo(Name));
        Assert.That(lifts.Use(null)?.Name, Is.EqualTo(Name));
        Assert.That(lifts.FindNearest(new HashSet<int> { Item }, 300, 0)?.Dist, Is.EqualTo(150f));
        bind.Detach();
    }

    /// <summary>State 1 turns the bound lift's entity off and 0 on again, as a field lift's; the cube's end takes the lift with its outline.</summary>
    [Test]
    public void TheCubesEndTakesItsLift()
    {
        var cells = Cells();
        var lifts = new LiftableObjects();
        var active = new List<bool>();
        var outline = new List<bool>();
        var removed = new List<string>();
        lifts.ActiveSet = (_, on) => active.Add(on);
        lifts.HighlightSet = (_, on) => outline.Add(on);
        lifts.Removed = removed.Add;
        _ = new CubeLifts(cells, lifts);
        lifts.Apply(Add(Name));
        cells.Apply(Put(true, Key), _ => true);
        lifts.Apply(Update(Name, 1));
        lifts.Apply(Update(Name, 0));
        Assert.That(active, Is.EqualTo(new[] { false, true }));
        lifts.Poll(new Vec3(300, -150, 150));
        Assert.That(cells.RemoveCube(Key), Is.True);
        Assert.That(lifts.Find(Name), Is.Null);
        Assert.That(outline, Is.EqualTo(new[] { true, false }));
        Assert.That(removed, Is.Empty, "no lift of the map");
        // the remove by name the server sends after it finds nothing
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeRemove, Array.Empty<LiftableEntry>(), Name));
        Assert.That(lifts.Count, Is.Zero);
    }

    /// <summary>A cube without the liftable byte, one of another cell and a lift no cube stands for stay apart; a new binder and the
    /// field's attach bind what stands already.</summary>
    [Test]
    public void OnlyTheCubeOfItsNameIsBound()
    {
        var cells = Cells();
        var lifts = new LiftableObjects();
        lifts.Apply(Add(Name));
        _ = new CubeLifts(cells, lifts);
        cells.Apply(Put(true, CubeCell.Key(3, 0, 0)), _ => true);
        Assert.That(lifts.Find(Name).HasEntity, Is.False);
        cells.Apply(Put(false, Key), _ => true);
        Assert.That(lifts.Find(Name).HasEntity, Is.False, "no liftable byte");
        Assert.That(cells.TryTraits(Key, out var t) && !t.Lift, Is.True);
    }

    [Test]
    public void ALoadedLiftIsBoundAfterTheHeldUpdates()
    {
        var cells = Cells();
        var lifts = new LiftableObjects();
        lifts.FieldLeft();
        lifts.Apply(Add(Name));   // held
        _ = new CubeLifts(cells, lifts);
        cells.Load(new LoadCubes(0, new[] { Put(true, Key) }), _ => true);
        Assert.That(lifts.Find(Name), Is.Null);
        lifts.AttachField(null);
        Assert.That(lifts.Find(Name)?.CubeKey, Is.EqualTo(Key));
        // the next field's: the lift left with the old one's entities
        lifts.FieldLeft();
        Assert.That(lifts.Find(Name), Is.Null);
    }

    /// <summary>Mode 0 removes the map's own lifts it does not name, with the cube at their cell; a lift cube's entity is no
    /// MS2Liftable, so its lift stays (scenestategame.cpp:11973-11991). Mode 4 takes the entity of either.</summary>
    [Test]
    public void AListLeavesCubeLiftsAndClearsTheMapLiftsCell()
    {
        var cells = Cells();
        var lifts = new LiftableObjects();
        var gone = new List<int>();
        lifts.CubeDestroyed = gone.Add;
        _ = new CubeLifts(cells, lifts);
        lifts.Apply(Add(Name));
        cells.Apply(Put(true, Key), _ => true);
        lifts.AddFieldLift("mapLift", 1).Position = new Vec3(10, 20, 300);
        cells.Apply(Put(false, CubeCell.Key(0, 0, 2)), _ => true);
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeList, Array.Empty<LiftableEntry>()));
        Assert.That(lifts.Find("maplift"), Is.Null);
        Assert.That(cells.HasCubeAtKey(CubeCell.Key(0, 0, 2)), Is.False);
        Assert.That(lifts.Find(Name), Is.Not.Null);
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeRemove, Array.Empty<LiftableEntry>(), Name));
        Assert.That(gone, Is.EqualTo(new[] { Key }));
        Assert.That(cells.HasCubeAtKey(Key), Is.True, "the cube map keeps it");
    }
}

/// <summary>What the items of the maps' lifts make when they are put down, on the game data.</summary>
[NonParallelizable]
[DataFixture]
public class CubeLiftsDataTests
{
    /// <summary>Every map lift's item makes a cube with a model of its own, none a function cube or an actor, and none has an
    /// ActionDistance: the lift keeps the constructor's range.</summary>
    [Test, GameData]
    public void EveryMapLiftsItemMakesACubeEntity()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var items = new ItemDataTable(packs);
        var ids = new SortedDictionary<int, int>();
        foreach (var entry in packs.List(XBlock.Archive).Where(e => e.StartsWith("xblock/") && e.EndsWith(".xblock")))
        {
            XBlock xb;
            try { xb = XBlock.Parse(packs.Read(XBlock.Archive, entry)); } catch (Exception) { continue; }
            foreach (var en in xb.Entities)
                if (flats.Get(en.ModelName) is { } f && new FieldEntity { Raw = en, Flat = f } is var fe && fe.HasMixin(LiftableObjects.Model))
                    ids[(int)(uint)fe.Number("ItemID")] = ids.GetValueOrDefault((int)(uint)fe.Number("ItemID")) + 1;
        }
        Assert.That(ids, Is.Not.Empty);
        foreach (int id in ids.Keys)
        {
            var d = items.Get(id);
            Assert.That(d, Is.Not.Null, $"item {id}");
            Assert.That(d.InstallObjCode, Is.Zero, $"item {id} makes a function cube");
            Assert.That(string.IsNullOrEmpty(d.InstallPreset) && string.IsNullOrEmpty(d.InstallAsset), Is.False, $"item {id} has nothing to draw");
            string model = string.IsNullOrEmpty(d.InstallPreset) ? "MS2CubeProp" : d.InstallPreset;
            var e = new FieldEntity { Raw = new XEntity { Id = "x", ModelName = model }, Flat = flats.Get(model) };
            Assert.That(e.Flat, Is.Not.Null, $"item {id}: {model}");
            Assert.That(e.HasMixin("Actor"), Is.False, $"item {id} is an actor");
            Assert.That(e.Has("ActionDistance"), Is.False, $"item {id}: the range is the ctor's");
        }
        TestContext.Out.WriteLine($"{ids.Count} items of {ids.Values.Sum()} map lifts");
    }
}
