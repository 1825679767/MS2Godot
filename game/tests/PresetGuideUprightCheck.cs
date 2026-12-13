using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Look;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/preset_guide_upright.tscn) that a held furnishing stands as it does when placed. The guide model of a
/// mesh-preset item (CKfmCubeGuide::LoadAsset's MS2MeshNoPhysX, cubecraft_3.cpp:328-339, <see cref="FieldCubes.PresetGuideModel"/>)
/// hangs on the construction guide's lift node (godot space, ConstructionGuideActors.SetItem at half scale) and on the
/// body's Extra_Point01 (file space, <see cref="CarriedModel.OnPoint"/>). On the house map (62000000_UGC) the bed 50200286,
/// the bench 50200001 and the tree 50200005 must keep the model's own up: on the lift node its height (godot y) is half the
/// model's file z extent, on the body point its z extent is (the bench, 21.6 high and 33.5 deep at half scale, shows a
/// tip about x plainest; the bed's box is near a cube, so its sizes differ by one unit). The install-asset
/// bed 50200399 (CNifCubeGuide, <see cref="CarriedModel.BuildInstall(Ms2.Ui.Items.ItemData, int, ModelBuilder, PackSet, string, string)"/>)
/// is the control: it lies flat on both. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check
/// holds, else 1.
/// </summary>
public partial class PresetGuideUprightCheck : Node3D
{
    const string MapName = "62000000_UGC";
    static readonly int[] Presets = { 50200286, 50200001, 50200005 };
    const int AssetBed = 50200399;
    const float Tol = 0.5f;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        var fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        var cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf);
        AddChild(cubes);
        float s = Ms2.Ui.CubeCraftState.ConstructionGuide.ItemScale;
        foreach (int item in Presets)
        {
            var d = Net.LiveSession.ItemDataOf(item);
            var flat = d != null ? flats.Get(d.InstallPreset) : null;
            Expect(flat != null && !flat.Mixins.Contains("Actor"), $"{item} is a mesh preset");
            if (flat == null) continue;
            var me = fb.PlacedModel(new FieldEntity { Raw = new XEntity { Id = "check", ModelName = d.InstallPreset }, Flat = flat }, d.InstallAsset);
            var model = cubes.PresetGuideModel(item);
            Expect(me != null && model != null, $"{item} has a guide model");
            if (me == null || model == null) { model?.Free(); continue; }
            var file = me.Bounds.Size;   // model space, z up
            var lift = Hang(model, s, null, out var onLift);
            Expect(Near(onLift.Size, new Vector3(file.X, file.Z, file.Y) * s),
                $"{item} on the lift node: size {onLift.Size}, the placed model's {new Vector3(file.X, file.Z, file.Y) * s} (file z = godot y)");
            var point = Hang(model, 0, CarriedModel.OnPoint, out var onPoint);
            Expect(Near(onPoint.Size, file * s), $"{item} on Extra_Point01: size {onPoint.Size}, the model's {file * s} (z up)");
            lift.Free();
            point.Free();
        }
        // the control: an install asset's guide (ModelBuilder.Build, godot space) lies flat on both
        var ad = Net.LiveSession.ItemDataOf(AssetBed);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var asset = CarriedModel.BuildInstall(ad, AssetBed, builder, packs, "check", "upright check");
        Expect(asset != null, $"{AssetBed} has an install-asset guide model");
        if (asset != null)
        {
            var lift = Hang(asset, s, null, out var onLift);
            Expect(onLift.Size.Y < Mathf.Max(onLift.Size.X, onLift.Size.Z), $"{AssetBed} lies flat on the lift node ({onLift.Size})");
            var point = Hang(asset, 0, CarriedModel.OnPoint, out var onPoint);
            Expect(onPoint.Size.Z < Mathf.Max(onPoint.Size.X, onPoint.Size.Y), $"{AssetBed} lies flat on Extra_Point01 ({onPoint.Size})");
            lift.Free();
            point.Free();
        }
        GD.Print($"preset guide upright: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>Hangs <paramref name="model"/> on a new holder as its holder does (the lift node's Scale, or the body point's
    /// whole transform) and measures its meshes' box in the holder's space. The model moves to the holder.</summary>
    static Node3D Hang(Node3D model, float scale, Transform3D? xf, out Aabb box)
    {
        model.GetParent()?.RemoveChild(model);
        var holder = new Node3D();
        if (xf is { } t) model.Transform = t;
        else model.Scale = new Vector3(scale, scale, scale);
        holder.AddChild(model);
        box = default;
        bool any = false;
        Collect(holder, holder, ref box, ref any);
        return holder;
    }

    static void Collect(Node3D holder, Node n, ref Aabb box, ref bool any)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is MultiMeshInstance3D m && m.Layers == 1 && m.Multimesh?.Mesh != null)
            {
                // a placed cube's part: one copy, whose box the headless renderer does not keep (the mesh's box at its row)
                var b = Relative(holder, m) * (InstanceRows.Transform(m.Multimesh, 0) * m.Multimesh.Mesh.GetAabb());
                box = any ? box.Merge(b) : b;
                any = true;
            }
            else if (c is VisualInstance3D v && v.Layers == 1)
            {
                var b = Relative(holder, v) * v.GetAabb();
                box = any ? box.Merge(b) : b;
                any = true;
            }
            Collect(holder, c, ref box, ref any);
        }
    }

    static Transform3D Relative(Node3D holder, Node3D n)
    {
        var t = Transform3D.Identity;
        for (Node3D p = n; p != null && p != holder; p = p.GetParent() as Node3D) t = p.Transform * t;
        return t;
    }

    static bool Near(Vector3 a, Vector3 b) => Mathf.Abs(a.X - b.X) <= Tol && Mathf.Abs(a.Y - b.Y) <= Tol && Mathf.Abs(a.Z - b.Z) <= Tol;

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add(what);
        else GD.Print($"preset guide upright:   ok {what}");
    }
}
