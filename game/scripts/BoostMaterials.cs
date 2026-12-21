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
    /// <summary>Counts the swaps that belong to no one actor (<see cref="Swapped()"/>); every boost gathers again after one.</summary>
    public static int Swaps { get; private set; }

    /// <summary>Counts the gathers <see cref="Refresh"/> did (a test reads how often a boost gathered).</summary>
    public static int Refreshes { get; private set; }

    /// <summary>A boost's view of its actors: the swaps reported under the roots it watches
    /// (<see cref="Swapped(Node)"/>) and the unattributed ones, as one number that changes when the boost must gather again.</summary>
    public sealed class Watch
    {
        internal int Own;
        /// <summary>Changes when a material of a watched actor, or of no known actor, was swapped. An int compare, no allocation.</summary>
        public int Stamp => Own + Swaps;
    }

    // actor root id -> the watches on it. Built at a boost's start and cleared at its end; a swap walks up from its node to a root.
    static readonly Dictionary<ulong, List<Watch>> roots = new();
    static int pruneAt = 64;

    /// <summary>Makes swaps under <paramref name="root"/> count for <paramref name="watch"/> (a boost's actor, or its ridee).</summary>
    public static void Add(Watch watch, Node root)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;
        if (roots.Count >= pruneAt)
        {
            var dead = new List<ulong>();
            foreach (var id in roots.Keys) if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
            foreach (var id in dead) roots.Remove(id);
            pruneAt = System.Math.Max(64, roots.Count * 2);
        }
        ulong key = root.GetInstanceId();
        if (!roots.TryGetValue(key, out var list)) roots[key] = list = new List<Watch>(1);
        if (!list.Contains(watch)) list.Add(watch);
    }

    /// <summary>Ends <paramref name="watch"/>'s watch on <paramref name="root"/>.</summary>
    public static void Remove(Watch watch, Node root)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;
        ulong key = root.GetInstanceId();
        if (!roots.TryGetValue(key, out var list)) return;
        list.Remove(watch);
        if (list.Count == 0) roots.Remove(key);
    }

    /// <summary>A material on some actor's mesh was replaced or freed by its owner, with no node to say which actor
    /// (every boost gathers again).</summary>
    public static void Swapped() => Swaps++;

    /// <summary>A material on <paramref name="on"/> (a mesh, or an actor's root) was replaced, freed, or put on by its owner, or a
    /// mesh was added there: only the boosts watching the actor above it gather again (a texture override, a fade, a face frame
    /// or an equip change on another character leaves a boost alone). A node outside the tree with no watched root above it
    /// is not known to belong to any actor yet: every boost gathers again then.</summary>
    public static void Swapped(Node on)
    {
        if (on == null || !GodotObject.IsInstanceValid(on)) return;
        if (roots.Count > 0)
            for (var n = on; n != null; n = n.GetParent())
                if (roots.TryGetValue(n.GetInstanceId(), out var list))
                {
                    foreach (var w in list) w.Own++;
                    return;
                }
        if (!on.IsInsideTree()) Swaps++;
    }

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
