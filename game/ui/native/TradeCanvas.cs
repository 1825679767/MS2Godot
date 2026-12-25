using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The trade window drawn natively: the picture of <see cref="TradeWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// My mesos are the runtime's own text field.</summary>
public sealed partial class TradeCanvas : NativeWindowCanvas
{
    public const string Movie = "uitradedialogex";
    const string Dialog = "UITradeDialogEx", MyRow = "UITradeDialogEx_my_tradeitemslot", PartnerRow = "UITradeDialogEx_target_tradeitemslot";
    const string LockButton = "UITradeDialogEx_btn_262TypeB", ConfirmButton = "export_btn_type_b", CancelButton = "export_btn_type_a", Exit = "export_btn_exit";
    const string MyMeso = "export_input_meso", PartnerMeso = "UITradeDialogEx_target_meso", TitleLabel = "export_label_title", Changed = "export_slot_search_on";
    const string TextField = "textField", ItemName = "m_itemName";
    /// <summary>The generated names of the cover over a locked side and of the lock between the two pictures.</summary>
    static string CoverOf(NativePictures p) => p.ClassOf(Dialog, "m_myLockCover");
    static string SealOf(NativePictures p) => p.ClassOf(Dialog, "m_lockIcon");
    /// <summary>The depths of the window's own symbol: the grounds lie under the first of the covers, the emblem and the pictures' frames over them.</summary>
    const int GroundsTo = 17, FramesFrom = 59;
    /// <summary>The light of the lock starts again from here while both sides are locked.</summary>
    const int SealAgain = 60;
    static readonly StringName NodeName = "TradeCanvas";

    readonly TradeWindow win;
    readonly TradeWindowHost host;
    readonly string coverSymbol, sealSymbol;
    readonly DrawLayer[] slots = new DrawLayer[TradeState.AllSlots], itemNames = new DrawLayer[TradeState.AllSlots];
    readonly DrawLayer[] covers = new DrawLayer[2], coverLights = new DrawLayer[2];
    DrawLayer back, sweep, rows, mesoLight, mesoFront, typed, partnerMeso, fees, front, names, profiles, seal, sealLight, latches;
    Part meso, lockButton, confirm, cancel, close;
    NativeFieldView field;

    public TradeCanvas(TradeWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        (coverSymbol, sealSymbol) = (CoverOf(pics), SealOf(pics));
        Name = NodeName;
        win.FinishTyping = f => As3View.FinishComposition(f);
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static readonly Transform2D MesoSize = Scaled(TradeWindow.MesoWidth / 90, 1), ButtonSize = Scaled(120 / 106.0, 1);

    // ---- the pictures

    static NativePicture Grounds(NativePictures p) => p.Part(Dialog, "grounds", static (n, _) => n == null, 0, Transform2D.Identity, to: GroundsTo);
    static NativePicture Frames(NativePictures p) => p.Part(Dialog, "frames", static (n, c) => n == null && c != Efc, 0, Transform2D.Identity, from: FramesFrom);
    static NativePicture RowOf(NativePictures p, bool mine) => p.Get(mine ? MyRow : PartnerRow, 0);
    /// <summary>A line for mesos in three: its ground, the light it takes with the keys, and the coin.</summary>
    static NativePicture MesoGround(NativePictures p, string symbol, int frame) => p.Part(symbol, "ground", static (_, _) => true, frame, MesoSize, to: MesoLightDepth - 1);
    static NativePicture MesoLight(NativePictures p, string symbol) => p.Part(symbol, "light", static (_, _) => true, p.State(symbol, "over").End, MesoSize, from: MesoLightDepth, to: MesoLightDepth);
    static NativePicture MesoFront(NativePictures p, string symbol) => p.Part(symbol, "front", static (_, _) => true, 0, MesoSize, from: MesoLightDepth + 1);
    const int MesoLightDepth = 2;

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        Grounds(p); Frames(p);
        AskTitleLight(p);
        p.Get(TitleLabel);
        foreach (bool mine in new[] { true, false }) RowOf(p, mine);
        foreach (string s in new[] { MyMeso, PartnerMeso })
        {
            MesoGround(p, s, 0); MesoLight(p, s); MesoFront(p, s);
            p.Get(s);
        }
        Rests(p, LockButton);
        Rests(p, Exit);
        foreach (string s in new[] { ConfirmButton, CancelButton })
        {
            Rests(p, s, f => p.Get(s, f, ButtonSize));
            Rests(p, s);
        }
        foreach (string s in new[] { CoverOf(p), SealOf(p) })
            for (int f = p.Timeline(s).Frames - 1; f >= 0; f--) p.Get(s, f);
        foreach (string s in TextNames) Only(p, Dialog, s);
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        p.Get(SlotOver);
    }

    const string MyFee = "m_myTradeFee", PartnerFee = "m_targetTradeFee", MyWords = "m_myMesoNumberString", PartnerWords = "m_targetMesoNumberString";
    const string Notice = "m_feeNotice", MyLock = "m_myLock", PartnerLock = "m_targetLock", MyName = "m_myName", PartnerName = "m_targetName";
    static readonly string[] TextNames = { MyFee, PartnerFee, MyWords, PartnerWords, Notice, MyLock, PartnerLock, MyName, PartnerName };

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }
    PictureText Field(string name) => Named(Only(pics, Dialog, name), name);

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer(); sweep = NewLayer(true);
        rows = NewLayer();
        for (int i = 0; i < slots.Length; i++)
        {
            var (x, y) = TradeWindow.RowPlace(i);
            slots[i] = NewLayer();
            RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, At(x + TradeWindow.IconInset, y + TradeWindow.IconInset)));
            itemNames[i] = NewLayer();
        }
        MakeGlow();
        partnerMeso = NewLayer();
        meso = NewPart(MyMeso, 0, DrawMeso);
        mesoLight = NewLayer(); mesoFront = NewLayer();
        typed = NewLayer();
        field = NewField(typed, win.Meso);
        fees = NewLayer();
        for (int i = 0; i < 2; i++) { covers[i] = NewLayer(); coverLights[i] = NewLayer(true); }
        front = NewLayer(); profiles = NewLayer(); names = NewLayer();
        seal = NewLayer(); sealLight = NewLayer(true);
        latches = NewLayer();
        lockButton = NewPart(LockButton, (int)TradeSpot.Lock, DrawLock);
        confirm = NewPart(ConfirmButton, (int)TradeSpot.Confirm, DrawButton);
        cancel = NewPart(CancelButton, (int)TradeSpot.Cancel, DrawButton);
        close = NewPart(Exit, (int)TradeSpot.Close, DrawButton);
        if (coverSymbol == null || sealSymbol == null) { pics.Fail("no lock"); return; }
        coverPlays[0] = coverPlays[1] = sealFrame = -1;
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        int changed = win.TakeSlots();
        if ((d & TradeDirty.Back) != 0) DrawBack();
        for (int i = 0; i < slots.Length; i++) if ((changed & 1 << i) != 0) DrawSlot(i);
        if ((d & TradeDirty.Names) != 0) DrawNames();
        if ((d & TradeDirty.Profiles) != 0) DrawProfiles();
        if ((d & TradeDirty.Fees) != 0) DrawFees();
        if ((d & TradeDirty.Mesos) != 0) DrawMesos();
        if ((d & TradeDirty.Latches) != 0) DrawLatches();
        if ((d & TradeDirty.Buttons) != 0)
        {
            if (win.Latched(true)) Hide(lockButton); else Show(lockButton, StateOf(TradeSpot.Lock));
            Show(confirm, StateOf(TradeSpot.Confirm));
            Show(cancel, StateOf(TradeSpot.Cancel));
            Show(close, StateOf(TradeSpot.Close));
        }
        if ((d & TradeDirty.Hover) != 0)
        {
            int slot = win.Hover.Part == TradeSpot.Slot ? win.Hover.Index : -1;
            var (x, y) = TradeWindow.RowPlace(Math.Max(0, slot));
            GlowOn(slot, At(x + TradeWindow.IconInset, y + TradeWindow.IconInset));
        }
    }

    string StateOf(TradeSpot spot)
    {
        var hit = new TradeHit(spot);
        return !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    }

    // ---- what they show

    void DrawBack()
    {
        back.Clear(); sweep.Clear(); rows.Clear(); front.Clear();
        DrawPicture(back, Grounds(pics), Vector2.Zero);
        DrawTitleLight(back, sweep);
        for (int i = 0; i < slots.Length; i++)
        {
            var (x, y) = TradeWindow.RowPlace(i);
            DrawPicture(rows, RowOf(pics, TradeState.IsMine(i)), At(x, y));
        }
        DrawPicture(front, Frames(pics), Vector2.Zero);
        DrawText(front, Named(pics.Get(TitleLabel), TextField), assets.Str("$s_trade_title"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
    }

    protected override BagSlotLook ShownLook(int shown) => win.Look(shown);
    protected override BagSlotLook DraggedLook => host.DragSlot < 0 ? null : win.Look(host.DragSlot);

    protected override void DrawSlot(int shown)
    {
        DrawSlotLook(slots[shown], shown, win.ReadSlot(shown), win.Dragged == shown);
        var l = itemNames[shown];
        l.Clear();
        var (x, y) = TradeWindow.RowPlace(shown);
        bool mine = TradeState.IsMine(shown);
        if (win.ItemName(shown) is { Length: > 0 } name) DrawRich(l, Named(RowOf(pics, mine), ItemName), name, At(x, y), middle: true, shrinks: true);
        if (!mine && win.ChangedSlot(shown)) DrawPicture(l, pics.Get(Changed), At(x + TradeWindow.IconInset, y + TradeWindow.IconInset));
    }

    void DrawNames()
    {
        names.Clear();
        DrawText(names, Field(MyName), win.NameOf(true), Vector2.Zero);
        DrawText(names, Field(PartnerName), win.NameOf(false), Vector2.Zero);
    }

    void DrawProfiles()
    {
        profiles.Clear();
        foreach (bool mine in new[] { true, false })
        {
            if (win.ProfileOf(mine) is not { Length: > 0 } path || image(path) is not { } face) continue;
            profiles.Pages.Add(face);
            RenderingServer.CanvasItemAddTextureRect(profiles.Id, new Rect2(At((mine ? TradeWindow.MyX : TradeWindow.PartnerX) + TradeWindow.ProfileInset, TradeWindow.ProfileY), At(TradeWindow.ProfileSize, TradeWindow.ProfileSize)), face.GetRid());
        }
    }

    void DrawFees()
    {
        fees.Clear();
        foreach (bool mine in new[] { true, false })
        {
            var (words, fee) = (Field(mine ? MyWords : PartnerWords), Field(mine ? MyFee : PartnerFee));
            // where mesos are not said in words, the fee stands in their line
            if (win.MesoLineOf(mine) is { Length: > 0 } line) DrawRich(fees, words, line, Vector2.Zero, middle: true, shrinks: true);
            else fee = fee with { Rect = new Rect2(new Vector2(fee.Rect.Position.X, words.Rect.Position.Y), fee.Rect.Size) };
            DrawRich(fees, fee, win.FeeOf(mine), Vector2.Zero, middle: true, shrinks: true);
        }
        DrawRich(fees, Field(Notice), win.FeeNotice, Vector2.Zero, middle: true, shrinks: true);
    }

    // ---- the mesos

    static Rect2 NumberRect(double x) => new(At(x + TradeWindow.NumberX, TradeWindow.MesoY + TradeWindow.NumberY), At(TradeWindow.NumberWidth, TradeWindow.NumberHeight));

    void DrawMesos()
    {
        Show(meso, win.Meso.Focused ? "focused" : win.Hover.Part == TradeSpot.Meso && win.Editable ? "over" : "default");
        var style = StyleOf(Named(pics.Get(MyMeso), TextField));
        field.Place(style, NumberRect(TradeWindow.MyX), assets.LineRatios(style.FontClass).Height * style.Size);
        partnerMeso.Clear();
        var at = At(TradeWindow.PartnerX, TradeWindow.MesoY);
        DrawPicture(partnerMeso, MesoGround(pics, PartnerMeso, 0), at);
        if (win.ChangedMeso) DrawPicture(partnerMeso, MesoLight(pics, PartnerMeso), at);
        DrawPicture(partnerMeso, MesoFront(pics, PartnerMeso), at);
        DrawText(partnerMeso, Named(pics.Get(PartnerMeso), TextField) with { Rect = NumberRect(TradeWindow.PartnerX), Margins = Vector2.Zero, Start = Vector2.Zero }, win.PartnerMeso, Vector2.Zero);
    }

    void DrawMeso(Part p)
    {
        mesoLight.Clear(); mesoFront.Clear();
        var at = At(TradeWindow.MyX, TradeWindow.MesoY);
        DrawPicture(p.Layer, MesoGround(pics, p.Symbol, 0), at);
        if (p.State != "default") DrawPicture(mesoLight, MesoLight(pics, p.Symbol), at);
        DrawPicture(mesoFront, MesoFront(pics, p.Symbol), at);
    }

    // ---- the locks

    // the frame a side's cover shows, -1 for none, and whether it runs
    readonly int[] coverPlays = { -1, -1 };
    readonly bool[] coverRuns = new bool[2];
    readonly double[] coverTime = new double[2];
    readonly bool[] covered = new bool[2];
    int sealFrame = -1;
    bool sealed_, sealRuns;
    double sealTime;

    protected override bool Moves => coverRuns[0] || coverRuns[1] || sealRuns || win.Meso.Focused;

    protected override void Move(double delta)
    {
        field.Frame(delta);
        for (int side = 0; side < 2; side++)
        {
            if (!coverRuns[side]) continue;
            coverTime[side] += delta;
            StepCover(side);
        }
        if (!sealRuns) return;
        int f = pics.Timeline(sealSymbol).Labels["lockAll"] + (int)((sealTime += delta) * Fps), last = pics.Timeline(sealSymbol).Frames - 1;
        if (f >= last) { sealRuns = false; LoopSeal(); }
        else if (f != sealFrame) DrawSeal(f);
    }

    void DrawLatches()
    {
        latches.Clear();
        if (win.Latched(true)) DrawRich(latches, Field(MyLock), assets.Str("$s_trade_lock"), Vector2.Zero, middle: true, shrinks: true);
        DrawRich(latches, Field(PartnerLock), assets.Str(win.Latched(false) ? "$s_trade_oppenet_lock" : "$s_trade_oppenet_wait"), Vector2.Zero, middle: true, shrinks: true);
        if (coverSymbol == null || sealSymbol == null) return;
        var cover = pics.Timeline(coverSymbol);
        for (int side = 0; side < 2; side++)
        {
            bool on = win.Latched(side == 1);
            if (on == covered[side] && Filled) { if (coverPlays[side] >= 0) DrawCover(side, coverPlays[side]); continue; }
            covered[side] = on;
            // a window that takes the place of another shows its locks at rest
            coverTime[side] = Filled ? 0 : cover.Frames / Fps;
            coverRuns[side] = true;
            StepCover(side);
        }
        bool both = win.BothLatched;
        if (both == sealed_ && Filled) { if (both && !sealRuns) LoopSeal(); else DrawSeal(sealFrame); return; }
        sealed_ = both;
        sealTime = 0;
        sealRuns = both && Filled;
        if (both && !Filled) LoopSeal();
        else DrawSeal(both ? pics.Timeline(sealSymbol).Labels["lockAll"] : 0);
    }

    void StepCover(int side)
    {
        var line = pics.Timeline(coverSymbol);
        int opens = line.Labels["unlock"], first = covered[side] ? 0 : opens, last = covered[side] ? opens - 1 : line.Frames - 1;
        int f = Math.Min(last, first + (int)(coverTime[side] * Fps));
        if (f == last) coverRuns[side] = false;
        if (f == last && !covered[side]) f = -1;
        if (f != coverPlays[side]) DrawCover(side, f);
    }

    void DrawCover(int side, int f)
    {
        coverPlays[side] = f;
        covers[side].Clear(); coverLights[side].Clear();
        if (f < 0) return;
        var pic = pics.Get(coverSymbol, f);
        var at = At(side == 1 ? TradeWindow.MyCoverX : TradeWindow.PartnerCoverX, TradeWindow.CoverY);
        DrawPicture(covers[side], pic, at);
        if (pic.HasAdd) DrawPicture(coverLights[side], pic, at, add: true);
    }

    Vector2 SealAt => pics.PlaceOf(Dialog, "m_lockIcon") ?? At(254, 118);

    void DrawSeal(int f)
    {
        sealFrame = Math.Max(0, f);
        seal.Clear(); sealLight.Clear();
        var pic = pics.Get(sealSymbol, sealFrame);
        DrawPicture(seal, pic, SealAt);
        if (pic.HasAdd) DrawPicture(sealLight, pic, SealAt, add: true);
    }

    /// <summary>The light over the closed lock goes on while both sides are locked: the renderer plays its frames.</summary>
    void LoopSeal()
    {
        seal.Clear(); sealLight.Clear();
        int frames = pics.Timeline(sealSymbol).Frames - SealAgain;
        for (int f = 0; f < frames; f++)
        {
            var pic = pics.Get(sealSymbol, SealAgain + f);
            RenderingServer.CanvasItemAddAnimationSlice(seal.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            DrawPicture(seal, pic, SealAt);
            RenderingServer.CanvasItemAddAnimationSlice(sealLight.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            if (pic.HasAdd) DrawPicture(sealLight, pic, SealAt, add: true);
        }
    }

    // ---- the buttons

    void DrawLock(Part p)
    {
        var (x, y, _, _) = TradeWindow.Box(TradeSpot.Lock);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, At(x, y));
        DrawRich(p.Layer, Named(pic, TextField), assets.Str("$s_trade_unlock"), At(x, y), middle: true, shrinks: true);
    }

    void DrawButton(Part p)
    {
        var spot = (TradeSpot)p.Index;
        var (x, y, width, _) = TradeWindow.Box(spot);
        if (spot == TradeSpot.Close) { DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(x, y)); return; }
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, ButtonSize), At(x, y));
        // the letters keep their width, the field is as much wider as the button
        var t = Named(pics.Get(p.Symbol, p.Frame), TextField);
        DrawText(p.Layer, t with { Rect = new Rect2(t.Rect.Position, t.Rect.Size + At(width - 106, 0)) },
            assets.Str(spot == TradeSpot.Confirm ? "$s_trade_confirm" : "$s_trade_cancel"), At(x, y));
    }
}
