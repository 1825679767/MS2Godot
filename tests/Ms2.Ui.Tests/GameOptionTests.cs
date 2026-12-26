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
    // Read from the shared caches each time, not held in PerDataSet slots: other fixtures open the dialog through Load, and
    // this fixture's end drops its slots while they still run beside it.
    static PackSet packs => TestData.Packs(DataSets.Dir());
    static MovieSource src => TestData.Movies(packs);
    static GameTables tables => GameTables.Shared(packs, "en");

    /// <summary>A key table of its own: a test that binds keys leaves the shared one alone.</summary>
    internal static KeyTable NewKeys() => new(packs, "en");

    /// <summary>The game around the dialog, recorded; the movie calls go to the controller.</summary>
    internal sealed class Host : IGameOptionDialogHost
    {
        public GameOptionController Movie;
        /// <summary>The stage of a window that is not the movie's.</summary>
        public Ms2.Avm2.Flash.Player Stage;
        public GameOptionDialog Dialog;
        public readonly List<string> Log = new();
        public GameOption Opt = new(0) { SoundOption = { BgmSoundStep = 6, MainSoundStep = 8 } };
        public readonly SoundFlag Flag = new();
        public SoundVolumes Volumes;
        /// <summary>The dialog runs on the native window's form instead of the movie.</summary>
        public OptionForm Form;
        public bool FormClosed;
        public IOptionTab Tab => (IOptionTab)Form ?? Movie.Controls;
        public void Invoke(string m, params object[] a) { if (Form != null) Form.Invoke(m, a); else Movie.Invoke(m, a); }
        public string InvokeString(string m) => Form != null ? Form.InvokeString(m) : Movie.InvokeString(m);
        public void SetApplyEnabled(bool e) { Log.Add("apply " + e); if (Form != null) Form.SetApplyEnabled(e); else Movie.SetApplyEnabled(e); }
        public void CloseDialog() { Log.Add("close"); if (Form != null) FormClosed = true; else Movie.CloseMovie(); }
        public int AddOwnTab(IOwnOptionTab tab) => Form != null ? Form.AddOwnTab(tab) : Movie.AddOwnTab(tab);
        public void EnableOwnTab() { if (Form != null) Form.EnableOwnTab(); else Movie.EnableOwnTab(); }
        public bool ShowTab(int index) => Form != null ? Form.ShowTab(index) : Movie.ShowTab(index);
        public bool IsClosed => Form != null ? FormClosed : Movie == null || Movie.IsClosed;
        public void MessageBox(int id, string tag) => Log.Add($"box {id:x} {tag}");
        public void Notice(int id) => Log.Add($"notice {id:x}");
        public void ResetBox(string t, string a, string c, string x) => Log.Add($"reset {c}");
        public string Common(int id) => $"#{id:x}";
        public string CommonByKey(string k) => k;
        public string FormatStringId(int id, params object[] a) => $"#{id:x}:" + string.Join(",", a);
        public readonly HashSet<int> Features = new();
        /// <summary>The movie is told of the features too (its rows for one show).</summary>
        public bool MovieFeatures;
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
        public IKeyTable OverrideKeys;
        public IKeyTable Keys => OverrideKeys ?? (keyTable ??= new KeyTable(packs, "en"));
        KeyTable keyTable;
        public int Region => 0;
        public GameOptionLocale.Row OverrideLocaleData;
        public bool OverrideFileExists;
        public GameOptionLocale.Row LocaleData => OverrideLocaleData ??
            GameOptionLocale.Parse(XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/gameoptionlocale.xml")).TrimStart('\ufeff'))).GetLocaleData(0, false);
        public int RunningVoice => 0;
        public bool FileExists(string path) => OverrideFileExists;
        public void TextNotice(string text) => Log.Add("text " + text);
        public void NextMessageBox() => Log.Add("next box");
        public void PageMessageBox(int id, string tag, OptionPage listener) => Log.Add($"pagebox {id:x} {tag}");
        public void PageTextBox(string text, int type, string tag, OptionPage listener) => Log.Add($"pagetextbox {type} {tag}");
        public void ApplyCamera(GameOption.Camera c) => Log.Add("camera");
        public int ShakeStrength = CameraOptions.DefaultVibrateStrength;
        public string ShakeStrengthLock;
        public int CameraShakeStrength => ShakeStrength;
        public string CameraShakeStrengthLock => ShakeStrengthLock;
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

    internal static (UiHost, Host) Load(int tab, int stageW = 1282, int stageH = 722, Action<Host> setup = null, int scene = 0)
    {
        var host = new Host { SceneId = scene };
        host.Dialog = new GameOptionDialog(host);
        host.Movie = new GameOptionController { Dialog = host.Dialog };
        setup?.Invoke(host);
        if (tab != 0) host.Dialog.SetTab(tab);
        var (rt, p) = host.Stage is { } native ? (native.RT, native) : src.Open(host.Movie.Movie, r => r.Budget = 20_000_000);
        p.StageW = stageW; p.StageH = stageH;
        var model = new UiModel(tables);
        if (host.MovieFeatures) model.FeatureEnabledByName = n => host.Features.Contains(Array.IndexOf(FeatureTable.Names, n) + 1);
        var h = new UiHost(p, host.Movie, model);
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
    internal sealed class Store : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Values = new();
        public readonly Dictionary<string, float> Numbers = new();
        public readonly Dictionary<string, string> Locks = new();
        public readonly List<string> Saves = new();
        public readonly List<string> NumberSaves = new();
        public readonly List<string> Actions = new();
        public int Reads;
        public readonly List<string> ReadKeys = new();
        public bool Get(string key) { Reads++; ReadKeys.Add(key); return Values.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultOf(key); }
        public float GetNumber(string key) { Reads++; ReadKeys.Add(key); return Numbers.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultNumber(key); }
        /// <summary>Why no row can be changed, null when they can.</summary>
        public string LockAll;
        public string Lock(string key) => Locks.GetValueOrDefault(key) ?? LockAll;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) { Values[k] = v; Saves.Add($"{k}={v}"); }
        }
        public void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values)
        {
            foreach (var (k, v) in values) { Numbers[k] = v; NumberSaves.Add($"{k}={v:0}"); }
        }
        public void InvokeAction(string key) => Actions.Add(key);
    }

    /// <summary>Every side-list entry of the pages a page list entry or a client button shows, as (option, category) per
    /// movie tab index: the first click that opens each tab, as onOption / onCategory run it.</summary>
    internal static Dictionary<int, (int Opt, int Cat)> MapTabs(UiHost h, Host host)
    {
        var map = new Dictionary<int, (int Opt, int Cat)>();
        var option = h.Get(h.Entity, "m_option");
        int options = Rt.ToInt32(h.Get(h.Get(option, "dataProvider"), "length"));
        for (int o = 0; o < options; o++)
        {
            SelectAt(h, o, -1);
            var category = h.Get(h.Entity, "m_category");
            int cats = Rt.IsNullish(category) ? 0 : Rt.ToInt32(h.Get(h.Get(category, "dataProvider"), "length"));
            if (cats == 0) map.TryAdd(host.Dialog.Tab, (o, -1));   // a list opens its first entry: that is (o, 0)
            for (int ci = 0; ci < cats; ci++)
            {
                SelectAt(h, o, ci);
                map.TryAdd(host.Dialog.Tab, (o, ci));
            }
        }
        return map;
    }

    /// <summary>A click on page list entry <paramref name="o"/>, then (when not negative) on category <paramref name="cat"/>.</summary>
    internal static void SelectAt(UiHost h, int o, int cat)
    {
        h.Set(h.Get(h.Entity, "m_option"), "selectedIndex", o);
        h.Invoke(h.Entity, "onOption", (object)null);
        if (cat >= 0)
        {
            var category = h.Get(h.Entity, "m_category");
            h.Set(category, "selectedIndex", cat);
            h.Invoke(h.Entity, "onCategory", (object)null);
        }
        for (int i = 0; i < 5; i++) h.Player.Tick();
    }

    /// <summary>Our pages join the client's lists: Accessibility is one more page list entry after the client's five, every
    /// other page of ours is an entry in its client button's side list, and each is built only when first opened. Its rows
    /// show the store, a greyed key shows its reason, OK stores only the changed keys, Cancel and Reset behave as the
    /// client's pages do, and the client's pages keep their indices.</summary>
    [Test]
    [GameData]
    public void OwnPagesJoinTheClientLists()
    {
        var store = new Store { Values = { ["rt_ao"] = true }, Locks = { ["path_tracing"] = "Needs an NVIDIA GPU with ray tracing." } };
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var c = host.Movie;
        var d = host.Dialog;
        var option = h.Get(h.Entity, "m_option");
        Assert.That(Rt.ToInt32(h.Get(h.Get(option, "dataProvider"), "length")), Is.EqualTo(6), "one more entry");
        var button = h.Invoke(option, "getButtonAt", 5);
        Assert.That(Rt.IsNullish(button), Is.False, "the bar draws a button for it");
        Assert.That(Rt.ToString(h.Get(button, "label")), Is.EqualTo("Accessibility"));
        Assert.That(Rt.IsNullish(h.Invoke(option, "getButtonAt", 4)), Is.False, "the client's buttons stay");
        var lighting = (OwnOptionPage)d.PageOf(OwnOptionTab.Lighting);
        int lightingIndex = d.MovieIndexOf(lighting);
        Assert.That(c.OwnTabAt(lightingIndex), Is.Null, "nothing built until opened");
        // The dialog opens on the Camera tab, which fills its own port-added rows at once; no other tab's key is read
        // until that tab fills.
        Assert.That(d.Tab, Is.EqualTo(1), "the dialog opens on the Camera tab");
        Assert.That(store.ReadKeys.Where(k => ExperimentalOptionPage.TabOf(k) != OwnOptionTab.Camera), Is.Empty,
            "the store is not read for a tab until that tab fills");
        // the client numbers its pages by map order (key 8 and 12 are absent here), our entries placed between them
        int n = 0;
        foreach (var p in d.Pages)
        {
            if (d.IsOwnIndex(d.MovieIndexOf(p))) continue;
            n++;
            Assert.That(d.GetPageByIndex(d.MovieIndex(n)), Is.SameAs(p), $"client page {n} (key {p.Id}) keeps its place");
            Assert.That(d.ClientIndex(d.MovieIndex(n)), Is.EqualTo(n));
        }
        Assert.That(n, Is.GreaterThan(8));


        var map = MapTabs(h, host);
        var category = h.Get(h.Entity, "m_category");
        foreach (var e in OwnPages.Entries)
        {
            var page = d.PageOf(e.Tab);
            if (page is not OwnOptionPage) continue;   // the pad rows sit on the client's pad page when it has one
            int index = d.MovieIndexOf(page);
            Assert.That(map.TryGetValue(index, out var at), Is.True, $"{e.Label} has an entry");
            Assert.That(at.Cat, Is.GreaterThanOrEqualTo(0), $"{e.Label} is a side-list entry");
            SelectAt(h, at.Opt, at.Cat);
            Assert.That(Rt.ToString(h.Get(h.Invoke(category, "getButtonAt", at.Cat), "label")), Is.EqualTo(e.Label), $"{e.Label} label at {at.Opt}:{at.Cat}");
            Assert.That(c.OwnTabAt(index), Is.Not.Null, $"{e.Label} built on open");
        }

        // Lighting holds the lighting and path tracing rows
        var (lo, lc) = map[lightingIndex];
        SelectAt(h, lo, lc);
        Assert.That(d.Tab, Is.EqualTo(lightingIndex));
        Assert.That(lighting.Active, Is.True, "the tab's OnTabInit reached the page");
        Assert.That(Rt.ToBoolean(h.Get(h.Invoke(h.Entity, "getTabChild", "m_pathTracing", -1), "enabled")), Is.False, "greyed");
        Assert.That(c.GetText("m_pathTracingNote"), Is.EqualTo("Needs an NVIDIA GPU with ray tracing."));
        Assert.That(c.IsSelected("m_dayNight"), Is.False);
        Assert.That(c.IsSelected("m_rtAo"), Is.True);
        Assert.That(Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_dayNightNote", -1)), Is.True, "no note under a row with no lock");
        Assert.That(h.RT.Errors, Is.Empty, "opening our pages must produce no AS3 runtime errors");

        // Every row's label and note fit on one line on its target tab, and the buttons dispatch their actions
        var evCls = h.RT.GetClass("flash.events.Event");
        var tabs = ExperimentalOptionPage.Options.Select(o => o.Key).Concat(ExperimentalOptionPage.Sliders.Select(s => s.Key))
            .Concat(ExperimentalOptionPage.IntOptions.Select(o => o.Key)).Concat(ExperimentalOptionPage.Choices.Select(o => o.Key))
            .Concat(ExperimentalOptionPage.AllActions.Select(a => a.Key)).Select(ExperimentalOptionPage.TabOf).Distinct().ToList();
        foreach (var tab in tabs)
        {
            var slice = d.ExtrasOf(tab);
            if (slice == null || d.PageOf(tab) == null) continue;
            int index = d.MovieIndexOf(d.PageOf(tab));
            if (!map.TryGetValue(index, out var at)) continue;   // a page the dialog does not show here
            SelectAt(h, at.Opt, at.Cat);
            Assert.That(d.Tab, Is.EqualTo(index), $"selected {tab}");
            // every row shows its description as the client's hover tooltip (a slider's on the hover area over its
            // label); a note sits under a locked row only, on one line
            string TipOf(string control) => h.Get(h.Invoke(h.Entity, "getTabChild", control, -1), "_tooltipData") is AsObject t
                ? Rt.ToString(h.Get(t, "text")) : null;   // the component keeps what set tooltipData was given here
            void Fits(string key, string control, bool slider = false)
            {
                Assert.That(TipOf(slider ? GameOptionController.TipAreaName(control) : control),
                    Is.Not.Null.And.Not.Empty.And.Not.EqualTo("null"), key + " tooltip");
                var note = h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(control), -1);
                if (Rt.IsNullish(note)) return;
                Assert.That(Rt.ToNumber(h.Get(note, "textWidth")), Is.LessThan(Rt.ToNumber(h.Get(note, "width")) - 4), key + " note fits");
            }
            foreach (var o in ExperimentalOptionPage.Options)
            {
                if (ExperimentalOptionPage.TabOf(o.Key) != tab || !slice.Has(o.Key)) continue;
                var ctrl = h.Invoke(h.Entity, "getTabChild", o.Control, -1);
                Assert.That(Rt.IsNullish(ctrl), Is.False, $"{o.Key} on {tab}");
                Fits(o.Key, o.Control);
                Assert.That(Rt.ToString(h.Get(ctrl, "label")), Is.EqualTo(o.Label));
            }
            foreach (var s in ExperimentalOptionPage.Sliders)
            {
                if (ExperimentalOptionPage.TabOf(s.Key) != tab || !slice.Has(s.Key)) continue;
                Fits(s.Key, s.Control, slider: true);
                Assert.That(c.GetText(ExperimentalOptionPage.LabelName(s.Control)), Is.EqualTo(ExperimentalOptionPage.SliderLabelText(s, s.Default)));
                Assert.That(c.GetValue(s.Control), Is.EqualTo(s.Default));
            }
            foreach (var o in ExperimentalOptionPage.IntOptions)
            {
                if (ExperimentalOptionPage.TabOf(o.Key) != tab || !slice.Has(o.Key)) continue;
                Fits(o.Key, o.Control, slider: o.Kind == ExperimentalOptionPage.IntKind.Slider);
                Assert.That(h.Invoke(h.Entity, "getTabChild", o.Control, -1), Is.Not.Null, o.Key + " control built");
            }
            foreach (var ch in ExperimentalOptionPage.Choices)
            {
                if (ExperimentalOptionPage.TabOf(ch.Key) != tab || !slice.Has(ch.Key)) continue;
                var dd = h.Invoke(h.Entity, "getTabChild", ch.Control, -1);
                Assert.That(Rt.IsNullish(dd), Is.False, ch.Key + " dropdown exists");
                Fits(ch.Key, ch.Control);
                Assert.That(c.GetSelectedIndex(ch.Control), Is.EqualTo(0), ch.Key + " defaults to index 0");
            }
            foreach (var act in ExperimentalOptionPage.AllActions)
            {
                if (ExperimentalOptionPage.TabOf(act.Key) != tab || !slice.Has(act.Key)) continue;
                var btn = h.Invoke(h.Entity, "getTabChild", act.Control, -1);
                Assert.That(Rt.IsNullish(btn), Is.False, act.Control + " created");
                Assert.That(Rt.ToString(h.Get(btn, "label")), Is.EqualTo(act.Label));
                Fits(act.Key, act.Control);
                h.Invoke(btn, "dispatchEvent", h.RT.Construct(evCls, new object[] { "buttonClick", false, false }));
            }
        }
        Assert.That(store.Actions, Is.EquivalentTo(new[] { "export_settings", "import_settings", "settings_profiles", "map_pins", "bug_report_copy", "open_screenshot_folder", "open_log_folder", "quick_setup", "whats_new", "export_house_layout", "import_house_layout", "clear_house_layout" }));
        Assert.That(h.RT.Errors, Is.Empty, "visiting all tabs with port-added rows must produce no AS3 runtime errors");

        // Cancel on Lighting: the change is dropped, nothing stored
        SelectAt(h, lo, lc);
        c.SetSelected("m_dayNight", true);
        d.Call("OnCloseTab");
        Assert.That(lighting.HasChanges(), Is.EqualTo(1));
        d.DropAllChanges();
        Assert.That(lighting.Value("day_night"), Is.False);
        Assert.That(store.Saves, Is.Empty);

        // OK on Lighting: only the changed key is stored
        d.OpenTab(lightingIndex);
        c.SetSelected("m_dayNight", true);
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That(store.Saves, Is.EqualTo(new[] { "day_night=True" }));
        Assert.That(host.Log, Does.Contain("save"), "the client's option file is written as before");

        // Reset (this page = Lighting): free rows go off; the greyed path_tracing keeps its value
        store.Values["path_tracing"] = true;
        lighting.Open(0);
        d.ResetPages(1);
        Assert.That(c.IsSelected("m_dayNight"), Is.False);
        Assert.That(c.IsSelected("m_rtAo"), Is.False);
        Assert.That(lighting.Value("path_tracing"), Is.True, "a greyed row is not reset");
        store.Saves.Clear();
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "day_night=False", "rt_ao=False" }));
    }

    [Test]
    [GameData]
    public void ExperimentalPageIdleUpdateAllocatesZeroBytesAndSliderUpdatesLive()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var c = host.Movie;
        SelectAt(h, 1, 2);   // Graphics -> HDR Monitor (holds the HDR peak nits slider)
        int hdrAt = host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.HdrMonitor));
        Assert.That(host.Dialog.Tab, Is.EqualTo(hdrAt));

        // Idle Update() on the open HDR Monitor page with port-added sliders must allocate 0 bytes
        for (int i = 0; i < 4; i++) host.Dialog.Update();
        long idleBytes = Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 16; i++) host.Dialog.Update(); });
        Assert.That(idleBytes, Is.Zero, "idle Update() on the open HDR Monitor page allocates 0 bytes");

        // Dragging the real Flash slider thumb fires its change event and refreshes the label's value live
        var slider = h.Invoke(h.Entity, "getTabChild", "m_hdrPeakNits", -1) as AsDisplayObject;
        Assert.That(slider, Is.Not.Null);
        // Scroll m_hdrPeakNits into the visible 524px viewport so m_container's mask does not clip mouse input
        var sb = h.Get(h.Entity, "m_scrollBar");
        var gfxTab = h.Invoke(h.Entity, "getTabComponent", hdrAt) as AsDisplayObject;

        var container = h.Get(h.Entity, "m_container") as AsDisplayObject;
        double topY = container.LocalToGlobal(0, 0).Y;
        double sliderRelY = slider.LocalToGlobal(0, 0).Y - topY;
        if (sliderRelY > 450.0)
        {
            double tabHeight = Rt.ToNumber(h.Get(gfxTab, "height"));
            h.Set(sb, "position", 10000.0);
            double maxPos = Rt.ToNumber(h.Get(sb, "position"));
            double targetPos = Math.Round(Math.Clamp((sliderRelY - 250.0) / Math.Max(1.0, tabHeight - 524.0), 0.0, 1.0) * maxPos);
            h.Set(sb, "position", targetPos);
            for (int i = 0; i < 3; i++) h.Player.Tick();
        }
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
        Assert.That(c.GetText("m_hdrPeakNitsLabel"), Does.EndWith($": {(int)snapped} nits"), "live slider label refreshed on Flash event");

        // Once settled, idle Update() returns to 0 bytes
        long settledBytes = Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 16; i++) host.Dialog.Update(); });
        Assert.That(settledBytes, Is.Zero, "idle Update() stays 0 bytes after slider settles");
    }

    /// <summary>Every tab that grows past 524px activates m_scrollBar and scrolls its bottommost port-added rows cleanly
    /// into the visible viewport across Interface, Battle, Community, Graphics and Sound; Combat and Community, at the
    /// client's row pitch, have the scrollbar only when they overflow.</summary>
    [Test]
    [GameData]
    public void EnhancedTabsEnableScrollbarAndScrollToBottomSection()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var option = h.Get(h.Entity, "m_option");
        var category = h.Get(h.Entity, "m_category");
        void Select(int opt, int cat = 0)
        {
            h.Set(option, "selectedIndex", opt);
            h.Invoke(h.Entity, "onOption", (object)null);
            if (cat > 0)
            {
                h.Set(category, "selectedIndex", cat);
                h.Invoke(h.Entity, "onCategory", (object)null);
            }
            for (int i = 0; i < 5; i++) h.Player.Tick();
        }
        var sb = h.Get(h.Entity, "m_scrollBar");

        // Interface (Game -> cat 1): scrolls to its last row (Cursor size) at the bottom
        Select(0, 1);
        var ifaceTab = h.Invoke(h.Entity, "getTabComponent", 2);
        Assert.That(Rt.ToNumber(h.Get(ifaceTab, "height")), Is.GreaterThan(524), "Interface tab exceeds 524px");
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.True, "m_scrollBar enabled on Interface");
        h.Set(sb, "position", 10000.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        double ifaceTabY = Rt.ToNumber(h.Get(ifaceTab, "y"));
        var lastRow = h.Invoke(h.Entity, "getTabChild", "m_cursorSize", -1);
        Assert.That(lastRow, Is.Not.Null, "m_cursorSize, Interface's last row");
        Assert.That(ifaceTabY + Rt.ToNumber(h.Get(lastRow, "y")), Is.InRange(0, 505), "scrolling brings the last Interface row into view");
        Assert.That(h.Invoke(h.Entity, "getTabChild", "m_windowAnimation", -1), Is.Null, "the window rows moved to Windows");

        // Windows (Game -> cat 7): the dropdown right of its label
        Select(0, 7);
        int windowsAt = host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.Windows));
        Assert.That(host.Dialog.Tab, Is.EqualTo(windowsAt));
        var motionDd = h.Invoke(h.Entity, "getTabChild", "m_windowAnimation", -1);
        var motionLabel = h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.LabelName("m_windowAnimation"), -1);
        Assert.That(Rt.ToNumber(h.Get(motionDd, "x")),
            Is.GreaterThanOrEqualTo(Rt.ToNumber(h.Get(motionLabel, "x")) + Rt.ToNumber(h.Get(motionLabel, "textWidth"))),
            "choice dropdown sits to the right of its left label");


        // Battle (Game -> cat 3): scrolls to Damage text (m_damageTextScale) and saves
        Select(0, 3);
        var battleTab = h.Invoke(h.Entity, "getTabComponent", 4);
        Assert.That(Rt.ToNumber(h.Get(battleTab, "height")), Is.GreaterThan(524), "Battle tab exceeds 524px");
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.True, "m_scrollBar enabled on Battle");
        h.Set(sb, "position", 10000.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        double battleTabY = Rt.ToNumber(h.Get(battleTab, "y"));
        var scaleDd = h.Invoke(h.Entity, "getTabChild", "m_damageTextScale", -1);
        Assert.That(battleTabY + Rt.ToNumber(h.Get(scaleDd, "y")), Is.InRange(0, 505), "scrolling brings m_damageTextScale into view");
        Assert.That(h.Invoke(h.Entity, "getTabChild", "m_colourBlind", -1), Is.Null, "colour_blind moved to Accessibility");
        host.Movie.SetSelectedIndex("m_damageTextScale", 2);
        host.Movie.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(host.Dialog.ExtrasOf(OwnOptionTab.Battle).ChoiceValue("damage_text_scale"), Is.EqualTo(2));
        Assert.That(h.Invoke(h.Entity, "getTabChild", "m_bossHpFormat", -1), Is.Null, "boss HP format moved to Combat");
        Assert.That(host.Movie.GetSelectedIndex("m_damageNumberFormat"), Is.EqualTo(0));
        Assert.That(host.Movie.IsSelected("m_damageNumberSpread"), Is.False);

        // Combat (Game -> cat 6): scrolls to its last rows; boss HP format defaults to its first entry
        Select(0, 6);
        int combatAt = host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.Combat));
        Assert.That(host.Dialog.Tab, Is.EqualTo(combatAt));
        var combatTab = h.Invoke(h.Entity, "getTabComponent", combatAt);
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.EqualTo(Rt.ToNumber(h.Get(combatTab, "height")) > 524),
            "m_scrollBar on Combat exactly when the page is taller than the pane");
        Assert.That(host.Movie.GetSelectedIndex("m_bossHpFormat"), Is.EqualTo(0));

        // Community (Game -> cat 4): scrolls to Trade summary at the bottom
        Select(0, 4);
        var commTab = h.Invoke(h.Entity, "getTabComponent", 5);
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.EqualTo(Rt.ToNumber(h.Get(commTab, "height")) > 524),
            "m_scrollBar on Community exactly when the page is taller than the pane");
        h.Set(sb, "position", 10000.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        double commTabY = Rt.ToNumber(h.Get(commTab, "y"));
        var trade = h.Invoke(h.Entity, "getTabChild", "m_tradeSummary", -1);
        Assert.That(trade, Is.Not.Null, "m_tradeSummary present on Community");
        Assert.That(commTabY + Rt.ToNumber(h.Get(trade, "y")), Is.InRange(0, 505), "scrolling brings m_tradeSummary into view");


        // Sound (option 2): its own rows (no notes on this client-style tab) scroll into view; the output and headphone
        // rows moved to Sound's Output entry
        Select(2);
        var soundTab = h.Invoke(h.Entity, "getTabComponent", host.Dialog.MovieIndex(7));
        h.Set(sb, "position", 10000.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        double soundTabY = Rt.ToNumber(h.Get(soundTab, "y"));
        foreach (var ctrl in new[] { "m_nightMode", "m_masterLimiter", "m_softVolumeSteps", "m_musicShortPause", "m_bgVolume" })
        {
            var row = h.Invoke(h.Entity, "getTabChild", ctrl, -1);
            Assert.That(Rt.IsNullish(row), Is.False, $"{ctrl} present on Sound");
            Assert.That(soundTabY + Rt.ToNumber(h.Get(row, "y")), Is.InRange(0, 510), $"scrolling brings {ctrl} into view");
        }
        Assert.That(Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", "m_headphoneSpatialAudio", -1)), Is.True, "headphones not on Sound");

        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The first child of an options page whose centre lies in the dialog's visible page area at scroll position 0.</summary>
    static AsDisplayObject FirstRowInView(UiHost h, AsDisplayObject tab)
    {
        for (int i = 0; i < Rt.ToInt32(h.Get(tab, "numChildren")); i++)
        {
            if (h.Invoke(tab, "getChildAt", i) is not AsDisplayObject c) continue;
            var b = c.GetBounds(null);
            if (b.W > 20 && b.H > 10 && b.Y + b.H * 0.5 is > 200 and < 450) return c;
        }
        Assert.Fail("no row in view");
        return null;
    }

    /// <summary>GameOptionTab.handleScroll moves the page by one scroll bar position (10 px) per notch, a third of a row.
    /// A notch over a page row, a slider or the page's empty space moves it about 3 rows (UiScrollPolicy.OptionsPageSteps
    /// positions) at the default Classic scroll speed; the bar's position stays in step with the page (riyukuro/MS2Godot#243).</summary>
    [Test]
    [GameData]
    public void WheelOverAnOptionsPageMovesAboutThreeRows()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var sb = h.Get(h.Entity, "m_scrollBar");
        var tabs = MapTabs(h, host);
        void Select(int movieTab) { var (o, c) = tabs[movieTab]; SelectAt(h, o, c); }
        void Hover(object control)
        {
            var b = ((AsDisplayObject)control).GetBounds(null);
            h.Player.MouseMove(b.X + b.W * 0.5, b.Y + b.H * 0.5);
        }

        // Graphics page (the longest client page), over a row: Classic (1 line) speed, 5 notches
        int graphicsAt = host.Dialog.MovieIndex(6), soundAt = host.Dialog.MovieIndex(7);
        Select(graphicsAt);
        var tab = (AsDisplayObject)h.Invoke(h.Entity, "getTabComponent", graphicsAt);
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.True, "m_scrollBar enabled on Graphics");
        h.Set(sb, "position", 0.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Hover(FirstRowInView(h, tab));
        double y0 = Rt.ToNumber(h.Get(tab, "y"));
        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(UiScrollPolicy.OptionsPageSteps));
        double perNotch = y0 - Rt.ToNumber(h.Get(tab, "y"));
        Assert.That(perNotch, Is.EqualTo(10.0 * UiScrollPolicy.OptionsPageSteps).Within(0.01), "one notch = about 3 rows of the page");
        Assert.That(Rt.ToNumber(h.Get(sb, "position")), Is.EqualTo(UiScrollPolicy.OptionsPageSteps).Within(0.01), "bar follows the page");
        for (int i = 0; i < 3; i++) UiScrollPolicy.DispatchWheel(h.Player, -1, 1);
        Assert.That(y0 - Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(4 * 10.0 * UiScrollPolicy.OptionsPageSteps).Within(0.01), "4 notches");
        UiScrollPolicy.DispatchWheel(h.Player, 1, 1);
        Assert.That(y0 - Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(3 * 10.0 * UiScrollPolicy.OptionsPageSteps).Within(0.01), "wheel up goes back");

        // the chosen speed counts in page rows (3 positions), never below the 3-row step: Classic, 2 and 3 lines give 9, 5 lines 15
        // the movie's setupScrollBar: setScrollProperties(l1, 0, l1) with l1 = (height - 500) / 10
        double max = (Rt.ToNumber(h.Get(tab, "height")) - 500) / 10;
        Assert.That(max, Is.GreaterThan(2 * 15), "Graphics scrolls far enough for a 5-line notch");
        foreach (int speed in UiScrollOptions.Steps)
        {
            int expect = Math.Max(UiScrollPolicy.OptionsPageSteps, UiScrollPolicy.OptionsRowPositions * speed);
            Assert.That(UiScrollPolicy.OptionsPageNotchSteps(speed), Is.EqualTo(expect), $"speed {speed}");
            h.Set(sb, "position", 0.0);
            for (int i = 0; i < 3; i++) h.Player.Tick();
            Hover(FirstRowInView(h, tab));
            Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, speed), Is.EqualTo(expect), $"speed {speed}");
            Assert.That(Rt.ToNumber(h.Get(sb, "position")), Is.EqualTo(expect).Within(0.01), $"speed {speed}: bar position");
            Assert.That(Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(y0 - 10.0 * expect).Within(0.01), $"speed {speed}: page");
        }
        Assert.That(UiScrollPolicy.OptionsPageNotchSteps(5), Is.GreaterThan(UiScrollPolicy.OptionsPageNotchSteps(1)), "5 lines moves further than Classic");

        // both ends clamp: no overshoot past the last row (the bar stops at its maximum, the page at -10 * maximum), none above the first
        h.Set(sb, "position", max - 2);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Hover(FirstRowInView(h, tab));
        UiScrollPolicy.DispatchWheel(h.Player, -1, 1);
        UiScrollPolicy.DispatchWheel(h.Player, -1, 5);
        Assert.That(Rt.ToNumber(h.Get(sb, "position")), Is.EqualTo(max).Within(0.01), "bar stops at its maximum");
        Assert.That(Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(y0 - 10.0 * max).Within(0.01), "page stops at the last row");
        for (int i = 0; i < (int)(max / UiScrollPolicy.OptionsPageSteps) + 2; i++) UiScrollPolicy.DispatchWheel(h.Player, 1, 1);
        Assert.That(Rt.ToNumber(h.Get(sb, "position")), Is.EqualTo(0).Within(0.01), "bar stops at the top");
        Assert.That(Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(y0).Within(0.01), "page stops at the first row");

        // Sound page, over a slider: the page scrolls (the options movie gives sliders no wheel handler), the value stays
        Select(soundAt);
        var soundTab = (AsDisplayObject)h.Invoke(h.Entity, "getTabComponent", soundAt);
        h.Set(sb, "position", 0.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var slider = h.Invoke(h.Entity, "getTabChild", "m_mainSoundStep", -1);
        Assert.That(((AsDisplayObject)slider).GetBounds(null).Y, Is.InRange(0, 700), "the slider is in view at the top of the page");
        double sliderValue = Rt.ToNumber(h.Get(slider, "value"));
        Hover(slider);
        double s0 = Rt.ToNumber(h.Get(soundTab, "y"));
        UiScrollPolicy.DispatchWheel(h.Player, -1, 1);
        Assert.That(s0 - Rt.ToNumber(h.Get(soundTab, "y")), Is.EqualTo(10.0 * UiScrollPolicy.OptionsPageSteps).Within(0.01), "page scrolls over a slider");
        Assert.That(Rt.ToNumber(h.Get(slider, "value")), Is.EqualTo(sliderValue), "the wheel does not change the slider");

        // the page's empty space between rows hits the dialog panel, not a row: same step (a live wheel over a gap moved only 10 px)
        Select(2);   // Interface
        var iface = (AsDisplayObject)h.Invoke(h.Entity, "getTabComponent", 2);
        h.Set(sb, "position", 0.0);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        int gaps = 0;
        for (double y = 200; y < 540; y += 2)
            for (double x = 520; x < 850; x += 6)
            {
                h.Player.MouseMove(x, y);
                var target = h.Player.MouseTarget(x, y);
                bool onRow = false;
                for (var c = target; c != null; c = c.Parent) if (c == iface) onRow = true;
                if (onRow) continue;
                gaps++;
                Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(UiScrollPolicy.OptionsPageSteps), $"gap at {x},{y}");
            }
        Assert.That(gaps, Is.GreaterThan(0), "the page has empty space between its rows");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The options page step stays off the controls that take the wheel themselves: the Controls key list (and its
    /// own scroll bar) and an open dropdown list keep the client's step (and the chosen speed), the page stays put under a
    /// list; a closed dropdown, like a row, moves the page, and so does the dialog's own scroll bar beside the page. Our own
    /// pages match like the client's (riyukuro/MS2Godot#243).</summary>
    [Test]
    [GameData]
    public void WheelOverOptionsControlsKeepsTheirStep()
    {
        // Controls, keyboard keys: the list scrolls one row per notch, the page does not move
        {
            var (h, _) = Load(8);
            var tab = (AsDisplayObject)h.Invoke(h.Entity, "getTabComponent", 8);
            var list = (AsDisplayObject)h.Invoke(h.Entity, "getTabChild", "m_keyList", 8);
            Assert.That(list, Is.Not.Null, "m_keyList");
            var b = list.GetBounds(null);
            h.Player.MouseMove(b.X + b.W * 0.5, b.Y + b.H * 0.5);
            Assert.That(UiScrollPolicy.IsOptionsPageTarget(h.Player.MouseTarget(h.Player.MouseX, h.Player.MouseY)), Is.False, "the key list is not the page");
            double y = Rt.ToNumber(h.Get(tab, "y"));
            double p = Rt.ToNumber(h.Get(list, "scrollPosition"));
            Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(1), "Classic: one step");
            Assert.That(Rt.ToNumber(h.Get(list, "scrollPosition")), Is.EqualTo(p + 1), "the list scrolls one row");
            Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 3), Is.EqualTo(3), "3 lines: the list takes the chosen speed");
            Assert.That(Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(y), "the page stays put");
            // the movie hands the dialog's own scroll bar to the key list: over it the wheel scrolls the list by the
            // list's step, not the page step
            var listBar = h.Get(list, "scrollBar") as AsDisplayObject;
            Assert.That(listBar, Is.SameAs(h.Get(h.Entity, "m_scrollBar")), "the key list drives the dialog's scroll bar");
            for (int i = 0; i < 5; i++) h.Player.Tick();   // the bar catches up with the list's scroll position on redraw
            var barBox = listBar.GetBounds(null);
            h.Player.MouseMove(barBox.X + barBox.W * 0.5, barBox.Y + barBox.H * 0.5);
            Assert.That(UiScrollPolicy.IsOptionsPageTarget(h.Player.MouseTarget(h.Player.MouseX, h.Player.MouseY)), Is.False, "the bar of the key list is not the page");
            p = Rt.ToNumber(h.Get(list, "scrollPosition"));
            Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(1), "the bar of the key list: one step");
            Assert.That(Rt.ToNumber(h.Get(list, "scrollPosition")), Is.EqualTo(p + 1), "the bar scrolls the list one row");
            Assert.That(Rt.ToNumber(h.Get(tab, "y")), Is.EqualTo(y), "the page stays put under the bar of the key list");
            Assert.That(h.RT.Errors, Is.Empty);
        }

        var store = new Store();
        var (h2, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var sb = h2.Get(h2.Entity, "m_scrollBar");
        void Tick() { for (int i = 0; i < 5; i++) h2.Player.Tick(); }
        var tabs = MapTabs(h2, host);
        void Select(int movieTab) { var (o, c) = tabs[movieTab]; SelectAt(h2, o, c); }
        void Hover(object control)
        {
            var b = ((AsDisplayObject)control).GetBounds(null);
            h2.Player.MouseMove(b.X + b.W * 0.5, b.Y + b.H * 0.5);
        }
        double Y(AsDisplayObject tab) => Rt.ToNumber(h2.Get(tab, "y"));
        double Pos() => Rt.ToNumber(h2.Get(sb, "position"));
        double MaxPos(AsDisplayObject tab) => (Rt.ToNumber(h2.Get(tab, "height")) - 500) / 10;   // setupScrollBar

        // Graphics: a notch over the dialog's own scroll bar moves the page what a notch over the page moves, at each
        // speed, and the page follows the bar
        int graphicsAt = host.Dialog.MovieIndex(6);
        Select(graphicsAt);
        var gfx = (AsDisplayObject)h2.Invoke(h2.Entity, "getTabComponent", graphicsAt);
        h2.Set(sb, "position", 0.0);
        Tick();
        double y0 = Y(gfx);
        Hover(sb);
        Assert.That(UiScrollPolicy.IsOptionsPageTarget(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY)), Is.True,
            "the dialog's scroll bar counts as the page");
        double pos = 0;
        foreach (int speed in new[] { 1, 5 })
        {
            int want = UiScrollPolicy.OptionsPageNotchSteps(speed);
            Assert.That(MaxPos(gfx), Is.GreaterThanOrEqualTo(pos + want), "Graphics is long enough for the step");
            Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, -1, speed), Is.EqualTo(want), $"speed {speed}: the page step over the bar");
            pos += want;
            Assert.That(Pos(), Is.EqualTo(pos), $"speed {speed}: the bar moved by the page step");
            Assert.That(Y(gfx), Is.EqualTo(y0 - 10.0 * pos).Within(0.01), "the page follows the bar");
        }
        Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, 1, 5), Is.EqualTo(UiScrollPolicy.OptionsPageNotchSteps(5)), "and back up");
        Assert.That(Pos(), Is.EqualTo(UiScrollPolicy.OptionsPageNotchSteps(1)), "the bar moved back up by the page step");

        // a closed dropdown moves the page like a row; its open list keeps the client's step and the page stays put
        var dd = (AsDisplayObject)h2.Invoke(h2.Entity, "getTabChild", "m_resolution", -1);
        Assert.That(dd, Is.Not.Null, "m_resolution");
        h2.Set(sb, "position", 0.0);
        Tick();
        double ddY = dd.GetBounds(null).Y;
        if (ddY > 400)
        {
            h2.Set(sb, "position", Math.Min(MaxPos(gfx), Math.Ceiling((ddY - 300) / 10)));
            Tick();
        }
        double atDd = Pos();
        var ddb = dd.GetBounds(null);   // the bounds take in the list parked below the rows: hover the closed box at the top
        h2.Player.MouseMove(ddb.X + ddb.W * 0.5, ddb.Y + 8);
        Assert.That(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY), Is.Not.Null, "over the closed dropdown");
        double yDd = Y(gfx);
        Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, -1, 1), Is.EqualTo(UiScrollPolicy.OptionsPageSteps), "closed dropdown: page step");
        Assert.That(Y(gfx), Is.LessThan(yDd), "the page moved");
        h2.Set(sb, "position", atDd);
        Tick();
        h2.Invoke(dd, "open");
        for (int i = 0; i < 3; i++) h2.Player.Tick();
        var dummy = h2.Get(h2.Get(dd, "m_dropdownAni"), "m_dummy");
        Assert.That(Rt.ToInt32(h2.Get(dummy, "numChildren")), Is.GreaterThanOrEqualTo(1), "the dropdown opened its list");
        var openList = (AsDisplayObject)h2.Invoke(dummy, "getChildAt", 0);
        Hover(openList);
        Assert.That(UiScrollPolicy.IsOptionsPageTarget(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY)), Is.False, "the open list is not the page");
        double yOpen = Y(gfx);
        Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, -1, 1), Is.EqualTo(1), "open dropdown list: one step");
        Assert.That(Y(gfx), Is.EqualTo(yOpen), "the page stays put under the open list");

        // the page moves under the pointer: once the open list slides under it the rest of the notch stops, so the list never
        // takes the page's step
        var lb = openList.GetBounds(null);
        h2.Player.MouseMove(lb.X + lb.W * 0.5, lb.Y - 25);
        Assert.That(UiScrollPolicy.IsOptionsPageTarget(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY)), Is.True, "just above the open list is the page");
        double yAbove = Y(gfx), posAbove = Pos();
        Assert.That(posAbove + UiScrollPolicy.OptionsPageSteps, Is.LessThanOrEqualTo(MaxPos(gfx)), "room for a full notch");
        int sent = UiScrollPolicy.DispatchWheel(h2.Player, -1, 1);
        TestContext.WriteLine($"notch stopped after {sent} steps over the open list");
        Assert.That(sent, Is.InRange(1, UiScrollPolicy.OptionsPageSteps - 1), "the notch stops when the list comes under the pointer");
        Assert.That(yAbove - Y(gfx), Is.EqualTo(10.0 * sent).Within(0.01), "the page moved only the steps sent before the list");
        Assert.That(UiScrollPolicy.IsOptionsPageTarget(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY)), Is.False, "the list is under the pointer now");
        h2.Invoke(dd, "close");
        Tick();

        // our own pages (a page list entry and two side-list entries): the page under a row is matched and takes the page step
        foreach (var opt in new[] { OwnOptionTab.Accessibility, OwnOptionTab.Combat, OwnOptionTab.Lighting })
        {
            Select(host.Dialog.MovieIndexOf(host.Dialog.PageOf(opt)));
            var tab = (AsDisplayObject)h2.Invoke(h2.Entity, "getTabComponent", host.Dialog.Tab);
            Assert.That(tab, Is.Not.Null, $"own page {opt}");
            h2.Set(sb, "position", 0.0);
            Tick();
            Hover(FirstRowInView(h2, tab));
            Assert.That(UiScrollPolicy.IsOptionsPageTarget(h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY)), Is.True, $"own page {opt}: matched");
            double y = Y(tab);
            bool scrolls = Rt.ToBoolean(h2.Get(sb, "enabled"));
            Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, -1, 1), Is.EqualTo(UiScrollPolicy.OptionsPageSteps), $"own page {opt}");
            TestContext.WriteLine($"own page {opt} (tab {host.Dialog.Tab}): height {Rt.ToNumber(h2.Get(tab, "height")):F0}, scroll bar {scrolls}, moved {y - Y(tab)}");
            // a page shorter than one notch past the view stops at its last row
            double step = 10.0 * Math.Min(UiScrollPolicy.OptionsPageSteps, MaxPos(tab));
            if (scrolls) Assert.That(y - Y(tab), Is.EqualTo(step).Within(0.01), $"own page {opt}: 3 rows, or to its last row");
            else Assert.That(Y(tab), Is.EqualTo(y), $"own page {opt}: a page that fits does not move");
            if (!scrolls) continue;
            // the dialog's scroll bar beside our own page takes the page step as well
            h2.Set(sb, "position", 0.0);
            Tick();
            y = Y(tab);
            Hover(sb);
            Assert.That(UiScrollPolicy.DispatchWheel(h2.Player, -1, 1), Is.EqualTo(UiScrollPolicy.OptionsPageSteps), $"own page {opt}: the bar");
            Assert.That(y - Y(tab), Is.EqualTo(step).Within(0.01), $"own page {opt}: the bar moves 3 rows, or to its last row");
        }

        // the page match runs on every notch and step: no allocation
        var row = h2.Player.MouseTarget(h2.Player.MouseX, h2.Player.MouseY);
        for (int i = 0; i < 64; i++) UiScrollPolicy.IsOptionsPageTarget(row);
        Assert.That(Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 200; i++) UiScrollPolicy.IsOptionsPageTarget(row); }), Is.EqualTo(0));
        Assert.That(h2.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void CombatPageRowsCarryTooltipsAndNoNotes()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        SelectAt(h, 0, 6);   // Game -> Combat
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.Combat))));

        var battle = host.Dialog.ExtrasOf(OwnOptionTab.Combat);

        foreach (var ctrl in new[] { "m_quickslotUnusableCues", "m_inactiveBarCooldowns", "m_cooldownReadyAlert" })
        {
            Assert.That(Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(ctrl), -1)), Is.True,
                ctrl + " has no note: its text is the tooltip");
            Assert.That(battle.Rows.First(r => r.Name == ctrl).Tip, Is.Not.Empty, ctrl + " tooltip");
        }
        Assert.That(battle.Has(CombatOptions.QuickslotUnusableCuesKey), Is.True);
        Assert.That(battle.Has(CombatOptions.InactiveBarCooldownsKey), Is.True);
        Assert.That(battle.Has(CombatOptions.CooldownReadyAlertKey), Is.True);
    }

    /// <summary>At login and character select the options open on the Graphics page with its rows on screen, before any
    /// click: the movie's setLobbyTab keeps the first category of the list selected.</summary>
    [TestCase(0x6200009, true)]
    [TestCase(0x620000d, true)]
    [TestCase(0x6200085, true)]
    [TestCase(0x6200009, false)]
    [GameData]
    public void TheLobbyOpensOnTheGraphicsPage(int scene, bool ownPages)
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => { if (ownPages) x.Dialog.AddOwnPages(store); }, scene: scene);
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndex(6)));
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Entity, "m_option"), "selectedIndex")), Is.EqualTo(1), "the Graphics list");
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Entity, "m_category"), "selectedIndex")), Is.EqualTo(0), "its first entry");
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Entity, "m_container"), "numChildren")), Is.EqualTo(1), "a page is on screen");
        Assert.That(host.Dialog.PageOf(OwnOptionTab.Graphics).Active, Is.True, "the page is filled");
        Assert.That(h.Invoke(h.Entity, "getTabChild", "m_exportSettings", -1), ownPages ? Is.Not.Null : Is.Null, "the settings backup rows");
    }

    /// <summary>At login and character select (simple mode) the movie's setLobbyTab keeps only the client's buttons 1, 2
    /// and 4 usable; our Accessibility page (text size, vision aids) stays usable and opens its tab, and the Graphics
    /// list keeps our entries.</summary>
    [TestCase(0x6200009)]
    [TestCase(0x620000d)]
    [GameData]
    public void OwnPagesUsableInSimpleMode(int scene)
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store), scene: scene);
        Assert.That(host.Dialog.Simple, Is.True);
        var page = (OwnOptionPage)host.Dialog.PageOf(OwnOptionTab.Accessibility);
        var option = h.Get(h.Entity, "m_option");
        bool Enabled(int i) => Rt.ToBoolean(h.Get(h.Invoke(option, "getButtonAt", i), "enabled"));
        Assert.That(Enabled(5), Is.True, "ours stays usable");
        Assert.That(Enabled(1) && Enabled(2) && Enabled(4), Is.True, "the client's lobby buttons");
        Assert.That(Enabled(0), Is.False, "the client's own rule still greys the rest");
        Assert.That(Enabled(3), Is.False);
        SelectAt(h, 5, -1);
        int index = host.Dialog.MovieIndexOf(page);
        Assert.That(host.Dialog.Tab, Is.EqualTo(index));
        Assert.That(host.Movie.OwnTabAt(index), Is.Not.Null, "built on open");
        Assert.That(page.Active, Is.True);
        Assert.That(h.Invoke(h.Entity, "getTabChild", "m_exportSettings", -1), Is.Null, "lobby: no settings backup on Accessibility");

        var lighting = host.Dialog.PageOf(OwnOptionTab.Lighting);
        var map = MapTabs(h, host);
        Assert.That(map.ContainsKey(host.Dialog.MovieIndexOf(lighting)), Is.True, "lobby: the Graphics list keeps Lighting");

        // Lobby Simple Mode exposes Settings Export/Import in their own section on Graphics without enabling Apply.
        SelectAt(h, 1, 0);   // the list keeps the last entry MapTabs opened, so pick Graphics itself
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndex(6)), "Graphics");

        Assert.That(host.Dialog.ExtrasOf(OwnOptionTab.Graphics).Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_exportSettings"),
            Is.True, "lobby: Graphics has the settings backup rows");
        var apply = h.Get(h.Entity, "m_apply");
        h.Set(apply, "enabled", false);
        var expBtn = h.Invoke(h.Entity, "getTabChild", "m_exportSettings", -1) as AsDisplayObject;
        var impBtn = h.Invoke(h.Entity, "getTabChild", "m_importSettings", -1) as AsDisplayObject;
        Assert.That(expBtn, Is.Not.Null, "lobby: m_exportSettings present on Graphics");
        Assert.That(impBtn, Is.Not.Null, "lobby: m_importSettings present on Graphics");
        var evCls = h.RT.GetClass("flash.events.Event");
        h.Invoke(expBtn, "dispatchEvent", h.RT.Construct(evCls, new object[] { "buttonClick", false, false }));
        h.Invoke(impBtn, "dispatchEvent", h.RT.Construct(evCls, new object[] { "buttonClick", false, false }));
        Assert.That(store.Actions, Is.EqualTo(new[] { "export_settings", "import_settings" }));
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.False, "lobby backup buttons do not enable Apply");
        Assert.That(host.Dialog.ExtrasOf(OwnOptionTab.Interface).Has("export_settings"), Is.False, "lobby: Interface does not duplicate export_settings");
    }

    /// <summary>Dropdown m_dropdownAni clips on enhanced tabs (especially Interface, which runs alignmentFeatureControl
    /// after OnTabInit) are parked past the appended rows rather than at y=0, keeping native controls at delta 0 while
    /// still opening dropdown menus normally.</summary>
    [Test]
    [GameData]
    public void InterfaceDropdownAniParkedPastRowsAndNativeRowsStayAtNativeY()
    {
        var (hBase, _) = Load(0);
        var catBase = hBase.Get(hBase.Entity, "m_category");
        hBase.Set(catBase, "selectedIndex", 1);
        hBase.Invoke(hBase.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) hBase.Player.Tick();
        double baseCloseY = Rt.ToNumber(hBase.Invoke(hBase.Entity, "getTabChild", "m_closeDialogAll", -1) is { } bc ? hBase.Get(bc, "y") : null);
        double baseResetY = Rt.ToNumber(hBase.Invoke(hBase.Entity, "getTabChild", "m_resetUILayout", -1) is { } br ? hBase.Get(br, "y") : null);

        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var cat = h.Get(h.Entity, "m_category");
        h.Set(cat, "selectedIndex", 1);   // Game -> Interface
        h.Invoke(h.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var closeBox = h.Invoke(h.Entity, "getTabChild", "m_closeDialogAll", -1);
        var resetBtn = h.Invoke(h.Entity, "getTabChild", "m_resetUILayout", -1);
        Assert.That(Rt.ToNumber(h.Get(closeBox, "y")), Is.EqualTo(baseCloseY), "m_closeDialogAll stays at native y=14 (delta 0)");
        Assert.That(Rt.ToNumber(h.Get(resetBtn, "y")), Is.EqualTo(baseResetY), "m_resetUILayout stays at native y (delta 0)");

        void Parked(string ddName, string page)
        {
            var dd = h.Invoke(h.Entity, "getTabChild", ddName, -1);
            Assert.That(dd, Is.Not.Null, $"{ddName} exists on {page}");
            var ddAni = h.Get(dd, "m_dropdownAni");
            Assert.That(ddAni, Is.Not.Null, $"{ddName} has m_dropdownAni");
            double aniY = Rt.ToNumber(h.Get(ddAni, "y"));
            double ddY = Rt.ToNumber(h.Get(dd, "y"));
            Assert.That(aniY, Is.GreaterThan(ddY), $"{ddName}.m_dropdownAni parked below rows (not at y=0)");
        }
        Parked("m_hudMaxAspect", "Interface");
        Parked("m_cursorSize", "Interface");
        SelectAt(h, 0, 7);   // Game -> Windows
        foreach (var ddName in new[] { "m_tooltipDelay", "m_windowAnimation", "m_uiScrollSpeed" }) Parked(ddName, "Windows");

        // Opening a dropdown still repositions and shows its popup list cleanly.

        var motionDd = h.Invoke(h.Entity, "getTabChild", "m_windowAnimation", -1);
        h.Invoke(motionDd, "open");
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var openAni = h.Get(motionDd, "m_dropdownAni");
        var dummy = h.Get(openAni, "m_dummy");
        Assert.That(Rt.ToInt32(h.Get(dummy, "numChildren")), Is.EqualTo(1), "dropdown opens its popup list after parking");
    }

    /// <summary>Our Accessibility page is one more page list entry and Lighting an entry in the Graphics list: the client's
    /// tabs keep their indices, each of ours builds on open with its own rows, and the dropdowns of the Accessibility page
    /// open.</summary>
    [Test]
    [GameData]
    public void AccessibilityEntryAndLightingListEntryBuildTheirOwnRows()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var c = host.Movie;
        var acc = (OwnOptionPage)host.Dialog.PageOf(OwnOptionTab.Accessibility);
        var exp = (OwnOptionPage)host.Dialog.PageOf(OwnOptionTab.Lighting);
        int accIndex = host.Dialog.MovieIndexOf(acc), expIndex = host.Dialog.MovieIndexOf(exp);
        var option = h.Get(h.Entity, "m_option");
        Assert.That(Rt.ToInt32(h.Get(h.Get(option, "dataProvider"), "length")), Is.EqualTo(6), "one more entry");
        Assert.That(Rt.ToString(h.Get(h.Invoke(option, "getButtonAt", 5), "label")), Is.EqualTo("Accessibility"));
        var last = h.Invoke(option, "getButtonAt", 5);
        Assert.That(Rt.ToNumber(h.Get(last, "x")) + Rt.ToNumber(h.Get(last, "width")), Is.LessThanOrEqualTo(Rt.ToNumber(h.Get(option, "width"))),
            "every button fits the bar (the wider GMS2 buttons are narrowed)");
        Assert.That(host.Dialog.GetPageByIndex(accIndex), Is.SameAs(acc));
        Assert.That(host.Dialog.GetPageByIndex(expIndex), Is.SameAs(exp));
        var map = MapTabs(h, host);
        void Select(int o) { if (o == 5) SelectAt(h, 5, -1); else SelectAt(h, map[expIndex].Opt, map[expIndex].Cat); }
        object Child(string name) => h.Invoke(h.Entity, "getTabChild", name, -1);

        Select(5);
        Assert.That(host.Dialog.Tab, Is.EqualTo(accIndex));
        Assert.That(acc.Active, Is.True);
        Assert.That(c.OwnTabAt(accIndex), Is.Not.Null, "built on open");
        foreach (var name in new[] { "m_readableFont", "m_tts", "m_ttsNotices", "m_ttsChat", "m_reduceFlashing" })
            Assert.That(Child(name), Is.Not.Null, name);
        foreach (var ddName in new[] { "m_textSize", "m_ttsVoice", "m_ttsRate", "m_colourBlind" })
        {
            var dd = Child(ddName);
            Assert.That(dd, Is.Not.Null, ddName);
            Assert.That(Rt.ToNumber(h.Get(h.Get(dd, "m_dropdownAni"), "y")), Is.GreaterThan(Rt.ToNumber(h.Get(dd, "y"))), $"{ddName} list parked below the rows");
        }
        var textSizeLabel = Child(ExperimentalOptionPage.LabelName("m_textSize"));
        Assert.That(Rt.ToNumber(h.Get(Child("m_textSize"), "x")),
            Is.GreaterThanOrEqualTo(Rt.ToNumber(h.Get(textSizeLabel, "x")) + Rt.ToNumber(h.Get(textSizeLabel, "textWidth"))),
            "choice dropdown sits to the right of its left label");
        Assert.That(Child("m_pathTracing"), Is.Null, "Lighting rows stay on Lighting");
        var textSizeDd = Child("m_textSize");
        h.Invoke(textSizeDd, "open");
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Get(textSizeDd, "m_dropdownAni"), "m_dummy"), "numChildren")), Is.EqualTo(1), "the text size list opens");

        Select(-1);
        Assert.That(host.Dialog.Tab, Is.EqualTo(expIndex));
        Assert.That(exp.Active, Is.True);
        Assert.That(Child("m_pathTracing"), Is.Not.Null);
        Assert.That(Child("m_textSize"), Is.Null, "Accessibility rows stay on Accessibility");

        Select(5);
        Assert.That(host.Dialog.Tab, Is.EqualTo(accIndex));
        Assert.That(Child("m_textSize"), Is.Not.Null, "reopening keeps the built page");
        Assert.That(h.RT.Errors, Is.Empty, "opening our pages must produce no AS3 runtime errors");
    }

    /// <summary>The search input is the same size as the search results dropdown beside it, both on one line centred on
    /// Apply, and shows the client's own search placeholder at its left edge, at both window sizes.</summary>
    [TestCase(1282, 722)]
    [TestCase(1920, 1080)]
    [GameData]
    public void SearchInputMatchesTheResultsDropdown(int stageW, int stageH)
    {
        var store = new Store();
        var (h, _) = Load(0, stageW, stageH, setup: x => x.Dialog.AddOwnPages(store));
        for (int i = 0; i < 5; i++) h.Player.Tick();
        double N(object o, string p) => Rt.ToNumber(h.Get(o, p));
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var dd = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
        var apply = h.Get(h.Entity, "m_apply");
        Assert.That(Rt.IsNullish(input) || Rt.IsNullish(dd) || Rt.IsNullish(apply), Is.False);
        Assert.That(N(dd, "width"), Is.GreaterThan(0));
        Assert.That(N(input, "width"), Is.EqualTo(N(dd, "width")).Within(0.5), "same drawn width");
        Assert.That(N(input, "height"), Is.EqualTo(N(dd, "height")).Within(0.5), "same drawn height");
        Assert.That(N(input, "y"), Is.EqualTo(N(dd, "y")).Within(0.5), "one line");
        double mid = N(apply, "y") + N(apply, "height") / 2;
        Assert.That(N(input, "y") + N(input, "height") / 2, Is.EqualTo(mid).Within(1), "centred on Apply");
        Assert.That(N(input, "x") + N(input, "width"), Is.LessThanOrEqualTo(N(dd, "x")), "the input left of the dropdown");
        Assert.That(Rt.ToString(h.Get(input, "defaultText")), Is.EqualTo(GameOptionController.SearchPlaceholderKey));
        string text = Ms2.Formats.World.GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs))
            .GetValueOrDefault(GameOptionController.SearchPlaceholderKey);
        Assert.That(string.IsNullOrEmpty(text) || text == GameOptionController.SearchPlaceholderKey, Is.False,
            "the data has text for the placeholder key, so the field never shows the key");
        var fmt = h.Invoke(h.Get(input, "textField"), "getTextFormat");
        Assert.That(Rt.ToString(h.Get(fmt, "align")), Is.EqualTo("left"), "the placeholder starts at the left edge");
    }

    /// <summary>The search field has a button inside its right end, as the inventory's search field: the mouse reaches it
    /// there, the typed text ends before it, and a click opens the first hit's page as Enter does (nothing without a hit).</summary>
    [TestCase(1282, 722)]
    [TestCase(1920, 1080)]
    [GameData]
    public void SearchButtonOpensTheFirstHit(int stageW, int stageH)
    {
        var store = new Store();
        var (h, host) = Load(0, stageW, stageH, setup: x => x.Dialog.AddOwnPages(store));
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        double N(object o, string p) => Rt.ToNumber(h.Get(o, p));
        Tick();
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var go = h.Invoke(h.Entity, "getChildByName", "m_optionSearchGo") as AsDisplayObject;
        Assert.That(go, Is.Not.Null, "the search field has its button");
        Assert.That(N(go, "x") + N(go, "width"), Is.EqualTo(N(input, "x") + N(input, "width") - 2).Within(0.5), "at the field's right end, inside its border");
        Assert.That(N(go, "y"), Is.EqualTo(N(input, "y") + 2).Within(0.5));
        Assert.That(N(go, "height"), Is.EqualTo(N(input, "height") - 4).Within(0.5));
        void Type(string text)
        {
            h.Set(input, "text", text);
            h.Invoke(input, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
            Tick(2);
        }
        void Click()
        {
            h.Invoke(go, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click", true }));
            Tick();
        }
        var p = h.Player;
        AsObject Rect(object o) => (AsObject)p.Call((AsObject)o, "getBounds", p.Stage);
        var r = Rect(go);
        bool reached = false;
        for (AsDisplayObject t = p.MouseTarget(N(r, "x") + N(r, "width") / 2, N(r, "y") + N(r, "height") / 2); t != null; t = t.Parent) reached |= t == go;
        Assert.That(reached, Is.True, "the mouse at its centre reaches the button, not the field under it");

        int first = host.Dialog.Tab;
        Click();
        Assert.That(host.Dialog.Tab, Is.EqualTo(first), "nothing searched: the button does nothing");
        Type("readable font");
        var text = Rect(h.Get(input, "textField"));
        Assert.That(N(text, "x") + N(text, "width"), Is.LessThanOrEqualTo(N(r, "x") + 1), "the typed text ends at the button");
        Assert.That(N(text, "x") + N(text, "width"), Is.EqualTo(N(r, "x")).Within(4), "and has all the room up to it");
        Click();
        Assert.That(host.Dialog.GetPageByIndex(host.Dialog.Tab), Is.SameAs(host.Dialog.PageOf(OwnOptionTab.Accessibility)));
        Assert.That(host.Log, Has.None.EqualTo("apply True"), "the button does not enable Apply");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>Typing on in the search reads the client tabs once, at the search's first letter: the rows found stay the
    /// same objects until a tab is opened.</summary>
    [Test]
    [GameData]
    public void TypingOnDoesNotReadTheClientTabsAgain()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        void Type(string text)
        {
            h.Set(input, "text", text);
            h.Invoke(input, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
        }
        Tick();
        int start = host.Movie.ClientRowReads;
        Type("s");
        Assert.That(host.Movie.ClientRowReads, Is.EqualTo(start + 1), "a new search reads the tabs");
        Type("so");
        Type("sou");
        Assert.That(host.Movie.ClientRowReads, Is.EqualTo(start + 1), "typing on does not");
        Assert.That(host.Movie.ShowTab(host.Dialog.MovieIndex(7)), Is.True);
        Tick();
        Type("soun");
        Assert.That(host.Movie.ClientRowReads, Is.EqualTo(start + 2), "a tab opened since is read");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The search bar sits between Defaults and Apply; it lists the matching rows of every page, dims the open
    /// page's other rows and opens a picked row's page. Right-click or Delete on a row resets that row.</summary>
    [Test]
    [GameData]
    public void SearchBarAndRowResets()
    {
        var store = new Store();
        AccessibilityOptionPage acc = null;
        var (h, host) = Load(0, setup: x =>
        {
            x.Dialog.AddOwnPages(store);
            acc = (AccessibilityOptionPage)x.Dialog.PageOf(OwnOptionTab.Accessibility);
        });
        var c = host.Movie;
        var option = h.Get(h.Entity, "m_option");
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        void Select(int o)
        {
            h.Set(option, "selectedIndex", o);
            h.Invoke(h.Entity, "onOption", (object)null);
            Tick();
        }
        object Child(string name) => h.Invoke(h.Entity, "getTabChild", name, -1);
        double N(object o, string p) => Rt.ToNumber(h.Get(o, p));
        var evCls = h.RT.GetClass("flash.events.Event");
        void Type(object input, string text)
        {
            h.Set(input, "text", text);
            h.Invoke(input, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
            Tick(2);
        }

        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var hits = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
        Assert.That(Rt.IsNullish(input) || Rt.IsNullish(hits), Is.False, "the search bar is built with the dialog");
        var reset = h.Child("m_init");
        var apply = h.Child("m_apply");
        Assert.That(N(input, "x"), Is.GreaterThanOrEqualTo(N(reset, "x") + N(reset, "width")), "right of Defaults");
        Assert.That(N(hits, "x") + N(hits, "width"), Is.LessThanOrEqualTo(N(apply, "x")), "left of Apply");
        var dp = h.Get(hits, "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(1), "only the count line before a search");

        Select(5);
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndexOf(acc)));
        Type(input, "readable font");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(2));
        Assert.That(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", 1), "label")), Is.EqualTo("Accessibility: Readable UI font"));
        Assert.That(N(Child("m_readableFont"), "alpha"), Is.EqualTo(1.0));
        Assert.That(N(Child("m_ttsChat"), "alpha"), Is.LessThan(1.0), "a row that does not match is dimmed");
        Assert.That(host.Log, Has.None.EqualTo("apply True"), "searching does not enable Apply");

        // a hit on another page: picking it opens that page; the list goes back to its count line
        Type(input, "frame rate");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.GreaterThan(1));
        Assert.That(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", 1), "label")), Does.StartWith("Graphics: "));
        h.Set(hits, "selectedIndex", 1);
        h.Invoke(hits, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
        Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndex(6)), "the Graphics page opened");

        Assert.That(Rt.ToInt32(h.Get(hits, "selectedIndex")), Is.EqualTo(0));

        // cleared search: nothing dimmed
        Select(5);
        Type(input, "");
        Assert.That(N(Child("m_ttsChat"), "alpha"), Is.EqualTo(1.0));

        // row reset: right-click, then Delete on the focused control
        c.SetSelected("m_readableFont", true);
        host.Log.Clear();
        h.Invoke(Child("m_readableFont"), "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "rightClick", true }));
        Tick(2);
        Assert.That(c.IsSelected("m_readableFont"), Is.False, "right-click put the row back to its default");
        Assert.That(host.Log, Does.Contain("apply True"), "a reset row is a pending change");
        c.SetSelected("m_readableFont", true);
        h.Invoke(Child("m_readableFont"), "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.KeyboardEvent"), new object[] { "keyDown", true, false, 0, 46 }));
        Tick(2);
        Assert.That(c.IsSelected("m_readableFont"), Is.False, "Delete put the row back to its default");

        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The search finds the client tabs' own rows too (a check box under its label, a slider or dropdown under the
    /// heading above it, a radio group under its heading, a control inside a clip): the hit list names them, a pick opens
    /// their page, and the open page's client rows that do not match are dimmed.</summary>
    [Test]
    [GameData]
    public void SearchFindsTheClientRows()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x =>
        {
            x.Features.Add(10);   // the instrument volume clip
            x.Dialog.AddOwnPages(store);
        });
        var names = new Dictionary<string, string>
        {
            ["$s_gameoption_BgTransparency"] = "Transparent <b>backgrounds</b>",
            ["$s_gameoption_instrumentStep_isOffBgm"] = "Mute music while playing",
            ["$s_gameoption_instrumentStep"] = "Instrument volume",
            ["$s_gameoption_giveDamage"] = "Damage dealt shown",
            ["$s_gameoption_cameraFovStep"] = "Field of view",
        };
        h.Player.Translate = k => names.TryGetValue(k, out var v) ? v : null;
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        object Child(string name) => h.Invoke(h.Entity, "getTabChild", name, -1);
        var evCls = h.RT.GetClass("flash.events.Event");
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var hits = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
        var dp = h.Get(hits, "dataProvider");
        void Type(string text)
        {
            h.Set(input, "text", text);
            h.Invoke(input, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
            Tick(2);
        }
        List<string> Labels()
        {
            var l = new List<string>();
            for (int i = 1; i < Rt.ToInt32(h.Get(dp, "length")); i++) l.Add(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", i), "label")));
            return l;
        }
        int cameraTab = 1;
        host.Dialog.Call("OnOpenTab", cameraTab);
        Tick();

        Type("transparent backgrounds");
        Assert.That(Labels(), Has.Exactly(1).EqualTo("Camera: Transparent backgrounds"), string.Join(" | ", Labels()));
        Assert.That(Rt.ToNumber(h.Get(Child("m_enableBgTransparency"), "alpha")), Is.EqualTo(1.0));
        Assert.That(Rt.ToNumber(h.Get(Child("m_cameraFovStep"), "alpha")), Is.LessThan(1.0), "a client row that does not match is dimmed");

        Type("field of view");
        Assert.That(Labels(), Has.Some.Matches<string>(l => l.EndsWith(": Field of view")), "a slider is found under its heading");
        Assert.That(Rt.ToNumber(h.Get(Child("m_cameraFovStep"), "alpha")), Is.EqualTo(1.0));

        Type("damage dealt");
        Assert.That(Labels(), Has.Some.Matches<string>(l => l.EndsWith(": Damage dealt shown")), "a radio group is found under its heading");

        // a row inside a clip on another page: the pick opens that page
        Type("mute music");
        var l = Labels();
        TestContext.WriteLine("hits: " + string.Join(" | ", l));
        int at = l.FindIndex(x => x.EndsWith(": Mute music while playing"));
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        h.Set(hits, "selectedIndex", at + 1);
        h.Invoke(hits, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
        Tick();
        Assert.That(host.Dialog.GetPageByIndex(host.Dialog.Tab), Is.InstanceOf<SoundOptionPage>(), "the Sound page opened");

        Type("");
        h.Set(h.Get(h.Entity, "m_option"), "selectedIndex", 0);   // back to Camera the way a player does (page list)
        h.Invoke(h.Entity, "onOption", (object)null);
        Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(cameraTab));
        Assert.That(Rt.ToNumber(h.Get(Child("m_cameraFovStep"), "alpha")), Is.EqualTo(1.0), "a cleared search dims nothing");
        Assert.That(host.Log, Has.None.EqualTo("apply True"), "searching does not enable Apply");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A search pick on a page after one of our own pages that has not been opened yet (its tab is built on its first
    /// open) lands on the searched page: the unbuilt entry keeps its one tab slot in m_tabInstance, and search and
    /// <see cref="GameOptionController.ShowTab"/> take the same page list walk.</summary>
    [Test]
    [GameData]
    public void SearchPickPastAnUnbuiltOwnPageOpensTheSearchedPage()
    {
        var store = new Store();
        var (h, host) = Load(0, setup: x =>
        {
            x.Dialog.AddOwnPages(store);
        });
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        var evCls = h.RT.GetClass("flash.events.Event");
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var hits = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
        var dp = h.Get(hits, "dataProvider");
        h.Set(input, "text", "path tracing");
        h.Invoke(input, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
        Tick(2);
        int at = -1;
        for (int i = 1; i < Rt.ToInt32(h.Get(dp, "length")); i++)
            if (Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", i), "label")).EndsWith(": Path tracing")) at = i;
        var lighting = host.Dialog.PageOf(OwnOptionTab.Lighting);
        var performance = host.Dialog.PageOf(OwnOptionTab.Performance);
        int lightingIndex = host.Dialog.MovieIndexOf(lighting), performanceIndex = host.Dialog.MovieIndexOf(performance);
        Assert.That(at, Is.GreaterThan(0), "the path tracing row is found before any own page was opened");
        Assert.That(host.Dialog.Tab, Is.Not.EqualTo(lightingIndex).And.Not.EqualTo(performanceIndex));
        var gfxGroup = (AsArray)((AsArray)h.Get(h.Entity, "m_tabInstance")).Items[1];
        Assert.That(gfxGroup.Items.Count, Is.EqualTo(4), "Graphics, Performance, HDR Monitor, Lighting");
        Assert.That(gfxGroup.Items[1] == null && gfxGroup.Items[2] == null, Is.True, "Performance and HDR Monitor are still unbuilt: empty slots");

        h.Set(hits, "selectedIndex", at);
        h.Invoke(hits, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" }));
        Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(lightingIndex), "the Lighting page opened, not an unbuilt page before it");
        Assert.That(host.Dialog.GetPageByIndex(host.Dialog.Tab), Is.SameAs(lighting));

        Assert.That(host.Movie.ShowTab(performanceIndex), Is.True);
        Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(performanceIndex), "ShowTab takes the same walk");
        Assert.That(host.Movie.ShowTab(0), Is.False, "no tab 0");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The hit list reopened while its close tween still runs (a new query typed right after closing it) shows
    /// only the new hits: AnimationDropDownMenu drops the old list only when its "_hide" ends, so without ending that
    /// hide first the old rows stay drawn under the new ones and the late end then takes the new list away.</summary>
    [Test]
    [GameData]
    public void SearchHitListReopenedDuringItsCloseShowsOnlyTheNewHits()
    {
        var store = new Store();
        var (h, _) = Load(0, setup: x => { x.Dialog.AddOwnPages(store); });
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        var evCls = h.RT.GetClass("flash.events.Event");
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var hits = h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits");
        void Type(string t) { h.Set(input, "text", t); h.Invoke(input, "dispatchEvent", h.RT.Construct(evCls, new object[] { "change" })); Tick(2); }
        var dummy = (AsContainer)h.Get(h.Get(hits, "m_dropdownAni"), "m_dummy");

        Type("e");
        h.Invoke(hits, "open");
        Tick();
        Assert.That(Rt.ToInt32(h.Get(dummy.Children[0], "rowCount")), Is.EqualTo(10));
        h.Invoke(hits, "close");
        Tick(3);   // the "_hide" tween still runs (it ends ~15 frames later)
        Assert.That(dummy.Children.Count, Is.EqualTo(1), "precondition: the old list is still up while the close plays");

        Type("speech");
        int rows = Rt.ToInt32(h.Get(h.Get(hits, "dataProvider"), "length"));
        Assert.That(rows, Is.InRange(2, 9));
        h.Invoke(hits, "open");
        Tick();
        Assert.That(dummy.Children.Count, Is.EqualTo(1), "only the new list is drawn");
        Assert.That(Rt.ToInt32(h.Get(dummy.Children[0], "rowCount")), Is.EqualTo(rows));
        Tick(40);   // past where the old close would have ended
        Assert.That(dummy.Children.Count, Is.EqualTo(1), "the old close does not take the new list away");
        Assert.That(Rt.ToBoolean(h.Get(h.Get(hits, "m_dropdownAni"), "visible")), Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>Right-click (or Delete) on a client row puts only that row back to the client's default (what the page's own
    /// reset writes, from the default game document): a check box, a radio group as one setting, a slider inside a clip.
    /// The page's other rows keep their edits; the pages without per-row defaults (key lists, agreement) say no.</summary>
    [Test]
    [GameData]
    public void ClientRowResetPutsOneRowBack()
    {
        var (h, host) = Load(4);
        var c = host.Movie;
        void Tick(int n = 5) { for (int i = 0; i < n; i++) h.Player.Tick(); }
        object Child(string name) => h.Invoke(h.Entity, "getTabChild", name, -1);
        object Right() => h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "rightClick", true });
        object Delete() => h.RT.Construct(h.RT.GetClass("flash.events.KeyboardEvent"), new object[] { "keyDown", true, false, 0, 46 });
        var page = host.Dialog.GetPageByIndex(4);
        Assert.That(page, Is.InstanceOf<BattleOptionPage>());

        // the defaults, from the page's full reset; then back to what was shown
        bool meso0 = c.IsSelected("m_displayGetMeso") == true, size0 = c.IsSelected("m_diffSize") == true;
        bool giveAll0 = c.IsSelected("m_giveDamageAll") == true, giveMine0 = c.IsSelected("m_giveDamageMine") == true;
        bool takeMine0 = c.IsSelected("m_takeDamageMine") == true;
        page.ResetToDefaults();
        bool mesoD = c.IsSelected("m_displayGetMeso") == true;
        bool giveAllD = c.IsSelected("m_giveDamageAll") == true, giveMineD = c.IsSelected("m_giveDamageMine") == true;
        bool takeMineD = c.IsSelected("m_takeDamageMine") == true, takeAllD = c.IsSelected("m_takeDamageAll") == true;

        // edits on several rows; one row reset
        c.SetSelected("m_displayGetMeso", !mesoD);
        c.SetSelected("m_diffSize", !size0);
        c.SetSelected("m_giveDamageAll", !giveAllD);
        c.SetSelected("m_giveDamageMine", !giveMineD);
        c.SetSelected("m_takeDamageMine", !takeMineD);
        c.SetSelected("m_takeDamageAll", !takeAllD);
        host.Log.Clear();
        h.Invoke(Child("m_displayGetMeso"), "dispatchEvent", Right());
        Tick(2);
        Assert.That(c.IsSelected("m_displayGetMeso"), Is.EqualTo(mesoD), "right-click put the check box back to its default");
        Assert.That(c.IsSelected("m_diffSize"), Is.EqualTo(!size0), "another row keeps its edit");
        Assert.That(c.IsSelected("m_giveDamageAll"), Is.EqualTo(!giveAllD), "the radio groups keep their edits");
        Assert.That(host.Log, Does.Contain("apply True"), "a reset row is a pending change");

        // a radio group: every button of the group, the other group untouched
        h.Invoke(Child("m_giveDamageParty"), "dispatchEvent", Delete());
        Tick(2);
        Assert.That(c.IsSelected("m_giveDamageAll"), Is.EqualTo(giveAllD));
        Assert.That(c.IsSelected("m_giveDamageMine"), Is.EqualTo(giveMineD));
        Assert.That(c.IsSelected("m_takeDamageMine"), Is.EqualTo(!takeMineD), "the other radio group keeps its edit");
        Assert.That(c.IsSelected("m_diffSize"), Is.EqualTo(!size0));
        Assert.That(page.ResetClientRow(new[] { "m_noSuchControl" }), Is.False, "a control the reset does not write");
        TestContext.WriteLine($"shown before: meso {meso0} give all {giveAll0} mine {giveMine0} take mine {takeMine0}");
        Assert.That(h.RT.Errors, Is.Empty);

        // a slider inside a clip (Sound's instrument row): "clip.child"
        var (h2, host2) = Load(7, setup: x => x.Features.Add(10));
        var c2 = host2.Movie;
        var sound = host2.Dialog.GetPageByIndex(7);
        Assert.That(sound, Is.InstanceOf<SoundOptionPage>());
        sound.ResetToDefaults();
        float? slD = c2.GetValue("m_playInstrumentStep.m_slider");
        bool? offD = c2.IsSelected("m_playInstrumentStep.m_isOffBgm");
        float? mainD = c2.GetValue("m_mainSoundStep");
        Assert.That(slD, Is.Not.Null);
        c2.SetValue("m_playInstrumentStep.m_slider", slD.Value > 5 ? 1 : 9);
        c2.SetSelected("m_playInstrumentStep.m_isOffBgm", offD != true);
        c2.SetValue("m_mainSoundStep", mainD > 5 ? 1 : 9);
        var clip = h2.Invoke(h2.Entity, "getTabChild", "m_playInstrumentStep", -1);
        h2.Invoke(h2.Invoke(clip, "getChildByName", "m_slider"), "dispatchEvent",
            h2.RT.Construct(h2.RT.GetClass("flash.events.MouseEvent"), new object[] { "rightClick", true }));
        for (int i = 0; i < 2; i++) h2.Player.Tick();
        Assert.That(c2.GetValue("m_playInstrumentStep.m_slider"), Is.EqualTo(slD), "the slider in the clip is back");
        Assert.That(c2.IsSelected("m_playInstrumentStep.m_isOffBgm"), Is.EqualTo(offD != true), "the check box beside it keeps its edit");
        Assert.That(c2.GetValue("m_mainSoundStep"), Is.Not.EqualTo(mainD), "the other sliders keep their edits");
        Assert.That(h2.RT.Errors, Is.Empty);

        // the key lists keep no per-row defaults
        var (_, host3) = Load(8);
        Assert.That(host3.Dialog.GetPageByIndex(8), Is.InstanceOf<InputOptionPage>());
        Assert.That(host3.Dialog.GetPageByIndex(8).ResetClientRow(new[] { "m_keyList" }), Is.False);
    }

    /// <summary>At login and character select both of our pages stay usable beside the client's lobby buttons.</summary>
    [TestCase(0x6200009)]
    [TestCase(0x620000d)]
    [GameData]
    public void BothOwnPagesUsableInSimpleMode(int scene)
    {
        var store = new Store();
        AccessibilityOptionPage acc = null;
        var (h, host) = Load(0, setup: x =>
        {
            x.Dialog.AddOwnPages(store);
            acc = (AccessibilityOptionPage)x.Dialog.PageOf(OwnOptionTab.Accessibility);
        }, scene: scene);
        Assert.That(host.Dialog.Simple, Is.True);
        var option = h.Get(h.Entity, "m_option");
        bool Enabled(int i) => Rt.ToBoolean(h.Get(h.Invoke(option, "getButtonAt", i), "enabled"));
        Assert.That(Enabled(5), Is.True, "ours stays usable");
        Assert.That(Enabled(1), Is.True, "the Graphics list (Performance, HDR Monitor, Lighting) stays usable");

        Assert.That(Enabled(0) || Enabled(3), Is.False, "the client's own rule still greys the rest");
        h.Set(option, "selectedIndex", 5);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(host.Dialog.MovieIndexOf(acc)));
        Assert.That(acc.Active, Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>Without our page the movie and the indices are the client's.</summary>
    [Test]
    [GameData]
    public void NoOwnPageLeavesTheMovie()
    {
        var (h, host) = Load(0);
        Assert.That(Rt.ToInt32(h.Get(h.Get(h.Get(h.Entity, "m_option"), "dataProvider"), "length")), Is.EqualTo(5));
        Assert.That(((AsArray)h.Get(h.Entity, "m_tabInstance")).Items.Count, Is.EqualTo(6));
        Assert.That(host.Dialog.IsOwnIndex(13), Is.False);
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
                Assert.That(c.IsSelected("m_enableVibrateEffect"), Is.Null, "replaced by m_vibrateStrength");
                Assert.That(c.GetValue(CameraOptionPage.VibrateStrengthControl),
                    Is.EqualTo((float)CameraOptions.EffectiveVibrateStrength(o.CameraOption.VibrateEffect, host.ShakeStrength)));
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
        bool kr = !UiDataRows.IsNa(packs);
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

    /// <summary>Sound's Output entry is a second entry in Sound's side list (movie index 8): it shows the output rows
    /// with hover tooltips and no notes, the client's tabs after it move one index on, and a client tab asked for by its
    /// own number (the key list tab 9) opens at its moved index with its keys listed.</summary>
    [Test]
    [GameData]
    public void SoundOutputIsASecondEntryOnSoundsList()
    {
        var store = new Store();
        SoundOutputOptionPage output = null;
        var (h, host) = Load(9, setup: x =>
        {
            x.Dialog.AddOwnPages(store);
            output = (SoundOutputOptionPage)x.Dialog.PageOf(OwnOptionTab.SoundOutput);
        });
        var d = host.Dialog;
        var tabs = (AsArray)h.Get(h.Entity, "m_tabInstance");
        // Game 5 + 9 own, Graphics 1 + 3 own, Sound + Output, Gamepad Settings + the client's 4 input pages + Touch
        Assert.That(tabs.Items.Select(g => ((AsArray)g).Items.Count), Is.EqualTo(new[] { 14, 4, 2, 6, 1, 1, 1 }));
        int outputAt = d.MovieIndexOf(output);
        Assert.That(outputAt, Is.EqualTo(d.MovieIndex(7) + 1), "Output follows Sound");
        Assert.That(d.GetPageByIndex(outputAt), Is.SameAs(output));
        Assert.That(d.ClientIndex(outputAt), Is.EqualTo(0), "the Output entry is no client tab");
        Assert.That(d.MovieIndex(8), Is.EqualTo(outputAt + 2), "the first input page follows Output and Gamepad Settings");

        int tab9 = d.MovieIndex(9);
        Assert.That(d.Tab, Is.EqualTo(tab9), "client tab 9 opens at its moved index");
        Assert.That(d.ClientTab, Is.EqualTo(9));
        var list = h.Invoke(h.Entity, "getTabChild", "m_keyList", tab9);
        Assert.That(Rt.IsNullish(list), Is.False, "m_keyList");
        int keys = Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length"));
        Assert.That(keys, Is.EqualTo(host.Keys.GetSettingList(d.GetPageByIndex(tab9).Id).Count), "the key list fills");
        Assert.That(keys, Is.GreaterThan(0));

        var option = h.Get(h.Entity, "m_option");
        h.Set(option, "selectedIndex", 2);
        h.Invoke(h.Entity, "onOption", (object)null);
        var category = h.Get(h.Entity, "m_category");
        Assert.That(Rt.ToString(h.Get(h.Invoke(h.Get(category, "dataProvider"), "requestItemAt", 1.0), "label")), Is.EqualTo("Output"));
        h.Set(category, "selectedIndex", 1);
        h.Invoke(h.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(outputAt));

        foreach (var key in new[] { "audio_device", "audio_mono", "headphone_spatial_audio" })
        {
            string ctrl = ExperimentalOptionPage.ControlOf(key);
            var row = h.Invoke(h.Entity, "getTabChild", ctrl, -1);
            Assert.That(Rt.IsNullish(row), Is.False, ctrl);
            Assert.That(h.Get(row, "_tooltipData") is AsObject tip ? Rt.ToString(h.Get(tip, "text")) : null, Is.EqualTo(OptionTooltips.Of(key)), ctrl + " tooltip");
            Assert.That(Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName(ctrl), -1)), Is.True, ctrl + " has no note");
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A side-list page (the Output rows under another label), to fill a client button's list in the tests.</summary>
    sealed class EmptyEntry : OwnOptionPage
    {
        readonly int group;
        public EmptyEntry(int key, int group, IExperimentalStore store) : base(key, OwnOptionTab.SoundOutput, store) => this.group = group;
        public override string Label => "Entry " + Id;
        public override string Tooltip => Label;
        public override int ParentGroup => group;
    }

    /// <summary>Nine more entries on Game's side list (14 in all) fit in the list above Defaults at 720 and 1080, and
    /// every client page after them keeps its client number (Controls' key list, the Defaults box's shortcut text).</summary>
    [TestCase(1282, 722)]
    [TestCase(1922, 1082)]
    [GameData]
    public void GameSideListHoldsFourteenEntriesAboveDefaults(int w, int ht)
    {
        var store = new Store();
        var (h, host) = Load(9, w, ht, setup: x =>
        {
            for (int i = 0; i < 9; i++) x.Dialog.AddOwnPage(new EmptyEntry(40 + i, 0, store));
        });
        var tabs = (AsArray)h.Get(h.Entity, "m_tabInstance");
        Assert.That(((AsArray)tabs.Items[0]).Items.Count, Is.EqualTo(14));
        Assert.That(host.Dialog.MovieIndex(6), Is.EqualTo(15), "Graphics follows the nine entries");
        Assert.That(host.Dialog.MovieIndex(9), Is.EqualTo(18));
        Assert.That(host.Dialog.ClientIndex(6), Is.EqualTo(0), "the first entry is no client tab");
        Assert.That(host.Dialog.Tab, Is.EqualTo(18), "client tab 9 opens at its moved index");
        Assert.That(host.Dialog.ClientTab, Is.EqualTo(9));
        var list = h.Invoke(h.Entity, "getTabChild", "m_keyList", 18);
        Assert.That(Rt.IsNullish(list), Is.False, "m_keyList");
        Assert.That(Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length")), Is.GreaterThan(0), "the key list fills");
        host.Dialog.OpenResetBox();
        Assert.That(host.Log[^1], Does.StartWith("reset ").And.EndWith(",s_gameoption_init_shoutcut"), "the Defaults box names the shortcut page");

        var option = h.Get(h.Entity, "m_option");
        h.Set(option, "selectedIndex", 0);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var category = h.Get(h.Entity, "m_category");
        Assert.That(Rt.ToInt32(h.Get(h.Get(category, "dataProvider"), "length")), Is.EqualTo(14));
        // the bar draws its buttons 31 tall with no spacing and no scrolling: the 14 fit when the bar is 14 buttons tall
        Assert.That(Rt.ToNumber(h.Get(category, "height")), Is.GreaterThanOrEqualTo(14 * 31.0), "the list is 14 buttons tall");
        double bottom = Rt.ToNumber(h.Get(category, "y")) + Rt.ToNumber(h.Get(category, "height"));
        var init = h.Get(h.Entity, "m_init");
        TestContext.WriteLine($"list bottom {bottom}, Defaults y {Rt.ToNumber(h.Get(init, "y"))}");
        Assert.That(bottom, Is.LessThanOrEqualTo(Rt.ToNumber(h.Get(init, "y"))), "the list ends above Defaults");
        h.Set(category, "selectedIndex", 13);
        h.Invoke(h.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(host.Dialog.Tab, Is.EqualTo(14));
        Assert.That(host.Dialog.GetPageByIndex(14).Id, Is.EqualTo(48));
        Assert.That(h.RT.Errors, Is.Empty);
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
                var clip = library.ResolveEventClips(path)?[0];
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
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 100%"));
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "untouched Camera tab reports no changes");

        var cb = h.Invoke(h.Entity, "getTabChild", "m_enableVibrateEffect", -1);
        var sl = h.Invoke(h.Entity, "getTabChild", CameraOptionPage.VibrateStrengthControl, -1);
        var loose = h.Invoke(h.Entity, "getTabChild", "m_cameraLooseStep", -1);
        Assert.That(Rt.IsNullish(cb), Is.True, "original checkbox removed from tab display list (replaced by the single slider)");
        Assert.That(Rt.ToBoolean(h.Get(sl, "showSnapping")), Is.False, "strength slider disables unused snapping tick clips");
        Assert.That(Rt.ToNumber(h.Get(sl, "minimum")), Is.EqualTo(0.0));
        Assert.That(Rt.ToNumber(h.Get(sl, "maximum")), Is.EqualTo(150.0));
        Assert.That(Rt.ToNumber(h.Get(loose, "y")), Is.GreaterThan(Rt.ToNumber(h.Get(sl, "y")) + 40), "Smooth Camera shifted clear below");

        // 70%: enables Apply, writes vibrateEffect=true and stores 70 in settings
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 70f);
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 70%"));
        Assert.That(Rt.ToBoolean(h.Get(apply, "enabled")), Is.True, "moving the slider enables Apply");
        Assert.That(host.Dialog.IsNoPageChanged(), Is.False);
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That((host.Opt.CameraOption.VibrateEffect, host.ShakeStrength), Is.EqualTo((true, 70)));

        // 0% <-> off round trip: writes vibrateEffect=false in GameOption.xml, preserves 70 as last non-zero strength
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 0f);
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 0%"));
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(host.Opt.CameraOption.VibrateEffect, Is.False, "0% writes vibrateEffect off");
        Assert.That(host.ShakeStrength, Is.EqualTo(70), "last non-zero strength preserved in settings");

        // Off in XML -> 0% shown on load (both with default 100 and with remembered 70)
        var (_, hostOffDefault) = Load(1, setup: x => { x.Opt.CameraOption.VibrateEffect = false; });
        Assert.That(hostOffDefault.Movie.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(0f), "off in XML -> 0% shown");
        Assert.That(hostOffDefault.Movie.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 0%"));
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
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 100%"));
    }

    /// <summary>When MS2_CAMERA_SHAKE_STRENGTH or local.cfg overrides camera shake strength, the Camera tab slider is
    /// disabled (greyed), and OnSave / ResetPages do not overwrite the stored setting.</summary>
    [Test]
    [GameData]
    public void CameraShakeSliderIsLockedWhenEnvOrLocalCfgOverridesIt()
    {
        var (h, host) = Load(1, setup: x =>
        {
            x.ShakeStrength = 80;
            x.ShakeStrengthLock = "Set by the environment (MS2_CAMERA_SHAKE_STRENGTH).";
        });
        var c = host.Movie;
        var sl = h.Invoke(h.Entity, "getTabChild", CameraOptionPage.VibrateStrengthControl, -1);
        var val = h.Invoke(h.Entity, "getTabChild", CameraOptionPage.VibrateStrengthValueControl, -1);
        Assert.That(Rt.ToBoolean(h.Get(sl, "enabled")), Is.False, "overridden slider is greyed");
        Assert.That(c.GetValue(CameraOptionPage.VibrateStrengthControl), Is.EqualTo(80f));
        Assert.That(c.GetText(CameraOptionPage.VibrateStrengthValueControl), Is.EqualTo("Camera Shake Strength: 80% (locked)"));
        Assert.That(Rt.ToNumber(h.Get(val, "textWidth")), Is.LessThan(Rt.ToNumber(h.Get(val, "width")) - 4), "combined label+value fits on one line");

        // Attempting to change and save or reset must not persist or alter the locked strength
        c.SetValue(CameraOptionPage.VibrateStrengthControl, 20f);
        host.Log.Clear();
        Assert.That(host.Dialog.IsNoPageChanged(), Is.True, "locked slider does not mark page dirty");
        c.OnCallback("OnSave", Array.Empty<object>());
        Assert.That(host.ShakeStrength, Is.EqualTo(80), "locked strength not overwritten by OnSave");
        Assert.That(host.Log.Any(l => l.StartsWith("shake ")), Is.False, "SaveCameraShakeStrength not called while locked");

        host.Dialog.ResetPages(1);
        Assert.That(((CameraOptionPage)host.Dialog.Page(1)).ShakeStrength, Is.EqualTo(80), "Reset leaves locked strength untouched");
    }

    [Test]
    [GameData]
    public void KeySettingsPageHasFilterInputAndClearActionForKeyboardAndPadRows()
    {
        // Use a dedicated KeyTable instance so clearing bindings never mutates the shared fixture KeyTable.
        KeyTable localKeys = null;
        var (h, host) = Load(0, setup: x =>
        {
            x.Features.Add(0xb5);   // gamepad enabled so both keyboard and pad columns/tabs exist
            localKeys = new KeyTable(packs, "en");
            x.OverrideKeys = localKeys;
            x.Dialog = new GameOptionDialog(x);
            x.Movie.Dialog = x.Dialog;
        });
        var option = h.Get(h.Entity, "m_option");
        // Select Input tab (option button 3), category 1 (Action key list, tab index 9 with 0xb5).
        h.Set(option, "selectedIndex", 3);
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var cat = h.Get(h.Entity, "m_category");
        h.Set(cat, "selectedIndex", 1);
        h.Invoke(h.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var tab = h.Invoke(h.Entity, "getTabComponent", host.Dialog.Tab);
        var filter = h.Invoke(tab, "getChildByName", "m_keyFilter");
        var clearFilter = h.Invoke(tab, "getChildByName", "m_keyFilterClear");
        var list = h.Invoke(h.Entity, "getTabChild", "m_keyList", host.Dialog.Tab);
        Assert.That(Rt.IsNullish(filter), Is.False, "m_keyFilter created on input tab");
        Assert.That(Rt.IsNullish(clearFilter), Is.False, "m_keyFilterClear created on input tab");
        Assert.That(Rt.IsNullish(list), Is.False);

        int fullCount = Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length"));
        Assert.That(fullCount, Is.GreaterThan(5));

        // Inspect first renderer geometry and m_clear presence.
        var r0 = h.Invoke(list, "getRendererAt", 0) as AsObject;
        Assert.That(r0, Is.Not.Null, "first renderer exists");
        var mClear0 = h.Invoke(r0, "getChildByName", "m_clear");
        Assert.That(Rt.IsNullish(mClear0), Is.False, "per-row m_clear button created");
        var mPrimary = h.Get(r0, "m_primary");
        var mSecondary = h.Get(r0, "m_secondary");
        var mThirdly = h.Get(r0, "m_thirdly");
        double listW = Rt.ToNumber(h.Get(list, "width"));
        double rScaleX = Rt.ToNumber(h.Get(r0, "scaleX"));
        double thirdlyX = Rt.ToNumber(h.Get(mThirdly, "x"));
        double thirdlyW = Rt.ToNumber(h.Get(mThirdly, "width"));
        double clrX = Rt.ToNumber(h.Get(mClear0, "x"));
        double clrW = Rt.ToNumber(h.Get(mClear0, "width"));
        TestContext.WriteLine($"listW={listW} listY={Rt.ToNumber(h.Get(list, "y"))} rScaleX={rScaleX:F4} " +
            $"primary=({Rt.ToNumber(h.Get(mPrimary, "x"))},{Rt.ToNumber(h.Get(mPrimary, "width"))}) " +
            $"secondary=({Rt.ToNumber(h.Get(mSecondary, "x"))},{Rt.ToNumber(h.Get(mSecondary, "width"))}) " +
            $"thirdly=({thirdlyX},{thirdlyW}) clear=({clrX},{clrW}) scaledRight={(clrX + clrW) * rScaleX:F2}");
        Assert.That(clrX, Is.GreaterThanOrEqualTo(thirdlyX + thirdlyW), "m_clear does not overlap m_thirdly");
        Assert.That((clrX + clrW) * rScaleX, Is.LessThanOrEqualTo(listW), "m_clear right edge fits inside m_keyList after renderer.scaleX");

        // Find a clearable row in the dataProvider and filter to it by label.
        var dp = h.Get(list, "dataProvider");
        int targetIdx = -1;
        string targetLabel = null;
        object targetGuid = null;
        for (int i = 0; i < fullCount; i++)
        {
            var row = h.Invoke(dp, "requestItemAt", i);
            if (!Rt.ToBoolean(h.Get(row, "canClear"))) continue;
            string lbl = Rt.ToString(h.Get(row, "label")) ?? "";
            if (lbl.Length < 2) continue;
            targetIdx = i;
            targetLabel = lbl;
            targetGuid = h.Get(row, "keyGUID");
            break;
        }
        Assert.That(targetIdx, Is.GreaterThanOrEqualTo(0), "at least one clearable row exists");

        // Typing into m_keyFilter filters rows without enabling m_apply.
        host.Log.Clear();
        h.Set(filter, "text", targetLabel);
        h.Invoke(filter, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        int filteredCount = Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length"));
        Assert.That(filteredCount, Is.GreaterThan(0).And.LessThan(fullCount), "filter narrows key list");
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_apply"), "enabled")), Is.False, "filtering does not enable Apply");

        // Clicking m_clear on the filtered row unbinds its unlocked keys and enables Apply.
        var rFiltered = h.Invoke(list, "getRendererAt", 0) as AsObject;
        var clearRowBtn = h.Invoke(rFiltered, "getChildByName", "m_clear");
        Assert.That(Rt.ToBoolean(h.Get(clearRowBtn, "enabled")), Is.True);
        h.Invoke(clearRowBtn, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        long action = long.Parse(Rt.ToString(targetGuid));
        var param = localKeys.FindSettingParam(action);
        if (param.PrimaryLocked == 0) Assert.That(localKeys.FindKeyByActionAndPriority(action, 0), Is.Zero, "primary unbound");
        if (param.SecondaryLocked == 0) Assert.That(localKeys.FindKeyByActionAndPriority(action, 1), Is.Zero, "secondary unbound");
        if (param.ThirdlyLocked == 0 && !KeyTable.IsPrefixOnlyAction(action)) Assert.That(localKeys.FindKeyByActionAndPriority(action, 2), Is.Zero, "pad unbound");
        Assert.That(host.Log, Does.Contain("apply True"));

        // Clicking m_keyFilterClear restores the full list.
        h.Invoke(clearFilter, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length")), Is.EqualTo(fullCount));

        // Gamepad category (category index 4 with 0xb5) also gets m_keyFilter and m_clear, and clears a pad binding.
        h.Set(cat, "selectedIndex", 4);
        h.Invoke(h.Entity, "onCategory", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var padTab = h.Invoke(h.Entity, "getTabComponent", host.Dialog.Tab);
        Assert.That(Rt.IsNullish(h.Invoke(padTab, "getChildByName", "m_keyFilter")), Is.False, "pad tab also gets filter");
        var padList = h.Invoke(h.Entity, "getTabChild", "m_keyList", host.Dialog.Tab);
        var padDp = h.Get(padList, "dataProvider");
        int padCount = Rt.ToInt32(h.Get(padDp, "length"));
        Assert.That(padCount, Is.GreaterThan(0), "gamepad category has rows");
        var padRow0 = h.Invoke(padList, "getRendererAt", 0) as AsObject;
        Assert.That(Rt.IsNullish(h.Invoke(padRow0, "getChildByName", "m_clear")), Is.False, "pad row also gets m_clear");
        // Find a clearable pad row, filter to it, and unbind via rightClick on m_thirdly.
        for (int i = 0; i < padCount; i++)
        {
            var row = h.Invoke(padDp, "requestItemAt", i);
            if (!Rt.ToBoolean(h.Get(row, "canClear"))) continue;
            string lbl = Rt.ToString(h.Get(row, "label")) ?? "";
            string guidStr = Rt.ToString(h.Get(row, "keyGUID")) ?? "";
            if (lbl.Length < 2 || !long.TryParse(guidStr, out long padAct)) continue;
            if (localKeys.FindKeyByActionAndPriority(padAct, 2) == 0) continue;
            var padFilter = h.Invoke(padTab, "getChildByName", "m_keyFilter");
            h.Set(padFilter, "text", lbl);
            h.Invoke(padFilter, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
            for (int k = 0; k < 3; k++) h.Player.Tick();
            var rPad = h.Invoke(padList, "getRendererAt", 0) as AsObject;
            var btn3 = h.Get(rPad, "m_thirdly");
            h.Invoke(btn3, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "rightClick" }));
            for (int k = 0; k < 3; k++) h.Player.Tick();
            Assert.That(localKeys.FindKeyByActionAndPriority(padAct, 2), Is.Zero, "pad binding unbound via right-click");
            break;
        }
    }

    sealed class MonitorStore : IExperimentalStore
    {
        public int Monitor = MonitorChoice.Primary;
        public readonly List<string> Saved = new();
        public bool Get(string key) => false;
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public IReadOnlyList<(string Label, int Index)> Choices(string key) => key == "monitor"
            ? MonitorChoice.BuildRows(new[] { new MonitorInfo(0, 2560, 1440, true), new MonitorInfo(1, 1920, 1080, false) })
            : null;
        public int GetChoice(string key) => key == "monitor" ? Monitor : MonitorChoice.Primary;
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { if (k == "monitor") Monitor = v; Saved.Add($"{k}={v}"); }
        }
    }

    [Test]
    [GameData]
    public void GraphicsTabMonitorDropdownRendersAndSaves()
    {
        var store = new MonitorStore();
        var (h, host) = Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var option = h.Get(h.Entity, "m_option");
        h.Set(option, "selectedIndex", 1);   // Graphics tab
        h.Invoke(h.Entity, "onOption", (object)null);
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var c = host.Movie;
        int gfxAt = host.Dialog.MovieIndex(6);
        Assert.That(host.Dialog.Tab, Is.EqualTo(gfxAt));
        var gfxTab = h.Invoke(h.Entity, "getTabComponent", gfxAt);
        var gfxExtras = host.Dialog.ExtrasOf(OwnOptionTab.Graphics);
        Assert.That(gfxTab, Is.Not.Null);
        Assert.That(c.GetSelectedItemIndex("m_monitor"), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", ExperimentalOptionPage.NoteName("m_monitor"), -1)), Is.True,
            "no note: the monitor row's text is its tooltip");
        Assert.That(gfxExtras.Rows.First(r => r.Name == "m_monitor").Tip, Is.Not.Empty);

        // Select Monitor 2 (row index 2 -> item index 1) and Apply.
        c.SetSelectedIndex("m_monitor", 2);
        Assert.That(c.GetSelectedItemIndex("m_monitor"), Is.EqualTo(1));
        Assert.That(c.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That(store.Saved, Is.EqualTo(new[] { "monitor=1" }));
        Assert.That(store.Monitor, Is.EqualTo(1));
        Assert.That(gfxExtras.HasChanges(), Is.Zero);

        // Reload dialog: persisted monitor 1 shows selected (row index 2).
        host.Dialog.Page(6).Open(0);
        host.Dialog.OpenTab(gfxAt);

        Assert.That(c.GetSelectedItemIndex("m_monitor"), Is.EqualTo(1));

        // The Graphics tab has more rows than the 524px viewport: its GameOptionTab must report height > 524
        // so m_scrollBar enables and scrolls down to Display monitor, and the monitor label must not overlap the dropdown box.
        Assert.That(Rt.ToNumber(h.Get(gfxTab, "height")), Is.GreaterThan(524));
        var monLabel = h.Invoke(h.Entity, "getTabChild", "m_monitorLabel", -1);
        var monDd = h.Invoke(h.Entity, "getTabChild", "m_monitor", -1);
        double labelRight = Rt.ToNumber(h.Get(monLabel, "x")) + Rt.ToNumber(h.Get(monLabel, "textWidth"));
        double monX = Rt.ToNumber(h.Get(monDd, "x"));
        Assert.That(monX, Is.GreaterThanOrEqualTo(labelRight + 8), "m_monitor dropdown clears its label");
        // Opening m_monitor must construct its real popup list (copied from m_resolution's inspectable properties).
        h.Invoke(monDd, "open");
        for (int i = 0; i < 2; i++) h.Player.Tick();
        var ani = h.Get(monDd, "m_dropdownAni");
        Assert.That(Rt.IsNullish(ani), Is.False, "m_monitor created m_dropdownAni");
        var dummy = h.Get(ani, "m_dummy");
        Assert.That(Rt.ToInt32(h.Get(dummy, "numChildren")), Is.GreaterThanOrEqualTo(1), "m_monitor opens a real dropdown list");
        h.Invoke(monDd, "close");
        var sb = h.Get(h.Entity, "m_scrollBar");
        Assert.That(Rt.ToBoolean(h.Get(sb, "enabled")), Is.True, "m_scrollBar enabled on Graphics tab");
        h.Set(sb, "position", 15);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Rt.ToNumber(h.Get(gfxTab, "y")), Is.LessThan(0), "Graphics tab scrolls when m_scrollBar moves");

        // Verify standard UIComponent setSize call, position-based menuDirection, and filter-clear key-edit cancel.
        Assert.That(GameOptionController.DropdownMenuDirection(120), Is.EqualTo("down"));
        Assert.That(GameOptionController.DropdownMenuDirection(450), Is.EqualTo("up"));
        var root = FindRepoRoot();
        var ctrlSrc = File.ReadAllText(Path.Combine(root, "src/Ms2.Ui/Hud/GameOptionController.cs"));
        Assert.That(ctrlSrc, Does.Contain("Host.Invoke(tab, \"setSize\","));
        Assert.That(ctrlSrc, Does.Not.Contain("Host.Set(dd, \"menuDirection\", \"up\");"), "menuDirection must depend on row y, not be hardcoded");
        Assert.That(ctrlSrc, Does.Contain("Dialog?.Call(\"onCancelKeyEdit\");"), "m_keyFilterClear click cancels active key edit");
    }

    /// <summary>Every enabled AnimationDropDownMenu across every options tab (including port-added rows such as
    /// m_frameLimit and m_monitor, and every native client tab) must draw its open m_dropdownAni popup above every
    /// other row/control on that tab and receive clicks on its list items over any overlapped controls.</summary>
    [Test]
    [GameData]
    public void EveryOptionsTabDropdownDrawsAndHitsAboveAllRows()
    {
        var store = new MonitorStore();
        var (h, host) = Load(0, setup: x =>
        {
            x.OverrideLocaleData = new GameOptionLocale.Row("NA", new[] { "EN", "KR" }, new[] { "NA" }, new[] { "EN", "KR" });
            x.OverrideFileExists = true;
            x.Dialog.AddOwnPages(store);
        });
        var option = h.Get(h.Entity, "m_option");
        var tabs = (AsArray)h.Get(h.Entity, "m_tabInstance");
        var sb = h.Get(h.Entity, "m_scrollBar");
        int optionCount = Rt.ToInt32(h.Get(h.Get(option, "dataProvider"), "length"));
        int checkedDropdowns = 0;
        bool checkedFrameLimit = false;
        bool checkedMonitorUp = false;
        bool checkedShortTab = false;
        var checkedNames = new List<string>();

        for (int g = 0; g < tabs.Items.Count && g < optionCount; g++)
        {
            if (tabs.Items[g] is not AsArray group) continue;
            h.Set(option, "selectedIndex", g);
            h.Invoke(h.Entity, "onOption", (object)null);
            for (int f = 0; f < 3; f++) h.Player.Tick();
            var cat = h.Get(h.Entity, "m_category");
            int catCount = Rt.IsNullish(cat) ? 1 : Math.Max(1, Rt.ToInt32(h.Get(h.Get(cat, "dataProvider"), "length")));

            for (int t = 0; t < group.Items.Count && t < catCount; t++)
            {
                if (!Rt.IsNullish(cat) && catCount > 1)
                {
                    h.Set(cat, "selectedIndex", t);
                    h.Invoke(h.Entity, "onCategory", (object)null);
                    for (int f = 0; f < 3; f++) h.Player.Tick();
                }
                if (group.Items[t] is not AsDisplayObject tab || tab.Parent == null) continue;

                var dropdowns = new List<AsDisplayObject>();
                int n = Rt.ToInt32(h.Get(tab, "numChildren"));
                for (int i = 0; i < n; i++)
                {
                    var child = h.Invoke(tab, "getChildAt", (double)i) as AsDisplayObject;
                    if (child == null) continue;
                    if (!Rt.IsNullish(h.Get(child, "m_dropdownAni"))) dropdowns.Add(child);
                }

                foreach (var dd in dropdowns)
                {
                    if (!Rt.ToBoolean(h.Get(dd, "enabled")) || !Rt.ToBoolean(h.Get(dd, "visible"))) continue;
                    string name = Rt.ToString(h.Get(dd, "name"));

                    // Scroll tab if scrollable so the dropdown sits in the upper half of the 524px viewport,
                    // ensuring a downward-opening popup overlaps rows below it.
                    if (!Rt.IsNullish(sb) && Rt.ToBoolean(h.Get(sb, "enabled")))
                    {
                        double ddY = Rt.ToNumber(h.Get(dd, "y"));
                        double tabH = Rt.ToNumber(h.Get(tab, "height"));
                        h.Set(sb, "position", 10000.0);
                        double maxPos = Rt.ToNumber(h.Get(sb, "position"));
                        double frac = Math.Clamp((ddY - 140.0) / Math.Max(1.0, tabH - 524.0), 0.0, 1.0);
                        h.Set(sb, "position", Math.Round(frac * maxPos));
                        for (int f = 0; f < 3; f++) h.Player.Tick();
                    }

                    h.Invoke(dd, "open");
                    for (int f = 0; f < 2; f++) h.Player.Tick();

                    var ani = h.Get(dd, "m_dropdownAni") as AsDisplayObject;
                    Assert.That(ani, Is.Not.Null, $"{name}: m_dropdownAni");
                    var parent = h.Get(ani, "parent");
                    Assert.That(parent, Is.SameAs(tab), $"{name}: m_dropdownAni parent is tab");
                    int total = Rt.ToInt32(h.Get(tab, "numChildren"));
                    int idx = Rt.ToInt32(h.Invoke(tab, "getChildIndex", ani));
                    Assert.That(idx, Is.EqualTo(total - 1),
                        $"tab {g}:{t} dropdown {name} m_dropdownAni must be top child ({total - 1}), was {idx}");

                    var listDummy = h.Get(ani, "m_dummy") as AsDisplayObject;
                    Assert.That(listDummy, Is.Not.Null, $"{name}: m_dropdownAni.m_dummy");
                    Assert.That(Rt.ToInt32(h.Get(listDummy, "numChildren")), Is.GreaterThanOrEqualTo(1), $"{name}: list child in m_dummy");
                    var list = h.Invoke(listDummy, "getChildAt", 0) as AsDisplayObject;
                    Assert.That(list, Is.Not.Null, $"{name}: list created");

                    int dpLen = Rt.ToInt32(h.Get(h.Get(dd, "dataProvider"), "length"));
                    if (dpLen >= 2)
                    {
                        int cur = Rt.ToInt32(h.Get(dd, "selectedIndex"));
                        int pick = cur == 0 ? 1 : 0;
                        var item = h.Invoke(list, "getRendererAt", pick) as AsDisplayObject;
                        Assert.That(item, Is.Not.Null, $"tab {g}:{t} dropdown {name}: renderer {pick}");
                        var b = item.GetBounds(null);
                        Assert.That(b.W, Is.GreaterThan(1.0), $"tab {g}:{t} dropdown {name}: renderer {pick} width");
                        Assert.That(b.H, Is.GreaterThan(1.0), $"tab {g}:{t} dropdown {name}: renderer {pick} height");
                        h.Player.Click(b.X + b.W * 0.5, b.Y + b.H * 0.5);
                        for (int f = 0; f < 2; f++) h.Player.Tick();
                        Assert.That(Rt.ToInt32(h.Get(dd, "selectedIndex")), Is.EqualTo(pick),
                            $"tab {g}:{t} dropdown {name}: clicking renderer {pick} must select it over overlapped rows");
                    }

                    if (Rt.ToBoolean(h.Get(dd, "selected")))
                    {
                        h.Invoke(dd, "close");
                        for (int f = 0; f < 2; f++) h.Player.Tick();
                    }
                    if (name == "m_frameLimit")
                    {
                        checkedFrameLimit = true;
                        Assert.That(Rt.ToString(h.Get(dd, "menuDirection")), Is.EqualTo("down"),
                            "m_frameLimit scrolled into upper half of viewport opens downward over lower rows");
                    }
                    else if (name == "m_monitor")
                    {
                        // Also verify m_monitor opens upward when scrolled into the lower half of the 524px viewport.
                        if (!Rt.IsNullish(sb) && Rt.ToBoolean(h.Get(sb, "enabled")))
                        {
                            double ddY = Rt.ToNumber(h.Get(dd, "y"));
                            double tabH = Rt.ToNumber(h.Get(tab, "height"));
                            h.Set(sb, "position", 10000.0);
                            double maxPos = Rt.ToNumber(h.Get(sb, "position"));
                            double frac = Math.Clamp((ddY - 400.0) / Math.Max(1.0, tabH - 524.0), 0.0, 1.0);
                            h.Set(sb, "position", Math.Round(frac * maxPos));
                            for (int f = 0; f < 3; f++) h.Player.Tick();
                        }
                        h.Invoke(dd, "open");
                        for (int f = 0; f < 2; f++) h.Player.Tick();
                        Assert.That(Rt.ToString(h.Get(dd, "menuDirection")), Is.EqualTo("up"),
                            "m_monitor in the lower half of scrolled Graphics tab opens upward inside the viewport");
                        var upAni = h.Get(dd, "m_dropdownAni") as AsDisplayObject;
                        int upTotal = Rt.ToInt32(h.Get(tab, "numChildren"));
                        Assert.That(Rt.ToInt32(h.Invoke(tab, "getChildIndex", upAni)), Is.EqualTo(upTotal - 1),
                            "m_monitor upward popup stays top child");
                        var upList = h.Invoke(h.Get(upAni, "m_dummy"), "getChildAt", 0) as AsDisplayObject;
                        int upPick = Rt.ToInt32(h.Get(dd, "selectedIndex")) == 0 ? 1 : 0;
                        var upItem = h.Invoke(upList, "getRendererAt", upPick) as AsDisplayObject;
                        var ub = upItem.GetBounds(null);
                        h.Player.Click(ub.X + ub.W * 0.5, ub.Y + ub.H * 0.5);
                        for (int f = 0; f < 2; f++) h.Player.Tick();
                        Assert.That(Rt.ToInt32(h.Get(dd, "selectedIndex")), Is.EqualTo(upPick),
                            "m_monitor upward popup click selects item cleanly");
                        checkedMonitorUp = true;
                    }
                    else if (g == 4 && t == 0 && name == "m_languageSelect")
                    {
                        checkedShortTab = true;
                        Assert.That(Rt.IsNullish(sb) || !Rt.ToBoolean(h.Get(sb, "enabled")), Is.True,
                            "Language tab is non-scrollable (short tab coverage)");
                    }
                    checkedNames.Add($"{g}:{t}/{name}");
                    checkedDropdowns++;
                }
            }
        }

        TestContext.WriteLine($"checked {checkedDropdowns} dropdowns: {string.Join(", ", checkedNames)}");
        Assert.That(checkedFrameLimit, Is.True, "m_frameLimit dropdown must be covered by the sweep");
        Assert.That(checkedMonitorUp, Is.True, "m_monitor bottom-of-tab upward menuDirection must be covered");
        Assert.That(checkedShortTab, Is.True, "non-scrollable short tab dropdown (4:0/m_languageSelect) must be covered");
        Assert.That(checkedDropdowns, Is.GreaterThanOrEqualTo(10),
            $"swept all enabled dropdowns across every options tab (checked {checkedDropdowns})");

        // Switch away to Camera (0:0) and re-open Performance (1:1): tab re-open must keep dropdown raising idempotent.
        SelectAt(h, 0, 0);
        SelectAt(h, 1, 1);
        var gfxTab = ((AsArray)tabs.Items[1]).Items[1] as AsDisplayObject;

        Assert.That(gfxTab, Is.Not.Null);
        var flReopen = h.Invoke(h.Entity, "getTabChild", "m_frameLimit", -1) as AsDisplayObject;
        Assert.That(flReopen, Is.Not.Null);
        if (!Rt.IsNullish(sb) && Rt.ToBoolean(h.Get(sb, "enabled")))
        {
            double ddY = Rt.ToNumber(h.Get(flReopen, "y"));
            double tabH = Rt.ToNumber(h.Get(gfxTab, "height"));
            h.Set(sb, "position", 10000.0);
            double maxPos = Rt.ToNumber(h.Get(sb, "position"));
            double frac = Math.Clamp((ddY - 140.0) / Math.Max(1.0, tabH - 524.0), 0.0, 1.0);
            h.Set(sb, "position", Math.Round(frac * maxPos));
            for (int f = 0; f < 3; f++) h.Player.Tick();
        }
        h.Invoke(flReopen, "open");
        for (int f = 0; f < 2; f++) h.Player.Tick();
        var flAni = h.Get(flReopen, "m_dropdownAni") as AsDisplayObject;
        int gfxTotal = Rt.ToInt32(h.Get(gfxTab, "numChildren"));
        Assert.That(Rt.ToInt32(h.Invoke(gfxTab, "getChildIndex", flAni)), Is.EqualTo(gfxTotal - 1),
            "re-opened Performance page m_frameLimit m_dropdownAni must stay top child");
        Assert.That(Rt.ToString(h.Get(flReopen, "menuDirection")), Is.EqualTo("down"),
            "re-opened Performance page m_frameLimit keeps scroll-relative down direction");
        var flList = h.Invoke(h.Get(flAni, "m_dummy"), "getChildAt", 0) as AsDisplayObject;
        int reopenPick = Rt.ToInt32(h.Get(flReopen, "selectedIndex")) == 0 ? 1 : 0;
        var reopenItem = h.Invoke(flList, "getRendererAt", reopenPick) as AsDisplayObject;
        var rb = reopenItem.GetBounds(null);
        h.Player.Click(rb.X + rb.W * 0.5, rb.Y + rb.H * 0.5);
        for (int f = 0; f < 2; f++) h.Player.Tick();
        Assert.That(Rt.ToInt32(h.Get(flReopen, "selectedIndex")), Is.EqualTo(reopenPick),
            "re-opened Performance page m_frameLimit click must still select item cleanly");
    }

    static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("MS2Godot.sln not found");
    }
}
