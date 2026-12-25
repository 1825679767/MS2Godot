using System.Threading;
using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace Ms2.Ui.Skills;

/// <summary>One &lt;level&gt; of a skill (SkillLevelData::Load @0x140804690, commonfiles/skillleveldata.cpp:923): the parts the skill
/// window and its tooltip read.</summary>
public sealed class SkillLevelData
{
    public ushort Level;
    public int Sp, Ep;
    /// <summary>The GMS2 level's &lt;glideProperty onGroundDisable&gt; (SkillGlideData::LoadGlideProperty @gms 0x1404665c0,
    /// skillglidedata_gms2.cpp:27): the skill is refused on or near the ground. A KMS row has it in its glide table row.</summary>
    public bool OnGroundDisable;
    /// <summary>m_nCooldown in ms; GetCooldown (:917) is it times 0.001.</summary>
    public uint CooldownMs;
    public string StringParam = "";
    /// <summary>&lt;level meso&gt; (:928).</summary>
    public int Meso;
    /// <summary>The GMS2 level's &lt;consume useItem&gt; (@gms m_consume.m_bUseItem, skillblocks_gms2.cpp:97): the use takes the item
    /// itself, so a quick slot keeps the item's uid.</summary>
    public bool UseItem;
    /// <summary>The skill the level belongs to (SkillLevelData(SkillData*); GetSkill / GetSkillId).</summary>
    public SkillData Skill;
    /// <summary>HasSequenceName @0x140804450 (:873): a &lt;motion&gt; of the level has a sequenceName (SkillMotionData::Load :1161).</summary>
    public bool HasSequenceName;
    /// <summary>The level's &lt;motion&gt; rows in file order (m_vMotion, SkillLevelData::Load :951).</summary>
    public readonly List<SkillMotionData> Motions = new();
    /// <summary>The level's &lt;actionAdditional&gt; rows in file order (m_vAdditional, SkillLevelData::Load skillleveldata.cpp:944-949;
    /// SkillActionAdditional::Load :342): the additional effect id and level. STILL-OPEN: the other attributes (linkSkillID,
    /// overlapCount, skillTarget, skillOwner, dependOnDamageCount, the begin condition) are not read. The GMS2 per-skill files
    /// name the same rows &lt;conditionSkill skillID level skillTarget ...&gt; (an item skill's self-link, e.g. 90000032 → the effect
    /// additionaleffect/90000032). STILL-OPEN: read from the data's shape (the same attributes, the same ids); the GMS2 x64
    /// loader is not decompiled.</summary>
    public readonly List<(uint Id, ushort Level)> Additional = new();

    SkillCombo combo;
    SkillChange change;
    /// <summary>
    /// The combo block a cast of this level reads (the record's skill data's m_blockA4: CSkillRecord, StateSkill and
    /// CSkillSystem::FUN_141764be0 read it through the record's level data). A KMS row has one per skill, from &lt;basic&gt;
    /// (<see cref="SkillData.Combo"/>); a GMS2 per-skill file writes it in each &lt;level&gt;, and a level's own block is taken
    /// (<see cref="Ms2.Formats.World.SkillTable.BlockParent"/>): in the GMS2 data 4 skills' levels differ (10200205, 11000028,
    /// 11000029, 11000065). INFERRED for GMS2 from the data (the GMS2 exe's level reader is not in the decompiled source).
    /// </summary>
    public SkillCombo Combo { get => combo ?? Skill?.Combo ?? SkillCombo.None; set => combo = value; }
    /// <summary>The changeSkill block a cast of this level reads (MyPC::FUN_141526c80 reads it from the level data's skill,
    /// mypc.cpp:2633): the skill's &lt;basic&gt; one on a KMS row (<see cref="SkillData.Change"/>), the level's own on a GMS2 row,
    /// as <see cref="Combo"/>. INFERRED for GMS2 likewise. The GMS2 block's changeSkillLevel names the swapped-in skill's level
    /// (<see cref="SkillChange.ChangeLevelAt"/>).</summary>
    public SkillChange Change { get => change ?? Skill?.Change ?? EmptyChange; set => change = value; }
    SkillPush? push;
    /// <summary>The push block a kill by this level reads (CNpc::MakeDeadPhysXActor reads the record's level's skill m_block170,
    /// unit_14108e1e0_npcactorandvibrate.cpp:1712-1713): the skill's &lt;basic&gt; one on a KMS row (<see cref="SkillData.Push"/>),
    /// the level's own on a GMS2 row, as <see cref="Combo"/>. INFERRED for GMS2 likewise: in the GMS2 data the &lt;push&gt; is in
    /// each &lt;level&gt; and 9 skills' levels differ.</summary>
    public SkillPush Push { get => push ?? Skill?.Push ?? default; set => push = value; }
    static readonly SkillChange EmptyChange = new();
    SkillAutoTargeting autoTarget;
    /// <summary>The autoTargeting block a cast of this level reads (Unk_SkillBlock160, the KMS client's from &lt;basic&gt;,
    /// skilloverlapcompare.cpp:877, <see cref="SkillData.AutoTarget"/>); a GMS2 per-skill file writes it in every &lt;level&gt; and
    /// never in &lt;basic&gt;, and the level's own is taken, as <see cref="Combo"/> (GMS2 10200171 level 1 has no autoTargetUseMove,
    /// levels 2 on do). INFERRED for GMS2 likewise.</summary>
    public SkillAutoTargeting AutoTarget { get => autoTarget ?? Skill?.AutoTarget ?? SkillAutoTargeting.None; set => autoTarget = value; }
    SkillCondition condition;
    /// <summary>The condition block a cast of this level reads: the skill's &lt;basic&gt;&lt;condition&gt; on a KMS row
    /// (<see cref="SkillData.Condition"/>), or the level's own &lt;beginCondition&gt; on a GMS2 row (GMS2
    /// SkillLevelData::LoadBeginCondition @0x140460d10, allowBattleRidingState @0x140460e8e; e.g. 50101304 lv 3 and 50101315
    /// lv 1 vs lv 2).</summary>
    public SkillCondition Condition { get => condition ?? Skill?.Condition ?? EmptyCondition; set => condition = value; }
    static readonly SkillCondition EmptyCondition = new();

    public float Cooldown => CooldownMs * 0.001f;

    /// <summary>
    /// GetMotionKey @0x140804c90 (skillleveldata.cpp:984), the cast's cooldown key: 0 for a motion past the level's rows, else
    /// the skill's targeting key (FUN_1407ea030) combined (Unk_HashKey::Combine, :89: h ^= v + 0x9e3779b9 + (h &lt;&lt; 6) + (h &gt;&gt; 2))
    /// with the motion's move key. The targeting key reads the level's autoTargeting block (<see cref="AutoTarget"/>).
    /// </summary>
    public ulong MotionKey(int motion)
    {
        if (Skill == null || motion < 0 || motion >= Motions.Count) return 0;
        ulong h = Skill.TargetingKeyOf(AutoTarget);
        h ^= Motions[motion].MoveKey + 0x9e3779b9 + (h << 6) + (h >> 2);
        return h;
    }
}

/// <summary>
/// A &lt;motion&gt; of a skill level (SkillMotionData::Load @0x140808350, skillleveldata.cpp:1158): the parts the cast's cooldown
/// key reads. The ctor (:1006) sets sequenceSpeed 1 and movetype 0.
/// </summary>
public sealed class SkillMotionData
{
    public string SequenceName = "";
    /// <summary>"weaponSequenceName" (:1178, m_strWeaponSequenceName; "" without it): the first sequence the worn kfm models
    /// try while the PC is in the skill state playing this motion (PC::FUN_141658d20, pc.cpp:1779-1797).</summary>
    public string WeaponSequenceName = "";
    public float SequenceSpeed = 1f;
    /// <summary>"movetype" (:1190), an enum read as a number (XmlValue).</summary>
    public int MoveType;
    /// <summary>"loopCount" (:1196), m_nLoopCount (+0xc8); the ctor (:1011) leaves it 0.</summary>
    public int LoopCount;
    /// <summary>"movedistance" (:1192), m_fB8 (+0xb8); the ctor (:1006) sets 0. FUN_14145e1a0 keeps the packet's direction
    /// when it is not 0 (magicdata.cpp:873).</summary>
    public float MoveDistance;
    /// <summary>"keyMove" (:1189), m_fAC (+0xac); the ctor leaves it 0. The record's area z offset
    /// (<see cref="CastRecord.AreaZOffset"/>) when movedistance is 0.</summary>
    public float KeyMove;
    /// <summary>"selfInputCombo" (SkillMotionData::Load @0x140808350, :1165), m_strSelfInputCombo: the text key that opens the
    /// motion's self combo (<see cref="SkillFollow.MayFollow"/>).</summary>
    public string SelfInputCombo = "";
    /// <summary>"strTagEffects" (skillleveldata.cpp:1180-1188), m_mapTagEffects: a key to an effect xml, as
    /// <see cref="Ms2.Formats.World.SkillMotion.ParseTagEffects"/> splits it; null without any. A vibrate cast looks its
    /// object's materialTag up in it (CEntityVibrator's ctor, entityvibrator.cpp:192-215; <see cref="FieldVibrates"/>).</summary>
    public Dictionary<string, string> TagEffects;

    /// <summary>GetMoveKey @0x140808040 (:1124): (u64)((float)(u64)(movetype &lt;&lt; 10) + sequenceSpeed * 100).</summary>
    public ulong MoveKey => (ulong)((float)(ulong)((long)MoveType << 10) + SequenceSpeed * 100f);

    /// <summary>The motion's &lt;attack&gt; children in order (SkillMotionData::LoadMotion @0x1408080d0, skillleveldata.cpp:1134).</summary>
    public readonly List<SkillAttackData> Attacks = new();
}

/// <summary>
/// An area shape of a skill attack (Unk_RangeShape::Load @0x1408003b0, unit_1408001f0_skillrangeandtarget.cpp:67). The ctor
/// (:39) zeroes every field.
/// </summary>
public class SkillRangeShape
{
    /// <summary>"rangeType": box 1, cylinder 2, frustum 3, hole_cylinder 4; anything else 0.</summary>
    public int Shape;
    /// <summary>"distance" (+0x10), "height" (+0x14), "width" (+0x18), "endWidth" (+0x1c).</summary>
    public float Distance, Height, Width, EndWidth;
    /// <summary>"rangeAdd" (+0x20): the shape's extra size behind and below (the collision's m_ptSize).</summary>
    public Vector3 Add;
    /// <summary>"rangeOffset" (+0x2c): the shape's offset from the caster, turned with the caster.</summary>
    public Vector3 Offset;
    /// <summary>"rangeZRotateDegree" (+0x38).</summary>
    public float ZRotateDegree;

    internal void LoadShape(XElement e)
    {
        Shape = ((string)e.Attribute("rangeType")) switch { "box" => 1, "cylinder" => 2, "frustum" => 3, "hole_cylinder" => 4, _ => 0 };
        Distance = Xml.Float(e, "distance");
        Height = Xml.Float(e, "height");
        Width = Xml.Float(e, "width");
        EndWidth = Xml.Float(e, "endWidth");
        Add = Point(e, "rangeAdd");
        Offset = Point(e, "rangeOffset");
        ZRotateDegree = Xml.Float(e, "rangeZRotateDegree");
    }

    /// <summary>"x,y,z" (FUN_14028f060 @0x14028f060, commonutil.cpp:1172): anything but three numbers is the zero vector.</summary>
    internal static Vector3 Point(XElement e, string name)
    {
        var parts = ((string)e.Attribute(name) ?? "").Split(',');
        if (parts.Length != 3) return Vector3.Zero;
        static float F(string t) => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
        return new Vector3(F(parts[0]), F(parts[1]), F(parts[2]));
    }
}

/// <summary>
/// An attack's &lt;range&gt; (Unk_RangeProperty::LoadElement @0x140800b50, unit_1408001f0_skillrangeandtarget.cpp:150): the
/// shape, then the target filter. Absent, every field stays 0.
/// </summary>
public sealed class SkillRange : SkillRangeShape
{
    /// <summary>"includeCaster" (+0x40), "applyTarget" (+0x44), "castTarget" (+0x48).</summary>
    public int IncludeCaster, ApplyTarget, CastTarget;
    /// <summary>"applyTargetIgnoreNpcRanks" (+0x70, :173): one bit per listed npc class, the target query's npc kinds.</summary>
    public int IgnoreNpcRanks;
    /// <summary>"targetSelectType" (+0x5c, :160): what the target filter does with the targets that pass it
    /// (CBaseCollision::Detect, basecollision.cpp:317-374): 0 no filter, 2 only them, 3 only them when there is one,
    /// any other value them first.</summary>
    public int TargetSelectType;
    /// <summary>"targetHasBuffID" (+0x4c), "targetHasBuffOverlapCount" (+0x50), "targetHasNotBuffID" (+0x54), read only when
    /// <see cref="TargetSelectType"/> is not 0 (:161-166). The filter reads the buff id only; the overlap count and the
    /// not-buff id are kept (Detect does not read +0xd8 / +0xdc).</summary>
    public uint TargetHasBuffId, TargetHasBuffOverlapCount, TargetHasNotBuffId;
    /// <summary>"targetHasBuffOwner" (+0x58, :165): the buff must be the caster's own (HasEnabledWithIdAndCaster).</summary>
    public int TargetHasBuffOwner;
    /// <summary>"targetSelectParty" (+0x60), "targetSelectGuild" (+0x64): XmlGetBool, read only when
    /// <see cref="TargetSelectType"/> is not 0 (:166-167).</summary>
    public bool TargetSelectParty, TargetSelectGuild;
    /// <summary>"targetStatCompare" (+0x68, :169): the stat the target sort compares; "targetStatCompareFunction" (+0x6c,
    /// :170): 1 its value up, 2 down, 3 its value over its total up, 4 down; 0 keeps the distance sort.</summary>
    public int TargetStatCompare, TargetStatCompareFunction;

    internal void LoadElement(XElement attack)
    {
        var r = attack.Element("range");
        if (r == null) return;
        LoadShape(r);
        IncludeCaster = Xml.Int(r, "includeCaster");
        ApplyTarget = Xml.Int(r, "applyTarget");
        CastTarget = Xml.Int(r, "castTarget");
        TargetSelectType = (int)Xml.UInt(r, "targetSelectType");
        if (TargetSelectType != 0)
        {
            TargetHasBuffId = Xml.UInt(r, "targetHasBuffID");
            TargetHasBuffOverlapCount = Xml.UInt(r, "targetHasBuffOverlapCount");
            TargetHasNotBuffId = Xml.UInt(r, "targetHasNotBuffID");
            TargetHasBuffOwner = Xml.Int(r, "targetHasBuffOwner");
            TargetSelectParty = Xml.GetBool(r, "targetSelectParty", false);
            TargetSelectGuild = Xml.GetBool(r, "targetSelectGuild", false);
        }
        TargetStatCompare = Xml.Int(r, "targetStatCompare");
        TargetStatCompareFunction = Xml.Int(r, "targetStatCompareFunction");
        foreach (var rank in ((string)r.Attribute("applyTargetIgnoreNpcRanks") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(rank.Trim(), out int n)) IgnoreNpcRanks |= 1 << n;
    }
}

/// <summary>An attack's &lt;arrow&gt; (SkillArrow::Load @0x1407df190, skillattackdata.cpp:99): the fields the target pick reads.</summary>
public sealed class SkillArrow
{
    public int Overlap, NonTarget, BounceType, BounceCount;
    public float BounceRadius;
    /// <summary>"bounceOverlap", 1 by default (the ctor, :64).</summary>
    public int BounceOverlap = 1;
    /// <summary>"rayPhysxTest" (:106, row +0x120): non-zero drops the region hits a ray from the caster cannot reach
    /// (CMagic::FUN_141464d00, magicdata.cpp:1773).</summary>
    public int RayPhysxTest;
    /// <summary>"collision" and "collisionAdd" (:116-117): the arrow fill's box size and its back / down reach
    /// (StateSkill::FUN_1417e9d20).</summary>
    public Vector3 Collision, CollisionAdd;
    /// <summary>"explosion" (:105, row +0x104): non-zero adds the damage's effectHit at the arrow's end (CMagic::FUN_14145f570,
    /// magicdata.cpp:1064).</summary>
    public int Explosion;
    /// <summary>"effect" (SkillArrow::Load, skillattackdata.cpp:114, m_strEffect; GetArrowEffect): the effect the magic shows
    /// on its own scene while it flies, from its start (CMagic::FUN_14145e960, magicdata.cpp:914-935).
    /// A set effect also makes an attack of the GMS2 per-skill files an arrow record (<see cref="SkillAttackData.ArrowRecord"/>).
    /// KMS gives it only for attackMethodType 1 (skillrecord.cpp:119); the GMS2 client's GetArrowEffect (@0x140c356c0) calls the
    /// level's effect getter @0x140467330 with kind 2 (the attack's +0x148) and has no attackMethodType test, so a GMS2 per-skill
    /// row gives it for any attack (<see cref="Ms2.Ui.Hud.OwnTagMagics.MagicEffect"/>).</summary>
    public string Effect = "";
    /// <summary>"effectRemain" and "effectDestroy" (:115-116, row +0x148 and +0x150): the effect at the arrow's end, effectDestroy
    /// when its ray stopped it (magicdata.cpp:1071-1077).</summary>
    public string EffectRemain = "", EffectDestroy = "";
    /// <summary>"targetKeepEffect" (:117, row +0x158): the effect CMagic::FUN_141464b40 (magicdata.cpp:2134-2155) plays on the
    /// magic's target from the magic's start (CMagic::Init, :707) and keeps until the magic goes (its m_nEffectId2, stopped in the
    /// dtor, :409), unless the arrow is nonTarget 1 (<see cref="Ms2.Ui.Hud.OwnTagMagics.TargetKeepEffects"/>).</summary>
    public string TargetKeepEffect = "";
    /// <summary>"effectInvoke" (:118, row +0x160): the effect a piercing arrow's interval plays at its current point
    /// (CMagic::FUN_141466da0, magicdata.cpp:2389-2399).</summary>
    public string EffectInvoke = "";
    /// <summary>"rayType" (SkillArrow::Load, skillattackdata.cpp:113, row +0x11c, the magic's m_n11c): how a path segment effect
    /// (CMagic::FUN_141462900, magicdata.cpp:1214-1365) lays its points. 1 chains the targets (each segment from the one before),
    /// 2 lays each hit point on the magic's direction at its flat distance, 0 starts every segment at the start.</summary>
    public int RayType;
    /// <summary>"effectRay" (GMS2 arrowProperty only; its loader @0x14045bd00 keeps it at the attack's +0x158): the effect the
    /// GMS2 client's path segment effects play (@0x140af0840, its name assigned at @0x140af0f2a). KMS skilldata has no such
    /// attribute; there the segments play the arrow effect.</summary>
    public string EffectRay = "";

    /// <summary>IsNonTargetOne @0x1407dfbb0 (:168): nonTarget == 1.</summary>
    public bool IsNonTargetOne => NonTarget == 1;

    internal void Load(XElement attack)
    {
        var a = attack.Element("arrow");
        if (a == null) return;
        Overlap = Xml.Int(a, "overlap");
        NonTarget = Xml.Int(a, "nonTarget");
        BounceType = Xml.Int(a, "bounceType");
        BounceCount = Xml.Int(a, "bounceCount");
        BounceRadius = Xml.Float(a, "bounceRadius");
        if (a.Attribute("bounceOverlap") != null) BounceOverlap = Xml.Int(a, "bounceOverlap");
        RayPhysxTest = Xml.Int(a, "rayPhysxTest");
        Collision = MagicPathTable.Point3((string)a.Attribute("collision"));
        CollisionAdd = MagicPathTable.Point3((string)a.Attribute("collisionAdd"));
        Explosion = Xml.Int(a, "explosion");
        Effect = (string)a.Attribute("effect") ?? "";
        EffectRemain = (string)a.Attribute("effectRemain") ?? "";
        EffectDestroy = (string)a.Attribute("effectDestroy") ?? "";
        TargetKeepEffect = (string)a.Attribute("targetKeepEffect") ?? "";
        EffectInvoke = (string)a.Attribute("effectInvoke") ?? "";
        RayType = Xml.Int(a, "rayType");
        EffectRay = (string)a.Attribute("effectRay") ?? "";
    }
}

/// <summary>
/// An &lt;attack&gt; of a skill motion (SkillAttackData::Load @0x1407e1a50, skillattackdata.cpp:574): the parts the hit pick
/// reads. The ctor (:490) sets direction 3.
/// </summary>
public sealed class SkillAttackData
{
    /// <summary>"point": the animation key the attack fires at.</summary>
    public string Point = "";
    /// <summary>"targetCount": the most targets one attack hits (CSkillSystem::FUN_141769410 @0x141769410).</summary>
    public int TargetCount;
    /// <summary>"direction": the hit order (CBaseCollision::Detect's sort mode, 0 random .. 6).</summary>
    public int Direction = 3;
    /// <summary>"attackMethodType" (an enum read as a number): 1 keeps the range at the caster (no rangeOffset).</summary>
    public int AttackMethodType;
    /// <summary>The row comes from the GMS2 per-skill files (skill/&lt;nn&gt;/&lt;id&gt;.xml), read by that client's rule in
    /// <see cref="ArrowRecord"/>.</summary>
    public bool Gms2Row;
    /// <summary>
    /// SkillLevelData::FUN_1408043f0 @0x1408043f0 (skillleveldata.cpp:864) for this attack, the arrow record test behind the
    /// magic's fill (SkillTargetRecord::FUN_141759090), the target-less records (CSkillRecord::FUN_141759f70) and the area's
    /// offset (StateSkill::FUN_1417e95a0, stateskill.cpp:1165): attackMethodType 1. The GMS2 x64 client's test (@0x140467120,
    /// called by its three record forwarders @0x140c35680, @0x140c37000 and @0x140c365b0) is attackMethodType 1 or a set
    /// arrow effect (the attack's +0x148, which its loader @0x14045b7b0 fills from arrowProperty@effect at 0x14045bf5e;
    /// the test is !CSimpleStringT::IsEmpty). Its loader stores attackMethodType (+0x1c) only when the attribute is there and
    /// its ctor (@0x14045b4f0) zeroes it, as KMS does (skillattackdata.cpp:491, :582); the per-skill files carry no
    /// attackMethodType, so their arrows are told by the effect. The KMS rule stays for skilldata rows: their 548
    /// attackMethodType 2 attacks with an effect are no arrow records there.
    /// </summary>
    public bool ArrowRecord => AttackMethodType == 1 || (Gms2Row && Arrow.Effect.Length != 0);
    /// <summary>
    /// The attack's magics lay path segment effects (CMagic::FUN_141462900, magicdata.cpp:1214-1365): KMS plays them for
    /// attackMethodType 2 (:1224). The GMS2 x64 client's copy (@0x140af0840) has no attackMethodType test; it returns for an
    /// arrow record (its @0x140c35680 test) and for an empty effectRay (the attack's +0x158).
    /// </summary>
    public bool RaySegments => Gms2Row ? !ArrowRecord && Arrow.EffectRay.Length != 0 : AttackMethodType == 2;
    /// <summary>The effect each path segment plays: KMS GetArrowEffect with no type test (magicdata.cpp:1300, the arrow's
    /// effect); GMS2 the effectRay (@0x140af0f2a reads the attack's +0x158).</summary>
    public string RayEffect => Gms2Row ? Arrow.EffectRay : Arrow.Effect;
    /// <summary>The magic's start follows the caster's fire node every tick (CMagic::FUN_1414609e0, magicdata.cpp:1397): KMS for
    /// attackMethodType 2, the GMS2 client (@0x140aef040) for a set effectRay.</summary>
    public bool FollowHand => Gms2Row ? Arrow.EffectRay.Length != 0 : AttackMethodType == 2;
    /// <summary>"brokenOffence" (m_nBrokenOffence, +0x40, skillattackdata.cpp:584): non-zero lets the attack's tag area hit
    /// tombs (WorldService::FUN_141bc3470).</summary>
    public int BrokenOffence;
    /// <summary>"brokenForce" (m_fBrokenForce, +0x44, skillattackdata.cpp:585, a float): the distance a vibrate object the attack
    /// breaks flies (CEntityVibrator::MakePhysxActor through CSkillRecord::GetBrokenForce, skillrecord.cpp:391); 0 takes 1.5.</summary>
    public float BrokenForce;
    /// <summary>"magicPathID" (m_nMagicId): the magicPath.xml type its magics take (CMagicModel::Init, magicdata.cpp:2614).</summary>
    public uint MagicPathId;
    /// <summary>"pointGroupID" (:576, +0x28): the record's target group; a target already in it is not hit again
    /// (CMagic::FUN_141464d00, magicdata.cpp:1796).</summary>
    public uint PointGroupId;
    /// <summary>"cubeMagicPathID" (:579, +0x34): non-zero makes the magic send the splash (SkillDamage 1/2) at its end and per
    /// piercing interval (magicdata.cpp:1154, :2385).</summary>
    public int CubeMagicPathId;
    /// <summary>&lt;damage stateHitIgnore&gt; (SkillDamage m_eStateHitIgnore +0x98, skillattackdata.cpp:286; the attack row's +0x200):
    /// a nonTarget 1 arrow skips the PCs in this state (CMagic::FUN_141465b30, magicdata.cpp:1923).</summary>
    public int StateHitIgnore;
    /// <summary>&lt;damage effectHit&gt; (SkillDamage m_strEffectHit +0x20, skillattackdata.cpp:264; the attack row's +0x188): the
    /// effect an arrow with explosion plays at its end (CMagic::FUN_14145f570, magicdata.cpp:1064).</summary>
    public string EffectHit = "";
    /// <summary>&lt;damage attackMaterial&gt; (SkillDamage m_nAttackMaterial +0x38, skillattackdata.cpp:285; the attack row's
    /// +0x1a0): an own magic hit's attack material for its hit sound, 0 taking the worn weapon's (CMagic::PlayHitEffects,
    /// magicdata.cpp:1704).</summary>
    public int AttackMaterial;
    /// <summary>&lt;chain effect&gt; (SkillChain::Load @0x1407e1220, skillattackdata.cpp:464-471; the attack row's m_chain +0x270):
    /// the effect a link magic (SkillDamage mode 8, <see cref="Ms2.Ui.Hud.LinkMagics"/>) lays between its owner and its caster
    /// (CMagic::FUN_141463960, magicdata.cpp:1630). Empty without the element.</summary>
    public string ChainEffect = "";
    SkillRange range;
    SkillArrow arrow;
    /// <summary>The attack's &lt;range&gt;; a table's rows share one object per value (<see cref="SkillIntern"/>), which no reader changes.</summary>
    public SkillRange Range { get => range ??= new(); internal set => range = value; }
    /// <summary>The attack's &lt;arrow&gt;, shared per value as <see cref="Range"/> is.</summary>
    public SkillArrow Arrow { get => arrow ??= new(); internal set => arrow = value; }
    /// <summary>The attack's &lt;pause&gt; (SkillPause m_pause, read by SkillPause::Load @0x1407e10c0,
    /// skillattackdata.cpp:423-433, from the attack element's first &lt;pause&gt; child): the own caster's hit pause and its
    /// camera shake (<see cref="SkillPauseEvent"/>).</summary>
    public SkillPause Pause;

    internal static SkillAttackData Load(XElement e, bool gms2Row = false, SkillIntern intern = null)
    {
        var a = new SkillAttackData { Gms2Row = gms2Row, Point = (string)e.Attribute("point") ?? "", TargetCount = Xml.Int(e, "targetCount"), AttackMethodType = Xml.Int(e, "attackMethodType"), BrokenOffence = Xml.Int(e, "brokenOffence"), BrokenForce = Xml.Float(e, "brokenForce"), MagicPathId = Xml.UInt(e, "magicPathID"), PointGroupId = Xml.UInt(e, "pointGroupID"), CubeMagicPathId = Xml.Int(e, "cubeMagicPathID") };
        if (e.Attribute("direction") != null) a.Direction = Xml.Int(e, "direction");
        if (e.Element("chain") is { } chain) a.ChainEffect = (string)chain.Attribute("effect") ?? "";
        if (e.Element("damage") is { } damage) { a.StateHitIgnore = Xml.Int(damage, "stateHitIgnore"); a.EffectHit = (string)damage.Attribute("effectHit") ?? ""; a.AttackMaterial = Xml.Int(damage, "attackMaterial"); }
        var r = new SkillRange();
        r.LoadElement(e);
        var w = new SkillArrow();
        w.Load(e);
        a.Pause = SkillPause.Load(e);
        if (intern == null) { a.Range = r; a.Arrow = w; return a; }
        a.Range = intern.Of(r);
        a.Arrow = intern.Of(w);
        return intern.Of(a);
    }
}

/// <summary>
/// An attack's &lt;pause pauseDuration pauseShakeDuration pauseAmp&gt; (SkillPause::Load @0x1407e10c0, skillattackdata.cpp:423-433;
/// the ctor :405 zeroes all three and XmlGetAttr leaves an absent attribute alone).
/// </summary>
public readonly record struct SkillPause(float Duration, float ShakeDuration, float Amp)
{
    /// <summary>SkillAttackData::HasPause @0x1407e19c0 (skillattackdata.cpp:547-555): a positive duration or shake duration.</summary>
    public bool Has => Duration > 0f || ShakeDuration > 0f;

    /// <summary>SkillPause::GetShakeRate @0x1407e1170 (:443-448): 1 / the shake duration when positive, else 1.</summary>
    public float ShakeRate => ShakeDuration > 0f ? 1f / ShakeDuration : 1f;

    internal static SkillPause Load(XElement attack) =>
        attack.Element("pause") is { } p ? new(Xml.Float(p, "pauseDuration"), Xml.Float(p, "pauseShakeDuration"), Xml.Float(p, "pauseAmp")) : default;
}

/// <summary>A &lt;condition&gt;&lt;weapon lh rh&gt; of a skill (SkillCondition::Load @0x1407e6f20, skilloverlapcompare.cpp:554).</summary>
public readonly record struct SkillWeapon(int LeftHand, int RightHand);

/// <summary>
/// &lt;basic&gt;&lt;condition&gt; (SkillCondition::Load @0x1407e6f20, skilloverlapcompare.cpp:522); the ctor (:443) leaves every flag 0.
/// The weapons are <see cref="SkillData.Weapons"/>.
/// </summary>
public sealed class SkillCondition
{
    public bool UseCoolDownShowUI, OnlyShadowWorld, OnlyFlyableMap, AllowBattleRidingState, OnlyBattleRidingState;
    /// <summary>The GMS2 &lt;beginCondition allowMapleSurvival&gt;: the skill can be cast on a Mushking Royale field. The Korean
    /// client has no such attribute.</summary>
    public bool AllowMapleSurvival;
    public int Sp;
    /// <summary>"defaultRechargingCooldownTime" (:528): the seconds between two uses of a charge skill (CanUseRechargeSkill).</summary>
    public float DefaultRechargingCooldownTime;
    public readonly List<uint> RequireEffect = new(), RequireMapCodes = new();
    public readonly List<int> HasNotAdditionalEffectGroup = new();

    // The rest only a GMS2 <beginCondition> has (skill::BeginCondition, tested by CSkillSystem::CheckConditions
    // @gms 0x140c42c60, skillsystem_gms2.cpp:499); a Korean row keeps the defaults, which its check does not read.
    /// <summary>"level": the lowest player level.</summary>
    public int Level;
    /// <summary>"gender": the only gender that may cast it; 2 for both.</summary>
    public int Gender = 2;
    /// <summary>"target": the skill needs a target in its range.</summary>
    public bool Target;
    /// <summary>&lt;stat hp&gt; and &lt;stat ep&gt;: what the player must have (with <see cref="Sp"/> the only stats the data uses).</summary>
    public int Hp, Ep;
    /// <summary>&lt;job code&gt;: the job groups, one of which the player must have.</summary>
    public readonly List<int> Jobs = new();
    /// <summary>&lt;item id count rank&gt;: items the bag must hold; rank 0 for any rarity.</summary>
    public readonly List<SkillNeedItem> Items = new();
    /// <summary>&lt;requireAchieveCodes id&gt; with the &lt;requireAchieveGrades grade&gt; of the same place; grade 0 (none given) is
    /// the trophy's highest one.</summary>
    public readonly List<SkillNeedAchieve> Achieves = new();
}

/// <summary>An item a GMS2 skill needs in the bag (skill::NeedItem).</summary>
public readonly record struct SkillNeedItem(int Id, int Rarity, int Count);
/// <summary>A trophy grade a GMS2 skill needs; grade 0 is the highest one.</summary>
public readonly record struct SkillNeedAchieve(int Id, int Grade);

/// <summary>
/// A &lt;combo&gt; block (Unk_SkillBlockA4::Load @0x140802ef0, skillleveldata.cpp:493): inputSkill, outputSkill, comboSkill,
/// chargingSkill and disableChargingAttackSkipFrame, read from the element's first &lt;combo&gt; child; all 0 without one.
/// The KMS client loads it from &lt;basic&gt; (SkillData::Load, skilloverlapcompare.cpp:874), one per skill; the GMS2 per-skill
/// files write it in every &lt;level&gt; instead (<see cref="SkillLevelData.Combo"/>).
/// </summary>
public sealed class SkillCombo
{
    public uint InputSkill { get; init; }
    public uint OutputSkill { get; init; }
    public bool ComboSkill { get; init; }
    /// <summary>chargingSkill (m_bChargingSkill): the skill state's m_b111 (StateSkill, stateskill.cpp:766).</summary>
    public bool ChargingSkill { get; init; }
    /// <summary>disableChargingAttackSkipFrame (skillleveldata.cpp:502): a released charging skill does not skip to its
    /// charging_attack key (StateSkill::vfunc_8, stateskill.cpp:705).</summary>
    public bool DisableChargingAttackSkipFrame { get; init; }
    /// <summary>The GMS2 &lt;combo comboOriginSkill&gt;; the KMS block has no such attribute (0). See <see cref="SkillData.OriginId"/>.</summary>
    public uint OriginSkill { get; init; }

    /// <summary>No &lt;combo&gt;: every field 0.</summary>
    public static readonly SkillCombo None = new();

    /// <summary>Unk_SkillBlockA4::Load @0x140802ef0 (skillleveldata.cpp:493-503) on <paramref name="parent"/>; null without a
    /// &lt;combo&gt; child.</summary>
    public static SkillCombo Load(XElement parent) => parent?.Element("combo") is not { } c ? null : new SkillCombo
    {
        InputSkill = Xml.UInt(c, "inputSkill"),
        OutputSkill = Xml.UInt(c, "outputSkill"),
        ComboSkill = Xml.Bool(c, "comboSkill"),
        ChargingSkill = Xml.Bool(c, "chargingSkill"),
        DisableChargingAttackSkipFrame = Xml.Bool(c, "disableChargingAttackSkipFrame"),
        OriginSkill = Xml.UInt(c, "comboOriginSkill"),
    };

    /// <summary>Unk_SkillBlockA4::FUN_140803040 @0x140803040 (skillleveldata.cpp:524): the output skill, 0 without an input skill.</summary>
    public uint SwapSkill => InputSkill == 0 ? 0 : OutputSkill;
    /// <summary>Unk_SkillBlockA4::GetOutputSkill @0x140802fc0 (skillleveldata.cpp:508): the output skill for the input skill, else
    /// the id.</summary>
    public uint Output(uint id) => id == InputSkill ? OutputSkill : id;
    /// <summary>Unk_SkillBlockA4::IsOutputSkill @0x140802ff0 (skillleveldata.cpp:516): 0 without an input skill, else the output
    /// skill is <paramref name="id"/>.</summary>
    public bool IsOutputSkill(uint id) => InputSkill != 0 && OutputSkill == id;
}

/// <summary>
/// An &lt;autoTargeting&gt; block (Unk_SkillBlock160::Load @0x140803140, skillleveldata.cpp:551): autoTargetingMaxDegree,
/// autoTargetingMaxDistance, autoTargetingMaxHeight and autoTargetUseMove. An absent block or attribute keeps the ctor's value
/// (Unk_SkillBlock160::Unk_SkillBlock160 @0x140803070, skillleveldata.cpp:532-538; XmlGetAttr leaves it alone): max degree 210,
/// the rest 0. The KMS client loads it from
/// &lt;basic&gt; (skilloverlapcompare.cpp:877); the GMS2 per-skill files write it in every &lt;level&gt; instead
/// (<see cref="SkillLevelData.AutoTarget"/>).
/// </summary>
public sealed class SkillAutoTargeting
{
    public float MaxDegree { get; init; } = 210f;
    public float MaxDistance { get; init; }
    public float MaxHeight { get; init; }
    public int UseMove { get; init; }

    /// <summary>No &lt;autoTargeting&gt;: the ctor's values (max degree 210, the rest 0).</summary>
    public static readonly SkillAutoTargeting None = new();

    /// <summary>Unk_SkillBlock160::Load on <paramref name="parent"/>'s first &lt;autoTargeting&gt; child; null without one.</summary>
    public static SkillAutoTargeting Load(XElement parent) => parent?.Element("autoTargeting") is not { } at ? null : new SkillAutoTargeting
    {
        MaxDegree = at.Attribute("autoTargetingMaxDegree") != null ? Xml.Float(at, "autoTargetingMaxDegree") : 210f,
        MaxDistance = Xml.Float(at, "autoTargetingMaxDistance"),
        MaxHeight = Xml.Float(at, "autoTargetingMaxHeight"),
        UseMove = Xml.Int(at, "autoTargetUseMove"),
    };
}

/// <summary>A &lt;changeSkill&gt; block (Unk_SkillBlockB0::Load @0x1408034a0, skillleveldata.cpp:600): the effect checks and the
/// skills they swap in, as comma lists. changeSkillCheckEffectCompareFunc (SkillCompareSign) is padded with 1 (equals) up to the
/// id count; when the levels, overlap counts or compare signs do not match the id count in number, all five lists are emptied.
/// The KMS client loads it from &lt;basic&gt; (skilloverlapcompare.cpp:875); the GMS2 per-skill files write one in every
/// &lt;level&gt; (<see cref="SkillLevelData.Change"/>).</summary>
public sealed class SkillChange
{
    public readonly List<uint> CheckEffectId = new(), CheckEffectOverlapCount = new(), ChangeSkillId = new();
    public readonly List<ushort> CheckEffectLevel = new();
    public readonly List<int> CheckEffectCompareFunc = new();
    /// <summary>autoChange (Unk_SkillBlockB0 m_eAutoChange, skillleveldata.cpp:609): 1 / 2 the skill state's auto change
    /// (StateSkill::FUN_1417f0570); the lists' length check does not clear it.</summary>
    public int AutoChange;
    /// <summary>The GMS2 &lt;changeSkill originSkillID&gt;; the KMS block has no such attribute (0). See <see cref="SkillData.OriginId"/>.</summary>
    public uint OriginSkill;
    /// <summary>The GMS2 &lt;changeSkill changeSkillLevel&gt; list: the level each ChangeSkillId is swapped in at. The KMS block has
    /// no such attribute (empty: the swap keeps the cast's level, MyPC::FUN_141526c80, mypc.cpp:2633). INFERRED from the GMS2
    /// data (no GMS2 reader in the decompiled source): of the 1,858 level rows with a swap list, 33 name another level than their own
    /// (10300191 and 10300251 levels 2-12 name 1), and each names a level the swapped-in skill has, which the cast's own level
    /// is not (10300198 and 10300253 have only level 1).</summary>
    public readonly List<ushort> ChangeSkillLevel = new();

    /// <summary>The ChangeSkillId at <paramref name="i"/>, 0 past the list's end.</summary>
    public uint ChangeSkillAt(int i) => i < ChangeSkillId.Count ? ChangeSkillId[i] : 0;
    /// <summary>The level ChangeSkillId <paramref name="i"/> is swapped in at: its changeSkillLevel when non-zero, else
    /// <paramref name="castLevel"/> (the KMS block's only answer).</summary>
    public ushort ChangeLevelAt(int i, ushort castLevel) => i < ChangeSkillLevel.Count && ChangeSkillLevel[i] != 0 ? ChangeSkillLevel[i] : castLevel;

    /// <summary>Unk_SkillBlockB0::Load @0x1408034a0 (skillleveldata.cpp:600-618) on <paramref name="parent"/>: its first
    /// &lt;changeSkill&gt; child's lists, the compare signs padded and the lists emptied on a count mismatch; an empty block
    /// without the child. Null when <paramref name="parent"/> is.</summary>
    public static SkillChange Load(XElement parent)
    {
        if (parent == null) return null;
        var change = new SkillChange();
        if (parent.Element("changeSkill") is { } ch)
        {
            static List<string> T(XElement e, string n) => Xml.Tokens((string)e.Attribute(n));
            change.CheckEffectId.AddRange(T(ch, "changeSkillCheckEffectID").Select(t => (uint)Xml.Atoi(t)));
            change.CheckEffectLevel.AddRange(T(ch, "changeSkillCheckEffectLevel").Select(t => (ushort)Xml.Atoi(t)));
            change.CheckEffectOverlapCount.AddRange(T(ch, "changeSkillCheckEffectOverlapCount").Select(t => (uint)Xml.Atoi(t)));
            change.ChangeSkillId.AddRange(T(ch, "changeSkillID").Select(t => (uint)Xml.Atoi(t)));
            change.AutoChange = Xml.Int(ch, "autoChange");
            change.CheckEffectCompareFunc.AddRange(T(ch, "changeSkillCheckEffectCompareFunc").Select(Xml.Atoi));
            change.OriginSkill = Xml.UInt(ch, "originSkillID");
            change.ChangeSkillLevel.AddRange(T(ch, "changeSkillLevel").Select(t => (ushort)Xml.Atoi(t)));
        }
        while (change.CheckEffectCompareFunc.Count < change.CheckEffectId.Count) change.CheckEffectCompareFunc.Add(1);
        if (change.CheckEffectLevel.Count != change.CheckEffectId.Count || change.CheckEffectOverlapCount.Count != change.CheckEffectId.Count
            || change.CheckEffectCompareFunc.Count != change.CheckEffectId.Count)
        {
            change.CheckEffectId.Clear(); change.CheckEffectLevel.Clear(); change.CheckEffectOverlapCount.Clear();
            change.CheckEffectCompareFunc.Clear(); change.ChangeSkillId.Clear(); change.ChangeSkillLevel.Clear();
        }
        return change;
    }
}

/// <summary>
/// A skill's &lt;push up back&gt; (Unk_SkillBlock170, skilloverlapcompare.h:164; m_fUp, m_fBack, 0 when absent): percents
/// CNpc::MakeDeadPhysXActor (FromPercent) times the killed npc's own push scales into the dead body's throw height and
/// distance (<see cref="NpcDeathPush"/>).
/// </summary>
public readonly record struct SkillPush(float Up, float Back)
{
    /// <summary>LoadPush: the &lt;push&gt; under <paramref name="parent"/>, null when there is none.</summary>
    public static SkillPush? Load(XElement parent) => parent?.Element("push") is not { } p ? null
        : new SkillPush(Xml.Float(p, "up"), Xml.Float(p, "back"));
}

/// <summary>One &lt;skill&gt; of skilldata/*.xml (SkillData::Load @0x1407e9130, commonfiles/skilloverlapcompare.cpp:814): the basic
/// block's parts the skill window and its tooltip read, and the levels.</summary>
public sealed class SkillData
{
    public uint Id, OriginIdRaw;
    public int MainType, AttackType, RangeType, Element;
    /// <summary>&lt;kinds releaseObjectWeapon&gt; (m_bReleaseObjectWeapon, skilloverlapcompare.cpp:847; the ctor's true, :670):
    /// the own pc's skill state lets the held item go on entering (StateSkill::vfunc_4, stateskill.cpp:481-483).</summary>
    public bool ReleaseObjectWeapon = true;
    public string Icon = "";
    /// <summary>m_nTooltip: the skill whose text the tooltip shows instead (ASTooltip::FUN_1409e1c50).</summary>
    public uint Tooltip;
    public ushort MaxLevelRaw;
    public readonly List<SkillWeapon> Weapons = new();
    public readonly SkillCondition Condition = new();
    /// <summary>The &lt;basic&gt;&lt;changeSkill&gt; block (skilloverlapcompare.cpp:875); empty on a GMS2 row, whose blocks are per
    /// level (<see cref="SkillLevelData.Change"/>, which a cast reads).</summary>
    public SkillChange Change = new();
    /// <summary>&lt;ui disableChangeSkillIconEffect&gt;.</summary>
    public bool DisableChangeSkillIconEffect;
    /// <summary>&lt;ui showCastingBar paramCastingBar&gt; (m_bShowCastingBar, m_spParamCastingBar, skilloverlapcompare.cpp:833-834):
    /// the own cast shows the casting bar (<see cref="SkillCastingBar"/>), with the escaped &lt;v .../&gt; attributes it
    /// sets on the bar's param (CXmlData::ParseValues; null without them).</summary>
    public bool ShowCastingBar;
    public Dictionary<string, string> ParamCastingBar;
    /// <summary>&lt;stateAttr rechargeMaxCount cooldownGroupID&gt;.</summary>
    public uint RechargeMaxCount, CooldownGroupId;
    /// <summary>&lt;stateAttr rechargeShareOrigin&gt; (skilloverlapcompare.cpp:870): the charges are kept under the origin skill.</summary>
    public bool RechargeShareOrigin;
    /// <summary>The GMS2 &lt;stateAttr rechargeOriginSkillID&gt; (skillbasic_gms2.cpp:307), 0 when absent and on a KMS row: the
    /// skill whose charges this one uses. <see cref="SkillDataTable"/> drops an id without a row.</summary>
    public uint RechargeOriginSkillId;
    /// <summary>The GMS2 &lt;kinds spRecoverySkill&gt; (skillbasic_gms2.cpp:192), a spirit recovery skill of the compact auto-cast
    /// (<see cref="CompactCast"/>). The KMS data has no such attribute.</summary>
    public bool SpRecoverySkill;
    /// <summary>The row is from the GMS2 per-skill files.</summary>
    public bool IsGms2Row;
    /// <summary>&lt;stateAttr ignoreReduceCooldown&gt; (m_bIgnoreReduceCooldown +0x81, skilloverlapcompare.cpp:868): the own
    /// cast's cooldown keeps out the cooldown-reduce stats (FUN_1417664e0, skillslot.cpp:2288).</summary>
    public bool IgnoreReduceCooldown;
    /// <summary>&lt;stateAttr superArmor superArmorApplyFieldType&gt; (m_nSuperArmor, m_eSuperArmorApplyFieldType,
    /// skilloverlapcompare.cpp:856-857): the armor a cast of the skill holds in StateSkill (<see cref="CastSuperArmor"/>) and
    /// the fields it counts in (0 everywhere, 2 on map type 9 only, else off it).</summary>
    public uint SuperArmor;
    public int SuperArmorApplyFieldType;

    /// <summary>
    /// CSkillRecord::GetSuperArmor @0x14175a210 (skillrecord.cpp:410-415): the skill's super armor when
    /// AdditionalCliList::FUN_1409726e0 lets it count in the field (<see cref="AdditionalBuffList.SuperArmorApplies"/>), else 0.
    /// </summary>
    /// <param name="mapType9">CFieldData::FUN_1403744a0 of the field id: its map type is 9.</param>
    public uint CastSuperArmor(bool mapType9) =>
        AdditionalBuffList.SuperArmorApplies(SuperArmor, SuperArmorApplyFieldType, mapType9) ? SuperArmor : 0;
    /// <summary>&lt;stateAttr autoTargeting autoTargetingType moveType keyIsDown useDefaultSkill useDefaultSkillID&gt; (:858-864).
    /// XmlGetAttr keeps the ctor's value for an absent attribute: autoTargeting is 1 (m_nAutoTargeting, SkillData::SkillData
    /// @0x1407e83a0, skilloverlapcompare.cpp:673), the rest 0.</summary>
    public int AutoTargeting = 1, MoveType;
    /// <summary>&lt;kinds jump&gt; (:841): the skill cast instead while jumping up or falling (GetCastSkillId).</summary>
    public uint Jump;
    /// <summary>&lt;kinds continue&gt; (:842), m_bContinue.</summary>
    public bool Continue;
    /// <summary>&lt;kinds unrideOnUse disableWater&gt; (skilloverlapcompare.cpp:846, :848): m_bUnrideOnUse, m_bDisableWater.</summary>
    public bool UnrideOnUseRaw, DisableWater;
    /// <summary>&lt;kinds immediateActive&gt; (:845), m_eImmediateActive read as a number (XmlValue): the chain type a press
    /// of this skill takes in a running skill state (<see cref="SkillFollow.MayFollow"/>).</summary>
    public int ImmediateActive;
    /// <summary>&lt;kinds groupIDs&gt; (m_nGroupIDs, skilloverlapcompare.cpp:850): the skill group the table indexes it under
    /// (SkillDataTable::GetGroupSkills @0x1407ee3b0, :1313).</summary>
    public uint GroupIds;
    /// <summary>&lt;basic paramStr&gt; (m_strParamStr, skilloverlapcompare.cpp:823, GetParamStr): an emotion skill's emotion name,
    /// which its state plays (StateEmotion::vfunc_4, stateemotionidle.cpp:225) and the Emote mode 2 send carries.</summary>
    public string ParamStr = "";
    /// <summary>&lt;basic param1&gt; (m_nParam1, skilloverlapcompare.cpp:822, GetParam1 @0x1407e9c90): a couple emotion's
    /// (main type 0xf) coupleEmotion.xml code (StateCoupleEmotion, statecoupleemotion.cpp:441); 0 when absent.</summary>
    public int Param1;
    /// <summary>&lt;kinds offsetNameTag&gt; (m_nOffsetNameTag, skilloverlapcompare.cpp:844): how far an emotion's states move the
    /// name tag (PCBase::FUN_141670330 / FUN_141670360, stateemotionidle.cpp:226-227).</summary>
    public int OffsetNameTag;
    /// <summary>How far an emotion's states move the HP bar (PCBase m_f174, FUN_141670360). The KMS client sets it from
    /// m_nOffsetNameTag too (stateemotionidle.cpp:230-231); the GMS2 client reads &lt;kinds offsetHPBar&gt; into the kinds block's
    /// +0x34 (the reader @0x14045d294, row +0xb4) and its emotion state sets the bar from it (the setter @0x140baef60 called
    /// @0x140c6238f and @0x140c63be9 with row +0xb4, the name tag @0x140baef50 with row +0xb0, offsetNameTag), so a GMS2 row
    /// keeps offsetHPBar, 0 when absent: the float reader @0x14049c8f0 leaves the field as it is without the attribute, and the
    /// block's ctor @0x14045cee0 zeroes +0x30..+0x37 (offsetNameTag and offsetHPBar). No GMS2 emotion row has offsetHPBar (only
    /// the glide skills 80010033 and 80010051), so on GMS2 an emotion moves the name tag but not the bar. Read from the GMS2 x64 dump's disassembly (not decompiled).</summary>
    public int OffsetHpBar;
    /// <summary>
    /// The GMS2 learned test's kind short cut (JobSystemCli::vfunc_2 @0x14057cc50 on the kinds block, row +0x80): kinds type 3
    /// (@0x14045d5d0, +8) or an emotionType of 1 or 2 with an emotion name (@0x14045d510: +0x24 in 1-2 and the +0x28 string's
    /// mfc140 test false; INFERRED: that test is IsEmpty). Null on a KMS row, whose client tests the main type instead
    /// (<see cref="JobSystem.IsBookSkillKind"/>). Read from the GMS2 x64 dump's disassembly (not decompiled).
    /// </summary>
    public bool? Gms2NotBookKind;
    /// <summary>The GMS2 &lt;kinds subType&gt; (Kinds::Load @gms 0x14045d110, skillbasic_gms2.cpp:176); 0 on a KMS row.</summary>
    public int Gms2SubType;
    /// <summary>The GMS2 &lt;kinds type&gt;: 0 active, 1 passive, 2 move, 3 a free skill; 0 on a KMS row.</summary>
    public int Gms2Type;
    /// <summary>kinds weaponDependency of a GMS2 row (SkillBasic::Kinds::Load @gms 0x14045d110): the skill stands for the normal
    /// attack of the weapon in the hand (<see cref="SlotWorld.WeaponSkill"/>). The KMS client reads no such attribute.</summary>
    public bool WeaponDependency;
    /// <summary>The bit of a "skillUseDisable" mask (a field's or an effect's) that forbids the skill: the main type in the KMS
    /// client (skillslot.cpp:3318), the sub type in the global one (skillsystem_gms2.cpp, CheckConditions).</summary>
    public uint DisableBit => 1u << (IsGms2Row ? Gms2SubType : MainType);
    /// <summary>The &lt;basic&gt;&lt;combo&gt; block (Unk_SkillBlockA4::Load, loaded from &lt;basic&gt;, skilloverlapcompare.cpp:874);
    /// <see cref="SkillCombo.None"/> on a GMS2 row, whose blocks are per level (<see cref="SkillLevelData.Combo"/>, which a
    /// cast reads).</summary>
    public SkillCombo Combo = SkillCombo.None;
    /// <summary>The &lt;basic&gt;&lt;push up back&gt; block (Unk_SkillBlock170::LoadPush @0x140802d50, skillleveldata.cpp:452, loaded from
    /// &lt;basic&gt;, skilloverlapcompare.cpp:878; 0 when absent); zero on a GMS2 row, whose blocks are per level
    /// (<see cref="SkillLevelData.Push"/>).</summary>
    public SkillPush Push;
    public uint AutoTargetingType, UseDefaultSkillId;
    public bool KeyIsDown, UseDefaultSkill;
    /// <summary>The &lt;basic&gt;&lt;autoTargeting&gt; block (Unk_SkillBlock160::Load, loaded from &lt;basic&gt;, :877);
    /// <see cref="SkillAutoTargeting.None"/> on a GMS2 row, whose blocks are per level (<see cref="SkillLevelData.AutoTarget"/>,
    /// which a cast reads).</summary>
    public SkillAutoTargeting AutoTarget = SkillAutoTargeting.None;
    /// <summary>&lt;basic&gt;&lt;magicControl enable&gt; (Unk_SkillBlock150::Load @0x140803860, skillleveldata.cpp:653, read as a number):
    /// a magic of a skill with 2 makes no region fill (CMagic::FUN_141461bd0 reads it as m_n538), and any value makes a cast's
    /// magics follow the cast's skill guide (CMagic::FUN_1414607e0, <see cref="Ms2.Ui.Hud.OwnTagMagics"/>). In both data sets one
    /// skill has the block, 10600211 (KMS: enable 2, moveSpeed 450, duration 5, no maxDistance; GMS2: enable 1, moveSpeed 450,
    /// duration 10, maxDistance 1200 in each of its 13 levels).</summary>
    public int MagicControlEnable;
    /// <summary>The block's moveSpeed (FromPercent, :659-660: 4.5 physics metres a second for 450) in field units a second, the
    /// skill guide's speed (CSkillMagicControlGuide m_fDc8, FUN_1410a5ea0, cubecraft_1.cpp:1320; StateSkillMagicControl::vfunc_3,
    /// stateskillmagiccontrol.cpp:95-100, moves it that far a second).</summary>
    public float MagicControlMoveSpeed;
    /// <summary>The block's maxDistance (:662), the guide's range from its create point (m_fDcc, cubecraft_1.cpp:1321); 0 (no
    /// attribute) keeps the guide in place (vfunc_125 returns at once).</summary>
    public float MagicControlMaxDistance;
    /// <summary>The block's duration in seconds (:661). The client reads it only in the row compare (skilloverlapcompare.cpp:775):
    /// the server ends the guide (the guide remove).</summary>
    public float MagicControlDuration;
    readonly Dictionary<ushort, SkillLevelData> levels = new();

    /// <summary>
    /// GMS2 per-skill files have no basic@mainType (the client's SkillData::Load reads it, skilloverlapcompare.cpp:821); they write
    /// &lt;kinds type subType state&gt; instead. INFERRED from the two data sets, 9391 skills in both (KMS2_DEV skilldata against GMS2 skill/):
    /// the pair is one-to-one with the KMS main type where it is not 0: (0,1) is 1 (64 of 64, the basic attacks), (0,2) 2, (3,3) 3,
    /// (0,4) 4, (3,5) 5, (1,x) 6 (passives, 141 of 141), (3,7) 7, (3,8) 17, (3,9) 18 or 19. KMS (0,0) rows are the main
    /// types 0, 14, 15 and 30, told apart by nothing in the GMS2 file, so they stay 0.
    /// Two pairs hold several main types, and the state name tells them apart (the state is the one the main type's action kind
    /// enters, FUN_1407e9bd0 skilloverlapcompare.cpp:965-980: 10 gosSummon, 11 gosSwimDash, 12 gosHold, 13 gosClimb):
    /// (0,6) is 11 with state gosSwimDash, 12 with gosHold, 13 with gosClimb and 0 with none (GM Strike), and (3,0) is 10 with
    /// gosSummon and 3 with none (the item skills); every one of the 25 shared (0,6) and (3,0) ids matches its KMS main type.
    /// (3,9) is read as 18; KMS has 18 or 19 there and the GMS2 kinds of the two are the same (94000005 and 94000006 are 19).
    /// IsItemCountKind (FUN_1407e9ea0, skilloverlapcompare.cpp:1082) is true for 18 and false for 19, so those two read as
    /// count kinds on GMS2 (STILL-OPEN: nothing in the GMS2 file tells them apart).
    /// Without it every GMS2 skill reads main type 0, a book skill kind, and the not-learnt check (JobSystemCli::vfunc_2) refuses
    /// the basic attacks, which are never in the book.
    /// </summary>
    internal static int GmsMainType(int type, int subType, string state = "") => (type, subType) switch
    {
        (0, 1) => 1, (0, 2) => 2, (0, 4) => 4,
        (0, 6) => state switch { "gosSwimDash" => 11, "gosHold" => 12, "gosClimb" => 13, _ => 0 },
        (1, _) => 6,
        (3, 0) => state == "gosSummon" ? 10 : 3,
        (3, 3) => 3, (3, 5) => 5, (3, 7) => 7, (3, 8) => 17, (3, 9) => 18,
        _ => 0,
    };

    /// <summary>The level's cooldown in ms: the KMS level@cooldown, else the GMS2 level/beginCondition@cooldownTime in seconds
    /// (seconds, rounded to a whole millisecond). 0 when neither is present.
    /// INFERRED: the conversion rests on one data fact, GMS2 skill 10000001 level 1 has cooldownTime="0.4" where the KMS row has
    /// cooldown="400"; the GMS2 exe's level reader is not in the decompiled source (no cooldownTime read found), so there is no client cite.</summary>
    static uint LevelCooldownMs(XElement l)
    {
        uint kms = Xml.UInt(l, "cooldown");
        if (kms != 0 || l.Element("beginCondition") is not { } bc) return kms;
        return (uint)Math.Max(0, Math.Round(Xml.Float(bc, "cooldownTime") * 1000, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// The condition block of a GMS2 per-skill file, which has no &lt;basic&gt;&lt;condition&gt;: GMS2 reads
    /// &lt;beginCondition&gt; per level (@0x140460d10, allowBattleRidingState @0x140460e8e). The first level's block populates
    /// <see cref="Condition"/> and <see cref="Weapons"/> as the skill default, and any level whose own &lt;beginCondition&gt;
    /// differs keeps its own <see cref="SkillLevelData.Condition"/> (e.g. 50101304 lv 3 and 50101315 lv 1 vs lv 2).
    /// </summary>
    static XElement Gms2Condition(List<XElement> levels, bool gms2Row) =>
        gms2Row ? levels.Select(l => l.Element("beginCondition")).FirstOrDefault(b => b != null) : null;

    static void LoadConditionInto(XElement cond, SkillCondition c, List<SkillWeapon> weapons = null, bool gms2Row = false)
    {
        c.UseCoolDownShowUI = Xml.Bool(cond, "useCoolDownShowUI");
        c.OnlyShadowWorld = Xml.Bool(cond, "onlyShadowWorld");
        c.OnlyFlyableMap = Xml.Bool(cond, "onlyFlyableMap");
        c.AllowBattleRidingState = Xml.Bool(cond, "allowBattleRidingState");
        c.OnlyBattleRidingState = Xml.Bool(cond, "onlyBattleRidingState");
        c.AllowMapleSurvival = Xml.Bool(cond, "allowMapleSurvival");
        c.Sp = Xml.Int(cond, "sp");
        // the GMS2 per-skill files keep it as <beginCondition><stat sp>; the KMS attribute stays first
        if (c.Sp == 0 && cond.Element("stat") is { } condStat) c.Sp = Xml.Int(condStat, "sp");
        c.DefaultRechargingCooldownTime = Xml.Float(cond, "defaultRechargingCooldownTime");
        foreach (var r in cond.Elements("requireEffect")) c.RequireEffect.Add(Xml.UInt(r, "code"));
        foreach (var r in cond.Elements("requireMapCodes")) c.RequireMapCodes.Add(Xml.UInt(r, "code"));
        foreach (var r in cond.Elements("hasNotAdditionalEffectGroup")) c.HasNotAdditionalEffectGroup.Add(Xml.Int(r, "id"));
        if (weapons != null)
            foreach (var w in cond.Elements("weapon")) weapons.Add(new SkillWeapon(Xml.Int(w, "lh"), Xml.Int(w, "rh")));
        if (!gms2Row) return;
        c.Level = Xml.Int(cond, "level");
        c.Gender = cond.Attribute("gender") != null ? Xml.Int(cond, "gender") : 2;
        c.Target = Xml.Bool(cond, "target");
        if (cond.Element("stat") is { } stat) (c.Hp, c.Ep) = (Xml.Int(stat, "hp"), Xml.Int(stat, "ep"));
        foreach (var j in cond.Elements("job")) c.Jobs.Add(Xml.Int(j, "code"));
        foreach (var i in cond.Elements("item"))
            if (Xml.Int(i, "id") is var id && id != 0) c.Items.Add(new SkillNeedItem(id, Xml.Int(i, "rank"), Xml.Int(i, "count")));
        var grades = cond.Elements("requireAchieveGrades").Select(g => Xml.Int(g, "grade")).ToList();
        int place = 0;
        foreach (var a in cond.Elements("requireAchieveCodes"))
        {
            int grade = place < grades.Count ? grades[place] : 0;
            place++;
            if (Xml.Int(a, "id") is var id && id != 0) c.Achieves.Add(new SkillNeedAchieve(id, grade));
        }
    }

    static bool SameCondition(SkillCondition a, SkillCondition b) =>
        a.UseCoolDownShowUI == b.UseCoolDownShowUI && a.OnlyShadowWorld == b.OnlyShadowWorld
        && a.OnlyFlyableMap == b.OnlyFlyableMap && a.AllowBattleRidingState == b.AllowBattleRidingState
        && a.OnlyBattleRidingState == b.OnlyBattleRidingState && a.AllowMapleSurvival == b.AllowMapleSurvival && a.Sp == b.Sp
        && a.DefaultRechargingCooldownTime == b.DefaultRechargingCooldownTime
        && a.RequireEffect.SequenceEqual(b.RequireEffect) && a.RequireMapCodes.SequenceEqual(b.RequireMapCodes)
        && a.HasNotAdditionalEffectGroup.SequenceEqual(b.HasNotAdditionalEffectGroup)
        && a.Level == b.Level && a.Gender == b.Gender && a.Target == b.Target && a.Hp == b.Hp && a.Ep == b.Ep
        && a.Jobs.SequenceEqual(b.Jobs) && a.Items.SequenceEqual(b.Items) && a.Achieves.SequenceEqual(b.Achieves);

    /// <summary>The rechargeMaxCount a &lt;skill&gt; element itself holds (basic/stateAttr); 0 without one.</summary>
    internal static uint OwnRechargeMaxCount(XElement skill) =>
        skill.Element("basic")?.Element("stateAttr") is { } state ? Xml.UInt(state, "rechargeMaxCount") : 0;

    /// <summary>
    /// SkillData::Load: id, originID; under &lt;basic&gt; mainType, &lt;ui&gt; icon / attackType / tooltip, &lt;kinds&gt; rangeType /
    /// element, &lt;condition&gt; weapons; then the levels FUN_14028faa0(skill, "level", "value") picks: a level below 1 ends the
    /// load (SkillLevelData::Load returns 0, the skill keeps the levels read so far), and the max level is the highest.
    /// A level's &lt;motion&gt; rows keep the parts the cooldown key reads; the additional effect loads are not read here (they
    /// count as loaded).
    /// </summary>
    /// <param name="gms2Row">The skill is from the GMS2 per-skill files (<see cref="SkillAttackData.Gms2Row"/>).</param>
    /// <param name="intern">Shares the attack and motion values the rows of one table repeat; null makes every one its own.</param>
    public static SkillData Load(XElement e, Func<XElement, string, string, List<XElement>> collect, bool gms2Row = false, SkillIntern intern = null)
    {
        var s = new SkillData { Id = Xml.UInt(e, "id"), OriginIdRaw = Xml.UInt(e, "originID"), IsGms2Row = gms2Row };
        var basic = e.Element("basic");
        if (basic == null) return s;
        s.MainType = basic.Attribute("mainType") == null && basic.Element("kinds") is { } k0 && k0.Attribute("type") != null
            ? GmsMainType(Xml.Int(k0, "type"), Xml.Int(k0, "subType"), (string)k0.Attribute("state") ?? "")
            : Xml.Int(basic, "mainType");
        if (basic.Attribute("mainType") == null && basic.Element("kinds") is { } ks && ks.Attribute("type") != null)
            s.Gms2StateKind = StateKind((string)ks.Attribute("state") ?? "");
        s.Param1 = Xml.Int(basic, "param1");
        s.ParamStr = (string)basic.Attribute("paramStr") ?? "";
        if (basic.Attribute("mainType") == null && basic.Element("kinds") is { } ek && Xml.Int(ek, "emotionType") is int emotionType && emotionType is 1 or 2)
        {
            // INFERRED (GMS2 per-skill files, no client reader): <kinds emotionType emotion> stands for the KMS mainType and
            // paramStr. Of the 173 emotion skills both data sets have, all 140 with emotionType 1 are KMS mainType 14 with
            // paramStr equal to emotion, and all 33 with emotionType 2 are mainType 15 (whose KMS paramStr is empty).
            s.MainType = emotionType == 1 ? 14 : 15;
            if (emotionType == 1) s.ParamStr = (string)ek.Attribute("emotion") ?? "";
            // INFERRED likewise: emotionType 2's emotion is the coupleEmotion.xml code the KMS row keeps in param1
            // (CoupleEmotionSweepTests compares the two data sets' rows)
            else s.Param1 = Xml.Int(ek, "emotion");
        }
        if (basic.Element("ui") is { } ui)
        {
            s.Icon = (string)ui.Attribute("icon") ?? "";
            s.AttackType = Xml.Int(ui, "attackType");
            s.Tooltip = Xml.UInt(ui, "tooltip");
            s.DisableChangeSkillIconEffect = Xml.Bool(ui, "disableChangeSkillIconEffect");
            s.ShowCastingBar = Xml.Bool(ui, "showCastingBar");
            s.ParamCastingBar = AdditionalLevelData.ParseValues((string)ui.Attribute("paramCastingBar"));
        }
        if (basic.Element("kinds") is { } kinds)
        {
            s.RangeType = Xml.Int(kinds, "rangeType");
            s.Element = Xml.Int(kinds, "element");
            s.Jump = Xml.UInt(kinds, "jump");
            s.Continue = Xml.Bool(kinds, "continue");
            s.UnrideOnUseRaw = Xml.Bool(kinds, "unrideOnUse");
            s.DisableWater = Xml.Bool(kinds, "disableWater");
            s.ReleaseObjectWeapon = Xml.GetBool(kinds, "releaseObjectWeapon", true);
            s.ImmediateActive = Xml.Int(kinds, "immediateActive");
            s.GroupIds = Xml.UInt(kinds, "groupIDs");
            s.OffsetNameTag = Xml.Int(kinds, "offsetNameTag");
            s.SpRecoverySkill = gms2Row && Xml.Int(kinds, "spRecoverySkill") != 0;
            s.OffsetHpBar = gms2Row ? Xml.Int(kinds, "offsetHPBar") : s.OffsetNameTag;
            if (gms2Row) (s.Gms2Type, s.Gms2SubType, s.WeaponDependency) = (Xml.Int(kinds, "type"), Xml.Int(kinds, "subType"), Xml.Int(kinds, "weaponDependency") != 0);
            if (gms2Row)
                s.Gms2NotBookKind = Xml.Int(kinds, "type") == 3
                    || Xml.Int(kinds, "emotionType") is 1 or 2 && !string.IsNullOrEmpty((string)kinds.Attribute("emotion"));
        }
        s.Combo = SkillCombo.Load(basic) ?? SkillCombo.None;
        s.Push = SkillPush.Load(basic) ?? default;
        if (basic.Element("stateAttr") is { } state)
        {
            s.SuperArmor = Xml.UInt(state, "superArmor");
            s.SuperArmorApplyFieldType = Xml.Int(state, "superArmorApplyFieldType");
            s.RechargeMaxCount = OwnRechargeMaxCount(e);
            s.CooldownGroupId = Xml.UInt(state, "cooldownGroupID");
            s.RechargeShareOrigin = Xml.Bool(state, "rechargeShareOrigin");
            if (gms2Row) s.RechargeOriginSkillId = Xml.UInt(state, "rechargeOriginSkillID");
            s.IgnoreReduceCooldown = Xml.Bool(state, "ignoreReduceCooldown");
            if (state.Attribute("autoTargeting") != null) s.AutoTargeting = Xml.Int(state, "autoTargeting");
            s.AutoTargetingType = Xml.UInt(state, "autoTargetingType");
            s.MoveType = Xml.Int(state, "moveType");
            s.KeyIsDown = Xml.Bool(state, "keyIsDown");
            s.UseDefaultSkill = Xml.Bool(state, "useDefaultSkill");
            s.UseDefaultSkillId = Xml.UInt(state, "useDefaultSkillID");
        }
        s.AutoTarget = SkillAutoTargeting.Load(basic) ?? SkillAutoTargeting.None;
        if (basic.Element("magicControl") is { } mc)
        {
            s.MagicControlEnable = Xml.Int(mc, "enable");
            s.MagicControlMoveSpeed = Xml.Float(mc, "moveSpeed");
            s.MagicControlDuration = Xml.Float(mc, "duration");
            s.MagicControlMaxDistance = Xml.Float(mc, "maxDistance");
        }
        s.Change = SkillChange.Load(basic);
        var levelRows = collect(e, "level", "value");
        bool hasBasicCondition = basic.Element("condition") != null;
        if ((basic.Element("condition") ?? Gms2Condition(levelRows, gms2Row)) is { } cond)
            LoadConditionInto(cond, s.Condition, s.Weapons, gms2Row);
        foreach (var l in levelRows)
        {
            var lv = new SkillLevelData
            {
                Level = (ushort)Xml.Int(l, "value"),
                Sp = Xml.Int(l, "sp"),
                Ep = Xml.Int(l, "ep"),
                CooldownMs = LevelCooldownMs(l),
                StringParam = (string)l.Attribute("stringParam") ?? "",
                Meso = Xml.Int(l, "meso"),
                Skill = s,
                HasSequenceName = l.Elements("motion").Any(m => !string.IsNullOrEmpty((string)m.Attribute("sequenceName"))),
            };
            if (gms2Row)
                foreach (var a in l.Elements("conditionSkill")) lv.Additional.Add((Xml.UInt(a, "skillID"), (ushort)Xml.Int(a, "level")));
            else
                foreach (var a in l.Elements("actionAdditional")) lv.Additional.Add((Xml.UInt(a, "additionalID"), (ushort)Xml.Int(a, "level")));
            foreach (var m in l.Elements("motion"))
            {
                var md = new SkillMotionData { SequenceName = (string)m.Attribute("sequenceName") ?? "", MoveType = Xml.Int(m, "movetype"), LoopCount = Xml.Int(m, "loopCount"), MoveDistance = Xml.Float(m, "movedistance"), KeyMove = Xml.Float(m, "keyMove"), SelfInputCombo = (string)m.Attribute("selfInputCombo") ?? "",
                    WeaponSequenceName = (string)m.Attribute("weaponSequenceName") ?? "",
                    TagEffects = Ms2.Formats.World.SkillMotion.ParseTagEffects((string)m.Attribute("strTagEffects")) };
                if (m.Attribute("sequenceSpeed") != null) md.SequenceSpeed = Xml.Float(m, "sequenceSpeed");
                foreach (var a in m.Elements("attack")) md.Attacks.Add(SkillAttackData.Load(a, gms2Row, intern));
                lv.Motions.Add(intern != null ? intern.Of(md) : md);
            }
            // the GMS2 per-skill files move the costs into level/consume (@money, stat@sp, stat@ep); the KMS attributes stay first
            if (l.Element("consume") is { } consume)
            {
                var cs = consume.Element("stat");
                if (lv.Sp == 0 && cs != null) lv.Sp = Xml.Int(cs, "sp");
                if (lv.Ep == 0 && cs != null) lv.Ep = Xml.Int(cs, "ep");
                if (lv.Meso == 0) lv.Meso = Xml.Int(consume, "money");
                lv.UseItem = Xml.Int(consume, "useItem") != 0;
            }
            // the GMS2 per-skill files: the level's own combo and changeSkill blocks when <basic> has none
            // (Ms2.Formats.World.SkillTable.LevelBlock); a KMS row's levels keep the basic ones
            if (Ms2.Formats.World.SkillTable.BlockParent(e, l, "combo") is { } comboFrom && comboFrom != basic)
                lv.Combo = SkillCombo.Load(comboFrom);
            if (Ms2.Formats.World.SkillTable.BlockParent(e, l, "changeSkill") is { } changeFrom && changeFrom != basic)
                lv.Change = SkillChange.Load(changeFrom);
            if (Ms2.Formats.World.SkillTable.BlockParent(e, l, "push") is { } pushFrom && pushFrom != basic)
                lv.Push = SkillPush.Load(pushFrom) ?? default;
            if (Ms2.Formats.World.SkillTable.BlockParent(e, l, "autoTargeting") is { } targetFrom && targetFrom != basic)
                lv.AutoTarget = SkillAutoTargeting.Load(targetFrom);
            if (!hasBasicCondition && gms2Row && l.Element("beginCondition") is { } lbc)
            {
                var lc = new SkillCondition();
                LoadConditionInto(lbc, lc, gms2Row: true);
                if (!SameCondition(lc, s.Condition)) lv.Condition = lc;
            }
            if (gms2Row && l.Element("glideProperty") is { } glide) lv.OnGroundDisable = Xml.Bool(glide, "onGroundDisable");
            if (s.OriginIdRaw == 0 && s.Gms2OriginSkill == 0)
                s.Gms2OriginSkill = lv.Change.OriginSkill != 0 ? lv.Change.OriginSkill : lv.Combo.OriginSkill;
            if (lv.Level < 1) return s;
            s.levels[lv.Level] = lv;
            s.MaxLevelRaw = Math.Max(s.MaxLevelRaw, lv.Level);
        }
        return s;
    }

    /// <summary>Every level read, in no order (the data sweeps).</summary>
    public IEnumerable<SkillLevelData> Levels => levels.Values;

    /// <summary>GetLevelData @0x1407e90a0 (:805).</summary>
    public SkillLevelData GetLevelData(int level) => level is >= 0 and <= ushort.MaxValue && levels.TryGetValue((ushort)level, out var l) ? l : null;
    /// <summary>The condition block for <paramref name="level"/> (GMS2 per-level &lt;beginCondition&gt; when present, else <see cref="Condition"/>).</summary>
    public SkillCondition ConditionAt(ushort level) => levels.TryGetValue(level, out var l) ? l.Condition : Condition;
    /// <summary>
    /// GetOriginId @0x1407e9b50 (:947): originID, else the id. A GMS2 per-skill file has no root originID; its levels write
    /// &lt;changeSkill originSkillID&gt; and &lt;combo comboOriginSkill&gt; (<see cref="Gms2OriginSkill"/>), which stand for it.
    /// </summary>
    public uint OriginId => OriginIdRaw != 0 ? OriginIdRaw : Gms2OriginSkill != 0 ? Gms2OriginSkill : Id;
    /// <summary>
    /// A GMS2 row's origin: the first level read (file order) with a nonzero &lt;changeSkill originSkillID&gt;, else
    /// &lt;combo comboOriginSkill&gt;; 0 on a KMS row (or a row with a root originID). INFERRED from the two data sets (the GMS2 exe's
    /// skill reader is not in the decompiled source): of the GMS2 skills whose KMS row has an originID, 257 match it this way
    /// and 3 do not; taking comboOriginSkill first matches 250 (the 7 skills whose two attributes differ all follow
    /// originSkillID). No skill's levels name two different nonzero origins; one (11000262) has it only in its first 7 levels.
    /// </summary>
    public uint Gms2OriginSkill;
    /// <summary>GetRechargeId @0x1407e9b90 (skilloverlapcompare.cpp:956): the origin id when the charges are shared, else the id.
    /// GMS2 @0x140464dd0 (skilldata_gms2.cpp:229): the row's rechargeOriginSkillID when that skill exists, else the id.</summary>
    public uint RechargeId => RechargeOriginSkillId != 0 ? RechargeOriginSkillId : RechargeShareOrigin ? OriginId : Id;
    /// <summary>FUN_1407e9de0 (:1053): main type 6 is a passive skill.</summary>
    public bool IsPassive => MainType == 6;
    /// <summary>IsEmotion @0x1407e9d30 (:1018): main types 14 and 15.</summary>
    public bool IsEmotion => MainType is 14 or 15;
    /// <summary>FUN_1407e9d70 (:1035): main types 3, 5, 7, 10, 17, 18, 19 (the item / ride / pet / glide kinds).</summary>
    public bool IsItemKind => MainType is 3 or 5 or 7 or 10 or 17 or 18 or 19;
    /// <summary>The skills whose ride off names the item they come from (mypc.cpp, FUN_141525580): every item skill on Korean data; on
    /// global data (@0x140b4f600) only a glider, type 3 with sub type 7.</summary>
    public bool RidesOffWithItem => IsGms2Row ? Gms2Type == 3 && Gms2SubType == 7 : IsItemKind;
    /// <summary>IsUnrideOnUse @0x1407e9e20 (:1060): main types 1, 4, 7, 11-15, 17-19, else unrideOnUse. The global client asks
    /// unrideOnUse alone (@0x140b4f600).</summary>
    public bool IsUnrideOnUse => IsGms2Row ? UnrideOnUseRaw : MainType is 1 or 4 or 7 or 11 or 12 or 13 or 14 or 15 or 17 or 18 or 19 || UnrideOnUseRaw;
    /// <summary>FUN_1407e9ef0 (:1097): main types 17, 18, 19.</summary>
    public bool IsShutdownKind => MainType is 17 or 18 or 19;
    /// <summary>FUN_1407e9ea0 (:1082): main types 3, 5, 17, 18.</summary>
    public bool IsItemCountKind => MainType is 3 or 5 or 17 or 18;
    /// <summary>FUN_1407e9bd0 (:965): the action of main types 7, 10, 11, 12, 13 (0x1e glide, 0x26, 0x1c, 0x20, 0x1d climb), else 0.</summary>
    public int ActionKind => Gms2StateKind ?? MainType switch { 7 => 0x1e, 10 => 0x26, 11 => 0x1c, 12 => 0x20, 13 => 0x1d, _ => 0 };

    /// <summary>
    /// A GMS2 per-skill row's action kind: its &lt;kinds state&gt; names the player state the skill enters, and the action kind
    /// is that state's id (the KMS action kinds 0x1c, 0x1d, 0x1e, 0x20 and 0x26 are the ids of gosSwimDash, gosClimb, gosGlide,
    /// gosHold and gosSummon, state.cpp:873-884 and the name table in globalheaderstatics.cpp:82-95), 0 when the row names none
    /// or another state. Null on a KMS row, whose kind comes from the main type (FUN_1407e9bd0). The GMS2 rows have no main
    /// type, so a main type read from the pair alone gave GM Strike, climb, grab and a plain attack the swim dash (the main type now
    /// reads the state name too, <see cref="GmsMainType"/>). INFERRED from the data (the GMS2 exe's
    /// skill reader is not in the decompiled source): the state names match the KMS action kind of every id both sets have.
    /// </summary>
    public int? Gms2StateKind;

    internal static int StateKind(string state) => state switch
    {
        "gosSwimDash" => 0x1c, "gosClimb" => 0x1d, "gosGlide" => 0x1e, "gosHold" => 0x20, "gosSummon" => 0x26, _ => 0,
    };
    /// <summary>
    /// FUN_1407ea030 (skilloverlapcompare.cpp:1156): the autoTargeting block's key (Unk_SkillBlock160::GetKey,
    /// skillleveldata.cpp:571: useMove + maxHeight &lt;&lt; 1 + maxDistance &lt;&lt; 11 + maxDegree &lt;&lt; 22, each float cut to u64), plus
    /// autoTargetingType &lt;&lt; 32, autoTargeting &lt;&lt; 34 and moveType &lt;&lt; 35, of the &lt;basic&gt; block (<see cref="TargetingKeyOf"/>
    /// takes a level's).
    /// </summary>
    public ulong TargetingKey => TargetingKeyOf(AutoTarget);

    /// <summary><see cref="TargetingKey"/> with the autoTargeting block <paramref name="a"/> (a level's, <see cref="SkillLevelData.AutoTarget"/>).</summary>
    public ulong TargetingKeyOf(SkillAutoTargeting a)
    {
        ulong k = (ulong)(long)a.UseMove;
        k += (ulong)a.MaxHeight << 1;
        k += (ulong)a.MaxDistance << 11;
        k += (ulong)a.MaxDegree << 22;
        k += (ulong)AutoTargetingType << 32;
        k += (ulong)((long)AutoTargeting << 34);
        k += (ulong)((long)MoveType << 35);
        return k;
    }

    /// <summary>GetCooldownKey @0x1407e9c40 (:985): the cooldown group in the high word, the id in the low one.</summary>
    public ulong CooldownKey => ((ulong)CooldownGroupId << 32) | Id;
}

/// <summary>
/// SkillDataTable (skilloverlapcompare.cpp:1195): every skilldata/*.xml file (FindSkillFiles: ./Data/Xml/SkillData), each
/// &lt;skill&gt; under &lt;ms2&gt; added by id, a later one replacing (AddSkill :1295). The client loads the files in parallel, so
/// which of two rows with the same id stays is not fixed; here the files go in name order. Over the data a skill's row is made at
/// its first lookup (<see cref="SkillElements"/>); over documents (the tests) they are all read at the first one.
/// </summary>
public sealed class SkillDataTable : Ms2.Formats.World.ISkillRowSource
{
    readonly Func<IEnumerable<XDocument>> files;
    readonly Func<XElement, string, string, List<XElement>> collect;
    Dictionary<uint, SkillData> skills;

    public static readonly SkillDataTable Empty = new(() => Array.Empty<XDocument>(), (_, _, _) => new List<XElement>());

    /// <param name="files">The skilldata documents, in load order.</param>
    /// <param name="collect">FUN_14028faa0 over the &lt;level&gt; elements.</param>
    /// <param name="each">Also given each &lt;skill&gt; element as it is read, before its row is made (another table of the
    /// same files reads its own rows from it, so the files are read once); may be null.</param>
    /// <param name="gms2Rows">The files are the GMS2 per-skill files (<see cref="SkillAttackData.Gms2Row"/>).</param>
    public SkillDataTable(Func<IEnumerable<XDocument>> files, Func<XElement, string, string, List<XElement>> collect, Action<XElement> each = null,
        bool gms2Rows = false)
    {
        this.files = files;
        this.collect = collect;
        this.each = each;
        this.gms2Rows = gms2Rows;
    }

    /// <param name="elements">The files' elements, asked for at the first lookup; a skill's row is made from its own at its first lookup.</param>
    public SkillDataTable(Func<SkillElements> elements, Func<XElement, string, string, List<XElement>> collect, Action<XElement> each, bool gms2Rows)
        : this(() => Array.Empty<XDocument>(), collect, each, gms2Rows) => this.elements = elements;

    readonly Action<XElement> each;
    readonly bool gms2Rows;

    readonly object loadLock = new();

    readonly Func<SkillElements> elements;
    /// <summary>The rows made one by one from the files' elements, with what their reads share.</summary>
    sealed class OneByOne(SkillElements elements)
    {
        public readonly SkillElements Elements = elements;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<uint, SkillData> Rows = new();
        public readonly SkillIntern Intern = new();
        public bool Whole;
    }
    OneByOne oneByOne;
    volatile bool asked;

    /// <summary>The rows of a table that reads skill by skill; null for one that reads the files.</summary>
    OneByOne Single()
    {
        if (asked || elements == null) return oneByOne;
        lock (loadLock)
        {
            if (asked) return oneByOne;
            oneByOne = new OneByOne(elements());
            asked = true;
            return oneByOne;
        }
    }

    /// <summary>The table reads skill by skill, each at its first lookup.</summary>
    public bool ById => Single() != null;

    /// <summary>The ids of the skills the files hold.</summary>
    public IEnumerable<uint> Ids => Single() is { } one ? one.Elements.Ids : All().Keys;

    /// <summary>Reads skill <paramref name="id"/> unless it is read already; false for one the files do not hold. A table that
    /// reads whole files reads them all.</summary>
    public bool Read(uint id) => Row(id) != null;

    SkillData Row(uint id)
    {
        if (Single() is not { } one) return All().TryGetValue(id, out var row) ? row : null;
        if (one.Rows.TryGetValue(id, out var s)) return s;
        if (!one.Elements.Has(id)) return null;
        lock (loadLock) return ReadOne(one, id);
    }

    // under the lock: one reader at a time fills this table and the ones each feeds, and the shared values
    SkillData ReadOne(OneByOne one, uint id)
    {
        if (one.Rows.TryGetValue(id, out var s)) return s;
        if (one.Elements.Element(id) is not { } e) return null;     // its own file holds no skill
        s = SkillData.Load(e, collect, gms2Rows, one.Intern);
        each?.Invoke(e);
        if (gms2Rows && s.RechargeOriginSkillId != 0)
        {
            // as ShareCharges: the origin's own count, whatever origin it names itself
            if (one.Elements.Element(s.RechargeOriginSkillId) is { } origin) s.RechargeMaxCount = SkillData.OwnRechargeMaxCount(origin);
            else s.RechargeOriginSkillId = 0;
        }
        one.Rows[id] = s;       // last: a lookup without the lock finds the other tables filled too
        return s;
    }

    /// <summary>Every row of a table that reads skill by skill.</summary>
    ICollection<SkillData> Whole(OneByOne one)
    {
        if (!Volatile.Read(ref one.Whole))
            lock (loadLock)
            {
                foreach (uint id in one.Elements.Ids) ReadOne(one, id);
                Volatile.Write(ref one.Whole, true);
            }
        return one.Rows.Values;
    }

    /// <summary>Reads every skill now (a worker thread may do it ahead of the first lookup); a lookup that comes while it reads waits for the one read.</summary>
    public void Load() => Every();

    ICollection<SkillData> Every() => Single() is { } one ? Whole(one) : All().Values;

    volatile bool failed;
    /// <summary>The last read of the files threw (a later lookup reads them again; one that succeeds clears it).</summary>
    public bool Failed => failed;

    Dictionary<uint, SkillData> All()
    {
        if (Volatile.Read(ref skills) is { } done) return done;
        lock (loadLock)
        {
            if (skills != null) return skills;
            Dictionary<uint, SkillData> d;
            try { d = Read(); }
            catch { failed = true; throw; }
            failed = false;
            Volatile.Write(ref skills, d);
            return d;
        }
    }

    Dictionary<uint, SkillData> Read()
    {
        var d = new Dictionary<uint, SkillData>();
        var intern = new SkillIntern();
        foreach (var doc in files())        // LoadSkillFile @0x1407ee530 (:1277)
        {
            if (doc?.Root is not { } root || root.Name != "ms2") continue;
            foreach (var e in root.Elements("skill"))
            {
                each?.Invoke(e);
                var s = SkillData.Load(e, collect, gms2Rows, intern);
                d[s.Id] = s;
            }
        }
        if (gms2Rows) ShareCharges(d);
        return d;
    }

    /// <summary>
    /// The GMS2 rows that use another skill's charges (<see cref="SkillData.RechargeOriginSkillId"/>): GetRechargeMaxCount
    /// @0x140464d60 (skilldata_gms2.cpp:217) gives the origin row's own count, whatever origin that row names itself, and an
    /// origin without a row leaves the skill its own charges.
    /// </summary>
    static void ShareCharges(Dictionary<uint, SkillData> d)
    {
        var shared = new List<(SkillData Skill, uint Max)>();
        foreach (var s in d.Values)
        {
            if (s.RechargeOriginSkillId == 0) continue;
            if (d.TryGetValue(s.RechargeOriginSkillId, out var origin)) shared.Add((s, origin.RechargeMaxCount));
            else s.RechargeOriginSkillId = 0;
        }
        foreach (var (s, max) in shared) s.RechargeMaxCount = max;
    }

    /// <summary>The rows are the GMS2 per-skill files: the GMS2 client's skill rules hold for them.</summary>
    public bool IsGms2 => gms2Rows;

    /// <summary>Every skill read, in no order (the data sweeps).</summary>
    public IEnumerable<SkillData> Values => Every();

    /// <summary>GetSkillData @0x1407ee1d0 (:1233): null for 0 or an unknown id.</summary>
    public SkillData GetSkillData(uint id) => id != 0 ? Row(id) : null;

    /// <summary>Every row read (SkillDataTable's map), in no order.</summary>
    public IEnumerable<SkillData> Rows => Every();

    /// <summary>GetSkillLevelData @0x1407ee2f0 (:1246).</summary>
    public SkillLevelData GetSkillLevelData(uint id, int level) => GetSkillData(id)?.GetLevelData(level);
}

/// <summary>The job and skill tables together, with the job table's max level cap (SkillData::FUN_1407e9ac0).</summary>
public sealed class SkillTables
{
    public readonly JobTable Jobs;
    public readonly SkillDataTable Skills;

    public static readonly SkillTables Empty = new(JobTable.Empty, SkillDataTable.Empty);

    public SkillTables(JobTable jobs, SkillDataTable skills) { Jobs = jobs ?? JobTable.Empty; Skills = skills ?? SkillDataTable.Empty; }

    public SkillData GetSkillData(uint id) => Skills.GetSkillData(id);

    /// <summary>SkillData::FUN_1407e9ac0 @0x1407e9ac0 (skilloverlapcompare.cpp:923): the job table's maxLevel when set, else the
    /// skill's highest level.</summary>
    public ushort MaxLevel(SkillData s)
    {
        ushort cap = Jobs.GetSkillMaxLevel(s.Id);
        return cap != 0 ? cap : s.MaxLevelRaw;
    }
}

/// <summary>
/// One object per value of the attack parts and motions a table's rows repeat (a skill's levels mostly repeat their motions and
/// attacks: 35k attacks of the KMS rows), kept while the table reads. Values are compared field by field, floats by their bits
/// (so nothing is merged that a reader could tell apart); the rows' readers never change these objects. An attack is compared
/// after its range and arrow were shared, a motion after its attacks were, so those compare by reference.
/// </summary>
public sealed class SkillIntern
{
    readonly Dictionary<SkillRange, SkillRange> ranges = new(new RangeValue());
    readonly Dictionary<SkillArrow, SkillArrow> arrows = new(new ArrowValue());
    readonly Dictionary<SkillAttackData, SkillAttackData> attacks = new(new AttackValue());
    readonly Dictionary<SkillMotionData, SkillMotionData> motions = new(new MotionValue());

    internal SkillRange Of(SkillRange v) => ranges.TryAdd(v, v) ? v : ranges[v];
    internal SkillArrow Of(SkillArrow v) => arrows.TryAdd(v, v) ? v : arrows[v];
    internal SkillAttackData Of(SkillAttackData v) => attacks.TryAdd(v, v) ? v : attacks[v];
    internal SkillMotionData Of(SkillMotionData v)
    {
        if (motions.TryGetValue(v, out var kept)) return kept;
        v.Attacks.TrimExcess();
        motions.Add(v, v);
        return v;
    }

    /// <summary>How many objects each kind kept (the sweeps' count of distinct values).</summary>
    internal (int Ranges, int Arrows, int Attacks, int Motions) Counts => (ranges.Count, arrows.Count, attacks.Count, motions.Count);

    static int B(float f) => BitConverter.SingleToInt32Bits(f);
    static bool F(float a, float b) => B(a) == B(b);
    static bool V(Vector3 a, Vector3 b) => F(a.X, b.X) && F(a.Y, b.Y) && F(a.Z, b.Z);

    internal sealed class RangeValue : IEqualityComparer<SkillRange>
    {
        public bool Equals(SkillRange x, SkillRange y) => ReferenceEquals(x, y) || x != null && y != null
            && x.Shape == y.Shape && F(x.Distance, y.Distance) && F(x.Height, y.Height) && F(x.Width, y.Width) && F(x.EndWidth, y.EndWidth)
            && V(x.Add, y.Add) && V(x.Offset, y.Offset) && F(x.ZRotateDegree, y.ZRotateDegree)
            && x.IncludeCaster == y.IncludeCaster && x.ApplyTarget == y.ApplyTarget && x.CastTarget == y.CastTarget && x.IgnoreNpcRanks == y.IgnoreNpcRanks
            && x.TargetSelectType == y.TargetSelectType && x.TargetHasBuffId == y.TargetHasBuffId && x.TargetHasBuffOverlapCount == y.TargetHasBuffOverlapCount
            && x.TargetHasNotBuffId == y.TargetHasNotBuffId && x.TargetHasBuffOwner == y.TargetHasBuffOwner && x.TargetSelectParty == y.TargetSelectParty
            && x.TargetSelectGuild == y.TargetSelectGuild && x.TargetStatCompare == y.TargetStatCompare && x.TargetStatCompareFunction == y.TargetStatCompareFunction;
        public int GetHashCode(SkillRange r) => HashCode.Combine(r.Shape, B(r.Distance), B(r.Height), B(r.Width), B(r.Add.Z), B(r.Offset.Y), r.ApplyTarget, r.TargetSelectType);
    }

    internal sealed class ArrowValue : IEqualityComparer<SkillArrow>
    {
        public bool Equals(SkillArrow x, SkillArrow y) => ReferenceEquals(x, y) || x != null && y != null
            && x.Overlap == y.Overlap && x.NonTarget == y.NonTarget && x.BounceType == y.BounceType && x.BounceCount == y.BounceCount
            && F(x.BounceRadius, y.BounceRadius) && x.BounceOverlap == y.BounceOverlap && x.RayPhysxTest == y.RayPhysxTest
            && V(x.Collision, y.Collision) && V(x.CollisionAdd, y.CollisionAdd) && x.Explosion == y.Explosion && x.Effect == y.Effect
            && x.EffectRemain == y.EffectRemain && x.EffectDestroy == y.EffectDestroy && x.TargetKeepEffect == y.TargetKeepEffect
            && x.EffectInvoke == y.EffectInvoke && x.RayType == y.RayType && x.EffectRay == y.EffectRay;
        public int GetHashCode(SkillArrow a) => HashCode.Combine(a.Overlap, a.NonTarget, a.BounceType, B(a.Collision.X), a.Effect, a.EffectRemain, a.EffectRay);
    }

    internal sealed class AttackValue : IEqualityComparer<SkillAttackData>
    {
        public bool Equals(SkillAttackData x, SkillAttackData y) => ReferenceEquals(x, y) || x != null && y != null
            && x.Point == y.Point && x.TargetCount == y.TargetCount && x.Direction == y.Direction && x.AttackMethodType == y.AttackMethodType
            && x.Gms2Row == y.Gms2Row && x.BrokenOffence == y.BrokenOffence && F(x.BrokenForce, y.BrokenForce) && x.MagicPathId == y.MagicPathId
            && x.PointGroupId == y.PointGroupId && x.CubeMagicPathId == y.CubeMagicPathId && x.StateHitIgnore == y.StateHitIgnore
            && x.EffectHit == y.EffectHit && x.AttackMaterial == y.AttackMaterial && x.ChainEffect == y.ChainEffect && ReferenceEquals(x.Range, y.Range) && ReferenceEquals(x.Arrow, y.Arrow)
            && F(x.Pause.Duration, y.Pause.Duration) && F(x.Pause.ShakeDuration, y.Pause.ShakeDuration) && F(x.Pause.Amp, y.Pause.Amp);
        public int GetHashCode(SkillAttackData a) => HashCode.Combine(a.Point, a.TargetCount, a.MagicPathId, a.PointGroupId, a.EffectHit,
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a.Range), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a.Arrow));
    }

    internal sealed class MotionValue : IEqualityComparer<SkillMotionData>
    {
        public bool Equals(SkillMotionData x, SkillMotionData y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.SequenceName != y.SequenceName || x.WeaponSequenceName != y.WeaponSequenceName
                || !F(x.SequenceSpeed, y.SequenceSpeed) || x.MoveType != y.MoveType || x.LoopCount != y.LoopCount
                || !F(x.MoveDistance, y.MoveDistance) || !F(x.KeyMove, y.KeyMove) || x.SelfInputCombo != y.SelfInputCombo
                || x.Attacks.Count != y.Attacks.Count || !SameTags(x.TagEffects, y.TagEffects)) return false;
            for (int i = 0; i < x.Attacks.Count; i++)
                if (!ReferenceEquals(x.Attacks[i], y.Attacks[i])) return false;
            return true;
        }
        static bool SameTags(IReadOnlyDictionary<string, string> x, IReadOnlyDictionary<string, string> y)
        {
            if ((x?.Count ?? 0) != (y?.Count ?? 0)) return false;
            if (x == null || y == null) return true;
            foreach (var (k, v) in x)
                if (!y.TryGetValue(k, out var w) || v != w) return false;
            return true;
        }

        public int GetHashCode(SkillMotionData m)
        {
            var h = new HashCode();
            h.Add(m.SequenceName); h.Add(m.MoveType); h.Add(m.LoopCount); h.Add(B(m.SequenceSpeed)); h.Add(m.Attacks.Count);
            h.Add(m.TagEffects?.Count ?? 0);
            foreach (var a in m.Attacks) h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a));
            return h.ToHashCode();
        }
    }
}
