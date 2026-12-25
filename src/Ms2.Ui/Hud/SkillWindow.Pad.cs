using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The skill window's places for the pad's focus. A skill is one place: its two arrows are the confirm button and its list.</summary>
public sealed partial class SkillWindow
{
    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        into.Add(SkillPart.Close, 0, CloseX, CloseY, CloseWidth, CloseHeight);
        into.Begin();
        for (int i = 0; i < TabCount; i++) into.Add(SkillPart.Tab, i, TabX + i * TabStep, TabY, TabWidth, TabHeight);
        if (CanAddTab) into.Add(SkillPart.AddTab, 0, AddTabX, TabY, AddWidth, TabHeight);
        into.Begin();
        if (RankButtons) for (int i = 0; i < 2; i++) into.Add(SkillPart.Rank, i, RankX, RankY[i], RankWidth, RankHeight);
        into.Add(SkillPart.Lapenshard, 0, RankX, LapenshardY, RankWidth, RankHeight);
        into.Begin();
        for (int i = 0; i < SkillCount; i++) { var (x, y) = SkillPlace(skills[i]); into.Add(SkillPart.Skill, i, x, y, SlotWidth, SlotHeight); }
        into.Begin();
        into.Add(SkillPart.Distribute, 0, 294, ButtonY, 106, ButtonHeight);
        into.Add(SkillPart.Reset, 0, 400, ButtonY, 106, ButtonHeight);
        into.Add(SkillPart.Apply, 0, 506, ButtonY, 156, ButtonHeight);
        if (!Current) into.Add(SkillPart.UseTab, 0, 825, ButtonY, Width - 825, ButtonHeight);
    }

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(SkillWindowHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    /// <summary>What letting go of the mouse on a part does.</summary>
    internal void PadClick(SkillWindowHit on)
    {
        if (!Takes(on)) return;
        if (Rests(on.Part)) restUntil[on.Part - SkillPart.Apply] = Clock() + ButtonRestMs;
        Click(on.Part, on.Index, SkillOf(on));
    }

    internal bool StepTab(int by)
    {
        if (TabCount < 2) return false;
        PickTab(((SelectedTab + by) % TabCount + TabCount) % TabCount);
        return true;
    }
}
