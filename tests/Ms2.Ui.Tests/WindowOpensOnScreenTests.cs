using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A movable window must open with its top left corner on the stage (riyukuro/MS2Godot#237: the dungeon directory opened with its title bar
/// and combo cut off). The movie's alignment() centres the window, so a stage shorter than the 979 high dungeon directory gave it a
/// negative top. Needs the game data (GMS2 and restore).
/// </summary>
[DataFixture]
public class WindowOpensOnScreenTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    // the stages the client gives a 1920x1080, 1366x768 and 1280x720 window (UiScale.MovieStage: (window + 2) * viewport factor), the
    // smaller ones a UI scale above 100% or an ultrawide safe zone gives, and the one that showed #237 (a stage 880 high: top -49.5)
    public static readonly (int W, int H)[] Stages = { (1922, 1082), (1763, 992), (1837, 1034), (1600, 900), (1920, 880), (1280, 720) };

    /// <summary>The stages of a 1920x1080 and a 1280x720 window (UiScale.MovieStage), where the dungeon directory's frame fits.</summary>
    public static readonly (int W, int H)[] WindowStages = { (1922, 1082), (1837, 1034) };

    static GameTables Init()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        return tables ??= new GameTables(packs, "en");
    }

    static (DungeonRoomDialogController C, UiHost H, Player P) OpenDungeonRoom(int w, int h)
    {
        var t = Init();
        var c = new DungeonRoomDialogController(new PartyBook()) { LocalPlayer = () => ((ushort)60, 0u) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = w; p.StageH = h;
        var host = new UiHost(p, c, new UiModel(t));
        host.ClientStageW = w; host.ClientStageH = h;
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();   // the open tween ends
        return (c, host, p);
    }

    static (double X, double Y, double W, double H) Rect(UiHost h) =>
        (Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y")), Rt.ToNumber(h.Get(h.Entity, "width")), Rt.ToNumber(h.Get(h.Entity, "height")));

    [Test, GameData]
    public void TheDungeonDirectoryOpensWithItsTopLeftOnTheStage([ValueSource(nameof(Stages))] (int W, int H) stage)
    {
        var (_, h, _) = OpenDungeonRoom(stage.W, stage.H);
        var r = Rect(h);
        Assert.That(r.Y, Is.GreaterThanOrEqualTo(-0.5), $"top on a {stage.W}x{stage.H} stage ({r.W}x{r.H} window at {r.X},{r.Y})");
        Assert.That(r.X, Is.GreaterThanOrEqualTo(-0.5), $"left on a {stage.W}x{stage.H} stage");
        if (stage.H >= r.H) Assert.That(r.Y + r.H, Is.LessThanOrEqualTo(stage.H + 0.5), "a window that fits stays whole on the stage");
    }

    /// <summary>
    /// The movie centres by the entity's height, which counts the content its scroll panel keeps under a mask: in the current game data
    /// the dungeon directory's entity is 1181 high around a 979 high frame, so on the 1922x1082 stage of a 1920x1080 window it opened at
    /// -49.5 with its title bar cut off (riyukuro/MS2Godot#237, the tester's -46). A window that fits its stage is centred by what it shows.
    /// </summary>
    [Test, GameData]
    public void TheDungeonDirectoryIsCentredByItsFrameNotByTheContentUnderItsScrollMask([ValueSource(nameof(WindowStages))] (int W, int H) stage)
    {
        var (w, h) = stage;
        var (_, host, _) = OpenDungeonRoom(w, h);
        var vis = ((AsContainer)host.Entity).VisibleBounds();
        var r = Rect(host);
        TestContext.Out.WriteLine($"entity {r.W}x{r.H}, shows {vis.W}x{vis.H}, on a {w}x{h} stage at {r.X},{r.Y}");
        Assert.That(vis.H, Is.LessThanOrEqualTo(h), "the frame fits the stage");
        Assert.That(r.Y, Is.EqualTo((h - vis.H) / 2).Within(1), $"top: centred by the {vis.H} high frame, not by the {r.H} high entity");
        Assert.That(r.X, Is.EqualTo((w - vis.W) / 2).Within(1), "left");
    }

    /// <summary>The window is open and the stage shrinks and grows (a window resize, a UI scale change): UIDialog's resize keeps the
    /// position's ratio and the layout aligns again; the top stays on the stage at every step.</summary>
    [Test, GameData]
    public void TheDungeonDirectoryKeepsItsTopOnTheStageThroughAResize()
    {
        var (c, h, p) = OpenDungeonRoom(1922, 1082);
        double ow = 1922, oh = 1082;
        foreach (var (w, ht) in new[] { (1920, 880), (1280, 720), (1922, 1082), (1600, 900) })
        {
            p.StageW = w; p.StageH = ht; h.ClientStageW = w; h.ClientStageH = ht;
            c.Resize(ow, oh, w, ht);
            for (int i = 0; i < 5; i++) p.Tick();
            var r = Rect(h);
            Assert.That(r.Y, Is.GreaterThanOrEqualTo(-0.5), $"top after the resize to {w}x{ht}");
            Assert.That(r.X, Is.GreaterThanOrEqualTo(-0.5), $"left after the resize to {w}x{ht}");
            ow = w; oh = ht;
        }
    }

    /// <summary>Every ui movie that aligns itself and has a drag bar (a movable window), opened bare on each stage: its top left corner is on
    /// the stage (a window wider than the stage keeps within the drag clamp). The names of the windows that open outside are in the failure message.</summary>
    [Test, GameData]
    public void EveryMovableWindowOpensWithItsTopLeftOnTheStage()
    {
        Init();
        var outside = new List<string>();
        var wide = new List<string>();
        int aligned = 0, movable = 0;
        foreach (var e in packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileNameWithoutExtension(e);
            if (!name.StartsWith("ui", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (w, ht) in Stages)
            {
                var c = new Bare(name.ToLowerInvariant());
                Player p;
                try { (_, p) = src.Open(c.Movie, r => r.Budget = 5_000_000, c.Libraries); }
                catch (Exception) { break; }
                if (p == null) break;
                p.StageW = w; p.StageH = ht;
                var host = new UiHost(p, c, new UiModel(tables));
                host.ClientStageW = w; host.ClientStageH = ht;
                bool ok;
                try { ok = host.Load(); } catch (Exception) { break; }
                if (!ok || host.Entity == null) break;
                if (w == Stages[0].W) aligned++;
                if (!c.IsDraggable) break;
                if (w == Stages[0].W) movable++;
                for (int i = 0; i < 30; i++) p.Tick();
                var r = Rect(host);
                // a window wider than the stage may hang over the left edge as far as the drag clamp allows (right edge flush with the stage)
                double minX = Math.Min(0, w - r.W);
                if (r.Y < -0.5 || r.X < minX - 0.5) outside.Add($"{name} {w}x{ht}: {r.W:0}x{r.H:0} at {r.X:0},{r.Y:0}");
                else if (r.X < -0.5) wide.Add($"{name} {w}x{ht}");
            }
        }
        TestContext.Out.WriteLine($"{aligned} ui movies align themselves, {movable} of them are movable windows; outside: {outside.Count}");
        foreach (var o in outside) TestContext.Out.WriteLine("OUTSIDE " + o);
        TestContext.Out.WriteLine($"{wide.Count} windows wider than the stage are centred and overhang the left edge within the drag clamp: " + string.Join(", ", wide));
        Assert.That(aligned, Is.GreaterThan(50), "ui movies that align themselves");
        Assert.That(movable, Is.GreaterThan(20), "movable windows");
        Assert.That(outside, Is.Empty, "movable windows that open with the top or left outside the stage");
    }

    /// <summary>A bare dialog on any movie's alignment(): the window is whatever the movie centres.</summary>
    sealed class Bare : UiController
    {
        readonly string movie;
        public Bare(string movie) { this.movie = movie; }
        public override string Movie => movie;
        protected override string EntityMethod => "alignment";
    }
}
