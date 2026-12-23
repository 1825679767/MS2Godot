using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Minimap UI callbacks (UIMinimapDialog::vfunc_28, uiminimapentity.cpp:1235-1302) and non-NPC minimap mark tooltips
/// (UIMinimapEntity::OnUserFunction / BuildTooltip / GetText, uiminimapentity.cpp:490-559, :718, :943-951, :991-995, :1062-1066).
/// </summary>
[DataFixture]
public sealed class MinimapCallbacksAndTooltipsTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static readonly MinimapInfo View = new()
    {
        FrLeft = -5000, FrRight = 5000, FrBottom = -5000, FrTop = 5000,
        ScrLeft = 0, ScrRight = 1024, ScrBottom = 1024, ScrTop = 0,
        ImgLeft = 0, ImgRight = 1024, ImgTop = 0, ImgBottom = 1024,
    };

    /// <summary>RefreshQuestIconChecks (@0x141a3add0, uiminimapentity.cpp:2100-2124): the quest log's display settings show and
    /// hide the full map's three quest layers.</summary>
    [Test]
    [GameData]
    public void TheQuestDisplaySettingsSwitchTheQuestLayers()
    {
        var c = new MinimapController();
        var (host, _) = OpenMinimap(c);
        for (int i = 0; i < 5; i++) host.Player.Tick();
        object full = host.Child("m_maxPanel") ?? host.Child("m_maxpanel");
        Assert.That(full, Is.Not.Null);
        (bool, bool, bool) Layers()
        {
            bool On(string layer) => Rt.ToBoolean(host.Invoke(full, "getLayerVisibleState", layer));
            return (On("quest_epic"), On("quest_world"), On("quest_repeat"));
        }
        foreach (var want in new[] { (false, true, false), (true, false, true), (false, false, false), (true, true, true) })
        {
            var etc = new Ms2.Formats.Options.GameOption.Etc();
            (etc.DisplayEpicQuest, etc.DisplayWorldQuestV2, etc.DisplayRepeatQuest) = want;
            c.RefreshQuestIconChecks(etc);
            Assert.That(Layers(), Is.EqualTo(want));
        }
    }

    /// <summary>A settings import with other quest display settings: the quest layers take the imported ones, and an npc whose
    /// mark the old ones showed is read again without waiting for a quest event.</summary>
    [Test]
    [GameData]
    public void AnImportSwitchesTheQuestLayersAndReadsTheNpcsAgain()
    {
        var etc = new Ms2.Formats.Options.GameOption.Etc { DisplayWorldQuestV2 = false };
        var epic = new NpcQuestMarks.Minimap(new NpcQuestMarks.Mark(0, 100, 0), "quest_epic", "quest_epic", "ablenow", "can start");
        int reads = 0;
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = View, QuestDisplay = () => etc,
            NpcQuest = _ => { reads++; return etc.DisplayEpicQuest ? epic : NpcQuestMarks.Minimap.None; },
        };
        var (host, _) = OpenMinimap(c);
        for (int i = 0; i < 5; i++) host.Player.Tick();
        object full = host.Child("m_maxPanel") ?? host.Child("m_maxpanel");
        bool On(string layer) => Rt.ToBoolean(host.Invoke(full, "getLayerVisibleState", layer));
        c.RefreshQuestIconChecks(etc);
        Assert.That((On("quest_epic"), On("quest_world"), On("quest_repeat")), Is.EqualTo((true, false, true)));
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        c.AddNpc(new MinimapController.Npc { ObjectId = 5, Row = new NpcRow { Id = 11000004, Friendly = 2 }, Position = () => default });
        var npc = c.Npcs[0];
        ulong now = 1000;
        void Round() { for (int i = 0; i < 4; i++) { c.Process(now); now += 60; } }
        Round();
        Assert.That(npc.Icon, Is.EqualTo("quest"));
        int before = reads;
        Round();
        Assert.That(reads, Is.EqualTo(before), "nothing changed: no new read");

        etc = new Ms2.Formats.Options.GameOption.Etc { DisplayEpicQuest = false };
        c.ReloadAfterImport();
        Assert.That((On("quest_epic"), On("quest_world"), On("quest_repeat")), Is.EqualTo((false, true, true)));
        Round();
        Assert.That(reads, Is.EqualTo(before + 1), "the npc's quest state is read again");
        Assert.That(npc.Icon, Is.Not.EqualTo("quest"));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    static (UiHost Host, UiModel Model) OpenMinimap(MinimapController c)
    {
        if (packsBySet.Value == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            srcBySet.Value = TestData.Movies(p);
            packsBySet.Value = p;
        }
        var model = new UiModel(GameTables.Shared(packsBySet.Value, "en"))
        {
            FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packsBySet.Value, f),
        };
        var (_, player) = srcBySet.Value.Open(c.Movie, r => r.Budget = 200_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True);
        return (host, model);
    }

    [Test]
    [GameData]
    public void MinimapCallbacksDispatchToggleModeCheckIconMorePlayersPopupMenuAndReport()
    {
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
        };
        bool? toggled = null;
        string checkedLayer = null;
        bool? checkedVal = null;
        int morePlayers = 0;
        (float X, float Y, long Id)? popup = null;
        int reportCalls = 0;
        bool reportResult = true;

        c.ToggleModeChanged += v => toggled = v;
        c.IconFilterChanged += (layer, on) => { checkedLayer = layer; checkedVal = on; };
        c.MorePlayers += () => morePlayers++;
        c.PopupMenu += (x, y, id) => popup = (x, y, id);
        c.Report = () => { reportCalls++; return reportResult; };

        OpenMinimap(c);

        // OnToggleMode (uiminimapentity.cpp:1239-1245 -> vfunc_63)
        Assert.That(c.Minimize, Is.False);
        Assert.That(c.OnCallback("OnToggleMode", new object[] { true }), Is.True);
        Assert.That(c.Minimize, Is.True);
        Assert.That(toggled, Is.True);
        Assert.That(c.OnCallback("OnToggleMode", new object[] { false }), Is.True);
        Assert.That(c.Minimize, Is.False);

        // OnCheckIcon (uiminimapentity.cpp:1264-1273 -> m_showAttrs lookup)
        Assert.That(c.IconFilterState("shop"), Is.EqualTo(1));
        Assert.That(c.IconFilterState("friendly"), Is.EqualTo(0));
        Assert.That(c.OnCallback("OnCheckIcon", new object[] { "friendly", true }), Is.True);
        Assert.That(c.IconFilterState("friendly"), Is.EqualTo(1));
        Assert.That(checkedLayer, Is.EqualTo("friendly"));
        Assert.That(checkedVal, Is.True);
        Assert.That(c.OnCallback("OnCheckIcon", new object[] { "unknown_layer", true }), Is.True);
        Assert.That(c.IconFilterState("unknown_layer"), Is.EqualTo(-1));

        // OnMorePlayers (uiminimapentity.cpp:1256-1263)
        Assert.That(c.OnCallback("OnMorePlayers", Array.Empty<object>()), Is.True);
        Assert.That(morePlayers, Is.EqualTo(1));

        // OnPopupMenu (uiminimapentity.cpp:1282-1292)
        Assert.That(c.OnCallback("OnPopupMenu", new object[] { 123.5, 456.25, "9876543210" }), Is.True);
        Assert.That(popup, Is.EqualTo((123.5f, 456.25f, 9876543210L)));
        popup = null;
        c.PopupDisabled = true;
        Assert.That(c.OnCallback("OnPopupMenu", new object[] { 10.0, 20.0, "9876543210" }), Is.True);
        Assert.That(popup, Is.Null, "m_1fa suppresses OnPopupMenu");

        // OnReport (uiminimapentity.cpp:1301-1302 -> OnReport() return value)
        Assert.That(c.OnCallback("OnReport", Array.Empty<object>()), Is.True);
        Assert.That(reportCalls, Is.EqualTo(1));
        reportResult = false;
        Assert.That(c.OnCallback("OnReport", Array.Empty<object>()), Is.False);
        Assert.That(reportCalls, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void NonNpcMarksPingsAndOtherPlayersAnswerTooltipCallback()
    {
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            PingAllowed = true,
            CharacterName = id => id == 42 ? "Scout" : "",
        };

        uint clickedRoom = 0;
        c.OpenDungeonOrRoomDialog = id => { clickedRoom = id; return true; };

        var portal = new MinimapController.Mark
        {
            Entity = new MinimapIcons.Entity("dungeon", "", "portal", "TriaGate", true, false),
            Position = () => new Vec3(100, 100, 0),
            HasPortal = true,
            PortalType = 8,
            PortalId = 77,
        };
        var normalTaxi = new MinimapController.Mark
        {
            Entity = MinimapIcons.Taxi(true, false),
            Position = () => new Vec3(200, 100, 0),
            IsTaxi = true,
            IsBestTaxi = false,
            GroupType = 2,
        };
        var bestTaxi = new MinimapController.Mark
        {
            Entity = MinimapIcons.Taxi(true, true),
            Position = () => new Vec3(300, 100, 0),
            IsTaxi = true,
            IsBestTaxi = true,
            GroupType = 2,
        };
        var mapObj = new MinimapController.Mark
        {
            Entity = MinimapIcons.MapObject("portal"),
            Position = () => new Vec3(400, 100, 0),
            TooltipText = "LandmarkSign",
            GroupType = 8,
        };
        var triggerNoTip = new MinimapController.Mark
        {
            Entity = MinimapIcons.TriggerObject("portal", true),
            Position = () => new Vec3(500, 100, 0),
            IsTrigger = true,
            TriggerId = 1,
            GroupType = 7,
        };
        c.Marks.AddRange(new[] { portal, normalTaxi, bestTaxi, mapObj, triggerNoTip });

        var other = new MinimapController.OtherPlayer
        {
            ObjectId = 10,
            CharacterId = 55,
            Name = "AllyPlayer",
            Position = () => new Vec3(150, 150, 0),
        };
        c.AddOtherPlayer(other);

        var (host, model) = OpenMinimap(c);
        var flat = new FlatLibrary(packsBySet.Value).Get("MS2Minimap");
        Assert.That(flat?.Props.ContainsKey("MinimapIconToolTip"), Is.True, "MS2Minimap.flat declares MinimapIconToolTip");
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);

        // Portal mark: tooltip returns destination label AND click still opens dungeon room
        Assert.That(portal.UserFunction, Is.Not.Null);
        var portalTip = portal.UserFunction(new object[] { "tooltip" }) as AsObject;
        Assert.That(portalTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(portalTip, "text")), Is.EqualTo(ClientFormat.Format(model.Tables.Common("s_minimap_tooltip_portal"), "TriaGate")));
        portal.UserFunction(new object[] { "click" });
        Assert.That(clickedRoom, Is.EqualTo(77u));

        // Normal & Best Taxi marks: s_word_taxistation / s_word_besttaxistation
        var taxiTip = normalTaxi.UserFunction(new object[] { "tooltip" }) as AsObject;
        Assert.That(taxiTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(taxiTip, "text")), Is.EqualTo(model.Tables.Common("s_word_taxistation")));

        var bestTip = bestTaxi.UserFunction(new object[] { "tooltip" }) as AsObject;
        Assert.That(bestTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(bestTip, "text")), Is.EqualTo(model.Tables.Common("s_word_besttaxistation")));

        // Map object mark: explicit tooltip text
        var objTip = mapObj.UserFunction(new object[] { "tooltip" }) as AsObject;
        Assert.That(objTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(objTip, "text")), Is.EqualTo("LandmarkSign"));

        // Trigger mark with empty text: BuildTooltip returns null (uiminimapentity.cpp:513-517)
        Assert.That(triggerNoTip.UserFunction(new object[] { "tooltip" }), Is.Null);

        // Other player proxy: tooltip returns player name
        Assert.That(other.UserFunction, Is.Not.Null);
        var otherTip = other.UserFunction(new object[] { "tooltip" }) as AsObject;
        Assert.That(otherTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(otherTip, "text")), Is.EqualTo("AllyPlayer"));

        // Ping entity: tooltip returns sender name (UIMinimapEntityPing::GetText, :1062-1066)
        c.AddPing(42, 0, new Vec3(50, 50, 0));
        var pingFn = c.PingUserFunction(42);
        Assert.That(pingFn, Is.Not.Null);
        var pingTip = pingFn(new object[] { "tooltip" }) as AsObject;
        Assert.That(pingTip, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(pingTip, "text")), Is.EqualTo("Scout"));
    }

    [Test]
    [GameData]
    public void MinimapReportVisibleAndOnReportOpensRealEstateReportDialog()
    {
        // BuildUIData (uiminimapentity.cpp:3467-3470) & OnReport (uicommon.cpp:310-328): owner != 0 && owner != ownAccountId
        Assert.That(MinimapController.IsPlotReportable(0, 100), Is.False);
        Assert.That(MinimapController.IsPlotReportable(100, 100), Is.False);
        Assert.That(MinimapController.IsPlotReportable(200, 100), Is.True);

        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        ReportDialogController opened = null;
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds",
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            ReportVisible = false,
        };
        var (host, model) = OpenMinimap(c);
        c.Report = () =>
        {
            if (!MinimapController.IsPlotReportable(200, 100)) return false;
            var r = new ReportDialogController
            {
                Common = id => "t" + id,
                Send = sent.Add,
                ShowBox = boxes.Add,
                NextBox = () => { },
            };
            r.SetRealEstateTarget(200, "NeighborPlot", 0, 0);
            var (_, rp) = srcBySet.Value.Open(r.Movie, rt => rt.Budget = 20_000_000);
            rp.StageW = 1280; rp.StageH = 720;
            rp.Translate = k => k.TrimStart('$');
            var rhost = new UiHost(rp, r, model);
            Assert.That(rhost.Load(), Is.True);
            opened = r;
            return true;
        };

        // ReportVisible starts false and flips to true on SetReportVisible (late UgcMapHomeSet update)
        var reportBtn = host.Child("m_report") as AsDisplayObject;
        Assert.That(reportBtn, Is.Not.Null, "uiminimapdialog has m_report button");
        Assert.That(c.ReportVisible, Is.False);
        Assert.That(reportBtn.IsVisible, Is.False, "m_report hidden when ReportVisible is false");
        c.SetReportVisible(true);
        Assert.That(c.ReportVisible, Is.True);
        Assert.That(reportBtn.IsVisible, Is.True, "m_report visible after SetReportVisible(true)");

        // Clicking OnReport opens UIReportDialog targeting the real estate plot and sends ReportKind.RealEstate
        Assert.That(c.OnCallback("OnReport", Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.Not.Null);
        Assert.That(opened.Mode, Is.EqualTo("OnSelectRealStatePage"));
        Assert.That(opened.OnCallback("onReport", new object[] { "OnSelectRealStateItem", 1, "bad plot", true, false, false, false, false }), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1));
        opened.OnMessageBox(null, 0, "report");
        var req = sent.OfType<ReportRequest>().Single();
        Assert.That((req.Kind, req.Target, req.Id, req.PageArg1, req.PageArg2), Is.EqualTo((ReportKind.RealEstate, "NeighborPlot", 200L, 0, 0)));
    }

    /// <summary>UIMinimapDialog::vfunc_28 (@0x141a366d0, uiminimapentity.cpp:1239-1315) compares every callback name
    /// case-insensitively (_stricmp), and clicking uiminimapdialog.m_report dispatches OnReport to open uireportdialog.</summary>
    [Test]
    [GameData]
    public void MinimapCallbacksMatchCaseInsensitivelyAndClickReportButton()
    {
        var c = new MinimapController
        {
            ImageName = null,
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
            ReportVisible = false,
            ChangeChannel = _ => true,
        };
        var (host, _) = OpenMinimap(c);
        for (int i = 0; i < 5; i++) host.Player.Tick();

        int worldMaps = 0, morePlayers = 0, reports = 0, toggles = 0, checks = 0, popups = 0;
        c.WorldMap += () => worldMaps++;
        c.MorePlayers += () => morePlayers++;
        c.Report = () => { reports++; return true; };
        c.ToggleModeChanged += _ => toggles++;
        c.IconFilterChanged += (_, _) => checks++;
        c.PopupMenu += (_, _, _) => popups++;

        // Sweep all 11 UIMinimapDialog::vfunc_28 callback names with alternate casing (matching _stricmp)
        Assert.That(c.OnCallback("ONFIELDLOADCOMPLETE", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onupdatecenter", new object[] { 10.0, 20.0, 1.5 }), Is.True);
        Assert.That(c.OnCallback("onchangemode", new object[] { true }), Is.True);
        Assert.That(c.FullMap, Is.True);
        Assert.That(c.OnCallback("onwheelstepchange", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onworldmap", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onchangechannel", new object[] { 2 }), Is.True);
        Assert.That(c.OnCallback("ontogglemode", new object[] { true }), Is.True);
        Assert.That(c.OnCallback("oncheckicon", new object[] { "shop", false }), Is.True);
        Assert.That(c.OnCallback("onmoreplayers", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onpopupmenu", new object[] { 1.0, 2.0, "42" }), Is.True);
        Assert.That(c.OnCallback("onreport", Array.Empty<object>()), Is.True);
        Assert.That((worldMaps, morePlayers, reports, toggles, checks, popups), Is.EqualTo((1, 1, 1, 1, 1, 1)));

        // Real mouse click on m_report after late SetReportVisible(true)
        c.SetReportVisible(true);
        for (int i = 0; i < 5; i++) host.Player.Tick();
        var reportBtn = host.Child("m_report") as AsDisplayObject;
        Assert.That(reportBtn, Is.Not.Null);
        Assert.That(reportBtn.IsVisible, Is.True);
        var rb = reportBtn.GetBounds(null);
        double cx = rb.X + rb.W * 0.5, cy = rb.Y + rb.H * 0.5;
        Assert.That(host.Player.HitTestShapes(cx, cy), Is.True);
        host.Player.Click(cx, cy);
        for (int i = 0; i < 3; i++) host.Player.Tick();
        Assert.That(reports, Is.EqualTo(2));
        Assert.That(host.Unhandled, Is.Empty);
    }

    /// <summary>UIMinimapDialog::OnLoadComplete (@0x141a35bf0, uiminimapentity.cpp:1107-1110): in a home field
    /// (FUN_1418fd2f0, mapType 3), the minimap closes itself immediately so UIHomeInfoDialog owns the top-right slot.</summary>
    [Test]
    [GameData]
    public void MinimapClosesItselfInHomeField()
    {
        var c = new MinimapController
        {
            ImageName = null,
            InHomeField = true,
            LocalPlayer = () => (default, 0f, false),
            Viewport = View,
        };
        int unloaded = 0;
        c.Unloaded += () => unloaded++;
        var (host, _) = OpenMinimap(c);
        Assert.That(c.IsClosed, Is.True);
        Assert.That(unloaded, Is.EqualTo(1));
        Assert.That(host.Unhandled, Is.Empty);
    }
}
