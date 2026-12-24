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
    /// <summary>CSoundEventMgr's bgm category (the music system's volume, <see cref="SoundMix.MusicVolume"/>).</summary>
    public const int BgmCategory = 2;
    /// <summary>SetSoundFade's nFadeTime (uicutscenemovie.cpp:205-211).</summary>
    public const int CutSceneFadeMs = 1000;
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
    int heldOut;   // one bit per category: the cut scene pane's fade out holds it (see HoldOut)

    public SoundFades(SoundMix mix, Func<long> clockMs) { this.mix = mix; this.clockMs = clockMs; }

    /// <summary>The system clock in milliseconds, for a player.</summary>
    public static long SystemClockMs() => Environment.TickCount64;

    public bool Running => activeCount > 0;

    bool SetSlot(int category, int mode, float volume, int ms)
    {
        if ((uint)category >= SoundMix.CategoryCount) return false;
        if (mode == FadeIn && HeldOut(category)) return false;   // a held category stays out until the hold ends
        if (!slots[category].Active) activeCount++;
        slots[category] = new Fade { Active = true, Mode = mode, Volume = volume, StartMs = clockMs(), PeriodMs = ms };
        return true;
    }

    /// <summary>StartFadeIn @0x14177ddf0 (:1744-1753): mode 1, the volume the category has now, the timer started.
    /// Port: the category goes to 0 in the same call, as the fade's first frame is (ratio 0 of the volume), so the
    /// volume the caller just applied (the cut scene's and the instrument's reapply come first, as in the client) is not
    /// heard for the frame before <see cref="Update"/> runs. The caller pushes the mix to the buses after this call.
    /// A zero-length fade keeps the volume (no ramp to start).</summary>
    public void StartFadeIn(int category, int ms)
    {
        if ((uint)category >= SoundMix.CategoryCount) return;
        // a second start with no reapply between: the first one's goal stays, else the 0 it wrote would become the goal
        var running = slots[category];
        float goal = running.Active && running.Mode == FadeIn ? running.Volume : mix.Volume(category);
        if (SetSlot(category, FadeIn, goal, ms)) mix.SetCategoryVolume(category, ms > 0 ? 0f : goal);
    }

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
        if (HeldOut(EnvironmentCategory)) return;   // a cut scene holds the environment out (HoldOut)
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

    /// <summary>
    /// The cut scene pane's fade out (m_bSoundFaded, UICutSceneMovie::SetSoundFade @0x14190f270, uicutscenemovie.cpp:197-213)
    /// holds categories 2 and 1 out until the movie's end fades them back in (vfunc_53 @0x14190ed50, :113). The client's
    /// FUN_14125fe20 reapply leaves a category alone only while its fade runs (the next UpdateFades overwrites it); after the
    /// 1 s fade, an instrument Release (instrumentmanager.cpp:1412-1422), a map leave (:283-291), the options apply
    /// (gameoptionstruct.cpp:647) or a sound device reload (soundservice.cpp:940) gives bgm and environment back mid-movie.
    /// Deviation: the hold keeps them at 0 until vfunc_53 for every reapply here (<see cref="Reapply"/>, <see cref="ReassertHolds"/>):
    /// an options save, an instrument player leaving, a field answer or a field build that comes during the movie.
    /// While held, a fade in is ignored and a reapply leaves the category at its fade out's value (0 once the fade is over).
    /// </summary>
    public void HoldOut(int category, bool on)
    {
        if ((uint)category >= SoundMix.CategoryCount) return;
        if (on) heldOut |= 1 << category;
        else heldOut &= ~(1 << category);
    }

    public bool HeldOut(int category) => (uint)category < SoundMix.CategoryCount && (heldOut & (1 << category)) != 0;

    /// <summary>
    /// The sound options applied again (FUN_14125fe20, gameoptionstruct.cpp:2727-2752): a running fade of the environment (1)
    /// or bgm (2) category is dropped so the saved volume stays, unless the category is held out (<see cref="HoldOut"/>):
    /// then its fade goes on and, once the fade is over, it stays at 0. Zero allocations.
    /// </summary>
    public void Reapply(SoundVolumes v)
    {
        if (!HeldOut(EnvironmentCategory)) Cancel(EnvironmentCategory);
        if (!HeldOut(BgmCategory)) Cancel(BgmCategory);
        mix.Apply(v);
        ReassertHolds();
    }

    /// <summary>After a volume apply that bypasses <see cref="Reapply"/> (the field audio's open on a field build): a held
    /// category goes back to its fade out's value (0 once the fade is over). Nothing to do without a hold. Zero allocations.</summary>
    public void ReassertHolds()
    {
        if (heldOut == 0) return;
        Update();   // a held fade that still runs sets its value now, not one frame late
        for (int cat = 0; cat < slots.Length; cat++)
            if (HeldOut(cat) && !slots[cat].Active) mix.SetCategoryVolume(cat, 0f);
    }

    /// <summary>UICutSceneMovie::SetSoundFade's body (@0x14190f270, uicutscenemovie.cpp:197-213): the saved sound options are
    /// applied again (FUN_14125fe20), then categories 2 (bgm) and 1 (environment) fade out or in over
    /// <paramref name="ms"/>. The fade out holds them out (<see cref="HoldOut"/>) and the fade in ends the hold first.</summary>
    public void CutSceneFade(bool fade, SoundVolumes saved, int ms = CutSceneFadeMs)
    {
        if (!fade) HoldCutScene(false);
        Reapply(saved);
        if (fade) { StartFadeOut(BgmCategory, ms); StartFadeOut(EnvironmentCategory, ms); HoldCutScene(true); }
        else { StartFadeIn(BgmCategory, ms); StartFadeIn(EnvironmentCategory, ms); }
    }

    /// <summary>The hold ends with no fade (a session that leaves with its movie's fade still out): the saved volumes come back
    /// at once. False when nothing was held.</summary>
    public bool EndCutSceneHold(SoundVolumes saved)
    {
        if (!HeldOut(BgmCategory) && !HeldOut(EnvironmentCategory)) return false;
        HoldCutScene(false);
        Reapply(saved);
        return true;
    }

    void HoldCutScene(bool on)
    {
        HoldOut(BgmCategory, on);
        HoldOut(EnvironmentCategory, on);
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
