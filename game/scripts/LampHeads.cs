using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// Every lamp model's head, light size and raster sight in its own space (<see cref="FieldBuilder.ReadLampModel"/>, what a
/// field with the day/night cycle reads for its lamps), read once per install by the setup step (<see cref="BuildAll"/>) and
/// kept in the per-install cache beside the UI code, the atlases and the npc bakes (<see cref="CacheStore"/>, one file keyed
/// by the map, texture and effect archives' stamps, the nif.xml's and the build). A field's first load takes them from there
/// (<see cref="Find"/>) instead of reading the models' emission and faces while it builds; a model the file does not hold (no
/// current file: a cache removed after the setup, or a model the setup could not read) is read live as before.
/// </summary>
public static class LampHeads
{
    const string Piece = "lampheads";

    /// <summary>The cache folder instead of the per-install one (the checks).</summary>
    internal static string StoreDir;

    /// <summary>A lamp model's stored read; <see cref="Sight"/> null: the model has no light to look out from.</summary>
    public readonly record struct Head(Vector3 At, float Size, float[] Sight);

    /// <summary>What <see cref="BuildAll"/> did: lamp models read (0 when the file was current), how many did not read, the
    /// file's size and the time.</summary>
    public readonly record struct Report(int Read, int Failed, int Held, long Bytes, double Seconds, int Threads, bool Current);

    sealed class Held
    {
        public string Key;
        public Dictionary<string, Head> Heads;   // null: no current file
    }

    static readonly PackCache<Held> held = new();

    /// <summary>The cache of <paramref name="packs"/>' lamp heads and the file's key (no store when the folder cannot be read).</summary>
    internal static (CacheStore Store, string Key) Where(PackSet packs, NifSpec spec)
    {
        string build = CacheStore.Build(typeof(LampHeads).Assembly, typeof(LampGrid).Assembly);
        try
        {
            var config = new System.Text.StringBuilder();
            foreach (var a in FieldBuilder.FieldTextureArchives)
            {
                var pack = Path.Combine(packs.DataDir, a.Replace('/', Path.DirectorySeparatorChar) + ".m2d");
                config.Append(UiCode.Stamps.Hash(pack)).Append(',').Append(UiCode.Stamps.Hash(Path.ChangeExtension(pack, ".m2h"))).Append(',');
            }
            // the nif.xml the readers follow (another file can read the same bytes as other values)
            config.Append("nif").Append(spec?.Source is { } nif ? UiCode.Stamps.Hash(nif) : "");
            return (new CacheStore(StoreDir ?? Path.GetDirectoryName(UiCode.DllPath(packs.DataDir))), CacheStore.Key(Piece, config.ToString(), build));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            EngineCalls.Warn("lamp head cache: " + e.Message);
            return (null, null);
        }
    }

    /// <summary>The lamp models of the map archive (<see cref="NightGlow.LampModel"/>), as their field keys
    /// ("resource/model/map/&lt;entry&gt;", lower case) and entries.</summary>
    static List<(string Key, string Entry)> Models(PackSet packs, Func<string, bool> only)
    {
        var list = new List<(string, string)>();
        foreach (var e in packs.List(NightGlow.Archive))
            if ((e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) || e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase))
                && NightGlow.LampModel(NightGlow.Archive, e) && only?.Invoke(e) != false)
                list.Add(((NightGlow.Archive + "/" + e).ToLowerInvariant(), e));
        list.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return list;
    }

    /// <summary>
    /// The setup step: every lamp model read and the file written when it is not current, on <paramref name="threads"/>
    /// worker threads; no engine call. <paramref name="progress"/> gets the share done; <paramref name="only"/> limits the
    /// models (the checks).
    /// </summary>
    public static Report BuildAll(PackSet packs, NifSpec spec, int threads, Action<double> progress, Func<string, bool> only = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (store, key) = Where(packs, spec);
        if (store == null) return default;
        if (store.Current(Piece, key) && Load(packs, store, key) is { } current)
            return new Report(0, 0, current.Count, 0, sw.Elapsed.TotalSeconds, threads, Current: true);
        var models = Models(packs, only);
        var heads = new Head?[models.Count];
        int done = 0, failed = 0;
        Parallel.For(0, models.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, i =>
        {
            try
            {
                if (FieldBuilder.ReadLampModel(spec, packs, NightGlow.Archive, models[i].Entry) is { } h) heads[i] = new Head(h.Head, h.Size, h.Sight);
                else System.Threading.Interlocked.Increment(ref failed);
            }
            catch (Exception x)
            {
                // a model that does not read: its field read fails the same way (or reads it live)
                System.Threading.Interlocked.Increment(ref failed);
                EngineCalls.Warn($"lamp head {models[i].Entry}: {x.Message}");
            }
            progress?.Invoke((double)System.Threading.Interlocked.Increment(ref done) / models.Count);
        });
        var map = new Dictionary<string, Head>(StringComparer.Ordinal);
        for (int i = 0; i < models.Count; i++)
            if (heads[i] is { } h) map[models[i].Key] = h;
        var body = Serialize(map);
        try { store.Write(Piece, key, body, onlyConfig: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EngineCalls.Warn("lamp head cache: " + e.Message); }
        lock (held) held.AddOrUpdate(packs, new Held { Key = key, Heads = map });
        return new Report(models.Count - failed, failed, map.Count, body.Length, sw.Elapsed.TotalSeconds, threads, Current: false);
    }

    /// <summary>A lamp model's stored head (<paramref name="key"/>: its field key, archive and entry in lower case); null when
    /// the cache has no current file or the file does not hold the model (the field reads it live then). The file is read
    /// once per pack set.</summary>
    public static Head? Find(PackSet packs, NifSpec spec, string key)
    {
        if (CacheStore.Mode == "off") return null;
        Held h;
        lock (held)
        {
            if (!held.TryGetValue(packs, out h) || h == null)
            {
                var (store, k) = Where(packs, spec);
                h = new Held { Key = k, Heads = store != null && store.Current(Piece, k) ? Load(packs, store, k) : null };
                held.AddOrUpdate(packs, h);
            }
        }
        return h.Heads != null && h.Heads.TryGetValue(key, out var head) ? head : null;
    }

    /// <summary>Forgets the files read (the checks: the next <see cref="Find"/> reads the folder again).</summary>
    internal static void Forget(PackSet packs) { lock (held) held.AddOrUpdate(packs, null); }

    static Dictionary<string, Head> Load(PackSet packs, CacheStore store, string key)
    {
        try
        {
            if (store.Read(Piece, key) is not { } body) return null;
            var map = Deserialize(body);
            lock (held) held.AddOrUpdate(packs, new Held { Key = key, Heads = map });
            return map;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException or InvalidDataException)
        {
            EngineCalls.Warn("lamp head cache: " + e.Message);
            return null;
        }
    }

    internal static byte[] Serialize(Dictionary<string, Head> map)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            w.Write(map.Count);
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys)
            {
                var h = map[k];
                w.Write(k);
                w.Write(h.At.X); w.Write(h.At.Y); w.Write(h.At.Z); w.Write(h.Size);
                w.Write(h.Sight?.Length ?? -1);
                if (h.Sight != null) foreach (var f in h.Sight) w.Write(f);
            }
        }
        return ms.ToArray();
    }

    internal static Dictionary<string, Head> Deserialize(byte[] body)
    {
        using var r = new BinaryReader(new MemoryStream(body));
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException("lamp head cache: bad count");
        var map = new Dictionary<string, Head>(n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            string k = r.ReadString();
            var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float size = r.ReadSingle();
            int len = r.ReadInt32();
            if (len < -1 || len > 64) throw new InvalidDataException("lamp head cache: bad sight");
            float[] sight = null;
            if (len >= 0) { sight = new float[len]; for (int j = 0; j < len; j++) sight[j] = r.ReadSingle(); }
            map[k] = new Head(at, size, sight);
        }
        if (r.BaseStream.Position != body.Length) throw new InvalidDataException("lamp head cache: trailing bytes");
        return map;
    }
}
