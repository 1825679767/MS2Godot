using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The enchant window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="ItemEnchantDialogController"/> as the movie's callbacks do. It has no close button and no bar: it stands and goes
/// with the talk.
/// </summary>
public sealed partial class EnchantWindowHost : NativeWindowHost
{
    public readonly EnchantWindow Window;
    readonly ItemEnchantDialogController controller;

    public EnchantWindowHost(ItemEnchantDialogController controller) : this(controller, new EnchantWindow()) { }

    EnchantWindowHost(ItemEnchantDialogController controller, EnchantWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.SlotMembers = controller.SlotMembers;
        Window.ItemAt = ItemIn;
        Window.Wait = () => controller.Book?.Waits ?? Items.EnchantWait.None;
        Window.WaitEnded = controller.WaitEnded;
        Window.Hovered = OnHover;
        Window.Filled = CheckDragged;
        Window.SlotDrag = binding => StartSlotDrag(binding);
        Window.ItemScroll.ScrollSpeed = Window.CatalystScroll.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        controller.Native = Window;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => (EnchantWindow.Width, EnchantWindow.Height, 0, 0);

    protected override string SlotAt(double x, double y) => Window.BindingOf(Window.HitTest(x, y));
    protected override long ItemIn(string binding) => controller.ItemIn(binding);

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        switch (h.Part)
        {
            case EnchantPart.Item: return new(FingerHit.Target, FingerSpot.Slot, Window.ItemScroll.Last > 0 ? EnchantWindow.SlotStep : 0);
            case EnchantPart.Catalyst: return new(FingerHit.Target, FingerSpot.Slot, Window.CatalystScroll.Last > 0 ? EnchantWindow.SlotStep : 0);
            case EnchantPart.Chosen or EnchantPart.Outcome or EnchantPart.Equip or EnchantPart.Ingredient: return new(FingerHit.Target, FingerSpot.Slot);
            // it spends what it shows: a finger beside it means something else
            case EnchantPart.Enchant: return new(FingerHit.Risky, FingerSpot.Plain);
            case EnchantPart.StackUp or EnchantPart.StackDown: return new(FingerHit.Target, FingerSpot.Plain);
            case >= EnchantPart.ItemUp and <= EnchantPart.ItemTrack:
                return Bar(h, Window.ItemScroll.Last > 0);
            case >= EnchantPart.CatalystUp and <= EnchantPart.CatalystTrack:
                return Bar(h, Window.CatalystScroll.Last > 0);
            default: return new(FingerHit.None, FingerSpot.Plain);
        }
    }

    // a track with nothing to scroll does nothing, but only the arrows are disabled buttons, which keep the finger from what lies beside them
    WindowLook Bar(EnchantHit h, bool moves) => new(moves && Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !Window.Enabled(h));

    void OnHover(EnchantHit from, EnchantHit to)
    {
        string name = Window.BindingOf(to);
        if (!NextTooltip(from == to, name != null ? ItemIn(name) : 0)) return;
        if (name != null)
        {
            if (controller.GetSlotTooltip(name) is not { } tip) return;
            var (x, y) = Window.PlaceOf(to);
            Tooltip(Host.ToAs(tip), x, y, EnchantWindow.SlotSize, EnchantWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, tx, ty, width, height, align))
            TextTooltip(text, tx, ty, width, height, align);
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
