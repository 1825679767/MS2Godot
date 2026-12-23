using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The bag window drawn natively: the picture of <see cref="BagWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// </summary>
public sealed partial class BagCanvas : NativeWindowCanvas
{
    const string Dialog = "inven_dialog", Tab = "inven_renderer_category", Field = "inven_textinput_autocomplete", Row = "export_renderer_dropdown";
    const string Expand = "UIInventoryDialog_fla.effInfoTopMC02_25";
    const int PulseFrames = 80;

    /// <summary>The button names of the window's symbols that are not called like the button.</summary>
    static readonly Dictionary<string, string> ButtonSymbols = new()
    {
        ["m_itemEnchant"] = "inven_btn_enchant", ["m_itemRemakeOption"] = "inven_btn_itemremakeoption", ["m_itemSocketAndGem"] = "inven_btn_itemsocket",
        ["m_itemMerge"] = "inven_btn_transcend", ["m_itemBreak"] = "inven_btn_itembreak", ["m_itemLock"] = "inven_btn_itemlock",
        ["m_openBank"] = "inven_btn_openbank", ["m_itemEnchantTransform"] = "inven_btn_enchanttransform", ["m_slotExpand"] = "inven_btn_slotexpand",
        ["m_range"] = "inven_btn_range", ["m_itemOption"] = "inven_btn_itemreoption", ["m_unlimitedEnchant"] = "inven_btn_unlimited_enchant",
    };

    static readonly StringName NodeName = "BagCanvas";
    readonly BagWindowHost host;
    readonly BagWindow win;
    DrawLayer back, sweep, front, grounds, clocks, texts, expand, expandAdd, search, searchAdd, candidates;
    readonly DrawLayer[] slots = new DrawLayer[BagWindow.ShownSlots];
    readonly List<Part> tabs = new();
    Part[] buttons;
    Part scrollUp, scrollDown, thumb, close, go;
    Part[] rows;
    Part candidateUp, candidateDown, candidateThumb;
    int groundsShown = -1, expandPlays, expandFrame = -1;
    double expandTime;

    /// <summary><paramref name="missing"/> hears once, after the frame, of a picture the player's UI packs do not have.</summary>
    public BagCanvas(BagWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(InventoryController.MovieName, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
    }

    protected override void Make()
    {
        back = NewLayer(); sweep = NewLayer(true); front = NewLayer();
        buttons = new Part[win.Buttons.Length];
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(ButtonSymbols[win.Buttons[i].Name], i, DrawButton);
        for (int i = 0; i < TabLayers; i++) tabLayers[i] = NewLayer();
        grounds = NewLayer();
        // the newer movie has the slots in a list of its own, which hangs a pixel lower while it has nothing to scroll
        if (pics.PlaceOf(Dialog, "m_item1") is { } first) win.PlaceSlots(first.X, first.Y);
        else if (pics.PlaceOf(Dialog, "m_itemBag") is { } list) win.PlaceSlots(list.X, list.Y, 1);
        else pics.Fail(Dialog + ": no slots");
        for (int i = 0; i < slots.Length; i++) slots[i] = NewLayer();
        clocks = NewLayer(); MakeGlow();
        scrollUp = NewPart(Up, 0, DrawPlain); scrollDown = NewPart(Down, 0, DrawPlain); thumb = NewPart(Thumb, 0, DrawPlain);
        texts = NewLayer(); expand = NewLayer(); expandAdd = NewLayer(true);
        close = NewPart("export_btn_exit", 0, DrawPlain);
        search = NewLayer(); searchAdd = NewLayer(true); go = NewPart("export_btn_search", 0, DrawPlain);
        candidates = NewLayer();
        rows = new Part[BagWindow.ShownCandidates];
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawCandidate);
        candidateUp = NewPart(Up, 1, DrawPlain); candidateDown = NewPart(Down, 1, DrawPlain); candidateThumb = NewPart(Thumb, 1, DrawPlain);
        expandPlays = win.ExpandPlays;
    }

    const int TabLayers = 20;
    readonly DrawLayer[] tabLayers = new DrawLayer[TabLayers];

    string StateOf(BagHit hit, bool enabled) =>
        !enabled ? "disabled" : win.Hover != hit ? "up" : win.Down == hit ? "down" : "over";
    string SelectedStateOf(BagHit hit) => win.Hover != hit ? "selected_up" : win.Down == hit ? "selected_down" : "selected_over";

    protected override bool Moves => expandFrame >= 0;

    protected override void Move(double delta)
    {
        if (expandFrame < 0) return;
        expandTime += delta;
        int last = pics.Timeline(Expand).Frames - 1, f = (int)(expandTime * Fps);
        if (f >= last) { expand.Clear(); expandAdd.Clear(); expandFrame = -1; }
        else if (f != expandFrame) DrawExpand(f);
    }

    // ---- filling

    protected override void Fill()
    {
        var d = win.TakeDirty();
        ulong changed = win.TakeSlots();
        if (!Filled) DrawBack();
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
    }

    static readonly HashSet<string> Moving = new()
    {
        "m_itemBagEx", "m_inputSearch", "m_search", "m_meso", "m_tab", "m_scroll", "m_expand", "m_expandEff", "m_close", "m_webGuideButton", "m_dragBar",
        "m_title", "m_emblem", "m_itemEnchant", "m_itemRemakeOption", "m_itemSocketAndGem", "m_itemMerge", "m_itemBreak", "m_itemLock", "m_openBank",
        "m_itemEnchantTransform", "m_slotExpand", "m_range", "m_itemOption", "m_unlimitedEnchant",
    };
    static bool IsSlotName(string n) => n.StartsWith("m_item") && n.Length > 6 && char.IsAsciiDigit(n[6]);

    static readonly Transform2D SearchPlace = new(new Vector2((float)BagWindow.SearchWidth / 90, 0), new Vector2(0, 1), Vector2.Zero);

    static NativePicture Back(NativePictures pics) =>
        pics.Part(Dialog, "back", static (n, c) => c != Efc && (n == null || !Moving.Contains(n) && !IsSlotName(n)), 0, Transform2D.Identity);
    static NativePicture TabFace(NativePictures pics, int frame, Transform2D place) => pics.Part(Tab, "tab", static (n, _) => n != "m_new", frame, place);

    /// <summary>The mark of a tab with something new. The tab's own mark names its picture by a file the packs hold under this
    /// symbol. It moves with the stretched tab and is not stretched.</summary>
    static NativePicture TabNew(NativePictures pics) =>
        pics.Get("export_icon_new", 0, Transform2D.Identity.Translated(TabPlace * (pics.PlaceOf(Tab, "m_new") ?? Vector2.Zero)));

    /// <summary>Asks for the pictures the window shows when it opens, and the ones its parts show under the mouse. Any thread
    /// (<see cref="NativeWindowArt.Start"/>); what is left out here is flattened when it is first drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        Back(pics);
        AskTitleLight(pics);
        foreach (var child in new[] { "m_emblem", "m_title", "m_meso" }) Only(pics, Dialog, child);
        Only(pics, "export_slot", "m_defaultSlotBg");
        pics.Get("inven_label_count");
        foreach (var symbol in ButtonSymbols.Values) Rests(pics, symbol);
        Rests(pics, Tab, frame => { TabFace(pics, frame, TabPlace); TabFace(pics, frame, Transform2D.Identity); });
        TabNew(pics);
        foreach (var symbol in new[] { Up, Down, Thumb, "export_btn_exit", "export_btn_search" }) Rests(pics, symbol);
        Rests(pics, Field, frame => pics.Get(Field, frame, SearchPlace));
        pics.Get(Field, 0);
        foreach (var symbol in BagSlotLook.Symbols) pics.Get(symbol, 0);
        pics.Get(Clock, 1);
    }

    /// <summary>What never changes: the panels, the lines and icons of the window's own symbol and the light that runs along the
    /// title.</summary>
    void DrawBack()
    {
        back.Clear(); sweep.Clear();
        DrawPicture(back, Back(pics), Vector2.Zero);
        DrawTitleLight(back, sweep);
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
        while (tabs.Count < Math.Min(win.Tabs.Count, TabLayers)) tabs.Add(NewPart(Tab, tabs.Count, DrawTab, tabLayers[tabs.Count]));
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
        if (win.TabNew(p.Index)) DrawPicture(p.Layer, TabNew(pics), at);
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

    protected override void DrawSlot(int shown) => DrawSlotLook(slots[shown], shown, win.ReadSlot(shown), win.Dragged >= 0 && win.Dragged == win.SlotAt(shown));
    protected override BagSlotLook ShownLook(int shown) => win.Look(shown);
    protected override BagSlotLook DraggedLook => host.DragSlot >= 0 ? win.LookOf(host.DragSlot) : null;

    void DrawClocks()
    {
        clocks.Clear();
        if (!win.Counting) return;
        for (int i = 0; i < BagWindow.ShownSlots; i++)
        {
            int slot = win.SlotAt(i);
            if (slot < 0) return;
            var (remain, total) = win.Cooldown(slot);
            if (total <= 0) continue;
            var (x, y) = win.SlotPlace(i);
            DrawClock(clocks, new Vector2((float)x, (float)y), win.Look(i), remain, total);
        }
    }

    // ---- the light of the slot under the mouse and the expand effect

    void StartEffects()
    {
        int shown = win.Hover.Part == BagPart.Slot ? win.Hover.Index - win.FirstRow * BagWindow.Columns : -1;
        if (shown is < 0 or >= BagWindow.ShownSlots) shown = -1;
        var (x, y) = shown >= 0 ? win.SlotPlace(shown) : default;
        GlowOn(shown, new Vector2((float)x, (float)y));
        if (win.ExpandPlays != expandPlays)
        {
            expandPlays = win.ExpandPlays;
            expandTime = 0;
            DrawExpand(0);
        }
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
                if (t.Count > 0) DrawText(search, t[0] with { Rect = new Rect2(t[0].Rect.Position, new Vector2((float)BagWindow.SearchWidth - 20, t[0].Rect.Size.Y)), Style = t[0].Style.AsInput() }, assets.Str("$s_inventory_search"), at, HintColor);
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
}
