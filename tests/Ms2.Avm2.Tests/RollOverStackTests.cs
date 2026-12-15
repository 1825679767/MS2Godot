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

    /// <summary>The icon's rollOver takes the face under the mouse away and shows another (the world map's taxi icon going to
    /// its over frame). The next test of the mouse rolls out the old face only, rolls over the new one, and the icon keeps its
    /// one rollOver; leaving rolls out the new face, the icon and its parent.</summary>
    [Test]
    public void AChildSwappedUnderTheMouseByItsParentsRollOverStillLetsTheParentRollOut()
    {
        var (rt, p, o) = Movie();
        var icon = (AsContainer)o["icon"];
        var seen = Listen(rt, o, (type, name) =>
        {
            if (type != "rollOver" || name != "icon") return;
            icon.removeChild(o["faceA"]);
            o["faceB"].visible = true;
        });
        p.MouseMove(50, 50);
        Assert.That(seen, Is.EqualTo(new[] { "rollOver faceA", "rollOver icon", "rollOver outer", "mouseOver faceA" }));
        seen.Clear();
        p.MouseRetest(false);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceA", "rollOver faceB", "mouseOver faceB" }),
            "faceA left the stage: it rolls out but gets no mouseOut (the active object is dropped once unloaded)");
        seen.Clear();
        p.MouseMove(500, 500);
        Assert.That(seen, Is.EqualTo(new[] { "rollOut faceB", "rollOut icon", "rollOut outer", "mouseOut faceB" }));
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
