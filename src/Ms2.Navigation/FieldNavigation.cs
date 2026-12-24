using System.Security.Cryptography;
using DotRecast.Core.Numerics;
using DotRecast.Detour;
using DotRecast.Recast.Toolset;
using DotRecast.Recast.Toolset.Builder;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Navigation;

/// <summary>The navmesh of one field with path and nearest-point queries in map space (Z up, file units).</summary>
public sealed class FieldNavigation
{
    public string XBlock { get; }
    public DtNavMesh Mesh { get; }
    readonly DtNavMeshQuery query;
    readonly IDtQueryFilter filter = new DtQueryDefaultFilter(
        SampleAreaModifications.SAMPLE_POLYFLAGS_ALL, SampleAreaModifications.SAMPLE_POLYFLAGS_DISABLED,
        new float[] { 1f, 10f, 1f, 1f, 2f, 1.5f });

    FieldNavigation(string xblock, DtNavMesh mesh)
    {
        XBlock = xblock; Mesh = mesh;
        query = new DtNavMeshQuery(mesh);
    }

    // one build at a time: a build is seconds of CPU, and a build waiting for its turn is dropped once its field is gone
    static readonly SemaphoreSlim building = new(1, 1);

    /// <summary>
    /// Loads the field's navmesh from <paramref name="cacheDir"/> or builds and stores it; null when the field has no
    /// navigation geometry. The cache key hashes everything the build reads: the navigation geometry itself (so the
    /// xblock, the flat defaults, the NIF collision and the geometry rules), the build settings, the DotRecast version
    /// and NavConfig.Version (the builder's own rules). Cancelling drops the build at its next step; a build already in
    /// Recast runs to its end and is still cached. With <paramref name="inputs"/> (as <see cref="Prepare"/>'s) a field
    /// recorded for the same inputs loads the file it names without the geometry (the key is computed from it: some
    /// 120 MB of allocations for the start field, on every load), and a load that computed the key records it. A build
    /// that fails (Recast refuses some fields' geometry, such as more than 62 layers in a cell) is recorded too: a later load
    /// with the same inputs fails at once instead of building again (up to tens of seconds of CPU and some 500 MB of
    /// allocations on each visit, all thrown away).
    /// </summary>
    public static FieldNavigation Load(PackSet packs, AssetIndex assets, NifSpec spec, FlatLibrary flats, string xblock, string cacheDir,
        CancellationToken cancel = default, string inputs = null)
    {
        if (inputs != null && Recorded(xblock, cacheDir, inputs) is { } name)
        {
            if (name.Length == 0) return null;                                       // recorded without navigation geometry
            if (name == Failed) throw new InvalidOperationException($"{xblock}: the navmesh build failed for these inputs (recorded; not built again)");
            if (Cached(xblock, Path.Combine(cacheDir, name)) is { } known) return known;
        }
        var (geometry, path) = Locate(packs, assets, spec, flats, xblock, cacheDir);
        FieldNavigation nav = null;
        if (geometry != null)
        {
            cancel.ThrowIfCancellationRequested();
            try { nav = Cached(xblock, path) ?? Build(xblock, geometry, path, cancel); }
            catch (Exception e) when (inputs != null && e is not OperationCanceledException and not OutOfMemoryException)
            {
                Write(xblock, cacheDir, inputs, Failed);
                throw;
            }
        }
        if (inputs != null) Record(xblock, cacheDir, inputs, geometry, path);
        return nav;
    }

    /// <summary>
    /// Makes sure the field's navmesh is in <paramref name="cacheDir"/> under the name <see cref="Load"/> looks for, and
    /// deletes the field's other navmesh files there that no record names (another key or version: a load never reads them, such as
    /// the file of the data before a patch; the last few inputs keep theirs, for a player whose servers have different game files). True when it was built, false when the file was there, null when the field has no
    /// navigation geometry. With <paramref name="inputs"/> (a key of the data the geometry is built from, such as the
    /// archives' index hashes and nif.xml's), the result is recorded next to the file for <see cref="Current"/>.
    /// </summary>
    public static bool? Prepare(PackSet packs, AssetIndex assets, NifSpec spec, FlatLibrary flats, string xblock, string cacheDir,
        string inputs = null)
    {
        var (geometry, path) = Locate(packs, assets, spec, flats, xblock, cacheDir);
        bool? built = null;
        if (geometry != null)
        {
            Sweep(xblock, cacheDir, Path.GetFileName(path));
            built = Cached(xblock, path) == null;
            if (built == true) Build(xblock, geometry, path, default);
        }
        if (inputs != null) Record(xblock, cacheDir, inputs, geometry, path);
        return built;
    }

    /// <summary>Deletes the navmesh files of a field that neither a record nor <paramref name="also"/> names.</summary>
    static void Sweep(string xblock, string cacheDir, string also)
    {
        if (!Directory.Exists(cacheDir)) return;
        var named = Lines(RecordPath(xblock, cacheDir)).Select(l => l.Name).Append(also).ToHashSet(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(cacheDir, $"{xblock}.v*.navmesh"))
            if (!named.Contains(Path.GetFileName(f)))
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Drops the records whose inputs are <paramref name="gone"/> (game files of before a patch, or that no server uses any more), with their navmesh files.</summary>
    public static void Forget(string cacheDir, Func<string, bool> gone)
    {
        if (!Directory.Exists(cacheDir)) return;
        foreach (var rec in Directory.GetFiles(cacheDir, "*.inputs"))
        {
            var lines = Lines(rec);
            if (lines.RemoveAll(l => gone(l.Key[(l.Key.LastIndexOf(';') + 1)..])) == 0) continue;
            string xblock = Path.GetFileNameWithoutExtension(rec);
            try { if (lines.Count == 0) File.Delete(rec); else WriteLines(rec, lines); }
            catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
            Sweep(xblock, cacheDir, null);
        }
    }

    // the field's record for inputs: the navmesh file's name, or none for a field without navigation geometry; nothing
    // recorded while the file is missing (a build that could not save it)
    static void Record(string xblock, string cacheDir, string inputs, NavGeometry geometry, string path)
    {
        if (geometry != null && !File.Exists(path)) return;
        Write(xblock, cacheDir, inputs, geometry == null ? "" : Path.GetFileName(path));
    }

    // the record's name for a field whose build failed with these inputs (no file name: a navmesh file name ends in .navmesh).
    // A failure holds only for the builder that failed: the name carries the build code's identity (the Recast and navigation
    // assemblies' module ids, which a deterministic build changes with any code change) and the build settings, so a Recast
    // or builder change without a NavConfig.Version bump builds the field again instead of reading the old failure.
    static readonly string Failed = "!" + BuilderId();

    static string BuilderId()
    {
        var text = $"{typeof(DotRecast.Recast.RcRecast).Assembly.ManifestModule.ModuleVersionId};{typeof(FieldNavigation).Assembly.ManifestModule.ModuleVersionId};{SettingsText()}";
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    static void Write(string xblock, string cacheDir, string inputs, string name)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var rec = RecordPath(xblock, cacheDir);
            string key = RecordKey(inputs);
            // the newest first; a line of another builder is never read again
            var lines = Lines(rec).Where(l => l.Key != key && l.Key.StartsWith(RecordKey(""), StringComparison.Ordinal)).Take(MostRecords - 1).Prepend((key, name));
            WriteLines(rec, lines);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }   // not recorded: the next load checks again
    }

    /// <summary>
    /// Whether <see cref="Prepare"/> recorded this field for the same <paramref name="inputs"/>, builder version and
    /// DotRecast version, and the file it named is still there: a launch then skips the geometry (about 0.2 s and 120 MB
    /// of allocations for the start field) that the key is computed from.
    /// </summary>
    public static bool Current(string xblock, string cacheDir, string inputs) => Recorded(xblock, cacheDir, inputs) != null;

    // the file name recorded for inputs ("" for a field without navigation geometry, Failed for a build that failed), or
    // null: nothing recorded, other inputs or versions, or the file it named is gone
    static string Recorded(string xblock, string cacheDir, string inputs)
    {
        try
        {
            string key = RecordKey(inputs);
            if (Lines(RecordPath(xblock, cacheDir)).Find(l => l.Key == key).Name is not { } name) return null;
            if (name.StartsWith('!')) return name == Failed ? name : null;   // a failure of another builder: build again
            return name.Length == 0 || (Path.GetFileName(name) == name && File.Exists(Path.Combine(cacheDir, name))) ? name : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>How many inputs a field's record keeps: the game files a player goes to and fro between.</summary>
    const int MostRecords = 4;

    static List<(string Key, string Name)> Lines(string rec)
    {
        var lines = new List<(string, string)>();
        try
        {
            if (File.Exists(rec))
                foreach (var line in File.ReadAllLines(rec))
                    if (line.IndexOf('\t') is >= 0 and var tab) lines.Add((line[..tab], line[(tab + 1)..]));
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        return lines;
    }

    static void WriteLines(string rec, IEnumerable<(string Key, string Name)> lines)
    {
        var tmp = $"{rec}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, string.Concat(lines.Select(l => $"{l.Key}\t{l.Name}\n")));
        File.Move(tmp, rec, true);
    }

    static string RecordPath(string xblock, string cacheDir) => Path.Combine(cacheDir, $"{xblock}.inputs");
    static string RecordKey(string inputs) => $"v{NavConfig.Version};dotrecast={typeof(DtNavMesh).Assembly.GetName().Version};{inputs}";

    /// <summary>The field's navigation geometry (null when it has none) and the cache file its navmesh goes in.</summary>
    static (NavGeometry geometry, string path) Locate(PackSet packs, AssetIndex assets, NifSpec spec, FlatLibrary flats, string xblock, string cacheDir)
    {
        var map = FieldMap.Load(packs, flats, xblock);
        var geometry = NavGeometry.Build(packs, assets, spec, map);
        if (geometry.Empty) return (null, null);
        return (geometry, Path.Combine(cacheDir, $"{xblock}.v{NavConfig.Version}.{Key(geometry)}.navmesh"));
    }

    /// <summary>The navmesh build of a load (a test puts in one that throws, as Recast does for geometry it refuses).</summary>
    internal static Func<NavGeometry, DtNavMesh> BuildMesh = NavMeshBuilder.Build;

    static FieldNavigation Build(string xblock, NavGeometry geometry, string path, CancellationToken cancel)
    {
        building.Wait(cancel);
        try
        {
            if (Cached(xblock, path) is { } built) return built;                     // built by the load before this one
            cancel.ThrowIfCancellationRequested();
            var mesh = BuildMesh(geometry);
            if (mesh == null) return null;
            try { NavMeshBuilder.Save(mesh, path); }
            catch { /* not cached: the mesh still serves this visit */ }
            return new FieldNavigation(xblock, mesh);
        }
        finally { building.Release(); }
    }

    static FieldNavigation Cached(string xblock, string path)
    {
        if (!File.Exists(path)) return null;
        try { return new FieldNavigation(xblock, NavMeshBuilder.Load(path)); }
        catch { return null; /* damaged: rebuild */ }
    }

    /// <summary>The cache key: a hash of the geometry's vertices, triangles and areas, the build settings and DotRecast's version.</summary>
    static string Key(NavGeometry g)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(g.Verts)));
        h.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(g.Tris)));
        h.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(g.Areas)));
        h.AppendData(System.Text.Encoding.UTF8.GetBytes(SettingsText()));
        return Convert.ToHexString(h.GetHashAndReset())[..16].ToLowerInvariant();
    }

    // the build settings and DotRecast's version as text (part of the cache key and of a failure's builder identity)
    static string SettingsText()
    {
        var s = NavConfig.BuildSettings();
        return string.Join(";", typeof(RcNavMeshBuildSettings).GetFields().OrderBy(f => f.Name).Select(f => $"{f.Name}={Convert.ToString(f.GetValue(s), System.Globalization.CultureInfo.InvariantCulture)}"))
            + $";vpp={NavConfig.VertsPerPoly};dotrecast={typeof(DtNavMesh).Assembly.GetName().Version}";
    }

    public static FieldNavigation FromMesh(string xblock, DtNavMesh mesh) => new(xblock, mesh);

    static RcVec3f Ext => NavConfig.NearestExtents;

    /// <summary>The point of the navmesh closest to p (map space), or null when none lies within reach.</summary>
    public (double x, double y, double z)? ClosestPoint(double x, double y, double z)
    {
        var p = NavConfig.ToNav(x, y, z);
        if (query.FindNearestPoly(p, Ext, filter, out long r, out var near, out _).Failed() || r == 0) return null;
        return NavConfig.FromNav(near);
    }

    /// <summary>
    /// The server's position test (kms2525 FieldManager.ValidPosition / FindNearestPoly, FieldManager.cs:373-398): a point
    /// with a NaN or infinite axis fails; else FindNearestPoly with extents (2, 4, 2) and the crowd's filter 0 must
    /// succeed with a non-zero polygon. Map space.
    /// </summary>
    public bool ValidPosition(double x, double y, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)) return false;
        var p = NavConfig.ToNav(x, y, z);
        return query.FindNearestPoly(p, Ext, filter, out long r, out _, out _).Succeeded() && r != 0;
    }

    /// <summary>Straight-path corners from a to b over the navmesh (map space), or null when no route exists.</summary>
    public List<(double x, double y, double z)> FindPath(double ax, double ay, double az, double bx, double by, double bz)
    {
        var a = NavConfig.ToNav(ax, ay, az); var b = NavConfig.ToNav(bx, by, bz);
        if (query.FindNearestPoly(a, Ext, filter, out long ra, out var na, out _).Failed() || ra == 0) return null;
        if (query.FindNearestPoly(b, Ext, filter, out long rb, out var nb, out _).Failed() || rb == 0) return null;
        var polys = new List<long>();
        query.FindPath(ra, rb, na, nb, filter, ref polys, new DtFindPathOption(0, float.MaxValue));
        if (polys.Count == 0) return null;
        var end = nb;
        if (polys[^1] != rb) query.ClosestPointOnPoly(polys[^1], nb, out end, out _);   // partial route: ends at the nearest reachable point
        var straight = new DtStraightPath[256];
        if (query.FindStraightPath(na, end, polys, polys.Count, straight, out int n, straight.Length, 0).Failed() || n == 0) return null;
        var o = new List<(double x, double y, double z)>(n);
        for (int i = 0; i < n; i++) o.Add(NavConfig.FromNav(straight[i].pos));
        return o;
    }
}
