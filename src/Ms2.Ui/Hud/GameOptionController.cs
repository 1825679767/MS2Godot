using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>
/// The movie side of the options dialog, UIGameOptionDialog (client/ms2/uigameoptiondialog.cpp; UI id 0x4ef3), for its movie
/// uigameoptiondialog. The dialog's C++ side is <see cref="GameOptionDialog"/>, kept between opens (the client keeps the
/// dialog object; each open loads the movie again). This controller is that dialog's movie: the root's Invoke calls, the
/// tab's controls (<see cref="IOptionTab"/>, "getTabChild" on the root as Unk_GpDialog::GetTab* do) and the movie's calls.
/// </summary>
public sealed class GameOptionController : UiController, IOptionTab
{
    public override string Movie => "uigameoptiondialog";
    protected override bool TweenEnabled => true;   // UIGameOptionDialog ctor: SetTweenEnabled(1) (uigameoptiondialog.cpp:126)
    protected override string EntityMethod => "setTabComponent";
    public override string TypeName => "GameOptionDialog";      // GetTypeName @0x141942880

    /// <summary>The dialog's C++ side; its host routes the movie calls (<see cref="IGameOptionDialogHost.Tab"/>,
    /// Invoke, CloseDialog, SetApplyEnabled) to this controller while the movie is loaded.</summary>
    public GameOptionDialog Dialog;

    // ---- the window that is not the movie

    /// <summary>The pages and rows of a window drawn natively, null while the movie shows them. It stays here when that window is made
    /// anew (another text size, another screen), with every unsaved change and the place in the page.</summary>
    public OptionForm Form { get; set; }
    /// <summary>The window drawn natively, null for the movie's.</summary>
    public IOptionWindow Native { get; set; }
    /// <summary>What the dialog's pages write into and read.</summary>
    public IOptionTab Controls => (IOptionTab)Form ?? this;
    bool formLoaded;

    /// <summary>Takes over the form of the controller whose window this one replaces: the dialog's pages stay loaded, so everything the
    /// player did and where the page stands stays too.</summary>
    public void Continue(OptionForm form) => (Form, formLoaded) = (form, true);

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    (double W, double H) laidOn;

    /// <summary>
    /// The size of the interface is chosen in this window, so it is there when the stage gets smaller around it. The client keeps the
    /// place's share of the stage and lets the lower end, with the button that applies, hang out of the screen; here the window comes
    /// back whole where it fits. A place the player gives it stays: only another stage size moves it.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (laidOn != default && laidOn != (stageW, stageH) && !IsClosed) KeepWholeOnStage(stageW, stageH);
        laidOn = (stageW, stageH);
    }

    /// <summary>Escape first leaves what is open inside the window.</summary>
    public bool StepBack() => !IsClosed && Native?.StepBack() == true;
    public override bool EscapeKey() => StepBack() || base.EscapeKey();

    /// <summary>OnLoadComplete @0x1419428d0: UIDialog's, then the dialog's (initData, the tab components, OpenTab).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Entity == null) return;
        if (Form != null)
        {
            if (formLoaded) return;
            formLoaded = true;
            Dialog.OnLoadComplete();
            Form.Loaded();
            return;
        }
        ResetOwnTabs();   // a new movie: the dialog asks for our entries again
        Dialog.OnLoadComplete();
        // the dialog opens on our own page
        if (OwnEntryAt(Dialog.Tab) is { Built: null } opening)
            BuildOwnTab(opening);   // its OnTabInit runs the fill OpenTab left pending
        AdjustTabAfterConfig(Dialog.Tab);
        EnsureSearchBar();
    }

    /// <summary>vfunc_67 @0x141942a10: every page deactivates, UIDialog's close (through the host's CloseDialog, which
    /// calls <see cref="CloseMovie"/>), simple mode and the tab reset.</summary>
    public override void Close() => Dialog.Close();

    /// <summary>The layer a key cell holds the own pc's move keys with while it waits for its key (FUN_141901390(release, 0x4ef3)).</summary>
    public const int KeyEditLayer = 0x4ef3;

    /// <summary>The dialog goes without its close in the middle of a key edit: the move keys go back.</summary>
    protected internal override void GiveKeys() { if (!IsClosed) KeyInput.Move(true, KeyEditLayer); }

    /// <summary>UIDialog::vfunc_67, the movie's close tween.</summary>
    public void CloseMovie()
    {
        if (Form != null) { base.Close(); return; }
        camStrengthSlider = null;
        camStrengthValue = null;
        for (int i = 0; i < ownEntries.Count; i++) ownEntries[i].Built = null;
        ownChildrenByTab.Clear();
        builtExtraTabs.Clear();
        adjustedTabs.Clear();
        ownLayouts.Clear();
        hookedDropdowns.Clear();
        cachedTemplates = null;
        ownSliderDirty = false;
        initMovieTab = 0;
        ForgetSearch();
        base.Close();
    }

    /// <summary>
    /// vfunc_49 @0x141943230 (uigameoptiondialog.cpp:321): the image option tooltip of "m_hdr" and "m_shimmer": the
    /// description, on and off texts (string ids the movie localizes) and CommonResource m_strHdrPath (HDR_PATH) /
    /// m_strDistortionPath (distortion_path) as the image.
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string name = Rt.ToString(args.ElementAtOrDefault(0));
        string kind = name switch { "m_hdr" => "hdr", "m_shimmer" => "shimmer", _ => null };
        if (kind == null) return null;
        return new Dictionary<string, object>
        {
            ["tooltip"] = "export_common_tooltip_tooltipImageOption",
            ["optionDesc"] = "$s_gameoption_tooltip_" + kind,
            ["optionOn"] = "$s_gameoption_tooltip_" + kind + "_on",
            ["optionOff"] = "$s_gameoption_tooltip_" + kind + "_off",
            ["imgPath"] = Model.Tables.CommonResource(kind == "hdr" ? "HDR_PATH" : "distortion_path"),
        };
    }

    /// <summary>vfunc_28 @0x141942cc0 takes OnCloseDialog itself (the modified / quick-slot checks) before UIDialog's.</summary>
    public override bool OnCallbackBeforeDialog(string name, object[] args) =>
        string.Equals(name, "OnCloseDialog", StringComparison.OrdinalIgnoreCase) && Dialog.Call(name, args);

    /// <summary>vfunc_28 @0x141942cc0: the dialog's calls, then the open page's (vfunc_5). Our own page's tab and each
    /// original tab's port-added rows are built lazily when that tab is first opened.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (args.Length > 0 && string.Equals(name, "OnOpenTab", StringComparison.OrdinalIgnoreCase))
        {
            int tabIdx = Rt.ToInt32(args[0]);
            if (OwnEntryAt(tabIdx) is { Built: null } opening)
                BuildOwnTab(opening);
            bool opened = Dialog.Call(name, args);
            AdjustTabAfterConfig(tabIdx);
            clientRowsStale = true;
            DimSearchRows(tabIdx);
            return opened;
        }
        if (args.Length > 0 && string.Equals(name, "OnTabInit", StringComparison.OrdinalIgnoreCase))
        {
            int tabIdx = Rt.ToInt32(args[0]);
            initMovieTab = tabIdx;
            try
            {
                if (OwnEntryAt(tabIdx) == null) EnsureTabExtras(tabIdx);
                HookTabDropdowns(tabIdx);
                return Dialog.Call(name, args);
            }
            finally
            {
                initMovieTab = 0;
                clientRowsStale = true;
                DimSearchRows(tabIdx);
            }
        }
        return Dialog.Call(name, args);
    }

    // ---- our own page & per-tab port-added rows (not the client's) -------------------------------------------------

    /// <summary>One of our page list entries: its page, its button (group), its place in that button's side list (0 for
    /// a button of our own), whether it is an entry of a client button's side list, its movie index, and its tab once
    /// built.</summary>
    sealed class OwnEntry
    {
        public IOwnOptionTab Tab;
        public int Group, Slot, Index;
        public bool InList;
        public AsObject Built;
    }

    readonly List<OwnEntry> ownEntries = new();
    int initMovieTab;
    readonly Dictionary<int, Dictionary<string, object>> ownChildrenByTab = new();
    readonly HashSet<int> builtExtraTabs = new();
    readonly HashSet<int> adjustedTabs = new();
    readonly HashSet<object> hookedDropdowns = new();
    Func<object[], object> dropdownSelectOwn, dropdownSelectTab;
    TabTemplates? cachedTemplates;
    bool ownSliderDirty;
    Func<object[], object> dropdownChanged;
    Func<object[], object> sliderChanged;

    struct TabTemplates
    {
        public AsTextField Header;
        public AsDisplayObject Line, Check, Slider, Dropdown, Input, Button;
        public string DropdownAniClass;
        public double GraphicWidth;
    }

    static readonly string[] SliderTemplateProps = { "offsetLeft", "offsetRight", "snapping" };

    /// <summary>The bar (export_buttonbar, a CLIK ButtonBar with a fixed buttonWidth) draws only the buttons that fit its
    /// width (ButtonBar.drawLayout): with our entries added, a data set with wider buttons (98 px on a 630 px bar) would
    /// lose the last one. Narrows buttonWidth
    /// just enough for <paramref name="count"/> buttons; a bar they already fit is left as it is.</summary>
    void FitButtons(object option, int count)
    {
        double bw = Rt.ToNumber(Host.Get(option, "buttonWidth"));
        double sp = Rt.ToNumber(Host.Get(option, "spacing"));
        double width = Rt.ToNumber(Host.Get(option, "width"));
        if (count <= 0 || !(bw > 0) || !(width > 0)) return;
        if (double.IsNaN(sp)) sp = 0;
        // the bar's drawLayout keeps a button while _width > x + width + spacing (strictly), x = i * (width + spacing)
        if (count * (bw + sp) < width) return;
        Host.Set(option, "buttonWidth", Math.Ceiling(width / count - sp) - 1);
    }

    /// <summary>Our own page list entry: one more button after the movie's own, with one category (or one more entry of a
    /// client button's side list: <see cref="AddListEntry"/>), whose tab is built from the Graphics tab's parts only when it
    /// is first opened (<see cref="BuildOwnTab"/>). The movie's own entries, groups
    /// and tab instances are left as they are; the entry's group goes in at the button's position, so the groups after it
    /// (the account group, which has no button) keep following their buttons. Returns the movie index of the tab (the
    /// movie counts every tab of every group from 1), 0 when the movie is not as expected.</summary>
    public int AddOwnTab(IOwnOptionTab tab)
    {
        if (Form != null) return Form.AddOwnTab(tab);
        // the same page again is a new load that did not pass through OnLoadComplete
        for (int i = 0; i < ownEntries.Count; i++)
            if (ReferenceEquals(ownEntries[i].Tab, tab)) { ResetOwnTabs(); break; }
        if (Host?.Entity == null) return 0;
        var e = Host.Entity;
        var option = Host.Get(e, "m_option");
        var provider = Host.Get(option, "dataProvider");
        if (Host.Get(e, "m_tabInstance") is not AsArray tabs || Host.Get(e, "m_categoryDict") is not AsArray categories
            || Host.Get(e, "m_categoryLastSelect") is not AsArray lastSelect || Rt.IsNullish(provider))
            return 0;
        int button = Rt.ToInt32(Host.Get(provider, "length"));
        if (button > tabs.Items.Count || button > categories.Items.Count || button > lastSelect.Items.Count) return 0;
        var entry = new Dictionary<string, object>
        {
            ["label"] = tab.Label,
            ["tooltipData"] = new Dictionary<string, object>
            {
                ["className"] = "export_common_tooltip_tooltipText", ["id"] = tab.Tooltip, ["align"] = "topLeft",
            },
        };
        int index = 1;
        if (tab.ParentGroup >= 0)
            return AddListEntry(tab, tabs, categories, entry);
        for (int i = 0; i < button; i++) index += (tabs.Items[i] as AsArray)?.Items.Count ?? 0;
        Host.Invoke(tabs, "splice", button, 0, new List<object> { null });
        Host.Invoke(categories, "splice", button, 0, new List<object> { entry });
        Host.Invoke(lastSelect, "splice", button, 0, 0);
        Host.Invoke(provider, "push", entry);
        FitButtons(option, button + 1);
        Host.Invoke(provider, "invalidate");   // push alone does not tell the bar (no CHANGE): it would draw no button for it
        Host.Invoke(option, "validateNow");
        var b = Host.Invoke(option, "getButtonAt", button);
        if (!Rt.IsNullish(b)) Host.Invoke(b, "setNew", false);
        ownEntries.Add(new OwnEntry { Tab = tab, Group = button, Index = index });
        return index;
    }

    /// <summary>Our page as one more entry of a client button's side list (setupCategory's m_categoryDict list and the
    /// button's m_tabInstance slots): after the client's entries, before a debug entry (updateCategory drops that one when
    /// the movie is not in debug, so it has to stay last); a <see cref="IOwnOptionTab.ListFirst"/> entry goes before the
    /// client's entries instead, after the list-first entries already there. The movie's toIndex counts it with the slots
    /// before it.</summary>
    int AddListEntry(IOwnOptionTab tab, AsArray tabs, AsArray categories, Dictionary<string, object> entry)
    {
        int group = tab.ParentGroup;
        if (group >= tabs.Items.Count || group >= categories.Items.Count
            || tabs.Items[group] is not AsArray slots || categories.Items[group] is not AsArray list)
            return 0;
        int slot = slots.Items.Count;
        if (tab.ListFirst)
        {
            slot = 0;
            for (int i = 0; i < ownEntries.Count; i++)
                if (ownEntries[i].InList && ownEntries[i].Group == group && ownEntries[i].Tab.ListFirst) slot++;
        }
        else if (list.Items.Count > 0 && list.Items[^1] is AsObject last && Rt.ToBoolean(Host.Get(last, "debug"))) slot--;
        if (slot < 0 || slot > list.Items.Count) return 0;
        slots.Items.Insert(slot, null);
        Host.Invoke(list, "splice", slot, 0, entry);
        int index = 1 + slot;
        for (int i = 0; i < group; i++) index += (tabs.Items[i] as AsArray)?.Items.Count ?? 0;
        FitCategoryList(list.Items.Count);
        ownEntries.Add(new OwnEntry { Tab = tab, Group = group, Slot = slot, InList = true, Index = index });
        return index;
    }

    /// <summary>The side list (m_category, buttons of a fixed height, no scrolling) grows to hold
    /// <paramref name="entries"/> buttons when that is more than it was authored for.</summary>
    void FitCategoryList(int entries)
    {
        var category = Host.Get(Host.Entity, "m_category");
        if (Rt.IsNullish(category)) return;
        var b0 = Host.Invoke(category, "getButtonAt", 0);
        double bh = Rt.IsNullish(b0) ? 31 : Rt.ToNumber(Host.Get(b0, "height"));
        if (!(bh > 0)) bh = 31;
        double sp = Rt.ToNumber(Host.Get(category, "spacing"));
        if (double.IsNaN(sp)) sp = 0;
        // drawButtons places a button only while _height > its y + height + spacing, so the last one needs one more pixel
        double need = entries * (bh + sp) + 1;
        if (Rt.ToNumber(Host.Get(category, "height")) >= need) return;
        Host.Set(category, "height", need);
        // The new height asks for a layout, and one of a bar that has no entries yet drops its selection to -1. Left for
        // later it ran in setLobbyTab's validateNow, and the lobby opened on no page: run it now, then select the first
        // entry again as initData does.
        Host.Invoke(category, "validateNow");
        Host.Set(category, "selectedIndex", 0);
    }

    /// <summary>Forgets our entries and every tab built from them (a new movie places them again).</summary>
    void ResetOwnTabs()
    {
        ownEntries.Clear(); ownChildrenByTab.Clear(); builtExtraTabs.Clear(); adjustedTabs.Clear(); ownLayouts.Clear(); hookedDropdowns.Clear();
        cachedTemplates = null; ownSliderDirty = false; initMovieTab = 0;
        ForgetSearch();
    }

    OwnEntry OwnEntryAt(int index)
    {
        if (index <= 0) return null;
        for (int i = 0; i < ownEntries.Count; i++) if (ownEntries[i].Index == index) return ownEntries[i];
        return null;
    }

    /// <summary>Enables our own pages' buttons (the movie's enableTabButton(index, enabled)); setLobbyTab in simple mode
    /// greys every button but 1, 2 and 4, and ours hold graphics and reading settings like Graphics does.</summary>
    public void EnableOwnTab()
    {
        if (Form != null) { Form.EnableOwnTab(); return; }
        if (Host?.Entity == null) return;
        for (int i = 0; i < ownEntries.Count; i++)
            if (ownEntries[i].Group > 0 && !ownEntries[i].InList) Host.Invoke(Host.Entity, "enableTabButton", ownEntries[i].Group, true);
    }
    /// <summary>The tab of our own page at movie index <paramref name="index"/> once built, null otherwise.</summary>
    public AsObject OwnTabAt(int index) => OwnEntryAt(index)?.Built;

    // Placement in the tab, from the client's own rows: labels at the Graphics tab's label x, lines at its line's x and
    // scale, check boxes at its check boxes' x and scale. The steps are the Sound tab's Basic Settings (the client's
    // tightest rows): under a line a check box 11 lower (the next 32 lower, the next line 34 under the last), a slider's
    // label 7 lower (the slider 23 under its label, the next line 23 under the slider); a dropdown 12 under its line
    // (its label 6 lower, the next 35 lower, the next line 42 under the last: the Graphics tab's m_optimalHide and the
    // Language tab's rows); a group label as a slider's label, its first row 29 under it. A page of ours starts as the
    // Sound tab does (its first check box at 14). A lock's note sits 27 under its row, 32 under a
    // dropdown (a taller box, whose edge the text touched at 27). A client tab whose own sliders sit wider keeps its own
    // two slider steps (PageSliderSteps: Camera and Interface, label 15 under the line, line 33 under the slider).
    const double FirstLineY = 3, LineToCheck = 11, CheckPitch = 32, CheckToLine = 34, CheckH = 31, LineToLabel = 7,
        LabelToSlider = 23, SliderToLine = 23, LineToDropdown = 12, DropdownToLabel = 6, DropdownPitch = 35,
        DropdownToLine = 42, DropdownLabelGap = 12, GroupLabelToRow = 29, RowToNote = 27, DropdownToNote = 32,
        NoteToRow = 29, NoteToLine = 31, NoteX = 46, DropdownWidth = 210, SplitBelowInstrument = 83, SplitToNextRow = 7;
    /// <summary>A lock's reason under its row: the grey the client gives text that is not available (the offline members
    /// of the guild and club lists: GuildMemberRenderer, ClubMemberRenderer).</summary>
    const uint NoteColor = 0x707070;

    static readonly string[] DropdownTemplateProps =
    {
        "dropdown", "itemRenderer", "scrollBar", "menuWrapping", "menuDirection", "menuWidth",
        "menuMargin", "menuRowCount", "menuRowsFixed", "menuRendererMargin", "menuPadding",
        "menuOffset", "thumbOffsetTop", "thumbOffsetBottom", "_soundClick", "_soundOver", "_soundOut",
    };

    /// <summary>Opens dropdown menus upward when placed in the lower half of the tab so the list stays inside the
    /// viewport, and downward when placed in the upper half.</summary>
    internal static string DropdownMenuDirection(double rowY) => rowY > 300 ? "up" : "down";

    static bool IsAnimationDropDown(AsObject o)
    {
        for (var cls = o?.Class; cls != null; cls = cls.Super)
            if (string.Equals(cls.Name, "scaleform.ms2.controls.AnimationDropDownMenu", StringComparison.Ordinal))
                return true;
        return false;
    }

    object OnDropdownSelectOwn(object[] args) => HandleDropdownSelect(args, adjustDirection: true);
    object OnDropdownSelectTab(object[] args) => HandleDropdownSelect(args, adjustDirection: false);

    object HandleDropdownSelect(object[] args, bool adjustDirection)
    {
        if (Host?.Entity == null || args is not { Length: > 0 } || Rt.IsNullish(args[0])) return null;
        var dd = Host.Get(args[0], "currentTarget");
        if (Rt.IsNullish(dd) || !Rt.ToBoolean(Host.Get(dd, "selected"))) return null;
        if (adjustDirection && Host.Get(dd, "parent") is { } tab && !Rt.IsNullish(tab))
        {
            double viewY = Rt.ToNumber(Host.Get(dd, "y")) + Rt.ToNumber(Host.Get(tab, "y"));
            Host.Set(dd, "menuDirection", DropdownMenuDirection(viewY));
        }
        var ani = Host.Get(dd, "m_dropdownAni");
        // AnimationDropDownMenu.hideDropdown() plays "_hide" and only drops the old list when the clip's HIDE event fires
        // (onHideComplete). A reopen during that tween (open() raises select before showDropdown()) would leave the old
        // list drawn under the new one, and the late HIDE would then take the new list away. Fire the pending HIDE now,
        // as the tween's last frame would.
        if (ani is AsEventDispatcher pending && pending.hasEventListener("hide"))
            pending.dispatchEvent((AsEvent)Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ComponentEvent"), new object[] { "hide" }));
        if (!Rt.IsNullish(ani) && Host.Get(ani, "parent") is { } parent && !Rt.IsNullish(parent))
        {
            int top = Rt.ToInt32(Host.Get(parent, "numChildren")) - 1;
            if (top >= 0) Host.Invoke(parent, "setChildIndex", ani, top);
        }
        return null;
    }

    void HookDropdownRaise(object dd, bool own)
    {
        if (Rt.IsNullish(dd) || !hookedDropdowns.Add(dd)) return;
        var listener = own
            ? (dropdownSelectOwn ??= OnDropdownSelectOwn)
            : (dropdownSelectTab ??= OnDropdownSelectTab);
        Host.Invoke(dd, "addEventListener", "select", listener, false, 0, false);
        if (own)   // an entry picked: the page re-reads what depends on the dropdown (Update -> TakeOwnSliderChanged)
            Host.Invoke(dd, "addEventListener", "change", dropdownChanged ??= _ => { ownSliderDirty = true; return null; }, false, 0, false);
    }

    /// <summary>Opens movie tab <paramref name="tabIndex"/> as a click on its page list entry and category does (onOption,
    /// then onCategory past the group's first tab); the movie counts every tab of every group of m_tabInstance from 1.
    /// False when the movie is not up or has no such tab.</summary>
    public bool ShowTab(int tabIndex)
    {
        if (Form != null) return Form.ShowTab(tabIndex);
        if (!MovieNav(tabIndex, out int group, out int category)) return false;
        OpenMovieTab(group, category);
        return true;
    }

    /// <summary>Selects page list entry <paramref name="group"/> and its category <paramref name="category"/> as the
    /// clicks do: onOption, then onCategory past the group's first tab.</summary>
    void OpenMovieTab(int group, int category)
    {
        var e = Host.Entity;
        Host.Set(Host.Get(e, "m_option"), "selectedIndex", group);
        Host.Invoke(e, "onOption", (object)null);
        var catBar = Host.Get(e, "m_category");
        if (category > 0 && !Rt.IsNullish(catBar) && Rt.ToInt32(Host.Get(catBar, "selectedIndex")) != category)
        {
            Host.Set(catBar, "selectedIndex", category);
            Host.Invoke(e, "onCategory", (object)null);
        }
    }

    /// <summary>Hooks every AnimationDropDownMenu on <paramref name="tabIndex"/> so opening any dropdown raises its
    /// m_dropdownAni popup above every other row and control on that tab.</summary>
    void HookTabDropdowns(int tabIndex)
    {
        if (Host?.Entity == null) return;
        if (Host.Invoke(Host.Entity, "getTabComponent", tabIndex) is AsContainer tab)
            HookTabDropdowns(tab);
    }

    void HookTabDropdowns(AsContainer container)
    {
        for (int i = 0, n = container.Children.Count; i < n; i++)
        {
            var child = container.Children[i];
            if (IsAnimationDropDown(child))
                HookDropdownRaise(child, own: false);
            else if (child is AsContainer sub && sub.Children.Count > 0)
                HookTabDropdowns(sub);
        }
    }

    // Port extension on the original Camera tab (GameOptionCamera): replaces m_enableVibrateEffect (y 46) with a
    // divider + 0-150% Camera Shake Strength slider matching the exact native spacing of the two sliders below it
    // (checkbox y 14 -> divider y 49 (+35) -> label y 66 (+17) -> slider y 87 (+21) -> next divider y 120 (+33)).
    const double CameraStrengthDividerY = 49, CameraStrengthLabelY = 66, CameraStrengthSliderY = 87,
        CameraStrengthLabelMinWidth = 360, CameraStrengthShiftThresholdY = 80, CameraStrengthShift = 39;

    static readonly string[] CameraSliderTemplateProps =
    {
        "liveDragging", "offsetLeft", "offsetRight", "snapping", "useTooltip", "hideStatusbar",
    };

    static readonly Func<object[], object> CameraStrengthTooltipFn = FormatCameraStrengthTooltip;
    static object FormatCameraStrengthTooltip(object[] a) =>
        ((int)Math.Round(Rt.ToNumber(a is { Length: > 0 } ? a[0] : null))) + "%";

    AsObject camStrengthSlider;
    AsTextField camStrengthValue;
    Func<object[], object> camStrengthChanged;

    object OnCameraStrengthChanged(object[] _)
    {
        if (camStrengthSlider == null || Dialog?.Host?.CameraShakeStrengthLock != null) return null;
        int v = (int)Math.Round(Rt.ToNumber(Host.Get(camStrengthSlider, "value")));
        if (camStrengthValue != null) Host.Set(camStrengthValue, "text", CameraOptionPage.FormatVibrateStrengthLabel(v, false));
        return null;
    }

    AsTextField AddCameraText(AsDisplayObject camTab, AsTextField template, string name, string text, double x, double y, double minWidth)
    {
        if (NewMovieControl("flash.text.TextField") is not AsTextField f) return null;
        f.Symbol = template.Symbol;
        f.Scope = template.Scope;
        f.FromSymbol(template.Symbol);
        Host.Set(f, "name", name);
        Host.Set(f, "width", Math.Max(minWidth, Rt.ToNumber(Host.Get(template, "width"))));
        Host.Set(f, "text", text);
        Host.Set(f, "x", x);
        Host.Set(f, "y", y);
        Host.Invoke(camTab, "addChild", f);
        return f;
    }

    /// <summary>Port extension on the original Camera tab (GameOptionCamera, m_tabInstance[0][0]): removes the original
    /// m_enableVibrateEffect checkbox from the tab and replaces it in place with a single 0-150% Camera Shake Strength
    /// slider copying m_cameraLooseStep's look and size (without unused snapping tick clips), shifting the two sliders
    /// below down by 39 px. Runs right after initData creates m_tabInstance and before the tab is added to m_container,
    /// so GameOptionTab.handleAddedToStage validates the slider and registers it with m_apply.</summary>
    void EnhanceCameraTab()
    {
        camStrengthSlider = null;
        camStrengthValue = null;
        var e = Host?.Entity;
        if (e == null || Host.Get(e, "m_tabInstance") is not AsArray tabs || tabs.Items.Count == 0) return;
        if (tabs.Items[0] is not AsArray camGroup || camGroup.Items.Count == 0) return;
        var camTab = camGroup.Items[0] as AsDisplayObject;
        if (camTab == null) return;
        AsDisplayObject vibrateCheck = null, sliderTemplate = null, lineTemplate = null;
        AsTextField labelTemplate = null;
        int count = Rt.ToInt32(Host.Get(camTab, "numChildren"));
        for (int i = 0; i < count; i++)
        {
            var c = Host.Invoke(camTab, "getChildAt", (double)i) as AsDisplayObject;
            if (c == null) continue;
            var nm = Rt.ToString(Host.Get(c, "name"));
            if (nm == CameraOptionPage.VibrateStrengthControl) return;
            if (nm == "m_enableVibrateEffect") vibrateCheck = c;
            else if (nm == "m_cameraLooseStep") sliderTemplate = c;
            else if (c is AsTextField tf && labelTemplate == null) labelTemplate = tf;
            else if (lineTemplate == null && Rt.ToNumber(Host.Get(c, "y")) >= CameraStrengthShiftThresholdY
                && Rt.ToNumber(Host.Get(c, "scaleX")) > 10.0) lineTemplate = c;
        }
        if (vibrateCheck == null || sliderTemplate == null || labelTemplate == null) return;

        // Replace the original checkbox in place: remove it from the tab display list so only the single 0-150% slider exists.
        Host.Invoke(camTab, "removeChild", vibrateCheck);

        int remaining = Rt.ToInt32(Host.Get(camTab, "numChildren"));
        for (int i = 0; i < remaining; i++)
        {
            var c = Host.Invoke(camTab, "getChildAt", (double)i) as AsDisplayObject;
            if (c == null) continue;
            double cy = Rt.ToNumber(Host.Get(c, "y"));
            if (cy >= CameraStrengthShiftThresholdY) Host.Set(c, "y", cy + CameraStrengthShift);
        }

        if (lineTemplate != null && NewMovieControl(lineTemplate.Class.Name) is { } div)
        {
            Host.Set(div, "x", Rt.ToNumber(Host.Get(lineTemplate, "x")));
            Host.Set(div, "y", CameraStrengthDividerY);
            Host.Set(div, "scaleX", Rt.ToNumber(Host.Get(lineTemplate, "scaleX")));
            Host.Set(div, "scaleY", Rt.ToNumber(Host.Get(lineTemplate, "scaleY")));
            Host.Invoke(camTab, "addChild", div);
        }

        var camOpt = Dialog?.Host?.Options?.CameraOption;
        int stored = Dialog?.Host?.CameraShakeStrength ?? CameraOptions.DefaultVibrateStrength;
        string shakeLock = Dialog?.Host?.CameraShakeStrengthLock;
        int initialStrength = CameraOptions.EffectiveVibrateStrength(camOpt?.VibrateEffect ?? true, stored);

        camStrengthValue = AddCameraText(camTab, labelTemplate, CameraOptionPage.VibrateStrengthValueControl,
            CameraOptionPage.FormatVibrateStrengthLabel(initialStrength, shakeLock != null),
            Rt.ToNumber(Host.Get(labelTemplate, "x")), CameraStrengthLabelY, CameraStrengthLabelMinWidth);

        if (NewMovieControl(sliderTemplate.Class.Name) is not { } sl) return;
        camStrengthSlider = sl;
        Host.Set(sl, "name", CameraOptionPage.VibrateStrengthControl);
        Host.Set(sl, "x", Rt.ToNumber(Host.Get(sliderTemplate, "x")));
        Host.Set(sl, "y", CameraStrengthSliderY);
        Host.Set(sl, "scaleX", Rt.ToNumber(Host.Get(sliderTemplate, "scaleX")));
        Host.Set(sl, "scaleY", Rt.ToNumber(Host.Get(sliderTemplate, "scaleY")));
        for (int i = 0; i < CameraSliderTemplateProps.Length; i++)
        {
            var prop = CameraSliderTemplateProps[i];
            if (Host.Get(sliderTemplate, prop) is { } sv && !Rt.IsNullish(sv)) Host.Set(sl, prop, sv);
        }
        Host.Set(sl, "showSnapping", false);
        Host.Set(sl, "maximum", (double)CameraOptions.MaxVibrateStrength);
        Host.Set(sl, "minimum", (double)CameraOptions.MinVibrateStrength);
        Host.Set(sl, "snapInterval", 10.0);
        Host.Set(sl, "value", (double)initialStrength);
        Host.Set(sl, "enabled", shakeLock == null);
        Host.Set(sl, "tooltiplabelFunction", CameraStrengthTooltipFn);
        Host.Invoke(sl, "addEventListener", "valueChange", camStrengthChanged ??= OnCameraStrengthChanged, false, 0, false);
        Host.Invoke(camTab, "addChild", sl);
    }

    bool TryGetTemplates(out TabTemplates tpl)
    {
        if (cachedTemplates is { } cached) { tpl = cached; return true; }
        tpl = default;
        var e = Host?.Entity;
        if (e == null || Host.Get(e, "m_tabInstance") is not AsArray tabs) return false;
        // the Graphics group's tab: its parts are the templates; the Interface tab's reset button (or dialog's m_apply) is the button template
        var graphic = (tabs.Items.ElementAtOrDefault(1) as AsArray)?.Items.ElementAtOrDefault(0) as AsDisplayObject;
        AsTextField header = null; AsDisplayObject line = null, check = null, slider = null, dropdown = null, input = null;
        if (graphic != null)
        {
            check = Host.Get(graphic, "m_vsync") as AsDisplayObject;
            dropdown = Host.Get(graphic, "m_shadow") as AsDisplayObject;
            slider = (Host.Get(graphic, "m_effectStep") as AsDisplayObject) ?? (Host.Get(graphic, "m_quality") as AsDisplayObject);
            input = Host.Get(graphic, "m_customInput") as AsDisplayObject;
            for (int i = 0, n = Rt.ToInt32(Host.Get(graphic, "numChildren")); i < n && header == null; i++)
            {
                var c = Host.Invoke(graphic, "getChildAt", (double)i) as AsDisplayObject;
                if (header == null && c is AsTextField t && (string)(t.Symbol?["text"] as System.Text.Json.Nodes.JsonObject)?["initial"] == "$s_gameoption_effectStep") header = t;
            }
            line = CommonLine(graphic);
        }
        if (header == null || line == null || check == null) { Host.RT.NoteMissing("options: graphics tab parts"); return false; }
        double gw = graphic != null ? Rt.ToNumber(Host.Get(graphic, "width")) : 490.0;
        if (double.IsNaN(gw) || gw < 490.0) gw = 490.0;
        string ddAniClass = dropdown != null && Host.Get(dropdown, "m_dropdownAni") is AsObject ddAniObj
            ? ddAniObj.Class?.Name : null;
        tpl = new TabTemplates
        {
            Header = header, Line = line, Check = check, Slider = slider,
            Dropdown = dropdown, Input = input, Button = null, DropdownAniClass = ddAniClass, GraphicWidth = gw,
        };
        cachedTemplates = tpl;
        return true;
    }

    AsDisplayObject GetButtonTemplate()
    {
        if (cachedTemplates is { Button: not null } c) return c.Button;
        AsDisplayObject button = null;
        if (Host?.Entity != null && Host.Get(Host.Entity, "m_tabInstance") is AsArray tabs
            && tabs.Items.ElementAtOrDefault(0) is AsArray gameGroup)
        {
            for (int g = 0; g < gameGroup.Items.Count && button == null; g++)
            {
                if (gameGroup.Items[g] is not AsDisplayObject gt) continue;
                var candidate = Host.Get(gt, "m_resetUILayout") as AsDisplayObject
                    ?? Host.Invoke(gt, "getChildByName", "m_resetUILayout") as AsDisplayObject;
                if (candidate != null) button = candidate;
            }
        }
        button ??= Host?.Child("m_apply") as AsDisplayObject;
        if (cachedTemplates is { } tpl) { tpl.Button = button; cachedTemplates = tpl; }
        return button;
    }

    /// <summary>The row's hover tooltip as the client's rows have theirs (tooltipData, the common text tooltip, top left,
    /// 300 ms on and 5 s off, as the client's Battle check boxes); set before the control is added, as the movies do.</summary>
    void SetRowTip(AsObject control, string tip)
    {
        if (string.IsNullOrEmpty(tip)) return;
        Host.Set(control, "tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", OptionTooltips.Localize(tip)),
            ("align", "topLeft"), ("onDelay", 300.0), ("offDelay", 5000.0)));
    }

    /// <summary>Populates <paramref name="rows"/> into <paramref name="tab"/> below the line at <paramref name="lineY"/>
    /// (a page of ours: the virtual line above its first row) using the Graphics tab's component templates; every object
    /// added goes into <paramref name="placed"/>. Returns where the next line would go (the content's end).</summary>
    double PopulateOwnRows(AsObject tab, Dictionary<string, object> children, List<AsDisplayObject> placed,
        IReadOnlyList<OwnRow> rows, in TabTemplates tpl, double lineY, bool excludeButtonsFromApply,
        AsDisplayObject pageLine = null, double pageCheckX = double.NaN,
        double lineToLabel = LineToLabel, double sliderToLine = SliderToLine)
    {
        var header = tpl.Header;
        var line = pageLine ?? tpl.Line;
        var check = tpl.Check;
        var slider = tpl.Slider;
        var dropdown = tpl.Dropdown;
        var input = tpl.Input;
        var button = tpl.Button;
        double labelX = Rt.ToNumber(Host.Get(header, "x"));
        double checkX = double.IsNaN(pageCheckX) ? Rt.ToNumber(Host.Get(check, "x")) : pageCheckX;
        // the rows are an array (OwnOptionSlice's layout): read as one, not through IReadOnlyList, whose array helper over
        // the OwnRow struct no precompiled image holds (2 methods JIT-compiled at the first options open)
        var rowArr = rows as OwnRow[] ?? CopyRows(rows);
        // the dropdowns of one run sit right after the run's widest label, as the client's Graphics and Language rows
        var runDd = new List<AsObject>();
        var runInputs = new List<AsObject>();   // a custom value's field, right of its dropdown
        double runLabelW = 0;
        // nothing of ours goes past where the page's section lines end
        double pageEnd = Rt.ToNumber(Host.Get(line, "x")) + Rt.ToNumber(Host.Get(line, "width"));
        void AlignRunDropdowns()
        {
            double x = labelX + Math.Ceiling(runLabelW) + DropdownLabelGap, w = DropdownWidth;
            for (int i = 0; i < runInputs.Count; i++) w = Math.Max(w, DropdownWidth + DropdownLabelGap + Rt.ToNumber(Host.Get(runInputs[i], "width")));
            if (x + w > pageEnd) x = Math.Max(labelX, pageEnd - w);
            for (int i = 0; i < runDd.Count; i++) Host.Set(runDd[i], "x", x);
            for (int i = 0; i < runInputs.Count; i++) Host.Set(runInputs[i], "x", x + DropdownWidth + DropdownLabelGap);
            runDd.Clear();
            runInputs.Clear();
            runLabelW = 0;
        }
        void Add(AsDisplayObject o)
        {
            Host.Invoke(tab, "addChild", o);
            placed.Add(o);
        }

        AsTextField Text(string name, string text, double ty, double tx)
        {
            if (NewMovieControl("flash.text.TextField") is not AsTextField f) return null;
            f.FromSymbol(header.Symbol);
            if (name != null)
            {
                Host.Set(f, "name", name);
                children[name] = f;
            }
            Host.Set(f, "text", text ?? "");
            Host.Set(f, "x", tx);
            Host.Set(f, "y", ty);
            Add(f);
            return f;
        }

        // the next row of the current block (NaN: the first row under a line), where the next line goes, and the last
        // control's y and kind (a lock note sits under it)
        double next = double.NaN, end = lineY, lastY = lineY;
        var lastKind = OwnRowKind.Line;
        double RowY(double belowLine) => double.IsNaN(next) ? lineY + belowLine : next;

        for (int r = 0; r < rowArr.Length; r++)
        {
            var row = rowArr[r];
            switch (row.Kind)
            {
                case OwnRowKind.Line:
                    AlignRunDropdowns();
                    if (NewMovieControl(line.Class.Name) is AsDisplayObject l)
                    {
                        PlaceLine(l, line, end);
                        Add(l);
                    }
                    lineY = end;
                    next = double.NaN;
                    break;
                case OwnRowKind.Header:
                    AlignRunDropdowns();
                    double hy = RowY(lineToLabel);
                    Text(HeaderName(r), row.Text, hy, labelX);
                    next = hy + GroupLabelToRow;
                    end = next + CheckToLine;
                    break;
                case OwnRowKind.Check:
                    double cy = RowY(LineToCheck);
                    if (NewMovieControl(check.Class.Name) is AsDisplayObject c)
                    {
                        Host.Set(c, "name", row.Name);
                        children[row.Name] = c;
                        Host.Set(c, "x", checkX);
                        Host.Set(c, "y", cy);
                        Host.Set(c, "scaleX", Rt.ToNumber(Host.Get(check, "scaleX")));
                        Host.Set(c, "scaleY", Rt.ToNumber(Host.Get(check, "scaleY")));
                        Host.Set(c, "label", row.Text);
                        SetRowTip(c, row.Tip);
                        HookRowReset(c);
                        Add(c);
                    }
                    next = cy + CheckPitch;
                    end = cy + CheckToLine;
                    lastY = cy;
                    break;
                case OwnRowKind.Slider:
                    double ly = RowY(lineToLabel);
                    // the label carries the value ("Label: 100%", set by the page) and, on a hover area over it, the row's
                    // tip: the client's SliderEx keeps tooltipData for its live value bubble (useTooltip, text replaced on
                    // every change), so a tip set on the slider never shows
                    if (Text(ExperimentalOptionPage.LabelName(row.Name), row.Text, ly, labelX) is { } sl)
                        AddTipArea(sl, row, children, Add);
                    double sy = ly + LabelToSlider;
                    if (slider != null && NewMovieControl(slider.Class.Name) is AsDisplayObject s)
                    {
                        Host.Set(s, "name", row.Name);
                        children[row.Name] = s;
                        Host.Set(s, "x", Rt.ToNumber(Host.Get(slider, "x")));
                        Host.Set(s, "y", sy);
                        Host.Set(s, "scaleX", Rt.ToNumber(Host.Get(slider, "scaleX")));
                        Host.Set(s, "scaleY", Rt.ToNumber(Host.Get(slider, "scaleY")));
                        for (int p = 0; p < SliderTemplateProps.Length; p++)
                            if (Host.Get(slider, SliderTemplateProps[p]) is { } sv && !Rt.IsNullish(sv))
                                Host.Set(s, SliderTemplateProps[p], sv);
                        Host.Set(s, "showSnapping", false);
                        Host.Set(s, "maximum", (double)row.Max);
                        Host.Set(s, "minimum", (double)row.Min);
                        if (row.Step > 0f)
                        {
                            Host.Set(s, "snapInterval", (double)row.Step);
                            Host.Set(s, "snapping", true);
                        }
                        Host.Set(s, "liveDragging", true);
                        sliderChanged ??= _ => { ownSliderDirty = true; return null; };
                        Host.Invoke(s, "addEventListener", "valueChange", sliderChanged, false, 0, false);
                        Host.Invoke(s, "addEventListener", "change", sliderChanged, false, 0, false);
                        HookRowReset(s);
                        Add(s);
                    }
                    next = sy + CheckPitch;
                    end = sy + sliderToLine;
                    lastY = sy;
                    break;
                case OwnRowKind.Button:
                    double by = RowY(LineToCheck);
                    var btnTpl = button ?? (button = GetButtonTemplate());
                    if (btnTpl != null && NewMovieControl(btnTpl.Class.Name) is AsDisplayObject b)
                    {
                        string actionName = row.Name;
                        if (excludeButtonsFromApply) ExcludeFromApply(actionName);
                        Host.Set(b, "name", actionName);
                        children[actionName] = b;
                        Host.Set(b, "x", checkX);
                        Host.Set(b, "y", by);
                        double bw = Rt.ToNumber(Host.Get(btnTpl, "width"));
                        if (bw < 190) Host.Set(b, "width", 190.0);
                        Host.Set(b, "label", row.Text);
                        SetRowTip(b, row.Tip);
                        Host.Invoke(b, "addEventListener", "buttonClick",
                            (Func<object[], object>)(_ => { Dialog.Call("OnOwnAction", actionName); return null; }), false, 0, false);
                        Add(b);
                    }
                    next = by + CheckPitch;
                    end = by + CheckToLine;
                    lastY = by;
                    break;
                case OwnRowKind.Choice:
                    double dy = RowY(LineToDropdown);
                    bool hasSecondary = !string.IsNullOrEmpty(row.SecondaryName);
                    var lbl = Text(ExperimentalOptionPage.LabelName(row.Name), row.Text, dy + DropdownToLabel, labelX);
                    if (lbl != null)
                    {
                        double tw = Accessibility.DrawnText.Width(Host, lbl);   // as wide as it is drawn at the player's text size
                        if (!double.IsNaN(tw) && tw > runLabelW) runLabelW = tw;
                    }
                    if (lbl != null) AddTipArea(lbl, row, children, Add, textOnly: true);   // the label shows the tip too
                    if (dropdown != null && NewMovieControl(dropdown.Class.Name) is AsDisplayObject dd)
                    {
                        Host.Set(dd, "name", row.Name);
                        children[row.Name] = dd;
                        runDd.Add(dd);
                        Host.Set(dd, "y", dy);
                        Host.Set(dd, "scaleX", Rt.ToNumber(Host.Get(dropdown, "scaleX")));
                        Host.Set(dd, "scaleY", Rt.ToNumber(Host.Get(dropdown, "scaleY")));
                        Host.Set(dd, "allowDeselect", true);
                        Host.Set(dd, "autoSize", "none");
                        for (int p = 0; p < DropdownTemplateProps.Length; p++)
                        {
                            var val = Host.Get(dropdown, DropdownTemplateProps[p]);
                            if (!Rt.IsNullish(val)) Host.Set(dd, DropdownTemplateProps[p], val);
                        }
                        if (Host.Get(dropdown, "m_dropdownAni") is AsObject ani && !string.IsNullOrEmpty(ani.Class?.Name))
                            Host.Set(dd, "dropdownAni", ani.Class.Name);
                        Host.Set(dd, "menuDirection", DropdownMenuDirection(dy));
                        Host.Set(dd, "menuMargin", 1);
                        Host.Set(dd, "width", DropdownWidth);
                        Host.Set(dd, "menuRowCount", (uint)Math.Clamp(row.Items?.Length ?? 1, 1, 8));
                        Host.Set(dd, "enabled", true);
                        Host.Set(dd, "visible", true);
                        var dpTpl = Host.Get(dropdown, "dataProvider") as AsObject;
                        if (row.Items != null && NewMovieControl(dpTpl?.Class.Name ?? "scaleform.clik.data.DataProvider") is { } dp)
                        {
                            for (int idx = 0; idx < row.Items.Length; idx++)
                                Host.Invoke(dp, "push", new Dictionary<string, object> { ["label"] = row.Items[idx], ["index"] = idx });
                            Host.Set(dd, "dataProvider", dp);
                        }
                        Host.Set(dd, "selectedIndex", 0);
                        SetRowTip(dd, row.Tip);
                        HookRowReset(dd);
                        Add(dd);
                    }
                    if (hasSecondary && input != null && NewMovieControl(input.Class.Name) is AsDisplayObject ti)
                    {
                        Host.Set(ti, "name", row.SecondaryName);
                        children[row.SecondaryName] = ti;
                        runInputs.Add(ti);
                        Host.Set(ti, "y", dy);
                        Host.Set(ti, "scaleX", Rt.ToNumber(Host.Get(input, "scaleX")));
                        Host.Set(ti, "scaleY", Rt.ToNumber(Host.Get(input, "scaleY")));
                        Host.Set(ti, "maxChars", 4);
                        Host.Set(ti, "restrict", "0-9");
                        Add(ti);
                    }
                    next = dy + DropdownPitch;
                    end = dy + DropdownToLine;
                    lastY = dy;
                    break;
                case OwnRowKind.Note:
                    // a lock's reason: one line of the client's grey text under the greyed row
                    double ny = lastY + (lastKind == OwnRowKind.Choice ? DropdownToNote : RowToNote);
                    if (Text(row.Name, row.Text, ny, lastKind == OwnRowKind.Check ? NoteX : labelX) is { } note)
                    {
                        Host.Set(note, "textColor", NoteColor);
                        Host.Set(note, "wordWrap", false);
                    }
                    next = ny + NoteToRow;
                    end = ny + NoteToLine;
                    break;
            }
            if (row.Kind != OwnRowKind.Note) lastKind = row.Kind;
        }
        AlignRunDropdowns();
        // Validate dropdowns after every row is added so AnimationDropDownMenu.configUI() appends each
        // m_dropdownAni above every control on the tab, and hook select to keep the open list on top.
        for (int r = 0; r < rowArr.Length; r++)
        {
            if (rowArr[r].Kind != OwnRowKind.Choice || !children.TryGetValue(rowArr[r].Name, out var ddObj)) continue;
            Host.Invoke(ddObj, "validateNow");
            HookDropdownRaise(ddObj, own: true);
        }
        return end;
    }

    /// <summary>The name of the hover area over a slider or dropdown row's label (it carries the row's tooltip).</summary>
    public static string TipAreaName(string control) => control + "TipArea";

    /// <summary>A transparent client component the size of <paramref name="label"/>, over it, carrying the row's tooltip
    /// (the TooltipManager registers any UIComponent with tooltipData when it reaches the stage); with
    /// <paramref name="textOnly"/> only as wide as the text, not the field (a dropdown sits right of it).</summary>
    void AddTipArea(AsTextField label, in OwnRow row, Dictionary<string, object> children, Action<AsDisplayObject> add,
        bool textOnly = false)
    {
        if (string.IsNullOrEmpty(row.Tip) || NewMovieControl("scaleform.clik.core.UIComponent") is not AsDisplayObject area) return;
        string name = TipAreaName(row.Name);
        Host.Set(area, "name", name);
        children[name] = area;
        double w = Rt.ToNumber(Host.Get(label, "width")), h = Rt.ToNumber(Host.Get(label, "height"));
        if (textOnly && Rt.ToNumber(Host.Get(label, "textWidth")) + 4 is var tw && tw < w) w = tw;   // 4: the field's gutters
        if (Host.Get(area, "graphics") is { } g && !Rt.IsNullish(g))
        {
            Host.Invoke(g, "beginFill", 0.0, 0.0);
            Host.Invoke(g, "drawRect", 0.0, 0.0, double.IsNaN(w) ? 200.0 : w, double.IsNaN(h) ? 24.0 : h);
            Host.Invoke(g, "endFill");
        }
        Host.Invoke(area, "setSize", double.IsNaN(w) ? 200.0 : w, double.IsNaN(h) ? 24.0 : h);
        Host.Set(area, "x", Rt.ToNumber(Host.Get(label, "x")));
        Host.Set(area, "y", Rt.ToNumber(Host.Get(label, "y")));
        SetRowTip(area, row.Tip);
        add(area);
    }

    /// <summary>A section line at <paramref name="y"/>, at the client line's x and scale.</summary>
    void PlaceLine(AsDisplayObject l, AsDisplayObject template, double y)
    {
        Host.Set(l, "x", Rt.ToNumber(Host.Get(template, "x")));
        Host.Set(l, "y", y);
        Host.Set(l, "scaleX", Rt.ToNumber(Host.Get(template, "scaleX")));
        Host.Set(l, "scaleY", Rt.ToNumber(Host.Get(template, "scaleY")));
    }

    static OwnRow[] CopyRows(IReadOnlyList<OwnRow> rows)
    {
        var a = new OwnRow[rows.Count];
        for (int i = 0; i < a.Length; i++) a[i] = rows[i];
        return a;
    }

    /// <summary>Appends port-added rows (<see cref="OptionPage.Extras"/>) below the existing native controls of an
    /// original client tab on its first <c>OnTabInit</c>. Runs before <c>handleAddedToStage</c> configures
    /// <c>m_scrollBar</c> and <c>m_apply.registerChildControl</c>, so scrolling and the Apply button work automatically;
    /// <see cref="AdjustTabAfterConfig"/> places them again once the tab's configUI has hidden its feature rows.</summary>
    void EnsureTabExtras(int tabIndex)
    {
        if (Host?.Entity == null || Dialog == null || builtExtraTabs.Contains(tabIndex)) return;
        var page = Dialog.GetPageByIndex(tabIndex);
        if (page?.Extras is not { } extras) return;
        var rows = extras.Rows as OwnRow[] ?? CopyRows(extras.Rows);   // read as an array (see PopulateOwnRows)
        builtExtraTabs.Add(tabIndex);
        if (rows.Length == 0) return;
        if (Host.Invoke(Host.Entity, "getTabComponent", tabIndex) is not AsDisplayObject tab) return;
        if (!TryGetTemplates(out var tpl)) return;

        var lay = new OwnLayout();
        lay.OwnSteps = PageSliderSteps(tab, lay.Objects, out lay.LineToLabel, out lay.SliderToLine);
        double lineY = ClientLineY(tab, lay.Objects, lay.SliderToLine, out bool endsWithLine);
        PageParts(tab, tpl, out lay.Line, out double pageCheckX);
        if (!endsWithLine && NewMovieControl(tpl.Line.Class.Name) is AsDisplayObject sep)
        {
            PlaceLine(sep, lay.Line, lineY);
            Host.Invoke(tab, "addChild", sep);
            lay.Separator = sep;
            lay.Objects.Add(sep);
        }
        if (!ownChildrenByTab.TryGetValue(tabIndex, out var children))
            ownChildrenByTab[tabIndex] = children = new Dictionary<string, object>();
        double endY = PopulateOwnRows(tab, children, lay.Objects, rows, tpl, lineY, excludeButtonsFromApply: true,
            lay.Line, pageCheckX, lay.LineToLabel, lay.SliderToLine);
        lay.Rows = rows;
        lay.Anchor = lay.Objects.Count > (lay.Separator != null ? 1 : 0) ? lay.Objects[lay.Separator != null ? 1 : 0] : null;
        lay.AnchorOffset = lay.Anchor != null ? Rt.ToNumber(Host.Get(lay.Anchor, "y")) - lineY : 0;
        lay.End = endY - lineY;
        ownLayouts[tabIndex] = lay;
        ParkDropdownLists(rows, children, endY);
        double curW = Rt.ToNumber(Host.Get(tab, "width"));
        if (double.IsNaN(curW) || curW < tpl.GraphicWidth) curW = tpl.GraphicWidth;
        Host.Invoke(tab, "setSize", curW, endY);
    }

    /// <summary>The page's own line (its x and scale) and check box x, so our rows line up with the client's on that
    /// page (the Sound page's lines sit at 1.3 and its check boxes at 20.45; the Graphics templates' differ); the
    /// templates' where the page has none.</summary>
    void PageParts(AsDisplayObject tab, in TabTemplates tpl, out AsDisplayObject line, out double checkX)
    {
        checkX = double.NaN;
        string checkClass = tpl.Check?.Class?.Name;
        for (int i = 0, n = Rt.ToInt32(Host.Get(tab, "numChildren")); i < n && double.IsNaN(checkX); i++)
            if (Host.Invoke(tab, "getChildAt", (double)i) is AsDisplayObject c && checkClass != null && c.Class?.Name == checkClass)
                checkX = Rt.ToNumber(Host.Get(c, "x"));
        line = CommonLine(tab) ?? tpl.Line;
    }

    /// <summary>The page's own slider steps, from its first slider with a line right above and right below it: from the
    /// line to the slider's label and from the slider to the next line (Camera and Interface 15 and 33, Sound 7 and 23);
    /// the Sound tab's, and false, where the page has no such slider (Graphics) or not yet (Gamepad Settings, whose
    /// configUI adds its lines: <see cref="FitConfiguredSteps"/>). <paramref name="own"/> are not the client's.</summary>
    bool PageSliderSteps(AsDisplayObject tab, List<AsDisplayObject> own, out double lineToLabel, out double sliderToLine)
    {
        const double near = 45;   // under a row's height past the widest step (38 from line to slider)
        lineToLabel = LineToLabel;
        sliderToLine = SliderToLine;
        if (cachedTemplates?.Slider?.Class?.Name is not { } sliderClass) return false;
        var lines = new List<double>();
        var sliders = new List<double>();
        for (int i = 0, n = Rt.ToInt32(Host.Get(tab, "numChildren")); i < n; i++)
        {
            if (Host.Invoke(tab, "getChildAt", (double)i) is not AsDisplayObject c || own.Contains(c)) continue;
            if (c.Class?.Name == "bg_inven_line") lines.Add(Rt.ToNumber(Host.Get(c, "y")));
            else if (c.Class?.Name == sliderClass) sliders.Add(Rt.ToNumber(Host.Get(c, "y")));
        }
        for (int s = 0; s < sliders.Count; s++)
        {
            double above = double.NaN, below = double.NaN;
            for (int i = 0; i < lines.Count; i++)
            {
                double d = lines[i] - sliders[s];
                if (d < 0 && d > -near && !(-d >= above)) above = -d;
                if (d > 0 && d < near && !(d >= below)) below = d;
            }
            if (double.IsNaN(above) || double.IsNaN(below) || above <= LabelToSlider) continue;
            lineToLabel = above - LabelToSlider;
            sliderToLine = below;
            return true;
        }
        return false;
    }

    /// <summary>A page whose lines came with its configUI (Gamepad Settings: label 12 under the line, line 37 under the
    /// slider): our rows, placed with the Sound tab's slider steps, move to the page's own steps, and our lines to its
    /// lines' x.</summary>
    void FitConfiguredSteps(AsDisplayObject tab, OwnLayout lay)
    {
        if (lay.OwnSteps) return;
        double oldLabel = lay.LineToLabel, oldLine = lay.SliderToLine;
        if (!PageSliderSteps(tab, lay.Objects, out double toLabel, out double toLine)) return;
        lay.OwnSteps = true;
        lay.LineToLabel = toLabel;
        lay.SliderToLine = toLine;
        double dLabel = toLabel - oldLabel, dLine = toLine - oldLine;
        string sliderClass = cachedTemplates?.Slider?.Class?.Name;
        var line = CommonLine(tab, lay.Objects);
        var ys = new double[lay.Objects.Count];
        var sliders = new List<double>();
        for (int i = 0; i < ys.Length; i++)
        {
            ys[i] = Rt.ToNumber(Host.Get(lay.Objects[i], "y"));
            if (lay.Objects[i].Class?.Name == sliderClass) sliders.Add(ys[i]);
        }
        for (int i = 0; i < ys.Length; i++)
        {
            double d = 0;
            foreach (double s in sliders)
            {
                if (ys[i] > s - LabelToSlider - oldLabel + 0.5) d += dLabel;   // under the slider's line: its label on
                if (ys[i] > s + 0.5) d += dLine;                               // under the slider
            }
            if (lay.Objects[i].Class?.Name == "bg_inven_line" && line != null) PlaceLine(lay.Objects[i], line, ys[i] + d);
            else if (d != 0) Host.Set(lay.Objects[i], "y", ys[i] + d);
            if (ReferenceEquals(lay.Objects[i], lay.Anchor)) lay.AnchorOffset += d;
        }
        if (line != null) lay.Line = line;
        lay.End += sliders.Count * (dLabel + dLine);
    }

    /// <summary>The page's section line at the x most of its lines share: a page's odd lines (the Sound page's
    /// m_splitJobSound at 0, the Graphics page's 0 and 10.65 among its 1.3) are not its row lines. Not counted:
    /// <paramref name="own"/>.</summary>
    AsDisplayObject CommonLine(AsDisplayObject tab, List<AsDisplayObject> own = null)
    {
        // a handful of lines: lists, as a dictionary of this key and value is compiled for this call alone (8 methods)
        var firsts = new List<AsDisplayObject>();
        var xs = new List<double>();
        var counts = new List<int>();
        AsDisplayObject best = null;
        int bestCount = 0;
        for (int i = 0, n = Rt.ToInt32(Host.Get(tab, "numChildren")); i < n; i++)
        {
            if (Host.Invoke(tab, "getChildAt", (double)i) is not AsDisplayObject c || c.Class?.Name != "bg_inven_line"
                || own?.Contains(c) == true) continue;
            double x = Rt.ToNumber(Host.Get(c, "x"));
            int at = 0;
            while (at < xs.Count && xs[at] != x) at++;
            if (at == xs.Count) { xs.Add(x); firsts.Add(c); counts.Add(0); }
            if (++counts[at] > bestCount) { best = firsts[at]; bestCount = counts[at]; }
        }
        return best;
    }

    /// <summary>Where the line above our rows goes on a client tab: its last line when the tab ends with one, else one
    /// row step under its last row (a check box's 34, a slider's <paramref name="sliderToLine"/>).
    /// <paramref name="own"/> are not the client's.</summary>
    double ClientLineY(AsDisplayObject tab, List<AsDisplayObject> own, double sliderToLine, out bool endsWithLine)
    {
        double lastLine = -1, lastTop = -1, lastRowEnd = 0;
        string ddAniClass = cachedTemplates?.DropdownAniClass, sliderClass = cachedTemplates?.Slider?.Class?.Name;
        int n = Rt.ToInt32(Host.Get(tab, "numChildren"));
        for (int i = 0; i < n; i++)
        {
            if (Host.Invoke(tab, "getChildAt", (double)i) is not AsDisplayObject c || own.Contains(c)) continue;
            if (!string.IsNullOrEmpty(ddAniClass) && string.Equals(c.Class?.Name, ddAniClass, StringComparison.Ordinal)) continue;
            if (!Rt.ToBoolean(Host.Get(c, "visible"))) continue;
            double cy = Rt.ToNumber(Host.Get(c, "y"));
            if (double.IsNaN(cy)) continue;
            if (c.Class?.Name == "bg_inven_line") { if (cy > lastLine) lastLine = cy; continue; }
            if (cy > lastTop) lastTop = cy;
            double ch = Rt.ToNumber(Host.Get(c, "height"));
            if (double.IsNaN(ch) || ch <= 0) ch = CheckH;
            double rowEnd = c.Class?.Name == sliderClass ? cy + sliderToLine : cy + ch + (CheckToLine - CheckH);
            if (rowEnd > lastRowEnd) lastRowEnd = rowEnd;
        }
        endsWithLine = lastLine >= 0 && lastLine >= lastTop;
        return endsWithLine ? lastLine : lastRowEnd;
    }

    /// <summary>
    /// Once per client tab with rows of ours, after its configUI (OnTabInit, then the non-KR hides and
    /// alignmentFeatureControl) and handleAddedToStage ran: the Sound tab's line under the instrument row comes back (the
    /// non-KR build hides m_splitJobSound, leaving the character volume with no line above it; it goes at the instrument
    /// row's y + 83 as on the KR build, the rows under it 7 lower); our rows move to sit under the client's last row again
    /// (a hidden row left a gap or pulled them up), our line goes when the client's rows end with one; hidden client rows
    /// move past the end, so alignmentFeatureControl (each add to the stage) never shifts what follows them; the tab's
    /// size and the scroll bar follow.
    /// </summary>
    void AdjustTabAfterConfig(int tabIndex)
    {
        if (Host?.Entity == null || adjustedTabs.Contains(tabIndex) || !ownLayouts.TryGetValue(tabIndex, out var lay)) return;
        if (Host.Invoke(Host.Entity, "getTabComponent", tabIndex) is not AsDisplayObject tab || !TryGetTemplates(out var tpl)) return;
        adjustedTabs.Add(tabIndex);
        RestoreSoundSplitLine(tab);
        FitConfiguredSteps(tab, lay);
        double lineY = ClientLineY(tab, lay.Objects, lay.SliderToLine, out bool endsWithLine);
        double cur = lay.Anchor != null ? Rt.ToNumber(Host.Get(lay.Anchor, "y")) - lay.AnchorOffset : lineY;
        double d = double.IsNaN(cur) ? 0 : lineY - cur;
        if (d != 0)
            for (int i = 0; i < lay.Objects.Count; i++)
                Host.Set(lay.Objects[i], "y", Rt.ToNumber(Host.Get(lay.Objects[i], "y")) + d);
        if (endsWithLine && lay.Separator is { } sep)
        {
            Host.Invoke(tab, "removeChild", sep);
            lay.Objects.Remove(sep);
            lay.Separator = null;
        }
        else if (!endsWithLine && lay.Separator == null && NewMovieControl(tpl.Line.Class.Name) is AsDisplayObject add)
        {
            PlaceLine(add, lay.Line, lineY);
            Host.Invoke(tab, "addChild", add);
            lay.Separator = add;
            lay.Objects.Add(add);
        }
        else if (lay.Separator is { } keep) Host.Set(keep, "y", lineY);
        double endY = lineY + lay.End;
        // hidden client rows past the end (alignmentFeatureControl sorts on y with an unstable sort: a hidden row level
        // with a shown one could shift it on the next add to the stage)
        int n = Rt.ToInt32(Host.Get(tab, "numChildren"));
        for (int i = 0; i < n; i++)
            if (Host.Invoke(tab, "getChildAt", (double)i) is AsDisplayObject c && !lay.Objects.Contains(c)
                && !Rt.ToBoolean(Host.Get(c, "visible")))
                Host.Set(c, "y", endY);
        if (ownChildrenByTab.TryGetValue(tabIndex, out var children)) ParkDropdownLists(lay.Rows, children, endY);
        double curW = Rt.ToNumber(Host.Get(tab, "width"));
        if (double.IsNaN(curW) || curW < tpl.GraphicWidth) curW = tpl.GraphicWidth;
        Host.Invoke(tab, "setSize", curW, endY);
        var sb = Host.Get(Host.Entity, "m_scrollBar");
        if (!Rt.IsNullish(sb)) Host.Set(tab, "scrollBar", sb);
    }

    /// <summary>The Sound tab's m_splitJobSound, hidden by configUI on a non-KR build: shown again at the instrument
    /// row's y + 83 (its KR place), every row at or under it 7 lower (the KR build's step from that line).</summary>
    void RestoreSoundSplitLine(AsDisplayObject tab)
    {
        if (Host.Get(tab, "m_splitJobSound") is not AsDisplayObject split || Rt.ToBoolean(Host.Get(split, "visible"))) return;
        if (Host.Get(tab, "m_playInstrumentStep") is not AsDisplayObject inst || !Rt.ToBoolean(Host.Get(inst, "visible"))) return;
        double splitY = Rt.ToNumber(Host.Get(inst, "y")) + SplitBelowInstrument;
        int n = Rt.ToInt32(Host.Get(tab, "numChildren"));
        for (int i = 0; i < n; i++)
        {
            if (Host.Invoke(tab, "getChildAt", (double)i) is not AsDisplayObject c || ReferenceEquals(c, split)) continue;
            double cy = Rt.ToNumber(Host.Get(c, "y"));
            if (cy >= splitY) Host.Set(c, "y", cy + SplitToNextRow);
        }
        Host.Set(split, "y", splitY);
        Host.Set(split, "visible", true);
    }

    /// <summary>Our rows on a client tab: every object placed (the separator first when we added one), the first row's
    /// object and its offset from the line above our rows, where our rows end below that line, and the slider steps in use
    /// (OwnSteps: measured on the page, not the Sound tab's).</summary>
    sealed class OwnLayout
    {
        public readonly List<AsDisplayObject> Objects = new();
        public AsDisplayObject Separator, Anchor, Line;
        public double AnchorOffset, End, LineToLabel, SliderToLine;
        public bool OwnSteps;
        public OwnRow[] Rows;
    }
    readonly Dictionary<int, OwnLayout> ownLayouts = new();

    /// <summary>Parks each dropdown's m_dropdownAni clip past the rows rather than at y=0, so GameOptionInterface's
    /// post-OnTabInit alignmentFeatureControl() never treats an inactive animation clip as a hidden top control and a
    /// page of ours places its lists as a client tab does. AnimationDropDownMenu.showDropdown() repositions m_dropdownAni
    /// on open.</summary>
    void ParkDropdownLists(IReadOnlyList<OwnRow> rows, Dictionary<string, object> children, double endY)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == OwnRowKind.Choice
                && children.TryGetValue(rows[i].Name, out var ddObj)
                && Host.Get(ddObj, "m_dropdownAni") is AsDisplayObject ddAni)
                Host.Set(ddAni, "y", endY);
        }
    }

    /// <summary>Builds our own tab: a GameOptionTab (the class every page of the dialog has) with the Graphics tab's section
    /// header text, section line, check box, dropdown, slider, text input and button, placed as that tab places them, then
    /// shows it (updateTab), which runs the tab's OnTabInit.</summary>
    void BuildOwnTab(OwnEntry own)
    {
        var e = Host.Entity;
        if (Host.Get(e, "m_tabInstance") is not AsArray tabs || own.Group >= tabs.Items.Count
            || tabs.Items[own.Group] is not AsArray group || group.Items.Count <= own.Slot)
            return;
        if (!TryGetTemplates(out var tpl)) return;
        var tab = NewMovieControl("scaleform.ms2.controls.dialog.GameOption.GameOptionTab");
        if (tab == null) return;
        var children = new Dictionary<string, object>();
        ownChildrenByTab[own.Index] = children;
        ownSliderDirty = false;
        var rows = own.Tab.Rows;
        double y = PopulateOwnRows(tab, children, new List<AsDisplayObject>(), rows, tpl, FirstLineY, excludeButtonsFromApply: true);
        ParkDropdownLists(rows, children, y);
        // Size the dynamic UIComponent tab to its built content height so GameOptionTab.scrollBarEnable()
        // (height > 524) activates m_scrollBar when rows extend below the viewport.
        Host.Invoke(tab, "setSize", tpl.GraphicWidth, y);
        group.Items[own.Slot] = tab;
        own.Built = tab;
        // the movie's updateTab (not public) found no tab for the entry and left the container empty: the tab goes in
        // as updateTab would put it
        if (Rt.ToInt32(Host.Get(Host.Get(e, "m_option"), "selectedIndex")) == own.Group
            && (!own.InList || Rt.ToInt32(Host.Get(Host.Get(e, "m_category"), "selectedIndex")) == own.Slot)
            && Host.Get(e, "m_container") is { } container && Rt.ToInt32(Host.Get(container, "numChildren")) == 0)
            Host.Invoke(container, "addChild", tab);
    }

    // ---- row and section resets, the search bar (ours, not the client's) --------------------------------------------

    const double SearchBarH = 26, SearchGap = 6, SearchButtonInset = 2, DimmedAlpha = 0.35;
    const uint DeleteKey = 46, EnterKey = 13;
    const string SearchInputName = "m_optionSearch", SearchHitsName = "m_optionSearchHits",
        SearchButtonName = "m_optionSearchGo";
    /// <summary>The search field's placeholder: the client's common search field text, as the inventory's
    /// search field shows it.</summary>
    internal const string SearchPlaceholderKey = "$s_common_input_search_default";

    /// <summary>The y that centres a box of height <paramref name="h"/> on a control at <paramref name="y"/> of height
    /// <paramref name="height"/> (never above it).</summary>
    internal static double CentredOn(double y, double height, double h) => y + Math.Max(0, (height - h) / 2);

    Func<object[], object> rowResetClick, rowResetKey, searchChanged, searchKey, searchPicked, searchFrame, searchFocus, searchGo;
    AsObject searchInput, searchHits;
    readonly List<OptionSearchHit> searchResults = new();
    /// <summary>How many of the current search hits are the client tabs' own rows (the options check reads it).</summary>
    public int SearchClientHitCount
    {
        get { int n = 0; foreach (var h in searchResults) if (h.Client) n++; return n; }
    }
    string searchQuery = "";
    bool suppressSearchEvent;
    /// <summary>The client rows are read again at the next search: a tab was shown since (it fills its dropdowns, the client
    /// shows and hides rows) or the player came back to the field. Typing on reads no movie again.</summary>
    bool clientRowsStale = true;
    /// <summary>How often the client tabs were read into rows (tests).</summary>
    internal int ClientRowReads { get; private set; }
    int pendingJumpTab;
    string pendingJumpControl;

    static string HeaderName(int row) => "m_ownHeader" + row;

    /// <summary>Right-click (the pad cursor's second button too) or Delete on a port-added row's control puts that row back
    /// to its default as a pending change (<see cref="OptionPage.ResetOwnRow"/>).</summary>
    void HookRowReset(AsObject control)
    {
        rowResetClick ??= OnRowResetClick;
        rowResetKey ??= OnRowResetKey;
        Host.Invoke(control, "addEventListener", "rightClick", rowResetClick, false, 0, false);
        Host.Invoke(control, "addEventListener", "keyDown", rowResetKey, false, 0, false);
    }

    object OnRowResetClick(object[] args)
    {
        ResetRowOf(args);
        return null;
    }

    object OnRowResetKey(object[] args)
    {
        if (args is { Length: > 0 } && !Rt.IsNullish(args[0]) && (uint)Rt.ToNumber(Host.Get(args[0], "keyCode")) == DeleteKey)
            ResetRowOf(args);
        return null;
    }

    void ResetRowOf(object[] args)
    {
        if (Dialog == null || args is not { Length: > 0 } || Rt.IsNullish(args[0])) return;
        var target = Host.Get(args[0], "currentTarget");
        if (Rt.IsNullish(target) || !Rt.ToBoolean(Host.Get(target, "enabled"))) return;
        if (clientResetNames.TryGetValue(target, out var clientNames))
        {
            Host.RT.Guard("options client row reset", () => Dialog.Call("OnClientRowReset", clientNames));
            return;
        }
        string name = Rt.ToString(Host.Get(target, "name"));
        Host.RT.Guard("options row reset", () => Dialog.Call("OnOwnRowReset", name));
        ownSliderDirty = true;   // the page re-reads what depends on the row (Update -> TakeOwnSliderChanged)
    }

    /// <summary>The search bar between the dialog's Defaults (m_init) and Apply buttons: a text input, and a dropdown that lists the
    /// port-added rows matching it on every page ("Page: Label"); picking one opens that page and scrolls to the row.
    /// Enter in the input jumps to the first. Rows of the open page that do not match are dimmed.</summary>
    void EnsureSearchBar()
    {
        if (Host?.Entity == null || Dialog == null || searchInput != null) return;
        var e = Host.Entity;
        if (Host.Invoke(e, "getChildByName", SearchInputName) is AsObject built)
        {
            // the same movie again (AddOwnTab saw a page twice): the bar and its listeners are still there
            searchInput = built;
            searchHits = Host.Invoke(e, "getChildByName", SearchHitsName) as AsObject;
            searchQuery = (Rt.ToString(Host.Get(built, "text")) ?? "").Trim();
            BuildClientRows();
            FillSearchHits();
            return;
        }
        BuildClientRows();   // the client rows' resets work without a search
        var reset = Host.Child("m_init");
        var apply = Host.Child("m_apply");
        if (reset == null || apply == null || !TryGetTemplates(out var tpl) || tpl.Dropdown == null) return;
        double left = Rt.ToNumber(Host.Get(reset, "x")) + Rt.ToNumber(Host.Get(reset, "width")) + 10;
        double right = Rt.ToNumber(Host.Get(apply, "x")) - 10;
        double applyY = Rt.ToNumber(Host.Get(apply, "y")), applyH = Rt.ToNumber(Host.Get(apply, "height"));
        if (double.IsNaN(left) || double.IsNaN(right) || right - left < 150) return;
        // two boxes of one drawn size: the dropdown takes the template's scale, so its drawn size (width / height read
        // after validateNow, scale included) sizes the input; both are centred on Apply
        double boxW = Math.Floor((right - left - SearchGap) * 0.5);
        double y = CentredOn(applyY, applyH, SearchBarH);

        if (NewMovieControl("gameoption_input") is not { } input) return;
        Host.Set(input, "name", SearchInputName);
        Host.Set(input, "x", left);
        Host.Set(input, "y", y);
        Host.Set(input, "width", boxW);
        Host.Set(input, "height", SearchBarH);
        Host.Invoke(e, "addChild", input);
        Host.Invoke(input, "validateNow");
        // the client's search field text: left-aligned, the common search placeholder (the inventory's)
        Host.Invoke(input, "setTextAlign", "left");
        Host.Set(input, "defaultText", SearchPlaceholderKey);
        Host.Invoke(input, "validateNow");
        Host.Invoke(input, "addEventListener", "change", searchChanged ??= OnSearchChanged, false, 0, false);
        Host.Invoke(input, "addEventListener", "keyDown", searchKey ??= OnSearchKey, false, 0, false);
        Host.Invoke(input, "addEventListener", "focusIn", searchFocus ??= _ => { clientRowsStale = true; return null; }, false, 0, false);
        searchInput = input;

        if (NewMovieControl(tpl.Dropdown.Class.Name) is { } dd)
        {
            Host.Set(dd, "name", SearchHitsName);
            Host.Set(dd, "x", right - boxW);
            Host.Set(dd, "y", y);
            Host.Set(dd, "scaleX", Rt.ToNumber(Host.Get(tpl.Dropdown, "scaleX")));
            Host.Set(dd, "scaleY", Rt.ToNumber(Host.Get(tpl.Dropdown, "scaleY")));
            Host.Set(dd, "autoSize", "none");
            for (int p = 0; p < DropdownTemplateProps.Length; p++)
            {
                var val = Host.Get(tpl.Dropdown, DropdownTemplateProps[p]);
                if (!Rt.IsNullish(val)) Host.Set(dd, DropdownTemplateProps[p], val);
            }
            if (Host.Get(tpl.Dropdown, "m_dropdownAni") is AsObject ani && !string.IsNullOrEmpty(ani.Class?.Name))
                Host.Set(dd, "dropdownAni", ani.Class.Name);
            Host.Set(dd, "menuMargin", 1);
            Host.Set(dd, "width", boxW);
            Host.Set(dd, "menuWidth", Math.Max(boxW, 320));
            Host.Set(dd, "enabled", true);
            Host.Set(dd, "visible", true);
            var dpTpl = Host.Get(tpl.Dropdown, "dataProvider") as AsObject;
            if (NewMovieControl(dpTpl?.Class.Name ?? "scaleform.clik.data.DataProvider") is { } dp) Host.Set(dd, "dataProvider", dp);
            Host.Invoke(e, "addChild", dd);
            Host.Invoke(dd, "validateNow");
            // width / height read back are the drawn size (scale included): the input takes them, both centred on Apply
            double ddW = Rt.ToNumber(Host.Get(dd, "width")), ddH = Rt.ToNumber(Host.Get(dd, "height"));
            if (ddH > 0 && ddW > 0)
            {
                y = CentredOn(applyY, applyH, ddH);
                Host.Set(dd, "y", y);
                Host.Set(input, "y", y);
                Host.Set(input, "width", ddW);
                Host.Set(input, "height", ddH);
                Host.Invoke(input, "validateNow");
                AddSearchButton(e, input, left + ddW, y, ddH);
            }
            Host.Set(dd, "menuDirection", DropdownMenuDirection(y)); // the bottom bar: opens up
            Host.Invoke(dd, "addEventListener", "change", searchPicked ??= OnSearchPicked, false, 0, false);
            HookDropdownRaise(dd, own: false);
            searchHits = dd;
            FillSearchHits();
        }
    }

    /// <summary>The search field's button, inside its right end as the inventory's search field has it: the options movie's
    /// own small button (the movie has no search symbol) with a magnifier drawn in its label's colour. A click opens the
    /// first hit, as Enter does.</summary>
    void AddSearchButton(AsObject dialog, AsObject input, double right, double y, double size)
    {
        if (NewMovieControl("gameoption_btn_input") is not { } go) return;
        Host.Set(go, "name", SearchButtonName);
        double field = Rt.ToNumber(Host.Get(input, "width"));
        size -= 2 * SearchButtonInset;   // inside the field's border, as the dropdown's arrow button
        double width = Math.Round(size * 0.77);   // narrower than high: the prompt fits beside it
        Host.Set(go, "x", right - SearchButtonInset - width);
        Host.Set(go, "y", y + SearchButtonInset);
        Host.Set(go, "width", width);
        Host.Set(go, "height", size);
        Host.Set(go, "focusable", false);
        Host.Set(go, "label", "");
        Host.Set(go, "tooltipData", Host.Obj(
            ("className", "export_common_tooltip_tooltipText"), ("id", OptionText.Text("Go to the first match")), ("align", "topLeft"), ("onDelay", 300.0), ("offDelay", 5000.0)));
        Host.Invoke(dialog, "addChild", go);
        Host.Invoke(go, "validateNow");
        Host.Invoke(go, "addEventListener", "click", searchGo ??= OnSearchGo, false, 0, false);
        double sx = Rt.ToNumber(Host.Get(go, "scaleX")), sy = Rt.ToNumber(Host.Get(go, "scaleY"));
        if (sx > 0 && sy > 0 && NewMovieControl("flash.display.Shape") is { } glass && Host.Get(glass, "graphics") is AsObject g)
        {
            // drawn in screen units: the button's own scale is taken out again
            Host.Set(glass, "scaleX", 1 / sx);
            Host.Set(glass, "scaleY", 1 / sy);
            var color = Host.Get(Host.Get(go, "textField"), "textColor");
            Host.Invoke(g, "lineStyle", 2.0, Rt.IsNullish(color) ? 0xffffff : Rt.ToNumber(color), 1.0);
            double left = (width - size) / 2;
            Host.Invoke(g, "drawCircle", left + size * 0.44, size * 0.44, size * 0.18);
            Host.Invoke(g, "moveTo", left + size * 0.57, size * 0.57);
            Host.Invoke(g, "lineTo", left + size * 0.73, size * 0.73);
            Host.Invoke(go, "addChild", glass);
        }
        // the typed text ends at the button, not under it (a text field's width is set in its own pixels, its scale not counted)
        if (Host.Get(input, "textField") is AsTextField text && Rt.ToNumber(Host.Get(input, "scaleX")) is > 0 and var scale
            && Rt.ToNumber(Host.Get(text, "scaleX")) is > 0 and var own)
            Host.Set(text, "width", Math.Max(0, ((field - width - SearchButtonInset) / scale - Rt.ToNumber(Host.Get(text, "x"))) / own));
    }

    void ForgetSearch()
    {
        clientRowsStale = true;
        clientRows.Clear();
        clientRowData.Clear();
        clientResetNames.Clear();
        hookedClientControls.Clear();
        dimmedClient.Clear();
        searchInput = null;
        searchHits = null;
        searchResults.Clear();
        searchQuery = "";
        pendingJumpTab = 0;
        pendingJumpControl = null;
    }

    object OnSearchChanged(object[] _)
    {
        if (suppressSearchEvent || searchInput == null) return null;
        Host.RT.Guard("options search", () =>
        {
            if (searchQuery.Length == 0) clientRowsStale = true;   // a new search
            searchQuery = (Rt.ToString(Host.Get(searchInput, "text")) ?? "").Trim();
            FillSearchHits();
            DimSearchRows(Dialog?.Tab ?? 0);
        });
        return null;
    }

    object OnSearchKey(object[] args)
    {
        if (args is { Length: > 0 } && !Rt.IsNullish(args[0]) && (uint)Rt.ToNumber(Host.Get(args[0], "keyCode")) == EnterKey
            && searchResults.Count > 0)
            JumpToFirstHit();
        return null;
    }

    object OnSearchGo(object[] _)
    {
        if (searchResults.Count > 0) JumpToFirstHit();
        return null;
    }

    void JumpToFirstHit() => Host.RT.Guard("options search jump", () => JumpTo(searchResults[0]));

    object OnSearchPicked(object[] _)
    {
        if (suppressSearchEvent || searchHits == null) return null;
        int idx = Rt.ToInt32(Host.Get(searchHits, "selectedIndex"));
        if (idx <= 0 || idx > searchResults.Count) return null;
        var hit = searchResults[idx - 1];
        Host.RT.Guard("options search pick", () =>
        {
            SetSearchIndex(0);
            JumpTo(hit);
        });
        return null;
    }

    void SetSearchIndex(int index)
    {
        suppressSearchEvent = true;
        try { Host.Set(searchHits, "selectedIndex", index); }
        finally { suppressSearchEvent = false; }
    }

    /// <summary>The hit list: a count line, then "Page: Label" for each row found on a page the page list can open.</summary>
    void FillSearchHits()
    {
        searchResults.Clear();
        if (searchHits == null || Dialog == null) return;
        if (searchQuery.Length > 0)
        {
            if (clientRowsStale) BuildClientRows();
            var found = OptionSearch.Find(Dialog, searchQuery, clientRowData);
            for (int i = 0; i < found.Count; i++)
                if (TabReachable(found[i].TabIndex)) searchResults.Add(found[i]);
        }
        var dp = Host.Get(searchHits, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        Host.Invoke(dp, "cleanUp");
        string head = searchQuery.Length == 0 ? OptionText.Text("Search results")
            : searchResults.Count == 0 ? OptionText.Text("No matches")
            : OptionText.Chinese ? $"共 {searchResults.Count} 项"
            : searchResults.Count == 1 ? "1 match" : searchResults.Count + " matches";
        Host.Invoke(dp, "push", new Dictionary<string, object> { ["label"] = head, ["index"] = 0 });
        for (int i = 0; i < searchResults.Count; i++)
            Host.Invoke(dp, "push", new Dictionary<string, object>
            {
                ["label"] = searchResults[i].Page + ": " + searchResults[i].Label, ["index"] = i + 1,
            });
        Host.Set(searchHits, "menuRowCount", (uint)Math.Clamp(searchResults.Count + 1, 1, 10));
        if (searchResults.Count + 1 > 10) Host.Set(searchHits, "scrollBar", "export_scroll");
        Host.Invoke(searchHits, "invalidate");
        Host.Invoke(searchHits, "validateNow");
        SetSearchIndex(0);
    }

    /// <summary>Dims the rows of tab <paramref name="tabIndex"/> that do not match the search: the client's rows
    /// (<see cref="DimClientRows"/>) and the port-added ones (a header with them when none of its section's rows match); an
    /// empty search shows them all.</summary>
    void DimSearchRows(int tabIndex)
    {
        if (Host?.Entity == null || Dialog == null || tabIndex <= 0) return;
        DimClientRows(tabIndex);
        if (!ownChildrenByTab.TryGetValue(tabIndex, out var children) || Dialog.GetPageByIndex(tabIndex)?.Extras is not { } extras) return;
        var rows = extras.Rows;
        bool all = searchQuery.Length == 0;
        int headerRow = -1;
        bool sectionHit = false;
        string section = "";
        for (int r = 0; r <= rows.Count; r++)
        {
            if (r == rows.Count || rows[r].Kind == OwnRowKind.Header)
            {
                if (headerRow >= 0 && children.TryGetValue(HeaderName(headerRow), out var h)) Host.Set(h, "alpha", sectionHit ? 1.0 : DimmedAlpha);
                if (r == rows.Count) break;
                headerRow = r;
                section = rows[r].Text ?? "";
                sectionHit = all;
                continue;
            }
            var row = rows[r];
            if (!OwnOptionSlice.IsValueRow(row.Kind) && row.Kind != OwnRowKind.Button) continue;
            string note = r + 1 < rows.Count && rows[r + 1].Kind == OwnRowKind.Note ? rows[r + 1].Text : null;
            bool hit = all || OptionSearch.RowMatches(searchQuery, rows, r, section);
            sectionHit |= hit;
            double alpha = hit ? 1.0 : DimmedAlpha;
            SetAlpha(children, row.Name, alpha);
            SetAlpha(children, ExperimentalOptionPage.LabelName(row.Name), alpha);
            SetAlpha(children, TipAreaName(row.Name), alpha);
            if (!string.IsNullOrEmpty(row.SecondaryName)) SetAlpha(children, row.SecondaryName, alpha);
            if (note != null) SetAlpha(children, rows[r + 1].Name, alpha);
        }
    }

    void SetAlpha(Dictionary<string, object> children, string name, double alpha)
    {
        if (name != null && children.TryGetValue(name, out var o)) Host.Set(o, "alpha", alpha);
    }

    // ---- the client tabs' own rows in the search, their per-row reset ------------------------------------------------

    /// <summary>A client row as the tab movie draws it: its search data, the objects drawing it (its heading and its
    /// controls), the control the jump focuses and its y in the tab.</summary>
    sealed class ClientRowView
    {
        public ClientOptionRow Row;
        public object Focus;
        public double Y;
        public readonly List<object> Drawn = new();
    }

    enum ClientItemKind { Heading, Separator, Check, Radio, Button, Unlabelled }

    // a class: a list of a struct of our own has no precompiled code, its sort alone is some twenty methods to compile in the window's first frame
    sealed class ClientItem
    {
        public ClientItemKind Kind;
        public object Obj;
        public string Name, Text;
        public double Y;
        public int Block, Heading;
    }

    readonly List<ClientRowView> clientRows = new();
    readonly List<ClientOptionRow> clientRowData = new();
    readonly Dictionary<object, string[]> clientResetNames = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<object> hookedClientControls = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<object> dimmedClient = new(ReferenceEqualityComparer.Instance);
    readonly List<ClientItem> clientItems = new();
    readonly Dictionary<object, double> clientAlpha = new(ReferenceEqualityComparer.Instance);

    /// <summary>Reads the client tabs (every group of m_tabInstance but our own pages) into rows for the search: a check box,
    /// a radio button or a button is a row under its label; a slider, dropdown, text input or a check box without a label
    /// belongs to the heading text above it in its block (blocks are split by the separator lines), and so does a radio
    /// group. The rows' controls also get the per-row reset (right-click or Delete) when the page's reset writes them
    /// (<see cref="OptionPage.ResetClientRow"/>); buttons only jump.</summary>
    void BuildClientRows()
    {
        clientRowsStale = false;
        ClientRowReads++;
        clientRows.Clear();
        clientRowData.Clear();
        clientResetNames.Clear();
        if (Host?.Entity == null || Dialog == null || Host.Get(Host.Entity, "m_tabInstance") is not AsArray tabs) return;
        int start = 1;
        for (int g = 0; g < tabs.Items.Count; g++)
        {
            var group = tabs.Items[g] as AsArray;
            int n = group?.Items.Count ?? 0;
            for (int t = 0; t < n; t++)
            {
                int tabIndex = start + t;
                if (OwnEntryAt(tabIndex) != null || Dialog.GetPageByIndex(tabIndex) is not { } page || page is OwnOptionPage) continue;
                if (group.Items[t] is not AsObject tab) continue;
                ownChildrenByTab.TryGetValue(tabIndex, out var own);
                clientItems.Clear();
                CollectClientItems(tab, "", 0, own);
                if (clientItems.Count > 0) AddClientRows(tabIndex, ClientPageName(page, g, t));
            }
            start += n;
        }
        clientItems.Clear();
    }

    void CollectClientItems(AsObject parent, string prefix, double y0, Dictionary<string, object> own)
    {
        int count = Rt.ToInt32(Host.Get(parent, "numChildren"));
        for (int i = 0; i < count; i++)
        {
            if (Host.Invoke(parent, "getChildAt", (double)i) is not AsObject c || !Rt.ToBoolean(Host.Get(c, "visible"))) continue;
            if (own != null && IsOwnChild(own, c)) continue;
            string name = Rt.ToString(Host.Get(c, "name")) ?? "";
            double y = y0 + Rt.ToNumber(Host.Get(c, "y"));
            if (double.IsNaN(y)) continue;
            var item = new ClientItem { Obj = c, Name = name.Length > 0 ? prefix + name : "", Y = y, Heading = -1 };
            if (c is AsTextField)
            {
                if (name == "textField") continue;
                item.Kind = ClientItemKind.Heading;
                item.Text = ClientText(Str(Host.Get(c, "text")));
                if (item.Text.Length == 0) continue;
                clientItems.Add(item);
                continue;
            }
            string cls = c.Class?.Name ?? "";
            if (Has(cls, "line")) { item.Kind = ClientItemKind.Separator; clientItems.Add(item); continue; }
            if (name.Length == 0 || Has(cls, "scrolling")) continue;
            if (Has(cls, "radio") || Has(cls, "checkbox") || Has(cls, "btn") || Has(cls, "button"))
            {
                item.Text = ClientText(Str(Host.Get(c, "label")));
                item.Kind = Has(cls, "radio") ? ClientItemKind.Radio
                    : Has(cls, "checkbox") ? (item.Text.Length > 0 ? ClientItemKind.Check : ClientItemKind.Unlabelled)
                    : ClientItemKind.Button;
                if (item.Kind == ClientItemKind.Button && item.Text.Length == 0) continue;
                clientItems.Add(item);
                continue;
            }
            if (Has(cls, "slider") || Has(cls, "dropdown") || Has(cls, "input"))
            {
                item.Kind = ClientItemKind.Unlabelled;
                if (Has(cls, "dropdown")) item.Text = DropdownItems(c);
                clientItems.Add(item);
                continue;
            }
            if (c is AsContainer) CollectClientItems(c, item.Name + ".", y, own);   // a clip of controls ("clip.child")
        }
    }

    /// <summary>A movie value as text; null and undefined are no text (not "null").</summary>
    static string Str(object value) => Rt.IsNullish(value) ? null : Rt.ToString(value);

    static bool Has(string cls, string part) => cls.Contains(part, StringComparison.OrdinalIgnoreCase);

    static bool IsOwnChild(Dictionary<string, object> own, object c)
    {
        foreach (var v in own.Values) if (ReferenceEquals(v, c)) return true;
        return false;
    }

    /// <summary>The items of a client dropdown as it lists them (filled once its tab has been shown), for the search.</summary>
    string DropdownItems(AsObject dropdown)
    {
        var dp = Host.Get(dropdown, "dataProvider");
        if (Rt.IsNullish(dp)) return null;
        int n = Rt.ToInt32(Host.Get(dp, "length"));
        if (n <= 0) return null;
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < n; k++)
        {
            string label = Str(Host.Get(Host.Invoke(dp, "requestItemAt", (double)k), "label"));
            if (string.IsNullOrEmpty(label) || label[0] == '#') continue;   // the resolution rows' own format
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(ClientText(label));
        }
        return sb.ToString();
    }

    /// <summary>A movie text as the player reads it: a string key translated (the tab movies hold their keys until
    /// shown), markup and repeated spaces removed.</summary>
    string ClientText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (text[0] == '$') text = Host.Player?.Translate?.Invoke(text) ?? text;
        var sb = new System.Text.StringBuilder(text.Length);
        bool tag = false, space = false;
        foreach (char ch in text)
        {
            if (ch == '<') { tag = true; continue; }
            if (tag) { if (ch == '>') tag = false; continue; }
            if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (space) sb.Append(' ');
            space = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>The page list name of client tab <paramref name="category"/> of group <paramref name="group"/>: the name the
    /// port-added rows of that page show (<see cref="OptionSearch.PageName"/>), else its category (m_categoryDict), else the
    /// group's page list entry.</summary>
    string ClientPageName(OptionPage page, int group, int category)
    {
        string known = OptionSearch.PageName(page);
        if (!string.IsNullOrEmpty(known)) return known;
        var e = Host.Entity;
        object entry = Host.Get(e, "m_categoryDict") is AsArray cats && group < cats.Items.Count ? cats.Items[group] : null;
        string label = null;
        if (entry is AsArray list)
        {
            if (list.Items.Count > 1 && category < list.Items.Count && list.Items[category] is AsObject c)
                label = Str(Host.Get(c, "label"));
        }
        if (string.IsNullOrEmpty(label))
        {
            var provider = Host.Get(Host.Get(e, "m_option"), "dataProvider");
            if (!Rt.IsNullish(provider) && group < Rt.ToInt32(Host.Get(provider, "length")))
                label = Str(Host.Get(Host.Invoke(provider, "requestItemAt", (double)group), "label"));
        }
        return ClientText(label);
    }

    void AddClientRows(int tabIndex, string page)
    {
        clientItems.Sort((a, b) => a.Y.CompareTo(b.Y));
        int block = 0;
        for (int i = 0; i < clientItems.Count; i++)
        {
            var it = clientItems[i];
            if (it.Kind == ClientItemKind.Separator) block++;
            it.Block = block;
            clientItems[i] = it;
        }
        // a control's heading: the lowest heading of its block at most 10 px below its top (a dropdown sits a little above
        // the text naming it)
        for (int i = 0; i < clientItems.Count; i++)
        {
            var it = clientItems[i];
            if (it.Kind is ClientItemKind.Heading or ClientItemKind.Separator) continue;
            int best = -1;
            for (int h = 0; h < clientItems.Count; h++)
            {
                var hd = clientItems[h];
                if (hd.Kind != ClientItemKind.Heading || hd.Block != it.Block || hd.Y > it.Y + 10) continue;
                if (best < 0 || hd.Y >= clientItems[best].Y) best = h;
            }
            it.Heading = best;
            clientItems[i] = it;
        }
        for (int i = 0; i < clientItems.Count; i++)
        {
            var it = clientItems[i];
            switch (it.Kind)
            {
                case ClientItemKind.Check or ClientItemKind.Radio or ClientItemKind.Button:
                {
                    string section = it.Heading >= 0 ? clientItems[it.Heading].Text : "";
                    var view = AddClientRow(tabIndex, page, section, it.Text, null, new[] { it.Name }, it.Obj, it.Y);
                    if (it.Heading >= 0) view.Drawn.Add(clientItems[it.Heading].Obj);
                    view.Drawn.Add(it.Obj);
                    if (it.Kind == ClientItemKind.Check) SetClientReset(it.Obj, new[] { it.Name });
                    else if (it.Kind == ClientItemKind.Radio) SetClientReset(it.Obj, RadioGroup(it.Heading, it.Block));
                    break;
                }
                case ClientItemKind.Heading:
                {
                    var names = new List<string>();
                    string note = null;
                    object focus = null;
                    for (int k = 0; k < clientItems.Count; k++)
                        if (clientItems[k].Heading == i && clientItems[k].Kind == ClientItemKind.Unlabelled)
                        {
                            names.Add(clientItems[k].Name);
                            focus ??= clientItems[k].Obj;
                            if (!string.IsNullOrEmpty(clientItems[k].Text)) note = note == null ? clientItems[k].Text : note + " " + clientItems[k].Text;
                        }
                    bool radios = false;
                    if (names.Count == 0)
                    {
                        var group = RadioGroup(i, it.Block);
                        names.AddRange(group);
                        radios = group.Length > 0;
                        for (int k = 0; k < clientItems.Count && focus == null; k++)
                            if (clientItems[k].Heading == i && clientItems[k].Kind == ClientItemKind.Radio) focus = clientItems[k].Obj;
                    }
                    if (names.Count == 0) break;
                    var arr = names.ToArray();
                    var view = AddClientRow(tabIndex, page, "", it.Text, note, arr, focus, it.Y);
                    view.Drawn.Add(it.Obj);
                    for (int k = 0; k < clientItems.Count; k++)
                        if (clientItems[k].Heading == i && clientItems[k].Kind is ClientItemKind.Unlabelled or ClientItemKind.Radio)
                        {
                            view.Drawn.Add(clientItems[k].Obj);
                            if (!radios) SetClientReset(clientItems[k].Obj, arr);
                        }
                    break;
                }
            }
        }
    }

    /// <summary>The radio buttons sharing heading <paramref name="heading"/> in block <paramref name="block"/>: one setting,
    /// reset together.</summary>
    string[] RadioGroup(int heading, int block)
    {
        int n = 0;
        for (int k = 0; k < clientItems.Count; k++)
            if (clientItems[k].Kind == ClientItemKind.Radio && clientItems[k].Block == block && clientItems[k].Heading == heading) n++;
        var names = new string[n];
        n = 0;
        for (int k = 0; k < clientItems.Count; k++)
            if (clientItems[k].Kind == ClientItemKind.Radio && clientItems[k].Block == block && clientItems[k].Heading == heading)
                names[n++] = clientItems[k].Name;
        return names;
    }

    ClientRowView AddClientRow(int tabIndex, string page, string section, string label, string note, string[] controls,
        object focus, double y)
    {
        var row = new ClientOptionRow(tabIndex, page, section, label, note, controls);
        var view = new ClientRowView { Row = row, Focus = focus, Y = y };
        clientRows.Add(view);
        clientRowData.Add(row);
        return view;
    }

    void SetClientReset(object control, string[] names)
    {
        if (control is not AsObject c || names.Length == 0) return;
        clientResetNames[c] = names;
        if (hookedClientControls.Add(c)) HookRowReset(c);
    }

    /// <summary>Dims the client rows of tab <paramref name="tabIndex"/> that do not match the search (an object drawing
    /// rows that match stays lit); an empty search lights again what it dimmed.</summary>
    void DimClientRows(int tabIndex)
    {
        if (searchQuery.Length == 0)
        {
            foreach (var o in dimmedClient) Host.Set(o, "alpha", 1.0);
            dimmedClient.Clear();
            return;
        }
        clientAlpha.Clear();
        for (int i = 0; i < clientRows.Count; i++)
        {
            var v = clientRows[i];
            if (v.Row.TabIndex != tabIndex) continue;
            bool hit = OptionSearch.Matches(searchQuery, v.Row.Label, v.Row.Note, v.Row.Section);
            double alpha = hit ? 1.0 : DimmedAlpha;
            for (int k = 0; k < v.Drawn.Count; k++)
                if (!clientAlpha.TryGetValue(v.Drawn[k], out var a) || a < alpha) clientAlpha[v.Drawn[k]] = alpha;
        }
        foreach (var (o, a) in clientAlpha)
        {
            Host.Set(o, "alpha", a);
            if (a < 1) dimmedClient.Add(o);
        }
        clientAlpha.Clear();
    }

    /// <summary>The page list button (group) and category of movie tab <paramref name="tabIndex"/>: the movie counts every
    /// tab of every group of m_tabInstance from 1.</summary>
    bool MovieNav(int tabIndex, out int group, out int category)
    {
        group = category = -1;
        if (tabIndex < 1 || Host?.Entity == null || Host.Get(Host.Entity, "m_tabInstance") is not AsArray tabs) return false;
        int start = 1;
        for (int g = 0; g < tabs.Items.Count; g++)
        {
            int n = (tabs.Items[g] as AsArray)?.Items.Count ?? 0;   // an own entry holds its one slot (null until built)
            if (tabIndex < start + n) { group = g; category = tabIndex - start; return true; }
            start += n;
        }
        return false;
    }

    /// <summary>Whether the page list can open tab <paramref name="tabIndex"/>: its button exists and is enabled.</summary>
    bool TabReachable(int tabIndex)
    {
        if (tabIndex == Dialog?.Tab) return true;
        if (!MovieNav(tabIndex, out int group, out _)) return false;
        var option = Host.Get(Host.Entity, "m_option");
        int buttons = Rt.ToInt32(Host.Get(Host.Get(option, "dataProvider"), "length"));
        if (group >= buttons) return false;
        var b = Host.Invoke(option, "getButtonAt", group);
        return !Rt.IsNullish(b) && Rt.ToBoolean(Host.Get(b, "enabled"));
    }

    /// <summary>Opens the hit's page as a click on its page list entry and category does (onOption / onCategory), then
    /// scrolls its row into view and gives it the focus; the scroll runs again on the next frame, once the new tab has
    /// sized its scroll bar.</summary>
    void JumpTo(OptionSearchHit hit)
    {
        if (Host?.Entity == null || Dialog == null) return;
        var e = Host.Entity;
        if (hit.TabIndex != Dialog.Tab)
        {
            if (!MovieNav(hit.TabIndex, out int group, out int category)) return;
            OpenMovieTab(group, category);
        }
        ScrollToRow(hit.TabIndex, hit.Control);
        if (pendingJumpControl == null)
            Host.Invoke(e, "addEventListener", "enterFrame", searchFrame ??= OnSearchFrame, false, 0, false);
        pendingJumpTab = hit.TabIndex;
        pendingJumpControl = hit.Control;
    }

    object OnSearchFrame(object[] _)
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "removeEventListener", "enterFrame", searchFrame, false);
        string control = pendingJumpControl;
        int tab = pendingJumpTab;
        pendingJumpControl = null;
        pendingJumpTab = 0;
        if (control != null && tab == Dialog?.Tab) Host.RT.Guard("options search scroll", () => ScrollToRow(tab, control));
        return null;
    }

    /// <summary>Scrolls the open tab so the row of <paramref name="control"/> sits near the top of the 524 px view (the
    /// scroll position runs 0 to its maximum over the tab's height past the view), and focuses the control.</summary>
    void ScrollToRow(int tabIndex, string control)
    {
        if (tabIndex != Dialog?.Tab) return;
        object ctrl = null;
        double rowY = double.NaN;
        if (ownChildrenByTab.TryGetValue(tabIndex, out var children) && children.TryGetValue(control, out var own))
        {
            ctrl = own;
            rowY = Rt.ToNumber(Host.Get(own, "y"));
        }
        else
            for (int i = 0; i < clientRows.Count; i++)
                if (clientRows[i].Row.TabIndex == tabIndex && clientRows[i].Row.Controls[0] == control)
                {
                    ctrl = clientRows[i].Focus;
                    rowY = clientRows[i].Y;
                    break;
                }
        if (ctrl == null) return;
        var e = Host.Entity;
        double tabH = Rt.ToNumber(Host.Get(Host.Invoke(e, "getTabComponent", tabIndex), "height"));
        var sb = Host.Get(e, "m_scrollBar");
        if (!Rt.IsNullish(sb) && tabH > 524 && !double.IsNaN(rowY))
        {
            double max = Rt.ToNumber(Host.Get(sb, "maxPosition"));
            if (double.IsNaN(max) || max <= 0)
            {
                Host.Set(sb, "position", 10000.0);
                max = Rt.ToNumber(Host.Get(sb, "position"));
            }
            if (max > 0) Host.Set(sb, "position", max * Math.Clamp((rowY - 70) / (tabH - 524), 0, 1));
        }
        var stage = Host.Get(e, "stage");
        if (!Rt.IsNullish(stage) && Rt.ToBoolean(Host.Get(ctrl, "focusable"))) Host.Set(stage, "focus", ctrl);
    }

    // ---- the root's calls ------------------------------------------------------------------------------------------

    public void Invoke(string method, object[] args)
    {
        if (Form != null) { Form.Invoke(method, args); return; }
        if (Host?.Entity == null) return;
        Host.Invoke(method, args);
        if (string.Equals(method, "initData", StringComparison.Ordinal)) EnhanceCameraTab();
    }

    public string InvokeString(string method) => Form != null ? Form.InvokeString(method) :
        Host?.Entity == null ? "" : Rt.ToString(Host.Invoke(method));

    /// <summary>SetApplyEnabled @0x141943820: GetChild&lt;ASButton&gt;("m_apply")->SetEnabled.</summary>
    public void SetApplyEnabled(bool enabled)
    {
        if (Form != null) { Form.SetApplyEnabled(enabled); return; }
        if (Host?.Child("m_apply") is { } b) Host.Set(b, "enabled", enabled);
    }

    // ---- IOptionTab: the current page's controls ---------------------------------------------------------------------

    /// <summary>"getTabChild"(name, -1): the control on the current page (CommonFinder.traverseByName on m_container). A
    /// child of a clip is "clip.child" (ASDisplayObject's child getter on the clip found). Controls built by
    /// <see cref="BuildOwnTab"/> or <see cref="EnsureTabExtras"/> are returned directly from cache without invoking AVM2.</summary>
    object Child(string name)
    {
        if (Host?.Entity == null) return null;
        int curTab = initMovieTab > 0 ? initMovieTab : (Dialog?.Tab ?? 0);
        if (curTab > 0 && ownChildrenByTab.TryGetValue(curTab, out var map) && map.TryGetValue(name, out var ownChild))
            return ownChild;
        int dot = name.IndexOf('.');
        if (dot < 0)
        {
            var single = Host.Invoke(Host.Entity, "getTabChild", name, -1);
            return Rt.IsNullish(single) ? null : single;
        }
        var o = Host.Invoke(Host.Entity, "getTabChild", name[..dot], -1);
        int pos = dot + 1;
        while (pos <= name.Length && !Rt.IsNullish(o))
        {
            int next = name.IndexOf('.', pos);
            string part = next < 0 ? name[pos..] : name[pos..next];
            o = Host.Invoke(o, "getChildByName", part);
            if (next < 0) break;
            pos = next + 1;
        }
        return Rt.IsNullish(o) ? null : o;
    }

    public bool TakeOwnSliderChanged()
    {
        if (!ownSliderDirty) return false;
        ownSliderDirty = false;
        return true;
    }

    /// <summary>ASButton::IsSelected @0x1422ce0e0 ("selected").</summary>
    public bool? IsSelected(string name) => Child(name) is { } c ? Rt.ToBoolean(Host.Get(c, "selected")) : null;

    /// <summary>ASButton::SetSelected @0x1422ce090.</summary>
    public void SetSelected(string name, bool selected)
    {
        if (Child(name) is { } c) Host.Set(c, "selected", selected);
    }

    /// <summary>ASSlider::GetValue ("value").</summary>
    public float? GetValue(string name) => Child(name) is { } c ? (float)Rt.ToNumber(Host.Get(c, "value")) : null;

    /// <summary>ASSlider::SetValue.</summary>
    public void SetValue(string name, float value)
    {
        if (Child(name) is { } c)
        {
            Host.Set(c, "value", (double)value);
            int curTab = initMovieTab > 0 ? initMovieTab : (Dialog?.Tab ?? 0);
            if (curTab > 0 && ownChildrenByTab.TryGetValue(curTab, out var map) && map.ContainsKey(name))
                ownSliderDirty = true;
        }
    }

    /// <summary>ASSlider minimum and maximum (the maximum first, so a value above the movie's own range is kept).</summary>
    public void SetRange(string name, float minimum, float maximum)
    {
        if (Child(name) is not { } c) return;
        Host.Set(c, "maximum", (double)maximum);
        Host.Set(c, "minimum", (double)minimum);
    }

    /// <summary>ASDropdownMenu::GetSelectedIndex.</summary>
    public int? GetSelectedIndex(string name) => Child(name) is { } c ? Rt.ToInt32(Host.Get(c, "selectedIndex")) : null;

    /// <summary>ASDropdownMenu::SetSelectedIndex.</summary>
    public void SetSelectedIndex(string name, int index)
    {
        if (Child(name) is { } c) Host.Set(c, "selectedIndex", index);
    }

    /// <summary>ASTextField / ASTextInput GetText ("text").</summary>
    public string GetText(string name) => Child(name) is { } c ? Rt.ToString(Host.Get(c, "text")) : null;

    /// <summary>SetTextW ("text").</summary>
    public void SetText(string name, string text)
    {
        if (Child(name) is { } c) Host.Set(c, "text", OptionText.Text(text) ?? "");
    }

    /// <summary>UIComponent::SetEnabled ("enabled").</summary>
    public void SetEnabled(string name, bool enabled)
    {
        if (Child(name) is { } c) Host.Set(c, "enabled", enabled);
    }

    /// <summary>ASDisplayObject::vfunc_3 @0x1422bfc60: the display info's visible flag.</summary>
    public bool SetClipShown(string name, bool shown)
    {
        if (Child(name) is not { } c) return false;
        Host.SetVisible(c, shown);
        return true;
    }

    /// <summary>FillResolutionCombo's dropdown calls: ClearItems (the provider's cleanUp), SetScrollBar("export_scroll") or
    /// SetMenuRowCount, AddItemRow per row (push), SetSelectedIndex, vfunc_24(true) (invalidate, validateNow).</summary>
    public bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected)
    {
        if (Child(name) is not { } c) return false;
        var dp = Host.Get(c, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        if (rows.Count > 6) Host.Set(c, "scrollBar", "export_scroll");
        else Host.Set(c, "menuRowCount", (uint)rows.Count);
        foreach (var r in rows)
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", new Dictionary<string, object> { ["modeid"] = r.ModeId,
                ["label"] = OptionText.Chinese ? r.Label?.Replace(" Wide)", " 宽屏)") : r.Label });
        Host.Set(c, "selectedIndex", selected);
        Host.Invoke(c, "invalidate");
        Host.Invoke(c, "validateNow");
        return true;
    }

    /// <summary>ASDropdownMenu::ClearItems (the provider's cleanUp) and AddItemRow ({label, index} pushed).</summary>
    public bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows)
    {
        if (Child(name) is not { } c) return false;
        var dp = Host.Get(c, "dataProvider");
        if (Rt.IsNullish(dp)) return true;
        Host.Invoke(dp, "cleanUp");
        int curTab = initMovieTab > 0 ? initMovieTab : (Dialog?.Tab ?? 0);
        bool ownCtrl = curTab > 0 && ownChildrenByTab.TryGetValue(curTab, out var map) && map.ContainsKey(name);
        if (ownCtrl && rows.Count > 6) Host.Set(c, "scrollBar", "export_scroll");
        foreach (var r in rows) Host.Invoke(dp, "push", new Dictionary<string, object> { ["label"] = ownCtrl ? OptionText.Choice(r.Label) : r.Label, ["index"] = r.Index });
        Host.Invoke(c, "invalidate");
        Host.Invoke(c, "validateNow");
        return true;
    }

    /// <summary>ASDropdownMenu::SetMenuRowCount ("menuRowCount", unsigned).</summary>
    public void SetMenuRowCount(string name, int rows)
    {
        if (Child(name) is { } c) Host.Set(c, "menuRowCount", (uint)rows);
    }

    /// <summary>dataProvider.requestItemAt(selectedIndex).index (ASDataProvider::GetItemAt @0x1422df140).</summary>
    public int? GetSelectedItemIndex(string name)
    {
        if (Child(name) is not { } c) return null;
        var dp = Host.Get(c, "dataProvider");
        if (Rt.IsNullish(dp)) return null;
        var item = Host.Invoke(dp, "requestItemAt", Host.Get(c, "selectedIndex"));
        return Rt.IsNullish(item) ? null : Rt.ToInt32(Host.Get(item, "index"));
    }

    /// <summary>RefreshKeyList's list calls (@0x141250cc0) on getTabChild("m_keyList", category).
    /// Intentional QoL extension: adds a native filter input above the list and a clear/unbind button (plus right-click
    /// unbind per key button) on each key row, for both keyboard and gamepad rows.</summary>
    public bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows)
    {
        if (Host?.Entity == null) return false;
        // the page's numbers are the client's; the movie counts our side-list entries too
        var list = Host.Invoke(Host.Entity, "getTabChild", "m_keyList", MovieTab(category));
        if (Rt.IsNullish(list)) return false;
        var tab = Host.Invoke(Host.Entity, "getTabComponent", MovieTab(tabType));
        EnsureKeyFilter(tab, list);
        double scroll = Rt.ToNumber(Host.Get(list, "scrollPosition"));
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp))
        {
            Host.Invoke(dp, "cleanUp");
            foreach (var r in rows)
                Host.Invoke(dp, "push", new Dictionary<string, object>
                {
                    ["label"] = r.Label, ["keyGUID"] = r.KeyGuid, ["secondaryKey"] = r.SecondaryKey, ["primaryKey"] = r.PrimaryKey,
                    ["thirdlyKey"] = r.ThirdlyKey, ["primaryEnable"] = r.PrimaryEnable, ["secondaryEnable"] = r.SecondaryEnable,
                    ["thirdlyEnable"] = r.ThirdlyEnable, ["isGamePad"] = r.IsGamePad, ["canClear"] = r.IsClearable(),
                });
        }
        double nextScroll = rows.Count == 0 ? 0 : Math.Min(scroll, Math.Max(0, rows.Count - 1));
        Host.Set(list, "scrollPosition", nextScroll);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        if (!Rt.IsNullish(tab)) Host.Invoke(tab, "refreshScrollBar");
        EnsureKeyRowClearButtons(list);
        return true;
    }

    /// <summary>Intentional QoL extension: sets the key-filter input text on an input tab.</summary>
    public void SetKeyFilter(int tabType, string text)
    {
        if (Host?.Entity == null) return;
        var tab = Host.Invoke(Host.Entity, "getTabComponent", MovieTab(tabType));
        if (Rt.IsNullish(tab)) return;
        var filter = Host.Invoke(tab, "getChildByName", "m_keyFilter");
        if (Rt.IsNullish(filter)) return;
        suppressFilterEvent = true;
        try { Host.Set(filter, "text", text ?? ""); }
        finally { suppressFilterEvent = false; }
    }

    readonly HashSet<object> hookedKeyLists = new();
    bool suppressFilterEvent;

    string pendingControlClass;
    object pendingControlResult;
    Action constructPendingControl;

    AsObject NewMovieControl(string cls)
    {
        var prevClass = pendingControlClass;
        var prevResult = pendingControlResult;
        pendingControlClass = cls;
        pendingControlResult = null;
        try
        {
            Host.RT.Guard("options control " + cls, constructPendingControl ??= ConstructPendingControl);
            return pendingControlResult as AsObject;
        }
        finally
        {
            pendingControlClass = prevClass;
            pendingControlResult = prevResult;
        }
    }

    void ConstructPendingControl() =>
        pendingControlResult = Host.RT.Construct(Host.RT.GetClass(pendingControlClass), Array.Empty<object>());

    void ExcludeFromApply(string controlName)
    {
        var apply = Host?.Get(Host.Entity, "m_apply");
        if (!Rt.IsNullish(apply)) Host.Invoke(apply, "addExceptControl", controlName);
    }

    void EnsureKeyFilter(object tab, object list)
    {
        if (Rt.IsNullish(tab) || Rt.IsNullish(list)) return;
        if (!Rt.IsNullish(Host.Invoke(tab, "getChildByName", "m_keyFilter"))) return;
        var filter = NewMovieControl("gameoption_input");
        if (filter == null) return;

        double listX = Rt.ToNumber(Host.Get(list, "x"));
        double listY = Rt.ToNumber(Host.Get(list, "y"));
        double listW = Rt.ToNumber(Host.Get(list, "width"));
        double listH = Rt.ToNumber(Host.Get(list, "height"));
        double barH = 26;
        double clearW = 26;
        double gap = 6;
        double filterW = listW > 120 ? listW - clearW - gap : 260;

        ExcludeFromApply("m_keyFilter");
        ExcludeFromApply("m_keyFilterClear");

        Host.Set(filter, "name", "m_keyFilter");
        Host.Set(filter, "x", listX);
        Host.Set(filter, "y", listY);
        Host.Set(filter, "width", filterW);
        Host.Set(filter, "height", barH);
        Host.Set(filter, "defaultText", OptionText.Text("Filter keys..."));
        Host.Invoke(tab, "addChild", filter);
        Host.Invoke(filter, "validateNow");

        Func<object[], object> onChange = _ =>
        {
            if (suppressFilterEvent) return null;
            Host.RT.Guard("options key filter", () =>
            {
                string text = Rt.ToString(Host.Get(filter, "text")) ?? "";
                Dialog?.Call("onKeyFilter", text);
            });
            return null;
        };
        Func<object[], object> onFocusIn = _ =>
        {
            Host.RT.Guard("options key filter focus", () => Dialog?.Call("onCancelKeyEdit"));
            return null;
        };
        Host.Invoke(filter, "addEventListener", "change", onChange, false, 0, false);
        Host.Invoke(filter, "addEventListener", "focusIn", onFocusIn, false, 0, false);

        if (NewMovieControl("gameoption_btn_input") is { } clearBtn)
        {
            Host.Set(clearBtn, "name", "m_keyFilterClear");
            Host.Set(clearBtn, "x", listX + filterW + gap);
            Host.Set(clearBtn, "y", listY);
            Host.Set(clearBtn, "width", clearW);
            Host.Set(clearBtn, "height", barH);
            Host.Set(clearBtn, "focusable", false);
            Host.Set(clearBtn, "label", "X");
            Host.Set(clearBtn, "tooltipData", Host.Obj(
                ("className", "export_common_tooltip_tooltipText"), ("id", OptionText.Text("Clear filter")), ("align", "topLeft"), ("onDelay", 300.0), ("offDelay", 5000.0)));
            Host.Invoke(tab, "addChild", clearBtn);
            Host.Invoke(clearBtn, "validateNow");
            Func<object[], object> onClearFilter = _ =>
            {
                Host.RT.Guard("options key filter clear", () =>
                {
                    suppressFilterEvent = true;
                    try { Host.Set(filter, "text", ""); }
                    finally { suppressFilterEvent = false; }
                    Dialog?.Call("onCancelKeyEdit");
                    Dialog?.Call("onKeyFilter", "");
                });
                return null;
            };
            Host.Invoke(clearBtn, "addEventListener", "click", onClearFilter, false, 0, false);
        }

        double shift = barH + gap;
        Host.Set(list, "y", listY + shift);
        if (listH > shift + 64) Host.Set(list, "height", listH - shift);
    }

    void EnsureKeyRowClearButtons(object list)
    {
        if (Rt.IsNullish(list)) return;
        if (hookedKeyLists.Add(list))
        {
            Func<object[], object> onScroll = _ => { Host.RT.Guard("options key scroll", () => SyncKeyRowClearButtons(list)); return null; };
            Host.Invoke(list, "addEventListener", "scroll", onScroll, false, 0, false);
        }
        SyncKeyRowClearButtons(list);
    }

    void SyncKeyRowClearButtons(object list)
    {
        if (Rt.IsNullish(list) || Host?.Entity == null) return;
        double listW = Rt.ToNumber(Host.Get(list, "width"));
        for (int i = 0; i < 64; i++)
        {
            if (Host.Invoke(list, "getRendererAt", i) is not AsObject r) break;
            var clearBtn = Host.Invoke(r, "getChildByName", "m_clear");
            if (Rt.IsNullish(clearBtn))
            {
                clearBtn = AddKeyRowClearButton(r, listW);
                HookKeySlotRightClicks(r);
            }
            if (Rt.IsNullish(clearBtn)) continue;
            var data = Host.Get(r, "data");
            bool hasData = !Rt.IsNullish(data);
            Host.SetVisible(clearBtn, hasData);
            if (hasData) Host.Set(clearBtn, "enabled", Rt.ToBoolean(Host.Get(data, "canClear")));
        }
    }

    object AddKeyRowClearButton(AsObject renderer, double listWidth)
    {
        var btn = NewMovieControl("gameoption_btn_input");
        if (btn == null) return null;
        var primary = Host.Get(renderer, "m_primary");
        var secondary = Host.Get(renderer, "m_secondary");
        var thirdly = Host.Get(renderer, "m_thirdly");
        double py = !Rt.IsNullish(primary) ? Rt.ToNumber(Host.Get(primary, "y")) : 2;
        double ph = !Rt.IsNullish(primary) ? Rt.ToNumber(Host.Get(primary, "height")) : 24;
        double rightEdge = 0;
        foreach (var col in new[] { primary, secondary, thirdly })
        {
            if (Rt.IsNullish(col)) continue;
            double end = Rt.ToNumber(Host.Get(col, "x")) + Rt.ToNumber(Host.Get(col, "width"));
            if (end > rightEdge) rightEdge = end;
        }
        double scaleX = Rt.ToNumber(Host.Get(renderer, "scaleX"));
        double localLimit = listWidth > 0
            ? (scaleX > 0 && !double.IsNaN(scaleX) ? listWidth / scaleX : listWidth)
            : 0;
        double maxRight = localLimit > 2 ? localLimit - 2 : localLimit;
        double btnW = 24;
        double btnX = rightEdge > 0 ? rightEdge + 4 : Math.Max(0, maxRight - btnW);
        if (maxRight > 0 && btnX + btnW > maxRight)
        {
            // Keep the clear button inside the scaled renderer's visible bounds without overlapping m_thirdly:
            // divide listWidth by renderer.scaleX so the right edge stays inside the list clip.
            double overflow = btnX + btnW - maxRight;
            if (!Rt.IsNullish(thirdly))
            {
                double tw = Rt.ToNumber(Host.Get(thirdly, "width"));
                if (tw > overflow + 40)
                {
                    Host.Set(thirdly, "width", tw - overflow);
                    btnX -= overflow;
                }
            }
            if (btnX + btnW > maxRight) btnX = Math.Max(0, maxRight - btnW);
        }
        Host.Set(btn, "name", "m_clear");
        Host.Set(btn, "x", btnX);
        Host.Set(btn, "y", py);
        Host.Set(btn, "width", btnW);
        Host.Set(btn, "height", ph > 0 ? ph : 24);
        Host.Set(btn, "focusable", false);
        Host.Set(btn, "label", "X");
        Host.Set(btn, "tooltipData", Host.Obj(
            ("className", "export_common_tooltip_tooltipText"), ("id", "Unbind"), ("align", "topLeft"), ("onDelay", 300.0), ("offDelay", 5000.0)));
        Host.Invoke(renderer, "addChild", btn);
        Host.Invoke(btn, "validateNow");
        var row = renderer;
        Func<object[], object> onClick = _ =>
        {
            Host.RT.Guard("options key clear row", () =>
            {
                var guid = Host.Get(row, "keyGUID");
                if (!Rt.IsNullish(guid)) Dialog?.Call("onClearRow", guid);
            });
            return null;
        };
        Host.Invoke(btn, "addEventListener", "click", onClick, false, 0, false);
        return btn;
    }

    void HookKeySlotRightClicks(AsObject renderer)
    {
        var row = renderer;
        string[] names = { "m_primary", "m_secondary", "m_thirdly" };
        for (int p = 0; p < names.Length; p++)
        {
            var btn = Host.Get(row, names[p]);
            if (Rt.IsNullish(btn)) continue;
            int priority = p;
            Func<object[], object> onRightClick = _ =>
            {
                Host.RT.Guard("options key clear slot", () =>
                {
                    var guid = Host.Get(row, "keyGUID");
                    if (!Rt.IsNullish(guid)) Dialog?.Call("onClearKey", guid, priority);
                });
                return null;
            };
            Host.Invoke(btn, "addEventListener", "rightClick", onRightClick, false, 0, false);
        }
    }

    /// <summary>The movie index of the client's page number <paramref name="clientIndex"/>.</summary>
    int MovieTab(int clientIndex) => clientIndex < 0 || Dialog == null ? clientIndex : Dialog.MovieIndex(clientIndex);

    /// <summary>GetTabComponent(type)->Invoke("getResolution") (@0x14124bf20).</summary>
    public int GetResolution(int tabType)
    {
        if (Host?.Entity == null) return -1;
        var tab = Host.Invoke(Host.Entity, "getTabComponent", MovieTab(tabType));
        return Rt.IsNullish(tab) ? -1 : Rt.ToInt32(Host.Invoke(tab, "getResolution"));
    }
}
