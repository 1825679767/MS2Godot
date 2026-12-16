using System;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>Projected ground telegraph shape matching CSkillCollisionManager::Create (@0x1417551b0, skillcollisionmanager.cpp:239-287).</summary>
public enum RegionTelegraphShape
{
    Cylinder = 0,
    Box = 1,
    Frustum = 2,
    HoleCylinder = 3,
}

/// <summary>
/// Ground-plane footprint for a terrain-conforming enemy AoE telegraph (optional improvement over the original client's
/// single-ray flat NIF snap in EffectNode::UpdateWorldData @0x1411a3720, effectservice.cpp:971-983).
/// Derived directly from the region skill's motion 0 attack &lt;range&gt; (CRegionSkillObject::Init @0x1416f5a20,
/// regionskillobject.cpp:173-205 -> CSkillCollisionManager::Create @0x1417551b0) so the projection matches the actual
/// hit area; falls back to the onGround NIF mesh bounds when the skill carries no attack range.
/// All lengths are in MS2 world units (1 cube = 150 units).
/// </summary>
public readonly record struct RegionTelegraphFootprint(
    RegionTelegraphShape Shape,
    float Width,
    float Depth,
    float CenterForwardOffset,
    float CenterRightOffset,
    float InnerRatio,
    float NearRatio,
    float FarRatio,
    float YawOffsetDeg,
    bool FromSkillRange,
    float RangeOffsetX = 0f,
    float RangeOffsetY = 0f)
{
    /// <summary>Minimum planar span (MS2 units) accepted as a valid ground footprint.</summary>
    public const float MinSpan = 8f;

    public bool Valid => Width >= MinSpan && Depth >= MinSpan;

    /// <summary>
    /// Builds the exact ground-plane footprint from a skill attack's &lt;range&gt; shape, matching the four collision
    /// classes in CSkillCollisionManager::Create (@0x1417551b0, skillcollisionmanager.cpp:248-285):
    /// <list type="bullet">
    /// <item>1 = CBoxCollision (boxcollision.cpp:46-93): X in [-width/2, +width/2], forward (-Y in MS2 / +Z in Godot) in [-addY, +distance];</item>
    /// <item>2 = CCylinderCollision (unit_141083230_cylindercollision.cpp:63): circle of radius distance;</item>
    /// <item>3 = CFrustumCollision (frustumcollision.cpp, HitFrustum.Pose): trapezoid from width at -addY to endWidth at +distance;</item>
    /// <item>4 = CHoleCylinderCollision (holecylindercollision.cpp:74-81): ring with inner radius width and outer radius endWidth.</item>
    /// </list>
    /// </summary>
    public static bool TryFromRange(SkillRegionRange r, out RegionTelegraphFootprint footprint)
    {
        footprint = default;
        if (!r.Valid) return false;
        switch (r.Shape)
        {
            case 1: // Box
            {
                float w = r.Width;
                float d = r.Distance + r.AddY;
                if (w < MinSpan || d < MinSpan) return false;
                float fwd = (r.Distance - r.AddY) * 0.5f;
                footprint = new RegionTelegraphFootprint(
                    RegionTelegraphShape.Box, w, d, fwd, 0f,
                    InnerRatio: 0f, NearRatio: 1f, FarRatio: 1f,
                    YawOffsetDeg: r.ZRotateDegree, FromSkillRange: true,
                    RangeOffsetX: r.OffsetX, RangeOffsetY: r.OffsetY);
                return true;
            }
            case 2: // Cylinder
            {
                float radius = r.Distance;
                if (radius * 2f < MinSpan) return false;
                float diam = radius * 2f;
                footprint = new RegionTelegraphFootprint(
                    RegionTelegraphShape.Cylinder, diam, diam, 0f, 0f,
                    InnerRatio: 0f, NearRatio: 1f, FarRatio: 1f,
                    YawOffsetDeg: 0f, FromSkillRange: true,
                    RangeOffsetX: r.OffsetX, RangeOffsetY: r.OffsetY);
                return true;
            }
            case 3: // Frustum
            {
                float nearW = MathF.Max(r.Width, 0f);
                float farW = MathF.Max(r.EndWidth, 0f);
                float maxW = MathF.Max(nearW, farW);
                float depth = r.Distance + r.AddY;
                if (maxW < MinSpan || depth < MinSpan) return false;
                float fwd = (r.Distance - r.AddY) * 0.5f;
                footprint = new RegionTelegraphFootprint(
                    RegionTelegraphShape.Frustum, maxW, depth, fwd, 0f,
                    InnerRatio: 0f, NearRatio: nearW / maxW, FarRatio: farW / maxW,
                    YawOffsetDeg: r.ZRotateDegree, FromSkillRange: true,
                    RangeOffsetX: r.OffsetX, RangeOffsetY: r.OffsetY);
                return true;
            }
            case 4: // HoleCylinder
            {
                float outer = r.EndWidth;
                float inner = Math.Clamp(r.Width, 0f, outer);
                if (outer * 2f < MinSpan) return false;
                float diam = outer * 2f;
                footprint = new RegionTelegraphFootprint(
                    RegionTelegraphShape.HoleCylinder, diam, diam, 0f, 0f,
                    InnerRatio: outer > 0f ? inner / outer : 0f,
                    NearRatio: 1f, FarRatio: 1f,
                    YawOffsetDeg: 0f, FromSkillRange: true,
                    RangeOffsetX: r.OffsetX, RangeOffsetY: r.OffsetY);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Derives a fallback footprint directly from a NIF mesh's planar XY bounds (in MS2 space, already scaled and
    /// translated by the effect part). Distinguishes circular rings (maxRadius / halfMax ~ 1.0) from square/rectangular
    /// tiles (maxRadius / halfMax ~ sqrt(2) = 1.414) using threshold 1.22.
    /// </summary>
    public static bool TryFromNifBounds(float minX, float maxX, float minY, float maxY, float maxRadiusFromCenter,
        out RegionTelegraphFootprint footprint)
    {
        footprint = default;
        float w = maxX - minX;
        float d = maxY - minY;
        if (w < MinSpan || d < MinSpan) return false;
        float cx = (minX + maxX) * 0.5f;
        float cy = (minY + maxY) * 0.5f;
        // MS2 local +X maps to Godot +X (right = -X), MS2 forward (-Y) maps to Godot +Z
        float fwd = -cy;
        float right = -cx;
        float aspect = MathF.Max(w, d) / MathF.Max(MathF.Min(w, d), 1e-4f);
        float halfMax = MathF.Max(w, d) * 0.5f;
        float cornerRatio = halfMax > 0f ? maxRadiusFromCenter / halfMax : 1f;
        bool isCircle = aspect < 1.15f && cornerRatio <= 1.22f;
        if (isCircle)
        {
            float diam = (w + d) * 0.5f;
            footprint = new RegionTelegraphFootprint(
                RegionTelegraphShape.Cylinder, diam, diam, fwd, right,
                InnerRatio: 0f, NearRatio: 1f, FarRatio: 1f,
                YawOffsetDeg: 0f, FromSkillRange: false);
        }
        else
        {
            footprint = new RegionTelegraphFootprint(
                RegionTelegraphShape.Box, w, d, fwd, right,
                InnerRatio: 0f, NearRatio: 1f, FarRatio: 1f,
                YawOffsetDeg: 0f, FromSkillRange: false);
        }
        return true;
    }

    /// <summary>Computes the planar XY bounds of an <see cref="EffectScene"/>'s static meshes at file rest pose.</summary>
    public static bool TryFromEffectScene(EffectScene scene, float partScale, float translateX, float translateY,
        out RegionTelegraphFootprint footprint)
    {
        footprint = default;
        if (scene == null || scene.Meshes.Count == 0) return false;
        float scale = partScale <= 0f ? 1f : partScale;
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        bool any = false;
        for (int m = 0; m < scene.Meshes.Count; m++)
        {
            var mesh = scene.Meshes[m];
            var pos = mesh.Mesh?.Positions;
            if (pos == null || pos.Length < 3) continue;
            var nw = FileWorld(scene, mesh.Node);
            for (int i = 0; i < pos.Length; i += 3)
            {
                var v = nw.Apply(new Vec3(pos[i], pos[i + 1], pos[i + 2]));
                float vx = (float)v.X * scale + translateX;
                float vy = (float)v.Y * scale + translateY;
                if (vx < minX) minX = vx;
                if (vx > maxX) maxX = vx;
                if (vy < minY) minY = vy;
                if (vy > maxY) maxY = vy;
                any = true;
            }
        }
        if (!any) return false;
        float cx = (minX + maxX) * 0.5f;
        float cy = (minY + maxY) * 0.5f;
        float maxR2 = 0f;
        for (int m = 0; m < scene.Meshes.Count; m++)
        {
            var mesh = scene.Meshes[m];
            var pos = mesh.Mesh?.Positions;
            if (pos == null || pos.Length < 3) continue;
            var nw = FileWorld(scene, mesh.Node);
            for (int i = 0; i < pos.Length; i += 3)
            {
                var v = nw.Apply(new Vec3(pos[i], pos[i + 1], pos[i + 2]));
                float dx = (float)v.X * scale + translateX - cx;
                float dy = (float)v.Y * scale + translateY - cy;
                float r2 = dx * dx + dy * dy;
                if (r2 > maxR2) maxR2 = r2;
            }
        }
        return TryFromNifBounds(minX, maxX, minY, maxY, MathF.Sqrt(maxR2), out footprint);
    }

    /// <summary>Resolves the footprint: prefers the skill's attack &lt;range&gt;, falling back to the NIF bounds.</summary>
    public static bool Resolve(SkillRegionRange range, EffectScene fallbackScene, float partScale, float translateX, float translateY,
        out RegionTelegraphFootprint footprint)
    {
        if (TryFromRange(range, out footprint)) return true;
        return TryFromEffectScene(fallbackScene, partScale, translateX, translateY, out footprint);
    }

    static Xform FileWorld(EffectScene sc, int i)
    {
        if (i < 0 || i >= sc.Nodes.Count) return Xform.Identity;
        var xf = sc.Nodes[i].Local;
        int p = sc.Nodes[i].Parent;
        int guard = 0;
        while (p >= 0 && p < sc.Nodes.Count && guard++ < 64)
        {
            xf = sc.Nodes[p].Local.Compose(xf);
            p = sc.Nodes[p].Parent;
        }
        return xf;
    }
}

/// <summary>
/// Detonation fill-ring timer for a region skill with a known start delay (<c>StartTick &gt; serverTick</c>, including
/// <c>SplashCastEffectStartDelay</c>). Fills 0% -&gt; 100% over <c>[spawnTick, startTick]</c> and clears immediately at
/// detonation (<see cref="OnDetonate"/>), cancel (<see cref="OnCancel"/>), or once the window completes.
/// Value type with zero heap allocations.
/// </summary>
public struct RegionTelegraphFill
{
    public uint SpawnTick;
    public uint StartTick;
    public uint DelayMs;
    public bool Active;
    public float Progress;

    /// <summary>Creates a fill tracker for a newly added region skill. Active only when the start delay window is positive.</summary>
    public static RegionTelegraphFill Start(uint serverTick, uint startTick, bool splashCastEffectStartDelay)
    {
        // Signed difference handles uint tick wraparound cleanly; a positive window means startTick is in the future.
        int diff = unchecked((int)(startTick - serverTick));
        if (diff <= 0)
            return new RegionTelegraphFill { Active = false, Progress = -1f };
        // Both StartTick > serverTick and SplashCastEffectStartDelay with StartTick > serverTick share this window.
        _ = splashCastEffectStartDelay;
        return new RegionTelegraphFill
        {
            SpawnTick = serverTick,
            StartTick = startTick,
            DelayMs = (uint)diff,
            Active = true,
            Progress = 0f,
        };
    }

    /// <summary>Advances the fill progress to <paramref name="nowTick"/> (in server-tick milliseconds). Returns -1 when inactive.</summary>
    public float Update(uint nowTick)
    {
        if (!Active || DelayMs == 0)
        {
            Progress = -1f;
            return -1f;
        }
        int elapsed = unchecked((int)(nowTick - SpawnTick));
        if (elapsed < 0) elapsed = 0;
        if ((uint)elapsed >= DelayMs)
        {
            Active = false;
            Progress = -1f;
            return -1f;
        }
        Progress = Math.Clamp((float)elapsed / DelayMs, 0f, 1f);
        return Progress;
    }

    /// <summary>Clears the fill ring immediately when the region skill detonates (PlayHitEffect / OnRegionSkillDamage).</summary>
    public void OnDetonate()
    {
        Active = false;
        Progress = -1f;
    }

    /// <summary>Clears the fill ring immediately when the region skill is cancelled or removed (OnRegionSkill Remove).</summary>
    public void OnCancel()
    {
        Active = false;
        Progress = -1f;
    }
}

/// <summary>Eligibility and colour extraction helpers for projected enemy AoE telegraphs.</summary>
public static class RegionTelegraphRules
{
    /// <summary>Default danger crimson-orange RGB when a telegraph NIF has only dark/achromatic material colours.</summary>
    public static readonly (float R, float G, float B) DefaultDangerRgb = (0.95f, 0.24f, 0.16f);

    /// <summary>
    /// A region skill is eligible for terrain-conforming projection only when the Experimental Combat option is ON,
    /// the owner is a hostile enemy (OwnerKind 6 boss or OwnerKind 5 hostile monster, never players or friendly NPCs),
    /// and its telegraph effect carries at least one <c>onGround</c> NIF part.
    /// </summary>
    public static bool ShouldProject(bool optionEnabled, bool isEnemyDanger, bool hasOnGroundNif) =>
        optionEnabled && isEnemyDanger && hasOnGroundNif;

    /// <summary>
    /// Picks the most saturated non-black emissive (or diffuse) RGB colour from an <see cref="EffectScene"/> so boss
    /// mechanic colours (e.g. cyan Blue Rook, purple/red/green/blue Black Bean, crimson Devorak) stay distinct before
    /// passing through <see cref="Ms2.Formats.Options.ReadabilityOptions.RemapDangerRgb"/>. Falls back to
    /// <see cref="DefaultDangerRgb"/> when all meshes are dark or grayscale.
    /// </summary>
    public static (float R, float G, float B) ExtractBaseRgb(EffectScene scene)
    {
        if (scene == null || scene.Meshes.Count == 0) return DefaultDangerRgb;
        float bestScore = 0f;
        float br = DefaultDangerRgb.R, bg = DefaultDangerRgb.G, bb = DefaultDangerRgb.B;
        for (int i = 0; i < scene.Meshes.Count; i++)
        {
            var m = scene.Meshes[i].Mesh;
            if (m == null) continue;
            Consider(m.Emissive, 1.0f, ref bestScore, ref br, ref bg, ref bb);
            Consider(m.Diffuse, 0.7f, ref bestScore, ref br, ref bg, ref bb);
        }
        return (br, bg, bb);

        static void Consider(float[] rgb, float weight, ref float bestScore, ref float br, ref float bg, ref float bb)
        {
            if (rgb == null || rgb.Length < 3) return;
            float r = MathF.Max(rgb[0], 0f), g = MathF.Max(rgb[1], 0f), b = MathF.Max(rgb[2], 0f);
            float max = MathF.Max(r, MathF.Max(g, b));
            float min = MathF.Min(r, MathF.Min(g, b));
            if (max < 0.08f) return;
            float chroma = max - min;
            if (chroma < 0.05f) return;   // ignore neutral white/grey tint meshes
            float score = chroma * weight * (0.4f + 0.6f * MathF.Min(max, 1f));
            if (score <= bestScore) return;
            bestScore = score;
            // Normalize peak channel to ~0.95 so dark emissives read crisply on terrain while preserving exact hue
            float scale = 0.95f / max;
            br = Math.Clamp(r * scale, 0f, 1f);
            bg = Math.Clamp(g * scale, 0f, 1f);
            bb = Math.Clamp(b * scale, 0f, 1f);
        }
    }
}
