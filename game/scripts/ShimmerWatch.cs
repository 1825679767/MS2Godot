using Godot;

namespace Ms2Godot;

/// <summary>
/// A shimmer draw's visibility notifier (<see cref="ShimmerPass.Watch"/>) and the points fastshimmer mode 1 tests of it.
/// MS2ShimmerSortProcessor::PreRenderProcessList (unit_14150c5e0.cpp:100-128) tests each shimmer object of the visible
/// array against the near box around the local player: a mesh by its world translate, a particle system by its world bound
/// centre (:108-110). Here a mesh is tested at its own origin (what ms2_shimmer_far reads, MODEL_MATRIX), a field group of
/// instances at each instance's origin (<see cref="Points"/>, taken in world space when it comes on screen: field groups do
/// not move), and a particle system at the centre its effect gives it each step (<see cref="Centre"/>).
/// The notifier sits at its draw's origin (a child with no transform of its own), so it reads its own world transform and
/// holds no wrapper of the draw: an effect drops its nodes' wrappers before the engine takes them out of the tree
/// (EffectInstance.Released at predelete, FreeClone ahead of the clone's QueueFree), and a watcher still listed as on
/// screen then tested the draw through a disposed wrapper.
/// </summary>
public partial class ShimmerWatch : VisibleOnScreenNotifier3D
{
    /// <summary>A field group's instance origins in its draw's (the parent's) space, or null for one draw at its origin.</summary>
    public Vector3[] Points;
    /// <summary>A particle system's world bound centre, set by its effect while mode 1 is on (<see cref="HasCentre"/>).</summary>
    public Vector3 Centre;
    public bool HasCentre;
    Vector3[] world;

    /// <summary>On screen: a field group's instance origins in world space.</summary>
    internal void Place()
    {
        if (Points == null) return;
        world ??= new Vector3[Points.Length];
        var t = GlobalTransform;
        for (int i = 0; i < Points.Length; i++) world[i] = t * Points[i];
    }

    /// <summary>Whether a tested point lies in mode 1's near box (<see cref="ShimmerPass.InNearBox"/>).</summary>
    internal bool Near()
    {
        if (HasCentre) return ShimmerPass.InNearBox(Centre);
        if (world == null) return ShimmerPass.InNearBox(GlobalPosition);
        foreach (var p in world)
            if (ShimmerPass.InNearBox(p)) return true;
        return false;
    }
}
