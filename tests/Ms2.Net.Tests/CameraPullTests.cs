using System.Diagnostics;
using System.Numerics;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;
namespace Ms2.Net.Tests;

/// <summary>
/// The camera stands farther back near an npc or a prop that asks for it (WorldService's update, worldservice_1.cpp:9690-9870,
/// and CTargetCameraMode::vfunc_8's glide, targetcameramode.cpp:206-247): the largest extra distance in range, only at or past
/// the farthest zoom, out at the npcs' speed and back at the map's.
/// </summary>
public class CameraPullTests
{
    const float Height = 200f, NpcScale = 3f, PropScale = 2f;   // CameraExtraDistance, CameraExtraMoveScaleByMonster / ByMap in both data sets
    const float Far = 1100f;                                    // the default field camera's distance
    static readonly float Yaw = (45f + 180f) * MathF.PI / 180f;

    /// <summary>The field's frame: the camera's update, then the world update's rule.</summary>
    sealed class Sim : ITargetCameraView
    {
        public readonly TargetCameraZoom Zoom = new() { Setting = new FieldCamera() };
        public readonly CameraExtraSources Npcs = new(), Props = new();
        public Vector3 Own;
        public float BaseHeight = Height;
        public bool BlockedView;
        public float Biggest, Moved;      // the largest step of one frame and the sum of all steps
        public int Turns, Shows;          // how often the distance changed its direction
        int way;

        public Sim() => Zoom.Reset();
        public bool BlockOnce;            // the next pass's view is blocked
        public bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt)
        {
            Shows++;
            bool b = BlockedView || BlockOnce;
            BlockOnce = false;
            return b;
        }

        public void Frame(float dt = 1f / 60f, int wheel = 0, bool followRuns = true, int zoom = 0)
        {
            if (!followRuns) return;
            float before = Zoom.Distance;
            Zoom.Update(Own, Yaw, dt, zoom, this, wheel);
            float d = Zoom.Distance - before;
            Biggest = MathF.Max(Biggest, MathF.Abs(d));
            Moved += MathF.Abs(d);
            if (d != 0 && Math.Sign(d) != way) { if (way != 0) Turns++; way = Math.Sign(d); }
            float best = BaseHeight, scale = PropScale;
            if (Npcs.Best(Own.X, Own.Z, Zoom.ExtraDistance, ref best)) scale = NpcScale;
            if (Props.Best(Own.X, Own.Z, Zoom.ExtraDistance, ref best)) scale = PropScale;
            Zoom.SetExtra(best, BaseHeight, scale);
        }

        public int UntilStill(float dt = 1f / 60f)
        {
            int n = 0, still = 0;
            while (still < 3 && n < 5000) { float d = Zoom.Distance; Frame(dt); if (Zoom.Distance == d) still++; else { still = 0; n++; } }
            return n;
        }

        public void ToTheLimit()
        {
            for (int i = 0; i < 6; i++) for (int f = 0; f < 30; f++) Frame(wheel: f == 0 ? -1 : 0);
        }
    }

    /// <summary>One 60 fps frame's step on the ground at the farthest zoom's angle.</summary>
    static float Step(TargetCameraZoom z, float scale) => 9f * scale / MathF.Sqrt(1f + MathF.Pow(MathF.Cos(z.PitchOf(z.MaxZoom)), 2));

    [TestCase(300f)]
    [TestCase(400f)]
    [TestCase(450f)]
    [TestCase(500f)]
    [TestCase(600f)]
    public void ABossInRangeTakesTheViewOutAndLeavingBringsItBackEachAtItsOwnSpeed(float extra)
    {
        var s = new Sim();
        s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far), "a field starts at the farthest zoom");
        s.Npcs.Add(extra, 2500f, 2400f, 0f);
        int outFrames = s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + extra));
        Assert.That(outFrames, Is.EqualTo((int)MathF.Ceiling(extra / Step(s.Zoom, NpcScale))), "frames out");
        s.Own = new Vector3(-400f, 0, 0);   // 2800 away: out of the range and its edge
        int back = s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far), "the zoom the player had");
        Assert.That(back, Is.EqualTo((int)MathF.Ceiling(extra / Step(s.Zoom, PropScale))), "frames back");
        Assert.That(s.Turns, Is.EqualTo(1), "one way out, one way back");
        Assert.That(s.Biggest, Is.LessThanOrEqualTo(Step(s.Zoom, NpcScale) + 0.01f), "the largest step of a frame");
    }

    [Test]
    public void AZoomUnderTheFarthestStaysAndOnlyTheLimitMoves()
    {
        var s = new Sim();
        s.Zoom.SetView(900f, null);
        var boss = s.Npcs.Add(600f, 2500f, 0f, 0f);
        for (int i = 0; i < 120; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(900f));
        Assert.That(s.Zoom.FarthestZoom, Is.EqualTo(Far + 600f));
        s.ToTheLimit();
        for (int i = 0; i < 4; i++) s.ToTheLimit();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 600f), "by hand the player reaches the new limit");
        s.Zoom.SetView(900f, null);
        s.Npcs.Remove(boss);
        for (int i = 0; i < 120; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(900f));
        Assert.That(s.Zoom.FarthestZoom, Is.EqualTo(Far + Height));
    }

    [Test]
    public void OfSeveralTheLargestCountsAndItHoldsUntilNoneIsLeft()
    {
        var s = new Sim();
        var small = s.Npcs.Add(300f, 2500f, 0f, 0f);
        s.UntilStill();
        var big = s.Npcs.Add(600f, 2500f, 100f, 0f);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 600f));
        s.Npcs.Remove(big);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 600f), "not from a larger to a smaller one (:9858: playerHeight >= best)");
        s.Npcs.Remove(small);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far));
    }

    [Test]
    public void AnNpcTakenOutOfTheFieldLetsTheCameraBackAndCannotHoldItAgain()
    {
        var s = new Sim();
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Npcs.Remove(boss);
        s.Npcs.Remove(boss);   // a second removal is nothing
        boss.Move(5f, 5f);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far));
        Assert.That(s.Npcs.Count, Is.Zero);
    }

    [Test]
    public void APropPullsAtTheMapsSpeedAndTheHeightDoesNotCount()
    {
        var s = new Sim { Own = new Vector3(0, 5000f, 0) };   // planar: far over the prop still in range
        s.Props.Add(600f, 150f, 100f, 0f);
        int n = s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 600f));
        Assert.That(n, Is.EqualTo((int)MathF.Ceiling(600f / Step(s.Zoom, PropScale))));
    }

    [Test]
    public void SourcesWithoutARangeOrAnExtraAskForNothing()
    {
        var c = new CameraExtraSources();
        Assert.That(c.Add(600f, 0f, 0f, 0f), Is.Null);
        Assert.That(c.Add(0f, 2500f, 0f, 0f), Is.Null);
        c.Add(150f, 2500f, 0f, 0f);
        float best = Height;
        Assert.That(c.Best(0f, 0f, Height, ref best), Is.False, "under the player height");
        Assert.That(best, Is.EqualTo(Height));
    }

    /// <summary>Along the edge of the range, weaving over it, and with the boss itself stepping to and fro.</summary>
    [TestCase(20f, 0f)]
    [TestCase(100f, 0f)]
    [TestCase(20f, 80f)]
    public void AlongTheEdgeOfTheRangeTheCameraDoesNotSwing(float weave, float bossSteps)
    {
        var s = new Sim();
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int f = 0; f < 1800; f++)
        {
            float a = f * 350f / 60f / 2500f, r = 2500f + weave * MathF.Sin(f * 0.21f);
            s.Own = new Vector3(r * MathF.Cos(a), 0, r * MathF.Sin(a));
            boss.Move(bossSteps * MathF.Sin(f * 0.05f), 0f);
            s.Frame();
        }
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f));
        Assert.That(s.Turns, Is.Zero, "direction changes of the distance");
        Assert.That(s.Moved, Is.EqualTo(500f).Within(0.1f), "only the one glide out");
    }

    [Test]
    public void TheGlideLastsAsLongAtAnyFrameRateAndWhileThePlayerWalks()
    {
        float At(int fps, float seconds, float walk)
        {
            var s = new Sim();
            var boss = s.Npcs.Add(600f, 1e6f, 0f, 0f);
            s.Frame(1f / fps);
            for (int f = 1; f <= (int)(fps * seconds); f++) { s.Own += new Vector3(walk / fps, 0, 0); s.Frame(1f / fps); }
            return s.Zoom.Distance;
        }
        foreach (float walk in new[] { 0f, 350f, -350f })
            foreach (int fps in new[] { 30, 60, 144, 240 })
                Assert.That(At(fps, 0.2f, walk), Is.EqualTo(At(60, 0.2f, 0f)).Within(12f), $"{fps} fps, walk {walk}");   // within half a 60 fps step
    }

    [Test]
    public void AHitchIsNoJump()
    {
        var s = new Sim();
        s.Npcs.Add(600f, 2500f, 0f, 0f);
        s.Frame();
        s.Biggest = 0;
        s.Frame(1f);
        Assert.That(s.Biggest, Is.InRange(1f, Step(s.Zoom, NpcScale) * 4f + 0.01f), "one second long frame moves as 1/15 s");
    }

    /// <summary>The wider zoom option: out to 2200 here. The pull is as far as the original's, never inwards.</summary>
    [TestCase(1100f, 1600f, 1100f)]   // at the original's farthest: out as far as the original
    [TestCase(1450f, 1600f, 1450f)]   // between: out to the original's place, then back to the player's own
    [TestCase(1800f, 1800f, 1800f)]   // already farther than the original goes: nothing moves
    [TestCase(2200f, 2700f, 2200f)]   // at the wide limit: the extra on top of it
    [TestCase(2400f, 2700f, 2400f)]
    public void AWiderZoomIsNeverPulledInwards(float own, float near, float after)
    {
        var s = new Sim();
        s.Zoom.ZoomOutScale = 2f;
        s.Zoom.SetView(own, null);
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        float least = own;
        for (int i = 0; i < 200; i++) { s.Frame(); least = MathF.Min(least, s.Zoom.Distance); }
        Assert.That(s.Zoom.Distance, Is.EqualTo(near));
        Assert.That(least, Is.EqualTo(own), "never nearer while the boss is there");
        s.Npcs.Remove(boss);
        for (int i = 0; i < 200; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(after));
        // a second boss during the way back keeps the player's own place
        s.Zoom.SetView(own, null);
        boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 200; i++) s.Frame();
        s.Npcs.Remove(boss);
        for (int i = 0; i < 5; i++) s.Frame();
        boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 200; i++) s.Frame();
        s.Npcs.Remove(boss);
        for (int i = 0; i < 200; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(after), "after a second boss");
    }

    [Test]
    public void TheWiderZoomChosenByHandNearABossStays()
    {
        var s = new Sim();
        s.Zoom.ZoomOutScale = 2f;
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Frame(wheel: -1);
        s.UntilStill();
        float own = s.Zoom.Distance;
        Assert.That(own, Is.GreaterThan(Far + 500f));
        s.Npcs.Remove(boss);
        for (int i = 0; i < 200; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(own));
    }

    /// <summary>The zoom the player had comes back exactly, for every distance the original pulls out from, also after a second and
    /// a larger boss and with one coming in the way back. A view zoomed in near the boss is not pushed out as it leaves.</summary>
    [TestCase(1100f)]
    [TestCase(1150f)]
    [TestCase(1234.5f)]
    [TestCase(1300f)]
    public void TheZoomThePlayerHadComesBackExactly(float own)
    {
        var s = new Sim();
        s.Frame();
        s.Zoom.SetView(own, null);
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        var bigger = s.Npcs.Add(600f, 2500f, 0f, 0f);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 600f));
        s.Npcs.Remove(bigger);
        s.Npcs.Remove(boss);
        for (int i = 0; i < 6; i++) s.Frame();
        boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Npcs.Remove(boss);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(own));

        boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Zoom.SetView(own, null);   // by hand, near the boss
        s.Npcs.Remove(boss);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(own));
    }

    /// <summary>A boss that comes while the player's zoom-in is still under way does not turn it round.</summary>
    [TestCase(1)]
    [TestCase(2)]
    public void AZoomInUnderWayIsNotPulledOut(int framesBefore)
    {
        float Run(bool withBoss)
        {
            var s = new Sim();
            s.Frame();
            s.Zoom.SetView(1300f, null);
            s.Zoom.PassFarthest = true;
            for (int i = 0; i < 90; i++)
            {
                if (withBoss && i == framesBefore) s.Npcs.Add(500f, 2500f, 0f, 0f);
                s.Frame(wheel: i < 2 ? 1 : 0);
            }
            return s.Zoom.Distance;
        }
        Assert.That(Run(false), Is.LessThan(Far), "the zoom ends under the farthest");
        Assert.That(Run(true), Is.EqualTo(Run(false)));
    }

    /// <summary>With the wider zoom option a zoom-out already past the place the boss asks for is not cut short by it.</summary>
    [Test]
    public void AWiderZoomOutUnderWayIsNotCutShort()
    {
        float Run(bool withBoss)
        {
            var s = new Sim();
            s.Frame();
            s.Zoom.ZoomOutScale = 2f;
            s.Zoom.SetView(1800f, null);
            s.Frame(wheel: -1);
            s.Frame();
            if (withBoss) s.Npcs.Add(500f, 2500f, 0f, 0f);
            s.UntilStill();
            return s.Zoom.Distance;
        }
        Assert.That(Run(false), Is.GreaterThan(1850f));
        Assert.That(Run(true), Is.EqualTo(Run(false)));
    }

    /// <summary>The zoom-out held at the limit does not hold the glide back.</summary>
    [Test]
    public void AZoomOutHeldAtTheLimitGlidesOn()
    {
        var s = new Sim();
        s.ToTheLimit();
        for (int i = 0; i < 60; i++) s.Frame(wheel: -1);
        s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 60; i++) s.Frame(wheel: -1);
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f));
    }

    /// <summary>A zoom key held for one frame at 500 fps pushes less than a coast needs: the glide back goes on after it.</summary>
    [Test]
    public void ATouchOfTheZoomKeyAtAHighFrameRateDoesNotStrandTheView()
    {
        const float dt = 1f / 500f;
        var s = new Sim();
        var boss = s.Npcs.Add(600f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Npcs.Remove(boss);
        for (int i = 0; i < 20; i++) s.Frame(dt);
        s.Frame(dt, zoom: 1);
        s.UntilStill(dt);
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + Height), "the player's own zoom ended the way back to the old one: the limit");
    }

    /// <summary>A boss that jumps out of its range and back, at a high, a normal and a very low frame rate: the view follows
    /// with the glide's own steps only and ends where it was.</summary>
    [TestCase(1f / 240f)]
    [TestCase(1f / 60f)]
    [TestCase(1f / 5f)]
    public void ABossThatTeleportsNeverMakesTheViewJump(float dt)
    {
        var s = new Sim();
        s.Frame(dt);
        var boss = s.Npcs.Add(500f, 1500f, 0f, 0f);
        for (int jump = 0; jump < 10; jump++)
        {
            for (float t = 0; t < 0.4f; t += dt) s.Frame(dt);
            boss.Move(jump % 2 == 0 ? 9000f : 0f, 0f);
        }
        s.Npcs.Remove(boss);
        s.UntilStill(dt);
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far));
        Assert.That(s.Biggest, Is.LessThanOrEqualTo(Step(s.Zoom, NpcScale) * MathF.Min(dt, 1f / 15f) * 60f + 0.01f));
    }

    /// <summary>The largest step of a slow frame whose view is blocked once: two passes, each at most 1/15 s of the glide
    /// (vfunc_8's nLoop, targetcameramode.cpp:296-299), the second without the decay. At the props' speed and the farthest
    /// zoom's 30 degrees that is 4 * (18 + 20) / 1.323 = 114.8, which over a frame of 103 ms reads as 18.5 per 60 fps frame.</summary>
    [Test]
    public void ABlockedPassInASlowFrameIsASecondStep()
    {
        var s = new Sim();
        s.Props.Add(600f, 150f, 0f, 0f);
        s.Frame();
        float before = s.Zoom.Distance;
        s.BlockOnce = true;
        s.Frame(0.1034f);
        float unit = MathF.Sqrt(1f + MathF.Pow(MathF.Cos(s.Zoom.PitchOf(Far)), 2));
        Assert.That(s.Zoom.Distance - before, Is.EqualTo(4f * (18f + 20f) / unit).Within(0.1f));
    }

    [Test]
    public void AZoomInByHandEndsTheGlide()
    {
        var s = new Sim();
        s.Npcs.Add(600f, 2500f, 0f, 0f);
        for (int i = 0; i < 6; i++) s.Frame();
        float at = s.Zoom.Distance;
        Assert.That(at, Is.GreaterThan(Far));
        for (int i = 0; i < 90; i++) s.Frame(wheel: i is 0 or 30 ? 1 : 0);
        Assert.That(s.Zoom.Distance, Is.LessThan(Far), "the player's zoom wins");
        Assert.That(s.Zoom.GlideTo, Is.Null);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void AZoomByHandOnTheWayBackNeverJumpsAndEndsAtTheLimit(int wheel)
    {
        var s = new Sim();
        var boss = s.Npcs.Add(600f, 2500f, 0f, 0f);
        s.UntilStill();
        s.Npcs.Remove(boss);
        for (int i = 0; i < 4; i++) s.Frame();
        s.Biggest = 0;
        for (int i = 0; i < 200; i++) s.Frame(wheel: i == 0 ? wheel : 0);
        Assert.That(s.Zoom.Distance, Is.LessThanOrEqualTo(Far + Height));
        if (wheel < 0) Assert.That(s.Zoom.Distance, Is.EqualTo(Far), "swallowed: back to the zoom the player had");
        Assert.That(s.Biggest, Is.LessThan(40f), "the largest step of a frame");
    }

    [Test]
    public void ABlockedViewPushesOnlyToTheLimit()
    {
        var s = new Sim();
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        s.BlockedView = true;
        s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f));
        s.Npcs.Remove(boss);
        for (int i = 0; i < 5; i++) s.Frame();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + Height), "back, then pushed out to the limit");
        s.BlockedView = false;
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + Height));
    }

    /// <summary>While a cut scene, the photo mode, the home camera or another mode runs, the follow camera has no frame: the change
    /// waits and glides after the return.</summary>
    [Test]
    public void AChangeUnderAnotherModeGlidesAfterTheReturn()
    {
        var s = new Sim();
        s.Frame();
        var boss = s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 120; i++) s.Frame(followRuns: false);
        Assert.That((s.Zoom.Distance, s.Zoom.ExtraDistance), Is.EqualTo((Far, Height)));
        s.Zoom.Enter();
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f));
        Assert.That(s.Biggest, Is.LessThanOrEqualTo(Step(s.Zoom, NpcScale) + 0.01f));
        s.Npcs.Remove(boss);
        for (int i = 0; i < 120; i++) s.Frame(followRuns: false);
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f));
        s.Zoom.Enter();
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far));
    }

    [Test]
    public void AFieldLoadAndARetargetEndTheGlide()
    {
        var s = new Sim();
        s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 4; i++) s.Frame();
        Assert.That(s.Zoom.GlideTo, Is.EqualTo(Far + 500f));
        s.Zoom.Reset();
        Assert.That((s.Zoom.GlideTo, s.Zoom.Distance), Is.EqualTo(((float?)null, Far)));
        s = new Sim();
        s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 4; i++) s.Frame();
        s.Zoom.ExtraDistance = Height;             // vfunc_24 (targetcameramode.cpp:373)
        s.Zoom.SetView(s.Zoom.MaxZoom, null);
        Assert.That((s.Zoom.GlideTo, s.Zoom.Distance), Is.EqualTo(((float?)null, Far)));
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 500f), "the boss is still there: the next frames glide again");
    }

    [Test]
    public void TheConstructionGuidesFartherLimitTakesTheGlideAlong()
    {
        var s = new Sim();
        s.Npcs.Add(500f, 2500f, 0f, 0f);
        for (int i = 0; i < 4; i++) s.Frame();
        s.Zoom.SetMaxZoom(1500f);
        s.Zoom.Push(-70f);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.GreaterThanOrEqualTo(1500f).And.LessThanOrEqualTo(2000f));
        s.Zoom.SetMaxZoom(Far);
        s.Zoom.Push(70f);
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.InRange(Far, Far + 500f));
    }

    /// <summary>GetPlayerHeight is read each frame (:9690): the field's own extra distance counts from the frame the own pc goes
    /// into cube mode until it leaves it.</summary>
    [Test]
    public void CubeModesExtraDistanceComesAndGoes()
    {
        var s = new Sim();
        s.Frame();
        s.BaseHeight = 1200f;
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far + 1200f));
        s.BaseHeight = Height;
        s.UntilStill();
        Assert.That(s.Zoom.Distance, Is.EqualTo(Far));
    }

    [Test]
    public void TheAngleSetByHandStaysThroughTheGlide()
    {
        var s = new Sim();
        s.Frame();
        s.Zoom.Pitch = 0.5f;
        s.Npcs.Add(500f, 2500f, 0f, 0f);
        s.UntilStill();
        Assert.That(s.Zoom.PlacedPitch, Is.EqualTo(0.5f));
    }

    [Test]
    public void NothingIsMeasuredOrAllocatedWhileNothingMoves()
    {
        var s = new Sim();
        for (int i = 0; i < 100; i++) s.Npcs.Add(300f + i, 2500f, i * 10f, 0f);
        s.UntilStill();
        for (int i = 0; i < 5; i++) s.Frame();
        long measured = s.Npcs.Measured;
        long bytes = Alloc.Least(() => { for (int i = 0; i < 1000; i++) s.Frame(); });
        Assert.That(s.Npcs.Measured, Is.EqualTo(measured), "distances measured in 1000 still frames");
        Assert.That(bytes, Is.Zero);
        // 100 of them, the player walking: each frame measures what can still win, without allocating
        bytes = Alloc.Least(() => { for (int i = 0; i < 1000; i++) { s.Own += new Vector3(0.01f, 0, 0); s.Frame(); } });
        Assert.That(bytes, Is.Zero);
        float best = Height;
        long t = Stopwatch.GetTimestamp();
        for (int i = 0; i < 100_000; i++) { best = Height; s.Npcs.Best(i * 0.001f, 0f, 399f, ref best); }
        double ns = Stopwatch.GetElapsedTime(t).TotalNanoseconds / 100_000;
        t = Stopwatch.GetTimestamp();
        for (int i = 0; i < 100_000; i++) { best = Height; s.Npcs.Best(0f, 0f, 399f, ref best); }
        TestContext.Out.WriteLine($"100 sources: {ns:F0} ns a frame walking, {Stopwatch.GetElapsedTime(t).TotalNanoseconds / 100_000:F0} ns standing");
        Assert.That(best, Is.EqualTo(399f));
    }
}
