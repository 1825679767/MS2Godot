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
/// factor is below 1, a copy of what its surface drew before the fade (its dye, decal and face frame kept, <see cref="Source"/>).
/// The faded tree casts no shadow while the factor is below 1: the root's alpha property blends and its material alpha is
/// the factor (or -factor for the one EnsureAlphaProperties added), so the shadow map's culling process
/// (ShadowCullingProcess::Process, unit_141753550.cpp:114-118, FUN_141753a00 :150-157: an own blending NiAlphaProperty
/// without an own material alpha of 1) skips the root with everything under it. The fade's start takes the cast from each
/// marked mesh and its shadow-only twin (ModelBuilder.Attached) and the restore gives it back (FieldShadows.Take/Give: it
/// comes back once the owner's shadow is enabled and the model's casters are not cleared for the level).
/// A mesh without its own NiMaterialProperty (<see cref="Inherit"/>) draws with the one EnsureAlphaProperties attached to the
/// root (alphaanimation.cpp:426-441), whose original alpha is -1: SetNodeAlpha gives it -factor (:503-515), which the
/// NiDX9Renderer's fixed-point target clamps to 0, so the mesh is not seen until the restore detaches that property.
/// A swapped mesh is an alpha object while the factor is below 1 (the blending SetNodeAlpha turns on): the client sorts it by
/// its own bound's key (MS2RenderListProcessor ComputeDepth), so it joins CharacterAlphaSort with the override and leaves it
/// with the restore.
/// A marked mesh's glow twin (<see cref="Glow"/>, linked from the mesh by <see cref="LinkGlow"/>) fades with it: the glow
/// pass reads the same NiMaterialProperty (MS2GlowMaterial::GeneratePixelShadeTree, ms2glowmaterial.cpp:30-108) and the glow
/// swap keeps the NiAlphaProperty whose blending SetNodeAlpha turned on, so while the factor is below 1 the twin draws a
/// blended copy of its glow material (ModelBuilder.GlowFadeForm of the shader it draws when the fade starts: a baked body's
/// and a KF texture transform's forms are kept) with the factor as its node_alpha. The twin is the mesh's draw in the glow
/// pass, so it is set when its mesh is (a hidden mesh's twin is skipped with it). A writer of the twin's material outside the
/// fade goes through <see cref="GlowBase"/>, <see cref="SetGlowBase"/> and <see cref="GlowParam"/>.
/// The shadow culling skips the faded root with everything under it (ShadowCullingProcess::Process @0x141753590,
/// unit_141753550.cpp:92-99: an ancestor that blends with a material alpha off 1, FUN_141753a00 :149-157), so a mesh the
/// walk skips (<see cref="Skipped"/>: an alpha controller, the particle flag) and a hidden one it does not reach stop casting
/// too, and cast again with the restore.
/// A mesh without its own material under a node with one would inherit that node's (scaled by the walk, not the root's
/// added one): no character, item or npc model has such a mesh (NodeFadeCensusTests), so <see cref="Inherit"/> stays the
/// root's.
/// </summary>
public static class NodeFade
{
    /// <summary>The blended form of a character mesh's shader (ModelBuilder.Attached).</summary>
    public static readonly StringName Meta = "ms2_node_fade";
    /// <summary>The mesh is opaque: its blended form needs a material override (ModelBuilder.Attached).</summary>
    public static readonly StringName Swap = "ms2_node_fade_swap";
    /// <summary>The mesh has no NiMaterialProperty of its own (ModelBuilder.Attached).</summary>
    public static readonly StringName Inherit = "ms2_node_fade_inherit";
    /// <summary>The mesh is a marked mesh's glow twin (<see cref="LinkGlow"/>): whether its mesh writes depth, which its fade
    /// form keeps (ModelBuilder.GlowFadeForm).</summary>
    public static readonly StringName Glow = "ms2_node_fade_glow";
    // a marked mesh's glow twin (LinkGlow): a table, not a meta, as an object meta's read makes a tracked Variant (a
    // disposer and its weak reference, 112 B) on each fade frame; an entry goes with its mesh's wrapper
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshInstance3D, MeshInstance3D> twins = new();
    /// <summary>The mesh is not faded (SetNodeAlpha's walk skips it) but stops casting with the faded tree (ModelBuilder.Attached).</summary>
    public static readonly StringName Skipped = "ms2_node_fade_skipped";
    // a glow twin under a fade: its blended copy and the material it drew before
    static readonly StringName GlowCopy = "node_fade_glow_copy";
    static readonly StringName GlowOwn = "node_fade_glow_own";
    // the fade took the cast of the mesh (and its shadow-only twins); the restore gives it back. The one cast state of a mesh
    // the fade sets, skips (Skipped) or does not reach (a hidden marked mesh), so a mesh shown or hidden during the fade gets
    // its cast back once
    static readonly StringName CastTaken = "node_fade_cast_on";
    static readonly StringName Override = "node_fade";
    // a blended mesh under a fade: put in the instance form when its fade started (one UseInstanceParams a fade, not one a frame)
    static readonly StringName Fading = "node_fade_on";

    /// <summary>A fade is on <paramref name="mi"/> (its instance form or its blended override): a body moving between the
    /// skeleton and the baked route takes it off first and puts it on again after (RemoteBakes).</summary>
    public static bool Active(MeshInstance3D mi) => mi.HasMeta(Fading) || mi.HasMeta(Override) || mi.HasMeta(CastTaken)
        || mi.HasMeta(GlowCopy) || TwinOf(mi) is { } t && t.HasMeta(GlowCopy);

    /// <summary>Links a marked mesh <paramref name="mi"/> to its glow twin <paramref name="twin"/> (a sibling from the build,
    /// or a chaos layer's child twin): the twin fades with the mesh, in the fade form of the shader it draws then, with ZWRITE
    /// when the mesh writes depth (<paramref name="zwrite"/>), and takes the root's added material when the mesh does
    /// (<see cref="Inherit"/>). A twin made while the mesh fades joins the fade at the mesh's factor.</summary>
    public static void LinkGlow(MeshInstance3D mi, MeshInstance3D twin, bool zwrite)
    {
        twin.SetMeta(Glow, zwrite);
        if (mi.HasMeta(Inherit)) twin.SetMeta(Inherit, true);
        twins.AddOrUpdate(mi, twin);
        if (mi.HasMeta(Fading) || mi.HasMeta(Override))
            ApplyGlow(twin, mi.HasMeta(Inherit) ? 0f : mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).AsSingle(), false);
    }

    /// <summary>The glow twin <see cref="LinkGlow"/> linked to <paramref name="mi"/>, null when none or freed.</summary>
    public static MeshInstance3D TwinOf(MeshInstance3D mi) =>
        twins.TryGetValue(mi, out var t) && GodotObject.IsInstanceValid(t) ? t : null;

    /// <summary>The material a glow twin draws outside the fade: the one kept for the restore while a fade copy is up, else
    /// its override. A writer of the twin's material (ActorSeqEffects, ChaosLayers) reads and copies this one.</summary>
    public static ShaderMaterial GlowBase(MeshInstance3D g) =>
        g.HasMeta(GlowCopy) ? g.GetMeta(GlowOwn).As<ShaderMaterial>() : g.MaterialOverride as ShaderMaterial;

    /// <summary>The fade's copy a glow twin draws now, null when none.</summary>
    public static ShaderMaterial GlowFadeCopy(MeshInstance3D g) => g.HasMeta(GlowCopy) ? g.GetMeta(GlowCopy).As<ShaderMaterial>() : null;

    /// <summary>Puts <paramref name="m"/> on as the glow twin's material outside the fade: under a fade it is kept for the
    /// restore and the twin draws a new fade copy of it (its form kept), else it is the override. The fade copy it replaces
    /// is disposed (its only holders are the metas and ActorSeqEffects' slot, which reads GlowFadeCopy again right after).
    /// Under a fade with a null <paramref name="m"/> or one with no glow form, the fade state goes: no copy, no kept material,
    /// node_alpha 1, and <paramref name="m"/> is the override (the fade's next step makes a copy of it again if it can).</summary>
    public static void SetGlowBase(MeshInstance3D g, ShaderMaterial m)
    {
        if (!g.HasMeta(GlowCopy)) { g.MaterialOverride = m; return; }
        var old = g.GetMeta(GlowCopy).As<ShaderMaterial>();
        if (FadeCopy(g, m) is { } copy)
        {
            g.SetMeta(GlowOwn, m);
            g.SetMeta(GlowCopy, copy);
            g.MaterialOverride = copy;
        }
        else
        {
            g.RemoveMeta(GlowCopy);
            g.RemoveMeta(GlowOwn);
            g.MaterialOverride = m;
            g.SetInstanceShaderParameter(ShaderParam.NodeAlpha, 1f);
        }
        if (!ReferenceEquals(old, m)) old?.Dispose();
        BoostMaterials.Swapped(g);
    }

    /// <summary>Sets a parameter of the glow twin's material outside the fade (<see cref="GlowBase"/>) and of the fade's copy
    /// when one is up, so it shows during the fade and is kept after the restore.</summary>
    public static void GlowParam(MeshInstance3D g, StringName name, Variant value)
    {
        GlowBase(g)?.SetShaderParameter(name, value);
        GlowFadeCopy(g)?.SetShaderParameter(name, value);
    }

    /// <summary>The blended copy a running fade draws an opaque mesh with (its material override over every surface), null
    /// when none: a change to the material the surface draws under the fade (<see cref="Unfaded"/>) that must show during
    /// the fade goes on it too.</summary>
    public static ShaderMaterial SwapOverride(MeshInstance3D mi) => mi.HasMeta(Override) ? mi.MaterialOverride as ShaderMaterial : null;

    /// <summary>The material surface <paramref name="surface"/> of <paramref name="mi"/> draws with outside the fade: its
    /// override, else the mesh's own; the active material when no fade swap is on. A writer that copies the surface's
    /// material to make its override (a dye, a makeup decal, a face frame) copies this one: a copy of the fade's blended
    /// copy would keep the blended form on the surface after the restore.</summary>
    public static Material Unfaded(MeshInstance3D mi, int surface) =>
        mi.HasMeta(Override) ? mi.GetSurfaceOverrideMaterial(surface) ?? mi.Mesh?.SurfaceGetMaterial(surface) : mi.GetActiveMaterial(surface);

    /// <summary>The material the fade's blended copy of an opaque mesh is made from: what the surface drew before the fade,
    /// its override when that draws with a character shader (a dye's copy, a makeup or UGC decal, a face frame, a baked
    /// body's own reference), else <paramref name="own"/>. SetNodeAlpha only scales the material alpha: the client keeps
    /// the textures, the dye colours and the decal maps of every material it fades.</summary>
    static ShaderMaterial Source(MeshInstance3D mi, ShaderMaterial own) =>
        mi.GetSurfaceOverrideMaterial(0) is ShaderMaterial o && ModelBuilder.IsCharacterShader(o.Shader) ? o : own;

    /// <summary>The fade's blended copy of what surface 0 of <paramref name="mi"/> draws (<see cref="Source"/>).</summary>
    static ShaderMaterial MakeCopy(MeshInstance3D mi, ShaderMaterial own)
    {
        var src = Source(mi, own);
        var copy = MaterialCopy.Of(src);
        // a hit flash's scale written on the source when the fade starts is not kept: the flash's ticks write the
        // materials it took at its start, not this copy, so a kept scale would stay lit until the restore
        if (src != own)
            using (var boost = own.GetShaderParameter(ShaderParam.ColorBoost)) copy.SetShaderParameter(ShaderParam.ColorBoost, boost);
        copy.Shader = mi.GetMeta(Meta).As<Shader>();
        ModelBuilder.InstanceMaterialMade(copy.Shader, true);
        return copy;
    }

    /// <summary>The copy <paramref name="shared"/> holds of <paramref name="own"/> in the mesh's blended form (made by the first
    /// mesh; one material has one form, the mesh build gives both).</summary>
    static ShaderMaterial SharedCopy(MeshInstance3D mi, ShaderMaterial own, Dictionary<ShaderMaterial, ShaderMaterial> shared)
    {
        if (!shared.TryGetValue(own, out var copy)) shared[own] = copy = MakeCopy(mi, own);
        return copy;
    }

    /// <summary>The material surface 0 of <paramref name="mi"/> draws changed under a running fade (a dye, a makeup or UGC
    /// decal, a face frame, a texture override put on or taken off): the fade's blended copy takes every parameter of the
    /// new <see cref="Source"/> but its color_boost, in place, so it shows at once (SetNodeAlpha only scales the alpha) and
    /// a hit flash that holds the copy keeps writing the material drawn. Nothing without a fade copy; no new material (a
    /// texture's Variant per parameter, disposed).</summary>
    public static void Resync(MeshInstance3D mi)
    {
        if (SwapOverride(mi) is not { } copy || mi.Mesh?.SurfaceGetMaterial(0) is not ShaderMaterial own) return;
        var src = Source(mi, own);
        // the copy's names: one the source does not hold goes back to its default (Nil)
        foreach (var name in MaterialCopy.UniformNames(copy.Shader))
        {
            if (name == ShaderParam.ColorBoost) continue;
            using var v = src.GetShaderParameter(name);
            copy.SetShaderParameter(name, v);
        }
    }

    /// <summary>The fade's alpha on <paramref name="mi"/>; null for a mesh the fade does not set now (hidden at its start, its
    /// cast only taken) or that inherits it (its value is not the alpha).</summary>
    public static float? AlphaOf(MeshInstance3D mi) =>
        mi.HasMeta(Inherit) || !mi.HasMeta(Fading) && !mi.HasMeta(Override) ? null : mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).AsSingle();

    /// <summary>The fade's alpha (<see cref="AlphaOf"/>) on the first marked mesh of <paramref name="root"/>'s tree that holds
    /// one, null when none does (no fade, or one on inherited or hidden meshes only).</summary>
    public static float? AlphaUnder(Node root)
    {
        if (root is MeshInstance3D mi && mi.HasMeta(Meta) && AlphaOf(mi) is { } a) return a;
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++)
            if (AlphaUnder(root.GetChild(i)) is { } c) return c;
        return null;
    }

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
        // a glow twin is set with its mesh (Apply)
        if (n is MeshInstance3D mi && (mi.HasMeta(Meta) || mi.HasMeta(Skipped))) into.Add(mi);
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) CollectWalk(n.GetChild(i), into);
    }

    /// <summary>SetNodeAlpha(root, <paramref name="alpha"/>, true) on the meshes <see cref="Collect"/> took from the tree; a
    /// freed mesh is skipped.</summary>
    /// <param name="shared">Fades of many copies of one model (<see cref="World.ActorFades"/>): the blended copy per material
    /// faded, which an opaque mesh that draws the model's own material takes instead of one of its own. The alpha is the
    /// mesh's and not the copy's, so the fades stay apart. Not for an actor something writes a material value of.</param>
    public static void Set(List<MeshInstance3D> meshes, float alpha, Dictionary<ShaderMaterial, ShaderMaterial> shared = null)
    {
        bool restore = alpha >= 1f;
        for (int i = 0; i < meshes.Count; i++)
            if (GodotObject.IsInstanceValid(meshes[i])) Apply(meshes[i], alpha, restore, shared);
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
        if (n is MeshInstance3D mi)
        {
            // a hidden node the walk skips (AppCulled, alphaanimation.cpp:494-495) still stops casting with the root; the
            // restore takes the whole fade off a mesh hidden after the fade reached it (shown and hidden again under the fade)
            if (mi.HasMeta(Meta)) { if (force || restore || mi.Visible) Apply(mi, alpha, restore); else CastOnly(mi, restore); }
            else if (mi.HasMeta(Skipped)) CastOnly(mi, restore);
        }
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) Walk(n.GetChild(i), alpha, force, restore);
    }

    static void Apply(MeshInstance3D mi, float alpha, bool restore, Dictionary<ShaderMaterial, ShaderMaterial> shared = null)
    {
        if (!mi.HasMeta(Meta)) { CastOnly(mi, restore); return; }
        if (TwinOf(mi) is { } twin) ApplyGlow(twin, alpha, restore);
        CastOnly(mi, restore);
        if (restore)
        {
            // a mesh no fade reached keeps no node_alpha: setting a name its materials do not declare still takes a block of
            // the instance uniform buffer until the instance is freed (InstanceUniformCensus)
            if (!mi.HasMeta(Fading) && !mi.HasMeta(Override)) return;
            mi.SetInstanceShaderParameter(ShaderParam.NodeAlpha, 1f);
            if (mi.HasMeta(Fading)) mi.RemoveMeta(Fading);
            if (mi.HasMeta(Override))
            {
                mi.RemoveMeta(Override);
                mi.MaterialOverride = null;
                CharacterAlphaSort.Leave(mi);
                BoostMaterials.Swapped(mi);
            }
            return;
        }
        if (mi.HasMeta(Swap) && !mi.HasMeta(Override) && mi.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial own)
        {
            mi.MaterialOverride = shared == null || Source(mi, own) != own ? MakeCopy(mi, own) : SharedCopy(mi, own, shared);
            mi.SetMeta(Override, true);
            CharacterAlphaSort.Join(mi);
            BoostMaterials.Swapped(mi);   // a colour boost writes the fade's copy now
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

    /// <summary>A glow twin (<see cref="Glow"/>): the fade's start draws it with a blended copy of its glow material in the
    /// fade form of that material's shader, each value sets that copy's node_alpha (as its mesh's), the restore puts its
    /// material back (unless something else replaced the copy meanwhile). A twin no fade copy was made for is left as it is
    /// by the restore (no node_alpha set); one that had a copy gets node_alpha 1, which its own material reads when it is in
    /// an instance form (a baked body's BAKED_SKIN copy is one).</summary>
    static void ApplyGlow(MeshInstance3D g, float alpha, bool restore)
    {
        if (restore)
        {
            if (!g.HasMeta(GlowCopy)) return;
            var copy = g.GetMeta(GlowCopy).As<Material>();
            if (g.MaterialOverride == copy) g.MaterialOverride = g.GetMeta(GlowOwn).As<Material>();
            g.RemoveMeta(GlowCopy);
            g.RemoveMeta(GlowOwn);
            g.SetInstanceShaderParameter(ShaderParam.NodeAlpha, 1f);
            return;
        }
        if (!g.HasMeta(GlowCopy))
        {
            if (g.MaterialOverride is not ShaderMaterial own || FadeCopy(g, own) is not { } copy) return;
            g.SetMeta(GlowOwn, own);
            g.SetMeta(GlowCopy, copy);
            g.MaterialOverride = copy;
        }
        g.SetInstanceShaderParameter(ShaderParam.NodeAlpha, g.HasMeta(Inherit) ? Mathf.Max(-1f * alpha, 0f) : alpha);
    }

    /// <summary>The fade's blended copy of a glow twin's material <paramref name="own"/>: ModelBuilder.GlowFadeForm of its
    /// shader, so a baked body's BAKED_SKIN and a KF texture transform's SEQ_UV stay on; null for no glow shader.</summary>
    static ShaderMaterial FadeCopy(MeshInstance3D g, ShaderMaterial own)
    {
        if (own == null || ModelBuilder.GlowFadeForm(own.Shader, g.HasMeta(Glow) && g.GetMeta(Glow).AsBool()) is not { } form) return null;
        var copy = MaterialCopy.Of(own);
        copy.Shader = form;
        ModelBuilder.InstanceMaterialMade(form, true);
        return copy;
    }

    /// <summary>A mesh the fade does not set (<see cref="Skipped"/>, or a hidden marked one the walk skips): only its cast, taken
    /// once at the fade's start and given back by the restore.</summary>
    static void CastOnly(MeshInstance3D mi, bool restore)
    {
        if (restore != mi.HasMeta(CastTaken)) return;   // a restore with nothing taken, or taken already
        if (restore) mi.RemoveMeta(CastTaken);
        else mi.SetMeta(CastTaken, true);
        Casts(mi, !restore);
    }

    /// <summary>The fade's start (<paramref name="off"/>) takes the cast from <paramref name="mi"/> and its shadow-only twin
    /// children; the restore gives it back.</summary>
    static void Casts(MeshInstance3D mi, bool off)
    {
        Cast(mi, off);
        int count = mi.GetChildCount();
        for (int i = 0; i < count; i++)
            if (mi.GetChild(i) is GeometryInstance3D { CastShadow: GeometryInstance3D.ShadowCastingSetting.ShadowsOnly } twin) Cast(twin, off);
    }

    static void Cast(GeometryInstance3D g, bool off)
    {
        if (off) FieldShadows.Take(g, FieldShadows.CastHold.Fade);
        else FieldShadows.Give(g, FieldShadows.CastHold.Fade);
    }
}
