using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

public static partial class EffectNif
{
    /// <summary>What <see cref="Build"/> reads of an entry on its first use, read by a worker: no engine object but the clip,
    /// which <see cref="Adopt"/> makes of the sampled tracks.</summary>
    public sealed class Ahead
    {
        internal NifSpec Spec;
        internal ModelData Md;
        internal ModelBuilder.ClipSamples Clip;
        internal int[] LodTags;
        internal bool Timed;
        internal ParticleScene Particles;
        /// <summary>The model's load warnings, for the main thread to push (<see cref="Adopt"/>).</summary>
        internal List<string> Warnings;
        /// <summary>The texture files the entry's meshes and particle systems load (key, pack, entry).</summary>
        public readonly List<(string Key, string Archive, string Entry)> Textures = new();
    }

    /// <summary>The lower-case entry of a part's nif file.</summary>
    public static string EntryOf(string filePath) => filePath.Replace('\\', '/').ToLowerInvariant();

    /// <summary>Whether <see cref="Build"/> of the entry reads no file (its model and its particle scene are kept). Main thread.</summary>
    public static bool Kept(PackSet packs, string entry) => NifCache.HasModel(packs, ModelKey(entry)) && NifCache.HasModel(packs, ParticlesKey(entry));

    /// <summary>The builder searches the effect archive, as <see cref="Build"/> makes it (main thread, before a worker looks its
    /// textures up).</summary>
    public static void SearchEffects(ModelBuilder builder)
    {
        if (!builder.TextureArchives.Contains(EffectArchive)) builder.TextureArchives = builder.TextureArchives.Append(EffectArchive).ToArray();
    }

    /// <summary>The entry read and parsed as <see cref="Build"/> does (no engine call: a worker runs it).</summary>
    public static Ahead ReadOff(ModelBuilder builder, PackSet packs, string entry)
    {
        var nif = GlowWeights.Load(builder.Spec, packs, EffectArchive, entry);
        var md = ModelData.Load(nif, started: true);
        var tags = ModelData.MeshEffLod(nif, md);
        var a = new Ahead
        {
            Spec = builder.Spec, Md = md, LodTags = tags.Any(t => t > 0) ? tags : null, Timed = EffectScene.ControllerTime(nif) > 1e-6,
            Clip = KfAnimation.FromControllers(nif, started: true) is { } kf ? ModelBuilder.SampleBones(kf, md) : null,
            Warnings = md.Warnings.Select(w => $"model {EffectArchive}/{entry}: {w}").ToList(),
            Particles = new ParticleScene { Scene = EffectScene.LoadParticlesOnly(nif, started: true) },
        };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        void Find(string dir)
        {
            foreach (var n in names)
                if (builder.FindTexture(n, false, dir) is { Entry: not null } at && ModelBuilder.TextureKey(at.Archive, at.Entry) is var key && keys.Add(key))
                    a.Textures.Add((key, at.Archive, at.Entry));
            names.Clear();
        }
        ModelBuilder.TextureNames(md, names);
        Find(ModelBuilder.EffectDir(entry));      // the model's names by the effect texture lookup (ModelBuilder.BuildEffect)
        if (a.Particles.Scene != null) Net.EffectPreload.TextureNames(a.Particles.Scene, names);
        Find(null);                               // the systems' by the builder's order (EffectInstance)
        return a;
    }

    /// <summary>Puts what a worker read of the entry into the model cache, unless a build did meanwhile (main thread).</summary>
    public static void Adopt(PackSet packs, string entry, Ahead a)
    {
        foreach (var w in a.Warnings) GD.PushWarning(w);
        a.Warnings.Clear();
        NifCache.Model(packs, ModelKey(entry), NifCache.CacheClass.DependTime, null, () => new Parts
        {
            Spec = a.Spec, Md = a.Md, Clip = a.Clip == null ? null : ClipCache.Build(a.Clip, a.Md), LodTags = a.LodTags, Timed = a.Timed,
        });
        NifCache.Model(packs, ParticlesKey(entry), NifCache.CacheClass.DependTime, null, () => a.Particles);
    }
}
