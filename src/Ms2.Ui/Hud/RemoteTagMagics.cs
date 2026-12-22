using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// The other players' magics from SkillDamage mode 0 (CSceneStateGame::FUN_14171c1d0 @0x14171c1d0, scenestategame.cpp:5511)
/// and the start ticks their cast records give them. Per owner: its magics (<see cref="OwnTagMagics"/>, ticked as an owner
/// other than the local player), its current cast record (the PCBase list's, which PlayCastStartEffect replaces before the
/// state is entered again, stateskill.cpp:1820) and the record of its running skill state (StateSkill m_spRecord: the one the
/// state was entered with, so the exit of a state entered again runs on the old record).
/// A record keeps its attacks' fire ticks (CSkillRecord m_mapC0) and its models waiting for them (m_listModels, the
/// m_magics StateSkill reads); SetTargetStartTicks (stateskill.cpp:1370) walks the models in order, sets each one's start tick
/// from its attack's tick, returns at the first attack without one, and empties the list once all are set.
/// STILL-OPEN: the record's m_nA0 (FUN_14171c1d0 takes a record only when it is 0) and vfunc_3's stopped-PC test are not
/// read; FUN_141673ce0 returning no record (the state then not entered) is not followed by the remote's states.
/// </summary>
public sealed class RemoteTagMagics
{
    sealed class Record
    {
        public long Uid;
        public int Motion;
        public readonly Dictionary<int, int> Ticks = new(4);
        public readonly List<(int Attack, OwnTagMagics.Magic Model)> Models = new(4);
    }

    // Spare: a record neither the current one nor the state's, taken again by the next cast (its lists keep their storage),
    // so a cast's attack ticks and waiting models allocate nothing past an owner's first two casts
    sealed class Owner
    {
        public readonly OwnTagMagics Magics = new();
        public Record Current, State, Spare;
    }

    static Record Take(Owner o, long uid, int motion)
    {
        var r = o.Spare ?? new Record();
        o.Spare = null;
        r.Uid = uid;
        r.Motion = motion;
        r.Ticks.Clear();
        r.Models.Clear();
        return r;
    }

    static void Release(Owner o, Record r)
    {
        if (r != null && r != o.Current && r != o.State) o.Spare = r;
    }

    readonly Dictionary<int, Owner> owners = new();
    HitEffectThrottle hitEffects;
    SkillMagicGuides guides;

    /// <summary>The field's skill guides every owner's magic control magics follow (<see cref="OwnTagMagics.Guides"/>).</summary>
    public SkillMagicGuides Guides
    {
        get => guides;
        set
        {
            guides = value;
            foreach (var o in owners.Values) o.Magics.Guides = value;
        }
    }
    Func<int, string, Vector3> nodePosition;

    /// <summary>The owner's vf36_GetNodePosition (owner id, node name; client space), which a path segment magic's start
    /// follows every tick (<see cref="OwnTagMagics.NodePosition"/>); null takes the owner's position.</summary>
    public Func<int, string, Vector3> NodePosition
    {
        get => nodePosition;
        set
        {
            nodePosition = value;
            foreach (var (id, o) in owners) o.Magics.NodePosition = NodeOf(id);
        }
    }

    Func<string, Vector3> NodeOf(int ownerId)
    {
        var f = nodePosition;
        return f == null ? null : node => f(ownerId, node);
    }

    /// <summary>The hit effect throttle every owner's magics share (the objects' FUN_14146c990 state); null keeps each
    /// owner's own.</summary>
    public HitEffectThrottle HitEffects
    {
        get => hitEffects;
        set
        {
            hitEffects = value;
            if (value != null) foreach (var o in owners.Values) o.Magics.HitEffects = value;
        }
    }

    /// <summary>CContentShutdown 0x73 for every owner's bounce-off effect (<see cref="OwnTagMagics.BounceEffectShutdown"/>).</summary>
    public Func<bool> BounceEffectShutdown
    {
        get => bounceEffectShutdown;
        set
        {
            bounceEffectShutdown = value;
            foreach (var o in owners.Values) o.Magics.BounceEffectShutdown = value;
        }
    }
    Func<bool> bounceEffectShutdown;

    /// <summary>COptimizer::IsUpdateEnabled for every owner's bounce-off effect (<see cref="OwnTagMagics.UpdateEnabled"/>).</summary>
    public Func<bool> UpdateEnabled
    {
        get => updateEnabled;
        set
        {
            updateEnabled = value;
            foreach (var o in owners.Values) o.Magics.UpdateEnabled = value;
        }
    }
    Func<bool> updateEnabled;

    /// <summary>The optimizer's hide of a magic's owner for every owner's magics (<see cref="OwnTagMagics.OwnerHidden"/>).</summary>
    public Func<int, bool> OwnerHidden
    {
        get => ownerHidden;
        set
        {
            ownerHidden = value;
            foreach (var o in owners.Values) o.Magics.OwnerHidden = value;
        }
    }
    Func<int, bool> ownerHidden;

    /// <summary>The effect files that ignore the optimizer, for every owner's magics (<see cref="OwnTagMagics.IgnoresOptimize"/>).</summary>
    public Func<string, bool> IgnoresOptimize
    {
        get => ignoresOptimize;
        set
        {
            ignoresOptimize = value;
            foreach (var o in owners.Values) o.Magics.IgnoresOptimize = value;
        }
    }
    Func<string, bool> ignoresOptimize;

    /// <summary>The magics of <paramref name="ownerId"/> still kept (0 for an unknown owner).</summary>
    public int Count(int ownerId) => owners.TryGetValue(ownerId, out var o) ? o.Magics.Count : 0;

    /// <summary>Whether any owner keeps a magic.</summary>
    public bool Any
    {
        get
        {
            foreach (var o in owners.Values) if (o.Magics.Count != 0) return true;
            return false;
        }
    }

    /// <summary>The models of the owner's skill state record still waiting for a start tick (for the checks).</summary>
    public int Pending(int ownerId) => owners.TryGetValue(ownerId, out var o) && o.State != null ? o.State.Models.Count : 0;

    /// <summary>Every owner's path segment effects playing now (<see cref="OwnTagMagics.RaySegments"/>).</summary>
    public void RaySegments(List<MagicRaySegment> into)
    {
        foreach (var o in owners.Values) o.Magics.RaySegments(into);
    }

    /// <summary>Every owner's magic scene effects shown now (<see cref="OwnTagMagics.SceneEffects"/>).</summary>
    public void SceneEffects(List<MagicSceneEffect> into)
    {
        foreach (var o in owners.Values) o.Magics.SceneEffects(into);
    }

    /// <summary>The path segment effects of <paramref name="ownerId"/>'s magics playing now (an owner's own object kind).</summary>
    public void RaySegments(int ownerId, List<MagicRaySegment> into)
    {
        if (owners.TryGetValue(ownerId, out var o)) o.Magics.RaySegments(into);
    }

    /// <summary>The scene effects of <paramref name="ownerId"/>'s magics shown now (an owner's own object kind).</summary>
    public void SceneEffects(int ownerId, List<MagicSceneEffect> into)
    {
        if (owners.TryGetValue(ownerId, out var o)) o.Magics.SceneEffects(into);
    }

    /// <summary>Every owner's magics still alive (<see cref="OwnTagMagics.LiveMagics"/>).</summary>
    public void LiveMagics(List<MagicSceneEffect> into)
    {
        foreach (var o in owners.Values) o.Magics.LiveMagics(into);
    }

    /// <summary>Every owner's magics' target keep effects now (<see cref="OwnTagMagics.TargetKeepEffects"/>).</summary>
    public void TargetKeepEffects(List<MagicTargetKeepEffect> into)
    {
        foreach (var o in owners.Values) o.Magics.TargetKeepEffects(into);
    }

    /// <summary>The target keep effects of <paramref name="ownerId"/>'s magics now (an owner's own object kind).</summary>
    public void TargetKeepEffects(int ownerId, List<MagicTargetKeepEffect> into)
    {
        if (owners.TryGetValue(ownerId, out var o)) o.Magics.TargetKeepEffects(into);
    }

    /// <summary>Every owner's id, with or without magics, into <paramref name="into"/> after clearing it.</summary>
    public void Owners(List<int> into)
    {
        into.Clear();
        foreach (var id in owners.Keys) into.Add(id);
    }

    /// <summary>The owner's magics (for the checks).</summary>
    internal OwnTagMagics MagicsOf(int ownerId) => owners.TryGetValue(ownerId, out var o) ? o.Magics : null;

    Owner Get(int ownerId)
    {
        if (!owners.TryGetValue(ownerId, out var o))
        {
            owners[ownerId] = o = new Owner();
            if (hitEffects != null) o.Magics.HitEffects = hitEffects;
            o.Magics.BounceEffectShutdown = bounceEffectShutdown;
            o.Magics.UpdateEnabled = updateEnabled;
            o.Magics.OwnerHidden = ownerHidden;
            o.Magics.IgnoresOptimize = ignoresOptimize;
            o.Magics.NodePosition = NodeOf(ownerId);
            o.Magics.Guides = guides;
        }
        return o;
    }

    /// <summary>
    /// PCBase::FUN_141673ce0 from PlayCastStartEffect: the owner's record list replaced by a new record of the cast
    /// <paramref name="uid"/> and motion <paramref name="motion"/> unless a record with both is there. True when replaced.
    /// </summary>
    public bool BeginCast(int ownerId, long uid, int motion)
    {
        var o = Get(ownerId);
        if (o.Current != null && o.Current.Uid == uid && o.Current.Motion == motion) return false;
        var old = o.Current;
        o.Current = Take(o, uid, motion);
        Release(o, old);
        return true;
    }

    /// <summary>StateSkill's entry: its record is the owner's current one.</summary>
    public void SkillEntered(int ownerId)
    {
        var o = Get(ownerId);
        var old = o.State;
        o.State = o.Current;
        Release(o, old);
    }

    /// <summary>
    /// FUN_14171c1d0 for the owner <paramref name="d"/>.OwnerId at <paramref name="nowMs"/>: spCast is the owner's current
    /// record when its uid and motion are the packet's (PCBase::FUN_141673bf0(tagId, srcLevel)); without it only a bServer
    /// packet makes magics, and they join no record. <paramref name="skill"/> and <paramref name="attack"/> are the packet's
    /// skill level and attack (CMagicModel::Init fails without them, for every record alike). The caller drops an absent
    /// owner (FUN_1414609e0 returns at once without it). Returns the number of magics made.
    /// A bServer packet's root tags start at the receipt time on the owner's clock (scenestategame.cpp:5532-5537, 5572:
    /// CMainSystem::GetTimeByKind of the owner's kind, mainsystem.cpp:290), the clock the magic ticks on
    /// (CMagic::FUN_141467440, magicdata.cpp:2375, the tag's m_nTimeMode being the same owner's kind, skillrecord.cpp:83).
    /// A PC owner's kind is 1 or 3 (avatarpc.cpp:746, pcbase.cpp:1094; a ridee takes its rider's, ridee.cpp:543), the
    /// game time, so <paramref name="nowMs"/> on the field clock is that start.
    /// </summary>
    public int OnDamage(SkillDamage d, SkillData skill, SkillAttackData attack, MagicPathTable paths, int nowMs,
        MagicRayCast rayCast, ReadOnlySpan<HitCandidate> objects)
    {
        if (d.Mode != 0 || d.Projectiles == null || skill == null || attack == null) return 0;
        // an owner without a record keeps no entry for a packet that makes nothing
        if (!owners.TryGetValue(d.OwnerId, out var o) && !d.FromServer) return 0;
        o ??= Get(d.OwnerId);
        var cast = o.Current != null && o.Current.Uid == d.CastUid && o.Current.Motion == d.Motion ? o.Current : null;
        if (cast == null && !d.FromServer) return 0;
        var start = new Vector3(d.Position.X, d.Position.Y, d.Position.Z);
        return o.Magics.AddRemote(skill, attack, d.CastUid, d.AttackPoint, start, d.MagicDirection, d.Projectiles, d.FromServer, nowMs,
            paths, d.OwnerId, rayCast, objects, cast?.Models);
    }

    /// <summary>
    /// The skill guide create of <paramref name="ownerId"/>, a player other than the local one (CSkillMagicControlGuide::vfunc_127,
    /// <see cref="OwnTagMagics.AddGuide"/>): one magic per tag of <paramref name="magic"/> at the guide's point
    /// <paramref name="at"/>, started at <paramref name="nowMs"/>, joining no record. Returns the number made.
    /// </summary>
    public int OnGuideCreate(int ownerId, SkillData skill, GuideMagic magic, Vector3 at, Vector3 dir, MagicPathTable paths,
        int nowMs, MagicRayCast rayCast, ReadOnlySpan<HitCandidate> objects) =>
        skill == null || magic == null ? 0 : Get(ownerId).Magics.AddGuide(skill, magic, at, dir, nowMs, paths, ownerId, rayCast, objects);

    /// <summary>The skill guide remove's RemoveCasterModels(<paramref name="tagId"/>, 1, 1) on every owner's magics (the
    /// service's models of that cast, <see cref="OwnTagMagics.RemoveCaster"/>). Returns the number marked.</summary>
    public int RemoveCaster(long tagId)
    {
        int n = 0;
        foreach (var o in owners.Values) n += o.Magics.RemoveCaster(tagId);
        return n;
    }

    /// <summary>FUN_1417ecce0 for an owner other than the local player (stateskill.cpp:1316): the state record's tick of the
    /// attack <paramref name="attack"/> becomes <paramref name="nowMs"/>, then SetTargetStartTicks (FireCurrentAttack and
    /// FireFirstAttack call it after).</summary>
    public void AttackFired(int ownerId, int attack, int nowMs)
    {
        if (!owners.TryGetValue(ownerId, out var o) || o.State == null) return;
        o.State.Ticks[attack] = nowMs;
        SetTargetStartTicks(o.State);
    }

    /// <summary>
    /// StateSkill::vfunc_5 (stateskill.cpp:512-535): RemoveCasterModels of the state record's cast
    /// (<see cref="OwnTagMagics.CancelCaster"/>), then, with models still waiting, every one's attack tick becomes
    /// <paramref name="nowMs"/> and SetTargetStartTicks runs. Returns the number of magics dropped.
    /// </summary>
    public int SkillExited(int ownerId, int nowMs)
    {
        if (!owners.TryGetValue(ownerId, out var o) || o.State == null) return 0;
        var r = o.State;
        int n = o.Magics.CancelCaster(r.Uid, nowMs);
        if (r.Models.Count != 0)
        {
            foreach (var (attack, _) in r.Models) r.Ticks[attack] = nowMs;
            SetTargetStartTicks(r);
        }
        return n;
    }

    /// <summary>
    /// One tick of the owner's magics: StateSkill::vfunc_3's SetTargetStartTicks while <paramref name="inSkill"/> and models
    /// wait, then the magics' tick (<see cref="OwnTagMagics.Tick(int, int, in MagicOwner, ReadOnlySpan{HitCandidate}, KeptCastRecords, TombTagPass, List{SkillHitRequest}, Func{int}, MagicRayBlocked, bool, MagicRayCast, List{SkillSplashRequest}, List{MagicEndEffect}, List{MagicHitSound})"/>)
    /// over <paramref name="objects"/> (the owner the <see cref="HitCandidate.IsOwner"/> one), their end effects into
    /// <paramref name="endEffects"/>. Nothing is sent, registered or sounded for this owner.
    /// </summary>
    public void Tick(int ownerId, bool inSkill, int nowMs, in MagicOwner owner, ReadOnlySpan<HitCandidate> objects, Func<int> rand,
        MagicRayCast rayCast, List<MagicEndEffect> endEffects, bool pkMode = false)
    {
        if (!owners.TryGetValue(ownerId, out var o) || o.Magics.Count == 0) return;
        if (inSkill && o.State != null && o.State.Models.Count != 0) SetTargetStartTicks(o.State);
        o.Magics.Tick(nowMs, 0, owner, objects, null, null, null, rand, null, pkMode, rayCast, null, endEffects, null);
    }

    /// <summary>The owner left the field: its records and magics go.</summary>
    public void Remove(int ownerId) => owners.Remove(ownerId);

    public void Clear() => owners.Clear();

    static void SetTargetStartTicks(Record r)
    {
        foreach (var (attack, model) in r.Models)
        {
            if (!r.Ticks.TryGetValue(attack, out int tick)) return;
            if (model != null) OwnTagMagics.SetStart(model, tick);
        }
        r.Models.Clear();
    }
}
