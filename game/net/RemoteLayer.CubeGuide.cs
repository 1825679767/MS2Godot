using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// Other players' construction guides: CSceneStateGame::OnGuideObject type 0 for an owner that is not the local pc
/// (scenestategame.cpp:12259-12351). The client makes a CConstructionGuideObject for any owner pc it finds
/// (FUN_1410a1ee0, cubecraft_1.cpp:536-545, then vfunc_127: PC::SetGuide(guide, 0)), so the guide is the owner's guide 0,
/// <see cref="CubeCraftState.Guide"/> of that player's craft state; it goes with the player (leave, replace, the field's
/// layer). Its CNifCubeGuide is the local pc's only (Unk_PCCubeCraft::CreateGuide returns for an owner that is not the
/// local pc, cubecraft_2.cpp:421-428), so another builder shows no guide cube. The guide object's own model
/// (<see cref="CubeCraftState.ConstructionGuide.ModelKfm"/>) and the held item's model on its lift node are drawn for every
/// owner (World.ConstructionGuideActors, <see cref="EachConstructionGuide"/>).
/// </summary>
public sealed partial class RemoteLayer
{
    Remote ByCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return r;
        return null;
    }

    /// <summary>Mode 0, type 0 (:12268-12274): the owner pc found by its character id (FUN_141bd1530) or the packet is
    /// dropped; the guide starts at the owner's point + 50 in z with the packet's direction.</summary>
    public bool OnConstructionGuideCreate(long ownerUid, int guideId, System.Numerics.Vector3 direction, int itemId)
    {
        TakeHeldByCharacter(ownerUid);
        var r = ByCharacter(ownerUid);
        if (r == null || PositionOf(r.ObjectId) is not { } at) return false;
        r.Cube.GuideMoveWorld ??= input => r.Pc?.States.MoveDirection(input) ?? default;
        r.Cube.GuideWorldBox ??= guideBox ??= GuideBoxNow;
        r.Cube.CreateGuide(guideId, ownerUid, at, direction, itemId).Received.Clock = GuideClock;
        return true;
    }

    /// <summary>The clock other players' guides play their records by, their bodies' own (<see cref="GuidePlayout"/>); null
    /// with the playout off: as the client.</summary>
    public PlayoutClock GuideClock => LiveSession.NoPlayout ? null : pcPlayout;

    /// <summary>The camera euler (degrees) of the player with that character id, as its last record gave it; zero for none.</summary>
    public System.Numerics.Vector3 CameraEulerOf(long characterId) => ByCharacter(characterId)?.Pc?.States.CameraEuler ?? default;

    System.Func<(System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)?> guideBox;
    (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)? GuideBoxNow()
    {
        var (min, max) = WorldBoxNow();
        return (new(min.X, min.Y, min.Z), new(max.X, max.Y, max.Z));
    }

    /// <summary>Mode 1 (:12312-12337): the owner found (or dropped), then its guide with that id goes (vfunc_128). Another
    /// player's guide ends no craft of the local pc.</summary>
    public bool OnConstructionGuideRemove(long ownerUid, int guideId)
    {
        TakeHeldByCharacter(ownerUid);
        return ByCharacter(ownerUid) is { } r && r.Cube.RemoveGuide(guideId, false, false) != CubeCraftState.GuideRemoval.None;
    }

    /// <summary>Mode 2 (:12341-12350): the guide found by its object id (FindObjectById), whoever owns it, takes the
    /// records (vfunc_129).</summary>
    public bool OnConstructionGuideSync(int guideId, System.Collections.Generic.IReadOnlyList<StateSync> records)
    {
        foreach (var r in users.Values)
            if (r.Cube.Guide is { } g && g.Id == guideId) return r.Cube.ApplyGuideSync(guideId, records);
        return false;
    }

    /// <summary>
    /// Each other player's craft state that has a construction guide, after CConstructionGuideObject::vfunc_53's FUN_1410a2440
    /// (cubecraft_1.cpp:899-913: run for any owner, the head step being the local owner's only): the guide's item copy and
    /// model flag follow the owner's craft (<see cref="CubeCraftState.UpdateGuideItem"/>), then <paramref name="visit"/> gets
    /// the craft state and the owner's object id. Before that the guide's own update (CGuideObject::vfunc_53) plays its records for
    /// <paramref name="seconds"/> (<see cref="CubeCraftState.ReplayGuide"/>). Once a frame; nothing is made per call.
    /// </summary>
    public void EachConstructionGuide(System.Action<CubeCraftState, int> visit, float seconds)
    {
        itemExistsOrTrue ??= id => ItemExists?.Invoke(id) ?? true;
        foreach (var r in users.Values)
        {
            if (r.Cube.Guide == null) continue;
            r.Cube.ReplayGuide(seconds);
            r.Cube.UpdateGuideItem(itemExistsOrTrue);
            visit(r.Cube, r.ObjectId);
        }
    }

    System.Func<int, bool> itemExistsOrTrue;

    /// <summary>The guide of the player with that character id (PC::GetGuide(0)); null when none.</summary>
    public CubeCraftState.ConstructionGuide ConstructionGuideOf(long characterId) => ByCharacter(characterId)?.Cube.Guide;
}
