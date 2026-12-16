namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a choice dropdown
/// (its <see cref="Name"/> is the dropdown's instance name, <see cref="Text"/> the label, <see cref="Items"/> the entries,
/// with optional companion custom text input <see cref="SecondaryName"/>), a slider, or a note under the control before it.</summary>
public enum OwnRowKind { Header, Line, Check, Note, Choice, Slider }

public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text,
    string[] Items = null, float Min = 0, float Max = 0, float Step = 1, string SecondaryName = null);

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
}

/// <summary>Where the experimental options are kept: the game's own settings (not the client's option file).</summary>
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
    /// <summary>Whether the page has a row for <paramref name="key"/> at all (a choice that needs something the player adds,
    /// such as the denoiser plugin, has none without it). Asked once, as the page is made.</summary>
    bool Shown(string key) => true;
    /// <summary>The selected choice index (0 = default) in force now for a dropdown option.</summary>
    int GetChoice(string key) => 0;
    /// <summary>The changed choice rows the player may change: stored and put in force.</summary>
    void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values) { }
}

/// <summary>
/// The Experimental page: our own choices that the client never had, all defaulting to today's behaviour. Its key comes after
/// every key of the client's pages, so their order and indices stay the client's; the dialog shows it at the movie index
/// the host gives it (<see cref="GameOptionDialog.AddOwnPage"/>). The values live in the game's settings
/// (<see cref="IExperimentalStore"/>); nothing here touches the client's option file. The store is read when the page
/// is first filled, not when the dialog opens.
/// </summary>
public sealed class ExperimentalOptionPage : OptionPage, IOwnOptionTab
{
    public const int Key = 17;

    /// <summary>A boolean check-box choice of the page: its settings key, check box, label and the note under it.</summary>
    public readonly record struct Option(string Key, string Control, string Label, string Note);

    /// <summary>Kind of integer control on the Experimental page.</summary>
    public enum IntKind { Dropdown, Slider }

    /// <summary>An integer choice of the page (dropdown or slider), with optional companion custom text input.</summary>
    public readonly record struct IntOption(
        string Key, string Control, string Label, string Note, IntKind Kind, int Default,
        string[] Choices = null, int[] ChoiceValues = null, string CustomControl = null,
        int Min = 0, int Max = 0, int Step = 1, string Unit = "");

    /// <summary>One entry inside a section: either a boolean check box or an integer control.</summary>
    public readonly record struct SectionItem(Option? Bool, IntOption? Int);

    static SectionItem B(string key, string control, string label, string note) => new(new Option(key, control, label, note), null);
    static SectionItem Drop(string key, string control, string label, string note, int def, string[] choices, int[] values, string customControl = null) =>
        new(null, new IntOption(key, control, label, note, IntKind.Dropdown, def, choices, values, customControl));
    static SectionItem Slide(string key, string control, string label, string note, int def, int min, int max, int step, string unit = "") =>
        new(null, new IntOption(key, control, label, note, IntKind.Slider, def, Min: min, Max: max, Step: step, Unit: unit));

    /// <summary>The page's sections and choices, in order.</summary>
    public static readonly (string Header, SectionItem[] Items)[] PageSections =
    {
        ("Frame rate", new[]
        {
            Drop("frame_limit", "m_frameLimit", "Frame limit",
                "Foreground FPS cap (Custom 10-1000). Applies at once.",
                0, FrameLimiter.PresetLabels, FrameLimiter.Presets, "m_frameLimitCustom"),
            B("bg_frame_limit_on", "m_bgFrameLimitOn", "Limit frame rate in background",
                "Caps FPS when unfocused or minimized. Applies at once."),
            Drop("bg_frame_limit", "m_bgFrameLimit", "Background limit",
                "Background FPS cap (default 30). Applies at once.",
                FrameLimiter.DefaultBgFps, FrameLimiter.BgPresetLabels, FrameLimiter.BgPresets),
            Slide("bg_volume", "m_bgVolume", "Background volume",
                "Volume when unfocused (Play in background on). Live.",
                FrameLimiter.DefaultBgVolume, FrameLimiter.MinBgVolume, FrameLimiter.MaxBgVolume, 5, "%"),
        }),
        ("Display", new[]
        {
            Slide("ui_scale", "m_uiScale", "UI scale",
                "Scales crisp vector UI (100-200%). Applies at once.",
                GameOption.Interface.DefaultExperimentalScale,
                GameOption.Interface.MinExperimentalScale, GameOption.Interface.MaxExperimentalScale, 10, "%"),
            Drop("hud_max_aspect", "m_hudMaxAspect", "HUD aspect limit",
                "Centers HUD on 21:9/32:9 ultrawide. Applies at once.",
                0, CameraOptions.HudAspectLabels, CameraOptions.HudAspectValues),
        }),
        ("Camera", new[]
        {
            Slide("camera_fov", "m_cameraFov", "Field of view",
                "Adjusts field camera FOV (0 = default). Applies at once.",
                CameraOptions.DefaultExtraFovDeg, CameraOptions.MinExtraFovDeg, CameraOptions.MaxExtraFovDeg, 5, "deg"),
            Slide("camera_zoom_max", "m_cameraZoomMax", "Max zoom-out",
                "Extends follow camera zoom-out range. Applies at once.",
                CameraOptions.DefaultZoomMaxPercent, CameraOptions.MinZoomMaxPercent, CameraOptions.MaxZoomMaxPercent, 25, "%"),
        }),
        ("Lighting", new[]
        {
            B("day_night", "m_dayNight", "Day and night cycle",
                "Time of day on towns and fields. Applies on the next map."),
        }),
        ("Performance", new[]
        {
            B("fsr", "m_fsr", "Render the 3D world smaller (FSR 1)",
                "Draws the world smaller and upscales it. Applies at once."),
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
        ("Screenshots", new[]
        {
            B("screenshot_png", "m_screenshotPng", "Lossless PNG screenshots",
                "Saves PNG instead of JPEG. Applies at once."),
        }),
        ("Ray tracing", new[]
        {
            B("path_tracing", "m_pathTracing", "Path tracing",
                "Traced light, shadows and bounces. Applies after a restart."),
            B("rt_shadows", "m_rtShadows", "Ray traced shadows",
                "Traced sun shadows. Applies on the next map."),
            B("rt_ao", "m_rtAo", "Ray traced ambient occlusion",
                "Traced shade in corners. Applies on the next map."),
            B("pt_ray_reconstruction", "m_ptRayReconstruction", "DLSS Ray Reconstruction",
                "Your plugin denoises the trace. Applies on the next map."),
            B("pt_rr_upscale", "m_ptRrUpscale", "Ray Reconstruction upscaling",
                "Needs Ray Reconstruction on. Applies on the next map."),
            B("pt_effect_glow", "m_ptEffectGlow", "Effect glow lights",
                "Skill glows light the scene. Applies on the next map."),
        }),
        ("Chat", new[]
        {
            B("chat_timestamps", "m_chatTimestamps", "Chat timestamps",
                "Show local [HH:MM] time on chat lines. Applies at once."),
            B("chat_timestamp_seconds", "m_chatTimestampSeconds", "Chat timestamps with seconds",
                "Show [HH:MM:SS] when timestamps are on. Applies at once."),
            B("chat_copy", "m_chatCopy", "Copy chat lines",
                "Right-click chat lines or names to copy. Applies at once."),
            B("chat_log_file", "m_chatLogFile", "Save chat log to file",
                "Write chat to disk (user://chatlogs). Applies at once."),
        }),
    };

    /// <summary>A multi-value choice of the page: its settings key, dropdown control, label, note and item labels (index 0 = default).</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, string[] Items);

    /// <summary>The page's multi-value sections, shown after <see cref="Sections"/> in their own groups.</summary>
    public static readonly (string Header, ChoiceOption[] Options)[] ChoiceSections =
    {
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
    static readonly Option[] All = FlattenBools();
    static readonly IntOption[] AllInts = FlattenInts();
    static readonly ChoiceOption[] AllChoices = FlattenChoices();
    static readonly OwnRow[] Layout = BuildLayout();   // after All, AllInts and AllChoices, which it reads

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

    /// <summary>Per section: a line before every section but the first, its header, then each shown control and its note.</summary>
    static OwnRow[] BuildLayout(bool[] shownBools = null, bool[] shownInts = null, bool[] choiceShown = null)
    {
        int totalSections = PageSections.Length + ChoiceSections.Length;
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shownBools == null || shownBools[i]) count++;
        for (int i = 0; i < AllInts.Length; i++)
            if (shownInts == null || shownInts[i]) count++;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown == null || choiceShown[i]) count++;
        var rows = new OwnRow[2 * totalSections - 1 + 2 * count];
        int n = 0, kb = 0, ki = 0, sec = 0;
        for (int i = 0; i < PageSections.Length; i++, sec++)
        {
            if (sec > 0) rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, PageSections[i].Header);
            foreach (var item in PageSections[i].Items)
            {
                if (item.Bool is { } o)
                {
                    if (shownBools != null && !shownBools[kb++]) continue;
                    rows[n++] = new OwnRow(OwnRowKind.Check, o.Control, o.Label);
                    rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note);
                }
                else if (item.Int is { } x)
                {
                    if (shownInts != null && !shownInts[ki++]) continue;
                    if (x.Kind == IntKind.Dropdown)
                        rows[n++] = new OwnRow(OwnRowKind.Choice, x.Control, x.Label, x.Choices, SecondaryName: x.CustomControl);
                    else
                        rows[n++] = new OwnRow(OwnRowKind.Slider, x.Control, x.Label, Min: x.Min, Max: x.Max, Step: x.Step);
                    rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(x.Control), x.Note);
                }
            }
        }
        int ck = 0;
        for (int i = 0; i < ChoiceSections.Length; i++, sec++)
        {
            if (sec > 0) rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, ChoiceSections[i].Header);
            foreach (var o in ChoiceSections[i].Options)
            {
                if (choiceShown != null && !choiceShown[ck++]) continue;
                rows[n++] = new OwnRow(OwnRowKind.Choice, o.Control, o.Label, o.Items);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note);
            }
        }
        return rows;
    }

    /// <summary>The note field under a control.</summary>
    public static string NoteName(string control) => control + "Note";

    /// <summary>The label field beside a dropdown or slider.</summary>
    public static string LabelName(string control) => control + "Label";

    /// <summary>The value readout field beside a slider.</summary>
    public static string ValueName(string control) => control + "Value";

    /// <summary>Default integer value of <paramref name="key"/> (0 when unknown).</summary>
    public static int DefaultInt(string key)
    {
        for (int i = 0; i < AllInts.Length; i++)
            if (AllInts[i].Key == key) return AllInts[i].Default;
        return 0;
    }

    readonly IExperimentalStore store;
    readonly bool[] values = new bool[All.Length], stored = new bool[All.Length], shown = new bool[All.Length];
    readonly string[] locks = new string[All.Length];
    readonly int[] intValues = new int[AllInts.Length], intStored = new int[AllInts.Length];
    readonly bool[] intShown = new bool[AllInts.Length];
    readonly string[] intLocks = new string[AllInts.Length];
    readonly int[] choiceValues = new int[AllChoices.Length], choiceStored = new int[AllChoices.Length];
    readonly bool[] choiceShown = new bool[AllChoices.Length];
    readonly string[] choiceLocks = new string[AllChoices.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool all = true;
        for (int i = 0; i < All.Length; i++) all &= shown[i] = store.Shown(All[i].Key);
        for (int i = 0; i < AllInts.Length; i++) all &= intShown[i] = store.Shown(AllInts[i].Key);
        for (int i = 0; i < AllChoices.Length; i++) all &= choiceShown[i] = store.Shown(AllChoices[i].Key);
        layout = all ? Layout : BuildLayout(shown, intShown, choiceShown);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every boolean check-box choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Every integer choice (dropdown or slider) of the page, shown or not.</summary>
    public static IReadOnlyList<IntOption> IntOptions => AllInts;
    /// <summary>Every multi-value choice of the page, shown or not.</summary>
    public static IReadOnlyList<ChoiceOption> Choices => AllChoices;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key)
    {
        int bi = FindBool(key);
        if (bi >= 0) return shown[bi];
        int ii = FindInt(key);
        if (ii >= 0) return intShown[ii];
        int ci = FindChoice(key);
        if (ci >= 0) return choiceShown[ci];
        throw new ArgumentException("no experimental option " + key);
    }

    /// <summary>The page's value of boolean <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's value of integer <paramref name="key"/> (what OK would keep).</summary>
    public int IntValue(string key) { Load(); return intValues[IntIndexOf(key)]; }
    /// <summary>The page's selected index of multi-value choice <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) { Load(); return choiceValues[ChoiceIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key)
    {
        Load();
        int bi = FindBool(key);
        if (bi >= 0) return locks[bi];
        int ii = FindInt(key);
        if (ii >= 0) return intLocks[ii];
        int ci = FindChoice(key);
        if (ci >= 0) return choiceLocks[ci];
        throw new ArgumentException("no experimental option " + key);
    }

    static int FindBool(string key)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) return i;
        return -1;
    }

    static int FindInt(string key)
    {
        for (int i = 0; i < AllInts.Length; i++)
            if (AllInts[i].Key == key) return i;
        return -1;
    }

    static int FindChoice(string key)
    {
        for (int i = 0; i < AllChoices.Length; i++)
            if (AllChoices[i].Key == key) return i;
        return -1;
    }

    static int IndexOf(string key)
    {
        int i = FindBool(key);
        return i >= 0 ? i : throw new ArgumentException("no experimental option " + key);
    }

    static int IntIndexOf(string key)
    {
        int i = FindInt(key);
        return i >= 0 ? i : throw new ArgumentException("no experimental int option " + key);
    }

    static int ChoiceIndexOf(string key)
    {
        int i = FindChoice(key);
        return i >= 0 ? i : throw new ArgumentException("no experimental option " + key);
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
        for (int i = 0; i < AllInts.Length; i++)
        {
            if (!intShown[i]) continue;
            intStored[i] = intValues[i] = store.GetInt(AllInts[i].Key);
            intLocks[i] = store.Lock(AllInts[i].Key);
        }
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            int v = store.GetChoice(AllChoices[i].Key);
            if ((uint)v >= (uint)AllChoices[i].Items.Length) v = 0;
            choiceStored[i] = choiceValues[i] = v;
            choiceLocks[i] = store.Lock(AllChoices[i].Key);
        }
        loaded = true;
    }

    /// <summary>The dialog loads (n 0): the store is read again at the next fill, so a value set elsewhere shows.</summary>
    public override void Open(int n)
    {
        if (n == 0) loaded = false;
        base.Open(n);
    }

    static int DropdownIndexOf(in IntOption o, int value)
    {
        if (o.Key == "frame_limit") return FrameLimiter.PresetIndexOf(value);
        if (o.Key == "bg_frame_limit") return FrameLimiter.BgPresetIndexOf(value);
        if (o.ChoiceValues != null)
            for (int i = 0; i < o.ChoiceValues.Length; i++)
                if (o.ChoiceValues[i] == value) return i;
        return 0;
    }

    static string FormatSliderValue(in IntOption o, int value) =>
        o.Unit == "deg" ? (value == 0 ? "Default" : (value > 0 ? "+" + value + " deg" : value + " deg"))
        : o.Unit == "0.1" ? RenderFilterOptions.FsrSharpnessConfigText(value)
        : string.IsNullOrEmpty(o.Unit) ? value.ToString() : value + o.Unit;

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
        for (int i = 0; i < AllInts.Length; i++)
        {
            if (!intShown[i]) continue;
            var o = AllInts[i];
            bool enabled = intLocks[i] == null;
            if (o.Kind == IntKind.Dropdown)
            {
                int idx = DropdownIndexOf(o, intValues[i]);
                Tab.SetSelectedIndex(o.Control, idx);
                Tab.SetEnabled(o.Control, enabled);
                if (o.CustomControl != null)
                {
                    Tab.SetText(o.CustomControl, intValues[i] > 0 ? intValues[i].ToString() : "");
                    Tab.SetEnabled(o.CustomControl, enabled);
                }
            }
            else
            {
                Tab.SetRange(o.Control, o.Min, o.Max);
                Tab.SetValue(o.Control, intValues[i]);
                Tab.SetEnabled(o.Control, enabled);
                Tab.SetText(ValueName(o.Control), FormatSliderValue(o, intValues[i]));
            }
            Tab.SetText(NoteName(o.Control), intLocks[i] ?? o.Note);
        }
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var o = AllChoices[i];
            Tab.SetSelectedIndex(o.Control, choiceValues[i]);
            Tab.SetEnabled(o.Control, choiceLocks[i] == null);
            Tab.SetText(NoteName(o.Control), choiceLocks[i] ?? o.Note);
        }
    }

    public override void ReadControls()
    {
        if (!loaded) return;
        for (int i = 0; i < All.Length; i++)
            if (shown[i] && locks[i] == null && Tab.IsSelected(All[i].Control) is bool on) values[i] = on;
        for (int i = 0; i < AllInts.Length; i++)
        {
            if (!intShown[i] || intLocks[i] != null) continue;
            var o = AllInts[i];
            if (o.Kind == IntKind.Dropdown)
            {
                if (Tab.GetSelectedIndex(o.Control) is not int idx) continue;
                if (o.Key == "frame_limit")
                    intValues[i] = FrameLimiter.ForegroundFromControls(idx, o.CustomControl != null ? Tab.GetText(o.CustomControl) : null, intValues[i]);
                else if (o.Key == "bg_frame_limit")
                    intValues[i] = FrameLimiter.BgFromIndex(idx);
                else if (o.ChoiceValues != null && (uint)idx < (uint)o.ChoiceValues.Length)
                    intValues[i] = o.ChoiceValues[idx];
            }
            else if (Tab.GetValue(o.Control) is float v)
            {
                int rounded = (int)MathF.Round(v);
                if (o.Step > 1) rounded = o.Min + (int)MathF.Round((rounded - o.Min) / (float)o.Step) * o.Step;
                intValues[i] = Math.Clamp(rounded, o.Min, o.Max);
                Tab.SetText(ValueName(o.Control), FormatSliderValue(o, intValues[i]));
            }
        }
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceShown[i] && choiceLocks[i] == null && Tab.GetSelectedIndex(AllChoices[i].Control) is int idx
                && (uint)idx < (uint)AllChoices[i].Items.Length)
                choiceValues[i] = idx;
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        for (int i = 0; i < AllInts.Length; i++)
            if (intValues[i] != intStored[i]) return 1;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceValues[i] != choiceStored[i]) return 1;
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(intStored, intValues, intValues.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to its default (today's behaviour).</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = false;
        for (int i = 0; i < AllInts.Length; i++)
            if (intLocks[i] == null) intValues[i] = AllInts[i].Default;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceLocks[i] == null) choiceValues[i] = 0;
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
        List<KeyValuePair<string, int>> changedInts = null;
        for (int i = 0; i < AllInts.Length; i++)
            if (intLocks[i] == null && intValues[i] != intStored[i])
                (changedInts ??= new()).Add(new(AllInts[i].Key, intValues[i]));
        if (changed != null)
        {
            store.Save(changed);
            Array.Copy(values, stored, values.Length);
        }
        if (changedInts != null)
        {
            store.SaveInts(changedInts);
            Array.Copy(intValues, intStored, intValues.Length);
        }
        List<KeyValuePair<string, int>> changedChoices = null;
        for (int i = 0; i < AllChoices.Length; i++)
            if (choiceLocks[i] == null && choiceValues[i] != choiceStored[i])
                (changedChoices ??= new()).Add(new(AllChoices[i].Key, choiceValues[i]));
        if (changedChoices != null)
        {
            store.SaveChoices(changedChoices);
            Array.Copy(choiceValues, choiceStored, choiceValues.Length);
        }
    }
}
