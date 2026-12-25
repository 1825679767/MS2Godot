using Godot;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The options drawn natively: the picture of <see cref="OptionWindowHost"/>'s window. The page lies in a layer of its own that is cut
/// at the view and only moved when it scrolls; a row is drawn when it first comes near the view, and again only when its own look
/// changes.
/// </summary>
public sealed partial class OptionCanvas : NativeWindowCanvas
{
    public const string Movie = "uigameoptiondialog";
    internal const string Body = "gameoption_dialog_body";
    const string Text = "textField", TextSource = "gameoption_tab_interface", LineSymbol = "bg_inven_line";
    internal const string Close = "export_btn_exit", Button = "export_btn_type_a", ApplyButton = "export_btn_type_a_apply", GroupTab = "export_btn_tab", RedCircle = "red_circle",
        SheetRow = "export_renderer_category", Check = "export_checkboxt_black", Radio = "export_radio", Gauge = "export_slider_gauge", SliderTrack = "track",
        Spread = "export_btn_spread", Gap = "export_slider_gap", Drop = "export_dropdown_ani", MenuGround = "export_scrollinglist_black", MenuRow = "export_renderer_dropdown",
        OwnButton = "export_btn_type_d", Input = "gameoption_input", KeyButton = "gameoption_btn_input", KeyRowSymbol = "gameoption_renderer_key", Bar = "export_scroll",
        Bubble = "m_tooltip", BubbleClip = Gauge + "/" + Bubble + "/" + NativeArt.Unnamed;
    static readonly StringName NodeName = "OptionCanvas";
    /// <summary>How far beside the view a row is drawn already.</summary>
    const double Near = 80;
    const float Faint = 0.35f;
    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa), NoteColor = Color.Color8(0x70, 0x70, 0x70);

    readonly OptionWindowHost host;
    readonly OptionWindow win;

    DrawLayer back, light, sweep, front, view, content, keys, bubble, menu, menuRows;
    Part close, defaults, apply, ok, up, down, thumb, searchBox, searchGo, hits, filterBox, filterClear, menuUp, menuDown, menuThumb;
    DrawLayer barTrack;
    NativeFieldView search, filter;
    readonly List<Part> groups = new(), sheets = new(), rows = new(), cells = new(), unbinds = new(), menuParts = new();
    readonly List<DrawLayer> keyBacks = new();
    readonly List<Look> looks = new();
    readonly List<(DrawLayer Layer, NativeFieldView View)> inputs = new();
    OptionSheet shown;

    /// <summary>Everything a row's picture depends on beside its state.</summary>
    readonly record struct Look(OptionControl Of, double X, double Y, double Width, string Text, double Value, int Index, bool Dimmed, bool Held);

    public OptionCanvas(OptionWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        win.FinishTyping = As3View.FinishComposition;
        Name = NodeName;
    }

    /// <summary>The width of the row of buttons on top, which differs between the data sets.</summary>
    internal static double BarWidth(NativeWindowArt art) => art.Pictures.TransformOf(Body, "m_option") is { } at ? at.X.X * 10 : 660;

    /// <summary>How wide a row's text is drawn at the text size of now.</summary>
    internal static double RowWidth(NativeWindowArt art, UiAssets assets, string s)
    {
        if (string.IsNullOrEmpty(s) || TextsOf(art.Pictures).Texts is not { Count: > 0 } texts) return 0;
        var style = texts[0].Style;
        float grown = Settings.TextSize > TextSizePolicy.DefaultPercent ? Settings.TextSize / 100f : 1;
        return art.Text.Width(grown > 1 ? style.Sized(style.Grown * grown) : style, s, 1);
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Vector2 At(OptionBox b) => At(b.X, b.Y);
    static Rect2 Rect(OptionBox b) => new(At(b), At(b.Width, b.Height));
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    // ---- the pictures

    static NativePicture PanelOf(NativePictures p) => p.Part(Body, "panel", static (n, _) => n == "m_panel", 0, Transform2D.Identity);
    static NativePicture FrontOf(NativePictures p) => p.Part(Body, "front", static (n, c) => n == null && c != Efc, 0, Transform2D.Identity);
    static NativePicture TextsOf(NativePictures p) => p.Part(TextSource, "texts", static (n, c) => n == null && c == null, 0, Transform2D.Identity);
    static NativePicture TabOf(NativePictures p, int frame, double by) => p.Part(GroupTab, "tab", static (n, _) => n is null or Text, frame, Scaled(by, 1));
    static NativePicture KeyBack(NativePictures p) => p.Part(KeyRowSymbol, "row", static (n, _) => n is null or "m_guidName" or "m_addSecond" or "m_addGamePad", 0, Scaled(OptionWindow.KeyWidth / 469, .94));
    static NativePicture BubbleOf(NativePictures p) => p.Part(BubbleClip, "text", static (n, _) => n == "m_percent", 0, Transform2D.Identity);
    static double GroupScale(double width) => width / 72;

    /// <summary>Everything the window shows at once, prepared before it first opens.</summary>
    public static void Ask(NativePictures p)
    {
        AskTitleLight(p);
        PanelOf(p); FrontOf(p); TextsOf(p); KeyBack(p); BubbleOf(p); BubbleGround(p, BubbleLeast); BubbleEnd(p);
        foreach (string s in new[] { Close, Button, ApplyButton, SheetRow, Spread, Up, Down }) Rests(p, s);
        foreach (string s in new[] { Check, Radio }) Rests(p, s);
        Rests(p, GroupTab, f => { TabOf(p, f, GroupScale(90)); TabOf(p, f, GroupScale(98)); });
        Rests(p, Input, f => p.Get(Input, f, Scaled(OptionWindow.SearchBox.Width / 90, OptionWindow.SearchBox.Height / 30)));
        Rests(p, KeyButton, f => { p.Get(KeyButton, f, KeyScale(OptionWindow.GoBox)); p.Get(KeyButton, f, KeyScale(OptionWindow.CellBox(0))); p.Get(KeyButton, f, KeyScale(OptionWindow.CellBox(2))); });
        Rests(p, Drop, f => p.Get(Drop, f, Scaled(OptionForm.DropWidth / 90, 1)));
        Rests(p, OwnButton, f => { p.Get(OwnButton, f, ButtonScale(120, 29)); p.Get(OwnButton, f, ButtonScale(OptionForm.ButtonWidth, 29)); });
        foreach (string s in new[] { Gap, LineSymbol }) p.Get(s);
        if (p.Has(RedCircle)) p.Get(RedCircle);     // global data has no agreement page to put it on
        p.Fitted(Gauge, SliderTrack, 0, TrackSize);
        p.Fitted(Bar, "track", 0, BarSize);
    }

    static readonly Vector2 TrackSize = new((float)OptionWindow.SliderTrack, 8.6f);
    static Transform2D ButtonScale(double width, double height) => Scaled(width / 52, height / 29);
    static readonly Vector2 BarSize = new(24, 474);
    static Transform2D KeyScale(OptionBox b) => Scaled(b.Width / 204.018, b.Height / 32.01);

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    /// <summary>A label's field: that of a page's own texts.</summary>
    PictureText LabelField(double width, double height)
    {
        var texts = TextsOf(pics).Texts;
        if (texts.Count == 0) { pics.Fail("no text in " + TextSource); return Named(TextsOf(pics), Text); }
        return texts[0] with { Name = Text, Rect = new Rect2(0, 0, (float)width, (float)height), Start = default, Scale = Vector2.One };
    }

    /// <summary>A text whole in its field: on one line, on more where the field has the height, and smaller when that is not enough.</summary>
    void DrawWhole(DrawLayer l, PictureText t, string s, Vector2 at, Color? color = null)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (TextWidth(t, s) <= t.Rect.Size.X - 4) { DrawText(l, t, s, at, color); return; }
        DrawRich(l, t with { Style = t.Style.Wrapped() }, s.Replace("&", "&amp;").Replace("<", "&lt;"), at, color, true, true, true);
    }

    /// <summary>The field of a picture's text with its box's own width instead of the symbol's.</summary>
    static PictureText Wide(PictureText t, double x, double width) =>
        t with { Rect = new Rect2((float)x, t.Rect.Position.Y, (float)width, t.Rect.Size.Y), Start = default, Scale = Vector2.One };

    // ---- the layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        light = NewLayer();
        sweep = NewLayer(true);
        front = NewLayer();
        defaults = Foot(Button, OptionSpot.Defaults, "$s_gameoption_button_init");
        apply = Foot(ApplyButton, OptionSpot.Apply, "$s_gameoption_button_apply");
        ok = Foot(Button, OptionSpot.Ok, "$s_gameoption_button_ok");
        close = NewPart(Close, 0, p => DrawPicture(p.Layer, pics.Get(Close, p.Frame), At(OptionWindow.CloseBox)));
        barTrack = NewLayer();
        up = NewPart(Up, 0, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(win.Scroll.X, win.Scroll.Y)));
        down = NewPart(Down, 0, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(win.Scroll.X, win.Scroll.Y + win.Scroll.Arrow + win.Scroll.Track)));
        thumb = NewPart(Thumb, 0, p => DrawThumb(p, win.Scroll));
        view = NewLayer();
        content = NewLayer(inside: view);
        keys = NewLayer(inside: view);
        filterBox = NewPart(Input, 0, p => DrawBox(p, win.Box(new(OptionSpot.Filter))), NewLayer(inside: view));
        filterClear = NewPart(KeyButton, 0, p => DrawKeyButton(p, win.Box(new(OptionSpot.FilterClear)), "X"), NewLayer(inside: view));
        searchBox = NewPart(Input, 0, p => DrawBox(p, OptionWindow.SearchBox));
        searchGo = NewPart(KeyButton, 0, DrawGo);
        hits = NewPart(Drop, 0, p => DrawDropBox(p, OptionWindow.HitsBox, win.Form.HitsTitle));
        bubble = NewLayer();
        menu = NewLayer();
        menuRows = NewLayer(inside: menu);
        menuUp = NewPart(Up, 1, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(win.MenuBar.X, win.MenuBar.Y)));
        menuDown = NewPart(Down, 1, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(win.MenuBar.X, win.MenuBar.Y + win.MenuBar.Arrow + win.MenuBar.Track)));
        menuThumb = NewPart(Thumb, 1, p => DrawThumb(p, win.MenuBar));
        search = NewField(NewLayer(), win.SearchField);
        filter = NewField(NewLayer(inside: view), win.FilterField);
        Cut();
    }

    void Cut()
    {
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, Rect(OptionWindow.View));
        RenderingServer.CanvasItemSetClip(view.Id, true);
    }

    Part Foot(string symbol, OptionSpot spot, string label) => NewPart(symbol, (int)spot, p =>
    {
        var at = At(win.Box(new(spot)));
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawWhole(p.Layer, Named(pic, Text), assets.Str(label), at);
    });

    // ---- drawing

    string StateOf(OptionHit h, bool selected = false)
    {
        string s = selected ? "selected_" : "";
        if (!win.Enabled(h)) return s + "disabled";
        if (win.Pressed.Part != OptionSpot.None) return s + (win.Pressed != h ? "up" : win.Hover == h ? "down" : "over");
        return s + (win.Hover == h ? "over" : "up");
    }

    void ShowNew(Part p, string state, bool all) { if (all || p.State != state) Show(p, state); }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled) DrawTitleLight(light, sweep);
        bool all = d == OptionDirty.All;
        if ((d & OptionDirty.Back) != 0) DrawBack();
        if ((d & OptionDirty.Groups) != 0) DrawGroups(all);
        if ((d & OptionDirty.Sheets) != 0) DrawSheets(all);
        if (shown != win.Page || all) { shown = win.Page; ClearPage(); d |= OptionDirty.Rows | OptionDirty.Place | OptionDirty.Bar; }
        if ((d & OptionDirty.Place) != 0) TalkScenery.Place(content, OptionWindow.PageX, OptionWindow.PageY - win.Offset);
        if ((d & (OptionDirty.Rows | OptionDirty.Place)) != 0)
        {
            if (win.OnKeys) DrawKeys((d & OptionDirty.Rows) != 0);
            else DrawRows();
            PlaceFields();
        }
        if ((d & OptionDirty.Bar) != 0) DrawScroll(win.Scroll, up, down, thumb, barTrack, OptionSpot.BarUp, OptionSpot.BarDown, OptionSpot.BarThumb);
        if ((d & OptionDirty.Foot) != 0) DrawFoot(all);
        if ((d & (OptionDirty.Rows | OptionDirty.Place)) != 0) DrawBubble();
        if ((d & OptionDirty.Menu) != 0) DrawMenu();
    }

    void DrawBack()
    {
        back.Clear(); front.Clear();
        DrawPicture(back, PanelOf(pics), Vector2.Zero);
        var pic = FrontOf(pics);
        DrawPicture(front, pic, Vector2.Zero);
        if (pic.Texts.Count > 0) DrawWhole(front, pic.Texts[0], assets.Str("$s_gameoption_title"), Vector2.Zero);
        else pics.Fail("no title in " + Body);
    }

    void DrawGroups(bool all)
    {
        var list = win.Form.Groups;
        while (groups.Count < list.Count) groups.Add(NewPart(GroupTab, groups.Count, DrawGroup, NewLayer(under: front)));
        for (int i = 0; i < groups.Count; i++)
            if (i >= list.Count) Hide(groups[i]);
            else Show(groups[i], StateOf(new(OptionSpot.Group, i), list[i] == win.Form.CurrentGroup));
    }

    void DrawGroup(Part p)
    {
        if (p.Index >= win.Form.Groups.Count) return;
        var g = win.Form.Groups[p.Index];
        var box = win.Box(new(OptionSpot.Group, p.Index));
        double by = GroupScale(box.Width);
        DrawPicture(p.Layer, TabOf(pics, p.Frame, by), At(box));
        var t = Named(pics.Get(GroupTab, p.Frame), Text);
        DrawWhole(p.Layer, Wide(t, 2, box.Width - 4), assets.Str(g.Label), At(box));
        if (g.RedCircle && pics.Has(RedCircle)) DrawPicture(p.Layer, pics.Get(RedCircle, 0, Scaled(.818, .783)), At(box.Right - 18.4, box.Y - 8.4));
    }

    void DrawSheets(bool all)
    {
        var list = win.Form.CurrentGroup?.Sheets;
        int n = list?.Count ?? 0;
        while (sheets.Count < n) sheets.Add(NewPart(SheetRow, sheets.Count, DrawSheet, NewLayer(under: front)));
        for (int i = 0; i < sheets.Count; i++)
            if (i >= n || !list[i].Listed) Hide(sheets[i]);
            else Show(sheets[i], StateOf(new(OptionSpot.Sheet, i), list[i] == win.Page));
    }

    void DrawSheet(Part p)
    {
        if (win.Form.CurrentGroup is not { } g || p.Index >= g.Sheets.Count) return;
        var at = At(win.Box(new(OptionSpot.Sheet, p.Index)));
        var pic = pics.Get(SheetRow, p.Frame);
        DrawPicture(p.Layer, pic, at);
        // one line, made smaller when it is too long: a second one has no room in the row
        var t = Named(pic, Text);
        t = t with { Rect = new Rect2(t.Rect.Position.X, 0, t.Rect.Size.X, (float)OptionWindow.SheetHeight) };
        DrawTextWithin(p.Layer, t, assets.Str(g.Sheets[p.Index].Label), at, t.Rect.Size.X - 4, middle: true);
    }

    void DrawThumb(Part p, ListScroll bar) => DrawPicture(p.Layer, pics.Get(Thumb, p.Frame, Scaled(1, bar.ThumbHeight / 25)), At(bar.X, bar.ThumbY));

    void DrawScroll(ListScroll bar, Part up, Part down, Part thumb, DrawLayer track, OptionSpot upSpot, OptionSpot downSpot, OptionSpot thumbSpot)
    {
        track.Clear();
        DrawPicture(track, pics.Fitted(Bar, "track", 0, At(24, bar.Track)), At(bar.X, bar.Y + bar.Arrow));
        Show(up, StateOf(new(upSpot)));
        Show(down, StateOf(new(downSpot)));
        if (bar.Last > 0) Show(thumb, StateOf(new(thumbSpot))); else Hide(thumb);
    }

    // ---- the foot

    void DrawFoot(bool all)
    {
        ShowNew(close, StateOf(new(OptionSpot.Close)), all);
        ShowNew(defaults, StateOf(new(OptionSpot.Defaults)), all);
        ShowNew(apply, StateOf(new(OptionSpot.Apply)), all);
        ShowNew(ok, StateOf(new(OptionSpot.Ok)), all);
        ShowNew(searchBox, win.SearchField.Focused ? "focused" : win.Hover.Part == OptionSpot.Search ? "over" : "default", all);
        ShowNew(searchGo, StateOf(new(OptionSpot.SearchGo)), all);
        Show(hits, StateOf(new(OptionSpot.Hits), win.MenuOpen && win.MenuOwner == null));
        PlaceField(search, OptionWindow.SearchBox, OptionWindow.SearchText, assets.Str(OptionWindow.SearchHint));
    }

    /// <summary>A line of text entry in its box; the text stands halfway down it at any size.</summary>
    void PlaceField(NativeFieldView v, OptionBox box, OptionBox text, string hint)
    {
        var style = StyleOf(Named(pics.Get(Input), Text));
        float line = assets.LineRatios(style.FontClass).Height * style.Size;
        v.Place(style, new Rect2(At(text.X - 2, box.Y + (box.Height - line) / 2 - 2), new Vector2((float)text.Width + 4, line + 4)), line);
        if (hint != null) v.Hint(hint, HintColor);
    }

    void DrawBox(Part p, OptionBox b) => DrawPicture(p.Layer, pics.Get(Input, p.Frame, Scaled(b.Width / 90, b.Height / 30)), At(b));

    /// <summary>The button in the search with its magnifying glass.</summary>
    void DrawGo(Part p)
    {
        var b = OptionWindow.GoBox;
        DrawPicture(p.Layer, pics.Get(KeyButton, p.Frame, KeyScale(b)), At(b));
        var color = Named(pics.Get(KeyButton, p.Frame), Text).Style.Color;
        double size = b.Height, left = b.X + (b.Width - size) / 2;
        const int points = 25;
        var ring = new Vector2[points];
        for (int i = 0; i < points; i++)
            ring[i] = At(left + size * .44 + size * .18 * Math.Cos(i * Math.Tau / (points - 1)), b.Y + size * .44 + size * .18 * Math.Sin(i * Math.Tau / (points - 1)));
        RenderingServer.CanvasItemAddPolyline(p.Layer.Id, ring, new[] { color }, 2, true);
        RenderingServer.CanvasItemAddLine(p.Layer.Id, At(left + size * .57, b.Y + size * .57), At(left + size * .73, b.Y + size * .73), color, 2, true);
    }

    void DrawKeyButton(Part p, OptionBox b, string label)
    {
        var at = At(b);
        DrawPicture(p.Layer, pics.Get(KeyButton, p.Frame, KeyScale(b)), at);
        var t = Beside(Wide(Named(pics.Get(KeyButton, p.Frame), Text), 0, b.Width), 0, b.Height);
        // the buttons of a game pad are pictures, two of them for a second level
        if (label.Contains("<img", StringComparison.OrdinalIgnoreCase)) DrawRich(p.Layer, t with { Rect = new Rect2(0, 0, (float)b.Width, (float)b.Height) }, label, at, middle: true, shrinks: true);
        else DrawTextWithin(p.Layer, t, label, at, (float)b.Width - 6);
    }

    void DrawDropBox(Part p, OptionBox b, string label)
    {
        var at = At(b);
        DrawPicture(p.Layer, pics.Get(Drop, p.Frame, Scaled(b.Width / 90, b.Height / 30)), at);
        var t = Named(pics.Get(Drop, p.Frame), Text);
        DrawWhole(p.Layer, Wide(t, 5, b.Width - 34), label, at);
    }

    // ---- the page

    void ClearPage()
    {
        foreach (var p in rows) Hide(p);
        for (int i = 0; i < looks.Count; i++) looks[i] = default;
        foreach (var p in cells) Hide(p);
        foreach (var p in unbinds) Hide(p);
        foreach (var l in keyBacks) l.Clear();
        Hide(filterBox); Hide(filterClear);
        RenderingServer.CanvasItemSetVisible(content.Id, !win.OnKeys);
    }

    static string SymbolOf(OptionControl c) => c.Kind switch
    {
        OptionKind.Check => Check, OptionKind.Radio => Radio, OptionKind.Slider => Spread, OptionKind.Drop => Drop, OptionKind.Input => Input, OptionKind.Button => OwnButton, _ => LineSymbol,
    };

    void DrawRows()
    {
        win.Form.Dim();
        var list = win.Rows;
        while (rows.Count < list.Count)
        {
            rows.Add(NewPart(LineSymbol, rows.Count, DrawRow, NewLayer(inside: content)));
            looks.Add(default);
        }
        double top = win.Offset - Near, end = win.Offset + OptionWindow.ViewHeight + Near;
        for (int i = 0; i < list.Count; i++)
        {
            var (c, p) = (list[i], rows[i]);
            if (!c.Shown) { if (looks[i].Of != null) { Hide(p); looks[i] = default; } continue; }
            if (looks[i].Of == null && (c.Bottom < top || c.Y > end)) continue;
            var hit = new OptionHit(OptionSpot.Row, i);
            string state = c.Kind switch
            {
                OptionKind.Check or OptionKind.Radio => StateOf(hit, c.Selected),
                OptionKind.Slider or OptionKind.Button => StateOf(hit),
                OptionKind.Drop => StateOf(hit, win.MenuOwner == c),
                OptionKind.Input => !c.Takes ? "disabled" : win.InputField(IndexOf(c)).Focused ? "focused" : win.Hover == hit ? "over" : "default",
                _ => "",
            };
            var look = new Look(c, c.X, c.Y, c.Width, c.Kind == OptionKind.Drop ? c.Item : c.Label, c.Value, c.Index, c.Dimmed, win.Held == c);
            if (looks[i] == look && p.State == state) continue;
            if (looks[i].Of != c) { Hide(p); p.Symbol = SymbolOf(c); }
            if (looks[i].Dimmed != c.Dimmed || looks[i].Of == null)
                RenderingServer.CanvasItemSetModulate(p.Layer.Id, new Color(1, 1, 1, c.Dimmed ? Faint : 1));
            looks[i] = look;
            Show(p, state);
        }
        for (int i = list.Count; i < rows.Count; i++) if (looks[i].Of != null) { Hide(rows[i]); looks[i] = default; }
    }

    int IndexOf(OptionControl c)
    {
        for (int i = 0; i < win.InputRows.Count; i++) if (win.InputRows[i] == c) return i;
        return 0;
    }

    void DrawRow(Part p)
    {
        if (p.Index >= win.Rows.Count) return;
        var c = win.Rows[p.Index];
        var (l, at) = (p.Layer, At(c.X, c.Y));
        switch (c.Kind)
        {
            case OptionKind.Line:
                DrawPicture(l, pics.Get(LineSymbol, 0, Scaled(c.Width / 30, 1)), at);
                break;
            case OptionKind.Heading or OptionKind.Value or OptionKind.Text or OptionKind.Note:
                DrawWhole(l, LabelField(c.Width, c.Height), win.Form.Read(c.Label), at, c.Kind == OptionKind.Note ? NoteColor : null);
                break;
            case OptionKind.Check:
                DrawLabelled(p, c, at, 29);
                break;
            case OptionKind.Radio:
                DrawLabelled(p, c, at, 24);
                break;
            case OptionKind.Slider:
                DrawSlider(p, c, at);
                break;
            case OptionKind.Drop:
                DrawDropBox(p, new(c.X, c.Y, c.Width, c.Height), win.Form.Read(c.Item));
                break;
            case OptionKind.Input:
                DrawBox(p, new(c.X, c.Y, c.Width, c.Height));
                break;
            case OptionKind.Button:
                DrawPicture(l, pics.Get(p.Symbol, p.Frame, ButtonScale(c.Width, c.Height)), at);
                var t = Named(pics.Get(p.Symbol, p.Frame), Text);
                DrawTextWithin(l, Beside(Wide(t, 4, c.Width - 8), 0, c.Height), win.Form.Read(c.Label), at, (float)c.Width - 12);
                break;
        }
    }

    void DrawLabelled(Part p, OptionControl c, Vector2 at, double x)
    {
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        var t = Named(pic, Text);
        DrawWhole(p.Layer, Wide(t, x - 2, c.Width - x), win.Form.Read(c.Label), at);
    }

    void DrawSlider(Part p, OptionControl c, Vector2 at)
    {
        var l = p.Layer;
        double share = OptionWindow.Share(c), range = OptionWindow.SliderRange;
        DrawPicture(l, pics.Fitted(Gauge, SliderTrack, 0, TrackSize), at + At(1.8, 5.7));
        DrawPicture(l, pics.Fitted(Gauge, "m_statusBar", 0, At(6.8 + range * share, 6)), at + At(3, 7));
        int steps = c.Step > 0 ? (int)Math.Round((c.Max - c.Min) / c.Step) : 0;
        if (steps is > 0 and <= MostGaps)
            for (int i = 0; i <= steps; i++) DrawPicture(l, pics.Get(Gap), at + At(4.5 + (range + 3) * i / steps, 14.3));
        DrawPicture(l, pics.Get(Spread, p.Frame), at + At(OptionWindow.ThumbAt(c), 0));
    }

    /// <summary>A slider with more steps than this shows no mark for each.</summary>
    const int MostGaps = 40;

    // The bubble over a held slider: the clip in it moves and fades in once, so the parts are drawn where that clip has them
    // and the layer goes through its frames.
    const double BubbleLeast = 32.25, BubbleRim = 17.7, BubbleUp = 31, BubbleHeight = 26, BubbleTail = 19;
    static readonly Vector2 TailSize = new(13, 10);
    OptionControl bubbleOver;
    double bubbleTime, bubbleX, bubbleY;
    int bubbleFrame, bubbleLast;

    static NativePicture BubbleGround(NativePictures p, double width) => p.Fitted(BubbleClip, "m_bg", 0, At(width, BubbleHeight));
    static NativePicture BubbleEnd(NativePictures p) => p.Fitted(BubbleClip, "m_tail", 0, TailSize);

    void DrawBubble()
    {
        bubble.Clear();
        if (win.Held is not { } c || win.Form.Bubble(c) is not { Length: > 0 } text)
        {
            (bubbleOver, bubbleFrame, bubbleLast) = (null, 0, 0);
            return;
        }
        var box = win.BoxOf(c);
        var t = Named(BubbleOf(pics), "m_percent");
        double width = Math.Max(BubbleLeast, TextWidth(t, text) + BubbleRim), middle = box.X + OptionWindow.ThumbAt(c) + 11;
        DrawPicture(bubble, BubbleGround(pics, width), At(0, -2));
        DrawPicture(bubble, BubbleEnd(pics), At(width / 2 - TailSize.X / 2, BubbleTail));
        DrawText(bubble, Beside(t with { Rect = new Rect2(0, 0, (float)width, 22), Start = default }, -2, BubbleTail + 4), text, Vector2.Zero, whole: true);
        (bubbleX, bubbleY) = (middle - width / 2, box.Y - BubbleUp);
        if (bubbleOver != c) (bubbleOver, bubbleTime, bubbleFrame, bubbleLast) = (c, 0, 0, pics.Timeline(Gauge + "/" + Bubble).Frames - 1);
        PlaceBubble();
        if (BubbleMoves) Wake();
    }

    void PlaceBubble()
    {
        var (at, alpha) = pics.PlaceAt(Gauge + "/" + Bubble, null, bubbleFrame) ?? (Transform2D.Identity, 1);
        TalkScenery.Place(bubble, bubbleX + at.Origin.X, bubbleY + at.Origin.Y, alpha);
    }

    bool BubbleMoves => bubbleFrame < bubbleLast;

    void MoveBubble(double delta)
    {
        if (!BubbleMoves) return;
        int f = Math.Min(bubbleLast, (int)((bubbleTime += delta) * Fps));
        if (f == bubbleFrame) return;
        bubbleFrame = f;
        PlaceBubble();
    }

    // ---- the keys

    void DrawKeys(bool all)
    {
        ShowNew(filterBox, win.FilterField.Focused ? "focused" : win.Hover.Part == OptionSpot.Filter ? "over" : "default", all);
        ShowNew(filterClear, StateOf(new(OptionSpot.FilterClear)), all);
        var list = win.Page.KeyRows;
        while (keyBacks.Count < OptionWindow.KeysShown)
        {
            int i = keyBacks.Count;
            keyBacks.Add(NewLayer(inside: keys));
            for (int s = 0; s < 3; s++) cells.Add(NewPart(KeyButton, i * 3 + s, DrawCell, NewLayer(inside: keys)));
            unbinds.Add(NewPart(KeyButton, i, DrawUnbind, NewLayer(inside: keys)));
        }
        for (int i = 0; i < keyBacks.Count; i++)
        {
            int n = win.Scroll.First + i;
            keyBacks[i].Clear();
            if (n >= list.Count) { for (int s = 0; s < 3; s++) Hide(cells[i * 3 + s]); Hide(unbinds[i]); continue; }
            var at = At(OptionWindow.PageX + OptionWindow.KeysX, OptionWindow.PageY + OptionWindow.KeysY + i * OptionWindow.KeyHeight);
            var pic = KeyBack(pics);
            DrawPicture(keyBacks[i], pic, at);
            Vector2 first = At(OptionWindow.CellBox(0)), second = At(OptionWindow.CellBox(1)), pad = At(OptionWindow.CellBox(2));
            float high = (float)OptionWindow.CellBox(0).Height;
            DrawWhole(keyBacks[i], Beside(Wide(Named(pic, "m_guidName"), 0, first.X - 9), 0, high), win.Form.Read(list[n].Label), at);
            Or("m_addSecond", first.X + OptionWindow.CellBox(0).Width, second.X);
            Or("m_addGamePad", second.X + OptionWindow.CellBox(1).Width, pad.X);
            void Or(string name, double from, double to) => DrawText(keyBacks[i], Beside(Wide(Named(pic, name), from, to - from), 0, high), OrText(pic, name), at);
            for (int s = 0; s < 3; s++)
                Show(cells[i * 3 + s], StateOf(new(OptionSpot.Cell, n * 4 + s), win.Form.Cell is { } c && Equals(c.Guid, list[n].KeyGuid) && c.Slot == s));
            Show(unbinds[i], StateOf(new(OptionSpot.Unbind, n)));
        }
    }

    string OrText(NativePicture p, string name) => assets.Str(Named(p, name).Initial);

    void DrawCell(Part p)
    {
        int n = win.Scroll.First + p.Index / 3, s = p.Index % 3;
        if (n >= win.Page.KeyRows.Count) return;
        DrawKeyButton(p, win.Box(new(OptionSpot.Cell, n * 4 + s)), win.Form.Read(OptionForm.KeyOf(win.Page.KeyRows[n], s)));
    }

    void DrawUnbind(Part p) => DrawKeyButton(p, win.Box(new(OptionSpot.Unbind, win.Scroll.First + p.Index)), "X");

    // ---- the texts that are typed

    void PlaceFields()
    {
        RenderingServer.CanvasItemSetVisible(filterBox.Layer.Id, win.OnKeys);
        var box = win.Box(new(OptionSpot.Filter));
        PlaceField(filter, box, win.OnKeys ? OptionWindow.TextOf(box, box.Right) : new(-9999, 0, 10, 10), assets.Str(OptionWindow.FilterHint));
        while (inputs.Count < win.InputRows.Count)
        {
            var l = NewLayer(inside: view);
            inputs.Add((l, NewField(l, win.InputField(inputs.Count))));
        }
        for (int i = 0; i < inputs.Count; i++)
        {
            bool on = i < win.InputRows.Count && win.InputRows[i].Shown;
            RenderingServer.CanvasItemSetVisible(inputs[i].Layer.Id, on);
            if (!on) continue;
            box = win.BoxOf(win.InputRows[i]);
            PlaceField(inputs[i].View, box, OptionWindow.TextOf(box, box.Right), null);
        }
    }

    protected override bool Moves => BubbleMoves || win.SearchField.Focused || win.FilterField.Focused || AnyInput;
    bool AnyInput { get { for (int i = 0; i < win.InputRows.Count; i++) if (win.InputField(i).Focused) return true; return false; } }

    protected override void Move(double delta)
    {
        MoveBubble(delta);
        search.Frame(delta);
        filter.Frame(delta);
        foreach (var (_, v) in inputs) v.Frame(delta);
    }

    public override void TextChanged()
    {
        base.TextChanged();
        if (Filled) win.Form.Relayout();
        search?.Again();
        filter?.Again();
        foreach (var (_, v) in inputs) v.Again();
    }

    // ---- the open list

    void DrawMenu()
    {
        menu.Clear();
        int n = win.MenuOpen ? win.MenuBar.ShownRows : 0;
        while (menuParts.Count < n) menuParts.Add(NewPart(MenuRow, menuParts.Count, DrawMenuRow, NewLayer(inside: menuRows)));
        for (int i = n; i < menuParts.Count; i++) Hide(menuParts[i]);
        menuRows.Clear();
        if (n == 0) { Hide(menuUp); Hide(menuDown); Hide(menuThumb); return; }
        var b = win.MenuBox;
        DrawPicture(menu, pics.Get(MenuGround, 0, Scaled(b.Width / 20, b.Height / 20)), At(b));
        for (int i = 0; i < n; i++)
        {
            int row = win.MenuBar.First + i;
            if (row >= win.MenuBar.Rows) { Hide(menuParts[i]); continue; }
            Show(menuParts[i], StateOf(new(OptionSpot.MenuRow, row), row == win.MenuIndex));
        }
        if (win.MenuBar.Last > 0) DrawScroll(win.MenuBar, menuUp, menuDown, menuThumb, menuRows, OptionSpot.MenuUp, OptionSpot.MenuDown, OptionSpot.MenuThumb);
        else { Hide(menuUp); Hide(menuDown); Hide(menuThumb); }
    }

    void DrawMenuRow(Part p)
    {
        int row = win.MenuBar.First + p.Index;
        if (!win.MenuOpen || row >= win.MenuBar.Rows) return;
        var b = win.Box(new(OptionSpot.MenuRow, row));
        DrawPicture(p.Layer, pics.Get(MenuRow, p.Frame, Scaled(b.Width / 171, b.Height / 26)), At(b));
        DrawWhole(p.Layer, Wide(Named(pics.Get(MenuRow, p.Frame), Text), 1, b.Width - 4), win.MenuText(row), At(b));
    }
}
