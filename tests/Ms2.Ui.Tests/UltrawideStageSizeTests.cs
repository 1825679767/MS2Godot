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
}
