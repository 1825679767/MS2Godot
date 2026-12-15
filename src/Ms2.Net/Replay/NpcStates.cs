namespace Ms2.Net.Replay;

/// <summary>The states a CNpc has (CNpc init, unit_14108e1e0_npcactorandvibrate.cpp:479-490) and which of them a sync block enters.</summary>
public static class NpcStates
{
    /// <summary>StateIdleNPC 1, StateWalkNPC 2, StateJumpNpc 6, StateDeadNPC 0xc, StateHitNPC 0xd, StateSkill 0x10, StateSpawn 0x11,
    /// StateStun 0x12, StateTalkNpc 0x16, StateRegen 0x17, StatePuppetNpc 0x23, StateSummonPortal 0x38.</summary>
    public static bool Registered(byte state) => state is 1 or 2 or 6 or 0xc or 0xd or 0x10 or 0x11 or 0x12 or 0x16 or 0x17 or 0x23 or 0x38;

    /// <summary>
    /// Whether a sync block with a new serial changes the npc to <paramref name="state"/> (ApplySyncBlock :1024-1032): not gosNone (0),
    /// not 0x12 (the block returns before the change), and only a state the npc has: CStateManager::ChangeState returns for any other
    /// (statemanager.cpp:295), so the npc stays in its state (an emotion state 0xb, which PCs have, is one).
    /// </summary>
    public static bool BlockEnters(byte state) => state != 0x12 && Registered(state);

    /// <summary>
    /// <see cref="BlockEnters"/> with the npc's buffs' stun (AdditionalCliList::FUN_1409709b0, m_motion.m_nStun, which
    /// FUN_1409713b0 latches): ApplySyncBlock returns before the change for 0x12 or a stunned npc (:1025-1026), but that test
    /// comes after the spawn (0x11, :975-984), talk (0x16, :985-1006), summon portal (0x38, :1007-1013) and hit (0xd,
    /// :1014-1023) branches, so a stunned npc still takes those four (StateStun is left for them; the buff's entry of the
    /// next frame brings it back, additionalcli_2.cpp:831).
    /// </summary>
    public static bool BlockEnters(byte state, bool stunned) =>
        BlockEnters(state) && (!stunned || state is 0x11 or 0x16 or 0x38 or 0xd);

    /// <summary>
    /// Whether a sync block's change to <paramref name="state"/> runs the state's entry (vfunc_4) for an npc in
    /// <paramref name="current"/>: CStateManager::ChangeState (statemanager.cpp:291-299) asks the current state's vfunc_25 when the
    /// state is the same and the change is not forced, and State::vfunc_25 (state.cpp:751-755) refuses it (none of the npc's
    /// states overrides it), so the entry does not run again. ApplySyncBlock forces only the talk (0x16, :1006) and hit (0xd,
    /// :1022) changes; the spawn branch (:977) tests the current state itself.
    /// </summary>
    public static bool EntryRuns(byte state, byte current) => state != current || state is 0x16 or 0xd;

    /// <summary>
    /// ApplySyncBlock's play of the block's own sequence (:953-956, the sequence that is not a jump's): not for a block of the
    /// spawn state (0x11) and not while the npc's buffs stun it (FUN_1409709b0), so a stunned npc keeps its stun sequence.
    /// A jump block's arc play (:916-929) and the hit block's replay (:1022) are not under this test.
    /// </summary>
    public static bool BlockPlays(byte state, bool stunned) => !stunned && state != 0x11;

    /// <summary>
    /// <see cref="BlockEnters(byte, bool)"/> for a pet (CPet, unit_140b0f4c0_petactor.cpp:225-227): CPet's constructor adds
    /// StateSummonRevive (0x30), StateSummonExpire (0x31, <see cref="PetExpireState"/>) and StateSummonItemPick (0x32,
    /// <see cref="PetItemPickState"/>) to the npc's states. The stunned test is the same (ApplySyncBlock :1025). No client code
    /// changes a pet to 0x31 (only the register names it), so a sync block is its only way in.
    /// </summary>
    public static bool BlockEntersPet(byte state, bool stunned) =>
        state is PetReviveState.StateId or PetExpireState.StateId or PetItemPickState ? !stunned : BlockEnters(state, stunned);

    /// <summary>StateSummonItemPick's id (StateSummonItemPick::vfunc_1 @0x1417fa120, statesummon.cpp:893): the pet asks for the drop it
    /// chooses on every frame it is in this state (vfunc_3 @0x1417f9a60).</summary>
    public const byte PetItemPickState = 0x32;
}
