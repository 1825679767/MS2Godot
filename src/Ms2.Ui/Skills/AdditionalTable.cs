using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Ui.Skills;

/// <summary>
/// One &lt;level&gt; of an additional effect (AdditionalLevelData::Load @0x140172a30, commonfiles/additionalactionadditional.cpp:1045):
/// the parts the buff strip and its tooltip read.
/// </summary>
public sealed class AdditionalLevelData
{
    public ushort Level;
    public string StringParam = "";
    /// <summary>&lt;Basic durationTick keepCondition&gt;.</summary>
    public uint DurationTick;
    public int KeepCondition;
    /// <summary>&lt;Basic costumeSetID&gt; (m_nCostumeSetID, additionalactionadditional.cpp:1077; 0 without it): the
    /// <see cref="CostumeSetTable"/> row a PC wears on layer 4 while the effect is on (<see cref="CostumeManager"/>,
    /// AdditionalCliList::Add/Remove, additionalcli_2.cpp:203-204, :253-254).</summary>
    public uint CostumeSetId;
    /// <summary>&lt;Basic skillSetID&gt; (m_nSkillSetID, additionalactionadditional.cpp:1076; 0 without it): the
    /// <see cref="SkillSetTable"/> row on the own PC's quick slots while the effect is held (<see cref="BuffSkillSets"/>).</summary>
    public int SkillSetId;
    /// <summary>&lt;Motion soundPitch&gt; (m_motion.m_nSoundPitch, additionalactionadditional.cpp:1106; 0 without it): see
    /// <see cref="AdditionalBuffList.SoundPitch"/>.</summary>
    public int SoundPitch;
    /// <summary>&lt;Basic coolDownTime&gt; (m_fCoolDownTime, additionalactionadditional.cpp:1069; 0 without it).</summary>
    public float CoolDownTime;
    /// <summary>&lt;Basic maxBuffCount&gt; (m_nMaxBuffCount, additionalactionadditional.cpp:1063; 1 without it, :854): the
    /// overlap cap AdditionalCustomCli's ctor (additionalcli_1.cpp:710) clamps its count to.</summary>
    public uint MaxBuffCount = 1;
    /// <summary>&lt;Basic tailEffect&gt; (m_nTailEffect, additionalactionadditional.cpp:1087): the Table/tailEffect.xml row a
    /// PC holding the effect trails (PC::AddAdditionalTailEffect @0x141663ef0, additionalcli_2.cpp:205); 0 for none.</summary>
    public int TailEffect;
    /// <summary>&lt;Basic eventBuffType&gt; (m_nEventBuffType, :1053): 3 marks the adventure level's current ability
    /// (CAdventureLevelTableHelper::FindCurrent).</summary>
    public uint EventBuffType;
    /// <summary>&lt;Basic group&gt; (m_nGroup, additionalactionadditional.cpp:1052; GetGroup :907): the effect group
    /// AdditionalCliList::HasEnabledInGroup (additionalcli_2.cpp:1056) asks; 0 without it.</summary>
    public int Group;
    /// <summary>&lt;Basic pvpOnOff&gt; (m_bPvpOnOff +0x64, :1066): AdditionalCliList::FUN_140972a00 (additionalcli_2.cpp:1081)
    /// sets the list's pvp on/off from any enabled, unsuspended effect with it.</summary>
    public bool PvpOnOff;
    /// <summary>&lt;Basic forceApplyTarget&gt; (m_nForceApplyTarget, :1074): the target filter bits FUN_140972a00
    /// (additionalcli_2.cpp:1096) ORs into the list's GetForceApplyTarget.</summary>
    public int ForceApplyTarget;
    /// <summary>&lt;Basic disableRevivalHere&gt; (m_bDisableRevivalHere +0x6b, additionalactionadditional.cpp:1079):
    /// FUN_140972a00 (additionalcli_2.cpp:1100) sets the list's IsDisableRevivalHere from any enabled, unsuspended effect with it.</summary>
    public bool DisableRevivalHere;
    /// <summary>&lt;Basic itemSlotDisable&gt; (m_nItemSlotDisable, additionalactionadditional.cpp:1086): an equip slot (the item's
    /// CItem::FUN_140527a20 slot) whose item the effect turns off: FUN_140972a00 (additionalcli_2.cpp:1105-1106) keeps the last
    /// enabled, unsuspended effect's as the list's, which IsItemSlotDisabled (:439-444) asks; 0 for none.</summary>
    public uint ItemSlotDisable;
    /// <summary>&lt;Motion hide&gt; (m_motion.m_nHide, :1100): FUN_140972a00 (additionalcli_2.cpp:1072) sets the list's
    /// IsHidden from any enabled, unsuspended effect with it.</summary>
    public int Hide;
    /// <summary>&lt;Motion alphaBlending&gt; (m_motion.m_fAlphaBlending, additionalactionadditional.cpp:1102; 1 without it, :852):
    /// FUN_140972a00 (additionalcli_2.cpp:1069) keeps the last one that is not 1 of the enabled, unsuspended effects as the
    /// list's body alpha (<see cref="AdditionalBuffList.ComputeAlphaBlending"/>).</summary>
    public float AlphaBlending = 1f;
    /// <summary>&lt;Motion scale&gt; (m_motion.m_fScale, additionalactionadditional.cpp:1100s; 0 without it): the body grows by
    /// scale per overlap count (<see cref="AdditionalBuffList.GetScaleMultiplier"/>, additionalcli_2.cpp:475-486).</summary>
    public float Scale;
    /// <summary>&lt;Motion superArmor superArmorApplyFieldType&gt; (m_motion.m_nSuperArmor, m_eSuperArmorApplyFieldType,
    /// additionalactionadditional.cpp:1112-1113): FUN_140972a00 (additionalcli_2.cpp:1077) keeps the largest that
    /// FUN_1409726e0 lets count in the field as the list's super armor.</summary>
    public uint SuperArmor;
    public int SuperArmorApplyFieldType;
    /// <summary>&lt;Motion stun stunAnimation&gt; (m_motion.m_nStun, m_strStunAnimation, additionalactionadditional.cpp:1103-1104):
    /// AdditionalCliList::FUN_1409713b0 (additionalcli_2.cpp:786-833) enters StateStun each frame for the first enabled effect
    /// with a stun; 99 plays the stun animation.</summary>
    public uint Stun;
    public string StunAnimation = "";
    /// <summary>&lt;Motion confusionMove&gt; (m_motion.m_nConfusionMove, additionalactionadditional.cpp:1105): AdditionalCliList::FUN_140972a00
    /// (additionalcli_2.cpp:1094-1095) sets the list's FUN_140970a40 from any enabled, unsuspended effect with it, and the own
    /// player's move reads (Unk_PCMove, unit_141682f80.cpp:342-350, :417-418, :486-488) turn the move direction around.</summary>
    public int ConfusionMove;
    /// <summary>&lt;Motion noFly&gt; (m_motion.m_nNoFly, additionalactionadditional.cpp:1111): FUN_140972a00 (additionalcli_2.cpp:1073-1074)
    /// sets the list's FUN_140970a00 from any enabled, unsuspended effect with it; MyPC::FUN_141525580 then refuses a glide skill
    /// (mypc.cpp:2472) and StateGlide::vfunc_3 leaves the glide (stateglide.cpp:183).</summary>
    public int NoFly;
    /// <summary>&lt;Motion skillUseDisable skillUseDisableIDs&gt; (m_motion.m_nSkillUseDisable, m_setSkillUseDisableIDs,
    /// additionalactionadditional.cpp:1114, :1116): a mask of skill main types (bit 1 &lt;&lt; mainType) and a set of skill ids
    /// (XmlTokenList, distinct and ascending; null without the attribute) the effect forbids. FUN_140972a00
    /// (additionalcli_2.cpp:1086-1091) ORs the masks and joins the sets of the enabled, unsuspended effects.</summary>
    public uint SkillUseDisable;
    public uint[] SkillUseDisableIds;
    /// <summary>&lt;Motion fixedZRotation&gt; (m_motion.m_fFixedZRotation +0xc0, additionalactionadditional.cpp:1115; GMS2's
    /// MotionProperty, which also writes useFixedZRotation="1", an attribute the KMS reader does not read): the yaw in degrees
    /// FUN_140972a00 (additionalcli_2.cpp:1098-1099) takes as the list's fixed z rotation when it is above 0; 0 for none.</summary>
    public float FixedZRotation;
    /// <summary>&lt;Motion startEffect keepEffect stopEffect invokeEffect&gt; (m_motion.m_strStartEffect ... m_strInvokeEffect,
    /// additionalactionadditional.cpp:1095-1098): the effect xmls AdditionalCli plays on its owner (PlayStartEffect,
    /// PlayKeepEffect, PlayStopEffect, PlayInvokeEffect, additionalcli_1.cpp); empty for none.</summary>
    public string StartEffect = "", KeepEffect = "", StopEffect = "", InvokeEffect = "";
    /// <summary>&lt;Condition allowBattleRidingState&gt; (m_bAllowBattleRidingState, LoadCondition @0x1401757f0): the effect stays on a battle mount
    /// (AdditionalCli::Update suspends it otherwise).</summary>
    public bool AllowBattleRidingState;
    /// <summary>&lt;Basic immediateActiveRequireSkill&gt; (m_bImmediateActiveRequireSkill +0x6c,
    /// additionalactionadditional.cpp:1085): on the own player AdditionalCli::FUN_14096db40 (additionalcli_1.cpp:674) disables
    /// the effect once the player is not using one of <see cref="UsedSkillIds"/>.</summary>
    public bool ImmediateActiveRequireSkill;
    /// <summary>&lt;Condition usedSkillIDs&gt; (m_setUsedSkillIDs, LoadCondition, XmlTokenList at
    /// additionalactionadditional.cpp:1591): the skills, distinct and ascending; null without the attribute. The GMS2 files
    /// list them as &lt;beginCondition&gt;&lt;requireSkillCodes code&gt; children instead.</summary>
    public uint[] UsedSkillIds;
    /// <summary>&lt;Motion IgnoreOptimalHideStartEffect&gt; (m_motion.m_bIgnoreOptimalHideStartEffect, :1099): every one of the
    /// effects above is inserted with it (the query's m_b31).</summary>
    public bool IgnoreOptimalHideStartEffect;
    /// <summary>&lt;Basic invokeEvent&gt; (m_nInvokeEvent, :1062): the event AdditionalCliList::PlayInvokeEffectsByEvent
    /// (additionalcli_2.cpp:311) plays the invoke effect on: 1 a hit, 0 a dot tick.</summary>
    public int InvokeEvent;
    /// <summary>&lt;Motion&gt;&lt;OverlapKeepEffectProperty&gt; (m_motion.m_overlapKeepEffect, LoadOverlapKeepEffect @0x140175320,
    /// :1499); null without one.</summary>
    public OverlapKeepEffects OverlapKeep;

    /// <summary>HasOverlapKeepEffect @0x140175220 (:1464): the overlap property has a keep row.</summary>
    public bool HasOverlapKeepEffect => OverlapKeep is { Keep.Length: > 0 };
    /// <summary>&lt;Defensive invincible&gt; (m_nInvincible +0x29c, additionalactionadditional.cpp:1256): AdditionalCliList::FUN_140972a00
    /// (additionalcli_2.cpp:1075) takes the list's GetInvincible from it.</summary>
    public int Invincible;
    /// <summary>&lt;DotDamage soundMaterial&gt; (m_dotDamage.m_nSoundMaterial +0x18, additionalactionadditional.cpp:1284,
    /// additionalactionadditional.h:351-364; GMS2's DotDamageProperty): the attack material of the hit sound a dot tick of this
    /// effect plays on its target (PC::vfunc_34, pc.cpp:990-998; CNpc::vfunc_34, unit_14108e1e0_npcactorandvibrate.cpp:1908);
    /// 0 for none.</summary>
    public int DotSoundMaterial;
    /// <summary>&lt;Offensive hitImmuneBreak&gt; (m_nHitImmuneBreak +0x298, additionalactionadditional.h:615; GMS2's
    /// OffensiveProperty): CDotDamageRecord::vfunc_1 (skillrecord.cpp:650-659) reads it from the hit object's buff of the dot,
    /// and PC::vfunc_34 (pc.cpp:980) puts the PC in StateHit when it is above 0; 0 for none.</summary>
    public int HitImmuneBreak;
    /// <summary>&lt;SpecialEffect type probability values&gt; (m_specialEffect, :1349-1353; Clear @0x140192c40 makes the
    /// probability 1): the kind CSpecialEffectFunctionManager runs (4 CSEReduceSkillGroupCooltime), the chance against
    /// FUN_140768090's roll and the values' attributes (SpecialEffectProperty::Parse @0x140192ce0, CXmlData::ParseValues
    /// @0x14092c400: the attributes of the one element the string holds; null without values).</summary>
    public int SpecialEffectType;
    public float SpecialEffectProbability = 1f;
    public Dictionary<string, string> SpecialEffectValues;
    /// <summary>&lt;InvokeEffect skillID skillGroupID effectID effectGroupID types values rates&gt; (m_invokeEffect, :1335-1344;
    /// the lists split at ',' by XmlTokenList): the stat options the effect adds to a skill, a skill group, an effect or an
    /// effect group; the lists are null when absent.</summary>
    public uint InvokeSkillId, InvokeSkillGroupId, InvokeEffectId, InvokeEffectGroupId;
    public int[] InvokeTypes, InvokeValues;
    public float[] InvokeRates;
    /// <summary>
    /// &lt;SpecialAbility&gt;&lt;v type value/&gt; (m_status.m_mapSA, :1227-1250): per &lt;v&gt; its type by name
    /// (XmlValueByName, GetSATypeByName @0x14081d2f0); an unknown name or a type whose SpecialAbilityInfo value type is 0
    /// (m_bAllowAdditional) is skipped, a value of 0 is not stored and a later row of the same type replaces the earlier one.
    /// Null when the level has none.
    /// </summary>
    public Dictionary<int, int> SpecialAbilities;

    /// <summary>InvokeEffectProperty::FUN_140192ac0 @0x140192ac0 (additionalactionadditional.cpp:1924): a target and the three
    /// lists not empty.</summary>
    public bool HasInvokeEffect =>
        (InvokeSkillId != 0 || InvokeEffectId != 0 || InvokeSkillGroupId != 0 || InvokeEffectGroupId != 0)
        && InvokeTypes is { Length: > 0 } && InvokeValues is { Length: > 0 } && InvokeRates is { Length: > 0 };
    /// <summary>&lt;UI iconOnOff&gt; (m_eIconOnOff: 0 off, 1 on (the default), 2 only for one's own buffs), icon, priority,
    /// isHideCooltime.</summary>
    public int IconOnOff = 1;
    public string Icon = "";
    /// <summary>&lt;UI iconBalloonOnOff&gt; (m_bIconBalloonOnOff, additionalactionadditional.cpp:1320): the icon shows over the
    /// owner's head too (AddBuffUI's UIBuffBalloon).</summary>
    public bool IconBalloonOnOff;
    public int Priority;
    public bool IsHideCooltime;
    /// <summary>&lt;UI visibleItemOption&gt; (m_bVisibleItemOption, additionalactionadditional.cpp:1324, true by default: UIProperty::Clear,
    /// additionalactionadditional.h:255): IsVisibleItemOption @0x140175300, whether an item that carries the effect lists it in
    /// its tooltip.</summary>
    public bool VisibleItemOption = true;
    /// <summary>&lt;UI infinitySP&gt; (m_ui.m_bInfinitySP, additionalactionadditional.cpp:1324; IsInfinitySP @0x1401752e0): while an
    /// effect of the level is held, the own SP bar shows its infinity mark (AdditionalCliList::UpdateInfinitySP).</summary>
    public bool InfinitySp;
    /// <summary>&lt;Consume spRate spConsumeChangeHpRate&gt; (m_consume, additionalactionadditional.cpp:1297-1302): the level's
    /// share of the owner's skill SP cost rate (CSkillSystem::FUN_14176b960) and of the rate that makes HP changes refresh the
    /// slots (UIMainPlayerInfo::vfunc_oa0_3). Its hpRate is summed by the client too but read nowhere
    /// (ApplyConsumeRate @0x140970f00 has no callers), so it is not kept.</summary>
    public float ConsumeSpRate, ConsumeSpChangeHpRate;
    /// <summary>The effect the level belongs to (AdditionalLevelData(AdditionalData*)).</summary>
    public AdditionalData Parent;
    /// <summary>&lt;Basic attackPossibleSkillIDs&gt; (m_setAttackPossibleSkillIDs +0x88, a std::set, read by XmlTokenList at
    /// additionalactionadditional.cpp:1082): the skills the effect lets the player use, in the set's order (ascending as
    /// unsigned); null without the attribute. UILapenshardShieldBar::OpenShieldBar names the first in its reward message.</summary>
    public uint[] AttackPossibleSkillIds;
    /// <summary>The level's &lt;Additional&gt; rows, pair by pair (m_vAdditional, additionalactionadditional.cpp:1366-1373;
    /// AdditionalActionAdditional::Load :589: the "skillID" and "level" lists), 0 ids left out: SkillDataTableCli::PreloadAdditional
    /// (@0x140aaf190, skilldatatablecli.cpp:222-231) preloads each but the effect's own id. The GMS2 additionaleffect files write
    /// them as &lt;conditionSkill&gt;. INFERRED from the data (the GMS2 exe's reader is not decompiled): all 3456 such rows name an
    /// additionaleffect file, and the KMS rows never have the element.</summary>
    public (uint Id, ushort Level)[] Additionals = Array.Empty<(uint, ushort)>();
    /// <summary>The level's &lt;Skill&gt; rows (m_vSkill, additionalactionadditional.cpp:1374-1380; AdditionalActionSkill::Load
    /// :670: "skillID" and "level"), 0 ids left out: PreloadAdditional queues each skill's own preload (skilldatatablecli.cpp:215-221).
    /// The GMS2 additionaleffect files write them as &lt;splashSkill&gt; (INFERRED as above: 1083 of 1110 rows name a skill file).</summary>
    public (uint Id, ushort Level)[] Skills = Array.Empty<(uint, ushort)>();

    static (uint, ushort)[] ChainRows(XElement e, string kms, string gms2)
    {
        List<(uint, ushort)> rows = null;
        foreach (var r in e.Elements(kms).Concat(e.Elements(gms2)))
        {
            var ids = ((string)r.Attribute("skillID") ?? "").Split(',');
            var levels = ((string)r.Attribute("level") ?? "").Split(',');
            for (int i = 0; i < ids.Length; i++)
                if (uint.TryParse(ids[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) && id != 0)
                    (rows ??= new()).Add((id, i < levels.Length && ushort.TryParse(levels[i].Trim(), NumberStyles.None,
                        CultureInfo.InvariantCulture, out ushort lv) ? lv : (ushort)1));
        }
        return rows?.ToArray() ?? Array.Empty<(uint, ushort)>();
    }

    /// <summary>&lt;Shield hpValue hpByTargetMaxHP uiType uiTypeValue&gt; (m_shield +0x2a0, ShieldProperty,
    /// additionalactionadditional.h:451-471, read at additionalactionadditional.cpp:1326-1333): the shield's fixed hp, its share of
    /// the target's max hp, the UI kind (m_eUIType, 0 none; nonzero makes it the list's shield, AdditionalCliList::Add
    /// additionalcli_2.cpp:223) and the UI value (+0x2b0: the skill UILapenshardShieldBar binds, uiupperhpbar.cpp:336).</summary>
    public long ShieldHpValue;
    public float ShieldHpByTargetMaxHp;
    public int ShieldUiType;
    public uint ShieldUiTypeValue;

    /// <summary>&lt;Recovery showUIText RecoveryRate hpValue hpRate spValue spRate epValue epRate disableCriticalRecovery&gt; (m_recovery,
    /// additionalactionadditional.cpp:1257-1268): what the effect heals; a potion's skill refuses at a full pool (CSkillSystem
    /// skillslot.cpp:3061-3081). The server heals; the client keeps the whole row, the show-text flag (true until the row says
    /// otherwise, RecoveryProperty constructor additionalactionadditional.h:435), the rate that applies to every pool, and the
    /// no-critical flag.</summary>
    public long RecoveryHpValue, RecoverySpValue, RecoveryEpValue;
    public float RecoveryHpRate, RecoverySpRate, RecoveryEpRate;
    public bool RecoveryShowUiText = true;
    public float RecoveryRate;
    public bool RecoveryDisableCriticalRecovery;
    /// <summary>&lt;Basic intervalTick dotCondition&gt; (:1056, :1061): the two fields IsRecovery gates on.</summary>
    public uint IntervalTick;
    public int DotCondition;
    /// <summary>AdditionalLevelData::IsRecovery (@0x140174f20): a damage-over-time effect (dotCondition) needs an interval, then any
    /// positive recovery number counts.</summary>
    public bool IsRecovery => !(DotCondition != 0 && IntervalTick < 1)
        && (RecoveryRate > 0 || RecoveryHpRate > 0 || RecoveryHpValue > 0 || RecoverySpRate > 0 || RecoverySpValue > 0 || RecoveryEpRate > 0 || RecoveryEpValue > 0);
    /// <summary>The pool tests of skillslot.cpp:3061-3076: a value or a rate set.</summary>
    public bool RecoversHp => RecoveryHpValue != 0 || RecoveryHpRate != 0f;
    public bool RecoversSp => RecoverySpValue != 0 || RecoverySpRate != 0f;
    public bool RecoversEp => RecoveryEpValue != 0 || RecoveryEpRate != 0f;

    /// <summary>The shield test of AddBuffUI, RemoveBuffUI (additionalcli_2.cpp:1253, :1281) and AdditionalCli::UpdateShieldBar
    /// (additionalcli_1.cpp:589): a share of the target's max hp above 0 or an hp value above 0.</summary>
    public bool HasShieldGauge => ShieldHpByTargetMaxHp > 0f || ShieldHpValue > 0;

    /// <summary>IsKeepCondition99 @0x140175250 (:1472).</summary>
    public bool IsKeepCondition99 => KeepCondition == 99;
    /// <summary>IsHideBuffIcon @0x140175290 (:1478): keep condition 99 or isHideCooltime.</summary>
    public bool IsHideBuffIcon => IsKeepCondition99 || IsHideCooltime;
    /// <summary>The effect is a buff (AdditionalData::IsDebuff is false).</summary>
    public bool IsBuff => Parent?.IsDebuff != true;

    /// <summary>UIProperty::FUN_1401927c0 (:1896): the icon shows unless iconOnOff is 0, or 2 and <paramref name="mine"/> is
    /// false, or there is no icon.</summary>
    public bool ShowIcon(bool mine) => IconOnOff != 0 && !(IconOnOff == 2 && !mine) && Icon.Length > 0;

    /// <param name="saType">The special ability of a &lt;SpecialAbility&gt; type name, 0 for an unknown one or one not allowed
    /// here; null = no special abilities are read.</param>
    public static AdditionalLevelData Load(XElement e, AdditionalData parent, Func<string, int> saType = null)
    {
        var lv = new AdditionalLevelData
        {
            Level = (ushort)Xml.Int(e, "level"),
            StringParam = (string)e.Attribute("stringParam") ?? "",
            Parent = parent,
        };
        if (e.Element("Basic") is { } basic)
        {
            lv.DurationTick = Xml.UInt(basic, "durationTick");
            lv.KeepCondition = Xml.Int(basic, "keepCondition");
            lv.IntervalTick = Xml.UInt(basic, "intervalTick");
            lv.DotCondition = Xml.Int(basic, "dotCondition");
            lv.CoolDownTime = Xml.Float(basic, "coolDownTime");
            lv.CostumeSetId = Xml.UInt(basic, "costumeSetID");
            lv.SkillSetId = Xml.Int(basic, "skillSetID");
            if (basic.Attribute("maxBuffCount") != null) lv.MaxBuffCount = Xml.UInt(basic, "maxBuffCount");
            lv.TailEffect = Xml.Int(basic, "tailEffect");
            lv.EventBuffType = Xml.UInt(basic, "eventBuffType");
            lv.Group = Xml.Int(basic, "group");
            lv.InvokeEvent = Xml.Int(basic, "invokeEvent");
            lv.PvpOnOff = Xml.Bool(basic, "pvpOnOff");
            lv.ForceApplyTarget = Xml.Int(basic, "forceApplyTarget");
            lv.DisableRevivalHere = Xml.Bool(basic, "disableRevivalHere");
            lv.ItemSlotDisable = Xml.UInt(basic, "itemSlotDisable");
            lv.AttackPossibleSkillIds = TokenSet((string)basic.Attribute("attackPossibleSkillIDs"));
            lv.ImmediateActiveRequireSkill = Xml.Bool(basic, "immediateActiveRequireSkill");
        }
        if (e.Element("Condition") is { } condition)
        {
            lv.AllowBattleRidingState = Xml.Bool(condition, "allowBattleRidingState");
            lv.UsedSkillIds = TokenSet((string)condition.Attribute("usedSkillIDs"));
        }
        else if (e.Element("beginCondition") is { } gms2Condition)
        {
            lv.AllowBattleRidingState = Xml.Bool(gms2Condition, "allowBattleRidingState");
            lv.UsedSkillIds = Gms2RequireSkills(gms2Condition);
        }
        if (e.Element("Motion") is { } motion)
        {
            lv.Hide = Xml.Int(motion, "hide");
            lv.Scale = Xml.Float(motion, "scale");
            if (motion.Attribute("alphaBlending") != null) lv.AlphaBlending = Xml.Float(motion, "alphaBlending");
            lv.SuperArmor = Xml.UInt(motion, "superArmor");
            lv.SuperArmorApplyFieldType = Xml.Int(motion, "superArmorApplyFieldType");
            lv.SoundPitch = Xml.Int(motion, "soundPitch");
            lv.Stun = Xml.UInt(motion, "stun");
            lv.StunAnimation = (string)motion.Attribute("stunAnimation") ?? "";
            lv.ConfusionMove = Xml.Int(motion, "confusionMove");
            lv.NoFly = Xml.Int(motion, "noFly");
            lv.SkillUseDisable = Xml.UInt(motion, "skillUseDisable");
            lv.SkillUseDisableIds = TokenSet((string)motion.Attribute("skillUseDisableIDs"));
            lv.FixedZRotation = Xml.Float(motion, "fixedZRotation");
            lv.StartEffect = (string)motion.Attribute("startEffect") ?? "";
            lv.KeepEffect = (string)motion.Attribute("keepEffect") ?? "";
            lv.StopEffect = (string)motion.Attribute("stopEffect") ?? "";
            lv.InvokeEffect = (string)motion.Attribute("invokeEffect") ?? "";
            lv.IgnoreOptimalHideStartEffect = Xml.Bool(motion, "IgnoreOptimalHideStartEffect");
            lv.OverlapKeep = OverlapKeepEffects.Load(motion.Element("OverlapKeepEffectProperty"));
        }
        if (e.Element("Defensive") is { } defensive) lv.Invincible = Xml.Int(defensive, "invincible");
        if (e.Element("DotDamage") is { } dot) lv.DotSoundMaterial = Xml.Int(dot, "soundMaterial");
        if (e.Element("Offensive") is { } offensive) lv.HitImmuneBreak = Xml.Int(offensive, "hitImmuneBreak");
        if (e.Element("InvokeEffect") is { } invoke)
        {
            lv.InvokeSkillId = Xml.UInt(invoke, "skillID");
            lv.InvokeSkillGroupId = Xml.UInt(invoke, "skillGroupID");
            lv.InvokeEffectId = Xml.UInt(invoke, "effectID");
            lv.InvokeEffectGroupId = Xml.UInt(invoke, "effectGroupID");
            lv.InvokeTypes = TokenInts((string)invoke.Attribute("types"));
            lv.InvokeValues = TokenInts((string)invoke.Attribute("values"));
            lv.InvokeRates = TokenFloats((string)invoke.Attribute("rates"));
        }
        if (saType != null && e.Element("SpecialAbility") is { } sa)
            foreach (var v in sa.Elements("v"))
            {
                int type = saType((string)v.Attribute("type") ?? "");
                if (type == 0) continue;
                int value = Xml.Int(v, "value");
                if (value != 0) (lv.SpecialAbilities ??= new Dictionary<int, int>())[type] = value;
            }
        if (e.Element("SpecialEffect") is { } special)
        {
            lv.SpecialEffectType = Xml.Int(special, "type");
            if (special.Attribute("probability") != null) lv.SpecialEffectProbability = Xml.Float(special, "probability");
            lv.SpecialEffectValues = ParseValues((string)special.Attribute("values"));
        }
        if (e.Element("Recovery") is { } rec)
        {
            lv.RecoveryHpValue = Xml.Long(rec, "hpValue"); lv.RecoveryHpRate = Xml.Float(rec, "hpRate");
            lv.RecoverySpValue = Xml.Long(rec, "spValue"); lv.RecoverySpRate = Xml.Float(rec, "spRate");
            lv.RecoveryEpValue = Xml.Long(rec, "epValue"); lv.RecoveryEpRate = Xml.Float(rec, "epRate");
            lv.RecoveryShowUiText = Xml.GetBool(rec, "showUIText", true); lv.RecoveryRate = Xml.Float(rec, "RecoveryRate");
            lv.RecoveryDisableCriticalRecovery = Xml.GetBool(rec, "disableCriticalRecovery", false);
        }
        if (e.Element("Shield") is { } shield)
        {
            lv.ShieldHpValue = Xml.Long(shield, "hpValue");
            lv.ShieldHpByTargetMaxHp = Xml.Float(shield, "hpByTargetMaxHP");
            lv.ShieldUiType = Xml.Int(shield, "uiType");
            lv.ShieldUiTypeValue = Xml.UInt(shield, "uiTypeValue");
        }
        if (e.Element("UI") is { } ui)
        {
            if (ui.Attribute("iconOnOff") != null) lv.IconOnOff = Xml.Int(ui, "iconOnOff");
            lv.IconBalloonOnOff = Xml.Bool(ui, "iconBalloonOnOff");
            lv.IsHideCooltime = Xml.Bool(ui, "isHideCooltime");
            lv.Priority = Xml.Int(ui, "priority");
            lv.VisibleItemOption = Xml.GetBool(ui, "visibleItemOption", true);     // XmlGetAttr(bool&): QueryBoolAttribute, kept when missing
            lv.Icon = (string)ui.Attribute("icon") ?? "";
            lv.InfinitySp = Xml.Bool(ui, "infinitySP");
        }
        if (e.Element("Consume") is { } consume)
        {
            lv.ConsumeSpRate = Xml.Float(consume, "spRate");
            lv.ConsumeSpChangeHpRate = Xml.Float(consume, "spConsumeChangeHpRate");
        }
        lv.Additionals = ChainRows(e, "Additional", "conditionSkill");
        lv.Skills = ChainRows(e, "Skill", "splashSkill");
        return lv;
    }

    /// <summary>CXmlData::ParseValues @0x14092c400 (xmldata.cpp:112): the attributes of the element the string holds; null for
    /// an empty string or one that does not parse.</summary>
    internal static Dictionary<string, string> ParseValues(string values)
    {
        if (string.IsNullOrEmpty(values)) return null;
        XElement v;
        try { v = XElement.Parse(values); }
        catch (System.Xml.XmlException) { return null; }
        var d = new Dictionary<string, string>();
        foreach (var a in v.Attributes()) d[a.Name.LocalName] = a.Value;
        return d;
    }

    /// <summary>XmlTokenList (xmlattr.h:126): the attribute split at ','; null without the attribute.</summary>
    static int[] TokenInts(string s)
    {
        if (s == null) return null;
        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var a = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a[i]);
        return a;
    }

    /// <summary>XmlTokenList into a std::set&lt;unsigned&gt;: the attribute's numbers, distinct and ascending; null without the
    /// attribute.</summary>
    static uint[] TokenSet(string s)
    {
        if (s == null) return null;
        var set = new SortedSet<uint>();
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            uint.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v);
            set.Add(v);
        }
        var a = new uint[set.Count];
        set.CopyTo(a);
        return a;
    }

    /// <summary>The GMS2 form of usedSkillIDs: the codes of &lt;beginCondition&gt;'s &lt;requireSkillCodes code&gt; children as one
    /// set; null without any.</summary>
    static uint[] Gms2RequireSkills(XElement condition)
    {
        string joined = null;
        foreach (var c in condition.Elements("requireSkillCodes"))
            if ((string)c.Attribute("code") is { Length: > 0 } code) joined = joined == null ? code : joined + "," + code;
        return TokenSet(joined);
    }

    static float[] TokenFloats(string s)
    {
        if (s == null) return null;
        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var a = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++) float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a[i]);
        return a;
    }

    /// <summary>CXmlData::GetInt (cxmldata.h): the value as an int, <paramref name="def"/> when the name is not there.</summary>
    public int ValueInt(string name, int def = 0) =>
        SpecialEffectValues != null && SpecialEffectValues.TryGetValue(name, out var s)
            ? int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0 : def;

    /// <summary>CXmlData::GetFloat @0x1408276a0 (specialeffectfunctionmanager.cpp:66): ParseFloatW (_wtof) of the value,
    /// <paramref name="def"/> when the name is not there.</summary>
    public float ValueFloat(string name, float def = 0f) =>
        SpecialEffectValues != null && SpecialEffectValues.TryGetValue(name, out var s)
            ? float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f : def;
}

/// <summary>
/// AdditionalLevelData::OverlapKeepEffectProperty (additionalactionadditional.h:292): the &lt;start&gt;, &lt;keep&gt; and &lt;end&gt;
/// lists of &lt;overlap count effect&gt; (count 1 when absent), each a std::map by count where the first row of a count stays
/// (insert). Here each list is sorted by count. Start is looked up by the exact count (find); keep and end are maps ordered by
/// std::greater looked up with upper_bound(count + 1), which is the row of the largest count not above the count
/// (<see cref="Floor"/>).
/// </summary>
public sealed class OverlapKeepEffects
{
    public readonly (uint Count, string Effect)[] Start, Keep, End;

    public OverlapKeepEffects((uint, string)[] start, (uint, string)[] keep, (uint, string)[] end)
    {
        Start = start; Keep = keep; End = end;
    }

    /// <summary>LoadOverlapKeepEffect: null without the element.</summary>
    public static OverlapKeepEffects Load(XElement e)
    {
        if (e == null) return null;
        (uint, string)[] Rows(string name)
        {
            var rows = new List<(uint Count, string Effect)>();
            if (e.Element(name) is { } list)
                foreach (var o in list.Elements("overlap"))
                {
                    uint count = o.Attribute("count") != null ? Xml.UInt(o, "count") : 1;
                    bool seen = false;
                    for (int i = 0; i < rows.Count; i++) if (rows[i].Count == count) { seen = true; break; }
                    if (!seen) rows.Add((count, (string)o.Attribute("effect") ?? ""));
                }
            rows.Sort((a, b) => a.Count.CompareTo(b.Count));
            return rows.ToArray();
        }
        return new OverlapKeepEffects(Rows("start"), Rows("keep"), Rows("end"));
    }

    /// <summary>std::map::find: the effect of exactly <paramref name="count"/>, null when none.</summary>
    public static string Exact((uint Count, string Effect)[] rows, uint count)
    {
        foreach (var r in rows) if (r.Count == count) return r.Effect;
        return null;
    }

    /// <summary>upper_bound(count + 1) on a std::greater map: the effect of the largest count not above
    /// <paramref name="count"/>, null when every count is above it.</summary>
    public static string Floor((uint Count, string Effect)[] rows, uint count)
    {
        string found = null;
        foreach (var r in rows)
        {
            if (r.Count > count) break;
            found = r.Effect;
        }
        return found;
    }
}

/// <summary>One &lt;additional&gt; of additional/*.xml (AdditionalData::Load @0x140170c60, additionalactionadditional.cpp:707).</summary>
public sealed class AdditionalData
{
    public uint Id;
    public int MainType;
    public bool IsDebuff;
    /// <summary>category (m_nCategory, AdditionalData::Load additionalactionadditional.cpp:712; GetCategory @0x140170e60): 9 puts
    /// an npc's effect on the target bar and the duel bar (AdditionalCliList::FUN_140973680, additionalcli_2.cpp:1209).</summary>
    public uint Category;
    /// <summary>The levels in file order.</summary>
    internal readonly List<AdditionalLevelData> Levels = new();

    /// <summary>Load: the &lt;level&gt; rows whose feature is enabled (IsElementFeatureEnabled, no locale test), in file order;
    /// null when none is left (Load returns false).</summary>
    public static AdditionalData Load(XElement e, Func<XElement, bool> featureEnabled, Func<string, int> saType = null)
    {
        var d = new AdditionalData
        {
            Id = Xml.UInt(e, "id"),
            MainType = Xml.Int(e, "mainType"),
            IsDebuff = Xml.Bool(e, "isDebuff"),
            Category = Xml.UInt(e, "category"),
        };
        foreach (var l in e.Elements("level"))
            if (featureEnabled(l)) d.Levels.Add(AdditionalLevelData.Load(l, d, saType));          // ReadLevel (:825)
        return d.Levels.Count > 0 ? d : null;
    }

    /// <summary>GetLevel @0x140170fe0 (:819): a binary search over the levels (FindSorted, a lower bound): the first level not
    /// below <paramref name="level"/>, null past the last.</summary>
    public AdditionalLevelData GetLevel(ushort level)
    {
        int first = 0, count = Levels.Count;
        while (count > 0)
        {
            int step = count / 2, it = first + step;
            if (Levels[it].Level < level) { first = it + 1; count -= step + 1; }
            else count = step;
        }
        return first < Levels.Count ? Levels[first] : null;
    }
}

/// <summary>
/// SkillDataTableCli's additional effects (GetAdditional @0x140aafd60, FUN_140aafef0 @0x140aafef0, skilldatatablecli.cpp:300-330)
/// over ./Data/Xml/Additional/*.xml, by id. The client reads every file at startup (a later row with the same id replaces the
/// earlier one). Here the effects come from the per-install <see cref="AdditionalCache"/>, each id decoded on its first lookup.
/// Without a valid cache the XML is parsed on first use: the files are named by id prefix (additional/105.xml holds the
/// 105xxxxx ids), so an id's own files are read on its first lookup and the rest only when it is not in them.
/// </summary>
public sealed class AdditionalTable
{
    readonly Func<IReadOnlyList<string>> names;
    readonly Func<string, XDocument> read;
    readonly Func<XElement, bool> featureEnabled;
    readonly Func<string, int> saType;
    // filled on read; one table can be read from several threads (the Ui tests share one per data set), so every read and
    // fill holds the lock on data
    readonly Dictionary<uint, AdditionalData> data = new();
    readonly HashSet<string> loaded = new(StringComparer.Ordinal);
    readonly AdditionalCache cache;
    bool all;
    Dictionary<string, string> gms2Files;     // GMS2: the file of each id stem

    public static readonly AdditionalTable Empty = new(() => Array.Empty<string>(), _ => null, _ => true);

    /// <param name="names">The additional/*.xml entry names.</param>
    /// <param name="read">Reads one entry.</param>
    /// <param name="featureEnabled">IsElementFeatureEnabled.</param>
    /// <param name="cache">The per-install cache; null or invalid = parse the XML.</param>
    /// <param name="saType">The special ability of a type name (see <see cref="AdditionalLevelData.SpecialAbilities"/>).</param>
    public AdditionalTable(Func<IReadOnlyList<string>> names, Func<string, XDocument> read, Func<XElement, bool> featureEnabled,
                           AdditionalCache cache = null, Func<string, int> saType = null)
    {
        this.saType = saType;
        this.names = names;
        this.read = read;
        this.featureEnabled = featureEnabled;
        this.cache = cache;
    }

    /// <summary>Every effect from the XML (the cache build).</summary>
    internal IEnumerable<AdditionalData> LoadAll()
    {
        lock (data)
        {
            foreach (var n in names()) LoadFile(n);
            all = true;
            return data.Values.ToList();
        }
    }

    /// <summary>Under the lock on data.</summary>
    void LoadFile(string name)
    {
        if (loaded.Contains(name)) return;
        if (read(name)?.Root is { } root && root.Name == "ms2")
        {
            if (IsGms2File(name))
            {
                if (uint.TryParse(Path.GetFileNameWithoutExtension(name), NumberStyles.None, CultureInfo.InvariantCulture, out uint id)
                    && AdditionalData.Load(FromGms2(id, root), featureEnabled, saType) is { } g) data[g.Id] = g;
            }
            else
                foreach (var e in root.Elements("additional"))
                    if (AdditionalData.Load(e, featureEnabled, saType) is { } d) data[d.Id] = d;
        }
        loaded.Add(name);
    }

    /// <summary>The GMS2 data's folder of per-effect files, additionaleffect/&lt;id&gt;.xml, read when the data has no additional/.</summary>
    public const string Gms2Folder = "additionaleffect/";

    internal static bool IsGms2File(string name) => name.StartsWith(Gms2Folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The GMS2 InvokeEffectProperty type of the KMS skill option 1003 (the sp cost, CSkillSystem::FUN_14176b960 skillslot.cpp:3359).
    /// The GMS2 server names type 56 ReduceSpiritCost and charges max(0, (1 - rate) * sp - value) at the cast, the same sum of the
    /// option's value and rate that the client reads for 1003. In the data, every effect level with an &lt;InvokeEffect types="1003"&gt;
    /// in the KMS data is type 56 in its GMS2 file (25 of 25 pairs, the same skill ids, values and rates) and no other KMS type is
    /// 56 there, so FromGms2 writes 56 as 1003. Type 3 is an effect option (KMS 3 and 4) and is kept.
    /// </summary>
    internal const string Gms2SpCostOptionType = "56";

    /// <summary>
    /// The GMS2 InvokeEffectProperty type of the KMS cooldown options 1001 (the rate, PC::FUN_1416628b0(0x3e9), pc.cpp:2173) and
    /// 1002 (the flat cut, PC::FUN_1416628f0(0x3ea), :2176). The GMS2 server names type 1 ReduceCooldown. One GMS2 type holds both:
    /// every KMS effect level with a 1002 option that has a GMS2 file holds type 1 there with the same value, rate and skill id, and
    /// each GMS2 type 1 entry has either a rate or a value, never both. So <see cref="Gms2InvokeTypes"/> writes an entry with a rate
    /// as 1001 and one with a value as 1002, each with only the part that type's reader takes. The GMS2 server neither applies
    /// type 1 nor checks a cast against a cooldown, so the client's cut is the one the player sees.
    /// </summary>
    internal const string Gms2CooldownOptionType = "1";

    /// <summary>
    /// The GMS2 InvokeEffectProperty type of the KMS skill option 1004. FUN_14081d8a0 @gms 0x140476980 names the skill options
    /// 1, 2, 0x38 and 0x39 (KMS: 0x3e9-0x3ec), every other type but 0 is an effect option (FUN_14081d8e0 @gms 0x1404769a0).
    /// The client reads it for the damage log only, as KMS does 1004; the server adds the damage.
    /// </summary>
    internal const string Gms2DamageOptionType = "2";

    /// <summary>
    /// The GMS2 InvokeEffectProperty type 0x39 (57), fewer targets of a skill: CSkillSystem::FUN_141769410 @gms 0x140c34a70
    /// (<see cref="SkillHit.TargetCount"/>). KMS has no such option, so it gets the number behind the KMS ones,
    /// <see cref="TargetCountOption"/>, that no KMS row holds.
    /// </summary>
    internal const string Gms2TargetCountOptionType = "57";

    /// <summary>Our option number of <see cref="Gms2TargetCountOptionType"/> (1005).</summary>
    public const int TargetCountOption = 0x3ed;

    /// <summary>The kept number of a GMS2 invoke type that is no cooldown (<see cref="Gms2InvokeTypes"/>).</summary>
    static string Gms2InvokeType(string t) => t switch
    {
        Gms2SpCostOptionType => "1003",
        Gms2DamageOptionType => "1004",
        Gms2TargetCountOptionType => "1005",
        _ => t,
    };

    /// <summary>
    /// FromGms2's &lt;InvokeEffect&gt; types: <see cref="Gms2SpCostOptionType"/> as 1003, <see cref="Gms2DamageOptionType"/> as 1004,
    /// <see cref="Gms2TargetCountOptionType"/> as 1005, <see cref="Gms2CooldownOptionType"/> as
    /// 1001 with its rate and 1002 with its value (both when the entry has both, 1002 with zeros when it has neither); the other
    /// types are kept. The values and rates are rewritten in step with the types.
    /// </summary>
    internal static void Gms2InvokeTypes(XElement e)
    {
        string[] types = ((string)e.Attribute("types")).Split(',');
        string[] values = ((string)e.Attribute("values") ?? "").Split(',');
        string[] rates = ((string)e.Attribute("rates") ?? "").Split(',');
        if (!types.Any(t => t.Trim() == Gms2CooldownOptionType))
        {
            e.SetAttributeValue("types", string.Join(",", types.Select(t => Gms2InvokeType(t.Trim()))));
            return;
        }
        var nt = new List<string>(); var nv = new List<string>(); var nr = new List<string>();
        for (int i = 0; i < types.Length; i++)
        {
            string t = types[i].Trim();
            string v = i < values.Length && values[i].Trim().Length > 0 ? values[i].Trim() : "0";
            string r = i < rates.Length && rates[i].Trim().Length > 0 ? rates[i].Trim() : "0";
            if (t != Gms2CooldownOptionType)
            {
                nt.Add(Gms2InvokeType(t)); nv.Add(v); nr.Add(r);
                continue;
            }
            bool hasRate = double.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out double rf) && rf != 0;
            bool hasValue = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double vf) && vf != 0;
            if (hasRate) { nt.Add("1001"); nv.Add("0"); nr.Add(r); }
            if (hasValue || !hasRate) { nt.Add("1002"); nv.Add(v); nr.Add("0"); }
        }
        e.SetAttributeValue("types", string.Join(",", nt));
        e.SetAttributeValue("values", string.Join(",", nv));
        e.SetAttributeValue("rates", string.Join(",", nr));
    }

    /// <summary>
    /// A GMS2 additionaleffect/&lt;id&gt;.xml root as the KMS &lt;additional&gt; row that <see cref="AdditionalData.Load"/> reads. The file
    /// has no row: the id is the file name, and each &lt;level&gt; holds the KMS level's children named with a "Property" suffix
    /// (BasicProperty, MotionProperty, UIProperty, DefensiveProperty, InvokeEffectProperty, SpecialEffectProperty, ...), so the
    /// suffix is dropped. The level number is BasicProperty@level (beginCondition@level is a requirement). There is no isDebuff:
    /// the first level's BasicProperty@buffType 2 is a debuff (in the KMS data, every row that also has an additionaleffect file is
    /// isDebuff 1 and buffType 2). The levels are put in level order (stable), since GetLevel searches them sorted and 214 GMS2
    /// files list them out of order. InvokeEffect values are written as floats ("1.000000"; all are whole numbers in the data)
    /// and become the integers the KMS row has. The row's category is the first level's BasicProperty@buffCategory (INFERRED: the GMS2
    /// files have no row attribute; the name and the values, 9 on boss effects, match the KMS row's category).
    /// The special abilities (StatusProperty/Stat and /SpecialAbility, one attribute per ability, and the damage rates of
    /// OffensiveProperty / DefensiveProperty) become the KMS &lt;SpecialAbility&gt; list: see <see cref="Gms2SpecialAbilities"/>.
    /// STILL-OPEN: the GMS2 exe is not decompiled, so how it reads these files is not seen.
    /// </summary>
    internal static XElement FromGms2(uint id, XElement root)
    {
        var levels = new List<XElement>();
        foreach (var l in root.Elements("level"))
        {
            var lv = new XElement("level", l.Attributes());
            lv.SetAttributeValue("level", (string)l.Element("BasicProperty")?.Attribute("level") ?? "1");
            foreach (var c in l.Elements())
            {
                string n = c.Name.LocalName;
                if (n.EndsWith("Property", StringComparison.Ordinal)) n = n[..^"Property".Length];
                var e = new XElement(n, c.Attributes(), c.Nodes());
                if (n == "InvokeEffect" && (string)e.Attribute("values") is { Length: > 0 } values)
                    e.SetAttributeValue("values", string.Join(",", values.Split(',').Select(v =>
                        double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double f) && f == Math.Floor(f)
                            ? ((long)f).ToString(CultureInfo.InvariantCulture) : v.Trim())));
                if (n == "InvokeEffect" && (string)e.Attribute("types") is { Length: > 0 }) Gms2InvokeTypes(e);
                lv.Add(e);
            }
            if (Gms2SpecialAbilities.FromLevel(l) is { } sa) lv.Add(sa);
            levels.Add(lv);
        }
        levels = levels.OrderBy(l => Xml.Int(l, "level")).ToList();
        var first = levels.Count > 0 ? levels[0].Element("Basic") : null;
        return new XElement("additional", new XAttribute("id", id),
            new XAttribute("isDebuff", (string)first?.Attribute("buffType") == "2" ? "1" : "0"),
            new XAttribute("category", (string)first?.Attribute("buffCategory") ?? "0"), levels);
    }

    /// <summary>GetAdditional: null for 0 or an unknown id.</summary>
    public AdditionalData GetAdditional(uint id)
    {
        if (id == 0) return null;
        lock (data) return Get(id);
    }

    AdditionalData Get(uint id)
    {
        if (data.TryGetValue(id, out var d)) return d;
        if (cache?.Valid == true) return data[id] = cache.ReadEffect(id);
        if (all) return null;
        string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var files = names();
        if (files.Count > 0 && IsGms2File(files[0]))
        {
            // one file per id: only that file can hold it
            gms2Files ??= files.GroupBy(n => Path.GetFileNameWithoutExtension(n), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            if (gms2Files.TryGetValue(key, out var file)) LoadFile(file);
            return data.TryGetValue(id, out d) ? d : null;
        }
        foreach (var n in files)
        {
            string stem = Path.GetFileNameWithoutExtension(n);
            if (stem.Length > 0 && key.StartsWith(stem, StringComparison.Ordinal)) LoadFile(n);
        }
        if (data.TryGetValue(id, out d)) return d;
        foreach (var n in files) LoadFile(n);
        all = true;
        return data.TryGetValue(id, out d) ? d : null;
    }

    /// <summary>FUN_140aafef0: the effect's level (<see cref="AdditionalData.GetLevel"/>); null without the effect.</summary>
    public AdditionalLevelData GetLevel(uint id, ushort level) => GetAdditional(id)?.GetLevel(level);
}
