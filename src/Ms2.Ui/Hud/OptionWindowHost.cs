using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The options window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>).</summary>
public sealed partial class OptionWindowHost : NativeWindowHost
{
    public const double StageWidth = 1280, StageHeight = 720;

    public readonly OptionWindow Window;
    readonly GameOptionController controller;

    /// <summary>The controller's <see cref="GameOptionController.Form"/> is made before its window.</summary>
    public OptionWindowHost(GameOptionController controller, double barWidth = 660) : this(controller, new OptionWindow(controller.Form, barWidth)) { }

    OptionWindowHost(GameOptionController controller, OptionWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.ShiftDown = () => Player.ShiftKeyDown;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => { if (!controller.IsClosed) controller.Form.Close(); };
        Window.Hovered = OnHover;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        Window.TakeFields(new NativeTextField(Player, e, "m_optionSearch", 0), new NativeTextField(Player, e, "m_keyFilter", 0),
            i => new NativeTextField(Player, e, "m_numberInput" + i, 4, "0-9"));
        UiScrollPolicy.PagesWhere(e, () => Window.OverPage);
        foreach (bool down in new[] { true, false })
            Player.Call(Player.Stage, "addEventListener", new object[]
            {
                down ? "keyDown" : "keyUp", new AsPlainFunction(Player.RT, new NativeMethod("options.key", (_, a) =>
                {
                    if (a.Length > 0 && a[0] is AsKeyboardEvent k && !controller.IsClosed) Window.Key((int)k.keyCode, down);
                    return Rt.Undef;
                })),
            });
    }

    public override void Release()
    {
        Window.Leave();
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (OptionWindow.Width, OptionWindow.Height, OptionWindow.DragWidth, OptionWindow.DragHeight);
    protected override (double X, double Y, double BarX, double BarY) Places => (0, 0, 0, OptionWindow.DragY);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == OptionSpot.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y);
        switch (h.Part)
        {
            case OptionSpot.None or OptionSpot.Body or OptionSpot.DragBar or OptionSpot.Name or OptionSpot.Menu:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case OptionSpot.BarUp or OptionSpot.BarDown or OptionSpot.BarThumb or OptionSpot.BarTrack
                or OptionSpot.MenuUp or OptionSpot.MenuDown or OptionSpot.MenuThumb or OptionSpot.MenuTrack:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle);
            case OptionSpot.Row when Window.Rows[h.Index].Kind == OptionKind.Slider:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Right: true);
            case OptionSpot.Row or OptionSpot.Cell:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, row, Right: true);
            default:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, row);
        }
    }

    /// <summary>A row's text stays five seconds, as the movie's tooltips do.</summary>
    const int TipStay = 5000, TopLeft = 5;

    void OnHover(OptionHit from, OptionHit to)
    {
        if (!NextTooltip(from == to, 0)) return;
        var box = Window.Box(to);
        if (to.Part == OptionSpot.Row && Window.Rows[to.Index] is { PictureTip: true } c)
        {
            if (controller.GetTooltip(new object[] { c.Name }) is { } tip) Tooltip(Host.ToAs(tip), box.X, box.Y, box.Width, box.Height);
            return;
        }
        if (Window.TipOf(to) is not { Length: > 0 } text) return;
        TextTooltip(controller.Form.Read(text), box.X, box.Y, box.Width, box.Height, TopLeft, TipStay);
    }
}
