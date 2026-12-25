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
/// What the game keeps per install of the player's client (built by the setup screen): the UI's layouts, fonts and images, next to
/// the UI code in user://uigen. The archives' file lists, the asset catalog and the client's tables have no saved copy: they are
/// read from the client's files. MS2_UICACHE=off reads as without the files; =check reads both and logs the first difference.
/// </summary>
public static class DataCache
{
    /// <summary>The log of the per-install files, in place before the first is read (called by the module initializer,
    /// <see cref="Precompiled"/>, after the libraries' precompiled images are loaded).</summary>
    internal static void Init() => CacheStore.Logged = Log;

    static void Log(CacheStore.Outcome outcome)
    {
        if (outcome == null) return;
        // check mode: a saved file that differs from the rebuilt one is a cache bug, not a log line
        if (outcome.Diff != null) EngineCalls.Warn("table cache: " + outcome);
        else if (PerfLog.On)
        {
            // a piece parsed on first use: who asked for it (the setup step should have built it)
            string asker = outcome.Source == "parse" ? "\n" + string.Join("\n", new System.Diagnostics.StackTrace(1).ToString().Split('\n').Take(24)) : "";
            EngineCalls.Print("table cache: " + outcome + asker);
        }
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

    /// <summary>The copies of the client's tables, file lists and asset catalog an earlier version kept.</summary>
    static void RemoveTableFiles(string dataDir)
    {
        if (!System.IO.Directory.Exists(UiCode.RootPath)) return;
        static bool Gone(System.Exception e) => e is System.IO.IOException or System.UnauthorizedAccessException;
        foreach (var d in System.IO.Directory.GetDirectories(UiCode.RootPath, "data-*"))
            try { System.IO.Directory.Delete(d, true); } catch (System.Exception e) when (Gone(e)) { }
        var code = System.IO.Path.GetDirectoryName(UiCode.DllPath(dataDir));
        var old = System.IO.Directory.GetFiles(UiCode.RootPath, "xml-stamp*.txt")
            .Concat(System.IO.Directory.Exists(code) ? System.IO.Directory.GetFiles(code, "additional-*") : System.Array.Empty<string>());
        foreach (var f in old)
            try { System.IO.File.Delete(f); } catch (System.Exception e) when (Gone(e)) { }
    }

    /// <summary>The setup step (a worker thread): writes the files that are missing; the names of those built.</summary>
    public static List<string> Build(PackSet packs, System.Action<string, double> progress)
    {
        var built = new List<string>();
        if (CacheStore.Mode == "off") return built;
        RemoveTableFiles(packs.DataDir);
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
