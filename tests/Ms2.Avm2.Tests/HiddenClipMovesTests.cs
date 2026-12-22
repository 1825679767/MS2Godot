using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// A clip that plays where nothing draws it, and whose frames only move and colour the same children, counts its frames on
/// without applying the moves (AsMovieClip.MovesHeld): no matrix is set and nothing is marked while it stays hidden. Every
/// way to read, change or show it gives what the frames would have left, compared here with the same clip played in the open.
/// </summary>
public class HiddenClipMovesTests
{
    const int Frames = 12;

    static JsonObject Mx(double x, double y) => new() { ["x"] = x, ["y"] = y };
    static JsonObject Col(double a) => new() { ["mul"] = new JsonArray(1, 1, 1, a), ["add"] = new JsonArray(0, 0, 0, 0) };
    static JsonObject Move(int f, JsonObject m, JsonObject c) => new() { ["frame"] = f, ["matrix"] = m, ["color"] = c, ["hasMatrix"] = m != null };
    static JsonObject Square() => new()
    {
        ["kind"] = "shape", ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10 },
        ["paths"] = new JsonArray(new JsonObject { ["pts"] = new JsonArray(0.0, 0.0, 10.0, 0.0, 10.0, 10.0, 0.0, 10.0) }),
    };

    static JsonObject Place(int id, int depth, string name, JsonObject matrix, params JsonObject[] moves) => new()
    {
        ["id"] = id, ["depth"] = depth, ["name"] = name, ["first"] = 0, ["last"] = Frames - 1,
        ["matrix"] = matrix, ["hasMatrix"] = matrix != null, ["moves"] = new JsonArray(moves),
    };

    // slide moves on every frame, fade only changes its colour, late has no matrix of its own and first moves on frame 4 (so
    // after the first round it keeps the last frame's matrix until then), inner is a clip with a moving child of its own
    static JsonObject Looping() => new()
    {
        ["kind"] = "sprite",
        ["timeline"] = new JsonObject
        {
            ["frames"] = Frames,
            ["children"] = new JsonArray(
                Place(1, 1, "slide", Mx(5, 5), Enumerable.Range(1, Frames - 1).Select(f => Move(f, Mx(5 + f * 3, 5 - f), Col(1 - f / 20.0))).ToArray()),
                Place(1, 2, "fade", Mx(50, 50), Move(3, null, Col(0.5)), Move(8, null, Col(0.25))),
                Place(1, 3, "late", null, Move(4, Mx(70, 7), null), Move(9, Mx(90, 9), null)),
                Place(3, 4, "inner", Mx(100, 0), Move(6, Mx(120, 0), null))),
        },
    };
    static JsonObject Inner() => new()
    {
        ["kind"] = "sprite",
        ["timeline"] = new JsonObject
        {
            ["frames"] = 5,
            ["children"] = new JsonArray(new JsonObject
            {
                ["id"] = 1, ["depth"] = 1, ["name"] = "dot", ["first"] = 0, ["last"] = 4, ["matrix"] = Mx(1, 1), ["hasMatrix"] = true,
                ["moves"] = new JsonArray(Move(1, Mx(2, 0), null), Move(3, Mx(4, 9), null)),
            }),
        },
    };

    sealed class Scene
    {
        public Runtime Rt; public Player P; public AsMovieClip Hidden, Open;
        public void Tick(int n = 1) { for (int i = 0; i < n; i++) P.Tick(); }
        public void Both(Action<AsMovieClip> a) { a(Hidden); a(Open); }
        public void Same(string at) => Assert.That(State(Hidden), Is.EqualTo(State(Open)), at);
        public void Same(Func<AsMovieClip, object> read, string at) => Assert.That(read(Hidden), Is.EqualTo(read(Open)), at);
    }

    static AsDisplayObject Child(AsMovieClip mc, string name) => mc.Children.Single(c => c.InstanceName == name);

    static string State(AsMovieClip mc) => $"{mc.Frame}: " + string.Join(" | ", mc.Children.Select(c =>
        $"{c.InstanceName} {c.Matrix.A},{c.Matrix.Tx},{c.Matrix.Ty} {c.Color.Am:0.####}" + (c is AsMovieClip i ? $" [{State(i)}]" : "")));

    /// <summary>The clip twice on the stage: one under a hidden parent, one in the open. Both have played <paramref name="ticks"/> frames.</summary>
    static Scene Make(int ticks = 0)
    {
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["1"] = Square(), ["2"] = Looping(), ["3"] = Inner(), ["4"] = Holder(), },
            ["root"] = new JsonObject
            {
                ["frames"] = 1,
                ["children"] = new JsonArray(
                    new JsonObject { ["id"] = 4, ["depth"] = 1, ["name"] = "closed", ["first"] = 0 },
                    new JsonObject { ["id"] = 4, ["depth"] = 2, ["name"] = "open", ["first"] = 0 }),
            },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        var closed = (AsMovieClip)Child(root, "closed");
        // in game a clip hidden while it plays stops; one added under a hidden parent later plays on, which is the case here
        p.NoInvisibleAdvance = false;
        closed.visible = false;
        var s = new Scene { Rt = rt, P = p, Hidden = (AsMovieClip)Child(closed, "clip"), Open = (AsMovieClip)Child((AsMovieClip)Child(root, "open"), "clip") };
        Assert.That((s.Hidden.Children.Count, s.Hidden.totalFrames), Is.EqualTo((4, Frames)));
        s.Tick(ticks);
        return s;
    }
    static JsonObject Holder() => new()
    {
        ["kind"] = "sprite",
        ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(new JsonObject { ["id"] = 2, ["depth"] = 1, ["name"] = "clip", ["first"] = 0 }) },
    };

    static void NoErrors(Scene s) => Assert.That(s.Rt.Errors, Is.Empty);

    [Test]
    public void AHiddenLoopMarksNothingAndMakesNothing()
    {
        var s = Make();
        // only the hidden one plays
        s.Open.stop(); ((AsMovieClip)Child(s.Open, "inner")).stop();
        s.Tick(2 * Frames);
        long marks = s.Rt.DisplayMarks, bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10 * Frames; i++) s.P.Tick();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.That(s.Rt.DisplayMarks - marks, Is.Zero, "marks of 120 frames nothing shows");
        Assert.That(bytes, Is.Zero, "bytes of 120 frames nothing shows");
        Assert.That(s.Hidden.currentFrame, Is.EqualTo(1), "it still counts its frames: 12 rounds");
        s.Tick(5);
        Assert.That(s.Hidden.currentFrame, Is.EqualTo(6));
        NoErrors(s);
    }

    [Test]
    public void AClipInTheOpenStillMarksEveryFrameThatMoves()
    {
        var s = Make(3);
        for (int i = 0; i < 6; i++)
        {
            long marks = s.Rt.DisplayMarks;
            s.Tick();
            Assert.That(s.Rt.DisplayMarks, Is.GreaterThan(marks));
        }
    }

    [Test]
    public void EveryReaderFindsWhatTheFramesLeft([Range(1, 2 * Frames + 5)] int ticks)
    {
        // each read alone on a fresh pair: the read itself must bring the clip up to date
        void Read(string what, Func<AsMovieClip, object> read)
        {
            var s = Make(ticks);
            s.Same(read, $"{what} after {ticks}");
            s.Same(what);
            s.Tick();
            s.Same($"{what}, one frame on");
            NoErrors(s);
        }
        Read("currentFrame", mc => (mc.currentFrame, ((AsMovieClip)Child(mc, "inner")).currentFrame));
        Read("matrix", mc => Child(mc, "slide").Matrix.Tx);
        Read("x of late", mc => Child(mc, "late").x);
        Read("alpha", mc => Child(mc, "fade").alpha);
        Read("inner's child", mc => Child((AsMovieClip)Child(mc, "inner"), "dot").y);
        Read("width", mc => (mc.width, mc.height));
        Read("getBounds", mc => { var r = mc.getBounds(mc.Parent); return (r.x, r.y, r.width, r.height); });
        Read("parent's bounds", mc => { var r = mc.Parent.getBounds(mc.Parent); return (r.x, r.y, r.width, r.height); });
        Read("localToGlobal", mc => { var g = Child((AsMovieClip)Child(mc, "inner"), "dot").localToGlobal(AsPoint.New(mc.RT, 0, 0)); return (g.x, g.y); });
        Read("transform", mc => { var t = Child(mc, "slide").transform; return (t.matrix.tx, t.matrix.ty, t.colorTransform.alphaMultiplier); });
    }

    [Test]
    public void BoundsReadEveryFrameFollowTheMoves()
    {
        var s = Make();
        for (int i = 0; i < 3 * Frames; i++)
        {
            s.Tick();
            s.Same(mc => { var r = mc.Parent.getBounds(mc.Parent); return (r.x, r.y, r.width, r.height); }, $"tick {i + 1}");
        }
    }

    /// <summary>A mouse test reads the bounds of the clip's parents. It must not count as a change: the view tests the mouse
    /// again after every change, so one read would go on for as long as the clip plays unseen.</summary>
    [Test]
    public void ReadingTheBoundsOfAHiddenLoopIsNoChange()
    {
        var s = Make();
        s.Open.stop(); ((AsMovieClip)Child(s.Open, "inner")).stop();
        s.Tick(Frames);
        long marks = s.Rt.DisplayMarks;
        for (int i = 0; i < 2 * Frames + 5; i++)
        {
            s.P.Tick();
            s.P.TopMost(400, 300, true); s.P.MouseTarget(400, 300);
            Assert.That(s.Hidden.MemoBounds(), Is.EqualTo(s.Hidden.LocalBounds()), "the bounds are the frame's");
        }
        Assert.That(s.Rt.DisplayMarks, Is.EqualTo(marks));
        s.Hidden.parent.visible = true;
        Assert.That(s.Rt.DisplayMarks, Is.GreaterThan(marks), "shown is a change");
        NoErrors(s);
    }

    [Test]
    public void ShownAgainItGoesOnWhereItWouldBe([Range(1, 2 * Frames + 2)] int ticks)
    {
        var s = Make(ticks);
        long marks = s.Rt.DisplayMarks;
        s.Hidden.Parent.visible = true;
        Assert.That(s.Rt.DisplayMarks, Is.GreaterThan(marks), "the view is told");
        s.Same("in the frame it is shown");
        s.Hidden.Parent.visible = false; s.Tick(3); s.Hidden.Parent.visible = true;
        s.Tick();                               // the tick comes before anything reads it
        s.Same("a tick after it is shown");
        s.Tick(Frames);
        s.Same("a round later");
        NoErrors(s);
    }

    [Test]
    public void AMovedChildIsMarkedForTheViewWhenTheMovesAreFirstHeld()
    {
        // a view that walks marks only must find the children changed after the clip is shown, without any read in between
        var s = Make(1);
        s.Hidden.Parent.visible = true; s.Tick();
        ClearAll(s.P.Stage);
        s.Hidden.Parent.visible = false; s.Tick(4); s.Hidden.Parent.visible = true;
        foreach (var n in new[] { "slide", "fade", "late", "inner" }) Assert.That(Child(s.Hidden, n).ChangedDeep, Is.True, n);
        Assert.That(s.Hidden.ChangedBelow, Is.True);
        static void ClearAll(AsDisplayObject o) { o.ClearMarks(); if (o is AsContainer c) foreach (var k in c.Children) ClearAll(k); }
    }

    [Test]
    public void ScriptChangesLandOnTheFrameTheClipIsAt([Range(1, Frames + 5)] int ticks)
    {
        void Do(string what, Action<AsMovieClip> change)
        {
            var s = Make(ticks);
            s.Both(change);
            s.Same(what);
            s.Tick(2); s.Same(what + ", two frames on");
            s.Tick(Frames); s.Same(what + ", a round on");
            s.Hidden.Parent.visible = true; s.Tick(3); s.Same(what + ", shown");
            NoErrors(s);
        }
        Do("x keeps the frame's y", mc => Child(mc, "slide").x = 333);
        Do("alpha", mc => Child(mc, "slide").alpha = 0.125);
        Do("transform.matrix", mc => Child(mc, "late").transform.matrix = AsMatrix.New(mc.RT, new Mat(2, 0, 0, 2, 8, 9)));
        Do("goto forward", mc => mc.gotoAndPlay(11));
        Do("goto back", mc => mc.gotoAndPlay(2));
        Do("goto the frame it is at", mc => mc.gotoAndPlay(mc.currentFrame));
        Do("stop", mc => mc.stop());
        Do("nextFrame", mc => mc.nextFrame());
        Do("remove a child", mc => mc.removeChild(Child(mc, "late")));
        Do("take a child elsewhere and back", mc => { var c = Child(mc, "slide"); mc.Parent.addChild(c); mc.addChild(c); });
        Do("a script child", mc => mc.addChild((AsDisplayObject)mc.RT.GetClass("flash.display.Sprite").Construct()));
        Do("the clip off the stage and on", mc => { var at = mc.Parent; at.removeChild(mc); at.addChild(mc); });
    }

    [Test]
    public void AStoppedHiddenClipShownLaterHasItsFrame()
    {
        var s = Make(7);
        s.Both(mc => mc.stop());
        s.Tick(3);
        s.Hidden.Parent.visible = true;         // no tick builds a frame of a stopped clip: the read alone must do it
        s.Same("stopped at frame 8");
        Assert.That(s.Hidden.Frame, Is.EqualTo(7));
    }

    [Test]
    public void ATakenChildLeavesWithTheFramesPlace()
    {
        var s = Make(6);
        var h = Child(s.Hidden, "slide"); var o = Child(s.Open, "slide");
        s.Hidden.removeChild(h); s.Open.removeChild(o);
        Assert.That((h.Matrix.Tx, h.Matrix.Ty, h.Color.Am), Is.EqualTo((o.Matrix.Tx, o.Matrix.Ty, o.Color.Am)));
        s.Tick(3);
        Assert.That((h.Matrix.Tx, h.Matrix.Ty), Is.EqualTo((o.Matrix.Tx, o.Matrix.Ty)), "and goes on as in the open");
    }

    [Test]
    public void AMaskOrHitAreaInAHiddenClipStillMoves([Values] bool mask, [Values] bool nested)
    {
        var s = Make(2);
        var user = (AsSprite)s.Rt.GetClass("flash.display.Sprite").Construct();
        s.P.Stage.addChild(user);
        AsDisplayObject lent = nested ? Child((AsMovieClip)Child(s.Hidden, "inner"), "dot") : Child(s.Hidden, "slide");
        if (mask) user.mask = lent; else user.hitArea = (AsSprite)Child(s.Hidden, "inner");
        s.Open.stop(); ((AsMovieClip)Child(s.Open, "inner")).stop();
        int marked = 0;
        for (int i = 0; i < Frames; i++)
        {
            long marks = s.Rt.DisplayMarks;
            s.Tick();
            if (s.Rt.DisplayMarks != marks) marked++;
        }
        Assert.That(marked, Is.GreaterThanOrEqualTo(4), "what another object shows through keeps telling the view");
    }

    [Test]
    public void AClipThatSwapsItsChildrenIsBuiltEveryFrame()
    {
        // a frame that places or removes an object is never held: the child list is what a script or a later frame sees
        var two = new JsonObject
        {
            ["frames"] = 2,
            ["children"] = new JsonArray(
                new JsonObject { ["id"] = 1, ["depth"] = 1, ["name"] = "a", ["first"] = 0, ["last"] = 0 },
                new JsonObject { ["id"] = 1, ["depth"] = 1, ["name"] = "b", ["first"] = 1, ["last"] = 1 }),
        };
        Assert.That(Timeline.From(two, null).MovesOnly, Is.False);
        Assert.That(Timeline.From((JsonObject)Looping()["timeline"], null).MovesOnly, Is.True);
        Assert.That(new Timeline().MovesOnly, Is.False);
    }
}
