using System;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/placed_dolls.tscn) of a fitting doll cube before its spawn: the install's bare doll, or in plot mode 1 the
/// dressed doll of the item (CreateCube, cubemapinformationservice_3.cpp:2624-2656). MS2_CHECK_SHOT=file: a picture of the two.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PlacedDollsCheck : Node3D
{
    const int DollItem = 50400016;   // a fitting doll item on both data sets (GuideDollCheck)
    int fails;

    void Expect(bool ok, string what)
    {
        if (!ok) fails++;
        GD.Print($"placed dolls: {(ok ? "OK" : "FAIL")} {what}");
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails++; GD.PrintErr("placed dolls: " + ex); }
        GD.Print(fails == 0 ? "placed dolls: PASS" : $"placed dolls: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, "62000000_UGC");
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var cam = new Camera3D { Compositor = Ms2Bloom.GammaOut(), Far = 20000 };
        AddChild(cam);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        cells.ItemDataOf = Net.LiveSession.ItemDataOf;
        var dolls = new FittingDollStore { ResolveDollItem = id => FittingDollStore.ResolveFromTables(GameTables.Shared(packs, GameOptions.StringLanguage), id) };
        var cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf)
        {
            Dolls = dolls, DollModel = id => Net.FittingDollLayer.BuildGuideDoll(builder, id),
        };
        AddChild(cubes);
        await Dolls(cells, cubes, dolls, cam);
    }

    async Task Dolls(CubeCellMap cells, FieldCubes cubes, FittingDollStore dolls, Camera3D cam)
    {
        int bare = CubeCell.Key(-3, -3, 1), dressed = CubeCell.Key(-5, -3, 1), late = CubeCell.Key(-7, -3, 1);
        CubeItemInfo Item(long uid) => new() { ItemId = DollItem, Count = 1, InstanceId = uid };
        void Mode(int mode) => cells.SetHome(1, 25, 10, true, mode);
        Mode(0);
        cells.Place(bare, Item(1), _ => true, 0);
        Expect(cubes.NodeAt(bare) is { } b && Meshes(b).Size.Z > 100 && Math.Abs(b.Position.Z - 150) < 0.1f, $"before its spawn the bare doll stands in the cell, box {Box(cubes.NodeAt(bare))}");
        // its mesh is dyed as the file says: OverrideColor0 193,193,193 (fittingdoll_m_default01.nif)
        Expect(DyeOf(cubes.NodeAt(bare)) is { } dye && dye.DistanceTo(Vector3.One * (193 / 255f)) < 0.01f, $"in its material's own grey ({DyeOf(cubes.NodeAt(bare))})");
        Mode(1);
        cells.Place(dressed, Item(2), _ => true, 90);
        Expect(cubes.NodeAt(dressed) is { } p && Meshes(p).Size.Z > 100 && Math.Abs(p.Position.Z - 160) < 0.1f,
            $"in plot mode 1 the item's doll stands 10 above it, box {Box(cubes.NodeAt(dressed))}");
        Expect(cubes.NodeAt(dressed)?.Name.ToString().StartsWith("GuideDoll") == true, "with its default clothes");
        // 50400016's fittingdollSkinColor0 is 220,220,220
        Expect(SkinOf(cubes.NodeAt(dressed)) is { } skin && skin.IsEqualApprox(Vector3.One * (220 / 255f)), $"in the item's skin colour ({SkinOf(cubes.NodeAt(dressed))})");
        cam.Position = new Vector3(-600, 320, 1100);
        cam.LookAt(new Vector3(-600, 230, 450), Vector3.Up);
        await Frames(20);
        if (System.Environment.GetEnvironmentVariable("MS2_CHECK_SHOT") is { Length: > 0 } shot) GetViewport().GetTexture().GetImage().SavePng(shot);
        Mode(0);
        FittingDollMessage.Spawn Spawn(int id, int key)
        {
            var (x, y, z) = CubeCell.Unpack(key);
            return new(id, id, DollItem, new System.Numerics.Vector3(x * 150, y * 150, z * 150), default, false, Array.Empty<FittingDollMessage.DollItem>());
        }
        dolls.Apply(Spawn(1, bare));
        Expect(cubes.NodeAt(bare) == null && cubes.NodeAt(dressed) != null, "its spawn takes the place of the bare doll alone");
        dolls.Apply(Spawn(3, late));
        cells.Place(late, Item(3), _ => true, 0);
        Expect(cubes.NodeAt(late) == null, "a doll spawned before its cube is not drawn twice");
        cells.RemoveCube(dressed);
        await Frames(2);
        Expect(cubes.NodeAt(dressed) == null, "and it leaves with its cube");
    }

    // the dye colour of the first field mesh, null when it draws its control map undyed
    static Vector3? DyeOf(Node node)
    {
        if (node is MultiMeshInstance3D { Multimesh.Mesh: { } mesh } && mesh.SurfaceGetMaterial(0) is ShaderMaterial { Shader: { } sh } m)
            return sh.Code.Contains("#define DYE\n") && m.GetShaderParameter("ctrl_tex").Obj is Texture2D ? m.GetShaderParameter("color0").AsVector3() : null;
        foreach (var c in node?.GetChildren() ?? new())
            if (DyeOf(c) is { } found) return found;
        return null;
    }

    // the first skin material's colour
    static Vector3? SkinOf(Node node)
    {
        if (node == null) return null;
        if (node is MeshInstance3D { Mesh: { } mesh } mi && mi.GetActiveMaterial(0) is ShaderMaterial m)
        {
            if (mi.Visible && m.GetShaderParameter("skin").AsBool()) return m.GetShaderParameter("color0").AsVector3();
        }
        foreach (var c in node.GetChildren())
            if (SkinOf(c) is { } found) return found;
        return null;
    }

    // the meshes' box in the cubes' space (Z up)
    static Aabb Meshes(Node3D node)
    {
        Aabb box = default;
        bool any = false;
        void Walk(Node n)
        {
            if (n is GeometryInstance3D g and (MeshInstance3D or MultiMeshInstance3D))
            {
                var b = node.GetParent<Node3D>().GlobalTransform.AffineInverse() * g.GlobalTransform * g.GetAabb();
                box = any ? box.Merge(b) : b;
                any = true;
            }
            foreach (var c in n.GetChildren()) Walk(c);
        }
        Walk(node);
        return box;
    }

    static string Box(Node3D node) => node == null ? "none" : Meshes(node).ToString();
}
