using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The mailbox drawn natively: the picture of <see cref="MailWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>). A letter's
/// text is drawn once and then moved as a whole under its edges, so scrolling it draws nothing again.
/// </summary>
public sealed partial class MailCanvas : NativeWindowCanvas
{
    public const string Movie = "uimaillistdialog";
    const string Dialog = "mail_dialog_body", Tab = "maillist_btn_tab", Badge = "no_letter", Row = "maillist_renderer_mail", CheckBox = "export_checkbox";
    const string RowSender = Row + "/m_sender", RowTitle = Row + "/m_content", RowLeft = Row + "/m_date", Gift = RowTitle + "/m_attachment";
    const string EmptyPage = "malilist_page_empty", PlainPage = "maillist_page", OnePage = "maillist_page_attached1", TwoPage = "maillist_page_attached2",
        OfferPage = "maillist_page_ad", OfferItemPage = "maillist_page_ad_attached", WeddingPage = "maillist_page_wedding_invitation", Card = WeddingPage + "/m_card";
    const string PageButton = "maillist_button_info", GrayButton = "maillist_btn_delete", PriceButton = "maillist_btn_price", OfferNote = "maillist_label_ad";
    const string Write = "maillist_button_send", WriteIcon = "maillist_icon_send", Bar = "export_scroll_wood", Track = "track", BarUp = Bar + "/upArrow", BarDown = Bar + "/downArrow", BarThumb = Bar + "/thumb";
    const string MesoIcon = "export_icon_meso", MeratIcon = "export_icon_merat", MeratRedIcon = "export_icon_redmerat";
    const string SlotSymbol = "export_slot", SlotGround = "m_defaultSlotBg";
    const string TextField = "textField", PriceField = "m_salePrice", OldPriceField = "m_originalPrice";
    /// <summary>The page's symbol goes on under the letter; its own buttons begin here.</summary>
    const int OfferBand = 5, FrontFrom = 47, BackTo = 46;
    static readonly StringName NodeName = "MailCanvas";

    static (string Symbol, string Label) FaceOf(MailSpot button) => button switch
    {
        MailSpot.Close => ("export_btn_exit", null),
        MailSpot.Write => (Write, "$s_mail_new"),
        MailSpot.ReadMarked => ("export_btn_type_a", "$s_mail_read"),
        MailSpot.TakeMarked => ("export_btn_type_a", "$s_mail_receive"),
        MailSpot.DeleteMarked => ("export_btn_type_a", "$s_mail_delete"),
        MailSpot.PageBack => ("export_btn_page_prev", null),
        MailSpot.PageOn => ("export_btn_page_next", null),
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };
    static string PageOf(MailPage page) => page switch
    {
        MailPage.Empty => EmptyPage, MailPage.OneAmount => OnePage, MailPage.TwoAmounts => TwoPage, MailPage.Offer => OfferPage,
        MailPage.OfferItems => OfferItemPage, MailPage.Wedding => WeddingPage, _ => PlainPage,
    };
    static (string Label, string Icon) MoneyOf(MailMoney kind) => kind switch
    {
        MailMoney.Meso => ("maillist_label_meso", MesoIcon),
        MailMoney.Merat => ("maillist_label_merrot", MeratIcon),
        MailMoney.MeratRed => ("maillist_label_merrot_red", MeratRedIcon),
        _ => ("maillist_label_token", null),
    };

    readonly MailWindow win;
    readonly Part[] buttons = new Part[MailSpot.PageOn - MailSpot.Close + 1], tabs = new Part[MailWindowState.Tabs];
    readonly Part[] rows = new Part[MailWindowState.PageRows], marks = new Part[MailWindowState.PageRows];
    readonly DrawLayer[] slots = new DrawLayer[MailWindowState.SlotCount], grounds = new DrawLayer[MailWindowState.SlotCount];
    readonly BagSlotLook[] looks = new BagSlotLook[MailWindowState.SlotCount];
    DrawLayer back, light, lightSweep, front, pageNumber, page, band, head, view, moved, content, track, note;
    Part markAll, up, down, thumb, act, remove;
    CanvasItemMaterial multiply;

    public MailCanvas(MailWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
        win.TextHeight = html => html.Length == 0 ? 0 : BlockOf(ContentField, html).Height + 4;
        win.LinkAt = (x, y) => win.Letter == null ? null : BlockOf(ContentField, win.Letter.Content).FieldLinkAt(x, y);
        win.TitleCut = row => RowTitleField(win.Rows[row]) is var t && LayOut(t, win.Rows[row].Title).Width > t.Rect.Size.X - 4;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    string StateOf(MailHit hit, bool enabled = true) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string StateOf(MailHit hit, bool selected, bool enabled) => selected ? "selected_" + StateOf(hit, enabled) : StateOf(hit, enabled);

    // ---- the pictures

    static readonly Func<string, string, bool> Unnamed = static (n, c) => n == null && c != Efc;
    /// <summary>The ground of the list's head has a name, and covers the line between two columns that goes on under it.</summary>
    static NativePicture BackOf(NativePictures p) => p.Part(Dialog, "back", static (n, c) => n == "ikNode_1" || Unnamed(n, c), 0, Transform2D.Identity, null, int.MinValue, BackTo);
    static NativePicture FrontOf(NativePictures p) => p.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, FrontFrom);
    /// <summary>A page's ground and its labels. An offer's first page has a pair of buttons lying forgotten under its ground.</summary>
    static NativePicture PageBack(NativePictures p, string page) =>
        page == OfferItemPage ? p.Part(page, "back", Unnamed, 0, Transform2D.Identity, null, int.MinValue, OfferBand - 1) : p.Part(page, "back", Unnamed, 0, Transform2D.Identity);
    static NativePicture BandOf(NativePictures p) => p.Part(OfferItemPage, "band", Unnamed, 0, Transform2D.Identity, null, OfferBand, OfferBand);
    static NativePicture LabelsOf(NativePictures p) => p.Part(OfferItemPage, "labels", Unnamed, 0, Transform2D.Identity, null, OfferBand + 1);
    static NativePicture RowFace(NativePictures p, int frame) => p.Part(Row, "face", static (n, _) => n == null, frame, Transform2D.Identity);
    static NativePicture OfferRow(NativePictures p) => p.Part(Row, "offer", static (n, _) => n == "m_bg", 0, Transform2D.Identity);
    static NativePicture TabFace(NativePictures p, int frame) => p.Part(Tab, "tab", static (n, _) => n is null or TextField, frame, Transform2D.Identity);
    static NativePicture WriteFace(NativePictures p, int frame) => p.Part(Write, "face", static (n, _) => n is null or TextField, frame, Transform2D.Identity);
    static NativePicture GiftOf(NativePictures p) => p.Get(Gift, p.FrameOf(Gift, "ready"));
    static readonly Transform2D PageButtonPlace = Scaled(84 / 52.0, 1);
    static readonly string[] Pages = { EmptyPage, PlainPage, OnePage, TwoPage, OfferPage, OfferItemPage, WeddingPage };
    static readonly double[] BarHeights = { 336, 239, 347, 241 };
    static Vector2 TrackSize(double bar) => At(MailWindow.TextBarWidth, bar - 2 * MailWindow.Arrow);

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        BackOf(p); FrontOf(p);
        AskTitleLight(p);
        foreach (string s in Pages) PageBack(p, s);
        BandOf(p); LabelsOf(p); OfferRow(p); GiftOf(p);
        for (var b = MailSpot.Close; b <= MailSpot.PageOn; b++) if (b != MailSpot.Write) Rests(p, FaceOf(b).Symbol);
        Rests(p, Write, f => WriteFace(p, f));
        Rests(p, Tab, f => TabFace(p, f));
        Rests(p, Row, f => RowFace(p, f));
        Rests(p, PageButton, f => { p.Get(PageButton, f, PageButtonPlace); p.Get(PageButton, f); });
        foreach (string s in new[] { CheckBox, GrayButton, PriceButton, BarUp, BarDown, BarThumb, WriteIcon }) Rests(p, s);
        foreach (string s in new[] { Badge, RowSender, RowTitle, RowLeft }) foreach (int f in p.Timeline(s).Labels.Values) p.Get(s, f);
        foreach (string s in new[] { "invitation", "cancel" }) CardOf(p, s == "cancel");
        for (var m = MailMoney.Meso; m <= MailMoney.Token; m++) { p.Get(MoneyOf(m).Label); if (MoneyOf(m).Icon is { } icon) p.Get(icon); }
        foreach (string s in new[] { OfferNote, "export_label_title" }) p.Get(s);
        Only(p, Dialog, "m_page");
        foreach (string s in new[] { "sender", "date", "title", "content", "userMailText", "userMailIcon" }) Only(p, PlainPage, s);
        Only(p, OfferItemPage, "adName");
        foreach (double bar in BarHeights) p.Fitted(Bar, Track, 0, TrackSize(bar));
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        Only(p, SlotSymbol, SlotGround);
    }

    static NativePicture CardOf(NativePictures p, bool cancelled) => p.Get(Card, p.FrameOf(Card, cancelled ? "cancel" : "change"));

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    /// <summary>A field of the open page. Every page has the same ones at the same places.</summary>
    PictureText PageField(string child)
    {
        var pic = Only(pics, PlainPage, child);
        return pic.Texts.Count > 0 ? pic.Texts[0] : Named(pic, child);
    }

    PictureText contentField;
    /// <summary>The letter's text, from its own corner.</summary>
    PictureText ContentField => contentField ??= PageField("content") is var t ? t with { Rect = new Rect2(default, t.Rect.Size) } : null;

    static PictureText Within(PictureText t, double x, double y, double width) => t with { Rect = new Rect2(At(x, y), new Vector2((float)width, t.Rect.Size.Y)) };

    // ---- layers, from the back to the front

    protected override void Make()
    {
        multiply = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Mul };
        back = NewLayer();
        light = NewLayer();
        lightSweep = NewLayer(true);
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawRow);
        front = NewLayer();
        for (int i = 0; i < marks.Length; i++)
            marks[i] = NewPart(CheckBox, i, p => DrawPicture(p.Layer, pics.Get(CheckBox, p.Frame), At(MailWindow.ListX + MailWindow.MarkX, MailWindow.ListY + p.Index * MailWindow.RowHeight + MailWindow.MarkY)));
        markAll = NewPart(CheckBox, 0, p => DrawPicture(p.Layer, pics.Get(CheckBox, p.Frame), At(MailWindow.AllX, MailWindow.AllY)));
        pageNumber = NewLayer();
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(Tab, i, DrawTab);
        page = NewLayer();
        band = NewLayer();
        RenderingServer.CanvasItemSetMaterial(band.Id, multiply.GetRid());
        head = NewLayer();
        view = NewLayer();
        moved = NewLayer(false, view);
        content = NewLayer(false, moved);
        track = NewLayer();
        up = NewPart(BarUp, 0, p => DrawPicture(p.Layer, pics.Get(BarUp, p.Frame), At(win.Text.X, win.Text.Y)));
        down = NewPart(BarDown, 0, p => DrawPicture(p.Layer, pics.Get(BarDown, p.Frame), At(win.Text.X, win.Text.Y + win.Text.Arrow + win.Text.Track)));
        thumb = NewPart(BarThumb, 0, p => DrawPicture(p.Layer, pics.Get(BarThumb, p.Frame, Scaled(1, win.Text.ThumbHeight / pics.Get(BarThumb).Bounds.Size.Y)), At(win.Text.X, win.Text.ThumbY)));
        for (int i = 0; i < slots.Length; i++) { grounds[i] = NewLayer(); slots[i] = NewLayer(); looks[i] = new BagSlotLook(); }
        MakeGlow();
        note = NewLayer();
        act = NewPart(PageButton, (int)MailSpot.Act, DrawPageButton);
        remove = NewPart(PageButton, (int)MailSpot.Remove, DrawPageButton);
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(FaceOf(MailSpot.Close + i).Symbol, (int)MailSpot.Close + i, DrawButton);
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled) DrawTitleLight(light, lightSweep);
        if ((d & MailDirty.Back) != 0) DrawBack();
        if ((d & MailDirty.Tabs) != 0) DrawTabs();
        if ((d & MailDirty.List) != 0) DrawRows();
        if ((d & (MailDirty.Page | MailDirty.Buttons)) != 0) DrawButtons();
        if ((d & MailDirty.Page) != 0) DrawPageNumber();
        if ((d & MailDirty.Letter) != 0) DrawLetter();
        if ((d & (MailDirty.Letter | MailDirty.LetterPlace)) != 0) PlaceText();
        if ((d & (MailDirty.Letter | MailDirty.Actions)) != 0) DrawPageButtons();
        if ((d & (MailDirty.Letter | MailDirty.Motion)) != 0)
        {
            int slot = win.Hover.Part == MailSpot.Slot ? win.Hover.Index : -1;
            GlowOn(slot, slot < 0 ? default : SlotAt(slot));
        }
    }

    // ---- the frame

    void DrawBack()
    {
        back.Clear(); front.Clear();
        var pic = BackOf(pics);
        DrawPicture(back, pic, Vector2.Zero);
        foreach (var t in pic.Texts) DrawText(back, Beside(t, MailWindow.AllY, MailWindow.MarkSize), assets.Str(t.Initial), Vector2.Zero);
        DrawPicture(front, FrontOf(pics), Vector2.Zero);
        DrawText(front, Named(pics.Get("export_label_title"), TextField), assets.Str("$s_mail_dialog_title"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
    }

    void DrawButtons()
    {
        foreach (var b in buttons)
        {
            var hit = new MailHit((MailSpot)b.Index);
            Show(b, StateOf(hit, win.Enabled(hit)));
        }
    }

    void DrawButton(Part p)
    {
        var spot = (MailSpot)p.Index;
        var (symbol, label) = FaceOf(spot);
        var (x, y, w, _) = MailWindow.Box(spot);
        if (spot == MailSpot.Write) { DrawWrite(p, At(x, y), (float)w); return; }
        var pic = pics.Get(symbol, p.Frame);
        DrawPicture(p.Layer, pic, At(x, y));
        if (label != null) DrawFitted(p.Layer, Named(pic, TextField), assets.Str(label), At(x, y));
    }

    const float WriteGap = 3, WriteRim = 10;

    /// <summary>The letter's sign and the text stand together in the middle of the button.</summary>
    void DrawWrite(Part p, Vector2 at, float width)
    {
        var pic = WriteFace(pics, p.Frame);
        DrawPicture(p.Layer, pic, at);
        var t = Named(pic, TextField);
        var icon = pics.Get(WriteIcon, pics.State(WriteIcon, p.State).End);
        string s = assets.Str(FaceOf(MailSpot.Write).Label);
        float sign = icon.Bounds.Size.X, room = width - 2 * WriteRim - sign - WriteGap, text = Math.Min(room, TextWidth(t, s)), left = MathF.Round((width - sign - WriteGap - text) / 2);
        float middle = t.Rect.Position.Y + t.Rect.Size.Y / 2;
        DrawPicture(p.Layer, icon, at + new Vector2(left - icon.Bounds.Position.X, MathF.Round(middle - icon.Bounds.Size.Y / 2) - icon.Bounds.Position.Y));
        t = t with { Rect = new Rect2(left + sign + WriteGap - 2, t.Rect.Position.Y, text + 4, t.Rect.Size.Y) };
        DrawTextWithin(p.Layer, t, s, at, room, middle: true);
    }

    /// <summary>A one-line text at its own place, or smaller and in the middle of its field when it is wider than that.</summary>
    void DrawFitted(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        float room = t.Rect.Size.X - 4;
        DrawTextWithin(l, t, s, at, room, middle: TextWidth(t, s) > room);
    }

    void DrawTabs()
    {
        for (int i = 0; i < tabs.Length; i++) Show(tabs[i], StateOf(new MailHit(MailSpot.Tab, i), i == win.Tab, true));
    }

    void DrawTab(Part p)
    {
        var at = At(MailWindow.TabX + p.Index * MailWindow.TabWidth, MailWindow.TabY);
        var pic = TabFace(pics, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawFitted(p.Layer, Named(pic, TextField), assets.Str(MailWindowState.TabLabel(p.Index)), at);
        int unread = win.Unread(p.Index);
        if (unread <= 0) return;
        string s = unread.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var badge = pics.Get(Badge, pics.FrameOf(Badge, "_" + Math.Min(4, s.Length)));
        var place = at + (pics.PlaceOf(Tab, "count") ?? At(78, -8));
        DrawPicture(p.Layer, badge, place);
        DrawFitted(p.Layer, Named(badge, TextField), s, place);
    }

    void DrawPageNumber()
    {
        pageNumber.Clear();
        DrawFitted(pageNumber, Only(pics, Dialog, "m_page").Texts[0], win.PageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), Vector2.Zero);
    }

    // ---- the list

    static bool OnRow(MailHit h, int row) => h.Index == row && h.Part is MailSpot.Row or MailSpot.Mark or MailSpot.Sender or MailSpot.Left;

    void DrawRows()
    {
        for (int i = 0; i < rows.Length; i++)
        {
            if (i >= win.Rows.Count) { Hide(rows[i]); Hide(marks[i]); continue; }
            var hit = OnRow(win.Hover, i) ? win.Hover : new MailHit(MailSpot.Row, i);
            Show(rows[i], StateOf(hit, win.Rows[i].Id == win.OpenId, true));
            if (win.CanMark(i)) Show(marks[i], StateOf(new MailHit(MailSpot.Mark, i), win.Rows[i].Checked, true)); else Hide(marks[i]);
        }
        Show(markAll, StateOf(new MailHit(MailSpot.MarkAll), win.AllMarked, win.CanMarkAny));
    }

    PictureText RowField(string symbol, string label) => Named(pics.Get(symbol, pics.FrameOf(symbol, label)), TextField);
    PictureText RowTitleField(in MailRow row) => RowField(RowTitle, (row.Read ? "disabled" : "default") + (row.Holds && !row.Ad ? "_attached" : ""));

    void DrawRow(Part p)
    {
        var row = win.Rows[p.Index];
        var at = At(MailWindow.ListX, MailWindow.ListY + p.Index * MailWindow.RowHeight);
        if (row.Ad) DrawPicture(p.Layer, OfferRow(pics), at);
        DrawPicture(p.Layer, RowFace(pics, p.Frame), at);
        string look = row.Read ? "disabled" : "default";
        Cell(RowSender, "m_sender", RowField(RowSender, look), row.Sender, true);
        Cell(RowTitle, "m_content", RowTitleField(row), row.Title, false);
        if (row.Holds && !row.Ad)
            DrawPicture(p.Layer, GiftOf(pics), at + (pics.PlaceOf(Row, "m_content") ?? default) + (pics.TransformAt(RowTitle, "m_attachment", pics.FrameOf(RowTitle, "default_attached"))?.Origin ?? default));
        Cell(RowLeft, "m_date", RowField(RowLeft, look), row.Left, true);

        void Cell(string symbol, string child, PictureText t, string html, bool shrinks)
        {
            var place = pics.PlaceOf(Row, child) ?? default;
            // all three stand in the middle of the row at any text size
            DrawRich(p.Layer, Beside(t, -place.Y, MailWindow.RowHeight), html, at + place, null, false, shrinks);
        }
    }

    // ---- the open letter

    static readonly Vector2 PageAt = At(MailWindow.PageX, MailWindow.PageY);
    Vector2 SlotAt(int slot) => win.SlotPlace(slot) is var (x, y) ? At(x, y) : default;
    const float OfferSlotAlpha = 0.789f;
    /// <summary>The sender's room beside the sign of a player's letter.</summary>
    const float SenderRoom = 188;

    void DrawLetter()
    {
        page.Clear(); band.Clear(); head.Clear(); content.Clear();
        for (int i = 0; i < slots.Length; i++) { slots[i].Clear(); grounds[i].Clear(); }
        string symbol = PageOf(win.Page);
        var pic = PageBack(pics, symbol);
        DrawPicture(page, pic, PageAt);
        if (win.Letter is not { } l)
        {
            foreach (var t in pic.Texts) DrawWrapped(page, t, assets.Str(t.Initial), PageAt);
            return;
        }
        if (win.Page == MailPage.OfferItems)
        {
            DrawPicture(band, BandOf(pics), PageAt);
            pic = LabelsOf(pics);
        }
        foreach (var t in pic.Texts) DrawFitted(head, OneLineOf(t), assets.Str(t.Initial), PageAt);
        var sender = PageField("sender");
        if (l.FromPlayer) sender = Within(sender, sender.Rect.Position.X, sender.Rect.Position.Y, SenderRoom);
        DrawRich(head, sender, l.Sender, PageAt, shrinks: true);
        // the title stands in one line with its label
        var title = PageField("title");
        DrawRich(head, Within(title, sender.Rect.Position.X, TitleTop(pic), title.Rect.Size.X), l.Title, PageAt, shrinks: true);
        DrawRich(head, PageField("date"), l.Date, PageAt, shrinks: true);
        if (l.FromPlayer)
        {
            var icon = Only(pics, PlainPage, "userMailIcon");
            DrawPicture(head, icon, PageAt);
            DrawFitted(head, OneLineOf(Beside(PageField("userMailText"), icon.Bounds.Position.Y, icon.Bounds.Size.Y)), assets.Str("$s_mail_usertype"), PageAt);
        }
        if (win.Page == MailPage.OfferItems) DrawRich(head, Only(pics, OfferItemPage, "adName").Texts[0], l.Product, PageAt, shrinks: true);
        if (l.Wedding != null) DrawCard(l);
        else if (l.Content.Length > 0)
        {
            var screen = GetGlobalTransformWithCanvas();
            DrawBlock(content, ContentField, BlockOf(ContentField, l.Content), Vector2.Zero, (screen * At(0, MailWindow.PageY + win.TextPlace.Y - win.Text.First)).Y);
        }
        DrawAmounts();
        for (int i = 0; i < slots.Length; i++)
        {
            if (win.SlotTop == 0 || win.Binding(i) is not { } binding) { looks[i].Read(null); continue; }
            foreach (var layer in new[] { grounds[i], slots[i] })
            {
                RenderingServer.CanvasItemSetTransform(layer.Id, new Transform2D(0, SlotAt(i)));
                RenderingServer.CanvasItemSetModulate(layer.Id, new Color(1, 1, 1, l.Ad ? OfferSlotAlpha : 1));
            }
            win.ReadSlot(binding, looks[i]);
            DrawSlot(i);
        }
    }

    /// <summary>A label whose field is made higher than its line.</summary>
    static PictureText OneLineOf(PictureText t) => t with { Rect = new Rect2(t.Rect.Position, new Vector2(t.Rect.Size.X, 24)) };

    static float TitleTop(NativePicture labels)
    {
        foreach (var t in labels.Texts) if (t.Initial == "$s_mail_title") return t.Rect.Position.Y;
        return 39;
    }

    protected override void DrawSlot(int shown)
    {
        DrawSlotLook(slots[shown], shown, looks[shown], false);
        if (looks[shown].Empty) return;
        // behind what the slot shows: an item of the lowest grade has no ground of its own
        grounds[shown].Clear();
        DrawPicture(grounds[shown], Only(pics, SlotSymbol, SlotGround), Vector2.Zero);
    }
    protected override BagSlotLook ShownLook(int shown) => shown < slots.Length ? looks[shown] : null;

    const float MoneyGap = 3;

    void DrawAmounts()
    {
        for (int i = 0; i < win.Amounts.Count; i++)
        {
            var (kind, s) = win.Amounts[i];
            var (label, sign) = MoneyOf(kind);
            var (x, y, width) = win.AmountPlace(i);
            var t = Within(Named(pics.Get(label), TextField), x, y, width);
            if (sign == null) { DrawRich(head, t, s, PageAt, shrinks: true); continue; }
            var icon = pics.Get(sign);
            float room = (float)width - 4 - icon.Bounds.Size.X - MoneyGap, drawn = Math.Min(room, TextWidth(t, s));
            DrawTextWithin(head, t, s, PageAt, room, middle: true);
            DrawPicture(head, icon, PageAt + new Vector2((float)x + 2 + drawn + MoneyGap - icon.Bounds.Position.X, (float)y + MathF.Round((t.Rect.Size.Y - icon.Bounds.Size.Y) / 2) - icon.Bounds.Position.Y));
        }
    }

    void DrawCard(MailLetter l)
    {
        var at = PageAt + (pics.PlaceOf(WeddingPage, "m_card") ?? At(8, 98));
        var card = l.Wedding;
        var pic = CardOf(pics, card.Cancelled);
        DrawPicture(head, pic, at);
        foreach (var t in pic.Texts)
            switch (t.Name)
            {
                case "groomName": DrawRich(head, t, card.Groom, at, shrinks: true); break;
                case "brideName": DrawRich(head, t, card.Bride, at, shrinks: true); break;
                case "hall": DrawRich(head, t, card.Hall, at, shrinks: true); break;
                case "date": DrawRich(head, t, card.Date, at, shrinks: true); break;
                case "message": DrawRich(head, t with { Style = t.Style.Wrapped() }, l.Content, at, shrinks: true); break;
                default: DrawFitted(head, OneLineOf(t), assets.Str(t.Initial), at); break;
            }
    }

    /// <summary>The letter's edges, how far its text is scrolled, and its bar.</summary>
    void PlaceText()
    {
        track.Clear();
        var (y, height) = win.TextPlace;
        if (height == 0) { Hide(up); Hide(down); Hide(thumb); return; }
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, new Rect2(PageAt + At(MailWindow.TextX, y), At(MailWindow.TextWidth, height)));
        RenderingServer.CanvasItemSetClip(view.Id, true);
        RenderingServer.CanvasItemSetTransform(moved.Id, new Transform2D(0, PageAt + At(MailWindow.TextX, y - win.Text.First)));
        var bar = win.Text;
        // a bar with nowhere to go has no ground
        if (bar.Last > 0) DrawPicture(track, pics.Fitted(Bar, Track, 0, TrackSize(win.TextBar.Height)), At(bar.X, bar.Y + bar.Arrow));
        Show(up, StateOf(new MailHit(MailSpot.TextUp), bar.First > 0));
        Show(down, StateOf(new MailHit(MailSpot.TextDown), bar.First < bar.Last));
        // the thumb stays down while it is dragged away from
        if (bar.Last == 0) Hide(thumb);
        else Show(thumb, win.Pressed.Part == MailSpot.TextThumb ? "down" : win.Hover.Part == MailSpot.TextThumb ? "over" : "up");
    }

    void DrawPageButtons()
    {
        note.Clear();
        if (win.Letter is not { } l) { Hide(act); Hide(remove); return; }
        Face(act, l.Ad ? PriceButton : PageButton);
        Face(remove, l.Ad ? GrayButton : PageButton);
        if (win.OfferLabel is { } said)
        {
            Hide(act);
            var pic = pics.Get(OfferNote);
            var at = At(win.ActBox.X, win.ActBox.Y);
            DrawPicture(note, pic, at);
            DrawFitted(note, Named(pic, TextField), assets.Str(said), at);
        }
        else Show(act, StateOf(new MailHit(MailSpot.Act), win.ActEnabled));
        Show(remove, StateOf(new MailHit(MailSpot.Remove), win.RemoveEnabled));

        static void Face(Part p, string symbol) { if (p.Symbol != symbol) (p.Symbol, p.State) = (symbol, null); }
    }

    void DrawPageButton(Part p)
    {
        if (win.Letter is not { } l) return;
        bool first = p.Index == (int)MailSpot.Act;
        var (x, y, w, _) = first ? win.ActBox : win.RemoveBox;
        var at = At(x, y);
        if (p.Symbol == PriceButton) { DrawPrice(p, l, at); return; }
        string label = assets.Str(first ? MailWindowState.ActLabel(win.Act) : MailWindowState.RemoveLabel);
        if (p.Symbol == GrayButton)
        {
            var gray = pics.Get(GrayButton, p.Frame);
            DrawPicture(p.Layer, gray, at);
            DrawFitted(p.Layer, Named(gray, PriceField), label, at);
            return;
        }
        DrawPicture(p.Layer, pics.Get(PageButton, p.Frame, PageButtonPlace), at);
        // a stretched button's text is not stretched
        var t = Named(pics.Get(PageButton, p.Frame), TextField);
        DrawFitted(p.Layer, Within(t, 1, t.Rect.Position.Y, w - 2), label, at);
    }

    const float PriceRim = 10, PriceGap = 6;

    /// <summary>The price of now before its coin, and left of it the one it had, struck through. The original lets the two lie over
    /// each other.</summary>
    void DrawPrice(Part p, MailLetter l, Vector2 at)
    {
        var pic = pics.Get(PriceButton, p.Frame);
        DrawPicture(p.Layer, pic, at);
        PictureText now = Named(pic, PriceField), old = Named(pic, OldPriceField);
        float end = now.Rect.End.X - 2;
        now = now with { Rect = new Rect2(PriceRim - 2, now.Rect.Position.Y, end + 4 - PriceRim, now.Rect.Size.Y) };
        float width = Math.Min(end - PriceRim, TextWidth(now, l.SalePrice));
        DrawTextWithin(p.Layer, now, l.SalePrice, at, end - PriceRim);
        if (l.Price.Length == 0 || l.Price == l.SalePrice) return;
        float room = end - width - PriceGap - PriceRim, wide = TextWidth(old, l.Price);
        if (room < 12) return;
        float drawn = Math.Min(room, wide), left = end - width - PriceGap - drawn;
        old = Beside(old, now.Rect.Position.Y, now.Rect.Size.Y);
        old = old with { Rect = new Rect2(left - 2, old.Rect.Position.Y, drawn + 4, old.Rect.Size.Y) };
        DrawTextWithin(p.Layer, old, l.Price, at, room);
        RenderingServer.CanvasItemAddRect(p.Layer.Id, new Rect2(at + new Vector2(left - 1, MathF.Round(old.Rect.Position.Y + old.Rect.Size.Y / 2)), new Vector2(drawn + 2, 1)), old.Style.Color);
    }

    /// <summary>The links of the open letter, each with the middle of its first char from the text's corner.</summary>
    public List<(string Url, Vector2 At)> LetterLinks() => win.Letter is not { Content.Length: > 0 } l ? new() : BlockOf(ContentField, l.Content).LinkPoints();

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what != NotificationPredelete) return;
        multiply?.Dispose();
        multiply = null;
    }
}
