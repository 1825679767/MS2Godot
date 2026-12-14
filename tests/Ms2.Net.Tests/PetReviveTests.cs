using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>A pet's StateSummonRevive (statesummon.cpp:787-815): the state a pet's sync block enters and the Revival mode 3 send.</summary>
public class PetReviveTests
{
    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    [Test]
    public void TheRequestIsModeThreeAndThePetObjectIdOnTheRevivalOpcode()
    {
        var p = new PetRevivalRequest(0x01020304);
        Assert.That(p.Op, Is.EqualTo(Outbound.Revival));
        Assert.That(Bytes(p), Is.EqualTo(new byte[] { 3, 4, 3, 2, 1 }));
    }

    [Test]
    public void OnlyAPetEntersTheReviveState()
    {
        Assert.That(NpcStates.BlockEnters(0x30), Is.False, "a plain npc has no StateSummonRevive");
        Assert.That(NpcStates.BlockEntersPet(0x30, false), Is.True);
        Assert.That(NpcStates.BlockEntersPet(0x30, true), Is.False, "a stunned pet takes no state change but the four branches'");
        for (int s = 0; s < 256; s++)
            if (s != 0x30 && s != 0x32)
                foreach (bool stunned in new[] { false, true })
                    Assert.That(NpcStates.BlockEntersPet((byte)s, stunned), Is.EqualTo(NpcStates.BlockEnters((byte)s, stunned)), $"state 0x{s:x}");
    }

    [Test]
    public void ThePetFlagsRequestIsModeSixThenWritePetFlagsInWireOrder()
    {
        var p = new PetFlagsRequest(new PetFlags(1, 0, 1, 0, 1, 1, 0, 1, 0x01020304, 1));
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestPet));
        Assert.That(Bytes(p), Is.EqualTo(new byte[] { 6, 1, 0, 1, 0, 1, 1, 0, 1, 4, 3, 2, 1, 1 }), "mode, eight u8, the i32 rarity, the pet item u8 (WritePetFlags @0x1401ff810)");
    }

    [Test]
    public void OnlyAPetEntersTheItemPickState()
    {
        Assert.That(NpcStates.PetItemPickState, Is.EqualTo(0x32));
        Assert.That(NpcStates.BlockEnters(0x32), Is.False, "a plain npc has no StateSummonItemPick");
        Assert.That(NpcStates.BlockEntersPet(0x32, false), Is.True);
        Assert.That(NpcStates.BlockEntersPet(0x32, true), Is.False, "a stunned pet takes no state change but the four branches'");
        Assert.That(NpcStates.BlockEntersPet(0x31, false), Is.False, "StateSummonExpire (0x31) is NOT PORTED (pet voice needs a pet balloon actor)");
    }

    [Test]
    public void TheTimerRunsOutThreeSecondsAfterTheEntryAndSendsOnlyForADeadOwnerWhoseRevivalIsOpen()
    {
        var s = new PetReviveState();
        Assert.That(s.Update(10_000, true, false), Is.False, "not entered");
        s.Enter(1000);
        Assert.That(s.Update(3999, true, false), Is.False, "2999 ms in");
        Assert.That(s.Update(4000, true, false), Is.True, "3000 ms in");
    }

    [Test]
    public void ARunOutTimerIsResetWhetherOrNotThePacketWentOut()
    {
        foreach (var (dead, blocked) in new[] { (false, false), (true, true), (false, true) })
        {
            var s = new PetReviveState();
            s.Enter(0);
            Assert.That(s.Update(3000, dead, blocked), Is.False, $"dead {dead} blocked {blocked}");
            Assert.That(s.Running, Is.False);
            Assert.That(s.Update(6000, true, false), Is.False, "Timer::Reset zeroes the period: it never runs out again");
        }
    }

    [Test]
    public void OneSendForEachEntryAndTheExitDisarmsTheTimer()
    {
        var s = new PetReviveState();
        s.Enter(0);
        Assert.That(s.Update(3000, true, false), Is.True);
        Assert.That(s.Update(6000, true, false), Is.False);
        Assert.That(s.Update(9000, true, false), Is.False);
        s.Enter(9000);
        s.Exit();
        Assert.That(s.Update(20_000, true, false), Is.False, "left before it ran out");
        s.Enter(20_000);
        Assert.That(s.Update(23_000, true, false), Is.True, "a new entry sends again");
    }

    /// <summary>The pet's frames as NpcLayer runs them: the packets of a frame set the state id, then the step syncs and updates.</summary>
    static bool Frame(PetReviveState s, byte state, long nowMs)
    {
        if (!s.Sync(state == PetReviveState.StateId, nowMs)) return false;
        return s.Update(nowMs, true, false);
    }

    [Test]
    public void ATombstoneHitAndTheNextControlInOneFrameEnterTheStateAnewAndSendAgain()
    {
        var s = new PetReviveState();
        Assert.That(Frame(s, PetReviveState.StateId, 0), Is.False, "entered");
        Assert.That(Frame(s, PetReviveState.StateId, 3000), Is.True, "first send");
        // the frame the hit and the control arrive in: the hit's state change leaves 0x30 in the call, the control enters it again
        s.LeaveNow();
        Assert.That(Frame(s, PetReviveState.StateId, 3016), Is.False, "entered anew");
        Assert.That(Frame(s, PetReviveState.StateId, 6015), Is.False, "2999 ms in");
        Assert.That(Frame(s, PetReviveState.StateId, 6016), Is.True, "the next hit's send");
    }

    [Test]
    public void WithoutTheLeaveTheSameFrameControlIsTakenForTheEntryThatIsStillOn()
    {
        var s = new PetReviveState();
        Frame(s, PetReviveState.StateId, 0);
        Assert.That(Frame(s, PetReviveState.StateId, 3000), Is.True);
        Assert.That(Frame(s, PetReviveState.StateId, 6000), Is.False);
        Assert.That(Frame(s, PetReviveState.StateId, 60_000), Is.False, "never again: the timer was reset and not armed");
    }

    [Test]
    public void ALeaveWhileNotInTheStateDoesNothing()
    {
        var s = new PetReviveState();
        s.LeaveNow();
        Assert.That(s.Entered, Is.False);
        Assert.That(Frame(s, 1, 0), Is.False);
        Assert.That(Frame(s, PetReviveState.StateId, 10), Is.False, "entered");
        Assert.That(Frame(s, PetReviveState.StateId, 3010), Is.True);
    }

    [Test]
    public void TheHitWithoutANewControlLeavesThePetOutOfTheState()
    {
        var s = new PetReviveState();
        Frame(s, PetReviveState.StateId, 0);
        s.LeaveNow();
        for (long t = 16; t < 20_000; t += 1000) Assert.That(Frame(s, 1, t), Is.False);
        Assert.That(s.Running, Is.False);
    }
}
