using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The trade window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). My mesos are typed into
/// the runtime's own field; what the window reports reaches <see cref="TradeDialogController"/> as the movie's callbacks do.</summary>
public sealed class TradeWindowHost : NativeWindowHost
{
    public readonly TradeWindow Window;
    readonly TradeDialogController controller;

    public TradeWindowHost(TradeDialogController controller) : this(controller, new TradeWindow()) { }

    TradeWindowHost(TradeDialogController controller, TradeWindow window) : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.SlotMembers = controller.BuildSlotMembers;
        Window.ItemAt = (mine, slot) => ItemIn(TradeDialogController.SlotName(mine, slot));
        Window.MesoTyped = controller.MesoTyped;
        Window.MesoDone = controller.OnMesoInputFocusLost;
        Window.Hovered = OnHover;
        Window.Filled = CheckDragged;
        Window.SlotDrag = slot => StartSlotDrag(TradeState.BindingOf(slot));
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.ShiftDown = () => Player.ShiftKeyDown;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        var field = new NativeTextField(Player, e, "m_myInputMeso", 0);
        field.Place(TradeWindow.MyX + TradeWindow.NumberX, TradeWindow.MesoY + TradeWindow.NumberY, TradeWindow.NumberWidth - 2 * MessageBoxWindow.TextInset, TradeWindow.NumberHeight);
        Window.TakeField(field);
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (TradeWindow.Width, TradeWindow.Height, TradeWindow.Width, TradeWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == TradeSpot.DragBar;

    protected override string SlotAt(double x, double y) => Window.HitTest(x, y) is { Part: TradeSpot.Slot } h ? TradeState.BindingOf(h.Index) : null;

    protected override long ItemIn(string binding) => controller.TradeSlotItem(binding)?.Uid ?? 0;

    protected override bool HoversInDrag => true;
    /// <summary>The slot whose item is dragged, -1 for none: only mine can be.</summary>
    public int DragSlot => DragBinding == null ? -1 : TradeState.MySlots + (DragBinding[^1] - '0');
    protected override void Dragged(string binding) => Window.SetDragged(binding == null ? -1 : DragSlot);

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        return h.Part switch
        {
            TradeSpot.None or TradeSpot.Body or TradeSpot.DragBar => new(FingerHit.None, FingerSpot.Plain),
            // the right button takes my item back; a double click does nothing here
            TradeSpot.Slot => new(FingerHit.Target, FingerSpot.Slot, Right: TradeState.IsMine(h.Index) && Window.Editable && Window.ItemIn(h.Index) != 0),
            // a number, not a button: while it is locked nothing is there for a finger, as in the original
            TradeSpot.Meso => new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain),
            TradeSpot.Lock or TradeSpot.Confirm => new(Window.Enabled(h) ? FingerHit.Risky : FingerHit.None, FingerSpot.Plain, Off: !Window.Enabled(h)),
            _ => new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, Off: !Window.Enabled(h)),
        };
    }

    void OnHover(TradeHit from, TradeHit to)
    {
        string name = to.Part == TradeSpot.Slot ? TradeState.BindingOf(to.Index) : null;
        long item = name != null ? ItemIn(name) : 0;
        if (!NextTooltip(from == to, item) || item == 0 || controller.GetSlotTooltip(name) is not { Count: > 0 } tip) return;
        var (x, y) = TradeWindow.RowPlace(to.Index);
        Tooltip(Host.ToAs(tip), x + TradeWindow.IconInset, y + TradeWindow.IconInset, TradeWindow.IconSize, TradeWindow.IconSize);
    }

    /// <summary>The closed window's controller may be kept: without the window it holds neither its player nor its view.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
