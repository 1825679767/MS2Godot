using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// The Experimental options page's store (<see cref="ExperimentalOptionPage"/>): the [render] keys of the game's own
/// settings (<see cref="Settings"/>), never the client's option file. A value the environment or res://local.cfg sets
/// wins over user://settings.cfg (Settings reads them in that order), so its row is greyed with the reason; so is a
/// ray tracing row on a GPU that cannot run it. OK writes only the changed keys to user://settings.cfg and puts them in
/// force through Settings' setters: the fields read them as they load. Path tracing is for the next start only: the
/// value goes into the startup file when the options save (StartupDisplay) and the running game keeps the state it
/// started with (Settings.PathTracingNextStart). The Ray Reconstruction rows exist only when the engine reports the
/// player's denoiser plugin ready (and, for upscaling, its upscale mode).
/// </summary>
public sealed class ExperimentalOptions : IExperimentalStore
{
    /// <summary>The GPU can run the path tracer: ray tracing pipelines and ray queries on an NVIDIA GPU (the test
    /// PathTracer makes, with the engine switch taken as on).</summary>
    public Func<bool> PathTracingDevice = PathTracingDeviceOk;
    /// <summary>The GPU has ray queries (the RT shadow and AO passes' test).</summary>
    public Func<bool> RayQueryDevice = RtSunShadow.DeviceHasRayQuery;
    /// <summary>The engine's denoiser plugin as it reported at start (PathTracer.Denoiser). Asked only with the engine's
    /// path tracing switch on (<see cref="Shown"/>).</summary>
    public Func<PathTracer.DenoiserPlugin> Plugin = PluginStatus;

    static PathTracer.DenoiserPlugin PluginStatus() => PathTracer.Denoiser;

    // a method, not a lambda in the field's initializer: the lambda's compiler-made class was compiled when the
    // dialog first opened and made this store, before the probe is ever asked
    static bool PathTracingDeviceOk() =>
        PtGate.Refusal(true, () => PathTracer.DeviceOk, RenderingServer.GetVideoAdapterVendor) == null;

    public bool Get(string key) => key switch
    {
        "bg_frame_limit_on" => Settings.BgFrameLimitOn,
        "day_night" => Settings.DayNight,
        "path_tracing" => Settings.PathTracingNextStart,   // the stored value; the run keeps the one it started with
        "rt_shadows" => Settings.RtShadows,
        "rt_ao" => Settings.RtAo,
        "fsr" => FsrScaling.IsOn(Settings.Fsr),
        "pt_ray_reconstruction" => Settings.PtRayReconstruction,
        "pt_rr_upscale" => Settings.PtRrUpscale,
        "pt_effect_glow" => Settings.PtEffectGlow,
        "chat_timestamps" => Settings.ChatTimestampsEnabled,
        "chat_timestamp_seconds" => Settings.ChatTimestampSeconds,
        "chat_copy" => Settings.ChatCopy,
        "chat_log_file" => Settings.ChatLogFile,
        "screenshot_png" => Settings.ScreenshotPng,
        _ => throw new ArgumentException("no experimental option " + key),
    };

    public int GetInt(string key) => key switch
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
        _ => throw new ArgumentException("no experimental int option " + key),
    };

    void Set(string key, bool on)
    {
        switch (key)
        {
            case "bg_frame_limit_on":
                Settings.BgFrameLimitOn = on;
                RendererSettings.ApplyFrameLimit();
                break;
            case "day_night": Settings.DayNight = on; break;
            case "path_tracing": Settings.PathTracingNextStart = on; break;   // next start only (Settings.PathTracingNextStart)
            case "rt_shadows": Settings.RtShadows = on; break;
            case "rt_ao": Settings.RtAo = on; break;
            case "fsr":   // on picks Quality; a mode the settings file names (performance...) stays while the box stays checked
                if (on != FsrScaling.IsOn(Settings.Fsr)) Settings.Fsr = on ? FsrScaling.Quality : FsrScaling.Off;
                RendererSettings.ApplyFsr();   // live: the viewport reallocates at the next frame
                break;
            case "pt_ray_reconstruction": Settings.PtRayReconstruction = on; break;
            case "pt_rr_upscale": Settings.PtRrUpscale = on; break;
            case "pt_effect_glow": Settings.PtEffectGlow = on; break;
            case "chat_timestamps": Settings.ChatTimestampsEnabled = on; break;
            case "chat_timestamp_seconds": Settings.ChatTimestampSeconds = on; break;
            case "chat_copy": Settings.ChatCopy = on; break;
            case "chat_log_file": Settings.ChatLogFile = on; break;
            case "screenshot_png": Settings.ScreenshotPng = on; break;
        }
    }

    void SetInt(string key, int value)
    {
        switch (key)
        {
            case "frame_limit":
                Settings.FrameLimit = value;
                RendererSettings.ApplyFrameLimit();
                break;
            case "bg_frame_limit":
                Settings.BgFrameLimit = value;
                RendererSettings.ApplyFrameLimit();
                break;
            case "bg_volume":
                Settings.BgVolume = value;
                SoundBuses.ApplyBackgroundAudio();
                break;
            case "ui_scale":
                Settings.UiScale = value;
                UiScale.SetExtraScale(value);
                break;
            case "hud_max_aspect":
                Settings.HudMaxAspect = value;
                UiScale.SetHudMaxAspect(value);
                break;
            case "camera_fov":
                Settings.CameraFovOffset = value;
                Field.Active?.ApplyExperimentalCamera();
                break;
            case "camera_zoom_max":
                Settings.CameraZoomMax = value;
                Field.Active?.ApplyExperimentalCamera();
                break;
            case "fsr_sharpness":
                Settings.FsrSharpness = RenderFilterOptions.StepsToFsrSharpness(value);
                RendererSettings.ApplyFsr();
                break;
            case "anisotropic":
                Settings.AnisotropicLevel = value;
                RendererSettings.ApplyAnisotropic();
                break;
            case "screen_aa":
                Settings.ScreenAaMode = value;
                RendererSettings.ApplyScreenAa();
                break;
            case "view_distance":
                Settings.ViewDistance = value;
                Field.Active?.ApplyViewDistance();
                break;
        }
    }

    static bool IsChatKey(string key) => key is "chat_timestamps" or "chat_timestamp_seconds" or "chat_copy" or "chat_log_file";

    public string Lock(string key)
    {
        if (IsChatKey(key))
            return Settings.SourceOfChatOption(key) == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (Settings.ReadabilityEnv(key) != null)
        {
            return Settings.SourceOfReadability(key) switch
            {
                Settings.Source.Environment => $"Set by the environment ({Settings.ReadabilityEnv(key)}).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        switch (Settings.SourceOfRenderFlag(key))
        {
            case Settings.Source.Environment: return $"Set by the environment ({Settings.RenderFlagEnv(key)}).";
            case Settings.Source.LocalCfg: return "Set in local.cfg.";
        }
        return key switch
        {
            "path_tracing" when !PathTracingDevice() => "Needs an NVIDIA GPU with ray tracing.",
            "rt_shadows" or "rt_ao" when !RayQueryDevice() => "Needs a GPU with ray queries.",
            "fsr" or "fsr_sharpness" when PathTracer.Active => "Off while path tracing runs.",
            _ => null,
        };
    }

    public int GetChoice(string key) => key switch
    {
        "damage_text_scale" => ReadabilityOptions.DamageTextScaleToIndex(Settings.DamageTextScale),
        "colour_blind" => (int)Settings.ColourBlind,
        _ => throw new ArgumentException("no experimental choice " + key),
    };

    public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
    {
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        foreach (var (key, index) in values)
        {
            if (key == "damage_text_scale")
            {
                int step = ReadabilityOptions.DamageTextScaleFromIndex(index);
                cfg.SetValue("readability", key, ReadabilityOptions.DamageTextScaleName(step));
                Settings.DamageTextScale = step;
                GD.Print($"options: experimental {key} {ReadabilityOptions.DamageTextScaleName(step)}");
            }
            else if (key == "colour_blind")
            {
                var mode = ReadabilityOptions.ColourBlindFromIndex(index);
                cfg.SetValue("readability", key, ReadabilityOptions.ColourBlindName(mode));
                Settings.ColourBlind = mode;
                RendererSettings.ApplyColourBlind();
                GD.Print($"options: experimental {key} {ReadabilityOptions.ColourBlindName(mode)}");
            }
        }
        var err = cfg.Save(Settings.UserConfig);
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
    }

    // The engine loads the plugin only with its path tracing switch on, so with the switch off the answer is known without
    // reading the plugin: PathTracer.Denoiser (a nullable of a record struct and the engine call) would be compiled at
    // the first open of the options dialog for nothing.
    public bool Shown(string key) => key switch
    {
        "pt_ray_reconstruction" => PathTracer.EngineOn && Plugin() is { Status: PathTracer.DenoiserReady, RayReconstruction: true },
        "pt_rr_upscale" => PathTracer.EngineOn && Plugin() is { Status: PathTracer.DenoiserReady, RayReconstruction: true, Upscale: true },
        "pt_effect_glow" => PathTracer.EngineOn,
        _ => true,
    };

    public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
    {
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);   // a missing file starts empty
        bool chatChanged = false;
        foreach (var (key, on) in values)
        {
            Set(key, on);
            if (IsChatKey(key))
            {
                chatChanged = true;
                if (key is "chat_timestamps" or "chat_timestamp_seconds")
                {
                    cfg.SetValue("chat", "timestamps", ChatTimestampFormat.Name(Settings.ChatTimestamps));
                    cfg.SetValue("chat", "timestamp_seconds", Settings.ChatTimestampSeconds);
                }
                else if (key == "chat_copy") cfg.SetValue("chat", "copy", on);
                else if (key == "chat_log_file") cfg.SetValue("chat", "log_to_file", on);
            }
            else if (key == "fsr")
            {
                // fsr stores a mode, not a flag. Only a switched row is saved: switched on writes quality, switched off writes off.
                // A row that stays checked is not written, so a mode the file names (performance...) is kept.
                cfg.SetValue(Settings.SectionOfKey(key), key, on ? FsrScaling.Name(FsrScaling.Quality) : "off");
            }
            else cfg.SetValue(Settings.SectionOfKey(key), key, on);
            GD.Print($"options: experimental {key} {(on ? "on" : "off")}");
        }
        var err = cfg.Save(Settings.UserConfig);
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
        if (chatChanged) Settings.NotifyChatOptionsChanged();
    }

    public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values)
    {
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        foreach (var (key, value) in values)
        {
            string section = Settings.SectionOfKey(key);
            if (key == "frame_limit") cfg.SetValue(section, key, value <= 0 ? "off" : value.ToString());
            else if (key == "anisotropic") cfg.SetValue(section, key, RenderFilterOptions.AnisotropicConfigText(value));
            else if (key == "screen_aa") cfg.SetValue(section, key, RenderFilterOptions.ScreenAaConfigName(value));
            else if (key == "fsr_sharpness") cfg.SetValue(section, key, RenderFilterOptions.FsrSharpnessConfigText(value));
            else cfg.SetValue(section, key, value);
            SetInt(key, value);
            GD.Print($"options: experimental {key} {value}");
        }
        var err = cfg.Save(Settings.UserConfig);
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
    }
}
