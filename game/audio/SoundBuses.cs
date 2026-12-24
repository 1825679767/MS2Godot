using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The client's sound categories as Godot audio buses: one bus per CSoundEventMgr category slot (s_apszCategory,
/// soundeventmgr.cpp:884), one for the music system and one for the movie sound, all sending to Master. The buses are
/// the project's default layout (default_bus_layout.tres, bus 1 + slot, then Music and Movie), so the engine makes them at
/// startup. A player takes the bus of its sound's category (<see cref="Ms2.Audio.SoundClip.Category"/>) when it starts;
/// the bus carries the category's volume and mute from <see cref="SoundMix.Shared"/>, so a change reaches the sounds
/// already playing at once, as FMOD's EventCategory::setVolume / setMute do. Port extension: the effect category's combat
/// sounds (<see cref="Ms2.Audio.SoundCategories.IsCombat"/>) play on a combat bus after these, which sends to the effect bus
/// and carries the combat volume, so the effect volume and mute still reach them. Buses rather than a gain per player: a
/// change is 26 engine calls whatever is playing, a sound start costs one bus assignment, and nothing runs per frame.
/// The music players keep their own gain (cue volume, crossfade and fade times the bgm volume, FieldAudio); their bus
/// carries only the music system's mute (SetMusicMute). The movie bus carries the movie volume (GetMovieVolume,
/// gameoptionstruct.cpp:2786) and the movie mute (UIVideoContents::SetVideoMuted from SetAllMute).
/// </summary>
public static class SoundBuses
{
    /// <summary>The bus of each category slot, then Music and Movie, in the layout's order from bus 1.</summary>
    static readonly StringName[] Bus = System.Array.ConvertAll(Ms2.Audio.SoundCategories.BusNames, n => new StringName(n));
    const int MusicSlot = SoundMix.CategoryCount, MovieSlot = SoundMix.CategoryCount + 1;
    static readonly StringName MasterBus = "Master";
    /// <summary>The master bus (pre-interned StringName).</summary>
    public static StringName Master => MasterBus;
    /// <summary>The music system's bus.</summary>
    public static StringName Music => Bus[MusicSlot];
    /// <summary>The movie sound's bus (cut scene and hud videos).</summary>
    public static StringName Movie => Bus[MovieSlot];
    static readonly StringName CombatBus = Ms2.Audio.SoundCategories.CombatBus;
    /// <summary>Port extension: the combat bus (skills, hits and monsters of the effect category), the layout's last bus,
    /// sending to the effect bus; it carries the combat volume (<see cref="SoundMix.CombatScale"/>).</summary>
    public static StringName Combat => CombatBus;
    const int CombatBusIndex = MovieSlot + 2;
    static int appliedVersion = -1;
    static float appliedMovieVolume = -1f;
    static float appliedBgScale = -1f;

    /// <summary>The bus a sound of <paramref name="category"/> plays on: its category's, or Master for a sound in none.</summary>
    public static StringName Of(int category) => (uint)category < SoundMix.CategoryCount ? Bus[category] : MasterBus;

    /// <summary>The bus <paramref name="clip"/> plays on: the combat bus for a combat sound (<see cref="Ms2.Audio.SoundClip.Combat"/>),
    /// else its category's (<see cref="Of(int)"/>). Every player of an event clip takes its bus here, so each sound is on
    /// exactly one bus.</summary>
    public static StringName Of(Ms2.Audio.SoundClip clip) =>
        clip.Combat && clip.Category == Ms2.Audio.SoundCategories.Effect ? CombatBus : Of(clip.Category);

    /// <summary>The saved volumes on the buses at the start of the run, as the client applies them with the options
    /// (CGameOption::FUN_141243860, gameoption.cpp:1925): the sounds of the first screens (the login and lobby clicks, the
    /// intro movie; the setup page before it plays none) play at the saved volumes, not at the buses' defaults until a field opens.</summary>
    public static void ApplyAtStartup()
    {
        var mix = SoundMix.Shared;
        SoundCurve.Soft = Settings.SoftVolumeSteps;   // before the volumes are made from the steps
        mix.SetBackgroundVolume(Settings.BgVolume);
        mix.SetCombatVolume(Settings.CombatVolume);
        mix.SetOtherPlayersVolume(Settings.OtherVolume);
        mix.Apply(SoundVolumes.From(GameOptions.Current.SoundOption, false, mix.AppActive));
        Sync();
        NightMode.Apply();
        MasterLimiter.Apply();
        AudioOutput.Apply();   // the Output rows: the saved device and the mono downmix
        ApplySpatialAudio();
    }

    /// <summary>Puts <see cref="SoundMix.Shared"/> (with its movie volume and background volume scale) on the buses when it
    /// changed since the last call. Main thread only.</summary>
    public static void Sync()
    {
        var mix = SoundMix.Shared;
        float movie = mix.MovieVolume;
        float bg = mix.BackgroundScale;
        if (appliedVersion == mix.Version && appliedMovieVolume == movie && appliedBgScale == bg) return;
        if (AudioServer.BusCount <= MovieSlot + 1)
        {
            GD.PushWarning("audio: the sound category buses are missing (default_bus_layout.tres)");
            return;
        }
        AudioServer.SetBusVolumeDb(0, bg <= 1e-6f ? -80f : Mathf.LinearToDb(bg));
        for (int i = 0; i <= MovieSlot; i++)
        {
            float v = i < MusicSlot ? mix.Volume(i) : i == MovieSlot ? movie : 1f;
            AudioServer.SetBusVolumeDb(i + 1, v <= 1e-6f ? -80f : Mathf.LinearToDb(v));
            AudioServer.SetBusMute(i + 1, i < MusicSlot ? mix.Muted(i) : i == MusicSlot ? mix.MusicMuted : mix.MovieMuted);
        }
        if (AudioServer.BusCount > CombatBusIndex)
        {
            float c = mix.CombatScale;
            AudioServer.SetBusVolumeDb(CombatBusIndex, c <= 1e-6f ? -80f : Mathf.LinearToDb(c));
        }
        else GD.PushWarning("audio: the combat bus is missing (default_bus_layout.tres)");
        NightMode.SyncThreshold();   // the main volume sits on the category buses, before the compressor
        appliedVersion = mix.Version;
        appliedMovieVolume = movie;
        appliedBgScale = bg;
    }

    /// <summary>Callback invoked when app focus mutes/unmutes instrument playback (windowservice.cpp:801-831, gameoptionstruct.cpp:2747).</summary>
    public static Action<bool> InstrumentMuteChanged;

    /// <summary>The window's focus (WM_ACTIVATEAPP, windowservice.cpp:801-831, from GameFlow's notification): the categories
    /// mute or come back unless "play in the background" is on (<see cref="SoundMix.AppActivated"/>). When PlayAll is on,
    /// <see cref="Settings.BgVolume"/> optionally attenuates Master volume while unfocused.</summary>
    public static void AppFocus(bool active)
    {
        if (active) AudioOutput.OnWindowFocus();   // a chosen output device that came back or went away
        var mix = SoundMix.Shared;
        if (active == mix.AppActive) return;
        mix.SetBackgroundVolume(Settings.BgVolume);
        var options = GameOptions.Current?.SoundOption;
        if (active) mix.AppActivated(options); else mix.AppDeactivated(options);
        InstrumentMuteChanged?.Invoke(!active && options is { PlayAll: false });
        Sync();
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: app {(active ? "active" : "inactive")}: {Describe()}");
    }

    /// <summary>Applies a changed <see cref="Settings.BgVolume"/> immediately.</summary>
    public static void ApplyBackgroundAudio()
    {
        SoundMix.Shared.SetBackgroundVolume(Settings.BgVolume);
        Sync();
    }

    /// <summary>The "softer low volume steps" row (<see cref="SoundCurve"/>) changed: the saved steps become volumes again on the
    /// new curve and reach the buses at once. Nothing happens when the curve is already the one chosen.</summary>
    public static void ApplySoftVolumeSteps()
    {
        bool soft = Settings.SoftVolumeSteps;
        if (SoundCurve.Soft == soft) return;
        SoundCurve.Soft = soft;
        FieldAudio.ApplyVolumes(SoundVolumes.From(GameOptions.Current.SoundOption, FieldAudio.InstrumentPlaying(), SoundMix.Shared.AppActive));
    }

    /// <summary>Applies a changed <see cref="Settings.CombatVolume"/> immediately (the sounds already playing follow).</summary>
    public static void ApplyCombatVolume()
    {
        SoundMix.Shared.SetCombatVolume(Settings.CombatVolume);
        Sync();
    }

    /// <summary>The engine setting <see cref="Settings.HeadphoneSpatialAudio"/> drives (our engine patch 0039).</summary>
    public const string SpatialAudioSetting = "audio/general/headphone_spatial_audio";

    static readonly bool spatialAudioSupported = OS.HasFeature("headphone_spatial_audio");
    /// <summary>Whether this engine build applies <see cref="SpatialAudioSetting"/>: patch 0039 adds the feature tag. A
    /// stock engine would take the key without error and do nothing, so the option row is locked with a note there.</summary>
    public static bool SpatialAudioSupported => spatialAudioSupported;

    /// <summary>Puts <see cref="Settings.HeadphoneSpatialAudio"/> on the engine: the 3D players pick it up on their next
    /// update, and the cues ramp in or out over one mix block. Main thread only. Does nothing on an engine without the
    /// setting.</summary>
    public static void ApplySpatialAudio()
    {
        if (!spatialAudioSupported) return;
        bool on = Settings.HeadphoneSpatialAudio;
        if (ProjectSettings.GetSetting(SpatialAudioSetting, false).AsBool() == on) return;
        ProjectSettings.SetSetting(SpatialAudioSetting, on);
    }

    /// <summary>Raised after <see cref="SoundMix.OtherPlayersPercent"/> changed: the instruments other players play
    /// reapply their volume at once (the effect sounds read the scale when they start).</summary>
    public static Action OtherPlayersVolumeChanged;

    /// <summary>Applies a changed <see cref="Settings.OtherVolume"/> immediately.</summary>
    public static void ApplyOtherPlayersAudio()
    {
        var mix = SoundMix.Shared;
        int before = mix.OtherPlayersPercent;
        mix.SetOtherPlayersVolume(Settings.OtherVolume);
        if (mix.OtherPlayersPercent != before) OtherPlayersVolumeChanged?.Invoke();
    }

    /// <summary>The gain a bus applies now (0 when muted): for the live check's log.</summary>
    public static float BusGain(StringName bus)
    {
        int b = AudioServer.GetBusIndex(bus);
        if (b < 0) return 1f;
        return AudioServer.IsBusMute(b) ? 0f : Mathf.DbToLinear(AudioServer.GetBusVolumeDb(b));
    }

    /// <summary>The gain a sound on <paramref name="bus"/> gets from the buses on its way to Master, Master excluded: its
    /// bus and every bus it sends into (the combat bus, then the effect bus), 0 when one of them is muted. For the logs
    /// and the ambient fade out's start level.</summary>
    public static float ChainGain(StringName bus)
    {
        int b = AudioServer.GetBusIndex(bus);
        float g = 1f;
        for (int hops = 0; b > 0 && hops < 8; hops++)
        {
            if (AudioServer.IsBusMute(b)) return 0f;
            g *= Mathf.DbToLinear(AudioServer.GetBusVolumeDb(b));
            b = AudioServer.GetBusIndex(AudioServer.GetBusSend(b));
        }
        return g;
    }

    /// <summary>One line with every bus's gain, for the live check.</summary>
    public static string Describe()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var b in Bus) sb.Append(b).Append('=').Append(BusGain(b).ToString("F2")).Append(' ');
        sb.Append(CombatBus).Append('=').Append(BusGain(CombatBus).ToString("F2"));
        return sb.ToString().TrimEnd();
    }
}
