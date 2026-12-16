namespace Ms2.Formats.World;

/// <summary>
/// CNifEffect's material alpha fade-out (vfunc_6 @0x14154af40, nifeffectparam.cpp:899-918; vfunc_9 @0x14154a7e0,
/// :808-830; DuplicatedAlphaController::Update @0x141548880, :335-347; AddFadeOutController @0x14154b630, :1022-1037)
/// and stop survival rule (vfunc_5 @0x14154aef0, :888-893; vfunc_11 @0x14154b1b0, :946-966).
/// <para>On a fade request, every material's alpha (whether driven by an NiAlphaController or static) scales linearly
/// from 1 to 0 over <see cref="Duration"/> seconds, then ends the effect; parts with <see cref="EffectPart.OffFadeOut"/>
/// ignore the fade (:901-902). Value type; allocates nothing.</para>
/// </summary>
public struct NifEffectFade
{
    float scale;

    /// <summary>Whether a fade-out is currently running.</summary>
    public bool Active { get; private set; }

    /// <summary>Total fade-out duration in seconds (CNifEffect::m_fFadeTime).</summary>
    public float Duration { get; private set; }

    /// <summary>Seconds elapsed since <see cref="Start"/>.</summary>
    public float Elapsed { get; private set; }

    /// <summary>Current alpha multiplier in [0, 1] (DuplicatedAlphaController::m_fScale): 1 while idle.</summary>
    public float Scale => Active ? scale : 1f;

    /// <summary>True when a nif part stays alive on CEffectService::FUN_1411a6060 (CNifEffect::vfunc_5 @0x14154aef0,
    /// nifeffectparam.cpp:888-893): <c>notForceStop</c> is set and the part is not looping (vfunc_11 returns 0 for a
    /// looping part, :948-949).</summary>
    public static bool SurvivesStop(bool notForceStop, bool loop) => notForceStop && !loop;

    /// <summary>True when a surviving nif part detaches from its actor onto the world effect root (CNifEffect::vfunc_11
    /// @0x14154b1b0, nifeffectparam.cpp:950-964: attachType 1 = Node / attachToNode only).</summary>
    public static bool DetachesOnStop(int attachKind) => attachKind == 1;

    /// <summary>Starts fading out over <paramref name="seconds"/> (CNifEffect::vfunc_6, :899-904). Ignored when
    /// <paramref name="offFadeOut"/> is set.</summary>
    public void Start(float seconds, bool offFadeOut)
    {
        if (offFadeOut) return;
        Active = true;
        Duration = seconds;
        Elapsed = 0f;
        scale = seconds <= 1e-6f ? 0f : 1f;
    }

    /// <summary>Advances the fade by <paramref name="dt"/> seconds (CNifEffect::vfunc_9, :808-830). Returns true once
    /// <see cref="Scale"/> reaches 0 (the effect ends, m_b2d = true).</summary>
    public bool Step(float dt)
    {
        if (!Active) return false;
        if (dt > 0f) Elapsed += dt;
        if (Duration <= 1e-6f) { scale = 0f; return true; }
        float s = (Duration - Elapsed) / Duration;
        if (s <= 0f) { scale = 0f; return true; }
        scale = s > 1f ? 1f : s;
        return false;
    }

    /// <summary>Resets to idle (for pooled effect restarts).</summary>
    public void Reset()
    {
        Active = false;
        Duration = 0f;
        Elapsed = 0f;
        scale = 1f;
    }
}
