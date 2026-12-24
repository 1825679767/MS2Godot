using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

/// <summary>The effect service a tail's links play on: the field's (<see cref="World.RegionSkills"/>) or a window avatar's
/// (<see cref="Ui.WindowEffects"/>, the Mushking skin preview).</summary>
public interface ITailEffects
{
    /// <summary>GetLeastLoadedRoot: the node a link's node goes under.</summary>
    Node3D LinkRoot { get; }
    /// <summary>FUN_1411a49c0 with the link's node as the actor: the kept effect's handle, 0 when nothing spawned.</summary>
    public int SpawnOn(string effect, Node3D actor, int casterKind);
    void SetVisible(int handle, bool visible);
    void FadeOut(int handle, float seconds);
    /// <summary>InsertEffect at a place, owned by nothing.</summary>
    void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind);
}

/// <summary>
/// A PC's tails from its additional effects (PC::m_mapTail1280, <see cref="BuffTailSet"/>) with their links on the field's
/// effect service: each link a node under the world effect root (the RegionSkills node) holding its kept effect
/// (FUN_1411a49c0 with the node as the request's actor), the end effect inserted at the link's place when it goes.
/// <see cref="Tick"/> is PC::Update's tail loop (pc.cpp:4478-4484); the owner is read from the PC's visual (its world place,
/// its turn about the up axis and its scale), in client space.
/// SetNodeAlpha on a link reaches the effect parts under it (<see cref="NodeFade.SetParts"/>).
/// </summary>
public sealed class PcTails : ITailLinks
{
    readonly RemoteLayer layer;
    readonly ITailEffects directFx;
    Node3D ownerRoot;
    public readonly BuffTailSet Set;
    /// <summary>The owner's visual of the last <see cref="Tick"/>: the PC the links' effects are for (the request's actor).</summary>
    Node3D ownerVisual;
    readonly Dictionary<int, (Node3D Node, int Handle)> links = new();
    int nextLink = 1;

    public PcTails(RemoteLayer layer, TailEffectTable table)
    {
        this.layer = layer;
        Set = new BuffTailSet(this, table.Find);
    }

    /// <summary>Direct effect-service constructor: scene checks without a network layer, and a window avatar's links (no
    /// buff tails then, <see cref="Set"/> stays empty). With <paramref name="ownerRoot"/> (an AvatarPC owner, class 0x6200044)
    /// the link nodes go under that root instead of <see cref="ITailEffects.LinkRoot"/> (taileffectobject.cpp:166-169).</summary>
    internal PcTails(ITailEffects fx, TailEffectTable table, Node3D ownerRoot = null)
    {
        directFx = fx;
        this.ownerRoot = ownerRoot;
        Set = new BuffTailSet(this, table.Find);
    }

    /// <summary>
    /// The kind every link and end effect is asked for: 0, the own PC's tails and another PC's alike. The link request
    /// (CTailEffectObject::FUN_140acee90 @0x140acee90, taileffectobject.cpp:165-185) and the end effect's
    /// (FUN_140acf570 @0x140acf570, :230-256) write kind 0 (Unk_TeRequest +0x08, taileffectobject.cpp:179 / :254) over the
    /// 9 that NoticeMessage's constructor starts it at (unit_140a52ef0_noticemessageaccessors.cpp:21-25), so
    /// FUN_1411a49c0 / InsertEffect (effectservice.cpp:1252-1267) get 0. So
    /// EffectSkipMgr::IsOutOfView culls none of them (effectskipmgr.cpp:133-151), onlyCasterMyPC parts are skipped
    /// (CEffectParam::vfunc_7, effectservice.cpp:245-259) and IsEffectTypeVisible (:2199-2206) hides none.
    /// </summary>
    public const int Kind = Ms2.Audio.SoundMusicEffectState.CasterSystem;

    /// <summary>The owner's model was built again (the window avatar's re-dress): its links move under the new root with their
    /// local transforms, as the client's entity root stays the same across a re-dress and its children with it.</summary>
    public void MoveOwnerRoot(Node3D root)
    {
        if (ownerRoot == null || root == null || ReferenceEquals(root, ownerRoot)) return;
        ownerRoot = root;
        foreach (var (node, _) in links.Values)
            if (GodotObject.IsInstanceValid(node) && node.GetParent() != root) node.Reparent(root, false);
    }

    /// <summary>The links alive now (for the checks).</summary>
    public int LinkNodes => links.Count;
    /// <summary>A link's node (for the checks); null for none.</summary>
    public Node3D LinkNode(int link) => links.TryGetValue(link, out var l) ? l.Node : null;

    ITailEffects Fx => directFx is GodotObject d && GodotObject.IsInstanceValid(d) ? directFx
        : layer != null && GodotObject.IsInstanceValid(layer) ? layer.EffectService : null;

    /// <summary>PC::Update's loop (pc.cpp:4480-4484) with the owner at <paramref name="visual"/>; <paramref name="dead"/> is its IsDead.</summary>
    public void Tick(Node3D visual, int objectId, bool dead = false)
    {
        if (!Set.Any || visual == null || !GodotObject.IsInstanceValid(visual) || !visual.IsInsideTree()) return;
        ownerVisual = visual;
        var g = visual.GlobalPosition;
        // Godot (x, y, z) is the client's (x, -z, y) (FieldBuilder.ToGodotPoint); a turn about Godot +y is the client's about +z
        var owner = new TailOwner(objectId, new System.Numerics.Vector3(g.X, -g.Z, g.Y), visual.GlobalRotation.Y, visual.Scale.X, dead);
        Set.Update(owner);
    }

    public int Spawn(string effect, int ownerId, bool visible, System.Numerics.Vector3 at, float turn, float scale)
    {
        int id = nextLink++;
        var fx = Fx;
        var node = new Node3D { Name = "TailLink" };
        // CTailEffectObject::FUN_140acee90 @0x140acee90 (taileffectobject.cpp:165-225): bare NiNode under GetLeastLoadedRoot()
        node.SetMeta(EffectAttach.PlainNodeMeta, true);
        // the request's actor is the owner PC (SetActor of the owner's object id, :177-180): its effects read the PC as their owner
        if (ownerVisual != null && GodotObject.IsInstanceValid(ownerVisual)) EffectOwners.ActAs(node, ownerVisual);
        int h = 0;
        // an AvatarPC owner: under its entity's root (FUN_141b6efc0); else GetLeastLoadedRoot
        var parent = ownerRoot == null ? fx?.LinkRoot : GodotObject.IsInstanceValid(ownerRoot) && ownerRoot.IsInsideTree() ? ownerRoot : null;
        if (fx != null && parent != null)
        {
            parent.AddChild(node);
            // Place before SpawnOn so EffectSkipMgr::IsOutOfView @0x1411b86e0 and sound events see the link's position, not (0, 0, 0)
            node.GlobalTransform = new Transform3D(new Basis(Vector3.Up, turn).Scaled(new Vector3(scale, scale, scale)), new Vector3(at.X, at.Z, -at.Y));
            h = fx.SpawnOn(effect, node, Kind);
            if (h != 0 && !visible) fx.SetVisible(h, false);
        }
        links[id] = (node, h);
        return id;
    }

    public void Place(int link, System.Numerics.Vector3 at, float turn, float scale)
    {
        if (!links.TryGetValue(link, out var l) || !GodotObject.IsInstanceValid(l.Node) || !l.Node.IsInsideTree()) return;
        l.Node.GlobalTransform = new Transform3D(new Basis(Vector3.Up, turn).Scaled(new Vector3(scale, scale, scale)), new Vector3(at.X, at.Z, -at.Y));
    }

    /// <summary>The link node's world place, turn and own scale now (GetWorldTranslate, GetWorldTransform, GetScale), in client space;
    /// the placed values for a link under the effect root or a node out of the tree.</summary>
    public (System.Numerics.Vector3 At, float Turn, float Scale) Current(int link, System.Numerics.Vector3 at, float turn, float scale)
    {
        if (ownerRoot == null || !links.TryGetValue(link, out var l) || !GodotObject.IsInstanceValid(l.Node) || !l.Node.IsInsideTree())
            return (at, turn, scale);
        var g = l.Node.GlobalPosition;
        return (new System.Numerics.Vector3(g.X, -g.Z, g.Y), l.Node.GlobalRotation.Y, l.Node.Scale.X);
    }

    public void SetAlpha(int link, float alpha)
    {
        if (links.TryGetValue(link, out var l) && GodotObject.IsInstanceValid(l.Node)) NodeFade.SetParts(l.Node, alpha);
    }

    public void SetVisible(int link, bool visible)
    {
        if (links.TryGetValue(link, out var l) && l.Handle != 0 && Fx is { } fx) fx.SetVisible(l.Handle, visible);
    }

    public void Stop(int link)
    {
        if (!links.Remove(link, out var l)) return;
        if (l.Handle != 0 && Fx is { } fx) fx.FadeOut(l.Handle, 0);
        if (GodotObject.IsInstanceValid(l.Node)) l.Node.QueueFree();
    }

    public void InsertAt(string effect, System.Numerics.Vector3 at, float scale)
    {
        if (string.IsNullOrEmpty(effect) || Fx is not { } fx) return;
        fx.Insert(effect, new Xform(new Vec3(at.X, at.Y, at.Z), Xform.Identity.R, scale), true, 0, Kind);
    }
}
