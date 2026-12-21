using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Anisotropic filtering, screen-space AA, and FSR sharpness Experimental page helpers and round-trips.</summary>
public class RenderFilterOptionsTests
{
    [Test]
    public void AnisotropicNormalizesAndSerializesForSettingsParser()
    {
        Assert.That(RenderFilterOptions.AnisotropicConfigText(0), Is.EqualTo("off"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(1), Is.EqualTo("off"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(2), Is.EqualTo("2"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(4), Is.EqualTo("4"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(8), Is.EqualTo("8"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(16), Is.EqualTo("16"));
        Assert.That(RenderFilterOptions.AnisotropicConfigText(99), Is.EqualTo("4"));
    }

    [Test]
    public void ScreenAaNormalizesAndSerializes()
    {
        Assert.That(RenderFilterOptions.ScreenAaConfigName(RenderFilterOptions.ScreenAaOff), Is.EqualTo("off"));
        Assert.That(RenderFilterOptions.ScreenAaConfigName(RenderFilterOptions.ScreenAaSmaa), Is.EqualTo("smaa"));
        Assert.That(RenderFilterOptions.ScreenAaConfigName(RenderFilterOptions.ScreenAaFxaa), Is.EqualTo("fxaa"));
        Assert.That(RenderFilterOptions.ScreenAaConfigName(42), Is.EqualTo("off"));
    }

    [Test]
    public void FsrSharpnessStepsRoundTripThroughFsrScalingParser()
    {
        Assert.That(RenderFilterOptions.FsrSharpnessToSteps(FsrScaling.DefaultSharpness), Is.EqualTo(2));
        Assert.That(RenderFilterOptions.FsrSharpnessConfigText(2), Is.EqualTo("0.2"));
        for (int step = RenderFilterOptions.MinFsrSharpnessSteps; step <= RenderFilterOptions.MaxFsrSharpnessSteps; step++)
        {
            string cfg = RenderFilterOptions.FsrSharpnessConfigText(step);
            float parsed = FsrScaling.ParseSharpness(cfg, out bool known);
            Assert.That(known, Is.True, $"step {step} -> '{cfg}'");
            Assert.That(RenderFilterOptions.FsrSharpnessToSteps(parsed), Is.EqualTo(step));
        }
        Assert.That(RenderFilterOptions.FsrSharpnessToSteps(-5f), Is.EqualTo(0));
        Assert.That(RenderFilterOptions.FsrSharpnessToSteps(9f), Is.EqualTo(20));
    }

    [Test]
    public void GraphicsTabSurfacesAnisotropicScreenAaAndFsrSharpnessWithDefaults()
    {
        var store = new MemStore();
        var host = new MiniHost();
        var d = new GameOptionDialog(host);
        d.AddOwnPages(store);
        d.OnLoadComplete();
        var gfx = d.ExtrasOf(OwnOptionTab.Performance);
        GameOptionDialogTests.Show(d, OwnOptionTab.Performance);

        Assert.That(gfx.Has("anisotropic"), Is.True);
        Assert.That(gfx.Has("screen_aa"), Is.True);
        Assert.That(gfx.Has("fsr_sharpness"), Is.True);
        Assert.That(gfx.IntValue("anisotropic"), Is.EqualTo(4));
        Assert.That(gfx.IntValue("screen_aa"), Is.EqualTo(0));
        Assert.That(gfx.IntValue("fsr_sharpness"), Is.EqualTo(2));
        Assert.That(host.T.SelectedIndex["m_anisotropic"], Is.EqualTo(2)); // 4x
        Assert.That(host.T.SelectedIndex["m_screenAa"], Is.EqualTo(0));    // Off
        Assert.That(host.T.Text[ExperimentalOptionPage.LabelName("m_fsrSharpness")], Does.EndWith(": 0.2"));

        // Change all three and save
        host.T.SelectedIndex["m_anisotropic"] = 4;       // 16x
        host.T.SelectedIndex["m_screenAa"] = 1;          // SMAA
        host.T.Value["m_fsrSharpness"] = 7f;             // 0.7
        d.Call("OnSave");

        Assert.That(host.T.Text[ExperimentalOptionPage.LabelName("m_fsrSharpness")], Does.EndWith(": 0.7"));
        Assert.That(store.Ints["anisotropic"], Is.EqualTo(16));
        Assert.That(store.Ints["screen_aa"], Is.EqualTo(RenderFilterOptions.ScreenAaSmaa));
        Assert.That(store.Ints["fsr_sharpness"], Is.EqualTo(7));

        // Reset restores defaults
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Ints["anisotropic"], Is.EqualTo(4));
        Assert.That(store.Ints["screen_aa"], Is.EqualTo(0));
        Assert.That(store.Ints["fsr_sharpness"], Is.EqualTo(2));
    }

    sealed class MemStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Ints = new();
        public bool Get(string key) => Bools.GetValueOrDefault(key);
        public int GetInt(string key) => Ints.TryGetValue(key, out int v) ? v : ExperimentalOptionPage.DefaultInt(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { foreach (var (k, v) in values) Bools[k] = v; }
        public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) Ints[k] = v; }
    }

    sealed class MiniTab : IOptionTab
    {
        public readonly Dictionary<string, bool> Selected = new();
        public readonly Dictionary<string, bool> Enabled = new();
        public readonly Dictionary<string, int> SelectedIndex = new();
        public readonly Dictionary<string, float> Value = new();
        public readonly Dictionary<string, string> Text = new();
        public bool? IsSelected(string name) => Selected.TryGetValue(name, out var v) ? v : null;
        public void SetSelected(string name, bool selected) => Selected[name] = selected;
        public float? GetValue(string name) => Value.TryGetValue(name, out var v) ? v : null;
        public void SetValue(string name, float value) => Value[name] = value;
        public void SetRange(string name, float min, float max) { }
        public int? GetSelectedIndex(string name) => SelectedIndex.TryGetValue(name, out var v) ? v : null;
        public void SetSelectedIndex(string name, int index) => SelectedIndex[name] = index;
        public string GetText(string name) => Text.TryGetValue(name, out var v) ? v : null;
        public void SetText(string name, string text) => Text[name] = text;
        public void SetEnabled(string name, bool enabled) => Enabled[name] = enabled;
        public bool SetClipShown(string name, bool shown) => true;
        public bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected) => true;
        public bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows) => true;
        public void SetMenuRowCount(string name, int rows) { }
        public int? GetSelectedItemIndex(string name) => null;
        public bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows) => true;
        public int GetResolution(int tabType) => -1;
    }

    sealed class MiniHost : IGameOptionDialogHost
    {
        public readonly MiniTab T = new();
        public IOptionTab Tab => T;
        public void Invoke(string m, params object[] args) { }
        public string InvokeString(string m) => "";
        public void MessageBox(int id, string tag) { }
        public void Notice(int id) { }
        public void ResetBox(string a, string b, string c, string d) { }
        public string Common(int id) => "";
        public string CommonByKey(string key) => "";
        public string FormatStringId(int id, params object[] args) => "";
        public void SetApplyEnabled(bool on) { }
        public void CloseDialog() { }
        public bool IsClosed => false;
        public bool IsFeatureEnabled(int f) => false;
        public int BuildNumber => 0;
        int nextOwnTab = 13;
        public int AddOwnTab(IOwnOptionTab tab) => nextOwnTab++;   // each own page takes the next movie index
        public string Locale => "EN";
        public int SceneId => 0;
        public bool GuideRestricted(int n) => false;
        public void SaveGameSettings() { }
        public void SaveCharacterSettings() { }
        public void SendBuddyMode20() { }
        public void OpenSecondaryPassword() { }
        public GameOption.GamePad GamePad { get; } = new();
        public void SetGamepadEnabled(GameOption.GamePad s, bool u, bool n) { }
        public PersonalInfoAgreement Agreement { get; } = new();
        public void SendAgreement(int g) { }
        public void RefreshAgreementReminders() { }
        public void OpenAgreementDetail() { }
        public GameOption Options { get; } = new(0);
        public ScreenModes Modes { get; } = new(Array.Empty<DisplayMode>());
        public string AdapterName => "";
        public int BenchmarkLevel => 0;
        public bool IsHdrSupported(int l) => true;
        public bool IsShimmerSupported(int l) => true;
        public System.Xml.Linq.XDocument DefaultGameDocument => null;
        public (int Width, int Height) ScreenSize => (1920, 1080);
        public bool MessageBoxFree => true;
        public void NextMessageBox() { }
        public void ApplyWindow(WindowRequest r) { }
        public void SetQuality(GameOption.Graphic s, int q) { }
        public void SetHdr(GameOption.Graphic s, bool on) { }
        public void SetShimmer(GameOption.Graphic s, bool on) { }
        public void SetEffectStep(int s) { }
        public void SetMultisampling(GameOption.Graphic s, int fb) { }
        public void SetVsync(GameOption.Graphic s, bool on) { }
        public void ShowFrameRate(bool on) { }
        public void EnchantEffectChanged(bool on) { }
        public SoundFlag SoundFlag { get; } = new();
        public bool InstrumentPlaying => false;
        public bool AppActive => true;
        public void ApplySoundVolumes(SoundVolumes v) { }
        public void UpdateInstrumentVolume() { }
        public GameOption.AccountCommunity AccountCommunity { get; set; } = new();
        public System.Xml.Linq.XDocument DefaultAccountDocument => null;
        public GameOption.CharacterFlag MouseControlFlag { get; } = GameOption.CharacterFlag.MouseControl();
        public GameOption.CharacterFlag LearningQuestFlag { get; } = GameOption.CharacterFlag.LearningQuest();
        public bool MouseCameraMode => false;
        public IKeyTable Keys => null;
        public int Region => 0;
        public GameOptionLocale.Row LocaleData => new("EN", Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        public int RunningVoice => 0;
        public bool FileExists(string p) => false;
        public void TextNotice(string t) { }
        public void PageMessageBox(int id, string tag, OptionPage listener) { }
        public void ApplyCamera(GameOption.Camera c) { }
        public void ApplyInterface(GameOption.Interface s) { }
        public void SetMouseControl(bool on) { }
        public void ResetUiLayout() { }
        public void UiScaleChanged(float s) { }
        public void ApplyStatus(GameOption.Status s) { }
        public void SendRideMode(bool d) { }
    }
}
