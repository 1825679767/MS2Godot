using System.Collections.Generic;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>One number a damage record asks UIDamageText for: PCBase::vfunc_111's arguments (the target, the absolute value,
/// the hit's type as the grade, the record's owner as the caster) and the record's hit point <paramref name="HitPos"/> in client
/// space (m_kPos, kHitPos): zero for none (the target's Eff_Damage anchor), the aimed point for a tag 0x11 npc.</summary>
public readonly record struct DamageNumber(int TargetId, long Value, int Grade, int CasterId, System.Numerics.Vector3 HitPos = default);

/// <summary>
/// What UIDamageText's show test asks the field about an actor that is not a player (the world's FindPetById, the npc data):
/// each member is null when the field has no such object.
/// </summary>
public sealed class DamageActors
{
    /// <summary>WorldService::FindPetById(id)->GetOwnerId (CNpc::GetOwnerId): the owner of a pet of the field, 0 for a wild pet
    /// (a FieldAddPet without an owner), -1 for an id that is no pet. The show test takes a pet's owner as the caster, so a
    /// wild pet's hit has caster 0 (uidamagetext.cpp:623-625).</summary>
    public System.Func<int, int> PetOwnerOf;
    /// <summary>An npc of the field that is friendly (CNpc::vfunc_116 above 0) and whose data has attackDamage
    /// (NpcDataCli m_bAttackDamage, uidamagetext.cpp:649-660): its numbers show whatever the battle options say.</summary>
    public System.Func<int, bool> FriendlyAttackNpc;
    /// <summary>A dead npc whose data has &lt;corpse hitAble&gt;: CNpc::vfunc_111 (@0x141090620) returns before it makes a number.</summary>
    public System.Func<int, bool> CorpseNpc;

    /// <summary>The field's answers from its npc rows (<paramref name="rowOf"/> the npc's data row, null for none), its dead test and
    /// its pets (<paramref name="petOwnerOf"/> as <see cref="PetOwnerOf"/>, -1 for no pet): built once, the delegates it holds
    /// allocate nothing per hit.</summary>
    public static DamageActors ForNpcs(System.Func<int, Ms2.Formats.World.NpcRow> rowOf, System.Func<int, bool> isDead, System.Func<int, int> petOwnerOf) => new()
    {
        PetOwnerOf = petOwnerOf,
        FriendlyAttackNpc = id => rowOf(id) is { Friendly: > 0, AttackDamage: true },
        CorpseNpc = id => isDead(id) && rowOf(id) is { CorpseHitAble: true },
    };
}

/// <summary>
/// The damage numbers of an inbound skill damage packet and UIDamageText's show test.
/// </summary>
public static class DamageNumbers
{
    /// <summary>UIDamageText::FUN_141914530 (@0x141914530): grades 5, 6 and 7 are recover numbers.</summary>
    public static bool IsRecover(int grade) => grade is 5 or 6 or 7;

    /// <summary>
    /// The numbers of a mode 1 packet (CSceneStateGame::FUN_14171cdf0 @0x14171cdf0, scenestategame.cpp:5606), in the client's
    /// order: per target a CDamageRecord whose owner is the packet's owner (Init, skillrecord.cpp:466, m_nOwnerId +0x2c);
    /// CDamageRecord::AddDamage (@0x14175abc0, skillrecord.cpp:554) keeps every hit and turns type 8 into 3; then
    /// PCBase::FUN_141671c20 (@0x141671c20, pcbase.cpp:3922) gives one vfunc_111 per hit with abs(damage)
    /// (pcbase.cpp:2844). The record's hit point (+0x78) stays zero (the number goes to the target's anchor) unless the
    /// caster is an npc with property tag 0x11.
    /// Nothing unless the packet's attack has damage (<see cref="HasDamage"/>).
    /// A target (<paramref name="targetPosition"/> gives a PC's or an npc's position; null for an unknown id) outside the
    /// field's sight range gives no numbers: FUN_141671c20 returns when IsOutsideSightRange(vfunc_18()) (pcbase.cpp:3930,
    /// worldservice_1.cpp:7956) after the HasDamage test, whoever the owner is, and so does a dot's OnDotDamageRecord
    /// (pcbase.cpp:3962). An npc target takes the same test: CNpc::vfunc_33 (@0x141097c40,
    /// unit_14108e1e0_npcactorandvibrate.cpp:1841) runs FUN_141671c20 and CNpc::vfunc_34 (@0x141098390, :1913)
    /// OnDotDamageRecord, as PC::vfunc_33 / vfunc_34 do.
    /// (Main type 0x12's miss effect when it has none is <see cref="TamingMisses"/>.)
    /// The hit point of a tag 0x11 npc (<paramref name="hitPoints"/>, <see cref="DamageHitEffects.Records"/>'s) is the numbers'
    /// <see cref="DamageNumber.HitPos"/> (scenestategame.cpp:5645; FUN_141911e90 takes a non-zero point over the anchor).
    /// The record reaches the target through CMagicService::FUN_14146b440 (@0x14146b440, magicdata.cpp:2736) with bTracked 1
    /// (scenestategame.cpp:5651), so it never waits for a cast model: the numbers come with the packet. That call needs the
    /// target as an object of the field (FindObjectById of the record's m_nCasterId, the target id: :5633 and magicdata.cpp:2741;
    /// <paramref name="isObject"/>, a null test means every target is) and hits (m_damages +0xb0 not empty, :2739), then its
    /// vf33_Hit runs FUN_141671c20. Mode 0 gives none (mode 3 is the dot number).
    /// <para>Modes 5 and 6 (OnRegionSkillDamage @0x14171dc40, scenestategame.cpp:7766-7823; OnSplashDamage @0x14171e440,
    /// :5730-5755): per target a CSplashDamageRecord (Init @0x14175b1c0, skillrecord.cpp:677) that the magic service hands to
    /// the target (CMagicService::FUN_14146bc80 @0x14146bc80, magicdata.cpp:2844, vf35_End), whose vfunc_35 (PC::vfunc_35
    /// pc.cpp:1082, CNpc::vfunc_35 @0x141098940) runs PCBase::OnSplashDamageRecord (@0x1416721d0, pcbase.cpp:3970): the
    /// attack's HasDamage, the sight test of the target, then one vfunc_111 per hit with abs(damage) and the record's owner
    /// (an npc with property tag 0x1d runs FUN_141671c20 instead, :1958, with the same sight test).
    /// Mode 5's record is the region skill object's skill and level (<paramref name="regionSkill"/>; nothing without the
    /// object) at motion 0 and the packet's attack, its owner the packet's owner; mode 6's is the packet's skill and level at
    /// motion 0, attack 0, owner 0 (Init(id, 0, ...)). A target that is no object of the field gets none (FindObjectById,
    /// :5751 / :7790). A skill or level the table lacks fails Init and ends the packet (:5743 / :7784).
    /// Mode 5 on an npc with property tag 0x1d (<paramref name="anchors"/>, <see cref="DamageHitAnchors"/>): one with no
    /// collision anchors ends the whole packet before its record reaches the magic service (:7799-7800; the targets after it
    /// get nothing, whatever the sight); else the record's point (+0x78) is the anchor box center nearest the target's origin
    /// (:7801-7812), and CNpc::vfunc_35 (@0x141098940, unit_14108e1e0_npcactorandvibrate.cpp:1960) runs FUN_141671c20 on it,
    /// which hands that point to vfunc_111 (pcbase.cpp:3939): the number's <see cref="DamageNumber.HitPos"/>. Mode 6's record
    /// keeps the point zero (Init fills only +0x60 / +0x6c), so its numbers stay at the anchor.</para>
    /// <para>Mode 4 (CSceneStateGame::FUN_14171d820 @0x14171d820, scenestategame.cpp:5685-5726): nothing when the owner is
    /// no object of the field (FUN_141bd1200, <paramref name="isObject"/>; a null test means none is); with the show byte,
    /// each nonzero value of the three in order is one number of type 5, 6 and 7 (FUN_1417403b0 @0x1417403b0, :9005) on the
    /// owner, with the packet's target as the caster (pOwner->vfunc_111(value, type, nTargetId, ZERO)). The buff's invoke
    /// effect on the owner (FUN_14096fc00, additionalcli_2.cpp:326) is <see cref="InvokeBuff"/>; CNpc::vfunc_111's skip of a dead
    /// npc whose data has CorpseHitAble (@0x141090620) is <see cref="Shows"/>' corpse test, which every number takes. CDPSMeterSystem's AddStat / AddHealTarget are developer-only: only the developer DPS
    /// dialog starts that log (StartRecord, UIDPSDialog, uidpsdialog.cpp:146), whose movie ships only in GfxDebug.m2d, not in
    /// the retail KMS2 or GMS2 data. The retail damage meters (<see cref="IndividualDpsController"/>,
    /// <see cref="PartyDpsController"/>, <see cref="ChaosDpsController"/>) are ported.</para>
    /// </summary>
    public static void Records(SkillDamage d, List<DamageNumber> into, System.Func<int, bool> isObject, SkillDamageTable damage,
        System.Func<int, System.Numerics.Vector3?> targetPosition = null, FieldSight sight = default,
        System.Func<int, (int Skill, short Level)?> regionSkill = null, Dictionary<int, System.Numerics.Vector3> hitPoints = null,
        DamageHitAnchors anchors = null, List<System.Numerics.Vector3> anchorScratch = null)
    {
        if (d.Mode is 5 or 6)
        {
            int skill = d.SkillId, attack = 0, owner = 0;
            short level = d.Level;
            if (d.Mode == 5)
            {
                if (regionSkill?.Invoke(d.RegionId) is not { } region) return;
                (skill, level) = region;
                attack = d.AttackPoint;
                owner = d.OwnerId;
            }
            if (damage?.Get(skill, level, 0, attack)?.HasDamage != true) return;
            foreach (var t in d.Targets)
            {
                if (isObject == null || !isObject(t.TargetId)) continue;
                System.Numerics.Vector3 point = default;
                if (d.Mode == 5 && anchors != null)
                {
                    anchorScratch ??= new List<System.Numerics.Vector3>();
                    if (anchors(t.TargetId, anchorScratch) && !DamageHitEffects.Nearest(anchorScratch, t.Origin.ToVector3(), out point))
                        return;
                }
                if (targetPosition?.Invoke(t.TargetId) is System.Numerics.Vector3 hitAt && sight.IsOutside(hitAt)) continue;
                foreach (var h in t.Hits)
                    into.Add(new DamageNumber(t.TargetId, h.Damage < 0 ? -h.Damage : h.Damage, h.Flag == 8 ? 3 : h.Flag, owner, point));
            }
            return;
        }
        if (d.Mode == 4)
        {
            if (isObject == null || !isObject(d.OwnerId) || !d.ShowValues) return;
            if (d.Value1 != 0) into.Add(new DamageNumber(d.OwnerId, d.Value1, 5, d.TargetId));
            if (d.Value2 != 0) into.Add(new DamageNumber(d.OwnerId, d.Value2, 6, d.TargetId));
            if (d.Value3 != 0) into.Add(new DamageNumber(d.OwnerId, d.Value3, 7, d.TargetId));
            return;
        }
        if (d.Mode == 3)
        {
            // OnDotDamage (@0x14171d610, scenestategame.cpp:5664-5677) reads the attacker, the object hit and the buff key, in
            // that order (CDotDamageRecord::Init @0x14175aff0, skillrecord.cpp:639: m_nOwnerId, m_nCasterId, m_nEffectLevel), and
            // returns only when the object hit is none (FUN_141bd1200 of the second id; the decompile's local is named nOwnerId).
            // CMagicService::FUN_14146bc20 (@0x14146bc20, magicdata.cpp:2834) finds the same object and runs its vf34_Cast at once,
            // and PCBase::OnDotDamageRecord (pcbase.cpp:3958) gives vfunc_111(total damage, first type, the attacker m_n2c), so an
            // attacker that is gone from the field still numbers its dot. The i64 damage is kept whole. A PC or npc hit outside
            // the sight range gives none (OnDotDamageRecord's IsOutsideSightRange, pcbase.cpp:3962; no HasDamage test here). A
            // dead npc with a hittable corpse gets none (CNpc::vfunc_111, unit_14108e1e0_npcactorandvibrate.cpp:770), which
            // <see cref="Shows"/> tests.
            if (isObject == null || !isObject(d.TargetId)) return;
            if (targetPosition?.Invoke(d.TargetId) is System.Numerics.Vector3 dotAt && sight.IsOutside(dotAt)) return;
            into.Add(new DamageNumber(d.TargetId, d.DotHit.Damage < 0 ? -d.DotHit.Damage : d.DotHit.Damage, d.DotHit.Flag, d.OwnerId));
            return;
        }
        if (d.Mode != 1 || !HasDamage(d, damage)) return;
        foreach (var t in d.Targets)
        {
            if (isObject?.Invoke(t.TargetId) == false) continue;
            if (targetPosition?.Invoke(t.TargetId) is System.Numerics.Vector3 at && sight.IsOutside(at)) continue;
            System.Numerics.Vector3 hit = default;
            hitPoints?.TryGetValue(t.TargetId, out hit);
            foreach (var h in t.Hits)
            {
                int type = h.Flag == 8 ? 3 : h.Flag;
                into.Add(new DamageNumber(t.TargetId, h.Damage < 0 ? -h.Damage : h.Damage, type, d.OwnerId, hit));
            }
        }
    }

    /// <summary>
    /// The gate of a mode 1 packet's hits on every target (the skill, level, motion and attack are the packet's): CDamageRecord::
    /// Init (@0x14175a610, skillrecord.cpp:465) fails for a skill or level the table lacks, and the handler returns
    /// (scenestategame.cpp:5624-5626); PCBase::FUN_141671c20 (pcbase.cpp:3926-3929) does nothing for an attack the level
    /// lacks (GetAttackData, skillrecord.cpp:501) and gives the numbers and vfunc_112 only when its damage HasDamage
    /// (skillattackdata.cpp:384). False with no table.
    /// </summary>
    public static bool HasDamage(SkillDamage d, SkillDamageTable damage) =>
        damage?.Get(d.SkillId, d.Level, d.Motion, d.AttackPoint)?.HasDamage == true;

    /// <summary>
    /// CSceneStateGame::FUN_14171d820 (@0x14171d820, scenestategame.cpp:5685-5697) before its numbers: a mode 4 packet whose owner
    /// is an object of the field plays the invoke effect of the buff the packet names (AdditionalCliList::FUN_14096fc00 on the
    /// owner's list, the key read as the packet's buff id), whether or not the numbers show. Nothing for any other mode or
    /// without the owner (the handler returns).
    /// </summary>
    public static void InvokeBuff(SkillDamage d, System.Func<int, bool> isObject, System.Func<int, Ms2.Ui.Skills.AdditionalBuffList> buffsOf)
    {
        if (d.Mode != 4 || isObject == null || !isObject(d.OwnerId)) return;
        buffsOf(d.OwnerId)?.PlayInvokeEffect(d.BuffId);
    }

    /// <summary>
    /// UIDamageText::FUN_141913bd0 (@0x141913bd0, uidamagetext.cpp:609): grade 4 never shows. The masks: 1 the own
    /// player, 2 a party member's PC, 4 another PC, 0 anything else (<paramref name="pcMask"/> gives 2, 4 or 0 for an id
    /// that is not the own player). A caster that is a pet stands for its owner (FindPetById, :623-625); one that is the
    /// target takes the target's mask. An npc caster (no PC) that is friendly (vfunc_116 above 0) and whose data has attackDamage shows
    /// whatever the options say (:649-660; the own-summon half of that test, GetOwnerId == own player, is a pet's and the
    /// pet was already mapped to its owner). Recover grades follow the three recover options; the rest shows when the take
    /// option has the target's bit or the give option the caster's (giveDamage m_n08, takeDamage m_n0c).
    /// A target that is a dead npc with a hittable corpse gets nothing: CNpc::vfunc_111 returns before the test
    /// (unit_14108e1e0_npcactorandvibrate.cpp:770-775).
    /// </summary>
    public static bool Shows(GameOption.Battle o, int grade, int targetId, int casterId, int selfId, System.Func<int, int> pcMask,
        DamageActors actors = null)
    {
        if (grade == 4) return false;
        if (actors?.CorpseNpc?.Invoke(targetId) == true) return false;
        if (casterId != 0 && actors?.PetOwnerOf is { } petOwner && petOwner(casterId) is var owner and >= 0)
            casterId = owner;     // a wild pet's owner is 0: no caster
        int targetMask = targetId == selfId ? 1 : pcMask(targetId);
        int casterMask = 0;
        if ((uint)casterId > 0)
        {
            casterMask = casterId == targetId ? targetMask : casterId == selfId ? 1 : pcMask(casterId);
            if (casterMask == 0 && casterId != targetId && casterId != selfId && actors?.FriendlyAttackNpc?.Invoke(casterId) == true) return true;
        }
        if (IsRecover(grade))
        {
            if ((targetMask & 1) != 0) return o.DisplayMyTakeRecovery;
            if ((casterMask & 1) != 0) return o.DisplayMyGiveRecovery;
            if ((casterMask & 2) != 0 || (targetMask & 2) != 0) return o.DisplayPartyRecovery;
            return false;
        }
        return (o.TakeDamage & targetMask) != 0 || (o.GiveDamage & casterMask) != 0;
    }

    static readonly System.Func<int, int> NoPlayers = static _ => 0;

    /// <summary>
    /// The number a UiText packet makes on the local player's own actor (CSceneStateGame::FUN_141731190, scenestategame.cpp:7878-7898):
    /// PCBase::vfunc_111 runs the same show test as a damage record (FUN_141913bd0), the actor being target and caster at once,
    /// so a recover grade follows DisplayMyTakeRecovery. False when the packet's object is not the local player, its type makes no
    /// number or the options hide it.
    /// </summary>
    public static bool ShowsOwnText(GameOption.Battle o, Ms2.Net.Packets.UiText t, int selfId) =>
        t.Grade >= 0 && t.ObjectId == selfId && Shows(o, t.Grade, selfId, selfId, selfId, NoPlayers);

    /// <summary>constants.xml's key of the miss effect (Client::Constants PetTamingAttackMissEffect +0x8350, unit_1402ab440_constantsblocks.cpp:1106)
    /// and the client's default for it.</summary>
    public const string TamingMissKey = "PetTamingAttackMissEffect", TamingMissDefault = "Additional/Confusion/Eff_Additional_Confusion_Keep.xml";

    /// <summary>The effect request's object kind: 0. The query's m_nObject (+0x08, 9 by NoticeMessage's constructor,
    /// unit_140a52ef0_noticemessageaccessors.cpp:22) is set to 0 before SetActor (pcbase.cpp:3948, :3996).</summary>
    public const int TamingMissKind = 0;

    /// <summary>
    /// The pet-taming miss effects of a packet: PCBase::FUN_141671c20's other arm (@0x141671c20, pcbase.cpp:3940-3953) and
    /// OnSplashDamageRecord's (@0x1416721d0, :3987-4000): a record whose attack exists but has no damage (HasDamage false) and
    /// whose skill's main type is 0x12 inserts the miss effect on the target once per hit of type 2 (no sight test there).
    /// The records are the same as <see cref="Records"/>': mode 1's skill, level, motion and attack, mode 5's region skill,
    /// mode 6's skill at motion 0 and attack 0; a target that is no object of the field has none. Adds the target's id per effect.
    /// Only the first <paramref name="maxTargets"/> targets run vfunc_35: a mode 5 packet ends at an npc with property tag 0x1d
    /// and no collision anchors (OnRegionSkillDamage, scenestategame.cpp:7793-7820, returns before FUN_14146bc80).
    /// </summary>
    public static void TamingMisses(SkillDamage d, SkillDamageTable damage, System.Func<int, int> mainTypeOf, System.Func<int, bool> isObject,
        List<int> into, System.Func<int, (int Skill, short Level)?> regionSkill = null, int maxTargets = int.MaxValue)
    {
        if (damage == null || mainTypeOf == null || isObject == null || d.Targets == null) return;
        int skill = d.SkillId, motion = d.Motion, attack = d.AttackPoint;
        short level = d.Level;
        if (d.Mode is 5 or 6)
        {
            motion = 0;
            attack = 0;
            if (d.Mode == 5)
            {
                if (regionSkill?.Invoke(d.RegionId) is not { } region) return;
                (skill, level) = region;
                attack = d.AttackPoint;
            }
        }
        else if (d.Mode != 1) return;
        if (damage.Get(skill, level, motion, attack) is not { HasDamage: false } || mainTypeOf(skill) != 0x12) return;
        for (int i = 0, n = System.Math.Min(d.Targets.Count, maxTargets); i < n; i++)
        {
            var t = d.Targets[i];
            if (t.Hits == null || !isObject(t.TargetId)) continue;
            foreach (var h in t.Hits)
                if (h.Flag == 2) into.Add(t.TargetId);
        }
    }
}
