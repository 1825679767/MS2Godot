using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The own PC's EP hexagon (uiepprogress, UIEpProgress) run by its own ActionScript (setEP, calcFrame, the timeline's fade
/// and frame 97 hide) and fed by the EP status event, as vfunc_oa0_5 (@0x141931a50) does (reads each data set).
/// </summary>
[DataFixture]
public class EpProgressTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    sealed class Rig
    {
        public UiHost Host;
        public UiModel Model;
        public Player Player;
        public EpProgressController C;
        public long Now = 1000;
        public bool Option = true, Field = true;

        public object Entity => Host.Entity;
        public bool Visible => Rt.ToBoolean(Host.Get(Entity, "visible"));
        public string Label(object clip) => Rt.ToString(Host.Get(clip, "currentLabel"));
        public object Gauge(int i) => Host.Child("gauge" + i, Host.Child("m_ep"));

        public void Ep(long cur, long max)
        {
            Model.Player.EpCur = cur;
            Model.Player.EpMax = max;
            Model.Notify(StatusEvent.Ep);
        }

        /// <summary>The PC's step per frame on the stage (0: it stands still).</summary>
        public float Step;
        float walked;

        /// <summary>A projected frame by the name tag, then one movie frame.</summary>
        public void Frame(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                walked += Step;
                var f = new EpProgressController.Frame
                {
                    Projected = true, X = 640 + walked, Y = 300, Offset = 30, Shift = -5,
                    TagVisible = true, TagPlaced = true, TagX = 640 + walked, TagY = 325, TagTextWidth = 60,
                };
                C.Process(f);
                Player.Tick();
            }
        }
    }

    static Rig Load()
    {
        var r = new Rig();
        r.C = new EpProgressController { Enabled = () => r.Option, InFieldScene = () => r.Field, TickMs = () => r.Now };
        r.Model = new UiModel(Tables());
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 20_000_000, r.C.Libraries);
        p.StageW = 1280; p.StageH = 720;
        r.Player = p;
        r.Host = new UiHost(p, r.C, r.Model);
        Assert.That(r.Host.Load(), Is.True, "uiepprogress load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(r.Entity, Is.Not.Null, "the EpProgress entity");
        return r;
    }

    /// <summary>The own FieldAddUser: MyPC::vfunc_88 starts the gauge in mode 1, then the first EP event (an increase from 0).</summary>
    static Rig Entered(long ep = 120, long max = 120)
    {
        var r = Load();
        r.C.Start(1);
        r.Ep(ep, max);
        r.Frame();
        return r;
    }

    [Test, GameData]
    public void TheEntityIsHiddenOnLoadAndNoEventBeforeADropShowsTheHexagon()
    {
        var r = Load();
        Assert.That(r.Visible, Is.False, "UIPopupEntity's m_58 = 0, and configUI hides it");
        r.C.Start(1);
        r.Ep(120, 120);                  // from m_e0 0: an increase
        r.Frame(3);
        Assert.That(r.C.SetEpCalls, Is.Zero, "no setEP without a drop");
        Assert.That(r.Label(r.Entity), Is.EqualTo("hide"), "the timeline stays on its first frame");
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Child("m_ep"), "alpha")), Is.Zero, "nothing drawn before a setEP");
    }

    [Test, GameData]
    public void AnEpDropShowsTheHexagonDrainingTheSixthItLost()
    {
        var r = Entered();
        r.Ep(100, 120);                  // a dash: 120 -> 100 of 120
        Assert.That(r.C.SetEpCalls, Is.EqualTo(1));
        Assert.That(r.C.LastSetEp, Is.EqualTo((120u, 100u, 120u)));
        Assert.That(r.Visible, Is.True, "setEP shows the clip");
        r.Frame(12);
        Assert.That(r.Label(r.Entity), Is.EqualTo("show"), "the fade in played into the show label");
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Child("m_ep"), "alpha")), Is.EqualTo(1).Within(1e-6));
        // calcFrame(6, 5, i): gauge 5 is the sixth lost, the others stay full
        for (int i = 0; i < 5; i++) Assert.That(r.Label(r.Gauge(i)), Is.EqualTo("normal"), "gauge" + i);
        Assert.That(r.Label(r.Gauge(5)), Is.EqualTo("consume"));
    }

    [Test, GameData]
    public void ARiseSendsNoSetEpAndTheMovieHidesItselfAfterItsLastDrop()
    {
        var r = Entered();
        r.Ep(60, 120);
        r.Frame(30);
        Assert.That(r.Visible, Is.True);
        // the regen back to full: no setEP (vfunc_oa0_5 returns on a rise); the timeline runs on and its frame 97 hides it
        for (int ep = 70; ep <= 120; ep += 10) { r.Ep(ep, 120); r.Frame(5); }
        Assert.That(r.C.SetEpCalls, Is.EqualTo(1), "only the drop called setEP");
        r.Frame(97 - 30 - 30 - 2);
        Assert.That(r.Visible, Is.True, "still shown before frame 97");
        r.Frame(4);
        Assert.That(r.Visible, Is.False, "frame 97: stop() and visible = false, about 1.45 s after the drop");
        Assert.That(r.C.Active, Is.True, "the C++ side still runs (m_84) until a hide test stops it");
        r.Ep(110, 120);
        Assert.That(r.Visible, Is.True, "the next drop shows it again");
        Assert.That(r.C.SetEpCalls, Is.EqualTo(2));
    }

    [Test, GameData]
    public void WithTheOptionOffTheHexagonNeverShows()
    {
        var r = Load();
        r.Option = false;
        r.C.Start(1);
        r.Ep(120, 120);
        r.Frame();
        Assert.That(r.C.Active, Is.False, "vfunc_57 stops it on the first frame");
        for (int ep = 110; ep >= 10; ep -= 20) { r.Ep(ep, 120); r.Frame(3); }
        r.C.SetEp(50, 120);
        r.Frame(3);
        Assert.That(r.C.SetEpCalls, Is.Zero);
        Assert.That(r.Visible, Is.False);
        Assert.That(r.Label(r.Entity), Is.EqualTo("hide"));
    }

    [Test, GameData]
    public void TheOptionTurnedOffWhileShownHidesIt()
    {
        var r = Entered();
        r.Ep(80, 120);
        r.Frame(5);
        Assert.That(r.Visible, Is.True);
        r.Option = false;
        r.Frame();
        Assert.That(r.Visible, Is.False);
        Assert.That(r.C.Active, Is.False);
    }

    [Test, GameData]
    public void DeathAndAnotherSubSceneHideIt()
    {
        var r = Entered();
        r.Ep(80, 120);
        r.Frame(5);
        r.C.Pc0.Dead = true;
        r.Frame();
        Assert.That(r.Visible, Is.False, "dead");
        r.C.Pc0.Dead = false;
        r.Ep(60, 120);                   // started again in mode 0 by the drop
        r.Frame();
        Assert.That(r.Visible, Is.True);
        r.Field = false;                 // an NPC talk
        r.Frame();
        Assert.That(r.Visible, Is.False, "another sub scene");
    }

    /// <summary>
    /// UIEpProgress::vfunc_57 (uiepprogress.cpp:110-125) hides the gauge for every sub scene but the field's: each of the beauty
    /// shop, the UI hide key, the mini games and 0x6200086 hides it while current and shows it again once left.
    /// </summary>
    [TestCase(SubSceneId.BeautyShop)]
    [TestCase(SubSceneId.UiHidden)]
    [TestCase(SubSceneId.MiniGame)]
    [TestCase(SubSceneId.InstanceEntry)]
    [GameData]
    public void EachOtherSubSceneHidesItAndLeavingItShowsItAgain(int subScene)
    {
        var r = Entered();
        var layers = new MovieLayers();
        r.C.InFieldScene = () => layers.InFieldSubScene;
        r.Ep(80, 120);
        r.Frame(5);
        Assert.That(r.Visible, Is.True, "the field's sub scene");
        layers.EnterSubScene(subScene);
        r.Frame();
        Assert.That(r.Visible, Is.False, "sub scene 0x" + subScene.ToString("x"));
        layers.LeaveSubScene(subScene);
        r.Ep(60, 120);                   // started again in mode 0 by the drop
        r.Frame();
        Assert.That(r.Visible, Is.True, "back in the field's sub scene");
    }

    [Test, GameData]
    public void AnEpBallPickupShowsItWithoutADrop()
    {
        var r = Entered(50, 120);
        r.C.SetEp(80, 120);              // scenestategame.cpp:2445
        Assert.That(r.C.LastSetEp, Is.EqualTo((50u, 80u, 120u)));
        Assert.That(r.Visible, Is.True);
        r.Frame(12);
        // calcFrame(2, 4, i): gauges 2 and 3 refill
        Assert.That(r.Label(r.Gauge(2)), Is.EqualTo("recovery"));
        Assert.That(r.Label(r.Gauge(3)), Is.EqualTo("recovery"));
        Assert.That(r.Label(r.Gauge(4)), Is.EqualTo("empty"));
        Assert.That(r.Label(r.Gauge(0)), Is.EqualTo("normal"));
    }

    [Test, GameData]
    public void ItSitsLeftOfTheNameTagTextAndTenUp()
    {
        var r = Entered();
        r.Ep(100, 120);
        r.Frame();
        double w = Math.Ceiling(Rt.ToNumber(r.Host.Get(r.Entity, "width")));
        Assert.That(w, Is.EqualTo(43), "the six gauges' bounds");
        // vfunc_53: tag x - text width / 2 - ceil(width) / 2 - 10, tag y - 10
        Assert.That(Rt.ToNumber(r.Host.Get(r.Entity, "x")), Is.EqualTo(640 - 30 - 21.5 - 10).Within(0.05));
        Assert.That(Rt.ToNumber(r.Host.Get(r.Entity, "y")), Is.EqualTo(325 - 10).Within(0.05));
        // no tag shown: the projected point with vfunc_59 and the pitch shift, 10 up
        var f = new EpProgressController.Frame { Projected = true, X = 500, Y = 200, Offset = 30, Shift = -5 };
        r.C.Process(f);
        Assert.That(Rt.ToNumber(r.Host.Get(r.Entity, "x")), Is.EqualTo(500).Within(0.05));
        Assert.That(Rt.ToNumber(r.Host.Get(r.Entity, "y")), Is.EqualTo(200 + 30 - 5 - 10).Within(0.05));
    }

    [Test, GameData]
    public void AFrameAllocatesNothingWhileItRunsHiddenOrShown()
    {
        var r = Entered();
        r.Frame(30);
        // the n frames run as 4 consecutive parts (the walk goes on across them): the least part is kept (Alloc.LeastOfParts)
        static long Measure(Rig r, int n) => Alloc.LeastOfParts(4, _ => r.Frame(n / 4)) / (n / 4);
        long idle = Measure(r, 120);
        // the PC walks: vfunc_53 places the entity again on every frame (mode 1 keeps the gauge running after the field entry)
        r.Step = 0.5f;
        long walking = Measure(r, 120);
        r.Ep(100, 120);
        long play = Measure(r, 96);
        long after = Measure(r, 120);
        TestContext.Progress.WriteLine($"ep gauge bytes/frame: idle {idle}, walking {walking}, playing {play}, after {after}");
        Assert.That(r.Visible, Is.False, "hidden at its frame 97");
        Assert.That(Rt.ToNumber(r.Host.Get(r.Entity, "x")), Is.EqualTo(640 + 0.5 * (120 + 96 + 120) - 30 - 21.5 - 10).Within(0.05),
            "the entity followed the walk");
        Assert.That(idle, Is.Zero);
        Assert.That(walking, Is.Zero);
        Assert.That(after, Is.Zero);
    }

    [Test, GameData]
    public void AnUnprojectedAnchorStopsIt()
    {
        var r = Entered();
        r.Ep(100, 120);
        r.Frame();
        r.C.Process(new EpProgressController.Frame { Projected = false });
        Assert.That(r.C.Active, Is.False);
        Assert.That(r.Visible, Is.False);
    }
}
