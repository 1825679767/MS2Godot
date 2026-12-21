using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The UI drawn at the screen's pixels: content ratio, 3D scale carried through a ratio change, the blur window
/// and readable font oversampling, plus the option row.</summary>
public class UiRasterTests
{
    [Test]
    public void ContentRatioIsOneOverStretchNeverAboveOne()
    {
        Assert.That(UiRaster.ContentRatio(1.5f), Is.EqualTo(1f / 1.5f).Within(1e-6f));   // 1280x720 content on 1920x1080
        Assert.That(UiRaster.ContentRatio(2f), Is.EqualTo(0.5f));                         // 2560x1440
        Assert.That(UiRaster.ContentRatio(3f), Is.EqualTo(1f / 3f).Within(1e-6f));       // 3840x2160
        Assert.That(UiRaster.ContentRatio(1f), Is.EqualTo(1f));
        Assert.That(UiRaster.ContentRatio(0.8f), Is.EqualTo(1f));                         // screen smaller than the content
        Assert.That(UiRaster.ContentRatio(0f), Is.EqualTo(1f));
        Assert.That(UiRaster.ContentRatio(float.NaN), Is.EqualTo(1f));
        Assert.That(UiRaster.ContentRatio(float.PositiveInfinity), Is.EqualTo(1f));
    }

    [Test]
    public void ThreeDScaleKeepsTheChosenScaleAcrossRatioChanges()
    {
        // FSR at 0.77 with 1280x720 content on a 1920x1080 screen: the engine scale is 0.77 * 2/3
        float r1080 = UiRaster.ContentRatio(1.5f);
        float engine = 0.77f * r1080;
        Assert.That(UiRaster.ChosenScale(engine, r1080), Is.EqualTo(0.77f).Within(1e-6f));
        // the window moves to a 4K screen: ratio 1/3, chosen scale unchanged
        float r4k = UiRaster.ContentRatio(3f);
        float moved = UiRaster.Rescale3D(engine, r1080, r4k);
        Assert.That(moved, Is.EqualTo(0.77f / 3f).Within(1e-6f));
        Assert.That(UiRaster.ChosenScale(moved, r4k), Is.EqualTo(0.77f).Within(1e-6f));
        // native off: ratio back to 1, the engine scale is the chosen one again
        Assert.That(UiRaster.Rescale3D(moved, r4k, 1f), Is.EqualTo(0.77f).Within(1e-6f));
        // no FSR: bilinear at 1 becomes the ratio itself
        Assert.That(UiRaster.Rescale3D(1f, 1f, r1080), Is.EqualTo(r1080).Within(1e-6f));
        Assert.That(UiRaster.ChosenScale(0.5f, 0f), Is.EqualTo(0.5f));
    }

    [Test]
    public void BlurWindowIsTheContentSizeOnlyForTheStretchedRoot()
    {
        float r = UiRaster.ContentRatio(1.5f);
        Assert.That(UiRaster.BlurWindow(1920, 1080, 1920, 1080, r), Is.EqualTo((1280, 720)));
        Assert.That(UiRaster.BlurWindow(3840, 2160, 3840, 2160, 1f / 3f), Is.EqualTo((1280, 720)));
        // another target (a capture viewport) or no stretch keeps its own size
        Assert.That(UiRaster.BlurWindow(1024, 1024, 1920, 1080, r), Is.EqualTo((1024, 1024)));
        Assert.That(UiRaster.BlurWindow(1920, 1080, 0, 0, r), Is.EqualTo((1920, 1080)));
        Assert.That(UiRaster.BlurWindow(1280, 720, 1280, 720, 1f), Is.EqualTo((1280, 720)));
    }

    [Test]
    public void RootTargetDividesTheStretchOutOfTheReportedSize()
    {
        // 1280x720 content drawn at 1920x1080: the texture reports 2880x1620 (the size times the stretch again)
        Assert.That(UiRaster.RootTarget(2880, 1620, 1.5f, 1.5f), Is.EqualTo((1920, 1080)));
        Assert.That(UiRaster.RootTarget(11520, 6480, 3f, 3f), Is.EqualTo((3840, 2160)));   // 4K
        Assert.That(UiRaster.RootTarget(5120, 2880, 2f, 2f), Is.EqualTo((2560, 1440)));
        // 1366x768: the kept aspect draws 1365x768, scales 1365/1280 and 768/720, reported rounded up to 1456x820
        Assert.That(UiRaster.RootTarget(1456, 820, 1365f / 1280f, 768f / 720f), Is.EqualTo((1365, 768)));
        // no stretch reports the target itself, as does a scale at or below 1 (that window keeps the viewport stretch)
        Assert.That(UiRaster.RootTarget(1280, 720, 1f, 1f), Is.EqualTo((1280, 720)));
        Assert.That(UiRaster.RootTarget(1024, 576, 0.8f, 0.8f), Is.EqualTo((1024, 576)));
    }

    [Test]
    public void DrawsNativeOnlyOnAWindowLargerThanTheContent()
    {
        Assert.That(UiRaster.DrawsNative(1920, 1080, 1280, 720), Is.True);
        Assert.That(UiRaster.DrawsNative(3840, 2160, 1920, 1080), Is.True);
        Assert.That(UiRaster.DrawsNative(1920, 1200, 1280, 720), Is.True);     // 16:10, the kept aspect stretches 1.5
        Assert.That(UiRaster.DrawsNative(1366, 768, 1280, 720), Is.True);
        // the same size, a smaller screen (1920x1080 chosen on a 1280x800 or 1366x768 screen), one side smaller
        Assert.That(UiRaster.DrawsNative(1280, 720, 1280, 720), Is.False);
        Assert.That(UiRaster.DrawsNative(1280, 800, 1920, 1080), Is.False);
        Assert.That(UiRaster.DrawsNative(1366, 768, 1920, 1080), Is.False);
        Assert.That(UiRaster.DrawsNative(2560, 700, 1280, 720), Is.False);
        Assert.That(UiRaster.DrawsNative(1920, 1080, 0, 0), Is.False);
    }

    [Test]
    public void ReadableOversamplingFollowsTheRasterScale()
    {
        Assert.That(UiRaster.ReadableOversampling(24f, 12f, 1f), Is.EqualTo(2f));
        Assert.That(UiRaster.ReadableOversampling(24f, 12f, 1.5f), Is.EqualTo(3f));
        Assert.That(UiRaster.ReadableOversampling(24f, 12f, 0.5f), Is.EqualTo(2f));      // never below the cached size
        Assert.That(UiRaster.ReadableOversampling(24f, 0f, 2f), Is.EqualTo(2f));
    }

    [Test]
    public void OptionRowSitsOnTheInterfaceTabAndDefaultsOn()
    {
        Assert.That(ExperimentalOptionPage.Options.Any(o => o.Key == "ui_native_res"), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("ui_native_res"), Is.EqualTo(OwnOptionTab.Interface));
        Assert.That(ExperimentalOptionPage.DefaultOf("ui_native_res"), Is.True);
        Assert.That(ExperimentalOptionPage.ControlOf("ui_native_res"), Is.EqualTo("m_uiNativeRes"));
        Assert.That(ExperimentalOptionPage.NoteOf("ui_native_res"), Does.EndWith("Applies at once."));
    }
}
