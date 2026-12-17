using System.Numerics;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The free camera (<see cref="ToolCameraMode"/>, CToolCameraMode, toolcameramode.cpp), worked by hand from the client's formulas.</summary>
public class ToolCameraModeTests
{
    static readonly Vector3 Target = new(1000, 2000, 100);
    // the rotation (90, 45, -45): the view direction is (cos45 * cos45, sin45 * cos45, -sin45) = (0.5, 0.5, -0.7071)
    static readonly Vector3 Forward = new(0.5f, 0.5f, -MathF.Sqrt(0.5f));

    static void Near(Vector3 actual, Vector3 expected, float tol = 1e-3f) =>
        Assert.That(Vector3.Distance(actual, expected), Is.LessThan(tol), $"{actual} against {expected}");

    static ToolCameraMode Framed(ToolCameraBound? bound = null)
    {
        var m = new ToolCameraMode();
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, bound ?? new ToolCameraBound(60f, 300f));
        return m;
    }

    [Test]
    public void EnteringFramesTheTargetFromBehindAndAbove()
    {
        var m = Framed();
        Assert.That(m.Rotation, Is.EqualTo(new Vector3(90f, 45f, -45f)), "(90, hangle, -60), then vfunc_24 turns the pitch to -45");
        Assert.That(m.Framed, Is.True);
        Assert.That(m.FramePending, Is.False);
        // 200 back along the view direction: (900, 1900, 241.42); the bound centre is 58.58 over that, so back by the radius 60
        // and up by 58.58: (870, 1870, 342.43)
        Near(m.Position, new Vector3(870f, 1870f, 342.426f));
    }

    [Test]
    public void TheFirstFrameLooksAtTheTarget()
    {
        var m = new ToolCameraMode();
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, new ToolCameraBound(0f, 0f));
        Near(m.Position, Target - Forward * 200f);
        Near(Vector3.Normalize(Target - m.Position), Forward);
    }

    [Test]
    public void ABoundAtTheEyeHeightAddsNoLift()
    {
        var m = Framed(new ToolCameraBound(60f, 0f));
        Near(m.Position, Target - Forward * 260f);
    }

    [Test]
    public void NZeroFramesSixHundredBackAndSkipsTheBoundStep()
    {
        var m = new ToolCameraMode { Rotation = new Vector3(90f, 45f, 0f) };
        m.Frame(Target, 0, new ToolCameraBound(60f, 300f));
        Near(m.Position, Target - Forward * 600f, 1e-2f);
        Assert.That(m.FramePending, Is.False);
    }

    [Test]
    public void WithoutATargetTheModeKeepsWhatItTookFromTheLastOne()
    {
        var m = new ToolCameraMode();
        m.Enter(new Vector3(1, 2, 3), new Vector3(90, 10, -20), null, 45f, null);
        Assert.That(m.Position, Is.EqualTo(new Vector3(1, 2, 3)));
        Assert.That(m.Rotation, Is.EqualTo(new Vector3(90, 10, -20)));
        Assert.That(m.Framed, Is.False);
        m.Enter(new Vector3(1, 2, 3), new Vector3(90, 10, -20), Target, 45f, new ToolCameraBound(60f, 300f));
        Assert.That(m.Framed, Is.True);
        Assert.That(m.Rotation, Is.EqualTo(new Vector3(90f, 45f, -45f)));
        m.Position = new Vector3(5, 5, 5);
        m.Enter(m.Position, new Vector3(90, 1, 1), Target, 45f, new ToolCameraBound(60f, 300f));
        Assert.That(m.Rotation, Is.EqualTo(new Vector3(90, 1, 1)), "framed once (m_84)");
    }

    [Test]
    public void ANodeThatIsMissingKeepsFramingEveryUpdate()
    {
        var m = new ToolCameraMode();
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, null);
        Assert.That(m.FramePending, Is.True);
        var held = new ToolCameraInput { W = true };
        m.Update(0.1f, Target, null, held);
        var first = m.Position;
        m.Update(0.1f, Target, null, held);
        Near(m.Position, first, 1e-3f);          // the pending frame puts it back each frame, so it never travels
        Assert.That(m.FramePending, Is.True);
        m.Update(0.1f, Target, new ToolCameraBound(60f, 300f), default);
        Assert.That(m.FramePending, Is.False, "once the bound is there the frame ends");
    }

    [Test]
    public void WMovesAlongTheViewAndAToTheLeftAtAThousandAUnitsASecond()
    {
        var m = Framed();
        var start = m.Position;
        m.Update(0.1f, Target, null, new ToolCameraInput { W = true });
        Near(m.Position, start + Forward * 100f);
        start = m.Position;
        m.Update(0.1f, Target, null, new ToolCameraInput { S = true });
        Near(m.Position, start - Forward * 100f);
        start = m.Position;
        // column 2 of the plain-sign matrix is the shown camera's right vector negated: (-0.7071, 0.7071, 0)
        m.Update(0.1f, Target, null, new ToolCameraInput { A = true });
        Near(m.Position, start + new Vector3(-MathF.Sqrt(0.5f), MathF.Sqrt(0.5f), 0f) * 100f);
        start = m.Position;
        m.Update(0.1f, Target, null, new ToolCameraInput { D = true, W = true });
        Near(m.Position, start + (Forward - new Vector3(-MathF.Sqrt(0.5f), MathF.Sqrt(0.5f), 0f)) * 100f);
        Assert.That(m.Move, Is.EqualTo(new Vector2(1, -1)));
    }

    [Test]
    public void AWheelNotchIsFifteenWhenNoKeyIsOnTheForwardAxis()
    {
        var m = Framed();
        var start = m.Position;
        m.Update(0.01f, Target, null, new ToolCameraInput { Wheel = 120 });
        Assert.That(m.Move, Is.EqualTo(new Vector2(15, 0)));
        Near(m.Position, start + Forward * 150f);
        m.Update(0.01f, Target, null, new ToolCameraInput { Wheel = -120 });
        Assert.That(m.Move.X, Is.EqualTo(-15f));
        m.Update(0.01f, Target, null, new ToolCameraInput { Wheel = 120, W = true });
        Assert.That(m.Move.X, Is.EqualTo(1f), "a key on the axis wins");
        m.Update(0.01f, Target, null, default);
        Assert.That(m.Move, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void TheRightButtonTurnsAndBothButtonsLift()
    {
        var m = Framed();
        var start = m.Position;
        m.Update(0.016f, Target, null, new ToolCameraInput { RightButton = true, MouseX = 512, MouseY = 256 });
        Assert.That(m.Rotation.X, Is.EqualTo(90f));
        Assert.That(m.Rotation.Y, Is.EqualTo(45f - 90f).Within(1e-4f));
        Assert.That(m.Rotation.Z, Is.EqualTo(-45f - 45f).Within(1e-4f));
        Assert.That(m.Position, Is.EqualTo(start), "turning does not move the eye");

        var r = m.Rotation;
        m.Update(0.016f, Target, null, new ToolCameraInput { RightButton = true, Shift = true, MouseX = 100, MouseY = 100 });
        Assert.That(m.Rotation, Is.EqualTo(r), "shift keeps the turn off");

        m.Update(0.016f, Target, null, new ToolCameraInput { LeftButton = true, RightButton = true, MouseX = 100, MouseY = 30 });
        Assert.That(m.Rotation, Is.EqualTo(r), "both buttons do not turn");
        Assert.That(m.Position.Z, Is.EqualTo(start.Z - 60f).Within(1e-3f), "down by twice the mouse's vertical move");
        m.Update(0.016f, Target, null, new ToolCameraInput { LeftButton = true, RightButton = true, MouseY = -10 });
        Assert.That(m.Position.Z, Is.EqualTo(start.Z - 40f).Within(1e-3f));
    }

    [Test]
    public void TheMinimapEditFlagsChangeThePitchAndTheTurn()
    {
        var m = new ToolCameraMode { MinimapEditFlag = true };
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, new ToolCameraBound(60f, 300f));
        Assert.That(m.Rotation.Z, Is.EqualTo(-45f), "0 only when both flags are set");
        var r = m.Rotation;
        m.Update(0.016f, Target, null, new ToolCameraInput { RightButton = true, MouseX = 100 });
        Assert.That(m.Rotation, Is.EqualTo(r), "the first flag alone stops the turn");
        m.MinimapEditRotation = true;
        m.Update(0.016f, Target, null, new ToolCameraInput { RightButton = true, MouseX = 100 });
        Assert.That(m.Rotation.Y, Is.Not.EqualTo(r.Y));
        var both = new ToolCameraMode { MinimapEditFlag = true, MinimapEditRotation = true };
        both.Frame(Target, 1, new ToolCameraBound(60f, 300f));
        Assert.That(both.Rotation.Z, Is.EqualTo(0f));
    }

    [Test]
    public void AnUpdateAllocatesNothing()
    {
        var m = Framed();
        var input = new ToolCameraInput { W = true, A = true, RightButton = true, MouseX = 3, MouseY = 2 };
        var bound = new ToolCameraBound(60f, 300f);
        long Run() { long b = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) m.Update(0.016f, Target, bound, input); return GC.GetAllocatedBytesForCurrentThread() - b; }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0));
    }

    [Test]
    public void HeldInputSkipsTheKeyReadAndKeepsTheLastMoveAxes()
    {
        // camera.cpp:1912-1915: with the text field focus (mask 0xb) vfunc_9 does not run, m_78 stays and vfunc_8 still moves
        var m = Framed();
        m.Update(0.1f, Target, null, new ToolCameraInput { W = true });
        Assert.That(m.Move, Is.EqualTo(new Vector2(1f, 0f)));
        var before = m.Position;
        m.Update(0.1f, Target, null, new ToolCameraInput { A = true, InputHeld = true });
        Assert.That(m.Move, Is.EqualTo(new Vector2(1f, 0f)), "a key typed in the box is not read, the held W stays");
        Assert.That(Vector3.Distance(m.Position, before), Is.GreaterThan(50f), "vfunc_8 moves by the kept axes");
        m.Update(0.1f, Target, null, new ToolCameraInput { Wheel = 1, InputHeld = true });
        Assert.That(m.Move, Is.EqualTo(new Vector2(1f, 0f)), "the wheel is not read either");
        m.Update(0.1f, Target, null, new ToolCameraInput());
        Assert.That(m.Move, Is.EqualTo(Vector2.Zero), "the next free frame reads the keys again");
    }

    [Test]
    public void MaxRadiusClampsCameraWithinSphereAroundTarget()
    {
        var m = new ToolCameraMode { MaxRadius = ToolCameraMode.DefaultPhotoModeRadius };
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, new ToolCameraBound(60f, 300f));
        Assert.That(Vector3.Distance(m.Position, Target), Is.LessThanOrEqualTo(ToolCameraMode.DefaultPhotoModeRadius + 1e-3f));

        // Drive far forward with W and sideways with A (10 seconds = 10000 units > 2000 radius)
        for (int i = 0; i < 100; i++)
            m.Update(0.1f, Target, null, new ToolCameraInput { W = true, A = true });
        Assert.That(Vector3.Distance(m.Position, Target), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius).Within(1e-2f));

        // Drive far upward with Left+Right mouse drag: still clamped to sphere
        m.Update(0.1f, Target, null, new ToolCameraInput { LeftButton = true, RightButton = true, MouseY = -5000 });
        Assert.That(Vector3.Distance(m.Position, Target), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius).Within(1e-2f));

        // Drive back toward target: moves freely inside the sphere
        var atEdge = m.Position;
        m.Position = Target + new Vector3(100f, 0f, 0f);
        m.Update(0.016f, Target, null, new ToolCameraInput());
        Assert.That(Vector3.Distance(m.Position, Target), Is.EqualTo(100f).Within(1e-3f));
        Assert.That(atEdge, Is.Not.EqualTo(m.Position));

        // MaxRadius == 0 (housing / photo studio) remains unbounded
        var free = Framed();
        for (int i = 0; i < 50; i++)
            free.Update(0.1f, Target, null, new ToolCameraInput { W = true });
        Assert.That(Vector3.Distance(free.Position, Target), Is.GreaterThan(ToolCameraMode.DefaultPhotoModeRadius));
    }

    [Test]
    public void PhotoModeRadiusIsClampedAndRejectsNonFiniteValues()
    {
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(float.NaN), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(float.PositiveInfinity), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(float.NegativeInfinity), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(999999f), Is.EqualTo(ToolCameraMode.MaxPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(50f), Is.EqualTo(ToolCameraMode.MinPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(0f), Is.EqualTo(ToolCameraMode.MinPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(-500f), Is.EqualTo(ToolCameraMode.MinPhotoModeRadius));
        Assert.That(ToolCameraMode.ClampPhotoModeRadius(750f), Is.EqualTo(750f));

        Assert.That(ToolCameraMode.ParsePhotoModeRadius("NaN"), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("Infinity"), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("-Infinity"), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("1e9"), Is.EqualTo(ToolCameraMode.MaxPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("50"), Is.EqualTo(ToolCameraMode.MinPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("1200"), Is.EqualTo(1200f));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius("not-a-number"), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));
        Assert.That(ToolCameraMode.ParsePhotoModeRadius(null), Is.EqualTo(ToolCameraMode.DefaultPhotoModeRadius));

        // ClampToRadius itself treats non-finite maxRadius as no-op without turning position into NaN
        var p = Target + new Vector3(500f, 0f, 0f);
        Assert.That(ToolCameraMode.ClampToRadius(p, Target, float.NaN), Is.EqualTo(p));
        Assert.That(ToolCameraMode.ClampToRadius(p, Target, float.PositiveInfinity), Is.EqualTo(p));
    }

    [Test]
    public void PhotoModeRangeFollowsRetailNormalMaxZoomPlusSmallMargin()
    {
        // Retail standard field: FieldCamera.Distance (1100) + CameraExtraDistance (200) = 1300 cm max zoom,
        // plus 150 cm margin = 1450 cm (strictly below 2000 cm).
        Assert.That(ToolCameraMode.DefaultPhotoModeRadius, Is.EqualTo(1450f));
        Assert.That(ToolCameraMode.MaxPhotoModeRadius, Is.EqualTo(1450f));
        Assert.That(ToolCameraMode.PhotoModeMaxRadiusForField(1100f), Is.EqualTo(1450f));
        Assert.That(ToolCameraMode.PhotoModeMaxRadiusForField(800f), Is.EqualTo(1150f), "tighter field tightens Photo Mode range");
        Assert.That(ToolCameraMode.PhotoModeMaxRadiusForField(600f), Is.EqualTo(950f));
        Assert.That(ToolCameraMode.PhotoModeMaxRadiusForField(2100f), Is.EqualTo(1450f), "capped at standard max zoom + margin");

        Assert.That(ToolCameraMode.EffectivePhotoModeRadius(1450f, 800f), Is.EqualTo(1150f));
        Assert.That(ToolCameraMode.EffectivePhotoModeRadius(500f, 1100f), Is.EqualTo(500f));
        Assert.That(ToolCameraMode.EffectivePhotoModeRadius(2000f, 1100f), Is.EqualTo(1450f));
    }

    [Test]
    public void ResolveCollisionStopsCameraAtFirstWallHitWithoutAllocating()
    {
        var head = new Vector3(100f, 200f, 395f);
        var desired = new Vector3(1100f, 200f, 395f);

        Assert.That(ToolCameraMode.ResolveCollision(head, desired, 1f), Is.EqualTo(desired));
        var hit = ToolCameraMode.ResolveCollision(head, desired, 0.35f);
        Near(hit, new Vector3(450f, 200f, 395f));
        Assert.That(ToolCameraMode.ResolveCollision(head, desired, 0f), Is.EqualTo(head));
        Assert.That(ToolCameraMode.ResolveCollision(head, desired, -0.5f), Is.EqualTo(head));
        Assert.That(ToolCameraMode.ResolveCollision(head, desired, float.NaN), Is.EqualTo(desired));

        long Run()
        {
            long b = GC.GetAllocatedBytesForCurrentThread();
            Vector3 acc = default;
            for (int i = 0; i < 1000; i++) acc += ToolCameraMode.ResolveCollision(head, desired, 0.4f);
            if (acc.X < 0f) Assert.Fail();
            return GC.GetAllocatedBytesForCurrentThread() - b;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0));
    }

    [Test]
    public void AnUpdateWithMaxRadiusAllocatesNothing()
    {
        var m = new ToolCameraMode { MaxRadius = ToolCameraMode.DefaultPhotoModeRadius };
        var bound = new ToolCameraBound(60f, 300f);
        m.Enter(Vector3.Zero, Vector3.Zero, Target, 45f, bound);
        var input = new ToolCameraInput { W = true, A = true, RightButton = true, MouseX = 3, MouseY = 2 };
        long Run() { long b = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) m.Update(0.016f, Target, bound, input); return GC.GetAllocatedBytesForCurrentThread() - b; }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0));
    }

    [Test]
    public void FieldProperty0xbPositionLimiterRevertsOutOfBoundsAxesWithZeroAlloc()
    {
        var min = new Vector3(-500f, -400f, -100f);
        var max = new Vector3(500f, 400f, 600f);
        var prev = new Vector3(100f, 50f, 200f);

        // Inside bounds -> unchanged
        var inside = new Vector3(450f, -350f, 550f);
        Assert.That(ToolCameraMode.ClampToBounds(prev, inside, min, max), Is.EqualTo(inside));

        // Out-of-bounds X/Y (below min or above max) revert only those axes to prev
        Assert.That(ToolCameraMode.ClampToBounds(prev, new Vector3(600f, 100f, 250f), min, max), Is.EqualTo(new Vector3(prev.X, 100f, 250f)));
        Assert.That(ToolCameraMode.ClampToBounds(prev, new Vector3(-600f, -500f, 250f), min, max), Is.EqualTo(new Vector3(prev.X, prev.Y, 250f)));

        // Z checks upper bound only (WorldService::FUN_141bd36f0, worldservice_1.cpp:7078)
        Assert.That(ToolCameraMode.ClampToBounds(prev, new Vector3(120f, 60f, 700f), min, max), Is.EqualTo(new Vector3(120f, 60f, prev.Z)));
        Assert.That(ToolCameraMode.ClampToBounds(prev, new Vector3(120f, 60f, -999f), min, max), Is.EqualTo(new Vector3(120f, 60f, -999f)));

        // Integrated in Update when LimitToBounds is true vs unbounded when false
        var bounded = new ToolCameraMode { LimitToBounds = true, BoundsMin = min, BoundsMax = max, Framed = true, Position = new Vector3(490f, 0f, 595f), Rotation = new Vector3(90f, 0f, 0f) };
        bounded.Update(0.1f, Target, null, new ToolCameraInput { W = true });
        Assert.That(bounded.Position.X, Is.EqualTo(490f), "X move past max reverted to previous X");
        bounded.Update(0.1f, Target, null, new ToolCameraInput { LeftButton = true, RightButton = true, MouseY = -10 });
        Assert.That(bounded.Position.Z, Is.EqualTo(595f), "Z lift past max reverted to previous Z");

        var unbounded = new ToolCameraMode { LimitToBounds = false, BoundsMin = min, BoundsMax = max, Framed = true, Position = new Vector3(490f, 0f, 595f), Rotation = new Vector3(90f, 0f, 0f) };
        unbounded.Update(0.1f, Target, null, new ToolCameraInput { W = true });
        Assert.That(unbounded.Position.X, Is.GreaterThan(500f), "without LimitToBounds, camera moves freely");

        // Zero allocations in per-frame Update with LimitToBounds enabled
        var input = new ToolCameraInput { W = true, A = true };
        long Run() { long b = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) bounded.Update(0.016f, Target, null, input); return GC.GetAllocatedBytesForCurrentThread() - b; }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0));
    }
}
