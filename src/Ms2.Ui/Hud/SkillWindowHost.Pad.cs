using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The skill window used with the pad: confirm on a skill gives it a point, its list takes one back or puts the skill on a quick
/// slot. The points count only once they are applied; the reset has the original's own question.</summary>
public sealed partial class SkillWindowHost
{
    static SkillWindowHit HitOf(in PadPart p) => new((SkillPart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)SkillPart.Skill, 0);
    protected override long PadThing(in PadPart p) => (SkillPart)p.Kind == SkillPart.Skill ? Window.Skill(p.Index).Id : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (SkillPart)p.Kind switch
    {
        SkillPart.Skill => Window.Enabled(new(SkillPart.Next, p.Index)) ? "+1" : null,
        SkillPart.Close => PadOwn("close"),
        _ => Window.Enabled(HitOf(p)) ? base.PadWord(p) : null,
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((SkillPart)p.Kind == SkillPart.Skill) Window.RaiseSkill(Window.Skill(p.Index).Id); else Window.PadClick(HitOf(p));
    }

    // a skill's own arrow sounds, not its slot
    protected override void PadSound(in PadPart p)
    {
        if ((SkillPart)p.Kind != SkillPart.Skill) { base.PadSound(p); return; }
        if (Window.Enabled(new(SkillPart.Next, p.Index))) UiSound.Play(Window.Sounds[(int)SkillPart.Next]);
    }

    protected override bool PadHasLines(in PadPart p) =>
        (SkillPart)p.Kind == SkillPart.Skill && (Window.Enabled(new(SkillPart.Prev, p.Index)) || Window.Enabled(new(SkillPart.Next, p.Index)) || Window.CanPutOnBar(p.Index));

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        uint skill = Window.Skill(p.Index).Id;
        string slot = SkillBookTreeController.SlotName(Window.Skill(p.Index).Index);
        menu.Title = Host.Model.Tables.SkillName(skill) ?? "";
        if (Window.Enabled(new(SkillPart.Next, p.Index))) menu.Add("+1", () => Window.RaiseSkill(skill));
        if (Window.Enabled(new(SkillPart.Prev, p.Index))) menu.Add("-1", () => Window.LowerSkill(skill));
        if (Window.CanPutOnBar(p.Index)) QuickLine(menu, slot, () => controller.BookSkillId(slot) == skill);
    }

    // a skill is put on a quick slot from its list: the bar is no window the focus goes to
    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadHasTabs => Window.TabCount > 1;
    protected override bool PadTab(int by) => Window.StepTab(by);
}
