using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The report dialog's C++ side (UIReportDialog, uireportdialog.cpp): the onReport refusals and confirmation, the send
/// after yes, the block of a reported character, OnCancel. Needs MS2_DATA: the movie loads and gets SetMode.</summary>
[DataFixture]
public class ReportDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    sealed class Rig
    {
        public ReportDialogController C;
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new();
        public List<MessageBoxData> Boxes = new();
        public int Nexts;

        public UiHost Host;
        public Player P;

        public Rig()
        {
            if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
            C = new ReportDialogController { Common = id => "t" + id, Send = Sent.Add, ShowBox = Boxes.Add, NextBox = () => Nexts++ };
            C.SystemNotice += Notices.Add;
            C.SetCharacterTarget(42, "Bad");
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            P = p;
            Host = new UiHost(p, C, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        /// <summary>The close runs the movie's tween (SetTweenEnabled(1), uireportdialog.cpp:71): tick until it ends.</summary>
        public bool Closed()
        {
            for (int i = 0; i < 300 && !C.IsClosed; i++) P.Tick();
            return C.IsClosed;
        }

        public bool Report(string method, int mode, string text, bool a = true, bool b = false)
            => C.OnCallback("onReport", new object[] { method, mode, text, a, b, false, false, false });
    }

    [Test, GameData]
    public void NoCategoryAndNoTextRefuseWithTheirNotice()
    {
        var r = new Rig();
        r.Report("OnSelectCharacter", 1, "x", a: false);
        r.Report("OnSelectCharacter", 1, "", a: true);
        Assert.That(r.Notices, Is.EqualTo(new[] { "t" + 0x8a5, "t" + 0x8a4 }));
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Sent, Is.Empty);
    }

    [Test, GameData]
    public void ReportAsksFirstAndSendsOnlyAfterYes()
    {
        var r = new Rig();
        Assert.That(r.Report("OnSelectCharacter", 1, "spam", a: true, b: true), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        r.C.OnMessageBox(null, 0, "report");
        Assert.That(r.Nexts, Is.EqualTo(1));
        var p = r.Sent.OfType<ReportRequest>().Single();
        Assert.That((p.Kind, p.Target, p.Text, p.Flags), Is.EqualTo((ReportKind.Character, "Bad", "spam", 3)));
        Assert.That(r.Sent.OfType<BuddyRequest>(), Is.Empty, "report alone does not block");
        Assert.That(r.Closed(), Is.True);
    }

    [Test, GameData]
    public void ReportAndBanBlocksTheCharacterAfterTheSend()
    {
        var r = new Rig();
        r.Report("OnSelectCharacter", 2, "spam");
        r.C.OnMessageBox(null, 0, "reportAndBan");
        Assert.That(r.Sent.First(), Is.InstanceOf<ReportRequest>());
        Assert.That(r.Sent.Skip(1).Single(), Is.EqualTo(BuddyRequest.Block(0, "Bad", "t" + 0x8af)));
    }

    [Test, GameData]
    public void NoLeavesTheDialogOpenAndSendsNothing()
    {
        var r = new Rig();
        r.Report("OnSelectCharacter", 1, "spam");
        r.C.OnMessageBox(null, 1, "report");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.IsClosed, Is.False);
    }

    [Test, GameData]
    public void AnUnknownMethodShowsTheFailureBoxAndStaysOpen()
    {
        var r = new Rig();
        r.Report("OnSelectNothing", 1, "spam");
        r.C.OnMessageBox(null, 0, "report");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes, Has.Count.EqualTo(2), "the ask and the 0x8ac failure box");
        Assert.That(r.C.IsClosed, Is.False);
    }

    [Test, GameData]
    public void OnCancelCloses()
    {
        var r = new Rig();
        Assert.That(r.C.OnCallback("OnCancel", Array.Empty<object>()), Is.True);
        Assert.That(r.Closed(), Is.True);
    }

    [Test, GameData]
    public void ModeNamesFollowTheTargetKind()
    {
        var c = new ReportDialogController();
        c.SetCharacterTarget(1, "A"); Assert.That(c.Mode, Is.EqualTo("OnSelectCharacter"));
        c.SetPetTarget("A", "Rex"); Assert.That(c.Mode, Is.EqualTo("OnSelectPet"));
    }

    [Test]
    public void ApplyReportDispatchesAllNonCharacterCases()
    {
        var c = new ReportDialogController();

        // Case 1: chat line (ms2clientplatformbase.cpp:377)
        Assert.That(c.ApplyReport(UserReportData.Chat("Spammer", "[Normal] buy gold")), Is.True);
        Assert.That(c.Mode, Is.EqualTo("OnSelectChatting"));
        var p1 = c.Build("OnSelectChatting", 1, "spam");
        Assert.That((p1.Kind, p1.Target, p1.Chat), Is.EqualTo((ReportKind.Chatting, "Spammer", "[Normal] buy gold")));

        // Case 2: wall poster (ms2clientplatformbase.cpp:380)
        Assert.That(c.ApplyReport(UserReportData.WallPoster(901, 5, "ugc/banner.png", "PosterOwner")), Is.True);
        Assert.That(c.Mode, Is.EqualTo("OnSelectWallPoster"));
        var p2 = c.Build("OnSelectWallPoster", 2, "bad image");
        Assert.That((p2.Kind, p2.Target, p2.Id, p2.Url), Is.EqualTo((ReportKind.WallPoster, "PosterOwner", 901L, "ugc/banner.png")));

        // Case 3: design item (ms2clientplatformbase.cpp:383)
        Assert.That(c.ApplyReport(UserReportData.DesignItem(new MeratKey(0, 10), 7002, "Shirt", "Designer")), Is.True);
        Assert.That(c.Mode, Is.EqualTo("OnSelectDesignItem"));
        var p3 = c.Build("OnSelectDesignItem", 4, "copyright");
        Assert.That((p3.Kind, p3.Target, p3.Id), Is.EqualTo((ReportKind.DesignItem, "Designer", 7002L)));

        // Case 4: home / real estate (ms2clientplatformbase.cpp:387)
        Assert.That(c.ApplyReport(UserReportData.RealEstate(333, "HomeName", 2000001, 12)), Is.True);
        Assert.That(c.Mode, Is.EqualTo("OnSelectRealStatePage"));
        var p4 = c.Build("OnSelectRealStateItem", 8, "inappropriate");
        Assert.That((p4.Kind, p4.Target, p4.Id, p4.PageArg1, p4.PageArg2),
            Is.EqualTo((ReportKind.RealEstate, "HomeName", 333L, 2000001, 12)));

        // Case 7: pet (ms2clientplatformbase.cpp:390)
        Assert.That(c.ApplyReport(UserReportData.Pet("Owner", "BadPetName")), Is.True);
        Assert.That(c.Mode, Is.EqualTo("OnSelectPet"));
        var p7 = c.Build("OnSelectPet", 1, "bad name");
        Assert.That((p7.Kind, p7.Target, p7.Pet), Is.EqualTo((ReportKind.Pet, "Owner", "BadPetName")));

        // Unsupported case 8 / unknown returns false
        Assert.That(c.ApplyReport(new UserReportData(8, "X")), Is.False);
        Assert.That(c.ApplyReport(null), Is.False);

        // ReportProduct self-report refusal (uimeratmarketcommon.cpp:1233)
        Assert.That(UserReportData.TryDesignItem("Hero", new MeratKey(0, 1), 1, "Hat", "hero", out var selfRep), Is.False);
        Assert.That(selfRep, Is.Null);
        Assert.That(UserReportData.TryDesignItem("Hero", new MeratKey(0, 1), 1, "Hat", "Other", out var otherRep), Is.True);
        Assert.That((otherRep.Type, otherRep.ProductKey, otherRep.Id, otherRep.Extra, otherRep.Target), Is.EqualTo((3, new MeratKey(0, 1), 1L, "Hat", "Other")));
    }

    [Test, GameData]
    public void PopupMenuReportUserCoversChatAndPet()
    {
        if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        model.Player.Name = "Me";
        var popup = new PopupMenuController { SelfCharacterId = 1, WorldToMovie = _ => (10f, 20f) };
        var (_, p) = src.Open(popup.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, popup, model);
        Assert.That(host.Load(), Is.True);

        // Case 1 via chat popup (MenuKind 4) + MessengerController.GetUserData("menu") + FormatReportHistory
        var browser = new MessengerBrowser { Model = model, ServerTime = () => 200 };
        browser.ReportLine("Chatter", "<font>hi there</font>", 1);
        browser.ServerTime = () => 300;
        browser.OpenUserMenu = (x, y, acc, cid, name, hist) => popup.OpenForChatUser(x, y, acc, cid, name, hist, model.Player);
        var win = new MessengerController(null, "w", true, browser);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, model);
        win.GetUserData("menu", new object[] { "Me", "1", "1", 5.0, 6.0 });
        Assert.That(popup.IsClosed, Is.True, "clicking own name in chat does not open menu");
        win.GetUserData("menu", new object[] { "Chatter", "9", "10", 5.0, 6.0 });
        Assert.That(popup.IsClosed, Is.False);
        var chatRep = popup.BuildReport();
        Assert.That((chatRep.Type, chatRep.Target), Is.EqualTo((UserReportData.TypeChat, "Chatter")));
        Assert.That(chatRep.Extra, Does.Contain("[Normal][Chatter] hi there"));

        // Case 1 via group chat popup (MenuKind 6)
        popup.OpenForGroupMember(1, 2, 9, 10, "GroupUser", "group line", model.Player);
        var groupRep = popup.BuildReport();
        Assert.That((groupRep.Type, groupRep.Target, groupRep.Extra), Is.EqualTo((UserReportData.TypeChat, "GroupUser", "group line")));

        // Case 7 via field pet popup (MenuKind 0xf)
        popup.OpenOnFieldPet(55, false, new PopupMenuTarget { Name = "Fluffy" }, new PopupPetInfo(20, 21, "PetOwner", 999));
        var petRep = popup.BuildReport();
        Assert.That((petRep.Type, petRep.Target, petRep.Extra), Is.EqualTo((UserReportData.TypePet, "PetOwner", "Fluffy")));
    }

    [Test]
    public void MarketOnClickReportParsesFourStringArgs()
    {
        var meratCalls = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var merat = new MeratMarketDialogController { PlayerName = () => "Hero", Report = (key, id, item, seller) => meratCalls.Add((key, id, item, seller)) };
        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_10", "7002", "Villa", "Architect" }), Is.True);
        Assert.That(meratCalls, Is.EqualTo(new[] { (new MeratKey(0, 10), 7002L, "Villa", "Architect") }), "args[0] is the product key");
        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_10", "7002" }), Is.True);
        Assert.That(meratCalls, Has.Count.EqualTo(1));

        var bpCalls = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var bp = new BlueprintMarketDialogController { PlayerName = () => "Hero", Report = (key, id, item, seller) => bpCalls.Add((key, id, item, seller)) };
        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_10", "7002", "Villa", "Architect" }), Is.True);
        Assert.That(bpCalls, Is.EqualTo(new[] { (new MeratKey(0, 10), 7002L, "Villa", "Architect") }));
        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_10", "7002" }), Is.True);
        Assert.That(bpCalls, Has.Count.EqualTo(1));
    }
}
