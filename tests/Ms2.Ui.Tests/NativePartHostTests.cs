using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What stands behind a part of the main display that has no movie: the controller's load, layout and visibility reach its
/// clip, the mouse reaches the part alone, and the host that took another's place stays.</summary>
public class NativePartHostTests
{
    /// <summary>A part of the display that stands at the top in the middle, as the target bar does.</summary>
    sealed class PartController : UiController
    {
        public override string Movie => "apart";
        protected override string EntityMethod => "none";
        protected override bool IsDialog => false;
        public override bool VisibleOnLoad => false;
        public override void Layout(double stageW, double stageH) => AlignTo(1, 0, 8);
    }

    sealed class Part : NativeHudPart
    {
        public readonly List<object> Pressed = new();
        public RectD Place = new(20, 10, 60, 30);

        public Part(UiHost host, object clip) : base(host, clip) => HitsChanged();
        protected override int TooltipId => -9;
        public override void MarkAll() => Mark();
        protected override void AddHits(AsGraphics g) => g.drawRect(Place.X, Place.Y, Place.W, Place.H);
        public override object At(double x, double y) => Place.Contains(x, y) ? "part" : null;
        public override AsTooltip TooltipOf(object hit) => null;
        public override RectD PlaceOf(object hit) => Place;
        public override void Press(object hit) => Pressed.Add(hit);
    }

    static UiHost Load(PartController c, out NativePartHost part, double w = 1000, double h = 600)
    {
        part = new NativePartHost(c, w, h);
        part.SetArea(new RectD(0, 0, 400, 100));
        var host = new UiHost(part.Player, c, new UiModel(null));
        Assert.That(host.Load(), Is.True);
        return host;
    }

    [Test]
    public void TheControllersLayoutGoesByTheRoomOfThePart()
    {
        var host = Load(new PartController(), out var part);
        Assert.That(host.Entity, Is.SameAs(part.Entity));
        Assert.That(part.Entity.visible, Is.False, "the controller loads hidden");
        Assert.That((part.Entity.x, part.Entity.y), Is.EqualTo((300.0, 8.0)));
        part.SetArea(new RectD(0, 0, 600, 50));
        host.Controller.LayoutAndClear(1000, 600);
        Assert.That((part.Entity.x, part.Entity.width, part.Entity.height), Is.EqualTo((200.0, 600.0, 50.0)));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    [Test]
    public void AFingerFindsThePartAlone()
    {
        var host = Load(new PartController(), out var part);
        part.Entity.visible = true;
        _ = new Part(host, part.Entity);
        Assert.That(part.Look(330, 30).Hit, Is.EqualTo(FingerHit.Target));
        foreach (var (x, y) in new[] { (310.0, 30.0), (330.0, 12.0), (690.0, 100.0), (100.0, 300.0) })
            Assert.That(part.Look(x, y), Is.EqualTo(default(WindowLook)), $"{x},{y}: beside the part");
        part.Entity.visible = false;
        Assert.That(part.Look(330, 30), Is.EqualTo(default(WindowLook)), "hidden");
    }

    [Test]
    public void OnlyThePartTakesTheMouse()
    {
        var host = Load(new PartController(), out var part);
        part.Entity.visible = true;
        var p = new Part(host, part.Entity);
        // the part's rectangle starts at 300 + 20, 8 + 10 of the stage
        Assert.That(part.Player.HitTestShapes(330, 30), Is.True);
        part.Player.Click(330, 30);
        Assert.That(p.Pressed, Has.Count.EqualTo(1));
        foreach (var (x, y) in new[] { (310.0, 30.0), (330.0, 12.0), (500.0, 60.0), (690.0, 100.0), (100.0, 300.0) })
        {
            Assert.That(part.Player.HitTestShapes(x, y), Is.False, $"{x},{y}: beside the part");
            part.Player.Click(x, y);
        }
        Assert.That(p.Pressed, Has.Count.EqualTo(1));
        part.Entity.visible = false;
        Assert.That(part.Player.HitTestShapes(330, 30), Is.False, "hidden");
    }

    [Test]
    public void AHostThatIsFreedLateLeavesTheOneThatTookItsPlace()
    {
        var c = new PartController();
        Load(c, out var first);
        var host = Load(c, out var second);
        first.Release();
        Assert.That(c.PartHost, Is.SameAs(second));
        Assert.That(c.FindEntity(), Is.SameAs(host.Entity));
        second.Release();
        Assert.That(c.PartHost, Is.Null);
    }
}
