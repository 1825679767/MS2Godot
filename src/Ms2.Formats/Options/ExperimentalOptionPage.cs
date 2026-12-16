namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), a choice dropdown
/// (its <see cref="Name"/> is the dropdown's instance name, <see cref="Text"/> the label, <see cref="Items"/> the static
/// entries or null when supplied dynamically by <see cref="IExperimentalStore.Choices"/> or
/// <see cref="IExperimentalStore.ChoicesOf"/>), a slider (with <see cref="Min"/>, <see cref="Max"/> and <see cref="Step"/>),
/// an action button (its <see cref="Name"/> is the button's instance name, its <see cref="Text"/> the label) or a note under
/// the control before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Choice, Slider, Button }

public readonly record struct OwnRow(OwnRowKind Kind, string Name, string Text, string[] Items = null, float Min = 0f, float Max = 0f, float Step = 0f);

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
/// The Experimental page: our own graphics choices that the client never had, all off by default. Its key comes after
/// every key of the client's pages, so their order and indices stay the client's; the dialog shows it at the movie index
/// the host gives it (<see cref="GameOptionDialog.AddOwnPage"/>). The values live in the game's settings
/// (<see cref="IExperimentalStore"/>); nothing here touches the client's option file. The store is read when the page
/// is first filled, not when the dialog opens.
/// </summary>
public sealed class ExperimentalOptionPage : OptionPage, IOwnOptionTab
{
    public const int Key = 17;

    /// <summary>A check-box choice of the page: its settings key, check box, label, the note under it, and its Reset default.</summary>
    public readonly record struct Option(string Key, string Control, string Label, string Note, bool Default = false);

    /// <summary>An action button on the page (invokes <see cref="IExperimentalStore.InvokeAction"/> when clicked).</summary>
    public readonly record struct ActionItem(string Key, string Control, string Label, string Note);

    /// <summary>Action buttons shown under the Settings backup section.</summary>
    public static readonly ActionItem[] Actions =
    {
        new("export_settings", "m_exportSettings", "Export settings...",
            "Save keybinds, UI layout, options and settings.cfg."),
        new("import_settings", "m_importSettings", "Import settings...",
            "Restore backup after saving a copy of current files."),
    };

    /// <summary>A slider choice of the page: its settings key, slider control, label, note, range, snap step, default and unit.</summary>
    public readonly record struct SliderOption(string Key, string Control, string Label, string Note,
        float Min, float Max, float Step, float Default, string Unit);

    /// <summary>A multi-value dropdown choice of the page: its settings key, dropdown control, label, note, and either
    /// static <paramref name="Items"/> (index 0 = default, stored by index), dynamic int rows from
    /// <see cref="IExperimentalStore.Choices"/> (<see cref="DefaultValue"/>), or dynamic string rows from
    /// <see cref="IExperimentalStore.ChoicesOf"/> (<see cref="DefaultStringValue"/>).</summary>
    public readonly record struct ChoiceOption(string Key, string Control, string Label, string Note, string[] Items, int DefaultValue = 0, string DefaultStringValue = null)
    {
        public ChoiceOption(string key, string control, string label, string note, string[] items, string defaultStringValue)
            : this(key, control, label, note, items, 0, defaultStringValue) { }
        /// <summary>True when dropdown rows come dynamically from <see cref="IExperimentalStore.Choices"/> (int values).</summary>
        public bool IsDynamicInt => Items == null && DefaultStringValue == null;
        /// <summary>True when dropdown rows come dynamically from <see cref="IExperimentalStore.ChoicesOf"/> (string values).</summary>
        public bool IsDynamicString => Items == null && DefaultStringValue != null;
        /// <summary>True when dropdown rows are supplied dynamically by the store.</summary>
        public bool IsDynamic => Items == null;
    }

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
        ("Interface", new[]
        {
            new Option("remember_utility_panels", "m_rememberUtilityPanels", "Remember utility panel state",
                "Keep DPS, quest guide and minimap state. Applies at once."),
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
        ("Combat", new[]
        {
            new Option("original_hit_shake", "m_originalHitShake", "Original enemy hit-shake",
                "Original per-frame enemy jitter. Applies at once."),
            new Option("buff_expiring_pulse", "m_buffExpiringPulse", "Expiring buff/debuff pulse",
                "Gently pulses icons under 3s left. Applies at once."),
            new Option("damage_number_spread", "m_damageNumberSpread", "Spread rapid damage numbers",
                "Alternates rapid hits left and right. Applies at once."),
            new Option(CombatOptions.QuickslotUnusableCuesKey, "m_quickslotUnusableCues", "Distinct unusable quickslot cues",
                "Tints unusable slots by reason. Applies at once."),
            new Option(CombatOptions.InactiveBarCooldownsKey, "m_inactiveBarCooldowns", "Off-bar cooldown tracker",
                "Shows cooldowns from other pages. Applies at once."),
        }),
        ("Tab-out alerts", new[]
        {
            new Option("alert_flash", "m_alertFlash", "Flash taskbar when tabbed out",
                "Flashes the taskbar when unfocused. Applies at once.", Default: false),
            new Option("alert_desktop", "m_alertDesktop", "Desktop notification when tabbed out",
                "Shows an OS notice when unfocused. Applies at once.", Default: false),
            new Option("alert_whisper", "m_alertWhisper", "Alert on whisper",
                "Alerts on incoming whispers. Applies at once.", Default: true),
            new Option("alert_party_invite", "m_alertPartyInvite", "Alert on party invite",
                "Alerts on party invitations. Applies at once.", Default: true),
            new Option("alert_trade_request", "m_alertTradeRequest", "Alert on trade request",
                "Alerts on incoming trade requests. Applies at once.", Default: true),
            new Option("alert_ready_check", "m_alertReadyCheck", "Alert on ready check",
                "Alerts on party or dungeon ready checks. Applies at once.", Default: true),
            new Option("alert_guild_invite", "m_alertGuildInvite", "Alert on guild invite",
                "Alerts on guild invitations. Applies at once.", Default: true),
            new Option("alert_own_death", "m_alertOwnDeath", "Alert on own death",
                "Alerts when your character dies. Applies at once.", Default: true),
        }),
        ("Privacy", new[]
        {
            new Option("streamer_mode", "m_streamerMode", "Streamer mode",
                "Hides names, whispers, guild and server. Applies at once.", Default: false),
        }),
        ("Updates", new[]
        {
            new Option("update_check", "m_updateCheck", "Check for client updates",
                "Fetches release list once a day. Applies after a restart.", Default: false),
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
        ("Discord", new[]
        {
            new Option("discord_presence", "m_discordPresence", "Discord Rich Presence",
                "Show status, level and job in Discord. Applies at once."),
            new Option("discord_hide_map", "m_discordHideMap", "Hide map name in Discord",
                "Hide map and dungeon names in Discord. Applies at once."),
        }),
    };

    /// <summary>The page's dropdown choices per section header. Entries whose header matches one in <see cref="Sections"/>
    /// appear right after that section's check boxes; the rest appear in their own sections after <see cref="Sections"/>.</summary>
    public static readonly (string Header, ChoiceOption[] Options)[] ChoiceSections =
    {
        ("Combat", new[]
        {
            new ChoiceOption("low_hp_urgency", "m_lowHpUrgency", "Low-HP urgency",
                "Ramps red pulse below 15% HP. Applies at once.", CombatOptions.LowHpUrgencyLabels),
            new ChoiceOption("boss_debuff_filter", "m_bossDebuffFilter", "Boss debuff filter",
                "Choose which debuffs show on bosses. Applies at once.", CombatOptions.BossDebuffFilterLabels),
            new ChoiceOption("boss_hp_format", "m_bossHpFormat", "Boss HP format",
                "Formats upper HP bar with units and %. Applies at once.", CombatNumberOptions.BossHpFormatLabels),
            new ChoiceOption("damage_number_format", "m_damageNumberFormat", "Damage number format",
                "Groups digits or compacts to K/M/B. Applies at once.", CombatNumberOptions.DamageNumberFormatLabels),
            new ChoiceOption(CombatOptions.CooldownReadyAlertKey, "m_cooldownReadyAlert", "Cooldown-ready alert",
                "Chime and icon on ready skills. Applies at once.", CombatOptions.CooldownReadyLabels),
        }),
        ("Accessibility", new[]
        {
            new ChoiceOption("tts_voice", "m_ttsVoice", "Speech voice",
                "Voice for text-to-speech. Applies at once.", null, "auto"),
            new ChoiceOption("tts_rate", "m_ttsRate", "Speech rate",
                "Speaking speed for text-to-speech. Applies at once.", null, "1.0"),
            new ChoiceOption("text_size", "m_textSize", "UI text size",
                "Scales reading text (not fixed HUD). Applies at once.", null, "100"),
        }),
        ("Combat readability", new[]
        {
            new ChoiceOption("damage_text_scale", "m_damageTextScale", "Damage text size",
                "Overrides Interface slider (up to 200%). Applies at once.", ReadabilityOptions.DamageTextScaleLabels),
            new ChoiceOption("colour_blind", "m_colourBlind", "Colour-blind mode",
                "Remaps damage and enemy telegraphs. Applies at once.", ReadabilityOptions.ColourBlindLabels),
        }),
        ("Display", new[]
        {
            new ChoiceOption("monitor", "m_monitor", "Display monitor",
                "Monitor for full screen and window. Applies at once.", null, MonitorChoice.Primary),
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
    static readonly ChoiceOption[] AllChoices = FlattenChoices();
    static readonly OwnRow[] Layout = BuildLayout();   // after All, AllSliders and AllChoices, which it reads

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
    /// (<paramref name="shown"/> indexed as <see cref="All"/>, <paramref name="sliderShown"/> as <see cref="AllSliders"/>,
    /// <paramref name="choiceShown"/> as <see cref="AllChoices"/>).
    /// Sections with no shown options (such as Display when the store supplies no monitor choices) are omitted.</summary>
    static OwnRow[] BuildLayout(bool[] shown = null, bool[] sliderShown = null, bool[] choiceShown = null)
    {
        var rows = new List<OwnRow>();
        int k = 0, sec = 0;
        for (int i = 0; i < Sections.Length; i++)
        {
            int start = k, count = 0;
            for (int j = 0; j < Sections[i].Options.Length; j++, k++)
                if (shown == null || shown[k]) count++;
            var sliders = SlidersForSection(Sections[i].Header);
            if (sliders != null)
                for (int j = 0; j < sliders.Length; j++)
                    if (sliderShown == null || sliderShown[SliderIndexOf(sliders[j].Key)]) count++;
            var inlineChoices = SectionChoicesOf(Sections[i].Header);
            for (int j = 0; j < inlineChoices.Length; j++)
            {
                var c = inlineChoices[j];
                if (choiceShown == null ? !c.IsDynamicInt : choiceShown[ChoiceIndexOf(c.Key)]) count++;
            }
            if (count == 0) continue;
            if (sec++ > 0) rows.Add(new OwnRow(OwnRowKind.Line, null, null));
            rows.Add(new OwnRow(OwnRowKind.Header, null, Sections[i].Header));
            for (int j = 0; j < Sections[i].Options.Length; j++)
            {
                if (shown != null && !shown[start + j]) continue;
                var o = Sections[i].Options[j];
                rows.Add(new OwnRow(OwnRowKind.Check, o.Control, o.Label));
                rows.Add(new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note));
            }
            if (sliders != null)
                foreach (var s in sliders)
                {
                    if (sliderShown != null && !sliderShown[SliderIndexOf(s.Key)]) continue;
                    rows.Add(new OwnRow(OwnRowKind.Slider, s.Control, s.Label, null, s.Min, s.Max, s.Step));
                    rows.Add(new OwnRow(OwnRowKind.Note, NoteName(s.Control), SliderNoteText(s, s.Default)));
                }
            for (int j = 0; j < inlineChoices.Length; j++)
            {
                var c = inlineChoices[j];
                if (choiceShown == null ? c.IsDynamicInt : !choiceShown[ChoiceIndexOf(c.Key)]) continue;
                rows.Add(new OwnRow(OwnRowKind.Choice, c.Control, c.Label, c.Items));
                rows.Add(new OwnRow(OwnRowKind.Note, NoteName(c.Control), c.Note));
            }
        }
        int ck = 0;
        for (int i = 0; i < ChoiceSections.Length; i++)
        {
            int start = ck, count = 0;
            for (int j = 0; j < ChoiceSections[i].Options.Length; j++, ck++)
                if (choiceShown == null ? !ChoiceSections[i].Options[j].IsDynamicInt : choiceShown[ck]) count++;
            if (HasSection(ChoiceSections[i].Header) || count == 0) continue;
            if (sec++ > 0) rows.Add(new OwnRow(OwnRowKind.Line, null, null));
            rows.Add(new OwnRow(OwnRowKind.Header, null, ChoiceSections[i].Header));
            for (int j = 0; j < ChoiceSections[i].Options.Length; j++)
            {
                var o = ChoiceSections[i].Options[j];
                if (choiceShown == null ? o.IsDynamicInt : !choiceShown[start + j]) continue;
                rows.Add(new OwnRow(OwnRowKind.Choice, o.Control, o.Label, o.Items));
                rows.Add(new OwnRow(OwnRowKind.Note, NoteName(o.Control), o.Note));
            }
        }
        if (Actions.Length > 0)
        {
            if (sec++ > 0) rows.Add(new OwnRow(OwnRowKind.Line, null, null));
            rows.Add(new OwnRow(OwnRowKind.Header, null, "Settings backup"));
            for (int i = 0; i < Actions.Length; i++)
            {
                var a = Actions[i];
                rows.Add(new OwnRow(OwnRowKind.Button, a.Control, a.Label));
                rows.Add(new OwnRow(OwnRowKind.Note, NoteName(a.Control), a.Note));
            }
        }
        return rows.ToArray();
    }

    /// <summary>The note field under a check box, slider or choice.</summary>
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
    readonly int[] choiceValues = new int[AllChoices.Length], choiceStored = new int[AllChoices.Length];
    readonly string[] choiceStringValues = new string[AllChoices.Length], choiceStringStored = new string[AllChoices.Length];
    readonly IReadOnlyList<(string Value, string Label)>[] choiceItems = new IReadOnlyList<(string, string)>[AllChoices.Length];
    readonly bool[] choiceShown = new bool[AllChoices.Length];
    readonly string[] choiceLocks = new string[AllChoices.Length];
    readonly IReadOnlyList<(string Label, int Index)>[] choiceLists = new IReadOnlyList<(string Label, int Index)>[AllChoices.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool defaultLayout = true;
        for (int i = 0; i < All.Length; i++) defaultLayout &= shown[i] = store.Shown(All[i].Key);
        for (int i = 0; i < AllSliders.Length; i++) defaultLayout &= sliderShown[i] = store.Shown(AllSliders[i].Key);
        for (int i = 0; i < AllChoices.Length; i++)
        {
            var c = AllChoices[i];
            if (c.IsDynamicInt)
            {
                var items = store.Shown(c.Key) ? store.Choices(c.Key) : null;
                bool has = items != null && items.Count > 0;
                choiceLists[i] = items;
                choiceShown[i] = has;
                defaultLayout &= !has;
            }
            else
            {
                defaultLayout &= choiceShown[i] = store.Shown(c.Key);
            }
        }
        layout = defaultLayout ? Layout : BuildLayout(shown, sliderShown, choiceShown);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every check-box choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>Every slider choice of the page, shown or not.</summary>
    public static IReadOnlyList<SliderOption> Sliders => AllSliders;
    /// <summary>The default value of <paramref name="key"/> (what Reset restores).</summary>
    public static bool DefaultOf(string key) => All[IndexOf(key)].Default;
    /// <summary>Every multi-value choice of the page, shown or not.</summary>
    public static IReadOnlyList<ChoiceOption> Choices => AllChoices;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) =>
        TryIndexOf(key, out int i) ? shown[i]
        : TrySliderIndexOf(key, out int si) ? sliderShown[si]
        : choiceShown[ChoiceIndexOf(key)];
    /// <summary>Whether this page has a dropdown row for choice <paramref name="key"/>.</summary>
    public bool HasChoice(string key) => choiceShown[ChoiceIndexOf(key)];

    /// <summary>The page's boolean value of <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The page's numeric value of slider <paramref name="key"/> (what OK would keep).</summary>
    public float SliderValue(string key) { Load(); return sliderValues[SliderIndexOf(key)]; }
    /// <summary>The page's selected value of multi-value choice <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) { Load(); return choiceValues[ChoiceIndexOf(key)]; }
    /// <summary>The page's string value of dynamic choice <paramref name="key"/> (what OK would keep).</summary>
    public string ChoiceStringValue(string key) { Load(); return choiceStringValues[ChoiceIndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key)
    {
        Load();
        return TryIndexOf(key, out int i) ? locks[i]
            : TrySliderIndexOf(key, out int si) ? sliderLocks[si]
            : choiceLocks[ChoiceIndexOf(key)];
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

    static bool TrySliderIndexOf(string key, out int index)
    {
        for (int i = 0; i < AllSliders.Length; i++)
            if (AllSliders[i].Key == key) { index = i; return true; }
        index = -1;
        return false;
    }

    static int SliderIndexOf(string key)
    {
        if (TrySliderIndexOf(key, out int i)) return i;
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
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = AllChoices[i];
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
                choiceItems[i] = store.ChoicesOf(c.Key);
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
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            var c = AllChoices[i];
            if (c.IsDynamicInt)
            {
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
        SyncSliders();
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = AllChoices[i];
            if (c.IsDynamicInt)
            {
                if (Tab.GetSelectedItemIndex(c.Control) is int val) choiceValues[i] = val;
            }
            else if (c.IsDynamicString)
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
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i]) continue;
            if (AllChoices[i].IsDynamicString)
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
        Array.Copy(sliderStored, sliderValues, sliderValues.Length);
        Array.Copy(choiceStored, choiceValues, choiceValues.Length);
        Array.Copy(choiceStringStored, choiceStringValues, choiceStringValues.Length);
    }

    /// <summary>Reset: every row the player may change goes back to its default.</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = All[i].Default;
        for (int i = 0; i < AllSliders.Length; i++)
            if (sliderLocks[i] == null) sliderValues[i] = AllSliders[i].Default;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = AllChoices[i];
            if (c.IsDynamicString)
            {
                choiceStringValues[i] = c.DefaultStringValue;
                choiceValues[i] = IndexOfDynamicValue(choiceItems[i], c.DefaultStringValue);
            }
            else choiceValues[i] = c.DefaultValue;
        }
        if (Active) FillControls();
    }

    /// <summary>Handles clicks on our own tab's action buttons (<c>OnOwnAction</c>).</summary>
    public override int OnMovieCall(string method, object[] args)
    {
        if (string.Equals(method, "OnOwnAction", StringComparison.OrdinalIgnoreCase) && args != null && args.Length > 0)
        {
            string name = args[0]?.ToString() ?? "";
            for (int i = 0; i < Actions.Length; i++)
            {
                if (string.Equals(Actions[i].Control, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Actions[i].Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    store.InvokeAction(Actions[i].Key);
                    return 1;
                }
            }
        }
        return 0;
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
        List<KeyValuePair<string, int>> changedChoices = null;
        List<KeyValuePair<string, string>> changedStringChoices = null;
        for (int i = 0; i < AllChoices.Length; i++)
        {
            if (!choiceShown[i] || choiceLocks[i] != null) continue;
            var c = AllChoices[i];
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
            for (int i = 0; i < AllChoices.Length; i++)
                if (!AllChoices[i].IsDynamicString) choiceStored[i] = choiceValues[i];
        }
        if (changedStringChoices != null)
        {
            store.SaveChoiceValues(changedStringChoices);
            for (int i = 0; i < AllChoices.Length; i++)
                if (AllChoices[i].IsDynamicString)
                {
                    choiceStringStored[i] = choiceStringValues[i];
                    choiceStored[i] = choiceValues[i];
                }
        }
    }
}
