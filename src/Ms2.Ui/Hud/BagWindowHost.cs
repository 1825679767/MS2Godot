using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bag window drawn by the engine, on the stage of the dialogs. It has no movie: its player holds one empty clip of the
/// window's size (what <see cref="UiController"/> places, layers, drags and hits), the search text field (which keeps the
/// runtime's editing, clipboard and input method) and the dragged item's picture. The mouse goes from that stage to
/// <see cref="BagWindow"/>, and what the window reports reaches <see cref="InventoryController"/> as the movie's callbacks do,
/// so the bag's rules and its packets are the same ones.
/// </summary>
public sealed class BagWindowHost : INativeWindowHost
{
    public const double StageWidth = 1680, StageHeight = 768;
    /// <summary>Movie frames a second of the player (its text caret and drags).</summary>
    public const int Fps = 60;
    /// <summary>The binding of the title bar's part the controller asks for.</summary>
    const string DragBarName = "m_dragBar";
    const uint TextColor = 0xffffff;

    public readonly BagWindow Window = new();
    public Player Player { get; }
    public AsMovieClip Entity { get; private set; }
    public AsTextField Search { get; private set; }
    /// <summary>The dragged item's picture (its content is drawn by the canvas), null when nothing is dragged.</summary>
    public AsSprite DragSprite { get; private set; }
    /// <summary>The slot whose item is dragged, -1 for none.</summary>
    public int DragSlot { get; private set; } = -1;
    /// <summary>The stage shared with the other dialogs.</summary>
    public UiStage Stage { get; private set; }

    readonly InventoryController controller;
    readonly Runtime rt;
    UiHost host;

    public BagWindowHost(InventoryController controller)
    {
        this.controller = controller;
        rt = new Runtime { Budget = 20_000_000 };
        Player = new Player(rt, new JsonObject
        {
            ["movie"] = controller.Movie, ["fps"] = Fps,
            ["stage"] = new JsonObject { ["width"] = StageWidth, ["height"] = StageHeight },
        });
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.TabSelected = controller.SelectTabButton;
        Window.SlotMembers = (slot, list) => controller.BuildSlotMembers(slot, true, list);
        Window.ItemAt = controller.ShownUidAt;
        Window.Hovered = OnHover;
        Window.Translate = key => Player.Translate?.Invoke(key) ?? key;
        Window.SlotDrag = StartSlotDrag;
        Window.ScrollSpeed = () => host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = () => { if (motion == Motion.Open) StopMotion(); Entity.startDrag(); Send("onStartDrag"); };
        Window.WindowDrop = () => Send("onStopDrag");
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.SearchFocus = on => Player.SetFocus(on ? Search : null, null);
        Window.WindowFocus = on => Player.SetFocus(on ? Entity : null, null);
        Window.SearchTextSet = text => { if (Search.text != text) Search.text = text; };
        controller.Native = Window;
    }

    object Send(string name, params object[] args)
    {
        var all = new object[args.Length + 1];
        all[0] = name;
        args.CopyTo(all, 1);
        return Player.External?.Invoke(Player.HostId, all);
    }

    // ---- the objects on the stage

    T Make<T>(string cls) where T : AsObject => (T)rt.GetClass(cls).Construct();

    AsSprite Box(AsContainer parent, string name, double width, double height)
    {
        var s = Make<AsSprite>("flash.display.Sprite");
        s.name = name;
        s.graphics.beginFill(0, 0);
        s.graphics.drawRect(0, 0, width, height);
        s.graphics.endFill();
        parent.addChild(s);
        return s;
    }

    AsObject Build(UiHost host)
    {
        this.host = host;
        if (Entity != null) return Entity;
        var e = Entity = Make<AsMovieClip>("flash.display.MovieClip");
        ((AsContainer)Player.Root).addChild(e);
        var panel = Box(e, "m_panel", BagWindow.Width, BagWindow.Height);
        var bar = Box(e, DragBarName, BagWindow.BarWidth, BagWindow.BarHeight);
        bar.mouseEnabled = false;
        e.SetDynamic("m_panel", panel);
        e.SetDynamic(DragBarName, bar);
        Function(e, "setDragBar", _ => { });
        Function(e, "startOpen", _ => StartMotion(true));
        Function(e, "startClose", _ => StartMotion(false));
        Function(e, "stopTweens", _ => StopMotion());
        Function(e, "stopOpenTweens", _ => { if (motion == Motion.Open) StopMotion(); });

        var f = Search = Make<AsTextField>("flash.text.TextField");
        f.name = "m_inputSearch";
        f.type = "input";
        f.maxChars = BagWindow.SearchMaxChars;
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        format.font = "$Font_SD_Neo_1"; format.size = 15; format.color = TextColor; format.align = "left";
        f.defaultTextFormat = format;
        e.addChild(f);
        const double Margin = 2;   // of a text field around its text
        f.x = BagWindow.SearchX + BagWindow.SearchTextX - Margin; f.y = BagWindow.SearchY + BagWindow.SearchTextY - Margin;
        f.width = BagWindow.SearchWidth - 2 * BagWindow.SearchTextX; f.height = BagWindow.SearchHeight - BagWindow.SearchTextY;
        Listen(f, "change", _ => { Window.SearchChanged(f.text); controller.OnSearchTextChanged(); });
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => Window.SearchFocusChanged(false));

        var stage = Player.Stage;
        Listen(stage, "mouseMove", Move);
        Listen(stage, "mouseDown", Down);
        Listen(stage, "mouseUp", Up);
        Listen(stage, "mouseWheel", ev => { if (Over(ev)) { var (x, y) = At(); Window.Wheel(x, y, Math.Sign(ev.delta)); } });
        Listen(stage, "rightMouseDown", ev => { if (DragSlot < 0 && Over(ev)) { var (x, y) = At(); Window.RightDown(x, y); } });
        Listen(stage, "rightMouseUp", ev => { if (DragSlot < 0 && Over(ev)) { var (x, y) = At(); Window.RightUp(x, y); } });
        Listen(e, "rollOut", _ => { if (Window.Pressed.Part == BagPart.None) Window.MouseGone(); });
        return e;
    }

    void Function(AsObject on, string name, Action<object[]> f) =>
        on.SetDynamic(name, new AsPlainFunction(rt, new NativeMethod(name, (_, a) => { f(a); return Rt.Undef; })));

    void Listen(AsObject on, string type, Action<AsMouseEvent> f) =>
        Player.Call(on, "addEventListener", new object[]
        {
            type, new AsPlainFunction(rt, new NativeMethod("bag." + type, (_, a) => { f(a.Length > 0 ? a[0] as AsMouseEvent : null); return Rt.Undef; })),
        });

    // ---- the mouse

    (double X, double Y) At() => Entity.GlobalToLocal(Player.MouseX, Player.MouseY);

    /// <summary>The event is on the window: an event of the free stage, or under another window, has the stage as its target.
    /// A window that is closing takes none.</summary>
    bool Over(AsMouseEvent ev)
    {
        if (motion == Motion.Close) return false;
        for (var o = ev?.target as AsDisplayObject; o != null; o = o.Parent) if (o == Entity) return true;
        return false;
    }

    void Move(AsMouseEvent ev)
    {
        if (DragSlot >= 0) return;
        if (!Over(ev) && Window.Pressed.Part == BagPart.None) { Window.MouseGone(); return; }
        var (x, y) = At();
        Window.MouseMove(x, y);
    }

    void Down(AsMouseEvent ev)
    {
        if (!Over(ev)) { Window.PressedOutside(); return; }
        HideTooltip();
        Send("OnTopMostLayer");
        var (x, y) = At();
        Window.MouseDown(x, y);
    }

    void Up(AsMouseEvent ev)
    {
        if (DragSlot >= 0) { EndSlotDrag(); return; }
        if (!Over(ev)) { Window.MouseGone(); return; }   // let go beside the window, or over one that covers this part of it
        var (x, y) = At();
        Window.MouseUp(x, y, Player.ShiftKeyDown);
    }

    // ---- an item dragged out of a slot

    /// <summary>Puts the window's slots on the stage the dialogs share.</summary>
    public void Join(UiStage stage)
    {
        Stage = stage;
        stage.SetNativeSlots(Player, SlotBindingAt);
    }

    /// <summary>The binding of the slot at a point of the player's stage, null where there is none.</summary>
    public string SlotBindingAt(double x, double y)
    {
        if (Entity == null) return null;
        var (lx, ly) = Entity.GlobalToLocal(x, y);
        return Window.HitTest(lx, ly) is { Part: BagPart.Slot } h ? InventoryController.SlotName(h.Index) : null;
    }

    /// <summary>What a finger finds at a point of the player's stage. The wheel moves the bag by a row of slots.</summary>
    public WindowLook Look(double x, double y)
    {
        if (Entity == null || motion == Motion.Close) return default;
        var (lx, ly) = Entity.GlobalToLocal(x, y);
        var h = Window.HitTest(lx, ly);
        double row = Window.LastRow > 0 && ly >= Window.SlotTop && ly < Window.SlotTop + BagWindow.ShownRows * BagWindow.SlotStep ? BagWindow.SlotStep : 0;
        switch (h.Part)
        {
            case BagPart.Slot:
                bool item = Window.ItemAt(h.Index) != 0;
                return new(FingerHit.Target, FingerSpot.Slot, row, item, item);
            case BagPart.Button:
                var b = Window.Buttons[h.Index];
                return new(!b.Enabled ? FingerHit.None : WindowTargets.IsRiskyName(b.Name) ? FingerHit.Risky : FingerHit.Target, FingerSpot.Plain);
            case BagPart.Close or BagPart.Tab or BagPart.Search or BagPart.SearchGo or BagPart.Count:
                return new(FingerHit.Target, FingerSpot.Plain);
            case BagPart.Candidate:
                return new(FingerHit.Target, FingerSpot.Plain, BagWindow.CandidateHeight);
            case BagPart.ScrollUp or BagPart.ScrollDown or BagPart.Thumb or BagPart.Track
                or BagPart.CandidateUp or BagPart.CandidateDown or BagPart.CandidateThumb or BagPart.CandidateTrack:
                return new(FingerHit.Target, FingerSpot.Handle);
            default:
                return new(FingerHit.None, FingerSpot.Plain, row);
        }
    }

    long dragUid;   // the item picked up

    void StartSlotDrag(int slot)
    {
        if (Stage == null || DragSlot >= 0) return;
        HideTooltip();
        var (x, y) = At();
        var s = Make<AsSprite>("flash.display.Sprite");
        Entity.addChild(s);
        s.x = x; s.y = y;   // the picture hangs from the mouse by its corner
        s.mouseEnabled = false;
        DragSprite = s;
        DragSlot = slot;
        dragUid = controller.ShownUidAt(slot);
        s.startDrag();
        Stage.StartNativeDrag(Player, s, InventoryController.SlotName(slot));
        Window.SetDragged(slot);
        Window.MouseGone();
    }

    void EndSlotDrag()
    {
        var s = DragSprite;
        bool same = controller.ShownUidAt(DragSlot) == dragUid;
        ClearDrag();
        // the callbacks name the slot: one that holds another item by now (the bag was sorted, its tab changed, the stack was
        // used up) must not drop that one
        if (same) Stage?.EndNativeDrag(Player, s); else Stage?.CancelNativeDrag(Player);
        var (x, y) = At();
        if (Player.MouseTarget(Player.MouseX, Player.MouseY) != null) Window.MouseMove(x, y);
    }

    void ClearDrag()
    {
        if (DragSprite is { } s)
        {
            s.stopDrag();
            s.Parent?.removeChild(s);
        }
        DragSprite = null;
        DragSlot = -1;
        Window.SetDragged(-1);
    }

    // ---- tooltips

    // the host gives every tooltip its own number, so the window needs one only
    const int TooltipId = 1;
    bool tooltipShown;
    long hoverUid;   // the item the mouse came to

    void OnHover(BagHit from, BagHit to)
    {
        HideTooltip();
        // a slot filled again under the mouse shows its tooltip anew, but not for another item that took the place of the one the
        // mouse came to
        long uid = to.Part == BagPart.Slot ? controller.FindSlotItem(InventoryController.SlotName(to.Index))?.Uid ?? 0 : 0;
        if (from == to && uid != 0 && hoverUid != 0 && uid != hoverUid) return;
        hoverUid = uid;
        if (host == null || DragSlot >= 0 || Window.Pressed.Part != BagPart.None) return;
        if (to.Part == BagPart.Slot)
        {
            if (Window.LookOf(to.Index) is not { Empty: false } || controller.GetSlotTooltip(InventoryController.SlotName(to.Index)) is not { } tip) return;
            var (x, y) = Window.SlotPlace(to.Index - Window.FirstRow * BagWindow.Columns);
            Tooltip(host.ToAs(tip), x, y, BagWindow.SlotSize, BagWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, x, y, width, height, align))
            Tooltip(host.Obj(("tooltip", "export_common_tooltip_tooltipText"), ("text", text), ("offsetX", 0), ("offsetY", 0),
                ("onDelay", 300), ("offDelay", 60000), ("tooltipAlign", align)), x, y, width, height);
    }

    void Tooltip(object what, double x, double y, double width, double height)
    {
        var (gx, gy) = Entity.LocalToGlobal(x, y);
        tooltipShown = true;
        Player.External?.Invoke("Tooltip", new[] { "createTooltip", TooltipId, what, host.Obj(("x", gx), ("y", gy), ("width", width), ("height", height)) });
    }

    void HideTooltip()
    {
        if (!tooltipShown) return;
        tooltipShown = false;
        Player.External?.Invoke("Tooltip", new object[] { "destroyTooltip", TooltipId });
    }

    // ---- the window's opening and closing motion

    enum Motion { None, Open, Close }
    const double OpenTime = 0.16, SettleTime = 0.08, CloseTime = 0.1, StartOffset = 25, TopOffset = 7, LongestStep = 0.05;
    Motion motion;
    double motionTime, motionScale, startOffset, topOffset, restY;

    /// <summary>Time has to pass for the window: it moves, or something in it counts.</summary>
    public bool Running => motion != Motion.None || Window.Counting;

    void StartMotion(bool open)
    {
        if (motion != Motion.None) StopMotion();
        bool snappy = host?.Model.EffectiveWindowAnimation == WindowAnimationMode.Snappy;
        motionScale = snappy ? WindowMotionOptions.SnappyDurationScale : 1;
        startOffset = StartOffset * (snappy ? WindowMotionOptions.SnappyStartOffsetScale : 1);
        topOffset = TopOffset * (snappy ? WindowMotionOptions.SnappyTopOffsetScale : 1);
        motion = open ? Motion.Open : Motion.Close;
        motionTime = 0;
        restY = Entity.y;
        // UiController.Resize ends an opening that runs, which it reads from this member
        Entity.SetDynamic("m_openTween", open ? Entity : null);
        Step(0);
        Window.Wake();
    }

    void StopMotion()
    {
        if (motion == Motion.None) return;
        motion = Motion.None;
        Entity.SetDynamic("m_openTween", null);
        Entity.y = restY;
        Entity.alpha = 1;
    }

    static double EaseOut(double t) => 1 - (1 - t) * (1 - t);

    void Step(double dt)
    {
        motionTime += dt;
        double t = motionTime / motionScale;
        if (motion == Motion.Close)
        {
            if (t < CloseTime)
            {
                double k = EaseOut(t / CloseTime);
                Entity.alpha = 1 - k;
                Entity.y = restY + startOffset * k;
                return;
            }
            motion = Motion.None;
            Entity.alpha = 0;
            Entity.y = restY;
            Send("OnEndClose");
        }
        else if (t < OpenTime)
        {
            double k = EaseOut(t / OpenTime);
            Entity.alpha = k;
            Entity.y = restY + startOffset - (startOffset + topOffset) * k;
        }
        else if (t < OpenTime + SettleTime)
        {
            Entity.alpha = 1;
            Entity.y = restY - topOffset * (1 - EaseOut((t - OpenTime) / SettleTime));
        }
        else StopMotion();
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass (only while <see cref="Running"/>). A long frame, as the one that built
    /// the window, does not skip its motion.</summary>
    public void Advance(double dt)
    {
        if (motion != Motion.None) Step(Math.Min(dt, LongestStep));
        Window.Advance(dt);
    }

    /// <summary>The window is hidden, its field changes or the player lost it: no drag, press or tooltip outlives that.</summary>
    public void Reset()
    {
        if (DragSprite != null)
        {
            Player.DrawnOnTop = null;
            Player.CancelDrag();
            ClearDrag();
            Stage?.CancelNativeDrag(Player);   // the windows that light up for a dragged item hear that it is over
        }
        Window.MouseGone();
        HideTooltip();
    }

    /// <summary>The closed bag's controller is kept (it answers its last tab), and held this window, its player and its view with
    /// it. Without the window it is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
