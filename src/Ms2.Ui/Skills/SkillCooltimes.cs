using System;
using System.Collections.Generic;
using Ms2.Formats.Model;

namespace Ms2.Ui.Skills;

/// <summary>
/// One cooldown of CSkillSystem's table (Unk_SkillCooltime, skillsystem.h:25; skillslot.cpp:1700-1770): start and end are server
/// ticks in milliseconds, the state is 1 once the end was announced.
/// </summary>
public sealed class SkillCooltime
{
    public ulong Key;
    /// <summary>m_fCombo: the combo window (FUN_1417664e0 only).</summary>
    public float Combo;
    /// <summary>m_bCombo: set by FUN_1417664e0's combo flag (a cooldown started without the reduce and without the Started event).</summary>
    public bool IsCombo;
    public uint Start, End;
    public int State;

    /// <summary>The ctor @0x141764100 / Set @0x141764230: the end is the start plus FUN_14028d260 (seconds * 1000, truncated).</summary>
    public void Set(uint start, float seconds) { Start = start; End = (uint)(int)(long)(seconds * 1000.0f) + Start; }
    /// <summary>IsOver @0x1417642c0.</summary>
    public bool IsOver(uint now) => now >= End;
    /// <summary>GetRemain @0x1417641a0: 0 once over, else FUN_14028d280 of the ticks left.</summary>
    public float Remain(uint now) => IsOver(now) ? 0f : (End - now) * 0.001f;
    /// <summary>GetTotal @0x141764200.</summary>
    public float Total => (End - Start) * 0.001f;
}

/// <summary>
/// CSkillSystem's cooldowns (m_mapCooltime, keyed by SkillData::GetCooldownKey) and charge uses (m_mapUses, keyed by
/// SkillData::GetRechargeId), as the cooldown packets and the slot state read them (skillslot.cpp).
/// <see cref="Started"/> / <see cref="Ended"/> stand for UIStatusEventDispatcher FUN_141b0e260 / FUN_141b0e2f0 with the key.
/// The expiry's charge restore (FUN_1417687e0) and restart (FUN_141768a50) run in <see cref="Update"/>.
/// </summary>
public sealed class SkillCooltimes
{
    readonly Func<uint, SkillData> skills;
    readonly Dictionary<ulong, SkillCooltime> cooltimes = new();
    readonly Dictionary<uint, int> uses = new();
    readonly Dictionary<uint, uint> rechargeTicks = new();

    public event Action<ulong> Started, Ended;
    /// <summary>FUN_1419f37f0 (uimainplayerinfo.cpp:1527) with the flags the cooldown and charge paths queue (5: gray and recharge,
    /// skillslot.cpp:2734, scenestategame.cpp:7873): the quick slots refresh on the next flush.</summary>
    public event Action<int> SlotRefresh;
    /// <summary>The refresh flags those paths pass to FUN_1419f37f0: the gray state (1) and the recharge count (4).</summary>
    public const int RefreshFlags = Hud.MainPlayerInfoController.RefreshGray | Hud.MainPlayerInfoController.RefreshRecharge;

    public SkillCooltimes(Func<uint, SkillData> skills) { this.skills = skills; }

    /// <summary>
    /// The ReduceRate of the owner's buffs for a cooldown group: a CSEReduceSkillGroupCooltimeCtx of the group passed through
    /// AdditionalCliList::FUN_140972380 (skillslot.cpp:2280-2283): the HUD feeds the own buff list's
    /// <see cref="AdditionalBuffList.ReduceSkillGroupCooltime"/>; 0 until then.
    /// </summary>
    public Func<uint, float> GroupReduceRate = _ => 0f;
    /// <summary>The owner's current attack speed (stat 0xd of row 2) that StateSkill::GetMotionSpeedScale reads
    /// (<see cref="SkillCast.MotionSpeedScale"/>); the live session feeds the own player's. 100 (the speed as is) until then.</summary>
    public Func<long> AttackSpeed = () => 100;
    /// <summary>The current field's map type (<see cref="SkillCast.MotionSpeedScale"/>); the live session feeds it.</summary>
    public Func<int> MapType = () => 0;
    /// <summary>PC::FUN_1416628f0(0x3ea, id) (pc.cpp:2176, CEquipment::FUN_1411e13e0): the count of the skill stat option 0x3ea,
    /// the flat cooldown reduce; the HUD feeds the own buff list's <see cref="AdditionalBuffList.SkillInvokeOption"/>.</summary>
    public Func<uint, float> FlatReduce = _ => 0f;
    /// <summary>
    /// PC::FUN_1416628b0(0x3e9, id) (pc.cpp:2173, CEquipment::FUN_1411e1250): the cooldown reduce rate of the skill stat
    /// option 0x3e9; the HUD feeds the rate of the own buff list's <see cref="AdditionalBuffList.SkillInvokeOption"/>.
    /// </summary>
    public Func<uint, float> RateReduce = _ => 0f;
    /// <summary>
    /// DAT_143aea120 (skillslot.cpp:2350): CEquipment::GetAbilityRate(0x23) (equipment.cpp:731), the "skillCooldown" ability
    /// total over 1000, added to the rate before <see cref="RateReduce"/>. The client samples it at each cast use
    /// (CSkillSystem::FUN_141766cc0, skillslot.cpp:2343, from mypc.cpp:1208) and on equip and unequip (MyPC::vfunc_127 /
    /// vfunc_128, mypc.cpp:4892, :4905); the HUD sets it at the same points from the worn items and the own buffs.
    /// </summary>
    public float AbilityRate;

    /// <summary>The cooldown seconds of the own job system's level data for a skill (Unk_SsSkillBook::vfunc_1(id)->GetCooldown(),
    /// skillslot.cpp:2712-2716, :2731-2735); null when the skill has no level data there. The HUD feeds the quick slots' job system.</summary>
    public Func<uint, float?> LevelCooldown = _ => null;

    /// <summary>Feeds <see cref="LevelCooldown"/> from the own job system (read at each use, so a book that arrives later is
    /// used); a charge that runs out before the HUD has any window still restarts.</summary>
    public void UseJobSystem(Func<JobSystem> jobs) => LevelCooldown = id => jobs()?.LevelData(id)?.Cooldown;

    public int Count => cooltimes.Count;

    /// <summary>Seconds left on the skill's cooldown or its group's (FUN_141765fe0 with the combo kept, :1918); 0 when none.</summary>
    public float Remaining(uint skillId, uint now) => Remain(skillId, false, now);

    /// <summary>Whether the key's own cooldown still has time left (an unannounced end counts as over once its tick passed).</summary>
    public bool IsCooling(ulong key, uint now) => cooltimes.TryGetValue(key, out var c) && !c.IsOver(now);

    public SkillCooltime Get(ulong key) => cooltimes.TryGetValue(key, out var c) ? c : null;

    /// <summary>FUN_141765de0 @0x141765de0 (:1877): every cooldown's end cleared (no event), then every charge use dropped.
    /// The charge timers (m_mapRechargeTick) stay: the client writes them in FUN_141768d40 (:2772) only and clears them nowhere.</summary>
    public void ResetAll()
    {
        foreach (var c in cooltimes.Values) c.End = 0;
        uses.Clear();
    }

    /// <summary>FUN_141765e70 @0x141765e70 (:1888): the skill's cooldown ends now.</summary>
    public void ClearSkill(uint skillId)
    {
        if (skills(skillId) is { } s) ClearKey(s.CooldownKey);
    }

    /// <summary>FUN_141765f60 @0x141765f60 (:1905): the key's cooldown ends now, announced first.</summary>
    public void ClearKey(ulong key)
    {
        if (!cooltimes.TryGetValue(key, out var c)) return;
        Ended?.Invoke(c.Key);
        c.End = 0;
    }

    /// <summary>FUN_141766900 @0x141766900 (:2004): a new cooldown of the key to the end tick; nothing once the end has passed.</summary>
    public void SetEnd(ulong key, uint end, uint now)
    {
        if (now >= end) return;
        cooltimes[key] = new SkillCooltime { Key = key, End = end };
        Started?.Invoke(key);
    }

    /// <summary>FUN_1417669c0 @0x1417669c0 (:2019): a new cooldown of the skill's key from the start for the seconds.</summary>
    public void SetDuration(uint start, uint skillId, float seconds)
    {
        if (skills(skillId) is not { } s) return;
        var c = new SkillCooltime { Key = s.CooldownKey };
        c.Set(start, seconds);
        cooltimes[c.Key] = c;
        Started?.Invoke(c.Key);
    }

    /// <summary>
    /// FUN_1417664e0 @0x1417664e0 (skillslot.cpp:2266): the own cast's cooldown of the skill's key from the start tick. A skill
    /// with charges still cooling keeps its cooldown; else the key's cooldown is replaced. Without the combo flag the group
    /// reduce of the buffs and the cooldown-reduce stats come off; a cooldown that comes to 0 takes the combo window instead,
    /// and only a cooldown left is set (the Started event only without the combo flag).
    /// A skill with ignoreReduceCooldown (:2288) keeps the stats out; the group reduce still comes off.
    /// </summary>
    public void Start(uint start, uint skillId, float cool, float combo, bool comboFlag, uint now)
    {
        if (skills(skillId) is not { } s) return;
        if (s.RechargeMaxCount > 0 && Remain(skillId, false, now) > 0f) return;
        cooltimes.Remove(s.CooldownKey);
        float extra = 0f;
        if (!comboFlag)
        {
            float reduce = 0f;
            if (s.CooldownGroupId != 0) reduce = GroupReduceRate(s.CooldownGroupId);
            // GMS2 also takes special ability 0x23's flat values off here (gms2 skill.md, "cooldown"); its item option tables only
            // have rates (skillcooldown_rate_base), so there is none to take.
            float flat = 0f, rate = reduce;
            if (!s.IgnoreReduceCooldown)
            {
                flat += FlatReduce(skillId);
                rate += AbilityRate + RateReduce(skillId);
            }
            cool = (cool - flat) - cool * rate < 0f ? 0f : (cool - flat) - cool * rate;
        }
        if (NearlyZero(cool)) extra = combo;
        cool += extra;
        if (NearlyZero(cool)) return;
        var c = new SkillCooltime { Key = s.CooldownKey, Combo = extra, IsCombo = comboFlag };
        c.Set(start, cool);
        cooltimes[c.Key] = c;
        if (!comboFlag) Started?.Invoke(c.Key);
    }

    /// <summary>
    /// MyPC::FUN_141525ff0 @0x141525ff0 (mypc.cpp:2539), called after the cast's send (MyPC::vfunc_102, :1232) with the
    /// sequence <paramref name="seq"/> the record's motion plays (null: no motion, no actor or no such sequence, :2556-2562).
    /// - A cooldown the row does not show (condition useCoolDownShowUI 0) is scaled by StateSkill::GetMotionSpeedScale and
    ///   takes the combo flag.
    /// - Else the sequence's "combo" text key (FUN_141b6fee0: the sequence's length when it has no such key) over the speed is
    ///   the combo window. A combo row (an output skill, or comboSkill) cools the swap skill instead for the "combo" time
    ///   ("charging_combo" for a charging skill; loopstart to loopend times the motion's loopCount for a charging continue
    ///   skill), less the elapsed time, with the combo flag, and stops there when the swap skill is the cast's own; a continue
    ///   skill without a cooldown cools to its "loopend" key with the combo flag.
    /// - A cooldown of 0 takes the combo window; less the time the running skill state had already played; started from the
    ///   record's send tick (<see cref="Start"/>).
    /// - Returns at once for a record whose +0x8c is not 0 (:2541): that field is the record's motion index (CSkillRecord::
    ///   GetMotionData @0x141759830 reads it from +0x8c, :200; the compare is at 0x141526020), so only the first motion of a
    ///   skill starts a cooldown. The debug switch DAT_143ae0fbc (:2543, set by MyPC::FUN_141530910, never in play) is 0.
    /// - A charging continue skill whose charge was released (m_n98, <see cref="CastRecord.Charged"/>) returns before it cools
    ///   the swap skill (:2588), and does not take the "loopend" cooldown (:2611).
    /// </summary>
    public void StartCast(CastRecord r, KfAnimation seq, float elapsed, uint now)
    {
        if (r.Motion != 0) return;
        bool comboFlag = false;
        float cool = r.Level.Cooldown;
        float comboTime = 0f;
        var d = r.Skill;
        if (!NearlyZero(cool) && !d.Condition.UseCoolDownShowUI)
        {
            cool /= SkillCast.MotionSpeedScale(r, AttackSpeed(), MapType());
            comboFlag = true;
        }
        else if (seq != null && r.Motion < r.Level.Motions.Count)
        {
            var motion = r.Level.Motions[r.Motion];
            float speed = SkillCast.MotionSpeedScale(r, AttackSpeed(), MapType());
            comboTime = KeyTime(seq, "combo") / speed;
            var combo = r.Level.Combo;
            uint swapTo = combo.SwapSkill;
            if (swapTo != 0 || combo.ComboSkill)
            {
                float swapCool = KeyTime(seq, "combo") / speed;
                if (combo.ChargingSkill && !d.Continue)
                {
                    swapCool = KeyTime(seq, "charging_combo") / speed;
                }
                else if (combo.ChargingSkill && d.Continue)
                {
                    if (r.Charged) return;
                    float start = KeyTime(seq, "loopstart") / speed;
                    float end = KeyTime(seq, "loopend") / speed;
                    swapCool = end - start;
                    swapCool *= motion.LoopCount;
                }
                swapCool = swapCool - elapsed < 0f ? 0f : swapCool - elapsed;
                Start((uint)r.SendTick, swapTo, swapCool, 0f, true, now);
                if (swapTo == r.Level.Skill.Id) return;
            }
            else if (d.Continue && !r.Charged && NearlyZero(cool))
            {
                cool = KeyTime(seq, "loopend") / speed;
                comboFlag = true;
            }
        }
        if (NearlyZero(cool) && comboTime > 0f)
        {
            // GMS2 (@gms 0x140b4fc30, features 0xf8 and 0x10b on): only the combo mark. The cooldown stays 0, so Start keeps the
            // whole combo time and the time already played does not come off.
            if (!d.IsGms2Row) cool = comboTime;
            comboFlag = true;
        }
        cool = cool - elapsed < 0f ? 0f : cool - elapsed;
        Start((uint)r.SendTick, d.Id, cool, comboTime, comboFlag, now);
    }

    /// <summary>
    /// FUN_141b6fee0 @0x141b6fee0 (util.cpp:802) with a divisor of 1: the text key's time (NiSequenceData::GetKeyTimeAt, the
    /// first key of that name), else the sequence's length.
    /// </summary>
    public static float KeyTime(KfAnimation seq, string key)
    {
        if (seq == null) return -float.MaxValue;
        foreach (var (t, text) in seq.TextKeys)
            if (string.Equals(text, key, StringComparison.Ordinal)) return (float)t;
        return (float)seq.Duration;
    }

    /// <summary>
    /// FUN_141765fe0 @0x141765fe0 (:1918): the seconds left on the skill's key, else on any key of its cooldown group; a cooldown
    /// with a combo window does not count when <paramref name="ignoreCombo"/>.
    /// </summary>
    public float Remain(uint skillId, bool ignoreCombo, uint now) =>
        Find(skillId, ignoreCombo, now, out var c, out _) ? c.Remain(now) : 0f;

    /// <summary>FUN_141766230 @0x141766230 (:1956): the same search, with the cooldown's total and whether a group key gave it.</summary>
    public bool Remain(uint skillId, bool ignoreCombo, uint now, out float remain, out float total, out bool byGroup)
    {
        remain = total = 0; byGroup = false;
        if (!Find(skillId, ignoreCombo, now, out var c, out byGroup)) return false;
        remain = c.Remain(now); total = c.Total;
        return true;
    }

    bool Find(uint skillId, bool ignoreCombo, uint now, out SkillCooltime found, out bool byGroup)
    {
        found = null; byGroup = false;
        if (skills(skillId) is not { } s) return false;
        if (cooltimes.TryGetValue(s.CooldownKey, out var c) && !(ignoreCombo && 0f < c.Combo) && !NearlyZero(c.Remain(now)))
        {
            found = c;
            return true;
        }
        if (s.CooldownGroupId == 0) return false;
        foreach (var g in cooltimes.Values)
        {
            if (ignoreCombo && 0f < g.Combo) continue;
            if ((g.Key >> 32) == s.CooldownGroupId && !NearlyZero(g.Remain(now)))
            {
                found = g; byGroup = true;
                return true;
            }
        }
        return false;
    }

    /// <summary>IsNearlyEqual @0x14028d470 (commonutil.cpp:669) against 0: closer than 1e-6.</summary>
    internal static bool NearlyZero(float f) => MathF.Abs(f) < 1e-06f;

    readonly List<SkillCooltime> over = new();
    readonly List<ulong> dropKeys = new();
    readonly List<uint> useIds = new();

    /// <summary>
    /// CSkillSystem::Update @0x141766af0 (:2311), the cooldown part: an announced cooldown is dropped 10 s past its end, one that
    /// is over is announced and marked; then each of those restores a charge (FUN_1417687e0) and the charges restart the
    /// cooldown of a skill with uses left and none running (FUN_141768a50). No allocation once the lists have grown.
    /// </summary>
    public void Update(uint now)
    {
        over.Clear(); dropKeys.Clear();
        foreach (var (key, c) in cooltimes)
        {
            if (c.State != 0)
            {
                if (c.End + 10000 < now) dropKeys.Add(key);
            }
            else if (c.IsOver(now))
            {
                Ended?.Invoke(c.Key);
                c.State = 1;
                over.Add(c);
            }
        }
        foreach (var k in dropKeys) cooltimes.Remove(k);
        foreach (var c in over) RestoreUse(c, now);
        RestartCharges(now);
    }

    /// <summary>FUN_1417687e0 @0x1417687e0 (:2701): a charge skill's cooldown that ran out gives one use back (under the key's low
    /// word); with uses left the cooldown starts again from now with the combo window kept. A combo cooldown does nothing.</summary>
    void RestoreUse(SkillCooltime c, uint now)
    {
        if (c.IsCombo) return;
        uint id = (uint)c.Key;
        if (skills(id) is not { } s || !uses.TryGetValue(s.RechargeId, out int n) || n <= 0) return;
        uses[s.RechargeId] = --n;
        if (n > 0 && LevelCooldown(id) is { } cool) Start(now, id, cool, c.Combo, false, now);
    }

    /// <summary>FUN_141768a50 @0x141768a50 (:2737): every recharge id with uses left and no cooldown running starts its level's
    /// cooldown with a 0.1 s combo window.</summary>
    void RestartCharges(uint now)
    {
        if (uses.Count == 0) return;
        useIds.Clear();
        foreach (var (id, n) in uses) if (n > 0) useIds.Add(id);
        foreach (var id in useIds)
            if (NearlyZero(Remain(id, false, now)) && LevelCooldown(id) is { } cool) Start(now, id, cool, 0.1f, false, now);
    }

    /// <summary>
    /// OnSkillUseFailed's cooldown part (@0x1417187b0, scenestategame.cpp:3449-3466): a positive cooldown starts under the
    /// row's recharge id (when it has one) from the packet's start tick, else no uses clears the skill; then the uses are set.
    /// The mode 5 / 6 cancel of the own state comes first in the client and is the caller's.
    /// </summary>
    public void Apply(Ms2.Net.Packets.SkillUseFailed f)
    {
        uint skillId = (uint)f.SkillId;
        if (f.Cooldown > 0.0f)
        {
            if (skills(skillId) is { } row && row.RechargeId != 0) skillId = row.RechargeId;
            SetDuration((uint)f.StartTick, skillId, f.Cooldown);
        }
        else if (f.Uses == 0)
        {
            ClearSkill(skillId);
        }
        SetRechargeUses(skillId, f.Uses);
    }

    /// <summary>
    /// OnSkillCooldown @0x14172f030 (scenestategame.cpp:7856): per entry an end of 0 clears the key, else the key cools to the
    /// end; the uses go under the key's low word (FUN_1417692f0); then FUN_1419f37f0(5) (:7873), <see cref="SlotRefresh"/>.
    /// </summary>
    public void Apply(Ms2.Net.Packets.SkillCooldown c, uint now)
    {
        foreach (var e in c.Entries)
        {
            ulong key = (ulong)e.Key;
            if (e.EndTick == 0) ClearKey(key);
            else SetEnd(key, (uint)e.EndTick, now);
            SetRechargeUses((uint)key, e.Uses);
        }
        SlotRefresh?.Invoke(RefreshFlags);
    }

    /// <summary>
    /// A recharge refund from a server of the extended dialect (0xE009, <see cref="Ms2.Net.Packets.RechargeRefund"/>): the used count drops by the
    /// refund (not below its floor); at 0 used the skill's cooldown ends; the slots then refresh as after a cast (<see cref="SlotRefresh"/>).
    /// That server's client build does the same through the GMS2 client's own calls (get used 0x140c417f0, clear cooldown 0x140c3f410,
    /// set used 0x140c41640, slot refresh 0x140dbd8e0 with flags 5). A skill the table does not know is left alone.
    /// </summary>
    public void Refund(Ms2.Net.Packets.RechargeRefund r)
    {
        if (skills((uint)r.SkillId) is not { } s) return;
        int used = r.UsedAfter(RechargeUses(s));
        if (used == 0) ClearSkill((uint)r.SkillId);
        SetRechargeUses((uint)r.SkillId, used);
        SlotRefresh?.Invoke(RefreshFlags);
    }

    /// <summary>
    /// CSceneStateGame::FUN_14173fc40 @0x14173fc40 (scenestategame.cpp:8964-8980, KMS 0x139): the used count of the skill's row drops by the
    /// charges given back, not below the floor; from there on the skill is the row's recharge id (GetRechargeId, when it has one): at 0 used
    /// that id's cooldown ends (<see cref="ClearSkill"/>), and the count is set under it. A skill the table does not know is left alone.
    /// The client asks for no slot refresh here (the buff that gives the charges back brings one); ours does, so that the slot shows the
    /// charges on a server that sends the packet alone.
    /// </summary>
    public void GiveBack(Ms2.Net.Packets.RechargeRefund r)
    {
        uint skillId = (uint)r.SkillId;
        if (skills(skillId) is not { } s) return;
        int used = r.UsedAfter(RechargeUses(s));
        if (s.RechargeId != 0) skillId = s.RechargeId;
        if (used == 0) ClearSkill(skillId);
        SetRechargeUses(skillId, used);
        SlotRefresh?.Invoke(RefreshFlags);
    }

    /// <summary>SetRechargeUsesById @0x141768530 / SetRechargeUses @0x1417685c0 (:2645): under the skill's recharge id.</summary>
    public void SetRechargeUses(uint skillId, int count)
    {
        if (skills(skillId) is { } s) uses[s.RechargeId] = count;
    }

    /// <summary>
    /// CSkillSystem::OnRechargeSkillUsed @0x141768900 (skillslot.cpp:2722), the end of an own cast (MyPC::vfunc_102, :1233): a
    /// charge skill counts one more use and keeps the tick of the use (FUN_141768d40 @0x141768d40, :2772).
    /// Then FUN_1419f37f0(5) (:2734), <see cref="SlotRefresh"/>.
    /// </summary>
    public void OnRechargeSkillUsed(SkillData s, uint now)
    {
        if (s == null || s.RechargeMaxCount == 0) return;
        uses[s.RechargeId] = RechargeUses(s) + 1;
        rechargeTicks[s.RechargeId] = now;
        SlotRefresh?.Invoke(RefreshFlags);
    }

    /// <summary>GetRechargeTick @0x141768dd0 (:2780): the last use's tick under the recharge id, 0 without one.</summary>
    public uint RechargeTick(SkillData s) => s != null && rechargeTicks.TryGetValue(s.RechargeId, out var t) ? t : 0;

    /// <summary>
    /// CanUseRechargeSkill @0x141768bd0 (:2757): a charge skill with uses left, once defaultRechargingCooldownTime has passed
    /// since the last use (FUN_14028d260, truncated ms).
    /// </summary>
    public bool CanUseRechargeSkill(SkillData s, uint now)
    {
        if (s.RechargeMaxCount == 0) return false;
        if (RechargeRemain(s) == 0) return false;
        int last = (int)RechargeTick(s);
        int gap = (int)(long)(s.Condition.DefaultRechargingCooldownTime * 1000.0f);
        return now >= (uint)(last + gap);
    }

    /// <summary>GetRechargeUses @0x141768680 (:2669).</summary>
    public int RechargeUses(SkillData s) => s != null && uses.TryGetValue(s.RechargeId, out var n) ? n : 0;

    /// <summary>GetRechargeRemainCount @0x141768770 (:2688): the max less the uses, 0 without charges.</summary>
    public int RechargeRemain(SkillData s)
    {
        if (s == null || s.RechargeMaxCount == 0) return 0;
        uint used = (uint)RechargeUses(s);
        return s.RechargeMaxCount <= used ? 0 : (int)(s.RechargeMaxCount - used);
    }
}
