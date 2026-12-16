using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The low-HP screen effect's state: UIDamageEffect's HP decision and the movie's AS3 DamageEffect
/// (changeHP, onShow, onHide, setAlpha), plus default-on dead-hide / hide-tween-race fixes and optional urgency.</summary>
public class DamageEffectStateTests
{
    static DamageEffectState Shown(int alphaOption)
    {
        var s = new DamageEffectState();
        s.Init(30, alphaOption);
        s.Hp(10, 100);
        s.Advance(DamageEffectState.TweenMs);
        return s;
    }

    [Test]
    public void TheShowTweenEndsAtTheAlphaOption()
    {
        var s = Shown(40);
        Assert.That(s.Visible, Is.True);
        Assert.That(s.Tweening, Is.False);
        Assert.That(s.Alpha, Is.EqualTo(0.4).Within(1e-9), "init's second argument x 0.01");
    }

    [Test]
    public void SetAlphaWhileShownAndIdleChangesTheAlphaNow()
    {
        var s = Shown(100);
        s.SetAlpha(25);
        Assert.That(s.Alpha, Is.EqualTo(0.25).Within(1e-9));
        Assert.That(s.MaxAlpha, Is.EqualTo(0.25).Within(1e-9));
    }

    [Test]
    public void SetAlphaDuringTheShowTweenKeepsItsTarget()
    {
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.Hp(10, 100);
        s.Advance(50);
        s.SetAlpha(20);
        Assert.That(s.Alpha, Is.EqualTo(0.5).Within(1e-9), "the tween's alpha, not the new maximum");
        s.Advance(50);
        Assert.That(s.Alpha, Is.EqualTo(1).Within(1e-9), "the tween keeps the target it was made with");
        Assert.That(s.MaxAlpha, Is.EqualTo(0.2).Within(1e-9));
    }

    [Test]
    public void SetAlphaWhileHiddenStaysHidden()
    {
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.SetAlpha(60);
        Assert.That(s.Visible, Is.False);
        s.Hp(30, 100);                          // at the threshold is low
        Assert.That(s.Visible, Is.True);
        Assert.That(s.Alpha, Is.EqualTo(0), "changeHP starts at alpha 0");
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(0.6).Within(1e-9));
    }

    [Test]
    public void TheHideRunsFromTheCurrentAlphaAndEndsHidden()
    {
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.Hp(10, 100);
        s.Advance(30);
        s.Hp(90, 100);
        Assert.That(s.Alpha, Is.EqualTo(0.3).Within(1e-9));
        s.Advance(50);
        Assert.That(s.Alpha, Is.EqualTo(0.15).Within(1e-9));
        Assert.That(s.Visible, Is.True, "visible until the hide ends");
        s.Advance(50);
        Assert.That(s.Visible, Is.False);
        Assert.That(s.Alpha, Is.EqualTo(0));
    }

    [Test]
    public void LowHpDuringRunningHideTweenReversesBackToShow()
    {
        // Default-on fix for the original hide-tween race: healing above threshold starts a 100 ms hide tween where
        // Visible is still true; taking damage back below threshold mid-hide must reverse to Show instead of hiding.
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.Hp(10, 100);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(1.0).Within(1e-9));

        s.Hp(50, 100);                           // starts 100 ms hide tween
        s.Advance(50);                           // halfway hidden (Alpha 0.5, Visible still true)
        Assert.That(s.Visible, Is.True);
        Assert.That(s.Alpha, Is.EqualTo(0.5).Within(1e-9));

        s.Hp(10, 100);                           // hit back below threshold mid-hide
        Assert.That(s.Visible, Is.True);
        Assert.That(s.Alpha, Is.EqualTo(0.5).Within(1e-9), "reverses smoothly from current alpha without snapping to 0");
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.True, "warning stays visible instead of getting stuck off");
        Assert.That(s.Alpha, Is.EqualTo(1.0).Within(1e-9));
    }

    [Test]
    public void AZeroMaxCountsAsFullHpAndDeathHidesTheVignette()
    {
        // Default-on fix: 0 HP (dead) must not count as low HP, and dying while low fades the vignette out.
        var s = new DamageEffectState();
        s.Init(30, 80);
        s.Hp(0, 0);
        Assert.That(s.Visible, Is.False);
        s.Hp(0, 2899);
        Assert.That(s.Visible, Is.False, "0 HP does not show the red screen");

        s.Hp(200, 2899);                         // alive and low (~6.9%)
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.True);
        Assert.That(s.Alpha, Is.EqualTo(0.8).Within(1e-9));

        s.Hp(0, 2899);                           // dies
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.False, "death clears the low-HP vignette");
        Assert.That(s.Alpha, Is.EqualTo(0).Within(1e-9));

        // Explicit dead flag also hides even if HP hasn't reached 0 yet
        s.Hp(200, 2899);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.True);
        s.Hp(200, 2899, dead: true);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.False);
    }

    [Test]
    public void OptionalUrgencyRampsAlphaPulseSpeedAndAudioBelowFifteenPercent()
    {
        var s = new DamageEffectState();
        s.Init(30, 80);

        // Default Off: flat MaxAlpha, 1x pulse speed, no audio
        Assert.That(s.Urgency, Is.EqualTo(CombatOptions.LowHpUrgencyMode.Off));
        s.Hp(29, 100);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(0.8).Within(1e-6));
        Assert.That(s.PulseSpeed, Is.EqualTo(1f).Within(1e-6));
        Assert.That(s.ConsumeAudioCue(), Is.False);

        // Pulse mode: progressive curve (30% -> 40%, 15% -> 75%, <=8% -> 100% of MaxAlpha), faster pulse below 15%, silent
        s.SetUrgency(CombatOptions.LowHpUrgencyMode.Pulse);
        s.Hp(30, 100);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(0.8 * 0.40).Within(1e-4));
        Assert.That(s.PulseSpeed, Is.EqualTo(1f).Within(1e-4));

        s.Hp(15, 100);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(0.8 * 0.75).Within(1e-4));
        Assert.That(s.PulseSpeed, Is.EqualTo(1.35f).Within(1e-4));
        Assert.That(s.ConsumeAudioCue(), Is.False, "Pulse mode never triggers audio");

        s.Hp(5, 100);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(0.8 * 1.00).Within(1e-4));
        Assert.That(s.PulseSpeed, Is.EqualTo(2.0f).Within(1e-4));

        // PulseAudio mode: triggers audio immediately at <= 15%, repeats after AudioRepeatMs, stops on death/heal
        s.SetUrgency(CombatOptions.LowHpUrgencyMode.PulseAudio);
        Assert.That(s.ConsumeAudioCue(), Is.True, "switching to PulseAudio while critical queues a cue");
        Assert.That(s.ConsumeAudioCue(), Is.False, "consumed once");
        s.Advance(DamageEffectState.AudioRepeatMs - 100);
        Assert.That(s.ConsumeAudioCue(), Is.False);
        s.Advance(100);
        Assert.That(s.ConsumeAudioCue(), Is.True, "repeats while staying critical");

        // Death cancels pending audio and resets pulse speed
        s.Hp(0, 100);
        Assert.That(s.PulseSpeed, Is.EqualTo(1f).Within(1e-6));
        s.Advance(DamageEffectState.AudioRepeatMs);
        Assert.That(s.ConsumeAudioCue(), Is.False, "no audio cue while dead");
        Assert.That(s.Visible, Is.False);
    }

    [Test]
    public void AudioCooldownDrainsAfterHealingSoNextCriticalHitAlertsImmediately()
    {
        // Regression test: healing out of critical HP (to >30% or 16-30%) must keep NeedsProcess true until
        // audioCooldownMs drains to 0, then drop to false, so a later drop to <=15% alerts immediately.
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.SetUrgency(CombatOptions.LowHpUrgencyMode.PulseAudio);

        // Case 1: critical -> heal to 50% (runs 100 ms hide tween, leaving 700 ms on AudioMinGapMs = 800)
        s.Hp(10, 100);
        Assert.That(s.ConsumeAudioCue(), Is.True, "initial critical crossing alerts");
        s.Hp(50, 100);
        int ticks = 0;
        while (s.NeedsProcess && ticks < 200) { s.Advance(16); ticks++; }
        Assert.That(s.NeedsProcess, Is.False, "NeedsProcess drops to false once cooldown drains");
        Assert.That(ticks, Is.GreaterThanOrEqualTo(50), "waited past the 800 ms minimum gap, not just the 100 ms hide tween");

        // Later drop back to <=15% alerts immediately without waiting another 700 ms
        s.Hp(10, 100);
        Assert.That(s.ConsumeAudioCue(), Is.True, "subsequent critical crossing alerts immediately after full heal");

        // Case 2: critical -> heal to 25% (stays in 16-30% low band, no hide tween)
        s.Hp(25, 100);
        Assert.That(s.NeedsProcess, Is.True, "NeedsProcess stays true while draining audio cooldown in 16-30% band");
        ticks = 0;
        while (s.NeedsProcess && ticks < 200) { s.Advance(16); ticks++; }
        Assert.That(s.NeedsProcess, Is.False, "NeedsProcess drops to false once drained in 16-30% band");

        s.Hp(10, 100);
        Assert.That(s.ConsumeAudioCue(), Is.True, "subsequent critical crossing alerts immediately after partial heal");
    }

    [Test]
    public void PulseSpeedRampsContinuouslyIntoTwoXAtEightPercent()
    {
        var s = new DamageEffectState();
        s.Init(30, 100);
        s.SetUrgency(CombatOptions.LowHpUrgencyMode.Pulse);
        s.Hp(801, 10000);   // 8.01% HP (just above ExtremeHpPercent = 8%)
        float justAbove = s.PulseSpeed;
        s.Hp(800, 10000);   // 8.00% HP
        float atExtreme = s.PulseSpeed;
        Assert.That(atExtreme, Is.EqualTo(2.0f).Within(1e-6));
        Assert.That(Math.Abs(atExtreme - justAbove), Is.LessThan(0.01f), "pulse speed ramp is continuous at 8%");
    }

    [Test]
    public void NothingAllocatesPerFrame()
    {
        var s = Shown(100);
        long bytes = Alloc.Least(() => { for (int i = 0; i < 100; i++) { s.Hp(i % 2 == 0 ? 10 : 90, 100); s.SetAlpha(i); s.Advance(16); } });
        Assert.That(bytes, Is.EqualTo(0), "bytes over 100 frames (default)");

        s.SetUrgency(CombatOptions.LowHpUrgencyMode.PulseAudio);
        long urgencyBytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                s.Hp(i % 3 == 0 ? 5 : i % 3 == 1 ? 20 : 90, 100);
                s.Advance(16);
                s.ConsumeAudioCue();
            }
        });
        Assert.That(urgencyBytes, Is.EqualTo(0), "bytes over 100 frames (urgency)");
    }

    [Test]
    public void TheSpectateHidesTheEffectAndStopsItsHpEventsUntilTheStop()
    {
        // FUN_141910660 (uidamageeffect.cpp:94-101): off the listeners, onHide, low 0
        var s = Shown(100);
        s.HideForObserving();
        Assert.That(s.Listening, Is.False);
        Assert.That(s.Tweening, Is.True, "onHide's tween");
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Visible, Is.False);
        s.Hp(5, 100);
        Assert.That(s.Visible, Is.False, "no HP events while watching");

        // FUN_141910700 (:104-112): on the listeners, then the slot with the own HP: still low, so it shows again
        s.ShowAfterObserving((5, 100));
        Assert.That(s.Listening, Is.True);
        Assert.That(s.Visible, Is.True);
        s.Advance(DamageEffectState.TweenMs);
        Assert.That(s.Alpha, Is.EqualTo(1).Within(1e-9));
    }

    [Test]
    public void TheStopWithAFullHpOrNoLocalPlayerLeavesItHidden()
    {
        var s = Shown(100);
        s.HideForObserving();
        s.Advance(DamageEffectState.TweenMs);
        s.ShowAfterObserving((100, 100));
        Assert.That(s.Visible, Is.False);
        s.HideForObserving();
        s.ShowAfterObserving(null);
        Assert.That(s.Listening, Is.True, "back on the listeners");
        s.Hp(5, 100);
        Assert.That(s.Visible, Is.True, "the next HP event shows it");
    }
}
