using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Compile check for every shader form the game builds (res://tests/shader_compile.tscn, needs a display and a Vulkan device).
/// A shader the device cannot compile draws with the engine's error material and logs one error, which no check on the
/// source can fully stand in for (the headless renderer compiles nothing, and its limits differ: ShaderVaryingSlotsTests
/// counts varying slots statically, this is the full guard). Each form is drawn once in a small viewport, which makes the
/// renderer build it, and the errors the engine logs while it does are collected through a Logger.
/// The forms: every game/shaders .gdshader with every combination of the names its conditionals test and do not define
/// (the forms ModelBuilder, the path tracer and the lamp shadows ask for; the character shader also with the render modes
/// its meshes take), and the shaders built from C# strings (EffectInstance's every form, SwooshEffect, CombatLayer,
/// FieldRain, ScreenBrightness, ColorMap, the path tracer's sky), enumerated by the classes that build them so the two
/// cannot drift. Forms are drawn in batches; a batch that logs an error is drawn again form by form to name the form.
/// Prints one "SHADER FAIL" line per failing form (shader, defines, the first error) and a final "SHADER COMPILE CHECK"
/// count line; quits with 0 when every form compiled, 1 when a form failed, 2 when the check could not run (no Vulkan
/// device, or past its time limit). The quit is explicit and a watchdog ends the process if the engine's own quit stalls.
/// </summary>
public partial class ShaderCompileCheck : Node
{
    const int Batch = 16;
    const int SettleFrames = 6;
    const double LimitSeconds = 600;

    /// <summary>SHADERCHECK_MODE=parse: set every form on a material and let the engine build it, but draw nothing. The shader
    /// language's errors (parse errors, too many varyings, a missing include) are logged by that build, so this catches the
    /// failures a shader's source can have in a fraction of the time; what only a draw shows (a driver refusing the built
    /// pipeline) needs the default mode, which draws every form once.</summary>
    static readonly bool ParseOnly = System.Environment.GetEnvironmentVariable("SHADERCHECK_MODE") == "parse";

    sealed record Form(string Group, string Name, string Type, string Code);

    /// <summary>Collects the engine's logged errors (called from any thread).</summary>
    sealed partial class Capture : Logger
    {
        public readonly ConcurrentQueue<string> Errors = new();

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType == (int)ErrorType.Warning) return;
            var text = !string.IsNullOrWhiteSpace(rationale) ? rationale : code;
            // the engine's disk cache of built shaders logs this when it reads a cache file another form's build is still
            // writing (the form is then built from source): not a form's failure
            if ((code ?? "").Contains("shader_file_header")) return;
            Errors.Enqueue((text ?? "").Trim().Split('\n')[0] + (file != null ? $" ({System.IO.Path.GetFileName(file)}:{line})" : ""));
        }
    }

    static readonly Regex Include = new(@"^\s*#include\s+""res://shaders/([\w.]+)""\s*$", RegexOptions.Multiline);
    static readonly Regex Tested = new(@"^\s*#(?:ifdef|ifndef)\s+(\w+)|defined\s*\(\s*(\w+)\s*\)", RegexOptions.Multiline);
    static readonly Regex Defined = new(@"^\s*#define\s+(\w+)", RegexOptions.Multiline);
    static readonly Regex TypeOf = new(@"^\s*shader_type\s+(\w+)\s*;", RegexOptions.Multiline);

    /// <summary>The character shader's meshes also take these render mode lines (ModelBuilder.CharacterForm).</summary>
    static readonly string[] CharacterModes =
    {
        "cull_back", "cull_disabled", "cull_front",
        "blend_mix, cull_back, depth_draw_never", "blend_add, cull_disabled, depth_draw_never", "blend_premul_alpha, cull_disabled, depth_draw_never",
    };

    /// <summary>Names a shader's included files test that no builder sets for it: ms2_fog.gdshaderinc declares fog_share unless
    /// the including shader defines MS2_FOG_SHARE_PACKED and names it a component of its own varying (field_lit does, the
    /// character shader does not), so that define on the character shader is not a form but a shader without fog_share.</summary>
    static readonly Dictionary<string, string[]> NotForms = new()
    {
        ["character_lit.gdshader"] = new[] { "MS2_FOG_SHARE_PACKED" },
    };

    readonly Capture capture = new();
    readonly List<string> failLines = new();
    int failing;
    volatile bool finished;

    static string ReadShader(string file) => Godot.FileAccess.GetFileAsString("res://shaders/" + file);

    static string Expand(string src, int depth = 0)
    {
        if (depth > 8) throw new InvalidOperationException("include depth");
        return Include.Replace(src, m => Expand(ReadShader(m.Groups[1].Value), depth + 1));
    }

    /// <summary>Every form of every .gdshader: the source with a #define line for each name of the combination, put after
    /// the shader_type line as the builders do.</summary>
    static IEnumerable<Form> ShaderFileForms()
    {
        foreach (var file in DirAccess.GetFilesAt("res://shaders").Where(f => f.EndsWith(".gdshader", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal))
        {
            var src = ReadShader(file);
            var expanded = Expand(src);
            var type = TypeOf.Match(expanded).Groups[1].Value;
            var own = Defined.Matches(expanded).Select(m => m.Groups[1].Value).ToHashSet();
            var names = Tested.Matches(expanded).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
                .Where(n => !own.Contains(n) && !(NotForms.TryGetValue(file, out var not) && not.Contains(n))).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            if (names.Length > 14) throw new InvalidOperationException($"{file}: {names.Length} tested names");
            int at = src.IndexOf('\n', src.IndexOf("shader_type", StringComparison.Ordinal)) + 1;
            var modes = file == "character_lit.gdshader" ? CharacterModes : new string[] { null };
            for (int mask = 0; mask < 1 << names.Length; mask++)
            {
                var on = names.Where((_, i) => (mask & 1 << i) != 0).ToArray();
                var defs = string.Concat(on.Select(n => $"#define {n}\n"));
                foreach (var mode in modes)
                {
                    var code = mode == null ? src : src.Replace("render_mode cull_back;", $"render_mode {mode};");
                    yield return new Form(file, $"{file} [{(on.Length == 0 ? "no defines" : string.Join(" ", on))}]{(mode == null ? "" : " " + mode)}", type,
                        defs.Length == 0 ? code : code.Insert(at, defs));
                }
            }
        }
    }

    static IEnumerable<(string Name, string Code)> BuiltForms() =>
        Net.EffectInstance.ShaderForms()
            .Concat(Net.SwooshEffect.ShaderForms())
            .Concat(Net.CombatLayer.ShaderForms())
            .Concat(World.FieldRain.ShaderForms())
            .Concat(ScreenBrightness.ShaderForms())
            .Concat(Ui.ColorMap.ShaderForms())
            .Concat(Field.ShaderForms());

    static string GroupOf(string name)
    {
        var words = name.Split(' ');
        return words[0] == "effect" && words.Length > 1 ? words[0] + " " + words[1] : words[0];
    }

    static List<Form> AllForms()
    {
        var forms = ShaderFileForms().ToList();
        foreach (var (name, code) in BuiltForms())
            forms.Add(new Form(GroupOf(name), name, TypeOf.Match(code).Groups[1].Value, code));
        return forms;
    }

    SubViewport view3, view2, viewSky;
    Node3D root3;
    Control root2;
    WorldEnvironment skyEnv;
    DateTime started;

    public override void _Ready()
    {
        started = DateTime.UtcNow;
        OS.AddLogger(capture);
        // the engine's quit can stall in a render thread that is still compiling; this ends the process regardless
        var watchdog = new Thread(() =>
        {
            Thread.Sleep((int)((LimitSeconds + 60) * 1000));
            if (!finished) { Console.Error.WriteLine("SHADER COMPILE CHECK: watchdog, the scene did not finish"); System.Environment.Exit(2); }
        }) { IsBackground = true };
        watchdog.Start();
        _ = Run();
    }

    async Task Run()
    {
        int code = 2;
        try
        {
            if (RenderingServer.GetRenderingDevice() == null)
            {
                GD.Print("SHADER COMPILE CHECK: no rendering device (needs a display and the Vulkan renderer), nothing checked");
                return;
            }
            var forms = AllForms();
            SetUpViews();
            await Frames(3);
            capture.Errors.Clear();   // what the set-up logged is not a form's
            foreach (var type in new[] { "spatial", "canvas_item", "sky" })
            {
                var of = forms.Where(f => f.Type == type).ToList();
                int step = type == "sky" ? 1 : Batch;
                for (int i = 0; i < of.Count; i += step)
                {
                    if ((DateTime.UtcNow - started).TotalSeconds > LimitSeconds)
                    {
                        GD.Print($"SHADER COMPILE CHECK: past the {LimitSeconds:0} s limit after {i} of {of.Count} {type} forms, check unfinished");
                        return;
                    }
                    await Draw(of.GetRange(i, Math.Min(step, of.Count - i)));
                }
            }
            var other = forms.Where(f => f.Type is not ("spatial" or "canvas_item" or "sky")).ToList();
            foreach (var f in other) Fail(f, $"shader_type '{f.Type}' is not drawn by this check");
            // late errors: a build the renderer finished after its batch's frames
            await Frames(SettleFrames * 2);
            if (capture.Errors.TryDequeue(out var late))
            {
                var all = new List<string> { late };
                while (capture.Errors.TryDequeue(out var l)) all.Add(l);
                failing++;
                failLines.Add($"SHADER FAIL (after the last batch, form unknown): {all[0]} ({all.Count} errors)");
            }
            foreach (var l in failLines) GD.Print(l);
            GD.Print("forms per shader: " + string.Join(", ", forms.GroupBy(f => f.Group).Select(g => $"{g.Key} {g.Count()}")));
            GD.Print($"SHADER COMPILE CHECK: {forms.Count} forms, {failing} failing, {(DateTime.UtcNow - started).TotalSeconds:0.0} s, peak {StatusMb("VmHWM")} MB process");
            code = failing == 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            GD.Print($"SHADER COMPILE CHECK: the check itself failed: {e}");
        }
        finally
        {
            Quit(code);
        }
    }

    void SetUpViews()
    {
        view3 = new SubViewport { Size = new Vector2I(32, 32), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(view3);
        view3.AddChild(new Camera3D { Position = new Vector3(0, 0, 3), Near = 0.05f, Far = 100, Current = true, Compositor = Ms2Bloom.GammaOut() });
        view3.AddChild(new DirectionalLight3D { ShadowEnabled = true, RotationDegrees = new Vector3(-45, 30, 0) });
        root3 = new Node3D();
        view3.AddChild(root3);

        view2 = new SubViewport { Size = new Vector2I(32, 32), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, TransparentBg = true };
        AddChild(view2);
        root2 = new Control();
        view2.AddChild(root2);

        viewSky = new SubViewport { Size = new Vector2I(32, 32), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(viewSky);
        viewSky.AddChild(new Camera3D { Current = true, Compositor = Ms2Bloom.GammaOut() });
        skyEnv = new WorldEnvironment();
        viewSky.AddChild(skyEnv);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>Draws the forms, and when the engine logged an error meanwhile, each form of the batch again alone.</summary>
    int drawn;

    async Task Draw(List<Form> batch)
    {
        if ((drawn += batch.Count) / 256 != (drawn - batch.Count) / 256)
            GD.Print($"shader compile check: {drawn} forms drawn, {failing} failing, {(DateTime.UtcNow - started).TotalSeconds:0} s, {OS.GetStaticMemoryUsage() / 1048576} MB engine, {StatusMb("VmRSS")} MB process");
        var shown = Show(batch, out var parseErrors);   // a form the shader language refuses logs while it is set
        foreach (var (f, error) in parseErrors) Fail(f, error);
        await Frames(ParseOnly ? 2 : SettleFrames);
        Clear(shown);
        if (capture.Errors.IsEmpty) return;
        var batchErrors = new List<string>();
        while (capture.Errors.TryDequeue(out var e)) batchErrors.Add(e);
        var rest = batch.Where(f => !parseErrors.Any(p => p.Form == f)).ToList();
        if (rest.Count == 1) { Fail(rest[0], batchErrors[0]); return; }
        int named = 0;
        foreach (var f in rest)
        {
            var one = Show(new List<Form> { f }, out var oneParse);
            await Frames(ParseOnly ? 2 : SettleFrames);
            Clear(one);
            if (oneParse.Count > 0) { Fail(f, oneParse[0].Error); named++; capture.Errors.Clear(); }
            else if (capture.Errors.TryDequeue(out var first)) { Fail(f, first); named++; capture.Errors.Clear(); }
        }
        if (named == 0)
        {
            // the batch logged an error that no form of it logs alone: the batch counts as failing, named by its first form
            failing++;
            failLines.Add($"SHADER FAIL {rest[0].Name} (and {rest.Count - 1} drawn with it, not repeated alone): {batchErrors[0]}");
        }
    }

    /// <summary>A /proc/self/status size line (VmRSS now, VmHWM the peak) in MB; 0 where there is no /proc.</summary>
    static long StatusMb(string key)
    {
        try
        {
            foreach (var line in System.IO.File.ReadLines("/proc/self/status"))
                if (line.StartsWith(key + ":", StringComparison.Ordinal))
                    return long.Parse(line.Split(':')[1].Trim().Split(' ')[0]) / 1024;
        }
        catch (Exception) { }
        return 0;
    }

    void Fail(Form f, string error)
    {
        failing++;
        failLines.Add($"SHADER FAIL {f.Name}: {error}");
    }

    /// <summary>What a batch holds: the nodes it draws with, and the resources to release once it is done (the C# wrappers
    /// keep an engine resource alive until they are disposed, and a thousand compiled forms are gigabytes).</summary>
    sealed record Shown(List<Node> Nodes, List<IDisposable> Resources);

    Shown Show(List<Form> batch, out List<(Form Form, string Error)> parseErrors)
    {
        var shown = new Shown(new List<Node>(), new List<IDisposable>());
        var nodes = shown.Nodes;
        parseErrors = new List<(Form, string)>();
        foreach (var f in batch)
        {
            var shader = new Shader { Code = f.Code };
            var mat = new ShaderMaterial();
            shown.Resources.Add(shader); shown.Resources.Add(mat);
            capture.Errors.Clear();
            mat.Shader = shader;
            if (capture.Errors.TryDequeue(out var parse)) { parseErrors.Add((f, parse)); capture.Errors.Clear(); }
            switch (f.Type)
            {
                case var _ when ParseOnly:
                    break;
                case "spatial":
                    var mi = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(1, 1) }, MaterialOverride = mat };
                    root3.AddChild(mi); nodes.Add(mi); shown.Resources.Add(mi.Mesh);
                    break;
                case "canvas_item":
                    var cr = new ColorRect { Size = new Vector2(32, 32), Material = mat, Color = Colors.White, MouseFilter = Control.MouseFilterEnum.Ignore };
                    root2.AddChild(cr); nodes.Add(cr);
                    break;
                default:   // sky
                    skyEnv.Environment = new Godot.Environment
                    {
                        BackgroundMode = Godot.Environment.BGMode.Sky, Sky = new Sky { SkyMaterial = mat },
                    };
                    break;
            }
        }
        return shown;
    }

    static void Clear(Shown shown)
    {
        foreach (var n in shown.Nodes) { n.GetParent()?.RemoveChild(n); n.Free(); }
        foreach (var r in shown.Resources) r.Dispose();
    }

    void Quit(int code)
    {
        finished = true;
        OS.RemoveLogger(capture);
        GetTree().Quit(code);
        // the explicit quit above is the normal way out; if the engine's shutdown stalls, this ends the process
        new Thread(() => { Thread.Sleep(20000); System.Environment.Exit(code); }) { IsBackground = true }.Start();
    }
}
