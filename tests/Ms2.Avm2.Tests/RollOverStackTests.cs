using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The player keeps Scaleform's rollover stack (MovieRoot::GenerateMouseEvents, sfr_as3_17.cpp:7072-7109 and 7194-7251): the
/// objects that got a rollOver, outermost first. A change of the object under the mouse rolls out the stack's tail up to the
/// first entry holding the new object, then sends mouseOut, then rolls over the new object and its parents leaf first up to the
/// entry already on the stack, then sends mouseOver. Because the stack, not the old object's parents, names who gets the
/// rollOut, a child swapped out from under the mouse by its parent's rollOver (an icon's gotoAndPlay("over")) still lets
/// the parent roll out.
/// </summary>
public class RollOverStackTests
{
    // root > outer > icon > faceA (0..100), faceB (0..100, hidden), side (200..300); each leaf is a sprite holding a square
    static (Runtime rt, Player p, Dictionary<string, AsInteractiveObject> o) Movie()
    {
        static JsonObject Square() => new()
        {
            ["kind"] = "shape", ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 100, ["h"] = 100 },
            ["paths"] = new JsonArray(new JsonObject { ["pts"] = new JsonArray(0.0, 0.0, 100.0, 0.0, 100.0, 100.0, 0.0, 100.0) }),
        };
        static JsonObject Sprite(params JsonObject[] children) => new()
        {
            ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(children) },
        };
        static JsonObject Place(int id, int depth, string name, double x = 0) => new()
        {
            ["id"] = id, ["depth"] = depth, ["first"] = 0, ["name"] = name, ["matrix"] = new JsonObject { ["x"] = x, ["y"] = 0 },
        };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject
            {
                ["1"] = Square(),
                ["2"] = Sprite(new JsonObject { ["id"] = 1, ["depth"] = 1, ["first"] = 0 }),
                ["3"] = Sprite(Place(2, 1, "faceA"), Place(2, 2, "faceB"), Place(2, 3, "side", 200)),
                ["4"] = Sprite(Place(3, 1, "icon")),
            },
            ["root"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(Place(4, 1, "outer")) },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var o = new Dictionary<string, AsInteractiveObject>();
        void Walk(AsContainer c)
        {
            foreach (var ch in c.Children)
            {
                if (ch is AsInteractiveObject io && ch.InstanceName is { Length: > 0 } n) o[n] = io;
                if (ch is AsContainer cc) Walk(cc);
            }
        }
        Walk((AsContainer)p.Root);
        Assert.That(o.Keys, Is.SupersetOf(new[] { "outer", "icon", "faceA", "faceB", "side" }));
        o["faceB"].visible = false;
        return (rt, p, o);
    }

    // every mouse event an object gets as its own target (mouseOver/mouseOut bubble: the parents' copies are left out)
    static List<string> Listen(Runtime rt, Dictionary<string, AsInteractiveObject> o, Action<string, string> also = null)
    {
        var seen = new List<string>();
        foreach (var (name, obj) in o)
            foreach (var type in new[] { "rollOver", "rollOut", "mouseOver", "mouseOut" })
            {
                var self = obj;
                obj.addEventListener(type, new AsPlainFunction(rt, new NativeMethod("f", (t, a) =>
                {
                    if (a.Length > 0 && a[0] is AsEvent e && e.target == self) { seen.Add(type + " " + name); also?.Invoke(type, name); }
                    return Rt.Undef;
                })));
            }
        return seen;
    }

    [Test]
    public void NestedObjectsRollOverLeafFirstAndRollOutBeforeTheMouseOut()
    {
        var (rt, p, o) = Movie();
        var seen = Listen(rt, o);
        p.MouseMove(50, 50);
        Assert.That(seen, Is.EqualTo(new[] { "rollOver faceA", "rollOver icon", "rollOver outer", "mouseOver faceA" }));
        seen.Clear();
        // a sibling under the same parents: only the leaves change, the parents stay rolled over
        p.MouseMove(250, 50);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceA", "mouseOut faceA", "rollOver side", "mouseOver side" }));
        seen.Clear();
        p.MouseMove(500, 500);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut side", "rollOut icon", "rollOut outer", "mouseOut side" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    // root > outer > icon (2 frames: frame 0 has faceA, frame 1 has faceB), for testing timeline unload vs AS3 removeChild
    static (Runtime rt, Player p, Dictionary<string, AsInteractiveObject> o) TwoFrameMovie()
    {
        static JsonObject Square() => new()
        {
            ["kind"] = "shape", ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 100, ["h"] = 100 },
            ["paths"] = new JsonArray(new JsonObject { ["pts"] = new JsonArray(0.0, 0.0, 100.0, 0.0, 100.0, 100.0, 0.0, 100.0) }),
        };
        static JsonObject Place(int id, int depth, string name, int first = 0, int last = 0) => new()
        {
            ["id"] = id, ["depth"] = depth, ["first"] = first, ["last"] = last, ["name"] = name,
            ["matrix"] = new JsonObject { ["x"] = 0, ["y"] = 0 },
        };
        var layout = new JsonObject
        {
            ["movie"] = "t2", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject
            {
                ["1"] = Square(),
                ["2"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(new JsonObject { ["id"] = 1, ["depth"] = 1, ["first"] = 0 }) } },
                ["3"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 2, ["children"] = new JsonArray(Place(2, 1, "faceA", 0, 0), Place(2, 2, "faceB", 1, 1)) } },
                ["4"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(Place(3, 1, "icon")) } },
            },
            ["root"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(Place(4, 1, "outer")) },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var o = new Dictionary<string, AsInteractiveObject>();
        void Walk(AsContainer c)
        {
            foreach (var ch in c.Children)
            {
                if (ch is AsInteractiveObject io && ch.InstanceName is { Length: > 0 } n) o[n] = io;
                if (ch is AsContainer cc) Walk(cc);
            }
        }
        Walk((AsContainer)p.Root);
        ((AsMovieClip)o["icon"]).stop();
        Assert.That(o.Keys, Is.SupersetOf(new[] { "outer", "icon", "faceA" }));
        return (rt, p, o);
    }

    /// <summary>The icon's rollOver removes faceA via AS3 removeChild (does not set Mask_Unloaded, sfr_as3_18.cpp:3367-3399)
    /// and shows faceB. The next test rolls out faceA and still sends mouseOut to it, rolls over faceB, and the icon keeps its
    /// one rollOver; leaving rolls out faceB, icon and outer.</summary>
    [Test]
    public void AChildSwappedUnderTheMouseByItsParentsRollOverStillLetsTheParentRollOut()
    {
        var (rt, p, o) = Movie();
        var icon = (AsContainer)o["icon"];
        List<string> seen = null;
        seen = Listen(rt, o, (type, name) =>
        {
            if (type != "rollOver" || name != "icon") return;
            icon.removeChild(o["faceA"]);
            o["faceB"].visible = true;
        });
        p.MouseMove(50, 50);
        Assert.That(seen, Is.EqualTo(new[] { "rollOver faceA", "rollOver icon", "rollOver outer", "mouseOver faceA" }));
        seen.Clear();
        p.MouseRetest(false);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceA", "mouseOut faceA", "rollOver faceB", "mouseOver faceB" }),
            "AS3 removeChild does not set Mask_Unloaded: faceA rolls out and still receives mouseOut");
        seen.Clear();
        p.MouseMove(500, 500);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceB", "rollOut icon", "rollOut outer", "mouseOut faceB" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A timeline frame change (icon gotoAndStop(2)) unloads faceA (Mask_Unloaded, sfr_gfx_06.cpp:900-910) and places
    /// faceB. Unlike AS3 removeChild, the unloaded faceA gets no mouseOut on retest, while icon keeps its rollOver.</summary>
    [Test]
    public void ATimelineSwapUnloadsTheOldChildSoItGetsNoMouseOut()
    {
        var (rt, p, o) = TwoFrameMovie();
        var icon = (AsMovieClip)o["icon"];
        List<string> seen = null;
        seen = Listen(rt, o, (type, name) =>
        {
            if (type != "rollOver" || name != "icon") return;
            icon.gotoAndStop(2);
            foreach (var ch in icon.Children)
                if (ch is AsInteractiveObject io && ch.InstanceName == "faceB")
                    foreach (var ev in new[] { "rollOver", "rollOut", "mouseOver", "mouseOut" })
                        io.addEventListener(ev, new AsPlainFunction(rt, new NativeMethod("f", (t, a) =>
                        {
                            if (a.Length > 0 && a[0] is AsEvent e && e.target == io) seen.Add(ev + " faceB");
                            return Rt.Undef;
                        })));
        });
        p.MouseMove(50, 50);
        Assert.That(seen, Is.EqualTo(new[] { "rollOver faceA", "rollOver icon", "rollOver outer", "mouseOver faceA" }));
        seen.Clear();
        p.MouseRetest(false);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceA", "rollOver faceB", "mouseOver faceB" }),
            "timeline removal sets Unloaded: faceA rolls out without mouseOut");
        seen.Clear();
        p.MouseMove(500, 500);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceB", "rollOut icon", "rollOut outer", "mouseOut faceB" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Leaving directly to empty stage or a covering movie (Hover(null)) without an intervening MouseRetest after the
    /// hovered child was removed (either by timeline unload or AS3 removeChild) still rolls out every stacked ancestor and
    /// clears over, rather than silently dropping the stack.</summary>
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void LeavingToEmptyStageOrCoverAfterChildSwapWithoutRetestStillRollsOutParents(bool timelineUnload, bool covered)
    {
        var (rt, p, o) = timelineUnload ? TwoFrameMovie() : Movie();
        var icon = (AsMovieClip)o["icon"];
        List<string> seen = null;
        seen = Listen(rt, o, (type, name) =>
        {
            if (type != "rollOver" || name != "icon") return;
            if (timelineUnload) icon.gotoAndStop(2);
            else icon.removeChild(o["faceA"]);
        });
        p.MouseMove(50, 50);
        seen.Clear();
        if (covered) p.MouseMove(50, 50, covered: true);
        else p.MouseMove(500, 500);
        var expected = timelineUnload
            ? new[] { "rollOut faceA", "rollOut icon", "rollOut outer" }
            : new[] { "rollOut faceA", "rollOut icon", "rollOut outer", "mouseOut faceA" };
        Assert.That(seen, Is.EqualTo(expected));
        // a second empty-stage move sends nothing (over was cleared too)
        seen.Clear();
        p.MouseMove(500, 500);
        Assert.That(seen, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The stage is never on the stack and gets no rollOver; a still mouse over the same object sends nothing.</summary>
    [Test]
    public void TheSameObjectAgainSendsNothing()
    {
        var (rt, p, o) = Movie();
        var seen = Listen(rt, o);
        p.MouseMove(50, 50);
        seen.Clear();
        p.MouseMove(60, 60);
        p.MouseRetest(false);
        Assert.That(seen, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The stack is one reused list: once it has grown, moving across the nested objects, a sibling and off them
    /// (pushes, pops and clears) allocates nothing when no one listens.</summary>
    [Test]
    public void MovingAcrossTheStackAllocatesNothing()
    {
        var (rt, p, _) = Movie();
        void Round() { p.MouseMove(50, 50); p.MouseMove(250, 50); p.MouseMove(50, 50); p.MouseMove(500, 500); }
        for (int i = 0; i < 50; i++) Round();
        const int N = 1000;
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < N; i++) Round();
        double per = (GC.GetAllocatedBytesForCurrentThread() - b0) / (double)N;
        TestContext.WriteLine($"rollover round: {per:F1} B");
        Assert.That(per, Is.LessThan(1), "four mouse moves through push, pop and clear");
        Assert.That(rt.Errors, Is.Empty);
    }
}
