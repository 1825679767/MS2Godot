using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window used with the pad alone.</summary>
public partial class SkillBookTreeTests
{
    [Test, GameData]
    public void ThePadReachesEveryPartOfTheNativeSkillWindow() => PadWalk.ReachesAll(PadWalk.On(LoadNativeBook(50).N));

    /// <summary>Confirm gives the skill a point as its arrow does, its list takes it back. Nothing is sent before the points are applied.</summary>
    [Test, GameData]
    public void ASkillIsRaisedByConfirmAndLoweredFromItsList()
    {
        var (n, _, _, sent, _) = LoadNativeBook(50);
        var f = PadWalk.On(n);
        int at = Enumerable.Range(0, n.Window.SkillCount).First(i => n.Window.Enabled(new(SkillPart.Next, i)));
        uint skill = n.Window.Skill(at).Id;
        string Level() => n.Window.Skill(n.Window.IndexOf(skill)).Level;
        string level = Level();
        sent.Clear();
        Assert.That(f.StandOn((int)SkillPart.Skill, at), Is.True);
        f.Act(PadAct.Confirm);
        Settle(n);
        Assert.That(Level(), Is.Not.EqualTo(level));
        Assert.That(sent, Is.Empty);
        Assert.That(f.Act(PadAct.Menu), Is.True);
        int line = f.Menu.Lines.FindIndex(l => l.Label == "-1");
        Assert.That(line, Is.Not.Negative);
        while (f.Menu.At != line) f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Settle(n);
        Assert.That((Level(), sent.Count), Is.EqualTo((level, 0)));
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ASkillGoesOnAQuickSlotFromItsList()
    {
        var (n, _, _, _, _) = LoadNativeBook(50);
        var put = new List<(int, string)>();
        n.QuickSlots = 3;
        n.QuickFree = i => i != 0;
        n.QuickName = _ => "";
        n.PutQuick = (quick, slot) => put.Add((quick, slot));
        var f = PadWalk.On(n);
        int at = Enumerable.Range(0, n.Window.SkillCount).First(n.Window.CanPutOnBar);
        f.StandOn((int)SkillPart.Skill, at);
        f.Act(PadAct.Menu);
        f.Move(0, -1);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.Lines.Count), Is.EqualTo((true, 2)), "the slot with a fixed key is not offered");
        f.Act(PadAct.Confirm);
        Assert.That(put, Is.EqualTo(new[] { (1, SkillBookTreeController.SlotName(n.Window.Skill(at).Index)) }));
    }

    [Test, GameData]
    public void AFrameWithTheFocusOnTheSkillWindowCostsNoMemory() => PadWalk.CostsNothing(PadWalk.On(LoadNativeBook(50).N));
}
