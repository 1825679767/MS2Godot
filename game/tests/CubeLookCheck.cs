using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2.Formats.Pack;
using Ms2Godot.Look;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cube_look.tscn, game data) of a UGC cube look on real designable items (a &lt;ucc mesh&gt; and an
/// install model; the first few of the data): the construction guide's install model (CarriedModel.BuildInstall) has the
/// look's mesh instance (CubeLookDraw.TargetIn, CubeLooks.MeshOf), and the look on it (CubeLookDraw.Apply) gives each
/// surface a character_lit copy that draws the texture as its decal with no transform and no tint (FUN_1414232f0, decal
/// map 0, uv set 0); a placed cube's field mesh of the same model mesh (ModelBuilder.BuildMesh, field_lit, as FieldCubes
/// draws it) gets a field_lit copy that draws it as its decal. The materials the model was built with are left as they
/// were (the copies are overrides). Quits with 0 when all hold, else 1.
/// </summary>
public partial class CubeLookCheck : Node3D
{
    const int Items = 6;
    int waited;
    readonly List<string> fails = new();

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var items = new ItemDataTable(packs);
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(new Color(1f, 0f, 0f, 0.5f));
        var tex = ImageTexture.CreateFromImage(img);
        int done = 0;
        for (int id = 50000000; id < 51000000 && done < Items; id++)
        {
            if (items.Get(id) is not { HasCubeTextureMesh: true } d || string.IsNullOrEmpty(d.InstallAsset)) continue;
            var model = CarriedModel.BuildInstall(d, id, builder, packs, "CubeGuide2", "cube look", out var md);
            if (model == null) continue;
            done++;
            try { Check(id, d.UccMesh, model, md, builder, tex); }
            catch (Exception e) { fails.Add($"{id}: {e.GetType().Name} {e.Message}"); }
            model.Free();
            if (waited == 0)
            {
                // the carried model (FUN_1410a9630 :509-519) holds the look until its file is in: a second model of the same item
                var carried = CarriedModel.BuildInstall(d, id, builder, packs, "CubeGuide2", "cube look", out var cmd);
                AddChild(carried);
                try { await CheckWait(id, d, carried, cmd, tex); waited++; }
                catch (Exception e) { fails.Add($"{id} carried look: {e.GetType().Name} {e.Message}"); }
                carried.Free();
            }
        }
        Expect(done > 0, "no designable item with a model in the data");
        Expect(waited > 0, "no carried look wait checked");
        foreach (var f in fails) GD.PrintErr("cube look: FAIL " + f);
        GD.Print(fails.Count == 0 ? $"cube look: ok ({done} items)" : $"cube look: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>CarriedModel.WaitForLook on an item with an uploaded look: no look drawn while the cache has none, drawn on the
    /// frame it has it, and the wait node gone after that.</summary>
    async System.Threading.Tasks.Task CheckWait(int id, ItemData d, Node3D model, Ms2.Formats.Model.ModelData md, Texture2D tex)
    {
        var item = new Ms2.Net.Packets.CubeItemInfo { ItemId = id, Look = new Ms2.Net.Packets.UgcLook { Uid = 7, Url = "ugc/item/1/2/look.png" } };
        Texture2D cached = null;
        CarriedModel.WaitForLook(model, item, d, md, _ => cached);
        var wait = model.GetNodeOrNull<CarriedLookWait>("LookWait");
        Expect(wait != null, $"{id}: the carried model has no look wait");
        if (wait == null) return;
        var target = CubeLookDraw.TargetIn(model, md, d.UccMesh);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Expect(target.GetSurfaceOverrideMaterial(0) == null || !Draws(target.GetSurfaceOverrideMaterial(0), tex), $"{id}: the look drawn before its file is in");
        Expect(IsInstanceValid(wait), $"{id}: the wait ended before the file was in");
        cached = tex;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Expect(Draws(target.GetSurfaceOverrideMaterial(0), tex), $"{id}: the carried model does not draw the look once it is in");
        Expect(!IsInstanceValid(wait) || wait.IsQueuedForDeletion(), $"{id}: the wait goes on after the look is on");
    }

    static bool On(Material m, StringName p) => m is ShaderMaterial sm && sm.GetShaderParameter(p).AsBool();
    static bool Draws(Material m, Texture2D tex) => On(m, ShaderParam.HasDecal) && ((ShaderMaterial)m).GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() == tex;

    void Check(int id, string ucc, Node3D model, Ms2.Formats.Model.ModelData md, ModelBuilder builder, Texture2D tex)
    {
        var target = CubeLookDraw.TargetIn(model, md, ucc);
        Expect(target != null, $"{id} {ucc}: no look mesh in the guide model");
        if (target == null) return;
        int surfs = target.Mesh.GetSurfaceCount();
        Expect(CubeLookDraw.Apply(target, tex), $"{id} {ucc}: no look applied");
        for (int s = 0; s < surfs; s++)
        {
            var own = target.Mesh.SurfaceGetMaterial(s);
            var over = target.GetSurfaceOverrideMaterial(s);
            Expect(Draws(over, tex), $"{id} surface {s}: the guide does not draw the look");
            Expect(!Draws(own, tex), $"{id} surface {s}: the built material was changed");
            if (over is ShaderMaterial sm)
            {
                Expect(ModelBuilder.IsCharacterShader(sm.Shader), $"{id} surface {s}: not a character_lit copy");
                Expect(sm.GetShaderParameter(ShaderParam.DecalTransform).AsVector4() == new Vector4(0f, 0f, 0f, 1f), $"{id} surface {s}: a decal transform");
                Expect(!On(sm, ShaderParam.DecalTint), $"{id} surface {s}: a decal tint");
            }
        }
        var mesh = CubeLooks.MeshOf(md, ucc);
        var field = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = builder.BuildMesh(mesh, skin: false, instanceColor: true) } };
        Expect(CubeLookDraw.Apply(field, tex), $"{id} {ucc}: no look on the field mesh");
        Expect(Draws(field.MaterialOverride, tex), $"{id}: the placed cube does not draw the look");
        Expect(field.MaterialOverride is ShaderMaterial fm && !ModelBuilder.IsCharacterShader(fm.Shader), $"{id}: the placed cube's copy is not field_lit");
        field.Free();
    }
}
