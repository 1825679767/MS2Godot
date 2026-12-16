using System;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/move_camera_relative.tscn) on map 2000393 (02000393_BF) verifying GitHub #188:
/// 1. Under the default follow camera (hangle 45, ms2yaw 225), player movement keys map to the follow camera's screen axes.
/// 2. Triggering MS2TriggerCamera_302 (Lock mode, rot=(90, 0, 320), StartInterpolationTime=1.5) updates player.CameraYaw and
///    player.CameraEuler during the FlyBy (mode 3) and after locking (mode 4), so keyboard up/down/left/right and gamepad
///    stick directions project to the exact screen directions of the active Camera3D, while click-move world direction
///    round-trips cleanly.
/// 3. ResetCamera returns through FlyBy to Follow (mode 2) and restores the follow camera movement yaw.
/// Run:
///   godot-mono --headless --path . res://tests/move_camera_relative.tscn -- --field 2000393 --no-npcs
/// Quits with 0 on pass, 1 on fail, 2 on load timeout.
/// </summary>
public partial class MoveCameraRelativeCheck : Node
{
    const int LoadFrames = 60 * 300;
    static readonly MethodInfo WorldDirMethod = typeof(Player).GetMethod("WorldDir", BindingFlags.Instance | BindingFlags.NonPublic);
    int loadFrames, stage, waitFrames;
    int fails;
    float followYaw, flyMidYaw;
    bool flyYawObserved;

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

    void Check(bool ok, string what)
    {
        GD.Print($"move-camera-relative: {(ok ? "ok" : "FAIL")} {what}");
        if (!ok) fails++;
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
            if (++loadFrames > LoadFrames) { GD.Print("move-camera-relative: FAIL field load timeout"); GetTree().Quit(2); }
            return;
        }
        var cam = GetViewport().GetCamera3D();
        var player = FindPlayer(field);
        if (cam == null || player == null)
        {
            Check(false, "camera and player present");
            GetTree().Quit(1);
            return;
        }

        if (stage == 0)
        {
            // Stage 0: default follow camera (hangle 45 -> ms2yaw 225, player.CameraYaw -45 deg)
            followYaw = player.CameraYaw;
            Check(Mathf.Abs(Mathf.RadToDeg(followYaw) - (-45f)) < 1f, $"follow yaw {Mathf.RadToDeg(followYaw):F2}deg (want -45deg)");
            CheckKeysAgainstCamera("follow", player, cam);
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
                // Wait one extra frame so Field._Process applies the Lock frame
                stage = 2;
                waitFrames = 0;
            }
            else if (waitFrames > 600)
            {
                Check(false, $"fly-by did not reach Lock mode (stuck in {field.TriggerCamera.ModeType})");
                GetTree().Quit(1);
            }
            return;
        }

        if (stage == 2)
        {
            // Stage 2: Lock mode active on MS2TriggerCamera_302 (rot 90, 0, 320 -> looking along +X, moveYaw = -90 deg)
            Check(field.TriggerCamera.ModeType == TriggerCamera.Lock, $"mode is Lock ({field.TriggerCamera.ModeType})");
            Check(Mathf.Abs(Mathf.RadToDeg(player.CameraYaw) - (-90f)) < 0.5f,
                $"lock cam 302 player.CameraYaw {Mathf.RadToDeg(player.CameraYaw):F2}deg (want -90deg)");
            Check(Mathf.Abs(player.CameraEuler.X - 90f) < 0.5f && Mathf.Abs(player.CameraEuler.Y) < 0.5f
                  && (Mathf.Abs(player.CameraEuler.Z - 320f) < 0.5f || Mathf.Abs(player.CameraEuler.Z - (-40f)) < 0.5f),
                $"lock cam 302 player.CameraEuler {player.CameraEuler:F1} (want 90, 0, 320/-40)");
            CheckKeysAgainstCamera("lock-302", player, cam);

            // Gamepad left stick up and up-right feed the same WorldDir (x right, y forward) and project to screen up / up-right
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

            // Reset back to Follow camera
            field.Triggers.ResetCamera(0f);
            stage = 3;
            waitFrames = 0;
            return;
        }

        if (stage == 3)
        {
            if (waitFrames++ < 2) return;
            Check(field.TriggerCamera.ModeType == TriggerCamera.Target, $"reset returned to Target ({field.TriggerCamera.ModeType})");
            Check(Mathf.Abs(Mathf.RadToDeg(player.CameraYaw) - (-45f)) < 1f,
                $"follow yaw restored {Mathf.RadToDeg(player.CameraYaw):F2}deg (want -45deg)");
            CheckKeysAgainstCamera("follow-restored", player, cam);
            GD.Print(fails == 0 ? "move-camera-relative: PASS" : $"move-camera-relative: FAIL ({fails})");
            GetTree().Quit(fails == 0 ? 0 : 1);
        }
    }
}
