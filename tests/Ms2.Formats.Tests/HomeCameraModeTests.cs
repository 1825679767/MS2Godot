using System;
using System.Numerics;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>CHomeCameraMode (homecameramode.cpp, camera mode 0x11): the placed eye, the zoom coast and the blocked view.</summary>
public class HomeCameraModeTests
{
    sealed class View : ITargetCameraView
    {
        public int BlockedCalls;   // the next calls that report a blocked near plane
        public int Shown;
        public Vector3 Eye, Look;
        public bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt)
        {
            Shown++;
            Eye = eye; Look = look;
            if (BlockedCalls <= 0) return false;
            BlockedCalls--;
            return true;
        }
    }

    // the home options' first camera (offset (-0.707107, -0.707107, 0.866025), Z up) and the top-down one (0, 0, 1) with a Y up axis
    static readonly Vector3 Iso = new(-0.707107f, -0.707107f, 0.866025f), UpZ = new(0, 0, 1), TopDown = new(0, 0, 1), UpY = new(0, 1, 0);
    static readonly Vector3 Player = new(100, 20, -300);

    static HomeCameraMode Make(Vector3 offset, Vector3 up)
    {
        var m = new HomeCameraMode { Setting = new FieldCamera { Distance = 1100f, ZoomInHeightOffset = 95f, ZoomOutHeightOffset = 60f } };
        m.Enter(offset, up, Player);
        return m;
    }

    [Test]
    public void EnteringPlacesTheEyeAtTheFarthestZoomOnTheOptionsSide()
    {
        var m = Make(Iso, UpZ);
        Assert.That(m.Distance, Is.EqualTo(1100f));
        Assert.That(m.Look, Is.EqualTo(Player + new Vector3(0, 60, 0)));      // the zoomed out height offset
        // MS2 (x, y, z) is Godot (x, z, -y): the offset's up component is its own z at the farthest zoom
        var expect = m.Look + new Vector3(-0.707107f * 1100f, 0.866025f * 1100f, 0.707107f * 1100f);
        Assert.That(Vector3.Distance(m.PlacedEye, expect), Is.LessThan(0.05f));
        Assert.That(HomeCameraMode.ModeId, Is.EqualTo(17));
    }

    [Test]
    public void TheAngleGoesFromLevelAtTheNearestZoomToTheOptionsAtTheFarthest()
    {
        var m = Make(Iso, UpZ);
        Assert.That(m.AngleAt(HomeCameraMode.Nearest), Is.EqualTo(MathF.PI / 2).Within(1e-5f));
        Assert.That(m.AngleAt(1100f), Is.EqualTo(MathF.Acos(0.866025f)).Within(1e-5f));
        Assert.That(m.AngleAt(1300f), Is.EqualTo(m.AngleAt(1100f)), "capped past the farthest zoom");
        Assert.That(m.HeightAt(HomeCameraMode.Nearest), Is.EqualTo(95f));
        Assert.That(m.HeightAt(1100f), Is.EqualTo(60f));
    }

    [Test]
    public void AZoomNotchCoastsTowardTheTargetAndStopsAtTheNearestZoom()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        m.Update(Player, 1f / 60, 1, v);
        Assert.That(m.Velocity, Is.EqualTo(2000f / 60f).Within(0.01f), "the notch is added after the frame's coast");
        m.Update(Player, 1f / 60, 0, v);
        Assert.That(m.Velocity, Is.EqualTo(2000f / 60f * 0.9f).Within(0.01f), "then one decay a frame");
        float prev = m.Distance;
        Assert.That(prev, Is.LessThan(1100f));
        for (int i = 0; i < 400; i++) m.Update(Player, 1f / 60, 1, v);
        Assert.That(m.Distance, Is.EqualTo(HomeCameraMode.Nearest).Within(0.01f));
        for (int i = 0; i < 200; i++) m.Update(Player, 1f / 60, 0, v);
        Assert.That(m.Velocity, Is.EqualTo(0f), "the coast ends under 5");
        Assert.That(m.Coasting, Is.False);
        Assert.That(m.Distance, Is.EqualTo(HomeCameraMode.Nearest).Within(0.01f));
    }

    [Test]
    public void TheHeldZoomKeysPushScalesWithTheFramesTimeUpTo1Over15()
    {
        // homecameramode.cpp:270-283: the push is the axis * |axis| * clamp(dt, 0, 1/15) * 2000, not a fixed 1/60 s
        var slow = Make(Iso, UpZ);
        slow.Update(Player, 1f / 30, 1, new View());
        Assert.That(slow.Velocity, Is.EqualTo(2000f / 30f).Within(0.01f), "a 1/30 s frame pushes twice a 1/60 s frame");
        var stall = Make(Iso, UpZ);
        stall.Update(Player, 0.5f, 1, new View());
        Assert.That(stall.Velocity, Is.EqualTo(2000f / 15f).Within(0.01f), "a long frame is held to 1/15 s");
        var out_ = Make(Iso, UpZ);
        out_.Update(Player, 1f / 30, -1, new View());
        Assert.That(out_.Velocity, Is.EqualTo(-2000f / 30f).Within(0.01f), "zooming out is the same push the other way");
    }

    [Test]
    public void NoFrameTimeGivesNoZoomPush()
    {
        // efd::Clamp(fTime, 0, 1/15) (homecameramode.cpp:272-273): a zero or negative frame time pushes nothing
        Assert.That(HomeCameraMode.ZoomImpulse(1, 0f), Is.EqualTo(0f), "no time, no push");
        Assert.That(HomeCameraMode.ZoomImpulse(-1, -0.1f), Is.EqualTo(0f));
    }

    [Test]
    public void TheVelocityStaysWithin150()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        for (int i = 0; i < 20; i++)
        {
            m.Update(Player, 1f / 60, -1, v);
            Assert.That(m.Velocity, Is.GreaterThanOrEqualTo(-150f));
        }
        Assert.That(m.Distance, Is.GreaterThan(1100f).And.LessThanOrEqualTo(1100f + m.ExtraDistance));
    }

    [Test]
    public void AStepAcrossTheFarthestZoomStopsOnIt()
    {
        // FUN_140b66730 (:443-454): a coast that crosses the farthest zoom stops on it, the player's own zoom too (the client)
        var m = Make(Iso, UpZ);
        var v = new View();
        for (int i = 0; i < 30; i++) m.Update(Player, 1f / 60, -1, v);
        Assert.That(m.Distance, Is.GreaterThan(1100f));
        for (int i = 0; i < 300 && m.Distance > 1100f; i++) m.Update(Player, 1f / 60, 1, v);
        Assert.That(m.Distance, Is.EqualTo(1100f), "it stops on the farthest zoom, not past it");
    }

    [Test]
    public void WithThePassOptionAPlayerZoomAcrossTheFarthestZoomGoesOn()
    {
        // the option: the player's own zoom passes the farthest zoom in one glide
        var m = Make(Iso, UpZ);
        m.PassFarthest = true;
        var v = new View();
        for (int i = 0; i < 30; i++) m.Update(Player, 1f / 60, -1, v);       // out past the farthest zoom
        for (int i = 0; i < 120; i++) m.Update(Player, 1f / 60, 0, v);        // the coast ends
        Assert.That(m.Distance, Is.GreaterThan(1100f));
        for (int i = 0; i < 140; i++) m.Update(Player, 1f / 60, 0, v, i == 0 ? 3 : 0);   // three notches back in
        Assert.That(m.Distance, Is.LessThan(1100f - 1f), "the coast went on past the farthest zoom");
    }

    [Test]
    public void ABlockedPushAcrossTheFarthestZoomStopsOnIt()
    {
        // the blocked view's outward push is not the player's zoom: it stops on the farthest zoom as the client's
        var m = Make(Iso, UpZ);
        var v = new View();
        m.Update(Player, 1f / 60, 0, v, 1);
        for (int i = 0; i < 120; i++) m.Update(Player, 1f / 60, 0, v);
        Assert.That(m.Distance, Is.LessThan(1100f - 30f));
        for (int i = 0; i < 120 && m.Distance < 1100f; i++) { v.BlockedCalls = 1; m.Update(Player, 1f / 60, 0, v); }
        Assert.That(m.Distance, Is.EqualTo(1100f), "it stops on the farthest zoom, not past it");
    }

    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(144f)]
    [TestCase(400f)]
    public void AWheelNotchZoomsAsFarAtAnyFrameRate(float fps)
    {
        float After(float rate)
        {
            var m = Make(Iso, UpZ);
            var v = new View();
            int frames = (int)(2f * rate);
            for (int i = 0; i < frames; i++) m.Update(Player, 1f / rate, 0, v, i == 0 ? 1 : 0);
            return m.Distance;
        }
        float at60 = After(60f);
        Assert.That(at60, Is.LessThan(1100f - 100f));
        Assert.That(After(fps), Is.EqualTo(at60).Within(0.5f));
    }

    [Test]
    public void TheEyeFollowsThePlayerWhileNoZoomMoves()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        m.Update(Player, 1f / 60, 0, v);
        var offset = v.Eye - v.Look;
        m.Update(Player + new Vector3(50, 0, -70), 1f / 60, 0, v);
        Assert.That(Vector3.Distance(v.Eye - v.Look, offset), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(v.Look, Player + new Vector3(50, 60, -70)), Is.LessThan(1e-3f));
    }

    [Test]
    public void AZUpAxisZoomsInTheGroundPlane()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        for (int i = 0; i < 40; i++) m.Update(Player, 1f / 60, 1, v);
        var d = m.PlacedEye - m.Look;
        // the distance is the ground plane's (x and z in Godot axes), and the offset's xz part keeps its direction
        Assert.That(MathF.Sqrt(d.X * d.X + d.Z * d.Z), Is.EqualTo(m.Distance).Within(0.5f));
        Assert.That(d.X / d.Z, Is.EqualTo(-0.707107f / 0.707107f).Within(1e-3f));
    }

    [Test]
    public void AYUpAxisPlacesTheEyeStraightAboveAtTheFullDistance()
    {
        var m = Make(TopDown, UpY);
        var v = new View();
        var d = m.PlacedEye - m.Look;
        Assert.That(d.X, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(d.Z, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(d.Y, Is.EqualTo(1100f).Within(1e-3f));
        for (int i = 0; i < 40; i++) m.Update(Player, 1f / 60, 1, v);
        d = m.PlacedEye - m.Look;
        Assert.That(d.Y, Is.EqualTo(m.Distance).Within(0.5f), "the distance is the full one, not the ground plane's");
        Assert.That(m.Distance, Is.LessThan(1100f));
    }

    [Test]
    public void TheViewUpIsTheOptionsUpAxisSoTheTopViewHasAScreenUp()
    {
        // FUN_140afdd40(look, eye, m_10c): right = dir x up, so a view straight down needs the row's MS2 y up axis, not Godot's y
        var top = Make(TopDown, UpY);
        Assert.That(top.Up, Is.EqualTo(new Vector3(0, 0, -1)), "MS2 (0, 1, 0) is Godot (0, 0, -1)");
        Assert.That(Vector3.Cross(top.Up, top.Offset).Length(), Is.GreaterThan(1f), "the up axis is not along the view");
        Assert.That(Make(Iso, UpZ).Up, Is.EqualTo(Vector3.UnitY), "a Z up row keeps the follow camera's up");
    }

    [Test]
    public void ABlockedViewPushesTheEyeOutAndRepeatsTheBody()
    {
        var m = Make(Iso, UpZ);
        var v = new View { BlockedCalls = 3 };
        int passes = m.Update(Player, 1f / 60, 0, v);
        Assert.That(passes, Is.EqualTo(4), "three blocked passes and the free one");
        Assert.That(v.Shown, Is.EqualTo(4));
        Assert.That(m.Blocked, Is.False);
        Assert.That(m.Distance, Is.GreaterThan(1100f), "each blocked pass moves the eye away by 10");
        Assert.That(m.Velocity, Is.EqualTo(-10f));
    }

    [Test]
    public void AViewBlockedForeverStopsAtThePassCap()
    {
        var m = Make(Iso, UpZ);
        var v = new View { BlockedCalls = int.MaxValue };
        Assert.That(m.Update(Player, 1f / 60, 0, v), Is.EqualTo(HomeCameraMode.MaxPasses));
        Assert.That(m.Distance, Is.LessThanOrEqualTo(1100f + m.ExtraDistance));
    }

    [Test]
    public void ReEnteringStartsAgainAtTheFarthestZoom()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        for (int i = 0; i < 40; i++) m.Update(Player, 1f / 60, 1, v);
        Assert.That(m.Distance, Is.LessThan(1100f));
        m.Enter(new Vector3(0, -1, 0.6f), UpZ, Player);
        Assert.That(m.Distance, Is.EqualTo(1100f));
        Assert.That(m.Velocity, Is.EqualTo(0f));
        var d = m.PlacedEye - m.Look;
        Assert.That(d.Z, Is.EqualTo(1100f).Within(1e-2f), "MS2 -y is Godot +z");
        Assert.That(d.Y, Is.EqualTo(660f).Within(1e-2f));
    }

    [Test]
    public void RetargetingPlacesTheEyeAtTheFarthestZoomOnTheNewTargetAndKeepsTheZoomVelocity()
    {
        // CHomeCameraMode::vfunc_24 (homecameramode.cpp:374-400), CameraMgr::SetTarget(target, 1): m_50 = m_54 and the eye placed
        // at once over the new target with the option's offset; m_94 is not touched
        var m = Make(Iso, UpZ);
        var v = new View();
        for (int i = 0; i < 10; i++) m.Update(Player, 1f / 60, 1, v);
        float velocity = m.Velocity;
        Assert.That(m.Distance, Is.LessThan(1100f));
        Assert.That(velocity, Is.Not.EqualTo(0f));
        var other = Player + new Vector3(500, 0, 200);
        m.Retarget(other);
        Assert.That(m.Distance, Is.EqualTo(1100f));
        Assert.That(m.Look, Is.EqualTo(other + new Vector3(0, 60, 0)));
        var expect = m.Look + new Vector3(-0.707107f * 1100f, 0.866025f * 1100f, 0.707107f * 1100f);
        Assert.That(Vector3.Distance(m.PlacedEye, expect), Is.LessThan(0.05f));
        Assert.That(m.Velocity, Is.EqualTo(velocity));
    }

    [Test]
    public void ATickAllocatesNothing()
    {
        var m = Make(Iso, UpZ);
        var v = new View();
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) m.Update(Player, 1f / 60, i % 50 == 0 ? 1 : -(i % 7 == 0 ? 1 : 0), v, i % 33 == 0 ? 2 : 0);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();    // the tier-up in Release allocates once (24 B), which is not a per-tick cost
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }
}
