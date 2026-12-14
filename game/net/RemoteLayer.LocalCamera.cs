using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// LocalCamera NPC target helpers on <see cref="RemoteLayer"/>:
/// object pose lookup (WorldService::FUN_141bd1200, camera.cpp:1167) and fading other PCs/NPCs except the target
/// (WorldService::FUN_141bd9e60 @0x141bd9e60 and FUN_141bda050 @0x141bda050, worldservice_1.cpp:8639-8698).
/// </summary>
public partial class RemoteLayer
{
    /// <summary>Binds LocalCamera NPC pose lookup and entity fade onto <paramref name="field"/>.</summary>
    public void BindLocalCamera(Field field)
    {
        if (field == null) return;
        field.ObjectPose = ClientPoseOf;
        field.ObjectModel = ModelOf;
        field.FadeOthersForLocalCamera = FadeOthersForLocalCamera;
    }

    /// <summary>WorldService::FUN_141bd1200: client position (z up) and facing Z rotation (degrees) of an NPC or remote PC.</summary>
    public (System.Numerics.Vector3 Position, float RotZ)? ClientPoseOf(int objectId)
    {
        if (npcs.ClientPose(objectId) is { } npcPose) return npcPose;
        if (users.TryGetValue(objectId, out var u) && u.Pc?.Body is { } body && GodotObject.IsInstanceValid(body))
        {
            var g = body.GlobalPosition;
            float rotZ = u.Visual != null && GodotObject.IsInstanceValid(u.Visual) ? Mathf.PosMod(Mathf.RadToDeg(u.Visual.Rotation.Y), 360f) : 0f;
            return (new System.Numerics.Vector3(g.X, -g.Z, g.Y), rotZ);
        }
        return null;
    }

    /// <summary>FUN_141b6efc0 of WorldService::FUN_141bd1200's object: the npc's or remote PC's drawn model, null without one (a placeholder npc, drawn when its model failed to load, has none).</summary>
    public Node3D ModelOf(int objectId)
    {
        if (npcs.ModelOf(objectId) is { Placeholder: false, Body: { } npc } && GodotObject.IsInstanceValid(npc)) return npc;
        return users.TryGetValue(objectId, out var u) && u.Pc?.Visual is { } v && GodotObject.IsInstanceValid(v) ? v : null;
    }

    /// <summary>
    /// WorldService::FUN_141bd9e60 (enter: fade other PCs and NPCs except skipId to alpha 0 over duration) and
    /// FUN_141bda050 (leave: restore alpha 1 for all PCs and NPCs except skipId).
    /// </summary>
    public void FadeOthersForLocalCamera(bool enter, float duration, int skipId)
    {
        float targetAlpha = enter ? 0f : 1f;
        foreach (var (id, u) in users)
        {
            if (id == skipId || u.Visual == null || !GodotObject.IsInstanceValid(u.Visual)) continue;
            NodeFade.Set(u.Visual, targetAlpha, true);
        }
        npcs.FadeAllExcept(skipId, targetAlpha);
    }
}
