using System;
using System.Collections.Generic;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for MesoChatLine + AdditionalBuffList.PcBangBonusFlags (UIWorldShareInfoEventListener::FUN_1413612c0,
/// uiworldshareinfoeventlistener.cpp:225-245; AdditionalCliList::OnPCBangEffectAdded/Removed, additionalcli_2.cpp:1296-1325)
/// and OwnIdleSub.Speak + ChatSpeakerBalloon.SpeakerTurn (MyPC::vfunc_94, mypc.cpp:2908; StateIdle::vfunc_21,
/// stateidle.cpp:484-490, 667-670).
/// </summary>
public class ChatAndPcBangGapTests
{
    static string CommonStub(int id) => id switch
    {
        MesoChatLine.GainStringId => "Gained {0} mesos.",
        MesoChatLine.LossStringId => "Spent {0} mesos.",
        MesoChatLine.PcBangSuffixStringId => " (PC Bang +{0})",
        _ => $"#{id:x}",
    };

    [Test]
    public void MesoLineAppendsPcBangSuffixOnlyWhenFlagAndKindMatch()
    {
        // Gain with PC bang meso flag and kind 0x15 or 0xea61 appends 0x2c5
        Assert.That(MesoChatLine.Format(1250, 0x15, 2, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos. (PC Bang +1,250)"));
        Assert.That(MesoChatLine.Format(1250, 0xea61, 3, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos. (PC Bang +1,250)"));

        // Other kinds never append the suffix
        Assert.That(MesoChatLine.Format(1250, 0, 2, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos."));
        Assert.That(MesoChatLine.Format(1250, 1, 2, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos."));

        // Missing meso flag (only exp flag 1, or 0) never appends the suffix
        Assert.That(MesoChatLine.Format(1250, 0x15, 0, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos."));
        Assert.That(MesoChatLine.Format(1250, 0x15, 1, 2, CommonStub), Is.EqualTo("Gained 1,250 mesos."));

        // Losses and zero never append the suffix
        Assert.That(MesoChatLine.Format(-500, 0x15, 2, 2, CommonStub), Is.EqualTo("Spent 500 mesos."));
        Assert.That(MesoChatLine.Format(0, 0x15, 2, 2, CommonStub), Is.Null);
    }

    [Test]
    public void AdditionalBuffListComputesAndClearsPcBangBonusFlags()
    {
        var pcBangLevel = new AdditionalLevelData
        {
            SpecialAbilities = new Dictionary<int, int> { [1] = 10, [2] = 20 },
        };
        var expOnlyLevel = new AdditionalLevelData
        {
            SpecialAbilities = new Dictionary<int, int> { [1] = 10 },
        };
        var list = new AdditionalBuffList((id, lv) =>
            id == MesoChatLine.DefaultPcBangEffectId ? (lv == 1 ? pcBangLevel : expOnlyLevel) : null);

        Assert.That(list.PcBangBonusFlags(MesoChatLine.DefaultPcBangEffectId, 1, 2), Is.EqualTo(0));

        // Add PC bang buff with SA 1 + SA 2 -> flags 1 | 2 = 3
        list.Apply(new BuffPacket(BuffPacket.Add, 1, 10, 1, 0,
            new BuffState(0, 60000, MesoChatLine.DefaultPcBangEffectId, 1, 1, 1), 0));
        Assert.That(list.PcBangBonusFlags(MesoChatLine.DefaultPcBangEffectId, 1, 2), Is.EqualTo(3));

        // Remove buff -> flags return to 0
        list.Apply(new BuffPacket(BuffPacket.Remove, 1, 10, 1, 0, null, null));
        Assert.That(list.PcBangBonusFlags(MesoChatLine.DefaultPcBangEffectId, 1, 2), Is.EqualTo(0));

        // Add exp-only level (SA 1 only) -> flag 1 (no meso flag 2)
        list.Apply(new BuffPacket(BuffPacket.Add, 1, 11, 1, 0,
            new BuffState(0, 60000, MesoChatLine.DefaultPcBangEffectId, 2, 1, 1), 0));
        Assert.That(list.PcBangBonusFlags(MesoChatLine.DefaultPcBangEffectId, 1, 2), Is.EqualTo(1));

        // Session / field reset via ClearAll clears the flags
        list.ClearAll();
        Assert.That(list.PcBangBonusFlags(MesoChatLine.DefaultPcBangEffectId, 1, 2), Is.EqualTo(0));
    }

    [Test]
    public void OwnIdleSubSpeakTransitionsToSub6AndExpiresBackToStand()
    {
        var idle = new OwnIdleSub();
        idle.Enter(runX: false, onWater: false);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Stand));

        // StateIdle::vfunc_21(0): enters sub 6 (Talk) with 5000 ms leave timer
        idle.Speak(1000, 5000);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Talk));
        Assert.That(idle.IsTalk, Is.True);
        Assert.That(WeaponStance.StateHoldsWeapons(WeaponStance.StateIdle, idle.Sub), Is.False, "StateIdle::vfunc_15 returns 0 in sub 6");

        // Before 5000 ms elapses, sub stays 6
        idle.Frame(runX: false, onWater: false, waterRunner: false, cubeMode1: false, holdsLift: false);
        idle.UpdateTimers(5999, battle: false, busy: false, looking: false, delayMs: 20000, () => 0);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Talk));

        // At 5000 ms, m_timerLeave expires and returns sub to Stand (1)
        idle.UpdateTimers(6000, battle: false, busy: false, looking: false, delayMs: 20000, () => 0);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Stand));
        Assert.That(idle.IsTalk, Is.False);

        // Reset path: Enter(false, false) (teleport / field change / death / revival) clears active talk sub and timer
        idle.Speak(7000, 5000);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Talk));
        idle.Enter(runX: false, onWater: false);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Stand));
        idle.UpdateTimers(13000, battle: false, busy: false, looking: false, delayMs: 20000, () => 0);
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Stand));
    }

    [Test]
    public void ChatSpeakerBalloonFiresSpeakerTurnForLocalPlayer()
    {
        var balloons = new ChatBalloonController();
        var me = new ChatBalloonController.Actor { IsMyPc = true };
        var idle = new OwnIdleSub();
        idle.Enter(false, false);

        var speaker = new ChatSpeakerBalloon(balloons)
        {
            LocalPlayer = () => me,
            FindPc = n => n == "Hero" ? me : null,
            Status = () => new GameOption.Status(true) { DisplayNormalChatBalloon = true },
            SpeakerTurn = a => { if (a.IsMyPc) idle.Speak(100, 5000); },
        };

        Assert.That(speaker.Show("Hero", "hello!", 0), Is.EqualTo(1));
        Assert.That(idle.Sub, Is.EqualTo(OwnIdleSub.Talk));
    }
}
