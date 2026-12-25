using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The build guide lines of a field (<see cref="PlotBuildGuides"/>): FUN_1410cc160's one instancing of Eff_Build_GuideLine_01
/// (HardwareInstancingService::FUN_1413d49f0, cubemapinformationservice_3.cpp:5626-5631), drawn as one MultiMesh per model
/// mesh with a copy per frame. The model has no controllers, so the copies are static. They go with the field, under its
/// World (MS2 axes, as the frames' points are). A copy's transform is the mesh's whole placement: the instancing draws the
/// mesh's own vertices by it (NiInstancingUtilities::ComputeWorldBound: model bound times the instance transform), so the
/// model's node offsets (the frame's 76 up) are not added and each frame stands centred on its point.
/// </summary>
public sealed partial class PlotBuildGuideDraws : Node
{
    readonly FieldBuilder fb;
    readonly Node3D parent;   // the frames' draw parent, under the field's World (MS2 axes)
    public readonly PlotBuildGuides Guides = new();
    FieldBuilder.ModelEntry model;
    readonly Dictionary<ModelMesh, (ArrayMesh Mesh, Material Glow)> meshes = new();
    bool resolved, warned;

    public PlotBuildGuideDraws(FieldBuilder fb)
    {
        this.fb = fb;
        Name = "PlotBuildGuides";
        parent = new Node3D { Name = "BuildGuides" };
        fb.World.AddChild(parent);
        Guides.Draw = Draw;
        Guides.Remove = h => { if (h is Node n && IsInstanceValid(n)) n.QueueFree(); };
    }

    object Draw(IReadOnlyList<PlotBuildGuides.Guide> guides)
    {
        if (!resolved)
        {
            resolved = true;
            model = fb.ScenegraphModel(PlotBuildGuides.Asset);
        }
        if (model == null)
        {
            if (!warned) GD.PushWarning($"build guides: {PlotBuildGuides.Asset} not found");
            warned = true;
            return null;
        }
        // the client makes the instancing also with no frame; nothing draws then
        if (guides.Count == 0) return null;
        var holder = new Node3D { Name = "Set" };
        var xfs = new Transform3D[guides.Count];
        for (int i = 0; i < guides.Count; i++) xfs[i] = Of(guides[i]);
        foreach (var (mesh, _) in model.Meshes)
        {
            if (!meshes.TryGetValue(mesh, out var built)) meshes[mesh] = built = (fb.BuildFieldMesh(mesh, false), fb.GlowOf(mesh));
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = xfs.Length };
            for (int i = 0; i < xfs.Length; i++)
            {
                InstanceRows.SetTransform(mm, i, xfs[i]);
                InstanceRows.SetColor(mm, i, new Color(0, 0, 0, 0));   // no MaterialColor: the NIF material's own colours
            }
            holder.AddChild(new MultiMeshInstance3D { Multimesh = mm, Layers = 1u | Field.KeyLit(mesh), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            if (built.Glow != null)
                holder.AddChild(new MultiMeshInstance3D { Multimesh = mm, Layers = GlowPass.Bit, MaterialOverride = built.Glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        parent.AddChild(holder);
        return holder;
    }

    // the frame's NiTransform: FromEulerAnglesXYZ of the negated degrees (an entity Rotation's form, XBlock.Transform), scale 1
    static Transform3D Of(PlotBuildGuides.Guide g)
    {
        const double d2r = Math.PI / 180;
        var q = Quat.FromAxis(0, g.RotX * d2r) * Quat.FromAxis(2, g.RotZ * d2r);
        return ModelBuilder.ToGodot(new Xform(new Vec3(g.Position.X, g.Position.Y, g.Position.Z), q.ToMatrix(), 1));
    }
}
