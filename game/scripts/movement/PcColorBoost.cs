using System.Collections.Generic;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot;

/// <summary>
/// A PC's colour flash on a hit: PCBase::AddColorBoost (@0x141673f70, pcbase.cpp:2947-2955) adds a CColorBoostData to the PC's
/// m_colorBoost and to its ridee's, and PCBase::vfunc_53 (pcbase.cpp:3733) runs UpdateBoosts each frame, which writes the summed
/// scale to the "ColorBoost" float of every render object under the actor (SetColorScale, util.cpp:717), the character shader's
/// color_boost. The materials are gathered when a boost is added (the worn items change between hits) and let go when it ends;
/// a material swapped or freed by its owner meanwhile, or a mesh put on (<see cref="BoostMaterials.Swapped(Node)"/>, only under this boost's actors) makes them gathered again before
/// the next write.
/// </summary>
public sealed class PcColorBoost
{
    readonly ColorBoost boost = new();
    readonly List<ShaderMaterial> materials = new(), left = new();
    Node3D body, ridee;
    readonly BoostMaterials.Watch watch = new();
    int swaps;

    /// <summary>The scale last written to the body (1 with no boost running).</summary>
    public float Scale => boost.Scale;

    /// <summary>The character-shader materials the scale is written to; empty with no boost running.</summary>
    public IReadOnlyList<ShaderMaterial> Materials => materials;

    /// <summary>The hit's flash (<see cref="PcHitFeedback"/>) at the game time <paramref name="now"/> on the body and its
    /// ridee's (either may be null). <paramref name="strength"/> scales it (<see cref="PcHitFeedback.DotFlashStrength"/>).</summary>
    public void Hit(double now, Node3D body, Node3D ridee, float strength = 1f) =>
        Add(now, PcHitFeedback.BoostScale * strength, PcHitFeedback.BoostDuration, PcHitFeedback.BoostAccumRatio, body, ridee);

    /// <summary>PCBase::AddColorBoost(scale, duration, accumRatio) at the game time <paramref name="now"/>: every boost of the PC
    /// (a hit's, an exp orb's arrival, getexp.cpp:377) goes to the one m_colorBoost, so they sum instead of overwriting each
    /// other's write.</summary>
    public void Add(double now, float scale, float duration, float accumRatio, Node3D body, Node3D ridee)
    {
        boost.Add((float)now, scale, duration, accumRatio);
        Unwatch();
        this.body = body;
        this.ridee = ridee;
        BoostMaterials.Add(watch, body);
        BoostMaterials.Add(watch, ridee);
        swaps = watch.Stamp;
        BoostMaterials.Refresh(materials, left, body, ridee);
    }

    /// <summary>UpdateBoosts: writes the scale when it changed; the last write (back to 1) lets the materials go. After a swap
    /// (<see cref="BoostMaterials.Watch.Stamp"/>) the materials are gathered again and the scale is written to the ones drawn now.</summary>
    public void Tick(double now)
    {
        if (boost.Count == 0 && materials.Count == 0) return;
        bool changed = boost.Update((float)now);
        if (swaps != watch.Stamp)
        {
            swaps = watch.Stamp;
            BoostMaterials.Refresh(materials, left, body, ridee);
            changed = true;
        }
        if (!changed) return;
        foreach (var m in materials) m.SetShaderParameter(ShaderParam.ColorBoost, boost.Scale);
        if (boost.Count == 0) { materials.Clear(); Unwatch(); body = ridee = null; }
    }

    void Unwatch()
    {
        BoostMaterials.Remove(watch, body);
        BoostMaterials.Remove(watch, ridee);
    }
}
