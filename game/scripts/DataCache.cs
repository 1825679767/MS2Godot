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
/// The tables the game derives from the player's client, kept per install (built by the setup screen, read at field
/// entry instead of parsed): user://uigen/data-KEY/, where KEY hashes the archives they are read from (Xml.m2d and its
/// index). Each file's own key adds the load's configuration and the build of the code (<see cref="CacheStore"/>), so a
/// changed client, language or build reads as a missing file and that table is parsed again (and its file rewritten).
/// MS2_UICACHE=off parses as without the cache; =check reads both and logs the first difference.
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
    internal static void Init() => UiCode.UseCaches();

    /// <summary>Points the tables the libraries read once per pack set (<see cref="CacheStore.Of"/>) at this install's store.</summary>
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

    /// <summary>The archives' bytes hashed again (not by stamp) are the ones the folder <paramref name="dir"/> is named for.</summary>
    static bool InputsMatch(string dataDir, string dir)
    {
        try { return InputsOf(dir) is { } had && Inputs(dataDir).Select(f => UiCode.Stamps.Hash(f, reread: true)).SequenceEqual(had); }
        catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { return true; }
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
    /// The quest tables, from the cache when it holds this load (else parsed and cached); the outcome goes to the perf log.
    /// One table per data folder and load settings while it is in use: the NPC dialogs and the HUD's dialogs share it through
    /// <see cref="TextTables.Quests"/> (the table is read-only once loaded, but for the reward rates of <see cref="SetQuestRates"/>), so entering a field reads it once, not once per asker.
    /// </summary>
    public static QuestTable Quests(PackSet packs, QuestConfig c)
    {
        string key = packs.DataDir + "\n" + QuestTable.CacheConfigEnabled(c.Languages, c.Locale, c.FeaturesOn);
        lock (questTables)
        {
            if (questTables.TryGetValue(key, out var weak) && weak.TryGetTarget(out var had)) return had;
            var t = QuestTable.LoadEnabled(packs, c.Languages, c.Locale, c.FeaturesOn, Store(packs.DataDir), out var outcome);
            Log(outcome);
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

    /// <summary>The setup step (a worker thread): writes the files of the tables that are missing; the names of those built.</summary>
    public static List<string> Build(PackSet packs, QuestConfig quests, System.Action<string, double> progress) =>
        Build(packs, quests, progress, again: true);

    static readonly object tablesGate = new();
    static volatile string tablesTried;   // the data folder whose tables were built, or tried, in this process
    static System.Threading.Tasks.Task tablesTask = System.Threading.Tasks.Task.CompletedTask;

    /// <summary><see cref="BuildTablesOnce(PackSet)"/> on a worker, for the loading screen of the start: the task to wait for (the same
    /// one each time), null when there is nothing to build. Main thread.</summary>
    public static System.Threading.Tasks.Task TablesOnce(PackSet packs)
    {
        if (!tablesTask.IsCompleted) return tablesTask;
        if (tablesTried == packs.DataDir) return null;
        _ = UiCode.RootPath;   // an engine call: read here, not on the worker
        var tables = QuestConfig.Current(packs);
        return tablesTask = System.Threading.Tasks.Task.Run(() => BuildTablesOnce(packs, tables));
    }

    /// <summary>The tables of <see cref="Build(PackSet, QuestConfig, System.Action{string, double})"/> when no setup step built them in
    /// this process (the game scene started on its own, or the setup's build failed), so that no reader parses one on the main thread
    /// later. Tried once per data folder, table by table: one that fails is parsed by its first reader. A game or field scene started
    /// on its own has no loading screen and calls this before its first table; a start through the login waits for
    /// <see cref="TablesOnce"/> under its loading screen, and finds them here.</summary>
    public static void BuildTablesOnce(PackSet packs)
    {
        if (tablesTried != packs.DataDir) BuildTablesOnce(packs, QuestConfig.Current(packs));
    }

    static void BuildTablesOnce(PackSet packs, QuestConfig quests)
    {
        lock (tablesGate)
        {
            if (tablesTried == packs.DataDir) return;
            var built = new List<string>();
            var failed = new List<string>();
            try
            {
                if (Store(packs.DataDir) is { } s && CacheStore.Mode != "off") BuildTables(packs, quests, s, built, null, failed);
            }
            catch (System.Exception e) { failed.Add(e.GetBaseException().Message); }
            tablesTried = packs.DataDir;
            if (built.Count > 0) EngineCalls.Print("table cache built by the game's start: " + string.Join(", ", built));
            if (failed.Count > 0) EngineCalls.Warn("table cache: not built: " + string.Join(", ", failed));
        }
    }

    static List<string> Build(PackSet packs, QuestConfig quests, System.Action<string, double> progress, bool again)
    {
        var built = new List<string>();
        var s = Store(packs.DataDir);
        if (s == null || CacheStore.Mode == "off") return built;
        s.RemoveLeftovers();
        const string phase = "Reading the client's quest data";
        progress?.Invoke(phase, 0);
        BuildTables(packs, quests, s, built, f => progress?.Invoke(phase, 0.99 * f));
        lock (tablesGate) tablesTried = packs.DataDir;
        // a table built: the archive was read, so its bytes are hashed again; a folder named for other bytes than the ones
        // its files were built from (a file changed under its stamp) is removed and the tables are built in the folder of
        // the file as it is, so no session reads tables of other bytes
        if (built.Count > 0 && !InputsMatch(packs.DataDir, s.Dir))
        {
            EngineCalls.Warn("table cache: the client's tables changed under their stamp; building them again");
            try { System.IO.Directory.Delete(s.Dir, true); } catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { }
            lock (gate) { storeData = null; store = null; }
            if (again) return Build(packs, quests, progress, again: false);
            return built;
        }
        // the archives' file lists (each keyed by its own index file): a session opens them from these, not the .m2h
        var archives = PackIndex.Archives(packs.DataDir).ToList();
        for (var i = 0; i < archives.Count; i++)
        {
            var m2d = PackSet.ResolveFile(packs.DataDir, archives[i] + ".m2d") ?? System.IO.Path.Combine(packs.DataDir, archives[i] + ".m2d");
            if (PackIndex.BuildCache(archives[i], m2d, s)) built.Add("index " + archives[i]);
            progress?.Invoke(phase, 0.99 + 0.01 * (i + 1) / archives.Count);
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

    /// <summary>The client's tables. With <paramref name="failed"/> as in <see cref="BuildLanguage"/>.</summary>
    static void BuildTables(PackSet packs, QuestConfig quests, CacheStore s, List<string> built, System.Action<double> progress, List<string> failed = null)
    {
        void Table(string name, System.Func<bool> build)
        {
            try { if (build()) built.Add(name); }
            catch (System.Exception e) when (failed != null) { failed.Add($"{name} ({e.GetBaseException().Message})"); }
        }
        Table("field graph", () => { built.AddRange(QuestMapGraph.BuildCache(packs, s)); return false; });
        progress?.Invoke(0.1);
        // the item files' rows by id (CItemDataTable::LoadItemDataFile): an item window's first open reads the rows it shows
        // (before the tables: the beauty coupons look their items up)
        Table("item files", () => Ms2.Ui.Items.ItemDataTable.BuildCache(packs, s));
        Table("map files", () => PerFileTable.BuildCache(packs, s, "map/", "fieldData"));
        Table("npc files", () => PerFileTable.BuildCache(packs, s, "npc/", "npc"));
        Table("quest files", () => PerFileTable.BuildCache(packs, s, "quest/", "quest"));
        Table("guide events", () => Ms2.Ui.Guide.GuideTable.BuildCache(packs, s));
        // the item models' heads and slots: an item's first tooltip and its worn look read them
        Table("item models", () => Ms2.Ui.Items.ItemModelTable.BuildCache(packs, s));
        Table("glide rows", () => Ms2.Ui.Skills.GlideDataTable.BuildCache(packs, s));
        // the skills' elements, read back skill by skill: the skill tables of a session read what is cast
        Table("skill elements", () => Ms2.Ui.Skills.SkillElementStore.BuildCache(packs, s));
        // the black market search's items on data without a table of them: read from thousands of item files
        Table("black market names", () => Ms2.Ui.BlackMarketItemIds.BuildCache(packs, s));
        progress?.Invoke(0.3);
        BuildLanguage(packs, quests, s, built, f => progress?.Invoke(0.3 + 0.7 * f), failed);
    }

    /// <summary>The tables that hold a language's text (after the ones that hold none: the beauty coupons look their items up
    /// in the item files, GMS2's npc rows are read from the npc files). A table with a language in its key belongs here, not in
    /// <see cref="Build(PackSet, QuestConfig, System.Action{string, double})"/>'s own list: a language chosen in the session
    /// finds only these missing. With <paramref name="failed"/> (that language's build) a table that cannot be built or written is
    /// named there and the others are still built, and the build ends between two tables once <paramref name="wanted"/> says no;
    /// without (the setup) it throws.</summary>
    static void BuildLanguage(PackSet packs, QuestConfig c, CacheStore s, List<string> built, System.Action<double> progress,
        List<string> failed = null, System.Func<bool> wanted = null)
    {
        void Table(string name, System.Func<bool> build, double done)
        {
            if (wanted?.Invoke() == false) return;
            try { if (build()) built.Add(name); }
            catch (System.Exception e) when (failed != null) { failed.Add($"{name} ({e.GetBaseException().Message})"); }
            progress?.Invoke(done);
        }
        Table("quests", () => QuestTable.BuildCacheEnabled(packs, c.Languages, c.Locale, c.FeaturesOn, s), 0.6);
        Table("missions", () => FieldMissions.BuildCacheEnabled(packs, c.Languages, c.Locale, c.FeaturesOn, s), 0.8);
        Table("gametables", () => Ms2.Ui.GameTables.BuildCache(packs, c.Language, s), 0.85);
        // the npc rows and names: every field's npc spawn and quest guide read them
        Table("npc table", () => NpcTable.BuildCache(packs, c.Language, s), 0.9);
        // the npc talk scripts and their texts: every field's first talk check reads them
        Table("npc scripts", () => NpcScriptTable.BuildCache(packs, c.Language, s), 0.95);
        Table("guide strings", () => Ms2.Ui.Guide.GuideStrings.BuildCache(packs, c.Language, s), 1);
    }

    /// <summary>The chosen languages' builds: one at a time, and only the language the player wants now.</summary>
    static readonly LanguageTableBuilds languageBuilds = new();

    /// <summary>The language that waits to be put to use (null: none): only its tables are still built.</summary>
    public static void WantLanguage(string dataDir, string language) => languageBuilds.Choose(dataDir, language);

    /// <summary>The setup step's part for a language chosen in the session (<see cref="GameOptions.PendingLanguageTables"/>): the
    /// setup built the files of the language it started with, so the first use of another one parsed its tables and wrote
    /// their files on whichever thread asked, the main one too. The task ends when they are written (at once when they are
    /// current); a table that fails is logged and then parsed on its first use as before (the result is false), and a build whose
    /// language is no longer wanted ends early. Main thread.</summary>
    public static System.Threading.Tasks.Task<bool> PrepareLanguage(PackSet packs, string language)
    {
        _ = UiCode.RootPath;   // an engine call: read here, not on the worker
        return languageBuilds.For(packs.DataDir, language, wanted => System.Threading.Tasks.Task.Run(() =>
        {
            var failed = new List<string>();
            try
            {
                if (Store(packs.DataDir) is not { } s || CacheStore.Mode == "off") return true;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var built = new List<string>();
                BuildLanguage(packs, QuestConfig.Of(packs, language), s, built, null, failed, wanted);
                if (built.Count > 0) EngineCalls.Print($"table cache built for {language}: {string.Join(", ", built)} in {sw.Elapsed.TotalSeconds:F1} s");
            }
            catch (System.Exception e) { failed.Add(e.GetBaseException().Message); }
            if (failed.Count > 0) EngineCalls.Warn($"table cache for {language}: {string.Join("; ", failed)}: parsed on first use instead");
            return failed.Count == 0;
        }));
    }
}
