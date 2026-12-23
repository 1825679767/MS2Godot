using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2.Ui.Skills;
using NUnit.Framework;
using static Ms2.Ui.Tests.StreamerModeSwitchTests;
using static Ms2.Ui.Tests.StreamerRig;

namespace Ms2.Ui.Tests;

/// <summary>Every window that keeps a player's name on screen draws it again when the mode is switched while it is open.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeOpenWindowTests
{
    const long Now = 1_700_000_000;

    /// <summary>The texts of the movie that hold one of the names, or its label.</summary>
    static List<string> NamesDrawn(UiHost h, UiModel m)
    {
        var players = new[] { Own, First, Second }.Select(n => m.StreamerNames.Label(n, n == Own, true));
        var labels = players.Concat(new[] { First, Second }.Select(n => m.StreamerNames.GroupLabel(n, true)))
            .Append(Ms2.Formats.Options.StreamerMode.GuildName(First, true)).ToArray();
        return Texts(h.Entity).Where(t => Real(t) || labels.Any(t.Contains)).ToList();
    }

    static void SwitchTexts(string what, UiController c, UiModel m, Action<bool> mode, UiHost h, params string[] names)
    {
        Tick(h);
        SwitchOpen(what, c, h, mode, () => NamesDrawn(h, m), names);
    }

    // ---- results and observers ----

    [Test, GameData]
    public void TheHideAndSeekResult()
    {
        var m = Switched(out var mode);
        var c = new HideAndSeekResultDialogController
        {
            Rows = () => new HideAndSeekResultRow[] { new(1, 10, First, 0, true, 120, false), new(2, 20, Second, 4, false, 900, true) }, Sound = _ => { },
        };
        var h = Load(c, m, ticks: 30);
        c.SetResult(3, 0, 0, 5);
        SwitchTexts("hide and seek", c, m, mode, h, First, Second);
    }

    [Test, GameData]
    public void TheDuelBarOfAnNpc()
    {
        var m = Switched(out var mode);
        var c = new NpcDuelHpBarController
        {
            NowMs = () => 1000, LocalPlayer = () => new NpcDuelHpBarController.Player(Own, 100, "", 400, 800),
            FindNpc = id => id == 77 ? new NpcDuelHpBarController.Npc(21000003, 0, "", 37, 500, 1000) : null,
        };
        c.Apply(new TriggerDuelHpBar(true, 77, 125_000, 0), _ => { });
        SwitchTexts("npc duel", c, m, mode, Load(c, m), Own);
    }

    [Test, GameData]
    public void TheObservedPlayer()
    {
        var m = Switched(out var mode);
        var state = new ObserveDialogState();
        state.SetPlayerName(First);
        var c = new ObserveDialogController { State = state };
        var h = Load(c, m);
        SwitchOpen("observe", c, h, mode, () => new() { Rt.ToString(h.Get(h.Entity, "m_targetName")) }, First);
        c.Close();
    }

    [Test, GameData]
    public void TheObservedDuel()
    {
        var m = Switched(out var mode);
        var c = new PvPObserverDialogController
        {
            OwnCharacterId = () => 99, FindFighter = id => new ObserverFighter(id == 1 ? First : Second, 10, "", false), ServerTick = () => 0, PlayEffect = _ => 7,
            StopEffect = _ => { }, StartObserving = _ => { }, ObserveCenter = _ => { }, StopObserving = () => { }, DamageTextObserver = _ => { }, DamageTextObservedId = _ => { },
        };
        var h = Load(c, m);
        c.OnTrigger(new TriggerDialogCommand(TriggerDialogCommand.PvpObserver) { Match = new(new(1, 50, 100, 0, 0), new(2, 80, 100, 0, 0), 0) });
        SwitchTexts("duel observer", c, m, mode, h, First, Second);
    }

    [Test, GameData]
    public void TheObservedSurvivor()
    {
        var m = Switched(out var mode);
        var c = new SurvivalObserverDialogController
        {
            CommonByKey = k => k, Notice = _ => { }, SquadGame = () => false, AskExit = (_, _) => { }, Stop = () => { }, Leave = () => { }, NowMs = () => 1000,
            FieldId = () => 1, Observing = () => true,
        };
        c.OnOpen(First);
        var h = Load(c, m);
        SwitchOpen("survival observer", c, h, mode, () => new() { Rt.ToString(h.Get(h.Entity, "m_targetName")) }, First);
    }

    [Test, GameData]
    public void TheRankDuelResult()
    {
        var m = Switched(out var mode);
        var c = new PvPRankDuelResultDialogController(m.Tables) { OwnCharacterId = () => 1, ProfileUrl = _ => null, Send = _ => { }, Sound = _ => { } };
        var h = Load(c, m);
        c.SetResult(new PvpRankDuelResult(1, new PvpDuelSide(Own, 1, 3, 1520, 20, 7), new PvpDuelSide(First, 2, 1, 1480, -20, 2)));
        SwitchTexts("rank duel result", c, m, mode, h, Own, First);
    }

    [Test, GameData]
    public void TheGuildTeamResultIsDrawnAgainWithoutItsSounds()
    {
        var m = Switched(out var mode);
        var sounds = new List<string>();
        var c = new PvPGuildTeamResultDialogController { Tables = m.Tables, OwnGuildId = () => 1, GuildMarkPath = (_, _, d) => d, Sound = sounds.Add };
        c.SetGuildBattleResult(new PvpGuildBattleResult(new PvpResultGuild(First, 1, 3, 4, 5, "w/m"), new PvpResultGuild(Second, 2, 1, 6, 7, ""), 0));
        var h = Load(c, m);
        Assert.That(sounds, Is.Not.Empty);
        int played = sounds.Count;
        SwitchTexts("guild team result", c, m, mode, h, First, Second);
        Assert.That(sounds, Has.Count.EqualTo(played), "a switch plays no sound");
    }

    [Test, GameData]
    public void TheTeamResult()
    {
        var m = Switched(out var mode);
        var teams = new PvpTeamTables { FieldPc = id => id == 1 ? (Own, 10, PvpTeamTables.RedTeam) : (First, 20, PvpTeamTables.BlueTeam) };
        teams.Apply(new PvpTeamMemberRecord(1, 2, 3, 4));
        teams.Apply(new PvpTeamMemberRecord(2, 5, 6, 7));
        teams.SetScores(9, 8);
        var c = new PvPTeamResultDialogController(teams, m.Tables) { OwnCharacterId = () => 1, OwnPvpPoint = () => PvpTeamTables.RedTeam, Send = _ => { }, Sound = _ => { } };
        c.SetMyTeam();
        c.SetResult(PvpTeamTables.RedTeam, 5);
        SwitchTexts("team result", c, m, mode, Load(c, m), Own, First);
    }

    static PvpRankingList Fighters()
    {
        var list = new PvpRankingList { FieldPcName = id => id == 1 ? Own : First, OwnMode = () => 2 };
        for (int id = 1; id <= 2; id++) { list.SetScore(id, 1000 - id, id + 1, 1, 0); list.SetDamage(id, 500); }
        return list;
    }

    [Test, GameData]
    public void TheFreeForAllRanking()
    {
        var m = Switched(out var mode);
        var c = new PvPRankingDialogController(Fighters()) { OwnCharacterId = () => 1, FieldPcSubJob = _ => 10 };
        var h = Load(c, m);
        SwitchOpen("ranking", c, h, mode, () => NamesDrawn(h, m).Distinct().ToList(), 120, new[] { Own, First });   // a rank turns over: the clip keeps both sides
    }

    [Test, GameData]
    public void TheFreeForAllResult()
    {
        var m = Switched(out var mode);
        var c = new PvPResultDialogController(Fighters(), m.Tables) { OwnCharacterId = () => 1, FieldPcSubJob = _ => 10, OwnPvpMode = () => 2, Send = _ => { } };
        SwitchTexts("free for all result", c, m, mode, Load(c, m), Own, First);
    }

    [Test, GameData]
    public void TheDungeonReward()
    {
        var m = Switched(out var mode);
        var room = DungeonRewardDialogTests.RoomOf(r => r.GroupType > 0, "a dungeon room");
        m = Rebuilt(m, DungeonRewardDialogTests.Tables());
        var c = new DungeonRewardDialogController { NowMs = () => 1000, Send = _ => { } };
        c.OnPacket(DungeonRewardDialogTests.Result((int)room.Id, true, true, 61, 0, new[] { ((byte)1, 5) }, Array.Empty<(int, int, int)>(), Array.Empty<(byte, int)>(), Array.Empty<(int, int, int)>()));
        SwitchTexts("dungeon reward", c, m, mode, Load(c, m), Own);
    }

    /// <summary>The model of <see cref="Switched"/> over other tables.</summary>
    static UiModel Rebuilt(UiModel m, GameTables tables)
    {
        var model = new UiModel(tables) { HasLocalPlayer = true, StreamerMode = m.StreamerMode };
        model.Player.Name = Own;
        model.Player.SubJob = 100;
        return model;
    }

    [Test, GameData]
    public void TheClosingPhoto()
    {
        var m = Switched(out var mode);
        var w = new DungeonClosingPhotoWindow
        {
            Tables = m.Tables, NowMs = () => 10_000, FieldId = () => 2000001, LocalCharacterId = () => 1, FindPlayer = uid => new ClosingActor(uid, uid == 1 ? Own : First, 10),
            Buddies = new BuddyBook { Send = _ => { } }, Open = () => true, IsOpen = () => true, CloseWindow = () => { }, CloseWindowAtOnce = () => { }, OpenReward = () => { },
            MassivePanel = (_, _, _) => true, SystemSound = _ => { }, SystemNotice = _ => { },
        };
        w.OnClosingPhotoPacket(0, new List<ClosingPhotoEntry> { new(1, 0, 0, 5), new(2, 0, 0, 5) });
        var c = new DungeonClosingPhotoDialogController { Window = w };
        SwitchTexts("closing photo", c, m, mode, Load(c, m), Own, First);
    }

    [Test, GameData]
    public void TheArcadeBoard()
    {
        var m = Rebuilt(Switched(out var mode), new GameTables(Packs(), "en"));
        var c = new ArcadeMainDialogController { Send = _ => { }, SeasonRegion = () => 0, NowMsec = () => 1000, HasRankingUrl = () => true };
        var h = Load(c, m);
        c.OnGameButton(0);
        c.ApplyRanking(Enumerable.Range(1, 5).Select(id => (id, (IReadOnlyList<ArcadeMainDialogController.RankRow>)new[]
        {
            new ArcadeMainDialogController.RankRow(1, First, 900_000), new ArcadeMainDialogController.RankRow(2, Second, 800_000),
        })).ToList());
        var holders = ArcadeGame.Records(m.Tables, c.Games[0].Id).Select(r => r.Name).Take(8).ToArray();
        SwitchOpen("arcade", c, h, mode, () => NamesDrawn(h, m).Concat(Texts(h.Entity).Where(holders.Contains)).ToList(), holders.Append(First).Append(Second).ToArray());
    }

    // ---- homes, pets, music ----

    static readonly UgcMapTable Plots = new(new Dictionary<int, XDocument>
    {
        [2000062] = XDocument.Parse("<ugcmap><group no=\"3\" contractPrice=\"5000\" contractPriceItemCode=\"89999009\" extensionPrice=\"700\" extensionPriceItemCode=\"89999009\" " +
                                    "ugcHomeContractDate=\"30\" ugcHomeExtensionDate=\"15\" trophyID=\"0\"/></ugcmap>"),
    });

    [Test, GameData]
    public void TheOwnPlot()
    {
        var m = Switched(out var mode);
        var info = new ResponseCubeHomeInfo(7, 62000000, 2000062, 3, First, Now + 40 * 86400, 0, 1, 0);
        var c = new RealEstateDialogController
        {
            OwnInfo = () => info, Maps = () => Plots, Common = id => "c" + id, ServerTime = () => Now, CubeMessage = code => "m" + code, Meso = () => 0, Send = _ => { },
            NextBox = () => { }, ShowMessage = (_, _, _, _) => { }, ShowBox = _ => { }, ShowTerms = (_, _, _, _) => { },
        };
        c.SetGroupAndMapId(3, 2000062);
        SwitchTexts("own plot", c, m, mode, Load(c, m), First);
        c.Close();
    }

    [Test, GameData]
    public void TheOwnPlotForSale()
    {
        var m = Switched(out var mode);
        var info = new ResponseCubeHomeInfo(7, 62000000, 2000062, 3, First, Now + 5 * 86400, 0, 1, 0);
        var c = new RealEstateSellController
        {
            OwnInfo = () => info, Maps = () => Plots, PlayerName = () => Own, ServerTime = () => Now, Common = id => "c" + id, Send = _ => { }, ShowCommon = _ => { },
            ShowBox = _ => { }, NextBox = () => { }, CloseRealEstate = () => { }, OwnAccountId = () => 42,
        };
        var h = Load(c, m);
        SwitchOpen("plot for sale", c, h, mode, () => new List<string> { (string)h.GetSlot(h.Entity, "m_houseName") }, Own);   // drawn by the confirm effect
        c.Close();
    }

    [Test, GameData]
    public void TheVisitorsBook()
    {
        var m = Switched(out var mode);
        var map = new CubeMapInfo();
        map.Apply(new LoadUgcMap(2, 1, new UgcMapHome(77, First, "", 0, 4, 12, 0, 0, 0, 10, 5, 0, 0, 0, Array.Empty<(bool, byte)>(), Array.Empty<UgcMapLayout>(), Array.Empty<UgcMapLayout>())));
        var web = new WebBrowserService { Pages = new WebBrowserDialogTests.Pages() };
        web.ServerEnter("http://h:1", "", "");
        var c = new VisitorsBookDialogController { CubeMap = () => map, ExpandUrlPrefix = web.ExpandUrlPrefix, Service = web };
        SwitchTexts("visitors book", c, m, mode, Load(c, m), First);
    }

    [Test, GameData]
    public void AnotherPlayersPet()
    {
        var m = Switched(out var mode);
        var c = new OtherPetSystemDialogController();
        c.ShowPet(PetSystemDialogTests.AnotherPet(), First);
        SwitchTexts("another player's pet", c, m, mode, Load(c, m), First);
    }

    // ---- the npc's words ----

    [Test, GameData]
    public void TheOfficersWordsAreSaidAgainWithoutTheVoice()
    {
        bool on = false;
        AllianceQuestDialogTests.OpenSaying("Hello $MyPCName$!", Own, (c, h, m, voices) =>
        {
            m.StreamerMode = () => on;
            Assert.That(voices, Has.Count.EqualTo(1));
            SwitchTexts("officer", c, m, v => on = v, h, Own);
            Assert.That(voices, Has.Count.EqualTo(1), "a switch does not speak again");
        });
    }

    // ---- weddings ----

    static readonly WeddingHallTable OneHall = WeddingHallTable.Of((1, 1, new WeddingHallTable.Hall(2000001, 2000002, 100)));

    static WeddingProxyState Married(byte state) => new(1, state, Now - 86400, Now - 3 * 86400, new WeddingPartner(10, 1, Own, true), new WeddingPartner(20, 2, First, true), 0,
        "groom words", "bride words", "", "", Array.Empty<WeddingLogEntry>());

    /// <summary>The GMS2 data has no wedding texts, so there the window has no name to draw.</summary>
    [Test, GameData]
    public void TheMarriedCouple()
    {
        var m = Rebuilt(Switched(out var mode), new GameTables(Packs(), "en"));
        Assert.That(string.IsNullOrEmpty(m.Tables.Common("s_wedding_dialog_couple_name")), Is.EqualTo(DataSets.Name == "gms2"));
        if (DataSets.Name == "gms2") return;
        var c = new WeddingDialogController
        {
            ProxyOf = () => Married(2), CharacterId = 10, Quests = new QuestTable("NA", _ => true), State = new WeddingDialogTests.FakeState(Array.Empty<Ms2.Quest.QuestRecord>()),
            Now = () => Now, ShowBox = _ => { },
        };
        SwitchTexts("married couple", c, m, mode, Load(c, m), Own, First);
    }

    /// <summary>The GMS2 data has no wedding texts, so there the window has no name to draw.</summary>
    [Test, GameData]
    public void TheOpenWeddingHalls()
    {
        var m = Rebuilt(Switched(out var mode), new GameTables(Packs(), "en"));
        Assert.That(string.IsNullOrEmpty(m.Tables.Common("s_wedding_hall_list_name")), Is.EqualTo(DataSets.Name == "gms2"));
        if (DataSets.Name == "gms2") return;
        var manager = new WeddingManagerState { GmGrade = () => 99 };
        manager.OnPacket(new WeddingPacket(0x18) { Id = 11, Ticket = new WeddingHallTicket(11, 1, 1, Now + 3600, true, 5, 6, First, Second, default, 0) });
        manager.OnPacket(new WeddingPacket(0x18) { Id = 12, Ticket = new WeddingHallTicket(12, 1, 1, Now - 600, true, 5, 6, First, Second, default, 0) });
        var c = new WeddingHallListDialogController { Manager = manager, Halls = OneHall, Now = () => Now, HallName = id => "map" + id };
        var h = Load(c, m);
        SwitchOpen("wedding halls", c, h, mode, () => new[] { "m_openList", "m_progressList" }
            .SelectMany(l => Fields(h, h.Get(h.Child(l), "dataProvider"), "name")).ToList(), First, Second);
    }

    [Test, GameData]
    public void TheReservationSummary()
    {
        var m = Switched(out var mode);
        var manager = new WeddingManagerState { InvitationMaxCount = () => 70 };
        manager.OnPacket(new WeddingPacket(0x16) { Ticket = new WeddingHallTicket(9, 1, 1, Now + 7200, true, 10, 20, Own, First, default, 0) });
        manager.OnPacket(new WeddingPacket(0) { Proxy = Married(1) });
        var c = new WeddingHallReservationDialogController
        {
            Manager = manager, Halls = OneHall, Table = new WeddingTable(), Now = () => Now, CharacterId = () => 10, HallName = id => "map" + id, Send = _ => { }, Notice = _ => { },
            ShowError = _ => { }, EndTalk = () => { }, HasCoupon = _ => false, ShowBill = _ => { }, Package = 1, Mode = WeddingHallReservationDialogController.ModeCancel,
        };
        SwitchTexts("reservation", c, m, mode, Load(c, m), Own, First);
    }

    // ---- markets ----

    /// <summary>The row of an own product keeps its label once the mode is off, for the movie does not take a new seller: a report of it is
    /// still the own product's, and one of another player's names the player.</summary>
    [Test, GameData]
    public void AMarketReportAfterTheModeIsOff([Values] bool blueprints)
    {
        var m = Switched(out var mode);
        mode(true);
        var reports = new List<string>();
        UiController c;
        if (blueprints)
        {
            var b = new BlueprintMarketDialogController { Send = _ => { }, PlayerName = () => Own, Report = (key, _, _, seller) => reports.Add(key.UgcId + " " + seller) };
            Load(b, m);
            b.Tick();
            var page = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 1, Count = 2, PerPage = 8 };
            page.Products.Add(StreamerModeAnswerTests.Plan(7, First));
            page.Products.Add(StreamerModeAnswerTests.Plan(8, Own));
            b.Held.Apply(page);
            b.OnBrowse(page);
            c = b;
        }
        else
        {
            var market = new MeratMarketDialogController { OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => { }, PlayerName = () => Own, Report = (key, _, _, seller) => reports.Add(key.UgcId + " " + seller) };
            Load(market, m, ticks: 20);
            var page = new MeretMarketBrowse { Mode = 0x0b };
            page.Products.Add(StreamerModeAnswerTests.Plan(7, First));
            page.Products.Add(StreamerModeAnswerTests.Plan(8, Own));
            market.Held.Apply(page);
            c = market;
        }
        string first = m.ShownName(First), own = m.ShownName(Own);
        mode(false);
        c.OnStreamerModeChanged();
        c.OnCallback("onClickReport", new object[] { "U_7", "7", "plan7", first });
        c.OnCallback("onClickReport", new object[] { "U_8", "8", "plan8", own });
        Assert.That(reports, Is.EqualTo(new[] { "7 " + First }), "the own product is not reported");
    }

    [Test, GameData]
    public void TheSavedSellersOfTheMarket()
    {
        var m = Switched(out var mode);
        var c = new MeratMarketDialogController { OpenTab = 5, Send = _ => { }, CloseRegisterDialog = () => { }, PlayerName = () => Own };
        var h = Load(c, m, ticks: 20);
        c.OnCallback("onChangeTab", new object[] { 5 });
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x16, BookMarks = new() { new MeratBookMark(0, 5, First, ""), new MeratBookMark(0, 6, Second, "") } });
        c.UpdateSellerList();
        SwitchTexts("market", c, m, mode, h, First, Second);
    }
}
