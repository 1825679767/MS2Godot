using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// The engine's poses against the skeleton route's for the npc models (res://tests/native_pose_check.tscn; headless does, no
/// frame is drawn). For every MS2_NPOSE_STEP-th kfm (default 1, all) and each of its sequences: each palette entry the engine
/// gives at up to seven times of the clip against the bones composed here from <see cref="ModelBuilder.SampleChannel"/>'s
/// values, the clip's missing parts filled as <see cref="AnimBake"/> fills them. An error is how far it puts the entry's own
/// vertex box's corners from where they belong, taken against the model's size. Then the fades and loop modes on one model.
/// Quits with 0 when nothing is past the tolerance and the engine refused no clip the C# reader reads.
/// </summary>
public partial class NativePoseCheck : Node
{
    const string Archive = "Resource/Model/Npc";
    readonly ConcurrentBag<string> fails = new();
    long models, clips, poses, refused, skeletonParts, bytes, buildTicks, addTicks;
    readonly ConcurrentDictionary<string, int> reasons = new();
    readonly object gate = new();
    double worst, worstShare; string worstAt = "", worstShareAt = "";
    double worstBone; string worstBoneAt = "";

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails.OrderBy(x => x).Take(40)) GD.PrintErr("FAIL " + f);
        GD.Print(fails.IsEmpty ? "native poses: ALL OK" : $"native poses: {fails.Count} failed");
        GetTree().Quit(fails.IsEmpty ? 0 : 1);
    }

    static string Env(string name, string or) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : or;

    void Run()
    {
        Settings.NativeNpcPoses = true;
        if (!NativePoses.On) { fails.Add("this engine has no pose module"); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        int step = int.Parse(Env("MS2_NPOSE_STEP", "1"), CultureInfo.InvariantCulture);
        var kfms = packs.List(Archive).Where(e => e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)).Where((_, i) => i % step == 0).ToArray();
        var sw = Stopwatch.StartNew();
        Parallel.ForEach(kfms, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Env("MS2_NPOSE_THREADS", "8"), CultureInfo.InvariantCulture) }, e =>
        {
            try { Model(packs, spec, e); }
            catch (Exception x) { fails.Add($"{e}: {x}"); }
        });
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"native poses: {models} models of {kfms.Length} kfm, {clips} clips, {poses} poses in {sw.Elapsed.TotalSeconds:F0} s; {refused} models refused, {skeletonParts} with a part on the skeleton"));
        foreach (var r in reasons) GD.Print($"native poses: refused {r.Value} x {r.Key}");
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"native poses: largest error {worst:G4} units at {worstAt}"));
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"native poses: largest share of the model's size {worstShare:G4} at {worstShareAt}"));
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"native poses: of it by the bones themselves {worstBone:G4} units at {worstBoneAt}"));
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"native poses: a model made in {Ms(buildTicks) / Math.Max(1, models):F3} ms, a clip added in {Ms(addTicks) / Math.Max(1, clips):F3} ms (its bound too), {bytes / 1048576.0:F0} MB of clips"));
        Fades(packs, spec);
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    static List<(int Seq, string Name, byte[] Raw, KfAnimation Kf)> Read(PackSet packs, NifSpec spec, string kfmEntry, KfmFile kfm, ModelData md)
    {
        string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
        var l = new List<(int, string, byte[], KfAnimation)>();
        foreach (var seq in kfm.Sequences)
        {
            string entry = KfmFile.ResolveIn(folder, seq.KfPath);
            if (!packs.Exists(Archive, entry) || l.Any(c => c.Item1 == seq.Id)) continue;
            var raw = packs.Read(Archive, entry);
            try { l.Add((seq.Id, seq.Name, raw, KfAnimation.Read(spec, raw, seq.Name).On(md, kfm.Root))); }
            catch (Exception x) when (x is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { }
        }
        return l;
    }

    void Model(PackSet packs, NifSpec spec, string e)
    {
        var kfm = KfmFile.Load(packs, Archive, e);
        string nif = KfmFile.Resolve(e, kfm.Nif);
        if (!packs.Exists(Archive, nif)) return;
        var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
        long t0 = Stopwatch.GetTimestamp();
        var b = AnimBake.MakeLive(md, kfm.Root);
        Interlocked.Add(ref buildTicks, Stopwatch.GetTimestamp() - t0);
        Interlocked.Increment(ref models);
        if (b.Refused != null) { Interlocked.Increment(ref refused); reasons.AddOrUpdate(b.Refused.Split(':')[0], 1, (_, n) => n + 1); return; }
        if (b.PosesSkeleton) Interlocked.Increment(ref skeletonParts);
        var list = Read(packs, spec, e, kfm, md);
        t0 = Stopwatch.GetTimestamp();
        foreach (var (seq, name, raw, _) in list) b.AddClip(seq, raw, name, false);
        Interlocked.Add(ref addTicks, Stopwatch.GetTimestamp() - t0);
        int idle = kfm.ByName("Idle_A")?.Id ?? -1;
        b.FillFrom(idle, list.Select(c => c.Seq));
        Interlocked.Add(ref bytes, b.LiveBytes);
        foreach (var c in list) if (!b.TryClip(c.Seq, out _)) fails.Add($"{e} {c.Name}: the engine does not read it");
        Compare(b, md, list, idle, e);
        GC.KeepAlive(b);
    }

    unsafe void Compare(AnimBake b, ModelData md, List<(int Seq, string Name, byte[] Raw, KfAnimation Kf)> list, int idle, string at)
    {
        int nb = md.Bones.Count, ne = b.Entries.Count;
        var fill = new (Vector3 P, Quaternion Q, float S)[nb];
        for (int i = 0; i < nb; i++)
        {
            var rest = md.Bones[i].Rest;
            var x = ModelBuilder.ToGodot(rest.S == 0 ? rest with { S = 1 } : rest);
            fill[i] = (x.Origin, x.Basis.GetRotationQuaternion(), rest.S == 0 ? 0f : x.Basis.Scale.X);
        }
        var have = new bool[nb * 3];
        var bad = new bool[64];
        foreach (var c in list.OrderBy(c => c.Seq == idle ? 0 : 1))
            foreach (var (node, ch) in c.Kf.Channels)
            {
                int bone = md.BoneIndex(node);
                if (bone < 0) continue;
                var t = ModelBuilder.SampleChannel(c.Kf, md, ch, bone, 2, bad);
                if (t.Position != null && !have[bone * 3]) { have[bone * 3] = true; fill[bone].P = t.Position[0]; }
                if (t.Rotation != null && !have[bone * 3 + 1]) { have[bone * 3 + 1] = true; fill[bone].Q = t.Rotation[0]; }
                if (t.Scale != null && !have[bone * 3 + 2]) { have[bone * 3 + 2] = true; fill[bone].S = t.Scale[0].X; }
            }
        float size = 1f;
        for (int k = 0; k < b.PaletteCount; k++) if (b.EntryUsed[k]) size = Math.Max(size, (b.EntryMax[k] - b.EntryMin[k]).Length());
        var global = new Transform3D[nb];
        var done = new bool[nb];
        var pal = new float[ne * 8];
        var tracks = new ModelBuilder.ChannelKeys[nb];
        double worst0 = 0, bone0 = 0; string at0 = "", boneAt0 = "";
        var bones = new NativePoses.Pose[nb];
        foreach (var c in list)
        {
            if (!b.TryClip(c.Seq, out var clip)) continue;
            Interlocked.Increment(ref clips);
            int nfr = Math.Min(7, ModelBuilder.FrameCount(c.Kf));
            Array.Clear(tracks);
            foreach (var (node, ch) in c.Kf.Channels)
                if (md.BoneIndex(node) is >= 0 and var bone) tracks[bone] = ModelBuilder.SampleChannel(c.Kf, md, ch, bone, nfr, bad);
            var s = new NativePoses.State { Model = b.Live.Own.Pointer, Active = 1 };
            for (int f = 0; f < nfr; f++)
            {
                double time = c.Kf.Duration * f / (nfr - 1);
                s.Cur = new NativePoses.Playing { Clip = clip.Native, Phase = time, Rate = 1, Loop = AnimBake.LoopHold };
                NativePoses.PaletteOf(&s, 0, pal);
                Interlocked.Increment(ref poses);
                Array.Clear(done);
                Transform3D Global(int i)
                {
                    if (done[i]) return global[i];
                    var q = (tracks[i].Rotation?[f] ?? fill[i].Q).Normalized();
                    float sc = tracks[i].Scale?[f].X ?? fill[i].S;
                    var x = new Transform3D(new Basis(q).Scaled(new Vector3(sc, sc, sc)), tracks[i].Position?[f] ?? fill[i].P);
                    done[i] = true;
                    return global[i] = md.Bones[i].Parent is >= 0 and var p ? Global(p) * x : x;
                }
                NativePoses.Bones(&s, 0, bones);
                // the bones alone, each with the whole bind of its parts: what is left of an error is the bones', the rest
                // is a bind the palette cannot hold exactly (turned, moved and scaled evenly is all it has, as the bake's)
                for (int k = 0; k < b.PaletteCount; k++)
                {
                    if (!b.EntryUsed[k]) continue;
                    var bone = bones[b.Entries[k].Bone];
                    var by = new Transform3D(new Basis(bone.Q.Normalized()).Scaled(new Vector3(bone.S, bone.S, bone.S)), bone.T) * b.Entries[k].Bind;
                    var to = Global(b.Entries[k].Bone) * b.Entries[k].Bind;
                    double err = Math.Max((by * b.EntryMin[k]).DistanceTo(to * b.EntryMin[k]), (by * b.EntryMax[k]).DistanceTo(to * b.EntryMax[k]));
                    if (!(err <= bone0)) { bone0 = err; boneAt0 = $"{at} {c.Name} {md.Bones[b.Entries[k].Bone].Name} t {time:F3}"; }
                }
                for (int k = 0; k < b.PaletteCount; k++)
                {
                    if (!b.EntryUsed[k]) continue;
                    var want = Global(b.Entries[k].Bone) * b.Entries[k].Bind;
                    int o = k * 8;
                    float sc = pal[o + 7] * 2 - 1;
                    var have1 = new Transform3D(new Basis(new Quaternion(pal[o] * 2 - 1, pal[o + 1] * 2 - 1, pal[o + 2] * 2 - 1, pal[o + 3] * 2 - 1).Normalized()).Scaled(new Vector3(sc, sc, sc)), new Vector3(pal[o + 4], pal[o + 5], pal[o + 6]));
                    double err = Math.Max((have1 * b.EntryMin[k]).DistanceTo(want * b.EntryMin[k]), (have1 * b.EntryMax[k]).DistanceTo(want * b.EntryMax[k]));
                    if (!(err <= worst0)) { worst0 = err; at0 = $"{at} {c.Name} {md.Bones[b.Entries[k].Bone].Name} t {time:F3} (scale {sc:G4})"; }
                }
            }
        }
        double share = worst0 / size;
        if (!(share < 0.01) && !(worst0 < 0.05)) fails.Add(string.Create(CultureInfo.InvariantCulture, $"{at0}: {worst0:G4} units off, the model's largest part is {size:F0}"));
        lock (gate)
        {
            if (!(worst0 <= worst)) { worst = worst0; worstAt = at0; }
            if (!(bone0 <= worstBone)) { worstBone = bone0; worstBoneAt = boneAt0; }
            if (!(share <= worstShare)) { worstShare = share; worstShareAt = at0; }
        }
    }

    /// <summary>Loop, hold, ping-pong, speed and the fade between two clips, on the Black Bean's idle and first attack.</summary>
    unsafe void Fades(PackSet packs, NifSpec spec)
    {
        string e = packs.List(Archive).First(x => x.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase) && x.Contains("23000089_b_blackbean", StringComparison.OrdinalIgnoreCase));
        var kfm = KfmFile.Load(packs, Archive, e);
        var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, KfmFile.Resolve(e, kfm.Nif))));
        var b = AnimBake.MakeLive(md, kfm.Root);
        var list = Read(packs, spec, e, kfm, md);
        foreach (var c in list) b.AddClip(c.Seq, c.Raw, c.Name, false);
        int idleSeq = list.First(c => c.Name.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)).Seq;
        b.FillFrom(idleSeq, list.Select(c => c.Seq));
        if (!b.TryClip(idleSeq, out var idle) || !b.TryClip(list.First(c => c.Name.StartsWith("Attack", StringComparison.OrdinalIgnoreCase)).Seq, out var attack)) { fails.Add("no idle or attack clip"); return; }
        int nb = md.Bones.Count;
        NativePoses.Pose[] At(NativePoses.State s, double now) { var o = new NativePoses.Pose[nb]; NativePoses.Bones(&s, now, o); return o; }
        NativePoses.State Of(AnimBake.Clip c, double phase, double start, double rate, int loop) =>
            new() { Model = b.Live.Own.Pointer, Active = 1, Cur = new() { Clip = c.Native, Phase = phase, Start = start, Rate = rate, Loop = loop } };
        void Same(string what, NativePoses.Pose[] x, NativePoses.Pose[] y)
        {
            double d = 0;
            for (int i = 0; i < nb; i++) d = Math.Max(d, Math.Max(x[i].T.DistanceTo(y[i].T), 100 * (1 - Math.Abs(x[i].Q.Dot(y[i].Q)))));
            if (!(d < 0.02)) fails.Add($"{what}: poses {d:G4} apart");
        }
        var still = (AnimBake.Clip c, double t) => At(Of(c, t, 0, 0, AnimBake.LoopHold), 0);
        double len = b.Clips[attack.SeqId].Duration, dur = list.First(c => c.Seq == attack.SeqId).Kf.Duration;
        Same("speed", At(Of(attack, 0.1, 5, 1.5, AnimBake.LoopHold), 5.2), still(attack, 0.4));
        Same("hold", At(Of(attack, 0, 0, 1, AnimBake.LoopHold), len + 3), still(attack, dur));
        Same("loop", At(Of(attack, 0, 0, 1, AnimBake.LoopRepeat), dur + 0.25), still(attack, 0.25));
        Same("ping-pong", At(Of(attack, 0, 0, 1, AnimBake.LoopPingPong), dur + 0.25), still(attack, dur - 0.25));
        Same("backwards", At(Of(attack, 0.5, 0, -1, AnimBake.LoopRepeat), 0.75), still(attack, dur - 0.25));
        var fade = Of(attack, 0, 10, 1, AnimBake.LoopHold);
        fade.Prev = new() { Clip = idle.Native, Phase = 0.3, Start = 10, Rate = 1, Loop = AnimBake.LoopRepeat };
        fade.FadeStart = 10; fade.FadeLength = 0.2;
        Same("fade start", At(fade, 10), still(idle, 0.3));
        Same("fade end", At(fade, 10.2), still(attack, 0.2));
        // halfway: a root bone's own pose is the middle of the two
        var mid = At(fade, 10.1); var from = still(idle, 0.4); var to = still(attack, 0.1);
        for (int i = 0; i < nb; i++)
            if (md.Bones[i].Parent < 0 && mid[i].T.DistanceTo((from[i].T + to[i].T) * 0.5f) > 0.01f) fails.Add($"fade middle: {md.Bones[i].Name} at {mid[i].T}");
        for (int i = 0; i < nb; i += 7)
        {
            var one = NativePoses.Bone(&fade, 10.1, i);
            if (one.T.DistanceTo(mid[i].T) > 1e-3f) fails.Add($"one bone {md.Bones[i].Name}: {one.T}, all {mid[i].T}");
        }
        GD.Print($"native poses: loops, hold, speed and fades checked on {nb} bones");
        GC.KeepAlive(b);
    }
}
