using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world map's quest mode (UIWorldMapDialog::AddQuestIcons, uiworldmapdialog.cpp:1301): every quest the character has
/// started is listed on the tiles of its progress maps, a finished one on the tiles of its complete npc's search fields,
/// sorted as WorldMapTooltipLess, through the display filter. Over the real quest, field and npc tables of each data set.
/// </summary>
[NonParallelizable]
[DataFixture]
public class WorldMapQuestModeTests
{
    const string Kms = "MS2_DATA", Gms2 = "MS2_GMS2_DATA";

    static readonly PerDataSet<WorldMapQuestRig> rigs = new();
    static WorldMapQuestRig Rig(string env) => WorldMapQuestRig.For(rigs, env);

    static uint Parent(WorldMapQuestRig r, uint f) => r.Meta.ParentFields.TryGetValue((int)f, out int p) ? (uint)p : f;

    /// <summary>The client's by-type kind of a finished quest (FUN_141b62ac0 with 1, 2, 3, 4): epic 1, event 4, a repeating
    /// world quest 3, every other 2.</summary>
    static int FinishedKind(QuestData q) => q.Type switch { 0 => 1, 2 => 4, 1 or 6 => q.Repeat != 0 ? 3 : 2, _ => 2 };

    static IEnumerable<QuestData> Shown(WorldMapQuestRig r, WorldMapQuests w) => r.Table.Quests.Where(q => w.Shown(q, r.Lv));

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void AStartedQuestIsListedOnEveryTileOfItsProgressMaps(string env)
    {
        var r = Rig(env);
        var w = r.Quests();
        int checkedQuests = 0;
        var wrong = new List<string>();
        foreach (var q in Shown(r, w).Where(q => q.Fields.Length > 0))
        {
            r.Reset(); r.Start(q.Id);
            w.BuildTileLines(r.Lv);
            var tiles = q.Fields.Select(f => Parent(r, f)).Distinct().ToList();
            foreach (uint t in tiles)
            {
                var line = w.TileLines(t).FirstOrDefault(l => l.QuestId == q.Id);
                if (line.QuestId != q.Id) wrong.Add($"{q.Id} missing on {t}");
                else if (line.Kind != 5) wrong.Add($"{q.Id} kind {line.Kind} on {t}");
                else if (line.Level != q.Level) wrong.Add($"{q.Id} level {line.Level}");
                else if (line.Text != r.Table.QuestName(q.Id)) wrong.Add($"{q.Id} text");
            }
            int lines = tiles.Count(t => w.TileLines(t).Count > 0);
            if (lines != tiles.Count) wrong.Add($"{q.Id} lines {lines} of {tiles.Count}");
            checkedQuests++;
        }
        r.Reset();
        TestContext.WriteLine($"{env}: {checkedQuests} quests with progress maps");
        Assert.That(checkedQuests, Is.GreaterThan(100));
        Assert.That(wrong, Is.Empty);
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void AFinishedQuestIsListedOnItsCompleteNpcsSearchFieldTiles(string env)
    {
        var r = Rig(env);
        var w = r.Quests();
        int checkedQuests = 0;
        var wrong = new List<string>();
        foreach (var q in Shown(r, w).Where(q => q.CompleteNpc != 0 && r.Meta.NpcFields.ContainsKey(q.CompleteNpc)))
        {
            var expect = r.Meta.NpcFields[q.CompleteNpc].Where(f => r.Map.FindField((uint)f) is { MapSearch: true })
                .Select(f => Parent(r, (uint)f)).Distinct().ToList();
            if (expect.Count == 0) continue;
            r.Reset(); r.Start(q.Id, complete: true);
            w.BuildTileLines(r.Lv);
            foreach (uint t in expect)
            {
                var line = w.TileLines(t).FirstOrDefault(l => l.QuestId == q.Id);
                if (line.QuestId != q.Id) wrong.Add($"{q.Id} missing on {t}");
                else if (line.Kind != FinishedKind(q)) wrong.Add($"{q.Id} type {q.Type} kind {line.Kind}");
            }
            checkedQuests++;
        }
        r.Reset();
        TestContext.WriteLine($"{env}: {checkedQuests} quests with a complete npc on a searchable map");
        Assert.That(checkedQuests, Is.GreaterThan(100));
        Assert.That(wrong, Is.Empty);
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void QuestsNotStartedOrRewardedHaveNoLine(string env)
    {
        var r = Rig(env);
        var w = r.Quests();
        var q = Shown(r, w).First(q => q.Fields.Length > 0);
        r.Reset(); r.Reward(q.Id);
        w.BuildTileLines(r.Lv);
        Assert.That(q.Fields.Select(f => w.TileLines(Parent(r, f)).Count).Sum(), Is.Zero, "a rewarded quest is no line");
        r.Reset();
        w.BuildTileLines(r.Lv);
        Assert.That(q.Fields.Select(f => w.TileLines(Parent(r, f)).Count).Sum(), Is.Zero, "no record, no line");
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void TheDisplayFilterHidesEpicWorldRepeatAndFarLevelQuests(string env)
    {
        var r = Rig(env);
        QuestData Pick(Func<QuestData, bool> f) => r.Table.Quests.First(q => q.Fields.Length > 0 && f(q));
        var epic = Pick(q => q.Type == 0);
        var world = Pick(q => q.Type == 1 && q.Repeat == 0);
        var repeat = Pick(q => q.Type == 1 && q.Repeat != 0);
        var evnt = r.Table.Quests.FirstOrDefault(q => q.Fields.Length > 0 && q.Type == 2);
        int Count(WorldMapQuests w, QuestData q)
        {
            r.Reset(); r.Start(q.Id);
            w.BuildTileLines(r.Lv);
            return q.Fields.Select(f => w.TileLines(Parent(r, f)).Count(l => l.QuestId == q.Id)).Sum();
        }
        var all = r.Quests();
        Assert.That(new[] { epic, world, repeat }.Select(q => Count(all, q)), Is.All.GreaterThan(0), "everything shows by default");
        Assert.That(Count(r.Quests().With(w => w.DisplayEpic = false), epic), Is.Zero, "epic off");
        Assert.That(Count(r.Quests().With(w => w.DisplayEpic = false), world), Is.GreaterThan(0));
        Assert.That(Count(r.Quests().With(w => w.DisplayWorld = false), world), Is.Zero, "world quests off");
        Assert.That(Count(r.Quests().With(w => w.DisplayWorld = false), epic), Is.GreaterThan(0));
        Assert.That(Count(r.Quests().With(w => w.DisplayRepeat = false), repeat), Is.Zero, "repeatable off");
        Assert.That(Count(r.Quests().With(w => w.DisplayRepeat = false), world), Is.GreaterThan(0));
        if (evnt != null)
            Assert.That(Count(r.Quests().With(w => { w.DisplayEpic = w.DisplayWorld = w.DisplayRepeat = false; }), evnt), Is.GreaterThan(0), "an event quest always shows");
        // displayProperQuest: more than 5 levels from the character hides it
        var near = r.Quests().With(w => w.DisplayProper = true);
        r.Lv = epic.Level;
        Assert.That(Count(near, epic), Is.GreaterThan(0), "same level shows");
        r.Lv = epic.Level + 6;
        Assert.That(Count(near, epic), Is.Zero, "six levels away hides");
        r.Lv = epic.Level + 5;
        Assert.That(Count(near, epic), Is.GreaterThan(0), "five levels away shows");
        r.Lv = 99; r.Reset();
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void LinesSortByKindThenLevelDescending(string env)
    {
        var r = Rig(env);
        var w = r.Quests();
        // the tile with the most started-quest levels: every progress quest of one parent field at once
        var byTile = r.Table.Quests.Where(q => q.Fields.Length > 0 && w.Shown(q, r.Lv))
            .SelectMany(q => q.Fields.Select(f => (Tile: Parent(r, f), q)))
            .GroupBy(x => x.Tile).Where(g => g.Select(x => x.q.Level).Distinct().Count() >= 3).OrderByDescending(g => g.Count()).First();
        r.Reset();
        foreach (var x in byTile.Select(x => x.q).Distinct()) r.Start(x.Id);
        // a finished quest of the same tile: its complete npc stands on it
        var done = r.Table.Quests.FirstOrDefault(q => q.CompleteNpc != 0 && r.Meta.NpcFields.TryGetValue(q.CompleteNpc, out var fs)
            && fs.Any(f => Parent(r, (uint)f) == byTile.Key && r.Map.FindField((uint)f) is { MapSearch: true }) && w.Shown(q, r.Lv)
            && r.Get(q.Id) == null);
        if (done != null) r.Start(done.Id, complete: true);
        w.BuildTileLines(r.Lv);
        var lines = w.TileLines(byTile.Key);
        TestContext.WriteLine($"{env}: tile {byTile.Key} {lines.Count} lines, finished quest {done?.Id}");
        Assert.That(lines.Count, Is.GreaterThanOrEqualTo(3));
        for (int i = 1; i < lines.Count; i++)
        {
            var a = lines[i - 1]; var b = lines[i];
            Assert.That(a.Kind < b.Kind || (a.Kind == b.Kind && a.Level >= b.Level), $"{a.Kind}/{a.Level} before {b.Kind}/{b.Level}");
        }
        if (done != null) Assert.That(lines[0].Kind, Is.LessThan(5), "the finished quest comes before the in-progress lines");
        r.Reset();
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void TheMembersCarryTheNameTheKindAndTheLevelLine(string env)
    {
        var r = Rig(env);
        var w = r.Quests();
        var q = Shown(r, w).First(q => q.Fields.Length > 0 && q.Type == 0);
        r.Reset(); r.Start(q.Id);
        w.BuildTileLines(r.Lv);
        var o = new Dictionary<string, object>();
        w.Members(w.TileLines(Parent(r, q.Fields[0])), o);
        Assert.That(((object[])o["quest"]).Cast<string>(), Does.Contain(r.Table.QuestName(q.Id)));
        Assert.That(((object[])o["questType"]).Cast<int>(), Does.Contain(5));
        var level = ((object[])o["questLevel"]).Cast<string>().ToArray();
        Assert.That(level, Has.Length.EqualTo(((object[])o["quest"]).Length));
        Assert.That(level.All(s => s.Length > 0), Is.True, "the 0x714 level line is not empty");
        r.Reset();
    }

    static void Pump(Ms2.Avm2.Flash.Player p, WorldMapController c)
    {
        for (int i = 0; i < 400 && c.QueuedTiles > 0; i++) { c.Process(); p.Tick(); }
    }

    internal static (UiHost, WorldMapController) Open(WorldMapQuestRig r, WorldMapQuests w, int mode, int fieldId = 2000001,
        Func<(bool, bool, bool)> displayOptions = null)
    {
        var movies = TestData.Movies(r.Packs);
        var c = new WorldMapController { Table = r.Map, Meta = r.Meta, FieldId = fieldId, PlayerName = "Tester", PlayerLevel = r.Lv, JobGroupId = 50,
                                         VisitedFields = new uint[] { 2000001 }, Npcs = new NpcTable(r.Packs), Rooms = new DungeonRoomTable(r.Packs, FeatureElements.Constants(r.Packs)),
                                         Quests = w, HasPlayer = () => true };
        if (displayOptions != null) c.QuestDisplayOptions = displayOptions;
        var (rt, p) = movies.Open(c.Movie, b => b.Budget = 200_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(r.Names) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(r.Packs, f) });
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Pump(p, c);
        c.OnIconPacket();
        Pump(p, c);
        if (mode != c.Mode) c.OnCallback("OnRadioBtn", new object[] { mode });
        return (h, c);
    }

    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void TheQuestModeShowsTheStartedQuestsOnTheirTilesAndTheOtherModesDoNot(string env)
    {
        var r = Rig(env);
        // the first epic quest of the data with a progress map on a tile of Tria's island
        uint tria = 2000001;
        int world = r.Map.FindTile(tria).World;
        var quest = r.Table.Quests.OrderBy(q => q.Id).First(q => q.Type == 0 && q.Fields.Any(f => r.Map.FindTile(Parent(r, f)) is { } t && t.World == world));
        uint field = quest.Fields.Select(f => Parent(r, f)).First(f => r.Map.FindTile(f) is { } t && t.World == world);
        var tile = r.Map.FindTile(field);
        r.Reset(); r.Start(quest.Id);
        var w = r.Quests();
        var (h, c) = Open(r, w, 2);
        Assert.That(c.Mode, Is.EqualTo(2));
        var o = c.AdditionalObject(tile);
        Assert.That(((object[])o["quest"]).Cast<string>(), Does.Contain(r.Table.QuestName(quest.Id)), "the quest mode's tooltip line");
        Assert.That(((object[])o["questType"]).Cast<int>(), Does.Contain(5));
        // started while the dialog is open: the radio switch asks again
        c.OnCallback("OnRadioBtn", new object[] { 0 });
        Assert.That(c.AdditionalObject(tile).ContainsKey("quest"), Is.False, "mode 0 has no quest lines");
        r.Start(quest.Id);
        c.OnCallback("OnRadioBtn", new object[] { 2 });
        Assert.That(((object[])c.AdditionalObject(tile)["quest"]).Length, Is.GreaterThan(0));
        r.Reset();
        c.OnCallback("OnRadioBtn", new object[] { 0 });
        c.OnCallback("OnRadioBtn", new object[] { 2 });
        Assert.That((object[])c.AdditionalObject(tile)["quest"], Is.Empty, "the quest is gone: no line (the arrays stay, empty)");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// The quest log's display options (CGameOption etc displayEpicQuest / displayWorldQuestV2 / displayRepeatQuest) are the
    /// world map's m_display.m_18[0..2]: read at the load (vfunc_54 :466) and again when the quest log's onOkSetting calls
    /// OnDisplaySettingsChanged (:1648) on the open map.
    /// </summary>
    [DataCase(Kms)]
    [DataCase(Gms2)]
    [GameData]
    public void TheQuestLogsDisplayOptionsReachTheMapAtTheLoadAndWhenTheyChange(string env)
    {
        var r = Rig(env);
        uint tria = 2000001;
        int world = r.Map.FindTile(tria).World;
        var quest = r.Table.Quests.OrderBy(q => q.Id).First(q => q.Type == 0 && q.Fields.Any(f => r.Map.FindTile(Parent(r, f)) is { } t && t.World == world));
        var tile = r.Map.FindTile(quest.Fields.Select(f => Parent(r, f)).First(f => r.Map.FindTile(f) is { } t && t.World == world));
        r.Reset(); r.Start(quest.Id);
        var options = (Epic: false, World: true, Repeat: true);
        var w = r.Quests();
        var (h, c) = Open(r, w, 2, displayOptions: () => options);
        Assert.That((object[])c.AdditionalObject(tile)["quest"], Is.Empty, "epic quests off in the quest log: no line");
        options = (true, true, true);
        c.DisplaySettingsChanged();
        Assert.That(((object[])c.AdditionalObject(tile)["quest"]).Cast<string>(), Does.Contain(r.Table.QuestName(quest.Id)), "turned on again");
        options = (false, true, true);
        c.DisplaySettingsChanged();
        Assert.That((object[])c.AdditionalObject(tile)["quest"], Is.Empty, "turned off while open");
        options = (true, true, true);
        c.ReloadAfterImport();
        Assert.That(((object[])c.AdditionalObject(tile)["quest"]).Cast<string>(), Does.Contain(r.Table.QuestName(quest.Id)), "turned on by a settings import");
        Assert.That(h.RT.Errors, Is.Empty);
        r.Reset();
    }
}

static class WorldMapQuestsExt
{
    public static WorldMapQuests With(this WorldMapQuests w, Action<WorldMapQuests> set) { set(w); return w; }
}
