using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The attribute window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="ItemRemakeOptionDialogController"/> as the movie's callbacks do. It stands and goes with the talk.
/// </summary>
public sealed partial class RemakeWindowHost : NativeWindowHost
{
    public readonly RemakeWindow Window;
    readonly ItemRemakeOptionDialogController controller;

    public RemakeWindowHost(ItemRemakeOptionDialogController controller) : this(controller, new RemakeWindow()) { }

    RemakeWindowHost(ItemRemakeOptionDialogController controller, RemakeWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.SlotMembers = controller.SlotMembers;
        Window.ItemAt = ItemIn;
        Window.Wait = () => controller.Waits;
        Window.LockAllowed = controller.LockEnabled;
        Window.Hovered = OnHover;
        Window.Filled = CheckDragged;
        Window.SlotDrag = binding => StartSlotDrag(binding);
        Window.ItemScroll.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        controller.Native = Window;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => (RemakeWindow.Width, RemakeWindow.Height, 0, 0);

    protected override string SlotAt(double x, double y) => Window.BindingOf(Window.HitTest(x, y));
    protected override long ItemIn(string binding) => controller.ItemIn(binding);

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        switch (h.Part)
        {
            case RemakePart.Item: return new(FingerHit.Target, FingerSpot.Slot, Window.ItemScroll.Last > 0 ? RemakeWindow.SlotStep : 0);
            case RemakePart.Chosen or RemakePart.Outcome or RemakePart.Ingredient: return new(FingerHit.Target, FingerSpot.Slot);
            // it spends what it shows: a finger beside it means something else
            case RemakePart.Change: return new(FingerHit.Risky, FingerSpot.Plain);
            case RemakePart.Lock or RemakePart.Set: return new(FingerHit.Target, FingerSpot.Plain);
            case >= RemakePart.ItemUp and <= RemakePart.ItemTrack:
                // a track with nothing to scroll does nothing, but only the arrows are disabled buttons
                return new(Window.Enabled(h) && Window.ItemScroll.Last > 0 ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !Window.Enabled(h));
            default: return new(FingerHit.None, FingerSpot.Plain);
        }
    }

    void OnHover(RemakeHit from, RemakeHit to)
    {
        string name = Window.BindingOf(to);
        if (!NextTooltip(from == to, name != null ? ItemIn(name) : 0)) return;
        if (name != null)
        {
            if (controller.GetSlotTooltip(name) is not { } tip) return;
            var (x, y) = Window.PlaceOf(to);
            Tooltip(Host.ToAs(tip), x, y, RemakeWindow.SlotSize, RemakeWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, tx, ty, width, height, align) && !string.IsNullOrEmpty(text))
            TextTooltip(text, tx, ty, width, height, align);
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
