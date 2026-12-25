using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// One StateSkill's m_strSequence (stateskill.cpp:2241, :2249): the sequence its last motion start played, kept past the
/// state. Each body that registers a StateSkill keeps its own: a PC (pc.cpp:682) and the ridee it rides (ridee.cpp:370), so
/// a cast on a mount does not change the rider's, and every remote PC and ridee has one of its own.
/// </summary>
public sealed class CastSequenceMemory
{
    /// <summary>m_strSequence: the last start's sequence, null before the first.</summary>
    public string Last { get; private set; }

    /// <summary>
    /// StateSkill::FUN_1417f0940 (stateskill.cpp:2241-2249) for a motion start of <paramref name="sequence"/>: bNoBlend
    /// (<see cref="SkillMotion.StartsForced"/>, or without a motion row the same sequence again), then m_strSequence takes the
    /// sequence.
    /// </summary>
    public bool Start(SkillMotion motion, string sequence, bool immediateActive)
    {
        bool forced = motion != null ? motion.StartsForced(Last, immediateActive) : sequence == Last;
        Last = sequence;
        return forced;
    }

    /// <summary>The StateSkill a cast of a PC runs (PCBase::vfunc_59, pcbase.cpp:1107-1110): the ridee's while it rides
    /// (<paramref name="ridee"/> not null), else the PC's own.</summary>
    public static CastSequenceMemory Owner(CastSequenceMemory pc, CastSequenceMemory ridee) => ridee ?? pc;
}

/// <summary>One motion of a skill level: the animation sequence it plays, its effect file and what the attack points name.</summary>
/// <summary>
/// The first attack's &lt;range&gt; shape on a motion (Unk_RangeShape::Load @0x1408003b0,
/// unit_1408001f0_skillrangeandtarget.cpp:67; CSkillCollisionManager::Create @0x1417551b0,
/// skillcollisionmanager.cpp:239-287): box 1, cylinder 2, frustum 3, hole_cylinder 4, none 0.
/// </summary>
public readonly record struct SkillRegionRange(
    int Shape, float Distance, float Width, float EndWidth, float Height,
    float AddX, float AddY, float AddZ,
    float OffsetX, float OffsetY, float OffsetZ,
    float ZRotateDegree)
{
    public bool Valid => Shape is >= 1 and <= 4;

    internal static SkillRegionRange Parse(XElement attack)
    {
        var r = attack?.Element("range");
        if (r == null) return default;
        int shape = ((string)r.Attribute("rangeType")) switch
        {
            "box" => 1,
            "cylinder" => 2,
            "frustum" => 3,
            "hole_cylinder" => 4,
            _ => 0,
        };
        if (shape == 0) return default;
        ParseVec3((string)r.Attribute("rangeAdd"), out float ax, out float ay, out float az);
        ParseVec3((string)r.Attribute("rangeOffset"), out float ox, out float oy, out float oz);
        return new SkillRegionRange(
            shape,
            SkillTable.FloatAttr(r, "distance"),
            SkillTable.FloatAttr(r, "width"),
            SkillTable.FloatAttr(r, "endWidth"),
            SkillTable.FloatAttr(r, "height"),
            ax, ay, az, ox, oy, oz,
            SkillTable.FloatAttr(r, "rangeZRotateDegree"));
    }

    static void ParseVec3(string raw, out float x, out float y, out float z)
    {
        x = y = z = 0f;
        if (string.IsNullOrEmpty(raw)) return;
        var p = raw.Split(',');
        if (p.Length != 3) return;
        float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x);
        float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y);
        float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out z);
    }
}

public sealed class SkillMotion
{
    public string SequenceName;          // e.g. Attack_01_A; the sequence of the actor's kfm / the player's kf
    /// <summary>SkillMotionData::m_bDoesPlayIdleOnSkillEnd ("doesPlayIdleOnSkillEnd", XmlQuery, skillleveldata.cpp:1203; true
    /// without it, :1017): an npc's StateSkill goes to idle when the level's last motion ended (stateskill.cpp:2951-2958).</summary>
    public bool DoesPlayIdleOnSkillEnd = true;
    /// <summary>SkillMotionData::m_nStartNoneBlendDelay ("startNoneBlendDelay", skillleveldata.cpp:1204): not 0 plays the
    /// sequence forced from its start (StateSkill::FUN_1417f0940, stateskill.cpp:2242-2243).</summary>
    public int StartNoneBlendDelay;

    /// <summary>
    /// StateSkill::FUN_1417f0940's bNoBlend (stateskill.cpp:2241-2247): the motion's sequence plays forced from its start, with
    /// no blend from what the body played (PlayAnimation's third argument; CAnimationManager::PlayAnimation, then
    /// NiActorManager::SetTargetAnimation, whose bForce runs Reset() first, so the next Update activates the sequence at once,
    /// exe 0x1409a20a0), when it is the state's last sequence again (m_strSequence, <paramref name="lastSequence"/>), the
    /// motion has a startNoneBlendDelay, it does not play idle on the skill's end, or the skill is immediateActive
    /// (SkillData m_eImmediateActive not 0, <paramref name="immediateActive"/>).
    /// </summary>
    public bool StartsForced(string lastSequence, bool immediateActive) =>
        SequenceName == lastSequence || StartNoneBlendDelay != 0 || !DoesPlayIdleOnSkillEnd || immediateActive;
    public string MotionEffect;          // effect xml path (Xml pack effect/...), may be null
    /// <summary>
    /// SkillMotionData::m_mapTagEffects ("strTagEffects", skillleveldata.cpp:1180-1188): a text key of the motion's sequence to
    /// the effect xml StateSkill::TextKeyEvent plays on the caster when the key comes (stateskill.cpp:795-834). Null without
    /// any. See <see cref="ParseTagEffects"/>.
    /// </summary>
    public Dictionary<string, string> TagEffects;

    /// <summary>
    /// The tag effect list as SkillMotionData::Load splits it: the attribute's "," tokens (CString::Tokenize, empty ones
    /// skipped, nothing trimmed), each split on "=" the same way; a token of exactly two parts maps its first to its second
    /// (CRBMap::SetAt, so a later key replaces an earlier one; keys compare case-sensitively). Null for no pairs.
    /// </summary>
    public static Dictionary<string, string> ParseTagEffects(string attr)
    {
        if (string.IsNullOrEmpty(attr)) return null;
        Dictionary<string, string> map = null;
        foreach (var tag in attr.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = tag.Split('=', StringSplitOptions.RemoveEmptyEntries);
            if (pair.Length != 2) continue;
            (map ??= new Dictionary<string, string>(StringComparer.Ordinal))[pair[0]] = pair[1];
        }
        return map;
    }
    public List<string> HitEffects = new();   // damage effectHit paths of its attack points
    /// <summary>SkillMotionData::m_nLoopCount ("loopCount", skillleveldata.cpp:1196): the loops StateSkill repeats between
    /// the sequence's "loopstart" and "loopend" keys (FUN_1417f0940 takes it as m_nRepeat).</summary>
    public int LoopCount;
    /// <summary>Each &lt;attack&gt;'s "point" in order (SkillAttackData::m_strPoint, skillattackdata.cpp:575; "" without one):
    /// GetAttackDataAt(i)'s text key.</summary>
    public List<string> AttackPoints = new();
    /// <summary>
    /// The motion's move, as SkillMotionData::Load (skillleveldata.cpp:1189-1194) reads it from the &lt;motion&gt; itself:
    /// "movetype" (m_eMoveType: 0 linear, 1 arc, 2 blink, 3 move, the motion controller StateSkill::vfunc_4 picks), "keyMove"
    /// (m_fAC) and "movedistance" (m_fB8), the units CSkillRecord::FUN_141759b60 spreads over a move phase, "moveangle"
    /// (m_fMoveAngle, degrees) and "ignoreCollisionGroups" (m_nIgnoreCollisionGroups).
    /// </summary>
    public int MoveType;
    public float KeyMove, MoveDistance, MoveAngle;
    /// <summary>"sequenceSpeed" (m_fSequenceSpeed, skillleveldata.cpp:1162; 1 without one, :1006): the speed
    /// StateSkill::GetMotionSpeedScale scales by the owner's attack speed.</summary>
    public float SequenceSpeed = 1f;
    public uint IgnoreCollisionGroups;
    /// <summary>
    /// The motion's other effect files and flags, as SkillMotionData::Load (@0x140808350, skillleveldata.cpp:1163-1175)
    /// reads them; its launch-option gate (Unk_LaunchOptions::FUN_1406af020, launchoptions.cpp:78-81) is always true.
    /// The region skill object (CRegionSkillObject) uses them: SplashInvokeEffect (+0x30) on a hit, LoopEffect (+0x38) as its
    /// second loop, SplashEndEffect (+0x48) on the reset, SplashDurationCastEffect (+0x98) once after the start tick,
    /// IgnoreOptimalHideCastEffect (+0xa0) to show them also for a non-local owner, SplashCastEffectStartDelay (+0xa1) to
    /// list the points instead of spawning at once (skilloverlapcompare.h:211-222).
    /// </summary>
    public string LoopEffect, SplashInvokeEffect, SplashEndEffect, SplashDurationCastEffect;
    public bool IgnoreOptimalHideCastEffect, SplashCastEffectStartDelay;
    /// <summary>Whether <see cref="EndEffect"/> also shows on a player the optimizer hides: the GMS2 data's own
    /// "IgnoreOptimalHideEndEffect" (CSkillRecord::IgnoresOptimalHideEndEffect, @gms 0x140c36130). The Korean data has no such
    /// attribute, and that client asks the cast effect's flag (stateskill.cpp:543), so it stands in.</summary>
    public bool IgnoreOptimalHideEndEffect;
    /// <summary>Whether any &lt;attack&gt;&lt;range applyTarget&gt; of this motion targets friendly units (bit 2 of
    /// CBaseCollision::FilterTarget @0x1409ff8d0, basecollision.cpp:784; Unk_RangeProperty::LoadElement @0x140800b50,
    /// unit_1408001f0_skillrangeandtarget.cpp:158).</summary>
    public bool FriendlyTarget;
    /// <summary>The motion's "endEffect", "loopKeepEffect" and "loopEndEffect" (skillleveldata.cpp:1168, :1171-1172):
    /// StateSkill inserts the end effect at the state's exit (stateskill.cpp:536-545), keeps the loop keep effect from the
    /// sequence's "startLoopKeepEffect" key (StartLoopEffect :2358-2372) and inserts the loop end effect at its
    /// "endLoopKeepEffect" key (PlayLoopEndEffect :2376-2388). Null without the attribute.</summary>
    public string EndEffect, LoopKeepEffect, LoopEndEffect;
    /// <summary>The motion's push cylinder (SkillMotionData::Load, skillleveldata.cpp:1197-1201), the force zone
    /// <see cref="ForceZone"/> reads; all 0 without the attributes.</summary>
    public PushCylinder PushCylinder;
    /// <summary>The motion's first attack &lt;range&gt; shape (CRegionSkillObject::Init calls
    /// CSkillCollisionManager::Create(m_spSkill, 0, 0, ...) at regionskillobject.cpp:181,196). All 0 when absent.</summary>
    public SkillRegionRange AttackRange;
    /// <summary>SkillMotionData's "holdWeapon" and "faceTarget" (skillleveldata.cpp:1196, :1202; m_nHoldWeapon +0xc4,
    /// m_nFaceTarget +0xec), both 1 without the attribute (the constructor @0x1408073a0, :1009, :1018). StateSkill::vfunc_15
    /// @0x1417e92c0 (stateskill.cpp:1095-1102) answers HoldWeapon for the skill state (1 with no motion).</summary>
    public int HoldWeapon = 1, FaceTarget = 1;
    /// <summary>SkillMotionData::m_strWeaponSequenceName ("weaponSequenceName", skillleveldata.cpp:1178; "" without it): the
    /// prefix PC::FUN_141658d20 (pc.cpp:1779-1797) returns while the PC is in a skill state (0x10) playing this motion.</summary>
    public string WeaponSequenceName = "";
    /// <summary>The effect files of the motion's attacks that SkillDataTableCli::PreloadSkill (@0x140aae720,
    /// skilldatatablecli.cpp:143-162) loads ahead, per &lt;attack&gt; in file order: its &lt;arrow&gt; "effect", "effectRemain",
    /// "effectDestroy" and "targetKeepEffect" (SkillArrow::Load, skillattackdata.cpp:114-117) and its &lt;damage&gt; "effectHit" and
    /// "effectRemain" (SkillDamage::Load, :263-264); the empty ones are left out.</summary>
    public string[] AttackEffects = Array.Empty<string>();
    /// <summary>The skills of the attacks' &lt;actionSkill&gt; rows (SkillAttackData::m_vSkill, skillattackdata.cpp:614-620;
    /// SkillActionSkill::Load skillleveldata.cpp:293: "skillID" and "level" lists, pair by pair), which PreloadSkill queues for
    /// their own preload (:163-174). The GMS2 per-skill files write them as &lt;conditionSkill splash="1"&gt;. INFERRED from the
    /// data (the GMS2 exe's reader is not decompiled): on attacks, 7351 of 7362 splash 1 rows name a skill file, and the KMS
    /// rows never have the element.</summary>
    public (int Id, int Level)[] ActionSkills = Array.Empty<(int, int)>();
    /// <summary>The additional effects of the attacks' &lt;actionAdditional&gt; rows (SkillAttackData::m_vAdditional,
    /// skillattackdata.cpp:607-613; SkillActionAdditional::Load skillleveldata.cpp:342: "additionalID" and "level"), which
    /// PreloadSkill hands to PreloadAdditional (:175-180). The GMS2 per-skill files write them as &lt;conditionSkill&gt; with
    /// splash 0 and "skillID" (INFERRED as above: 13310 of 13545 splash 0 rows name an additionaleffect file).</summary>
    public (int Id, int Level)[] ActionAdditionals = Array.Empty<(int, int)>();

    static readonly XName ActionSkillName = "actionSkill", ActionAdditionalName = "actionAdditional", ConditionSkillName = "conditionSkill";

    /// <summary>Adds the effect files of <paramref name="attack"/> to <paramref name="into"/> (made on first use), in this order:
    /// its &lt;arrow&gt; effect, effectRemain, effectDestroy and targetKeepEffect, then its &lt;damage&gt; effectHit and
    /// effectRemain. Unset and empty attributes are left out.</summary>
    internal static void AttackEffectRows(XElement attack, ref List<string> into)
    {
        if (attack.Element("arrow") is { } arrow)
        {
            AddEffect(ref into, arrow, "effect");
            AddEffect(ref into, arrow, "effectRemain");
            AddEffect(ref into, arrow, "effectDestroy");
            AddEffect(ref into, arrow, "targetKeepEffect");
        }
        if (attack.Element("damage") is { } damage)
        {
            AddEffect(ref into, damage, "effectHit");
            AddEffect(ref into, damage, "effectRemain");
        }
    }

    /// <summary>Adds attribute <paramref name="name"/> of <paramref name="e"/> to <paramref name="into"/> (made on first use)
    /// when it is set and not empty.</summary>
    static void AddEffect(ref List<string> into, XElement e, string name)
    {
        if ((string)e.Attribute(name) is { Length: > 0 } f) (into ??= new()).Add(f);
    }

    /// <summary>Adds the chain rows of <paramref name="parent"/> (an attack or a level) to the lists, made on first use. Skills
    /// (with <paramref name="withSkills"/>): its &lt;actionSkill&gt; pairs (KMS), then its &lt;conditionSkill splash="1"&gt; ones
    /// (GMS2). Additionals: its &lt;actionAdditional&gt; rows (KMS), then its &lt;conditionSkill&gt; rows that are not splash 1
    /// (GMS2). Walks the child nodes without an iterator: the table reads every skill row on the field load.</summary>
    internal static void ChainRows(XElement parent, bool withSkills, ref List<(int Id, int Level)> skills,
        ref List<(int Id, int Level)> additionals)
    {
        for (var n = parent.FirstNode; n != null; n = n.NextNode)
            if (n is XElement e)
            {
                if (withSkills && e.Name == ActionSkillName) Pairs(e, "skillID", ref skills);
                else if (e.Name == ActionAdditionalName) Pairs(e, "additionalID", ref additionals);
            }
        for (var n = parent.FirstNode; n != null; n = n.NextNode)
            if (n is XElement e && e.Name == ConditionSkillName)
            {
                if ((string)e.Attribute("splash") != "1") Pairs(e, "skillID", ref additionals);
                else if (withSkills) Pairs(e, "skillID", ref skills);
            }
    }

    /// <summary>Adds the ids of the comma list <paramref name="idName"/> with the same place of the "level" list (1 past its
    /// end), as XmlSplit fills m_arrSkillID and m_arrLevel; 0 ids are left out.</summary>
    static void Pairs(XElement e, string idName, ref List<(int Id, int Level)> into)
    {
        ReadOnlySpan<char> ids = (string)e.Attribute(idName), levels = (string)e.Attribute("level");
        bool levelsLeft = true;
        while (true)
        {
            int ic = ids.IndexOf(',');
            var id = ic < 0 ? ids : ids[..ic];
            var lv = ReadOnlySpan<char>.Empty;
            bool hasLevel = levelsLeft;
            if (levelsLeft)
            {
                int lc = levels.IndexOf(',');
                lv = lc < 0 ? levels : levels[..lc];
                if (lc < 0) levelsLeft = false; else levels = levels[(lc + 1)..];
            }
            if (int.TryParse(id.Trim(), out int i) && i != 0)
                (into ??= new()).Add((i, hasLevel && int.TryParse(lv.Trim(), out int l) ? l : 1));
            if (ic < 0) break;
            ids = ids[(ic + 1)..];
        }
    }

    /// <summary>Two motions with the same value in every field (lists and the tag map by their items, floats by their bits):
    /// the table keeps one object for them (a skill's levels mostly repeat their motions), which no reader changes.</summary>
    internal sealed class SameValue : IEqualityComparer<SkillMotion>
    {
        public static readonly SameValue Instance = new();
        static bool F(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
        static bool Map(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            foreach (var (k, v) in a)
                if (!b.TryGetValue(k, out var w) || v != w) return false;
            return true;
        }

        public bool Equals(SkillMotion x, SkillMotion y) => ReferenceEquals(x, y) || x != null && y != null
            && x.SequenceName == y.SequenceName && x.DoesPlayIdleOnSkillEnd == y.DoesPlayIdleOnSkillEnd && x.StartNoneBlendDelay == y.StartNoneBlendDelay
            && x.MotionEffect == y.MotionEffect && Map(x.TagEffects, y.TagEffects) && x.HitEffects.SequenceEqual(y.HitEffects)
            && x.LoopCount == y.LoopCount && x.AttackPoints.SequenceEqual(y.AttackPoints) && x.MoveType == y.MoveType
            && F(x.KeyMove, y.KeyMove) && F(x.MoveDistance, y.MoveDistance) && F(x.MoveAngle, y.MoveAngle) && F(x.SequenceSpeed, y.SequenceSpeed)
            && x.IgnoreCollisionGroups == y.IgnoreCollisionGroups && x.LoopEffect == y.LoopEffect && x.SplashInvokeEffect == y.SplashInvokeEffect
            && x.SplashEndEffect == y.SplashEndEffect && x.SplashDurationCastEffect == y.SplashDurationCastEffect
            && x.IgnoreOptimalHideCastEffect == y.IgnoreOptimalHideCastEffect && x.SplashCastEffectStartDelay == y.SplashCastEffectStartDelay
            && x.IgnoreOptimalHideEndEffect == y.IgnoreOptimalHideEndEffect
            && x.FriendlyTarget == y.FriendlyTarget
            && x.EndEffect == y.EndEffect && x.LoopKeepEffect == y.LoopKeepEffect && x.LoopEndEffect == y.LoopEndEffect
            && F(x.PushCylinder.VelH, y.PushCylinder.VelH) && F(x.PushCylinder.VelV, y.PushCylinder.VelV) && F(x.PushCylinder.Outer, y.PushCylinder.Outer)
            && F(x.PushCylinder.Inner, y.PushCylinder.Inner) && F(x.PushCylinder.Height, y.PushCylinder.Height)
            && x.AttackRange.Shape == y.AttackRange.Shape && F(x.AttackRange.Distance, y.AttackRange.Distance)
            && F(x.AttackRange.Width, y.AttackRange.Width) && F(x.AttackRange.EndWidth, y.AttackRange.EndWidth)
            && F(x.AttackRange.Height, y.AttackRange.Height)
            && F(x.AttackRange.AddX, y.AttackRange.AddX) && F(x.AttackRange.AddY, y.AttackRange.AddY) && F(x.AttackRange.AddZ, y.AttackRange.AddZ)
            && F(x.AttackRange.OffsetX, y.AttackRange.OffsetX) && F(x.AttackRange.OffsetY, y.AttackRange.OffsetY) && F(x.AttackRange.OffsetZ, y.AttackRange.OffsetZ)
            && F(x.AttackRange.ZRotateDegree, y.AttackRange.ZRotateDegree)
            && x.HoldWeapon == y.HoldWeapon && x.FaceTarget == y.FaceTarget && x.WeaponSequenceName == y.WeaponSequenceName
            && x.AttackEffects.AsSpan().SequenceEqual(y.AttackEffects) && x.ActionSkills.AsSpan().SequenceEqual(y.ActionSkills)
            && x.ActionAdditionals.AsSpan().SequenceEqual(y.ActionAdditionals);

        public int GetHashCode(SkillMotion m) => HashCode.Combine(m.SequenceName, m.MotionEffect, m.LoopCount, m.MoveType,
            m.AttackPoints.Count, m.HitEffects.Count, BitConverter.SingleToInt32Bits(m.SequenceSpeed), m.WeaponSequenceName);
    }
}

/// <summary>
/// What StateSkill reads of a skill's &lt;basic&gt;: &lt;stateAttr moveType movingInMovekey&gt; (SkillData::Load,
/// skilloverlapcompare.cpp:860, :870: m_nMoveType, m_bMovingInMovekey) and whether &lt;magicControl enable&gt; is set
/// (Unk_SkillBlock150::Load @0x140803860, skillleveldata.cpp:653-665: m_block150.m_eEnable != 0).
/// </summary>
public readonly record struct SkillStateMove(int MoveType, bool MovingInMovekey, bool MagicControl);

public sealed class SkillLevelRow
{
    public int Level;
    /// <summary>The level's combo chargingSkill (<see cref="SkillTable.ChargingSkill"/>): the &lt;basic&gt; block's on a KMS row, the
    /// level's own on a GMS2 row (<see cref="SkillTable.BlockParent"/>).</summary>
    public bool ChargingSkill;
    public List<SkillMotion> Motions = new();
    /// <summary>The level's own &lt;actionAdditional&gt; rows (SkillLevelData::m_vAdditional, skillleveldata.cpp:944-949), which
    /// PreloadSkill hands to PreloadAdditional after the motions (skilldatatablecli.cpp:184-185); GMS2: the level's
    /// &lt;conditionSkill&gt; rows that are not splash 1 (<see cref="SkillMotion.ChainRows"/>).</summary>
    public (int Id, int Level)[] ActionAdditionals = Array.Empty<(int, int)>();
}

/// <summary>The reader of the skill files that fills a table by <see cref="SkillTable.Add"/>, for a table that may ask it for
/// one skill. Every member is called from any thread.</summary>
public interface ISkillRowSource
{
    /// <summary>It reads skill by skill; false: it reads every skill at once.</summary>
    bool ById { get; }
    /// <summary>Reads skill <paramref name="id"/> unless it is read already (a caller waits while another thread reads it);
    /// false when the files hold no such skill.</summary>
    bool Read(uint id);
    /// <summary>Reads every skill not read yet.</summary>
    void Load();
    /// <summary>The ids of the files' skills.</summary>
    IEnumerable<uint> Ids { get; }
}

/// <summary>Skill rows from the Xml pack (skilldata/*.xml): id -> levels -> motions. Only what the replay needs.</summary>
public sealed class SkillTable
{
    /// <summary>A skill's level rows and what its &lt;basic&gt; block says.</summary>
    sealed record Skill(List<SkillLevelRow> Levels, SkillStateMove Move, bool Charging, bool NotKeepEffect, bool ImmediateActive, bool NotBattle);

    // concurrent: with a source that reads skill by skill, a lookup on one thread runs beside another thread's Add
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, Skill> skills = new();
    readonly ISkillRowSource source;
    // one object per motion value (Add keeps the first): the KMS rows hold 22.8k motions, most of them a level repeating the last
    readonly Dictionary<SkillMotion, SkillMotion> motions = new(SkillMotion.SameValue.Instance);
    public int Count => All().Count;
    /// <summary>The skills it has rows of so far; <see cref="Count"/> reads the rest first.</summary>
    internal int ReadCount => skills.Count;

    /// <summary>Skill <paramref name="id"/>, read now when the <see cref="source"/> reads skill by skill and has not read it
    /// yet; null when the files hold no such skill.</summary>
    Skill Of(int id) => skills.TryGetValue(id, out var s) ? s
        : source is { ById: true } && source.Read((uint)id) && skills.TryGetValue(id, out s) ? s : null;

    System.Collections.Concurrent.ConcurrentDictionary<int, Skill> All()
    {
        if (source is { ById: true }) source.Load();
        return skills;
    }

    /// <summary>A per-skill file's text in the shape the skilldata rows have: the recorded GMS2 data holds a motion's attributes in a child
    /// &lt;motionProperty&gt; and names an attack's children rangeProperty, arrowProperty, damageProperty and pauseProperty (skilldata: attributes on
    /// &lt;motion&gt;, &lt;range&gt;, &lt;arrow&gt;, &lt;damage&gt;, &lt;pause&gt;); the attribute names are the same. Not mapped, and so read as 0 / none: the cooldown
    /// (level/beginCondition@cooldownTime, skilldata level@cooldown) and the weapon condition (level/beginCondition/weapon, skilldata basic/condition/weapon),
    /// which have no recording to check the mapping against. The per-skill files also write &lt;magicControl&gt; in every &lt;level&gt;
    /// and never in &lt;basic&gt; (skilldata: basic/magicControl, one per skill, the skill's m_block150 that StateSkill::vfunc_4 tests,
    /// stateskill.cpp:496-497); the first level's one is copied into a basic that has none. In the GMS2 data that is one skill,
    /// 10600211, the same in all its levels. STILL-OPEN: the GMS2 client's own read of the per-level element is not traced.
    /// Text that does not parse comes back unchanged.</summary>
    public static string ToSkillRows(string xml)
    {
        if (xml.IndexOf("Property", StringComparison.Ordinal) < 0 && xml.IndexOf("<magicControl", StringComparison.Ordinal) < 0) return xml;
        XDocument d;
        try { d = XDocument.Parse(xml); } catch { return xml; }
        ToSkillRows(d);
        return d.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The same mapping on a parsed file, in place.</summary>
    public static void ToSkillRows(XDocument d)
    {
        foreach (var e in d.Descendants().ToList())
        {
            switch (e.Name.LocalName)
            {
                case "rangeProperty": e.Name = "range"; break;
                case "arrowProperty": e.Name = "arrow"; break;
                case "damageProperty": e.Name = "damage"; break;
                case "pauseProperty": e.Name = "pause"; break;
                case "motion":
                    // the motion's own attributes win; the property child's attributes and children move up onto the motion
                    foreach (var mp in e.Elements("motionProperty").ToList())
                    {
                        foreach (var at in mp.Attributes()) if (e.Attribute(at.Name) == null) e.SetAttributeValue(at.Name, at.Value);
                        mp.Remove();
                        foreach (var c in mp.Nodes().ToList()) e.Add(c);
                    }
                    break;
            }
        }
        // The first level's element stands for every level: in the GMS2 data the one such skill has the same element in all
        // its levels, which MagicControlLevelsAgree checks (a test runs it over the whole per-skill list). STILL-OPEN: levels
        // that disagree would need the client's per-level read, which is not traced; the first level's value is kept then too.
        foreach (var basic in d.Descendants("basic").ToList())
            if (basic.Element("magicControl") == null && basic.Parent?.Element("level")?.Element("magicControl") is { } control)
                basic.Add(new XElement(control));
    }

    /// <summary>True when every &lt;level&gt; under <paramref name="root"/> holds the same &lt;magicControl&gt; (the same attributes and
    /// children), or none of them holds one; false when the levels differ, or some hold one and others do not. The per-skill copy
    /// into basic (<see cref="ToSkillRows(XDocument)"/>) is exact only when this holds.</summary>
    public static bool MagicControlLevelsAgree(XElement root)
    {
        XElement first = null;
        bool any = false, seen = false;
        foreach (var level in root.Elements("level"))
        {
            var control = level.Element("magicControl");
            if (!seen) { first = control; any = control != null; seen = true; continue; }
            if ((control != null) != any) return false;
            if (control != null && !XNode.DeepEquals(Normalized(first), Normalized(control))) return false;
        }
        return true;
    }

    static XElement Normalized(XElement e) =>
        new(e.Name, e.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal), e.Elements().Select(Normalized), e.HasElements ? null : e.Value);

    /// <summary>The skill id (digits) of a per-skill file name, skill/&lt;nn&gt;/&lt;id&gt;.xml; null for any other entry.</summary>
    public static string PerSkillId(string entry)
    {
        if (!entry.StartsWith("skill/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return null;
        int slash = entry.IndexOf('/', 6);
        if (slash < 0 || entry.IndexOf('/', slash + 1) >= 0) return null;
        string id = entry.Substring(slash + 1, entry.Length - slash - 5);
        return id.Length > 0 && id.All(char.IsAsciiDigit) ? id : null;
    }

    static readonly PackCache<Lazy<SkillTable>> shared = new();

    /// <summary>The one table of a data set: the parse of every skilldata file (about 190 MB of XML nodes and 0.2 s) is paid
    /// once per PackSet, not again by each user (the own cast, the remote casts, the region skills, the replay). Nothing
    /// changes a table after its build, so the users read the same one. With a <see cref="SetSource"/> the rows come from
    /// that other read and the files are not read here.</summary>
    public static SkillTable For(PackSet packs) => shared.GetValue(packs, p => new Lazy<SkillTable>(() =>
        sources.TryGetValue(p, out var source) && source() is { } fed ? fed : new SkillTable(p))).Value;

    static readonly PackCache<Func<SkillTable>> sources = new();

    /// <summary>Gives <see cref="For"/> the table another reader of the same skilldata files fills (<see cref="Add"/> per
    /// &lt;skill&gt; as it reads them), so one read of the files serves both; <paramref name="source"/> returns null when that
    /// read failed, and For then reads the files itself. Has no effect once For has built the table of the set.</summary>
    /// <remarks>The first source given for a set stays: a second reader of the same set's files (another language's tables)
    /// would give the same rows, and replacing the first, already read, with it would put its whole read on the first cast's
    /// frame. A source belongs to the PackSet object it was given for (the table compares keys by reference, not by Equals),
    /// so another set (another Data folder: KMS2 and GMS2, which PackSet.Shared opens as a new set) has its own source and
    /// its own table, never this one's.</remarks>
    public static void SetSource(PackSet packs, Func<SkillTable> source) => sources.TryAdd(packs, source);

    /// <summary>An empty table, filled by <see cref="Add"/>.</summary>
    public SkillTable() { }

    /// <summary>An empty table, filled by <see cref="Add"/>, whose level rows <paramref name="collect"/> picks (see
    /// <see cref="levelRows"/>).</summary>
    /// <param name="source">The reader that calls <see cref="Add"/>, asked for a skill the table does not hold yet; null
    /// when every skill is added before the first lookup.</param>
    public SkillTable(Func<XElement, string, string, List<XElement>> collect, ISkillRowSource source = null)
    {
        levelRows = collect;
        this.source = source;
    }

    /// <summary>
    /// SkillData::Load @0x1407e9130 (skilloverlapcompare.cpp:882) takes a skill's &lt;level&gt; rows through FUN_14028faa0
    /// (pElem, "level", "value"): the available rows, one per value, the feature pick folding a value's rows (a GMS2 skill file
    /// can list a level twice, one row under a feature; see FeatureElements.Collect). Null (a table not built over a data set)
    /// keeps every row.
    /// </summary>
    readonly Func<XElement, string, string, List<XElement>> levelRows;

    public SkillTable(PackSet packs)
    {
        levelRows = (parent, child, key) => Ms2.Ui.FeatureElements.Collect(packs, parent, child, key);
        var entries = packs.List("Xml").Where(n => n.StartsWith("skilldata/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        // the recorded GMS2 client's data keeps one file per skill (skill/<nn>/<id>.xml): its root holds the rows, the id is the file name
        if (entries.Count == 0) entries = packs.List("Xml").Where(n => PerSkillId(n) != null).ToList();
        foreach (var entry in entries)
        {
            XDocument x;
            string fileId = PerSkillId(entry);
            try
            {
                if (fileId != null) { x = XDocument.Parse(PackXml.Text(packs.Read("Xml", entry))); ToSkillRows(x); }
                else x = PackXml.Parse(packs.Read("Xml", entry));
            }
            catch { continue; }
            foreach (var s in fileId != null ? new[] { x.Root } : x.Descendants("skill"))
                if (s != null && int.TryParse(fileId ?? (string)s.Attribute("id"), out int id)) Add(id, s);
        }
    }

    /// <summary>
    /// Where a skill's &lt;<paramref name="name"/>&gt; block (combo, changeSkill) is read for <paramref name="level"/>: the KMS
    /// client loads the combo and changeSkill blocks from &lt;basic&gt; (SkillData::Load, skilloverlapcompare.cpp:874-875), so
    /// <paramref name="skill"/>'s &lt;basic&gt; when it holds one; else the level when it holds one (the GMS2 per-skill files write
    /// both blocks in every &lt;level&gt; and never in &lt;basic&gt;); else null. INFERRED for GMS2 from the data (the GMS2 exe's
    /// level reader is not in the decompiled source).
    /// </summary>
    public static XElement BlockParent(XElement skill, XElement level, string name)
    {
        if (skill?.Element("basic") is { } basic && basic.Element(name) != null) return basic;
        return level?.Element(name) != null ? level : null;
    }

    /// <summary>Adds (or replaces) skill <paramref name="id"/>'s rows from its &lt;skill&gt; element, as the constructor does for each one it reads.</summary>
    public void Add(int id, XElement s)
    {
        var basic = s.Element("basic");
        var stateAttr = basic?.Element("stateAttr");
        var move = new SkillStateMove(Int(stateAttr, "moveType"), stateAttr != null && Flag(stateAttr, "movingInMovekey"),
            Int(basic?.Element("magicControl"), "enable") != 0);
        var levels = new List<SkillLevelRow>();
        foreach (var l in levelRows != null ? levelRows(s, "level", "value") : s.Elements("level"))
        {
            var row = new SkillLevelRow
            {
                Level = int.TryParse((string)l.Attribute("value"), out int lv) ? lv : 1,
                ChargingSkill = BlockParent(s, l, "combo")?.Element("combo") is { } levelCombo && Flag(levelCombo, "chargingSkill"),
            };
            foreach (var m in l.Elements("motion"))
            {
                var mo = new SkillMotion
                {
                    SequenceName = (string)m.Attribute("sequenceName"), MotionEffect = (string)m.Attribute("motionEffect"),
                    LoopEffect = (string)m.Attribute("loopEffect"), SplashInvokeEffect = (string)m.Attribute("splashInvokeEffect"),
                    SplashEndEffect = (string)m.Attribute("splashEndEffect"), SplashDurationCastEffect = (string)m.Attribute("splashDurationCastEffect"),
                    IgnoreOptimalHideCastEffect = Flag(m, "IgnoreOptimalHideCastEffect"), SplashCastEffectStartDelay = Flag(m, "splashCastEffectStartDelay"),
                    EndEffect = (string)m.Attribute("endEffect"), LoopKeepEffect = (string)m.Attribute("loopKeepEffect"),
                    LoopEndEffect = (string)m.Attribute("loopEndEffect"),
                };
                mo.IgnoreOptimalHideEndEffect = m.Attribute("IgnoreOptimalHideEndEffect") != null
                    ? Flag(m, "IgnoreOptimalHideEndEffect") : mo.IgnoreOptimalHideCastEffect;
                if (int.TryParse((string)m.Attribute("loopCount"), out int loops)) mo.LoopCount = loops;
                if (int.TryParse((string)m.Attribute("holdWeapon"), out int hold)) mo.HoldWeapon = hold;
                if (int.TryParse((string)m.Attribute("faceTarget"), out int face)) mo.FaceTarget = face;
                if ((string)m.Attribute("weaponSequenceName") is { } weaponSeq) mo.WeaponSequenceName = weaponSeq;
                mo.DoesPlayIdleOnSkillEnd = Query(m, "doesPlayIdleOnSkillEnd", mo.DoesPlayIdleOnSkillEnd);
                if (int.TryParse((string)m.Attribute("startNoneBlendDelay"), out int noBlend)) mo.StartNoneBlendDelay = noBlend;
                mo.TagEffects = SkillMotion.ParseTagEffects((string)m.Attribute("strTagEffects"));
                mo.MoveType = Int(m, "movetype");
                if (m.Attribute("sequenceSpeed") != null) mo.SequenceSpeed = Float(m, "sequenceSpeed");
                mo.KeyMove = Float(m, "keyMove");
                mo.MoveDistance = Float(m, "movedistance");
                mo.MoveAngle = Float(m, "moveangle");
                if (uint.TryParse((string)m.Attribute("ignoreCollisionGroups"), out uint ignore)) mo.IgnoreCollisionGroups = ignore;
                mo.PushCylinder = new PushCylinder(Float(m, "pushCylinderVelH"), Float(m, "pushCylinderVelV"), Float(m, "pushCylinderOuter"),
                    Float(m, "pushCylinderInner"), Float(m, "pushCylinderHeight"));
                List<string> attackEffects = null;
                List<(int, int)> actionSkills = null, actionAdditionals = null;
                foreach (var a in m.Elements("attack"))
                {
                    if (!mo.AttackRange.Valid) mo.AttackRange = SkillRegionRange.Parse(a);
                    mo.AttackPoints.Add((string)a.Attribute("point") ?? "");
                    if ((Int(a.Element("range"), "applyTarget") & 2) != 0) mo.FriendlyTarget = true;
                    SkillMotion.AttackEffectRows(a, ref attackEffects);
                    SkillMotion.ChainRows(a, true, ref actionSkills, ref actionAdditionals);
                }
                if (attackEffects != null) mo.AttackEffects = attackEffects.ToArray();
                if (actionSkills != null) mo.ActionSkills = actionSkills.ToArray();
                if (actionAdditionals != null) mo.ActionAdditionals = actionAdditionals.ToArray();
                foreach (var d in m.Descendants("damage"))
                    if ((string)d.Attribute("effectHit") is { Length: > 0 } eh) mo.HitEffects.Add(eh);
                if (!motions.TryAdd(mo, mo)) mo = motions[mo];
                row.Motions.Add(mo);
            }
            row.Motions.TrimExcess();
            List<(int, int)> noSkills = null, levelAdditionals = null;
            SkillMotion.ChainRows(l, false, ref noSkills, ref levelAdditionals);
            if (levelAdditionals != null) row.ActionAdditionals = levelAdditionals.ToArray();
            levels.Add(row);
        }
        levels.TrimExcess();
        skills[id] = new Skill(levels, move,
            Charging: basic?.Element("combo") is { } combo && Flag(combo, "chargingSkill"),
            NotKeepEffect: stateAttr != null && Flag(stateAttr, "notKeepEffect"),
            ImmediateActive: Int(basic?.Element("kinds"), "immediateActive") != 0,
            NotBattle: stateAttr != null && !Query(stateAttr, "battle", true));
    }

    /// <summary>The motion a cast plays: the level's row (the nearest level at or below, else the first) and the motion index from the packet.</summary>
    public SkillMotion Motion(int skillId, int level, int motionIndex)
    {
        var row = Row(skillId, level);
        if (row == null) return null;
        return row.Motions[Math.Clamp(motionIndex, 0, row.Motions.Count - 1)];
    }

    /// <summary>The motion count of the row <see cref="Motion"/> takes (SkillLevelData::GetMotionCount, which
    /// CSkillRecord::FUN_141759e40 @0x141759e40, skillrecord.cpp:315-323, compares the motion index with); 0 without a row.</summary>
    public int MotionCount(int skillId, int level) => Row(skillId, level)?.Motions.Count ?? 0;

    /// <summary>The &lt;actionAdditional&gt; rows of the level <paramref name="level"/> itself (<see cref="SkillLevelRow.ActionAdditionals"/>;
    /// SkillData::GetLevelData @0x1407e90a0, skilloverlapcompare.cpp:805-810, looks the level up exactly); empty without that level.</summary>
    public (int Id, int Level)[] LevelAdditionals(int skillId, int level)
    {
        if (Of(skillId) is { Levels: var levels })
            foreach (var r in levels)
                if (r.Level == level) return r.ActionAdditionals;
        return Array.Empty<(int, int)>();
    }

    SkillLevelRow Row(int skillId, int level)
    {
        if (Of(skillId) is not { Levels: { Count: > 0 } levels }) return null;
        var row = levels.Where(r => r.Level <= level).OrderByDescending(r => r.Level).FirstOrDefault() ?? levels[0];
        if (row.Motions.Count == 0) row = levels.FirstOrDefault(r => r.Motions.Count > 0);
        return row;
    }

    public bool Has(int skillId) => Of(skillId) != null;

    /// <summary>Skill <paramref name="id"/> with these level rows and nothing in its &lt;basic&gt; block, in place of any it has: for the
    /// checks, which play casts of their own.</summary>
    public void Put(int id, params SkillLevelRow[] levels) => skills[id] = new Skill(new(levels), default, false, false, false, false);

    /// <summary>Every skill id the table has rows for.</summary>
    public IReadOnlyCollection<int> Ids => (IReadOnlyCollection<int>)All().Keys;

    /// <summary>Skill <paramref name="skillId"/>'s level rows in file order; empty without rows.</summary>
    public IReadOnlyList<SkillLevelRow> Levels(int skillId) => Of(skillId) is { } s ? s.Levels : Array.Empty<SkillLevelRow>();

    /// <summary>&lt;combo chargingSkill&gt; (Unk_SkillBlockA4::Load @0x140802ef0, skillleveldata.cpp:493): SkillData +0xad,
    /// m_blockA4.m_bChargingSkill, which CStateManager::FUN_1417db550 tests for a record in StateSkill, for a cast of
    /// <paramref name="level"/>: the row <see cref="Motion"/> takes (the GMS2 per-skill files keep the block per level,
    /// <see cref="BlockParent"/>); the &lt;basic&gt; block's without a level row.</summary>
    public bool ChargingSkill(int skillId, int level) => Row(skillId, level) is { } row ? row.ChargingSkill : Of(skillId) is { Charging: true };
    /// <summary>SkillData m_bNotKeepEffect (basic/stateAttr "notKeepEffect", skilloverlapcompare.cpp:861): the cast's kept
    /// effects stop at once when its skill state ends (StateSkill::vfunc_5 :518, vfunc_7 :580).</summary>
    public bool NotKeepEffect(int skillId) => Of(skillId) is { NotKeepEffect: true };
    /// <summary>SkillData m_bBattle (basic/stateAttr "battle", skilloverlapcompare.cpp:855; true by default, :672): StateSkill's
    /// entry sets the caster's battle emotion (stateskill.cpp:431-432). True for a skill the table lacks, as the default.</summary>
    public bool Battle(int skillId) => Of(skillId) is not { NotBattle: true };

    /// <summary>SkillData m_eImmediateActive (basic/kinds "immediateActive", XmlValue) is not 0: StateSkill::FUN_1417f0940 plays the
    /// motion's sequence forced from its start (stateskill.cpp:2246-2247).</summary>
    public bool ImmediateActive(int skillId) => Of(skillId) is { ImmediateActive: true };

    /// <summary>The skill's <see cref="SkillStateMove"/>; all zero without the elements.</summary>
    public SkillStateMove StateMove(int skillId) => Of(skillId) is { } s ? s.Move : default;

    static int Int(XElement e, string name) => e != null && int.TryParse((string)e.Attribute(name), out int v) ? v : 0;

    internal static float FloatAttr(XElement e, string name) => Float(e, name);

    static float Float(XElement e, string name) =>
        e != null && float.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : 0f;

    /// <summary>XmlQuery of a bool whose default is <paramref name="value"/>: QueryBoolAttribute sets true for a value that starts
    /// with "true", "yes" or "1", false for "false", "no" or "0" (case-insensitive), and leaves the default otherwise.</summary>
    public static bool Query(XElement e, string name, bool value)
    {
        if ((string)e.Attribute(name) is not { Length: > 0 } v) return value;
        if (v.StartsWith("true", StringComparison.OrdinalIgnoreCase) || v.StartsWith("yes", StringComparison.OrdinalIgnoreCase) || v.StartsWith('1')) return true;
        if (v.StartsWith("false", StringComparison.OrdinalIgnoreCase) || v.StartsWith("no", StringComparison.OrdinalIgnoreCase) || v.StartsWith('0')) return false;
        return value;
    }

    /// <summary>XmlQuery of a bool (tinyxmlhelper.cpp, @0x1408736d0): TiXmlElement::QueryBoolAttribute (tinyxml.cpp:620-645) sets
    /// true when the value starts with "true", "yes" or "1" (StringEqual, case-insensitive prefix); else the flag stays false.</summary>
    public static bool Flag(XElement e, string name) =>
        (string)e.Attribute(name) is { Length: > 0 } v && (v.StartsWith("true", StringComparison.OrdinalIgnoreCase) || v.StartsWith("yes", StringComparison.OrdinalIgnoreCase) || v.StartsWith('1'));

    /// <summary>
    /// The level data and its motion 0, as CRegionSkillObject::Init gets them (regionskillobject.cpp:91-99: GetSkillData,
    /// GetLevelData(nLevel), GetMotion(0)): null when the skill, that exact level or a motion is missing.
    /// </summary>
    public SkillMotion RegionMotion(int skillId, int level)
    {
        if (Of(skillId) is not { Levels: var levels }) return null;
        var row = levels.FirstOrDefault(r => r.Level == level);
        return row == null || row.Motions.Count == 0 ? null : row.Motions[0];
    }

    /// <summary>
    /// Whether a region skill (exact level, motion 0) is a friendly heal or party buff support zone: either the motion sets
    /// IgnoreOptimalHideCastEffect (skillleveldata.cpp:1174), or it targets friendly units (applyTarget bit 2,
    /// basecollision.cpp:784) and applies an additional buff/recovery effect.
    /// </summary>
    public bool IsSupportRegion(int skillId, int level)
    {
        if (Of(skillId) is not { Levels: var levels }) return false;
        for (int i = 0; i < levels.Count; i++)
        {
            var row = levels[i];
            if (row.Level != level || row.Motions.Count == 0) continue;
            return IsSupportMotionRow(row.Motions[0], row, 0);
        }
        return false;
    }

    /// <summary>
    /// Whether a cast skill (at <paramref name="level"/>, or its first level when <paramref name="level"/> is 0) is a
    /// friendly heal or party buff support skill: any motion has IgnoreOptimalHideCastEffect, or targets friendly units
    /// with an additional effect, or chains to a child support region/action skill. 0 B allocated.
    /// </summary>
    public bool IsSupportSkill(int skillId, int level = 0) => IsSupportSkillInternal(skillId, level, 0);

    bool IsSupportSkillInternal(int skillId, int level, int depth)
    {
        if (skillId == 0 || Of(skillId) is not { Levels: { Count: > 0 } levels }) return false;
        SkillLevelRow row = null;
        if (level > 0)
        {
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].Level <= level && (row == null || levels[i].Level > row.Level)) row = levels[i];
        }
        row ??= levels[0];
        if (row.Motions.Count == 0)
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].Motions.Count > 0) { row = levels[i]; break; }
        for (int i = 0; i < row.Motions.Count; i++)
            if (IsSupportMotionRow(row.Motions[i], row, depth)) return true;
        return false;
    }

    bool IsSupportMotionRow(SkillMotion mo, SkillLevelRow row, int depth)
    {
        if (mo.IgnoreOptimalHideCastEffect) return true;
        if (mo.FriendlyTarget && (mo.ActionAdditionals.Length > 0 || row.ActionAdditionals.Length > 0)) return true;
        if (depth < 1)
            for (int i = 0; i < mo.ActionSkills.Length; i++)
                if (IsSupportSkillInternal(mo.ActionSkills[i].Id, mo.ActionSkills[i].Level, depth + 1)) return true;
        return false;
    }
}
