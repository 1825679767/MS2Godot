using System.Numerics;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The mount and glide framing (MountGlideFraming, the [camera] mount_glide_camera option): nothing on foot or on a
/// small mount, a capped pull back and raise on a tall one, a steeper and farther view on a glide, eased the same at any
/// frame rate, never past the farthest zoom.</summary>
public class MountGlideFramingTests
{
    static readonly int[] Rates = { 30, 60, 144, 400 };

    [Test]
    public void OnFootAndSmallMountsAreTheOriginal()
    {
        foreach (float h in new[] { 0f, 100f, 105f })
        {
            MountGlideFraming.Aim(h, false, out float s, out float r, out float d);
            Assert.That((s, r, d), Is.EqualTo((1f, 0f, 0f)), $"{h}");
        }
        var f = new MountGlideFraming();
        for (int i = 0; i < 100; i++) f.Step(100f, false, 1 / 60f);
        Assert.That(f.Idle, Is.True);
        var look = new Vector3(10, 20, 30); var off = new Vector3(300, 250, -400);
        f.Apply(look, off, 900f, out var l, out var e);
        Assert.That(l, Is.EqualTo(look));
        Assert.That(e, Is.EqualTo(look + off));
    }

    [Test]
    public void TallMountsPullBackAndRaiseWithinTheirCaps()
    {
        MountGlideFraming.Aim(180f, false, out float s, out float r, out float d);
        Assert.That(s, Is.EqualTo(1.075f).Within(1e-5f));
        Assert.That(r, Is.EqualTo(26.25f).Within(1e-4f));
        Assert.That(d, Is.Zero);
        MountGlideFraming.Aim(900f, false, out s, out r, out _);
        Assert.That(s, Is.EqualTo(1f + MountGlideFraming.MountScaleMax));
        Assert.That(r, Is.EqualTo(MountGlideFraming.MaxRaise));
    }

    [Test]
    public void AGlideIsFartherAndSteeper()
    {
        var f = new MountGlideFraming();
        for (int i = 0; i < 400; i++) f.Step(0f, true, 1 / 60f);
        Assert.That(f.Scale, Is.EqualTo(MountGlideFraming.GlideScale));
        // the eye 500 out and 500 up: 45 degrees from the up axis
        var off = new Vector3(0, 500, -500);
        f.Apply(Vector3.Zero, off, 2000f, out var l, out var e);
        float ground = MathF.Sqrt(e.X * e.X + e.Z * e.Z);
        Assert.That(ground, Is.EqualTo(575f).Within(1e-2f));
        Assert.That(MathF.Atan2(ground, e.Y) * 180 / MathF.PI, Is.EqualTo(39f).Within(1e-3f));
        Assert.That(l, Is.EqualTo(Vector3.Zero));
    }

    /// <summary>The framed ground distance stays within the farthest manual zoom; a zoom already past it (a pulled-out
    /// trigger handoff) is not pulled further.</summary>
    [Test]
    public void NeverPastTheFarthestZoom()
    {
        var f = new MountGlideFraming();
        for (int i = 0; i < 400; i++) f.Step(0f, true, 1 / 60f);
        f.Apply(Vector3.Zero, new Vector3(0, 300, -900), 950f, out _, out var e);
        Assert.That(MathF.Sqrt(e.X * e.X + e.Z * e.Z), Is.EqualTo(950f).Within(1e-2f));
        f.Apply(Vector3.Zero, new Vector3(0, 300, -1000), 950f, out _, out e);
        Assert.That(MathF.Sqrt(e.X * e.X + e.Z * e.Z), Is.EqualTo(1000f).Within(1e-2f));
    }

    /// <summary>A boss that pulls the camera back (TargetCameraZoom.SetExtra) moves the framed eye no faster than the glide: its
    /// farthest zoom, which grows at once, is not the framing's.</summary>
    [TestCase(1100f)]
    [TestCase(1300f)]
    public void ABossInRangeDoesNotJumpTheFraming(float own)
    {
        var f = new MountGlideFraming();
        f.Snap(400f, false);
        var zoom = new Ms2.Formats.World.TargetCameraZoom { Setting = new Ms2.Formats.World.FieldCamera() };
        zoom.Reset();
        zoom.SetView(own, null);
        var view = new Still();
        float last = 0, most = 0, first = 0, glide = 0;
        for (int i = 0; i < 300; i++)
        {
            float d = zoom.Distance;
            zoom.Update(Vector3.Zero, 1f, 1f / 60f, 0, view);
            glide = MathF.Max(glide, MathF.Abs(zoom.Distance - d));
            f.Apply(zoom.Look.Value, zoom.PlacedEye.Value - zoom.Look.Value, zoom.FramingFarthest(200f), out var look, out var eye);
            float ground = Ms2.Formats.World.TargetCameraZoom.Planar(eye, look);
            if (i == 0) first = ground; else most = MathF.Max(most, MathF.Abs(ground - last));
            last = ground;
            zoom.SetExtra(i is > 10 and < 150 ? 600f : 200f, 200f, 3f);
            if (i == 149) Assert.That(ground, Is.EqualTo(1700f).Within(0.01f), "out with the boss");
        }
        Assert.That(glide, Is.GreaterThan(10f));
        Assert.That(most, Is.LessThanOrEqualTo(glide * MountGlideFraming.MountScaleMax + glide + 0.01f), "the framed eye's largest step");
        Assert.That(last, Is.EqualTo(first).Within(0.01f), "back where it was");
    }

    sealed class Still : Ms2.Formats.World.ITargetCameraView { public bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt) => false; }

    /// <summary>Eased by the clock: at 30, 60, 144 and 400 fps the share of the way at 0.35 s is the same (about 95%), and
    /// off again it comes back to exactly the original.</summary>
    [Test]
    public void EasesTheSameAtEveryFrameRate()
    {
        float? first = null;
        foreach (int fps in Rates)
        {
            var f = new MountGlideFraming();
            float dt = 1f / fps;
            int n = (int)MathF.Round(0.35f * fps);
            for (int i = 0; i < n; i++) f.Step(0f, true, dt);
            float share = (f.Scale - 1f) / (MountGlideFraming.GlideScale - 1f);
            Assert.That(share, Is.EqualTo(1f - MathF.Exp(-n * dt / MountGlideFraming.Tau)).Within(1e-4f), $"{fps} fps");
            Assert.That(share, Is.InRange(0.94f, 0.96f), $"{fps} fps");
            first ??= share;
            Assert.That(share, Is.EqualTo(first.Value).Within(0.01f), $"{fps} fps same as 30");
            for (int i = 0; i < 10 * fps; i++) f.Step(0f, false, dt);
            Assert.That(f.Idle, Is.True, $"{fps} fps back to the original");
        }
    }

    [Test]
    public void SnapJumpsWithoutEasing()
    {   // a warp, death or revival: the framing is at its aim at once, and a snap to nothing is the original's camera
        var f = new MountGlideFraming();
        f.Snap(300f, true);
        MountGlideFraming.Aim(300f, true, out float s, out float r, out float d);
        Assert.That((f.Scale, f.Raise, f.Drop), Is.EqualTo((s, r, d)));
        f.Step(300f, true, 1 / 60f);
        Assert.That((f.Scale, f.Raise, f.Drop), Is.EqualTo((s, r, d)), "a frame after a snap stays at the aim");
        f.Snap(0f, false);
        Assert.That(f.Idle, Is.True);
    }

    [Test]
    public void AFrameAllocatesNothing()
    {
        var f = new MountGlideFraming();
        float sink = 0;
        for (int i = 0; i < 100; i++) sink += Step(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) sink += Step(i);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        Assert.That(sink, Is.Not.NaN);

        float Step(int i)
        {
            f.Step(i % 300, i % 500 < 250, 1 / 144f);
            f.Apply(new Vector3(i, 0, 0), new Vector3(400, 200, -300), 900f, out var l, out var e);
            return l.Y + e.X;
        }
    }
}
