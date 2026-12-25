using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>What a window drawn by the engine takes from its <see cref="NativeWindowHost"/>: the mouse in its own units, and time.</summary>
public interface INativeWindow
{
    /// <summary>A mouse button is held on a part of the window.</summary>
    bool Pressing { get; }
    /// <summary>No tooltip may come now: a button is held, and the mouse did not come back to the part it is held on.</summary>
    bool TooltipWaits => Pressing;
    /// <summary>Something in the window runs by itself.</summary>
    bool Counting { get; }
    void Advance(double dt);
    /// <summary>Has the window drawn again, or its running parts looked at.</summary>
    void Wake();

    void MouseMove(double x, double y);
    void MouseGone();
    void MouseDown(double x, double y);
    void MouseUp(double x, double y, bool shift);
    void RightDown(double x, double y);
    void RightUp(double x, double y);
    /// <summary>Returns whether something under the mouse scrolls.</summary>
    bool Wheel(double x, double y, int steps);
    /// <summary>The mouse went down beside the window.</summary>
    void PressedOutside();

    /// <summary>What the window's parts sound like. A window that names nothing is silent, which its test does not let pass.</summary>
    PressSounds Sounds => null;
    /// <summary>The sound the left button going down at a place asks for: that of its part, null for a silent part and for one
    /// that takes no press now.</summary>
    string PressSound(double x, double y) => null;
}

/// <summary>What a canvas asks of what it draws: whether something of it has to be drawn again.</summary>
public interface IDrawn
{
    /// <summary>Something needs drawing (once until the marks are taken).</summary>
    Action Changed { get; set; }
    bool Dirty { get; }
    void MarkAll();
}

/// <summary>A window with a canvas of its own.</summary>
public interface IDrawnWindow : INativeWindow, IDrawn { }

/// <summary>
/// The stage side every window drawn by the engine shares. It has no movie: its player holds one empty clip of the window's size
/// (what <see cref="UiController"/> places, layers, drags and hits) and the dragged item's picture. The mouse goes from that stage
/// to the <see cref="INativeWindow"/>; what the window reports reaches its controller as the movie's callbacks do.
/// </summary>
public abstract partial class NativeWindowHost : INativeWindowHost
{
    /// <summary>Movie frames a second of the player (its text caret and drags).</summary>
    public const int Fps = 60;
    /// <summary>The binding of the title bar's part the controller asks for.</summary>
    const string DragBarName = "m_dragBar";

    public Player Player { get; }
    public AsMovieClip Entity { get; private set; }
    /// <summary>The dragged item's picture (its content is drawn by the canvas), null when nothing is dragged.</summary>
    public AsSprite DragSprite { get; private set; }
    /// <summary>The binding of the slot whose item is dragged, null for none.</summary>
    public string DragBinding { get; private set; }
    /// <summary>The stage shared with the other dialogs.</summary>
    public UiStage Stage { get; private set; }

    readonly INativeWindow window;
    AsSprite panel, bar;
    readonly Runtime rt;
    protected UiHost Host { get; private set; }

    protected NativeWindowHost(string movie, INativeWindow window, double stageWidth, double stageHeight)
    {
        this.window = window;
        rt = new Runtime { Budget = 20_000_000 };
        Player = new Player(rt, new JsonObject
        {
            ["movie"] = movie, ["fps"] = Fps,
            ["stage"] = new JsonObject { ["width"] = stageWidth, ["height"] = stageHeight },
        });
    }

    // ---- what a window says about itself

    /// <summary>The sizes of the window and of its title bar.</summary>
    protected abstract (double Width, double Height, double BarWidth, double BarHeight) Sizes { get; }
    /// <summary>Where the window and its title bar begin: a panel may reach above or left of the point the window is placed by.</summary>
    protected virtual (double X, double Y, double BarX, double BarY) Places => default;
    /// <summary>The size the window gives when it is put beside another one or kept on the stage, for a window that counts more than
    /// its panel; null: the panel's.</summary>
    protected virtual (double Width, double Height)? OuterSize => null;
    /// <summary>Puts further objects on the window's clip (a text field).</summary>
    protected virtual void Built(AsMovieClip entity) { }
    /// <summary>The binding of the slot at a place of the window, null where there is none.</summary>
    protected virtual string SlotAt(double x, double y) => null;
    /// <summary>The title bar lies at a place of the window: the mouse is the move cursor there.</summary>
    protected virtual bool BarAt(double x, double y) => false;
    /// <summary>What a finger finds at a place of the window: what a tap takes, what a drag scrolls, and which other clicks it has.
    /// Null for a window made for fingers: it gets them as the mouse and finds its parts itself.</summary>
    protected abstract WindowLook? Finds(double x, double y);
    /// <summary>A link of a text lies at a place of the window.</summary>
    protected virtual bool LinkAt(double x, double y) => false;

    /// <summary>The mouse cursor over a place of the window.</summary>
    protected virtual uint CursorAt(double x, double y) => BarAt(x, y) ? CursorDelegate.Move : LinkAt(x, y) ? CursorDelegate.Interact : CursorDelegate.Hand;
    /// <summary>A press on the window brings it over the other dialogs.</summary>
    protected virtual bool RaisedByPress => true;
    /// <summary>The seconds of a window that fades in and out where it stands; null for one that slides.</summary>
    protected virtual (double Open, double Close)? FadeOnly => null;
    /// <summary>The window is seen in full until it is gone; what it draws may fade by itself.</summary>
    protected virtual bool FadesItself => false;
    /// <summary>The item in a slot, 0 for none.</summary>
    protected virtual long ItemIn(string binding) => 0;
    /// <summary>The slot whose item is being dragged changed (null: no drag).</summary>
    protected virtual void Dragged(string binding) { }

    protected object Send(string name, params object[] args)
    {
        var all = new object[args.Length + 1];
        all[0] = name;
        args.CopyTo(all, 1);
        return Player.External?.Invoke(Player.HostId, all);
    }

    protected string Localize(string key) => Player.Translate?.Invoke(key) ?? key;
    /// <summary>The text of a key as a movie's Common.getFormatText finds it (<see cref="UiHost"/>'s format callback): "s_" is a common
    /// string, empty when the data has none, everything else <see cref="Localize"/>'s.</summary>
    protected string TextOf(string key) => key.StartsWith("s_", StringComparison.Ordinal) ? Host?.Model.Tables.Common(key) ?? "" : Localize(key);

    /// <summary>The window is dragged by its title bar.</summary>
    protected void StartWindowDrag() { if (motion == Motion.Open) StopMotion(); Entity.startDrag(); Send("onStartDrag"); }
    protected void StopWindowDrag() => Send("onStopDrag");

    // ---- the objects on the stage

    protected T Make<T>(string cls) where T : AsObject => (T)rt.GetClass(cls).Construct();

    /// <summary>A field for typed white text of a size in the window's clip. The size is the window's own: a field the text size option
    /// makes larger would have its caret where the letters of 100 % end.</summary>
    protected AsTextField TextInput(AsMovieClip e, string name, double size, int maxChars)
    {
        var f = Make<AsTextField>("flash.text.TextField");
        (f.name, f.type, f.maxChars, f.HasChosenSize) = (name, "input", maxChars, true);
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        (format.font, format.size, format.color, format.align) = ("$Font_SD_Neo_1", size, 0xffffffu, "left");
        f.defaultTextFormat = format;
        e.addChild(f);
        return f;
    }

    protected AsSprite Box(AsContainer parent, string name, double width, double height)
    {
        var s = Make<AsSprite>("flash.display.Sprite");
        s.name = name;
        s.graphics.beginFill(0, 0);
        s.graphics.drawRect(0, 0, width, height);
        s.graphics.endFill();
        parent.addChild(s);
        return s;
    }

    protected AsObject Build(UiHost host)
    {
        Host = host;
        if (Entity != null) return Entity;
        var e = Entity = Make<AsMovieClip>("flash.display.MovieClip");
        ((AsContainer)Player.Root).addChild(e);
        // a window that has no size yet still gets boxes: one drawn 0 wide could never be made wider
        var (width, height, barWidth, barHeight) = Sizes;
        panel = Box(e, "m_panel", Math.Max(width, 1), Math.Max(height, 1));
        bar = Box(e, DragBarName, Math.Max(barWidth, 1), Math.Max(barHeight, 1));
        bar.mouseEnabled = false;
        (panel.x, panel.y, bar.x, bar.y) = Places;
        if (OuterSize == null) e.SetDynamic("m_panel", panel);
        else
        {
            Answer(e, "getWindowWidth", () => OuterSize?.Width);
            Answer(e, "getWindowHeight", () => OuterSize?.Height);
        }
        e.SetDynamic(DragBarName, bar);
        Resize();
        Function(e, "setDragBar", _ => { });
        Function(e, "startOpen", _ => StartMotion(true));
        Function(e, "startClose", _ => StartMotion(false));
        Function(e, "stopTweens", _ => StopMotion());
        Function(e, "stopOpenTweens", _ => { if (motion == Motion.Open) StopMotion(); });
        Built(e);
        host.Cursor?.Watch(() => motion == Motion.Close ? CursorDelegate.Hand : CursorAt(At().X, At().Y), () => SlotAt(At().X, At().Y) is { } slot && ItemIn(slot) != 0);

        var stage = Player.Stage;
        Listen(stage, "mouseMove", Move);
        Listen(stage, "mouseDown", Down);
        Listen(stage, "mouseUp", Up);
        Listen(stage, "mouseWheel", ev => { if (Over(ev)) { var (x, y) = At(); window.Wheel(x, y, Math.Sign(ev.delta)); } });
        Listen(stage, "rightMouseDown", ev =>
        {
            if (DragBinding == null && Over(ev)) { var (x, y) = At(); window.RightDown(x, y); }
            else window.RightUp(-1, -1);   // an earlier press whose release was never heard is over
        });
        Listen(stage, "rightMouseUp", ev =>
        {
            if (DragBinding != null) return;
            // let go beside the window: the press ends there, at no place of the window
            var (x, y) = Over(ev) ? At() : (-1, -1);
            window.RightUp(x, y);
        });
        Listen(e, "rollOut", _ => { if (!window.Pressing && !padOn) window.MouseGone(); });
        Listen(e, "rollOver", Move);   // a window over the resting mouse closed: no mouse move says so
        return e;
    }

    /// <summary>The window's size changed.</summary>
    protected void Resize()
    {
        if (Entity == null) return;
        var (width, height, barWidth, barHeight) = Sizes;
        var (x, y, barX, barY) = Places;
        static void Set(AsSprite s, double x, double y, double w, double h) => (s.x, s.y, s.width, s.height) = (x, y, w, h);
        Set(panel, x, y, width, height);
        Set(bar, barX, barY, barWidth, barHeight);
    }

    protected void Function(AsObject on, string name, Action<object[]> f) =>
        on.SetDynamic(name, new AsPlainFunction(rt, new NativeMethod(name, (_, a) => { f(a); return Rt.Undef; })));

    void Answer(AsObject on, string name, Func<object> f) =>
        on.SetDynamic(name, new AsPlainFunction(rt, new NativeMethod(name, (_, _) => f())));

    protected void Listen(AsObject on, string type, Action<AsMouseEvent> f) =>
        Player.Call(on, "addEventListener", new object[]
        {
            type, new AsPlainFunction(rt, new NativeMethod("window." + type, (_, a) => { f(a.Length > 0 ? a[0] as AsMouseEvent : null); return Rt.Undef; })),
        });

    // ---- the mouse

    protected (double X, double Y) At() => Entity.GlobalToLocal(Player.MouseX, Player.MouseY);

    /// <summary>A window that is closing takes no finger, as it takes no mouse.</summary>
    public WindowLook Look(double x, double y)
    {
        if (Entity == null || motion == Motion.Close) return default;
        var (lx, ly) = Entity.GlobalToLocal(x, y);
        if (Finds(lx, ly) is not { } look) return default;
        // a row is told in the window's own units, a finger moves in the stage's
        if (look.Row > 0) look = look with { Row = Math.Abs(Entity.LocalToGlobal(0, look.Row).Y - Entity.LocalToGlobal(0, 0).Y) };
        // the window's own ground is a place on it too: only beside a window is the finger the mouse
        return look.Spot == FingerSpot.Raw ? look with { Spot = FingerSpot.Plain } : look;
    }

    /// <summary>The event is on the window: an event of the free stage, or under another window, has the stage as its target.
    /// A window that is closing takes none.</summary>
    bool Over(AsMouseEvent ev)
    {
        if (motion == Motion.Close) return false;
        for (var o = ev?.target as AsDisplayObject; o != null; o = o.Parent) if (o == Entity) return true;
        return false;
    }

    /// <summary>The window's parts light up under the mouse while one of its own items is dragged over them.</summary>
    protected virtual bool HoversInDrag => false;

    void Move(AsMouseEvent ev)
    {
        if (padOn || DragBinding != null && !HoversInDrag) return;
        if (!Over(ev) && !window.Pressing) { window.MouseGone(); return; }
        var (x, y) = At();
        window.MouseMove(x, y);
    }

    void Down(AsMouseEvent ev)
    {
        if (!Over(ev)) { window.PressedOutside(); return; }
        HideTooltip();
        if (RaisedByPress) Send("OnTopMostLayer");
        var (x, y) = At();
        UiSound.Play(window.PressSound(x, y));   // before the press: a step to the end of the list switches the arrow off
        window.MouseDown(x, y);
    }

    void Up(AsMouseEvent ev)
    {
        if (DragBinding != null) { EndSlotDrag(); return; }
        var (x, y) = At();
        if (!Over(ev)) { LetGoBeside(x, y); return; }
        window.MouseUp(x, y, Player.ShiftKeyDown);
    }

    /// <summary>The button came up beside the window, or over one that covers this part of it.</summary>
    protected virtual void LetGoBeside(double x, double y) => window.MouseGone();

    // ---- an item dragged out of a slot

    /// <summary>Puts the window's slots on the stage the dialogs share.</summary>
    public void Join(UiStage stage)
    {
        Stage = stage;
        stage.SetNativeSlots(Player, SlotBindingAt);
        if (TakesDrops) stage.SetNativeDrops(Player, binding => { if (motion != Motion.Close) Dropped(binding); });
    }

    /// <summary>Whether the window takes what another window drops anywhere on it (<see cref="Dropped"/>); a window that is
    /// closing takes none.</summary>
    protected virtual bool TakesDrops => false;

    /// <summary>A slot of another window, by its binding, was dropped on this one.</summary>
    protected virtual void Dropped(string binding) { }

    /// <summary>The binding of the slot at a point of the player's stage, null where there is none; a window that is closing has none.</summary>
    public string SlotBindingAt(double x, double y)
    {
        if (Entity == null || motion == Motion.Close) return null;
        var (lx, ly) = Entity.GlobalToLocal(x, y);
        return SlotAt(lx, ly);
    }

    long dragUid;   // the item picked up

    protected void StartSlotDrag(string binding)
    {
        if (Stage == null || DragBinding != null) return;
        HideTooltip();
        var (x, y) = At();
        var s = Make<AsSprite>("flash.display.Sprite");
        Entity.addChild(s);
        s.x = x; s.y = y;   // the middle of the picture is under the mouse, whatever point of the slot was pressed
        s.mouseEnabled = false;
        DragSprite = s;
        DragBinding = binding;
        dragUid = ItemIn(binding);
        s.startDrag();
        Stage.StartNativeDrag(Player, s, binding);
        Dragged(binding);
        window.MouseGone();
    }

    /// <summary>For a window whose slots were filled again: when the picked up item left its slot the drag goes on without a
    /// picture, no slot looks as if it gave its item, and letting go moves nothing.</summary>
    protected void CheckDragged()
    {
        if (DragSprite == null || ItemIn(DragBinding) == dragUid) return;
        dragUid = -1;
        DragSprite.visible = false;
        Dragged(null);
    }

    void EndSlotDrag()
    {
        var s = DragSprite;
        bool same = ItemIn(DragBinding) == dragUid;
        ClearDrag();
        // the callbacks name the slot: one that holds another item by now (the bag was sorted, its tab changed, the stack was
        // used up) must not drop that one; and a window that is closing gives nothing away
        if (same && motion != Motion.Close) Stage?.EndNativeDrag(Player, s); else Stage?.CancelNativeDrag(Player);
        var (x, y) = At();
        if (HoversInDrag) window.MouseGone();   // the part under the mouse is lit already: its tooltip comes with the move onto it
        if (Player.MouseTarget(Player.MouseX, Player.MouseY) != null) window.MouseMove(x, y);
    }

    void ClearDrag()
    {
        if (DragSprite is { } s)
        {
            s.stopDrag();
            s.Parent?.removeChild(s);
        }
        DragSprite = null;
        DragBinding = null;
        Dragged(null);
    }

    // ---- tooltips

    // the host gives every tooltip its own number, so the window needs one only
    const int TooltipId = 1, PinnedTooltipId = 2;
    bool tooltipShown;
    long hoverUid;   // the item the mouse came to

    /// <summary>The mouse came to another part (or the part under it changed): the old tooltip goes. Returns whether a new one may
    /// come: a slot filled again under the mouse shows its tooltip anew, but not for another item that took the place of the one
    /// the mouse came to. The pad's focus was put on the slot itself, so there it is the tooltip of what is in it now.</summary>
    protected bool NextTooltip(bool samePart, long uid)
    {
        HideTooltip();
        if (samePart && !padOn && uid != 0 && hoverUid != 0 && uid != hoverUid) return false;
        hoverUid = uid;
        return Host != null && DragBinding == null && !window.TooltipWaits;
    }

    /// <param name="offDelay">How long it stays in ms; null: as long as the tooltip layer keeps one by itself.</param>
    protected void TextTooltip(string text, double x, double y, double width, double height, int align, int? offDelay = 60000)
    {
        var tip = Host.Obj(("tooltip", "export_common_tooltip_tooltipText"), ("text", text), ("offsetX", 0), ("offsetY", 0), ("onDelay", 300), ("tooltipAlign", align));
        if (offDelay is { } ms) tip.SetDynamic("offDelay", ms);
        Tooltip(tip, x, y, width, height);
    }

    /// <summary>What a tooltip's place takes a part's size times. The original's movies give the part's own size, also when they are scaled;
    /// only a window that we draw smaller than the original gives its scale.</summary>
    protected virtual double PartScale => 1;

    protected void Tooltip(object what, double x, double y, double width, double height)
    {
        var (gx, gy) = Entity.LocalToGlobal(x, y);
        (width, height) = (width * PartScale, height * PartScale);
        tooltipShown = true;
        Player.External?.Invoke("Tooltip", new[] { "createTooltip", TooltipId, what, Host.Obj(("x", gx), ("y", gy), ("width", width), ("height", height)) });
    }

    /// <summary>A tooltip that stays until its own close button is pressed (its data asks for one), beside the hover tooltip.</summary>
    protected void PinTooltip(object what, double x, double y) =>
        Player.External?.Invoke("Tooltip", new[] { "createTooltip", PinnedTooltipId, what, Host.Obj(("x", x), ("y", y), ("width", 0d), ("height", 0d)) });

    protected void HideTooltip()
    {
        if (!tooltipShown) return;
        tooltipShown = false;
        Player.External?.Invoke("Tooltip", new object[] { "destroyTooltip", TooltipId });
    }

    // ---- the window's opening and closing motion

    enum Motion { None, Open, Close }
    const double OpenTime = 0.16, SettleTime = 0.08, CloseTime = 0.1, StartOffset = 25, TopOffset = 7, LongestStep = 0.05;
    Motion motion;
    double motionTime, motionScale, startOffset, topOffset, restY, openTime, settleTime, closeTime;

    /// <summary>Time has to pass for the window: it moves, or something in it counts.</summary>
    public bool Running => motion != Motion.None || window.Counting;

    void StartMotion(bool open)
    {
        if (motion != Motion.None) StopMotion();
        if (!open && Player.Focus is AsTextField) Player.SetFocus(null, null);     // the keys are the game's again
        bool snappy = Host?.Model.EffectiveWindowAnimation == WindowAnimationMode.Snappy;
        motionScale = snappy ? WindowMotionOptions.SnappyDurationScale : 1;
        startOffset = StartOffset * (snappy ? WindowMotionOptions.SnappyStartOffsetScale : 1);
        topOffset = TopOffset * (snappy ? WindowMotionOptions.SnappyTopOffsetScale : 1);
        (openTime, settleTime, closeTime) = (OpenTime, SettleTime, CloseTime);
        if (FadeOnly is { } fade) (startOffset, topOffset, openTime, settleTime, closeTime) = (0, 0, fade.Open, 0, fade.Close);
        motion = open ? Motion.Open : Motion.Close;
        motionTime = 0;
        restY = Entity.y;
        // UiController.Resize ends an opening that runs, which it reads from this member
        Entity.SetDynamic("m_openTween", open ? Entity : null);
        Step(0);
        window.Wake();
    }

    void StopMotion()
    {
        if (motion == Motion.None) return;
        motion = Motion.None;
        Entity.SetDynamic("m_openTween", null);
        Entity.y = restY;
        Entity.alpha = 1;
    }

    /// <summary>Where the window stands without its motion.</summary>
    protected (double X, double Y) Rest
    {
        get => (Entity.x, motion == Motion.None ? Entity.y : restY);
        set
        {
            double moved = value.Y - Rest.Y;
            Entity.x = value.X;
            Entity.y += moved;
            restY = value.Y;
        }
    }

    static double EaseOut(double t) => 1 - (1 - t) * (1 - t);

    void Step(double dt)
    {
        motionTime += dt;
        double t = motionTime / motionScale;
        if (motion == Motion.Close)
        {
            if (t < closeTime)
            {
                double k = EaseOut(t / closeTime);
                Entity.alpha = FadesItself ? 1 : 1 - k;
                Entity.y = restY + startOffset * k;
                return;
            }
            motion = Motion.None;
            Entity.alpha = 0;
            Entity.y = restY;
            Send("OnEndClose");
        }
        else if (t < openTime)
        {
            double k = EaseOut(t / openTime);
            Entity.alpha = k;
            Entity.y = restY + startOffset - (startOffset + topOffset) * k;
        }
        else if (t < openTime + settleTime)
        {
            Entity.alpha = 1;
            Entity.y = restY - topOffset * (1 - EaseOut((t - openTime) / settleTime));
        }
        else StopMotion();
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass (only while <see cref="Running"/>). A long frame, as the one that built
    /// the window, does not skip its motion.</summary>
    public void Advance(double dt)
    {
        if (motion != Motion.None) Step(Math.Min(dt, LongestStep));
        window.Advance(dt);
    }

    /// <summary>The window is hidden, its field changes or the player lost it: no drag, press or tooltip outlives that.</summary>
    public void Reset()
    {
        Host?.Cursor?.WindowGone();
        if (DragSprite != null)
        {
            Player.DrawnOnTop = null;
            Player.CancelDrag();
            ClearDrag();
            Stage?.CancelNativeDrag(Player);   // the windows that light up for a dragged item hear that it is over
        }
        window.MouseGone();
        HideTooltip();
    }

    /// <summary>The dialog is freed. Its controller may be kept (it answers for the closed window) and must then hold neither this
    /// host nor the window: a kept one keeps the player and the view with it.</summary>
    public abstract void Release();
}
