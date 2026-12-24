using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Frame rate limiter rules, custom/preset parsing, background throttle, and SoundMix background volume.</summary>
public class FrameLimiterTests
{
    [Test]
    public void DefaultsKeepTodayUnlimitedForegroundAndNoBackgroundCap()
    {
        Assert.That(FrameLimiter.EffectiveMaxFps(0, false, FrameLimiter.DefaultBgFps, focused: true, minimized: false), Is.EqualTo(0));
        Assert.That(FrameLimiter.EffectiveMaxFps(0, false, FrameLimiter.DefaultBgFps, focused: false, minimized: true), Is.EqualTo(0));
        Assert.That(FrameLimiter.DefaultBgFps, Is.EqualTo(30));
    }

    [TestCase("off", 0, true)]
    [TestCase("0", 0, true)]
    [TestCase("", 0, true)]
    [TestCase("30", 30, true)]
    [TestCase("60", 60, true)]
    [TestCase("120", 120, true)]
    [TestCase("144", 144, true)]
    [TestCase("165", 165, true)]
    [TestCase("240", 240, true)]
    [TestCase("180", 180, true)]
    [TestCase("5", 10, true)]
    [TestCase("5000", 1000, true)]
    [TestCase("bogus", 0, false)]
    public void ParsesForegroundPresetsAndCustomValues(string text, int want, bool known)
    {
        Assert.That(FrameLimiter.ParseForeground(text, out bool ok), Is.EqualTo(want));
        Assert.That(ok, Is.EqualTo(known));
    }

    [Test]
    public void PresetIndexAndCustomRoundTrip()
    {
        for (int i = 0; i < FrameLimiter.Presets.Length; i++)
        {
            int fps = FrameLimiter.Presets[i];
            Assert.That(FrameLimiter.PresetIndexOf(fps), Is.EqualTo(i));
            Assert.That(FrameLimiter.ForegroundFromControls(i, ""), Is.EqualTo(fps));
        }
        Assert.That(FrameLimiter.PresetIndexOf(90), Is.EqualTo(FrameLimiter.CustomPresetIndex));
        Assert.That(FrameLimiter.ForegroundFromControls(FrameLimiter.CustomPresetIndex, "90"), Is.EqualTo(90));
        Assert.That(FrameLimiter.ForegroundFromControls(FrameLimiter.CustomPresetIndex, "bad", 75), Is.EqualTo(75));
    }

    [Test]
    public void BackgroundCapAppliesWhenUnfocusedOrMinimizedAndRestoresOnFocus()
    {
        Assert.That(FrameLimiter.EffectiveMaxFps(144, true, 30, focused: true, minimized: false), Is.EqualTo(144));
        Assert.That(FrameLimiter.EffectiveMaxFps(144, true, 30, focused: false, minimized: false), Is.EqualTo(30));
        Assert.That(FrameLimiter.EffectiveMaxFps(144, true, 30, focused: true, minimized: true), Is.EqualTo(30));
        Assert.That(FrameLimiter.EffectiveMaxFps(0, true, 15, focused: false, minimized: false), Is.EqualTo(15));
        // never raises FPS in background above foreground cap
        Assert.That(FrameLimiter.EffectiveMaxFps(20, true, 30, focused: false, minimized: false), Is.EqualTo(20));
        // perf benchmark override always wins
        Assert.That(FrameLimiter.EffectiveMaxFps(60, true, 15, focused: false, minimized: true, perfOverride: 120), Is.EqualTo(120));
    }

    [Test]
    public void SoundMixAppActivatedUnmutesCategoriesAndLeavesMovieMuted()
    {
        var mix = new SoundMix();
        var sound = new GameOption.Sound { PlayAll = false, MuteAll = false };

        mix.AppDeactivated(sound);
        Assert.That(mix.MovieMuted, Is.True);
        Assert.That(mix.Muted(0), Is.True);

        mix.AppActivated(sound);
        Assert.That(mix.Muted(0), Is.False);
        Assert.That(mix.MovieMuted, Is.True, "FUN_1417ae840(0) unmutes categories only, not HUD video (soundservice.cpp:378-388)");
    }

    [Test]
    public void BackgroundVolumeAppliesOnlyWithPlayAllAndSurvivesApplyWhileUnfocused()
    {
        Assert.That(FrameLimiter.ParseBackgroundVolume("25%", out bool known), Is.EqualTo(25));
        Assert.That(known, Is.True);
        Assert.That(FrameLimiter.ParseBackgroundVolume("", out known), Is.EqualTo(100));
        Assert.That(known, Is.True);
        Assert.That(FrameLimiter.ParseBackgroundVolume("bad", out known), Is.EqualTo(100));
        Assert.That(known, Is.False);

        var mix = new SoundMix();
        mix.SetCategoryVolume(0, 0.8f);
        var playAllOn = new GameOption.Sound { PlayAll = true, MuteAll = false, MainSoundStep = 10, EffectSoundStep = 8 };
        var playAllOff = new GameOption.Sound { PlayAll = false, MuteAll = false, MainSoundStep = 10, EffectSoundStep = 8 };

        // Default 100%: unfocused leaves Gain unchanged (today's behaviour)
        Assert.That(mix.BackgroundVolumePercent, Is.EqualTo(100));
        mix.AppDeactivated(playAllOn);
        Assert.That(mix.BackgroundScale, Is.EqualTo(1f));
        Assert.That(mix.Gain(0), Is.EqualTo(0.8f).Within(1e-5f));

        // the other players' volume: 100 % by default, only relation 3 (another player) scales, clamped, Version bumps
        Assert.That(mix.OtherPlayersPercent, Is.EqualTo(100));
        for (int kind = 0; kind <= 5; kind++) Assert.That(mix.OwnerScale(kind), Is.EqualTo(1f), $"default, relation {kind}");
        int vOther = mix.Version;
        mix.SetOtherPlayersVolume(30);
        Assert.That(mix.Version, Is.GreaterThan(vOther));
        Assert.That(mix.OwnerScale(3), Is.EqualTo(0.3f).Within(1e-5f));
        Assert.That(mix.OwnerScale(1), Is.EqualTo(1f), "the player's own sounds keep their volume");
        Assert.That(mix.OwnerScale(5), Is.EqualTo(1f), "an npc's sounds keep their volume");
        mix.SetOtherPlayersVolume(-5);
        Assert.That(mix.OtherPlayersPercent, Is.EqualTo(0));
        mix.SetOtherPlayersVolume(500);
        Assert.That(mix.OtherPlayersPercent, Is.EqualTo(100));
        vOther = mix.Version;
        mix.SetOtherPlayersVolume(100);
        Assert.That(mix.Version, Is.EqualTo(vOther), "no change, no Version bump");

        // Changing bg_volume to 25% while unfocused with PlayAll=true bumps Version and scales Gain to 25%
        int vBefore = mix.Version;
        mix.SetBackgroundVolume(25);
        Assert.That(mix.Version, Is.GreaterThan(vBefore));
        Assert.That(mix.BackgroundScale, Is.EqualTo(0.25f).Within(1e-5f));
        Assert.That(mix.Gain(0), Is.EqualTo(0.2f).Within(1e-5f));

        // SoundMix.Apply while unfocused (field load or instrument start/stop) must keep bg_volume active!
        mix.Apply(SoundVolumes.From(playAllOn, instrumentPlaying: false, appActive: mix.AppActive));
        Assert.That(mix.Muted(0), Is.False);
        Assert.That(mix.BackgroundScale, Is.EqualTo(0.25f).Within(1e-5f));
        Assert.That(mix.Gain(0), Is.EqualTo(0.8f * 0.25f).Within(1e-5f));
        mix.Apply(SoundVolumes.From(playAllOn, instrumentPlaying: true, appActive: mix.AppActive));
        Assert.That(mix.BackgroundScale, Is.EqualTo(0.25f).Within(1e-5f));

        // Regaining focus bumps Version even with PlayAll=true and restores full Gain
        int vUnfocused = mix.Version;
        mix.AppActivated(playAllOn);
        Assert.That(mix.Version, Is.GreaterThan(vUnfocused));
        Assert.That(mix.BackgroundScale, Is.EqualTo(1f));
        Assert.That(mix.Gain(0), Is.EqualTo(0.8f).Within(1e-5f));

        // With PlayAll=false: losing focus still mutes completely (original behaviour), not bg_volume
        mix.AppDeactivated(playAllOff);
        Assert.That(mix.Muted(0), Is.True);
        Assert.That(mix.MovieMuted, Is.True);
        Assert.That(mix.BackgroundScale, Is.EqualTo(1f));
        Assert.That(mix.Gain(0), Is.EqualTo(0f));
        // Applying volumes while unfocused with PlayAll=false keeps everything muted
        mix.Apply(SoundVolumes.From(playAllOff, instrumentPlaying: false, appActive: mix.AppActive));
        Assert.That(mix.Muted(0), Is.True);
        Assert.That(mix.MovieMuted, Is.True);
        Assert.That(mix.Gain(0), Is.EqualTo(0f));
        // Focus return restores categories (FUN_1417ae840(0) leaves MovieMuted set as retail does)
        mix.AppActivated(playAllOff);
        Assert.That(mix.Muted(0), Is.False);
        Assert.That(mix.MovieMuted, Is.True);
        Assert.That(mix.Gain(0), Is.EqualTo(0.8f).Within(1e-5f));
    }

    [Test]
    public void GraphicsPerformanceAndSoundSaveAndResetFrameLimitAndBgVolumeControls()
    {
        var store = new IntStore();
        store.Bools["frame_rate_loss"] = ExperimentalOptionPage.DefaultOf("frame_rate_loss");   // the real store answers a key with its default
        var host = new MiniHost();
        var d = new GameOptionDialog(host);
        d.AddOwnPages(store);
        d.OnLoadComplete();

        // Graphics tab (6): the frame rate line's packet loss
        d.Call("OnOpenTab", 6);
        d.Call("OnTabInit", 6);
        Assert.That(host.T.Selected["m_frameRateLoss"], Is.True, "the packet loss in the frame rate line is on until switched off");
        host.T.Selected["m_frameRateLoss"] = false;
        d.Call("OnCloseTab");

        // Performance: frame_limit, bg_frame_limit_on, bg_frame_limit
        GameOptionDialogTests.Show(d, OwnOptionTab.Performance);
        Assert.That(host.T.SelectedIndex["m_frameLimit"], Is.EqualTo(0));
        Assert.That(host.T.SelectedIndex["m_bgFrameLimit"], Is.EqualTo(3)); // 30 FPS
        Assert.That(host.T.Selected["m_bgFrameLimitOn"], Is.False);
        host.T.SelectedIndex["m_frameLimit"] = FrameLimiter.CustomPresetIndex;
        host.T.Text["m_frameLimitCustom"] = "90";
        host.T.Selected["m_bgFrameLimitOn"] = true;
        host.T.SelectedIndex["m_bgFrameLimit"] = 1; // 15 FPS
        d.Call("OnCloseTab");

        // Sound tab (7): bg_volume
        d.Call("OnOpenTab", 7);
        d.Call("OnTabInit", 7);
        Assert.That(host.T.Value["m_bgVolume"], Is.EqualTo(100f));
        host.T.Value["m_bgVolume"] = 25f;
        Assert.That(host.T.Value["m_otherVolume"], Is.EqualTo(100f));
        host.T.Value["m_otherVolume"] = 40f;
        d.Call("OnSave");
        Assert.That(store.Ints["other_volume"], Is.EqualTo(40));

        Assert.That(store.Ints["frame_limit"], Is.EqualTo(90));
        Assert.That(store.Ints["bg_frame_limit"], Is.EqualTo(15));
        Assert.That(store.Ints["bg_volume"], Is.EqualTo(25));
        Assert.That(store.Bools["bg_frame_limit_on"], Is.True);
        Assert.That(store.Bools["frame_rate_loss"], Is.False);

        // Reset all pages restores defaults on Graphics, Performance and Sound

        d.ResetPages(0);
        d.Call("OnSave");
        Assert.That(store.Ints["frame_limit"], Is.EqualTo(0));
        Assert.That(store.Ints["bg_frame_limit"], Is.EqualTo(30));
        Assert.That(store.Ints["bg_volume"], Is.EqualTo(100));
        Assert.That(store.Ints["other_volume"], Is.EqualTo(SoundMix.DefaultOtherPlayersVolume));
        Assert.That(store.Bools["bg_frame_limit_on"], Is.False);
        Assert.That(store.Bools["frame_rate_loss"], Is.True, "reset brings the packet loss back on");
    }

    sealed class IntStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Ints = new();
        public bool Get(string key) => Bools.GetValueOrDefault(key);
        public int GetInt(string key) => Ints.TryGetValue(key, out int v) ? v : ExperimentalOptionPage.DefaultInt(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { foreach (var (k, v) in values) Bools[k] = v; }
        public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) Ints[k] = v; }
    }

    internal sealed class MiniTab : IOptionTab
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
