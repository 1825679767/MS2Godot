using System;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/move_camera_relative.tscn) on map 2000393 (02000393_BF) verifying GitHub #188:
/// 1. Under the default follow camera (hangle 45, ms2yaw 225), player movement keys and minimap heading match follow yaw.
/// 2. Triggering MS2TriggerCamera_302 (Lock mode, rot=(90, 0, 320), StartInterpolationTime=1.5) updates player.CameraYaw,
///    player.CameraEuler and minimap heading during FlyBy (mode 3) and Lock (mode 4), while preserving ITargetCamera.Setting
///    and LocalPrev.Placed follow rotations (CTargetCameraMode::m_setting.m_18).
/// 3. Camera shake (Net.CameraShakes) moves the eye under Lock without altering player.CameraYaw or movement direction.
/// 4. Straight-down trigger camera (rot=(270, 0, 90), as on map 2000537) clears CameraYawValid and zeroes WorldDir
///    (PCBase::vfunc_67 @0x14166cf40, pcbase.cpp:1326-1334).
/// 5. Timed ResetCamera(0.5f) flies smoothly from Lock back to Follow, interpolating player.CameraYaw mid-flight and
///    restoring follow movement and minimap heading upon reaching Target (mode 2).
/// Run:
///   godot-mono --headless --path . res://tests/move_camera_relative.tscn -- --field 2000393 --no-npcs
/// Quits with 0 on pass, 1 on fail, 2 on load timeout.
/// </summary>
public partial class MoveCameraRelativeCheck : Node
{
    const int LoadFrames = 60 * 300;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly MethodInfo WorldDirMethod = typeof(Player).GetMethod("WorldDir", Any);
    static readonly MethodInfo LocalMinimapPlayerMethod = typeof(HudScene).GetMethod("LocalMinimapPlayer", Any);
    static readonly FieldInfo HudField = typeof(HudScene).GetField("field", Any);
    static readonly FieldInfo HudPlayer = typeof(HudScene).GetField("player", Any);

    int loadFrames, stage, waitFrames;
    int fails;
    float followYaw, flyMidYaw, preShakeYaw;
    Vector3 preShakeCamPos;
    bool flyYawObserved, returnFlyYawObserved;
    HudScene hudProbe;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    static Player FindPlayer(Node n)
    {
        if (n is Player p) return p;
        for (int i = 0; i < n.GetChildCount(); i++)
            if (FindPlayer(n.GetChild(i)) is { } found) return found;
        return null;
    }

    static Vector3 CallWorldDir(Player p, Vector2 input) => (Vector3)WorldDirMethod.Invoke(p, new object[] { input });

    float ReadMinimapHeading(Field field, Player player)
    {
        hudProbe ??= new HudScene();
        HudField.SetValue(hudProbe, field);
        HudPlayer.SetValue(hudProbe, player);
        var (_, heading, _) = ((Vec3, float, bool))LocalMinimapPlayerMethod.Invoke(hudProbe, null);
        return heading;
    }

    static float AngleDiffDeg(float a, float b)
    {
        float d = Mathf.PosMod(a - b + 180f, 360f) - 180f;
        return Mathf.Abs(d);
    }

    void Check(bool ok, string what)
    {
        GD.Print($"move-camera-relative: {(ok ? "ok" : "FAIL")} {what}");
        if (!ok) fails++;
    }

    void Finish(int code)
    {
        hudProbe?.Free();
        hudProbe = null;
        GetTree().Quit(code);
    }

    void CheckKeysAgainstCamera(string label, Player player, Camera3D cam)
    {
        var basis = cam.GlobalBasis;
        var screenRight = basis.X;
        var screenUp = basis.Y;
        (string name, Vector2 inp, Vector2 want)[] keys =
        {
            ("up", new(0, 1), new(0, 1)),
            ("down", new(0, -1), new(0, -1)),
            ("left", new(-1, 0), new(-1, 0)),
            ("right", new(1, 0), new(1, 0)),
        };
        foreach (var (name, inp, want) in keys)
        {
            var w = CallWorldDir(player, inp);
            float sx = w.Dot(screenRight);
            float sy = w.Dot(screenUp);
            float len = Mathf.Sqrt(sx * sx + sy * sy);
            float dot = len > 1e-5f ? Mathf.Clamp((sx * want.X + sy * want.Y) / len, -1f, 1f) : -1f;
            float errDeg = Mathf.RadToDeg(Mathf.Acos(dot));
            Check(errDeg < 0.5f, $"{label} key {name}: world={w:F3} screen=({sx / Math.Max(len, 1e-5f):F3},{sy / Math.Max(len, 1e-5f):F3}) err={errDeg:F2}deg");
        }
    }

    public override void _Process(double delta)
    {
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field field))
        {
            if (++loadFrames > LoadFrames) { GD.Print("move-camera-relative: FAIL field load timeout"); Finish(2); }
            return;
        }
        var cam = GetViewport().GetCamera3D();
        var player = FindPlayer(field);
        if (cam == null || player == null)
        {
            Check(false, "camera and player present");
            Finish(1);
            return;
        }

        if (stage == 0)
        {
            // Stage 0: default follow camera (hangle 45 -> ms2yaw 225, player.CameraYaw -45 deg)
            followYaw = player.CameraYaw;
            Check(player.CameraYawValid, "follow CameraYawValid true");
            Check(Mathf.Abs(Mathf.RadToDeg(followYaw) - (-45f)) < 1f, $"follow yaw {Mathf.RadToDeg(followYaw):F2}deg (want -45deg)");
            CheckKeysAgainstCamera("follow", player, cam);
            float followHeading = ReadMinimapHeading(field, player);
            float wantFollowHeading = Mathf.PosMod(45f - player.FacingRotZ, 360f);
            Check(AngleDiffDeg(followHeading, wantFollowHeading) < 1f,
                $"follow minimap heading {followHeading:F1}deg (want {wantFollowHeading:F1}deg)");
            // Trigger MS2TriggerCamera_302 (StartInterpolationTime=1.5, Rotation=(90, 0, 320))
            field.Triggers.QueueCameraStep(302, true);
            stage = 1;
            waitFrames = 0;
            return;
        }

        if (stage == 1)
        {
            // Stage 1: FlyBy (mode 3) transitioning into Lock (mode 4)
            waitFrames++;
            if (field.TriggerCamera.ModeType == TriggerCamera.FlyBy && waitFrames >= 10 && !flyYawObserved)
            {
                flyMidYaw = player.CameraYaw;
                flyYawObserved = true;
                Check(Mathf.Abs(flyMidYaw - followYaw) > 0.05f,
                    $"fly-by updates player.CameraYaw mid-flight: {Mathf.RadToDeg(flyMidYaw):F2}deg vs follow {Mathf.RadToDeg(followYaw):F2}deg");
            }
            if (field.TriggerCamera.ModeType == TriggerCamera.Lock)
            {
                stage = 2;
                waitFrames = 0;
            }
            else if (waitFrames > 600)
            {
                Check(false, $"fly-by did not reach Lock mode (stuck in {field.TriggerCamera.ModeType})");
                Finish(1);
            }
            return;
        }

        if (stage == 2)
        {
            // Stage 2: Lock mode active on MS2TriggerCamera_302 (rot 90, 0, 320 -> looking along +X, moveYaw = -90 deg)
            Check(field.TriggerCamera.ModeType == TriggerCamera.Lock, $"mode is Lock ({field.TriggerCamera.ModeType})");
            Check(player.CameraYawValid, "lock-302 CameraYawValid true");
            Check(Mathf.Abs(Mathf.RadToDeg(player.CameraYaw) - (-90f)) < 0.5f,
                $"lock cam 302 player.CameraYaw {Mathf.RadToDeg(player.CameraYaw):F2}deg (want -90deg)");
            Check(Mathf.Abs(player.CameraEuler.X - 90f) < 0.5f && Mathf.Abs(player.CameraEuler.Y) < 0.5f
                  && (Mathf.Abs(player.CameraEuler.Z - 320f) < 0.5f || Mathf.Abs(player.CameraEuler.Z - (-40f)) < 0.5f),
                $"lock cam 302 player.CameraEuler {player.CameraEuler:F1} (want 90, 0, 320/-40)");

            // Finding 1: follow mode's own m_setting.m_18 (ITargetCamera.Setting and LocalPrev.Placed) must stay at follow euler
            var followSettingRot = ((ITargetCamera)field).Setting.Rotation;
            Check(Mathf.Abs(followSettingRot.X - 90f) < 0.5f && Mathf.Abs(followSettingRot.Y - 45f) < 0.5f
                  && Mathf.Abs(followSettingRot.Z - (-40.89f)) < 0.5f,
                $"ITargetCamera.Setting.Rotation under Lock stays follow {followSettingRot:F2} (want 90, 45, -40.89)");
            var prevPlacedRot = ((ILocalCameraFollow)field).LocalPrev.Placed.Rotation;
            Check(Mathf.Abs(prevPlacedRot.X - 90f) < 0.5f && Mathf.Abs(prevPlacedRot.Y - 45f) < 0.5f
                  && Mathf.Abs(prevPlacedRot.Z - (-40.89f)) < 0.5f,
                $"LocalPrev.Placed.Rotation under Lock stays follow {prevPlacedRot:F2} (want 90, 45, -40.89)");

            // Finding 2: minimap arrow tracks active Lock camera (vfunc_67 -> -rotZ, not follow 45 - rotZ)
            float lockHeading = ReadMinimapHeading(field, player);
            float wantLockHeading = Mathf.PosMod(-player.FacingRotZ, 360f);
            Check(AngleDiffDeg(lockHeading, wantLockHeading) < 1f,
                $"lock-302 minimap heading {lockHeading:F1}deg (want {wantLockHeading:F1}deg)");

            CheckKeysAgainstCamera("lock-302", player, cam);

            // Gamepad left stick up and up-right feed the same WorldDir (x right, y forward)
            var padUp = CallWorldDir(player, new Vector2(0f, 1f));
            var padDiag = CallWorldDir(player, new Vector2(0.7071068f, 0.7071068f));
            Check(padUp.DistanceTo(new Vector3(1f, 0f, 0f)) < 0.01f, $"pad up world={padUp:F3}");
            Check(padDiag.DistanceTo(new Vector3(0.7071068f, 0f, 0.7071068f)) < 0.01f, $"pad up-right world={padDiag:F3}");

            // Mouse click-move round-trip: desired world dir -> camera-relative MouseInput -> WorldDir recovers exact dir
            var wantWorld = new Vector3(-0.6f, 0f, 0.8f).Normalized();
            var fwd = new Vector3(-Mathf.Sin(player.CameraYaw), 0f, -Mathf.Cos(player.CameraYaw));
            var right = new Vector3(-fwd.Z, 0f, fwd.X);
            var mouseInput = new Vector2(wantWorld.Dot(right), wantWorld.Dot(fwd));
            var gotWorld = CallWorldDir(player, mouseInput);
            Check(gotWorld.DistanceTo(wantWorld) < 1e-4f, $"click-move round-trip {gotWorld:F4} vs {wantWorld:F4}");

            // Finding 5: queue a camera shake under Lock and verify it moves the eye without turning player.CameraYaw
            preShakeYaw = player.CameraYaw;
            preShakeCamPos = cam.GlobalPosition;
            double now = Net.CameraShakes.Now;
            Net.CameraShakes.Effects.EnableCameraEffect = true;
            Net.CameraShakes.Effects.Add(new CameraVibrate(now - 0.1, now + 1.0, 4f, 80f, 1f, now + 1.0), true);
            stage = 3;
            waitFrames = 0;
            return;
        }

        if (stage == 3)
        {
            // Stage 3: verify camera shake displaced eye while player.CameraYaw stayed invariant
            waitFrames++;
            float camMoved = cam.GlobalPosition.DistanceTo(preShakeCamPos);
            if (camMoved < 0.5f && waitFrames < 10) return;
            Check(camMoved > 0.5f, $"lock-302 camera shake moved eye by {camMoved:F2}");
            Check(Mathf.Abs(player.CameraYaw - preShakeYaw) < 1e-4f,
                $"lock-302 camera shake kept player.CameraYaw invariant ({Mathf.RadToDeg(player.CameraYaw):F3}deg vs {Mathf.RadToDeg(preShakeYaw):F3}deg)");
            CheckKeysAgainstCamera("lock-302-shaken", player, cam);
            Net.CameraShakes.Effects.Clear();

            // Finding 4: enter a straight-down trigger Lock camera (rot 270, 0, 90, as on map 2000537)
            field.TriggerCamera.SetSetting(new CameraSetting
            {
                Fov = 45f, DofNear = 250f, DofFar = 18000f,
                Position = new Vector3(-1350f, 75f, 2500f),
                Rotation = new Vector3(270f, 0f, 90f),
            });
            field.TriggerCamera.SetMode(TriggerCamera.Lock, false);
            stage = 4;
            waitFrames = 0;
            return;
        }

        if (stage == 4)
        {
            // Stage 4: verify straight-down Lock camera clears CameraYawValid and zeroes WorldDir (PCBase::vfunc_67)
            if (waitFrames++ < 1) return;
            Check(!player.CameraYawValid, "straight-down Lock clears player.CameraYawValid");
            Check(CallWorldDir(player, new Vector2(0f, 1f)) == Vector3.Zero, "straight-down key up -> Vector3.Zero");
            Check(CallWorldDir(player, new Vector2(0f, -1f)) == Vector3.Zero, "straight-down key down -> Vector3.Zero");
            Check(CallWorldDir(player, new Vector2(-1f, 0f)) == Vector3.Zero, "straight-down key left -> Vector3.Zero");
            Check(CallWorldDir(player, new Vector2(1f, 0f)) == Vector3.Zero, "straight-down key right -> Vector3.Zero");
            float downHeading = ReadMinimapHeading(field, player);
            float wantDownHeading = Mathf.PosMod(270f - player.FacingRotZ, 360f);
            Check(AngleDiffDeg(downHeading, wantDownHeading) < 1f,
                $"straight-down minimap heading {downHeading:F1}deg (want {wantDownHeading:F1}deg)");

            // Restore Lock cam 302 so the timed ResetCamera(0.5f) flies from -90 deg back to -45 deg
            field.TriggerCamera.SetSetting(new CameraSetting
            {
                Fov = 45f, DofNear = 250f, DofFar = 18000f,
                Position = new Vector3(-1350f, 75f, 2500f),
                Rotation = new Vector3(90f, 0f, 320f),
            });
            field.TriggerCamera.SetMode(TriggerCamera.Lock, false);
            stage = 5;
            waitFrames = 0;
            return;
        }

        if (stage == 5)
        {
            // Wait one frame for Lock cam 302 to apply, then start timed ResetCamera(0.5f)
            if (waitFrames++ < 1) return;
            Check(player.CameraYawValid && Mathf.Abs(Mathf.RadToDeg(player.CameraYaw) - (-90f)) < 0.5f,
                $"lock cam 302 restored before timed reset ({Mathf.RadToDeg(player.CameraYaw):F2}deg)");
            field.Triggers.ResetCamera(0.5f);
            Check(field.TriggerCamera.ModeType == TriggerCamera.FlyBy,
                $"ResetCamera(0.5f) entered FlyBy ({field.TriggerCamera.ModeType})");
            stage = 6;
            waitFrames = 0;
            return;
        }

        if (stage == 6)
        {
            // Stage 6 (Finding 1): timed return FlyBy must interpolate player.CameraYaw smoothly from -90 deg toward -45 deg
            waitFrames++;
            if (field.TriggerCamera.ModeType == TriggerCamera.FlyBy && !returnFlyYawObserved)
            {
                float deg = Mathf.RadToDeg(player.CameraYaw);
                if (deg > -85f && deg < -50f)
                {
                    returnFlyYawObserved = true;
                    Check(true, $"timed ResetCamera(0.5f) fly-by interpolates player.CameraYaw mid-flight: {deg:F2}deg");
                }
            }
            if (field.TriggerCamera.ModeType == TriggerCamera.Target)
            {
                Check(returnFlyYawObserved, "timed ResetCamera(0.5f) observed mid-flight yaw in (-85, -50) deg");
                stage = 7;
                waitFrames = 0;
            }
            else if (waitFrames > 600)
            {
                Check(false, $"timed ResetCamera(0.5f) did not reach Target (stuck in {field.TriggerCamera.ModeType})");
                Finish(1);
            }
            return;
        }

        if (stage == 7)
        {
            if (waitFrames++ < 2) return;
            Check(field.TriggerCamera.ModeType == TriggerCamera.Target, $"reset returned to Target ({field.TriggerCamera.ModeType})");
            Check(player.CameraYawValid, "follow restored CameraYawValid true");
            Check(Mathf.Abs(Mathf.RadToDeg(player.CameraYaw) - (-45f)) < 1f,
                $"follow yaw restored {Mathf.RadToDeg(player.CameraYaw):F2}deg (want -45deg)");
            float restoredHeading = ReadMinimapHeading(field, player);
            float wantRestoredHeading = Mathf.PosMod(45f - player.FacingRotZ, 360f);
            Check(AngleDiffDeg(restoredHeading, wantRestoredHeading) < 1f,
                $"follow restored minimap heading {restoredHeading:F1}deg (want {wantRestoredHeading:F1}deg)");
            CheckKeysAgainstCamera("follow-restored", player, cam);
            GD.Print(fails == 0 ? "move-camera-relative: PASS" : $"move-camera-relative: FAIL ({fails})");
            Finish(fails == 0 ? 0 : 1);
        }
    }
}
