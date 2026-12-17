using System.Collections.Generic;
using Godot;

namespace Ms2Godot;

/// <summary>
/// SetNodeAlpha (@0x14098b3e0, alphaanimation.cpp:478-545) on a character's node tree, as GameObject::vfunc_42
/// (gameobject.cpp:893) and PC::vfunc_42 (pc.cpp:4545) call it: every material of the tree without an NiAlphaController
/// takes its original alpha times the factor with blending on; a hidden (AppCulled) node is skipped unless forced, its children
/// are still walked (Unk_NodeQueue::Next queues them before the checks, alphaanimation.cpp:375-388, :487-493); a node flagged
/// 0x400 (IS_PARTICLE_SYSTEM, NiAVObject.h:252; FUN_14098dfc0 alphaanimation.cpp:392-395) is skipped, which
/// ModelBuilder.Attached settles by not marking such a mesh; a factor of 1 or more restores the original blending and alpha.
/// The alpha test is left as it is.
/// A mesh that ModelBuilder.Attached marked (<see cref="Meta"/>, the blended form of its shader) takes the factor as the
/// shader's node_alpha instance uniform, which only the shader's INSTANCE_PARAMS form declares (ModelBuilder.InstanceForm;
/// a blended mesh takes that form when its first fade starts, ModelBuilder.UseInstanceParams); an opaque mesh draws in that blended form through a material override while the
/// factor is below 1, and a shadow-only twin with its own material keeps its shadow (Godot casts none from a transparent
/// material; the client's shadow write ignores the blend, NiDirectionalShadowWriteMaterial.cpp:405-409).
/// A mesh without its own NiMaterialProperty (<see cref="Inherit"/>) draws with the one EnsureAlphaProperties attached to the
/// root (alphaanimation.cpp:426-441), whose original alpha is -1: SetNodeAlpha gives it -factor (:503-515), which the
/// NiDX9Renderer's fixed-point target clamps to 0, so the mesh is not seen until the restore detaches that property.
/// STILL-OPEN: the swapped meshes keep their CharacterAlphaSort place; the glow twins keep their alpha; a material on a node
/// above the mesh (which it would inherit instead of the root's) is not read; a faded mesh with its own NiAlphaProperty
/// blends with a material alpha below 1 (alphaanimation.cpp:478-536), so the client's shadow culling
/// (ModelBuilder.ShadowCullingKeeps) drops it from the shadow map while the fade lasts, but here it keeps casting
/// (its shadow-only twin below, or its own setting).
/// </summary>
public static class NodeFade
{
    /// <summary>The blended form of a character mesh's shader (ModelBuilder.Attached).</summary>
    public static readonly StringName Meta = "ms2_node_fade";
    /// <summary>The mesh is opaque: its blended form needs a material override (ModelBuilder.Attached).</summary>
    public static readonly StringName Swap = "ms2_node_fade_swap";
    /// <summary>The mesh has no NiMaterialProperty of its own (ModelBuilder.Attached).</summary>
    public static readonly StringName Inherit = "ms2_node_fade_inherit";
    static readonly StringName Override = "node_fade";
    // a blended mesh under a fade: put in the instance form when its fade started (one UseInstanceParams a fade, not one a frame)
    static readonly StringName Fading = "node_fade_on";
    const string ShadowName = "node_fade_shadow";

    /// <summary>The <see cref="BakedPlayer"/> of the baked instance <paramref name="mesh"/> is drawn by, else null: a shadow twin
    /// of a baked mesh draws the baked material, whose pose is in the instance's own values, so the player writes them to the
    /// twin too (<see cref="BakedPlayer.TwinAdded"/>).</summary>
    static BakedPlayer BakedOf(MeshInstance3D mesh) => BakedPlayer.Owners.TryGetValue(mesh, out var p) ? p : null;

    /// <summary>A fade is on <paramref name="mi"/> (its instance form or its blended override): a body moving between the
    /// skeleton and the baked route takes it off first and puts it on again after (RemoteBakes).</summary>
    public static bool Active(MeshInstance3D mi) => mi.HasMeta(Fading) || mi.HasMeta(Override);

    /// <summary>The fade's alpha on <paramref name="mi"/> (<see cref="Active"/>); null for a mesh that inherits it (its value is
    /// not the alpha).</summary>
    public static float? AlphaOf(MeshInstance3D mi) => mi.HasMeta(Inherit) ? null : mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).AsSingle();

    /// <summary>SetNodeAlpha(root, <paramref name="alpha"/>, <paramref name="force"/>).</summary>
    public static void Set(Node root, float alpha, bool force)
    {
        if (root != null) Walk(root, alpha, force, alpha >= 1f);
    }

    /// <summary>The marked meshes of <paramref name="root"/>'s tree, hidden ones too, into <paramref name="into"/> (cleared first):
    /// a fade that runs over frames walks the tree once and sets them with <see cref="Set(List{MeshInstance3D}, float)"/>.</summary>
    public static void Collect(Node root, List<MeshInstance3D> into)
    {
        into.Clear();
        if (root != null) CollectWalk(root, into);
    }

    static void CollectWalk(Node n, List<MeshInstance3D> into)
    {
        if (n is MeshInstance3D mi && mi.HasMeta(Meta)) into.Add(mi);
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) CollectWalk(n.GetChild(i), into);
    }

    /// <summary>SetNodeAlpha(root, <paramref name="alpha"/>, true) on the meshes <see cref="Collect"/> took from the tree; a
    /// freed mesh is skipped.</summary>
    public static void Set(List<MeshInstance3D> meshes, float alpha)
    {
        bool restore = alpha >= 1f;
        for (int i = 0; i < meshes.Count; i++)
            if (GodotObject.IsInstanceValid(meshes[i])) Apply(meshes[i], alpha, restore);
    }

    /// <summary><see cref="Set(Node, float, bool)"/> with force for a fade whose value changes on most frames (the sight band's edge):
    /// the tree is walked once when the fade starts, or when a collected mesh was freed (a model rebuilt by an equip change); the
    /// frames in between set the cached <paramref name="cache"/> list. A value of 1 walks the tree once more and drops the cache.
    /// STILL-OPEN: a mesh added to the model without a mesh freed is first faded when the next fade starts.</summary>
    public static void SetCached(Node root, List<MeshInstance3D> cache, float alpha)
    {
        if (root == null) return;
        if (alpha >= 1f) { Set(root, alpha, true); cache.Clear(); return; }
        bool stale = cache.Count == 0;
        for (int i = 0; !stale && i < cache.Count; i++) stale = !GodotObject.IsInstanceValid(cache[i]);
        if (stale) Collect(root, cache);
        Set(cache, alpha);
    }

    /// <summary>SetNodeAlpha(<paramref name="root"/>, <paramref name="alpha"/>, false) on a node that holds effects, not a
    /// character tree (a tail link, the random target's node): each effect under it takes the factor on its parts
    /// (<see cref="Net.EffectInstance.ExternalAlpha"/>). The walk stops at an effect, whose own nodes hold no other effect.
    /// A character tree keeps <see cref="Set(Node, float, bool)"/>: the effects the client hangs on a PC live under the effect
    /// service's roots, not under the PC's node, so its SetNodeAlpha does not reach them.</summary>
    public static void SetParts(Node root, float alpha)
    {
        if (root == null) return;
        if (root is Net.EffectInstance fx) { fx.ExternalAlpha = alpha; return; }
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++) SetParts(root.GetChild(i), alpha);
    }

    static void Walk(Node n, float alpha, bool force, bool restore)
    {
        if (n is MeshInstance3D mi && (force || mi.Visible) && mi.HasMeta(Meta)) Apply(mi, alpha, restore);
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) Walk(n.GetChild(i), alpha, force, restore);
    }

    static void Apply(MeshInstance3D mi, float alpha, bool restore)
    {
        if (restore)
        {
            // a mesh no fade reached keeps no node_alpha: setting a name its materials do not declare still takes a block of
            // the instance uniform buffer until the instance is freed (InstanceUniformCensus)
            if (!mi.HasMeta(Fading) && !mi.HasMeta(Override)) return;
            mi.SetInstanceShaderParameter(ShaderParam.NodeAlpha, 1f);
            if (mi.HasMeta(Fading)) mi.RemoveMeta(Fading);
            if (!mi.HasMeta(Override)) return;
            mi.RemoveMeta(Override);
            mi.MaterialOverride = null;
            if (mi.GetNodeOrNull(ShadowName) is Node twin)
            {
                // a twin FieldShadows hid (the model's casters cleared while it faded) gives back no cast; one hid while the
                // owner's shadow is disabled hands its setting to the mesh, given back when it is enabled again
                var cast = (GeometryInstance3D.ShadowCastingSetting)twin.GetMeta(Override).AsInt32();
                mi.CastShadow = twin is GeometryInstance3D { Visible: false } ? GeometryInstance3D.ShadowCastingSetting.Off : cast;
                if (twin.HasMeta(FieldShadows.HeldCastMeta)) mi.SetMeta(FieldShadows.HeldCastMeta, (int)cast);
                if (twin is MeshInstance3D gone) BakedOf(mi)?.TwinRemoved(gone);
                mi.RemoveChild(twin);
                twin.QueueFree();
            }
            return;
        }
        if (mi.HasMeta(Swap) && !mi.HasMeta(Override) && mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial own)
        {
            var copy = MaterialCopy.Of(own);
            copy.Shader = mi.GetMeta(Meta).As<Shader>();
            ModelBuilder.InstanceMaterialMade(copy.Shader, true);
            mi.MaterialOverride = copy;
            mi.SetMeta(Override, true);
            // STILL-OPEN: the client's shadow culling drops a mesh faded this way (blending, material alpha below 1;
            // see the summary); the twin keeps its shadow
            if (mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
            {
                // the mesh's bound too: a baked mesh's (AnimBake.Apply) covers every pose, its own only the rest one
                var twin = new MeshInstance3D { Name = ShadowName, Mesh = mi.Mesh, Skin = mi.Skin, MaterialOverride = own, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
                                                CustomAabb = mi.CustomAabb };
                twin.SetMeta(Override, (int)mi.CastShadow);   // the setting to restore
                mi.AddChild(twin);
                BakedOf(mi)?.TwinAdded(mi.GetInstance(), twin);
                if (mi.Skin != null && mi.GetNodeOrNull(mi.Skeleton) is Node skel) twin.Skeleton = twin.GetPathTo(skel);
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
        // a blended mesh keeps its own material: its instance form (the default form declares no node_alpha), kept after the
        // restore; put in it when the fade starts
        if (!mi.HasMeta(Override) && !mi.HasMeta(Fading))
        {
            ModelBuilder.UseInstanceParams(mi);
            mi.SetMeta(Fading, true);
        }
        // the root's added material: -1 * factor, clamped to 0 by the target
        mi.SetInstanceShaderParameter(ShaderParam.NodeAlpha, mi.HasMeta(Inherit) ? Mathf.Max(-1f * alpha, 0f) : alpha);
    }
}
