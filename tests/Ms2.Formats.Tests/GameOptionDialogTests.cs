using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class GameOptionDialogTests
{
    internal sealed class FakeTab : IOptionTab
    {
        public readonly Dictionary<string, bool> Selected = new();
        public readonly Dictionary<string, float> Values = new();
        public readonly Dictionary<string, int> Index = new();
        public readonly Dictionary<string, string> Text = new();
        public readonly Dictionary<string, bool> Shown = new();
        public List<ResolutionRow> Rows;
        public int RowSelected, Resolution = -1;

        public bool? IsSelected(string n) => Selected.TryGetValue(n, out var v) ? v : null;
        public void SetSelected(string n, bool v) => Selected[n] = v;
        public float? GetValue(string n) => Values.TryGetValue(n, out var v) ? v : null;
        // a movie slider cuts a value to its range, as the Flash slider does
        public void SetValue(string n, float v) => Values[n] = Ranges.TryGetValue(n, out var r) ? Math.Clamp(v, r.Min, r.Max) : v;
        public readonly Dictionary<string, (float Min, float Max)> Ranges = new();
        public void SetRange(string n, float min, float max) => Ranges[n] = (min, max);
        public int? GetSelectedIndex(string n) => Index.TryGetValue(n, out var v) ? v : null;
        public void SetSelectedIndex(string n, int v) => Index[n] = v;
        public string GetText(string n) => Text.TryGetValue(n, out var v) ? v : null;
        public void SetText(string n, string v) => Text[n] = v;
        public readonly Dictionary<string, bool> Enabled = new();
        public void SetEnabled(string n, bool v) => Enabled[n] = v;
        public readonly Dictionary<string, List<(string Label, int Index)>> Items = new();
        public readonly Dictionary<string, int> MenuRows = new();
        public bool SetItemRows(string n, IReadOnlyList<(string Label, int Index)> r) { Items[n] = r.ToList(); return true; }
        public void SetMenuRowCount(string n, int r) => MenuRows[n] = r;
        public int? GetSelectedItemIndex(string n) =>
            Items.TryGetValue(n, out var l) && Index.TryGetValue(n, out var i) && i >= 0 && i < l.Count ? l[i].Index : null;
        public readonly Dictionary<int, List<KeyRow>> KeyRows = new();
        public bool SetKeyRows(int c, int t, IReadOnlyList<KeyRow> r) { KeyRows[c] = r.ToList(); return true; }
        public bool SetClipShown(string n, bool v) { Shown[n] = v; return true; }
        public bool SetResolutionRows(string n, IReadOnlyList<ResolutionRow> rows, int sel) { Rows = rows.ToList(); RowSelected = sel; return true; }
        public int GetResolution(int type) => Resolution;
    }

    internal sealed class FakeHost : IGameOptionDialogHost
    {
        public readonly FakeTab T = new();
        public IOptionTab Tab => T;
        public List<string> Log = new();
        public readonly HashSet<int> Features = new();
        public int Build = 0x32, Scene, Benchmark = 1;
        public bool Bound = true, Free = true, Playing, Active = true, DamageTextScaleOverridden;
        public bool IsDamageTextScaleOverridden => DamageTextScaleOverridden;
        public GameOption Opt = new(2);
        public ScreenModes M = new(new[]
        {
            new DisplayMode(1920, 1080, 32), new DisplayMode(1024, 768, 32), new DisplayMode(1280, 720, 32), new DisplayMode(800, 600, 32),
        });
        public readonly List<WindowRequest> Windows = new();
        public SoundVolumes Volumes;
        public readonly SoundFlag Flag = new();
        public XDocument Defaults;

        public void Invoke(string m, params object[] a) => Log.Add(m + "(" + string.Join(",", a) + ")");
        public string InvokeString(string m) => m == "getCurrentTabName" ? "Tab" : "Category";
        public void MessageBox(int id, string tag) => Log.Add($"box {id:x} {tag}");
        public void Notice(int id) => Log.Add($"notice {id:x}");
        public void ResetBox(string t, string a, string c, string x) => Log.Add($"reset {t}|{a}|{c}|{x}");
        public string Common(int id) => $"#{id:x}";
        public string CommonByKey(string k) => k;
        public string FormatStringId(int id, params object[] a) => $"#{id:x}:" + string.Join(",", a);
        public void SetApplyEnabled(bool e) => Log.Add("apply " + e);
        public void CloseDialog() => Log.Add("close");
        public bool IsClosed => false;
        public bool IsFeatureEnabled(int f) => Features.Contains(f);
        public int BuildNumber => Build;
        public string Locale => "en";
        public int SceneId => Scene;
        public bool GuideRestricted(int n) => false;
        public bool QuickSlotsBound => Bound;
        public void SaveGameSettings() { Log.Add("save"); if (DiskFull) FailedWrites++; }
        public bool DiskFull;
        public int FailedWrites { get; set; }
        public void SaveCharacterSettings() => Log.Add("savechar");
        public void SendBuddyMode20() => Log.Add("buddy");
        public void OpenSecondaryPassword() => Log.Add("password");
        public bool AgreementRedCircle => false;
        public GameOption.GamePad GamePad { get; } = new();
        public PersonalInfoAgreement Agreement { get; } = new();
        public void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify) { stored.Use = use; Log.Add($"gamepad {use} {notify}"); }
        public readonly List<int> ShownTabs = new();
        public bool ShowTab(int index) { ShownTabs.Add(index); return true; }
        public void ResetPadCursorIfCursorMode() => Log.Add("pad cursor reset");
        public void SendAgreement(int group) => Log.Add($"agreement {group} {Agreement.Flags}");
        public void RefreshAgreementReminders() => Log.Add("reminders");
        public void OpenAgreementDetail() => Log.Add("detail");
        public GameOption Options => Opt;
        public ScreenModes Modes => M;
        public string AdapterName => "GPU";
        public int BenchmarkLevel => Benchmark;
        public bool IsHdrSupported(int l) => l >= 3;
        public bool IsShimmerSupported(int l) => l >= 2;
        public XDocument DefaultGameDocument => Defaults;
        public (int Width, int Height) ScreenSize => (1920, 1080);
        public bool MessageBoxFree => Free;
        public void ApplyWindow(WindowRequest r) => Windows.Add(r);
        public void SetQuality(GameOption.Graphic s, int q) => Log.Add("quality " + q);
        public void SetHdr(GameOption.Graphic s, bool on) => Log.Add("hdr " + on);
        public void SetShimmer(GameOption.Graphic s, bool on) => Log.Add("shimmer " + on);
        public void SetEffectStep(int s) => Log.Add("effect " + s);
        public void SetShadowLevel(GameOption.Graphic s, int level) => Log.Add("shadow " + level);
        public void SetMultisampling(GameOption.Graphic s, int fbMode) => Log.Add("multisample " + fbMode.ToString("x"));
        public void SetVsync(GameOption.Graphic s, bool on) => Log.Add("vsync " + on);
        public void ShowFrameRate(bool s) => Log.Add("fps " + s);
        public void EnchantEffectChanged(bool on) => Log.Add("enchant " + on);
        public SoundFlag SoundFlag => Flag;
        public bool InstrumentPlaying => Playing;
        public bool AppActive => Active;
        public void ApplySoundVolumes(SoundVolumes v) => Volumes = v;
        public void UpdateInstrumentVolume() => Log.Add("instrument");
        public GameOption.AccountCommunity AccountCommunity { get; set; } = new();
        public System.Xml.Linq.XDocument DefaultAccountDocument => null;
        public GameOption.CharacterFlag MouseControlFlag { get; } = GameOption.CharacterFlag.MouseControl();
        public GameOption.CharacterFlag LearningQuestFlag { get; } = GameOption.CharacterFlag.LearningQuest();
        public bool MouseCameraMode { get; set; }
        public IKeyTable Keys { get; set; }
        public IQuickSlots QuickSlots { get; set; }
        public void NotifyChangeGameOptionInput(int id) => Log.Add("notify " + id);
        public int Region { get; set; }
        public GameOptionLocale.Row LocaleData { get; set; }
        public int RunningVoice { get; set; }
        public readonly HashSet<string> Files = new();
        public bool FileExists(string path) => Files.Contains(path);
        public void TextNotice(string text) => Log.Add("text " + text);
        public LanguageSwitch Switch = LanguageSwitch.Restart;
        public readonly List<int> Switched = new();
        public LanguageSwitch SwitchLanguage(int language) { Switched.Add(language); return Switch; }
        public void NextMessageBox() => Log.Add("next box");
        public int PadKind;
        public int GetPadKind() => PadKind;
        public Func<int, string, bool> ResetAnswer;
        public bool PicksKeyLayout { get; set; }
        public void OpenKeySettingSelect() => Log.Add("key layout window");
        public void ResetMessageBox(string padArg, Func<int, string, bool> callback) { Log.Add("resetbox " + padArg); ResetAnswer = callback; }
        public void PageMessageBox(int id, string tag, OptionPage listener) => Log.Add($"pagebox {id:x} {tag}");
        public readonly List<(string Text, int Type, string Tag, OptionPage Listener)> TextBoxes = new();
        public void PageTextBox(string text, int type, string tag, OptionPage listener) { TextBoxes.Add((text, type, tag, listener)); Log.Add($"textbox {type} {text}"); }
        public void PageTimedBox(string text, string tag, int seconds, OptionPage listener) { TextBoxes.Add((text, 1, tag, listener)); Log.Add($"timedbox {seconds} {text}"); }
        public long Now;
        public long NowMs => Now;
        public void BlockKeys(bool release) => Log.Add("keys " + (release ? "free" : "blocked"));
        public void ApplyCamera(GameOption.Camera c) => Log.Add("camera");
        public void ApplyInterface(GameOption.Interface s) => Log.Add("interface");
        public void SetMouseControl(bool on) => Log.Add("mouse " + on);
        public void ResetUiLayout() => Log.Add("layout");
        public void UiScaleChanged(float s) => Log.Add("uiscale " + s);
        public float MinUi = GameOption.Interface.ClientMinScale;
        public float MinUiScale => MinUi;
        public void ApplyStatus(GameOption.Status s) => Log.Add("status");
        public void SendRideMode(bool d) => Log.Add("ride " + d);
        public int OwnTabIndex;
        readonly List<string> ownLabels = new();
        /// <summary>The first own page gets <see cref="OwnTabIndex"/>, each later one the next index (as the movie places
        /// them one after another); the same page asked again keeps its index.</summary>
        public int AddOwnTab(IOwnOptionTab t)
        {
            Log.Add("owntab " + t.Label);
            if (OwnTabIndex == 0) return 0;
            int i = ownLabels.IndexOf(t.Label);
            if (i < 0) { i = ownLabels.Count; ownLabels.Add(t.Label); }
            return OwnTabIndex + i;
        }
    }

    sealed class Store : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Values = new();
        public readonly Dictionary<string, float> Numbers = new();
        public readonly Dictionary<string, int> ChoiceIndices = new();
        public readonly Dictionary<string, string> ChoiceValues = new();
        public readonly Dictionary<string, IReadOnlyList<(string Value, string Label)>> ChoiceItems = new();
        public readonly Dictionary<string, string> Locks = new();
        public readonly List<string> Saves = new();
        public readonly List<string> NumberSaves = new();
        public readonly HashSet<string> Hidden = new();
        public readonly Dictionary<string, bool> Defaults = new();   // a host default that depends on what is loaded
        public IReadOnlyList<(string Label, int Index)> Monitors;      // the monitor row's items; null = no row
        public int Reads;
        public IReadOnlyList<(string Label, int Index)> Choices(string key) => key == "monitor" ? Monitors : null;
        public bool Get(string key) { Reads++; return Values.TryGetValue(key, out var v) ? v : DefaultOf(key); }
        public bool DefaultOf(string key) => Defaults.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultOf(key);
        public float GetNumber(string key) { Reads++; return Numbers.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultNumber(key); }
        public string Lock(string key) => Locks.GetValueOrDefault(key);
        public bool Shown(string key) => !Hidden.Contains(key);
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) { Values[k] = v; Saves.Add($"{k}={v}"); }
        }
        public void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values)
        {
            foreach (var (k, v) in values) { Numbers[k] = v; NumberSaves.Add($"{k}={v:0}"); }
        }
        public int GetChoice(string key) { Reads++; return ChoiceIndices.GetValueOrDefault(key); }
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { ChoiceIndices[k] = v; Saves.Add($"{k}={v}"); }
        }
        public string GetChoiceValue(string key) { Reads++; return ChoiceValues.GetValueOrDefault(key) ?? ""; }
        public IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) =>
            ChoiceItems.TryGetValue(key, out var list) ? list : Array.Empty<(string, string)>();
        public void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values)
        {
            foreach (var (k, v) in values) { ChoiceValues[k] = v; Saves.Add($"{k}={v}"); }
        }
    }

    /// <summary>The Graphics list's Lighting entry (the path tracing rows) on its own, as one page of ours.</summary>
    internal static OwnOptionPage LightingPage(IExperimentalStore store) =>
        new OwnEntryPage(OwnPages.Entries.Single(e => e.Tab == OwnOptionTab.Lighting), store);

    /// <summary>The game's pages of ours (<see cref="GameOptionDialog.AddOwnPages"/>) on one store; the page returned is
    /// the Lighting entry.</summary>
    static (GameOptionDialog, FakeHost, OwnOptionPage, Store) OpenWithOwn(int movieIndex, Store store = null)
    {
        var h = new FakeHost { OwnTabIndex = movieIndex };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store ??= new Store());
        d.OnLoadComplete();
        return (d, h, (OwnOptionPage)d.PageOf(OwnOptionTab.Lighting), store);
    }

    /// <summary>As <see cref="OpenWithOwn"/>, with the Accessibility page too.</summary>
    static (GameOptionDialog, FakeHost, AccessibilityOptionPage, OwnOptionPage, Store) OpenWithBoth(int movieIndex, Store store = null)
    {
        var (d, h, lighting, s) = OpenWithOwn(movieIndex, store);
        return (d, h, (AccessibilityOptionPage)d.PageOf(OwnOptionTab.Accessibility), lighting, s);
    }

    /// <summary>Opens the page that shows <paramref name="tab"/>'s rows, by its movie index, and returns that index.</summary>
    /// <summary>The rows of one section, in page order: the section's controls (most sections draw no group label).</summary>
    internal static List<OwnRow> SectionRows(IReadOnlyList<OwnRow> rows, OwnOptionTab tab, string header)
    {
        var set = ExperimentalOptionPage.SectionControls(tab, header);
        Assert.That(set, Is.Not.Empty, $"{tab} has a section {header}");
        return rows.Where(r => r.Kind != OwnRowKind.Note && r.Name != null && set.Contains(r.Name)).ToList();
    }

    internal static int Show(GameOptionDialog d, OwnOptionTab tab)
    {
        int index = d.MovieIndexOf(d.PageOf(tab));
        d.Call("OnOpenTab", index);
        d.Call("OnTabInit", index);
        return index;
    }

    /// <summary>Opens <paramref name="tab"/>'s page again without its first fill (OnOpenTab only).</summary>
    internal static int Reopen(GameOptionDialog d, OwnOptionTab tab)
    {
        int index = d.MovieIndexOf(d.PageOf(tab));
        d.Call("OnOpenTab", index);
        return index;
    }

    /// <summary>Our own page sits at the movie index the host gives it; the client's pages keep theirs (the account tab
    /// after it moves up one), and the store is not read until the page fills.</summary>
    static (GameOptionDialog, FakeHost, OwnOptionPage, Store) OpenWithLighting(int movieIndex)
    {
        var h = new FakeHost { OwnTabIndex = movieIndex };
        var d = new GameOptionDialog(h);
        var store = new Store();
        var page = LightingPage(store);
        d.AddOwnPage(page);
        d.OnLoadComplete();
        return (d, h, page, store);
    }

    [Test]
    public void OwnPageTakesTheMovieIndex()
    {
        var (d, h, page, store) = OpenWithLighting(13);
        Assert.That(h.Log, Does.Contain("owntab Lighting"));
        Assert.That(d.OwnIndexOf(page.Id), Is.EqualTo(13));
        Assert.That(d.MovieIndexOf(page), Is.EqualTo(13));
        Assert.That(d.GetPageByIndex(13), Is.SameAs(page));
        Assert.That(d.GetPageByIndex(6), Is.InstanceOf<GraphicOptionPage>());
        Assert.That(d.GetPageByIndex(12), Is.SameAs(d.Page(14)));
        Assert.That(d.GetPageByIndex(14), Is.SameAs(d.Page(16)));
        Assert.That(d.GetPageByIndex(15), Is.Null);
        Assert.That(store.Reads, Is.Zero);
        var (plain, _) = Open();
        for (int i = 1; i <= 12; i++) Assert.That(d.GetPageByIndex(i).Id, Is.EqualTo(plain.GetPageByIndex(i).Id), "index " + i);
    }

    /// <summary>A host that cannot show the page leaves every index the client's; the page is never filled or saved.</summary>
    [Test]
    public void OwnPageWithoutAnEntryStaysOut()
    {
        var (d, h, page, store) = OpenWithLighting(0);
        Assert.That(d.OwnIndexOf(page.Id), Is.Zero);
        Assert.That(d.GetPageByIndex(13), Is.SameAs(d.Page(16)));
        Assert.That(d.GetPageByIndex(14), Is.Null);
        d.Call("OnSave");
        Assert.That(store.Reads, Is.Zero);
        Assert.That(store.Saves, Is.Empty);
        Assert.That(h.Log, Does.Contain("save"));
    }

    [Test]
    public void OwnPageKeyMustFollowTheClients()
    {
        var d = new GameOptionDialog(new FakeHost());
        Assert.Throws<ArgumentException>(() => d.AddOwnPage(new OptionPage(14, 14)));
    }

    /// <summary>Port-added options on Graphics and Experimental fill from the store, grey locked rows with their
    /// reason, store only changed free rows on OK, drop changes on Cancel and reset unlocked rows to defaults.</summary>
    [Test]
    public void ExperimentalPageFillsSavesDropsAndResets()
    {
        var store = new Store { Values = { ["rt_ao"] = true, ["path_tracing"] = true }, Locks = { ["path_tracing"] = "Set by the environment (MS2_PATH_TRACING)." } };
        var (d, h, page, _) = OpenWithOwn(13, store);
        var gfx = d.ExtrasOf(OwnOptionTab.Lighting);
        var t = h.T;
        Show(d, OwnOptionTab.Lighting);
        Assert.That(t.Selected["m_dayNight"], Is.False);
        Assert.That(t.Selected["m_rtAo"], Is.True);
        Assert.That(t.Enabled["m_dayNight"], Is.True);
        Assert.That(t.Text.GetValueOrDefault("m_rtShadowsNote") + t.Text.GetValueOrDefault("m_dayNightNote"), Is.Empty,
            "no note under a free row: its text is the tooltip");
        Assert.That(gfx.Rows.First(r => r.Name == "m_dayNight").Tip, Is.EqualTo(OptionTooltips.Of("day_night")).And.Not.Null);
        Assert.That(t.Selected["m_pathTracing"], Is.True);
        Assert.That(t.Enabled["m_pathTracing"], Is.False);
        Assert.That(t.Text["m_pathTracingNote"], Is.EqualTo("Set by the environment (MS2_PATH_TRACING)."));

        // Cancel on Lighting
        Reopen(d, OwnOptionTab.Lighting);
        t.Selected["m_dayNight"] = true;
        t.Selected["m_pathTracing"] = false;   // greyed: not read back
        d.Call("OnCloseTab");
        Assert.That(d.IsNoPageChanged(), Is.False);
        d.DropAllChanges();
        Assert.That(gfx.Value("day_night"), Is.False);
        Assert.That(store.Saves, Is.Empty);
        Reopen(d, OwnOptionTab.Lighting);   // the page shows the stored values again
        Assert.That(t.Selected["m_dayNight"], Is.False);
        Assert.That(d.IsNoPageChanged(), Is.True);

        // OK
        t.Selected["m_dayNight"] = true;
        t.Selected["m_pathTracing"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "day_night=True" }));
        Assert.That(page.Value("path_tracing"), Is.True);
        Assert.That(d.IsNoPageChanged(), Is.True);

        // Reset this page (Lighting), then OK; the locked path_tracing stays untouched
        store.Saves.Clear();
        d.ResetPages(1);
        Assert.That(t.Selected["m_dayNight"], Is.False);
        Assert.That(t.Selected["m_rtAo"], Is.False);
        Assert.That(page.Value("path_tracing"), Is.True);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "day_night=False", "rt_ao=False" }));

        // the dialog reloads: the store is read again
        int reads = store.Reads;
        store.Values["rt_shadows"] = true;
        d.OnLoadComplete();
        Reopen(d, OwnOptionTab.Lighting);

        Assert.That(store.Reads, Is.GreaterThan(reads));
        Assert.That(t.Selected["m_rtShadows"], Is.True);
    }

    /// <summary>OK / Apply tells when stored rows of ours take effect, in the client's notice box: a row read only at start
    /// raises the client's restart notice (0x84e), a row the next map reads raises one next-map notice, both together only
    /// the restart notice, a row that applies at once and an Apply with nothing changed say nothing.</summary>
    [Test]
    public void ApplyRaisesTheRestartOrNextMapNoticeOnce()
    {
        var (d, h, _, store) = OpenWithOwn(13, new Store());
        var t = h.T;
        string nextMap = "text " + Ms2.Formats.World.GameStrings.OwnFlashText[GameOptionDialog.NextMapNoticeKey];
        List<string> Notices() => h.Log.Where(l => l.StartsWith("notice ", StringComparison.Ordinal) || l.StartsWith("text ", StringComparison.Ordinal)).ToList();
        void Apply() { h.Log.Clear(); d.Call("OnSave"); }

        Show(d, OwnOptionTab.Lighting);
        t.Selected["m_dayNight"] = true;
        t.Selected["m_rtAo"] = true;
        Apply();
        Assert.That(Notices(), Is.EqualTo(new[] { nextMap }), "two next-map rows: one notice");
        Apply();
        Assert.That(Notices(), Is.Empty, "nothing changed");

        Reopen(d, OwnOptionTab.Lighting);
        t.Selected["m_pathTracing"] = true;
        t.Selected["m_rtShadows"] = true;
        Apply();
        Assert.That(Notices(), Is.EqualTo(new[] { "notice 84e" }), "a restart row wins over a next-map row");

        Show(d, OwnOptionTab.Camera);
        t.Selected["m_quickPropFade"] = !t.Selected["m_quickPropFade"];
        Apply();
        Assert.That(store.Saves, Does.Contain("quick_prop_fade=" + t.Selected["m_quickPropFade"]));
        Assert.That(Notices(), Is.Empty, "a row that applies at once");

        Show(d, OwnOptionTab.Backup);
        t.Selected["m_updateCheck"] = true;
        Apply();
        Assert.That(Notices(), Is.EqualTo(new[] { "notice 84e" }), "the update check is read at start");
    }

    /// <summary>A file that cannot be written is told of, instead of the notices that speak of the next start; once written again
    /// nothing is said.</summary>
    [Test]
    public void ApplyTellsWhenTheFileCouldNotBeWritten()
    {
        var (d, h, _, _) = OpenWithOwn(13, new Store());
        List<string> Notices() => h.Log.Where(l => l.StartsWith("notice ", StringComparison.Ordinal) || l.StartsWith("text ", StringComparison.Ordinal)).ToList();
        void Apply() { h.Log.Clear(); d.Call("OnSave"); }
        string told = "text " + Ms2.Formats.World.GameStrings.OwnFlashText[GameOptionDialog.NotSavedNoticeKey];
        Show(d, OwnOptionTab.Backup);
        h.T.Selected["m_updateCheck"] = true;
        h.DiskFull = true;
        Apply();
        Assert.That(Notices(), Is.EqualTo(new[] { told }));
        h.DiskFull = false;
        Apply();
        Assert.That(Notices(), Is.Empty);
    }

    /// <summary>Each check box's apply kind agrees with its tooltip's caveat line: "after a restart" only on the rows that
    /// raise the restart notice, "on the next map" only on the next-map rows, so the notice and the text cannot drift.</summary>
    [Test]
    public void AppliesAgreesWithTheTooltip()
    {
        int restart = 0, nextMap = 0;
        foreach (var (tab, header, items) in ExperimentalOptionPage.PageSections)
            foreach (var it in items)
            {
                if (it.Bool is not { } o) continue;
                string tip = OptionTooltips.Of(o.Key) ?? "";
                Assert.That(tip.Contains("after a restart"), Is.EqualTo(o.Applies == ExperimentalOptionPage.OptionApplies.Restart), $"{o.Key} restart");
                Assert.That(tip.Contains("on the next map"), Is.EqualTo(o.Applies == ExperimentalOptionPage.OptionApplies.NextMap), $"{o.Key} next map");
                if (o.Applies == ExperimentalOptionPage.OptionApplies.Restart) restart++;
                if (o.Applies == ExperimentalOptionPage.OptionApplies.NextMap) nextMap++;
            }
        Assert.That((restart, nextMap), Is.EqualTo((2, 6)));
    }

    /// <summary>A choice the store does not show (Ray Reconstruction without the denoiser plugin) has no row: the layout
    /// leaves its check box and note out, the rest keep their order, and its value is never read, filled, reset or stored.</summary>
    [Test]
    public void ExperimentalPageLeavesHiddenChoicesOut()
    {
        string[] rr = { "pt_ray_reconstruction", "pt_rr_upscale" };
        var store = new Store { Values = { ["pt_ray_reconstruction"] = true, ["pt_effect_glow"] = true } };
        foreach (var k in rr) store.Hidden.Add(k);
        var (d, h, page, _) = OpenWithOwn(13, store);
        var full = new OwnOptionSlice(OwnOptionTab.Lighting, new Store());
        var names = page.Rows.Select(r => r.Name ?? r.Text ?? "-").ToList();
        var fullNames = full.Rows.Select(r => r.Name ?? r.Text ?? "-").ToList();
        Assert.That(fullNames, Does.Contain("m_ptRayReconstruction").And.Contain("m_ptRrUpscale"));
        Assert.That(names.Where(n => n != "-"), Is.EqualTo(fullNames.Where(n => n != "-" && !n.StartsWith("m_ptR")).ToList()));
        for (int i = 1; i < names.Count; i++)
            Assert.That(names[i] == "-" && names[i - 1] == "-", Is.False, "a hidden block leaves no second line");
        Assert.That(page.Has("pt_ray_reconstruction"), Is.False);
        Assert.That(page.Has("pt_effect_glow"), Is.True);

        var t = h.T;
        Show(d, OwnOptionTab.Lighting);

        Assert.That(t.Selected.Keys, Has.None.StartsWith("m_ptR"));
        Assert.That(t.Selected["m_ptEffectGlow"], Is.True);
        Assert.That(page.Value("pt_ray_reconstruction"), Is.False);
        t.Selected["m_ptRayReconstruction"] = false;   // no such control: never read back
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "pt_effect_glow=False" }));
        Assert.That(store.Values["pt_ray_reconstruction"], Is.True);
    }

    /// <summary>The Graphics tab's HDR monitor toggle and peak/paper-white sliders fill, snap, save, drop on Cancel,
    /// respect locks and reset to defaults.</summary>
    [Test]
    public void ExperimentalPageHdrSlidersFillSaveDropAndReset()
    {
        var store = new Store
        {
            Values = { ["hdr_output"] = true },
            Numbers = { ["hdr_peak_nits"] = 1400f, ["hdr_paper_white_nits"] = 250f },
            Locks = { ["hdr_paper_white_nits"] = "Set by the environment (MS2_HDR_PAPER_WHITE_NITS)." },
        };
        var (d, h, _, _) = OpenWithOwn(13, store);
        var gfx = d.ExtrasOf(OwnOptionTab.HdrMonitor);
        var t = h.T;
        Show(d, OwnOptionTab.HdrMonitor);
        Assert.That(t.Selected["m_hdrOutput"], Is.True);
        Assert.That(t.Values["m_hdrPeakNits"], Is.EqualTo(1400f));
        Assert.That(t.Values["m_hdrPaperWhiteNits"], Is.EqualTo(250f));
        Assert.That(t.Enabled["m_hdrPeakNits"], Is.True);
        Assert.That(t.Enabled["m_hdrPaperWhiteNits"], Is.False);
        Assert.That(t.Text["m_hdrPeakNitsLabel"], Is.EqualTo("HDR peak brightness: 1400 nits"));
        Assert.That(t.Text["m_hdrPeakNitsNote"], Is.EqualTo(""), "a free slider has no note");
        Assert.That(t.Text["m_hdrPaperWhiteNitsNote"], Is.EqualTo("Set by the environment (MS2_HDR_PAPER_WHITE_NITS)."));

        // Live drag updates the label's value via Update() before OnCloseTab / OnSave
        t.Values["m_hdrPeakNits"] = 1524f;   // snaps to 1500
        d.Update();
        Assert.That(t.Text["m_hdrPeakNitsLabel"], Does.EndWith(": 1500 nits"), "the slider label refreshes live while dragging");
        t.Values["m_hdrPeakNits"] = 1400f;
        d.Update();
        Assert.That(t.Text["m_hdrPeakNitsLabel"], Does.EndWith(": 1400 nits"));

        // Cancel drops slider edit
        t.Values["m_hdrPeakNits"] = 1600f;
        t.Values["m_hdrPaperWhiteNits"] = 100f;   // locked: ignored
        d.Call("OnCloseTab");
        Assert.That(d.IsNoPageChanged(), Is.False);
        d.DropAllChanges();
        Assert.That(gfx.SliderValue("hdr_peak_nits"), Is.EqualTo(1400f));
        Assert.That(store.NumberSaves, Is.Empty);

        // Save snaps and persists free slider only
        Reopen(d, OwnOptionTab.HdrMonitor);
        t.Values["m_hdrPeakNits"] = 1626f;
   // snaps to 1650 (step 50)
        t.Values["m_hdrPaperWhiteNits"] = 120f;
        d.Call("OnSave");
        Assert.That(store.NumberSaves, Is.EqualTo(new[] { "hdr_peak_nits=1650" }));
        Assert.That(gfx.SliderValue("hdr_peak_nits"), Is.EqualTo(1650f));
        Assert.That(gfx.SliderValue("hdr_paper_white_nits"), Is.EqualTo(250f));

        // Reset restores free slider to default (1000), leaves locked slider at 250
        store.NumberSaves.Clear();
        store.Saves.Clear();
        d.ResetPages(1);
        Assert.That(t.Selected["m_hdrOutput"], Is.False);
        Assert.That(t.Values["m_hdrPeakNits"], Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(t.Values["m_hdrPaperWhiteNits"], Is.EqualTo(250f));
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "hdr_output=False" }));
        Assert.That(store.NumberSaves, Is.EqualTo(new[] { "hdr_peak_nits=1000" }));
    }

    /// <summary>The client's Graphics page HDR option (GameOption displayHdr: bloom/glow + light dimmer) and the
    /// Graphics tab's HDR monitor output toggle are completely independent across all four combinations.</summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void GraphicHdrAndExperimentalHdrMonitorOutputAreIndependent(bool graphicHdr, bool monitorHdr)
    {
        var store = new Store { Values = { ["hdr_output"] = !monitorHdr } };
        var (d, h, _, _) = OpenWithOwn(13, store);
        var gfx = d.ExtrasOf(OwnOptionTab.HdrMonitor);
        h.Opt.GraphicOption.DisplayHdr = !graphicHdr;
        d.OnLoadComplete();

        // Graphics -> m_hdr, then HDR Monitor -> m_hdrOutput
        Show(d, OwnOptionTab.Graphics);
        h.T.Selected["m_hdr"] = graphicHdr;
        d.Call("OnCloseTab");
        Show(d, OwnOptionTab.HdrMonitor);
        h.T.Selected["m_hdrOutput"] = monitorHdr;

        d.Call("OnSave");

        Assert.That(h.Opt.GraphicOption.DisplayHdr, Is.EqualTo(graphicHdr), "GameOption displayHdr reflects Graphics m_hdr only");
        Assert.That(store.Values["hdr_output"], Is.EqualTo(monitorHdr), "settings.cfg hdr_output reflects HDR monitor output toggle only");
        Assert.That(gfx.Value("hdr_output"), Is.EqualTo(monitorHdr));
    }

    static Store FsrStore(string value) => new()
    {
        ChoiceItems = { ["fsr"] = FsrScaling.ChoiceRows(FsrScaling.Parse(value, out _)) },
        ChoiceValues = { ["fsr"] = FsrScaling.Name(FsrScaling.Parse(value, out _)) },
    };

    /// <summary>The FSR row on the Graphics tab is a dropdown of named levels: it is the first row of its section, shows the
    /// level in force, saves a picked level only when it changed, and greys the sharpness slider while it shows Off.</summary>
    [Test]
    public void FsrIsADropdownOfNamedLevelsThatGreysTheSharpnessSliderWhileOff()
    {
        var store = FsrStore("off");
        var (d, h, _, _) = OpenWithOwn(13, store);
        var t = h.T;
        Show(d, OwnOptionTab.Performance);
        Assert.That(t.Index["m_fsr"], Is.EqualTo(0));
        Assert.That(t.Items["m_fsr"].Select(r => r.Label), Is.EqualTo(new[] { "Off", "Quality", "Balanced", "Performance", "Ultra performance" }));
        Assert.That(t.Enabled["m_fsr"], Is.True);
        Assert.That(t.Selected.ContainsKey("m_fsr"), Is.False, "no check box any more");
        Assert.That(t.Enabled["m_fsrSharpness"], Is.False, "sharpness does nothing while FSR is off");

        t.Index["m_fsr"] = 3;   // Performance
        d.Update();
        Assert.That(t.Enabled["m_fsrSharpness"], Is.True, "picking a level wakes the sharpness slider");
        t.Index["m_fsr"] = 0;
        d.Update();
        Assert.That(t.Enabled["m_fsrSharpness"], Is.False);

        // each named level is saved by its settings text; an unchanged pick writes nothing
        d.Call("OnSave");
        Assert.That(store.Saves.Where(x => x.StartsWith("fsr=")), Is.Empty);
        foreach (var (row, text) in new[] { (1, "quality"), (2, "balanced"), (3, "performance"), (4, "ultra"), (0, "off") })
        {
            store.Saves.Clear();
            t.Index["m_fsr"] = row;
            d.Call("OnSave");
            Assert.That(store.Saves.Where(x => x.StartsWith("fsr=")), Is.EqualTo(new[] { "fsr=" + text }), "row " + row);
        }
    }

    /// <summary>A scale the settings file holds that is no named level shows as an extra selected "Custom (NN%)" entry, is
    /// never written back while it stays selected, and is replaced only by picking a named level.</summary>
    [Test]
    public void FsrCustomScaleStaysSelectedAndUnwrittenUntilANamedLevelIsPicked()
    {
        var store = FsrStore("0.6");
        var (d, h, _, _) = OpenWithOwn(13, store);
        var t = h.T;
        Show(d, OwnOptionTab.Performance);
        Assert.That(t.Items["m_fsr"].Count, Is.EqualTo(6));
        Assert.That(t.Items["m_fsr"][5].Label, Is.EqualTo("Custom (60%)"));
        Assert.That(t.Index["m_fsr"], Is.EqualTo(5), "the custom entry is the selected one");
        Assert.That(t.Enabled["m_fsrSharpness"], Is.True, "a custom scale reduces the render size, so sharpness applies");

        d.Call("OnSave");   // the custom entry stays: not written, not changed
        Assert.That(store.Saves.Where(x => x.StartsWith("fsr=")), Is.Empty);
        Assert.That(store.ChoiceValues["fsr"], Is.EqualTo("0.6"));

        t.Index["m_fsr"] = 2;   // Balanced replaces it
        d.Call("OnSave");
        Assert.That(store.Saves.Where(x => x.StartsWith("fsr=")), Is.EqualTo(new[] { "fsr=balanced" }));
    }

    /// <summary>Reset puts the FSR dropdown back on Off.</summary>
    [Test]
    public void FsrResetGoesBackToOff()
    {
        var store = FsrStore("performance");
        var (d, h, _, _) = OpenWithOwn(13, store);
        var t = h.T;
        Show(d, OwnOptionTab.Performance);
        Assert.That(t.Index["m_fsr"], Is.EqualTo(3));
        Assert.That(t.Enabled["m_fsrSharpness"], Is.True, "Performance is on, so the sharpness slider is awake");
        d.ResetPages(1);
        Assert.That(t.Index["m_fsr"], Is.EqualTo(0));
        Assert.That(t.Enabled["m_fsrSharpness"], Is.False, "back on Off: the sharpness slider is greyed again");
    }

    /// <summary>The FSR row keeps its place: first in the Performance section, ahead of the sharpness slider.</summary>
    [Test]
    public void FsrDropdownIsStillTheFirstRowOfThePerformanceSection()
    {
        var rows = ExperimentalOptionPage.BuildLayoutFor(OwnOptionTab.Performance);
        var quality = SectionRows(rows, OwnOptionTab.Performance, "Quality");

        Assert.That(quality[0].Name, Is.EqualTo("m_fsr"));
        Assert.That(quality[0].Kind, Is.EqualTo(OwnRowKind.Choice));
        int fsr = Array.FindIndex(rows, r => r.Name == "m_fsr");
        Assert.That(Array.FindIndex(rows, r => r.Name == "m_fsrSharpness"), Is.GreaterThan(fsr));
    }

    /// <summary>A stored voice the list does not have now (removed, or not listed yet) keeps its row: opening the tab and
    /// pressing OK, or changing another row, does not turn it to "auto".</summary>
    [Test]
    public void AStoredVoiceMissingFromTheListIsKept()
    {
        var store = new Store
        {
            ChoiceItems =
            {
                ["tts_voice"] = new[] { ("auto", "Auto"), ("en-1", "English"), ("ko-1", "Korean") },
                ["tts_rate"] = new[] { ("0.75", "0.75x"), ("1.0", "1.0x"), ("1.5", "1.5x") },
            },
            ChoiceValues = { ["tts_voice"] = "gone-1", ["tts_rate"] = "1.0" },
        };
        var (d, h, _, _, _) = OpenWithBoth(13, store);
        Show(d, OwnOptionTab.Accessibility);
        Assert.That(h.T.Index["m_ttsVoice"], Is.EqualTo(3), "its own row after the listed ones");
        d.Call("OnSave");
        Assert.That(store.Saves, Is.Empty, "OK without a change writes nothing");

        Reopen(d, OwnOptionTab.Accessibility);
        h.T.Index["m_ttsRate"] = 2;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "tts_rate=1.5" }), "another row's change leaves the voice");

        store.Saves.Clear();
        Reopen(d, OwnOptionTab.Accessibility);
        h.T.Index["m_ttsVoice"] = 1;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "tts_voice=en-1" }));
    }

    /// <summary>Accessibility dropdown choices on the Interface tab fill, save changed values only, drop changes on Cancel,
    /// reset to defaults, and grey with their reason when locked (e.g. TTS unavailable).</summary>
    [Test]
    public void ExperimentalPageChoicesFillSaveCancelResetAndLock()
    {
        var store = new Store
        {
            ChoiceItems =
            {
                ["tts_voice"] = new[] { ("auto", "Auto"), ("en-1", "English"), ("ko-1", "Korean") },
                ["tts_rate"] = new[] { ("0.75", "0.75x"), ("1.0", "1.0x"), ("1.5", "1.5x") },
            },
            ChoiceValues = { ["tts_voice"] = "auto", ["tts_rate"] = "1.0" },
        };
        var (d, h, _, _, _) = OpenWithBoth(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Accessibility);
        var t = h.T;
        Show(d, OwnOptionTab.Accessibility);
        Assert.That(t.Index["m_ttsVoice"], Is.EqualTo(0));
        Assert.That(t.Index["m_ttsRate"], Is.EqualTo(1));
        Assert.That(t.Enabled["m_ttsVoice"], Is.True);
        Assert.That(t.Enabled["m_ttsRate"], Is.True);

        // Cancel drops choice edits
        t.Index["m_ttsRate"] = 2;
        d.Call("OnCloseTab");
        Assert.That(d.IsNoPageChanged(), Is.False);
        d.DropAllChanges();
        Assert.That(iface.ChoiceStringValue("tts_rate"), Is.EqualTo("1.0"));
        Assert.That(store.Saves, Is.Empty);

        // OK saves changed dropdown choices
        Reopen(d, OwnOptionTab.Accessibility);
        t.Index["m_ttsVoice"] = 2;
        t.Index["m_ttsRate"] = 2;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "tts_voice=ko-1", "tts_rate=1.5" }));

        // Reset puts choices back to defaults
        store.Saves.Clear();
        d.ResetPages(1);
        Assert.That(t.Index["m_ttsVoice"], Is.EqualTo(0));
        Assert.That(t.Index["m_ttsRate"], Is.EqualTo(1));
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "tts_voice=auto", "tts_rate=1.0" }));

        // Locked TTS rows (unavailable system TTS) are greyed with the reason
        var locked = new Store
        {
            Locks =
            {
                ["tts"] = "No system text-to-speech voices found.",
                ["tts_voice"] = "No system text-to-speech voices found.",
            },
        };
        var (d2, h2, _, _, _) = OpenWithBoth(13, locked);
        Show(d2, OwnOptionTab.Accessibility);
        Assert.That(h2.T.Enabled["m_tts"], Is.False);
        Assert.That(h2.T.Enabled["m_ttsVoice"], Is.False);
        Assert.That(h2.T.Text["m_ttsNote"], Is.EqualTo("No system text-to-speech voices found."));
        Assert.That(h2.T.Text["m_ttsVoiceNote"], Is.EqualTo("No system text-to-speech voices found."));
    }

    /// <summary>The Discord Rich Presence rows live on the Community tab, default to off, and when locked
    /// (empty application ID) stay greyed with the reason and are not written on OK.</summary>
    [Test]
    public void ExperimentalPageDiscordRowsRespectLockAndSave()
    {
        const string noAppId = "Needs [discord] app_id in settings.cfg.";
        var store = new Store { Locks = { ["discord_presence"] = noAppId } };
        var (d, h, _, _) = OpenWithOwn(13, store);
        var comm = d.ExtrasOf(OwnOptionTab.Privacy);
        var t = h.T;
        Show(d, OwnOptionTab.Privacy);

        Assert.That(comm.Has("discord_presence"), Is.True);
        Assert.That(comm.Has("discord_hide_map"), Is.True);
        Assert.That(t.Selected["m_discordPresence"], Is.False);
        Assert.That(t.Selected["m_discordHideMap"], Is.False);
        Assert.That(t.Enabled["m_discordPresence"], Is.False);
        Assert.That(t.Enabled["m_discordHideMap"], Is.True);
        Assert.That(t.Text["m_discordPresenceNote"], Is.EqualTo(noAppId));

        t.Selected["m_discordPresence"] = true;   // greyed: ignored on save
        t.Selected["m_discordHideMap"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "discord_hide_map=True" }));
        Assert.That(comm.Value("discord_presence"), Is.False);
        Assert.That(comm.Value("discord_hide_map"), Is.True);
    }

    [Test]
    public void ExperimentalPageIncludesLosslessPngScreenshotOptionDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Screenshots);
        Show(d, OwnOptionTab.Screenshots);
        Assert.That(iface.Has("screenshot_png"), Is.True);
        Assert.That(iface.Value("screenshot_png"), Is.False, "default is JPEG (off)");
        Assert.That(h.T.Selected["m_screenshotPng"], Is.False);
        h.T.Selected["m_screenshotPng"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "screenshot_png=True" }));
        Assert.That(iface.Value("screenshot_png"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "screenshot_png=False" }));
    }

    [Test]
    public void ScreenshotsSectionHasDetailsMapNameAndShiftRows()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Screenshots);
        Show(d, OwnOptionTab.Screenshots);
        // off: the file and its name as before; Shift+screenshot hides the UI unless turned off
        Assert.That(iface.Value("screenshot_details"), Is.False);
        Assert.That(iface.Value("screenshot_map_name"), Is.False);
        Assert.That(iface.Value("screenshot_shift_no_ui"), Is.True);
        Assert.That(ExperimentalOptionPage.DefaultOf("screenshot_shift_no_ui"), Is.True);
        // the rows sit in the Screenshots section's one check run, after the PNG row
        var names = iface.Rows.Select(r => r.Kind == OwnRowKind.Line ? "-" : r.Name).ToList();
        int at = names.IndexOf("m_screenshotPng");
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        Assert.That(names.GetRange(at, 4), Is.EqualTo(new[] { "m_screenshotPng", "m_screenshotDetails", "m_screenshotMapName", "m_screenshotShiftNoUi" }));
        h.T.Selected["m_screenshotDetails"] = true;
        h.T.Selected["m_screenshotMapName"] = true;
        h.T.Selected["m_screenshotShiftNoUi"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "screenshot_details=True", "screenshot_map_name=True", "screenshot_shift_no_ui=False" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "screenshot_details=False", "screenshot_map_name=False", "screenshot_shift_no_ui=True" }));
        // the options search finds them by what they do
        foreach (var o in ExperimentalOptionPage.Options)
            if (o.Key is "screenshot_details") Assert.That(o.Note, Does.Contain("map").And.Contain("channel"));
    }

    [TestCase("talk_single_click", "m_talkSingleClick")]
    [TestCase("talk_fast", "m_talkFast")]
    public void WindowsPageNpcTalkOptionDefaultOffSavesAndResets(string key, string slot)
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Windows);
        Show(d, OwnOptionTab.Windows);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "NPC Talk" && s.Options.Any(o => o.Key == key)), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf(key), Is.EqualTo(OwnOptionTab.Windows));
        Assert.That(page.Has(key), Is.False, "an original tab's option, not the Experimental page's");
        Assert.That(iface.Has(key), Is.True);
        Assert.That(iface.Value(key), Is.False, "default off = the original talk");
        Assert.That(h.T.Selected[slot], Is.False);
        h.T.Selected[slot] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { key + "=True" }));
        Assert.That(iface.Value(key), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { key + "=False" }));
    }

    [Test]
    public void GamepadPadRadialOptionDefaultOnSavesAndResets()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var cam = d.ExtrasOf(OwnOptionTab.GamePad);
        Show(d, OwnOptionTab.GamePad);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Gamepad" && s.Options.Any(o => o.Key == "pad_radial")), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("pad_radial"), Is.EqualTo(OwnOptionTab.GamePad));
        Assert.That(page.Has("pad_radial"), Is.False, "a Gamepad page option, not the Experimental page's");
        Assert.That(cam.Value("pad_radial"), Is.True, "default on: the held left stick press is free outside the cursor mode");
        Assert.That(h.T.Selected["m_padRadial"], Is.True);
        Assert.That(ExperimentalOptionPage.Options.First(o => o.Key == "pad_radial").Note, Does.Contain("emotes").And.Contain("calls"),
            "the note carries the search words");
        h.T.Selected["m_padRadial"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "pad_radial=False" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "pad_radial=True" }));
    }

    [Test]
    public void ExperimentalPageIncludesOriginalRewardToastsInInterfaceGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Interface);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Display" && s.Options.Any(o => o.Key == "original_reward_toasts")), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("original_reward_toasts"), Is.EqualTo(OwnOptionTab.Interface));
        Assert.That(page.Has("original_reward_toasts"), Is.False);
        Assert.That(iface.Has("original_reward_toasts"), Is.True);
        Assert.That(iface.Value("original_reward_toasts"), Is.False, "default off = repeats count up and toasts follow sooner");
        Assert.That(h.T.Selected["m_originalRewardToasts"], Is.False);
        h.T.Selected["m_originalRewardToasts"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_reward_toasts=True" }));
        Assert.That(iface.Value("original_reward_toasts"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_reward_toasts=False" }));
    }

    [Test]
    public void InterfaceTabOriginalInventoryWindowDefaultsOffSavesAndResets()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Interface);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(ExperimentalOptionPage.DefaultOf("original_inventory"), Is.False, "off is the window drawn without the movie");
        Assert.That(page.Has("original_inventory"), Is.False);
        Assert.That(iface.Value("original_inventory"), Is.False);
        h.T.Selected["m_originalInventory"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_inventory=True" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_inventory=False" }));
    }

    [Test]
    public void ExperimentalPageIncludesMesoPickupSumInCombatGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var battle = d.ExtrasOf(OwnOptionTab.Battle);
        d.Call("OnOpenTab", 4);
        d.Call("OnTabInit", 4);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Damage text" && s.Options.Any(o => o.Key == "meso_pickup_sum")), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("meso_pickup_sum"), Is.EqualTo(OwnOptionTab.Battle));
        Assert.That(page.Has("meso_pickup_sum"), Is.False);
        Assert.That(battle.Has("meso_pickup_sum"), Is.True);
        Assert.That(battle.Value("meso_pickup_sum"), Is.False, "default off = one number per pickup, as the original");
        Assert.That(h.T.Selected["m_mesoPickupSum"], Is.False);
        h.T.Selected["m_mesoPickupSum"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "meso_pickup_sum=True" }));
        Assert.That(battle.Value("meso_pickup_sum"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "meso_pickup_sum=False" }));
    }

    [Test]
    public void ExperimentalPageIncludesOriginalHitShakeInCombatGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var battle = d.ExtrasOf(OwnOptionTab.Combat);
        Show(d, OwnOptionTab.Combat);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Combat" && s.Options.Any(o => o.Key == "original_hit_shake")), Is.True);
        Assert.That(battle.Has("original_hit_shake"), Is.True);
        Assert.That(battle.Value("original_hit_shake"), Is.False, "default off = framerate-independent damped shake on");
        Assert.That(h.T.Selected["m_originalHitShake"], Is.False);
        h.T.Selected["m_originalHitShake"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_hit_shake=True" }));
        Assert.That(battle.Value("original_hit_shake"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "original_hit_shake=False" }));
    }

    [Test]
    public void ExperimentalPageIncludesClassicSystemBannersInInterfaceGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Interface);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Display" && s.Options.Any(o => o.Key == "classic_system_banners")), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("classic_system_banners"), Is.EqualTo(OwnOptionTab.Interface));
        Assert.That(page.Has("classic_system_banners"), Is.False);
        Assert.That(iface.Has("classic_system_banners"), Is.True);
        Assert.That(iface.Value("classic_system_banners"), Is.False, "default off = enhanced banners active");
        Assert.That(h.T.Selected["m_classicSystemBanners"], Is.False);
        h.T.Selected["m_classicSystemBanners"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "classic_system_banners=True" }));
        Assert.That(iface.Value("classic_system_banners"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "classic_system_banners=False" }));
    }

    [TestCase(true, TestName = "MenuButtonLabelsRowDefaultsToDataSet(KMS data: on)")]
    [TestCase(false, TestName = "MenuButtonLabelsRowDefaultsToDataSet(GMS2 data: off)")]
    public void MenuButtonLabelsRowDefaultsToDataSet(bool dataShowsLabels)
    {
        // "Show button labels" sits with the other display rows on the Interface tab; until the player picks a value the
        // row shows what the loaded data set does (feature MainMenuText), and Reset goes back to that, not to a fixed value
        var store = new Store();
        store.Defaults["menu_button_labels"] = dataShowsLabels;
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Interface);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Display" && s.Options.Any(o => o.Key == "menu_button_labels" && o.Label == "Show button labels")), Is.True);
        Assert.That(page.Has("menu_button_labels"), Is.False);
        Assert.That(iface.Has("menu_button_labels"), Is.True);
        Assert.That(h.T.Selected["m_menuButtonLabels"], Is.EqualTo(dataShowsLabels));
        h.T.Selected["m_menuButtonLabels"] = !dataShowsLabels;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { $"menu_button_labels={!dataShowsLabels}" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { $"menu_button_labels={dataShowsLabels}" }), "Reset restores the data set's value");
    }

    [Test]
    public void CameraTabIncludesQuickPropFadeDefaultOn()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var page = d.ExtrasOf(OwnOptionTab.Camera);
        d.Call("OnOpenTab", 1);
        d.Call("OnTabInit", 1);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Camera" && s.Options.Any(o => o.Key == "quick_prop_fade")), Is.True);
        Assert.That(page.Has("quick_prop_fade"), Is.True);
        Assert.That(page.Value("quick_prop_fade"), Is.True, "default on = the quick see-through fade; off = the original's 300 ms test and fades");
        Assert.That(h.T.Selected["m_quickPropFade"], Is.True);
        h.T.Selected["m_quickPropFade"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "quick_prop_fade=False" }));
        Assert.That(page.Value("quick_prop_fade"), Is.False);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "quick_prop_fade=True" }));
    }

    [Test]
    public void CameraTabIncludesSmoothCameraSwitchOnAndSmoothCutsOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var page = d.ExtrasOf(OwnOptionTab.Camera);
        d.Call("OnOpenTab", 1);
        d.Call("OnTabInit", 1);
        var camera = ExperimentalOptionPage.Sections.Single(s => s.Header == "Camera");
        Assert.That(camera.Options.Any(o => o.Key == "smooth_camera_switch"), Is.True);
        Assert.That(camera.Options.Any(o => o.Key == "smooth_camera_cuts"), Is.True);
        Assert.That(page.Value("smooth_camera_switch"), Is.True, "default on = no edge flicker and the boss blend; off = the original's switches");
        Assert.That(page.Value("smooth_camera_cuts"), Is.False, "default off = the original's cut back to the follow camera");
        Assert.That(h.T.Selected["m_smoothCameraSwitch"], Is.True);
        Assert.That(h.T.Selected["m_smoothCameraCuts"], Is.False);
        h.T.Selected["m_smoothCameraSwitch"] = false;
        h.T.Selected["m_smoothCameraCuts"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "smooth_camera_switch=False", "smooth_camera_cuts=True" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { "smooth_camera_switch=True", "smooth_camera_cuts=False" }));
    }

    [Test]
    public void CameraTabIncludesMountGlideCameraDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var page = d.ExtrasOf(OwnOptionTab.Camera);
        d.Call("OnOpenTab", 1);
        d.Call("OnTabInit", 1);
        var camera = ExperimentalOptionPage.Sections.Single(s => s.Header == "Camera");
        Assert.That(camera.Options.Any(o => o.Key == "mount_glide_camera"), Is.True);
        Assert.That(page.Value("mount_glide_camera"), Is.False, "default off = the original's framing on mounts and glides");
        Assert.That(h.T.Selected["m_mountGlideCamera"], Is.False);
        h.T.Selected["m_mountGlideCamera"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "mount_glide_camera=True" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "mount_glide_camera=False" }));
    }

    [Test]
    public void WindowsPageIncludesWindowDragMotionAndScrollOptionsWithClassicDefaults()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Windows);
        Show(d, OwnOptionTab.Windows);

        Assert.That(ExperimentalOptionPage.TabOf("window_edge_snap"), Is.EqualTo(OwnOptionTab.Windows));
        Assert.That(ExperimentalOptionPage.TabOf(WindowMotionOptions.Key), Is.EqualTo(OwnOptionTab.Windows));
        Assert.That(ExperimentalOptionPage.TabOf(UiScrollOptions.Key), Is.EqualTo(OwnOptionTab.Windows));
        Assert.That(page.Has("window_edge_snap"), Is.False);
        Assert.That(page.Has(WindowMotionOptions.Key), Is.False);
        Assert.That(page.Has(UiScrollOptions.Key), Is.False);
        Assert.That(iface.Has("window_edge_snap"), Is.True);
        Assert.That(iface.HasChoice(WindowMotionOptions.Key), Is.True);
        Assert.That(iface.HasChoice(UiScrollOptions.Key), Is.True);
        Assert.That(iface.Has("classic_system_banners"), Is.False, "stays on Interface");

        Assert.That(iface.Value("window_edge_snap"), Is.False);
        Assert.That(iface.ChoiceValue(WindowMotionOptions.Key), Is.EqualTo(0));
        Assert.That(iface.ChoiceValue(UiScrollOptions.Key), Is.EqualTo(0));
        Assert.That(h.T.Selected["m_windowEdgeSnap"], Is.False);
        Assert.That(h.T.GetSelectedIndex("m_windowAnimation"), Is.EqualTo(0));
        Assert.That(h.T.GetSelectedIndex("m_uiScrollSpeed"), Is.EqualTo(0));

        h.T.Selected["m_windowEdgeSnap"] = true;
        h.T.SetSelectedIndex("m_windowAnimation", 2);
        h.T.SetSelectedIndex("m_uiScrollSpeed", 3);
        d.Call("OnSave");
        Assert.That(iface.Value("window_edge_snap"), Is.True);
        Assert.That(iface.ChoiceValue(WindowMotionOptions.Key), Is.EqualTo(2));
        Assert.That(iface.ChoiceValue(UiScrollOptions.Key), Is.EqualTo(3));

        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(iface.Value("window_edge_snap"), Is.False);
        Assert.That(iface.ChoiceValue(WindowMotionOptions.Key), Is.EqualTo(0));
        Assert.That(iface.ChoiceValue(UiScrollOptions.Key), Is.EqualTo(0));
    }

    [Test]
    public void SoundTabShorterPauseBetweenSongsDefaultsOffSavesAndResets()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var sound = d.ExtrasOf(OwnOptionTab.Sound);
        d.Call("OnOpenTab", 7);
        d.Call("OnTabInit", 7);

        Assert.That(ExperimentalOptionPage.DefaultOf("music_short_pause"), Is.False, "off is the client's pause");
        Assert.That(page.Has("music_short_pause"), Is.False);
        Assert.That(sound.Value("music_short_pause"), Is.False);
        Assert.That(h.T.Selected["m_musicShortPause"], Is.False);

        h.T.Selected["m_musicShortPause"] = true;
        d.Call("OnSave");
        Assert.That(sound.Value("music_short_pause"), Is.True);

        d.ResetPages(0);
        d.Call("OnSave");
        Assert.That(sound.Value("music_short_pause"), Is.False);
    }

    [Test]
    public void SoundOutputPageHeadphoneSpatialAudioDefaultsOffAndSaves()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var sound = d.ExtrasOf(OwnOptionTab.SoundOutput);
        int tab = d.MovieIndexOf(d.PageOf(OwnOptionTab.SoundOutput));
        d.Call("OnOpenTab", tab);
        d.Call("OnTabInit", tab);

        Assert.That(ExperimentalOptionPage.TabOf("headphone_spatial_audio"), Is.EqualTo(OwnOptionTab.SoundOutput));
        Assert.That(page.Has("headphone_spatial_audio"), Is.False, "headphone_spatial_audio belongs on the Output page, not Experimental");
        Assert.That(sound.Has("headphone_spatial_audio"), Is.True);
        Assert.That(sound.Value("headphone_spatial_audio"), Is.False);
        Assert.That(h.T.Selected["m_headphoneSpatialAudio"], Is.False);

        h.T.Selected["m_headphoneSpatialAudio"] = true;
        d.Call("OnSave");
        Assert.That(sound.Value("headphone_spatial_audio"), Is.True);

        d.ResetPages(0);
        d.Call("OnSave");
        Assert.That(sound.Value("headphone_spatial_audio"), Is.False);
    }

    /// <summary>Two pages of ours (Accessibility, then Lighting) take the next movie indices; every client page
    /// keeps its index and the movie list maps past both.</summary>
    [Test]
    public void TwoOwnPagesTakeConsecutiveIndicesAndClientPagesKeepTheirs()
    {
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        var store = new Store();
        var acc = new AccessibilityOptionPage(store);
        var exp = LightingPage(store);
        d.AddOwnPage(acc);
        d.AddOwnPage(exp);
        d.OnLoadComplete();
        Assert.That(h.Log.Where(l => l.StartsWith("owntab ", StringComparison.Ordinal)), Is.EqualTo(new[] { "owntab Lighting", "owntab Accessibility" }),
            "the side-list entry first, then the top button");
        Assert.That(d.OwnIndexOf(exp.Id), Is.EqualTo(13));
        Assert.That(d.OwnIndexOf(AccessibilityOptionPage.Key), Is.EqualTo(14));
        Assert.That(d.IsOwnIndex(13) && d.IsOwnIndex(14) && !d.IsOwnIndex(12), Is.True);
        Assert.That(d.GetPageByIndex(13), Is.SameAs(exp));
        Assert.That(d.GetPageByIndex(14), Is.SameAs(acc));
        Assert.That(d.GetPageByIndex(2), Is.InstanceOf<InterfaceOptionPage>());
        Assert.That(d.GetPageByIndex(12), Is.Not.Null.And.Not.SameAs(acc).And.Not.SameAs(exp));

        var (d1, _, _, _) = OpenWithLighting(13);
        for (int i = 0; i < 13; i++)
            Assert.That(d.GetPageByIndex(i)?.Id, Is.EqualTo(d1.GetPageByIndex(i)?.Id), $"client page at movie index {i}");

        var d2 = new GameOptionDialog(new FakeHost());
        d2.AddOwnPage(new AccessibilityOptionPage(new Store()));
        Assert.That(() => d2.AddOwnPage(new AccessibilityOptionPage(new Store())), Throws.Exception, "one page per key");
    }

    [Test]
    public void MovementAndGamepadPagesIncludeTheirOptionsDefaultOff()
    {
        var store = new Store();
        var (d, h, page, _) = OpenWithOwn(13, store);
        var iface = d.ExtrasOf(OwnOptionTab.Interface);
        var cam = d.ExtrasOf(OwnOptionTab.Camera);
        var keys = new[]
        {
            (MovementOptions.OppositeKeysLastWinsKey, "m_oppositeKeysLastWins", "Movement", OwnOptionTab.Movement),
            (MovementOptions.CrispDiagonalReleaseKey, "m_crispDiagonalRelease", "Movement", OwnOptionTab.Movement),
            (MovementOptions.OriginalStickDeadzoneKey, "m_originalStickDeadzone", "Gamepad", OwnOptionTab.GamePad),
        };
        foreach (var (key, ctrl, header, tab) in keys)
        {
            if (d.Tab != d.MovieIndexOf(d.PageOf(tab)))
            {
                d.Call("OnCloseTab");
                Show(d, tab);
            }
            var x = d.ExtrasOf(tab);
            Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == header && s.Options.Any(o => o.Key == key)), Is.True, key);
            Assert.That(ExperimentalOptionPage.TabOf(key), Is.EqualTo(tab), key);
            Assert.That(page.Has(key), Is.False, $"{key} must not live on Experimental");
            Assert.That(iface.Has(key), Is.False, $"{key} left Interface");
            Assert.That(cam.Has(key), Is.False, $"{key} left Camera");
            Assert.That(x.Has(key), Is.True, $"{key} must live on {tab}");
            Assert.That(x.Value(key), Is.False, $"{key} defaults off");
            Assert.That(h.T.Selected[ctrl], Is.False, ctrl);
            h.T.Selected[ctrl] = true;
        }
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[]
        {
            $"{MovementOptions.OppositeKeysLastWinsKey}=True",
            $"{MovementOptions.CrispDiagonalReleaseKey}=True",
            $"{MovementOptions.OriginalStickDeadzoneKey}=True",
        }));
        store.Saves.Clear();
        d.ResetPages(0);

        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[]
        {
            $"{MovementOptions.OppositeKeysLastWinsKey}=False",
            $"{MovementOptions.CrispDiagonalReleaseKey}=False",
            $"{MovementOptions.OriginalStickDeadzoneKey}=False",
        }));
    }

    [Test]
    public void ExperimentalPageIncludesInstantHitFeedbackInCombatGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var battle = d.ExtrasOf(OwnOptionTab.Combat);
        Show(d, OwnOptionTab.Combat);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Combat" && s.Options.Any(o => o.Key == "instant_hit_feedback")), Is.True);
        Assert.That(battle.Has("instant_hit_feedback"), Is.True);
        Assert.That(battle.Value("instant_hit_feedback"), Is.False, "default off = the hit feedback waits for the server's reply, as in the original");
        Assert.That(h.T.Selected["m_instantHitFeedback"], Is.False);
        h.T.Selected["m_instantHitFeedback"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "instant_hit_feedback=True" }));
        Assert.That(battle.Value("instant_hit_feedback"), Is.True);
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "instant_hit_feedback=False" }));
    }

    /// <summary>The Movement section's stair snap is on by default (a feel fix with no reach or timing gain); off is the
    /// original's walk, which leaves the ground on most steps down.</summary>
    [Test]
    public void MovementPageIncludesGroundSnapInMovementGroupDefaultOn()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var cam = d.ExtrasOf(OwnOptionTab.Movement);
        Show(d, OwnOptionTab.Movement);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Movement" && s.Options.Any(o => o.Key == "ground_snap")), Is.True);
        Assert.That(ExperimentalOptionPage.DefaultOf("ground_snap"), Is.True);
        Assert.That(cam.Has("ground_snap"), Is.True);
        Assert.That(cam.Value("ground_snap"), Is.True);
        Assert.That(h.T.Selected["m_groundSnap"], Is.True);
        h.T.Selected["m_groundSnap"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "ground_snap=False" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "ground_snap=True" }));
    }

    /// <summary>The Movement section's ceiling bump is off by default: off is the original, where a jump under a low ceiling
    /// presses on it until the curve's apex time.</summary>
    [Test]
    public void MovementPageIncludesCeilingBumpInMovementGroupDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var cam = d.ExtrasOf(OwnOptionTab.Movement);
        Show(d, OwnOptionTab.Movement);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Movement" && s.Options.Any(o => o.Key == "ceiling_bump")), Is.True);
        Assert.That(ExperimentalOptionPage.DefaultOf("ceiling_bump"), Is.False);
        Assert.That(cam.Has("ceiling_bump"), Is.True);
        Assert.That(cam.Value("ceiling_bump"), Is.False);
        Assert.That(h.T.Selected["m_ceilingBump"], Is.False);
        h.T.Selected["m_ceilingBump"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "ceiling_bump=True" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "ceiling_bump=False" }));
    }

    /// <summary>The Movement section's stair smoothing is on by default (visual only: the body and its collision are
    /// untouched); off is the original, where the model jumps each step's height in one frame.</summary>
    [Test]
    public void MovementPageIncludesStairSmoothInMovementGroupDefaultOn()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var cam = d.ExtrasOf(OwnOptionTab.Movement);
        Show(d, OwnOptionTab.Movement);
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Movement" && s.Options.Any(o => o.Key == "stair_smooth")), Is.True);
        Assert.That(ExperimentalOptionPage.DefaultOf("stair_smooth"), Is.True);
        Assert.That(cam.Has("stair_smooth"), Is.True);
        Assert.That(cam.Value("stair_smooth"), Is.True);
        Assert.That(h.T.Selected["m_stairSmooth"], Is.True);
        h.T.Selected["m_stairSmooth"] = false;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "stair_smooth=False" }));
        store.Saves.Clear();
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { "stair_smooth=True" }));
    }

    [Test]
    public void ExperimentalPageIncludesCombatQuickslotCuesOptionDefaultOff()
    {
        var store = new Store();
        var (d, h, _, _) = OpenWithOwn(13, store);
        var battle = d.ExtrasOf(OwnOptionTab.Combat);
        Show(d, OwnOptionTab.Combat);
        Assert.That(battle.Has(CombatOptions.QuickslotUnusableCuesKey), Is.True);
        Assert.That(battle.Value(CombatOptions.QuickslotUnusableCuesKey), Is.False, "default is original flat gray");
        Assert.That(h.T.Selected["m_quickslotUnusableCues"], Is.False);
        Assert.That(SectionRows(battle.Rows, OwnOptionTab.Combat, "Combat").Any(r => r.Name == "m_quickslotUnusableCues"), Is.True);
        h.T.Selected["m_quickslotUnusableCues"] = true;
        d.Call("OnSave");
        Assert.That(store.Saves, Is.EqualTo(new[] { $"{CombatOptions.QuickslotUnusableCuesKey}=True" }));
        Assert.That(battle.Value(CombatOptions.QuickslotUnusableCuesKey), Is.True);
    }

    static (GameOptionDialog, FakeHost) Open(FakeHost h = null)
    {
        h ??= new FakeHost();
        var d = new GameOptionDialog(h);
        d.OnLoadComplete();
        return (d, h);
    }

    static GraphicOptionPage ShowGraphics(GameOptionDialog d)
    {
        d.Call("OnOpenTab", 6);
        d.Call("OnTabInit", 6);
        return (GraphicOptionPage)d.GetPageByIndex(6);
    }

    static readonly GameOptionLocale.Row NaRow = new("NA", new[] { "en", "de", "pt" }, new[] { "na" }, new[] { "en" });
    static readonly GameOptionLocale.Row CnRow = new("CN", new[] { "cn" }, new[] { "cn" }, new[] { "cn", "kr" });

    static LanguageOptionPage ShowLanguage(GameOptionDialog d)
    {
        d.Call("OnOpenTab", 12);
        d.Call("OnTabInit", 12);
        return (LanguageOptionPage)d.Page(14);
    }

    [Test]
    public void LanguagePageFillsFromTheLocaleRow()
    {
        var h = new FakeHost { Region = 2, LocaleData = NaRow };
        h.Opt.ConnectOption.Region = "";
        h.Opt.LanguageOption.LanguageIndex = 5;   // DE
        var (d, _) = Open(h);
        ShowLanguage(d);
        Assert.That(h.T.Items["m_languageSelect"], Is.EqualTo(new[]
        {
            ("s_gameoption_language_en", 2), ("s_gameoption_language_de", 5), ("s_gameoption_language_pt", 6),
        }));
        Assert.That(h.T.MenuRows["m_languageSelect"], Is.EqualTo(3));
        Assert.That(h.T.Enabled.ContainsKey("m_languageSelect"), Is.False, "three rows stay enabled");
        Assert.That(h.T.Index["m_languageSelect"], Is.EqualTo(1), "DE selected");
        Assert.That(h.T.Items["m_regionSelect"], Is.EqualTo(new[] { ("s_gameoption_region_stage", 0) }), "NA: the connect region, stage when empty");
        Assert.That(h.T.Enabled["m_regionSelect"], Is.False);
        Assert.That(h.T.Enabled["m_voiceSelect"], Is.False, "one voice row disables the list");
        Assert.That(d.IsNoPageChanged(), Is.True);
    }

    [Test]
    public void LanguageChangeAsksForARestart()
    {
        var h = new FakeHost { Region = 2, LocaleData = NaRow, RunningVoice = 2 };
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        h.T.Index["m_languageSelect"] = 2;   // PT
        p.ReadControls();
        Assert.That(p.HasChanges(), Is.EqualTo(1));
        p.Save();
        Assert.That(h.Log, Does.Contain("text s_gameoption_voice_select_restart"));
        Assert.That(h.Opt.LanguageOption.LanguageIndex, Is.EqualTo(6));
    }

    [Test]
    public void LanguageChangeGoesToTheHostAfterTheStore()
    {
        var h = new FakeHost { Region = 2, LocaleData = NaRow, RunningVoice = 2, Switch = LanguageSwitch.Now };
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        h.T.Index["m_languageSelect"] = 2;   // PT
        p.ReadControls();
        p.Save();
        Assert.That(h.Switched, Is.EqualTo(new[] { 6 }), "one switch, to the chosen language");
        Assert.That(h.Opt.LanguageOption.LanguageIndex, Is.EqualTo(6), "stored");
        Assert.That(h.Log.Where(l => l.StartsWith("text ", StringComparison.Ordinal)), Is.Empty, "switched at once: no restart notice");
    }

    [Test]
    public void LanguageSwitchAtTheNextSceneSaysSo()
    {
        var h = new FakeHost { Region = 2, LocaleData = NaRow, RunningVoice = 2, Switch = LanguageSwitch.NextScene };
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        h.T.Index["m_languageSelect"] = 1;   // DE
        p.ReadControls();
        p.Save();
        Assert.That(Ms2.Formats.World.GameStrings.OwnFlashText.ContainsKey(LanguageOptionPage.LanguageNextSceneKey),
            "the notice is one of our own keys (translation file, docs/translations.md)");
        string own = ((IGameOptionDialogHost)h).OwnText(LanguageOptionPage.LanguageNextSceneKey);
        Assert.That(own, Is.Not.EqualTo(LanguageOptionPage.LanguageNextSceneKey).And.Not.Empty, "our English for the notice");
        Assert.That(h.Log.Where(l => l.StartsWith("text ", StringComparison.Ordinal)), Is.EqualTo(new[] { "text " + own }), "one notice, ours");
        Assert.That(h.Log, Does.Not.Contain("text s_gameoption_voice_select_restart"));
    }

    [Test]
    public void AVoiceChangeStillAsksForARestartWhenTheLanguageSwitches()
    {
        var h = new FakeHost { Region = 3, LocaleData = CnRow, RunningVoice = 3, Switch = LanguageSwitch.Now };
        h.Opt.LanguageOption.LanguageIndex = 3;
        h.Opt.LanguageOption.VoiceIndex = 3;
        h.Files.UnionWith(LanguageOptionPage.KorVoiceFiles);
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        h.T.Index["m_voiceSelect"] = 1;   // kr, its sound files there
        p.ReadControls();
        p.Save();
        Assert.That(h.Switched, Is.Empty, "the language did not change");
        Assert.That(h.Log, Does.Contain("text s_gameoption_voice_select_restart"), "the voice needs the restart");
        Assert.That(h.Opt.LanguageOption.VoiceIndex, Is.EqualTo(0));
    }

    [Test]
    public void AnUnchangedLanguageIsNotSwitched()
    {
        var h = new FakeHost { Region = 2, LocaleData = NaRow, RunningVoice = 2, Switch = LanguageSwitch.Now };
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        p.ReadControls();
        p.Save();
        Assert.That(h.Switched, Is.Empty);
        Assert.That(h.Log.Where(l => l.StartsWith("text ", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public void ChinaKoreanVoiceNeedsItsSoundFiles()
    {
        var h = new FakeHost { Region = 3, LocaleData = CnRow, RunningVoice = 3 };
        h.Opt.LanguageOption.LanguageIndex = 3;
        h.Opt.LanguageOption.VoiceIndex = 3;
        var (d, _) = Open(h);
        var p = ShowLanguage(d);
        h.T.Index["m_voiceSelect"] = 1;   // kr
        p.ReadControls();
        p.Save();
        Assert.That(h.Log, Does.Contain("text s_gameoption_voice_select_warning"));
        Assert.That(h.Log, Does.Not.Contain("text s_gameoption_voice_select_restart"));
        Assert.That(h.Opt.LanguageOption.VoiceIndex, Is.EqualTo(3), "the missing voice goes back");
        Assert.That(h.T.Index["m_voiceSelect"], Is.EqualTo(3), "the client selects the voice enum as the row index");
    }

    sealed class FakeKeys : IKeyTable
    {
        public IReadOnlyList<KeySetting> GetSettingList(int c) => c == 9
            ? new[] { new KeySetting(200001, 2, 0, 0, 0), new KeySetting(0x49409, 2, 0, 1, 0) } : null;
        public int FindKeyByActionAndPriority(long a, int p) => a == 200001 && p == 0 ? 0x26 : 0;
        public string GetKeyName(int k) => k == 0 ? "" : "k" + k;
        public string ActionName(long a) => "a" + a;
    }

    [Test]
    public void InputPageListsItsCategory()
    {
        var h = new FakeHost { Keys = new FakeKeys() };
        var (d, _) = Open(h);
        d.Call("OnOpenTab", 8);
        d.Call("OnTabInit", 8);
        Assert.That(h.T.KeyRows[8], Is.EqualTo(new[]
        {
            new KeyRow("a200001", "200001", "k38", "", "", true, true, true, 0),
            new KeyRow("a300041", 0x49409, "", "k1", "", true, false, true, 0),
        }), "page 9 is tab type 8: its category's rows; 0x49409 shows key 1 second and keeps an int keyGUID");
        d.Call("OnSelectCategory", 8.0);
        Assert.That(h.T.KeyRows[8].Count, Is.EqualTo(2));
    }

    [Test]
    public void PagesAreTypedInCreationOrder()
    {
        var d = new GameOptionDialog(new FakeHost());
        Assert.That(d.Pages.Select(p => p.Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 13, 14, 16 }));
        Assert.That(d.Page(14).Type, Is.EqualTo(12), "no game pad pages: the language page is the 12th");
        Assert.That(d.GetPageByIndex(8).Id, Is.EqualTo(9));
        var h = new FakeHost();
        h.Features.UnionWith(new[] { 0xb5, 0x117 });
        d = new GameOptionDialog(h);
        Assert.That(d.Pages.Select(p => p.Id), Is.EqualTo(Enumerable.Range(1, 16)), "the map order is the key order");
        Assert.That(d.Page(15).Type, Is.EqualTo(16), "created last");
    }

    [Test]
    public void LoadCompleteInitialisesTheMovie()
    {
        var h = new FakeHost { Build = 0x31 };
        var (d, _) = Open(h);
        Assert.That(d.Page(16), Is.Null, "an old build has no account page");
        Assert.That(h.Log, Is.EqualTo(new[] { "initData(en,0,0)", "setTabComponent(1,False,False)" }));
        Assert.That(d.Tab, Is.EqualTo(1));
        Assert.That(d.Pages.All(p => p.Enabled && p.Pending && !p.Active), Is.True);
    }

    [Test]
    public void SimpleModeOpensGraphics()
    {
        var h = new FakeHost { Scene = 0x6200009 };
        var (d, _) = Open(h);
        Assert.That(d.Simple, Is.True);
        Assert.That(d.Tab, Is.EqualTo(6));
        Assert.That(h.Log, Does.Contain("setTabComponent(6,True,False)"));
        Assert.That(d.Pages.Where(p => p.Enabled).Select(p => p.Type), Is.EqualTo(new[] { 6, 7 }), "type 0xe does not exist here");
        d.Close();
        Assert.That((d.Simple, d.Tab), Is.EqualTo((false, 1)));
    }

    [Test]
    public void TheGraphicsTabFillsOnTabInit()
    {
        var (d, h) = Open();
        h.Opt.GraphicOption.Width = 1280;
        h.Opt.GraphicOption.Height = 720;
        d.ApplySimpleMode();   // the open refresh copies the stored option again
        d.Call("OnOpenTab", 6);
        Assert.That(h.T.Rows, Is.Null, "not filled before the tab's movie says it is ready");
        var g = ShowGraphics(d);
        Assert.That(g.Active, Is.True);
        Assert.That(h.T.Rows.Select(r => (r.ModeId, r.Label)), Is.EqualTo(new[]
        {
            (1, "#30f:1024,768,4,3"), (2, "#310:1280,720,16,9"), (0, "#310:1920,1080,16,9"),
        }), "usable modes sorted by size, the mode index as modeid");
        Assert.That(h.T.RowSelected, Is.EqualTo(1));
        Assert.That(h.T.Selected["m_screenModeWindow"], Is.True);
        Assert.That(h.T.Selected["m_screenModeFullWindow"], Is.False);
        Assert.That(h.T.Index["m_shadow"], Is.EqualTo(1), "shadow level 2 is the middle row");
        Assert.That(h.T.Text["m_devicename"], Is.EqualTo("GPU"));
    }

    /// <summary>
    /// The screen mode radio shows the window's mode (CGameOptionGraphicDefault::vfunc_6, gameoption.cpp:1064-1077, reads
    /// the option, which in the client is always the window): a stored full window at 1920 x 1080 with the game in a
    /// 1280 x 720 window shows the window radio and the 1280 x 720 row once the window is taken into the option.
    /// </summary>
    [Test]
    public void TheScreenModeRadioShowsTheWindow()
    {
        var h = new FakeHost();
        var g = h.Opt.GraphicOption;
        g.ScreenMode = 2; g.ResolutionIndex = 0; g.Width = 1920; g.Height = 1080;
        h.M.Adopt(g, new WindowRequest(false, false, 1280, 720));
        var (d, _) = Open(h);
        d.Call("OnOpenTab", 6);
        ShowGraphics(d);
        Assert.That((h.T.Selected["m_screenModeWindow"], h.T.Selected["m_screenModeFullWindow"]), Is.EqualTo((true, false)));
        Assert.That(h.T.Rows[h.T.RowSelected].Label, Does.Contain("1280,720"));
        Assert.That((g.ScreenMode, g.ResolutionIndex, g.Width, g.Height), Is.EqualTo((1, 2, 1280, 720)));
        h.M.Adopt(g, new WindowRequest(true, true, 1920, 1080));
        Assert.That((g.ScreenMode, g.ResolutionIndex), Is.EqualTo((2, 0)), "a full window");
        h.M.Adopt(g, new WindowRequest(true, false, 1280, 720));
        Assert.That(g.ScreenMode, Is.EqualTo(0), "full screen: neither radio is set by the fill");
        h.M.Adopt(g, new WindowRequest(false, false, 1366, 768));
        Assert.That((g.ScreenMode, g.ResolutionIndex, g.Width, g.Height), Is.EqualTo((1, 2, 1366, 768)), "a size with no row: the size alone");
    }

    [Test]
    public void DisplayQualityFollowsOnlyAfterTheFill()
    {
        var (d, h) = Open();
        var g = (GraphicOptionPage)d.GetPageByIndex(6);
        d.OpenTab(6);
        d.Call("onDisplayQuality", 3);
        Assert.That(h.T.Selected.ContainsKey("m_hdr"), Is.False, "ignored until the page is filled");
        d.Call("OnTabInit", 6);
        d.Call("onDisplayQuality", 0);
        Assert.That((h.T.Selected["m_hdr"], h.T.Index["m_shadow"], h.T.Values["m_effectStep"]), Is.EqualTo((false, 0, 1f)));
        Assert.That(h.Log, Does.Not.Contain("notice 84d"));
        d.Call("onDisplayQuality", 2);
        Assert.That(h.Log, Does.Contain("notice 84d"), "above the benchmark level 1");
        h.Log.Clear();
        d.Call("onDisplayQuality", 3);
        Assert.That(h.Log, Does.Not.Contain("notice 84d"), "the stored quality 3 does not warn");
        Assert.That((h.T.Selected["m_hdr"], h.T.Index["m_shadow"]), Is.EqualTo((true, 2)));
    }

    [Test]
    public void SaveSwitchesTheWindowAndStores()
    {
        var (d, h) = Open();
        ShowGraphics(d);
        h.T.Resolution = 0;                         // 1920 x 1080
        h.T.Selected["m_screenModeWindow"] = false;
        h.T.Selected["m_screenModeFullWindow"] = true;
        h.T.Selected["m_vsync"] = false;
        h.T.Index["m_shadow"] = 2;
        d.Call("OnSave");
        Assert.That(h.Windows, Is.EqualTo(new[] { new WindowRequest(false, true, 1920, 1080) }));
        var g = h.Opt.GraphicOption;
        Assert.That((g.ScreenMode, g.ResolutionIndex, g.Width, g.Height, g.Vsync, g.ShadowLevel), Is.EqualTo((2, 0, 1920, 1080, false, 3)));
        Assert.That(h.Log.SkipWhile(l => !l.StartsWith("shadow")), Is.EqualTo(new[] { "shadow 3", "vsync False", "fps False", "instrument", "savechar", "save", "uiscale 1",
                $"timedbox 15 {GraphicOptionPage.KeepDisplayQuestion}", "buddy" }),
            "shadow and vsync apply live with no restart notice; the file is written after every page saved; the switched window asks to be kept");
        h.Windows.Clear();
        d.OnSave();
        Assert.That(h.Windows, Is.Empty, "unchanged mode and row do not switch");
    }

    static (GraphicOptionPage Page, GameOption.Graphic Before) SaveWindowedSwitch(GameOptionDialog d, FakeHost h)
    {
        var page = ShowGraphics(d);
        var before = h.Opt.GraphicOption.Clone();
        h.T.Resolution = 2;                         // 1280 x 720
        h.T.Selected["m_screenModeWindow"] = true;
        h.T.Selected["m_screenModeFullWindow"] = false;
        d.Call("OnSave");
        return (page, before);
    }

    /// <summary>Options replaced from outside (a settings import): an open dialog closes, its unsaved changes are dropped and
    /// a display question still open no longer puts the old window back over the new options.</summary>
    [Test]
    public void CloseForReloadLeavesNothingOldToSave()
    {
        var (d, h) = Open();
        var (page, _) = SaveWindowedSwitch(d, h);
        Assume.That(page.PendingRevert, Is.Not.Null);
        h.Log.Clear();
        h.Windows.Clear();

        var pending = page.PendingRevert;
        Assert.That(d.CloseForReload(), Is.EqualTo(pending), "the display the player last confirmed");
        Assert.That(d.CloseForReload(), Is.Null);
        Assert.That(h.Log, Does.Contain("close"));
        h.Opt = new GameOption(2);
        h.Opt.GraphicOption.ScreenMode = 1;
        h.Opt.GraphicOption.Brightness = 7;
        h.Log.Clear();
        page.Answer(GraphicOptionPage.KeepDisplayTag, 1);
        Assert.That(page.PendingRevert, Is.Null);
        Assert.That(h.Windows, Is.Empty, "the question's no changes nothing");
        Assert.That(h.Log, Does.Not.Contain("save"));
        Assert.That(h.Opt.GraphicOption.Brightness, Is.EqualTo(7));
    }

    [Test]
    public void DisplaySwitchAsksToKeepAndNoRevertsIt()
    {
        var (d, h) = Open();
        var (page, before) = SaveWindowedSwitch(d, h);
        Assume.That((before.ScreenMode, before.ResolutionIndex), Is.Not.EqualTo((1, 2)), "the fake host starts in another mode");
        Assert.That(h.Windows, Is.EqualTo(new[] { new WindowRequest(false, false, 1280, 720) }));
        Assert.That(h.TextBoxes.Select(b => (b.Text, b.Tag)), Is.EqualTo(new[] { (GraphicOptionPage.KeepDisplayQuestion, GraphicOptionPage.KeepDisplayTag) }),
            "a switched window asks whether to keep it");
        Assert.That(h.Log, Does.Contain($"timedbox {GraphicOptionPage.KeepDisplaySeconds} {GraphicOptionPage.KeepDisplayQuestion}"));
        Assert.That(h.Log.IndexOf("timedbox 15 " + GraphicOptionPage.KeepDisplayQuestion), Is.GreaterThan(h.Log.IndexOf("save")),
            "asked after the file is written (AfterSave)");
        Assert.That(page.PendingRevert, Is.EqualTo(new GraphicOptionPage.DisplayState(before.ScreenMode, before.ResolutionIndex, before.Width, before.Height, null)));
        h.T.Selected["m_vsync"] = !h.Opt.GraphicOption.Vsync;   // another edit on the open page stays pending
        h.Log.Clear();
        page.Answer(GraphicOptionPage.KeepDisplayTag, 1);   // no, Esc or the countdown
        var g = h.Opt.GraphicOption;
        Assert.That((g.ScreenMode, g.ResolutionIndex, g.Width, g.Height), Is.EqualTo((before.ScreenMode, before.ResolutionIndex, before.Width, before.Height)));
        Assert.That(h.Windows.Count, Is.EqualTo(2), "the window goes back");
        Assert.That(h.Windows[1].Fullscreen || h.Windows[1].Maximize, Is.EqualTo(before.ScreenMode != 1));
        Assert.That(h.Log, Is.EqualTo(new[] { "next box", "save" }), "the old mode is stored and written");
        Assert.That((page.State.ScreenMode, page.State.ResolutionIndex), Is.EqualTo((before.ScreenMode, before.ResolutionIndex)));
        Assert.That(h.T.Selected["m_screenModeWindow"], Is.EqualTo(before.ScreenMode == 1), "the open page shows the old mode");
        Assert.That(page.State.Vsync, Is.Not.EqualTo(g.Vsync), "the page's other pending edit stays");
        Assert.That(page.PendingRevert, Is.Null);
        page.Answer(GraphicOptionPage.KeepDisplayTag, 1);
        Assert.That(h.Windows.Count, Is.EqualTo(2), "a second answer does nothing");
    }

    [Test]
    public void DisplaySwitchKeptOnYes()
    {
        var (d, h) = Open();
        var (page, _) = SaveWindowedSwitch(d, h);
        h.Log.Clear();
        page.Answer(GraphicOptionPage.KeepDisplayTag, 0);
        var g = h.Opt.GraphicOption;
        Assert.That((g.ScreenMode, g.ResolutionIndex, g.Width, g.Height), Is.EqualTo((1, 2, 1280, 720)));
        Assert.That(h.Windows.Count, Is.EqualTo(1));
        Assert.That(h.Log, Is.EqualTo(new[] { "next box" }));
        Assert.That(page.PendingRevert, Is.Null);
        h.TextBoxes.Clear();
        d.Call("OnSave");
        Assert.That(h.TextBoxes, Is.Empty, "an unchanged display does not ask again");
    }

    [Test]
    public void DroppedKeepQuestionDoesNotBlockTheNextOne()
    {
        var (d, h) = Open();
        var (page, _) = SaveWindowedSwitch(d, h);
        // the box is dropped unanswered (a cleared message box queue); much later the screen mode changes again
        h.Now += (GraphicOptionPage.KeepDisplaySeconds + 60) * 1000L;
        h.TextBoxes.Clear();
        h.T.Selected["m_screenModeWindow"] = false;
        h.T.Selected["m_screenModeFullWindow"] = true;
        d.Call("OnSave");
        Assert.That(h.TextBoxes.Select(b => b.Tag), Is.EqualTo(new[] { GraphicOptionPage.KeepDisplayTag }), "the new change asks again");
        Assert.That(page.PendingRevert?.ScreenMode, Is.EqualTo(1), "it reverts to the mode stored before this change");
    }

    [Test]
    public void SecondChangeDuringTheCountdownKeepsTheFirstRevert()
    {
        var (d, h) = Open();
        var (page, before) = SaveWindowedSwitch(d, h);
        h.Now += 5000;
        h.TextBoxes.Clear();
        h.T.Selected["m_screenModeWindow"] = false;
        h.T.Selected["m_screenModeFullWindow"] = true;
        d.Call("OnSave");
        Assert.That(h.TextBoxes, Is.Empty, "the open question answers for both changes");
        Assert.That(page.PendingRevert?.ScreenMode, Is.EqualTo(before.ScreenMode));
        page.Answer(GraphicOptionPage.KeepDisplayTag, 1);
        Assert.That(h.Opt.GraphicOption.ScreenMode, Is.EqualTo(before.ScreenMode), "no puts back the mode before the first change");
    }

    [Test]
    public void NoKeepQuestionWithoutADisplayChange()
    {
        var (d, h) = Open();
        var page = ShowGraphics(d);
        h.T.Selected["m_vsync"] = !h.Opt.GraphicOption.Vsync;
        h.T.Index["m_shadow"] = 0;
        d.Call("OnSave");
        Assert.That(h.Windows, Is.Empty);
        Assert.That(h.TextBoxes, Is.Empty, "only a screen mode, resolution or monitor change asks");
        Assert.That(page.PendingRevert, Is.Null);
    }

    [Test]
    public void MonitorChangeAsksToKeepAndNoRevertsIt()
    {
        var store = new DisconnectedMonitorStore { Monitor = MonitorChoice.Primary };
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();
        var page = ShowGraphics(d);
        var gfx = d.ExtrasOf(OwnOptionTab.Graphics);
        h.T.SetSelectedIndex("m_monitor", 1);   // Monitor 1
        d.Call("OnSave");
        Assert.That(store.Saved, Is.EqualTo(new[] { "monitor=0" }));
        Assert.That(h.Windows, Is.Empty, "the monitor row moves the window through the store, not the page");
        Assert.That(h.TextBoxes.Select(b => b.Tag), Is.EqualTo(new[] { GraphicOptionPage.KeepDisplayTag }));
        page.Answer(GraphicOptionPage.KeepDisplayTag, 1);
        Assert.That(store.Saved, Is.EqualTo(new[] { "monitor=0", "monitor=-1" }), "no puts the monitor back");
        Assert.That(store.Monitor, Is.EqualTo(MonitorChoice.Primary));
        Assert.That(gfx.ChoiceValue("monitor"), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(gfx.HasChanges(), Is.Zero, "no pending change is left");
        Assert.That(h.T.GetSelectedItemIndex("m_monitor"), Is.EqualTo(MonitorChoice.Primary), "the open page shows Primary again");
        Assert.That(h.Windows, Is.Empty, "the mode did not change, so the window is not switched");
    }

    [Test]
    public void SaveWaitsForUnboundQuickSlots()
    {
        var (d, h) = Open();
        h.Keys = new SlotKeys(unbound: 3);
        d.Call("OnSave");
        Assert.That(h.Log.Last(), Is.EqualTo("box 84a OnSave"));
        Assert.That(h.Log, Does.Not.Contain("save"));
        d.OnMessage("OnSave", 0);
        Assert.That(h.Log.TakeLast(4), Is.EqualTo(new[] { "save", "uiscale 1", "buddy", "apply False" }));   // the Interface page's vfunc_11 after the save
    }

    /// <summary>25 quick-slot actions 0x7a121..0x7a139; the slots in <c>unbound</c> have no key.</summary>
    sealed class SlotKeys : IKeyTable
    {
        readonly HashSet<int> unbound = new();
        public SlotKeys(params int[] unbound) { foreach (var u in unbound) this.unbound.Add(u); }
        public IReadOnlyList<KeySetting> GetSettingList(int c) => null;
        public int FindKeyByActionAndPriority(long a, int p) => 0;
        public string GetKeyName(int k) => "";
        public string ActionName(long a) => "";
        public int GetQuickSlotActionCount() => 25;
        public long GetQuickSlotAction(int i) => 0x7a121 + i;
        public int FindKeyByQuickSlot(int i, int p) => unbound.Contains(i) ? 0 : 0x30 + i;
    }

    [Test]
    public void QuickSlotCheckSkipsTheLastThreeActionsAndSimpleMode()
    {
        var (d, h) = Open();
        h.Keys = new SlotKeys(22, 23, 24);   // 0x7a137..0x7a139
        Assert.That(d.CanSaveQuickSlots(), Is.True, "the last three may stay unbound");
        h.Keys = new SlotKeys(21);           // 0x7a136
        Assert.That(d.CanSaveQuickSlots(), Is.False);
        h.Keys = new SlotKeys(0);
        Assert.That(d.CanSaveQuickSlots(), Is.False);
        h.Scene = 0x620000d;
        (d, h) = Open(h);
        h.Keys = new SlotKeys(0);
        Assert.That(d.CanSaveQuickSlots(), Is.True, "simple mode skips the test");
    }

    [Test]
    public void AgreementRedCircleFollowsItsFlagWhenThePageIsThere()
    {
        var (d, h) = Open();
        h.Features.Add(0x117);
        d = new GameOptionDialog(h);
        h.Log.Clear();
        d.SetAgreementRedCircle(true);
        Assert.That(h.Log, Does.Contain("enableAgreementTabButtonRedCircle(True)"));
        d.ApplySimpleMode();
        Assert.That(h.Log.Last(), Is.EqualTo("enableAgreementTabButtonRedCircle(True)"), "the stored flag is re-sent on a refresh");
        d.SetAgreementRedCircle(false);
        Assert.That(h.Log.Last(), Is.EqualTo("enableAgreementTabButtonRedCircle(False)"));
        var (d2, h2) = Open();
        h2.Log.Clear();
        d2.SetAgreementRedCircle(true);
        Assert.That(h2.Log, Is.Empty, "no agreement page, no circle");
    }

    [Test]
    public void RemoveAllPagesEmptiesTheMapAndUpdateNeedsAnOpenDialog()
    {
        var (d, h) = Open();
        Assert.That(d.Pages, Is.Not.Empty);
        d.RemoveAllPages();
        Assert.That(d.Pages, Is.Empty);
        Assert.That(d.GetPageByIndex(1), Is.Null);
        d.Dispose();
    }

    /// <summary>FUN_14124ce20 (gameoption.cpp:1329-1344): a changed antialiasing index calls FUN_14125e4b0 with the
    /// framebuffer mode (GetMultisampleValue) and a changed vsync calls FUN_14125e5b0 before the frame rate dialog;
    /// unchanged ones call neither. Both apply live in Godot, so neither raises restart notice 0x84e.</summary>
    static string[] Renderer(FakeHost h) =>
        h.Log.Where(l => l.StartsWith("shadow ") || l.StartsWith("multisample ") || l.StartsWith("vsync ") || l.StartsWith("fps ") || l.StartsWith("notice ")).ToArray();

    [Test]
    public void SaveAppliesMultisamplingAndVsyncWithoutRestartNotice()
    {
        var (d, h) = Open();
        ShowGraphics(d);
        h.Log.Clear();
        h.T.Index["m_multisampling"] = 2;
        h.T.Selected["m_vsync"] = false;
        d.Call("OnSave");
        Assert.That(Renderer(h), Is.EqualTo(new[] { "multisample 30000", "vsync False", "fps False" }));
        Assert.That((h.Opt.GraphicOption.MultisamplingIndex, h.Opt.GraphicOption.Vsync), Is.EqualTo((2, false)));
        h.Log.Clear();
        h.T.Index["m_multisampling"] = 1;
        d.Call("OnSave");
        Assert.That(Renderer(h), Is.EqualTo(new[] { "multisample 10000", "fps False" }));
        h.Log.Clear();
        h.T.Index["m_multisampling"] = 0;
        h.T.Selected["m_vsync"] = true;
        d.Call("OnSave");
        Assert.That(Renderer(h), Is.EqualTo(new[] { "multisample 0", "vsync True", "fps False" }));
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(Renderer(h), Is.EqualTo(new[] { "fps False" }), "unchanged: no setter, no notice");
    }

    /// <summary>Changing shadow level in the Graphics tab applies live via SetShadowLevel (0, 2, 3) without raising
    /// restart notice 0x84e; leaving it unchanged skips SetShadowLevel.</summary>
    [Test]
    public void SaveAppliesShadowLevelLiveWithoutRestartNotice()
    {
        var (d, h) = Open();
        ShowGraphics(d);
        foreach (var (dropdownIndex, expectedLevel) in new[] { (0, 0), (2, 3), (1, 2) })
        {
            h.Log.Clear();
            h.T.Index["m_shadow"] = dropdownIndex;
            d.Call("OnSave");
            Assert.That(Renderer(h), Is.EqualTo(new[] { $"shadow {expectedLevel}", "fps False" }));
            Assert.That(h.Opt.GraphicOption.ShadowLevel, Is.EqualTo(expectedLevel));
        }
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(Renderer(h), Is.EqualTo(new[] { "fps False" }), "unchanged shadow level skips SetShadowLevel");
    }

    /// <summary>Sweeps every option page in the dialog: only Language and Voice changes raise a restart notice
    /// (s_gameoption_voice_select_restart); no live-applied option (Camera, Interface, Status, Battle, Community,
    /// Graphics including AA/vsync/shadows, Sound, GamePad, Agreement) raises 0x84e or a restart notice.</summary>
    [Test]
    public void OnlyRestartRequiredOptionsRaiseRestartNotice()
    {
        static bool IsRestartNotice(string entry) =>
            entry == "notice 84e" || entry == "text s_gameoption_voice_select_restart";

        var h = new FakeHost { Region = 2, LocaleData = NaRow, RunningVoice = 2 };
        h.Features.Add(0xb5);
        h.Features.Add(0xbe);
        h.Features.Add(0x8c);
        h.Features.Add(0x117);
        var (d, _) = Open(h);

        // Camera (tab 1)
        d.Call("OnOpenTab", 1);
        d.Call("OnTabInit", 1);
        h.T.Selected["m_enableBgTransparency"] = false;
        h.T.Values["m_cameraLooseStep"] = 50f;
        h.T.Values["m_cameraFovStep"] = 80f;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Camera options must not raise restart notice");

        // Interface (tab 2)
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        h.T.Selected["m_enableMouseControl"] = true;
        h.T.Selected["m_closeDialogAll"] = true;
        h.T.Selected["m_showTipText"] = false;
        h.T.Values["m_sliderUI"] = 110f;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Interface options must not raise restart notice");

        // Status (tab 3)
        d.Call("OnOpenTab", 3);
        d.Call("OnTabInit", 3);
        h.T.Selected["m_displayMyName"] = false;
        h.T.Selected["m_displayExpValue"] = false;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Status options must not raise restart notice");

        // Battle (tab 4)
        d.Call("OnOpenTab", 4);
        d.Call("OnTabInit", 4);
        h.T.Selected["m_displayGetMeso"] = false;
        h.T.Selected["m_displayEpGauge"] = false;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Battle options must not raise restart notice");

        // Community (tab 5)
        d.Call("OnOpenTab", 5);
        d.Call("OnTabInit", 5);
        h.T.Selected["m_displayMyChatBalloon"] = false;
        h.T.Selected["m_disableSingleRiding"] = true;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Community options must not raise restart notice");

        // Graphics (tab 6): every live option including AA, VSync, Shadow, HDR, Shimmer, EffectStep, Quality, FPS, Enchant, Optimizer
        ShowGraphics(d);
        h.T.Resolution = 2;
        h.T.Selected["m_screenModeWindow"] = false;
        h.T.Selected["m_screenModeFullWindow"] = true;
        h.T.Selected["m_showFrameRate"] = true;
        h.T.Values["m_effectStep"] = 1f;
        h.T.Values["m_quality"] = 1f;
        h.T.Selected["m_hdr"] = true;
        h.T.Selected["m_shimmer"] = true;
        h.T.Index["m_shadow"] = 0;
        h.T.Index["m_multisampling"] = 2;
        h.T.Selected["m_vsync"] = false;
        h.T.Selected["m_enchantEffect"] = false;
        h.T.Index["m_optimalHide"] = 1;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Graphics options must not raise restart notice");

        // Sound (tab 7)
        d.Call("OnOpenTab", 7);
        d.Call("OnTabInit", 7);
        h.T.Selected["m_bMuteAll"] = true;
        h.T.Values["m_mainSoundStep"] = 5f;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Sound options must not raise restart notice");

        // GamePad (tab 8)
        int padTab = d.Page(8).Type;
        d.Call("OnOpenTab", padTab);
        d.Call("OnTabInit", padTab);
        h.T.Selected["m_bGamePadUse"] = true;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "GamePad options must not raise restart notice");

        // Agreement (page 15)
        int agreeTab = d.Page(15).Type;
        d.Call("OnOpenTab", agreeTab);
        d.Call("OnTabInit", agreeTab);
        h.T.Selected["m_sendLogAgree"] = true;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.Empty, "Agreement options must not raise restart notice");

        // Language (page 14): changing language or voice DOES require restart and MUST raise the notice
        int langTab = d.Page(14).Type;
        d.Call("OnOpenTab", langTab);
        d.Call("OnTabInit", langTab);
        h.T.Index["m_languageSelect"] = 2;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.EqualTo(new[] { "text s_gameoption_voice_select_restart" }),
            "Language change genuinely needs a restart and must keep its restart notice");

        // Voice change (page 14): changing voice to a different running voice also requires restart
        h.LocaleData = CnRow;
        h.Region = 3;
        h.RunningVoice = 3;
        h.Opt.LanguageOption.VoiceIndex = 3;
        foreach (var f in new[]
        {
            "./Data/Sound/MS2Sound_AttackVoice_Kor_def.fsb", "./Data/Sound/MS2Sound_Emotion_Kor_def.fsb",
            "./Data/Sound/MS2Sound_Voice_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice2_Kor_def.fsb",
            "./Data/Sound/MS2Sound_Voice3_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice4_Kor_def.fsb",
            "./Data/Sound/MS2Sound_Voice5_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice6_Kor_def.fsb",
        }) h.Files.Add(f);
        d.OpenTab(langTab);
        d.Page(14).Open(0);
        d.Page(14).FillControls();
        h.T.Index["m_voiceSelect"] = 1;
        h.Log.Clear();
        d.Call("OnSave");
        Assert.That(h.Log.Where(IsRestartNotice), Is.EqualTo(new[] { "text s_gameoption_voice_select_restart" }),
            "Voice change genuinely needs a restart and must keep its restart notice");
    }

    /// <summary>CommunityOptionPage.Save replaces Host.Options.CommunityOption with a new clone, so NpcEmoticons must
    /// read GameOptions.Current.CommunityOption dynamically inside DisplayMyBalloon / DisplayOtherBalloon instead of
    /// capturing the old CommunityOption reference at field load.</summary>
    [Test]
    public void NpcEmoticonsReadsCommunityChatBalloonOptionsLive()
    {
        string src = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "world", "NpcEmoticons.cs"));
        Assert.That(src, Does.Contain("DisplayMyBalloon = () => GameOptions.Current.CommunityOption.DisplayMyChatBalloon,"),
            "DisplayMyBalloon must read GameOptions.Current.CommunityOption live");
        Assert.That(src, Does.Contain("DisplayOtherBalloon = () => GameOptions.Current.CommunityOption.DisplayOtherChatBalloon,"),
            "DisplayOtherBalloon must read GameOptions.Current.CommunityOption live");
    }

    [Test]
    public void LiveShadowApplyNoPerFrameInteropAndCleanRestore()
    {
        // MED-1: RtSunShadow keeps a cached float far pushed from Field.ApplyViewDistance (no per-frame Godot interop)
        string rt = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "RtSunShadow.cs"));
        Assert.That(rt, Does.Contain("public void SetFar(float distance) => far = distance;"),
            "RtSunShadow must expose SetFar to push view-distance changes without per-frame polling");
        Assert.That(rt, Does.Contain("public float Far => far;"),
            "RtSunShadow.Far must return cached far without Godot interop");

        string field = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.cs"));
        Assert.That(field, Does.Contain("rtShadow?.SetFar(sunLight.DirectionalShadowMaxDistance);"),
            "Field.ApplyViewDistance must push updated shadow distance to RtSunShadow");

        // MED-2: PT-off restore syncs ms2_sun_shadow and refits sun blur when raster shadows were enabled during PT
        string pt = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.Pt.cs"));
        Assert.That(pt, Does.Contain("f.sunLight.ShadowEnabled = oldSunShadow; RenderingServer.GlobalShaderParameterSet(\"ms2_sun_shadow\", oldSunShadow ? 1f : 0f); if (oldSunShadow) f.RefitSunBlur();"),
            "PtDriver.Restore must sync ms2_sun_shadow and refit sun blur when restoring oldSunShadow");

        // LOW-1: ApplyShadowLevel short-circuits on unchanged effective level, and FieldShadows.Clear runs on field exit
        Assert.That(field, Does.Contain("if (!FieldShadows.ApplyLevel(packs, shadowLevel)) return sw.Elapsed.TotalMilliseconds;"),
            "Field.ApplyShadowLevel must return early when FieldShadows.ApplyLevel reports no effective level change");
        Assert.That(field, Does.Contain("if (Active == this) { Active = null; FieldShadows.Clear();"),
            "Field._ExitTree must clear static FieldShadows entries when the active field exits");
        string shadows = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldShadows.cs"));
        Assert.That(shadows, Does.Contain("public static void Clear() => entries.Clear();"),
            "FieldShadows must expose Clear() to release disposed field entries on exit");
    }

    [Test]
    public void CloseAsksWhenAPageChanged()
    {
        var (d, h) = Open();
        ShowGraphics(d);
        d.Call("OnCloseDialog");
        Assert.That(h.Log.Last(), Is.EqualTo("close"), "nothing changed");
        (d, h) = Open();
        ShowGraphics(d);
        h.T.Selected["m_vsync"] = false;
        d.Call("OnCloseDialog");
        Assert.That(h.Log.Last(), Is.EqualTo("box 84b OnSaveAndCheck"));
        d.OnMessage("OnSaveAndCheck", 1);
        Assert.That(h.Log.Last(), Is.EqualTo("close"));
        Assert.That(h.Opt.GraphicOption.Vsync, Is.True, "no keeps the stored option");
        Assert.That(d.Pages.Any(p => p.Active), Is.False);
    }

    [Test]
    public void ResetBoxAndItsAnswers()
    {
        var (d, h) = Open();
        d.Call("OnInit");
        Assert.That(h.Log.Last(), Is.EqualTo("reset #847|#848|#849:Tab,Category|#476"));
        d.OpenTab(9);
        d.Call("OnInit");
        Assert.That(h.Log.Last(), Is.EqualTo("reset #847|#848|#849:Tab,s_gameoption_init_shoutcut|#476"));
        d.OpenTab(6);
        d.Call("OnTabInit", 6);
        var g = (GraphicOptionPage)d.GetPageByIndex(6);
        h.Defaults = XDocument.Parse("<ms2><graphic fullScreen=\"2\" vsync=\"false\"/></ms2>");
        d.OnMessage("", 1);
        Assert.That((g.State.Quality, g.State.EffectStep, g.State.ShadowLevel, g.State.DisplayShimmer, g.State.DisplayHdr), Is.EqualTo((1, 1, 1, false, false)),
            "the default form follows the benchmark level");
        Assert.That((g.State.ResolutionIndex, g.State.Width, g.State.ScreenMode, g.State.Vsync), Is.EqualTo((0, 1920, 2, false)));
        Assert.That(h.Log.Last(), Is.EqualTo("apply True"));
        h.Log.Clear();
        d.OnMessage("", 2);
        Assert.That(h.Log, Is.EqualTo(new[] { "next box" }), "cancel: only the box closes (FUN_14151f200)");
    }

    [Test]
    public void SoundSaveSetsTheVolumes()
    {
        var (d, h) = Open();
        h.Features.Add(10);
        d.OpenTab(7);
        d.Call("OnTabInit", 7);
        Assert.That(h.T.Shown["m_playInstrumentStep"], Is.True);
        h.T.Values["m_mainSoundStep"] = 8;
        h.T.Values["m_bgmSoundStep"] = 5;
        h.T.Selected["m_disableJobSound"] = true;
        d.OnSave();
        Assert.That(h.Opt.SoundOption.BgmSoundStep, Is.EqualTo(5));
        Assert.That(h.Flag.DisableJobSound, Is.True);
        Assert.That(h.Volumes.Category[2], Is.EqualTo(0.4f));
        Assert.That(h.Volumes.MainVolume, Is.EqualTo(0.8f));
    }

    [Test]
    public void SoundVolumesFromTheOption()
    {
        var s = new GameOption.Sound { MainSoundStep = 10, BgmSoundStep = 7, EffectSoundStep = 3, NpcSoundStep = 4 };
        var v = SoundVolumes.From(s, instrumentPlaying: true, appActive: true);
        Assert.That(v.Category[2], Is.EqualTo(0f), "the bgm is off while an instrument plays");
        Assert.That((v.Category[0], v.Category[9], v.Category[10]), Is.EqualTo((0.3f, 0.3f, 0.4f)));
        Assert.That((v.AllMute, v.MuteInstruments), Is.EqualTo((false, false)));
        s.OffBgmWhilePlayInstrument = false;
        v = SoundVolumes.From(s, true, appActive: false);
        Assert.That(v.Category[2], Is.EqualTo(0.7f));
        Assert.That((v.AllMute, v.MuteInstruments), Is.EqualTo((true, true)), "in the background unless play-all");
        s.PlayAll = true;
        Assert.That(SoundVolumes.From(s, false, false).AllMute, Is.False);
    }

    [Test]
    public void SoundChangeNeedsBothBlocks()
    {
        var (d, h) = Open();
        var p = (SoundOptionPage)d.Page(7);
        p.State.BgmSoundStep = 9;
        Assert.That(p.HasChanges(), Is.EqualTo(0), "the client's test: a state change alone is not a change");
        p.Flag.DisableJobSound = true;
        Assert.That(p.HasChanges(), Is.EqualTo(1));
    }

    [TestCase(1920, 1080, 16, 9)]
    [TestCase(1600, 900, 16, 9)]
    [TestCase(1366, 768, 16, 9)]
    [TestCase(1280, 800, 16, 10)]
    [TestCase(1680, 1050, 16, 10)]
    [TestCase(1024, 768, 4, 3)]
    [TestCase(1280, 1024, 5, 4)]
    [TestCase(2560, 1080, 21, 9)]
    public void AspectRatio(int w, int h, int a, int b)
    {
        Assert.That(GraphicOptionPage.GetAspectRatio(w, h), Is.EqualTo((a, b)));
    }

    [Test]
    public void Wtoi()
    {
        Assert.That(GraphicOptionPage.Wtoi(" 12x"), Is.EqualTo(12));
        Assert.That(GraphicOptionPage.Wtoi("-7"), Is.EqualTo(-7));
        Assert.That(GraphicOptionPage.Wtoi("abc"), Is.EqualTo(0));
    }

    sealed class TrackingKeys : IKeyTable
    {
        public int Sends, Backups, Restores;
        public List<string> Seq = new();
        public IReadOnlyList<KeySetting> GetSettingList(int category) => null;
        public int FindKeyByActionAndPriority(long action, int priority) => 0;
        public string GetKeyName(int key) => "";
        public string ActionName(long action) => "";
        public bool SendKeysToServer() { Sends++; return true; }
        public void BackupKeys() => Backups++;
        public void RestoreKeysFromBackup() { Restores++; Seq.Add("restore"); }
        public int Defaults;
        public Action OnDefaults;
        public void LoadDefaultKeyboardKeys() { Defaults++; OnDefaults?.Invoke(); }
        public List<int> PadLoads = new();
        public bool LoadDefaultPadKeys(int padKind) { PadLoads.Add(padKind); return true; }
    }

    sealed class FakeSlots : IQuickSlots
    {
        public List<string> Calls = new();
        public int Page { get; set; } = 2;
        public readonly Dictionary<int, (int Skill, long Uid, int Slot)> Keys = new();
        public void GetBoundKeys(List<int> into) { into.Clear(); into.AddRange(Keys.Keys); }
        public int SkillIdByKey(int key) => Keys[key].Skill;
        public long ItemUidByKey(int key) => Keys[key].Uid;
        public int FindSlot(int skillId, long itemUid) => Keys.Values.Where(v => v.Skill == skillId && v.Uid == itemUid).Select(v => v.Slot).DefaultIfEmpty(-1).First();
        public void Put(int skillId, int itemId, long itemUid, int page, int slot) => Calls.Add($"put {skillId},{itemId},{itemUid},{page},{slot}");
        public void Refresh() => Calls.Add("refresh");
        public void UpdateModifiedKeys() => Calls.Add("modified");
    }

    /// <summary>The Interface page's UI scale slider counts 200 - option * 100 and the movie's own range is 80..120 (option 1.2..0.8).
    /// A window wide enough for a smaller option (the host's MinUiScale) raises the maximum before the value is set, so the
    /// value is not cut to the movie's range; an ordinary window leaves 80..120 and every option in it as it was.</summary>
    [TestCase(0.8f, 0.8f, 120f, 120f)]
    [TestCase(0.8f, 1.1f, 120f, 90f)]
    [TestCase(0.5f, 0.5f, 150f, 150f)]
    [TestCase(0.5f, 1.0f, 150f, 100f)]
    [TestCase(0.64f, 0.65f, 135f, 135f)]
    public void InterfaceSliderReachesTheWindowsSmallestOption(float minUi, float option, float max, float value)
    {
        var h0 = new FakeHost { MinUi = minUi };
        h0.Opt.InterfaceOption.UIScale = option;
        var (d, h) = Open(h0);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(h.T.Ranges["m_sliderUI"], Is.EqualTo((80f, max)));
        Assert.That(h.T.Values["m_sliderUI"], Is.EqualTo(value).Within(1e-3f));
    }

    /// <summary>A stored option below what this window allows (0.5 chosen on a 4K window, read on 1080p) is cut by the movie's
    /// slider to its end. An untouched slider must keep the stored option: no "save changes" box, and a Save from another
    /// control on the page must not write the cut value. Moving the slider writes the new one.</summary>
    [Test]
    public void AnUntouchedSliderKeepsTheStoredOptionBelowTheWindowsFloor()
    {
        var h0 = new FakeHost { MinUi = 0.8f };
        h0.Opt.InterfaceOption.UIScale = 0.5f;
        var (d, h) = Open(h0);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(h.T.Values["m_sliderUI"], Is.EqualTo(120f), "the movie cut the slider to its end");
        Assert.That(d.IsNoPageChanged(), Is.True, "nothing was touched");
        h.T.Selected["m_autoDesc"] = !h.Opt.InterfaceOption.EnableAutoDesc;
        d.GetPageByIndex(2).Save();
        Assert.That(h.Opt.InterfaceOption.UIScale, Is.EqualTo(0.5f).Within(1e-5f), "saving another control keeps the 4K choice");
        h.T.SetValue("m_sliderUI", 110f);
        d.GetPageByIndex(2).Save();
        Assert.That(h.Opt.InterfaceOption.UIScale, Is.EqualTo(0.9f).Within(1e-5f), "a moved slider writes its position");
    }

    /// <summary>The window changes size while the Interface tab is open (fullscreen toggle): the slider's maximum follows it,
    /// without reading the new cut back as a move. A closed tab is left alone.</summary>
    [Test]
    public void TheSliderRangeFollowsAResizeWhileTheInterfaceTabIsOpen()
    {
        var h0 = new FakeHost { MinUi = 0.5f };
        h0.Opt.InterfaceOption.UIScale = 0.5f;
        var (d, h) = Open(h0);
        d.RefreshScaleRange();
        Assert.That(h.T.Ranges, Is.Empty, "no tab is open: no range is set");
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        Assert.That(h.T.Ranges["m_sliderUI"].Max, Is.EqualTo(150f));
        h.MinUi = 0.8f;
        d.RefreshScaleRange();
        Assert.That(h.T.Ranges["m_sliderUI"], Is.EqualTo((80f, 120f)), "1080p: the range ends at 0.8");
        Assert.That(h.T.Values["m_sliderUI"], Is.EqualTo(120f), "the slider was cut to the new end");
        Assert.That(d.IsNoPageChanged(), Is.True, "the cut is not a move");
        h.MinUi = 0.5f;
        d.RefreshScaleRange();
        Assert.That(h.T.Ranges["m_sliderUI"].Max, Is.EqualTo(150f), "back on 4K the range reaches 0.5 again");
        Assert.That(h.T.Values["m_sliderUI"], Is.EqualTo(150f), "an untouched slider shows the stored option again");
        Assert.That(d.IsNoPageChanged(), Is.True);
    }

    /// <summary>Apply with the dialog open, then move the slider back to where it was before the Apply: that is a move, so the
    /// second Apply writes it and the page reports a change until then.</summary>
    [Test]
    public void ApplyThenMovingTheSliderBackWritesTheOldPosition()
    {
        var (d, h) = Open(new FakeHost { MinUi = 0.8f });
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        h.T.SetValue("m_sliderUI", 90f);
        d.Call("OnSave");
        d.RefreshScaleRange();
        Assert.That(h.Opt.InterfaceOption.UIScale, Is.EqualTo(1.1f).Within(1e-5f), "the first Apply wrote the move");
        Assert.That(d.IsNoPageChanged(), Is.True, "what was just applied is not a pending change");
        h.T.SetValue("m_sliderUI", 100f);
        Assert.That(d.IsNoPageChanged(), Is.False, "moving back is a change");
        d.Call("OnSave");
        Assert.That(h.Opt.InterfaceOption.UIScale, Is.EqualTo(1.0f).Within(1e-5f), "the second Apply wrote the old position");
        Assert.That(d.IsNoPageChanged(), Is.True);
    }

    /// <summary>A slider the player moved keeps its position through a resize that still holds it, and a Save writes it.</summary>
    [Test]
    public void AMovedSliderKeepsItsPositionThroughAResize()
    {
        var h0 = new FakeHost { MinUi = 0.5f };
        var (d, h) = Open(h0);
        d.Call("OnOpenTab", 2);
        d.Call("OnTabInit", 2);
        h.T.SetValue("m_sliderUI", 110f);
        h.MinUi = 0.8f;
        d.RefreshScaleRange();
        Assert.That(h.T.Values["m_sliderUI"], Is.EqualTo(110f));
        d.GetPageByIndex(2).Save();
        Assert.That(h.Opt.InterfaceOption.UIScale, Is.EqualTo(0.9f).Within(1e-5f));
    }

    static (GameOptionDialog, FakeHost, TrackingKeys, FakeSlots, OptionPage) OpenInput(int tab = 8)
    {
        var (d, h) = Open();
        var keys = new TrackingKeys(); var slots = new FakeSlots();
        h.Keys = keys; h.QuickSlots = slots;
        slots.Keys[0x31] = (1001, 0, 3);
        slots.Keys[0x32] = (2002, 77, 5);
        slots.Keys[0x33] = (3003, 0, -1);   // not on the page: left out of the snapshot
        d.Call("OnOpenTab", tab);
        d.Call("OnTabInit", tab);
        h.Log.Clear();
        return (d, h, keys, slots, d.GetPageByIndex(tab));
    }

    /// <summary>ResetKeysToDefault (@0x141252200): the snapshot is taken before the default keys load; cancel (vfunc_9, FUN_141252ae0) puts every
    /// snapshot slot back with item id 0, refreshes, and posts the notify.</summary>
    [Test]
    public void InputPageCancelPutsTheSnapshotQuickSlotsBack()
    {
        var (d, h, keys, slots, page) = OpenInput();
        var seq = new List<string>();   // one log for the keys, the slots and the host: the order is part of the client's body
        keys.Seq = slots.Calls = h.Log = seq;
        keys.OnDefaults = () => { slots.Keys.Clear(); seq.Add("defaults"); };   // the default keys unbind the slots
        d.ResetPages(0);
        Assert.That(keys.Defaults, Is.EqualTo(1));
        Assert.That(seq, Is.EqualTo(new[] { "layout", "defaults", "refresh", "notify 9" }), "reset: the layout, the default keys, refresh, notify");
        seq.Clear();
        page.DropChanges();
        Assert.That(seq, Is.EqualTo(new[] { "restore", "put 1001,0,0,2,3", "put 2002,0,77,2,5", "refresh", "notify 9" }), "cancel: restore, put back, refresh, notify");
        Assert.That(keys.Restores, Is.EqualTo(1));
    }

    /// <summary>The default keys are a change: closing asks about them, "no" gives the old ones back, once.</summary>
    [Test]
    public void DefaultKeysAreAChangeToSave()
    {
        var (d, h, keys, slots, page) = OpenInput();
        d.ResetPages(0);
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        h.Log.Clear();
        d.OnCloseDialog();
        Assert.That(h.Log, Does.Contain("box 84b OnSaveAndCheck"));
        d.OnMessage("OnSaveAndCheck", 1);
        Assert.That((keys.Restores, page.HasChanges()), Is.EqualTo((1, 0)));
    }

    /// <summary>The next map, or Escape with "close all windows", closes the dialog without its question: the edited keys go back.</summary>
    [Test]
    public void ADialogClosedFromOutsideDropsItsChanges()
    {
        var (d, h, keys, slots, page) = OpenInput();
        d.ResetPages(0);
        d.Close();
        Assert.That((keys.Restores, page.HasChanges()), Is.EqualTo((1, 0)));
        slots.Calls.Clear();
        page.Open(0);
        page.DropChanges();
        Assert.That(slots.Calls, Is.EqualTo(new[] { "refresh" }), "the slots of an earlier reset do not come back");

        (d, _, keys, _, _) = OpenInput();
        d.Close();
        Assert.That(keys.Restores, Is.Zero, "nothing to drop");
    }

    [Test]
    public void InputPageSaveDropsTheSnapshotAndUpdatesTheModifiedKeys()
    {
        var (d, h, keys, slots, page) = OpenInput();
        d.ResetPages(0);
        slots.Calls.Clear(); h.Log.Clear();
        page.Save();
        Assert.That(slots.Calls, Is.EqualTo(new[] { "modified" }));
        Assert.That(h.Log, Does.Contain("notify 9"));
        slots.Calls.Clear();
        page.DropChanges();
        Assert.That(slots.Calls, Is.EqualTo(new[] { "refresh" }), "the saved snapshot is gone: nothing to put back");
    }

    [Test]
    public void InputPageOutsideItsTabTakesNoSnapshotAndPostsNothingWhileInactive()
    {
        var (d, h, keys, slots, page) = OpenInput();
        d.SetTab(1);   // the page's tab is not the dialog's
        d.ResetPages(0);
        Assert.That(keys.Defaults, Is.EqualTo(0), "FUN_141252c10 false: no default keys, no snapshot");
        page.DropChanges();
        Assert.That(slots.Calls, Is.EqualTo(new[] { "refresh" }));
    }

    [Test]
    public void InputPagePageResetWithThePadFeatureAsksFirstAndLoadsNothing()
    {
        var (d, h, keys, slots, page) = OpenInput();
        h.Features.Add(0xb5);
        d.ResetPages(1);
        Assert.That(keys.Defaults, Is.EqualTo(0));
        Assert.That(h.Log, Does.Contain("resetbox 0"), "no pad connected: the box carries pad arg 0");
        h.Features.Remove(0xb5);
        d.ResetPages(1);
        Assert.That(keys.Defaults, Is.EqualTo(1), "feature off: the keys reset");
        Assert.That(keys.PadLoads, Is.Empty, "feature off: never the pad files");
    }

    /// <summary>vfunc_12 (@0x141251e90) and FUN_1412523d0 (@0x1412523d0): the box carries whether a pad is connected; its first button
    /// resets for the pad kind (a pad arg of 0 resets the keyboard file); another button resets nothing.</summary>
    [TestCase(2, 2)]
    [TestCase(1, 1)]
    [TestCase(3, 3)]
    public void InputPageResetBoxAnswerLoadsThePadKindsDefaultFile(int kind, int loaded)
    {
        var (d, h, keys, slots, page) = OpenInput();
        h.Features.Add(0xb5); h.PadKind = kind;
        d.ResetPages(1);
        Assert.That(h.Log, Does.Contain("resetbox 1"));
        Assert.That(h.ResetAnswer(1, "1"), Is.True, "handled either way");
        Assert.That(keys.PadLoads, Is.Empty.And.Property("Count").EqualTo(0), "the second button resets nothing");
        h.ResetAnswer(0, "1");
        Assert.That(keys.PadLoads, Is.EqualTo(new[] { loaded }));
        Assert.That(keys.Defaults, Is.EqualTo(0));
    }

    /// <summary>Global 0x1409c1670: without a pad the reset opens the key layout window and loads nothing; with a pad its file loads as before.
    /// The slot refresh and the notify follow either way.</summary>
    [Test]
    public void AGlobalKeyResetWithoutAPadOpensTheKeyLayoutWindow()
    {
        var (d, h, keys, slots, page) = OpenInput();
        h.PicksKeyLayout = true;
        h.Features.Add(0xb5);
        slots.Calls = h.Log;
        d.ResetPages(1);
        Assert.That(h.Log, Does.Contain("resetbox 0").And.Not.Contain("key layout window"), "the question comes first");
        h.Log.Clear();
        h.ResetAnswer(0, "0");
        Assert.That(h.Log.Take(3), Is.EqualTo(new[] { "key layout window", "refresh", "notify 9" }));
        Assert.That((keys.Defaults, keys.PadLoads.Count), Is.EqualTo((0, 0)), "no file loads");
        h.PadKind = 2;
        h.Log.Clear();
        h.ResetAnswer(0, "1");
        Assert.That(h.Log, Does.Not.Contain("key layout window"));
        Assert.That(keys.PadLoads, Is.EqualTo(new[] { 2 }));
        h.Features.Remove(0xb5);
        h.Log.Clear();
        d.ResetPages(1);
        Assert.That(h.Log, Does.Contain("key layout window"), "without the pad feature the window opens whatever the pad");
        Assert.That(keys.Defaults, Is.EqualTo(0));
    }

    [Test]
    public void InputPageResetBoxWithoutAPadAnswersWithTheKeyboardFile()
    {
        var (d, h, keys, slots, page) = OpenInput();
        h.Features.Add(0xb5); h.PadKind = 2;
        d.ResetPages(1);
        h.ResetAnswer(0, "0");   // pad arg 0 (the pad was gone when the box was made)
        Assert.That(keys.Defaults, Is.EqualTo(1));
        Assert.That(keys.PadLoads, Is.Empty);
    }

    [TestCase(0, 0, 1)]
    [TestCase(1, 1, 0)]
    [TestCase(2, 2, 0)]
    [TestCase(3, 3, 0)]
    public void InputPageResetOfAllPagesLoadsTheConnectedPadsFile(int kind, int padLoad, int keyboard)
    {
        var (d, h, keys, slots, page) = OpenInput();
        h.Features.Add(0xb5); h.PadKind = kind;
        d.ResetPages(0);
        Assert.That(keys.Defaults, Is.EqualTo(keyboard));
        Assert.That(keys.PadLoads.Count, Is.EqualTo(padLoad == 0 ? 0 : 1));
        if (padLoad != 0) Assert.That(keys.PadLoads[0], Is.EqualTo(padLoad));
        h.Features.Remove(0xb5);
        keys.PadLoads.Clear(); keys.Defaults = 0;
        d.ResetPages(0);
        Assert.That(keys.PadLoads, Is.Empty, "feature off: the keyboard file whatever the pad");
        Assert.That(keys.Defaults, Is.EqualTo(1));
    }

    [Test]
    public void InputOptionPageSaveAndCancelSyncKeys()
    {
        // CGameOptionInputDefault::vfunc_10 (gameoptioninputdefault.cpp:392-393) and vfunc_9 (:378-385, 592-596)
        var (d, h) = Open();
        var keys = new TrackingKeys();
        h.Keys = keys;
        d.SaveAll();
        Assert.That(keys.Sends, Is.GreaterThanOrEqualTo(1));
        Assert.That(keys.Backups, Is.EqualTo(1), "only page 9 calls BackupKeys");
        d.DropAllChanges();
        Assert.That(keys.Restores, Is.EqualTo(1), "only page 9 calls RestoreKeysFromBackup");
    }

    // ---- the gamepad and agreement pages (gameoptiongamepad.cpp, gameoptionpersonalinfoagreement.cpp) ----

    static GamePadOptionPage ShowGamePad(FakeHost h, out GameOptionDialog d)
    {
        h.Features.Add(0xb5);
        (d, _) = Open(h);
        var p = (GamePadOptionPage)d.Page(8);
        p.OnTabInit();
        return p;
    }

    [Test]
    public void GamePadPageFillsTheControlsFromTheStoredBlock()
    {
        var h = new FakeHost();
        h.GamePad.Use = true; h.GamePad.ShowSkillName = false; h.GamePad.Vibration = true;
        h.GamePad.SensitivityH = 0.3f; h.GamePad.SensitivityV = 0.5f; h.GamePad.LStick = 40;
        ShowGamePad(h, out _);
        Assert.That(h.T.Selected["m_bGamePadUse"], Is.True);
        Assert.That(h.T.Selected["m_bShowSkillName"], Is.False);
        Assert.That(h.T.Selected["m_bVibration"], Is.True);
        Assert.That(h.T.Values["m_sensitivityH"], Is.EqualTo(30f).Within(0.001f), "shown x100");
        Assert.That(h.T.Values["m_sensitivityV"], Is.EqualTo(50f).Within(0.001f));
        Assert.That(h.T.Values["m_gamePadLStickMoveSensitivity"], Is.EqualTo(40f));
    }

    [Test]
    public void GamePadPageReadsGatedAndFlooredValuesAndAppliesOnSave()
    {
        var h = new FakeHost();
        var p = ShowGamePad(h, out _);
        h.T.Selected["m_bGamePadUse"] = true;
        h.T.Selected["m_bVibration"] = true;
        h.T.Values["m_gamePadLStickMoveSensitivity"] = 70;
        h.T.Values["m_sensitivityH"] = 0;
        h.T.Values["m_sensitivityV"] = 60;
        p.ReadControls();
        Assert.That(p.State.Vibration, Is.False, "feature 0xc3 off");
        Assert.That(p.State.LStick, Is.EqualTo(0), "feature 0xd6 off");
        Assert.That(p.State.SensitivityH, Is.EqualTo(0.01f), "floor");
        Assert.That(p.State.SensitivityV, Is.EqualTo(0.6f).Within(0.0001f));
        Assert.That(p.HasChanges(), Is.EqualTo(1));
        p.Save();
        Assert.That(h.GamePad.Use, Is.True);
        Assert.That(h.GamePad.SensitivityV, Is.EqualTo(0.6f).Within(0.0001f));
        Assert.That(h.Log, Does.Contain("gamepad True True"));
        Assert.That(h.Log.IndexOf("pad cursor reset"), Is.EqualTo(h.Log.IndexOf("gamepad True True") + 1),
            "the cursor mode's cursor reset comes right after SetGamepadEnabled (gameoptiongamepad.cpp:195-201)");
        Assert.That(p.HasChanges(), Is.EqualTo(0));
    }

    [Test]
    public void GamePadFeaturesLetVibrationAndStickThrough()
    {
        var h = new FakeHost();
        h.Features.Add(0xc3); h.Features.Add(0xd6);
        var p = ShowGamePad(h, out _);
        h.T.Selected["m_bVibration"] = true;
        h.T.Values["m_gamePadLStickMoveSensitivity"] = 70;
        p.ReadControls();
        Assert.That(p.State.Vibration, Is.True);
        Assert.That(p.State.LStick, Is.EqualTo(70));
    }

    [Test]
    public void GamePadResetTakesTheDefaultDocumentsSection()
    {
        var h = new FakeHost { Defaults = XDocument.Parse("<ms2><gamepad bGamePadUse=\"true\" sensitivityH=\"0.9\" /></ms2>") };
        var p = ShowGamePad(h, out _);
        p.State.ShowSkillName = false;
        p.ResetToDefaults();
        Assert.That(p.State.Use, Is.True);
        Assert.That(p.State.ShowSkillName, Is.True, "the reset value");
        Assert.That(p.State.SensitivityH, Is.EqualTo(0.5f), "clamped on load");
        Assert.That(h.T.Selected["m_bGamePadUse"], Is.True, "the controls follow");
    }

    [Test]
    public void GamePadBlockRoundTripsThroughTheCharacterFile()
    {
        var doc = XDocument.Parse("<ms2/>");
        var g = new GameOption.GamePad { Use = true, ShowSkillName = false, Vibration = true, SensitivityH = 0.4f, SensitivityV = 0.02f, LStick = 55 };
        g.Save(doc, true, true);
        var back = new GameOption.GamePad();
        back.Load(doc, true, true);
        Assert.That(back.SameAs(g), Is.True);
        var gated = new GameOption.GamePad();
        gated.Load(doc, false, false);
        Assert.That(gated.Vibration, Is.False, "not read without the feature");
        Assert.That(gated.LStick, Is.EqualTo(GameOption.GamePad.LStickDefault));
        var short_ = XDocument.Parse("<ms2/>");
        g.Save(short_, false, false);
        Assert.That(short_.Root.Element("gamepad").Attribute("bVibration"), Is.Null, "not written without the feature");
    }

    static AgreementOptionPage ShowAgreement(FakeHost h)
    {
        h.Features.Add(0x117);
        var (d, _) = Open(h);
        var p = (AgreementOptionPage)d.Page(15);
        p.OnTabInit();
        return p;
    }

    [Test]
    public void AgreementPageShowsTheStoredAnswer()
    {
        var h = new FakeHost();
        h.Agreement.SetFlagsAndRefresh(2);
        ShowAgreement(h);
        Assert.That(h.T.Selected["m_sendLogAgree"], Is.True);
        Assert.That(h.T.Selected["m_sendLogDeny"], Is.False);
    }

    [Test]
    public void AgreementAnswerIsSentOnSave()
    {
        var h = new FakeHost();
        var p = ShowAgreement(h);
        Assert.That(h.T.Selected["m_sendLogDeny"], Is.True, "nothing agreed shows deny");
        h.T.Selected["m_sendLogAgree"] = true; h.T.Selected["m_sendLogDeny"] = false;
        p.ReadControls();
        Assert.That(p.State.Flags, Is.EqualTo(2u));
        Assert.That(p.HasChanges(), Is.EqualTo(1));
        p.Save();
        Assert.That(h.Agreement.Flags, Is.EqualTo(2u));
        Assert.That(h.Agreement.Agree, Is.True);
        Assert.That(h.Log, Does.Contain("agreement 2 2"), "mode 2 for agree, the flag word");
        Assert.That(p.HasChanges(), Is.EqualTo(0));
    }

    [Test]
    public void AgreementSaveOnANeverFilledWordSendsTheAnswer()
    {
        // nothing fills the stored word on this service (region 0): group 0 is never agreed, so every Save sends
        var h = new FakeHost();
        var p = ShowAgreement(h);
        h.T.Selected["m_sendLogDeny"] = true; h.T.Selected["m_sendLogAgree"] = false;
        p.ReadControls();
        p.Save();
        Assert.That(h.Log, Does.Contain("agreement 4 4"));
        Assert.That(h.Agreement.Flags, Is.EqualTo(4u), "the stored word takes the page copy after the send");
        h.Log.Clear();
        h.T.Selected["m_sendLogAgree"] = true; h.T.Selected["m_sendLogDeny"] = false;
        p.ReadControls();
        p.Save();
        Assert.That(h.Log, Does.Contain("agreement 2 2"));
        Assert.That(h.Agreement.Flags, Is.EqualTo(2u));
    }

    [Test]
    public void AgreementDenySendsMode4AndAnUnchangedAnswerSendsNothing()
    {
        var h = new FakeHost();
        var p = ShowAgreement(h);
        h.T.Selected["m_sendLogDeny"] = true; h.T.Selected["m_sendLogAgree"] = false;
        p.ReadControls();
        p.Save();
        Assert.That(h.Log, Does.Contain("agreement 4 4"));
        h.Log.Clear();
        p.Save();
        Assert.That(h.Log.Any(l => l.StartsWith("agreement")), Is.False, "same answer, group 0 already agreed");
    }

    [Test]
    public void AgreementDetailAndGroupBits()
    {
        var h = new FakeHost();
        var p = ShowAgreement(h);
        p.OnMovieCall("OnDetail", new object[0]);
        Assert.That(h.Log, Does.Contain("detail"));
        var a = new PersonalInfoAgreement { Flags = 0x8 | 4 };
        Assert.That(a.HasGroupAgreement(0), Is.True);
        Assert.That(a.HasGroupAgreement(1), Is.True);
        a.ClearGroupFlags(0);
        Assert.That(a.Flags, Is.EqualTo(8u));
        a.SetGroup(0, 2);
        Assert.That(a.Flags, Is.EqualTo(10u));
        Assert.That(a.Agree, Is.True);
    }

    [Test]
    public void TheFrameUpdateAllocatesNothing()
    {
        var (d, _) = Open();
        for (int i = 0; i < 300; i++) d.Update();   // warm-up (tiered JIT)
        // the least of up to 5 rounds (Alloc.Least): a round can take the loop's one-time JIT cost, not per frame
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) d.Update(); }), Is.EqualTo(0));
    }

    /// <summary>The movies that tell the movie their stage size pass GetMovieScale, which includes the UI scale option; the
    /// bare viewport factor would put their stage at 1.0 where every other movie is drawn at the option.</summary>
    [TestCase("scripts/world/NpcTalk.cs")]
    [TestCase("ui/HudScene.CutSceneCinematic.cs")]
    [TestCase("ui/HudScene.JobChange.cs")]
    [TestCase("ui/HudScene.MassiveEvent.cs")]
    public void StageSizeMoviesPassTheMovieScaleWithTheOption(string file)
    {
        string gameDir = null;
        for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (System.IO.Directory.Exists(System.IO.Path.Combine(d.FullName, "src", "Ms2.Formats"))
                && System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "game", "project.godot")))
            { gameDir = System.IO.Path.Combine(d.FullName, "game"); break; }
        if (gameDir == null) Assert.Ignore("source tree not found");
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(gameDir, file));
        // UiScale.ClientSize asks for the window's size and its MovieScale at each use, so that both follow a change
        Assert.That(src, Does.Contain("UiScale.MovieScale(size)").Or.Contain("UiScale.ClientSize(GetWindow())")
            .Or.Contain("ClientSize = () => MovieDialog.ClientSize(GetWindow(), "));
        // which starts from the same size and scale, and changes them only for a window with a stage scale of its own
        string fit = System.IO.File.ReadAllText(System.IO.Path.Combine(gameDir, "ui", "MovieDialog.Fit.cs"));
        Assert.That(fit, Does.Contain("var client = UiScale.ClientSize(window);").And.Contain("of.stageScale > 0f ? 1.0 / of.stageScale : client.MovieScale"));
        Assert.That(src, Does.Not.Contain("UiScale.MovieScale(size.X)"), "must pass full size for height-aware ultrawide floor");
        Assert.That(src, Does.Not.Contain("UiScale.ViewportFactor(size.X)"), "no movie scale without the option");
    }

    [Test]
    public void GameOptionHost_GatesUiScaleRelayoutAndAvoidsDuplicateApplyVolumes()
    {
        string gameDir = null;
        for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (System.IO.Directory.Exists(System.IO.Path.Combine(d.FullName, "src", "Ms2.Formats"))
                && System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "game", "project.godot")))
            { gameDir = System.IO.Path.Combine(d.FullName, "game"); break; }
        if (gameDir == null) Assert.Ignore("source tree not found");

        string uiScaleSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(gameDir, "ui", "UiScale.cs"));
        string hostSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(gameDir, "ui", "GameOptionHost.cs"));

        Assert.That(uiScaleSrc, Does.Contain("public static bool SetOptionScale(float scale)"),
            "UiScale.SetOptionScale must report whether OptionScale actually changed");
        Assert.That(hostSrc, Does.Contain("if (UiScale.SetOptionScale(scale))"),
            "GameOptionHost.UiScaleChanged must gate UiScaleApplied on an actual scale change");

        int applyVolumesCount = System.Text.RegularExpressions.Regex.Matches(hostSrc, @"FieldAudio\.ApplyVolumes\(").Count;
        Assert.That(applyVolumesCount, Is.EqualTo(1),
            "UpdateInstrumentVolume must not duplicate FieldAudio.ApplyVolumes (already called by SoundOptionPage.Save)");
    }

    // ---- the key edit (CGameOptionInputDefault BeginKeyEdit / vfunc_8) ----

    /// <summary>A key table of two plain actions, a quick slot, a category 12 action and one pad shoulder action, the keys a
    /// dictionary; the bind of a key frees its old action's slot as the real table does.</summary>
    sealed class EditKeys : IKeyTable
    {
        public const long Jump = 200001, Sit = 200002, Slot = 200003, Free12 = 200004, Shoulder = 0xc3501;
        public readonly Dictionary<int, (long Action, int Priority)> Bound = new() { [0x26] = (Jump, 0), [0x1f] = (Sit, 0), [0x2c] = (Slot, 0), [0x2d] = (Free12, 0) };
        public readonly List<string> Binds = new();
        public readonly HashSet<int> Fixed = new() { 0x01 };
        public IReadOnlyList<KeySetting> GetSettingList(int c) => c == 9
            ? new[] { new KeySetting(Jump, 2, 0, 0, 0), new KeySetting(Sit, 2, 0, 0, 0) } : null;
        public KeySetting FindSettingParam(long a) => a is Jump or Sit or Slot or Free12 or Shoulder ? new KeySetting(a, 2, 0, 0, 0) : null;
        public int FindKeyByActionAndPriority(long a, int p)
        {
            foreach (var (k, v) in Bound) if (v.Action == a && v.Priority == p) return k;
            return 0;
        }
        public long GetKeyAction(int k) => Bound.TryGetValue(k, out var v) ? v.Action : 0;
        public string GetKeyName(int k) => k == 0 ? "" : "k" + k;
        public string ActionName(long a) => "a" + a;
        public bool IsKeyRebindable(int k) => !Fixed.Contains(k);
        public bool IsListedInCategory12(long a) => a == Free12;
        public bool IsQuickSlotAction(long a) => a == Slot;
        public bool IsPrefixOnlyAction(long a) => a == Shoulder;
        public bool IsShoulderKey(int k) => k is >= 0x96 and <= 0x99;
        public bool IsGamepadKey(long k) => k > 0x91 && k < 0xb3;   // KeyTable.IsGamepadKey: the mouse keys 0xc9.. are none
        public bool IsShoulderPadCombo(int k) => k >= 0x1000;
        public bool BindEdited(int key, int type, long action, int priority, int oldKey)
        {
            Binds.Add($"{key:x} {action} {priority}");
            if (action == 0) { Bound.Remove(key); return true; }
            Bound.Remove(key);
            foreach (var (k, v) in Bound.ToArray()) if (v.Action == action && v.Priority == priority) Bound.Remove(k);
            Bound[key] = (action, priority);
            return true;
        }
    }

    static (GameOptionDialog, FakeHost, InputOptionPage, EditKeys) OpenKeyEdit()
    {
        var keys = new EditKeys();
        var h = new FakeHost { Keys = keys };
        var (d, _) = Open(h);
        d.Call("OnOpenTab", 8);
        d.Call("OnTabInit", 8);
        return (d, h, (InputOptionPage)d.GetPageByIndex(8), keys);
    }

    [Test]
    public void FocusInUnbindsTheSlotAndBlocksTheKeys()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        Assert.That(page.IsEditing, Is.False);
        d.Call("onFocusInPrimary", "200001");
        Assert.That(page.IsEditing, Is.True);
        Assert.That(d.IsEditingKey, Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.Zero, "the slot is unbound while it waits for a key");
        Assert.That(h.Log, Does.Contain("keys blocked"));
        Assert.That(h.Log, Does.Contain("apply True"));
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        d.Call("onFocusInPrimary", "0");
        Assert.That(page.HasChanges(), Is.EqualTo(1), "an unknown action still marks the page changed");
    }

    [Test]
    public void AMouseButtonKeyBindsTheSlotLikeAKeyboardKey()
    {
        var (d, _, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0xca), Is.True, "the middle button (button id 202 - 200 = 2) is a key id the editor takes");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0xca));
        Assert.That(page.IsEditing, Is.False);
    }

    [Test]
    public void AModifierWaitsAndAWheelNotchUnderItBindsTheWheelKey()
    {
        var (d, _, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x1d), Is.True, "Ctrl down is taken but binds nothing yet");
        Assert.That(page.IsEditing, Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.Zero);
        Assert.That(d.OnKeyId(WheelKeys.IdOf(WheelKeys.Modifier.Ctrl, up: true)), Is.True, "Ctrl+wheel up");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0xb3));
        Assert.That(page.IsEditing, Is.False);
        Assert.That(d.OnKeyUpId(0x1d), Is.False, "the Ctrl release after the bind changes nothing");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0xb3));
    }

    [Test]
    public void AModifierAloneBindsWhenItIsReleased()
    {
        var (d, _, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x2a);
        Assert.That(page.IsEditing, Is.True);
        Assert.That(d.OnKeyUpId(0x2a), Is.True, "Shift released with no notch: Shift itself is the key");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x2a));
        Assert.That(page.IsEditing, Is.False);
    }

    [Test]
    public void AKeyPressedUnderAModifierBindsThatKey()
    {
        var (d, _, _, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x38);
        Assert.That(d.OnKeyId(0x20), Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x20));
        Assert.That(d.OnKeyUpId(0x38), Is.False, "the Alt release binds nothing more");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x20));
    }

    [Test]
    public void AWheelKeyIntoThePadSlotIsRefused()
    {
        var (d, h, _, keys) = OpenKeyEdit();
        d.Call("onFocusInThirdly", "200001");
        d.OnKeyId(WheelKeys.IdOf(WheelKeys.Modifier.Alt, up: false));
        Assert.That(h.TextBoxes.Last().Text, Is.EqualTo("#855"));
        Assert.That(keys.Bound.ContainsKey(0xb8), Is.False);
    }

    [Test]
    public void ACapturedKeyBindsTheSlotAndFreesTheKeysAfter300Ms()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        h.Now = 1000;
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x20), Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x20));
        Assert.That(page.IsEditing, Is.False);
        Assert.That(d.OnKeyId(0x21), Is.False, "no edit: the key goes on to the dialog");
        h.Now = 1299;
        d.Update();
        Assert.That(h.Log, Does.Not.Contain("keys free"));
        h.Now = 1300;
        d.Update();
        Assert.That(h.Log, Does.Contain("keys free"));
        Assert.That(h.Log.Count(l => l == "keys free"), Is.EqualTo(1));
    }

    [Test]
    public void AKeyOfAnotherActionAsksFirst()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x1f), Is.True);
        Assert.That(h.TextBoxes.Select(b => (b.Text, b.Type, b.Tag)), Is.EqualTo(new[] { ("#84f:a200002", 1, "31") }));
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.Zero, "not bound before the answer");
        Assert.That(d.OnKeyId(0x22), Is.False, "the confirm box takes the keys");
        page.OnMessage("31", 0);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x1f));
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Sit, 0), Is.Zero, "the other action loses the key");
        Assert.That(h.Log, Does.Contain("next box"));
        Assert.That(page.IsEditing, Is.False);
    }

    [Test]
    public void ANoPutsTheOldKeyBack()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x1f);
        page.OnMessage("31", 1);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x26));
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Sit, 0), Is.EqualTo(0x1f));
        Assert.That(h.Log, Does.Contain("keys free"));
    }

    [Test]
    public void AQuickSlotNameCarriesItsKeyAndCategory12ReplacesWithoutAsking()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x2c);
        Assert.That(h.TextBoxes[^1].Text, Is.EqualTo("#84f:a200003[k44]"));
        page.OnMessage("44", 1);
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x2d), Is.True);
        Assert.That(h.TextBoxes, Has.Count.EqualTo(1), "an action of category 12 is replaced without the question");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x2d));
    }

    [Test]
    public void AKeyThatCannotBeBoundGivesTheNoticeAndKeepsWaiting()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x01), Is.True, "taken, so the dialog does not close on it");
        Assert.That(h.Log, Does.Contain("notice 84c"));
        Assert.That(page.IsEditing, Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.Zero);
    }

    [Test]
    public void TheKeyKindMustFitTheSlot()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x92), Is.True, "the refused key does nothing else");   // a pad key into a keyboard slot
        Assert.That(h.TextBoxes.Last().Text, Is.EqualTo("#854"));
        Assert.That(h.TextBoxes.Last().Type, Is.Zero);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x26), "the edit is cancelled: the old key is back");
        page.OnMessage("", 0);
        d.Call("onFocusInThirdly", "200001");
        Assert.That(d.OnKeyId(0x20), Is.True, "nor does a keyboard key");   // a keyboard key into the pad slot
        Assert.That(h.TextBoxes.Last().Text, Is.EqualTo("#855"));
        page.OnMessage("", 0);
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x97);   // a shoulder key into an ordinary action
        Assert.That(h.TextBoxes.Last().Text, Is.EqualTo("#854"));
    }

    [Test]
    public void AShoulderActionTakesOnlyAShoulderKey()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "900009");   // an action the table has no setting for
        Assert.That(page.IsEditing, Is.False, "no such action");
        d.Call("onFocusInPrimary", EditKeys.Shoulder.ToString());
        d.OnKeyId(0x20);
        Assert.That(h.TextBoxes.Last().Text, Is.EqualTo("#853"));
    }

    [Test]
    public void FocusOutCloseAndResetLeaveTheEdit()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.Call("onFocusOutPrimary", "200001");
        Assert.That(page.IsEditing, Is.False);
        Assert.That(h.Log, Does.Contain("keys free"));
        d.Call("onFocusInPrimary", "200001");
        d.Close();
        Assert.That(page.IsEditing, Is.False);
        d.Call("onFocusInPrimary", "200001");
        page.Open(0);
        Assert.That((page.IsEditing, page.HasChanges()), Is.EqualTo((false, 0)), "the open refresh clears the edit and the changed mark");
    }

    [Test]
    public void ThePadsShoulderKeyBindsWhenLetGo()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInThirdly", "200001");
        Assert.That(d.OnPadKeys(0x96, 0x96), Is.False, "the shoulder alone is held");
        Assert.That(d.OnPadKeys(0x96, 0x1000), Is.False, "a combine key with it is waited out");
        Assert.That(d.OnPadKeys(0, 0), Is.False, "nothing held and nothing remembered");
        Assert.That(d.OnPadKeys(0x96, 0x96), Is.False);
        Assert.That(d.OnPadKeys(0, 0), Is.True, "the shoulder let go is the key");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 2), Is.EqualTo(0x96));
        d.Call("onFocusInThirdly", "200001");
        Assert.That(d.OnPadKeys(0x96, 0x93), Is.True, "another key held with the shoulder key is the capture");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 2), Is.EqualTo(0x93));
    }

    [Test]
    public void ASavedPageHasNoChanges()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        d.Call("onFocusInPrimary", "200001");
        d.OnKeyId(0x20);
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        page.Save();
        Assert.That(page.HasChanges(), Is.Zero);
    }

    [Test]
    public void StatusTabTogglesDisplayMyHpGaugeOnSave()
    {
        var h = new FakeHost();
        var d = new GameOptionDialog(h);
        var page = (StatusOptionPage)d.Page(3);
        Assert.That(h.Opt.StatusOption.DisplayMyHpGauge, Is.False, "default is false (FUN_14125bdd0)");

        page.Open(1);
        page.OnTabInit();
        Assert.That(h.T.Selected["m_displayMyHpGauge"], Is.False);

        h.T.Selected["m_displayMyHpGauge"] = true;
        page.ReadControls();
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        page.Save();
        Assert.That(h.Opt.StatusOption.DisplayMyHpGauge, Is.True);
        Assert.That(page.HasChanges(), Is.Zero);

        h.T.Selected["m_displayMyHpGauge"] = false;
        page.ReadControls();
        page.Save();
        Assert.That(h.Opt.StatusOption.DisplayMyHpGauge, Is.False);
    }

    sealed class FilterAndClearKeys : IKeyTable
    {
        public const long Jump = 200001, Sit = 200002, Locked = 200003, PadOnly = 200004, Shoulder = 0xc3501;
        public readonly Dictionary<int, (long Action, int Priority)> Bound = new()
        {
            [0x39] = (Jump, 0),
            [0x26] = (Jump, 1),
            [0x9a] = (Jump, 2),
            [0x1f] = (Sit, 0),
            [0x9b] = (Sit, 2),
            [0x10] = (Locked, 0),
            [0x9c] = (PadOnly, 2),
            [0x96] = (Shoulder, 2),
        };
        public IReadOnlyList<KeySetting> GetSettingList(int c) => c switch
        {
            9 => new[]
            {
                new KeySetting(Jump, 2, 0, 0, 0),
                new KeySetting(Sit, 2, 0, 0, 0),
                new KeySetting(Locked, 2, 1, 1, 1),
                new KeySetting(Shoulder, 2, 1, 1, 0),
            },
            12 => new[] { new KeySetting(PadOnly, 2, 1, 1, 0) },
            _ => null,
        };
        public KeySetting FindSettingParam(long a)
        {
            foreach (int c in new[] { 9, 12 })
                foreach (var s in GetSettingList(c))
                    if (s.Action == a) return s;
            return null;
        }
        public int FindKeyByActionAndPriority(long a, int p)
        {
            foreach (var (k, v) in Bound) if (v.Action == a && v.Priority == p) return k;
            return 0;
        }
        public string GetKeyName(int k) => k switch
        {
            0x39 => "Space",
            0x26 => "L",
            0x1f => "S",
            0x10 => "Q",
            0x9a => "PadA",
            0x9b => "PadB",
            0x9c => "PadX",
            0x96 => "PadLB",
            _ => "",
        };
        public string ActionName(long a) => a switch
        {
            Jump => "Jump",
            Sit => "Sit Down",
            Locked => "Fixed Action",
            PadOnly => "Pad Interact",
            Shoulder => "Combo Prefix",
            _ => "",
        };
        public bool IsPrefixOnlyAction(long a) => a == Shoulder;
        public bool BindEdited(int key, int type, long action, int priority, int oldKey)
        {
            if (action == 0) { Bound.Remove(key); return true; }
            Bound[key] = (action, priority);
            return true;
        }
    }

    [Test]
    public void InputPageFiltersByActionOrBindingAndClearsKeyboardAndPadRows()
    {
        var keys = new FilterAndClearKeys();
        var h = new FakeHost { Keys = keys };
        h.Features.Add(0xb5);   // gamepad enabled
        var (d, _) = Open(h);
        // With 0xb5: page 8 is GamePad, page 9 is Action (tab 9), page 12 is Gamepad keys (tab 12).
        d.Call("OnOpenTab", 9);
        d.Call("OnTabInit", 9);
        var actionPage = (InputOptionPage)d.GetPageByIndex(9);
        Assert.That(h.T.KeyRows[9].Count, Is.EqualTo(4));
        Assert.That(h.T.KeyRows[9][0].IsClearable(), Is.True, "Jump has unlocked bindings");
        Assert.That(h.T.KeyRows[9][2].IsClearable(), Is.False, "Locked row cannot be cleared");
        Assert.That(h.T.KeyRows[9][3].IsClearable(), Is.False, "Prefix-only shoulder row cannot be cleared");

        // Filter by action name (case-insensitive)
        d.Call("onKeyFilter", "sit");
        Assert.That(h.T.KeyRows[9].Select(r => r.Label), Is.EqualTo(new[] { "Sit Down" }));
        // Filter by keyboard binding name
        d.Call("onKeyFilter", "space");
        Assert.That(h.T.KeyRows[9].Select(r => r.Label), Is.EqualTo(new[] { "Jump" }));
        // Filter by gamepad binding name
        d.Call("onKeyFilter", "padb");
        Assert.That(h.T.KeyRows[9].Select(r => r.Label), Is.EqualTo(new[] { "Sit Down" }));
        // Clear filter restores all rows
        d.Call("onKeyFilter", "");
        Assert.That(h.T.KeyRows[9].Count, Is.EqualTo(4));

        // Clear single keyboard primary slot via onClearKey
        d.Call("onClearKey", FilterAndClearKeys.Jump.ToString(), 0);
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Jump, 0), Is.Zero);
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Jump, 1), Is.EqualTo(0x26), "secondary kept");
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Jump, 2), Is.EqualTo(0x9a), "pad kept");
        Assert.That(actionPage.HasChanges(), Is.EqualTo(1));
        Assert.That(h.Log, Does.Contain("apply True"));

        // Clear entire row (remaining secondary + pad) via onClearRow
        d.Call("onClearRow", FilterAndClearKeys.Jump.ToString());
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Jump, 1), Is.Zero);
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Jump, 2), Is.Zero);
        Assert.That(h.T.KeyRows[9][0].IsClearable(), Is.False, "no bound unlocked keys remain");

        // Locked row and prefix-only shoulder row refuse clear
        Assert.That(actionPage.ClearRow(FilterAndClearKeys.Locked.ToString()), Is.False);
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Locked, 0), Is.EqualTo(0x10));
        Assert.That(actionPage.ClearRow(FilterAndClearKeys.Shoulder.ToString()), Is.False);
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.Shoulder, 2), Is.EqualTo(0x96));

        // Gamepad category tab (category 12, tab index 12) also filters and clears pad rows
        d.Call("OnOpenTab", 12);
        d.Call("OnTabInit", 12);
        Assert.That(h.T.KeyRows[12].Count, Is.EqualTo(1));
        Assert.That(h.T.KeyRows[12][0].IsClearable(), Is.True);
        d.Call("onKeyFilter", "padx");
        Assert.That(h.T.KeyRows[12].Count, Is.EqualTo(1));
        d.Call("onKeyFilter", "nomatch");
        Assert.That(h.T.KeyRows[12].Count, Is.Zero);
        d.Call("onKeyFilter", "");
        d.Call("onClearRow", FilterAndClearKeys.PadOnly.ToString());
        Assert.That(keys.FindKeyByActionAndPriority(FilterAndClearKeys.PadOnly, 2), Is.Zero);
        Assert.That(h.T.KeyRows[12][0].IsClearable(), Is.False);
    }

    sealed class DisconnectedMonitorStore : IExperimentalStore
    {
        public int Monitor = 1;   // saved Monitor 2, now unplugged (only monitor 0 is connected)
        public readonly List<string> Saved = new();
        public bool Get(string key) => false;
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public IReadOnlyList<(string Label, int Index)> Choices(string key) => key == "monitor"
            ? MonitorChoice.BuildRows(new[] { new MonitorInfo(0, 1920, 1080, true) })
            : null;
        public int GetChoice(string key) => key == "monitor" ? Monitor : MonitorChoice.Primary;
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { if (k == "monitor") Monitor = v; Saved.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void DisconnectedSavedMonitorKeepsGraphicsTabCleanOnOpen()
    {
        var store = new DisconnectedMonitorStore { Monitor = 1 };
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();
        var gfx = d.ExtrasOf(OwnOptionTab.Graphics);
        d.Call("OnOpenTab", 6);
        d.Call("OnTabInit", 6);
        Assert.That(d.IsNoPageChanged(), Is.True, "opening Graphics with a disconnected saved monitor must not mark the page dirty");
        Assert.That(gfx.HasChanges(), Is.Zero);
        Assert.That(h.T.GetSelectedItemIndex("m_monitor"), Is.EqualTo(1), "disconnected saved monitor remains selected");

        // Explicitly switching to Primary (row 0 -> Index -1) marks the page dirty and saves -1.
        h.T.SetSelectedIndex("m_monitor", 0);
        Assert.That(d.IsNoPageChanged(), Is.False);
        Assert.That(gfx.HasChanges(), Is.EqualTo(1));
        d.Call("OnSave");
        Assert.That(store.Saved, Is.EqualTo(new[] { "monitor=-1" }));
        Assert.That(store.Monitor, Is.EqualTo(MonitorChoice.Primary));
    }

    [Test]
    public void ClearKeyAndClearRowIgnoreCallsWhileConflictConfirmIsActive()
    {
        var (d, h, page, keys) = OpenKeyEdit();
        keys.Bound[0x27] = (EditKeys.Jump, 1);

        // Begin editing Jump primary (0x26), then press Sit's bound key (0x1f) to trigger the 0x84f conflict confirm box.
        d.Call("onFocusInPrimary", "200001");
        Assert.That(d.OnKeyId(0x1f), Is.True);
        Assert.That(h.TextBoxes.Count, Is.EqualTo(1), "conflict confirmation box is active");

        // Programmatic ClearKey / ClearRow must refuse while confirm is active so the pending edit is not cancelled.
        Assert.That(page.ClearKey("200001", 1), Is.False);
        Assert.That(page.ClearRow("200002"), Is.False);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 1), Is.EqualTo(0x27), "secondary untouched during confirm");
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Sit, 0), Is.EqualTo(0x1f), "conflicting row untouched during confirm");

        // Answering YES on the still-active conflict box completes the swap as intended.
        page.OnMessage("31", 0);
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Jump, 0), Is.EqualTo(0x1f));
        Assert.That(keys.FindKeyByActionAndPriority(EditKeys.Sit, 0), Is.Zero);
    }

    static string FindGameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null;
    }

    static string ExtractMethodBody(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), $"signature not found: {signature}");
        int open = source.IndexOf('{', start);
        Assert.That(open, Is.GreaterThanOrEqualTo(0), $"opening brace not found for: {signature}");
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0)
                return source[open..(i + 1)];
        }
        Assert.Fail($"unterminated method body for: {signature}");
        return null;
    }

    [Test]
    public void HudFocusNotificationMatchesGameFlowMinimizedAndRendererActivity()
    {
        string gameDir = FindGameDir();
        string flowBody = ExtractMethodBody(File.ReadAllText(Path.Combine(gameDir, "flow", "GameFlow.cs")), "public override void _Notification(int what)");
        string hudBody = ExtractMethodBody(File.ReadAllText(Path.Combine(gameDir, "ui", "HudScene.FieldShortcuts.cs")), "public override void _Notification(int what)");

        Assert.That(flowBody, Does.Contain("DisplayServer.WindowMode.Minimized"));
        Assert.That(flowBody, Does.Contain("TabOutAlertHost.SetFocused(focused && !minimized)"));
        Assert.That(flowBody, Does.Contain("RendererSettings.SetWindowActivity(focused, minimized)"));
        Assert.That(flowBody, Does.Contain("SoundBuses.AppFocus(focused && !minimized)"));

        // HudScene._Notification runs after autoload GameFlow and must not overwrite its !minimized state on FocusIn.
        Assert.That(hudBody, Does.Contain("DisplayServer.GetName() != \"headless\""), "HudScene focus handler checks headless before WindowGetMode");
        Assert.That(hudBody, Does.Contain("DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized"), "HudScene focus handler checks Minimized");
        Assert.That(hudBody, Does.Not.Contain("TabOutAlertHost.SetFocused(true)"), "HudScene must not set TabOutAlertHost focused unconditionally");
        Assert.That(hudBody, Does.Not.Contain("SoundBuses.AppFocus(true)"), "HudScene must not set SoundBuses focused unconditionally");
        Assert.That(hudBody, Does.Contain("RendererSettings.SetWindowActivity(true, minimized)"), "HudScene focus-in updates RendererSettings window activity");
        Assert.That(hudBody, Does.Contain("RendererSettings.SetWindowActivity(false, minimized)"), "HudScene focus-out updates RendererSettings window activity");
        Assert.That(hudBody, Does.Contain("TabOutAlertHost.SetFocused(active)").Or.Contain("TabOutAlertHost.SetFocused(!minimized)"));
        Assert.That(hudBody, Does.Contain("SoundBuses.AppFocus(active)").Or.Contain("SoundBuses.AppFocus(!minimized)"));
    }

    [Test]
    public void SettingsReloadFromDiskReappliesAllLiveOptionsAtOnce()
    {
        string gameDir = FindGameDir();
        string settingsSrc = File.ReadAllText(Path.Combine(gameDir, "scripts", "Settings.cs"));
        string reloadBody = ExtractMethodBody(settingsSrc, "public static void ReloadFromDisk()");
        string backupHostSrc = File.ReadAllText(Path.Combine(gameDir, "scripts", "SettingsBackupHost.cs"));
        string importBody = ExtractMethodBody(backupHostSrc, "public static SettingsImportResult ImportNow(");

        // ImportNow invokes Settings.ReloadFromDisk() once on import (event-driven, no per-frame polling).
        Assert.That(importBody, Does.Contain("Settings.ReloadFromDisk();"));

        // Every live Experimental option host must be re-applied inside Settings.ReloadFromDisk().
        string[] requiredLiveApplies =
        {
            "StreamerModeChanged?.Invoke(",
            "RendererSettings.ApplyFsr();",
            "RendererSettings.ApplyAnisotropic();",
            "RendererSettings.ApplyScreenAa();",
            "RendererSettings.ApplyFrameLimit();",
            "RendererSettings.ApplyColourBlind();",
            "RendererSettings.ApplyEffectOpacity();",
            "HdrOutput.Apply();",
            "GameTts.ApplySettings();",
            "SoundBuses.ApplyBackgroundAudio();",
            "Ui.UiScale.SetExtraScale(UiScale);",
            "Ui.UiScale.SetHudMaxAspect(HudMaxAspect);",
            "Field.Active?.ApplyExperimentalCamera();",
            "Field.Active?.ApplyViewDistance();",
            "ScreenMode.SetMonitor(",
            "NotifyChatOptionsChanged();",
            "NotifyCombatOptionsChanged();",
            "NotifyWorldMapZoomGlideChanged();",
            "DiscordPresence.ApplySettings();",
            "ScreenMode.ApplyUiNativeRes();",
        };
        foreach (string call in requiredLiveApplies)
            Assert.That(reloadBody, Does.Contain(call), $"Settings.ReloadFromDisk() must re-apply live option via {call}");

        // Monitor switch only runs when the imported value actually changed Monitor.
        Assert.That(reloadBody, Does.Contain("prevMonitor"), "ReloadFromDisk captures previous Monitor before clearing cache");
        Assert.That(reloadBody, Does.Contain("prevMonitor != nextMonitor"), "ReloadFromDisk calls ScreenMode.SetMonitor only when Monitor changed");
        Assert.That(reloadBody, Does.Contain("windowEdgeSnap = null;"), "ReloadFromDisk clears cached window_edge_snap");
        Assert.That(reloadBody, Does.Contain("headphoneSpatialAudio = null;"), "ReloadFromDisk clears cached headphone_spatial_audio");
        Assert.That(reloadBody, Does.Contain("SoundBuses.ApplySpatialAudio();"), "ReloadFromDisk re-applies headphone_spatial_audio live");
        Assert.That(reloadBody, Does.Contain("windowAnimation = null;"), "ReloadFromDisk clears cached window_animation");
        Assert.That(reloadBody, Does.Contain("uiScrollSpeed = null;"), "ReloadFromDisk clears cached ui_scroll_speed");
        Assert.That(reloadBody, Does.Contain("worldMapZoomGlide = null;"), "ReloadFromDisk clears cached world_map_zoom_glide");
        Assert.That(reloadBody, Does.Contain("uiNativeRes = null;"), "ReloadFromDisk clears cached ui_native_res");
        Assert.That(reloadBody, Does.Contain("masterLimiter = null;"), "ReloadFromDisk clears cached master_limiter");
        Assert.That(reloadBody, Does.Contain("softVolumeSteps = null;"), "ReloadFromDisk clears cached soft_volume_steps");
        Assert.That(reloadBody, Does.Contain("MasterLimiter.Apply();"), "ReloadFromDisk re-applies master_limiter live");
        Assert.That(reloadBody, Does.Contain("SoundBuses.ApplySoftVolumeSteps();"), "ReloadFromDisk re-applies soft_volume_steps live");
    }

    sealed class CountingStore : IExperimentalStore
    {
        public int ShownCalls, ChoicesCalls;
        public bool Get(string key) => false;
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public bool Shown(string key) { ShownCalls++; return true; }
        public IReadOnlyList<(string Label, int Index)> Choices(string key) { ChoicesCalls++; return null; }
    }

    [Test]
    public void ExperimentalOptionPageDefersStoreQueriesUntilFirstOpenOrRowsRead()
    {
        var store = new CountingStore();
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        var page = (OwnOptionPage)d.PageOf(OwnOptionTab.Lighting);
        d.OnLoadComplete();
        // Opening the dialog must not touch any tab's Shown/Choices or layout before that tab is opened.
        Assert.That(store.ShownCalls, Is.Zero, "Shown is not queried before a tab is opened");
        Assert.That(store.ChoicesCalls, Is.Zero, "dynamic Choices (monitor list) is not queried before Graphics is opened");
        Assert.That(page.HasChanges(), Is.Zero);
        Assert.That(d.ExtrasOf(OwnOptionTab.Graphics).HasChanges(), Is.Zero);
        Assert.That(store.ShownCalls, Is.Zero, "HasChanges on unopened tabs does not trigger layout");

        // Accessing Experimental Rows queries only Experimental's keys (never Graphics' monitor list).
        Assert.That(page.Rows.Count, Is.GreaterThan(0));
        Assert.That(store.ShownCalls, Is.EqualTo(7), "the Lighting page queries Shown only for its 7 keys");
        Assert.That(store.ChoicesCalls, Is.Zero, "opening Experimental never enumerates monitors");
        int shownAfterExp = store.ShownCalls;
        Assert.That(page.Has("path_tracing"), Is.True);
        Assert.That(store.ShownCalls, Is.EqualTo(shownAfterExp), "Experimental layout is cached after first build");

        // Accessing Graphics Rows queries Graphics' keys including dynamic monitor Choices once.
        var gfx = d.ExtrasOf(OwnOptionTab.Graphics);
        Assert.That(gfx.Rows.Count, Is.GreaterThan(0));
        Assert.That(store.ChoicesCalls, Is.EqualTo(1), "Graphics queries dynamic monitor Choices once");
        int shownAfterGfx = store.ShownCalls;
        Assert.That(gfx.Has("frame_rate_loss"), Is.True);
        Assert.That(store.ShownCalls, Is.EqualTo(shownAfterGfx), "Graphics layout is cached after first build");
        Assert.That(store.ChoicesCalls, Is.EqualTo(1));
    }

    internal sealed class FullTabStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Ints = new();
        public readonly Dictionary<string, float> Numbers = new();
        public readonly Dictionary<string, int> ChoiceInts = new();
        public readonly Dictionary<string, string> ChoiceStrings = new();
        public readonly Dictionary<string, string> Locks = new();
        public readonly HashSet<string> Hidden = new();
        public readonly List<string> Saves = new();
        public readonly List<string> Actions = new();

        public bool Shown(string key) => !Hidden.Contains(key);

        public bool Get(string key) => Bools.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultOf(key);
        public int GetInt(string key) => Ints.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultInt(key);
        public float GetNumber(string key) => Numbers.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultNumber(key);
        public string Lock(string key) => Locks.GetValueOrDefault(key);
        public IReadOnlyList<(string Label, int Index)> Choices(string key) => key == "monitor"
            ? MonitorChoice.BuildRows(new[] { new MonitorInfo(0, 1920, 1080, true), new MonitorInfo(1, 2560, 1440, false) })
            : null;
        public int GetChoice(string key) => ChoiceInts.TryGetValue(key, out var v) ? v : (key == "monitor" ? MonitorChoice.Primary : 0);
        public string GetChoiceValue(string key) => ChoiceStrings.GetValueOrDefault(key) ?? "";
        public IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) => key switch
        {
            "tts_voice" => new[] { ("auto", "Auto"), ("v1", "Voice 1") },
            "audio_device" => new[] { ("Default", "System default"), ("Headphones", "Headphones") },
            "tts_rate" => new[] { ("0.75", "0.75x"), ("1.0", "1.0x"), ("1.5", "1.5x") },
            "text_size" => new[] { ("100", "100%"), ("125", "125%") },
            _ => Array.Empty<(string, string)>(),
        };
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { foreach (var (k, v) in values) { Bools[k] = v; Saves.Add($"{k}={v}"); } }
        public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) { Ints[k] = v; Saves.Add($"{k}={v}"); } }
        public void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values) { foreach (var (k, v) in values) { Numbers[k] = v; Saves.Add($"{k}={v:0}"); } }
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) { ChoiceInts[k] = v; Saves.Add($"{k}={v}"); } }
        public void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values) { foreach (var (k, v) in values) { ChoiceStrings[k] = v; Saves.Add($"{k}={v}"); } }
        public void InvokeAction(string key) => Actions.Add(key);
    }

    /// <summary>Every port-added setting and action key is shown on exactly one target tab (never missing, never
    /// duplicated), with the target section headers in order on each tab.</summary>
    [Test]
    public void EveryPortAddedKeyAppearsOnExactlyOneTargetTab()
    {
        var store = new FullTabStore();
        var h = new FakeHost { OwnTabIndex = 13 };
        h.Features.Add(0xb5);   // the pad buttons entry shows only with the pad feature
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();

        var expectedTabs = new Dictionary<string, OwnOptionTab>
        {
            // Game > Camera
            ["camera_fov"] = OwnOptionTab.Camera,
            ["camera_zoom_max"] = OwnOptionTab.Camera,
            ["quick_prop_fade"] = OwnOptionTab.Camera,
            ["smooth_camera_switch"] = OwnOptionTab.Camera,
            ["smooth_camera_cuts"] = OwnOptionTab.Camera,
            ["mount_glide_camera"] = OwnOptionTab.Camera,
            ["void_fall_fade"] = OwnOptionTab.Camera,
            ["camera_smooth_collision"] = OwnOptionTab.Camera,
            ["camera_smooth_follow"] = OwnOptionTab.Camera,
            ["camera_zoom_no_stop"] = OwnOptionTab.Camera,
            ["camera_mouse_sensitivity"] = OwnOptionTab.Camera,
            ["camera_mouse_invert_y"] = OwnOptionTab.Camera,
            // Game > Movement
            ["ground_snap"] = OwnOptionTab.Movement,
            ["ceiling_bump"] = OwnOptionTab.Movement,
            ["stair_smooth"] = OwnOptionTab.Movement,
            ["opposite_keys_last_wins"] = OwnOptionTab.Movement,
            ["crisp_diagonal_release"] = OwnOptionTab.Movement,
            ["responsive_rope"] = OwnOptionTab.Movement,
            // Controls > Gamepad Settings
            ["camera_pad_sensitivity"] = OwnOptionTab.GamePad,
            ["camera_pad_invert_y"] = OwnOptionTab.GamePad,
            ["pad_dead_zone"] = OwnOptionTab.GamePad,
            ["original_stick_deadzone"] = OwnOptionTab.GamePad,
            ["pad_rumble_strength"] = OwnOptionTab.GamePad,
            ["pad_radial"] = OwnOptionTab.GamePad,
            ["pad_prompt_style"] = OwnOptionTab.GamePad,
            ["pad_keys"] = OwnOptionTab.GamePad,
            // Controls > Touch
            ["touch_mode"] = OwnOptionTab.Touch,
            ["touch_windows"] = OwnOptionTab.Touch,
            ["touch_size"] = OwnOptionTab.Touch,
            ["touch_opacity"] = OwnOptionTab.Touch,
            ["touch_left_handed"] = OwnOptionTab.Touch,
            ["touch_menu_side"] = OwnOptionTab.Touch,
            ["touch_compact"] = OwnOptionTab.Touch,
            ["touch_keep_page"] = OwnOptionTab.Touch,
            ["touch_compact_controls"] = OwnOptionTab.Touch,
            ["touch_fade"] = OwnOptionTab.Touch,
            ["touch_page_return"] = OwnOptionTab.Touch,
            ["touch_camera_drag"] = OwnOptionTab.Touch,
            ["touch_compact_chat"] = OwnOptionTab.Touch,
            ["touch_item1"] = OwnOptionTab.Touch,
            ["touch_item2"] = OwnOptionTab.Touch,
            ["touch_chain_place"] = OwnOptionTab.Touch,
            ["touch_chain1"] = OwnOptionTab.Touch,
            ["touch_chain2"] = OwnOptionTab.Touch,
            ["touch_chain3"] = OwnOptionTab.Touch,
            ["touch_chain4"] = OwnOptionTab.Touch,
            // Game > Interface
            ["ui_scale"] = OwnOptionTab.Interface,
            ["hud_max_aspect"] = OwnOptionTab.Interface,
            ["ui_native_res"] = OwnOptionTab.Interface,
            // Game > Windows
            ["remember_utility_panels"] = OwnOptionTab.Windows,
            // Game > Interface
            ["classic_system_banners"] = OwnOptionTab.Interface,
            ["menu_button_labels"] = OwnOptionTab.Interface,
            // Game > Windows
            ["minimap_tab_toggle"] = OwnOptionTab.Windows,
            ["minimap_wheel_zoom"] = OwnOptionTab.Windows,
            ["window_edge_snap"] = OwnOptionTab.Windows,
            // Game > Interface
            ["original_reward_toasts"] = OwnOptionTab.Interface,
            ["original_inventory"] = OwnOptionTab.Interface,
            // Game > Windows
            ["world_map_zoom_glide"] = OwnOptionTab.Windows,
            ["msgbox_close_fade"] = OwnOptionTab.Windows,
            ["msgbox_key_hints"] = OwnOptionTab.Windows,
            // Game > Interface
            ["system_cursor"] = OwnOptionTab.Interface,
            ["cursor_size"] = OwnOptionTab.Interface,
            // Game > Windows
            ["tooltip_delay"] = OwnOptionTab.Windows,
            ["window_animation"] = OwnOptionTab.Windows,
            ["ui_scroll_speed"] = OwnOptionTab.Windows,
            ["talk_single_click"] = OwnOptionTab.Windows,
            ["talk_fast"] = OwnOptionTab.Windows,
            // Game > Screenshots
            ["screenshot_png"] = OwnOptionTab.Screenshots,
            ["screenshot_details"] = OwnOptionTab.Screenshots,
            ["screenshot_map_name"] = OwnOptionTab.Screenshots,
            ["screenshot_shift_no_ui"] = OwnOptionTab.Screenshots,
            // Game > Backup & Support
            ["update_check"] = OwnOptionTab.Backup,
            ["export_settings"] = OwnOptionTab.Backup,
            ["import_settings"] = OwnOptionTab.Backup,
            ["settings_profiles"] = OwnOptionTab.Backup,
            ["bug_report_copy"] = OwnOptionTab.Backup,
            // Game > Screenshots
            ["open_screenshot_folder"] = OwnOptionTab.Screenshots,
            // Game > Backup & Support
            ["open_log_folder"] = OwnOptionTab.Backup,
            ["quick_setup"] = OwnOptionTab.Backup,
            ["whats_new"] = OwnOptionTab.Backup,
            // Game > Windows
            ["map_pins"] = OwnOptionTab.Windows,
            // Game > Housing
            ["export_house_layout"] = OwnOptionTab.Housing,
            ["import_house_layout"] = OwnOptionTab.Housing,
            ["clear_house_layout"] = OwnOptionTab.Housing,
            // Game > Combat
            ["original_hit_shake"] = OwnOptionTab.Combat,
            ["instant_hit_feedback"] = OwnOptionTab.Combat,
            ["buff_expiring_pulse"] = OwnOptionTab.Combat,
            // Game > Battle Text
            ["damage_number_spread"] = OwnOptionTab.Battle,
            ["meso_pickup_sum"] = OwnOptionTab.Battle,
            // Game > Combat
            ["aoe_telegraph_projection"] = OwnOptionTab.Combat,
            ["quickslot_unusable_cues"] = OwnOptionTab.Combat,
            ["inactive_bar_cooldowns"] = OwnOptionTab.Combat,
            ["low_hp_urgency"] = OwnOptionTab.Combat,
            ["boss_debuff_filter"] = OwnOptionTab.Combat,
            ["boss_hp_format"] = OwnOptionTab.Combat,
            // Game > Battle Text
            ["damage_number_format"] = OwnOptionTab.Battle,
            // Game > Combat
            ["cooldown_ready_alert"] = OwnOptionTab.Combat,
            ["party_effect_opacity"] = OwnOptionTab.Combat,
            ["other_effect_opacity"] = OwnOptionTab.Combat,
            ["party_support_zones"] = OwnOptionTab.Combat,
            // Game > Battle Text
            ["damage_text_scale"] = OwnOptionTab.Battle,
            // Game > Chat
            ["chat_timestamps"] = OwnOptionTab.Chat,
            ["chat_timestamp_seconds"] = OwnOptionTab.Chat,
            ["chat_copy"] = OwnOptionTab.Chat,
            ["chat_log_file"] = OwnOptionTab.Chat,
            ["chat_web_links"] = OwnOptionTab.Chat,
            ["chat_name_mark"] = OwnOptionTab.Chat,
            // Game > Notifications
            ["alert_flash"] = OwnOptionTab.Notifications,
            ["alert_desktop"] = OwnOptionTab.Notifications,
            ["alert_whisper"] = OwnOptionTab.Notifications,
            ["alert_party_invite"] = OwnOptionTab.Notifications,
            ["alert_trade_request"] = OwnOptionTab.Notifications,
            ["alert_ready_check"] = OwnOptionTab.Notifications,
            ["alert_guild_invite"] = OwnOptionTab.Notifications,
            ["alert_own_death"] = OwnOptionTab.Notifications,
            ["alert_chat_name"] = OwnOptionTab.Notifications,
            // Game > Community
            ["trade_summary"] = OwnOptionTab.Community,
            // Game > Privacy
            ["streamer_mode"] = OwnOptionTab.Privacy,
            ["discord_presence"] = OwnOptionTab.Privacy,
            ["discord_hide_map"] = OwnOptionTab.Privacy,
            // Graphics > Basic Settings
            ["frame_rate_loss"] = OwnOptionTab.Graphics,
            ["monitor"] = OwnOptionTab.Graphics,
            // Graphics > Performance
            ["frame_limit"] = OwnOptionTab.Performance,
            ["bg_frame_limit_on"] = OwnOptionTab.Performance,
            ["bg_frame_limit"] = OwnOptionTab.Performance,
            ["fsr"] = OwnOptionTab.Performance,
            ["fsr_sharpness"] = OwnOptionTab.Performance,
            ["anisotropic"] = OwnOptionTab.Performance,
            ["screen_aa"] = OwnOptionTab.Performance,
            ["view_distance"] = OwnOptionTab.Performance,
            ["handheld_preset"] = OwnOptionTab.Performance,
            ["idle_frame_cap"] = OwnOptionTab.Performance,
            // Graphics > Lighting
            ["day_night"] = OwnOptionTab.Lighting,
            // Graphics > HDR Monitor
            ["hdr_output"] = OwnOptionTab.HdrMonitor,
            ["hdr_peak_nits"] = OwnOptionTab.HdrMonitor,
            ["hdr_paper_white_nits"] = OwnOptionTab.HdrMonitor,
            // Graphics > Lighting
            ["rt_shadows"] = OwnOptionTab.Lighting,
            ["rt_ao"] = OwnOptionTab.Lighting,
            // Sound > Output
            ["audio_device"] = OwnOptionTab.SoundOutput,
            ["audio_mono"] = OwnOptionTab.SoundOutput,
            // Sound > Basic Settings
            ["bg_volume"] = OwnOptionTab.Sound,
            ["combat_volume"] = OwnOptionTab.Sound,
            ["other_volume"] = OwnOptionTab.Sound,
            ["night_mode"] = OwnOptionTab.Sound,
            ["master_limiter"] = OwnOptionTab.Sound,
            ["soft_volume_steps"] = OwnOptionTab.Sound,
            ["music_short_pause"] = OwnOptionTab.Sound,
            // Sound > Output
            ["headphone_spatial_audio"] = OwnOptionTab.SoundOutput,
            // Accessibility > Accessibility
            ["readable_font"] = OwnOptionTab.Accessibility,
            ["text_size"] = OwnOptionTab.Accessibility,
            ["tts"] = OwnOptionTab.Accessibility,
            ["tts_notices"] = OwnOptionTab.Accessibility,
            ["tts_chat"] = OwnOptionTab.Accessibility,
            ["screen_reader"] = OwnOptionTab.Accessibility,
            ["tts_voice"] = OwnOptionTab.Accessibility,
            ["tts_rate"] = OwnOptionTab.Accessibility,
            ["reduce_flashing"] = OwnOptionTab.Accessibility,
            ["colour_blind"] = OwnOptionTab.Accessibility,
            ["reduce_ui_motion"] = OwnOptionTab.Accessibility,
            // Graphics > Lighting
            ["path_tracing"] = OwnOptionTab.Lighting,
            ["pt_ray_reconstruction"] = OwnOptionTab.Lighting,
            ["pt_rr_upscale"] = OwnOptionTab.Lighting,
            ["pt_effect_glow"] = OwnOptionTab.Lighting,
        };

        // Every defined key must be in expectedTabs and vice versa (a dropped or unmapped key fails)
        Assert.That(ExperimentalOptionPage.AllKeys, Is.EquivalentTo(expectedTabs.Keys), "every setting/action key is mapped");

        var seenControls = new HashSet<string>();
        foreach (var (key, expectedTab) in expectedTabs)
        {
            Assert.That(ExperimentalOptionPage.TabOf(key), Is.EqualTo(expectedTab), $"TabOf({key})");
            string ctrl = ExperimentalOptionPage.ControlOf(key);
            Assert.That(seenControls.Add(ctrl), Is.True, $"control {ctrl} ({key}) must be unique across all tabs");

            var owningPages = new List<int>();
            foreach (var p in d.Pages)
            {
                if (p.Extras == null) continue;
                bool inRows = p.Extras.Rows.Any(r => r.Name == ctrl && r.Kind is OwnRowKind.Check or OwnRowKind.Choice or OwnRowKind.Slider or OwnRowKind.Button);
                if (inRows) owningPages.Add(p.Id);
            }
            Assert.That(owningPages, Is.EqualTo(new[] { (int)expectedTab }),
                $"key '{key}' ({ctrl}) must appear on exactly one tab ({expectedTab}), found on [{string.Join(",", owningPages)}]");
        }

        // Verify the section order per tab; a group label only on the listed sections
        string[] HeadersOf(OwnOptionTab tab) => d.ExtrasOf(tab).Rows.Where(r => r.Kind == OwnRowKind.Header).Select(r => r.Text).ToArray();
        void SectionsInOrder(OwnOptionTab tab, params string[] headers)
        {
            var rows = d.ExtrasOf(tab).Rows;
            int last = -1;
            foreach (var header in headers)
            {
                var first = SectionRows(rows, tab, header).FirstOrDefault();
                Assert.That(first.Name, Is.Not.Null, $"{tab}: section {header} has a row");
                int at = rows.ToList().IndexOf(first);
                Assert.That(at, Is.GreaterThan(last), $"{tab}: section {header} follows the one before");
                last = at;
            }
            Assert.That(HeadersOf(tab), Is.EqualTo(headers.Where(x => ExperimentalOptionPage.IsGroupLabel(tab, x))), $"{tab}: group labels");
        }
        SectionsInOrder(OwnOptionTab.Graphics, "Frame rate", "Display");
        // Sound and its Output entry are laid out as the client's Sound page: no headers and no notes, a line between
        // sections, each row's description in its tooltip
        foreach (var tab in new[] { OwnOptionTab.Sound, OwnOptionTab.SoundOutput })
        {
            Assert.That(HeadersOf(tab), Is.Empty, $"{tab} has no section headers");
            Assert.That(d.ExtrasOf(tab).Rows.Where(r => r.Kind == OwnRowKind.Note), Is.Empty, $"{tab} has no notes");
            Assert.That(d.ExtrasOf(tab).Rows.Where(r => OwnOptionSlice.IsValueRow(r.Kind)).All(r => !string.IsNullOrEmpty(r.Tip)),
                Is.True, $"every {tab} row has a tooltip");
        }
        Assert.That(d.ExtrasOf(OwnOptionTab.SoundOutput).Rows.Where(r => OwnOptionSlice.IsValueRow(r.Kind)).Select(r => r.Name),
            Is.EqualTo(new[] { "m_audioMono", "m_audioDevice", "m_headphoneSpatialAudio" }),
            "Output: its check box, then the device dropdown, then the Headphones section");
        SectionsInOrder(OwnOptionTab.Camera, "Camera");
        SectionsInOrder(OwnOptionTab.Interface, "Display");
        Assert.That(d.ExtrasOf(OwnOptionTab.Interface).Rows.Where(r => OwnOptionSlice.IsValueRow(r.Kind))
            .All(r => ExperimentalOptionPage.SectionControls(OwnOptionTab.Interface, "Display").Contains(r.Name)), Is.True,
            "Interface keeps only its display rows");
        SectionsInOrder(OwnOptionTab.Accessibility, "Text", "Text-to-Speech", "Vision and Motion");
        SectionsInOrder(OwnOptionTab.Battle, "Damage text");
        Assert.That(d.ExtrasOf(OwnOptionTab.Battle).Rows.Any(r => r.Name == ExperimentalOptionPage.ControlOf("damage_text_scale")), Is.True, "Battle keeps the damage text size");
        SectionsInOrder(OwnOptionTab.Community, "Trade");
        SectionsInOrder(OwnOptionTab.Lighting, "Lighting", "Path Tracing");
        SectionsInOrder(OwnOptionTab.Combat, "Combat", "Skill Effects");
        SectionsInOrder(OwnOptionTab.Windows, "Windows", "NPC Talk");
        SectionsInOrder(OwnOptionTab.Notifications, "Notifications", "Alert On");
        SectionsInOrder(OwnOptionTab.Performance, "Frame rate", "Quality");
        Assert.That(ExperimentalOptionPage.LabelOf("frame_rate_loss"), Is.EqualTo("Show packet loss on the frame rate meter"));
        Assert.That(ExperimentalOptionPage.NoteOf("frame_rate_loss"), Is.EqualTo("Share of sent data that was resent. Applies at once."));

        // Lobby (simple mode, the own pages unreachable): the settings backup is its own last section on Graphics, never
        // on two pages at once; outside the lobby it is back on Backup & Support (the screenshot folder: Screenshots).
        static string[] ButtonsOf(OwnOptionSlice s) => s.Rows.Where(r => r.Kind == OwnRowKind.Button).Select(r => r.Name).ToArray();
        var backup = new[] { "m_exportSettings", "m_importSettings", "m_settingsProfiles" };
        var bugReport = new[] { "m_bugReportCopy", "m_openScreenshotFolder", "m_openLogFolder" };
        var setupButtons = new[] { "m_quickSetup", "m_whatsNew" };
        var simpleTabs = new[] { OwnOptionTab.Graphics, OwnOptionTab.Interface, OwnOptionTab.Lighting, OwnOptionTab.Backup, OwnOptionTab.Screenshots, OwnOptionTab.Housing };
        foreach (var tab in simpleTabs)
            d.ExtrasOf(tab).SetSimpleMode(true);
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Graphics)), Is.EqualTo(backup.Concat(bugReport).Concat(setupButtons)), "lobby: backup and bug report on Graphics");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Interface)), Is.Empty, "lobby: not on Interface");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Lighting)), Is.Empty, "lobby: not on Lighting");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Backup)), Is.Empty, "lobby: not on Backup & Support");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Screenshots)), Is.Empty, "lobby: not on Screenshots");
        foreach (var tab in simpleTabs)
            d.ExtrasOf(tab).SetSimpleMode(false);
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Graphics)), Is.Empty, "in game: backup and bug report off Graphics");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Interface)), Is.Empty, "in game: none on Interface");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Backup)),
            Is.EqualTo(backup.Concat(new[] { "m_bugReportCopy", "m_openLogFolder" }).Concat(setupButtons)), "in game: Backup & Support");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Screenshots)), Is.EqualTo(new[] { "m_openScreenshotFolder" }), "in game: Screenshots");
        Assert.That(ButtonsOf(d.ExtrasOf(OwnOptionTab.Housing)), Is.EqualTo(new[] { "m_exportHouseLayout", "m_importHouseLayout", "m_clearHouseLayout" }));

    }

    /// <summary>Save, Cancel, tab-only Reset (ResetPages(1)), and Reset-All (ResetPages(0)) round-trip cleanly on
    /// every one of the seven tabs holding port-added settings without leaking keys to the client option file.</summary>
    [Test]
    public void PerTabExtrasSaveCancelResetRoundTrip()
    {
        var store = new FullTabStore();
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();

        int At(OwnOptionTab tab) => d.MovieIndexOf(d.PageOf(tab));
        var tabSamples = new (OwnOptionTab Tab, int MovieIndex, string Key, Action SetChanged, Func<bool> IsChanged)[]
        {
            (OwnOptionTab.Camera, 1, "camera_fov", () => h.T.Values["m_cameraFov"] = 20f, () => store.GetInt("camera_fov") == 20),
            (OwnOptionTab.Interface, 2, "classic_system_banners", () => h.T.Selected["m_classicSystemBanners"] = true, () => store.Get("classic_system_banners")),
            (OwnOptionTab.Battle, 4, "meso_pickup_sum", () => h.T.Selected["m_mesoPickupSum"] = true, () => store.Get("meso_pickup_sum")),
            (OwnOptionTab.Community, 5, "trade_summary", () => h.T.Selected["m_tradeSummary"] = !ExperimentalOptionPage.DefaultOf("trade_summary"),
                () => store.Get("trade_summary") != ExperimentalOptionPage.DefaultOf("trade_summary")),
            (OwnOptionTab.Sound, 7, "bg_volume", () => h.T.Values["m_bgVolume"] = 35f, () => store.GetInt("bg_volume") == 35),
            (OwnOptionTab.Screenshots, At(OwnOptionTab.Screenshots), "screenshot_png", () => h.T.Selected["m_screenshotPng"] = true, () => store.Get("screenshot_png")),
            (OwnOptionTab.Combat, At(OwnOptionTab.Combat), "instant_hit_feedback", () => h.T.Selected["m_instantHitFeedback"] = true, () => store.Get("instant_hit_feedback")),
            (OwnOptionTab.Privacy, At(OwnOptionTab.Privacy), "streamer_mode", () => h.T.Selected["m_streamerMode"] = true, () => store.Get("streamer_mode")),
            (OwnOptionTab.Accessibility, At(OwnOptionTab.Accessibility), "readable_font", () => h.T.Selected["m_readableFont"] = true, () => store.Get("readable_font")),
            (OwnOptionTab.Lighting, At(OwnOptionTab.Lighting), "path_tracing", () => h.T.Selected["m_pathTracing"] = true, () => store.Get("path_tracing")),
        };

        // 1. Per-tab Cancel drops changes without saving
        foreach (var s in tabSamples)
        {
            d.Call("OnOpenTab", s.MovieIndex);
            d.Call("OnTabInit", s.MovieIndex);
            s.SetChanged();
            d.Call("OnCloseTab");
            Assert.That(d.IsNoPageChanged(), Is.False, $"{s.Tab} edit marks dialog dirty");
            d.DropAllChanges();
            Assert.That(s.IsChanged(), Is.False, $"{s.Tab} cancel does not write store");
            d.Call("OnOpenTab", s.MovieIndex);
            Assert.That(d.IsNoPageChanged(), Is.True, $"{s.Tab} clean after DropAllChanges");
        }
        Assert.That(store.Saves, Is.Empty);

        // 2. Per-tab Save writes only changed keys
        foreach (var s in tabSamples)
        {
            store.Saves.Clear();
            d.Call("OnOpenTab", s.MovieIndex);
            s.SetChanged();
            d.Call("OnSave");
            Assert.That(s.IsChanged(), Is.True, $"{s.Tab} saved to store");
            Assert.That(store.Saves.Count, Is.EqualTo(1), $"{s.Tab} saves only the one changed key");
            Assert.That(d.IsNoPageChanged(), Is.True, $"{s.Tab} clean after save");
        }

        // 3. Per-tab Reset (ResetPages(1)) resets ONLY the active tab, leaving other tabs' values intact
        store.Saves.Clear();
        d.Call("OnOpenTab", At(OwnOptionTab.Lighting));
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Get("path_tracing"), Is.False, "Lighting reset cleared path_tracing");
        Assert.That(store.Get("streamer_mode"), Is.True, "Lighting reset did not touch Privacy");
        Assert.That(store.Get("instant_hit_feedback"), Is.True, "Lighting reset did not touch Combat");
        Assert.That(store.GetInt("bg_volume"), Is.EqualTo(35), "Lighting reset did not touch Sound");
        Assert.That(store.Get("readable_font"), Is.True, "Lighting reset did not touch Accessibility");
        Assert.That(store.Get("classic_system_banners"), Is.True, "Lighting reset did not touch Interface");


        // 4. Reset All (ResetPages(0)) resets every tab back to defaults
        store.Saves.Clear();
        d.ResetPages(0);
        d.Call("OnSave");
        foreach (var s in tabSamples)
            Assert.That(s.IsChanged(), Is.False, $"ResetPages(0) restored {s.Tab} ({s.Key}) to default");
    }

    /// <summary>Accessibility > Motion: Reduce UI motion is off by default, saves on, and the page reset puts it back
    /// to off; cancel leaves the store untouched.</summary>
    [Test]
    public void ReduceUiMotionSavesCancelsAndResetsToOff()
    {
        var store = new FullTabStore();
        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();
        Assert.That(store.Get("reduce_ui_motion"), Is.False, "default off");

        Show(d, OwnOptionTab.Accessibility);
        h.T.Selected["m_reduceUiMotion"] = true;
        d.Call("OnCloseTab");
        d.DropAllChanges();
        Assert.That(store.Get("reduce_ui_motion"), Is.False, "cancel does not write");
        Assert.That(store.Saves, Is.Empty);

        Reopen(d, OwnOptionTab.Accessibility);
        h.T.Selected["m_reduceUiMotion"] = true;
        d.Call("OnSave");
        Assert.That(store.Get("reduce_ui_motion"), Is.True, "save writes on");

        Reopen(d, OwnOptionTab.Accessibility);
        d.ResetPages(1);
        d.Call("OnSave");
        Assert.That(store.Get("reduce_ui_motion"), Is.False, "Accessibility page reset restores off");
    }

    /// <summary>Hidden bools, float sliders, and int controls with non-zero defaults stay clean on Reset and never
    /// write to the store on Save.</summary>
    [Test]
    public void HiddenSliderIntAndBoolStayCleanOnResetAndNeverSave()
    {
        var store = new FullTabStore();
        store.Hidden.Add("hdr_peak_nits");     // float slider, default 1000f
        store.Hidden.Add("camera_zoom_max");   // int slider, default 100
        store.Hidden.Add("alert_whisper");     // bool, default true

        var h = new FakeHost { OwnTabIndex = 13 };
        var d = new GameOptionDialog(h);
        d.AddOwnPages(store);
        d.OnLoadComplete();

        var gfx = d.ExtrasOf(OwnOptionTab.Graphics);
        var cam = d.ExtrasOf(OwnOptionTab.Camera);
        var comm = d.ExtrasOf(OwnOptionTab.Community);

        Assert.That(gfx.Has("hdr_peak_nits"), Is.False);
        Assert.That(cam.Has("camera_zoom_max"), Is.False);
        Assert.That(comm.Has("alert_whisper"), Is.False);

        gfx.ResetToDefaults();
        cam.ResetToDefaults();
        comm.ResetToDefaults();

        Assert.That(gfx.HasChanges(), Is.Zero, "hidden float slider with non-zero default must not mark Graphics dirty on Reset");
        Assert.That(cam.HasChanges(), Is.Zero, "hidden int slider with non-zero default must not mark Camera dirty on Reset");
        Assert.That(comm.HasChanges(), Is.Zero, "hidden bool with true default must not mark Community dirty on Reset");

        gfx.Save();
        cam.Save();
        comm.Save();
        Assert.That(store.Saves, Is.Empty, "hidden controls must never write to the store on Save");
    }

    /// <summary>Settings Export/Import live under Interface -> Client in game and move to their own section on Graphics (the
    /// page the lobby opens on) in lobby Simple Mode (Login / Character Select where the native Game tab is disabled), never
    /// shown on two tabs at once; Experimental never has them.</summary>
    [TestCase(0x6200009)]
    [TestCase(0x620000d)]
    public void SettingsBackupButtonsMoveToGraphicsInLobbySimpleModeOnly(int lobbyScene)
    {
        // In-game (field mode): Backup & Support has export/import; Lighting does not.
        var gameStore = new FullTabStore();
        var gameHost = new FakeHost { OwnTabIndex = 13, Scene = 0 };
        var gameDlg = new GameOptionDialog(gameHost);
        gameDlg.AddOwnPages(gameStore);
        var gameExp = (OwnOptionPage)gameDlg.PageOf(OwnOptionTab.Lighting);
        gameDlg.OnLoadComplete();

        Assert.That(gameDlg.Simple, Is.False);
        var gameIface = gameDlg.ExtrasOf(OwnOptionTab.Interface);
        var gameBackup = gameDlg.ExtrasOf(OwnOptionTab.Backup);
        Assert.That(gameIface.Has("export_settings"), Is.False, "in-game: Interface leaves export_settings to Backup & Support");
        Assert.That(gameBackup.Has("export_settings"), Is.True, "in-game: Backup & Support shows export_settings");
        Assert.That(gameBackup.Has("import_settings"), Is.True, "in-game: Backup & Support shows import_settings");
        Assert.That(gameExp.Has("export_settings"), Is.False, "in-game: Experimental hides export_settings");
        Assert.That(gameExp.Has("import_settings"), Is.False, "in-game: Experimental hides import_settings");
        Assert.That(gameExp.Rows.Any(r => r.Name == "m_exportSettings" || r.Name == "m_importSettings"), Is.False);

        // Lobby (Simple Mode): Graphics shows export/import; Interface and Experimental do not.
        var lobbyStore = new FullTabStore();
        var lobbyHost = new FakeHost { OwnTabIndex = 13, Scene = lobbyScene };
        var lobbyDlg = new GameOptionDialog(lobbyHost);
        lobbyDlg.AddOwnPages(lobbyStore);
        var lobbyExp = (OwnOptionPage)lobbyDlg.PageOf(OwnOptionTab.Lighting);
        lobbyDlg.OnLoadComplete();

        Assert.That(lobbyDlg.Simple, Is.True);
        var lobbyIface = lobbyDlg.ExtrasOf(OwnOptionTab.Interface);
        Assert.That(lobbyIface.Has("export_settings"), Is.False, "lobby: Interface does not also show export_settings");
        Assert.That(lobbyIface.Has("import_settings"), Is.False, "lobby: Interface does not also show import_settings");
        Assert.That(lobbyIface.Rows.Any(r => r.Name == "m_exportSettings" || r.Name == "m_importSettings"), Is.False);
        Assert.That(lobbyExp.Rows.Any(r => r.Name == "m_exportSettings" || r.Name == "m_importSettings"), Is.False,
            "lobby: Experimental keeps only work-in-progress rows");
        var lobbyGfx = lobbyDlg.ExtrasOf(OwnOptionTab.Graphics);
        Assert.That(lobbyGfx.Has("export_settings"), Is.True, "lobby: Graphics shows export_settings");
        Assert.That(lobbyGfx.Has("import_settings"), Is.True, "lobby: Graphics shows import_settings");
        Assert.That(lobbyGfx.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_exportSettings"), Is.True);
        Assert.That(lobbyGfx.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_importSettings"), Is.True);

        lobbyDlg.Call("OnOpenTab", (int)OwnOptionTab.Graphics);
        Assert.That(lobbyDlg.Call("OnOwnAction", "m_exportSettings"), Is.True);
        Assert.That(lobbyDlg.Call("OnOwnAction", "m_importSettings"), Is.True);
        Assert.That(lobbyStore.Actions, Is.EqualTo(new[] { "export_settings", "import_settings" }));

        // the bug report buttons: Backup & Support (the screenshot folder: Screenshots) in game, their own "Bug report"
        // section on Graphics in the lobby
        foreach (var key in new[] { "bug_report_copy", "open_screenshot_folder", "open_log_folder" })
        {
            var gameTab = gameDlg.ExtrasOf(key == "open_screenshot_folder" ? OwnOptionTab.Screenshots : OwnOptionTab.Backup);
            Assert.That(gameTab.Has(key), Is.True, "in-game: its page shows " + key);
            Assert.That(gameIface.Has(key), Is.False, "in-game: Interface does not also show " + key);

            Assert.That(lobbyIface.Has(key), Is.False, "lobby: Interface does not also show " + key);
            Assert.That(lobbyGfx.Has(key), Is.True, "lobby: Graphics shows " + key);
        }
        var gfxRows = lobbyGfx.Rows.ToList();
        int exportRow = gfxRows.FindIndex(r => r.Kind == OwnRowKind.Button && r.Name == "m_exportSettings");
        int copyRow = gfxRows.FindIndex(r => r.Kind == OwnRowKind.Button && r.Name == "m_bugReportCopy");
        int importRow = gfxRows.FindIndex(r => r.Kind == OwnRowKind.Button && r.Name == "m_importSettings");
        Assert.That(exportRow, Is.GreaterThanOrEqualTo(0));
        Assert.That(copyRow, Is.GreaterThan(importRow), "the bug report buttons follow the settings backup");
        int quickRow = gfxRows.FindIndex(r => r.Kind == OwnRowKind.Button && r.Name == "m_quickSetup");
        Assert.That(quickRow, Is.GreaterThan(copyRow), "the setup button follows the bug report");
        Assert.That(gfxRows.Any(r => r.Kind == OwnRowKind.Header), Is.False, "no group labels on Graphics");
        Assert.That(ExperimentalOptionPage.LobbyPass("quick_setup"), Is.EqualTo(2));
        Assert.That(ExperimentalOptionPage.LobbyPass("whats_new"), Is.EqualTo(2));
        Assert.That(ExperimentalOptionPage.LobbyPass("import_settings"), Is.EqualTo(0));
        Assert.That(ExperimentalOptionPage.LobbyPass("settings_profiles"), Is.EqualTo(0));
        Assert.That(ExperimentalOptionPage.LobbyPass("open_log_folder"), Is.EqualTo(1));
        lobbyDlg.Call("OnOpenTab", (int)OwnOptionTab.Graphics);
        Assert.That(lobbyDlg.Call("OnOwnAction", "m_bugReportCopy"), Is.True);
        Assert.That(lobbyDlg.Call("OnOwnAction", "m_openLogFolder"), Is.True);
        Assert.That(lobbyStore.Actions, Is.EqualTo(new[] { "export_settings", "import_settings", "bug_report_copy", "open_log_folder" }));
    }

    /// <summary>The Camera tab's Controller section holds the pad rows and a "Pad buttons..." entry that opens the game pad key
    /// page (12, there with the pad feature 0xb5) on its tab; without that page it opens nothing. The entry is no settings
    /// backup button, so the lobby's Experimental tab does not list it.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PadButtonsEntryOpensTheGamePadKeyPage(bool padFeature)
    {
        var h = new FakeHost { OwnTabIndex = 13 };
        if (padFeature) h.Features.Add(0xb5);
        var d = new GameOptionDialog(h);
        d.AddOwnPages(new FullTabStore());
        d.OnLoadComplete();

        var cam = d.ExtrasOf(OwnOptionTab.GamePad);
        var rows = cam.Rows.ToList();
        Assert.That(d.ExtrasOf(OwnOptionTab.Camera).Rows.Any(r => r.Name == "m_padDeadZone"), Is.False, "the pad rows left Camera");
        var controller = SectionRows(rows, OwnOptionTab.GamePad, "Gamepad").Select(r => r.Name).ToList();
        Assert.That(controller, Is.SupersetOf(new[] { "m_cameraPadSensitivity", "m_cameraPadInvertY", "m_padDeadZone", "m_padRumbleStrength" }),
            "the pad rows sit on the Gamepad page with or without the pad feature");
        Assert.That(controller.Contains(ExperimentalOptionPage.PadKeysControl), Is.EqualTo(padFeature), "the pad buttons entry needs the pad key page");
        Assert.That(rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == ExperimentalOptionPage.PadKeysControl), Is.EqualTo(padFeature));
        Assert.That(rows.Any(r => r.Name == ExperimentalOptionPage.NoteName(ExperimentalOptionPage.PadKeysControl)), Is.False, "a button has no note row");
        Assert.That(cam.Has(ExperimentalOptionPage.PadKeysAction), Is.EqualTo(padFeature));
        Assert.That(ExperimentalOptionPage.Actions.Select(a => a.Key), Has.No.Member(ExperimentalOptionPage.PadKeysAction), "no settings backup button");

        Assert.That(d.Page(12) != null, Is.EqualTo(padFeature));
        Show(d, OwnOptionTab.GamePad);

        bool took = d.Call("OnOwnAction", ExperimentalOptionPage.PadKeysControl);
        Assert.That(took, Is.EqualTo(padFeature));
        if (padFeature)
        {
            Assert.That(h.ShownTabs, Has.Count.EqualTo(1));
            Assert.That(d.GetPageByIndex(h.ShownTabs[0]), Is.SameAs(d.Page(12)), "the movie index of the pad key page");
        }
        else Assert.That(h.ShownTabs, Is.Empty);

        // lobby simple mode: the backup buttons on Experimental, never the pad buttons entry
        var lh = new FakeHost { OwnTabIndex = 13, Scene = 0x620000d };
        var ld = new GameOptionDialog(lh);
        ld.AddOwnPages(new FullTabStore());
        var lexp = (OwnOptionPage)ld.PageOf(OwnOptionTab.Lighting);
        ld.OnLoadComplete();
        Assert.That(ld.Simple, Is.True);
        Assert.That(lexp.Rows.Any(r => r.Name == ExperimentalOptionPage.PadKeysControl), Is.False, "lobby: Experimental has no pad buttons entry");
    }

    /// <summary>The house layout buttons sit under Interface -> Housing in game and dispatch their keys; lobby Simple Mode
    /// (no house to stand in) shows them on no tab, and its Graphics settings backup section keeps only the backup
    /// buttons.</summary>
    [Test]
    public void HouseLayoutButtonsShowOnTheInGameHousingPageOnly()
    {
        var store = new FullTabStore();
        var dlg = new GameOptionDialog(new FakeHost { OwnTabIndex = 13, Scene = 0 });
        dlg.AddOwnPages(store);
        var exp = (OwnOptionPage)dlg.PageOf(OwnOptionTab.Lighting);
        dlg.OnLoadComplete();
        var iface = dlg.ExtrasOf(OwnOptionTab.Housing);
        var rows = iface.Rows.ToList();
        var housing = SectionRows(rows, OwnOptionTab.Housing, "Housing");
        Assert.That(housing, Is.Not.Empty, "the Housing page has a Housing section");
        Assert.That(dlg.ExtrasOf(OwnOptionTab.Interface).Has("import_house_layout"), Is.False, "the house buttons left Interface");
        foreach (var (key, control) in new[] { ("export_house_layout", "m_exportHouseLayout"), ("import_house_layout", "m_importHouseLayout"), ("clear_house_layout", "m_clearHouseLayout") })
        {
            Assert.That(iface.Has(key), Is.True, key);
            Assert.That(exp.Has(key), Is.False, key + " not on Experimental");
            Assert.That(housing.Any(r => r.Kind == OwnRowKind.Button && r.Name == control), Is.True, control);
        }
        Assert.That(iface.OnMovieCall("OnOwnAction", new object[] { "m_importHouseLayout" }), Is.EqualTo(1));
        Assert.That(store.Actions, Is.EqualTo(new[] { "import_house_layout" }));

        var lobbyDlg = new GameOptionDialog(new FakeHost { OwnTabIndex = 13, Scene = 0x6200009 });
        lobbyDlg.AddOwnPages(new FullTabStore());
        var lobbyExp = (OwnOptionPage)lobbyDlg.PageOf(OwnOptionTab.Lighting);
        lobbyDlg.OnLoadComplete();
        Assert.That(lobbyDlg.ExtrasOf(OwnOptionTab.Interface).Has("import_house_layout"), Is.False);
        Assert.That(lobbyDlg.PageOf(OwnOptionTab.Housing).Enabled, Is.False, "the lobby cannot open the Housing page");


        Assert.That(lobbyExp.Has("import_house_layout"), Is.False);
        Assert.That(lobbyExp.Rows.Any(r => r.Name == "m_importHouseLayout" || r.Name == "m_exportHouseLayout" || r.Name == "m_clearHouseLayout"), Is.False);
        Assert.That(lobbyExp.Rows.Any(r => r.Name == "m_exportSettings"), Is.False, "lobby backup is on Graphics");
        var lobbyGfx = lobbyDlg.ExtrasOf(OwnOptionTab.Graphics);
        Assert.That(lobbyGfx.Rows.Any(r => r.Name == "m_importHouseLayout" || r.Name == "m_exportHouseLayout" || r.Name == "m_clearHouseLayout"), Is.False);
        Assert.That(lobbyGfx.Rows.Any(r => r.Name == "m_exportSettings"), Is.True);
    }

    /// <summary>A port-added row's reset (right-click or Delete) puts only that row back to its default as a pending
    /// change: the page's other edits stay, Apply lights, OK saves it and Close drops it. Greyed rows and rows the page
    /// does not have are left alone.</summary>
    [Test]
    public void OwnRowResetIsAPendingChangeOfThatRowOnly()
    {
        bool fontDefault = ExperimentalOptionPage.DefaultOf("readable_font");
        bool ttsDefault = ExperimentalOptionPage.DefaultOf("tts_notices");
        var store = new Store { Values = { ["readable_font"] = !fontDefault }, Locks = { ["tts"] = "No voices." } };
        var (d, h, _, _, _) = OpenWithBoth(13, store);
        var t = h.T;
        Show(d, OwnOptionTab.Accessibility);
        Assert.That(t.Selected["m_readableFont"], Is.EqualTo(!fontDefault));
        t.Selected["m_ttsNotices"] = !ttsDefault;   // an edit not yet applied
        h.Log.Clear();

        Assert.That(d.Call("OnOwnRowReset", "m_readableFont"), Is.True);
        Assert.That(t.Selected["m_readableFont"], Is.EqualTo(fontDefault));
        Assert.That(t.Selected["m_ttsNotices"], Is.EqualTo(!ttsDefault), "the other edit stays");
        Assert.That(h.Log, Does.Contain("apply True"));
        Assert.That(store.Saves, Is.Empty, "nothing saved before OK");
        Assert.That(d.Call("OnOwnRowReset", "m_tts"), Is.False, "a greyed row keeps its value");
        Assert.That(d.Call("OnOwnRowReset", "m_noSuchRow"), Is.False);

        d.Call("OnSave");
        Assert.That(store.Saves, Is.EquivalentTo(new[] { $"readable_font={fontDefault}", $"tts_notices={!ttsDefault}" }));

        // Close drops a reset like any other edit
        var store2 = new Store { Values = { ["readable_font"] = !fontDefault } };
        var (d2, h2, _, _, _) = OpenWithBoth(13, store2);
        Show(d2, OwnOptionTab.Accessibility);
        d2.Call("OnOwnRowReset", "m_readableFont");
        d2.Call("OnCloseTab");
        d2.DropAllChanges();
        Assert.That(store2.Saves, Is.Empty);
        Assert.That(d2.ExtrasOf(OwnOptionTab.Accessibility).Value("readable_font"), Is.EqualTo(!fontDefault));
    }

    /// <summary>The client's own boxes still answer through the page's OnMessage when they come back via Answer.</summary>
    [Test]
    public void PageAnswerPassesClientTagsToOnMessage()
    {
        var page = new RecordingPage();
        page.Answer("resetSwfLayout", 0);
        page.Answer(null, 2);
        Assert.That(page.Messages, Is.EqualTo(new[] { ("resetSwfLayout", 0), ((string)null, 2) }));
    }

    sealed class RecordingPage : OptionPage
    {
        public readonly List<(string, int)> Messages = new();
        public RecordingPage() : base(99, 99) { }
        public override void OnMessage(string tag, int answer) => Messages.Add((tag, answer));
    }

    /// <summary>The search needs every word somewhere in the label, the note or the section name, ignoring case.</summary>
    [Test]
    public void OptionSearchMatchesEveryWord()
    {
        Assert.That(OptionSearch.Matches("readable", "Readable UI font", null), Is.True);
        Assert.That(OptionSearch.Matches("FONT  readable", "Readable UI font", null), Is.True);
        Assert.That(OptionSearch.Matches("fira", "Readable UI font", "Uses Fira Sans for UI text."), Is.True);
        Assert.That(OptionSearch.Matches("speech notices", "Read system notices", null, "Text-to-speech"), Is.True);
        Assert.That(OptionSearch.Matches("font chat", "Readable UI font", null), Is.False);
        Assert.That(OptionSearch.Matches("", "Readable UI font", null), Is.False);
        Assert.That(OptionSearch.Matches("   ", "Readable UI font", null), Is.False);
    }

    /// <summary>Search lists the open page's rows first, then every other page's port-added rows with the page name, the
    /// section and the control to jump to.</summary>
    [Test]
    public void OptionSearchFindsRowsOnEveryPageOpenPageFirst()
    {
        var (d, _, _, _, _) = OpenWithBoth(13);
        int acc = Reopen(d, OwnOptionTab.Accessibility);
        int perf = d.MovieIndexOf(d.PageOf(OwnOptionTab.Performance));
        var hits = OptionSearch.Find(d, "readable font");
        Assert.That(hits, Has.Count.EqualTo(1));
        Assert.That(hits[0], Is.EqualTo(new OptionSearchHit(acc, "Accessibility", "Text", "Readable UI font", "m_readableFont")));

        var speech = OptionSearch.Find(d, "speech");
        Assert.That(speech.Select(x => x.Control), Does.Contain("m_ttsNotices"), "the section name counts");

        var frame = OptionSearch.Find(d, "frame rate");
        Assert.That(frame, Is.Not.Empty);
        Assert.That(frame.All(x => (x.TabIndex == 6 && x.Page == "Graphics") || (x.TabIndex == perf && x.Page == "Performance")), Is.True);
        Assert.That(frame.Select(x => x.TabIndex).Distinct(), Is.EquivalentTo(new[] { 6, perf }), "the frame rate rows sit on Graphics and Performance");


        d.Call("OnOpenTab", 6);
        var open = OptionSearch.Find(d, "a");
        Assert.That(open[0].TabIndex, Is.EqualTo(6), "the open page first");
        Assert.That(open.Select(x => x.TabIndex).Distinct().Count(), Is.GreaterThan(2));
        Assert.That(OptionSearch.Find(d, "zzqqxx"), Is.Empty);
        Assert.That(OptionSearch.Find(d, ""), Is.Empty);
    }

    /// <summary>Every port-added setting with a tooltip is found at its place after the layout change: its label gives a
    /// hit on the page that shows it now, at its control, and so does its label with a word only its tooltip holds.</summary>
    [Test]
    public void OptionSearchFindsEveryTooltipRowOnItsPageAndReadsTheTooltip()
    {
        var h = new FakeHost { OwnTabIndex = 13 };
        h.Features.Add(0xb5);   // the pad button row shows with the pad feature
        var d = new GameOptionDialog(h);
        d.AddOwnPages(new Store { Monitors = MonitorChoice.BuildRows(new[] { new MonitorInfo(0, 1920, 1080, true) }) });
        d.OnLoadComplete();
        var missing = new List<string>();
        int tipWords = 0, keys = 0;
        foreach (var key in ExperimentalOptionPage.AllKeys)
        {
            string tip = OptionTooltips.Of(key);
            if (tip == null) continue;
            keys++;
            int tab = d.MovieIndexOf(d.PageOf(ExperimentalOptionPage.TabOf(key)));
            string control = ExperimentalOptionPage.ControlOf(key), label = ExperimentalOptionPage.LabelOf(key);
            var rows = d.GetPageByIndex(tab).Extras.Rows;
            int r = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Name == control) { r = i; break; }
            if (r < 0) { missing.Add(key + ": no row on its page"); continue; }
            string page = OptionSearch.PageName(d.GetPageByIndex(tab));
            if (!OptionSearch.Find(d, label).Any(x => x.TabIndex == tab && x.Page == page && x.Control == control && x.Label == label))
                missing.Add(key + ": label '" + label + "' finds no hit at " + tab + "/" + control);
            string note = r + 1 < rows.Count && rows[r + 1].Kind == OwnRowKind.Note ? rows[r + 1].Text : "";
            string seen = (label + " " + note + " " + rows[r].Section).ToLowerInvariant();
            string word = OptionSearch.PlainText(tip).Split(new[] { ' ', '\n', '.', ',', '(', ')', ':', ';', '"', '/' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 5 && w.All(char.IsLetter) && !seen.Contains(w.ToLowerInvariant()))
                .OrderByDescending(w => w.Length).FirstOrDefault();
            if (word == null) continue;
            tipWords++;
            if (!OptionSearch.Find(d, label + " " + word).Any(x => x.TabIndex == tab && x.Control == control))
                missing.Add(key + ": tooltip word '" + word + "' finds no hit");
        }
        Assert.That(missing, Is.Empty);
        Assert.That(keys, Is.GreaterThan(100), "the tooltip table covers the port-added rows");
        Assert.That(tipWords, Is.GreaterThan(keys / 2), "most tooltips hold a word the row's label does not");
    }

    /// <summary>The search reads a tooltip as the player does (its markup left out) and the section a row belongs to even
    /// where that section draws no group label.</summary>
    [Test]
    public void OptionSearchReadsTooltipTextNotMarkupAndTheRowSection()
    {
        Assert.That(OptionSearch.PlainText("<FONT COLOR='#ff0000'>Red</FONT> &lt;b&gt; &amp; text"), Is.EqualTo("Red <b> & text"));
        var rows = new List<OwnRow>
        {
            new(OwnRowKind.Check, "m_a", "Readable UI font", Tip: "<FONT COLOR='#aaaaaa'>Uses Fira Sans.</FONT>", Section: "Text"),
            new(OwnRowKind.Note, null, "Locked on this data."),
        };
        Assert.That(OptionSearch.RowMatches("fira sans", rows, 0), Is.True, "tooltip text");
        Assert.That(OptionSearch.RowMatches("color", rows, 0), Is.False, "markup is not text");
        Assert.That(OptionSearch.RowMatches("text readable", rows, 0, "Other"), Is.True, "the row's own section");
        Assert.That(OptionSearch.RowMatches("other", rows, 0, "Other"), Is.False, "the row's section wins over the last label above");
        Assert.That(OptionSearch.RowMatches("locked", rows, 0), Is.True, "the lock text under the row");
        OptionSearch.RowMatches("nothing here", rows, 0);
        long bytes = Alloc.Least(() => { for (int i = 0; i < 100; i++) OptionSearch.RowMatches("nothing here", rows, 0); });
        Assert.That(bytes, Is.Zero, "a tooltip is read out of its markup once, not per typed letter");
    }
}
