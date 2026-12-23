using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field the world map opens on (GetFieldToShow @0x141b57410, uiworldmapdialog.cpp:843-880) in a home and in a field without a
/// tile, the mission attack's name movie on a tile (:1913-1919) and the dialog's saved filters (:446-452, :464-477).
/// </summary>
[DataFixture]
public sealed class WorldMapShownFieldTests
{
    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    static readonly PerDataSet<(PackSet Packs, MovieSource Movies, FieldMeta Meta)> dataBySet = new();

    static (PackSet Packs, MovieSource Movies, FieldMeta Meta) Data()
    {
        if (dataBySet.Value.Packs == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p), FieldMeta.Load(p));
        }
        return dataBySet.Value;
    }

    /// <summary>A table of its own for each test: the selected field is kept in it.</summary>
    static WorldMapTable NewTable()
    {
        var (packs, _, meta) = Data();
        return WorldMapTable.Load(packs, GameTables.Shared(packs, "en").MapName, id => meta.ParentFields.TryGetValue(id, out int p) ? p : null);
    }

    static (UiHost Host, WorldMapController C) Open(WorldMapTable table, int field, Action<WorldMapController> configure = null, MemoryFolder folder = null)
    {
        var (packs, movies, _) = Data();
        var c = new WorldMapController { Table = table, FieldId = field, HasPlayer = () => true };
        c.SetFieldMissionMode();            // its load selects the field the map shows
        configure?.Invoke(c);
        var (_, player) = movies.Open(c.Movie, r => r.Budget = 200_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) }) { Folder = folder };
        Assert.That(host.Load(), Is.True);
        return (host, c);
    }

    const int Town = 2000062, Other = 2000001, Home = 62000000, Untiled = 2099999;

    [SetUp]
    public void TheFieldsAreWhatTheTestsTakeThemFor()
    {
        var t = NewTable();
        Assert.That(t.FindTile(Town), Is.Not.Null);
        Assert.That(t.FindTile(Other), Is.Not.Null);
        Assert.That(t.FindTile(Untiled), Is.Null);
        Assert.That(t.ParentField(Untiled), Is.Null);
        Assert.That(t.FindTile(Home), Is.Null);
    }

    [Test]
    [GameData]
    public void InAFieldWithoutATileTheMapShowsTheLastFieldThatHadOne()
    {
        var table = NewTable();
        var trail = new WorldMapFieldTrail();
        trail.Entered(Other, table);
        trail.Entered(Town, table);
        trail.Entered(Untiled, table);
        Assert.That(Open(table, Untiled).C.SelectedField, Is.EqualTo((uint)Town));
    }

    /// <summary>The table is read at the first open: the fields entered before it count too, and a new table gets them again.</summary>
    [Test]
    [GameData]
    public void TheFieldsEnteredBeforeTheTableWasReadCount()
    {
        var trail = new WorldMapFieldTrail();
        trail.Entered(Town, null);
        trail.Entered(Other, null);
        trail.Entered(Town, null);
        trail.Entered(Untiled, null);
        var table = NewTable();
        trail.Use(table);
        Assert.That(table.SelectedField, Is.EqualTo((uint)Town), "the last tiled one, also when it was entered twice");
        trail.Entered(Other, table);
        Assert.That(table.SelectedField, Is.EqualTo((uint)Other));
        var again = NewTable();
        trail.Use(again);
        Assert.That(again.SelectedField, Is.EqualTo((uint)Other), "another table");
        trail.Entered(0, again);
        Assert.That(again.SelectedField, Is.EqualTo((uint)Other), "no field");
    }

    [Test]
    [GameData]
    public void InAHomeTheMapShowsTheFieldTheCharacterCameFrom()
    {
        var table = NewTable();
        int from = Town;
        void Configure(WorldMapController c) { c.InHome = f => f == Home; c.HomeReturnMap = () => from; }
        table.SelectFieldTile(Other);
        Assert.That(Open(table, Home, Configure).C.SelectedField, Is.EqualTo((uint)Town));
        from = 0;
        Assert.That(Open(table, Home, Configure).C.SelectedField, Is.EqualTo((uint)Other), "without one the last field that had a tile");
        from = Town;
        Assert.That(Open(table, Other, Configure).C.SelectedField, Is.EqualTo((uint)Other), "outside a home the field itself");
    }

    [Test]
    [GameData]
    public void AMissionAttacksTileHasTheAlliancesNameMovie()
    {
        var table = NewTable();
        var tile = table.FindTile(Town);
        int alliance = 0;
        var (_, c) = Open(table, Town, x => x.MissionAttackAlliance = f => f == Town ? alliance : 0);
        var plain = c.TileObject(tile);
        var otherPlain = c.TileObject(table.FindTile(Other)).GetValueOrDefault("nameMovie");
        alliance = 3;
        var o = c.TileObject(tile);
        Assert.That(o["nameMovie"], Is.EqualTo("lumiknight"));
        Assert.That(o["nameAlign"], Is.EqualTo(0));
        Assert.That(plain.GetValueOrDefault("nameMovie"), Is.Not.EqualTo("lumiknight"));
        Assert.That(c.TileObject(table.FindTile(Other)).GetValueOrDefault("nameMovie"), Is.EqualTo(otherPlain), "the other tiles keep theirs");
    }

    [Test]
    [GameData]
    public void TheTwoLevelFiltersAreKeptOverTheNextStart()
    {
        var folder = new MemoryFolder();
        foreach (var (quest, dungeon) in new[] { (true, false), (false, true), (true, true), (false, false) })
        {
            var (_, c) = Open(NewTable(), Town, folder: folder);
            c.DisplayProperQuest = quest;
            c.DisplayProperDungeon = dungeon;
            c.Close();
            var (_, next) = Open(NewTable(), Town, folder: folder);
            Assert.That((next.DisplayProperQuest, next.DisplayProperDungeon), Is.EqualTo((quest, dungeon)));
        }
    }

    /// <summary>A file an older version wrote has the place only: the filters are off as before, and nothing of the file is lost.</summary>
    [Test]
    [GameData]
    public void AFileWithoutTheFiltersLeavesThemOff()
    {
        var folder = new MemoryFolder();
        var (_, first) = Open(NewTable(), Town, folder: folder);
        first.Close();
        string name = folder.Files.Keys.Single();
        var old = System.Xml.Linq.XDocument.Parse(folder.Files[name]);
        old.Root!.Element("setting")!.Remove();
        string before = old.ToString();
        folder.Files[name] = before;
        var (_, c) = Open(NewTable(), Town, folder: folder);
        Assert.That((c.DisplayProperQuest, c.DisplayProperDungeon), Is.EqualTo((false, false)));
        c.Close();
        var now = System.Xml.Linq.XDocument.Parse(folder.Files[name]);
        now.Root!.Element("setting")!.Remove();
        // the names, not the numbers: a place is written with three decimals and may move by the last one
        static IEnumerable<string> Names(System.Xml.Linq.XElement root) =>
            root.DescendantsAndSelf().SelectMany(e => e.Attributes().Select(a => $"{e.Name}.{a.Name}").Prepend(e.Name.ToString()));
        Assert.That(Names(now.Root), Is.EqualTo(Names(System.Xml.Linq.XDocument.Parse(before).Root!)));
    }
}
