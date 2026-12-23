using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Pictures of a map with the full-screen effects off and on, from one camera (res://tests/screen_pass_shot.tscn, needs a
/// display and the game data): it opens field.tscn, waits for the load, stops the tree, and for each step saves
/// &lt;dir&gt;/&lt;name&gt;.png and prints the running kinds, the draws and the changed share of the picture against the first step.
/// Args after `--`: the field's own (--field XBLOCK --spawn x,y,z --no-npcs), --eye x,y,z and --look x,y,z (the camera and its
/// direction in the client's units; without them the field's camera), --fov DEG, --dir SHOTDIR, and
/// --steps "name:key=value,key=value;name2:..." with the keys:
/// <list type="bullet">
/// <item>screen=off: the running passes and the mask are not drawn, as if the field played none</item>
/// <item>fx: an effect xml of the packs without its "effect/": its screen parts play for the own player</item>
/// <item>alone: the effects of the steps before are gone first</item>
/// <item>weather: the field property weather (0 to 7) set on the field first</item>
/// <item>t: the seconds the effects have run (1)</item>
/// <item>scale: the 3D scale, under 1 with FSR</item>
/// <item>hdr=off: the client's HDR option off (the bloom only converts the picture)</item>
/// <item>want: the type numbers that must run, joined by +, or none</item>
/// </list>
/// Quits with 0 after the last step, 1 when a step's want does not hold, 2 when the field does not load in time or a step has no
/// effect.
/// </summary>
public partial class ScreenPassShot : Node
{
    const int LoadFrames = 60 * 300;
    readonly List<(string Name, Dictionary<string, string> Set)> steps = new();
    string dir = "user://screen_pass_shot";
    Vector3? eye;
    Vector3 look = Vector3.Forward;
    float fov = 40;
    byte[] first;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--dir") dir = args[i + 1];
            if (args[i] == "--eye") eye = Point(args[i + 1]);
            if (args[i] == "--look") look = Point(args[i + 1]).Normalized();
            if (args[i] == "--fov") fov = Number(args[i + 1]);
            if (args[i] == "--steps")
                foreach (var s in args[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = s.Split(':', 2);
                    steps.Add((p[0], (p.Length > 1 ? p[1] : "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(kv => kv[0], kv => kv[^1])));
                }
        }
        if (steps.Count == 0) { steps.Add(("before", new() { ["screen"] = "off" })); steps.Add(("after", new())); }
        dir = ProjectSettings.GlobalizePath(dir);
        DirAccess.MakeDirRecursiveAbsolute(dir);
        CallDeferred(MethodName.Move);
    }

    static float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static Vector3 Point(string s)
    {
        var v = s.Split(',').Select(Number).ToArray();
        return FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(v[0], v[1], v[2]));
    }

    async void Move()
    {
        var tree = GetTree();
        GetParent().RemoveChild(this);
        tree.Root.AddChild(this);
        tree.ChangeSceneToFile("res://field.tscn");
        int code = 2;
        try { code = await Shots(tree); }
        catch (Exception e) { GD.PrintErr("screen pass shot: FAIL " + e); }
        GD.Print($"screen pass shot: {(code == 0 ? "ok" : "FAIL")}");
        tree.Quit(code);
    }

    async System.Threading.Tasks.Task<int> Shots(SceneTree tree)
    {
        async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(tree, SceneTree.SignalName.ProcessFrame); }
        for (int i = 0; !(Field.LoadComplete && tree.CurrentScene is Field); i++)
        {
            if (i > LoadFrames) { GD.PrintErr("screen pass shot: FAIL the field did not load"); return 2; }
            await Frames(1);
        }
        await Frames(240);
        tree.Paused = true;
        RendererSettings.ApplyAtStartup();
        var root = tree.Root;
        var cam = root.GetCamera3D();   // the field's own, with its bloom and glow; the stopped field leaves it where it is put
        if (eye is { } at)
        {
            cam.Fov = fov;
            cam.LookAtFromPosition(at, at + look * 100, Vector3.Up);
        }
        GD.Print($"screen pass shot: {RenderProbe.Device()}, window {root.Size}, hdr 2D {HdrOutput.Hdr2DActive}, path tracing {Settings.PathTracing}, ray shadows {Settings.RtShadows}, camera {cam.GlobalPosition}");
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new EffectTable(packs);
        var kinds = ScreenPassNode.Kinds.Append(EffectSkipTable.TypeScreenMasking).ToArray();
        bool bad = false;
        foreach (var (name, set) in steps)
        {
            float scale = set.TryGetValue("scale", out var sc) ? Number(sc) : 1;
            root.Scaling3DMode = scale < 1 ? Viewport.Scaling3DModeEnum.Fsr : Viewport.Scaling3DModeEnum.Bilinear;
            root.Scaling3DScale = scale;
            foreach (var e in cam.Compositor?.CompositorEffects ?? new())
                if (e is Ms2Bloom bloom) bloom.ConvertOnly = set.TryGetValue("hdr", out var hdr) && hdr == "off";
            if (set.TryGetValue("weather", out var weather)) ((Field)tree.CurrentScene).ApplyWeatherProperty((byte)Number(weather));
            if (set.ContainsKey("alone"))
                foreach (int k in kinds) ScreenEffects.Current.Running(k)?.Free();
            if (set.TryGetValue("fx", out var fx))
            {
                var parts = table.Get(fx)?.Where(p => p.Post != null).ToList();
                if (parts is not { Count: > 0 }) { GD.PrintErr($"screen pass shot: FAIL {fx} has no screen part"); return 2; }
                foreach (var p in parts) ScreenEffects.Current.Play(p, EffectOwner.OfKind(1), kept: true);
            }
            bool off = set.TryGetValue("screen", out var screen) && screen == "off";
            // the tree is stopped: the effects run here, for the time asked
            for (float t = set.TryGetValue("t", out var ts) ? Number(ts) : 1; t > 0 && !off; t -= 1 / 30f)
                foreach (int k in kinds) ScreenEffects.Current.Running(k)?._Process(1 / 30.0);
            string running = string.Join("+", kinds.Where(k => ScreenEffects.Current.Running(k) != null).OrderBy(k => k));
            if (set.TryGetValue("want", out var want) && want != (running == "" ? "none" : running)) { GD.PrintErr($"screen pass shot: FAIL {name} runs {running}, not {want}"); bad = true; }
            foreach (int k in kinds)
                if (ScreenEffects.Current.Running(k) is { } node)
                    foreach (var c in node.GetChildren())
                        if (c is CanvasLayer l) l.Visible = !off;
            await Frames(Settings.PathTracing ? 200 : 30);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var tex = root.GetTexture();
            using var img = tex.GetImage();
            if (HdrOutput.Hdr2DActive) img.LinearToSrgb();
            img.Convert(Image.Format.Rgb8);
            img.SavePng($"{dir}/{name}.png");
            var now = img.GetData();
            first ??= now;
            int changed = 0;
            for (int i = 0; i < now.Length && now.Length == first.Length; i += 3)
                if (Math.Abs(now[i] - first[i]) + Math.Abs(now[i + 1] - first[i + 1]) + Math.Abs(now[i + 2] - first[i + 2]) > 12) changed++;
            GD.Print($"screen pass shot {name}: running {string.Join(" ", kinds.Where(k => ScreenEffects.Current.Running(k) != null))}, scale {root.Scaling3DScale:0.00} {root.Scaling3DMode}, " +
                     $"{changed * 300.0 / now.Length:0.0} % of the pixels differ from the first step, draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)}");
        }
        return bad ? 1 : 0;
    }
}
