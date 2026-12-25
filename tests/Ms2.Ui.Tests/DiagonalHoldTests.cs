using System.Numerics;
using NUnit.Framework;
using static Ms2.Ui.Tests.CubeLiftStepTests;

namespace Ms2.Ui.Tests;

/// <summary>Unk_PCMove::UpdateMoveDirection's 50 ms diagonal hold (unit_141682f80.cpp:454-492) and the construction guide's
/// own one (CGuideObject::vfunc_125, cubecraft_1.cpp:390-395).</summary>
public class DiagonalHoldTests
{
    static readonly Vector2 Diagonal = new(1, 1), Right = new(1, 0), Up = new(0, 1);
    const float Frame = 0.01f;

    /// <summary>Runs the inputs a frame apart after a held diagonal and gives the directions.</summary>
    static Vector2[] Run(bool crisp, bool lastFrame, params Vector2[] inputs)
    {
        var h = new DiagonalHold();
        var prev = Diagonal;
        var r = new Vector2[inputs.Length];
        for (int i = 0; i < inputs.Length; i++) { r[i] = h.Step(prev, inputs[i], Frame, crisp, lastFrame); prev = inputs[i]; }
        return r;
    }

    [Test]
    public void AReleasedKeyKeepsTheDiagonalFor50Ms()
    {
        var d = Run(false, true, Right, Right, Right, Right, Right, Right, Right);
        for (int i = 0; i < 5; i++) Assert.That(d[i], Is.EqualTo(Diagonal), $"{i * 10} ms");
        Assert.That(d[6], Is.EqualTo(Right));
        Assert.That(Run(true, true, Right)[0], Is.EqualTo(Right), "the crisp option");
    }

    [Test]
    public void TheSecondReleaseEndsItAfterThatFrame()
    {
        Assert.That(Run(false, true, Right, Vector2.Zero, Vector2.Zero), Is.EqualTo(new[] { Diagonal, Diagonal, Vector2.Zero }));
        Assert.That(Run(false, false, Right, Vector2.Zero), Is.EqualTo(new[] { Diagonal, Vector2.Zero }));
        Assert.That(Run(false, true, Vector2.Zero), Is.EqualTo(new[] { Vector2.Zero }), "both in one frame, no timer runs");
    }

    [Test]
    public void APressedKeyEndsItAtOnce()
    {
        // up let go, then down pressed 10 ms later: the client's timer resets on any press (:477-479)
        Assert.That(Run(false, true, Right, new Vector2(1, -1)), Is.EqualTo(new[] { Diagonal, new Vector2(1, -1) }));
        // the same key pressed again
        Assert.That(Run(false, true, Up, Diagonal), Is.EqualTo(new[] { Diagonal, Diagonal }));
    }

    [Test]
    public void AStickAcrossAnAxisNeverStartsIt()
    {
        var h = new DiagonalHold();
        Assert.That(h.Step(new(0.9f, 0.1f), new(0.9f, -0.1f), Frame, false, true), Is.EqualTo(new Vector2(0.9f, -0.1f)));
        Assert.That(h.Left, Is.LessThanOrEqualTo(0f));
    }

    [Test]
    public void TheConstructionGuideKeepsAReleasedDiagonal()
    {
        var c = BuildMode(new Owner { Point = At(11, 11, 1) }, Plot());
        Assert.That(c.GuideKeys(Diagonal, true, Frame, false), Is.EqualTo(Diagonal));
        Assert.That(c.GuideKeys(Up, true, Frame, false), Is.EqualTo(Diagonal), "right let go");
        Assert.That(c.GuideKeys(Vector2.Zero, true, Frame, false), Is.EqualTo(Diagonal), "up let go 10 ms later");
        Assert.That(c.GuideKeys(Vector2.Zero, true, Frame, false), Is.EqualTo(Vector2.Zero));
        // a shut gate gives nothing and forgets the hold
        c.GuideKeys(Diagonal, true, Frame, false);
        c.GuideKeys(Up, true, Frame, false);
        Assert.That(c.GuideKeys(Up, false, Frame, false), Is.EqualTo(Vector2.Zero));
        Assert.That(c.GuideKeys(Up, true, Frame, false), Is.EqualTo(Up));
        // a new guide has its own keys
        c.GuideKeys(Diagonal, true, Frame, false);
        c.RemoveGuide(c.Guide.Id, false, false);
        Assert.That(c.GuideKeys(Up, true, Frame, false), Is.EqualTo(Vector2.Zero), "no guide");
    }
}
