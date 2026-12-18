using System.Reflection;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The display object state few objects use (clip depth, script mask, filters, scroll rect, 3D, topmost, tab and
/// accessibility members) reads its Flash default until set, keeps what is set, and is not made for an object that only
/// ever has the defaults written: a timeline shape, clip or text field stays at its small size.
/// </summary>
public class DisplayRareStateTests
{
    static Runtime Started()
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        return rt;
    }

    static readonly FieldInfo RareField = typeof(AsDisplayObject).GetField("rare", BindingFlags.Instance | BindingFlags.NonPublic);
    static bool HasRare(AsDisplayObject o) => RareField.GetValue(o) != null;

    [Test]
    public void DefaultsReadAndDefaultWritesMakeNothing()
    {
        var rt = Started();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        Assert.That((s.ClipDepth, s.MaskObject, s.MaskOwner, s.ScrollRect, s.Filters, s.PlaceFilters, s.TopmostLevel), Is.EqualTo(((int?)null, (AsDisplayObject)null, (AsDisplayObject)null, (RectD?)null, (object)null, (JsonArray)null, 0)));
        Assert.That((s.z, s.scaleZ, s.rotationX, s.rotationY, s.rotationZ), Is.EqualTo((0.0, 1.0, 0.0, 0.0, 0.0)));
        Assert.That((s.tabIndex, s.TabEnabledSet, s.needsSoftKeyboard, s.focusRect, s.contextMenu), Is.EqualTo((-1, (bool?)null, false, (object)null, (AsObject)null)));
        Assert.That(s.scale9Grid, Is.Null);
        Assert.That(s.scrollRect, Is.Null);
        s.ClipDepth = null; s.MaskObject = null; s.MaskOwner = null; s.ScrollRect = null; s.Filters = null; s.PlaceFilters = null;
        s.TopmostLevel = 0; s.Held3x3 = null; s.Is3D = false; s.rotationZ = 0; s.opaqueBackground = null; s.accessibilityProperties = null;
        s.tabIndex = -1; s.TabEnabledSet = null; s.needsSoftKeyboard = false; s.focusRect = null; s.contextMenu = null;
        s.scaleX = 2; s.rotation = 30; s.mask = null; s.scrollRect = null;
        Assert.That(HasRare(s), Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void SetValuesAreKept()
    {
        var rt = Started();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var m = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        s.mask = m;
        Assert.That((s.MaskObject, m.MaskOwner, s.mask), Is.EqualTo((m, (AsDisplayObject)s, m)));
        s.ClipDepth = 4; s.TopmostLevel = 1; s.tabIndex = 3; s.TabEnabledSet = true;
        s.ScrollRect = new RectD(1, 2, 3, 4);
        s.scaleZ = 2; s.rotationX = 10;
        Assert.That((s.ClipDepth, s.TopmostLevel, s.tabIndex, s.tabEnabled, s.ScrollRect), Is.EqualTo(((int?)4, 1, 3, true, (RectD?)new RectD(1, 2, 3, 4))));
        Assert.That((s.scaleZ, s.rotationX, s.z, s.Is3D), Is.EqualTo((2.0, 10.0, 0.0, true)));
        s.mask = null;
        Assert.That((s.MaskObject, m.MaskOwner), Is.EqualTo(((AsDisplayObject)null, (AsDisplayObject)null)));
        var other = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        Assert.That((other.ClipDepth, other.tabIndex, other.scaleZ, other.Is3D), Is.EqualTo(((int?)null, -1, 1.0, false)), "each object has its own");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void TimelineFiltersStayOffTheSideObject()
    {
        var rt = Started();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var fl = new JsonArray();
        s.PlaceFilters = fl;
        Assert.That((s.PlaceFilters, HasRare(s)), Is.EqualTo((fl, false)));
    }

    [Test]
    public void CurrentLabelsIsANewArrayPerReadInTimelineOrder()
    {
        var rt = Started();
        var mc = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct();
        Assert.That(mc.currentLabels.Items, Is.Empty);
        mc.TL = new Timeline { Frames = 9, Labels = { (0, "idle"), (4, "over"), (8, "out") } };
        var a = mc.currentLabels;
        Assert.That(a.Items.Select(o => (((AsFrameLabel)o).name, ((AsFrameLabel)o).frame)), Is.EqualTo(new[] { ("idle", 1), ("over", 5), ("out", 9) }));
        a.Items.Clear();
        Assert.That(mc.currentLabels.Items, Has.Count.EqualTo(3));
    }
    [Test]
    public void CurrentLabelsGivesTheSameReadOnlyLabelsUntilTheTimelineChanges()
    {
        var rt = Started();
        var mc = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct();
        mc.TL = new Timeline { Frames = 9, Labels = { (0, "idle"), (4, "over") } };
        var a = mc.currentLabels;
        var b = mc.currentLabels;
        Assert.That(b, Is.Not.SameAs(a));
        Assert.That(b.Items.Zip(a.Items).All(p => ReferenceEquals(p.First, p.Second)) && b.Items.Count == 2, Is.True, "the same FrameLabel objects");
        mc.TL = new Timeline { Frames = 9, Labels = { (2, "down") } };
        var c = mc.currentLabels;
        Assert.That(c.Items.Select(o => (((AsFrameLabel)o).name, ((AsFrameLabel)o).frame)), Is.EqualTo(new[] { ("down", 3) }));
        Assert.That(((AsFrameLabel)a.Items[0]).name, Is.EqualTo("idle"), "a label read before keeps its values");
        Assert.That(typeof(AsFrameLabel).GetProperty("name")!.CanWrite || typeof(AsFrameLabel).GetProperty("frame")!.CanWrite, Is.False);
    }
    [Test]
    public void ClipsOfOneTimelineShareItsFrameLabelsAndAReadMakesOnlyTheArray()
    {
        var rt = Started();
        var tl = new Timeline { Frames = 9, Labels = { (0, "idle"), (4, "over"), (8, "out") } };
        AsMovieClip Clip() { var mc = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct(); mc.TL = tl; return mc; }
        var first = Clip().currentLabels;
        var second = Clip();
        _ = second.currentLabels;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var b = second.currentLabels;
        long one = GC.GetAllocatedBytesForCurrentThread() - before;
        var third = Clip();
        before = GC.GetAllocatedBytesForCurrentThread();
        var c = third.currentLabels;
        long fresh = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Out.WriteLine($"read of a clip that read before: {one} B, first read of another clip of the timeline: {fresh} B");
        Assert.That(c, Is.Not.SameAs(b));
        Assert.That(c.Items.Zip(first.Items).All(p => ReferenceEquals(p.First, p.Second)) && c.Items.Count == 3, Is.True, "the timeline's FrameLabels");
        Assert.That(c.Items.Select(o => (((AsFrameLabel)o).name, ((AsFrameLabel)o).frame)), Is.EqualTo(new[] { ("idle", 1), ("over", 5), ("out", 9) }));
        Assert.That(fresh, Is.LessThanOrEqualTo(one), "a new clip of a read timeline makes no FrameLabels of its own");
    }
}
