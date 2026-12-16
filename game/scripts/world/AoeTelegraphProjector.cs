using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// Optional terrain-conforming enemy AoE telegraph projector (Experimental Combat option
/// <see cref="Settings.AoeTelegraphProjection"/>, off by default).
/// <para>Differs from the original client on purpose when enabled: instead of flat NIF meshes snapped to a single vertical
/// ray hit (EffectNode::UpdateWorldData @0x1411a3720, effectservice.cpp:971-983) that clip inside stepped cubes or float
/// off ledges, projects each qualifying hostile enemy (OwnerKind 5/6) onGround region telegraph onto the scene depth buffer
/// in a single <see cref="MultiMeshInstance3D"/> draw call, using the exact footprint from <see cref="SkillRegionRange"/>
/// (matching CSkillCollisionManager::Create @0x1417551b0, skillcollisionmanager.cpp:239-287) or the NIF's planar bounds as
/// fallback, with an optional 0% -&gt; 100% detonation fill ring when the region carries a known start delay
/// (<c>StartTick &gt; serverTick</c> or <c>SplashCastEffectStartDelay</c>) and full live <c>ms2_cb_mode</c> colour-blind
/// palette support.</para>
/// <para>Created lazily by <see cref="RegionSkills"/> only when the option is ON; when OFF, zero nodes, materials, meshes,
/// or per-frame work exist.</para>
/// </summary>
public sealed partial class AoeTelegraphProjector : Node3D
{
    static readonly StringName NodeNameValue = "AoeTelegraphProjector";
    static readonly StringName MultiMeshNameValue = "AoeTelegraphMultiMesh";

    /// <summary>Vertical projection volume span (MS2 units; 1 cube = 150 units). Tightened to +/- ~1.1 blocks around the
    /// ground snap to cover stepped ledges and staircases while minimizing screen-space box overdraw.</summary>
    const float DefaultProjectionHeight = 320f;
    const float MinProjectionHeight = 280f;
    const float MaxProjectionHeight = 380f;

    /// <summary>
    /// Depth-tested screen-space projected box volume shader. Drawn with <c>cull_front</c> + <c>depth_test_inverted</c>
    /// + <c>depth_draw_never</c>: hardware Early-Z rejects all sky pixels and any scene surface behind the box back face
    /// before the fragment shader runs, while still projecting cleanly when the camera sits inside the box and rendering
    /// on opaque terrain cubes, staircases, AND depth-writing fluid/water blocks (ModelBuilder.MakeFluidShell) where
    /// Godot Decals cannot render. Uses the same gamma-space output and <c>ms2_cb_remap</c> colour-blind transform as
    /// <see cref="EffectInstance"/>.
    /// </summary>
    public const string ShaderCode = @"shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, depth_test_inverted, cull_front, fog_disabled;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
global uniform int ms2_cb_mode;

varying flat vec4 inv_m0;
varying flat vec4 inv_m1;
varying flat vec4 inv_m2;
varying flat vec4 v_color;
varying flat vec4 v_custom;
varying flat vec2 v_size;

vec3 ms2_cb_remap(vec3 c, int mode) {
    if (mode == 1) return vec3(c.r + 0.05 * c.g + 0.10 * c.b, 0.80 * c.r + 0.70 * c.g + 0.16 * c.b, 0.04 * c.r + 0.95 * c.g + c.b);
    if (mode == 2) return vec3(c.r + 0.08 * c.g + 0.34 * c.b, 0.62 * c.r + 0.76 * c.g + 0.20 * c.b, 0.04 * c.r + 0.98 * c.g + c.b);
    if (mode == 3) return vec3(0.88 * c.r + 0.04 * c.g + 0.86 * c.b, 0.04 * c.r + 0.86 * c.g + 0.34 * c.b, 0.06 * c.r + 0.68 * c.g + 0.72 * c.b);
    float lum = dot(c, vec3(0.299, 0.587, 0.114));
    return max(mix(vec3(lum), c, 1.65), vec3(0.0)) * 1.35;
}

float sd_trapezoid(vec2 p, float r1, float r2, float he) {
    vec2 k1 = vec2(r2, he);
    vec2 k2 = vec2(r2 - r1, 2.0 * he);
    p.x = abs(p.x);
    vec2 ca = vec2(p.x - min(p.x, (p.y < 0.0) ? r1 : r2), abs(p.y) - he);
    vec2 cb = p - k1 + k2 * clamp(dot(k1 - p, k2) / max(dot(k2, k2), 1e-6), 0.0, 1.0);
    float s = (cb.x < 0.0 && ca.y < 0.0) ? -1.0 : 1.0;
    return s * sqrt(min(dot(ca, ca), dot(cb, cb)));
}

void vertex() {
    mat4 inv_mv = inverse(MODELVIEW_MATRIX);
    inv_m0 = vec4(inv_mv[0].x, inv_mv[1].x, inv_mv[2].x, inv_mv[3].x);
    inv_m1 = vec4(inv_mv[0].y, inv_mv[1].y, inv_mv[2].y, inv_mv[3].y);
    inv_m2 = vec4(inv_mv[0].z, inv_mv[1].z, inv_mv[2].z, inv_mv[3].z);
    v_color = COLOR;
    v_custom = INSTANCE_CUSTOM;
    v_size = vec2(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[2].xyz));
}

void fragment() {
    float depth = texture(depth_tex, SCREEN_UV).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
    bool is_sky = depth >= 0.999999;
    float ndc_z = depth * 2.0 - 1.0;
#else
    bool is_sky = depth <= 0.000001;
    float ndc_z = depth;
#endif
    vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, ndc_z, 1.0);
    vec4 view_pos = INV_PROJECTION_MATRIX * ndc;
    view_pos.xyz /= view_pos.w;

    // Reconstruct geometric normal and planar pixel footprint BEFORE any discard so all 2x2 quad lanes
    // are active across Forward+ and Compatibility (OpenGL) renderers.
    vec3 cr = cross(dFdy(view_pos.xyz), dFdx(view_pos.xyz));
    vec4 vp = vec4(view_pos.xyz, 1.0);
    vec3 lp = vec3(dot(inv_m0, vp), dot(inv_m1, vp), dot(inv_m2, vp));
    vec2 dp_dx = dFdx(lp.xz) * v_size;
    vec2 dp_dy = dFdy(lp.xz) * v_size;
    float aa_world = clamp(max(length(dp_dx), length(dp_dy)), 1.5, 16.0);

    if (is_sky || abs(lp.x) > 0.5 || abs(lp.y) > 0.5 || abs(lp.z) > 0.5) discard;

    int shape = int(v_custom.x + 0.5);
    float fill_p = v_custom.y;
    float param_a = v_custom.z;
    float param_b = v_custom.w;

    vec2 p = lp.xz * v_size;
    vec2 half_sz = v_size * 0.5;
    float sdf = 0.0;
    float prog = 0.0;

    if (shape == 1) {
        // Box
        vec2 d = abs(p) - half_sz;
        sdf = length(max(d, vec2(0.0))) + min(max(d.x, d.y), 0.0);
        prog = max(abs(lp.x), abs(lp.z)) * 2.0;
    } else if (shape == 2) {
        // Frustum (trapezoid from nearHalf at -half_sz.y to farHalf at +half_sz.y)
        float w0 = half_sz.x * param_a;
        float w1 = half_sz.x * param_b;
        sdf = sd_trapezoid(p, w0, w1, half_sz.y);
        prog = clamp(lp.z + 0.5, 0.0, 1.0);
    } else if (shape == 3) {
        // HoleCylinder (annulus between inner and outer radius)
        float r = length(p);
        float r_out = half_sz.x;
        float r_in = r_out * param_a;
        sdf = max(r - r_out, r_in - r);
        prog = clamp((r - r_in) / max(r_out - r_in, 1.0), 0.0, 1.0);
    } else {
        // Cylinder (circle of radius half_sz.x)
        float r = length(p);
        sdf = r - half_sz.x;
        prog = r / max(half_sz.x, 1.0);
    }

    if (sdf > 12.0) discard;
    float aa = aa_world;
    float inside = 1.0 - smoothstep(-aa, aa, sdf);
    if (inside <= 0.001) discard;

    float cr_len = length(cr);
    float up_dot = cr_len > 1e-5 ? abs(dot(cr, VIEW_MATRIX[1].xyz)) / cr_len : 1.0;
    float top_mask = smoothstep(0.35, 0.65, up_dot);
    float wall_mask = 1.0 - top_mask;

    float min_dim = min(v_size.x, v_size.y);
    float border_w = clamp(min_dim * 0.075, 7.0, 18.0);
    float border = 1.0 - smoothstep(border_w - aa, border_w + aa, -sdf);
    float y_fade = smoothstep(0.5, 0.36, abs(lp.y));

    float fill_a = 0.24;
    float border_a = 0.90;
    float ring = 0.0;
    if (fill_p >= 0.0) {
        float fp = clamp(fill_p, 0.0, 1.0);
        float p_aa = clamp(aa_world / max(min_dim * 0.5, 1.0), 0.015, 0.12);
        float filled = 1.0 - smoothstep(fp - p_aa, fp + p_aa, prog);
        float ring_w = max(0.055, p_aa * 2.5);
        ring = smoothstep(fp - ring_w - p_aa, fp - ring_w * 0.3, prog) * filled;
        fill_a = mix(0.16, 0.44, filled);
    }

    float a = mix(fill_a, border_a, border);
    a = max(a, ring * 0.95);
    float surf_mask = top_mask + wall_mask * (border * 0.42);
    a *= inside * y_fade * surf_mask * v_color.a;
    if (a <= 0.004) discard;

    vec3 base_col = v_color.rgb;
    vec3 border_col = clamp(base_col * 1.25 + vec3(0.20), 0.0, 1.0);
    vec3 ring_col = clamp(base_col * 1.35 + vec3(0.32), 0.0, 1.0);
    vec3 col = mix(base_col, border_col, border);
    col = mix(col, ring_col, ring);
    if (ms2_cb_mode != 0) col = clamp(ms2_cb_remap(col, ms2_cb_mode), 0.0, 1.0);

    FOG = vec4(0.0);
    ALBEDO = clamp(col, 0.0, 1.0);
    ALPHA = clamp(a, 0.0, 1.0);
}";

    /// <summary>The shader form for <c>ShaderCompileCheck</c>.</summary>
    public static IEnumerable<(string Name, string Code)> ShaderForms()
    {
        yield return ("AoeTelegraphProjector", ShaderCode);
    }

    sealed class Entry
    {
        public int RegionId;
        public Transform3D[] Boxes;       // one per point in the region skill
        public Color BaseColor;
        public int ShapeId;
        public float ParamA;
        public float ParamB;
        public RegionTelegraphFill Fill;
        public NifEffectFade Fade;
        public bool Visible;
        public bool OffFadeOut;
    }

    readonly List<Entry> entries = new();
    readonly Dictionary<int, Entry> byRegion = new();
    MultiMeshInstance3D mmi;
    MultiMesh mm;
    BoxMesh boxMesh;
    Shader shader;
    ShaderMaterial material;
    int capacity;
    bool dirty;

    /// <summary>Whether <paramref name="regionId"/> currently has an active (non-fading) projection.</summary>
    public bool HasRegion(int regionId) => byRegion.ContainsKey(regionId);

    /// <summary>Returns the first point's projected box transform for <paramref name="regionId"/> (used by checks).</summary>
    internal bool TryGetRegionBox(int regionId, out Transform3D box)
    {
        if (byRegion.TryGetValue(regionId, out var entry) && entry.Boxes.Length > 0)
        {
            box = entry.Boxes[0];
            return true;
        }
        box = default;
        return false;
    }

    /// <summary>Number of projected region entries currently alive (active or fading).</summary>
    public int ActiveRegionCount => entries.Count;
    /// <summary>Total projected point instances currently drawn in the shared MultiMesh.</summary>
    public int ActiveInstanceCount => mm != null ? mm.VisibleInstanceCount : 0;
    /// <summary>Number of materials owned by this projector (0 until first active projection, then 1 shared).</summary>
    public int MaterialCount => material != null ? 1 : 0;

    public AoeTelegraphProjector()
    {
        Name = NodeNameValue;
    }

    public override void _ExitTree()
    {
        ReleaseResources();
    }

    void EnsureMultiMesh(int needed)
    {
        if (mmi == null)
        {
            shader = new Shader { Code = ShaderCode };
            material = new ShaderMaterial { Shader = shader };
            boxMesh = new BoxMesh { Size = Vector3.One };
            mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                UseCustomData = true,
                Mesh = boxMesh,
            };
            mmi = new MultiMeshInstance3D
            {
                Name = MultiMeshNameValue,
                Multimesh = mm,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Layers = 1u,
                Visible = false,
            };
            AddChild(mmi);
        }
        if (needed > capacity)
        {
            capacity = Math.Max(16, Math.Max(needed, capacity * 2));
            mm.InstanceCount = capacity;
        }
    }

    void ReleaseResources()
    {
        entries.Clear();
        byRegion.Clear();
        if (mmi != null && IsInstanceValid(mmi))
        {
            if (mmi.GetParent() == this) RemoveChild(mmi);
            mmi.QueueFree();
        }
        mmi = null;
        mm?.Dispose(); mm = null;
        boxMesh?.Dispose(); boxMesh = null;
        material?.Dispose(); material = null;
        shader?.Dispose(); shader = null;
        capacity = 0;
        dirty = false;
    }

    /// <summary>Builds the oriented projection box basis (yaw around +Y, then local axis scaling).</summary>
    internal static Basis BuildBoxBasis(float yawDeg, float width, float height, float depth)
    {
        var rotBasis = new Basis(Vector3.Up, yawDeg * (MathF.PI / 180f));
        return rotBasis.ScaledLocal(new Vector3(width, height, depth));
    }

    /// <summary>Registers a qualifying hostile enemy onGround region skill for terrain-conforming projection.</summary>
    public void AddRegion(Node3D groundHost, RegionSkillObject region, in RegionTelegraphFootprint footprint,
        (float R, float G, float B) baseRgb, bool offFadeOut, uint nowTick)
    {
        if (region == null || region.Points == null || region.Points.Length == 0 || !footprint.Valid) return;
        // Replace if an entry for the same id is still fading out
        if (byRegion.TryGetValue(region.Id, out var prev))
        {
            entries.Remove(prev);
            byRegion.Remove(region.Id);
        }

        float projHeight = DefaultProjectionHeight;
        if (region.Attr.AttackRange.Valid && region.Attr.AttackRange.Height > 0f)
            projHeight = Math.Clamp(region.Attr.AttackRange.Height + region.Attr.AttackRange.AddZ + 140f, MinProjectionHeight, MaxProjectionHeight);

        float totalYawDeg = region.RotY + footprint.YawOffsetDeg;
        var rotBasis = new Basis(Vector3.Up, totalYawDeg * (MathF.PI / 180f));
        var scaledBasis = BuildBoxBasis(totalYawDeg, footprint.Width, projHeight, footprint.Depth);
        // Local offset: forward is +Z (MS2 -Y), right is -X (MS2 -X)
        var localOffset = new Vector3(-footprint.CenterRightOffset, 0f, footprint.CenterForwardOffset);
        var worldOffset = rotBasis * localOffset;

        var boxes = new Transform3D[region.Points.Length];
        for (int i = 0; i < region.Points.Length; i++)
        {
            // Server FieldSkill.Fire -> SkillUtils.GetRegionPrism adds rangeOffset directly in MS2 world space
            // (point + range.RangeOffset, unrotated; RegionSkillPacket.Add sends raw points without the offset).
            // MS2 (X, Y) -> Godot (+X, -Z).
            var pt = FieldBuilder.ToGodotPoint(region.Points[i]);
            pt.X += footprint.RangeOffsetX;
            pt.Z -= footprint.RangeOffsetY;
            if (groundHost != null && groundHost.IsInsideTree() && EffectGround.Snap(groundHost, pt, out var snapped))
                pt = snapped;
            // Shift center slightly upward (+10) so stepped ledges above and below stay well within [-0.5, +0.5]
            var center = new Vector3(pt.X + worldOffset.X, pt.Y + 10f, pt.Z + worldOffset.Z);
            boxes[i] = new Transform3D(scaledBasis, center);
        }

        var fill = RegionTelegraphFill.Start(region.SpawnTick, region.StartTick, region.Attr.SplashCastEffectStartDelay);
        if (fill.Active) fill.Update(nowTick);

        var entry = new Entry
        {
            RegionId = region.Id,
            Boxes = boxes,
            BaseColor = new Color(baseRgb.R, baseRgb.G, baseRgb.B, 1f),
            ShapeId = (int)footprint.Shape,
            ParamA = footprint.Shape == RegionTelegraphShape.HoleCylinder ? footprint.InnerRatio : footprint.NearRatio,
            ParamB = footprint.FarRatio,
            Fill = fill,
            Visible = true,
            OffFadeOut = offFadeOut,
        };
        entries.Add(entry);
        byRegion[region.Id] = entry;
        dirty = true;
    }

    /// <summary>Updates loop visibility for a projected region (mirrors RegionSkillObject.SetVisible).</summary>
    public void SetRegionVisible(int regionId, bool visible)
    {
        if (!byRegion.TryGetValue(regionId, out var e) || e.Visible == visible) return;
        e.Visible = visible;
        dirty = true;
    }

    /// <summary>Detonation arrived (PlayHitEffect / OnRegionSkillDamage): clears the fill ring immediately.</summary>
    public void OnDetonate(int regionId)
    {
        if (!byRegion.TryGetValue(regionId, out var e) || !e.Fill.Active) return;
        e.Fill.OnDetonate();
        dirty = true;
    }

    /// <summary>Region cancelled or ended (OnRegionSkill Remove): clears the fill ring and fades out smoothly.</summary>
    public void RemoveRegion(int regionId, float fadeSeconds)
    {
        if (!byRegion.TryGetValue(regionId, out var e)) return;
        byRegion.Remove(regionId);
        e.Fill.OnCancel();
        if (fadeSeconds <= 0f || e.OffFadeOut)
        {
            entries.Remove(e);
            dirty = true;
            return;
        }
        e.Fade.Start(fadeSeconds, e.OffFadeOut);
        dirty = true;
    }

    /// <summary>Advances active fill rings and fades, then packs visible instances into the single MultiMesh.
    /// Zero managed allocations per frame.</summary>
    public void Tick(double delta, uint serverTick)
    {
        if (entries.Count == 0)
        {
            if (dirty) Flush();
            return;
        }
        float dt = (float)delta;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Fill.Active)
            {
                float prev = e.Fill.Progress;
                float next = e.Fill.Update(serverTick);
                if (next != prev) dirty = true;
            }
            if (e.Fade.Active)
            {
                bool done = e.Fade.Step(dt);
                dirty = true;
                if (done)
                {
                    entries.RemoveAt(i);
                    continue;
                }
            }
        }
        if (dirty) Flush();
    }

    void Flush()
    {
        dirty = false;
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Visible) total += entries[i].Boxes.Length;

        if (total == 0)
        {
            if (mm != null) mm.VisibleInstanceCount = 0;
            if (mmi != null) mmi.Visible = false;
            return;
        }

        EnsureMultiMesh(total);
        int idx = 0;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (!e.Visible) continue;
            float alpha = e.Fade.Active ? e.Fade.Scale : 1f;
            var col = new Color(e.BaseColor.R, e.BaseColor.G, e.BaseColor.B, alpha);
            var custom = new Color(e.ShapeId, e.Fill.Active ? e.Fill.Progress : -1f, e.ParamA, e.ParamB);
            var boxes = e.Boxes;
            for (int j = 0; j < boxes.Length; j++)
            {
                var xf = boxes[j];
                mm.SetInstanceTransform(idx, xf);
                mm.SetInstanceColor(idx, col);
                mm.SetInstanceCustomData(idx, custom);
                idx++;
                // Conservative world AABB for camera frustum culling
                var o = xf.Origin;
                var b = xf.Basis;
                float hx = (MathF.Abs(b.X.X) + MathF.Abs(b.Y.X) + MathF.Abs(b.Z.X)) * 0.5f;
                float hy = (MathF.Abs(b.X.Y) + MathF.Abs(b.Y.Y) + MathF.Abs(b.Z.Y)) * 0.5f;
                float hz = (MathF.Abs(b.X.Z) + MathF.Abs(b.Y.Z) + MathF.Abs(b.Z.Z)) * 0.5f;
                if (o.X - hx < min.X) min.X = o.X - hx;
                if (o.Y - hy < min.Y) min.Y = o.Y - hy;
                if (o.Z - hz < min.Z) min.Z = o.Z - hz;
                if (o.X + hx > max.X) max.X = o.X + hx;
                if (o.Y + hy > max.Y) max.Y = o.Y + hy;
                if (o.Z + hz > max.Z) max.Z = o.Z + hz;
            }
        }

        mm.VisibleInstanceCount = idx;
        mmi.CustomAabb = new Aabb(min, max - min);
        mmi.Visible = true;
    }

    /// <summary>Forces an immediate MultiMesh upload (used by checks that read counts synchronously).</summary>
    internal void FlushNow() => Flush();

    /// <summary>Reads the current fill progress of <paramref name="regionId"/> (-1 when inactive or absent), for checks.</summary>
    internal float FillProgressOf(int regionId) =>
        byRegion.TryGetValue(regionId, out var e) && e.Fill.Active ? e.Fill.Progress : -1f;
}
