using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>One part of an options page as the player sees it now.</summary>
public sealed class OptionControl
{
    public OptionKind Kind { get; internal init; }
    /// <summary>The name the option pages know it by; empty for a text or line no page writes to.</summary>
    public string Name { get; internal init; } = "";
    /// <summary>One of our rows, not the client's.</summary>
    public bool Own { get; internal init; }
    /// <summary>Its text: a string key or the text itself.</summary>
    public string Label { get; internal set; } = "";
    /// <summary>What stands in an input field.</summary>
    public string Text { get; internal set; } = "";
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Width { get; internal set; }
    public double Height { get; internal set; }
    public bool Shown { get; internal set; } = true;
    public bool Enabled { get; internal set; } = true;
    public bool Selected { get; internal set; }
    /// <summary>The radio buttons of one setting share it.</summary>
    public string Group { get; internal init; }
    public float Min { get; internal set; }
    public float Max { get; internal set; }
    public float Step { get; internal init; }
    public float Value { get; internal set; }
    /// <summary>A drop list's entries as they read, and the number the page knows each by.</summary>
    public IReadOnlyList<string> Items { get; internal set; } = Array.Empty<string>();
    internal int[] Numbers;
    public int Index { get; internal set; } = -1;
    /// <summary>How many entries an open list shows before it scrolls.</summary>
    public int MenuRows { get; internal set; } = 5;
    public int MaxChars { get; internal init; }
    /// <summary>Its hover text (a string key or marked-up text), null for none.</summary>
    public string Tip { get; internal init; }
    public bool PictureTip { get; internal init; }
    /// <summary>A label's control: they are one row.</summary>
    public OptionControl Owner { get; internal set; }
    /// <summary>The search is on and this part belongs to no match.</summary>
    public bool Dimmed { get; internal set; }

    internal OptionRowDef Def;
    internal int Row = -1;   // of our own rows
    internal string[] ResetNames;

    public string Item => (uint)Index < (uint)Items.Count ? Items[Index] : "";
    public bool Takes => Enabled && Shown;
    public double Bottom => Y + Height;
}

/// <summary>One page of the options window: an entry of a side list with its rows.</summary>
public sealed class OptionSheet
{
    public OptionGroup Group { get; internal set; }
    /// <summary>The page's number in the dialog, counted over every page of every group from 1.</summary>
    public int Index { get; internal set; }
    public string Label { get; internal init; }
    public string Tip { get; internal init; }
    /// <summary>The client's page key; 0 for a page of ours.</summary>
    public int Key { get; internal init; }
    public IOwnOptionTab Own { get; internal init; }
    /// <summary>It has a button in the side list.</summary>
    public bool Listed { get; internal init; } = true;

    /// <summary>Its parts from top to bottom, hidden ones too.</summary>
    public IReadOnlyList<OptionControl> Rows => rows;
    internal List<OptionControl> rows;
    internal readonly Dictionary<string, OptionControl> byName = new(StringComparer.Ordinal);
    internal IReadOnlyList<OwnRow> ownRows;
    internal bool Begun;
    /// <summary>Where its rows end.</summary>
    public double Height { get; internal set; }

    public IReadOnlyList<KeyRow> KeyRows { get; internal set; } = Array.Empty<KeyRow>();
    public string KeyFilter { get; internal set; } = "";
    public bool IsKeys => Key is >= 9 and <= 13;

    /// <summary>The part at the top of the view: a new view of the same page begins there.</summary>
    public OptionControl Top { get; set; }
    /// <summary>How far the window with a mouse was scrolled then.</summary>
    public int Place { get; set; }
    /// <summary>The first key row in view.</summary>
    public int FirstKey { get; set; }
}

/// <summary>One button of the bar over the options window, with its side list.</summary>
public sealed class OptionGroup
{
    public string Label { get; internal init; }
    public string Tip { get; internal init; }
    public bool Enabled { get; internal set; } = true;
    public bool RedCircle { get; internal set; }
    public bool Own { get; internal init; }
    public List<OptionSheet> Sheets { get; } = new();
    internal OptionSheet Last;
}

/// <summary>A cell of a key list: the action's row and which of its keys.</summary>
public readonly record struct KeyCell(object Guid, int Slot);

/// <summary>
/// The options window without its picture: its pages, their rows and what stands in them. The rules stay in
/// <see cref="GameOptionDialog"/> and its pages, which write here as they write into the movie (<see cref="IOptionTab"/>); a window
/// for the mouse and a page for fingers draw it and hand in what the player does. It outlives both, so a window that is laid out
/// anew keeps every unsaved change and its place.
/// </summary>
public sealed partial class OptionForm : IOptionTab
{
    readonly GameOptionDialog dialog;
    readonly Func<string, string> localize;
    readonly Func<string, double> textWidth;
    readonly Func<string, string, bool> hasControl;

    /// <param name="localize">A string key as the player reads it.</param>
    /// <param name="textWidth">How wide a row's text is drawn at the player's text size.</param>
    /// <param name="hasControl">Whether a page of the player's movie (its symbol) has a control.</param>
    public OptionForm(GameOptionDialog dialog, Func<string, string> localize, Func<string, double> textWidth, Func<string, string, bool> hasControl)
    {
        this.dialog = dialog;
        this.localize = localize;
        this.textWidth = textWidth;
        this.hasControl = hasControl;
    }

    public GameOptionDialog Dialog => dialog;
    readonly List<OptionGroup> groups = new();
    public IReadOnlyList<OptionGroup> Groups => groups;
    public OptionSheet Current { get; private set; }
    public OptionGroup CurrentGroup => Current?.Group;
    /// <summary>The player has something to apply.</summary>
    public bool ApplyEnabled { get; private set; }

    /// <summary>Counts up whenever something a window shows has changed.</summary>
    public int Version { get; private set; }
    public event Action Changed;
    /// <summary>Another page is shown.</summary>
    public event Action Shown;
    /// <summary>A row is to be brought into view and given the focus.</summary>
    public event Action<OptionControl> Sought;

    void Touch() { Version++; Changed?.Invoke(); }

    // ---- the pages

    const string TabKey = "$s_gameoption_tab_", CategoryKey = "$s_gameoption_category_", TipKey = "$s_tooltip_gameoption_";

    static OptionGroup Group(string label, string tip) => new() { Label = TabKey + label, Tip = TipKey + tip };

    static void Page(OptionGroup g, int key, string category, string tip) => g.Sheets.Add(new OptionSheet
    {
        Group = g, Key = key, Label = category == null ? "" : CategoryKey + category, Tip = tip == null ? null : TipKey + tip, Listed = category != null,
    });

    /// <summary>The client's pages. The dialog numbers them by its page keys, so the slots follow those: the last key page has no
    /// button of its own.</summary>
    void MakePages(bool gamePad)
    {
        groups.Clear();
        Current = null;
        initialising = null;
        var game = Group("game", "game");
        Page(game, 1, "camera", "camera");
        Page(game, 2, "interface", "interface");
        Page(game, 3, "status", "status");
        Page(game, 4, "battle", "battle");
        Page(game, 5, "community", "community");
        var graphics = Group("graphic", "graphic");
        Page(graphics, 6, "graphic", "graphic_category");
        var sound = Group("sound", "sound");
        Page(sound, 7, "sound", "sound_category");
        var input = Group("input", "input");
        if (gamePad) Page(input, 8, "input_gamepad_setting", "input_category");
        Page(input, 9, "input_action", "input_category");
        Page(input, 10, "input_menu", "input_category");
        Page(input, 11, "input_etc", "input_category");
        if (gamePad) Page(input, 12, "input_gamepad", "input_category");
        Page(input, 13, null, null);
        var language = Group("language", "language");
        Page(language, 14, "language_select", "language");
        groups.AddRange(new[] { game, graphics, sound, input, language });
        if (dialog.Page(15) != null)
        {
            var agreement = Group("personal_info_agreement", "personal_info_agreement");
            Page(agreement, 15, "personal_info_agreement", "personal_info_agreement");
            groups.Add(agreement);
        }
        Number();
        foreach (var g in groups) g.Last = g.Sheets[0];
    }

    void Number()
    {
        int n = 1;
        foreach (var g in groups) foreach (var s in g.Sheets) s.Index = n++;
    }

    public OptionSheet SheetAt(int index)
    {
        if (index < 1) return null;
        foreach (var g in groups)
        {
            if (index <= g.Sheets.Count) return g.Sheets[index - 1];
            index -= g.Sheets.Count;
        }
        return null;
    }

    /// <summary>A page of ours: one more entry of a client button's list, or a button of its own after the client's.</summary>
    public int AddOwnTab(IOwnOptionTab tab)
    {
        OptionGroup group;
        int slot = 0;
        if (tab.ParentGroup >= 0)
        {
            if (tab.ParentGroup >= groups.Count) return 0;
            group = groups[tab.ParentGroup];
            if (tab.ListFirst) while (slot < group.Sheets.Count && group.Sheets[slot].Own is { ListFirst: true }) slot++;
            else slot = group.Sheets.FindLastIndex(s => s.Listed) + 1;   // before the page without a button
        }
        else groups.Add(group = new OptionGroup { Label = tab.Label, Tip = tab.Tooltip, Own = true });
        var sheet = new OptionSheet { Group = group, Own = tab, Label = tab.Label, Tip = tab.Tooltip };
        group.Sheets.Insert(slot, sheet);
        if (tab.ListFirst || group.Last == null) group.Last = group.Sheets[0];
        Number();
        return sheet.Index;
    }

    /// <summary>In simple mode the pages of a character's own settings are out of reach; ours are there in every mode.</summary>
    public void EnableOwnTab()
    {
        foreach (var g in groups) if (g.Own) g.Enabled = true;
    }

    // ---- the dialog's calls

    public void Invoke(string method, object[] args)
    {
        switch (method)
        {
            case "initData":
                MakePages(args.Length > 2 && Convert.ToInt32(args[2]) != 0);
                ApplyEnabled = false;
                break;
            case "setTabComponent":
                bool simple = args.Length > 1 && Convert.ToBoolean(args[1]);
                foreach (var g in groups) g.Enabled = !simple || g.Sheets.Exists(s => s.Key is 6 or 7 or 14);
                if (SheetAt(Convert.ToInt32(args[0])) is { } first) Select(first);
                break;
            case "enableAgreementTabButtonRedCircle":
                foreach (var g in groups)
                    if (g.Sheets[0].Key == 15) g.RedCircle = args.Length > 0 && Convert.ToBoolean(args[0]);
                break;
        }
        Touch();
    }

    public string InvokeString(string method) => method switch
    {
        "getCurrentTabName" => CurrentGroup?.Label ?? "",
        "getCurrentCategoryName" => Current?.Label ?? "",
        _ => "",
    };

    public void SetApplyEnabled(bool enabled)
    {
        if (ApplyEnabled == enabled) return;
        ApplyEnabled = enabled;
        Touch();
    }

    /// <summary>The dialog is loaded and its first page chosen: that page fills.</summary>
    public void Loaded()
    {
        loaded = true;
        if (SheetAt(dialog.Tab) is { } s) { Select(s); Begin(s); }
        Touch();
    }
    bool loaded;

    void Select(OptionSheet sheet)
    {
        Current = sheet;
        sheet.Group.Last = sheet;
        sheet.Top = null;
        sheet.Place = sheet.FirstKey = 0;
        Build(sheet);
    }

    OptionSheet initialising;

    /// <summary>The first time a page is shown its controls are there for the dialog.</summary>
    void Begin(OptionSheet sheet)
    {
        if (sheet.Begun) return;
        sheet.Begun = true;
        initialising = sheet;
        try { dialog.Call("OnTabInit", sheet.Index); }
        finally { initialising = null; }
        dimStale = true;
    }

    /// <summary>Opens a page; false when there is none or its button cannot be used.</summary>
    public bool ShowTab(int index) => SheetAt(index) is { } s && Open(s);

    public bool Reachable(OptionSheet sheet) => sheet != null && (sheet == Current || sheet.Group.Enabled && sheet.Listed);

    public bool Open(OptionSheet sheet)
    {
        if (sheet == null || !loaded) return false;
        LeaveCell();
        if (sheet == Current) return true;
        dialog.Call("OnCloseTab");   // it reads what the page shows
        Select(sheet);
        dialog.Call("OnOpenTab", sheet.Index);
        Begin(sheet);
        dimStale = true;
        Shown?.Invoke();
        Touch();
        return true;
    }

    /// <summary>A button of the bar: the page last seen under it.</summary>
    public bool Open(OptionGroup group) => group is { Enabled: true } && (group == CurrentGroup || Open(group.Last ?? group.Sheets[0]));

    // ---- what the player does

    public void Defaults() { LeaveCell(); dialog.Call("OnInit"); Touch(); }
    /// <summary>The button goes off with the press, whatever saving asks first.</summary>
    public void Apply() { if (!ApplyEnabled) return; LeaveCell(); ApplyEnabled = false; dialog.Call("OnSave"); Touch(); }
    /// <summary>OK and the close button ask alike when something is not saved.</summary>
    public void Close() { LeaveCell(); dialog.Call("OnCloseDialog"); }

    void Edited(OptionControl c)
    {
        ApplyEnabled = true;
        if (c.Own) ownChanged = true;
        dialog.Update();   // what depends on the row follows at once
        Touch();
    }

    /// <summary>A tick is flipped, a radio button chosen.</summary>
    public bool Press(OptionControl c)
    {
        if (c is not { Takes: true }) return false;
        switch (c.Kind)
        {
            case OptionKind.Check: Tick(c, !c.Selected); break;
            case OptionKind.Radio when c.Selected: return true;
            case OptionKind.Radio: Tick(c, true); break;
            case OptionKind.Button:
                if (c.Own) dialog.Call("OnOwnAction", c.Name);
                else if (c.Name == "m_resetUILayout") dialog.Call("onResetUILayout");
                else if (c.Name == "m_sendLogDetail") dialog.Call("OnDetail");
                Touch();
                return true;
            default: return false;
        }
        Edited(c);
        return true;
    }

    public bool Slide(OptionControl c, double value)
    {
        if (c is not { Takes: true, Kind: OptionKind.Slider }) return false;
        float v = Snapped(c, (float)value);
        if (v == c.Value) return false;
        MoveTo(c, v);
        Edited(c);
        return true;
    }

    public bool Choose(OptionControl c, int index)
    {
        if (c is not { Takes: true, Kind: OptionKind.Drop } || (uint)index >= (uint)c.Items.Count) return false;
        if (index == c.Index) return false;
        Pick(c, index);
        Edited(c);
        return true;
    }

    public void Type(OptionControl c, string text)
    {
        if (c is not { Takes: true, Kind: OptionKind.Input } || c.Text == text) return;
        c.Text = text ?? "";
        Edited(c);
    }

    /// <summary>One row goes back to its default, as a change to apply.</summary>
    public bool Reset(OptionControl c)
    {
        c = c?.Owner ?? c;
        if (c is not { Takes: true, Name.Length: > 0 } || c.Kind == OptionKind.Button) return false;
        bool done;
        if (c.Own) done = dialog.Call("OnOwnRowReset", c.Name);
        else
        {
            ClientRows();
            done = c.ResetNames is { Length: > 0 } names && dialog.Call("OnClientRowReset", Array.ConvertAll(names, n => (object)n));
        }
        if (c.Own) ownChanged = true;
        dialog.Update();
        Touch();
        return done;
    }

    // ---- the keys

    static readonly string[] CellNames = { "Primary", "Secondary", "Thirdly" };

    /// <summary>The cell that waits for its key.</summary>
    public KeyCell? Cell { get; private set; }

    public static string KeyOf(KeyRow row, int slot) => slot switch { 0 => row.PrimaryKey, 1 => row.SecondaryKey, _ => row.ThirdlyKey } ?? "";
    public static bool Unlocked(KeyRow row, int slot) => slot switch { 0 => row.PrimaryEnable, 1 => row.SecondaryEnable, _ => row.ThirdlyEnable };

    public void EditKey(KeyRow row, int slot)
    {
        if (!Unlocked(row, slot) || Cell is { } c && c.Slot == slot && Equals(c.Guid, row.KeyGuid)) return;
        LeaveCell();
        Cell = new KeyCell(row.KeyGuid, slot);
        dialog.Call("onFocusIn" + CellNames[slot], row.KeyGuid);
        Settle();
        Touch();
    }

    /// <summary>The cell no longer waits, unless a question about its key is open. The client took the old key off when the cell was
    /// pressed and leaves it off, so the list is read again.</summary>
    public void LeaveCell()
    {
        if (Cell is not { } c) return;
        dialog.Call("onFocusOut" + CellNames[c.Slot], c.Guid);
        Settle();
        Touch();
    }

    /// <summary>The page ends an edit by itself once the key is there.</summary>
    public void Settle()
    {
        if (Cell == null || dialog.IsEditingKey) return;
        Cell = null;
        if (dialog.GetPageByIndex(Current.Index) is InputOptionPage page) page.RefreshKeyList(page.Type);
        Touch();
    }

    public void ClearKey(KeyRow row, int slot) { LeaveCell(); dialog.Call("onClearKey", row.KeyGuid, slot); Touch(); }
    public void ClearKeys(KeyRow row) { if (!row.IsClearable()) return; LeaveCell(); dialog.Call("onClearRow", row.KeyGuid); Touch(); }

    /// <summary>The keyboard goes to the filter: no cell waits any longer.</summary>
    public void FilterFocused() { LeaveCell(); dialog.Call("onCancelKeyEdit"); Settle(); }

    public void FilterKeys(string text)
    {
        if (Current is not { IsKeys: true } s || s.KeyFilter == text) return;
        s.KeyFilter = text ?? "";
        s.FirstKey = 0;
        dialog.Call("onKeyFilter", s.KeyFilter);
        Touch();
    }

    // ---- IOptionTab: what the pages write and read

    OptionControl Find(string name)
    {
        var sheet = initialising ?? SheetAt(dialog.Tab);
        if (sheet == null || name == null) return null;
        Build(sheet);
        return sheet.byName.GetValueOrDefault(name);
    }

    bool ownChanged;
    public bool TakeOwnSliderChanged() { bool c = ownChanged; ownChanged = false; return c; }

    /// <summary>The window offers no size and mode of the game's own window (a phone): these rows are not read back, as a list that has
    /// no row for the size of now would answer with another one, and Apply would change the screen to it.</summary>
    public bool KeepsScreen { get; set; }

    public bool? IsSelected(string name) => KeepsScreen && name is ("m_screenModeWindow" or "m_screenModeFullWindow") ? null : Find(name)?.Selected;
    public void SetSelected(string name, bool selected)
    {
        if (Find(name) is { } c && c.Selected != selected) { Tick(c, selected); Touch(); }
    }

    void Tick(OptionControl c, bool on)
    {
        c.Selected = on;
        if (on && c.Group != null)
            foreach (var o in SheetOf(c).rows)
                if (o != c && o.Group == c.Group) o.Selected = false;
        Follow(c);
    }

    public float? GetValue(string name) => Find(name) is { Kind: OptionKind.Slider } c ? c.Value : null;
    public void SetValue(string name, float value)
    {
        if (Find(name) is not { Kind: OptionKind.Slider } c) return;
        if (c.Own) ownChanged = true;
        float v = Snapped(c, value);
        if (v == c.Value) return;
        MoveTo(c, v);
        Touch();
    }

    void MoveTo(OptionControl c, float value) { c.Value = value; Follow(c); }

    static float Snapped(OptionControl c, float value)
    {
        if (c.Step > 0) value = MathF.Floor(value / c.Step + 0.5f) * c.Step;
        return Math.Clamp(value, c.Min, Math.Max(c.Min, c.Max));
    }

    public void SetRange(string name, float minimum, float maximum)
    {
        if (Find(name) is not { Kind: OptionKind.Slider } c || c.Min == minimum && c.Max == maximum) return;
        (c.Min, c.Max) = (minimum, maximum);
        c.Value = Math.Clamp(c.Value, minimum, Math.Max(minimum, maximum));
        Touch();
    }

    public int? GetSelectedIndex(string name) => Find(name) is { Kind: OptionKind.Drop } c ? c.Index : null;
    public void SetSelectedIndex(string name, int index)
    {
        if (Find(name) is { Kind: OptionKind.Drop } c && c.Index != index) { Pick(c, index); Touch(); }
    }

    void Pick(OptionControl c, int index) { c.Index = index; Follow(c); }

    public string GetText(string name) => Find(name) is not { } c ? null : c.Kind == OptionKind.Input ? c.Text : c.Label;
    public void SetText(string name, string text)
    {
        if (Find(name) is not { } c) return;
        text ??= "";
        if (c.Kind == OptionKind.Input ? c.Text == text : c.Label == text) return;
        if (c.Kind == OptionKind.Input) c.Text = text; else c.Label = text;
        Touch();
    }

    public void SetEnabled(string name, bool enabled)
    {
        if (Find(name) is { } c && c.Enabled != enabled) { c.Enabled = enabled; Touch(); }
    }

    public bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows)
    {
        if (Find(name) is not { Kind: OptionKind.Drop } c) return false;
        var items = new string[rows.Count];
        c.Numbers = new int[rows.Count];
        for (int i = 0; i < items.Length; i++) (items[i], c.Numbers[i]) = rows[i];
        c.Items = items;
        clientStale = true;
        Touch();
        return true;
    }

    public void SetMenuRowCount(string name, int rows) { if (Find(name) is { } c) c.MenuRows = Math.Max(1, rows); }

    public int? GetSelectedItemIndex(string name) =>
        Find(name) is { Kind: OptionKind.Drop } c && (uint)c.Index < (uint)c.Items.Count ? c.Numbers?[c.Index] ?? c.Index : null;

    public bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected)
    {
        if (Find(name) is not { Kind: OptionKind.Drop } c) return false;
        var items = new string[rows.Count];
        c.Numbers = new int[rows.Count];
        for (int i = 0; i < items.Length; i++) (items[i], c.Numbers[i]) = (rows[i].Label, rows[i].ModeId);
        c.Items = items;
        c.MenuRows = Math.Min(rows.Count, 6);
        c.Index = selected;
        Touch();
        return true;
    }

    public int GetResolution(int tabType) =>
        !KeepsScreen && SheetAt(dialog.MovieIndex(tabType)) is { rows: not null } s && s.byName.GetValueOrDefault("m_resolution") is { Numbers: { } n } c
        && (uint)c.Index < (uint)n.Length ? n[c.Index] : -1;

    public bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows)
    {
        if (SheetAt(dialog.MovieIndex(category)) is not { IsKeys: true } s) return false;
        s.KeyRows = rows;
        s.FirstKey = Math.Clamp(s.FirstKey, 0, Math.Max(0, rows.Count - 1));
        Touch();
        return true;
    }

    public void SetKeyFilter(int tabType, string text)
    {
        if (SheetAt(dialog.MovieIndex(tabType)) is not { IsKeys: true } s || s.KeyFilter == (text ?? "")) return;
        s.KeyFilter = text ?? "";
        Touch();
    }

    public bool SetClipShown(string name, bool shown)
    {
        var sheet = initialising ?? SheetAt(dialog.Tab);
        if (sheet == null) return false;
        Build(sheet);
        bool any = false, moved = false;
        foreach (var c in sheet.rows)
            if (c.Def?.Clip == name && name != null)
            {
                any = true;
                moved |= c.Shown != shown;
                c.Shown = shown;
            }
        if (!any)
        {
            if (!sheet.byName.TryGetValue(name ?? "", out var c)) return false;
            if (c.Shown != shown) { c.Shown = shown; Touch(); }
            return true;
        }
        if (moved) { Place(sheet); clientStale = true; Touch(); }
        return true;
    }

    // ---- what one control does to others on its page

    /// <summary>The picture quality brings its level's shadows and effects (the page's rule); shimmer needs HDR; what may be hidden of
    /// the other players can only be chosen once some of them are; the strength of the camera's shake stands in its label.</summary>
    void Follow(OptionControl c)
    {
        if (c.Own) return;
        var sheet = SheetOf(c);
        OptionControl At(string name) => sheet.byName.GetValueOrDefault(name);
        switch (c.Name)
        {
            case "m_quality": dialog.Call("onDisplayQuality", (int)c.Value); break;
            case "m_hdr":
                if (At("m_shimmer") is { } shimmer)
                {
                    if (!c.Selected) shimmer.Selected = false;
                    shimmer.Enabled = c.Selected;
                }
                break;
            case "m_optimalHide" or "m_showCustom": Hiding(sheet); break;
            case CameraOptionPage.VibrateStrengthControl:
                if (dialog.Host.CameraShakeStrengthLock == null && At(CameraOptionPage.VibrateStrengthValueControl) is { } label)
                    label.Label = CameraOptionPage.FormatVibrateStrengthLabel((int)Math.Round(c.Value), false);
                break;
        }
    }

    static readonly string[] HideChoices = { "m_hideAlways", "m_hideBossBattle", "m_showParty", "m_showGuild", "m_showCustom" };

    static void Hiding(OptionSheet sheet)
    {
        bool hides = sheet.byName.GetValueOrDefault("m_optimalHide") is { Index: > 0 };
        foreach (var name in HideChoices) if (sheet.byName.TryGetValue(name, out var c)) c.Enabled = hides;
        if (sheet.byName.TryGetValue("m_customInput", out var count))
            count.Enabled = hides && sheet.byName.GetValueOrDefault("m_showCustom") is { Selected: true };
    }

    OptionSheet SheetOf(OptionControl c)
    {
        foreach (var g in groups) foreach (var s in g.Sheets) if (s.rows != null && s.rows.Contains(c)) return s;
        return Current;
    }

    // ---- texts

    public string Read(string text) => string.IsNullOrEmpty(text) ? "" : text[0] == '$' ? localize(text) ?? text : text;

    /// <summary>What the bubble over a held slider says, null for none: how far along it is, and the ends' names where the middle is the
    /// normal. A row of ours says its value, as its label does.</summary>
    public string Bubble(OptionControl c)
    {
        if (c.Own)
        {
            string label = Read(sheetLabel(c));
            int at = label.LastIndexOf(": ", StringComparison.Ordinal);
            return at < 0 ? null : label[(at + 2)..];
        }
        if (c.Name is "m_quality" or "m_effectStep") return null;
        if (c.Name == CameraOptionPage.VibrateStrengthControl) return (int)Math.Round(c.Value) + "%";
        if (c.Name is "m_cameraLooseStep" or "m_cameraFovStep" or "m_damageTextScaleStep" or "m_sliderUI")
        {
            if (c.Value <= c.Min) return Read("$s_gameoption_minimum");
            if (c.Value >= c.Max) return Read("$s_gameoption_maximum");
        }
        return (int)Math.Round((c.Value - c.Min) / Math.Max(1e-6, c.Max - c.Min) * 100) + "%";

        string sheetLabel(OptionControl o) => SheetOf(o).byName.GetValueOrDefault(ExperimentalOptionPage.LabelName(o.Name))?.Label ?? "";
    }
}
