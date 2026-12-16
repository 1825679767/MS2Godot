namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a slider (with
/// <see cref="Min"/>, <see cref="Max"/> and <see cref="Step"/>) or a note under the control before it (a text field named
/// <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Slider }

public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text, float Min = 0f, float Max = 0f, float Step = 0f);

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
    /// <summary>The numeric value in force now for a slider key.</summary>
    float GetNumber(string key) => ExperimentalOptionPage.DefaultNumber(key);
    /// <summary>The changed numeric values of the slider rows the player may change: stored and put in force.</summary>
    void SaveNumbers(IReadOnlyList<KeyValuePair<string, float>> values) { }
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

    /// <summary>A check-box choice of the page: its settings key, check box, label and the note under it.</summary>
    public readonly record struct Option(string Key, string Control, string Label, string Note);

    /// <summary>A slider choice of the page: its settings key, slider control, label, note, range, snap step, default and unit.</summary>
    public readonly record struct SliderOption(string Key, string Control, string Label, string Note,
        float Min, float Max, float Step, float Default, string Unit);

    /// <summary>The page's sections and check-box choices, in order.</summary>
    public static readonly (string Header, Option[] Options)[] Sections =
    {
        ("Lighting", new[]
        {
            new Option("day_night", "m_dayNight", "Day and night cycle",
                "Time of day on towns and fields. Applies on the next map."),
        }),
        ("HDR monitor", new[]
        {
            new Option("hdr_output", "m_hdrOutput", "HDR monitor output",
                "Needs HDR display (Windows/Wayland). Applies at once."),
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
    };

    /// <summary>Slider choices attached to their owning section header.</summary>
    public static readonly (string Header, SliderOption[] Sliders)[] SectionSliders =
    {
        ("HDR monitor", new[]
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
    static readonly Option[] All = Flatten();
    static readonly SliderOption[] AllSliders = FlattenSliders();
    static readonly OwnRow[] Layout = BuildLayout();   // after All and AllSliders, which it reads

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

    static SliderOption[] SlidersForSection(string header)
    {
        for (int i = 0; i < SectionSliders.Length; i++)
            if (SectionSliders[i].Header == header) return SectionSliders[i].Sliders;
        return null;
    }

    /// <summary>Per section: a line before every section but the first, its header, then each check box + note and any
    /// section sliders + notes (filtered by <paramref name="shown"/> / <paramref name="sliderShown"/> when given).</summary>
    static OwnRow[] BuildLayout(bool[] shown = null, bool[] sliderShown = null)
    {
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shown == null || shown[i]) count++;
        for (int i = 0; i < AllSliders.Length; i++)
            if (sliderShown == null || sliderShown[i]) count++;
        var rows = new OwnRow[2 * Sections.Length - 1 + 2 * count];
        int n = 0, k = 0, sk = 0;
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
            if (SlidersForSection(Sections[i].Header) is { } sliders)
                foreach (var s in sliders)
                {
                    if (sliderShown != null && !sliderShown[sk++]) continue;
                    rows[n++] = new OwnRow(OwnRowKind.Slider, s.Control, s.Label, s.Min, s.Max, s.Step);
                    rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(s.Control), SliderNoteText(s, s.Default));
                }
        }
        return rows;
    }

    /// <summary>The note field under a check box or slider.</summary>
    public static string NoteName(string control) => control + "Note";

    /// <summary>The label field beside a slider.</summary>
    public static string LabelName(string control) => control + "Label";

    /// <summary>Formatted note text for a slider showing its current value and unit.</summary>
    public static string SliderNoteText(in SliderOption s, float value) =>
        $"{(int)MathF.Round(value)}{s.Unit}. {s.Note}";

    /// <summary>Default numeric value of a slider key.</summary>
    public static float DefaultNumber(string key)
    {
        for (int i = 0; i < AllSliders.Length; i++)
            if (AllSliders[i].Key == key) return AllSliders[i].Default;
        throw new ArgumentException("no experimental slider " + key);
    }

    readonly IExperimentalStore store;
    readonly bool[] values = new bool[All.Length], stored = new bool[All.Length], shown = new bool[All.Length];
    readonly string[] locks = new string[All.Length];
    readonly float[] sliderValues = new float[AllSliders.Length], sliderStored = new float[AllSliders.Length];
    readonly bool[] sliderShown = new bool[AllSliders.Length];
    readonly string[] sliderLocks = new string[AllSliders.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool all = true;
        for (int i = 0; i < All.Length; i++) all &= shown[i] = store.Shown(All[i].Key);
        for (int i = 0; i < AllSliders.Length; i++) all &= sliderShown[i] = store.Shown(AllSliders[i].Key);
        layout = all ? Layout : BuildLayout(shown, sliderShown);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every check-box choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Every slider choice of the page, shown or not.</summary>
    public static IReadOnlyList<SliderOption> Sliders => AllSliders;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) => TryIndexOf(key, out int i) ? shown[i] : sliderShown[SliderIndexOf(key)];

    /// <summary>The page's boolean value of <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's numeric value of slider <paramref name="key"/> (what OK would keep).</summary>
    public float SliderValue(string key) { Load(); return sliderValues[SliderIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key)
    {
        Load();
        return TryIndexOf(key, out int i) ? locks[i] : sliderLocks[SliderIndexOf(key)];
    }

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

    static int SliderIndexOf(string key)
    {
        for (int i = 0; i < AllSliders.Length; i++)
            if (AllSliders[i].Key == key) return i;
        throw new ArgumentException("no experimental slider " + key);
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
        for (int i = 0; i < AllSliders.Length; i++)
        {
            if (!sliderShown[i]) continue;
            var s = AllSliders[i];
            sliderStored[i] = sliderValues[i] = HdrDisplay.Snap(store.GetNumber(s.Key), s.Min, s.Max, s.Step, s.Default);
            sliderLocks[i] = store.Lock(s.Key);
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
        for (int i = 0; i < AllSliders.Length; i++)
        {
            if (!sliderShown[i]) continue;
            var s = AllSliders[i];
            Tab.SetRange(s.Control, s.Min, s.Max);
            Tab.SetValue(s.Control, sliderValues[i]);
            Tab.SetEnabled(s.Control, sliderLocks[i] == null);
            Tab.SetText(NoteName(s.Control), sliderLocks[i] ?? SliderNoteText(s, sliderValues[i]));
        }
        Tab.TakeOwnSliderChanged();
    }

    public override void ReadControls()
    {
        if (!loaded) return;
        for (int i = 0; i < All.Length; i++)
            if (shown[i] && locks[i] == null && Tab.IsSelected(All[i].Control) is bool on) values[i] = on;
        SyncSliders();
    }

    /// <summary>Refreshes slider note text live while the player drags a thumb (0 allocations when idle, whether the
    /// dialog is closed, on another tab, or idle on this tab).</summary>
    public override void Update()
    {
        if (!Active || !loaded || !Tab.TakeOwnSliderChanged()) return;
        SyncSliders();
    }

    void SyncSliders()
    {
        for (int i = 0; i < AllSliders.Length; i++)
        {
            if (!sliderShown[i] || sliderLocks[i] != null) continue;
            var s = AllSliders[i];
            if (Tab.GetValue(s.Control) is float v)
            {
                float snapped = HdrDisplay.Snap(v, s.Min, s.Max, s.Step, s.Default);
                if (snapped != sliderValues[i])
                {
                    sliderValues[i] = snapped;
                    Tab.SetText(NoteName(s.Control), SliderNoteText(s, snapped));
                }
            }
        }
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        for (int i = 0; i < AllSliders.Length; i++)
            if (sliderValues[i] != sliderStored[i]) return 1;
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
        Array.Copy(sliderStored, sliderValues, sliderValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to off / default.</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = false;
        for (int i = 0; i < AllSliders.Length; i++)
            if (sliderLocks[i] == null) sliderValues[i] = AllSliders[i].Default;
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
        List<KeyValuePair<string, float>> changedNumbers = null;
        for (int i = 0; i < AllSliders.Length; i++)
            if (sliderLocks[i] == null && sliderValues[i] != sliderStored[i])
                (changedNumbers ??= new()).Add(new(AllSliders[i].Key, sliderValues[i]));
        if (changedNumbers != null)
        {
            store.SaveNumbers(changedNumbers);
            Array.Copy(sliderValues, sliderStored, sliderValues.Length);
        }
    }
}
