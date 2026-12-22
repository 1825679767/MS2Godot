using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// World Map exploration reward claim (UIWorldMapDialog::SendQuest, uiworldmapdialog.cpp:1783), stat-point and skill-point
/// reward slots (SetFieldMissionReward, :1707, :1724-1749), and Sky Fortress mission-attack mode and confirmation prompt
/// (m_214, :393-396, :654-656, :1492-1499, :1944-1950; CQuestManager::SendQuestMode15, questmanager_2.cpp:1766-1792).
/// </summary>
[DataFixture]
public sealed class WorldMapMissionTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<WorldMapTable> tableBySet = new();
    static readonly PerDataSet<FieldMissionTable> missionsBySet = new();
    static readonly PerDataSet<FieldMissions> fieldMissionsBySet = new();

    static PackSet Packs()
    {
        if (packsBySet.Value == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            var meta = FieldMeta.Load(p);
            var names = GameTables.Shared(p, "en");
            srcBySet.Value = TestData.Movies(p);
            tableBySet.Value = WorldMapTable.Load(p, names.MapName, id => meta.ParentFields.TryGetValue(id, out int parent) ? parent : null);
            missionsBySet.Value = FieldMissionTable.Load(p);
            var fm = new FieldMissions("KR", _ => true);
            fm.AddQuests(XDocument.Parse("<ms2><quest><basic questID=\"990001\" questType=\"4\"/><dispatch><field id=\"2000001\"/></dispatch></quest></ms2>"));
            fm.BuildIndex();
            fieldMissionsBySet.Value = fm;
            packsBySet.Value = p;
        }
        return packsBySet.Value;
    }

    static (UiHost Host, WorldMapController Controller, UiModel Model, List<IOutPacket> Sent, List<MessageBoxData> Boxes) OpenMap(
        Action<WorldMapController> configure = null)
    {
        var p = Packs();
        var model = new UiModel(GameTables.Shared(p, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(p, f) };
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var c = new WorldMapController
        {
            Table = tableBySet.Value,
            FieldId = 2000001,
            MissionRewards = missionsBySet.Value,
            Missions = fieldMissionsBySet.Value,
            SendQuest = sent.Add,
            ShowBox = boxes.Add,
            HasPlayer = () => true,
        };
        configure?.Invoke(c);
        var (_, player) = srcBySet.Value.Open(c.Movie, r => r.Budget = 200_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True);
        return (host, c, model, sent, boxes);
    }

    /// <summary>SetFieldMissionMode (@0x141b5c230, uiworldmapdialog.cpp:1696): set before the open, the load runs in the mode
    /// (:391, :1690) and selects the shown field; on an open map the movie switches at once. The close ends it (:314).</summary>
    [Test]
    [GameData]
    public void TheFieldMissionModeIsReadByTheLoadAndTakenByAnOpenMap()
    {
        static bool Mode(UiHost h) => Rt.ToBoolean(h.Get(h.Entity, "m_fieldMissionMode"));
        var (plain, open, _, _, _) = OpenMap();
        Assert.That(open.SelectedField, Is.Zero, "a plain open selects nothing");
        Assert.That(Mode(plain), Is.False);
        open.SetFieldMissionMode();
        Assert.That(Mode(plain), Is.True, "the open map");

        var (host, set, _, _, _) = OpenMap(c => c.SetFieldMissionMode());
        Assert.That(Mode(host), Is.True, "the load");
        Assert.That(set.SelectedField, Is.EqualTo(2000001u), "the load selects the field in the mode");
        set.Close();
        Assert.That(set.FieldMissionMode, Is.False, "the close");
    }

    [Test]
    [GameData]
    public void ExplorationClaimSendsQuestMode1aOnlyWhenTargetReached()
    {
        var (_, c, _, sent, _) = OpenMap();
        int firstRound = c.MissionRewards.GetNextRound(0);
        Assert.That(firstRound, Is.GreaterThan(0));

        c.MissionGroup = 0;
        c.CompletedMissions = firstRound - 1;
        Assert.That(c.OnCallback("onClickMissionReward", Array.Empty<object>()), Is.True);
        Assert.That(sent, Is.Empty, "below target sends nothing");

        c.CompletedMissions = firstRound;
        Assert.That(c.OnCallback("onClickMissionReward", Array.Empty<object>()), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<QuestFieldMissionRewardRequest>());
        var req = (QuestFieldMissionRewardRequest)sent[0];
        Assert.That(req.Op, Is.EqualTo(Outbound.Quest));
        Assert.That(req.Round, Is.EqualTo(firstRound));
        var w = new ByteWriter();
        req.Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x1a));
        Assert.That(r.ReadInt(), Is.EqualTo(firstRound));

        // After the last round is claimed, GetNextRound returns 0 and clicking sends nothing
        c.MissionGroup = c.MissionRewards.GetMaxRound();
        c.CompletedMissions = c.MissionGroup + 100;
        sent.Clear();
        c.OnCallback("onClickMissionReward", Array.Empty<object>());
        Assert.That(sent, Is.Empty, "last round already claimed sends nothing");
    }

    [Test]
    [GameData]
    public void StatAndSkillPointMissionRewardsBindItemInfoSlotsWithIconsAndTooltips()
    {
        var (_, c, model, _, _) = OpenMap();
        int statRound = 0;
        foreach (var (round, reward) in c.MissionRewards.Rewards)
            if (reward.Type == 2 && statRound == 0) statRound = round;
        Assert.That(statRound, Is.GreaterThan(0), "fieldMission.xml has a stat-point reward round");

        // Stat point reward (type 2 from live fieldMission.xml): CommonResource stat_point_icon_path + text tooltip + binding
        c.MissionGroup = c.MissionRewards.GetPrevRound(statRound);
        var statData = c.FieldMissionData();
        Assert.That(statData, Is.Not.Null);
        Assert.That(statData.TryGetValue("binding", out var statBind), Is.True);
        Assert.That(statBind, Is.EqualTo(c.TypeName));
        Assert.That(model.ItemSlots.TryGetValue(c.TypeName, out var statSlot), Is.True);
        Assert.That(statSlot.Item, Is.Null);
        Assert.That(statSlot.SlotText, Is.EqualTo(model.Tables.CommonResource(WorldMapController.StatPointIconKey)));
        Assert.That(statSlot.SlotText, Is.Not.Empty);
        Assert.That(statSlot.Flags, Is.EqualTo(1));
        Assert.That(statSlot.TipAlign, Is.EqualTo(4));
        Assert.That(statSlot.CountText, Is.EqualTo(c.MissionRewards.GetReward(statRound).Value.ToString()));
        var statTip = c.GetSlotTooltip(c.TypeName);
        Assert.That(statTip, Is.Not.Null);
        Assert.That(statTip["text"], Is.Not.Empty);

        // Skill point rewards (type 3, subJobLevel 0 -> skill_point_icon_path and subJobLevel 1 -> skill_point2_icon_path)
        c.MissionRewards = FieldMissionTable.Parse(XDocument.Parse(
            "<ms2><round mission=\"5\" type=\"skillpoint\" value=\"2\" subJobLevel=\"0\"/><round mission=\"10\" type=\"skillpoint\" value=\"3\" subJobLevel=\"1\"/></ms2>"));

        c.MissionGroup = 0;
        var sp1Data = c.FieldMissionData();
        Assert.That(sp1Data["binding"], Is.EqualTo(c.TypeName));
        var sp1Slot = model.ItemSlots[c.TypeName];
        Assert.That(sp1Slot.SlotText, Is.EqualTo(model.Tables.CommonResource(WorldMapController.SkillPointIconKey)));
        Assert.That(sp1Slot.SlotText, Is.Not.Empty);
        Assert.That(sp1Slot.CountText, Is.EqualTo("2"));
        var sp1Tip = c.GetSlotTooltip(c.TypeName);
        Assert.That(sp1Tip, Is.Not.Null);
        Assert.That(sp1Tip["text"], Is.Not.Empty);

        c.MissionGroup = 5;
        var sp2Data = c.FieldMissionData();
        Assert.That(sp2Data["binding"], Is.EqualTo(c.TypeName));
        var sp2Slot = model.ItemSlots[c.TypeName];
        Assert.That(sp2Slot.SlotText, Is.EqualTo(model.Tables.CommonResource(WorldMapController.SkillPoint2IconKey)));
        Assert.That(sp2Slot.SlotText, Is.Not.Empty);
        Assert.That(sp2Slot.CountText, Is.EqualTo("3"));
        var sp2Tip = c.GetSlotTooltip(c.TypeName);
        Assert.That(sp2Tip, Is.Not.Null);
        Assert.That(sp2Tip["text"], Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void MissionAttackTileUnsealsAndConfirmsWithQuestMode0f()
    {
        uint targetField = 2000001;
        uint sentField = 0;
        var queued = new List<string>();
        var (_, c, _, _, boxes) = OpenMap(w =>
        {
            w.FieldId = 2000062;
            w.VisitedFields = Array.Empty<uint>();
            w.OpenValue = "missionAttack";
            w.IsMissionAttackField = id => id == targetField;
            w.RemainingMissionAttackCount = () => 3;
            w.SendMissionAttack = id => sentField = id;
            w.TilesQueued = images => queued.AddRange(images);
        });

        Assert.That(c.MissionAttack, Is.True);
        var targetTile = tableBySet.Value.FindTile(targetField);
        var otherTile = tableBySet.Value.FindTile(2000062);
        Assert.That(queued, Does.Contain(targetTile.NormalImage), "initial BuildWorldTiles prefetches NormalImage for unvisited mission-attack tile");
        Assert.That(queued, Does.Not.Contain(targetTile.SealedImage), "initial BuildWorldTiles does not prefetch SealedImage for mission-attack tile");
        Assert.That(queued, Does.Contain(otherTile.SealedImage), "initial BuildWorldTiles prefetches SealedImage for non-mission-attack tile");
        Assert.That(c.TileObject(targetTile)["sealed"], Is.EqualTo(false), "mission-attack tile is unsealed");
        Assert.That(c.TileObject(otherTile)["sealed"], Is.EqualTo(true), "non-mission-attack tile stays sealed");

        // Clicking a non-mission-attack tile opens no prompt
        c.OnCallback("OnMouseClickTile", new object[] { 2000062u, false });
        Assert.That(boxes, Is.Empty);

        // Clicking a mission-attack tile opens the yes/no confirmation prompt (uiworldmapdialog.cpp:654-656)
        c.OnCallback("OnMouseClickTile", new object[] { targetField, false });
        Assert.That(boxes, Has.Count.EqualTo(1));
        var box = boxes[0];
        Assert.That(box.Type, Is.EqualTo(1));
        Assert.That(box.Extra, Is.EqualTo("missionAttack"));
        Assert.That(box.Listener, Is.SameAs(c));

        // Clicking No does not send
        Assert.That(c.OnMessageBox(null, 1, "missionAttack"), Is.False);
        Assert.That(sentField, Is.EqualTo(0u));

        // Clicking Yes dispatches SendMissionAttack with the selected field
        c.OnCallback("OnMouseClickTile", new object[] { targetField, false });
        Assert.That(c.OnMessageBox(null, 0, "missionAttack"), Is.True);
        Assert.That(sentField, Is.EqualTo(targetField));

        // Verify TrySendMissionAttack checks and Quest mode 0x0f packet layout
        var packets = new List<IOutPacket>();
        var notices = new List<string>();
        int refreshes = 0;
        Assert.That(WorldMapController.TrySendMissionAttack(2000001, 62000000, false, true, "Req", false, true, 0, 5,
            id => $"id:{id}", k => k, notices.Add, () => refreshes++, packets.Add), Is.True);
        Assert.That(refreshes, Is.EqualTo(1));
        Assert.That(packets, Has.Count.EqualTo(1));
        var w = new ByteWriter();
        packets[0].Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x0f));
        Assert.That(r.ReadInt(), Is.EqualTo(2000001));

        // Limit reached refuses with s_sky_fortress_warn_attack and sends nothing
        packets.Clear();
        Assert.That(WorldMapController.TrySendMissionAttack(2000001, 62000000, false, true, "Req", false, true, 5, 5,
            id => $"id:{id}", k => k, notices.Add, () => refreshes++, packets.Add), Is.False);
        Assert.That(packets, Is.Empty);
        Assert.That(notices, Contains.Item("s_sky_fortress_warn_attack"));
    }

    [Test]
    public void InteractOpenedWorldMapTracksClosedAndAutoClosesOnWalkAway()
    {
        // Locate game/ui/HudScene.ItemBreak.cs and verify OpenInteractDialog, InteractDialogClosed, and CloseInteractDialog
        // all handle WorldMapController.UiId so walk-away closes the interact-opened world map instead of dropping DialogId on tick 1.
        string dir = AppContext.BaseDirectory;
        string itemBreakPath = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "game", "ui", "HudScene.ItemBreak.cs");
            if (File.Exists(candidate)) { itemBreakPath = candidate; break; }
            dir = Path.GetDirectoryName(dir);
        }
        Assert.That(itemBreakPath, Is.Not.Null, "game/ui/HudScene.ItemBreak.cs found from test root");
        string src = File.ReadAllText(itemBreakPath);
        int closedIdx = src.IndexOf("bool InteractDialogClosed(", StringComparison.Ordinal);
        int closeIdx = src.IndexOf("void CloseInteractDialog(", StringComparison.Ordinal);
        int toggleIdx = src.IndexOf("void ToggleItemBreak(", StringComparison.Ordinal);
        Assert.That(closedIdx, Is.GreaterThan(0));
        Assert.That(closeIdx, Is.GreaterThan(closedIdx));
        Assert.That(toggleIdx, Is.GreaterThan(closeIdx));
        string closedBody = src[closedIdx..closeIdx];
        string closeBody = src[closeIdx..toggleIdx];
        Assert.That(closedBody, Does.Contain("WorldMapController.UiId"), "InteractDialogClosed must track WorldMapController.UiId");
        Assert.That(closeBody, Does.Contain("WorldMapController.UiId"), "CloseInteractDialog must close WorldMapController.UiId");
        Assert.That(closeBody, Does.Contain("worldMapSide.Close()"), "CloseInteractDialog must close worldMapSide");
    }

    sealed class MissionRecords : IQuestState
    {
        public readonly Dictionary<int, Ms2.Quest.QuestRecord> Map = new();
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => Map.Values.OrderBy(r => r.Id).ToList();
        public Ms2.Quest.QuestRecord Get(int questId) => Map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 60;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    /// <summary>
    /// FUN_141b5f740 (uiworldmapdialog.cpp:2151-2184), every tile of the world map: a field with field mission quests
    /// (GetQuestIdsByMap on the tile's field) carries "fieldMission" {total, clear, tooltip} and "missionMode" (m_210), the
    /// data the tile's setFieldMission draws the exploration stars from when "Show" is on; a field without one carries
    /// neither. Cleared = rewarded or complete; the tooltip is the quests' condition texts, one quest per line.
    /// </summary>
    [Test]
    [GameData]
    public void EveryTileWithFieldMissionsCarriesTheirProgress()
    {
        var p = Packs();
        var missions = FieldMissions.Load(p, new Ms2.Formats.World.GameStrings(p, "en").Languages, LobbyFeatures.LocaleOf(p), f => LobbyFeatures.IsEnabled(p, f));
        var state = new MissionRecords();
        var (_, c, _, _, _) = OpenMap(w => { w.Missions = missions; w.MissionState = state; });
        var tiles = tableBySet.Value.Worlds.Values.SelectMany(l => l).Where(t => t.FieldId != 0).ToList();
        int with = 0, checkedClear = 0;
        foreach (var t in tiles)
        {
            var o = c.TileObject(t);
            if (o == null) continue;
            var ids = missions.QuestIds((int)t.FieldId);
            if (ids.Count == 0)
            {
                Assert.That(o.ContainsKey("fieldMission") || o.ContainsKey("missionMode"), Is.False, $"field {t.FieldId} has no missions");
                continue;
            }
            with++;
            var fm = (Dictionary<string, object>)o["fieldMission"];
            Assert.That(fm["total"], Is.EqualTo((uint)ids.Count), $"field {t.FieldId} total");
            Assert.That(fm["clear"], Is.EqualTo(0), $"field {t.FieldId} nothing cleared without records");
            Assert.That(((string)fm["tooltip"]).Split('\n').Length, Is.EqualTo(ids.Count), $"field {t.FieldId} one tooltip line per quest");
            Assert.That(o["missionMode"], Is.EqualTo(0));
            if (checkedClear < 5)
            {
                // a rewarded quest and a complete one count; an accepted one does not
                state.Map.Clear();
                state.Map[ids[0]] = new Ms2.Quest.QuestRecord(ids[0], 2, 0, 0, 0, false, false);
                if (ids.Count > 1) state.Map[ids[1]] = new Ms2.Quest.QuestRecord(ids[1], 1, 0, 0, 0, true, false);
                if (ids.Count > 2) state.Map[ids[2]] = new Ms2.Quest.QuestRecord(ids[2], 1, 0, 0, 0, false, false);
                Assert.That(((Dictionary<string, object>)c.TileObject(t)["fieldMission"])["clear"], Is.EqualTo(Math.Min(ids.Count, 2)), $"field {t.FieldId} cleared");
                state.Map.Clear();
                checkedClear++;
            }
        }
        TestContext.WriteLine($"tiles {tiles.Count}, with field missions {with}");
        Assert.That(with, Is.GreaterThan(0), "the data has fields with field missions");

        // the "Show" toggle (onCllckFieldMission, :732-741) sets m_210, which the tiles built after it carry
        var shown = tiles.First(t => missions.QuestIds((int)t.FieldId).Count > 0 && c.TileObject(t) != null);
        c.OnCallback("onCllckFieldMission", new object[] { shown.FieldId, true });
        Assert.That(c.TileObject(shown)["missionMode"], Is.EqualTo(1));
    }
}
