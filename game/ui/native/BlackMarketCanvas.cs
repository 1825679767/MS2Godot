using System.Globalization;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The black market drawn natively: the picture of <see cref="BlackMarketWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// What stands still is drawn once; the mouse draws only the part it is on again.
/// </summary>
public sealed partial class BlackMarketCanvas : NativeWindowCanvas
{
    public const string Movie = "uiblackmarketdialog";
    const string Dialog = "UIBlackMarketDialog", Goods = "UIBlackMarketItemSearchPage", Counter = "UIBlackMarketItemRegisterPage",
        MesoRange = "UIBlackMarketMesoSearchPage", MesoCounter = "UIBlackMarketMesoRegisterPage", MesoOne = "UIBlackMarketMesoSearchPageSingleRange";
    const string Conditions = "UIBlackMarketDialog_fla.searchItemsMC_6", Further = "UIBlackMarketDialog_fla.searchOptionMc_11", Sheet = "UIBlackMarketDialog_fla.salesItemsMC_25",
        Notice = "UIBlackMarketDialog_fla.notiSymbolMC_29";
    const string Row = "UIBlackMarketItemRenderer", MesoRow = "UIBlackMarketMesoRenderer", MesoIcon = "export_icon_meso", RowButton = "export_btn_type_a";
    const string DetailsButton = "UIBlackMarketDialog_btn_searchoption", SortArrow = "UIBlackMarketDialog_comp_sortarrow", Arrow = "m_arrow";
    const string NameEntry = "UIBlackMarketDialog_textinput_autocomp_name", TextEntry = "export_input_text_common", MoneyEntry = "export_input_meso", TokenEntry = "export_input_token";
    const string DropDown = "export_dropdown_ani", ListGround = "export_scrollinglist_black", ListRow = "export_renderer_dropdown";
    const string Bar = "export_scroll", Track = "track", BarUp = Bar + "/upArrow", BarDown = Bar + "/downArrow", BarThumb = Bar + "/thumb";
    const string SlotSymbol = "export_slot", SlotGround = "m_defaultSlotBg", TextField = "textField", Title = "export_label_title";
    const int Slots = BlackMarketWindowState.PageRows + 1, SaleSlot = Slots - 1, MostChoices = 22, WheelFrames = 14;
    /// <summary>The dialog's own signs go on over its pages from here.</summary>
    const int BackTo = 162, FrontFrom = 164;
    static readonly StringName NodeName = "BlackMarketCanvas";
    static readonly string[] Pages = { Goods, Counter, MesoRange, MesoCounter, MesoOne };
    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    static string SymbolOf(MarketSpot button) => button switch
    {
        MarketSpot.Close => "export_btn_exit",
        MarketSpot.Help => "export_btn_type_d_a_no_multiline",
        MarketSpot.TabSearch or MarketSpot.TabSell => "export_btn_tab",
        MarketSpot.Items or MarketSpot.Mesos => "export_radio",
        MarketSpot.Details => DetailsButton,
        MarketSpot.Reset => "UIBlackMarketDialog_btn_reset",
        MarketSpot.Search or MarketSpot.Register or MarketSpot.MesoSearch => "export_btn_type_b_186",
        MarketSpot.SortLevel => "UIBlackMarketDialog_sortbtn_level",
        MarketSpot.SortPrice => "UIBlackMarketDialog_sortbtn_price",
        MarketSpot.PageBack => "export_btn_page_prev",
        MarketSpot.PageOn => "export_btn_page_next",
        _ => "export_btn_info",
    };

    string LabelOf(MarketSpot button) => button switch
    {
        MarketSpot.Help => "$s_mesoMarket_btn_detail",
        MarketSpot.TabSearch => "$s_blackmarket_tab_search",
        MarketSpot.TabSell => "$s_blackmarket_tab_register",
        MarketSpot.Items => "$s_blackmarket_item",
        MarketSpot.Mesos => "$s_blackmarket_meso",
        MarketSpot.Details => "$s_blackmarket_search_option",
        MarketSpot.Search => "$s_blackmarket_btn_search",
        MarketSpot.Register => "$s_blackmarket_btn_register",
        MarketSpot.MesoSearch => win.Page == 4 ? "$s_blackmarket_btn_refresh" : "$s_blackmarket_btn_search",
        MarketSpot.SortLevel => "$s_blackmarket_list_column_level",
        MarketSpot.SortPrice => "$s_blackmarket_list_column_price",
        _ => null,
    };

    static string EntryOf(MarketField f) => f switch { MarketField.Name => NameEntry, MarketField.Price => MoneyEntry, MarketField.MesoPrice => TokenEntry, _ => TextEntry };

    readonly BlackMarketWindow win;
    readonly BlackMarketWindowHost host;
    readonly Part[] buttons = new Part[MarketSpot.MeratInfo - MarketSpot.Close + 1], rowButtons = new Part[BlackMarketWindowState.PageRows];
    readonly DrawLayer[] rows = new DrawLayer[BlackMarketWindowState.PageRows], slots = new DrawLayer[Slots], typed = new DrawLayer[BlackMarketWindowState.Fields];
    readonly BagSlotLook[] looks = new BagSlotLook[Slots];
    readonly Part[] entries = new Part[BlackMarketWindowState.Fields], boxes = new Part[(int)MarketList.MesoSale + 1], choices = new Part[MostChoices];
    readonly NativeFieldView[] fields = new NativeFieldView[BlackMarketWindowState.Fields];
    DrawLayer back, light, lightSweep, front, page, side, sale, entryLight, coins, foot, notice, wheel, list;
    Part up, down, thumb;

    public BlackMarketCanvas(BlackMarketWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        this.host = host;
        win = host.Window;
        Name = NodeName;
        host.Fields.FinishComposition = As3View.FinishComposition;
        win.NameCut = row => win.GoodsAt(row) is { } g && Field(Row, "m_name") is var t && BlockOf(t, g.Name).Height > t.Rect.Size.Y;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static readonly Vector2 PageAt = At(17, 98), SideAt = PageAt + At(-4, 14), FurtherAt = SideAt + At(0, 287), SheetAt = PageAt + At(0, 44), NoticeAt = At(541, 242);
    static readonly Transform2D HelpSize = Scaled(90 / 70.0, 1), TokenSize = Scaled(3.022, 1.267), CounterSize = Scaled(253 / 90.0, 1);

    string StateOf(MarketHit hit, bool enabled = true) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string StateOf(MarketHit hit, bool selected, bool enabled) => selected ? "selected_" + StateOf(hit, enabled) : StateOf(hit, enabled);

    // ---- the pictures

    static readonly Func<string, string, bool> Any = static (_, _) => true, Unnamed = static (n, c) => n == null && c != Efc;
    static NativePicture BackOf(NativePictures p) => p.Part(Dialog, "back", static (n, c) => n == "m_panel" || Unnamed(n, c), 0, Transform2D.Identity, null, int.MinValue, BackTo);
    static NativePicture FrontOf(NativePictures p) => p.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, FrontFrom);
    static NativePicture PageBack(NativePictures p, string page) => p.Part(page, "back", Unnamed, 0, Transform2D.Identity);
    static NativePicture ConditionsBack(NativePictures p) => p.Part(Conditions, "back", static (n, _) => n is null or "m_nameText" or "m_jobText" or "m_levelText" or "m_gradeText" or "m_categoryText", 0, Transform2D.Identity);
    static NativePicture FurtherBack(NativePictures p) => p.Part(Further, "back", static (n, _) => n is null or "m_bg" or "m_enchantLevelText", 0, Transform2D.Identity);
    static NativePicture SocketLabels(NativePictures p) => p.Part(Further, "sockets", static (n, _) => n is "m_socketTextTitle" or "m_socketTextLine", 0, Transform2D.Identity);
    static NativePicture SheetBack(NativePictures p) => p.Part(Sheet, "back", static (n, _) => n is null or "m_bg" or "m_totalpricetext", 0, Transform2D.Identity);
    static NativePicture RowBack(NativePictures p, string row) => p.Part(row, "back", static (n, _) => n is null or "m_bg", 0, Transform2D.Identity);
    static NativePicture SortFace(NativePictures p, string button, int frame) => p.Part(button, "face", static (n, _) => n != Arrow, frame, Transform2D.Identity);
    static NativePicture TabFace(NativePictures p, int frame) => p.Part("export_btn_tab", "tab", static (n, _) => n is null or TextField, frame, Scaled(97 / 72.0, 1));
    static NativePicture DropFace(NativePictures p, int frame, double width) => p.Get(DropDown, frame, Scaled(width / 90, 1));
    static NativePicture ChoiceFace(NativePictures p, int frame, double width) => p.Get(ListRow, frame, Scaled(width / 171, 1));
    static NativePicture NoticeFace(NativePictures p, string label) => p.Part(Notice, "sign", static (n, _) => n is null, p.FrameOf(Notice, label), Transform2D.Identity, to: VeilDepth);
    static NativePicture Wheel(NativePictures p, int frame) => p.Part(Notice, "wheel", static (n, _) => n is null, p.FrameOf(Notice, "loading"), Transform2D.Identity, from: VeilDepth + 1, nested: frame);
    const int VeilDepth = 2;

    /// <summary>Where a line of text entry has its light: over its ground, under its coin.</summary>
    const int LightDepth = 2;
    static NativePicture EntryGround(NativePictures p, string symbol, int frame, Transform2D size) => p.Part(symbol, "ground", static (n, _) => n is null, frame, size, to: LightDepth);
    static NativePicture EntryLight(NativePictures p, string symbol, Transform2D size) => p.Part(symbol, "light", static (n, _) => n is null, p.State(symbol, "over").End, size, from: LightDepth, to: LightDepth);
    static NativePicture EntryCoin(NativePictures p, Transform2D size) => p.Part(MoneyEntry, "coin", static (n, _) => n == "m_icon", 0, size);

    static readonly string[] Notices = { "search", "empty", "regist", "loading" };

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        BackOf(p); FrontOf(p);
        AskTitleLight(p);
        foreach (string s in Pages) { PageBack(p, s); Only(p, s, "m_page"); }
        ConditionsBack(p); FurtherBack(p); SocketLabels(p); SheetBack(p); RowBack(p, Row); RowBack(p, MesoRow);
        for (var b = MarketSpot.Close; b <= MarketSpot.MeratInfo; b++)
        {
            string s = SymbolOf(b);
            if (b is MarketSpot.SortLevel or MarketSpot.SortPrice) Rests(p, s, f => SortFace(p, s, f));
            else if (b == MarketSpot.TabSearch) Rests(p, s, f => { TabFace(p, f); TabText(p, f); });
            else if (b == MarketSpot.Help) Rests(p, s, f => { p.Get(s, f, HelpSize); p.Get(s, f); });
            else if (b != MarketSpot.TabSell) Rests(p, s);
        }
        foreach (string s in new[] { RowButton, BarUp, BarDown, BarThumb }) Rests(p, s);
        foreach (string s in new[] { MesoIcon, Title, TextEntry, NameEntry, MoneyEntry, TokenEntry }) p.Get(s);
        foreach (int f in p.Timeline(SortArrow).Labels.Values) p.Get(SortArrow, f);
        for (var f = MarketField.Name; f < MarketField.None; f++)
        {
            string s = EntryOf(f);
            var size = Scaled(BlackMarketWindow.BoxOf(f).Width / 90, 1);
            Rests(p, s, frame => EntryGround(p, s, frame, size));
            EntryLight(p, s, size);
        }
        EntryGround(p, MoneyEntry, 0, CounterSize); EntryCoin(p, CounterSize);
        EntryGround(p, TokenEntry, 0, TokenSize);
        Rests(p, DropDown, f => { p.Get(DropDown, f); for (var l = MarketList.Kind; l <= MarketList.MesoSale; l++) DropFace(p, f, BlackMarketWindow.BoxOf(l).Width); });
        Rests(p, ListRow, f => p.Get(ListRow, f));
        foreach (string s in Notices) NoticeFace(p, s);
        for (int f = 0; f < WheelFrames; f++) Wheel(p, f);
        foreach (var (symbol, names) in Named())
            foreach (string name in names) Only(p, symbol, name);
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        Only(p, SlotSymbol, SlotGround);

        static (string, string[])[] Named() => new[]
        {
            (Sheet, new[] { "m_noticeFee", "m_totalprice", "m_totalpriceNumberString", "m_textMaxPrice", "m_maxPrice", "m_refPrice", "m_name" }),
            (Row, new[] { "m_price_1", "m_period", "m_name", "m_level", "m_price" }),
            (MesoRow, new[] { "m_sellMeso", "m_buyMerat", "m_sellMesoText", "m_subText", "m_buyMeratPerUnit" }),
            (Counter, new[] { "m_counter" }),
            (MesoRange, new[] { "m_explainText", "m_myMerat", "m_buyCount", "m_marketPrice" }),
            (MesoOne, new[] { "m_explainText", "m_buyCount", "m_marketPrice" }),
            (MesoCounter, new[] { "m_noticeFee", "m_unitPriceTitle", "m_saleTotalPriceTitle", "m_afterTaxPriceTitle", "m_currentMeso", "m_marketPrice", "m_totalPrice", "m_registerCount", "m_listCount" }),
        };
    }

    // ---- the fields the texts stand in

    PictureText Label(NativePicture p) => Named(p, TextField).Inside;

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    PictureText Field(string symbol, string child)
    {
        var pic = Only(pics, symbol, child);
        return (pic.Texts.Count > 0 ? pic.Texts[0] : Named(pic, child)).Inside;
    }

    static NativePicture TabText(NativePictures p, int frame) => p.Part("export_btn_tab", "text", static (n, _) => n is TextField, frame, Transform2D.Identity);

    static PictureText Within(PictureText t, double x, double y, double width) => t with { Rect = new Rect2(At(x, y), new Vector2((float)width, t.Rect.Size.Y)) };

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        light = NewLayer();
        lightSweep = NewLayer(true);
        page = NewLayer();
        side = NewLayer();
        sale = NewLayer();
        for (int i = 0; i < rows.Length; i++) { rows[i] = NewLayer(); rowButtons[i] = NewPart(RowButton, i, DrawRowButton); }
        for (int i = 0; i < slots.Length; i++) { slots[i] = NewLayer(); looks[i] = new BagSlotLook(); }
        MakeGlow();
        for (int i = 0; i < entries.Length; i++) entries[i] = NewPart(EntryOf((MarketField)i), i, DrawEntry);
        entryLight = NewLayer();
        coins = NewLayer();
        for (int i = 0; i < fields.Length; i++)
        {
            typed[i] = NewLayer();
            RenderingServer.CanvasItemSetVisible(typed[i].Id, false);
            fields[i] = NewField(typed[i], host.Fields[(MarketField)i]);
        }
        for (int i = 1; i < boxes.Length; i++) boxes[i] = NewPart(DropDown, i, DrawBox);
        front = NewLayer();
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(SymbolOf(MarketSpot.Close + i), (int)MarketSpot.Close + i, DrawButton);
        foot = NewLayer();
        notice = NewLayer();
        wheel = NewLayer();
        list = NewLayer();
        for (int i = 0; i < choices.Length; i++) choices[i] = NewPart(ListRow, i, DrawChoice);
        up = NewPart(BarUp, 0, p => DrawPicture(p.Layer, pics.Get(BarUp, p.Frame), At(win.Scroll.X, win.Scroll.Y)));
        down = NewPart(BarDown, 0, p => DrawPicture(p.Layer, pics.Get(BarDown, p.Frame), At(win.Scroll.X, win.Scroll.Y + win.Scroll.Arrow + win.Scroll.Track)));
        thumb = NewPart(BarThumb, 0, p => DrawPicture(p.Layer, pics.Get(BarThumb, p.Frame, Scaled(1, win.Scroll.ThumbHeight / pics.Get(BarThumb).Bounds.Size.Y)), At(win.Scroll.X, win.Scroll.ThumbY)));
    }

    public override void TextChanged()
    {
        base.TextChanged();
        foreach (var f in fields) f?.Again();
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled) { DrawTitleLight(light, lightSweep); DrawFrame(); }
        bool lights = (d & MarketDirty.Lights) != 0;
        if ((d & MarketDirty.Page) != 0) DrawPage();
        if ((d & (MarketDirty.Page | MarketDirty.Sale)) != 0) DrawSale();
        if ((d & (MarketDirty.Page | MarketDirty.Foot)) != 0) DrawFoot();
        if ((d & (MarketDirty.Page | MarketDirty.Notice)) != 0) DrawNotice();
        if ((d & MarketDirty.Rows) != 0) DrawRows();
        if (lights || (d & MarketDirty.Rows) != 0) DrawRowButtons((d & MarketDirty.Rows) != 0);
        bool parts = (d & (MarketDirty.Page | MarketDirty.Head | MarketDirty.Filters | MarketDirty.Sale | MarketDirty.Rows | MarketDirty.Foot)) != 0;
        if (lights || parts) { DrawButtons(parts); ShowEntries(parts); }
        if ((d & MarketDirty.List) != 0) DrawList();
        if ((d & (MarketDirty.Motion | MarketDirty.Rows | MarketDirty.Page)) != 0)
        {
            int slot = !win.HasItem(win.Hover) ? -1 : win.Hover.Part == MarketSpot.SaleSlot ? SaleSlot : win.Hover.Index;
            GlowOn(slot, slot < 0 ? default : SlotAt(slot));
        }
    }

    void Turn(Part p, string state, bool all) { if (all || p.State != state) Show(p, state); }

    // ---- the frame

    void DrawFrame()
    {
        back.Clear(); front.Clear();
        DrawPicture(back, BackOf(pics), Vector2.Zero);
        DrawPicture(front, FrontOf(pics), Vector2.Zero);
    }

    /// <summary>What a picture's own texts say, at the places it has them.</summary>
    void DrawLabels(DrawLayer l, NativePicture p, Vector2 at)
    {
        DrawPicture(l, p, at);
        foreach (var t in p.Texts)
            if (!string.IsNullOrEmpty(t.Initial)) DrawLabel(l, t, Words(t.Initial), at);
    }

    // one title of the file is written without the sign the others begin with
    string Words(string initial) => assets.Str(initial.StartsWith("s_", StringComparison.Ordinal) ? "$" + initial : initial);

    void DrawLabel(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        if (t.Style.Wrap) DrawRich(l, t, Marked(s), at, shrinks: true);
        else DrawFitted(l, t, s, at);
    }

    /// <summary>A text without markup, for the calls that read markup.</summary>
    static string Marked(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;");

    /// <summary>A one-line text at its own place, smaller when it is wider than its field. Letters of another size stay halfway down the line
    /// they have at their own, beside what they name.</summary>
    void DrawFitted(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        float room = t.Rect.Size.X - 4;
        var style = StyleOf(t);
        float line = assets.LineRatios(style.FontClass).Height * t.Scale.Y;
        bool over = TextWidth(t, s) > room;
        if (over) at.Y += 2 * t.Scale.Y + line * t.Style.Size / 2 - t.Rect.Size.Y / 2;
        else if (style.Grown > 1) at.Y -= line * (style.Size - t.Style.Size) / 2;
        DrawTextWithin(l, t, s, at, room, middle: over);
    }

    /// <summary>The same halfway down its field, as the cells of a row have their texts.</summary>
    void DrawMiddle(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        float room = t.Rect.Size.X - 4;
        if (TextWidth(t, s) > room) { DrawTextWithin(l, t, s, at, room, middle: true); return; }
        at.Y += MathF.Max(0, t.Rect.Size.Y - (4 + assets.LineRatios(StyleOf(t).FontClass).Height * t.Style.Size) * t.Scale.Y) / 2;
        DrawFitted(l, t, s, at);
    }

    void DrawPage()
    {
        page.Clear(); side.Clear();
        DrawFitted(page, Named(pics.Get(Title), TextField), assets.Str("$s_blackmarket_title"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
        DrawLabels(page, PageBack(pics, Pages[win.Page]), PageAt);
        if (win.Page != 0) return;
        DrawLabels(side, ConditionsBack(pics), SideAt);
        if (!win.Details) return;
        DrawLabels(side, FurtherBack(pics), FurtherAt);
        if (win.Setup.Sockets) DrawLabels(side, SocketLabels(pics), FurtherAt);
    }

    // ---- the buttons

    void DrawButtons(bool all)
    {
        foreach (var b in buttons)
        {
            var hit = new MarketHit((MarketSpot)b.Index);
            if (win.Box(hit.Part).Width == 0) { if (b.State != null) Hide(b); continue; }
            Turn(b, hit.Part switch
            {
                MarketSpot.TabSearch => StateOf(hit, !win.Selling, true),
                MarketSpot.TabSell => StateOf(hit, win.Selling, true),
                MarketSpot.Items => StateOf(hit, !win.Mesos, true),
                MarketSpot.Mesos => StateOf(hit, win.Mesos, true),
                MarketSpot.Details => StateOf(hit, win.Details, true),
                _ => StateOf(hit, win.Enabled(hit)),
            }, all);
        }
    }

    void DrawButton(Part p)
    {
        var spot = (MarketSpot)p.Index;
        var (x, y, w, _) = win.Box(spot);
        var at = At(x, y);
        string label = LabelOf(spot) is { } key ? assets.Str(key) : null;
        switch (spot)
        {
            case MarketSpot.TabSearch or MarketSpot.TabSell:
                DrawPicture(p.Layer, TabFace(pics, p.Frame), at);
                var t = Label(TabText(pics, p.Frame));
                DrawFitted(p.Layer, Within(t, t.Rect.Position.X, t.Rect.Position.Y, w - 2 * t.Rect.Position.X), label, at);
                return;
            case MarketSpot.SortLevel or MarketSpot.SortPrice:
                var face = SortFace(pics, p.Symbol, p.Frame);
                DrawPicture(p.Layer, face, at);
                var title = Label(face);
                DrawFitted(p.Layer, title, label, at);
                if (win.SortColumn == (spot == MarketSpot.SortLevel ? "level" : "price"))
                {
                    float half = Math.Min(TextWidth(title, label), title.Rect.Size.X - 4) / 2;
                    DrawPicture(p.Layer, pics.Get(SortArrow, pics.FrameOf(SortArrow, win.SortUp ? "up" : "down")),
                        at + new Vector2(title.Rect.GetCenter().X + half + SortGap, pics.PlaceOf(p.Symbol, Arrow)?.Y ?? 8));
                }
                return;
            case MarketSpot.Help:
                DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, HelpSize), at);
                var h = Label(pics.Get(p.Symbol, p.Frame));
                DrawFitted(p.Layer, Within(h, h.Rect.Position.X, h.Rect.Position.Y, w - 2 * h.Rect.Position.X), label, at);
                return;
        }
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (label != null) DrawFitted(p.Layer, Label(pic), label, at);
    }

    // ---- the rows

    static Vector2 RowAt(int row) => At(BlackMarketWindow.ListX, BlackMarketWindow.ListY + row * BlackMarketWindow.RowStep);
    static Vector2 SlotAt(int slot) => slot == SaleSlot ? At(BlackMarketWindow.SaleSlotX, BlackMarketWindow.SaleSlotY) : RowAt(slot) + At(BlackMarketWindow.SlotAt, BlackMarketWindow.SlotAt);

    void DrawRows()
    {
        for (int i = 0; i < rows.Length; i++)
        {
            var l = rows[i];
            l.Clear();
            var at = RowAt(i);
            if (win.GoodsAt(i) is { } g) DrawGoods(l, at, i, g);
            else if (win.MesosAt(i) is { } m) DrawMesos(l, at, m);
            TakeItem(i, win.GoodsAt(i)?.Slot);
        }
    }

    void TakeItem(int slot, IReadOnlyList<(string Name, object Value)> item)
    {
        looks[slot].Clear();
        if (item != null) looks[slot].Read(item as List<(string Name, object Value)> ?? item.ToList());
        TalkScenery.Place(slots[slot], SlotAt(slot).X, SlotAt(slot).Y);
        DrawSlot(slot);
    }

    protected override void DrawSlot(int i) => DrawSlotLook(slots[i], i, looks[i], false);
    protected override BagSlotLook ShownLook(int i) => looks[i];

    void DrawGoods(DrawLayer l, Vector2 at, int row, MarketGoods g)
    {
        DrawPicture(l, RowBack(pics, Row), at);
        DrawPicture(l, Only(pics, SlotSymbol, SlotGround), SlotAt(row));
        var name = Field(Row, "m_name");
        DrawLow(l, name, g.Name, at);
        DrawRich(l, Field(Row, "m_period"), Note(win.NoteOf(row)), at, middle: true, shrinks: true, freely: true);
        DrawMiddle(l, Field(Row, "m_level"), g.Level.ToString(CultureInfo.InvariantCulture), at);
        DrawMiddle(l, Field(Row, "m_price_1"), g.UnitPrice, at);
        DrawMiddle(l, Field(Row, "m_price"), g.Price, at);
    }

    /// <summary>A text that stands at the lower edge of its field.</summary>
    void DrawLow(DrawLayer l, PictureText t, string html, Vector2 at) =>
        DrawRich(l, t, html, at + new Vector2(0, MathF.Round(Math.Max(0, t.Rect.Size.Y - 4 - BlockOf(t, html).Height))), shrinks: true, freely: true);

    string Note(string s) => s.StartsWith('$') ? assets.Str(s) : s;

    const float CoinGap = 4, WordsGap = 7, SortGap = 8, InfoGap = 1;

    void DrawMesos(DrawLayer l, Vector2 at, MarketMesos m)
    {
        DrawPicture(l, RowBack(pics, MesoRow), at);
        var amount = Field(MesoRow, "m_sellMeso");
        DrawFitted(l, amount, m.Mesos, at);
        float right = amount.Rect.Position.X + 2 + Math.Min(amount.Rect.Size.X - 4, TextWidth(amount, m.Mesos)) + CoinGap;
        DrawPicture(l, pics.Get(MesoIcon), at + new Vector2(MathF.Round(right), pics.PlaceOf(MesoRow, "m_mesoIcon")?.Y ?? 27));
        right += pics.Get(MesoIcon).Bounds.Size.X + WordsGap;
        var words = Field(MesoRow, "m_sellMesoText");
        var price = Field(MesoRow, "m_buyMerat");
        if (!string.IsNullOrEmpty(m.Words)) DrawRich(l, Within(words, right - 2, words.Rect.Position.Y, price.Rect.Position.X - right), m.Words, at, shrinks: true);
        // the picture of the money is higher than the field, which makes the price no smaller
        DrawRich(l, price with { Rect = price.Rect.GrowIndividual(0, 4, 0, 4) }, m.Price, at, middle: true, shrinks: true);
        if (!string.IsNullOrEmpty(m.PerUnit)) DrawRich(l, Field(MesoRow, "m_buyMeratPerUnit"), m.PerUnit, at, shrinks: true);
        DrawRich(l, Field(MesoRow, "m_subText"), Note(m.Note), at, shrinks: true);
    }

    void DrawRowButtons(bool all)
    {
        for (int i = 0; i < rowButtons.Length; i++)
        {
            if (win.IdAt(i) == 0) { if (rowButtons[i].State != null) Hide(rowButtons[i]); continue; }
            Turn(rowButtons[i], StateOf(new MarketHit(MarketSpot.Button, i), win.RowEnabled(i)), all);
        }
    }

    void DrawRowButton(Part p)
    {
        var at = RowAt(p.Index) + At(BlackMarketWindow.ButtonX, BlackMarketWindow.ButtonY);
        var pic = pics.Get(RowButton, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawFitted(p.Layer, Label(pic), Note(win.ButtonOf(p.Index)), at);
    }

    // ---- under the rows

    void DrawFoot()
    {
        foot.Clear();
        string shown = Pages[win.Page];
        DrawFitted(foot, Field(shown, "m_page"), win.PageNumber.ToString(CultureInfo.InvariantCulture), PageAt);
        switch (win.Page)
        {
            case 1: Tell(Counter, "m_counter", MarketText.OwnCount); break;
            case 2: Tell(MesoRange, "m_buyCount", MarketText.MesoBought); Tell(MesoRange, "m_myMerat", MarketText.Merats); PlaceInfo(); break;
            case 3: Tell(MesoCounter, "m_registerCount", MarketText.MesoListedToday); Tell(MesoCounter, "m_listCount", MarketText.MesoListCount); break;
        }

        // the sign that explains them stands before the merats
        void PlaceInfo()
        {
            var t = Field(MesoRange, "m_myMerat");
            double x = Math.Round(PageAt.X + t.Rect.End.X - 2 - BlockOf(t, win.Told(MarketText.Merats)).Width - 22 - InfoGap);
            win.MeratInfoX = Math.Max(PageAt.X + t.Rect.Position.X, x);
        }

        void Tell(string symbol, string child, MarketText what) => DrawRich(foot, Field(symbol, child), win.Told(what), PageAt, shrinks: true);
    }

    // ---- the counter, and the left side of the mesos

    void DrawSale()
    {
        sale.Clear();
        TakeItem(SaleSlot, win.Page == 1 ? win.Sale?.Slot : null);
        switch (win.Page)
        {
            case 1: DrawCounter(); break;
            case 2: DrawLow(sale, Field(MesoRange, "m_explainText"), win.Told(MarketText.MesoExplain), PageAt); Tell(MesoRange, "m_marketPrice", MarketText.MesoAverage); break;
            case 3: DrawMesoCounter(); break;
            case 4:
                Tell(MesoOne, "m_explainText", MarketText.MesoExplain); Tell(MesoOne, "m_marketPrice", MarketText.MesoAverage); Tell(MesoOne, "m_buyCount", MarketText.MesoBought);
                DrawTokens(MesoOne, "m_myToken", TokenSize, 272, 38, false, win.Told(MarketText.Tokens), win.Setup.PriceIcon);
                DrawLabels(sale, pics.Part(MesoOne, "balance", static (n, _) => n is null, 0, Transform2D.Identity, null, 3, 3), PageAt);
                break;
        }
    }

    void Tell(string symbol, string child, MarketText what) => DrawRich(sale, Field(symbol, child), win.Told(what), PageAt, shrinks: true, freely: true);

    void DrawCounter()
    {
        DrawLabels(sale, SheetBack(pics), SheetAt);
        DrawPicture(sale, Only(pics, SlotSymbol, SlotGround), SlotAt(SaleSlot));
        DrawRich(sale, Field(Sheet, "m_name"), win.Sale?.Name ?? Marked(assets.Str("$s_blackmarket_notice_registeritem")), SheetAt, middle: true, shrinks: true, freely: true);
        Number("m_refPrice", win.ReferencePrice.Length > 0 ? Note(win.ReferencePrice) : assets.Str("$s_blackmarket_price_in_shop_unknown"));
        Number("m_totalprice", BlackMarketWindowState.Grouped(win.Total));
        // where the amount is not told in words, the most a sale can cost moves up into their place
        var up = win.Setup.PriceWords ? Vector2.Zero : new Vector2(0, Field(Sheet, "m_totalpriceNumberString").Rect.Position.Y - Field(Sheet, "m_textMaxPrice").Rect.Position.Y);
        if (win.Setup.PriceWords) DrawRich(sale, Field(Sheet, "m_totalpriceNumberString"), win.Told(MarketText.PriceWords), SheetAt, shrinks: true);
        DrawLabel(sale, Field(Sheet, "m_textMaxPrice"), assets.Str("$s_blackmarket_max_sell_price"), SheetAt + up);
        Number("m_maxPrice", win.Sale?.MaxPrice ?? assets.Str("$s_blackmarket_max_sell_price_default"), up);
        DrawLow(sale, Field(Sheet, "m_noticeFee"), win.Told(MarketText.Fee), SheetAt);

        void Number(string child, string s, Vector2 moved = default) => DrawRich(sale, Field(Sheet, child), s, SheetAt + moved, shrinks: true);
    }

    void DrawMesoCounter()
    {
        bool help = win.Setup.MesoHelp;
        if (win.Setup.OneMesoUnit && win.Setup.SaleUnits.Count > 0)
        {
            var place = PageAt + (pics.PlaceOf(MesoCounter, "m_mesoSingleRange") ?? At(11, 80));
            DrawPicture(sale, EntryGround(pics, MoneyEntry, 0, CounterSize), place);
            DrawPicture(sale, EntryCoin(pics, CounterSize), place);
            var t = Named(pics.Get(MoneyEntry), TextField);
            DrawText(sale, Within(t, t.Rect.Position.X, t.Rect.Position.Y, 253 - 2 * BlackMarketWindow.FieldX - BlackMarketWindow.CoinWidth), win.Setup.SaleUnits[0], place);
        }
        Tell(MesoCounter, "m_currentMeso", MarketText.HeldMesos);
        Tell(MesoCounter, "m_unitPriceTitle", MarketText.MesoPriceTitle);
        // in one line, so that the sign of its money stays beside the amount
        var average = Field(MesoCounter, "m_marketPrice");
        DrawRich(sale, average with { Style = average.Style.Unbroken() }, win.Told(MarketText.MesoAverage), PageAt, middle: true, shrinks: true);
        if (!help)
        {
            DrawLabel(sale, Field(MesoCounter, "m_saleTotalPriceTitle"), assets.Str("$s_mesoMarket_sale_total_price"), PageAt);
            Tell(MesoCounter, "m_totalPrice", MarketText.MesoTotal);
        }
        DrawLabel(sale, Field(MesoCounter, "m_afterTaxPriceTitle"), assets.Str("$s_mesoMarket_after_tax_price"), PageAt);
        DrawTokens(MesoCounter, "m_afterTaxMerat", CounterSize, 253, 30, true, win.Told(MarketText.MesoProfit), win.Setup.ProfitIcon);
        var fee = Field(MesoCounter, "m_noticeFee");
        string html = win.Told(MarketText.MesoFee);
        if (help) DrawLow(sale, fee, html, PageAt); else DrawRich(sale, fee, html, PageAt, shrinks: true, freely: true);
    }

    /// <summary>A box that only tells an amount, with the sign of its money at the end.</summary>
    void DrawTokens(string symbol, string child, Transform2D size, double width, double height, bool disabled, string amount, string icon)
    {
        var place = PageAt + (pics.PlaceOf(symbol, child) ?? default);
        DrawPicture(sale, EntryGround(pics, TokenEntry, disabled ? pics.State(TokenEntry, "disabled").End : 0, size), place);
        DrawIcon(sale, icon, place, width, height);
        var t = Named(pics.Get(TokenEntry), TextField);
        DrawText(sale, Beside(Within(t, t.Rect.Position.X, 0, width - 2 * BlackMarketWindow.FieldX - BlackMarketWindow.CoinWidth), 0, height), amount, place);
    }

    void DrawIcon(DrawLayer l, string html, Vector2 place, double width, double height)
    {
        var t = Named(pics.Get(TokenEntry), "m_icon");
        float natural = 90 - t.Rect.Position.X;
        DrawRich(l, Within(t, width - natural, t.Rect.Position.Y + (height - BlackMarketWindow.BoxHeight) / 2, t.Rect.Size.X), html, place);
    }

    // ---- what is typed and picked

    protected override bool Moves => showing > 0;
    int showing;
    protected override void Move(double delta)
    {
        for (int i = 0; i < fields.Length; i++) if (win.Shown((MarketField)i)) fields[i].Frame(delta);
        if (lit < 0) return;
        int f = (int)((lightTime += delta) * Fps) % LightFrames;
        if (f == lightFrame) return;
        lightFrame = f;
        TalkScenery.Fade(entryLight, LightAt(f));
    }

    // the light around the line that has the focus swells and fades for as long as it has it
    const int LightFrames = 80, LightFull = 19, LightFalls = 39, LightLow = 60;
    const double LightLeast = 0.301;
    int lit = -1, lightFrame;
    double lightTime;
    static double LightAt(int f) => f < LightFull ? LightLeast + (1 - LightLeast) * f / LightFull
        : f <= LightFalls ? 1 : f < LightLow ? 1 - (1 - LightLeast) * (f - LightFalls) / (LightLow - LightFalls) : LightLeast;

    void ShowEntries(bool all)
    {
        int count = 0, focus = -1;
        if (all) coins.Clear();
        for (int i = 0; i < entries.Length; i++)
        {
            var f = (MarketField)i;
            bool shown = win.Shown(f);
            RenderingServer.CanvasItemSetVisible(typed[i].Id, shown);
            if (!shown) { if (entries[i].State != null) Hide(entries[i]); continue; }
            count++;
            if (win.Focused == f) focus = i;
            // the pictures have no state of their own for a press
            Turn(entries[i], !win.Editable(f) ? "disabled" : win.Focused == f ? "focused" : win.Hover == new MarketHit(MarketSpot.Field, i) ? "over" : "default", all);
            if (all) PlaceEntry(f, fields[i]);
        }
        showing = count;
        if (focus != lit || all) LightEntry(focus);
        for (int i = 1; i < boxes.Length; i++)
        {
            var l = (MarketList)i;
            if (!win.Shown(l) || l == MarketList.MesoSale && win.Setup.OneMesoUnit) { if (boxes[i].State != null) Hide(boxes[i]); continue; }
            var hit = new MarketHit(MarketSpot.Box, i);
            Turn(boxes[i], win.OpenList == l ? "selected_up" : StateOf(hit, win.ListEnabled(l)), all);
        }
    }

    void PlaceEntry(MarketField f, NativeFieldView view)
    {
        var (x, y, width) = BlackMarketWindow.BoxOf(f);
        var t = Named(pics.Get(EntryOf(f)), TextField);
        var style = StyleOf(t).AsInput();
        view.Place(style, new Rect2(At(x, y) + t.Rect.Position, At(BlackMarketWindow.FieldWidth(f), t.Rect.Size.Y)), assets.LineRatios(style.FontClass).Height * style.Size);
        string hint = win.HintOf(f);
        view.Hint(hint.Length > 0 ? assets.Str(hint) : null, f == MarketField.Name ? HintColor : style.Color);
        if (f == MarketField.Price) DrawPicture(coins, EntryCoin(pics, CounterSize), At(x, y));
        else if (f == MarketField.MesoPrice) DrawIcon(coins, win.Setup.PriceIcon, At(x, y), width, BlackMarketWindow.BoxHeight);
    }

    void DrawEntry(Part p)
    {
        var (x, y, width) = BlackMarketWindow.BoxOf((MarketField)p.Index);
        DrawPicture(p.Layer, EntryGround(pics, p.Symbol, p.State == "focused" ? 0 : p.Frame, Scaled(width / 90, 1)), At(x, y));
    }

    void LightEntry(int field)
    {
        entryLight.Clear();
        if (lit != field) (lit, lightTime, lightFrame) = (field, 0, 0);
        if (field < 0) return;
        var (x, y, width) = BlackMarketWindow.BoxOf((MarketField)field);
        DrawPicture(entryLight, EntryLight(pics, EntryOf((MarketField)field), Scaled(width / 90, 1)), At(x, y));
        TalkScenery.Fade(entryLight, LightAt(lightFrame));
    }

    void DrawBox(Part p)
    {
        var l = (MarketList)p.Index;
        var (x, y, width) = BlackMarketWindow.BoxOf(l);
        DrawPicture(p.Layer, DropFace(pics, p.Frame, width), At(x, y));
        var t = Label(pics.Get(DropDown, p.Frame));
        DrawTextWithin(p.Layer, Within(t, t.Rect.Position.X, t.Rect.Position.Y, width - 34), Note(win.Caption(l)), At(x, y), (float)width - 38);
    }

    void DrawList()
    {
        list.Clear();
        bool open = win.OpenList != MarketList.None;
        if (open)
        {
            var (x, y, width) = win.ListPlace;
            double height = win.ChoicesShown * BlackMarketWindow.ChoiceHeight;
            DrawPicture(list, pics.Stretch(ListGround, (float)width + 2, (float)height + 2), At(x - 1, y - 1));
            if (win.ListHasBar) DrawPicture(list, pics.Fitted(Bar, Track, 0, At(BlackMarketWindow.ListBar, win.Scroll.Track)), At(win.Scroll.X, win.Scroll.Y + win.Scroll.Arrow));
        }
        for (int i = 0; i < choices.Length; i++)
        {
            int row = win.FirstChoice + i;
            if (!open || i >= win.ChoicesShown) { if (choices[i].State != null) Hide(choices[i]); continue; }
            var hit = new MarketHit(MarketSpot.Choice, row);
            string state = StateOf(hit, row == win.PickedIn(win.OpenList), win.RowTakes(win.OpenList, row));
            Show(choices[i], row == win.Marked ? "over" : state);
        }
        if (!open || !win.ListHasBar) { Hide(up); Hide(down); Hide(thumb); return; }
        Show(up, StateOf(new MarketHit(MarketSpot.ListUp), win.Enabled(new MarketHit(MarketSpot.ListUp))));
        Show(down, StateOf(new MarketHit(MarketSpot.ListDown), win.Enabled(new MarketHit(MarketSpot.ListDown))));
        if (win.ListScrolls) Show(thumb, StateOf(new MarketHit(MarketSpot.ListThumb))); else Hide(thumb);
    }

    void DrawChoice(Part p)
    {
        var (x, y, _) = win.ListPlace;
        double width = win.ChoiceWidth;
        var at = At(x, y + p.Index * BlackMarketWindow.ChoiceHeight);
        DrawPicture(p.Layer, ChoiceFace(pics, p.Frame, width), at);
        var t = Label(pics.Get(ListRow, p.Frame));
        DrawTextWithin(p.Layer, Within(t, t.Rect.Position.X, t.Rect.Position.Y, width - t.Rect.Position.X), Note(win.LabelOf(win.OpenList, win.FirstChoice + p.Index)), at, (float)width - t.Rect.Position.X - 4);
    }

    // ---- what the list says while it has no rows

    void DrawNotice()
    {
        notice.Clear(); wheel.Clear();
        string label = win.Notice switch { MarketNotice.Start => Notices[0], MarketNotice.Empty => Notices[1], MarketNotice.Own => Notices[2], MarketNotice.Loading => Notices[3], _ => null };
        if (label == null) return;
        DrawPicture(notice, NoticeFace(pics, label), NoticeAt);
        foreach (var t in pics.Get(Notice, pics.FrameOf(Notice, label)).Texts) DrawLabel(notice, t, Words(t.Initial), NoticeAt);
        if (win.Notice != MarketNotice.Loading) return;
        for (int f = 0; f < WheelFrames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(wheel.Id, WheelFrames / Fps, f / Fps, (f + 1) / Fps);
            DrawPicture(wheel, Wheel(pics, f), NoticeAt);
        }
    }
}
