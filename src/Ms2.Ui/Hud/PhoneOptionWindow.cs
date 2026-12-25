using System.Globalization;
using Ms2.Formats.Options;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The options laid out for fingers: the pages left, the open page's rows with large controls right. What the pages hold and what a
/// change does is <see cref="OptionForm"/>'s, as for the window with a mouse; rows that mean nothing without a mouse, a keyboard or a
/// desktop stay away.
/// </summary>
public sealed class PhoneOptionWindow : PhoneWindow, IOptionWindow
{
    const double PagesWidth = 700, RowsLeast = 1560, ControlWidth = 700, NumberWidth = 220, ButtonWidth = 420;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)(PagesWidth + RowsLeast) + 32;
    const uint Soft = 0xccd2da;

    // ---- the client's pictures

    const string Movie = "uigameoptiondialog#";
    public const string TitlePicture = "component_v1#export_common_mainmanu@90";
    internal const string BoxOff = "component_v1#export_checkbox@up:all", BoxOn = "component_v1#export_checkbox@selected_up:all",
        DotOff = "component_v1#export_radio@up:all", DotOn = "component_v1#export_radio@selected_up:all";
    public static readonly string[] Pictures = { TitlePicture, BoxOff, BoxOn, DotOff, DotOn };

    // ---- the window's own words

    string Own(string name) => Form.Read(OptionForm.OwnKey + name);
    public const string TitleText = "$s_gameoption_title", InitText = "$s_gameoption_button_init", ApplyText = "$s_gameoption_button_apply", OkText = "$s_gameoption_button_ok";

    /// <summary>What needs a mouse, a keyboard, a window or a desktop around the game.</summary>
    internal static readonly HashSet<string> Away = new(StringComparer.Ordinal)
    {
        "m_screenModeWindow", "m_screenModeFullWindow", "m_resolution", "m_monitor",
        "m_enableMouseControl", "m_cameraMouseSensitivity", "m_cameraMouseInvertY", "m_systemCursor", "m_cursorSize", "m_minimapWheelZoom", "m_tooltipDelay",
        "m_minimapTabToggle", "m_msgboxKeyHints", "m_oppositeKeysLastWins", "m_screenshotShiftNoUi",
        "m_windowEdgeSnap", "m_alertFlash", "m_alertDesktop",
        "m_alertWhisper", "m_alertPartyInvite", "m_alertTradeRequest", "m_alertReadyCheck", "m_alertGuildInvite", "m_alertOwnDeath", "m_alertChatName",
        "m_discordPresence", "m_discordHideMap", "m_openLogFolder", "m_openScreenshotFolder",
    };

    /// <summary>What stands under those rows goes with them.</summary>
    static readonly HashSet<string> AwayNotes = new(Away.Select(ExperimentalOptionPage.NoteName), StringComparer.Ordinal);

    /// <summary>The rows that come first on the page of the touch controls.</summary>
    static readonly string[] TouchFirst = { "m_touchCompactChat", "m_touchCompact", "m_touchCompactControls", "m_touchLeftHanded" };
    const string TouchRow = "m_touchMode", TextSizeRow = "m_textSize";

    readonly PhoneArea pages, rows;
    public OptionForm Form { get; }
    public PhoneArea Pages => pages;
    public PhoneArea Rows => rows;
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    /// <summary>The keyboard opens for the search field, or goes.</summary>
    public Action<bool> SearchFocus;
    /// <summary>The field's text is another one.</summary>
    public Action<string> SearchTextSet;

    /// <summary>The row a match of the search led to.</summary>
    OptionControl found;
    /// <summary>The matches stand in place of the page.</summary>
    bool showsHits { get => Form.ShowsHits; set => Form.ShowsHits = value; }
    /// <summary>What the list was last filled with: the page, and whether the matches in place of it.</summary>
    OptionSheet shown;
    bool shownHits;
    /// <summary>The page is new to this window: its list stands where the page was seen last.</summary>
    bool toPlace = true;
    readonly List<(OptionControl Of, int Y)> places = new();
    readonly List<int> hitPlaces = new();

    public PhoneOptionWindow(PhoneKit kit, OptionForm form) : base(kit)
    {
        Form = form;
        form.KeepsScreen = true;
        int left = M.S(PagesWidth);
        pages = AddArea("pages", Inside.X, left, true);
        rows = AddArea("rows", Inside.X + left + M.Gap, Inside.W - left - M.Gap, true);
        SearchEdges = rows.Box with { W = rows.Box.W - M.Button - M.Gap };
        form.Changed += Follow;
        form.Shown += PageShown;
        form.Sought += Seek;
        SetTitle(form.Read(TitleText), TitlePicture);
        SearchHint = form.Read(OptionWindow.SearchHint);
        ShowSearch(form.Query, false);
        MarkAll();
    }

    /// <summary>The window is gone; the form stays with its controller and knows the place in the page.</summary>
    public void Leave()
    {
        Rest();
        KeepPlace();
        Form.Changed -= Follow;
        Form.Shown -= PageShown;
        Form.Sought -= Seek;
    }

    Ms2.Avm2.AsObject IOptionWindow.Open(UiHost host) => Opening(host);
    (double Width, double Height) IOptionWindow.CentredSize => (M.Screen.Width, M.Screen.Height);
    bool IOptionWindow.CoversStage => true;
    bool IOptionWindow.StepBack() => StepBack();

    // ---- what the form says

    void Follow()
    {
        Mark(pages);
        Mark(rows);
    }

    void PageShown()
    {
        ClosePopup();
        (found, toPlace) = (null, true);
        showsHits = false;
        Follow();
    }

    void Seek(OptionControl c)
    {
        found = c;
        showsHits = false;
        SearchFocus?.Invoke(false);
        toPlace = false;
        Follow();
        Settle();
        ShowRow(c);
    }

    /// <summary>Brings a row into the view, a little under its top.</summary>
    void ShowRow(OptionControl c)
    {
        foreach (var (of, y) in places) if (of == c) { rows.List.Scroll.Jump(y - M.Button); Mark(rows); return; }
    }

    /// <summary>The page, or the list of the matches, is about to go: the form knows where it stood.</summary>
    void KeepPlace()
    {
        if (Form.Current is not { } sheet || sheet != shown || shownHits != showsHits) return;
        int at = rows.List.Scroll.Offset;
        if (showsHits)
        {
            for (int i = 0; i < hitPlaces.Count; i++) if (hitPlaces[i] >= at || i == hitPlaces.Count - 1) { Form.FirstHit = i; break; }
            return;
        }
        sheet.Top = null;
        if (at > 0) foreach (var (of, y) in places) if (y >= at) { sheet.Top = of; break; }
        sheet.Place = 0;
    }

    // ---- which rows a phone shows

    static bool Shows(OptionControl c) => c.Shown && !Away.Contains(c.Name) && !AwayNotes.Contains(c.Name) && (c.Owner == null || !Away.Contains(c.Owner.Name));

    static bool IsValue(OptionKind kind) => kind is OptionKind.Check or OptionKind.Radio or OptionKind.Slider or OptionKind.Drop or OptionKind.Input or OptionKind.Button;

    /// <summary>Whether a page has something to set on a phone. A page of keys has not.</summary>
    static bool Shows(OptionSheet s)
    {
        if (!s.Listed || s.IsKeys) return false;
        if (s.Own?.Rows is not { } own) return true;
        foreach (var r in own) if (r.Kind is not (OwnRowKind.Line or OwnRowKind.Header or OwnRowKind.Note) && !Away.Contains(r.Name)) return true;
        return false;
    }

    static bool IsTouch(OptionSheet s)
    {
        if (s.Own?.Rows is { } own) foreach (var r in own) if (r.Name == TouchRow) return true;
        return false;
    }

    OptionSheet Sheet(Func<OptionSheet, bool> which)
    {
        foreach (var g in Form.Groups) foreach (var s in g.Sheets) if (which(s)) return s;
        return null;
    }

    /// <summary>The options were opened. Nobody asked for a page: that of the touch controls shows, where it can be opened; and never one
    /// that has nothing for a phone.</summary>
    public void Opened(bool asked)
    {
        if (!asked && Sheet(s => IsTouch(s) && Form.Reachable(s)) is { } touch) Form.Open(touch);
        else if (!ShowsPage && Sheet(s => Shows(s) && Form.Reachable(s)) is { } first) Form.Open(first);
    }

    /// <summary>The open page is one of those a phone shows.</summary>
    bool ShowsPage => Form.Current is { } s && Shows(s);

    /// <summary>The matches that lead somewhere here.</summary>
    List<OptionSearchHit> Hits()
    {
        var list = new List<OptionSearchHit>();
        foreach (var h in Form.Hits) if (Form.SheetAt(h.TabIndex) is { } s && Shows(s) && !Away.Contains(h.Control)) list.Add(h);
        return list;
    }

    protected override void Build(PhoneArea area)
    {
        if (area == pages) BuildPages();
        else if (area == rows) BuildRows();
    }

    // ---- the pages

    /// <summary>What the list of the pages calls this one.</summary>
    string NameOf(OptionSheet s) => s.Group is { } g && !IsTouch(s) && g.Sheets.FindAll(o => !IsTouch(o) && Shows(o)).Count == 1 ? g.Label : s.Label;

    void BuildPages()
    {
        var l = pages.List;
        l.Clear();
        l.Rim = M.Rim;
        l.View = new PhoneRect(pages.Box.X + M.Gap, ContentTop, pages.Box.W - 2 * M.Gap, Inside.Bottom - M.Gap - ContentTop);
        l.Row = 0;
        int y = 0, step = M.RowGap + M.Gap / 2;
        PhonePart open = null;
        var touch = Sheet(IsTouch);
        var names = new List<(PhonePart Part, string Text, uint Ink)>();
        int size = Math.Max(M.S(42), Math.Min(RowText, M.S(56))), side = 2 * M.Gap, high = M.Button - 2 * M.TextMargin;
        // one size for all of them, those of a closed group too: the largest that the longest name fits with
        void Size(string label, int indent) => size = Math.Min(size, Kit.Fit(Form.Read(label), size, l.View.W - indent - 2 * side, high).Size);

        void Add(string name, string label, Action tap, PhoneLook look, int indent, bool enabled, bool dot = false)
        {
            var box = new PhoneRect(indent, y, l.View.W - indent, M.Button);
            var p = new PhonePart { Name = name, Kind = PhoneKind.Field, Clicks = true, Look = enabled ? look : PhoneLook.Off, Box = box, Tap = tap, Why = enabled ? null : Own("in_game"), Dot = dot };
            names.Add((p, label, enabled ? look == PhoneLook.CardHead ? PhoneKit.Gold : PhoneKit.White : PhoneKit.OffInk));
            Size(label, indent);
            p.Chosen = look == PhoneLook.CardOn;
            l.Parts.Add(p);
            if (p.Chosen) open = p;
            y += M.Button + step;
        }

        void AddSheet(OptionSheet s, int indent) =>
            Add("page " + s.Index, NameOf(s), () => Go(s), s == Form.Current && !showsHits ? PhoneLook.CardOn : PhoneLook.Card, indent, Form.Reachable(s));

        if (touch != null) AddSheet(touch, 0);
        for (int i = 0; i < Form.Groups.Count; i++)
        {
            var g = Form.Groups[i];
            var sheets = g.Sheets.FindAll(s => s != touch && Shows(s));
            if (sheets.Count == 0) continue;
            if (sheets.Count == 1) { AddSheet(sheets[0], 0); continue; }
            bool unfolded = g == Form.CurrentGroup && Form.Current != touch;
            Add("group " + i, g.Label, () => Go(g.Last is { } last && sheets.Contains(last) ? last : sheets[0]), PhoneLook.CardHead, 0, g.Enabled, g.RedCircle);
            foreach (var s in sheets) if (unfolded) AddSheet(s, side); else Size(NameOf(s), side);
        }
        foreach (var (p, text, ink) in names) Label(p, text, ink, size, side, p.Box.W - 2 * side);
        l.Content = Math.Max(0, y - step);
        l.Sized();
        l.Bar = BarOf(pages);
        if (open != null && shown != Form.Current) l.Show(open);
    }

    void Go(OptionSheet s)
    {
        if (s == Form.Current && !showsHits) return;
        KeepPlace();
        found = null;
        showsHits = false;
        if (s == Form.Current) toPlace = true;      // from the matches back to the page
        Form.Open(s);
        Follow();
    }

    PhoneRect BarOf(PhoneArea a) => a.List.Content > a.List.View.H ? new PhoneRect(a.Box.Right - M.S(11), a.List.View.Y, M.S(6), a.List.View.H) : default;

    // ---- the rows

    int RowText => M.Text(42);
    /// <summary>What a row holds at its right is as large as its label.</summary>
    int CellText => Math.Min(RowText, M.S(56));
    /// <summary>The room over and under the controls of a row.</summary>
    int Rim => M.S(10);

    void BuildRows()
    {
        var l = rows.List;
        l.Clear();
        l.Rim = M.Rim;
        l.Row = 0;
        places.Clear();
        hitPlaces.Clear();
        var content = ContentOf(rows);
        l.View = new PhoneRect(content.X, content.Y, content.W, FootTop - M.Gap - content.Y);
        Kit.ButtonRow(rows.Parts, "foot", FootOf(rows), new PhoneKit.Cell[]
        {
            new("defaults", Form.Read(InitText), Form.Defaults),
            new("apply", Form.Read(ApplyText), Form.Apply, Form.ApplyEnabled ? null : "", Look: PhoneLook.Yellow),
            new("ok", Form.Read(OkText), Form.Close),
        }, M.Big);
        int y = showsHits ? BuildHits(l) : BuildPage(l);
        l.Content = Math.Max(0, y - Between);
        l.Sized();
        l.Bar = BarOf(rows);
        if (shown != Form.Current || toPlace)
        {
            // another page, or the same one in a new window
            int to = 0;
            if (showsHits) to = Form.FirstHit < hitPlaces.Count ? hitPlaces[Form.FirstHit] : 0;
            else if (Form.Current?.Top is { } top) foreach (var (of, at) in places) if (of == top) to = at;
            l.Scroll.Jump(to);
        }
        (shown, shownHits) = (Form.Current, showsHits);
        toPlace = false;
    }

    int Between => M.Gap / 2;

    int BuildHits(PhoneList l)
    {
        var hits = Hits();
        int y = 0;
        if (hits.Count == 0) l.Parts.Add(Kit.Text("no matches", Form.HitsText(Form.Query, 0), M.S(46), Soft, l.View.W / 2, M.Button / 2, PhoneAlign.Middle, l.View.W - 2 * M.Gap));
        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var p = new PhonePart { Name = "hit " + i, Kind = PhoneKind.Field, Look = PhoneLook.Card, Clicks = true, Tap = () => { KeepPlace(); Form.GoTo(hit); }, Key = hit.Control };
            hitPlaces.Add(y);
            int small = M.Text(36), side = 2 * M.Gap, room = l.View.W - 2 * side;
            var lines = Lines(hit.Label, RowText, room);
            int pitch = PhoneKit.LinePitch(RowText), under = PhoneKit.LinePitch(small);
            int h = Math.Max(M.Button, (lines.Count - 1) * pitch + (int)Math.Ceiling(Kit.Font.Cap(RowText)) + under + M.Gap + 2 * side);
            p.Box = new PhoneRect(0, y, l.View.W, h);
            // the letters hang down under the label, and those of the page's name can be taller than capitals: half of its line's own room goes between them
            double cap = Kit.Font.Cap(RowText), named = Kit.Font.Cap(small), block = (lines.Count - 1) * pitch + cap + M.Gap + (under - named) / 2 + named, first = y + (h - block) / 2 + cap / 2;
            for (int k = 0; k < lines.Count; k++) p.Texts.Add(new PhoneText(lines[k], RowText, PhoneKit.White, side, (int)Math.Round(first + k * pitch)));
            p.Texts.Add(new PhoneText(Kit.Cut(Form.Read(NameOf(Form.SheetAt(hit.TabIndex))), small, room), small, Soft, side, (int)Math.Round(y + (h + block) / 2 - named / 2)));
            (p.Label, p.LabelSize) = (hit.Label, RowText);
            l.Parts.Add(p);
            y += h + Between;
        }
        return y;
    }

    /// <summary>The page's parts as rows: a client's text over a slider or a list is that one's label, over ticks a heading.</summary>
    int BuildPage(PhoneList l)
    {
        if (Form.Current is not { } sheet) return 0;
        bool touch = IsTouch(sheet);
        var parts = touch ? Ordered(sheet.Rows) : sheet.Rows;
        int y = 0, heads = 0;
        bool parted = false;
        OptionControl label = null;
        for (int i = 0; i < parts.Count; i++)
        {
            var c = parts[i];
            if (!Shows(c)) continue;
            switch (c.Kind)
            {
                case OptionKind.Line:
                    parted = y > 0;
                    label = null;
                    break;
                case OptionKind.Heading when c.Owner != null:
                    label = c;
                    break;
                case OptionKind.Heading:
                    var (first, any) = Under(parts, i);
                    if (!any) break;
                    if (!c.Own && first is OptionKind.Slider or OptionKind.Drop or OptionKind.Button or OptionKind.Text) { label = c; break; }
                    Part();
                    y = Head(l, "head " + heads++, Form.Read(c.Label), y);
                    break;
                case OptionKind.Note:
                    y = NoteRow(l, "note " + heads++, Form.Read(c.Label), y);
                    break;
                case OptionKind.Input or OptionKind.Keys:
                    break;      // a field stands in the row before it
                default:
                    Part();
                    var field = i + 1 < parts.Count && parts[i + 1] is { Kind: OptionKind.Input } f && Shows(f) ? f : null;
                    places.Add((c, y));
                    y = Row(l, c, label ?? (c.Owner is { } o ? o : null), field, y);
                    label = null;
                    break;
            }
        }
        if (touch && Sheet(s => s.Own?.Rows is { } own && own.Any(r => r.Name == TextSizeRow)) is { } text) y = TextSize(l, text, y);
        return y;

        void Part()
        {
            if (parted) { l.Parts.Add(Kit.Divider(0, y + M.Gap / 2 - Between / 2, l.View.W)); y += M.Gap + M.S(3); }
            parted = false;
        }
    }

    /// <summary>What a heading of the client's stands over: the kind of the first part after it, and whether a phone shows any of them.</summary>
    static (OptionKind First, bool Any) Under(IReadOnlyList<OptionControl> parts, int heading)
    {
        for (int i = heading + 1; i < parts.Count; i++)
        {
            var c = parts[i];
            if (c.Kind == OptionKind.Line || c.Kind == OptionKind.Heading && c.Owner == null) break;
            if (Shows(c) && (IsValue(c.Kind) || c.Kind is OptionKind.Text or OptionKind.Note)) return (c.Kind, true);
        }
        return default;
    }

    /// <summary>The touch controls' rows with those that change most of the screen first, a row with all its parts.</summary>
    static List<OptionControl> Ordered(IReadOnlyList<OptionControl> all)
    {
        var first = new List<OptionControl>();
        foreach (var name in TouchFirst) foreach (var c in all) if (c.Name == name || c.Owner?.Name == name) first.Add(c);
        var list = new List<OptionControl>(all.Count);
        bool put = false;
        foreach (var c in all)
        {
            if (first.Contains(c)) continue;
            if (!put && c.Kind is not (OptionKind.Line or OptionKind.Heading) || !put && c.Owner != null) { list.AddRange(first); put = true; }
            list.Add(c);
        }
        if (!put) list.AddRange(first);
        return list;
    }

    /// <summary>The size of the texts is asked for with the touch controls: a row that leads to where it is set.</summary>
    int TextSize(PhoneList l, OptionSheet sheet, int y)
    {
        string label = null;
        foreach (var r in sheet.Own.Rows) if (r.Name == TextSizeRow) label = r.Text;
        var p = new PhonePart { Name = "text size", Kind = PhoneKind.Field, Look = PhoneLook.Card, Clicks = true };
        p.Tap = () =>
        {
            KeepPlace();
            if (Form.Open(sheet) && Form.Current.Rows.FirstOrDefault(c => c.Name == TextSizeRow) is { } row) Seek(row);
        };
        int h = Grow(p, label, y, l.View.W, l.View.W - 4 * M.Gap - M.S(ControlWidth), PhoneKit.White);
        Trailing(p, Own("go_there"), l.View.W - 2 * M.Gap, y + h / 2, M.S(ControlWidth));
        l.Parts.Add(p);
        return y + h + Between;
    }

    List<string> Lines(string s, int size, double width)
    {
        var lines = new List<string>();
        foreach (var given in s.Split('\n'))
            foreach (var runs in Kit.Wrap(new[] { new PhoneRun(given, PhoneKit.White) }, size, width)) lines.Add(string.Concat(runs.Select(r => r.Text)));
        if (lines.Count == 0) lines.Add("");
        return lines;
    }

    /// <summary>A part's label from its left side, whole: on as many lines as it needs, the part as high as they are. The part's height.</summary>
    int Grow(PhonePart p, string text, int y, int width, int room, uint color)
    {
        int size = RowText, pitch = PhoneKit.LinePitch(size), side = 2 * M.Gap;
        var lines = Lines(Form.Read(text), size, room);
        double cap = Kit.Font.Cap(size), block = (lines.Count - 1) * pitch + cap;
        int h = Math.Max(M.Button + 2 * Rim, (int)Math.Ceiling(block) + 2 * side);
        p.Box = new PhoneRect(0, y, width, h);
        for (int i = 0; i < lines.Count; i++) if (lines[i].Length > 0) p.Texts.Add(new PhoneText(lines[i], size, color, side, (int)Math.Round(y + (h - block) / 2 + cap / 2 + i * pitch)));
        (p.Label, p.LabelSize) = (string.Join(" ", lines), size);
        return h;
    }

    void Label(PhonePart p, string text, uint color, int most, int left, int room)
    {
        var (lines, size) = Kit.Fit(Form.Read(text), most, room, p.Box.H - 2 * M.TextMargin);
        double cap = Kit.Font.Cap(size), pitch = PhoneKit.LinePitch(size), first = p.Box.Y + (p.Box.H - (lines.Length - 1) * pitch - cap) / 2 + cap / 2;
        for (int i = 0; i < lines.Length; i++) p.Texts.Add(new PhoneText(lines[i], size, color, p.Box.X + left, (int)Math.Round(first + i * pitch)));
        (p.Label, p.LabelSize) = (string.Join(" ", lines), size);
    }

    /// <summary>A short text at a part's right side; the room it takes.</summary>
    int Trailing(PhonePart p, string s, int right, int middle, int room, uint color = Soft)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        var (lines, size) = Kit.Fit(s, CellText, room, M.Button, 1);
        p.Texts.Add(new PhoneText(lines[0], size, color, right, middle, PhoneAlign.Right));
        return (int)Math.Ceiling(Kit.Width(lines[0], size));
    }

    int Head(PhoneList l, string name, string text, int y)
    {
        int h = M.S(84), size = M.S(46);
        l.Parts.Add(Kit.Text(name, text, size, PhoneKit.Gold, M.Gap, y + h / 2, width: l.View.W - 2 * M.Gap));
        return y + h;
    }

    int NoteRow(PhoneList l, string name, string text, int y)
    {
        int size = M.Text(36), pitch = PhoneKit.LinePitch(size), n = 0;
        foreach (var line in Lines(PhoneMarkup.Text(text), size, l.View.W - 4 * M.Gap))
        {
            l.Parts.Add(Kit.Text(name + (n > 0 ? "." + n : ""), line, size, Soft, 2 * M.Gap, y + n * pitch + pitch / 2));
            n++;
        }
        return y + n * pitch + M.Gap;
    }

    // ---- one row

    int Row(PhoneList l, OptionControl c, OptionControl label, OptionControl field, int y)
    {
        bool on = c.Takes;
        uint ink = on ? PhoneKit.White : PhoneKit.OffInk;
        int width = l.View.W, side = 2 * M.Gap, right = width - side;
        var card = new PhonePart { Name = c.Name, Kind = PhoneKind.Field, Look = !on ? PhoneLook.Off : c == found ? PhoneLook.CardOn : PhoneLook.Card, Hold = Holds(c, label) };
        string words = label?.Label ?? "";
        switch (c.Kind)
        {
            case OptionKind.Check or OptionKind.Radio:
            {
                int box = M.S(72), number = field == null ? 0 : M.S(NumberWidth) + side;
                int h = Grow(card, c.Label, y, width, right - box - side - number - side, ink);
                string picture = c.Kind == OptionKind.Check ? c.Selected ? BoxOn : BoxOff : c.Selected ? DotOn : DotOff;
                double shape = Kit.Font.Shape(picture) is > 0 and var s ? s : 1;
                int w = (int)Math.Round(box * shape);
                card.Icons.Add(new PhoneIcon(picture, new PhoneRect(right - box / 2 - w / 2, y + (h - box) / 2, w, box), on ? PhoneKit.White : PhoneKit.OffInk));
                card.Clicks = true;
                if (on) card.Tap = () => Press(c);
                l.Parts.Add(card);
                if (field != null) l.Parts.Add(Number(field, c.Label, new PhoneRect(right - box - side - M.S(NumberWidth), y + (h - M.Button) / 2, M.S(NumberWidth), M.Button)));
                return y + h + Between;
            }
            case OptionKind.Slider:
            {
                int wide = M.S(ControlWidth), x = right - wide;
                string text = Form.Read(words), value = Form.Bubble(c);
                // a label that has the value in it gives it to its own place
                if (value != null && text.EndsWith(value, StringComparison.Ordinal)) text = text[..^value.Length].TrimEnd(' ', ':');
                int size = CellText, room = x - 2 * side - ValueRoom(c, size);
                int h = Grow(card, text, y, width, room, ink);
                if (value != null) Trailing(card, value, x - side, y + h / 2, ValueRoom(c, size), on ? PhoneKit.Gold : PhoneKit.OffInk);
                l.Parts.Add(card);
                Slider(l, c, new PhoneRect(x, y, wide, h));
                return y + h + Between;
            }
            case OptionKind.Drop:
            {
                int number = field == null ? 0 : M.S(NumberWidth) + side;
                bool alone = words.Length == 0;      // what it says is all there is
                int wide = alone ? width - 2 * Rim - number : M.S(ControlWidth), x = alone ? Rim : right - wide;
                int h = Grow(card, words, y, width, x - 2 * side - number, ink);
                l.Parts.Add(card);
                var box = new PhoneRect(x, y + (h - M.Button) / 2, wide, M.Button);
                var p = new PhonePart { Name = "list " + c.Name, Kind = PhoneKind.Field, Clicks = true, Look = on ? PhoneLook.Cell : PhoneLook.Off, Box = box, Hold = card.Hold };
                int sign = M.S(40), mark = (int)Math.Round(sign * (Kit.Font.Shape(PhoneKit.Next) is > 0 and var s ? s : 1));
                uint inside = on ? PhoneKit.White : PhoneKit.OffInk;
                Kit.Face(p, Form.Read(c.Item), CellText, inside, within: box with { W = box.W - mark - side });
                p.Icons.Add(new PhoneIcon(PhoneKit.Next, new PhoneRect(box.Right - side - mark, box.Y + (box.H - sign) / 2, mark, sign), inside));
                if (on) card.Tap = p.Tap = () => ShowItems(c, box.Right);
                l.Parts.Add(p);
                if (field != null) l.Parts.Add(Number(field, words, new PhoneRect(x - number, box.Y, M.S(NumberWidth), M.Button)));
                return y + h + Between;
            }
            case OptionKind.Button:
            {
                bool alone = words.Length == 0;
                int wide = alone ? width : M.S(ButtonWidth), h;
                if (alone) h = M.Button;
                else
                {
                    h = Grow(card, words, y, width, right - wide - 2 * side, ink);
                    l.Parts.Add(card);
                }
                var p = Kit.Button(alone ? c.Name : "do " + c.Name, new PhoneRect(alone ? 0 : right - wide, y + (h - M.Button) / 2, wide, M.Button), Form.Read(c.Label), () => Press(c), why: on ? null : "", size: CellText);
                p.Hold = Holds(c, null);
                l.Parts.Add(p);
                return y + h + Between;
            }
            case OptionKind.Text:
            {
                int h = Grow(card, words, y, width, width / 3 - side, PhoneKit.White);
                Trailing(card, Form.Read(c.Label), right, y + h / 2, width * 2 / 3 - side);
                l.Parts.Add(card);
                return y + h + Between;
            }
            default: return y;
        }
    }

    void Press(OptionControl c) { found = null; Form.Press(c); Mark(rows); }

    /// <summary>The room for a slider's value: the widest one it can have, so that nothing beside it moves with it.</summary>
    int ValueRoom(OptionControl c, int size)
    {
        if (Form.Bubble(c) is not { } now) return 0;
        double w = Math.Max(Kit.Width(now, size), Kit.Width("100%", size));
        return (int)Math.Ceiling(w) + 2 * M.Gap;
    }

    /// <summary>The knob stands inside the track at both ends, and the finger may be anywhere over it.</summary>
    void Slider(PhoneList l, OptionControl c, PhoneRect box)
    {
        bool on = c.Takes;
        int knob = M.S(60), high = M.S(88), thick = M.S(28), middle = box.Y + box.H / 2;
        var track = new PhoneRect(box.X, middle - thick / 2, box.W, thick);
        double share = c.Max > c.Min ? Math.Clamp((c.Value - c.Min) / (c.Max - c.Min), 0, 1) : 0;
        int at = track.X + (int)Math.Round((track.W - knob) * share);
        l.Parts.Add(new PhonePart { Name = "track " + c.Name, Kind = PhoneKind.Line, Look = PhoneLook.Field, Box = track });
        if (on && at + knob / 2 - track.X > thick)
            l.Parts.Add(new PhonePart { Name = "share " + c.Name, Kind = PhoneKind.Line, Look = PhoneLook.Yellow, Box = track with { W = at + knob / 2 - track.X } });
        l.Parts.Add(new PhonePart { Name = "knob " + c.Name, Kind = PhoneKind.Line, Look = on ? PhoneLook.Grey : PhoneLook.Off, Box = new PhoneRect(at, middle - high / 2, knob, high) });
        double edge = knob / 2.0 / track.W;
        l.Parts.Add(new PhonePart
        {
            Name = "slider " + c.Name, Kind = PhoneKind.Field, Look = PhoneLook.None, Box = box,
            Slide = on ? v => Form.Slide(c, c.Min + Math.Clamp((v - edge) / (1 - 2 * edge), 0, 1) * (c.Max - c.Min)) : null,
        });
    }

    PhonePart Number(OptionControl field, string title, PhoneRect box)
    {
        bool on = field.Takes;
        string text = field.Text.Length > 0 ? field.Text : "-";
        var p = new PhonePart { Name = field.Name, Kind = PhoneKind.Button, Look = on ? PhoneLook.Cell : PhoneLook.Off, Box = box };
        Kit.Face(p, text, CellText, on ? PhoneKit.White : PhoneKit.OffInk);
        if (on)
            p.Tap = () => AskNumber(new PhoneNumberAsk(PhoneMarkup.Text(Form.Read(title)), 0, Most(field.MaxChars), long.TryParse(field.Text, out long now) ? now : 0,
                Form.Read(ApplyText), Own("keep"), v => Form.Type(field, v.ToString(CultureInfo.InvariantCulture))));
        return p;
    }

    static long Most(int digits) => (long)Math.Pow(10, Math.Clamp(digits, 1, 9)) - 1;

    const string Choices = "choices";

    /// <summary>A list's entries over the page, the chosen one yellow and in view.</summary>
    void ShowItems(OptionControl c, int right)
    {
        found = null;
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < c.Items.Count; i++)
        {
            int n = i;
            cells.Add(new("choice " + i, Form.Read(c.Items[i]), () => Form.Choose(c, n), Look: i == c.Index ? PhoneLook.Yellow : PhoneLook.Grey));
        }
        if (cells.Count == 0) return;
        ShowMenu(Choices, rows, cells, Math.Min(M.S(1000), rows.Box.W - 2 * M.Gap), rows.List.View.X + right);
        Settle();
        if (Popup.List.Find("choice " + c.Index) is { } chosen) Popup.List.Show(chosen);
    }

    /// <summary>A finger held on a row: what the mouse reads there, and the row's way back to its default.</summary>
    Action Holds(OptionControl c, OptionControl label)
    {
        string tip = c.Tip ?? label?.Tip;
        if (!c.Takes || c.Kind is OptionKind.Text) return null;
        if (c.Kind == OptionKind.Button) return string.IsNullOrEmpty(tip) ? null : () => Say(PhoneMarkup.Text(Form.Read(tip)));
        return () =>
        {
            string title = PhoneMarkup.Text(Form.Read(c.Kind is OptionKind.Check or OptionKind.Radio ? c.Label : label?.Label ?? c.Item));
            string text = string.IsNullOrEmpty(tip) ? "" : PhoneMarkup.Text(Form.Read(tip)) + "\n";
            AskQuestion(new PhoneQuestion(title, text + Own("reset_row"), Form.Read(InitText), Own("keep"), () => Form.Reset(c)));
        };
    }

    // ---- the search

    public int SearchTextSize => M.S(42);

    public void SearchChanged(string text)
    {
        KeepPlace();
        Form.Search(text);
        found = null;
        toPlace = true;
        ShowSearch(text, SearchFocused);
        Follow();
    }

    public void SearchFocusChanged(bool on)
    {
        ShowSearch(Form.Query, on);
        if (on && Form.Query.Length > 0 && !showsHits) { KeepPlace(); (showsHits, toPlace) = (true, true); Follow(); }
    }

    protected override void SearchTapped() => SearchFocus?.Invoke(true);

    protected override void SearchCleared()
    {
        bool typing = SearchFocused;
        SearchTextSet?.Invoke("");
        SearchChanged("");
        if (typing) SearchFocus?.Invoke(true);
    }

    /// <summary>The way back: the keyboard goes, then the page a match led to gives way to the matches, then the matches to the page.</summary>
    protected override bool LeaveSearch()
    {
        if (SearchFocused) { SearchFocus?.Invoke(false); return true; }
        if (Form.Query.Length == 0) return false;
        if (showsHits) SearchCleared();
        else { KeepPlace(); (showsHits, toPlace, found) = (true, true, null); Follow(); }
        return true;
    }
}
