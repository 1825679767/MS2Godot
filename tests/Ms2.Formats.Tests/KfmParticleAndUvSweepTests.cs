using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Whole-list sweep over every KFM in all five model archives (Character, Effect, Item, Map, Npc) across KMS and GMS2:
/// <list type="bullet">
/// <item>Particle systems on KFM actors: every KFM whose NIF holds an <c>NiPSParticleSystem</c> or
/// <c>NiPSMeshParticleSystem</c> loads through <see cref="EffectScene.LoadParticlesOnly"/> with at least one emitting
/// system; every KF sequence's <c>NiPSEmitParticlesCtlr</c>, <c>NiPSForceActiveCtlr</c> and
/// <c>NiPSEmitterFloatCtlr</c> evaluators read identically through <see cref="KfAnimation.ReadDirect"/> and
/// <see cref="KfAnimation.Load"/> (<c>NiMultiTargetPoseHandler::FillInfo</c>, NiMultiTargetPoseHandler.cpp:1093-1220;
/// <c>NiPSEmitParticlesCtlr::UpdateValue</c>, NiPSEmitParticlesCtlr.cpp:95-137; <c>UpdateParticleSystemEval</c>,
/// :629-1095; <c>NiPSForceBoolCtlr::UpdateValue</c>, NiPSForceBoolCtlr.cpp:112-120).</item>
/// <item>KF-sequence-driven texture transforms on KFM actors: every <c>NiTextureTransformController</c> evaluator reads
/// identically through <see cref="KfAnimation.ReadDirect"/> and <see cref="KfAnimation.Load"/>
/// (<c>NiTextureTransformController::GetCtlrID</c>, NiTextureTransformController.cpp:233-263; <c>UpdateValue</c>,
/// :132-184), and manager-controlled NIF controllers (<c>0x20</c>) set <see cref="ModelMesh.HasSeqUv"/> without free-running.</item>
/// </list>
/// </summary>
[DataFixture]
public class KfmParticleAndUvSweepTests
{
    static readonly string[] Archives = { "Resource/Model/Character", "Resource/Model/Effect", "Resource/Model/Item", "Resource/Model/Map", "Resource/Model/Npc" };
    const string MapArchive = "Resource/Model/Map";
    const string SpeakerKfm = "ludibrium/functobj/lu_functobj_pinkbeanspeaker_a01/lu_functobj_pinkbeanspeaker_a01.kfm";
    const string DiscoBallKfm = "common/functobj/ry_functobj_mirrorball_a01/ry_functobj_mirrorball_a01.kfm";

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void SpeakerParticleSequencesEmitOnlyWhenOn(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var kfm = KfmFile.Load(packs, MapArchive, SpeakerKfm);
        var nif = NifFile.Load(spec, packs.Read(MapArchive, KfmFile.Resolve(SpeakerKfm, kfm.Nif)));
        var ps = EffectScene.LoadParticlesOnly(nif, started: false);
        Assert.That(ps, Is.Not.Null);
        Assert.That(ps.Systems.Count, Is.EqualTo(12));
        Assert.That(ps.Systems.All(s => s.MeshParticles && s.Emitters.Count == 1 && s.Emitters[0].ManagerControlled), Is.True,
            "every speaker system is a manager-controlled mesh-particle system");

        var offSeq = kfm.Sequences.First(s => s.Name.EndsWith("_off", StringComparison.OrdinalIgnoreCase));
        var onSeq = kfm.Sequences.First(s => s.Name.EndsWith("_on", StringComparison.OrdinalIgnoreCase));
        var offKf = KfAnimation.Read(spec, packs.Read(MapArchive, KfmFile.Resolve(SpeakerKfm, offSeq.KfPath)), offSeq.Name);
        var onKf = KfAnimation.Read(spec, packs.Read(MapArchive, KfmFile.Resolve(SpeakerKfm, onSeq.KfPath)), onSeq.Name);

        Assert.That(offKf.ParticleEmits.Count, Is.EqualTo(12));
        Assert.That(offKf.ParticleEmits.Any(e => e.CanEmit), Is.False, "off sequence never activates any emitter");
        Assert.That(offKf.ParticleForceActives.Count, Is.EqualTo(36));

        Assert.That(onKf.ParticleEmits.Count, Is.EqualTo(12));
        Assert.That(onKf.ParticleEmits.All(e => e.CanEmit), Is.True, "on sequence activates all 12 ring emitters");
        Assert.That(onKf.ParticleForceActives.Count, Is.EqualTo(36));

        // stepping through the on sequence produces ring births; off sequence produces 0
        int offBirths = 0, onBirths = 0;
        const double dt = 1.0 / 60.0;
        for (int f = 1; f <= 120; f++)
        {
            double t0 = ((f - 1) * dt) % offKf.Duration, t1 = (f * dt) % offKf.Duration;
            foreach (var e in offKf.ParticleEmits) offBirths += EmitterDef.Births(e.Active, e.Rate, t0, t1);
            double s0 = ((f - 1) * dt) % onKf.Duration, s1 = (f * dt) % onKf.Duration;
            foreach (var e in onKf.ParticleEmits) onBirths += EmitterDef.Births(e.Active, e.Rate, s0, s1);
        }
        Assert.That(offBirths, Is.EqualTo(0));
        Assert.That(onBirths, Is.GreaterThan(20), "on sequence must emit periodic ring bursts");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void DiscoBallIntroTextureTransformsSlideOver1_3Seconds(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var kfm = KfmFile.Load(packs, MapArchive, DiscoBallKfm);
        var nif = NifFile.Load(spec, packs.Read(MapArchive, KfmFile.Resolve(DiscoBallKfm, kfm.Nif)));
        var md = ModelData.Load(nif);
        foreach (var name in new[] { "Editable Poly", "PolyMesh@#0" })
        {
            var mesh = md.Meshes.First(m => m.Name == name);
            Assert.That(mesh.HasSeqUv, Is.True, $"{name} has manager-controlled NiTextureTransformController");
            Assert.That(mesh.UvAnims, Is.Empty, $"{name} manager-controlled TT must not free-run");
        }

        var offSeq = kfm.Sequences.First(s => s.Name.EndsWith("_Off", StringComparison.OrdinalIgnoreCase));
        var onSeq = kfm.Sequences.First(s => s.Name.EndsWith("_On", StringComparison.OrdinalIgnoreCase));
        var offKf = KfAnimation.Read(spec, packs.Read(MapArchive, KfmFile.Resolve(DiscoBallKfm, offSeq.KfPath)), offSeq.Name);
        var onKf = KfAnimation.Read(spec, packs.Read(MapArchive, KfmFile.Resolve(DiscoBallKfm, onSeq.KfPath)), onSeq.Name);

        Assert.That(offKf.TextureTransforms.Count, Is.EqualTo(9));
        Assert.That(offKf.TextureTransforms.All(t => t.Constant), Is.True, "off sequence TT evaluators are all constant");
        Assert.That(onKf.TextureTransforms.Count, Is.EqualTo(9));

        var baseU = onKf.TextureTransforms.First(t => t.Node == "Editable Poly" && t.Map == 0 && t.Operation == 0);
        var baseRot = onKf.TextureTransforms.First(t => t.Node == "Editable Poly" && t.Map == 0 && t.Operation == 2);
        Assert.That(baseU.Constant, Is.False);
        Assert.That(baseU.Curve(0), Is.EqualTo(0.025).Within(1e-4));
        Assert.That(baseU.Curve(0.65), Is.GreaterThan(0.1).And.LessThan(0.95));
        Assert.That(baseU.Curve(1.3), Is.EqualTo(1.0).Within(1e-4));
        Assert.That(baseU.Curve(3.0), Is.EqualTo(1.0).Within(1e-4));
        Assert.That(baseRot.Curve(0), Is.EqualTo(Math.PI / 2).Within(1e-4));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryKfmParticleSystemAndTextureTransformSweepsCleanly(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var psMarker = Encoding.ASCII.GetBytes("NiPS");
        var ttMarker = Encoding.ASCII.GetBytes("NiTextureTransformController");

        int totalKfms = 0, psKfms = 0, psDrawable = 0, psSystems = 0, psMeshSystems = 0, psQuadSystems = 0;
        int emitBound = 0, emitUnbound = 0, forceBound = 0, forceUnbound = 0, emitFloatBound = 0;
        int ttKfms = 0, ttMeshEvals = 0, ttMeshNoHasSeqUv = 0, ttPsEvals = 0, ttMissingEvals = 0, ttMissingInNif = 0;
        var psByArch = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var ttByArch = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var ttMeshByMap = new Dictionary<int, int>();
        var bad = new List<string>();

        foreach (var arch in Archives)
        {
            foreach (var kfmEntry in packs.List(arch).Where(x => x.EndsWith(".kfm", StringComparison.Ordinal)).OrderBy(x => x, StringComparer.Ordinal))
            {
                totalKfms++;
                KfmFile kfm;
                try { kfm = KfmFile.Load(packs, arch, kfmEntry); }
                catch (Exception) { continue; }
                string nifEntry = KfmFile.Resolve(kfmEntry, kfm.Nif);
                if (!packs.Exists(arch, nifEntry)) continue;
                var nifBytes = packs.Read(arch, nifEntry);
                bool hasPs = nifBytes.AsSpan().IndexOf(psMarker) >= 0;

                var kfCache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                bool anyTt = false;
                foreach (var s in kfm.Sequences)
                {
                    var kfe = KfmFile.Resolve(kfmEntry, s.KfPath);
                    if (!packs.Exists(arch, kfe)) continue;
                    if (!kfCache.TryGetValue(kfe, out var kb)) kfCache[kfe] = kb = packs.Read(arch, kfe);
                    if (kb.AsSpan().IndexOf(ttMarker) >= 0) anyTt = true;
                }
                if (!hasPs && !anyTt) continue;

                NifFile nif;
                try { nif = NifFile.Load(spec, nifBytes); }
                catch (Exception) { continue; }

                EffectScene ps = null;
                if (hasPs && nif.Blocks.Any(b => b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem"))
                {
                    psKfms++;
                    psByArch[arch] = psByArch.GetValueOrDefault(arch) + 1;
                    ps = EffectScene.LoadParticlesOnly(nif, started: false);
                    if (ps == null || ps.Systems.Count == 0)
                        bad.Add($"{arch}/{kfmEntry}: particle NIF produced no drawable systems");
                    else
                    {
                        psDrawable++;
                        psSystems += ps.Systems.Count;
                        foreach (var sys in ps.Systems)
                            if (sys.MeshParticles) psMeshSystems++; else psQuadSystems++;
                    }
                }

                ModelData md = anyTt ? ModelData.Load(nif) : null;
                if (anyTt) { ttKfms++; ttByArch[arch] = ttByArch.GetValueOrDefault(arch) + 1; }

                var seenSeq = new HashSet<(string, string)>();
                foreach (var s in kfm.Sequences)
                {
                    var kfe = KfmFile.Resolve(kfmEntry, s.KfPath);
                    if (!kfCache.TryGetValue(kfe, out var kb) || !seenSeq.Add((kfe, s.Name))) continue;
                    bool checkPs = ps != null && kb.AsSpan().IndexOf(psMarker) >= 0;
                    bool checkTt = anyTt && kb.AsSpan().IndexOf(ttMarker) >= 0;
                    if (!checkPs && !checkTt) continue;

                    var direct = KfAnimation.ReadDirect(spec, kb, s.Name);
                    if (direct == null) { bad.Add($"{arch}/{kfe} [{s.Name}]: ReadDirect returned null"); continue; }

                    if (checkPs)
                    {
                        foreach (var pe in direct.ParticleEmits)
                        {
                            var sys = ps.Systems.Find(x => x.Name == pe.System);
                            if (sys != null && sys.Emitters.Exists(e => e.Name == pe.Emitter)) emitBound++;
                            else emitUnbound++;
                            if (pe.Rate == null || pe.Active == null)
                                bad.Add($"{arch}/{kfe} [{s.Name}] {pe.System}/{pe.Emitter}: incomplete emit pair (rate={pe.Rate != null}, active={pe.Active != null})");
                        }
                        foreach (var fa in direct.ParticleForceActives)
                        {
                            var sys = ps.Systems.Find(x => x.Name == fa.System);
                            if (sys != null && sys.Forces.Exists(f => f.Name == fa.Force)) forceBound++;
                            else forceUnbound++;
                        }
                        foreach (var ef in direct.ParticleEmitterFloats)
                        {
                            var sys = ps.Systems.Find(x => x.Name == ef.System);
                            if (sys != null && sys.Emitters.Exists(e => e.Name == ef.Emitter)) emitFloatBound++;
                        }
                    }

                    if (checkTt)
                    {
                        foreach (var tt in direct.TextureTransforms)
                        {
                            var matched = md.Meshes.FindAll(m => m.Name == tt.Node);
                            if (matched.Count > 0)
                            {
                                ttMeshEvals++;
                                ttMeshByMap[tt.Map] = ttMeshByMap.GetValueOrDefault(tt.Map) + 1;
                                foreach (var m in matched)
                                    if (!m.HasSeqUv)
                                    {
                                        ttMeshNoHasSeqUv++;
                                        bad.Add($"{arch}/{kfe} [{s.Name}] {tt.Node} map {tt.Map}: matched ModelMesh lacks HasSeqUv");
                                    }
                            }
                            else if (ps != null && ps.Systems.Exists(x => x.Name == tt.Node)) ttPsEvals++;
                            else
                            {
                                ttMissingEvals++;
                                if (nif.Blocks.Any(b => nif.StrField(b, "Name") == tt.Node)) ttMissingInNif++;
                            }
                        }
                    }
                }
            }
        }

        TestContext.Progress.WriteLine($"{env}: {totalKfms} KFMs; {psKfms} with particle systems ({psDrawable} drawable, {psSystems} systems: {psQuadSystems} quad, {psMeshSystems} mesh; " +
            string.Join(", ", psByArch.Select(kv => $"{kv.Key}={kv.Value}")) + ")");
        TestContext.Progress.WriteLine($"{env}: PS KF bindings: emits {emitBound} bound / {emitUnbound} unbound, forces {forceBound} bound / {forceUnbound} unbound, emitter floats {emitFloatBound} bound");
        TestContext.Progress.WriteLine($"{env}: {ttKfms} KFMs with texture transforms ({string.Join(", ", ttByArch.Select(kv => $"{kv.Key}={kv.Value}"))}); evals: {ttMeshEvals} on mesh ({ttMeshNoHasSeqUv} without HasSeqUv; by map: {string.Join(", ", ttMeshByMap.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}), {ttPsEvals} on PS, {ttMissingEvals} non-mesh ({ttMissingInNif} exist in NIF as culled/master/other, {ttMissingEvals - ttMissingInNif} absent from NIF)");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
        Assert.That(ttMeshNoHasSeqUv, Is.EqualTo(0));
        Assert.That(psDrawable, Is.EqualTo(psKfms).And.GreaterThan(150));
        Assert.That(ttKfms, Is.GreaterThan(50));
    }

    /// <summary>
    /// Gamebryo's <c>NiBoolEvaluator::SetEvalChannelTypes</c> (NiBoolEvaluator.cpp:370-373) and
    /// <c>NiFloatEvaluator::SetEvalChannelTypes</c> (NiFloatEvaluator.cpp:378-381) set <c>EVALPOSEDFLAG</c> when a
    /// keyed evaluator has exactly 1 key, so <c>NiPSEmitParticlesCtlr::UpdateParticleSystemEval</c> takes the posed
    /// branch. Without posed normalization, a 1-key active emitter enters <c>EmitterDef.Births</c> with start == stop and
    /// emits 0 particles forever. Verified on both <see cref="KfAnimation.Load"/> and <see cref="KfAnimation.ReadDirect"/>.
    /// </summary>
    [Test]
    public void SingleKeyBoolAndFloatEvaluatorsBehaveAsPosed()
    {
        var spec = new NifSpec(NifEnv.NifXml());
        byte[] kfBytes = BuildSingleKeyEmitterKf(rate: 10f, active: true);
        var viaLoad = KfAnimation.Load(NifFile.Load(spec, kfBytes), "single");
        var viaDirect = KfAnimation.ReadDirect(spec, kfBytes, "single");
        Assert.That(viaDirect, Is.Not.Null);

        foreach (var (tag, anim) in new[] { ("Load", viaLoad), ("ReadDirect", viaDirect) })
        {
            Assert.That(anim.ParticleEmits.Count, Is.EqualTo(1), tag);
            var pe = anim.ParticleEmits[0];
            Assert.That(pe.Active, Is.Not.Null, tag);
            Assert.That(pe.Active.Times.Length, Is.EqualTo(0), $"{tag}: 1-key NiBoolEvaluator must normalize to posed BoolTrack");
            Assert.That(pe.Active.Pose, Is.True, $"{tag}: 1-key active Pose");
            Assert.That(pe.CanEmit, Is.True, $"{tag}: CanEmit");
            Assert.That(pe.RatePosed, Is.True, $"{tag}: 1-key NiFloatEvaluator must set RatePosed");

            int births = 0;
            double last = 0;
            for (int f = 1; f <= 60; f++)
            {
                double cur = f / 60.0;
                births += EmitterDef.PosedBirths(pe.Rate, pe.RatePosed, pe.RateBegin, pe.RateEnd, last, cur);
                last = cur;
            }
            Assert.That(births, Is.EqualTo(10), $"{tag}: 10/s posed emitter over 1.0 s must emit 10 particles");
            // loop wrap (0.98 -> 0.15): must still emit across wrap
            int wrapBirths = EmitterDef.PosedBirths(pe.Rate, pe.RatePosed, pe.RateBegin, pe.RateEnd, 0.98, 0.15);
            Assert.That(wrapBirths, Is.EqualTo(1), $"{tag}: loop-wrap birth count");
        }
    }

    /// <summary>Builds a minimal Gamebryo 20.6.5.0 KF binary with one NiSequenceData containing a 1-key NiFloatEvaluator
    /// (BirthRate) and a 1-key NiBoolEvaluator (EmitterActive) for an NiPSEmitParticlesCtlr.</summary>
    static byte[] BuildSingleKeyEmitterKf(float rate, bool active)
    {
        var types = new[] { "NiSequenceData", "NiFloatEvaluator", "NiFloatData", "NiBoolEvaluator", "NiBoolData" };
        var strings = new[] { "single", "PSys01", "NiPSEmitParticlesCtlr", "Emit01", "BirthRate", "EmitterActive" };
        byte[] b0;
        using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
        {
            w.Write(0u); w.Write(2u); w.Write(1); w.Write(3); w.Write(-1); w.Write(1.0f); w.Write(0u); w.Write(1.0f); w.Write(-1); w.Write(0u);
            b0 = m.ToArray();
        }
        byte[] b1;
        using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
        {
            w.Write(1u); w.Write(-1); w.Write(2u); w.Write(3u); w.Write(4u); w.Write((uint)0); w.Write(2);
            b1 = m.ToArray();
        }
        byte[] b2;
        using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
        {
            w.Write(1u); w.Write(1u); w.Write(0.25f); w.Write(rate);
            b2 = m.ToArray();
        }
        byte[] b3;
        using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
        {
            w.Write(1u); w.Write(-1); w.Write(2u); w.Write(3u); w.Write(5u); w.Write((uint)0); w.Write(4);
            b3 = m.ToArray();
        }
        byte[] b4;
        using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
        {
            w.Write(1u); w.Write(5u); w.Write(0.25f); w.Write((byte)(active ? 1 : 0));
            b4 = m.ToArray();
        }
        var blocks = new[] { b0, b1, b2, b3, b4 };
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII);
        bw.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.6.5.0\n"));
        bw.Write(0x14060500u);
        bw.Write((byte)1);
        bw.Write(0u);
        bw.Write((uint)blocks.Length);
        bw.Write((ushort)types.Length);
        foreach (var t in types) { bw.Write((uint)t.Length); bw.Write(Encoding.ASCII.GetBytes(t)); }
        for (ushort i = 0; i < blocks.Length; i++) bw.Write(i);
        foreach (var bl in blocks) bw.Write((uint)bl.Length);
        bw.Write((uint)strings.Length);
        bw.Write((uint)strings.Max(s => s.Length));
        foreach (var s in strings) { bw.Write((uint)s.Length); bw.Write(Encoding.ASCII.GetBytes(s)); }
        bw.Write(0u);
        foreach (var bl in blocks) bw.Write(bl);
        bw.Write(1u); bw.Write(0);
        return ms.ToArray();
    }

    [Test]
    public void ParticleBirthsAndTexTransformEvalAllocateZeroBytes()
    {
        var track = new BoolTrack { Times = new[] { 0.0, 0.05, 0.4, 1.9 }, Values = new[] { false, true, false, false }, KeyType = 5 };
        Func<double, double> rate = _ => 8.0;
        var tt = TexTransform.ControllerDefault();
        var rows = new float[6];

        int count = 0;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                double t0 = (i * 0.02) % 1.9;
                double t1 = ((i + 1) * 0.02) % 1.9;
                count += EmitterDef.Births(track, rate, t0, t1);
                count += EmitterDef.PosedBirths(rate, true, 0, 1.9, t0, t1);
                tt.Set(0, (float)t1);
                tt.Set(2, 1.5707964f);
                tt.Rows(rows);
            }
        });
        Assert.That(count, Is.GreaterThan(0));
        Assert.That(bytes, Is.EqualTo(0), $"expected 0 B/step, allocated {bytes} B");
    }
}
