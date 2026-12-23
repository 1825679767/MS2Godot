using Godot;

namespace Ms2Godot.Net;

public sealed partial class NpcLayer
{
    /// <summary>A live npc's client-space position (z up) and facing Z rotation in degrees (WorldService::FUN_141bd1200).</summary>
    public (System.Numerics.Vector3 Position, float RotZ)? ClientPose(int id)
    {
        if (!inst.TryGetValue(id, out var i) || i.Root == null || !GodotObject.IsInstanceValid(i.Root)) return null;
        var g = i.Root.GlobalPosition;
        return (new System.Numerics.Vector3(g.X, -g.Z, g.Y), Mathf.PosMod(i.Yaw, 360f));
    }

    /// <summary>WorldService::FUN_141bd9e60 / FUN_141bda050: fades every live NPC except <paramref name="skipId"/>.</summary>
    public void FadeAllExcept(int skipId, float alpha)
    {
        foreach (var (id, i) in inst)
        {
            if (id == skipId || i.Visual == null || !GodotObject.IsInstanceValid(i.Visual)) continue;
            if (i.FadeMeshes.Count == 0) NodeFade.Collect(i.Visual, i.FadeMeshes);
            NodeFade.Set(i.FadeMeshes, alpha);
        }
    }
}
