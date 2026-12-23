using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot;

/// <summary>
/// The npc models' baked clips (<see cref="AnimBake"/>, <see cref="Settings.BakedNpcAnimation"/>), one bake per model kfm,
/// kept in the per-install cache beside the UI code and the atlases (<see cref="CacheStore"/>, keyed by the Npc archive's
/// stamps and the bake's form (<see cref="AnimBake.Version"/>), not by the game build: see <see cref="BuildPart"/>). The setup step bakes every model (<see cref="BuildAll"/>); a model's first use
/// reads its bake from there on a worker thread, and its npcs take the skeleton route until the bake is there (<see cref="Get"/>
/// null meanwhile; the layer moves them over then). A model with no current file (a cache removed or damaged after the setup)
/// is baked on a worker thread from its first use, one at a time.
/// </summary>
public sealed class NpcBakes
{
    const string Archive = "Resource/Model/Npc";

    readonly PackSet packs;
    readonly Ms2.Formats.Nif.NifSpec spec;
    /// <summary>The builder the ready bakes' materials come from (the field's); another one drops them (<see cref="Drop"/>).</summary>
    ModelBuilder owner;
    readonly CacheStore store;
    readonly string config, build;
    readonly Dictionary<string, Task<AnimBake>> work = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, AnimBake> ready = new(StringComparer.OrdinalIgnoreCase);
    readonly object chainLock = new();
    Task chain = Task.CompletedTask;

    /// <summary>Models baked at their first use (no current cache file), read from the cache, refused (their npcs stay on the
    /// skeleton route), and the bake time.</summary>
    public static int Baked, FromCache, Refused;
    public static double BakeMs;
    public static long CacheBytes;
    /// <summary>Time spent reading bakes from the cache (worker threads).</summary>
    public static double ReadMs;

    /// <summary>A model not baked yet is baked before <see cref="Get"/> returns (the checks; MS2_ANIM_BAKE_WAIT=1).</summary>
    public static bool Blocking = TestHooks.Env(Hook.ANIM_BAKE_WAIT) == "1";

    static readonly PackCache<NpcBakes> sets = new();

    public static NpcBakes Of(PackSet packs, ModelBuilder mb)
    {
        lock (sets)
        {
            if (sets.TryGetValue(packs, out var s)) return s;
            s = new NpcBakes(packs, mb);
            sets.Add(packs, s);
            return s;
        }
    }

    /// <summary>A set of its own (no shared reads or bakes), for the checks.</summary>
    internal static NpcBakes Fresh(PackSet packs, ModelBuilder mb) => new(packs, mb);

    /// <summary>The cache folder instead of the per-install one (the checks).</summary>
    internal static string StoreDir;

    NpcBakes(PackSet packs, ModelBuilder mb)
    {
        this.packs = packs;
        spec = mb.Spec;
        (store, config, build) = Where(packs, spec);
    }

    /// <summary>The cache of <paramref name="packs"/>' bakes and the configuration and build parts of their keys (no store when
    /// the folder cannot be read); <paramref name="archive"/>: the model archive whose stamps key them (the pc bodies'
    /// bakes, RemoteBakes, are keyed by Character's).</summary>
    internal static (CacheStore Store, string Config, string Build) Where(PackSet packs, Ms2.Formats.Nif.NifSpec spec, string archive = "Npc")
    {
        string build = BuildPart;
        try
        {
            var pack = Path.Combine(packs.DataDir, "Resource", "Model", archive + ".m2d");
            string config = UiCode.Stamps.Hash(pack) + "," + UiCode.Stamps.Hash(Path.ChangeExtension(pack, ".m2h"))
                            + $",bake{AnimBake.Version},tol{AnimBake.MidTolerance},track{BoneTrackCodec.Budget}/{BoneTrackCodec.AngleCap}"
                            // the nif.xml the readers follow (another file can read the same bytes as other values)
                            + ",nif" + (spec?.Source is { } nif ? UiCode.Stamps.Hash(nif) : "");
            return (new CacheStore(StoreDir ?? Path.GetDirectoryName(UiCode.DllPath(packs.DataDir))), config, build);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            EngineCalls.Warn("npc bake cache: " + e.Message);
            return (null, "", build);
        }
    }

    /// <summary>
    /// The build part of the bakes' keys and stamp: none. It was the module version ids of the game and Formats assemblies
    /// (<see cref="CacheStore.Build"/>), which change with every commit (the git sha is in the game assembly) and every edit
    /// to either library, so every game update rebaked all 2287 models (153-166 s on 31 threads, restore data). The bake's
    /// inputs are the data (the Npc archive's stamps and the nif.xml's, in the config) and its form (<see cref="AnimBake.Version"/>, the
    /// tolerances and the track codec's limits, in the config): a code change that alters the output bumps the Version, and
    /// NpcBakeFormTests fails on an edit to the bake's code until it does (or records that it did not change the output).
    /// </summary>
    internal const string BuildPart = "form";

    static string Piece(string kfmEntry) => "animbake-" + kfmEntry.Replace('\\', '/').Replace('/', '_').ToLowerInvariant();

    /// <summary>What <see cref="BuildAll"/> did: models baked, current already, refused, failed; the files' size and the time;
    /// <paramref name="Stamped"/>: the folder's stamp was current, so no bake file was opened.</summary>
    public readonly record struct Report(int Baked, int Current, int Refused, int Failed, long Bytes, double Seconds, int Threads, bool Stamped = false);

    /// <summary>The bake folder's stamp (a cache file with no body), written by a <see cref="BuildAll"/> that left every model
    /// with a current file: a later launch whose stamp key matches opens no bake file. The folder is shared with the other
    /// per-install caches, so the name is the bakes' own.</summary>
    internal const string StampFile = "npcbakes.stamp";

    /// <summary>The stamp's key: the bakes' build and configuration (the Npc archive's stamps, the bake's form) and the kfm
    /// entries the pass covered.</summary>
    static string StampKey(string config, string build, List<string> entries) =>
        $"npcbakes|{build}|{config}|{entries.Count}|"
        + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', entries))));

    /// <summary>A bake file was found missing, torn or unreadable: the stamp no longer holds, so the next launch's
    /// <see cref="BuildAll"/> checks every file again and bakes what is missing behind the setup screen.</summary>
    static void Unstamp(CacheStore store)
    {
        if (store == null || System.Threading.Interlocked.Exchange(ref unstamped, 1) == 1) return;
        try { File.Delete(Path.Combine(store.Dir, StampFile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn("npc bake stamp: " + e.Message); }
    }
    static int unstamped;

    /// <summary>
    /// The setup step's bake: each npc model of the archive whose cache file is not current is baked and written, on
    /// <paramref name="threads"/> worker threads (the caller sizes them by the free memory: a bake holds its clips' frames
    /// while it runs). No engine call. <paramref name="progress"/> gets the share done; <paramref name="only"/> limits the
    /// models (the checks).
    /// </summary>
    public static Report BuildAll(PackSet packs, Ms2.Formats.Nif.NifSpec spec, int threads, Action<double> progress, Func<string, bool> only = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (store, config, build) = Where(packs, spec);
        if (store == null) return default;
        var entries = new List<string>();
        foreach (var e in packs.List(Archive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase) && only?.Invoke(e) != false) entries.Add(e);
        // a launch after a whole pass: the stamp's header alone (the setup's full check, CheckBodies, still reads every body)
        string stamp = Path.Combine(store.Dir, StampFile), stampKey = StampKey(config, build, entries);
        // its body is the count of models with a current file (a kfm with no model has none), as the pass that wrote it found
        if (!CacheStore.CheckBodies && CacheFile.Read(stamp, stampKey) is { Length: 4 } held)
            return new Report(0, BitConverter.ToInt32(held), 0, 0, 0, sw.Elapsed.TotalSeconds, threads, Stamped: true);
        var todo = new List<string>();
        int current = 0;
        foreach (var e in entries)
        {
            if (store.Current(Piece(e), CacheStore.Key(Piece(e), config, build))) current++;
            else todo.Add(e);
        }
        int baked = 0, refused = 0, failed = 0, done = 0;
        long bytes = 0;
        // the writes remove the pieces' files of other builds (CacheStore.Write): a stamp of another build no longer holds
        // from here, whether or not this pass ends whole
        if (todo.Count > 0)
            try { File.Delete(stamp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn("npc bake stamp: " + e.Message); }
        // blocking (non-concurrent) GC while the bakes run: with the background GC the heap runs ahead of the collector,
        // and the peak depended on its timing (restore's whole data on 31 threads: 2.9-5.1 GB run to run; batch: 2.0-2.4 GB,
        // 6 threads 1.3 GB, at about 10 s more on 31 threads). Only the setup screen and its check run this.
        var gcMode = System.Runtime.GCSettings.LatencyMode;
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.Batch;
        try
        {
            System.Threading.Tasks.Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, e =>
            {
                try
                {
                    var kfm = KfmFile.Load(packs, Archive, e);
                    string folder = e[..e.LastIndexOf('/')];
                    string nif = KfmFile.Resolve(e, kfm.Nif);
                    if (packs.Exists(Archive, nif))
                    {
                        var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
                        var b = AnimBake.Compute(md, Clips(packs, spec, md, e, kfm, kfm.Sequences, folder), kfm.ByName("Idle_A")?.Id ?? -1);
                        var body = b.Serialize();
                        store.Write(Piece(e), CacheStore.Key(Piece(e), config, build), body, onlyConfig: true);
                        System.Threading.Interlocked.Increment(ref baked);
                        if (b.Refused != null) System.Threading.Interlocked.Increment(ref refused);
                        System.Threading.Interlocked.Add(ref bytes, body.Length);
                    }
                }
                catch (Exception x)
                {
                    // a model that does not load (its npcs have no body on either route) or a bake that fails: logged, the setup
                    // goes on (a model with no file is baked at its first use, which fails the same way and keeps the skeleton)
                    System.Threading.Interlocked.Increment(ref failed);
                    EngineCalls.Warn($"npc bake {e}: {x.Message}");
                }
                progress?.Invoke((double)System.Threading.Interlocked.Increment(ref done) / todo.Count);
            });
        }
        finally { System.Runtime.GCSettings.LatencyMode = gcMode; }
        // every model has a current file now (a kfm with no model leaves none, the same on every pass): stamped. A failed
        // model is tried again by the next launch's pass
        if (failed == 0)
            try
            {
                CacheFile.Write(stamp, stampKey, BitConverter.GetBytes(current + baked));
                System.Threading.Interlocked.Exchange(ref unstamped, 0);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn("npc bake stamp: " + e.Message); }
        return new Report(baked, current, refused, failed, bytes, sw.Elapsed.TotalSeconds, threads);
    }

    /// <summary>The kfm's sequences that load (a kf the skeleton route cannot load either is missing on both routes), each moving
    /// what lies under the kfm's model root (<see cref="KfAnimation.On"/>), as the skeleton route's, and the nif's own controllers
    /// that go on beside them (<see cref="FreeControllers"/>) as <see cref="AnimBake.FreeSeq"/>.</summary>
    static List<(int, KfAnimation, int)> Clips(PackSet packs, Ms2.Formats.Nif.NifSpec spec, ModelData md, string kfmEntry, KfmFile kfm, IEnumerable<KfmFile.Sequence> seqs, string folder)
    {
        var clips = new List<(int, KfAnimation, int)>();
        foreach (var seq in seqs)
        {
            string entry = KfmFile.ResolveIn(folder, seq.KfPath);
            if (!packs.Exists(Archive, entry)) continue;
            try
            {
                var kf = KfAnimation.Read(spec, packs.Read(Archive, entry), seq.Name).On(md, kfm.Root);
                clips.Add((seq.Id, kf, AnimBake.LoopOf(kf.Cycle)));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
            {
            }
        }
        var bodies = new List<KfAnimation>(clips.Count);
        foreach (var (_, kf, _) in clips) bodies.Add(kf);
        if (KfAnimation.FreeControllers(packs, spec, Archive, KfmFile.Resolve(kfmEntry, kfm.Nif), md, bodies) is { } free)
            clips.Add((AnimBake.FreeSeq, free, AnimBake.LoopOf(free.Cycle)));
        return clips;
    }

    /// <summary>
    /// The model's bake when it is ready (its texture and meshes made, on this the main thread); null while it is being
    /// read or baked (the first call starts it, on a worker thread) and when it was refused (<see cref="Settled"/> then).
    /// <paramref name="folder"/>: the kfm's folder in the Npc archive (its kf entries); <paramref name="mb"/>: the field's
    /// builder, whose materials the bake's meshes take (a new field's builder drops the last field's bakes first).
    /// </summary>
    public AnimBake Get(string kfmEntry, ModelData md, KfmFile kfm, string folder, ModelBuilder mb)
    {
        if (string.IsNullOrEmpty(kfmEntry) || md == null || kfm == null || mb == null) return null;
        if (owner != mb) { Drop(owner); owner = mb; }
        if (ready.TryGetValue(kfmEntry, out var done)) return done;
        if (!work.TryGetValue(kfmEntry, out var t)) work[kfmEntry] = t = Start(kfmEntry, md, kfm, folder);
        if (!t.IsCompleted && Blocking) t.Wait();
        if (!t.IsCompleted) return null;
        var b = t.IsCompletedSuccessfully ? t.Result : null;
        string why = b == null ? "failed" : b.Refused;
        if (b != null && b.Refused == null)
        {
            // one model's texture or meshes a frame, about a millisecond's worth: the rest are made on the next frames
            // (their npcs meanwhile stay on the skeleton route)
            // (under the loading screen, more models a frame: FinishCoveredMs)
            if (!Blocking)
            {
                ulong frame = Engine.GetProcessFrames();
                bool covered = Covered();
                if (finishedAt != frame) { finishedAt = frame; finishSpentMs = 0; }
                else if (!covered || finishSpentMs >= FinishCoveredMs) return null;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool st = b.FinishStep(mb, covered ? FinishCoveredMs - finishSpentMs : FinishBudgetMs);
                finishSpentMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (!st) return null;
            }
            if (!b.Finish(mb)) { b.Release(); b = null; why = "no texture or mesh"; }
        }
        if (b != null && b.Refused != null) { b.Release(); b = null; }
        GD.Print($"npc bake: {kfmEntry}: {(b != null ? $"baked route, {b.TexWidth}x{b.TexHeight}" : "skeleton route, " + why)}");
        return ready[kfmEntry] = b;
    }

    /// <summary>Starts the model's read or bake on a worker thread. Its own method: the closure that holds a lambda's variables is
    /// made at the start of the method that holds it, so inside <see cref="Get"/> every call (one a frame for each body waiting)
    /// allocated one.</summary>
    Task<AnimBake> Start(string kfmEntry, ModelData md, KfmFile kfm, string folder)
    {
        var seqs = kfm.Sequences.ToArray();
        int idle = kfm.ByName("Idle_A")?.Id ?? -1;
        return Task.Run(async () =>
        {
            var r = Cached(kfmEntry, md) ?? await Bake(kfmEntry, md, kfm, seqs, idle, folder);
            // the texture's image and the meshes' arrays (engine objects), here rather than on the main thread, while the
            // engine is up: a read finishing after the quit leaves them to Finish
            lock (EngineCalls.Gate) if (!EngineCalls.Closed) r?.Prepare();
            return r;
        });
    }

    ulong finishedAt = ulong.MaxValue;
    double finishSpentMs;

    /// <summary>
    /// Lets go of the bakes made with <paramref name="mb"/> (the field's builder, its field left): their texture, meshes and
    /// materials (a body still drawn keeps what it uses) and their pose data, so a session holds one field's bakes, as the
    /// skeleton route holds one field's models. The next field reads its models from the cache again. A read or bake still
    /// running is kept (it is not finished with any builder yet).
    /// </summary>
    public void Drop(ModelBuilder mb)
    {
        if (mb == null || owner != mb) return;
        owner = null;
        foreach (var b in ready.Values) b?.Release();
        ready.Clear();
        foreach (var k in work.Where(w => w.Value.IsCompleted).Select(w => w.Key).ToList())
        {
            if (work[k].IsCompletedSuccessfully) work[k].Result?.Release();
            work.Remove(k);
        }
        finishedAt = ulong.MaxValue;
    }

    /// <summary>The main thread time a frame gives a bake's texture and meshes (<see cref="AnimBake.FinishStep"/>).</summary>
    const double FinishBudgetMs = 1.0;
    /// <summary>The same while the loading screen still covers the field: the field's bakes are finished there, before it
    /// fades (FieldContents waits for the bodies that wait for them).</summary>
    const double FinishCoveredMs = 10.0;
    /// <summary>The loading screen covers the field and is not fading out (FieldContents.CoverOpaque: during the fade the
    /// field is seen, so the frames get the in-play budgets); the checks set their own.</summary>
    internal static Func<bool> Covered = () => World.FieldContents.CoverOpaque;

    /// <summary>The model's bake is known: <see cref="Get"/> returns it from now on (null: refused or failed).</summary>
    public bool Settled(string kfmEntry) => kfmEntry != null && ready.ContainsKey(kfmEntry);

    /// <summary>The model's read or bake has finished (<see cref="Get"/> settles it on its next call).</summary>
    internal bool Done(string kfmEntry) => kfmEntry != null && work.TryGetValue(kfmEntry, out var t) && t.IsCompleted;

    /// <summary>Waits for every bake started so far (for the checks).</summary>
    public void Wait() { Task c; lock (chainLock) c = chain; c.Wait(); }

    /// <summary>The model's bake as the cache holds it, null when it holds none for this data and build. Worker thread.</summary>
    AnimBake Cached(string kfmEntry, ModelData md)
    {
        string piece = Piece(kfmEntry), key = CacheStore.Key(piece, config ?? "", build);
        if (store == null) return null;
        if (!store.Current(piece, key) || store.Read(piece, key) is not { } body) { Unstamp(store); return null; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var c = AnimBake.Deserialize(md, body);
        lock (sets) ReadMs += sw.Elapsed.TotalMilliseconds;
        if (c == null) { Unstamp(store); return null; }
        System.Threading.Interlocked.Increment(ref FromCache);
        if (c.Refused != null) System.Threading.Interlocked.Increment(ref Refused);
        return c;
    }

    /// <summary>The model baked now (its cache file is missing or not current) and written there; one at a time.</summary>
    Task<AnimBake> Bake(string kfmEntry, ModelData md, KfmFile kfm, KfmFile.Sequence[] seqs, int idle, string folder)
    {
        var tcs = new TaskCompletionSource<AnimBake>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (chainLock)
            chain = chain.ContinueWith(_ =>
            {
                try { tcs.SetResult(BakeNow(kfmEntry, md, kfm, seqs, idle, folder)); }
                catch (Exception e) { EngineCalls.Warn($"npc bake {kfmEntry}: {e.Message}"); tcs.SetResult(null); }
            }, TaskScheduler.Default);
        return tcs.Task;
    }

    AnimBake BakeNow(string kfmEntry, ModelData md, KfmFile kfm, KfmFile.Sequence[] seqs, int idle, string folder)
    {
        if (Cached(kfmEntry, md) is { } c) return c;
        string piece = Piece(kfmEntry), key = CacheStore.Key(piece, config ?? "", build);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var b = AnimBake.Compute(md, Clips(packs, spec, md, kfmEntry, kfm, seqs, folder), idle);
        lock (sets) BakeMs += sw.Elapsed.TotalMilliseconds;
        System.Threading.Interlocked.Increment(ref Baked);
        EngineCalls.Print($"npc bake: {kfmEntry}: no current cache file, baked at first use in {sw.Elapsed.TotalMilliseconds:F0} ms");
        if (b.Refused != null) System.Threading.Interlocked.Increment(ref Refused);
        if (store != null)
        {
            var bytes = b.Serialize();
            System.Threading.Interlocked.Add(ref CacheBytes, bytes.Length);
            try { store.Write(piece, key, bytes, onlyConfig: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn($"npc bake cache {piece}: {e.Message}"); }
        }
        return b;
    }
}
