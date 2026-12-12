using System;
using System.Collections.Concurrent;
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
/// each part's texture's mean emitted colour (GlowTexels.Emitted, read once per texture on a pool thread; a part counts once
/// its texture is read) times the part's colour and alpha, over the part's surface. With the option off nothing registers and
/// nothing here runs.
/// </summary>
public sealed partial class EffectInstance : EffectGlow.IGlowing
{
    /// <summary>The glowing effects in the field and their lights' pool (on while the tracer lights a field with the option on).</summary>
    internal static readonly EffectGlow.Registry<EffectInstance> Glowing = new();
    /// <summary>The field's pack set while <see cref="Glowing"/> is on: the textures' emission is read from it.</summary>
    internal static PackSet GlowPacks;
    /// <summary>The field driver's time stepping the glow lights, summed (Stopwatch ticks; the GPU census reads it).</summary>
    internal static long GlowTicks;
    /// <summary>A measure's switch (the GPU census's A/B windows): every step still samples, the lights stay hidden.</summary>
    internal static bool GlowLightsHidden;

    /// <summary>A skill or attack effect: it may light its surroundings under the path tracer (set before it enters the tree).</summary>
    public bool GlowLights;
    /// <summary>Its effect file has its own light part (type light): it gets no glow light, that light is already its own.</summary>
    public bool GlowOwnLight;

    int glowIndex = -1, glowId;
    int EffectGlow.IGlowing.GlowIndex { get => glowIndex; set => glowIndex = value; }
    int EffectGlow.IGlowing.GlowId { get => glowId; set => glowId = value; }
    bool EffectGlow.IGlowing.OwnLight => GlowOwnLight;

    /// <summary>Whether <paramref name="parts"/> (an effect file's parts) has a light part.</summary>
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

    /// <summary>A glowing part's emission: its texture's mean emitted radiance (linear rgb, null until read) and, for a mesh,
    /// its surface and the centre of that surface in its own space (field units; a mesh's triangles may sit far from its
    /// node's origin, and a skinned mesh's are in its skin frame). Shared by every effect drawing the same mesh or system.</summary>
    sealed class GlowPart
    {
        public volatile float[] Emit;
        public float Area;
        public Vector3 Centre;
    }

    static readonly ConditionalWeakTable<object, GlowPart> glowParts = new();
    static readonly ConcurrentDictionary<string, float[]> glowTextures = new();
    static readonly float[] GlowDark = new float[3];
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
        if (glowParts.TryGetValue(def, out var p)) return p;
        p = new GlowPart();
        if (mesh != null) p.Area = MeshArea(mesh, out p.Centre);
        // a source blend of the source alpha (NiAlphaProperty's 6) weighs each texel by its alpha; a one-one blend adds the colour
        bool alpha = ((alphaFlags >> 1) & 15) == 6;
        string key = string.IsNullOrEmpty(file) ? null : (alpha ? "a:" : "g:") + file.ToLowerInvariant();
        var packs = GlowPacks;
        if (key == null || packs == null) p.Emit = GlowDark;
        else if (glowTextures.TryGetValue(key, out var hit)) p.Emit = hit;
        else
        {
            var builder = mb;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                float[] e = GlowDark;
                try
                {
                    var (archive, entry) = builder.FindTexture(file);
                    if (archive != null) e = GlowTexels.Emitted(packs.Read(archive, entry), alpha, 1f) ?? GlowDark;
                }
                catch (Exception) { }   // an unreadable texture: the part stays dark
                glowTextures[key] = e;
                p.Emit = e;
            });
        }
        glowParts.AddOrUpdate(def, p);
        return p;
    }

    static float MeshArea(ModelMesh m, out Vector3 centre)
    {
        centre = default;
        var p = m.Positions; var ix = m.Indices;
        if (p == null || ix == null) return 0f;
        double area = 0, cx = 0, cy = 0, cz = 0;
        for (int k = 0; k + 2 < ix.Length; k += 3)
        {
            int a = ix[k] * 3, b = ix[k + 1] * 3, c = ix[k + 2] * 3;
            if (a + 2 >= p.Length || b + 2 >= p.Length || c + 2 >= p.Length) continue;
            double ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
            double vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            double x = uy * vz - uz * vy, y = uz * vx - ux * vz, zc = ux * vy - uy * vx;
            double t = Math.Sqrt(x * x + y * y + zc * zc);
            area += t;
            cx += t * (p[a] + p[b] + p[c]); cy += t * (p[a + 1] + p[b + 1] + p[c + 1]); cz += t * (p[a + 2] + p[b + 2] + p[c + 2]);
        }
        if (area > 0) centre = new Vector3((float)(cx / (3 * area)), (float)(cy / (3 * area)), (float)(cz / (3 * area)));
        return (float)(area * 0.5);
    }

    // a colour coefficient (the client's gamma value) in linear light, as the traced shaders take the client's colours
    static float GlowLin(float c) => c <= 0f ? 0f : MathF.Pow(c, 2.2f);

    /// <summary>The most particles of one system sampled per frame (evenly spread, each standing for its share).</summary>
    const int GlowParticleSamples = 32;

    bool EffectGlow.IGlowing.Sample(out EffectGlow.Source s)
    {
        s = default;
        if (Finished || !inTree || !shown || Delay > 0) return false;
        if (glowMesh == null || glowMesh.Length != meshes.Count) GlowProfile();
        // sums in this effect's space (z, file space): power-weighted place, radiance times surface, surface
        double px = 0, py = 0, pz = 0, pw = 0, er = 0, eg = 0, eb = 0, area = 0;
        for (int i = 0; i < glowMesh.Length; i++)
        {
            var gp = glowMesh[i];
            if (gp == null) continue;
            var ms = meshes[i];
            var e = gp.Emit;
            if (e == null || !ms.Shown || ms.NotFinite || gp.Area <= 0f) continue;
            float a = ms.Ho != null ? ms.LastTint.W : ms.LastAlpha;
            if (!(a > 0f)) continue;
            var w = world[ms.Def.Node >= 0 && ms.Def.Node < world.Length ? ms.Def.Node : 0];
            double sq = w.Basis.Column0.LengthSquared(), surf = gp.Area * sq;
            double r = e[0] * GlowLin(ms.LastTint.X) * a, g = e[1] * GlowLin(ms.LastTint.Y) * a, b = e[2] * GlowLin(ms.LastTint.Z) * a;
            // a skinned mesh is drawn at its node's world times its skin frame (Place; one on moving bones at its held pose)
            Add(ms.HasSkinFrame ? w * (ms.SkinFrame * gp.Centre) : w * gp.Centre, r, g, b, surf);
        }
        for (int j = 0; j < glowSys.Length; j++)
        {
            var gp = glowSys[j];
            if (gp == null) continue;
            var ps = systems[j];
            var e = gp.Emit;
            if (e == null || ps.Count == 0 || !ps.Shown || ps.Refused) continue;
            var sm = ps.Shading;
            float a = sm.Ho != null ? sm.LastTint.W : sm.LastAlpha;
            if (!(a > 0f)) continue;
            var d = ps.Def;
            int node = d.Node >= 0 && d.Node < world.Length ? d.Node : -1;
            float psScale = node >= 0 ? world[node].Basis.Column0.Length() : 1f;
            bool sizeKeys = d.SizeKeys.Length > 0, colorKeys = d.ColorKeys.Length > 0, growShrink = d.GrowTime > 0 || d.ShrinkTime > 0;
            int step = Math.Max(1, ps.Count / GlowParticleSamples);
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
                double surf = 4.0 * size * size * step;   // the quad spans twice the size a side
                Add(ps.Pos[i], e[0] * GlowLin(cr * sm.LastTint.X) * k, e[1] * GlowLin(cg * sm.LastTint.Y) * k, e[2] * GlowLin(cb * sm.LastTint.Z) * k, surf);
            }
        }
        if (!(pw > 0) || !(area > 0)) return false;
        var zg = z.GlobalTransform;
        double zs = zg.Basis.Column0.LengthSquared();
        var at = zg * new Vector3((float)(px / pw), (float)(py / pw), (float)(pz / pw));
        if (!at.IsFinite() || !(zs > 0)) return false;
        double total = area * zs;
        s = new EffectGlow.Source
        {
            At = new Vec3(at.X, at.Y, at.Z),
            R = (float)(er / area), G = (float)(eg / area), B = (float)(eb / area),
            Surface = total,
            Size = (float)(0.5 * Math.Sqrt(total)),
        };
        return true;

        void Add(Vector3 o, double r, double g, double b, double surf)
        {
            if (!(surf > 0) || !o.IsFinite()) return;
            double pow = Math.Max(r, Math.Max(g, b)) * surf;
            if (!(pow > 0)) return;
            px += o.X * pow; py += o.Y * pow; pz += o.Z * pow; pw += pow;
            er += r * surf; eg += g * surf; eb += b * surf; area += surf;
        }
    }
}
