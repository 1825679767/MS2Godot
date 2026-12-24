using System;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The display setters leave the object as it is for the values the client ignores, and take an infinite place or size as 0
/// (DisplayObjectBase's setters, sfr_gfx_06.cpp:1020-1390). A movie that divides by an empty list's height sets an infinite
/// scale; taken over, it made the bounds of everything above the object NaN, and the mouse reached nothing any more.
/// </summary>
public class DisplaySetterGuardTests
{
    const double NaN = double.NaN, Inf = double.PositiveInfinity;

    static Runtime Start(out Player p)
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        };
        p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        return rt;
    }

    static AsSprite Sprite(Runtime rt)
    {
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xFF0000);
        s.graphics.drawRect(0, 0, 40, 20);
        s.graphics.endFill();
        s.Matrix = new Mat(2, 0, 0, 3, 5, 7);
        return s;
    }

    [TestCase(NaN)]
    [TestCase(Inf)]
    [TestCase(-Inf)]
    public void AScaleThatIsNoFiniteNumberIsIgnored(double v)
    {
        var s = Sprite(Start(out _));
        var before = s.Matrix;
        s.scaleX = v;
        s.scaleY = v;
        s.scaleZ = v;
        Assert.That(s.Matrix, Is.EqualTo(before));
        Assert.That(s.scaleZ, Is.EqualTo(1));
        Assert.That(s.Is3D, Is.False, "an ignored z scale does not make the object 3D");
    }

    [TestCase(NaN)]
    [TestCase(Inf)]
    [TestCase(-Inf)]
    public void ARotationThatIsNoFiniteNumberLeavesTheMatrix(double v)
    {
        var s = Sprite(Start(out _));
        var before = s.Matrix;
        s.rotation = v;
        s.rotationX = v;
        s.rotationY = v;
        s.rotationZ = v;
        Assert.That(s.Matrix, Is.EqualTo(before));
        Assert.That((s.rotationX, s.rotationY, s.rotationZ, s.Is3D), Is.EqualTo((0.0, 0.0, 0.0, false)));
    }

    [Test]
    public void APlaceIgnoresNaNAndTakesInfinityAsZero()
    {
        var s = Sprite(Start(out _));
        s.x = NaN; s.y = NaN; s.z = NaN;
        Assert.That((s.x, s.y, s.z, s.Is3D), Is.EqualTo((5.0, 7.0, 0.0, false)));
        s.x = Inf; s.y = -Inf;
        Assert.That((s.x, s.y), Is.EqualTo((0.0, 0.0)));
        s.z = 9;
        s.z = Inf;
        Assert.That(s.z, Is.EqualTo(0));
    }

    [Test]
    public void ASizeIgnoresNaNAndMinusInfinityAndTakesInfinityAsZero()
    {
        var s = Sprite(Start(out _));
        var before = s.Matrix;
        s.width = NaN; s.height = NaN;
        s.width = -Inf; s.height = -Inf;
        Assert.That(s.Matrix, Is.EqualTo(before));
        s.width = Inf; s.height = Inf;
        Assert.That((s.scaleX, s.scaleY), Is.EqualTo((0.0, 0.0)));
    }

    [Test]
    public void AnAlphaThatIsNaNIsIgnored()
    {
        var s = Sprite(Start(out _));
        s.alpha = 0.5;
        s.alpha = NaN;
        Assert.That(s.alpha, Is.EqualTo(0.5));
    }

    [Test]
    public void TheMouseStillReachesASiblingOfAnObjectGivenAnInfiniteScale()
    {
        var rt = Start(out var p);
        var box = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var list = Sprite(rt);
        var button = Sprite(rt);
        button.Matrix = new Mat(1, 0, 0, 1, 200, 100);
        box.addChild(list);
        box.addChild(button);
        p.Stage.addChild(box);
        list.scaleY = 1 / 0.0;
        Assert.That(double.IsFinite(box.height), Is.True);
        Assert.That(p.HitTestShapes(210, 110), Is.True);
    }
}
