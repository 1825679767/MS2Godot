using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2Godot.Flow;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/experimental_options.tscn, in a user folder of its own: it writes the [render] keys of
/// user://settings.cfg). It works on a copy of the file --options-file names (user://eo-options), so the file it is given and
/// the account and character files beside it are never written: our pages of the options dialog. On the login scene it opens the
/// options dialog as a field opens it (not simple) and checks:
/// the page list has our Accessibility button and our side-list entries, a tab built only when it is first opened, from the
/// Graphics tab's parts;
/// each choice toggled and OK puts it in force (Settings) and in user://settings.cfg, the client's option file stays
/// byte-same; reopened, the page shows the stored values; a change closed with Cancel (Escape, then Escape on the modified
/// box) is dropped; Reset gives every row off, which OK stores; path tracing chosen there is for the next start only (the
/// run keeps its state, the startup file's text carries it); the login scene's own dialog (simple mode) keeps our Graphics
/// entries usable and a row toggled there is stored; with a store whose device has no ray tracing (and
/// MS2_DAY_NIGHT set) every such row is greyed with its reason and OK stores none of them; without a denoiser plugin
/// the Ray Reconstruction rows are left out.
/// --eo-shots DIR saves every page and every client tab with and without our pages.
/// --eo-lang-shots CODE instead checks a language chosen on the login screen, --eo-lang-goes-on CODE,CODE one chosen on the login
/// screen and one at character select with the player going on while the tables are written. Both need data with more than one
/// language, a user folder without their tables, and no --language (it leaves one language to choose).
/// Quits with 0 when all of that holds, else 1. With no Lighting page the check fails.
/// </summary>
public partial class ExperimentalOptionsCheck : Node
{
    public override void _Ready()
    {
        // OK in the options dialog writes the option file and the account and character files beside it: do that to a copy
        var args = OS.GetCmdlineUserArgs();
        var winSize = new Vector2I(1280, 720);
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--eo-size")
            {
                var parts = args[i + 1].Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h))
                    winSize = new Vector2I(w, h);
                continue;
            }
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
        GetTree().Root.Size = winSize;
        // the setup screen is not part of these runs: take the language it would have preselected
        if ((System.Array.IndexOf(args, "--eo-lang-shots") >= 0 || System.Array.IndexOf(args, "--eo-lang-goes-on") >= 0) && GameOptions.LanguagePickNeeded)
            GameOptions.ConfirmLanguage(GameOptions.PreselectedLanguage);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ExperimentalOptionsDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root.</summary>
public partial class ExperimentalOptionsDriver : Node
{
    static readonly string[] Keys = { "day_night", "hdr_output", "path_tracing", "rt_shadows", "rt_ao", "screenshot_png", "screenshot_details", "screenshot_map_name", "bg_frame_limit_on", "discord_presence", "discord_hide_map", "camera_smooth_collision", "camera_smooth_follow", "camera_zoom_no_stop", "night_mode", "soft_volume_steps", "music_short_pause", "camera_mouse_invert_y", "camera_pad_invert_y", "audio_mono", TouchOptions.LeftHandedKey, TouchOptions.KeepPageKey, TouchOptions.PageReturnKey };
    static readonly (string Key, int Changed, int Default)[] IntKeys =
    {
        ("frame_limit", 60, 0),
        ("bg_frame_limit", 60, FrameLimiter.DefaultBgFps),
        (IdleFrameCap.Key, 10, 0),
        ("bg_volume", 25, FrameLimiter.DefaultBgVolume),
        ("combat_volume", 40, SoundMix.DefaultCombatVolume),
        ("other_volume", 40, SoundMix.DefaultOtherPlayersVolume),
        ("ui_scale", 150, GameOption.Interface.DefaultExperimentalScale),
        ("hud_max_aspect", 16, 0),
        ("camera_fov", 20, CameraOptions.DefaultExtraFovDeg),
        ("camera_zoom_max", 175, CameraOptions.DefaultZoomMaxPercent),
        ("camera_mouse_sensitivity", 150, CameraSensitivity.DefaultPercent),
        ("camera_pad_sensitivity", 50, CameraSensitivity.DefaultPercent),
        (TouchOptions.SizeKey, 120, TouchOptions.SizeDefault),
        (TouchOptions.OpacityKey, 60, TouchOptions.OpacityDefault),
        (TouchOptions.MenuSideKey, (int)TouchOptions.MenuSide.Skills, (int)TouchOptions.MenuSide.Stick),
        (TouchOptions.CompactKey, (int)TouchOptions.Mode.On, (int)TouchOptions.Mode.Auto),
        (TouchOptions.CompactControlsKey, (int)TouchOptions.Mode.Off, (int)TouchOptions.Mode.Auto),
        ("pad_dead_zone", 30, PadOptions.DeadZoneDefaultPercent),
        ("pad_rumble_strength", 40, PadOptions.RumbleDefaultPercent),
        ("fsr_sharpness", 7, RenderFilterOptions.DefaultFsrSharpnessSteps),
        ("anisotropic", 16, RenderFilterOptions.DefaultAnisotropic),
        ("screen_aa", RenderFilterOptions.ScreenAaSmaa, RenderFilterOptions.DefaultScreenAa),
        ("view_distance", 0, ViewDistanceOptions.DefaultPercent),
        ("tooltip_delay", Ms2.Ui.TooltipDelay.Smooth, Ms2.Ui.TooltipDelay.Classic),
        ("chat_name_mark", Ms2.Ui.Hud.ChatNameMark.Line, Ms2.Ui.Hud.ChatNameMark.Name),
        ("cursor_size", 200, CursorSizeOptions.DefaultPercent),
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
        on = v.AsBool();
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
        "camera_smooth_collision" => Settings.CameraSmoothCollision,
        "camera_smooth_follow" => Settings.CameraSmoothFollow,
        "camera_zoom_no_stop" => Settings.CameraZoomNoStop,
        "camera_mouse_invert_y" => Settings.CameraMouseInvertY,
        "camera_pad_invert_y" => Settings.CameraPadInvertY,
        TouchOptions.LeftHandedKey => Settings.TouchLeftHanded,
        TouchOptions.KeepPageKey => Settings.TouchKeepPage,
        TouchOptions.FadeKey => Settings.TouchFade,
        TouchOptions.PageReturnKey => Settings.TouchPageReturn,
        "hdr_output" => Settings.HdrOutput,
        "path_tracing" => Settings.PathTracingNextStart,   // the run keeps its own (PathTracingStays)
        "rt_shadows" => Settings.RtShadows,
        "screenshot_png" => Settings.ScreenshotPng,
        "screenshot_details" => Settings.ScreenshotDetails,
        "screenshot_map_name" => Settings.ScreenshotMapName,
        "bg_frame_limit_on" => Settings.BgFrameLimitOn,
        "night_mode" => Settings.NightMode,
        "master_limiter" => Settings.MasterLimiter,
        "soft_volume_steps" => Settings.SoftVolumeSteps,
        "music_short_pause" => Settings.MusicShortPause,
        "discord_presence" => Settings.DiscordPresence,
        "discord_hide_map" => Settings.DiscordHideMap,
        "audio_mono" => AudioOutput.MonoOn,   // the downmix on Master, not only the stored flag
        _ => Settings.RtAo,
    };

    static int InForceInt(string key) => key switch
    {
        "frame_limit" => Settings.FrameLimit,
        "bg_frame_limit" => Settings.BgFrameLimit,
        IdleFrameCap.Key => Settings.IdleFrameCap,
        "bg_volume" => Settings.BgVolume,
        "combat_volume" => Settings.CombatVolume,
        "other_volume" => Settings.OtherVolume,
        "ui_scale" => Settings.UiScale,
        "hud_max_aspect" => Settings.HudMaxAspect,
        "camera_fov" => Settings.CameraFovOffset,
        "camera_zoom_max" => Settings.CameraZoomMax,
        "camera_mouse_sensitivity" => Settings.CameraMouseSensitivity,
        "camera_pad_sensitivity" => Settings.CameraPadSensitivity,
        TouchOptions.SizeKey => Settings.TouchSize,
        TouchOptions.OpacityKey => Settings.TouchOpacity,
        TouchOptions.MenuSideKey => (int)Settings.TouchMenuSide,
        TouchOptions.CompactKey => (int)Settings.TouchCompact,
        TouchOptions.CompactControlsKey => (int)Settings.TouchCompactControls,
        "pad_dead_zone" => Settings.PadDeadZone,
        "pad_rumble_strength" => Settings.PadRumbleStrength,
        "fsr_sharpness" => RenderFilterOptions.FsrSharpnessToSteps(Settings.FsrSharpness),
        "anisotropic" => Settings.AnisotropicLevel,
        "screen_aa" => Settings.ScreenAaMode,
        "view_distance" => Settings.ViewDistance,
        "tooltip_delay" => Settings.TooltipDelay == Ms2.Ui.TooltipDelay.Mode ? Settings.TooltipDelay : -1,
        "chat_name_mark" => Settings.ChatNameMark,
        "cursor_size" => MouseCursorLayer.Cursor is not { } mc || mc.Scale == CursorSizeOptions.Factor(Settings.CursorSize) ? Settings.CursorSize : -1,
        _ => 0,
    };

    /// <summary>A scale in force sits on the world's viewport at once: FSR 1 at that scale, or the engine's own bilinear mode
    /// at scale 1 when it is off.</summary>
    void FsrApplied(string where, float scale)
    {
        var vp = GetTree().Root;
        bool ok = FsrScaling.IsOn(scale)
            ? vp.Scaling3DMode == Viewport.Scaling3DModeEnum.Fsr && Mathf.IsEqualApprox(vp.Scaling3DScale, scale)
            : vp.Scaling3DMode == Viewport.Scaling3DModeEnum.Bilinear && vp.Scaling3DScale == 1f;
        if (!ok) Fail($"{where}: the viewport is {vp.Scaling3DMode} at {vp.Scaling3DScale}, want {(FsrScaling.IsOn(scale) ? "Fsr at " + scale : "Bilinear at 1")}");
    }

    /// <summary>The [render] fsr text of user://settings.cfg, or null when missing.</summary>
    static string StoredFsr()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSectionKey("render", "fsr")) return null;
        return cfg.GetValue("render", "fsr").AsString();
    }

    /// <summary>The FSR dropdown on the Graphics tab: every named level picked and OK puts its scale on the viewport and
    /// its text in settings.cfg; the sharpness slider is greyed while Off; a custom scale of the file shows as an extra
    /// "Custom (NN%)" entry that stays untouched through an OK until a named level is picked.</summary>
    async System.Threading.Tasks.Task FsrLevels()
    {
        var levels = new (int Row, string Text, float Scale)[]
        {
            (1, "quality", FsrScaling.Quality), (2, "balanced", FsrScaling.Balanced), (3, "performance", FsrScaling.Performance),
            (4, "ultra", FsrScaling.Ultra), (0, "off", FsrScaling.Off),
        };
        var o = await OpenDialog("fsr levels");
        if (o == null) return;
        var c = o.Host.Movie;
        var h = c.Host;
        await To(o, "fsr");
        await ScrollToRow(o, "fsr");
        Shot("20_fsr_closed.png");
        // the FSR dropdown lines up with the other dropdowns of its section (its longer label does not push it right)
        double fsrX = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", Control("fsr"), -1), "x"));
        foreach (var other in new[] { "anisotropic", "view_distance" })
        {
            double ox = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", Control(other), -1), "x"));
            if (System.Math.Abs(ox - fsrX) > 0.5) Fail($"fsr dropdown x {fsrX} is not in line with {other} x {ox}");
        }
        foreach (var (row, text, scale) in levels)
        {
            c.SetSelectedIndex(Control("fsr"), row);
            await Frames(5);
            bool sharpOn = Ms2.Avm2.Rt.ToBoolean(h.Get(h.Invoke(h.Entity, "getTabChild", Control("fsr_sharpness"), -1), "enabled"));
            if (sharpOn != FsrScaling.IsOn(scale)) Fail($"fsr {text}: the sharpness slider is {(sharpOn ? "enabled" : "greyed")}");
            c.OnCallback("OnSave", System.Array.Empty<object>());
            await Frames(3);
            if (Settings.Fsr != scale) Fail($"fsr {text}: Settings.Fsr is {Settings.Fsr}, want {scale}");
            FsrApplied("fsr " + text, scale);
            if (StoredFsr() != text) Fail($"fsr {text}: settings.cfg [render] fsr is {StoredFsr() ?? "missing"}");
        }
        // an open dropdown, same window size
        var dd = h.Invoke(h.Entity, "getTabChild", Control("fsr"), -1);
        await ScrollToRow(o, "fsr");
        h.Invoke(dd, "open");
        await Frames(10);
        Shot("21_fsr_open.png");
        h.Invoke(dd, "close");
        await Close("fsr levels", o);

        // a custom number of the file: an extra selected entry, kept through OK, replaced only by a named level
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        cfg.SetValue("render", "fsr", "0.6");
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
        FsrApplied("fsr custom load", 0.6f);
        o = await OpenDialog("fsr custom");
        if (o == null) return;
        c = o.Host.Movie;
        h = c.Host;
        await To(o, "fsr");
        await ScrollToRow(o, "fsr");
        var dd2 = h.Invoke(h.Entity, "getTabChild", Control("fsr"), -1);
        int count = Ms2.Avm2.Rt.ToInt32(h.Get(h.Get(dd2, "dataProvider"), "length"));
        if (count != 6) Fail($"fsr custom: the dropdown has {count} entries, want 6");
        if (c.GetSelectedIndex(Control("fsr")) != 5) Fail($"fsr custom: shows entry {c.GetSelectedIndex(Control("fsr"))}, want 5 (Custom (60%))");
        Shot("22_fsr_custom.png");
        c.OnCallback("OnSave", System.Array.Empty<object>());
        await Frames(3);
        if (StoredFsr() != "0.6" || !Mathf.IsEqualApprox(Settings.Fsr, 0.6f)) Fail($"fsr custom: OK rewrote it (stored {StoredFsr()}, in force {Settings.Fsr})");
        FsrApplied("fsr custom ok", 0.6f);
        c.SetSelectedIndex(Control("fsr"), 2);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        await Frames(3);
        if (StoredFsr() != "balanced" || Settings.Fsr != FsrScaling.Balanced) Fail($"fsr custom: a named pick left {StoredFsr()} / {Settings.Fsr}");
        FsrApplied("fsr custom replaced", FsrScaling.Balanced);
        await Close("fsr custom", o);
        cfg.Load(Settings.UserConfig);
        cfg.SetValue("render", "fsr", "off");
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
    }

    /// <summary>Scrolls the page so the row of control <paramref name="name"/> sits near the top of the view (the dropdown's list
    /// then opens on screen).</summary>
    async System.Threading.Tasks.Task ScrollToRow(FrontEndOptions o, string name)
    {
        var h = o.Host.Movie.Host;
        var sb = h.Get(h.Entity, "m_scrollBar");
        // the scroll position runs 0 to the bottom one over the tab's height past the 524 px view
        double rowY = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", Control(name), -1), "y"));
        double tabH = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabComponent", o.Dialog.Tab), "height"));
        h.Set(sb, "position", 10000.0);
        await Frames(2);
        double bottom = Ms2.Avm2.Rt.ToNumber(h.Get(sb, "position"));
        h.Set(sb, "position", bottom * System.Math.Clamp((rowY - 70) / (tabH - 524), 0, 1));
        await Frames(5);
    }

    static bool StoredNumber(string key, out float value)
    {
        var cfg = new ConfigFile();
        value = 0f;
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSectionKey("render", key)) return false;
        value = cfg.GetValue("render", key).AsSingle();
        return true;
    }

    static readonly (OwnOptionTab Tab, string ShotTag)[] AllTabNav =
    {
        (OwnOptionTab.Camera, "camera"), (OwnOptionTab.Interface, "interface"), (OwnOptionTab.Battle, "battle"),
        (OwnOptionTab.Community, "community"), (OwnOptionTab.Movement, "movement"), (OwnOptionTab.Combat, "combat"),
        (OwnOptionTab.Windows, "windows"), (OwnOptionTab.Chat, "chat"), (OwnOptionTab.Notifications, "notifications"),
        (OwnOptionTab.Privacy, "privacy"), (OwnOptionTab.Screenshots, "screenshots"), (OwnOptionTab.Housing, "housing"),
        (OwnOptionTab.Backup, "backup"), (OwnOptionTab.Graphics, "graphics"), (OwnOptionTab.Performance, "performance"),
        (OwnOptionTab.HdrMonitor, "hdr"), (OwnOptionTab.Lighting, "lighting"), (OwnOptionTab.Sound, "sound"),
        (OwnOptionTab.SoundOutput, "sound_output"), (OwnOptionTab.GamePad, "gamepad"), (OwnOptionTab.Touch, "touch"), (OwnOptionTab.Accessibility, "accessibility"),
    };

    /// <summary>The page list button, its side-list entry and the movie index of the page that shows
    /// <paramref name="tab"/>'s rows, from the movie's m_tabInstance slots (a button without a list is one slot).</summary>
    static (int Opt, int Cat, int MovieIdx) NavOf(FrontEndOptions o, OwnOptionTab tab)
    {
        int idx = o.Dialog.MovieIndexOf(o.Dialog.PageOf(tab));
        var h = o.Host.Movie.Host;
        if (idx > 0 && h.Get(h.Entity, "m_tabInstance") is Ms2.Avm2.AsArray groups)
        {
            int before = 0;
            for (int g = 0; g < groups.Items.Count; g++)
            {
                int n = (groups.Items[g] as Ms2.Avm2.AsArray)?.Items.Count ?? 1;
                if (idx <= before + n) return (g, idx - before - 1, idx);
                before += n;
            }
        }
        throw new System.ArgumentException("the dialog does not show tab " + tab);
    }

    /// <summary>Opens the page that holds <paramref name="key"/>'s row.</summary>
    async System.Threading.Tasks.Task To(FrontEndOptions o, string key)
    {
        var (opt, cat, _) = NavOf(o, ExperimentalOptionPage.TabOf(key));
        await Select(o, opt, cat);
    }

    static string SliderControl(string key) => ExperimentalOptionPage.ControlOf(key);
    static string Control(string key) => ExperimentalOptionPage.ControlOf(key);

    static byte[] OptionFile() => System.IO.File.Exists(GameOptions.FilePath) ? System.IO.File.ReadAllBytes(GameOptions.FilePath) : System.Array.Empty<byte>();

    /// <summary>The page list entry <paramref name="option"/> and its category <paramref name="category"/>, as a click on
    /// them does (GameOptionDialog.onOption / onCategory).</summary>
    async System.Threading.Tasks.Task Select(FrontEndOptions o, int option, int category = 0)
    {
        var h = o.Host.Movie.Host;
        h.Set(h.Get(h.Entity, "m_option"), "selectedIndex", option);
        h.Invoke(h.Entity, "onOption", (object)null);
        var catBar = h.Get(h.Entity, "m_category");
        if (Ms2.Avm2.Rt.ToInt32(h.Get(catBar, "selectedIndex")) != category)
        {
            h.Set(catBar, "selectedIndex", category);
            h.Invoke(h.Entity, "onCategory", (object)null);
        }
        await Frames(10);
    }

    async System.Threading.Tasks.Task<FrontEndOptions> OpenDialog(string where, IExperimentalStore store = null, bool page = true, int scene = 0)
    {
        Settings.OriginalInventory = true;      // the steps read the original window's own objects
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

    static void TypeInto(LoginScene login, string field, string text)
    {
        var h = login.Controller.Host;
        h.Set(h.Get(h.Entity, field), "text", text);
    }

    /// <summary>The options dialog <paramref name="scene"/> opened: the Languages tab, the language <paramref name="code"/>, OK. Null after
    /// a failure, which ends the run.</summary>
    async System.Threading.Tasks.Task<GameOptionHost> SaveLanguage(Node scene, string code)
    {
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--language") >= 0) { Done("run without --language: it leaves no other language to choose"); return null; }
        FrontEndOptions o = null;
        if (!await Until(() => (o = scene.GetChildren().OfType<FrontEndOptions>().FirstOrDefault()) is { IsOpen: true, Movie: not null }
            && o.Host.Movie?.Host?.Entity != null, 600)) { Done($"the options of {scene.Name} did not open"); return null; }
        await Frames(30);
        await Select(o, 4);
        var offered = o.Host.LocaleData?.Languages ?? System.Array.Empty<string>();
        int row = System.Array.FindIndex(offered, c => string.Equals(c, code, System.StringComparison.OrdinalIgnoreCase));
        if (row < 0 || !o.Dialog.Pages.OfType<LanguageOptionPage>().Any()) { Done($"no Languages page or no '{code}' row (offered {string.Join(",", offered)})"); return null; }
        o.Host.Tab.SetSelectedIndex("m_languageSelect", row);
        await Frames(10);
        Shot($"lang_tab_{code}.png");
        var host = o.Host;
        o.Dialog.OnSave();
        return host;
    }

    /// <summary>The line that says a language is being prepared, while <paramref name="tables"/> are still written.</summary>
    void CheckLine(string where, System.Threading.Tasks.Task tables)
    {
        if (tables.IsCompleted) return;   // read within these frames: no line to see
        string text = UiAssets.Shared(PackSet.Shared(Settings.DataDir)).Str(LanguageTablesLine.TextKey);
        if (LanguageTablesLine.Instance?.Text != text || text.StartsWith('$')) Fail($"{where}: the line is '{LanguageTablesLine.Instance?.Text}', not '{text}'");
    }

    /// <summary>The line at 100 and at 150 percent text, and at 150 with a text of three times its length: inside the window, under the
    /// banners, and larger with the larger text. Saves <paramref name="shot"/>_100, _150 and _long.</summary>
    async System.Threading.Tasks.Task CheckLineFits(string where, string shot)
    {
        int was = Settings.TextSize;
        float before = 0;
        var held = new System.Threading.Tasks.TaskCompletionSource();   // the line stays while it is looked at, however short the read is
        LanguageTablesLine.Kept = true;
        LanguageTablesLine.ShowWhile(held.Task);
        await Frames(2);
        try
        {
            foreach (var (percent, times, name) in new[] { (100, 1, "100"), (150, 1, "150"), (150, 3, "long") })
            {
                Settings.TextSize = percent;
                if (LanguageTablesLine.Instance is not { } line) { Fail($"{where}: the line went before its sizes were looked at"); return; }
                if (times > 1) line.Say(string.Join(" ", Enumerable.Repeat(line.Text, times)));
                await Frames(4);
                if (LanguageTablesLine.Instance != line) { Fail($"{where}: the line went before its sizes were looked at"); return; }
                Rect2 box = line.Box, window = GetTree().Root.GetVisibleRect();
                float over = Mathf.Max(FirstRunScaleBanner.Bottom, UpdateNoticeBanner.Bottom);
                GD.Print($"experimental options: line {where} {name}: {box} in {window.Size}, banners end at {over}");
                if (!window.Encloses(box)) Fail($"{where}: the line at {name} is outside the window: {box} in {window}");
                if (box.Position.Y < over) Fail($"{where}: the line at {name} is over a banner: {box.Position.Y} < {over}");
                if (Mathf.Abs(box.GetCenter().X - window.GetCenter().X) > 1) Fail($"{where}: the line at {name} is not centred: {box} in {window}");
                if (box.Size.Y <= before) Fail($"{where}: the line at {name} did not grow: {box.Size.Y} after {before}");
                before = times == 1 && percent == 100 ? box.Size.Y : 0;
                Shot($"{shot}_{name}.png");
            }
        }
        finally { Settings.TextSize = was; LanguageTablesLine.Kept = false; held.SetResult(); }
    }

    /// <summary>--eo-lang-goes-on &lt;code&gt;,&lt;code&gt;: the player does not wait. The first language is chosen on the login screen and
    /// the login follows at once: character select comes up in it. The second is chosen there and the game started at once: the field
    /// comes up in it.</summary>
    async System.Threading.Tasks.Task LanguageGoesOn(string first, string second)
    {
        bool InUse(string code) => GameOptions.PendingLanguage < 0 && string.Equals(GameOptions.StringLanguage, code, System.StringComparison.OrdinalIgnoreCase);
        string State() => $"language {GameOptions.StringLanguage}, waiting {GameOptions.PendingLanguage}, scene {GetTree().CurrentScene?.Name}, flow {Flow?.Current}";
        async System.Threading.Tasks.Task<bool> UntilSeconds(System.Func<bool> cond, double seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!cond() && clock.Elapsed.TotalSeconds < seconds) await Frames(1);
            return cond();
        }

        var login = (LoginScene)GetTree().CurrentScene;
        await Frames(60);
        login.Scene.OnCallback("OnGameOption", System.Array.Empty<object>());
        if (await SaveLanguage(login, first) == null) return;
        if (GameOptions.PendingLanguageTables() is not { } tables) { Done($"the choice of '{first}' started no build of its tables"); return; }
        // in the same frame: the tables are read within a few, and the scene takes no input while it is built again in the new language
        UiBridge.Raise(UILoginDialogContract.Movie, UILoginDialogContract.ToHost.OnConnect);
        await Frames(5);
        if (Flow.Current != GameFlow.State.Lobby) Fail($"the login did not go on: {State()}");
        CheckLine("login, gone on", tables);
        Shot($"goes_on_login_{first}.png");
        if (!await UntilSeconds(() => GetTree().CurrentScene is CharacterListScene { ListReady: true }, 400)) { Done("character select did not come up: " + State()); return; }
        if (!InUse(first)) Fail($"character select is not in '{first}': {State()}");
        await Frames(5);
        if (LanguageTablesLine.Instance != null) Fail("the line is still up over character select");
        GD.Print($"experimental options: went on from the login screen, character select is in {GameOptions.StringLanguage}");
        await Frames(60);
        Shot($"goes_on_select_{first}.png");

        var list = (CharacterListScene)GetTree().CurrentScene;
        list.OpenGameOption();
        if (await SaveLanguage(list, second) == null) return;
        if (GameOptions.PendingLanguageTables() is not { } more) { Done($"the choice of '{second}' started no build of its tables"); return; }
        long sn = Session.List()[list.ListIndex].User.CharacterId;
        if (!list.SendGameStart(sn.ToString())) { Done("character select took no start"); return; }
        await Frames(1);
        // the enter request goes out at the end of the list's popdown: a build that ends before it must not take the start away
        if (!list.LanguageReloadHeld) Fail("character select could be built again under the start");
        if (!await UntilSeconds(() => Flow.Current == GameFlow.State.Loading, 30)) { Done($"the game was not started: {State()}"); return; }
        CheckLine("loading screen", more);
        await CheckLineFits("loading screen", $"goes_on_loading_{second}");
        bool early = false;
        if (!await UntilSeconds(() => { early |= GetTree().CurrentScene is HudScene && !InUse(second); return Flow.Current == GameFlow.State.Game; }, 600))
        { Done("the game was not reached: " + State()); return; }
        if (early) Fail($"the game scene came up before '{second}' was in use");
        if (!InUse(second) || GetTree().CurrentScene is not HudScene) Fail($"the game is not in '{second}': {State()}");
        if (LanguageTablesLine.Instance != null) Fail("the line is still up in the game");
        GD.Print($"experimental options: went on from character select, the game is in {GameOptions.StringLanguage}");
        await Frames(120);
        Shot($"goes_on_game_{second}.png");
        Done(null);
    }

    /// <summary>--eo-lang-shots &lt;code&gt;: the login scene's own options (its OnGameOption), the Languages tab set to the
    /// language <paramref name="code"/> and applied; a line says so while its tables are written, then the login screen builds again
    /// in it with what was typed. Saves login_before, lang_tab_&lt;code&gt;, lang_line_&lt;code&gt; and login_after_&lt;code&gt; (with
    /// --eo-shots).</summary>
    async System.Threading.Tasks.Task LanguageShots(string code)
    {
        var login = (LoginScene)GetTree().CurrentScene;
        await Frames(150);
        Shot("login_before.png");
        const string typedId = "typedid", typedWord = "typedword";
        TypeInto(login, "m_inputID", typedId);
        TypeInto(login, "m_inputPW", typedWord);
        login.Scene.OnCallback("OnGameOption", System.Array.Empty<object>());
        if (await SaveLanguage(login, code) is not { } optionHost) return;
        // a voice change saved with it shows the restart notice here, before the deferred reload: the text is the new
        // language's and the box stays over the reload (the message box layer outlives the scene)
        string restartText = optionHost.CommonByKey("s_gameoption_voice_select_restart");
        optionHost.TextNotice(restartText);
        // the login scene switches when the language's tables are written: a build that never starts is a fault, a slow one is not
        if (GameOptions.PendingLanguageTables() is not { } tablesBuilt) { Done($"the choice of '{code}' started no build of its tables"); return; }
        var building = System.Diagnostics.Stopwatch.StartNew();
        await Frames(5);
        CheckLine("login", tablesBuilt);
        Shot($"lang_line_{code}.png");
        while (!tablesBuilt.IsCompleted && building.Elapsed.TotalSeconds < 400) await Frames(1);
        if (!tablesBuilt.IsCompleted) { Done($"the tables of '{code}' were not built in {building.Elapsed.TotalSeconds:F0} s"); return; }
        GD.Print($"experimental options: tables of '{code}' ready after {building.Elapsed.TotalSeconds:F1} s");
        if (!await Until(() => GetTree().CurrentScene is LoginScene s && s != login && s.Controller.Host?.Entity != null, 1200)) { Done("the login screen was not built again"); return; }
        if (LanguageTablesLine.Instance != null) Fail("the line is still up over the login screen in the new language");
        var again = (LoginScene)GetTree().CurrentScene;
        // the texts are not printed: the password field's is one of them
        if (again.Controller.Id != typedId) Fail("the typed id is not in the login screen built again");
        if (again.Controller.Password != typedWord) Fail("the typed password is not in the login screen built again");
        await Frames(90);
        string wantRestart = new Ms2.Formats.World.GameStrings(PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).Common()("s_gameoption_voice_select_restart");
        if (restartText != wantRestart) Fail($"the notice after the switch is '{restartText}', not the {code} '{wantRestart}'");
        if (MessageBoxLayer.Instance?.Shown != true || Ms2.Ui.Hud.MessageBoxQueue.Current()?.Msg != restartText)
            Fail($"the notice did not stay over the reload (shown {MessageBoxLayer.Instance?.Shown}, box '{Ms2.Ui.Hud.MessageBoxQueue.Current()?.Msg}')");
        Shot($"notice_after_reload_{code}.png");
        Ms2.Ui.Hud.MessageBoxQueue.Clear(0);
        await Frames(10);
        Shot($"login_after_{code}.png");
        if (!string.Equals(GameOptions.StringLanguage, code, System.StringComparison.OrdinalIgnoreCase)) Fail($"language in use {GameOptions.StringLanguage}, not {code}");
        GD.Print($"experimental options: language switched to {GameOptions.StringLanguage} without a restart");
        // the layers that outlive scenes follow it: the boxes' common strings (FrontEndBoxes too) and the box and tooltip
        // models' tables are the new language's, not the start's
        var packs = PackSet.Shared(Settings.DataDir);
        var common = new Ms2.Formats.World.GameStrings(packs, GameOptions.StringLanguage).Common();
        foreach (var k in new[] { "s_gameoption_voice_select_restart", "s_common_month_day" })
            if (Ms2.Ui.Hud.MessageBoxData.CommonByKey(k) is var got && got != common(k)) Fail($"message box common {k} is '{got}', not the {code} '{common(k)}'");
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        if (MessageBoxLayer.LayerMovie?.Host?.Model is { } boxModel && boxModel.Tables != tables) Fail("the message box layer's model still reads the start language's tables");
        if (TooltipLayer.LayerMovie?.Host?.Model is { } tipModel && tipModel.Tables != tables) Fail("the tooltip layer's model still reads the start language's tables");
        GD.Print($"experimental options: message box common text after the switch: '{Ms2.Ui.Hud.MessageBoxData.CommonByKey("s_gameoption_voice_select_restart")}'");

        // the field's dialog (no scene reload): the language waits for the next scene, and our notice says so
        int inUse = GameOptions.Language;
        assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        var f = await OpenDialog("field language");
        if (f == null) { Done(null); return; }
        await Select(f, 4);
        string back = System.Array.Find(f.Host.LocaleData.Languages, c => !string.Equals(c, code, System.StringComparison.OrdinalIgnoreCase));
        f.Host.Tab.SetSelectedIndex("m_languageSelect", System.Array.IndexOf(f.Host.LocaleData.Languages, back));
        await Frames(5);
        f.Dialog.OnSave();
        await Frames(30);
        Shot($"notice_next_scene_{code}.png");
        if (GameOptions.Language != inUse || GameOptions.PendingLanguage < 0) Fail($"field: language {GameOptions.Language} (was {inUse}), pending {GameOptions.PendingLanguage}");
        if (MessageBoxLayer.Instance?.Shown != true) Fail("field: no notice for the language that waits");
        GD.Print($"experimental options: field change to {back} waits (pending {GameOptions.PendingLanguage})");
        Done(null);
    }

    /// <summary>Answers the notice a save raises for a row that waits for a restart or the next map; each save has its own.</summary>
    async System.Threading.Tasks.Task CloseNotice(string where)
    {
        if (MessageBoxLayer.Instance?.Shown != true) return;
        Key(Godot.Key.Escape);
        if (!await Until(() => MessageBoxLayer.Instance?.Shown != true, 60)) Fail($"{where}: Escape did not close the notice");
    }

    async System.Threading.Tasks.Task Close(string where, FrontEndOptions o)
    {
        await CloseNotice(where);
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
            if (!Stored(key, out bool s) || s != on) Fail($"{where}: settings.cfg [render] {key} is {(Stored(key, out _) ? s.ToString() : "missing")}, not {on}");
        }
    }

    /// <summary>The loud sound limiter is the last effect on Master while on, and not there while off.</summary>
    void LimiterOnMaster(string where, bool want)
    {
        if (Settings.MasterLimiter != want) Fail($"{where}: the limiter setting is {Settings.MasterLimiter}, want {want}");
        if (MasterLimiter.On != want) Fail($"{where}: the limiter on Master is {MasterLimiter.On}, want {want}");
        else if (want && MasterLimiter.Index() != AudioServer.GetBusEffectCount(0) - 1) Fail($"{where}: the limiter is effect {MasterLimiter.Index()} of {AudioServer.GetBusEffectCount(0)}, want the last");
    }

    // night mode is the compressor first on the Master bus while on, and no compressor of ours while off
    /// <summary>Once the toggle's fade is over: the compressor first on Master at full Mix with the threshold for the main
    /// volume, or gone from Master (nothing of ours on it while off).</summary>
    async System.Threading.Tasks.Task NightModeOnMaster(string where, bool want)
    {
        if (!await Until(() => !NightMode.Ramping, 120)) Fail($"{where}: night mode fade still running after 120 frames");
        if (NightMode.On != want) Fail($"{where}: night mode compressor on Master is {NightMode.On}, want {want}");
        else if (want && NightMode.Index() != 0) Fail($"{where}: night mode compressor at Master effect {NightMode.Index()}, want 0");
        else if (want && NightMode.Mix != 1f) Fail($"{where}: night mode compressor Mix {NightMode.Mix}, want 1 after the fade in");
        else if (want && System.MathF.Abs(NightMode.Threshold - NightModeOptions.ThresholdFor(SoundMix.Shared.MainVolume)) > 0.01f)
            Fail($"{where}: night mode threshold {NightMode.Threshold}, want {NightModeOptions.ThresholdFor(SoundMix.Shared.MainVolume)} for main {SoundMix.Shared.MainVolume}");
    }

    /// <summary>A toggle fades: on goes onto Master at Mix 0 and rises, off stays on Master until its fade out ends, then
    /// leaves. A main volume change moves the threshold. The combat bus's chain gain includes the effect bus.</summary>
    async System.Threading.Tasks.Task NightModeToggleFades()
    {
        Settings.NightMode = false;
        NightMode.Apply();
        if (!NightMode.On || !NightMode.Ramping) Fail($"toggle off: the compressor left at once (on {NightMode.On}, fading {NightMode.Ramping}), want a fade out first");
        await NightModeOnMaster("toggle off", false);
        Settings.NightMode = true;
        NightMode.Apply();
        if (!NightMode.On || NightMode.Mix != 0f || !NightMode.Ramping) Fail($"toggle on: on {NightMode.On} Mix {NightMode.Mix} fading {NightMode.Ramping}, want on at Mix 0 and fading in");
        await Frames(2);
        if (NightMode.Mix <= 0f || NightMode.Mix >= 1f) Fail($"toggle on: Mix {NightMode.Mix} two frames in, want between 0 and 1");
        await NightModeOnMaster("toggle on", true);
        var v = SoundVolumes.From(GameOptions.Current.SoundOption, false, SoundMix.Shared.AppActive);
        SoundMix.Shared.Apply(v with { MainVolume = 0.5f });
        SoundBuses.Sync();
        if (System.MathF.Abs(NightMode.Threshold - -24.02f) > 0.01f) Fail($"main 50%: night mode threshold {NightMode.Threshold}, want -24.02");
        SoundMix.Shared.Apply(v);
        SoundBuses.Sync();
        if (System.MathF.Abs(NightMode.Threshold - NightModeOptions.ThresholdFor(v.MainVolume)) > 0.01f) Fail($"main back: night mode threshold {NightMode.Threshold}");
        // a long frame right after a toggle (the options OK saves, closes and re-lays out) moves the fade by one short step
        // only: two frames after a toggle, each 150 ms long, it is at most 2/6 of the way, never at the end
        await HitchedToggle(false);
        await NightModeOnMaster("hitched toggle off", false);
        await HitchedToggle(true);
        await NightModeOnMaster("hitched toggle on", true);
        // force a non-unity effect gain (the default mix may leave it at 1, where own-gain-only reads the same), then a mute
        int effectBus = AudioServer.GetBusIndex(SoundBuses.Of(Ms2.Audio.SoundCategories.Effect));
        float effectDb = AudioServer.GetBusVolumeDb(effectBus);
        bool effectMute = AudioServer.IsBusMute(effectBus);
        AudioServer.SetBusVolumeDb(effectBus, effectDb - 6f);
        float effect = SoundBuses.ChainGain(SoundBuses.Of(Ms2.Audio.SoundCategories.Effect)), combat = SoundBuses.ChainGain(SoundBuses.Combat);
        float effectOwn = SoundBuses.BusGain(SoundBuses.Of(Ms2.Audio.SoundCategories.Effect)), wantCombat = SoundBuses.BusGain(SoundBuses.Combat) * effect;
        // a leaving ambient voice starts its fade on Master at its level through its own chain
        StringName envBus = SoundBuses.Of(SoundFades.EnvironmentCategory);
        float fadeCombat = AmbientSounds.FadeStartLinear(-6f, SoundBuses.Combat), fadeEnv = AmbientSounds.FadeStartLinear(-6f, envBus);
        float wantFadeCombat = Mathf.DbToLinear(-6f) * SoundBuses.BusGain(SoundBuses.Combat) * effectOwn, wantFadeEnv = Mathf.DbToLinear(-6f) * SoundBuses.BusGain(envBus);
        AudioServer.SetBusMute(effectBus, true);
        float combatMuted = SoundBuses.ChainGain(SoundBuses.Combat);
        AudioServer.SetBusVolumeDb(effectBus, effectDb);
        AudioServer.SetBusMute(effectBus, effectMute);
        if (System.MathF.Abs(effect - effectOwn) > 0.001f) Fail($"effect chain gain {effect}, want its own gain (it sends to Master)");
        if (System.MathF.Abs(combat - wantCombat) > 0.001f || combat >= SoundBuses.BusGain(SoundBuses.Combat) * 0.6f) Fail($"combat chain gain {combat} with the effect bus 6 dB down, want combat {SoundBuses.BusGain(SoundBuses.Combat)} x effect {effect} = {wantCombat}");
        if (combatMuted != 0f) Fail($"combat chain gain {combatMuted} with the effect bus muted, want 0");
        if (System.MathF.Abs(fadeCombat - wantFadeCombat) > 0.001f) Fail($"ambient fade start on the combat bus {fadeCombat} with the effect bus 6 dB down, want -6 dB x combat x effect = {wantFadeCombat}");
        if (System.MathF.Abs(fadeEnv - wantFadeEnv) > 0.001f) Fail($"ambient fade start on the environment bus {fadeEnv}, want -6 dB x environment = {wantFadeEnv}");
    }

    async System.Threading.Tasks.Task HitchedToggle(bool on)
    {
        string where = on ? "hitched toggle on" : "hitched toggle off";
        Settings.NightMode = on;
        NightMode.Apply();
        OS.DelayMsec(150);
        await Frames(1);
        float first = NightMode.Mix;
        OS.DelayMsec(150);
        await Frames(1);
        float second = NightMode.Mix;
        float most = 1f / 6f + 0.01f;
        float done1 = on ? first : 1f - first, done2 = on ? second : 1f - second;
        if (done1 > most || done2 > 2f * most || done2 <= 0f || done2 >= 1f || !NightMode.On)
            Fail($"{where}: Mix {first} then {second} after two 150 ms frames, want at most 1/6 of the fade per frame");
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
        int wantOther = changed ? 40 : SoundMix.DefaultOtherPlayersVolume;
        if (SoundMix.Shared.OtherPlayersPercent != wantOther) Fail($"{where}: SoundMix.OtherPlayersPercent is {SoundMix.Shared.OtherPlayersPercent}, not {wantOther}");
        var vp = GetTree().Root;
        var wantAniso = changed ? Viewport.AnisotropicFiltering.Anisotropy16X : Viewport.AnisotropicFiltering.Anisotropy4X;
        if (vp.AnisotropicFilteringLevel != wantAniso) Fail($"{where}: AnisotropicFilteringLevel is {vp.AnisotropicFilteringLevel}, not {wantAniso}");
        var wantAa = changed ? Viewport.ScreenSpaceAAEnum.Smaa : Viewport.ScreenSpaceAAEnum.Disabled;
        if (vp.ScreenSpaceAA != wantAa) Fail($"{where}: ScreenSpaceAA is {vp.ScreenSpaceAA}, not {wantAa}");
        float wantFsr = changed ? FsrScaling.Performance : FsrScaling.Off;
        if (Settings.Fsr != wantFsr) Fail($"{where}: Settings.Fsr is {Settings.Fsr}, not {wantFsr}");
        FsrApplied(where, wantFsr);
        string storedFsr = StoredFsr();
        if (changed ? storedFsr != "performance" : storedFsr is not (null or "off")) Fail($"{where}: settings.cfg [render] fsr is {storedFsr ?? "missing"}");
        if (changed && !Mathf.IsEqualApprox(vp.FsrSharpness, 0.7f)) Fail($"{where}: FsrSharpness is {vp.FsrSharpness}, not 0.7");
    }

    async System.Threading.Tasks.Task SetIntsAcrossTabs(FrontEndOptions o)
    {
        var c = o.Host.Movie;
        await To(o, "frame_limit");   // Graphics / Performance
        c.SetSelectedIndex(Control("frame_limit"), FrameLimiter.PresetIndexOf(60));
        c.SetSelectedIndex(Control("bg_frame_limit"), FrameLimiter.BgPresetIndexOf(60));
        c.SetSelectedIndex(Control(IdleFrameCap.Key), 2);
        c.SetSelectedIndex(Control("fsr"), 3);   // Performance
        c.SetValue(Control("fsr_sharpness"), 7f);
        c.SetSelectedIndex(Control("anisotropic"), 4);
        c.SetSelectedIndex(Control("screen_aa"), 1);
        c.SetSelectedIndex(Control("view_distance"), 4);
        await Select(o, 2, 0);   // Sound
        c.SetValue(Control("bg_volume"), 25f);
        c.SetValue(Control("combat_volume"), 40f);
        c.SetValue(Control("other_volume"), 40f);
        await Select(o, 0, 0);   // Camera
        c.SetValue(Control("camera_fov"), 20f);
        c.SetValue(Control("camera_zoom_max"), 175f);
        c.SetValue(Control("camera_mouse_sensitivity"), 150f);
        await To(o, "camera_pad_sensitivity");   // Controls / Gamepad Settings
        c.SetValue(Control("camera_pad_sensitivity"), 50f);
        c.SetValue(Control("pad_dead_zone"), 30f);
        c.SetValue(Control("pad_rumble_strength"), 40f);
        await To(o, TouchOptions.SizeKey);   // Controls / Touch
        c.SetValue(Control(TouchOptions.SizeKey), 120f);
        c.SetValue(Control(TouchOptions.OpacityKey), 60f);
        c.SetSelectedIndex(Control(TouchOptions.MenuSideKey), 1);
        c.SetSelectedIndex(Control(TouchOptions.CompactKey), 1);
        c.SetSelectedIndex(Control(TouchOptions.CompactControlsKey), 2);
        await Select(o, 0, 1);   // Interface
        c.SetValue(Control("ui_scale"), 150f);
        c.SetSelectedIndex(Control("hud_max_aspect"), 2);
        c.SetSelectedIndex(Control("cursor_size"), 2);
        await To(o, "tooltip_delay");   // Game / Windows
        c.SetSelectedIndex(Control("tooltip_delay"), 2);
        await To(o, "chat_name_mark");   // Game / Chat
        c.SetSelectedIndex(Control("chat_name_mark"), Ms2.Ui.Hud.ChatNameMark.Line);
    }

    async System.Threading.Tasks.Task CheckShownIntsAcrossTabs(string where, FrontEndOptions o, bool changed)
    {
        var c = o.Host.Movie;
        void Eq(string key, int? got, int want) { if (got != want) Fail($"{where}: {key} shows {got}, not {want}"); }
        await To(o, "frame_limit");   // Graphics / Performance
        Eq("frame_limit", c.GetSelectedIndex(Control("frame_limit")), changed ? FrameLimiter.PresetIndexOf(60) : 0);
        Eq("bg_frame_limit", c.GetSelectedIndex(Control("bg_frame_limit")), changed ? FrameLimiter.BgPresetIndexOf(60) : FrameLimiter.BgPresetIndexOf(FrameLimiter.DefaultBgFps));
        Eq(IdleFrameCap.Key, c.GetSelectedIndex(Control(IdleFrameCap.Key)), changed ? 2 : 0);
        Eq("fsr", c.GetSelectedIndex(Control("fsr")), changed ? 3 : 0);
        Eq("fsr_sharpness", (int?)System.MathF.Round(c.GetValue(Control("fsr_sharpness")) ?? -1f), changed ? 7 : RenderFilterOptions.DefaultFsrSharpnessSteps);
        Eq("anisotropic", c.GetSelectedIndex(Control("anisotropic")), changed ? 4 : 2);
        Eq("screen_aa", c.GetSelectedIndex(Control("screen_aa")), changed ? 1 : 0);
        Eq("view_distance", c.GetSelectedIndex(Control("view_distance")), changed ? 4 : 0);
        await Select(o, 2, 0);   // Sound
        Eq("bg_volume", (int?)System.MathF.Round(c.GetValue(Control("bg_volume")) ?? -1f), changed ? 25 : FrameLimiter.DefaultBgVolume);
        Eq("combat_volume", (int?)System.MathF.Round(c.GetValue(Control("combat_volume")) ?? -1f), changed ? 40 : SoundMix.DefaultCombatVolume);
        Eq("other_volume", (int?)System.MathF.Round(c.GetValue(Control("other_volume")) ?? -1f), changed ? 40 : SoundMix.DefaultOtherPlayersVolume);
        await Select(o, 0, 0);   // Camera
        Eq("camera_fov", (int?)System.MathF.Round(c.GetValue(Control("camera_fov")) ?? -999f), changed ? 20 : 0);
        Eq("camera_zoom_max", (int?)System.MathF.Round(c.GetValue(Control("camera_zoom_max")) ?? -1f), changed ? 175 : 100);
        Eq("camera_mouse_sensitivity", (int?)System.MathF.Round(c.GetValue(Control("camera_mouse_sensitivity")) ?? -1f), changed ? 150 : CameraSensitivity.DefaultPercent);
        await To(o, "camera_pad_sensitivity");   // Controls / Gamepad Settings
        Eq("camera_pad_sensitivity", (int?)System.MathF.Round(c.GetValue(Control("camera_pad_sensitivity")) ?? -1f), changed ? 50 : CameraSensitivity.DefaultPercent);
        Eq("pad_dead_zone", (int?)System.MathF.Round(c.GetValue(Control("pad_dead_zone")) ?? -1f), changed ? 30 : PadOptions.DeadZoneDefaultPercent);
        Eq("pad_rumble_strength", (int?)System.MathF.Round(c.GetValue(Control("pad_rumble_strength")) ?? -1f), changed ? 40 : PadOptions.RumbleDefaultPercent);
        await To(o, TouchOptions.SizeKey);   // Controls / Touch
        Eq(TouchOptions.SizeKey, (int?)System.MathF.Round(c.GetValue(Control(TouchOptions.SizeKey)) ?? -1f), changed ? 120 : TouchOptions.SizeDefault);
        Eq(TouchOptions.OpacityKey, (int?)System.MathF.Round(c.GetValue(Control(TouchOptions.OpacityKey)) ?? -1f), changed ? 60 : TouchOptions.OpacityDefault);
        Eq(TouchOptions.MenuSideKey, c.GetSelectedIndex(Control(TouchOptions.MenuSideKey)), changed ? 1 : 0);
        Eq(TouchOptions.CompactKey, c.GetSelectedIndex(Control(TouchOptions.CompactKey)), changed ? 1 : 0);
        Eq(TouchOptions.CompactControlsKey, c.GetSelectedIndex(Control(TouchOptions.CompactControlsKey)), changed ? 2 : 0);
        await Select(o, 0, 1);   // Interface
        Eq("ui_scale", (int?)System.MathF.Round(c.GetValue(Control("ui_scale")) ?? -1f), changed ? 150 : 100);
        Eq("hud_max_aspect", c.GetSelectedIndex(Control("hud_max_aspect")), changed ? 2 : 0);
        Eq("cursor_size", c.GetSelectedIndex(Control("cursor_size")), changed ? 2 : 0);
        await To(o, "tooltip_delay");   // Game / Windows
        Eq("tooltip_delay", c.GetSelectedIndex(Control("tooltip_delay")), changed ? 2 : 0);
        await To(o, "chat_name_mark");   // Game / Chat
        Eq("chat_name_mark", c.GetSelectedIndex(Control("chat_name_mark")), changed ? Ms2.Ui.Hud.ChatNameMark.Line : Ms2.Ui.Hud.ChatNameMark.Name);
    }

    async System.Threading.Tasks.Task CheckShownAcrossTabs(string where, FrontEndOptions o, IReadOnlyDictionary<string, bool> want)
    {
        foreach (var group in want.GroupBy(kv => ExperimentalOptionPage.TabOf(kv.Key)))
        {
            var nav = NavOf(o, group.Key);
            await Select(o, nav.Opt, nav.Cat);
            foreach (var (key, on) in group)
                if (o.Host.Movie.IsSelected(Control(key)) != on) Fail($"{where}: {key} on {group.Key} shows {o.Host.Movie.IsSelected(Control(key))}, not {on}");
        }
    }

    async System.Threading.Tasks.Task SetBoolsAcrossTabs(FrontEndOptions o, IEnumerable<string> keys, bool on)
    {
        foreach (var group in keys.GroupBy(ExperimentalOptionPage.TabOf))
        {
            var nav = NavOf(o, group.Key);
            await Select(o, nav.Opt, nav.Cat);
            foreach (var k in group) o.Host.Movie.SetSelected(Control(k), on);
        }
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
        bool shotsOnly = false;
        float? optScaleOverride = null;
        int? extraScaleOverride = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--eo-shots" && i + 1 < args.Length) shotDir = args[++i];
            else if (args[i] == "--eo-shots-only") shotsOnly = true;
            else if (args[i] == "--eo-opt-scale" && i + 1 < args.Length && float.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out float os)) optScaleOverride = os;
            else if (args[i] == "--eo-extra-scale" && i + 1 < args.Length && int.TryParse(args[++i], out int es)) extraScaleOverride = es;
        }

        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000)) { Done("no login scene"); return; }
        Settings.OriginalInventory = true;      // the steps read the original window's own objects
        int langAt = System.Array.IndexOf(args, "--eo-lang-shots");
        if (langAt >= 0 && langAt + 1 < args.Length)
        {
            try { await LanguageShots(args[langAt + 1]); }
            catch (System.Exception e) { Done("language shots: " + e); }
            return;
        }
        int onAt = System.Array.IndexOf(args, "--eo-lang-goes-on");
        if (onAt >= 0)
        {
            var codes = onAt + 1 < args.Length ? args[onAt + 1].Split(',') : System.Array.Empty<string>();
            if (codes.Length != 2) { Done("--eo-lang-goes-on takes two language codes, as de,pt"); return; }
            try { await LanguageGoesOn(codes[0], codes[1]); }
            catch (System.Exception e) { Done("language, going on: " + e); }
            return;
        }
        if (optScaleOverride.HasValue) UiScale.SetOptionScale(optScaleOverride.Value);
        if (extraScaleOverride.HasValue) UiScale.SetExtraScale(extraScaleOverride.Value);
        if (!shotsOnly)
            foreach (var k in Keys)
                if (InForce(k) != ExperimentalOptionPage.DefaultOf(k) || Stored(k, out _)) { Done($"{k} is not at its default or stored before the check: run it in a user folder of its own, without MS2_* render variables"); return; }
        assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        GameOptions.Save();
        byte[] optionFile = OptionFile();
        await Frames(60);

        // every option key through the store the dialog uses: a key the store does not know throws when its tab builds
        var keyStore = new ExperimentalOptions();
        foreach (var opt in ExperimentalOptionPage.Options)
        {
            try { keyStore.Get(opt.Key); keyStore.Lock(opt.Key); }
            catch (System.Exception e) { Fail($"store: {opt.Key} throws {e.GetType().Name}: {e.Message}"); }
        }
        foreach (var (env, key) in new[] { ("MS2_MSGBOX_CLOSE_FADE", "msgbox_close_fade"), ("MS2_MSGBOX_KEY_HINTS", "msgbox_key_hints") })
        {
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) continue;
            System.Environment.SetEnvironmentVariable(env, "1");
            string lockText = keyStore.Lock(key);
            System.Environment.SetEnvironmentVariable(env, null);
            if (lockText != $"Set by the environment ({env}).") Fail($"store: {key} with {env} set is locked as '{lockText}'");
            if (keyStore.Lock(key) != null) Fail($"store: {key} with no {env} is locked as '{keyStore.Lock(key)}'");
        }

        // the dialog as a field opens it: our entry, the tab not built until opened
        var swOpen = System.Diagnostics.Stopwatch.StartNew();
        var o = await OpenDialog("first open");
        swOpen.Stop();
        if (o == null) { Done(null); return; }
        GD.Print($"experimental options: first-open-ms={swOpen.Elapsed.TotalMilliseconds:F1}");
        var d = o.Dialog;
        var c = o.Host.Movie;
        var h = c.Host;
        var page = d.PageOf(OwnOptionTab.Lighting) as OwnOptionPage;
        int lightingIdx = page == null ? 0 : d.OwnIndexOf(page.Id);
        if (lightingIdx == 0) { Done("the dialog has no Lighting page"); return; }
        int entries = Ms2.Avm2.Rt.ToInt32(h.Get(h.Get(h.Get(h.Entity, "m_option"), "dataProvider"), "length"));
        GD.Print($"experimental options: page list entries {entries}, Lighting index {lightingIdx}");
        if (entries != 6) Fail($"the page list has {entries} entries, not 6");
        if (c.OwnTabAt(lightingIdx) != null) Fail("our Lighting tab was built before it was opened");

        // Verify every target tab renders its mapped rows, labels, notes, locks and scrolls when taller than 524px
        var sb = h.Get(h.Entity, "m_scrollBar");
        foreach (var nav in AllTabNav)
        {
            var (navOpt, navCat, expectedIdx) = NavOf(o, nav.Tab);
            await Select(o, navOpt, navCat);
            if (d.Tab != expectedIdx) Fail($"tab {nav.Tab}: expected index {expectedIdx}, got {d.Tab}");
            Shot($"tab_{nav.ShotTag}_top.png");
            var slice = d.ExtrasOf(nav.Tab);
            if (slice == null) { Fail($"tab {nav.Tab}: missing Extras slice"); continue; }
            var tabComp = h.Invoke(h.Entity, "getTabComponent", expectedIdx);
            double tabH = Ms2.Avm2.Rt.ToNumber(h.Get(tabComp, "height"));
            if (tabH > 524.0)
            {
                if (!Ms2.Avm2.Rt.ToBoolean(h.Get(sb, "enabled"))) Fail($"{nav.Tab} scrollbar disabled despite height {tabH:F1}");
                h.Set(sb, "position", 10000.0);
                await Frames(5);
                if (Ms2.Avm2.Rt.ToNumber(h.Get(sb, "position")) <= 0) Fail($"{nav.Tab} scrollbar position did not advance");
                Shot($"tab_{nav.ShotTag}_bottom.png");
                double scrolledY = Ms2.Avm2.Rt.ToNumber(h.Get(tabComp, "y"));
                var lastCtrl = slice.Rows.LastOrDefault(r => r.Kind is OwnRowKind.Check or OwnRowKind.Choice or OwnRowKind.Slider or OwnRowKind.Button);
                if (lastCtrl.Name != null)
                {
                    double rawY = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", lastCtrl.Name, -1), "y"));
                    double visY = scrolledY + rawY;
                    if (visY < 0 || visY > 515) Fail($"{nav.Tab}: scrolling did not bring {lastCtrl.Name} into view (y={visY:F1})");
                }
                // mid-page rows in view (the system cursor and tooltip delay rows; the Controller rows); the scroll position
                // runs 0 to the bottom one (just set) over the tab's height past the 524 px view
                double bottom = Ms2.Avm2.Rt.ToNumber(h.Get(sb, "position"));
                foreach (var (key, control, file) in new[]
                {
                    ("tooltip_delay", "m_tooltipDelay", "tab_interface_tooltip_delay.png"),
                    ("pad_dead_zone", "m_padDeadZone", "tab_camera_controller.png"),
                    ("chat_web_links", "m_chatWebLinks", "tab_chat_web_links.png"),
                })
                {
                    if (shotDir == null || nav.Tab != ExperimentalOptionPage.TabOf(key) || !slice.Has(key)) continue;
                    double rowY = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", control, -1), "y"));
                    double at = bottom * System.Math.Clamp((rowY - 300) / System.Math.Max(1, tabH - 524), 0, 1);
                    GD.Print($"experimental options: {key} row y {rowY}, tab {tabH}, scroll {at:0.#} of {bottom}");
                    h.Set(sb, "position", at);
                    await Frames(5);
                    Shot(file);
                }
                if (shotDir != null && nav.Tab == ExperimentalOptionPage.TabOf("screenshot_details") && slice.Has("screenshot_details"))
                {
                    // the Screenshots rows in view, scrolled the same way as the tooltip delay rows
                    double rowY = Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(h.Entity, "getTabChild", "m_screenshotDetails", -1), "y"));
                    h.Set(sb, "position", 10000.0);
                    await Frames(3);
                    double scrollEnd = Ms2.Avm2.Rt.ToNumber(h.Get(sb, "position"));
                    h.Set(sb, "position", scrollEnd * System.Math.Clamp((rowY - 200) / (tabH - 524), 0, 1));
                    await Frames(5);
                    Shot("tab_interface_screenshots.png");
                }
                h.Set(sb, "position", 0.0);
                await Frames(3);
            }
            foreach (var opt in ExperimentalOptionPage.Options)
            {
                if (ExperimentalOptionPage.TabOf(opt.Key) != nav.Tab || !slice.Has(opt.Key)) continue;
                string lockReason = slice.LockOf(opt.Key);
                string lbl = Ms2.Avm2.Rt.ToString(h.Get(h.Invoke(h.Entity, "getTabChild", opt.Control, -1), "label"));
                if (lbl != opt.Label) Fail($"{nav.Tab} {opt.Key}: label '{lbl}', want '{opt.Label}'");
                bool expectTtsLock = opt.Key is "tts" or "tts_notices" or "tts_chat" && !GameTts.Available;
                if (expectTtsLock)
                {
                    if (lockReason != GameTts.UnavailableReason) Fail($"{opt.Key} lock '{lockReason}', want '{GameTts.UnavailableReason}'");
                }
                else if (opt.Key == "headphone_spatial_audio")
                {
                    // an engine without patch 0039 takes the key and does nothing: the row is locked with its note there
                    string want = SoundBuses.SpatialAudioSupported ? null : ExperimentalOptions.SpatialAudioUnsupportedNote;
                    if (lockReason != want && !(want == null && lockReason == ExperimentalOptions.SpatialAudioStereoOnlyNote)) Fail($"{opt.Key} lock '{lockReason}', want '{want}'");
                }
                else if (lockReason != null) Fail($"{opt.Key} is greyed on this machine: {lockReason}");
            }
        }
        // the search bar: hits from every page, the open page's other rows dimmed, the list opens upward inside the dialog
        {
            var search = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
            var hitList = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
            if (Ms2.Avm2.Rt.IsNullish(search) || Ms2.Avm2.Rt.IsNullish(hitList)) Fail("search: the search bar is missing");
            else
            {
                var (accOpt, accCat, _) = NavOf(o, OwnOptionTab.Accessibility);
                await Select(o, accOpt, accCat);
                h.Set(search, "text", "text");
                h.Invoke(search, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
                await Frames(5);
                int hitCount = Ms2.Avm2.Rt.ToInt32(h.Get(h.Get(hitList, "dataProvider"), "length")) - 1;
                GD.Print($"experimental options: search 'text' hits {hitCount}");
                if (hitCount < 2) Fail($"search: 'text' found {hitCount} rows");
                Shot("search_dimmed.png");
                h.Invoke(hitList, "open");
                await Frames(10);
                Shot("search_hits.png");
                h.Invoke(hitList, "close");
                // the client's own rows are found too (their labels are the tab movies' text fields)
                // (typed right after the close, so the list reopens while its close tween still runs)
                // "volume": the Sound tab's own master volume slider is a client row, this port's background volume slider is not
                h.Set(search, "text", "volume");
                h.Invoke(search, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
                await Frames(5);
                var clientDp = h.Get(hitList, "dataProvider");
                int clientHits = Ms2.Avm2.Rt.ToInt32(h.Get(clientDp, "length")) - 1;
                var clientLabels = new System.Text.StringBuilder();
                for (int i = 1; i <= clientHits; i++)
                    clientLabels.Append(i > 1 ? " | " : "").Append(Ms2.Avm2.Rt.ToString(h.Get(h.Invoke(clientDp, "requestItemAt", i), "label")));
                int ownClientHits = c.SearchClientHitCount;
                GD.Print($"experimental options: search 'volume' hits {clientHits} ({ownClientHits} client rows): {clientLabels}");
                if (ownClientHits < 1 || clientHits <= ownClientHits) Fail($"search: 'volume' found {ownClientHits} client rows of {clientHits}, the client's Sound rows or ours are missing");
                h.Invoke(hitList, "open");
                await Frames(10);
                var shown = Ms2.Avm2.Rt.IsNullish(h.Get(hitList, "m_dropdownAni")) ? null
                    : h.Get(h.Get(hitList, "m_dropdownAni"), "m_dummy") as Ms2.Avm2.Flash.AsContainer;
                if (shown != null && shown.Children.Count != 1) Fail($"search: {shown.Children.Count} hit lists drawn after a quick reopen");
                Shot("search_client_hits.png");
                h.Invoke(hitList, "close");
                h.Set(search, "text", "");
                h.Invoke(search, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
                await Frames(5);
            }
        }
        {
            var (lo, lc, _) = NavOf(o, OwnOptionTab.Lighting);
            await Select(o, lo, lc);
        }
        if (c.OwnTabAt(lightingIdx) == null || !page.Active) { Done($"Lighting tab did not open (built {c.OwnTabAt(lightingIdx) != null}, active {page.Active})"); return; }
        if (shotsOnly)
        {
            await Close("shots-only", o);
            Done(null);
            return;
        }
        bool rrPlugin = PathTracer.RayReconstructionReady;
        bool rrUpscale = rrPlugin && PathTracer.Denoiser.Upscale;
        foreach (var (key, want) in new[] { ("pt_ray_reconstruction", rrPlugin), ("pt_rr_upscale", rrUpscale) })
            if (page.Has(key) != want) Fail($"{key} {(want ? "has no row with a ready denoiser plugin" : "has a row without a ready denoiser plugin")}");

        // Baseline save once after visiting native tabs so display resolution matches this host's ScreenModes;
        // then changing ONLY our settings across all tabs and clicking OK must keep GameOption.xml byte-identical.
        c.OnCallback("OnSave", System.Array.Empty<object>());
        optionFile = OptionFile();

        // every choice on + HDR sliders & int settings changed across their new tabs, OK
        var allOn = Keys.ToDictionary(k => k, _ => true);
        await SetBoolsAcrossTabs(o, Keys, true);
        await To(o, "hdr_peak_nits");   // Graphics / HDR Monitor
        c.SetValue(SliderControl("hdr_peak_nits"), 1400f);
        c.SetValue(SliderControl("hdr_paper_white_nits"), 260f);
        await SetIntsAcrossTabs(o);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("OK", allOn);
        bool hasPk = StoredNumber("hdr_peak_nits", out float pk);
        if (Settings.HdrPeakNits != 1400f || !hasPk || pk != 1400f)
            Fail($"OK: hdr_peak_nits in force={Settings.HdrPeakNits}, stored={(hasPk ? pk.ToString() : "missing")}, want 1400");
        bool hasPw = StoredNumber("hdr_paper_white_nits", out float pw);
        if (Settings.HdrPaperWhiteNits != 260f || !hasPw || pw != 260f)
            Fail($"OK: hdr_paper_white_nits in force={Settings.HdrPaperWhiteNits}, stored={(hasPw ? pw.ToString() : "missing")}, want 260");
        CheckStoredInts("OK", true);
        await NightModeOnMaster("OK", true);
        PathTracingStays("OK", true);
        if (!OptionFile().SequenceEqual(optionFile)) Fail("OK with only our settings changed rewrote the option file with other bytes");
        string xmlText = System.Text.Encoding.UTF8.GetString(OptionFile());
        foreach (var k in ExperimentalOptionPage.AllKeys)
            if (xmlText.Contains(k, System.StringComparison.OrdinalIgnoreCase))
                Fail($"client GameOption.xml unexpectedly contains port-added key '{k}'");
        await Close("OK", o);

        // reopened: each tab shows its stored values; changes closed with Cancel are dropped
        o = await OpenDialog("reopen");
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        await CheckShownAcrossTabs("reopen", o, allOn);
        await To(o, "hdr_peak_nits");
        if (c.GetValue(SliderControl("hdr_peak_nits")) != 1400f) Fail($"reopen: hdr_peak_nits shows {c.GetValue(SliderControl("hdr_peak_nits"))}, want 1400");
        if (c.GetValue(SliderControl("hdr_paper_white_nits")) != 260f) Fail($"reopen: hdr_paper_white_nits shows {c.GetValue(SliderControl("hdr_paper_white_nits"))}, want 260");
        await CheckShownIntsAcrossTabs("reopen", o, true);
        await To(o, "rt_shadows");
        c.SetSelected(Control("rt_shadows"), false);
        await To(o, "hdr_peak_nits");
        c.SetValue(SliderControl("hdr_peak_nits"), 1800f);
        await Select(o, 0, 0);
        c.SetValue(Control("camera_fov"), 5f);
        await Select(o, 2, 0);   // Sound
        c.SetSelected(Control("night_mode"), false);
        await Close("cancel", o);
        CheckStored("cancel", allOn);
        if (Settings.HdrPeakNits != 1400f) Fail($"cancel: hdr_peak_nits changed to {Settings.HdrPeakNits}, want 1400");
        CheckStoredInts("cancel", true);
        await NightModeOnMaster("cancel", true);

        // Reset all pages (ResetPages(0)), OK: all off and sliders/ints back to defaults
        o = await OpenDialog("reset");
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        await CheckShownAcrossTabs("after cancel", o, allOn);
        await CheckShownIntsAcrossTabs("after cancel", o, true);
        o.Dialog.ResetPages(0);
        var allOff = Keys.ToDictionary(k => k, ExperimentalOptionPage.DefaultOf);   // a reset gives every row its default (off, but the limiter's on)
        await CheckShownAcrossTabs("reset", o, allOff);
        await To(o, "hdr_peak_nits");
        if (c.GetValue(SliderControl("hdr_peak_nits")) != HdrDisplay.DefaultPeakNits) Fail($"reset: hdr_peak_nits shows {c.GetValue(SliderControl("hdr_peak_nits"))}, want {HdrDisplay.DefaultPeakNits}");
        if (c.GetValue(SliderControl("hdr_paper_white_nits")) != HdrDisplay.DefaultPaperWhiteNits) Fail($"reset: hdr_paper_white_nits shows {c.GetValue(SliderControl("hdr_paper_white_nits"))}, want {HdrDisplay.DefaultPaperWhiteNits}");
        await CheckShownIntsAcrossTabs("reset", o, false);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("reset", allOff);
        if (Settings.HdrPeakNits != HdrDisplay.DefaultPeakNits || Settings.HdrPaperWhiteNits != HdrDisplay.DefaultPaperWhiteNits)
            Fail($"reset save: peak={Settings.HdrPeakNits} paperWhite={Settings.HdrPaperWhiteNits}");
        CheckStoredInts("reset", false);
        await NightModeOnMaster("reset", false);
        LimiterOnMaster("reset", true);
        PathTracingStays("reset", false);
        // the reset took "Original windows" off, and the open dialog's window with it: the steps go on in the original one
        await Close("reset", o);
        allOff.Remove("original_inventory");      // on from here, by OpenDialog
        o = await OpenDialog("after reset");
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        // the loud sound limiter row: off takes the limiter from Master and stores false, on puts it back last
        await To(o, "master_limiter");
        if (c.IsSelected(Control("master_limiter")) != true) Fail("reset: the loud sound limiter row shows off, want its default on");
        c.SetSelected(Control("master_limiter"), false);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        LimiterOnMaster("limiter off", false);
        if (!Stored("master_limiter", out bool limiterStored) || limiterStored) Fail("limiter off: settings.cfg does not hold master_limiter=false");
        c.SetSelected(Control("master_limiter"), true);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        LimiterOnMaster("limiter on again", true);
        await Close("after reset", o);

        // the login scene's own dialog (simple mode): Graphics with our entries, Sound, Language and Accessibility stay usable
        o = await OpenDialog("simple", scene: GameFlow.SceneIdFor(GameFlow.State.Login));
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        h = c.Host;
        if (!o.Dialog.Simple) Fail("simple: the login scene's dialog is not in simple mode");
        bool ButtonOn(int i) => Ms2.Avm2.Rt.ToBoolean(h.Get(h.Invoke(h.Get(h.Entity, "m_option"), "getButtonAt", i), "enabled"));
        GD.Print($"experimental options: simple buttons {string.Join(",", Enumerable.Range(0, 6).Select(i => ButtonOn(i) ? "on" : "off"))}");
        if (!ButtonOn(1) || !ButtonOn(2) || !ButtonOn(4) || !ButtonOn(5)) Fail("simple: Graphics, Sound, Language or Accessibility is greyed");
        if (ButtonOn(0) || ButtonOn(3)) Fail("simple: a client button the lobby greys is usable");
        // Graphics tab (opened by default in simple mode) holds the settings backup
        if (o.Dialog.Tab != o.Dialog.MovieIndex(6)) Fail($"simple: the dialog did not open on Graphics (tab {o.Dialog.Tab})");
        if (Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_exportSettings", -1))
            || Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_importSettings", -1)))
            Fail("simple: settings backup buttons missing on the Graphics tab in lobby mode");
        if (Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_bugReportCopy", -1))
            || Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_openLogFolder", -1)))
            Fail("simple: bug report buttons missing on the Graphics tab in lobby mode");
        CheckBugReportActions();
        await To(o, "rt_shadows");      // a page's rows are there once it was opened
        c.SetSelected(Control("rt_shadows"), true);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("simple", new Dictionary<string, bool> { ["rt_shadows"] = true });
        await CloseNotice("simple");
        c.SetSelected(Control("rt_shadows"), false);
        c.OnCallback("OnSave", System.Array.Empty<object>());
        CheckStored("simple off", allOff);
        {
            var (lo, lc, li) = NavOf(o, OwnOptionTab.Lighting);
            await Select(o, lo, lc);
            Shot("14_lighting_simple.png");
            if (o.Dialog.Tab != li || o.Dialog.PageOf(OwnOptionTab.Lighting)?.Active != true) Fail($"simple: the Lighting page did not open (tab {o.Dialog.Tab})");
        }
        if (!Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_exportSettings", -1)))
            Fail("simple: settings backup buttons should not appear on the Lighting page");
        if (o.Dialog.ExtrasOf(OwnOptionTab.Backup)?.Has("export_settings") != false)
            Fail("simple: Backup & Support should not also expose export_settings in lobby mode");
        await Close("simple", o);

        // a GPU without ray tracing, day and night set by the environment, empty Discord app_id: every locked row greyed on its tab
        System.Environment.SetEnvironmentVariable("MS2_DAY_NIGHT", "0");
        var store = new ExperimentalOptions { PathTracingDevice = () => false, RayQueryDevice = () => false, DiscordAppId = () => "" };
        o = await OpenDialog("unsupported", store);
        if (o == null) { Done(null); return; }
        c = o.Host.Movie;
        h = c.Host;
        var reasons = new Dictionary<string, string>
        {
            ["day_night"] = "Set by the environment (MS2_DAY_NIGHT).",
            ["path_tracing"] = "Needs an NVIDIA GPU with ray tracing.",
            ["rt_shadows"] = "Needs a GPU with ray queries.",
            ["rt_ao"] = "Needs a GPU with ray queries.",
            ["discord_presence"] = "Needs [discord] app_id in settings.cfg.",
        };
        foreach (var group in reasons.GroupBy(kv => ExperimentalOptionPage.TabOf(kv.Key)))
        {
            var nav = NavOf(o, group.Key);
            await Select(o, nav.Opt, nav.Cat);
            if (group.Key == OwnOptionTab.Lighting) Shot("12_lighting_greyed.png");
            foreach (var (k, reason) in group)
            {
                bool enabled = Ms2.Avm2.Rt.ToBoolean(h.Get(h.Invoke(h.Entity, "getTabChild", Control(k), -1), "enabled"));
                string note = c.GetText(ExperimentalOptionPage.NoteName(Control(k)));
                if (enabled) Fail($"unsupported: {k} on {group.Key} is not greyed");
                if (note != reason) Fail($"unsupported: {k} on {group.Key} note '{note}', not '{reason}'");
                c.SetSelected(Control(k), true);
            }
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
            cfg.SetValue("render", "combat_volume", 30);
            cfg.SetValue("render", "night_mode", true);
            cfg.SetValue("render", "music_short_pause", true);
            cfg.SetValue("render", "other_volume", 60);
            cfg.SetValue("render", "ui_scale", 130);
            cfg.SetValue("render", "hdr_peak_nits", 1200f);
            cfg.SetValue("render", "view_distance", 200);
            cfg.SetValue("game", "hud_max_aspect", 16);
            cfg.SetValue("game", "camera_fov", 15);
            cfg.SetValue("game", "camera_smooth_collision", true);
            cfg.SetValue("game", "camera_smooth_follow", true);
            cfg.SetValue("game", "camera_zoom_no_stop", true);
            cfg.SetValue("game", "camera_mouse_sensitivity", 200);
            cfg.SetValue("game", "camera_pad_invert_y", true);
            cfg.SetValue("game", "pad_rumble_strength", 0);
            cfg.SetValue("ui", "cursor_size", 150);
            cfg.SetValue("sound", "audio_mono", true);
            cfg.SetValue("sound", "audio_device", "No such device");
            cfg.SetValue("accessibility", "tts", true);
            cfg.SetValue("accessibility", "screen_reader", true);
            cfg.SetValue("combat", "party_effect_opacity", "50");
            cfg.Save(Settings.UserConfig);
            Settings.ReloadFromDisk();
            if (Engine.MaxFps != 75) Fail($"reload: Engine.MaxFps is {Engine.MaxFps}, want 75");
            if (SoundMix.Shared.BackgroundVolumePercent != 40) Fail($"reload: BackgroundVolumePercent is {SoundMix.Shared.BackgroundVolumePercent}, want 40");
            if (SoundMix.Shared.CombatVolumePercent != 30) Fail($"reload: CombatVolumePercent is {SoundMix.Shared.CombatVolumePercent}, want 30");
            if (AudioServer.GetBusIndex(SoundBuses.Combat) < 0 || System.MathF.Abs(SoundBuses.BusGain(SoundBuses.Combat) - 0.3f) > 0.01f) Fail($"reload: combat bus gain is {SoundBuses.BusGain(SoundBuses.Combat)}, want 0.3");
            await NightModeOnMaster("reload", true);
            await NightModeToggleFades();
            if (SoundMix.Shared.OtherPlayersPercent != 60) Fail($"reload: OtherPlayersPercent is {SoundMix.Shared.OtherPlayersPercent}, want 60");
            if (UiScale.ExtraScalePercent != 130) Fail($"reload: UiScale.ExtraScalePercent is {UiScale.ExtraScalePercent}, want 130");
            if (UiScale.HudMaxAspect != 16) Fail($"reload: UiScale.HudMaxAspect is {UiScale.HudMaxAspect}, want 16");
            if (Settings.HdrPeakNits != 1200f) Fail($"reload: HdrPeakNits is {Settings.HdrPeakNits}, want 1200");
            if (Settings.ViewDistance != 200) Fail($"reload: ViewDistance is {Settings.ViewDistance}, want 200");
            if (Settings.CameraFovOffset != 15) Fail($"reload: CameraFovOffset is {Settings.CameraFovOffset}, want 15");
            if (!Settings.CameraSmoothCollision) Fail("reload: CameraSmoothCollision stayed false");
            if (!Settings.CameraSmoothFollow) Fail("reload: CameraSmoothFollow stayed false");
            if (!Settings.CameraZoomNoStop) Fail("reload: CameraZoomNoStop stayed false");
            if (Settings.CameraMouseSensitivity != 200) Fail($"reload: CameraMouseSensitivity is {Settings.CameraMouseSensitivity}, want 200");
            if (!Settings.CameraPadInvertY) Fail("reload: CameraPadInvertY stayed false");
            if (Settings.PadRumbleStrength != 0) Fail($"reload: PadRumbleStrength is {Settings.PadRumbleStrength}, want 0");
            if (Settings.CursorSize != 150) Fail($"reload: CursorSize is {Settings.CursorSize}, want 150");
            if (MouseCursorLayer.Cursor is { } rc && rc.Scale != 1.5f) Fail($"reload: the cursor clip's scale is {rc.Scale}, want 1.5");
            if (!Settings.AudioMono || !AudioOutput.MonoOn) Fail($"reload: AudioMono {Settings.AudioMono}, the downmix on Master {AudioOutput.MonoOn}");
            if (Settings.AudioDevice != "No such device") Fail($"reload: AudioDevice is '{Settings.AudioDevice}'");
            if (AudioOutput.Device != AudioOutputOptions.DefaultDevice) Fail($"reload: a gone device plays on '{AudioOutput.Device}', not the system default");
            if (Settings.PartyEffectOpacity != 50) Fail($"reload: PartyEffectOpacity is {Settings.PartyEffectOpacity}, want 50");
            if (ScreenReaderLayer.Instance == null) Fail("reload: the screen reader layer did not come with the option");

            // Restore defaults via ReloadFromDisk and verify live hosts return to defaults immediately.
            cfg.SetValue("render", "frame_limit", "off");
            cfg.SetValue("render", "bg_volume", FrameLimiter.DefaultBgVolume);
            cfg.SetValue("render", "combat_volume", SoundMix.DefaultCombatVolume);
            cfg.SetValue("render", "night_mode", false);
            cfg.SetValue("render", "music_short_pause", false);
            cfg.SetValue("render", "other_volume", SoundMix.DefaultOtherPlayersVolume);
            cfg.SetValue("render", "ui_scale", GameOption.Interface.DefaultExperimentalScale);
            cfg.SetValue("render", "hdr_peak_nits", HdrDisplay.DefaultPeakNits);
            cfg.SetValue("render", "view_distance", ViewDistanceOptions.DefaultPercent);
            cfg.SetValue("game", "hud_max_aspect", 0);
            cfg.SetValue("game", "camera_fov", CameraOptions.DefaultExtraFovDeg);
            cfg.SetValue("game", "camera_smooth_collision", false);
            cfg.SetValue("game", "camera_smooth_follow", false);
            cfg.SetValue("game", "camera_zoom_no_stop", false);
            cfg.SetValue("game", "camera_mouse_sensitivity", CameraSensitivity.DefaultPercent);
            cfg.SetValue("game", "camera_pad_invert_y", false);
            cfg.SetValue("game", "pad_rumble_strength", PadOptions.RumbleDefaultPercent);
            cfg.SetValue("ui", "cursor_size", CursorSizeOptions.DefaultPercent);
            cfg.SetValue("sound", "audio_mono", false);
            cfg.SetValue("sound", "audio_device", AudioOutputOptions.DefaultDevice);
            cfg.SetValue("accessibility", "tts", false);
            cfg.SetValue("accessibility", "screen_reader", false);
            cfg.SetValue("combat", "party_effect_opacity", "100");
            cfg.Save(Settings.UserConfig);
            Settings.ReloadFromDisk();
            if (Engine.MaxFps != 0) Fail($"reload restore: Engine.MaxFps is {Engine.MaxFps}, want 0");
            if (SoundMix.Shared.BackgroundVolumePercent != FrameLimiter.DefaultBgVolume) Fail($"reload restore: BackgroundVolumePercent is {SoundMix.Shared.BackgroundVolumePercent}");
            if (SoundMix.Shared.CombatVolumePercent != SoundMix.DefaultCombatVolume) Fail($"reload restore: CombatVolumePercent is {SoundMix.Shared.CombatVolumePercent}");
            await NightModeOnMaster("reload restore", false);
            if (SoundMix.Shared.OtherPlayersPercent != SoundMix.DefaultOtherPlayersVolume) Fail($"reload restore: OtherPlayersPercent is {SoundMix.Shared.OtherPlayersPercent}");
            if (UiScale.ExtraScalePercent != GameOption.Interface.DefaultExperimentalScale) Fail($"reload restore: UiScale.ExtraScalePercent is {UiScale.ExtraScalePercent}");
            if (UiScale.HudMaxAspect != 0) Fail($"reload restore: UiScale.HudMaxAspect is {UiScale.HudMaxAspect}");
            if (Settings.CameraSmoothCollision) Fail("reload restore: CameraSmoothCollision stayed true");
            if (Settings.CameraSmoothFollow) Fail("reload restore: CameraSmoothFollow stayed true");
            if (Settings.CameraZoomNoStop) Fail("reload restore: CameraZoomNoStop stayed true");
            if (Settings.AudioMono || AudioOutput.MonoOn) Fail($"reload restore: AudioMono {Settings.AudioMono}, the downmix on Master {AudioOutput.MonoOn}");
            LimiterOnMaster("reload restore", true);   // the limiter is on by default
            if (AudioServer.GetBusEffectCount(0) != 1) Fail($"reload restore: Master has {AudioServer.GetBusEffectCount(0)} effects, want only the limiter");
            if (ScreenReaderLayer.Instance != null) Fail("reload restore: the screen reader layer stayed with the option off");
        }

        await FsrLevels();
        await CheckQuickSetup();
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"experimental options: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>Interface > Client's bug report buttons through the real store: the copied text has the system lines and
    /// no home folder or account; the folder buttons ask the shell to open the screenshot and log folders.</summary>
    void CheckBugReportActions()
    {
        var store = new ExperimentalOptions();
        store.InvokeAction("bug_report_copy");
        string t = BugReportInfo.LastText;
        foreach (var key in new[] { "build: ", "os: ", "gpu: ", "driver: ", "render: ", "data: ", "screen mode: ", "window: ", "ui scale: " })
            if (!t.Contains("\n" + key) && !t.StartsWith(key, System.StringComparison.Ordinal)) Fail($"bug report: no \"{key.Trim()}\" line");
        string home = System.Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrEmpty(home) && home.Length > 1 && t.Contains(home)) Fail("bug report: the text holds the home folder");
        if (t.Contains("map: ") || t.Contains("log:")) Fail("bug report: field or log lines in the system text");
        if (DisplayServer.ClipboardGet() != t) Fail("bug report: the clipboard does not hold the text");
        GD.Print("experimental options: bug report text\n" + t);
        string shellLog = Ms2Godot.TestHooks.Env(Ms2Godot.Hook.SHELL_OPEN_LOG);
        if (string.IsNullOrEmpty(shellLog)) { GD.Print("experimental options: MS2_SHELL_OPEN_LOG unset, folder buttons not run"); return; }
        int before = System.IO.File.Exists(shellLog) ? System.IO.File.ReadAllLines(shellLog).Length : 0;
        store.InvokeAction("open_screenshot_folder");
        store.InvokeAction("open_log_folder");
        var lines = System.IO.File.Exists(shellLog) ? System.IO.File.ReadAllLines(shellLog) : System.Array.Empty<string>();
        if (lines.Length != before + 2) { Fail($"bug report: folder buttons wrote {lines.Length - before} shell opens, want 2"); return; }
        if (lines[before] != BugReportInfo.ScreenshotFolderPath()) Fail("bug report: screenshot folder opened " + System.IO.Path.GetFileName(lines[before]));
        if (!System.IO.Directory.Exists(lines[before + 1])) Fail("bug report: the log folder does not exist");
    }

    /// <summary>The first-run quick setup through its pages: the display page with nothing changed goes on without the keep
    /// question, the controls page keeps keyboard and mouse with no pad, the text page stores its size; Done and Skip both
    /// store "done" and run the caller's continuation once.</summary>
    async System.Threading.Tasks.Task CheckQuickSetup()
    {
        int finished = 0;
        var q = QuickSetup.Open(() => finished++);
        await Frames(3);
        if (q.Page != 0) Fail($"quick setup: opened on page {q.Page}");
        Shot("30_quick_setup_display.png");
        q.PressNext();
        await Frames(2);
        if (q.AskingKeep) Fail("quick setup: an unchanged display asked to keep");
        if (q.Page != 1) Fail($"quick setup: display Next went to page {q.Page}");
        if (q.Picked("Input") != 0) Fail("quick setup: no pad here, yet the pad is preselected");
        Shot("31_quick_setup_controls.png");
        q.PressNext();
        await Frames(2);
        if (q.Page != 2) Fail($"quick setup: controls Next went to page {q.Page}");
        q.Pick("TextSize", 2);
        await Frames(2);
        Shot("32_quick_setup_text.png");
        q.PressNext();
        await Frames(3);
        if (finished != 1) Fail($"quick setup: Done ran the continuation {finished}x");
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        if (cfg.GetValue("accessibility", "text_size", "").ToString() != "125") Fail($"quick setup: text_size stored {cfg.GetValue("accessibility", "text_size", "")}");
        if (Settings.QuickSetupState != Ms2.Ui.QuickSetupPlan.Done) Fail($"quick setup: state {Settings.QuickSetupState} after Done");
        if (Settings.PadDefault) Fail("quick setup: keyboard kept, yet pad_default is on");
        new ExperimentalOptions().SaveChoiceValues(new[] { new System.Collections.Generic.KeyValuePair<string, string>("text_size", "100") });
        Settings.SaveQuickSetupState("");
        finished = 0;
        q = QuickSetup.Open(() => finished++);
        await Frames(2);
        q.Finish();
        await Frames(2);
        if (finished != 1) Fail($"quick setup: Skip ran the continuation {finished}x");
        if (Settings.QuickSetupState != Ms2.Ui.QuickSetupPlan.Done) Fail("quick setup: Skip did not store done");
        if (GetTree().Root.GetNodeOrNull(QuickSetup.NodeName) != null) Fail("quick setup: the layer stayed after Skip");
        if (Settings.TextSize != 100) Fail($"quick setup: text size not restored ({Settings.TextSize})");
        Settings.SavePadDefault(true);
        Settings.PadDefault = false;        // a stale cache: the reload must read the file again
        Settings.ReloadFromDisk();
        if (!Settings.PadDefault) Fail("quick setup: pad_default on did not survive a reload");
        Settings.SavePadDefault(false);
        Settings.ReloadFromDisk();
        if (Settings.PadDefault) Fail("quick setup: pad_default off did not survive a reload");
    }
}
