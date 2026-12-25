using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The window for the guild's house drawn by the engine (<see cref="NativeWindowHost"/>), over
/// <see cref="GuildHouseUpgradeDialogController"/>.</summary>
public sealed partial class GuildHouseWindowHost : NativeWindowHost
{
    public readonly GuildHouseWindow Window;
    readonly GuildHouseUpgradeDialogController controller;

    public GuildHouseWindowHost(GuildHouseUpgradeDialogController controller) : this(controller, new GuildHouseWindow()) { }

    GuildHouseWindowHost(GuildHouseUpgradeDialogController controller, GuildHouseWindow window)
        : base(controller.Movie, window, GuildWindowHost.StageWidth, GuildWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Model.Opening = Build;
        window.CloseAsked = () => Send("onCloseDialog");
        window.WindowDrag = StartWindowDrag;
        window.WindowDrop = StopWindowDrag;
        window.Scroll.ScrollSpeed = () => controller.Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        controller.Native = window.Model;
    }

    /// <summary>Without the window the controller is as after its movie's unload.</summary>
    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (GuildHouseWindow.Width, GuildHouseWindow.Height, GuildHouseWindow.Width, GuildHouseWindow.BarHeight);
    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == GuildHousePart.Bar;

    protected override WindowLook? Finds(double x, double y)
    {
        double row = Window.WheelRow(x, y);
        switch (Window.HitTest(x, y).Part)
        {
            case GuildHousePart.None or GuildHousePart.Panel or GuildHousePart.Bar: return new(FingerHit.None, FingerSpot.Plain, row);
            case (>= GuildHousePart.ScrollUp and <= GuildHousePart.ScrollTrack or GuildHousePart.Picture) and var p:
                return new(Window.Takes(p) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle);
            // pressed only when it is hit itself
            case GuildHousePart.Buy: return new(FingerHit.Risky, FingerSpot.Plain, row);
            default: return new(FingerHit.Target, FingerSpot.Plain, row);
        }
    }
}
