using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The Sound tab's two comfort rows: the softer low volume steps (<see cref="SoundCurve"/>, off = the client's straight line
/// step * main / 100, gameoptionstruct.cpp:2757-2783) and the loud sound limiter (<see cref="MasterLimiterOptions"/>, on by
/// default), with their tooltips in every string folder. The curve is one static value, so these tests run alone.
/// </summary>
[NonParallelizable]
public class SoundComfortOptionsTests
{
    [TearDown]
    public void CurveOff() => SoundCurve.Soft = false;

    static GameOption.Sound Steps(int step, int main = 10) => new()
    {
        MainSoundStep = main, EffectSoundStep = step, EnviromentSoundStep = step, BgmSoundStep = step, UiSoundStep = step,
        NpcSoundStep = step, CharSoundStep = step, SystemSoundStep = step, BossSoundStep = step, MovieSoundStep = step,
    };

    [Test]
    public void OffIsTheClientsStraightLineForEveryStepAndCategory()
    {
        SoundCurve.Soft = false;
        int checkedPairs = 0;
        for (int main = 0; main <= 10; main++)
            for (int step = 0; step <= 10; step++)
            {
                var o = Steps(step, main);
                float want = step * main / 100f;   // the client's expression, bit for bit
                for (int category = 0; category <= 10; category++)
                {
                    Assert.That(o.CategoryVolume(category), Is.EqualTo(category is >= 0 and <= 10 ? want : 0f), $"category {category} step {step} main {main}");
                    checkedPairs++;
                }
                Assert.That(o.MovieVolume, Is.EqualTo(want), $"movie step {step} main {main}");
            }
        Assert.That(checkedPairs, Is.EqualTo(11 * 11 * 11));
    }

    [Test]
    public void SoftKeepsSilenceAndFullLoudnessAndIsQuieterBetween()
    {
        SoundCurve.Soft = true;
        Assert.That(Steps(0).CategoryVolume(2), Is.Zero, "step 0 stays silent");
        Assert.That(Steps(10).CategoryVolume(2), Is.EqualTo(1f), "step 10 stays as loud");
        Assert.That(Steps(5, 0).CategoryVolume(2), Is.Zero, "main 0 stays silent");
        float last = 0f;
        for (int step = 1; step <= 9; step++)
        {
            float soft = Steps(step).CategoryVolume(2);
            Assert.That(soft, Is.LessThan(step / 10f), $"step {step} is quieter than the straight line");
            Assert.That(soft, Is.GreaterThan(last), $"step {step} is louder than step {step - 1}");
            last = soft;
        }
        Assert.That(Steps(10).CategoryVolume(2), Is.GreaterThan(last), "10 is above 9");
        Assert.That(20f * System.MathF.Log10(Steps(1).CategoryVolume(2)), Is.EqualTo(-36f).Within(0.1f), "step 1 is about -36 dB (-20 dB before)");
        Assert.That(20f * System.MathF.Log10(Steps(5).CategoryVolume(2)), Is.EqualTo(-10.8f).Within(0.1f), "step 5 (-6 dB before)");
        Assert.That(Steps(7).MovieVolume, Is.EqualTo(Steps(7).CategoryVolume(2)), "the movie volume follows the same curve");
    }

    [Test]
    public void TheSavedStepsAreTheSameWithEitherCurve()
    {
        string Saved(bool soft)
        {
            SoundCurve.Soft = soft;
            var doc = XDocument.Parse("<ms2/>");
            var o = Steps(3, 7);
            o.BgmSoundStep = 1;
            o.Save(doc);
            return doc.ToString();
        }
        Assert.That(Saved(true), Is.EqualTo(Saved(false)), "GameOption.xml is the same either way");
        var d = XDocument.Parse(Saved(true));
        var back = new GameOption.Sound();
        back.Load(d);
        Assert.That((back.MainSoundStep, back.BgmSoundStep, back.EffectSoundStep), Is.EqualTo((7, 1, 3)), "the steps read back are the saved ones");
    }

    [Test]
    public void TheCurveFunctionHasOneSwitch()
    {
        Assert.That(SoundCurve.Gain(0.37f, false), Is.EqualTo(0.37f));
        Assert.That(SoundCurve.Gain(0f, true), Is.Zero);
        Assert.That(SoundCurve.Gain(1f, true), Is.EqualTo(1f));
        Assert.That(SoundCurve.Gain(float.NaN, true), Is.Zero);
        Assert.That(SoundCurve.Gain(0.5f, true), Is.EqualTo(MathF.Pow(0.5f, SoundCurve.Exponent)));
        SoundCurve.Soft = true;
        Assert.That(SoundCurve.Gain(0.5f), Is.LessThan(0.5f));
    }

    [Test]
    public void TheRowsAreOnTheSoundTabAndTheLimiterIsOnByDefault()
    {
        foreach (string key in new[] { SoundCurve.Key, MasterLimiterOptions.Key })
        {
            Assert.That(ExperimentalOptionPage.Options.Count(o => o.Key == key), Is.EqualTo(1), key);
            Assert.That(ExperimentalOptionPage.TabOf(key), Is.EqualTo(OwnOptionTab.Sound), key);
            Assert.That(ExperimentalOptionPage.NoteOf(key), Does.EndWith("Applies at once."), key);
        }
        Assert.That(ExperimentalOptionPage.DefaultOf(MasterLimiterOptions.Key), Is.True, "the limiter is on");
        Assert.That(ExperimentalOptionPage.DefaultOf(SoundCurve.Key), Is.False, "the client's line is the default");
        Assert.That(ExperimentalOptionPage.ControlOf(MasterLimiterOptions.Key), Is.EqualTo("m_masterLimiter"));
        Assert.That(ExperimentalOptionPage.ControlOf(SoundCurve.Key), Is.EqualTo("m_softVolumeSteps"));
    }

    [Test]
    public void TheLimiterSettingsStayInsideTheEnginesRanges()
    {
        Assert.That(MasterLimiterOptions.CeilingDb, Is.InRange(-24f, 0f), "AudioEffectHardLimiter.ceiling_db");
        Assert.That(MasterLimiterOptions.PreGainDb, Is.InRange(-24f, 24f), "AudioEffectHardLimiter.pre_gain_db");
        Assert.That(MasterLimiterOptions.PreGainDb, Is.Zero, "no gain before the limiter");
        Assert.That(MasterLimiterOptions.ReleaseSeconds, Is.InRange(0.01f, 3f), "AudioEffectHardLimiter.release");
    }

    static readonly string[] Folders = { "kr", "jp", "en", "cn", "fr", "de", "pt", "es" };

    [Test]
    public void EveryTooltipHasTextInEveryStringFolder()
    {
        string was = OptionTooltips.Folder;
        try
        {
            foreach (string key in new[] { SoundCurve.Key, MasterLimiterOptions.Key })
            {
                string english = OptionTooltips.Of(key);
                Assert.That(english, Is.Not.Null.And.Contain("Default:"), key);
                foreach (string folder in Folders)
                {
                    OptionTooltips.Folder = folder;
                    string text = OptionTooltips.Localize(english);
                    Assert.That(text, Is.Not.Empty, $"{key} {folder}");
                    if (folder == "en") { Assert.That(text, Is.EqualTo(english)); continue; }
                    Assert.That(text, Is.Not.EqualTo(english), $"{key} has its own text in {folder}");
                    Assert.That(text, Does.Contain("<FONT color='#FFD200' >").And.EndWith("</FONT>"), $"{key} {folder} keeps the default line's form");
                    Assert.That(text.Contains("\n\n"), Is.True, $"{key} {folder}");
                }
            }
            OptionTooltips.Folder = "kr";
            Assert.That(OptionTooltips.Localize(OptionTooltips.Of(SoundCurve.Key)).Any(c => c is >= '\uAC00' and <= '\uD7A3'), Is.True, "Korean text in the kr folder");
            OptionTooltips.Folder = "de";
            Assert.That(OptionTooltips.Localize("a text that is no tooltip"), Is.EqualTo("a text that is no tooltip"), "other texts stay as they are");
            Assert.That(OptionTooltips.Localize(null), Is.Null);
        }
        finally { OptionTooltips.Folder = was; }
    }
}
