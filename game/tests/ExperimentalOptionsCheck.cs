using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/experimental_options.tscn, in a user folder of its own: it writes the [render] keys of
/// user://settings.cfg). It works on a copy of the file --options-file names (user://eo-options), so the file it is given and
/// the account and character files beside it are never written: our Experimental page of the options dialog. On the login scene it opens the
/// options dialog as a field opens it (not simple) and checks:
/// the page list has one more entry, whose tab is built only when it is first opened, from the Graphics tab's parts;
/// each choice toggled and OK puts it in force (Settings) and in user://settings.cfg, the client's option file stays
/// byte-same; reopened, the page shows the stored values; a change closed with Cancel (Escape, then Escape on the modified
/// box) is dropped; Reset gives every row off, which OK stores; path tracing chosen there is for the next start only (the
/// run keeps its state, the startup file's text carries it); the login scene's own dialog (simple mode) keeps our tab
/// button usable and a row toggled there is stored; with a store whose device has no ray tracing (and
/// MS2_DAY_NIGHT set) every such row is greyed with its reason and OK stores none of them; without a denoiser plugin
/// the Ray Reconstruction rows are left out.
/// --eo-shots DIR saves the Graphics and Experimental pages and every client tab with and without our page.
/// Quits with 0 when all of that holds, else 1. With no Experimental page the check fails.
/// </summary>
public partial class ExperimentalOptionsCheck : Node
{
    public override void _Ready()
    {
        // OK in the options dialog writes the option file and the account and character files beside it: do that to a copy
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] != "--options-file") continue;
            var copy = System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://eo-options"), "GameOption.xml");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
            if (System.IO.File.Exists(copy)) System.IO.File.Delete(copy);
            var given = System.IO.Path.GetFullPath(args[i + 1]);
            if (System.IO.File.Exists(given)) System.IO.File.Copy(given, copy);
            GameOptions.FilePathOverride = copy;
        }
        // Isolate Discord IPC in the check so toggling discord_presence never touches a live Discord client
        System.Environment.SetEnvironmentVariable("MS2_DISCORD_IPC_PATH",
            System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), "no-discord.sock"));
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ExperimentalOptionsDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root.</summary>
public partial class ExperimentalOptionsDriver : Node
{
    static readonly string[] Keys = { "day_night", "hdr_output", "path_tracing", "rt_shadows", "rt_ao", "fsr", "screenshot_png", "bg_frame_limit_on", "discord_presence", "discord_hide_map" };
    static readonly (string Key, int Changed, int Default)[] IntKeys =
    {
        ("frame_limit", 60, 0),
        ("bg_frame_limit", 60, FrameLimiter.DefaultBgFps),
        ("bg_volume", 25, FrameLimiter.DefaultBgVolume),
        ("ui_scale", 150, GameOption.Interface.DefaultExperimentalScale),
        ("hud_max_aspect", 16, 0),
        ("camera_fov", 20, CameraOptions.DefaultExtraFovDeg),
        ("camera_zoom_max", 175, CameraOptions.DefaultZoomMaxPercent),
        ("fsr_sharpness", 7, RenderFilterOptions.DefaultFsrSharpnessSteps),
        ("anisotropic", 16, RenderFilterOptions.DefaultAnisotropic),
        ("screen_aa", RenderFilterOptions.ScreenAaSmaa, RenderFilterOptions.DefaultScreenAa),
        ("view_distance", 0, ViewDistanceOptions.DefaultPercent),
    };
    string shotDir;
    int failures;
    UiAssets assets;

    void Fail(string what) { failures++; GD.Print("experimental options: FAIL " + what); }

    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    GameFlow Flow => GetTree().Root.GetNodeOrNull<GameFlow>("GameFlow");

    void Shot(string name)
    {
        if (shotDir == null) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, name));
    }

    static void Key(Key k)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
    }

    static bool Stored(string key, out bool on)
    {
        var cfg = new ConfigFile();
        on = false;
        if (cfg.Load(Settings.UserConfig) != Error.Ok) return false;
        if (Settings.DiscordCfgKey(key) is { } discordKey)
        {
            if (!cfg.HasSectionKey("discord", discordKey)) return false;
            on = cfg.GetValue("discord", discordKey).AsBool();
            return true;
        }
        string section = Settings.SectionOfKey(key);
        if (!cfg.HasSectionKey(section, key)) return false;
        var v = cfg.GetValue(section, key);
        on = key == "fsr" ? FsrScaling.IsOn(FsrScaling.Parse(v.AsString(), out _)) : v.AsBool();   // fsr is stored as a mode name
        return true;
    }

    static bool StoredInt(string key, out int value)
    {
        var cfg = new ConfigFile();
        value = 0;
        string section = Settings.SectionOfKey(key);
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSectionKey(section, key)) return false;
        var v = cfg.GetValue(section, key);
        if (key == "frame_limit") { value = FrameLimiter.ParseForeground(v.AsString(), out _); return true; }
        if (key == "anisotropic") { var s = v.AsString().Trim().ToLowerInvariant().TrimEnd('x'); value = s is "off" or "0" ? 0 : int.TryParse(s, out int n) ? RenderFilterOptions.NormalizeAnisotropic(n) : RenderFilterOptions.DefaultAnisotropic; return true; }
        if (key == "screen_aa") { value = v.AsString().Trim().ToLowerInvariant() switch { "smaa" => RenderFilterOptions.ScreenAaSmaa, "fxaa" => RenderFilterOptions.ScreenAaFxaa, _ => RenderFilterOptions.ScreenAaOff }; return true; }
        if (key == "fsr_sharpness") { value = RenderFilterOptions.FsrSharpnessToSteps(FsrScaling.ParseSharpness(v.AsString(), out _)); return true; }
        value = v.AsInt32();
        return true;
    }

    static bool InForce(string key) => key switch
    {
        "day_night" => Settings.DayNight,
        "hdr_output" => Settings.HdrOutput,
        "path_tracing" => Settings.PathTracingNextStart,   // the run keeps its own (PathTracingStays)
        "rt_shadows" => Settings.RtShadows,
        "fsr" => FsrScaling.IsOn(Settings.Fsr),
        "screenshot_png" => Settings.ScreenshotPng,
        "bg_frame_limit_on" => Settings.BgFrameLimitOn,
        "discord_presence" => Settings.DiscordPresence,
        "discord_hide_map" => Settings.DiscordHideMap,
        _ => Settings.RtAo,
    };

    static int InForceInt(string key) => key switch
    {
        "frame_limit" => Settings.FrameLimit,
        "bg_frame_limit" => Settings.BgFrameLimit,
        "bg_volume" => Settings.BgVolume,
        "ui_scale" => Settings.UiScale,
        "hud_max_aspect" => Settings.HudMaxAspect,
        "camera_fov" => Settings.CameraFovOffset,
        "camera_zoom_max" => Settings.CameraZoomMax,
        "fsr_sharpness" => RenderFilterOptions.FsrSharpnessToSteps(Settings.FsrSharpness),
        "anisotropic" => Settings.AnisotropicLevel,
        "screen_aa" => Settings.ScreenAaMode,
        "view_distance" => Settings.ViewDistance,
        _ => 0,
    };

    /// <summary>The option puts FSR 1 on the world's viewport at once (quality: 2/3 of the window), and off puts the engine's
    /// own bilinear mode at scale 1 back.</summary>
    void FsrApplied(string where, bool on)
    {
        var vp = GetTree().Root;
        bool ok = on
            ? vp.Scaling3DMode == Viewport.Scaling3DModeEnum.Fsr && Mathf.IsEqualApprox(vp.Scaling3DScale, FsrScaling.Quality)
            : vp.Scaling3DMode == Viewport.Scaling3DModeEnum.Bilinear && vp.Scaling3DScale == 1f;
        if (!ok) Fail($"{where}: the viewport is {vp.Scaling3DMode} at {vp.Scaling3DScale}, want {(on ? "Fsr at 2/3" : "Bilinear at 1")}");
    }

    static bool StoredNumber(string key, out float value)
    {
        var cfg = new ConfigFile();
        value = 0f;
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSectionKey("render", key)) return false;
        value = cfg.GetValue("render", key).AsSingle();
        return true;
    }

    static string SliderControl(string key) => ExperimentalOptionPage.Sliders.First(s => s.Key == key).Control;

    static string Control(string key) =>
        ExperimentalOptionPage.Options.Where(o => o.Key == key).Select(o => o.Control).FirstOrDefault()
        ?? ExperimentalOptionPage.IntOptions.First(o => o.Key == key).Control;

    static byte[] OptionFile() => System.IO.File.Exists(GameOptions.FilePath) ? System.IO.File.ReadAllBytes(GameOptions.FilePath) : System.Array.Empty<byte>();

    /// <summary>The page list entry <paramref name="option"/> and its category <paramref name="category"/>, as a click on
    /// them does (GameOptionDialog.onOption / onCategory).</summary>
    async System.Threading.Tasks.Task Select(FrontEndOptions o, int option, int category = 0)
    {
        var h = o.Host.Movie.Host;
        h.Set(h.Get(h.Entity, "m_option"), "selectedIndex", option);
        h.Invoke(h.Entity, "onOption", (object)null);
        if (category > 0)
        {
            h.Set(h.Get(h.Entity, "m_category"), "selectedIndex", category);
            h.Invoke(h.Entity, "onCategory", (object)null);
        }
        await Frames(10);
    }

    async System.Threading.Tasks.Task<FrontEndOptions> OpenDialog(string where, IExperimentalStore store = null, bool page = true, int scene = 0)
    {
        var o = new FrontEndOptions(assets, scene, store, page);
        AddChild(o);
        o.Open();
        if (!await Until(() => o is { IsOpen: true, Movie: not null } && o.Host.Movie?.Host?.Entity != null, 600))
        {
            Fail($"{where}: the options dialog did not open");
            return null;
        }
        await Frames(30);
        return o;
    }

    async System.Threading.Tasks.Task Close(string where, FrontEndOptions o)
    {
        Key(Godot.Key.Escape);
        await Frames(10);
        if (o.IsOpen && MessageBoxLayer.Instance?.Shown == true) Key(Godot.Key.Escape);   // the modified box: cancel
        if (!await Until(() => !o.IsOpen && o.Movie == null, 600)) Fail($"{where}: Escape did not close the options dialog");
        if (MessageBoxLayer.Instance?.Shown == true) Fail($"{where}: a message box stayed open");
        o.QueueFree();
        await Frames(5);
    }

    void CheckStored(string where, IReadOnlyDictionary<string, bool> want)
    {
        foreach (var (key, on) in want)
        {
            if (InForce(key) != on) Fail($"{where}: {key} in force is {InForce(key)}, not {on}");
            if (key == "fsr") FsrApplied(where, on);
            if (!Stored(key, out bool s) || s != on) Fail($"{where}: settings.cfg [render] {key} is {(Stored(key, out _) ? s.ToString() : "missing")}, not {on}");
        }
    }

    void CheckStoredInts(string where, bool changed)
    {
        foreach (var (key, ch, def) in IntKeys)
        {
            int want = changed ? ch : def;
            if (InForceInt(key) != want) Fail($"{where}: {key} in force is {InForceInt(key)}, not {want}");
            if (!StoredInt(key, out int s) || s != want) Fail($"{where}: settings.cfg [{Settings.SectionOfKey(key)}] {key} is {(StoredInt(key, out _) ? s.ToString() : "missing")}, not {want}");
        }
        int wantFps = changed ? 60 : 0;
        if (Engine.MaxFps != wantFps) Fail($"{where}: Engine.MaxFps is {Engine.MaxFps}, not {wantFps}");
        int wantBgVol = changed ? 25 : FrameLimiter.DefaultBgVolume;
        if (SoundMix.Shared.BackgroundVolumePercent != wantBgVol) Fail($"{where}: SoundMix.BackgroundVolumePercent is {SoundMix.Shared.BackgroundVolumePercent}, not {wantBgVol}");
        var vp = GetTree().Root;
        var wantAniso = changed ? Viewport.AnisotropicFiltering.Anisotropy16X : Viewport.AnisotropicFiltering.Anisotropy4X;
        if (vp.AnisotropicFilteringLevel != wantAniso) Fail($"{where}: AnisotropicFilteringLevel is {vp.AnisotropicFilteringLevel}, not {wantAniso}");
        var wantAa = changed ? Viewport.ScreenSpaceAAEnum.Smaa : Viewport.ScreenSpaceAAEnum.Disabled;
        if (vp.ScreenSpaceAA != wantAa) Fail($"{where}: ScreenSpaceAA is {vp.ScreenSpaceAA}, not {wantAa}");
        if (changed && !Mathf.IsEqualApprox(vp.FsrSharpness, 0.7f)) Fail($"{where}: FsrSharpness is {vp.FsrSharpness}, not 0.7");
    }

    static void SetInts(Ms2.Ui.Hud.GameOptionController c)
    {
        c.SetSelectedIndex(Control("frame_limit"), FrameLimiter.PresetIndexOf(60));
        c.SetSelectedIndex(Control("bg_frame_limit"), FrameLimiter.BgPresetIndexOf(60));
        c.SetValue(Control("bg_volume"), 25f);
        c.SetValue(Control("ui_scale"), 150f);
        c.SetSelectedIndex(Control("hud_max_aspect"), 2);
        c.SetValue(Control("camera_fov"), 20f);
        c.SetValue(Control("camera_zoom_max"), 175f);
        c.SetValue(Control("fsr_sharpness"), 7f);
        c.SetSelectedIndex(Control("anisotropic"), 4);
        c.SetSelectedIndex(Control("screen_aa"), 1);
        c.SetSelectedIndex(Control("view_distance"), 4);
    }

    void CheckShownInts(string where, FrontEndOptions o, bool changed)
    {
        var c = o.Host.Movie;
        void Eq(string key, int? got, int want) { if (got != want) Fail($"{where}: {key} shows {got}, not {want}"); }
        Eq("frame_limit", c.GetSelectedIndex(Control("frame_limit")), changed ? FrameLimiter.PresetIndexOf(60) : 0);
        Eq("bg_frame_limit", c.GetSelectedIndex(Control("bg_frame_limit")), changed ? FrameLimiter.BgPresetIndexOf(60) : FrameLimiter.BgPresetIndexOf(FrameLimiter.DefaultBgFps));
        Eq("bg_volume", (int?)System.MathF.Round(c.GetValue(Control("bg_volume")) ?? -1f), changed ? 25 : FrameLimiter.DefaultBgVolume);
        Eq("ui_scale", (int?)System.MathF.Round(c.GetValue(Control("ui_scale")) ?? -1f), changed ? 150 : 100);
        Eq("hud_max_aspect", c.GetSelectedIndex(Control("hud_max_aspect")), changed ? 2 : 0);
        Eq("camera_fov", (int?)System.MathF.Round(c.GetValue(Control("camera_fov")) ?? -999f), changed ? 20 : 0);
        Eq("camera_zoom_max", (int?)System.MathF.Round(c.GetValue(Control("camera_zoom_max")) ?? -1f), changed ? 175 : 100);
        Eq("fsr_sharpness", (int?)System.MathF.Round(c.GetValue(Control("fsr_sharpness")) ?? -1f), changed ? 7 : RenderFilterOptions.DefaultFsrSharpnessSteps);
        Eq("anisotropic", c.GetSelectedIndex(Control("anisotropic")), changed ? 4 : 2);
        Eq("screen_aa", c.GetSelectedIndex(Control("screen_aa")), changed ? 1 : 0);
        Eq("view_distance", c.GetSelectedIndex(Control("view_distance")), changed ? 4 : 0);
    }

    void CheckShown(string where, FrontEndOptions o, IReadOnlyDictionary<string, bool> want)
    {
        foreach (var (key, on) in want)
            if (o.Host.Movie.IsSelected(Control(key)) != on) Fail($"{where}: {key} shows {o.Host.Movie.IsSelected(Control(key))}, not {on}");
    }

    /// <summary>Path tracing chosen in the options is for the next start only: the run keeps the state it started with (off
    /// here), the startup file's text carries the new value.</summary>
    void PathTracingStays(string where, bool next)
    {
        if (Settings.PathTracing) Fail($"{where}: the run's path tracing changed to on");
        if (PathTracer.Active) Fail($"{where}: the path tracer turned active in the run");
        if (Settings.PathTracingNextStart != next) Fail($"{where}: path tracing for the next start is {Settings.PathTracingNextStart}, not {next}");
        bool line = StartupDisplay.Text(GameOptions.Current.GraphicOption, 1920, 1080).Contains(StartupDisplayFile.PathTracingLine);
        if (line != next) Fail($"{where}: the startup file text {(line ? "has" : "lacks")} the path tracing line");
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--eo-shots") shotDir = args[i + 1];

        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000)) { Done("no login scene"); return; }
        foreach (var k in Keys)
            if (InForce(k) || Stored(k, out _)) { Done($"{k} is on or stored before the check: run it in a user folder of its own, without MS2_* render variables"); return; }
        assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        GameOptions.Save();
        byte[] optionFile = OptionFile();
        await Frames(60);

        // the dialog as a field opens it: our entry, the tab not built until opened
        var o = await OpenDialog("first open");
        if (o == null) { Done(null); return; }
        var d = o.Dialog;
        var c = o.Host.Movie;
        var h = c.Host;
        var page = d.Pages.OfType<ExperimentalOptionPage>().FirstOrDefault();
        if (page == null || d.OwnIndex == 0) { Done("the dialog has no Experimental page"); return; }
        int entries = Ms2.Avm2.Rt.ToInt32(h.Get(h.Get(h.Get(h.Entity, "m_option"), "dataProvider"), "length"));
        GD.Print($"experimental options: page list entries {entries}, our tab index {d.OwnIndex}");
        if (entries != 6) Fail($"the page list has {entries} entries, not 6");
        if (c.OwnTab != null) Fail("our tab was built before it was opened");
        await Select(o, 1);
        Shot("10_graphics.png");
        await Select(o, 5);
        Shot("11_experimental.png");
        if (c.OwnTab == null || !page.Active || d.Tab != d.OwnIndex) { Done($"our tab did not open (built {c.OwnTab != null}, active {page.Active}, tab {d.Tab})"); return; }
        // Verify scrollbar activates for overflowing Experimental sections and scrolls bottom Discord & Combat readability rows into view
        var sb = h.Get(h.Entity, "m_scrollBar");
        if (!Ms2.Avm2.Rt.ToBoolean(h.Get(sb, "enabled"))) Fail("Experimental tab scrollbar is disabled despite overflowing rows");
        h.Set(sb, "position", 10000.0);
        await Frames(5);
        if (Ms2.Avm2.Rt.ToNumber(h.Get(sb, "position")) <= 0) Fail("Experimental tab scrollbar position did not advance");
        Shot("11b_experimental_scrolled.png");
        double scrolledTabY = Ms2.Avm2.Rt.ToNumber(h.Get(c.OwnTab, "y"));
        var lastCtrlName = page.Rows.Last(r => r.Kind is OwnRowKind.Check or OwnRowKind.Choice or OwnRowKind.Slider or OwnRowKind.Button).Name;
        double lastY = scrolledTabY + Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", lastCtrlName, -1), "y"));
        if (lastY < 0 || lastY > 500) Fail($"scrolling did not bring {lastCtrlName} into view (y={lastY:F1})");
        double discordRawY = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", Control("discord_hide_map"), -1), "y"));
        if (discordRawY < 0 || scrolledTabY + discordRawY > 500) Fail($"scrolling cannot reach discord_hide_map (rawY={discordRawY:F1}, tabY={scrolledTabY:F1})");
        h.Set(sb, "position", 0.0);
        await Frames(3);
        bool rrPlugin = PathTracer.RayReconstructionReady;
        bool rrUpscale = rrPlugin && PathTracer.Denoiser.Upscale;
        foreach (var (key, want) in new[] { ("pt_ray_reconstruction", rrPlugin), ("pt_rr_upscale", rrUpscale) })
            if (page.Has(key) != want) Fail($"{key} {(want ? "has no row with a ready denoiser plugin" : "has a row without a ready denoiser plugin")}");
        foreach (var opt in ExperimentalOptionPage.Options)
        {
            if (!page.Has(opt.Key)) continue;
            string lockReason = page.LockOf(opt.Key);
            GD.Print($"experimental options: {opt.Key} label '{ Ms2.Avm2.Rt.ToString(h.Get(h.Invoke(h.Entity, "getTabChild", opt.Control, -1), "label"))}' note '{c.GetText(ExperimentalOptionPage.NoteName(opt.Control))}' lock '{lockReason}'");
            bool expectTtsLock = opt.Key is "tts" or "tts_notices" or "tts_chat" && !GameTts.Available;
            if (expectTtsLock)
            {
                if (lockReason != GameTts.UnavailableReason) Fail($"{opt.Key} lock '{lockReason}', want '{GameTts.UnavailableReason}'");
            }
            else if (lockReason != null) Fail($"{opt.Key} is greyed on this machine: {lockReason}");
        }

        // every choice on + HDR sliders & int settings changed, OK
        var allOn = Keys.ToDictionary(k => k, _ => true);
        foreach (var k in Keys) c.SetSelected(Control(k), true);
        c.SetValue(SliderControl("hdr_peak_nits"), 1400f);
        c.SetValue(SliderControl("hdr_paper_white_nits"), 260f);
        SetInts(c);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("OK", allOn);
        bool hasPk = StoredNumber("hdr_peak_nits", out float pk);
        if (Settings.HdrPeakNits != 1400f || !hasPk || pk != 1400f)
            Fail($"OK: hdr_peak_nits in force={Settings.HdrPeakNits}, stored={(hasPk ? pk.ToString() : "missing")}, want 1400");
        bool hasPw = StoredNumber("hdr_paper_white_nits", out float pw);
        if (Settings.HdrPaperWhiteNits != 260f || !hasPw || pw != 260f)
            Fail($"OK: hdr_paper_white_nits in force={Settings.HdrPaperWhiteNits}, stored={(hasPw ? pw.ToString() : "missing")}, want 260");
        CheckStoredInts("OK", true);
        PathTracingStays("OK", true);
        if (!OptionFile().SequenceEqual(optionFile)) Fail("OK with only our page changed rewrote the option file with other bytes");
        await Close("OK", o);

        // reopened: the page shows them; a change closed with Cancel is dropped
        o = await OpenDialog("reopen");
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        await Select(o, 5);
        CheckShown("reopen", o, allOn);
        if (c.GetValue(SliderControl("hdr_peak_nits")) != 1400f) Fail($"reopen: hdr_peak_nits shows {c.GetValue(SliderControl("hdr_peak_nits"))}, want 1400");
        if (c.GetValue(SliderControl("hdr_paper_white_nits")) != 260f) Fail($"reopen: hdr_paper_white_nits shows {c.GetValue(SliderControl("hdr_paper_white_nits"))}, want 260");
        CheckShownInts("reopen", o, true);
        c.SetSelected(Control("rt_shadows"), false);
        c.SetValue(SliderControl("hdr_peak_nits"), 1800f);
        c.SetValue(Control("camera_fov"), 5f);
        await Close("cancel", o);
        CheckStored("cancel", allOn);
        if (Settings.HdrPeakNits != 1400f) Fail($"cancel: hdr_peak_nits changed to {Settings.HdrPeakNits}, want 1400");
        CheckStoredInts("cancel", true);

        // Reset (this page), OK: all off and sliders/ints back to defaults
        o = await OpenDialog("reset");
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        await Select(o, 5);
        CheckShown("after cancel", o, allOn);
        CheckShownInts("after cancel", o, true);
        o.Dialog.ResetPages(1);
        var allOff = Keys.ToDictionary(k => k, _ => false);
        CheckShown("reset", o, allOff);
        if (c.GetValue(SliderControl("hdr_peak_nits")) != HdrDisplay.DefaultPeakNits) Fail($"reset: hdr_peak_nits shows {c.GetValue(SliderControl("hdr_peak_nits"))}, want {HdrDisplay.DefaultPeakNits}");
        if (c.GetValue(SliderControl("hdr_paper_white_nits")) != HdrDisplay.DefaultPaperWhiteNits) Fail($"reset: hdr_paper_white_nits shows {c.GetValue(SliderControl("hdr_paper_white_nits"))}, want {HdrDisplay.DefaultPaperWhiteNits}");
        CheckShownInts("reset", o, false);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("reset", allOff);
        if (Settings.HdrPeakNits != HdrDisplay.DefaultPeakNits || Settings.HdrPaperWhiteNits != HdrDisplay.DefaultPaperWhiteNits)
            Fail($"reset save: peak={Settings.HdrPeakNits} paperWhite={Settings.HdrPaperWhiteNits}");
        CheckStoredInts("reset", false);
        PathTracingStays("reset", false);
        if (!OptionFile().SequenceEqual(optionFile)) Fail("the reset's OK rewrote the option file with other bytes");
        await Close("reset", o);

        // the login scene's own dialog (simple mode): the client's setLobbyTab keeps only Graphics, Sound and Language
        // usable; ours holds graphics settings and stays usable too
        o = await OpenDialog("simple", scene: GameFlow.SceneIdFor(GameFlow.State.Login));
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        h = c.Host;
        if (!o.Dialog.Simple) Fail("simple: the login scene's dialog is not in simple mode");
        bool ButtonOn(int i) => Ms2.Avm2.Rt.ToBoolean(h.Get(h.Invoke(h.Get(h.Entity, "m_option"), "getButtonAt", i), "enabled"));
        GD.Print($"experimental options: simple buttons {string.Join(",", Enumerable.Range(0, 6).Select(i => ButtonOn(i) ? "on" : "off"))}");
        if (!ButtonOn(5)) Fail("simple: our tab button is greyed");
        if (ButtonOn(0) || ButtonOn(3)) Fail("simple: a client button the lobby greys is usable");
        await Select(o, 5);
        Shot("13_experimental_simple.png");
        if (o.Dialog.Tab != o.Dialog.OwnIndex || !o.Dialog.Pages.OfType<ExperimentalOptionPage>().First().Active) Fail($"simple: our tab did not open (tab {o.Dialog.Tab})");
        c.SetSelected(Control("rt_shadows"), true);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("simple", new Dictionary<string, bool> { ["rt_shadows"] = true });
        c.SetSelected(Control("rt_shadows"), false);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("simple off", allOff);
        await Close("simple", o);

        // a GPU without ray tracing, day and night set by the environment: every row greyed with its reason
        System.Environment.SetEnvironmentVariable("MS2_DAY_NIGHT", "0");
        var store = new ExperimentalOptions { PathTracingDevice = () => false, RayQueryDevice = () => false, DiscordAppId = () => "" };
        o = await OpenDialog("unsupported", store);
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        h = c.Host;
        await Select(o, 5);
        Shot("12_experimental_greyed.png");
        var reasons = new Dictionary<string, string>
        {
            ["day_night"] = "Set by the environment (MS2_DAY_NIGHT).",
            ["path_tracing"] = "Needs an NVIDIA GPU with ray tracing.",
            ["rt_shadows"] = "Needs a GPU with ray queries.",
            ["rt_ao"] = "Needs a GPU with ray queries.",
            ["discord_presence"] = "Needs [discord] app_id in settings.cfg.",
        };
        foreach (var (k, reason) in reasons)
        {
            bool enabled = Ms2.Avm2.Rt.ToBoolean(h.Get(h.Invoke(h.Entity, "getTabChild", Control(k), -1), "enabled"));
            string note = c.GetText(ExperimentalOptionPage.NoteName(Control(k)));
            if (enabled) Fail($"unsupported: {k} is not greyed");
            if (note != reason) Fail($"unsupported: {k} note '{note}', not '{reason}'");
            c.SetSelected(Control(k), true);
        }
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("unsupported", allOff);
        await Close("unsupported", o);
        System.Environment.SetEnvironmentVariable("MS2_DAY_NIGHT", null);

        // every client tab with and without our page (shots only; the pictures are compared outside)
        if (shotDir != null)
            foreach (bool with in new[] { true, false })
            {
                o = await OpenDialog(with ? "tabs with" : "tabs without", page: with);
                if (o == null) break;
                h = o.Host.Movie.Host;
                var groups = (Ms2.Avm2.AsArray)h.Get(h.Entity, "m_tabInstance");
                for (int g = 0; g < 5; g++)
                    for (int cat = 0; cat < ((Ms2.Avm2.AsArray)groups.Items[g]).Items.Count; cat++)
                    {
                        await Select(o, g, cat);
                        await Frames(10);
                        Shot($"tab_{(with ? "with" : "without")}_{g}_{cat}.png");
                    }
                await Close("tabs", o);
            }
        // Settings import / ReloadFromDisk reapplies live options at once (no per-frame polling).
        {
            var cfg = new ConfigFile();
            cfg.Load(Settings.UserConfig);
            cfg.SetValue("render", "frame_limit", "75");
            cfg.SetValue("render", "bg_volume", 40);
            cfg.SetValue("render", "ui_scale", 130);
            cfg.SetValue("render", "hdr_peak_nits", 1200f);
            cfg.SetValue("render", "view_distance", 200);
            cfg.SetValue("game", "hud_max_aspect", 16);
            cfg.SetValue("game", "camera_fov", 15);
            cfg.SetValue("accessibility", "tts", true);
            cfg.SetValue("combat", "party_effect_opacity", "50");
            cfg.Save(Settings.UserConfig);
            Settings.ReloadFromDisk();
            if (Engine.MaxFps != 75) Fail($"reload: Engine.MaxFps is {Engine.MaxFps}, want 75");
            if (SoundMix.Shared.BackgroundVolumePercent != 40) Fail($"reload: BackgroundVolumePercent is {SoundMix.Shared.BackgroundVolumePercent}, want 40");
            if (UiScale.ExtraScalePercent != 130) Fail($"reload: UiScale.ExtraScalePercent is {UiScale.ExtraScalePercent}, want 130");
            if (UiScale.HudMaxAspect != 16) Fail($"reload: UiScale.HudMaxAspect is {UiScale.HudMaxAspect}, want 16");
            if (Settings.HdrPeakNits != 1200f) Fail($"reload: HdrPeakNits is {Settings.HdrPeakNits}, want 1200");
            if (Settings.ViewDistance != 200) Fail($"reload: ViewDistance is {Settings.ViewDistance}, want 200");
            if (Settings.CameraFovOffset != 15) Fail($"reload: CameraFovOffset is {Settings.CameraFovOffset}, want 15");
            if (Settings.PartyEffectOpacity != 50) Fail($"reload: PartyEffectOpacity is {Settings.PartyEffectOpacity}, want 50");

            // Restore defaults via ReloadFromDisk and verify live hosts return to defaults immediately.
            cfg.SetValue("render", "frame_limit", "off");
            cfg.SetValue("render", "bg_volume", FrameLimiter.DefaultBgVolume);
            cfg.SetValue("render", "ui_scale", GameOption.Interface.DefaultExperimentalScale);
            cfg.SetValue("render", "hdr_peak_nits", HdrDisplay.DefaultPeakNits);
            cfg.SetValue("render", "view_distance", ViewDistanceOptions.DefaultPercent);
            cfg.SetValue("game", "hud_max_aspect", 0);
            cfg.SetValue("game", "camera_fov", CameraOptions.DefaultExtraFovDeg);
            cfg.SetValue("accessibility", "tts", false);
            cfg.SetValue("combat", "party_effect_opacity", "100");
            cfg.Save(Settings.UserConfig);
            Settings.ReloadFromDisk();
            if (Engine.MaxFps != 0) Fail($"reload restore: Engine.MaxFps is {Engine.MaxFps}, want 0");
            if (SoundMix.Shared.BackgroundVolumePercent != FrameLimiter.DefaultBgVolume) Fail($"reload restore: BackgroundVolumePercent is {SoundMix.Shared.BackgroundVolumePercent}");
            if (UiScale.ExtraScalePercent != GameOption.Interface.DefaultExperimentalScale) Fail($"reload restore: UiScale.ExtraScalePercent is {UiScale.ExtraScalePercent}");
            if (UiScale.HudMaxAspect != 0) Fail($"reload restore: UiScale.HudMaxAspect is {UiScale.HudMaxAspect}");
        }

        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"experimental options: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
