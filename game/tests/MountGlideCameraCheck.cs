using System;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/mount_glide_camera.tscn) of the [camera] mount_glide_camera option (Ms2.Ui.MountGlideFraming,
/// not in the original): on the data's tallest mount the follow camera with the option off is the original's; with it on it
/// eases (the first frame goes only part of the way) to a ground distance of the framing's scale and a higher eye, with the
/// player's camera yaw unchanged, and back to the original's pose with it off. A glide (no mount) with it on is farther and
/// steeper than the same glide with it off.
///   godot-mono --headless --path . res://tests/mount_glide_camera.tscn -- --field 52000100_qd --no-npcs
/// Quits with 0 when it holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class MountGlideCameraCheck : Node
{
    const int LoadFrames = 60 * 300;
    /// <summary>Seconds each step waits: the follow camera's own ease (shown toward placed) settles within it.</summary>
    const float Settle = 4f;
    int frames, stage, fails, still;
    float t;
    Vector3 lastFeet;
    Vector3 offRel, onRel, glideOff, glideOn;   // the camera from the feet: mounted off/on, gliding off/on
    float offYaw, offAngle, firstShare = -1;
    Player player;
    Field field;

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

    void Check(bool ok, string what) { GD.Print($"mount glide camera: {(ok ? "ok" : "FAIL")} {what}"); if (!ok) fails++; }

    void Finish()
    {
        Settings.MountGlideCamera = false;
        GD.Print(fails == 0 ? "mount glide camera: PASS" : $"mount glide camera: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    static float Ground(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
    /// <summary>The angle from the up axis of the camera's back axis (from the look point to the eye), degrees.</summary>
    static float Angle(Camera3D cam) { var z = cam.GlobalBasis.Z; return Mathf.RadToDeg(MathF.Atan2(Ground(z), z.Y)); }

    public override void _Process(double delta)
    {
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field f))
        {
            if (++frames > LoadFrames) { GD.Print("mount glide camera: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        field = f;
        player ??= field.GetChildren().OfType<Player>().FirstOrDefault();
        var cam = GetViewport().GetCamera3D();
        if (player == null || cam == null) { if (++frames > LoadFrames) GetTree().Quit(2); return; }
        var rel = cam.GlobalPosition - player.GlobalPosition;
        t += (float)delta;
        switch (stage)
        {
            case 0:   // landed and still
            {
                var feet = player.GlobalPosition;
                still = feet.DistanceTo(lastFeet) < 0.01f ? still + 1 : 0;
                lastFeet = feet;
                if (still < 30 && t < 20f) return;
                Settings.MountGlideCamera = false;
                int id = TallestMount(field.Packs, out float h);
                Check(h > Ms2.Ui.MountGlideFraming.MountFrom, $"tallest mount {id} height {h}");
                var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), field.Packs);
                player.RideOn(Mount.Load(field.Packs, builder, id));
                stage = 1; t = 0;
                return;
            }
            case 1:   // mounted, option off: the original's framing
                if (t < Settle) return;
                Check(field.MountGlide.Idle, "option off: nothing framed");
                offRel = rel; offYaw = player.CameraYaw;
                Settings.MountGlideCamera = true;
                stage = 2; t = 0;
                return;
            case 2:   // option on: eases there, the first frame part of the way
            {
                if (firstShare < 0 && Ground(rel) != Ground(offRel))
                {
                    float aim = Ground(offRel) * AimScale();
                    firstShare = (Ground(rel) - Ground(offRel)) / (aim - Ground(offRel));
                    Check(firstShare > 0f && firstShare < 0.5f, $"the first framed frame goes {firstShare:P1} of the way (eased)");
                }
                if (t < Settle) return;
                onRel = rel;
                var fr = field.MountGlide;
                Check(MathF.Abs(Ground(onRel) / Ground(offRel) - fr.Scale) < 0.02f,
                      $"ground distance {Ground(offRel):F1} -> {Ground(onRel):F1}, x{Ground(onRel) / Ground(offRel):F3}, framing x{fr.Scale:F3}");
                Check(onRel.Y > offRel.Y + 0.9f * fr.Raise, $"eye height {offRel.Y:F1} -> {onRel.Y:F1}, raise {fr.Raise:F1}");
                Check(fr.Scale > 1.01f && fr.Raise > 1f, $"a tall mount is framed: x{fr.Scale:F3}, raise {fr.Raise:F1}");
                Check(MathF.Abs(player.CameraYaw - offYaw) < 1e-4f, $"the player's camera yaw kept: {offYaw:F5} -> {player.CameraYaw:F5}");
                Settings.MountGlideCamera = false;
                stage = 3; t = 0;
                return;
            }
            case 3:   // off again: back to the original's pose
                if (t < Settle) return;
                Check(field.MountGlide.Idle && rel.DistanceTo(offRel) < 0.05f, $"option off again: back to the original's pose (off by {rel.DistanceTo(offRel):F3}: {offRel} -> {rel})");
                player.RideOff();
                stage = 4; t = 0;
                return;
            case 4:   // a glide with the option off
                if (t < 1f) return;
                if (!player.StartGlide(1, 1, new GlideData { Id = 1, HeightLimit = 400 })) { Check(false, "the glide starts"); Finish(); return; }
                stage = 5; t = 0;
                return;
            case 5:
                if (t < Settle) return;
                Check(player.IsGliding, "gliding (option off)");
                glideOff = rel; offAngle = Angle(cam);
                Settings.MountGlideCamera = true;
                stage = 6; t = 0;
                return;
            case 6:
                if (t < Settle) return;
                Check(player.IsGliding, "gliding (option on)");
                glideOn = rel;
                Check(MathF.Abs(Ground(glideOn) / Ground(glideOff) - Ms2.Ui.MountGlideFraming.GlideScale) < 0.02f,
                      $"glide ground distance {Ground(glideOff):F1} -> {Ground(glideOn):F1}, x{Ground(glideOn) / Ground(glideOff):F3}");
                float steeper = offAngle - Angle(cam);
                Check(MathF.Abs(steeper - Ms2.Ui.MountGlideFraming.GlideDropDeg) < 0.2f, $"glide angle from up {offAngle:F2} -> {Angle(cam):F2} ({steeper:F2} steeper)");
                Finish();
                return;
        }
    }

    float AimScale()
    {
        Ms2.Ui.MountGlideFraming.Aim(player.Mount?.Data?.Height ?? 0f, false, out float s, out _, out _);
        return s;
    }

    static int TallestMount(PackSet packs, out float height)
    {
        int best = 0; height = 0;
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(e), out int id)) continue;
            RideData d;
            try { d = RideData.Load(packs, id); } catch (Exception) { continue; }
            if (d != null && d.Height > height && d.Height < 1000) { height = d.Height; best = id; }
        }
        return best;
    }
}
