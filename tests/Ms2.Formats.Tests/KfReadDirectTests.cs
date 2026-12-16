using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="KfAnimation.ReadDirect"/> reads a kf sequence straight from the bytes instead of through the generic
/// <see cref="NifFile.Load"/> block parse. It must give what <see cref="KfAnimation.Load"/> gives for every kf in the model
/// archives of both data sets: the same name, duration, cycle and text keys, the same channels, alpha and flip curves
/// under the same keys in the same order, the same key bytes, and curves whose samples are bitwise the same at times
/// inside and outside the clip. A file it does not take (null) falls back to the generic path, so a null is never wrong,
/// only slower; the sweep counts them and every kf here is taken. Where the generic path throws, the direct reader must
/// not answer.
/// </summary>
[DataFixture]
public class KfReadDirectTests
{
    static readonly string[] Archives =
    {
        "Resource/Model/Character", "Resource/Model/Effect", "Resource/Model/Item", "Resource/Model/Map", "Resource/Model/Npc",
        "Resource/Model/Path", "Resource/Model/Textures",
    };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheDirectReadGivesTheGenericClipForEveryKf(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int files = 0, seqs = 0, notTaken = 0, genericThrows = 0;
        var diffs = new List<string>();
        foreach (var arch in Archives)
        {
            List<string> list;
            try { list = packs.List(arch).Where(e => e.EndsWith(".kf", StringComparison.OrdinalIgnoreCase)).ToList(); }
            catch (IOException) { continue; }
            foreach (var entry in list)
            {
                var b = packs.Read(arch, entry);
                files++;
                NifFile kf;
                try { kf = NifFile.Load(spec, b); }
                catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
                {
                    genericThrows++;
                    continue;
                }
                // the sequence picks Load makes: the default, each name as given, a name in other case, a name not there
                var names = kf.Blocks.Where(x => x.Type == "NiSequenceData").Select(x => kf.StrField(x, "Name")).ToList();
                var asks = new List<string> { null };
                if (names.Count > 1)
                {
                    asks.AddRange(names.Where(n => n != null));
                    asks.AddRange(names.Where(n => n != null && n.ToUpperInvariant() != n).Select(n => n.ToUpperInvariant()));
                    asks.Add("no such sequence");
                }
                foreach (var ask in asks)
                {
                    seqs++;
                    KfAnimation want;
                    try { want = KfAnimation.Load(kf, ask); }
                    catch (Exception e) when (e is NotSupportedException or ArgumentException or IndexOutOfRangeException
                                                  or InvalidCastException or InvalidOperationException or NullReferenceException)
                    {
                        genericThrows++;
                        if (KfAnimation.ReadDirect(spec, b, ask) != null) diffs.Add($"{arch} {entry} [{ask}]: generic throws {e.GetType().Name}, direct answers");
                        continue;
                    }
                    var got = KfAnimation.ReadDirect(spec, b, ask);
                    if (got == null) { notTaken++; if (diffs.Count < 40) diffs.Add($"{arch} {entry} [{ask}]: not taken"); continue; }
                    var d = Diff(want, got);
                    if (d != null && diffs.Count < 40) diffs.Add($"{arch} {entry} [{ask}]: {d}");
                }
            }
        }
        TestContext.Out.WriteLine($"{env}: {files} kf, {seqs} sequence reads, {notTaken} not taken, {genericThrows} generic throws");
        Assert.That(files, Is.GreaterThan(1000));
        Assert.That(diffs, Is.Empty);
    }

    /// <summary>
    /// The game shares a pc body's kfs read on demand by entry alone (the lower-case sequence name's), whatever case the
    /// caller gives the name in. That gives the same sequence only while no body kf holds two sequences whose names differ
    /// only in case: the pick is exact match first, then any case, so two such names would answer each case differently.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoBodyKfHasSequenceNamesDifferingOnlyInCase(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        const string arch = "Resource/Model/Character";
        int files = 0;
        var clashes = new List<string>();
        foreach (var entry in packs.List(arch))
        {
            if (!(entry.StartsWith("male/", StringComparison.Ordinal) || entry.StartsWith("female/", StringComparison.Ordinal))
                || !entry.EndsWith(".kf", StringComparison.OrdinalIgnoreCase)) continue;
            files++;
            var kf = NifFile.Load(spec, packs.Read(arch, entry));
            var names = kf.Blocks.Where(x => x.Type == "NiSequenceData").Select(x => kf.StrField(x, "Name")).Where(n => n != null).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count != names.Distinct(StringComparer.OrdinalIgnoreCase).Count()) clashes.Add($"{entry}: {string.Join(", ", names)}");
        }
        Assert.That(files, Is.GreaterThan(1000));
        Assert.That(clashes, Is.Empty);
    }

    static string Diff(KfAnimation a, KfAnimation b)
    {
        if (a.Name != b.Name) return $"name {a.Name} vs {b.Name}";
        if (Bits(a.Duration) != Bits(b.Duration)) return $"duration {a.Duration} vs {b.Duration}";
        if (a.Cycle != b.Cycle) return $"cycle {a.Cycle} vs {b.Cycle}";
        if (!a.TextKeys.Select(k => (Bits(k.time), k.text)).SequenceEqual(b.TextKeys.Select(k => (Bits(k.time), k.text)))) return "text keys";
        if (!a.Channels.Keys.SequenceEqual(b.Channels.Keys)) return "channel names";
        if (!a.MaterialAlpha.Keys.SequenceEqual(b.MaterialAlpha.Keys)) return "alpha names";
        if (!a.TextureFlip.Keys.SequenceEqual(b.TextureFlip.Keys)) return "flip names";
        var times = Times(a.Duration);
        foreach (var (node, ca) in a.Channels)
        {
            var cb = b.Channels[node];
            if (ca.KeyBytes != cb.KeyBytes) return $"{node} key bytes {ca.KeyBytes} vs {cb.KeyBytes}";
            if ((ca.T == null) != (cb.T == null) || (ca.R == null) != (cb.R == null) || (ca.S == null) != (cb.S == null)) return $"{node} parts";
            foreach (var t in times)
            {
                if (ca.T != null && !Same(ca.T(t), cb.T(t))) return $"{node} T at {t}";
                if (ca.R != null && !Same(ca.R(t), cb.R(t))) return $"{node} R at {t}";
                if (ca.S != null && Bits(ca.S(t)) != Bits(cb.S(t))) return $"{node} S at {t}";
            }
        }
        foreach (var (node, fa) in a.MaterialAlpha)
            foreach (var t in times) if (Bits(fa(t)) != Bits(b.MaterialAlpha[node](t))) return $"{node} alpha at {t}";
        foreach (var (key, fa) in a.TextureFlip)
            foreach (var t in times) if (Bits(fa(t)) != Bits(b.TextureFlip[key](t))) return $"{key} flip at {t}";
        if (a.TextureTransforms.Count != b.TextureTransforms.Count) return $"tt count {a.TextureTransforms.Count} vs {b.TextureTransforms.Count}";
        for (int i = 0; i < a.TextureTransforms.Count; i++)
        {
            var ta = a.TextureTransforms[i]; var tb = b.TextureTransforms[i];
            if (ta.Node != tb.Node || ta.ShaderMap != tb.ShaderMap || ta.Map != tb.Map || ta.Operation != tb.Operation || ta.Constant != tb.Constant)
                return $"tt[{i}] meta";
            foreach (var t in times) if (Bits(ta.Curve(t)) != Bits(tb.Curve(t))) return $"tt[{i}] {ta.Node} at {t}";
        }
        if (a.ParticleEmits.Count != b.ParticleEmits.Count) return $"emit count {a.ParticleEmits.Count} vs {b.ParticleEmits.Count}";
        for (int i = 0; i < a.ParticleEmits.Count; i++)
        {
            var ea = a.ParticleEmits[i]; var eb = b.ParticleEmits[i];
            if (ea.System != eb.System || ea.Emitter != eb.Emitter || ea.RatePosed != eb.RatePosed
                || Bits(ea.RateBegin) != Bits(eb.RateBegin) || Bits(ea.RateEnd) != Bits(eb.RateEnd)
                || (ea.Rate == null) != (eb.Rate == null) || !SameBool(ea.Active, eb.Active))
                return $"emit[{i}] {ea.System}/{ea.Emitter}";
            if (ea.Rate != null) foreach (var t in times) if (Bits(ea.Rate(t)) != Bits(eb.Rate(t))) return $"emit[{i}] rate at {t}";
        }
        if (a.ParticleForceActives.Count != b.ParticleForceActives.Count) return $"force count {a.ParticleForceActives.Count} vs {b.ParticleForceActives.Count}";
        for (int i = 0; i < a.ParticleForceActives.Count; i++)
        {
            var fa = a.ParticleForceActives[i]; var fb = b.ParticleForceActives[i];
            if (fa.System != fb.System || fa.Force != fb.Force || !SameBool(fa.Active, fb.Active)) return $"force[{i}] {fa.System}/{fa.Force}";
        }
        if (a.ParticleEmitterFloats.Count != b.ParticleEmitterFloats.Count) return $"emitFloat count {a.ParticleEmitterFloats.Count} vs {b.ParticleEmitterFloats.Count}";
        for (int i = 0; i < a.ParticleEmitterFloats.Count; i++)
        {
            var fa = a.ParticleEmitterFloats[i]; var fb = b.ParticleEmitterFloats[i];
            if (fa.System != fb.System || fa.Emitter != fb.Emitter || fa.Field != fb.Field) return $"emitFloat[{i}]";
            foreach (var t in times) if (Bits(fa.Curve(t)) != Bits(fb.Curve(t))) return $"emitFloat[{i}] at {t}";
        }
        return null;
    }

    static bool SameBool(BoolTrack a, BoolTrack b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a.Pose != b.Pose || a.KeyType != b.KeyType || a.Times.Length != b.Times.Length) return false;
        for (int i = 0; i < a.Times.Length; i++)
            if (Bits(a.Times[i]) != Bits(b.Times[i]) || a.Values[i] != b.Values[i]) return false;
        return true;
    }

    static double[] Times(double duration)
    {
        double d = duration > 0 ? duration : 1;
        var t = new List<double> { -1, -1e-4, 0, d, d + 1e-4, 1.5 * d, 100 };
        for (int i = 1; i < 53; i++) t.Add(d * i / 53);
        return t.ToArray();
    }

    static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);
    static bool Same(Vec3 a, Vec3 b) => Bits(a.X) == Bits(b.X) && Bits(a.Y) == Bits(b.Y) && Bits(a.Z) == Bits(b.Z);
    static bool Same(Quat a, Quat b) => Bits(a.W) == Bits(b.W) && Bits(a.X) == Bits(b.X) && Bits(a.Y) == Bits(b.Y) && Bits(a.Z) == Bits(b.Z);
}
