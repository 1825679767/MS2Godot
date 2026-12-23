using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// A skill target record as a tag area's key (SkillTargetRecord, the 0x3d mode 0 cast record): its attack's brokenOffence
/// (GetAttackData +0x40) and the tomb entity ids its area has hit (the record's entered map).
/// </summary>
public sealed class TagRecord
{
    public int BrokenOffence;
    /// <summary>The attack's attackMaterial (+0x1a0, <see cref="SkillAttackData.AttackMaterial"/>): its area's level m_n18
    /// (CBaseCollision +0x18, skillcollisionmanager.cpp:211, :284), a vibrate hit's sound level.</summary>
    public int AttackMaterial;
    /// <summary>The record's cast: the Breakable request's tag values.</summary>
    public TagIdentity Id;
    public readonly HashSet<ulong> Entered = new();
    /// <summary>The record's direction m_ptDir (+0x60): the cast's rotation turned to a direction
    /// (GameObject::RotationToDirection, stateskill.cpp:2533); the home ball's kick reads it (ugcballobject.cpp:118-122).</summary>
    public Vector3 Dir;
    /// <summary>SkillTargetRecord::FUN_1417591b0 (skillrecord.cpp:143), run after a hit: an owner that is MyPC in the skill
    /// state (0x10) arms that state's pause from the tag (StateSkill::ArmPauseFromTag, stateskill.cpp:1311-1317; the HUD's
    /// own tags set it, Ms2.Ui.Skills.SkillPauseEvent); null for a tag that cannot arm one.</summary>
    public Action Hit;
}

/// <summary>
/// The SkillTargetRecord values WriteBreakableInfo sends: the tag id (+0x18, the cast id), the skill (+0x38, GetId), the skill
/// level (+0x48, GetLevel), +0x58 the cast's motion and +0x5c its attack index; WriteVibrateInfo adds +0x8c (m_n8c, the
/// record's send count, skillrecord.h:80).
/// </summary>
public readonly record struct TagIdentity(long CastId, int SkillId, short Level, byte Motion, byte Attack, int SendCount = 0);

/// <summary>
/// A vibrate object the pass hit: the request it sent, the object's SoundMaterial (property 0x8843d885) PlayHitSound plays,
/// where (its Position property 0xfd95ca52, the vibrator's offset included) and the area's level (<see cref="TagRecord.AttackMaterial"/>).
/// </summary>
public readonly record struct VibrateHit(VibrateRequest Request, int HitSound, Vector3 Position, int Level)
{
    /// <summary>The hit sound's attack material (worldservice_1.cpp:9238-9240): the area's level, else
    /// <paramref name="defaultLevel"/>, the local player's equipped weapon's (FUN_1411e1860(5, 6, 0) tagLevel +0x10c, :9175-9179;
    /// 0 without one).</summary>
    public int AttackMaterial(int defaultLevel) => Level != 0 ? Level : defaultLevel;

    /// <summary>The hit sound's volume (:9244): the client constants' +0x13f8, VolumeMyPcToObject.</summary>
    public static float Volume(Ms2.Formats.World.ClientConstants constants) => constants?.Float("VolumeMyPcToObject", 0.1f) ?? 0.1f;
}

/// <summary>A field breakable the pass hit: the request it sent, the hit sound FUN_140ade030(1, 1) plays and where.</summary>
public readonly record struct BreakableHit(BreakableRequest Request, int HitSound, Vector3 Position);

/// <summary>Another PC's standing tomb, as the pass sees it: the PC's object id, whether it is hostile to the local player
/// (slot 122, see <see cref="TombTagPass.HostileInField"/>) and the tomb at its position and rotation.</summary>
public readonly record struct TombTarget(int ObjectId, bool Hostile, Tombstone Tomb, Vector3 Position, Vector3 RotDegrees);

/// <summary>A tomb the pass hit: the packet it sent and the hit sound FUN_140ade030(1, 1) plays.</summary>
public readonly record struct TombHit(TombstoneRequest Request, int HitSound, Vector3 Position);

/// <summary>
/// The tomb part of WorldService::FUN_141bc3560 (worldservice_1.cpp:9172, the world tick, :9823) over the tag areas
/// WorldService::FUN_141bc3470 (:4207) registered this tick (m_3f0, emptied at the end of every pass, :9392).
/// <list type="bullet">
/// <item>Registration (FUN_141bc3470): an area and a record whose attack has a brokenOffence; the same record replaces its
/// area. The one caller is CMagic::FUN_141462490 (magicdata.cpp:1594): the attack's flag or brokenOffence set, the delay due
/// (m_n1D0 0) and the owner, or the rider of the owner's ridee, the local player.</item>
/// <item>The pass (:9319-9375), with any area registered: each PC whose sensor is its tomb (PC::FUN_14165ca50: the tomb only
/// while FUN_140addea0 holds, hittable and idle) and that is not hostile to the local player (slot 122 at +0x3d0, :9333:
/// PC::vfunc_122, <see cref="HostileInField"/>); with reactionArrow (FUN_140adf310)
/// the first area whose record has not entered this tomb and that intersects the tomb's box (CBaseCollision::Intersect of the
/// area and GetBox) is the hit: the record keeps the tomb's entity id, the hitter is 1 (the area level read there is dead),
/// FUN_140ade030(1, 1) plays the hit sound (VolumeMyPcToBreakableObject; the host plays it, RemoteLayer.PlayTagHitSound)
/// and starts the hit timer (not ported: the tomb's
/// state is the server's, and FUN_140addea0 does not read that timer for IsTombStone), the Tombstone packet
/// (0x2A: object id, hitter) goes out, then the record's FUN_1417591b0.</item>
/// </list>
/// m_3f0 is a tree keyed by the record pointer, so its order is the heap's; here it is the registration order.
/// The registrations come from the local player's magics (<see cref="OwnTagMagics"/>): the own cast's, and the arrows the
/// server makes for it (a 0x3d mode 0 with bServer, scenestategame.cpp:5511, <see cref="OwnTagMagics.AddServer"/>). Another
/// owner's register nothing.
/// The field markers' loop runs first (<see cref="RunMarkers"/>), the movers' after the tombs' (<see cref="RunMovers"/>), and
/// the areas are emptied last (<see cref="End"/>).
/// </summary>
public sealed class TombTagPass
{
    readonly List<(TagRecord Tag, SkillHitShape Area)> areas = new();

    /// <summary>The areas registered since the last pass.</summary>
    public int Count => areas.Count;

    /// <summary>FUN_141bc3470: false (nothing kept) without an attack brokenOffence.</summary>
    public bool Register(TagRecord tag, in SkillHitShape area)
    {
        if (tag == null || tag.BrokenOffence == 0) return false;
        for (int i = 0; i < areas.Count; i++)
            if (areas[i].Tag == tag) { areas[i] = (tag, area); return true; }
        areas.Add((tag, area));
        return true;
    }

    /// <summary>
    /// The local player's slot 122 test on another PC in a field of <paramref name="pkMode"/>: PC::vfunc_122 @0x14165f5d0
    /// (pc.cpp:3112) is hostile in a pk field unless same party/guild or either side has PvP on/off buff, else
    /// PCBase::vfunc_122 (pcbase.cpp:2784) compares the PvP teams (<see cref="SkillHit.PcHostile"/>).
    /// </summary>
    public static bool IsHostile(in HitCandidate own, in HitCandidate other, int pkMode) =>
        SkillHit.PcHostile(own, other, pkMode != 0);

    /// <summary>Coarse field-only fallback when no PC relation candidates exist (pkMode != 0).</summary>
    public static bool HostileInField(int pkMode) => pkMode != 0;

    /// <summary>
    /// The vibrate objects' loop (worldservice_1.cpp:9181-9240), the first of the pass, with the same areas (not emptied here):
    /// each registered object in key order (m_5e8) whose vibrator is not broken (FUN_1411cd550) takes the first area whose
    /// record has not entered the object and that intersects its box (m_420). The record keeps the entity id, the Vibrate
    /// request goes out (the object's name, the record's <see cref="TagIdentity"/> and <paramref name="playerPosition"/>), the
    /// hit sound plays at the object (:9236-9245, the host plays <see cref="VibrateHit"/>: PlayHitSound(level, SoundMaterial, 1,
    /// the entity's position, VolumeMyPcToObject)), and the record's FUN_1417591b0 runs when the box has its notify flag. Hits
    /// go to <paramref name="hits"/> (cleared first). With no area registered nothing is read. An object whose entity is a map
    /// weapon cube is skipped while the weapon's respawn tick is past <paramref name="serverTick"/> (FindCubeByEntityRef,
    /// :9194-9199, <see cref="CubeCellMap.WeaponRespawning"/>); with no <paramref name="cubes"/> no object is a cube.
    /// </summary>
    public int RunVibrates(FieldVibrates objects, Vector3 playerPosition, List<VibrateHit> hits, CubeCellMap cubes = null, int serverTick = 0)
    {
        hits.Clear();
        if (areas.Count == 0 || objects == null) return 0;
        var list = objects.Sorted;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (objects.VibratorOf(o) is { Broken: true }) continue;
            if (cubes != null && cubes.WeaponRespawning(o, serverTick)) continue;
            var box = o.Box();
            foreach (var (tag, area) in areas)
            {
                if (tag.Entered.Contains(o.EntityId) || !area.Intersects(box)) continue;
                tag.Entered.Add(o.EntityId);
                var id = tag.Id;
                hits.Add(new VibrateHit(new VibrateRequest(o.Name, id.CastId, id.SkillId, id.Level, id.Motion, id.Attack, id.SendCount,
                    playerPosition), o.HitSound, new Vector3((float)o.Position.X, (float)o.Position.Y, (float)o.Position.Z) + o.Offset,
                    tag.AttackMaterial));
                if (o.SkillPauseFeedback) tag.Hit?.Invoke();
                break;
            }
        }
        return hits.Count;
    }

    /// <summary>
    /// The named sensors' loop (worldservice_1.cpp:9262-9316), before the tombs' and with the same areas (not emptied here):
    /// each field marker in name order that can be hit (FUN_140addea0: hittable, the hit timer not running, idle) and has
    /// reactionArrow takes the first area whose record has not entered the marker's entity and that intersects its box.
    /// The record keeps the entity id, FUN_140ade030(1, 1) starts the hit timer (the host plays the hit sound), the Breakable
    /// request goes out (the marker's name and the record's <see cref="TagIdentity"/>), and the record's FUN_1417591b0 runs
    /// when the box has SkillPauseControllFeedback. The area level read there is dead. Hits go to <paramref name="hits"/>
    /// (cleared first). With no area registered nothing is read.
    /// </summary>
    public int RunMarkers(BreakableObjects markers, List<BreakableHit> hits)
    {
        hits.Clear();
        if (areas.Count == 0 || markers == null) return 0;
        var list = markers.Sorted;
        long now = markers.NowMs;
        for (int i = 0; i < list.Count; i++)
        {
            var m = list[i];
            if (m.Entity == null || !m.CanBeHit(now) || !m.ReactionArrow) continue;   // the pass walks game objects (m_118, worldservice_1.cpp:9320): a marker without an entity is none
            var box = m.Box();
            foreach (var (tag, area) in areas)
            {
                if (tag.Entered.Contains(m.EntityId) || !area.Intersects(box)) continue;
                tag.Entered.Add(m.EntityId);
                markers.Hit(m);
                var id = tag.Id;
                hits.Add(new BreakableHit(new BreakableRequest(m.Name, id.CastId, id.SkillId, id.Level, id.Motion, id.Attack), m.HitSound,
                    new Vector3((float)m.Position.X, (float)m.Position.Y, (float)m.Position.Z)));
                if (m.SkillPauseFeedback) tag.Hit?.Invoke();
                break;
            }
        }
        return hits.Count;
    }

    /// <summary>The pass over <paramref name="tombs"/> then the end of the pass (<see cref="End"/>): each hit goes to
    /// <paramref name="hits"/> (cleared first). Returns the number of hits.</summary>
    public int Run(ReadOnlySpan<TombTarget> tombs, List<TombHit> hits)
    {
        int n = RunTombs(tombs, hits);
        End();
        return n;
    }

    /// <summary>The tombs' loop (:9319-9375) with the same areas (not emptied here): each hit goes to <paramref name="hits"/>
    /// (cleared first). Returns the number of hits.</summary>
    public int RunTombs(ReadOnlySpan<TombTarget> tombs, List<TombHit> hits)
    {
        hits.Clear();
        if (areas.Count == 0) return 0;
        foreach (var t in tombs)
        {
            var tomb = t.Tomb;
            if (tomb == null || !tomb.CanBeHit || t.Hostile || !tomb.ReactionArrow) continue;
            var box = tomb.Box(t.Position, t.RotDegrees);
            foreach (var (tag, area) in areas)
            {
                if (tag.Entered.Contains(tomb.EntityId) || !area.Intersects(box)) continue;
                tag.Entered.Add(tomb.EntityId);
                hits.Add(new TombHit(new TombstoneRequest(t.ObjectId, 1), tomb.HitSound, t.Position));
                tag.Hit?.Invoke();
                break;
            }
        }
        return hits.Count;
    }

    /// <summary>
    /// The movers' loop (worldservice_1.cpp:9378-9391), after the tombs' and with the same areas (not emptied here): each home
    /// ball of the world's movers (m_738) is tested against the areas in order until one accepts, and
    /// CUGCBallObject::FUN_140ded420 (ugcballobject.cpp:107-132) accepts every area, hit or not, so only the first area is
    /// tested. A hit sends the ball's HomeAction (7, 3) with the record's direction (<see cref="TagRecord.Dir"/>) and the
    /// direction to <paramref name="playerPosition"/>; the record keeps no entity, so the same area kicks again on the next
    /// pass. The kicks are added to <paramref name="kicks"/> (not cleared). The balls go in the order they were added.
    /// </summary>
    public int RunMovers(UgcBallManager balls, Vector3 playerPosition, List<HomeActionBallHitRequest> kicks)
    {
        if (areas.Count == 0 || balls == null) return 0;
        var (tag, area) = areas[0];
        int n = 0;
        var list = balls.All;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (!b.TryKick(area, tag.Dir, playerPosition, out var f, out var d)) continue;
            kicks.Add(new HomeActionBallHitRequest(b.ObjectId, f.X, f.Y, f.Z, d.X, d.Y, d.Z));
            n++;
        }
        return n;
    }

    /// <summary>The end of the pass: the areas are emptied (m_3f0.RemoveAll, worldservice_1.cpp:9392).</summary>
    public void End() => areas.Clear();
}
