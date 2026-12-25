using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2Godot.Ui;

namespace Ms2Godot;

/// <summary>
/// What the game keeps per install of the player's client (built by the setup screen): the archives' file lists and the asset
/// catalog in user://uigen/data-KEY/, where KEY hashes the archives the client's tables are in (Xml.m2d and its index), and the UI's
/// layouts, fonts and images next to the UI code. The tables themselves are read from the client's files (no copy is kept). Each file's
/// own key adds the hash of its archive and the build of the code (<see cref="CacheStore"/>), so a changed client or build reads as a
/// missing file. MS2_UICACHE=off reads the archives as without the files; =check reads both and logs the first difference.
/// </summary>
public static class DataCache
{
    const string InputsFile = "inputs.txt";
    static readonly object gate = new();
    static string storeData;
    static CacheStore store;

    // The caches are in place before the first archive opens (the Xml index is read before any UI asset exists), whichever
    // scene the game starts in (called by the module initializer, <see cref="Precompiled"/>, after the libraries' precompiled
    // images are loaded). Only the hooks are set here; nothing is read or hashed until a pack set asks.
    internal static void Init() => Use();

    /// <summary>Points the per-install files the libraries read (<see cref="CacheStore.Of"/>) at this install's store.</summary>
    public static void Use()
    {
        CacheStore.Of = p => Store(p.DataDir);
        CacheStore.HashOf = f => UiCode.Stamps.Hash(f);
        CacheStore.Logged = Log;
    }

    static void Log(CacheStore.Outcome outcome)
    {
        if (outcome == null) return;
        // check mode: a cached table that differs from the rebuilt one is a cache bug, not a log line
        if (outcome.Diff != null) EngineCalls.Warn("table cache: " + outcome);
        else if (PerfLog.On)
        {
            // a piece parsed on first use: who asked for it (the setup step should have built it)
            string asker = outcome.Source == "parse" ? "\n" + string.Join("\n", new System.Diagnostics.StackTrace(1).ToString().Split('\n').Take(24)) : "";
            EngineCalls.Print("table cache: " + outcome + asker);
        }
    }

    /// <summary>The client archives the tables are read from.</summary>
    static IEnumerable<string> Inputs(string dataDir) => new[] { "Xml.m2d", "Xml.m2h" }.Select(f => PackSet.ResolveFile(dataDir, f) ?? System.IO.Path.Combine(dataDir, f));

    /// <summary>The store of a data folder, or null when its archives can't be hashed (the tables are then parsed).</summary>
    public static CacheStore Store(string dataDir)
    {
        lock (gate)
        {
            if (storeData == dataDir) return store;
            CacheStore s = null;
            try
            {
                var hashes = Inputs(dataDir).Select(f => UiCode.Stamps.Hash(f)).ToArray();
                var key = System.Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", hashes))));
                var dir = System.IO.Path.Combine(UiCode.RootPath, "data-" + key[..16].ToLowerInvariant());
                System.IO.Directory.CreateDirectory(dir);
                var inputs = System.IO.Path.Combine(dir, InputsFile);
                // a list missing or cut short (a process stopped while writing it before it was written this way) is written again
                if (!(InputsOf(dir) is { } had && had.SequenceEqual(hashes))) WriteInputs(inputs, hashes);
                s = new CacheStore(dir);
            }
            catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException)
            {
                EngineCalls.Warn("table cache: " + e.Message);
            }
            storeData = dataDir;
            return store = s;
        }
    }

    /// <summary>Writes the folder's archive hashes whole or not at all (a temporary file renamed into place): a folder whose
    /// list is cut short would read as made for other archives and be pruned with its tables.</summary>
    internal static void WriteInputs(string path, string[] hashes)
    {
        var tmp = path + ".tmp" + System.Environment.ProcessId;
        try
        {
            // the temporary files of earlier writes that did not finish (their process gone)
            var name = System.IO.Path.GetFileName(path) + ".tmp";
            foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(path), name + "*"))
                if (int.TryParse(System.IO.Path.GetFileName(f).AsSpan(name.Length), out int pid) && !Ms2.Formats.Cache.CacheStore.Running(pid))
                    try { System.IO.File.Delete(f); } catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { }
            System.IO.File.WriteAllLines(tmp, hashes);
            System.IO.File.Move(tmp, path, true);
        }
        catch
        {
            try { System.IO.File.Delete(tmp); } catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>The archive hashes a data-KEY folder was made for, or null when it is not one.</summary>
    public static string[] InputsOf(string dir)
    {
        if (!System.IO.Path.GetFileName(dir).StartsWith("data-", System.StringComparison.Ordinal)) return null;
        var f = System.IO.Path.Combine(dir, InputsFile);
        try { return System.IO.File.Exists(f) ? System.IO.File.ReadAllLines(f).Where(l => l.Length == 40).ToArray() is { Length: > 0 } h ? h : null : null; }
        catch (System.IO.IOException) { return null; }
    }

    /// <summary>The session's settings a quest table load depends on (the string languages, the locale, the enabled features).</summary>
    public sealed class QuestConfig
    {
        public string[] Languages;
        /// <summary>The string language the UI's game tables load with (<see cref="Ms2.Ui.GameTables.Shared"/>).</summary>
        public string Language;
        public string Locale;
        public IReadOnlyCollection<string> FeaturesOn;

        /// <summary>What the HUD and the NPC dialogs load with (read on the main thread: the options are Godot's).</summary>
        public static QuestConfig Current(PackSet packs) => Of(packs, GameOptions.StringLanguage);

        /// <summary><see cref="Current"/> with the language given (any thread).</summary>
        public static QuestConfig Of(PackSet packs, string language) => new()
        {
            Languages = new GameStrings(packs, language).Languages,
            Language = language,
            Locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs),
            FeaturesOn = Ms2.Ui.LobbyFeatures.Enabled(packs),
        };
    }

    // weak: TextTables.Quests holds the one of the language in use, and the one of a language left goes with its last reader
    static readonly Dictionary<string, System.WeakReference<QuestTable>> questTables = new(System.StringComparer.Ordinal);

    /// <summary>
    /// The quest tables, read from the client's files.
    /// One table per data folder and load settings while it is in use: the NPC dialogs and the HUD's dialogs share it through
    /// <see cref="TextTables.Quests"/> (the table is read-only once loaded, but for the reward rates of <see cref="SetQuestRates"/>), so entering a field reads it once, not once per asker.
    /// </summary>
    public static QuestTable Quests(PackSet packs, QuestConfig c)
    {
        string key = packs.DataDir + "\n" + QuestTable.LoadKey(c.Languages, c.Locale, c.FeaturesOn);
        lock (questTables)
        {
            if (questTables.TryGetValue(key, out var weak) && weak.TryGetTarget(out var had)) return had;
            var t = QuestTable.LoadEnabled(packs, c.Languages, c.Locale, c.FeaturesOn);
            if (questRates != null) t.ApplyRates(questRates);
            questTables[key] = new(t);
            return t;
        }
    }

    static System.Func<int, int, (float Exp, float Meso)> questRates;

    /// <summary>The server's quest reward rates (<see cref="QuestTable.ApplyRates"/>) for every quest table in use and each one loaded
    /// later; null puts the files' rewards back.</summary>
    public static void SetQuestRates(System.Func<int, int, (float Exp, float Meso)> rates)
    {
        lock (questTables)
        {
            questRates = rates;
            foreach (var weak in questTables.Values)
                if (weak.TryGetTarget(out var t)) t.ApplyRates(rates);
        }
    }

    static (string Data, string Language, System.Threading.Tasks.Task Read) tables;

    /// <summary>The language's game tables (<see cref="Ms2.Ui.GameTables.Shared"/>), read from the client's files on a worker: the start's read,
    /// and a chosen language's before it is put to use, so no scene reads them on its own frame. One task for the same data folder and
    /// language; a read that fails is logged and the first reader tries again. Main thread.</summary>
    public static System.Threading.Tasks.Task ReadTables(PackSet packs, string language)
    {
        if (tables.Read != null && tables.Data == packs.DataDir && tables.Language == language) return tables.Read;
        tables = (packs.DataDir, language, System.Threading.Tasks.Task.Run(() =>
        {
            try { Ms2.Ui.GameTables.Shared(packs, language); }
            catch (System.Exception e) { EngineCalls.Warn($"game tables for {language}: {e.GetBaseException().Message}"); }
        }));
        return tables.Read;
    }

    /// <summary>The copies of the client's tables an earlier version kept: every table is read from the client's own files now.</summary>
    static void RemoveTableFiles(string dataDir, string dir)
    {
        var old = System.IO.Directory.GetFiles(dir, "*.bin").Where(f => System.IO.Path.GetFileName(f) is var n
            && !n.StartsWith("index-", System.StringComparison.Ordinal) && !n.StartsWith("asset-web-", System.StringComparison.Ordinal)).ToList();
        var code = System.IO.Path.GetDirectoryName(UiCode.DllPath(dataDir));
        if (System.IO.Directory.Exists(code)) old.AddRange(System.IO.Directory.GetFiles(code, "additional-*"));
        old.AddRange(System.IO.Directory.GetFiles(UiCode.RootPath, "xml-stamp*.txt"));
        foreach (var f in old)
            try { System.IO.File.Delete(f); } catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { }
    }

    /// <summary>The setup step (a worker thread): writes the files that are missing; the names of those built.</summary>
    public static List<string> Build(PackSet packs, System.Action<string, double> progress)
    {
        var built = new List<string>();
        var s = Store(packs.DataDir);
        if (s == null || CacheStore.Mode == "off") return built;
        s.RemoveLeftovers();
        RemoveTableFiles(packs.DataDir, s.Dir);
        const string phase = "Reading the client's archives";
        progress?.Invoke(phase, 0);
        // the archives' file lists (each keyed by its own index file): a session opens them from these, not the .m2h
        var archives = PackIndex.Archives(packs.DataDir).ToList();
        for (var i = 0; i < archives.Count; i++)
        {
            var m2d = PackSet.ResolveFile(packs.DataDir, archives[i] + ".m2d") ?? System.IO.Path.Combine(packs.DataDir, archives[i] + ".m2d");
            if (PackIndex.BuildCache(archives[i], m2d, s)) built.Add("index " + archives[i]);
            progress?.Invoke(phase, (double)(i + 1) / archives.Count);
        }
        // the asset-web catalog (keyed by its own archive): a field build resolves its models' llids from this file
        if (AssetIndex.BuildCache(packs, s)) built.Add("asset catalog");
        // the movies' layouts (keyed by the Gfx archive, in the UI code's folder): a dialog's first open reads its file
        const string layoutPhase = "Reading the client's UI layouts";
        progress?.Invoke(layoutPhase, 0);
        int layouts = LayoutCache.BuildAll(packs, f => progress?.Invoke(layoutPhase, f));
        if (layouts > 0) built.Add(layouts + " layouts");
        // the text fonts' TTFs (in the same folder): every field load's HUD shows them
        int fonts = FontCache.BuildAll(packs);
        if (fonts > 0) built.Add(fonts + " fonts");
        // the UI's atlases, decoded to their pixels (in the same folder): a dialog's first open reads its atlases' files
        const string atlasPhase = "Reading the client's UI images";
        progress?.Invoke(atlasPhase, 0);
        int atlases = AtlasCache.BuildAll(packs, f => progress?.Invoke(atlasPhase, f));
        if (atlases > 0) built.Add(atlases + " atlases");
        return built;
    }
}
