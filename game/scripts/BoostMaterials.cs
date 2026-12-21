using System.Collections.Generic;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot;

/// <summary>
/// What a colour boost writes to. SetColorScale (@0x141b6fae0, util.cpp:717) walks the actor's scene each time UpdateBoosts
/// writes (colorboostdata.cpp:110) and puts the value on every render object it finds then, so the client always writes what
/// is drawn. Here the value is a parameter of the drawn material, and a boost keeps a list of materials (gathered with
/// <see cref="NpcLayer.GatherBoostMaterials"/>) so a frame does not walk the actor. A writer that puts another character
/// material on an actor's mesh, or frees one it put there, calls <see cref="Swapped"/>: a list gathered before that re-gathers
/// before its next write (<see cref="Refresh"/>), so it never writes to a freed material, and the material now drawn shows
/// the boost.
/// </summary>
public static class BoostMaterials
{
    /// <summary>Counts the swaps <see cref="Swapped"/> reported; a list gathered at another count re-gathers.</summary>
    public static int Swaps { get; private set; }

    /// <summary>Counts the gathers <see cref="Refresh"/> did (a test reads how often a boost gathered).</summary>
    public static int Refreshes { get; private set; }

    /// <summary>A material on an actor's mesh was replaced or freed by its owner (a texture override's start or end, a
    /// sequence UV copy, a fade's copy, a baked body's copies).</summary>
    public static void Swapped() => Swaps++;

    /// <summary>Gathers again into <paramref name="list"/> the materials drawn now under <paramref name="body"/> and
    /// <paramref name="ridee"/> (either may be null or freed). A material that left the list and is still alive (one under a
    /// texture override, which comes back at its end) gets 1: what it showed of the boost is no longer written.
    /// <paramref name="left"/> is the caller's scratch list (left empty).</summary>
    internal static void Refresh(List<ShaderMaterial> list, List<ShaderMaterial> left, Node body, Node ridee)
    {
        Refreshes++;
        left.Clear();
        left.AddRange(list);
        list.Clear();
        if (body != null && GodotObject.IsInstanceValid(body)) NpcLayer.GatherBoostMaterials(body, list);
        if (ridee != null && GodotObject.IsInstanceValid(ridee)) NpcLayer.GatherBoostMaterials(ridee, list);
        for (int k = 0; k < left.Count; k++)
        {
            var m = left[k];
            if (!list.Contains(m) && GodotObject.IsInstanceValid(m)) m.SetShaderParameter(ShaderParam.ColorBoost, 1f);
        }
        left.Clear();
    }
}
