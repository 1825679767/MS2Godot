using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The skill window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="SkillBookTreeController"/> as the movie's callbacks do, so the tree's rules and its packets are the same ones.
/// </summary>
public sealed partial class SkillWindowHost : NativeWindowHost
{
    public const double StageWidth = 1920, StageHeight = 1200;

    public readonly SkillWindow Window;
    /// <summary>The skill that is dragged, 0 for none.</summary>
    public uint DragSkill { get; private set; }

    readonly SkillBookTreeController controller;

    public SkillWindowHost(SkillBookTreeController controller) : this(controller, new SkillWindow()) { }

    SkillWindowHost(SkillBookTreeController controller, SkillWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.LookAt = i => controller.SlotLook(i) ?? default;
        Window.Hovered = OnHover;
        Window.NeedsOf = controller.HoverSkill;
        Window.SkillDrag = skill => { if (Window.IndexOf(skill) is >= 0 and var i) StartSlotDrag(SkillBookTreeController.SlotName(Window.Skill(i).Index)); };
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
        (SkillWindow.Width, SkillWindow.Height, SkillWindow.BarWidth, SkillWindow.BarHeight);

    /// <summary>The close button reaches past the panel, which is all the stage knows of the window.</summary>
    protected override void Built(AsMovieClip entity)
    {
        var close = Box(entity, "m_closeButton", SkillWindow.CloseWidth, SkillWindow.CloseHeight);
        (close.x, close.y) = (SkillWindow.CloseX, SkillWindow.CloseY);
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == SkillPart.DragBar;

    protected override string SlotAt(double x, double y) =>
        Window.HitTest(x, y) is { Part: SkillPart.Skill } h ? SkillBookTreeController.SlotName(Window.Skill(h.Index).Index) : null;

    /// <summary>The buttons that give all points back or spend them are pressed only when they are hit themselves.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        if (!Window.Enabled(h)) return new(FingerHit.None, FingerSpot.Plain, Off: true);
        return h.Part switch
        {
            SkillPart.Skill => new(FingerHit.Target, FingerSpot.Slot, Right: Window.CanPutOnBar(h.Index)),
            SkillPart.Reset or SkillPart.Distribute => new(FingerHit.Risky, FingerSpot.Plain),
            SkillPart.None or SkillPart.Panel or SkillPart.DragBar or SkillPart.Point => new(FingerHit.None, FingerSpot.Plain),
            _ => new(FingerHit.Target, FingerSpot.Plain),
        };
    }

    protected override long ItemIn(string binding) => controller.BookSkillId(binding);

    protected override void Dragged(string binding) => Window.SetDragged(DragSkill = binding == null ? 0 : controller.BookSkillId(binding));

    /// <summary>What the tooltip over a part of the window says, null for a part without one.</summary>
    public object TooltipOf(SkillWindowHit hit)
    {
        if (hit.Part == SkillPart.Point) return controller.PointTooltip();
        string data = hit.Part switch
        {
            SkillPart.Skill => "getTooltipFromSkillID",
            SkillPart.Prev => "getTooltipFromPrevLevel",
            SkillPart.Next => "getTooltipFromNextLevel",
            _ => null,
        };
        return data == null || hit.Index < 0 || hit.Index >= Window.SkillCount ? null : controller.GetUserData(data, new object[] { Window.Skill(hit.Index).Id });
    }

    void OnHover(SkillWindowHit from, SkillWindowHit to)
    {
        var s = to.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next ? Window.Skill(to.Index) : default;
        if (!NextTooltip(from == to, s.Id) || TooltipOf(to) is not { } tip) return;
        var (x, y) = SkillWindow.SkillPlace(s);
        if (to.Part == SkillPart.Point) Tooltip(Host.ToAs(tip), SkillWindow.PointX, SkillWindow.PointY, SkillWindow.PointWidth, SkillWindow.PointTipHeight);
        else if (to.Part == SkillPart.Skill) Tooltip(Host.ToAs(tip), x, y, SkillWindow.SkillTipWidth, SkillWindow.SkillTipHeight);
        else Tooltip(Host.ToAs(tip), x + (to.Part == SkillPart.Prev ? SkillWindow.PrevX : SkillWindow.NextX), y + SkillWindow.StepY, SkillWindow.StepWidth, SkillWindow.StepHeight);
    }
}
