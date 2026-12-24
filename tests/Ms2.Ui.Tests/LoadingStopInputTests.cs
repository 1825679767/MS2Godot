using System;
using System.IO;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field takes input when the loading screen stops, not after its fade: UILoadingProgress::StopProgress
/// (uiloadingprogress.cpp:115-122) turns the key handler's loading lock off (SetModifier1(0)) before it starts the movie's
/// 500 ms fade; StartProgress (:88) turned it on. The fading movie lets the mouse through to the field and the HUD.
/// </summary>
[NonParallelizable]   // FieldMoveCover is process-wide
[DataFixture]
public class LoadingStopInputTests
{
    [TearDown] public void Down() => FieldMoveCover.Lower();

    static LoadingProgressController Controller()
    {
        var c = new LoadingProgressController();
        _ = new UiHost(new Player(new Runtime(), new JsonObject { ["movie"] = "uiloadingprogress" }), c, new UiModel(null));
        return c;
    }

    [TestCase(1)]
    [TestCase(0)]
    public void InputComesBackAsTheFadeStarts(int useFadeOut)
    {
        var c = Controller();
        FieldMoveCover.Raise();   // the move started; the next field loads under the screen
        c.StartProgress(new LoadingProgressController.StartInfo());
        Assert.That(FieldMoveCover.TakesInput, Is.False, "no input while the loading screen is up");
        c.StopProgress(useFadeOut);
        Assert.That(FieldMoveCover.TakesInput, Is.True, "StopProgress: input comes back before the fade, not at OnFadeInComplete");
    }

    /// <summary>The movie itself: a start in the middle of a fade puts the screen up again in full. Whatever the old fade still
    /// answers, the game's state asks whose fade it was (<see cref="LoadingScreenState"/>).</summary>
    [Test, GameData]
    public void AStartInTheMiddleOfAFadeShowsTheScreenAgain()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var c = new LoadingProgressController();
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        int ends = 0;
        c.FadeInComplete += () => ends++;
        double Alpha() => Rt.ToNumber(h.Get(h.Entity, "alpha"));
        void Ticks(int n) { for (int i = 0; i < n; i++) p.Tick(); }
        void Say(string what) => TestContext.WriteLine($"{what}: alpha {Alpha():0.##} visible {h.Get(h.Entity, "visible")} ends {ends}");
        c.StartProgress(new LoadingProgressController.StartInfo());
        Ticks(10); Say("started");
        c.StopProgress(1);
        Ticks(5); Say("in the fade");
        Assert.That(ends, Is.Zero);
        c.StartProgress(new LoadingProgressController.StartInfo());
        Ticks(90); Say("started again");
        Assert.That((Alpha(), Rt.ToBoolean(h.Get(h.Entity, "visible"))), Is.EqualTo((1.0, true)), "the second screen is up");
        int stale = ends;
        c.StopProgress(1);
        Ticks(90); Say("stopped");
        Assert.That(ends, Is.EqualTo(stale + 1), "its own fade answers");
    }

    /// <summary>The wiring no unit reaches: which of the field's paths drops a stop, gives the lock back or leaves a scene.</summary>
    [Test]
    public void EveryWayOutOfAFieldSettlesItsLoadingLock()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        string Read(params string[] p) => File.ReadAllText(Path.Combine(dir!.FullName, "game", Path.Combine(p))).Replace("\r\n", "\n");
        var contents = Read("scripts", "world", "FieldContents.cs");
        foreach (var way in new[] { "void BeginMove(", "void CoverLeave(" })
            Assert.That(Block(contents, way), Does.Match(@"moving = true;\s+LeaveSettle\(\);"), way + " drops the settle of the field it leaves");
        Assert.That(Block(contents, "async void ShowLoadingOverField("), Does.Contain("catch (Exception ex)"), "a failed screenshot does not stop the move");
        var field = Read("scripts", "Field.cs");
        int end = field.IndexOf("EndLoad();   // what was built is shown", StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(0));
        Assert.That(field.IndexOf("World.FieldContents.LoadFailed(this);", end, StringComparison.Ordinal), Is.InRange(end, end + 200), "a failed load gives the lock back");
        var hud = Read("ui", "HudScene.cs");
        Assert.That(Block(contents, "static void ChangeField("), Does.Contain("hud.QueueFieldSwap()"), "two moves in one frame swap the field once");
        Assert.That(Block(hud, "internal void QueueFieldSwap()"), Does.Match(@"if \(fieldSwapQueued\) return;\s+fieldSwapQueued = true;"));
        Assert.That(Block(hud, "public void SwapField()"), Does.Match(@"^\{\s+fieldSwapQueued = false;"), "the next move swaps again");
        var quit = Read("net", "LiveSession.Quit.cs");
        Assert.That(quit.IndexOf("NextMove(out var moveCt)", StringComparison.Ordinal),
            Is.InRange(0, quit.IndexOf("FieldContents.LeaveForLogin(", StringComparison.Ordinal)), "the move under way is given up before the return's screen comes up");
        Assert.That(hud, Does.Match(@"CloseClosableDialogs\(\);\n\s+LeaveCubeBeautyScene\(\);"), "a cube's beauty scene ends with its field");
        Assert.That(Block(hud, "void TaxiKey()"), Does.Contain("if (WorldMapOpen) worldMapSide.SetTaxiMode(1)"), "a map that did not open takes no keys");
        Assert.That(Block(hud, "public override void _Process("), Does.Contain("inputHolds.Tick("));
        var typing = Read("ui", "HudScene.TypingGame.cs");
        int dropped = typing.IndexOf("if (!typingGameMovie.Loaded)", StringComparison.Ordinal);
        Assert.That(dropped, Is.GreaterThan(0));
        Assert.That(typing.IndexOf("c.Opened();", StringComparison.Ordinal), Is.GreaterThan(dropped), "a game that did not load holds nothing");
    }

    [Test]
    public void FadingMovieTakesNoMouseUntilTheNextStart()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        var movie = File.ReadAllText(Path.Combine(dir!.FullName, "game", "ui", "LoadingMovie.cs"));
        string fade = Block(movie, "async void StartFadeOutAfterFrame(");
        int off = fade.IndexOf("view.SetProcessUnhandledInput(false)", StringComparison.Ordinal);
        int stop = fade.IndexOf("Controller.StopProgress(1)", StringComparison.Ordinal);
        Assert.That(off, Is.GreaterThanOrEqualTo(0), "the fading movie stops taking the mouse");
        Assert.That(stop, Is.GreaterThan(off), "the mouse goes through before the fade starts");
        Assert.That(Block(movie, "public void Start("), Does.Contain("view.SetProcessUnhandledInput(true)"),
            "the next loading screen takes the mouse again");
    }

    static string Block(string text, string header)
    {
        int i = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"header not found: {header}");
        int open = text.IndexOf('{', i), depth = 0;
        for (int k = open; k < text.Length; k++)
        {
            if (text[k] == '{') depth++;
            else if (text[k] == '}' && --depth == 0) return text.Substring(open, k - open + 1);
        }
        return text[open..];
    }
}
