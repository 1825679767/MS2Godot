using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The window that changes an item's bonus attributes, drawn without its movie's scripts: the enchant movie's own pictures, texts and
/// clips, stepped by <see cref="RemakeWindowState"/>. Only the panel's motion is stepped (<see cref="RemakeFilm"/>); at rest nothing runs.
/// </summary>
public sealed partial class RemakeCanvas : NativeWindowCanvas
{
    static readonly StringName NodeName = "RemakeCanvas";

    const string Head = "UIItemEnchantDialog_", Dialog = Head + "dialog", Info = Head + "remake_info", Sets = Head + "ani_remake/resultInfoRemake",
        Bag = Head + "itembag", Bar = Head + "scrollbar", Mark = Head + "slot_item_toggle/m_selected", Ingredient = Head + "slot_ingredient",
        Choice = Head + "btn_itemoption", Lock = Head + "btn_unlock", Button = "export_btn_type_b_168_54",
        BarUp = Bar + "/upArrow", BarDown = Bar + "/downArrow", BarThumb = Bar + "/thumb";

    /// <summary>The still frames: the ground with one tall bag (its later frame is cut in two for the catalysts), and the panel's blue.</summary>
    const int BackFrame = 0, TintFrame = 10;
    const int BagSlots = RemakeWindow.ShownSlots, ChosenSlot = BagSlots, OutcomeSlot = BagSlots + 1, FirstIngredient = BagSlots + 2,
        AllSlots = FirstIngredient + RemakeWindow.MostIngredients, MostLocks = 8;
    const float ThumbNatural = 25;
    static Vector2 At(double x, double y) => new((float)x, (float)y);

    static readonly Vector2 PanelAt = At(RemakeWindow.PanelX, RemakeWindow.PanelY), IconInSlot = new(7, 5), IngredientLight = new(8, 6),
        ListAt = At(RemakeWindow.ListX, RemakeWindow.ListY), SetsAt = At(RemakeWindow.BoxX, RemakeWindow.ListY), KeptAt = At(RemakeWindow.BoxX, RemakeWindow.KeptY);

    readonly RemakeWindowHost host;
    readonly RemakeWindow win;
    readonly RemakeFilm film;
    readonly BagSlotLook look = new();
    readonly DrawLayer[] slots = new DrawLayer[AllSlots], markLights = new DrawLayer[BagSlots], setTexts = new DrawLayer[2], setLights = new DrawLayer[2];
    readonly Part[] marks = new Part[BagSlots], bar = new Part[3], locks = new Part[MostLocks], sets = new Part[2];
    readonly string[] markOf = new string[BagSlots];

    DrawLayer back, listText, grounds, counts, boxText, setText, keptText;
    Part button;
    string buttonKey;
    double thumbHigh;

    public RemakeCanvas(RemakeWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(EnchantCanvas.Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        film = new RemakeFilm(this, pics, assets.Str, win);
        Name = NodeName;
    }

    // ---- pictures

    static NativePicture BackOf(NativePictures pics) => pics.Get(Dialog + "/m_bg2", BackFrame);
    /// <summary>The panel's blue, over the ground that the enchant pages share.</summary>
    static NativePicture TintOf(NativePictures pics) => pics.Get(Dialog + "/m_bg", TintFrame);
    static NativePicture Unnamed(NativePictures pics, string symbol, string key) => pics.Part(symbol, key, static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture LinesOf(NativePictures pics) => pics.Part(Info, "lines",
        static (n, _) => n is "m_itemName" or "m_remakeCount" or "m_saleDesc" or "m_remakeFee", 0, Transform2D.Identity);
    static NativePicture SetLinesOf(NativePictures pics) => pics.Part(Sets, "lines", static (n, _) => n is "m_desc" or "m_descBottom", 0, Transform2D.Identity);
    static NativePicture EmptyOf(NativePictures pics) => Only(pics, "export_slot", "m_defaultSlotBg");
    static NativePicture BoxOf(NativePictures pics) => Only(pics, Info + "/m_remakeOption", "stat");
    static PictureText SetField(NativePictures pics) => Only(pics, Choice, "textField").Texts[0];

    /// <summary>Names every picture the window draws, so that they are read ahead off the main thread.</summary>
    public static void Ask(NativePictures pics)
    {
        BackOf(pics); TintOf(pics); LinesOf(pics); SetLinesOf(pics); EmptyOf(pics); BoxOf(pics); SetField(pics);
        Unnamed(pics, Dialog, "sides"); Unnamed(pics, Bag, "back"); Unnamed(pics, Ingredient, "ground");
        Only(pics, Ingredient, "m_count");
        foreach (var s in BagSlotLook.Symbols) pics.Get(s, 0);
        foreach (var s in new[] { Button, BarUp, BarDown, BarThumb, Mark, Choice, Lock }) Rests(pics, s);
        pics.Get(Mark, 0);
        pics.Get(Clock, 1);
        RemakeFilm.Ask(pics);
    }

    // ---- layers

    protected override void Make()
    {
        back = NewLayer();
        film.Make(null, PanelAt);
        (slots[ChosenSlot], slots[OutcomeSlot]) = (film.Chosen, film.Outcome);
        MakeList(film.Grid);
        MakeSets(film.Sets);
        MakeBox(film.Final, Vector2.Zero, out keptText);
        DrawPicture(NewLayer(), Unnamed(pics, Dialog, "sides"), Vector2.Zero);
        button = NewPart(Button, 0, DrawButton);
        DrawPicture(NewLayer(), Unnamed(pics, Bag, "back"), At(RemakeWindow.BagX - 1, RemakeWindow.ItemsY - 1));
        for (int i = 0; i < BagSlots; i++) Put(slots[i] = NewLayer(), SlotAt(i));
        for (int i = 0; i < BagSlots; i++)
        {
            marks[i] = NewPart(Mark, i, DrawMark);
            markLights[i] = NewLayer(true);
        }
        bar[0] = NewPart(BarUp, 0, DrawPart);
        bar[1] = NewPart(BarDown, 0, DrawPart);
        bar[2] = NewPart(BarThumb, 0, DrawThumb);
        MakeGlow();
    }

    /// <summary>What is told of the chosen item, in the clip's own space.</summary>
    void MakeList(DrawLayer list)
    {
        listText = NewLayer(list);
        grounds = NewLayer(list);
        for (int i = 0; i < RemakeWindow.MostIngredients; i++) slots[FirstIngredient + i] = NewLayer(list);
        counts = NewLayer(list);
        MakeBox(list, At(RemakeWindow.BoxX, RemakeWindow.OptionY) - ListAt, out boxText);
        for (int i = 0; i < MostLocks; i++) locks[i] = NewPart(Lock, i, DrawPart, NewLayer(list));
    }

    /// <summary>A box that only shows: its ground, its text and the light that breathes over both.</summary>
    void MakeBox(DrawLayer inside, Vector2 at, out DrawLayer text)
    {
        var box = NewLayer(inside);
        Put(box, at);
        DrawPicture(NewLayer(box), BoxOf(pics), Vector2.Zero);
        text = NewLayer(box);
        film.MakeBoxLight(box);
    }

    void MakeSets(DrawLayer inside)
    {
        setText = NewLayer(inside);
        for (int i = 0; i < sets.Length; i++)
        {
            var box = NewLayer(inside);
            Put(box, At(0, RemakeWindow.SetTop(i) - RemakeWindow.ListY));
            sets[i] = NewPart(Choice, i, DrawSet, NewLayer(box));
            setTexts[i] = NewLayer(box);
            setLights[i] = NewLayer(box, true);
        }
    }

    static void Put(DrawLayer l, Vector2 at) => RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, at));
    void DrawPart(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), Vector2.Zero);

    /// <summary>The thumb is as long as the shown rows' share of the track.</summary>
    void DrawThumb(Part p) => DrawPicture(p.Layer,
        pics.Get(p.Symbol, p.Frame, Transform2D.Identity.Scaled(new Vector2(1, (float)win.ItemScroll.ThumbHeight / ThumbNatural))), Vector2.Zero);

    void DrawSet(Part p)
    {
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, Vector2.Zero);
        setLights[p.Index].Clear();
        DrawPicture(setLights[p.Index], pic, Vector2.Zero, true);
    }

    /// <summary>What moves a field so that its box begins at a place.</summary>
    static Vector2 To(PictureText t, double x, double y) => new Vector2((float)x, (float)y) - t.Rect.Position;
    static PictureText Field(NativePicture p, string name) => p.Texts.Find(t => t.Name == name);

    // ---- filling

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled)
        {
            DrawPicture(back, BackOf(pics), Vector2.Zero);
            DrawPicture(back, TintOf(pics), Vector2.Zero);
        }
        if ((d & RemakeDirty.Info) != 0)
        {
            DrawSlot(ChosenSlot);
            DrawSlot(OutcomeSlot);
            film.DrawResult();
            DrawChoice();
        }
        if ((d & (RemakeDirty.Info | RemakeDirty.Values)) != 0) DrawList();
        if ((d & (RemakeDirty.Info | RemakeDirty.Locks | RemakeDirty.Light)) != 0) ShowLocks();
        if ((d & (RemakeDirty.Info | RemakeDirty.Boxes | RemakeDirty.Light)) != 0) ShowSets();
        if ((d & (RemakeDirty.Info | RemakeDirty.Motion)) != 0) film.Step();
        if ((d & (RemakeDirty.Info | RemakeDirty.Items)) != 0) DrawBag();
        if ((d & (RemakeDirty.Items | RemakeDirty.ItemBar | RemakeDirty.Light)) != 0) DrawBar();
        if ((d & (RemakeDirty.Info | RemakeDirty.Button | RemakeDirty.Light)) != 0) ShowButton();
        if ((d & (RemakeDirty.Info | RemakeDirty.Items | RemakeDirty.Values | RemakeDirty.Light)) != 0) DrawGlow();
    }

    string StateOf(RemakePart part, int index = 0)
    {
        var hit = new RemakeHit(part, index);
        return !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Down(hit) ? "down" : "over";
    }

    void ShowButton()
    {
        bool renamed = buttonKey != win.ButtonKey;
        buttonKey = win.ButtonKey;
        string state = StateOf(RemakePart.Change);
        if (button.State != state) Show(button, state);
        else if (renamed) { button.Layer.Clear(); DrawButton(button); }
    }

    void DrawButton(Part p)
    {
        var at = At(RemakeWindow.ButtonX, RemakeWindow.ButtonY);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (pic.Texts.Count > 0 && buttonKey != null) DrawTextWithin(p.Layer, pic.Texts[0], assets.Str(buttonKey), at, EnchantCanvas.ButtonRoom);
    }

    // ---- slots

    static Vector2 SlotAt(int slot)
    {
        var (x, y) = RemakeWindow.SlotPlace(slot);
        return At(x, y);
    }

    string BindingAt(int slot) => slot switch
    {
        < BagSlots => win.ItemBinding(slot),
        ChosenSlot => win.BindingOf(new(RemakePart.Chosen)),
        OutcomeSlot => win.BindingOf(new(RemakePart.Outcome)),
        _ => win.BindingOf(new(RemakePart.Ingredient, slot - FirstIngredient)),
    };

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

    void DrawBag()
    {
        for (int i = 0; i < BagSlots; i++)
        {
            DrawSlot(i);
            string binding = BindingAt(i);
            if (binding != markOf[i]) { Hide(marks[i]); markLights[i].Clear(); markOf[i] = binding; }
            if (binding != null && EnchantWindowState.UidOf(binding) == win.Marked) { if (marks[i].State != "selected") Show(marks[i], "selected"); }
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

    void DrawBar()
    {
        var scroll = win.ItemScroll;
        Put(bar[0].Layer, At(scroll.X, scroll.Y));
        Put(bar[1].Layer, At(scroll.X, scroll.Y + scroll.Arrow + scroll.Track));
        Put(bar[2].Layer, At(scroll.X, scroll.ThumbY));
        if (StateOf(RemakePart.ItemUp) is var u && bar[0].State != u) Show(bar[0], u);
        if (StateOf(RemakePart.ItemDown) is var w && bar[1].State != w) Show(bar[1], w);
        if (scroll.Last == 0) Hide(bar[2]);
        else if (thumbHigh != scroll.ThumbHeight && bar[2].State != null) { bar[2].Layer.Clear(); DrawThumb(bar[2]); }
        thumbHigh = scroll.ThumbHeight;
        if (scroll.Last > 0 && (scroll.Dragging ? "down" : StateOf(RemakePart.ItemThumb)) is var t && bar[2].State != t) Show(bar[2], t);
    }

    void DrawGlow()
    {
        var h = win.Hover;
        int slot = h.Part switch
        {
            RemakePart.Item => h.Index - win.ItemScroll.First * RemakeWindow.Columns,
            RemakePart.Chosen => ChosenSlot,
            RemakePart.Outcome => OutcomeSlot,
            RemakePart.Ingredient => FirstIngredient + h.Index,
            _ => -1,
        };
        var (x, y) = slot < 0 ? (0, 0) : win.PlaceOf(h);
        GlowOn(slot, At(x, y));
    }

    // ---- the chosen item

    void DrawList()
    {
        listText.Clear();
        grounds.Clear();
        counts.Clear();
        boxText.Clear();
        var info = win.Shown;
        for (int n = 0; n < RemakeWindow.MostIngredients; n++)
        {
            int slot = FirstIngredient + n;
            if (info?.Ingredients is not { } l || n >= l.Count) { slots[slot].Clear(); continue; }
            var at = At(RemakeWindow.IngredientX(n), RemakeWindow.IngredientY) - ListAt - IngredientLight;
            DrawPicture(grounds, Unnamed(pics, Ingredient, "ground"), at);
            Put(slots[slot], at + IconInSlot);
            DrawSlot(slot);
            var count = Only(pics, Ingredient, "m_count").Texts[0];
            DrawRich(counts, count, l[n].Count ?? "", To(count, 0, 70) + at);
        }
        if (info == null) return;
        var lines = LinesOf(pics);
        if (Field(lines, "m_itemName") is { } name) DrawRich(listText, name, info.ItemName ?? "", To(name, 4, 0));
        if (Field(lines, "m_remakeCount") is { } times) DrawText(listText, times, info.Count ?? "", To(times, 4, 25));
        if (Field(lines, "m_remakeFee") is { } fee && !string.IsNullOrEmpty(info.Fee)) DrawRich(listText, fee, info.Fee, To(fee, 0, 205));
        if (Field(lines, "m_saleDesc") is { } sale && !string.IsNullOrEmpty(info.SaleDesc)) DrawRich(listText, Taller(sale, 10), info.SaleDesc, To(sale, 4, 348), shrinks: true);
        var (first, step) = DrawRows(boxText, info.Option, info.OptionCount);
        win.RowsDrawn(first + step, step);
    }

    /// <summary>The attributes in a box. The movie cuts a fourth one off; here the rows stand a little higher then. Returns the middle
    /// of the first row, the title's, from the field's top and the way from row to row.</summary>
    (float First, float Step) DrawRows(DrawLayer l, string html, uint options)
    {
        var field = SetField(pics);
        float raise = (float)RemakeWindow.Raised(options);
        return DrawLines(l, field with { Rect = new Rect2(field.Rect.Position, field.Rect.Size + new Vector2(0, raise)) }, html, (int)options + 1, new Vector2(0, -raise));
    }

    void ShowLocks()
    {
        int shown = win.HasLocks ? (int)Math.Min(win.Shown.OptionCount, MostLocks) : 0;
        for (int i = 0; i < MostLocks; i++)
        {
            if (i >= shown) { if (locks[i].State != null) Hide(locks[i]); continue; }
            var (x, y) = win.LockPlace(i);
            Put(locks[i].Layer, At(x, y) - ListAt);
            string state = StateOf(RemakePart.Lock, i);
            if (win.Locked == i) state = "selected_" + state;
            if (locks[i].State != state) Show(locks[i], state);
        }
    }

    // ---- the two sets

    void DrawChoice()
    {
        setText.Clear();
        keptText.Clear();
        foreach (var l in setTexts) l.Clear();
        if (win.Kept is { } kept) DrawRows(keptText, kept.Text, kept.OptionCount);
        if (win.Outcome is not { } o) return;
        DrawRows(setTexts[0], o.Before, o.BeforeCount);
        DrawRows(setTexts[1], o.After, o.AfterCount);
        var lines = SetLinesOf(pics);
        if (Field(lines, "m_desc") is { } top) DrawRich(setText, top, assets.Str("$s_itemremake_desc_top_select"), Vector2.Zero, shrinks: true);
        if (Field(lines, "m_descBottom") is { } bottom) DrawRich(setText, bottom, assets.Str("$s_itemremake_desc_bottom_warning"), Vector2.Zero, middle: true, shrinks: true);
    }

    void ShowSets()
    {
        for (int i = 0; i < sets.Length; i++)
        {
            string state = win.Outcome == null ? "up" : StateOf(RemakePart.Set, i);
            if (win.Outcome != null && win.Selected == i) state = "selected_" + state;
            if (sets[i].State != state) Show(sets[i], state);
        }
    }
}
