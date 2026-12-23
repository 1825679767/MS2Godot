using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What a talk hands out (NpcTalk mode 3 subs 6-9, uitalkcinematic.cpp:1280-1315): the sums the reward page shows and the reward
/// notices raised as each one comes.</summary>
public class TalkRewardIntakeTests
{
    static (TalkRewardIntake, List<string>) Make()
    {
        var notices = new List<string>();
        return (new TalkRewardIntake { ExpNotice = v => notices.Add("exp " + v), MesoNotice = v => notices.Add("meso " + v), ItemNotice = (id, g) => notices.Add($"item {id} {g}") }, notices);
    }

    [Test]
    public void TheExpAndTheMesoRaiseTheirNoticeAndTheMaidsDoNot()
    {
        var (r, notices) = Make();
        foreach (var m in new NpcTalkMessage[] { new NpcTalkMessage.RewardMerat(450), new NpcTalkMessage.RewardMeso(1000), new NpcTalkMessage.RewardExp(-3), new NpcTalkMessage.RewardAffinity(5, true) })
            Assert.That(r.Take(m, () => null), Is.True, m.ToString());
        Assert.That(notices, Is.EqualTo(new[] { "exp 450", "meso 1000" }));
        Assert.That((r.Reward.Merat, r.Reward.Meso, r.Reward.Exp, r.Reward.Affinity, r.Reward.Jackpot), Is.EqualTo((450L, 1000L, -3, 5, true)));
        Assert.That(r.Take(new NpcTalkMessage.Close(), () => null), Is.False, "no reward: the talk's own handler takes it");
    }

    [Test]
    public void TheSumsAddUpAndEachAmountHasItsOwnNotice()
    {
        var (r, notices) = Make();
        r.Take(new NpcTalkMessage.RewardMeso(100), () => null);
        r.Take(new NpcTalkMessage.RewardMeso(20), () => null);
        Assert.That(notices, Is.EqualTo(new[] { "meso 100", "meso 20" }));
        Assert.That(r.Reward.Meso, Is.EqualTo(120));
    }

    /// <summary>m_reward is the talk manager's: what came before a window is up is on the list the window reads.</summary>
    [Test]
    public void ARewardFromBeforeTheWindowIsTheWindowsToo()
    {
        var (r, _) = Make();
        r.Take(new NpcTalkMessage.RewardMerat(450), () => null);
        var window = new TalkCinematicController { Rewards = r };
        Assert.That(window.Reward.Merat, Is.EqualTo(450));
        window.OnRewardMeso(7);
        Assert.That(r.Reward.Meso, Is.EqualTo(7));
    }

    /// <summary>A script's exp comes as the plain exp gain too (ExpUp reason 0). That one writes chat lines and asks for no
    /// notice, so the talk's own is the only toast.</summary>
    [Test]
    public void APlainExpGainAsksForNoNoticeOfItsOwn()
    {
        Assert.That(ExpNoticeOf(0), Is.False);
        Assert.That(ExpNoticeOf(3007), Is.True, "the reasons that do have one");
    }

    static bool ExpNoticeOf(int type) => ExpChatLines.Compose(450, type, false, false, _ => "{0}", _ => "{0}", () => "").Notify;

    [Test]
    public void TheGameTakesTheRewardsWithOrWithoutAWindow()
    {
        string hud = HudSource.File("HudScene.cs");
        Assert.That(hud, Does.Contain("EnsureRewardNotify()?.ShowExp(v, 0)"));
        Assert.That(hud, Does.Contain("EnsureRewardNotify()?.ShowMoney(v, 0)"));
        string talk = HudSource.File("../scripts/world/NpcTalk.cs");
        Assert.That(talk, Does.Contain("Rewards.Take(m, "));
        Assert.That(talk, Does.Contain("Rewards = Rewards,"), "the window reads the same list");
    }
}
