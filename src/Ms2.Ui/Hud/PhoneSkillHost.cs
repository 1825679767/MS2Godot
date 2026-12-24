using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone skill window on the stage of the dialogs. What it reports reaches <see cref="SkillBookTreeController"/> as the movie's
/// callbacks do, so the tree's rules and its packets are the same ones as with a mouse.
/// </summary>
public sealed class PhoneSkillHost : PhoneWindowHost
{
    public readonly PhoneSkillWindow Window;
    readonly SkillBookTreeController controller;

    public PhoneSkillHost(SkillBookTreeController controller, PhoneSkillWindow window)
        : base(controller.Movie, window, SkillWindowHost.StageWidth, SkillWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var skills = window.Skills;
        skills.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        skills.Report = (name, args) => Send(name, args);
        skills.LookAt = i => controller.SlotLook(i) ?? default;
        skills.NeedsOf = controller.HoverSkill;
        skills.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        window.Translate = Localize;
        window.Tip = (skill, step) => controller.GetUserData(
            step > 0 ? "getTooltipFromNextLevel" : step < 0 ? "getTooltipFromPrevLevel" : "getTooltipFromSkillID", new object[] { skill }) as IReadOnlyDictionary<string, object>;
        window.PointsText = () => controller.PointTooltip()["text"] as string;
        window.InBook = skill => controller.Jobs?.IsLearned(skill) == true;
        window.Asks = () => controller.WaitServer;
        controller.Native = skills;
    }

    public override void Release()
    {
        if (controller.Native == Window.Skills) controller.Native = null;
        Window.Closed();
    }
}
