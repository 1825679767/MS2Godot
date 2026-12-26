using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The party search window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). The search is
/// typed into the runtime's own field; what the window reports reaches <see cref="PartySearchDialogController"/> as the movie's
/// callbacks do.</summary>
public sealed partial class PartySearchWindowHost : NativeWindowHost
{
    public readonly PartySearchWindow Window;
    readonly PartySearchDialogController controller;

    public PartySearchWindowHost(PartySearchDialogController controller) : this(controller, new PartySearchWindow()) { }

    PartySearchWindowHost(PartySearchDialogController controller, PartySearchWindow window) : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.RowsOf = controller.RowsFrom;
        Window.AskPage = controller.AskPage;
        Window.Hovered = OnHover;
        Window.OnStage = (x, y) => Entity.LocalToGlobal(x, y);
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.ShiftDown = () => Player.ShiftKeyDown;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        var field = new NativeTextField(Player, e, "m_inputSearch", PartySearchState.SearchChars);
        var (x, y, _, _) = PartySearchWindow.Box(PartySpot.Search);
        field.Place(x + PartySearchWindow.TextX, y + PartySearchWindow.TextY, PartySearchWindow.TextWidth - 2 * MessageBoxWindow.TextInset, PartySearchWindow.TextHeight);
        Window.TakeField(field);
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (PartySearchWindow.Width, PartySearchWindow.Height, PartySearchWindow.Width, PartySearchWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == PartySpot.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        return h.Part switch
        {
            PartySpot.None or PartySpot.Body or PartySpot.DragBar or PartySpot.Row => new(FingerHit.None, FingerSpot.Plain),
            PartySpot.Leader => new(FingerHit.None, FingerSpot.Plain, Right: true),
            PartySpot.Register => new(FingerHit.Risky, FingerSpot.Plain),
            _ => new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, Off: !Window.Enabled(h)),
        };
    }

    void OnHover(PartyHit from, PartyHit to)
    {
        if (!NextTooltip(from == to, 0) || Window.TooltipText(to) is not { Length: > 0 } text) return;
        TextTooltip(text, PartySearchWindow.ListX + 7, PartySearchWindow.RowY(to.Index), 460, PartySearchWindow.RowHeight, 1);
    }

    /// <summary>The closed window's controller may be kept: without the window it holds neither its player nor its view.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}

/// <summary>The window a listing is made in, drawn by the engine.</summary>
public sealed partial class PartyRegisterWindowHost : NativeWindowHost
{
    public readonly PartyRegisterWindow Window;
    readonly PartySearchRegisterDialogController controller;

    public PartyRegisterWindowHost(PartySearchRegisterDialogController controller) : this(controller, new PartyRegisterWindow()) { }

    PartyRegisterWindowHost(PartySearchRegisterDialogController controller, PartyRegisterWindow window) : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.RegisterAsked = controller.OnRegisterClicked;
        Window.RemoveAsked = controller.OnRemoveClicked;
        Window.ShiftDown = () => Player.ShiftKeyDown;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        var field = new NativeTextField(Player, e, "m_inputTitle", PartyRegisterState.TitleChars);
        var (x, y, _, _) = PartyRegisterWindow.Box(RegisterSpot.Title);
        field.Place(x + PartyRegisterWindow.TextX, y + PartyRegisterWindow.TextY, PartyRegisterWindow.TextWidth - 2 * MessageBoxWindow.TextInset, PartyRegisterWindow.TextHeight);
        Window.TakeField(field);
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (PartyRegisterWindow.Width, PartyRegisterWindow.Height, PartyRegisterWindow.Width, PartyRegisterWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == RegisterSpot.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        return h.Part is RegisterSpot.None or RegisterSpot.Body or RegisterSpot.DragBar ? new(FingerHit.None, FingerSpot.Plain)
            : new(!Window.Enabled(h) ? FingerHit.None : h.Part == RegisterSpot.Do ? FingerHit.Risky : FingerHit.Target, FingerSpot.Plain, Off: !Window.Enabled(h));
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
