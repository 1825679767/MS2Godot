using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The readers of AdditionalCliList's stun (m_motion.m_nStun, FUN_1409709b0 @0x1409709b0 / IsStunned @0x1409709d0): the own
/// pc's key reads and move gate (Unk_PCMove::FUN_141683ef0, unit_141682f80.cpp:509-511), and the stun every other owner's
/// list keeps each frame (AdditionalCliList::Update's FUN_1409713b0, additionalcli_2.cpp:786-833), which their skill state's
/// exit and their magics read.
/// </summary>
[NonParallelizable]   // sets a process-wide hook the product reads (InputBlock.OwnStunned)
public class StunGateTests
{
    static readonly AdditionalLevelData Stun = new() { Level = 1, Stun = 2 };
    static readonly AdditionalLevelData Plain = new() { Level = 1 };
    static AdditionalLevelData Level(uint id, ushort level) => id switch { 1 => Stun, 2 => Plain, _ => null };

    static BuffPacket Add(int key, uint id) => new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 1000, id, 1, 1, 1), 0);

    Func<bool> savedStunned;
    Func<uint> savedFlags;
    Func<bool> savedDead;
    Func<bool> savedRideeStunned, savedGuideStunned, savedRiding;

    [SetUp]
    public void SetUp()
    {
        savedRideeStunned = InputBlock.RideeStunned;
        savedGuideStunned = InputBlock.GuideStunned;
        savedRiding = InputBlock.OwnRiding;
        InputBlock.RideeStunned = () => false;
        InputBlock.GuideStunned = () => false;
        InputBlock.OwnRiding = () => false;
        savedStunned = InputBlock.OwnStunned;
        savedFlags = InputBlock.OwnStateFlags;
        savedDead = InputBlock.OwnDead;
        InputBlock.OwnStateFlags = () => 0;
        InputBlock.OwnDead = () => false;
    }

    [TearDown]
    public void TearDown()
    {
        InputBlock.OwnStunned = savedStunned;
        InputBlock.OwnStateFlags = savedFlags;
        InputBlock.OwnDead = savedDead;
        InputBlock.RideeStunned = savedRideeStunned;
        InputBlock.GuideStunned = savedGuideStunned;
        InputBlock.OwnRiding = savedRiding;
    }

    [Test]
    public void AStunnedPcsKeysReadNothingUntilItsListSumsAgain()
    {
        // MyPC::FUN_141526730 reads the cast keys through Unk_PCMove::WasKeyPressed / IsKeyDown, which give nothing while
        // FUN_141683ef0 finds the list's stun with m_ready 0 (unit_141682f80.cpp:509-511)
        var list = new AdditionalBuffList(Level);
        InputBlock.OwnStunned = () => list.IsStunned;
        Assert.That(InputBlock.OwnKeysBlocked, Is.False, "no stun yet");
        list.Add(Add(1, 1));
        Assert.That(list.UpdateStun(true, true), Is.Not.Null, "the stun buff enters StateStun");
        Assert.That(InputBlock.OwnKeysBlocked, Is.True, "the stunned pc's keys read nothing");
        Assert.That(MoveGate.Passes(false, false, 0, list.IsStunned, 0), Is.False);

        list.Remove(1, 7);
        Assert.That(InputBlock.OwnKeysBlocked, Is.True, "the stun stays until the next Update");
        list.UpdateStun(true, true);
        Assert.That(InputBlock.OwnKeysBlocked, Is.False, "the removal's sum cleared it");
        Assert.That(MoveGate.Passes(false, false, 0, list.IsStunned, 0), Is.True);
    }

    [Test]
    public void TheMountsKeyGateIsNotTheRidersStunButItsStateFlagsAndDeath()
    {
        // Ridee::UpdateRunEffects reads the ridee's own Unk_PCMove (ridee.cpp:719), whose FUN_141683ef0 asks its owner, the ridee
        // (unit_141682f80.cpp:496-517): the rider's stun is its own list's, not the mount's run
        InputBlock.OwnStunned = () => true;
        Assert.That((InputBlock.OwnKeysBlocked, InputBlock.RideeKeysBlocked), Is.EqualTo((true, InputBlock.Active)));
        // the ridee's flags are the rider's (the ride on's copy, pcbase.cpp:3310; AddStateFlags passes each on, :1228-1234),
        // so its vfunc_63 term (:507) shuts the mount's keys with the rider's
        InputBlock.OwnStunned = () => false;
        InputBlock.OwnStateFlags = () => KeyInputLayers.MoveStateFlag;
        Assert.That(InputBlock.RideeKeysBlocked, Is.True, "the rider's state flag");
        // and the local player's dead test (:503) is asked for every owner
        InputBlock.OwnStateFlags = () => 0;
        InputBlock.OwnDead = () => true;
        Assert.That(InputBlock.RideeKeysBlocked, Is.True, "the local player dead");
    }

    [Test]
    public void TheMountsOwnListsStunShutsItsKeysUntilItsListSumsAgain()
    {
        // the Ridee is a PCBase with its own AdditionalCliList: OnBuff finds it by its object id (FUN_141bd1200,
        // scenestategame.cpp:7591-7603), its Update latches the stun (FUN_1409713b0, additionalcli_2.cpp:786-835; not a PC, so
        // the plain entry) and its Unk_PCMove's FUN_141683ef0 reads it with m_ready 0 (unit_141682f80.cpp:509-511)
        var mount = new AdditionalBuffList(Level);
        InputBlock.RideeStunned = () => mount.IsStunned;
        InputBlock.OwnRiding = () => true;
        Assert.That(InputBlock.RideeKeysBlocked, Is.EqualTo(InputBlock.Active), "no stun yet");
        mount.Add(Add(1, 1));
        Assert.That(InputBlock.RideeKeysBlocked, Is.EqualTo(InputBlock.Active), "not latched before the mount's update");
        Assert.That(mount.UpdateStun(true, false)?.Sub, Is.EqualTo(StunState.SubPlain));
        Assert.That(InputBlock.RideeKeysBlocked, Is.True, "the stunned mount's keys read nothing");
        Assert.That(InputBlock.ClickedMoveBlocked, Is.True, "the riding click move gets no direction");
        Assert.That(InputBlock.OwnKeysBlocked, Is.EqualTo(InputBlock.Active), "the rider's own keys are not the mount's stun");
        mount.Remove(1, 7);
        mount.UpdateStun(true, false);
        Assert.That((InputBlock.RideeKeysBlocked, InputBlock.ClickedMoveBlocked), Is.EqualTo((InputBlock.Active, false)),
            "the removal's sum cleared it");
    }

    [Test]
    public void TheRidingMoveReadsTheMountsGateNotTheRiders()
    {
        // MyPC::vfunc_53 leaves the pc's move direction alone while it rides (mypc.cpp:2941-2946); the mount's states read the
        // ridee's Unk_PCMove (statewalk.cpp:223), whose gate asks the ridee's list, not the rider's
        InputBlock.OwnStunned = () => true;
        Assert.That(InputBlock.ClickedMoveBlocked, Is.True, "on foot the stunned pc's click move stops");
        InputBlock.OwnRiding = () => true;
        Assert.That(InputBlock.ClickedMoveBlocked, Is.False, "riding, the rider's stun does not stop the mount");
        InputBlock.RideeStunned = () => true;
        Assert.That(InputBlock.ClickedMoveBlocked, Is.True, "the mount's own stun does");
        // the ridee's flags are the rider's (pcbase.cpp:1228-1244): a state flag still stops the riding click move
        InputBlock.RideeStunned = () => false;
        InputBlock.OwnStateFlags = () => KeyInputLayers.MoveStateFlag;
        Assert.That(InputBlock.ClickedMoveBlocked, Is.True, "the rider's state flag");
    }

    [Test]
    public void TheGuidesOwnListsStunShutsItsKeys()
    {
        // the construction guide is a PCBase registered by its object id (OnGuideObject, scenestategame.cpp:12317) with its own
        // list; its Unk_PCMove's gate reads that list's stun, not the owner's
        var guide = new AdditionalBuffList(Level);
        InputBlock.GuideStunned = () => guide.IsStunned;
        InputBlock.OwnStunned = () => true;
        Assert.That(InputBlock.GuideKeysBlocked, Is.EqualTo(InputBlock.Active), "the owner's stun is not the guide's");
        guide.Add(Add(1, 1));
        guide.UpdateStun(true, false);
        Assert.That(InputBlock.GuideKeysBlocked, Is.True, "the stunned guide's keys read nothing");
        guide.Add(Add(2, 2));
        guide.UpdateStun(true, false);
        Assert.That(InputBlock.GuideKeysBlocked, Is.True, "a sum with the stun effect still on latches it again");
        guide.Remove(1, 7);
        guide.UpdateStun(true, false);
        Assert.That(InputBlock.GuideKeysBlocked, Is.EqualTo(InputBlock.Active));
    }

    [Test]
    public void AnotherOwnersListKeepsItsStunOnlyWhileItsChecksPass()
    {
        // FUN_1409713b0 returns before its loop when the owner has no health or is in StateGrabTarget (:788-794): nothing kept
        var list = new AdditionalBuffList(Level);
        list.Add(Add(1, 1));
        Assert.That(list.UpdateStun(StunState.BuffMayEnter(0, 1, false), false), Is.Null, "no health");
        Assert.That(list.UpdateStun(StunState.BuffMayEnter(100, StunState.StateGrabTarget, false), false), Is.Null, "StateGrabTarget");
        Assert.That(list.IsStunned, Is.False);

        // a living npc: the stun is kept (:829) and the entry is the plain set for stun 2 (an npc owner, :806-815)
        var npc = list.UpdateStun(StunState.BuffMayEnter(100, 1, false), false);
        Assert.That(npc, Is.Not.Null);
        Assert.That(npc.Value.Stun, Is.EqualTo(2));
        Assert.That(npc.Value.Sub, Is.EqualTo(StunState.SubPlain));
        Assert.That(list.IsStunned, Is.True);

        // another player lies down (0x3d); the kept stun survives a frame whose checks fail, as m_nStun is cleared only by a sum
        var pc = new AdditionalBuffList(Level);
        pc.Add(Add(1, 1));
        Assert.That(pc.UpdateStun(true, true)?.Sub, Is.EqualTo(StunState.SubDown));
        Assert.That(pc.UpdateStun(false, true), Is.Null);
        Assert.That(pc.IsStunned, Is.True);
        pc.Add(Add(2, 2));
        pc.UpdateStun(false, true);
        Assert.That(pc.IsStunned, Is.False, "the changed list's sum, with the checks failing, keeps nothing");
    }
}
