using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The camera on the own construction guide (CGuideObject::vfunc_127 / vfunc_128, cubecraft_1.cpp:457-473; MyPC::FocusConstructionGuideCamera
/// and FUN_14152a700, mypc.cpp:3800-3858).</summary>
public class GuideCameraFocusTests
{
    [Test]
    public void AMadeGuideTakesTheCameraWithoutSnapInTheFollowMode()
    {
        var f = new GuideCameraFocus();
        var guide = new object();
        Assert.That(f.Tick(null, false, 2, out _), Is.EqualTo(GuideCameraFocus.Step.None));
        Assert.That(f.Tick(guide, false, 2, out bool snap), Is.EqualTo(GuideCameraFocus.Step.Focus));
        Assert.That(snap, Is.False);
        Assert.That(f.Focused, Is.SameAs(guide));
        Assert.That(f.Tick(guide, true, 2, out _), Is.EqualTo(GuideCameraFocus.Step.None));
    }

    [Test]
    public void TheCameraFliesBackFromTheGuideOnlyInTheFollowMode()
    {
        // mypc.cpp:3837-3850: (the pc's place - the guide's).Length() / ConstructionGuideCamVelocity
        var f = new GuideCameraFocus();
        var pc = new System.Numerics.Vector3(100f, 200f, 300f);
        var guide = pc + new System.Numerics.Vector3(900f, 0f, 1200f);
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Return, true, pc, guide), Is.EqualTo(1f).Within(1e-5f), "1500 units at 1500");
        f.GuideVelocity = 500f;
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Return, true, pc, guide), Is.EqualTo(3f).Within(1e-5f));
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Return, false, pc, guide), Is.Zero, "the other modes are snapped");
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Focus, true, pc, guide), Is.Zero, "FocusConstructionGuideCamera has no fly-by");
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Return, true, pc, pc), Is.Zero);
        f.GuideVelocity = 0f;
        Assert.That(f.FlyBackSeconds(GuideCameraFocus.Step.Return, true, pc, guide), Is.Zero);
    }

    [Test]
    public void InTheHomeCameraTheGuideIsSnappedTo()
    {
        var f = new GuideCameraFocus();
        Assert.That(f.Tick(new object(), false, 0x11, out bool snap), Is.EqualTo(GuideCameraFocus.Step.Focus));
        Assert.That(snap, Is.True);
    }

    [Test]
    public void AGoneGuideGivesTheCameraBackOnlyWhileItIsTheTarget()
    {
        var f = new GuideCameraFocus();
        var guide = new object();
        f.Tick(guide, false, 2, out _);
        Assert.That(f.Tick(null, true, 2, out bool snap), Is.EqualTo(GuideCameraFocus.Step.Return));
        Assert.That(snap, Is.False);
        Assert.That(f.Focused, Is.Null);

        f.Tick(guide, false, 2, out _);
        // something else took the camera (a trigger camera, a ride seat): the guide's removal leaves it there
        Assert.That(f.Tick(null, false, 2, out _), Is.EqualTo(GuideCameraFocus.Step.None));
        Assert.That(f.Focused, Is.Null);
    }

    [Test]
    public void AReplacedGuideGoesFirstAndTheNewOneIsFocusedNext()
    {
        var f = new GuideCameraFocus();
        var a = new object();
        var b = new object();
        f.Tick(a, false, 2, out _);
        Assert.That(f.Tick(b, true, 2, out _), Is.EqualTo(GuideCameraFocus.Step.Return));
        Assert.That(f.Tick(b, false, 2, out _), Is.EqualTo(GuideCameraFocus.Step.Focus));
        Assert.That(f.Focused, Is.SameAs(b));
    }

    sealed class OpenView : Ms2.Formats.World.ITargetCameraView
    {
        public bool Show(System.Numerics.Vector3 eye, System.Numerics.Vector3 look, System.Numerics.Vector3 offset, float dt) => false;
    }

    static void Apply(Ms2.Formats.World.TargetCameraZoom z, (float Farthest, float Velocity) step)
    {
        z.SetMaxZoom(step.Farthest);
        z.Push(step.Velocity);
    }

    // FocusConstructionGuideCamera in the follow mode: the farthest zoom goes to ConstructionGuideCamDistance and the zoom
    // velocity -ConstructionGuideCamZoomVelocity coasts the camera out until it crosses it; FUN_14152a700 coasts it back in
    // to the field's distance. The angle follows the new farthest zoom, so at 1500 it is the field's vangle.
    [Test]
    public void TheGuideCameraCoastsOutToTheGuideDistanceAndBackToTheFields()
    {
        var f = new GuideCameraFocus();
        var cam = new Ms2.Formats.World.FieldCamera();
        var z = new Ms2.Formats.World.TargetCameraZoom { Setting = cam };
        z.Reset();
        var view = new OpenView();
        var at = new System.Numerics.Vector3(-6750f, 2251f, 4050f);
        float yaw = (cam.HAngleDeg + 180f) * MathF.PI / 180f;
        z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.Distance, Is.EqualTo(1100f));

        Apply(z, f.Zoom(GuideCameraFocus.Step.Focus, cam.Distance));
        Assert.That(z.MaxZoom, Is.EqualTo(1500f));
        for (int i = 0; i < 120; i++) z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.Distance, Is.EqualTo(1500f).Within(0.01f));
        Assert.That(z.Velocity, Is.EqualTo(0f));
        Assert.That(z.PlacedPitch * 180f / MathF.PI, Is.EqualTo(cam.VAngleDeg).Within(0.01f));
        Assert.That(cam.Distance, Is.EqualTo(1100f), "the field's camera itself is not changed");

        Apply(z, f.Zoom(GuideCameraFocus.Step.Return, cam.Distance));
        for (int i = 0; i < 120; i++) z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.MaxZoom, Is.EqualTo(1100f));
        Assert.That(z.Distance, Is.EqualTo(1100f).Within(0.01f));
    }

    // A return while the free camera (or a trigger camera) is up puts the follow camera back at the field's farthest zoom
    // and view (a deviation: the client's follow mode keeps the guide distance until the next map entry).
    [Test]
    public void AReturnUnderTheFreeCameraPutsTheFollowCamerasFarthestZoomBack()
    {
        var f = new GuideCameraFocus();
        var cam = new Ms2.Formats.World.FieldCamera();
        var (z, at, yaw, view) = Follow(cam);

        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: true);
        for (int i = 0; i < 120; i++) z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.Distance, Is.EqualTo(1500f).Within(0.01f));

        // the free camera is up: the follow camera does not update and takes no velocity
        f.ApplyZoom(GuideCameraFocus.Step.Return, cam.Distance, z, null, followActive: false);
        Assert.That(z.Velocity, Is.EqualTo(0f), "no zoom velocity outside the follow mode");

        // the free camera ends: the follow camera is back at the field's farthest zoom and view
        Assert.That(z.MaxZoom, Is.EqualTo(cam.Distance));
        Assert.That(z.Distance, Is.EqualTo(cam.Distance));
        for (int i = 0; i < 120; i++) z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.Distance, Is.EqualTo(cam.Distance).Within(0.01f));
    }

    // A focus while another mode is up moves only that mode's farthest zoom (FUN_140af9b40 = m_spMode->vfunc_16): the follow
    // mode is one object the client goes back to with no copy, so it keeps the field's.
    [Test]
    public void AFocusUnderTheFreeCameraLeavesTheFollowCameraAlone()
    {
        var f = new GuideCameraFocus();
        var cam = new Ms2.Formats.World.FieldCamera();
        var (z, _, _, _) = Follow(cam);
        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: false);
        Assert.That(z.MaxZoom, Is.EqualTo(cam.Distance));
        Assert.That(z.Distance, Is.EqualTo(cam.Distance));
        Assert.That(z.Velocity, Is.EqualTo(0f));
    }

    // The home camera is made from the current mode and copies its farthest zoom (camera.cpp:2157, cameramode.cpp:84-88, :285),
    // so opened while the follow camera is on the guide it starts at the guide distance (vfunc_6 m_50 = m_54).
    [Test]
    public void TheHomeCameraOpenedOnTheGuideStartsAtTheGuideDistance()
    {
        var f = new GuideCameraFocus();
        var cam = new Ms2.Formats.World.FieldCamera();
        var (z, _, _, _) = Follow(cam);
        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: true);
        var h = new Ms2.Formats.World.HomeCameraMode { Setting = cam };
        var at = new System.Numerics.Vector3(0f, 600f, 0f);
        h.Enter(new System.Numerics.Vector3(0.6f, 0.6f, 0.5f), new System.Numerics.Vector3(0, 0, 1), at, z.MaxZoom);
        Assert.That(h.MaxZoom, Is.EqualTo(1500f));
        Assert.That(h.Distance, Is.EqualTo(1500f));
    }

    // The home camera copies the mode left's farthest zoom (cameramode.cpp:84-88, :285). A Focus under the free or a trigger camera
    // with no home camera under it moves that mode's m_54 (FUN_140af9b40 = m_spMode->vfunc_16), so the home camera entered from it
    // starts at the guide distance; the follow camera keeps the field's.
    [Test]
    public void TheHomeCameraEnteredFromTheFreeCameraTakesItsGuideDistance()
    {
        var f = new GuideCameraFocus();
        var other = new OtherModeFarthest();
        var cam = new Ms2.Formats.World.FieldCamera();
        var (z, _, _, _) = Follow(cam);
        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: false, other);
        Assert.That(z.MaxZoom, Is.EqualTo(cam.Distance), "the follow camera keeps the field's");
        var h = new Ms2.Formats.World.HomeCameraMode { Setting = cam };
        var at = new System.Numerics.Vector3(0f, 600f, 0f);
        h.Enter(new System.Numerics.Vector3(0.6f, 0.6f, 0.5f), new System.Numerics.Vector3(0, 0, 1), at, other.Copy(null, z.MaxZoom));
        Assert.That(h.MaxZoom, Is.EqualTo(1500f));
        Assert.That(h.Distance, Is.EqualTo(1500f));
    }

    // A Return under that mode gives it the field's farthest again (WorldService::FUN_141bbbda0), which is the follow camera's;
    // with the home camera under the mode the home camera's own farthest is the copy; the follow mode current clears it.
    [Test]
    public void TheOtherModesFarthestFollowsTheStepsAndTheModeUnderIt()
    {
        var f = new GuideCameraFocus();
        var other = new OtherModeFarthest();
        var cam = new Ms2.Formats.World.FieldCamera();
        var (z, _, _, _) = Follow(cam);
        Assert.That(other.Copy(null, z.MaxZoom), Is.EqualTo(cam.Distance), "no step: the follow camera's");
        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: false, other);
        Assert.That(other.Value, Is.EqualTo(1500f));
        f.ApplyZoom(GuideCameraFocus.Step.Return, cam.Distance, z, null, followActive: false, other);
        Assert.That(other.Copy(null, z.MaxZoom), Is.EqualTo(cam.Distance));

        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: false, other);
        other.Clear();
        Assert.That(other.Copy(null, z.MaxZoom), Is.EqualTo(cam.Distance), "the follow mode current");

        var h = new Ms2.Formats.World.HomeCameraMode { Setting = cam };
        h.Enter(new System.Numerics.Vector3(0.6f, 0.6f, 0.5f), new System.Numerics.Vector3(0, 0, 1), new System.Numerics.Vector3(0f, 600f, 0f));
        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, h, followActive: false, other);
        Assert.That(other.Value, Is.Null, "the home camera under it takes the step");
        Assert.That(other.Copy(h.MaxZoom, z.MaxZoom), Is.EqualTo(1500f));

        f.ApplyZoom(GuideCameraFocus.Step.Focus, cam.Distance, z, null, followActive: true, other);
        Assert.That(other.Value, Is.Null, "a step in the follow mode");
    }

    static (Ms2.Formats.World.TargetCameraZoom, System.Numerics.Vector3, float, OpenView) Follow(Ms2.Formats.World.FieldCamera cam)
    {
        var z = new Ms2.Formats.World.TargetCameraZoom { Setting = cam };
        z.Reset();
        var view = new OpenView();
        var at = new System.Numerics.Vector3(-6750f, 2251f, 4050f);
        float yaw = (cam.HAngleDeg + 180f) * MathF.PI / 180f;
        z.Update(at, yaw, 1f / 60f, 0, view);
        Assert.That(z.Distance, Is.EqualTo(1100f));
        return (z, at, yaw, view);
    }

    // Any other mode (the home camera) is snapped to the guide: its re-target puts the distance at the new farthest zoom
    // (vfunc_24, m_50 = m_54), and back at the field's on the return.
    [Test]
    public void TheHomeCameraSnapsToTheGuideDistance()
    {
        var f = new GuideCameraFocus();
        var cam = new Ms2.Formats.World.FieldCamera();
        var h = new Ms2.Formats.World.HomeCameraMode { Setting = cam };
        var at = new System.Numerics.Vector3(0f, 600f, 0f);
        h.Enter(new System.Numerics.Vector3(0.6f, 0.6f, 0.5f), new System.Numerics.Vector3(0, 0, 1), at);
        Assert.That(h.Distance, Is.EqualTo(1100f));
        h.SetMaxZoom(f.Zoom(GuideCameraFocus.Step.Focus, cam.Distance).Farthest);
        h.Retarget(at);
        Assert.That(h.Distance, Is.EqualTo(1500f));
        h.SetMaxZoom(f.Zoom(GuideCameraFocus.Step.Return, cam.Distance).Farthest);
        h.Retarget(at);
        Assert.That(h.Distance, Is.EqualTo(1100f));
    }
}
