using Godot;
using Ms2.Formats.Model;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// FUN_1414232f0 (itemugcmesh.cpp:518-536) on our materials: a UGC cube look's texture as decal map 0 of the cubeTextureName
/// mesh (<see cref="CubeLooks.MeshOf"/>), uv set 0 with no transform, over the base map. A placed cube's field_lit copy
/// (FieldCubes, CUgcManager::FUN_1418873c0) and the construction guide's character_lit model (CNifCubeGuide::FUN_1410b0680)
/// both blend it by its alpha (the shaders' has_decal branch, Gamebryo's decal stage). The look's material is made once per
/// apply, never per frame.
/// </summary>
public static class CubeLookDraw
{
    static readonly Vector4 NoTransform = new(0f, 0f, 0f, 1f);

    /// <summary>A copy of <paramref name="src"/> with <paramref name="tex"/> as its decal; null for a material that is not a
    /// shader of ours (no decal stage to set). <paramref name="character"/>: a character_lit material, whose decal stage
    /// also reads a transform and a tint (a worn makeup decal); the look has neither.</summary>
    public static ShaderMaterial Decal(Material src, Texture2D tex, bool character)
    {
        if (src is not ShaderMaterial sm || tex == null) return null;
        var c = MaterialCopy.Of(sm);
        c.SetShaderParameter(ShaderParam.HasDecal, true);
        c.SetShaderParameter(ShaderParam.DecalTex, tex);
        if (!character) return c;
        c.SetShaderParameter(ShaderParam.DecalTransform, NoTransform);
        c.SetShaderParameter(ShaderParam.DecalTint, false);
        return c;
    }

    /// <summary>The look's mesh in a model <see cref="ModelBuilder.Build(ModelData, string)"/> made of <paramref name="md"/>:
    /// the mesh instance of <see cref="CubeLooks.MeshOf"/>'s mesh (its <see cref="ModelBuilder.MeshIndexMeta"/>); null when
    /// the model has none.</summary>
    public static MeshInstance3D TargetIn(Node root, ModelData md, string uccMesh)
    {
        var mesh = CubeLooks.MeshOf(md, uccMesh);
        if (root == null || mesh == null) return null;
        return Find(root, md.Meshes.IndexOf(mesh));
    }

    static MeshInstance3D Find(Node node, int index)
    {
        if (node is MeshInstance3D mi && mi.HasMeta(ModelBuilder.MeshIndexMeta) && (int)mi.GetMeta(ModelBuilder.MeshIndexMeta) == index)
            return mi;
        int n = node.GetChildCount();
        for (int i = 0; i < n; i++)
            if (Find(node.GetChild(i), index) is { } hit) return hit;
        return null;
    }

    /// <summary>The look on a built model's mesh instance: each surface gets the decal copy of its material.</summary>
    public static bool Apply(MeshInstance3D target, Texture2D tex)
    {
        if (target?.Mesh == null || tex == null) return false;
        bool any = false;
        int surfs = target.Mesh.GetSurfaceCount();
        for (int s = 0; s < surfs; s++)
        {
            if (Decal(target.Mesh.SurfaceGetMaterial(s), tex, character: true) is not { } m) continue;
            target.SetSurfaceOverrideMaterial(s, m);
            any = true;
        }
        return any;
    }

    /// <summary>The look on a placed cube's mesh copy: the decal copy of the field mesh's material as its override.</summary>
    public static bool Apply(MultiMeshInstance3D target, Texture2D tex)
    {
        var mesh = target?.Multimesh?.Mesh;
        if (mesh == null || mesh.GetSurfaceCount() == 0 || Decal(mesh.SurfaceGetMaterial(0), tex, character: false) is not { } m) return false;
        target.MaterialOverride = m;
        return true;
    }
}
