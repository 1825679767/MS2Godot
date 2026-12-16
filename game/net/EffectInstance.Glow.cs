using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// An effect's glow light under the path tracer (our own option, Settings.PtEffectGlow; Ms2.Formats.World.EffectGlow holds the
/// rule): a skill or attack effect (<see cref="GlowLights"/>, set by its spawner) registers as it enters the tree while
/// <see cref="Glowing"/> is on, and each traced frame the field's tracer driver asks what its glowing parts give off
/// (<see cref="EffectGlow.IGlowing.Sample"/>): its additive meshes and additive particle quads as they are drawn this frame,
/// each part's texture's mean emitted colour (GlowTexels.Emitted, read once per texture and pack set on a pool thread,
/// EffectGlow.EmissionCache; a part counts once its texture is read) times the part's colour and alpha, over the part's
/// surface. With the option off nothing registers and nothing here runs.
/// </summary>
public sealed partial class EffectInstance : EffectGlow.IGlowing
{
    /// <summary>The glowing effects in the field and their lights' pool (on while the tracer lights a field with the option on).</summary>
    internal static readonly EffectGlow.Registry<EffectInstance> Glowing = new();
    /// <summary>The field's pack set while <see cref="Glowing"/> is on: the textures' emission is read from it.</summary>
    internal static PackSet GlowPacks;
    /// <summary>The field driver's time stepping the glow lights, summed (Stopwatch ticks; the GPU census reads it).</summary>
    internal static long GlowTicks;
    /// <summary>The tracer's other lights at the last step (sun, light copies and lamps on, own light; the GPU census prints it).</summary>
    internal static int GlowOthers;
    /// <summary>A measure's switch (the GPU census's A/B windows, the glow check's perf windows): the most lights shown
    /// (every step still samples; 0 hides them all).</summary>
    internal static int GlowLightsMax = EffectGlow.Cap;
    /// <summary>A measure's switch: whether the glow lights cast traced shadows (set before the pool's nodes are made; the
    /// glow check's perf windows set the made ones too).</summary>
    internal static bool GlowShadows = true;

    /// <summary>A skill or attack effect: it may light its surroundings under the path tracer (set before it enters the tree).</summary>
    public bool GlowLights;
    /// <summary>Its effect file has its own light part (type light): it gets no glow light, that light is already its own.</summary>
    public bool GlowOwnLight;

    int glowIndex = -1, glowId;
    int EffectGlow.IGlowing.GlowIndex { get => glowIndex; set => glowIndex = value; }
    int EffectGlow.IGlowing.GlowId { get => glowId; set => glowId = value; }
    bool EffectGlow.IGlowing.OwnLight => GlowOwnLight;

    /// <summary>Whether <paramref name="parts"/> (an effect file's parts) has a light part anywhere (the glow check scene's
    /// report; a play's own light is EffectGlow.OwnLight over the parts it plays).</summary>
    internal static bool LightPartIn(IReadOnlyList<EffectPart> parts)
    {
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].Type == "light" && parts[i].Light != null) return true;
        return false;
    }

    void GlowEnter()
    {
        if (GlowLights && Glowing.On) Glowing.Enter(this);
    }

    void GlowLeave()
    {
        if (glowIndex >= 0) Glowing.Leave(this);
    }

    /// <summary>A glowing part's emission: its texture's mean emitted radiance (linear rgb, null until read; read from
    /// <see cref="Packs"/>) and, for a mesh, its surface and the centre of that surface in its own space (field units; a
    /// mesh's triangles may sit far from its node's origin, and a skinned mesh's are in its skin frame). Shared by every
    /// effect drawing the same mesh or system.</summary>
    sealed class GlowPart
    {
        public EffectGlow.Emission Tex;
        public PackSet Packs;
        public string File;
        public bool Alpha;
        public float Area;
        public Vector3 Centre;
        // how the surface lies about its centre in mesh space (second moments by surface)
        public EffectGlow.Moments Own;
    }

    static readonly ConditionalWeakTable<object, GlowPart> glowParts = new();
    // the textures' emission per pack set (another data set in the same process reads its own)
    static readonly PackCache<EffectGlow.EmissionCache> glowTextures = new();
    static readonly EffectGlow.Emission GlowDark = new() { Value = new float[3] };
    // this effect's parts in meshes and systems order (null: not glowing); built at its first sample
    GlowPart[] glowMesh, glowSys;

    void GlowProfile()
    {
        glowMesh = new GlowPart[meshes.Count];
        for (int i = 0; i < meshes.Count; i++)
        {
            var ms = meshes[i];
            if (!ms.Add) continue;
            var m = ms.Def.Mesh;
            string file = m.Textures.TryGetValue(ms.BaseKey ?? "base", out var f) || ms.Def.Lent?.TryGetValue(ms.BaseKey ?? "base", out f) == true ? f : null;
            glowMesh[i] = PartOf(ms.Def, file, m.AlphaFlags, m);
        }
        glowSys = new GlowPart[systems.Count];
        for (int i = 0; i < systems.Count; i++)
        {
            var ps = systems[i];
            if (!ps.Def.Additive || ps.Def.MeshParticles || ps.Shading == null) continue;
            glowSys[i] = PartOf(ps.Def, ps.Def.Texture, ps.Def.AlphaFlags, null);
        }
    }

    GlowPart PartOf(object def, string file, int alphaFlags, ModelMesh mesh)
    {
        if (!glowParts.TryGetValue(def, out var p))
        {
            p = new GlowPart
            {
                File = string.IsNullOrEmpty(file) ? null : file,
                // a source blend of the source alpha (NiAlphaProperty's 6) weighs each texel by its alpha; a one-one blend adds the colour
                Alpha = ((alphaFlags >> 1) & 15) == 6,
            };
            if (mesh != null) p.Area = MeshArea(mesh, out p.Centre, out p.Own);
            glowParts.AddOrUpdate(def, p);
        }
        // read (again) when its pack set changed or its last read failed
        var packs = GlowPacks;
        if (p.Tex == null || p.Packs != packs || p.Tex.Failed) GlowTexture(p, packs);
        return p;
    }

    void GlowTexture(GlowPart p, PackSet packs)
    {
        p.Packs = packs;
        if (p.File == null || packs == null) { p.Tex = GlowDark; return; }
        var cache = glowTextures.GetValue(packs, static _ => new EffectGlow.EmissionCache());
        string file = p.File;
        bool alpha = p.Alpha;
        var builder = mb;
        if (cache.Get((alpha ? "a:" : "g:") + file.ToLowerInvariant(), out var tex))
            System.Threading.ThreadPool.QueueUserWorkItem(_ => tex.Fill(() =>
            {
                var (archive, entry) = builder.FindTexture(file);
                return archive != null ? GlowTexels.Emitted(packs.Read(archive, entry), alpha, 1f) : null;
            }));
        p.Tex = tex;
    }

    static float MeshArea(ModelMesh m, out Vector3 centre, out EffectGlow.Moments own)
    {
        centre = default;
        own = default;
        var p = m.Positions; var ix = m.Indices;
        if (p == null || ix == null) return 0f;
        double area = 0, cx = 0, cy = 0, cz = 0, xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
        for (int k = 0; k + 2 < ix.Length; k += 3)
        {
            int a = ix[k] * 3, b = ix[k + 1] * 3, c = ix[k + 2] * 3;
            if (a + 2 >= p.Length || b + 2 >= p.Length || c + 2 >= p.Length) continue;
            double ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
            double vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            double x = uy * vz - uz * vy, y = uz * vx - ux * vz, zc = ux * vy - uy * vx;
            double t = Math.Sqrt(x * x + y * y + zc * zc);
            area += t;
            double sx = p[a] + p[b] + p[c], sy = p[a + 1] + p[b + 1] + p[c + 1], sz = p[a + 2] + p[b + 2] + p[c + 2];
            cx += t * sx; cy += t * sy; cz += t * sz;
            // a triangle's second moment over its surface: (the corners' own plus their sum's) / 12
            xx += t * (p[a] * p[a] + p[b] * p[b] + p[c] * p[c] + sx * sx);
            yy += t * (p[a + 1] * p[a + 1] + p[b + 1] * p[b + 1] + p[c + 1] * p[c + 1] + sy * sy);
            zz += t * (p[a + 2] * p[a + 2] + p[b + 2] * p[b + 2] + p[c + 2] * p[c + 2] + sz * sz);
            xy += t * (p[a] * p[a + 1] + p[b] * p[b + 1] + p[c] * p[c + 1] + sx * sy);
            xz += t * (p[a] * p[a + 2] + p[b] * p[b + 2] + p[c] * p[c + 2] + sx * sz);
            yz += t * (p[a + 1] * p[a + 2] + p[b + 1] * p[b + 2] + p[c + 1] * p[c + 2] + sy * sz);
        }
        if (area > 0)
        {
            double mx = cx / (3 * area), my = cy / (3 * area), mz = cz / (3 * area), n = 12 * area;
            centre = new Vector3((float)mx, (float)my, (float)mz);
            own = new EffectGlow.Moments
            {
                XX = xx / n - mx * mx, YY = yy / n - my * my, ZZ = zz / n - mz * mz,
                XY = xy / n - mx * my, XZ = xz / n - mx * mz, YZ = yz / n - my * mz,
            };
        }
        return (float)(area * 0.5);
    }

    // second moments m turned and scaled by the basis b (b m b transposed)
    static EffectGlow.Moments Turned(EffectGlow.Moments m, Basis b)
    {
        Vector3 r0 = b.Row0, r1 = b.Row1, r2 = b.Row2;
        double Q(Vector3 u, Vector3 v) =>
            u.X * (m.XX * v.X + m.XY * v.Y + m.XZ * v.Z) + u.Y * (m.XY * v.X + m.YY * v.Y + m.YZ * v.Z) + u.Z * (m.XZ * v.X + m.YZ * v.Y + m.ZZ * v.Z);
        return new EffectGlow.Moments { XX = Q(r0, r0), YY = Q(r1, r1), ZZ = Q(r2, r2), XY = Q(r0, r1), XZ = Q(r0, r2), YZ = Q(r1, r2) };
    }

    // a colour coefficient (the client's gamma value) in linear light, as the traced shaders take the client's colours
    static float GlowLin(float c) => c <= 0f ? 0f : MathF.Pow(c, 2.2f);

    bool EffectGlow.IGlowing.Sample(out EffectGlow.Source s)
    {
        s = default;
        if (Finished || !inTree || !shown || Delay > 0) return false;
        float oa = Ms2.Formats.Options.EffectOpacityOptions.GlowScale(opacityGroup, Settings.PartyEffectOpacity, Settings.OtherEffectOpacity, Settings.KeepPartySupportZones);
        if (oa <= 0f) return false;
        if (glowMesh == null || glowMesh.Length != meshes.Count) GlowProfile();
        // sums in this effect's space (z, file space): power-weighted place, radiance times surface, surface
        var sums = new EffectGlow.Sums();
        for (int i = 0; i < glowMesh.Length; i++)
        {
            var gp = glowMesh[i];
            if (gp == null) continue;
            var ms = meshes[i];
            var e = gp.Tex.Value;
            if (e == null || !ms.Shown || ms.NotFinite || gp.Area <= 0f) continue;
            float a = ms.Ho != null ? ms.LastTint.W : ms.LastAlpha;
            if (!(a > 0f)) continue;
            var w = world[ms.Def.Node >= 0 && ms.Def.Node < world.Length ? ms.Def.Node : 0];
            double sq = w.Basis.Column0.LengthSquared(), surf = gp.Area * sq;
            double r = e[0] * GlowLin(ms.LastTint.X) * a, g = e[1] * GlowLin(ms.LastTint.Y) * a, b = e[2] * GlowLin(ms.LastTint.Z) * a;
            // a skinned mesh is drawn at its node's world times its skin frame (Place; one on moving bones at its held pose)
            var place = ms.HasSkinFrame ? w * ms.SkinFrame : w;
            var o = place * gp.Centre;
            sums.Add(o.X, o.Y, o.Z, r, g, b, surf, Turned(gp.Own, place.Basis));
        }
        for (int j = 0; j < glowSys.Length; j++)
        {
            var gp = glowSys[j];
            if (gp == null) continue;
            var ps = systems[j];
            var e = gp.Tex.Value;
            if (e == null || ps.Count == 0 || !ps.Shown || ps.Refused) continue;
            var sm = ps.Shading;
            float a = sm.Ho != null ? sm.LastTint.W : sm.LastAlpha;
            if (!(a > 0f)) continue;
            var d = ps.Def;
            int node = d.Node >= 0 && d.Node < world.Length ? d.Node : -1;
            float psScale = node >= 0 ? world[node].Basis.Column0.Length() : 1f;
            bool sizeKeys = d.SizeKeys.Length > 0, colorKeys = d.ColorKeys.Length > 0, growShrink = d.GrowTime > 0 || d.ShrinkTime > 0;
            int step = EffectGlow.ParticleStep(ps.Count);
            for (int i = 0; i < ps.Count; i += step)
            {
                float n = ps.Life[i] > 0 ? ps.Age[i] / ps.Life[i] : 1f;
                float size = ps.Size[i] * psScale;
                if (sizeKeys) size *= (float)Lerp(d.SizeKeys, n);
                if (growShrink) size *= ParticleSize.GrowShrink(0, ps.Age[i], ps.Life[i], (float)d.GrowTime, (float)d.ShrinkTime, d.GrowGeneration, d.ShrinkGeneration);
                float cr = 1f, cg = 1f, cb = 1f, ca = 1f;
                if (colorKeys) ColorAt(d.ColorKeys, n, out cr, out cg, out cb, out ca);
                float k = ca * a;
                if (!(k > 0f) || !(size != 0f)) continue;
                // the quad spans twice the size a side; the sample stands for the particles up to the next one
                double surf = 4.0 * size * size * EffectGlow.ParticleShare(ps.Count, i, step);
                var o = ps.Pos[i];
                // a quad of half side size lies size squared times two thirds about its centre, facing any way
                sums.Add(o.X, o.Y, o.Z, e[0] * GlowLin(cr * sm.LastTint.X) * k, e[1] * GlowLin(cg * sm.LastTint.Y) * k, e[2] * GlowLin(cb * sm.LastTint.Z) * k, surf,
                    EffectGlow.Moments.Round(2.0 / 3.0 * size * size));
            }
        }
        if (!sums.Result(out var c, out float er, out float eg, out float eb, out double area, out double length, out double width)) return false;
        var zg = z.GlobalTransform;
        double zs = zg.Basis.Column0.LengthSquared();
        var at = zg * new Vector3((float)c.X, (float)c.Y, (float)c.Z);
        if (!at.IsFinite() || !(zs > 0)) return false;
        double total = area * zs;
        s = new EffectGlow.Source
        {
            At = new Vec3(at.X, at.Y, at.Z),
            R = er * oa, G = eg * oa, B = eb * oa,
            Surface = total,
            Size = (float)(0.5 * Math.Sqrt(total)),
            Length = length * Math.Sqrt(zs),
            Width = width * Math.Sqrt(zs),
        };
        return true;
    }
}
