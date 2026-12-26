namespace Ms2.Formats.Options;

/// <summary>One line of a port-added option section (<see cref="IOwnOptionTab"/> or <see cref="OwnOptionSlice"/>), top
/// to bottom: a section header, a section line, a check box (its <see cref="Name"/> is the control's instance name, its
/// <see cref="Text"/> the label), a choice dropdown (its <see cref="Name"/> is the dropdown's instance name,
/// <see cref="Text"/> the label, <see cref="Items"/> the static entries or null when supplied dynamically by
/// <see cref="IExperimentalStore.Choices"/> or <see cref="IExperimentalStore.ChoicesOf"/>, with optional companion
/// custom text input <see cref="SecondaryName"/>), a slider (with <see cref="Min"/>, <see cref="Max"/> and
/// <see cref="Step"/>), an action button (its <see cref="Name"/> is the button's instance name, its <see cref="Text"/>
/// the label) or a note under the control before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Choice, Slider, Button }

/// <remarks><see cref="Tip"/> is the row's hover tooltip (the client's tooltipData text, <see cref="OptionTooltips"/>),
/// null for none. <see cref="Section"/> is the section the row belongs to (its group label, shown or not), null for
/// lines, notes and labels.</remarks>
public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text,
    string[] Items = null, float Min = 0f, float Max = 0f, float Step = 0f, string SecondaryName = null, string Tip = null,
    string Section = null);

/// <summary>Which options tab displays a port-added setting: one of the client's original pages (by its
/// <see cref="OptionPage.Id"/>) or one of ours (by its page key).</summary>
public enum OwnOptionTab
{
    Camera = 1,
    Interface = 2,
    Battle = 4,
    Community = 5,
    Graphics = 6,
    Sound = 7,
    /// <summary>The client's Gamepad Settings page (8, only with the pad feature 0xb5); without it our
    /// <see cref="OwnPages.GamePadKey"/> entry holds the same rows.</summary>
    GamePad = 8,
    Accessibility = AccessibilityOptionPage.Key,
    SoundOutput = SoundOutputOptionPage.Key,
    // our side list entries (<see cref="OwnPages.Entries"/>), each one page keyed by its value
    Movement = 20,
    Combat = 21,
    Windows = 22,
    Chat = 23,
    Notifications = 24,
    Privacy = 25,
    Screenshots = 26,
    Housing = 27,
    Backup = 28,
    Performance = 29,
    HdrMonitor = 30,
    Lighting = 31,
    /// <summary>32 is <see cref="OwnPages.GamePadKey"/>.</summary>
    Touch = 33,
}

/// <summary>A page the client does not have, added to the options dialog as one more entry of its page list with one
/// category. The movie builds the tab from the dialog's own components (the Graphics tab's header text, section line,
/// check box, dropdown, slider and text input) only when the entry is first opened.</summary>
public interface IOwnOptionTab
{
    /// <summary>The page list entry's label.</summary>
    string Label { get; }
    /// <summary>The entry's tooltip.</summary>
    string Tooltip { get; }
    IReadOnlyList<OwnRow> Rows { get; }
    /// <summary>The page list button (0 = Game, 1 = Graphics, 2 = Sound, ...) whose side list this page joins as one
    /// more entry after the client's; -1 = a page list button of its own.</summary>
    int ParentGroup => -1;
    /// <summary>The entry goes before the client's entries of its side list instead of after them.</summary>
    bool ListFirst => false;
}

/// <summary>Where our port-added options are kept: the game's own settings (not the client's option file).</summary>
public interface IExperimentalStore
{
    /// <summary>The value in force now for a boolean choice.</summary>
    bool Get(string key);
    /// <summary>The value in force now for an integer choice (dropdown or slider).</summary>
    int GetInt(string key) => ExperimentalOptionPage.DefaultInt(key);
    /// <summary>Null when the player may change the value; else the short reason the row shows, greyed.</summary>
    string Lock(string key);
    /// <summary>The changed boolean values of the rows the player may change: stored and put in force.</summary>
    void Save(IReadOnlyList<KeyValuePair<string, bool>> values);
    /// <summary>The changed integer values of the rows the player may change: stored and put in force.</summary>
    void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { }
    /// <summary>What Reset restores for boolean <paramref name="key"/>: the row's default, unless the host's depends on
    /// what is loaded (show button labels follows the data set).</summary>
    bool DefaultOf(string key) => ExperimentalOptionPage.DefaultOf(key);
    /// <summary>What Reset restores for the integer or named choice <paramref name="key"/> when this device starts with another
    /// value than the row's default (<see cref="PhonePreset"/>), as the settings file's text; else null.</summary>
    string DeviceDefault(string key) => null;
    /// <summary>Whether the page has a row for <paramref name="key"/> at all (a choice that needs something the player adds,
    /// such as the denoiser plugin, has none without it). Asked once, as the tab is first laid out.</summary>
    bool Shown(string key) => true;
    /// <summary>The numeric value in force now for a slider key.</summary>
    float GetNumber(string key) => ExperimentalOptionPage.DefaultNumber(key);
    /// <summary>The changed numeric values of the slider rows the player may change: stored and put in force.</summary>
    void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values) { }
    /// <summary>Dynamic dropdown items for a choice key whose rows depend on the host (e.g. "monitor"); null or empty omits the row.</summary>
    IReadOnlyList<(string Label, int Index)> Choices(string key) => null;
    /// <summary>The selected choice index (0 = default, or dynamic item Index) in force now for a dropdown option.</summary>
    int GetChoice(string key) => 0;
    /// <summary>The changed static-items or int-dynamic choice rows the player may change: stored and put in force.</summary>
    void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values) { }
    /// <summary>Runs a button action on the page (for example <c>export_settings</c> or <c>import_settings</c>).</summary>
    void InvokeAction(string key) { }
    /// <summary>The current string value of a dynamic string dropdown option; empty/null uses the choice's default.</summary>
    string GetChoiceValue(string key) => "";
    /// <summary>The selectable (Value, Label) rows for a dynamic string dropdown option (e.g. host TTS voices).</summary>
    IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) => Array.Empty<(string, string)>();
    /// <summary>Stores and applies the changed dynamic string dropdown options.</summary>
    void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values) { }
}

/// <summary>
/// Port-added settings attached to a single options tab (<see cref="OwnOptionTab"/>): either appended below the native
/// controls of an original client tab (<see cref="OptionPage.Extras"/>) or driving the <see cref="ExperimentalOptionPage"/>
/// tab itself. Lazily queries <see cref="IExperimentalStore.Shown"/>, <see cref="IExperimentalStore.Choices"/>, and
/// values/locks only for the keys on its own tab when that tab is first laid out or filled. Nothing here touches the
/// client's option file.
/// </summary>
public sealed class OwnOptionSlice
{
    public readonly OwnOptionTab Tab;
    readonly IExperimentalStore store;
    readonly ExperimentalOptionPage.Option[] bools;
    ExperimentalOptionPage.OptionApplies savedApplies;

    /// <summary>The latest a change stored since the last call takes effect (<see cref="ExperimentalOptionPage.OptionApplies.Now"/>
    /// when none waits for a map or a restart); the next call starts over.</summary>
    public ExperimentalOptionPage.OptionApplies TakeSavedApplies()
    {
        var a = savedApplies;
        savedApplies = ExperimentalOptionPage.OptionApplies.Now;
        return a;
    }

    bool reload;
    /// <summary>Whether a change stored since the last call gave rows of other keys another value or lock (the handheld
    /// preset); the next call starts over.</summary>
    public bool TakeReload()
    {
        bool r = reload;
        reload = false;
        return r;
    }
    readonly ExperimentalOptionPage.IntOption[] ints;
    readonly ExperimentalOptionPage.SliderOption[] sliders;
    readonly ExperimentalOptionPage.ChoiceOption[] choices;
    readonly ExperimentalOptionPage.ActionItem[] actions;

    bool[] values, stored, shown;
    string[] locks;
    float[] sliderValues, sliderStored;
    bool[] sliderShown;
    string[] sliderLocks;
    int[] intValues, intStored;
    bool[] intShown;
    string[] intLocks;
    int[] choiceValues, choiceStored;
    string[] choiceStringValues, choiceStringStored;
    IReadOnlyList<(string Value, string Label)>[] choiceItems;
    bool[] choiceShown;
    string[] choiceLocks;
    IReadOnlyList<(string Label, int Index)>[] choiceLists;
    bool[] actionShown;
    Func<string, bool> actionAvailable;

    /// <summary>An own page's slice is made before the page joins a dialog: the dialog gives it the host's check then.</summary>
    internal void SetActionAvailable(Func<string, bool> available)
    {
        actionAvailable = available;
        layout = null;
    }
    OwnRow[] layout;
    bool loaded;
    bool simpleMode;

    /// <param name="actionAvailable">Whether an action button of this tab has anything to do on this host (null: all do). A button
    /// that is not available gets no row and no click; it is asked once, as the tab is first laid out.</param>
    public OwnOptionSlice(OwnOptionTab tab, IExperimentalStore store, Func<string, bool> actionAvailable = null)
    {
        Tab = tab;
        this.store = store;
        this.actionAvailable = actionAvailable;
        var meta = ExperimentalOptionPage.TabMetaOf(tab);
        bools = meta.Bools;
        ints = meta.Ints;
        sliders = meta.Sliders;
        choices = meta.Choices;
        actions = meta.Actions;
    }

    /// <summary>Updates lobby Simple Mode placement for the lobby buttons: in lobby Simple Mode (where the native Game tab is
    /// disabled by <c>setLobbyTab</c>), settings backup, bug report, the folders and quick setup move from Backup & Support and
    /// Screenshots to their own sections on Graphics (the page the lobby opens on) so they stay reachable without ever being
    /// shown on two tabs at once.</summary>
    public void SetSimpleMode(bool simple)
    {
        if (simpleMode == simple) return;
        simpleMode = simple;
        if (HasLobbyActions || Tab == OwnOptionTab.Graphics)
            layout = null;
    }

    bool HasLobbyActions => Tab is OwnOptionTab.Backup or OwnOptionTab.Screenshots;

    ExperimentalOptionPage.ActionItem[] ActiveActions =>
        HasLobbyActions ? (simpleMode ? ExperimentalOptionPage.NoActions : actions)
        : Tab == OwnOptionTab.Graphics ? (simpleMode ? ExperimentalOptionPage.BackupActions : actions)
        : actions;

    /// <summary>Builds this tab's row layout and queries <see cref="IExperimentalStore.Shown"/>,
    /// <see cref="IExperimentalStore.Lock"/> (a greyed row gets its reason under it) and dynamic
    /// <see cref="IExperimentalStore.Choices"/> once on first use, so opening another tab never triggers layout or
    /// monitor/voice enumeration for this tab.</summary>
    void EnsureLayout()
    {
        if (layout != null) return;
        values = new bool[bools.Length]; stored = new bool[bools.Length]; shown = new bool[bools.Length];
        locks = new string[bools.Length];
        sliderValues = new float[sliders.Length]; sliderStored = new float[sliders.Length];
        sliderShown = new bool[sliders.Length];
        sliderLocks = new string[sliders.Length];
        intValues = new int[ints.Length]; intStored = new int[ints.Length];
        intShown = new bool[ints.Length];
        intLocks = new string[ints.Length];
        choiceValues = new int[choices.Length]; choiceStored = new int[choices.Length];
        choiceStringValues = new string[choices.Length]; choiceStringStored = new string[choices.Length];
        choiceItems = new IReadOnlyList<(string, string)>[choices.Length];
        choiceShown = new bool[choices.Length];
        choiceLocks = new string[choices.Length];
        choiceLists = new IReadOnlyList<(string Label, int Index)>[choices.Length];
        bool isDefault = true;
        actionShown = new bool[actions.Length];
        for (int i = 0; i < actions.Length; i++) isDefault &= actionShown[i] = actionAvailable?.Invoke(actions[i].Key) ?? true;
        for (int i = 0; i < bools.Length; i++)
            if (!(shown[i] = store.Shown(bools[i].Key)) || (locks[i] = store.Lock(bools[i].Key)) != null) isDefault = false;
        for (int i = 0; i < ints.Length; i++)
            if (!(intShown[i] = store.Shown(ints[i].Key)) || (intLocks[i] = store.Lock(ints[i].Key)) != null) isDefault = false;
        for (int i = 0; i < sliders.Length; i++)
            if (!(sliderShown[i] = store.Shown(sliders[i].Key)) || (sliderLocks[i] = store.Lock(sliders[i].Key)) != null) isDefault = false;
        for (int i = 0; i < choices.Length; i++)
        {
            var c = choices[i];
            if (c.IsDynamicInt)
            {
                var items = store.Shown(c.Key) ? store.Choices(c.Key) : null;
                bool has = items != null && items.Count > 0;
                choiceLists[i] = items;
                choiceShown[i] = has;
                isDefault &= !has;
            }
            else
            {
                isDefault &= choiceShown[i] = store.Shown(c.Key);
            }
            if (choiceShown[i] && (choiceLocks[i] = store.Lock(c.Key)) != null) isDefault = false;
        }
        bool customActions = simpleMode && (HasLobbyActions || Tab == OwnOptionTab.Graphics);
        layout = isDefault && !customActions
            ? ExperimentalOptionPage.DefaultLayoutFor(Tab)
            : ExperimentalOptionPage.BuildLayoutFor(Tab, shown, intShown, sliderShown, choiceShown, actionShown,
                includeActions: !(simpleMode && HasLobbyActions),
                lobbyBackup: simpleMode && Tab == OwnOptionTab.Graphics,
                boolLocks: locks, intLocks: intLocks, sliderLocks: sliderLocks, choiceLocks: choiceLocks);
    }

    public IReadOnlyList<OwnRow> Rows { get { EnsureLayout(); return layout; } }

    /// <summary>Whether this tab's slice has a shown row for <paramref name="key"/> (returns false when <paramref name="key"/>
    /// belongs to another tab or is hidden by <see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key)
    {
        EnsureLayout();
        int bi = FindBool(key);
        if (bi >= 0) return shown[bi];
        int ii = FindInt(key);
        if (ii >= 0) return intShown[ii];
        int si = FindSlider(key);
        if (si >= 0) return sliderShown[si];
        int ci = FindChoice(key);
        if (ci >= 0) return choiceShown[ci];
        var activeActions = ActiveActions;
        for (int i = 0; i < activeActions.Length; i++)
            if (activeActions[i].Key == key) return ActionAvailable(key);
        return false;
    }

    /// <summary>Whether action <paramref name="key"/> of this tab is shown (see the constructor's <c>actionAvailable</c>).</summary>
    bool ActionAvailable(string key)
    {
        EnsureLayout();
        for (int i = 0; i < actions.Length; i++) if (actions[i].Key == key) return actionShown[i];
        return true;
    }

    /// <summary>Whether this tab has a shown dropdown row for choice <paramref name="key"/>.</summary>
    public bool HasChoice(string key)
    {
        EnsureLayout();
        int ci = FindChoice(key);
        return ci >= 0 && choiceShown[ci];
    }

    /// <summary>The slice's value of boolean <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOfBool(key)]; }
    /// <summary>The slice's numeric value of slider <paramref name="key"/> (what OK would keep).</summary>
    public float SliderValue(string key) { Load(); return sliderValues[IndexOfSlider(key)]; }
    /// <summary>The slice's value of integer <paramref name="key"/> (what OK would keep).</summary>
    public int IntValue(string key) { Load(); return intValues[IndexOfInt(key)]; }
    /// <summary>The slice's selected value of multi-value choice <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) { Load(); return choiceValues[IndexOfChoice(key)]; }
    /// <summary>The slice's string value of dynamic choice <paramref name="key"/> (what OK would keep).</summary>
    public string ChoiceStringValue(string key) { Load(); return choiceStringValues[IndexOfChoice(key)]; }

    /// <summary>The stored value of multi-value choice <paramref name="key"/> (what the store holds), or null when the tab
    /// was never filled (nothing of it can have changed), the row is not shown or holds a string.</summary>
    public int? StoredChoice(string key)
    {
        if (!loaded) return null;
        int i = FindChoice(key);
        return i >= 0 && choiceShown[i] && !choices[i].IsDynamicString ? choiceStored[i] : null;
    }

    /// <summary>Puts multi-value choice <paramref name="key"/> back to <paramref name="value"/> in the slice and in the store
    /// (SaveChoices, which applies it), with no pending change left. False when the row is not there.</summary>
    public bool RestoreChoice(string key, int value)
    {
        if (!loaded) return false;
        int i = FindChoice(key);
        if (i < 0 || !choiceShown[i] || choices[i].IsDynamicString) return false;
        bool differs = choiceStored[i] != value;
        choiceValues[i] = choiceStored[i] = value;
        if (differs) store.SaveChoices(new[] { new KeyValuePair<string, int>(key, value) });
        return true;
    }

    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key)
    {
        Load();
        int bi = FindBool(key);
        if (bi >= 0) return locks[bi];
        int ii = FindInt(key);
        if (ii >= 0) return intLocks[ii];
        int si = FindSlider(key);
        if (si >= 0) return sliderLocks[si];
        int ci = FindChoice(key);
        if (ci >= 0) return choiceLocks[ci];
        throw new ArgumentException($"no option '{key}' on tab {Tab}");
    }

    int FindBool(string key)
    {
        for (int i = 0; i < bools.Length; i++) if (bools[i].Key == key) return i;
        return -1;
    }

    int FindInt(string key)
    {
        for (int i = 0; i < ints.Length; i++) if (ints[i].Key == key) return i;
        return -1;
    }

    int FindSlider(string key)
    {
        for (int i = 0; i < sliders.Length; i++) if (sliders[i].Key == key) return i;
        return -1;
    }

    int FindChoice(string key)
    {
        for (int i = 0; i < choices.Length; i++) if (choices[i].Key == key) return i;
        return -1;
    }

    int IndexOfBool(string key) { int i = FindBool(key); return i >= 0 ? i : throw new ArgumentException($"no bool option '{key}' on tab {Tab}"); }
    int IndexOfInt(string key) { int i = FindInt(key); return i >= 0 ? i : throw new ArgumentException($"no int option '{key}' on tab {Tab}"); }
    int IndexOfSlider(string key) { int i = FindSlider(key); return i >= 0 ? i : throw new ArgumentException($"no slider option '{key}' on tab {Tab}"); }
    int IndexOfChoice(string key) { int i = FindChoice(key); return i >= 0 ? i : throw new ArgumentException($"no choice option '{key}' on tab {Tab}"); }

    static int IndexOfDynamicValue(IReadOnlyList<(string Value, string Label)> items, string value)
    {
        if (items == null) return 0;
        for (int j = 0; j < items.Count; j++)
            if (string.Equals(items[j].Value, value, StringComparison.OrdinalIgnoreCase)) return j;
        return 0;
    }

    static bool HasChoiceValue(IReadOnlyList<(string Label, int Index)> rows, int value)
    {
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Index == value) return true;
        return false;
    }

    void Load()
    {
        if (loaded) return;
        EnsureLayout();
        for (int i = 0; i < bools.Length; i++)
        {
            if (!shown[i]) continue;   // no row: never read, never written
            stored[i] = values[i] = store.Get(bools[i].Key);
            locks[i] = store.Lock(bools[i].Key);
        }
        for (int i = 0; i < sliders.Length; i++)
        {
            if (!sliderShown[i]) continue;
            var s = sliders[i];
            sliderStored[i] = sliderValues[i] = HdrDisplay.Snap(store.GetNumber(s.Key), s.Min, s.Max, s.Step, s.Default);
            sliderLocks[i] = store.Lock(s.Key);
        }
        for (int i = 0; i < ints.Length; i++)
        {
            if (!intShown[i]) continue;
            intStored[i] = intValues[i] = store.GetInt(ints[i].Key);
            intLocks[i] = store.Lock(ints[i].Key);
        }
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = choices[i];
            choiceLocks[i] = store.Lock(c.Key);
            if (c.IsDynamicInt)
            {
                var rows = store.Choices(c.Key) ?? choiceLists[i];
                int saved = store.GetChoice(c.Key);
                if (rows != null && saved >= 0 && !HasChoiceValue(rows, saved))
                {
                    var withSaved = new List<(string Label, int Index)>(rows.Count + 1);
                    withSaved.AddRange(rows);
                    withSaved.Add(($"Monitor {saved + 1} (Disconnected)", saved));
                    rows = withSaved;
                }
                choiceLists[i] = rows;
                choiceStored[i] = choiceValues[i] = saved;
            }
            else if (c.IsDynamicString)
            {
                string v = store.GetChoiceValue(c.Key);
                if (string.IsNullOrEmpty(v)) v = c.DefaultStringValue;
                choiceStringStored[i] = choiceStringValues[i] = v;
                var items = store.ChoicesOf(c.Key);
                if (items is { Count: > 0 } && !HasStringValue(items, v))
                {
                    // the stored one is not there now (a voice removed, or not listed yet): its row stays, so opening the tab and
                    // pressing OK keeps it
                    var withStored = new List<(string Value, string Label)>(items.Count + 1);
                    withStored.AddRange(items);
                    withStored.Add((v, $"{v} (not installed)"));
                    items = withStored;
                }
                choiceItems[i] = items;
                choiceStored[i] = choiceValues[i] = IndexOfDynamicValue(choiceItems[i], v);
            }
            else
            {
                int v = store.GetChoice(c.Key);
                if ((uint)v >= (uint)c.Items.Length) v = c.DefaultValue;
                choiceStored[i] = choiceValues[i] = v;
            }
        }
        loaded = true;
    }

    /// <summary>Marks stored state stale on dialog reload (Open(0)), without reading the store until the tab fills.</summary>
    public void ResetLoaded() => loaded = false;

    static bool HasStringValue(IReadOnlyList<(string Value, string Label)> items, string value)
    {
        for (int i = 0; i < items.Count; i++)
            if (string.Equals(items[i].Value, value, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static int DropdownIndexOf(in ExperimentalOptionPage.IntOption o, int value)
    {
        if (o.Key == "frame_limit") return FrameLimiter.PresetIndexOf(value);
        if (o.Key == "bg_frame_limit") return FrameLimiter.BgPresetIndexOf(value);
        if (o.ChoiceValues != null)
            for (int i = 0; i < o.ChoiceValues.Length; i++)
                if (o.ChoiceValues[i] == value) return i;
        return 0;
    }

    static string FormatSliderValue(in ExperimentalOptionPage.IntOption o, int value) =>
        o.Unit == "deg" ? (value == 0 ? "Default" : (value > 0 ? "+" + value + " deg" : value + " deg"))
        : o.Unit == "0.1" ? RenderFilterOptions.FsrSharpnessConfigText(value)
        : string.IsNullOrEmpty(o.Unit) ? value.ToString() : value + o.Unit;

    /// <summary>An integer slider's label with its value ("Scroll speed: 3").</summary>
    public static string IntSliderLabelText(in ExperimentalOptionPage.IntOption o, int value) =>
        OptionText.Slider(o.Key, o.Label, FormatSliderValue(o, value));

    public void FillControls(IOptionTab tab)
    {
        Load();
        for (int i = 0; i < bools.Length; i++)
        {
            if (!shown[i]) continue;
            var o = bools[i];
            tab.SetSelected(o.Control, values[i]);
            tab.SetEnabled(o.Control, locks[i] == null);
            tab.SetText(ExperimentalOptionPage.NoteName(o.Control), locks[i] ?? "");
        }
        for (int i = 0; i < sliders.Length; i++)
        {
            if (!sliderShown[i]) continue;
            var s = sliders[i];
            tab.SetRange(s.Control, s.Min, s.Max);
            tab.SetValue(s.Control, sliderValues[i]);
            tab.SetEnabled(s.Control, sliderLocks[i] == null);
            tab.SetText(ExperimentalOptionPage.LabelName(s.Control), ExperimentalOptionPage.SliderLabelText(s, sliderValues[i]));
            tab.SetText(ExperimentalOptionPage.NoteName(s.Control), sliderLocks[i] ?? "");
        }
        for (int i = 0; i < ints.Length; i++)
        {
            if (!intShown[i]) continue;
            var o = ints[i];
            bool enabled = intLocks[i] == null;
            if (o.Kind == ExperimentalOptionPage.IntKind.Dropdown)
            {
                int idx = DropdownIndexOf(o, intValues[i]);
                tab.SetSelectedIndex(o.Control, idx);
                tab.SetEnabled(o.Control, enabled);
                if (o.CustomControl != null)
                {
                    tab.SetText(o.CustomControl, intValues[i] > 0 ? intValues[i].ToString() : "");
                    tab.SetEnabled(o.CustomControl, enabled);
                }
            }
            else
            {
                tab.SetRange(o.Control, o.Min, o.Max);
                tab.SetValue(o.Control, intValues[i]);
                tab.SetEnabled(o.Control, enabled);
                tab.SetText(ExperimentalOptionPage.LabelName(o.Control), IntSliderLabelText(o, intValues[i]));
            }
            tab.SetText(ExperimentalOptionPage.NoteName(o.Control), intLocks[i] ?? "");
        }
        tab.TakeOwnSliderChanged();
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = choices[i];
            if (c.IsDynamicInt)
            {
                var rows = choiceLists[i];
                if (rows != null && tab.SetItemRows(c.Control, rows))
                {
                    tab.SetMenuRowCount(c.Control, Math.Min(rows.Count, 6));
                    int sel = 0;
                    for (int r = 0; r < rows.Count; r++)
                        if (rows[r].Index == choiceValues[i]) { sel = r; break; }
                    tab.SetSelectedIndex(c.Control, sel);
                }
                tab.SetEnabled(c.Control, choiceLocks[i] == null);
                tab.SetText(ExperimentalOptionPage.NoteName(c.Control), choiceLocks[i] ?? "");
            }
            else if (c.IsDynamicString)
            {
                var items = choiceItems[i];
                int count = items?.Count ?? 0;
                if (count > 0)
                {
                    var rows = new (string Label, int Index)[count];
                    int sel = 0;
                    for (int j = 0; j < count; j++)
                    {
                        rows[j] = (items[j].Label, j);
                        if (string.Equals(items[j].Value, choiceStringValues[i], StringComparison.OrdinalIgnoreCase)) sel = j;
                    }
                    choiceValues[i] = sel;
                    tab.SetItemRows(c.Control, rows);
                    tab.SetMenuRowCount(c.Control, Math.Min(count, 6));
                    tab.SetSelectedIndex(c.Control, sel);
                }
                tab.SetEnabled(c.Control, choiceLocks[i] == null && count > 0);
                tab.SetText(ExperimentalOptionPage.NoteName(c.Control), choiceLocks[i] ?? "");
            }
            else
            {
                tab.SetSelectedIndex(c.Control, choiceValues[i]);
                tab.SetEnabled(c.Control, choiceLocks[i] == null);
                tab.SetText(ExperimentalOptionPage.NoteName(c.Control), choiceLocks[i] ?? "");
            }
        }
        SyncDependents(tab);
    }

    public void ReadControls(IOptionTab tab)
    {
        if (!loaded) return;
        for (int i = 0; i < bools.Length; i++)
            if (shown[i] && locks[i] == null && tab.IsSelected(bools[i].Control) is bool on) values[i] = on;
        SyncSliders(tab);
        for (int i = 0; i < ints.Length; i++)
        {
            if (!intShown[i] || intLocks[i] != null) continue;
            var o = ints[i];
            if (o.Kind == ExperimentalOptionPage.IntKind.Dropdown)
            {
                if (tab.GetSelectedIndex(o.Control) is not int idx) continue;
                if (o.Key == "frame_limit")
                    intValues[i] = FrameLimiter.ForegroundFromControls(idx, o.CustomControl != null ? tab.GetText(o.CustomControl) : null, intValues[i]);
                else if (o.Key == "bg_frame_limit")
                    intValues[i] = FrameLimiter.BgFromIndex(idx);
                else if (o.ChoiceValues != null && (uint)idx < (uint)o.ChoiceValues.Length)
                    intValues[i] = o.ChoiceValues[idx];
            }
        }
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = choices[i];
            if (c.IsDynamicInt)
            {
                if (tab.GetSelectedItemIndex(c.Control) is int val) choiceValues[i] = val;
            }
            else if (c.IsDynamicString)
            {
                var items = choiceItems[i];
                if (items != null && items.Count > 0 && tab.GetSelectedIndex(c.Control) is int idx && idx >= 0 && idx < items.Count)
                {
                    choiceValues[i] = idx;
                    choiceStringValues[i] = items[idx].Value;
                }
            }
            else if (tab.GetSelectedIndex(c.Control) is int idx && (uint)idx < (uint)c.Items.Length)
            {
                choiceValues[i] = idx;
            }
        }
    }

    /// <summary>Refreshes the slider labels' values live while the player drags a thumb (0 allocations when idle), and the
    /// rows that depend on a dropdown when one of its entries is picked.</summary>
    public void Update(IOptionTab tab, bool isCurrentTab)
    {
        if (!isCurrentTab || !loaded || !tab.TakeOwnSliderChanged()) return;
        SyncSliders(tab);
        SyncDependents(tab);
    }

    /// <summary>A custom value's field shows only while its dropdown stands on the entry after the presets (Custom), and then
    /// never empty: with no value of its own yet it starts with the one that entry would save.</summary>
    void SyncCustomFields(IOptionTab tab)
    {
        for (int i = 0; i < ints.Length; i++)
        {
            var o = ints[i];
            if (o.CustomControl == null || !intShown[i]) continue;
            bool custom = tab.GetSelectedIndex(o.Control) is int idx && idx >= o.ChoiceValues.Length;
            if (custom && string.IsNullOrEmpty(tab.GetText(o.CustomControl)))
                tab.SetText(o.CustomControl, FrameLimiter.ForegroundFromControls(FrameLimiter.CustomPresetIndex, null, intValues[i]).ToString());
            tab.SetClipShown(o.CustomControl, custom);
        }
    }

    /// <summary>The FSR sharpness slider only does something while FSR 1 runs: it is greyed out while the FSR dropdown shows
    /// Off (a lock on the row, such as path tracing, keeps it greyed).</summary>
    void SyncDependents(IOptionTab tab)
    {
        SyncCustomFields(tab);
        int f = -1, sh = -1;
        for (int i = 0; i < choices.Length; i++) if (choices[i].Key == "fsr") f = i;
        for (int i = 0; i < ints.Length; i++) if (ints[i].Key == "fsr_sharpness") sh = i;
        if (f < 0 || sh < 0 || !choiceShown[f] || !intShown[sh]) return;
        string value = choiceStringValues[f];
        var items = choiceItems[f];
        if (items != null && tab.GetSelectedIndex(choices[f].Control) is int idx && idx >= 0 && idx < items.Count)
            value = items[idx].Value;
        bool fsrOn = FsrScaling.IsOn(FsrScaling.Parse(value, out _));
        tab.SetEnabled(ints[sh].Control, intLocks[sh] == null && fsrOn);
    }

    void SyncSliders(IOptionTab tab)
    {
        for (int i = 0; i < sliders.Length; i++)
        {
            if (!sliderShown[i] || sliderLocks[i] != null) continue;
            var s = sliders[i];
            if (tab.GetValue(s.Control) is float v)
            {
                float snapped = HdrDisplay.Snap(v, s.Min, s.Max, s.Step, s.Default);
                if (snapped != sliderValues[i])
                {
                    sliderValues[i] = snapped;
                    tab.SetText(ExperimentalOptionPage.LabelName(s.Control), ExperimentalOptionPage.SliderLabelText(s, snapped));
                }
            }
        }
        for (int i = 0; i < ints.Length; i++)
        {
            if (!intShown[i] || intLocks[i] != null || ints[i].Kind != ExperimentalOptionPage.IntKind.Slider) continue;
            var o = ints[i];
            if (tab.GetValue(o.Control) is float v)
            {
                int rounded = (int)MathF.Round(v);
                if (o.Step > 1) rounded = o.Min + (int)MathF.Round((rounded - o.Min) / (float)o.Step) * o.Step;
                int clamped = Math.Clamp(rounded, o.Min, o.Max);
                if (clamped != intValues[i])
                {
                    intValues[i] = clamped;
                    tab.SetText(ExperimentalOptionPage.LabelName(o.Control), IntSliderLabelText(o, clamped));
                }
            }
        }
    }

    public int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < bools.Length; i++)
            if (shown[i] && values[i] != stored[i]) return 1;
        for (int i = 0; i < sliders.Length; i++)
            if (sliderShown[i] && sliderValues[i] != sliderStored[i]) return 1;
        for (int i = 0; i < ints.Length; i++)
            if (intShown[i] && intValues[i] != intStored[i]) return 1;
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            if (choices[i].IsDynamicString)
            {
                if (!string.Equals(choiceStringValues[i], choiceStringStored[i], StringComparison.OrdinalIgnoreCase)) return 1;
            }
            else if (choiceValues[i] != choiceStored[i]) return 1;
        }
        return 0;
    }

    public void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(sliderStored, sliderValues, sliderValues.Length);
        Array.Copy(intStored, intValues, intValues.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
        Array.Copy(choiceStringStored, choiceStringValues, choiceStringValues.Length);
    }

    /// <summary>A number row's default. The idle frame cap's follows the handheld preset as its row stands now, so a reset of
    /// the whole tab, which switches the preset off, leaves the cap off too.</summary>
    int DefaultOf(ExperimentalOptionPage.IntOption o) =>
        o.Key == IdleFrameCap.Key && HandheldRowOn() ? HandheldPreset.IdleMinutes
        : int.TryParse(store.DeviceDefault(o.Key), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : o.Default;

    bool HandheldRowOn()
    {
        for (int i = 0; i < bools.Length; i++) if (bools[i].Key == HandheldPreset.Key) return values[i];
        return false;
    }

    /// <summary>Resets every shown unlocked row on this tab back to its default (without writing to the store until Save).</summary>
    public void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < bools.Length; i++)
            if (shown[i] && locks[i] == null) values[i] = store.DefaultOf(bools[i].Key);
        for (int i = 0; i < sliders.Length; i++)
            if (sliderShown[i] && sliderLocks[i] == null) sliderValues[i] = sliders[i].Default;
        for (int i = 0; i < ints.Length; i++)
            if (intShown[i] && intLocks[i] == null) intValues[i] = DefaultOf(ints[i]);
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = choices[i];
            if (c.IsDynamicString)
            {
                choiceStringValues[i] = store.DeviceDefault(c.Key) ?? c.DefaultStringValue;
                choiceValues[i] = IndexOfDynamicValue(choiceItems[i], choiceStringValues[i]);
            }
            else choiceValues[i] = c.DefaultValue;
        }
    }

    /// <summary>Resets the row of control <paramref name="control"/> (a check box, slider, dropdown or a dropdown's custom
    /// input) to its default, as Reset does for the whole tab: a pending change that OK or Apply keeps. False when the
    /// tab has no shown row of that control or the row is greyed.</summary>
    public bool ResetRow(string control)
    {
        if (string.IsNullOrEmpty(control)) return false;
        Load();
        for (int i = 0; i < bools.Length; i++)
        {
            if (bools[i].Control != control) continue;
            if (!shown[i] || locks[i] != null) return false;
            values[i] = store.DefaultOf(bools[i].Key);
            return true;
        }
        for (int i = 0; i < sliders.Length; i++)
        {
            if (sliders[i].Control != control) continue;
            if (!sliderShown[i] || sliderLocks[i] != null) return false;
            sliderValues[i] = sliders[i].Default;
            return true;
        }
        for (int i = 0; i < ints.Length; i++)
        {
            if (ints[i].Control != control && ints[i].CustomControl != control) continue;
            if (!intShown[i] || intLocks[i] != null) return false;
            intValues[i] = DefaultOf(ints[i]);
            return true;
        }
        for (int i = 0; i < choices.Length; i++)
        {
            if (choices[i].Control != control) continue;
            if (!choiceShown[i] || choiceLocks[i] != null) return false;
            var c = choices[i];
            if (c.IsDynamicString)
            {
                choiceStringValues[i] = store.DeviceDefault(c.Key) ?? c.DefaultStringValue;
                choiceValues[i] = IndexOfDynamicValue(choiceItems[i], choiceStringValues[i]);
            }
            else choiceValues[i] = c.DefaultValue;
            return true;
        }
        return false;
    }

    /// <summary>A row the player sets: a check box, slider or dropdown.</summary>
    public static bool IsValueRow(OwnRowKind kind) =>
        kind == OwnRowKind.Check || kind == OwnRowKind.Slider || kind == OwnRowKind.Choice;

    /// <summary>Handles clicks on action buttons placed on this tab (<c>OnOwnAction</c>).</summary>
    public int OnMovieCall(string method, object[] args)
    {
        var activeActions = ActiveActions;
        if (activeActions.Length > 0 && string.Equals(method, "OnOwnAction", StringComparison.OrdinalIgnoreCase)
            && args != null && args.Length > 0)
        {
            string name = args[0]?.ToString() ?? "";
            for (int i = 0; i < activeActions.Length; i++)
            {
                if (string.Equals(activeActions[i].Control, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(activeActions[i].Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (!ActionAvailable(activeActions[i].Key)) return 0;
                    store.InvokeAction(activeActions[i].Key);
                    return 1;
                }
            }
        }
        return 0;
    }

    /// <summary>OK / Apply: stores only changed unlocked rows of this tab; unchanged ones are never written. The latest
    /// a stored change takes effect is kept for <see cref="TakeSavedApplies"/>.</summary>
    public void Save()
    {
        if (!loaded) return;
        List<KeyValuePair<string, bool>> changed = null;
        for (int i = 0; i < bools.Length; i++)
            if (shown[i] && locks[i] == null && values[i] != stored[i])
            {
                (changed ??= new()).Add(new(bools[i].Key, values[i]));
                if (bools[i].Applies > savedApplies) savedApplies = bools[i].Applies;
            }
        List<KeyValuePair<string, int>> changedInts = null;
        for (int i = 0; i < ints.Length; i++)
            if (intShown[i] && intLocks[i] == null && intValues[i] != intStored[i])
                (changedInts ??= new()).Add(new(ints[i].Key, intValues[i]));
        if (changed != null)
        {
            reload |= HandheldPreset.In(changed);
            store.Save(changed);
            Array.Copy(values, stored, values.Length);
        }
        List<KeyValuePair<string, float>> changedNumbers = null;
        for (int i = 0; i < sliders.Length; i++)
            if (sliderShown[i] && sliderLocks[i] == null && sliderValues[i] != sliderStored[i])
                (changedNumbers ??= new()).Add(new(sliders[i].Key, sliderValues[i]));
        if (changedNumbers != null)
        {
            store.SaveNumbers(changedNumbers);
            Array.Copy(sliderValues, sliderStored, sliderValues.Length);
        }
        if (changedInts != null)
        {
            store.SaveInts(changedInts);
            Array.Copy(intValues, intStored, intValues.Length);
        }
        List<KeyValuePair<string, int>> changedChoices = null;
        List<KeyValuePair<string, string>> changedStringChoices = null;
        for (int i = 0; i < choices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = choices[i];
            if (c.IsDynamicString)
            {
                if (!string.Equals(choiceStringValues[i], choiceStringStored[i], StringComparison.OrdinalIgnoreCase))
                    (changedStringChoices ??= new()).Add(new(c.Key, choiceStringValues[i]));
            }
            else if (choiceValues[i] != choiceStored[i])
            {
                (changedChoices ??= new()).Add(new(c.Key, choiceValues[i]));
            }
        }
        if (changedChoices != null)
        {
            store.SaveChoices(changedChoices);
            for (int i = 0; i < choices.Length; i++)
                if (!choices[i].IsDynamicString) choiceStored[i] = choiceValues[i];
        }
        if (changedStringChoices != null)
        {
            store.SaveChoiceValues(changedStringChoices);
            for (int i = 0; i < choices.Length; i++)
                if (choices[i].IsDynamicString)
                {
                    choiceStringStored[i] = choiceStringValues[i];
                    choiceStored[i] = choiceValues[i];
                }
        }
    }
}

/// <summary>
/// The Experimental page and central catalog of our port-added options (all defaulting to original client behaviour).
/// Settings that belong on an original client tab (Graphics, Sound, Camera, Interface, Battle, Community) are attached
/// to that tab as an <see cref="OwnOptionSlice"/> when this page is added to <see cref="GameOptionDialog.AddOwnPage"/>;
/// the Experimental tab itself keeps only the experimental path-tracing options. Every value lives in the game's
/// settings (<see cref="IExperimentalStore"/>); nothing here touches the client's option file. Each tab reads the store
/// lazily when that tab is first filled, not when the dialog opens.
/// </summary>
public static class ExperimentalOptionPage
{
    /// <summary>The first key of our own pages (the client's keys end at 16).</summary>
    public const int Key = 17;

    /// <summary>Every options tab that carries port-added rows (original client tabs + ours).</summary>
    public static readonly OwnOptionTab[] AllTabs =
    {
        OwnOptionTab.Camera,
        OwnOptionTab.Interface,
        OwnOptionTab.Battle,
        OwnOptionTab.Community,
        OwnOptionTab.Graphics,
        OwnOptionTab.Sound,
        OwnOptionTab.GamePad,
        OwnOptionTab.Accessibility,
        OwnOptionTab.SoundOutput,
        OwnOptionTab.Movement,
        OwnOptionTab.Combat,
        OwnOptionTab.Windows,
        OwnOptionTab.Chat,
        OwnOptionTab.Notifications,
        OwnOptionTab.Privacy,
        OwnOptionTab.Screenshots,
        OwnOptionTab.Housing,
        OwnOptionTab.Backup,
        OwnOptionTab.Performance,
        OwnOptionTab.HdrMonitor,
        OwnOptionTab.Lighting,
        OwnOptionTab.Touch,
    };

    /// <summary>When a saved change takes effect: at once, on the next map (the field reads it when it builds), or after a
    /// restart (read once at start). OK / Apply says so for the last two (<see cref="GameOptionDialog.SaveAll"/>).</summary>
    public enum OptionApplies { Now, NextMap, Restart }

    /// <summary>A check-box choice: its settings key, check box control name, label, note, Reset default and when a change
    /// takes effect.</summary>
    public readonly record struct Option(string Key, string Control, string Label, string Note, bool Default = false,
        OptionApplies Applies = OptionApplies.Now);

    /// <summary>An action button (invokes <see cref="IExperimentalStore.InvokeAction"/> when clicked).</summary>
    public readonly record struct ActionItem(string Key, string Control, string Label, string Note);

    /// <summary>Action buttons grouped under their owning tab and section header.</summary>
    public static readonly (OwnOptionTab Tab, string Header, ActionItem[] Items)[] ActionSections = ActionSections1();

    // ActionSections in a method of its own: a static constructor with every table of this class has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static (OwnOptionTab Tab, string Header, ActionItem[] Items)[] ActionSections1() => new (OwnOptionTab Tab, string Header, ActionItem[] Items)[]
    {
        (OwnOptionTab.Backup, "Backup & Support", new[]
        {
            new ActionItem("export_settings", "m_exportSettings", "Export settings...",
                "Save keybinds, UI layout, options and settings.cfg."),
            new ActionItem("import_settings", "m_importSettings", "Import settings...",
                "Restore backup after saving a copy of current files."),
            new ActionItem("settings_profiles", "m_settingsProfiles", "Settings profiles...",
                "Save, load and remove named sets of settings."),
            new ActionItem("bug_report_copy", "m_bugReportCopy", "Copy info for a bug report",
                "Version, system and display; no names or paths."),
            new ActionItem("open_log_folder", "m_openLogFolder", "Open log folder",
                "Opens the folder with the game's log files."),
            new ActionItem("quick_setup", "m_quickSetup", "Quick setup",
                "Display, controls and text size in three short pages."),
            new ActionItem("whats_new", "m_whatsNew", "What's new",
                "What has changed in the last versions."),
        }),
        (OwnOptionTab.Screenshots, "Screenshots", new[]
        {
            new ActionItem("open_screenshot_folder", "m_openScreenshotFolder", "Open screenshot folder",
                "Opens the folder screenshots are saved to."),
        }),
        (OwnOptionTab.Housing, "Housing", new[]
        {
            new ActionItem("export_house_layout", "m_exportHouseLayout", "Export house layout...",
                "Save the cubes of the house you are in to a file."),
            new ActionItem("import_house_layout", "m_importHouseLayout", "Import house layout...",
                "Show a saved layout as a plan in your house."),
            new ActionItem("clear_house_layout", "m_clearHouseLayout", "Clear house layout plan",
                "Remove the plan's guide cubes."),
        }),
        (OwnOptionTab.Windows, "Windows", new[]
        {
            new ActionItem("map_pins", "m_mapPins", "Map pins...",
                "Your own marks on the minimap of this map."),
        }),
        (OwnOptionTab.GamePad, "Gamepad", new[]
        {
            new ActionItem(PadKeysAction, PadKeysControl, "Pad buttons...",
                "Opens the game pad's key settings."),
        }),
    };

    /// <summary>The Backup & Support buttons and the screenshot folder button (settings backup, bug report, folders, setup):
    /// the ones lobby Simple Mode shows on Graphics, where the Game pages are not reachable.</summary>
    public static readonly ActionItem[] BackupActions = LobbyActions();

    static ActionItem[] LobbyActions()
    {
        int n = 0;
        for (int i = 0; i < ActionSections.Length; i++) if (IsBackupSection(i)) n += ActionSections[i].Items.Length;
        var all = new ActionItem[n];
        // in the order they had in the one Client section: export, import, bug report, screenshot folder, log folder, setup
        string[] order = { "export_settings", "import_settings", "settings_profiles", "bug_report_copy", "open_screenshot_folder", "open_log_folder", "quick_setup", "whats_new" };
        n = 0;
        for (int k = 0; k < order.Length; k++)
            for (int i = 0; i < ActionSections.Length; i++)
                if (IsBackupSection(i))
                    for (int j = 0; j < ActionSections[i].Items.Length; j++)
                        if (ActionSections[i].Items[j].Key == order[k]) all[n++] = ActionSections[i].Items[j];
        return n == all.Length ? all : throw new InvalidOperationException("a lobby button is missing from the order");
    }

    /// <summary>The settings backup buttons; in lobby Simple Mode they come first on Graphics, then the support buttons,
    /// quick setup last.</summary>
    public static bool IsBackupAction(string key) => key is "export_settings" or "import_settings" or "settings_profiles";

    /// <summary>The lobby Graphics place of lobby button <paramref name="key"/>: 0 settings backup, 1 bug report, 2 setup.</summary>
    public static int LobbyPass(string key) => IsBackupAction(key) ? 0 : key is "quick_setup" or "whats_new" ? 2 : 1;
    const int LobbyPasses = 3;

    /// <summary>The lobby buttons (<see cref="BackupActions"/>): lobby Simple Mode moves these, and only these, to Graphics.
    /// The other action buttons (house layout, pad buttons) are on their own tabs only.</summary>
    public static ActionItem[] Actions => BackupActions;

    /// <summary>Every action button across all tabs (the key lookups).</summary>
    static readonly ActionItem[] AllActionItems = FlattenActions();

    /// <summary>Every action button across all tabs (backup, house layout, pad buttons), for the guards that check each one.</summary>
    public static IReadOnlyList<ActionItem> AllActions => AllActionItems;

    /// <summary>The Controller section's button that opens the game pad key page (<see cref="CameraOptionPage"/>).</summary>
    public const string PadKeysAction = "pad_keys", PadKeysControl = "m_padKeys";

    /// <summary>A float slider choice: its settings key, slider control, label, note, range, snap step, default and unit.</summary>
    public readonly record struct SliderOption(string Key, string Control, string Label, string Note,
        float Min, float Max, float Step, float Default, string Unit);

    /// <summary>Kind of integer control.</summary>
    public enum IntKind { Dropdown, Slider }

    /// <summary>An integer choice (dropdown or slider), with optional companion custom text input.</summary>
    public readonly record struct IntOption(
        string Key, string Control, string Label, string Note, IntKind Kind, int Default,
        string[] Choices = null, int[] ChoiceValues = null, string CustomControl = null,
        int Min = 0, int Max = 0, int Step = 1, string Unit = "");

    /// <summary>One entry inside a section: either a boolean check box or an integer control.</summary>
    public readonly record struct SectionItem(Option? Bool, IntOption? Int);

    static SectionItem B(string key, string control, string label, string note, bool def = false,
        OptionApplies applies = OptionApplies.Now) =>
        new(new Option(key, control, label, note, def, applies), null);
    static SectionItem Drop(string key, string control, string label, string note, int def, string[] choices, int[] values, string customControl = null) =>
        new(null, new IntOption(key, control, label, note, IntKind.Dropdown, def, choices, values, customControl));
    static SectionItem Slide(string key, string control, string label, string note, int def, int min, int max, int step, string unit = "") =>
        new(null, new IntOption(key, control, label, note, IntKind.Slider, def, Min: min, Max: max, Step: step, Unit: unit));

    /// <summary>A multi-value dropdown choice: its settings key, dropdown control, label, note, and either static
    /// <paramref name="Items"/> (index 0 = default, stored by index), dynamic int rows from
    /// <see cref="IExperimentalStore.Choices"/> (<see cref="DefaultValue"/>), or dynamic string rows from
    /// <see cref="IExperimentalStore.ChoicesOf"/> (<see cref="DefaultStringValue"/>).</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, string[] Items, int DefaultValue = 0, string DefaultStringValue = null, bool Leading = false)
    {
        public ChoiceOption(string key, string control, string label, string note, string[] items, string defaultStringValue)
            : this(key, control, label, note, items, 0, defaultStringValue) { }
        /// <summary>A dynamic string choice drawn before the check boxes and sliders of its section (the row it replaced was first there).</summary>
        public static ChoiceOption First(string key, string control, string label, string note, string defaultStringValue)
            => new(key, control, label, note, null, 0, defaultStringValue, true);
        /// <summary>True when dropdown rows come dynamically from <see cref="IExperimentalStore.Choices"/> (int values).</summary>
        public bool IsDynamicInt => Items == null && DefaultStringValue == null;
        /// <summary>True when dropdown rows come dynamically from <see cref="IExperimentalStore.ChoicesOf"/> (string values).</summary>
        public bool IsDynamicString => Items == null && DefaultStringValue != null;
        /// <summary>True when dropdown rows are supplied dynamically by the store.</summary>
        public bool IsDynamic => Items == null;
    }

    // empty arrays of this assembly's record structs, not Array.Empty: its instantiation over them is not in any
    // precompiled image, so each one was JIT-compiled (declared before the tables below, which use them in their init)
    static readonly SectionItem[] NoItems = new SectionItem[0];
    static readonly ChoiceOption[] NoChoices = new ChoiceOption[0];
    internal static readonly ActionItem[] NoActions = new ActionItem[0];

    /// <summary>All port-added sections in display order inside each owning tab. Empty <c>Items</c> sections hold
    /// choices/sliders/actions defined in <see cref="ChoiceSections"/>, <see cref="SectionSliders"/> or
    /// <see cref="ActionSections"/> under the same <c>(Tab, Header)</c>.</summary>
    public static readonly (OwnOptionTab Tab, string Header, SectionItem[] Items)[] PageSections = [.. PageSections1(), .. PageSections2(), .. PageSections3(), .. PageSections4()];

    // PageSections in 4 parts: one method with all of it has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static (OwnOptionTab Tab, string Header, SectionItem[] Items)[] PageSections1() => new (OwnOptionTab Tab, string Header, SectionItem[] Items)[]
    {
        // ---- Graphics: Basic Settings (GraphicOptionPage) ----
        (OwnOptionTab.Graphics, "Frame rate", new[]
        {
            B("frame_rate_loss", "m_frameRateLoss", "Show packet loss on the frame rate meter",
                "Share of sent data that was resent. Applies at once.", def: true),
        }),
        (OwnOptionTab.Graphics, "Display", NoItems),
        // ---- Graphics: Performance, HDR Monitor, Lighting (own entries) ----
        (OwnOptionTab.Performance, "Frame rate", new[]
        {
            B(HandheldPreset.Key, "m_handheldPreset", "Handheld preset",
                "30 FPS, FSR, no lamp shadows. Off gives yours back."),
            Drop("frame_limit", "m_frameLimit", "Frame limit",
                "Foreground FPS cap (Custom 10-1000). Applies at once.",
                0, FrameLimiter.PresetLabels, FrameLimiter.Presets, "m_frameLimitCustom"),
            B("bg_frame_limit_on", "m_bgFrameLimitOn", "Limit frame rate in background",
                "Caps FPS when unfocused or minimized. Applies at once."),
            Drop("bg_frame_limit", "m_bgFrameLimit", "Background limit",
                "Background FPS cap (default 30). Applies at once.",
                FrameLimiter.DefaultBgFps, FrameLimiter.BgPresetLabels, FrameLimiter.BgPresets),
            Drop(IdleFrameCap.Key, "m_idleFrameCap", "Limit when idle",
                "15 FPS until the next input. Applies at once.",
                0, IdleFrameCap.Labels, IdleFrameCap.Minutes),
        }),
        (OwnOptionTab.Performance, "Quality", new[]
        {
            Slide("fsr_sharpness", "m_fsrSharpness", "FSR 1 sharpness",
                "0.0 sharpest to 2.0 softest. Applies at once.",
                RenderFilterOptions.DefaultFsrSharpnessSteps,
                RenderFilterOptions.MinFsrSharpnessSteps, RenderFilterOptions.MaxFsrSharpnessSteps, 1, "0.1"),
            Drop("anisotropic", "m_anisotropic", "Anisotropic filtering",
                "Texture filtering at shallow angles. Applies at once.",
                RenderFilterOptions.DefaultAnisotropic, RenderFilterOptions.AnisotropicLabels, RenderFilterOptions.AnisotropicValues),
            Drop("screen_aa", "m_screenAa", "Screen-space AA",
                "Post-process AA on the 3D view. Applies at once.",
                RenderFilterOptions.DefaultScreenAa, RenderFilterOptions.ScreenAaLabels, RenderFilterOptions.ScreenAaValues),
            Drop("view_distance", "m_viewDistance", "View distance",
                "Draws effects, tags and shadows further. Applies at once.",
                ViewDistanceOptions.DefaultPercent, ViewDistanceOptions.Labels, ViewDistanceOptions.Values),
        }),
        (OwnOptionTab.HdrMonitor, "HDR Monitor", new[]
        {
            B("hdr_output", "m_hdrOutput", "HDR monitor output",
                "Needs HDR display (Windows/Wayland). Applies at once."),
        }),
        (OwnOptionTab.Lighting, "Lighting", new[]
        {
            B("day_night", "m_dayNight", "Day and night cycle",
                "Time of day on towns and fields. Applies on the next map.", applies: OptionApplies.NextMap),
            B("rt_shadows", "m_rtShadows", "Ray traced shadows",
                "Traced sun shadows. Applies on the next map.", applies: OptionApplies.NextMap),
            B("rt_ao", "m_rtAo", "Ray traced ambient occlusion",
                "Traced shade in corners. Applies on the next map.", applies: OptionApplies.NextMap),
        }),
        (OwnOptionTab.Lighting, "Path Tracing", new[]
        {
            B("path_tracing", "m_pathTracing", "Path tracing",
                "Traced light, shadows and bounces. Applies after a restart.", applies: OptionApplies.Restart),
            B("pt_ray_reconstruction", "m_ptRayReconstruction", "DLSS Ray Reconstruction",
                "Your plugin denoises the trace. Applies on the next map.", applies: OptionApplies.NextMap),
            B("pt_rr_upscale", "m_ptRrUpscale", "Ray Reconstruction upscaling",
                "Needs Ray Reconstruction on. Applies on the next map.", applies: OptionApplies.NextMap),
            B("pt_effect_glow", "m_ptEffectGlow", "Effect glow lights",
                "Skill glows light the scene. Applies on the next map.", applies: OptionApplies.NextMap),
        }),
        // ---- Sound: Basic Settings (SoundOptionPage) and Output ----
        (OwnOptionTab.SoundOutput, "Output", new[]
        {
            B("audio_mono", "m_audioMono", "Mono audio",
                "Plays both channels in each ear. Applies at once."),
        }),
        (OwnOptionTab.Sound, "Background audio", new[]
        {
            Slide("bg_volume", "m_bgVolume", "Background volume",
                "Volume when unfocused (Play in background on). Live.",
                FrameLimiter.DefaultBgVolume, FrameLimiter.MinBgVolume, FrameLimiter.MaxBgVolume, 5, "%"),
        }),
        (OwnOptionTab.Sound, "Volume mix", new[]
        {
            Slide("combat_volume", "m_combatVolume", "Combat volume",
                "Skills, hits and monsters. Applies at once.",
                SoundMix.DefaultCombatVolume, SoundMix.MinCombatVolume, SoundMix.MaxCombatVolume, 5, "%"),
            Slide("other_volume", "m_otherVolume", "Other players' volume",
                "Their skills, hits, voices and instruments. Live.",
                SoundMix.DefaultOtherPlayersVolume, SoundMix.MinOtherPlayersVolume, SoundMix.MaxOtherPlayersVolume, 5, "%"),
            B(NightModeOptions.Key, "m_nightMode", "Night mode",
                "Softens loud hits so speech stays clear. Applies at once."),
            B(MasterLimiterOptions.Key, "m_masterLimiter", "Loud sound limiter",
                "Catches peaks before they crackle. Applies at once.", def: true),
            B(SoundCurve.Key, "m_softVolumeSteps", "Softer low volume steps",
                "Low steps play quieter, step 10 is unchanged. Applies at once."),
        }),
        (OwnOptionTab.Sound, "Music", new[]
        {
            B("music_short_pause", "m_musicShortPause", "Shorter pause between songs",
                "Skips the long silence between songs. Applies at once."),
        }),
    };
    static (OwnOptionTab Tab, string Header, SectionItem[] Items)[] PageSections2() => new (OwnOptionTab Tab, string Header, SectionItem[] Items)[]
    {
        (OwnOptionTab.SoundOutput, "Headphones", new[]
        {
            B("headphone_spatial_audio", "m_headphoneSpatialAudio", "Headphone spatial audio",
                "3D direction cues (HRTF). Applies at once."),
        }),
        // ---- Game: the client pages (Camera, Interface, Battle Text, Community) ----
        (OwnOptionTab.Camera, "Camera", new[]
        {
            Slide("camera_fov", "m_cameraFov", "Field of view",
                "Adjusts field camera FOV (0 = default). Applies at once.",
                CameraOptions.DefaultExtraFovDeg, CameraOptions.MinExtraFovDeg, CameraOptions.MaxExtraFovDeg, 5, "deg"),
            Slide("camera_zoom_max", "m_cameraZoomMax", "Max zoom-out",
                "Extends follow camera zoom-out range. Applies at once.",
                CameraOptions.DefaultZoomMaxPercent, CameraOptions.MinZoomMaxPercent, CameraOptions.MaxZoomMaxPercent, 25, "%"),
            B("quick_prop_fade", "m_quickPropFade", "Quick see-through props",
                "Props in front of you fade sooner. Applies at once.", def: true),
            B("smooth_camera_switch", "m_smoothCameraSwitch", "Smooth scene camera switches",
                "No edge flicker; boss framing blends. Applies at once.", def: true),
            B("smooth_camera_cuts", "m_smoothCameraCuts", "Ease out of scene cameras",
                "Camera glides back behind you in 0.3 s. Applies at once."),
            B("mount_glide_camera", "m_mountGlideCamera", "Mount and glide framing",
                "Wider view on tall mounts and gliding. Applies at once."),
            B("void_fall_fade", "m_voidFallFade", "Void fall fade",
                "Fade out over a fall off the map. Applies at once."),
            B("camera_smooth_collision", "m_cameraSmoothCollision", "Smooth wall collision",
                "Moves in at walls, keeps your zoom. Applies at once."),
            B("camera_smooth_follow", "m_cameraSmoothFollow", "Smooth follow",
                "Follows at an even pace, no jumps. Applies at once."),
            B("camera_zoom_no_stop", "m_cameraZoomNoStop", "Zoom out in one go",
                "No stop before the last zoom step. Applies at once."),
            Slide("camera_mouse_sensitivity", "m_cameraMouseSensitivity", "Mouse camera speed",
                "Wheel zoom and free camera look. Applies at once.",
                CameraSensitivity.DefaultPercent, CameraSensitivity.MinPercent, CameraSensitivity.MaxPercent, CameraSensitivity.StepPercent, "%"),
            B("camera_mouse_invert_y", "m_cameraMouseInvertY", "Invert mouse Y",
                "Free and photo camera look up and down. Applies at once."),
        }),
        (OwnOptionTab.Interface, "Display", new[]
        {
            Slide("ui_scale", "m_uiScale", "UI scale",
                "Scales crisp vector UI (100-200%). Applies at once.",
                GameOption.Interface.DefaultExperimentalScale,
                GameOption.Interface.MinExperimentalScale, GameOption.Interface.MaxExperimentalScale, 10, "%"),
            Drop("hud_max_aspect", "m_hudMaxAspect", "HUD aspect limit",
                "Centers HUD on 21:9/32:9 ultrawide. Applies at once.",
                0, CameraOptions.HudAspectLabels, CameraOptions.HudAspectValues),
            B("ui_native_res", "m_uiNativeRes", "Sharp UI at screen resolution",
                "Crisp text and icons in full window. Applies at once.", true),
            B("classic_system_banners", "m_classicSystemBanners", "Classic system banners",
                "Original banner timers and repeats. Applies at once."),
            B("menu_button_labels", "m_menuButtonLabels", "Show button labels",
                "Captions under menu buttons. Applies at once.", true),
            B("original_reward_toasts", "m_originalRewardToasts", "Original reward toasts",
                "Full-length toasts, no repeat count. Applies at once."),
            B("original_inventory", "m_originalInventory", "Original windows",
                "Bag, shop, skills, chat, npc talk, tooltips, minimap and more."),
            B("system_cursor", "m_systemCursor", "System cursor",
                "OS draws the game cursor (no lag). Applies at once."),
            Drop("cursor_size", "m_cursorSize", "Cursor size",
                "Game and system cursor size. Applies at once.",
                CursorSizeOptions.DefaultPercent, CursorSizeOptions.Labels, CursorSizeOptions.Percents),
        }),
        (OwnOptionTab.Battle, "Damage text", new[]
        {
            B("damage_number_spread", "m_damageNumberSpread", "Spread rapid damage numbers",
                "Alternates rapid hits left and right. Applies at once."),
            B("meso_pickup_sum", "m_mesoPickupSum", "Add up meso pickups",
                "Sums nearby meso pickups into one. Applies at once."),
        }),
        (OwnOptionTab.Community, "Trade", new[]
        {
            B("trade_summary", "m_tradeSummary", "Trade summary before confirm",
                "Shows what you give and get first. Applies at once.", def: true),
        }),
        // ---- Game: own entries ----
        (OwnOptionTab.Movement, "Movement", new[]
        {
            B("ground_snap", "m_groundSnap", "Stick to stairs and slopes",
                "Feet stay on steps running down. Applies at once.", true),
            B("ceiling_bump", "m_ceilingBump", "Bounce off low ceilings",
                "A jump under a ceiling falls at once. Applies at once.", false),
            B("stair_smooth", "m_stairSmooth", "Smooth stair steps",
                "Model and camera glide over steps. Applies at once.", true),
            B(MovementOptions.OppositeKeysLastWinsKey, "m_oppositeKeysLastWins", "Opposite keys: last pressed wins",
                "Left+right or up+down: newest key moves. Applies at once."),
            B(MovementOptions.CrispDiagonalReleaseKey, "m_crispDiagonalRelease", "Crisp diagonal release",
                "Skips 50 ms diagonal hold on release. Applies at once."),
            B("responsive_rope", "m_responsiveRope", "Responsive rope",
                "Turn at once; held Up takes a rope. Applies at once."),
        }),
        (OwnOptionTab.Combat, "Combat", new[]
        {
            B("original_hit_shake", "m_originalHitShake", "Original enemy hit-shake",
                "Original per-frame enemy jitter. Applies at once."),
            B("instant_hit_feedback", "m_instantHitFeedback", "Instant hit feedback",
                "Cosmetic local hit spark and flash. Applies at once."),
            B("buff_expiring_pulse", "m_buffExpiringPulse", "Expiring buff/debuff pulse",
                "Gently pulses icons under 3s left. Applies at once."),
            B("aoe_telegraph_projection", "m_aoeTelegraphProjection", "Projected enemy AoE telegraphs",
                "Project enemy AoEs on terrain. Applies at once."),
            B(CombatOptions.QuickslotUnusableCuesKey, "m_quickslotUnusableCues", "Distinct unusable quickslot cues",
                "Tints unusable slots by reason. Applies at once."),
            B(CombatOptions.InactiveBarCooldownsKey, "m_inactiveBarCooldowns", "Off-bar cooldown tracker",
                "Shows cooldowns from other pages. Applies at once."),
        }),
    };
    static (OwnOptionTab Tab, string Header, SectionItem[] Items)[] PageSections3() => new (OwnOptionTab Tab, string Header, SectionItem[] Items)[]
    {
        (OwnOptionTab.Combat, "Skill Effects", NoItems),
        (OwnOptionTab.Windows, "Windows", new[]
        {
            B("remember_utility_panels", "m_rememberUtilityPanels", "Remember utility panel state",
                "Keep DPS, quest guide and minimap state. Applies at once."),
            B("minimap_tab_toggle", "m_minimapTabToggle", "Toggle large minimap with Tab",
                "Tab toggles large map (Esc closes). Applies at once."),
            B("minimap_wheel_zoom", "m_minimapWheelZoom", "Mouse wheel zooms minimap",
                "Wheel zooms map (Shift+Wheel resizes). Applies at once."),
            B("window_edge_snap", "m_windowEdgeSnap", "Window edge snapping",
                "Windows snap to edges (Alt off). Applies at once."),
            B("world_map_zoom_glide", "m_worldMapZoomGlide", "World map zoom animation",
                "Glide between world map zoom levels. Applies at once.", def: true),
            B("msgbox_close_fade", "m_msgboxCloseFade", "Message box close fade",
                "Boxes fade out as they close. Applies at once.", true),
            B("msgbox_key_hints", "m_msgboxKeyHints", "Message box key hints",
                "Buttons show [Enter] or [Esc]. Applies at once."),
            Drop("tooltip_delay", "m_tooltipDelay", "Tooltip delay",
                "How long tooltips wait to show. Applies at once.",
                0, new[] { "Classic", "Instant", "Smooth" }, new[] { 0, 1, 2 }),
        }),
        (OwnOptionTab.Windows, "NPC Talk", new[]
        {
            B("talk_single_click", "m_talkSingleClick", "Single-click talk choices",
                "One click picks a talk choice. Applies at once."),
            B("talk_fast", "m_talkFast", "Fast NPC talk",
                "Faster talk; hold key through pages. Applies at once."),
        }),
        (OwnOptionTab.Chat, "Chat", new[]
        {
            B("chat_timestamps", "m_chatTimestamps", "Chat timestamps",
                "Show local [HH:MM] time on chat lines. Applies at once."),
            B("chat_timestamp_seconds", "m_chatTimestampSeconds", "Chat timestamps with seconds",
                "Show [HH:MM:SS] when timestamps are on. Applies at once."),
            B("chat_copy", "m_chatCopy", "Copy chat lines",
                "Right-click chat lines or names to copy. Applies at once."),
            B("chat_log_file", "m_chatLogFile", "Save chat log to file",
                "Write chat to disk (user://chatlogs). Applies at once."),
            B("chat_web_links", "m_chatWebLinks", "Clickable web links",
                "Chat URLs ask before opening. Applies at once.", def: true),
            Drop("chat_name_mark", "m_chatNameMark", "Own name in chat",
                "Marks your name in others' lines. Applies at once.",
                1, new[] { "Off", "Name", "Whole line" }, new[] { 0, 1, 2 }),
        }),
        (OwnOptionTab.Notifications, "Notifications", new[]
        {
            B("alert_flash", "m_alertFlash", "Flash taskbar when tabbed out",
                "Flashes the taskbar when unfocused. Applies at once.", def: false),
            B("alert_desktop", "m_alertDesktop", "Desktop notification when tabbed out",
                "Shows an OS notice when unfocused. Applies at once.", def: false),
        }),
        (OwnOptionTab.Notifications, "Alert On", new[]
        {
            B("alert_whisper", "m_alertWhisper", "Alert on whisper",
                "Alerts on incoming whispers. Applies at once.", def: true),
            B("alert_party_invite", "m_alertPartyInvite", "Alert on party invite",
                "Alerts on party invitations. Applies at once.", def: true),
            B("alert_trade_request", "m_alertTradeRequest", "Alert on trade request",
                "Alerts on incoming trade requests. Applies at once.", def: true),
            B("alert_ready_check", "m_alertReadyCheck", "Alert on ready check",
                "Alerts on party or dungeon ready checks. Applies at once.", def: true),
            B("alert_guild_invite", "m_alertGuildInvite", "Alert on guild invite",
                "Alerts on guild invitations. Applies at once.", def: true),
            B("alert_own_death", "m_alertOwnDeath", "Alert on own death",
                "Alerts when your character dies. Applies at once.", def: true),
            B("alert_chat_name", "m_alertChatName", "Alert on own name in chat",
                "Flashes the taskbar for your name. Applies at once.", def: true),
        }),
        (OwnOptionTab.Privacy, "Privacy", new[]
        {
            B("streamer_mode", "m_streamerMode", "Streamer mode",
                "Hides names, whispers, guild and server. Applies at once.", def: false),
            B("discord_presence", "m_discordPresence", "Discord Rich Presence",
                "Show status, level and job in Discord. Applies at once."),
            B("discord_hide_map", "m_discordHideMap", "Hide map name in Discord",
                "Hide map and dungeon names in Discord. Applies at once."),
        }),
        (OwnOptionTab.Screenshots, "Screenshots", new[]
        {
            B("screenshot_png", "m_screenshotPng", "Lossless PNG screenshots",
                "Saves PNG instead of JPEG. Applies at once."),
            B("screenshot_details", "m_screenshotDetails", "Map and channel in screenshots",
                "Saves map, channel and time in the file. Applies at once."),
            B("screenshot_map_name", "m_screenshotMapName", "Map name in screenshot file names",
                "Adds the map name to the file name. Applies at once."),
            B("screenshot_shift_no_ui", "m_screenshotShiftNoUi", "Shift+screenshot key hides UI",
                "Scene only; noisier with path tracing. Applies at once.", def: true),
        }),
        (OwnOptionTab.Housing, "Housing", NoItems),
        (OwnOptionTab.Backup, "Backup & Support", new[]
        {
            B("update_check", "m_updateCheck", "Check for client updates",
                "Fetches release list once a day. Applies after a restart.", def: false,
                applies: OptionApplies.Restart),
        }),
    };
    static (OwnOptionTab Tab, string Header, SectionItem[] Items)[] PageSections4() => new (OwnOptionTab Tab, string Header, SectionItem[] Items)[]
    {
        // ---- Controls: Gamepad Settings (GamePadOptionPage, or our entry without the pad feature) ----
        (OwnOptionTab.GamePad, "Gamepad", new[]
        {
            Slide("camera_pad_sensitivity", "m_cameraPadSensitivity", "Pad camera speed",
                "Right stick zoom. Applies at once.",
                CameraSensitivity.DefaultPercent, CameraSensitivity.MinPercent, CameraSensitivity.MaxPercent, CameraSensitivity.StepPercent, "%"),
            B("camera_pad_invert_y", "m_cameraPadInvertY", "Invert pad Y",
                "Right stick up and down swap. Applies at once."),
            Slide("pad_dead_zone", "m_padDeadZone", "Stick dead zone",
                "Stick push that still reads as centred. Applies at once.",
                PadOptions.DeadZoneDefaultPercent, PadOptions.DeadZoneMinPercent, PadOptions.DeadZoneMaxPercent, PadOptions.DeadZoneStepPercent, "%"),
            B(MovementOptions.OriginalStickDeadzoneKey, "m_originalStickDeadzone", "Per-axis stick dead zone",
                "Original square stick dead zone. Applies at once."),
            Slide("pad_rumble_strength", "m_padRumbleStrength", "Rumble strength",
                "Pad vibration strength; 0 % is off. Applies at once.",
                PadOptions.RumbleDefaultPercent, PadOptions.RumbleMinPercent, PadOptions.RumbleMaxPercent, PadOptions.RumbleStepPercent, "%"),
            B("pad_radial", "m_padRadial", "Pad radial menu",
                "Hold L stick: slots, emotes, calls. Applies at once.", true),
        }),
        // ---- Controls: Touch (own entry) ----
        (OwnOptionTab.Touch, "Touch", new[]
        {
            Drop(TouchOptions.ModeKey, "m_touchMode", "On-screen controls",
                "Auto shows them on a touch device. Applies at once.",
                (int)TouchOptions.Mode.Auto, TouchOptions.ModeLabels, TouchOptions.ModeValues),
            Drop(TouchOptions.WindowsKey, "m_touchWindows", "Phone windows",
                "Large windows for fingers. Used from the next window on.",
                (int)TouchOptions.Mode.Auto, TouchOptions.ModeLabels, TouchOptions.ModeValues),
            Slide(TouchOptions.SizeKey, "m_touchSize", "Button size",
                "Size of the stick and the buttons. Applies at once.",
                TouchOptions.SizeDefault, TouchOptions.SizeMin, TouchOptions.SizeMax, TouchOptions.SizeStep, "%"),
            Slide(TouchOptions.OpacityKey, "m_touchOpacity", "Button opacity",
                "How solid the controls are drawn. Applies at once.",
                TouchOptions.OpacityDefault, TouchOptions.OpacityMin, TouchOptions.OpacityMax, TouchOptions.OpacityStep, "%"),
            B(TouchOptions.LeftHandedKey, "m_touchLeftHanded", "Left-handed layout",
                "Skills on the left, stick on the right. Applies at once."),
            Drop(TouchOptions.MenuSideKey, "m_touchMenuSide", "Menu icons",
                "The corner of the game menu's icons. Applies at once.",
                (int)TouchOptions.MenuSide.Stick, TouchOptions.MenuSideLabels, TouchOptions.MenuSideValues),
            Drop(TouchOptions.CompactKey, "m_touchCompact", "Compact quests and party",
                "Auto folds them into one corner on a phone.",
                (int)TouchOptions.Mode.Auto, TouchOptions.ModeLabels, TouchOptions.ModeValues),
            B(TouchOptions.KeepPageKey, "m_touchKeepPage", "Stay on the skill page",
                "Off = back to page 1 after a cast or 3 s. Applies at once."),
            Drop(TouchOptions.CompactControlsKey, "m_touchCompactControls", "Compact controls",
                "Fewer things on the screen. Applies at once.",
                (int)TouchOptions.Mode.Auto, TouchOptions.CompactControlsLabels, TouchOptions.CompactControlsValues),
            B(TouchOptions.FadeKey, "m_touchFade", "Fade skills after a fight",
                "For the compact controls. Applies at once.", def: true),
            B(TouchOptions.PageReturnKey, "m_touchPageReturn", "Return to page 1",
                "Compact controls: 5 s after a skill. Applies at once."),
            B(TouchOptions.CameraDragKey, "m_touchCameraDrag", "Drag turns the camera",
                "Off = the map's own camera direction. Applies at once.", def: true),
            Drop(TouchOptions.CompactChatKey, "m_touchCompactChat", "Compact chat",
                "One line and a button; a tap opens it. Applies at once.",
                (int)TouchOptions.Mode.Auto, TouchOptions.ModeLabels, TouchOptions.ModeValues),
            Drop(TouchOptions.Item1Key, "m_touchItem1", "Item button 1",
                "The quick slot this small button uses. Applies at once.",
                TouchOptions.ItemAuto, TouchOptions.ItemLabels, TouchOptions.ItemValues),
            Drop(TouchOptions.Item2Key, "m_touchItem2", "Item button 2",
                "The quick slot this small button uses. Applies at once.",
                TouchOptions.ItemAuto, TouchOptions.ItemLabels, TouchOptions.ItemValues),
        }),
        (OwnOptionTab.Touch, "Chain Button", new[]
        {
            Drop(TouchOptions.ChainPlaceKey, "m_touchChainPlace", "Chain button",
                "Each press uses the first ready slot. Applies at once.",
                0, TouchOptions.ChainPlaceLabels, TouchOptions.ChainPlaceValues),
            Drop(TouchOptions.Chain1Key, "m_touchChain1", "Chain: first",
                "The quick slot tried first. Applies at once.", 0, TouchOptions.ChainLabels, TouchOptions.ChainValues),
            Drop(TouchOptions.Chain2Key, "m_touchChain2", "Chain: second",
                "The quick slot tried second. Applies at once.", 0, TouchOptions.ChainLabels, TouchOptions.ChainValues),
            Drop(TouchOptions.Chain3Key, "m_touchChain3", "Chain: third",
                "The quick slot tried third. Applies at once.", 0, TouchOptions.ChainLabels, TouchOptions.ChainValues),
            Drop(TouchOptions.Chain4Key, "m_touchChain4", "Chain: fourth",
                "The quick slot tried last. Applies at once.", 0, TouchOptions.ChainLabels, TouchOptions.ChainValues),
        }),
        // ---- Accessibility ----
        (OwnOptionTab.Accessibility, "Text", new[]
        {
            B("readable_font", "m_readableFont", "Readable UI font",
                "Uses Fira Sans for UI text. Applies at once."),
        }),
        (OwnOptionTab.Accessibility, "Text-to-Speech", new[]
        {
            B("tts", "m_tts", "Text-to-speech",
                "Reads NPC talk pages aloud. Applies at once."),
            B("tts_notices", "m_ttsNotices", "Read system notices",
                "Reads system notices aloud. Applies at once."),
            B("tts_chat", "m_ttsChat", "Read whispers and party chat",
                "Reads whispers and party chat aloud. Applies at once."),
            B("screen_reader", "m_screenReader", "Screen reader",
                "Reads menus aloud as Tab moves the focus. Applies at once."),
        }),
        (OwnOptionTab.Accessibility, "Vision and Motion", new[]
        {
            B("reduce_flashing", "m_reduceFlashing", "Reduce flashing",
                "Caps bright full-screen flashes. Applies at once."),
            B("reduce_ui_motion", "m_reduceUiMotion", "Reduce UI motion",
                "Windows and toasts skip slides, fades. Applies at once."),
        }),
    };

    /// <summary>Dropdown choices per <c>(Tab, Header)</c>, placed after that section's check boxes / ints.</summary>
    public static readonly (OwnOptionTab Tab, string Header, ChoiceOption[] Options)[] ChoiceSections = ChoiceSections1();

    // ChoiceSections in a method of its own: a static constructor with every table of this class has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static (OwnOptionTab Tab, string Header, ChoiceOption[] Options)[] ChoiceSections1() => new (OwnOptionTab Tab, string Header, ChoiceOption[] Options)[]
    {
        (OwnOptionTab.Combat, "Combat", new[]
        {
            new ChoiceOption("low_hp_urgency", "m_lowHpUrgency", "Low-HP urgency",
                "Ramps red pulse below 15% HP. Applies at once.", CombatOptions.LowHpUrgencyLabels),
            new ChoiceOption("boss_debuff_filter", "m_bossDebuffFilter", "Boss debuff filter",
                "Choose which debuffs show on bosses. Applies at once.", CombatOptions.BossDebuffFilterLabels),
            new ChoiceOption("boss_hp_format", "m_bossHpFormat", "Boss HP format",
                "Formats upper HP bar with units and %. Applies at once.", CombatNumberOptions.BossHpFormatLabels),
            new ChoiceOption(CombatOptions.CooldownReadyAlertKey, "m_cooldownReadyAlert", "Cooldown-ready alert",
                "Chime and icon on ready skills. Applies at once.", CombatOptions.CooldownReadyLabels),
        }),
        (OwnOptionTab.Combat, "Skill Effects", new[]
        {
            new ChoiceOption("party_effect_opacity", "m_partyEffectOpacity", "Party effect opacity",
                "Dims party skill effects (0% hides). Applies at once.", EffectOpacityOptions.OpacityLabels),
            new ChoiceOption("other_effect_opacity", "m_otherEffectOpacity", "Other player effect opacity",
                "Dims non-party effects (0% hides). Applies at once.", EffectOpacityOptions.OpacityLabels),
            new ChoiceOption("party_support_zones", "m_partySupportZones", "Party heal & buff zones",
                "Keeps heals & party buffs bright. Applies at once.", EffectOpacityOptions.SupportZoneLabels),
        }),
        (OwnOptionTab.Battle, "Damage text", new[]
        {
            new ChoiceOption("damage_number_format", "m_damageNumberFormat", "Damage number format",
                "Groups digits or compacts to K/M/B. Applies at once.", CombatNumberOptions.DamageNumberFormatLabels),
            new ChoiceOption("damage_text_scale", "m_damageTextScale", "Damage text size",
                "Overrides Interface slider (up to 200%). Applies at once.", ReadabilityOptions.DamageTextScaleLabels),
        }),
        (OwnOptionTab.Accessibility, "Text", new[]
        {
            new ChoiceOption("text_size", "m_textSize", "UI text size",
                "Scales reading text (not fixed HUD). Applies at once.", null, "100"),
        }),
        (OwnOptionTab.Accessibility, "Text-to-Speech", new[]
        {
            new ChoiceOption("tts_voice", "m_ttsVoice", "Speech voice",
                "Voice for text-to-speech. Applies at once.", null, "auto"),
            new ChoiceOption("tts_rate", "m_ttsRate", "Speech rate",
                "Speaking speed for text-to-speech. Applies at once.", null, "1.0"),
        }),
        (OwnOptionTab.Accessibility, "Vision and Motion", new[]
        {
            new ChoiceOption("colour_blind", "m_colourBlind", "Colour-blind mode",
                "Remaps damage and enemy telegraphs. Applies at once.", ReadabilityOptions.ColourBlindLabels),
        }),
        (OwnOptionTab.Performance, "Quality", new[]
        {
            ChoiceOption.First("fsr", "m_fsr", "3D world resolution (FSR 1)",
                "Draws the world smaller and upscales it. Applies at once.", "off"),
        }),
        (OwnOptionTab.SoundOutput, "Output", new[]
        {
            ChoiceOption.First("audio_device", "m_audioDevice", "Output device",
                "Speakers or headphones to play on. Applies at once.", AudioOutputOptions.DefaultDevice),
        }),
        (OwnOptionTab.Graphics, "Display", new[]
        {
            new ChoiceOption("monitor", "m_monitor", "Display monitor",
                "Monitor for full screen and window. Applies at once.", null, MonitorChoice.Primary),
        }),
        (OwnOptionTab.GamePad, "Gamepad", new[]
        {
            new ChoiceOption(PadPromptOptions.Key, "m_padPromptStyle", "Game pad button prompts",
                "Button art for the pad prompts. Applies at once.", PadPromptOptions.Labels),
        }),
        (OwnOptionTab.Windows, "Windows", new[]
        {
            new ChoiceOption(WindowMotionOptions.Key, "m_windowAnimation", "Window animation",
                "Window open and close motion speed. Applies at once.", WindowMotionOptions.Labels),
            new ChoiceOption(UiScrollOptions.Key, "m_uiScrollSpeed", "UI scroll speed",
                "Lines per wheel notch in lists and text. Applies at once.", UiScrollOptions.Labels),
        }),
    };

    /// <summary>Float slider choices attached to their owning <c>(Tab, Header)</c>.</summary>
    public static readonly (OwnOptionTab Tab, string Header, SliderOption[] Sliders)[] SectionSliders =
    {
        (OwnOptionTab.HdrMonitor, "HDR Monitor", new[]
        {
            new SliderOption("hdr_peak_nits", "m_hdrPeakNits", "HDR peak brightness",
                "Highlight ceiling. Applies at once.",
                HdrDisplay.PeakMinNits, HdrDisplay.PeakMaxNits, HdrDisplay.PeakStepNits, HdrDisplay.DefaultPeakNits, " nits"),
            new SliderOption("hdr_paper_white_nits", "m_hdrPaperWhiteNits", "HDR paper white",
                "UI and SDR white. Applies at once.",
                HdrDisplay.PaperWhiteMinNits, HdrDisplay.PaperWhiteMaxNits, HdrDisplay.PaperWhiteStepNits, HdrDisplay.DefaultPaperWhiteNits, " nits"),
        }),
    };

    // Built with plain loops, no LINQ: the page is made when the options dialog first opens, and LINQ over these value-type
    // records is generic code the precompiled images do not carry, so it was compiled at that open (over 100 methods).
    /// <summary>Boolean check-box sections projected from <see cref="PageSections"/>.</summary>
    public static readonly (string Header, Option[] Options)[] Sections = BuildBoolSections();
    static readonly Option[] All = FlattenBools();
    static readonly IntOption[] AllInts = FlattenInts();
    static readonly SliderOption[] AllSliders = FlattenSliders();
    static readonly ChoiceOption[] AllChoices = FlattenChoices();
    static readonly string[] AllKeyList = BuildAllKeys();

    internal sealed class TabMetadata
    {
        public Option[] Bools;
        public IntOption[] Ints;
        public SliderOption[] Sliders;
        public ChoiceOption[] Choices;
        public ActionItem[] Actions;
        public OwnRow[] DefaultLayout;
    }

    static readonly TabMetadata[] MetaByTab = BuildAllTabMetadata();

    static int TabSlot(OwnOptionTab tab)
    {
        for (int i = 0; i < AllTabs.Length; i++) if (AllTabs[i] == tab) return i;
        throw new ArgumentOutOfRangeException(nameof(tab), tab, null);
    }

    internal static TabMetadata TabMetaOf(OwnOptionTab tab) => MetaByTab[TabSlot(tab)];

    internal static OwnRow[] DefaultLayoutFor(OwnOptionTab tab)
    {
        var m = MetaByTab[TabSlot(tab)];
        // The shared default layout is English. Never cache Chinese rows in it.
        if (OptionText.Chinese) return BuildLayoutFor(tab);
        return m.DefaultLayout ??= BuildLayoutFor(tab);
    }

    /// <summary>Each tab's options in section order. Counted, then filled into arrays: a List of these record structs is
    /// a CoreLib generic over this assembly's value types, which no precompiled image holds, so the static init (run by
    /// the first options open) JIT-compiled 40 methods of them.</summary>
    static TabMetadata[] BuildAllTabMetadata()
    {
        var arr = new TabMetadata[AllTabs.Length];
        for (int t = 0; t < AllTabs.Length; t++)
        {
            var tab = AllTabs[t];
            int nb = 0, nx = 0, ns = 0, nc = 0, na = 0;
            for (int i = 0; i < PageSections.Length; i++)
            {
                if (PageSections[i].Tab != tab) continue;
                var items = PageSections[i].Items;
                for (int j = 0; j < items.Length; j++)
                {
                    if (items[j].Bool.HasValue) nb++;
                    else if (items[j].Int.HasValue) nx++;
                }
            }
            for (int i = 0; i < SectionSliders.Length; i++) if (SectionSliders[i].Tab == tab) ns += SectionSliders[i].Sliders.Length;
            for (int i = 0; i < ChoiceSections.Length; i++) if (ChoiceSections[i].Tab == tab) nc += ChoiceSections[i].Options.Length;
            for (int i = 0; i < ActionSections.Length; i++) if (ActionSections[i].Tab == tab) na += ActionSections[i].Items.Length;
            var m = new TabMetadata
            {
                Bools = new Option[nb], Ints = new IntOption[nx], Sliders = new SliderOption[ns],
                Choices = new ChoiceOption[nc], Actions = new ActionItem[na],
            };
            nb = nx = ns = nc = na = 0;
            for (int i = 0; i < PageSections.Length; i++)
            {
                if (PageSections[i].Tab != tab) continue;
                var items = PageSections[i].Items;
                for (int j = 0; j < items.Length; j++)
                {
                    if (items[j].Bool is { } bo) m.Bools[nb++] = bo;
                    else if (items[j].Int is { } io) m.Ints[nx++] = io;
                }
            }
            for (int i = 0; i < SectionSliders.Length; i++)
            {
                if (SectionSliders[i].Tab != tab) continue;
                for (int j = 0; j < SectionSliders[i].Sliders.Length; j++) m.Sliders[ns++] = SectionSliders[i].Sliders[j];
            }
            for (int i = 0; i < ChoiceSections.Length; i++)
            {
                if (ChoiceSections[i].Tab != tab) continue;
                for (int j = 0; j < ChoiceSections[i].Options.Length; j++) m.Choices[nc++] = ChoiceSections[i].Options[j];
            }
            for (int i = 0; i < ActionSections.Length; i++)
            {
                if (ActionSections[i].Tab != tab) continue;
                for (int j = 0; j < ActionSections[i].Items.Length; j++) m.Actions[na++] = ActionSections[i].Items[j];
            }
            arr[TabSlot(tab)] = m;
        }
        return arr;
    }

    static bool IsBackupSection(int i) => ActionSections[i].Tab is OwnOptionTab.Backup or OwnOptionTab.Screenshots;

    static ActionItem[] FlattenActions()
    {
        int n = 0;
        for (int i = 0; i < ActionSections.Length; i++) n += ActionSections[i].Items.Length;
        var all = new ActionItem[n];
        n = 0;
        for (int i = 0; i < ActionSections.Length; i++)
            for (int j = 0; j < ActionSections[i].Items.Length; j++) all[n++] = ActionSections[i].Items[j];
        return all;
    }

    static (string Header, Option[] Options)[] BuildBoolSections()
    {
        var list = new List<(string, Option[])>(PageSections.Length);
        for (int i = 0; i < PageSections.Length; i++)
        {
            int n = 0;
            foreach (var it in PageSections[i].Items) if (it.Bool.HasValue) n++;
            if (n == 0) continue;
            var opts = new Option[n];
            n = 0;
            foreach (var it in PageSections[i].Items) if (it.Bool is { } b) opts[n++] = b;
            list.Add((PageSections[i].Header, opts));
        }
        return list.ToArray();
    }

    static Option[] FlattenBools()
    {
        int n = 0;
        foreach (var s in PageSections)
            foreach (var it in s.Items) if (it.Bool.HasValue) n++;
        var all = new Option[n];
        n = 0;
        foreach (var s in PageSections)
            foreach (var it in s.Items) if (it.Bool is { } b) all[n++] = b;
        return all;
    }

    static IntOption[] FlattenInts()
    {
        int n = 0;
        foreach (var s in PageSections)
            foreach (var it in s.Items) if (it.Int.HasValue) n++;
        var all = new IntOption[n];
        n = 0;
        foreach (var s in PageSections)
            foreach (var it in s.Items) if (it.Int is { } x) all[n++] = x;
        return all;
    }

    static SliderOption[] FlattenSliders()
    {
        int n = 0;
        foreach (var s in SectionSliders) n += s.Sliders.Length;
        var all = new SliderOption[n];
        n = 0;
        foreach (var s in SectionSliders)
            foreach (var o in s.Sliders) all[n++] = o;
        return all;
    }

    static ChoiceOption[] FlattenChoices()
    {
        int n = 0;
        foreach (var s in ChoiceSections) n += s.Options.Length;
        var all = new ChoiceOption[n];
        n = 0;
        foreach (var s in ChoiceSections)
            foreach (var o in s.Options) all[n++] = o;
        return all;
    }

    static string[] BuildAllKeys()
    {
        var keys = new List<string>(All.Length + AllInts.Length + AllSliders.Length + AllChoices.Length + Actions.Length);
        for (int i = 0; i < All.Length; i++) keys.Add(All[i].Key);
        for (int i = 0; i < AllInts.Length; i++) keys.Add(AllInts[i].Key);
        for (int i = 0; i < AllSliders.Length; i++) keys.Add(AllSliders[i].Key);
        for (int i = 0; i < AllChoices.Length; i++) keys.Add(AllChoices[i].Key);
        for (int i = 0; i < ActionSections.Length; i++)
            for (int j = 0; j < ActionSections[i].Items.Length; j++) keys.Add(ActionSections[i].Items[j].Key);
        return keys.ToArray();
    }

    /// <summary>The controls of the section <paramref name="header"/> on <paramref name="tab"/> (check boxes, dropdowns,
    /// sliders, buttons), shown or not: the section a row belongs to once only the listed sections draw a group label.</summary>
    internal static HashSet<string> SectionControls(OwnOptionTab tab, string header)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < PageSections.Length; i++)
        {
            if (PageSections[i].Tab != tab || PageSections[i].Header != header) continue;
            foreach (var it in PageSections[i].Items)
            {
                if (it.Bool is { } b) set.Add(b.Control);
                else if (it.Int is { } x) set.Add(x.Control);
            }
        }
        if (SlidersForSection(tab, header) is { } sl) foreach (var o in sl) set.Add(o.Control);
        foreach (var c in ChoicesForSection(tab, header)) set.Add(c.Control);
        if (ActionsForSection(tab, header) is { } ac) foreach (var a in ac) set.Add(a.Control);
        return set;
    }

    static SliderOption[] SlidersForSection(OwnOptionTab tab, string header)
    {
        for (int i = 0; i < SectionSliders.Length; i++)
            if (SectionSliders[i].Tab == tab && SectionSliders[i].Header == header) return SectionSliders[i].Sliders;
        return null;
    }

    static ChoiceOption[] ChoicesForSection(OwnOptionTab tab, string header)
    {
        for (int i = 0; i < ChoiceSections.Length; i++)
            if (ChoiceSections[i].Tab == tab && ChoiceSections[i].Header == header) return ChoiceSections[i].Options;
        return NoChoices;
    }

    static ActionItem[] ActionsForSection(OwnOptionTab tab, string header)
    {
        for (int i = 0; i < ActionSections.Length; i++)
            if (ActionSections[i].Tab == tab && ActionSections[i].Header == header) return ActionSections[i].Items;
        return null;
    }

    static int TabSliderIndexOf(SliderOption[] tabSliders, string key)
    {
        for (int i = 0; i < tabSliders.Length; i++) if (tabSliders[i].Key == key) return i;
        return -1;
    }

    static int TabActionIndexOf(ActionItem[] tabActions, string key)
    {
        for (int i = 0; i < tabActions.Length; i++) if (tabActions[i].Key == key) return i;
        return -1;
    }

    static int TabChoiceIndexOf(ChoiceOption[] tabChoices, string key)
    {
        for (int i = 0; i < tabChoices.Length; i++) if (tabChoices[i].Key == key) return i;
        return -1;
    }

    /// <summary>Builds the row list for <paramref name="tab"/> as the client lays out its pages (the Sound tab's Basic
    /// Settings): a section is a run of check boxes, then its dropdowns, then each slider, buttons last; one line between
    /// two neighbouring blocks (a check run, a dropdown run, a slider, a group of buttons, <see cref="LobbyPass"/>); a group label only where
    /// <see cref="IsGroupLabel"/> lists the section. Rows carry their tooltip (<see cref="OptionTooltips"/>, else the
    /// note); a row greyed when the layout is built (<paramref name="boolLocks"/> and the other lock arrays, indexed as the
    /// tab's options) gets the client's grey one-line text with the reason under it. Sections with no shown options are
    /// omitted.</summary>
    internal static OwnRow[] BuildLayoutFor(OwnOptionTab tab, bool[] shown = null, bool[] shownInts = null,
        bool[] sliderShown = null, bool[] choiceShown = null, bool[] actionShown = null, bool includeActions = true,
        bool lobbyBackup = false, string[] boolLocks = null, string[] intLocks = null, string[] sliderLocks = null,
        string[] choiceLocks = null)
    {
        var meta = TabMetaOf(tab);
        var rows = new RowBuffer();
        int kb = 0, ki = 0;
        bool started = false, afterLabel = false;
        void Block()
        {
            if (started && !afterLabel) rows.Add(new OwnRow(OwnRowKind.Line, null, null));
            started = true;
            afterLabel = false;
        }
        string section = null;
        void Row(OwnRow row, string key, string note, string lockText)
        {
            rows.Add(OptionText.Row(row with { Tip = OptionTooltips.Of(key) ?? note, Section = section }, key));
            if (lockText != null) rows.Add(new OwnRow(OwnRowKind.Note, NoteName(row.Name), OptionText.Text(lockText)));
        }
        bool ChoiceShown(in ChoiceOption c) =>
            choiceShown == null ? !c.IsDynamicInt : choiceShown[TabChoiceIndexOf(meta.Choices, c.Key)];
        string ChoiceLock(in ChoiceOption c) => choiceLocks?[TabChoiceIndexOf(meta.Choices, c.Key)];
        for (int i = 0; i < PageSections.Length; i++)
        {
            if (PageSections[i].Tab != tab) continue;
            string header = PageSections[i].Header;
            section = header;
            int startB = kb, startI = ki, nChecks = 0, nChoices = 0, nSliders = 0, nButtons = 0;
            var items = PageSections[i].Items;
            for (int j = 0; j < items.Length; j++)
            {
                if (items[j].Bool.HasValue)
                {
                    if (shown == null || shown[kb]) nChecks++;
                    kb++;
                }
                else if (items[j].Int is { } x)
                {
                    if (shownInts == null || shownInts[ki]) { if (x.Kind == IntKind.Dropdown) nChoices++; else nSliders++; }
                    ki++;
                }
            }
            var sliders = SlidersForSection(tab, header);
            if (sliders != null)
                for (int j = 0; j < sliders.Length; j++)
                    if (sliderShown == null || sliderShown[TabSliderIndexOf(meta.Sliders, sliders[j].Key)]) nSliders++;
            var inlineChoices = ChoicesForSection(tab, header);
            for (int j = 0; j < inlineChoices.Length; j++)
                if (ChoiceShown(inlineChoices[j])) nChoices++;
            var acts = includeActions ? ActionsForSection(tab, header) : null;
            if (acts != null)
                for (int j = 0; j < acts.Length; j++)
                    if (actionShown == null || actionShown[TabActionIndexOf(meta.Actions, acts[j].Key)]) nButtons++;
            if (nChecks + nChoices + nSliders + nButtons == 0) continue;

            if (IsGroupLabel(tab, header))
            {
                if (started) rows.Add(new OwnRow(OwnRowKind.Line, null, null));
                rows.Add(new OwnRow(OwnRowKind.Header, null, OptionText.Text(header)));
                started = afterLabel = true;
            }
            if (nChecks > 0)
            {
                Block();
                for (int j = 0, bi = startB; j < items.Length; j++)
                {
                    if (items[j].Bool is not { } o) continue;
                    int idx = bi++;
                    if (shown != null && !shown[idx]) continue;
                    Row(new OwnRow(OwnRowKind.Check, o.Control, o.Label), o.Key, o.Note, boolLocks?[idx]);
                }
            }
            if (nChoices > 0)
            {
                Block();
                for (int j = 0; j < inlineChoices.Length; j++)
                {
                    var c = inlineChoices[j];
                    if (!c.Leading || !ChoiceShown(c)) continue;
                    Row(new OwnRow(OwnRowKind.Choice, c.Control, c.Label, c.Items), c.Key, c.Note, ChoiceLock(c));
                }
                for (int j = 0, ii = startI; j < items.Length; j++)
                {
                    if (items[j].Int is not { } x) continue;
                    int idx = ii++;
                    if (x.Kind != IntKind.Dropdown || (shownInts != null && !shownInts[idx])) continue;
                    Row(new OwnRow(OwnRowKind.Choice, x.Control, x.Label, x.Choices, SecondaryName: x.CustomControl),
                        x.Key, x.Note, intLocks?[idx]);
                }
                for (int j = 0; j < inlineChoices.Length; j++)
                {
                    var c = inlineChoices[j];
                    if (c.Leading || !ChoiceShown(c)) continue;
                    Row(new OwnRow(OwnRowKind.Choice, c.Control, c.Label, c.Items), c.Key, c.Note, ChoiceLock(c));
                }
            }
            for (int j = 0, ii = startI; j < items.Length; j++)
            {
                if (items[j].Int is not { } x) continue;
                int idx = ii++;
                if (x.Kind == IntKind.Dropdown || (shownInts != null && !shownInts[idx])) continue;
                Block();
                Row(new OwnRow(OwnRowKind.Slider, x.Control, x.Label, Min: x.Min, Max: x.Max, Step: x.Step),
                    x.Key, x.Note, intLocks?[idx]);
            }
            if (sliders != null)
                for (int j = 0; j < sliders.Length; j++)
                {
                    var s = sliders[j];
                    int idx = TabSliderIndexOf(meta.Sliders, s.Key);
                    if (sliderShown != null && !sliderShown[idx]) continue;
                    Block();
                    Row(new OwnRow(OwnRowKind.Slider, s.Control, s.Label, null, s.Min, s.Max, s.Step), s.Key, s.Note,
                        sliderLocks?[idx]);
                }
            if (acts != null)
                for (int j = 0, group = -1; j < acts.Length; j++)
                {
                    var a = acts[j];
                    if (actionShown != null && !actionShown[TabActionIndexOf(meta.Actions, a.Key)]) continue;
                    if (LobbyPass(a.Key) != group) Block();
                    group = LobbyPass(a.Key);
                    Row(new OwnRow(OwnRowKind.Button, a.Control, a.Label), a.Key, a.Note, null);
                }
        }
        if (lobbyBackup)
            for (int pass = 0; pass < LobbyPasses; pass++)
                for (int j = 0, n = 0; j < BackupActions.Length; j++)
                {
                    var a = BackupActions[j];
                    if (LobbyPass(a.Key) != pass) continue;
                    if (n++ == 0) Block();
                    Row(new OwnRow(OwnRowKind.Button, a.Control, a.Label), a.Key, a.Note, null);
                }
        return rows.ToArray();
    }

    /// <summary>The own sections that keep a group label above their rows, as the client's Battle Text page labels its
    /// Damage Text and Damage Taken groups; every other section is set apart by a line only.</summary>
    public static bool IsGroupLabel(OwnOptionTab tab, string header) => (tab, header) switch
    {
        (OwnOptionTab.Combat, "Skill Effects") or (OwnOptionTab.Windows, "NPC Talk") or (OwnOptionTab.Notifications, "Alert On")
            or (OwnOptionTab.Lighting, "Path Tracing") or (OwnOptionTab.Accessibility, "Text")
            or (OwnOptionTab.Accessibility, "Text-to-Speech") or (OwnOptionTab.Accessibility, "Vision and Motion") => true,
        _ => false,
    };

    /// <summary>A growing OwnRow array: a List&lt;OwnRow&gt; is a CoreLib generic over this assembly's value type, which
    /// no precompiled image holds (its first use JIT-compiled 8 methods in the first options open).</summary>
    sealed class RowBuffer
    {
        OwnRow[] items = new OwnRow[16];
        int count;

        public void Add(OwnRow row)
        {
            if (count == items.Length)
            {
                var grown = new OwnRow[count * 2];
                Array.Copy(items, grown, count);
                items = grown;
            }
            items[count++] = row;
        }

        public OwnRow[] ToArray()
        {
            var a = new OwnRow[count];
            Array.Copy(items, a, count);
            return a;
        }
    }

    /// <summary>The grey one-line text under a row greyed by a lock, with the reason.</summary>
    public static string NoteName(string control) => control + "Note";

    /// <summary>The label field beside a dropdown or above a slider.</summary>
    public static string LabelName(string control) => control + "Label";

    /// <summary>A float slider's label with its value, as the client's sliders show theirs ("Background volume: 40%").</summary>
    public static string SliderLabelText(in SliderOption s, float value) =>
        OptionText.Slider(s.Key, s.Label, $"{(int)MathF.Round(value)}{s.Unit}");

    /// <summary>Default numeric value of a float slider key.</summary>
    public static float DefaultNumber(string key)
    {
        for (int i = 0; i < AllSliders.Length; i++)
            if (AllSliders[i].Key == key) return AllSliders[i].Default;
        throw new ArgumentException("no experimental slider " + key);
    }

    /// <summary>Default integer value of <paramref name="key"/> (0 when unknown).</summary>
    public static int DefaultInt(string key)
    {
        for (int i = 0; i < AllInts.Length; i++)
            if (AllInts[i].Key == key) return AllInts[i].Default;
        return 0;
    }

    /// <summary>Every port-added setting and action key across all tabs.</summary>
    public static IReadOnlyList<string> AllKeys => AllKeyList;

    /// <summary>Which options tab displays <paramref name="key"/> (covers bools, ints, sliders, choices and actions).</summary>
    public static OwnOptionTab TabOf(string key)
    {
        for (int i = 0; i < PageSections.Length; i++)
        {
            var items = PageSections[i].Items;
            for (int j = 0; j < items.Length; j++)
            {
                if (items[j].Bool is { } b && b.Key == key) return PageSections[i].Tab;
                if (items[j].Int is { } x && x.Key == key) return PageSections[i].Tab;
            }
        }
        for (int i = 0; i < SectionSliders.Length; i++)
            for (int j = 0; j < SectionSliders[i].Sliders.Length; j++)
                if (SectionSliders[i].Sliders[j].Key == key) return SectionSliders[i].Tab;
        for (int i = 0; i < ChoiceSections.Length; i++)
            for (int j = 0; j < ChoiceSections[i].Options.Length; j++)
                if (ChoiceSections[i].Options[j].Key == key) return ChoiceSections[i].Tab;
        for (int i = 0; i < ActionSections.Length; i++)
            for (int j = 0; j < ActionSections[i].Items.Length; j++)
                if (ActionSections[i].Items[j].Key == key) return ActionSections[i].Tab;
        throw new ArgumentException("no option key " + key);
    }

    /// <summary>The movie control name of <paramref name="key"/> (covers bools, ints, sliders, choices and actions).</summary>
    public static string ControlOf(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return All[i].Control;
        for (int i = 0; i < AllInts.Length; i++) if (AllInts[i].Key == key) return AllInts[i].Control;
        for (int i = 0; i < AllSliders.Length; i++) if (AllSliders[i].Key == key) return AllSliders[i].Control;
        for (int i = 0; i < AllChoices.Length; i++) if (AllChoices[i].Key == key) return AllChoices[i].Control;
        for (int i = 0; i < AllActionItems.Length; i++) if (AllActionItems[i].Key == key) return AllActionItems[i].Control;
        throw new ArgumentException("no option key " + key);
    }

    /// <summary>The UI label of <paramref name="key"/> (covers bools, ints, sliders, choices and actions).</summary>
    public static string LabelOf(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return All[i].Label;
        for (int i = 0; i < AllInts.Length; i++) if (AllInts[i].Key == key) return AllInts[i].Label;
        for (int i = 0; i < AllSliders.Length; i++) if (AllSliders[i].Key == key) return AllSliders[i].Label;
        for (int i = 0; i < AllChoices.Length; i++) if (AllChoices[i].Key == key) return AllChoices[i].Label;
        for (int i = 0; i < AllActionItems.Length; i++) if (AllActionItems[i].Key == key) return AllActionItems[i].Label;
        throw new ArgumentException("no option key " + key);
    }

    /// <summary>The default note text of <paramref name="key"/> (covers bools, ints, sliders, choices and actions).</summary>
    public static string NoteOf(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return All[i].Note;
        for (int i = 0; i < AllInts.Length; i++) if (AllInts[i].Key == key) return AllInts[i].Note;
        for (int i = 0; i < AllSliders.Length; i++) if (AllSliders[i].Key == key) return AllSliders[i].Note;
        for (int i = 0; i < AllChoices.Length; i++) if (AllChoices[i].Key == key) return AllChoices[i].Note;
        for (int i = 0; i < AllActionItems.Length; i++) if (AllActionItems[i].Key == key) return AllActionItems[i].Note;
        throw new ArgumentException("no option key " + key);
    }

    /// <summary>Every check-box choice across all tabs, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Every integer choice (dropdown or slider) across all tabs, shown or not.</summary>
    public static IReadOnlyList<IntOption> IntOptions => AllInts;
    /// <summary>Every float slider choice across all tabs, shown or not.</summary>
    public static IReadOnlyList<SliderOption> Sliders => AllSliders;
    /// <summary>The default value of boolean <paramref name="key"/> (what Reset restores).</summary>
    public static bool DefaultOf(string key)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) return All[i].Default;
        throw new ArgumentException("no experimental option " + key);
    }
    /// <summary>Every multi-value choice across all tabs, shown or not.</summary>
    public static IReadOnlyList<ChoiceOption> Choices => AllChoices;


}
