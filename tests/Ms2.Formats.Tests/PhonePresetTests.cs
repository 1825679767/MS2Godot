using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The settings a phone starts with (<see cref="PhonePreset"/>): each text is one its setting reads, the 3D image
/// is drawn at about 720 lines, and a key without a phone value keeps its own default.</summary>
public class PhonePresetTests
{
    [TestCase(720, 720)]
    [TestCase(1080, 720)]
    [TestCase(1200, 800)]
    [TestCase(1440, 720)]
    public void ThreeDIsDrawnAtAbout720Lines(int shortSide, int lines)
    {
        float scale = FsrScaling.Parse(PhonePreset.TextOf("fsr", shortSide), out bool known);
        Assert.That(known, Is.True);
        Assert.That(FsrScaling.InternalSize(shortSide * 2, shortSide, scale).Height, Is.EqualTo(lines).Within(1));
    }

    [Test]
    public void FrameLimitIsOneTheSettingReads()
    {
        Assert.That(FrameLimiter.ParseForeground(PhonePreset.TextOf("frame_limit", 1080), out bool known), Is.EqualTo(PhonePreset.FrameLimit));
        Assert.That(known, Is.True);
    }

    [Test]
    public void LampsCastNoShadows() => Assert.That(PhonePreset.TextOf("lamp_shadows", 1080), Is.EqualTo("0"));

    [TestCase("ui_scale")]
    [TestCase("anisotropic")]
    [TestCase("screen_aa")]
    public void OtherKeysKeepTheirDefault(string key) => Assert.That(PhonePreset.TextOf(key, 1080), Is.Null);

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(3, 1)]
    public void QualityIsHeldToTheSecondLowestRow(int benchmark, int quality) => Assert.That(PhonePreset.Quality(benchmark), Is.EqualTo(quality));
}
