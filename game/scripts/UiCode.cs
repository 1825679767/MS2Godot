using System.Linq;
using Godot;
using Ms2.Avm2;
using Ms2.UiGen;

namespace Ms2Godot;

/// <summary>
/// The UI code built from the player's own client (<see cref="UiGenerator"/>): the UI movies' ActionScript translated to
/// C# and compiled into user://uigen/KEY/Ms2.UiCode.dll, where KEY is the Gfx.m2d hash with the translator version. It is
/// built on the first launch with a new Gfx.m2d (the setup screen) and loaded at startup; without it the movies run in
/// the interpreter. Nothing of it is in the repo. The other per-install files (<see cref="DataCache"/>) are under the
/// same folder; the client files' hashes are remembered in one stamp file per path, so two client folders keep theirs.
/// </summary>
public static class UiCode
{
    const string Root = "user://uigen";
    /// <summary>The folder of <see cref="Root"/> on disk, read from the engine once (the setup step reads it again on its worker
    /// thread, which makes no engine call: <see cref="SetupScreen"/> reads it first on the main thread).</summary>
    public static string RootPath => rootPath ??= ProjectSettings.GlobalizePath(Root);
    static string rootPath;
    static bool loaded;
    static string failedFor;   // the data folder whose UI code did not load: said once, not tried again in this process

    static readonly System.Lazy<Ms2.Formats.Cache.Stamps> stamps = new(() => new(System.IO.Path.Combine(RootPath, "stamps.tsv")));

    /// <summary>The hashes of the client files the per-install files are built from (each file hashed once, then by its stamp).</summary>
    public static Ms2.Formats.Cache.Stamps Stamps => stamps.Value;

    /// <summary>The assembly path for a data folder (hashes Gfx.m2d the first time; then its stamp).</summary>
    public static string DllPath(string dataDir) =>
        System.IO.Path.Combine(RootPath, UiGenerator.KeyOf(Stamps.Hash(System.IO.Path.Combine(dataDir, "Resource", "Gfx.m2d"))), UiGenerator.DllName);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> xmlStamps = new();

    /// <summary>The Xml.m2d stamp of a data folder: each folder has its own, so a start with another one leaves it as it is. The one file
    /// all folders shared before becomes that of the first folder asked for (its stamp still has to match).</summary>
    static string XmlStampFile(string dataDir) => xmlStamps.GetOrAdd(dataDir, dir =>
    {
        string name = System.Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(dir))))[..12].ToLowerInvariant();
        string path = System.IO.Path.Combine(RootPath, $"xml-stamp-{name}.txt"), shared = System.IO.Path.Combine(RootPath, "xml-stamp.txt");
        try { if (!System.IO.File.Exists(path) && System.IO.File.Exists(shared)) System.IO.File.Move(shared, path); }
        catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { }     // it is hashed again
        return path;
    });

    /// <summary>
    /// The additional effect table cache (<see cref="Ms2.Ui.Skills.AdditionalCache"/>) next to the assembly:
    /// user://uigen/KEY/additional-XMLKEY-vN.bin. With <paramref name="hash"/> (the setup step) a stale Xml.m2d stamp is
    /// hashed again; without it (the game) a stale stamp gives null, so the tables parse the XML until the next setup.
    /// </summary>
    public static string AdditionalCachePath(string dataDir, bool hash = false)
    {
        if (string.IsNullOrEmpty(dataDir)) return null;
        var key = Ms2.Ui.Skills.AdditionalCache.XmlKey(dataDir, XmlStampFile(dataDir), hash);
        return key == null ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(DllPath(dataDir)), Ms2.Ui.Skills.AdditionalCache.FileName(key));
    }

    /// <summary>Points the game tables at this install's caches (before the first table is built).</summary>
    public static void UseCaches()
    {
        Ms2.Ui.GameTables.AdditionalCacheOf = d => AdditionalCachePath(d);
        DataCache.Use();
    }

    /// <summary>Builds the additional effect table cache when it is missing (a worker thread), then removes the ones built for
    /// other Xml.m2d keys or versions. Returns the build time in seconds, or -1 when it was there.</summary>
    public static double BuildTables(string dataDir)
    {
        var path = AdditionalCachePath(dataDir, true);
        if (path == null || System.IO.File.Exists(path)) return -1;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var packs = new Ms2.Formats.Pack.PackSet(dataDir)) Ms2.Ui.Skills.AdditionalCache.Build(packs, path);
        var dir = System.IO.Path.GetDirectoryName(path);
        // another client's folder can have the same movies and other tables: its file stays
        string version = System.IO.Path.GetFileName(path)["additional-".Length..][16..];
        var known = Stamps.Known().Concat(FoldersUsed.Others(dataDir)).ToList();
        bool Other(string f) => System.IO.Path.GetFileName(f)["additional-".Length..] is { Length: > 16 } name && name[16..] == version && known.Any(h => h.StartsWith(name[..16], System.StringComparison.Ordinal));
        foreach (var f in System.IO.Directory.GetFiles(dir, "additional-*"))
            if (f != path && !Other(f)) try { System.IO.File.Delete(f); } catch (System.Exception e) { EngineCalls.Warn($"UI tables: {f}: {e.Message}"); }
        return sw.Elapsed.TotalSeconds;
    }

    /// <summary>The assembly for this data folder is built, and is whole (<see cref="UiCodeFile.Whole"/>: read through once a launch).</summary>
    public static bool Built(string dataDir) => UiCodeFile.Whole(DllPath(dataDir));

    /// <summary>Loads the built assembly once; false when there is none or it does not load (logged once). The movies then
    /// run in the interpreter: every window that calls this goes on, so it never throws.</summary>
    public static bool Load(string dataDir)
    {
        if (loaded) return true;
        if (failedFor != null && failedFor == dataDir) return false;
        // MS2_PERF_INTERP (with MS2_PERF): run the movies interpreted, to time them against the translated code
        if (Ms2Godot.Ui.PerfLog.On && !string.IsNullOrEmpty(TestHooks.Env(Hook.PERF_INTERP))) return false;
        string dll;
        try { dll = DllPath(dataDir); }
        catch (System.Exception e) { failedFor = dataDir; GD.PushWarning($"UI code: {e.GetType().Name}: {e.Message}"); return false; }
        if (!System.IO.File.Exists(dll)) return false;
        // its precompiled image when the setup step made it (Precompiled.Compile): the same assembly, without the JIT
        int n = UiCodeFile.Load(dll, Precompiled.ImageOf, typeof(UiCode).Assembly.ManifestModule.ModuleVersionId.ToString("N"), w => GD.PushWarning(w), out var from);
        if (from == null) { failedFor = dataDir; return false; }
        // render thread: the thread model in use (docs/render-thread.md); on the main thread, safe draws here, separate does not
        string renderThread = RenderingServer.IsOnRenderThread() ? "safe" : "separate";
        GD.Print($"UI code: {n} blocks from {from}; libraries: {Precompiled.Describe(OS.IsStdOutVerbose() || Ms2Godot.Ui.PerfLog.On)}; render thread: {renderThread}; gc: {GcName}");
        return loaded = true;
    }

    /// <summary>The garbage collector the runtime runs (docs/satori-gc.md): "satori" when the export carries the Satori
    /// runtime files, which add the SatoriGC entry to the GC's configuration (SatoriGC::EnumerateConfigurationValues),
    /// else "stock".</summary>
    public static string GcName => gcName ??= System.GC.GetConfigurationVariables().ContainsKey("SatoriGC") ? "satori" : "stock";
    static string gcName;

    /// <summary>Puts Satori into its low latency mode at start-up (docs/satori-gc.md): its full collections then do not
    /// move objects, which stops every thread for a time that grows with the heap (310 and 375 ms in two combat runs), and
    /// move a few sparse regions at a time instead. The heap's free gaps then add up (2 GB in an hour) until a field load
    /// compacts it (<see cref="CompactUnderCover"/>), so without that compaction (<c>MS2_GC_COMPACT_ON_LOAD=0</c>) the game
    /// keeps the runtime's default mode, as it does with <c>MS2_GC_LATENCY=interactive</c>. The stock GC keeps its default.</summary>
    public static void ApplyGcLatency()
    {
        if (GcName != "satori" || System.Environment.GetEnvironmentVariable("MS2_GC_LATENCY") == "interactive"
            || System.Environment.GetEnvironmentVariable("MS2_GC_COMPACT_ON_LOAD") == "0") return;
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
    }

    /// <summary>Satori in its low latency mode moves no objects in its full collections, so the heap's free gaps add up over
    /// the play (docs/satori-gc.md). A field load ends with one blocking collection that moves objects while the loading
    /// screen still covers the field (large objects, 32 KB and up, have their own regions, which Satori never moves; the
    /// regions of dead ones are freed and given back): the next field starts from a compact heap and its pauses fall where
    /// no frame of play is drawn. Off in Satori's default mode (its full collections compact on their own).
    /// On the stock GC (the fallback, and the mobile builds) too: its full collections never move the large object heap, so
    /// the dead tables, buffers and documents of a load leave holes there the heap keeps (about 300 MB committed
    /// after one warp out of the first town and back); the same collection compacts it. <c>MS2_GC_COMPACT_ON_LOAD=0</c> turns it off.</summary>
    public static bool CompactsUnderCover => compactsUnderCover ??= (GcName == "stock"
            || System.Runtime.GCSettings.LatencyMode is System.Runtime.GCLatencyMode.SustainedLowLatency or System.Runtime.GCLatencyMode.LowLatency)
        && System.Environment.GetEnvironmentVariable("MS2_GC_COMPACT_ON_LOAD") != "0";
    static bool? compactsUnderCover;

    /// <summary>The collection of <see cref="CompactsUnderCover"/>, run by the field load under its loading screen. It is an
    /// aggressive one: a forced one decommits nothing itself (0.8 to 0.9 GB over the heap right after it, on average), and
    /// Satori's trimmer then keeps memory committed up to the next full collection's budget (twice the live heap,
    /// SatoriRecycler::GetTrimBudget); an aggressive collection gives every free granule back before the threads restart
    /// (SatoriTrimmer::TrimNow; 0.33 GB over the heap is left). It takes the same time. (Satori has no large object heap
    /// compaction mode: SatoriGC::SetLOHCompactionMode does nothing.) On the stock GC an aggressive collection also
    /// compacts the large object heap and decommits what it frees. Prints its time, the managed memory and resident
    /// memory before and after, and the heap and committed memory after. (The memory info of the collection before this one
    /// says nothing about now, and Satori reports no fragmentation.)</summary>
    public static void CompactUnderCover(string field)
    {
        if (!CompactsUnderCover) return;
        long heldBefore = System.GC.GetTotalMemory(false);
        long rssBefore = System.Environment.WorkingSet;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        System.GC.Collect(2, System.GCCollectionMode.Aggressive, blocking: true, compacting: true);
        double ms = sw.Elapsed.TotalMilliseconds;
        var after = System.GC.GetGCMemoryInfo();
        GD.Print($"gc: compacted under the loading screen of {field} in {ms:0.0} ms: managed {heldBefore >> 20} -> {System.GC.GetTotalMemory(false) >> 20} MB, "
            + $"heap {after.HeapSizeBytes >> 20} MB, committed {after.TotalCommittedBytes >> 20} MB, "
            + $"rss {rssBefore >> 20} -> {System.Environment.WorkingSet >> 20} MB, compacted {after.Compacted}");
    }

    /// <summary>Builds the assembly (a worker thread), then removes the per-install files no client on file is for.</summary>
    public static UiGenerator.Result Build(string dataDir, ServerFolders servers, System.Action<string, double> progress)
    {
        // the build reads every movie of Gfx.m2d: its bytes are hashed again first, so the folder is the one of the file as it is
        Stamps.Hash(System.IO.Path.Combine(dataDir, "Resource", "Gfx.m2d"), reread: true);
        var dll = DllPath(dataDir);
        var r = UiGenerator.Build(dataDir, dll, null, progress, Precompiled.AssemblyDirs());
        if (r.Ok) Prune(dataDir, servers);
        return r;
    }

    /// <summary>How recently written a folder <see cref="Prune"/> leaves alone.</summary>
    public static System.TimeSpan PruneGrace = System.TimeSpan.FromMinutes(10);

    static Ms2.Formats.Cache.FolderUse FoldersUsed => new(System.IO.Path.Combine(RootPath, "folders.tsv"));

    /// <summary>Where the folders stand that a start can play with: the server list's file, and the common folder.</summary>
    public readonly record struct ServerFolders(string List, string Common);

    /// <summary>Those folders; null when the list cannot be read.</summary>
    static System.Collections.Generic.List<string> WantedFolders(ServerFolders servers)
    {
        var list = Ms2.Ui.Launch.ServerList.Load(servers.List);
        return list.Lost ? null : list.Entries.Select(e => e.Files).Append(servers.Common).ToList();
    }

    /// <summary>The hashes of the files a folder's preparation is made of.</summary>
    static string[] HashesOf(string dataDir) =>
        new[] { "Resource/Gfx.m2d", "Xml.m2d", "Xml.m2h" }.Select(f => Ms2.Formats.Pack.PackSet.ResolveFile(dataDir, f)).Where(f => f != null).Select(f => Stamps.Hash(f)).ToArray();

    /// <summary>The setup step's last work (a worker): notes that the game runs with this folder, and removes what was prepared for one
    /// that no server uses any more.</summary>
    internal static void NoteUse(string dataDir, ServerFolders servers)
    {
        var used = FoldersUsed;
        used.Note(dataDir, HashesOf(dataDir), System.DateTime.UtcNow, System.Environment.ProcessId);
        if (used.AnyToGo(WantedFolders(servers), System.DateTime.UtcNow)) Prune(dataDir, servers);
    }

    /// <summary>
    /// Removes the folders under user://uigen built for client files that are no longer there or have changed (no stamp
    /// line's hash names them) or by another translator version; those of every client folder still on disk stay, and so
    /// does a folder written in the last <see cref="PruneGrace"/> (another game process may be building it, its stamp line
    /// not saved yet). The folder of a saved server keeps its own while its disk is away, and one that no server has any more loses it
    /// after <see cref="Ms2.Formats.Cache.FolderUse.Grace"/>.
    /// </summary>
    public static void Prune(string dataDir, ServerFolders servers)
    {
        if (!System.IO.Directory.Exists(RootPath)) return;
        var used = FoldersUsed;
        var (wanted, now) = (WantedFolders(servers), System.DateTime.UtcNow);
        var kept = used.Keep(Stamps.Known(), dataDir, HashesOf(dataDir), wanted, now);
        bool all = true;
        foreach (var d in System.IO.Directory.GetDirectories(RootPath))
        {
            var name = System.IO.Path.GetFileName(d);
            bool stays = UiGenerator.HashOfKey(name) is { } gfx ? kept.Has(gfx) : DataCache.InputsOf(d) is { } inputs && inputs.All(kept.Has);
            if (!stays && !Ms2.Formats.Cache.CacheStore.RecentlyTouched(d, PruneGrace))
                try { System.IO.Directory.Delete(d, true); } catch (System.Exception e) { all = false; EngineCalls.Warn($"per-install files: {d}: {e.Message}"); }
        }
        // the navmeshes earlier versions kept, one per visited map: a field needs none now
        var navmesh = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(RootPath), "navmesh");
        if (System.IO.Directory.Exists(navmesh))
            try { System.IO.Directory.Delete(navmesh, true); } catch (System.Exception e) { EngineCalls.Warn($"per-install files: {navmesh}: {e.Message}"); }
        if (all) used.Forget(wanted, now);      // else the rest goes at the next start
        try { System.IO.File.Delete(System.IO.Path.Combine(RootPath, "gfx-stamp.txt")); } catch (System.IO.IOException) { }   // the stamp file of the first layout
    }
}
