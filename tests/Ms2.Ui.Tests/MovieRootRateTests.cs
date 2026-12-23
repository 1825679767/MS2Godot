using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The rate a loaded movie plays at. MovieImpl has one FrameTime, set from the level-0 movie only (sfr_gfx_01i.cpp:3177), and every dialog
/// is loaded into a root movie, so a dialog's own header rate (24, 30, 59, 61 or 10 in some seventy movies) is never used. GitHub issue
/// #251: the border of the "Go to Event Map" icon (header 24) ran at 40% of the client's speed.
/// </summary>
[DataFixture]
public class MovieRootRateTests
{
    static (PackSet Packs, MovieSource Src) Data { get { if (data.Value.Item1 == null) { var p = TestData.Packs(DataSets.Dir()); data.Value = (p, TestData.Movies(p)); } return data.Value; } }
    static readonly PerDataSet<(PackSet, MovieSource)> data = new();

    /// <summary>A controller with nothing but its movie and its place.</summary>
    sealed class Bare : UiController
    {
        public string Name; public int Layer = CommonDepth.Dialog;
        public override string TypeName => Name;
        public override string Movie => Name;
        protected override string EntityMethod => "";
        public override int LoadLayer => Layer;
    }

    static double HeaderRate(PackSet packs, string movie) =>
        packs.FindByFileName("Resource/Gfx", movie + ".gfx") is { } e ? Ms2.Swf.SwfMovie.ParseLight(packs.Read("Resource/Gfx", e)).FrameRate : 0;

    static IEnumerable<AsMovieClip> Clips(AsDisplayObject o)
    {
        if (o is AsMovieClip m) yield return m;
        if (o is AsContainer c)
            foreach (var k in c.Children.ToArray())
                foreach (var x in Clips(k)) yield return x;
    }

    [Test]
    [GameData]
    public void TheRootMoviesRunAtSixty()
    {
        foreach (var root in new[] { "commonheadupdisplay", "commondamagetext", "main", "commonpostdisplay", "background" })
            Assert.That(HeaderRate(Data.Packs, root), Is.EqualTo(UiController.RootFrameRate), root);
    }

    [Test]
    [GameData]
    public void TheEventIconsBorderPlaysSixtyFramesASecond()
    {
        var lines = new List<string>();
        foreach (var (fps, want) in new[] { (30, 60), (60, 60), (144, 60), (15, 60), (10, 40) })      // 10: FramePacer.MaxFrames a game frame
        {
            var (rt, p) = Data.Src.Open("uientereventfielddialog", x => x.Budget = 40_000_000);
            p.StageW = 1922; p.StageH = 1082;
            var c = new EnterEventFieldDialogController { CurrentField = () => (2000001, false, 0) };
            c.SetFieldId(63000060);
            var h = new UiHost(p, c, new UiModel(GameTables.Shared(Data.Packs, "en")) { HasLocalPlayer = true });
            Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
            var clips = Clips(h.Entity as AsDisplayObject).Where(m => m.isPlaying && m.totalFrames > 1).ToArray();
            Assert.That(clips, Is.Not.Empty, "a clip of the icon plays");
            var border = clips.MaxBy(m => m.totalFrames);
            var pacer = new FramePacer();
            int played = 0, last = border.Frame;
            for (int i = 0; i < 10 * fps; i++)
            {
                p.Advance(1000.0 / fps, pacer.Take(1.0 / fps, p.FrameRate));
                played += (border.Frame - last + border.totalFrames) % border.totalFrames;
                last = border.Frame;
            }
            lines.Add($"{fps} game fps: {border.name} of {border.totalFrames} frames plays {played / 10.0} frames a second, a round in {border.totalFrames * 10.0 / played:F2} s (header {p.HeaderFrameRate})");
            Assert.That(played, Is.EqualTo(10 * want).Within(2), string.Join("\n", lines));
            Assert.That(rt.Errors, Is.Empty);
        }
        TestContext.Out.WriteLine(string.Join("\n", lines));
    }

    /// <summary>Whole list: each movie of the pack whose header is not 60 plays at its root's rate once the host has it.</summary>
    [Test]
    [GameData]
    public void EveryMovieWithAnotherHeaderRatePlaysAtItsRootsRate()
    {
        var model = new UiModel(GameTables.Shared(Data.Packs, "en"));
        var bad = new List<string>();
        int seen = 0;
        foreach (var e in Data.Packs.List("Resource/Gfx").Where(x => Path.GetFileName(x).StartsWith("ui", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            string movie = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
            double header = HeaderRate(Data.Packs, movie);
            if (header == UiController.RootFrameRate) continue;
            seen++;
            var p = new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = movie, ["fps"] = header, ["symbols"] = new System.Text.Json.Nodes.JsonObject() });
            _ = new UiHost(p, new Bare { Name = movie }, model);
            if (p.FrameRate != UiController.RootFrameRate || p.HeaderFrameRate != header || UiController.MovieFrameRate(movie, header) != UiController.RootFrameRate)
                bad.Add($"{movie}: header {header}, plays at {p.FrameRate}");
        }
        Assert.That(seen, Is.GreaterThan(60));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>The two forms of the rule agree for every controller: the windows drawn without a movie ask by the movie's name, the
    /// movies by their controller's layer. A new controller that is a root itself must be named in the first.</summary>
    [Test]
    public void TheRuleByNameIsTheRuleOfEachController()
    {
        const double header = 24;
        var bad = new List<string>();
        int seen = 0;
        foreach (var t in typeof(UiController).Assembly.GetTypes())
        {
            if (t.IsAbstract || !typeof(UiController).IsAssignableFrom(t)) continue;
            var c = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
            string movie; double own;
            try { movie = c.Movie; own = c.MovieFrameRate(header); }
            catch (NullReferenceException) { continue; }        // both come from its row or book, so it is a loaded window
            if (string.IsNullOrEmpty(movie)) continue;
            seen++;
            if (UiController.MovieFrameRate(movie, header) != own) bad.Add($"{t.Name} ({movie}): {own} by its layer, {UiController.MovieFrameRate(movie, header)} by its name");
        }
        Assert.That(seen, Is.GreaterThan(150));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>The tooltip and mouse cursor movies are roots themselves (gfxmanager.cpp:1133, :1151): their own 24.</summary>
    [Test]
    [GameData]
    public void TheMoviesThatAreRootsKeepTheirOwnRate()
    {
        foreach (var c in new UiController[] { new TooltipController(), new MouseCursorController() })
        {
            var (_, p) = Data.Src.Open(c.Movie, x => x.Budget = 40_000_000, c.Libraries);
            _ = new UiHost(p, c, new UiModel(GameTables.Shared(Data.Packs, "en")));
            Assert.That(p.FrameRate, Is.EqualTo(24), c.Movie);
            Assert.That(UiController.MovieFrameRate(c.Movie, p.HeaderFrameRate), Is.EqualTo(24), c.Movie);
        }
    }
}
