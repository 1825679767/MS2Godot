using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.Net;

/// <summary>
/// A useShadow part's shadow (EffectPart.UseShadow): CNifEffect::vfunc_3 ends with SetShadowCaster(root, useShadow)
/// (nifeffectparam.cpp:804; @0x141567330, unit_141567000.cpp), which flags every render object under the root but the particle
/// systems and the subtrees tagged "NoShadow". The shadow pass draws each flagged mesh solid whatever its blend
/// (NiDirectionalShadowWriteMaterial.cpp:405-409: alpha override on, blend off), cut by the base map's alpha where the mesh has
/// the alpha test (:203-230). The shadow culling leaves out a mesh that blends while its own material alpha is off 1
/// (<see cref="ModelBuilder.ShadowCullingKeeps"/>), so a glow plane at alpha 1 casts its whole quad and one at 0.8 nothing.
/// EffectShadowTests lists the effects with a blended mesh that casts.
/// </summary>
public sealed partial class EffectInstance
{
    /// <summary>The effect mesh casts the shadow of a useShadow part, a blended one with an alpha controller while that gives 1.</summary>
    internal static bool Casts(EffectMesh em) => !em.Mesh.NoShadow && (ModelBuilder.ShadowCullingKeeps(em.Mesh) || em.Mesh.Diffuse != null && em.Alpha != null);

    /// <summary>A blended mesh casts while its material's alpha <paramref name="a"/> is 1 (IsNearlyEqual, FUN_141753a00
    /// @0x141753a00, unit_141753550.cpp:150-157: read at each cull). Called where the alpha is set; the twin is touched only when
    /// that changes.</summary>
    static void CastByAlpha(MeshState ms, float a)
    {
        if (!ms.AlphaCast) return;
        bool held = !(MathF.Abs(a - 1f) < 1e-6f);
        if (held == ms.CastHeld) return;
        ms.CastHeld = held;
        if (held) FieldShadows.Take(ms.Shadow, FieldShadows.CastHold.Blend);
        else FieldShadows.Give(ms.Shadow, FieldShadows.CastHold.Blend);
    }

    /// <summary>The shadow mesh belongs to a mesh that does not blend, so no alpha takes it (the checks).</summary>
    internal static bool CastsAlways(MeshInstance3D twin) => !twin.HasMeta(BlendCaster);
    static readonly StringName BlendCaster = "blend_caster";

    bool casts;

    /// <summary>Its meshes cast shadows: each gets a shadow-only twin, as every effect mesh is drawn in a transparent form,
    /// which Godot leaves out of the shadow pass. Called once, on a new effect.</summary>
    internal void CastShadows()
    {
        casts = true;
        foreach (var ms in meshes)
        {
            if (!Casts(ms.Def)) continue;
            var twin = Own(new MeshInstance3D { Mesh = ms.Node.Mesh, MaterialOverride = CasterOf(ms), Name = NodeName(ms.Def.Mesh.Name ?? "mesh", ModelBuilder.ShadowSuffix), CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly });
            if (ms.Node.Skin != null) { twin.Skin = ms.Node.Skin; twin.Skeleton = TwinBones; }
            ms.Node.AddChild(twin);
            ms.Shadow = twin;
            Draw(ms);
            if (ms.AlphaCast = ms.Def.Mesh.AlphaBlendOn) twin.SetMeta(BlendCaster, true);
            CastByAlpha(ms, ms.Ho != null ? ms.LastTint.W : ms.LastAlpha);
        }
    }

    bool castersFaded;

    /// <summary>A node factor below 1 (<see cref="ExternalAlpha"/>) takes the cast away and 1 gives it back: SetNodeAlpha turns
    /// blending on, and the shadow culling leaves out what blends with a material alpha off 1 and everything under it
    /// (ShadowCullingProcess::Process @0x141753590, unit_141753550.cpp:92-118), as NodeFade does for the model it hangs on.
    /// The fade-out of vfunc_6 turns no blending on (<see cref="StartFadeOut"/>), so an opaque mesh's shadow stays until the effect ends;
    /// a blended mesh's goes with its alpha (<see cref="CastByAlpha"/>).</summary>
    void FadeCasters(bool faded)
    {
        if (!casts || faded == castersFaded) return;
        castersFaded = faded;
        foreach (var ms in meshes)
        {
            if (ms.Shadow == null) continue;
            if (faded) FieldShadows.Take(ms.Shadow, FieldShadows.CastHold.Fade);
            else FieldShadows.Give(ms.Shadow, FieldShadows.CastHold.Fade);
        }
    }

    /// <summary>The casts cleared on the model this effect hung on (FieldShadows.CastersOff) are its own again: a copy taken over
    /// is a new effect.</summary>
    void OwnCasts()
    {
        if (!casts) return;
        foreach (var ms in meshes)
            if (ms.Shadow != null) FieldShadows.Give(ms.Shadow, FieldShadows.CastHold.Level);
    }

    /// <summary>The shadow twin's culled side for the world the effect is in now (<see cref="mirrored"/>).</summary>
    void SetCaster(MeshState ms)
    {
        var shader = CasterShader(CullMode(ms.Def.Mesh.Cull.UnderWorld(mirrored)), Tested(ms), ms.MorphTargets);
        if (ms.Caster != null) ms.Caster.Shader = shader;
        else ms.Shadow.MaterialOverride = PlainCaster(shader);
    }

    static bool Tested(MeshState ms) => AlphaTest(ms.Def.Mesh.AlphaFlags) >= 0 && ms.Base != null;

    static ShaderMaterial PlainCaster(Shader shader)
    {
        if (!plainCasters.TryGetValue(shader, out var shared)) plainCasters[shader] = shared = new ShaderMaterial { Shader = shader };
        return shared;
    }

    static readonly string CasterCode = @"shader_type spatial;
render_mode unshaded, CULL;
MORPHDECL
void vertex() { MORPHVERT }
void fragment() { ALBEDO = vec3(0.0); }";

    static readonly string CasterTestedCode = @"shader_type spatial;
render_mode unshaded, CULL;
uniform sampler2D tex : repeat_enable, filter_linear_mipmap;
uniform bool has_tex = true;
uniform vec3 base_r0 = vec3(1.0, 0.0, 0.0);
uniform vec3 base_r1 = vec3(0.0, 1.0, 0.0);
uniform bool base_uv2 = false;
uniform int base_clamp = 0;
uniform int base_filter = 1;
MORPHDECL
void vertex() { MORPHVERT }
" + MapDecl + "\n" + AlphaTestCode + @"
void fragment() {
    if (!alpha_pass(has_tex ? map_tex(tex, map_uv(base_uv2 ? UV2 : UV, base_r0, base_r1), base_clamp, base_filter).a : 1.0)) discard;
    ALBEDO = vec3(0.0);
}";

    static readonly Dictionary<string, Shader> casterShaders = new();
    static readonly Dictionary<Shader, ShaderMaterial> plainCasters = new();

    /// <summary>The material of a mesh's shadow twin: one for all meshes of a cull side, an own one where the mesh has a morph or the
    /// alpha test, which follows the colour material's (SetMorphWeights, SetRows).</summary>
    ShaderMaterial CasterOf(MeshState ms)
    {
        bool test = Tested(ms);
        var shader = CasterShader(CullMode(ms.Def.Mesh.Cull.UnderWorld(mirrored)), test, ms.MorphTargets);
        if (!test && ms.MorphTargets == 0) return PlainCaster(shader);
        var own = Own(new ShaderMaterial { Shader = shader });
        foreach (var name in MaterialCopy.UniformNames(shader))
        {
            using var v = ms.Mat.GetShaderParameter(name);
            if (v.VariantType != Variant.Type.Nil) own.SetShaderParameter(name, v);
        }
        return ms.Caster = own;
    }

    static Shader CasterShader(string cull, bool test, int morphTargets)
    {
        string key = cull + (test ? " test" : "") + (morphTargets > 0 ? " morph" + morphTargets : "");
        if (!casterShaders.TryGetValue(key, out var sh)) casterShaders[key] = sh = new Shader { Code = CasterFormCode(cull, test, morphTargets) };
        return sh;
    }

    static string CasterFormCode(string cull, bool test, int morphTargets) => WithMorph(test ? CasterTestedCode : CasterCode, morphTargets).Replace("CULL", cull);

    /// <summary>The shadow twins' shader forms, for <see cref="ShaderForms"/>.</summary>
    static IEnumerable<(string Name, string Code)> CasterForms() =>
        from c in Culls from test in new[] { false, true } from morph in Enumerable.Range(0, MorphTerms.Length + 1)
        select ($"effect shadow [{c}]{(test ? " test" : "")} morph{morph}", CasterFormCode(c, test, morph));
}
