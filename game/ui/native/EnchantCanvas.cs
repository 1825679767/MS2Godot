using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The enchant window (Ophelia's and Peachy's) drawn without its movie's scripts: the movie's own pictures, texts and clips, stepped by
/// <see cref="EnchantWindowState"/>. What stands still or loops costs nothing: loops are slices the renderer plays; only the
/// panel's motion and the result's film are stepped here (<see cref="EnchantFilm"/>).
/// </summary>
public sealed partial class EnchantCanvas : NativeWindowCanvas
{
    public const string Movie = "uiitemenchantdialog";
    static readonly StringName NodeName = "EnchantCanvas";

    const string Head = "UIItemEnchantDialog_", Dialog = Head + "dialog", Info = Head + "enchant_info",
        Bags = Head + "movie_itembag_reformation", Half = Head + "itembag_half", Bar = Head + "scrollbar", Toggle = Head + "slot_item_toggle",
        Mark = Toggle + "/m_selected", Ingredient = Head + "slot_ingredient", Equip = Head + "slot_equip_ingredient", Option = Head + "option",
        Gauge = Head + "enchantExpGauge", FailStack = Head + "enchantFailStack", Plus = Head + "btn_plus", Minus = Head + "btn_minus",
        Button = "export_btn_type_b_168_54", InfoButton = "export_btn_info",
        BarUp = Bar + "/upArrow", BarDown = Bar + "/downArrow", BarThumb = Bar + "/thumb";

    /// <summary>The window's still frame: the panel's second shape is the enchant's.</summary>
    const int BackFrame = 19;
    const int BagSlots = 2 * EnchantWindow.ShownSlots, ChosenSlot = BagSlots, OutcomeSlot = BagSlots + 1, EquipSlot = BagSlots + 2, FirstIngredient = BagSlots + 3,
        MostIngredients = 3, AllSlots = FirstIngredient + MostIngredients;
    static Vector2 At(double x, double y) => new((float)x, (float)y);

    static readonly Vector2 PanelAt = At(EnchantWindow.PanelX, EnchantWindow.PanelY), GaugeAt = new(20, 36), GaugeIn = new(2, 2),
        IngredientLight = new(8, 6), EquipLightAt = new(-8, -10), IconInSlot = new(7, 5);

    readonly EnchantWindowHost host;
    readonly EnchantWindow win;
    readonly EnchantFilm film;
    readonly BagSlotLook look = new();
    readonly DrawLayer[] slots = new DrawLayer[AllSlots];
    readonly Part[] marks = new Part[BagSlots];
    readonly DrawLayer[] markLights = new DrawLayer[BagSlots];
    readonly string[] markOf = new string[BagSlots];

    DrawLayer back, grounds, listGround, listText, stackText, gaugeBack, gaugeFill, gaugeEffect;
    Part button, bagInfo, stackUp, stackDown, stackInfo;
    readonly Part[] itemBar = new Part[3], catalystBar = new Part[3];
    string buttonKey;

    public EnchantCanvas(EnchantWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        film = new EnchantFilm(this, pics, assets.Str, win);
        Name = NodeName;
    }

    // ---- pictures

    static NativePicture BackOf(NativePictures pics) => pics.Get(Dialog + "/m_bg2", BackFrame);
    static NativePicture SidesOf(NativePictures pics) => pics.Part(Dialog, "sides", static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture HalfOf(NativePictures pics) => pics.Part(Half, "back", static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture GroundOf(NativePictures pics) => pics.Part(Ingredient, "ground", static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture LinesOf(NativePictures pics, int frame) => pics.Part(Info, "lines",
        static (n, _) => n is "m_itemName" or "m_prop" or "m_successDesc" or "m_saleDesc" or "m_enchantFee", frame, Transform2D.Identity);
    static NativePicture EmptyOf(NativePictures pics) => Only(pics, "export_slot", "m_defaultSlotBg");
    static NativePicture GaugeBackOf(NativePictures pics) => pics.Part(Gauge, "back", static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture GaugeBarOf(NativePictures pics) => Only(pics, Gauge + "/m_gauge", "m_slideBg");

    static int FrameOf(EnchantInfo i) => i.Frame switch { EnchantInfo.GaugeFrame => 0, EnchantInfo.FailStackFrame => 10, _ => 20 };

    /// <summary>Names every picture the window draws, so that they are read ahead off the main thread.</summary>
    public static void Ask(NativePictures pics)
    {
        BackOf(pics); SidesOf(pics); HalfOf(pics); GroundOf(pics); GaugeBackOf(pics); GaugeBarOf(pics); EmptyOf(pics);
        for (int f = 0; f <= 20; f += 10) LinesOf(pics, f);
        Only(pics, Bags, "title");
        Only(pics, Ingredient, "m_count"); Only(pics, Equip, "m_count");
        Only(pics, Gauge + "/m_gauge", "m_bgText"); Only(pics, Gauge + "/m_gauge", "m_mainText");
        Only(pics, FailStack, "m_desc"); Only(pics, FailStack, "m_count");
        pics.Get(Option);
        foreach (var s in BagSlotLook.Symbols) pics.Get(s, 0);
        foreach (var s in new[] { Button, InfoButton, BarUp, BarDown, BarThumb, Plus, Minus, Mark }) Rests(pics, s);
        pics.Get(Mark, 0);
        pics.Get(Clock, 1);
        pics.Sweep(Equip + "/*");
        pics.Sweep(Gauge + "/m_effect", added: true);
        EnchantFilm.Ask(pics);
    }

    // ---- layers

    protected override void Make()
    {
        back = NewLayer();
        film.Make(null, PanelAt);
        (slots[ChosenSlot], slots[OutcomeSlot]) = (film.Chosen, film.Outcome);
        grid = NewLayer(film.Grid);
        MakeList(film.Grid);
        var sides = NewLayer();
        DrawPicture(sides, SidesOf(pics), Vector2.Zero);
        button = NewPart(Button, 0, DrawButton);
        var bags = NewLayer();
        DrawPicture(bags, HalfOf(pics), At(EnchantWindow.BagX - 1, EnchantWindow.ItemsY - 1));
        DrawPicture(bags, HalfOf(pics), At(EnchantWindow.BagX - 1, EnchantWindow.CatalystsY - 1));
        grounds = NewLayer();
        bagInfo = NewPart(InfoButton, 0, DrawPart);
        for (int i = 0; i < BagSlots; i++) slots[i] = NewLayer();
        for (int i = 0; i < BagSlots; i++)
        {
            marks[i] = NewPart(Mark, i, DrawMark);
            markLights[i] = NewLayer(true);
        }
        MakeBar(itemBar);
        MakeBar(catalystBar);
        for (int i = 0; i < BagSlots; i++) Put(slots[i], SlotAt(i));
        MakeGlow();
    }

    void MakeBar(Part[] bar)
    {
        bar[0] = NewPart(BarUp, 0, DrawPart);
        bar[1] = NewPart(BarDown, 0, DrawPart);
        bar[2] = NewPart(BarThumb, ReferenceEquals(bar, catalystBar) ? 1 : 0, DrawThumb);
    }

    /// <summary>The list under the panel's motion: everything told of the chosen item. Its layers stand in the clip's own space.</summary>
    void MakeList(DrawLayer list)
    {
        listGround = NewLayer(list);
        listText = NewLayer(list);
        for (int i = 0; i < MostIngredients; i++) slots[FirstIngredient + i] = NewLayer(list);
        slots[EquipSlot] = NewLayer(list);
        equipLight = NewLayer(list);
        pics.Sweep(Equip + "/*").Draw(equipLight, EquipLightAt);
        counts = NewLayer(list);
        gaugeBack = NewLayer(list);
        gaugeFill = NewLayer(list);
        gaugeEffect = NewLayer(list, true);
        Put(gaugeBack, GaugeAt);
        Put(gaugeFill, GaugeAt + GaugeIn);
        Put(gaugeEffect, GaugeAt + new Vector2(-7, -7));
        stackText = NewLayer(list);
        stackInfo = NewPart(InfoButton, 1, DrawPart, NewLayer(list));
        stackUp = NewPart(Plus, 0, DrawPart, NewLayer(list));
        stackDown = NewPart(Minus, 0, DrawPart, NewLayer(list));
    }
    DrawLayer grid, equipLight, counts;

    static void Put(DrawLayer l, Vector2 at) => RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, at));
    void DrawPart(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), Vector2.Zero);

    /// <summary>The thumb is as long as the shown rows' share of the track.</summary>
    void DrawThumb(Part p)
    {
        float high = (float)(p.Index == 1 ? win.CatalystScroll : win.ItemScroll).ThumbHeight;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Transform2D.Identity.Scaled(new Vector2(1, high / ThumbNatural))), Vector2.Zero);
    }

    void DrawBack()
    {
        DrawPicture(back, BackOf(pics), Vector2.Zero);
        var title = Only(pics, Bags, "title").Texts[0];
        string words = assets.Str("$s_enchant_equip_ingredient_title");
        DrawText(grounds, title, words, To(title, EnchantWindow.TitleX, EnchantWindow.TitleY));
        win.BagInfoX = EnchantWindow.TitleX + TextPainter.Gutter + DrawnWidth(title, words) + InfoGap;
        Put(bagInfo.Layer, new Vector2((float)win.BagInfoX, (float)EnchantWindow.BagInfoY));
    }

    /// <summary>What moves a field so that its box begins at a place.</summary>
    static Vector2 To(PictureText t, double x, double y) => new Vector2((float)x, (float)y) - t.Rect.Position;
    static PictureText Field(NativePicture p, string name) => p.Texts.Find(t => t.Name == name);

    // ---- filling

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled) DrawBack();
        if ((d & EnchantDirty.Result) != 0) { DrawSlot(OutcomeSlot); film.DrawResult(); }
        if ((d & EnchantDirty.Info) != 0) DrawSlot(ChosenSlot);
        if ((d & (EnchantDirty.Info | EnchantDirty.Values)) != 0) DrawList();
        if ((d & (EnchantDirty.Info | EnchantDirty.Values | EnchantDirty.Catalysts)) != 0) DrawIngredients();
        if ((d & (EnchantDirty.Info | EnchantDirty.Stack)) != 0) DrawStack();
        if ((d & (EnchantDirty.Info | EnchantDirty.Gauge)) != 0) DrawGauge();
        if ((d & (EnchantDirty.Motion | EnchantDirty.Info | EnchantDirty.Result)) != 0) film.Step();
        if ((d & EnchantDirty.Items) != 0) DrawBag(false);
        if ((d & EnchantDirty.Catalysts) != 0) DrawBag(true);
        if ((d & (EnchantDirty.Items | EnchantDirty.ItemBar)) != 0) DrawBar(itemBar, win.ItemScroll, EnchantPart.ItemUp, EnchantPart.ItemDown, EnchantPart.ItemThumb);
        if ((d & (EnchantDirty.Catalysts | EnchantDirty.CatalystBar)) != 0) DrawBar(catalystBar, win.CatalystScroll, EnchantPart.CatalystUp, EnchantPart.CatalystDown, EnchantPart.CatalystThumb);
        if ((d & EnchantDirty.BagInfo) != 0) Show(bagInfo, StateOf(EnchantPart.BagInfo));
        if ((d & (EnchantDirty.Button | EnchantDirty.Info | EnchantDirty.Result)) != 0) ShowButton();
        if ((d & (EnchantDirty.Light | EnchantDirty.Items | EnchantDirty.Catalysts | EnchantDirty.Info | EnchantDirty.Result)) != 0) DrawGlow();
    }

    string StateOf(EnchantPart part)
    {
        var hit = new EnchantHit(part);
        return !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Down == hit ? "down" : "over";
    }

    void ShowButton()
    {
        bool renamed = buttonKey != win.ButtonKey;
        buttonKey = win.ButtonKey;
        string state = StateOf(EnchantPart.Enchant);
        if (button.State != state) Show(button, state);
        else if (renamed) { button.Layer.Clear(); DrawButton(button); }
    }

    void DrawButton(Part p)
    {
        var at = At(EnchantWindow.ButtonX, EnchantWindow.ButtonY);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (pic.Texts.Count > 0 && buttonKey != null) DrawTextWithin(p.Layer, pic.Texts[0], assets.Str(buttonKey), at, EnchantCanvas.ButtonRoom);
    }

    // ---- slots

    string BindingAt(int slot) => slot switch
    {
        < EnchantWindow.ShownSlots => win.ItemBinding(slot),
        < BagSlots => win.CatalystBinding(slot - EnchantWindow.ShownSlots),
        ChosenSlot => win.Shown?.EnchantItem,
        OutcomeSlot => win.Outcome?.Binding,
        EquipSlot => win.Shown?.EquipIngredient?.Binding,
        _ => win.Shown?.Ingredients is { } l && slot - FirstIngredient < l.Count ? l[slot - FirstIngredient].Binding : null,
    };

    static Vector2 SlotAt(int bagSlot)
    {
        bool catalysts = bagSlot >= EnchantWindow.ShownSlots;
        var (x, y) = EnchantWindow.SlotPlace(catalysts, catalysts ? bagSlot - EnchantWindow.ShownSlots : bagSlot);
        return new Vector2((float)x, (float)y);
    }

    protected override void DrawSlot(int slot)
    {
        if (BindingAt(slot) is { } binding) win.Read(binding, look);
        else if (slot == ChosenSlot)
        {
            slots[slot].Clear();
            DrawPicture(slots[slot], EmptyOf(pics), Vector2.Zero);
            return;
        }
        else look.Clear();
        DrawSlotLook(slots[slot], slot, look, false);
    }

    void DrawBag(bool catalysts)
    {
        int first = catalysts ? EnchantWindow.ShownSlots : 0;
        for (int i = first; i < first + EnchantWindow.ShownSlots; i++)
        {
            DrawSlot(i);
            string binding = BindingAt(i);
            if (binding != markOf[i]) { Hide(marks[i]); markLights[i].Clear(); markOf[i] = binding; }
            bool on = binding != null && EnchantWindowState.UidOf(binding) is var uid && (catalysts ? win.IsPut(uid) : win.Marked == uid);
            if (on) { if (marks[i].State != "selected") Show(marks[i], "selected"); }
            else if (marks[i].State == "selected") Show(marks[i], "released");
        }
    }

    void DrawMark(Part p)
    {
        var at = SlotAt(p.Index) - Vector2.One;
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        markLights[p.Index].Clear();
        DrawPicture(markLights[p.Index], pic, at, true);
    }

    void DrawBar(Part[] bar, ListScroll scroll, EnchantPart up, EnchantPart down, EnchantPart thumb)
    {
        Put(bar[0].Layer, new Vector2((float)scroll.X, (float)scroll.Y));
        Put(bar[1].Layer, new Vector2((float)scroll.X, (float)(scroll.Y + scroll.Arrow + scroll.Track)));
        Put(bar[2].Layer, new Vector2((float)scroll.X, (float)scroll.ThumbY));
        if (StateOf(up) is var u && bar[0].State != u) Show(bar[0], u);
        if (StateOf(down) is var w && bar[1].State != w) Show(bar[1], w);
        ref double high = ref thumbHigh[bar[2].Index];
        if (scroll.Last == 0) Hide(bar[2]);
        else if (high != scroll.ThumbHeight && bar[2].State != null) { bar[2].Layer.Clear(); DrawThumb(bar[2]); }
        high = scroll.ThumbHeight;
        if (scroll.Last > 0 && (scroll.Dragging ? "down" : StateOf(thumb)) is var t && bar[2].State != t) Show(bar[2], t);
    }

    void DrawGlow()
    {
        var h = win.Hover;
        int slot = h.Part switch
        {
            EnchantPart.Item => h.Index - win.ItemScroll.First * EnchantWindow.Columns,
            EnchantPart.Catalyst => EnchantWindow.ShownSlots + h.Index - win.CatalystScroll.First * EnchantWindow.Columns,
            EnchantPart.Chosen => ChosenSlot,
            EnchantPart.Outcome => OutcomeSlot,
            EnchantPart.Equip => EquipSlot,
            EnchantPart.Ingredient => FirstIngredient + h.Index,
            _ => -1,
        };
        var at = slot switch
        {
            < 0 => Vector2.Zero,
            < BagSlots => SlotAt(slot),
            ChosenSlot => At(EnchantWindow.ChosenX, EnchantWindow.ChosenY),
            OutcomeSlot => At(EnchantWindow.ChosenX, EnchantWindow.EmptyY),
            _ => At(EnchantWindow.ListX, EnchantWindow.ListY) + InList(slot) + IngredientLight,
        };
        GlowOn(slot, at);
    }

    // ---- the list

    Vector2 InList(int slot) => new((float)(slot == EquipSlot ? win.Rows.EquipX : win.Rows.IngredientX(slot - FirstIngredient)), (float)win.Rows.Slots);

    void DrawList()
    {
        listText.Clear();
        listGround.Clear();
        if (win.Shown is not { } i) return;
        var lines = LinesOf(pics, FrameOf(i));
        if (Field(lines, "m_successDesc") is { } line && Field(lines, "m_saleDesc") is { } off)
            win.SetLines(BlockOf(line, assets.Str("$s_enchant_success_desc")).Height, string.IsNullOrEmpty(i.SaleDesc) ? 0 : BlockOf(off, i.SaleDesc).Height);
        if (Field(lines, "m_prop") is { } chance) win.ChanceHeight = string.IsNullOrEmpty(i.Prop) ? 0 : BlockOf(chance, i.Prop).Height;
        var rows = win.Rows;
        if (Field(lines, "m_itemName") is { } name) DrawRich(listText, name, i.ItemName ?? "", To(name, 4, rows.Name));
        if (Field(lines, "m_prop") is { } prop) DrawRich(listText, prop, i.Prop ?? "", To(prop, 4, rows.Prop));
        if (Field(lines, "m_enchantFee") is { } fee && !string.IsNullOrEmpty(i.Fee)) DrawRich(listText, fee, i.Fee, To(fee, 0, rows.Fee));
        if (Field(lines, "m_successDesc") is { } success) DrawText(listText, success, assets.Str("$s_enchant_success_desc"), To(success, 4, rows.Success));
        if (Field(lines, "m_saleDesc") is { } sale && !string.IsNullOrEmpty(i.SaleDesc)) DrawRich(listText, Taller(sale, 10), i.SaleDesc, To(sale, 4, rows.Sale), shrinks: true);
        var row = pics.Get(Option);
        for (int n = 0; n < rows.OptionCount; n++)
        {
            var o = i.Options[n];
            var at = new Vector2(13, (float)(rows.Options + n * rows.OptionStep));
            DrawPicture(listGround, row, at);
            if (Field(row, "textField") is { } what) DrawText(listText, what, o.Name ?? "", at);
            if (Field(row, "prevStat") is { } before) DrawText(listText, before, o.Before ?? "", at);
            if (Field(row, "afterStat") is { } after) DrawText(listText, after, o.After ?? "", at);
        }
    }

    void DrawIngredients()
    {
        counts.Clear();
        grid.Clear();
        var info = win.Shown;
        RenderingServer.CanvasItemSetVisible(equipLight.Id, info?.EquipIngredient != null);
        for (int slot = EquipSlot; slot < AllSlots; slot++)
        {
            var line = slot == EquipSlot ? info?.EquipIngredient : info?.Ingredients is { } l && slot - FirstIngredient < l.Count ? l[slot - FirstIngredient] : null;
            if (line == null) { slots[slot].Clear(); continue; }
            var at = InList(slot);
            DrawPicture(grid, GroundOf(pics), at);
            Put(slots[slot], at + IconInSlot);
            if (slot == EquipSlot) Put(equipLight, at);
            DrawSlot(slot);
            var count = Only(pics, slot == EquipSlot ? Equip : Ingredient, "m_count").Texts[0];
            DrawRich(counts, count, line.Count ?? "", To(count, 0, 70) + at);
        }
    }

    void DrawStack()
    {
        stackText.Clear();
        bool on = win.HasStack;
        foreach (var p in new[] { stackInfo, stackUp, stackDown }) if (!on) Hide(p);
        if (!on) return;
        var at = new Vector2((float)EnchantWindow.StackX, (float)win.Rows.Stack);
        var (desc, count) = (Only(pics, FailStack, "m_desc").Texts[0], Only(pics, FailStack, "m_count").Texts[0]);
        string words = assets.Str("$s_enchant_fail_stack_point");
        DrawText(stackText, desc, words, To(desc, 0, 1) + at);
        win.StackInfoX = (desc.Rect.Size.X - DrawnWidth(desc, words)) / 2 - EnchantWindow.InfoSize;
        var (now, most) = win.Shown.FailStack ?? (0, 0);
        DrawText(stackText, count, $"({now}/{most})", To(count, 95.3, 31.5) + at);
        Put(stackInfo.Layer, at + new Vector2((float)win.StackInfoX, 0));
        Put(stackUp.Layer, at + At(EnchantWindow.StackUpX, EnchantWindow.StackButtonY));
        Put(stackDown.Layer, at + At(EnchantWindow.StackDownX, EnchantWindow.StackButtonY));
        if (StateOf(EnchantPart.StackInfo) is var i && stackInfo.State != i) Show(stackInfo, i);
        if (StateOf(EnchantPart.StackUp) is var u && stackUp.State != u) Show(stackUp, u);
        if (StateOf(EnchantPart.StackDown) is var d && stackDown.State != d) Show(stackDown, d);
    }

    void DrawGauge()
    {
        gaugeBack.Clear();
        gaugeFill.Clear();
        gaugeEffect.Clear();
        if (!win.HasGauge) return;
        DrawPicture(gaugeBack, GaugeBackOf(pics), Vector2.Zero);
        string text = win.Shown.ExpText ?? "";
        var (under, over) = (Only(pics, Gauge + "/m_gauge", "m_bgText").Texts[0], Only(pics, Gauge + "/m_gauge", "m_mainText").Texts[0]);
        DrawText(gaugeBack, under, text, To(under, 0, 1) + GaugeIn);
        // the bar and the dark copy of its text show as far as the gauge is full
        float full = Math.Clamp((win.Shown.ExpPercent ?? 0) / 100f, 0, 1);
        RenderingServer.CanvasItemSetVisible(gaugeFill.Id, full > 0);
        RenderingServer.CanvasItemSetCustomRect(gaugeFill.Id, true, new Rect2(0, 0, GaugeWidth * full, GaugeHeight));
        RenderingServer.CanvasItemSetClip(gaugeFill.Id, true);
        DrawPicture(gaugeFill, GaugeBarOf(pics), Vector2.Zero);
        DrawText(gaugeFill, over, text, To(over, 0, 1));
        if (win.ChargeFrame > 0) pics.Sweep(Gauge + "/m_effect", added: true).DrawFrame(gaugeEffect, win.ChargeFrame);
    }
    readonly double[] thumbHigh = new double[2];
    const float ThumbNatural = 25, InfoGap = 2.6f;
    /// <summary>How wide the words on the large button may be: they keep clear of its rim.</summary>
    internal const float ButtonRoom = (float)EnchantWindow.ButtonWidth - 28;
    const float GaugeWidth = 318.5f, GaugeHeight = 22;
}
