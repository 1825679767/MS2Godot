using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// The Experimental options page's store (<see cref="ExperimentalOptionPage"/>): the [render], [chat], [readability], and
/// [discord] keys of the game's own settings (<see cref="Settings"/>), never the client's option file. A value the
/// environment or res://local.cfg sets wins over user://settings.cfg (Settings reads them in that order), so its row is
/// greyed with the reason; so is a ray tracing row on a GPU that cannot run it, or Discord Rich Presence when no
/// [discord] app_id is configured. OK writes only the changed keys to user://settings.cfg and puts them in force through
/// Settings' setters: the fields read render flags as they load, while FSR, chat, readability, and Discord apply at once
/// (Discord once after all changed [discord] keys are written so enabling Rich Presence together with Hide-map never
/// leaks a map name). Path tracing is for the next start only: the value goes into the startup file when the options save
/// (StartupDisplay) and the running game keeps the state it started with (Settings.PathTracingNextStart). The Ray
/// Reconstruction rows exist only when the engine reports the player's denoiser plugin ready (and, for upscaling, its
/// upscale mode).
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
    /// <summary>Invoked when the player toggles <c>remember_utility_panels</c> so open HUD panels update immediately.</summary>
    public Action<bool> RememberUtilityPanelsChanged;
    /// <summary>Invoked when the player toggles <c>original_reward_toasts</c> so the toast queue switches at once.</summary>
    public Action<bool> OriginalRewardToastsChanged;
    /// <summary>Invoked when the player toggles <c>original_inventory</c>, for the parts of the main display that are always shown.</summary>
    public Action OriginalWindowsChanged;
    /// <summary>Invoked when the player toggles <c>world_map_zoom_glide</c> so an open world map follows at once.</summary>
    public Action<bool> WorldMapZoomGlideChanged;
    /// <summary>What the loaded data set shows under the game menu's buttons (feature MainMenuText), the value
    /// <c>menu_button_labels</c> has while the player has not chosen one. Unset: on (KMS data, the original's); the HUD
    /// and <see cref="FrontEndOptions"/> set it to <see cref="MenuButtonLabelsShownBy"/>.</summary>
    public Func<bool> MenuButtonLabelsDefault;
    /// <summary>Closes the options dialog without saving (Interface > Client > Quick setup opens over the game instead).</summary>
    public Action CloseOptions;

    /// <summary>What a data set shows under the game menu's buttons, the default of <c>menu_button_labels</c>: feature 0xc4
    /// MainMenuText (CFeatureManager::IsFeatureEnabled, uigamemenudialog.cpp:1636-1664; on in KMS data, off in GMS2 data).
    /// The HUD and the login / character select options both ask it, so the two scenes store the same choice.</summary>
    public static bool MenuButtonLabelsShownBy(Ms2.Formats.Pack.PackSet packs) =>
        Ms2.Ui.LobbyFeatures.IsEnabled(packs, Ms2.Ui.FeatureTable.Names[Ms2.Ui.UiModel.MainMenuTextFeature - 1]);
    /// <summary>Whether the host has at least one system text-to-speech voice (<see cref="GameTts.Available"/>).</summary>
    public Func<bool> TtsAvailable = TtsAvailableNow;
    /// <summary>Whether this engine build applies headphone spatial audio (<see cref="SoundBuses.SpatialAudioSupported"/>).</summary>
    public Func<bool> SpatialAudioSupported = SpatialAudioSupportedNow;
    /// <summary>Whether the audio output is stereo, the only speaker mode the headphone cues apply to.</summary>
    public Func<bool> StereoOutput = StereoOutputNow;
    /// <summary>The configured Discord application ID (<see cref="Settings.DiscordAppId"/>). Empty disables Rich Presence.</summary>
    public Func<string> DiscordAppId = CurrentDiscordAppId;

    static PathTracer.DenoiserPlugin PluginStatus() => PathTracer.Denoiser;
    static bool TtsAvailableNow() => GameTts.Available;
    static bool SpatialAudioSupportedNow() => SoundBuses.SpatialAudioSupported;
    static bool StereoOutputNow() => AudioServer.GetSpeakerMode() == AudioServer.SpeakerMode.ModeStereo;
    static string CurrentDiscordAppId() => Settings.DiscordAppId;

    // a method, not a lambda in the field's initializer: the lambda's compiler-made class was compiled when the
    // dialog first opened and made this store, before the probe is ever asked
    static bool PathTracingDeviceOk() =>
        PtGate.Refusal(true, () => PathTracer.DeviceOk, RenderingServer.GetVideoAdapterVendor) == null;

    static string SectionOf(string key) => key switch
    {
        "streamer_mode" => "privacy",
        var k when Settings.IsMovementOption(k) => "movement",
        "update_check" => "updates",
        "headphone_spatial_audio" => "sound",
        var k when k.StartsWith("touch_", System.StringComparison.Ordinal) => "touch",
        "quick_prop_fade" or "smooth_camera_switch" or "smooth_camera_cuts" or "mount_glide_camera" => "camera",
        "ground_snap" => "movement",
        "ceiling_bump" => "movement",
        "stair_smooth" => "movement",
        "responsive_rope" => "movement",
        "void_fall_fade" => "movement",
        "pad_radial" => "gamepad",
        var k when k.StartsWith("alert_", StringComparison.Ordinal) => "alerts",
        "trade_summary" => "trade",
        _ => "render",
    };

    bool MenuLabelsDataDefault() => MenuButtonLabelsDefault?.Invoke() ?? true;

    /// <summary>A phone's rows go back to what a phone starts with.</summary>
    public string DeviceDefault(string key) => Settings.PhoneDefault(key);

    /// <summary>Reset restores the row's default; show button labels goes back to what the data set shows.</summary>
    public bool DefaultOf(string key) =>
        key == "menu_button_labels" ? MenuLabelsDataDefault() : Ms2.Formats.Options.ExperimentalOptionPage.DefaultOf(key);

    public bool Get(string key) => key switch
    {
        "bg_frame_limit_on" => Settings.BgFrameLimitOn,
        HandheldPreset.Key => Settings.HandheldPresetOn,
        "night_mode" => Settings.NightMode,
        "master_limiter" => Settings.MasterLimiter,
        "soft_volume_steps" => Settings.SoftVolumeSteps,
        "music_short_pause" => Settings.MusicShortPause,
        "day_night" => Settings.DayNight,
        "camera_smooth_collision" => Settings.CameraSmoothCollision,
        "camera_smooth_follow" => Settings.CameraSmoothFollow,
        "camera_zoom_no_stop" => Settings.CameraZoomNoStop,
        "camera_mouse_invert_y" => Settings.CameraMouseInvertY,
        "camera_pad_invert_y" => Settings.CameraPadInvertY,
        "hdr_output" => Settings.HdrOutput,
        "ui_native_res" => Settings.UiNativeRes,
        "path_tracing" => Settings.PathTracingNextStart,   // the stored value; the run keeps the one it started with
        "rt_shadows" => Settings.RtShadows,
        "rt_ao" => Settings.RtAo,
        "pt_ray_reconstruction" => Settings.PtRayReconstruction,
        "pt_rr_upscale" => Settings.PtRrUpscale,
        "pt_effect_glow" => Settings.PtEffectGlow,
        "alert_flash" => Settings.AlertFlash,
        "alert_desktop" => Settings.AlertDesktop,
        "alert_whisper" => Settings.AlertWhisper,
        "alert_party_invite" => Settings.AlertPartyInvite,
        "alert_trade_request" => Settings.AlertTradeRequest,
        "trade_summary" => Settings.TradeSummary,
        "alert_ready_check" => Settings.AlertReadyCheck,
        "alert_guild_invite" => Settings.AlertGuildInvite,
        "alert_own_death" => Settings.AlertOwnDeath,
        "alert_chat_name" => Settings.AlertChatName,
        "streamer_mode" => Settings.StreamerMode,
        "update_check" => Settings.UpdateCheck,
        "remember_utility_panels" => Settings.RememberUtilityPanels,
        "classic_system_banners" => Settings.ClassicSystemBanners,
        "menu_button_labels" => Settings.MenuButtonLabels ?? MenuLabelsDataDefault(),
        "minimap_tab_toggle" => Settings.MinimapTabToggle,
        "minimap_wheel_zoom" => Settings.MinimapWheelZoom,
        "window_edge_snap" => Settings.WindowEdgeSnap,
        "headphone_spatial_audio" => Settings.HeadphoneSpatialAudio,
        "original_reward_toasts" => Settings.OriginalRewardToasts,
        "original_inventory" => Settings.OriginalInventory,
        "world_map_zoom_glide" => Settings.WorldMapZoomGlide,
        "msgbox_close_fade" => Settings.MsgBoxCloseFade,
        "msgbox_key_hints" => Settings.MsgBoxKeyHints,
        "frame_rate_loss" => Settings.FrameRateLoss,
        "talk_fast" => Settings.TalkFast,
        "talk_single_click" => Settings.TalkSingleClick,
        "system_cursor" => Settings.SystemCursor,
        "audio_mono" => Settings.AudioMono,
        "tts" => Settings.Tts,
        "tts_notices" => Settings.TtsNotices,
        "tts_chat" => Settings.TtsChat,
        "readable_font" => Settings.ReadableFont,
        "reduce_flashing" => Settings.ReduceFlashing,
        "reduce_ui_motion" => Settings.ReduceUiMotion,
        "screen_reader" => Settings.ScreenReader,
        "chat_timestamps" => Settings.ChatTimestampsEnabled,
        "chat_timestamp_seconds" => Settings.ChatTimestampSeconds,
        "chat_copy" => Settings.ChatCopy,
        "chat_log_file" => Settings.ChatLogFile,
        "chat_web_links" => Settings.ChatWebLinks,
        "original_hit_shake" => Settings.OriginalHitShake,
        Ms2.Formats.Options.MovementOptions.OppositeKeysLastWinsKey => Settings.OppositeKeysLastWins,
        Ms2.Formats.Options.MovementOptions.CrispDiagonalReleaseKey => Settings.CrispDiagonalRelease,
        Ms2.Formats.Options.MovementOptions.OriginalStickDeadzoneKey => Settings.OriginalStickDeadzone,
        "responsive_rope" => Settings.ResponsiveRope,
        "void_fall_fade" => Settings.VoidFallFade,
        "instant_hit_feedback" => Settings.InstantHitFeedback,
        "ground_snap" => Settings.GroundSnap,
        "ceiling_bump" => Settings.CeilingBump,
        "stair_smooth" => Settings.StairSmooth,
        "buff_expiring_pulse" => Settings.BuffExpiringPulse,
        "screenshot_png" => Settings.ScreenshotPng,
        "screenshot_details" => Settings.ScreenshotDetails,
        "screenshot_map_name" => Settings.ScreenshotMapName,
        "screenshot_shift_no_ui" => Settings.ScreenshotShiftNoUi,
        "pad_radial" => Settings.PadRadial,
        TouchOptions.LeftHandedKey => Settings.TouchLeftHanded,
        TouchOptions.KeepPageKey => Settings.TouchKeepPage,
        TouchOptions.FadeKey => Settings.TouchFade,
        TouchOptions.PageReturnKey => Settings.TouchPageReturn,
        TouchOptions.CameraDragKey => Settings.TouchCameraDrag,
        "aoe_telegraph_projection" => Settings.AoeTelegraphProjection,
        "damage_number_spread" => Settings.DamageNumberSpread,
        "meso_pickup_sum" => Settings.MesoPickupSum,
        CombatOptions.QuickslotUnusableCuesKey => Settings.QuickslotUnusableCues,
        CombatOptions.InactiveBarCooldownsKey => Settings.InactiveBarCooldowns,
        "discord_presence" => Settings.DiscordPresence,
        "discord_hide_map" => Settings.DiscordHideMap,
        "quick_prop_fade" => Settings.QuickPropFade,
        "smooth_camera_switch" => Settings.SmoothCameraSwitch,
        "smooth_camera_cuts" => Settings.SmoothCameraCuts,
        "mount_glide_camera" => Settings.MountGlideCamera,
        _ => throw new ArgumentException("no experimental option " + key),
    };

    public float GetNumber(string key) => key switch
    {
        "hdr_peak_nits" => Settings.HdrPeakNits,
        "hdr_paper_white_nits" => Settings.HdrPaperWhiteNits,
        _ => throw new ArgumentException("no experimental slider " + key),
    };

    public int GetInt(string key) => key switch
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
        "pad_dead_zone" => Settings.PadDeadZone,
        "cursor_size" => Settings.CursorSize,
        "pad_rumble_strength" => Settings.PadRumbleStrength,
        "fsr_sharpness" => RenderFilterOptions.FsrSharpnessToSteps(Settings.FsrSharpness),
        "anisotropic" => Settings.AnisotropicLevel,
        "screen_aa" => Settings.ScreenAaMode,
        "view_distance" => Settings.ViewDistance,
        "tooltip_delay" => Settings.TooltipDelay,
        "chat_name_mark" => Settings.ChatNameMark,
        TouchOptions.ModeKey => (int)Settings.TouchMode,
        TouchOptions.CompactChatKey => (int)Settings.TouchCompactChat,
        TouchOptions.WindowsKey => (int)Settings.TouchWindows,
        TouchOptions.MenuSideKey => (int)Settings.TouchMenuSide,
        TouchOptions.CompactKey => (int)Settings.TouchCompact,
        TouchOptions.CompactControlsKey => (int)Settings.TouchCompactControls,
        TouchOptions.SizeKey => Settings.TouchSize,
        TouchOptions.OpacityKey => Settings.TouchOpacity,
        TouchOptions.ChainPlaceKey => Settings.TouchChainPlace,
        TouchOptions.Item1Key => Settings.TouchItem(0),
        TouchOptions.Item2Key => Settings.TouchItem(1),
        TouchOptions.Chain1Key => Settings.TouchChain(0),
        TouchOptions.Chain2Key => Settings.TouchChain(1),
        TouchOptions.Chain3Key => Settings.TouchChain(2),
        TouchOptions.Chain4Key => Settings.TouchChain(3),
        _ => throw new ArgumentException("no experimental int option " + key),
    };

    void Set(string key, bool on)
    {
        switch (key)
        {
            case HandheldPreset.Key: Settings.HandheldPresetOn = on; break;   // Save puts its values in force once the file is written
            case "bg_frame_limit_on":
                Settings.BgFrameLimitOn = on;
                RendererSettings.ApplyFrameLimit();
                break;
            case "night_mode":
                Settings.NightMode = on;
                NightMode.Apply();
                break;
            case "master_limiter":
                Settings.MasterLimiter = on;
                MasterLimiter.Apply();
                break;
            case "soft_volume_steps":
                Settings.SoftVolumeSteps = on;
                SoundBuses.ApplySoftVolumeSteps();
                break;
            case "music_short_pause": Settings.MusicShortPause = on; break;
            case "day_night": Settings.DayNight = on; break;
            case "camera_smooth_collision": Settings.CameraSmoothCollision = on; break;
            case "camera_smooth_follow": Settings.CameraSmoothFollow = on; break;
            case "camera_zoom_no_stop": Settings.CameraZoomNoStop = on; break;
            case "camera_mouse_invert_y": Settings.CameraMouseInvertY = on; break;
            case "camera_pad_invert_y": Settings.CameraPadInvertY = on; break;
            case "hdr_output":
                Settings.HdrOutput = on;
                HdrOutput.Apply();
                break;
            case "ui_native_res":
                Settings.UiNativeRes = on;
                ScreenMode.ApplyUiNativeRes();
                break;
            case "path_tracing": Settings.PathTracingNextStart = on; break;   // next start only (Settings.PathTracingNextStart)
            case "rt_shadows": Settings.RtShadows = on; break;
            case "rt_ao": Settings.RtAo = on; break;
            case "pt_ray_reconstruction": Settings.PtRayReconstruction = on; break;
            case "pt_rr_upscale": Settings.PtRrUpscale = on; break;
            case "pt_effect_glow": Settings.PtEffectGlow = on; break;
            case "alert_flash": Settings.AlertFlash = on; break;
            case "alert_desktop": Settings.AlertDesktop = on; break;
            case "alert_whisper": Settings.AlertWhisper = on; break;
            case "alert_party_invite": Settings.AlertPartyInvite = on; break;
            case "alert_trade_request": Settings.AlertTradeRequest = on; break;
            case "trade_summary": Settings.TradeSummary = on; break;
            case "alert_ready_check": Settings.AlertReadyCheck = on; break;
            case "alert_guild_invite": Settings.AlertGuildInvite = on; break;
            case "alert_own_death": Settings.AlertOwnDeath = on; break;
            case "alert_chat_name": Settings.AlertChatName = on; break;
            case "streamer_mode": Settings.StreamerMode = on; break;
            case "update_check": Settings.UpdateCheck = on; break;
            case "msgbox_close_fade":
                Settings.MsgBoxCloseFade = on;
                if (Ms2.Ui.Hud.MessageBoxQueue.Layer is { } messageBox) messageBox.CloseFade = on;
                break;
            case "frame_rate_loss": Settings.FrameRateLoss = on; break;   // the frame rate dialog reads it each frame
            case "msgbox_key_hints":
                Settings.MsgBoxKeyHints = on;
                if (Ms2.Ui.Hud.MessageBoxQueue.Layer is { } hintBox) hintBox.KeyHints = on;
                break;
            case "remember_utility_panels":
                Settings.RememberUtilityPanels = on;
                RememberUtilityPanelsChanged?.Invoke(on);
                break;
            case "classic_system_banners":
                Settings.ClassicSystemBanners = on;
                break;
            case "menu_button_labels":
                Settings.SetMenuButtonLabels(on, MenuLabelsDataDefault());
                Settings.NotifyMenuButtonLabelsChanged();
                break;
            case "minimap_tab_toggle": Settings.MinimapTabToggle = on; break;
            case "minimap_wheel_zoom": Settings.MinimapWheelZoom = on; break;
            case "window_edge_snap":
                Settings.WindowEdgeSnap = on;
                break;
            case "headphone_spatial_audio":
                Settings.HeadphoneSpatialAudio = on;
                SoundBuses.ApplySpatialAudio();
                break;
            case "original_reward_toasts":
                Settings.OriginalRewardToasts = on;
                OriginalRewardToastsChanged?.Invoke(on);
                break;
            case "original_inventory":
                Settings.OriginalInventory = on;
                TooltipLayer.OriginalWindowsChanged();   // the next open of a window and the next tooltip read it
                MessageBoxLayer.DrawingChanged();
                OriginalWindowsChanged?.Invoke();
                break;
            case "world_map_zoom_glide":
                Settings.WorldMapZoomGlide = on;
                WorldMapZoomGlideChanged?.Invoke(on);
                break;
            case "talk_fast": Settings.TalkFast = on; break;
            case "talk_single_click": Settings.TalkSingleClick = on; break;
            case "system_cursor": Settings.SystemCursor = on; MouseCursorLayer.Instance?.ApplySystemCursor(); break;
            case "audio_mono": Settings.AudioMono = on; AudioOutput.ApplyMono(); break;
            case "tts": Settings.Tts = on; GameTts.ApplySettings(); break;
            case "tts_notices": Settings.TtsNotices = on; GameTts.ApplySettings(); break;
            case "tts_chat": Settings.TtsChat = on; GameTts.ApplySettings(); break;
            case "readable_font": Settings.ReadableFont = on; break;
            case "reduce_flashing": Settings.ReduceFlashing = on; break;
            case "reduce_ui_motion": Settings.ReduceUiMotion = on; break;
            case "screen_reader": Settings.ScreenReader = on; ScreenReaderLayer.Sync(); MessageBoxLayer.DrawingChanged(); break;
            case "chat_timestamps": Settings.ChatTimestampsEnabled = on; break;
            case "chat_timestamp_seconds": Settings.ChatTimestampSeconds = on; break;
            case "chat_copy": Settings.ChatCopy = on; break;
            case "chat_log_file": Settings.ChatLogFile = on; break;
            case "chat_web_links": Settings.ChatWebLinks = on; break;
            case "original_hit_shake": Settings.OriginalHitShake = on; break;
            case Ms2.Formats.Options.MovementOptions.OppositeKeysLastWinsKey: Settings.OppositeKeysLastWins = on; break;
            case Ms2.Formats.Options.MovementOptions.CrispDiagonalReleaseKey: Settings.CrispDiagonalRelease = on; break;
            case Ms2.Formats.Options.MovementOptions.OriginalStickDeadzoneKey: Settings.OriginalStickDeadzone = on; break;
            case "responsive_rope": Settings.ResponsiveRope = on; break;
            case "void_fall_fade": Settings.VoidFallFade = on; break;
            case "instant_hit_feedback": Settings.InstantHitFeedback = on; break;
            case "ground_snap": Settings.GroundSnap = on; break;
            case "ceiling_bump": Settings.CeilingBump = on; break;
            case "stair_smooth": Settings.StairSmooth = on; break;
            case "buff_expiring_pulse": Settings.BuffExpiringPulse = on; break;
            case "screenshot_png": Settings.ScreenshotPng = on; break;
            case "screenshot_details": Settings.ScreenshotDetails = on; break;
            case "screenshot_map_name": Settings.ScreenshotMapName = on; break;
            case "screenshot_shift_no_ui": Settings.ScreenshotShiftNoUi = on; break;
            case "pad_radial": Settings.PadRadial = on; break;
            case TouchOptions.LeftHandedKey: Settings.TouchLeftHanded = on; break;
            case TouchOptions.KeepPageKey: Settings.TouchKeepPage = on; break;
            case TouchOptions.FadeKey: Settings.TouchFade = on; break;
            case TouchOptions.PageReturnKey: Settings.TouchPageReturn = on; break;
            case TouchOptions.CameraDragKey: Settings.TouchCameraDrag = on; break;
            case "aoe_telegraph_projection": Settings.AoeTelegraphProjection = on; break;
            case "damage_number_spread": Settings.DamageNumberSpread = on; break;
            case "meso_pickup_sum": Settings.MesoPickupSum = on; break;
            case CombatOptions.QuickslotUnusableCuesKey: Settings.QuickslotUnusableCues = on; break;
            case CombatOptions.InactiveBarCooldownsKey: Settings.InactiveBarCooldowns = on; break;
            case "discord_presence": Settings.DiscordPresence = on; break;
            case "discord_hide_map": Settings.DiscordHideMap = on; break;
            case "quick_prop_fade": Settings.QuickPropFade = on; break;
            case "smooth_camera_switch": Settings.SmoothCameraSwitch = on; break;
            case "smooth_camera_cuts": Settings.SmoothCameraCuts = on; break;
            case "mount_glide_camera": Settings.MountGlideCamera = on; break;
        }
    }

    void SetNumber(string key, float value)
    {
        switch (key)
        {
            case "hdr_peak_nits":
                Settings.HdrPeakNits = value;
                HdrOutput.Apply();
                break;
            case "hdr_paper_white_nits":
                Settings.HdrPaperWhiteNits = value;
                HdrOutput.Apply();
                break;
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
            case IdleFrameCap.Key: Settings.IdleFrameCap = value; break;   // IdleFrameCapHost reads it once a second
            case "bg_frame_limit":
                Settings.BgFrameLimit = value;
                RendererSettings.ApplyFrameLimit();
                break;
            case "bg_volume":
                Settings.BgVolume = value;
                SoundBuses.ApplyBackgroundAudio();
                break;
            case "combat_volume":
                Settings.CombatVolume = value;
                SoundBuses.ApplyCombatVolume();
                break;
            case "other_volume":
                Settings.OtherVolume = value;
                SoundBuses.ApplyOtherPlayersAudio();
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
            case "camera_mouse_sensitivity": Settings.CameraMouseSensitivity = value; break;   // read each frame
            case "camera_pad_sensitivity": Settings.CameraPadSensitivity = value; break;
            case "cursor_size": Settings.CursorSize = value; MouseCursorLayer.Instance?.ApplyCursorSize(); break;
            case TouchOptions.ModeKey: Settings.TouchMode = (TouchOptions.Mode)value; break;   // HudScene.Touch reads them all each tick (TouchRevision)
            case TouchOptions.CompactChatKey: Settings.TouchCompactChat = (TouchOptions.Mode)value; break;
            case TouchOptions.WindowsKey: Settings.TouchWindows = (TouchOptions.Mode)value; break;   // a window reads it when it opens
            case TouchOptions.MenuSideKey: Settings.TouchMenuSide = (TouchOptions.MenuSide)value; break;
            case TouchOptions.CompactKey: Settings.TouchCompact = (TouchOptions.Mode)value; break;
            case TouchOptions.CompactControlsKey: Settings.TouchCompactControls = (TouchOptions.Mode)value; break;
            case TouchOptions.SizeKey: Settings.TouchSize = value; break;
            case TouchOptions.OpacityKey: Settings.TouchOpacity = value; break;
            case TouchOptions.ChainPlaceKey: Settings.TouchChainPlace = value; break;
            case TouchOptions.Item1Key: Settings.SetTouchItem(0, value); break;
            case TouchOptions.Item2Key: Settings.SetTouchItem(1, value); break;
            case TouchOptions.Chain1Key: Settings.SetTouchChain(0, value); break;
            case TouchOptions.Chain2Key: Settings.SetTouchChain(1, value); break;
            case TouchOptions.Chain3Key: Settings.SetTouchChain(2, value); break;
            case TouchOptions.Chain4Key: Settings.SetTouchChain(3, value); break;
            case "pad_dead_zone": Settings.PadDeadZone = value; break;            // PadPoll.Poll reads it each frame
            case "pad_rumble_strength": Settings.PadRumbleStrength = value; break; // and the rumble gates before each start/update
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
            case "tooltip_delay":
                Settings.TooltipDelay = value;
                Ms2.Ui.TooltipDelay.Mode = Settings.TooltipDelay;
                break;
            case "chat_name_mark":
                Settings.ChatNameMark = value;
                Settings.NotifyChatOptionsChanged();
                break;
        }
    }

    static bool IsChatKey(string key) => key is "chat_timestamps" or "chat_timestamp_seconds" or "chat_copy" or "chat_log_file" or "chat_web_links";
    static bool IsAccessibilityKey(string key) => Settings.AccessibilityEnv(key) != null;

    /// <summary>The headphone row's note on an engine without our patch 0039 (stock Godot, or an older build).</summary>
    public const string SpatialAudioUnsupportedNote = "Needs the game's own engine build.";
    public const string PacketLossUnsupportedNote = "Not available on this system.";
    /// <summary>The headphone row's note when the output is surround: the engine applies the cues to stereo only.</summary>
    public const string SpatialAudioStereoOnlyNote = "Works with stereo output (headphones).";

    public string Lock(string key)
    {
        if (IsAccessibilityKey(key))
        {
            switch (Settings.SourceOfAccessibility(key))
            {
                case Settings.Source.Environment: return $"Set by the environment ({Settings.AccessibilityEnv(key)}).";
                case Settings.Source.LocalCfg: return "Set in local.cfg.";
            }
            if (key is "tts" or "tts_notices" or "tts_chat" or "tts_voice" or "tts_rate" && !TtsAvailable())
                return GameTts.UnavailableReason;
            return null;
        }
        if (key == "monitor")
        {
            return Settings.SourceOfMonitor() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_MONITOR).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "talk_single_click")
        {
            return Settings.SourceOfTalkSingleClick() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_TALK_SINGLE_CLICK).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "talk_fast")
        {
            return Settings.SourceOfTalkFast() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_TALK_FAST).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "original_reward_toasts")
        {
            return Settings.SourceOfOriginalRewardToasts() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_ORIGINAL_REWARD_TOASTS).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "original_inventory")
        {
            return Settings.SourceOfOriginalInventory() switch
            {
                Settings.Source.Environment => "Set by the launch option (--window-ui).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "world_map_zoom_glide")
        {
            return Settings.SourceOfWorldMapZoomGlide() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_WORLD_MAP_ZOOM_GLIDE).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "remember_utility_panels")
        {
            return Settings.SourceOfRememberUtilityPanels() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_REMEMBER_UTILITY_PANELS).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "classic_system_banners")
            return Settings.SourceOfClassicSystemBanners() == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (key == "menu_button_labels")
            return Settings.SourceOfMenuButtonLabels() == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (key == "frame_rate_loss")
        {
            return Settings.SourceOfFrameRateLoss() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_FRAME_RATE_LOSS).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => Ms2.Net.TcpInfoReader.Supported ? null : PacketLossUnsupportedNote,   // macOS, Android, a Windows without SIO_TCP_INFO: no counters to read
            };
        }
        if (key is "msgbox_close_fade" or "msgbox_key_hints")
        {
            bool fade = key == "msgbox_close_fade";
            return (fade ? Settings.SourceOfMsgBoxCloseFade() : Settings.SourceOfMsgBoxKeyHints()) switch
            {
                Settings.Source.Environment => fade ? "Set by the environment (MS2_MSGBOX_CLOSE_FADE)." : "Set by the environment (MS2_MSGBOX_KEY_HINTS).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "minimap_tab_toggle")
        {
            return Settings.SourceOfMinimapTabToggle() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_MINIMAP_TAB_TOGGLE).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "minimap_wheel_zoom")
        {
            return Settings.SourceOfMinimapWheelZoom() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_MINIMAP_WHEEL_ZOOM).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "headphone_spatial_audio")
        {
            switch (Settings.SourceOfHeadphoneSpatialAudio())
            {
                case Settings.Source.Environment: return "Set by the environment (MS2_HEADPHONE_SPATIAL_AUDIO).";
                case Settings.Source.LocalCfg: return "Set in local.cfg.";
            }
            if (!SpatialAudioSupported()) return SpatialAudioUnsupportedNote;
            if (!StereoOutput()) return SpatialAudioStereoOnlyNote;
            return null;
        }
        if (key == "window_edge_snap")
        {
            return Settings.SourceOfWindowEdgeSnap() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_WINDOW_EDGE_SNAP).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == WindowMotionOptions.Key)
        {
            return Settings.SourceOfWindowAnimation() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_WINDOW_ANIMATION).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == UiScrollOptions.Key)
        {
            return Settings.SourceOfUiScrollSpeed() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_UI_SCROLL_SPEED).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == PadPromptOptions.Key)
        {
            return Settings.SourceOfPadPromptStyle() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_PAD_PROMPT_STYLE).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "tooltip_delay")
        {
            return Settings.SourceOfTooltipDelay() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_TOOLTIP_DELAY).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (key == "system_cursor")
        {
            return Settings.SourceOfSystemCursor() switch
            {
                Settings.Source.Environment => "Set by the environment (MS2_SYSTEM_CURSOR).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (IsChatKey(key))
            return Settings.SourceOfChatOption(key) == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (key == "chat_name_mark")
            return Settings.SourceOfChatOption(key) == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (Settings.IsMovementOption(key))
            return Settings.SourceOfMovementOption(key) == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        if (Settings.IsCombatOption(key))
        {
            return Settings.SourceOfCombatOption(key) switch
            {
                Settings.Source.Environment => $"Set by the environment ({Settings.CombatOptionEnv(key)}).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (Settings.ReadabilityEnv(key) != null)
        {
            return Settings.SourceOfReadability(key) switch
            {
                Settings.Source.Environment => $"Set by the environment ({Settings.ReadabilityEnv(key)}).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (Settings.CombatEnv(key) != null)
        {
            return Settings.SourceOfCombat(key) switch
            {
                Settings.Source.Environment => $"Set by the environment ({Settings.CombatEnv(key)}).",
                Settings.Source.LocalCfg => "Set in local.cfg.",
                _ => null,
            };
        }
        if (Settings.DiscordFlagEnv(key) is { } discordEnv)
        {
            switch (Settings.SourceOfDiscordFlag(key))
            {
                case Settings.Source.Environment: return $"Set by the environment ({discordEnv}).";
                case Settings.Source.LocalCfg: return "Set in local.cfg.";
            }
            if (key == "discord_presence" && !Ms2.Net.Discord.DiscordIpcCodec.IsValidAppId(DiscordAppId()))
                return "Needs [discord] app_id in settings.cfg.";
            return null;
        }
        string section = SectionOf(key);
        if (section != "render")
            return Settings.SourceOfCfgFlag(section, key) == Settings.Source.LocalCfg ? "Set in local.cfg." : null;
        switch (Settings.SourceOfRenderFlag(key))
        {
            case Settings.Source.Environment: return $"Set by the environment ({Settings.RenderFlagEnv(key)}).";
            case Settings.Source.LocalCfg: return "Set in local.cfg.";
        }
        if (Settings.HandheldPresetOn && HandheldPreset.Holds(key)) return HandheldPreset.LockNote;
        return key switch
        {
            "path_tracing" when !PathTracingDevice() => "Needs an NVIDIA GPU with ray tracing.",
            "rt_shadows" or "rt_ao" when !RayQueryDevice() => "Needs a GPU with ray queries.",
            "fsr" or "fsr_sharpness" when PathTracer.Active => "Off while path tracing runs.",
            _ => null,
        };
    }

    public IReadOnlyList<(string Label, int Index)> Choices(string key) =>
        key == "monitor" ? MonitorChoice.BuildRows(ScreenMode.AvailableMonitors()) : null;

    public int GetChoice(string key) => key switch
    {
        "monitor" => Settings.Monitor,
        "low_hp_urgency" => (int)Settings.LowHpUrgency,
        "boss_debuff_filter" => (int)Settings.BossDebuffFilter,
        "boss_hp_format" => (int)Settings.BossHpFormat,
        "damage_number_format" => (int)Settings.DamageNumberFormat,
        "damage_text_scale" => ReadabilityOptions.DamageTextScaleToIndex(Settings.DamageTextScale),
        "colour_blind" => (int)Settings.ColourBlind,
        CombatOptions.CooldownReadyAlertKey => CombatOptions.CooldownReadyToIndex(Settings.CooldownReadyAlertSeconds),
        "party_effect_opacity" => EffectOpacityOptions.OpacityToIndex(Settings.PartyEffectOpacity),
        "other_effect_opacity" => EffectOpacityOptions.OpacityToIndex(Settings.OtherEffectOpacity),
        "party_support_zones" => EffectOpacityOptions.KeepSupportZonesToIndex(Settings.KeepPartySupportZones),
        WindowMotionOptions.Key => (int)Settings.WindowAnimation,
        UiScrollOptions.Key => UiScrollOptions.ToIndex(Settings.UiScrollSpeed),
        PadPromptOptions.Key => PadPromptOptions.ToIndex(Settings.PadPromptStyle),
        _ => throw new ArgumentException("no experimental choice " + key),
    };

    public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        bool combatChanged = false, opacityChanged = false;
        foreach (var (key, index) in values)
        {
            if (key == "monitor")
            {
                Settings.Monitor = index;
                cfg.SetValue("display", "monitor", MonitorChoice.Format(Settings.Monitor));
                ScreenMode.SetMonitor(Settings.Monitor);
                GD.Print($"options: display monitor {MonitorChoice.Format(Settings.Monitor)}");
            }
            else if (key == "low_hp_urgency")
            {
                var mode = CombatOptions.LowHpUrgencyFromIndex(index);
                cfg.SetValue("combat", key, CombatOptions.LowHpUrgencyName(mode));
                Settings.LowHpUrgency = mode;
                combatChanged = true;
                GD.Print($"options: experimental {key} {CombatOptions.LowHpUrgencyName(mode)}");
            }
            else if (key == "boss_debuff_filter")
            {
                var mode = CombatOptions.BossDebuffFilterFromIndex(index);
                cfg.SetValue("combat", key, CombatOptions.BossDebuffFilterName(mode));
                Settings.BossDebuffFilter = mode;
                combatChanged = true;
                GD.Print($"options: experimental {key} {CombatOptions.BossDebuffFilterName(mode)}");
            }
            else if (key == "boss_hp_format")
            {
                var fmt = CombatNumberOptions.BossHpFormatFromIndex(index);
                cfg.SetValue("combat", key, CombatNumberOptions.BossHpFormatName(fmt));
                Settings.BossHpFormat = fmt;
                combatChanged = true;
                GD.Print($"options: experimental {key} {CombatNumberOptions.BossHpFormatName(fmt)}");
            }
            else if (key == "damage_number_format")
            {
                var fmt = CombatNumberOptions.DamageNumberFormatFromIndex(index);
                cfg.SetValue("combat", key, CombatNumberOptions.DamageNumberFormatName(fmt));
                Settings.DamageNumberFormat = fmt;
                combatChanged = true;
                GD.Print($"options: experimental {key} {CombatNumberOptions.DamageNumberFormatName(fmt)}");
            }
            else if (key == "damage_text_scale")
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
            else if (key == CombatOptions.CooldownReadyAlertKey)
            {
                int seconds = CombatOptions.CooldownReadyFromIndex(index);
                cfg.SetValue("combat", key, CombatOptions.CooldownReadyName(seconds));
                Settings.CooldownReadyAlertSeconds = seconds;
                combatChanged = true;
                GD.Print($"options: experimental {key} {CombatOptions.CooldownReadyName(seconds)}");
            }
            else if (key == "party_effect_opacity")
            {
                int pct = EffectOpacityOptions.OpacityFromIndex(index);
                cfg.SetValue("combat", key, EffectOpacityOptions.OpacityName(pct));
                Settings.PartyEffectOpacity = pct;
                opacityChanged = true;
                GD.Print($"options: experimental {key} {EffectOpacityOptions.OpacityName(pct)}");
            }
            else if (key == "other_effect_opacity")
            {
                int pct = EffectOpacityOptions.OpacityFromIndex(index);
                cfg.SetValue("combat", key, EffectOpacityOptions.OpacityName(pct));
                Settings.OtherEffectOpacity = pct;
                opacityChanged = true;
                GD.Print($"options: experimental {key} {EffectOpacityOptions.OpacityName(pct)}");
            }
            else if (key == "party_support_zones")
            {
                bool keep = EffectOpacityOptions.KeepSupportZonesFromIndex(index);
                cfg.SetValue("combat", key, EffectOpacityOptions.KeepSupportZonesName(keep));
                Settings.KeepPartySupportZones = keep;
                opacityChanged = true;
                GD.Print($"options: experimental {key} {EffectOpacityOptions.KeepSupportZonesName(keep)}");
            }
            else if (key == WindowMotionOptions.Key)
            {
                var mode = WindowMotionOptions.FromIndex(index);
                cfg.SetValue("ui", key, WindowMotionOptions.Name(mode));
                Settings.WindowAnimation = mode;
                GD.Print($"options: experimental {key} {WindowMotionOptions.Name(mode)}");
            }
            else if (key == PadPromptOptions.Key)
            {
                var style = PadPromptOptions.FromIndex(index);
                cfg.SetValue("ui", key, PadPromptOptions.Name(style));
                bool styleChanged = Settings.PadPromptStyle != style;
                Settings.PadPromptStyle = style;
                if (styleChanged) Settings.NotifyPadPromptStyleChanged();
                GD.Print($"options: experimental {key} {PadPromptOptions.Name(style)}");
            }
            else if (key == UiScrollOptions.Key)
            {
                int step = UiScrollOptions.FromIndex(index);
                cfg.SetValue("ui", key, UiScrollOptions.ConfigText(step));
                Settings.UiScrollSpeed = step;
                GD.Print($"options: experimental {key} {UiScrollOptions.ConfigText(step)}");
            }
        }
        if (opacityChanged) RendererSettings.ApplyEffectOpacity();
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
        if (combatChanged) Settings.NotifyCombatOptionsChanged();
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

    public void InvokeAction(string key)
    {
        switch (key)
        {
            case "export_settings": SettingsBackupDialog.OpenExport(); break;
            case "import_settings": SettingsBackupDialog.OpenImport(); break;
            case "whats_new": Callable.From(() => { CloseOptions?.Invoke(); NewsWindow.Open(Ms2.Ui.Launch.WhatsNew.All); }).CallDeferred(); break;
            case "settings_profiles": Callable.From(() => { CloseOptions?.Invoke(); SettingsProfilesWindow.Open(); }).CallDeferred(); break;
            case "map_pins": Callable.From(() => { CloseOptions?.Invoke(); MapPinsWindow.Open(); }).CallDeferred(); break;
            case "bug_report_copy": BugReportInfo.Copy(); break;
            case "open_screenshot_folder": WebBrowser.OpenFolder(BugReportInfo.ScreenshotFolderPath()); break;
            case "open_log_folder": WebBrowser.OpenFolder(BugReportInfo.LogFolder()); break;
            case "quick_setup": Callable.From(() => { CloseOptions?.Invoke(); QuickSetup.Open(); }).CallDeferred(); break;
            case "export_house_layout": HouseLayoutFiles.OpenExport(); break;
            case "import_house_layout": HouseLayoutFiles.OpenImport(); break;
            case "clear_house_layout": HouseLayoutFiles.Clear(); break;
        }
    }

    public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;   // a missing file starts empty
        bool chatChanged = false, combatChanged = false, discordChanged = false, minimapChanged = false;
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
                else if (key == "chat_web_links") cfg.SetValue("chat", "web_links", on);
            }
            else if (Settings.IsCombatOption(key))
            {
                combatChanged = true;
                cfg.SetValue("combat", key, on);
            }
            else if (IsAccessibilityKey(key))
            {
                cfg.SetValue("accessibility", key, on);
            }
            else if (Settings.DiscordCfgKey(key) is { } discordKey)
            {
                cfg.SetValue("discord", discordKey, on);
                discordChanged = true;
            }
            else if (key == "original_inventory")
                cfg.SetValue(Ms2.Ui.BagUi.Section, Ms2.Ui.BagUi.Key, Ms2.Ui.BagUi.Text(on ? Ms2.Ui.BagUiMode.Classic : Ms2.Ui.BagUiMode.Native));
            else if (key == "menu_button_labels")
            {
                // the data set's own value is not stored: the key goes, and another data set shows its own
                if (Settings.MenuButtonLabels is bool forced) cfg.SetValue("ui", key, forced);
                else if (cfg.HasSectionKey("ui", key)) cfg.EraseSectionKey("ui", key);
            }
            else if (key is "remember_utility_panels" or "classic_system_banners" or "window_edge_snap" or "original_reward_toasts" or "world_map_zoom_glide" or "msgbox_close_fade" or "msgbox_key_hints" or "frame_rate_loss"
                or "talk_single_click" or "talk_fast" or "system_cursor") cfg.SetValue("ui", key, on);
            else if (key is "minimap_tab_toggle" or "minimap_wheel_zoom") { cfg.SetValue("ui", key, on); minimapChanged = true; }
            else if (SectionOf(key) is var sec && sec != "render") cfg.SetValue(sec, key, on);
            else cfg.SetValue(Settings.SectionOfKey(key), key, on);
            GD.Print($"options: experimental {key} {(on ? "on" : "off")}");
        }
        if (discordChanged) DiscordPresence.ApplySettings();
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
        if (HandheldPreset.In(values) || Settings.HandheldPresetOn) Settings.ReapplyHandheldKeys();
        if (chatChanged) Settings.NotifyChatOptionsChanged();
        if (combatChanged) Settings.NotifyCombatOptionsChanged();
        if (minimapChanged) Settings.NotifyMinimapOptionsChanged();
    }

    public void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        foreach (var (key, value) in values)
        {
            cfg.SetValue("render", key, value);
            SetNumber(key, value);
            GD.Print($"options: experimental {key} {value:F0}");
        }
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
    }

    public string GetChoiceValue(string key) => key switch
    {
        "tts_voice" => Settings.TtsVoice,
        "audio_device" => Settings.AudioDevice,
        "tts_rate" => Settings.TtsRate,
        "text_size" => Settings.TextSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "fsr" => FsrScaling.Name(Settings.Fsr),   // a named level, or the custom number the settings file holds
        _ => throw new ArgumentException("no experimental choice " + key),
    };

    public IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) => key switch
    {
        "tts_voice" => GameTts.VoiceChoices(),
        "audio_device" => AudioOutput.Choices(),
        "tts_rate" => Ms2.Ui.Accessibility.TtsSpeaker.RateChoices,
        "text_size" => Ms2.Ui.Accessibility.TextSizePolicy.Choices,
        "fsr" => FsrScaling.ChoiceRows(Settings.Fsr),   // the five levels, plus "Custom (NN%)" while the file holds another scale
        _ => Array.Empty<(string, string)>(),
    };

    public void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        foreach (var (key, val) in values)
        {
            string section = IsAccessibilityKey(key) ? "accessibility" : Settings.SectionOfKey(key);
            cfg.SetValue(section, key, val ?? "");
            switch (key)
            {
                case "tts_voice": Settings.TtsVoice = val; GameTts.ApplySettings(); break;
                case "tts_rate": Settings.TtsRate = val; GameTts.ApplySettings(); break;
                case "audio_device": Settings.AudioDevice = val; AudioOutput.ApplyDevice(); break;
                case "text_size": Settings.TextSize = Ms2.Ui.Accessibility.TextSizePolicy.ParsePercent(val); break;
                case "fsr":   // live: the viewport reallocates at the next frame
                    Settings.Fsr = FsrScaling.Parse(val, out _);
                    RendererSettings.ApplyFsr();
                    break;
            }
            GD.Print($"options: experimental {key} '{val}'");
        }
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
        if (Settings.HandheldPresetOn) Settings.ReapplyHandheldKeys();   // stored with the OK that switched the preset on
    }

    public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values)
    {
        var file = SettingsFile.Open();
        var cfg = file.Config;
        foreach (var (key, value) in values)
        {
            string section = Settings.SectionOfKey(key);
            if (key == "frame_limit") cfg.SetValue(section, key, value <= 0 ? "off" : value.ToString());
            else if (key == "anisotropic") cfg.SetValue(section, key, RenderFilterOptions.AnisotropicConfigText(value));
            else if (key == "screen_aa") cfg.SetValue(section, key, RenderFilterOptions.ScreenAaConfigName(value));
            else if (key == "fsr_sharpness") cfg.SetValue(section, key, RenderFilterOptions.FsrSharpnessConfigText(value));
            else if (key is TouchOptions.ModeKey or TouchOptions.WindowsKey or TouchOptions.CompactChatKey) cfg.SetValue(section, key, TouchOptions.ModeValue((TouchOptions.Mode)value));
            else cfg.SetValue(section, key, value);
            SetInt(key, value);
            GD.Print($"options: experimental {key} {value}");
        }
        var err = file.Save();
        if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} not saved ({err})");
        if (Settings.HandheldPresetOn) Settings.ReapplyHandheldKeys();   // stored with the OK that switched the preset on
    }
}
