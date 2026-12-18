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
    /// <summary>The clips the Player makes of one labelled symbol (each has its own Timeline, sharing the symbol's label
    /// list) give the same FrameLabels, and a clip made again (a backward goto and forward) makes no FrameLabels of its
    /// own nor a new entry: the Player keeps one per labelled layout timeline.</summary>
    [Test]
    public void ThePlayersClipsOfOneSymbolShareItsFrameLabelsAndAReadMakesOnlyTheArray()
    {
        static JsonObject Place(string name, int depth, int first) =>
            new() { ["id"] = 2, ["depth"] = depth, ["first"] = first, ["name"] = name };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject
            {
                ["2"] = new JsonObject
                {
                    ["kind"] = "sprite",
                    ["timeline"] = new JsonObject
                    {
                        ["frames"] = 9,
                        ["labels"] = new JsonArray(new JsonObject { ["frame"] = 0, ["name"] = "idle" },
                            new JsonObject { ["frame"] = 4, ["name"] = "over" }, new JsonObject { ["frame"] = 8, ["name"] = "out" }),
                    },
                },
            },
            ["root"] = new JsonObject { ["frames"] = 2, ["children"] = new JsonArray(Place("a", 1, 0), Place("b", 2, 1)) },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        root.gotoAndStop(2);
        var a = (AsMovieClip)root.Children[0];
        var b = (AsMovieClip)root.Children[1];
        Assert.That(a.TL, Is.Not.SameAs(b.TL), "each clip has its own Timeline");
        var first = a.currentLabels;
        var lb = b.currentLabels;
        Assert.That(lb, Is.Not.SameAs(first));
        Assert.That(lb.Items.Zip(first.Items).All(q => ReferenceEquals(q.First, q.Second)) && lb.Items.Count == 3, Is.True, "the symbol's FrameLabels");
        Assert.That(lb.Items.Select(o => (((AsFrameLabel)o).name, ((AsFrameLabel)o).frame)), Is.EqualTo(new[] { ("idle", 1), ("over", 5), ("out", 9) }));
        long before = GC.GetAllocatedBytesForCurrentThread();
        _ = b.currentLabels;
        long one = GC.GetAllocatedBytesForCurrentThread() - before;
        long fresh = 0;
        for (int i = 0; i < 50; i++)
        {
            root.gotoAndStop(1);
            root.gotoAndStop(2);
            var again = (AsMovieClip)root.Children[1];
            Assert.That(again, Is.Not.SameAs(b), "the backward goto removed b; forward made it again");
            before = GC.GetAllocatedBytesForCurrentThread();
            var c = again.currentLabels;
            fresh = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(ReferenceEquals(c.Items[0], first.Items[0]), Is.True, "a clip made again: the symbol's FrameLabels");
        }
        TestContext.Out.WriteLine($"read of a clip that read before: {one} B, first read of a clip made again: {fresh} B, entries {p.FrameLabels.Count}");
        Assert.That(fresh, Is.LessThanOrEqualTo(one), "a new clip of a read symbol makes no FrameLabels of its own");
        Assert.That(p.FrameLabels.Count, Is.EqualTo(1), "one entry per labelled layout timeline, however many clips of it are made");
    }
}
