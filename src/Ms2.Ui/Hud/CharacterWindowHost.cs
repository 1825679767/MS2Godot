using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The character window drawn by the engine (one's own and another player's), on the stage of the dialogs
/// (<see cref="NativeWindowHost"/>). What the window reports reaches <see cref="MyInfoController"/> as the movie's callbacks do.
/// </summary>
public sealed partial class CharacterWindowHost : NativeWindowHost
{
    public const double StageWidth = 1600, StageHeight = 800;

    public readonly CharacterWindow Window;
    readonly MyInfoController controller;

    public CharacterWindowHost(MyInfoController controller) : this(controller, new CharacterWindow()) { }

    CharacterWindowHost(MyInfoController controller, CharacterWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.ChineseStatPage = () => Host?.Model.Tables.IsRegionCn ?? false;
        Window.Opening = Build;
        Window.Resized = Resize;
        Window.Report = (name, args) => Send(name, args);
        Window.SlotMembers = controller.SlotMembers;
        Window.ItemAt = controller.ItemIn;
        Window.PointTooltip = controller.StatPointTooltipText;
        Window.WeddingTooltip = controller.WeddingTooltipText;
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

    /// <summary>A double click on a slot does nothing here; a right click takes the item off, one's own only. A stat point is spent by
    /// its plus, so that button wants to be hit itself; it is pressed while the finger lies on it and repeats as under the mouse.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.Wide && Window.LastStatScroll > 0 && x >= CharacterWindow.StatX && x < CharacterWindow.StatX + CharacterWindow.StatWidth
            && y >= CharacterWindow.StatY && y < CharacterWindow.StatY + CharacterWindow.StatHeight ? CharacterWindow.StatRow : 0;
        switch (h.Part)
        {
            case CharacterSpot.Slot:
                return new(FingerHit.Target, FingerSpot.Slot, Right: !controller.PcInfoDialog && Window.Binding(h.Index) is { } slot && ItemIn(slot) != 0);
            case >= CharacterSpot.Close and <= CharacterSpot.Reset:
                return new(!Window.Enabled(h.Part) ? FingerHit.None : h.Part == CharacterSpot.Reset ? FingerHit.Risky : FingerHit.Target, FingerSpot.Plain, Off: !Window.Enabled(h.Part));
            case CharacterSpot.Title:
                return new(Window.TitlesEnabled ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, Off: !Window.TitlesEnabled);
            case CharacterSpot.TitleRow:
                return new(FingerHit.Target, FingerSpot.Plain, Window.TitleBar.Last > 0 ? CharacterWindow.ListRow : 0);
            case CharacterSpot.Tab or CharacterSpot.Config:
                return new(FingerHit.Target, FingerSpot.Plain);
            case CharacterSpot.StatPlus:
                return new(Window.Point(h.Index).CanAdd ? FingerHit.Risky : FingerHit.None, Window.Point(h.Index).CanAdd ? FingerSpot.Handle : FingerSpot.Plain, Off: !Window.Point(h.Index).CanAdd);
            case CharacterSpot.TitleUp or CharacterSpot.TitleDown or CharacterSpot.TitleThumb or CharacterSpot.TitleTrack or CharacterSpot.StatThumb or CharacterSpot.StatTrack:
                return new(FingerHit.Target, FingerSpot.Handle);
            case CharacterSpot.Avatar when Window.AvatarShown:
                return new(FingerHit.None, FingerSpot.Turn);
            default:
                return new(FingerHit.None, FingerSpot.Plain, row);
        }
    }

    protected override long ItemIn(string binding) => controller.ItemIn(binding);

    protected override void Dragged(string binding) => Window.SetDragged(binding);

    /// <summary>What a part explains itself with, shown or not: a slot's item tooltip as the controller fills it, another part's
    /// text, null for nothing to say.</summary>
    public object TooltipOf(CharacterHit hit)
    {
        if (hit.Part != CharacterSpot.Slot) return Window.TooltipText(hit) is { Length: > 0 } text ? text : null;
        // an empty badge slot says what goes there; an empty equipment slot has nothing to say
        return (uint)hit.Index < (uint)Window.SlotCount && Window.Binding(hit.Index) is { } slot && controller.GetSlotTooltip(slot) is { Count: > 0 } tip ? tip : null;
    }

    void OnHover(CharacterHit from, CharacterHit to)
    {
        string slot = to.Part == CharacterSpot.Slot ? Window.Binding(to.Index) : null;
        if (!NextTooltip(from == to, slot != null ? ItemIn(slot) : 0)) return;
        switch (TooltipOf(to))
        {
            case string text:
                var at = Window.TooltipPlace(to);
                TextTooltip(text, at.X, at.Y, at.Width, at.Height, at.Align, at.StayMs);
                break;
            case IDictionary<string, object> tip:
                var (x, y) = Window.SlotPlace(to.Index);
                Tooltip(Host.ToAs(tip), x, y, CharacterWindow.SlotSize, CharacterWindow.SlotSize);
                break;
        }
    }
}
