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

    /// <summary>The character list's panel is as high as the design: a larger scale stops there, and the client's own is untouched.</summary>
    [Test]
    public void TheLobbysStageStaysAsHighAsTheDesign()
    {
        static float Lobby(float w, float h, int percent) =>
            GameOption.Interface.ScaledViewportFactor(w, h, 1f, percent, GameOption.Interface.DesignHeight);
        foreach (var (w, h) in new[] { (3120f, 1440f), (2400f, 1080f), (2560f, 1440f), (1920f, 1080f), (3840f, 2160f) })
            Assert.That(h * Lobby(w, h, 150), Is.GreaterThanOrEqualTo(1080f - 1e-3f), $"{w}x{h}");
        Assert.That(1440f * Lobby(3120, 1440, 150), Is.EqualTo(1080f).Within(1e-3f), "as large as the panel allows");
        Assert.That(Lobby(2560, 1600, 130), Is.EqualTo(GameOption.Interface.ScaledViewportFactor(2560, 1600, 1f, 130)), "room enough: the player's scale");
        foreach (var (w, h) in new[] { (1366f, 700f), (2560f, 1080f), (3440f, 1440f) })
            Assert.That(Lobby(w, h, 100), Is.EqualTo(GameOption.Interface.ViewportFactor(w, 1f)), $"{w}x{h} at 100 %");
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

    [TestCase(1280, 720, 1.0f, 100)]
    [TestCase(1920, 1080, 1.0f, 100)]
    [TestCase(2560, 1080, 1.0f, 100)]   // 21:9 1080p stays 100% (same vertical density as 1080p)
    [TestCase(2560, 1440, 1.0f, 130)]   // 1440p suggests readable 130% (10% slider step)
    [TestCase(3440, 1440, 1.0f, 130)]   // 21:9 1440p suggests 130%
    [TestCase(3840, 2160, 1.0f, 150)]   // 4K suggests 150%
    [TestCase(1920, 1080, 1.25f, 130)]  // OS HiDPI 1.25x on 1080p suggests 130%
    [TestCase(1920, 1080, 1.5f, 150)]   // OS HiDPI 1.5x on 1080p suggests 150%
    [TestCase(1366, 768, 1.25f, 100)]   // small laptop stays 100% so stage stays >= 1280x720
    public void SuggestsReadableFirstRunScaleByResolutionAndDpi(int w, int h, float dpi, int want)
    {
        int got = GameOption.Interface.SuggestedFirstRunScale(w, h, dpi);
        Assert.That(got, Is.EqualTo(want));
        Assert.That(got % 10, Is.Zero, "matches Experimental UI scale slider step");
    }

    [Test]
    public void ResolveFirstRunScaleOnlyAppliesToFreshInstallWithoutExistingConfigOrOverride()
    {
        // Fresh install at 1440p and 4K
        Assert.That(GameOption.Interface.ResolveFirstRunScale(false, false, false, 2560, 1440), Is.EqualTo(130));
        Assert.That(GameOption.Interface.ResolveFirstRunScale(false, false, false, 3840, 2160), Is.EqualTo(150));
        // Fresh install at 1080p stays untouched (null)
        Assert.That(GameOption.Interface.ResolveFirstRunScale(false, false, false, 1920, 1080), Is.Null);
        // Existing settings.cfg -> never touch existing player
        Assert.That(GameOption.Interface.ResolveFirstRunScale(true, false, false, 3840, 2160), Is.Null);
        // Existing GameOption.xml -> never touch existing player
        Assert.That(GameOption.Interface.ResolveFirstRunScale(false, true, false, 3840, 2160), Is.Null);
        // Explicit env/local.cfg override -> never override
        Assert.That(GameOption.Interface.ResolveFirstRunScale(false, false, true, 3840, 2160), Is.Null);
    }

    [Test]
    public void ResolveFirstRunScaleForWindowSkipsEmbeddedAndSmallNonFullscreenWindows()
    {
        // Embedded editor viewport on a 4K display must not persist a high-res scale
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 3840, 2160, isFullscreen: true, isEmbedded: true), Is.Null);
        // Fallback 1024x768 or small windowed 1280x720 / 1920x1080 at 1.0x DPI stays untouched
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 1024, 768, isFullscreen: false, isEmbedded: false, osScale: 1.0f), Is.Null);
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 1280, 720, isFullscreen: false, isEmbedded: false, osScale: 1.0f), Is.Null);
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 1920, 1080, isFullscreen: false, isEmbedded: false, osScale: 1.0f), Is.Null);
        // Fullscreen 1440p/4K or large 1440p/4K window or HiDPI 1080p window still suggests readable scale
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 2560, 1440, isFullscreen: false, isEmbedded: false, osScale: 1.0f), Is.EqualTo(130));
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 3840, 2160, isFullscreen: true, isEmbedded: false, osScale: 1.0f), Is.EqualTo(150));
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, 1920, 1080, isFullscreen: false, isEmbedded: false, osScale: 1.5f), Is.EqualTo(150));
    }
    /// <summary>
    /// 16:10 windows (Steam Deck 1280x800, 1920x1200): the client's viewport factor (FUN_141276490) goes by the width alone,
    /// so a 16:10 window has the stage width of the 16:9 window as wide and a taller stage (the movies fill it, no bars).
    /// The first run keeps 100% on a Deck (its stage is already wider than 1280).
    /// </summary>
    [TestCase(1280, 720, 1835, 1032)]
    [TestCase(1280, 800, 1835, 1146)]
    [TestCase(1920, 1080, 1920, 1080)]
    [TestCase(1920, 1200, 1920, 1200)]
    public void SixteenTenWindowsKeepTheWidthFactorAndGetATallerStage(int w, int h, int stageW, int stageH)
    {
        float f = GameOption.Interface.ScaledViewportFactor(w, h, GameOption.Interface.EffectiveScale(1f, w, h),
            GameOption.Interface.DefaultExperimentalScale);
        Assert.That(f, Is.EqualTo(GameOption.Interface.ViewportFactor(w)), "the factor does not depend on the height");
        Assert.That(GameOption.Interface.EffectiveScale(1f, w, h), Is.EqualTo(1f), "the default option is kept");
        Assert.That((int)(w * f), Is.EqualTo(stageW).Within(1));
        Assert.That((int)(h * f), Is.EqualTo(stageH).Within(1));
        Assert.That(GameOption.Interface.SuggestedFirstRunScale(w, h, 1f), Is.EqualTo(GameOption.Interface.DefaultExperimentalScale));
        Assert.That(GameOption.Interface.ResolveFirstRunScaleForWindow(false, false, false, w, h, isFullscreen: true, isEmbedded: false, osScale: 1f), Is.Null);
    }
}
