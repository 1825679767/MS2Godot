using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// Unk_InventorySkillRequest (skillslot.cpp:2888): what a key press asks the skill system to cast. The ctor @0x141763fa0 takes
/// the skill and level, a new cast id (GenerateUniqueId) and the server tick; motion 0, zero position and direction, rotation 0,
/// no key, b38 set, b39 / b3a clear, no item.
/// </summary>
public sealed class CastRequest
{
    public uint SkillId;
    public ushort Level;
    public long CastId;
    public int Tick;
    public byte Motion;
    public Vector3 Position, Direction;
    public float RotZ;
    /// <summary>m_n34: the key the cast came from (0 = none).</summary>
    public int Key;
    /// <summary>m_b38: the level has a sequence (HasSequenceName); the ctor sets it.</summary>
    public bool HasSequence = true;
    /// <summary>m_b39: skip the aim (CreateSkillRecord calls PCBase::vfunc_100 only when clear).</summary>
    public bool NoAim;
    /// <summary>m_b3a (Unk_InventorySkillRequest itemUse): copied to the record's +0xae, sent as the payload's flag.</summary>
    public bool Flag;
    /// <summary>m_n40: the quick slot item's uid.</summary>
    public long ItemUid;

    public CastRequest(uint skillId, ushort level, long castId, int tick)
    {
        SkillId = skillId; Level = level; CastId = castId; Tick = tick;
    }
}

/// <summary>CSkillRecord after Init @0x1417595d0 (skillrecord.cpp:175): the request's fields, the rotation (0, 0, rotZ).</summary>
public sealed class CastRecord
{
    public SkillData Skill;
    public SkillLevelData Level;
    public int Tick, SendTick;
    public long CastId;
    public byte Motion;
    public Vector3 Position, Direction, Rotation;
    /// <summary>+0x74: the auto target's distance (PCBase::vfunc_101), or the packet's speed of a server cast's record
    /// (<see cref="SkillCast.FromServer"/>); 0 otherwise.</summary>
    public float TargetDistance;
    /// <summary>m_bAE (request b3a; m_bStorageItem: vfunc_102 also looks for the item in the pet bag), m_bAD (request b38).</summary>
    public bool Flag, HasSequence;
    /// <summary>m_nAttack (+0x90, 0 or 1): CSkillRecord::FUN_141759fc0 sets it when the skill state is done with the motion
    /// (StateSkill::FUN_1417ee120 after the sequence's end, stateskill.cpp:2895; a chained next cast with a sequence,
    /// :3177-3178); MyPC::vfunc_102 clears it when a cooling press is queued behind the record (mypc.cpp:1165).</summary>
    public bool MotionDone;
    /// <summary>m_bEnd: CSkillRecord::FUN_141759fe0, set when the skill state left with the record not yet
    /// <see cref="Done"/> (StateSkill::vfunc_5, stateskill.cpp:515-516).</summary>
    public bool Ended;
    /// <summary>m_nB0 / m_strB8: the actor and its node a hold attack is cast on (set by StateHoldData::FUN_1417cce10,
    /// stateholddata.cpp:441-442, and StateSkill::FUN_1417f0230, stateskill.cpp:2153-2154; copied to the next motion's record,
    /// :2980-2982). 0 / empty for every other cast.</summary>
    public int AttachId;
    public string AttachNode = "";
    /// <summary>Whether the record is attached to an actor (m_nB0 != 0: StateSkill::vfunc_4's sub state 0x3b,
    /// stateskill.cpp:491).</summary>
    public bool Attached => AttachId != 0;

    /// <summary>CSkillRecord::FUN_141759e40 @0x141759e40 (skillrecord.cpp:315-323): <see cref="Ended"/>, or the motion plus
    /// <see cref="MotionDone"/> at or past the level's motion count.</summary>
    public bool Done() => Ended || Level == null || Motion + (MotionDone ? 1 : 0) >= Level.Motions.Count;

    /// <summary>
    /// CSkillRecord::FUN_141759ad0 @0x141759ad0 (skillrecord.cpp:258-272), the z offset StateSkill::PickAttackTargets gives
    /// an attack's area (m_fZOffset, stateskill.cpp:2580): the motion's keyMove (m_fAC), or 0 with no motion, with the
    /// motion's movedistance (m_fB8) set, with <see cref="TargetDistance"/> (+0x74) set, or with <see cref="Direction"/>
    /// (m_ptDir, +0x5c) ZERO (DAT_143b01a60).
    /// </summary>
    public float AreaZOffset()
    {
        if (Level == null || Motion >= Level.Motions.Count) return 0f;
        var mo = Level.Motions[Motion];
        if (mo.MoveDistance != 0f || TargetDistance != 0f || Direction == Vector3.Zero) return 0f;
        return mo.KeyMove;
    }
    /// <summary>m_nA4: the key; m_n1b8: the item uid; m_nA8: the skill the default skill stands in for.</summary>
    public int Key;
    public long ItemUid;
    /// <summary>m_bNoBindCheck / m_bItemSkill (+0xac): the bind-on-use box's yes made the record, so vfunc_102 does not ask again
    /// (<see cref="ItemSkillBind"/>).</summary>
    public bool NoBindCheck;
    public uint Origin;
    /// <summary>m_nSendCount: counted up only by CSkillRecord::SendSkill (the sync send, skillrecord.cpp:441); 0 for a new
    /// cast, sent with every damage send.</summary>
    public int SendCount;
    /// <summary>m_nAttackIndex: the attack StateSkill::FireCurrentAttack @0x1417f0d60 (stateskill.cpp:2264) fires last.</summary>
    public int AttackIndex;
    /// <summary>m_n98: set by the loopend of a continue round (stateskill.cpp:911); the queued press of such a record plays
    /// the loop again instead of a new cast (FUN_1417f11d0 :1589).</summary>
    public bool Charged;
    /// <summary>m_n9c: queued behind the running skill (StateSkill::SetChargeRecord :1494) until FUN_1417f11d0 lets it go
    /// (:1588); while set the record's attacks do not fire (FireAttacksAtPoint :2276).</summary>
    public bool QueuedCharge;

    /// <summary>GetCooldownKey: SkillLevelData::GetMotionKey of the record's motion.</summary>
    public ulong CooldownKey => Level.MotionKey(Motion);

    // CSkillRecord m_targets (skillrecord.cpp:418): the ids hit per pointGroupID
    Dictionary<uint, HashSet<int>> targetGroups;

    /// <summary>CSkillRecord::AddTarget @0x14175a280 (skillrecord.cpp:418): <paramref name="id"/> joins the group.</summary>
    public void AddTarget(uint group, int id)
    {
        targetGroups ??= new();
        if (!targetGroups.TryGetValue(group, out var set)) targetGroups[group] = set = new();
        set.Add(id);
    }

    /// <summary>CSkillRecord::HasTarget @0x14175a360 (skillrecord.cpp:432).</summary>
    public bool HasTarget(uint group, int id) => targetGroups != null && targetGroups.TryGetValue(group, out var set) && set.Contains(id);

    /// <summary>m_targets.RemoveAll (CSkillRecord::SendSkill, skillrecord.cpp:450): every group emptied. The sets are
    /// cleared in place so a held skill's next rounds reuse them (0 B per round).</summary>
    public void RemoveAllTargets()
    {
        if (targetGroups == null) return;
        foreach (var kv in targetGroups) kv.Value.Clear();
    }

    /// <summary>The group's ids, null when none was added or the group was emptied.</summary>
    public HashSet<int> TargetGroup(uint group) =>
        targetGroups != null && targetGroups.TryGetValue(group, out var set) && set.Count > 0 ? set : null;
}

/// <summary>The cast state CSkillSystem and the PC keep, and what the cast checks read of the body and the clock.</summary>
public sealed class CastWorld
{
    /// <summary>CSkillSystem m_fLastCastTime (a float) / m_nLastCastSkill: the last cast's game time and skill; the ctor
    /// (skillslot.cpp:1821) sets both 0.</summary>
    public float LastCastTime;
    public uint LastCastSkill;
    /// <summary>CMainSystem::GetGameTime in seconds.</summary>
    public double GameTime;
    /// <summary>
    /// The client constants FUN_141769b70 reads (Unk_SsConst, skillslot.cpp:2247-2251): m_kFlyCast (+0xbdc0) is
    /// EnableSkillJumpDown, m_kCastReuse (+0xbe18, float) SkillGlobalCooldown and m_kCastRepeat (+0xbe70)
    /// SkillGlobalCooldown_CheckSameSkill (clientconstants.h:707-709). 0 here; <see cref="ReadConstants"/> sets them.
    /// </summary>
    public float CastReuse;
    public int CastRepeat, FlyCast;

    /// <summary>The three constants from the tables, else the client's defaults (unit_1402ab440_constantsblocks.cpp:1441-1443):
    /// EnableSkillJumpDown 0, SkillGlobalCooldown 0.5, SkillGlobalCooldown_CheckSameSkill 0. FUN_141769b70 reads each once into
    /// a function static (skillslot.cpp:3027, :3037), so the caller reads them once.</summary>
    public void ReadConstants(Ms2.Formats.World.ClientConstants k)
    {
        FlyCast = k.Int("EnableSkillJumpDown", 0);
        CastReuse = k.Float("SkillGlobalCooldown", 0.5f);
        CastRepeat = k.Int("SkillGlobalCooldown_CheckSameSkill", 0);
    }
    /// <summary>The body's (or the ridee's) IsJumping / IsRising.</summary>
    public bool Jumping, Rising;
    /// <summary>PCBase::vfunc_99(0) (pcbase.cpp:2544): falling for longer than 100 (the fall time) at speed over 0.3.</summary>
    public bool Falling;
    /// <summary>MyPC::GetCurStateId.</summary>
    public int StateId;
    /// <summary>The held quick slot item's count check (Unk_Inventory::HasItemCount(GetQuickSlotItemIdByKey(key), 1)).</summary>
    public Func<int, bool> KeyItemPresent = _ => true;
    /// <summary>
    /// PCBase::vfunc_100 (pcbase.cpp:2561), the aim of a new record. The caller ports what it can (position, move direction).
    /// </summary>
    public Action<CastRecord> Aim = _ => { };
    /// <summary>CSkillSystem m_nShowError (the ctor sets 1, skillslot.cpp:1849-1867): a refused cast shows its notice
    /// (FUN_141769440, skillslot.cpp:2168). Set by <see cref="SkillCast.InputStep"/>.</summary>
    public bool ShowError = true;
    /// <summary>CSkillSystem m_nCastAllowed (the ctor sets 0): FUN_14176a530 lets a cooling skill without useCoolDownShowUI
    /// through instead of refusing it with 0x23 (skillslot.cpp:3140-3146). Set by <see cref="SkillCast.InputStep"/>.</summary>
    public bool CastAllowed;
}

/// <summary>The client's cast request path: CKeyTable::GetSkillIdByKey, CSkillSystem::FUN_141764e30 / CreateSkillRecord /
/// FUN_141769b70, then CastGate.Why (FUN_14176a380).</summary>
public static class SkillCast
{
    /// <summary>Constants HoldAttackSkillID's default (unit_1402ab440_constantsblocks.cpp:1182): the skill StateHoldData's
    /// m_nHoldSkill names, cast at level 1 by the hold attack (FUN_1417cce10, StateSkill::FUN_1417f0230).</summary>
    public const int HoldAttackSkillDefault = 10700252;
    /// <summary>The attack action key (0x49401) the hold attack polls.</summary>
    public const int HoldAttackKey = 0x49401;
    /// <summary>The job group (GetJobGroupId) the hold attack needs: 0x46, the thief.</summary>
    public const int HoldAttackJobGroup = 0x46;

    /// <summary>
    /// StateSkill::GetMotionSpeedScale @0x1417ec0d0 (stateskill.cpp:1241): the record's motion's sequence speed through the
    /// owner's vfunc_98 (CLua::CalcPcAsiR of its current attack speed <paramref name="attackSpeed"/>, stat 0xd, pcbase.cpp:2278),
    /// the sequence speed as is for a move type 3 motion (<see cref="Ms2.Net.Replay.AttackSpeedRate"/>); 1 without a record
    /// or motion. <paramref name="mapType"/> is the field's, which a global row's cap depends on
    /// (<see cref="Ms2.Net.Replay.AttackSpeedRate.PcCap"/>).
    /// </summary>
    public static float MotionSpeedScale(CastRecord r, long attackSpeed, int mapType = 0)
    {
        if (r?.Level == null || r.Motion >= r.Level.Motions.Count) return 1f;
        var m = r.Level.Motions[r.Motion];
        return Ms2.Net.Replay.AttackSpeedRate.Motion(attackSpeed, m.SequenceSpeed, m.MoveType,
            Ms2.Net.Replay.AttackSpeedRate.PcCap(r.Skill?.IsGms2Row == true, mapType));
    }

    /// <summary>The attack key's action (CKeyTable::GetSkillIdByKey, keytable.cpp:1457).</summary>
    public const int AttackAction = 0x49401;

    /// <summary>
    /// CKeyTable::GetSkillIdByKey @0x14142dad0 for a key bound to the attack (keytable.cpp:1452): none without a player or
    /// while riding, skill 0x1312d01 in states 0x1b / 0x1c, else PC::GetNormalAttackSkillId.
    /// </summary>
    public static uint AttackKeySkill(SlotWorld w, CastWorld c, WeaponAction held, WeaponActionTable table, int rightHandSkill)
    {
        if (!w.HasPc || w.IsRiding) return 0;
        if (c.StateId is 0x1b or 0x1c) return 0x1312d01;
        return (uint)NormalAttackSkillId(held, table, rightHandSkill);
    }

    /// <summary>
    /// PC::GetNormalAttackSkillId @0x14165c570 (pc.cpp:2877): the held weapon action (else FindAction(0, 0)); when its
    /// normalAttack is 0, the right-hand item's skill (<paramref name="rightHandSkill"/>: the layer 5 item, else layer 0, slot 5;
    /// 0 without one) when there is an item, else 0.
    /// </summary>
    public static int NormalAttackSkillId(WeaponAction held, WeaponActionTable table, int rightHandSkill)
    {
        var a = held ?? table.FindAction(0, 0);
        if (a == null) return 0;
        if (a.NormalAttack == 0 && rightHandSkill != 0) return rightHandSkill;
        return a.NormalAttack;
    }

    /// <summary>
    /// MyPC::FUN_141526c80 @0x141526c80 (mypc.cpp:2633): the skill the level data's changeSkill block swaps the request to, at
    /// the same level (a GMS2 block's changeSkillLevel when it names one, <see cref="SkillChange.ChangeLevelAt"/>). With a running cast (<see cref="SlotWorld.RunningLevel"/>; with feature 0xca only one that is not a
    /// charging skill and has a combo output, Unk_SkillBlockA4::FUN_140803040) the first change skill the running skill's combo
    /// turns into another (GetOutputSkill) is taken; else the first change skill whose effect check is on
    /// (<see cref="SlotWorld.HasEffect"/> with the check's compare sign). True when the id or level was set.
    /// Callers: the own press (MyPC::vfunc_104, mypc.cpp:1728, <see cref="OwnSkill"/>), the compact pick (skillslot.cpp:2488),
    /// the held-key auto pick with feature 0xca (MyPC::FUN_141526730, mypc.cpp:1824-1828, <see cref="AutoPickSkill"/>), the
    /// emotion and action casts (MyPC::FUN_141525480, mypc.cpp:2382, through the own press's request) and the bag item's
    /// skill (Unk_Inventory::FUN_140a635f0, inventory.cpp:1390, <see cref="ItemRequest"/>). The skill state's auto change
    /// (StateSkill::FUN_1417f0570, stateskill.cpp:2188) and its veto (FUN_1417ef4a0, :3162) are <see cref="AutoChangePoll"/>
    /// and <see cref="AutoChangeVetoes"/>.
    /// </summary>
    public static bool ChangeSkill(SlotWorld w, ref uint skillId, ref ushort level)
    {
        var lv = w.Tables.Skills.GetSkillLevelData(skillId, level);
        if (lv == null) return false;
        var ch = lv.Change;
        int n = ch.CheckEffectId.Count;
        if (n == 0) return false;
        var cast = w.RunningLevel()?.Combo;
        if (cast != null && (!w.IsFeatureEnabled(0xca) || (!cast.ChargingSkill && cast.SwapSkill != 0)))
        {
            for (int i = 0; i < n; i++)
            {
                uint next = ch.ChangeSkillAt(i);
                if (next == cast.Output(next)) continue;
                skillId = next;
                level = ch.ChangeLevelAt(i, lv.Level);
                return true;
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (!w.HasEffect(ch.CheckEffectId[i], ch.CheckEffectLevel[i], ch.CheckEffectOverlapCount[i], ch.CheckEffectCompareFunc[i]))
                continue;
            skillId = ch.ChangeSkillAt(i);
            level = ch.ChangeLevelAt(i, lv.Level);
            return true;
        }
        return false;
    }

    /// <summary>
    /// MyPC::FUN_141526730's auto loop (mypc.cpp:1820-1829): the key's skill (GetSkillIdByKey, 0 = none) and, with feature
    /// 0xca, its <see cref="ChangeSkill"/> swap at MyPC::GetSkillLevel (:1824-1828); the swapped skill's row, which the loop
    /// reads for the press or key-down kind (:1831-1840). Only the auto loop swaps; the press loop reads the key's own row
    /// (:1803-1806). Null for no skill or no row. 0 B.
    /// </summary>
    public static SkillData AutoPickSkill(SlotWorld w, int skillId)
    {
        if (skillId == 0) return null;
        uint id = (uint)skillId;
        if (w.IsFeatureEnabled(0xca))
        {
            ushort level = w.Jobs?.SkillLevel(id) ?? 1;
            ChangeSkill(w, ref id, ref level);
        }
        return w.Tables.GetSkillData(id);
    }

    /// <summary>
    /// The own press's skill (mypc.cpp:1728-1729): <see cref="ChangeSkill"/>, then the request's m_b38 from the skill and
    /// level it lands on. The client's request keeps the ctor's true (Unk_InventorySkillRequest @0x141763fa0,
    /// skillslot.cpp:2894); the port takes the landed level's HasSequenceName (true when there is no row), which is the
    /// same for every sequence skill, so a swap from a skill with no sequence to one with a sequence casts.
    /// <paramref name="pollsSequence"/>: false in a state that asks only with m_b38 false (the climb states), so m_b38 is false.
    /// </summary>
    public static bool OwnSkill(SlotWorld w, ref uint skillId, ref ushort level, out bool hasSequence, bool pollsSequence = true)
    {
        bool changed = ChangeSkill(w, ref skillId, ref level);
        // the ladder, the rope and the climb wall poll with m_b38 false only (MyPC::vfunc_104(false, ...), state.cpp:634-639), so a
        // skill whose level has a sequence name is refused by FUN_141769b70's first test (skillslot.cpp:3011-3012), silently
        hasSequence = pollsSequence && (w.Tables.Skills.GetSkillLevelData(skillId, level)?.HasSequenceName ?? true);
        return changed;
    }

    /// <summary>
    /// StateSkill::FUN_1417f0570 @0x1417f0570 (stateskill.cpp:2161-2199), the auto change, for one running record: when
    /// <see cref="SkillFollow.AutoChangeWanted"/>, the running level's skill and level through <see cref="ChangeSkill"/>;
    /// unchanged gives null, else CreateSkillRecord of a request of that skill and level (the ctor's new cast id and server
    /// tick, no key, m_b38 set, no position: the aim sets it), and on success m_b11d is cleared and m_b11e set.
    /// The state's poll asks this each frame (FUN_1417eeb10, :3009) and the client makes a new record each time; here the
    /// record made for the same running record, skill and level is given again (the flags set again), and a refused
    /// request is checked again each frame (FUN_141769b70 on a kept request, <see cref="Check"/>) without a cast id or a
    /// record, so the change goes in the frame its sp, cooldown or state allows it, and a frame costs 0 B after the first.
    /// </summary>
    public sealed class AutoChangePoll
    {
        CastRecord running, record;
        uint skillId;
        ushort level;
        readonly CastRequest again = new(0, 0, 0, 0);   // the refused request, checked again
        public int LastWhy { get; private set; }

        public void Clear() { running = null; record = null; LastWhy = 0; }

        /// <summary>The auto change record, or null; <paramref name="castId"/> and <paramref name="tick"/> are read only for a
        /// new request.</summary>
        public CastRecord Get(SlotWorld w, CastWorld c, CastRecord run, int kind, ref SkillFollow.Window win, Func<long> castId,
            Func<int> tick)
        {
            if (!SkillFollow.AutoChangeWanted(run, kind, win)) return null;
            uint id = run.Level.Skill?.Id ?? run.Skill.Id;
            ushort lv = run.Level.Level;
            uint id0 = id;
            ushort lv0 = lv;
            ChangeSkill(w, ref id, ref lv);
            if (id == id0 && lv == lv0) return null;
            if ((object)running != run || skillId != id || level != lv)
            {
                running = run; skillId = id; level = lv; record = null; LastWhy = 0;
                Make(w, c, castId, tick);
            }
            else if (record == null && Retry(w, c)) Make(w, c, castId, tick);
            if (record == null) return null;
            win.AutoChangeEnd = false;
            win.AutoChanged = true;
            return record;
        }

        /// <summary>
        /// StateSkill::FUN_1417eeb10 (stateskill.cpp:3006-3010) for a key pressed this frame: <paramref name="press"/> is
        /// MyPC::vfunc_104's record for it (null when the request refused it); a null record runs the auto change
        /// FUN_1417f0570(0) (<see cref="Get"/> with kind 0), a press that gave a record does not (no request is made).
        /// </summary>
        public CastRecord AfterPress(CastRecord press, SlotWorld w, CastWorld c, CastRecord run, ref SkillFollow.Window win,
            Func<long> castId, Func<int> tick) =>
            SkillFollow.PressPollsAuto(press) ? Get(w, c, run, 0, ref win, castId, tick) : null;

        void Make(SlotWorld w, CastWorld c, Func<long> castId, Func<int> tick)
        {
            var res = CreateRecord(w, c, new CastRequest(skillId, level, castId(), tick()));
            record = res.Record;
            LastWhy = res.Why;
        }

        /// <summary>Whether the refused request now passes CreateRecord's check (the level row, the output and jump skill of
        /// <see cref="ResolveLevel"/> and <see cref="Check"/>, with the same request fields bar the cast id and tick, which the
        /// check does not read): FUN_1417f0570 calls CreateSkillRecord every frame (stateskill.cpp:2186-2198). 0 B.</summary>
        bool Retry(SlotWorld w, CastWorld c)
        {
            var lv = ResolveLevel(w, c, skillId, level, again.HasSequence);
            if (lv == null) return false;
            again.SkillId = skillId; again.Level = level;
            int why = Check(w, c, lv, again);
            if (why != 0) { LastWhy = why; return false; }
            return true;
        }
    }

    /// <summary>The result of a request: the record, or the reason (0 with no record: a refusal the client shows no code for).</summary>
    /// <remarks><paramref name="First"/>: the reason the asked skill was refused for before its default skill was tried (0 = none).</remarks>
    public readonly record struct Result(CastRecord Record, int Why, string Notice, int First = 0);

    /// <summary>
    /// FUN_141769b70's item test (skillslot.cpp:3055-3059): HasItemCount(GetQuickSlotItemIdByKey(key), 1) is not 0. The key's quick
    /// slot item id is the slot's own m_nItemId (CKeyTable::GetQuickSlotItemIdByKey, keytable.cpp:1562, SkillSlot::GetItemId), not
    /// the id of the item its uid finds; the count of that id (any rarity) comes from the caller. A key with no item id counts 0.
    /// </summary>
    public static bool KeyItemHeld(int key, Func<int, int> keyItemId, Func<int, int> countOf) =>
        keyItemId(key) is var id && id != 0 && countOf(id) >= 1;

    /// <summary>PCBase::vfunc_100 (pcbase.cpp:2598-2599): the auto target (vfunc_101) is skipped in the camera modes 10 and 9
    /// (the third and first person cameras, whose aim is the camera's).</summary>
    public static bool AutoTargetRuns(int cameraMode) => cameraMode is not (9 or 10);

    /// <summary>The own player's PCBase::IsDead for FUN_14176a380's 0xc (<see cref="CastGate.Why"/>): the dead flag of DeadUser and
    /// FieldAddUser, not the body's state, and its gender (a GMS2 skill may be for one
    /// only). A world taken once per state is brought up to date at each request.</summary>
    public static void OwnDead(SlotWorld w, MyCharacter me)
    {
        w.IsDead = me?.Dead ?? false;
        w.Gender = me?.User?.Gender ?? -1;
    }

    /// <summary>
    /// PCBase::vfunc_99(0) (pcbase.cpp:2544-2556) for the cast gate: the fall timer is past 100 ms (and the body more than 30
    /// above the ground, not grounded) in any state, the jump included, so the first 100 ms of a fall still cast. In a jump
    /// FUN_141769b70 lets a sequence skill through by the jump flag alone when <see cref="CastWorld.FlyCast"/>
    /// (EnableSkillJumpDown, 1 on both data sets) is set (skillslot.cpp:3027-3029).
    /// </summary>
    public static void OwnFalling(CastWorld c, bool fallTimerPast100) => c.Falling = fallTimerPast100;

    /// <summary>
    /// CSkillSystem::FUN_141764e30 @0x141764e30 (skillslot.cpp:2084): not learnt → notice s_err_not_learn_skill; the key's quick
    /// slot item (<paramref name="keyItemUid"/>, GetQuickSlotItemUidByKey): no such item (<paramref name="itemAtLevel"/> null)
    /// gives nothing, CanUseAtLevel false the notice s_err_not_enough_level, else the request carries the item's uid (m_n40);
    /// without <paramref name="itemAtLevel"/> a key with an item uid gives nothing. CreateSkillRecord; when that fails and the skill has a default skill, a reason 6 / 7 / 2 casts the default
    /// (useDefaultSkillID, or the normal attack when there is none or the reason is 2 and useDefaultSkill is set) at its level 1,
    /// with the record's origin the asked skill.
    /// </summary>
    public static Result Request(SlotWorld w, CastWorld c, CastRequest req, Func<int, int> normalAttack, Func<int, long> keyItemUid = null,
        Func<long, bool?> itemAtLevel = null)
    {
        var o = Settle(w, c, req, normalAttack, keyItemUid, itemAtLevel);
        if (o.Level == null) return new(null, o.Why, o.Notice, o.First);
        var rec = Build(c, req, o.Level);
        rec.Origin = o.Origin;
        return new(rec, 0, null, o.First);
    }

    /// <summary>What a request comes to before its record is made: the level row the record would take (null = refused, with the
    /// reason or notice), the asked skill of a normal attack fallback and the key's item.</summary>
    public readonly struct Outcome
    {
        public readonly SkillLevelData Level;
        public readonly int Why;
        public readonly string Notice;
        public readonly uint Origin;
        public readonly long ItemUid;
        /// <summary>The refusal of the asked skill whose default skill this is; 0 = none.</summary>
        public readonly int First;

        public Outcome(SkillLevelData level, int why, string notice, uint origin = 0, long itemUid = 0, int first = 0)
        {
            Level = level; Why = why; Notice = notice; Origin = origin; ItemUid = itemUid; First = first;
        }

        public bool Same(in Outcome o) =>
            (object)Level == o.Level && Why == o.Why && Notice == o.Notice && Origin == o.Origin && ItemUid == o.ItemUid && First == o.First;

        /// <summary>The record <paramref name="r"/> is what this request would make.</summary>
        public bool Gives(CastRecord r) =>
            Level != null && r != null && (object)Level == r.Level && Origin == r.Origin && ItemUid == r.ItemUid;
    }

    /// <summary>CSkillSystem::FUN_141764e30's checks (<see cref="Request"/>) without the record and its aim: the request takes
    /// the item, skill and level it lands on. 0 B.</summary>
    public static Outcome Settle(SlotWorld w, CastWorld c, CastRequest req, Func<int, int> normalAttack, Func<int, long> keyItemUid = null,
        Func<long, bool?> itemAtLevel = null)
    {
        if (w.Jobs == null || !w.Jobs.IsLearned(req.SkillId)) return new(null, 0, CastNotice.NotLearntKey);
        if (keyItemUid?.Invoke(req.Key) is long uid && uid != 0)
        {
            switch (itemAtLevel?.Invoke(uid))
            {
                case null: return new(null, 0, null);
                case false: return new(null, 0, CastNotice.NotEnoughLevelKey);
            }
            req.ItemUid = uid;
        }
        var r = SettleRecord(w, c, req);
        if (r.Level != null) return r;
        var level = CastGate.LevelData(w, req.SkillId);
        if (level == null) return r;
        var skill = level.Skill;
        if (skill.UseDefaultSkillId == 0 && !skill.UseDefaultSkill) return r;
        int why = Check(w, c, level, req);
        if (why == 0 || (why != 6 && why != 7 && why != 2)) return r;
        uint origin = 0;
        uint def = skill.UseDefaultSkillId;
        if (def == 0 || why == 2)
        {
            if (!skill.UseDefaultSkill) return r;
            def = (uint)normalAttack(0);
            origin = req.SkillId;
        }
        var defLevel = w.Tables.GetSkillData(def)?.GetLevelData(1);
        if (defLevel == null) return r;
        req.SkillId = def;
        req.Level = defLevel.Level;
        req.HasSequence = defLevel.HasSequenceName;
        var d = SettleRecord(w, c, req);
        return d.Level != null ? new(d.Level, 0, null, origin, req.ItemUid, why) : new(null, d.Why, d.Notice, first: why);
    }

    /// <summary>
    /// Unk_Inventory::FUN_140a635f0 (inventory.cpp:1379-1397), a double-clicked bag item's skill: the skill's level 1 row
    /// (none: nothing), MyPC::FUN_141526c80's swap (<see cref="ChangeSkill"/>), and CreateSkillRecord of a request with the
    /// swapped skill and level, m_b38 from the level 1 row read before the swap and the item uid (m_n40). It never goes
    /// through CSkillSystem::FUN_141764e30, so there is no learnt test, no key item and no useDefaultSkill fallback.
    /// <paramref name="req"/> brings the cast id, tick and aim; its skill, level, m_b38 and item uid are set here.
    /// </summary>
    public static Result ItemRequest(SlotWorld w, CastWorld c, CastRequest req, uint skillId, long itemUid)
    {
        var data = w.Tables.Skills.GetSkillLevelData(skillId, 1);
        if (data == null) return new(null, 0, null);
        ushort level = 1;
        ChangeSkill(w, ref skillId, ref level);
        req.SkillId = w.WeaponSkill(skillId);   // @gms 0x140463cb0; m_b38 stays the item skill's
        req.Level = level;
        req.HasSequence = data.HasSequenceName;
        req.ItemUid = itemUid;
        return CreateRecord(w, c, req);
    }

    /// <summary>
    /// The record of a consumable's use by id: CPetInventory::UseItemSkill @0x140c88f70 (petmanager.cpp:644-667) for a pet bag
    /// item and Unk_Inventory::FUN_140a63000 (inventory.cpp:1333-1352) for a bag item, past their guide limit test. The item
    /// must be a consumable (FUN_14053d270) whose skill has a level 1 row (none: nothing); the request is that skill at level 1
    /// (no MyPC::FUN_141526c80 swap) with m_b38 from the row, itemUse (m_b3a, the record's m_bStorageItem) set and the item uid.
    /// <paramref name="req"/> brings the cast id, tick and aim.
    /// </summary>
    public static Result ConsumableRequest(SlotWorld w, CastWorld c, CastRequest req, Ms2.Ui.Items.ItemData data, long itemUid)
    {
        if (data == null || !data.IsConsumable) return new(null, 0, null);
        uint skillId = (uint)data.SkillId;
        var row = w.Tables.Skills.GetSkillLevelData(skillId, 1);
        if (row == null) return new(null, 0, null);
        req.SkillId = w.WeaponSkill(skillId);   // @gms 0x140463cb0; m_b38 stays the item skill's
        req.Level = 1;
        req.HasSequence = row.HasSequenceName;
        req.Flag = true;
        req.ItemUid = itemUid;
        return CreateRecord(w, c, req);
    }

    /// <summary>
    /// MyPC::FUN_141525480 @0x141525480 (mypc.cpp:2379-2388), the own cast of a skill by id: the skill's level
    /// (MyPC::GetSkillLevel, mypc.cpp:2727-2733: the book's level, else 1), MyPC::FUN_141526c80's swap (<see cref="ChangeSkill"/>,
    /// the id and level by reference), then CreateSkillRecord of a request of the swapped skill and level with remap (m_b38)
    /// = <paramref name="remap"/>. It never goes through CSkillSystem::FUN_141764e30, so there is no learnt test, no key item and
    /// no useDefaultSkill fallback; with remap false a level that has a sequence name is refused (FUN_141769b70's first test,
    /// skillslot.cpp:3011-3012). Callers: the emotion and action windows (uicoupleactiondialog.cpp:418,
    /// uidynamicactiondialog.cpp:456) and the messenger's emotion command (uimessenger.cpp:2015) with remap 0; a learnt job
    /// skill of FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:327-331) with its level's HasSequenceName, true without
    /// a level row. <paramref name="req"/> brings the cast id, tick and aim; its skill, level and m_b38 are set here.
    /// </summary>
    public static Result OwnUse(SlotWorld w, CastWorld c, CastRequest req, uint skillId, bool remap)
    {
        ushort level = w.Jobs?.SkillLevel(skillId) ?? 1;
        ChangeSkill(w, ref skillId, ref level);
        req.SkillId = w.WeaponSkill(skillId);   // @gms 0x140463cb0
        req.Level = level;
        req.HasSequence = remap;
        return CreateRecord(w, c, req);
    }

    /// <summary>CreateSkillRecord's level (skillslot.cpp:2146-2163): the request's level row; with m_b38 the output skill
    /// (FUN_141764be0) and then the jump skill (GetCastSkillId), each at the highest level up to the row's (FUN_14176b7c0);
    /// null where the client returns no record before its check.</summary>
    static SkillLevelData ResolveLevel(SlotWorld w, CastWorld c, uint skillId, ushort level, bool hasSequence)
    {
        var lv = w.Tables.Skills.GetSkillLevelData(skillId, level);
        if (lv == null || !hasSequence) return lv;
        uint bas = w.OutputSkill(lv.Skill.Id);
        if (bas != lv.Skill.Id && (lv = HighestLevel(w, bas, lv.Level)) == null) return null;
        uint jump = CastSkillId(c, lv.Skill);
        if (jump != lv.Skill.Id && (lv = HighestLevel(w, jump, lv.Level)) == null) return null;
        return lv;
    }

    /// <summary>
    /// CSkillSystem::CreateSkillRecord @0x141765570: the request's level row; a sequence request goes to the active cast's
    /// output skill and the jump skill (GetCastSkillId) at the highest level up to the request's (FUN_14176b7c0); then
    /// FUN_141769b70 (a reason: the client's FUN_141769440 notice, null), else the record (Init) and the aim when b39 is clear.
    /// </summary>
    public static Result CreateRecord(SlotWorld w, CastWorld c, CastRequest req)
    {
        var o = SettleRecord(w, c, req);
        return o.Level == null ? new(null, o.Why, null) : new(Build(c, req, o.Level), 0, null);
    }

    /// <summary><see cref="CreateRecord"/>'s level and check without the record; the request takes the level's skill. 0 B.</summary>
    public static Outcome SettleRecord(SlotWorld w, CastWorld c, CastRequest req)
    {
        var level = ResolveLevel(w, c, req.SkillId, req.Level, req.HasSequence);
        if (level == null) return new(null, 0, null);
        int why = Check(w, c, level, req);
        if (why != 0) return new(null, why, null);
        req.SkillId = level.Skill.Id;
        req.Level = level.Level;
        return new(level, 0, null, 0, req.ItemUid);
    }

    static CastRecord Build(CastWorld c, CastRequest req, SkillLevelData level)
    {
        var rec = new CastRecord
        {
            Skill = level.Skill, Level = level, Tick = req.Tick, SendTick = req.Tick, CastId = req.CastId, Motion = req.Motion,
            Position = req.Position, Direction = req.Direction, Rotation = new Vector3(0, 0, req.RotZ),
            Flag = req.Flag, HasSequence = req.HasSequence, Key = req.Key, ItemUid = req.ItemUid,
        };
        if (!req.NoAim) c.Aim(rec);
        return rec;
    }

    /// <summary>
    /// StateSkill::FUN_1417ef4a0 (stateskill.cpp:3150-3163): before the state made an auto change record (m_b11e clear), a
    /// running skill with an autoChange does not chain into the skill and level its own change gives (<see cref="ChangeSkill"/>
    /// of the running skill and level), so that change goes only by the auto change itself. 0 B.
    /// </summary>
    public static bool AutoChangeVetoes(SlotWorld w, CastRecord running, CastRecord next, in SkillFollow.Window win)
    {
        if (win.AutoChanged || running.Level.Change.AutoChange == 0) return false;
        uint id = running.Skill.Id;
        ushort level = running.Level.Level;
        ChangeSkill(w, ref id, ref level);
        return id == next.Skill.Id && level == next.Level.Level;
    }

    /// <summary>
    /// The record CSceneStateGame::OnSkillUse @0x141717b40 (scenestategame.cpp:3322-3339) and OnSkillSync @0x141718150
    /// (:3384-3391) make of a server cast for FUN_141673b40: a request of the packet's skill and level (the ctor's server tick
    /// <paramref name="tick"/>, m_b38 set, no key, no item, b3a clear) with the packet's cast id, motion, position, direction
    /// and rotation z, through CSkillRecord::Init (skillrecord.cpp:175-195: null when the skill or its level is missing, which
    /// returns before the record is offered); then the packet's speed in +0x74 (<see cref="CastRecord.TargetDistance"/>, the
    /// field the auto target's distance also takes).
    /// </summary>
    public static CastRecord FromServer(SkillData skill, short level, long castUid, byte motion, Vector3 position, Vector3 direction,
        float rotZ, float speed, int tick)
    {
        var lv = skill?.GetLevelData(level);
        if (lv == null) return null;
        return new CastRecord
        {
            Skill = skill, Level = lv, Tick = tick, SendTick = tick, CastId = castUid, Motion = motion,
            Position = position, Direction = direction, Rotation = new Vector3(0, 0, rotZ), HasSequence = true,
            TargetDistance = speed,
        };
    }

    /// <summary>
    /// StateSkill::FUN_1417ee120 @0x1417ee120 (stateskill.cpp:2965-2980) at the end of a record that is not in its last motion
    /// (FUN_141759e40 false: m_nMotion + m_nAttack, which FUN_141759fc0 sets to 1, is below the motion count) for the local
    /// owner (FUN_1417b8340): a request of the record's skill and level (the ctor's server tick <paramref name="tick"/>, no key,
    /// no item, b3a clear) with the record's cast id, its motion + 1, the owner's position now <paramref name="position"/>, the
    /// record's direction and rotation z, through CSkillRecord::Init (no CreateSkillRecord: no checks, no output skill, no aim),
    /// m_bAD from the level's HasSequenceName. Null in the last motion (or past it).
    /// The record's attach (m_nB0 / m_strB8, a hold attack) is copied when set (:2980-2982).
    /// The request ctor's GenerateUniqueId call is not made: its id is replaced by the record's cast id.
    /// </summary>
    public static CastRecord NextMotion(CastRecord r, Vector3 position, int tick)
    {
        if (r?.Level == null || r.Motion + 1 >= r.Level.Motions.Count) return null;
        return new CastRecord
        {
            Skill = r.Skill, Level = r.Level, Tick = tick, SendTick = tick, CastId = r.CastId, Motion = (byte)(r.Motion + 1),
            Position = position, Direction = r.Direction, Rotation = new Vector3(0, 0, r.Rotation.Z),
            HasSequence = r.Level.HasSequenceName, AttachId = r.AttachId, AttachNode = r.AttachNode,
        };
    }

    /// <summary>
    /// PCBase::vfunc_100 @0x141672910 (pcbase.cpp:2561-2603) on a record cast later than its press (StateSkill's m_spNext at
    /// the end step, stateskill.cpp:2939, and at the chain, :3170): m_k50, the Skill packet's position (FUN_1417ebc00), is the
    /// owner's position now (vfunc_18, :2602); m_k5c and m_k68 are aimed again (vfunc_105, :2593) as the press aims them.
    /// In the skill state (:2575-2591), a continue skill (kinds continue, +0x34) cast again under the running record
    /// <paramref name="running"/> of the same skill keeps that record's direction and rotation instead, with stateAttr
    /// moveType (+0x88) 0, or 2 with feature 0xca (<paramref name="feature0xca"/>); the position is still the owner's now.
    /// The auto target (vfunc_101, :2598-2599) is <see cref="AutoTarget"/>, which the caller runs after this.
    /// This form is the aim with no move key held: the facing <paramref name="rotZ"/> (degrees).
    /// </summary>
    public static void Aim(CastRecord r, Vector3 position, float rotZ, CastRecord running, bool feature0xca) =>
        Aim(r, position, rotZ, Vector3.Zero, running, feature0xca);

    /// <summary>
    /// <see cref="Aim(CastRecord, Vector3, float, CastRecord, bool)"/> with the move input. PCBase::vfunc_105 (@0x141673a10,
    /// pcbase.cpp:2812-2825) aims from Unk_PCMove::FUN_141683900 (:2569; unit_141682f80.cpp:426-436), the move keys held at
    /// the moment of the cast: <paramref name="moveDir"/> is their world direction (CalcMoveDirection, pcbase.cpp:2828-2839,
    /// MS2 axes, unit length), zero with no key held. With a key held the rotation is (0, 0, its yaw) (FUN_14166dad0,
    /// pcbase.cpp:1487-1497, in [0, 360)), not the body's facing <paramref name="rotZ"/>, which counts only with no key held
    /// (vfunc_20 with x and y cleared). So a key pressed on the frame of the cast aims the cast that way while the body
    /// still faces the old way (the skill state's enter then turns the body to it, Player.PlaySkillSequence).
    /// STILL-OPEN: with no key held the client's m_k5c is CalcMoveDirection's ZERO; the port keeps the facing's forward
    /// there (the server reads the Skill packet's direction, and no retail capture shows a zero one).
    /// Last, AdditionalCliList::TryGetFixedZRotation (:2823; additionalcli_2.cpp:686-691) overwrites the rotation's z with the
    /// owner's buff list's fixed z rotation <paramref name="fixedZRotation"/> (<see cref="AdditionalBuffList.FixedZRotation"/>)
    /// when it is not 0; the direction (the move keys' CalcMoveDirection) stays.
    /// The same rotation fixes the body's own turns (PCBase::vfunc_21, pcbase.cpp:930-936) and the ridee's (ridee.cpp:575-584,
    /// the rider's list) in the player's facing setter, so the facing <paramref name="rotZ"/> the caller reads is already fixed.
    /// </summary>
    public static void Aim(CastRecord r, Vector3 position, float rotZ, Vector3 moveDir, CastRecord running, bool feature0xca,
        float fixedZRotation = 0f)
    {
        r.Position = position;
        var d = r.Skill;
        bool keep = d.MoveType == 0 || (feature0xca && d.MoveType == 2);
        if (keep && running != null && running.Skill.Id == d.Id && d.Continue)
        {
            r.Direction = running.Direction;
            r.Rotation = running.Rotation;
            return;
        }
        rotZ = AimRotZ(rotZ, moveDir);
        float rad = rotZ * (MathF.PI / 180f);
        r.Direction = new Vector3(MathF.Sin(rad), -MathF.Cos(rad), 0);
        if (fixedZRotation != 0f) rotZ = fixedZRotation;
        r.Rotation = new Vector3(0, 0, rotZ);
    }

    /// <summary>The rotation z <see cref="Aim(CastRecord, Vector3, float, Vector3, CastRecord, bool)"/> gives: the yaw of the held
    /// move direction <paramref name="moveDir"/> (FUN_14166dad0, pcbase.cpp:1487-1497: forward (sin z, -cos z), in [0, 360)),
    /// else the facing <paramref name="rotZ"/>.</summary>
    public static float AimRotZ(float rotZ, Vector3 moveDir)
    {
        if (moveDir.X == 0 && moveDir.Y == 0) return rotZ;
        rotZ = MathF.Atan2(moveDir.X, -moveDir.Y) * (180f / MathF.PI);
        if (rotZ < 0f) rotZ += 360f;
        if (rotZ >= 360f) rotZ -= 360f;
        return rotZ;
    }

    static readonly Func<int> NoRand = () => 0;

    /// <summary>
    /// PCBase::vfunc_101 @0x141672de0 (pcbase.cpp:2609-2690), which vfunc_100 runs for a skill with autoTargeting (+0x74)
    /// outside the camera modes 9 and 10 (:2598, the port has neither): with the record's current attack
    /// (<see cref="SkillAttackFire.AttackAt"/> at its motion and attack index) a cylinder of radius autoTargetingMaxDistance
    /// (+0x164; about 0: the attack range's distance, endWidth for a hole cylinder, SkillLevelData::GetAttackRangeValue) and
    /// height 150 (autoTargetingMaxHeight +0x168 when set, the owner's z lowered by half of it) picks the objects of the
    /// range's applyTarget kind (no npc ranks, no caster, sort 3) around the owner position plus the range offset turned
    /// with the owner's facing <paramref name="ownerRotZ"/> (not for attackMethodType 1), turned by the facing plus
    /// rangeZRotateDegree (<see cref="SkillHit.AreaPose"/>; DetectWithEulerRotation poses the cylinder at that centre).
    /// Of the hits inside autoTargetingMaxDegree (+0x160) around the record's rotation, autoTargetingType (+0x78) picks
    /// (FUN_141679800 / FUN_141679ad0, :3747 / :3808): 0 the most ahead, 3 the least ahead, 1 the nearest, 2 the farthest; a
    /// dead object (PCBase::IsDead, pcbase.cpp:1256, on any PCBase the cast finds: a PC, an npc corpse, a pet;
    /// <see cref="HitCandidate.Dead"/>) is kept apart (:3762-3802, :3822-3862) and picked only when no living hit is left.
    /// The record's rotation turns to the pick: (0, 0, z) with z the yaw of the
    /// direction to it (forward (sin z, -cos z)), cut to a whole degree in [0, 360) (FUN_140291bc0, NormalizeDegrees casts to
    /// int). With autoTargetUseMove (+0x16c) the target distance (+0x74) is the distance to it, less 100 above 100.
    /// Returns whether a target was picked; <paramref name="yaw"/> is then the new facing, which the caller sets with n = 1
    /// (SetTargetYaw, :2681: the press, stateskill.cpp:881) and not with n = 0 (the later casts, :2939 / :3170).
    /// GameObject::vfunc_30 (the nearest anchor box centre) is the object's position here: the port has no anchor boxes.
    /// 0 B per call: <paramref name="queried"/> and <paramref name="hits"/> are the caller's.
    /// </summary>
    public static bool AutoTarget(CastRecord r, Vector3 ownerPos, float ownerRotZ, ReadOnlySpan<HitCandidate> objects,
        List<HitCandidate> queried, List<int> hits, bool pkMode, out float yaw)
    {
        yaw = 0;
        var d = r?.Skill;
        if (d == null || d.AutoTargeting == 0) return false;
        var a = SkillAttackFire.AttackAt(r, r.AttackIndex);
        if (a == null) return false;
        var at = r.Level?.AutoTarget ?? d.AutoTarget;   // the level's block (a GMS2 row's per level)
        float radius = at.MaxDistance;
        if (MathF.Abs(radius) < 1e-06f) radius = a.Range.Shape == 4 ? a.Range.EndWidth : a.Range.Distance;
        var pos = ownerPos;
        float height = 150f;
        if (MathF.Abs(at.MaxHeight) >= 1e-06f)
        {
            height = at.MaxHeight;
            pos.Z -= height * 0.5f;
        }
        SkillHit.AreaPose(a, pos, new Vector3(0, 0, ownerRotZ), out var center, out var rot);
        var shape = new SkillHitShape { Shape = 2, CylinderCenter = center, Radius = radius, Height = height };
        SkillHit.Query(objects, a.Range.ApplyTarget, 0, queried, pkMode);
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(queried);
        SkillHit.Detect(shape, center, rot, 3, false, false, span, NoRand, hits);
        if (hits.Count == 0) return false;
        uint mode = d.AutoTargetingType;
        if (mode > 3) return false;
        SkillHit.Axes(r.Rotation.Z, out var aim, out _);   // GameObject::RotationToDirection
        float cone = MathF.Cos(at.MaxDegree / 2f * 3.1415927f / 180f);
        bool byDot = mode == 0 || mode == 3;
        int best = -1, bestDead = -1;
        float fBest = -1f, fBestDead = -1f;
        for (int i = 0; i < hits.Count; i++)
        {
            int k = IndexOf(span, hits[i]);
            if (k < 0) continue;
            ref readonly var o = ref span[k];
            var to = o.Position - ownerPos;
            to.Z = 0;
            float len = to.Length();
            to = len > 1e-06f ? to / len : Vector3.Zero;
            float dot = Vector3.Dot(aim, to);
            if (dot < cone) continue;
            float v = byDot ? dot : Vector3.Distance(o.Position, ownerPos);
            bool dead = o.Dead;
            ref float f = ref dead ? ref fBestDead : ref fBest;
            // 0 and 2 keep the largest, 3 and 1 the smallest (the first, or while the best is still about -1)
            bool pick = mode == 0 || mode == 2 ? f < v : f > v || MathF.Abs(f + 1f) < 1e-06f;
            if (!pick) continue;
            f = v;
            if (dead) bestDead = k; else best = k;
        }
        if (best < 0) best = bestDead;
        if (best < 0) return false;
        var target = span[best].Position;
        var t = target - ownerPos;
        t.Z = 0;
        float tl = t.Length();
        t = tl > 1e-06f ? t / tl : Vector3.Zero;
        // the matrix (right, front, Z) of look = -t: right = (-t.y, t.x), front = (t.x, t.y); ToEulerAnglesXYZ z = atan2(m01, m00)
        float z = MathF.Atan2(t.X, -t.Y) * 180f / 3.1415927f;
        int deg = (int)z % 360;
        if (deg < 0) deg += 360;
        yaw = deg;
        r.Rotation = new Vector3(0, 0, deg);
        if (at.UseMove != 0)
        {
            float dist = Vector3.Distance(target, ownerPos);
            r.TargetDistance = dist > 100f ? dist - 100f : dist;
        }
        return true;
    }

    static int IndexOf(ReadOnlySpan<HitCandidate> objects, int id)
    {
        for (int i = 0; i < objects.Length; i++)
            if (objects[i].Id == id) return i;
        return -1;
    }

    /// <summary>FUN_14176b7c0 (skillslot.cpp:3343): the skill's highest level row at or below <paramref name="level"/>.</summary>
    internal static SkillLevelData HighestLevel(SlotWorld w, uint id, ushort level)
    {
        var s = w.Tables.GetSkillData(id);
        if (s == null) return null;
        for (int n = level; n > 0; n--)
            if (s.GetLevelData(n) is { } l) return l;
        return null;
    }

    /// <summary>
    /// The recovery loop of CSkillSystem::FUN_141769b70 (skillslot.cpp:3052-3081): over the level's own additional effects in
    /// order, the first one that recovers a pool whose max is not above its current value gives 8 (hp), 9 (sp) or 10 (ep). Each
    /// effect is checked for one pool only: hp when it has an hp value or rate, else sp, else ep. Null = no refusal.
    /// </summary>
    public static int? RecoveryFull(SlotWorld w, SkillLevelData level)
    {
        foreach (var (id, lvl) in level.Additional)
        {
            if (w.AdditionalLevel(id, lvl) is not { } e) continue;
            if (e.RecoversHp) { if (w.MaxHp <= w.Hp) return 8; }
            else if (e.RecoversSp) { if (w.MaxSp <= w.Sp) return 9; }
            else if (e.RecoversEp) { if (w.MaxEp <= w.Ep) return 10; }
        }
        return null;
    }

    /// <summary>GetCastSkillId (skillslot.cpp:2041): the skill's jump skill while jumping up or falling, else the skill.</summary>
    public static uint CastSkillId(CastWorld c, SkillData d) => (c.Jumping && c.Rising) || c.Falling ? d.Jump : d.Id;

    /// <summary>
    /// CSkillSystem::FUN_141769b70 @0x141769b70 (skillslot.cpp:3009), the cast reason (0 = castable):
    /// - 1 when the request's b38 is not the level's sequence flag;
    /// - a sequence skill: 1 while falling and not jumping up (jumping at all with FlyCast), unless the action is 0x1e / 0x1d /
    ///   0x20; any other skill: 1 within CastReuse of the last cast (with CastRepeat, only for the same skill);
    /// - main type 5 with cube state 4: 0x12;
    /// - an item kind: 1 when the key's item is gone, then <see cref="RecoveryFull"/> (8 / 9 / 10);
    /// - a GMS2 row (CSkillSystem::CheckUse @gms 0x140c3eaa0, skillsystem_gms2.cpp:277): the held item's own skill (kinds subType 4)
    ///   and the cooldown (<see cref="CastGate.Gms2Cooldown"/>) are tested before the item and every condition;
    /// - then FUN_14176a380 (<see cref="CastGate.Why"/> with <see cref="CastWorld.CastAllowed"/> and the request's item).
    /// </summary>
    public static int Check(SlotWorld w, CastWorld c, SkillLevelData level, CastRequest req)
    {
        var d = level.Skill;
        if (req.HasSequence != level.HasSequenceName) return 1;
        if (level.HasSequenceName)
        {
            bool flag = c.Jumping && c.Rising;
            if (c.FlyCast != 0) flag = c.Jumping;
            if (!flag && c.Falling && d.ActionKind is not (0x1e or 0x1d or 0x20)) return 1;
        }
        else
        {
            double limit = c.LastCastTime + c.CastReuse;
            if (limit >= c.GameTime)
            {
                if (c.CastRepeat == 0) return 1;
                if (c.LastCastSkill == d.Id) return 1;
            }
        }
        if (d.IsGms2Row)
        {
            if (d.Gms2SubType == 4 && w.HeldItemSkill != (int)d.Id) return 0x21;
            if (d.Gms2SubType == 5 && w.CubeState(4)) return 0x12;
            if (CastGate.Gms2Cooldown(w, level, c.CastAllowed) is var cooling && cooling != 0) return cooling;
        }
        else if (d.MainType == 5 && w.CubeState(4)) return 0x12;
        if (d.IsItemKind)
        {
            if (req.Key != 0 && !c.KeyItemPresent(req.Key)) return 1;
            if (RecoveryFull(w, level) is int full) return full;
        }
        return CastGate.Why(w, level, c.CastAllowed, req.ItemUid, c.ShowError);
    }

    /// <summary>
    /// The skill system's flags for a request from the own pc's input. StateSkill::vfunc_8 @0x1417e6990 (stateskill.cpp:638-639,
    /// :690-691) runs its key step (FUN_1417eeb10: the presses, the held keys and the auto change) with SetShowError(0) and
    /// SetCastAllowed(1), and so does the end step's poll (FUN_1417ee120, :2905-2928): in the skill state a refused cast shows
    /// no notice and a cooling skill gives a record, which MyPC::vfunc_102 queues (mypc.cpp:1152-1166). Any other state's
    /// input step (State::vfunc_8, state.cpp:633-638) and the bag's item use keep the ctor's values: the notice shows and a
    /// cooling skill is refused with 0x23.
    /// </summary>
    public static void InputStep(CastWorld c, bool skillState)
    {
        c.ShowError = !skillState;
        c.CastAllowed = skillState;
    }

    /// <summary>FUN_141769440's call in CreateSkillRecord (skillslot.cpp:2166-2169): the refusal's notice shows only with
    /// m_nShowError set, and only for a reason <see cref="CastNotice.Of"/> lists.</summary>
    public static bool ShowsRefusal(CastWorld c, int why) => c.ShowError && CastNotice.Of(why).Shows;

    /// <summary>What a refused <see cref="Request"/> shows: the pre-gate notice FUN_141764e30 gives (not learnt, key item above the
    /// level: shown whatever m_nShowError says, skillslot.cpp:2086-2106), else the reason's notice (<see cref="ShowsRefusal"/>);
    /// <see cref="CastNotice.Notice.Shows"/> false for nothing.</summary>
    public static CastNotice.Notice NoticeOf(CastWorld c, Result res)
    {
        if (res.Record != null) return default;
        if (res.Notice != null) return CastNotice.OfKey(res.Notice);
        return ShowsRefusal(c, res.Why) ? CastNotice.Of(res.Why) : default;
    }

    /// <summary>The notice of the asked skill when its default skill was tried instead: CreateSkillRecord shows the refusal
    /// (skillslot.cpp:2166-2169; CSkillSystem::CheckUse in place on GMS2) before FUN_141764e30 asks for the default skill, whose own
    /// refusal shows its notice after it.</summary>
    public static CastNotice.Notice FirstNoticeOf(CastWorld c, Result res) => ShowsRefusal(c, res.First) ? CastNotice.Of(res.First) : default;

    /// <summary>
    /// MyPC::vfunc_102 @0x141521fc0 (mypc.cpp:1152-1166), the first check of an own cast after FUN_141525580: the seconds left
    /// on the skill (FUN_141765fe0 with combo windows counted) refuse it unless the charges allow a use now
    /// (CanUseRechargeSkill); in the skill state (0x10) the press is queued behind the running cast instead
    /// (StateSkill::SetChargeRecord), else it is dropped. Either way nothing is sent.
    /// </summary>
    public static CoolGate CooldownGate(SkillCooltimes c, CastRecord r, bool inSkillState, uint now)
    {
        float cool = c.Remain(r.Skill.Id, false, now);
        bool anyTime = c.CanUseRechargeSkill(r.Skill, now);
        if (anyTime || !(cool > 0.0f)) return CoolGate.Cast;
        return inSkillState ? CoolGate.Queued : CoolGate.Refused;
    }

    /// <summary>
    /// StateSkill::FUN_1417f11d0 @0x1417f11d0 (stateskill.cpp:1578), run by the skill state's update (vfunc_3, :623): the
    /// press queued behind the running skill (SetChargeRecord, mypc.cpp:1162) goes when its charge use is ready
    /// (CanUseRechargeSkill) or its cooldown has come to 0 (IsNearlyEqual).
    /// </summary>
    public static bool QueuedReady(SkillCooltimes c, CastRecord queued, uint now) =>
        c.CanUseRechargeSkill(queued.Skill, now) || SkillCooltimes.NearlyZero(c.Remain(queued.Skill.Id, false, now));

    /// <summary>MyPC::vfunc_102 (mypc.cpp:1206-1207), after StateSkill::FUN_1417ea570 for every record that gets there (emotions
    /// too): NotifySystem::Post (unit_140da50e0_observermanagers.cpp:197) hands NotifyUseSKill(id, level) to its one handler,
    /// CGuideManager::OnUseSkill @0x14138ebd0 (guideentity_1b.cpp:1064), the guide's UseSkill trigger (the level is unused).</summary>
    public static void NotifyUse(Ms2.Ui.Guide.GuideManager guide, uint skillId) => guide?.OnUseSkill((int)skillId);

    /// <summary>CSkillSystem::FUN_141766cc0 (skillslot.cpp:2343), after a cast: a skill without a sequence records the game time
    /// (as a float) and its id for the cast reuse check.</summary>
    public static void Casted(CastWorld c, CastRecord r)
    {
        if (r.Level.HasSequenceName) return;
        c.LastCastTime = (float)c.GameTime;
        c.LastCastSkill = r.Skill.Id;
    }

    /// <summary>
    /// StateSkill::FUN_1417ea570 @0x1417ea570 (stateskill.cpp:1807-1816), the own cast's send: a skill whose action kind names a
    /// player state (FUN_1407e9bd0, <see cref="SkillData.ActionKind"/>) and is no emotion goes through UseStateSkill
    /// (<see cref="UseState"/>, null when it sends nothing), any other the mode 0 send (<see cref="Send"/>). An emotion
    /// (IsEmotion) goes to FUN_1417eaa50 (:1809-1810, <see cref="EmotionCast"/>), which sends its own Emote packet, so it
    /// gets null here. The caller skips the whole call on water for a level with a sequence (<see cref="WaterHolds"/>).
    /// </summary>
    public static Ms2.Net.Wire.IOutPacket Use(CastRecord r, int serverTick, int elapsed, bool holdAttackFeature) =>
        r.Skill.IsEmotion ? null : r.Skill.ActionKind != 0 ? UseState(r, elapsed) : Send(r, serverTick, elapsed, holdAttackFeature);

    /// <summary>
    /// StateSkill::FUN_1417ea570's third branch (stateskill.cpp:1812-1815): a skill that is no emotion and names no player
    /// state, cast on water (PCBase::FUN_141675ed0, pcbase.cpp:4328-4345, the ridee's water test when riding) with a level that
    /// has a sequence, gets neither the mode 0 send nor a start: the call returns 0 with *pResult unset, so MyPC::vfunc_102
    /// (mypc.cpp:1205-1231) neither enters the skill state nor fires the first attack nor starts the cooldown. No notice.
    /// </summary>
    public static bool WaterHolds(CastRecord r, bool onWater) =>
        onWater && !r.Skill.IsEmotion && r.Skill.ActionKind == 0 && r.Level.HasSequenceName;

    /// <summary>StateSwimDash's id (stateswimdash.cpp:80, vfunc_1 :243), the swim dash skill's action kind (mainType 11).</summary>
    public const int SwimDashState = 0x1c;
    /// <summary>StateSwim's id (stateswim.cpp, vfunc_1).</summary>
    public const int SwimState = 0x1b;

    /// <summary>StateClimb's id (state.cpp, vfunc_1), the climb skill's action kind.</summary>
    public const int ClimbState = 0x1d;
    /// <summary>StateGlide's id, the glide skill's action kind.</summary>
    public const int GlideState = 0x1e;
    /// <summary>StateHold's id, the hold skill's action kind.</summary>
    public const int HoldState = 0x20;
    /// <summary>StateSummon's id (statesummon.cpp:946), the ride summon skill's action kind.</summary>
    public const int SummonState = 0x26;

    /// <summary>
    /// State::vfunc_7(1) of a state skill's state, which the server's mode 6 refusal (OnSkillUseFailed,
    /// scenestategame.cpp:3440-3447) calls when it names the current state: StateSwimDash, StateClimb and StateHold take
    /// StateMoveSkill::vfunc_7 @0x1417df280 (statemanager.cpp:690) and StateGlide its own @0x1417c9250 (stateglide.cpp:210),
    /// both vfunc_59(1), StateIdle; StateSummon (0x26) keeps State's empty one (state.cpp:628). The skill state (0x10,
    /// StateSkill::vfunc_7) is not one of these.
    /// </summary>
    public static bool RefusalEndsState(int state) => state is SwimDashState or ClimbState or GlideState or HoldState;

    /// <summary>
    /// MyPC::FUN_141527650 (mypc.cpp:1931-1972), UseStateSkill's gate (stateskill.cpp:2005-2008, *pResult set before it) on
    /// the own pc and its field. False is the refusal, which shows stringcommon 0x53 with
    /// "system_notice_error_warningNotThisPlace" and plays the system sound (:1962-1969, <see cref="CastNotice"/> 15) and sends
    /// nothing, while vfunc_102 still starts the cooldown (*pResult 1, mypc.cpp:1230):
    /// - 0x1d (climb): a cube wall ahead or a cube edge to climb down (PC::FUN_14165b500(1) / (2), :1936), and the field's
    ///   checkClimb not 0 (:1940-1943);
    /// - 0x1c (the swim dash): only from StateSwim (:1946-1948);
    /// - 0x1e (glide): the field's checkFly, or an account GM level of 0x32 and up (DAT_143ab2914, :1950-1956);
    /// - 0x20 (hold): a hold target in reach (PC::FindHoldTarget with range 0, the FindHoldTargetRange constant, :1958-1960;
    ///   pc.cpp:2553-2558).
    /// The GMS2 client asks first whether the climbing or the swimming is learnt (@gms 0x1312d0b, 0x1312d01; mypc.cpp:2488-2513)
    /// and refuses without a notice (<see cref="StateSkillLearnt"/>).
    /// </summary>
    public static bool StateSkillAllowed(int kind, StateSkillGate g) => kind switch
    {
        ClimbState => g.ClimbTarget() && g.FieldCheckClimb,
        SwimDashState => g.CurState == SwimState,
        GlideState => g.FieldCheckFly || g.GmLevel >= 0x32,
        HoldState => g.HoldTarget(),
        _ => true,
    };

    /// <summary>The learnt test of the GMS2 client's MyPC::FUN_141527650 (mypc.cpp:2488-2513): climbing needs the skill 20000011
    /// and the swim dash the skill 20000001, whichever skill was cast; a refusal has no notice. KMS rows always pass, and so does
    /// a player without a skill book yet. 0 B.</summary>
    public static bool StateSkillLearnt(int kind, JobSystem jobs)
    {
        uint id = kind == ClimbState ? ClimbSkill : kind == SwimDashState ? SwimSkill : 0;
        return id == 0 || jobs?.Job == null || !jobs.IsGms2Skill(id) || jobs.IsLearned(id);
    }

    const uint SwimSkill = 0x1312d01, ClimbSkill = 0x1312d0b;

    /// <summary>
    /// StateSkill::UseStateSkill @0x1417eb3a0 (stateskill.cpp:1999-2073)'s send, SendOp::StateSkill 0x21 mode 0: the record's
    /// cast id and its tick as recorded (no fresh tick, unlike the mode 0 cast), the action kind as the state, the client's
    /// elapsed time and the record's item uid. Null (no send) where the client ends without one: kind 0x26 (MyPC's class takes
    /// the UseRideeItem / pet summon branch, :2009-2021, routed by <see cref="RideItemUse.StateSkillItemKind"/> in the live
    /// session's cast send) and kind 0x1e without an item uid (the glide item lookup fails, :2024-2026). The GMS2 client's glide
    /// takes no item (@gms 0x140c7f820): it is sent with uid 0 too.
    /// MyPC::FUN_141527650(state) comes first (<see cref="StateSkillAllowed"/>, no send when it fails); the swim dash's
    /// StateSkillData entry (vfunc_59(0x1c)) and the glide's StateGlideData entry (vfunc_59(0x1e)) are the caller's
    /// (Player.StartSwimDash, Player.StartGlide), as are kind 0x1e's glide-off toggle (same skill and glide item while gliding:
    /// FUN_1417df370, no send, Player.GlideToggles) and an item uid that names no glide item (no send).
    /// The StateSkillData entry (vfunc_59, :2053-2059) of the kinds left: 0x26 takes none (the ride / pet branch), and the
    /// hold's 0x20 row (20000031, the one in the data) is granted by no job, so no slot casts it; StateHold takes its entry
    /// from the hold action's StateHoldData, and a bare StateSkillData leaves it at once (stateholddata.cpp:165-169).
    /// SkillActionKindSweepTests.EveryStateSkillKindIsEnteredOrNeverGranted holds the list on both data sets.
    /// </summary>
    public static StateSkillRequest UseState(CastRecord r, int elapsed) => r.Skill.ActionKind switch
    {
        0x26 => null,
        0x1e when r.ItemUid == 0 && !r.Skill.IsGms2Row => null,
        _ => new(r.CastId, r.Tick, (int)r.Skill.Id, (short)r.Level.Level, r.Skill.ActionKind, elapsed, r.ItemUid),
    };

    /// <summary>The mode 0 send of a record (StateSkill::FUN_1417ebc00, stateskill.cpp:2079): a fresh tick, the elapsed time,
    /// and the record's attach (m_nB0 / m_strB8, feature 174's hold attack; <see cref="CastRecord.AttachId"/>).</summary>
    public static SkillCastRequest Send(CastRecord r, int serverTick, int elapsed, bool holdAttackFeature)
    {
        r.Tick = serverTick;
        r.SendTick = serverTick;
        return new SkillCastRequest(r.CastId, serverTick, (int)r.Skill.Id, (short)r.Level.Level, r.Motion, r.Position, r.Direction,
            r.Rotation, r.TargetDistance, elapsed, r.Flag, r.ItemUid, (long)r.CooldownKey, holdAttackFeature, r.AttachId, r.AttachNode ?? "");
    }

    /// <summary>CSkillRecord::SendSkill @0x14175a430 (skillrecord.cpp:441): a continue round's mode 3, the send tick taken
    /// (m_nSendTick), the send count up (m_nSendCount++) and the point groups emptied (m_targets.RemoveAll, :450): each round of
    /// a held skill hits the targets an earlier round's pointGroupID already hit.</summary>
    public static SkillRoundRequest SendSkill(CastRecord r, int serverTick)
    {
        r.SendTick = serverTick;
        r.SendCount++;
        r.RemoveAllTargets();
        return new SkillRoundRequest(r.CastId, serverTick);
    }

    /// <summary>
    /// StateSkill::SendChargeState @0x1417ec2f0 (stateskill.cpp:1271), from the skill state's update (vfunc_8 :724): the mode 2
    /// sync when the record's rotation, the owner's move vector (m_pos98, FUN_14123c360: the move input, x +1 left, y +1
    /// forward), the charging or the loop flag differs from the last one sent (<see cref="ChargeSync"/>, which takes the new
    /// values); null otherwise.
    /// </summary>
    public static SkillSyncRequest SyncIfChanged(ChargeSync sent, CastRecord r, Vector3 ownerMove, bool charging, bool loop)
    {
        if (!sent.Take(r.Rotation, ownerMove, charging, loop)) return null;
        return new SkillSyncRequest(r.CastId, (int)r.Skill.Id, (short)r.Level.Level, r.Motion, r.Position, r.Direction, r.Rotation,
            ownerMove, charging, loop, r.TargetDistance);
    }
}

/// <summary>The outcome of <see cref="SkillCast.CooldownGate"/>: cast, queued in the skill state (vfunc_102 returns true), refused.</summary>
public enum CoolGate { Cast, Queued, Refused }

/// <summary>StateSkill's last sent sync: m_ptSentRot, m_ptSentPos (the owner's move vector, despite the name), m_bSentCharging,
/// m_bSentLoop.</summary>
public sealed class ChargeSync
{
    Vector3 rot, pos;
    bool charging, loop;

    /// <summary>
    /// The state's enter (StateSkill::vfunc_2, stateskill.cpp:484-487): the owner's rotation, a zero move and both flags
    /// off, so the first update sends only when the owner moves or a flag or the rotation changed.
    /// </summary>
    public void Reset(Vector3 ownerRotation) { rot = ownerRotation; pos = Vector3.Zero; charging = false; loop = false; }

    /// <summary>A continue round's loopend (stateskill.cpp:899): m_bSentCharging off, so the next charging sync goes.</summary>
    public void ClearCharging() => charging = false;

    /// <summary>SendChargeState's test (:1275-1281): true when any value differs, and then the values are kept as sent.</summary>
    public bool Take(Vector3 recordRotation, Vector3 ownerMove, bool charging, bool loop)
    {
        if (rot == recordRotation && pos == ownerMove && this.charging == charging && this.loop == loop) return false;
        rot = recordRotation; pos = ownerMove; this.charging = charging; this.loop = loop;
        return true;
    }
}

/// <summary>
/// What <see cref="SkillCast.StateSkillAllowed"/> reads of the own pc and its field: the current state (MyPC::GetCurStateId),
/// the field data's checkClimb / checkFly (true / false with no field data: CFieldData's defaults, and the client skips the
/// climb's field test and the glide's field pass without one), the account's GM level, and the two world tests, run only for
/// their kind.
/// </summary>
public sealed class StateSkillGate
{
    public int CurState;
    public bool FieldCheckClimb = true, FieldCheckFly;
    public int GmLevel;
    /// <summary>PC::FUN_14165b500(1) or (2): a cube wall ahead, or a cube edge under the feet to climb down.</summary>
    public Func<bool> ClimbTarget = () => false;
    /// <summary>PC::FindHoldTarget found an actor to hold.</summary>
    public Func<bool> HoldTarget = () => false;
}
