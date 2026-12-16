using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The options movie (uigameoptiondialog) run by its own ActionScript with UIGameOptionDialog's C++ side
/// (GameOptionDialog) through GameOptionController (needs MS2_DATA).</summary>
[DataFixture]
public class GameOptionTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    /// <summary>The game around the dialog, recorded; the movie calls go to the controller.</summary>
    sealed class Host : IGameOptionDialogHost
    {
        public GameOptionController Movie;
        public GameOptionDialog Dialog;
        public readonly List<string> Log = new();
        public GameOption Opt = new(0) { SoundOption = { BgmSoundStep = 6, MainSoundStep = 8 } };
        public readonly SoundFlag Flag = new();
        public SoundVolumes Volumes;
        public IOptionTab Tab => Movie;
        public void Invoke(string m, params object[] a) => Movie.Invoke(m, a);
        public string InvokeString(string m) => Movie.InvokeString(m);
        public void SetApplyEnabled(bool e) { Log.Add("apply " + e); Movie.SetApplyEnabled(e); }
        public void CloseDialog() { Log.Add("close"); Movie.CloseMovie(); }
        public int AddOwnTab(IOwnOptionTab tab) => Movie.AddOwnTab(tab);
        public void EnableOwnTab() => Movie.EnableOwnTab();
        public bool IsClosed => Movie == null || Movie.IsClosed;
        public void MessageBox(int id, string tag) => Log.Add($"box {id:x} {tag}");
        public void Notice(int id) => Log.Add($"notice {id:x}");
        public void ResetBox(string t, string a, string c, string x) => Log.Add($"reset {c}");
        public string Common(int id) => $"#{id:x}";
        public string CommonByKey(string k) => k;
        public string FormatStringId(int id, params object[] a) => $"#{id:x}:" + string.Join(",", a);
        public readonly HashSet<int> Features = new();
        public bool IsFeatureEnabled(int f) => Features.Contains(f);
        public int BuildNumber => 0;
        public string Locale => "KR";
        public int SceneId { get; set; }
        public bool GuideRestricted(int n) => false;
        public bool QuickSlotsBound => true;
        public void SaveGameSettings() => Log.Add("save");
        public void SaveCharacterSettings() => Log.Add("savechar");
        public void SendBuddyMode20() { }
        public void OpenSecondaryPassword() { }
        public bool AgreementRedCircle => false;
        public GameOption.GamePad GamePad { get; } = new();
        public PersonalInfoAgreement Agreement { get; } = new();
        public void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify) { stored.Use = use; Log.Add($"gamepad {use} {notify}"); }
        public void SendAgreement(int group) => Log.Add($"agreement {group} {Agreement.Flags}");
        public void RefreshAgreementReminders() => Log.Add("reminders");
        public void OpenAgreementDetail() => Log.Add("detail");
        public GameOption Options => Opt;
        public ScreenModes Modes { get; } = new(new[] { new DisplayMode(1920, 1080, 32), new DisplayMode(1280, 720, 32), new DisplayMode(1024, 768, 32) });
        public string AdapterName => "Test GPU";
        public int BenchmarkLevel => 0;
        public bool IsHdrSupported(int l) => l >= 1;
        public bool IsShimmerSupported(int l) => l >= 3;
        public XDocument DefaultGameDocument => null;
        public (int Width, int Height) ScreenSize => (1920, 1080);
        public bool MessageBoxFree => true;
        public void ApplyWindow(WindowRequest r) => Log.Add($"window {r.Width}x{r.Height}");
        public void SetQuality(GameOption.Graphic s, int q) { s.Quality = q; Log.Add("quality " + q); }
        public void SetHdr(GameOption.Graphic s, bool on) { s.DisplayHdr = on; Log.Add("hdr " + on); }
        public void SetShimmer(GameOption.Graphic s, bool on) { s.DisplayShimmer = on; Log.Add("shimmer " + on); }
        public void SetEffectStep(int s) => Log.Add("effect " + s);
        public void SetMultisampling(GameOption.Graphic s, int fbMode) => Log.Add("multisample " + fbMode.ToString("x"));
        public void SetVsync(GameOption.Graphic s, bool on) => Log.Add("vsync " + on);
        public void ShowFrameRate(bool s) { }
        public void EnchantEffectChanged(bool on) { }
        public SoundFlag SoundFlag => Flag;
        public bool InstrumentPlaying => false;
        public bool AppActive => true;
        public void ApplySoundVolumes(SoundVolumes v) => Volumes = v;
        public void UpdateInstrumentVolume() { }
        public GameOption.AccountCommunity AccountCommunity { get; set; } = new();
        public XDocument DefaultAccountDocument => null;
        public GameOption.CharacterFlag MouseControlFlag { get; } = GameOption.CharacterFlag.MouseControl();
        public GameOption.CharacterFlag LearningQuestFlag { get; } = GameOption.CharacterFlag.LearningQuest();
        public bool MouseCameraMode => false;
        public IKeyTable Keys => keyTable ??= new KeyTable(packs, "en");
        static KeyTable keyTable { get => keyTableBySet.Value; set => keyTableBySet.Value = value; }
        static readonly PerDataSet<KeyTable> keyTableBySet = new();
        public int Region => 0;
        public GameOptionLocale.Row LocaleData =>
            GameOptionLocale.Parse(XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/gameoptionlocale.xml")).TrimStart('\ufeff'))).GetLocaleData(0, false);
        public int RunningVoice => 0;
        public bool FileExists(string path) => false;
        public void TextNotice(string text) => Log.Add("text " + text);
        public void NextMessageBox() => Log.Add("next box");
        public void PageMessageBox(int id, string tag, OptionPage listener) => Log.Add($"pagebox {id:x} {tag}");
        public void ApplyCamera(GameOption.Camera c) => Log.Add("camera");
        public int ShakeStrength = CameraOptions.DefaultVibrateStrength;
        public int CameraShakeStrength => ShakeStrength;
        public void SaveCameraShakeStrength(int effectivePercent, int lastNonZeroPercent)
        {
            if (effectivePercent > 0) ShakeStrength = lastNonZeroPercent;
            Log.Add($"shake {effectivePercent} (keep {lastNonZeroPercent})");
        }
        public void ApplyInterface(GameOption.Interface s) => Log.Add("interface");
        public void SetMouseControl(bool on) => Log.Add("mouse " + on);
        public void ResetUiLayout() => Log.Add("layout");
        public void UiScaleChanged(float s) { }
        public float MinUi = 0.8f;
        public float MinUiScale => MinUi;
        public void ApplyStatus(GameOption.Status s) => Log.Add("status");
        public void SendRideMode(bool d) => Log.Add("ride " + d);
    }

    static (UiHost, Host) Load(int tab, int stageW = 1282, int stageH = 722, Action<Host> setup = null, int scene = 0)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var host = new Host { SceneId = scene };
        host.Dialog = new GameOptionDialog(host);
        host.Movie = new GameOptionController { Dialog = host.Dialog };
        setup?.Invoke(host);
        if (tab != 0) host.Dialog.SetTab(tab);
        var (rt, p) = src.Open(host.Movie.Movie, r => r.Budget = 20_000_000);
        p.StageW = stageW; p.StageH = stageH;
        var h = new UiHost(p, host.Movie, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        TestContext.WriteLine($"calls [{string.Join(", ", h.Calls)}] unhandled [{string.Join(", ", h.Unhandled)}]");
        TestContext.WriteLine("log: " + string.Join(" | ", host.Log));
        foreach (var e in rt.Errors.Take(20)) TestContext.WriteLine("  error: " + e);
        return (h, host);
    }

    [Test]
    [GameData]
    public void GraphicsPageShowsTheOptions()
    {
        var (h, host) = Load(6);
        var c = host.Movie;
        var g = host.Opt.GraphicOption;
        foreach (var n in new[] { "m_quality", "m_hdr", "m_shimmer", "m_shadow", "m_vsync", "m_resolution", "m_screenModeWindow", "m_devicename", "m_effectStep" })
            TestContext.WriteLine($"{n}: sel={c.IsSelected(n)} val={c.GetValue(n)} idx={c.GetSelectedIndex(n)} text={c.GetText(n)}");
        Assert.That(h.Calls, Does.Contain("OnTabInit"));
        Assert.That(c.GetValue("m_quality"), Is.EqualTo((float)g.Quality));
        Assert.That(c.GetValue("m_effectStep"), Is.EqualTo((float)g.EffectStep));
        Assert.That(c.IsSelected("m_vsync"), Is.EqualTo(g.Vsync));
        Assert.That(c.IsSelected("m_screenModeWindow"), Is.EqualTo(g.ScreenMode == 1));
        Assert.That(c.GetText("m_devicename"), Is.EqualTo("Test GPU"));
        var dp = h.Get(h.Invoke(h.Entity, "getTabChild", "m_resolution", -1), "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.GreaterThan(0), "FillResolutionCombo's rows");
    }

    /// <summary>The Sound page's volume slider box (SliderEx.updateTooltip) is centred on the thumb with its percent text
    /// centred in it: the autoSize CENTER field is placed by x, which is its text rectangle's left side (TextField::GetX /
    /// SetX, sfr_gfx_03e.cpp:760, sfr_gfx_03f.cpp:861), not the matrix origin.</summary>
    [Test]
    [GameData]
    public void SoundSliderTooltipIsCentred()
    {
        var (h, host) = Load(7);
        var slider = h.Invoke(h.Entity, "getTabChild", "m_mainSoundStep", -1) as AsObject;
        Assert.That(slider, Is.Not.Null);
        foreach (var v in new[] { 0.0, 8.0, 10.0 })
        {
            var c = SliderTooltipCentres(h.Player, slider, v);
            Assert.That(c.Text, Is.EqualTo(c.Box).Within(1.0), $"value {v}: text centred in its box");
            Assert.That(c.Gap, Is.EqualTo(c.Left).Within(0.1), $"value {v}: the text keeps the gap measured from the box's left");
            Assert.That(c.BoxOnSlider, Is.EqualTo(c.Thumb).Within(1.0), $"value {v}: box centred on the thumb");
        }
    }

    /// <summary>SliderEx's value box after its private showTooltip / updateTooltip run at the value (scaleform.ms2.controls.SliderEx):
    /// in the tooltip's space the centres of the box art (m_bg) and of the percent text field (m_percent), the text's gap
    /// from the box's left and the gap the first call measured (m_tooltipAddSize.left); in the slider's space the centres
    /// of the box art and of the thumb.</summary>
    static (double Box, double Text, double Gap, double Left, double BoxOnSlider, double Thumb) SliderTooltipCentres(Player p, AsObject slider, double value)
    {
        object Get(object o, string n) => p.RT.GetProperty(o, Name.Public(n));
        void Private(string name, params object[] args)
        {
            foreach (var b in slider.Traits.All) if (b.Local == name) { b.Method.Invoke(slider, args); return; }
            Assert.Fail("no " + name);
        }
        object Find(object o, string name)
        {
            if (Get(o, "name") as string == name) return o;
            if (o is not AsContainer) return null;
            for (int i = 0, n = Rt.ToInt32(Get(o, "numChildren")); i < n; i++)
                if (Find(p.Call(o, "getChildAt", (double)i), name) is { } f) return f;
            return null;
        }
        p.RT.SetProperty(slider, Name.Public("value"), value);
        Private("showTooltip", true);
        Private("updateTooltip");
        var tip = Get(slider, "m_tooltip");
        double Left(object o, object space) => Rt.ToNumber(Get(p.Call(o, "getBounds", space), "x"));
        double Centre(object o, object space) { var r = p.Call(o, "getBounds", space); return Rt.ToNumber(Get(r, "x")) + Rt.ToNumber(Get(r, "width")) / 2; }
        var box = Find(tip, "m_bg"); var text = Find(tip, "m_percent");
        Assert.That(box, Is.Not.Null); Assert.That(text, Is.InstanceOf<AsTextField>());
        return (Centre(box, tip), Centre(text, tip), Left(text, tip) - Left(box, tip), Rt.ToNumber(Get(Get(slider, "m_tooltipAddSize"), "left")),
            Centre(box, slider), Centre(Get(slider, "thumb"), slider));
    }

    [Test]
    [GameData]
    public void SoundPageAppliesAndCloses()
    {
        var (h, host) = Load(7);
        var c = host.Movie;
        var s = host.Opt.SoundOption;
        TestContext.WriteLine($"main {c.GetValue("m_mainSoundStep")} bgm {c.GetValue("m_bgmSoundStep")}");
        Assert.That(c.GetValue("m_bgmSoundStep"), Is.EqualTo((float)s.BgmSoundStep));
        c.SetValue("m_bgmSoundStep", 3);
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);       // m_apply's onApply
        Assert.That(host.Log, Does.Contain("save"), "OnSave saves when the quick slots are bound");
        Assert.That(host.Volumes, Is.Not.Null);
        host.Log.Clear();
        host.Dialog.Call("OnCloseDialog");
        Assert.That(host.Log, Does.Contain("close"), "nothing changed since the save: the dialog closes");
        Assert.That(host.Dialog.Tab, Is.EqualTo(1), "vfunc_67 resets the tab");
    }

    /// <summary>The Experimental page's store: the values in force, greyed keys and the saves.</summary>
    sealed class Store : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Values = new();
        public readonly Dictionary<string, float> Numbers = new();
        public readonly Dictionary<string, string> Locks = new();
        public readonly List<string> Saves = new();
        public readonly List<string> NumberSaves = new();
        public int Reads;
        public bool Get(string key) { Reads++; return Values.GetValueOrDefault(key); }
        public float GetNumber(string key) { Reads++; return Numbers.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultNumber(key); }
        public string Lock(string key) => Locks.GetValueOrDefault(key);
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) { Values[k] = v; Saves.Add($"{k}={v}"); }
        }
        public void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values)
        {
            foreach (var (k, v) in values) { Numbers[k] = v; NumberSaves.Add($"{k}={v:0}"); }
        }
    }

    /// <summary>Our Experimental page is one more page list entry after the client's five (the account group keeps its
    /// place after it), built from the Graphics tab's header, line and check box only when first opened. Its check boxes
    /// show the store, a greyed key shows its reason, OK stores only the changed keys, Cancel and Reset behave as the
    /// client's pages do, and the client's pages keep their indices.</summary>
    [Test]
    [GameData]
    public void ExperimentalPageIsOneMoreEntry()
    {
        var store = new Store { Values = { ["rt_ao"] = true }, Locks = { ["path_tracing"] = "Needs an NVIDIA GPU with ray tracing." } };
        ExperimentalOptionPage page = null;
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPage(page = new ExperimentalOptionPage(store)));
        var c = host.Movie;
        var option = h.Get(h.Entity, "m_option");
        Assert.That(Rt.ToInt32(h.Get(h.Get(option, "dataProvider"), "length")), Is.EqualTo(6), "one more entry");
        var button = h.Invoke(option, "getButtonAt", 5);
        Assert.That(Rt.IsNullish(button), Is.False, "the bar draws a button for it");
        Assert.That(Rt.ToString(h.Get(button, "label")), Is.EqualTo("Experimental"));
        Assert.That(Rt.IsNullish(h.Invoke(option, "getButtonAt", 4)), Is.False, "the client's buttons stay");
        var tabs = (AsArray)h.Get(h.Entity, "m_tabInstance");
        Assert.That(tabs.Items.Select(g => ((AsArray)g).Items.Count), Is.EqualTo(new[] { 5, 1, 1, 4, 1, 1, 1 }));
        Assert.That(host.Dialog.OwnIndex, Is.EqualTo(13), "after the 12 tabs of the client's entries");
        Assert.That(c.OwnTab, Is.Null, "nothing built until opened");
        Assert.That(store.Reads, Is.Zero, "the store is not read until the page fills");
        Assert.That(host.Dialog.GetPageByIndex(12), Is.SameAs(host.Dialog.Page(14)), "language keeps its index");
        Assert.That(host.Dialog.GetPageByIndex(14), Is.SameAs(host.Dialog.Page(16)), "the account tab follows ours");
        Assert.That(host.Dialog.GetPageByIndex(13), Is.SameAs(page));

        void Select(int o)
        {
            h.Set(option, "selectedIndex", o);
            h.Invoke(h.Entity, "onOption", (object)null);
            for (int i = 0; i < 5; i++) h.Player.Tick();
        }
        Select(5);
        Assert.That(host.Dialog.Tab, Is.EqualTo(13));
        Assert.That(c.OwnTab, Is.Not.Null, "built on open");
        Assert.That(page.Active, Is.True, "the tab's OnTabInit reached the page");
        // Content extends below the 524 px viewport, so OwnTab.height > 524 and m_scrollBar is enabled and reaches m_rtAo
        Assert.That(Rt.ToNumber(h.Get(c.OwnTab, "height")), Is.GreaterThan(524.0), "OwnTab sized to built content height");
        var scrollBar = h.Get(h.Entity, "m_scrollBar");
        Assert.That(Rt.ToBoolean(h.Get(scrollBar, "enabled")), Is.True, "scrollbar enabled when rows extend past 524 px");
        var rtAo = h.Invoke(h.Entity, "getTabChild", "m_rtAo", -1) as AsDisplayObject;
        Assert.That(rtAo, Is.Not.Null);
        var container = h.Get(h.Entity, "m_container") as AsDisplayObject;
        Assert.That(container, Is.Not.Null);
        double tabHeight = Rt.ToNumber(h.Get(c.OwnTab, "height"));
        double topY = container.LocalToGlobal(0, 0).Y;
        double beforeY = rtAo.LocalToGlobal(0, 0).Y - topY;
        Assert.That(beforeY, Is.GreaterThan(500.0), "m_rtAo starts below the 524 px viewport");
        h.Set(scrollBar, "position", 10000.0);
        double maxPos = Rt.ToNumber(h.Get(scrollBar, "position"));
        Assert.That(maxPos, Is.GreaterThan(0.0), "scrollbar advances past 0");
        double targetPos = Math.Round(Math.Clamp((beforeY - 250.0) / Math.Max(1.0, tabHeight - 524.0), 0.0, 1.0) * maxPos);
        h.Set(scrollBar, "position", targetPos);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        double afterY = rtAo.LocalToGlobal(0, 0).Y - topY;
        Assert.That(afterY, Is.InRange(0.0, 500.0), "scrolling m_scrollBar brings m_rtAo into the visible viewport");
        h.Set(scrollBar, "position", 0.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.IsSelected("m_dayNight"), Is.False);
        Assert.That(c.IsSelected("m_rtAo"), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Invoke(h.Entity, "getTabChild", "m_pathTracing", -1), "enabled")), Is.False, "greyed");
        Assert.That(c.GetText("m_pathTracingNote"), Is.EqualTo("Needs an NVIDIA GPU with ray tracing."));
        Assert.That(c.GetText("m_dayNightNote"), Does.Contain("next map"));
        // every row's label and note fit the tab's width on one line
        foreach (var o in ExperimentalOptionPage.Options)
        {
            var note = h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(o.Control), -1);
            Assert.That(Rt.ToNumber(h.Get(note, "textWidth")), Is.LessThan(Rt.ToNumber(h.Get(note, "width")) - 4), o.Key + " note fits");
            Assert.That(Rt.ToString(h.Get(h.Invoke(h.Entity, "getTabChild", o.Control, -1), "label")), Is.EqualTo(o.Label));
        }
        foreach (var s in ExperimentalOptionPage.Sliders)
        {
            var note = h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(s.Control), -1);
            Assert.That(Rt.ToNumber(h.Get(note, "textWidth")), Is.LessThan(Rt.ToNumber(h.Get(note, "width")) - 4), s.Key + " note fits");
            Assert.That(c.GetText(ExperimentalOptionPage.LabelName(s.Control)), Is.EqualTo(s.Label));
            Assert.That(c.GetValue(s.Control), Is.EqualTo(s.Default));
        }
        foreach (var ch in ExperimentalOptionPage.Choices)
        {
            var dd = h.Invoke(h.Entity, "getTabChild", ch.Control, -1);
            Assert.That(Rt.IsNullish(dd), Is.False, ch.Key + " dropdown exists");
            var note = h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(ch.Control), -1);
            Assert.That(Rt.ToNumber(h.Get(note, "textWidth")), Is.LessThan(Rt.ToNumber(h.Get(note, "width")) - 4), ch.Key + " note fits");
            Assert.That(c.GetSelectedIndex(ch.Control), Is.EqualTo(0), ch.Key + " defaults to index 0");
        }

        // Cancel: the change is dropped, nothing stored
        c.SetSelected("m_dayNight", true);
        c.SetSelected("m_pathTracing", true);   // greyed: never read back
        host.Dialog.Call("OnCloseTab");
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        host.Dialog.DropAllChanges();
        Assert.That(page.Value("day_night"), Is.False);
        Assert.That(store.Saves, Is.Empty);

        // OK: only the changed key is stored
        host.Dialog.OpenTab(13);
        c.SetSelected("m_dayNight", true);
        c.SetSelected("m_pathTracing", true);
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That(store.Saves, Is.EqualTo(new[] { "day_night=True" }));
        Assert.That(host.Log, Does.Contain("save"), "the client's option file is written as before");

        // Reset (this page): the free rows go off, the greyed one keeps its value
        store.Values["path_tracing"] = true;
        page.Open(0);
        host.Dialog.ResetPages(1);
        Assert.That(c.IsSelected("m_dayNight"), Is.False);
        Assert.That(c.IsSelected("m_rtAo"), Is.False);
        Assert.That(page.Value("path_tracing"), Is.True, "a greyed row is not reset");
        store.Saves.Clear();
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "day_night=False", "rt_ao=False" }));

        // the client's pages still open at their indices
        Select(1);
        Assert.That(host.Dialog.Tab, Is.EqualTo(6));
        Assert.That(c.GetText("m_devicename"), Is.EqualTo("Test GPU"));
    }

    [Test]
    [GameData]
    public void ExperimentalPageIdleUpdateAllocatesZeroBytesAndSliderUpdatesLive()
    {
        var store = new Store();
        ExperimentalOptionPage page = null;
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPage(page = new ExperimentalOptionPage(store)));
        var c = host.Movie;
        var option = h.Get(h.Entity, "m_option");
        h.Set(option, "selectedIndex", 5);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(page.Active, Is.True);

        // Idle Update() on the open Experimental tab must allocate 0 bytes
        for (int i = 0; i < 4; i++) host.Dialog.Update();
        long idleBytes = Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 16; i++) host.Dialog.Update(); });
        Assert.That(idleBytes, Is.Zero, "idle Update() on the open Experimental tab allocates 0 bytes");

        // Dragging the real Flash slider thumb fires its change event and refreshes the note live
        var slider = h.Invoke(h.Entity, "getTabChild", "m_hdrPeakNits", -1) as AsDisplayObject;
        Assert.That(slider, Is.Not.Null);
        var thumb = h.Get(slider, "thumb") as AsDisplayObject;
        Assert.That(thumb, Is.Not.Null);
        var tb = h.Invoke(thumb, "getBounds", h.Player.Stage);
        double tx = Rt.ToNumber(h.Get(tb, "x")) + Rt.ToNumber(h.Get(tb, "width")) * 0.5;
        double ty = Rt.ToNumber(h.Get(tb, "y")) + Rt.ToNumber(h.Get(tb, "height")) * 0.5;
        h.Player.MouseMove(tx, ty);
        h.Player.MouseButton(true);
        h.Player.MouseMove(tx + 80, ty);
        h.Player.Tick();
        h.Player.MouseButton(false);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        float draggedVal = c.GetValue("m_hdrPeakNits") ?? 0f;
        Assert.That(draggedVal, Is.GreaterThan(HdrDisplay.DefaultPeakNits), "dragging thumb moved slider value");
        host.Dialog.Update();
        float snapped = HdrDisplay.Snap(draggedVal, HdrDisplay.PeakMinNits, HdrDisplay.PeakMaxNits, HdrDisplay.PeakStepNits, HdrDisplay.DefaultPeakNits);
        Assert.That(c.GetText("m_hdrPeakNitsNote"), Does.StartWith($"{(int)snapped} nits."), "live slider note refreshed on Flash event");

        // Once settled, idle Update() returns to 0 bytes
        long settledBytes = Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 16; i++) host.Dialog.Update(); });
        Assert.That(settledBytes, Is.Zero, "idle Update() stays 0 bytes after slider settles");
    }

    /// <summary>When the Experimental page grows past 524px, BuildOwnTab sizes the dynamic GameOptionTab so
    /// GameOptionTab.scrollBarEnable() activates m_scrollBar and scrolling reaches the bottom Combat readability dropdowns
    /// (and any later section).</summary>
    [Test]
    [GameData]
    public void ExperimentalTabEnablesScrollbarAndScrollsToBottomSection()
    {
        var store = new Store();
        ExperimentalOptionPage page = null;
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPage(page = new ExperimentalOptionPage(store)));
        var option = h.Get(h.Entity, "m_option");
        h.Set(option, "selectedIndex", 5);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var tab = host.Movie.OwnTab;
        Assert.That(tab, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(tab, "height")), Is.GreaterThan(524), "tab height exceeds 524px");
        var sb = h.Get(h.Entity, "m_scrollBar");
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.True, "m_scrollBar enabled for overflowing Experimental tab");
        h.Set(sb, "position", 10000.0);
        double maxPos = Rt.ToNumber(h.Get(sb, "position"));
        Assert.That(maxPos, Is.GreaterThan(0), "m_scrollBar has positive scroll range");
        for (int i = 0; i < 3; i++) h.Player.Tick();

        double tabY = Rt.ToNumber(h.Get(tab, "y"));
        var scaleDd = h.Invoke(h.Entity, "getTabChild", "m_damageTextScale", -1);
        var cbDd = h.Invoke(h.Entity, "getTabChild", "m_colourBlind", -1);
        Assert.That(scaleDd, Is.Not.Null, "m_damageTextScale dropdown present");
        Assert.That(cbDd, Is.Not.Null, "m_colourBlind dropdown present");
        Assert.That(tabY + Rt.ToNumber(h.Get(scaleDd, "y")), Is.InRange(0, 500), "scrolling brings m_damageTextScale inside viewport");
        Assert.That(tabY + Rt.ToNumber(h.Get(cbDd, "y")), Is.InRange(0, 500), "scrolling brings m_colourBlind inside viewport");
        // Verify the bottom-most interactive control on ExperimentalOptionPage also scrolls into view
        var lastCtrlName = page.Rows.Last(r => r.Kind is OwnRowKind.Check or OwnRowKind.Choice or OwnRowKind.Slider).Name;
        var lastCtrl = h.Invoke(h.Entity, "getTabChild", lastCtrlName, -1);
        Assert.That(tabY + Rt.ToNumber(h.Get(lastCtrl, "y")), Is.InRange(0, 500), $"scrolling brings {lastCtrlName} inside viewport");
        // Selecting a choice via the movie dropdown updates the page and saves cleanly
        host.Movie.SetSelectedIndex("m_colourBlind", 2);
        host.Movie.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(page.ChoiceValue("colour_blind"), Is.EqualTo(2));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>At login and character select (simple mode) the movie's setLobbyTab keeps only the client's buttons 1, 2
    /// and 4 usable; our page holds graphics settings like Graphics, so its button stays usable and opens its tab.</summary>
    [TestCase(0x6200009)]
    [TestCase(0x620000d)]
    [GameData]
    public void ExperimentalPageUsableInSimpleMode(int scene)
    {
        var store = new Store();
        ExperimentalOptionPage page = null;
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPage(page = new ExperimentalOptionPage(store)), scene: scene);
        Assert.That(host.Dialog.Simple, Is.True);
        var option = h.Get(h.Entity, "m_option");
        bool Enabled(int i) => Rt.ToBoolean(h.Get(h.Invoke(option, "getButtonAt", i), "enabled"));
        Assert.That(Enabled(5), Is.True, "ours stays usable");
        Assert.That(Enabled(1) && Enabled(2) && Enabled(4), Is.True, "the client's lobby buttons");
        Assert.That(Enabled(0), Is.False, "the client's own rule still greys the rest");
        Assert.That(Enabled(3), Is.False);
        h.Set(option, "selectedIndex", 5);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.OwnIndex));
        Assert.That(host.Movie.OwnTab, Is.Not.Null, "built on open");
        Assert.That(page.Active, Is.True);
    }

    /// <summary>Without our page the movie and the indices are the client's.</summary>
    [Test]
    [GameData]
    public void NoOwnPageLeavesTheMovie()
    {
        var (h, host) = Load(0);
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Get(h.Entity, "m_option"), "dataProvider"), "length")), Is.EqualTo(5));
        Assert.That(((AsArray)h.Get(h.Entity, "m_tabInstance")).Items.Count, Is.EqualTo(6));
        Assert.That(host.Dialog.OwnIndex, Is.Zero);
        Assert.That(host.Dialog.GetPageByIndex(13), Is.SameAs(host.Dialog.Page(16)));
    }

    /// <summary>The client's shots go Game, Graphics, Sound by the tab buttons (m_option's BUTTON_SELECT, onOption). Apply
    /// is greyed on the Game page; the Graphics page's fill enables it through m_apply (ApplyButton's registered
    /// controls); nothing greys it on a tab change (updateTab only for CN), so it stays enabled on Sound.</summary>
    [Test]
    [GameData]
    public void ApplyStaysEnabledAfterTheGraphicsPage()
    {
        var (h, host) = Load(0);
        var apply = h.Get(h.Entity, "m_apply");
        bool Enabled() => Rt.ToBoolean(h.Get(apply, "enabled"));
        void Select(int option)
        {
            h.Set(h.Get(h.Entity, "m_option"), "selectedIndex", option);
            h.Invoke(h.Entity, "onOption", (object)null);
            for (int i = 0; i < 5; i++) h.Player.Tick();
        }
        Assert.That(Enabled(), Is.False, "Game page: Apply greyed");
        Select(1);
        Assert.That(host.Dialog.Tab, Is.EqualTo(6));
        Assert.That(Enabled(), Is.True, "Graphics page: Apply enabled");
        Select(2);
        Assert.That(host.Dialog.Tab, Is.EqualTo(7));
        Assert.That(Enabled(), Is.True, "Sound page: Apply still enabled");
    }

    /// <summary>The Game tab's pages fill from the option state, not the movie's own control defaults: Camera's switches
    /// and steps, Battle's damage-form radios, Community's account switches; Interface's meter boxes follow m_b14/m_b15.</summary>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [GameData]
    public void GamePagesShowTheOptions(int tab)
    {
        var (h, host) = Load(tab);
        var c = host.Movie;
        var o = host.Opt;
        switch (tab)
        {
            case 1:
                Assert.That(c.IsSelected("m_enableBgTransparency"), Is.EqualTo(o.CameraOption.BgTransparency));
                Assert.That(c.IsSelected("m_enableVibrateEffect"), Is.EqualTo(o.CameraOption.VibrateEffect));
                Assert.That(c.GetValue("m_cameraLooseStep"), Is.EqualTo((float)o.CameraOption.CameraLooseStep));
                Assert.That(c.GetValue("m_cameraFovStep"), Is.EqualTo((float)o.CameraOption.CameraFovStep));
                break;
            case 2:
                Assert.That(c.IsSelected("m_autoDesc"), Is.EqualTo(o.InterfaceOption.EnableAutoDesc));
                Assert.That(c.GetValue("m_sliderUI"), Is.EqualTo(200f - o.InterfaceOption.UIScale * 100f));
                Assert.That(c.GetValue("m_damageTextScaleStep"), Is.EqualTo((float)o.InterfaceOption.DamageTextScaleStep));
                break;
            case 3:
                Assert.That(c.IsSelected("m_displayMyName"), Is.EqualTo(o.StatusOption.DisplayMyName));
                Assert.That(c.IsSelected("m_displayPcIllust"), Is.EqualTo(o.StatusOption.DisplayPcIllust));
                Assert.That(c.GetSelectedIndex("m_bossMonsterNotify"), Is.EqualTo(o.StatusOption.DisplayBossMonsterNotify));
                break;
            case 4:
                Assert.That(o.BattleOption.GiveDamage, Is.EqualTo(7));
                Assert.That(c.IsSelected("m_giveDamageAll"), Is.True);
                Assert.That(c.IsSelected("m_takeDamageParty"), Is.True, "take 3 = party");
                Assert.That(c.IsSelected("m_diffSize"), Is.True);
                Assert.That(c.IsSelected("m_diffAlpha"), Is.True);
                break;
            case 5:
                Assert.That(c.IsSelected("m_displayMyChatBalloon"), Is.EqualTo(o.CommunityOption.DisplayMyChatBalloon));
                Assert.That(c.IsSelected("m_displayChatComfirmSuper"), Is.Null, "this movie has no Super box; the page skips it");
                Assert.That(c.IsSelected("m_displayChatComfirmWorld"), Is.EqualTo(host.AccountCommunity.DisplayChatComfirmWorld));
                Assert.That(c.IsSelected("m_disablePartyRequest"), Is.EqualTo(host.AccountCommunity.DisablePartyRequest));
                break;
        }
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "reading the controls back leaves the page unchanged");
    }

    /// <summary>The status tab's pet switches (feature 0x8c) fill from the option. The GMS2 movie also has the
    /// m_displayHideOtherPet box, which shows GameOption.Status.DisplayHideOtherPet and reads back into it; the KMS movie
    /// has no such box, so the page skips it there.</summary>
    [Test]
    [GameData]
    public void TheStatusTabShowsTheHideOtherPetBoxWhereTheMovieHasIt()
    {
        var (_, host) = Load(3, setup: x =>
        {
            x.Features.Add(0x8c);
            x.Opt.StatusOption.DisplayHideMyPet = true;
            x.Opt.StatusOption.DisplayHideOtherPet = true;
        });
        var c = host.Movie;
        bool kr = UiDataRows.IsKr(packs);
        Assert.That(c.IsSelected("m_displayHideMyPet"), Is.True);
        Assert.That(c.IsSelected("m_displayHideOtherPet"), kr ? Is.Null : Is.True);
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "reading the controls back leaves the page unchanged");
        if (kr) return;
        c.SetSelected("m_displayHideOtherPet", false);
        Assert.That(host.Dialog.IsNoPageChanged(), Is.False, "the box reads back into the page's status");
    }

    /// <summary>The KR row of gameoptionlocale.xml has one code per list: each dropdown gets one row, one menu row, and is
    /// disabled; the language and voice read back as 0.</summary>
    [Test]
    [GameData]
    public void LanguagePageFillsTheLocaleRows()
    {
        var (h, host) = Load(12);   // the language page is type 12 without the game pad pages
        var c = host.Movie;
        foreach (var n in new[] { "m_languageSelect", "m_regionSelect", "m_voiceSelect" })
        {
            Assert.That(c.GetSelectedIndex(n), Is.EqualTo(0), n);
            Assert.That(c.GetSelectedItemIndex(n), Is.EqualTo(0), n);
        }
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True);
    }

    /// <summary>Tab type 9 (page 10) lists keySetting.xml's category 10, feature-filtered, with the default keys (DefaultKey.xml).</summary>
    [Test]
    [GameData]
    public void InputPageListsTheKeys()
    {
        var (h, host) = Load(9);
        var list = h.Invoke(h.Entity, "getTabChild", "m_keyList", 9);
        Assert.That(Rt.IsNullish(list), Is.False, "m_keyList");
        var dp = h.Get(list, "dataProvider");
        int n = Rt.ToInt32(h.Get(dp, "length"));
        var settings = host.Keys.GetSettingList(host.Dialog.GetPageByIndex(9).Id);   // tab type 9 is page 10
        Assert.That(n, Is.EqualTo(settings.Count));
        var first = h.Invoke(dp, "requestItemAt", 0);
        long action = settings[0].Action;
        Assert.That(Rt.ToString(h.Get(first, "label")), Is.EqualTo(host.Keys.ActionName(action)));
        Assert.That(Rt.ToString(h.Get(first, "primaryKey")), Is.EqualTo(host.Keys.GetKeyName(host.Keys.FindKeyByActionAndPriority(action, 0))));
        TestContext.WriteLine($"{n} rows; first {Rt.ToString(h.Get(first, "label"))} = {Rt.ToString(h.Get(first, "primaryKey"))}");
        Assert.That(Rt.ToString(h.Get(first, "primaryKey")), Is.Not.Empty, "the first action has a default key");
    }

    [Test]
    [GameData]
    public void HdrAndShimmerImageTooltips()
    {
        var (h, _) = Load(0);
        foreach (var (name, kind, path) in new[] { ("m_hdr", "hdr", "HDR_PATH"), ("m_shimmer", "shimmer", "distortion_path") })
        {
            var d = h.Controller.GetUserData("getTooltip", new object[] { name });
            Assert.That(d["tooltip"], Is.EqualTo("export_common_tooltip_tooltipImageOption"));
            Assert.That(d["optionDesc"], Is.EqualTo("$s_gameoption_tooltip_" + kind));
            Assert.That(d["imgPath"], Is.EqualTo(tables.CommonResource(path)).And.StartsWith("./Data/Resource/Image/"));
            var shown = TooltipTests.Draw(d);
            TestContext.WriteLine(name + ": " + string.Join(" | ", shown));
            Assert.That(shown, Is.Not.Empty);
            Assert.That(shown, Has.None.StartsWith("$s_"), "the movie localizes the ids");
        }
        Assert.That(h.Controller.GetUserData("getTooltip", new object[] { "m_other" }), Is.Null);
    }

    /// <summary>The Graphics page's rows below the scroll pane take no mouse hits: the pane (m_container) is clipped by a
    /// timeline clip-depth mask, which decides the hits for the children up to its clip depth (CalcDisplayListHitTestMaskArray
    /// 0x1425fbff0). Before, the hidden rows under m_apply / m_ok took the mouse (the weapon effect row's tooltip showed over
    /// the buttons). At two stage sizes: the window's 1280x720 and 1680x1050 client areas.</summary>
    [TestCase(1282, 722)]
    [TestCase(1682, 1052)]
    [GameData]
    public void PaneRowsOutsideTheMaskTakeNoHits(int w, int hh)
    {
        var (h, _) = Load(6, w, hh);
        var p = h.Player;
        object Get(object o, string n) => p.RT.GetProperty(o, Name.Public(n));
        foreach (var name in new[] { "m_apply", "m_ok", "m_init" })
        {
            var b = h.Invoke(h.Entity, "getChildByName", name) as AsDisplayObject ?? FindNamed(p, p.Stage, name);
            Assert.That(b, Is.Not.Null, name);
            var r = p.Call(b, "getBounds", p.Stage);
            double x = Rt.ToNumber(Get(r, "x")) + Rt.ToNumber(Get(r, "width")) / 2, y = Rt.ToNumber(Get(r, "y")) + Rt.ToNumber(Get(r, "height")) / 2;
            bool onButton = false;
            for (AsDisplayObject t = p.MouseTarget(x, y); t != null; t = t.Parent) onButton |= t == b;
            Assert.That(onButton, Is.True, $"{name}: the mouse at its centre ({x:F0},{y:F0}) reaches it");
        }
    }

    /// <summary>GitHub issue #25: the common actions in the real options movie ask for the client's UI sounds. Every CLIK
    /// Button (the check box, the drop-down, the tab buttons, the push buttons) sends its sound map's name from setState
    /// through MS2DataModel.playSound, NotifySwfEntity::playSound (notifyswfentity.cpp:60) to PlaySystemSound; the dialog's
    /// close plays UIDialog's m_d0 "dialog_close" (uidialog.cpp:382). Before, the playSound static did nothing and the
    /// dialog's close played nothing. Each name is a systemsound.xml row; with the sound bank, each plays in the UISound
    /// category (the UI sound option's volume).</summary>
    [Test, GameData, NonParallelizable]   // sets UiSound.Requested, which every fixture's movie loads and button states reach
    public void CommonActionsRequestTheClientsUiSounds()
    {
        var got = new List<string>();
        UiSound.Requested = (n, a) => got.Add(a.Length == 0 ? n : n + "|" + a);
        try
        {
            var (h, host) = Load(6);
            var p = h.Player;
            object Get(object o, string n) => p.RT.GetProperty(o, Name.Public(n));
            List<string> Do(string what, Action act)
            {
                got.Clear();
                act();
                for (int i = 0; i < 5; i++) p.Tick();
                TestContext.WriteLine($"{what}: [{string.Join(", ", got)}]");
                return new List<string>(got);
            }
            (double X, double Y) Centre(object o)
            {
                Assert.That(o, Is.InstanceOf<AsDisplayObject>());
                var r = p.Call(o, "getBounds", p.Stage);
                return (Rt.ToNumber(Get(r, "x")) + Rt.ToNumber(Get(r, "width")) / 2, Rt.ToNumber(Get(r, "y")) + Rt.ToNumber(Get(r, "height")) / 2);
            }
            void ClickOn(object o) { var (x, y) = Centre(o); p.Click(x, y); }
            // the client's ids: the sound map of the button under the mouse (CLIK Button's playSound sends _soundMap[state],
            // which set_soundClick / set_soundOver fill with getSoundId of the inspectable), and UIDialog's m_c8 / m_d0
            // (uidialog.cpp:203-204)
            string SoundOf(object o, string state)
            {
                var (x, y) = Centre(o);
                for (AsDisplayObject t = p.MouseTarget(x, y); t != null; t = t.Parent)
                {
                    object raw;
                    try { raw = Get(t, state); } catch (AsThrow) { continue; }   // not a Button
                    return Rt.ToString(p.Call(t, "getSoundId", raw));          // set_soundClick / set_soundOver's map entry
                }
                Assert.Fail("no button under " + Get(o, "name"));
                return null;
            }
            string ClickId(object o) => SoundOf(o, "soundClick");
            var vsync = h.Invoke(h.Entity, "getTabChild", "m_vsync", -1);
            var combo = h.Invoke(h.Entity, "getTabChild", "m_resolution", -1);
            var bar = Get(h.Entity, "m_option") as AsContainer;
            Assert.That(bar, Is.Not.Null, "m_option");
            var tabButton = bar.Children[bar.Children.Count - 1];
            string checkClick = ClickId(vsync), checkOver = SoundOf(vsync, "soundOver"), comboClick = ClickId(combo), tabClick = ClickId(tabButton);
            var check = Do("check box", () => ClickOn(vsync));
            var open = Do("combo open", () => ClickOn(combo));
            Do("combo close", () => ClickOn(combo));
            var tab = Do("tab", () => ClickOn(tabButton));
            Assert.That(host.Dialog.Tab, Is.Not.EqualTo(6), "the tab click changed the page");
            Assert.That(check, Does.Contain(checkClick).And.Contain("button_click"), "check box");
            Assert.That(open, Does.Contain(comboClick).And.Contain("button_click"), "combo open");
            Assert.That(tab, Does.Contain(tabClick).And.Contain("button_click"), "tab");
            Assert.That(check, Does.Contain(checkOver).And.Contain("button_over"), "the check box's roll over");

            // a fresh dialog, nothing changed: its open sound, then the close button's click and the dialog's close sound
            got.Clear();
            var (h2, host2) = Load(0);
            var opened = new List<string>(got);
            TestContext.WriteLine($"open: [{string.Join(", ", opened)}]");
            h = h2; p = h2.Player;
            var closeButton = Get(h2.Entity, "m_close");
            string closeClick = ClickId(closeButton);
            var close = Do("close button", () => ClickOn(closeButton));
            Assert.That(host2.Log, Does.Contain("close"), "the close button closed the dialog");
            Assert.That(opened, Does.Contain(UiController.OpenSound), "the dialog's open sound (uidialog.cpp:587)");
            Assert.That(close, Does.Contain(closeClick).And.Contain("button_click"), "the close button's click");
            Assert.That(close[^1], Is.EqualTo(UiController.CloseSound), "the dialog's close sound (uidialog.cpp:382)");

            // the click and the dialog's sounds are systemsound.xml rows with a sound (PlaySystemSound finds them; a name
            // with no row or no sound, as button_over, is silent in the client too); with the sound bank each plays in the
            // UISound category, the one the UI sound option's step sets (SoundVolumes)
            var table = Ms2.Audio.SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
            var soundDir = Path.Combine(DataSets.Dir(), "Sound");
            var library = File.Exists(Path.Combine(soundDir, "MS2Sound.fev")) ? Ms2.Audio.SoundLibrary.Shared(soundDir) : null;
            foreach (var id in check.Concat(open).Concat(tab).Concat(opened).Concat(close).Distinct())
            {
                var path = table.Resolve(id);
                TestContext.WriteLine($"{id}: row {(table.Find(id) != null)} sound {path ?? "none"}");
                if (path == null && id is not ("button_click" or UiController.OpenSound or UiController.CloseSound)) continue;   // the client's table plays nothing for it either
                Assert.That(path, Is.Not.Null, $"{id}: a systemsound.xml row with a sound");
                if (library == null) continue;
                var clip = library.ResolveEvent(path);
                Assert.That(clip, Is.Not.Null, $"{id}: {path} is a bank event");
                TestContext.WriteLine($"{id}: {path} category {clip.Category}");
                Assert.That(clip.Category, Is.EqualTo(Ms2.Audio.SoundCategories.UiSound), $"{id}: the UISound category");
            }
        }
        finally { UiSound.Requested = null; }
    }

    static AsDisplayObject FindNamed(Player p, AsDisplayObject o, string name)
    {
        if (p.RT.GetProperty(o, Name.Public("name")) as string == name) return o;
        if (o is AsContainer c) foreach (var k in c.Children) if (FindNamed(p, k, name) is { } f) return f;
        return null;
    }

    /// <summary>The real movie's slider runs 80..120 on a window that allows no smaller option than 0.8; a stored 0.5 (chosen
    /// on a wide window) is cut to 120 there. The page must still read back as unchanged and keep 0.5, and a wide window's
    /// range reaches 150.</summary>
    [TestCase(0.8f, 0.5f, 0.5f, 120f)]
    [TestCase(0.5f, 0.5f, 0.5f, 150f)]
    [TestCase(0.8f, 1.0f, 1.0f, 100f)]
    [TestCase(0.64f, 0.65f, 0.65f, 135f)]
    [GameData]
    public void AnUntouchedUiScaleSliderKeepsTheStoredOption(float minUi, float option, float kept, float shown)
    {
        var (h, host) = Load(2, setup: x => { x.MinUi = minUi; x.Opt.InterfaceOption.UIScale = option; });
        Assert.That(host.Movie.GetValue("m_sliderUI"), Is.EqualTo(shown));
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "nothing was touched");
        Assert.That(((Ms2.Formats.Options.InterfaceOptionPage)host.Dialog.GetPageByIndex(2)).State.UIScale, Is.EqualTo(kept).Within(1e-5f));
    }

    /// <summary>The Camera tab replaces the original m_enableVibrateEffect checkbox in place with a single 0-150%
    /// Camera Shake Strength slider: 0% writes vibrateEffect=false in GameOption.xml while keeping the last non-zero
    /// strength in user://settings.cfg; &gt;0% writes vibrateEffect=true and saves the strength; loading with
    /// vibrateEffect=false in XML shows 0%, and turning back on restores the last non-zero strength (default 100%).</summary>
    [Test]
    [GameData]
    public void CameraPageReplacesVibrateCheckboxWithStrengthSliderAndRoundTripsXmlOff()
    {
        var (h, host) = Load(1);
        var c = host.Movie;
        var apply = h.Get(h.Entity, "m_apply");
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.False, "Apply starts greyed on untouched Camera tab");
        Assert.That(c.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(100f));
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("100%"));
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "untouched Camera tab reports no changes");

        var cb = h.Invoke(h.Entity, "getTabChild", "m_enableVibrateEffect", -1);
        var sl = h.Invoke(h.Entity, "getTabChild", CameraOptionPage.VibrateStrengthControl, -1);
        var loose = h.Invoke(h.Entity, "getTabChild", "m_cameraLooseStep", -1);
        Assert.That(Rt.ToBoolean(h.Get(cb, "visible")), Is.False, "original checkbox hidden (replaced by the single slider)");
        Assert.That(Rt.ToNumber(h.Get(sl, "minimum")), Is.EqualTo(0.0));
        Assert.That(Rt.ToNumber(h.Get(sl, "maximum")), Is.EqualTo(150.0));
        Assert.That(Rt.ToNumber(h.Get(loose, "y")), Is.GreaterThan(Rt.ToNumber(h.Get(sl, "y")) + 40), "Smooth Camera shifted clear below");

        // 70%: enables Apply, writes vibrateEffect=true and stores 70 in settings
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 70f);
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("70%"));
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.True, "moving the slider enables Apply");
        Assert.That(host.Dialog.IsNoPageChanged(), Is.False);
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That((host.Opt.CameraOption.VibrateEffect, host.ShakeStrength), Is.EqualTo((true, 70)));

        // 0% <-> off round trip: writes vibrateEffect=false in GameOption.xml, preserves 70 as last non-zero strength
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 0f);
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("0%"));
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(host.Opt.CameraOption.VibrateEffect, Is.False, "0% writes vibrateEffect off");
        Assert.That(host.ShakeStrength, Is.EqualTo(70), "last non-zero strength preserved in settings");

        // Off in XML -> 0% shown on load (both with default 100 and with remembered 70)
        var (_, hostOffDefault) = Load(1, setup: x => { x.Opt.CameraOption.VibrateEffect = false; });
        Assert.That(hostOffDefault.Movie.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(0f), "off in XML -> 0% shown");
        Assert.That(hostOffDefault.Movie.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("0%"));
        var pageOffDefault = (CameraOptionPage)hostOffDefault.Dialog.Page(1);
        Assert.That(pageOffDefault.LastNonZeroStrength, Is.EqualTo(100), "default non-zero is 100%");
        pageOffDefault.SetVibrateEnabled(true);
        Assert.That(pageOffDefault.ShakeStrength, Is.EqualTo(100), "turning back on restores default 100%");

        var (_, hostOffSaved) = Load(1, setup: x => { x.Opt.CameraOption.VibrateEffect = false; x.ShakeStrength = 70; });
        Assert.That(hostOffSaved.Movie.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(0f), "off in XML -> 0% shown even with saved 70");
        var pageOffSaved = (CameraOptionPage)hostOffSaved.Dialog.Page(1);
        pageOffSaved.SetVibrateEnabled(true);
        Assert.That(pageOffSaved.ShakeStrength, Is.EqualTo(70), "turning back on restores last non-zero 70%");

        // Re-enabled in XML -> reload shows remembered 70%
        var (_, hostReenabled) = Load(1, setup: x => { x.Opt.CameraOption.VibrateEffect = true; x.ShakeStrength = 70; });
        Assert.That(hostReenabled.Movie.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(70f));

        // 150% and Reset -> 100%
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 150f);
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That((host.Opt.CameraOption.VibrateEffect, host.ShakeStrength), Is.EqualTo((true, 150)));
        host.Dialog.ResetPages(1);
        Assert.That(c.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(100f));
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("100%"));
    }
}
