using System;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// The clock every full-screen post effect runs on (monochrome, radialBlur, screenMasking, gaussianBlur, postShimmer):
/// CScreenEffectBase (@0x140dbd4c0, posteffectparam.cpp:212-371). The states are 0 off, 1 fading out, 2 held and 3 fading in
/// with an alpha 0 to 1; the effect's value is (max - min) * t + min with t the alpha, 1 - alpha while fading out (each kind's
/// vfunc_7), and its post step draws from its start to its stop. An effect with no fade holds the full value from its first
/// frame. A looping fade holds the full value until the effect is asked to end (vfunc_3 @0x140dbd9c0: fade start and hold
/// become 0, the duration the fade end, loop off), which then fades it out over the fade end. The remove of a one-time effect
/// is that request (CEffectService::FUN_1411a6060 calls vfunc_5, which calls ApplyEffect::FUN_1409a3f80 and so vfunc_3).
/// </summary>
public class PostEffectClock
{
    readonly EffectPostParam param;
    readonly float min, max;
    float duration, fadeStart, fadeEnd, hold;
    bool loop, ending, started, stopped;
    double startTime;
    int state;
    float alpha;

    public PostEffectClock(EffectPostParam param)
    {
        this.param = param;
        min = param.EffectiveMin;
        max = param.EffectiveMax;
        duration = param.Duration;
        fadeStart = param.FadeStart; fadeEnd = param.FadeEnd; hold = param.Hold;
        loop = param.Loop;
        if (!loop && !param.UseFade) ending = true;
        if (param.UseFade) duration = fadeStart + fadeEnd + hold;
    }

    /// <summary>The effect has started and not stopped: its post step draws (SetStepActive(step, true / false)).</summary>
    public bool Active { get; private set; }
    /// <summary>The kind's shader constant: the mask's share, the saturation, the blur's reach, the shimmer's strength.</summary>
    public float Value { get; private set; }
    public int State => state;
    public float Alpha => alpha;
    /// <summary>The effect is over (stopped, or never started).</summary>
    public bool Done => stopped;

    /// <summary>CScreenEffectBase::vfunc_1 and the kinds' own: the clock starts at <paramref name="now"/> (game seconds) and a
    /// fade in begins at state 3 with the kind's least value; a mask or a shimmer starts at 0
    /// (<see cref="EffectPostParam.ZeroAtStart"/>).</summary>
    public void Start(double now)
    {
        startTime = now;
        stopped = false;
        started = true;
        if (param.UseFade && !Near0(fadeStart)) state = 3;
        SetState(state, 0);
        Active = true;
        Value = param.ZeroAtStart ? 0f : min;
    }

    /// <summary>CScreenEffectBase::vfunc_2: one frame at <paramref name="now"/>; false when the effect is over.</summary>
    public bool Tick(double now)
    {
        if (!started) return true;
        if (stopped) return false;
        float elapsed = (float)(now - startTime);
        bool holdState = false;
        if (elapsed >= duration)
        {
            if (ending) { Stop(); return false; }
            if (Near0(duration)) holdState = true;
            else if (!loop) ending = true;
        }
        if (holdState) { SetState(state, 1f); return true; }
        if (!param.UseFade) { SetState(0, 1f); return true; }
        if (elapsed < fadeStart)
            SetState(3, Ease(elapsed / fadeStart, param.FadeStartInterpolator));
        else if (elapsed < fadeStart + hold)
            SetState(2, 1f);
        else if (elapsed <= fadeStart + hold + fadeEnd)
        {
            if (loop) SetState(2, 1f);
            else SetState(1, Ease((elapsed - (fadeStart + hold)) / fadeEnd, param.FadeEndInterpolator));
        }
        else if (loop) SetState(2, 1f);
        else SetState(1, 1f);
        return true;
    }

    /// <summary>CScreenEffectBase::vfunc_3: the request to end. A fade effect fades out over its fade end from now; another
    /// effect ends at its duration, or at once when it loops.</summary>
    public void RequestEnd(double now)
    {
        if (started)
        {
            if (param.UseFade)
            {
                fadeStart = 0; hold = 0; duration = fadeEnd;
                startTime = now;
                loop = false; ending = true;
                return;
            }
            ending = true;
            if (!loop) return;
        }
        Stop();
    }

    /// <summary>The kinds' vfunc_4: state 0 and the step off.</summary>
    public void Stop()
    {
        SetState(0, 0);
        stopped = true;
        Active = false;
        Value = param.ZeroAtStart ? 0f : min;
    }

    /// <summary>CScreenEffectBase::SetState: the alpha clamped; a changed state or alpha sets the value (vfunc_7).</summary>
    void SetState(int newState, float newAlpha)
    {
        newAlpha = Math.Clamp(newAlpha, 0f, 1f);
        if (newState != state || !Near(alpha, newAlpha))
        {
            float t = newState == 1 ? 1f - newAlpha : newAlpha;
            Value = (max - min) * t + min;
            state = newState;
            alpha = newAlpha;
        }
    }

    /// <summary>FUN_141b6fe40 @0x141b6fe40 (util.cpp:783): the curve of <see cref="TimeScaleRamp.Ease"/> clamped to 0..1.</summary>
    public static float Ease(float t, int curve) => Math.Clamp(TimeScaleRamp.Ease(t, curve), 0f, 1f);

    static bool Near0(float v) => MathF.Abs(v) < 1e-5f;
    static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-5f;
}
