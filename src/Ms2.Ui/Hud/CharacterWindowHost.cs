using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>
/// The character window drawn by the engine (one's own and another player's), on the stage of the dialogs
/// (<see cref="NativeWindowHost"/>). What the window reports reaches <see cref="MyInfoController"/> as the movie's callbacks do.
/// </summary>
public sealed class CharacterWindowHost : NativeWindowHost
{
    public const double StageWidth = 1600, StageHeight = 800;

    public readonly CharacterWindow Window;
    readonly MyInfoController controller;

    public CharacterWindowHost(MyInfoController controller) : this(controller, new CharacterWindow()) { }

    CharacterWindowHost(MyInfoController controller, CharacterWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Resized = Resize;
        Window.Report = (name, args) => Send(name, args);
        Window.SlotMembers = controller.SlotMembers;
        Window.ItemAt = controller.ItemIn;
        Window.PointTooltip = controller.StatPointTooltipText;
        Window.Hovered = OnHover;
        Window.Translate = Localize;
        Window.SlotDrag = StartSlotDrag;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.GuideAsked = controller.OpenGuide;
        Window.ClosetAsked = controller.OpenCloset;
        controller.Native = Window;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Width, CharacterWindow.Height, Window.Width, CharacterWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == CharacterSpot.DragBar;

    protected override string SlotAt(double x, double y) =>
        Window.HitTest(x, y) is { Part: CharacterSpot.Slot or CharacterSpot.Config } h ? Window.Binding(h.Index) : null;

    protected override long ItemIn(string binding) => controller.ItemIn(binding);

    protected override void Dragged(string binding) => Window.SetDragged(binding);

    void OnHover(CharacterHit from, CharacterHit to)
    {
        string slot = to.Part == CharacterSpot.Slot ? Window.Binding(to.Index) : null;
        if (!NextTooltip(from == to, slot != null ? ItemIn(slot) : 0)) return;
        if (slot != null)
        {
            // an empty badge slot says what goes there; an empty equipment slot has nothing to say
            if (controller.GetSlotTooltip(slot) is not { Count: > 0 } tip) return;
            var (x, y) = Window.SlotPlace(to.Index);
            Tooltip(Host.ToAs(tip), x, y, CharacterWindow.SlotSize, CharacterWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, x, y, width, height, align, stay))
            TextTooltip(text, x, y, width, height, align, stay);
    }
}
