using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The taming gauge (uitamingbar, UITamingBar 0x4f3b) run by its own ActionScript and fed by a field pet's CPet::SetKind
/// (@0x140b107f0) and CPet::SetTamingPoint (@0x140b10a10), as CSceneStateGame::OnSyncPetTamingPoint (scenestategame.cpp:4068)
/// calls them (needs MS2_DATA).
/// </summary>
[DataFixture]
public class TamingBarTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiHost Load(UiController c)
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    const int Self = 3;

    sealed class Rig
    {
        public TamingBarController C;
        public UiHost H;
        public TamingBarController.Actor A = new() { ObjectId = 600, Offset = 20, GradeFx = TamingBarController.CalcTamingPetRank(80) };
        public (float, float, float)? Point = (640f, 360f, 0f);
        public void Frame() { C.Process(_ => Point); H.Player.Tick(); }
    }

    static Rig New()
    {
        var g = new Rig();
        g.C = new TamingBarController { SelfObjectId = () => Self };
        g.H = Load(g.C);
        return g;
    }

    static object Bar(Rig g, TamingBarController.Entity e) => g.H.Get(e.Clip, "m_bar");
    static double BarWidth(Rig g, TamingBarController.Entity e) => Rt.ToNumber(g.H.Get(Bar(g, e), "width"));

    [Test]
    public void TheRankFrameFollowsCalcTamingPetRank()
    {
        // calc_TamingPetRank (the Lua script CPet::SetGrade calls): 3 from 95, 2 from 70, else 1
        Assert.That(new[] { 0, 69, 70, 94, 95, 100 }.Select(TamingBarController.CalcTamingPetRank), Is.EqualTo(new[] { 1, 1, 2, 2, 3, 3 }));
    }

    [Test, GameData]
    public void TheSkillGateFindsOnlyAPetTheLocalPlayerTamesWithinItsTrapDistance()
    {
        // WorldService::FindPetByKind: GetKind() == the owner's object id and FUN_140f4a450 (the distance) not above
        // FUN_140b11020 (FUN_140291d10 of the grade: PetTrapAreaDistanceEasy / Normal / Hard, other grades 0)
        if (tables == null) Load(new TamingBarController());
        // the data (KMS and GMS2 table/constants.xml) sets all three to 150; 300 and 600 are the defaults the client defines
        // (constantsblocks.cpp:1098-1100), kept here so the grade mapping shows
        Assert.That((tables.PetTrapAreaDistanceEasy, tables.PetTrapAreaDistanceNormal, tables.PetTrapAreaDistanceHard),
            Is.EqualTo((150f, 150f, 150f)), "the data's constants");
        var c = new TamingBarController { SelfObjectId = () => Self };
        Assert.That(new[] { 0, 1, 2, 3, 4 }.Select(c.TrapAreaDistance), Is.EqualTo(new[] { 0f, 150f, 300f, 600f, 0f }));
        var a = new TamingBarController.Actor { ObjectId = 600, GradeFx = 2 };
        Assert.That(c.InTrapArea(a, Self, 10), Is.False, "not tamed by anyone (kind 0)");
        c.SetKind(a, 9);
        Assert.That(c.InTrapArea(a, Self, 10), Is.False, "another player tames it");
        c.SetKind(a, Self);
        Assert.That(c.InTrapArea(a, Self, 300), Is.True, "at the normal distance");
        Assert.That(c.InTrapArea(a, Self, 300.5f), Is.False, "past it");
        a.GradeFx = 3;
        Assert.That(c.InTrapArea(a, Self, 600), Is.True, "hard grade: 600");
        a.GradeFx = 1;
        Assert.That(c.InTrapArea(a, Self, 150.5f), Is.False, "easy grade: 150");
        Assert.That(c.InTrapArea(null, Self, 0), Is.False);
    }

    [Test]
    public void APointReachingOrLeavingTheMaximumRenamesThePet()
    {
        var c = new TamingBarController { SelfObjectId = () => Self };
        var a = new TamingBarController.Actor { ObjectId = 600 };
        c.SetKind(a, 9);              // another player tames it: no bar (no movie here either)
        Assert.That(c.SetTamingPoint(a, 500), Is.EqualTo(new TamingBarController.PointResult(false, false)));
        Assert.That(c.SetTamingPoint(a, 10000), Is.EqualTo(new TamingBarController.PointResult(false, true)),
            "max: renamed, the notice is the tamer's only");
        Assert.That(c.SetTamingPoint(a, 10000), Is.EqualTo(new TamingBarController.PointResult(false, false)), "unchanged");
        Assert.That(c.SetTamingPoint(a, 0), Is.EqualTo(new TamingBarController.PointResult(false, true)), "leaving max renames again");
        a.Kind = Self;
        Assert.That(c.SetTamingPoint(a, 10000), Is.EqualTo(new TamingBarController.PointResult(true, true)), "the local tamer is told");
        Assert.That(a.Point, Is.EqualTo(10000));
    }

    [Test, GameData]
    public void TheLocalTamersBarOpensAtThePointAndFollowsIt()
    {
        var g = New();
        g.C.SetKind(g.A, 9);
        Assert.That(g.A.Bar, Is.Null, "another player's taming makes no bar (SetKind)");
        g.C.SetTamingPoint(g.A, 2500);
        g.C.SetKind(g.A, Self);
        var e = g.A.Bar;
        Assert.That(e, Is.Not.Null, "vfunc_129 made it");
        Assert.That((e.Tamer, e.Cur, e.Max, e.Active), Is.EqualTo((true, 2500L, 10000L, true)), "FUN_140e97ca0(1), FUN_140e97ce0(point)");
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(1), "open(cur, max, grade)");
        Assert.That(e.ClipVisible, Is.True);
        Assert.That(e.Grade, Is.EqualTo(2));
        Assert.That(e.BarWidth, Is.GreaterThan(0), "m_bc: the clip's m_barWidth");
        Assert.That(BarWidth(g, e), Is.EqualTo(e.BarWidth / 10000 * 2500).Within(0.5), "the movie's setValue at the open");
        Assert.That((e.X, e.Y), Is.EqualTo((640f, 360f + 20f + 5f)), "y plus FUN_141670390 + 5, no half-width shift");

        // SetTamingPoint passes later points to the bar (FUN_140e97d70), drawn on the next frame
        g.C.SetTamingPoint(g.A, 5000);
        Assert.That(e.Changed, Is.True);
        g.Frame();
        Assert.That(BarWidth(g, e), Is.EqualTo((int)(e.BarWidth / 10000f * 5000f)).Within(0.01));
        Assert.That(e.Changed, Is.False);

        // another tamer takes it: vfunc_8 hides it once (the pet's kind is not the local player's)
        g.C.SetKind(g.A, 9);
        g.Frame();
        g.Frame();
        Assert.That(e.Hides, Is.EqualTo(1));
        Assert.That(Rt.ToBoolean(g.H.Get(e.Clip, "visible")), Is.False, "vfunc_7: the clip hidden");

        // the pet leaves: released to the pool and handed to the next pet without a new clip
        g.C.Remove(g.A);
        Assert.That(g.C.Entities.ContainsKey(600), Is.False);
        var next = new TamingBarController.Actor { ObjectId = 601 };
        g.C.SetKind(next, Self);
        Assert.That(next.Bar, Is.SameAs(e));
        Assert.That((g.C.ClipsMade, e.Cur, e.Grade), Is.EqualTo((1, 0L, 1)));
        Assert.That(g.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ADeadOrFarPetHidesTheBar()
    {
        var g = New();
        g.C.SetKind(g.A, Self);
        var e = g.A.Bar;
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(1));
        g.A.Dead = true;
        g.Frame();
        Assert.That(e.Hides, Is.EqualTo(1), "a dead pet hides it (vfunc_8)");
        g.A.Dead = false;
        g.A.Distance = 401;
        g.Frame();
        Assert.That((e.Hides, e.Opens), Is.EqualTo((1, 1)), "still hidden past HpBarDistance");
        g.A.Distance = 399;
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(2));
        Assert.That(g.H.RT.Errors, Is.Empty);

        // a dead pet gets no bar from SetKind
        var dead = new TamingBarController.Actor { ObjectId = 700, Dead = true };
        g.C.SetKind(dead, Self);
        Assert.That(dead.Bar, Is.Null);
    }

    [Test, GameData]
    public void ProgressiveLoadingGivesNoBarBeforeThePetIsAdded()
    {
        // CPet::vfunc_129 (@0x140b11050): COptimizer FUN_1409f7ea0 (ProgressiveLoading) && !FUN_14123dbd0 (the model not
        // added yet) returns null; with the option off the bar is made anyway
        var g = New();
        g.A.ActorAdded = false;
        g.C.SetKind(g.A, Self);
        Assert.That(g.A.Bar, Is.Null);
        g.A.ActorAdded = true;
        g.C.SetKind(g.A, Self);
        Assert.That(g.A.Bar, Is.Not.Null, "added: the bar");
        var other = new TamingBarController.Actor { ObjectId = 601, ActorAdded = false };
        g.C.ProgressiveLoading = false;
        g.C.SetKind(other, Self);
        Assert.That(other.Bar, Is.Not.Null, "the option off");
        Assert.That(g.H.RT.Errors, Is.Empty);
    }
}
