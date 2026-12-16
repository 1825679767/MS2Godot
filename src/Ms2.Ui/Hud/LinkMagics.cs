using System.Numerics;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// The link magics: SkillDamage mode 8 (CSceneStateGame::FUN_14171e9a0 @0x14171e9a0, scenestategame.cpp:7149-7181) makes, by
/// its tag, one CMagicModel whose magic (m_n53C 1) lays the attack's &lt;chain effect&gt; (<see cref="SkillAttackData.ChainEffect"/>)
/// as a two point effect from its owner to its caster, both ends followed every frame.
/// <list type="bullet">
/// <item>Create: SkillTargetRecord::Init(tag, 0, owner, caster, skill, level, motion 0, zero direction, 0, index 0, attack 0, 0)
/// (skillrecord.cpp:68) fails for an unknown skill or level; FindModel(tag, 0) keeps a model of the tag; CMagicModel::Init
/// (magicdata.cpp:2605-2620) takes the record's attack (motion 0, attack 0) and its magicPathID's row 0 (FUN_14145c300,
/// <see cref="MagicPathTable.Get"/>; LoadMagicPath always adds the default id 0, magicdata.cpp:366-371), none of which there
/// makes no model; CMagic::Init (:672) makes none without the owner.</item>
/// <item>Destroy: DestroyModel(tag, 0) (:7177).</item>
/// <item>Each frame, CMagicModel::Update (:2540) for m_n53C: CMagic::FUN_141463960 (:1630-1696), then RemoveModel when the
/// owner is gone. The magic's state stays 0 (its tick FUN_14145de80 never runs), so IsFinished never holds.</item>
/// <item>FUN_141463960 does nothing for an attack without a chain effect or an arrow record (FUN_141759090,
/// <see cref="SkillAttackData.ArrowRecord"/>), nor while the owner is missing or dead. Else FUN_1414609e0 (:1396; bBeam)
/// takes the start from the owner's fire node (<see cref="OwnTagMagics.StartPoint"/> with the zero record direction) and
/// the end is the caster's hit point (FUN_141467100, else position plus extent). The first such frame (m_n280) spawns the
/// effect only with a caster, the owner not hidden by the optimizer (COptimizer::FUN_14161ce60) and the start inside the
/// sight range (ShouldCullByDistance, never for the local player's magic); it is never tried again. Later frames rewrite
/// the two points, and clear them while the caster is missing.</item>
/// </list>
/// The other CMagic paths skip m_n53C (FUN_141462900 :1218 returns for 1, FUN_141461bd0 :2065 for any): no path segments, no
/// collision, no hit. 0 B per frame past the lists' growth.
/// </summary>
public sealed class LinkMagics
{
    /// <summary>One link (CMagicModel and its CMagic of m_n53C 1).</summary>
    public sealed class Link
    {
        public long Tag;
        public int Key, Owner, Caster, SkillId;
        /// <summary>The owner's object kind (FUN_141bd19d0), the effect's caster kind (the caller's).</summary>
        public int Kind;
        /// <summary>Whether the owner is a hostile enemy (never a friendly NPC).</summary>
        public bool Danger;
        public SkillAttackData Attack;
        public MagicPathMove Row;
        /// <summary>m_n280: the first frame ran.</summary>
        public bool Started;
        /// <summary>The effect was spawned (m_slots[0].m_nEffect).</summary>
        public bool Spawned;
        /// <summary>The slot's point list holds two points.</summary>
        public bool HasPoints;
        public Vector3 From, To;
    }

    /// <summary>The owner as the link reads it: there (FUN_141bd1200 / FindObjectById), dead (IsDead), its fire node
    /// (vf36_GetNodePosition), hidden by the optimizer (FUN_14161ce60) and the local player (no distance cull).</summary>
    public readonly record struct Owner(bool There, bool Dead, Vector3 Node, bool Hidden, bool LocalPlayer);

    /// <summary>The owner's state by its id and the attack's fire node.</summary>
    public delegate Owner OwnerOf(int ownerId, string fireNode);
    /// <summary>The caster's end point for the link starting at <paramref name="start"/> (<see cref="EndPoint"/>); false when
    /// the caster is not there.</summary>
    public delegate bool CasterPoint(Link link, Vector3 start, out Vector3 at);

    /// <summary>
    /// The beam's end on the caster (magicdata.cpp:1665-1672): with collision parts CMagic::FUN_141467100 (:2420-2452), the
    /// part centre nearest the start, its z capped at the start's z plus the attack range's height and add z (and the control end's z with a control value set); else the
    /// caster's position plus vfunc_37's extent.
    /// STILL-OPEN: the link's m_n534 1 makes FUN_141467100 take vfunc_28's parts; the parts here are vfunc_27's posed boxes
    /// (<see cref="HitCandidate.PartBoxes"/>, as the own magics take with m_n534 0).
    /// </summary>
    public static Vector3 EndPoint(in HitCandidate o, Link link, Vector3 start)
    {
        if (!o.Parts) return o.Position + OwnTagMagics.Extent(o);
        var range = link.Attack.Range;
        var d = link.Row;
        float cap = start.Z + range.Height + range.Add.Z;
        if (d.Control0 != Vector3.Zero || d.Control1 != Vector3.Zero || d.ControlEnd != Vector3.Zero) cap += d.ControlEnd.Z;
        var parts = o.PartsPosed ? o.PartBoxes.Span : default;
        if (parts.IsEmpty)
        {
            var p = o.Body.Center;
            if (p.Z > cap) p.Z = cap;
            return p;
        }
        float nearest = float.MaxValue;
        var best = Vector3.Zero;
        for (int i = 0; i < parts.Length; i++)
        {
            var c = parts[i].Center;
            if (c.Z > cap) c.Z = cap;
            float dist = Vector3.Distance(start, c);
            if (nearest > dist) { nearest = dist; best = c; }
        }
        return best;
    }

    readonly List<Link> links = new();
    int nextKey;

    public int Count => links.Count;
    public IReadOnlyList<Link> All => links;
    public bool Any => links.Count != 0;

    /// <summary>FUN_14171e9a0 with create: the link made, or null (no record, a model of the tag already, no attack, no magic
    /// path row, no owner).</summary>
    public Link Create(long tag, SkillData skill, int level, int ownerId, int casterId, MagicPathTable paths, Func<int, bool> ownerThere)
    {
        var lv = skill?.GetLevelData(level);
        if (lv == null) return null;
        foreach (var l in links) if (l.Tag == tag) return null;
        var attack = lv.Motions.Count > 0 && lv.Motions[0].Attacks.Count > 0 ? lv.Motions[0].Attacks[0] : null;
        if (attack == null) return null;
        var row = (paths ?? MagicPathTable.Empty).Get(attack.MagicPathId, 0);
        if (row == null || !ownerThere(ownerId)) return null;
        var link = new Link { Tag = tag, Key = ++nextKey, Owner = ownerId, Caster = casterId, SkillId = (int)skill.Id, Attack = attack, Row = row };
        links.Add(link);
        return link;
    }

    /// <summary>FUN_14171e9a0 without create: DestroyModel(tag, 0). True when a link went.</summary>
    public bool Destroy(long tag)
    {
        for (int i = 0; i < links.Count; i++)
            if (links[i].Tag == tag) { links.RemoveAt(i); return true; }
        return false;
    }

    public void Clear() => links.Clear();

    /// <summary>One frame of every link (CMagicModel::Update), then the shown ones' effects into <paramref name="into"/>
    /// (slot 0, the chain effect with the two points; the scene at the start, turned by the zero record direction).</summary>
    public void Tick(OwnerOf owner, CasterPoint caster, FieldSight sight, List<MagicRaySegment> into)
    {
        for (int i = links.Count - 1; i >= 0; i--)
        {
            var l = links[i];
            var o = owner(l.Owner, l.Row.FireNode);
            Frame(l, o, caster, sight);
            if (!o.There) links.RemoveAt(i);
        }
        if (into != null) Segments(into, -1);
    }

    /// <summary>The shown links' effects of owner kind <paramref name="kind"/> (-1 for all) into <paramref name="into"/>: slot 0,
    /// the chain effect with the two points (both the end while the list is empty), the scene at the start turned by the zero
    /// record direction (FUN_1414609e0's MakeZRotation(DirectionToNegYawRadians(m_ptDefaultDir))).</summary>
    public void Segments(List<MagicRaySegment> into, int kind, bool? danger = null)
    {
        float yaw = -(OwnTagMagics.YawDegrees(Vector3.Zero) * 3.1415927f / 180f);
        Vector3 x = Turn(yaw, Vector3.UnitX), y = Turn(yaw, Vector3.UnitY);
        foreach (var l in links)
            if (l.Spawned && (kind < 0 || l.Kind == kind) && (danger == null || l.Danger == danger.Value))
                into.Add(new MagicRaySegment(l.Key, 0, l.Attack.ChainEffect, l.HasPoints ? l.From : l.To, l.To, l.From, x, y, Vector3.UnitZ, l.Owner, l.SkillId));
    }

    /// <summary>CMagic::FUN_141463960.</summary>
    static void Frame(Link l, in Owner o, CasterPoint caster, FieldSight sight)
    {
        if (l.Attack.ArrowRecord || l.Attack.ChainEffect.Length == 0) return;
        if (!o.There || o.Dead) return;
        var start = OwnTagMagics.StartPoint(l.Row, Vector3.Zero, o.Node);
        bool there = caster(l, start, out var end);
        if (!l.Started)
        {
            l.Started = true;
            if (!there) return;
            if (!o.Hidden && (o.LocalPlayer || !sight.IsOutside(start)))
            {
                l.Spawned = true;
                l.HasPoints = true;
                l.From = start;
                l.To = end;
            }
            return;
        }
        l.HasPoints = there;
        if (!there) return;
        l.From = start;
        l.To = end;
    }

    /// <summary>efd::Matrix3::MakeZRotation(<paramref name="t"/>) times <paramref name="v"/>.</summary>
    static Vector3 Turn(float t, Vector3 v)
    {
        float c = MathF.Cos(t), s = MathF.Sin(t);
        return new Vector3(v.X * c + v.Y * s, -v.X * s + v.Y * c, v.Z);
    }
}
