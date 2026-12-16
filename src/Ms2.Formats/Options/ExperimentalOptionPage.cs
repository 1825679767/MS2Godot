namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a choice dropdown
/// (<see cref="Choice"/>, its <see cref="Name"/> is the dropdown's instance name, its <see cref="Text"/> the label), or a
/// note under the control before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Choice }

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
    /// <summary>The current value of a choice (dropdown) option; empty/null uses the choice's default.</summary>
    string GetChoice(string key) => "";
    /// <summary>The selectable (Value, Label) rows for a choice (dropdown) option.</summary>
    IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) => Array.Empty<(string, string)>();
    /// <summary>Stores and applies the changed choice (dropdown) options.</summary>
    void SaveChoices(IReadOnlyList<KeyValuePair<string, string>> values) { }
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

    /// <summary>A dropdown choice of the page: its settings key, dropdown control, label, note and default value.</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, string DefaultValue);

    /// <summary>The page's sections and boolean choices, in order.</summary>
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
        ("Accessibility", new[]
        {
            new Option("tts", "m_tts", "Text-to-speech",
                "Reads NPC talk pages aloud. Applies at once."),
            new Option("tts_notices", "m_ttsNotices", "Read system notices",
                "Reads system notices aloud. Applies at once."),
            new Option("tts_chat", "m_ttsChat", "Read whispers and party chat",
                "Reads whispers and party chat aloud. Applies at once."),
            new Option("readable_font", "m_readableFont", "Readable UI font",
                "Uses Fira Sans for UI text. Applies at once."),
            new Option("reduce_flashing", "m_reduceFlashing", "Reduce flashing",
                "Caps bright full-screen flashes. Applies at once."),
        }),
    };

    /// <summary>Dropdown choices per section header (placed after that section's check boxes).</summary>
    public static readonly (string Header, ChoiceOption[] Choices)[] ChoiceSections =
    {
        ("Accessibility", new[]
        {
            new ChoiceOption("tts_voice", "m_ttsVoice", "Speech voice",
                "Voice for text-to-speech. Applies at once.", "auto"),
            new ChoiceOption("tts_rate", "m_ttsRate", "Speech rate",
                "Speaking speed for text-to-speech. Applies at once.", "1.0"),
            new ChoiceOption("text_size", "m_textSize", "UI text size",
                "Scales text except fixed HUD bars and tooltips. Applies at once.", "100"),
        }),
    };

    // Built with plain loops, no LINQ: the page is made when the options dialog first opens, and LINQ over these value-type
    // records is generic code the precompiled images do not carry, so it was compiled at that open (over 100 methods).
    static readonly Option[] All = Flatten();
    static readonly ChoiceOption[] AllChoices = FlattenChoices();
    static readonly OwnRow[] Layout = BuildLayout();   // after All and AllChoices, which it reads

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

    static ChoiceOption[] FlattenChoices()
    {
        int n = 0;
        foreach (var s in ChoiceSections) n += s.Choices.Length;
        var all = new ChoiceOption[n];
        n = 0;
        foreach (var s in ChoiceSections)
            foreach (var c in s.Choices) all[n++] = c;
        return all;
    }

    static ChoiceOption[] SectionChoicesOf(string header)
    {
        for (int i = 0; i < ChoiceSections.Length; i++)
            if (ChoiceSections[i].Header == header) return ChoiceSections[i].Choices;
        return Array.Empty<ChoiceOption>();
    }

    /// <summary>Per section: a line before every section but the first, its header, then a check box and its note per choice,
    /// followed by any dropdown choices of that section (per shown choice when <paramref name="shown"/> /
    /// <paramref name="shownChoices"/> are given).</summary>
    static OwnRow[] BuildLayout(bool[] shown = null, bool[] shownChoices = null)
    {
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shown == null || shown[i]) count++;
        for (int i = 0; i < AllChoices.Length; i++)
            if (shownChoices == null || shownChoices[i]) count++;
        var rows = new OwnRow[2 * Sections.Length - 1 + 2 * count];
        int n = 0, k = 0, ck = 0;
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
            foreach (var c in SectionChoicesOf(Sections[i].Header))
            {
                if (shownChoices != null && !shownChoices[ck++]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Choice, c.Control, c.Label);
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
    readonly string[] choiceValues = new string[AllChoices.Length], choiceStored = new string[AllChoices.Length], choiceLocks = new string[AllChoices.Length];
    readonly bool[] choiceShown = new bool[AllChoices.Length];
    readonly IReadOnlyList<(string Value, string Label)>[] choiceItems = new IReadOnlyList<(string, string)>[AllChoices.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool all = true;
        for (int i = 0; i < All.Length; i++) all &= shown[i] = store.Shown(All[i].Key);
        for (int i = 0; i < AllChoices.Length; i++) all &= choiceShown[i] = store.Shown(AllChoices[i].Key);
        layout = all ? Layout : BuildLayout(shown, choiceShown);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every boolean choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Every dropdown choice of the page, shown or not.</summary>
    public static IReadOnlyList<ChoiceOption> Choices => AllChoices;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) => TryChoiceIndex(key, out int ci) ? choiceShown[ci] : shown[IndexOf(key)];

    /// <summary>The page's value of boolean <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's value of choice <paramref name="key"/> (what OK would keep).</summary>
    public string ChoiceValue(string key) { Load(); return choiceValues[ChoiceIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key) { Load(); return TryChoiceIndex(key, out int ci) ? choiceLocks[ci] : locks[IndexOf(key)]; }

    static int IndexOf(string key)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) return i;
        throw new ArgumentException("no experimental option " + key);
    }

    static bool TryChoiceIndex(string key, out int index)
    {
        for (int i = 0; i < AllChoices.Length; i++)
            if (AllChoices[i].Key == key) { index = i; return true; }
        index = -1;
        return false;
    }

    static int ChoiceIndexOf(string key) =>
        TryChoiceIndex(key, out int i) ? i : throw new ArgumentException("no experimental choice " + key);

    void Load()
    {
        if (loaded) return;
        for (int i = 0; i < All.Length; i++)
        {
            if (!shown[i]) continue;   // no row: never read, never written
            stored[i] = values[i] = store.Get(All[i].Key);
            locks[i] = store.Lock(All[i].Key);
        }
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            string v = store.GetChoice(AllChoices[i].Key);
            if (string.IsNullOrEmpty(v)) v = AllChoices[i].DefaultValue;
            choiceStored[i] = choiceValues[i] = v;
            choiceLocks[i] = store.Lock(AllChoices[i].Key);
            choiceItems[i] = store.ChoicesOf(AllChoices[i].Key);
        }
        loaded = true;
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
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = AllChoices[i];
            var items = choiceItems[i];
            int count = items?.Count ?? 0;
            if (count > 0)
            {
                var rows = new (string Label, int Index)[count];
                int sel = 0;
                for (int j = 0; j < count; j++)
                {
                    rows[j] = (items[j].Label, j);
                    if (string.Equals(items[j].Value, choiceValues[i], StringComparison.OrdinalIgnoreCase)) sel = j;
                }
                Tab.SetItemRows(c.Control, rows);
                Tab.SetMenuRowCount(c.Control, Math.Min(count, 6));
                Tab.SetSelectedIndex(c.Control, sel);
            }
            Tab.SetEnabled(c.Control, choiceLocks[i] == null && count > 0);
            Tab.SetText(NoteName(c.Control), choiceLocks[i] ?? c.Note);
        }
    }

    public override void ReadControls()
    {
        if (!loaded) return;
        for (int i = 0; i < All.Length; i++)
            if (shown[i] && locks[i] == null && Tab.IsSelected(All[i].Control) is bool on) values[i] = on;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var items = choiceItems[i];
            if (items != null && items.Count > 0 && Tab.GetSelectedIndex(AllChoices[i].Control) is int idx && idx >= 0 && idx < items.Count)
                choiceValues[i] = items[idx].Value;
        }
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown[i] && !string.Equals(choiceValues[i], choiceStored[i], StringComparison.OrdinalIgnoreCase)) return 1;
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to off / default.</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = false;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null) choiceValues[i] = AllChoices[i].DefaultValue;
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
        List<KeyValuePair<string, string>> changedChoices = null;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null && !string.Equals(choiceValues[i], choiceStored[i], StringComparison.OrdinalIgnoreCase))
                (changedChoices ??= new()).Add(new(AllChoices[i].Key, choiceValues[i]));
        if (changedChoices != null)
        {
            store.SaveChoices(changedChoices);
            Array.Copy(choiceValues, choiceStored, choiceValues.Length);
        }
    }
}
