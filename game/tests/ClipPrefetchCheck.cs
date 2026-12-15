using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/clip_prefetch.tscn) of the first-cast prefetch (<see cref="ActionAnims.Prefetch"/>,
/// <see cref="ModelBuilder.SampleBones"/>): on both player bodies, for the normal attacks' sequences and a few action
/// sequences and every 40th kf of the body's folder,
/// - the clip built from the worker's sampled tracks equals the one built key by key from the same kf (track count, order,
///   paths, types, key counts, key values, key times within float precision, transitions, length and loop mode);
/// - a prefetched sequence's first play takes the worker's result (no kf read in the frame): the clip is in the library and its
///   kf carries the same text keys as a kf read in the frame with the companion keys appended;
/// - a sequence not queued, and one dropped with its body, take nothing (the play reads it as before), and the held bytes go
///   back to where they started once every result was taken or dropped;
/// - the own player's prefetch leaves with its field (Field._ExitTree): its held bytes go back and the body takes no new
///   prefetch.
/// Prints the main-thread bytes of each route's build. Quits 0 when all hold, else 1.
/// </summary>
public partial class ClipPrefetchCheck : Node
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var fails = new List<string>();
        long held0 = ActionAnims.PrefetchHeldBytes;
        int compared = 0;
        foreach (var dir in new[] { "male", "female" })
        {
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            var md = builder.LoadModel($"{dir}/{(dir == "male" ? "m_body.nif" : "f_body.nif")}");
            var visual = builder.Build(md, dir == "male" ? "Male" : "Female");
            AddChild(visual);
            var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var aa = ActionAnims.Load(packs, builder, md, anim, dir);
            var motions = Ms2.Formats.World.SkillTable.For(packs);
            var seqs = Net.CastPrefetch.Sequences(motions, Net.CastPrefetch.Casts(packs, null, null))
                .Where(s => packs.Exists(ModelBuilder.ModelArchive, $"{dir}/{s.ToLowerInvariant()}.kf")).ToList();
            if (seqs.Count == 0) { fails.Add($"{dir}: the normal attack has no body sequence"); continue; }
            // 1. the bulk clip equals the key-by-key clip, for the cast sequences and the body's action sequences
            long bulkBytes = 0, insertBytes = 0, sampleExtra = 0, sampleAllowed = 0;
            int channels = 0;
            // and every 40th kf of the body's folder (by name), for sequences of many kinds
            var spread = packs.List(ModelBuilder.ModelArchive).Where(e => e.StartsWith(dir + "/") && e.EndsWith(".kf") && e.IndexOf('/', dir.Length + 1) < 0)
                .OrderBy(e => e, System.StringComparer.Ordinal).Where((_, i) => i % 40 == 0).Select(e => e[(dir.Length + 1)..^3]).ToList();
            foreach (var name in seqs.Concat(new[] { aa.Name(ActionAnims.Act.Idle), aa.Name(ActionAnims.Act.Run) }).Concat(spread).Where(n => n != null).Distinct())
            {
                string entry = $"{dir}/{name.ToLowerInvariant()}.kf";
                if (!packs.Exists(ModelBuilder.ModelArchive, entry)) continue;
                var kf = builder.LoadKf(entry, name);
                long t0 = System.GC.GetAllocatedBytesForCurrentThread();
                var insert = ModelBuilder.BuildAnimation(kf, md);
                long t1 = System.GC.GetAllocatedBytesForCurrentThread();
                var samples = ModelBuilder.SampleBones(kf, md);
                long t2 = System.GC.GetAllocatedBytesForCurrentThread();
                var bulk = ModelBuilder.BuildAnimation(samples, md);
                long t3 = System.GC.GetAllocatedBytesForCurrentThread();
                insertBytes += t1 - t0;
                bulkBytes += t3 - t2;
                // the worker's sampling keeps the packed keys; past them it may make one set of frame arrays a clip and, per
                // channel, its path, packing delegates and track entries (~0.6 KB), not new frame arrays for every channel
                // (40 bytes a frame, ~1.7 KB a channel here)
                int nfr = ModelBuilder.FrameCount(kf);
                int ch = kf.Channels.Keys.Count(n => md.BoneIndex(n) >= 0);
                sampleExtra += t2 - t1 - (samples.Bytes - kf.EstimatedBytes());
                sampleAllowed += 1024 + 41L * nfr + 1024L * ch;
                channels += ch;
                Compare($"{dir} {name}", insert, bulk, fails);
                compared++;
            }
            GD.Print($"clip prefetch: {dir} main-thread build bytes: key by key {insertBytes / 1024} KB, from samples {bulkBytes / 1024} KB");
            GD.Print($"clip prefetch: {dir} worker sampling past the packed keys: {sampleExtra / 1024} KB over {channels} channels (allowed {sampleAllowed / 1024} KB)");
            if (sampleExtra > sampleAllowed) fails.Add($"{dir}: sampling allocated {sampleExtra / 1024} KB past the packed keys (allowed {sampleAllowed / 1024} KB): new frame arrays per channel");
            // 2. prefetch, wait for the worker, then the first play takes its result
            int taken = ActionAnims.PrefetchTaken;
            int queued = aa.Prefetch(seqs);
            var wait = System.Diagnostics.Stopwatch.StartNew();
            while (!aa.PrefetchIdle && wait.ElapsedMilliseconds < 30000) System.Threading.Thread.Sleep(5);
            if (!aa.PrefetchIdle) { fails.Add($"{dir}: the prefetch did not finish in 30 s"); continue; }
            GD.Print($"clip prefetch: {dir} {queued} sequences prefetched in {wait.ElapsedMilliseconds} ms, {ActionAnims.PrefetchHeldBytes - held0} bytes held");
            foreach (var name in seqs)
            {
                string key = aa.Sequence(name);
                if (key == null || !anim.HasAnimation(key)) { fails.Add($"{dir} {name}: no clip after the play"); continue; }
                var reference = builder.LoadKf($"{dir}/{name.ToLowerInvariant()}.kf", name);
                aa.AddSequenceKeys("ref_" + key, key, reference);
                var want = aa.Kf["ref_" + key].TextKeys;
                var got = aa.Kf[key].TextKeys.OrderBy(k => k.time).ToList();
                if (want.Count != got.Count || !want.Zip(got).All(p => p.First.time == p.Second.time && p.First.text == p.Second.text))
                    fails.Add($"{dir} {name}: the prefetched kf has {got.Count} text keys, a kf read in the frame {want.Count} (or they differ)");
            }
            if (ActionAnims.PrefetchTaken - taken != queued) fails.Add($"{dir}: {ActionAnims.PrefetchTaken - taken} of {queued} prefetched sequences taken");
            // 3. not queued, and dropped: nothing taken
            if (aa.TakePrefetched("no_such_sequence", out _)) fails.Add($"{dir}: a sequence not queued was taken");
            var second = ActionAnims.Load(packs, builder, md, anim, dir);
            string other = aa.Name(ActionAnims.Act.Walk);
            if (other != null && anim.HasAnimation(other.ToLowerInvariant())) other = null;
            if (other != null)
            {
                second.Prefetch(new[] { other });
                wait.Restart();
                while (!second.PrefetchIdle && wait.ElapsedMilliseconds < 30000) System.Threading.Thread.Sleep(5);
                second.DropPrefetch();
                if (second.TakePrefetched(other, out _)) fails.Add($"{dir}: a dropped sequence was taken");
            }
            // 4. the own player's prefetch leaves with its field (Field._ExitTree): the bytes of its ready and queued sequences
            //    go back, and the dropped body takes no new prefetch
            var own = ActionAnims.Load(packs, builder, md, anim, dir);
            var later = spread.Where(n => !anim.HasAnimation(n.ToLowerInvariant())).Take(6).ToList();
            long before = ActionAnims.PrefetchHeldBytes;
            int ownQueued = own.Prefetch(later);
            wait.Restart();
            while (!own.PrefetchIdle && wait.ElapsedMilliseconds < 30000) System.Threading.Thread.Sleep(5);
            long ownHeld = ActionAnims.PrefetchHeldBytes - before;
            if (ownQueued == 0 || ownHeld <= 0) fails.Add($"{dir}: the field exit check queued {ownQueued} sequences holding {ownHeld} bytes: it cannot tell");
            var field = new Field();
            var player = new Player { Anims = own };
            typeof(Field).GetField("player", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(field, player);
            field._ExitTree();
            if (ActionAnims.PrefetchHeldBytes != before)
                fails.Add($"{dir}: {ActionAnims.PrefetchHeldBytes - before} of the own body's {ownHeld} prefetched bytes still held after its field left");
            if (own.Prefetch(later) != 0) fails.Add($"{dir}: a body dropped with its field took a new prefetch");
            GD.Print($"clip prefetch: {dir} own body: {ownQueued} sequences, {ownHeld} bytes held, {ActionAnims.PrefetchHeldBytes - before} after its field left");
            field.Free();
            player.Free();
            visual.QueueFree();
        }
        if (ActionAnims.PrefetchHeldBytes != held0) fails.Add($"{ActionAnims.PrefetchHeldBytes - held0} bytes still held after every result was taken or dropped");
        if (compared == 0) fails.Add("no clip compared");
        GD.Print($"clip prefetch: {compared} clips compared, {ActionAnims.PrefetchTaken} taken, {ActionAnims.PrefetchLate} late, {ActionAnims.PrefetchCapped} capped");
        foreach (var f in fails.Take(40)) GD.PrintErr("clip prefetch: " + f);
        GD.Print(fails.Count == 0 ? "clip prefetch: OK" : $"clip prefetch: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static void Compare(string what, Animation a, Animation b, List<string> fails)
    {
        if (System.Math.Abs(a.Length - b.Length) > 1e-6 || a.LoopMode != b.LoopMode) { fails.Add($"{what}: length/loop {a.Length}/{a.LoopMode} vs {b.Length}/{b.LoopMode}"); return; }
        int n = a.GetTrackCount();
        if (n != b.GetTrackCount()) { fails.Add($"{what}: {n} tracks vs {b.GetTrackCount()}"); return; }
        for (int t = 0; t < n; t++)
        {
            if (a.TrackGetPath(t) != b.TrackGetPath(t) || a.TrackGetType(t) != b.TrackGetType(t))
            { fails.Add($"{what} track {t}: {a.TrackGetPath(t)} {a.TrackGetType(t)} vs {b.TrackGetPath(t)} {b.TrackGetType(t)}"); return; }
            int k = a.TrackGetKeyCount(t);
            if (k != b.TrackGetKeyCount(t)) { fails.Add($"{what} {a.TrackGetPath(t)}: {k} keys vs {b.TrackGetKeyCount(t)}"); return; }
            if (a.TrackGetInterpolationType(t) != b.TrackGetInterpolationType(t) || a.TrackGetInterpolationLoopWrap(t) != b.TrackGetInterpolationLoopWrap(t))
            { fails.Add($"{what} {a.TrackGetPath(t)}: interpolation differs"); return; }
            for (int i = 0; i < k; i++)
            {
                double ta = a.TrackGetKeyTime(t, i), tb = b.TrackGetKeyTime(t, i);
                if (System.Math.Abs(ta - tb) > 1e-6 * System.Math.Max(1, ta)) { fails.Add($"{what} {a.TrackGetPath(t)} key {i}: time {ta} vs {tb}"); return; }
                if (a.TrackGetKeyTransition(t, i) != b.TrackGetKeyTransition(t, i)) { fails.Add($"{what} {a.TrackGetPath(t)} key {i}: transition"); return; }
                var va = a.TrackGetKeyValue(t, i);
                var vb = b.TrackGetKeyValue(t, i);
                if (!Same(va, vb)) { fails.Add($"{what} {a.TrackGetPath(t)} key {i}: {va} vs {vb}"); return; }
            }
        }
    }

    /// <summary>The two key values are of one type and bit-equal (the bulk route packs the same floats the key route inserts).</summary>
    static bool Same(Variant a, Variant b) => a.VariantType == b.VariantType && a.VariantType switch
    {
        Variant.Type.Vector3 => a.AsVector3() == b.AsVector3(),
        Variant.Type.Quaternion => a.AsQuaternion() == b.AsQuaternion(),
        Variant.Type.Float => a.AsDouble() == b.AsDouble(),
        Variant.Type.Int => a.AsInt64() == b.AsInt64(),
        Variant.Type.Bool => a.AsBool() == b.AsBool(),
        _ => a.ToString() == b.ToString(),
    };
}
