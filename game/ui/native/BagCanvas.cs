using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The bag window drawn natively: one node that owns the canvas items of <see cref="BagWindowHost"/>'s window. A canvas item is
/// filled again only when the window marks the part it shows; nothing runs while nothing changes. The pictures are the player's
/// own movie symbols (<see cref="NativePictures"/>), drawn straight from the atlas pages.
/// </summary>
public sealed partial class BagCanvas : Node2D, INativeContent
{
    const string Dialog = "inven_dialog", Tab = "inven_renderer_category", Field = "inven_textinput_autocomplete", Row = "export_renderer_dropdown";
    const string Up = "export_scroll/upArrow", Down = "export_scroll/downArrow", Thumb = "export_scroll/thumb";
    const string Expand = "UIInventoryDialog_fla.effInfoTopMC02_25", SlotOver = "export_slot_over", Efc = "export_dialog_efc", Clock = "export_slot/m_cooldown";
    /// <summary>The frames of a state's animation run at the movies' speed.</summary>
    const double Fps = BagWindowHost.Fps;
    const int PulseFrames = 80;

    /// <summary>The button names of the window's symbols that are not called like the button.</summary>
    static readonly Dictionary<string, string> ButtonSymbols = new()
    {
        ["m_itemEnchant"] = "inven_btn_enchant", ["m_itemRemakeOption"] = "inven_btn_itemremakeoption", ["m_itemSocketAndGem"] = "inven_btn_itemsocket",
        ["m_itemMerge"] = "inven_btn_transcend", ["m_itemBreak"] = "inven_btn_itembreak", ["m_itemLock"] = "inven_btn_itemlock",
        ["m_openBank"] = "inven_btn_openbank", ["m_itemEnchantTransform"] = "inven_btn_enchanttransform", ["m_slotExpand"] = "inven_btn_slotexpand",
        ["m_range"] = "inven_btn_range", ["m_itemOption"] = "inven_btn_itemreoption", ["m_unlimitedEnchant"] = "inven_btn_unlimited_enchant",
    };

    /// <summary>A canvas item, and what its commands draw with (the server keeps textures by id only).</summary>
    sealed class Layer
    {
        public Rid Id;
        public readonly List<Texture2D> Pages = new();
        readonly List<Rid> cuts = new();
        int cutsUsed;

        public void Clear()
        {
            RenderingServer.CanvasItemClear(Id);
            for (int i = 0; i < cutsUsed; i++) RenderingServer.CanvasItemClear(cuts[i]);
            cutsUsed = 0;
            Pages.Clear();
        }

        /// <summary>A canvas item over this layer that shows only what lies in <paramref name="rect"/>, until the next Clear.</summary>
        public Rid Cut(Rect2 rect)
        {
            if (cutsUsed == cuts.Count)
            {
                var id = RenderingServer.CanvasItemCreate();
                RenderingServer.CanvasItemSetParent(id, Id);
                cuts.Add(id);
            }
            RenderingServer.CanvasItemSetCustomRect(cuts[cutsUsed], true, rect);
            RenderingServer.CanvasItemSetClip(cuts[cutsUsed], true);      // clearing an item takes its clip away
            return cuts[cutsUsed++];
        }

        public void Free()
        {
            foreach (var id in cuts) RenderingServer.FreeRid(id);
            RenderingServer.FreeRid(Id);
        }
    }

    /// <summary>A part with states: the animation of its state runs from the state's label to the frame it rests at.</summary>
    sealed class Part
    {
        public Layer Layer;
        public Action<Part> Draw;
        public string Symbol, State;
        public int Index, First, Rest, Frame;
        public double Time;
        public bool Runs;
    }

    static readonly StringName NodeName = "BagCanvas";
    readonly BagWindowHost host;
    readonly BagWindow win;
    readonly UiAssets assets;
    readonly NativeWindowArt art;
    readonly NativePictures pics;
    readonly TextPainter text;
    readonly Func<string, Texture2D> image;
    readonly List<Layer> layers = new();
    readonly List<Part> running = new();
    readonly Dictionary<PaintStyle, PaintStyle> grown = new();      // the styles at a larger text size option

    Layer back, sweep, front, grounds, clocks, glow, glowAdd, texts, expand, expandAdd, search, searchAdd, candidates;
    readonly Layer[] slots = new Layer[BagWindow.ShownSlots];
    readonly List<Part> tabs = new();
    Part[] buttons;
    Part scrollUp, scrollDown, thumb, close, go;
    Part[] rows;
    Part candidateUp, candidateDown, candidateThumb;
    CanvasItemMaterial add;
    int glowSlot = -1, groundsShown = -1, expandPlays, expandFrame = -1, glowFrame = -1, textPercent;
    double glowTime, expandTime;
    bool filled;

    Action<string> missing;

    /// <summary><paramref name="missing"/> hears once, after the frame, of a picture the player's UI packs do not have.</summary>
    public BagCanvas(BagWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
    {
        this.missing = missing;
        (this.host, win, this.assets, this.image) = (host, host.Window, assets, image);
        this.art = art;
        (pics, text) = (art.Pictures, art.Text);
        Name = NodeName;
        art.Script ??= GetScript().AsGodotObject();
    }

    // ---- life

    public override void _EnterTree()
    {
        if (back != null) return;
        add = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        back = NewLayer(); sweep = NewLayer(true); front = NewLayer();
        buttons = new Part[win.Buttons.Length];
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(ButtonSymbols[win.Buttons[i].Name], i, DrawButton);
        tabLayerAt = layers.Count;
        for (int i = 0; i < TabLayers; i++) NewLayer();
        grounds = NewLayer();
        // the newer movie has the slots in a list of its own, which hangs a pixel lower while it has nothing to scroll
        if (pics.PlaceOf(Dialog, "m_item1") is { } first) win.PlaceSlots(first.X, first.Y);
        else if (pics.PlaceOf(Dialog, "m_itemBag") is { } list) win.PlaceSlots(list.X, list.Y, 1);
        else pics.Fail(Dialog + ": no slots");
        for (int i = 0; i < slots.Length; i++) slots[i] = NewLayer();
        clocks = NewLayer(); glow = NewLayer(); glowAdd = NewLayer(true);
        scrollUp = NewPart(Up, 0, DrawPlain); scrollDown = NewPart(Down, 0, DrawPlain); thumb = NewPart(Thumb, 0, DrawPlain);
        texts = NewLayer(); expand = NewLayer(); expandAdd = NewLayer(true);
        close = NewPart("export_btn_exit", 0, DrawPlain);
        search = NewLayer(); searchAdd = NewLayer(true); go = NewPart("export_btn_search", 0, DrawPlain);
        candidates = NewLayer();
        rows = new Part[BagWindow.ShownCandidates];
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawCandidate);
        candidateUp = NewPart(Up, 1, DrawPlain); candidateDown = NewPart(Down, 1, DrawPlain); candidateThumb = NewPart(Thumb, 1, DrawPlain);
        win.Changed = Wake;
        SetNotifyTransform(true);
        expandPlays = win.ExpandPlays;
        textPercent = Settings.TextSize;
        text.SetScale(ScreenScale());
        win.MarkAll();
        Flush();
        filled = true;
        art.EndReads();
        TellMissing();
    }

    /// <summary>A picture the data lacks was found only when it was drawn: the owner hears of it once, after this frame's work.</summary>
    void TellMissing()
    {
        if (missing == null || pics.Broken == null) return;
        var (tell, what) = (missing, pics.Broken);
        missing = null;
        Callable.From(() => tell(what)).CallDeferred();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged) { if (filled && text.SetScale(ScreenScale())) win.MarkAll(); }
        else if (what == NotificationVisibilityChanged) { if (filled && IsVisibleInTree()) Wake(); }
        else if (what == NotificationPredelete) Free_();
    }

    void Free_()
    {
        if (win != null && win.Changed == Wake) win.Changed = null;
        art?.EndReads();
        foreach (var l in layers) l.Free();
        layers.Clear();
        running.Clear();
        add?.Dispose();
        add = null;
    }

    void Wake() => SetProcess(true);

    /// <summary>The canvas does not run while nothing changes, so the view tells it.</summary>
    public void TextChanged()
    {
        if (!filled) return;
        textPercent = Settings.TextSize;
        grown.Clear();
        text.SetScale(ScreenScale());
        win.MarkAll();
    }

    float ScreenScale()
    {
        float s = GetGlobalTransformWithCanvas().X.Length();
        return s > 0 ? s : 1;
    }

    public override void _Process(double delta)
    {
        if (host.Running) host.Advance(delta);
        if (IsVisibleInTree())
        {
            Flush();
            Animate(delta);
            LookForLatePictures(delta);
            TellMissing();
        }
        if (late == 0 && !host.Running && running.Count == 0 && glowFrame < 0 && expandFrame < 0) SetProcess(false);
    }

    // ---- canvas items

    const int TabLayers = 20;
    int tabLayerAt;

    Layer NewLayer(bool additive = false)
    {
        var l = new Layer { Id = RenderingServer.CanvasItemCreate() };
        RenderingServer.CanvasItemSetParent(l.Id, GetCanvasItem());
        RenderingServer.CanvasItemSetDrawIndex(l.Id, layers.Count);
        RenderingServer.CanvasItemSetDefaultTextureFilter(l.Id, RenderingServer.CanvasItemTextureFilter.Linear);
        if (additive) RenderingServer.CanvasItemSetMaterial(l.Id, add.GetRid());
        layers.Add(l);
        return l;
    }

    Part NewPart(string symbol, int index, Action<Part> draw, Layer layer = null) => new() { Layer = layer ?? NewLayer(), Symbol = symbol, Index = index, Draw = draw };

    // ---- states

    /// <summary>Shows a part in a state: the state's animation from its start when the state is new (from its end when the window
    /// is filled the first time), and the part drawn again in any case.</summary>
    void Show(Part p, string state)
    {
        if (p.State != state)
        {
            bool first = p.State == null || !filled;
            p.State = state;
            (p.First, p.Rest) = pics.State(p.Symbol, state);
            p.Frame = first ? p.Rest : p.First;
            p.Time = 0;
            if (p.Frame < p.Rest && !p.Runs) { p.Runs = true; running.Add(p); }
        }
        p.Layer.Clear();
        p.Draw(p);
    }

    static void Hide(Part p) { p.Layer.Clear(); p.State = null; p.Rest = p.Frame; }

    string StateOf(BagHit hit, bool enabled) =>
        !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string SelectedStateOf(BagHit hit) => win.Hover != hit ? "selected_up" : win.Pressed == hit ? "selected_down" : "selected_over";

    void Animate(double delta)
    {
        bool drew = false;
        for (int i = running.Count - 1; i >= 0; i--)
        {
            var p = running[i];
            p.Time += delta;
            int f = Math.Min(p.Rest, p.First + (int)(p.Time * Fps));
            if (f != p.Frame && p.State != null) { p.Frame = f; p.Layer.Clear(); p.Draw(p); drew = true; }
            if (f >= p.Rest || p.State == null) { p.Runs = false; running.RemoveAt(i); }
        }
        if (glowFrame >= 0)
        {
            glowTime += delta;
            int last = pics.Timeline(SlotOver).Frames - 1, f = Math.Min(last, (int)(glowTime * Fps));
            if (f != glowFrame) DrawGlow(f);
            if (f >= last) glowFrame = -1;   // it stays as it is
        }
        if (expandFrame >= 0)
        {
            expandTime += delta;
            int last = pics.Timeline(Expand).Frames - 1, f = (int)(expandTime * Fps);
            if (f >= last) { expand.Clear(); expandAdd.Clear(); expandFrame = -1; }
            else if (f != expandFrame) DrawExpand(f);
        }
        if (drew) TextPainter.End();
    }

    // ---- filling

    void Flush()
    {
        if (!win.Dirty) return;
        var d = win.TakeDirty();
        ulong changed = win.TakeSlots();
        if (!filled) DrawBack();
        if ((d & BagDirty.Title) != 0) DrawTitle();
        if ((d & BagDirty.Buttons) != 0) for (int i = 0; i < buttons.Length; i++)
        {
            var b = win.Buttons[i];
            if (b.Hidden) Hide(buttons[i]); else Show(buttons[i], StateOf(new BagHit(BagPart.Button, i), b.Enabled));
        }
        if ((d & BagDirty.Tabs) != 0) DrawTabs();
        if (changed != 0)
        {
            DrawGrounds();
            for (int i = 0; i < slots.Length; i++) if ((changed & 1UL << i) != 0) DrawSlot(i);
        }
        if (changed != 0 || (d & BagDirty.Clocks) != 0) DrawClocks();
        if ((d & BagDirty.Scroll) != 0) DrawScroll();
        if ((d & BagDirty.Texts) != 0) DrawTexts();
        if ((d & BagDirty.Close) != 0) Show(close, StateOf(new BagHit(BagPart.Close), true));
        if ((d & BagDirty.Search) != 0) DrawSearch();
        if ((d & BagDirty.Candidates) != 0) DrawCandidates();
        if ((d & BagDirty.Motion) != 0 || changed != 0) StartEffects();
        TextPainter.End();
    }

    void DrawPicture(Layer l, NativePicture p, Vector2 at) => p.Draw(l.Id, at, Colors.White);

    /// <summary>A text of a picture's field, in the field's own format; the size grows with the text size option as in the movies,
    /// and a text its field has no room for is cut at the field. <paramref name="whole"/>: a number whose field the movie sizes to it.</summary>
    void DrawText(Layer l, PictureText t, string s, Vector2 at, Color? color = null, bool whole = false)
    {
        if (string.IsNullOrEmpty(s)) return;
        var style = StyleOf(t);
        var field = new Rect2(t.Rect.Position + at, t.Rect.Size);
        var item = whole || text.Fits(style, s, field, t.Scale) ? l.Id : l.Cut(TextPainter.TextRect(field, t.Scale));
        text.Draw(item, style, s, field, t.Start, t.Scale, color ?? style.Color, l.Pages);
    }

    PaintStyle StyleOf(PictureText t)
    {
        if (textPercent <= TextSizePolicy.DefaultPercent) return t.Style;
        if (grown.TryGetValue(t.Style, out var s)) return s;
        s = t.Style;
        var size = t.Rect.Size / t.Scale;
        float k = TextSizePolicy.ComputeScale(textPercent, s.Size, size.X, size.Y, assets.LineRatios(s.FontClass).Height, false, false, false, false,
            t.Name, "uiinventorydialog", 1);
        return grown[t.Style] = k > 1.001f ? s.Sized(k) : s;
    }

    static readonly HashSet<string> Moving = new()
    {
        "m_itemBagEx", "m_inputSearch", "m_search", "m_meso", "m_tab", "m_scroll", "m_expand", "m_expandEff", "m_close", "m_webGuideButton", "m_dragBar",
        "m_title", "m_emblem", "m_itemEnchant", "m_itemRemakeOption", "m_itemSocketAndGem", "m_itemMerge", "m_itemBreak", "m_itemLock", "m_openBank",
        "m_itemEnchantTransform", "m_slotExpand", "m_range", "m_itemOption", "m_unlimitedEnchant",
    };
    static bool IsSlotName(string n) => n.StartsWith("m_item") && n.Length > 6 && char.IsAsciiDigit(n[6]);

    static readonly Transform2D EfcPlace = new(0, new Vector2(5, 12));
    static readonly Transform2D SearchPlace = new(new Vector2((float)BagWindow.SearchWidth / 90, 0), new Vector2(0, 1), Vector2.Zero);

    static NativePicture Back(NativePictures pics) =>
        pics.Part(Dialog, "back", static (n, c) => c != Efc && (n == null || !Moving.Contains(n) && !IsSlotName(n)), 0, Transform2D.Identity);
    static NativePicture Only(NativePictures pics, string symbol, string child) => pics.Part(symbol, child, (n, _) => n == child, 0, Transform2D.Identity);
    static NativePicture TabFace(NativePictures pics, int frame, Transform2D place) => pics.Part(Tab, "tab", static (n, _) => n != "m_new", frame, place);

    /// <summary>Asks for the pictures the window shows when it opens, and the ones its parts show under the mouse. Any thread
    /// (<see cref="NativeWindowArt.Start"/>); what is left out here is flattened when it is first drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        Back(pics);
        for (int f = pics.Timeline(Efc).Frames - 1; f >= 0; f--) pics.Get(Efc, f, EfcPlace);
        foreach (var child in new[] { "m_emblem", "m_title", "m_meso" }) Only(pics, Dialog, child);
        Only(pics, "export_slot", "m_defaultSlotBg");
        pics.Get("inven_label_count");
        foreach (var symbol in ButtonSymbols.Values) Rests(symbol, null);
        Rests(Tab, frame => { TabFace(pics, frame, TabPlace); TabFace(pics, frame, Transform2D.Identity); });
        foreach (var symbol in new[] { Up, Down, Thumb, "export_btn_exit", "export_btn_search" }) Rests(symbol, null);
        Rests(Field, frame => pics.Get(Field, frame, SearchPlace));
        pics.Get(Field, 0);
        foreach (var symbol in BagSlotLook.Symbols) pics.Get(symbol, 0);
        pics.Get(Clock, 1);

        // the frame each state of a part rests at
        void Rests(string symbol, Action<int> get)
        {
            var labels = pics.Timeline(symbol).Labels;
            if (labels.Count == 0) { if (get != null) get(0); else pics.Get(symbol, 0); return; }
            foreach (var label in labels.Keys)
            {
                int frame = pics.State(symbol, label).End;
                if (get != null) get(frame); else pics.Get(symbol, frame);
            }
        }
    }

    /// <summary>What never changes: the panels, the lines and icons of the window's own symbol and the light that runs along the
    /// title. The light is the rendering server's own flip book, so it costs no frame here.</summary>
    void DrawBack()
    {
        back.Clear(); sweep.Clear();
        DrawPicture(back, Back(pics), Vector2.Zero);
        int frames = pics.Timeline(Efc).Frames;
        Rect2? cut = null;
        DrawPicture(back, pics.Get(Efc, 0, EfcPlace), Vector2.Zero);
        for (int f = 0; f < frames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(sweep.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            var pic = pics.Get(Efc, f, EfcPlace);
            pic.Draw(sweep.Id, Vector2.Zero, Colors.White, true);
            if (pic.Cut is { } c) cut = c;
        }
        // the light is a turned strip under a mask, which only the canvas item itself can cut
        RenderingServer.CanvasItemSetCustomRect(sweep.Id, cut != null, cut ?? default);
        RenderingServer.CanvasItemSetClip(sweep.Id, cut != null);
    }

    void DrawTitle()
    {
        front.Clear();
        DrawPicture(front, Only(pics, Dialog, "m_emblem"), Vector2.Zero);
        var title = Only(pics, Dialog, "m_title");
        DrawPicture(front, title, Vector2.Zero);
        if (title.Texts.Count > 0) DrawText(front, title.Texts[0], assets.Str("$s_inventory_title"), Vector2.Zero);
    }

    void DrawButton(Part p)
    {
        var b = win.Buttons[p.Index];
        var (x, y) = win.ButtonPlace(b);
        var at = new Vector2((float)x, (float)y);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (pic.Texts.Count > 0) DrawText(p.Layer, pic.Texts[0], win.ButtonText(b), at);
    }

    void DrawTabs()
    {
        while (tabs.Count < Math.Min(win.Tabs.Count, TabLayers)) tabs.Add(NewPart(Tab, tabs.Count, DrawTab, layers[tabLayerAt + tabs.Count]));
        for (int i = 0; i < tabs.Count; i++)
        {
            if (i >= win.Tabs.Count) { Hide(tabs[i]); continue; }
            var hit = new BagHit(BagPart.Tab, i);
            Show(tabs[i], i == win.SelectedTab ? SelectedStateOf(hit) : StateOf(hit, true));
        }
    }

    // the renderer is 137 pixels wide in the movie and stretched to the tab bar's width
    static readonly Transform2D TabPlace = new(new Vector2((float)BagWindow.TabWidth / 137, 0), new Vector2(0, 1), Vector2.Zero);

    void DrawTab(Part p)
    {
        var at = new Vector2((float)BagWindow.TabX, (float)(BagWindow.TabY + p.Index * BagWindow.TabStep));
        var pic = TabFace(pics, p.Frame, TabPlace);
        DrawPicture(p.Layer, pic, at);
        // the tab is stretched, its text is not
        var own = TabFace(pics, p.Frame, Transform2D.Identity).Texts;
        if (own.Count > 0) DrawText(p.Layer, own[0], assets.Str(win.Tabs[p.Index].Label), at);
        if (win.TabNew(p.Index)) DrawPicture(p.Layer, pics.Part(Tab, "new", static (n, _) => n == "m_new", p.Frame, TabPlace), at);
    }

    // ---- the slots

    (double, double) groundsPlace;

    void DrawGrounds()
    {
        int shown = Math.Clamp(win.SlotCount - win.FirstRow * BagWindow.Columns, 0, BagWindow.ShownSlots);
        var place = win.SlotPlace(0);
        if (shown == groundsShown && place == groundsPlace) return;
        if (place != groundsPlace)
            for (int i = 0; i < slots.Length; i++)
            {
                var (x, y) = win.SlotPlace(i);
                RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, new Vector2((float)x, (float)y)));
            }
        (groundsShown, groundsPlace) = (shown, place);
        grounds.Clear();
        var ground = Only(pics, "export_slot", "m_defaultSlotBg");
        for (int i = 0; i < shown; i++) { var (x, y) = win.SlotPlace(i); DrawPicture(grounds, ground, new Vector2((float)x, (float)y)); }
    }

    static readonly Color DraggedMul = new(0.5f, 0.5f, 0.5f);

    void DrawSlot(int shown)
    {
        var l = slots[shown];
        l.Clear();
        late &= ~(1UL << shown);
        var look = win.ReadSlot(shown);
        if (look.Empty) return;
        foreach (var layer in look.Under) DrawSlotLayer(l, layer);
        var icon = image(look.Icon);
        if (icon == null && IsDownload(look.Icon)) late |= 1UL << shown;
        if (icon != null)
        {
            l.Pages.Add(icon);
            bool dragged = win.Dragged >= 0 && win.Dragged == win.SlotAt(shown);
            RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2((float)look.IconAt, (float)look.IconAt, (float)look.IconSize, (float)look.IconSize), icon.GetRid(), false, dragged ? DraggedMul : Colors.White);
        }
        foreach (var layer in look.Over) if (icon != null || !layer.NeedsIcon) DrawSlotLayer(l, layer);
    }

    // slots whose picture is a player's own design that is still on its way from the server
    ulong late;
    double lateTime;
    const double LateStep = 0.5;
    static bool IsDownload(string path) => path != null && path.Contains("custom/", StringComparison.OrdinalIgnoreCase);

    void LookForLatePictures(double delta)
    {
        if (late == 0 || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        for (int i = 0; i < slots.Length; i++)
            if ((late & 1UL << i) != 0 && image(win.Look(i).Icon) != null) DrawSlot(i);
        TextPainter.End();
    }

    void DrawSlotLayer(Layer l, in BagSlotLayer layer)
    {
        var at = new Vector2((float)layer.X, (float)layer.Y);
        var pic = pics.Get(layer.Symbol, 0, layer.ScaleX == 1 ? Transform2D.Identity : new Transform2D(new Vector2((float)layer.ScaleX, 0), new Vector2(0, 1), Vector2.Zero));
        DrawPicture(l, pic, at);
        if (layer.Text == null) return;
        // the number keeps its own size and place while its plate is stretched
        var own = pics.Get(layer.Symbol, 0);
        if (own.Texts.Count > 0) DrawText(l, own.Texts[0], layer.Text, at + new Vector2((float)layer.TextX - (layer.TextX == 0 ? 0 : 2), 0), whole: true);
    }

    void DrawClocks()
    {
        clocks.Clear();
        if (!win.Counting) return;
        var disc = pics.Get(Clock, 1);   // its first frame is empty
        for (int i = 0; i < BagWindow.ShownSlots; i++)
        {
            int slot = win.SlotAt(i);
            if (slot < 0) return;
            var (remain, total) = win.Cooldown(slot);
            if (total <= 0) continue;
            var (x, y) = win.SlotPlace(i);
            var at = new Vector2((float)x, (float)y);
            if (disc.Quads.Count > 0) DrawWipe(disc.Quads[0], at, BagWindow.CooldownStep(remain, total));
            if (disc.Texts.Count > 0) DrawText(clocks, disc.Texts[0], win.Look(i).CooldownText(remain), at, whole: true);
        }
    }

    readonly Vector2[] wipe = new Vector2[6];

    /// <summary>The dark disc over a cooling slot, open clockwise from the top by the steps that passed. The movie turns two half
    /// discs behind masks; here each half is the part of its picture that is left.</summary>
    void DrawWipe(in PictureQuad half, Vector2 at, int step)
    {
        float from = step * MathF.Tau / BagWindow.CooldownSteps;
        if (from < MathF.PI) Sector(half, at, from, MathF.PI, true);
        Sector(half, at, MathF.Max(from, MathF.PI), MathF.Tau, false);
    }

    void Sector(in PictureQuad half, Vector2 at, float a, float b, bool right)
    {
        if (b - a < 0.001f) return;
        int n = 0;
        wipe[n++] = Vector2.Zero;
        wipe[n++] = Edge(a);
        for (int k = 0; k < 4; k++)
        {
            float corner = MathF.PI / 4 + k * MathF.PI / 2;
            if (corner > a + 0.001f && corner < b - 0.001f) wipe[n++] = Edge(corner);
        }
        wipe[n++] = Edge(b);
        var points = new Vector2[n];
        var uvs = new Vector2[n];
        var page = half.Tex.GetSize();
        for (int k = 0; k < n; k++)
        {
            var q = wipe[k] + new Vector2(30, 30);
            points[k] = at + q;
            if (right) q = new Vector2(60, 60) - q;   // the right half is the left one turned over
            uvs[k] = (half.Src.Position + q * half.Src.Size / new Vector2(30, 60)) / page;
        }
        clocks.Pages.Add(half.Tex);
        RenderingServer.CanvasItemAddPolygon(clocks.Id, points, new[] { half.Mul }, uvs, half.Tex.GetRid());
    }

    static Vector2 Edge(float angle)
    {
        var d = new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
        return d * (30 / MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y)));
    }

    // ---- the light of the slot under the mouse and the expand effect

    void StartEffects()
    {
        int shown = win.Hover.Part == BagPart.Slot ? win.Hover.Index - win.FirstRow * BagWindow.Columns : -1;
        if (shown is < 0 or >= BagWindow.ShownSlots) shown = -1;
        if (shown != glowSlot)
        {
            glowSlot = shown;
            glow.Clear(); glowAdd.Clear();
            glowFrame = -1;
            if (shown >= 0) { glowTime = 0; DrawGlow(0); }
        }
        if (win.ExpandPlays != expandPlays)
        {
            expandPlays = win.ExpandPlays;
            expandTime = 0;
            DrawExpand(0);
        }
    }

    void DrawGlow(int f)
    {
        glowFrame = f;
        glow.Clear(); glowAdd.Clear();
        var (x, y) = win.SlotPlace(glowSlot);
        var at = new Vector2((float)x, (float)y);
        var pic = pics.Get(SlotOver, f);
        pic.Draw(glow.Id, at, Colors.White);
        pic.Draw(glowAdd.Id, at, Colors.White, true);
    }

    void DrawExpand(int f)
    {
        expandFrame = f;
        expand.Clear(); expandAdd.Clear();
        var pic = pics.Get(Expand, f, new Transform2D(0, new Vector2(133, 600)), f);
        pic.Draw(expand.Id, Vector2.Zero, Colors.White);
        pic.Draw(expandAdd.Id, Vector2.Zero, Colors.White, true);
    }

    // ---- scroll bar, texts, search

    void DrawPlain(Part p)
    {
        var (at, height) = PlaceOf(p);
        // the thumb's picture is 25 high and stretched by its grid
        var place = height > 0 ? new Transform2D(new Vector2(1, 0), new Vector2(0, height / 25), Vector2.Zero) : Transform2D.Identity;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, place), at);
    }

    (Vector2 At, float Height) PlaceOf(Part p)
    {
        if (p == close) return (new Vector2((float)BagWindow.CloseX, (float)BagWindow.CloseY), 0);
        if (p == go) return (new Vector2((float)BagWindow.GoX, (float)BagWindow.GoY), 0);
        bool list = p.Index == 1;
        double x = list ? BagWindow.CandidateBarX : BagWindow.ScrollX, top = list ? BagWindow.CandidateY : BagWindow.ScrollY;
        if (p.Symbol == Up) return (new Vector2((float)x, (float)top), 0);
        if (p.Symbol == Down) return (new Vector2((float)x, (float)(top + (list ? win.CandidateDownY : BagWindow.ArrowHeight + BagWindow.TrackHeight))), 0);
        return list ? (new Vector2((float)x, (float)(top + win.CandidateThumbY)), (float)win.CandidateThumbHeight)
            : (new Vector2((float)x, (float)win.ThumbY), (float)win.ThumbHeight);
    }

    void DrawScroll()
    {
        Show(scrollUp, StateOf(new BagHit(BagPart.ScrollUp), win.LastRow > 0 && win.FirstRow > 0));
        Show(scrollDown, StateOf(new BagHit(BagPart.ScrollDown), win.LastRow > 0 && win.FirstRow < win.LastRow));
        if (win.ThumbHeight > 0) Show(thumb, ThumbState(BagPart.Thumb)); else Hide(thumb);
    }

    string ThumbState(BagPart part) => win.Pressed.Part == part ? "down" : win.Hover.Part == part ? "over" : "up";

    void DrawTexts()
    {
        texts.Clear();
        var meso = Only(pics, Dialog, "m_meso");
        DrawPicture(texts, meso, Vector2.Zero);
        if (meso.Texts.Count > 0) DrawText(texts, meso.Texts[0], win.Mesos, Vector2.Zero);
        var count = pics.Get("inven_label_count");
        var at = new Vector2((float)BagWindow.CountX, (float)BagWindow.CountY);
        DrawPicture(texts, count, at);
        if (count.Texts.Count > 0) DrawText(texts, count.Texts[0], win.Expand, at);
    }

    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    void DrawSearch()
    {
        search.Clear(); searchAdd.Clear();
        var at = new Vector2((float)BagWindow.SearchX, (float)BagWindow.SearchY);
        if (win.SearchFocused)
        {
            int frame = pics.State(Field, "focused").End;
            for (int f = 0; f < PulseFrames; f++)
            {
                var pic = pics.Get(Field, frame, SearchPlace, f);
                RenderingServer.CanvasItemAddAnimationSlice(search.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(search.Id, at, Colors.White);
                if (!pic.HasAdd) continue;
                RenderingServer.CanvasItemAddAnimationSlice(searchAdd.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(searchAdd.Id, at, Colors.White, true);
            }
        }
        else
        {
            bool over = win.Hover.Part == BagPart.Search;
            var pic = pics.Get(Field, pics.State(Field, over ? "over" : "default").End, SearchPlace);
            DrawPicture(search, pic, at);
            if (string.IsNullOrEmpty(win.SearchText))
            {
                // the hint stands where the field's own text begins, at its own size
                var t = pics.Get(Field, 0).Texts;
                if (t.Count > 0) DrawText(search, t[0] with { Rect = new Rect2(t[0].Rect.Position, new Vector2((float)BagWindow.SearchWidth - 20, t[0].Rect.Size.Y)) }, assets.Str("$s_inventory_search"), at, HintColor);
            }
        }
        Show(go, StateOf(new BagHit(BagPart.SearchGo), true));
    }

    void DrawCandidates()
    {
        candidates.Clear();
        int n = win.CandidateRows;
        for (int i = 0; i < rows.Length; i++)
            if (i < n) Show(rows[i], StateOf(new BagHit(BagPart.Candidate, win.FirstCandidate + i), true)); else Hide(rows[i]);
        if (n == 0) { Hide(candidateUp); Hide(candidateDown); Hide(candidateThumb); return; }
        float h = (float)BagWindow.CandidateHeight * n;
        DrawPicture(candidates, pics.Get("export_scrollinglist_black", 0, new Transform2D(new Vector2((float)BagWindow.CandidateWidth / 20, 0), new Vector2(0, h / 20), Vector2.Zero)),
            new Vector2((float)BagWindow.CandidateX, (float)BagWindow.CandidateY));
        Show(candidateUp, StateOf(new BagHit(BagPart.CandidateUp), win.LastCandidate > 0 && win.FirstCandidate > 0));
        Show(candidateDown, StateOf(new BagHit(BagPart.CandidateDown), win.LastCandidate > 0 && win.FirstCandidate < win.LastCandidate));
        if (win.CandidateThumbHeight > 0) Show(candidateThumb, ThumbState(BagPart.CandidateThumb)); else Hide(candidateThumb);
    }

    void DrawCandidate(Part p)
    {
        var at = new Vector2((float)BagWindow.CandidateX, (float)(BagWindow.CandidateY + p.Index * BagWindow.CandidateHeight));
        // the row is 171 pixels wide in the library and stretched up to the list's bar; its text is not
        var place = new Transform2D(new Vector2((float)(BagWindow.CandidateBarX - BagWindow.CandidateX) / 171, 0), new Vector2(0, 1), Vector2.Zero);
        DrawPicture(p.Layer, pics.Get(Row, p.Frame, place), at);
        var t = pics.Get(Row, p.Frame).Texts;
        int i = win.FirstCandidate + p.Index;
        if (t.Count > 0 && i < win.Candidates.Count)
            DrawText(p.Layer, t[0] with { Rect = new Rect2(5, 3, (float)BagWindow.CandidateWidth - 30, t[0].Rect.Size.Y) }, win.Candidates[i], at);
    }

    // ---- what the display tree asks for

    /// <summary>The node that shows an object of the host's display tree, null when it is not one of the window's own.</summary>
    public Node2D ContentOf(AsDisplayObject o)
    {
        if (ReferenceEquals(o, host.Entity)) return this;
        if (ReferenceEquals(o, host.DragSprite) && host.DragSlot >= 0 && win.LookOf(host.DragSlot) is { Icon: { } path } look && image(path) is { } icon)
            return new Sprite2D { Texture = icon, Centered = false, Scale = new Vector2((float)look.IconSize, (float)look.IconSize) / icon.GetSize() };
        return null;
    }

    /// <summary>The window's panel and title bar: their pictures are this canvas's.</summary>
    public bool ForMouseOnly(AsDisplayObject o) => o is AsSprite && !ReferenceEquals(o, host.Entity) && !ReferenceEquals(o, host.DragSprite);

    /// <summary>What of the window's pictures could not be drawn as the movie draws it (for the picture check).</summary>
    public IEnumerable<string> Missing => pics.Missing;
}

/// <summary>
/// What a native window draws with, kept over its opens: the movie's pictures and the text's glyph runs.
/// The pictures are flattened on a worker once the first field has loaded (<see cref="Start"/>); the window's first open makes
/// their textures and draws. An open before that, or a failed worker, does the whole work on the main thread.
/// </summary>
public sealed class NativeWindowArt
{
    public readonly NativePictures Pictures;
    public readonly TextPainter Text;
    /// <summary>The canvas's script. Without a holder the engine drops it with the last window and describes the class (every
    /// method, in dictionaries) again at each open.</summary>
    public GodotObject Script;

    readonly UiAssets assets;
    readonly string movie;
    readonly List<string> files;

    NativeWindowArt(UiAssets assets, string movie, Action<NativePictures> ask)
    {
        (this.assets, this.movie) = (assets, movie);
        var layouts = new NativeArt(assets);
        Pictures = new NativePictures(layouts, movie);
        Text = new TextPainter(assets);
        Pictures.Prepare(ask);
        files = Pictures.AtlasFiles();      // the pictures of the shared symbols lie in other movies' atlases
    }

    /// <summary>Makes the art of <paramref name="movie"/>'s window on a worker.</summary>
    public static Task<NativeWindowArt> Start(UiAssets assets, string movie, Action<NativePictures> ask) =>
        Task.Run(() => new NativeWindowArt(assets, movie, ask));

    /// <summary>The art for the window that opens now: the worker's (waited for, or run here when none took it yet). What kept it
    /// from being made is thrown; what it lacks is <see cref="NativePictures.Broken"/>.</summary>
    public static NativeWindowArt Finish(Task<NativeWindowArt> started, UiAssets assets, string movie, Action<NativePictures> ask)
    {
        var art = (started ?? Start(assets, movie, ask)).GetAwaiter().GetResult();
        foreach (var f in art.files)
            if (assets.Packs.FindByFileName("Resource/Gfx", f) == null) art.Pictures.Fail("no atlas " + f);
        art.reads = assets.ReadAtlases(art.files, movie);
        return art;
    }

    // the movie's atlases, read on the shared readers between the key press and the first frame that draws them
    UiAssets.AtlasReads reads;

    /// <summary>The first window is drawn: an atlas no picture took is let go.</summary>
    public void EndReads()
    {
        UiAssets.DropAtlasReads(reads);
        reads = null;
    }
}
