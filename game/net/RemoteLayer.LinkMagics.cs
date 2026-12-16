using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The link magics (SkillDamage mode 8, CSceneStateGame::FUN_14171e9a0, scenestategame.cpp:7149-7181): a CMagicModel per tag
// whose magic lays its attack's <chain effect> from its owner to its caster (LinkMagics).
public sealed partial class RemoteLayer
{
    readonly LinkMagics linkMagics = new();
    // the beams by their owner's (object kind, hostility) (FUN_141bd19d0: MyPC 1, PCBase 3, CNpc::vfunc_58's 5 or 6, a pet's 2 or 4)
    readonly Dictionary<(int Kind, bool Danger), MagicRayEffects> linkRayEffects = new();
    LinkMagics.OwnerOf linkOwner;
    LinkMagics.CasterPoint linkCaster;
    IReadOnlyList<Ms2.Formats.World.EffectDummy> linkOwnDummies;
    int linkOwnDummiesGender = -1;
    /// <summary>The link magics made and the beams spawned (for the checks).</summary>
    public int LinkMagicsMade;
    public int LinkRaysSpawned { get { int n = 0; foreach (var r in linkRayEffects.Values) n += r.Spawned; return n; } }
    /// <summary>The link magics now and their beams shown.</summary>
    public (int Links, int Shown) LinksNow { get { int n = 0; foreach (var r in linkRayEffects.Values) n += r.Count; return (linkMagics.Count, n); } }

    /// <summary>
    /// FUN_14171e9a0: create makes the tag's link magic (<see cref="LinkMagics.Create"/>) for an owner WorldService::FindObjectById
    /// finds (the local player, another player, an npc); without create DestroyModel(tag, 0).
    /// </summary>
    void OnLinkMagic(SkillDamage d)
    {
        if (!d.Create)
        {
            linkMagics.Destroy(d.CastUid);
            return;
        }
        var tables = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        var link = linkMagics.Create(d.CastUid, tables.Skills.GetSkillData((uint)d.SkillId), d.Level, d.OwnerId, d.CasterId,
            tables.MagicPaths, LinkOwnerThere);
        if (FxTrace || LiveSession.LiveCheck)
            GD.Print($"live: link magic {d.CastUid} skill {d.SkillId} level {d.Level} owner {d.OwnerId} caster {d.CasterId} made {link != null}");
        if (link == null) return;
        link.Kind = LinkOwnerKind(d.OwnerId);
        link.Danger = IsHostileOwner(d.OwnerId);
        if (!linkRayEffects.ContainsKey((link.Kind, link.Danger)))
            linkRayEffects[(link.Kind, link.Danger)] = new MagicRayEffects(link.Kind, link.Danger);
        LinkMagicsMade++;
    }

    bool LinkOwnerThere(int id) =>
        id == Tracker.SelfObjectId ? UpdateMagicPlayerPos() != null : users.ContainsKey(id) || npcs.Has(id);

    /// <summary>FUN_141bd19d0: the object's kind for its effects.</summary>
    int LinkOwnerKind(int id) =>
        id == Tracker.SelfObjectId ? Ms2.Audio.SoundMusicEffectState.CasterMyPc
        : users.ContainsKey(id) ? Ms2.Audio.SoundMusicEffectState.CasterOtherPc : npcs.CasterKind(id);

    /// <summary>One frame of the link magics (CMagicModel::Update for m_n53C), then their beams by owner kind
    /// (<see cref="MagicRayEffects"/>). The objects (<see cref="FillMagicObjects"/>) are this frame's.</summary>
    void TickLinkMagics(FieldSight sight)
    {
        if (linkMagics.Any)
            linkMagics.Tick(linkOwner ??= LinkOwner, linkCaster ??= LinkCaster, sight, null);
        foreach (var ((kind, danger), rays) in linkRayEffects)
        {
            linkMagics.Segments(rays.Now, kind, danger);
            if (rays.Now.Count != 0 || rays.Count != 0) rays.Sync(RegionFx, this);
        }
    }

    /// <summary>The link's owner now: FindObjectById, IsDead and vf36_GetNodePosition (client space).</summary>
    LinkMagics.Owner LinkOwner(int id, string node)
    {
        if (id == Tracker.SelfObjectId)
        {
            if (magicPlayerPos is not System.Numerics.Vector3 pos) return default;
            return new(true, LiveSession.Instance?.Me.Dead ?? false, OwnLinkNode(node) ?? pos, false, true);
        }
        if (users.TryGetValue(id, out var r))
            return new(true, r.Pc.States.Dead, RemoteNodePosition(id, node), OptimalHidden(id), false);   // FUN_14161ce60
        if (npcs.NodePosition(id, node) is { } at)
            return new(true, npcs.IsDead(id), at, false, false);
        return default;
    }

    /// <summary>The local player's node by the PC dummies of its gender (HudScene's own magics take the same).</summary>
    System.Numerics.Vector3? OwnLinkNode(string node)
    {
        if (string.IsNullOrEmpty(node) || magicPlayer == null) return null;
        if (linkOwnDummiesGender != magicPlayer.Gender)
        {
            linkOwnDummies = Ms2.Formats.World.EffectDummyTable.Load(packs).Pc(magicPlayer.Gender);
            linkOwnDummiesGender = magicPlayer.Gender;
        }
        if (World.DummyAnchor.Point(linkOwnDummies, node, magicPlayer.Visual?.GetNodeOrNull<Node3D>(LinkModelPath), magicPlayer.RootName) is not { } at)
            return null;
        return new System.Numerics.Vector3(at.X, -at.Z, at.Y);
    }
    static readonly NodePath LinkModelPath = "Model";

    /// <summary>The caster's end point among the objects now (<see cref="LinkMagics.EndPoint"/>); false when it is not there.
    /// FUN_141bd1200 finds any object: one the hit list leaves out (an npc without a box collision) ends at its root.</summary>
    bool LinkCaster(LinkMagics.Link link, System.Numerics.Vector3 start, out System.Numerics.Vector3 at)
    {
        foreach (ref readonly var o in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(magicObjects))
            if (o.Id == link.Caster)
            {
                at = LinkMagics.EndPoint(o, link, start);
                return true;
            }
        if (users.ContainsKey(link.Caster)) { at = RemoteNodePosition(link.Caster, ""); return true; }
        if (npcs.NodePosition(link.Caster, "") is { } np) { at = np; return true; }
        at = default;
        return false;
    }
}
