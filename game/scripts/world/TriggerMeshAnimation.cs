using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.World;

/// <summary>
/// The drawn copies of the field's trigger meshes whose own animations a mesh record stopped. TriggerObjectMesh::vfunc_2
/// puts every controller under the entity to time 0, updates them once and starts (flag 1) or stops (0) them at each record
/// (triggeractioncli.cpp:643-686, nifanimationcontroller.cpp:175-190), so every stopped mesh of a model stands in the same
/// pose: the one of time 0. The stopped copies of a batch therefore draw in one more MultiMesh with the batch's materials
/// held there (<see cref="ModelBuilder.SetStopped"/>), made when the first of them stops; a copy moves between the two at a
/// record and nothing runs in between. A field where no mesh stops has no such draw. A static entity is not one of these:
/// the client updates it only at a record, and FieldBuilder holds its controllers already.
/// STILL-OPEN: a running mesh starts from time 0 at each record in the client; here it is on the field's clock, so a looping
/// one differs in phase, and a clamped one (the light walls) stands at its end at once instead of playing to it. Shadow
/// and haze copies are not held: no dynamic trigger mesh of the data shows its animation there (TriggerMeshAnimationCensusTests).
/// </summary>
public sealed class TriggerMeshAnimation
{
    readonly IReadOnlyDictionary<MultiMesh, List<(MultiMeshInstance3D Node, ModelMesh Mesh)>> batches;
    readonly List<AlphaSort.Entry> sorted;
    readonly Func<ModelMesh, ArrayMesh> build;
    readonly Dictionary<MultiMesh, MultiMesh> stopped = new(), running = new();
    // one stopped mesh and material per drawn one: an opaque mesh's groups share theirs (FieldBuilder.AddDrawCells)
    readonly Dictionary<Mesh, ArrayMesh> heldMeshes = new();
    readonly Dictionary<ShaderMaterial, ShaderMaterial> heldMaterials = new();

    /// <summary>The field's camera fade, which holds the same copies.</summary>
    public FieldFade CameraFade;

    /// <summary>The batches with stopped copies so far (for checks).</summary>
    public int StoppedBatches => stopped.Count;

    /// <param name="batches">the draws of each batch that holds a dynamic trigger mesh with controllers (FieldBuilder.AnimatedTriggerDraws)</param>
    /// <param name="sorted">the field's alpha sorted draws (FieldBuilder.AlphaEntries, as AlphaSort holds them)</param>
    /// <param name="build">a model mesh's field mesh (ModelBuilder.BuildMesh with the instance colour)</param>
    public TriggerMeshAnimation(IReadOnlyDictionary<MultiMesh, List<(MultiMeshInstance3D Node, ModelMesh Mesh)>> batches, List<AlphaSort.Entry> sorted,
                                Func<ModelMesh, ArrayMesh> build)
    {
        this.batches = batches;
        this.sorted = sorted;
        this.build = build;
    }

    /// <summary>Moves the target's copies to the stopped or the running draws of their batches; <paramref name="drawn"/>: they
    /// are drawn there now (a hidden or fading one keeps its zero basis until the switch puts it back).</summary>
    public void Move(TriggerFade.Target t, bool stop, bool drawn)
    {
        if (t.InStopped == stop) return;
        t.InStopped = stop;
        for (int k = 0; k < t.All.Count; k++)
        {
            var (mm, index, xf) = t.All[k];
            MultiMesh to;
            if (stop) { if ((to = StoppedOf(mm)) == null) continue; }
            else if (!running.TryGetValue(mm, out to)) continue;
            TriggerFade.Place(mm, index, xf, false);
            TriggerFade.Place(to, index, xf, drawn);
            t.All[k] = (to, index, xf);
            foreach (var d in t.Draws) if (d.Mm == mm && d.Index == index) d.Mm = to;
            CameraFade?.Redraw(mm, index, to);
        }
    }

    MultiMesh StoppedOf(MultiMesh mm)
    {
        if (stopped.TryGetValue(mm, out var to)) return to;
        if (!batches.TryGetValue(mm, out var nodes)) return null;
        // the colour draw's own mesh with its materials held: what a fade copies them from, too
        var held = HeldMesh(mm.Mesh, nodes[0].Mesh);
        if (held == null) return null;
        to = new MultiMesh { TransformFormat = mm.TransformFormat, UseColors = mm.UseColors, Mesh = held, InstanceCount = mm.InstanceCount };
        for (int i = 0; i < mm.InstanceCount; i++)
        {
            InstanceRows.SetTransform(to, i, new Transform3D(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), InstanceRows.Transform(mm, i).Origin));
            if (mm.UseColors) InstanceRows.SetColor(to, i, InstanceRows.Color(mm, i));
        }
        foreach (var (node, mesh) in nodes)
        {
            if (!GodotObject.IsInstanceValid(node) || node.GetParent() is not { } parent) continue;
            var twin = new MultiMeshInstance3D
            {
                Name = node.Name + "_stopped", Multimesh = to, Transform = node.Transform, Layers = node.Layers, CastShadow = node.CastShadow,
                SortingOffset = node.SortingOffset, CustomAabb = node.CustomAabb, Visible = node.Visible,
                MaterialOverride = node.MaterialOverride is ShaderMaterial own ? HeldMaterial(own, mesh) : null,
            };
            foreach (var p in InstanceParams)
            {
                using var v = node.GetInstanceShaderParameter(p);
                if (v.VariantType != Variant.Type.Nil) twin.SetInstanceShaderParameter(p, v);
            }
            for (int i = 0, n = sorted?.Count ?? 0; i < n; i++)
            {
                var e = sorted[i];
                if (e.Node != node) continue;
                // the batch's sort point, whichever of its copies are here
                if (e.Composite && twin.CustomAabb.Size == Vector3.Zero) twin.CustomAabb = mm.GetAabb();
                sorted.Add(new AlphaSort.Entry { Node = twin, Center = e.Center, Radius = e.Radius, Composite = e.Composite, Extra = e.Extra, Bound = e.Bound });
                break;
            }
            parent.AddChild(twin);
        }
        stopped[mm] = to;
        running[to] = mm;
        return to;
    }

    static readonly StringName[] InstanceParams = ["ms2_receive", "ms2_light_off"];

    /// <summary>The mesh's geometry with a stopped copy of its material (one surface, as every field mesh).</summary>
    ArrayMesh HeldMesh(Mesh src, ModelMesh mesh)
    {
        if (src == null) return null;
        if (heldMeshes.TryGetValue(src, out var held)) return held;
        if (src.GetSurfaceCount() == 0 || src.SurfaceGetMaterial(0) is not ShaderMaterial material) return null;
        held = build(mesh);
        held.SurfaceSetMaterial(0, HeldMaterial(material, mesh));
        return heldMeshes[src] = held;
    }

    ShaderMaterial HeldMaterial(ShaderMaterial src, ModelMesh mesh) =>
        heldMaterials.TryGetValue(src, out var held) ? held : heldMaterials[src] = ModelBuilder.StoppedCopy(src, mesh);
}
