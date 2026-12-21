using System;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The Sound tab's night mode (<see cref="NightModeOptions"/>): an off-by-default row in the Sound tab's volume mix, and
/// the compressor curve the engine plays for its parameters (the engine scales the dB excess by 2.08136898 before the ratio).
/// </summary>
public class NightModeOptionsTests
{
    [Test]
    public void NightModeIsAnOffByDefaultSoundTabRow()
    {
        var row = ExperimentalOptionPage.Options.Where(o => o.Key == NightModeOptions.Key).ToArray();
        Assert.That(row, Has.Length.EqualTo(1), "one night mode row");
        Assert.That(ExperimentalOptionPage.TabOf(NightModeOptions.Key), Is.EqualTo(OwnOptionTab.Sound));
        Assert.That(ExperimentalOptionPage.DefaultOf(NightModeOptions.Key), Is.False, "off is the sound before the option");
        Assert.That(row[0].Note, Does.EndWith("Applies at once."));
    }

    [Test]
    public void BelowTheThresholdOnlyTheMakeupGainApplies()
    {
        foreach (float db in new[] { -60f, -40f, -24f, NightModeOptions.ThresholdDb })
            Assert.That(NightModeOptions.SteadyGainDb(db), Is.EqualTo(db + NightModeOptions.MakeupDb).Within(1e-4f), db + " dBFS");
    }

    [Test]
    public void LoudPeaksComeOutQuieterThanTheyWentIn()
    {
        // a full-scale hit leaves about 6.5 dB under full scale and speech at -24 dBFS comes up 6 dB: the 24 dB gap becomes ~11.5 dB
        Assert.That(NightModeOptions.SteadyGainDb(0f), Is.EqualTo(-6.49f).Within(0.01f));
        Assert.That(NightModeOptions.SteadyGainDb(-6f), Is.LessThan(-6f));
        float gapIn = 0f - -24f;
        float gapOut = NightModeOptions.SteadyGainDb(0f) - NightModeOptions.SteadyGainDb(-24f);
        Assert.That(gapOut, Is.EqualTo(11.51f).Within(0.01f), $"gap {gapIn} dB in");
    }

    [Test]
    public void TheEngineRatioPlaysSteeperThanItsName()
    {
        Assert.That(NightModeOptions.EffectiveRatio(), Is.EqualTo(3.27f).Within(0.01f));
        Assert.That(NightModeOptions.EffectiveRatio(1f), Is.EqualTo(1f).Within(1e-6f), "ratio 1 leaves the level alone");
        Assert.That(NightModeOptions.EffectiveRatio(2f), Is.EqualTo(float.PositiveInfinity), "ratio 2 already turns the curve over");
    }

    [Test]
    public void TheThresholdFollowsTheMainVolume()
    {
        Assert.That(NightModeOptions.ThresholdFor(1f), Is.EqualTo(NightModeOptions.ThresholdDb).Within(1e-4f), "main 100%");
        Assert.That(NightModeOptions.ThresholdFor(0.5f), Is.EqualTo(-24.02f).Within(0.01f), "main 50%");
        Assert.That(NightModeOptions.ThresholdFor(0.1f), Is.EqualTo(-38f).Within(0.01f), "main 10%");
        Assert.That(NightModeOptions.ThresholdFor(0f), Is.EqualTo(NightModeOptions.MinThresholdDb), "main 0%");
        Assert.That(NightModeOptions.ThresholdFor(float.NaN), Is.EqualTo(NightModeOptions.MinThresholdDb));
    }

    [Test]
    public void AQuietMainVolumeCompressesTheSameContentAsAFullOne()
    {
        // the main volume scales the category buses before Master, so the compressor hears full-scale content at
        // 20*log10(main) dBFS; with the threshold following, the net change of each level is the same at every main volume
        foreach (float main in new[] { 1f, 0.5f, 0.3f, 0.1f })
        {
            float shift = 20f * MathF.Log10(main), t = NightModeOptions.ThresholdFor(main);
            float loud = NightModeOptions.SteadyGainDb(0f + shift, t) - shift;
            float speech = NightModeOptions.SteadyGainDb(-24f + shift, t) - shift;
            Assert.That(loud, Is.EqualTo(-6.49f).Within(0.01f), $"loudest content at main {main}");
            Assert.That(speech, Is.EqualTo(-18f).Within(0.01f), $"speech at main {main}");
        }
    }

    [Test]
    public void TheAttackCatchesAHitsFirstTransient()
    {
        // a 1 ms attack let a near full-scale hit out louder than it came in for ~2 ms (the make-up lands first)
        Assert.That(NightModeOptions.AttackUs, Is.InRange(20f, 200f), "engine minimum 20 us");
        Assert.That(NightModeOptions.RampSeconds, Is.InRange(0.05f, 0.2f), "a toggle fades, short enough to feel at once");
    }
}
