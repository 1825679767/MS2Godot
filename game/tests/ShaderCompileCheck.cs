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
/// (the forms ModelBuilder, the path tracer and the lamp shadows ask for; the character shader in the forms its meshes take,
/// ModelBuilder.CharacterForms, crossed with its other names; the forms with RT are the path tracer's branch parsed as a raster
/// shader, marked so, not the path tracer's own hit-shader build), and the shaders built from C# strings (EffectInstance's every form, SwooshEffect, CombatLayer,
/// FieldRain, ScreenBrightness, ColorMap, NativeMask, the path tracer's sky), enumerated by the classes that build them so the two
/// cannot drift. Forms are drawn in batches; a batch that logs an error is drawn again form by form to name the form. No logged error is
/// dropped: a shader-language error is the form's own when it is logged on the thread that sets the form, every other error
/// (a build a worker thread finishes late) is claimed by the batch's judgement, or reported as late after it.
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

    /// <summary>Collects the engine's logged errors (called from any thread). Nothing is dropped: an error stays in the log
    /// until a form claims it. The shader language's own errors (a parse error, too many varyings) are logged on the thread
    /// that sets the shader, so those are told apart by their thread; the builds the engine's worker threads do (the SPIR-V
    /// compile, the pipeline build) log whenever they finish, and stay unclaimed until a batch's judgement or the next
    /// one's start takes them.</summary>
    sealed partial class Capture : Logger
    {
        readonly object gate = new();
        readonly List<(int Thread, string Text, bool Claimed)> log = new();
        readonly int mainThread = System.Environment.CurrentManagedThreadId;

        /// <summary>How many errors were logged so far: a mark to claim from.</summary>
        public int Count { get { lock (gate) return log.Count; } }

        public void Record(string text) { lock (gate) log.Add((System.Environment.CurrentManagedThreadId, text, false)); }

        /// <summary>The unclaimed errors logged since <paramref name="from"/> (those of the thread that made the capture only,
        /// with <paramref name="mainThreadOnly"/>), now claimed.</summary>
        public List<string> Claim(int from, bool mainThreadOnly)
        {
            var found = new List<string>();
            lock (gate)
                for (int i = from; i < log.Count; i++)
                {
                    var (thread, text, claimed) = log[i];
                    if (claimed || (mainThreadOnly && thread != mainThread)) continue;
                    log[i] = (thread, text, true);
                    found.Add(text);
                }
            return found;
        }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType == (int)ErrorType.Warning) return;
            var text = !string.IsNullOrWhiteSpace(rationale) ? rationale : code;
            // the engine's disk cache of built shaders logs these when it reads a cache file another form's build is still
            // writing (a short header, or a variant shorter than its table says; the form is then built from source): not a
            // form's failure
            if ((code ?? "").Contains("shader_file_header") || function == "_load_from_cache") return;
            Record((text ?? "").Trim().Split('\n')[0] + (file != null ? $" ({System.IO.Path.GetFileName(file)}:{line})" : ""));
        }
    }

    static readonly Regex Include = new(@"^\s*#include\s+""res://shaders/([\w.]+)""\s*$", RegexOptions.Multiline);
    static readonly Regex Tested = new(@"^\s*#(?:ifdef|ifndef)\s+(\w+)|defined\s*\(\s*(\w+)\s*\)", RegexOptions.Multiline);
    static readonly Regex IfLine = new(@"^\s*#(?:el)?if\b(.*)$", RegexOptions.Multiline);
    static readonly Regex DefinedTerm = new(@"defined\s*\(\s*\w+\s*\)|\bdefined\s+\w+");
    static readonly Regex Word = new(@"[A-Za-z_]\w*");
    static readonly Regex Defined = new(@"^\s*#define\s+(\w+)", RegexOptions.Multiline);
    static readonly Regex TypeOf = new(@"^\s*shader_type\s+(\w+)\s*;", RegexOptions.Multiline);

    /// <summary>Names a shader's included files test that no builder sets for it: ms2_fog.gdshaderinc declares fog_share unless
    /// the including shader defines MS2_FOG_SHARE_PACKED and names it a component of its own varying (field_lit does, the
    /// character shader does not), so that define on the character shader is not a form but a shader without fog_share.
    /// BLEND and ONE are set by the character form (ModelBuilder.CharacterForms) with its render mode line, not crossed with it.
    /// OWN_LIGHTS goes with a blend form and a cull alone (ModelBuilder.OwnLightsShaderForms, in <see cref="BuiltForms"/>);
    /// CHARACTER and DYE with a blend form (ModelBuilder.CharacterFieldForms, there too).</summary>
    static readonly Dictionary<string, string[]> NotForms = new()
    {
        ["character_lit.gdshader"] = new[] { "MS2_FOG_SHARE_PACKED", "BLEND", "ONE" },
        ["field_lit.gdshader"] = new[] { "OWN_LIGHTS", "CHARACTER", "DYE" },
    };

    /// <summary>The names a source's conditionals test: #ifdef and #ifndef names, defined(NAME) terms, and every other word of an
    /// #if or #elif line (a bare NAME is true when it is defined, as 1).</summary>
    internal static IEnumerable<string> TestedNames(string expanded)
    {
        foreach (Match m in Tested.Matches(expanded)) yield return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        foreach (Match m in IfLine.Matches(expanded))
        {
            var rest = DefinedTerm.Replace(m.Groups[1].Value, " ");
            foreach (Match w in Word.Matches(rest)) yield return w.Value;
        }
    }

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
            var names = TestedNames(expanded)
                .Where(n => !own.Contains(n) && !(NotForms.TryGetValue(file, out var not) && not.Contains(n))).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            if (names.Length > 14) throw new InvalidOperationException($"{file}: {names.Length} tested names");
            int at = src.IndexOf('\n', src.IndexOf("shader_type", StringComparison.Ordinal)) + 1;
            // the character shader's forms are the ones its meshes take (render mode line and BLEND / ONE together)
            var character = file == "character_lit.gdshader" ? ModelBuilder.CharacterForms().ToArray() : new[] { (Modes: (string)null, Defines: "") };
            for (int mask = 0; mask < 1 << names.Length; mask++)
            {
                var on = names.Where((_, i) => (mask & 1 << i) != 0).ToArray();
                var defs = string.Concat(on.Select(n => $"#define {n}\n"));
                // RT is never defined by the game: the engine adds it for the path tracer's hit shaders, which this check does not
                // build, so a form with it is that branch parsed as a raster shader
                bool rt = on.Contains("RT");
                foreach (var (mode, formDefs) in character)
                {
                    var code = mode == null ? (defs.Length == 0 ? src : src.Insert(at, defs)) : ModelBuilder.CharacterCode(src, mode, formDefs + defs);
                    var label = string.Join(" ", on.Append(mode == null ? null : mode + (formDefs.Length == 0 ? "" : " " + formDefs.Replace("#define ", "").Replace("\n", " ").Trim())).Where(x => x != null));
                    yield return new Form(rt ? file + " (RT branch as raster)" : file, $"{file} [{(label.Length == 0 ? "no defines" : label)}]{(rt ? " (RT branch parsed as raster)" : "")}", type, code);
                }
            }
        }
    }

    static IEnumerable<(string Name, string Code)> BuiltForms() =>
        Net.EffectInstance.ShaderForms()
            .Concat(Net.SwooshEffect.ShaderForms())
            .Concat(World.AoeTelegraphProjector.ShaderForms())
            .Concat(Net.CombatLayer.ShaderForms())
            .Concat(World.FieldRain.ShaderForms())
            .Concat(ScreenBrightness.ShaderForms())
            .Concat(World.ScreenPassNode.ShaderForms())
            .Concat(Ui.ColorMap.ShaderForms())
            .Concat(Ui.Native.NativeMask.ShaderForms())
            .Concat(Ui.DamageText.ShaderForms())
            .Concat(ModelBuilder.OwnLightsShaderForms())
            .Concat(ModelBuilder.CharacterFieldForms())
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

    /// <summary>SHADERCHECK_INJECT=show or =late: logs a made-up error from a worker thread in the third batch, while the batch's
    /// forms are being set (show) or just after the batch was judged (late), as a build a worker thread finishes late would. The
    /// run must then fail, naming that batch: the proof that such errors are reported and not dropped.</summary>
    static readonly string Inject = System.Environment.GetEnvironmentVariable("SHADERCHECK_INJECT");

    void InjectDuringShow(Form f)
    {
        if (Inject == "show" && drawn > 2 * Batch && drawn <= 3 * Batch && !injected) { injected = true; Task.Run(() => capture.Record("injected error (show)")).Wait(); }
    }

    void InjectLate()
    {
        if (Inject == "late" && drawn > 2 * Batch && drawn <= 3 * Batch && !injected) { injected = true; Task.Run(() => capture.Record("injected error (late)")).Wait(); }
    }

    bool injected;

    /// <summary>The check's own parts, before any form is built: a worker thread's error is never taken for a form's parse error
    /// and never lost, and the form lists the builders derive their states from still cover every state the run-time paths
    /// produce (a new cull, depth state or blend form that reaches a builder but not its list fails here).</summary>
    void SelfCheck()
    {
        var c = new Capture();
        int mark = c.Count;
        Task.Run(() => c.Record("worker error")).Wait();
        c.Record("parse error");
        var parse = c.Claim(mark, true);
        var rest = c.Claim(0, false);
        if (parse.Count != 1 || parse[0] != "parse error" || rest.Count != 1 || rest[0] != "worker error" || c.Claim(0, false).Count != 0)
            selfFails.Add($"the error log mis-attributes: parse [{string.Join("; ", parse)}], rest [{string.Join("; ", rest)}]");
        c.Dispose();

        var states = Net.EffectInstance.RenderModeStates().ToHashSet();
        var characterForms = ModelBuilder.CharacterForms().ToHashSet();
        foreach (var draw in new[] { 0, 1, 2, 3 })
            foreach (var z in new[] { 0, 1, 2, 3 })
                foreach (var mirrored in new[] { false, true })
                {
                    var m = new Ms2.Formats.Model.ModelMesh { DrawMode = draw, ZFlags = z };
                    var state = Net.EffectInstance.RenderModes(m, mirrored);
                    if (!states.Contains(state)) selfFails.Add($"render mode line '{state}' (draw mode {draw}, z flags {z}, mirrored {mirrored}) is not in RenderModeStates");
                }
        for (int flags = -1; flags < 1 << 13; flags++)
            foreach (var draw in new[] { 0, 2, 3 })
                foreach (var z in new[] { 0, 3 })
                {
                    var m = new Ms2.Formats.Model.ModelMesh { AlphaFlags = flags, DrawMode = draw, ZFlags = z };
                    var form = ModelBuilder.CharacterForm(m);
                    if (!characterForms.Contains(form)) selfFails.Add($"character form '{form.Modes}' + '{form.Defines.Replace('\n', ' ')}' (alpha flags {flags}) is not in CharacterForms");
                    if (m.Blend == Ms2.Formats.Model.BlendForm.Opaque) continue;
                    var (add, one) = Net.EffectInstance.BlendPair(m.Blend);
                    if (!Net.EffectInstance.Blends.Any(b => b.Add == add && b.One == one)) selfFails.Add($"blend (add {add}, one {one}) of alpha flags {flags} is not in Blends");
                    if (selfFails.Count > 20) return;
                }
    }

    readonly List<string> selfFails = new();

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
            SelfCheck();
            foreach (var f in selfFails.Distinct().Take(10)) { failing++; failLines.Add($"SHADER FAIL (form lists) {f}"); }
            var forms = AllForms();
            SetUpViews();
            await Frames(3);
            capture.Claim(0, false);   // what the set-up logged is not a form's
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
            ReportLate();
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

    int drawn;
    List<Form> lastBatch;

    /// <summary>The errors that arrived after their batch was judged clean (a build a worker thread finished late): one failure
    /// naming the batch they came after, since which of its forms they belong to is not known.</summary>
    void ReportLate()
    {
        var late = capture.Claim(0, false);
        if (late.Count == 0) return;
        failing++;
        failLines.Add(lastBatch == null
            ? $"SHADER FAIL (before the first batch, form unknown): {Joined(late)}"
            : $"SHADER FAIL {lastBatch[0].Name} (late: after its batch of {lastBatch.Count} forms was judged): {Joined(late)}");
    }

    static string Joined(List<string> errors) => errors.Count == 1 ? errors[0] : $"{errors[0]} (+{errors.Count - 1} more)";

    /// <summary>Draws the forms, and when the engine logged an error meanwhile, each form of the batch again alone.</summary>
    async Task Draw(List<Form> batch)
    {
        if ((drawn += batch.Count) / 256 != (drawn - batch.Count) / 256)
            GD.Print($"shader compile check: {drawn} forms drawn, {failing} failing, {(DateTime.UtcNow - started).TotalSeconds:0} s, {OS.GetStaticMemoryUsage() / 1048576} MB engine, {StatusMb("VmRSS")} MB process");
        ReportLate();
        var shown = Show(batch, out var parseErrors);   // a form the shader language refuses logs while it is set
        foreach (var (f, error) in parseErrors) Fail(f, error);
        await Frames(ParseOnly ? 2 : SettleFrames);
        Clear(shown);
        lastBatch = batch;
        var batchErrors = capture.Claim(0, false);
        InjectLate();   // after the batch was judged: the next batch's ReportLate (or the final one) must find it
        if (batchErrors.Count == 0) return;
        var rest = batch.Where(f => !parseErrors.Any(p => p.Form == f)).ToList();
        if (rest.Count == 0) { failing++; failLines.Add($"SHADER FAIL {batch[0].Name} (batch of {batch.Count}, errors after its forms' own): {Joined(batchErrors)}"); return; }
        if (rest.Count == 1) { Fail(rest[0], Joined(batchErrors)); return; }
        int named = 0;
        foreach (var f in rest)
        {
            var one = Show(new List<Form> { f }, out var oneParse);
            await Frames(ParseOnly ? 2 : SettleFrames);
            Clear(one);
            var own = capture.Claim(0, false);
            if (oneParse.Count > 0) { Fail(f, oneParse[0].Error); named++; }
            else if (own.Count > 0) { Fail(f, Joined(own)); named++; }
        }
        if (named == 0)
        {
            // the batch logged an error that no form of it logs alone: the batch counts as failing, named by its first form
            failing++;
            failLines.Add($"SHADER FAIL {rest[0].Name} (and {rest.Count - 1} drawn with it, not repeated alone): {Joined(batchErrors)}");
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
            int mark = capture.Count;
            mat.Shader = shader;
            var parse = capture.Claim(mark, true);   // the main thread's errors since the mark are this form's; a worker thread's stay in the log
            if (parse.Count > 0) parseErrors.Add((f, Joined(parse)));
            InjectDuringShow(f);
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
