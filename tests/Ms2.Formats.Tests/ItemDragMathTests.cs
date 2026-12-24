using Ms2.Formats.Model;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The maths of a worn part's drag on the avatar (caprotationcontroller.cpp:277-384, :544-566).</summary>
public class ItemDragMathTests
{
    static readonly (float X, float Y, float Z) Wide = (180, 180, 180), WideMin = (-180, -180, -180);

    [Test]
    public void TheEulerAnglesTakeTheirMatrixBack()
    {
        var rng = new Random(5);
        for (int i = 0; i < 200; i++)
        {
            double x = rng.NextDouble() * 340 - 170, y = rng.NextDouble() * 170 - 85, z = rng.NextDouble() * 340 - 170;
            var m = DummyWorld.EulerXyz(x, y, z);
            var e = ItemDragMath.ToEulerXyz(m);
            var back = DummyWorld.EulerXyz(e.X, e.Y, e.Z);
            for (int k = 0; k < 9; k++) Assert.That(back[k], Is.EqualTo(m[k]).Within(1e-4), $"({x}, {y}, {z}) cell {k}");
        }
    }

    /// <summary>A triangle that faces -y, its corners counter-clockwise seen from there.</summary>
    [TestCase(-5, 1, FaceCull.Back, true)]
    [TestCase(5, -1, FaceCull.Back, false)]
    [TestCase(-5, 1, FaceCull.Front, false)]
    [TestCase(5, -1, FaceCull.Front, true)]
    [TestCase(-5, 1, FaceCull.None, true)]
    [TestCase(5, -1, FaceCull.None, true)]
    [TestCase(-5, -1, FaceCull.None, false)]
    public void ARayMeetsATriangleByItsDrawnFaces(double fromY, double alongY, FaceCull cull, bool meets)
    {
        Vec3 a = new(0, 0, 0), b = new(4, 0, 0), c = new(0, 0, 4);
        bool any = ItemDragMath.RayTriangle(new Vec3(1, fromY, 2), new Vec3(0, alongY, 0), a, b, c, cull, out double t, out double u, out double v);
        Assert.That(any, Is.EqualTo(meets));
        if (any) Assert.That((t, u, v), Is.EqualTo((5.0, 0.25, 0.5)));
        Assert.That(ItemDragMath.RayTriangle(new Vec3(3, fromY, 3), new Vec3(0, alongY, 0), a, b, c, cull, out _, out _, out _), Is.False, "beside it");
    }

    [Test]
    public void AQuarterTurnAboutYKeepsItsMatrixWithNoZ()
    {
        foreach (double y in new[] { 90.0, -90.0 })
        {
            var m = DummyWorld.EulerXyz(30, y, 0);
            var e = ItemDragMath.ToEulerXyz(m);
            Assert.That(e.Z, Is.EqualTo(0));
            var back = DummyWorld.EulerXyz(e.X, e.Y, e.Z);
            for (int k = 0; k < 9; k++) Assert.That(back[k], Is.EqualTo(m[k]).Within(1e-3), $"y {y} cell {k}");
        }
    }

    [Test]
    public void TheFreeTurnTakesThePickedPointToTheCursor()
    {
        var picked = ItemDragMath.Unit(new Vec3(0.2, -1, 0.3));
        var now = ItemDragMath.Unit(new Vec3(0.35, -1, 0.1));
        var e = ItemDragMath.FreeTurn(picked, now, DummyWorld.EulerXyz(0, 0, 0), (0, 0, 0), WideMin, Wide);
        // the z angle is not part of the drag, so the point is reached but for the small turn about z it leaves out
        var at = new Xform(default, DummyWorld.EulerXyz(e.X, e.Y, 0), 1).Apply(picked);
        Assert.That(ItemDragMath.Dot(at, now), Is.GreaterThan(ItemDragMath.Dot(picked, now)), "nearer to the cursor");
        Assert.That(ItemDragMath.Dot(at, now), Is.GreaterThan(0.99));
    }

    [Test]
    public void TheFreeTurnStaysInTheModelsLimitsAndLeavesZ()
    {
        var e = ItemDragMath.FreeTurn(new Vec3(0, -1, 0), new Vec3(0, 0, 1), DummyWorld.EulerXyz(0, 0, 0), (1, 2, 33), (-15, -15, -180), (15, 15, 180));
        Assert.That(Math.Abs(e.X), Is.EqualTo(15));
        Assert.That(e.Y, Is.EqualTo(0).Within(1e-3));
        Assert.That(e.Z, Is.EqualTo(33));
        var still = ItemDragMath.FreeTurn(new Vec3(0, -1, 0), new Vec3(0, -1, 0), DummyWorld.EulerXyz(4, 5, 0), (4, 5, 6), (-15, -15, -180), (15, 15, 180));
        Assert.That(still.X, Is.EqualTo(4).Within(1e-3));
        Assert.That(still.Y, Is.EqualTo(5).Within(1e-3));
    }

    [TestCase(190f, -180f, 180f, -170f)]
    [TestCase(-190f, -180f, 180f, 170f)]
    [TestCase(40f, -15f, 15f, 15f)]
    [TestCase(-40f, -15f, 15f, -15f)]
    [TestCase(12f, 0f, 0f, 0f)]
    public void AnAngleWrapsOnceAndIsClamped(float degrees, float min, float max, float want) =>
        Assert.That(ItemDragMath.WrapAngle(degrees, min, max), Is.EqualTo(want));

    [Test]
    public void TheRayMeetsTheSphereAndSlidesOnPastItsEdge()
    {
        Assert.That(ItemDragMath.RaySphere(new Vec3(0, -100, 0), new Vec3(0, 1, 0), default, 10, out var hit), Is.True);
        Assert.That(hit.Y, Is.EqualTo(-10).Within(1e-9));
        Assert.That(ItemDragMath.RaySphere(new Vec3(50, -100, 0), new Vec3(0, 1, 0), default, 10, out hit), Is.True, "beside the sphere: its nearest point");
        Assert.That((hit.X, hit.Y, hit.Z), Is.EqualTo((10.0, 0.0, 0.0)));
        Assert.That(ItemDragMath.RaySphere(new Vec3(0, 100, 0), new Vec3(0, 1, 0), default, 10, out _), Is.False, "behind the camera");
    }

    [Test]
    public void AHatIsPlacedUprightOnTheSurface()
    {
        var hit = new Vec3(3, -8, 20);
        var n = ItemDragMath.Unit(new Vec3(0.4, -0.8, 0.45));
        var x = ItemDragMath.PlaceOnSurface(hit, n).Value;
        Vec3 Col(int c) => new(x.R[c], x.R[3 + c], x.R[6 + c]);
        Assert.That(x.T, Is.EqualTo(hit));
        Assert.That(ItemDragMath.Dot(Col(2), n), Is.EqualTo(1).Within(1e-9), "z along the normal");
        Assert.That(Col(0).Z, Is.GreaterThan(0), "x up the surface");
        Assert.That(ItemDragMath.Dot(ItemDragMath.Cross(Col(0), Col(1)), Col(2)), Is.EqualTo(1).Within(1e-9), "a turn, not a mirror");
        Assert.That(ItemDragMath.PlaceOnSurface(hit, new Vec3(0, 0, 1)), Is.Null, "straight up: no side");
    }
}
