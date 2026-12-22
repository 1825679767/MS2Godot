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

    /// <summary>Reset on a phone brings back what the phone started with, not the desktop's default; other rows, and a device
    /// without values of its own, keep the row's default.</summary>
    [TestCase(1080, "quality", 60)]
    [TestCase(0, "off", 0)]
    public void ResetRestoresWhatTheDeviceStartedWith(int shortSide, string fsr, int limit)
    {
        var store = new Store { ShortSide = shortSide };
        var page = new OwnOptionSlice(OwnOptionTab.Performance, store);
        page.ResetToDefaults();
        page.Save();
        Assert.That((store.Texts["fsr"], store.Ints["frame_limit"]), Is.EqualTo((fsr, limit)));
        Assert.That(store.Ints.GetValueOrDefault("bg_frame_limit", 30), Is.EqualTo(30));

        store.Texts["fsr"] = "ultra";
        store.Ints["frame_limit"] = 144;
        page = new OwnOptionSlice(OwnOptionTab.Performance, store);
        Assert.That(page.ResetRow("m_fsr") && page.ResetRow("m_frameLimit"), Is.True);
        page.Save();
        Assert.That((store.Texts["fsr"], store.Ints["frame_limit"]), Is.EqualTo((fsr, limit)), "one row's own reset");
    }

    sealed class Store : IExperimentalStore
    {
        public int ShortSide;   // 0: no phone
        public readonly Dictionary<string, int> Ints = new() { ["frame_limit"] = 144 };
        public readonly Dictionary<string, string> Texts = new() { ["fsr"] = "ultra" };
        public bool Get(string key) => ExperimentalOptionPage.DefaultOf(key);
        public int GetInt(string key) => Ints.TryGetValue(key, out int v) ? v : ExperimentalOptionPage.DefaultInt(key);
        public string Lock(string key) => null;
        public string DeviceDefault(string key) => ShortSide == 0 ? null : PhonePreset.TextOf(key, ShortSide);
        public string GetChoiceValue(string key) => Texts.GetValueOrDefault(key, "");
        public IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) =>
            key == "fsr" ? new[] { ("off", "Off"), ("quality", "Quality"), ("performance", "Performance"), ("ultra", "Ultra") } : Array.Empty<(string, string)>();
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) Ints[k] = v; }
        public void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values) { foreach (var (k, v) in values) Texts[k] = v; }
    }
}
