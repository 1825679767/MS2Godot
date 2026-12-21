using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

/// <summary>
/// Other players' bodies on the baked pose route (the npcs' AnimBake): one bake per body (male, female) of every sequence
/// its action table names and the ones seen played since, kept per install in the bake cache; the meshes a player wears
/// (the body's and its items', each skinned on the body skeleton) are drawn by the bake's texture in the vertex shader,
/// so neither the skeleton's pose nor the skin is made on the CPU. The player's AnimationPlayer stays its clock: while
/// baked it holds a copy of the body's library whose baked clips have no bone track (<see cref="BakedPlayer.Mirror"/>
/// follows its clip, position, speed and blend), and the bones something hangs on (a weapon, an effect) are set from the
/// bake each frame.
///
/// A player goes onto the bake at a quiet moment (no blend running) and back to the skeleton at once when it plays a
/// sequence the bake lacks (seen, so the next bake has it), when its look changes (an item, the face, the skin colour,
/// a glow, a ride, a craft or held model) or an effect changes its materials (a texture override, a chaos light layer, a
/// hit flash). What cannot be baked stays on the skeleton (<see cref="Refusals"/>).
/// </summary>
public sealed partial class RemoteBakes : Node
{
    // ---- counters (the census and the perf gate's remotes case) ----
    public static int BodiesBaked, BodiesFromCache, BodiesRefused, ItemsConverted, ItemsRefused, ItemsWaited, SwapsIn, SwapsOut;
    public static double SwapMs, BakeMs, MaxSwapMs, ProcessMs, MaxProcessMs;
    public static long ProcessFrames;
    public static float MaxBindError;
    /// <summary>A swap-in's main thread time by step (sum, worst): where a swap's hitch goes.</summary>
    public static readonly string[] StepNames = { "blocked", "plan", "forms", "face_release", "meshes", "library", "player", "mirror", "face_restore", "attach" };
    public static readonly double[] StepMs = new double[10], StepWorst = new double[10];
    /// <summary>The swap tries that did not swap (a blocked player, items still converting) and the bytes they allocated.</summary>
    public static long Retries, RetryBytes;
    public static long BakedFrames, SkeletonFrames, TextureBytes;
    public static int Keys, KeysSeen, KeysExpected;
    /// <summary>The seen keys' cache writes made on the main thread (the checks: none, they go to a worker).</summary>
    internal static int SeenWritesOnMain;
    public static readonly Dictionary<string, int> Refusals = new();

    /// <summary>The players on the bake now and in all (for the checks and the census).</summary>
    public int BakedNow { get; private set; }
    public int SlotCount => slots.Count;

    /// <summary>Every player is on the bake and no body generation is being made: the swaps a spawn starts are done (the perf
    /// gate's remotes window starts after them).</summary>
    public bool Settled
    {
        get
        {
            foreach (var b in bodies) if (b?.Building != null) return false;
            return BakedNow == slots.Count;
        }
    }

    /// <summary>The counters as one line (the census) and as an object (the perf gate's remotes case).</summary>
    public string Line()
    {
        string refusals;
        lock (Refusals) refusals = Refusals.Count == 0 ? "-" : string.Join(",", System.Linq.Enumerable.Select(Refusals, kv => $"{kv.Key.Replace(' ', '_')}:{kv.Value}"));
        double frames = Math.Max(1, BakedFrames + SkeletonFrames);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"pose_bake slots {slots.Count} baked {BakedNow} baked_share {BakedFrames / frames:F3} bodies {BodiesBaked} from_cache {BodiesFromCache} refused_bodies {BodiesRefused} " +
            $"keys {Keys} keys_seen {KeysSeen} keys_expected {KeysExpected} items {ItemsConverted} items_refused {ItemsRefused} items_waited {ItemsWaited} swaps_in {SwapsIn} swaps_out {SwapsOut} " +
            $"swap_ms {SwapMs / Math.Max(1, SwapsIn + SwapsOut):F3} swap_worst {MaxSwapMs:F2} process_ms {ProcessMs / Math.Max(1, ProcessFrames):F3} process_worst {MaxProcessMs:F2} bake_ms {BakeMs:F0} tex_mb {TextureBytes / 1048576.0:F1} bind_err {MaxBindError:E2} refusals {refusals} swap_steps {StepsLine()} retries {Retries} retry_bytes {RetryBytes / Math.Max(1, Retries)}");
    }

    /// <summary>The swap-in steps as name:mean/worst (ms).</summary>
    static string StepsLine()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < StepNames.Length; i++)
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{(i == 0 ? "" : ",")}{StepNames[i]}:{StepMs[i] / Math.Max(1, SwapsIn):F3}/{StepWorst[i]:F2}");
        return sb.ToString();
    }

    static void Lap(int step, ref long t)
    {
        long n = System.Diagnostics.Stopwatch.GetTimestamp();
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t, n).TotalMilliseconds;
        t = n;
        StepMs[step] += ms;
        if (ms > StepWorst[step]) StepWorst[step] = ms;
    }

    public System.Text.Json.Nodes.JsonObject Report()
    {
        var o = new System.Text.Json.Nodes.JsonObject
        {
            ["slots"] = slots.Count, ["baked"] = BakedNow,
            ["baked_share"] = Math.Round((double)BakedFrames / Math.Max(1, BakedFrames + SkeletonFrames), 3),
            ["bodies"] = BodiesBaked, ["from_cache"] = BodiesFromCache, ["refused_bodies"] = BodiesRefused, ["keys"] = Keys, ["keys_seen"] = KeysSeen, ["keys_expected"] = KeysExpected,
            ["items"] = ItemsConverted, ["items_refused"] = ItemsRefused, ["items_waited"] = ItemsWaited, ["swaps_in"] = SwapsIn, ["swaps_out"] = SwapsOut,
            ["swap_ms"] = Math.Round(SwapMs / Math.Max(1, SwapsIn + SwapsOut), 3), ["swap_worst_ms"] = Math.Round(MaxSwapMs, 2),
            ["process_ms"] = Math.Round(ProcessMs / Math.Max(1, ProcessFrames), 3), ["process_worst_ms"] = Math.Round(MaxProcessMs, 2),
            ["bake_ms"] = Math.Round(BakeMs), ["texture_bytes"] = TextureBytes, ["bind_error"] = MaxBindError,
        };
        var steps = new System.Text.Json.Nodes.JsonObject();
        for (int i = 0; i < StepNames.Length; i++)
            steps[StepNames[i]] = new System.Text.Json.Nodes.JsonObject { ["mean_ms"] = Math.Round(StepMs[i] / Math.Max(1, SwapsIn), 3), ["worst_ms"] = Math.Round(StepWorst[i], 2) };
        o["swap_steps"] = steps;
        o["retries"] = Retries; o["retry_bytes"] = RetryBytes / Math.Max(1, Retries);
        var r = new System.Text.Json.Nodes.JsonObject();
        lock (Refusals) foreach (var kv in Refusals) r[kv.Key] = kv.Value;
        o["refusals"] = r;
        return o;
    }

    static void Refuse(string why) { lock (Refusals) Refusals[why] = Refusals.TryGetValue(why, out int n) ? n + 1 : 1; }

    public static void ResetCounters()
    {
        BodiesBaked = BodiesFromCache = BodiesRefused = ItemsConverted = ItemsRefused = ItemsWaited = SwapsIn = SwapsOut = 0;
        SwapMs = BakeMs = MaxSwapMs = ProcessMs = MaxProcessMs = 0; ProcessFrames = 0; MaxBindError = 0; BakedFrames = SkeletonFrames = 0;
        Array.Clear(StepMs); Array.Clear(StepWorst); Retries = RetryBytes = 0;
        lock (Refusals) Refusals.Clear();
    }

    /// <summary>The relative bind error a converted item mesh may have (the largest vertex move between its bones' binds and
    /// the bake's, over the mesh's size).</summary>
    const float BindTolerance = 1e-3f;
    /// <summary>The main thread time a frame gives the bake's texture and meshes, the free library and the swaps.</summary>
    const double FinishBudgetMs = 1.0, LibraryBudgetMs = 0.5, SwapBudgetMs = 1.0;
    const int SwapsPerFrame = 2;
    /// <summary>Seconds a new sequence key waits before the bake that takes it in starts (more keys come with it).</summary>
    const double RebakeDelay = 20.0;
    /// <summary>Seconds between the resyncs of a baked player's clip position with its AnimationPlayer's.</summary>
    const double ResyncEvery = 2.0;

    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly NifSpec spec;
    readonly CacheStore store;
    readonly string config, build;

    public RemoteBakes(PackSet packs, ModelBuilder builder)
    {
        Name = "RemoteBakes";
        ProcessPriority = 500;   // after the players' AnimationPlayers (0), before the effect dummies that follow bones (1000)
        this.packs = packs;
        this.builder = builder;
        spec = builder.Spec;
        (store, config, build) = NpcBakes.Where(packs, spec, "Character");
        // the bodies' setup keys and seen keys, read on workers at the field's load: the first spawn takes them made.
        // Pool workers, not threads of their own (TaskCreationOptions.LongRunning): with those started here, at the field
        // load, the perf gate's first skill dialog open (after the load) read its largest atlas on the main thread
        // (+5.2 MB there) in 3 of 3 runs; with pool workers in none of 3, as on main
        baseWork = new Task<BaseSet>[2];
        for (byte i = 0; i < 2; i++)
        {
            byte gender = i;
            baseWork[i] = Task.Run(() => BaseOfDir(gender, gender == 0 ? "male" : "female"));
        }
        Task.Run(PrepareCode);
    }

    /// <summary>
    /// The bake's code compiled on a worker at the field's load (worker thread): the first spawn's frames would
    /// otherwise compile it on the main thread (about 80 methods: the registration, the swaps, the per-frame step, their
    /// iterators and closures). A method the main thread reaches first is compiled there as before.
    /// </summary>
    static void PrepareCode()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var types = new List<Type> { typeof(RemoteBakes), typeof(AnimClock) };
        for (int i = 0; i < types.Count; i++)
            types.AddRange(types[i].GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic));
        foreach (var t in types)
        {
            if (t.ContainsGenericParameters) continue;
            foreach (var m in t.GetMethods(all))
                if (!m.IsAbstract && !m.ContainsGenericParameters) Prepare(m.MethodHandle);
            foreach (var c in t.GetConstructors(all)) Prepare(c.MethodHandle);
        }

        static void Prepare(RuntimeMethodHandle h)
        {
            try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(h); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { }
        }
    }

    readonly Task<BaseSet>[] baseWork;

    /// <summary>A body's <see cref="BaseKeys"/>, the action table's names (<see cref="ActionAnims.TableKeys"/>, each once:
    /// what <see cref="ExpectPrefix"/> puts a prefix in front of) and the keys the last sessions saw (<see cref="ReadSeen"/>).</summary>
    sealed class BaseSet
    {
        public SortedSet<string> Keys;
        public string[] Names, Seen;
    }

    BaseSet BaseOfDir(byte gender, string dir)
    {
        var names = new HashSet<string>(ActionAnims.TableKeys(packs), StringComparer.Ordinal);
        var set = new BaseSet { Keys = BaseKeys(packs, dir), Names = new string[names.Count], Seen = ReadSeen(gender) };
        names.CopyTo(set.Names);
        return set;
    }

    /// <summary>The body's <see cref="BaseSet"/>: the field load's worker read (waited for when the first spawn comes
    /// before it ends), else read here.</summary>
    BaseSet BaseOf(byte gender, string dir)
    {
        if (gender < 2 && dir == (gender == 0 ? "male" : "female"))
            try { return baseWork[gender].Result; }
            catch (AggregateException e) { EngineCalls.Warn($"pc bake keys {dir}: {e.InnerException?.Message}"); }
        return BaseOfDir(gender, dir);
    }

    // ---- bodies and their bake generations ----

    internal sealed class Body
    {
        public byte Gender;
        public ModelData Md;
        public ActionAnims Anims;
        public AnimationLibrary Lib;
        public string Dir;
        public readonly SortedSet<string> Seen = new(StringComparer.Ordinal);
        public Gen Current, Building;
        public readonly List<Gen> Retired = new();
        public double RebakeAt = double.PositiveInfinity;
        public bool SeenDirty;
        // the keys every generation holds (BaseKeys): the setup's bake is of these alone
        public SortedSet<string> Base;
        public string[] Names;
        // the prefixes whose stance clips were expected (ExpectPrefix)
        public readonly HashSet<string> Prefixes = new(StringComparer.Ordinal);
        // the copies of the library's clips with no bone track (one per clip, kept across generations)
        public readonly Dictionary<Godot.Animation, Godot.Animation> PoseFree = new();
        public AnimationLibrary.AnimationAddedEventHandler Added;
    }

    internal sealed class Gen
    {
        public Body Body;
        public string[] Keys;
        public readonly Dictionary<string, int> Seq = new(StringComparer.Ordinal);
        public int[] LoopOf;
        public Task<AnimBake> Work;
        public double BakeMs;   // the worker's bake time, added to the census total on the main thread
        public AnimBake Bake;
        public bool Finished, Failed;
        // its keys are the body's BaseKeys alone: the setup's bake (another cache piece than the bakes with seen keys)
        public bool IsBase;
        public int Users;
        public AnimationLibrary Free;
        public StringName[] FreeTodo;
        public int FreeAt;
        public bool FreeReady;
        // the keys as a set: the library built while the worker reads the bake takes a key's clip as baked (its copy
        // with no bone track); the names a key the bake has no clip for got that way are put back when it ends (FixFree)
        public HashSet<string> KeySet;
        public List<(StringName Name, string Key)> Posed;
        public readonly Dictionary<Mesh, Conv> Convs = new();
        // a player's mesh and skin as ConvOf found them: its next swap reads no bind again (the skins are made per
        // instance and never changed after, ModelBuilder.SkinOf; only binds by bone index are kept). A key is one player's
        // only: the player's slot lists its keys (Slot.SkinKeys) and drops them when it leaves or wears a look without them
        public readonly Dictionary<(Mesh, Skin), Conv> SkinConvs = new();
        public readonly Dictionary<Material, OwnCopy> Own = new();
        public bool Usable => Finished && !Failed && FreeReady;
    }

    internal sealed class Conv
    {
        public ArrayMesh Mesh;
        public ModelMesh Source;   // the model mesh converted (the hit pick reads it, ActorPick)
        public int[] Entry;
        public Transform3D[] Correction;
        public Aabb Bounds;
        public string Refused;
        public ShaderMaterial Baked;
        public Task<Converted> Work;   // the arrays on a worker; the mesh is made once they are done (Finish)
    }

    internal sealed class Converted
    {
        public Godot.Collections.Array Arrays;
        public ulong Format;
        public float Err;
        public Aabb Box;
        public bool BoxSet;
        public string Refused;
    }

    internal sealed class OwnCopy { public ShaderMaterial Copy; public int Refs; }

    // by gender (the two bodies): an array, so the first spawn compiles no byte-keyed dictionary
    readonly Body[] bodies = new Body[2];

    /// <summary>The body's bake generation being made, its worker's task (the checks); null when none is.</summary>
    internal Task<AnimBake> BuildingWork(byte gender) => gender < bodies.Length ? bodies[gender]?.Building?.Work : null;

    bool BodyOf(byte gender, out Body b)
    {
        b = gender < bodies.Length ? bodies[gender] : null;
        return b != null;
    }
    readonly List<Slot> slots = new();
    static readonly Dictionary<ulong, Slot> byVisual = new();

    /// <summary>A body's first player: its bake starts at the next frame's step (read from the cache, else baked on a worker).</summary>
    public void Register(byte gender, ModelData md, ActionAnims anims, AnimationLibrary lib, string dir)
    {
        if (gender >= bodies.Length || bodies[gender] != null || md == null || anims == null || lib == null) return;
        var b = new Body { Gender = gender, Md = md, Anims = anims, Lib = lib, Dir = dir };
        // a clip the body loads later (an on-demand sequence) is put in each generation's library too, at once: a player
        // on that library plays it the same frame (a baked one as its copy with no bone track, as at the library's build)
        b.Added = name =>
        {
            for (int i = 0, n = GenCount(b); i < n; i++)
                if (GenAt(b, i) is { Free: not null } g && !g.Free.HasAnimation(name) && b.Lib.GetAnimation(name) is { } a)
                    AddFree(b, g, name, a);
        };
        lib.AnimationAdded += b.Added;
        bodies[gender] = b;
        // the first bake starts now, of the setup's keys and the seen ones: a fresh install reads the setup's bake
        // (BuildAll); what the spawn expects past them goes to the next generation
        var set = BaseOf(gender, dir);
        b.Base = set.Keys;
        b.Names = set.Names;
        foreach (var k in set.Seen) b.Seen.Add(k);
        StartGen(b);
    }

    /// <summary>
    /// The skill sequences a player of the body is expected to play (its casts made ready at its spawn,
    /// RemoteLayer.PrefetchCasts): taken into the body's first bake when they come before it starts, else into the next
    /// generation (after <see cref="RebakeDelay"/>), and kept with the seen keys for the next session's first bake.
    /// </summary>
    public void Expect(byte gender, List<string> seqs)
    {
        if (seqs == null || seqs.Count == 0 || !BodyOf(gender, out var b)) return;
        bool added = false;
        foreach (var seq in seqs)
            if (!string.IsNullOrEmpty(seq)) added |= ExpectKey(b, "cast_" + seq.ToLowerInvariant());
        if (added) Expected(b);
    }

    /// <summary>
    /// The stance clips of a prefix a player of the body plays with (PC::vfunc_60's: the weapon action's prefix, or the
    /// equipment's set name; ActionAnims puts it in front of each action name the body has it for): its spawn holding the
    /// weapon plays them at once. Taken as <see cref="Expect"/>'s, once per prefix and body; names with no sequence in the
    /// body's pack are left out.
    /// </summary>
    public void ExpectPrefix(byte gender, string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || !BodyOf(gender, out var b) || !b.Prefixes.Add(prefix)) return;
        string pre = prefix.ToLowerInvariant();
        bool added = false;
        foreach (var k in b.Names)
        {
            string key = pre + k;
            if (!b.Seen.Contains(key) && packs.Exists(ModelBuilder.ModelArchive, BodySequences.Entry(b.Dir, key))) added |= ExpectKey(b, key);
        }
        if (added) Expected(b);
    }

    bool ExpectKey(Body b, string key)
    {
        if (b.Seen.Contains(key) || InAGen(b, key)) return false;
        b.Seen.Add(key);
        KeysExpected++;
        return true;
    }

    void Expected(Body b)
    {
        b.SeenDirty = true;
        if (double.IsPositiveInfinity(b.RebakeAt)) b.RebakeAt = AnimClock.Now + RebakeDelay;
    }

    bool InAGen(Body b, string key)
    {
        for (int i = 0, n = GenCount(b); i < n; i++)
            if (GenAt(b, i) is { } g && Array.BinarySearch(g.Keys, key, StringComparer.Ordinal) >= 0) return true;
        return false;
    }

    /// <summary>The body's generations by index, <see cref="GenAt"/>'s: the current one, the one building, then the
    /// retired ones (null where there is none). An index loop, so the first spawn compiles no iterator.</summary>
    static int GenCount(Body b) => 2 + b.Retired.Count;
    static Gen GenAt(Body b, int i) => i == 0 ? b.Current : i == 1 ? b.Building : b.Retired[i - 2];

    static string SeenPiece(byte gender) => $"animbake-pc-{gender}-seen";

    /// <summary>The keys the body's players played in the last sessions (worker thread, at the field's load), empty
    /// when none are stored.</summary>
    string[] ReadSeen(byte gender)
    {
        if (store == null) return Array.Empty<string>();
        string piece = SeenPiece(gender), key = CacheStore.Key(piece, config, build);
        byte[] body = null;
        try { if (store.Current(piece, key)) body = store.Read(piece, key); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (body == null) return Array.Empty<string>();
        return System.Text.Encoding.UTF8.GetString(body).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The seen keys the cache holds now (the checks).</summary>
    internal string[] StoredSeen(byte gender) => ReadSeen(gender);

    /// <summary>Stores the body's seen keys: their list taken now, the file written on a worker after the writes before it
    /// (a new key's write comes in the frame the key is played).</summary>
    void WriteSeen(Body b)
    {
        if (store == null || !b.SeenDirty) return;
        b.SeenDirty = false;
        string piece = SeenPiece(b.Gender), key = CacheStore.Key(piece, config, build);
        var bytes = System.Text.Encoding.UTF8.GetBytes(string.Join('\n', b.Seen));
        var to = store;
        seenWrite = seenWrite.ContinueWith(_ =>
        {
            if (EngineCalls.OnMainThread) System.Threading.Interlocked.Increment(ref SeenWritesOnMain);
            try { to.Write(piece, key, bytes, onlyConfig: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn("pc bake cache: " + e.Message); }
        }, TaskScheduler.Default);
    }

    Task seenWrite = Task.CompletedTask;

    void StartGen(Body b)
    {
        var keys = new SortedSet<string>(b.Base, StringComparer.Ordinal);
        foreach (var k in b.Seen) keys.Add(k);
        var g = new Gen { Body = b, Keys = new string[keys.Count] };
        keys.CopyTo(g.Keys);
        g.IsBase = keys.Count == b.Base.Count;
        g.KeySet = new HashSet<string>(g.Keys, StringComparer.Ordinal);
        g.Posed = new List<(StringName, string)>();
        // its library is built (LibraryBudgetMs a frame) while the worker reads or makes the bake
        g.Free = new AnimationLibrary();
        var clips = b.Lib.GetAnimationList();
        g.FreeTodo = new StringName[clips.Count];
        clips.CopyTo(g.FreeTodo, 0);
        b.Building = g;
        var md = b.Md; string dir = b.Dir;
        var stop = exitStop.Token;
        g.Work = Task.Run(() =>
        {
            AnimBake r = null;
            try { r = Cached(b.Gender, g, md) ?? BakeNow(b.Gender, g, md, dir, stop); }
            catch (Exception e) { EngineCalls.Warn($"pc bake {b.Gender}: {e.Message}"); }
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return r;
                // the field left while this ran: nothing takes the bake (an exit after this point: _ExitTree's release)
                if (stop.IsCancellationRequested) { r?.Release(); return null; }
                r?.Prepare();
            }
            return r;
        });
    }

    /// <summary>Cancelled at the exit: a body's bake being made stops at its next key (<see cref="Compute"/>).</summary>
    System.Threading.CancellationTokenSource exitStop = new();

    /// <summary>The bake of the generation's keys as the cache holds it, null when it holds none. Worker thread; the
    /// keys the body has no clip for are dropped from <see cref="Gen.Seq"/> (the same with the bake read or made).</summary>
    AnimBake Cached(byte gender, Gen g, ModelData md)
    {
        if (store == null) return null;
        string piece = Piece(gender, g.IsBase), key = CacheStore.Key(piece, ConfigOf(config, g.Keys), build);
        if (!store.Current(piece, key) || store.Read(piece, key) is not { } body) return null;
        var c = AnimBake.Deserialize(md, body);
        if (c == null) return null;
        for (int i = 0; i < g.Keys.Length; i++) if (c.Clips.ContainsKey(i)) g.Seq[g.Keys[i]] = i;
        System.Threading.Interlocked.Increment(ref BodiesFromCache);
        return c;
    }

    AnimBake BakeNow(byte gender, Gen g, ModelData md, string dir, System.Threading.CancellationToken stop)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var b = Compute(packs, spec, md, dir, g.Keys, g.Seq, out int clips, stop);
        if (b == null) return null;   // cancelled
        g.BakeMs = sw.Elapsed.TotalMilliseconds;
        System.Threading.Interlocked.Increment(ref BodiesBaked);
        EngineCalls.Print($"pc bake: {Piece(gender, g.IsBase)}: {clips} of {g.Keys.Length} keys baked in {sw.Elapsed.TotalMilliseconds:F0} ms{(b.Refused != null ? ", refused: " + b.Refused : "")}");
        if (store != null)
        {
            string piece = Piece(gender, g.IsBase), key = CacheStore.Key(piece, ConfigOf(config, g.Keys), build);
            try { store.Write(piece, key, b.Serialize(), onlyConfig: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn($"pc bake cache {piece}: {e.Message}"); }
        }
        return b;
    }

    /// <summary>The generation being made: its texture and meshes a part a frame, then its library.</summary>
    void Advance(Body b)
    {
        var g = b.Building;
        if (g == null)
        {
            if (AnimClock.Now >= b.RebakeAt) { b.RebakeAt = double.PositiveInfinity; WriteSeen(b); StartGen(b); }
            return;
        }
        if (!g.FreeReady) BuildFree(b, g);
        if (!g.Finished)
        {
            if (!g.Work.IsCompleted) return;
            g.Bake = g.Work.IsCompletedSuccessfully ? g.Work.Result : null;
            BakeMs += g.BakeMs; g.BakeMs = 0;   // this block repeats while FinishStep runs over frames
            if (g.Bake == null || g.Bake.Refused != null)
            {
                Refuse("body bake: " + (g.Bake?.Refused ?? "failed"));
                BodiesRefused++;
                g.Bake?.Release();
                ReleaseFree(g);
                g.Finished = g.Failed = true;
                b.Building = null;
                return;
            }
            if (!g.Bake.FinishStep(builder, FinishBudgetMs)) return;
            if (g.Bake.Refused != null) { Refuse("body bake: " + g.Bake.Refused); BodiesRefused++; ReleaseFree(g); g.Finished = g.Failed = true; b.Building = null; return; }
            g.Finished = true;
            g.LoopOf = new int[g.Keys.Length];
            Array.Fill(g.LoopOf, -2);
            Keys = g.Seq.Count;
            TextureBytes = g.Bake.TextureBytes;
            FixFree(b, g);
            GD.Print($"pc bake: {Piece(b.Gender, g.IsBase)}: {g.Seq.Count} of {g.Keys.Length} keys, {g.Bake.TexWidth}x{g.Bake.TexHeight} ({g.Bake.TextureBytes / 1048576.0:F1} MB)");
            return;
        }
        if (!g.FreeReady) return;
        if (b.Current != null) b.Retired.Add(b.Current);
        b.Current = g;
        b.Building = null;
        DropRetired(b);
    }

    /// <summary>The generation's library, <see cref="LibraryBudgetMs"/> a frame: the body's clips, the baked ones as
    /// copies with no bone track (a key's while the bake is read, <see cref="FixFree"/> after).</summary>
    static void BuildFree(Body b, Gen g)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        while (g.FreeAt < g.FreeTodo.Length)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds > LibraryBudgetMs) return;
            var name = g.FreeTodo[g.FreeAt++];
            if (g.Free.HasAnimation(name)) continue;
            var a = b.Lib.GetAnimation(name);
            if (a == null) continue;
            AddFree(b, g, name, a);
        }
        g.FreeReady = true;
        g.FreeTodo = null;
    }

    /// <summary>One clip into the generation's library: its copy with no bone track when the bake has it (the keys
    /// before the bake ends: the worker fills <see cref="Gen.Seq"/>), else the body's clip.</summary>
    static void AddFree(Body b, Gen g, StringName name, Godot.Animation a)
    {
        string key = name;
        if (!(g.Finished ? g.Seq.ContainsKey(key) : g.KeySet.Contains(key))) { g.Free.AddAnimation(name, a); return; }
        g.Free.AddAnimation(name, PoseFreeOf(b, a));
        if (!g.Finished) g.Posed.Add((name, key));
    }

    /// <summary>The bake ended (main thread, its keys in <see cref="Gen.Seq"/>): a name taken as baked that the bake has
    /// no clip for gets the body's clip back.</summary>
    static void FixFree(Body b, Gen g)
    {
        foreach (var (name, key) in g.Posed)
            if (!g.Seq.ContainsKey(key) && b.Lib.GetAnimation(name) is { } a)
            {
                g.Free.RemoveAnimation(name);
                g.Free.AddAnimation(name, a);
            }
        g.Posed = null;
        g.KeySet = null;
    }

    static void ReleaseFree(Gen g)
    {
        g.Free?.Dispose();
        g.Free = null;
    }

    static Godot.Animation PoseFreeOf(Body b, Godot.Animation a)
    {
        if (b.PoseFree.TryGetValue(a, out var c)) return c;
        c = (Godot.Animation)a.Duplicate();
        for (int t = c.GetTrackCount() - 1; t >= 0; t--)
            if (c.TrackGetType(t) is Godot.Animation.TrackType.Position3D or Godot.Animation.TrackType.Rotation3D or Godot.Animation.TrackType.Scale3D)
                c.RemoveTrack(t);
        return b.PoseFree[a] = c;
    }

    void DropRetired(Body b)
    {
        for (int i = b.Retired.Count - 1; i >= 0; i--)
        {
            var g = b.Retired[i];
            if (g.Users > 0) continue;
            ReleaseGen(g);
            b.Retired.RemoveAt(i);
        }
    }

    static void ReleaseGen(Gen g)
    {
        foreach (var c in g.Convs.Values)
        {
            c.Mesh?.Dispose();
            // a conversion still on its worker: its arrays are let go once it ends
            c.Work?.ContinueWith(static t => { if (t.IsCompletedSuccessfully && t.Result?.Arrays is { } a) lock (EngineCalls.Gate) if (!EngineCalls.Closed) a.Dispose(); }, TaskScheduler.Default);
            c.Work = null;
        }
        g.Convs.Clear();
        g.SkinConvs.Clear();
        foreach (var o in g.Own.Values) o.Copy?.Dispose();
        g.Own.Clear();
        g.Bake?.Release();
        g.Free?.Dispose();
        g.Free = null;
    }

    /// <summary>A sequence the bake lacks was played: the next generation takes it in (after <see cref="RebakeDelay"/>).</summary>
    void Saw(Body b, string key)
    {
        // the library's test last: the common case (a key seen or baked already) makes no engine call
        if (string.IsNullOrEmpty(key) || b.Seen.Contains(key) || InAGen(b, key) || !b.Lib.HasAnimation(key)) return;
        b.Seen.Add(key);
        KeysSeen++;
        // kept at once: the next session's first bake takes it in even when this one ends before the rebake
        b.SeenDirty = true;
        WriteSeen(b);
        if (double.IsPositiveInfinity(b.RebakeAt)) b.RebakeAt = AnimClock.Now + RebakeDelay;
    }

    // ---- players ----

    /// <summary>One other player's body: on the bake or the skeleton.</summary>
    internal sealed class Slot
    {
        internal RemoteBakes Owner;
        internal RemotePc Pc;
        internal Node3D Visual;
        internal Skeleton3D Skel;
        internal byte Gender;
        internal Look.FaceTexture Face;
        internal Gen Gen;
        internal BakedPlayer Player;
        internal readonly List<Saved> Saved = new();
        // each mesh's skeleton path as it was before its first swap (read once: the getter makes a NodePath a time)
        internal readonly Dictionary<MeshInstance3D, NodePath> SkelPaths = new();
        internal readonly List<(BoneAttachment3D Att, int Bone)> Atts = new();
        // the Gen.SkinConvs entries ConvOf made for this player's meshes (DropSkinKeys)
        internal readonly List<(Gen Gen, Mesh Mesh, Skin Skin)> SkinKeys = new();
        internal int SkelChildren = -1;
        // the last play: when, its blend and speed (the quiet test)
        internal double BegunAt = double.NegativeInfinity;
        internal float BegunBlend;
        internal double RetryAt;
        internal bool MirrorDue;
        internal float MirrorFade;
        internal int ResyncFrames;
        internal double NextResync;
        internal float SeenSpeed;
        // the clip of the last play (Begun): the AnimationPlayer's assigned one, read without its StringName getter; null
        // until the first play after the swap, when the getter is read once
        internal string Key;
        internal bool Gone;
        public bool Baked => Player != null;

        /// <summary>The player played <paramref name="key"/> with a blend of <paramref name="blend"/> seconds (RemotePc's
        /// SequenceBegun, after the AnimationPlayer's Play).</summary>
        public void Begun(string key, float blend) => Owner.Begun(this, key, blend);

        /// <summary>Back to the skeleton now (something is about to change the look or read the bones as the skeleton
        /// route makes them).</summary>
        public void Unbake() => Owner.Unbake(this);

        /// <summary>A bone attachment on the skeleton was pointed at another bone (a weapon drawn or sheathed,
        /// EquipApplier.WeaponRig): the bake reads the attachments' bones again at its next frame.</summary>
        public void Rescan() => SkelChildren = -1;
    }

    internal sealed class Saved
    {
        public MeshInstance3D Mi;
        public Mesh Mesh;
        public Skin Skin;
        public NodePath Skeleton;
        public Aabb Aabb;
        public Material Override;
        public Material[] Surfaces;
        public bool HadFade;
        public Variant Fade;
        public readonly List<Material> OwnSources = new();
    }

    static readonly NodePath NoSkeleton = new("");
    /// <summary>The AnimationPlayer's default library's name (one wrapper, not one per swap).</summary>
    static readonly StringName DefaultLib = new("");

    internal Slot Add(RemotePc pc, Node3D visual, byte gender, Look.FaceTexture face)
    {
        if (!Settings.BakedRemoteAnimation || pc == null || visual == null) return null;
        var skel = visual.GetNodeOrNull<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        if (skel == null) return null;
        var s = new Slot { Owner = this, Pc = pc, Visual = visual, Skel = skel, Gender = gender, Face = face };
        slots.Add(s);
        byVisual[visual.GetInstanceId()] = s;
        return s;
    }

    /// <summary>The player's face texture changed (its face item): kept for the swaps.</summary>
    internal static void SetFace(Slot s, Look.FaceTexture face) { if (s != null) s.Face = face; }

    /// <summary>The player left: its references are let go (its nodes go with it, nothing is restored).</summary>
    internal void Remove(Slot s)
    {
        if (s == null || s.Gone) return;
        s.Gone = true;
        slots.Remove(s);
        byVisual.Remove(s.Visual.GetInstanceId());
        if (s.Player != null) { BakedPlayer.Unbind(s.Skel); ReleaseRefs(s); s.Player = null; BoostMaterials.Swapped(s.Visual); }
        DropSkinKeys(s, null);
    }

    /// <summary>Drops the player's <see cref="Gen.SkinConvs"/> entries but those of <paramref name="keep"/> (its meshes as
    /// swapped in now, on its current generation). Only the keys go: the Conv is the generation's conversion of the mesh
    /// (Gen.Convs, shared by every player wearing it, released with the generation) and the skin is the player's mesh's own.</summary>
    static void DropSkinKeys(Slot s, List<Saved> keep)
    {
        for (int i = s.SkinKeys.Count - 1; i >= 0; i--)
        {
            var (g, m, skin) = s.SkinKeys[i];
            if (keep != null && g == s.Gen && Wears(keep, m, skin)) continue;
            g.SkinConvs.Remove((m, skin));
            s.SkinKeys.RemoveAt(i);
        }
    }

    static bool Wears(List<Saved> saved, Mesh m, Skin skin)
    {
        foreach (var sv in saved) if (sv.Mesh == m && sv.Skin == skin) return true;
        return false;
    }

    /// <summary>The kept mesh and skin entries over every generation (the checks).</summary>
    internal int SkinConvCount()
    {
        int n = 0;
        foreach (var b in bodies)
            if (b != null)
                for (int i = 0, k = GenCount(b); i < k; i++) n += GenAt(b, i)?.SkinConvs.Count ?? 0;
        return n;
    }

    /// <summary>The player whose body <paramref name="n"/> is or is under goes back to the skeleton (an effect is about to
    /// change its materials).</summary>
    public static void Leave(Node n)
    {
        if (byVisual.Count == 0) return;
        for (int depth = 0; n != null && depth < 8; depth++, n = n.GetParent())
            if (byVisual.TryGetValue(n.GetInstanceId(), out var s)) { s.Owner.Unbake(s); return; }
    }

    void Begun(Slot s, string key, float blend)
    {
        s.BegunAt = AnimClock.Now;
        s.BegunBlend = blend;
        s.Key = key;
        if (s.Gen != null && key != null && s.Gen.Seq.ContainsKey(key))
        {
            if (s.Player != null) { s.MirrorDue = true; s.MirrorFade = blend; s.ResyncFrames = 2; }
            return;
        }
        if (BodyOf(s.Gender, out var b)) Saw(b, key);
        // the player's blend from the baked clip needs its bone tracks: the skeleton route before the player processes
        if (s.Player != null) Unbake(s);
    }

    public override void _Process(double delta)
    {
        long tp = System.Diagnostics.Stopwatch.GetTimestamp();
        AnimClock.Tick(delta);
        double now = AnimClock.Now;
        foreach (var b in bodies) if (b != null) Advance(b);
        int baked = 0, swaps = 0;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = slots.Count - 1; i >= 0; i--)
        {
            var s = slots[i];
            if (!GodotObject.IsInstanceValid(s.Visual) || !GodotObject.IsInstanceValid(s.Pc.Anim)) { Remove(s); continue; }
            if (s.Player != null)
            {
                Follow(s, now);
                if (s.Player != null) baked++;
                continue;
            }
            if (swaps >= SwapsPerFrame || now < s.RetryAt) continue;
            // one swap a frame at least; a further one only while the frame's swaps so far took under SwapBudgetMs, so a
            // swap over the budget is the frame's last (the census's swap_steps and swap_worst show a swap's cost)
            if (swaps > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds > SwapBudgetMs) continue;
            if (!BodyOf(s.Gender, out var body) || body.Current is not { Usable: true } gen) continue;
            if (!Quiet(s, now)) continue;
            swaps++;
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            if (BakeIn(s, gen, now)) baked++;
            else { Retries++; RetryBytes += GC.GetAllocatedBytesForCurrentThread() - a0; }
        }
        BakedNow = baked;
        BakedFrames += baked;
        SkeletonFrames += slots.Count - baked;
        // the bake's own main-thread time a frame (what the skeletons' work moved to, beside the GPU's skinning)
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(tp).TotalMilliseconds;
        ProcessMs += ms; ProcessFrames++;
        QueueCheck();
        if (ms > MaxProcessMs) MaxProcessMs = ms;
    }

    bool Quiet(Slot s, double now)
    {
        var p = s.Pc.Anim;
        float speed = Math.Max(Math.Abs(p.GetPlayingSpeed()), 0.05f);
        return now - s.BegunAt >= Math.Max(0.15, s.BegunBlend / speed + 0.1);
    }

    /// <summary>A baked player's frame: the bake's clock state, its AnimationPlayer followed, the hung bones set.</summary>
    void Follow(Slot s, double now)
    {
        var p = s.Pc.Anim;
        float speed = p.GetPlayingSpeed();
        if (s.MirrorDue || speed != s.SeenSpeed || (s.ResyncFrames > 0 && --s.ResyncFrames == 0) || now >= s.NextResync)
        {
            float fade = s.MirrorDue ? s.MirrorFade : 0f;
            s.MirrorDue = false;
            if (!MirrorNow(s, now, fade)) { Unbake(s); return; }
        }
        s.Player.Update(now);
        if (s.Skel.GetChildCount() != s.SkelChildren && !ScanAttachments(s)) { Unbake(s); return; }
        for (int k = 0; k < s.Atts.Count; k++)
        {
            var (att, bone) = s.Atts[k];
            if (!GodotObject.IsInstanceValid(att)) { s.SkelChildren = -1; continue; }
            att.Transform = s.Player.BoneGlobal(bone, now);
        }
    }

    /// <summary>The bake takes the AnimationPlayer's clip, position, speed and play state; a blend of
    /// <paramref name="blend"/> seconds of the player's (its SpeedScale's time) into a new clip. False when the player
    /// is on a clip the bake lacks or has none. During a BLEND's hold the source fading out plays on at its speed
    /// (<see cref="BakedPlayer.Mirror"/>'s held), as the skeleton route's blend list plays it.</summary>
    bool MirrorNow(Slot s, double now, float blend)
    {
        var p = s.Pc.Anim;
        string key = s.Key ??= p.AssignedAnimation;
        if (string.IsNullOrEmpty(key) || !s.Gen.Seq.TryGetValue(key, out int seq)) return false;
        bool playing = p.IsPlaying();
        if (!playing && p.CurrentAnimationLength <= 0 && string.IsNullOrEmpty(p.CurrentAnimation)) return false;
        float speed = p.GetPlayingSpeed();
        float scale = (float)p.SpeedScale;
        int loop = s.Gen.LoopOf[seq];
        if (loop == -2)
        {
            var a = s.Gen.Free.GetAnimation(key);
            s.Gen.LoopOf[seq] = loop = a == null ? AnimBake.LoopHold : a.LoopMode switch
            {
                Godot.Animation.LoopModeEnum.Linear => AnimBake.LoopRepeat,
                Godot.Animation.LoopModeEnum.Pingpong => AnimBake.LoopPingPong,
                _ => AnimBake.LoopHold,
            };
        }
        // a BLEND's held destination (RemotePc.PlayBlended) plays at speed 0: mirrored as held, at the SpeedScale's rate
        bool held = playing && speed == 0 && scale != 0;
        float rate = held ? scale : playing ? speed : (s.SeenSpeed != 0 ? s.SeenSpeed : 1f);
        // the player's blend runs on its SpeedScale's time; Mirror's fade on the clip's (it divides by the rate)
        float fade = blend <= 0 ? 0 : blend * Math.Abs(rate) / Math.Max(Math.Abs(scale), 1e-3f);
        s.Player.Mirror(seq, p.CurrentAnimationPosition, rate, playing && !held, now, fade, loop, held);
        s.SeenSpeed = speed;
        s.NextResync = now + ResyncEvery;
        return true;
    }

    // ---- the swaps ----

    // a swap's lists, reused (a refused swap retries every 0.1-5 s per player)
    readonly List<MeshInstance3D> meshes = new();
    readonly List<(MeshInstance3D Mi, Conv Conv)> planScratch = new();

    bool BakeIn(Slot s, Gen gen, double now)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), tl = t0;
        string why = Blocked(s, gen, meshes, out string clip);
        Lap(0, ref tl);
        if (why != null)
        {
            Refuse(why);
            if (why == ClipNotBaked && BodyOf(s.Gender, out var b)) Saw(b, clip);
            s.RetryAt = now + 0.5;
            return false;
        }
        // the meshes the body draws (its own and its items', and their glow twins, as Blocked collected them), each
        // converted to the bake
        var plan = planScratch;
        plan.Clear();
        bool pending = false;
        foreach (var mi in meshes)
        {
            if (mi.Skin == null) continue;   // a rigid mesh (on a bone attachment, set from the bake each frame)
            // on the skeleton, or a mesh's shadow-caster twin (ModelBuilder.Attached: its child, the same mesh and skin)
            if (mi.GetParent() != s.Skel && !(mi.GetParent() is MeshInstance3D pm && pm.GetParent() == s.Skel && pm.Mesh == mi.Mesh && pm.Skin == mi.Skin))
            { Refuse("skinned mesh off the skeleton"); s.RetryAt = now + 5; return false; }
            var c = ConvOf(s, gen, mi);
            if (c.Refused != null) { Refuse(c.Refused); ItemsRefused++; s.RetryAt = now + 5; return false; }
            if (c.Mesh == null) pending = true;   // its arrays on a worker: the other meshes start theirs, then a retry
            else plan.Add((mi, c));
        }
        if (pending) { ItemsWaited++; s.RetryAt = now + 0.1; return false; }
        if (plan.Count == 0) { s.RetryAt = now + 5; return false; }
        Lap(1, ref tl);
        // every material each mesh draws has a baked form
        foreach (var (mi, _) in plan)
        {
            if (mi.MaterialOverride != null && !OwnFormOk(gen, mi.MaterialOverride)) { Refuse("override material"); s.RetryAt = now + 5; return false; }
            for (int k = 0; k < mi.GetSurfaceOverrideMaterialCount(); k++)
                if (mi.GetSurfaceOverrideMaterial(k) is { } so && !OwnFormOk(gen, so)) { Refuse("surface override material"); s.RetryAt = now + 5; return false; }
        }
        if (!ScanAttachments(s)) { Refuse("skinned mesh on a bone"); s.RetryAt = now + 5; return false; }
        Lap(2, ref tl);

        s.Face?.Release();
        Lap(3, ref tl);
        var rids = new Rid[plan.Count];
        s.Saved.Clear();
        if (s.SkelPaths.Count > 4 * plan.Count) s.SkelPaths.Clear();   // the meshes of looks the player no longer wears
        for (int j = 0; j < plan.Count; j++)
        {
            var (mi, c) = plan[j];
            if (!s.SkelPaths.TryGetValue(mi, out var skelPath)) s.SkelPaths[mi] = skelPath = mi.Skeleton;
            var sv = new Saved
            {
                Mi = mi, Mesh = mi.Mesh, Skin = mi.Skin, Skeleton = skelPath, Aabb = mi.CustomAabb, Override = mi.MaterialOverride,
                Surfaces = new Material[mi.GetSurfaceOverrideMaterialCount()], HadFade = mi.HasMeta(NodeFade.Meta),
            };
            for (int k = 0; k < sv.Surfaces.Length; k++) sv.Surfaces[k] = mi.GetSurfaceOverrideMaterial(k);
            if (sv.HadFade) sv.Fade = mi.GetMeta(NodeFade.Meta);
            s.Saved.Add(sv);
            mi.Mesh = c.Mesh;
            ActorPick.MeshesSet++;
            mi.Skin = null;
            mi.Skeleton = NoSkeleton;
            mi.CustomAabb = c.Bounds;
            CharacterAlphaSort.Rebox(mi);
            if (sv.Override != null) mi.MaterialOverride = OwnRef(gen, sv, sv.Override);
            for (int k = 0; k < sv.Surfaces.Length; k++)
                if (sv.Surfaces[k] is { } so) mi.SetSurfaceOverrideMaterial(k, OwnRef(gen, sv, so));
            if (sv.HadFade && ModelBuilder.BakedForm(sv.Fade.As<Shader>()) is { } fade) mi.SetMeta(NodeFade.Meta, fade);
            rids[j] = mi.GetInstance();
        }
        BoostMaterials.Swapped(s.Visual);   // a colour boost writes the baked copies now
        Lap(4, ref tl);
        var p = s.Pc.Anim;
        p.RemoveAnimationLibrary(DefaultLib);
        p.AddAnimationLibrary(DefaultLib, gen.Free);
        Lap(5, ref tl);
        s.Player = new BakedPlayer(gen.Bake, rids);
        foreach (var sv in s.Saved) BakedPlayer.Owners.AddOrUpdate(sv.Mi, s.Player);
        s.Player.Bind(s.Skel);
        s.Gen = gen;
        gen.Users++;
        Lap(6, ref tl);
        s.SeenSpeed = p.GetPlayingSpeed();
        if (!MirrorNow(s, AnimClock.Now, 0f)) { Unbake(s); return false; }
        Lap(7, ref tl);
        s.Face?.Restore();
        Lap(8, ref tl);
        s.SkelChildren = -1;
        ScanAttachments(s);
        for (int k = 0; k < s.Atts.Count; k++) s.Atts[k].Att.Transform = s.Player.BoneGlobal(s.Atts[k].Bone, now);
        DropSkinKeys(s, s.Saved);   // the entries of a look the player no longer wears, or of an older generation
        Lap(9, ref tl);
        SwapsIn++;
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        SwapMs += ms;
        if (ms > MaxSwapMs) MaxSwapMs = ms;
        return true;
    }

    static bool OwnFormOk(Gen gen, Material m)
    {
        if (gen.Own.ContainsKey(m)) return true;
        if (m is not ShaderMaterial sm) return false;
        return ModelBuilder.IsBakedForm(sm.Shader) || ModelBuilder.BakedForm(sm.Shader) != null;
    }

    /// <summary>The refusal of a clip the bake lacks (its key is taken as seen).</summary>
    const string ClipNotBaked = "clip not baked";

    /// <summary>Why the player cannot go onto the bake now (null when it can); <paramref name="meshes"/> gets the meshes
    /// the body draws once the clip checks pass.</summary>
    static string Blocked(Slot s, Gen gen, List<MeshInstance3D> meshes, out string key)
    {
        meshes.Clear();
        key = null;
        var pc = s.Pc;
        if (pc.Ridee != null || pc.Mount != null) return "riding";
        if (pc.HitFlashMaterials.Count > 0) return "hit flash";
        if (pc.DyeCycles is { Count: > 0 }) return "dye cycle";
        // the AnimationPlayer's clip, read once per swap: the bake follows the plays after it (Begun)
        s.Key = key = pc.Anim.AssignedAnimation;
        if (string.IsNullOrEmpty(key)) return "no clip";
        if (!gen.Seq.ContainsKey(key)) return ClipNotBaked;
        AnimBake.Collect(s.Skel, meshes);
        foreach (var mi in meshes)
        {
            if (NodeFade.Active(mi)) return "fading";
            if (ChaosLayers.Top(mi) != null) return "chaos light";
            if (TextureOverrideEffect.Touches(mi)) return "texture override";
        }
        return null;
    }

    /// <summary>The bake's copy of an instance material (refcounted per source within the generation).</summary>
    static Material OwnRef(Gen gen, Saved sv, Material m)
    {
        if (!gen.Own.TryGetValue(m, out var o))
        {
            var copy = gen.Bake.BakedCopyOwn(m);
            if (copy == null) return m;
            gen.Own[m] = o = new OwnCopy { Copy = copy };
        }
        o.Refs++;
        sv.OwnSources.Add(m);
        return o.Copy;
    }

    /// <summary>Back to the skeleton: the meshes, skins and materials as they were, the body's own library.</summary>
    void Unbake(Slot s)
    {
        if (s.Player == null) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        BakedPlayer.Pose(s.Skel);   // the skeleton at the pose drawn, for what the skeleton route reads before its first process
        s.Face?.Release();
        // a fade running on the baked materials ends here and is made again on the restored ones
        // the factor from a mesh that holds it: a mesh the fade inherits on, or one hidden at its start (its cast only
        // taken), holds none, so when no baked mesh does it is read from the player's other meshes (a worn rigid item fading
        // with them), and the restore puts it back the same frame; a fade no mesh holds a factor of is put on again at 0
        // (an inherited one draws nothing below 1 alike)
        bool fading = false;
        float? alpha = null;
        foreach (var sv in s.Saved)
        {
            if (!GodotObject.IsInstanceValid(sv.Mi) || !NodeFade.Active(sv.Mi)) continue;
            fading = true;
            if ((alpha = NodeFade.AlphaOf(sv.Mi)) != null) break;
        }
        if (fading) { alpha ??= NodeFade.AlphaUnder(s.Visual) ?? 0f; NodeFade.Set(s.Visual, 1f, true); }
        foreach (var sv in s.Saved)
        {
            var mi = sv.Mi;
            if (!GodotObject.IsInstanceValid(mi)) continue;
            BakedPlayer.Owners.Remove(mi);
            mi.Mesh = sv.Mesh;
            ActorPick.MeshesSet++;
            mi.Skin = sv.Skin;
            mi.Skeleton = sv.Skeleton;
            mi.CustomAabb = sv.Aabb;
            CharacterAlphaSort.Rebox(mi);
            mi.MaterialOverride = sv.Override;
            for (int k = 0; k < sv.Surfaces.Length && k < mi.GetSurfaceOverrideMaterialCount(); k++) mi.SetSurfaceOverrideMaterial(k, sv.Surfaces[k]);
            if (sv.HadFade) mi.SetMeta(NodeFade.Meta, sv.Fade);
        }
        BakedPlayer.Unbind(s.Skel);
        var p = s.Pc.Anim;
        if (GodotObject.IsInstanceValid(p) && BodyOf(s.Gender, out var b))
        {
            p.RemoveAnimationLibrary(DefaultLib);
            p.AddAnimationLibrary(DefaultLib, b.Lib);
        }
        if (alpha is { } al && al < 1f) NodeFade.Set(s.Visual, al, false);
        s.Face?.Restore();
        ReleaseRefs(s);
        BoostMaterials.Swapped(s.Visual);   // the baked copies went (freed when no body uses them): a colour boost gathers again
        s.Player = null;
        s.Atts.Clear();
        s.SkelChildren = -1;
        s.RetryAt = AnimClock.Now + 0.5;
        SwapsOut++;
        SwapMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    void ReleaseRefs(Slot s)
    {
        var gen = s.Gen;
        if (gen == null) return;
        foreach (var sv in s.Saved)
            foreach (var m in sv.OwnSources)
                if (gen.Own.TryGetValue(m, out var o) && --o.Refs <= 0)
                {
                    if (o.Copy != m) o.Copy.Dispose();
                    gen.Own.Remove(m);
                }
        s.Saved.Clear();
        gen.Users--;
        if (BodyOf(s.Gender, out var b) && b.Retired.Contains(gen)) DropRetired(b);
    }

    /// <summary>The bones hung on the skeleton (a weapon's, an effect's attachment); false when one holds a skinned mesh.</summary>
    static bool ScanAttachments(Slot s)
    {
        s.Atts.Clear();
        int n = s.Skel.GetChildCount();
        s.SkelChildren = n;
        for (int i = 0; i < n; i++)
        {
            var c = s.Skel.GetChild(i);
            if (c is BoneAttachment3D att && !att.UseExternalSkeleton && !att.OverridePose)
            {
                int bone = att.BoneIdx >= 0 ? att.BoneIdx : s.Skel.FindBone(att.BoneName);
                if (bone < 0 || !s.Player?.CanPoseBone(bone) == true) continue;
                if (HasSkinned(att)) return false;
                s.Atts.Add((att, bone));
            }
            else if (c is MeshInstance3D mi && mi.Skin != null && s.Player != null && !BakedPlayer.Owners.TryGetValue(mi, out _))
                return false;   // a skinned mesh added while baked (a new item): the skeleton route draws it
        }
        return true;
    }

    static bool HasSkinned(Node n)
    {
        for (int i = 0; i < n.GetChildCount(); i++)
        {
            var c = n.GetChild(i);
            if (c is Skeleton3D) continue;
            if (c is MeshInstance3D mi && mi.Skin != null) return true;
            if (HasSkinned(c)) return true;
        }
        return false;
    }

    // ---- mesh conversion ----

    /// <summary>
    /// <paramref name="mi"/>'s mesh on the bake: each vertex's bones become the bake's entries for them, and its position,
    /// normal and tangent are moved from the mesh's binds to the entries' (C = entry inverse bind * mesh bind; the vertex
    /// takes the weighted sum, exact when the bones' corrections agree, the error kept). One per mesh and generation.
    /// </summary>
    Conv ConvOf(Slot s, Gen gen, MeshInstance3D mi)
    {
        var skin = mi.Skin;
        if (mi.Mesh is not ArrayMesh src) return new Conv { Refused = "not an array mesh" };
        if (!mi.Transform.IsEqualApprox(Transform3D.Identity)) return new Conv { Refused = "mesh offset" };
        if (gen.SkinConvs.TryGetValue((src, skin), out var known))
        {
            if (known.Work != null) Finish(gen, known);
            return known;
        }
        var r = ConvOfBinds(gen, mi, src, skin, out bool byIndex);
        if (byIndex) { gen.SkinConvs[(src, skin)] = r; s.SkinKeys.Add((gen, src, skin)); }
        return r;
    }

    Conv ConvOfBinds(Gen gen, MeshInstance3D mi, ArrayMesh src, Skin skin, out bool byIndex)
    {
        byIndex = true;
        int nb = skin.GetBindCount();
        var entry = new int[nb];
        var corr = new Transform3D[nb];
        var bake = gen.Bake;
        for (int k = 0; k < nb; k++)
        {
            int bone = skin.GetBindBone(k);
            if (bone < 0) { byIndex = false; bone = s_FindBone(mi, skin.GetBindName(k)); }
            if (bone < 0 || bone >= bake.BoneEntry.Length || bake.BoneEntry[bone] < 0) return new Conv { Refused = "bone not baked" };
            int e = bake.BoneEntry[bone];
            entry[k] = e;
            corr[k] = bake.InverseBindOf(e) * skin.GetBindPose(k);
        }
        if (!gen.Convs.TryGetValue(src, out var c)) gen.Convs[src] = c = ConvertMesh(gen, src, entry, corr);
        if (c.Work != null) Finish(gen, c);
        if (c.Refused != null) return c;
        if (!SameBinds(c, entry, corr)) return new Conv { Refused = "skin differs on a shared mesh" };
        return c;   // Mesh null: still converting
    }

    static int s_FindBone(MeshInstance3D mi, StringName name) => mi.GetParent() is Skeleton3D sk ? sk.FindBone(name) : -1;

    static bool SameBinds(Conv c, int[] entry, Transform3D[] corr)
    {
        if (c.Entry.Length != entry.Length) return false;
        for (int k = 0; k < entry.Length; k++)
            if (c.Entry[k] != entry[k] || !c.Correction[k].IsEqualApprox(corr[k])) return false;
        return true;
    }

    const long CustomMask = (long)(Mesh.ArrayFormat.FormatCustom0 | Mesh.ArrayFormat.FormatCustom1 | Mesh.ArrayFormat.FormatCustom2 | Mesh.ArrayFormat.FormatCustom3);

    /// <summary>
    /// Starts <paramref name="src"/>'s conversion: the checks and the material on the main thread, the arrays on a worker
    /// from the model mesh it was built from (reading a built mesh's surface back waits on the renderer). A mesh with no
    /// known model source is refused (it stays on the skeleton). <see cref="Finish"/> makes the mesh once the worker is done.
    /// </summary>
    static Conv ConvertMesh(Gen gen, ArrayMesh src, int[] entry, Transform3D[] corr)
    {
        var c = new Conv { Entry = entry, Correction = corr };
        if (!ModelBuilder.SourceOf(src, out var m)) { c.Refused = "mesh with no model source"; return c; }
        if (!m.Skinned) { c.Refused = "unskinned model mesh"; return c; }
        c.Source = m;
        if (src.GetBlendShapeCount() > 0) { c.Refused = "blend shapes"; return c; }
        if (src.GetSurfaceCount() != 1) { c.Refused = "surface count"; return c; }
        long fmt = (long)src.SurfaceGetFormat(0);
        if ((fmt & CustomMask) != 0) { c.Refused = "custom vertex format"; return c; }
        if ((fmt & (long)Mesh.ArrayFormat.FlagUse8BoneWeights) != 0) { c.Refused = "8 bone weights"; return c; }
        var mat = src.SurfaceGetMaterial(0);
        c.Baked = mat == null ? null : gen.Bake.BakedCopy(mat);
        if (mat != null && c.Baked == null) { c.Refused = "no baked material form"; return c; }
        c.Work = Task.Run(() =>
        {
            try { lock (EngineCalls.Gate) return EngineCalls.Closed ? null : ConvertArrays(m, entry, corr); }
            catch (Exception e) { EngineCalls.Warn($"pc bake item: {e.Message}"); return null; }
        });
        return c;
    }

    /// <summary>The converted arrays of a model mesh (worker thread, no engine object): each vertex's bones become the
    /// bake's entries, its position, normal and tangent move by the weighted mean of its bones' corrections.</summary>
    static Converted ConvertArrays(ModelMesh m, int[] entry, Transform3D[] corr)
    {
        var r = new Converted();
        var arrays = ModelBuilder.MeshArrays(m, out r.Format, uv2: ModelBuilder.DetailOnUv2(m));
        var pos = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var nrm = arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var tan = arrays[(int)Mesh.ArrayType.Tangent].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        int nv = pos.Length;
        if (bones.Length != nv * 4 || weights.Length != nv * 4) { r.Refused = "bone arrays"; arrays.Dispose(); return r; }
        var sb = new Aabb(nv > 0 ? pos[0] : Vector3.Zero, Vector3.Zero);
        foreach (var v in pos) sb = sb.Expand(v);
        float size = Math.Max(sb.GetLongestAxisSize(), 1e-3f);
        var outBones = new int[bones.Length];
        for (int v = 0; v < nv; v++)
        {
            Vector3 bx = default, by = default, bz = default, o = default;
            float wsum = 0;
            int first = -1;
            for (int j = 0; j < 4; j++)
            {
                float w = weights[v * 4 + j];
                int k = bones[v * 4 + j];
                if (w <= 0) continue;
                if ((uint)k >= (uint)corr.Length) { r.Refused = "bone index past the skin"; arrays.Dispose(); return r; }
                var t = corr[k];
                bx += t.Basis.Column0 * w; by += t.Basis.Column1 * w; bz += t.Basis.Column2 * w; o += t.Origin * w;
                wsum += w;
                outBones[v * 4 + j] = entry[k];
                if (first < 0) first = entry[k];
            }
            // a slot with no weight points at a bone the vertex uses (any entry is drawn with weight 0)
            for (int j = 0; j < 4; j++) if (weights[v * 4 + j] <= 0) outBones[v * 4 + j] = first < 0 ? 0 : first;
            if (wsum <= 0) continue;
            var M = new Transform3D(new Basis(bx / wsum, by / wsum, bz / wsum), o / wsum);
            var p0 = pos[v];
            var p1 = M * p0;
            // the move from each bone's own correction to the mean one (zero when the mesh's binds are the bake's)
            for (int j = 0; j < 4; j++)
            {
                if (weights[v * 4 + j] <= 0) continue;
                float d = (corr[bones[v * 4 + j]] * p0 - p1).Length() / size;
                if (d > r.Err) r.Err = d;
            }
            pos[v] = p1;
            if (nrm != null) nrm[v] = (M.Basis * nrm[v]).Normalized();
            if (tan != null)
            {
                var tv = (M.Basis * new Vector3(tan[v * 4], tan[v * 4 + 1], tan[v * 4 + 2])).Normalized();
                tan[v * 4] = tv.X; tan[v * 4 + 1] = tv.Y; tan[v * 4 + 2] = tv.Z;
            }
            if (!r.BoxSet) { r.Box = new Aabb(p1, Vector3.Zero); r.BoxSet = true; } else r.Box = r.Box.Expand(p1);
        }
        arrays[(int)Mesh.ArrayType.Vertex] = pos;
        if (nrm != null) arrays[(int)Mesh.ArrayType.Normal] = nrm;
        if (tan != null) arrays[(int)Mesh.ArrayType.Tangent] = tan;
        arrays[(int)Mesh.ArrayType.Bones] = outBones;
        r.Arrays = arrays;
        return r;
    }

    /// <summary>Makes a started conversion's mesh once its worker is done (main thread); false while it runs.</summary>
    static bool Finish(Gen gen, Conv c)
    {
        if (!c.Work.IsCompleted) return false;
        var r = c.Work.IsCompletedSuccessfully ? c.Work.Result : null;
        c.Work = null;
        if (r == null || r.Refused != null) { c.Refused = r?.Refused ?? "item conversion failed"; r?.Arrays?.Dispose(); return true; }
        if (r.Err > MaxBindError) MaxBindError = r.Err;
        if (r.Err > BindTolerance) { c.Refused = "item binds differ from the body's"; r.Arrays.Dispose(); return true; }
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, r.Arrays, null, null, (Mesh.ArrayFormat)r.Format);
        r.Arrays.Dispose();
        if (c.Baked != null) mesh.SurfaceSetMaterial(0, c.Baked);
        // the bake's bound (the body over every clip) grown by the part's own reach past it at rest
        var bounds = gen.Bake.Bounds;
        if (r.BoxSet) bounds = bounds.Merge(r.Box).Grow(r.Box.GetLongestAxisSize() * 0.5f);
        mesh.CustomAabb = bounds;
        c.Mesh = mesh;
        ActorPick.Register(mesh, c.Source);
        c.Bounds = bounds;
        ItemsConverted++;
        return true;
    }

    public override void _ExitTree()
    {
        // a body's bake still being made: its work stops, and the bake it hands back is let go
        exitStop.Cancel();
        exitStop = new System.Threading.CancellationTokenSource();
        foreach (var s in slots.ToArray()) Remove(s);
        foreach (var b in bodies)
        {
            if (b == null) continue;
            if (GodotObject.IsInstanceValid(b.Lib)) b.Lib.AnimationAdded -= b.Added;
            for (int i = 0, n = GenCount(b); i < n; i++)
                if (GenAt(b, i) is not { } g) continue;
                else if (g.Finished) ReleaseGen(g);
                else
                {
                    ReleaseFree(g);   // its library, built while its bake is read
                    g.Work?.ContinueWith(static t =>
                    {
                        if (t.IsCompletedSuccessfully && t.Result is { } r) lock (EngineCalls.Gate) if (!EngineCalls.Closed) r.Release();
                    }, TaskScheduler.Default);
                }
            foreach (var a in b.PoseFree.Values) a.Dispose();
        }
        Array.Clear(bodies);
    }
}
