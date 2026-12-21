using System;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The scaleX / scaleY setters keep the column's direction without trigonometric noise: DisplayObjectBase::SetXScale
/// (@0x1425f6760, sfr_gfx_06.cpp:1238) scales the stored matrix by the rotation's delta (ASCharacter_MatrixScaleAndRotate2x2,
/// :144), 0 for a scale set, so a mirrored object's off-diagonal stays exactly 0. cos/sin of atan2(0, -1) left
/// scale x sin(pi) there: the exp bar's mask, mirrored and set billions of pixels wide, was no longer axis-aligned.
/// </summary>
public class ScaleSetterTests
{
    static AsSprite Sprite()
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
        return (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
    }

    [Test]
    public void MirroredObjectGetsNoSkew()
    {
        var s = Sprite();
        s.Matrix = new Mat(-1, 0, 0, -1, 5, 7);
        s.scaleX = 4_623_043_789;
        s.scaleY = 3;
        var m = s.Matrix;
        Assert.That((m.A, m.B, m.C, m.D, m.Tx, m.Ty), Is.EqualTo((-4_623_043_789.0, 0.0, 0.0, -3.0, 5.0, 7.0)));
    }

    [Test]
    public void AxisAlignedValuesAreExact()
    {
        var s = Sprite();
        s.Matrix = new Mat(0.3, 0, 0, 0.9, 0, 0);
        s.scaleX = 0.7;
        s.scaleY = 0.1;
        Assert.That((s.Matrix.A, s.Matrix.B, s.Matrix.C, s.Matrix.D), Is.EqualTo((0.7, 0.0, 0.0, 0.1)));
        Assert.That((s.scaleX, s.scaleY), Is.EqualTo((0.7, 0.1)));
        s.scaleX = -2;
        Assert.That((s.Matrix.A, s.Matrix.B, s.scaleX), Is.EqualTo((-2.0, 0.0, -2.0)));
    }

    [Test]
    public void RotatedObjectKeepsItsRotation()
    {
        var s = Sprite();
        s.scaleX = 2; s.scaleY = 3;
        s.rotation = 30;
        s.scaleX = 5;
        s.scaleY = 0.5;
        Assert.That(s.rotation, Is.EqualTo(30).Within(1e-9));
        Assert.That(s.scaleX, Is.EqualTo(5).Within(1e-12));
        Assert.That(s.scaleY, Is.EqualTo(0.5).Within(1e-12));
        double r = 30 * Math.PI / 180;
        Assert.That((s.Matrix.A, s.Matrix.B, s.Matrix.C, s.Matrix.D),
            Is.EqualTo((5 * Math.Cos(r), 5 * Math.Sin(r), -0.5 * Math.Sin(r), 0.5 * Math.Cos(r))).Using<(double, double, double, double)>(
                (x, y) => Math.Abs(x.Item1 - y.Item1) < 1e-12 && Math.Abs(x.Item2 - y.Item2) < 1e-12
                    && Math.Abs(x.Item3 - y.Item3) < 1e-12 && Math.Abs(x.Item4 - y.Item4) < 1e-12));
    }

    [Test]
    public void ZeroColumnTakesRotationZero()
    {
        var s = Sprite();
        s.Matrix = new Mat(0, 0, 0, 0, 0, 0);
        s.scaleX = 2;
        s.scaleY = 3;
        Assert.That((s.Matrix.A, s.Matrix.B, s.Matrix.C, s.Matrix.D), Is.EqualTo((2.0, 0.0, 0.0, 3.0)));
    }
}
