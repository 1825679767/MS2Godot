using Godot;

namespace Ms2Godot;

/// <summary>
/// DataDir order: MS2_DATA, Data beside the Windows executable, res://local.cfg, user://settings.cfg, Android default.
/// NifXml order: environment (MS2_NIFXML), res://local.cfg, valid external/nifxml submodule (editor/source checkout),
/// valid shipped nifxml/nif.xml next to the executable (release builds), valid user://settings.cfg path, then valid
/// legacy downloaded user://nifxml/nif.xml. Cached once resolved and invalidated by <see cref="Save"/>.
/// </summary>
public static class Settings
{
    public const string UserConfig = "user://settings.cfg";
    public const string DownloadedNifXml = "user://nifxml/nif.xml";

    /// <summary>Each Windows release carries its own server list, independent of the launcher's working directory.</summary>
    public static string ServerListPath
    {
        get
        {
            const string file = Ms2.Ui.Launch.ServerList.DefaultFileName;
            if (OperatingSystem.IsWindows() && !OS.HasFeature("editor")
                && System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) is { Length: > 0 } dir)
                return System.IO.Path.Combine(dir, file);
            return ProjectSettings.GlobalizePath("user://" + file);
        }
    }

    /// <summary>The game files this run plays with: a server's own folder (<see cref="RunFiles"/>), else the common one.</summary>
    public static string DataDir => RunFiles.Folder ?? CommonDataDir;
    /// <summary>The game files of every start and of every server without its own.</summary>
    public static string CommonDataDir =>
        System.Environment.GetEnvironmentVariable("MS2_DATA") is { Length: > 0 } path ? path :
        InstalledData.Value ?? CfgText("paths", "data") ?? AndroidDefault("Data");

    // A portable copy must not inherit another install's saved path. Check once
    // per process, independently of the working directory set by the launcher.
    static readonly Lazy<string> InstalledData = new(InstallDataDir);
    static string InstallDataDir()
    {
        if (!OperatingSystem.IsWindows() || OS.HasFeature("editor")) return null;
        try
        {
            var dir = System.IO.Path.GetDirectoryName(OS.GetExecutablePath());
            if (string.IsNullOrEmpty(dir)) return null;
            var data = System.IO.Path.Combine(dir, "Data");
            return DataProblem(data) == null ? data.Replace('\\', '/') : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or System.IO.IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
    public static string NifXml => nifXml ??= ResolveNifXml();

    static string nifXml;
    static int nifXmlLoads;

    /// <summary>Number of times <see cref="ResolveNifXml"/> ran (for caching checks).</summary>
    internal static int NifXmlLoads => nifXmlLoads;

    /// <summary>Clears the cached <see cref="NifXml"/> path so the next read re-evaluates sources.</summary>
    internal static void InvalidateNifXml() => nifXml = null;

    static string ResolveNifXml()
    {
        nifXmlLoads++;
        return Ms2.Formats.Options.NifXmlLookup.Resolve(
            () => System.Environment.GetEnvironmentVariable("MS2_NIFXML"),
            () => CfgFileText("res://local.cfg", "paths", "nifxml"),
            () => CfgFileText(UserConfig, "paths", "nifxml"),
            NifProjectDir,
            NifExecutableDir,
            NifDownloadedPath).Path;
    }

    /// <summary>Valid external/nifxml/nif.xml next to the Godot project (git submodule), or null when absent/invalid.</summary>
    public static string SubmoduleNifXml => Ms2.Formats.Options.NifXmlLookup.SubmodulePath(NifProjectDir());

    /// <summary>Valid nifxml/nif.xml shipped next to the game executable (release packages), or null when absent/invalid.</summary>
    public static string ShippedNifXml => Ms2.Formats.Options.NifXmlLookup.ShippedPath(NifExecutableDir());

    /// <summary>The valid submodule or shipped nif.xml when either exists, else null.</summary>
    public static string BundledNifXml => SubmoduleNifXml ?? ShippedNifXml;

#if MS2_TESTHOOKS
    internal static bool UseTestNifPaths;
    internal static string TestProjectDir, TestExecutableDir, TestDownloadedNifXml;
#endif

    static string NifProjectDir()
    {
#if MS2_TESTHOOKS
        if (UseTestNifPaths) return TestProjectDir;
#endif
        if (!OS.HasFeature("editor")) return null;
        var res = ProjectSettings.GlobalizePath("res://");
        return !string.IsNullOrEmpty(res) && System.IO.Path.IsPathRooted(res) ? res : null;
    }

    static string NifExecutableDir()
    {
#if MS2_TESTHOOKS
        if (UseTestNifPaths) return TestExecutableDir;
#endif
        if (OS.HasFeature("editor")) return null;
        // Android runs from the APK (no folder beside it): nifxml/nif.xml is looked for in the app's files folder
        if (OperatingSystem.IsAndroid()) return AndroidFilesDir();
        var exe = OS.GetExecutablePath();
        return string.IsNullOrEmpty(exe) ? null : System.IO.Path.GetDirectoryName(exe);
    }

    /// <summary>
    /// Android: no environment, no local.cfg and no folder picker before the first start, so the game data (BYO, never in
    /// the APK) is looked for in the app's own folder on the shared storage, /storage/emulated/0/Android/data/&lt;package&gt;/files
    /// (Context.getExternalFilesDir; no storage permission needed, and `adb push` can fill it): Data/ there, and
    /// nifxml/nif.xml as a release ships it. A path in user://settings.cfg still comes first. Null on every other system.
    /// </summary>
    static string AndroidFilesDir()
    {
        if (!OperatingSystem.IsAndroid()) return null;
        // read once: DataDir is read all over the game, from worker threads too ("" = no folder)
        var dir = androidFilesDir ??= ReadAndroidFilesDir() ?? "";
        return dir.Length == 0 ? null : dir;
    }

    static string androidFilesDir;

    static string ReadAndroidFilesDir()
    {
        // getExternalFilesDir(DIRECTORY_DOCUMENTS) is files/Documents (made when missing); its parent is the files folder
        var docs = OS.GetSystemDir(OS.SystemDir.Documents, sharedStorage: false);
        return string.IsNullOrEmpty(docs) ? null : System.IO.Path.GetDirectoryName(docs.TrimEnd('/'));
    }

    static string AndroidDefault(string name) => AndroidFilesDir() is { } dir ? System.IO.Path.Combine(dir, name) : null;

    static string NifDownloadedPath()
    {
#if MS2_TESTHOOKS
        if (UseTestNifPaths) return TestDownloadedNifXml;
#endif
        return ProjectSettings.GlobalizePath(DownloadedNifXml);
    }

    /// <summary>Both paths are set and usable.</summary>
    public static bool Ready => DataProblem(DataDir) == null && NifProblem(NifXml) == null;

    /// <summary>Null when the folder looks like a client Data folder, else what is missing.</summary>
    public static string DataProblem(string dir) => Ms2.Ui.Launch.GameFolder.Problem(dir) is { } key ? Ms2.Ui.Launch.LaunchText.Of(key) : null;

    /// <summary>The choice of a client's Data folder, for the setup screen and for a server's own files: the platform's own dialog where it
    /// has one, Godot's otherwise. Android's gives no path a file can be opened by, so Godot's shows the app's own folder there.</summary>
    internal static FileDialog DataFolderDialog()
    {
        var d = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Title = "Client Data folder" };
        if (OperatingSystem.IsAndroid()) d.UseNativeDialog = false;
        if (AndroidFilesDir() is { } dir) d.CurrentDir = dir;
        return d;
    }

    public static string NifProblem(string file)
    {
        if (string.IsNullOrEmpty(file)) return "No nif.xml chosen.";
        if (!System.IO.File.Exists(file)) return "The file does not exist.";
        return Ms2.Formats.Options.NifXmlLookup.IsValidNifXml(file) ? null : "This is not a niftools nif.xml.";
    }

    /// <summary>Writes the given paths (null keeps the current value) to user://settings.cfg.</summary>
    public static Error Save(string data, string nifxml)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        if (data != null) cfg.SetValue("paths", "data", data);
        if (nifxml != null) cfg.SetValue("paths", "nifxml", nifxml);
        var err = file.Save();
        nifXml = null;
        return err;
    }

    /// <summary>
    /// The engine poses the npcs, bosses and pets from the client's keyframe files (<see cref="NativePoses"/>), with nothing baked or
    /// saved. On by default; MS2_NATIVE_POSES=0, or [render] native_npc_poses=false in res://local.cfg or user://settings.cfg, turns
    /// it off, and an engine without the module leaves it off: an AnimationPlayer then poses each body's skeleton. Read once.
    /// </summary>
    public static bool NativeNpcPoses
    {
        get => nativeNpc ??= Flag("MS2_NATIVE_POSES", "render", "native_npc_poses", true);
        set => nativeNpc = value;
    }
    static bool? nativeNpc;

    /// <summary>
    /// The engine reads the models' geometry from the nif files itself and makes the meshes (<see cref="Ms2Godot.NativeMeshes"/>). On
    /// by default; MS2_NATIVE_MESHES=0, or [render] native_meshes=false in res://local.cfg or user://settings.cfg, turns it off, and
    /// an engine without the module leaves it off: the game's own reader makes them. Read once, at the first model builder.
    /// </summary>
    public static bool NativeMeshes
    {
        get => nativeMeshes ??= Flag("MS2_NATIVE_MESHES", "render", "native_meshes", true);
        set => nativeMeshes = value;
    }
    static bool? nativeMeshes;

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
        get => rtShadows ??= RayTracingFlag("rt_shadows");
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

    /// <summary>
    /// The options row "Original windows": the next open of the bag, the character window, the skill book, the shop, the storage,
    /// the quest journal and the npc talk and the next item tooltip run the original's movie instead of the ones drawn without it; the options window, the chat, the minimap, the own buffs,
    /// the target bar and the message boxes change at once (<see cref="Ms2.Ui.BagUiMode"/>). Off by default; the launch argument --window-ui=classic|native,
    /// else [ui] bag_mode in res://local.cfg or user://settings.cfg, sets it.
    /// </summary>
    public static bool OriginalInventory
    {
        get => originalInventory ??= Ms2.Ui.BagUi.Mode(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()),
            LocalWindowUi() ?? CfgFileText(UserConfig, Ms2.Ui.BagUi.Section, Ms2.Ui.BagUi.Key)) == Ms2.Ui.BagUiMode.Classic;
        set => originalInventory = value;
    }
    static bool? originalInventory;

    /// <summary>Where <see cref="OriginalInventory"/> comes from: the launch argument (Environment), res://local.cfg [ui], or the player.</summary>
    public static Source SourceOfOriginalInventory()
    {
        if (Ms2.Ui.BagUi.Asked(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs())) != null) return Source.Environment;
        return LocalWindowUi() != null ? Source.LocalCfg : Source.Player;
    }

    /// <summary>The [ui] bag_mode of res://local.cfg when it names a mode; any other text there leaves the player's choice.</summary>
    static string LocalWindowUi() =>
        CfgFileText("res://local.cfg", Ms2.Ui.BagUi.Section, Ms2.Ui.BagUi.Key) is { } s && Ms2.Ui.BagUi.Parse(s) != null ? s : null;

    /// <summary>The first [section] key value in res://local.cfg, then user://settings.cfg (converted via ToString so
    /// bare numbers and empty strings in local.cfg still stop fallback to user://settings.cfg); else null.</summary>
    static string CfgSectionValue(string section, string key)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).ToString();
        }
        return null;
    }

    /// <summary>The non-empty [section] key text in <paramref name="path"/>, else null.</summary>
    static string CfgFileText(string path, string section, string key)
    {
        var cfg = new ConfigFile();
        if (!SettingsFile.Read(cfg, path)) return null;
        var s = (string)cfg.GetValue(section, key, "");
        return string.IsNullOrEmpty(s) ? null : s;
    }

    /// <summary>The first non-empty [section] key text in res://local.cfg, then user://settings.cfg; else null.</summary>
    static string CfgText(string section, string key) =>
        CfgFileText("res://local.cfg", section, key) ?? CfgFileText(UserConfig, section, key);

    /// <summary>
    /// The ray traced ambient occlusion (<see cref="RtAmbientOcclusion"/>): contact darkening of the field's ambient light in
    /// corners, under props and under characters, on a device with ray queries. Off by default; MS2_RT_AO=1, or [render]
    /// rt_ao=true in res://local.cfg or user://settings.cfg, turns it on. Each field reads it as it loads.
    /// </summary>
    public static bool RtAo
    {
        get => rtAo ??= RayTracingFlag("rt_ao");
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
        get => pathTracing ??= RayTracingFlag("path_tracing");
        set => pathTracing = value;
    }
    static bool? pathTracing;

    /// <summary>Path tracing for the next start: the options' value, which goes into the startup file and user://settings.cfg.
    /// The running game keeps <see cref="PathTracing"/> as it started (the engine switch is read once at start, and a model
    /// built after a mid-run change would light unlike the rest of the field); the stored value until the options set it, read
    /// again after a settings import.</summary>
    public static bool PathTracingNextStart
    {
        get => pathTracingNext ??= RayTracingFlag("path_tracing");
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
        get => ptRayReconstruction ??= RayTracingFlag("pt_ray_reconstruction");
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

    static T Unknown<T, S>(string key, string value, string allowed, S shown, T otherwise) =>
        Unknown("render", key, value, allowed, shown, otherwise);

    static T Unknown<T, S>(string section, string key, string value, string allowed, S shown, T otherwise)
    {
        LastUnknownLine = $"settings: [{section}] {key} '{value}' is not {allowed}; using {shown}";
        GD.Print(LastUnknownLine);
        return otherwise;
    }
    static Viewport.ScreenSpaceAAEnum? screenAa;

    /// <summary>The environment variable when set, else the first non-empty [section] key text in the config files.</summary>
    static string Text(string env, string section, string key)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        if (!string.IsNullOrEmpty(v)) return v.Trim();
        if (section == "render" && Ms2.Formats.Options.HandheldPreset.Holds(key) && HandheldPresetOn)
            return CfgFileText("res://local.cfg", section, key)?.Trim() ?? HandheldText(key);
        return CfgText(section, key)?.Trim() ?? (section == "render" ? PhoneDefault(key) : null);
    }

    static string HandheldText(string key)
    {
        int shortSide = 0;
        if (key == "fsr") { var screen = DisplayServer.ScreenGetSize(); shortSide = System.Math.Min(screen.X, screen.Y); }
        return Ms2.Formats.Options.HandheldPreset.TextOf(key, shortSide, CfgText("render", key)?.Trim() ?? PhoneDefault(key));
    }

    /// <summary>
    /// The handheld preset (<see cref="Ms2.Formats.Options.HandheldPreset"/>): while it is on, the [render] keys it names read
    /// its values instead of the player's stored ones. Off by default; [render] handheld_preset in res://local.cfg or
    /// user://settings.cfg, MS2_HANDHELD_PRESET overrides. The options set it with <see cref="ReapplyHandheldKeys"/>.
    /// </summary>
    public static bool HandheldPresetOn
    {
        get => handheldPreset ??= RenderFlag(Ms2.Formats.Options.HandheldPreset.Key, false);
        set => handheldPreset = value;
    }
    static bool? handheldPreset;

    /// <summary>Reads the keys the preset names again and puts them in force: after it was switched, and after a save while it
    /// is on. Lamp shadows and ray tracing follow on the next map, path tracing at the next start, as their own rows do.</summary>
    public static void ReapplyHandheldKeys()
    {
        frameLimit = null;
        bgFrameLimitOn = null;
        bgFrameLimit = null;
        fsr = null;
        screenAa = null;
        viewDistance = null;
        lampShadows = null;
        rtShadows = null;
        rtAo = null;
        pathTracingNext = null;
        idleFrameCap = null;   // its default follows the preset
        RendererSettings.ApplyFsr();
        RendererSettings.ApplyScreenAa();
        RendererSettings.ApplyFrameLimit();
        Field.Active?.ApplyViewDistance();
    }

    /// <summary>
    /// The idle frame cap's minutes (<see cref="Ms2.Formats.Options.IdleFrameCap"/>; 0 off, the default; 5 while the handheld
    /// preset is on and nothing is stored). [render] idle_frame_cap in res://local.cfg or user://settings.cfg,
    /// MS2_IDLE_FRAME_CAP overrides. <see cref="IdleFrameCapHost"/> reads it once a second.
    /// </summary>
    public static int IdleFrameCap
    {
        get => idleFrameCap ??= Text("MS2_IDLE_FRAME_CAP", "render", "idle_frame_cap") is { Length: > 0 } v ? ParseIdleFrameCap(v)
            : HandheldPresetOn ? Ms2.Formats.Options.HandheldPreset.IdleMinutes : 0;
        set => idleFrameCap = value;
    }
    static int ParseIdleFrameCap(string v)
    {
        int minutes = Ms2.Formats.Options.IdleFrameCap.Parse(v, out bool known);
        return known ? minutes : Unknown("idle_frame_cap", v, "off, 5 or 10", "off", minutes);
    }
    static int? idleFrameCap;

    /// <summary>A phone: a setting nobody stored starts with <see cref="Ms2.Formats.Options.PhonePreset"/>'s value.</summary>
    public static readonly bool Phone = OperatingSystem.IsAndroid() || TestHooks.Env(Hook.PHONE) == "1";

    /// <summary>What the [render] key <paramref name="key"/> starts with on a phone; null for its own default, and off a phone.</summary>
    public static string PhoneDefault(string key)
    {
        if (!Phone) return null;
        var screen = DisplayServer.ScreenGetSize();
        return Ms2.Formats.Options.PhonePreset.TextOf(key, System.Math.Min(screen.X, screen.Y));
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
    /// Ours: the map, channel and time of a screenshot written into the file (PNG text chunks, a JPEG comment;
    /// <see cref="Ms2.Ui.Hud.ScreenshotDetails"/>). Off by default (the file as before); MS2_SCREENSHOT_DETAILS=1, or
    /// [render] screenshot_details=true in res://local.cfg or user://settings.cfg. Applies at once.
    /// </summary>
    public static bool ScreenshotDetails
    {
        get => screenshotDetails ??= RenderFlag("screenshot_details", false);
        set => screenshotDetails = value;
    }
    static bool? screenshotDetails;

    /// <summary>Ours: the map name added to screenshot file names (YYYYMMDD_HHMMSS_NN_map.jpg). Off by default;
    /// MS2_SCREENSHOT_MAP_NAME=1, or [render] screenshot_map_name=true. Applies at once.</summary>
    public static bool ScreenshotMapName
    {
        get => screenshotMapName ??= RenderFlag("screenshot_map_name", false);
        set => screenshotMapName = value;
    }
    static bool? screenshotMapName;

    /// <summary>Ours: Shift with the screenshot key saves the 3D scene without the UI. On by default (off, Shift changes
    /// nothing, as before); MS2_SCREENSHOT_SHIFT_NO_UI=0, or [render] screenshot_shift_no_ui=false. Applies at once.</summary>
    public static bool ScreenshotShiftNoUi
    {
        get => screenshotShiftNoUi ??= RenderFlag("screenshot_shift_no_ui", true);
        set => screenshotShiftNoUi = value;
    }
    static bool? screenshotShiftNoUi;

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
        if (!SettingsFile.Read(cfg, UserConfig) || !cfg.HasSectionKey("photo_mode", "key_primary")) return false;
        primary = cfg.GetValue("photo_mode", "key_primary", 0).AsInt32();
        secondary = cfg.GetValue("photo_mode", "key_secondary", 0).AsInt32();
        return true;
    }

    /// <summary>Saves client-only Photo Mode key bindings to [photo_mode] in user://settings.cfg (never sent to the server).</summary>
    public static void SavePhotoModeKeys(int primary, int secondary)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("photo_mode", "key_primary", primary);
        cfg.SetValue("photo_mode", "key_secondary", secondary);
        var err = file.Save();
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
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("render", "night_brightness", NightBrightness);
        return file.Save();
    }

    /// <summary>Opt-in text-to-speech (<see cref="GameTts"/>): reads NPC talk pages aloud (speaker + page text). Off by
    /// default; MS2_TTS=1, or [accessibility] tts=true in res://local.cfg or user://settings.cfg, turns it on.</summary>
    public static bool Tts
    {
        get => tts ??= AccessibilityFlag("tts", false);
        set => tts = value;
    }
    static bool? tts;

    /// <summary>When <see cref="Tts"/> is on, also reads system notices aloud. Off by default; MS2_TTS_NOTICES=1 or
    /// [accessibility] tts_notices=true.</summary>
    public static bool TtsNotices
    {
        get => ttsNotices ??= AccessibilityFlag("tts_notices", false);
        set => ttsNotices = value;
    }
    static bool? ttsNotices;

    /// <summary>When <see cref="Tts"/> is on, also reads incoming whispers and party chat aloud. Off by default;
    /// MS2_TTS_CHAT=1 or [accessibility] tts_chat=true.</summary>
    public static bool TtsChat
    {
        get => ttsChat ??= AccessibilityFlag("tts_chat", false);
        set => ttsChat = value;
    }
    static bool? ttsChat;

    /// <summary>Preferred voice id for text-to-speech, or "auto" (default) to match English/Korean text language.
    /// MS2_TTS_VOICE or [accessibility] tts_voice.</summary>
    public static string TtsVoice
    {
        get => ttsVoice ??= Text("MS2_TTS_VOICE", "accessibility", "tts_voice") is { Length: > 0 } v ? v : Ms2.Ui.Accessibility.TtsSpeaker.AutoVoice;
        set => ttsVoice = string.IsNullOrEmpty(value) ? Ms2.Ui.Accessibility.TtsSpeaker.AutoVoice : value;
    }
    static string ttsVoice;

    /// <summary>Speaking rate preset for text-to-speech ("0.75".."2.0", default "1.0"). MS2_TTS_RATE or [accessibility] tts_rate.</summary>
    public static string TtsRate
    {
        get => ttsRate ??= Ms2.Ui.Accessibility.TtsSpeaker.NormalizeRateChoice(Text("MS2_TTS_RATE", "accessibility", "tts_rate"));
        set => ttsRate = Ms2.Ui.Accessibility.TtsSpeaker.NormalizeRateChoice(value);
    }
    static string ttsRate;

    /// <summary>Swaps UI text fonts for the shipped OFL Fira Sans font (<see cref="Ui.UiAssets"/>). Off by default
    /// (original client font); MS2_READABLE_FONT=1 or [accessibility] readable_font=true turns it on.</summary>
    public static bool ReadableFont
    {
        get => readableFont ??= AccessibilityFlag("readable_font", false);
        set { if (readableFont != value) { readableFont = value; UiFontRevision++; } }
    }
    static bool? readableFont;

    /// <summary>Global UI text size percentage (100..150, default 100) for AS3 text fields
    /// (<see cref="Ms2.Ui.Accessibility.TextSizePolicy"/>). MS2_TEXT_SIZE or [accessibility] text_size.</summary>
    public static int TextSize
    {
        get => textSize ??= Ms2.Ui.Accessibility.TextSizePolicy.ParsePercent(Text("MS2_TEXT_SIZE", "accessibility", "text_size"));
        set
        {
            int next = Ms2.Ui.Accessibility.TextSizePolicy.NormalizePercent(value);
            if (textSize != next) { textSize = next; UiFontRevision++; }
        }
    }
    static int? textSize;

    /// <summary>Incremented whenever <see cref="ReadableFont"/>, <see cref="TextSize"/> or the UI's raster scale
    /// (<see cref="ScreenMode.UiRasterScale"/>) changes so open UI text fields rebuild with the new font or size at once.</summary>
    public static int UiFontRevision { get; internal set; }

    /// <summary>Caps bright full-screen flashes (ScreenMaskingEffect, TalkCinematic white flashes, ChaosLightEffect
    /// strobes, sudden effect light bursts) to a gentle luminance change per frame without hiding telegraphs or damage.
    /// Off by default; MS2_REDUCE_FLASHING=1 or [accessibility] reduce_flashing=true turns it on.</summary>
    public static bool ReduceFlashing
    {
        get => reduceFlashing ??= AccessibilityFlag("reduce_flashing", false);
        set => reduceFlashing = value;
    }
    static bool? reduceFlashing;

    /// <summary>Windows open and close at their end state (no slide or fade), the native menu list appears at once and the
    /// native skill list skips its slide-in, reward toasts start with their content in place. msgbox_close_fade stays its own option. Off by default;
    /// MS2_REDUCE_UI_MOTION=1 or [accessibility] reduce_ui_motion=true turns it on.</summary>
    public static bool ReduceUiMotion
    {
        get => reduceUiMotion ??= AccessibilityFlag("reduce_ui_motion", false);
        set => reduceUiMotion = value;
    }
    static bool? reduceUiMotion;

    /// <summary>Reads menus aloud: Tab moves a focus over the open window's controls, each read on focus (through the
    /// system screen reader when one runs, else the system voice). Off by default; MS2_SCREEN_READER=1 or
    /// [accessibility] screen_reader=true turns it on.</summary>
    public static bool ScreenReader
    {
        get => screenReader ??= AccessibilityFlag("screen_reader", false);
        set => screenReader = value;
    }
    static bool? screenReader;

    /// <summary>The environment variable that overrides the [accessibility] key <paramref name="key"/>, or null.</summary>
    public static string AccessibilityEnv(string key) => key switch
    {
        "tts" => "MS2_TTS",
        "tts_notices" => "MS2_TTS_NOTICES",
        "tts_chat" => "MS2_TTS_CHAT",
        "tts_voice" => "MS2_TTS_VOICE",
        "tts_rate" => "MS2_TTS_RATE",
        "readable_font" => "MS2_READABLE_FONT",
        "text_size" => "MS2_TEXT_SIZE",
        "reduce_flashing" => "MS2_REDUCE_FLASHING",
        "reduce_ui_motion" => "MS2_REDUCE_UI_MOTION",
        "screen_reader" => "MS2_SCREEN_READER",
        _ => null,
    };

    /// <summary>The <see cref="Source"/> of the [accessibility] setting <paramref name="key"/>.</summary>
    public static Source SourceOfAccessibility(string key)
    {
        var env = AccessibilityEnv(key) ?? throw new System.ArgumentException("no [accessibility] setting " + key);
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("accessibility", key) ? Source.LocalCfg : Source.Player;
    }

    static bool AccessibilityFlag(string key, bool otherwise) =>
        Flag(AccessibilityEnv(key) ?? throw new System.ArgumentException("no [accessibility] flag " + key), "accessibility", key, otherwise);

    /// <summary>
    /// Opt-in HDR display output (<see cref="HdrOutput"/>): requests an HDR swapchain from Godot 4.8 when supported by the
    /// display and driver (Windows Vulkan/D3D12, Linux Wayland Vulkan), falling back to SDR when unsupported (X11, SDR
    /// displays). Off by default so SDR output is unchanged; MS2_HDR_OUTPUT=1, or [render] hdr_output=true in
    /// res://local.cfg or user://settings.cfg, turns it on. Applies live through <see cref="HdrOutput.Apply"/>.
    /// </summary>
    public static bool HdrOutput
    {
        get => hdrOutput ??= RenderFlag("hdr_output", false);
        set => hdrOutput = value;
    }
    static bool? hdrOutput;

    /// <summary>
    /// Not the client's: draws the UI (the movies' shapes, text and glyphs) at the screen's pixels while the game window shows
    /// a smaller emulated resolution (<see cref="ScreenMode.Emulated"/>, the full window), the layout staying in the chosen
    /// resolution's units (<see cref="ScreenMode.ApplyUiNativeRes"/>). On by default; off = the chosen resolution's image
    /// stretched to the screen, as before. MS2_UI_NATIVE_RES, or [render] ui_native_res in res://local.cfg or
    /// user://settings.cfg. Applies live.
    /// </summary>
    public static bool UiNativeRes
    {
        get => uiNativeRes ??= RenderFlag("ui_native_res", true);
        set => uiNativeRes = value;
    }
    static bool? uiNativeRes;

    /// <summary>
    /// HDR peak highlight brightness in nits (<see cref="Ms2.Formats.Options.HdrDisplay.PeakMinNits"/>..
    /// <see cref="Ms2.Formats.Options.HdrDisplay.PeakMaxNits"/>, default 1000): [render] hdr_peak_nits or
    /// MS2_HDR_PEAK_NITS. Applies live through <see cref="HdrOutput.Apply"/>.
    /// </summary>
    public static float HdrPeakNits
    {
        get => hdrPeakNits ??= ParseHdrPeak(Text("MS2_HDR_PEAK_NITS", "render", "hdr_peak_nits"));
        set => hdrPeakNits = Ms2.Formats.Options.HdrDisplay.ClampPeak(value);
    }
    internal static float ParseHdrPeak(string v)
    {
        var n = Ms2.Formats.Options.HdrDisplay.ParsePeak(v, out var known);
        return known ? n : Unknown("hdr_peak_nits", v, "200 to 2000", n, n);
    }
    static float? hdrPeakNits;

    /// <summary>
    /// HDR paper-white (SDR and UI reference white) brightness in nits (<see cref="Ms2.Formats.Options.HdrDisplay.PaperWhiteMinNits"/>..
    /// <see cref="Ms2.Formats.Options.HdrDisplay.PaperWhiteMaxNits"/>, default 200): [render] hdr_paper_white_nits or
    /// MS2_HDR_PAPER_WHITE_NITS. Applies live through <see cref="HdrOutput.Apply"/>.
    /// </summary>
    public static float HdrPaperWhiteNits
    {
        get => hdrPaperWhiteNits ??= ParseHdrPaperWhite(Text("MS2_HDR_PAPER_WHITE_NITS", "render", "hdr_paper_white_nits"));
        set => hdrPaperWhiteNits = Ms2.Formats.Options.HdrDisplay.ClampPaperWhite(value);
    }
    internal static float ParseHdrPaperWhite(string v)
    {
        var n = Ms2.Formats.Options.HdrDisplay.ParsePaperWhite(v, out var known);
        return known ? n : Unknown("hdr_paper_white_nits", v, "80 to 400", n, n);
    }
    static float? hdrPaperWhiteNits;

    /// <summary>
    /// Chosen display monitor for full screen and windowed placement (<see cref="Ms2.Formats.Options.MonitorChoice"/>):
    /// <c>[display] monitor</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, or <c>MS2_MONITOR</c>.
    /// Default is <see cref="Ms2.Formats.Options.MonitorChoice.Primary"/> (-1), which keeps the primary monitor behaviour.
    /// </summary>
    public static int Monitor
    {
        get => monitor ??= ParseMonitor(Text("MS2_MONITOR", "display", "monitor"));
        set => monitor = value < 0 ? Ms2.Formats.Options.MonitorChoice.Primary : value;
    }
    internal static int ParseMonitor(string v)
    {
        int m = Ms2.Formats.Options.MonitorChoice.Parse(v, out bool known);
        return known ? m : Unknown("monitor", v, "primary or a 0-based monitor index", "primary", m);
    }
    static int? monitor;

    /// <summary>Sets <see cref="Monitor"/> and writes it to user://settings.cfg under [display].</summary>
    public static Error SaveMonitor(int value)
    {
        Monitor = value;
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("display", "monitor", Ms2.Formats.Options.MonitorChoice.Format(Monitor));
        return file.Save();
    }

    /// <summary>Where <see cref="Monitor"/> comes from: MS2_MONITOR env, res://local.cfg [display] monitor, or player.</summary>
    public static Source SourceOfMonitor()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_MONITOR"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("display", "monitor") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Opt-in persistence of light utility panels across relog (DPS meters' open state and mode, quest guide collapsed
    /// state and page, minimap mode/zoom/filters) in the character dialog folder. Off by default so today's behaviour
    /// stays unchanged; <c>MS2_REMEMBER_UTILITY_PANELS=1</c>, or <c>[ui] remember_utility_panels=true</c> in
    /// <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool RememberUtilityPanels
    {
        get => rememberUtilityPanels ??= Flag("MS2_REMEMBER_UTILITY_PANELS", "ui", "remember_utility_panels", false);
        set => rememberUtilityPanels = value;
    }
    static bool? rememberUtilityPanels;

    /// <summary>
    /// The reward toasts as the original client plays them: each toast its full length and a repeat of the same item
    /// dropped. Off by default: repeats count up as "xN" and waiting toasts follow sooner (RewardNotifyController).
    /// <c>MS2_ORIGINAL_REWARD_TOASTS=1</c>, or <c>[ui] original_reward_toasts=true</c> in <c>res://local.cfg</c> or
    /// <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool OriginalRewardToasts
    {
        get => originalRewardToasts ??= Flag("MS2_ORIGINAL_REWARD_TOASTS", "ui", "original_reward_toasts", false);
        set => originalRewardToasts = value;
    }
    static bool? originalRewardToasts;

    /// <summary>
    /// Single-click NPC talk choices: one click on a choice picks it (the client picks on a double click). Off by default.
    /// <c>MS2_TALK_SINGLE_CLICK=1</c>, or <c>[ui] talk_single_click=true</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool TalkSingleClick
    {
        get => talkSingleClick ??= Flag("MS2_TALK_SINGLE_CLICK", "ui", "talk_single_click", false);
        set => talkSingleClick = value;
    }
    static bool? talkSingleClick;

    /// <summary>Where <see cref="TalkSingleClick"/> comes from: MS2_TALK_SINGLE_CLICK env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfTalkSingleClick()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_TALK_SINGLE_CLICK"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "talk_single_click") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Fast NPC talk: the talk opens and closes at twice the speed, and the held action key goes through plain pages
    /// (TalkCinematicController.FrameSpeed, Hold). Off by default.
    /// <c>MS2_TALK_FAST=1</c>, or <c>[ui] talk_fast=true</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool TalkFast
    {
        get => talkFast ??= Flag("MS2_TALK_FAST", "ui", "talk_fast", false);
        set => talkFast = value;
    }
    static bool? talkFast;

    /// <summary>Where <see cref="TalkFast"/> comes from: MS2_TALK_FAST env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfTalkFast()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_TALK_FAST"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "talk_fast") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Where <see cref="OriginalRewardToasts"/> comes from: MS2_ORIGINAL_REWARD_TOASTS env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfOriginalRewardToasts()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_ORIGINAL_REWARD_TOASTS"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "original_reward_toasts") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// World map zoom animation: a wheel notch, key or button step glides to the next zoom level over a short ease-out
    /// instead of jumping there in one frame. On by default; <c>MS2_WORLD_MAP_ZOOM_GLIDE=0</c>, or
    /// <c>[ui] world_map_zoom_glide=false</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it off.
    /// </summary>
    public static bool WorldMapZoomGlide
    {
        get => worldMapZoomGlide ??= Flag("MS2_WORLD_MAP_ZOOM_GLIDE", "ui", "world_map_zoom_glide", true);
        set => worldMapZoomGlide = value;
    }
    static bool? worldMapZoomGlide;

    /// <summary>Where <see cref="WorldMapZoomGlide"/> comes from: MS2_WORLD_MAP_ZOOM_GLIDE env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfWorldMapZoomGlide()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_WORLD_MAP_ZOOM_GLIDE"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "world_map_zoom_glide") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// A message box that closes with no box replacing it plays the movie's own close tween (100 ms, fade and drop) before
    /// the layer hides. The client hides the layer at once, so the tween never shows there. On by default;
    /// <c>MS2_MSGBOX_CLOSE_FADE=0</c>, or <c>[ui] msgbox_close_fade=false</c> in <c>res://local.cfg</c> or
    /// <c>user://settings.cfg</c>, gives the client's instant hide.
    /// </summary>
    public static bool MsgBoxCloseFade
    {
        get => msgBoxCloseFade ??= Flag("MS2_MSGBOX_CLOSE_FADE", "ui", "msgbox_close_fade", true);
        set => msgBoxCloseFade = value;
    }
    static bool? msgBoxCloseFade;

    /// <summary>
    /// Message box buttons show the key that presses them ("[Enter]", "[Esc]"), only where that key answers the box. The
    /// client shows no hints; off by default. <c>MS2_MSGBOX_KEY_HINTS=1</c>, or <c>[ui] msgbox_key_hints=true</c> in
    /// <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns them on.
    /// </summary>
    public static bool MsgBoxKeyHints
    {
        get => msgBoxKeyHints ??= Flag("MS2_MSGBOX_KEY_HINTS", "ui", "msgbox_key_hints", false);
        set => msgBoxKeyHints = value;
    }
    static bool? msgBoxKeyHints;

    /// <summary>
    /// The frame rate dialog adds the packet loss (the share of TCP data the OS had to resend over the last 10 s) after the
    /// frame rate and ping, e.g. <c>60.0(45) 0.3%</c>. The client shows none; on by default. <c>MS2_FRAME_RATE_LOSS=0</c>, or
    /// <c>[ui] frame_rate_loss=false</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, leaves it out.
    /// </summary>
    public static bool FrameRateLoss
    {
        get => frameRateLoss ??= Flag("MS2_FRAME_RATE_LOSS", "ui", "frame_rate_loss", true);
        set => frameRateLoss = value;
    }
    static bool? frameRateLoss;

    /// <summary>Where <see cref="FrameRateLoss"/> comes from: MS2_FRAME_RATE_LOSS env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfFrameRateLoss() => SourceOfUiFlag("MS2_FRAME_RATE_LOSS", "frame_rate_loss");

    /// <summary>Where <see cref="MsgBoxCloseFade"/> comes from: MS2_MSGBOX_CLOSE_FADE env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfMsgBoxCloseFade() => SourceOfUiFlag("MS2_MSGBOX_CLOSE_FADE", "msgbox_close_fade");

    /// <summary>Where <see cref="MsgBoxKeyHints"/> comes from: MS2_MSGBOX_KEY_HINTS env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfMsgBoxKeyHints() => SourceOfUiFlag("MS2_MSGBOX_KEY_HINTS", "msgbox_key_hints");

    static Source SourceOfUiFlag(string env, string key)
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", key) ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// The system cursor option (off by default, matching the original client's software cursor): the cursor movie's art for
    /// each cursor type is the OS cursor, which follows the mouse without the frame of lag the drawn cursor has
    /// (<see cref="Ms2.Ui.SystemCursorShapes"/>). <c>MS2_SYSTEM_CURSOR=1</c>, or <c>[ui] system_cursor=true</c> in
    /// <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool SystemCursor
    {
        get => systemCursor ??= Flag("MS2_SYSTEM_CURSOR", "ui", "system_cursor", false);
        set => systemCursor = value;
    }
    static bool? systemCursor;

    /// <summary>The cursor size option in percent (100 default, 150 or 200; <see cref="Ms2.Formats.Options.CursorSizeOptions"/>):
    /// the game's cursor clip and the system cursor's shapes. <c>MS2_CURSOR_SIZE</c>, or <c>[ui] cursor_size</c>. Live
    /// (<see cref="Ui.MouseCursorLayer.ApplyCursorSize"/>).</summary>
    public static int CursorSize
    {
        get => cursorSize ??= Text("MS2_CURSOR_SIZE", "ui", "cursor_size") is { Length: > 0 } v ? ParseCursorSize(v) : Ms2.Formats.Options.CursorSizeOptions.DefaultPercent;
        set => cursorSize = Ms2.Formats.Options.CursorSizeOptions.Snap(value);
    }
    static int? cursorSize;

    static int ParseCursorSize(string v)
    {
        int pct = Ms2.Formats.Options.CursorSizeOptions.Parse(v, out bool known);
        return known ? pct : Unknown("ui", "cursor_size", v, "100, 150 or 200 (or 1x, 1.5x, 2x)", Ms2.Formats.Options.CursorSizeOptions.DefaultPercent, pct);
    }

    /// <summary>Port extension, the Sound tab's output device (<see cref="Ms2.Formats.Options.AudioOutputOptions"/>): the engine's
    /// device name, <c>Default</c> for the system default (the sound before the option). <c>MS2_AUDIO_DEVICE</c>, or
    /// <c>[sound] audio_device</c>. A device that is gone plays on the system default (<see cref="AudioOutput.ApplyDevice"/>).</summary>
    public static string AudioDevice
    {
        get => audioDevice ??= Text("MS2_AUDIO_DEVICE", "sound", "audio_device") is { Length: > 0 } v ? v : Ms2.Formats.Options.AudioOutputOptions.DefaultDevice;
        set => audioDevice = string.IsNullOrWhiteSpace(value) ? Ms2.Formats.Options.AudioOutputOptions.DefaultDevice : value;
    }
    static string audioDevice;

    /// <summary>Port extension, the Sound tab's mono downmix on the Master bus (<see cref="AudioOutput.ApplyMono"/>); off is the
    /// stereo sound before the option. <c>MS2_AUDIO_MONO=1</c>, or <c>[sound] audio_mono=true</c>.</summary>
    public static bool AudioMono
    {
        get => audioMono ??= Flag("MS2_AUDIO_MONO", "sound", "audio_mono", false);
        set => audioMono = value;
    }
    static bool? audioMono;

    /// <summary>Where <see cref="SystemCursor"/> comes from: MS2_SYSTEM_CURSOR env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfSystemCursor()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_SYSTEM_CURSOR"))) return Source.Environment;
        return SourceOfCfgFlag("ui", "system_cursor");
    }

    /// <summary>
    /// The tooltip delay option (<see cref="Ms2.Ui.TooltipDelay"/>): 0 Classic (default, the original client's: labels
    /// after 300 ms, items at once), 1 Instant, 2 Smooth (100 ms, then at once from slot to slot). <c>MS2_TOOLTIP_DELAY</c>,
    /// or <c>[ui] tooltip_delay</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, as 0..2 or classic, instant,
    /// smooth.
    /// </summary>
    public static int TooltipDelay
    {
        get => tooltipDelay ??= Text("MS2_TOOLTIP_DELAY", "ui", "tooltip_delay") is { Length: > 0 } v ? ParseTooltipDelay(v) : Ms2.Ui.TooltipDelay.Classic;
        set => tooltipDelay = value is >= Ms2.Ui.TooltipDelay.Classic and <= Ms2.Ui.TooltipDelay.Smooth ? value : Ms2.Ui.TooltipDelay.Classic;
    }
    static int? tooltipDelay;

    static int ParseTooltipDelay(string v)
    {
        int mode = v.ToLowerInvariant() switch
        {
            "0" or "classic" => Ms2.Ui.TooltipDelay.Classic,
            "1" or "instant" => Ms2.Ui.TooltipDelay.Instant,
            "2" or "smooth" => Ms2.Ui.TooltipDelay.Smooth,
            _ => -1,
        };
        return mode >= 0 ? mode : Unknown("ui", "tooltip_delay", v, "classic, instant or smooth", "classic", Ms2.Ui.TooltipDelay.Classic);
    }

    /// <summary>Where <see cref="TooltipDelay"/> comes from: MS2_TOOLTIP_DELAY env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfTooltipDelay()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_TOOLTIP_DELAY"))) return Source.Environment;
        return SourceOfCfgFlag("ui", "tooltip_delay");
    }

    /// <summary>Where <see cref="RememberUtilityPanels"/> comes from: MS2_REMEMBER_UTILITY_PANELS env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfRememberUtilityPanels()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_REMEMBER_UTILITY_PANELS"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "remember_utility_panels") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Raised when <see cref="WorldMapZoomGlide"/> is read again from disk (a settings import), so the world map
    /// follows at once: an open glide ends when it turns off, and the next open reads the new value.</summary>
    public static event System.Action WorldMapZoomGlideChanged;
    internal static void NotifyWorldMapZoomGlideChanged() => WorldMapZoomGlideChanged?.Invoke();

    /// <summary>Raised when a minimap QoL option changes so an open minimap updates live.</summary>
    public static event System.Action MinimapOptionsChanged;
    internal static void NotifyMinimapOptionsChanged() => MinimapOptionsChanged?.Invoke();

    /// <summary>Opt-in toggle mode for the Tab large minimap (press Tab to toggle, Esc or unfocus closes). Off by default
    /// (retail hold mode); MS2_MINIMAP_TAB_TOGGLE=1 or [ui] minimap_tab_toggle=true turns it on.</summary>
    public static bool MinimapTabToggle
    {
        get => minimapTabToggle ??= Flag("MS2_MINIMAP_TAB_TOGGLE", "ui", "minimap_tab_toggle", false);
        set => minimapTabToggle = value;
    }
    static bool? minimapTabToggle;

    /// <summary>Where <see cref="MinimapTabToggle"/> comes from: MS2_MINIMAP_TAB_TOGGLE env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfMinimapTabToggle()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_MINIMAP_TAB_TOGGLE"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "minimap_tab_toggle") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Opt-in mouse-wheel zoom on the minimap (0.25 steps across 0.5..2.0; Shift+Wheel resizes frame). Off by default
    /// (retail frame resize); MS2_MINIMAP_WHEEL_ZOOM=1 or [ui] minimap_wheel_zoom=true turns it on.</summary>
    public static bool MinimapWheelZoom
    {
        get => minimapWheelZoom ??= Flag("MS2_MINIMAP_WHEEL_ZOOM", "ui", "minimap_wheel_zoom", false);
        set => minimapWheelZoom = value;
    }
    static bool? minimapWheelZoom;

    /// <summary>Where <see cref="MinimapWheelZoom"/> comes from: MS2_MINIMAP_WHEEL_ZOOM env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfMinimapWheelZoom()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_MINIMAP_WHEEL_ZOOM"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "minimap_wheel_zoom") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Classic system banners (uisystemtext): off by default (enhanced separate warning/quest timers, repeat xN,
    /// queued quest updates and backlog drain). Set [ui] classic_system_banners=true in local.cfg or settings.cfg
    /// to restore the original shared 800 ms timer and queues.
    /// </summary>
    public static bool ClassicSystemBanners
    {
        get => classicSystemBanners ??= CfgBool("ui", "classic_system_banners", false);
        set => classicSystemBanners = value;
    }
    static bool? classicSystemBanners;

    /// <summary>
    /// "Show button labels": the captions under the game menu's buttons (bottom right). Null while neither res://local.cfg
    /// nor user://settings.cfg has [ui] menu_button_labels: the loaded data set decides, as the client does (feature
    /// MainMenuText, uigamemenudialog.cpp:1636-1664: on in KMS data, off in GMS2 data). Saving the data set's own value
    /// clears the key again (<see cref="SetMenuButtonLabels"/>), so a reset follows whichever data set is loaded.
    /// </summary>
    public static bool? MenuButtonLabels
    {
        get
        {
            if (menuButtonLabels < 0) menuButtonLabels = Tri(CfgBoolOrNull("ui", "menu_button_labels"));
            return menuButtonLabels switch { 0 => false, 1 => true, _ => null };
        }
        set => menuButtonLabels = Tri(value);
    }
    // -1 not read yet; else 0 off, 1 on, 2 unset (the data set decides): a bool? cache could not tell "unset" from "not read"
    static int menuButtonLabels = -1;
    static int Tri(bool? v) => v is bool b ? (b ? 1 : 0) : 2;

    /// <summary>The value <see cref="MenuButtonLabels"/> stores for a choice of <paramref name="on"/>: null (the key is
    /// cleared) when it is what the data set shows anyway.</summary>
    public static bool? SetMenuButtonLabels(bool on, bool dataDefault) => MenuButtonLabels = on == dataDefault ? null : on;

    /// <summary>Raised when <see cref="MenuButtonLabels"/> changes (the option saved, or a settings import), so the game
    /// menu rebuilds its captions at once.</summary>
    public static event System.Action MenuButtonLabelsChanged;
    internal static void NotifyMenuButtonLabelsChanged() => MenuButtonLabelsChanged?.Invoke();

    /// <summary>Where <see cref="MenuButtonLabels"/> comes from: res://local.cfg [ui], or player.</summary>
    public static Source SourceOfMenuButtonLabels()
    {
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "menu_button_labels") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Where <see cref="ClassicSystemBanners"/> comes from: res://local.cfg [ui], or player.</summary>
    public static Source SourceOfClassicSystemBanners()
    {
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "classic_system_banners") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Opt-in magnetic edge snapping for dragged UI windows (12 px threshold to stage edges, bottom HUD margin, and open
    /// sibling dialogs; hold Alt while dragging to bypass). Off by default; <c>MS2_WINDOW_EDGE_SNAP=1</c>, or
    /// <c>[ui] window_edge_snap=true</c> in <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool WindowEdgeSnap
    {
        get => windowEdgeSnap ??= Flag("MS2_WINDOW_EDGE_SNAP", "ui", "window_edge_snap", false);
        set => windowEdgeSnap = value;
    }
    static bool? windowEdgeSnap;

    /// <summary>Where <see cref="WindowEdgeSnap"/> comes from: MS2_WINDOW_EDGE_SNAP env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfWindowEdgeSnap()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_WINDOW_EDGE_SNAP"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "window_edge_snap") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Headphone spatial audio: positional sounds get an interaural time delay and a far-ear head shadow from a spherical
    /// head model, on stereo output only (the engine's <c>audio/general/headphone_spatial_audio</c>). Off by default; off
    /// leaves the mix as it was. <c>MS2_HEADPHONE_SPATIAL_AUDIO=1</c>, or <c>[sound] headphone_spatial_audio=true</c> in
    /// <c>res://local.cfg</c> or <c>user://settings.cfg</c>, turns it on.
    /// </summary>
    public static bool HeadphoneSpatialAudio
    {
        get => headphoneSpatialAudio ??= Flag("MS2_HEADPHONE_SPATIAL_AUDIO", "sound", "headphone_spatial_audio", false);
        set => headphoneSpatialAudio = value;
    }
    static bool? headphoneSpatialAudio;

    /// <summary>Where <see cref="HeadphoneSpatialAudio"/> comes from: MS2_HEADPHONE_SPATIAL_AUDIO env, res://local.cfg [sound], or player.</summary>
    public static Source SourceOfHeadphoneSpatialAudio()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_HEADPHONE_SPATIAL_AUDIO"))) return Source.Environment;
        return SourceOfCfgFlag("sound", "headphone_spatial_audio");
    }

    /// <summary>
    /// Window open/close animation speed preset: Classic (240 ms / 100 ms, default), Snappy (120 ms / 50 ms), or Instant (0 ms).
    /// <c>MS2_WINDOW_ANIMATION</c> or <c>[ui] window_animation</c> in <c>res://local.cfg</c> / <c>user://settings.cfg</c>.
    /// </summary>
    public static Ms2.Formats.Options.WindowAnimationMode WindowAnimation
    {
        get => windowAnimation ??= Text("MS2_WINDOW_ANIMATION", "ui", "window_animation") is { Length: > 0 } v
            ? ParseWindowAnimation(v)
            : Ms2.Formats.Options.WindowAnimationMode.Classic;
        set => windowAnimation = value;
    }
    static Ms2.Formats.Options.WindowAnimationMode ParseWindowAnimation(string v)
    {
        var mode = Ms2.Formats.Options.WindowMotionOptions.Parse(v, out bool known);
        return known ? mode : Unknown("window_animation", v, "classic, snappy or instant", Ms2.Formats.Options.WindowAnimationMode.Classic, mode);
    }
    static Ms2.Formats.Options.WindowAnimationMode? windowAnimation;

    /// <summary>Where <see cref="WindowAnimation"/> comes from: MS2_WINDOW_ANIMATION env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfWindowAnimation()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_WINDOW_ANIMATION"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "window_animation") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// The button art of the game pad prompts: Original (default, what the client does: its own set follows the connected pad), Auto (the Kenney style of the connected pad),
    /// or a fixed Xbox, PlayStation, Nintendo Switch, Nintendo Switch 2, Steam Deck, Steam Controller or Generic style.
    /// <c>MS2_PAD_PROMPT_STYLE</c> or <c>[ui] pad_prompt_style</c> in <c>res://local.cfg</c> / <c>user://settings.cfg</c>.
    /// </summary>
    public static Ms2.Formats.Options.PadPromptStyle PadPromptStyle
    {
        get => padPromptStyle ??= Text("MS2_PAD_PROMPT_STYLE", "ui", "pad_prompt_style") is { Length: > 0 } v
            ? ParsePadPromptStyle(v)
            : Ms2.Formats.Options.PadPromptStyle.Original;
        set => padPromptStyle = value;
    }
    static Ms2.Formats.Options.PadPromptStyle ParsePadPromptStyle(string v)
    {
        var style = Ms2.Formats.Options.PadPromptOptions.Parse(v, out bool known);
        return known ? style : Unknown("ui", "pad_prompt_style", v, "original, auto, xbox, playstation, switch, switch2, steamdeck, steamcontroller or generic", Ms2.Formats.Options.PadPromptStyle.Original, style);
    }
    static Ms2.Formats.Options.PadPromptStyle? padPromptStyle;

    /// <summary>Raised after the pad prompt style changes (the options page, a settings import): the HUD redraws its pad key captions.</summary>
    public static event System.Action PadPromptStyleChanged;
    internal static void NotifyPadPromptStyleChanged() => PadPromptStyleChanged?.Invoke();

    /// <summary>Where <see cref="PadPromptStyle"/> comes from: MS2_PAD_PROMPT_STYLE env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfPadPromptStyle()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_PAD_PROMPT_STYLE"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "pad_prompt_style") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Lines scrolled per mouse wheel notch across UI lists, scrollbars, text fields, and talk text (1 = retail default,
    /// or 2, 3, 5). <c>MS2_UI_SCROLL_SPEED</c> or <c>[ui] ui_scroll_speed</c> in <c>res://local.cfg</c> / <c>user://settings.cfg</c>.
    /// </summary>
    public static int UiScrollSpeed
    {
        get => uiScrollSpeed ??= Text("MS2_UI_SCROLL_SPEED", "ui", "ui_scroll_speed") is { Length: > 0 } v
            ? ParseUiScrollSpeed(v)
            : Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        set => uiScrollSpeed = Ms2.Formats.Options.UiScrollOptions.Clamp(value);
    }
    static int ParseUiScrollSpeed(string v)
    {
        int step = Ms2.Formats.Options.UiScrollOptions.Parse(v, out bool known);
        return known ? step : Unknown("ui_scroll_speed", v, "1, 2, 3 or 5", Ms2.Formats.Options.UiScrollOptions.DefaultStep, step);
    }
    static int? uiScrollSpeed;

    /// <summary>Where <see cref="UiScrollSpeed"/> comes from: MS2_UI_SCROLL_SPEED env, res://local.cfg [ui], or player.</summary>
    public static Source SourceOfUiScrollSpeed()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_UI_SCROLL_SPEED"))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("ui", "ui_scroll_speed") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Opt-in Discord Rich Presence over the local Discord IPC socket (no proprietary SDK). Off by default;
    /// MS2_DISCORD_PRESENCE=1 or [discord] enabled=true in res://local.cfg or user://settings.cfg turns it on.
    /// Requires a non-empty <see cref="DiscordAppId"/>; without one the feature stays off.
    /// </summary>
    public static bool DiscordPresence
    {
        get => discordPresence ??= Flag("MS2_DISCORD_PRESENCE", "discord", "enabled", false);
        set => discordPresence = value;
    }
    static bool? discordPresence;

    /// <summary>
    /// Sub-toggle for Discord Rich Presence: hides map and dungeon names while keeping generic status, level and job.
    /// Off by default; MS2_DISCORD_HIDE_MAP=1 or [discord] hide_map=true in res://local.cfg or user://settings.cfg.
    /// </summary>
    public static bool DiscordHideMap
    {
        get => discordHideMap ??= Flag("MS2_DISCORD_HIDE_MAP", "discord", "hide_map", false);
        set => discordHideMap = value;
    }
    static bool? discordHideMap;

    /// <summary>
    /// Built-in default Discord application ID (<see cref="Ms2.Net.Discord.DiscordPresenceClient.DefaultAppId"/>).
    /// Used when <c>[discord] app_id</c> / <c>MS2_DISCORD_APP_ID</c> is unset; settings still override.
    /// </summary>
    public const string DefaultDiscordAppId = Ms2.Net.Discord.DiscordPresenceClient.DefaultAppId;

    /// <summary>
    /// The Discord application ID used for Rich Presence handshakes. Order: MS2_DISCORD_APP_ID, then [discord] app_id
    /// in res://local.cfg, then user://settings.cfg, else <see cref="DefaultDiscordAppId"/>.
    /// </summary>
    public static string DiscordAppId =>
        Ms2.Net.Discord.DiscordPresenceClient.ResolveAppId(Text("MS2_DISCORD_APP_ID", "discord", "app_id"), DefaultDiscordAppId);

    /// <summary>
    /// Asset key for Discord Rich Presence <c>activity.assets.large_image</c>. Defaults to <c>"logo"</c> when unset;
    /// setting <c>[discord] large_image=""</c> (or <c>MS2_DISCORD_LARGE_IMAGE=""</c>) omits <c>activity.assets</c>.
    /// Read once and cached like <see cref="DiscordPresence"/> and <see cref="DiscordHideMap"/> so field and party
    /// updates never re-read config files.
    /// </summary>
    public static string DiscordLargeImage
    {
        get => discordLargeImage ??= LoadDiscordLargeImage();
        set => discordLargeImage = value?.Trim() ?? "";
    }
    static string discordLargeImage;
    static int discordLargeImageLoads;

    static string LoadDiscordLargeImage()
    {
        discordLargeImageLoads++;
        return OptionalText("MS2_DISCORD_LARGE_IMAGE", "discord", "large_image", Ms2.Net.Discord.DiscordPresenceFormatter.DefaultLargeImage);
    }

    internal static int DiscordLargeImageLoads => discordLargeImageLoads;
    internal static void ReloadDiscordLargeImage() => discordLargeImage = null;

    static string OptionalText(string env, string section, string key, string fallback)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        if (v != null) return v.Trim();
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return ((string)cfg.GetValue(section, key, "")).Trim();
        }
        return fallback;
    }

    /// <summary>The environment variable that overrides a [discord] option row on the Experimental page.</summary>
    public static string DiscordFlagEnv(string key) => key switch
    {
        "discord_presence" => "MS2_DISCORD_PRESENCE",
        "discord_hide_map" => "MS2_DISCORD_HIDE_MAP",
        _ => null,
    };

    /// <summary>The [discord] config key in settings.cfg / local.cfg for an Experimental page key.</summary>
    public static string DiscordCfgKey(string key) => key switch
    {
        "discord_presence" => "enabled",
        "discord_hide_map" => "hide_map",
        _ => null,
    };

    /// <summary>The <see cref="Source"/> of a [discord] flag row on the Experimental page.</summary>
    public static Source SourceOfDiscordFlag(string key)
    {
        var env = DiscordFlagEnv(key) ?? throw new System.ArgumentException("no [discord] flag " + key);
        var cfgKey = DiscordCfgKey(key);
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("discord", cfgKey) ? Source.LocalCfg : Source.Player;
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
        get
        {
            if (colourBlind < 0)
                colourBlind = (int)(Text("MS2_COLOUR_BLIND", "readability", "colour_blind") is { Length: > 0 } v
                    ? ParseColourBlind(v) : Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode.Off);
            return (Ms2.Formats.Options.ReadabilityOptions.ColourBlindMode)colourBlind;
        }
        set => colourBlind = (int)value;
    }
    static int colourBlind = -1;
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

    // ---- [combat] experimental effect opacity options (100% / full support zones by default = original look) -------

    /// <summary>Party members' skill effect opacity (0..100%; 100 = original, 0 = skip spawn).
    /// [combat] party_effect_opacity in res://local.cfg or user://settings.cfg, MS2_PARTY_EFFECT_OPACITY overrides;
    /// live through <see cref="RendererSettings.ApplyEffectOpacity"/>.</summary>
    public static int PartyEffectOpacity
    {
        get => partyEffectOpacity ??= ParseEffectOpacity("party_effect_opacity", Text("MS2_PARTY_EFFECT_OPACITY", "combat", "party_effect_opacity"));
        set => partyEffectOpacity = System.Math.Clamp(value, 0, 100);
    }
    static int? partyEffectOpacity;

    /// <summary>Non-party other players' skill effect opacity (0..100%; 100 = original, 0 = skip spawn).
    /// [combat] other_effect_opacity in res://local.cfg or user://settings.cfg, MS2_OTHER_EFFECT_OPACITY overrides;
    /// live through <see cref="RendererSettings.ApplyEffectOpacity"/>.</summary>
    public static int OtherEffectOpacity
    {
        get => otherEffectOpacity ??= ParseEffectOpacity("other_effect_opacity", Text("MS2_OTHER_EFFECT_OPACITY", "combat", "other_effect_opacity"));
        set => otherEffectOpacity = System.Math.Clamp(value, 0, 100);
    }
    static int? otherEffectOpacity;

    /// <summary>Whether friendly heals and party buff zones stay at 100% opacity when party/other effect opacity is lowered.
    /// True by default. [combat] party_support_zones ("full" or "match"), MS2_PARTY_SUPPORT_ZONES overrides;
    /// live through <see cref="RendererSettings.ApplyEffectOpacity"/>.</summary>
    public static bool KeepPartySupportZones
    {
        get => keepPartySupportZones ??= ParseKeepSupportZones(Text("MS2_PARTY_SUPPORT_ZONES", "combat", "party_support_zones"));
        set => keepPartySupportZones = value;
    }
    static bool? keepPartySupportZones;

    internal static int ParseEffectOpacity(string key, string v)
    {
        int p = Ms2.Formats.Options.EffectOpacityOptions.ParseOpacity(v, out var known);
        return known ? p : Unknown(key, v, "0..100 or default", "100", p);
    }

    internal static bool ParseKeepSupportZones(string v)
    {
        bool keep = Ms2.Formats.Options.EffectOpacityOptions.ParseKeepSupportZones(v, out var known);
        return known ? keep : Unknown("party_support_zones", v, "full or match", "full", keep);
    }

    /// <summary>The environment variable that overrides the [combat] option <paramref name="key"/>, or null.</summary>
    public static string CombatEnv(string key) => key switch
    {
        "party_effect_opacity" => "MS2_PARTY_EFFECT_OPACITY",
        "other_effect_opacity" => "MS2_OTHER_EFFECT_OPACITY",
        "party_support_zones" => "MS2_PARTY_SUPPORT_ZONES",
        _ => null,
    };

    /// <summary>The <see cref="Source"/> of a [combat] key: Environment, LocalCfg, else Player.</summary>
    public static Source SourceOfCombat(string key)
    {
        var env = CombatEnv(key) ?? throw new System.ArgumentException("no [combat] key " + key);
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env))) return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("combat", key) ? Source.LocalCfg : Source.Player;
    }

    /// <summary>
    /// Foreground frame rate cap in FPS (Engine.MaxFps; 0 = unlimited/off, else 10..1000). [render] frame_limit in
    /// res://local.cfg or user://settings.cfg, MS2_FRAME_LIMIT overrides. Default 0 (today's unlimited behaviour).
    /// </summary>
    public static int FrameLimit
    {
        get => frameLimit ??= Text("MS2_FRAME_LIMIT", "render", "frame_limit") is { Length: > 0 } v ? ParseFrameLimit(v) : 0;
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
        get => bgFrameLimit ??= Text("MS2_BG_FRAME_LIMIT", "render", "bg_frame_limit") is { Length: > 0 } v ? ParseBgFrameLimit(v) : Ms2.Formats.Options.FrameLimiter.DefaultBgFps;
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

    /// <summary>Port extension, the Sound tab's combat volume in percent (0..100) for skills, hits and monsters (the combat
    /// bus, <see cref="SoundBuses.Combat"/>, under the sound effects volume). 100 (the default) is the sound before the option.
    /// <c>MS2_COMBAT_VOLUME</c>, or <c>[render] combat_volume</c>.</summary>
    public static int CombatVolume
    {
        get => combatVolume ??= ParseCombatVolume(Text("MS2_COMBAT_VOLUME", "render", "combat_volume"));
        set => combatVolume = System.Math.Clamp(value, Ms2.Formats.Options.SoundMix.MinCombatVolume, Ms2.Formats.Options.SoundMix.MaxCombatVolume);
    }
    static int ParseCombatVolume(string v)
    {
        int pct = Ms2.Formats.Options.SoundMix.ParseCombatVolume(v, out bool known);
        return known ? pct : Unknown("combat_volume", v, "0..100", Ms2.Formats.Options.SoundMix.DefaultCombatVolume, pct);
    }
    static int? combatVolume;

    /// <summary>Port extension, the Sound tab's night mode: a compressor on the Master bus (<see cref="Ms2Godot.NightMode"/>),
    /// so loud hits do not drown speech at a low volume. Off by default (the sound before the option);
    /// [render] night_mode=true or MS2_NIGHT_MODE=1 turns it on.</summary>
    public static bool NightMode
    {
        get => nightMode ??= RenderFlag(Ms2.Formats.Options.NightModeOptions.Key, false);
        set => nightMode = value;
    }
    static bool? nightMode;

    /// <summary>Port extension, the Sound tab's loud sound limiter: a hard limiter last on the Master bus
    /// (<see cref="Ms2Godot.MasterLimiter"/>) that turns down only the peaks that would clip when many sounds add up. On by default;
    /// [render] master_limiter=false or MS2_MASTER_LIMITER=0 turns it off (the raw mix of the original).</summary>
    public static bool MasterLimiter
    {
        get => masterLimiter ??= RenderFlag(Ms2.Formats.Options.MasterLimiterOptions.Key, true);
        set => masterLimiter = value;
    }
    static bool? masterLimiter;

    /// <summary>Port extension, the Sound tab's softer low volume steps (<see cref="Ms2.Formats.Options.SoundCurve"/>): the volume
    /// steps 0 to 10 play on a curve whose low steps are quieter. Off by default (the original's straight line);
    /// [render] soft_volume_steps=true or MS2_SOFT_VOLUME_STEPS=1 turns it on.</summary>
    public static bool SoftVolumeSteps
    {
        get => softVolumeSteps ??= RenderFlag(Ms2.Formats.Options.SoundCurve.Key, false);
        set => softVolumeSteps = value;
    }
    static bool? softVolumeSteps;

    /// <summary>Port extension, the Sound tab's shorter pause between songs: a field cue's long silent segment
    /// (<see cref="Ms2.Audio.MusicLongPause"/>) is passed over, so the song starts again after its own end
    /// (<see cref="FieldAudio"/> reads it every frame). Off by default (the client's 33 to 40 s of silence);
    /// [render] music_short_pause=true or MS2_MUSIC_SHORT_PAUSE=1 turns it on.</summary>
    public static bool MusicShortPause
    {
        get => musicShortPause ??= RenderFlag("music_short_pause", false);
        set => musicShortPause = value;
    }
    static bool? musicShortPause;

    /// <summary>
    /// The volume percentage (0..100) of the sounds other players make (<see cref="SoundMix.OtherPlayersPercent"/>).
    /// Default 100 (the client's mix); [render] other_volume or MS2_OTHER_VOLUME overrides.
    /// </summary>
    public static int OtherVolume
    {
        get => otherVolume ??= ParseOtherVolume(Text("MS2_OTHER_VOLUME", "render", "other_volume"));
        set => otherVolume = System.Math.Clamp(value, Ms2.Formats.Options.SoundMix.MinOtherPlayersVolume, Ms2.Formats.Options.SoundMix.MaxOtherPlayersVolume);
    }
    static int ParseOtherVolume(string v)
    {
        if (string.IsNullOrWhiteSpace(v)) return Ms2.Formats.Options.SoundMix.DefaultOtherPlayersVolume;
        int pct = Ms2.Formats.Options.FrameLimiter.ParseBackgroundVolume(v, out bool known);
        return known ? pct : Unknown("other_volume", v, "0..100", Ms2.Formats.Options.SoundMix.DefaultOtherPlayersVolume, pct);
    }
    static int? otherVolume;

    /// <summary>
    /// Experimental UI scale multiplier in percent (100..200; default 100 = today's behaviour) for 1440p/4K screens,
    /// rendering crisp AS3 vector shapes and fonts at native window pixels without bitmap stretching.
    /// [render] ui_scale in res://local.cfg or user://settings.cfg, MS2_UI_SCALE overrides.
    /// </summary>
    public static int UiScale
    {
        get => uiScale ??= Text("MS2_UI_SCALE", "render", "ui_scale") is { Length: > 0 } v ? ParseUiScale(v) : Ms2.Formats.Options.GameOption.Interface.DefaultExperimentalScale;
        set => uiScale = Ms2.Formats.Options.GameOption.Interface.ClampExperimentalScale(value);
    }
    static int ParseUiScale(string v)
    {
        int pct = Ms2.Formats.Options.GameOption.Interface.ParseExperimentalScale(v, out bool known);
        return known ? pct : Unknown("ui_scale", v, "100..200", Ms2.Formats.Options.GameOption.Interface.DefaultExperimentalScale, pct);
    }
    static int? uiScale;

    /// <summary>When non-zero, the first-run UI scale percent suggested on this fresh install for a 1440p/4K display.</summary>
    public static int FirstRunUiScaleSuggested { get; set; }

    /// <summary>
    /// On a fresh install (no <c>user://settings.cfg</c>, no <c>GameOption.xml</c>, and no env/local.cfg override),
    /// initializes <see cref="UiScale"/> to a readable step on 1440p/4K or HiDPI displays and persists it to
    /// <c>user://settings.cfg</c> when <paramref name="persist"/> is true. Never alters an existing player's scale and
    /// skips embedded editor viewports or small non-fullscreen windows.
    /// </summary>
    public static int ApplyFirstRunUiScale(int displayWidth, int displayHeight, float osScale, bool hasGameOptionFile,
        bool persist = true, bool isFullscreen = true, bool isEmbedded = false, bool? hasSettingsFile = null)
    {
        bool hasSettings = hasSettingsFile ?? Godot.FileAccess.FileExists(UserConfig);
        bool hasOverride = SourceOfRenderFlag("ui_scale") != Source.Player;
        int? suggested = Ms2.Formats.Options.GameOption.Interface.ResolveFirstRunScaleForWindow(
            hasSettings, hasGameOptionFile, hasOverride, displayWidth, displayHeight, isFullscreen, isEmbedded, osScale);
        if (suggested is not int pct) return 0;
        UiScale = pct;
        Ui.UiScale.SetExtraScale(pct);
        FirstRunUiScaleSuggested = pct;
        if (persist)
        {
            var file = SettingsFile.Open();
            var cfg = file.Config;
            cfg.SetValue("render", "ui_scale", pct);
            var err = file.Save(quiet: true);
            if (err != Error.Ok) GD.PushWarning($"options: {UserConfig} first-run ui_scale not saved ({err})");
        }
        GD.Print($"options: first-run UI scale {pct}% for {displayWidth}x{displayHeight} (dpi {osScale:F2})");
        return pct;
    }

    /// <summary>Sets <see cref="UiScale"/>, applies it live, and writes <c>[render] ui_scale</c> to <c>user://settings.cfg</c>.</summary>
    public static Error SaveUiScale(int percent)
    {
        UiScale = percent;
        Ui.UiScale.SetExtraScale(UiScale);
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("render", "ui_scale", UiScale);
        return file.Save();
    }

    /// <summary>
    /// Experimental field camera FOV offset in degrees (-15..+45; default 0 = original field FOV).
    /// [game] camera_fov in res://local.cfg or user://settings.cfg, MS2_CAMERA_FOV overrides.
    /// </summary>
    public static int CameraFovOffset
    {
        get => cameraFovOffset ??= Text("MS2_CAMERA_FOV", "game", "camera_fov") is { Length: > 0 } v ? ParseCameraFovOffset(v) : Ms2.Formats.Options.CameraOptions.DefaultExtraFovDeg;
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
        get => cameraZoomMax ??= Text("MS2_CAMERA_ZOOM_MAX", "game", "camera_zoom_max") is { Length: > 0 } v ? ParseCameraZoomMax(v) : Ms2.Formats.Options.CameraOptions.DefaultZoomMaxPercent;
        set => cameraZoomMax = Ms2.Formats.Options.CameraOptions.ClampZoomMaxPercent(value);
    }
    static int ParseCameraZoomMax(string v)
    {
        int pct = Ms2.Formats.Options.CameraOptions.ParseZoomMaxPercent(v, out bool known);
        return known ? pct : Unknown("camera_zoom_max", v, "100..250", Ms2.Formats.Options.CameraOptions.DefaultZoomMaxPercent, pct);
    }
    static int? cameraZoomMax;

    /// <summary>
    /// Smooth camera collision (Ms2.Formats.World.CameraPullIn), off by default: the client's blocked view zooms the camera
    /// out by 10 a pass, which moves the player's zoom and can throw the camera past a wall or roof; with this on the field keeps
    /// the zoom and draws the camera nearer, in front of the obstacle, and back once the way is clear. [game]
    /// camera_smooth_collision in res://local.cfg or user://settings.cfg, MS2_CAMERA_SMOOTH_COLLISION overrides. Live.
    /// </summary>
    public static bool CameraSmoothCollision
    {
        get => cameraSmoothCollision ??= Flag("MS2_CAMERA_SMOOTH_COLLISION", "game", "camera_smooth_collision", false);
        set => cameraSmoothCollision = value;
    }
    static bool? cameraSmoothCollision;

    /// <summary>
    /// Smooth follow camera (Ms2.Formats.World.CameraFollow), off by default: the client's follow camera closes a share of
    /// its gap that grows with the gap, so it creeps for seconds on small moves, jumps in one frame past 750 units and is slow
    /// for 2.6 s after each field load or cutscene; with this on it closes the same share each second at any gap. [game]
    /// camera_smooth_follow in res://local.cfg or user://settings.cfg, MS2_CAMERA_SMOOTH_FOLLOW overrides. Live.
    /// </summary>
    public static bool CameraSmoothFollow
    {
        get => cameraSmoothFollow ??= Flag("MS2_CAMERA_SMOOTH_FOLLOW", "game", "camera_smooth_follow", false);
        set => cameraSmoothFollow = value;
    }
    static bool? cameraSmoothFollow;

    /// <summary>
    /// Zoom out in one go (TargetCameraZoom / HomeCameraMode PassFarthest), off by default: the client stops every zoom glide
    /// that crosses the farthest zoom, so a wheel-out halts there and another notch reaches the last 200 units; with this on
    /// the player's own zoom glides through to the same farthest distance. [game] camera_zoom_no_stop in res://local.cfg or
    /// user://settings.cfg, MS2_CAMERA_ZOOM_NO_STOP overrides. Live.
    /// </summary>
    public static bool CameraZoomNoStop
    {
        get => cameraZoomNoStop ??= Flag("MS2_CAMERA_ZOOM_NO_STOP", "game", "camera_zoom_no_stop", false);
        set => cameraZoomNoStop = value;
    }
    static bool? cameraZoomNoStop;

    /// <summary>
    /// The mouse's camera sensitivity in percent (25..300, default 100): the wheel's zoom push and the free and photo cameras'
    /// mouse look (<see cref="Ms2.Formats.Options.CameraSensitivity"/>). [game] camera_mouse_sensitivity in res://local.cfg or
    /// user://settings.cfg, MS2_CAMERA_MOUSE_SENSITIVITY overrides. Live.
    /// </summary>
    public static int CameraMouseSensitivity
    {
        get => cameraMouseSensitivity ??= Text("MS2_CAMERA_MOUSE_SENSITIVITY", "game", "camera_mouse_sensitivity") is { Length: > 0 } v
            ? ParseCameraSensitivity("camera_mouse_sensitivity", v) : Ms2.Formats.Options.CameraSensitivity.DefaultPercent;
        set => cameraMouseSensitivity = Ms2.Formats.Options.CameraSensitivity.ClampPercent(value);
    }
    static int? cameraMouseSensitivity;

    /// <summary>The pad's camera sensitivity in percent (25..300, default 100): the zoom push of the pad keys bound to the zoom
    /// actions. [game] camera_pad_sensitivity, MS2_CAMERA_PAD_SENSITIVITY overrides. Live.</summary>
    public static int CameraPadSensitivity
    {
        get => cameraPadSensitivity ??= Text("MS2_CAMERA_PAD_SENSITIVITY", "game", "camera_pad_sensitivity") is { Length: > 0 } v
            ? ParseCameraSensitivity("camera_pad_sensitivity", v) : Ms2.Formats.Options.CameraSensitivity.DefaultPercent;
        set => cameraPadSensitivity = Ms2.Formats.Options.CameraSensitivity.ClampPercent(value);
    }
    static int? cameraPadSensitivity;

    static int ParseCameraSensitivity(string key, string v)
    {
        int pct = Ms2.Formats.Options.CameraSensitivity.ParsePercent(v, out bool known);
        return known ? pct : Unknown(key, v, "25..300", Ms2.Formats.Options.CameraSensitivity.DefaultPercent, pct);
    }

    /// <summary>Invert the free and photo cameras' vertical mouse look (default off). [game] camera_mouse_invert_y,
    /// MS2_CAMERA_MOUSE_INVERT_Y overrides. Live.</summary>
    public static bool CameraMouseInvertY
    {
        get => cameraMouseInvertY ??= Flag("MS2_CAMERA_MOUSE_INVERT_Y", "game", "camera_mouse_invert_y", false);
        set => cameraMouseInvertY = value;
    }
    static bool? cameraMouseInvertY;

    /// <summary>Swap the pad's right stick up and down for the camera (the zoom keys; default off). [game]
    /// camera_pad_invert_y, MS2_CAMERA_PAD_INVERT_Y overrides. Live.</summary>
    public static bool CameraPadInvertY
    {
        get => cameraPadInvertY ??= Flag("MS2_CAMERA_PAD_INVERT_Y", "game", "camera_pad_invert_y", false);
        set => cameraPadInvertY = value;
    }
    static bool? cameraPadInvertY;

    /// <summary>The pad sticks' dead zone in percent of full push (5..50, default 20 = the 0.2 used before the option,
    /// <see cref="Ms2.Formats.Options.PadOptions"/>). [game] pad_dead_zone, MS2_PAD_DEAD_ZONE overrides. Live (PadPoll.Poll).</summary>
    public static int PadDeadZone
    {
        get => padDeadZone ??= Text("MS2_PAD_DEAD_ZONE", "game", "pad_dead_zone") is { Length: > 0 } v
            ? ParsePadPercent("pad_dead_zone", v, Ms2.Formats.Options.PadOptions.DeadZoneMinPercent, Ms2.Formats.Options.PadOptions.DeadZoneMaxPercent, Ms2.Formats.Options.PadOptions.DeadZoneDefaultPercent)
            : Ms2.Formats.Options.PadOptions.DeadZoneDefaultPercent;
        set => padDeadZone = Ms2.Formats.Options.PadOptions.ClampDeadZone(value);
    }
    static int? padDeadZone;

    /// <summary>The pad's rumble strength in percent (0..100, default 100 = the client's full strength; 0 = no rumble).
    /// [game] pad_rumble_strength, MS2_PAD_RUMBLE_STRENGTH overrides. Live (PadPoll's rumble gates).</summary>
    public static int PadRumbleStrength
    {
        get => padRumbleStrength ??= Text("MS2_PAD_RUMBLE_STRENGTH", "game", "pad_rumble_strength") is { Length: > 0 } v
            ? ParsePadPercent("pad_rumble_strength", v, Ms2.Formats.Options.PadOptions.RumbleMinPercent, Ms2.Formats.Options.PadOptions.RumbleMaxPercent, Ms2.Formats.Options.PadOptions.RumbleDefaultPercent)
            : Ms2.Formats.Options.PadOptions.RumbleDefaultPercent;
        set => padRumbleStrength = Ms2.Formats.Options.PadOptions.ClampRumble(value);
    }
    static int? padRumbleStrength;

    static int ParsePadPercent(string key, string v, int min, int max, int def)
    {
        int pct = Ms2.Formats.Options.PadOptions.ParsePercent(v, min, max, def, out bool known);
        return known ? pct : Unknown(key, v, $"{min}..{max}", def, pct);
    }

    /// <summary>
    /// Ultrawide HUD horizontal safe-zone aspect cap (0 = full width default, 21 = 21:9, 16 = 16:9).
    /// [game] hud_max_aspect in res://local.cfg or user://settings.cfg, MS2_HUD_MAX_ASPECT overrides.
    /// </summary>
    public static int HudMaxAspect
    {
        get => hudMaxAspect ??= Text("MS2_HUD_MAX_ASPECT", "game", "hud_max_aspect") is { Length: > 0 } v ? ParseHudMaxAspect(v) : 0;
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
        get => viewDistance ??= Text("MS2_VIEW_DISTANCE", "render", "view_distance") is { Length: > 0 } v ? ParseViewDistance(v) : Ms2.Formats.Options.ViewDistanceOptions.DefaultPercent;
        set => viewDistance = Ms2.Formats.Options.ViewDistanceOptions.Clamp(value);
    }
    static int ParseViewDistance(string v)
    {
        int pct = Ms2.Formats.Options.ViewDistanceOptions.Parse(v, out bool known);
        return known ? pct : Unknown("view_distance", v, "100..500 or max", Ms2.Formats.Options.ViewDistanceOptions.DefaultPercent, pct);
    }
    static int? viewDistance;

    /// <summary>The environment variable that overrides the [render]/[game] option <paramref name="key"/> (the flags' getters read
    /// it through <see cref="RenderFlag"/>); null when <paramref name="key"/> is not one (fsr and hdr nits are values, not flags, but are locked the same way).</summary>
    public static string RenderFlagEnv(string key) => key switch
    {
        "day_night" => "MS2_DAY_NIGHT",
        "hdr_output" => "MS2_HDR_OUTPUT",
        "ui_native_res" => "MS2_UI_NATIVE_RES",
        "hdr_peak_nits" => "MS2_HDR_PEAK_NITS",
        "hdr_paper_white_nits" => "MS2_HDR_PAPER_WHITE_NITS",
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
        "screenshot_details" => "MS2_SCREENSHOT_DETAILS",
        "screenshot_map_name" => "MS2_SCREENSHOT_MAP_NAME",
        "screenshot_shift_no_ui" => "MS2_SCREENSHOT_SHIFT_NO_UI",
        "frame_limit" => "MS2_FRAME_LIMIT",
        "bg_frame_limit_on" => "MS2_BG_FRAME_LIMIT_ON",
        "bg_frame_limit" => "MS2_BG_FRAME_LIMIT",
        "bg_volume" => "MS2_BG_VOLUME",
        "combat_volume" => "MS2_COMBAT_VOLUME",
        "night_mode" => "MS2_NIGHT_MODE",
        "master_limiter" => "MS2_MASTER_LIMITER",
        "soft_volume_steps" => "MS2_SOFT_VOLUME_STEPS",
        "music_short_pause" => "MS2_MUSIC_SHORT_PAUSE",
        "other_volume" => "MS2_OTHER_VOLUME",
        "ui_scale" => "MS2_UI_SCALE",
        "camera_fov" => "MS2_CAMERA_FOV",
        "camera_zoom_max" => "MS2_CAMERA_ZOOM_MAX",
        "camera_smooth_collision" => "MS2_CAMERA_SMOOTH_COLLISION",
        "camera_smooth_follow" => "MS2_CAMERA_SMOOTH_FOLLOW",
        "camera_zoom_no_stop" => "MS2_CAMERA_ZOOM_NO_STOP",
        "camera_mouse_sensitivity" => "MS2_CAMERA_MOUSE_SENSITIVITY",
        "camera_mouse_invert_y" => "MS2_CAMERA_MOUSE_INVERT_Y",
        "camera_pad_sensitivity" => "MS2_CAMERA_PAD_SENSITIVITY",
        "camera_pad_invert_y" => "MS2_CAMERA_PAD_INVERT_Y",
        "pad_dead_zone" => "MS2_PAD_DEAD_ZONE",
        "cursor_size" => "MS2_CURSOR_SIZE",
        "audio_device" => "MS2_AUDIO_DEVICE",
        "audio_mono" => "MS2_AUDIO_MONO",
        "pad_rumble_strength" => "MS2_PAD_RUMBLE_STRENGTH",
        "hud_max_aspect" => "MS2_HUD_MAX_ASPECT",
        "view_distance" => "MS2_VIEW_DISTANCE",
        "handheld_preset" => "MS2_HANDHELD_PRESET",
        "idle_frame_cap" => "MS2_IDLE_FRAME_CAP",
        _ => null,
    };

    /// <summary>The settings file section ([render] or [game]) that stores <paramref name="key"/>.</summary>
    public static string SectionOfKey(string key) => key switch
    {
        "camera_fov" or "camera_zoom_max" or "camera_smooth_collision" or "camera_smooth_follow" or "camera_zoom_no_stop" or "hud_max_aspect"
            or "camera_mouse_sensitivity" or "camera_mouse_invert_y" or "camera_pad_sensitivity" or "camera_pad_invert_y"
            or "pad_dead_zone" or "pad_rumble_strength" => "game",
        "tooltip_delay" or "cursor_size" => "ui",
        "audio_device" or "audio_mono" => "sound",
        "chat_name_mark" => "chat",
        var k when Ms2.Formats.Options.TouchOptions.IsKey(k) => Ms2.Formats.Options.TouchOptions.Section,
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

    /// <summary>The <see cref="Source"/> of a non-render config flag under <paramref name="section"/>/<paramref name="key"/>.</summary>
    public static Source SourceOfCfgFlag(string section, string key)
    {
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey(section, key) ? Source.LocalCfg : Source.Player;
    }

    // ---- [alerts]: tab-out taskbar flash and desktop notifications (Experimental options page) -----------------------

    /// <summary>Flash the taskbar when an alert event occurs while the window is unfocused or minimized (default off).</summary>
    public static bool AlertFlash
    {
        get => alertFlash ??= CfgFlag("alerts", "alert_flash", false);
        set => alertFlash = value;
    }
    static bool? alertFlash;

    /// <summary>Show an OS desktop notification on tab-out alert events (default off; flash only by default).</summary>
    public static bool AlertDesktop
    {
        get => alertDesktop ??= CfgFlag("alerts", "alert_desktop", false);
        set => alertDesktop = value;
    }
    static bool? alertDesktop;

    public static bool AlertWhisper
    {
        get => alertWhisper ??= CfgFlag("alerts", "alert_whisper", true);
        set => alertWhisper = value;
    }
    static bool? alertWhisper;

    public static bool AlertPartyInvite
    {
        get => alertPartyInvite ??= CfgFlag("alerts", "alert_party_invite", true);
        set => alertPartyInvite = value;
    }
    static bool? alertPartyInvite;

    public static bool AlertTradeRequest
    {
        get => alertTradeRequest ??= CfgFlag("alerts", "alert_trade_request", true);
        set => alertTradeRequest = value;
    }
    static bool? alertTradeRequest;

    /// <summary>The trade summary box before the final trade confirm (TradeSummary); on by default.</summary>
    public static bool TradeSummary
    {
        get => tradeSummary ??= CfgFlag("trade", "trade_summary", true);
        set => tradeSummary = value;
    }
    static bool? tradeSummary;

    public static bool AlertReadyCheck
    {
        get => alertReadyCheck ??= CfgFlag("alerts", "alert_ready_check", true);
        set => alertReadyCheck = value;
    }
    static bool? alertReadyCheck;

    public static bool AlertGuildInvite
    {
        get => alertGuildInvite ??= CfgFlag("alerts", "alert_guild_invite", true);
        set => alertGuildInvite = value;
    }
    static bool? alertGuildInvite;

    public static bool AlertOwnDeath
    {
        get => alertOwnDeath ??= CfgFlag("alerts", "alert_own_death", true);
        set => alertOwnDeath = value;
    }
    static bool? alertOwnDeath;

    public static bool AlertChatName
    {
        get => alertChatName ??= CfgFlag("alerts", "alert_chat_name", true);
        set => alertChatName = value;
    }
    static bool? alertChatName;

    // ---- [privacy]: streamer mode (Experimental options page) ------------------------------------------------------

    /// <summary>Raised when <see cref="StreamerMode"/> changes value so open UI and name tags update at once.</summary>
    public static event System.Action<bool> StreamerModeChanged;

    /// <summary>Hides player names, whisper/guild chat text, and login/character server info on screen (default off).</summary>
    public static bool StreamerMode
    {
        get => streamerMode ??= CfgFlag("privacy", "streamer_mode", false);
        set
        {
            bool prev = StreamerMode;
            streamerMode = value;
            if (prev != value) StreamerModeChanged?.Invoke(value);
        }
    }
    static bool? streamerMode;

    // ---- [updates]: daily GitHub release check (Experimental options page) -----------------------------------------

    /// <summary>Check GitHub releases at launcher/login start, at most once per day (opt-in, default off).</summary>
    public static bool UpdateCheck
    {
        get => updateCheck ??= CfgFlag("updates", "update_check", false);
        set => updateCheck = value;
    }
    static bool? updateCheck;

    /// <summary>Snapshot of the current tab-out alert switches.</summary>
    public static Ms2.Formats.Options.TabOutAlertConfig TabOutAlertConfig() => new(
        Flash: AlertFlash,
        DesktopNotify: AlertDesktop,
        Whisper: AlertWhisper,
        PartyInvite: AlertPartyInvite,
        TradeRequest: AlertTradeRequest,
        ReadyCheck: AlertReadyCheck,
        GuildInvite: AlertGuildInvite,
        OwnDeath: AlertOwnDeath,
        ChatName: AlertChatName);

    /// <summary>
    /// Clears cached <c>user://settings.cfg</c> values after an import so subsequent reads reflect the restored file,
    /// notifies listeners if live flags (such as Streamer Mode) changed, and reapplies live renderer settings.
    /// Maintenance note: whenever a new cached static field is added to <see cref="Settings"/>, reset it here too so
    /// Settings Import refreshes it without requiring a restart.
    /// </summary>
    public static void ReloadFromDisk()
    {
        bool prevStreamer = StreamerMode;
        int prevMonitor = Monitor;
        var prevPadPromptStyle = PadPromptStyle;
        nativeNpc = null;
        nativeMeshes = null;
        bakedRemote = null;
        rtShadows = null;
        rtAo = null;
        pathTracingNext = null;
        ptRayReconstruction = null;
        ptRrUpscale = null;
        ptEffectGlow = null;
        fsr = null;
        fsrSharpness = null;
        anisotropic = null;
        screenAa = null;
        handheldPreset = null;
        idleFrameCap = null;
        frameLimit = null;
        bgFrameLimitOn = null;
        bgFrameLimit = null;
        bgVolume = null;
        combatVolume = null;
        nightMode = null;
        masterLimiter = null;
        softVolumeSteps = null;
        musicShortPause = null;
        headphoneSpatialAudio = null;
        otherVolume = null;
        uiScale = null;
        cameraFovOffset = null;
        cameraZoomMax = null;
        cameraMouseSensitivity = null;
        cameraPadSensitivity = null;
        cameraMouseInvertY = null;
        cameraPadInvertY = null;
        padDeadZone = null; padRumbleStrength = null;
        cameraSmoothCollision = null; cameraSmoothFollow = null; cameraZoomNoStop = null;
        quickPropFade = null; smoothCameraSwitch = null; smoothCameraCuts = null; mountGlideCamera = null;
        hudMaxAspect = null;
        viewDistance = null;
        dayNight = null;
        lampShadows = null;
        nightBrightness = null;
        hdrOutput = null;
        uiNativeRes = null;
        hdrPeakNits = null;
        hdrPaperWhiteNits = null;
        monitor = null;
        rememberUtilityPanels = null;
        classicSystemBanners = null;
        menuButtonLabels = -1;
        minimapTabToggle = null;
        minimapWheelZoom = null;
        windowEdgeSnap = null;
        windowAnimation = null;
        uiScrollSpeed = null;
        padPromptStyle = null;
        padDefault = null;
        originalRewardToasts = null;
        originalInventory = null;
        worldMapZoomGlide = null;
        msgBoxCloseFade = null;
        msgBoxKeyHints = null;
        frameRateLoss = null;
        talkFast = null;
        talkSingleClick = null;
        systemCursor = null;
        audioDevice = null;
        audioMono = null;
        cursorSize = null;
        tooltipDelay = null;
        tts = null;
        ttsNotices = null;
        ttsChat = null;
        ttsVoice = null;
        ttsRate = null;
        readableFont = null;
        textSize = null;
        reduceFlashing = null;
        reduceUiMotion = null;
        screenReader = null;
        UiFontRevision++;
        discordPresence = null;
        discordHideMap = null;
        discordLargeImage = null;
        ReloadCombatOptions();
        ReloadMovementOptions();
        screenshotPng = null;
        screenshotDetails = null;
        screenshotMapName = null;
        screenshotShiftNoUi = null;
        photoModeRadius = null;
        damageTextScale = null;
        colourBlind = -1;
        originalHitShake = null;
        responsiveRope = null;
        voidFallFade = null;
        padRadial = null;
        ReloadTouchOptions();
        alertFlash = null;
        alertDesktop = null;
        alertWhisper = null;
        alertPartyInvite = null;
        alertTradeRequest = null;
        tradeSummary = null;
        alertReadyCheck = null;
        alertGuildInvite = null;
        alertOwnDeath = null;
        alertChatName = null;
        streamerMode = null;
        updateCheck = null;
        ReloadChatOptions();
        ReloadCameraShakeStrength();

        bool nextStreamer = StreamerMode;
        if (prevStreamer != nextStreamer) StreamerModeChanged?.Invoke(nextStreamer);
        if (prevPadPromptStyle != PadPromptStyle) NotifyPadPromptStyleChanged();
        RendererSettings.ApplyFsr();
        RendererSettings.ApplyAnisotropic();
        RendererSettings.ApplyScreenAa();
        RendererSettings.ApplyFrameLimit();
        RendererSettings.ApplyColourBlind();
        Ui.ScreenReaderLayer.Sync();
        RendererSettings.ApplyEffectOpacity();
        global::Ms2Godot.HdrOutput.Apply();
        SoundBuses.ApplyCombatVolume();
        global::Ms2Godot.NightMode.Apply();
        global::Ms2Godot.MasterLimiter.Apply();
        SoundBuses.ApplySoftVolumeSteps();
        ScreenMode.ApplyUiNativeRes();
        GameTts.ApplySettings();
        SoundBuses.ApplyBackgroundAudio();
        AudioOutput.Apply();
        SoundBuses.ApplySpatialAudio();
        SoundBuses.ApplyOtherPlayersAudio();
        Ui.UiScale.SetExtraScale(UiScale);
        Ui.UiScale.SetHudMaxAspect(HudMaxAspect);
        Ui.MouseCursorLayer.Instance?.ApplySystemCursor();
        Ui.MouseCursorLayer.Instance?.ApplyCursorSize();
        Ms2.Ui.TooltipDelay.Mode = TooltipDelay;
        Field.Active?.ApplyExperimentalCamera();
        Net.CameraShakes.SyncOption();
        World.VoidFallFadeLayer.Current?.ApplyOption();
        Field.Active?.ApplyViewDistance();
        int nextMonitor = Monitor;
        if (prevMonitor != nextMonitor) ScreenMode.SetMonitor(nextMonitor);
        NotifyChatOptionsChanged();
        NotifyCombatOptionsChanged();
        NotifyMinimapOptionsChanged();
        NotifyWorldMapZoomGlideChanged();
        NotifyMenuButtonLabelsChanged();
        if (Ms2.Ui.Hud.MessageBoxQueue.Layer is { } messageBox)
        {
            messageBox.CloseFade = MsgBoxCloseFade;
            messageBox.KeyHints = MsgBoxKeyHints;
        }
        global::Ms2Godot.DiscordPresence.ApplySettings();
    }

    static bool CfgFlag(string section, string key, bool otherwise)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return otherwise;
    }

    /// <summary>The first-run quick setup's state (<see cref="Ms2.Ui.QuickSetupPlan"/>): <c>[client] quick_setup</c> in
    /// <c>user://settings.cfg</c>, "pending" after the first Start, "done" once finished or skipped, empty on installs from
    /// before it. Read from the file each time (twice per launch).</summary>
    public static string QuickSetupState
    {
        get
        {
            var cfg = new ConfigFile();
            return SettingsFile.Read(cfg, UserConfig) && cfg.HasSectionKey(Ms2.Ui.QuickSetupPlan.Section, Ms2.Ui.QuickSetupPlan.Key)
                ? cfg.GetValue(Ms2.Ui.QuickSetupPlan.Section, Ms2.Ui.QuickSetupPlan.Key).AsString()
                : "";
        }
    }

    /// <summary>Writes <see cref="QuickSetupState"/>.</summary>
    public static Error SaveQuickSetupState(string state)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue(Ms2.Ui.QuickSetupPlan.Section, Ms2.Ui.QuickSetupPlan.Key, state ?? "");
        return file.Save();
    }

    /// <summary>The newest version of the notes the player has seen (<see cref="Ms2.Ui.Launch.WhatsNew"/>): <c>[client] news_seen</c>
    /// in <c>user://settings.cfg</c>, empty when it names none. Read from the file each time (once per launch).</summary>
    public static string NewsSeen
    {
        get
        {
            var cfg = new ConfigFile();
            return SettingsFile.Read(cfg, UserConfig) && cfg.HasSectionKey(Ms2.Ui.Launch.WhatsNew.Section, Ms2.Ui.Launch.WhatsNew.Key)
                ? cfg.GetValue(Ms2.Ui.Launch.WhatsNew.Section, Ms2.Ui.Launch.WhatsNew.Key).AsString()
                : "";
        }
    }

    /// <summary>Writes <see cref="NewsSeen"/>.</summary>
    public static Error SaveNewsSeen(string version)
    {
        var file = SettingsFile.Open();
        file.Config.SetValue(Ms2.Ui.Launch.WhatsNew.Section, Ms2.Ui.Launch.WhatsNew.Key, version ?? "");
        return file.Save();
    }

    /// <summary>
    /// Whether a character with no option file yet starts with the game pad on (the quick setup's controls page; the
    /// client starts every new character on keyboard and mouse, defaultcharacteroption.xml, which stays the default).
    /// <c>MS2_PAD_DEFAULT</c> or <c>[input] pad_default</c> in <c>res://local.cfg</c> / <c>user://settings.cfg</c>.
    /// </summary>
    public static bool PadDefault
    {
        get => padDefault ??= Flag("MS2_PAD_DEFAULT", "input", "pad_default", false);
        set => padDefault = value;
    }
    static bool? padDefault;

    /// <summary>Sets <see cref="PadDefault"/> and writes <c>[input] pad_default</c> to <c>user://settings.cfg</c>.</summary>
    public static Error SavePadDefault(bool on)
    {
        PadDefault = on;
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("input", "pad_default", on);
        return file.Save();
    }

    /// <summary>A ray tracing switch (RT shadows and AO, the path tracer and its DLSS denoiser): off by default, and always off
    /// on Android, whose GPUs have no ray tracing pipelines here and where the denoiser plugin is never built.</summary>
    static bool RayTracingFlag(string key) => !OperatingSystem.IsAndroid() && RenderFlag(key, false);

    static bool RenderFlag(string key, bool otherwise) =>
        Flag(RenderFlagEnv(key) ?? throw new System.ArgumentException("no [render] flag " + key), "render", key, otherwise);

    static bool Flag(string env, string section, string key, bool otherwise)
    {
        var v = System.Environment.GetEnvironmentVariable(env);
        if (!string.IsNullOrEmpty(v)) return v == "1" || v.Equals("true", System.StringComparison.OrdinalIgnoreCase);
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            if (path == UserConfig && section == "render" && Ms2.Formats.Options.HandheldPreset.Holds(key) && HandheldPresetOn)
                return HandheldText(key) == "true";
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return otherwise;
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

    static bool? chatTimestampsEnabled, chatTimestampSeconds, chatCopy, chatLogFile, chatWebLinks;

    /// <summary>Whether right-clicking a chat line or player name offers a Copy entry ([chat] copy; off by default).</summary>
    public static bool ChatCopy
    {
        get => chatCopy ??= CfgBool("chat", "copy", false);
        set => chatCopy = value;
    }

    /// <summary>Whether http and https addresses in players' chat lines are links that ask before opening the system
    /// browser (Ms2.Ui.Hud.ChatWebLinks; [chat] web_links; on by default, off draws them as the client does: plain text).</summary>
    public static bool ChatWebLinks
    {
        get => chatWebLinks ??= CfgBool("chat", "web_links", true);
        set => chatWebLinks = value;
    }

    /// <summary>How the player's own name is marked in other players' chat lines (Ms2.Ui.Hud.ChatNameMark: off, name, line;
    /// [chat] chat_name_mark; the name by default, off draws the lines as the client does).</summary>
    public static int ChatNameMark
    {
        get => chatNameMark ??= Ms2.Ui.Hud.ChatNameMark.Parse(CfgText("chat", "chat_name_mark"));
        set => chatNameMark = value;
    }
    static int? chatNameMark;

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
        if (!SettingsFile.Read(cfg, path)) return;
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
        chatWebLinks = null;
        chatNameMark = null;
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
            "chat_web_links" => local.HasSectionKey("chat", "web_links") ? Source.LocalCfg : Source.Player,
            "chat_name_mark" => local.HasSectionKey("chat", "chat_name_mark") ? Source.LocalCfg : Source.Player,
            _ => throw new System.ArgumentException("no [chat] option " + key),
        };
    }

    // ---- [camera] feel options (Experimental page, Camera; saved in user://settings.cfg, live on the next frame) ------

    /// <summary>The quick camera fade of the props in front of the player (world/FieldFade, Ms2.Ui.PropFadeTiming): tested
    /// sooner while the view moves, a shorter fade that turns either way from the alpha shown. On by default; off is the
    /// original's 300 ms test and 300 ms fades. [camera] quick_prop_fade in local.cfg or user://settings.cfg.</summary>
    public static bool QuickPropFade
    {
        get => quickPropFade ??= CfgBool("camera", "quick_prop_fade", true);
        set => quickPropFade = value;
    }
    static bool? quickPropFade;

    /// <summary>The softened trigger camera switches (Ms2.Ui.CameraSwitchBlend): an auto local camera is left 40 units past
    /// the edge it starts at (no flicker on the edge), and the boss camera blends between the boss and the player across
    /// its detach distance instead of jumping. On by default; off is the original. [camera] smooth_camera_switch.</summary>
    public static bool SmoothCameraSwitch
    {
        get => smoothCameraSwitch ??= CfgBool("camera", "smooth_camera_switch", true);
        set => smoothCameraSwitch = value;
    }
    static bool? smoothCameraSwitch;

    /// <summary>A trigger, local or reset camera ending back to the follow camera moves there over 0.3 s instead of the
    /// original's cut. Off by default (the original). [camera] smooth_camera_cuts.</summary>
    public static bool SmoothCameraCuts
    {
        get => smoothCameraCuts ??= CfgBool("camera", "smooth_camera_cuts", false);
        set => smoothCameraCuts = value;
    }
    static bool? smoothCameraCuts;

    /// <summary>The follow camera frames a tall mount and a glide (MountGlideFraming): a little farther back, the look point
    /// raised on a tall mount and the view a little steeper on a glide, never past the farthest manual zoom. Off by
    /// default (the original's framing). [camera] mount_glide_camera.</summary>
    public static bool MountGlideCamera
    {
        get => mountGlideCamera ??= CfgBool("camera", "mount_glide_camera", false);
        set => mountGlideCamera = value;
    }
    static bool? mountGlideCamera;

    // ---- [combat] quality-of-life options (saved in user://settings.cfg, live on next frame) ------------------------

    /// <summary>When true, hit NPCs use the original per-frame random jitter (CNpcVibrate::Update @0x14108e300); false
    /// (default) uses framerate-independent damped oscillation. [combat] original_hit_shake in local.cfg or
    /// user://settings.cfg.</summary>
    public static bool OriginalHitShake
    {
        get => originalHitShake ??= CfgBool("combat", "original_hit_shake", false);
        set => originalHitShake = value;
    }
    static bool? originalHitShake;

    /// <summary>When true, an own hit's spark, flash and shake play at the local hit check on a living enemy instead of when
    /// the server's SkillDamage comes back (not in the original client; cosmetic only, the server's numbers still decide, and
    /// the hit sound plays at the check in both); the reply then shows only the numbers, HP and kill. False (default) is the
    /// original timing. [combat] instant_hit_feedback in local.cfg or user://settings.cfg.</summary>
    public static bool InstantHitFeedback
    {
        get => instantHitFeedback ??= CfgBool("combat", "instant_hit_feedback", false);
        set => instantHitFeedback = value;
    }
    static bool? instantHitFeedback;

    // ---- [movement]: movement feel options (Camera options tab, Movement section) ------------------------------------

    /// <summary>When true (default), a walk on the ground keeps its feet on stairs and slopes going down instead of leaving
    /// the ground on most frames (not in the original client; the jump then works on every step). A drop deeper than the step
    /// offset falls as before. [movement] ground_snap in local.cfg or user://settings.cfg; false is the original.</summary>
    public static bool GroundSnap
    {
        get => groundSnap ??= CfgBool("movement", "ground_snap", true);
        set => groundSnap = value;
    }
    static bool? groundSnap;

    /// <summary>When true, a jump that bumps a ceiling while rising starts its fall on the next frame instead of the body
    /// pressing on the ceiling until the jump curve passes its apex (not in the original client). The apex and the clock the
    /// ladder grab and landing read stay the client's. Default false = the original. [movement] ceiling_bump in local.cfg or
    /// user://settings.cfg.</summary>
    public static bool CeilingBump
    {
        get => ceilingBump ??= CfgBool("movement", "ceiling_bump", false);
        set => ceilingBump = value;
    }
    static bool? ceilingBump;

    /// <summary>When true (default), the own pc's model and the follow camera's target go over a stair step along a smooth
    /// curve instead of jumping its height in one frame (not in the original client; Ms2.Formats.World.StairSmooth). Visual
    /// only: the body, its collision and the position sent to the server are untouched. [movement] stair_smooth in local.cfg
    /// or user://settings.cfg; false is the original.</summary>
    public static bool StairSmooth
    {
        get => stairSmooth ??= CfgBool("movement", "stair_smooth", true);
        set => stairSmooth = value;
    }
    static bool? stairSmooth;

    /// <summary>Whether enemy ground AoE telegraphs (OwnerKind 5/6, onGround) project onto stepped terrain with a
    /// detonation fill ring ([combat] aoe_telegraph_projection in local.cfg or user://settings.cfg;
    /// MS2_AOE_TELEGRAPH_PROJECTION overrides; off by default).</summary>
    public static bool AoeTelegraphProjection
    {
        get
        {
            if (aoeTelegraphProjection < 0)
                aoeTelegraphProjection = Flag("MS2_AOE_TELEGRAPH_PROJECTION", "combat", "aoe_telegraph_projection", false) ? 1 : 0;
            return aoeTelegraphProjection != 0;
        }
        set => aoeTelegraphProjection = value ? 1 : 0;
    }
    static int aoeTelegraphProjection = -1;

    /// <summary>The environment variable that overrides the [combat] option <paramref name="key"/>, or null.</summary>
    public static string CombatOptionEnv(string key) => key switch
    {
        "aoe_telegraph_projection" => "MS2_AOE_TELEGRAPH_PROJECTION",
        _ => null,
    };

    // ---- [camera] port extensions (saved in user://settings.cfg so GameOption.xml stays client-compatible) ----------

    /// <summary>Camera shake strength in percent (0..150, default 100 = original client amplitude). Stored in
    /// [camera] shake_strength in res://local.cfg or user://settings.cfg (MS2_CAMERA_SHAKE_STRENGTH overrides).
    /// Paired with GameOption.xml's camera/@vibrateEffect bool: when vibrateEffect is false, effective strength is 0%
    /// while this keeps the last non-zero strength (default 100) to restore when turned back on.</summary>
    public static int CameraShakeStrength
    {
        get
        {
            if (cameraShakeStrength < 0)
                cameraShakeStrength = Text("MS2_CAMERA_SHAKE_STRENGTH", "camera", "shake_strength") is { Length: > 0 } v
                    ? ParseCameraShakeStrength(v)
                    : Ms2.Formats.Options.CameraOptions.DefaultVibrateStrength;
            return cameraShakeStrength;
        }
        set => cameraShakeStrength = Ms2.Formats.Options.CameraOptions.ClampVibrateStrength(value);
    }
    static int cameraShakeStrength = -1;
    static int ParseCameraShakeStrength(string v)
    {
        int pct = Ms2.Formats.Options.CameraOptions.ParseVibrateStrength(v, out bool known);
        return known ? pct : Unknown("shake_strength", v, "0 to 150", Ms2.Formats.Options.CameraOptions.DefaultVibrateStrength, pct);
    }

    /// <summary>Sets <see cref="CameraShakeStrength"/> and writes [camera] shake_strength to user://settings.cfg.</summary>
    public static Error SaveCameraShakeStrength(int percent)
    {
        CameraShakeStrength = percent;
        var file = SettingsFile.Open();
        var cfg = file.Config;
        cfg.SetValue("camera", "shake_strength", CameraShakeStrength);
        return file.Save();
    }

    /// <summary>Clears cached camera shake strength so the next read reloads from user://settings.cfg (used by checks).</summary>
    internal static void ReloadCameraShakeStrength() => cameraShakeStrength = -1;

    /// <summary>Where <see cref="CameraShakeStrength"/> comes from: Environment when MS2_CAMERA_SHAKE_STRENGTH is set,
    /// LocalCfg when res://local.cfg sets [camera] shake_strength, else Player.</summary>
    public static Source SourceOfCameraShakeStrength()
    {
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_CAMERA_SHAKE_STRENGTH"))) return Source.Environment;
        var path = ProjectSettings.GlobalizePath("res://local.cfg");
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return Source.Player;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("camera", "shake_strength") ? Source.LocalCfg : Source.Player;
    }

    /// <summary>The first [section] key as a bool in res://local.cfg, then user://settings.cfg; null when neither has it.</summary>
    static bool? CfgBoolOrNull(string section, string key)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return null;
    }

    static bool CfgBool(string section, string key, bool otherwise)
    {
        foreach (var path in new[] { "res://local.cfg", UserConfig })
        {
            var cfg = new ConfigFile();
            if (!SettingsFile.Read(cfg, path) || !cfg.HasSectionKey(section, key)) continue;
            return cfg.GetValue(section, key).AsBool();
        }
        return otherwise;
    }

    // ---- [combat] feel & readability options (Experimental -> Combat, stored in user://settings.cfg under [combat]) -

    /// <summary>Raised when a [combat] option is saved in Experimental options so live HUD/combat components apply it at once.</summary>
    public static event System.Action CombatOptionsChanged;
    internal static void NotifyCombatOptionsChanged() => CombatOptionsChanged?.Invoke();

    /// <summary>Progressive low-HP vignette urgency mode: Off (default, original flat alpha), Pulse, or PulseAudio.
    /// [combat] low_hp_urgency in res://local.cfg or user://settings.cfg. Applies at once.</summary>
    public static Ms2.Formats.Options.CombatOptions.LowHpUrgencyMode LowHpUrgency
    {
        get
        {
            if (lowHpUrgency < 0)
                lowHpUrgency = (int)(CfgText("combat", "low_hp_urgency") is { Length: > 0 } v
                    ? ParseLowHpUrgency(v) : Ms2.Formats.Options.CombatOptions.LowHpUrgencyMode.Off);
            return (Ms2.Formats.Options.CombatOptions.LowHpUrgencyMode)lowHpUrgency;
        }
        set => lowHpUrgency = (int)value;
    }
    static int lowHpUrgency = -1;
    internal static Ms2.Formats.Options.CombatOptions.LowHpUrgencyMode ParseLowHpUrgency(string v)
    {
        var m = Ms2.Formats.Options.CombatOptions.ParseLowHpUrgency(v, out var known);
        return known ? m : Unknown("low_hp_urgency", v, "off, pulse or pulse_audio", "off", m);
    }

    /// <summary>Whether buff and debuff icons gently pulse under 3s left ([combat] buff_expiring_pulse; off by default).</summary>
    public static bool BuffExpiringPulse
    {
        get => buffExpiringPulse ??= CfgBool("combat", "buff_expiring_pulse", false);
        set => buffExpiringPulse = value;
    }
    static bool? buffExpiringPulse;

    /// <summary>Optional 3-way boss debuff filter override: Default (Status tab), All, MineOnly, or MineAndRaid.
    /// [combat] boss_debuff_filter in res://local.cfg or user://settings.cfg. Applies at once.</summary>
    public static Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode BossDebuffFilter
    {
        get
        {
            if (bossDebuffFilter < 0)
                bossDebuffFilter = (int)(CfgText("combat", "boss_debuff_filter") is { Length: > 0 } v
                    ? ParseBossDebuffFilter(v) : Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode.Default);
            return (Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode)bossDebuffFilter;
        }
        set => bossDebuffFilter = (int)value;
    }
    static int bossDebuffFilter = -1;
    internal static Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode ParseBossDebuffFilter(string v)
    {
        var m = Ms2.Formats.Options.CombatOptions.ParseBossDebuffFilter(v, out var known);
        return known ? m : Unknown("boss_debuff_filter", v, "default, all, mine or raid", "default", m);
    }

    /// <summary>Upper target HP bar format ([combat] boss_hp_format: "compact_percent" default, "commas_percent", or "raw").</summary>
    public static Ms2.Formats.Options.BossHpFormat BossHpFormat
    {
        get
        {
            if (bossHpFormat < 0)
                bossHpFormat = (int)(CfgText("combat", "boss_hp_format") is { Length: > 0 } v
                    ? ParseBossHpFormat(v) : Ms2.Formats.Options.BossHpFormat.CompactPercent);
            return (Ms2.Formats.Options.BossHpFormat)bossHpFormat;
        }
        set => bossHpFormat = (int)value;
    }
    static int bossHpFormat = -1;
    internal static Ms2.Formats.Options.BossHpFormat ParseBossHpFormat(string v)
    {
        var f = Ms2.Formats.Options.CombatNumberOptions.ParseBossHpFormat(v, out var known);
        return known ? f : Unknown("boss_hp_format", v, "compact_percent, commas_percent or raw", "compact_percent", f);
    }

    /// <summary>Floating damage number digit format ([combat] damage_number_format: "original" default, "grouped", or "compact").</summary>
    public static Ms2.Formats.Options.DamageNumberFormat DamageNumberFormat
    {
        get
        {
            if (damageNumberFormat < 0)
                damageNumberFormat = (int)(CfgText("combat", "damage_number_format") is { Length: > 0 } v
                    ? ParseDamageNumberFormat(v) : Ms2.Formats.Options.DamageNumberFormat.Original);
            return (Ms2.Formats.Options.DamageNumberFormat)damageNumberFormat;
        }
        set => damageNumberFormat = (int)value;
    }
    static int damageNumberFormat = -1;
    internal static Ms2.Formats.Options.DamageNumberFormat ParseDamageNumberFormat(string v)
    {
        var f = Ms2.Formats.Options.CombatNumberOptions.ParseDamageNumberFormat(v, out var known);
        return known ? f : Unknown("damage_number_format", v, "original, grouped or compact", "original", f);
    }

    /// <summary>Optional gentle horizontal fan for rapid damage numbers ([combat] damage_number_spread; false by default).</summary>
    public static bool DamageNumberSpread
    {
        get => damageNumberSpread ??= CfgBool("combat", "damage_number_spread", false);
        set => damageNumberSpread = value;
    }
    static bool? damageNumberSpread;

    /// <summary>Optional meso pickup sum ([combat] meso_pickup_sum; false by default = one number per pickup as the original):
    /// a picker's meso pickups within 1.2 s show as one number with their sum (<see cref="Ms2.Ui.Hud.MesoPickupSum"/>).</summary>
    public static bool MesoPickupSum
    {
        get => mesoPickupSum ??= CfgBool("combat", "meso_pickup_sum", false);
        set => mesoPickupSum = value;
    }
    static bool? mesoPickupSum;

    /// <summary>Whether unusable quickslots show distinct visual cues (SP / EP / missing buff / locked) instead of the
    /// original flat gray ([combat] quickslot_unusable_cues in local.cfg or user://settings.cfg; off by default).</summary>
    public static bool QuickslotUnusableCues
    {
        get => quickslotUnusableCues ??= CfgBool("combat", Ms2.Formats.Options.CombatOptions.QuickslotUnusableCuesKey, false);
        set => quickslotUnusableCues = value;
    }
    static bool? quickslotUnusableCues, inactiveBarCooldowns;
    static int? cooldownReadyAlertSeconds;

    /// <summary>Minimum base cooldown in seconds for the cooldown-ready chime and icon pop (0 = off, default; else 5..30;
    /// [combat] cooldown_ready_alert in local.cfg or user://settings.cfg).</summary>
    public static int CooldownReadyAlertSeconds
    {
        get => cooldownReadyAlertSeconds ??= CfgSectionValue("combat", Ms2.Formats.Options.CombatOptions.CooldownReadyAlertKey) is { Length: > 0 } v ? ParseCooldownReadyAlert(v) : 0;
        set => cooldownReadyAlertSeconds = value <= 0 ? 0 : System.Math.Clamp(value, Ms2.Formats.Options.CombatOptions.MinCooldownReadySeconds, Ms2.Formats.Options.CombatOptions.MaxCooldownReadySeconds);
    }

    internal static int ParseCooldownReadyAlert(string v)
    {
        int s = Ms2.Formats.Options.CombatOptions.ParseCooldownReadySeconds(v, out var known);
        return known ? s : Unknown("combat", Ms2.Formats.Options.CombatOptions.CooldownReadyAlertKey, v, "off or 5..30", "off", s);
    }

    /// <summary>Whether a compact strip displays ticking cooldowns for skills bound on inactive quickslot pages
    /// ([combat] inactive_bar_cooldowns in local.cfg or user://settings.cfg; off by default).</summary>
    public static bool InactiveBarCooldowns
    {
        get => inactiveBarCooldowns ??= CfgBool("combat", Ms2.Formats.Options.CombatOptions.InactiveBarCooldownsKey, false);
        set => inactiveBarCooldowns = value;
    }

    // ---- [movement]: rope and void fall options (Interface -> Movement, Camera -> Camera; off = the original client) ---

    /// <summary>Responsive rope ([movement] responsive_rope in local.cfg or user://settings.cfg; off by default): on a rope
    /// a side key turns at once instead of after the client's 500 ms hold (StateRope::vfunc_8, statemanager.cpp:1360), and
    /// a held Up key takes a rope in reach like a fresh press does. Reach, climb speed and the 100 ms up/down key delay
    /// stay the client's.</summary>
    public static bool ResponsiveRope
    {
        get => responsiveRope ??= CfgBool("movement", "responsive_rope", false);
        set => responsiveRope = value;
    }
    static bool? responsiveRope;

    /// <summary>Pad radial menu ([gamepad] pad_radial in local.cfg or user://settings.cfg; on by default; not in the client):
    /// holding the left stick press outside the pad's cursor mode opens a radial menu of the quick slots past the first bar, emotes and mount
    /// and pet calls (HudScene.PadRadial). Off, the press does what the key table binds it to, as the client.</summary>
    public static bool PadRadial
    {
        get => padRadial ??= CfgBool("gamepad", "pad_radial", true);
        set => padRadial = value;
    }
    static bool? padRadial;

    // ---- [touch] the on-screen controls (HudScene.Touch; not in the client) -

    /// <summary>Goes up on every change of a [touch] option, so the controls read them again.</summary>
    public static int TouchRevision { get; private set; }

    /// <summary>When the on-screen controls show ([touch] touch_mode): auto (a touch device), on or off.</summary>
    public static Ms2.Formats.Options.TouchOptions.Mode TouchMode
    {
        get => touchMode ??= Ms2.Formats.Options.TouchOptions.ParseMode(CfgText("touch", "touch_mode"));
        set { touchMode = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.Mode? touchMode;

    /// <summary>The windows' form for fingers ([touch] touch_windows): auto (by the device and its screen), on (as on a phone) or
    /// off (as on a PC). A window reads it when it opens.</summary>
    public static Ms2.Formats.Options.TouchOptions.Mode TouchWindows
    {
        get => touchWindows ??= Ms2.Formats.Options.TouchOptions.ParseMode(CfgText("touch", "touch_windows"));
        set { touchWindows = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.Mode? touchWindows;

    /// <summary>The buttons' size in percent ([touch] touch_size).</summary>
    public static int TouchSize
    {
        get => touchSize ??= TouchNumber("touch_size", Ms2.Formats.Options.TouchOptions.SizeDefault, Ms2.Formats.Options.TouchOptions.SizeMin, Ms2.Formats.Options.TouchOptions.SizeMax);
        set { touchSize = Ms2.Formats.Options.TouchOptions.Snap(value, Ms2.Formats.Options.TouchOptions.SizeMin, Ms2.Formats.Options.TouchOptions.SizeMax, Ms2.Formats.Options.TouchOptions.SizeStep); TouchRevision++; }
    }
    static int? touchSize;

    /// <summary>The buttons' opacity in percent ([touch] touch_opacity).</summary>
    public static int TouchOpacity
    {
        get => touchOpacity ??= TouchNumber("touch_opacity", Ms2.Formats.Options.TouchOptions.OpacityDefault, Ms2.Formats.Options.TouchOptions.OpacityMin, Ms2.Formats.Options.TouchOptions.OpacityMax);
        set { touchOpacity = Ms2.Formats.Options.TouchOptions.Snap(value, Ms2.Formats.Options.TouchOptions.OpacityMin, Ms2.Formats.Options.TouchOptions.OpacityMax, Ms2.Formats.Options.TouchOptions.OpacityStep); TouchRevision++; }
    }
    static int? touchOpacity;

    /// <summary>The stick on the right and the skills on the left ([touch] touch_left_handed).</summary>
    public static bool TouchLeftHanded
    {
        get => touchLeftHanded ??= CfgBool("touch", "touch_left_handed", false);
        set { touchLeftHanded = value; TouchRevision++; }
    }
    static bool? touchLeftHanded;

    /// <summary>The corner of the game menu's icons ([touch] touch_menu_side): 0 the stick's, 1 the skill buttons'.</summary>
    public static Ms2.Formats.Options.TouchOptions.MenuSide TouchMenuSide
    {
        get => touchMenuSide ??= (Ms2.Formats.Options.TouchOptions.MenuSide)TouchNumber("touch_menu_side", 0, 0, 1);
        set { touchMenuSide = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.MenuSide? touchMenuSide;

    /// <summary>The quest tracker and the party frames as one small panel ([touch] touch_compact): 0 on a phone, 1 always, 2 never.</summary>
    public static Ms2.Formats.Options.TouchOptions.Mode TouchCompact
    {
        get => touchCompact ??= (Ms2.Formats.Options.TouchOptions.Mode)TouchNumber("touch_compact", 0, 0, 2);
        set { touchCompact = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.Mode? touchCompact;

    /// <summary>What the player left open in the small panel: the quest list and a mission's goals ([touch] compact_quests_open,
    /// compact_mission_open in user://settings.cfg).</summary>
    public static (bool List, bool Goals) ReadCompactPanel()
    {
        var cfg = new ConfigFile();
        if (!SettingsFile.Read(cfg, UserConfig)) return (false, false);
        return (cfg.GetValue("touch", "compact_quests_open", false).AsBool(), cfg.GetValue("touch", "compact_mission_open", false).AsBool());
    }

    public static void SaveCompactPanel(bool list, bool goals)
    {
        var file = SettingsFile.Open();
        file.Config.SetValue("touch", "compact_quests_open", list);
        file.Config.SetValue("touch", "compact_mission_open", goals);
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {UserConfig} compact panel not saved ({err})");
    }

    /// <summary>The skill page stays after a cast instead of going back to the first ([touch] touch_keep_page).</summary>
    public static bool TouchKeepPage
    {
        get => touchKeepPage ??= CfgBool("touch", "touch_keep_page", false);
        set { touchKeepPage = value; TouchRevision++; }
    }
    static bool? touchKeepPage;

    /// <summary>The controls with less on the screen ([touch] touch_compact_controls): 0 on a phone, 1 always, 2 never.</summary>
    public static Ms2.Formats.Options.TouchOptions.Mode TouchCompactControls
    {
        get => touchCompactControls ??= (Ms2.Formats.Options.TouchOptions.Mode)TouchNumber("touch_compact_controls", 0, 0, 2);
        set { touchCompactControls = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.Mode? touchCompactControls;

    /// <summary>The compact controls' skills go faint outside a fight ([touch] touch_fade).</summary>
    public static bool TouchFade
    {
        get => touchFade ??= CfgBool("touch", "touch_fade", true);
        set { touchFade = value; TouchRevision++; }
    }
    static bool? touchFade;

    /// <summary>The compact controls go back to the first skill page 5 seconds after the last skill ([touch] touch_page_return).</summary>
    public static bool TouchPageReturn
    {
        get => touchPageReturn ??= CfgBool("touch", "touch_page_return", false);
        set { touchPageReturn = value; TouchRevision++; }
    }
    static bool? touchPageReturn;

    /// <summary>The compact controls' three lines of help were read ([touch] compact_help_read in user://settings.cfg).</summary>
    public static bool TouchHelpRead
    {
        get
        {
            if (touchHelpRead is { } read) return read;
            var cfg = new ConfigFile();
            touchHelpRead = SettingsFile.Read(cfg, UserConfig) && cfg.GetValue("touch", "compact_help_read", false).AsBool();
            return touchHelpRead.Value;
        }
        internal set => touchHelpRead = value;      // for this run alone
    }
    static bool? touchHelpRead;

    public static void SaveTouchHelpRead()
    {
        touchHelpRead = true;
        var file = SettingsFile.Open();
        file.Config.SetValue("touch", "compact_help_read", true);
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {UserConfig} touch help not saved ({err})");
    }

    /// <summary>A drag on the free field turns the follow camera ([touch] touch_camera_drag); the original's has a fixed direction.</summary>
    public static bool TouchCameraDrag
    {
        get => touchCameraDrag ??= CfgBool("touch", "touch_camera_drag", true);
        set { touchCameraDrag = value; TouchRevision++; }
    }
    static bool? touchCameraDrag;

    /// <summary>The quick slot of small button 0 or 1 ([touch] touch_item1, item2): -1 none, 0 the next slot with an item, else the slot.</summary>
    public static int TouchItem(int i) =>
        touchItem[i] ??= TouchNumber(TouchItemKeys[i], Ms2.Formats.Options.TouchOptions.ItemAuto, Ms2.Formats.Options.TouchOptions.ItemOff, Ms2.Formats.Options.TouchOptions.Slots);
    public static void SetTouchItem(int i, int slot) { touchItem[i] = slot; TouchRevision++; }
    static readonly string[] TouchItemKeys = { "touch_item1", "touch_item2" };
    static readonly int?[] touchItem = new int?[2];

    /// <summary>Whether the chat is one line and a button until it is tapped ([touch] touch_compact_chat): auto (a phone), on or
    /// off. Only with the on-screen controls.</summary>
    public static Ms2.Formats.Options.TouchOptions.Mode TouchCompactChat
    {
        get => touchCompactChat ??= Ms2.Formats.Options.TouchOptions.ParseMode(CfgText("touch", "touch_compact_chat"));
        set { touchCompactChat = value; TouchRevision++; }
    }
    static Ms2.Formats.Options.TouchOptions.Mode? touchCompactChat;

    /// <summary>The place of the chain button ([touch] touch_chain_place): 0 none, else 1 .. 8.</summary>
    public static int TouchChainPlace
    {
        get => touchChainPlace ??= TouchNumber("touch_chain_place", 0, 0, Ms2.Formats.Options.TouchOptions.Places);
        set { touchChainPlace = value; TouchRevision++; }
    }
    static int? touchChainPlace;

    /// <summary>The quick slot of the chain's step 0 .. 3 ([touch] touch_chain1 .. chain4): 0 none.</summary>
    public static int TouchChain(int i) => touchChain[i] ??= TouchNumber(TouchChainKeys[i], 0, 0, Ms2.Formats.Options.TouchOptions.Slots);
    public static void SetTouchChain(int i, int slot) { touchChain[i] = slot; TouchRevision++; }
    static readonly string[] TouchChainKeys = { "touch_chain1", "touch_chain2", "touch_chain3", "touch_chain4" };
    static readonly int?[] touchChain = new int?[Ms2.Formats.Options.TouchOptions.ChainSteps];

    static int TouchNumber(string key, int otherwise, int min, int max) =>
        Ms2.Formats.Options.TouchOptions.ParseNumber(CfgText("touch", key), otherwise, min, max);

    static void ReloadTouchOptions()
    {
        touchMode = null;
        touchWindows = null;
        touchSize = null;
        touchOpacity = null;
        touchChainPlace = null;
        touchLeftHanded = null;
        touchMenuSide = null;
        touchCompact = null;
        touchKeepPage = null;
        touchCompactControls = null;
        touchFade = null;
        touchPageReturn = null;
        touchHelpRead = null;
        touchCameraDrag = null;
        touchCompactChat = null;
        System.Array.Clear(touchItem);
        System.Array.Clear(touchChain);
        TouchRevision++;
    }

    /// <summary>Void fall fade ([movement] void_fall_fade in local.cfg or user://settings.cfg; off by default): a fall off
    /// the map darkens the picture over the last 0.3 s before the fall return's line and clears it after the return warp
    /// (World.VoidFallFadeLayer), where the client cuts to the return point. The fall, its timing and the warp stay the
    /// client's.</summary>
    public static bool VoidFallFade
    {
        get => voidFallFade ??= CfgBool("movement", "void_fall_fade", false);
        set { voidFallFade = value; World.VoidFallFadeLayer.Current?.ApplyOption(); }
    }
    static bool? voidFallFade;

    /// <summary>Whether <paramref name="key"/> is a [combat] option on the Experimental page.</summary>
    public static bool IsCombatOption(string key) =>
        key is "original_hit_shake" or "instant_hit_feedback" or "low_hp_urgency" or "buff_expiring_pulse" or "boss_debuff_filter"
            or "boss_hp_format" or "damage_number_format" or "damage_number_spread" or "meso_pickup_sum"
            or "aoe_telegraph_projection"
            or Ms2.Formats.Options.CombatOptions.QuickslotUnusableCuesKey
            or Ms2.Formats.Options.CombatOptions.CooldownReadyAlertKey
            or Ms2.Formats.Options.CombatOptions.InactiveBarCooldownsKey;

    /// <summary>Where a [combat] option comes from: Environment, LocalCfg when res://local.cfg sets it, else Player.</summary>
    public static Source SourceOfCombatOption(string key)
    {
        if (!IsCombatOption(key)) throw new System.ArgumentException("no [combat] option " + key);
        var env = CombatOptionEnv(key);
        if (env != null && !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(env)))
            return Source.Environment;
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("combat", key) ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Clears cached [combat] values so the next read reloads from user://settings.cfg (used by reload checks).</summary>
    internal static void ReloadCombatOptions()
    {
        originalHitShake = null;
        instantHitFeedback = null;
        aoeTelegraphProjection = -1;
        lowHpUrgency = -1;
        buffExpiringPulse = null;
        bossDebuffFilter = -1;
        bossHpFormat = -1;
        damageNumberFormat = -1;
        damageNumberSpread = null;
        mesoPickupSum = null;
        quickslotUnusableCues = null;
        cooldownReadyAlertSeconds = null;
        inactiveBarCooldowns = null;
        partyEffectOpacity = null;
        otherEffectOpacity = null;
        keepPartySupportZones = null;
    }

    // ---- [movement] input feel options (Interface -> Movement, stored in user://settings.cfg under [movement]) -----

    /// <summary>Holding both keys of an axis: false (default) is the original, left beats right and up beats down; true, the
    /// key pressed last wins (<see cref="Ms2.Ui.OppositeMoveKeys"/>). [movement] opposite_keys_last_wins in local.cfg or
    /// user://settings.cfg.</summary>
    public static bool OppositeKeysLastWins
    {
        get => oppositeKeysLastWins ??= CfgBool("movement", Ms2.Formats.Options.MovementOptions.OppositeKeysLastWinsKey, false);
        set => oppositeKeysLastWins = value;
    }
    static bool? oppositeKeysLastWins;

    /// <summary>Letting go of one key of a held diagonal: false (default) is the original's 50 ms diagonal hold
    /// (Player.DiagonalHold); true, the hold never starts. [movement] crisp_diagonal_release in local.cfg or
    /// user://settings.cfg.</summary>
    public static bool CrispDiagonalRelease
    {
        get => crispDiagonalRelease ??= CfgBool("movement", Ms2.Formats.Options.MovementOptions.CrispDiagonalReleaseKey, false);
        set => crispDiagonalRelease = value;
    }
    static bool? crispDiagonalRelease;

    /// <summary>The left stick's move dead zone: false (default) is the round one (PadInput.SetLeftStickRound); true, the
    /// per-axis one with the move dropped a frame when an axis changes sign. [movement] original_stick_deadzone in local.cfg or
    /// user://settings.cfg.</summary>
    public static bool OriginalStickDeadzone
    {
        get => originalStickDeadzone ??= CfgBool("movement", Ms2.Formats.Options.MovementOptions.OriginalStickDeadzoneKey, false);
        set => originalStickDeadzone = value;
    }
    static bool? originalStickDeadzone;

    /// <summary>Whether <paramref name="key"/> is a [movement] option on the Interface tab.</summary>
    public static bool IsMovementOption(string key) =>
        key is Ms2.Formats.Options.MovementOptions.OppositeKeysLastWinsKey
            or Ms2.Formats.Options.MovementOptions.CrispDiagonalReleaseKey
            or Ms2.Formats.Options.MovementOptions.OriginalStickDeadzoneKey;

    /// <summary>Where a [movement] option comes from: LocalCfg when res://local.cfg sets it, else Player.</summary>
    public static Source SourceOfMovementOption(string key)
    {
        if (!IsMovementOption(key)) throw new System.ArgumentException("no [movement] option " + key);
        var local = new ConfigFile();
        return local.Load("res://local.cfg") == Error.Ok && local.HasSectionKey("movement", key) ? Source.LocalCfg : Source.Player;
    }

    /// <summary>Clears cached [movement] values so the next read reloads from user://settings.cfg.</summary>
    internal static void ReloadMovementOptions()
    {
        oppositeKeysLastWins = null;
        crispDiagonalRelease = null;
        originalStickDeadzone = null;
        groundSnap = null;
        ceilingBump = null;
        stairSmooth = null;
    }
}
