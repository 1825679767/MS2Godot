using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>
/// The low-HP screen effect's state: UIDamageEffect's HP decision (uidamageeffect.cpp @0x1419107d0) and the uidamageeffect
/// movie's AS3 class scaleform.ms2.entity.DamageEffect, which owns the show and hide tweens and the alpha. The Godot node
/// draws <see cref="Visible"/>, <see cref="Alpha"/> and <see cref="PulseSpeed"/>; this class allocates nothing.
/// Intentional improvements over the original client:
/// <list type="bullet">
/// <item>Dead hide (default-on): HP &lt;= 0 (or dead) counts as not-low so the red vignette fades out instead of staying on
/// while waiting under a tombstone (original vfunc_oa0_3 treated 0% &lt;= 30% as low).</item>
/// <item>Hide-tween race fix (default-on): ChangeHp checks target visibility (<c>Visible &amp;&amp; tween != Hide</c>) instead
/// of raw <c>Visible</c>, so taking damage back below threshold mid-hide reverses smoothly into a show tween instead of
/// leaving the warning stuck off.</item>
/// <item>Optional urgency curve (Experimental -> Combat, off by default): scales target alpha progressively (40% at threshold,
/// 75% at 15% HP, 100% at &lt;= 8% HP), speeds up the pulse below 15%, and optionally queues a soft critical-HP audio cue
/// (<see cref="CriticalAudioKey"/>) below 15%.</item>
/// </list>
/// </summary>
public sealed class DamageEffectState
{
    /// <summary>The AS3 show and hide tweens' length: Tween(100, ...), linear (CLIK Tween with no ease).</summary>
    public const double TweenMs = 100;
    /// <summary>Critical HP threshold (%) where optional urgency pulse speed and audio cue engage.</summary>
    public const float CriticalHpPercent = 15f;
    /// <summary>Extreme low-HP threshold (%) where optional urgency reaches full MaxAlpha and 2x pulse speed.</summary>
    public const float ExtremeHpPercent = 8f;
    /// <summary>Interval (ms) between optional critical-HP audio cues while staying at or below 15% HP.</summary>
    public const double AudioRepeatMs = 2500;
    /// <summary>Minimum gap (ms) before re-triggering the audio cue when HP bounces across 15%.</summary>
    public const double AudioMinGapMs = 800;
    /// <summary>System sound key (table/systemsound.xml, present on KMS and GMS2) for the optional critical-HP audio cue.</summary>
    public const string CriticalAudioKey = "system_DangerWarning";

    enum TweenKind : byte { None, Show, Hide }

    float lowPercent;                   // UIDamageEffect m_fLowHpPercent, the AS3 m_minHPPercent ("init"'s first argument)
    float lastPercent = 100f;
    bool lowSent;                       // m_nLowHp
    TweenKind tween;                    // the AS3 m_showtween / m_hidetween; at most one runs
    double tweenFrom, tweenTo, tweenT;
    bool audioPending;
    double audioCooldownMs;

    /// <summary>The local player's health is at or under the threshold.</summary>
    public bool Low => lowSent;
    /// <summary>The AS3 m_maxAlpha: 1 from the ctor, then setAlpha's argument x 0.01.</summary>
    public double MaxAlpha { get; private set; } = 1;
    /// <summary>The entity's visible flag.</summary>
    public bool Visible { get; private set; }
    /// <summary>The entity's alpha.</summary>
    public double Alpha { get; private set; } = 1;
    /// <summary>A show or hide tween is running.</summary>
    public bool Tweening => tween != TweenKind.None;
    /// <summary>On UIStatusEventDispatcher's listeners (FUN_141b0cd00 adds it, FUN_141b0cd90 takes it off): the HP events
    /// reach <see cref="Hp"/> only then.</summary>
    public bool Listening { get; private set; } = true;
    /// <summary>Optional progressive urgency mode (Off = exact original flat alpha and 1x pulse).</summary>
    public CombatOptions.LowHpUrgencyMode Urgency { get; private set; }
    /// <summary>Current timeline playback speed multiplier for the vignette pulse (1.0 when Off or above 15% HP).</summary>
    public float PulseSpeed { get; private set; } = 1f;
    /// <summary>True while the warning is active (not hiding) and HP is in the critical (&lt;= 15%) band.</summary>
    public bool IsCritical => Visible && tween != TweenKind.Hide && lastPercent > 0f && lastPercent <= CriticalHpPercent;
    /// <summary>Whether the host node needs per-frame <see cref="Advance"/> ticks (tweening, critical audio repeat, or audio cooldown drain).</summary>
    public bool NeedsProcess => Tweening
        || (Urgency == CombatOptions.LowHpUrgencyMode.PulseAudio && (IsCritical || audioCooldownMs > 0));

    /// <summary>
    /// The movie's "init" (OnLoadComplete @0x141910980): the threshold (m_fLowHpPercent, the client constant
    /// DamageEffectMinHPPercent) and the alpha option (CGameOption's interface damageEffectAlpha, 0 to 100).
    /// The AS3 init sets m_minHPPercent, then calls setAlpha.
    /// </summary>
    public void Init(float lowHpPercent, int alphaOption)
    {
        lowPercent = lowHpPercent;
        SetAlpha(alphaOption);
    }

    /// <summary>
    /// The AS3 setAlpha (UIDamageEffect::SetAlpha @0x141910b30, sent from the interface options' save,
    /// CGameOptionInterface::vfunc_10, gameoptionstruct.cpp:388): m_maxAlpha = a x 0.01; the alpha itself changes now
    /// only when the entity is visible and neither tween runs. A running show tween keeps the target it was made with.
    /// </summary>
    public void SetAlpha(double a)
    {
        MaxAlpha = a * 0.01;
        if (!Visible || tween != TweenKind.None) return;
        Alpha = TargetAlpha(lastPercent);
    }

    /// <summary>Updates the optional urgency mode live (Experimental -> Combat).</summary>
    public void SetUrgency(CombatOptions.LowHpUrgencyMode mode)
    {
        if (Urgency == mode) return;
        Urgency = mode;
        if (mode != CombatOptions.LowHpUrgencyMode.PulseAudio) audioPending = false;
        PulseSpeed = ComputePulseSpeed(lastPercent);
        if (!Visible || tween == TweenKind.Hide) return;
        double target = TargetAlpha(lastPercent);
        if (tween == TweenKind.Show) tweenTo = target;
        else Alpha = target;
        if (mode == CombatOptions.LowHpUrgencyMode.PulseAudio && IsCritical && audioCooldownMs <= 0)
            audioPending = true;
    }

    /// <summary>The local player's HP event from UIStatusEventDispatcher: <see cref="HpSlot"/> while <see cref="Listening"/>.</summary>
    public void Hp(long cur, long max, bool dead = false)
    {
        if (Listening) HpSlot(cur, max, dead);
    }

    /// <summary>
    /// FUN_141910660 (@0x141910660, uidamageeffect.cpp:94-101), when the party spectate starts: off the status listeners, the
    /// movie's "onHide" (the hide tween), and the low flag back to 0.
    /// </summary>
    public void HideForObserving()
    {
        Listening = false;
        audioPending = false;
        PulseSpeed = 1f;
        OnHide();
        lowSent = false;
    }

    /// <summary>
    /// FUN_141910700 (@0x141910700, uidamageeffect.cpp:104-112), when the party spectate stops: back on the status listeners,
    /// then the HP slot with the local player's HP (stat 4's current and max); without a local player (null) only the first.
    /// </summary>
    public void ShowAfterObserving((long Cur, long Max)? hp, bool dead = false)
    {
        Listening = true;
        if (hp is { } h) HpSlot(h.Cur, h.Max, dead);
    }

    /// <summary>Returns true once when an optional critical-HP audio cue should play, then arms the repeat cooldown.</summary>
    public bool ConsumeAudioCue()
    {
        if (!audioPending) return false;
        audioPending = false;
        audioCooldownMs = AudioRepeatMs;
        return true;
    }

    /// <summary>
    /// UIStatusEventListener slot 3 (vfunc_oa0_3 @0x1419107d0) with the local player's HP: percent = cur x 100 / max as
    /// unsigned values (100 for max 0). Unlike the original client, dead / cur &lt;= 0 is treated as not-low so the warning
    /// hides on death.
    /// </summary>
    void HpSlot(long cur, long max, bool dead)
    {
        bool isDead = dead || (max > 0 && cur <= 0);
        float percent = max == 0 ? 100.0f : cur <= 0 ? 0.0f : (float)(uint)cur * 100.0f / (float)(uint)max;
        bool low = !isDead && max > 0 && percent <= lowPercent;
        if (low == lowSent && !low) return;
        lowSent = low;
        ChangeHp(percent, low);
    }

    /// <summary>
    /// The AS3 changeHP with the hide-tween race fixed: compares <paramref name="low"/> against target visibility
    /// (<c>Visible &amp;&amp; tween != Hide</c>) so a low-HP hit during a running hide tween reverses smoothly back to Show.
    /// </summary>
    void ChangeHp(float percent, bool low)
    {
        bool wasCritical = IsCritical;
        lastPercent = low ? percent : 100f;
        PulseSpeed = low ? ComputePulseSpeed(percent) : 1f;
        bool shown = Visible && tween != TweenKind.Hide;
        if (low != shown)
        {
            if (low)
            {
                if (!Visible)
                {
                    Alpha = 0;
                    Visible = true;
                }
                OnShow(TargetAlpha(percent));
            }
            else
            {
                audioPending = false;
                if (audioCooldownMs > AudioMinGapMs) audioCooldownMs = AudioMinGapMs;
                OnHide();
            }
        }
        else if (low && Urgency != CombatOptions.LowHpUrgencyMode.Off)
        {
            // HP moved within the low band while already shown: smoothly adjust alpha toward the new urgency level.
            double target = TargetAlpha(percent);
            if (tween == TweenKind.Show) tweenTo = target;
            else if (Math.Abs(Alpha - target) > 1e-6) Start(TweenKind.Show, target);
        }

        if (Urgency == CombatOptions.LowHpUrgencyMode.PulseAudio)
        {
            bool nowCritical = IsCritical;
            if (nowCritical && !wasCritical && audioCooldownMs <= 0) audioPending = true;
            else if (!nowCritical)
            {
                audioPending = false;
                if (audioCooldownMs > AudioMinGapMs) audioCooldownMs = AudioMinGapMs;
            }
        }
    }

    /// <summary>Target alpha for <paramref name="percent"/>: flat <see cref="MaxAlpha"/> when Urgency is Off; progressive
    /// curve (40% at threshold, 75% at 15% HP, 100% at &lt;= 8% HP) when Urgency is on.</summary>
    public double TargetAlpha(float percent)
    {
        if (Urgency == CombatOptions.LowHpUrgencyMode.Off) return MaxAlpha;
        return MaxAlpha * UrgencyIntensity(percent, lowPercent);
    }

    /// <summary>Progressive intensity factor in [0.40, 1.00] for optional urgency mode.</summary>
    public static double UrgencyIntensity(float percent, float threshold)
    {
        if (percent <= ExtremeHpPercent) return 1.0;
        if (percent <= CriticalHpPercent)
        {
            double t = (CriticalHpPercent - percent) / (CriticalHpPercent - ExtremeHpPercent);
            return 0.75 + 0.25 * t;
        }
        float span = Math.Max(1f, threshold - CriticalHpPercent);
        double u = Math.Clamp((threshold - percent) / span, 0.0, 1.0);
        return 0.40 + 0.35 * u;
    }

    float ComputePulseSpeed(float percent)
    {
        if (Urgency == CombatOptions.LowHpUrgencyMode.Off || percent > CriticalHpPercent) return 1f;
        if (percent <= ExtremeHpPercent) return 2.0f;
        float t = (CriticalHpPercent - percent) / (CriticalHpPercent - ExtremeHpPercent);
        return 1.35f + 0.65f * t;
    }

    /// <summary>The AS3 onShow: stop the hide tween; start the show tween to <paramref name="target"/> unless one runs.</summary>
    void OnShow(double target)
    {
        if (tween == TweenKind.Hide) tween = TweenKind.None;
        if (tween == TweenKind.None) Start(TweenKind.Show, target);
    }

    /// <summary>The AS3 onHide: stop the show tween; start the hide tween to 0 unless one runs.</summary>
    void OnHide()
    {
        if (tween == TweenKind.Show) tween = TweenKind.None;
        if (tween == TweenKind.None) Start(TweenKind.Hide, 0);
    }

    void Start(TweenKind kind, double to)
    {
        tween = kind;
        tweenFrom = Alpha;
        tweenTo = to;
        tweenT = 0;
    }

    /// <summary>Run the tween and optional audio repeat timer by <paramref name="ms"/>. The hide's end (onHideComplete) hides the entity.</summary>
    public void Advance(double ms)
    {
        if (audioCooldownMs > 0)
        {
            audioCooldownMs = Math.Max(0, audioCooldownMs - ms);
            if (audioCooldownMs == 0 && Urgency == CombatOptions.LowHpUrgencyMode.PulseAudio && IsCritical)
                audioPending = true;
        }
        if (tween == TweenKind.None) return;
        tweenT += ms;
        double k = Math.Min(1, tweenT / TweenMs);
        Alpha = tweenFrom + (tweenTo - tweenFrom) * k;
        if (k < 1) return;
        if (tween == TweenKind.Hide) Visible = false;
        tween = TweenKind.None;
    }
}
