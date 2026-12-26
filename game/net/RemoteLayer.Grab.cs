using System.Collections.Generic;
using Godot;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

// StateGrabTarget's grabber (statedatagrabtarget.cpp vfunc_3) and PCBase's grab nodes (m_unk_bb8, FUN_141675980).
public sealed partial class RemoteLayer
{
    /// <summary>
    /// PCBase::FUN_141675980 (@0x141675980, pcbase.cpp:3075-3121): the names m_unk_bb8 may hold, "%s%02d" of
    /// s_partNames (pcbase.cpp:773: Head, Body, Back, RHand, LHand, RFoot, LFoot, Tail, Hold_Point) and 00 to 29, the model's
    /// nodes of those names; FUN_1416758a0's lookup by any other name finds nothing.
    /// </summary>
    static readonly HashSet<string> GrabNodeNames = MakeGrabNodeNames();

    static HashSet<string> MakeGrabNodeNames()
    {
        var n = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var part in (string[])["Head", "Body", "Back", "RHand", "LHand", "RFoot", "LFoot", "Tail", "Hold_Point"])
            for (int j = 0; j < 30; j++) n.Add(part + j.ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
        return n;
    }

    /// <summary>
    /// StateGrabTarget::vfunc_3's grabber (@0x141024680, statedatagrabtarget.cpp:118-144): WorldService::FUN_141bd1200 over
    /// the field's users, the own pc (<see cref="SelfPc"/>) and the npcs; its IsDead; its buff list's FUN_1409709b0 (the
    /// other player's <c>Buffs</c>, the own <see cref="LiveSession.OwnBuffList"/>, an npc's <see cref="NpcBuffStunned"/>); and
    /// FUN_1416758a0(<paramref name="node"/>), the body's skeleton bone of that grab node name, its world rotation and
    /// translate in MS2 axes.
    /// </summary>
    public HoldTarget FindGrabTarget(int id, string node)
    {
        var t = Grabber(id, out var visual);
        if (t.Kind == HoldKind.None) return t;
        if (string.IsNullOrEmpty(node) || !GrabNodeNames.Contains(node)) return t;
        if (GrabSkeleton(visual) is not { } sk) return t;
        var key = (sk.GetInstanceId(), node);
        if (!holdBones.TryGetValue(key, out int bone)) holdBones[key] = bone = ModelBuilder.FindBone(sk, node);
        if (bone < 0) return t;
        World.OffscreenAnimation.SettleSkeleton(sk);
        SetNode(ref t, sk.GlobalTransform * sk.GetBoneGlobalPose(bone), null);
        return t;
    }

    /// <summary>WorldService::FUN_141bd1200's actor of <paramref name="id"/> (the field's users, the own pc, the npcs), its
    /// IsDead and its buff list's stun (FUN_1409709b0), with its body; Kind None when there is none.</summary>
    HoldTarget Grabber(int id, out Node3D visual)
    {
        var t = default(HoldTarget);
        visual = null;
        if (users.TryGetValue(id, out var r))
        {
            t.Kind = HoldKind.Pc; visual = r.Visual;
            t.Dead = r.Pc?.States.Dead ?? false;
            t.Stunned = r.Buffs?.IsStunned ?? false;
        }
        else if (SelfPc?.Invoke(id) is { } self && IsInstanceValid(self))
        {
            t.Kind = HoldKind.Pc; visual = self.Visual;
            t.Dead = self.DeadFlag;
            t.Stunned = LiveSession.Instance?.OwnBuffList?.IsStunned ?? false;
        }
        else if (npcs.HoldInfo(id, out int npcId, out bool dead, out visual))
        {
            t.Kind = HoldKind.Npc; t.NpcId = npcId; t.Dead = dead;
            t.Stunned = NpcBuffStunned(id);
        }
        return t;
    }

    static Skeleton3D GrabSkeleton(Node3D visual) =>
        visual != null && IsInstanceValid(visual) ? visual.GetNodeOrNull<Skeleton3D>(HoldSkeletonPath) : null;

    /// <summary>Each skeleton's grab nodes (m_unk_bb8): its bones named in <see cref="GrabNodeNames"/>, in the map's
    /// ordinal key order; built once per skeleton.</summary>
    readonly Dictionary<ulong, (string Name, int Bone)[]> grabBones = new();

    /// <summary>
    /// PC::FUN_1416538d0's grabber tests and node search (@0x1416538d0, pc.cpp:2796-2822): the record's owner
    /// <paramref name="ownerId"/> gone, dead (IsDead), stunned (FUN_1409709b0) or without grab nodes (HasGrabNodes,
    /// pcbase.cpp:3145-3148) gives null; else PCBase::FindNearestGrabNode (@0x141675cd0, pcbase.cpp:3126-3141), the node of
    /// m_unk_bb8 whose world translate is nearest to <paramref name="pos"/> (the PC's vfunc_18, MS2 axes), the first in key
    /// order on a tie (strict &lt;). FindNearestGrabNode does not read the category it is given, so each category of the
    /// attack finds the same node.
    /// </summary>
    public string NearestGrabNode(int ownerId, System.Numerics.Vector3 pos)
    {
        var t = Grabber(ownerId, out var visual);
        if (t.Kind == HoldKind.None || t.Dead || t.Stunned) return null;
        if (GrabSkeleton(visual) is not { } sk) return null;
        ulong key = sk.GetInstanceId();
        if (!grabBones.TryGetValue(key, out var bones)) grabBones[key] = bones = GrabBonesOf(sk);
        if (bones.Length == 0) return null;
        World.OffscreenAnimation.SettleSkeleton(sk);   // the bones of a grabber the engine poses: its pose at the clock
        var world = ToClient * sk.GlobalTransform;
        BakedPlayer.Pose(sk);   // a baked body's skeleton holds the bake's pose only once posed
        var p = new Vector3(pos.X, pos.Y, pos.Z);
        string nearest = null;
        float best = float.MaxValue;
        foreach (var (name, bone) in bones)
        {
            float d = (world * sk.GetBoneGlobalPose(bone).Origin - p).Length();
            if (d < best) { best = d; nearest = name; }
        }
        return nearest;
    }

    static (string Name, int Bone)[] GrabBonesOf(Skeleton3D sk)
    {
        var list = new List<(string Name, int Bone)>();
        int n = sk.GetBoneCount();
        for (int i = 0; i < n; i++)
            if (sk.GetBoneName(i) is { } name && GrabNodeNames.Contains(name)) list.Add((name, i));
        list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return list.ToArray();
    }

    /// <summary>
    /// CSceneStateGame::FUN_14171e860 (@0x14171e860, scenestategame.cpp:7127-7143), SkillDamage mode 7: each listed id that
    /// WorldService::FindPCById finds among the field's other players lets go when its StateGrabTarget holds
    /// <paramref name="grabberId"/> (<see cref="RemotePcStates.Release"/>).
    /// </summary>
    void ReleaseGrabbed(int grabberId, List<int> released)
    {
        if (released == null) return;
        foreach (int id in released)
            if (users.TryGetValue(id, out var r)) r.Pc?.States.Release(grabberId);
    }
}
