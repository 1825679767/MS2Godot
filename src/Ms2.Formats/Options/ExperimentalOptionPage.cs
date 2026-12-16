namespace Ms2.Formats.Options;

/// <summary>One line of a page of our own (<see cref="IOwnOptionTab"/>), top to bottom: a section header, a section line, a
/// check box (its <see cref="Name"/> is the control's instance name, its <see cref="Text"/> the label), an action button
/// (its <see cref="Name"/> is the button's instance name, its <see cref="Text"/> the label) or a note under the control
/// before it (a text field named <see cref="Name"/>).</summary>
public enum OwnRowKind { Header, Line, Check, Note, Button }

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
    /// <summary>Runs a button action on the page (for example <c>export_settings</c> or <c>import_settings</c>).</summary>
    void InvokeAction(string key) { }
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

    /// <summary>A choice of the page: its settings key, check box, label, the note under it, and its Reset default.</summary>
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
    /// (per shown choice when <paramref name="shown"/> is given, indexed as <see cref="All"/>), followed by the Settings
    /// backup action buttons.</summary>
    static OwnRow[] BuildLayout(bool[] shown = null)
    {
        int count = 0;
        for (int i = 0; i < All.Length; i++)
            if (shown == null || shown[i]) count++;
        int actionRows = Actions.Length > 0 ? 2 + 2 * Actions.Length : 0;
        var rows = new OwnRow[2 * Sections.Length - 1 + 2 * count + actionRows];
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
        if (Actions.Length > 0)
        {
            rows[n++] = new OwnRow(OwnRowKind.Line, null, null);
            rows[n++] = new OwnRow(OwnRowKind.Header, null, "Settings backup");
            for (int i = 0; i < Actions.Length; i++)
            {
                var a = Actions[i];
                rows[n++] = new OwnRow(OwnRowKind.Button, a.Control, a.Label);
                rows[n++] = new OwnRow(OwnRowKind.Note, NoteName(a.Control), a.Note);
            }
        }
        return rows;
    }

    /// <summary>The note field under a check box.</summary>
    public static string NoteName(string control) => control + "Note";

    readonly IExperimentalStore store;
    readonly bool[] values = new bool[All.Length], stored = new bool[All.Length], shown = new bool[All.Length];
    readonly string[] locks = new string[All.Length];
    readonly OwnRow[] layout;
    bool loaded;

    public ExperimentalOptionPage(IExperimentalStore store) : base(Key, Key)
    {
        this.store = store;
        bool all = true;
        for (int i = 0; i < All.Length; i++) all &= shown[i] = store.Shown(All[i].Key);
        layout = all ? Layout : BuildLayout(shown);
    }

    public string Label => "Experimental";
    public string Tooltip => "Our own options the original game did not have";
    public IReadOnlyList<OwnRow> Rows => layout;
    /// <summary>Every choice of the page, shown or not.</summary>
    public static IReadOnlyList<Option> Options => All;
    /// <summary>The default value of <paramref name="key"/> (what Reset restores).</summary>
    public static bool DefaultOf(string key) => All[IndexOf(key)].Default;
    /// <summary>Whether this page has a row for <paramref name="key"/> (<see cref="IExperimentalStore.Shown"/>).</summary>
    public bool Has(string key) => shown[IndexOf(key)];

    /// <summary>The page's value of <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) { Load(); return values[IndexOf(key)]; }
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key) { Load(); return locks[IndexOf(key)]; }

    static int IndexOf(string key)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Key == key) return i;
        throw new ArgumentException("no experimental option " + key);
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
    }

    public override void ReadControls()
    {
        if (!loaded) return;
        for (int i = 0; i < All.Length; i++)
            if (shown[i] && locks[i] == null && Tab.IsSelected(All[i].Control) is bool on) values[i] = on;
    }

    public override int HasChanges()
    {
        if (!loaded) return 0;
        for (int i = 0; i < All.Length; i++)
            if (values[i] != stored[i]) return 1;
        return 0;
    }

    /// <summary>Cancel: the page shows the stored values again.</summary>
    public override void DropChanges()
    {
        if (!loaded) return;
        Array.Copy(stored, values, values.Length);
    }

    /// <summary>Reset: every row the player may change goes back to its default.</summary>
    public override void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < All.Length; i++)
            if (locks[i] == null) values[i] = All[i].Default;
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
        if (changed == null) return;
        store.Save(changed);
        Array.Copy(values, stored, values.Length);
    }
}
