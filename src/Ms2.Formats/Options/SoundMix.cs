namespace Ms2.Formats.Options;

/// <summary>
/// The volume and mute of each sound category as CSoundEventMgr holds them (m_apCategory[11] and the music system,
/// soundeventmgr.cpp:1667-1735), with the movie sound UIVideoContents::SetVideoMuted follows. One instance for the game
/// (<see cref="Shared"/>): the options dialog's save (<see cref="Apply"/>), the startup apply and the window activation
/// (<see cref="AppActivated"/>, <see cref="AppDeactivated"/>) change it, and every player reads its category's gain from it.
/// The slots are the client's: 0 effect, 1 environment, 2 bgm, 3 UISound, 4 npcVoice, 5 SystemVoice, 6 mobVoice,
/// 7 EmotionVoice, 8 SystemAlert, 9 effectSpecialSkill, 10 PCVoice (s_apszCategory, soundeventmgr.cpp:884).
/// The main volume is already in each category's volume (GetCategoryVolume, gameoptionstruct.cpp:2757: step * main / 100);
/// the sound service's own SetVolume (soundservice.cpp:349) reaches only the net stream sound, which is not played here.
/// </summary>
public sealed class SoundMix
{
    public const int CategoryCount = 11;
    public static readonly SoundMix Shared = new();

    readonly float[] volume = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
    readonly bool[] mute = new bool[CategoryCount];

    /// <summary>Counts every change, so a reader can tell it must reapply.</summary>
    public int Version { get; private set; }
    /// <summary>The music system's mute (SetMusicMute): SetAllMute and SetCategoryMute(2) set it (soundeventmgr.cpp:1700, 1715).</summary>
    public bool MusicMuted { get; private set; }
    /// <summary>The movie sound's mute: SetAllMute calls CUIService::FUN_141adbf70 -> UIVideoContents::SetVideoMuted
    /// (soundeventmgr.cpp:1721, uiservice.cpp:1241).</summary>
    public bool MovieMuted { get; private set; }
    /// <summary>The music volume of the last apply (SetCategoryVolume(2): m_pMusicSystem->setVolume, soundeventmgr.cpp:1673).</summary>
    public float MusicVolume => volume[2];
    /// <summary>The movie volume of the last apply (<see cref="SoundVolumes.MovieVolume"/>).</summary>
    public float MovieVolume { get; private set; } = 1f;
    /// <summary>The main volume of the last apply (<see cref="SoundVolumes.MainVolume"/>, 0..1): already folded into every
    /// category volume; the night mode compressor's threshold follows it (NightModeOptions.ThresholdFor).</summary>
    public float MainVolume { get; private set; } = 1f;
    /// <summary>The app has the focus (g_bAppActive, windowservice.cpp:801-831).</summary>
    public bool AppActive { get; private set; } = true;
    /// <summary>Optional background volume percentage (0..100; 100 = unchanged when unfocused with PlayAll on).</summary>
    public int BackgroundVolumePercent { get; private set; } = FrameLimiter.DefaultBgVolume;
    /// <summary>Linear gain scale applied when unfocused while PlayAll is on (1 when focused, when muted in background,
    /// or when <see cref="BackgroundVolumePercent"/> is 100).</summary>
    public float BackgroundScale => (!AppActive && !mutedByBackground) ? BackgroundVolumePercent / 100f : 1f;
    bool mutedByBackground;

    /// <summary>The "other players' volume" option's range and default (a port option; 100 = the client's mix).</summary>
    public const int MinOtherPlayersVolume = 0, MaxOtherPlayersVolume = 100, DefaultOtherPlayersVolume = 100;
    /// <summary>The volume percentage (0..100) of the sounds whose source is another player: their skills' and hits'
    /// effect sounds, their voices and emotes, their instruments. The player's own sounds, NPCs and music keep theirs.</summary>
    public int OtherPlayersPercent { get; private set; } = DefaultOtherPlayersVolume;
    /// <summary>The linear gain of <see cref="OtherPlayersPercent"/> (1 at the default).</summary>
    public float OtherPlayersScale => OtherPlayersPercent / 100f;
    /// <summary>The gain of a sound whose effect owner has relation <paramref name="kind"/> (3 = another player,
    /// EffectSkipTable's relations): <see cref="OtherPlayersScale"/> for another player's, else 1.</summary>
    public float OwnerScale(int kind) => kind == 3 ? OtherPlayersScale : 1f;

    /// <summary>Sets <see cref="OtherPlayersPercent"/> (clamped to 0..100) and bumps <see cref="Version"/> on change.</summary>
    public void SetOtherPlayersVolume(int percent)
    {
        int clamped = Math.Clamp(percent, MinOtherPlayersVolume, MaxOtherPlayersVolume);
        if (OtherPlayersPercent == clamped) return;
        OtherPlayersPercent = clamped;
        Version++;
    }

    /// <summary>Sets the optional background volume percentage (0..100) and bumps <see cref="Version"/> on change.</summary>
    public void SetBackgroundVolume(int percent)
    {
        int clamped = FrameLimiter.ClampBackgroundVolume(percent);
        if (BackgroundVolumePercent == clamped) return;
        BackgroundVolumePercent = clamped;
        Version++;
    }

    /// <summary>Port extension, the Sound tab's combat volume in percent: the gain of the combat bus (skills, hits and
    /// monsters, <c>SoundCategories.CombatBus</c>), which sends to the effect bus. 100 (the default) is the sound before the
    /// option.</summary>
    public int CombatVolumePercent { get; private set; } = DefaultCombatVolume;
    public const int MinCombatVolume = 0, MaxCombatVolume = 100, DefaultCombatVolume = 100;
    /// <summary>The combat bus's linear gain, <see cref="CombatVolumePercent"/> / 100.</summary>
    public float CombatScale => CombatVolumePercent / 100f;

    /// <summary>Sets <see cref="CombatVolumePercent"/> (clamped to 0..100) and bumps <see cref="Version"/> on change.</summary>
    public void SetCombatVolume(int percent)
    {
        int clamped = Math.Clamp(percent, MinCombatVolume, MaxCombatVolume);
        if (CombatVolumePercent == clamped) return;
        CombatVolumePercent = clamped;
        Version++;
    }

    /// <summary>A combat volume from the settings file or environment: a whole percent 0..100 (a trailing % allowed);
    /// anything else is not <paramref name="known"/> and gives the default.</summary>
    public static int ParseCombatVolume(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultCombatVolume;
        var s = text.Trim().TrimEnd('%').Trim();
        if (int.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pct)
            && pct >= MinCombatVolume && pct <= MaxCombatVolume) return pct;
        known = false;
        return DefaultCombatVolume;
    }

    public float Volume(int category) => (uint)category < CategoryCount ? volume[category] : 1f;
    public bool Muted(int category) => (uint)category < CategoryCount && mute[category];
    /// <summary>What a sound of <paramref name="category"/> plays at on top of its own volume: 0 while muted, scaled by
    /// <see cref="BackgroundScale"/> when unfocused. A sound in no category (-1) is under no category option: BackgroundScale.</summary>
    public float Gain(int category) => (uint)category >= CategoryCount ? BackgroundScale : mute[category] ? 0f : volume[category] * BackgroundScale;

    /// <summary>FUN_14125fe20 (gameoptionstruct.cpp:2727-2752) after <see cref="SoundVolumes.From"/>: each slot's volume,
    /// then SetAllMute (the inactive-window mute is in <paramref name="v"/>.AllMute already). Preserves
    /// <see cref="BackgroundVolumePercent"/> while unfocused when PlayAll is on (v.AllMute == false).</summary>
    public void Apply(SoundVolumes v)
    {
        for (int i = 0; i < CategoryCount; i++) volume[i] = v.Category[i];
        MovieVolume = v.MovieVolume;
        MainVolume = v.MainVolume;
        mutedByBackground = !AppActive && v.AllMute;
        SetAllMute(v.AllMute);
    }

    /// <summary>CSoundEventMgr::SetCategoryVolume (@0x14177da80, soundeventmgr.cpp:1667-1682): the category's volume (slot 2 is
    /// also the music system's volume, <see cref="MusicVolume"/>). The sound fades (<see cref="SoundFades"/>) write through it.</summary>
    public void SetCategoryVolume(int category, float v)
    {
        if ((uint)category >= CategoryCount) return;
        volume[category] = v;
        Version++;
    }

    /// <summary>CSoundEventMgr::SetAllMute (soundeventmgr.cpp:1711-1723).</summary>
    public void SetAllMute(bool on)
    {
        MusicMuted = on;
        for (int i = 0; i < CategoryCount; i++) mute[i] = on;
        MovieMuted = on;
        Version++;
    }

    /// <summary>CSoundEventMgr::SetCategoryMute (soundeventmgr.cpp:1697-1706).</summary>
    public void SetCategoryMute(int category, bool on)
    {
        if ((uint)category >= CategoryCount) return;
        if (category == 2) MusicMuted = on;
        mute[category] = on;
        Version++;
    }

    /// <summary>The window got the focus (WM_ACTIVATEAPP, windowservice.cpp:801-811): unless "play in the background" is
    /// on, CSoundService::FUN_1417ae840(0) (soundservice.cpp:370-391) sets every category's mute to the mute-all option
    /// (categories only, leaving MovieMuted as SetAllMute left it on deactivate). When PlayAll is on, restores full volume
    /// if background attenuation was active.</summary>
    public void AppActivated(GameOption.Sound options)
    {
        AppActive = true;
        bool wasBgMuted = mutedByBackground;
        mutedByBackground = false;
        if (!wasBgMuted && (options == null || options.PlayAll))
        {
            if (BackgroundVolumePercent < FrameLimiter.MaxBgVolume) Version++;
            return;
        }
        bool muteAll = options?.MuteAll ?? false;
        foreach (int c in RestoreOrder) SetCategoryMute(c, muteAll);
    }

    /// <summary>The window lost the focus (windowservice.cpp:819-831): unless "play in the background" is on,
    /// CSoundService::FUN_1417ae840(1) mutes all. When PlayAll is on, bumps <see cref="Version"/> if
    /// <see cref="BackgroundVolumePercent"/> &lt; 100 so buses apply background attenuation.</summary>
    public void AppDeactivated(GameOption.Sound options)
    {
        AppActive = false;
        if (options == null || options.PlayAll)
        {
            mutedByBackground = false;
            if (BackgroundVolumePercent < FrameLimiter.MaxBgVolume) Version++;
            return;
        }
        mutedByBackground = true;
        SetAllMute(true);
    }

    /// <summary>The order FUN_1417ae840(0) unmutes in (soundservice.cpp:378-388).</summary>
    static readonly int[] RestoreOrder = { 0, 9, 1, 2, 3, 4, 7, 5, 8, 6, 10 };
}
