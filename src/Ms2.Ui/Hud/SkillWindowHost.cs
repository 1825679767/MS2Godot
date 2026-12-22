using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The skill window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="SkillBookTreeController"/> as the movie's callbacks do, so the tree's rules and its packets are the same ones.
/// </summary>
public sealed class SkillWindowHost : NativeWindowHost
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

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == SkillPart.DragBar;

    protected override string SlotAt(double x, double y) =>
        Window.HitTest(x, y) is { Part: SkillPart.Skill } h ? SkillBookTreeController.SlotName(Window.Skill(h.Index).Index) : null;

    protected override long ItemIn(string binding) => controller.BookSkillId(binding);

    protected override void Dragged(string binding) => Window.SetDragged(DragSkill = binding == null ? 0 : controller.BookSkillId(binding));

    void OnHover(SkillWindowHit from, SkillWindowHit to)
    {
        var s = to.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next ? Window.Skill(to.Index) : default;
        if (!NextTooltip(from == to, s.Id)) return;
        if (to.Part == SkillPart.Point)
            Tooltip(Host.ToAs(controller.PointTooltip()), SkillWindow.PointX, SkillWindow.PointY, SkillWindow.PointWidth, SkillWindow.PointTipHeight);
        if (s.Id == 0) return;
        string data = to.Part == SkillPart.Skill ? "getTooltipFromSkillID" : to.Part == SkillPart.Prev ? "getTooltipFromPrevLevel" : "getTooltipFromNextLevel";
        if (controller.GetUserData(data, new object[] { s.Id }) is not { } tip) return;
        var (x, y) = SkillWindow.SkillPlace(s);
        if (to.Part == SkillPart.Skill) Tooltip(Host.ToAs(tip), x, y, SkillWindow.SkillTipWidth, SkillWindow.SkillTipHeight);
        else Tooltip(Host.ToAs(tip), x + (to.Part == SkillPart.Prev ? SkillWindow.PrevX : SkillWindow.NextX), y + SkillWindow.StepY, SkillWindow.StepWidth, SkillWindow.StepHeight);
    }
}
