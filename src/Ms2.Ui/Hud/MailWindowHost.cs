using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The mailbox drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports reaches
/// <see cref="MailListController"/> as the movie's callbacks do.
/// </summary>
public sealed partial class MailWindowHost : NativeWindowHost
{
    public const double StageWidth = 1600, StageHeight = 1200;
    const string LinkScheme = "event:";

    public readonly MailWindow Window;
    readonly MailListController controller;

    public MailWindowHost(MailListController controller) : this(controller, new MailWindow()) { }

    MailWindowHost(MailListController controller, MailWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.LinkAsked = address => Follow(controller, address);
        Window.SlotMembers = controller.SlotMembers;
        Window.Hovered = OnHover;
        Window.OnStage = (x, y) => (Entity.x + x, Entity.y + y);
        Window.Translate = Localize;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        controller.Native = Window;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (MailWindow.Width, MailWindow.Height, MailWindow.Width, MailWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == MailSpot.DragBar;
    protected override bool LinkAt(double x, double y) => Window.HitTest(x, y).Part == MailSpot.Link;

    /// <summary>Taking a letter away is pressed only when it is hit itself.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y);
        switch (h.Part)
        {
            case MailSpot.None or MailSpot.Body or MailSpot.DragBar or MailSpot.Paper:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case >= MailSpot.TextUp and <= MailSpot.TextTrack:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle);
            case MailSpot.Slot:
                return new(FingerHit.Target, FingerSpot.Slot, row);
            case MailSpot.Remove or MailSpot.DeleteMarked:
                return new(FingerHit.Risky, FingerSpot.Plain);
            case MailSpot.Sender:
                return new(FingerHit.Target, FingerSpot.Plain, row, Right: true);
            default:
                return new(FingerHit.Target, FingerSpot.Plain, row);
        }
    }

    /// <summary>A link's address is "event:" and the client's link method with its arguments, split by commas.</summary>
    internal static void Follow(UiController controller, string address)
    {
        if (!address.StartsWith(LinkScheme, StringComparison.OrdinalIgnoreCase)) return;
        string[] parts = address[LinkScheme.Length..].Split(',');
        controller.GetUserData(parts[0], parts[1..]);
    }

    /// <summary>What a part explains itself with, shown or not: a slot's item tooltip as the controller fills it, another part's
    /// text, null for nothing to say.</summary>
    public object TooltipOf(MailHit hit)
    {
        if (Window.Binding(hit) is { } slot) return controller.GetSlotTooltip(slot) is { Count: > 0 } tip ? tip : null;
        return Window.TooltipText(hit) is { Length: > 0 } text ? text : null;
    }

    void OnHover(MailHit from, MailHit to)
    {
        if (!NextTooltip(from == to, 0)) return;
        switch (TooltipOf(to))
        {
            case string text:
                var at = Window.TooltipPlace(to);
                TextTooltip(text, at.X, at.Y, at.Width, at.Height, at.Align, at.StayMs);
                break;
            case IDictionary<string, object> tip:
                var (x, y) = Window.SlotPlace(to.Index);
                Tooltip(Host.ToAs(tip), x, y, MailWindow.SlotSize, MailWindow.SlotSize);
                break;
        }
    }
}
