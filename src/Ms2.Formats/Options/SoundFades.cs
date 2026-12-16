namespace Ms2.Formats.Options;

/// <summary>
/// The running volume fades of CSoundEventMgr's categories (m_mapFades, one per category, soundeventmgr.h:282): StartFadeIn
/// (@0x14177ddf0) and StartFadeOut (@0x14177dea0) store the category's volume at the start and a timer of the given
/// milliseconds, replacing a fade the category already has (soundeventmgr.cpp:1744-1764); <see cref="Update"/> is UpdateFades
/// (@0x14177bbc0, soundeventmgr.cpp:1063-1097), run from CSoundEventMgr::Update each frame. The clock is injected (the
/// client's Timer reads the service clock, timer.cpp:39-60, 91-95, 159-164). Fixed-slot storage: zero per-frame allocations.
/// </summary>
public sealed class SoundFades
{
    public const int EnvironmentCategory = 1;
    /// <summary>CSoundEventMgr::FadeInEnvironmentSounds (@0x14177b900, soundeventmgr.cpp:1004-1009): StartFadeIn(1, 1000).</summary>
    public const int EnvironmentFadeInMs = 1000;
    /// <summary>Smooth linear exit tail for carried dying ambient voices on field leave (worldservice_1.cpp:10008, soundeventmgr.cpp:1014-1025).</summary>
    public const float EnvironmentFadeOutSeconds = 0.4f;

    const int FadeIn = 1, FadeOut = 2;

    struct Fade
    {
        public bool Active;
        public int Mode;
        public float Volume;
        public long StartMs;
        public int PeriodMs;
    }

    readonly SoundMix mix;
    readonly Func<long> clockMs;
    readonly Fade[] slots = new Fade[SoundMix.CategoryCount];
    int activeCount;

    public SoundFades(SoundMix mix, Func<long> clockMs) { this.mix = mix; this.clockMs = clockMs; }

    /// <summary>The system clock in milliseconds, for a player.</summary>
    public static long SystemClockMs() => Environment.TickCount64;

    public bool Running => activeCount > 0;

    void SetSlot(int category, int mode, float volume, int ms)
    {
        if ((uint)category >= SoundMix.CategoryCount) return;
        if (!slots[category].Active) activeCount++;
        slots[category] = new Fade { Active = true, Mode = mode, Volume = volume, StartMs = clockMs(), PeriodMs = ms };
    }

    /// <summary>StartFadeIn @0x14177ddf0 (:1744-1753): mode 1, the volume the category has now, the timer started.</summary>
    public void StartFadeIn(int category, int ms) => SetSlot(category, FadeIn, mix.Volume(category), ms);

    /// <summary>StartFadeOut @0x14177dea0 (:1755-1764): mode 2, the volume the category has now, the timer started.</summary>
    public void StartFadeOut(int category, int ms) => SetSlot(category, FadeOut, mix.Volume(category), ms);

    /// <summary>
    /// CSoundEventMgr::FadeInEnvironmentSounds (@0x14177b900, soundeventmgr.cpp:1004-1009, from WorldService field load
    /// complete worldservice_1.cpp:6929): ramps category 1 (environment) from 0 to <paramref name="targetVolume"/> over
    /// <paramref name="ms"/> (default 1000 ms). Immediately zeroes category 1 so newly starting ambient loops enter
    /// silently on frame 0 instead of popping for one frame at full volume.
    /// </summary>
    public void FadeInEnvironment(float targetVolume, int ms = EnvironmentFadeInMs)
    {
        float target = targetVolume < 0f ? 0f : targetVolume;
        SetSlot(EnvironmentCategory, FadeIn, target, ms);
        mix.SetCategoryVolume(EnvironmentCategory, ms > 0 ? 0f : target);
    }

    /// <summary>Linearly advances a dying ambient voice's gain from <paramref name="startLinear"/> to 0 over
    /// <paramref name="durationSeconds"/>. Returns true while still fading; false once silent/done. Zero allocations.</summary>
    public static bool StepExitRamp(float startLinear, float elapsedSeconds, float durationSeconds, bool muted, out float linear)
    {
        if (muted || startLinear <= 1e-6f || durationSeconds <= 0f || elapsedSeconds >= durationSeconds)
        {
            linear = 0f;
            return false;
        }
        float t = elapsedSeconds <= 0f ? 0f : elapsedSeconds / durationSeconds;
        linear = startLinear * (1f - t);
        return linear > 1e-6f;
    }

    /// <summary>Drops any active fade on <paramref name="category"/> so a subsequent <see cref="Update"/> does not overwrite an explicit volume restore.</summary>
    public void Cancel(int category)
    {
        if ((uint)category >= SoundMix.CategoryCount || !slots[category].Active) return;
        slots[category] = default;
        activeCount--;
    }

    /// <summary>UpdateFades: a timer that no longer runs (Timer::IsRunning: its period is not 0 and the elapsed time is less than
    /// it) ends its fade with the final volume (0 for a fade out, the stored volume for a fade in) and drops it; a running fade
    /// sets (1 - ratio) * volume or ratio * volume. Returns true when a volume was set. Zero allocations.</summary>
    public bool Update()
    {
        if (activeCount == 0) return false;
        long now = clockMs();
        bool set = false;
        for (int cat = 0; cat < slots.Length; cat++)
        {
            ref var f = ref slots[cat];
            if (!f.Active) continue;
            long elapsed = f.PeriodMs == 0 ? 0 : now - f.StartMs;
            bool running = f.PeriodMs != 0 && elapsed < f.PeriodMs;
            if (!running)
            {
                mix.SetCategoryVolume(cat, f.Mode == FadeOut ? 0f : f.Volume);
                f = default;
                activeCount--;
            }
            else
            {
                float ratio = (float)elapsed / f.PeriodMs;
                mix.SetCategoryVolume(cat, f.Mode == FadeOut ? (1f - ratio) * f.Volume : ratio * f.Volume);
            }
            set = true;
        }
        return set;
    }
}
