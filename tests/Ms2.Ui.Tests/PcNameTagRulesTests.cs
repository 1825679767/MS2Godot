using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class PcNameTagRulesTests
{
    const int Idle = 1, Observer = 0x3f;

    [Test]
    public void ALivingPlayerHiddenByItsBuffsOrCulledHasNoTag()
    {
        Assert.That(PcNameTagRules.Hidden(Idle, dead: false, culled: false, buffHidden: true), Is.True, "stealth buff");
        Assert.That(PcNameTagRules.Hidden(Idle, dead: false, culled: true, buffHidden: false), Is.True, "culled");
        Assert.That(PcNameTagRules.Hidden(Idle, dead: false, culled: false, buffHidden: false), Is.False, "plain");
    }

    [Test]
    public void ADeadPlayerKeepsItsTag()
    {
        Assert.That(PcNameTagRules.Hidden(Idle, dead: true, culled: false, buffHidden: true), Is.False);
        Assert.That(PcNameTagRules.Hidden(Idle, dead: true, culled: true, buffHidden: false), Is.False);
    }

    [Test]
    public void AnObservingPlayerHasNoTagDeadOrNot()
    {
        // uinametag.cpp:320-324: state 0x3f returns 1 before the death argument is read
        Assert.That(PcNameTagRules.Hidden(Observer, dead: false, culled: false, buffHidden: false), Is.True);
        Assert.That(PcNameTagRules.Hidden(Observer, dead: true, culled: false, buffHidden: false), Is.True);
    }

    [Test]
    public void OnASurvivalFieldHostilePlayersHaveNoTagAndSquadMatesKeepTheirs()
    {
        static bool Shown(int state = Idle, bool ride = false, bool squad = false, bool gone = false, bool hostile = false) =>
            PcNameTagRules.SurvivalShown(state, ride, squad, gone, hostile);
        Assert.That(Shown(hostile: true), Is.False, "an enemy");
        Assert.That(Shown(squad: true), Is.True, "a squad mate");
        Assert.That(Shown(squad: true, gone: true), Is.False, "a squad mate the sight band took away");
        Assert.That(Shown(), Is.True, "a friendly npc");
        Assert.That(Shown(gone: true), Is.True, "only the squad reads the sight band");
        Assert.That(Shown(Observer, squad: true), Is.False);
        Assert.That(Shown(ride: true, squad: true), Is.False, "a mount that hides its rider's tag");
    }
}
