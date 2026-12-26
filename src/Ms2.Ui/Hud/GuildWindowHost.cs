using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The guild window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="GuildDialogController"/> as the movie's callbacks do.
/// </summary>
public sealed partial class GuildWindowHost : NativeWindowHost
{
    public const double StageWidth = 1600, StageHeight = 1200;

    public readonly GuildWindow Window;
    public readonly GuildFields Fields;
    readonly GuildDialogController controller;

    public GuildWindowHost(GuildDialogController controller) : this(controller, new GuildWindow()) { }

    GuildWindowHost(GuildDialogController controller, GuildWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Fields = new GuildFields(window)
        {
            BoxOf = f => Window.Covered(f) ? default : Window.TypedBox(f),
            Scrolled = FollowLetter,
            Focused = f => Window.Focus = f,
        };
        Serve(window, controller, (name, args) => Send(name, args), Localize);
        Window.Opening = Build;
        Window.Hovered = OnHover;
        Window.OnStage = (x, y) => (Entity.x + x, Entity.y + y);
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.FieldPicked = f => Fields.Focus(f);
        Window.TextMoved = first => { if (Fields.Of(GuildField.MailBody) is { } f) f.scrollV = first + 1; };
        controller.Native = Window;
    }

    /// <summary>What every layout of the window takes from its host and its controller.</summary>
    internal static void Serve(GuildWindowState w, GuildDialogController controller, Action<string, object[]> send, Func<string, string> localize)
    {
        w.Report = send;
        w.CloseAsked = () => send("onCloseDialog", Array.Empty<object>());
        w.SlotMembers = controller.SlotMembers;
        w.StorageSlots = () => controller.StorageSlots;
        w.StorageItem = controller.StorageItemOf;
        w.Translate = localize;
        w.ScrollSpeed = () => controller.Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        w.LeftText = controller.SkillLeftText;
        w.Features = controller.Features;
    }

    protected override void Built(AsMovieClip e) => Fields.Make(name => TextInput(e, name, GuildFields.TextSize, 0), Player, Listen);

    void FollowLetter()
    {
        if (Fields.Of(GuildField.MailBody) is not { visible: true } f) return;
        Window.LetterLine = Fields.LineHeight;
        Window.TextLines(f.numLines, f.numLines - f.maxScrollV + 1, f.scrollV - 1);
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => (GuildWindow.Width, GuildWindow.Height, GuildWindow.Width, GuildWindow.BarHeight);
    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == GuildSpot.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y);
        switch (h.Part)
        {
            case GuildSpot.None or GuildSpot.Body or GuildSpot.DragBar or GuildSpot.Popup or GuildSpot.Gauge or GuildSpot.Counts:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case GuildSpot.Row:
                return new(Window.Page == GuildPage.Manage ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, row, Right: Window.HasMenu);
            case >= GuildSpot.ScrollUp and <= GuildSpot.ScrollTrack or >= GuildSpot.PopupUp and <= GuildSpot.PopupTrack or >= GuildSpot.MenuUp and <= GuildSpot.MenuTrack
                or GuildSpot.Slider or GuildSpot.PopupBar or GuildSpot.HousePicture:
                return new(Window.Takes(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle);
            case GuildSpot.Slot:
                return new(FingerHit.Target, FingerSpot.Slot, row);
            // pressed only when it is hit itself
            case GuildSpot.Leave or GuildSpot.Expel or GuildSpot.ChangeMaster or GuildSpot.Reject:
                return new(FingerHit.Risky, FingerSpot.Plain, row);
            default:
                return new(FingerHit.Target, FingerSpot.Plain, row);
        }
    }

    /// <summary>What a part explains itself with, null for nothing to say.</summary>
    public IDictionary<string, object> TooltipOf(GuildHit hit)
    {
        var tip = Window.Binding(hit) is { } slot ? controller.GetSlotTooltip(slot) : Window.TooltipName(hit) is { } name ? controller.GetTooltip(name) : null;
        return tip is { Count: > 0 } ? tip : null;
    }

    void OnHover(GuildHit from, GuildHit to)
    {
        if (!NextTooltip(from == to, 0) || TooltipOf(to) is not { } tip) return;
        var (x, y, w, h) = Window.TooltipPlace(to);
        Tooltip(Host.ToAs(tip), x, y, w, h);
    }
}
