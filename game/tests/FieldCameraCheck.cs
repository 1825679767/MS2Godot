using System;
using Godot;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_camera.tscn) of the field camera's frustum: the client's field camera is the
/// MS2GameplayCamera entity, whose flat sets the frustum to near 10 and far 100000 (CameraService.cpp:273-350,
/// NiCamera::SetViewFrustum's clamp, <see cref="CameraFrustum"/>); the camera modes' 250 / 18000 are its depth of field.
/// The near plane of 250 cut off what a close-up cut scene camera looks at (in the Ellinel lecture hall, Kaitlyn's face
/// and front, and the near floor). Also the near plane the blocked check casts from (CTargetCameraMode::vfunc_38,
/// targetcameramode.cpp:732-736): half height near·tan(FOV) with the whole FOV of the mode's setting, half width that
/// times the aspect. Then a lock mode with a FOV of 20 (a cut scene's): the drawn window (the Frustum projection's size)
/// follows that FOV, and the follow mode's again when it ends.
///   godot-mono --headless --path . res://tests/field_camera.tscn -- --field 52000100_qd --no-npcs
/// --shot <png> saves the lock mode's frame (a display run). Quits with 0 when it holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class FieldCameraCheck : Node
{
    const int LoadFrames = 60 * 300;
    int frames;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        CallDeferred(MethodName.Move);   // stay on the root across the scene change
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    public override void _Process(double delta)
    {
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field field))
        {
            if (++frames > LoadFrames) { GD.Print("field camera: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        if (GetWindow().Size != new Vector2I(1280, 720))
        {
            GetWindow().Size = new Vector2I(1280, 720);   // the fixed values below are for a 16:9 frame
            return;
        }
        var cam = GetViewport().GetCamera3D();
        void Check(bool ok, string what) { GD.Print($"field camera: {(ok ? "ok" : "FAIL")} {what}"); if (!ok) fails++; }
        if (stage == 1)
        {
            // --shot <png>: the lock mode's frame is saved once it is drawn (a frame the viewport finished)
            if (ShotPath() is { } shot && shotWait++ < 3) { if (shotWait == 3) GetViewport().GetTexture().GetImage().SavePng(shot); return; }
            // a lock mode's FOV of 20 is on screen: the Frustum projection's window is the near-plane height of that FOV
            // (Field.RasterOrigin), not the follow mode's, which a bare Fov set kept
            Check(cam != null && Mathf.IsEqualApprox(cam.Fov, 20f), $"lock mode fov {cam?.Fov}, want 20");
            if (cam != null)
                Check(Mathf.Abs(cam.Size - Window(cam.Near, 20f)) < 1e-4f, $"lock mode window {cam.Size:F5}, want {Window(cam.Near, 20f):F5} (fov 20)");
            stage = 13; cutT = 0; stillFrames = 0;
            return;
        }
        // the player lands after the load first (a cut while it still falls ends on a moving follow camera)
        if (stage == 13)
        {
            var feet = FindPlayer(field)?.GlobalPosition ?? default;
            stillFrames = feet.DistanceTo(lastFeet) < 0.01f ? stillFrames + 1 : 0;
            lastFeet = feet;
            if (stillFrames < 30 && ++cutT < 1200) return;
            CutBack(field, cam, smooth: false);
            return;
        }
        // the lock mode's end back to the follow camera: the original cuts (the first frame that moves goes the whole way);
        // the smooth_camera_cuts option (not in the original) moves there over 0.3 s
        if (stage == 10 || stage == 12)
        {
            bool smooth = stage == 12;
            cutT += (float)delta;
            float moved = cam == null ? 0 : cam.GlobalPosition.DistanceTo(cutFrom);
            if (cutFirst < 0 && moved > 0.01f) cutFirst = moved;
            if (cutT < 0.6f) return;
            float share = cutFirst > 0 && moved > 1e-3f ? cutFirst / moved : 0f;
            string what = smooth ? "smooth cuts" : "original";
            GD.Print($"field camera: cut back ({what}): the first frame went {share:P1} of the {moved:F1} units");
            if (smooth) Check(share > 0f && share < 0.5f, $"cut back (smooth cuts): the first frame went {share:P1} of the way, want under half");
            else Check(share > 0.99f, $"cut back (original): the first frame went {share:P1} of the way, want all of it");
            Check(field.CameraAtPlacedView, $"cut back ({what}): the follow camera is shown 0.6 s after");
            // the blend is drawn only: it ends on the original's follow camera (the zoom's near plane test never sees it)
            var end = cam?.GlobalPosition ?? default;
            if (smooth) Check(end.DistanceTo(cutEnd) < 0.5f, $"cut back (smooth cuts): ends at {end}, the original's at {cutEnd}");
            else cutEnd = end;
            if (smooth) { cutCase = 0; LockThen(field); return; }
            field.TriggerCamera.SetSetting(lockSetting);
            field.TriggerCamera.SetMode(TriggerCamera.Lock, false);
            stage = 11; cutT = 0;
            return;
        }
        if (stage == 11)
        {
            if ((cutT += 1) < 3) return;   // the lock mode is shown
            CutBack(field, cam, smooth: true);
            return;
        }
        // the smooth_camera_cuts blend's clock and its ends (not in the original): each case shows the lock mode, cuts back
        // with the option on, then acts on the blend under way
        if (stage == 20)
        {
            if (++cutFrames < 3) return;   // the lock mode is shown
            field.TriggerCamera.SetMode(TriggerCamera.Target, false);
            stage = 21; cutFrames = 0; prevCut = -1f;
            return;
        }
        if (stage == 21)
        {
            cutFrames++;
            float secs = field.CameraCutSeconds;
            var pl = FindPlayer(field);
            bool done = false;
            if (cutFrames == 1) Check(secs >= 0f, $"cut case {cutCase}: the smooth cut blend runs ({secs:F3} s)");
            switch (cutCase)
            {
                case 0:   // the clock goes once a frame, however many zoom passes (Shows) the frame runs
                    if (cutFrames == 1) field.ForceBlockedPasses = 4;
                    else if (secs >= 0f && prevCut >= 0f)
                    {
                        worstClock = Mathf.Max(worstClock, Mathf.Abs(secs - prevCut - field.LastCameraDt));
                        maxPasses = Math.Max(maxPasses, field.LastFollowPasses);
                        maxPullClock = Math.Max(maxPullClock, field.PullClockPasses);
                    }
                    if (secs < 0f || cutFrames > 600)
                    {
                        GD.Print($"field camera: cut clock: worst step off the frame time {worstClock * 1000f:F4} ms, most passes in a frame {maxPasses}");
                        Check(maxPasses >= 5, $"cut clock: a frame ran {maxPasses} zoom passes, want 5 (4 forced blocked)");
                        Check(worstClock < 1e-5f, $"cut clock: each frame adds its own time once, worst off by {worstClock * 1000f:F4} ms");
                        // smooth_camera_collision on: the pull's clock also goes once a frame over the same passes
                        if (Settings.CameraSmoothCollision) Check(maxPullClock == 1, $"pull clock: {maxPullClock} passes moved it in one frame, want 1");
                        done = true;
                    }
                    break;
                case 1:   // the option turned off mid-blend ends it
                    if (cutFrames == 2) Settings.SmoothCameraCuts = false;
                    if (cutFrames == 4) { Check(secs < 0f, $"smooth_camera_cuts off mid-blend ends the blend ({secs:F3} s)"); done = true; }
                    break;
                case 2:   // the free camera (photo mode takes the same branch)
                    if (cutFrames == 2) field.SetFreeCamera(true);
                    if (cutFrames == 4) { Check(secs < 0f, $"the free camera ends the blend ({secs:F3} s)"); field.SetFreeCamera(false); done = true; }
                    break;
                // the same snaps also start the smooth collision's arm again (a pull from the old place does not ease out
                // at the new one): the same-spot warp is no teleport for the follow ease, so only the snap counts
                case 3:   // a same-field warp (no fly-by) where the player stands
                    if (cutFrames == 2 && pl != null) { pullResets = field.PullInResets; var g = pl.GlobalPosition; pl.ServerMoveByPortal(new Vector3(g.X, -g.Z, g.Y), 0f); }
                    if (cutFrames == 4)
                    {
                        Check(secs < 0f, $"a same-field warp ends the blend ({secs:F3} s)");
                        Check(field.PullInResets > pullResets, $"a same-field warp starts the smooth collision's arm again ({field.PullInResets - pullResets})");
                        done = true;
                    }
                    break;
                case 4:   // death
                    if (cutFrames == 2) { pullResets = field.PullInResets; pl?.EnterDead(false, 0); }
                    if (cutFrames == 3)
                    {
                        Check(secs < 0f, $"death ends the blend ({secs:F3} s)");
                        Check(field.PullInResets > pullResets, $"death starts the smooth collision's arm again ({field.PullInResets - pullResets})");
                        done = true;
                    }
                    break;
                case 5:   // revival (the camera follows the dead body)
                    if (cutFrames == 2) { pullResets = field.PullInResets; pl?.EnterRevival(); }
                    if (cutFrames == 3)
                    {
                        Check(secs < 0f, $"revival ends the blend ({secs:F3} s)");
                        Check(field.PullInResets > pullResets, $"revival starts the smooth collision's arm again ({field.PullInResets - pullResets})");
                        done = true;
                    }
                    break;
            }
            prevCut = secs;
            if (!done) return;
            if (++cutCase <= 5) { LockThen(field); return; }
            Settings.SmoothCameraCuts = true;   // the portal fly-by below runs with the option on
            stage = 22; cutFrames = 0;
            return;
        }
        if (stage == 22)
        {
            if (++cutFrames < 90) return;   // the revival plays out
            stage = 23; cutFrames = 0; snapWait = 0f;
            return;
        }
        if (stage == 23)
        {
            // a teleport without a warp's snap (the follow ease jumps it, Field.EaseCamera): the smooth collision's arm starts
            // again too. First 3 s standing (the ease's loose reaches its final value), which must not start it again.
            var pl = FindPlayer(field);
            cutFrames++;
            if (cutFrames == 5) pullResets = field.PullInResets;
            if (cutFrames > 5) snapWait += (float)delta;
            if (cutFrames <= 5 || snapWait < 3f) return;
            if (snapTeleport == 0)
            {
                Check(field.PullInResets == pullResets, $"standing does not start the smooth collision's arm again ({field.PullInResets - pullResets} over {snapWait:F1} s)");
                if (pl != null) pl.GlobalPosition += new Vector3(5000f, 0f, 0f);
                pullResets = field.PullInResets;
                snapTeleport = cutFrames;
                return;
            }
            if (cutFrames < snapTeleport + 2) return;
            Check(field.PullInResets > pullResets, $"a 5000 u teleport the follow ease jumps starts the smooth collision's arm again ({field.PullInResets - pullResets})");
            if (pl != null) pl.GlobalPosition -= new Vector3(5000f, 0f, 0f);
            stage = 24; cutFrames = 0;
            return;
        }
        if (stage == 24)
        {
            if (++cutFrames < 10) return;   // back where the fly-by below starts
            stage = 2;
        }
        if (stage == 2)
        {
            if (cam != null)
                Check(Mathf.Abs(cam.Size - Window(cam.Near, cam.Fov)) < 1e-4f, $"follow mode window {cam.Size:F5}, want {Window(cam.Near, cam.Fov):F5} (fov {cam.Fov})");
            // Same-field portal teleport camera fly-by (MyPC::FUN_141528e50, mypc.cpp:2773-2788):
            // 1800 u warp with isPortal=true starts a 0.30 s linear fly-by (6000 u/s in constants.xml) from the current eye to dst's eye.
            portalPlayer = FindPlayer(field);
            Check(portalPlayer != null && cam != null, "portal fly-by: player and camera exist");
            if (portalPlayer != null && cam != null)
            {
                portalStartEye = cam.GlobalPosition;
                var gp = portalPlayer.GlobalPosition;
                portalStartMs2 = new Vector3(gp.X, -gp.Z, gp.Y);
                portalDstMs2 = portalStartMs2 + new Vector3(1800f, 0f, 0f);
                portalPlayer.ServerMoveByPortal(portalDstMs2, 0f, isPortal: true);
                stage = 3;
                portalFrames = portalPast = 0;
                return;
            }
            GD.Print(fails == 0 ? "field camera: PASS" : $"field camera: FAIL ({fails})");
            GetTree().Quit(fails == 0 ? 0 : 1);
            return;
        }
        if (stage == 3)
        {
            portalFrames++;
            // this check runs before the field, so the eye read here is the last frame's: the fly-by's time up to then
            portalElapsed = portalNext;
            portalNext += (float)delta;
            float dx = cam != null ? cam.GlobalPosition.X - portalStartEye.X : 0f;
            if (portalFrames == 2)
            {
                Check(field.TriggerCamera.ModeType == TriggerCamera.FlyBy, $"portal fly-by f=2: mode {field.TriggerCamera.ModeType}, want FlyBy (3)");
                Check(Mathf.Abs(field.TriggerCamera.FlyByData.Duration - 0.30f) < 0.01f, $"portal fly-by duration {field.TriggerCamera.FlyByData.Duration:F3}, want 0.300");
                Check(!portalPlayer.PortalFlyCamera, "portal fly-by clears PortalFlyCamera after warp");
                // the eye is where the frame's time puts it: a slow frame (100 ms are 600 u) is no snap
                if (portalElapsed < 0.28f) Check(Mathf.Abs(dx - 6000f * portalElapsed) < 25f, $"portal fly-by f=2 t={portalElapsed:F3}s eye dx={dx:F1}, want ~{6000f * portalElapsed:F0} (smoothly interpolating, not 1-frame snap)");
                GD.Print($"portal fly-by trace: f={portalFrames} t={portalElapsed:F3}s mode={field.TriggerCamera.ModeType} dur={field.TriggerCamera.FlyByData.Duration:F3} dx={dx:F1}");
            }
            // under load no frame may fall in here; the f=2 sample above then stands alone
            if (!portalCheckedMid && portalElapsed >= 0.14f && portalElapsed < 0.28f)
            {
                portalCheckedMid = true;
                Check(field.TriggerCamera.ModeType == TriggerCamera.FlyBy, $"portal fly-by mid t={portalElapsed:F3}s: mode {field.TriggerCamera.ModeType}, want FlyBy (3)");
                Check(Mathf.Abs(dx - 6000f * portalElapsed) < 25f, $"portal fly-by mid t={portalElapsed:F3}s eye dx={dx:F1}, want ~{6000f * portalElapsed:F0}");
                GD.Print($"portal fly-by trace: f={portalFrames} t={portalElapsed:F3}s mode={field.TriggerCamera.ModeType} dx={dx:F1}");
            }
            // the fly-by's last frame is the first past 0.30 s and the follow mode is set in the one after it (CameraMgr::Update's
            // pending mode), however long those two frames are: three frames past it, not only a time
            if (portalElapsed > 0.30f) portalPast++;
            if (portalElapsed >= 0.36f && portalPast >= 3)
            {
                if (!portalCheckedMid) GD.Print("portal fly-by: no frame in 0.14 .. 0.28 s (slow frames)");
                Check(field.TriggerCamera.ModeType == TriggerCamera.Target, $"portal fly-by end t={portalElapsed:F3}s: mode {field.TriggerCamera.ModeType}, want Target (2)");
                // smooth_camera_collision on: a wall stands between the player and the placed eye at this spot, so the drawn eye
                // comes in along the arm; the fly-by still hands over to the placed follow eye, which is the one checked then
                if (Settings.CameraSmoothCollision && field.CameraEye is { } placedEye)
                {
                    float pdx = placedEye.X - portalStartEye.X;
                    Check(Mathf.Abs(pdx - 1800f) < 25f, $"portal fly-by end placed eye dx={pdx:F1}, want ~1800 (drawn dx={dx:F1}, arm {field.ShownArm:F1})");
                }
                else Check(Mathf.Abs(dx - 1800f) < 25f, $"portal fly-by end eye dx={dx:F1}, want ~1800");
                // smooth_camera_cuts on: the kept fly-by ends on the follow camera, no cut blend after it
                Check(field.CameraCutSeconds < 0f, $"portal fly-by end: no smooth cut blend after it ({field.CameraCutSeconds:F3} s)");
                Settings.SmoothCameraCuts = false;
                GD.Print($"portal fly-by trace: f={portalFrames} t={portalElapsed:F3}s mode={field.TriggerCamera.ModeType} dx={dx:F1}");
                // Non-portal warp (isPortal=false) back to grounded spawn must NOT enter FlyBy
                portalPlayer.ServerMoveByPortal(portalStartMs2, 0f, isPortal: false);
                stage = 4;
                portalFrames = 0;
            }
            return;
        }
        if (stage == 4)
        {
            portalFrames++;
            if (portalFrames == 1)
                Check(field.TriggerCamera.ModeType == TriggerCamera.Target, $"isPortal=false stays Target (mode {field.TriggerCamera.ModeType})");
            if ((portalPlayer.Grounded && portalFrames >= 2) || portalFrames >= 120)
            {
                // Grounded same-spot portal (dist == 0) must NOT enter FlyBy or produce NaN
                var curGp = portalPlayer.GlobalPosition;
                portalPlayer.ServerMoveByPortal(new Vector3(curGp.X, -curGp.Z, curGp.Y), 0f, isPortal: true);
                stage = 5;
            }
            return;
        }
        if (stage == 5)
        {
            Check(field.TriggerCamera.ModeType == TriggerCamera.Target, $"same-spot portal stays Target (mode {field.TriggerCamera.ModeType}, dur {field.TriggerCamera.FlyByData.Duration:F5})");
            Check(cam != null && float.IsFinite(cam.GlobalPosition.X), "same-spot portal camera position is finite");
            GD.Print(fails == 0 ? "field camera: PASS" : $"field camera: FAIL ({fails})");
            GetTree().Quit(fails == 0 ? 0 : 1);
            return;
        }
        Check(cam != null, "a current camera");
        if (cam != null)
        {
            Check(Mathf.IsEqualApprox(cam.Near, 10) && Mathf.IsEqualApprox(cam.Far, 100000), $"near {cam.Near} far {cam.Far}, the client's 10 / 100000");
            // fixed values for field 52000100 (its camera FOV is 40) in a 1280 x 720 window: half height 10·tan(40°),
            // half width that times 16/9. The live camera's FOV is set to a cut scene's 20 first: the blocked check takes
            // the mode's FOV, so the points must not move.
            float fov = cam.Fov;
            cam.Fov = 20;
            var half = field.BlockedCheckHalfExtents();
            cam.Fov = fov;
            Check(Mathf.Abs(half.Y - 8.391f) < 0.001f && Mathf.Abs(half.X - 14.917f) < 0.001f,
                  $"blocked check near plane half {half.X:F3} x {half.Y:F3} with the live fov at 20, the client's 14.917 x 8.391");
        }
        // then a lock mode with another FOV (a cut scene's), checked the next frame
        var setting = new CameraSetting { Fov = 20, DofNear = 250, DofFar = 18000, Position = new Vector3(0, 0, 1000), Rotation = new Vector3(90, 45, 0) };
        if (ShotPath() != null && cam != null)
        {
            // the picture is taken from the follow camera's point (near the player, MS2 axes), turned 45 degrees down along +x
            var p = cam.GlobalPosition;
            setting.Position = new Vector3(p.X, -p.Z, p.Y);
            setting.Rotation = new Vector3(0, 45, 0);
        }
        lockSetting = setting;
        field.TriggerCamera.SetSetting(setting);
        field.TriggerCamera.SetMode(TriggerCamera.Lock, false);
        stage = 1;
    }

    CameraSetting lockSetting;
    Vector3 cutFrom, cutEnd, lastFeet;
    int stillFrames, cutFrames, cutCase, maxPasses, maxPullClock, pullResets, snapTeleport;
    float cutT, cutFirst, prevCut, worstClock, snapWait;

    void LockThen(Field field)
    {
        Settings.SmoothCameraCuts = true;
        field.TriggerCamera.SetSetting(lockSetting);
        field.TriggerCamera.SetMode(TriggerCamera.Lock, false);
        stage = 20; cutFrames = 0;
    }

    void CutBack(Field field, Camera3D cam, bool smooth)
    {
        cutFrom = cam?.GlobalPosition ?? default;
        Settings.SmoothCameraCuts = smooth;
        field.TriggerCamera.SetMode(TriggerCamera.Target, false);
        stage = smooth ? 12 : 10;
        cutT = 0;
        cutFirst = -1;
    }

    int stage, fails, shotWait, portalFrames;
    float portalElapsed;
    float portalNext;
    int portalPast;   // frames since the fly-by's 0.30 s were over
    bool portalCheckedMid;
    Vector3 portalStartEye, portalStartMs2, portalDstMs2;
    Player portalPlayer;

    static Player FindPlayer(Node root)
    {
        for (int i = 0; i < root.GetChildCount(); i++)
            if (root.GetChild(i) is Player p) return p;
        return null;
    }

    static string ShotPath()
    {
        var a = OS.GetCmdlineUserArgs();
        int i = System.Array.IndexOf(a, "--shot");
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    /// <summary>The near-plane height of <paramref name="fov"/> (keep height), the window Field.RasterOrigin gives.</summary>
    static float Window(float near, float fov) => 2f * near * Mathf.Tan(Mathf.DegToRad(fov) * 0.5f);
}
