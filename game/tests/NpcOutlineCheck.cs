using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_outline.tscn) of the trigger effect nif's outline copies (NpcLayer.AddOutline,
/// npc_outline.gdshader):
/// - a mesh with several surfaces gets each surface's own outline material: the alpha test, its reference and the height fog
///   switch come from that surface's material, not the first one's;
/// - a surface whose material has the height fog off (an own dest-ONE alpha property) draws an outline without it, the
///   others with it (the client's OutlineMaterial runs MS2StandardMaterial's height fog);
/// - the outline shader has the height fog switch.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcOutlineCheck : Node3D
{
    public override void _Ready()
    {
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var lit = GD.Load<Shader>("res://shaders/character_lit.gdshader");
        var additive = new ShaderMaterial { Shader = lit };
        additive.SetShaderParameter(ShaderParam.HeightFog, false);
        var tested = new ShaderMaterial { Shader = lit };
        tested.SetShaderParameter(ShaderParam.AlphaTest, true);
        tested.SetShaderParameter(ShaderParam.AlphaRef, 0.25f);
        var mesh = new ArrayMesh();
        var tri = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };
        var norms = new Vector3[] { Vector3.Back, Vector3.Back, Vector3.Back };
        foreach (var m in new Material[] { additive, tested })
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = tri;
            arrays[(int)Mesh.ArrayType.Normal] = norms;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, m);
        }
        var root = new Node3D { Name = "EffectUi" };
        var mi = new MeshInstance3D { Name = "Body", Mesh = mesh };
        root.AddChild(mi);
        AddChild(root);
        NpcLayer.AddOutline(root);
        var copy = mi.GetNodeOrNull<MeshInstance3D>("Outline");
        Check(copy != null, "no outline copy");
        if (copy != null)
        {
            Check(copy.MaterialOverride == null, "one material overrides every surface");
            var o0 = copy.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
            var o1 = copy.GetSurfaceOverrideMaterial(1) as ShaderMaterial;
            Check(o0 != null && o1 != null && o0 != o1, "the surfaces do not have their own outline materials");
            if (o0 != null && o1 != null)
            {
                Check(!Bool(o0, ShaderParam.AlphaTest), "the first surface's outline tests alpha (its material does not)");
                Check(Bool(o1, ShaderParam.AlphaTest), "the second surface's outline does not test alpha (its material does)");
                Check(Mathf.IsEqualApprox(o1.GetShaderParameter(ShaderParam.AlphaRef).AsSingle(), 0.25f), "the second surface's alpha reference was not copied");
                Check(!Bool(o0, ShaderParam.HeightFog, true), "the outline of a surface with the height fog off draws it");
                Check(Bool(o1, ShaderParam.HeightFog, true), "the outline of a surface with the height fog draws none");
            }
        }
        bool hasSwitch = false;
        foreach (Godot.Collections.Dictionary u in GD.Load<Shader>("res://shaders/npc_outline.gdshader").GetShaderUniformList())
            if ((string)u["name"] == ShaderParam.HeightFog.ToString()) hasSwitch = true;
        Check(hasSwitch, "npc_outline.gdshader has no height fog");
        GD.Print($"npc outline: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool Bool(ShaderMaterial m, StringName name, bool unset = false)
    {
        var v = m.GetShaderParameter(name);
        return v.VariantType == Variant.Type.Bool ? v.AsBool() : unset;
    }
}
