using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The guild window drawn natively: the picture of <see cref="GuildWindow"/> (<see cref="NativeWindowCanvas"/>). The window says which
/// parts there are and where; every part and every row has a layer of its own, which is drawn again only when it shows something else.
/// </summary>
public sealed partial class GuildCanvas : NativeWindowCanvas
{
    public const string Movie = "uiguilddialog";
    const string Dialog = "guild_dialog", Title = "export_label_title", TextField = "textField";
    const string TextBox = "export_input_textarea", SliderThumb = "export_btn_spread", MenuGround = "export_scrollinglist_black";
    static readonly StringName NodeName = "GuildCanvas";

    /// <summary>A scroll bar's four parts.</summary>
    sealed record BarSet(string Symbol, float Wide)
    {
        public readonly string Up = Symbol + "/upArrow", Down = Symbol + "/downArrow", Track = Symbol + "/track", Thumb = Symbol + "/thumb";
    }
    static readonly BarSet PageBar = new("guild_member_scroll_bar", 22), HistoryBar = new("guild_qd_scroll_info", 22), SmallBar = new("export_scroll", 24);
    static readonly BarSet[] BarSets = { PageBar, HistoryBar, SmallBar };

    readonly GuildWindow win;
    DrawLayer back, light, lightSweep, title, band, page, photo, over, view, rowsBox, moved, listBox, pageBox, popup, popupSlot, popupBox, menu, menuBox;
    Pool frameParts, pageParts, listParts, popupParts, menuParts;
    (GuildPage Page, int Inner) drawnPage;

    public GuildCanvas(GuildWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
        win.TextHeight = (p, text) => BlockOf(LongField(p), p == GuildPage.Storage ? text : Escape(text)).Height + 4;
        win.NameWidth = (p, name) => p == GuildPage.Event ? WidthOf(Field(Headline, "m_eventName"), name, EventNameRoom) : WidthOf(Field(MemberRow, "m_name"), name, NameRoom);
        SetTextPercent = host.Fields.SetPercent;
    }
    readonly Action<int> SetTextPercent;

    /// <summary>A text of the game with its values.</summary>
    string Said(string key, params object[] values) => ClientFormat.Format(assets.Str(key), values);

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    /// <summary>A player's text where markup is read.</summary>
    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;");

    // ---- the pictures

    static readonly Func<string, string, bool> Unnamed_ = static (n, c) => n is null or TextField or "m_msg" && c != Efc;
    /// <summary>A symbol's own layers and labels, without what the window draws itself. <paramref name="within"/>: those of this child, at its place.</summary>
    static NativePicture Own(NativePictures p, string symbol, int frame = 0, string within = null) =>
        p.Part(symbol, within == null ? "own" : "own " + within, Unnamed_, frame, Transform2D.Identity, within);

    /// <summary>How wide a stretched button is in the file; the others are drawn as they are.</summary>
    static float NaturalWidth(string symbol) => symbol switch
    {
        GuildWindow.Button or GuildWindow.CancelJoin or GuildWindow.GradeButton or GuildWindow.ShowRank or GuildWindow.SmallButton => 70,
        GuildWindow.RankButton => 50,
        GuildWindow.InnerFace => 80,
        GuildWindow.BlackBox or GuildWindow.WhiteBox => 120,
        GuildWindow.Drop => 90,
        GuildWindow.MenuFace => 171,
        GuildWindow.InputFace or GuildWindow.CountFace => 90,
        _ => 0,
    };

    static NativePicture Face(NativePictures p, string symbol, int frame, double width, double height) =>
        symbol is GuildWindow.InputFace or GuildWindow.CountFace ? p.Stretch(symbol, (float)width, (float)height, "", null, frame)
        : NaturalWidth(symbol) is var natural && natural > 0 && natural != (float)width ? p.Get(symbol, frame, Scaled(width / natural, 1)) : p.Get(symbol, frame);

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    readonly Dictionary<(string, string), PictureText> fields = new();
    /// <summary>A named text field of a symbol, in the symbol's place.</summary>
    PictureText Field(string symbol, string child)
    {
        if (fields.TryGetValue((symbol, child), out var t)) return t;
        var pic = Only(pics, symbol, child);
        return fields[(symbol, child)] = pic.Texts.Count > 0 ? pic.Texts[0] : Named(pic, child);
    }

    const float MostText = 1.5f;
    /// <summary>The field around the middle of its one line, high enough for the largest text size: the line stands where the original's
    /// does and grows both ways.</summary>
    PictureText Line(PictureText t)
    {
        float line = assets.LineRatios(t.Style.FontClass).Height * t.Style.Size * t.Scale.Y, middle = t.Rect.Position.Y + 2 + line / 2;
        float height = Math.Max(line * MostText + 8, t.Rect.Size.Y);
        return t with { Rect = new Rect2(t.Rect.Position.X, middle - height / 2, t.Rect.Size.X, height) };
    }
    static PictureText Wide(PictureText t, double x, double width) => t with { Rect = new Rect2(At(x, t.Rect.Position.Y), At(width, t.Rect.Size.Y)) };

    /// <summary>One line in its field, smaller when it is wider than <paramref name="room"/> (0: than the field).</summary>
    void One(DrawLayer l, PictureText t, string s, Vector2 at, double room = 0, Color? color = null)
    {
        if (string.IsNullOrEmpty(s)) return;
        t = Line(t);
        float most = t.Rect.Size.X - 4;
        DrawTextWithin(l, t, s, at, room > 0 ? Math.Min(most, (float)room) : most, color, middle: true);
    }
    void One(DrawLayer l, string symbol, string child, string s, Vector2 at, double room = 0, Color? color = null) => One(l, Field(symbol, child), s, at, room, color);

    /// <summary>How wide <see cref="One"/> draws a text.</summary>
    double WidthOf(PictureText t, string s, double room = 0) => Math.Min(TextWidth(Line(t), s), room > 0 ? room : t.Rect.Size.X - 4);

    /// <summary>A text of more lines in its field, smaller until all of it fits.</summary>
    void Lines(DrawLayer l, PictureText t, string html, Vector2 at, bool middle = false) => DrawRich(l, t with { Style = t.Style.Wrapped() }, html, at, null, middle, shrinks: true, freely: true);

    // ---- the parts

    static bool Same(in GuildPart a, in GuildPart b) => a.Hit == b.Hit && a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height && a.Symbol == b.Symbol && a.Label == b.Label;

    /// <summary>The parts of one area, in the window's order.</summary>
    sealed class Pool(GuildCanvas canvas, DrawLayer inside)
    {
        readonly List<Part> parts = new();
        readonly List<GuildPart> shown = new();
        int count;
        public GuildPart this[int i] => shown[i];
        public void Begin() => count = 0;

        public void Show(in GuildPart g, string symbol, bool again)
        {
            int i = count++;
            if (i == parts.Count) { shown.Add(default); parts.Add(canvas.NewPart(symbol, i, p => canvas.DrawPart(p, shown[p.Index]), canvas.NewLayer(inside))); }
            var p = parts[i];
            string state = canvas.StateOf(g);
            if (p.State != null && Same(shown[i], g))
            {
                shown[i] = g;
                if (!again && p.State == state) return;
            }
            else (shown[i], p.Symbol, p.State) = (g, symbol, null);
            canvas.Show(p, state);
        }

        public void End() { for (int i = count; i < parts.Count; i++) if (parts[i].State != null) Hide(parts[i]); }
    }

    BarSet BarOf(in GuildPart g) => g.Area != GuildArea.Page ? SmallBar : win.Page == GuildPage.History ? HistoryBar : PageBar;

    /// <summary>What a part is drawn with, null for one that is drawn with its page.</summary>
    string SymbolOf(in GuildPart g) => g.Symbol ?? g.Hit.Part switch
    {
        GuildSpot.ScrollUp or GuildSpot.PopupUp or GuildSpot.MenuUp => BarOf(g).Up,
        GuildSpot.ScrollDown or GuildSpot.PopupDown or GuildSpot.MenuDown => BarOf(g).Down,
        GuildSpot.ScrollThumb or GuildSpot.PopupThumb or GuildSpot.MenuThumb => BarOf(g).Thumb,
        // the small bar has no ground
        GuildSpot.ScrollTrack => BarOf(g).Track,
        GuildSpot.Slider => SliderThumb,
        GuildSpot.Field => TextBox,
        _ => null,
    };

    static bool IsThumb(GuildSpot s) => s is GuildSpot.ScrollThumb or GuildSpot.PopupThumb or GuildSpot.MenuThumb or GuildSpot.Slider;

    string StateOf(in GuildPart g)
    {
        bool over = win.Hover == g.Hit;
        // a thumb stays down while it is dragged away from
        bool down = win.Pressed == g.Hit && (over || IsThumb(g.Hit.Part));
        if (g.Hit.Part == GuildSpot.Field) return (int)win.Focus == g.Hit.Index ? "focused" : over ? "over" : "default";
        if (!g.Enabled) return g.Selected ? "selected_disabled" : "disabled";
        return g.Selected ? down ? "selected_down" : over ? "selected_over" : "selected_up" : down ? "down" : over ? "over" : "up";
    }

    void DrawParts(GuildDirty d)
    {
        frameParts.Begin(); pageParts.Begin(); listParts.Begin(); popupParts.Begin(); menuParts.Begin();
        bool look = (d & ~(GuildDirty.Look | GuildDirty.Time)) != 0;
        foreach (var g in win.Parts)
        {
            if (SymbolOf(g) is not { } symbol) continue;
            var pool = g.Area switch { GuildArea.Frame => frameParts, GuildArea.Page => pageParts, GuildArea.List => listParts, GuildArea.Popup => popupParts, _ => menuParts };
            // the slider's own place is not in its part
            pool.Show(g, symbol, look && (d == GuildDirty.All || g.Hit.Part == GuildSpot.Slider));
        }
        frameParts.End(); pageParts.End(); listParts.End(); popupParts.End(); menuParts.End();
    }

    void DrawPart(Part p, in GuildPart g)
    {
        var at = At(g.X, g.Y);
        switch (g.Hit.Part)
        {
            case GuildSpot.ScrollTrack:
                DrawPicture(p.Layer, pics.Get(p.Symbol, 0, Scaled(1, g.Height / GuildWindow.Arrow)), at);
                return;
            case GuildSpot.ScrollThumb or GuildSpot.PopupThumb or GuildSpot.MenuThumb:
                DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(1, g.Height / pics.Get(p.Symbol).Bounds.Size.Y)), at);
                return;
            case GuildSpot.Slider: DrawSlider(p); return;
            case GuildSpot.Field when g.Symbol == null:
                DrawPicture(p.Layer, pics.Stretch(TextBox, (float)g.Width + LetterBar, (float)g.Height, frame: p.Frame), at);
                return;
        }
        DrawPicture(p.Layer, Face(pics, p.Symbol, p.Frame, g.Width, g.Height), at);
        if (string.IsNullOrEmpty(g.Label)) return;
        var t = Named(pics.Get(p.Symbol, p.Frame), TextField);
        float natural = NaturalWidth(p.Symbol), width = (float)g.Width;
        t = p.Symbol switch
        {
            GuildWindow.Drop => t with { Rect = new Rect2(5, 5, width - 34, 21) },
            _ when natural > 0 => Wide(t, t.Rect.Position.X, t.Rect.Size.X + width - natural),
            _ => t,
        };
        One(p.Layer, t, g.Plain ? g.Label : assets.Str(g.Label), at);
    }

    /// <summary>The letter's box goes on under its scroll bar.</summary>
    const float LetterBar = 32;
    static readonly Color SliderFill = Color.Color8(0xFF, 0xBC, 0x0B), SliderGround = Color.Color8(0x2F, 0x2F, 0x2F), SliderEdge = Color.Color8(0x69, 0x69, 0x69);

    /// <summary>A bar with its corners cut. The file has the slider's as outlines, stretched from ten points.</summary>
    static void Bar(DrawLayer l, Vector2 at, double width, double height, Color color)
    {
        if (width < 3) return;
        RenderingServer.CanvasItemAddRect(l.Id, new Rect2(at + At(1, 0), At(width - 2, 1)), color);
        RenderingServer.CanvasItemAddRect(l.Id, new Rect2(at + At(0, 1), At(width, height - 2)), color);
        RenderingServer.CanvasItemAddRect(l.Id, new Rect2(at + At(1, height - 1), At(width - 2, 1)), color);
    }

    void DrawSlider(Part p)
    {
        var box = win.PopupBox;
        var corner = At(box.X, box.Y);
        Bar(p.Layer, corner + At(38, 130), 285, 8, SliderEdge);
        Bar(p.Layer, corner + At(39, 131), 283, 6, SliderGround);
        double x = GuildWindow.SliderX + GuildWindow.SliderWidth * (win.DonateMax > 1 ? (win.DonateCount - 1.0) / (win.DonateMax - 1) : 1);
        Bar(p.Layer, corner + At(39, 131), x - 39, 6, SliderFill);
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), corner + At(x - 18, 124));
    }

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        light = NewLayer();
        lightSweep = NewLayer(true);
        title = NewLayer();
        frameParts = new Pool(this, NewLayer());
        band = NewLayer();
        if (ColorMap.Shared(Darkens, 2) is { } darkens) RenderingServer.CanvasItemSetMaterial(band.Id, darkens.GetRid());
        page = NewLayer();
        photo = NewLayer();
        over = NewLayer();
        pageBox = NewLayer();
        view = NewLayer();
        rowsBox = NewLayer(false, view);
        moved = NewLayer(false, view);
        listBox = NewLayer(false, view);
        MakeSlots(view);
        pageParts = new Pool(this, pageBox);
        listParts = new Pool(this, listBox);
        popup = NewLayer();
        popupSlot = NewLayer();
        popupBox = NewLayer();
        popupParts = new Pool(this, popupBox);
        menu = NewLayer();
        menuBox = NewLayer();
        menuParts = new Pool(this, menuBox);
    }

    protected override void Fill()
    {
        SetTextPercent(TextPercent);
        var d = win.TakeDirty();
        if (!Filled) { d = GuildDirty.All; DrawTitleLight(light, lightSweep); }
        if ((d & (GuildDirty.Page | GuildDirty.List)) != 0) waiting.Clear();
        if (d == GuildDirty.All) DrawTitle();
        if ((d & GuildDirty.Frame) != 0) DrawFrame();
        if ((d & GuildDirty.Page) != 0) DrawPage();
        if ((d & (GuildDirty.Page | GuildDirty.List)) != 0) DrawList((d & GuildDirty.Page) != 0);
        else if ((d & GuildDirty.Look) != 0) LookAtRows();
        if ((d & GuildDirty.Time) != 0) DrawTimes();
        if ((d & GuildDirty.Popup) != 0) { DrawPopup(); DrawMenu(); }
        DrawParts(d);
        LightSlot();
    }

    // ---- the frame

    /// <summary>The castle stands in front of the light on the title bar, the rest of the frame behind it.</summary>
    static NativePicture Frame(NativePictures p) => p.Part(Dialog, "frame", Unnamed_, 0, Transform2D.Identity, to: LightDepth);
    static NativePicture Castle(NativePictures p) => p.Part(Dialog, "castle", Unnamed_, 0, Transform2D.Identity, from: LightDepth + 1);
    const int LightDepth = 37;

    void DrawTitle()
    {
        title.Clear();
        DrawPicture(title, Castle(pics), Vector2.Zero);
        One(title, Title, TextField, assets.Str("$s_guild_header_name"), pics.PlaceOf(Dialog, "m_guild_header") ?? At(78, 19));
    }

    void DrawFrame()
    {
        back.Clear();
        DrawPicture(back, Frame(pics), Vector2.Zero);
        if (win.AttendOpen) DrawPicture(back, Only(pics, Dialog, "m_attendBG"), Vector2.Zero);
    }

    // ---- pictures that come from the players

    readonly List<string> waiting = new();
    double waited;
    const double LateStep = 0.5;

    /// <summary>An image drawn at a size; one that is still on its way is drawn when it has come.</summary>
    void DrawImage(DrawLayer l, string path, Vector2 at, double width, double height)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (image(path) is not { } tex)
        {
            if (IsDownload(path) && !waiting.Contains(path)) { waiting.Add(path); Wake(); }
            return;
        }
        l.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(at, At(width, height)), tex.GetRid());
    }

    protected override bool Moves => waiting.Count > 0;

    protected override void Move(double delta)
    {
        if (waiting.Count == 0 || (waited += delta) < LateStep) return;
        waited = 0;
        foreach (var path in waiting)
            if (image(path) != null) { win.MarkAll(); return; }
    }

    // ---- the small windows

    static string SymbolOf(GuildPopup popup) => popup switch
    {
        GuildPopup.Grades => "pop_guild_edit_authority", GuildPopup.MemberGrade => "popup_guild_member_grade", GuildPopup.Donate => "popup_guild_donate",
        GuildPopup.Propensity => "popup_guild_propensity_edit", GuildPopup.Mail => "guild_popup_letter", _ => "popup_guild_storage_gift",
    };

    void DrawPopup()
    {
        popup.Clear();
        popupSlot.Clear();
        if (win.Popup == GuildPopup.None) { looks[GiftSlot].Read(null); return; }
        string symbol = SymbolOf(win.Popup);
        var at = At(win.PopupBox.X, win.PopupBox.Y);
        var own = Own(pics, symbol);
        DrawPicture(popup, own, at);
        foreach (var t in own.Texts) One(popup, t, assets.Str(t.Initial), at, RoomOf(win.Popup, t));
        switch (win.Popup)
        {
            case GuildPopup.MemberGrade when win.Chosen is { } m:
                DrawImage(popup, m.Photo, at + At(79, 30), PhotoSize, PhotoSize);
                One(popup, symbol, "m_charName", m.Name, at);
                One(popup, symbol, "m_charDetail", m.Info, at);
                break;
            case GuildPopup.Donate: Lines(popup, Field(symbol, "m_text"), win.DonateText, at); break;
            case GuildPopup.Mail:
                One(popup, symbol, "m_letterLength", Said("$s_guild_mail_content_desc", win.Mail.Body.Length, GuildFields.BodyMax), at);
                break;
            case GuildPopup.Gift:
                Lines(popup, Field(symbol, "m_itemNameText"), Escape(win.Slot is { } slot && win.StorageItem(slot) is { } item ? item.Name : ""), at, middle: true);
                RenderingServer.CanvasItemSetTransform(popupSlot.Id, new Transform2D(0, at + At(149, 35)));
                DrawPicture(popup, Only(pics, "export_slot", "m_defaultSlotBg"), at + At(149, 35));
                if (win.Slot != null) win.ReadSlot(win.Slot, looks[GiftSlot], count: false); else looks[GiftSlot].Read(null);
                DrawSlot(GiftSlot);
                break;
        }
    }

    /// <summary>A label ends before what it names.</summary>
    static double RoomOf(GuildPopup popup, PictureText t) => popup == GuildPopup.Mail && t.Name == null ? GuildWindow.LetterX - t.Rect.Position.X - 4 : 0;

    void DrawMenu()
    {
        menu.Clear();
        if (win.Menu == GuildMenu.None) return;
        var (x, y, w, h) = win.MenuBox;
        DrawPicture(menu, pics.Stretch(MenuGround, (float)w, (float)h), At(x, y));
    }
}
