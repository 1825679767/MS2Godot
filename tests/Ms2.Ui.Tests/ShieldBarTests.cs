using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The shield gauge (uishieldbar, UIShieldBar 0x4f77) run by its own ActionScript and fed by a player's AdditionalBuffList:
/// AddBuffUI (additionalcli_2.cpp:1253-1254), the value change of DecodeModifyPacket (additionalcli_1.cpp:200-206) and
/// RemoveBuffUI (:1281-1285) (needs MS2_DATA).
/// </summary>
[DataFixture]
public class ShieldBarTests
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

    sealed class Recorder : IShieldBar
    {
        public readonly List<string> Calls = new();
        public void Set(long cur, long max) => Calls.Add($"set {cur} {max}");
        public void SetShown(bool shown) => Calls.Add("shown " + shown);
        public void Change(long cur, long max) => Calls.Add($"change {cur} {max}");
        public void Stop() => Calls.Add("stop");
    }

    const uint FlatShield = 1, ShareShield = 2, Plain = 3;

    static AdditionalLevelData Level(uint id, ushort level) => id switch
    {
        FlatShield => new AdditionalLevelData { Level = level, ShieldHpValue = 1000, Parent = new AdditionalData { Id = id } },
        ShareShield => new AdditionalLevelData { Level = level, ShieldHpByTargetMaxHp = 0.1f, Parent = new AdditionalData { Id = id } },
        Plain => new AdditionalLevelData { Level = level, IconOnOff = 1, Icon = "a.png", Parent = new AdditionalData { Id = id } },
        _ => null,
    };

    static BuffPacket Add(int key, uint id, long shield) => new(BuffPacket.Add, 5, key, 5, 0, new BuffState(0, 0, id, 1, 1, 1), shield);
    static BuffPacket Value(int key, long shield) => new(BuffPacket.Modify, 5, key, 5, BuffPacket.ModifyValue, null, shield);
    static BuffPacket Remove(int key) => new(BuffPacket.Remove, 5, key, 5, 0, null, null);

    [Test]
    public void AShieldLevelFeedsTheOwnersShieldBar()
    {
        var r = new Recorder();
        bool dead = false;
        var list = new AdditionalBuffList(Level) { OwnerIsMyPc = true, ShieldBar = () => r, OwnerDead = () => dead };
        // AddBuffUI: PCBase::UpdateShieldBar((int)m_nShieldValue, true) = FUN_140e85f10(n, n), FUN_140e85ed0(1)
        list.Apply(Add(10, FlatShield, 1000));
        // DecodeModifyPacket flag 2: SetShieldValue, then AdditionalCli::UpdateShieldBar with the add's max
        list.Apply(Value(10, 400));
        list.Apply(Remove(10));
        Assert.That(r.Calls, Is.EqualTo(new[] { "set 1000 1000", "shown True", "change 400 1000", "stop" }));

        r.Calls.Clear();
        list.Apply(Add(11, Plain, 50));
        list.Apply(Value(11, 20));
        list.Apply(Remove(11));
        Assert.That(r.Calls, Is.Empty, "a level without a shield leaves the bar alone");

        list.Apply(Add(12, ShareShield, 300));
        Assert.That(r.Calls, Is.EqualTo(new[] { "set 300 300", "shown True" }), "hpByTargetMaxHP above 0 is a shield level too");

        r.Calls.Clear();
        dead = true;
        list.Apply(Add(13, FlatShield, 900));
        Assert.That(r.Calls, Is.Empty, "UpdateShieldBar does nothing for a dead owner");
        list.Apply(Remove(13));
        Assert.That(r.Calls, Is.EqualTo(new[] { "stop" }), "RemoveBuffUI stops the bar whatever the owner's state");
    }

    sealed class Rig
    {
        public ShieldBarController C;
        public UiHost H;
        public ShieldBarController.Actor A = new() { ObjectId = 7, Offset = 32 };
        public bool Gate = true;
        public (float, float, float)? Point = (640f, 360f, 0f);
        public void Frame() { C.Process(_ => Point); H.Player.Tick(); }
    }

    static Rig New()
    {
        var g = new Rig();
        g.C = new ShieldBarController { OffsetY = -10 };
        g.C.Gate = _ => g.Gate;
        g.H = Load(g.C);
        return g;
    }

    object Shield(Rig g, ShieldBarController.Entity e) => g.H.Get(e.Clip, "m_shield");
    double GaugeWidth(Rig g, ShieldBarController.Entity e) => Rt.ToNumber(g.H.Get(g.H.Get(g.H.Get(Shield(g, e), "m_gauge"), "gauge"), "width"));

    [Test, GameData]
    public void TheBarOpensWithTheShieldAndFollowsItsValue()
    {
        var g = New();
        Assert.That(g.C.BarOf(g.A, false), Is.Null, "no bar while the owner's gate is off (vfunc_81)");
        var e = g.C.BarOf(g.A, true);
        Assert.That(e, Is.Not.Null);
        Assert.That(e.ClipVisible, Is.False, "made hidden");
        e.Set(1000, 1000);
        g.Frame();
        Assert.That((e.Opens, e.Hides), Is.EqualTo((0, 1)), "not shown before m_b0 (vfunc_8): hidden once");
        e.SetShown(true);
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(1), "open(cur, max)");
        Assert.That(e.ClipVisible, Is.True);
        Assert.That(Rt.ToBoolean(g.H.Get(Shield(g, e), "visible")), Is.True);
        Assert.That(e.GaugeWidth, Is.GreaterThan(0), "m_b8: the gauge's full width");
        Assert.That(GaugeWidth(g, e), Is.EqualTo(e.GaugeWidth).Within(1));
        double clipWidth = Math.Ceiling(Rt.ToNumber(g.H.Get(e.Clip, "width")));
        Assert.That(e.X, Is.EqualTo(640f - (int)clipWidth / 2), "x less half the clip's whole width");
        Assert.That(e.Y, Is.EqualTo(360f + 32f - 10f), "y plus the actor's offset and ShieldBarOffsetY");

        // FUN_140e85fc0 on a hit: the gauge drawn at the new share on the next frame
        e.Change(400, 1000);
        g.Frame();
        Assert.That(GaugeWidth(g, e), Is.EqualTo((int)(0.4f * e.GaugeWidth)).Within(0.01));
        Assert.That(e.Changed, Is.False);

        // the gate off hides it once (vfunc_7: m_shield "_hide"), the gate on opens it again
        g.Gate = false;
        g.Frame();
        g.Frame();
        Assert.That(e.Hides, Is.EqualTo(2), "hidden once more");
        g.Gate = true;
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(2));

        // an empty shield stops it (vfunc_3)
        e.Change(0, 1000);
        Assert.That(e.Active, Is.False);
        Assert.That(e.Hides, Is.EqualTo(3));

        // the owner leaves: released to the pool and handed to the next actor without a new clip
        g.C.Remove(g.A);
        Assert.That(g.C.Entities.ContainsKey(7), Is.False);
        var next = g.C.BarOf(new ShieldBarController.Actor { ObjectId = 8 }, true);
        Assert.That(next, Is.SameAs(e));
        Assert.That((next.Cur, next.Max, next.ShieldShown, g.C.ClipsMade), Is.EqualTo((0L, 0L, false, 1)));
        Assert.That(g.H.RT.Errors, Is.Empty);
    }

    /// <summary>A shield added in the frame its clip is made (the first shield of an owner) opens before the movie ticks again:
    /// the clip's configUI (visible = false, m_shield.visible = false) must not run after the open.</summary>
    [Test, GameData]
    public void AShieldAddedInTheFrameItsClipIsMadeShows()
    {
        var g = New();
        var e = g.C.BarOf(g.A, true);
        e.Set(500, 500);
        e.SetShown(true);
        g.C.Process(_ => g.Point);
        Assert.That(e.Opens, Is.EqualTo(1));
        Assert.That(Rt.ToBoolean(g.H.Get(e.Clip, "visible")), Is.True, "the clip");
        Assert.That(Rt.ToBoolean(g.H.Get(Shield(g, e), "visible")), Is.True, "m_shield");
        g.H.Player.Tick();
        Assert.That(Rt.ToBoolean(g.H.Get(e.Clip, "visible")), Is.True, "still shown after the next tick");
        Assert.That(g.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ADeadOrFarOwnerHidesTheBar()
    {
        var g = New();
        var e = g.C.BarOf(g.A, true);
        e.Set(500, 500);
        e.SetShown(true);
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(1));
        g.A.Dead = true;
        g.Frame();
        Assert.That(e.Hides, Is.EqualTo(1), "a dead owner hides it (vfunc_8)");
        g.A.Dead = false;
        g.A.Distance = 401;
        g.Frame();
        Assert.That(e.Hides, Is.EqualTo(1), "still hidden past HpBarDistance");
        Assert.That(e.Opens, Is.EqualTo(1));
        g.A.Distance = 399;
        g.Frame();
        Assert.That(e.Opens, Is.EqualTo(2));
        Assert.That(g.H.RT.Errors, Is.Empty);
    }

    [Test]
    public void TheTotalShieldValueSumsTheEnabledShields()
    {
        // AdditionalCliList::GetTotalShieldValue (additionalcli_2.cpp:521-534): skips a zero shield and a disabled effect
        var list = new AdditionalBuffList(Level);
        Assert.That(list.TotalShieldValue(), Is.EqualTo(0));
        list.Apply(Add(10, FlatShield, 1000));
        list.Apply(Add(11, ShareShield, 300));
        list.Apply(Add(12, Plain, 0));
        list.Apply(new BuffPacket(BuffPacket.Add, 5, 13, 5, 0, new BuffState(0, 0, FlatShield, 1, 1, 0), 700L));
        Assert.That(list.TotalShieldValue(), Is.EqualTo(1300));
        list.Apply(Value(10, 400));
        Assert.That(list.TotalShieldValue(), Is.EqualTo(700));
        list.Apply(Remove(11));
        Assert.That(list.TotalShieldValue(), Is.EqualTo(400));
    }
}
