using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// StateSummonExpire (0x31, <see cref="PetExpireState"/>): a pet's sync block enters it, a plain npc's does not; its update says
/// the tired line at once after the entry and then each PetTiredTime; a new entry sets the timer anew.
/// </summary>
public class PetExpireStateTests
{
    [Test]
    public void OnlyAPetBlockEntersTheExpireState()
    {
        Assert.That(PetExpireState.StateId, Is.EqualTo(0x31));
        Assert.That(NpcStates.BlockEnters(0x31, false), Is.False, "a plain npc has no StateSummonExpire");
        Assert.That(NpcStates.BlockEntersPet(0x31, false), Is.True);
        Assert.That(NpcStates.BlockEntersPet(0x31, true), Is.False, "a stunned pet takes no state change but the four branches'");
    }

    [Test]
    public void TheTiredLineComesAtTheEntryAndThenEachTiredTime()
    {
        var s = new PetExpireState();
        Assert.That(s.Update(1000, 10000), Is.False, "not in the state");
        Assert.That(s.Sync(true), Is.True);
        Assert.That(s.Update(1000, 10000), Is.True, "Unk_IntervalTimer::Check fires at once after the entry (m_nLast 0)");
        Assert.That(s.Update(1016, 10000), Is.False);
        Assert.That(s.Update(10999, 10000), Is.False, "under PetTiredTime");
        Assert.That(s.Update(11000, 10000), Is.True, "PetTiredTime after the last line");
        Assert.That(s.Update(20999, 10000), Is.False);
        Assert.That(s.Update(21000, 10000), Is.True);
    }

    [Test]
    public void ANewEntrySetsTheTimerAnew()
    {
        var s = new PetExpireState();
        s.Sync(true);
        Assert.That(s.Update(0, 10000), Is.True);
        Assert.That(s.Update(500, 10000), Is.False);
        s.Sync(true);
        Assert.That(s.Update(600, 10000), Is.False, "the same state again is no entry (State::vfunc_25)");
        Assert.That(s.Sync(false), Is.False);
        Assert.That(s.Update(700, 10000), Is.False, "left: no update");
        s.Sync(true);
        Assert.That(s.Update(800, 10000), Is.True, "a new entry: at once again");
        s.LeaveNow();
        s.Sync(true);
        Assert.That(s.Update(900, 10000), Is.True, "a change to another state and back in one frame is a new entry");
    }
}
