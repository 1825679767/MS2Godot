using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public class UltrawideStageSizeTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Data()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
    }

    /// <summary>What the game passes for a window: the movie scale (UiScale.MovieScale at the default options) and the stage.</summary>
    static (float Scale, int StageW, int StageH) Window(int w, int h)
    {
        float f = GameOption.Interface.ScaledViewportFactor(w, h, GameOption.Interface.EffectiveScale(1f, w, h), GameOption.Interface.DefaultExperimentalScale);
        return (f, (int)(w * f), (int)(h * f));
    }

    static (UiHost H, Player P) Open(UiController c, int stageW, int stageH, UiModel model = null)
    {
        Data();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = stageW; p.StageH = stageH;
        var h = new UiHost(p, c, model ?? new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();
        return (h, p);
    }

    static RectD Bounds(object o) => ((AsDisplayObject)o).GetBounds(null);

    static readonly (int W, int H)[] Sizes = { (1280, 720), (1920, 1080), (1920, 1200), (1024, 768), (2560, 1080), (3440, 1440), (5120, 1440) };

    static TalkCinematicController Talk(int w, int h, float f) => new()
    {
        Talking = true, TalkNpcId = 11000349, ButtonSet = 1, Content = new() { Script = "x" },
        NpcName = _ => "n", NpcIllust = _ => "", FileExists = _ => false, ClientWidth = w, ClientHeight = h, MovieScale = f,
    };

    static object Bar(UiHost h, string name) => h.Get(h.Get(h.Get(h.Entity, "m_container"), name), "instance");

    /// <summary>On 2:1 and wider windows both letterbox bars span the whole stage, also after a second layout (a resize).</summary>
    [Test]
    [GameData]
    public void TalkLetterboxSpansTheUltrawideStage([Values(2560, 3440, 5120)] int w)
    {
        int h = w == 2560 ? 1080 : 1440;
        var (f, sw, sh) = Window(w, h);
        var t = Talk(w, h, f);
        var (host, _) = Open(t, sw, sh);
        for (int k = 0; k < 2; k++)
        {
            t.Layout(sw, sh);
            foreach (var bar in new[] { "m_upperCut", "m_lowerCut" })
            {
                var b = Bounds(Bar(host, bar));
                Assert.That(b.X, Is.EqualTo(0).Within(1), $"{w}x{h} {bar} left, layout {k}");
                Assert.That(b.X + b.W, Is.EqualTo(sw).Within(1), $"{w}x{h} {bar} right, layout {k}");
            }
        }
    }

    /// <summary>16:9, 16:10 and 4:3 keep the movie's own bars: the layout gives what setStageSize alone gives.</summary>
    [Test]
    [GameData]
    public void TalkLetterboxIsTheMoviesBelowTwoToOne([Values(1280, 1920, 1921, 1024)] int w)
    {
        int h = w switch { 1280 => 720, 1920 => 1080, 1921 => 1200, _ => 768 };
        if (w == 1921) w = 1920;
        var (f, sw, sh) = Window(w, h);
        var t = Talk(w, h, f);
        var (host, _) = Open(t, sw, sh);
        t.Layout(sw, sh);
        var ours = (Bounds(Bar(host, "m_upperCut")), Bounds(Bar(host, "m_lowerCut")));
        host.Align(host.Entity, 5, 0, 0);
        host.Invoke("setStageSize", w, h, (double)f);
        var movie = (Bounds(Bar(host, "m_upperCut")), Bounds(Bar(host, "m_lowerCut")));
        Assert.That(ours, Is.EqualTo(movie), $"{w}x{h}");
    }

    /// <summary>16:9, 16:10 and 4:3 on a page without a screen fade: the whole talk movie (entity, bars, script panel, its
    /// buttons) lies where setStageSize alone puts it. The fade fit only moves the empty fade layer, which a fade page fills.</summary>
    [Test]
    [GameData]
    public void TalkLayoutIsTheMoviesOnAPageWithoutAFadeBelowTwoToOne([Values(0, 1, 2, 3)] int size)
    {
        var (w, h) = Sizes[size];
        var (f, sw, sh) = Window(w, h);
        RectD[] Parts(UiHost host)
        {
            var container = host.Get(host.Entity, "m_container");
            Assert.That(Rt.ToNumber(host.Get(host.Get(container, "m_screenEffect"), "numChildren")), Is.EqualTo(0), "no fade on the page");
            var script = host.Invoke(container, "getChildByName", "m_script");
            return new[] { Bounds(host.Entity), Bounds(Bar(host, "m_upperCut")), Bounds(Bar(host, "m_lowerCut")), Bounds(script),
                Bounds(host.Get(script, "m_buttons")) };
        }
        // ours: the controller's layout (align, setStageSize, then the bar and fade fits)
        var t = Talk(w, h, f);
        var (ours, _) = Open(t, sw, sh);
        t.Layout(sw, sh);
        // the movie's: a second talk laid out by align and setStageSize alone, the same number of times (the movie's own
        // setStageSize moves the talk's page art again on every call, so both sides take exactly one)
        var (movie, _) = Open(Talk(w, h, f), sw, sh);
        movie.Align(movie.Entity, 5, 0, 0);
        movie.Invoke("setStageSize", w, h, (double)f);
        Assert.That(Parts(ours), Is.EqualTo(Parts(movie)), $"{w}x{h}");
    }

    static IEnumerable<AsTextField> Fields(AsDisplayObject o) => o switch
    {
        { IsVisible: false } => [],
        AsTextField t => [t],
        AsContainer c => c.Children.ToList().SelectMany(Fields),
        _ => [],
    };

    /// <summary>A talk told of a part of the screen (a touch screen's safe area) keeps its text and buttons inside it, its bars
    /// over the whole stage, and stays there at the next layout.</summary>
    [Test]
    [GameData]
    public void TalkKeepsToItsPartOfTheScreen([Values(3120, 1280)] int w)
    {
        var (h, left) = w == 3120 ? (1440, 145) : (720, 60);
        var (f, sw, sh) = Window(w, h);
        var t = Talk(w - 2 * left, h, f);
        t.ClientLeft = () => left;
        var (host, _) = Open(t, sw, sh);
        RectD last = default;
        for (int k = 0; k < 2; k++)
        {
            t.Layout(sw, sh);
            var script = host.Invoke(host.Get(host.Entity, "m_container"), "getChildByName", "m_script");
            var texts = Fields((AsDisplayObject)host.Entity).Where(o => !string.IsNullOrWhiteSpace(o.text)).ToList();
            Assert.That(texts, Is.Not.Empty, "the talk shows no text");
            foreach (var o in texts)
            {
                var b = Bounds(o);
                Assert.That(b.X, Is.GreaterThanOrEqualTo(left * f - 1), $"\"{o.text}\" left, layout {k}: {b}");
                Assert.That(b.X + b.W, Is.LessThanOrEqualTo((w - left) * f + 1), $"\"{o.text}\" right, layout {k}: {b}");
            }
            foreach (var bar in new[] { "m_upperCut", "m_lowerCut" })
            {
                var b = Bounds(Bar(host, bar));
                Assert.That(b.X, Is.EqualTo(0).Within(1), $"{bar} left, layout {k}");
                Assert.That(b.X + b.W, Is.EqualTo(sw).Within(1), $"{bar} right, layout {k}");
            }
            var now = Bounds(script);
            Assert.That(now.X + now.W / 2, Is.EqualTo(sw / 2.0).Within(60 * f), $"the text panel is not in the middle: {now}");
            if (k > 0) Assert.That(now, Is.EqualTo(last));
            last = now;
        }
    }

    /// <summary>A page's screen fade (setData "mask_black" fadeout) covers the whole stage at every window shape, also after
    /// a second layout (a resize).</summary>
    [Test]
    [GameData]
    public void TalkScreenFadeCoversTheStage([Values(0, 1, 2, 3, 4, 5, 6)] int size)
    {
        var (w, h) = Sizes[size];
        var (f, sw, sh) = Window(w, h);
        var t = Talk(w, h, f);
        var (host, _) = Open(t, sw, sh);
        var fx = host.Get(host.Get(host.Entity, "m_container"), "m_screenEffect");
        for (int k = 0; k < 2; k++)
        {
            t.Layout(sw, sh);
            host.Invoke(fx, "setData", host.Obj(("movie", "mask_black"), ("action", "fadeout"), ("value", (uint)1)));
            var b = Bounds(fx);
            Assert.That(new[] { b.X, b.Y, b.X + b.W, b.Y + b.H }, Is.EqualTo(new double[] { 0, 0, sw, sh }).Within(1.5), $"{w}x{h} layout {k}");
        }
    }

    /// <summary>A cutscene movie open at a window, playing (setCinematic), with its skip prompt.</summary>
    static (CutSceneCinematicController C, UiHost H, AsDisplayObject Skip, int StageW, int StageH, double L7) Cut(int size)
    {
        var (w, h) = Sizes[size];
        var (f, sw, sh) = Window(w, h);
        var c = new CutSceneCinematicController(new CutSceneCinematic()) { ClientWidth = w, ClientHeight = h, MovieScale = f };
        var (host, p) = Open(c, sw, sh);
        host.Invoke("setCinematic", (uint)1, "t");
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, host, (AsDisplayObject)host.Get(host.Entity, "m_skip"), sw, sh, (w - h * 1.6) * 0.5 * f);
    }

    /// <summary>Below 2:1 the skip prompt sits where the movie's first setStageSize puts it (the authored 1660, plus
    /// 2 * m_offsetX on the 4:3 and 16:10 branch: 1294 at 1024x768), and stays there on every further layout (a resize),
    /// also with setSkip's shift for a short key label.</summary>
    [Test]
    [GameData]
    public void CutsceneSkipStaysWhereTheMoviePutsIt([Values(0, 1, 2, 3)] int size)
    {
        var (c, host, skip, sw, sh, l7) = Cut(size);
        var (w, h) = Sizes[size];
        double expect = 1660 + (h * 1.6 < w && (double)h / w > 0.5 ? 0 : 2 * l7);
        if (size == 3) Assert.That(expect, Is.EqualTo(1294).Within(1));
        for (int k = 0; k < 3; k++)
        {
            c.Layout(sw, sh);
            Assert.That(skip.x, Is.EqualTo(expect).Within(0.5), $"{w}x{h} layout {k}");
        }
        host.Invoke("setSkip", true, "ddd", "f");
        double shifted = skip.x;
        for (int k = 0; k < 3; k++)
        {
            c.Layout(sw, sh);
            Assert.That(skip.x, Is.EqualTo(shifted).Within(0.5), $"{w}x{h} label shift, layout {k}");
        }
    }

    /// <summary>On 2:1 and wider windows the skip prompt is on the screen, as far from its right edge as it is from the
    /// 16:10 area's right edge on a 16:10 window (1920 - 1660 movie units), on every layout.</summary>
    [Test]
    [GameData]
    public void CutsceneSkipOnScreenUltrawide([Values(4, 5, 6)] int size)
    {
        var (c, host, skip, sw, sh, _) = Cut(size);
        for (int k = 0; k < 3; k++)
        {
            c.Layout(sw, sh);
            double s = ((AsDisplayObject)host.Entity).ToGlobalMatrix().A;
            double gx = skip.Parent.LocalToGlobal(skip.x, skip.y).X;
            Assert.That(sw - gx, Is.EqualTo((1920 - 1660) * s).Within(3), $"{Sizes[size]} layout {k}");
        }
    }

    /// <summary>On 2:1 and wider windows the cutscene background covers the whole stage width, on every layout.</summary>
    [Test]
    [GameData]
    public void CutsceneBackgroundSpansUltrawideStage([Values(4, 5, 6)] int size)
    {
        var (c, host, _, sw, sh, _) = Cut(size);
        var bg = host.Get(host.Entity, "m_bgLayer");
        for (int k = 0; k < 3; k++)
        {
            c.Layout(sw, sh);
            var b = Bounds(bg);
            Assert.That(new[] { b.X, b.X + b.W }, Is.EqualTo(new double[] { 0, sw }).Within(1.5), $"{Sizes[size]} layout {k}");
        }
    }

    /// <summary>The cutscene background still covers the ultrawide stage on the frames after a layout, from every window before it.</summary>
    [Test]
    [GameData]
    public void CutsceneBackgroundKeepsTheUltrawideStageAfterAResize([Values(0, 1, 2, 3, 4)] int from, [Values(4, 5, 6)] int to)
    {
        var (c, host, _, _, _, _) = Cut(from);
        var now = Sizes[from];
        c.ClientSize = () => (now.W, now.H, Window(now.W, now.H).Scale);
        now = Sizes[to];
        var (_, sw, sh) = Window(now.W, now.H);
        host.Player.StageW = sw; host.Player.StageH = sh;
        c.Layout(sw, sh);
        for (int i = 0; i < 5; i++)
        {
            var b = Bounds(host.Get(host.Entity, "m_bgLayer"));
            Assert.That(new[] { b.X, b.X + b.W }, Is.EqualTo(new double[] { 0, sw }).Within(1.5), $"{Sizes[from]} to {now}, frame {i}");
            host.Player.Tick();
        }
    }

    /// <summary>The job page's dark backdrop covers the stage at every window shape, also on the frames after a resize.</summary>
    [Test]
    [GameData]
    public void JobPageBackdropCoversTheStage([Values(0, 1, 2, 3, 4, 5, 6)] int size)
    {
        Data();
        var c = new CharacterCreateSelectController { KeepJob = 30 };
        c.Load(packs, "en");
        var (host, p) = Open(c, 1280, 720);
        for (int k = 0; k < 2; k++)
        {
            var (_, sw, sh) = Window(Sizes[size].W, Sizes[size].H);
            p.StageW = sw; p.StageH = sh;
            c.Layout(sw, sh);
            for (int i = 0; i < 5; i++)
            {
                var b = Bounds(host.Get(host.Entity, "m_fullBg"));
                TestContext.WriteLine($"{Sizes[size]} stage {sw}x{sh} layout {k} frame {i}: {b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}");
                Assert.That(b.X <= 1.5 && b.Y <= 1.5 && b.X + b.W >= sw - 1.5 && b.Y + b.H >= sh - 1.5, Is.True, $"{Sizes[size]} stage {sw}x{sh} layout {k} frame {i}: {b}");
                p.Tick();
            }
        }
    }

    /// <summary>A talk that stays open over a resize shows the letterbox bars of a talk opened at the new size (a bar may
    /// reach further past the stage's edges).</summary>
    [Test]
    [GameData]
    public void TalkBarsFollowAResizeOfTheOpenTalk([Values(0, 3, 5)] int from, [Values(0, 1, 2, 3, 4, 5, 6)] int to)
    {
        var now = Sizes[from];
        var (f, sw, sh) = Window(now.W, now.H);
        var t = Talk(now.W, now.H, f);
        t.ClientSize = () => (now.W, now.H, Window(now.W, now.H).Scale);
        var (host, p) = Open(t, sw, sh);
        t.Layout(sw, sh);
        now = Sizes[to];
        (f, sw, sh) = Window(now.W, now.H);
        p.StageW = sw; p.StageH = sh;
        t.Layout(sw, sh);
        var t2 = Talk(now.W, now.H, f);
        var (fresh, _) = Open(t2, sw, sh);
        t2.Layout(sw, sh);
        foreach (var bar in new[] { "m_upperCut", "m_lowerCut" })
        {
            RectD a = Bounds(Bar(host, bar)), b = Bounds(Bar(fresh, bar));
            double[] On(RectD r) => new[] { Math.Max(r.X, 0), Math.Min(r.X + r.W, sw), r.Y, r.H };
            Assert.That(On(a), Is.EqualTo(On(b)).Within(1), $"{Sizes[from]} to {now} {bar}");
        }
    }

    /// <summary>The job change window gives its movie the client's size of now at each layout, not the one it was made with.</summary>
    [Test]
    [GameData]
    public void JobChangeWindowFollowsAResize([Values(1, 2, 3, 4, 5, 6)] int to)
    {
        Data();
        var now = Sizes[0];
        JobChangeDialogController Dialog() => new() { Job = 10, Table = tables.JobPreviews, ClientWidth = now.W, ClientHeight = now.H, MovieScale = Window(now.W, now.H).Scale };
        var (_, sw, sh) = Window(now.W, now.H);
        var c = Dialog();
        c.ClientSize = () => (now.W, now.H, Window(now.W, now.H).Scale);
        var (host, p) = Open(c, sw, sh);
        c.Layout(sw, sh);
        now = Sizes[to];
        (_, sw, sh) = Window(now.W, now.H);
        p.StageW = sw; p.StageH = sh;
        c.Layout(sw, sh);
        var c2 = Dialog();
        var (fresh, _) = Open(c2, sw, sh);
        c2.Layout(sw, sh);
        RectD a = Bounds(host.Entity), b = Bounds(fresh.Entity);
        Assert.That(new[] { a.X, a.Y, a.W, a.H }, Is.EqualTo(new[] { b.X, b.Y, b.W, b.H }).Within(1.5), $"to {now}");
    }

    /// <summary>The cut scene movie's 16:9 picture (scaleMode maintainAspectRatio) is the largest the stage holds at each layout.</summary>
    [Test]
    [GameData]
    public void CutsceneMoviePictureFillsTheStage([Values(1, 2, 3, 4, 5, 6)] int to)
    {
        var (_, sw, sh) = Window(Sizes[0].W, Sizes[0].H);
        var c = new CutSceneMovieController(new CutSceneMovie(_ => { }));
        var (host, p) = Open(c, sw, sh);
        (_, sw, sh) = Window(Sizes[to].W, Sizes[to].H);
        p.StageW = sw; p.StageH = sh;
        c.Layout(sw, sh);
        var player = host.Child("m_videoPlayer");
        Assert.That(new[] { Rt.ToNumber(host.Get(player, "width")), Rt.ToNumber(host.Get(player, "height")) },
            Is.EqualTo(new[] { Math.Min(sw, sh * 16 / 9.0), Math.Min(sh, sw * 9 / 16.0) }).Within(1), $"{Sizes[to]}");
    }
}
