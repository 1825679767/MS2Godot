using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/camera_pull.tscn) of the camera's pull near a prop or an npc that asks for it (Field.PullCameraBack) in a
/// real field: on the cargo car's floor in 02010086 (112 panels with CameraExtraDistance 600 and checkCameraDistance 150) the
/// view at the farthest zoom glides 600 out and back to where it was, without a step larger than the glide's own; an npc's pull
/// does the same; while the lock camera, the free camera, the photo mode or the home camera runs nothing moves and
/// the glide follows the return; the look-center camera glides itself; the camera on someone else still asks the own player's
/// place; the wider zoom option never brings the view nearer.
///   godot-mono --headless --path . res://tests/camera_pull.tscn -- --options-file &lt;fresh file&gt; --field 02010086_bf --spawn 4350,2250,1200 --no-npcs [--dir &lt;pictures&gt;]
/// Quits with 0 when it holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class CameraPullCheck : Node
{
    const int LoadFrames = 60 * 300;
    int fails;
    string dir;
    Field field;
    Player player;
    TargetCameraZoom zoom;
    float far, biggest;   // the farthest zoom; the largest step of a drawn frame per 60 fps frame of its time and per pass
    string worst = "";   // that frame

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = 1000;   // after the field: a frame reads what the field did in it
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--dir") dir = args[i + 1];
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
        Run();
    }

    void Check(bool ok, string what) { GD.Print($"camera pull: {(ok ? "ok" : "FAIL")} {what}"); if (!ok) fails++; }

    async Task Frame()
    {
        float before = zoom?.Distance ?? 0;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (zoom != null && field.LastCameraDt > 0)
        {
            // a blocked view takes more passes in the frame, each with its own step (TargetCameraZoom.MaxPasses)
            float step = MathF.Abs(zoom.Distance - before) / MathF.Max(field.LastCameraDt * 60f, 0.05f) / Math.Max(field.LastFollowPasses, 1);
            if (step <= biggest) return;
            biggest = step;
            worst = $"{before:F1} to {zoom.Distance:F1} in {field.LastCameraDt * 1000f:F1} ms, {field.LastFollowPasses} passes";
        }
    }

    async Task Seconds(float s) { for (double t = 0; t < s; t += GetProcessDeltaTime()) await Frame(); }

    async Task Shot(string name)
    {
        if (dir == null || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
        GD.Print($"camera pull: picture {name} at distance {zoom.Distance:F0}");
    }

    bool At(float extra) => MathF.Abs(zoom.Distance - (far + extra)) < 0.01f && zoom.ExtraDistance == extra;
    /// <summary>The source is gone: the limit is the player height's again and the view stands where the player had it.</summary>
    bool Back => MathF.Abs(zoom.Distance - far) < 0.01f && zoom.ExtraDistance == 200f;
    string Now => $"distance {zoom.Distance:F1} (farthest {far:F0}), extra {zoom.ExtraDistance:F0}";

    /// <summary>The view at the farthest zoom with nothing in range, as a field starts.</summary>
    async Task Rest(Vector3 away)
    {
        player.GlobalPosition = away;
        await Seconds(2f);
        zoom.SetView(far, null);
        await Seconds(0.5f);
    }

    async void Run()
    {
        try { await Steps(); }
        catch (Exception e) { GD.PrintErr(e); fails++; }
        GD.Print(fails == 0 ? "camera pull: PASS" : $"camera pull: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    async Task Steps()
    {
        for (int i = 0; !(Field.LoadComplete && GetTree().CurrentScene is Field); i++)
        {
            if (i > LoadFrames) { GD.Print("camera pull: FAIL the field did not load"); GetTree().Quit(2); return; }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        field = (Field)GetTree().CurrentScene;
        player = field.GetChildren().OfType<Player>().First();
        await Seconds(3f);   // landed
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        zoom = (TargetCameraZoom)typeof(Field).GetField("zoom", Any).GetValue(field);
        far = zoom.MaxZoom;
        player.ProcessMode = ProcessModeEnum.Disabled;   // it stays where it is put
        var on = player.GlobalPosition;
        var off = on + new Vector3(20000f, 0, 0);
        Check(field.CameraProps.Count == 112, $"{field.CameraProps.Count} props pull (112 in the data)");

        // the props, with the pictures at one place
        await Rest(off);
        Check(zoom.ExtraDistance == 200f && zoom.Distance == far, "off the car: " + Now);
        long before = field.CameraProps.Measured;
        player.GlobalPosition = on;
        zoom.SetView(far, null);
        field.CameraNpcs = null;
        await Frame();
        await Shot("prop-0-before");
        biggest = 0;
        for (int i = 1; i <= 3; i++) { await Seconds(0.12f); await Shot($"prop-{i}-glide"); }
        await Seconds(4f);
        await Shot("prop-4-after");
        Check(At(600f), "on the car: " + Now);
        Check(biggest is > 1f and <= 18.1f, $"the largest step {biggest:F1} a 60 fps frame (18 along the view line): {worst}");
        Check(field.CameraProps.Measured > before, "the props were measured");
        before = field.CameraProps.Measured;
        await Seconds(1f);
        Check(field.CameraProps.Measured == before, $"standing still measures nothing ({field.CameraProps.Measured - before})");
        player.GlobalPosition = off;
        biggest = 0;
        await Seconds(3f);
        Check(Back, "off the car again: " + Now);
        Check(biggest is > 1f and <= 18.1f, $"the largest step back {biggest:F1}: {worst}");

        // an npc's pull, and the other camera modes over it
        var npcs = field.CameraNpcs = new CameraExtraSources();
        var tc = field.TriggerCamera;
        async Task Under(string what, Action enter, Action leave)
        {
            await Rest(off);
            enter();
            await Seconds(0.2f);
            float d = zoom.Distance;
            var boss = npcs.Add(500f, 2500f, off.X + 1000f, off.Z);
            await Seconds(0.5f);
            Check(zoom.ExtraDistance == 200f && zoom.Distance == d, $"{what}: nothing moves under it, {Now}");
            leave();
            biggest = 0;
            await Seconds(2f);
            Check(At(500f), $"{what}: the glide after it, {Now}");
            Check(biggest <= 27.1f, $"{what}: the largest step {biggest:F1}: {worst}");
            npcs.Remove(boss);
            await Seconds(2f);
            Check(Back, $"{what}: back, {Now}");
        }
        tc.SetSetting(tc.TargetSetting);
        await Under("the lock camera", () => tc.SetMode(TriggerCamera.Lock, false), () => tc.SetMode(TriggerCamera.Target, false));
        await Under("the free camera", () => field.SetFreeCamera(true), () => field.SetFreeCamera(false));
        await Under("the photo mode", () => field.SetPhotoModeCamera(true), () => field.SetPhotoModeCamera(false));
        await Under("the home camera", () => field.ApplyHomeCamera(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ), () => field.ResetTriggerCamera(0f));

        // the look-center camera takes the pull itself and the follow camera waits under it
        await Rest(off);
        tc.SetMode(TriggerCamera.LookCenter, false);
        await Seconds(0.2f);
        var look = tc.LookCenterMode;
        float start = look.Distance;
        var source = npcs.Add(500f, 2500f, off.X + 1000f, off.Z);
        await Seconds(2f);
        Check(start == far && look.Distance == far + 500f && zoom.ExtraDistance == 200f, $"the look-center camera: {start:F0} to {look.Distance:F0}; the follow camera's {Now}");
        // made again, and made from a follow camera that is pulled already: it starts at the farthest zoom and glides out itself
        tc.SetMode(TriggerCamera.Target, false);
        await Seconds(2f);
        Check(At(500f), "back in the follow camera with the npc in range: " + Now);
        tc.SetMode(TriggerCamera.LookCenter, false);
        look = tc.LookCenterMode;
        await Seconds(2f);
        Check(look.Distance == far + 500f, $"the look-center camera made near the npc: {look.Distance:F0}");
        npcs.Remove(source);
        await Seconds(2f);
        Check(look.Distance == far, $"the look-center camera back: {look.Distance:F0}");
        tc.SetMode(TriggerCamera.Target, false);

        // the camera on someone else: the own player's place counts
        await Rest(off);
        var other = off + new Vector3(0, 0, 9000f);
        field.SetCameraTarget(new Field.OtherCameraTarget(() => other, () => null, _ => { }, _ => { }), false);
        source = npcs.Add(500f, 2500f, off.X, off.Z);
        await Seconds(2f);
        Check(At(500f), "the camera on someone else, the npc near the own player: " + Now);
        npcs.Remove(source);
        source = npcs.Add(400f, 2500f, other.X, other.Z);
        await Seconds(2f);
        Check(Back, "the npc near the watched one only: " + Now);
        npcs.Remove(source);
        field.SetCameraTarget(null, false);

        // the wider zoom option: a view farther than the original's pull stays, and an option page saved in the glide back cuts nothing
        Settings.CameraZoomMax = 200;
        field.ApplyExperimentalCamera();
        await Rest(off);
        zoom.SetView(far + 700f, null);
        source = npcs.Add(500f, 2500f, off.X, off.Z);
        await Seconds(1.5f);
        Check(zoom.Distance == far + 700f, "the wider zoom, past the pull: " + Now);
        npcs.Remove(source);
        Settings.CameraZoomMax = 100;
        field.ApplyExperimentalCamera();
        await Rest(off);
        source = npcs.Add(500f, 2500f, off.X, off.Z);
        await Seconds(2f);
        npcs.Remove(source);
        await Seconds(0.1f);
        float gliding = zoom.Distance;
        field.ApplyExperimentalCamera();
        Check(gliding > far + 200f && zoom.Distance == gliding, $"the option page saved in the glide back: {gliding:F1} to {zoom.Distance:F1}");
        await Seconds(2f);
        Check(Back, "and it glides on: " + Now);
    }
}
