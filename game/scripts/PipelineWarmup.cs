using Godot;
using FileAccess = Godot.FileAccess;

namespace Ms2Godot;

/// <summary>
/// Setup's pipeline warm-up. Once per install, and again when the GPU, its driver, the engine build or the settings that
/// change the pipelines (multisampling, path tracing) differ from the runs before, setup loads the offline start field in the
/// play scene (hud.tscn: the HUD over field.tscn, the start town with its npcs, the player and the field's effects; field.tscn
/// alone leaves about 2 MB of the pipelines the play scene draws uncompiled) in the root viewport, with the saved
/// renderer settings, under an opaque cover and with the sound muted. The engine compiles the pipelines that field's
/// materials and effects draw with and keeps them in its pipeline cache, so the first field of play takes them from there
/// instead of compiling them in its first frames. It waits for the field's load, then for the compiles to settle
/// (<see cref="PipelineWait"/>, the loading screen's bounded wait), and goes on to the game. Nothing is drawn, so nothing
/// compiles, while the window cannot draw (minimized): the wait starts over when it draws again. The cover takes the
/// input (the game's own nodes see none) and shows the time so far. Skipped headless and without a rendering device;
/// user://pipeline-warmup.txt holds what the runs were for (<see cref="PipelineWarmupStamp"/>). The engine writes its pipeline cache to
/// disk only after rendering/rendering_device/pipeline_cache/save_chunk_size_mb of new pipelines (3 MB) and at a clean
/// exit, and reads that setting at every pipeline it creates: the warm-up sets it to its least while it runs, so each new
/// pipeline schedules a save (on a worker thread, behind the cover) and a game that is then killed, not quit, keeps them.
/// A pipeline made while a save still runs schedules none (the engine retries at the next pipeline), so the field's last
/// compiles would wait for a later pipeline or the exit: after the settle the warm-up makes <see cref="FlushPipelines"/>
/// tiny compute pipelines, <see cref="FlushGapMs"/> apart, each new to the cache, so one comes after the last save ends.
/// </summary>
public sealed partial class PipelineWarmup : Node
{
    const string StampPath = "user://pipeline-warmup.txt";
    const string PlayScene = "res://ui/hud.tscn";
    /// <summary>A field load that gets no further for this long ends the warm-up.</summary>
    const double LoadCapMs = 60000;
    /// <summary>A window that does not draw for this long after the load (minimized and left) ends the warm-up without a
    /// stamp: the next start warms up again.</summary>
    const double UndrawnCapMs = 60000;
    const double LabelEveryMs = 500;
    internal const string LabelText = "Preparing the graphics for this device (once)...", OpeningText = "Opening the game's windows",
        FieldText = "Loading the field", FramesText = "Compiling the field's graphics: {0} frames so far";
    // the texts of the client's files, for the cover's lines
    System.Collections.Generic.Dictionary<string, string> words;
    /// <summary>The settle wait's caps: path tracing's first frames compile for over 5 s on a 3060 (the loading screen's
    /// cap), and the warm-up runs once, behind a cover.</summary>
    const int SettleCapFrames = 1800;
    const double SettleCapMs = 30000;
    const string SaveChunk = "rendering/rendering_device/pipeline_cache/save_chunk_size_mb";
    const double LeastSaveChunk = 0.000001;   // the setting's range starts here
    const int FlushPipelines = 6;
    const double FlushGapMs = 100;
    // frames the cover is drawn before the play scene opens: its windows are made in one frame, and the frames still queued
    // for the screen at its start (the setup's) would stay up all that time. The field then loads in frames of its own
    // (Field.SetupCover), and the bar shows how much of it is built
    const int CoverFrames = 3;
    const string FlushCode = "#version 450\nlayout(local_size_x = 1) in;\nlayout(constant_id = 0) const uint K = 0u;\n" +
        "layout(set = 0, binding = 0, std430) buffer B { uint v; } b;\nvoid main() { b.v = K; }\n";

    readonly string next, key;
    readonly bool tracing;
    long since, movedAt, settleSince, undrawnSince, labelAt;
    double loadMs, built = -1;
    PipelineWait wait = new(SettleCapFrames, SettleCapMs);
    bool loaded, settled, finished, masterMuted, inputDisabled, lampPass;
    int restarts, coverFrames, firstCompiling = -1;
    int flushed;
    long flushAt;
    readonly uint flushSeed = (uint)System.Environment.TickCount64;
    readonly FlushState flush = new();
    Variant saveChunk;
    CanvasLayer cover;
    StartupBackdrop backdrop;

    PipelineWarmup(string next, string key, bool tracing)
    {
        this.next = next;
        this.key = key;
        this.tracing = tracing;
        Name = nameof(PipelineWarmup);
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>Starts the warm-up when it is due and returns true: it changes to <paramref name="next"/> when it ends.
    /// False when it is not due; the caller goes on itself.</summary>
    public static bool Start(SceneTree tree, string next)
    {
#if MS2_TESTHOOKS
        // automated runs keep their timings: the warm-up runs in a test build only when asked
        if (TestHooks.Env(Hook.PIPELINE_WARMUP) != "1") return false;
#endif
        if (DisplayServer.GetName() == "headless" || RenderingServer.GetRenderingDevice() == null) return false;
        GameOptions.Load();
        bool tracing = PathTracer.Active;
        string key = Key(tracing);
        if (!PipelineWarmupStamp.Due(FileAccess.FileExists(StampPath) ? FileAccess.GetFileAsString(StampPath) : null, key)) return false;
        tree.Root.AddChild(new PipelineWarmup(next, key, tracing));
        return true;
    }

    /// <summary>What a warm-up is for: the GPU, its driver, the engine build and the game's shader sources
    /// (msbuild/ShaderSources.cs, hashed at build), then the settings (<see cref="PipelineWarmupStamp.SettingsMark"/>).
    /// A game update warms up again when it changes a shader source (its pipelines are new to the cache) and not
    /// otherwise; a new engine build always does.</summary>
    static string Key(bool tracing) => string.Join(" | ",
        RenderingServer.GetVideoAdapterName(), RenderingServer.GetVideoAdapterVendor(), RenderingServer.GetVideoAdapterApiVersion(),
        string.Join(" ", OS.GetVideoAdapterDriverInfo()), Engine.GetVersionInfo()["hash"].AsString(), "shaders " + ShaderHash,
        "msaa " + GameOptions.Current.GraphicOption.MultisamplingIndex, "pt " + (tracing ? 1 : 0));

    /// <summary>The build's shader source hash (the game project's Ms2ShaderSourceHash target); "unknown" without it.</summary>
    static string ShaderHash
    {
        get
        {
            foreach (var a in System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(PipelineWarmup).Assembly))
                if (a.Key == "Ms2ShaderSourceHash" && !string.IsNullOrEmpty(a.Value)) return a.Value;
            return "unknown";
        }
    }

    public override void _Ready()
    {
        // the renderer as the game sets it at start (GameFlow), so the pipelines compiled here are the ones play draws with
        Ms2.Formats.World.EffectLod.Set(GameOptions.Current.GraphicOption.EffectStep);
        RendererSettings.ApplyAtStartup();
        saveChunk = ProjectSettings.GetSetting(SaveChunk);
        ProjectSettings.SetSetting(SaveChunk, LeastSaveChunk);
        masterMuted = AudioServer.IsBusMute(0);
        AudioServer.SetBusMute(0, true);
        // the field's own windows and controls take no input under the cover (its GUI none, its nodes' input callbacks
        // none: _Input below, this node kept the root's last child, which reads input first)
        inputDisabled = GetTree().Root.GuiDisableInput;
        GetTree().Root.GuiDisableInput = true;
        cover = new CanvasLayer { Layer = 128 };
        backdrop = new StartupBackdrop(showProgress: true, continueCubeMotion: true);
        if (Settings.Ready)
        {
            Ms2.Formats.Pack.PackSet packs = null;
            try
            {
                packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
                words = Ui.UiAssets.StringTable(packs, GameOptions.StringLanguage);   // the setup screen has read it
            }
            catch (System.Exception e) { GD.PushWarning("pipeline warm-up texts: " + e.Message); }
            backdrop.SetTipPacks(packs);
        }
        backdrop.ShowProgress(Shown(LabelText) + "\n" + Shown(OpeningText), indeterminate: true);
        if (Settings.ReadableFont || Settings.TextSize > Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent)
        {
            var theme = new Theme { DefaultFontSize = Ui.UiAssets.ScaledControlSize(16) };
            if (Ui.UiAssets.ControlReadableFont() is { } rf) theme.DefaultFont = rf;
            backdrop.Theme = theme;
        }
        cover.AddChild(backdrop);
        AddChild(cover);
        since = movedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        Field.SetupCover = FieldProgress;
        GD.Print("pipeline warm-up: loading the start field" + (tracing ? " (path tracing)" : ""));
    }

    /// <summary>The part of the field that is built (<see cref="Field.SetupCover"/>).</summary>
    void FieldProgress(double part)
    {
        movedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        built = part;
        backdrop.SetProgress(part);
    }

    public override void _ExitTree()
    {
        if (Field.SetupCover == FieldProgress) Field.SetupCover = null;
    }

    public override void _Input(InputEvent e) => GetViewport().SetInputAsHandled();

    public override void _Process(double delta)
    {
        // the scene change adds the play scene after this node: moved back to the root's end, it reads input first
        if (GetIndex() != GetParent().GetChildCount() - 1) GetParent().MoveChild(this, -1);
        backdrop.FitTo(GetViewport().GetVisibleRect().Size);   // the play scene lays out in window pixels
        if (finished)
        {
            // the frame after the scene change: the field's audio left at it and carried its music to the next field's
            // audio (FieldAudio.CarryMusic); no field of play follows the warm-up's, so that music stops here, still muted
            FieldAudio.DropCarriedMusic();
            AmbientSounds.DropFading();
            AudioServer.SetBusMute(0, masterMuted);
            GetTree().Root.GuiDisableInput = inputDisabled;
            QueueFree();   // the cover with it, now over the next scene
            return;
        }
        if (coverFrames < CoverFrames)
        {
            // the scene change loads the field's scene on the spot (ChangeSceneToFile), after the cover is on screen
            if (++coverFrames == CoverFrames) GetTree().ChangeSceneToFile(PlayScene);
            return;
        }
        if (!loaded)
        {
            if (Field.LoadComplete && GetTree().CurrentScene is Ui.HudScene)
            {
                loaded = true;
                loadMs = System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds;
                settleSince = System.Diagnostics.Stopwatch.GetTimestamp();
                Field.SetupCover = null;
                backdrop.SetProgress(-1);   // how many pipelines the field needs is known only at the end
                labelAt = 0;
            }
            else if (System.Diagnostics.Stopwatch.GetElapsedTime(movedAt).TotalMilliseconds >= LoadCapMs)
            {
                GD.PushWarning($"pipeline warm-up: the field's load got no further for {LoadCapMs / 1000:0} s");
                Finish($"the field's load got no further for {LoadCapMs / 1000:0} s");
            }
            ShowTime(loaded);
            return;
        }
        if (!settled)
        {
            // the engine skips its draw while no window can draw (minimized), so no pipeline compiles and the wait would
            // read idle frames: it starts over when the window draws again
            if (!DisplayServer.WindowCanDraw())
            {
                if (undrawnSince == 0) { undrawnSince = System.Diagnostics.Stopwatch.GetTimestamp(); restarts++; }
                else if (System.Diagnostics.Stopwatch.GetElapsedTime(undrawnSince).TotalMilliseconds >= UndrawnCapMs)
                {
                    Finish($"the window did not draw for {UndrawnCapMs / 1000:0} s; no stamp, the next start warms up again", stamp: false);
                    return;
                }
                wait.Restart();
                settleSince = System.Diagnostics.Stopwatch.GetTimestamp();
                ShowTime(true);
                return;
            }
            undrawnSince = 0;
            // the field shown at its load's end is drawn from the next frame on, and its compiles start there: the wait
            // reads at least PipelineWait.QuietFrames frames before a frame without a compile can end it
            bool busy = PathTracer.PipelinesCompiling || tracing && !PathTracer.ShadersReady;
            ShowTime(true);
            if (wait.StepFromFirstDraw(busy, System.Diagnostics.Stopwatch.GetElapsedTime(settleSince).TotalMilliseconds)) return;
            if (!lampPass && LampShadows.InTree)
            {
                // a second settle with the field materials in their lamp-shadow form (LampShadows.Warm holds it by day):
                // the night's pipelines compile under the cover, not as the first dusk moves the materials over
                lampPass = true;
                firstCompiling = wait.Compiling;
                LampShadows.Warm = true;
                ModelBuilder.LampShadowForm = true;
                ModelBuilder.StepLampShadowForm(int.MaxValue);
                wait.Restart();
                settleSince = System.Diagnostics.Stopwatch.GetTimestamp();
                return;
            }
            settled = true;
        }
        if (flushed < FlushPipelines)
        {
            if (flushed > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(flushAt).TotalMilliseconds < FlushGapMs) return;
            flushAt = System.Diagnostics.Stopwatch.GetTimestamp();
            uint k = flushSeed + (uint)flushed++;
            var f = flush;
            RenderingServer.CallOnRenderThread(Callable.From(() => f.Pipeline(k)));
            return;
        }
        Finish(wait.Capped ? $"cap of {SettleCapFrames} frames / {SettleCapMs:0} ms reached with compiles still coming" : null);
    }

    string Shown(string text) => Ms2.Formats.World.SetupTexts.Shown(text, words);

    /// <summary>The cover's text with the time so far, every <see cref="LabelEveryMs"/>.</summary>
    void ShowTime(bool field)
    {
        if (labelAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(labelAt).TotalMilliseconds < LabelEveryMs) return;
        labelAt = System.Diagnostics.Stopwatch.GetTimestamp();
        double s = System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalSeconds;
        backdrop.SetPhase($"{Shown(LabelText)} {s:0} s\n" + (field ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Shown(FramesText), wait.Compiling) : Shown(built >= 0 ? FieldText : OpeningText)));
    }

    /// <summary>The flush pipelines' shader, used on the render thread only.</summary>
    sealed class FlushState
    {
        RenderingDevice rd;
        Rid shader;

        /// <summary>One compute pipeline the cache has not seen (its constant <paramref name="k"/>), made and freed: its
        /// creation schedules a pipeline cache save when none runs.</summary>
        public void Pipeline(uint k)
        {
            rd ??= RenderingServer.GetRenderingDevice();
            if (rd == null) return;
            if (!shader.IsValid)
            {
                var spirv = rd.ShaderCompileSpirVFromSource(new RDShaderSource { Language = RenderingDevice.ShaderLanguage.Glsl, SourceCompute = FlushCode });
                if (!string.IsNullOrEmpty(spirv.CompileErrorCompute)) { GD.PushError("pipeline warm-up: " + spirv.CompileErrorCompute); return; }
                shader = rd.ShaderCreateFromSpirV(spirv);
            }
            var pipe = rd.ComputePipelineCreate(shader, new Godot.Collections.Array<RDPipelineSpecializationConstant>
            {
                new() { ConstantId = 0, Value = k },
            });
            if (pipe.IsValid) rd.FreeRid(pipe);
        }

        public void Free()
        {
            if (shader.IsValid) rd.FreeRid(shader);
            shader = default;
        }
    }

    void Finish(string note, bool stamp = true)
    {
        finished = true;
        Field.SetupCover = null;
        // the lamp-shadow form back to the lamps' own (LampShadows sets it again from the lamps' strength next frame)
        LampShadows.Warm = false;
        ModelBuilder.LampShadowForm = false;
        ModelBuilder.StepLampShadowForm(int.MaxValue);
        GD.Print($"pipeline warm-up: field load {loadMs:0} ms, then {wait.Compiling} of {wait.Frames} frames compiling, " +
                 $"{System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds:0} ms in all" +
                 (firstCompiling >= 0 ? $" (the lamp-shadow form's pass after {firstCompiling} in the field's own form)" : "") +
                 (restarts > 0 ? $", the wait started over {restarts} times (window not drawing)" : "") + (note == null ? "" : "; " + note));
        if (stamp)
        {
            string old = FileAccess.FileExists(StampPath) ? FileAccess.GetFileAsString(StampPath) : null;
            using var f = FileAccess.Open(StampPath, FileAccess.ModeFlags.Write);
            f?.StoreString(PipelineWarmupStamp.Next(old, key));
        }
        // after the last flush pipeline (calls on the render thread run in order)
        var state = flush;
        var chunk = saveChunk;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            state.Free();
            ProjectSettings.SetSetting(SaveChunk, chunk);
        }));
        GetTree().ChangeSceneToFile(next);
    }
}
