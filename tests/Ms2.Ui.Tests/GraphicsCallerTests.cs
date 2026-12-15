using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The movies' own Graphics path callers, run from the game data: the minimap storm ring (controls.Storm.drawCircle: an
/// alpha 0 fill under a 3 px ring), the cut scene letterbox bars (entity.Matinee.onAddedToStage: a black fill under a
/// hairline), the pop-up blocker (PopUpManager.showModal: an invisible fill over the stage that takes every click) and
/// the dye palette's saturation bar (GradientButton.drawLinearRGB: the only beginGradientFill in the client's movies).
/// Each draws what the client's DrawingContext records and is hit by its filled path, not by its rectangle.
/// </summary>
[DataFixture]
public class GraphicsCallerTests
{
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Init()
    {
        if (src == null) src = TestData.Movies(TestData.Packs(DataSets.Dir()));
    }

    /// <summary>A member of a movie class by its local name, in whatever namespace the class declares it.</summary>
    static Name Member(object o, string n) =>
        ((AsObject)o).Class.InstanceTraits.FindAny(n) is { } b ? new Name(n, new[] { b.Ns }) : Name.Public(n);

    static object Get(Player p, object o, string n) => p.RT.GetProperty(o, Member(o, n));

    static void Call(Runtime rt, object o, string n, params object[] args) =>
        rt.Guard("call", n, (rt, o, nm: Member(o, n), args), s => s.rt.CallProperty(s.o, s.nm, s.args));

    /// <summary>Starts the movie and makes one of its classes inside the runtime's guard (class scripts run on first use).</summary>
    static (Runtime rt, Player p, object made) Make(string movie, string cls, Action<Player> before = null)
    {
        var (rt, p) = src.Open(movie, r => r.Budget = 20_000_000);
        before?.Invoke(p);
        Assert.That(p.Start(), Is.True, movie + " starts");
        object made = null;
        rt.Guard("make", cls, (rt, cls), s => made = s.rt.Construct(s.rt.GetClass(s.cls), Array.Empty<object>()));
        Assert.That(made, Is.Not.Null, cls + ": " + string.Join("; ", rt.Errors));
        return (rt, p, made);
    }

    static void AreBounds(RectD b, double x, double y, double w, double h)
    {
        Assert.That(new[] { b.X, b.Y, b.W, b.H }, Is.EqualTo(new[] { x, y, w, h }).Within(0.06), $"bounds {b}");
    }

    [Test]
    [GameData]
    public void StormRingIsDrawnAndHitByItsCircle()
    {
        Init();
        var (rt, p, made) = Make("uiminimapdialog", "scaleform.ms2.controls.Storm");
        var storm = (AsSprite)made;
        storm.x = 300; storm.y = 300;
        p.Stage.addChild(storm);
        // m_radius starts at 100 and drawCircle returns when the radius is unchanged
        Call(rt, storm, "drawCircle", 80.0);
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        var g = storm.GraphicsOrNull;
        Assert.That(g, Is.Not.Null, "the ring is recorded");
        AreBounds(g.Bounds, -81.5, -81.5, 163, 163);
        Assert.That(p.HitTestShapes(300, 300), Is.True, "the alpha 0 fill inside the ring is hit");
        Assert.That(p.HitTestShapes(365, 365), Is.False, "inside the ring's rectangle, outside the circle");
    }

    [Test]
    [GameData]
    public void MatineeBarsAreDrawnWithTheirHairline()
    {
        Init();
        var (rt, p, made) = Make("uimatinee", "scaleform.ms2.entity.Matinee", p => { p.StageW = 1280; p.StageH = 720; });
        var m = (AsSprite)made;
        // onAddedToStage draws the bars
        rt.Guard("add", null, (p, m), s => s.p.Stage.addChild(s.m));
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        double w = p.Stage.stageWidth + 10, h = p.Stage.stageHeight * 0.1;
        foreach (var n in new[] { "m_top", "m_bottom" })
        {
            var bar = (AsSprite)Get(p, m, n);
            Assert.That(bar.GraphicsOrNull, Is.Not.Null, n);
            AreBounds(bar.graphics.Bounds, -0.5, -0.5, w + 1, h + 1);
            var (gx, gy) = bar.LocalToGlobal(w / 2, h / 2);
            Assert.That(p.HitTestShapes(gx, gy), Is.True, $"{n} is hit at its middle");
        }
    }

    [Test]
    [GameData]
    public void PopUpBlockerTakesClicksOverTheStage()
    {
        Init();
        var (rt, p, dialog) = Make("background", "flash.display.Sprite");
        object pm = null;
        rt.Guard("class", null, rt, r => pm = r.GetClass("scaleform.clik.managers.PopUpManager"));
        p.Call(pm, "init", p.Stage);
        p.Call(pm, "showModal", dialog);
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        Assert.That(p.HitTestShapes(p.Stage.stageWidth / 2, p.Stage.stageHeight / 2), Is.True);
        Assert.That(p.HitTestShapes(5, 5), Is.True);
        // the click itself (the mouse walk, Sprite::PointTestLocal with the shape flag) goes to the blocker, which draws
        // nothing visible: no stroke (lineStyle alpha 0) and an alpha 0 fill
        foreach (var (x, y) in new[] { (5.0, 5.0), (p.Stage.stageWidth / 2.0, p.Stage.stageHeight / 2.0), (p.Stage.stageWidth - 5.0, p.Stage.stageHeight - 5.0) })
        {
            var hit = p.MouseTarget(x, y);
            Assert.That(hit, Is.InstanceOf<AsSprite>().And.Not.SameAs(dialog), $"the click at {x},{y}");
            var g = ((AsSprite)hit).GraphicsOrNull;
            Assert.That(g, Is.Not.Null, "the blocker's drawing");
            Assert.That(g.Drawing.Mesh().Parts, Has.All.Matches<Ms2.Avm2.Flash.DrawingMesh.Part>(q => (q.Argb >> 24) == 0), "nothing visible drawn");
        }
    }
    [Test]
    [GameData]
    public void SaturationBarRunsTheColourToBlackDownTheBar()
    {
        Init();
        // export_custom_palette sets the bar's inspector values (20 x 114, white / red / black at 0 / 0x80 / 0xff, as
        // strings); setRGB puts the picked colour first and black second, so the bar runs colour to black over its first
        // half box: the gradient box is twice the bar's height, turned 90 degrees (createGradientBox @0x142488ef0)
        var (rt, p, palette) = Make("component_v1", "export_custom_palette");
        var bar = Get(p, palette, "m_saturation");
        Call(rt, bar, "setRGB", 0xCC3366);
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        var border = (AsSprite)Get(p, bar, "m_border");
        var text = border.graphics.Drawing.Describe();
        var fill = System.Text.RegularExpressions.Regex.Match(text, @"\[Linear 0:ffcc3366 128:ff000000 255:ff000000 m ([^\]]*)\]");
        Assert.That(fill.Success, Is.True, text);
        // the image matrix takes twips to the ramp: u = sx x + shx y + tx
        var m = fill.Groups[1].Value.Split(' ').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        double U(double x, double y) => m[0] * x * 20 + m[1] * y * 20 + m[2];
        Assert.That(new[] { U(0, 0), U(10, 57), U(20, 114) }, Is.EqualTo(new[] { 0, 0.25, 0.5 }).Within(1e-4), "the ramp runs down the bar");
        Assert.That(U(20, 57), Is.EqualTo(U(0, 57)).Within(1e-4), "and not across it");
    }
}
