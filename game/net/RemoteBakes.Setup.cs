using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Ms2.Formats.Cache;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

// The bodies' first bake, made at the setup so a fresh install's first field with
// other players reads it from the cache as every later session does, instead of baking it on a worker while the field plays
// (its players on the skeleton route until it is ready, then swapped over in the frames that follow).
public sealed partial class RemoteBakes
{
    /// <summary>The cache folder instead of the per-install one (the checks).</summary>
    internal static string StoreDir;

    /// <summary>The cache of the bodies' bakes, in the per-install folder beside the UI code and the atlases, and the configuration and
    /// build parts of their keys (no store when the folder cannot be read). The configuration is what a bake is made from: the
    /// Character archive's stamps, the bake's form (<see cref="AnimBake.Version"/>, the tolerances, the track codec's limits) and the
    /// nif.xml's.</summary>
    static (CacheStore Store, string Config, string Build) Where(PackSet packs, NifSpec spec)
    {
        string build = BuildPart;
        try
        {
            var pack = Path.Combine(packs.DataDir, "Resource", "Model", "Character.m2d");
            string config = UiCode.Stamps.Hash(pack) + "," + UiCode.Stamps.Hash(Path.ChangeExtension(pack, ".m2h"))
                            + $",bake{AnimBake.Version},tol{AnimBake.MidTolerance},track{BoneTrackCodec.Budget}/{BoneTrackCodec.AngleCap}"
                            // the nif.xml the readers follow (another file can read the same bytes as other values)
                            + ",nif" + (spec?.Source is { } nif ? UiCode.Stamps.Hash(nif) : "");
            return (new CacheStore(StoreDir ?? Path.GetDirectoryName(UiCode.DllPath(packs.DataDir))), config, build);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            EngineCalls.Warn("pc bake cache: " + e.Message);
            return (null, "", build);
        }
    }

    /// <summary>
    /// The build part of the bakes' keys: none (not <see cref="CacheStore.Build"/>'s module version ids, which change with every
    /// commit, so every game update would bake again). A code change that alters the bake's output bumps
    /// <see cref="AnimBake.Version"/>; NpcBakeFormTests fails on an edit to the bake's code until it does (or records that it did not
    /// change the output).
    /// </summary>
    internal const string BuildPart = "form";

    static string Piece(byte gender, bool isBase) => $"animbake-pc-{(gender == 0 ? "male" : "female")}{(isBase ? "-base" : "")}";

    static string ConfigOf(string config, string[] keys)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', keys)));
        return config + ",keys" + Convert.ToHexString(hash, 0, 8) + ",rest";
    }

    /// <summary>
    /// The keys every generation of the body holds, the setup's bake's: each name the action table gives the bodies
    /// (<see cref="ActionAnims.TableKeys"/>), each weapon action's
    /// prefix in front of them where the body has that sequence (the stance a player holding the weapon plays, PC::vfunc_60;
    /// the keys <see cref="ExpectPrefix"/> takes), and each weapon action's normal attack's sequences as casts (the keys
    /// <see cref="Expect"/> takes for every player's normal attacks, RemoteLayer.PrefetchCasts). Sorted (ordinal), as the
    /// generations' keys.
    /// </summary>
    internal static SortedSet<string> BaseKeys(PackSet packs, string dir)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var k in ActionAnims.TableKeys(packs))
            if (keys.Add(k)) names.Add(k);
        var table = CastPrefetch.Actions(packs);
        var casts = new List<(int Id, int Level)>();
        foreach (var a in table.Actions)
        {
            if (!string.IsNullOrEmpty(a.Prefix))
            {
                string pre = a.Prefix.ToLowerInvariant();
                foreach (var k in names)
                    if (packs.Exists(ModelBuilder.ModelArchive, BodySequences.Entry(dir, pre + k))) keys.Add(pre + k);
            }
            int id = Ms2.Ui.Skills.SkillCast.NormalAttackSkillId(a, table, 0);
            if (id > 0) casts.Add((id, 1));
        }
        foreach (var seq in CastPrefetch.Sequences(Ms2.Formats.World.SkillTable.For(packs), casts))
            keys.Add("cast_" + seq.ToLowerInvariant());
        return keys;
    }

    /// <summary>The bake of <paramref name="keys"/> (a "cast_" key is its sequence's), each key the body has a sequence of
    /// put in <paramref name="seq"/> by its index; <paramref name="clips"/>: their count. Any thread; null when
    /// <paramref name="stop"/> was cancelled.</summary>
    static AnimBake Compute(PackSet packs, NifSpec spec, ModelData md, string dir, string[] keys, Dictionary<string, int> seq, out int clips,
        System.Threading.CancellationToken stop = default)
    {
        var list = new List<(int, KfAnimation, int)>();
        int idle = -1;
        clips = 0;
        for (int i = 0; i < keys.Length; i++)
        {
            if (stop.IsCancellationRequested) return null;
            string k = keys[i];
            string stem = k.StartsWith("cast_", StringComparison.Ordinal) ? k[5..] : k;
            string entry = BodySequences.Entry(dir, stem);
            if (!packs.Exists(ModelBuilder.ModelArchive, entry)) continue;
            try
            {
                var kf = KfAnimation.Read(spec, packs.Read(ModelBuilder.ModelArchive, entry), stem);
                list.Add((i, kf, AnimBake.LoopOf(kf.Cycle)));
                seq[k] = i;
                if (idle < 0 && k == "idle_a") idle = i;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
            {
            }
        }
        clips = list.Count;
        if (stop.IsCancellationRequested) return null;
        return AnimBake.Compute(md, list, idle, restBinds: true, stop: stop);   // null once cancelled; engine objects come at Prepare: none to let go
    }

    /// <summary>
    /// The setup's bake of both bodies' <see cref="BaseKeys"/> (SetupScreen): the bodies whose file is
    /// not current are baked, one per thread, and written where a session's first generation reads it. The bodies baked.
    /// </summary>
    public static int BuildAll(PackSet packs, NifSpec spec)
    {
        var (store, config, build) = Where(packs, spec);
        if (store == null) return 0;
        int baked = 0;
        Parallel.For(0, 2, gender =>
        {
            string dir = gender == 0 ? "male" : "female";
            var set = BaseKeys(packs, dir);
            var keys = new string[set.Count];
            set.CopyTo(keys);
            string piece = Piece((byte)gender, true), key = CacheStore.Key(piece, ConfigOf(config, keys), build);
            if (store.Current(piece, key)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(ModelBuilder.ModelArchive, $"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}")));
            var b = Compute(packs, spec, md, dir, keys, new Dictionary<string, int>(StringComparer.Ordinal), out int clips);
            if (b.Refused != null) { EngineCalls.Warn($"pc bake: {piece}: refused: {b.Refused}"); return; }
            try { store.Write(piece, key, b.Serialize(), onlyConfig: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn($"pc bake cache {piece}: {e.Message}"); return; }
            System.Threading.Interlocked.Increment(ref baked);
            EngineCalls.Print($"pc bake: {piece}: {clips} of {keys.Length} keys baked at the setup in {sw.Elapsed.TotalMilliseconds:F0} ms");
        });
        return baked;
    }
}
