namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a choice dropdown
/// (its <see cref="Name"/> is the dropdown's instance name, <see cref="Text"/> the label, <see cref="Items"/> the static
/// entries or null when filled dynamically from <see cref="IExperimentalStore.ChoicesOf"/>), or a note under the control
/// before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Choice }

public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text, string[] Items = null);

/// <summary>A page the client does not have, added to the options dialog as one more entry of its page list with one
/// category. The movie builds the tab from the dialog's own components (the Graphics tab's header text, section line,
/// check box and dropdown) only when the entry is first opened.</summary>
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
    /// <summary>The selected choice index (0 = default) in force now for a static-items dropdown option.</summary>
    int GetChoice(string key) => 0;
    /// <summary>The changed static-items choice rows the player may change: stored and put in force.</summary>
    void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values) { }
    /// <summary>The current string value of a dynamic dropdown option; empty/null uses the choice's default.</summary>
    string GetChoiceValue(string key) => "";
    /// <summary>The selectable (Value, Label) rows for a dynamic dropdown option (e.g. host TTS voices).</summary>
    IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) => Array.Empty<(string, string)>();
    /// <summary>Stores and applies the changed dynamic dropdown options.</summary>
    void SaveChoiceValues(IReadOnlyList<KeyValuePair<string, string>> values) { }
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

    /// <summary>A multi-value dropdown choice of the page: its settings key, dropdown control, label, note, and either
    /// static <paramref name="Items"/> (index 0 = default, stored by index) or dynamic string values from
    /// <see cref="IExperimentalStore.ChoicesOf"/> with <paramref name="DefaultValue"/>.</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, string[] Items, string DefaultValue = null)
    {
        public bool IsDynamic => Items == null;
    }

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
        ("Screenshots", new[]
        {
            new Option("screenshot_png", "m_screenshotPng", "Lossless PNG screenshots",
                "Saves PNG instead of JPEG. Applies at once."),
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
        ("Chat", new[]
        {
            new Option("chat_timestamps", "m_chatTimestamps", "Chat timestamps",
                "Show local [HH:MM] time on chat lines. Applies at once."),
            new Option("chat_timestamp_seconds", "m_chatTimestampSeconds", "Chat timestamps with seconds",
                "Show [HH:MM:SS] when timestamps are on. Applies at once."),
            new Option("chat_copy", "m_chatCopy", "Copy chat lines",
                "Right-click chat lines or names to copy. Applies at once."),
            new Option("chat_log_file", "m_chatLogFile", "Save chat log to file",
                "Write chat to disk (user://chatlogs). Applies at once."),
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

    /// <summary>The page's dropdown choices per section header. Entries whose header matches one in <see cref="Sections"/>
    /// appear right after that section's check boxes; the rest appear in their own sections after <see cref="Sections"/>.</summary>
    public static readonly (string Header, ChoiceOption[] Options)[] ChoiceSections =
    {
        ("Accessibility", new[]
        {
            new ChoiceOption("tts_voice", "m_ttsVoice", "Speech voice",
                "Voice for text-to-speech. Applies at once.", null, "auto"),
            new ChoiceOption("tts_rate", "m_ttsRate", "Speech rate",
                "Speaking speed for text-to-speech. Applies at once.", null, "1.0"),
            new ChoiceOption("text_size", "m_textSize", "UI text size",
                "Scales text except fixed HUD bars and tooltips. Applies at once.", null, "100"),
        }),
        ("Combat readability", new[]
        {
            new ChoiceOption("damage_text_scale", "m_damageTextScale", "Damage text size",
                "Overrides Interface slider (up to 200%). Applies at once.", ReadabilityOptions.DamageTextScaleLabels),
            new ChoiceOption("colour_blind", "m_colourBlind", "Colour-blind mode",
                "Remaps damage and enemy telegraphs. Applies at once.", ReadabilityOptions.ColourBlindLabels),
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
        foreach (var s in ChoiceSections) n += s.Options.Length;
        var all = new ChoiceOption[n];
        n = 0;
        foreach (var s in ChoiceSections)
            foreach (var o in s.Options) all[n++] = o;
        return all;
    }

    static bool HasSection(string header)
    {
        for (int i = 0; i < Sections.Length; i++)
            if (Sections[i].Header == header) return true;
        return false;
    }

    static ChoiceOption[] SectionChoicesOf(string header)
    {
        for (int i = 0; i < ChoiceSections.Length; i++)
            if (ChoiceSections[i].Header == header) return ChoiceSections[i].Options;
        return Array.Empty<ChoiceOption>();
    }

    /// <summary>Per section: a line before every section but the first, its header, then each shown control and its note
    /// (<paramref name="shown"/> indexed as <see cref="All"/>, <paramref name="choiceShown"/> as <see cref="AllChoices"/>).</summary>
    static OwnRow[] BuildLayout(bool[] shown = null, bool[] choiceShown = null)
    {
        int totalSections = Sections.Length;
        for (int i = 0; i < ChoiceSections.Length; i++)
            if (!HasSection(ChoiceSections[i].Header)) totalSections++;
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shown == null || shown[i]) count++;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown == null || choiceShown[i]) count++;
        var rows = new OwnRow[2 * totalSections - 1 + 2 * count];
        int n = 0, k = 0, sec = 0;
        for (int i = 0; i < Sections.Length; i++, sec++)
        {
            if (sec > 0) rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, Sections[i].Header);
            foreach (var o in Sections[i].Options)
            {
                if (shown != null && !shown[k++]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Check, o.Control, o.Label);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note);
            }
            foreach (var c in SectionChoicesOf(Sections[i].Header))
            {
                if (choiceShown != null && !choiceShown[ChoiceIndexOf(c.Key)]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Choice, c.Control, c.Label, c.Items);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(c.Control), c.Note);
            }
        }
        for (int i = 0; i < ChoiceSections.Length; i++)
        {
            if (HasSection(ChoiceSections[i].Header)) continue;
            if (sec++ > 0) rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, ChoiceSections[i].Header);
            foreach (var o in ChoiceSections[i].Options)
            {
                if (choiceShown != null && !choiceShown[ChoiceIndexOf(o.Key)]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Choice, o.Control, o.Label, o.Items);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note);
            }
        }
        return rows;
    }

    /// <summary>The note field under a check box or choice.</summary>
    public static string NoteName(string control) => control + "Note";

    readonly IExperimentalStore store;
    readonly bool[] values = new bool[All.Length], stored = new bool[All.Length], shown = new bool[All.Length];
    readonly string[] locks = new string[All.Length];
    readonly int[] choiceValues = new int[AllChoices.Length], choiceStored = new int[AllChoices.Length];
    readonly string[] choiceStringValues = new string[AllChoices.Length], choiceStringStored = new string[AllChoices.Length];
    readonly IReadOnlyList<(string Value, string Label)>[] choiceItems = new IReadOnlyList<(string, string)>[AllChoices.Length];
    readonly bool[] choiceShown = new bool[AllChoices.Length];
    readonly string[] choiceLocks = new string[AllChoices.Length];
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
    /// <summary>Every multi-value choice of the page, shown or not.</summary>
    public static IReadOnlyList<ChoiceOption> Choices => AllChoices;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) =>
        TryIndexOf(key, out int i) ? shown[i] : choiceShown[ChoiceIndexOf(key)];

    /// <summary>The page's boolean value of <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's selected index of multi-value choice <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) { Load(); return choiceValues[ChoiceIndexOf(key)]; }
    /// <summary>The page's string value of dynamic choice <paramref name="key"/> (what OK would keep).</summary>
    public string ChoiceStringValue(string key) { Load(); return choiceStringValues[ChoiceIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key) { Load(); return TryIndexOf(key, out int i) ? locks[i] : choiceLocks[ChoiceIndexOf(key)]; }

    static bool TryIndexOf(string key, out int index)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) { index = i; return true; }
        index = -1;
        return false;
    }

    static int IndexOf(string key)
    {
        if (TryIndexOf(key, out int i)) return i;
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
        TryChoiceIndex(key, out int i) ? i : throw new ArgumentException("no experimental option " + key);

    static int IndexOfDynamicValue(IReadOnlyList<(string Value, string Label)> items, string value)
    {
        if (items == null) return 0;
        for (int j = 0; j < items.Count; j++)
            if (string.Equals(items[j].Value, value, StringComparison.OrdinalIgnoreCase)) return j;
        return 0;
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
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = AllChoices[i];
            choiceLocks[i] = store.Lock(c.Key);
            if (c.IsDynamic)
            {
                string v = store.GetChoiceValue(c.Key);
                if (string.IsNullOrEmpty(v)) v = c.DefaultValue;
                choiceStringStored[i] = choiceStringValues[i] = v;
                choiceItems[i] = store.ChoicesOf(c.Key);
                choiceStored[i] = choiceValues[i] = IndexOfDynamicValue(choiceItems[i], v);
            }
            else
            {
                int v = store.GetChoice(c.Key);
                if ((uint)v >= (uint)c.Items.Length) v = 0;
                choiceStored[i] = choiceValues[i] = v;
            }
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
            if (c.IsDynamic)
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
                    Tab.SetItemRows(c.Control, rows);
                    Tab.SetMenuRowCount(c.Control, Math.Min(count, 6));
                    Tab.SetSelectedIndex(c.Control, sel);
                }
                Tab.SetEnabled(c.Control, choiceLocks[i] == null && count > 0);
                Tab.SetText(NoteName(c.Control), choiceLocks[i] ?? c.Note);
            }
            else
            {
                Tab.SetSelectedIndex(c.Control, choiceValues[i]);
                Tab.SetEnabled(c.Control, choiceLocks[i] == null);
                Tab.SetText(NoteName(c.Control), choiceLocks[i] ?? c.Note);
            }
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
            var c = AllChoices[i];
            if (c.IsDynamic)
            {
                var items = choiceItems[i];
                if (items != null && items.Count > 0 && Tab.GetSelectedIndex(c.Control) is int idx && idx >= 0 && idx < items.Count)
                {
                    choiceValues[i] = idx;
                    choiceStringValues[i] = items[idx].Value;
                }
            }
            else if (Tab.GetSelectedIndex(c.Control) is int idx && (uint)idx < (uint)c.Items.Length)
            {
                choiceValues[i] = idx;
            }
        }
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            if (AllChoices[i].IsDynamic)
            {
                if (!string.Equals(choiceStringValues[i], choiceStringStored[i], StringComparison.OrdinalIgnoreCase)) return 1;
            }
            else if (choiceValues[i] != choiceStored[i]) return 1;
        }
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
        Array.Copy(choiceStringStored, choiceStringValues, choiceStringValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to off / default (0 or DefaultValue).</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = false;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = AllChoices[i];
            if (c.IsDynamic)
            {
                choiceStringValues[i] = c.DefaultValue;
                choiceValues[i] = IndexOfDynamicValue(choiceItems[i], c.DefaultValue);
            }
            else choiceValues[i] = 0;
        }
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
        List<KeyValuePair<string, string>> changedStringChoices = null;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = AllChoices[i];
            if (c.IsDynamic)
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
            for (int i = 0; i < AllChoices.Length; i++)
                if (!AllChoices[i].IsDynamic) choiceStored[i] = choiceValues[i];
        }
        if (changedStringChoices != null)
        {
            store.SaveChoiceValues(changedStringChoices);
            for (int i = 0; i < AllChoices.Length; i++)
                if (AllChoices[i].IsDynamic)
                {
                    choiceStringStored[i] = choiceStringValues[i];
                    choiceStored[i] = choiceValues[i];
                }
        }
    }
}
