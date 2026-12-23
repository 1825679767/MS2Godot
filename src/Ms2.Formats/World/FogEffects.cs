using System;
using System.Collections.Generic;

namespace Ms2.Formats.World;

/// <summary>
/// The running fog effects of a field (CFogEffect, fogeffectparam.cpp:81-170). Each takes the depth fog shown when it is made
/// (vfunc_3: GetFog) and moves it to its own over its duration, from its start delay on; at its end, or when it is stopped
/// before, the fog is its own (vfunc_7) and stays, until another effect or the field sets it. The effects run in the order
/// they were made (CEffectService's map by rising group id, effectservice.h:198), so of two running ones the later is seen, and
/// each running one covers what anything else set since the last frame.
/// Two things differ from the client. It steps outside 0..1 too, before the start and on in a loop past the duration; here the fog
/// waits for the start and a loop holds its end (no fog part of either data set has a delay or a loop). And it sets an ended
/// effect's fog after that frame's steps, one frame over the effect that replaced it; here the running one is kept.
/// Nothing runs and nothing is allocated while <see cref="Count"/> is 0.
/// </summary>
public sealed class FogEffects
{
    struct Run
    {
        public FogState From, To;
        public float Age, Duration;   // the seconds since the start, under 0 in the start delay
        public bool Loop, Stopped;
        public int Handle;
    }

    readonly Func<FogState> now;
    readonly Action<FogState> show;
    readonly List<Run> runs = new();
    bool open;

    /// <param name="now">The depth fog shown now (ApplyEffect::GetFog).</param>
    /// <param name="show">Sets it (ApplyEffect::SetFogRange with the field's own on or off).</param>
    public FogEffects(Func<FogState> now, Action<FogState> show) { this.now = now; this.show = show; }

    /// <summary>The effects that run.</summary>
    public int Count => open ? runs.Count : 0;

    /// <summary>The field's own fog stands: the effects made while the field was built begin here, from it.</summary>
    public void Open()
    {
        open = true;
        for (int i = 0; i < runs.Count; i++) runs[i] = runs[i] with { From = now() };
    }

    /// <summary>Starts a fog part; false when the client makes none of it (<see cref="Makes"/>). <paramref name="handle"/> names it
    /// for <see cref="Stop"/>, 0 for an effect that is not kept.</summary>
    public bool Start(EffectPart part, int handle)
    {
        if (part.Fog == null || !Makes(part, handle != 0)) return false;
        runs.Add(new Run { From = now(), To = part.Fog.State, Age = -part.StartDelay, Duration = part.Duration, Loop = part.Loop, Handle = handle });
        return true;
    }

    /// <summary>Whether a fog part makes an effect: not one without a loop and a duration (CEffectParam::vfunc_2,
    /// effectservice.cpp:667-685), nor a loop of an effect that is not <paramref name="kept"/>, which nothing could end
    /// (CreateEffect, effectservice.cpp:347-352).</summary>
    public static bool Makes(EffectPart part, bool kept) => part.Loop ? kept : MathF.Abs(part.Duration) > 1e-4f;

    /// <summary>Stops a kept effect's fog, by a fade too (CEffect::vfunc_5 and vfunc_6): the next step shows its end.</summary>
    public void Stop(int handle)
    {
        if (handle == 0) return;
        for (int i = 0; i < runs.Count; i++)
            if (runs[i].Handle == handle) runs[i] = runs[i] with { Stopped = true };
    }

    /// <summary>One frame of <paramref name="seconds"/>.</summary>
    public void Step(float seconds)
    {
        if (!open) return;
        FogState shown = default;
        bool any = false, running = false;
        int left = 0;
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            r.Age += seconds;
            if (r.Stopped || !r.Loop && r.Age > r.Duration)
            {
                if (!running) { shown = r.To; any = true; }
                continue;
            }
            runs[left++] = r;
            if (r.Age < 0) continue;
            shown = FogState.Blend(r.From, r.To, r.Duration > 0 ? Math.Min(r.Age / (double)r.Duration, 1.0) : 1.0);
            any = running = true;
        }
        runs.RemoveRange(left, runs.Count - left);
        if (any) show(shown);
    }
}
