using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The placement guide of a carried liftable (Unk_PCCubeCraft m_spGuide, a CNifCubeGuide: CreateGuide cubecraft_2.cpp:419-464,
/// SetGuideVisible :658-665, Update :1527-1640, FUN_1410aa6f0 :868-940, the slide's Unk_EaseOut fishingmanager.cpp:312-320;
/// GitHub issue #70): when it is drawn, the cell it takes, the slide to a new cell, and the three assets in the data.
/// </summary>
[DataFixture]
public class CubeGuideTests
{
    sealed class Cells : ICubeCells
    {
        public readonly HashSet<int> Keys = new();
        public bool HasCubeAtKey(int key) => Keys.Contains(key);
    }

    sealed class Owner : ICubeCraftOwner
    {
        public bool IsLocal { get; set; } = true;
        public Vector3 Point { get; set; }
        public float RotZ { get; set; }
        public float TargetYaw { get; set; }
        public int StateId { get; set; } = 1;
        public Cells Cells = new();
        public ICubeCells Cubes => Cells;
    }

    static CubeCraftState Carry(Owner o, int craftMode = 2)
    {
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(2, craftMode, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        return c;
    }

    /// <summary>What the drawn guide (world/CubeGuideMark through <see cref="CubeGuidePose"/>) shows for a craft.</summary>
    static bool Drawn(CubeCraftState.Craft craft)
    {
        var pose = new CubeGuidePose();
        pose.Follow(craft, 0);
        return pose.Shown;
    }

    [Test]
    public void ACarriedLiftIsDrawnAndNothingElseIs()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var lift = Carry(o);
        Assert.That(Drawn(lift.Active(dead: false)), Is.True);
        Assert.That(Drawn(lift.Active(dead: true)), Is.False, "a dead pc has no craft");
        Assert.That(Drawn(null), Is.False);
        Assert.That(Drawn(Carry(new Owner { IsLocal = false }).Active(false)), Is.False, "another pc's craft has no guide");
        Assert.That(Drawn(Carry(o, craftMode: 3).Active(false)), Is.False, "craft mode 3 has no guide");
    }

    [Test]
    public void TheGuideIsHiddenInStateSixteenAndShownAgainOnLeavingIt()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.Update();
        Assert.That(Drawn(c.Current), Is.True);
        o.StateId = 0x10;
        c.Update();
        Assert.That(Drawn(c.Current), Is.False, "state 0x10 hides it");
        c.Update();
        Assert.That(Drawn(c.Current), Is.False, "and keeps it hidden");
        o.StateId = 1;
        c.Update();
        Assert.That(Drawn(c.Current), Is.True, "any other state shows it again");
    }

    [Test]
    public void ACellChangeShowsAHiddenGuide()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.Update();                                   // the first Update takes the free cell of the column (one down)
        c.Current.SetGuideVisible(false);
        c.Update();
        Assert.That(Drawn(c.Current), Is.False, "the same cell leaves it hidden");
        o.Point = new Vector3(400f, 10f, 160f);
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(600f, 0f, 0f)));
        Assert.That(Drawn(c.Current), Is.True);
    }

    [Test]
    public void TheCellIsTheOneInFrontAndTheFirstFreeOneOfItsColumn()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(150f, 0f, 150f)), "the start takes the cell in front");
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(150f, 0f, 0f)), "Update tries the cell one down first (FUN_1410aeec0)");
        o.Cells.Keys.Add(CubeCell.Key(1, 0, 0));
        o.Point = new Vector3(10f, 11f, 160f);
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(150f, 0f, 150f)), "a cube there: the cell itself");
        o.Cells.Keys.Add(CubeCell.Key(1, 0, 1));
        o.Point = new Vector3(10f, 12f, 160f);
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(150f, 0f, 300f)), "and another: the cell above");
    }

    /// <summary>Update (cubecraft_2.cpp:1574-1618): a new guide stands on its cell; a cell change slides the drawn model
    /// from where it is to the new cell in 200 ms with the ease-out, hidden or not; a still guide changes nothing.</summary>
    [Test]
    public void TheDrawnGuideSlidesToANewCellIn200Ms()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.Update();
        var pose = new CubeGuidePose();
        var change = pose.Follow(c.Current, 1000);
        Assert.That(change & CubeGuidePose.Change.Slide, Is.EqualTo(CubeGuidePose.Change.None), "a new guide does not slide");
        var first = new Vector3(150f, 0f, 0f);
        Assert.That((pose.Cell, pose.At), Is.EqualTo((first, first)));
        Assert.That(pose.Follow(c.Current, 1016), Is.EqualTo(CubeGuidePose.Change.None));
        o.Point = new Vector3(160f, 10f, 160f);   // one cell on in x
        c.Update();
        var next = new Vector3(300f, 0f, 0f);
        Assert.That(c.Current.Cell, Is.EqualTo(next));
        change = pose.Follow(c.Current, 2000);
        Assert.That(change, Is.EqualTo(CubeGuidePose.Change.Place | CubeGuidePose.Change.Slide));
        Assert.That(pose.At, Is.EqualTo(first), "m_ptLast: the slide starts where the model is");
        pose.Follow(c.Current, 2100);
        Assert.That(pose.At.X, Is.EqualTo(150f + 150f * 0.8660254f).Within(1e-3f), "half way in time, the ease-out at 0.5");
        c.Current.SetGuideVisible(false);
        Assert.That(pose.Follow(c.Current, 2200), Is.EqualTo(CubeGuidePose.Change.Shown | CubeGuidePose.Change.Slide), "it ends hidden too");
        Assert.That(pose.At, Is.EqualTo(next));
        Assert.That(pose.Follow(c.Current, 2300), Is.EqualTo(CubeGuidePose.Change.None), "the slide is over");
        c.Set(0, 0, null, dead: false);
        pose.Follow(c.Active(false), 3000);
        c.Set(2, 2, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        c.Update();
        change = pose.Follow(c.Current, 3016);
        Assert.That(change & CubeGuidePose.Change.Slide, Is.EqualTo(CubeGuidePose.Change.None), "the next lift's guide is new: no slide from the last drop");
        Assert.That(pose.At, Is.EqualTo(c.Current.Cell));
    }

    /// <summary>CreateGuide ends in FUN_1410aa6f0 (cubecraft_2.cpp:463), which shows the guide on both of its paths
    /// (:883-916): a guide a placement answer hid is shown again when the craft rebuilds it (SetMode, a new item).</summary>
    [Test]
    public void ARebuiltGuideIsShownAgain()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.Update();
        c.Current.SetGuideVisible(false);
        c.SetCraftMode(2);
        Assert.That(c.Current.GuideVisible, Is.True, "SetMode rebuilds the guide");
        c.Current.SetGuideVisible(false);
        c.SetCraftItem(new CubeItemInfo { ItemId = 50100002, InstanceId = 7 });
        Assert.That(c.Current.GuideVisible, Is.True, "a new item rebuilds it too");
    }

    [Test]
    public void FollowingTheGuideAllocatesNothing()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.UiHidden = static () => false;
        var pose = new CubeGuidePose();
        long now = 0;
        void Run()
        {
            for (int i = 0; i < 200; i++)
            {
                o.Point = new Vector3(10f + (i / 20) * 150f, 10f, 160f);
                c.Update();
                if (i % 30 == 0) c.Current.StartPulse();
                pose.Follow(c.Current, now += 16);
            }
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.Zero);
    }

    /// <summary>Update (cubecraft_2.cpp:1624-1640): 1 to 1.2 with the ease-out in 100 ms, back to 1 with 1 - sqrt(1 - t^2) in 100 ms.</summary>
    [TestCase(0f, 1f)]
    [TestCase(50f, 1.1732051f)]
    [TestCase(100f, 1.2f)]
    [TestCase(150f, 1.1732051f)]
    [TestCase(200f, 1f)]
    [TestCase(900f, 1f)]
    public void ThePulseSwellsTheGuideAFifthAndBack(float ms, float scale)
    {
        Assert.That(CubeGuide.Pulse(ms), Is.EqualTo(scale).Within(1e-5f));
    }

    [Test]
    public void ARefusedPlacementPulsesTheDrawnGuideFor200Ms()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        c.Update();
        var pose = new CubeGuidePose();
        pose.Follow(c.Current, 1000);
        Assert.That(pose.Scale, Is.EqualTo(1f));
        c.OnPlaceAnswer(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0x35, 9), 9, dead: false);
        Assert.That(pose.Follow(c.Current, 2000), Is.EqualTo(CubeGuidePose.Change.Pulse));
        Assert.That(pose.Scale, Is.EqualTo(1f));
        pose.Follow(c.Current, 2100);
        Assert.That(pose.Scale, Is.EqualTo(1.2f).Within(1e-5f), "the widest half way");
        c.OnPlaceAnswer(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0x35, 9), 9, dead: false);
        pose.Follow(c.Current, 2150);
        Assert.That(pose.Scale, Is.EqualTo(1f), "m_tPulse.Start again begins it anew");
        Assert.That(pose.Follow(c.Current, 2350), Is.EqualTo(CubeGuidePose.Change.Pulse), "the last frame puts the scale back");
        Assert.That(pose.Scale, Is.EqualTo(1f));
        Assert.That(pose.Follow(c.Current, 2366), Is.EqualTo(CubeGuidePose.Change.None), "then nothing changes");

        c.OnPlaceAnswer(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0x35, 9), 9, dead: false);
        pose.Follow(c.Current, 3000);
        pose.Follow(c.Current, 3100);
        c.Set(0, 0, null, dead: false);
        c.Set(2, 2, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        pose.Follow(c.Current, 3116);
        Assert.That(pose.Scale, Is.EqualTo(1f), "a new craft has no pulse running");
    }

    /// <summary>A new craft on the same cell, facing and look while the last one's guide is swollen: nothing else moves the drawn
    /// guide, so the end of the swell is a change of its own (the client's new guide object starts at scale 1).</summary>
    [Test]
    public void ANewCraftOnTheSameCellPutsTheSwollenGuideBack()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var a = Carry(o);
        a.Update();
        var b = Carry(o);
        b.Update();
        var pose = new CubeGuidePose();
        pose.Follow(a.Current, 1000);
        a.OnPlaceAnswer(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0x35, 9), 9, dead: false);
        pose.Follow(a.Current, 2000);
        pose.Follow(a.Current, 2100);
        Assert.That(pose.Scale, Is.EqualTo(1.2f).Within(1e-5f));
        Assert.That(pose.Follow(b.Current, 2116), Is.EqualTo(CubeGuidePose.Change.Pulse), "only the scale changed");
        Assert.That(pose.Scale, Is.EqualTo(1f));
        Assert.That(pose.Follow(b.Current, 2132), Is.EqualTo(CubeGuidePose.Change.None));
    }

    /// <summary>FUN_1410aa6f0 (cubecraft_2.cpp:892-894, :917-919): the guide a placement hid is not shown again on the next cell or
    /// by a rebuild while the player hides the UI; leaving state 0x10 and a remove answer show it whatever the UI does.</summary>
    [Test]
    public void AGuideAPlacementHidStaysHiddenWhileTheUiIsHidden()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
        var c = Carry(o);
        bool hidden = true;
        c.UiHidden = () => hidden;
        c.Update();
        Assert.That(Drawn(c.Current), Is.True, "hiding the UI does not hide the guide itself");
        c.Current.SetGuideVisible(false);
        o.Point = new Vector3(400f, 10f, 160f);
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(600f, 0f, 0f)));
        Assert.That(Drawn(c.Current), Is.False, "the next cell");
        c.SetCraftMode(2);
        Assert.That(Drawn(c.Current), Is.False, "a rebuilt guide");
        hidden = false;
        o.Point = new Vector3(10f, 10f, 160f);
        c.Update();
        Assert.That(Drawn(c.Current), Is.True, "the UI is back: the next cell shows it");
        hidden = true;
        o.StateId = 0x10;
        c.Update();
        o.StateId = 1;
        c.Update();
        Assert.That(Drawn(c.Current), Is.True, "leaving state 0x10 (:1547-1551)");
        c.Current.SetGuideVisible(false);
        c.OnRemoveAnswer(new ResponseCubeRemove(0, 9, 1), 9, dead: false);
        Assert.That(Drawn(c.Current), Is.True, "a remove answer");
    }

    [TestCase(-1f, 0f)]
    [TestCase(0f, 0f)]
    [TestCase(0.5f, 0.8660254f)]
    [TestCase(1f, 1f)]
    [TestCase(2f, 1f)]
    public void TheEaseOutIsASquareRootArc(float t, float v)
    {
        Assert.That(CubeGuide.EaseOut(t), Is.EqualTo(v).Within(1e-6f));
    }

    [Test]
    public void TheSlideTakes200MsAlongTheStraightLine()
    {
        var from = new Vector3(0f, 0f, 0f);
        var to = new Vector3(150f, 0f, 150f);
        Assert.That(CubeGuide.Slide(from, to, 0f), Is.EqualTo(from));
        var mid = CubeGuide.Slide(from, to, 100f);
        Assert.That(mid.X, Is.EqualTo(150f * 0.8660254f).Within(1e-3f));
        Assert.That(mid.Z, Is.EqualTo(mid.X).Within(1e-3f));
        Assert.That(mid.Y, Is.EqualTo(0f));
        Assert.That(CubeGuide.Slide(from, to, CubeGuide.SlideMs), Is.EqualTo(to));
        Assert.That(CubeGuide.Slide(from, to, 5000f), Is.EqualTo(to));
        Assert.That(CubeGuide.Slide(to, to, 10f), Is.EqualTo(to), "no move, no division by zero");
    }

    [TestCase("./Data/Resource/Model/Effect/UGC_Test/Eff_Add_Cube_Mark_Enable.nif", "ugc_test/eff_add_cube_mark_enable.nif")]
    [TestCase(".\\Data\\Resource\\Model\\Effect\\UGC_Test\\Eff_Add_Cube_Mark_Empty.nif", "ugc_test/eff_add_cube_mark_empty.nif")]
    [TestCase("./Data/Resource/Model/Item/x.nif", null)]
    [TestCase("", null)]
    public void TheEntryIsTheAssetPathInsideTheEffectPack(string path, string entry)
    {
        Assert.That(CubeGuide.EffectEntry(path), Is.EqualTo(entry));
    }

    /// <summary>The whole list of guide assets: each commonResource key names an effect nif that is in the pack, and the
    /// build mark (the lift's) loads with a drawn mesh.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryGuideAssetIsInTheDataAndTheBuildMarkLoads(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        var tables = GameTables.Shared(packs, "en");
        foreach (var look in new[] { CubeGuideAsset.Build, CubeGuideAsset.Move, CubeGuideAsset.Inventory })
        {
            string key = CubeGuidePose.ResourceKey(look);
            string entry = CubeGuide.EffectEntry(tables.CommonResource(key));
            Assert.That(entry, Is.Not.Null, key);
            Assert.That(packs.Exists(CubeGuide.Archive, entry), Is.True, $"{key}: {entry}");
            TestContext.Out.WriteLine($"{variable} {key}: {entry}");
        }
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new Ms2.Formats.Nif.NifSpec(nx);
        string enable = CubeGuide.EffectEntry(tables.CommonResource(CubeGuidePose.ResourceKey(CubeGuideAsset.Build)));
        var scene = Ms2.Formats.Model.EffectScene.Load(Ms2.Formats.Nif.NifFile.Load(spec, packs.Read(CubeGuide.Archive, enable)), started: false);
        Assert.That(scene.Meshes.Count, Is.GreaterThan(0));
    }

    /// <summary>The whole list of carriable objects: every map's MS2Liftable entities by kind (ItemStackCount). The guide
    /// does not depend on the kind or the item (craft mode 2's asset is the build mark whatever is carried), so each kind's
    /// carry is drawn.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryCarriableKindDrawsTheGuide(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        var kinds = new SortedDictionary<int, int>();
        var mapsOf = new SortedDictionary<int, HashSet<string>>();
        int maps = 0, failed = 0, withLifts = 0, lifts = 0;
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { failed++; continue; }
            maps++;
            int n = 0;
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin(LiftableObjects.Model)) continue;
                int kind = (int)e.Number("ItemStackCount");
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                if (!mapsOf.TryGetValue(kind, out var set)) mapsOf[kind] = set = new HashSet<string>();
                set.Add(name);
                n++;
            }
            lifts += n;
            if (n > 0) withLifts++;
        }
        TestContext.Out.WriteLine($"{variable}: {maps} maps ({failed} unreadable), {withLifts} with lifts, {lifts} MS2Liftable entities, {kinds.Count} kinds: "
            + string.Join(", ", kinds.Select(k => $"{k.Key} x{k.Value} on {mapsOf[k.Key].Count} maps")));
        Assert.That(maps, Is.GreaterThan(0));
        foreach (var kind in kinds.Keys)
        {
            var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f, TargetYaw = 95f };
            var c = new CubeCraftState { Owner = o };
            c.NewPc();
            c.ModelAttached();
            c.Set(2, 2, new CubeItemInfo { ItemId = kind }, dead: false);
            c.Update();
            Assert.That(Drawn(c.Active(false)), Is.True, $"kind {kind}");
            Assert.That(c.Current.GuideAsset, Is.EqualTo(CubeGuideAsset.Build), $"kind {kind}");
        }
    }
}
