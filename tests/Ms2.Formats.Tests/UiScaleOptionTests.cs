using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>1440p/4K Experimental UI scale (100-200%) and height-aware ultrawide scale floor.</summary>
public class UiScaleOptionTests
{
    [Test]
    public void HeightAwareMinScalePreventsVerticalClippingOnUltrawide()
    {
        // 16:9 1440p and 4K match width-only floor
        Assert.That(GameOption.Interface.MinScaleFor(2560, 1440), Is.EqualTo(0.75f).Within(1e-5f));
        Assert.That(GameOption.Interface.MinScaleFor(3840, 2160), Is.EqualTo(0.50f).Within(1e-5f));
        Assert.That(GameOption.Interface.MinScaleFor(1920, 1080), Is.EqualTo(0.80f).Within(1e-5f));

        // 21:9 3440x1440 and 32:9 5120x1440 keep stage height >= 1080 (0.75, not 0.558 / 0.50)
        Assert.That(GameOption.Interface.MinScaleFor(3440, 1440), Is.EqualTo(0.75f).Within(1e-5f));
        Assert.That(GameOption.Interface.MinScaleFor(5120, 1440), Is.EqualTo(0.75f).Within(1e-5f));
        Assert.That(1440f * GameOption.Interface.MinScaleFor(3440, 1440), Is.GreaterThanOrEqualTo(1080f - 1e-3f));
        Assert.That(1440f * GameOption.Interface.MinScaleFor(5120, 1440), Is.GreaterThanOrEqualTo(1080f - 1e-3f));
    }

    [Test]
    public void ExperimentalScaleDefaultMatchesClientBitForBit()
    {
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (2560f, 1440f), (3840f, 2160f) })
            foreach (var opt in new[] { 0.8f, 1.0f, 1.2f })
                Assert.That(
                    GameOption.Interface.ScaledViewportFactor(w, h, opt, 100),
                    Is.EqualTo(GameOption.Interface.ViewportFactor(w, opt)),
                    $"{w}x{h} opt={opt}");
    }

    [Test]
    public void ExperimentalScaleSupports1440pAnd4KUpTo200PercentWithSafeFloor()
    {
        // 1440p at 150%: draw scale 1.5x, stage 1707 x 960
        float f1440_150 = GameOption.Interface.ScaledViewportFactor(2560, 1440, 1f, 150);
        Assert.That(1f / f1440_150, Is.EqualTo(1.5f).Within(1e-4f));

        // 1440p at 200%: draw scale 2.0x, stage 1280 x 720
        float f1440_200 = GameOption.Interface.ScaledViewportFactor(2560, 1440, 1f, 200);
        Assert.That(1f / f1440_200, Is.EqualTo(2.0f).Within(1e-4f));
        Assert.That(2560f * f1440_200, Is.EqualTo(1280f).Within(1e-2f));
        Assert.That(1440f * f1440_200, Is.EqualTo(720f).Within(1e-2f));

        // 4K at 200%: draw scale 2.0x, stage 1920 x 1080
        float f4k_200 = GameOption.Interface.ScaledViewportFactor(3840, 2160, 1f, 200);
        Assert.That(1f / f4k_200, Is.EqualTo(2.0f).Within(1e-4f));
        Assert.That(3840f * f4k_200, Is.EqualTo(1920f).Within(1e-2f));
        Assert.That(2160f * f4k_200, Is.EqualTo(1080f).Within(1e-2f));

        // 1080p at 200%: floored safely at 1280 x 720 (1.5x) so dialogs remain usable
        float f1080_200 = GameOption.Interface.ScaledViewportFactor(1920, 1080, 1f, 200);
        Assert.That(1920f * f1080_200, Is.GreaterThanOrEqualTo(GameOption.Interface.MinStageWidth - 1e-2f));
        Assert.That(1080f * f1080_200, Is.GreaterThanOrEqualTo(GameOption.Interface.MinStageHeight - 1e-2f));
    }

    [TestCase("100", 100, true)]
    [TestCase("150%", 150, true)]
    [TestCase("200", 200, true)]
    [TestCase("", 100, true)]
    [TestCase("50", 100, false)]
    [TestCase("300", 100, false)]
    [TestCase("bad", 100, false)]
    public void ParsesExperimentalScaleText(string text, int want, bool known)
    {
        Assert.That(GameOption.Interface.ParseExperimentalScale(text, out bool ok), Is.EqualTo(want));
        Assert.That(ok, Is.EqualTo(known));
    }
}
