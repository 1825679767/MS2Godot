using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The cinematic pane's movie (uicutscenecinematic, needs MS2_DATA) with the controller's calls: every type 1 to 12 reaches
/// the movie's own ActionScript (setCinematic, setSkip, setScript, hideScript, setCaption, setOpening, setIntro, Close) and the
/// movie raises no runtime error.</summary>
[DataFixture]
public class CutSceneCinematicMovieTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Send(CutSceneCinematic c, Action<ByteWriter> f)
    {
        var w = new ByteWriter();
        f(w);
        c.Apply(CinematicPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
    }

    [Test]
    [GameData]
    public void EveryTypeRunsOnTheMoviesActionScript()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        long now = 1000;
        var state = new CutSceneCinematic { Clock = () => now, PlayerName = () => "me", NpcName = id => "npc" + id };
        var c = new CutSceneCinematicController(state);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(c.Loaded, Is.True, "the movie's CutSceneCinematic entity is there");

        Send(state, w => { w.WriteByte(1); w.WriteBool(true); });
        Send(state, w => { w.WriteByte(3); w.WriteInt(4); w.WriteUnicodeString("title"); w.WriteUnicodeString(""); });
        Send(state, w => { w.WriteByte(4); w.WriteByte(2); w.WriteString(""); });
        Send(state, w => { w.WriteByte(6); w.WriteInt(11001217); w.WriteString("11001217"); w.WriteUnicodeString("hello"); w.WriteInt(2000); w.WriteByte(1); });
        state.Update(now);
        for (int i = 0; i < 5; i++) p.Tick();
        now += 2500; state.Update(now);
        Send(state, w => { w.WriteByte(7); });
        Send(state, w =>
        {
            w.WriteByte(10); w.WriteUnicodeString("11"); w.WriteUnicodeString("one"); w.WriteUnicodeString("two");
            w.WriteUnicodeString("6"); w.WriteInt(3500); w.WriteFloat(-0.15f); w.WriteFloat(0.15f); w.WriteFloat(2f);
        });
        Send(state, w => { w.WriteByte(11); w.WriteUnicodeString("open"); w.WriteBool(true); });
        Send(state, w => { w.WriteByte(12); w.WriteUnicodeString("intro"); });
        Send(state, w => { w.WriteByte(5); });
        Send(state, w => { w.WriteByte(2); });
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, "the movie took the calls");
    }

    /// <summary>
    /// The tutorial field's opening (cinematic UI 1 then 4: the key group on and the fade background, cinematic 4) ends with the key
    /// group off and a close; the job field's next cut scene turns the key group on again with no background of its own (cinematic
    /// UI 1 only). The client unloads the pane's movie as the sub scene is left (vfunc_3 @0x141907630 -> FUN_1422dc080, the mode 0
    /// by vfunc_26) and loads it anew as the next one is entered (vfunc_2 @0x1419075c0), so that cut scene draws the field, not the
    /// fade held at its last frame. Here the pane is made the way the HUD makes it: only while <see cref="CutSceneCinematic.Wanted"/>.
    /// </summary>
    [Test]
    [GameData]
    public void NextCutSceneDrawsNoFadeOfTheLastOne()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        long now = 1000;
        var state = new CutSceneCinematic { Clock = () => now, PlayerName = () => "me", NpcName = id => "npc" + id };
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        (UiHost Host, Player Player)? pane = null;
        int Backgrounds(UiHost h) => System.Convert.ToInt32(h.Get(h.Child("m_bgLayer"), "numChildren"));
        void Frame()
        {
            // the HUD's pane: made while the sub scene is current, gone when it is left
            if (state.Wanted && pane == null)
            {
                var c = new CutSceneCinematicController(state);
                var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
                p.StageW = 1280; p.StageH = 720;
                var host = new UiHost(p, c, model);
                Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
                pane = (host, p);
            }
            else if (!state.Wanted && pane is { } gone) { gone.Host.Unload(); state.Pane = null; pane = null; }
            pane?.Player.Tick();
        }
        void Frames(int n) { for (int i = 0; i < n; i++) Frame(); }

        Send(state, w => { w.WriteByte(1); w.WriteBool(true); });
        Frames(10);
        int bare = Backgrounds(pane!.Value.Host);
        Send(state, w => { w.WriteByte(3); w.WriteInt(4); w.WriteUnicodeString(""); w.WriteUnicodeString(""); });
        Frames(30);
        Assert.That(Backgrounds(pane!.Value.Host), Is.EqualTo(bare + 1), "cinematic 4 puts the fade background up");
        Send(state, w => { w.WriteByte(1); w.WriteBool(false); });
        Send(state, w => { w.WriteByte(2); });
        Frames(10);
        Assert.That(state.Wanted, Is.False, "the pane's movie goes with the sub scene");
        state.FieldUnloaded();
        Frames(10);

        Send(state, w => { w.WriteByte(1); w.WriteBool(true); });
        Frames(30);
        Assert.That(state.Mode, Is.EqualTo(0), "the next sub scene's pane replays no mode");
        Assert.That(Backgrounds(pane!.Value.Host), Is.EqualTo(bare), "the next cut scene draws no fade of the last one");
    }

    /// <summary>Layout hands the movie the client size and the viewport factor (setStageSize), and the movie fills the stage with it:
    /// the pane must be given the factor (a 1280 window has a 1835 wide stage), else the movie lays out in a stage one factor too small.</summary>
    [Test]
    [GameData]
    public void StageSizeScaleFillsTheStage()
    {
        var d = DataSets.Dir();
        var pk = new PackSet(d);
        var ms = new MovieSource(k => pk.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? pk.Read("Resource/Gfx", e) : null);
        double EntityWidth(double scale)
        {
            var c = new CutSceneCinematicController(new CutSceneCinematic()) { ClientWidth = 1280, ClientHeight = 720, MovieScale = scale };
            var (rt, p) = ms.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1835; p.StageH = 1032;
            var host = new UiHost(p, c, new UiModel(GameTables.Shared(pk, "en")) { HasLocalPlayer = true });
            Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            c.Layout(1835, 1032);
            for (int i = 0; i < 3; i++) p.Tick();
            return System.Convert.ToDouble(host.Get(host.Entity, "width"));
        }
        double one = EntityWidth(1), scaled = EntityWidth(1835.0 / 1280);
        TestContext.WriteLine($"entity width at scale 1: {one}, at 1835/1280: {scaled}");
        Assert.That(one, Is.LessThan(1835), "scale 1 leaves the movie short of the 1835 wide stage");
        Assert.That(scaled, Is.GreaterThanOrEqualTo(1835), "the factor makes the movie cover the whole stage");
    }

    /// <summary>vfunc_43 (@0x141907b60, uicutscenecinematic.cpp:208-217): the entity is placed with vfunc_2(5, 1, 1), one unit in
    /// from the stage's left edge (and top, until setStageSize places the y).</summary>
    [Test]
    [GameData]
    public void TheCinematicSitsOneUnitInFromTheLeftEdge()
    {
        var pk = new PackSet(DataSets.Dir());
        var ms = new MovieSource(k => pk.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? pk.Read("Resource/Gfx", e) : null);
        var c = new CutSceneCinematicController(new CutSceneCinematic()) { ClientWidth = 1280, ClientHeight = 720, MovieScale = 1 };
        var (rt, p) = ms.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, new UiModel(GameTables.Shared(pk, "en")) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        c.Layout(1280, 720);
        // the movie's setStageSize, called after the align (as the client does), sets the entity's y itself; the x stays the align's
        Assert.That(System.Convert.ToDouble(host.Get(host.Entity, "x")), Is.EqualTo(1.0));
    }
}
