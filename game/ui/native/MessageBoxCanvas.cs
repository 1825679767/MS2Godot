using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The message boxes drawn natively: the picture of <see cref="MessageBoxWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// One set of layers serves every type; <see cref="MessageBoxLayout"/> says what a type shows and where it stands. The PC and the
/// phone show the same picture, the host makes it larger there.
/// </summary>
public sealed partial class MessageBoxCanvas : NativeWindowCanvas
{
    public const string Movie = "uimessagebox";
    const string Ground = "msgbox_ok", Painted = "msgbox_monologue", Sheet = "msgbox_blackBg", Portrait = "msgbox_profile_ok";
    const string DarkField = "export_bg_goods", BarLine = "msgbox_scrollText", Bar = "export_scroll", Text = "textField";
    const string RadioButton = "export_radio_white", DropDown = "export_dropdown_ani", ListGround = "export_scrollinglist_black", ListRow = "export_renderer_dropdown";
    const string Number = "msgbox_textinput_cnt", StepButton = "msgbox_btn_qnt", PageButton = "btn_ch_home", RetractButton = "export_btn_type_d";
    const string Slot = "export_slot", SlotGround = "m_defaultSlotBg", Payment = "export_icon_payment";
    static readonly StringName NodeName = "MessageBoxCanvas";
    static readonly HashSet<string> TextNames = new()
    {
        "m_msg", "m_title", "m_name", "m_name2", "m_msg2", "m_buffDesc", "m_extraBuffDesc", "m_lockConfirm", "m_warn", "m_price", "m_charName", "m_charDetail", "m_msgTitle", "m_msgMain", "m_checkbox0Msg",
        "m_errorMsg", "m_subText1", "m_subText2", "m_totalCount",
    };
    /// <summary>The buttons' symbols and the size each is painted in.</summary>
    static readonly Dictionary<string, Vector2> Natural = new()
    {
        ["export_btn_type_a"] = new(106, 42), ["export_btn_type_a_106"] = new(106, 42), ["export_btn_type_a_156"] = new(156, 42), ["export_btn_type_b_156"] = new(156, 42),
        ["export_btn_type_d_a"] = new(70, 31), ["export_btn_type_d_b"] = new(70, 31), ["msgbox_btn_ok"] = new(262, 42), [Maintenance] = new(106, 42),
        [StageButton] = new(168, 54), [RetractButton] = new(52, 29), [PageButton] = new(70, 31), [StepButton] = new(39, 28),
    };
    const string Maintenance = "msgbox_maintenance_btn";
    static readonly string[] CheckSymbols = { "export_checkbox_white", "export_checkboxt_black", MessageBoxLayout.AgreementCheck };

    readonly MessageBoxWindowHost host;
    readonly MessageBoxWindow win;
    readonly Func<HtmlImage, TextNode.ImageBox> box;

    // the slots drawn by the shared slot code: two items, five needed ones, the buff's icon and the character's portrait
    const int Needed = 2, Icon = 7, Face = 8, Slots = 9;
    readonly BagSlotLook[] looks = new BagSlotLook[Slots];
    readonly DrawLayer[] slots = new DrawLayer[Slots];

    DrawLayer ground, view, content, texts, choices, track, list;
    readonly Part[] checks = new Part[2], buttons = new Part[3], steps = new Part[MessageBoxContent.Steps], pages = new Part[2];
    readonly string[] captions = new string[3];
    readonly List<Part> radios = new(), rows = new();
    // the lines of text entry: the picture of each, and what is typed over it
    Part[] entries = [];
    DrawLayer[] lights = [], fronts = [];
    DrawLayer[] typed = [];
    NativeFieldView[] fields = [];
    int asking;
    Part retract, drop, up, down, thumb;
    MessageBoxContent shown;

    public MessageBoxCanvas(MessageBoxWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
        box = im => TextNode.BoxOf(assets, Movie, Movie, im);
        for (int i = 0; i < Slots; i++) looks[i] = new BagSlotLook();
        win.Measure = MeasureText;
        win.LabelWidth = LabelWidth;
        win.FinishTyping = As3View.FinishComposition;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    // ---- the pictures

    static NativePicture TextsOf(NativePictures p, string symbol) => symbol == StageSymbol ? StageTexts(p) : p.Part(symbol, "texts", static (n, _) => n != null && TextNames.Contains(n), 0, Transform2D.Identity);
    const string Link = "m_hyperLink";
    /// <summary>The field of a link, which lies in a clip; null when the movie of the data set has none.</summary>
    static NativePicture LinkOf(NativePictures p, string symbol) => p.Has(symbol + "/" + Link) ? p.Part(symbol, "link", static (n, _) => n == Link, 0, Transform2D.Identity) : null;
    /// <summary>What a box paints itself, without a name.</summary>
    static NativePicture OwnOf(NativePictures p, string symbol) => p.Part(symbol, "ground", static (n, c) => n == null && c == null, 0, Transform2D.Identity);
    static NativePicture SlotGroundOf(NativePictures p, double scale) => p.Part(Slot, SlotGround, static (n, _) => n == SlotGround, 0, Scaled(scale, scale));

    /// <summary>Everything the boxes can show, prepared before the first one opens.</summary>
    public static void Ask(NativePictures p)
    {
        foreach (int type in MessageBoxLayout.Drawn) TextsOf(p, MessageBoxLayout.Of(type).Symbol);
        TextsOf(p, MessageBoxLayout.Of(0x24).Symbol);
        LinkOf(p, MessageBoxLayout.Of(MessageBoxContent.Terms).Symbol);
        AskStage(p);
        foreach (string s in new[] { Painted, Portrait, MessageBoxLayout.Of(0x18).Symbol }) OwnOf(p, s);
        foreach (string s in Natural.Keys) Frames(p, s);
        foreach (string s in CheckSymbols) Frames(p, s);
        foreach (string s in new[] { RadioButton, DropDown, ListRow, Up, Down, Thumb, SlotOver, Number, MessageBoxLayout.TextInput, MessageBoxLayout.MoneyInput, MessageBoxLayout.MeretInput, MessageBoxLayout.RoomLabel }) Frames(p, s);
        foreach (string s in new[] { DarkField, ListGround, Payment }) p.Get(s);
        SlotGroundOf(p, 1);
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
    }
    static void Frames(NativePictures p, string symbol) { for (int f = p.Timeline(symbol).Frames - 1; f >= 0; f--) p.Get(symbol, f); }

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, default, "");
    }

    const string LabelName = "label";
    /// <summary>The line of the link. One data set's movie has none: there it is written as the title in whose place it stands.</summary>
    PictureText LinkField(NativePicture link)
    {
        if (link != null) foreach (var t in link.Texts) if (t.Name == Text) return t;
        return Named(TextsOf(pics, win.Layout.Symbol), "m_title");
    }
    /// <summary>The field a text of the box is written in.</summary>
    PictureText FieldOf(BoxElement e, int frame = 0) => e.Item switch
    {
        BoxItem.Check when e.Symbol == MessageBoxLayout.AgreementCheck => Named(TextsOf(pics, win.Layout.Symbol), "m_checkbox0Msg"),
        BoxItem.Check or BoxItem.Radio => Named(pics.Get(e.Symbol ?? RadioButton, frame), Text) with { Name = LabelName },
        BoxItem.Link => LinkField(LinkOf(pics, win.Layout.Symbol)) with { Name = LabelName },
        BoxItem.Text when e.Symbol != null => Named(pics.Get(e.Symbol), Text) with { Name = LabelName },
        // the one message whose field has the name of a caption's
        BoxItem.Message when e.Name == Text => Named(TextsOf(pics, win.Layout.Symbol), Text) with { Name = LabelName },
        _ => Named(TextsOf(pics, win.Layout.Symbol), e.Name),
    };

    readonly Dictionary<PaintStyle, PaintStyle> own = new();
    int ownPercent;
    /// <summary>The box makes room for its texts, so they take the whole of the text size option, and break where they once ran out
    /// of their field. The captions of the buttons keep the rule of the other windows. The first box is measured before the canvas has
    /// drawn anything, so the option itself is asked.</summary>
    protected override PaintStyle StyleOf(PictureText t)
    {
        if (t.Style == null || t.Name == Text || t.Name == "m_price") return base.StyleOf(t);
        int percent = Settings.TextSize;
        if (percent != ownPercent) { own.Clear(); ownPercent = percent; }
        if (own.TryGetValue(t.Style, out var s)) return s;
        s = percent > TextSizePolicy.DefaultPercent ? t.Style.Sized(percent / 100f) : t.Style;
        return own[t.Style] = s.Wrap ? s : s.Wrapped();
    }

    (double Height, double Line) MeasureText(BoxElement e, string html, double width)
    {
        if (string.IsNullOrEmpty(html)) return (0, 0);
        var t = FieldOf(e);
        if (t.Style == null) return (0, 0);     // the pictures have no such field: the box goes back to the movie
        var laid = Laid(t with { Rect = new Rect2(0, 0, (float)width, t.Rect.Size.Y) }, html, box);
        return (laid.Height, laid.Pitch);
    }

    double LabelWidth(BoxElement e) => TextWidth(Named(pics.Get(e.Symbol), Text), win.Box.Labels[e.Index]);

    public override void TextChanged()
    {
        base.TextChanged();
        foreach (var f in fields) f.Again();
        win.Remeasure();
    }

    // ---- the layers

    protected override void Make()
    {
        ground = NewLayer();
        MakeStage();
        for (int i = 0; i < Slots; i++) slots[i] = NewLayer();
        MakeGlow();
        view = NewLayer();
        content = NewLayer(inside: view);
        texts = NewLayer();
        int lines = win.Fields.Count;
        (entries, typed, fields) = (new Part[lines], new DrawLayer[lines], new NativeFieldView[lines]);
        (lights, fronts) = (new DrawLayer[lines], new DrawLayer[lines]);
        for (int i = 0; i < lines; i++)
        {
            entries[i] = NewPart(Number, i, DrawEntry);
            lights[i] = NewLayer();
            fronts[i] = NewLayer();
            typed[i] = NewLayer();
            RenderingServer.CanvasItemSetVisible(typed[i].Id, false);
            fields[i] = NewField(typed[i], win.Fields[i]);
        }
        choices = NewLayer();
        for (int i = 0; i < 2; i++) checks[i] = NewPart(CheckSymbols[0], i, DrawCheck);
        for (int i = 0; i < steps.Length; i++) steps[i] = NewPart(StepButton, i, DrawStep);
        for (int i = 0; i < 2; i++) pages[i] = NewPart(PageButton, i, DrawPage);
        retract = NewPart(RetractButton, 0, DrawRetract);
        for (int i = 0; i < 3; i++) buttons[i] = NewPart("export_btn_type_a", i, DrawButton);
        track = NewLayer();
        up = NewPart(Up, 0, DrawBar);
        down = NewPart(Down, 1, DrawBar);
        thumb = NewPart(Thumb, 2, DrawBar);
        drop = NewPart(DropDown, 0, DrawDrop);
        list = NewLayer();
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        // the movement of a pressed button may last longer than its box: with no box, no part is drawn again
        if (win.Box == null || win.Layout == null) { HideParts(); ShowEntries(0, false); return; }
        if (d == BoxDirty.All) { win.Remeasure(); d |= win.TakeDirty(); }     // the texts at the size they are drawn with now
        if (win.Laid == null) return;
        bool all = (d & BoxDirty.Box) != 0;
        if (shown != win.Box) { shown = win.Box; HideParts(); StartStage(); all = true; }
        if (all) { DrawGround(); DrawTexts(); DrawMessage(); PlaceEntries(); }
        if (all || (d & BoxDirty.Hover) != 0) { ShowParts(all); LightUp(); if (win.Layout.Staged) TurnFigure(all); }
        if (all || (d & (BoxDirty.Scroll | BoxDirty.Hover)) != 0) DrawScroll(all);
    }

    void HideParts()
    {
        foreach (var p in checks) Hide(p);
        foreach (var p in steps) Hide(p);
        foreach (var p in pages) Hide(p);
        foreach (var p in buttons) Hide(p);
        foreach (var p in radios) Hide(p);
        foreach (var p in rows) Hide(p);
        for (int i = 0; i < entries.Length; i++) HideEntry(i);
        Hide(retract); Hide(drop); Hide(up); Hide(down); Hide(thumb);
    }

    // ---- the box

    void DrawGround()
    {
        ground.Clear();
        var laid = win.Laid;
        string symbol = win.Layout.Symbol;
        if (win.Layout.Staged) DrawStage();
        else if (win.Layout.Painted) DrawPicture(ground, OwnOf(pics, Painted), Vector2.Zero);
        else DrawPicture(ground, pics.Fitted(Ground, "m_bg", 0, At(laid.Width, laid.Height)), Vector2.Zero);
        int taken = 0;
        foreach (var p in laid.Places)
        {
            var at = At(p.X, p.Y);
            var size = At(p.Width, p.Height);
            switch (p.Of.Item)
            {
                case BoxItem.Dark: DrawPicture(ground, pics.Stretch(DarkField, size.X, size.Y), at); break;
                case BoxItem.Line when p.Of.Name == null: DrawPicture(ground, OwnOf(pics, symbol), At(p.X - p.Of.X, p.Y - p.Of.Y)); break;
                case BoxItem.Line: DrawPicture(ground, pics.Fitted(symbol, p.Of.Name, 0, size), at); break;
                case BoxItem.Portrait:
                    DrawPicture(ground, OwnOf(pics, Portrait), At(p.X - p.Of.X, p.Y - p.Of.Y));
                    TakePicture(Face, shown.Profile, p.X + 2, p.Y + 1.5, 40, ref taken);
                    break;
                case BoxItem.Icon: TakePicture(Icon, shown.Icon, p.X, p.Y, p.Width, ref taken); break;
                case BoxItem.Slot: TakeItem(p.Of.Index, shown.Slot(p.Of.Index), p, ref taken); break;
                case BoxItem.Needed: TakeItem(Needed + p.Of.Index, shown.Required[p.Of.Index], p, ref taken); break;
                // the first frame is the coin: a craft is paid in mesos
                case BoxItem.Payment: DrawPicture(ground, pics.Get(Payment, 0), at); break;
            }
        }
        for (int i = 0; i < Slots; i++)
        {
            if ((taken & 1 << i) == 0) looks[i].Clear();
            DrawSlot(i);
        }
    }

    void TakePicture(int slot, string path, double x, double y, double size, ref int taken)
    {
        var look = looks[slot];
        look.Clear();
        (look.Icon, look.Empty) = (path, string.IsNullOrEmpty(path));
        TalkScenery.Place(slots[slot], x, y, 1, size / 60);
        taken |= 1 << slot;
    }

    void TakeItem(int slot, string binding, BoxPlace p, ref int taken)
    {
        DrawPicture(ground, SlotGroundOf(pics, p.Width / 60), At(p.X, p.Y));
        host.ReadItem(binding, looks[slot]);
        // what a craft makes is counted in the line below
        if (slot == 0 && shown.Type == MessageBoxContent.Craft) looks[0].Over.RemoveAll(static l => l.Symbol == "export_slot_itemcount");
        TalkScenery.Place(slots[slot], p.X, p.Y, 1, p.Width / 60);
        taken |= 1 << slot;
    }

    protected override void DrawSlot(int i) => DrawSlotLook(slots[i], i, looks[i], false);
    protected override BagSlotLook ShownLook(int i) => looks[i];

    void LightUp()
    {
        var hit = win.Hover;
        if (win.SlotOf(hit) == null || win.PlaceOf(hit) is not { } p) { GlowOn(-1, Vector2.Zero); return; }
        GlowOn(hit.Part == BoxSpot.Needed ? Needed + hit.Index : hit.Index, At(p.X, p.Y), (float)(p.Width / 60));
    }

    // ---- the texts

    /// <summary>How much lower a text stands in a field that has its lines in the middle.</summary>
    static double Lower(RichText laid, double height, bool middle)
        => middle ? Math.Max(0, (height - 4 - Math.Floor(laid.Height * 20 + 1e-4) / 20) / 2) : 0;

    /// <summary>A text in its place, its lines in the middle of it where the box has them so.</summary>
    RichText DrawBlock(DrawLayer l, PictureText t, string html, double x, double y, double width, double height, bool middle, HorizontalAlignment? align = null)
    {
        t = t with { Rect = new Rect2(0, 0, (float)width, (float)height) };
        var laid = Laid(t, html, box);
        double lower = Lower(laid, height, middle);
        DrawLaid(l, t, laid, At(x, y + lower), false, align);
        return laid;
    }

    void DrawTexts()
    {
        texts.Clear(); choices.Clear();
        foreach (var p in win.Laid.Places)
        {
            if (p.Of.Item is BoxItem.Amount)
            {
                if (fields.Length > 0) continue;        // a line of text entry
                var pic = pics.Get(Number, 0);
                DrawPicture(texts, pics.Get(Number, 0, Scaled(p.Width / 90, p.Height / 30)), At(p.X, p.Y));
                DrawText(texts, Named(pic, Text) with { Rect = new Rect2(5, 5, (float)p.Width - 10, 20) }, Localized(shown.Amount), At(p.X, p.Y));
                continue;
            }
            if (p.Of.Item is not (BoxItem.Title or BoxItem.Text or BoxItem.Price or BoxItem.Link)) continue;
            string html = MessageBoxLayout.TextOf(p.Of, shown);
            if (string.IsNullOrEmpty(html)) continue;
            var t = FieldOf(p.Of);
            if (p.Of.Item == BoxItem.Price)
            {
                t = t with { Rect = new Rect2(0, 0, (float)p.Width, (float)p.Height) };
                DrawLaid(texts, t, Laid(t, html, box), At(p.X, p.Y), true);
            }
            else DrawBlock(texts, t, html, p.X, p.Y, p.Width, p.Height, p.Of.Middle);
        }
    }

    // ---- what is typed

    /// <summary>A box waits for typing: its caret blinks; or the scene of the quit question plays.</summary>
    protected override bool Moves => asking > 0 || StagePlays;
    protected override void Move(double delta)
    {
        if (StagePlays) PlayStage(delta);
        for (int i = 0; i < asking; i++) fields[i].Frame(delta);
        if (lit < 0) return;
        int f = (int)((lightTime += delta) * Fps) % LightFrames;
        if (f == lightFrame) return;
        lightFrame = f;
        TalkScenery.Fade(lights[lit], LightAt(f));
    }

    // the light around the line that has the focus swells and fades for as long as it has it
    const int LightFrames = 80, LightFull = 19, LightFalls = 39, LightLow = 60;
    const double LightLeast = 0.301;
    int lit = -1, lightFrame;
    double lightTime;
    static double LightAt(int f) => f < LightFull ? LightLeast + (1 - LightLeast) * f / LightFull
        : f <= LightFalls ? 1 : f < LightLow ? 1 - (1 - LightLeast) * (f - LightFalls) / (LightLow - LightFalls) : LightLeast;

    /// <summary>Shows the first <paramref name="count"/> lines of text entry and hides the others.</summary>
    void ShowEntries(int count, bool all)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            if (i < count)
            {
                // the pictures have no state of their own for a press
                string state = win.Fields[i].Focused ? "focused" : win.Hover == new BoxHit(BoxSpot.Input, i) ? "over" : "default";
                if (state == "focused" && lit != i) { (lit, lightTime, lightFrame) = (i, 0, 0); TalkScenery.Fade(lights[i], LightAt(0)); }
                else if (state != "focused" && lit == i) lit = -1;
                if (all || entries[i].State != state) Show(entries[i], state);
            }
            else if (entries[i].State != null) HideEntry(i);
            if (i < count != i < asking) RenderingServer.CanvasItemSetVisible(typed[i].Id, i < count);
        }
        asking = count;
    }

    int Asked()
    {
        int n = 0;
        while (n < entries.Length && win.EntryPlace(n) != null) n++;
        return n;
    }

    void PlaceEntries()
    {
        for (int i = Asked() - 1; i >= 0; i--)
        {
            var p = win.EntryPlace(i);
            string symbol = p.Of.Symbol ?? Number;
            if (entries[i].Symbol != symbol) { HideEntry(i); entries[i].Symbol = symbol; }
            var style = StyleOf(Named(pics.Get(symbol), Text));
            fields[i].Place(style, new Rect2(At(p.X + MessageBoxWindow.FieldX, p.Y + MessageBoxWindow.FieldY), At(MessageBoxWindow.FieldWidth(p), MessageBoxWindow.FieldHeight)),
                assets.LineRatios(style.FontClass).Height * style.Size);
        }
    }

    void DrawEntry(Part p)
    {
        if (win.EntryPlace(p.Index) is not { } place) return;
        var (at, size) = (At(place.X, place.Y), Scaled(place.Width / 90, place.Height / 30));
        bool focused = p.State == "focused";
        var (light, front) = (lights[p.Index], fronts[p.Index]);
        light.Clear(); front.Clear();
        DrawPicture(p.Layer, pics.Part(p.Symbol, "ground", static (_, _) => true, focused ? 0 : p.Frame, size, to: LightDepth), at);
        // the light at its full strength is what the pointer brings
        if (focused) DrawPicture(light, pics.Part(p.Symbol, "light", static (_, _) => true, pics.State(p.Symbol, "over").End, size, from: LightDepth, to: LightDepth), at);
        DrawPicture(front, pics.Part(p.Symbol, "front", static (_, _) => true, 0, size, from: LightDepth + 1), at);
    }

    /// <summary>Where the pictures of a line of text entry have their light: over their ground, under their coin.</summary>
    const int LightDepth = 2;

    void HideEntry(int i)
    {
        Hide(entries[i]); lights[i].Clear(); fronts[i].Clear();
        if (lit == i) lit = -1;
    }

    static string Localized(int amount) => amount.ToString(System.Globalization.CultureInfo.InvariantCulture);

    void DrawMessage()
    {
        content.Clear();
        bool cut = win.HasScroll;
        if (win.Laid.Message is not { } p) { RenderingServer.CanvasItemSetClip(view.Id, false); return; }
        RenderingServer.CanvasItemSetCustomRect(view.Id, cut, new Rect2(At(p.X, p.Y), At(p.Width, p.Height)));
        RenderingServer.CanvasItemSetClip(view.Id, cut);
        string html = MessageBoxLayout.TextOf(p.Of, shown);
        if (string.IsNullOrEmpty(html)) return;
        HorizontalAlignment? align = shown.Align switch
        {
            "left" or "justify" => HorizontalAlignment.Left, "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => null,
        };
        double height = cut ? Math.Max(p.Height, p.Content + 4) : p.Height;
        var t = FieldOf(p.Of);
        var laid = DrawBlock(content, t, html, 0, 0, p.Width, height, p.Of.Middle, align);
        CrossOut(t with { Rect = new Rect2(0, 0, (float)p.Width, (float)height) }, laid, p.Of.Middle, align);
    }

    // the bar the original lays over an old price in the text (UIMessageBox_movie_strike): flat, over the middle of the figures
    static readonly Color StrikeColor = Color.Color8(0x70, 0x70, 0x70);
    const float StrikeThick = 2, StrikeUp = 0.36f;

    /// <summary>Crosses out the first place in the message that reads as the box's old price, on every line it stands on.</summary>
    void CrossOut(PictureText t, RichText laid, bool middle, HorizontalAlignment? align)
    {
        if (string.IsNullOrEmpty(shown.Strike)) return;
        int first = laid.Text.IndexOf(shown.Strike, StringComparison.Ordinal);
        if (first < 0) return;
        float lower = (float)Lower(laid, t.Rect.Size.Y, middle);
        var style = StyleOf(t);
        for (int i = 0; i < laid.Count; i++)
            if (SpanOf(t, laid, i, first, first + shown.Strike.Length, align, lower) is { } s)
                RenderingServer.CanvasItemAddRect(content.Id, new Rect2(s.X, s.Z - style.Size * StrikeUp - StrikeThick / 2, s.Y - s.X, StrikeThick), StrikeColor);
    }

    // ---- the message's bar

    void DrawScroll(bool all)
    {
        if (win.Laid.Message is { } m) TalkScenery.Place(content, m.X, m.Y - win.Offset);
        if (all) track.Clear();
        if (win.Laid.Scroll is not { } bar)
        {
            foreach (var p in new[] { up, down, thumb }) if (p.State != null) Hide(p);
            return;
        }
        if (all)
        {
            double by = win.Layout.BarBy, arrow = MessageBoxLayout.ScrollArrow * by, height = Math.Max(1, bar.Height - 2 * arrow);
            DrawPicture(track, pics.Fitted(Bar, "track", 0, At(bar.Width, height)), At(bar.X, bar.Y + arrow));
            if (win.Layout.Symbol is BarLine or "msgbox_maintenance") DrawPicture(track, pics.Fitted(BarLine, "m_scrollLine", 0, At(2, bar.Height + 3)), At(bar.X - (by > 1 ? 9 : 3), bar.Y - 1));
        }
        ShowPart(up, new BoxHit(BoxSpot.ScrollUp), false, all);
        ShowPart(down, new BoxHit(BoxSpot.ScrollDown), false, all);
        if (win.Scroll.ThumbHeight > 0) ShowPart(thumb, new BoxHit(BoxSpot.ScrollThumb), false, true);
        else if (thumb.State != null) Hide(thumb);
    }

    void DrawBar(Part p)
    {
        if (win.Laid.Scroll is not { } bar) return;
        double by = win.Layout.BarBy, y = p == up ? bar.Y : p == down ? bar.Y + bar.Height - MessageBoxLayout.ScrollArrow * by : win.Scroll.ThumbY;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(by, p == thumb ? win.Scroll.ThumbHeight / 25 : by)), At(bar.X, y));
    }

    // ---- what can be pressed

    string StateOf(BoxHit hit, bool on)
    {
        if (!win.Enabled(hit)) return on ? "selected_disabled" : "disabled";
        if (win.Hover != hit) return on ? "selected_up" : "up";
        return win.Pressed == hit ? on ? "selected_down" : "down" : on ? "selected_over" : "over";
    }

    void ShowPart(Part p, BoxHit hit, bool on, bool all)
    {
        string state = StateOf(hit, on);
        if (all || p.State != state) Show(p, state);
    }

    /// <summary>Shows a part where the box has a place for it, and nothing where it has none.</summary>
    void ShowAt(Part p, BoxItem item, BoxHit hit, bool on, bool all)
    {
        if (win.Laid.Find(item, p.Index) is not { } place) { if (p.State != null) Hide(p); return; }
        if (place.Of.Symbol is { } symbol && symbol != p.Symbol) { Hide(p); p.Symbol = symbol; }
        ShowPart(p, hit, on, all);
    }

    void ShowParts(bool all)
    {
        if (all) for (int i = 0; i < 3; i++) captions[i] = CaptionOf(i);
        ShowEntries(Asked(), all);
        for (int i = 0; i < 2; i++) ShowAt(checks[i], BoxItem.Check, new BoxHit(BoxSpot.Check, i), shown.Checks[i]?.On == true, all);
        for (int i = 0; i < steps.Length; i++) ShowAt(steps[i], BoxItem.Step, new BoxHit(BoxSpot.Step, i), false, all);
        for (int i = 0; i < 2; i++) ShowAt(pages[i], BoxItem.Page, new BoxHit(BoxSpot.Page, i), false, all);
        for (int i = 0; i < 3; i++) ShowAt(buttons[i], BoxItem.Button, new BoxHit(BoxSpot.Button, i), false, all);
        ShowAt(retract, BoxItem.Retract, new BoxHit(BoxSpot.Retract), false, all);
        ShowAt(drop, BoxItem.DropDown, new BoxHit(BoxSpot.List), false, all);

        bool packages = shown.Type == MessageBoxContent.Packages;
        int count = packages ? shown.Rows.Count : 0;
        while (radios.Count < count) radios.Add(NewPart(RadioButton, radios.Count, DrawRadio, NewLayer(inside: choices)));
        foreach (var p in radios) ShowAt(p, BoxItem.Radio, new BoxHit(BoxSpot.Radio, p.Index), p.Index == shown.Chosen, all);

        count = win.ListOpen ? shown.Rows.Count : 0;
        while (rows.Count < count) rows.Add(NewPart(ListRow, rows.Count, DrawListRow, NewLayer(inside: list)));
        if (all)
        {
            list.Clear();
            if (count > 0)
            {
                var (x, y, width) = win.RowPlace(0);
                DrawPicture(list, pics.Stretch(ListGround, (float)width + 2, (float)(count * win.RowHeight) + 2), At(x - 1, y - 1));
            }
        }
        foreach (var p in rows)
            if (p.Index < count) ShowPart(p, new BoxHit(BoxSpot.Row, p.Index), p.Index == shown.Chosen, all);
            else if (p.State != null) Hide(p);
    }

    /// <summary>A button's picture as large as its place, and the field of its caption with what the place is wider.</summary>
    PictureText DrawSized(Part p, BoxPlace place)
    {
        var size = Natural[p.Symbol];
        var by = Scaled(place.Width / size.X, place.Height / size.Y);
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, by), At(place.X, place.Y));
        var t = Named(pics.Get(p.Symbol, p.Frame), Text);
        var more = At(place.Width - size.X, place.Height - size.Y);
        return t with { Rect = new Rect2(t.Rect.Position + new Vector2(0, more.Y / 2), t.Rect.Size + new Vector2(more.X, 0)) };
    }

    void DrawButton(Part p)
    {
        if (win.Laid.Find(BoxItem.Button, p.Index) is not { } place) return;
        DrawText(p.Layer, DrawSized(p, place), captions[p.Index], At(place.X, place.Y));
    }

    /// <summary>A button's label with the key that answers it, as long as both have room.</summary>
    string CaptionOf(int at)
    {
        if (!shown.HasButton(at) || win.Laid.Find(BoxItem.Button, at) is not { } place) return "";
        string label = shown.Labels[at], hint = shown.Hint(at);
        if (hint.Length == 0) return label;
        var t = Named(pics.Get(place.Of.Symbol), Text);
        double room = t.Rect.Size.X + place.Width - Natural[place.Of.Symbol].X - 4;
        if (TextWidth(t, label + hint) <= room) return label + hint;
        const string enter = " [Enter]";
        return hint.Length > enter.Length && hint.StartsWith(enter, StringComparison.Ordinal) && TextWidth(t, label + enter) <= room ? label + enter : label;
    }

    void DrawStep(Part p)
    {
        if (win.Laid.Find(BoxItem.Step, p.Index) is not { } place) return;
        DrawText(p.Layer, DrawSized(p, place), shown.StepLabel(p.Index), At(place.X, place.Y));
    }

    void DrawPage(Part p)
    {
        if (win.Laid.Find(BoxItem.Page, p.Index) is not { } place) return;
        DrawText(p.Layer, DrawSized(p, place), shown.PageLabel(p.Index), At(place.X, place.Y));
    }

    void DrawRetract(Part p)
    {
        if (win.Laid.Find(BoxItem.Retract) is not { } place) return;
        DrawText(p.Layer, DrawSized(p, place), shown.RetractLabel, At(place.X, place.Y));
    }

    void DrawCheck(Part p)
    {
        if (win.Laid.Find(BoxItem.Check, p.Index) is not { } place) return;
        if (p.Symbol == MessageBoxLayout.AgreementCheck) DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(place.X + 3.3, place.Y + 1));
        else DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(place.Of.Width / 120, 1)), At(place.X, place.Y + MessageBoxLayout.CheckY));
        DrawLabel(p, place);
    }

    void DrawRadio(Part p)
    {
        if (win.Laid.Find(BoxItem.Radio, p.Index) is not { } place) return;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(place.Of.Width / 116, 1)), At(place.X, place.Y));
        DrawLabel(p, place);
    }

    void DrawLabel(Part p, BoxPlace place)
    {
        var (x, y) = MessageBoxLayout.LabelOf(place.Of);
        DrawBlock(p.Layer, FieldOf(place.Of, p.Frame), MessageBoxLayout.TextOf(place.Of, shown), place.X + x, place.Y + y, place.Width - x, place.Height - y, false);
    }

    void DrawDrop(Part p)
    {
        if (win.Laid.Find(BoxItem.DropDown) is not { } place) return;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(place.Width / 90, place.Height / 30)), At(place.X, place.Y));
        if ((uint)shown.Chosen >= shown.Rows.Count) return;
        DrawText(p.Layer, Named(pics.Get(p.Symbol, p.Frame), Text) with { Rect = new Rect2(5, 5, (float)place.Width - 34, 21) }, shown.Rows[shown.Chosen].Label, At(place.X, place.Y));
    }

    void DrawListRow(Part p)
    {
        if (p.Index >= shown.Rows.Count) return;
        var (x, y, width) = win.RowPlace(p.Index);
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(width / 171, win.RowHeight / 26)), At(x, y));
        y += (win.RowHeight - 26) / 2;
        var t = Named(pics.Get(p.Symbol, p.Frame), Text);
        DrawText(p.Layer, t with { Rect = new Rect2(t.Rect.Position, At(width - 1, t.Rect.Size.Y)) }, shown.Rows[p.Index].Label, At(x, y));
    }

    // ---- the sheet under a box, which takes all presses

    protected override Node2D OwnContentOf(AsDisplayObject o)
    {
        if (!ReferenceEquals(o, host.Sheet)) return null;
        sheet = new SheetNode();        // asked for before the window has made its layers
        Darken();
        return sheet;
    }
    public override bool ForMouseOnly(AsDisplayObject o) => !ReferenceEquals(o, host.Sheet) && base.ForMouseOnly(o);

    /// <summary>The dark picture on the sheet, hidden until a box wants it.</summary>
    public sealed partial class SheetNode : Node2D
    {
        NativePicture picture;
        public Rect2 Bounds => picture?.Bounds ?? default;
        public SheetNode() => Visible = false;
        public void Show(NativePicture p)
        {
            Visible = p != null;
            if (p == null || p == picture) return;
            picture = p;
            QueueRedraw();
        }
        public override void _Draw() => picture?.Draw(GetCanvasItem(), Vector2.Zero);
    }
}
