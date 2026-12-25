using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The message boxes drawn by the engine, on a stage of their own (<see cref="NativeWindowHost"/>): the box's clip in the middle of
/// it, or where the last notice was left, and under a modal box a sheet that takes the presses beside the box. Only behind the quit
/// question the stage becomes dark.
/// The answers reach <see cref="MessageBoxController"/> as the movie's callbacks do.
/// </summary>
public sealed partial class MessageBoxWindowHost : NativeWindowHost
{
    /// <summary>
    /// The controller of the drawn boxes' own stage. The movie's controller drives the movie's; this one only brings the callbacks of
    /// the drawn box to it, and the stage's new size to the box.
    /// </summary>
    public sealed class Side : UiController
    {
        readonly MessageBoxController boxes;
        internal MessageBoxWindowHost Shell;
        public Side(MessageBoxController boxes) => this.boxes = boxes;

        public override string Movie => boxes.Movie;
        public override string TypeName => boxes.TypeName;
        public override bool FullViewportOverlay => true;
        public override bool KeysWhileTextFocused => true;
        public override bool OpensKeyboard => boxes.OpensKeyboard;
        public override bool VisibleOnLoad => false;
        public override int LoadLayer => boxes.LoadLayer;
        protected override bool IsDialog => false;
        protected override string EntityMethod => "startOpen";
        public override AsObject FindEntity() => Shell?.Build(Host);
        public override void Layout(double stageW, double stageH) => Shell?.StageChanged();
        /// <summary>A box of the size for a phone is drawn larger than it is laid out.</summary>
        public override DialogRect ShownBounds()
        {
            var b = base.ShownBounds();
            float scale = (float)(Shell?.Window.Scale ?? 1);
            return new DialogRect(b.X, b.Y, b.Width * scale, b.Height * scale);
        }

        public override bool OnCallback(string name, object[] args)
        {
            // the motion's end is the window's to hear: it tells the controller itself
            if (name.Equals("OnEndClose", StringComparison.OrdinalIgnoreCase)) { Shell?.Window.EndClose(); return true; }
            if (name.Equals("onStartDrag", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.Equals("onStopDrag", StringComparison.OrdinalIgnoreCase)) { Shell?.Entity?.stopDrag(); return true; }
            return boxes.OnCallback(name, args);
        }
        public override IDictionary<string, object> GetSlotTooltip(string name) => boxes.GetSlotTooltip(name) ?? base.GetSlotTooltip(name);
    }

    public readonly MessageBoxWindow Window;
    /// <summary>The controller this window's stage is loaded with.</summary>
    public readonly Side Controller;
    readonly MessageBoxController boxes;
    /// <summary>The sheet under a modal box: it takes the presses, and shows nothing but <see cref="Dark"/>.</summary>
    public AsSprite Sheet { get; private set; }
    /// <summary>The dark square behind the box that is a scene, null for every other box. As the movie places it: from a unit outside
    /// the corner, as wide as the stage and a unit more on each side; its lower part is under the screen.</summary>
    public (double X, double Y, double Side)? Dark => Window.Box is { Modal: true } && Window.Layout is { Staged: true } ? (-1, -1, Math.Max(stage.Width, stage.Height) + 2) : null;
    public (double Width, double Height) StageSize => stage;

    public MessageBoxWindowHost(MessageBoxController boxes, MessageBoxWindow window) : base(boxes.Movie, window, 1280, 720)
    {
        this.boxes = boxes;
        Window = window;
        Controller = new Side(boxes) { Shell = this };
        // straight to the boxes' controller: it may close this box and open the next one before the call returns
        Window.Report = (name, args) => boxes.OnCallback(name, args);
        Window.Translate = Localize;
        Window.NewField = () => Host?.Obj();
        Window.Stage = () => (Player.StageW, Player.StageH);
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.Standing = () => Entity == null ? (0, 0, 0) : (Rest.X, Rest.Y, Entity.visible ? Entity.alpha : 0);
        Window.Opened = Opened;
        Window.Resized = Follow;
        Window.Leaving = Leave;
        Window.Gone = Gone;
        Window.Shown = Show;
        Window.Hovered = OnHover;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = Dropped;
    }

    public override void Release()
    {
        if (boxes.Native == Window) boxes.DropNative(openAgain: false);
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => Window.Laid is { } box ? (box.Width, box.Height, 0, 0) : (1, 1, 0, 0);   // a panel made without a size could not be sized later
    protected override bool RaisedByPress => false;
    // the box with a picture of its own (msgbox_monologue) fades, every other one slides (measured on the movie)
    protected override (double Open, double Close)? FadeOnly => Window.Layout switch { { Staged: true } => (0, StageClose), { Painted: true } => (0.8, 0.35), _ => null };
    // the scene of the quit question brings its own timeline; the controller waits half a second for its end, so its last frame is this one
    public const double StageClose = 14 / 30.0;
    protected override bool FadesItself => Window.Layout?.Staged == true;
    /// <summary>How many times faster than the original the player wants windows to move, 0 for no movement at all.</summary>
    public double Pace => Host?.Model.EffectiveWindowAnimation switch { WindowAnimationMode.Instant => 0, WindowAnimationMode.Snappy => 1 / WindowMotionOptions.SnappyDurationScale, _ => 1 };

    /// <summary>In a message box every part that takes a press belongs to a decision (<see cref="WindowTargets"/>). A box of the size
    /// for a phone finds its parts itself.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        if (Window.Phone != null) return null;
        var h = Window.HitTest(x, y);
        double row = Window.HasScroll && Window.Scroll.Last > 0 && Window.Laid.Message.Holds(x, y) ? Window.Laid.Line : 0;
        return h.Part switch
        {
            BoxSpot.ScrollUp or BoxSpot.ScrollDown or BoxSpot.ScrollThumb or BoxSpot.ScrollTrack => new(Window.Enabled(h) ? FingerHit.Risky : FingerHit.None, FingerSpot.Handle, Off: !Window.Enabled(h)),
            BoxSpot.None or BoxSpot.Panel => new(FingerHit.None, FingerSpot.Plain, row),
            BoxSpot.Slot or BoxSpot.Needed => new(FingerHit.None, FingerSpot.Slot),   // it only has a tooltip
            BoxSpot.Link => new(FingerHit.Target, FingerSpot.Plain),
            _ => new(Window.Enabled(h) ? FingerHit.Risky : FingerHit.None, FingerSpot.Plain, Off: !Window.Enabled(h)),
        };
    }

    protected override bool LinkAt(double x, double y) => Window.HitTest(x, y).Part == BoxSpot.Link;

    protected override void Built(AsMovieClip entity)
    {
        var root = (AsContainer)Player.Root;
        Sheet = Box(root, "m_blackBg", 1, 1);
        root.setChildIndex(Sheet, 0);
        Sheet.visible = entity.visible = false;
        Window.Give(new NativeTextField(Player, entity, "m_textInput", 15), new NativeTextField(Player, entity, "m_textInput2", 15));
        Window.ShiftDown = () => Player.ShiftKeyDown;
    }

    // ---- where the box stands

    /// <summary>The place was chosen, by the player's hand or as the last notice's; else the box keeps to the middle.</summary>
    bool placed;
    (double Width, double Height) stage;

    void Opened()
    {
        if (Entity == null) return;
        stage = (Player.StageW, Player.StageH);
        placed = false;
        double x = 0, y = 0;
        if (Window.Box.Saved is { StageWidth: > 0, StageHeight: > 0 } last)
            (placed, x, y) = (true, Math.Floor(last.X * stage.Width / last.StageWidth), Math.Floor(last.Y * stage.Height / last.StageHeight));
        Entity.scaleX = Entity.scaleY = Window.Scale;
        Resize();
        Stand(x, y);
        Spread();
        Sheet.visible = Window.Box.Modal;
        Entity.visible = true;
        if (Moves) Player.Call(Entity, "startOpen", Array.Empty<object>());
    }

    bool Moves => Host?.Model.EffectiveWindowAnimation != WindowAnimationMode.Instant;

    void Stand(double x, double y)
    {
        double width = Window.Laid.Width * Window.Scale, height = Window.Laid.Height * Window.Scale;
        if (!placed) (x, y) = (Math.Floor((stage.Width - width) / 2), Math.Floor((stage.Height - height) / 2));
        Rest = (Math.Max(0, Math.Min(x, stage.Width - width)), Math.Max(0, Math.Min(y, stage.Height - height)));
    }

    void Spread() => (Sheet.width, Sheet.height) = (stage.Width, stage.Height);

    /// <summary>The box has another size.</summary>
    void Follow()
    {
        if (Entity == null || Window.Laid == null) return;
        Entity.scaleX = Entity.scaleY = Window.Scale;
        Resize();
        Stand(Rest.X, Rest.Y);
    }

    void StageChanged()
    {
        if (Entity == null) return;
        var was = stage;
        stage = (Player.StageW, Player.StageH);
        Spread();
        if (Window.Box == null || was == stage) return;
        if (placed && was is { Width: > 0, Height: > 0 }) Rest = (Rest.X * stage.Width / was.Width, Rest.Y * stage.Height / was.Height);
        Window.Remeasure();
        Follow();
    }

    void Dropped()
    {
        StopWindowDrag();
        placed = true;
        if (Window.Laid != null) Stand(Rest.X, Rest.Y);
    }

    // ---- its end

    void Leave()
    {
        HideTooltip();
        if (Entity == null || !Moves) Window.EndClose();
        else Player.Call(Entity, "startClose", Array.Empty<object>());
    }

    void Show(bool visible)
    {
        if (Entity == null) return;
        Entity.visible = visible && Window.Box != null;
        Sheet.visible = Entity.visible && Window.Box.Modal;
        if (!visible) HideTooltip();
    }

    void Gone()
    {
        if (Entity == null) return;
        HideTooltip();
        Player.Call(Entity, "stopTweens", Array.Empty<object>());
        Entity.visible = Sheet.visible = false;
        Entity.alpha = 1;
    }

    // ---- items

    readonly List<(string, object)> members = new();
    /// <summary>Reads how the slot of a binding looks; empty for an item that could not be made.</summary>
    public void ReadItem(string binding, BagSlotLook look)
    {
        members.Clear();
        bool there = Host?.Model is { } model && binding != null && model.ItemSlots.TryGetValue(binding, out var slot) && slot.Members(members, model, model.ItemSlotSources);
        look.Read(there ? members : null);
    }

    void OnHover(BoxHit from, BoxHit to)
    {
        if (!NextTooltip(from == to, 0) || Window.SlotOf(to) is not { } slot || Controller.GetSlotTooltip(slot) is not { Count: > 0 } tip) return;
        if (Window.PlaceOf(to) is { } at) Tooltip(Host.ToAs(tip), at.X, at.Y, at.Width, at.Height);
    }
}
