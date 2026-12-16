using Godot;

namespace Ms2Godot;

/// <summary>
/// Local paths, never stored in the repo. Order: environment (MS2_DATA, MS2_NIFXML), then res://local.cfg,
/// then user://settings.cfg (section [paths], keys data and nifxml). The first-run setup screen writes user://settings.cfg.
/// When nothing names a nif.xml: the repo's external/nifxml submodule (a source checkout), then the copy the setup
/// screen downloaded to user://nifxml/nif.xml (exported builds).
/// </summary>
public static class Settings
{
    public const string UserConfig = "user://settings.cfg";
    public const string DownloadedNifXml = "user://nifxml/nif.xml";

    public static string DataDir => Get("MS2_DATA", "data");
    public static string NifXml => Get("MS2_NIFXML", "nifxml") ?? SubmoduleNifXml ?? (Godot.FileAccess.FileExists(DownloadedNifXml) ? ProjectSettings.GlobalizePath(DownloadedNifXml) : null);

    /// <summary>external/nifxml/nif.xml next to the Godot project (git submodule), or null when not checked out.</summary>
    public static string SubmoduleNifXml
    {
        get
        {
            var res = ProjectSettings.GlobalizePath("res://");
            if (string.IsNullOrEmpty(res)) return null;
            var f = System.IO.Path.GetFullPath(System.IO.Path.Combine(res, "..", "external", "nifxml", "nif.xml"));
            return System.IO.File.Exists(f) ? f : null;
        }
    }

    /// <summary>Both paths are set and usable.</summary>
    public static bool Ready => DataProblem(DataDir) == null && NifProblem(NifXml) == null;

    /// <summary>Null when the folder looks like a client Data folder, else what is missing.</summary>
    public static string DataProblem(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return "No folder chosen.";
        if (!System.IO.Directory.Exists(dir)) return "The folder does not exist.";
        if (!System.IO.File.Exists(System.IO.Path.Combine(dir, "Xml.m2d"))) return "Xml.m2d is not in this folder. Choose the client's Data folder.";
        var model = System.IO.Path.Combine(dir, "Resource", "Model");
        if (!System.IO.Directory.Exists(model) || System.IO.Directory.GetFiles(model, "*.m2d").Length == 0) return "Resource/Model has no .m2d packs.";
        return null;
    }

    public static string NifProblem(string file)
    {
        if (string.IsNullOrEmpty(file)) return "No nif.xml chosen.";
        if (!System.IO.File.Exists(file)) return "The file does not exist.";
        using var r = new System.IO.StreamReader(file);
        var head = new char[400];
        int n = r.Read(head, 0, head.Length);
        return new string(head, 0, n).Contains("<niftoolsxml") ? null : "This is not a niftools nif.xml.";
    }

    /// <summary>Writes the given paths (null keeps the current value) to user://settings.cfg.</summary>
    public static Error Save(string data, string nifxml)
    {
        var cfg = new ConfigFile();
        cfg.Load(UserConfig);
        if (data != null) cfg.SetValue("paths", "data", data);
        if (nifxml != null) cfg.SetValue("paths", "nifxml", nifxml);
        return cfg.Save(UserConfig);
    }

    /// <summary>
    /// Npc models draw their clips from a pose texture baked once per install (<see cref="NpcBakes"/>, the setup step) instead
    /// of an AnimationPlayer posing a skeleton each frame; a model the bake refuses (a billboard part) stays on the skeleton.
    /// On by default; MS2_ANIM_BAKE=0, or [render] baked_npc_animation=false in res://local.cfg or user://settings.cfg, turns
    /// it off (the env first, then those files). Read once; a set (the checks) holds for the bodies built after it.
    /// </summary>
    public static bool BakedNpcAnimation
    {
        get => bakedNpc ??= RenderFlag("baked_npc_animation", true);
        set => bakedNpc = value;
    }
    static bool? bakedNpc;

    /// <summary>
    /// Other players' bodies draw the action clips from a pose texture baked once per install per body (RemoteBakes) while
    /// they play one of them; a clip outside the bake (a skill, an emote) or a part that cannot follow the bake puts that
    /// body back on the skeleton until it is quiet again. On by default; MS2_REMOTE_BAKE=0, or [render]
    /// baked_remote_animation=false in res://local.cfg or user://settings.cfg, turns it off. Read once.
    /// </summary>
    public static bool BakedRemoteAnimation
    {
        get => bakedRemote ??= Flag("MS2_REMOTE_BAKE", "render", "baked_remote_animation", true);
        set => bakedRemote = value;
    }
    static bool? bakedRemote;

    /// <summary>
    /// The ray traced sun shadow (<see cref="RtSunShadow"/>) for the field's static casters, on a device with ray queries; the
    /// sun's shadow map keeps the moving ones. Off by default; MS2_RT_SHADOWS=1, or [render] rt_shadows=true in
    /// res://local.cfg or user://settings.cfg, turns it on. Each field reads it as it loads, so a change through the setter
    /// takes effect at the next field.
    /// </summary>
    public static bool RtShadows
    {
        get => rtShadows ??= RenderFlag("rt_shadows", false);
        set => rtShadows = value;
    }
    static bool? rtShadows;

    /// <summary>
    /// The server type whose feature levels the client runs with (<see cref="Ms2.Ui.LobbyFeatures.SetStartServerType"/>): the
    /// command line's <c>-env:&lt;type&gt;</c> as the client reads it (<see cref="Ms2.Ui.LobbyFeatures.EnvArg"/>), else
    /// [game] env in res://local.cfg or user://settings.cfg, else null (the default, Live).
    /// </summary>
    public static string ServerType =>
        Ms2.Ui.LobbyFeatures.EnvArg(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs())) ?? CfgText("game", "env");

    /// <summary>The first non-empty [section] key text in res://local.cfg, then user://settings.cfg; else null.</summary>
    static string CfgText(string section, string key)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (cfg.Load(path) != Error.Ok) continue;
            var s = (string)cfg.GetValue(section, key, "");
            if (!string.IsNullOrEmpty(s)) return s;
        }
        return null;
    }

    /// <summary>
    /// The ray traced ambient occlusion (<see cref="RtAmbientOcclusion"/>): contact darkening of the field's ambient light in
    /// corners, under props and under characters, on a device with ray queries. Off by default; MS2_RT_AO=1, or [render]
    /// rt_ao=true in res://local.cfg or user://settings.cfg, turns it on. Each field reads it as it loads.
    /// </summary>
    public static bool RtAo
    {
        get => rtAo ??= RenderFlag("rt_ao", false);
        set => rtAo = value;
    }
    static bool? rtAo;

    /// <summary>
    /// Path tracing (<see cref="PathTracer"/>): the field lit by the engine's path tracer instead of the shaders' own light
    /// (sun, sky, map lights and emissive surfaces with traced shadows and bounce light), on an NVIDIA GPU with ray tracing
    /// pipelines. Off by default; MS2_PATH_TRACING=1, or [render] path_tracing=true in res://local.cfg or user://settings.cfg,
    /// turns it on. The engine's own path tracing switch is read once as it starts (its buffers are made as ray tracing
    /// inputs from the first one on), so the game writes it into the startup file (<see cref="StartupDisplay"/>) and a
    /// change takes effect at the next start. Each field reads this as it loads.
    /// </summary>
    public static bool PathTracing
    {
        get => pathTracing ??= RenderFlag("path_tracing", false);
        set => pathTracing = value;
    }
    static bool? pathTracing;

    /// <summary>Path tracing for the next start: the options' value, which goes into the startup file and user://settings.cfg.
    /// The running game keeps <see cref="PathTracing"/> as it started (the engine switch is read once at start, and a model
    /// built after a mid-run change would light unlike the rest of the field); <see cref="PathTracing"/> until the options
    /// set it.</summary>
    public static bool PathTracingNextStart
    {
        get => pathTracingNext ?? PathTracing;
        set => pathTracingNext = value;
    }
    static bool? pathTracingNext;

    /// <summary>
    /// DLSS Ray Reconstruction as the path tracer's denoiser (<see cref="PathTracer.DenoiserFor"/>): only with the denoiser
    /// plugin the player builds and adds (the engine reports it ready) and <see cref="PathTracing"/> on. Off by default;
    /// MS2_PT_RAY_RECONSTRUCTION=1, or [render] pt_ray_reconstruction=true in res://local.cfg or user://settings.cfg, turns
    /// it on. Each field reads it as it turns the tracer on.
    /// </summary>
    public static bool PtRayReconstruction
    {
        get => ptRayReconstruction ??= RenderFlag("pt_ray_reconstruction", false);
        set => ptRayReconstruction = value;
    }
    static bool? ptRayReconstruction;

    /// <summary>
    /// With <see cref="PtRayReconstruction"/> in force: the path tracer traces at half the resolution and Ray
    /// Reconstruction upscales (the plugin must report the upscale mode). Off by default; MS2_PT_RR_UPSCALE=1, or [render]
    /// pt_rr_upscale=true in res://local.cfg or user://settings.cfg, turns it on. Each field reads it as it turns the
    /// tracer on.
    /// </summary>
    public static bool PtRrUpscale
    {
        get => ptRrUpscale ??= RenderFlag("pt_rr_upscale", false);
        set => ptRrUpscale = value;
    }
    static bool? ptRrUpscale;

    /// <summary>
    /// Effect glow lights: under the path tracer, glowing skill and attack effects light what stands around them
    /// (<see cref="Ms2.Formats.World.EffectGlow"/>). Off by default; MS2_PT_EFFECT_GLOW=1, or [render] pt_effect_glow=true
    /// in res://local.cfg or user://settings.cfg, turns it on. Each field reads it as it turns the tracer on.
    /// </summary>
    public static bool PtEffectGlow
    {
        get => ptEffectGlow ??= RenderFlag("pt_effect_glow", false);
        set => ptEffectGlow = value;
    }
    static bool? ptEffectGlow;

    /// <summary>
    /// The anisotropic filtering of the world's textures (the root viewport's level; the field shaders sample with the
    /// anisotropic filter): [render] anisotropic = 0 (off), 2, 4, 8 or 16 in res://local.cfg or user://settings.cfg, or
    /// MS2_ANISOTROPIC (a trailing x and any case are accepted: 16x, Off); 4 (the engine's own level) otherwise, and an
    /// unknown value prints one settings line and keeps 4. The Experimental options page updates it live via
    /// <see cref="RendererSettings.ApplyAnisotropic"/>.
    /// </summary>
    public static Viewport.AnisotropicFiltering Anisotropic
    {
        get => anisotropic ??= ParseAnisotropic(Text("MS2_ANISOTROPIC", "render", "anisotropic"));
        set => anisotropic = value;
    }

    /// <summary>Anisotropic tap count (0, 2, 4, 8, 16) matching <see cref="Anisotropic"/>.</summary>
    public static int AnisotropicLevel
    {
        get => Anisotropic switch
        {
            Viewport.AnisotropicFiltering.Disabled => 0,
            Viewport.AnisotropicFiltering.Anisotropy2X => 2,
            Viewport.AnisotropicFiltering.Anisotropy8X => 8,
            Viewport.AnisotropicFiltering.Anisotropy16X => 16,
            _ => 4,
        };
        set => Anisotropic = Ms2.Formats.Options.RenderFilterOptions.NormalizeAnisotropic(value) switch
        {
            0 => Viewport.AnisotropicFiltering.Disabled,
            2 => Viewport.AnisotropicFiltering.Anisotropy2X,
            8 => Viewport.AnisotropicFiltering.Anisotropy8X,
            16 => Viewport.AnisotropicFiltering.Anisotropy16X,
            _ => Viewport.AnisotropicFiltering.Anisotropy4X,
        };
    }
    static Viewport.AnisotropicFiltering ParseAnisotropic(string v) => v?.ToLowerInvariant().TrimEnd('x') switch
    {
        null or "" or "4" => Viewport.AnisotropicFiltering.Anisotropy4X,
        "0" or "1" or "off" => Viewport.AnisotropicFiltering.Disabled,
        "2" => Viewport.AnisotropicFiltering.Anisotropy2X,
        "8" => Viewport.AnisotropicFiltering.Anisotropy8X,
        "16" => Viewport.AnisotropicFiltering.Anisotropy16X,
        _ => Unknown("anisotropic", v, "0 (off), 2, 4, 8 or 16", Viewport.AnisotropicFiltering.Anisotropy4X),
    };
    static Viewport.AnisotropicFiltering? anisotropic;

    /// <summary>
    /// A screen-space antialiasing pass over the world's 3D image, beside the options' multisampling: [render] screen_aa =
    /// smaa (sharp edges, the textures keep their detail), fxaa (softer, blurs texture detail too) or off, in
    /// res://local.cfg or user://settings.cfg, or MS2_SCREEN_AA, in any case; off otherwise (an unknown value prints one
    /// settings line). The 2D layers (the HUD, names, damage numbers) are drawn after it and keep their pixels.
    /// The Experimental options page updates it live via <see cref="RendererSettings.ApplyScreenAa"/>.
    /// </summary>
    public static Viewport.ScreenSpaceAAEnum ScreenAa
    {
        get => screenAa ??= ParseScreenAa(Text("MS2_SCREEN_AA", "render", "screen_aa"));
        set => screenAa = value;
    }

    /// <summary>Screen-space AA mode index (0 off, 1 smaa, 2 fxaa) matching <see cref="ScreenAa"/>.</summary>
    public static int ScreenAaMode
    {
        get => ScreenAa switch
        {
            Viewport.ScreenSpaceAAEnum.Smaa => Ms2.Formats.Options.RenderFilterOptions.ScreenAaSmaa,
            Viewport.ScreenSpaceAAEnum.Fxaa => Ms2.Formats.Options.RenderFilterOptions.ScreenAaFxaa,
            _ => Ms2.Formats.Options.RenderFilterOptions.ScreenAaOff,
        };
        set => ScreenAa = Ms2.Formats.Options.RenderFilterOptions.NormalizeScreenAa(value) switch
        {
            Ms2.Formats.Options.RenderFilterOptions.ScreenAaSmaa => Viewport.ScreenSpaceAAEnum.Smaa,
            Ms2.Formats.Options.RenderFilterOptions.ScreenAaFxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled,
        };
    }
    static Viewport.ScreenSpaceAAEnum ParseScreenAa(string v) => v?.ToLowerInvariant() switch
    {
        null or "" or "off" or "none" => Viewport.ScreenSpaceAAEnum.Disabled,
        "smaa" => Viewport.ScreenSpaceAAEnum.Smaa,
        "fxaa" => Viewport.ScreenSpaceAAEnum.Fxaa,
        _ => Unknown("screen_aa", v, "smaa, fxaa or off", Viewport.ScreenSpaceAAEnum.Disabled),
    };

    /// <summary>
    /// FSR 1 resolution scaling (<see cref="Ms2.Formats.Options.FsrScaling"/>): the 3D world is drawn at this fraction of the
    /// window size and upscaled by the engine's FSR 1; the HUD, names and damage numbers stay at window size. [render] fsr =
    /// off | quality (1/1.5) | balanced (1/1.7) | performance (1/2) | ultra (1/3), or a scale from 0.25 to under 1, in
    /// res://local.cfg or user://settings.cfg, or MS2_FSR, in any case. 1 (off) otherwise; an unknown value prints one
    /// settings line. Read once at startup; the Experimental options page sets it, and <see cref="RendererSettings.ApplyFsr"/>
    /// puts it on the viewport. Path tracing ignores it.
    /// </summary>
    public static float Fsr
    {
        get => fsr ??= ParseFsr(Text("MS2_FSR", "render", "fsr"));
        set => fsr = value;
    }
    internal static float ParseFsr(string v)
    {
        var s = Ms2.Formats.Options.FsrScaling.Parse(v, out var known);
        return known ? s : Unknown("fsr", v, "off, quality, balanced, performance, ultra or a scale from 0.25 to under 1", "off", s);
    }
    static float? fsr;

    /// <summary>The FSR 1 sharpening, 0 (sharpest) to 2 (the engine's scale; halves with every whole number): [render]
    /// fsr_sharpness or MS2_FSR_SHARPNESS; 0.2 (AMD's default) otherwise, and an unknown value prints one settings line.</summary>
    public static float FsrSharpness
    {
        get => fsrSharpness ??= ParseFsrSharpness(Text("MS2_FSR_SHARPNESS", "render", "fsr_sharpness"));
        set => fsrSharpness = System.Math.Clamp(value, 0f, Ms2.Formats.Options.FsrScaling.MaxSharpness);
    }
    internal static float ParseFsrSharpness(string v)
    {
        var s = Ms2.Formats.Options.FsrScaling.ParseSharpness(v, out var known);
        return known ? s : Unknown("fsr_sharpness", v, "0 to 2", s, s);
    }
    static float? fsrSharpness;

    /// <summary>The last settings line <see cref="Unknown{T}"/> printed (for the checks).</summary>
    internal static string LastUnknownLine { get; private set; }

    /// <summary>A [render] value none of the choices name: says so once (the property is read once) and uses the default.</summary>
    static T Unknown<T>(string key, string value, string allowed, T otherwise) => Unknown(key, value, allowed, otherwise, otherwise);

    static T Unknown<T, S>(string key, string value, string allowed, S shown, T otherwise)
    {
        LastUnknownLine = $"settings: [render] {key} '{value}' is not {allowed}; using {shown}";
        GD.Print(LastUnknownLine);
        return otherwise;
    }
    static Viewport.ScreenSpaceAAEnum? screenAa;

    /// <summary>The environment variable when set, else the first non-empty [section] key text in the config files.</summary>
    static string Text(string env, string section, string key)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        return !string.IsNullOrEmpty(v) ? v.Trim() : CfgText(section, key)?.Trim();
    }

    /// <summary>
    /// Lossless PNG screenshots beside retail's JPEG (TakeScreenshotJpg @0x141850100, textureutil.cpp:1025-1068): off by
    /// default (JPEG as in the original client); MS2_SCREENSHOT_PNG=1, or [render] screenshot_png=true in res://local.cfg
    /// or user://settings.cfg, writes lossless PNG instead. Applies at once.
    /// </summary>
    public static bool ScreenshotPng
    {
        get => screenshotPng ??= RenderFlag("screenshot_png", false);
        set => screenshotPng = value;
    }
    static bool? screenshotPng;

    /// <summary>
    /// Maximum distance (MS2 units / cm) the client-side Photo Mode free camera may travel from the own character:
    /// [photo_mode] radius in res://local.cfg or user://settings.cfg (clamped to 100..1450, default 1450 = retail
    /// standard 1100 + 200 max zoom + 150 cm margin, further tightened on fields with closer normal camera distance;
    /// non-finite values fall back to 1450).
    /// </summary>
    public static float PhotoModeRadius
    {
        get => photoModeRadius ??= Ms2.Formats.World.ToolCameraMode.ParsePhotoModeRadius(CfgText("photo_mode", "radius"));
        set => photoModeRadius = Ms2.Formats.World.ToolCameraMode.ClampPhotoModeRadius(value);
    }
    static float? photoModeRadius;

    /// <summary>Reads saved client-only Photo Mode key bindings from [photo_mode] in user://settings.cfg.
    /// Returns true when the section has saved bindings (including explicit 0 = unbound).</summary>
    public static bool ReadPhotoModeKeys(out int primary, out int secondary)
    {
        primary = 0; secondary = 0;
        var cfg = new ConfigFile();
        if (cfg.Load(UserConfig) != Error.Ok || !cfg.HasSectionKey("photo_mode", "key_primary")) return false;
        primary = cfg.GetValue("photo_mode", "key_primary", 0).AsInt32();
        secondary = cfg.GetValue("photo_mode", "key_secondary", 0).AsInt32();
        return true;
    }

    /// <summary>Saves client-only Photo Mode key bindings to [photo_mode] in user://settings.cfg (never sent to the server).</summary>
    public static void SavePhotoModeKeys(int primary, int secondary)
    {
        var cfg = new ConfigFile();
        cfg.Load(UserConfig);
        cfg.SetValue("photo_mode", "key_primary", primary);
        cfg.SetValue("photo_mode", "key_secondary", secondary);
        var err = cfg.Save(UserConfig);
        if (err != Error.Ok) GD.PushWarning($"options: {UserConfig} photo_mode keys not saved ({err})");
    }

    /// <summary>
    /// The day and night cycle (Field.DayNight): on an outdoor town or field the lights, fog, sky and sun direction follow
    /// the UTC time of day over a 2 hour cycle, and the lamps rise at night. Off by default (the fields keep their own
    /// light); MS2_DAY_NIGHT=1, or [render] day_night=true in res://local.cfg or user://settings.cfg, turns it on. Each field
    /// reads it as it loads.
    /// </summary>
    public static bool DayNight
    {
        get => dayNight ??= RenderFlag("day_night", false);
        set => dayNight = value;
    }
    static bool? dayNight;

    /// <summary>
    /// How many of the raster's night lamps cast a real shadow (LampShadows, Ms2.Formats.World.LampShadowSlots): the ones that
    /// light the own character most, 0..<see cref="MaxLampShadows"/>, 0 none. [render] lamp_shadows in res://local.cfg or
    /// user://settings.cfg, MS2_LAMP_SHADOWS overrides. Each field reads it as it loads.
    /// </summary>
    public static int LampShadows
    {
        get => lampShadows ??= int.TryParse(Text("MS2_LAMP_SHADOWS", "render", "lamp_shadows"), out int n)
            ? System.Math.Clamp(n, 0, MaxLampShadows) : DefaultLampShadows;
        set => lampShadows = System.Math.Clamp(value, 0, MaxLampShadows);
    }
    static int? lampShadows;
    public const int MaxLampShadows = 8, DefaultLampShadows = 6;

    /// <summary>
    /// How bright the day and night cycle's night is, 0..100 (Ms2.Formats.World.DayNight.Look): 0 uses the night colours
    /// from before the option (darker), 50 the default, 100 the brightest that still reads as night. [render] night_brightness in
    /// res://local.cfg or user://settings.cfg, MS2_NIGHT_BRIGHTNESS overrides; setting it here changes the running field at
    /// its next day and night step, <see cref="SaveNightBrightness"/> keeps it.
    /// </summary>
    public static int NightBrightness
    {
        get => nightBrightness ??= Ms2.Formats.World.DayNight.ParseBrightness(Text("MS2_NIGHT_BRIGHTNESS", "render", "night_brightness"));
        set => nightBrightness = System.Math.Clamp(value, Ms2.Formats.World.DayNight.DarkestNight, Ms2.Formats.World.DayNight.BrightestNight);
    }
    static int? nightBrightness;

    /// <summary>Sets <see cref="NightBrightness"/> and writes it to user://settings.cfg with the other options.</summary>
    public static Error SaveNightBrightness(int brightness)
    {
        NightBrightness = brightness;
        var cfg = new ConfigFile();
        cfg.Load(UserConfig);
        cfg.SetValue("render", "night_brightness", NightBrightness);
        return cfg.Save(UserConfig);
    }

    /// <summary>
    /// Optional damage text scale percentage override from the Experimental readability section: 0 (default) uses the
    /// Interface tab's DamageTextScaleStep; 50..200 overrides it live (125/150/175/200 in the dropdown).
    /// [readability] damage_text_scale in res://local.cfg or user://settings.cfg, MS2_DAMAGE_TEXT_SCALE overrides.
    /// </summary>
    public static int DamageTextScale
    {
        get => damageTextScale ??= ParseDamageTextScale(Text("MS2_DAMAGE_TEXT_SCALE", "readability", "damage_text_scale"));
        set => damageTextScale = value <= 0 ? 0 : System.Math.Clamp(value, Ms2.Formats.Options.GameOption.Interface.MinDamageTextScaleStep, Ms2.Formats.Options.GameOption.Interface.MaxDamageTextScaleStep);
    }
    static int? damageTextScale;
    internal static int ParseDamageTextScale(string v)
    {
        int s = Ms2.Formats.Options.ReadabilityOptions.ParseDamageTextScale(v, out var known);
        return known ? s : Unknown("damage_text_scale", v, "default or 50..200", "default", s);
    }

    /// <summary>
    /// Colour-blind preset for damage numbers (by grade) and enemy danger markers (RegionSkills telegraphs and enemy-owned
    /// cast effects, OwnerKind 5/6). Off by default (original look). [readability] colour_blind in res://local.cfg or
    /// user://settings.cfg, MS2_COLOUR_BLIND overrides; live through <see cref="RendererSettings.ApplyColourBlind"/>.
    /// </summary>
    public static Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode ColourBlind
    {
        get => colourBlind ??= ParseColourBlind(Text("MS2_COLOUR_BLIND", "readability", "colour_blind"));
        set => colourBlind = value;
    }
    static Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode? colourBlind;
    internal static Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode ParseColourBlind(string v)
    {
        var m = Ms2.Formats.Options.ReadabilityOptions.ParseColourBlind(v, out var known);
        return known ? m : Unknown("colour_blind", v, "off, protanopia, deuteranopia, tritanopia or high_contrast", "off", m);
    }

    /// <summary>Raised when <see cref="RendererSettings.ApplyColourBlind"/> updates the active colour-blind preset live.</summary>
    public static event System.Action<Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode> ColourBlindChanged;
    internal static void NotifyColourBlindChanged() => ColourBlindChanged?.Invoke(ColourBlind);

    /// <summary>The environment variable that overrides the [readability] option <paramref name="key"/>, or null.</summary>
    public static string ReadabilityEnv(string key) => key switch
    {
        "damage_text_scale" => "MS2_DAMAGE_TEXT_SCALE",
        "colour_blind" => "MS2_COLOUR_BLIND",
        _ => null,
    };

    /// <summary>The <see cref="Source"/> of a [readability] key: Environment, LocalCfg, else Player.</summary>
    public static Source SourceOfReadability(string key)
    {
        var env = ReadabilityEnv(key) ?? throw new System.ArgumentException("no [readability] key " + key);
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("readability", key) ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Foreground frame rate cap in FPS (Engine.MaxFps; 0 = unlimited/off, else 10..1000). [render] frame_limit in
    /// res://local.cfg or user://settings.cfg, MS2_FRAME_LIMIT overrides. Default 0 (today's unlimited behaviour).
    /// </summary>
    public static int FrameLimit
    {
        get => frameLimit ??= ParseFrameLimit(Text("MS2_FRAME_LIMIT", "render", "frame_limit"));
        set => frameLimit = Ms2.Formats.Options.FrameLimiter.ClampForeground(value);
    }
    static int ParseFrameLimit(string v)
    {
        int fps = Ms2.Formats.Options.FrameLimiter.ParseForeground(v, out bool known);
        return known ? fps : Unknown("frame_limit", v, "off or 10..1000", "off", fps);
    }
    static int? frameLimit;

    /// <summary>
    /// Whether to cap the frame rate when the window is unfocused or minimized. Off by default (today's behaviour);
    /// [render] bg_frame_limit_on=true or MS2_BG_FRAME_LIMIT_ON=1 turns it on.
    /// </summary>
    public static bool BgFrameLimitOn
    {
        get => bgFrameLimitOn ??= RenderFlag("bg_frame_limit_on", false);
        set => bgFrameLimitOn = value;
    }
    static bool? bgFrameLimitOn;

    /// <summary>
    /// Frame rate cap while unfocused or minimized (10..1000, default 30 FPS) when <see cref="BgFrameLimitOn"/> is on.
    /// [render] bg_frame_limit in res://local.cfg or user://settings.cfg, MS2_BG_FRAME_LIMIT overrides.
    /// </summary>
    public static int BgFrameLimit
    {
        get => bgFrameLimit ??= ParseBgFrameLimit(Text("MS2_BG_FRAME_LIMIT", "render", "bg_frame_limit"));
        set => bgFrameLimit = Ms2.Formats.Options.FrameLimiter.ClampBackground(value);
    }
    static int ParseBgFrameLimit(string v)
    {
        int fps = Ms2.Formats.Options.FrameLimiter.ParseBackground(v, out bool known);
        return known ? fps : Unknown("bg_frame_limit", v, "10..1000", Ms2.Formats.Options.FrameLimiter.DefaultBgFps, fps);
    }
    static int? bgFrameLimit;

    /// <summary>
    /// Optional background audio volume percentage (0..100) when unfocused or minimized while PlayAll is on. Default 100
    /// (today's behaviour); [render] bg_volume or MS2_BG_VOLUME overrides.
    /// </summary>
    public static int BgVolume
    {
        get => bgVolume ??= ParseBgVolume(Text("MS2_BG_VOLUME", "render", "bg_volume"));
        set => bgVolume = Ms2.Formats.Options.FrameLimiter.ClampBackgroundVolume(value);
    }
    static int ParseBgVolume(string v)
    {
        int pct = Ms2.Formats.Options.FrameLimiter.ParseBackgroundVolume(v, out bool known);
        return known ? pct : Unknown("bg_volume", v, "0..100", Ms2.Formats.Options.FrameLimiter.DefaultBgVolume, pct);
    }
    static int? bgVolume;

    /// <summary>
    /// Experimental UI scale multiplier in percent (100..200; default 100 = today's behaviour) for 1440p/4K screens,
    /// rendering crisp AS3 vector shapes and fonts at native window pixels without bitmap stretching.
    /// [render] ui_scale in res://local.cfg or user://settings.cfg, MS2_UI_SCALE overrides.
    /// </summary>
    public static int UiScale
    {
        get => uiScale ??= ParseUiScale(Text("MS2_UI_SCALE", "render", "ui_scale"));
        set => uiScale = Ms2.Formats.Options.GameOption.Interface.ClampExperimentalScale(value);
    }
    static int ParseUiScale(string v)
    {
        int pct = Ms2.Formats.Options.GameOption.Interface.ParseExperimentalScale(v, out bool known);
        return known ? pct : Unknown("ui_scale", v, "100..200", Ms2.Formats.Options.GameOption.Interface.DefaultExperimentalScale, pct);
    }
    static int? uiScale;

    /// <summary>
    /// Experimental field camera FOV offset in degrees (-15..+45; default 0 = original field FOV).
    /// [game] camera_fov in res://local.cfg or user://settings.cfg, MS2_CAMERA_FOV overrides.
    /// </summary>
    public static int CameraFovOffset
    {
        get => cameraFovOffset ??= ParseCameraFovOffset(Text("MS2_CAMERA_FOV", "game", "camera_fov"));
        set => cameraFovOffset = Ms2.Formats.Options.CameraOptions.ClampExtraFovDeg(value);
    }
    static int ParseCameraFovOffset(string v)
    {
        int deg = Ms2.Formats.Options.CameraOptions.ParseExtraFovDeg(v, out bool known);
        return known ? deg : Unknown("camera_fov", v, "-15..45", Ms2.Formats.Options.CameraOptions.DefaultExtraFovDeg, deg);
    }
    static int? cameraFovOffset;

    /// <summary>
    /// Experimental follow/home camera max zoom-out multiplier in percent (100..250; default 100 = original range).
    /// [game] camera_zoom_max in res://local.cfg or user://settings.cfg, MS2_CAMERA_ZOOM_MAX overrides.
    /// </summary>
    public static int CameraZoomMax
    {
        get => cameraZoomMax ??= ParseCameraZoomMax(Text("MS2_CAMERA_ZOOM_MAX", "game", "camera_zoom_max"));
        set => cameraZoomMax = Ms2.Formats.Options.CameraOptions.ClampZoomMaxPercent(value);
    }
    static int ParseCameraZoomMax(string v)
    {
        int pct = Ms2.Formats.Options.CameraOptions.ParseZoomMaxPercent(v, out bool known);
        return known ? pct : Unknown("camera_zoom_max", v, "100..250", Ms2.Formats.Options.CameraOptions.DefaultZoomMaxPercent, pct);
    }
    static int? cameraZoomMax;

    /// <summary>
    /// Ultrawide HUD horizontal safe-zone aspect cap (0 = full width default, 21 = 21:9, 16 = 16:9).
    /// [game] hud_max_aspect in res://local.cfg or user://settings.cfg, MS2_HUD_MAX_ASPECT overrides.
    /// </summary>
    public static int HudMaxAspect
    {
        get => hudMaxAspect ??= ParseHudMaxAspect(Text("MS2_HUD_MAX_ASPECT", "game", "hud_max_aspect"));
        set => hudMaxAspect = value is 16 or 21 ? value : 0;
    }
    static int ParseHudMaxAspect(string v)
    {
        int asp = Ms2.Formats.Options.CameraOptions.ParseHudMaxAspect(v, out bool known);
        return known ? asp : Unknown("hud_max_aspect", v, "0 (full), 21 (21:9) or 16 (16:9)", 0, asp);
    }
    static int? hudMaxAspect;

    /// <summary>
    /// View distance multiplier in percent for effects, name tags, HP bars, and sun shadows
    /// (100 = original client default, 150..500 = extended, 0 = Max/Unlimited).
    /// [render] view_distance in res://local.cfg or user://settings.cfg, MS2_VIEW_DISTANCE overrides.
    /// </summary>
    public static int ViewDistance
    {
        get => viewDistance ??= ParseViewDistance(Text("MS2_VIEW_DISTANCE", "render", "view_distance"));
        set => viewDistance = Ms2.Formats.Options.ViewDistanceOptions.Clamp(value);
    }
    static int ParseViewDistance(string v)
    {
        int pct = Ms2.Formats.Options.ViewDistanceOptions.Parse(v, out bool known);
        return known ? pct : Unknown("view_distance", v, "100..500 or max", Ms2.Formats.Options.ViewDistanceOptions.DefaultPercent, pct);
    }
    static int? viewDistance;

    /// <summary>The environment variable that overrides the [render]/[game] option <paramref name="key"/> (the flags' getters read
    /// it through <see cref="RenderFlag"/>); null when <paramref name="key"/> is not one (fsr is a value, not a flag, but is locked the same way).</summary>
    public static string RenderFlagEnv(string key) => key switch
    {
        "day_night" => "MS2_DAY_NIGHT",
        "path_tracing" => "MS2_PATH_TRACING",
        "rt_shadows" => "MS2_RT_SHADOWS",
        "rt_ao" => "MS2_RT_AO",
        "fsr" => "MS2_FSR",
        "fsr_sharpness" => "MS2_FSR_SHARPNESS",
        "anisotropic" => "MS2_ANISOTROPIC",
        "screen_aa" => "MS2_SCREEN_AA",
        "pt_ray_reconstruction" => "MS2_PT_RAY_RECONSTRUCTION",
        "pt_rr_upscale" => "MS2_PT_RR_UPSCALE",
        "pt_effect_glow" => "MS2_PT_EFFECT_GLOW",
        "screenshot_png" => "MS2_SCREENSHOT_PNG",
        "baked_npc_animation" => "MS2_ANIM_BAKE",
        "frame_limit" => "MS2_FRAME_LIMIT",
        "bg_frame_limit_on" => "MS2_BG_FRAME_LIMIT_ON",
        "bg_frame_limit" => "MS2_BG_FRAME_LIMIT",
        "bg_volume" => "MS2_BG_VOLUME",
        "ui_scale" => "MS2_UI_SCALE",
        "camera_fov" => "MS2_CAMERA_FOV",
        "camera_zoom_max" => "MS2_CAMERA_ZOOM_MAX",
        "hud_max_aspect" => "MS2_HUD_MAX_ASPECT",
        "view_distance" => "MS2_VIEW_DISTANCE",
        _ => null,
    };

    /// <summary>The settings file section ([render] or [game]) that stores <paramref name="key"/>.</summary>
    public static string SectionOfKey(string key) => key switch
    {
        "camera_fov" or "camera_zoom_max" or "hud_max_aspect" => "game",
        _ => "render",
    };

    /// <summary>Where a [render] flag's value in force comes from: the environment variable, then res://local.cfg, then
    /// the player's own (user://settings.cfg or the default), in the order <see cref="Flag"/> reads them.</summary>
    public enum Source { Player, Environment, LocalCfg }

    /// <summary>The <see cref="Source"/> of the settings key <paramref name="key"/>: Environment when its variable is set,
    /// LocalCfg when res://local.cfg has the key, else Player, so the player's value is the one in force only for
    /// Player.</summary>
    public static Source SourceOfRenderFlag(string key)
    {
        var env = RenderFlagEnv(key) ?? throw new System.ArgumentException("no [render] flag " + key);
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey(SectionOfKey(key), key) ? Source.LocalCfg : Source.Player;
    }

    static bool RenderFlag(string key, bool otherwise) =>
        Flag(RenderFlagEnv(key) ?? throw new System.ArgumentException("no [render] flag " + key), "render", key, otherwise);

    static bool Flag(string env, string section, string key, bool otherwise)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        if (!string.IsNullOrEmpty(v)) return v == "1" || v.Equals("true", System.StringComparison.OrdinalIgnoreCase);
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (cfg.Load(path) != Error.Ok || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return otherwise;
    }

    static string Get(string env, string key)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        return !string.IsNullOrEmpty(v) ? v : CfgText("paths", key);
    }

    // ---- [chat] quality-of-life options (off by default, matching the original client) ------------------------------

    /// <summary>Raised when a [chat] option is saved in Experimental options so open chat windows apply it live.</summary>
    public static event System.Action ChatOptionsChanged;
    internal static void NotifyChatOptionsChanged() => ChatOptionsChanged?.Invoke();

    /// <summary>Whether local timestamps are shown before chat and system lines ([chat] timestamps in local.cfg or
    /// user://settings.cfg: "off", "hh:mm", or "hh:mm:ss"; off by default).</summary>
    public static bool ChatTimestampsEnabled
    {
        get { EnsureChatTimestamps(); return chatTimestampsEnabled.Value; }
        set { EnsureChatTimestamps(); chatTimestampsEnabled = value; }
    }

    /// <summary>When <see cref="ChatTimestampsEnabled"/> is on, show [HH:MM:SS] instead of [HH:MM]
    /// ([chat] timestamp_seconds=true or [chat] timestamps="hh:mm:ss"; off by default).</summary>
    public static bool ChatTimestampSeconds
    {
        get { EnsureChatTimestamps(); return chatTimestampSeconds.Value; }
        set { EnsureChatTimestamps(); chatTimestampSeconds = value; }
    }

    /// <summary>Effective chat timestamp mode from <see cref="ChatTimestampsEnabled"/> and <see cref="ChatTimestampSeconds"/>.</summary>
    public static Ms2.Formats.Options.ChatTimestampMode ChatTimestamps =>
        !ChatTimestampsEnabled ? Ms2.Formats.Options.ChatTimestampMode.Off
        : ChatTimestampSeconds ? Ms2.Formats.Options.ChatTimestampMode.HourMinuteSecond
        : Ms2.Formats.Options.ChatTimestampMode.HourMinute;

    static bool? chatTimestampsEnabled, chatTimestampSeconds, chatCopy, chatLogFile;

    /// <summary>Whether right-clicking a chat line or player name offers a Copy entry ([chat] copy; off by default).</summary>
    public static bool ChatCopy
    {
        get => chatCopy ??= CfgBool("chat", "copy", false);
        set => chatCopy = value;
    }

    /// <summary>Whether shown chat lines are logged as plain text under user://chatlogs/ ([chat] log_to_file; off by default).</summary>
    public static bool ChatLogFile
    {
        get => chatLogFile ??= CfgBool("chat", "log_to_file", false);
        set => chatLogFile = value;
    }

    static void EnsureChatTimestamps()
    {
        if (chatTimestampsEnabled.HasValue && chatTimestampSeconds.HasValue) return;
        ReadChatTimestampCfg("res://local.cfg", out string localTs, out bool? localSec);
        ReadChatTimestampCfg(UserConfig, out string userTs, out bool? userSec);
        Ms2.Formats.Options.ChatTimestampFormat.Resolve(localTs, localSec, userTs, userSec, out bool on, out bool sec);
        chatTimestampsEnabled ??= on;
        chatTimestampSeconds ??= sec;
    }

    static void ReadChatTimestampCfg(string path, out string timestamps, out bool? seconds)
    {
        timestamps = null;
        seconds = null;
        var cfg = new ConfigFile();
        if (cfg.Load(path) != Error.Ok) return;
        if (cfg.HasSectionKey("chat", "timestamps"))
            timestamps = cfg.GetValue("chat", "timestamps").AsString();
        if (cfg.HasSectionKey("chat", "timestamp_seconds"))
            seconds = cfg.GetValue("chat", "timestamp_seconds").AsBool();
    }

    /// <summary>Clears cached [chat] values so the next read reloads from user://settings.cfg (used by reload checks).</summary>
    internal static void ReloadChatOptions()
    {
        chatTimestampsEnabled = null;
        chatTimestampSeconds = null;
        chatCopy = null;
        chatLogFile = null;
    }

    /// <summary>Where a [chat] option comes from: LocalCfg when res://local.cfg sets it, else Player.</summary>
    public static Source SourceOfChatOption(string key)
    {
        var local = new ConfigFile();
        if (local.Load("res://local.cfg") != Error.Ok) return Source.Player;
        return key switch
        {
            "chat_timestamps" => local.HasSectionKey("chat", "timestamps") ? Source.LocalCfg : Source.Player,
            "chat_timestamp_seconds" => local.HasSectionKey("chat", "timestamps") || local.HasSectionKey("chat", "timestamp_seconds")
                ? Source.LocalCfg : Source.Player,
            "chat_copy" => local.HasSectionKey("chat", "copy") ? Source.LocalCfg : Source.Player,
            "chat_log_file" => local.HasSectionKey("chat", "log_to_file") ? Source.LocalCfg : Source.Player,
            _ => throw new System.ArgumentException("no [chat] option " + key),
        };
    }

    static bool CfgBool(string section, string key, bool otherwise)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (cfg.Load(path) != Error.Ok || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return otherwise;
    }
}
