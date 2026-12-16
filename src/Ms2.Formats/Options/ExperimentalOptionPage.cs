namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a dropdown (same),
/// or a note under the control before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Dropdown }

public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text);

/// <summary>A page the client does not have, added to the options dialog as one more entry of its page list with one
/// category. The movie builds the tab from the dialog's own components (the Graphics tab's header text, section line and
/// check box) only when the entry is first opened.</summary>
public interface IOwnOptionTab
{
    /// <summary>The page list entry's label.</summary>
    string Label { get; }
    /// <summary>The entry's tooltip.</summary>
    string Tooltip { get; }
    IReadOnlyList<OwnRow> Rows { get; }
}

/// <summary>Where the experimental options are kept: the game's own settings (not the client's option file).</summary>
public interface IExperimentalStore
{
    /// <summary>The value in force now.</summary>
    bool Get(string key);
    /// <summary>Null when the player may change the value; else the short reason the row shows, greyed.</summary>
    string Lock(string key);
    /// <summary>The changed values of the rows the player may change: stored and put in force.</summary>
    void Save(IReadOnlyList<KeyValuePair<string, bool>> values);
    /// <summary>Whether the page has a row for <paramref name="key"/> at all (a choice that needs something the player adds,
    /// such as the denoiser plugin, has none without it). Asked once, as the page is made.</summary>
    bool Shown(string key) => true;
    /// <summary>Dropdown items for an integer choice key (e.g. "monitor"); null or empty omits the row.</summary>
    IReadOnlyList<(string Label, int Index)> Choices(string key) => null;
    /// <summary>Current integer value in force for a choice key.</summary>
    int GetChoice(string key) => MonitorChoice.Primary;
    /// <summary>Persists and applies changed integer choice keys.</summary>
    void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values) { }
}

/// <summary>
/// The Experimental page: our own graphics choices that the client never had, all off by default. Its key comes after
/// every key of the client's pages, so their order and indices stay the client's; the dialog shows it at the movie index
/// the host gives it (<see cref="GameOptionDialog.AddOwnPage"/>). The values live in the game's settings
/// (<see cref="IExperimentalStore"/>); nothing here touches the client's option file. The store is read when the page
/// is first filled, not when the dialog opens.
/// </summary>
public sealed class ExperimentalOptionPage : OptionPage, IOwnOptionTab
{
    public const int Key = 17;

    /// <summary>A choice of the page: its settings key, check box, label and the note under it.</summary>
    public readonly record struct Option(string Key, string Control, string Label, string Note);

    /// <summary>The page's sections and choices, in order.</summary>
    public static readonly (string Header, Option[] Options)[] Sections =
    {
        ("Lighting", new[]
        {
            new Option("day_night", "m_dayNight", "Day and night cycle",
                "Time of day on towns and fields. Applies on the next map."),
        }),
        ("Performance", new[]
        {
            new Option("fsr", "m_fsr", "Render the 3D world smaller (FSR 1)",
                "Draws the world smaller and upscales it. Applies at once."),
        }),
        ("Interface", new[]
        {
            new Option("remember_utility_panels", "m_rememberUtilityPanels", "Remember utility panel state",
                "Keep DPS, quest guide and minimap state. Applies at once."),
        }),
        ("Ray tracing", new[]
        {
            new Option("path_tracing", "m_pathTracing", "Path tracing",
                "Traced light, shadows and bounces. Applies after a restart."),
            new Option("rt_shadows", "m_rtShadows", "Ray traced shadows",
                "Traced sun shadows. Applies on the next map."),
            new Option("rt_ao", "m_rtAo", "Ray traced ambient occlusion",
                "Traced shade in corners. Applies on the next map."),
            new Option("pt_ray_reconstruction", "m_ptRayReconstruction", "DLSS Ray Reconstruction",
                "Your plugin denoises the trace. Applies on the next map."),
            new Option("pt_rr_upscale", "m_ptRrUpscale", "Ray Reconstruction upscaling",
                "Needs Ray Reconstruction on. Applies on the next map."),
            new Option("pt_effect_glow", "m_ptEffectGlow", "Effect glow lights",
                "Skill glows light the scene. Applies on the next map."),
        }),
    };

    /// <summary>A dropdown choice of the page: its settings key, dropdown control name, label, note and default value.</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, int DefaultValue);

    /// <summary>Integer dropdown choices shown on the page when <see cref="IExperimentalStore.Choices"/> returns rows.</summary>
    public static readonly ChoiceOption[] ChoiceOptions =
    {
        new ChoiceOption("monitor", "m_monitor", "Display monitor",
            "Monitor for full screen and window. Applies at once.", MonitorChoice.Primary),
    };

    // Built with plain loops, no LINQ: the page is made when the options dialog first opens, and LINQ over these value-type
    // records is generic code the precompiled images do not carry, so it was compiled at that open (over 100 methods).
    static readonly Option[] All = Flatten();
    static readonly OwnRow[] Layout = BuildLayout();   // after All, which it reads

    static Option[] Flatten()
    {
        int n = 0;
        foreach (var s in Sections) n += s.Options.Length;
        var all = new Option[n];
        n = 0;
        foreach (var s in Sections)
            foreach (var o in s.Options) all[n++] = o;
        return all;
    }

    /// <summary>Per section: a line before every section but the first, its header, then a check box and its note per choice
    /// (per shown choice when <paramref name="shown"/> is given, indexed as <see cref="All"/>). Optional dropdown choices
    /// (<paramref name="choiceShown"/>) are appended in a Display section when the store supplies choices for them.</summary>
    static OwnRow[] BuildLayout(bool[] shown = null, bool[] choiceShown = null)
    {
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shown == null || shown[i]) count++;
        int extraChoices = 0;
        if (choiceShown != null)
            for (int i = 0; i < ChoiceOptions.Length; i++)
                if (choiceShown[i]) extraChoices++;
        int total = 2 * Sections.Length - 1 + 2 * count + (extraChoices > 0 ? 2 + 2 * extraChoices : 0);
        var rows = new OwnRow[total];
        int n = 0, k = 0;
        for (int i = 0; i < Sections.Length; i++)
        {
            if (i > 0) rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, Sections[i].Header);
            foreach (var o in Sections[i].Options)
            {
                if (shown != null && !shown[k++]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Check, o.Control, o.Label);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note);
            }
        }
        if (extraChoices > 0)
        {
            rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, "Display");
            for (int i = 0; i < ChoiceOptions.Length; i++)
            {
                if (!choiceShown[i]) continue;
                var c = ChoiceOptions[i];
                rows[n++] = new OwnRow(OwnRowKind.Dropdown, c.Control, c.Label);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(c.Control), c.Note);
            }
        }
        return rows;
    }

    /// <summary>The note field under a check box or dropdown.</summary>
    public static string NoteName(string control) => control + "Note";

    readonly IExperimentalStore store;
    readonly bool[] values = new bool[All.Length], stored = new bool[All.Length], shown = new bool[All.Length];
    readonly string[] locks = new string[All.Length];
    readonly int[] choiceValues = new int[ChoiceOptions.Length], choiceStored = new int[ChoiceOptions.Length];
    readonly bool[] choiceShown = new bool[ChoiceOptions.Length];
    readonly string[] choiceLocks = new string[ChoiceOptions.Length];
    readonly IReadOnlyList<(string Label, int Index)>[] choiceLists = new IReadOnlyList<(string Label, int Index)>[ChoiceOptions.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool all = true;
        for (int i = 0; i < All.Length; i++) all &= shown[i] = store.Shown(All[i].Key);
        bool anyChoice = false;
        for (int i = 0; i < ChoiceOptions.Length; i++)
        {
            var items = store.Choices(ChoiceOptions[i].Key);
            bool has = items != null && items.Count > 0;
            choiceLists[i] = items;
            choiceShown[i] = has;
            anyChoice |= has;
        }
        layout = all && !anyChoice ? Layout : BuildLayout(shown, anyChoice ? choiceShown : null);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) => shown[IndexOf(key)];
    /// <summary>Whether this page has a dropdown row for <paramref name="key"/>.</summary>
    public bool HasChoice(string key) => choiceShown[ChoiceIndexOf(key)];

    /// <summary>The page's value of <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's dropdown value of <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) { Load(); return choiceValues[ChoiceIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key) { Load(); return locks[IndexOf(key)]; }

    static int IndexOf(string key)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) return i;
        throw new ArgumentException("no experimental option " + key);
    }

    static int ChoiceIndexOf(string key)
    {
        for (int i = 0; i < ChoiceOptions.Length; i++)
            if (ChoiceOptions[i].Key == key) return i;
        throw new ArgumentException("no experimental choice option " + key);
    }

    void Load()
    {
        if (loaded) return;
        for (int i = 0; i < All.Length; i++)
        {
            if (!shown[i]) continue;   // no row: never read, never written
            stored[i] = values[i] = store.Get(All[i].Key);
            locks[i] = store.Lock(All[i].Key);
        }
        for (int i = 0; i < ChoiceOptions.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var rows = store.Choices(ChoiceOptions[i].Key) ?? choiceLists[i];
            int saved = store.GetChoice(ChoiceOptions[i].Key);
            if (rows != null && saved >= 0 && !HasChoiceValue(rows, saved))
            {
                var withSaved = new List<(string Label, int Index)>(rows.Count + 1);
                withSaved.AddRange(rows);
                withSaved.Add(($"Monitor {saved + 1} (Disconnected)", saved));
                rows = withSaved;
            }
            choiceLists[i] = rows;
            choiceStored[i] = choiceValues[i] = saved;
            choiceLocks[i] = store.Lock(ChoiceOptions[i].Key);
        }
        loaded = true;
    }

    static bool HasChoiceValue(IReadOnlyList<(string Label, int Index)> rows, int value)
    {
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Index == value) return true;
        return false;
    }

    /// <summary>The dialog loads (n 0): the store is read again at the next fill, so a value set elsewhere shows.</summary>
    public override void Open(int n)
    {
        if (n == 0) loaded = false;
        base.Open(n);
    }

    public override void FillControls()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
        {
            if (!shown[i]) continue;
            var o = All[i];
            Tab.SetSelected(o.Control, values[i]);
            Tab.SetEnabled(o.Control, locks[i] == null);
            Tab.SetText(NoteName(o.Control), locks[i] ?? o.Note);
        }
        for (int i = 0; i < ChoiceOptions.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = ChoiceOptions[i];
            var rows = choiceLists[i];
            if (rows != null && Tab.SetItemRows(c.Control, rows))
            {
                Tab.SetMenuRowCount(c.Control, Math.Min(rows.Count, 6));
                int sel = 0;
                for (int r = 0; r < rows.Count; r++)
                    if (rows[r].Index == choiceValues[i]) { sel = r; break; }
                Tab.SetSelectedIndex(c.Control, sel);
            }
            Tab.SetEnabled(c.Control, choiceLocks[i] == null);
            Tab.SetText(NoteName(c.Control), choiceLocks[i] ?? c.Note);
        }
    }

    public override void ReadControls()
    {
        if (!loaded) return;
        for (int i = 0; i < All.Length; i++)
            if (shown[i] && locks[i] == null && Tab.IsSelected(All[i].Control) is bool on) values[i] = on;
        for (int i = 0; i < ChoiceOptions.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null && Tab.GetSelectedItemIndex(ChoiceOptions[i].Control) is int val) choiceValues[i] = val;
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        for (int i = 0; i < ChoiceOptions.Length; i++)
            if (choiceShown[i] && choiceValues[i] != choiceStored[i]) return 1;
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to its default.</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = false;
        for (int i = 0; i < ChoiceOptions.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null) choiceValues[i] = ChoiceOptions[i].DefaultValue;
        if (Active) FillControls();
    }

    /// <summary>OK / Apply: the changed rows are stored; unchanged ones are not written.</summary>
    public override void Save()
    {
        base.Save();
        if (!loaded) return;
        List<KeyValuePair<string, bool>> changed = null;
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null && values[i] != stored[i])
                (changed ??= new()).Add(new(All[i].Key, values[i]));
        if (changed != null)
        {
            store.Save(changed);
            Array.Copy(values, stored, values.Length);
        }
        List<KeyValuePair<string, int>> changedChoices = null;
        for (int i = 0; i < ChoiceOptions.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null && choiceValues[i] != choiceStored[i])
                (changedChoices ??= new()).Add(new(ChoiceOptions[i].Key, choiceValues[i]));
        if (changedChoices != null)
        {
            store.SaveChoices(changedChoices);
            Array.Copy(choiceValues, choiceStored, choiceValues.Length);
        }
    }
}
