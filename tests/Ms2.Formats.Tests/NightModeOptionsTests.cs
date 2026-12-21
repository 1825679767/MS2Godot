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
}
