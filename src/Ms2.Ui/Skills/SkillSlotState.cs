using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Skills;

/// <summary>
/// The local player state a quick slot and the skill system's cast check read. Each part is what the client asks the PC, its
/// buffs (Unk_SsBuffs), the skill system (CSkillSystem) or the field for. A part Godot does not model yet keeps the value the
/// client has with nothing going on: no buff, no cooldown, not riding, not dead.
/// </summary>
public sealed class SlotWorld
{
    public SkillTables Tables = SkillTables.Empty;
    public Func<int, ItemData> ItemData = _ => null;
    /// <summary>CItem::GetIconPath (@0x140528590, item.cpp:2319) for an owned inventory item (SkillSlot::GetIconName @0x141760690,
    /// skillslot.cpp:1192-1198); null falls back to <see cref="ItemData"/>'s IconPath.</summary>
    public Func<EquipItem, string> ItemIcon;
    public JobSystem Jobs;
    /// <summary>WorldService::GetLocalPlayer is set.</summary>
    public bool HasPc = true;
    /// <summary>vfunc_78: the level.</summary>
    public int Level;
    /// <summary>FUN_141670a00(4 / 7 / 10): the current hp, sp, ep.</summary>
    public long Hp, Sp, Ep;
    /// <summary>FUN_141670a30(4 / 7 / 10): the max hp, sp, ep. Unfed (a world with no player state) = never full.</summary>
    public long MaxHp = long.MaxValue, MaxSp = long.MaxValue, MaxEp = long.MaxValue;
    /// <summary>SkillDataTableCli::FUN_140aafef0 (skilldatatablecli.cpp:300): the additional effect level of an id and level.</summary>
    public Func<uint, ushort, AdditionalLevelData> AdditionalLevel = (_, _) => null;
    /// <summary>DAT_143ab2898: the meso.</summary>
    public long Meso;
    public bool IsDead, IsRiding, IsBattleRiding;
    /// <summary>PCBase::GetGender of the own player, for a GMS2 skill's &lt;beginCondition gender&gt;; -1 while unknown, which
    /// passes.</summary>
    public int Gender = -1;
    /// <summary>CAchieveManager::IsGradeCleared(trophy, grade), grade 0 for the trophy's highest one; false for a trophy without
    /// data. Null (a world with no trophies) passes.</summary>
    public Func<int, int, bool> AchieveCleared;
    /// <summary>StateSkill::FUN_1417e93a0(owner, skill, level, 1, 0): the first attack finds a target
    /// (<see cref="SkillAttackFire.HasCastTarget"/>). Null (a world with no objects) passes.</summary>
    public Func<SkillLevelData, bool> HasTarget;

    /// <summary>Unk_Inventory (g_143ab2a90): the bag items.</summary>
    public IEnumerable<EquipItem> Inventory = Array.Empty<EquipItem>();
    /// <summary>CItemData::FUN_14053fd90: the bag tab of an item id (outside 0-14 = no tab).</summary>
    public Func<int, int> TabOf = _ => -1;
    /// <summary>PC::CanUseItem (pc.cpp:4683). Default: <see cref="CanUseItemDefault"/>.</summary>
    public Func<EquipItem, bool> CanUseItem;
    public bool InPcBang, IsVip, HasWedding;
    /// <summary>DAT_143ae9750: while set, a skill slot finds no item and counts none.</summary>
    public bool SkillItemsOff;

    /// <summary>CGuideManager::IsRestricted(kind): the running tutorial holds the limit (<see cref="Guide.GuideLimit"/>).</summary>
    public Func<int, bool> GuideLimited = Guide.GuideManager.IsLimitActive;

    /// <summary>CSkillSystem::GetSkillSet is set.</summary>
    public bool SkillSetActive;
    /// <summary>CSkillSystem::FUN_141765fe0(id, mode): the cooldown left in seconds.</summary>
    public Func<uint, int, float> CooldownRemain = (_, _) => 0f;
    /// <summary>CSkillSystem::FUN_141766230(id, ..., 1): the total and whether it comes from an item.</summary>
    public Func<uint, (float Total, bool ByItem)> CooldownTotal = _ => (0f, false);
    /// <summary>CSkillSystem::GetRechargeRemainCount.</summary>
    public Func<SkillData, int> RechargeRemain = _ => 0;
    /// <summary>PCBase::vfunc_103 @0x1416738c0 (pcbase.cpp:2703): the level data of the running cast's record, null when there is
    /// none or it has ended.</summary>
    public Func<SkillLevelData> RunningLevel = () => null;
    /// <summary>CSkillSystem::FUN_141764be0 (skillslot.cpp:2057): the running cast's output skill for the id (no cast: the id),
    /// from the running level's combo block (<see cref="SkillLevelData.Combo"/>).</summary>
    public uint OutputSkill(uint id) => RunningLevel() is { } l ? l.Combo.Output(id) : id;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> IsFeatureEnabled = _ => false;
    /// <summary>CSkillSystem::FUN_14176ba90: the level of an emotion the player has, null without it.</summary>
    public Func<uint, ushort?> EmotionLevel = _ => null;
    /// <summary>FUN_14176b960 (skillslot.cpp:3359): the sp cost of a skill; until <see cref="TakeBuffs"/> wires the own buffs
    /// (<see cref="SpCostOf"/>), the base cost.</summary>
    public Func<uint, long, long> SpCost = (_, sp) => sp;

    /// <summary>AdditionalCliList::GetSpConsumeChangeHpRate: while it is not 0, a GMS2 skill's sp cost is taken from the hp
    /// (<see cref="AdditionalBuffList.SpConsumeChangeHpRate"/>).</summary>
    public Func<float> SpConsumeChangeHpRate = () => 0f;

    /// <summary>
    /// CSkillSystem::FUN_14176b960 @0x14176b960 (skillslot.cpp:3359-3367), the sp cost of skill <paramref name="skillId"/> (in
    /// group <paramref name="skillGroupId"/>) whose base cost is <paramref name="sp"/>, which Cost (:3120) and Condition (:3262)
    /// compare with the sp held: the rate is minus the own buffs' summed &lt;Consume spRate&gt; (<see cref="AdditionalBuffList.SpRate"/>)
    /// plus the rate of the skill option 0x3eb (PC::FUN_1416628b0, CEquipment::FUN_1411e1250), the flat part its count
    /// (PC::FUN_1416628f0, CEquipment::FUN_1411e13e0; <see cref="AdditionalBuffList.SkillInvokeOption"/>); the cost is
    /// (float)(sp - flat) - (float)sp * rate, cut to an integer and never below 0. No owner (m_pOwner 0) costs 0.
    /// </summary>
    public static long SpCostOf(AdditionalBuffList buffs, bool hasOwner, uint skillId, uint skillGroupId, long sp)
    {
        if (!hasOwner) return 0;
        float rate = -1.0f * (buffs?.SpRate ?? 0f);
        float optionRate = 0f;
        int flat = buffs?.SkillInvokeOption(0x3eb, skillId, skillGroupId, out optionRate) ?? 0;
        rate += optionRate;
        long cost = (long)((float)(sp - flat) - (float)sp * rate);
        return cost < 0 ? 0 : cost;
    }

    /// <summary>Unk_SsBuffs::FUN_140970020(id, level, overlap, compare): an effect at that level whose overlap passes the compare
    /// sign is on (<see cref="AdditionalBuffList.Has"/>).</summary>
    public Func<uint, ushort, uint, int, bool> HasEffect = (_, _, _, _) => false;
    /// <summary>HasEnabledWithId / HasEnabledInGroup.</summary>
    public Func<uint, bool> HasEnabledEffect = _ => false;
    public Func<int, bool> HasEnabledEffectGroup = _ => false;
    /// <summary>Unk_SsBuffs::FUN_140970bf0: the buffs' skill use disable mask (by <see cref="SkillData.DisableBit"/>).</summary>
    public uint BuffSkillMask;
    public Func<uint, bool> SkillUseDisabled = _ => false;
    /// <summary>Unk_SsBuffs::IsItemSlotDisabled(5 rh / 4 lh).</summary>
    public Func<int, bool> ItemSlotDisabled = _ => false;

    /// <summary>The current field (WorldService::GetFieldData); null when there is none.</summary>
    public SlotField Field;
    /// <summary>WorldService::FUN_141bdb660(n): CubeMapInformationService::FUN_1410c3cd0(n).</summary>
    public Func<int, bool> CubeState = _ => false;
    /// <summary>WorldService::FUN_141bcb210: riding is allowed in the field.</summary>
    public bool RideAllowed;
    /// <summary>CFieldData::FUN_1403744a0: the field of the id has map type 9.</summary>
    public Func<int, bool> IsMapType9 = _ => false;
    /// <summary>PC::GetWeaponAction (pc.cpp:2573): the hand kinds of the action <see cref="WeaponActionTable.HeldAction"/> picks
    /// (PC::UpdateWeaponAction); null when the table has no row for the hands.</summary>
    public (int Right, int Left)? Weapon;
    /// <summary>PC::GetNormalAttackSkillId's right-hand item skill (pc.cpp:2885-2890): the layer 5 item of slot 5 (the held item),
    /// else the layer 0 one, its CItemData::FUN_14053dc90 (ItemData.ObjectWeaponSkillId); 0 without one.</summary>
    public int RightHandSkill;
    /// <summary>PC::GetNormalAttackSkillId (<see cref="SkillCast.NormalAttackSkillId"/>) of the weapon in the hand.</summary>
    public int NormalAttackSkill;
    /// <summary>SkillDataTable::GetWeaponSkillId @gms 0x140463cb0 (skilldata_gms2.cpp:193): a skill that depends on the weapon
    /// (<see cref="SkillData.WeaponDependency"/>, GMS2 rows only) is the own normal attack, every other skill and a world
    /// without the own pc the id itself.</summary>
    public uint WeaponSkill(uint skillId) =>
        HasPc && Tables?.GetSkillData(skillId)?.WeaponDependency == true ? (uint)NormalAttackSkill : skillId;
    /// <summary>MyPC::GetLapenshardSkillLevel.</summary>
    public Func<uint, ushort> LapenshardLevel = _ => 0;
    /// <summary>MyPC::FUN_14152f860 @0x14152f860 (mypc.cpp:4254): the item id is in the equipped lapenshard map (m_map16f8).</summary>
    public Func<int, bool> LapenshardEquipped = _ => false;
    /// <summary>CItemLapenshardTable::GetEquipMask of the item id; 0 without a row.</summary>
    public Func<int, int> LapenshardEquipMask = _ => 0;
    /// <summary>The client constants FUN_141769320 reads (Common::Constants, unit_1402ab440_constantsblocks.cpp:1181, :1183,
    /// :1217): SummonRideSkillID (+0x9a90), GlideItemSkillID (+0x9a98) and SummonPetSkillID (+0xa284), the defaults theirs.</summary>
    public int SummonRideSkill = 80000001, GlideItemSkill = 80010001, SummonPetSkill = 82100001;
    /// <summary>GmGlideSkillID (Unk_SsConst +0x9a9c, unit_1402ab440_constantsblocks.cpp:1184): the glide row a GM uses anywhere.</summary>
    public int GmGlideSkill = 19900011;
    /// <summary>DAT_143ab2914: the account's GM level.</summary>
    public int GmLevel;
    /// <summary>SkillDataTable::GetGlideData's rows (Table/glideData.xml).</summary>
    public GlideDataTable Glides = GlideDataTable.Empty;
    /// <summary>The own pc's FUN_141671a30 (on the ground) and the distance to the ground below its feet, for the glide checks
    /// (FUN_14176a8c0 :3168-3178). Unfed: in the air, no ground.</summary>
    public Func<bool> Grounded = () => false;
    public Func<float> GroundDistance = () => float.PositiveInfinity;
    /// <summary>WorldService::FindPetByKind (worldservice_1.cpp:6555) finds a field pet the player tames within its trap
    /// distance (TamingBarController.InTrapArea).</summary>
    public bool PetNearby;
    /// <summary>FUN_14165f150 and the held item's FUN_14053dc90: the skill of the held item, 0 without one.</summary>
    public int HeldItemSkill;
    /// <summary>DAT_143ab287c.</summary>
    public int GameMode;

    /// <summary>
    /// The two buff reads of FUN_14176a8c0 (skillslot.cpp:3190-3198, :3253-3255): requireEffect asks HasEnabledWithId, the blocked
    /// effect groups HasEnabledInGroup, both of the own buffs read when asked (the list is replaced with the field).
    /// </summary>
    public void TakeBuffs(Func<AdditionalBuffList> buffs)
    {
        HasEnabledEffect = id => buffs()?.HasEnabledWithId(id) == true;
        HasEnabledEffectGroup = group => buffs()?.HasEnabledInGroup(group) == true;
        SpCost = (id, sp) => SpCostOf(buffs(), HasPc, id, Tables?.GetSkillData(id)?.GroupIds ?? 0, sp);
        SpConsumeChangeHpRate = () => buffs()?.SpConsumeChangeHpRate ?? 0f;
    }

    /// <summary>
    /// PC::CanUseItem (pc.cpp:4683) over what an inventory record carries: an expired item that is not a pet (FUN_140528980 :1717),
    /// a PC bang item outside a PC bang, a VIP item without VIP, a wedding item without a wedding. The client skips the last
    /// three for an item with flag 1 (CItem::HasFlags(1), item.cpp:1003), which only MarkPreviewItem (customize.cpp:210) sets on
    /// a preview copy, so a bag or equipped item never has it.
    /// This default is the offline form (and the tests'): <see cref="InPcBang"/>, <see cref="IsVip"/> and <see cref="HasWedding"/>
    /// are what the caller sets. A live session sets <see cref="CanUseItem"/> to the full check
    /// (<see cref="Hud.PcItemUse.CanUseItem"/> over the own player's PC bang grade, premium time, wedding manager and character id),
    /// which also has the maid id of an expired item, the music score checks and the owner bind (FUN_1406343b0). Neither has the
    /// layer test (GetVariant == 2, pc.cpp:4704), set only on another player's layer-2 outfits, never on a bag item.
    /// </summary>
    public bool CanUseItemDefault(EquipItem item, DateTimeOffset now)
    {
        if (item == null) return false;
        var d = ItemData(item.Id);
        if (d == null) return false;
        if (item.ExpiryTime > 0 && item.ExpiryTime < now.ToUnixTimeSeconds() && !d.IsPetItem) return false;
        if (d.PCBang && !InPcBang) return false;
        if (d.Vip && !IsVip) return false;
        if (d.Wedding && !HasWedding) return false;
        return true;
    }

    public bool CanUse(EquipItem item) => CanUseItem?.Invoke(item) ?? CanUseItemDefault(item, DateTimeOffset.UtcNow);

    /// <summary>Unk_Inventory::FUN_140a5f180 (inventory.cpp:782) with rarity 0: the amounts of the usable items of the id (of
    /// <paramref name="rarity"/> when it is not 0) in its tab; 0 for id 0, no player, no item data or a tab outside the
    /// book (0-14, and the GMS2 survival tab 15).</summary>
    public int CountById(int itemId, int rarity = 0)
    {
        if (itemId == 0 || !HasPc || ItemData(itemId) == null) return 0;
        int tab = TabOf(itemId);
        if (tab is < 0 or >= ItemBook.Tabs) return 0;
        int sum = 0;
        if (Inventory is IList<EquipItem> list)
        {
            for (int k = 0; k < list.Count; k++)
            {
                var i = list[k];
                if (i.Id == itemId && TabOf(i.Id) == tab && (rarity == 0 || i.Rarity == rarity) && CanUse(i)) sum += i.Amount;
            }
        }
        else if (Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            foreach (var i in vals)
                if (i.Id == itemId && TabOf(i.Id) == tab && (rarity == 0 || i.Rarity == rarity) && CanUse(i)) sum += i.Amount;
        }
        else
        {
            foreach (var i in Inventory)
                if (i.Id == itemId && TabOf(i.Id) == tab && (rarity == 0 || i.Rarity == rarity) && CanUse(i)) sum += i.Amount;
        }
        return sum;
    }
}

/// <summary>The CFieldData / CFieldDataCli values the cast check reads, with the ctor defaults (fielddata.cpp:548).</summary>
public sealed class SlotField
{
    public int Id;
    public bool UseEPSkill = true, UsePet = true, CheckFly, CheckClimb = true;
    public int MapType, ShadowContinent;
    /// <summary>The field is a Mushking Royale field of a global session (<see cref="SurvivalFieldRules.Kind"/>).</summary>
    public bool GlobalSurvival;
    /// <summary>A Mushking Royale field (map types 15 and 16) of the global client, where only skills with
    /// <see cref="SkillCondition.AllowMapleSurvival"/> can be cast; the Korean client has no such check.</summary>
    public bool SurvivalRules;
    public uint SkillUseDisableMask;
    /// <summary>CFieldData::GetPkMode (&lt;property pkMode&gt;): PCs are hostile to each other (PC::vfunc_122).</summary>
    public int PkMode;
}

/// <summary>
/// The skill system's cast check as the quick slot runs it: CSkillSystem::FUN_141765a70 (skillslot.cpp:2183) with errors off
/// and casting allowed (SkillSlot::IsDisabled sets both around the call). Returns the client's reason code, 0 = castable.
/// </summary>
public static class CastGate
{
    /// <summary>FUN_141765a70: the level data (FUN_141764c80), then FUN_14176a380 for a request of that skill with no item.</summary>
    public static bool CanCast(SlotWorld w, uint skillId) => LevelData(w, skillId) is { } lv && Why(w, lv, castAllowed: true) == 0;

    /// <summary>FUN_141764c80 (:2068): an emotion at the level the player has it, else JobSystemCli::vfunc_1.</summary>
    public static SkillLevelData LevelData(SlotWorld w, uint skillId)
    {
        var d = w.Tables.GetSkillData(skillId);
        if (d == null) return null;
        if (d.IsEmotion) return w.EmotionLevel(skillId) is { } lv ? d.GetLevelData(lv) : null;
        return w.Jobs?.LevelData(skillId);
    }

    /// <summary>FUN_14176a380 (:3090): the cast's output skill's level when it differs, then the conditions and the cost, for a
    /// request with the item <paramref name="itemUid"/> (m_n40; 0 for the quick slot's check). A GMS2 row takes the same way
    /// (CSkillSystem::CheckRemapped @gms 0x140c3e760, skillsystem_gms2.cpp:237), but takes the output skill at the pressed skill's
    /// level (SetLevel(GetLevel()), the highest it has up to that), learnt or not; two of its tests look at
    /// <paramref name="showError"/> (m_nShowError), the Korean ones do not.</summary>
    public static int Why(SlotWorld w, SkillLevelData level, bool castAllowed, long itemUid = 0, bool showError = false)
    {
        uint id = level.Skill.Id;
        uint bas = w.OutputSkill(id);
        if (bas != 0 && bas != id && (level.Skill.IsGms2Row ? SkillCast.HighestLevel(w, bas, level.Level) : w.Jobs?.LevelData(bas)) is { } other) level = other;
        int why = Condition(w, level.Skill, id, itemUid, level.Level, showError);
        return why != 0 ? why : Cost(w, level, castAllowed, showError);
    }

    /// <summary>FUN_14176a530 (:3108): ep in a field without ep skills, meso, sp, ep, then the cooldown / recharge.</summary>
    public static int Cost(SlotWorld w, SkillLevelData lv, bool castAllowed, bool showError = false)
    {
        var skill = lv.Skill;
        if (skill.IsGms2Row) return Gms2Cost(w, lv, showError);
        if (lv.Ep != 0 && w.Field is { UseEPSkill: false }) return 3;
        if (lv.Meso > w.Meso) return 4;
        if (lv.Sp > 0 && w.Sp < w.SpCost(skill.Id, lv.Sp)) return 6;
        if (lv.Ep > 0 && w.Ep < lv.Ep) return 7;
        float cool = w.CooldownRemain(skill.Id, 0);
        bool recharge = skill.RechargeMaxCount > 0;
        if ((!recharge && cool > 0f) || (recharge && w.RechargeRemain(skill) == 0))
        {
            if (lv.Condition.UseCoolDownShowUI) return w.CooldownRemain(skill.Id, 1) > 0f ? 2 : 0x22;
            if (!castAllowed) return 0x23;
        }
        return 0;
    }

    /// <summary>The refusals of a GMS2 row the Korean gate has no reason for; the numbers are ours (the global client shows the
    /// notice in place and keeps no reason).</summary>
    public const int NeedLevel = 0x40, NeedGender = 0x41, NeedJob = 0x42, NeedAchieve = 0x43, NeedTarget = 0x44, IsDead = 0x45,
        NeedItem = 0x46, HandDisabled = 0x47, NotEnoughHp = 0x48;

    /// <summary>ShadowWorld_Skill_Ride (80000227): its cooldown does not hold on a ridee with SurvivalContents01 (158).</summary>
    const uint RideSkillWithoutCooldown = 80000227;

    /// <summary>The cooldown test the global client's use check (CSkillSystem::CheckUse @gms 0x140c3eaa0, skillsystem_gms2.cpp:277)
    /// and cost check share: a cooldown runs, or a recharging skill has no charge left.</summary>
    static bool Gms2Cooling(SlotWorld w, SkillData d)
    {
        if (d.RechargeMaxCount > 0) return w.RechargeRemain(d) == 0;
        if (d.Id == RideSkillWithoutCooldown && w.IsRiding && w.IsFeatureEnabled(158)) return false;
        return w.CooldownRemain(d.Id, 0) > 0f;
    }

    /// <summary>
    /// The global client's cooldown test of a use (CheckUse, skillsystem_gms2.cpp:340-352), which comes before every condition and
    /// does not ask whether errors are shown: a skill that shows its cooldown is refused with the notice while time is left, any
    /// other one only while no cast is allowed (else the record waits in the queue).
    /// </summary>
    public static int Gms2Cooldown(SlotWorld w, SkillLevelData lv, bool castAllowed)
    {
        if (!Gms2Cooling(w, lv.Skill)) return 0;
        if (lv.Condition.UseCoolDownShowUI) return w.CooldownRemain(lv.Skill.Id, 1) > 0f ? 2 : 0x22;
        return castAllowed ? 0 : 0x23;
    }

    /// <summary>
    /// CSkillSystem::CheckCost @gms 0x140c42680 (skillsystem_gms2.cpp:403): the cooldown first (only with errors shown), ep in a
    /// field without ep skills, the money, then the stats in their order: hp (4), sp (7), ep (10). With a sp to hp rate
    /// (GetSpConsumeChangeHpRate) the sp cost is taken from the hp and the sp held is not asked. No row consumes hp or items.
    /// </summary>
    static int Gms2Cost(SlotWorld w, SkillLevelData lv, bool showError)
    {
        var skill = lv.Skill;
        if (showError && lv.Condition.UseCoolDownShowUI && Gms2Cooling(w, skill)) return w.CooldownRemain(skill.Id, 1) > 0f ? 2 : 0x22;
        if (lv.Ep != 0 && w.Field is { UseEPSkill: false }) return 3;
        if (lv.Meso > w.Meso) return 4;
        float rate = w.SpConsumeChangeHpRate();
        long sp = w.SpCost(skill.Id, lv.Sp);
        if (MathF.Abs(rate) >= 1e-06f)
        {
            long hp = (long)((float)w.MaxHp * ((float)sp * rate) * 0.01f) + 1;
            if (w.Hp < hp) return NotEnoughHp;
        }
        else if (w.Sp < sp) return 6;
        return w.Ep < lv.Ep ? 7 : 0;
    }

    /// <summary>
    /// CSkillSystem::CheckConditions @gms 0x140c42c60 (skillsystem_gms2.cpp:499), in its order. The conditions no row of the data
    /// has are left out: money, continents, dungeon group types, field missions and map categories.
    /// </summary>
    static int Gms2Condition(SlotWorld w, SlotField map, SkillData d, SkillLevelData lv, SkillCondition c, bool showError)
    {
        // asked only with errors shown (IsDeadState); a slot of a dead player stays gray here as in the Korean client
        if (w.IsDead) return IsDead;
        if (d.ActionKind == 0x1e)
        {
            if (w.GmLevel < 0x32 || d.Id != Gms2GmGlideSkill)
            {
                if (showError && map.MapType == 3 && w.CubeState(6)) return 0xf;
                if (!map.CheckFly) return 0xf;
            }
        }
        else if (d.ActionKind == 0x1d)
        {
            if (!map.CheckClimb) return 0x10;
            if (w.CubeState(1)) return 0x11;
        }
        // a free skill (kinds type 3) and one with an emotion pass
        if (d.ActionKind != 0x1d && d.Gms2NotBookKind != true && w.CubeState(2)) return 0x13;
        if (c.Level > w.Level) return NeedLevel;
        if (c.Gender != 2 && w.Gender >= 0 && c.Gender != w.Gender) return NeedGender;
        if (c.Jobs.Count != 0 && !c.Jobs.Contains(w.Jobs?.JobGroupId ?? 0)) return NeedJob;   // CJobSystem::FindJobClass
        foreach (var e in c.RequireEffect)
            if (!w.HasEnabledEffect(e)) return 0x14;
        if (c.OnlyShadowWorld && map.ShadowContinent == 0) return 0x15;
        if (c.OnlyFlyableMap && !map.CheckFly) return 0x16;
        if (c.RequireMapCodes.Count != 0 && !InMapCodes(c.RequireMapCodes, map.Id)) return 0x17;
        if (map.SurvivalRules && !c.AllowMapleSurvival) return 0x17;
        foreach (var g in c.HasNotAdditionalEffectGroup)
            if (w.HasEnabledEffectGroup(g)) return 0x18;
        if (w.AchieveCleared != null)
            foreach (var a in c.Achieves)
                if (!w.AchieveCleared(a.Id, a.Grade)) return NeedAchieve;
        if (w.IsBattleRiding && !c.AllowBattleRidingState) return 0x19;
        if (!w.IsBattleRiding && c.OnlyBattleRidingState) return 0x1a;
        if (lv is { OnGroundDisable: true } && (w.Grounded() || w.GroundDistance() < 100f)) return 0xe;
        foreach (var i in c.Items)
            if (w.CountById(i.Id, i.Rarity) < i.Count) return NeedItem;   // Unk_Inventory::FUN_140a5ed40, no notice
        if (c.Hp > 0 && c.Hp > w.Hp) return 5;
        if (w.SpCost(d.Id, c.Sp) is var sp && sp > 0 && sp > w.Sp) return 6;   // s_err_lack_sp here, not the Korean s_err_stat
        if (c.Ep > 0 && c.Ep > w.Ep) return 5;
        if (c.Target && lv != null && w.HasTarget?.Invoke(lv) == false) return NeedTarget;
        if (w.LapenshardLevel(d.Id) > 0 && w.IsMapType9(map.Id)) return 0x1b;
        if (d.Weapons.Count != 0)
        {
            bool match = false, blocked = false;
            foreach (var wp in d.Weapons)
            {
                if (w.Weapon is not { } held
                    || !(held.Right == wp.RightHand || wp.RightHand == 0)
                    || !(held.Left == wp.LeftHand || wp.LeftHand == 0)) continue;
                if ((wp.RightHand != 0 && w.ItemSlotDisabled(5)) || (wp.LeftHand != 0 && w.ItemSlotDisabled(4))) { blocked = true; continue; }
                match = true;
                break;
            }
            if (!match) return blocked ? HandDisabled : 0x1c;
        }
        if (d.Gms2SubType == 8 && w.PetNearby) return 0x1d;
        if (((w.BuffSkillMask | map.SkillUseDisableMask) & d.DisableBit) != 0) return 0x1e;
        if (w.SkillUseDisabled(d.Id)) return 0x1f;
        return d.Gms2SubType == 4 && w.HeldItemSkill != (int)d.Id ? 0x21 : 0;
    }

    // A loop, not a lambda: a closure over the field would be allocated at each call's start (the per-frame pick asks this).
    static bool InMapCodes(List<uint> codes, int mapId)
    {
        for (int i = 0; i < codes.Count; i++)
            if (codes[i] != 0 && mapId == codes[i]) return true;
        return false;
    }

    /// <summary>The GM glide skill CheckConditions names (@gms 0x140c42c60, 0x12fa66b).</summary>
    public const uint Gms2GmGlideSkill = 19900011;

    /// <summary>g_143ab2a90.FindItemByUid(uid)->GetData()->GetGlideItemId() (skillslot.cpp:3159-3164): 0 for uid 0 or an item
    /// not in the bag.</summary>
    public static int GlideItemId(SlotWorld w, long itemUid)
    {
        return SkillSlotState.FindByUid(w, itemUid) is { } item ? w.ItemData(item.Id)?.GlideItemId ?? 0 : 0;
    }

    /// <summary>
    /// FUN_14176a8c0 (:3150): the skill's conditions. <paramref name="requestSkill"/> is the request's skill (m_nSkillId), whose
    /// learnt rank is checked; <paramref name="itemUid"/> its item (m_n40), 0 from a quick slot. A GMS2 row's glide does not read
    /// the request's item (CSkillSystem::CheckConditions @gms 0x140c42c60, skillsystem_gms2.cpp:498): the bag must hold the items
    /// its level's condition names, its ground test is the level's own, and its house test runs only with
    /// <paramref name="showError"/>.
    /// </summary>
    public static int Condition(SlotWorld w, SkillData d, uint requestSkill, long itemUid, ushort skillLevel = 0, bool showError = false)
    {
        if (w.Field is not { } map) return 0xd;
        var c = skillLevel != 0 ? d.ConditionAt(skillLevel) : d.Condition;
        if (d.IsGms2Row) return Gms2Condition(w, map, d, d.GetLevelData(skillLevel != 0 ? skillLevel : 1), c, showError);
        if (d.ActionKind == 0x1e)
        {
            // :3156-3189: the glide id of the request's item (m_n40, FindItemByUid's CItemData::GetGlideItemId; a quick slot
            // request has none, so GetGlideData(0) finds no row)
            int glideId = GlideItemId(w, itemUid);
            if (w.Glides.Find(glideId) is not { } glide) return 0xd;
            // :3168-3178: an onGroundDisable row is refused on the ground (FUN_141671a30) or within 100 of it (a 200 ray down
            // from vfunc_18, CPhysXHelper::GetGroundDistance)
            if (glide.OnGroundDisable && (w.Grounded() || w.GroundDistance() < 100f)) return 0xe;
            // :3180-3188: unless a GM (DAT_143ab2914 >= 0x32) uses the GmGlideSkillID row (Unk_SsConst +0x9a9c), map type 3
            // with cube state 6, or a field without checkFly, refuses
            if (w.GmLevel < 0x32 || glideId != w.GmGlideSkill)
            {
                if (map.MapType == 3 && w.CubeState(6)) return 0xf;
                if (!map.CheckFly) return 0xf;
            }
        }
        else if (d.ActionKind == 0x1d)
        {
            if (!map.CheckClimb) return 0x10;
            if (w.CubeState(1)) return 0x11;
        }
        if (JobSystem.IsBookSkillKind(d) && w.CubeState(2)) return 0x13;
        foreach (var e in c.RequireEffect)
            if (!w.HasEnabledEffect(e)) return 0x14;
        if (c.OnlyShadowWorld && map.ShadowContinent == 0) return 0x15;
        if (c.OnlyFlyableMap && !map.CheckFly) return 0x16;
        if (c.RequireMapCodes.Count != 0 && !InMapCodes(c.RequireMapCodes, map.Id)) return 0x17;
        foreach (var g in c.HasNotAdditionalEffectGroup)
            if (w.HasEnabledEffectGroup(g)) return 0x18;
        if (w.IsBattleRiding && !c.AllowBattleRidingState) return 0x19;
        if (!w.IsBattleRiding && c.OnlyBattleRidingState) return 0x1a;
        if (w.Hp < 1) return 5;
        long sp = w.SpCost(d.Id, c.Sp);
        if (sp > 0 && sp > w.Sp) return 0xb;
        if (w.LapenshardLevel(d.Id) > 0 && w.IsMapType9(map.Id)) return 0x1b;
        if (d.Weapons.Count != 0)
        {
            bool match = false;
            foreach (var wp in d.Weapons)
            {
                if (w.Weapon is not { } held
                    || !(held.Right == wp.RightHand || wp.RightHand == 0)
                    || !(held.Left == wp.LeftHand || wp.LeftHand == 0)) continue;
                if (wp.RightHand != 0 && w.ItemSlotDisabled(5)) continue;
                if (wp.LeftHand != 0 && w.ItemSlotDisabled(4)) continue;
                match = true;
                break;
            }
            if (!match) return 0x1c;
        }
        if (d.MainType == 0x11 && w.PetNearby) return 0x1d;
        // PCBase::GetSkillUseDisableMask (pcbase.cpp:3461): the buffs' mask or the field's
        uint mask = w.BuffSkillMask | map.SkillUseDisableMask;
        if (mask != 0 && (mask & (1u << d.MainType)) != 0) return 0x1e;
        if (w.SkillUseDisabled(d.Id)) return 0x1f;
        if (w.Jobs?.FindSkill(requestSkill) is { } learnt && learnt.JobLevel == 2 && w.GameMode == 7) return 0x20;
        if (d.MainType == 4 && w.HeldItemSkill != (int)d.Id) return 0x21;
        if (w.IsDead) return 0xc;
        return 0;
    }
}

/// <summary>
/// Why a quick slot is currently unusable (<see cref="SkillSlotState.DisableReason"/>).
/// <see cref="None"/> is usable; every non-zero value maps to <c>grayColor = 1</c> in the original client
/// (SkillSlot::IsDisabled @0x141760c00, skillslot.cpp:1283). Deliberate visual extension when the Experimental
/// distinct unusable-slot cues option is enabled; default off keeps original flat gray.
/// </summary>
public enum SlotDisableReason : byte
{
    /// <summary>Usable (not disabled).</summary>
    None = 0,
    /// <summary>Insufficient Spirit (CastGate why == 6 in Cost or 0xb in Condition).</summary>
    NoSp = 1,
    /// <summary>Insufficient Stamina / EP (CastGate why == 7 in Cost).</summary>
    NoEp = 2,
    /// <summary>On cooldown with no charges remaining (CooldownRemain &gt; 0 or CastGate why == 2 / 0x22 / 0x23).</summary>
    Cooldown = 3,
    /// <summary>Missing required buff/proc or blocked by an active buff group (CastGate why == 0x14 or 0x18).</summary>
    MissingBuff = 4,
    /// <summary>Unlearned skill, wrong weapon/stance, field/mount restriction, silenced, dead, or unusable item.</summary>
    Locked = 5,
}

/// <summary>
/// SkillSlot (skillslot.cpp): a quick slot's skill id, item id and item uid (the key table's Unk_SsQuickEntry), read the way
/// SkillSlot::vfunc_8 (:793) builds the slot object.
/// </summary>
public sealed record SkillSlotState(SlotWorld W, uint SkillId, int ItemId, long ItemUid)
{
    SkillData Skill(uint id) => W.Tables.GetSkillData(id);

    /// <summary>
    /// SkillSlot::FUN_141761530 (skillslot.cpp:1382): while riding the skill's level 1, else its JobSystemCli level; the first changeSkill
    /// check whose effect is on gives the replacement, unless it is the skill itself.
    /// </summary>
    public SkillData Replacement() => ReplacementOf(W, SkillId);

    /// <summary>Allocation-free form of <see cref="Replacement"/> for hot quickslot refreshes.</summary>
    public static SkillData ReplacementOf(SlotWorld w, uint skillId)
    {
        if (!w.HasPc || skillId == 0) return null;
        var lv = w.IsRiding ? w.Tables.Skills.GetSkillLevelData(skillId, 1) : w.Jobs?.LevelData(skillId);
        if (lv == null) return null;
        var ch = lv.Change;
        uint replace = 0;
        for (int i = 0; i < ch.CheckEffectId.Count; i++)
        {
            if (!w.HasEffect(ch.CheckEffectId[i], ch.CheckEffectLevel[i], ch.CheckEffectOverlapCount[i], 1)) continue;
            replace = ch.ChangeSkillAt(i);
            break;
        }
        if (replace == 0 || replace == skillId) return null;
        return w.Tables.GetSkillData(replace);
    }

    /// <summary>GetEffectiveSkillId @0x141761d90.</summary>
    public uint EffectiveSkillId => EffectiveSkillIdOf(W, SkillId);

    /// <summary>Allocation-free form of <see cref="EffectiveSkillId"/>.</summary>
    public static uint EffectiveSkillIdOf(SlotWorld w, uint skillId) => ReplacementOf(w, skillId)?.Id ?? skillId;

    /// <summary>
    /// vfunc_25 @0x14175fbf0: an item slot's item by uid, else the first usable one of the id (Unk_Inventory::FUN_140a5e2e0);
    /// a skill slot's usable item of the skill (FindItemBySkillId), by the slot's uid instead when it is a ucc or type 0x16 item.
    /// </summary>
    public EquipItem Item() => ItemOf(W, SkillId, ItemId, ItemUid);

    /// <summary>Allocation-free form of <see cref="Item"/>.</summary>
    public static EquipItem ItemOf(SlotWorld w, uint skillId, int itemId, long itemUid)
    {
        uint skill = EffectiveSkillIdOf(w, skillId);
        if (itemId != 0)
            return (itemUid != 0 ? FindByUid(w, itemUid) : null) ?? FindById(w, itemId);
        if (skill == 0) return null;
        var it = w.SkillItemsOff ? null : FindBySkill(w, skill);
        if (it != null && w.ItemData(it.Id) is { } d && (d.HasCubeTextureMesh || d.IsType16)) it = FindByUid(w, itemUid);
        return it;
    }

    /// <summary>Unk_Inventory::FindItemByUid (inventory.cpp:561): 0 finds nothing.</summary>
    internal static EquipItem FindByUid(SlotWorld w, long uid)
    {
        if (uid == 0) return null;
        if (w.Inventory is IList<EquipItem> list)
        {
            for (int k = 0; k < list.Count; k++)
                if (list[k].Uid == uid) return list[k];
            return null;
        }
        if (w.Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            foreach (var i in vals)
                if (i.Uid == uid) return i;
            return null;
        }
        foreach (var i in w.Inventory)
            if (i.Uid == uid) return i;
        return null;
    }

    /// <summary>FUN_140a5e2e0 (inventory.cpp:650): the first item of the id in its tab (lowest InventorySlot) the player can use.</summary>
    static EquipItem FindById(SlotWorld w, int itemId)
    {
        if (itemId == 0 || w.ItemData(itemId) == null || !w.HasPc) return null;
        int tab = w.TabOf(itemId);
        if (tab is < 0 or >= ItemBook.Tabs) return null;
        EquipItem best = null;
        if (w.Inventory is IList<EquipItem> list)
        {
            for (int k = 0; k < list.Count; k++)
            {
                var i = list[k];
                if (i.Id != itemId || w.TabOf(i.Id) != tab || !w.CanUse(i)) continue;
                if (best == null || i.InventorySlot < best.InventorySlot) best = i;
            }
            return best;
        }
        if (w.Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            foreach (var i in vals)
            {
                if (i.Id != itemId || w.TabOf(i.Id) != tab || !w.CanUse(i)) continue;
                if (best == null || i.InventorySlot < best.InventorySlot) best = i;
            }
            return best;
        }
        foreach (var i in w.Inventory)
        {
            if (i.Id != itemId || w.TabOf(i.Id) != tab || !w.CanUse(i)) continue;
            if (best == null || i.InventorySlot < best.InventorySlot) best = i;
        }
        return best;
    }

    /// <summary>
    /// FindItemBySkillId (inventory.cpp:570, ignoreUsability 0): an item of the skill that is not a lapenshard and can be used.
    /// The client walks its uid map (CAtlMap order); here the tabs in slot order (lowest tab, then lowest InventorySlot).
    /// </summary>
    static EquipItem FindBySkill(SlotWorld w, uint skill)
    {
        if (skill == 0 || !w.HasPc) return null;
        EquipItem best = null;
        int bestTab = int.MaxValue;
        if (w.Inventory is IList<EquipItem> list)
        {
            for (int k = 0; k < list.Count; k++)
            {
                var i = list[k];
                int tab = w.TabOf(i.Id);
                if (tab is < 0 or >= ItemBook.Tabs) continue;
                if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill || d.IsLapenshard || !w.CanUse(i)) continue;
                if (best == null || tab < bestTab || (tab == bestTab && i.InventorySlot < best.InventorySlot))
                {
                    best = i;
                    bestTab = tab;
                }
            }
            return best;
        }
        if (w.Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            foreach (var i in vals)
            {
                int tab = w.TabOf(i.Id);
                if (tab is < 0 or >= ItemBook.Tabs) continue;
                if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill || d.IsLapenshard || !w.CanUse(i)) continue;
                if (best == null || tab < bestTab || (tab == bestTab && i.InventorySlot < best.InventorySlot))
                {
                    best = i;
                    bestTab = tab;
                }
            }
            return best;
        }
        foreach (var i in w.Inventory)
        {
            int tab = w.TabOf(i.Id);
            if (tab is < 0 or >= ItemBook.Tabs) continue;
            if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill || d.IsLapenshard || !w.CanUse(i)) continue;
            if (best == null || tab < bestTab || (tab == bestTab && i.InventorySlot < best.InventorySlot))
            {
                best = i;
                bestTab = tab;
            }
        }
        return best;
    }

    /// <summary>GetItemCountBySkillId (inventory.cpp:875): the counts of the usable items of the skill; without equipment unless
    /// <paramref name="withEquipment"/> (no equip, pet or ride item); never a lapenshard.</summary>
    static int CountBySkill(SlotWorld w, uint skill, bool withEquipment)
    {
        if (skill == 0 || !w.HasPc) return 0;
        int n = 0;
        if (w.Inventory is IList<EquipItem> list)
        {
            for (int k = 0; k < list.Count; k++)
            {
                var i = list[k];
                int tab = w.TabOf(i.Id);
                if (tab is < 0 or >= ItemBook.Tabs) continue;
                if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill) continue;
                if (!withEquipment && (d.IsEquip || d.IsPetItem || d.IsRideItem)) continue;
                if (d.IsLapenshard || !w.CanUse(i)) continue;
                n += i.Amount;
            }
            return n;
        }
        if (w.Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            foreach (var i in vals)
            {
                int tab = w.TabOf(i.Id);
                if (tab is < 0 or >= ItemBook.Tabs) continue;
                if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill) continue;
                if (!withEquipment && (d.IsEquip || d.IsPetItem || d.IsRideItem)) continue;
                if (d.IsLapenshard || !w.CanUse(i)) continue;
                n += i.Amount;
            }
            return n;
        }
        foreach (var i in w.Inventory)
        {
            int tab = w.TabOf(i.Id);
            if (tab is < 0 or >= ItemBook.Tabs) continue;
            if (w.ItemData(i.Id) is not { } d || d.SkillId == 0 || d.SkillId != (int)skill) continue;
            if (!withEquipment && (d.IsEquip || d.IsPetItem || d.IsRideItem)) continue;
            if (d.IsLapenshard || !w.CanUse(i)) continue;
            n += i.Amount;
        }
        return n;
    }

    /// <summary>GetItemCount @0x141760220: a skill slot (not an item count kind) counts the skill's items; an item slot counts
    /// a stackable item, a consumable one by its skill unless the skill is an item count kind.</summary>
    public int ItemCount(bool withEquipment) => ItemCountOf(W, SkillId, ItemId, ItemUid, withEquipment);

    /// <summary>Allocation-free form of <see cref="ItemCount"/>.</summary>
    public static int ItemCountOf(SlotWorld w, uint skillId, int itemId, long itemUid, bool withEquipment)
    {
        _ = itemUid;
        bool countKind = skillId != 0 && w.Tables.GetSkillData(skillId) is { } s && s.IsItemCountKind;
        if (itemId == 0 && skillId != 0 && !countKind)
            return w.SkillItemsOff ? 0 : CountBySkill(w, skillId, withEquipment);
        var d = w.ItemData(itemId);
        if (d == null || !d.IsStackable) return 0;
        if (d.IsConsumable && !countKind) return CountBySkill(w, skillId, withEquipment);
        return w.CountById(itemId);
    }

    /// <summary>GetIconName @0x141760690 (skillslot.cpp:1192-1198): the owned item's CItem::GetIconPath, else the skill's
    /// (GetSkillIconName :1214, of the effective skill), else the item data's.</summary>
    public string IconName()
    {
        if (Item() is { } it) return W.ItemIcon?.Invoke(it) ?? W.ItemData(it.Id)?.IconPath ?? "";
        if (ItemId == 0) return Skill(EffectiveSkillId)?.Icon ?? "";
        return W.ItemData(ItemId)?.IconPath ?? "";
    }

    /// <summary>Maps a <see cref="CastGate.Why"/> refusal code (skillslot.cpp:3090-3326) to its <see cref="SlotDisableReason"/>.</summary>
    public static SlotDisableReason ClassifyCastGateReason(int why) => why switch
    {
        0 => SlotDisableReason.None,
        6 or 0xb => SlotDisableReason.NoSp,
        7 => SlotDisableReason.NoEp,
        2 or 0x22 or 0x23 => SlotDisableReason.Cooldown,
        0x14 or 0x18 => SlotDisableReason.MissingBuff,
        _ => SlotDisableReason.Locked,
    };

    /// <summary>
    /// IsDisabled @0x141760c00 (skillslot.cpp:1283-1380) classified into <see cref="SlotDisableReason"/>.
    /// <see cref="SlotDisableReason.None"/> iff <see cref="IsDisabled"/> is false.
    /// </summary>
    public SlotDisableReason DisableReason(int hotkey) => DisableReasonOf(W, SkillId, ItemId, ItemUid, hotkey);

    /// <summary>Allocation-free form of <see cref="DisableReason"/> for hot quickslot refreshes.</summary>
    public static SlotDisableReason DisableReasonOf(SlotWorld w, uint skillId, int itemId, long itemUid, int hotkey)
    {
        if (!w.HasPc) return SlotDisableReason.Locked;
        if (itemId != 0)
        {
            var it = ItemOf(w, skillId, itemId, itemUid);
            if (it == null) return w.ItemData(itemId) is { IsUgcMapOX: true } ? SlotDisableReason.None : SlotDisableReason.Locked;
            var d = w.ItemData(it.Id);
            if (!w.CanUse(it)) return SlotDisableReason.Locked;
            if (d == null || !d.IsLevelAllowed(w.Level)) return SlotDisableReason.Locked;
            return d.IsQuickSlotUsable ? SlotDisableReason.None : SlotDisableReason.Locked;
        }
        uint id = EffectiveSkillIdOf(w, skillId);
        if (id == 0) return SlotDisableReason.Locked;
        var skill = w.Tables.GetSkillData(id);
        if (skill == null) return SlotDisableReason.Locked;
        var lv = w.Jobs?.LevelData(id);
        if (lv == null) return SlotDisableReason.Locked;
        if (w.CooldownRemain(id, 1) > 0f && skill.Condition.UseCoolDownShowUI && w.RechargeRemain(skill) == 0)
            return SlotDisableReason.Cooldown;
        if (hotkey == 0 && (!w.SkillSetActive || skill.IsGms2Row) && lv.HasSequenceName) return SlotDisableReason.Locked;
        if (skill.IsItemKind)
        {
            var it = ItemOf(w, skillId, itemId, itemUid);
            if (it != null)
            {
                var d = w.ItemData(it.Id);
                if (d is { IsRideItem: true })
                {
                    if (!w.RideAllowed || ItemCountOf(w, skillId, itemId, itemUid, true) <= 0) return SlotDisableReason.Locked;
                }
                else if (d is { IsPetItem: true })
                {
                    if (w.Field is not { UsePet: true } || ItemCountOf(w, skillId, itemId, itemUid, true) <= 0) return SlotDisableReason.Locked;
                }
            }
            else if (ItemCountOf(w, skillId, itemId, itemUid, false) <= 0) return SlotDisableReason.Locked;
        }
        else
        {
            if (w.Jobs == null || !w.Jobs.IsLearned(skillId)) return SlotDisableReason.Locked;
            var castLv = CastGate.LevelData(w, id);
            if (castLv == null) return SlotDisableReason.Locked;
            return ClassifyCastGateReason(CastGate.Why(w, castLv, castAllowed: true));
        }
        if ((w.BuffSkillMask & skill.DisableBit) != 0) return SlotDisableReason.Locked;
        return w.SkillUseDisabled(id) ? SlotDisableReason.Locked : SlotDisableReason.None;
    }

    /// <summary>
    /// IsDisabled @0x141760c00 (gray): an item slot by its item; a skill slot by its data, level, cooldown with no charge left,
    /// a motion skill without a key while no skill set is on (GMS2: with one too), the ride / pet / item count of an item kind, else the learnt flag
    /// and the cast check; then the buffs' main type mask and the skill's use block.
    /// </summary>
    public bool IsDisabled(int hotkey) => DisableReason(hotkey) != SlotDisableReason.None;

    /// <summary>GetCooldownDuration @0x141760a30: an item cooldown's total, else the level's cooldown.</summary>
    public float CooldownDuration()
    {
        if (!W.HasPc) return 0;
        uint id = EffectiveSkillId;
        if (id == 0 || W.Jobs?.LevelData(id) is not { } lv) return 0;
        var (total, byItem) = W.CooldownTotal(id);
        return byItem ? total : lv.Cooldown;
    }

    /// <summary>The level data NotifyCooldownStart / NotifyCooldownEnd read (invenslot.cpp:505-513, :553-561): riding, the skill's
    /// level 1; else the job system's level data.</summary>
    static SkillLevelData NotifyLevel(SlotWorld w, SkillData skill) => w.IsRiding ? skill.GetLevelData(1) : w.Jobs?.LevelData(skill.Id);

    /// <summary>GetCooldownGroupFromKey: the group in the key's high word.</summary>
    static uint GroupOfKey(ulong key) => (uint)(key >> 32);

    /// <summary>The key is this skill's cooldown key, or in its cooldown group (invenslot.cpp:517-520, :564-567).</summary>
    static bool KeyMatches(SkillData skill, ulong key) =>
        (GroupOfKey(key) != 0 && GroupOfKey(key) == skill.CooldownGroupId) || (key != 0 && key == skill.CooldownKey);

    /// <summary>
    /// NotifyCooldownStart @0x141404ce0 (invenslot.cpp:493): a cooldown started on <paramref name="key"/>. True when the slot's skill
    /// shows it (the row's useCoolDownShowUI, the key the skill's or its group's, time left): the slot's onCooldownStart(remain,
    /// total) then runs with <paramref name="remain"/> and <paramref name="total"/> (an item cooldown's total, else the level's).
    /// </summary>
    public bool NotifyCooldownStart(ulong key, out float remain, out float total) =>
        NotifyCooldownStart(W, EffectiveSkillId, key, out remain, out total);

    /// <summary>NotifyCooldownStart for the skill id the caller holds: the quick slot's effective skill, the bag slot's item skill
    /// (InvenSlot::vfunc_23 passes FUN_1414058f0, the item's skill id, invenslot.cpp:1666).</summary>
    public static bool NotifyCooldownStart(SlotWorld w, uint id, ulong key, out float remain, out float total)
    {
        remain = total = 0;
        if (id == 0 || !w.HasPc || w.Tables.GetSkillData(id) is not { } skill || NotifyLevel(w, skill) is not { } lv) return false;
        if (!skill.Condition.UseCoolDownShowUI || !KeyMatches(skill, key)) return false;
        remain = w.CooldownRemain(id, 1);
        if (!(0f < remain)) return false;
        var (t, byItem) = w.CooldownTotal(id);
        total = byItem ? t : lv.Cooldown;
        return true;
    }

    /// <summary>
    /// NotifyCooldownEnd @0x1414050c0 (invenslot.cpp:541): a cooldown ended on <paramref name="key"/>. True when the slot's skill
    /// has no time left on it (feature 0xca on lets a skill without useCoolDownShowUI through): the slot's onCooldownEnd runs.
    /// </summary>
    public bool NotifyCooldownEnd(ulong key) => NotifyCooldownEnd(W, EffectiveSkillId, key);

    /// <summary>NotifyCooldownEnd for the skill id the caller holds (see NotifyCooldownStart).</summary>
    public static bool NotifyCooldownEnd(SlotWorld w, uint id, ulong key)
    {
        if (id == 0 || !w.HasPc || w.Tables.GetSkillData(id) is not { } skill || NotifyLevel(w, skill) == null) return false;
        if (!w.IsFeatureEnabled(0xca) && !skill.Condition.UseCoolDownShowUI) return false;
        return KeyMatches(skill, key) && w.CooldownRemain(id, 1) <= 0f;
    }

    /// <summary>
    /// ASSlot::FUN_1409c2af0 @0x1409c2af0 (asitemslot.cpp:1032) for a bag item whose data names <paramref name="skillId"/>: the time
    /// left of the item skill (CSkillSystem::FUN_141765fe0(skill, 0), by its group too) and the level's own cooldown as the total;
    /// null when the row, its level or the player is missing or the row's cooldown flag (+0x17c, useCoolDownShowUI) is off.
    /// </summary>
    public static (float Remain, float Total)? ItemSlotCooldown(SlotWorld w, uint skillId)
    {
        if (skillId == 0 || !w.HasPc || w.Tables.GetSkillData(skillId) is not { } skill || NotifyLevel(w, skill) is not { } lv) return null;
        if (!skill.Condition.UseCoolDownShowUI) return null;
        return (w.CooldownRemain(skillId, 0), lv.Cooldown);
    }

    /// <summary>FUN_141760b90: the cooldown left.</summary>
    public float CooldownRemain()
    {
        if (!W.HasPc) return 0;
        uint id = EffectiveSkillId;
        return id == 0 ? 0 : W.CooldownRemain(id, 1);
    }

    /// <summary>GetRechargeMaxCount @0x1417604f0 / GetRechargeRemainingCount @0x1417603f0.</summary>
    public int RechargeMax => Skill(EffectiveSkillId) is { } s ? (int)s.RechargeMaxCount : 0;
    public int RechargeRemaining => RechargeRemainingOf(W, SkillId);

    /// <summary>Allocation-free form of <see cref="RechargeRemaining"/>.</summary>
    public static int RechargeRemainingOf(SlotWorld w, uint skillId) =>
        w.HasPc && w.Tables.GetSkillData(EffectiveSkillIdOf(w, skillId)) is { RechargeMaxCount: > 0 } s ? w.RechargeRemain(s) : 0;

    /// <summary>IsPetItem @0x141760190: the slot item id's data.</summary>
    public bool IsPetItem => W.ItemData(ItemId) is { IsPetItem: true };
    /// <summary>IsPcBangItem @0x141760590 / FUN_141760610 (VIP): of the found item.</summary>
    public bool IsPcBangItem => Item() is { } it && W.ItemData(it.Id) is { PCBang: true };
    public bool IsVipItem => Item() is { } it && W.ItemData(it.Id) is { Vip: true };

    /// <summary>FUN_141275260(0xe6, 1, 1): the notice of a clicked item slot whose item is gone.</summary>
    public const int ItemGoneNotice = 0xe6;
    /// <summary>The ShowSystemNotice text keys of the click (GetStringCommonByKey).</summary>
    public const string NotEnoughLevelKey = "s_err_not_enough_level", InvalidShortkeyKey = "s_err_invalid_shortkey_code";

    /// <summary>
    /// SkillSlot::vfunc_13 @0x14175cdd0 (skillslot.cpp:399), the click to use, with the slot's key (GetHotkey(0)):
    /// - the slot's item (vfunc_25, <see cref="Item"/>): none while the slot holds an item id and uid: notice 0xe6, stop; an item
    ///   the PC's level cannot use (CItem::CanUseAtLevel, <see cref="ItemData.IsLevelAllowed"/>): s_err_not_enough_level, stop;
    /// - a key: WorldService::FUN_141bc9fd0(key) (worldservice_1.cpp:724) queues that key as pressed (<see cref="SlotClickKind.Press"/>);
    /// - no key: the effective skill's row and a PC are needed; without a skill set, the job's level data (JobSystemCli vfunc_1)
    ///   is needed and a level with a sequence gives s_err_invalid_shortkey_code; then FUN_14092f4e0 of the slot's own skill id
    ///   (<see cref="SlotClickKind.Cast"/>, <see cref="QuickSlotEdit.UseSkillById"/>).
    /// The slot is pushed again after (vfunc_10); the icon tween before it (FUN_14175f200) is MainPlayerInfoController.UseSlot's.
    /// </summary>
    public SlotClick Click(int hotkey)
    {
        var item = Item();
        if (item == null)
        {
            if (ItemId != 0 && ItemUid != 0) return new(SlotClickKind.Notice, ItemGoneNotice);
        }
        else if (W.HasPc && W.ItemData(item.Id) is { } d && !d.IsLevelAllowed(W.Level))
            return new(SlotClickKind.NoticeText, 0, NotEnoughLevelKey);
        if (hotkey != 0) return new(SlotClickKind.Press, hotkey);
        uint skill = EffectiveSkillId;
        if (Skill(skill) == null || !W.HasPc) return default;
        if (!W.SkillSetActive)
        {
            if (W.Jobs?.LevelData(skill) is not { } lv) return default;
            if (lv.HasSequenceName) return new(SlotClickKind.NoticeText, 0, InvalidShortkeyKey);
        }
        return new(SlotClickKind.Cast, (int)SkillId);
    }
}

/// <summary>What a quick slot click does (<see cref="SkillSlotState.Click"/>).</summary>
public enum SlotClickKind { None, Notice, NoticeText, Press, Cast }

/// <summary>A quick slot click: a notice id, a notice text key, the key to press, or the skill to use.</summary>
public readonly record struct SlotClick(SlotClickKind Kind, int Value = 0, string TextKey = null);
