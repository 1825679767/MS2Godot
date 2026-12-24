using System.Collections.Concurrent;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Ui.WorldMap;

namespace Ms2Godot.Ui;

/// <summary>
/// The tables the guild, mail, world map, shop, market, character and skill windows read on their first open (the last four:
/// GameTables.ReadWindowTables), one copy per pack set and language, built on the field's loading worker
/// (<see cref="Prefetch"/>) so that first open finds them read. The client loads them at its start, not per window:
/// CGuildXmlData::Load (guildxmldata.cpp), LoadSystemMailContent, WorldMapManager and CFieldMissionTable.
/// Each table is built once: a window that opens while the worker builds it waits for that build, and one that opens before
/// the worker starts builds it on the main thread (the worker then finds it). A build that throws is not kept: the next
/// call builds again, as each open did before. Nothing changes the rows after the build, except the world map tiles'
/// Distance, which the world map window sets on the main thread at its open (BuildWorldTiles).
/// </summary>
static class WindowTables
{
    public sealed class Guild
    {
        public GuildSkillTable Skills;
        public GuildEventTable Events;
        public GuildHouseTable Houses;
        public GuildNpcTable Npcs;
        public GuildRaidTable Raids;
        public SeasonDataTable Seasons;
    }

    sealed class Set
    {
        public readonly ConcurrentDictionary<string, Lazy<Guild>> Guilds = new();
        public readonly ConcurrentDictionary<string, Lazy<BanTextChecker>> Checkers = new();
        public readonly ConcurrentDictionary<string, Lazy<WorldMapTable>> WorldMaps = new();
        public Lazy<FieldMissionTable> Missions;
    }

    static readonly PackCache<Set> sets = new();

    static Set Of(PackSet packs) => sets.GetOrCreateValue(packs);

    static T Get<T>(ConcurrentDictionary<string, Lazy<T>> d, string key, Func<T> make)
    {
        key ??= "";
        var lazy = d.GetOrAdd(key, _ => new Lazy<T>(make, LazyThreadSafetyMode.ExecutionAndPublication));
        try { return lazy.Value; }
        catch
        {
            d.TryRemove(new KeyValuePair<string, Lazy<T>>(key, lazy));   // a Lazy keeps its exception: drop it so the next call builds again
            throw;
        }
    }

    /// <summary>CGuildXmlData's tables (LoadGuildBuff, LoadGuildEvent, LoadGuildHouse, LoadGuildNpc, LoadGuildRaid) and the guild
    /// PvP seasons (CSeasonDataTable::Load), rows by the pack set's features.</summary>
    public static Guild GuildTables(PackSet packs, string language) => Get(Of(packs).Guilds, language, () =>
    {
        bool Available(System.Xml.Linq.XElement e) => Ms2.Ui.FeatureElements.IsAvailable(packs, e);
        return new Guild
        {
            Skills = new GuildSkillTable(packs, Available),
            Events = new GuildEventTable(packs, Available),
            Houses = new GuildHouseTable(packs, Available),
            Npcs = new GuildNpcTable(packs, Available),
            Raids = new GuildRaidTable(packs, Available),
            Seasons = new SeasonDataTable(packs, "GuildPvP", new GameStrings(packs, language)),
        };
    });

    /// <summary>The ban word checker of the language (BanTextChecker.FromPacks: banword.xml, ugcbanword.xml, reserveidall.xml).</summary>
    public static BanTextChecker Checker(PackSet packs, string language) =>
        Get(Of(packs).Checkers, language, () => BanTextChecker.FromPacks(packs, language));

    /// <summary>WorldMapManager's table with the names of the language's game tables and the shared field graph's parents.</summary>
    public static WorldMapTable WorldMap(PackSet packs, string language) => Get(Of(packs).WorldMaps, language, () =>
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, language);
        var meta = Ms2.Quest.QuestMapGraph.SharedMeta(packs);
        return WorldMapTable.Load(packs, tables.MapName, id => meta.ParentFields.TryGetValue(id, out int p) ? p : null);
    });

    /// <summary>CFieldMissionTable (table/fieldmission.xml).</summary>
    public static FieldMissionTable Missions(PackSet packs)
    {
        var s = Of(packs);
        var lazy = Volatile.Read(ref s.Missions);
        if (lazy == null)
        {
            var made = new Lazy<FieldMissionTable>(() => FieldMissionTable.Load(packs));
            lazy = Interlocked.CompareExchange(ref s.Missions, made, null) ?? made;
        }
        try { return lazy.Value; }
        catch
        {
            Interlocked.CompareExchange(ref s.Missions, null, lazy);   // as Get: a failed build is not kept
            throw;
        }
    }

    /// <summary>Reads the tables on a worker thread (the field's loading step): the windows' first opens find them built.
    /// Pure pack reads, no engine calls.</summary>
    public static void Prefetch(PackSet packs, string language)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            void Try(string what, Action a)
            {
                try { a(); }
                catch (Exception e) { EngineCalls.Warn($"window tables {what}: {e.Message}"); }
            }
            Try("world map", () => WorldMap(packs, language));
            Try("field missions", () => Missions(packs));
            Try("dungeon rooms", () => _ = Ms2.Ui.GameTables.Shared(packs, language).DungeonRooms);
            Try("guild", () => GuildTables(packs, language));
            Try("ban words", () => Checker(packs, language));
            Try("mail", () => Ms2.Ui.MailTexts.Rows(packs, new GameStrings(packs, language).Languages, Ms2.Ui.LobbyFeatures.LocaleOf(packs)));   // as HudScene.MailTexts asks
            Ms2.Ui.GameTables.Shared(packs, language).ReadWindowTables(Try);
        });
    }
}
