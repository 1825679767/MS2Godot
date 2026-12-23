using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The storage window drawn natively, the bank's and the storage cube's: the picture of <see cref="StoreWindowHost"/>'s window
/// (<see cref="NativeWindowCanvas"/>). Each form takes its pictures from its own movie.
/// </summary>
public sealed partial class StoreCanvas : NativeWindowCanvas
{
    public const string BankMovie = "uistoredialog", CubeMovie = "uiobjectstoredialog";
    const string BankDialog = "store_dialog", CubeDialog = "objstore_dialog", Field = "store_textinput_autocomplete", CountLabel = "store_label_count";
    const string Expand = "UIStoreDialog_fla.effInfoTopMC02_14", Close = "export_btn_exit", Go = "export_btn_search", Grip = "objstore_btn_resize";
    const string Row = "export_renderer_dropdown", List = "export_scrollinglist_black";
    const string Panel = "export_dialog_bg", Frame = "export_bg_02", Ground = "export_bg_lightgray";
    const int PulseFrames = 80;

    /// <summary>The symbols of <see cref="StoreWindow.Buttons"/>.</summary>
    static readonly string[] ButtonSymbols = { "store_btn_saveMeso", "store_btn_takeMeso", "store_btn_range", "store_btn_expand" };

    static readonly StringName NodeName = "StoreCanvas";
    readonly StoreWindowHost host;
    readonly StoreWindow win;
    readonly string dialog;
    DrawLayer back, sweep, front, grounds, clocks, texts, expand, expandAdd, search, searchAdd, candidates;
    readonly DrawLayer[] slots = new DrawLayer[StoreWindow.MostShown];
    Part[] buttons;
    Part[] rows;
    Part scrollUp, scrollDown, thumb, close, go, grip, listUp, listDown, listThumb;
    int groundsShown = -1, expandPlays, expandFrame = -1;
    double expandTime;

    /// <summary>The window is open (its form is known). <paramref name="missing"/> hears once, after the frame, of a picture the
    /// player's UI packs do not have.</summary>
    public StoreCanvas(StoreWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(host.Window.Bank ? BankMovie : CubeMovie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        dialog = win.Bank ? BankDialog : CubeDialog;
        Name = NodeName;
    }

    protected override void Make()
    {
        back = NewLayer(); sweep = NewLayer(true); front = NewLayer();
        buttons = new Part[win.Bank ? win.Buttons.Length : 0];
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(ButtonSymbols[i], i, DrawButton);
        grounds = NewLayer();
        for (int i = 0; i < slots.Length; i++) slots[i] = NewLayer();
        clocks = NewLayer(); MakeGlow();
        scrollUp = NewPart(Up, 0, DrawPlain); scrollDown = NewPart(Down, 0, DrawPlain); thumb = NewPart(Thumb, 0, DrawPlain);
        texts = NewLayer(); expand = NewLayer(); expandAdd = NewLayer(true);
        close = NewPart(Close, 0, DrawPlain);
        if (win.Bank)
        {
            search = NewLayer(); searchAdd = NewLayer(true); go = NewPart(Go, 0, DrawPlain);
            candidates = NewLayer();   // over all others
            rows = new Part[StoreWindow.ShownCandidates];
            for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawCandidate);
            listUp = NewPart(Up, 1, DrawPlain); listDown = NewPart(Down, 1, DrawPlain); listThumb = NewPart(Thumb, 1, DrawPlain);
        }
        else grip = NewPart(Grip, 0, DrawPlain);
        expandPlays = win.ExpandPlays;
    }

    string StateOf(StoreHit hit, bool enabled) =>
        !enabled ? "disabled" : win.Hover != hit ? "up" : win.Down == hit ? "down" : "over";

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
        if ((d & StoreDirty.Title) != 0) DrawTitle();
        if ((d & StoreDirty.Buttons) != 0)
            for (int i = 0; i < buttons.Length; i++) Show(buttons[i], StateOf(new StoreHit(StorePart.Button, i), true));
        if (changed != 0)
        {
            DrawGrounds();
            for (int i = 0; i < win.ShownSlots; i++) if ((changed & 1UL << i) != 0) DrawSlot(i);
        }
        if (changed != 0 || (d & StoreDirty.Clocks) != 0) DrawClocks();
        if ((d & StoreDirty.Scroll) != 0) DrawScroll();
        if ((d & StoreDirty.Texts) != 0) DrawTexts();
        if ((d & StoreDirty.Close) != 0) Show(close, StateOf(new StoreHit(StorePart.Close), true));
        if (win.Bank && (d & StoreDirty.Search) != 0) DrawSearch();
        if (win.Bank && (d & StoreDirty.Candidates) != 0) DrawCandidates();
        if (!win.Bank && (d & StoreDirty.Grip) != 0) Show(grip, StateOf(new StoreHit(StorePart.Grip), true));
        if ((d & StoreDirty.Motion) != 0 || changed != 0) StartEffects();
    }

    static readonly HashSet<string> Moving = new()
    {
        "m_itemBag", "m_inputSearch", "m_search", "m_meso", "m_scroll", "m_expand", "m_expandEff", "m_close", "m_dragBar", "m_title", "m_emblem",
        "m_depositMeso", "m_withDrawMeso", "m_sort", "m_expandSlot", "m_resize",
    };

    static readonly Transform2D SearchPlace = Stretch(StoreWindow.SearchWidth / 90, 1);
    static Transform2D Stretch(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static Vector2 Vec(double x, double y) => new((float)x, (float)y);

    static NativePicture Back(NativePictures pics) =>
        pics.Part(BankDialog, "back", static (n, c) => c != Efc && (n == null || !Moving.Contains(n)), 0, Transform2D.Identity);
    static NativePicture ScrollLine(NativePictures pics, Transform2D place) => pics.Part(CubeDialog, "scrollLine", static (n, _) => n == "m_scrollLine", 0, place);
    static NativePicture TopLine(NativePictures pics) => pics.Part(CubeDialog, "topLine", static (n, c) => n == null && c == null, 0, Transform2D.Identity);

    /// <summary>Asks for the pictures the bank's window shows when it opens, and the ones its parts show under the mouse. Any thread
    /// (<see cref="NativeWindowArt.Start"/>); what is left out here is flattened when it is first drawn.</summary>
    public static void AskBank(NativePictures pics)
    {
        Back(pics);
        Only(pics, BankDialog, "m_meso");
        pics.Get(CountLabel);
        foreach (var symbol in ButtonSymbols) Rests(pics, symbol);
        Rests(pics, Go);
        Rests(pics, Field, frame => pics.Get(Field, frame, SearchPlace));
        pics.Get(Field, 0);
        AskShared(pics, BankDialog);
    }

    /// <summary>The same for the storage cube's window.</summary>
    public static void AskCube(NativePictures pics)
    {
        TopLine(pics);
        Only(pics, CubeDialog, "m_name"); Only(pics, CubeDialog, "m_comment");
        Rests(pics, Grip);
        AskShared(pics, CubeDialog);
    }

    static void AskShared(NativePictures pics, string dialog)
    {
        AskTitleLight(pics);
        Only(pics, dialog, "m_emblem"); Only(pics, dialog, "m_title");
        Only(pics, "export_slot", "m_defaultSlotBg");
        foreach (var symbol in new[] { Up, Down, Thumb, Close }) Rests(pics, symbol);
        foreach (var symbol in BagSlotLook.Symbols) pics.Get(symbol, 0);
        pics.Get(Clock, 1);
    }

    /// <summary>What never changes: the panels, the lines and icons of the window's own symbol and the light that runs along the
    /// title. The cube's window is as high as its rows of slots: its panels are the library's, stretched to them.</summary>
    void DrawBack()
    {
        back.Clear(); sweep.Clear();
        if (win.Bank) DrawPicture(back, Back(pics), Vector2.Zero);
        else
        {
            double rows = win.SlotsHeight;
            DrawPicture(back, pics.Get(Panel, 0, Stretch(1, win.Height / 180)), Vector2.Zero);                                  // 436x180 in the library
            DrawPicture(back, pics.Get(Frame, 0, Stretch(412.0 / 70, (win.Height - 81) / 70)), Vec(12, 65));                     // 70x70
            DrawPicture(back, pics.Get(Ground, 0, Stretch(379.0 / 62, rows / 62)), Vec(15, 165));                               // 62x62
            float r = (float)(rows / (StoreWindow.MostRows * StoreWindow.SlotStep));                                           // the layout's line is six rows long
            DrawPicture(back, ScrollLine(pics, new Transform2D(new Vector2(1, 0), new Vector2(0, r), new Vector2(0, 165 * (1 - r)))), Vector2.Zero);
            DrawPicture(back, TopLine(pics), Vector2.Zero);
        }
        DrawTitleLight(back, sweep);
    }

    void DrawTitle()
    {
        front.Clear();
        DrawPicture(front, Only(pics, dialog, "m_emblem"), Vector2.Zero);
        var title = Only(pics, dialog, "m_title");
        DrawPicture(front, title, Vector2.Zero);
        if (title.Texts.Count > 0) DrawText(front, title.Texts[0], assets.Str(win.Bank ? "$s_store_title" : "$s_objectstore_title"), Vector2.Zero);
    }

    void DrawButton(Part p)
    {
        var b = win.Buttons[p.Index];
        var at = Vec(b.X, StoreWindow.ButtonY);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (pic.Texts.Count > 0) DrawText(p.Layer, pic.Texts[0], assets.Str(b.Label), at);
    }

    // ---- the slots

    /// <summary>The grounds under the slots the store has; past its end the window's own ground shows.</summary>
    void DrawGrounds()
    {
        int n = 0;
        while (n < win.ShownSlots && win.SlotAt(n) >= 0) n++;
        if (n == groundsShown) return;
        if (groundsShown < 0)
            for (int i = 0; i < win.ShownSlots; i++) RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, PlaceOf(i)));
        groundsShown = n;
        grounds.Clear();
        var ground = Only(pics, "export_slot", "m_defaultSlotBg");
        for (int i = 0; i < n; i++) DrawPicture(grounds, ground, PlaceOf(i));
    }

    Vector2 PlaceOf(int shown) { var (x, y) = win.SlotPlace(shown); return Vec(x, y); }

    protected override void DrawSlot(int shown) => DrawSlotLook(slots[shown], shown, win.ReadSlot(shown), win.Dragged >= 0 && win.Dragged == win.SlotAt(shown));
    protected override BagSlotLook ShownLook(int shown) => win.Look(shown);
    protected override BagSlotLook DraggedLook => host.DragSlot is >= 0 and var slot ? win.LookOf(slot) : null;

    void DrawClocks()
    {
        clocks.Clear();
        if (!win.Counting) return;
        for (int i = 0; i < win.ShownSlots; i++)
        {
            int slot = win.SlotAt(i);
            if (slot < 0) return;
            var (remain, total) = win.Cooldown(slot);
            if (total > 0) DrawClock(clocks, PlaceOf(i), win.Look(i), remain, total);
        }
    }

    // ---- the light of the slot under the mouse and the expand effect

    void StartEffects()
    {
        int shown = win.Hover.Part == StorePart.Slot ? win.ShownOf(win.Hover.Index) : -1;
        GlowOn(shown, shown >= 0 ? PlaceOf(shown) : Vector2.Zero);
        if (win.ExpandPlays == expandPlays) return;
        expandPlays = win.ExpandPlays;
        expandTime = 0;
        if (win.Bank) DrawExpand(0);
    }

    void DrawExpand(int f)
    {
        expandFrame = f;
        expand.Clear(); expandAdd.Clear();
        var pic = pics.Get(Expand, f, new Transform2D(0, new Vector2(-13, 477)), f);
        pic.Draw(expand.Id, Vector2.Zero, Colors.White);
        pic.Draw(expandAdd.Id, Vector2.Zero, Colors.White, true);
    }

    // ---- scroll bar, texts, search

    void DrawPlain(Part p)
    {
        // the thumb's picture is 25 high and stretched by its grid
        var place = p.Symbol == Thumb ? Stretch(1, (p.Index == 1 ? win.List : win.Scroll).ThumbHeight / 25) : Transform2D.Identity;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, place), PlaceOf(p));
    }

    Vector2 PlaceOf(Part p)
    {
        if (p == close) return Vec(StoreWindow.CloseX, StoreWindow.CloseY);
        if (p == go) return Vec(StoreWindow.GoX, StoreWindow.GoY);
        if (p == grip) return Vec(StoreWindow.Width - 16, win.Height - 16);   // its picture stands around its own middle
        var bar = p.Index == 1 ? win.List : win.Scroll;
        return Vec(bar.X, p.Symbol == Up ? bar.Y : p.Symbol == Thumb ? bar.ThumbY : bar.Y + bar.Arrow + bar.Track);
    }

    void DrawScroll()
    {
        var s = win.Scroll;
        Show(scrollUp, StateOf(new StoreHit(StorePart.ScrollUp), s.Last > 0 && s.First > 0));
        Show(scrollDown, StateOf(new StoreHit(StorePart.ScrollDown), s.Last > 0 && s.First < s.Last));
        if (s.ThumbHeight > 0) Show(thumb, ThumbState(StorePart.Thumb)); else Hide(thumb);
    }

    // the thumb stays pressed while the mouse drags it from beside the bar
    string ThumbState(StorePart part) => win.Pressed.Part == part ? "down" : win.Hover.Part == part ? "over" : "up";

    void DrawTexts()
    {
        texts.Clear();
        if (!win.Bank)
        {
            var name = Only(pics, dialog, "m_name").Texts;
            if (name.Count > 0) DrawText(texts, name[0], win.ItemName, Vector2.Zero);
            var comment = Only(pics, dialog, "m_comment").Texts;
            // better than the original on purpose: it cuts a line too long for the window, though its field has room for a third one
            if (comment.Count > 0) DrawAllLines(texts, comment[0], win.ItemDescription, Vector2.Zero);
            return;
        }
        var meso = Only(pics, dialog, "m_meso");
        DrawPicture(texts, meso, Vector2.Zero);
        if (meso.Texts.Count > 0) DrawText(texts, meso.Texts[0], win.Mesos, Vector2.Zero);
        var count = pics.Get(CountLabel);
        var at = Vec(StoreWindow.CountX, StoreWindow.CountY);
        DrawPicture(texts, count, at);
        if (count.Texts.Count > 0) DrawText(texts, count.Texts[0], win.Count, at);
    }

    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    void DrawSearch()
    {
        search.Clear(); searchAdd.Clear();
        var at = Vec(StoreWindow.SearchX, StoreWindow.SearchY);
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
            DrawPicture(search, pics.Get(Field, pics.State(Field, "default").End, SearchPlace), at);
            // the hint stands where the field's own text begins, at its own size; the original shows the string of the trophy
            // window's search here, which is a shorter one in Portuguese
            if (win.SearchText.Length == 0 && pics.Get(Field, 0).Texts is { Count: > 0 } t)
                DrawText(search, t[0] with { Rect = new Rect2(t[0].Rect.Position, new Vector2((float)(StoreWindow.GoX - StoreWindow.SearchX - StoreWindow.SearchTextX), t[0].Rect.Size.Y)), Style = t[0].Style.AsInput() },
                    assets.Str("$s_achieve_search"), at, HintColor);
        }
        Show(go, StateOf(new StoreHit(StorePart.SearchGo), true));
    }

    // ---- the names under the search field

    void DrawCandidates()
    {
        candidates.Clear();
        var s = win.List;
        int n = win.CandidateRows;
        for (int i = 0; i < rows.Length; i++)
            if (i < n) Show(rows[i], StateOf(new StoreHit(StorePart.Candidate, s.First + i), true)); else Hide(rows[i]);
        if (n == 0) { Hide(listUp); Hide(listDown); Hide(listThumb); return; }
        DrawPicture(candidates, pics.Get(List, 0, Stretch(StoreWindow.CandidateWidth / 20, StoreWindow.CandidateHeight * n / 20)),   // 20x20 in the library
            Vec(StoreWindow.CandidateX, StoreWindow.CandidateY));
        Show(listUp, StateOf(new StoreHit(StorePart.CandidateUp), s.First > 0));
        Show(listDown, StateOf(new StoreHit(StorePart.CandidateDown), s.First < s.Last));
        if (s.ThumbHeight > 0) Show(listThumb, ThumbState(StorePart.CandidateThumb)); else Hide(listThumb);
    }

    void DrawCandidate(Part p)
    {
        var at = Vec(StoreWindow.CandidateX, StoreWindow.CandidateY + p.Index * StoreWindow.CandidateHeight);
        // the row is 171 pixels wide in the library and stretched up to the list's bar; its text is not
        DrawPicture(p.Layer, pics.Get(Row, p.Frame, Stretch((StoreWindow.CandidateBarX - StoreWindow.CandidateX) / 171, 1)), at);
        var t = pics.Get(Row, p.Frame).Texts;
        int i = win.List.First + p.Index;
        if (t.Count > 0 && i < win.Candidates.Count)
            DrawText(p.Layer, t[0] with { Rect = new Rect2(5, 3, (float)StoreWindow.CandidateWidth - 30, t[0].Rect.Size.Y) }, win.Candidates[i], at);
    }
}
