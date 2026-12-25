using Ms2.Net.Packets;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The world map: WorldMapManager's tile order (synthetic tiles) and uiworldmapdialog run by its own ActionScript
/// with UIWorldMapDialog's C++ side (needs MS2_DATA).</summary>
[NonParallelizable]   // sets UiHost.Tooltips, which every UiHost movie reads
[DataFixture]
public partial class WorldMapTests
{
    Func<string, string> commonByKeyBefore;

    [SetUp]
    public void KeepCommonByKey() => commonByKeyBefore = MessageBoxData.CommonByKey;

    [TearDown]
    public void GiveBackCommonByKey() => MessageBoxData.CommonByKey = commonByKeyBefore;

    static WorldMapTable.Tile T(int type, int x, int y, int z, int size = 1) => new() { TileType = type, X = x, Y = y, Z = z, Size = size };

    [Test]
    public void TilesSortByTypeThenHeightThenFrontToBack()
    {
        var a = T(0, 0, 0, 1);      // higher
        var b = T(0, 5, 5, 0);      // further along the turned y: first
        var c = T(0, 0, 0, 0);
        var d = T(1, 9, 9, 0);      // the sky fortress after every map tile
        var list = new List<WorldMapTable.Tile> { d, a, c, b };
        WorldMapTable.Sort(list, WorldMapTable.TileLess);
        Assert.That(list, Is.EqualTo(new[] { b, c, a, d }));
    }

    [Test]
    [GameData]
    public void FieldRowsComeFromTheSharedFieldTable()
    {
        // GetXmlPath("Table", "fielddata.xml") is the entry FieldData reads (or the data has none): the world map reads the
        // rows FieldData holds, not the file a second time; every row is the one the document of the same entry gives
        Packs();
        var path = TablePath.Resolve(packs, "fielddata.xml");
        Assert.That(path, Is.Null.Or.EqualTo(Ms2.Formats.World.FieldData.Entry), "the data has no locale copy of the field table");
        Assert.That(WorldMapTable.FieldRows(packs), Is.SameAs(Ms2.Formats.World.FieldData.Rows(packs)));
        if (path == null) return;                                       // per-file tables: there was no second parse to drop
        var fresh = Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", path));
        Assert.That(WorldMapTable.FieldRows(packs).Select(r => r.Id), Is.EqualTo(fresh.Root!.Elements("fieldData").Select(f => (int)f.Attribute("id"))));
        Assert.That(table.Fields.Count, Is.GreaterThan(1000));
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static WorldMapTable table { get => tableBySet.Value; set => tableBySet.Value = value; }
    static readonly PerDataSet<WorldMapTable> tableBySet = new();
    static FieldMeta meta { get => metaBySet.Value; set => metaBySet.Value = value; }
    static readonly PerDataSet<FieldMeta> metaBySet = new();
    static Ms2.Formats.World.NpcTable npcs { get => npcsBySet.Value; set => npcsBySet.Value = value; }
    static readonly PerDataSet<Ms2.Formats.World.NpcTable> npcsBySet = new();
    static Ms2.Formats.World.DungeonRoomTable rooms { get => roomsBySet.Value; set => roomsBySet.Value = value; }
    static readonly PerDataSet<Ms2.Formats.World.DungeonRoomTable> roomsBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            meta = FieldMeta.Load(packs);
            npcs = new Ms2.Formats.World.NpcTable(packs);
            rooms = new Ms2.Formats.World.DungeonRoomTable(packs, FeatureElements.Constants(packs));
            var names = GameTables.Shared(packs, "en");
            table = WorldMapTable.Load(packs, names.MapName, id => meta.ParentFields.TryGetValue(id, out int p) ? p : null);
        }
        return packs;
    }

    static UiModel NewModel() => new(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    const uint Tria = 2000001;

    /// <summary>The town's name in the data's language ("Henesys" in the English tables).</summary>
    static string Henesys => NewModel().Tables.MapName(2000076);

    [Test]
    [GameData]
    public void TriaHasATileAndHenesysIsFound()
    {
        Packs();
        var tile = table.FindTile(Tria);
        Assert.That(tile, Is.Not.Null);
        Assert.That(table.WorldTiles(tile.World).Count(), Is.GreaterThan(50));
        var henesys = table.FindSearch(Henesys);
        Assert.That(henesys, Is.Not.Null);
        Assert.That(table.FindTile(henesys.MappedId)?.World, Is.EqualTo(tile.World), "Henesys is on Tria's island");
    }

    /// <summary>A model the way the HUD makes the world map's: HudScene.NewModel(hudModel) over the HUD's model, which has the local
    /// player (HasLocalPlayer, job group, level); the feature table by name as in NewModel.</summary>
    static UiModel HudShapedModel(int job, int level)
    {
        var hud = NewModel();
        hud.HasLocalPlayer = true;
        hud.Player.JobGroup = job;
        hud.Player.Level = level;
        return new UiModel(hud.Tables, hud) { FeatureEnabledByName = hud.FeatureEnabledByName };
    }

    /// <summary><paramref name="random"/>: the movie's generator from its first frame on (a tile draws its place while it is
    /// made); null = the process's, seeded by the tick clock.</summary>
    static (UiHost, WorldMapController, Runtime) Load(UiModel model = null, uint fieldId = Tria, Action<WorldMapController> setup = null, AsRandom random = null)
    {
        Packs();
        var c = new WorldMapController { Table = table, Meta = meta, FieldId = (int)fieldId, PlayerName = "Tester", PlayerLevel = 1, JobGroupId = 50,
                                         VisitedFields = new[] { Tria }, Npcs = npcs, Rooms = rooms };
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 200_000_000; if (random != null) r.Random = random; });
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model ?? NewModel());
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        for (int i = 0; i < 400 && c.QueuedTiles > 0; i++) { c.Process(); p.Tick(); }
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, rt);
    }

    [Test]
    [GameData]
    public void OpensOnTriasIslandAndDrawsEveryTile()
    {
        var (h, c, rt) = Load();
        Assert.That(c.SelectedWorld, Is.EqualTo(table.FindTile(Tria).World));
        Assert.That(c.QueuedTiles, Is.Zero, "FlushQueuedTiles emptied the queue");
        Assert.That(rt.Errors, Is.Empty);
        var info = h.Child("m_searchInfo");
        Assert.That(info, Is.Not.Null);
    }

    /// <summary>
    /// Every world page of the world map table (newworldmap's continents, the movie's world tabs): the tab's onChangeWorld
    /// (vfunc_28 :482) selects it, SendRequestWorldmapMode0 answers offline at once and BuildWorldTiles (:939) queues every
    /// tile of that world for createMap, which drains with no runtime error.
    /// </summary>
    [Test]
    [GameData]
    public void EveryWorldPageOpensAndDrawsItsTiles()
    {
        var (h, c, rt) = Load();
        var bad = new List<string>();
        foreach (var (w, tiles) in table.Worlds)
        {
            Assert.That(c.OnCallback("onChangeWorld", new object[] { w }), Is.True);
            int queued = c.QueuedTiles;
            for (int i = 0; i < 4000 && c.QueuedTiles > 0; i++) c.Process();
            TestContext.WriteLine($"world {w}: {tiles.Count} tiles, {queued} queued");
            if (c.SelectedWorld != w) bad.Add($"{w}: selected {c.SelectedWorld}");
            if (queued != tiles.Count) bad.Add($"{w}: {queued} of {tiles.Count} queued");
            if (c.QueuedTiles != 0) bad.Add($"{w}: {c.QueuedTiles} left");
        }
        foreach (var e in rt.Errors) bad.Add("error: " + e);
        // the pages are the continents' representWorldmapContinent worlds (WorldOfField): 102-105 on both data sets
        Assert.That(table.Worlds.Keys, Is.SupersetOf(new[] { 102, 103, 104, 105 }), "the four world pages");
        Assert.That(bad, Is.Empty);
    }

    [Test]
    [GameData]
    public void SearchAndClickSelectHenesys()
    {
        var (h, c, rt) = Load();
        c.SetPendingSearch(Henesys);
        uint henesys = table.FindSearch(Henesys).MappedId;
        Assert.That(c.OnCallback("onClickSearchInfo", new object[] { henesys }), Is.True);
        Assert.That(c.SelectedField, Is.EqualTo(henesys));
        Assert.That(c.OnCallback("OnRadioBtn", new object[] { 3 }), Is.True);
        Assert.That(c.Mode, Is.EqualTo(3));
        Assert.That(rt.Errors, Is.Empty);
        c.Close();
        for (int i = 0; i < 60 && !c.IsClosed; i++) h.Player.Tick();
        Assert.That(c.IsClosed, Is.True, "the close tween ended");
    }

    static WorldMapTable.Tile DungeonTile() =>
        table.Worlds.Values.SelectMany(l => l).FirstOrDefault(t => t.Dungeon != 0);

    [Test]
    [GameData]
    public void OnDungeonOpensTheRoomDialogBehindFeature0x1a()
    {
        var (_, c, _) = Load();
        var opened = new List<uint>();
        c.OpenDungeonOrRoomDialog = id => { opened.Add(id); return true; };
        c.FeatureEnabled = _ => false;
        Assert.That(c.OnCallback("OnDungeon", new object[] { 27003001u }), Is.True);
        Assert.That(opened, Is.Empty, "feature 0x1a off: nothing");
        c.FeatureEnabled = f => f == WorldMapController.DungeonRoomFeature;
        c.OnCallback("OnDungeon", new object[] { 27003001u });
        c.OnCallback("OnDungeon", new object[] { 20u });
        Assert.That(opened, Is.EqualTo(new[] { 27003001u, 20u }), "a room id or a dungeon id goes to OpenDungeonOrRoom as it is");
        c.OnCallback("OnDungeon", System.Array.Empty<object>());
        Assert.That(opened, Has.Count.EqualTo(2), "no argument, no open");
    }

    [Test]
    [GameData]
    public void ClickingATileWithADungeonRoomOpensTheRoom()
    {
        var (_, c, rt) = Load();
        var tile = DungeonTile();
        var plain = table.Worlds.Values.SelectMany(l => l).First(t => t.Dungeon == 0);
        if (tile == null) Assert.Ignore("no tile of this data set has a dungeon room");
        var opened = new List<uint>();
        c.OpenRoomDialog = id => opened.Add(id);
        c.OnCallback("OnMouseClickTile", new object[] { plain.FieldId, true });
        Assert.That(opened, Is.Empty, "a tile without a dungeon room opens nothing");
        c.OnCallback("OnMouseClickTile", new object[] { tile.FieldId, true });
        Assert.That(opened, Is.EqualTo(new[] { tile.Dungeon }), "OpenRoom(MapTile m_70)");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDungeonSearchIconOpensTheRoomWithoutAPlayer()
    {
        var (_, c, _) = Load();
        var opened = new List<uint>();
        c.OpenRoomDialog = id => opened.Add(id);
        Assert.That(c.HasPlayer(), Is.False);
        Assert.That(c.OnCallback("onClickSearchInfoIcon", new object[] { "icon_dungeon", 27003001u }), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { 27003001u }));
        c.OnCallback("onClickSearchInfoIcon", new object[] { "icon_other", 5u });
        Assert.That(opened, Has.Count.EqualTo(1), "another kind opens no room");
    }

    static PartyUser Member(long id, string name, int map, int channel) =>
        new() { AccountId = id + 100, CharacterId = id, Name = name, CurrentMapId = map, MapId = map, Level = 30, Channel = (ushort)channel };

    static PartyBook PartyBookOf(params (PartyUser User, bool Offline)[] members)
    {
        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 9, members[0].User.CharacterId, members.Select(m => new PartyInfoMember(m.Offline, m.User)).ToArray(), false, 0), 1, false);
        return book;
    }

    static string[] StringsOf(Dictionary<string, object> o, string key) => ((object[])o[key]).Cast<string>().ToArray();

    [Test]
    [GameData]
    public void PartyMembersOnOtherMapsShowOnTheirTilesWithTheirChannel()
    {
        // AddPartyMemberIcons (uiworldmapdialog.cpp:1247): the member's field m_28 gets (s_worldmap_tooltip_party name, the channel line);
        // the channel line is the enabled string for the current channel, else the disabled one (FUN_141b621d0); createMap carries both arrays
        var (_, c, _) = Load();
        var henesys = table.FindSearch(Henesys).MappedId;
        var tria = table.FindTile(Tria);
        var other = table.FindTile(henesys);
        Assert.That(other.FieldId, Is.Not.EqualTo(tria.FieldId));
        c.HasPlayer = () => true;
        c.SelfCharacterId = () => 1;
        c.CurrentChannel = () => 3;
        c.Party = PartyBookOf((Member(1, "Selfy", (int)Tria, 3), false), (Member(2, "Alpha", (int)Tria, 3), false), (Member(3, "Bravo", (int)henesys, 5), false));
        c.OnIconPacket();
        var a = c.TileObject(tria);
        var b = c.TileObject(other);
        var tools = Common();
        Assert.That(StringsOf(a, "party"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_party"), "Alpha") }), "the own character is skipped");
        Assert.That(StringsOf(a, "partyChannel"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_channel_enabled"), 3) }));
        Assert.That(StringsOf(b, "party"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_party"), "Bravo") }));
        Assert.That(StringsOf(b, "partyChannel"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_channel_disabled"), 5) }));
        Assert.That(StringsOf(a, "party")[0], Does.Contain("Alpha"));
        Assert.That(StringsOf(b, "partyChannel")[0], Does.Contain("5"));
    }

    [Test]
    [GameData]
    public void OfflineDungeonAndPlayerlessPartyMembersGetNoIcon()
    {
        // AddPartyMemberIcons skips offline members and channel 0 (a dungeon); without a local player it adds nothing
        var (_, c, _) = Load();
        var tria = table.FindTile(Tria);
        c.HasPlayer = () => true;
        c.SelfCharacterId = () => 1;
        c.Party = PartyBookOf((Member(1, "Selfy", (int)Tria, 1), false), (Member(2, "Gone", (int)Tria, 1), true),
                              (Member(3, "Delver", (int)Tria, 0), false), (Member(4, "Here", (int)Tria, 1), false));
        c.OnIconPacket();
        Assert.That(StringsOf(c.TileObject(tria), "party").Length, Is.EqualTo(1));
        Assert.That(StringsOf(c.TileObject(tria), "party")[0], Does.Contain("Here"));
        c.HasPlayer = () => false;
        c.OnIconPacket();
        Assert.That(StringsOf(c.TileObject(tria), "party"), Is.Empty);
        Assert.That(StringsOf(c.TileObject(tria), "partyChannel"), Is.Empty);
    }

    /// <summary>Streamer mode: the tiles carry labels for the player, the party members and the friends, and no channel of theirs; a
    /// toggle with the map open gives the same entries under the other names.</summary>
    [Test]
    [GameData]
    public void StreamerModeHidesTheNamesAndChannelsOnTheTiles()
    {
        bool on = true;
        var model = NewModel();
        model.StreamerMode = () => on;
        var (_, c, rt) = Load(model);
        var tria = table.FindTile(Tria);
        var book = new BuddyBook();
        book.Add(new BuddyInfo { Id = 1, CharacterId = 51, Name = "Bravo", MapId = (int)Tria, Channel = 5, Online = true });
        c.HasPlayer = () => true;
        c.SelfCharacterId = () => 1;
        c.CurrentChannel = () => 3;
        c.Party = PartyBookOf((Member(1, "Tester", (int)Tria, 3), false), (Member(2, "Alpha", (int)Tria, 3), false));
        c.Buddies = book;
        c.OnIconPacket();
        var tools = Common();
        string[] All()
        {
            var o = c.TileObject(tria);
            return new[] { "party", "partyChannel", "buddy", "buddyChannel" }.SelectMany(k => StringsOf(o, k)).Append((string)o["mypc"]).ToArray();
        }
        var hidden = All();
        string noChannel = Fill(tools("s_worldmap_tooltip_channel_disabled"), "?");
        Assert.That(hidden, Has.Length.EqualTo(5));
        Assert.That(hidden.Where(t => t.Contains("Alpha") || t.Contains("Bravo") || t.Contains("Tester")), Is.Empty);
        Assert.That((hidden[1], hidden[3]), Is.EqualTo((noChannel, noChannel)));
        Assert.That(hidden[4], Is.EqualTo(Fill(tools("s_worldmap_tooltip_myname"), Ms2.Formats.Options.StreamerMode.NeutralSelfLabel)));
        on = false;
        c.OnStreamerModeChanged();
        Assert.That(All(), Is.EqualTo(new[]
        {
            Fill(tools("s_worldmap_tooltip_party"), "Alpha"), Fill(tools("s_worldmap_tooltip_channel_enabled"), 3),
            Fill(tools("s_worldmap_tooltip_friend"), "Bravo"), Fill(tools("s_worldmap_tooltip_channel_disabled"), 5),
            Fill(tools("s_worldmap_tooltip_myname"), "Tester"),
        }));
        on = true;
        c.OnStreamerModeChanged();
        Assert.That(All(), Is.EqualTo(hidden));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnlineFriendsOutsideTheDungeonAndPartyShowOnTheirTilesWithTheirChannel()
    {
        // AddBuddyIcons (uiworldmapdialog.cpp:1273): an online entry that is no party member and is not in a dungeon (channel 0) adds
        // (s_worldmap_tooltip_friend name, the channel line) to its map m_9c; createMap carries buddy and buddyChannel (FUN_141b5ec30)
        var (_, c, _) = Load();
        var henesys = table.FindSearch(Henesys).MappedId;
        var tria = table.FindTile(Tria);
        var other = table.FindTile(henesys);
        BuddyInfo Friend(long id, string name, int map, int channel, bool online) =>
            new() { Id = id, CharacterId = id + 50, Name = name, MapId = map, Channel = channel, Online = online };
        var book = new BuddyBook();
        book.Add(Friend(1, "Alpha", (int)Tria, 3, true));
        book.Add(Friend(2, "Bravo", (int)henesys, 5, true));
        book.Add(Friend(3, "Gone", (int)Tria, 3, false));
        book.Add(Friend(4, "Delver", (int)Tria, 0, true));
        book.Add(Friend(5, "Partied", (int)Tria, 3, true));
        c.HasPlayer = () => true;
        c.SelfCharacterId = () => 1;
        c.CurrentChannel = () => 3;
        c.Party = PartyBookOf((Member(1, "Selfy", (int)Tria, 3), false), (Member(55, "Partied", (int)Tria, 3), false));
        c.Buddies = book;
        c.OnIconPacket();
        var tools = Common();
        var a = c.TileObject(tria);
        var b = c.TileObject(other);
        Assert.That(StringsOf(a, "buddy"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_friend"), "Alpha") }), "offline, dungeon and party entries are skipped");
        Assert.That(StringsOf(a, "buddyChannel"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_channel_enabled"), 3) }));
        Assert.That(StringsOf(b, "buddy"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_friend"), "Bravo") }));
        Assert.That(StringsOf(b, "buddyChannel"), Is.EqualTo(new[] { Fill(tools("s_worldmap_tooltip_channel_disabled"), 5) }));
        c.HasPlayer = () => false;
        c.OnIconPacket();
        Assert.That(StringsOf(c.TileObject(tria), "buddy"), Is.Empty, "without a local player nothing is added");
    }

    static Func<string, string> Common() { var t = NewModel().Tables; return k => t.Common(k) ?? ""; }
    static string Fill(string text, object arg) => text.Replace("{0}", Convert.ToString(arg, System.Globalization.CultureInfo.InvariantCulture));

    static List<string> Texts(Dictionary<string, object> o, string key) =>
        ((IEnumerable<object>)o[key]).Cast<Dictionary<string, object>>().Select(d => (string)d["text"]).ToList();

    [Test]
    [GameData]
    public void TriasPanelListsItsDungeonAndMonsters()
    {
        var (_, c, _) = Load();
        var o = c.FieldDetails(Tria);
        foreach (var k in new[] { "dungeon", "bossMonster", "eliteMonster", "monster", "npc", "indoor" })
            TestContext.WriteLine(k + ": " + string.Join(" | ", Texts(o, k)));
        Assert.That(Texts(o, "dungeon"), Has.Count.EqualTo(1), "the Palace Undercroft room behind Tria's dungeon portal");
        Assert.That(Texts(o, "bossMonster"), Has.Count.EqualTo(1));
        Assert.That(Texts(o, "eliteMonster"), Has.Count.EqualTo(1));
        Assert.That(Texts(o, "monster"), Has.Count.EqualTo(8));
        Assert.That(Texts(o, "indoor"), Is.Not.Empty);
    }

    /// <summary>The field bosses the server schedules (the time-event rows; the two proof bosses are 23000013 Doondun and
    /// 23000094 Armored Checky).</summary>
    static readonly int[] ScheduledFieldBosses =
    {
        23000001, 23000009, 23000012, 23000013, 23000017, 23000018, 23000019, 23000020, 23000024, 23000026, 23000029,
        23000034, 23000035, 23000045, 23000047, 23000054, 23000057, 23000094, 23000099,
    };

    [Test]
    [GameData]
    public void EveryFieldBossShowsItsGuaranteedSpawnTime()
    {
        // LegionBattle's rows (CFieldMetaTable::SetSpawnNpcGuarantee) put a class 4 boss's next spawn after its name in the
        // map search (worldmapmanager.cpp:1096-1105), the field details (:1336-1359, the clock today, else the month/day)
        // and the dictionary's monster maps (uigamedictionarydialog.cpp:528-537); a boss with no row has none
        var (_, c, _) = Load();
        var tables = NewModel().Tables;
        var common = Common();
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(0, 0);
            long now = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            long today = now + 65 * 60, tomorrow = now + 86400;
            c.ServerUnixTime = () => now;
            var bosses = meta.NpcFields.Keys.Where(n => npcs.Find(n) is { Friendly: 0, Class: 4 } && tables.NpcName(n).Length > 0)
                                       .OrderBy(n => n).ToList();
            Assert.That(bosses, Is.SupersetOf(ScheduledFieldBosses), "every scheduled field boss has npc data and a field");
            string Suffix(string time) => " " + ClientFormat.Format(common("s_spawnnpc_guarantee"), time);
            Assert.That(Suffix("11:05"), Does.Contain("11:05"));
            var g = new SpawnNpcGuarantees();
            int key = 1000;
            foreach (int n in bosses) g.Set(key++, n, today);
            var tomorrows = new SpawnNpcGuarantees();       // a field may show a same-named boss's row: every boss has one
            foreach (int n in bosses) tomorrows.Set(n, n, tomorrow);
            var dict = new GameDictionaryController { Npcs = npcs, Meta = meta };
            int searched = 0, detailed = 0;
            foreach (int n in bosses)
            {
                string name = tables.NpcName(n);
                bool Of(string t) => t == name || t.StartsWith(name + " ");   // a name can be the end of another boss's
                c.SpawnGuarantee = _ => null;
                var before = Texts(c.NameSearch(name), "bossMonster");
                var plainIds = ((IEnumerable<object>)c.NameSearch(name)["bossMonster"]).Cast<Dictionary<string, object>>().ToList();
                c.SpawnGuarantee = g.Find;
                var after = Texts(c.NameSearch(name), "bossMonster");
                Assert.That(after.Select(t => t.Replace(Suffix("11:05"), "")), Is.EqualTo(before), $"{n}: only the time is added");
                bool shown = before.Any(Of);
                if (ScheduledFieldBosses.Contains(n)) Assert.That(shown, Is.True, $"{n} {name} is found by the map search");
                if (shown)
                {
                    searched++;
                    Assert.That(after.Any(t => Of(t) && t.EndsWith(Suffix("11:05"))), Is.True, $"{n} {name}: the search shows the clock: {string.Join(" | ", after)}");
                    // its field's details: the clock today, the month/day on another day
                    uint field = (uint)plainIds.First(d => Of((string)d["text"]))["id"];
                    var details = c.FieldDetails(field);
                    if (details != null && Texts(details, "bossMonster").Any(Of))
                    {
                        detailed++;
                        Assert.That(Texts(details, "bossMonster").Any(t => Of(t) && t.EndsWith(Suffix("11:05"))), Is.True, $"{n} field {field}");
                        g.Set(key++, n, 0);   // a later key: the first row still wins
                        c.SpawnGuarantee = tomorrows.Find;
                        string day = ClientFormat.Format(common("s_common_month_day"), 12, 4);
                        Assert.That(Texts(c.FieldDetails(field), "bossMonster").Any(t => Of(t) && t.EndsWith(Suffix(day))), Is.True, $"{n}: tomorrow is a day");
                        c.SpawnGuarantee = _ => null;
                        Assert.That(Texts(c.FieldDetails(field), "bossMonster").Any(t => t.Contains("11:05") || t.Contains(Suffix(day))), Is.False, $"{n}: no row, no time");
                    }
                    else Assert.That(ScheduledFieldBosses.Contains(n), Is.False, $"{n} {name} is in its field's details");
                }
                // the dictionary's monster maps
                var e = new GameDictionaryController.Entry(name, n, 2, 4, 0, 0);
                dict.SpawnGuarantee = _ => null;
                string plain = dict.MonsterMaps(e, 4, tables);
                dict.SpawnGuarantee = g.Find;
                Assert.That(dict.MonsterMaps(e, 4, tables), Is.EqualTo(plain + Suffix("11:05")), $"{n}: the dictionary shows the clock");
                Assert.That(dict.MonsterMaps(e, 3, tables), Is.EqualTo(plain), "only class 4 shows a time");
            }
            TestContext.WriteLine($"class 4 bosses {bosses.Count}, in the map search {searched}, in their field's details {detailed}");
            Assert.That(detailed, Is.GreaterThanOrEqualTo(ScheduledFieldBosses.Length));
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    [Test]
    [GameData]
    public void HenesysSearchFindsItsNotablePerson()
    {
        var (_, c, _) = Load();
        var o = c.NameSearch(Henesys);
        Assert.That(Texts(o, "map"), Has.Count.EqualTo(2));
        Assert.That(Texts(o, "indoor"), Has.Count.EqualTo(3));
        Assert.That(Texts(o, "npc"), Has.Count.EqualTo(1), "the doctor in Henesys Hospital");
        Assert.That(o.ContainsKey("title"), Is.False);
        Assert.That(c.NameSearch("zzzz-none").ContainsKey("title"), Is.True, "s_err_worldmap_search_none");
    }

    [Test]
    public void FieldMissionRoundsKeepTheirOrderAndRewards()
    {
        var t = FieldMissionTable.Parse(System.Xml.Linq.XDocument.Parse(@"<ms2>
            <round mission=""10"" type=""statPoint"" value=""3"" subJobLevel=""1"" />
            <round mission=""5"" type=""item"" value=""20000028,1,10"" />
            <round mission=""15"" type=""SkillPoint"" value=""1"" /></ms2>"));
        Assert.That(t.GetNextRound(0), Is.EqualTo(5), "round 0 gives the first round");
        Assert.That(t.GetNextRound(5), Is.EqualTo(10));
        Assert.That(t.GetNextRound(15), Is.Zero);
        Assert.That(t.GetPrevRound(5), Is.Zero);
        Assert.That(t.GetPrevRound(15), Is.EqualTo(10));
        Assert.That(t.GetMaxRound(), Is.EqualTo(15));
        var item = t.GetReward(5);
        Assert.That((item.Type, item.ItemId, item.ItemRank, item.ItemCount), Is.EqualTo((1, 20000028, 1, 10)));
        Assert.That((t.GetReward(10).Type, t.GetReward(10).Value, t.GetReward(10).SubJobLevel), Is.EqualTo((2, 3, 2)));
        Assert.That((t.GetReward(15).Type, t.GetReward(15).SubJobLevel), Is.EqualTo((3, 1)));
        Assert.That(t.GetReward(7), Is.Null);
    }

    [Test]
    [GameData]
    public void ExplorationPanelShowsTheFirstRoundUnclaimed()
    {
        var (_, c, _) = Load();
        var missions = new FieldMissions("KR", _ => true);
        missions.AddQuests(System.Xml.Linq.XDocument.Parse(@"<ms2><environment>
            <quest><basic questID=""9001"" questType=""4"" /><progressMap progressMap=""2000001"" /><condition type=""run"" value=""1"" /></quest>
            <quest><basic questID=""9002"" questType=""4"" /><progressMap progressMap=""2000001"" /><condition type=""run"" value=""1"" /></quest>
            </environment></ms2>"));
        missions.BuildIndex();
        c.Missions = missions;
        c.MissionRewards = FieldMissionTable.Load(packs);
        Assert.That(c.MissionRewards.GetNextRound(0), Is.GreaterThan(0), "table/kr/fieldmission.xml has rounds");
        var o = c.FieldMissionData();
        foreach (var (k, v) in o) TestContext.WriteLine($"{k}: {v}");
        int first = c.MissionRewards.GetNextRound(0);
        Assert.That(o["rewardCount"], Is.EqualTo(first));
        Assert.That(o["rate"], Is.EqualTo("0%"));
        Assert.That(o["count"], Is.EqualTo("0/2"));
        Assert.That(o["enable"], Is.EqualTo(0), "nothing done: the claim is off");
        Assert.That(o["prev"], Is.EqualTo(false));
        Assert.That(o["desc"], Does.Contain(first.ToString()));
        if (c.MissionRewards.GetReward(first).Type == 1)
            Assert.That(o["binding"], Is.EqualTo(c.TypeName), "the reward item is bound as the dialog's slot");
        c.CompletedMissions = first;
        Assert.That(c.FieldMissionData()["enable"], Is.EqualTo(1), "the round is reached");
    }

    [Test]
    [GameData]
    public void ExplorationPanelRedrawsOnTheExplorationRewardPacket()
    {
        // OnQuest mode 0x1a (questmanager_2.cpp:1108-1111): m_group, then the open dialog's UpdateFieldMission with
        // CountCompletedQuests80: the panel's share and count follow at once
        var (h, c, rt) = Load();
        var missions = new FieldMissions("KR", _ => true);
        missions.AddQuests(System.Xml.Linq.XDocument.Parse(@"<ms2><environment>
            <quest><basic questID=""9001"" questType=""4"" /><progressMap progressMap=""2000001"" /><condition type=""run"" value=""1"" /></quest>
            <quest><basic questID=""9002"" questType=""4"" /><progressMap progressMap=""2000001"" /><condition type=""run"" value=""1"" /></quest>
            </environment></ms2>"));
        missions.BuildIndex();
        c.Missions = missions;
        c.MissionRewards = FieldMissionTable.Load(packs);
        var panel = (AsContainer)h.Child("m_fieldMission");
        List<string> Texts()
        {
            var l = new List<string>();
            void Walk(AsDisplayObject d)
            {
                if (d is AsTextField t && !string.IsNullOrEmpty(t.Text)) l.Add(t.Text);
                if (d is AsContainer k) foreach (var x in k.Children) Walk(x);
            }
            Walk(panel);
            return l;
        }
        c.OnExplorationReward(0, 1);
        Assert.That(Texts(), Has.Member("1/2").And.Member("50%"), string.Join(" | ", Texts()));
        int first = c.MissionRewards.GetNextRound(0);
        c.OnExplorationReward(first, 2);
        Assert.That(Texts(), Has.Member("2/2").And.Member("100%"), string.Join(" | ", Texts()));
        Assert.That(c.MissionGroup, Is.EqualTo(first));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TriasPanelNamesItsFishingSpot()
    {
        var (_, c, _) = Load();
        var spot = (string)c.FieldDetails(Tria)["fishingSpot"];
        TestContext.WriteLine(spot);
        Assert.That(spot, Is.Not.Empty, "CFishingManager::GetSpotDescription of Tria's spot");
    }

    [Test]
    [GameData]
    public void TheFishingTabMarksTheFieldsWhoseSpotSuitsTheFishingMastery()
    {
        // UIWorldMapDialog::FUN_141b60170 (@0x141b60170, uiworldmapdialog.cpp:2242): mode 4 sets recommendMap when the field's
        // fishing spot (Tria's: minMastery 0, maxMastery 79 in both tables) holds the player's GetMastery(1), ends included
        var model = NewModel();
        var (h, c, rt) = Load(model);
        var tile = table.FindTile(Tria);
        Assert.That(c.OnCallback("onRadioBtn", new object[] { 4 }), Is.True);
        Assert.That(c.Mode, Is.EqualTo(4));
        foreach (var (mastery, expected) in new[] { (0u, true), (79u, true), (80u, false), (640u, false) })
        {
            model.Player.FishingMastery = mastery;
            Assert.That(c.AdditionalObject(tile).ContainsKey("recommendMap"), Is.EqualTo(expected), $"mastery {mastery}");
        }
        c.OnCallback("onRadioBtn", new object[] { 0 });
        model.Player.FishingMastery = 0;
        Assert.That(c.AdditionalObject(tile).ContainsKey("recommendMap"), Is.False, "only the fishing tab marks the spots");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnlyAKindShadowGateNpcWithAJobConditionRowMovesToAField()
    {
        // CJobConditionTable (jobConditionTable.xml) names the field an npc of kind 0x55 moves to; BuildWorldTiles
        // (worldmapmanager.cpp:451-473), BuildNameSearch (:1060) and BuildFieldDetails (:1314) read it only for kind 0x55
        var names = GameTables.Shared(Packs(), "en");
        var withMove = npcs.Rows.Where(r => names.JobConditions.GetData(r.Id) is { MoveFieldId: not 0 }).ToList();
        Assert.That(names.JobConditions.Count, Is.GreaterThan(0), "the table loads");
        Assert.That(withMove, Is.Not.Empty, "job condition rows name a move field");
        var any = withMove[0];
        uint move = names.JobConditions.GetData(any.Id).MoveFieldId;
        Assert.That(WorldMapController.ShadowGateMove(0x55, names.JobConditions, any.Id), Is.EqualTo(move), "kind 0x55 moves to the row's field");
        Assert.That(WorldMapController.ShadowGateMove(0x52, names.JobConditions, any.Id), Is.EqualTo(0u), "any other kind has no gate");
        Assert.That(WorldMapController.ShadowGateMove(0x55, names.JobConditions, int.MaxValue), Is.EqualTo(0u), "a kind 0x55 npc without a row has none");
        // a row's later duplicate replaces, a missing attribute keeps the default (m_map.SetAt, ctor 0 / 0 / 200)
        var doc = System.Xml.Linq.XDocument.Parse("<ms2><condition npcID='7' moveFieldID='5'/><condition npcID='7' moveFieldID='9' movePortalID='2' jobCode='10'/><condition npcID='0' moveFieldID='1'/></ms2>");
        var t = new JobConditionTable(doc, _ => true);
        Assert.That(t.Count, Is.EqualTo(1), "an npcID 0 row is dropped");
        Assert.That(t.GetData(7), Is.EqualTo(new JobConditionTable.NpcJobData(9, 2, 10)));
        Assert.That(new JobConditionTable(System.Xml.Linq.XDocument.Parse("<ms2><condition npcID='7'/></ms2>"), _ => true).GetData(7),
            Is.EqualTo(new JobConditionTable.NpcJobData(0, 0, 200)));
        // LoadFile wants the <ms2> root (jobconditiontable.cpp:67): any other root loads no row
        Assert.That(new JobConditionTable(System.Xml.Linq.XDocument.Parse("<x><condition npcID='7' moveFieldID='5'/></x>"), _ => true).Count, Is.EqualTo(0));
        // with no npc of kind 0x55 in the data, no tile carries a gate line
        var (_, c, rt) = Load();
        if (!npcs.Rows.Any(r => r.Kind == 0x55))
            foreach (var tile in table.Worlds.Values.SelectMany(l => l).DistinctBy(t2 => t2.FieldId).Take(40))
                Assert.That(c.TileObject(tile)["shadowgate"], Is.EqualTo(""));
        Assert.That(rt.Errors, Is.Empty);
    }

    // ---- the tooltip movie over the map (GFxManager::FindMovie(5), run once for the tests) -----------------------------

    static (TooltipController, UiHost) TipLayer()
    {
        Packs();
        var tc = new TooltipController();
        var (rt, p) = src.Open(tc.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var th = new UiHost(p, tc, NewModel());
        Assert.That(th.Load(), Is.True, "tooltip movie: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        UiHost.Tooltips = tc;
        return (tc, th);
    }

    /// <summary>
    /// The dialog closed while one of its tooltips shows: the movie leaves the stage (UISwfEntity::Unload, uiswfentity.cpp:241,
    /// unloads the Loader that holds it) and the removedFromStage that runs down the tree makes every element registered
    /// with the movie's TooltipManager destroy its tooltip (TooltipManager.appendMouseEvent's REMOVED_FROM_STAGE listener
    /// and UIComponent.handleRemoveFromStage → unregisterMouseEvent → destroyTooltipByOwner), so the run's tooltip movie
    /// holds none of the map's tooltips once the dialog is closed (as the game's OnEndClose: Host.Unload + QueueFree).
    /// </summary>
    [Test]
    [GameData]
    public void ClosingTheMapDestroysItsTooltips()
    {
        var (tc, th) = TipLayer();
        try
        {
            var (h, c, rt) = Load();
            Assert.That(rt.Errors, Is.Empty);
            // hover a tile as the HUD's shot does (HudScene.Hover): its hitarea, the first hit point of its art +4
            AsDisplayObject Breadth(string name)
            {
                var queue = new Queue<AsDisplayObject>();
                foreach (var k in (h.Player.Stage as AsContainer).Children) queue.Enqueue(k);
                while (queue.Count > 0)
                {
                    var d = queue.Dequeue();
                    if (d.InstanceName == name) return d;
                    if (d is AsContainer cc) foreach (var k in cc.Children) queue.Enqueue(k);
                }
                return null;
            }
            var hit = Breadth("m_hitarea");
            Assert.That(hit, Is.Not.Null, "a tile's m_hitarea to hover");
            var b = hit.GetBounds(null);
            (double, double)? pt = null;
            for (double y = b.Y; y < b.Y + b.H && pt == null; y += 2)
                for (double x = b.X; x < b.X + b.W && pt == null; x += 2)
                    for (var t = (AsDisplayObject)h.Player.MouseTarget(x, y); t != null; t = t.Parent)
                        if (t == hit) { pt = (x + 4, y + 4); break; }
            Assert.That(pt, Is.Not.Null, "a point on the hitarea's art");
            h.Player.MouseMove(pt.Value.Item1, pt.Value.Item2);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); th.Player.Tick(); }
            Assert.That(tc.Open, Is.Not.Empty, "the hovered tile's tooltip is shown");
            // the HUD's OnEndClose wiring (HudScene.OpenWorldMap): the dialog unloaded once the close tween ended
            c.Unloaded += () => h.Unload();
            c.Close();
            for (int i = 0; i < 60 && !c.IsClosed; i++) { h.Player.Tick(); th.Player.Tick(); }
            Assert.That(c.IsClosed, Is.True, "the close tween ended");
            Assert.That(tc.Open, Is.Empty, "the movie leaving the stage destroyed its tooltips");
        }
        finally { UiHost.Tooltips = null; }
    }

    /// <summary>
    /// GitHub issue #164: the air taxi icon's tooltip stayed after the mouse left. The icon's rollOver plays its "over" frame,
    /// which swaps the face under the mouse; the leave then rolled out only the detached face's own (empty) parent chain, so
    /// the icon never got its rollOut and its tooltip stayed. The player's rollover stack (Scaleform's, sfr_as3_17.cpp:
    /// 7072-7109) names the icon for the rollOut. Every taxi icon on the map: hovered, its tooltip shows; the mouse moved off
    /// the map or under a covering movie (covered: true -> Hover(null)), no tooltip is left. With and without a mouse retest
    /// between (the view retests a still mouse).
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [GameData]
    public void TaxiIconTooltipClosesWhenTheMouseLeaves(bool retest, bool covered)
    {
        var (tc, th) = TipLayer();
        try
        {
            var (h, c, rt) = Load();
            var p = h.Player;
            void Tick() { for (int i = 0; i < 3; i++) { p.Tick(); th.Player.Tick(); } }
            var tiles = new List<AsContainer>();
            var queue = new Queue<AsDisplayObject>();
            foreach (var k in (p.Stage as AsContainer).Children) queue.Enqueue(k);
            while (queue.Count > 0)
            {
                var d = queue.Dequeue();
                if (d.InstanceName == "m_hitarea" && d.Parent is AsContainer tile) tiles.Add(tile);
                if (d is AsContainer cc) foreach (var k in cc.Children) queue.Enqueue(k);
            }
            (double, double)? HitOf(AsDisplayObject o)
            {
                var b = o.GetBounds(null);
                for (double y = b.Y; y < b.Y + b.H; y += 2)
                    for (double x = b.X; x < b.X + b.W; x += 2)
                        for (var t = (AsDisplayObject)p.MouseTarget(x, y); t != null; t = t.Parent)
                            if (t == o) return (x + 1, y + 1);
                return null;
            }
            AsDisplayObject Child(AsContainer tile, string name)
            {
                foreach (var k in tile.Children) if (k.InstanceName == name) return k;
                return null;
            }
            int shown = 0;
            var stuck = new List<string>();
            foreach (var tile in tiles)
            {
                var hit = Child(tile, "m_hitarea");
                var icon = Child(tile, "m_cashtaxiIcon");
                if (icon == null || HitOf(hit) is not { } hp) continue;
                p.MouseMove(hp.Item1 + 1, hp.Item2 + 1); Tick();   // the tile first, as a mouse coming in does
                if (!icon.visible || HitOf(icon) is not { } ip) continue;
                p.MouseMove(ip.Item1, ip.Item2); Tick();
                if (retest) { p.MouseRetest(false); Tick(); }
                if (tc.Open.Count == 0) continue;
                shown++;
                p.MouseMove(1, 1, covered: covered); Tick();
                if (tc.Open.Count > 0) stuck.Add(tile.InstanceName + ": " + string.Join(",", tc.Open));
            }
            Assert.That(shown, Is.GreaterThan(10), "taxi icon tooltips shown");
            Assert.That(stuck, Is.Empty, $"{stuck.Count} of {shown} taxi icon tooltips stayed after the mouse left");
            Assert.That(rt.Errors, Is.Empty);
        }
        finally { UiHost.Tooltips = null; }
    }

    static string TaxiState(Dictionary<string, object> o) =>
        o.TryGetValue("taxi", out var a) && a is string sa && sa.Length > 0 ? sa : o.TryGetValue("goodtaxi", out var b) ? b as string : null;

    // FUN_141b5ee80 (uiworldmapdialog.cpp:2096-2101): a found station is "enabled", or with m_194 set (SetTaxiMode, :1502)
    // "default" on the current field and "active" elsewhere; the close (vfunc_67, :308) resets m_194.
    [Test]
    [GameData]
    public void TaxiModeShowsTheFoundStationsAsDefaultHereAndActiveElsewhere()
    {
        Packs();
        var other = meta.TaxiStations.Where(kv => !kv.Value && kv.Key != (int)Tria && table.FindTile((uint)kv.Key) != null)
                        .Select(kv => (uint)kv.Key).FirstOrDefault();
        if (other == 0 || !meta.TaxiStations.TryGetValue((int)Tria, out bool home) || home) Assert.Ignore("no two plain taxi stations with tiles");
        var (h, c, rt) = Load();
        c.FoundTaxis = new[] { Tria, other };
        var here = table.FindTile(Tria);
        var there = table.FindTile(other);
        var o = new Dictionary<string, object>();
        c.TaxiMembers(here, o);
        Assert.That(TaxiState(o), Is.EqualTo("enabled"));
        c.SetTaxiMode(1);
        Assert.That(c.TaxiMode, Is.EqualTo(1));
        o.Clear(); c.TaxiMembers(here, o);
        Assert.That(TaxiState(o), Is.EqualTo("default"));
        o.Clear(); c.TaxiMembers(there, o);
        Assert.That(TaxiState(o), Is.EqualTo("active"));
        c.Close();
        Assert.That(c.TaxiMode, Is.Zero, "closing the map resets the taxi mode");
    }

    // ---- the taxi: OnTaxi (uiworldmapdialog.cpp:516), OnMessage (:755), TakeTaxi (@0x141b5a550), the fare line (:2108) ----

    sealed class TaxiRig
    {
        public WorldMapController C;
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<int> Started = new(), Notices = new();
        public readonly List<Ms2.Net.Wire.IOutPacket> Sent = new();
        public uint Near, Far, Island;      // Near: two portals from Tria; Far: no route
        public long Mesos = 100000;
    }

    static TaxiRig Rig(out Runtime rt)
    {
        var (h, c, r) = Load();
        rt = r;
        var ids = table.Fields.Values.Where(f => f.MapType != 3 && f.Id != (int)Tria).Select(f => (uint)f.Id).OrderBy(x => x).Take(3).ToArray();
        var m = new FieldMeta();
        m.PortalTargets[(int)Tria] = new List<int> { (int)ids[0] };
        m.PortalTargets[(int)ids[0]] = new List<int> { (int)Tria, (int)ids[1] };
        c.Meta = m;
        c.PlayerLevel = 24;
        var rig = new TaxiRig { C = c, Near = ids[1], Far = ids[2] };
        c.ShowBox = rig.Boxes.Add;
        c.HasPlayer = () => true;
        c.CanEnterState = _ => true;
        c.StationNear = () => true;
        c.Mesos = () => rig.Mesos;
        c.StartTaxiCall = rig.Started.Add;
        c.RideeData = () => (true, 0, false);
        c.SendPacket = rig.Sent.Add;
        c.SystemNotice = rig.Notices.Add;
        MessageBoxData.CommonByKey = new Ms2.Formats.World.GameStrings(packs, "en").Common();
        c.SetTaxiMode(1);
        return rig;
    }

    static object[] TaxiArgs(uint field) => new object[] { "name", field };

    // ---- the event field portal: OnPortal (uiworldmapdialog.cpp:604), MoveByPortal (:1510), vfunc_79's MoveEventField (:413) ----

    static WorldMapTable.Field PortalField(WorldMapController c, bool sameGroup)
    {
        int tria = table.FindField(Tria).Continent;
        return table.Fields.Values.Where(f => f.Id != (int)Tria && f.MapType != 3 && c.AreSameGroup(tria, f.Continent) == sameGroup)
                    .OrderBy(f => f.Id).First();
    }

    [Test]
    [GameData]
    public void OnPortalRefusesTheCurrentFieldAndAnotherContinent()
    {
        var r = Rig(out _);
        r.C.OnCallback("OnPortal", new object[] { Tria });
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, MessageBoxData.Common(0xa3)) }), "s_err_timeevent_samefield");
        r.Boxes.Clear();
        r.C.OnCallback("OnPortal", new object[] { (uint)PortalField(r.C, false).Id });
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, MessageBoxData.Common(0xa4)) }), "s_err_timeevent_same_continent");
        Assert.That(MessageBoxData.Common(0xa3), Is.Not.Empty);
        Assert.That(MessageBoxData.Common(0xa4), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void OnPortalAsksAndYesClosesTheMapAndSendsTheField()
    {
        var r = Rig(out _);
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        r.C.SendMoveEventField = sent.Add;
        int field = PortalField(r.C, true).Id;
        Assert.That(r.C.OnCallback("OnPortal", new object[] { (uint)field }), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That((r.Boxes[0].Type, r.Boxes[0].Extra, r.Boxes[0].Msg), Is.EqualTo((1, "onPortal", MessageBoxData.Common(0xa8))), "s_worldmap_timeevent_move");
        Assert.That(sent, Is.Empty, "nothing goes out before the answer");
        Assert.That(r.C.OnMessageBox(null, 0, "onPortal"), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new RequestMoveEventField(field) }));
        Assert.That(r.Sent, Is.Empty, "not through the ride-off send");
        Assert.That(r.C.IsClosed || r.C.CloseAsked, Is.True, "MoveByPortal closed the map");
    }

    [Test]
    [GameData]
    public void MoveByPortalRefusesInBattleAndWithoutAPlayer()
    {
        var r = Rig(out _);
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        r.C.SendMoveEventField = sent.Add;
        int field = PortalField(r.C, true).Id;
        r.C.OnCallback("OnPortal", new object[] { (uint)field });
        r.Boxes.Clear();
        r.C.PlayerInBattle = () => true;
        r.C.OnMessageBox(null, 0, "onPortal");
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { MessageBoxData.Common(0xa2) }), "s_err_timeevent_battle");
        r.Boxes.Clear();
        r.C.PlayerDead = () => true;
        r.C.OnMessageBox(null, 0, "onPortal");
        Assert.That(r.Boxes, Is.Empty, "a dead player: nothing");
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void MoveEventFieldShowsTheRefusalOfModes0And1()
    {
        var r = Rig(out _);
        Assert.That(r.C.OnMoveEventField(0), Is.True);
        Assert.That(r.C.OnMoveEventField(1), Is.True);
        Assert.That(r.C.OnMoveEventField(2), Is.False);
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, MessageBoxData.Common(0xa1)), (0, MessageBoxData.Common(0xa4)) }),
                    "s_err_timeevent_move_field, s_err_timeevent_same_continent");
        Assert.That(MessageBoxData.Common(0xa1), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void OnTaxiAsksTheFareAndYesStartsTheCall()
    {
        var r = Rig(out _);
        Assert.That(r.C.OnCallback("OnTaxi", TaxiArgs(r.Near)), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(1), "a yes / no box");
        Assert.That(r.Boxes[0].Extra, Is.EqualTo("onTaxi"));
        Assert.That(r.Boxes[0].Msg, Does.Contain(TaxiManager.CalcTaxiCharge(2, 24).ToString()), "two portal hops at level 24");
        Assert.That(r.Started, Is.Empty, "nothing starts before the answer");
        Assert.That(r.C.OnMessageBox(null, 0, "onTaxi"), Is.True);
        Assert.That(r.Started, Is.EqualTo(new[] { (int)r.Near }));
        Assert.That(r.C.TaxiMode, Is.Zero, "TakeTaxi closed the dialog");
    }

    [Test]
    [GameData]
    public void OnTaxiNoticesTheSameFieldTheNoRouteAndAPlayerThatCannotCall()
    {
        var r = Rig(out _);
        r.C.OnCallback("OnTaxi", TaxiArgs(Tria));
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, MessageBoxData.Common(0x8a)) }));
        r.Boxes.Clear();
        r.C.OnCallback("OnTaxi", TaxiArgs(r.Far));
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, r.C.Model.Tables.Common("s_err_taxi_continent") ?? "") }));
        r.Boxes.Clear();
        r.C.CanEnterState = _ => false;
        r.C.OnCallback("OnTaxi", TaxiArgs(r.Near));
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, MessageBoxData.Common(0x93)) }));
        r.C.HasPlayer = () => false;
        r.Boxes.Clear();
        r.C.OnCallback("OnTaxi", TaxiArgs(r.Near));
        Assert.That(r.Boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void TakeTaxiRefusesInTheClientsOrderAndNeverStartsTheCall()
    {
        var r = Rig(out _);
        var c = r.C;
        c.OnCallback("OnTaxi", TaxiArgs(r.Near));
        r.Boxes.Clear();
        void Answer(int notice)
        {
            Assert.That(c.OnMessageBox(null, 0, "onTaxi"), Is.True);
            Assert.That(r.Started, Is.Empty);
            Assert.That(r.Sent, Is.Empty);
            Assert.That(c.TaxiMode, Is.EqualTo(1), "a refusal leaves the dialog open");
            if (notice < 0) Assert.That(r.Boxes, Is.Empty);
            else Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { MessageBoxData.Common(notice) }));
            r.Boxes.Clear();
        }
        c.PlayerDead = () => true; Answer(-1); c.PlayerDead = () => false;
        c.PlayerStateId = () => 0x25; Answer(-1);
        c.PlayerStateId = () => 0x2a; Answer(-1); c.PlayerStateId = () => 0;
        c.StationNear = () => false; Answer(0x89); c.StationNear = () => true;
        r.Mesos = TaxiManager.CalcTaxiCharge(2, 24) - 1; Answer(0x34);
        var t3 = table.Fields.Values.FirstOrDefault(f => f.MapType == 3 && f.Id != (int)Tria);
        if (t3 != null)
        {
            c.Meta.PortalTargets[(int)Tria] = new List<int> { t3.Id };
            c.OnCallback("OnTaxi", TaxiArgs((uint)t3.Id)); r.Boxes.Clear();
            Answer(0x51);                                          // CFieldData::FUN_140374410: m_nMapType == 3
            c.OnCallback("OnTaxi", TaxiArgs(r.Near)); r.Boxes.Clear();    // its fare is cached: 2 hops
        }
        r.Mesos = TaxiManager.CalcTaxiCharge(2, 24);
        c.OnMessageBox(null, 0, "onTaxi");
        Assert.That(r.Started, Is.EqualTo(new[] { (int)r.Near }), "exactly the fare in mesos is enough");
    }

    static string Hex(Ms2.Net.Wire.IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length)); }

    [Test]
    [GameData]
    public void ARiderSendsTheRideOffFirstAndTheCallStartsWithTheAnswer()
    {
        var r = Rig(out _);
        r.C.OnCallback("OnTaxi", TaxiArgs(r.Near));
        Assert.That(r.C.OnMessageBox(null, 1, "onTaxi"), Is.False);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Started, Is.Empty);
        r.C.PlayerRiding = () => true;
        Assert.That(r.C.OnMessageBox(null, 0, "onTaxi"), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new[] { new RideOffTaxiRequest((int)r.Near) }), "RequestRide mode 1 with RideOffActionTaxi, the field in it");
        Assert.That(Hex(r.Sent[0]), Is.EqualTo("010300" + BitConverter.GetBytes((int)r.Near).Aggregate("", (a, b) => a + b.ToString("X2"))));
        Assert.That(r.Started, Is.Empty, "no call before the dismount is answered");
        Assert.That(r.C.TaxiMode, Is.Zero, "the dialog closed before the request");
        // the server's answer: the ride off with the same action (MyPC::vfunc_121 case 3)
        Assert.That(r.C.AfterRideOff(new RideOffTaxi(0, (int)r.Near)), Is.True);
        Assert.That(r.Started, Is.EqualTo(new[] { (int)r.Near }));
    }

    /// <summary>TakeTaxi's on-foot branch (uiworldmapdialog.cpp:1407-1424) turns the player to the last station, z + 180, before
    /// the call; the rider's call after the dismount (mypc.cpp:3414-3419) does not turn. GitHub issue #62: before, nothing turned.</summary>
    [Test]
    [GameData]
    public void OnFootTheCallTurnsToTheStationFirstAndARiderDoesNot()
    {
        var r = Rig(out _);
        var order = new List<string>();
        r.C.PlayerRotation = () => new Ms2.Formats.Model.Vec3(0, 0, 12);
        r.C.StationRotations = () => new[] { new Ms2.Formats.Model.Vec3(0, 0, -45) };
        r.C.TurnForTaxiCall = rot => order.Add($"turn {rot.Z}");
        r.C.StartTaxiCall = f => order.Add($"call {f}");
        r.C.OnCallback("OnTaxi", TaxiArgs(r.Near));
        r.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(order, Is.EqualTo(new[] { "turn 135", $"call {r.Near}" }), "-45 + 180, then the call");
        order.Clear();
        var d = Rig(out _);
        d.C.PlayerRiding = () => true;
        d.C.StationRotations = r.C.StationRotations;
        d.C.TurnForTaxiCall = rot => order.Add($"turn {rot.Z}");
        d.C.StartTaxiCall = f => order.Add($"call {f}");
        d.C.OnCallback("OnTaxi", TaxiArgs(d.Near));
        d.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(d.C.AfterRideOff(new RideOffTaxi(0, (int)d.Near)), Is.True);
        Assert.That(order, Is.EqualTo(new[] { $"call {d.Near}" }), "the rider's call does not turn");
    }

    [Test]
    [GameData]
    public void OnlyATaxiRideOffWithAFieldStartsTheCall()
    {
        var r = Rig(out _);
        Assert.That(r.C.AfterRideOff(new RideOffAction(0, 0)), Is.False, "a plain ride off");
        Assert.That(r.C.AfterRideOff(new RideOffCashCall(0, 5, 1, 0)), Is.False, "another action");
        Assert.That(r.C.AfterRideOff(new RideOffTaxi(0, 0)), Is.False, "m_n28 == 0 (mypc.cpp:3417)");
        Assert.That(r.C.AfterRideOff(null), Is.False);
        Assert.That(r.Started, Is.Empty);
    }

    [Test]
    [GameData]
    public void ABattleOrObjectMountRefusesTheRideOffAndNothingGoesOut()
    {
        foreach (int type in new[] { RideOff.TypeBattle, RideOff.TypeObject })
        {
            var r = Rig(out _);
            r.C.PlayerRiding = () => true;
            r.C.RideeData = () => (true, type, false);
            r.C.OnCallback("OnTaxi", TaxiArgs(r.Near));
            Assert.That(r.C.OnMessageBox(null, 0, "onTaxi"), Is.True);
            Assert.That(r.Sent, Is.Empty, $"type {type}");
            Assert.That(r.Notices, Is.EqualTo(new[] { RideOff.CantRideNoticeId }), "s_action_cant_ride (mypc.cpp:3576)");
            Assert.That(r.Started, Is.Empty);
        }
        var d = Rig(out _);
        d.C.PlayerRiding = () => true;
        d.C.RideeData = () => (false, 0, false);
        d.C.OnCallback("OnTaxi", TaxiArgs(d.Near));
        d.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(d.Sent, Is.Empty, "no ridee data: SendRequestRideMode1 returns without a send");
        Assert.That(d.Notices, Is.Empty);
        Assert.That(d.Started, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnyYesAnswerIsHandledWhateverTheTagButANoIsNot()
    {
        var r = Rig(out _);
        Assert.That(r.C.OnMessageBox(null, 0, "someOtherTag"), Is.True, "OnMessage :774 returns 1 for any result 0");
        Assert.That(r.C.OnMessageBox(null, 1, "someOtherTag"), Is.False);
        Assert.That(r.Started, Is.Empty, "an unknown tag runs nothing");
    }

    [Test]
    [GameData]
    public void TheTooltipShowsTheFareOfAFoundStationAndNoDescriptionThen()
    {
        var r = Rig(out _);
        var other = meta.TaxiStations.Where(kv => !kv.Value && kv.Key != (int)Tria && table.FindTile((uint)kv.Key) != null)
                        .Select(kv => (uint)kv.Key).FirstOrDefault();
        if (other == 0 || !meta.TaxiStations.TryGetValue((int)Tria, out bool home) || home) Assert.Ignore("no two plain taxi stations with tiles");
        var c = r.C;
        c.Meta.TaxiStations[(int)Tria] = false;
        c.Meta.TaxiStations[(int)other] = false;
        c.Meta.PortalTargets[(int)Tria] = new List<int> { (int)other };
        c.FoundTaxis = new[] { Tria, other };
        var o = new Dictionary<string, object>();
        c.TaxiMembers(table.FindTile(other), o);
        Assert.That(o["taxicost"], Is.Not.EqualTo(""), "the fare line");
        Assert.That(o["taxicost"].ToString(), Does.Contain(TaxiManager.CalcTaxiCharge(1, 24).ToString()));
        Assert.That(o["taxidesc"], Is.EqualTo(""), "no description beside a fare");
        o.Clear(); c.TaxiMembers(table.FindTile(Tria), o);
        Assert.That(o["taxicost"], Is.EqualTo(""), "the current field has no fare");
        Assert.That(o["taxidesc"], Is.Not.EqualTo(""));
    }

    // ---- the air taxi: OnCashTaxi (:548), CheckCashTaxi (@0x141b60e90), FUN_141b614c0, the confirms and TakeCashTaxi (@0x141b5aa70) ----

    sealed class CashRig
    {
        public WorldMapController C;
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<int> Called = new();
        public readonly Dictionary<int, int> Tickets = new();
        public uint Target;      // Tria's continent, a destination, no admin level, no pk mode
        public string Name;
        public long Mesos = 10_000_000;
    }

    static CashRig CashTaxiRig(bool visited)
    {
        var (h, c, rt) = Load();
        var tria = table.FindField(Tria);
        uint target = table.Fields.Values.Where(f => f.Id != (int)Tria && f.Continent == tria.Continent && f.CashTaxiDestinationAllowed
                                                     && f.EnterAdminLevel == 0 && f.PkMode == 0)
                           .Select(f => (uint)f.Id).OrderBy(x => x).First();
        var rig = new CashRig { C = c, Target = target, Name = c.Model.Tables.MapName((int)target) ?? "" };
        c.PlayerLevel = 24;
        c.ShowBox = rig.Boxes.Add;
        c.HasPlayer = () => true;
        c.CanEnterState = _ => true;
        c.Mesos = () => rig.Mesos;
        c.TicketCount = tag => rig.Tickets.TryGetValue(tag, out int n) ? n : 0;
        c.StartCashCall = rig.Called.Add;
        MessageBoxData.CommonByKey = new Ms2.Formats.World.GameStrings(packs, "en").Common();
        c.SetTaxiMode(1);        // Close() resets it: the sign that TakeCashTaxi closed the dialog
        c.VisitedFields = visited ? new[] { Tria, target } : new[] { Tria };
        c.OnIconPacket();        // FUN_141b58f00 copies DAT_143ab3058 into m_1a0
        return rig;
    }

    static string Fill(string text, params object[] args)
    {
        for (int i = 0; i < args.Length; i++) text = text.Replace("{" + i + "}", Convert.ToString(args[i], System.Globalization.CultureInfo.InvariantCulture));
        return text;
    }

    /// <summary>The numbers at the air taxi are those of the bag, counted by the tags the question counts by.</summary>
    [Test]
    [GameData]
    public void TheMapIsToldTheBagsAirTaxiTickets()
    {
        var r = CashTaxiRig(true);
        Assert.That((r.C.AirTaxiTickets, r.C.AdvancedAirTaxiTickets), Is.EqualTo((0, 0)));
        r.Tickets[CashCall.AirTaxiTag] = 4;
        r.Tickets[CashCall.AdvancedAirTaxiTag] = 2;
        Assert.That((r.C.AirTaxiTickets, r.C.AdvancedAirTaxiTickets), Is.EqualTo((4, 2)));
    }

    [Test]
    [GameData]
    public void OnCashTaxiRefusesInTheClientsOrder()
    {
        var r = CashTaxiRig(true);
        var c = r.C;
        void Ask(uint f) => Assert.That(c.OnCallback("OnCashTaxi", new object[] { f }), Is.True);
        void Expect(string msg, string why)
        {
            Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { msg }), why);
            Assert.That(r.Called, Is.Empty);
            r.Boxes.Clear();
        }
        c.PlayerDead = () => true; Ask(r.Target); Expect(MessageBoxData.Common(0x91), "dead"); c.PlayerDead = () => false;
        c.CanEnterState = s => s != 0x2a; Ask(r.Target); Expect(MessageBoxData.Common(0x93), "FUN_141527160(0x2a)"); c.CanEnterState = _ => true;
        c.PlayerInCubeMode = () => true; Ask(r.Target); Expect(MessageBoxData.Common(0x92), "cube mode"); c.PlayerInCubeMode = () => false;
        c.PlayerStateId = () => 0x25; Ask(r.Target); Expect(MessageBoxData.Common(0x91), "StateTaxiCall");
        c.PlayerStateId = () => 0x2a; Ask(r.Target); Expect(MessageBoxData.Common(0x91), "StateCashCall"); c.PlayerStateId = () => 1;
        Ask(Tria); Expect(MessageBoxData.Common(0x8a), "the current field");
        var cases = new List<string>();
        if (table.Fields.Values.FirstOrDefault(f => !f.CashTaxiDepartureAllowed) is { } noDep)
        {
            c.FieldId = noDep.Id; Ask(r.Target); Expect(MessageBoxData.Common(0x8f), "cashTaxiNotDeparture"); c.FieldId = (int)Tria;
            cases.Add("departure");
        }
        if (table.Fields.Values.FirstOrDefault(f => !f.CashTaxiDestinationAllowed && f.Id != (int)Tria) is { } noDest)
        {
            Ask((uint)noDest.Id); Expect(Fill(MessageBoxData.Common(0x90), c.Model.Tables.MapName(noDest.Id) ?? ""), "cashTaxiNotDestination");
            cases.Add("destination");
        }
        if (table.Fields.Values.FirstOrDefault(f => f.EnterAdminLevel > 0 && f.CashTaxiDestinationAllowed && f.Id != (int)Tria) is { } admin)
        {
            Ask((uint)admin.Id); Expect(MessageBoxData.Common(0x99d), "enterAdminLevel");
            cases.Add("admin");
        }
        var tria = table.FindField(Tria);
        if (table.Fields.Values.FirstOrDefault(f => f.Continent != tria.Continent && f.CashTaxiDestinationAllowed && f.EnterAdminLevel == 0) is { } far)
        {
            Ask((uint)far.Id); Expect(MessageBoxData.Common(0x8e), "another continent group");
            c.WarpOpenContinents = new[] { tria.Continent, far.Continent };
            Ask((uint)far.Id);
            Assert.That(r.Boxes, Has.Count.EqualTo(1));
            Assert.That(r.Boxes[0].Msg, Is.Not.EqualTo(MessageBoxData.Common(0x8e)), "WarpOpenContinent joins the two groups");
            r.Boxes.Clear();
            cases.Add("continent");
        }
        c.HasPlayer = () => false; Ask(r.Target);
        Assert.That(r.Boxes, Is.Empty, "no player: the callback returns first");
        TestContext.WriteLine("field cases run: " + string.Join(", ", cases));
        Assert.That(cases, Does.Contain("continent"), "the data has fields on other continents");
    }

    [Test]
    [GameData]
    public void AVisitedFieldWithoutTicketsAsksTheMesoFareAndYesCallsWhenTheMesosCoverIt()
    {
        var r = CashTaxiRig(true);
        var c = r.C;
        c.AirTaxiDiscountRate = () => 0.1f;
        c.OnCallback("OnCashTaxi", new object[] { r.Target });
        long fare = (long)((double)TaxiManager.GetAirTaxiFare(24) * (double)(1.0f - 0.1f) + 0.000001);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.HasCallback), Is.EqualTo((1, true)));
        Assert.That(box.Msg, Is.EqualTo(Fill(c.Model.Tables.Common("s_cash_taxi_transfer_meso") ?? "", r.Name, fare)));
        Assert.That(box.ArgLong(0, -1), Is.EqualTo(fare), "the fare kept in the box");
        r.Boxes.Clear();
        box.Callback(1, box);
        Assert.That((r.Boxes.Count, r.Called.Count), Is.EqualTo((0, 0)), "no does nothing");
        r.Mesos = fare - 1;
        box.Callback(0, box);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { MessageBoxData.Common(0x34) }));
        Assert.That(r.Called, Is.Empty);
        r.Mesos = fare;
        box.Callback(0, box);
        Assert.That(r.Called, Is.EqualTo(new[] { (int)r.Target }));
        Assert.That(c.TaxiMode, Is.Zero, "TakeCashTaxi closed the dialog");
    }

    [Test]
    [GameData]
    public void TicketsTheFreeEventAndVipAskWithOnCashTaxiAndYesCalls()
    {
        var r = CashTaxiRig(true);
        var c = r.C;
        r.Tickets[CashCall.AirTaxiTag] = 1;
        c.OnCallback("OnCashTaxi", new object[] { r.Target });
        Assert.That(r.Boxes.Select(b => (b.Type, b.Extra, b.Msg)),
            Is.EqualTo(new[] { (1, "onCashTaxi", Fill(MessageBoxData.Common(0x8c), r.Name)) }));
        Assert.That(r.Called, Is.Empty, "nothing before the answer");
        Assert.That(c.OnMessageBox(null, 1, "onCashTaxi"), Is.False);
        Assert.That(r.Called, Is.Empty);
        Assert.That(c.OnMessageBox(null, 0, "onCashTaxi"), Is.True);
        Assert.That(r.Called, Is.EqualTo(new[] { (int)r.Target }));

        r = CashTaxiRig(true);
        r.Tickets[CashCall.AdvancedAirTaxiTag] = 1;
        r.C.FreeAirTaxi = () => true;
        r.C.OnCallback("OnCashTaxi", new object[] { r.Target });
        Assert.That(r.Boxes.Select(b => (b.Extra, b.Msg)), Is.EqualTo(new[] { ("onCashTaxi", Fill(MessageBoxData.Common(0x8d), r.Name)) }),
            "the free event comes before the tickets");

        r = CashTaxiRig(false);
        r.C.PlayerVip = () => true;
        r.C.FeatureEnabled = id => id == CashCall.VipAirTaxiFeature;
        r.C.OnCallback("OnCashTaxi", new object[] { r.Target });
        Assert.That(r.Boxes.Select(b => (b.Extra, b.Msg)),
            Is.EqualTo(new[] { ("onCashTaxi", Fill(r.C.Model.Tables.Common("s_taxi_transfer_vip_user") ?? "", r.Name)) }), "VIP goes before the visit test");
    }

    [Test]
    [GameData]
    public void AFieldNotVisitedNeedsThreeAdvancedTicketsOrTheMeratBox()
    {
        var r = CashTaxiRig(false);
        var c = r.C;
        string Key(string k) => c.Model.Tables.Common(k) ?? "";
        void Ask() { r.Boxes.Clear(); c.OnCallback("OnCashTaxi", new object[] { r.Target }); }
        r.Tickets[CashCall.AirTaxiTag] = 5;
        r.Tickets[CashCall.AdvancedAirTaxiTag] = 2;
        Ask();
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, Key("s_err_cash_taxi_need_advanced_ticket")) }),
            "air_taxi tickets do not count for a field not visited");
        r.Tickets[CashCall.AdvancedAirTaxiTag] = 3;
        Ask();
        Assert.That(r.Boxes.Select(b => (b.Type, b.Extra, b.Msg)),
            Is.EqualTo(new[] { (1, "onCashTaxi", Fill(Key("s_cash_taxi_transfer_advanced"), r.Name)) }));
        r.Tickets[CashCall.AdvancedAirTaxiTag] = 0;
        c.FeatureEnabled = id => id == CashCall.MeratAirTaxiFeature;
        c.AirTaxiDiscountRate = () => 0.5f;
        Ask();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.HasCallback), Is.EqualTo((1, true)));
        Assert.That(box.Msg, Is.EqualTo(Fill(Key("s_err_cash_taxi_need_advanced_ticket_merat"), 195L)), "MeratAirTaxiPrice 390 less half");
        r.Boxes.Clear();
        // the platform's check (CClientPlatformBase::vfunc_40, ms2clientplatformbase.cpp:316): GetMeratBalance() - price >= 0,
        // the undiscounted MeratAirTaxiPrice
        c.Merats = () => 389;
        box.Callback(0, box);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { MessageBoxData.Common(0x35) }), "389 merats: notice 0x35");
        Assert.That(r.Called, Is.Empty, "389 merats: no call");
        r.Boxes.Clear();
        c.Merats = () => 390;
        box.Callback(0, box);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Called, Is.EqualTo(new[] { (int)r.Target }), "390 merats: the call to the field");
        r.Called.Clear();
        long asked = 0;
        c.MeratPlatformCheck = p => { asked = p; return false; };
        box.Callback(0, box);
        Assert.That(asked, Is.EqualTo(390), "the platform checks the undiscounted price");
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { MessageBoxData.Common(0x35) }));
        c.MeratPlatformCheck = _ => true;
        box.Callback(0, box);
        Assert.That(r.Called, Is.EqualTo(new[] { (int)r.Target }));
    }

    [Test]
    [GameData]
    public void APvpFieldOnAShadowContinentAsksBeforeTheCall()
    {
        var r = CashTaxiRig(true);     // first: its Load skips the test without data
        var tria = table.FindField(Tria);
        var pk = table.Fields.Values.FirstOrDefault(f => f.PkMode != 0 && f.Id != (int)Tria && f.CashTaxiDestinationAllowed && f.EnterAdminLevel == 0);
        Assert.That(pk, Is.Not.Null, "the data has a pk field");
        Assert.That(tria.PkMode, Is.Zero);
        var c = r.C;
        c.VisitedFields = new[] { Tria, (uint)pk.Id };
        c.OnIconPacket();
        c.WarpOpenContinents = new[] { tria.Continent, pk.Continent };
        r.Tickets[CashCall.AirTaxiTag] = 1;
        c.IsShadowContinent = code => code == pk.Continent;
        c.OnCallback("OnCashTaxi", new object[] { (uint)pk.Id });
        r.Boxes.Clear();
        c.OnMessageBox(null, 0, "onCashTaxi");
        Assert.That(r.Called, Is.Empty, "the pk box comes first");
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.Msg, box.HasCallback), Is.EqualTo((1, MessageBoxData.Common(0x971), true)));
        Assert.That(c.TaxiMode, Is.EqualTo(1), "the dialog stays open");
        box.Callback(0, box);
        Assert.That(r.Called, Is.EqualTo(new[] { pk.Id }));
        Assert.That(c.TaxiMode, Is.Zero);
        // not a shadow continent: no box, the call at once
        r = CashTaxiRig(true);
        r.C.VisitedFields = new[] { Tria, (uint)pk.Id };
        r.C.OnIconPacket();
        r.C.WarpOpenContinents = new[] { tria.Continent, pk.Continent };
        r.Tickets[CashCall.AirTaxiTag] = 1;
        r.C.OnCallback("OnCashTaxi", new object[] { (uint)pk.Id });
        r.C.OnMessageBox(null, 0, "onCashTaxi");
        Assert.That(r.Called, Is.EqualTo(new[] { pk.Id }));
    }

    [Test]
    [GameData]
    public void TheSearchInfosCashTaxiIconChecksTheAirTaxi()
    {
        var r = CashTaxiRig(true);
        r.C.OnCallback("onClickSearchInfoIcon", new object[] { "dungeon", r.Target });
        Assert.That(r.Boxes, Is.Empty, "the dungeon room dialog is not here");
        r.C.OnCallback("onClickSearchInfoIcon", new object[] { "cashTaxi", r.Target });
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo(Fill(r.C.Model.Tables.Common("s_cash_taxi_transfer_meso") ?? "", r.Name, TaxiManager.GetAirTaxiFare(24))),
            "no ticket, no discount: the meso box of CheckCashTaxi");
    }

    const uint SkyFortressField = 2000421, SkyFortressQuest = 91000013;

    /// <summary>The sky fortress tiles (tileType 1, field 2000421) carry quest 91000013: MapTile::FUN_141b94b90 hides them until
    /// CQuestManager IsQuestRewarded, which the HUD wires through <see cref="WorldMapController.QuestRewardedIn"/> over the live
    /// quest book. Without the hook, with no book, or with the quest only started, every fortress tile is hidden; once the
    /// quest packet's Complete mode rewards it (state 2), they are shown.</summary>
    [Test]
    [GameData]
    public void SkyFortressTilesShowOnceTheirQuestIsRewarded()
    {
        var (_, c, rt) = Load();
        var fortress = table.Worlds.Values.SelectMany(l => l).Where(t => t.FieldId == SkyFortressField && t.TileType == 1).ToList();
        Assert.That(fortress, Is.Not.Empty, "the table has the sky fortress tile");
        Assert.That(fortress.Select(t => t.Quest), Is.All.EqualTo(SkyFortressQuest), "the fortress tile's quest");
        Assert.That(fortress.Select(c.TileObject), Is.All.Null, "no hook: the controller's default hides a quest tile");

        QuestBook book = null;
        c.QuestRewarded = WorldMapController.QuestRewardedIn(() => book);
        Assert.That(fortress.Select(c.TileObject), Is.All.Null, "no quest book (offline): hidden");
        book = new QuestBook();
        Assert.That(fortress.Select(c.TileObject), Is.All.Null, "the quest is not in the book: hidden");
        book.Apply(new QuestMessage.Start((int)SkyFortressQuest, 1, false, new long[] { 0 }));
        Assert.That(book.Get((int)SkyFortressQuest)?.State, Is.EqualTo((int)QuestStateValue.Started));
        Assert.That(fortress.Select(c.TileObject), Is.All.Null, "started, not rewarded: hidden");
        book.Apply(new QuestMessage.Complete((int)SkyFortressQuest, 1, 2));
        Assert.That(book.Get((int)SkyFortressQuest)?.State, Is.EqualTo((int)QuestStateValue.Completed), "the Complete mode rewards it");
        Assert.That(fortress.Select(c.TileObject), Is.All.Not.Null, "rewarded: the fortress tiles are shown");
        Assert.That(rt.Errors, Is.Empty);
    }
}
