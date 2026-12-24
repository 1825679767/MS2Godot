using Godot;
using Ms2.Ui.Launch;

namespace Ms2Godot.Ui.Launch;

/// <summary>
/// The server list with the engine's own controls and the system's fonts: what the player sees when the packs lack the art of the
/// others or cannot be read. The keys go through its controls as the engine moves them.
/// </summary>
sealed partial class ServerPlainPage : ServerPage
{
    static readonly string[] FontNames = { "Noto Sans CJK KR", "Noto Sans CJK JP", "Noto Sans", "DejaVu Sans", "sans-serif" };
    static readonly Color Ground = new("14181f"), PanelColor = new("1e242e"), Muted = new("98a4b5"), Error = new("ff7a7a"), Good = new("7fd8a2"), Bad = new("f0a35e");

    sealed record Row(Button Name, Label Address, Label Status);

    readonly List<Row> rows = new();
    VBoxContainer rowsBox;
    Label empty, note, askTitle, askText, askError;
    Button single, add, edit, remove, refresh, connect, files, filesSet, also, yes, no;
    Control overlay, fieldsBox;
    LineEdit nameEdit, addressEdit;
    float unit;
    int letters;
    float RowHeight => (PhoneUi.Chosen(GetWindow()) ? 50 : 40) * unit;

    internal Button Single => single;

    public ServerPlainPage(ServerBrowser servers) : base(servers) => Name = "ServerPlainPage";

    public override void _Ready()
    {
        Servers.Changed = Show;
        Servers.Asked = Asked;
        Relayout();
    }

    /// <summary>The size of everything on it: larger on a high screen, for fingers as large as fits, and never larger than that.</summary>
    static float UnitFor(Vector2 screen, bool fingers)
    {
        float fits = Math.Min(screen.X / (PageWidth * Wider + 40), screen.Y / (640 * Wider));
        return Math.Max(0.5f, fingers ? fits : Math.Min(fits, Math.Max(1, screen.Y / 1080) * UiScale.ExtraScalePercent / 100f));
    }

    const float PageWidth = 860;
    /// <summary>How much wider the parts are for larger letters.</summary>
    static float Wider => UiAssets.ScaledControlSize(100) / 100f;

    /// <summary>Its controls are made for one size; another size makes them again.</summary>
    internal override void Relayout()
    {
        float now = UnitFor(ScreenMode.PixelSize(GetWindow()), PhoneUi.Chosen(GetWindow()));
        if (now == unit && letters == Settings.TextSize) return;
        (unit, letters) = (now, Settings.TextSize);
        foreach (var c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        rows.Clear();
        before = null;
        Theme = MakeTheme();
        AddChild(Full(new ColorRect { Color = Ground, MouseFilter = MouseFilterEnum.Ignore }));
        Build();
        BuildAsk();
        Show();
        if (Servers.Chosen >= 0) rows[Servers.Chosen].Name.GrabFocus(); else single.GrabFocus();
        if (Servers.Question != ServerAsk.None) Asked();
    }

    int Letters(int size) => Math.Max(1, (int)MathF.Round(UiAssets.ScaledControlSize(size) * unit));

    static T Full<T>(T c) where T : Control { c.SetAnchorsPreset(LayoutPreset.FullRect); return c; }

    Theme MakeTheme()
    {
        var theme = new Theme
        {
            DefaultFont = UiAssets.ControlFont(new SystemFont { FontNames = FontNames, Antialiasing = TextServer.FontAntialiasing.Gray }),
            DefaultFontSize = Letters(17),
        };
        var panel = new StyleBoxFlat { BgColor = PanelColor };
        panel.SetCornerRadiusAll(8);
        panel.SetContentMarginAll(28 * unit);
        theme.SetStylebox("panel", "PanelContainer", panel);
        // the engine's own boxes keep the text 4 pixels from the side whatever its size
        StyleBoxFlat Side(string color, bool line = false)
        {
            var g = new StyleBoxFlat { BgColor = new Color(color), BorderColor = Colors.White };
            (g.ContentMarginLeft, g.ContentMarginRight) = (12 * unit, 12 * unit);
            g.DrawCenter = !line;
            if (line) g.SetBorderWidthAll(Math.Max(1, (int)unit));
            return g;
        }
        foreach (var (state, color) in new[] { ("normal", "161a21"), ("hover", "2b3442"), ("pressed", "0c0f14"), ("hover_pressed", "0c0f14"), ("disabled", "1a1f28") })
            theme.SetStylebox(state, "Button", Side(color));
        theme.SetStylebox("focus", "Button", Side("ffffff", true));
        theme.SetStylebox("normal", "LineEdit", Side("161a21"));
        theme.SetStylebox("focus", "LineEdit", Side("ffffff", true));
        return theme;
    }

    string T(string key) => Servers.Text(key);

    static Label Quiet(string text, Color? color = null)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        l.AddThemeColorOverride("font_color", color ?? Muted);
        return l;
    }

    T Box<T>(Control parent, int gap) where T : BoxContainer, new()
    {
        var b = new T();
        b.AddThemeConstantOverride("separation", (int)(gap * unit));
        parent.AddChild(b);
        return b;
    }

    Button Press(Control parent, string key, Action act, float width = 0)
    {
        var b = new Button { Text = T(key), CustomMinimumSize = new Vector2(width * unit, RowHeight) };
        b.Pressed += act;
        parent.AddChild(b);
        return b;
    }

    PanelContainer Panel(Control parent, float width)
    {
        var center = Full(new CenterContainer());
        parent.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(width * unit, 0) };
        center.AddChild(panel);
        return panel;
    }

    void Build()
    {
        var box = Box<VBoxContainer>(Panel(this, PageWidth * Wider), 12);
        var title = new Label { Text = T(LaunchText.Title) };
        title.AddThemeFontSizeOverride("font_size", Letters(28));
        box.AddChild(title);
        empty = Quiet(T(LaunchText.Empty) + "\n" + T(LaunchText.EmptyHint));
        box.AddChild(empty);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 300 * unit), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        box.AddChild(scroll);
        rowsBox = Box<VBoxContainer>(scroll, 6);
        rowsBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var small = Box<HBoxContainer>(box, 8);
        add = Press(small, LaunchText.Add, Servers.AskAdd, 110);
        edit = Press(small, LaunchText.Edit, Servers.AskEdit, 110);
        remove = Press(small, LaunchText.Remove, Servers.AskRemove, 110);
        refresh = Press(small, LaunchText.Refresh, Servers.Refresh, 110);
        note = Quiet("", Bad);
        box.AddChild(note);
        box.AddChild(new HSeparator());
        var large = Box<HBoxContainer>(box, 8);
        single = Press(large, LaunchText.Single, Servers.PlaySingle, 190);
        if (Servers.Options != null) Press(large, LaunchText.Options, Servers.OpenOptions, 110);
        Press(large, LaunchText.Quit, Servers.AskQuit, 110);
        large.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        connect = Press(large, LaunchText.Connect, Servers.Connect, 190);
    }

    void BuildAsk()
    {
        overlay = Full(new Control { Visible = false, MouseFilter = MouseFilterEnum.Stop });
        AddChild(overlay);
        overlay.AddChild(Full(new ColorRect { Color = new Color(0, 0, 0, 0.62f) }));
        var box = Box<VBoxContainer>(Panel(overlay, 520), 10);
        askTitle = new Label();
        askTitle.AddThemeFontSizeOverride("font_size", Letters(22));
        box.AddChild(askTitle);
        askText = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(askText);
        var fields = Box<VBoxContainer>(box, 8);
        fieldsBox = fields;
        LineEdit Field(string key, string hint, int length)
        {
            fields.AddChild(new Label { Text = T(key) });
            var e = new LineEdit { PlaceholderText = hint, MaxLength = length, CustomMinimumSize = new Vector2(0, RowHeight) };
            fields.AddChild(e);
            return e;
        }
        nameEdit = Field(LaunchText.Name, "", ServerBrowser.NameLength);
        addressEdit = Field(LaunchText.Address, T(LaunchText.AddressHint), ServerBrowser.AddressLength);
        nameEdit.TextChanged += t => Servers.NameText = t;
        addressEdit.TextChanged += t => Servers.AddressText = t;
        nameEdit.TextSubmitted += _ => addressEdit.GrabFocus();
        addressEdit.TextSubmitted += _ => Servers.Yes();
        fields.AddChild(new Label { Text = T(LaunchText.Files) });
        var folder = Box<HBoxContainer>(fields, 8);
        files = Press(folder, LaunchText.FilesDefault, Servers.ChooseFiles);
        files.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        (files.Alignment, files.ClipText) = (HorizontalAlignment.Left, true);
        filesSet = Press(folder, LaunchText.FilesPick, Servers.PressFiles, 120);
        askError = Quiet("", Error);
        box.AddChild(askError);
        var buttons = Box<HBoxContainer>(box, 8);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        also = Press(buttons, LaunchText.Connect, Servers.Also, 120);
        yes = Press(buttons, LaunchText.Yes, Servers.Yes, 120);
        no = Press(buttons, LaunchText.Cancel, Servers.No, 120);
    }

    new void Show()
    {
        while (rows.Count > Servers.Count) { rows[^1].Name.GetParent().QueueFree(); rows.RemoveAt(rows.Count - 1); }
        while (rows.Count < Servers.Count) rows.Add(AddRow(rows.Count));
        for (int i = 0; i < rows.Count; i++)
        {
            var (name, address, status) = rows[i];
            name.Text = Servers.NameOf(i) + (Servers.IsLast(i) ? "  (" + T(LaunchText.LastPlayed) + ")" : "");
            name.SetPressedNoSignal(i == Servers.Chosen);
            address.Text = Servers.AddressOf(i);
            string kind = Servers.KindText(i), ms = Servers.MsText(i), own = Servers.FilesOf(i);
            status.Text = Servers.StateText(i) + (ms.Length > 0 ? "  " + ms : "") + (kind.Length > 0 ? "  " + kind : "") + (own.Length > 0 ? "  " + own : "");
            status.AddThemeColorOverride("font_color", Servers.StateOf(i) switch { ServerState.Up => Good, ServerState.Down => Bad, _ => Muted });
        }
        empty.Visible = Servers.Count == 0;
        note.Text = Servers.Note;
        note.Visible = Servers.Note.Length > 0;
        connect.Disabled = edit.Disabled = remove.Disabled = Servers.Chosen < 0;
        refresh.Disabled = Servers.Count == 0 || Servers.Pending > 0;
        bool wrong = Servers.Error.Length > 0;
        askError.Text = wrong ? Servers.Error : Servers.Hint;
        askError.AddThemeColorOverride("font_color", wrong ? Error : Muted);
        askError.Visible = askError.Text.Length > 0;
        (files.Text, filesSet.Text) = (Servers.FilesText, Servers.FilesButton);
    }

    Row AddRow(int row)
    {
        var box = Box<HBoxContainer>(rowsBox, 8);
        var name = new Button { ToggleMode = true, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, RowHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        name.Pressed += () => { Servers.Choose(row); Show(); };
        name.GuiInput += e => { if (e is InputEventMouseButton { DoubleClick: true, ButtonIndex: MouseButton.Left }) Servers.Connect(); };
        name.FocusEntered += () => { if (Servers.Question == ServerAsk.None) Servers.Choose(row); };
        box.AddChild(name);
        var address = new Label { ClipText = true, CustomMinimumSize = new Vector2(190 * Wider * unit, 0) };
        address.AddThemeColorOverride("font_color", Muted);
        box.AddChild(address);
        var status = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(230 * Wider * unit, 0) };
        box.AddChild(status);
        return new Row(name, address, status);
    }

    Control before;
    int countBefore;
    void Asked()
    {
        bool asks = Servers.Question != ServerAsk.None;
        Show();         // the question that goes may have added a row: it takes the keys below
        if (asks && !overlay.Visible) (before, countBefore) = (GetViewport().GuiGetFocusOwner(), Servers.Count);
        overlay.Visible = asks;
        if (!asks)
        {
            if (Servers.Count > countBefore) rows[Servers.Chosen].Name.GrabFocus();
            else if (before != null && IsInstanceValid(before) && before.IsInsideTree() && !before.IsQueuedForDeletion()) before.GrabFocus(); else add.GrabFocus();
            before = null;
            return;
        }
        fieldsBox.Visible = Servers.HasFields;
        askTitle.Text = Servers.QuestionTitle;
        askText.Text = Servers.QuestionText;
        askTitle.Visible = Servers.HasFields;
        askText.Visible = !Servers.HasFields;
        (yes.Text, no.Text, also.Text) = (Servers.YesText, Servers.NoText, Servers.AlsoText);
        also.Visible = also.Text.Length > 0;
        if (!Servers.HasFields) { no.GrabFocus(); return; }
        nameEdit.MaxLength = Servers.NameRoom;
        (nameEdit.Text, addressEdit.Text) = (Servers.NameText, Servers.AddressText);
        StreamingChanged();
        if (Servers.AtFiles) filesSet.GrabFocus(); else nameEdit.GrabFocus();
    }

    internal override void StreamingChanged() => nameEdit.Secret = addressEdit.Secret = Servers.Streaming();

    internal override string FocusName => GetViewport().GuiGetFocusOwner() is { } f ? f is Button b ? b.Text : f.Name : null;

    internal override bool Pressed(InputEventKey k)
    {
        if (k.Keycode == Key.Escape) { if (!k.Echo) Servers.Back(); return true; }
        // Enter on a chosen row connects, as in the other looks
        if (k.Keycode is Key.Enter or Key.KpEnter && !k.Echo && Servers.Question == ServerAsk.None && rows.Any(r => r.Name.HasFocus())) { Servers.Connect(); return true; }
        return false;
    }
}
