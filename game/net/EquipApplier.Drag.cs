using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// What the drags of a worn part need of a dressed character (<see cref="ItemPartDrag"/>): the part under a ray, the surface of a
/// mesh under a ray, the places of a part's models. Everything is in the body skeleton's space, as the meshes are drawn now. The
/// client reads these from a pick render of the meshes (CItemPickingHelper, CMeshUVPicker); here the drawn triangles are tested,
/// those of a part and of a surface from the front only: the render leaves the back faces out.
/// </summary>
public sealed partial class EquipApplier
{
    static Vec3 ToFile(Vector3 v) => new(v.X, v.Y, v.Z);

    static string FileNameOf(ModelMesh m) => m.FileName ?? m.Name;

    static bool Named(ModelMesh m, IReadOnlyList<string> names)
    {
        if (names == null) return true;
        string own = FileNameOf(m);
        for (int i = 0; i < names.Count; i++) if (names[i] == own) return true;
        return false;
    }

    static bool IsDrawn(MeshInstance3D mi) => GodotObject.IsInstanceValid(mi) && !mi.IsQueuedForDeletion() && mi.IsVisibleInTree();

    /// <summary>The body skeleton of a dressed character, null when it was not dressed here.</summary>
    public Skeleton3D SkeletonOf(Node3D visual) =>
        visual != null && looks.TryGetValue(visual, out var l) && GodotObject.IsInstanceValid(l.Skel) ? l.Skel : null;

    Part PartOf(Node3D visual, EquipSlot slot, out BuiltLook look)
    {
        look = null;
        return visual != null && looks.TryGetValue(visual, out look) && GodotObject.IsInstanceValid(look.Skel) && look.Parts.TryGetValue(slot, out var p) ? p : null;
    }

    /// <summary>The nearest of a worn item's drawn meshes under the ray; <paramref name="names"/>: only meshes of these names (null: any).</summary>
    public bool PickPart(Node3D visual, EquipSlot slot, IReadOnlyList<string> names, Vector3 origin, Vector3 dir, out ItemDragHit hit)
    {
        hit = default;
        if (PartOf(visual, slot, out var look) is not { } part) return false;
        float best = float.MaxValue;
        bool any = false;
        for (int i = 0; i < part.Picks.Count; i++)
        {
            var (mi, file) = part.Picks[i];
            if (!IsDrawn(mi) || !Named(file, names)) continue;
            if (!PickMesh(part, mi, file, look.Skel, origin, dir, FaceCull.Back, ref best, ref hit)) continue;
            hit.Part = i < part.PickModel.Count ? part.PickModel[i] : 0;
            any = true;
        }
        if (!any) return false;
        hit.Pony = PonyOf(part, hit.Part);
        // CItemPickingHelper::PickMesh of a hair: the head's skin in front of the part hides it (CollectSkinRenderObjects
        // @0x141419670, itemcustomizecontroller_4.cpp:195-203, 236-254), by the faces it is drawn with
        if (slot == EquipSlot.HR)
        {
            ItemDragHit skin = default;
            foreach (string name in HeadSkins) if (PickDrawn(look, name, origin, dir, null, ref best, ref skin)) return false;
        }
        return true;
    }

    static readonly string[] HeadSkins = { "FA_Skin", "FA_EA" };

    static int PonyOf(Part part, int model)
    {
        if (part.PonyModels != null)
            foreach (var p in part.PonyModels) if (p.Roots.Count > 0 && p.Roots[0].ModelIndex == model) return p.Index;
        return -1;
    }

    /// <summary>The body's own drawn mesh of a name with its file mesh.</summary>
    static (MeshInstance3D Node, ModelMesh File) BodyMesh(BuiltLook look, string name)
    {
        foreach (var n in look.BodyNodes)
            if (IsDrawn(n) && n.HasMeta(ModelBuilder.MeshIndexMeta) && (int)n.GetMeta(ModelBuilder.MeshIndexMeta) is int k
                && k >= 0 && k < look.Body.Meshes.Count && FileNameOf(look.Body.Meshes[k]) == name) return (n, look.Body.Meshes[k]);
        return default;
    }

    /// <summary>The drawn meshes of one name, the body's and the worn items', nearer than <paramref name="best"/> under the ray;
    /// <paramref name="cull"/>: the faces left out, null for those each mesh is drawn without.</summary>
    static bool PickDrawn(BuiltLook look, string name, Vector3 origin, Vector3 dir, FaceCull? cull, ref float best, ref ItemDragHit hit)
    {
        bool any = false;
        if (BodyMesh(look, name) is { Node: { } own } b) any = PickMesh(null, own, b.File, look.Skel, origin, dir, cull ?? b.File.Cull, ref best, ref hit);
        foreach (var part in look.Parts.Values)
            foreach (var (mi, file) in part.Picks)
                if (FileNameOf(file) == name && IsDrawn(mi)) any |= PickMesh(part, mi, file, look.Skel, origin, dir, cull ?? file.Cull, ref best, ref hit);
        return any;
    }

    /// <summary>The surface of the drawn meshes of one name under the ray (FUN_141167cf0 by name, PickUVAndPosition).</summary>
    public bool PickNamed(Node3D visual, string name, Vector3 origin, Vector3 dir, out ItemDragHit hit)
    {
        hit = default;
        if (visual == null || !looks.TryGetValue(visual, out var look) || !GodotObject.IsInstanceValid(look.Skel)) return false;
        float best = float.MaxValue;
        hit.Pony = -1;
        return PickDrawn(look, name, origin, dir, FaceCull.Back, ref best, ref hit);
    }

    /// <summary>The character draws a mesh of this name.</summary>
    public bool HasNamed(Node3D visual, string name) => FileOf(visual, name) != null;

    /// <summary>The file mesh of the character's drawn mesh of a name, the body's or a worn item's; null when none is drawn.</summary>
    ModelMesh FileOf(Node3D visual, string name)
    {
        if (visual == null || !looks.TryGetValue(visual, out var look)) return null;
        if (BodyMesh(look, name).File is { } own) return own;
        foreach (var part in look.Parts.Values)
            foreach (var (mi, file) in part.Picks)
                if (FileNameOf(file) == name && IsDrawn(mi)) return file;
        return null;
    }

    // the control map read last: a drag stays on one hair
    string controlName;
    byte[] control;
    int controlWidth, controlHeight;

    /// <summary>The blue of a drawn mesh's first shader map at a texture place, 0..1 (the control value MRTShaderPickerMaterial draws
    /// for a pick, UVColorToFloat4 over MAP_CUSTOM00); 0 for a mesh without that map. The nearest texel, wrapped or held at the
    /// edge as the map is.</summary>
    public float ControlAt(Node3D visual, string name, float u, float v)
    {
        if (FileOf(visual, name) is not { Maps: { } maps }) return 0;
        TexMap map = null;
        foreach (var m in maps.Values) if (m.ShaderIndex == 0) { map = m; break; }
        if (map?.File == null || !float.IsFinite(u) || !float.IsFinite(v)) return 0;
        if (controlName != map.File)
        {
            controlName = map.File;
            control = null;
            var (archive, entry) = mb.FindTexture(map.File);
            using var img = entry == null ? null : FieldBackdrop.LoadImage(packs, archive, entry);
            if (img != null)
            {
                if (img.IsCompressed()) img.Decompress();
                img.ClearMipmaps();
                img.Convert(Image.Format.Rgb8);
                (controlWidth, controlHeight) = (img.GetWidth(), img.GetHeight());
                control = img.GetData();
            }
        }
        if (control == null || controlWidth <= 0 || controlHeight <= 0) return 0;
        int x = Texel(u, controlWidth, map.ClampS), y = Texel(v, controlHeight, map.ClampT);
        return control[(y * controlWidth + x) * 3 + 2] / 255f;
    }

    static int Texel(float at, int size, bool clamp) =>
        Math.Clamp((int)MathF.Floor((clamp ? Math.Clamp(at, 0f, 1f) : at - MathF.Floor(at)) * size), 0, size - 1);

    /// <summary>The space a pony part of the worn hair is placed in (its attach node).</summary>
    public bool PonySpace(Node3D visual, int pony, out Transform3D attach)
    {
        attach = Transform3D.Identity;
        if (PartOf(visual, EquipSlot.HR, out var look) is not { PonyModels: { } ponies }) return false;
        foreach (var p in ponies)
            if (p.Index == pony && p.Roots.Count > 0 && GodotObject.IsInstanceValid(p.Roots[0].Node)) { attach = AttachOf(p.Roots[0], look.Skel); return true; }
        return false;
    }

    /// <summary>Draws the face's makeup at another size without a change of the item (CMakeupController::UpdateScaleAnimation).</summary>
    public void DrawDecalSize(Node3D visual, float size)
    {
        if (SkinDecalMaterial(visual) is not { } sm || !(bool)sm.GetShaderParameter(ShaderParam.HasDecal)) return;
        var t = (Vector4)sm.GetShaderParameter(ShaderParam.DecalTransform);
        sm.SetShaderParameter(ShaderParam.DecalTransform, new Vector4(t.X, t.Y, t.Z, size));
    }

    /// <summary>The drawn meshes of a worn item, all of them or those of one name.</summary>
    public void CollectMeshes(Node3D visual, EquipSlot slot, string name, List<MeshInstance3D> into)
    {
        if (PartOf(visual, slot, out _) is not { } part) return;
        foreach (var (mi, file) in part.Picks)
            if (IsDrawn(mi) && (name == null || FileNameOf(file) == name)) into.Add(mi);
    }

    /// <summary>The vertices of one drawn worn mesh in the skeleton's space, as drawn now (for the checks).</summary>
    internal Vector3[] DrawnPositions(Node3D visual, EquipSlot slot, MeshInstance3D mesh)
    {
        if (PartOf(visual, slot, out var look) is { } part)
            foreach (var (mi, file) in part.Picks)
                if (mi == mesh) return SkeletonPositions(mi, part.Morphed != null && part.Morphed.TryGetValue(mi, out var m) ? m : file, look.Skel);
        return System.Array.Empty<Vector3>();
    }

    static SelfRoot RootOf(Part part, int model)
    {
        foreach (var r in part.Roots) if (r.ModelIndex == model && GodotObject.IsInstanceValid(r.Node)) return r;
        if (part.PonyModels != null)
            foreach (var p in part.PonyModels)
                foreach (var r in p.Roots) if (r.ModelIndex == model && GodotObject.IsInstanceValid(r.Node)) return r;
        return null;
    }

    static Transform3D AttachOf(SelfRoot r, Skeleton3D skel) => ParentInSkeleton(r, skel) * r.Prefix;

    static Transform3D RootLocal(SelfRoot r) => r.Prefix.AffineInverse() * LocalOf(r) * r.Rel.AffineInverse();

    /// <summary>The space a model's first root is placed in (its attach node).</summary>
    public bool AttachSpace(Node3D visual, EquipSlot slot, int model, out Transform3D attach)
    {
        attach = Transform3D.Identity;
        if (PartOf(visual, slot, out var look) is not { } part || RootOf(part, model) is not { } r) return false;
        attach = AttachOf(r, look.Skel);
        return true;
    }

    /// <summary>The place of a model's first root (FUN_141202480).</summary>
    public bool RootOrigin(Node3D visual, EquipSlot slot, int model, out Vector3 origin)
    {
        origin = default;
        if (PartOf(visual, slot, out var look) is not { } part || RootOf(part, model) is not { } r) return false;
        origin = (AttachOf(r, look.Skel) * RootLocal(r)).Origin;
        return true;
    }

    /// <summary>A model's first root as drawn, in the skeleton's space (for the checks).</summary>
    internal bool RootFrame(Node3D visual, EquipSlot slot, int model, out Transform3D frame)
    {
        frame = default;
        if (PartOf(visual, slot, out var look) is not { } part || RootOf(part, model) is not { } r) return false;
        frame = AttachOf(r, look.Skel) * RootLocal(r);
        return true;
    }

    /// <summary>The place of a worn item's last mesh, its node's translate: a rigid mesh's own node, a skinned one's place on the
    /// model's root (its built node stands at the skeleton, not at the mesh).</summary>
    public bool MeshOrigin(Node3D visual, EquipSlot slot, out Vector3 origin)
    {
        origin = default;
        if (PartOf(visual, slot, out var look) is not { } part) return false;
        for (int i = part.Picks.Count - 1; i >= 0; i--)
        {
            var (mi, m) = part.Picks[i];
            if (!GodotObject.IsInstanceValid(mi) || mi.IsQueuedForDeletion()) continue;
            if (m.Skinned)
            {
                if (RootOf(part, i < part.PickModel.Count ? part.PickModel[i] : 0) is not { } r) continue;
                origin = (AttachOf(r, look.Skel) * RootLocal(r)).Origin;
            }
            else origin = InSkeleton(mi, look.Skel).Origin;
            return true;
        }
        return false;
    }

    /// <summary>The picked mesh's vertices as drawn: a drag picks several meshes each frame, on the main thread.</summary>
    static Vector3[] pickPositions = System.Array.Empty<Vector3>();

    /// <summary>The nearest triangle of one mesh under the ray, without the faces <paramref name="cull"/> names, with the
    /// point's normal and texture place blended from the triangle's corners; false when none is nearer than <paramref name="best"/>.</summary>
    static bool PickMesh(Part part, MeshInstance3D mi, ModelMesh file, Skeleton3D skel, Vector3 origin, Vector3 dir, FaceCull cull,
        ref float best, ref ItemDragHit hit)
    {
        var m = part?.Morphed != null && part.Morphed.TryGetValue(mi, out var morphed) ? morphed : file;
        if (m.Positions == null || m.Indices == null) return false;
        if (pickPositions.Length < m.Positions.Length / 3) pickPositions = new Vector3[m.Positions.Length / 3];
        var p = pickPositions;
        SkeletonPositions(mi, m, skel, p);
        int at = -1;
        float bu = 0, bv = 0;
        Vec3 from = ToFile(origin), way = ToFile(dir);
        for (int i = 0; i + 2 < m.Indices.Length; i += 3)
        {
            if (!ItemDragMath.RayTriangle(from, way, ToFile(p[m.Indices[i]]), ToFile(p[m.Indices[i + 1]]), ToFile(p[m.Indices[i + 2]]), cull,
                out double t, out double u, out double v) || t >= best) continue;
            best = (float)t; at = i; bu = (float)u; bv = (float)v;
        }
        if (at < 0) return false;
        int i0 = m.Indices[at], i1 = m.Indices[at + 1], i2 = m.Indices[at + 2];
        float bw = 1 - bu - bv;
        hit.Mesh = FileNameOf(file);
        hit.Point = ToFile(p[i0] * bw + p[i1] * bu + p[i2] * bv);
        var flat = (p[i1] - p[i0]).Cross(p[i2] - p[i0]);
        if (m.Normals != null && m.Normals.Length == m.Positions.Length)
        {
            // the corner moved by its normal, less the corner, is the normal as drawn (the skin's and the nodes' turns)
            var n = NormalOf(mi, m, skel, i0) * bw + NormalOf(mi, m, skel, i1) * bu + NormalOf(mi, m, skel, i2) * bv;
            if (n.LengthSquared() > 1e-12f) flat = n;
        }
        hit.Normal = ToFile(flat.Normalized());
        if (m.Uvs != null && m.Uvs.Length >= m.Positions.Length / 3 * 2)
        {
            hit.U = m.Uvs[i0 * 2] * bw + m.Uvs[i1 * 2] * bu + m.Uvs[i2 * 2] * bv;
            hit.V = m.Uvs[i0 * 2 + 1] * bw + m.Uvs[i1 * 2 + 1] * bu + m.Uvs[i2 * 2 + 1] * bv;
        }
        else hit.U = hit.V = 0;
        return true;
    }

    /// <summary>One vertex' normal in the skeleton's space as drawn.</summary>
    static Vector3 NormalOf(MeshInstance3D mi, ModelMesh m, Skeleton3D skel, int v)
    {
        var n = new Vector3(m.Normals[v * 3], m.Normals[v * 3 + 1], m.Normals[v * 3 + 2]);
        if (SkinOf(mi, m) is not { } s) return (InSkeleton(mi, skel).Basis * n).Normalized();
        var toSkel = InSkeleton(s, skel).Basis;
        var skin = mi.Skin;
        var joints = ModelBuilder.JointMap(m)?.Compact ?? m.Joints;
        var acc = Vector3.Zero;
        for (int k = 0; k < 4; k++)
        {
            float w = m.Weights[v * 4 + k];
            int j = joints[v * 4 + k];
            if (w != 0 && j >= 0 && j < skin.GetBindCount()) acc += BindPose(skin, s, j).Basis * n * w;
        }
        return (toSkel * acc).Normalized();
    }
}
