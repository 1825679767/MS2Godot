using System.Numerics;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Camera FOV slider, wider zoom-out ceiling, and ultrawide 21:9 / 32:9 fixes (backdrop, HUD safe-zone, blocked check).</summary>
public class CameraExtensionTests
{
    sealed class OpenView : ITargetCameraView
    {
        public bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt) => false;
    }

    [Test]
    public void ExtraFovOffsetZeroMatchesClientAndAppliesClampedRange()
    {
        var cam = new GameOption.Camera { CameraFovStep = 100 };
        var fd = new FieldData { Camera = new FieldCamera { FovDeg = 40f } };
        Assert.That(CameraOptions.FieldFov(fd, cam, false, 0), Is.EqualTo(CameraOptions.FieldFov(fd, cam, false)));
        Assert.That(CameraOptions.FieldFov(fd, cam, false, 15), Is.EqualTo(55f));
        Assert.That(CameraOptions.FieldFov(fd, cam, false, -15), Is.EqualTo(25f));
        Assert.That(CameraOptions.ApplyExtraFov(80f, 45), Is.EqualTo(CameraOptions.MaxFinalFovDeg));
        Assert.That(CameraOptions.ApplyExtraFov(20f, -15), Is.EqualTo(CameraOptions.MinFinalFovDeg));
    }

    [Test]
    public void TargetCameraZoomExtendsFarthestRangeAndKeepsLookHeightBounded()
    {
        var z = new TargetCameraZoom
        {
            Setting = new FieldCamera { Distance = 1000f, VAngleDeg = 45f, ZoomInHeightOffset = 80f, ZoomOutHeightOffset = 120f },
            ExtraDistance = 200f,
            ZoomOutScale = 2.0f,
        };
        z.Reset();
        // Original max was 1000 + 200 = 1200; at 2.0x it reaches 2000 + 200 = 2200.
        z.SetView(2150f, null);
        Assert.That(z.Distance, Is.EqualTo(2150f));
        z.Place(Vector3.Zero, z.Distance, 0f, out _, out var look, out _);
        Assert.That(look.Y, Is.EqualTo(120f).Within(1e-3f), "look height clamps at ZoomOutHeightOffset when extended");

        // At default 1.0x, clamps at original 1200.
        var orig = new TargetCameraZoom
        {
            Setting = z.Setting,
            ExtraDistance = 200f,
            ZoomOutScale = 1.0f,
        };
        orig.Reset();
        orig.SetView(2150f, null);
        Assert.That(orig.Distance, Is.EqualTo(1200f));
    }

    [Test]
    public void HomeCameraModeExtendsZoomOutRange()
    {
        var h = new HomeCameraMode { Setting = new FieldCamera { Distance = 1000f }, ExtraDistance = 200f, ZoomOutScale = 2.0f };
        h.Enter(new Vector3(0, -1, 0.5f), Vector3.UnitZ, Vector3.Zero);
        var view = new OpenView();
        for (int i = 0; i < 120; i++) h.Update(Vector3.Zero, 1f / 60f, -1, view);
        Assert.That(h.Distance, Is.GreaterThan(1500f));
    }

    [Test]
    public void UltrawideBackdropNeverLeavesBlackBarOn21By9Or32By9()
    {
        // 16:9 stays identical to retail
        Assert.That(FieldBackground.ResizeScroll(1280, 720), Is.EqualTo((1392.0, 1440.0)));
        Assert.That(FieldBackground.ResizeScroll(1920, 1080), Is.EqualTo((2088.0, 2160.0)));

        // 21:9 and 32:9 at <= 2320w previously returned width < stageWidth (leaving a black bar on the right)
        foreach (var (w, h) in new[] { (1920u, 810u), (2240u, 960u), (1920u, 540u), (2560u, 1080u), (3440u, 1440u), (3840u, 1080u), (5120u, 1440u) })
        {
            var (cw, ch) = FieldBackground.ResizeScroll(w, h);
            Assert.That(cw, Is.GreaterThanOrEqualTo(w), $"{w}x{h} backdrop width must cover stage");
            Assert.That(ch, Is.GreaterThanOrEqualTo(h), $"{w}x{h} backdrop height must cover stage");
        }
    }

    [Test]
    public void UltrawideHudSafeRectAndBlockedCheckAspect()
    {
        // Full (default 0): unchanged
        Assert.That(CameraOptions.HudSafeRect(5120, 1440, 0), Is.EqualTo((0f, 5120f)));
        // 32:9 clamped to 16:9 -> centered 2560w (offset 1280)
        var (ox16, w16) = CameraOptions.HudSafeRect(5120, 1440, 16);
        Assert.That(w16, Is.EqualTo(2560f));
        Assert.That(ox16, Is.EqualTo(1280f));
        // 32:9 clamped to 21:9 -> centered 3360w (offset 880)
        var (ox21, w21) = CameraOptions.HudSafeRect(5120, 1440, 21);
        Assert.That(w21, Is.EqualTo(3360f));
        Assert.That(ox21, Is.EqualTo(880f));
        // 16:9 window unaffected by 16:9 or 21:9 clamp
        Assert.That(CameraOptions.HudSafeRect(1920, 1080, 16), Is.EqualTo((0f, 1920f)));
        Assert.That(CameraOptions.HudSafeRect(1920, 1080, 21), Is.EqualTo((0f, 1920f)));

        // BlockedCheckAspect preserves 16:9 & narrower, caps 21:9/32:9 at 16:9
        Assert.That(CameraOptions.BlockedCheckAspect(4f / 3f), Is.EqualTo(4f / 3f).Within(1e-5f));
        Assert.That(CameraOptions.BlockedCheckAspect(16f / 9f), Is.EqualTo(16f / 9f).Within(1e-5f));
        Assert.That(CameraOptions.BlockedCheckAspect(32f / 9f), Is.EqualTo(16f / 9f).Within(1e-5f));
    }

    [Test]
    public void BlockedCheckHalfExtentsAvoidsTan90AsymptoteAndMatchesRetailAtZeroOffset()
    {
        const float near = 10f;
        const float asp = 16f / 9f;

        // Default offset 0: bit-for-bit retail tan(modeFov)
        var (hw0, hh0) = CameraOptions.BlockedCheckHalfExtents(45f, 45f, 0, asp, near);
        float retailTan = MathF.Tan(45f * (MathF.PI / 180f));
        Assert.That(hh0, Is.EqualTo(near * retailTan));
        Assert.That(hw0, Is.EqualTo(near * retailTan * asp));

        // Experimental +45 offset pushing modeFov to 90 deg must use un-offset baseModeFov (45 deg), not tan(90 deg) = -2.28e7
        var (hw90, hh90) = CameraOptions.BlockedCheckHalfExtents(90f, 45f, 45, asp, near);
        Assert.That(hh90, Is.EqualTo(hh0));
        Assert.That(hw90, Is.EqualTo(hw0));
        Assert.That(float.IsFinite(hh90) && hh90 > 0f && hh90 < 100f, Is.True);

        // Even extreme baseModeFov=90 with offset != 0 stays clamped, positive, and finite
        var (hwExt, hhExt) = CameraOptions.BlockedCheckHalfExtents(90f, 90f, 45, asp, near);
        Assert.That(float.IsFinite(hhExt) && hhExt > 0f && hhExt < 100f, Is.True);
        Assert.That(float.IsFinite(hwExt) && hwExt > 0f && hwExt < 200f, Is.True);
    }

    [Test]
    public void HomeCameraClampDistancePullsCameraInWhenZoomOutScaleShrinks()
    {
        var h = new HomeCameraMode { Setting = new FieldCamera { Distance = 1000f }, ExtraDistance = 200f, ZoomOutScale = 2.0f };
        h.Enter(new Vector3(0, -1, 0.5f), Vector3.UnitZ, Vector3.Zero);
        var view = new OpenView();
        for (int i = 0; i < 120; i++) h.Update(Vector3.Zero, 1f / 60f, -1, view);
        Assert.That(h.Distance, Is.GreaterThan(1500f));

        // Shrinking ZoomOutScale back to 1.0 and calling ClampDistance pulls Distance to MaxZoom + ExtraDistance = 1200
        h.ZoomOutScale = 1.0f;
        h.ClampDistance();
        Assert.That(h.Distance, Is.EqualTo(1200f).Within(1e-4f));
    }
}
