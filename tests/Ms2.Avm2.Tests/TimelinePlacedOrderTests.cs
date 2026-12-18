using System.Text.Json.Nodes;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A clip's placed children (by placement index): a backward goto and the loop to frame 0 remove the placements that are
/// not shown there and leave the rest in depth order, as a fresh build of that frame has them, however the clip got to
/// the frame it left. The removals go in placement order whichever way the clip got there (played frame by frame or
/// jumped). STILL-OPEN: the client unloads the marked objects in depth order (Sprite::GotoFrame @0x1425db6b0,
/// sfr_gfx_05b.cpp:1110, mDisplayList.UnloadMarkedObjects); the order of removedFromStage across siblings is not that yet.
/// </summary>
public class TimelinePlacedOrderTests
{
    // placement order a, b, c, d; depths 3, 1, 2, 4; first shown at frames 0, 2, 1, 3
    static JsonObject Place(string name, int depth, int first) =>
        new() { ["id"] = 2, ["depth"] = depth, ["first"] = first, ["name"] = name };

    static (Player P, AsMovieClip Root) Clip()
    {
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["2"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } } },
            ["root"] = new JsonObject
            {
                ["frames"] = 6,
                ["children"] = new JsonArray(Place("a", 3, 0), Place("b", 1, 2), Place("c", 2, 1), Place("d", 4, 3)),
            },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        root.stop();
        return (p, root);
    }

    static string Names(AsMovieClip mc) => string.Join(" ", mc.Children.Select(c => c.name));

    static AsPlainFunction Heard(Runtime rt, List<string> into) =>
        new(rt, new NativeMethod("heard", (_, a) => { into.Add(((AsDisplayObject)((AsEvent)a[0]).target).name); return Rt.Undef; },
                                          (_, e) => { into.Add(((AsDisplayObject)((AsEvent)e).target).name); return Rt.Undef; }));

    /// <summary>To frame 5 (by play or by jump), then back to <paramref name="back"/>: the children left, and the order of
    /// their removedFromStage.</summary>
    static (string Left, string Removed, string Again) Round(bool play, int back)
    {
        var (p, root) = Clip();
        if (play) { root.play(); for (int i = 0; i < 5; i++) p.Tick(); root.stop(); }
        else root.gotoAndStop(6);
        Assert.That((root.Frame, Names(root)), Is.EqualTo((5, "b c a d")), "every placement shown, in depth order");
        var removed = new List<string>();
        var f = Heard(root.RT, removed);
        foreach (var c in root.Children) c.addEventListener("removedFromStage", f);
        root.gotoAndStop(back + 1);
        string left = Names(root);
        root.gotoAndStop(6);
        return (left, string.Join(" ", removed), Names(root));
    }

    [Test]
    public void ABackwardGotoLeavesTheChildrenAFreshBuildOfTheFrameHas()
    {
        foreach (int back in new[] { 0, 1, 2 })
        {
            var (_, fresh) = Clip();
            fresh.gotoAndStop(back + 1);
            foreach (bool play in new[] { false, true })
            {
                var (left, _, again) = Round(play, back);
                Assert.That(left, Is.EqualTo(Names(fresh)), $"back to frame {back} ({(play ? "played" : "jumped")} there)");
                Assert.That(again, Is.EqualTo("b c a d"), "forward again: every placement, in depth order");
            }
        }
    }

    [Test]
    public void ABackwardGotoRemovesInTheSameOrderHoweverTheClipGotThere()
    {
        var jumped = Round(false, 0);
        var played = Round(true, 0);
        Assert.That(jumped.Removed, Is.EqualTo("b c d"), "placement order");
        Assert.That(played.Removed, Is.EqualTo(jumped.Removed), "played frame by frame: the same order");
    }

    [Test]
    public void TheLoopToFrameZeroLeavesTheFirstFramesChildren()
    {
        var (p, root) = Clip();
        root.play();
        for (int i = 0; i < 5; i++) p.Tick();
        var removed = new List<string>();
        var f = Heard(root.RT, removed);
        foreach (var c in root.Children) c.addEventListener("removedFromStage", f);
        p.Tick();                                   // frame 5 -> 0
        Assert.That((root.Frame, Names(root), string.Join(" ", removed)), Is.EqualTo((0, "a", "b c d")));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(Names(root), Is.EqualTo("b c a d"), "played round again: every placement, in depth order");
    }

    /// <summary>A clip given another timeline (no runtime path does; tests and hand-made clips may) forgets the placed objects
    /// of the old one: slot i of the old timeline is not placement i of the new one. Its next frame build makes the new
    /// timeline's objects, and a backward goto with no timeline left does not reach for its placements.</summary>
    [Test]
    public void AClipGivenAnotherTimelineBuildsItsOwnPlacements()
    {
        var (_, root) = Clip();
        root.gotoAndStop(6);
        var scope = root.TL.Scope;
        root.TL = Timeline.From(new JsonObject
        {
            ["frames"] = 6,
            ["children"] = new JsonArray(new JsonObject { ["id"] = 2, ["depth"] = 9, ["first"] = 0, ["name"] = "z" }),
        }, scope);
        root.gotoAndStop(1);
        root.gotoAndStop(2);
        Assert.That(root.Children.Select(c => c.name), Does.Contain("z"), "placement 0 of the new timeline is made, not taken from the old slot 0");
        root.TL = null;
        Assert.DoesNotThrow(() => root.gotoAndStop(1), "a backward goto with no timeline");
    }
}
