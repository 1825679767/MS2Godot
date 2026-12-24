using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The exp bar and the prestige bar drawn by the engine beside the movies': both get the same values and widths and show the same
/// in every frame (<see cref="NativeExpBar"/>).
/// </summary>
public partial class HudTests
{
    static UiController NewExpBar(bool prestige) => prestige ? new AdventureLevelExpBarController() : new ExpBarController();

    /// <summary>A model that has prestige levels, so both bars are there.</summary>
    static UiModel ExpModel()
    {
        var m = Model();
        m.Features.Add(AdventureLevelExpBarController.Feature);
        return m;
    }

    static (UiHost Host, NativeExpBar Bar) DrawnExpBar(bool prestige, UiModel model = null)
    {
        var c = NewExpBar(prestige);
        var h = new UiHost(NativeExpBar.NewHost(c).Player, c, model ?? ExpModel());
        h.Load();
        return (h, c is ExpBarController e ? e.Native : ((AdventureLevelExpBarController)c).Native);
    }

    /// <summary>What the movie's bar shows, in the words of <see cref="Shown(NativeExpBar)"/>.</summary>
    static string Shown(UiHost h, bool prestige)
    {
        AsDisplayObject Part(string path) => (AsDisplayObject)path.Split('/').Aggregate((object)h.Entity, h.Get);
        double Width(AsDisplayObject d) => Rt.ToNumber(h.Get(d, "width"));
        string kind = prestige ? "m_notPenalty" : "m_rest";
        AsDisplayObject rest = Part(kind + "Bar"), pin = Part(kind + "Pin"), text = Part("m_point"), split = Part("m_split"), light = Part("m_eff");
        string label = text is AsTextField t ? t.text
            : ((AsContainer)text).Children.OfType<AsTextField>().First().text;
        return Words(Width(Part("m_bar/m_mask")), split.x, light.x, Convert.ToInt32(h.Get(light, "currentFrame")) - 1,
            rest.visible, rest.x, Width(rest), pin.x, label, text.visible, text.x,
            Part(kind + "Bg").scaleX);
    }

    static string Shown(NativeExpBar b) => Words(b.Fill, b.SplitX, b.EdgeX, b.EdgeFrame, b.HasRest, b.RestX, b.RestWidth, b.PinX, b.Text,
        b.TextShown, b.TextX, b.GroundScale);

    static string Words(double fill, double split, double light, int frame, bool hasRest, double rest, double wide, double pin, string text,
        bool shown, double textX, double ground) => FormattableString.Invariant(
        $"fill {fill:0.0} line {split:0.0} light {light:0.0} frame {frame} rest {(hasRest ? $"{rest:0} wide {Math.Floor(wide)} pin {pin:0.0} ground {ground:0.00}" : "none")} '{text}' {shown} {textX:0}");

    [Test, GameData]
    public void TheDrawnExpBarsShowWhatTheMoviesShow([Values] bool prestige, [Values(1280, 1920, 3840)] int wide)
    {
        var movie = Load(NewExpBar(prestige), ExpModel());
        var (part, bar) = DrawnExpBar(prestige);
        foreach (var h in new[] { movie, part })
        {
            (h.Player.StageW, h.Player.StageH) = (wide, 1080);
            h.Controller.Layout(wide, 1080);
        }
        (double, double)[] values = prestige ? [(10, 0), (10, 40), (33.336, 40), (50, 40), (0, 100), (100, 100)]
            : [(10, 5), (20, 0), (33.336, 40), (90, 30), (0, 0), (0, 50), (100, 0)];
        Assert.Multiple(() =>
        {
            foreach (var (cur, more) in values)
            {
                if (prestige)
                {
                    movie.Invoke("setPoint", cur, more, "0", true);
                    bar.SetPoint(cur, more);
                }
                else
                {
                    string text = FormattableString.Invariant($"{cur:0.00}%");
                    movie.Invoke("setExp", cur, more, text, 3u);
                    bar.SetExp(cur, more, text);
                }
                for (int i = 1; i <= 62; i++)
                {
                    movie.Player.Tick();
                    if (i > 1) bar.Step(1000.0 / 60);
                    if (i is > 5 and < 58) continue;
                    Assert.That(Shown(bar), Is.EqualTo(Shown(movie, prestige)), $"{cur} {more} at {wide}, tick {i}");
                }
                if (prestige) Assert.That(((AsDisplayObject)movie.Get(movie.Entity, "m_tooltipPoint")).visible, Is.False, "the bubble the new bar leaves out");
            }
            AsDisplayObject a = (AsDisplayObject)movie.Entity, b = (AsDisplayObject)part.Entity;
            Assert.That((b.x, b.y), Is.EqualTo((a.x, a.y)), "the bar's place");
        });
    }

    /// <summary>The whole bar is one place for the mouse: its tooltip while the pointer is on it, and the click.</summary>
    [Test, GameData]
    public void TheDrawnExpBarsAnswerTheMouseLikeTheMovies([Values] bool prestige)
    {
        string Log(bool drawn)
        {
            var h = drawn ? DrawnExpBar(prestige).Host : Load(NewExpBar(prestige), ExpModel());
            h.SetVisible(h.Entity, true);
            h.Controller.Layout(h.Player.StageW, h.Player.StageH);
            var e = (AsDisplayObject)h.Entity;
            var said = new List<string>();
            int clicks = 0;
            if (h.Controller is ExpBarController x) x.BarClicked += () => clicks++;
            else ((AdventureLevelExpBarController)h.Controller).BarClicked += () => clicks++;
            var outer = h.Player.External;
            h.Player.External = (name, args) =>
            {
                if (name == "Tooltip") said.Add(args[0] as string == "createTooltip"
                    ? FormattableString.Invariant($"{h.Get(args[2], "text")} at {Rt.ToNumber(h.Get(args[3], "x")):0} {Rt.ToNumber(h.Get(args[3], "y")):0} {Rt.ToNumber(h.Get(args[3], "width")):0} {Rt.ToNumber(h.Get(args[3], "height")):0}")
                    : (string)args[0]);
                return outer?.Invoke(name, args);
            };
            void Go(double x, double y)
            {
                var (gx, gy) = e.LocalToGlobal(x, y);
                h.Player.MouseMove(gx, gy);
                for (int i = 0; i < 4; i++) h.Player.Tick();
                said.Add($"{x} {y}");
            }
            Go(300, -20); Go(300, 3); Go(900, 12); Go(1600, 12);
            h.Player.MouseButton(true);
            said.Add("down " + clicks);
            h.Player.MouseButton(false);
            said.Add("up " + clicks);
            Go(300, -200);
            return string.Join("\n", said);
        }
        Assert.That(Log(true), Is.EqualTo(Log(false)));
    }

    /// <summary>A bar that stands still asks for nothing, one with a part to come goes on for as long as that is shown.</summary>
    [Test, GameData]
    public void AnExpBarAtRestAsksForNothing()
    {
        var (_, bar) = DrawnExpBar(false);
        bar.SetExp(10, 0, "10.00%");
        for (int i = 0; i < 60; i++) bar.Step(1000.0 / 60);
        bar.TakeMarks();
        bar.Drawn();
        Assert.That(bar.Moving, Is.False);
        bar.Step(1000);
        Assert.That((bar.Dirty, bar.Marked), Is.EqualTo((false, NativeExpBar.Marks.None)));

        bar.SetExp(10, 5, "10.00%");
        Assert.That(bar.TakeMarks(), Is.EqualTo(NativeExpBar.Marks.Rest | NativeExpBar.Marks.Edge));
        for (int i = 0; i < 90; i++) bar.Step(1000.0 / 60);
        Assert.That((bar.Moving, bar.PulseFrame), Is.EqualTo((true, 90)));
        bar.SetExp(10, 0, "10.00%");
        bar.Step(2000);
        Assert.That((bar.Moving, bar.PulseFrame), Is.EqualTo((false, 90)), "the part to come is gone and stands where it was");
    }

    /// <summary>A character can hold far more exp than its level needs, and a level can need none.</summary>
    [Test, GameData]
    public void AnExpBarNeverGoesPastItsEnds()
    {
        var (_, bar) = DrawnExpBar(false);
        bar.SetWidth(1920);
        bar.SetExp(252508058, 3, "");
        Assert.That((bar.Fill, bar.HasRest), Is.EqualTo((1913.85, false)));
        bar.SetExp(double.NaN, double.PositiveInfinity, "");
        Assert.That((bar.Fill, bar.HasRest), Is.EqualTo((1.0, false)));
    }
}
