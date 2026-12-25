using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;
using static Ms2.Ui.Tests.StreamerRig;

namespace Ms2.Ui.Tests;

/// <summary>Windows that draw a name and later get it back from the movie: the label is drawn, and what the movie hands back is answered with the
/// real name.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeAnswerTests
{
    const long Now = 1_780_000_000;

    static object[] Args(params object[] a) => a;

    // ---- home ----

    [Test, GameData]
    public void RemovingAHomeHelperByItsLabelRemovesThePlayer() => OffAndOn("home helpers", on =>
    {
        var info = new CubeMapInfo();
        info.Apply(new LoadUgcMap(2, 1, new UgcMapHome(100, "Home", "Welcome", 0, 4, 12, 0, 0, 2, 10, 5, 0, 0, 0,
            Array.Empty<(bool, byte)>(), Array.Empty<UgcMapLayout>(), Array.Empty<UgcMapLayout>())));
        info.AddHelper(10);
        info.AddHelper(30);
        var env = new HomeInfoDialogTests.Env { CubeMap = info, OwnAccount = 100, BlueprintAvailable = true };
        env.InField[10] = First;
        env.InField[30] = Second;
        var c = new HomeInfoDialogController(env) { Str = k => "<" + k + ">{0}", Common = id => id == 0x25 ? "{0}/{1}" : "c" + id.ToString("x"), ShowBox = _ => { } };
        var h = Load(c, Model(on));
        var list = h.Child("m_scrollingList", h.Child("m_homeConvenientPanel", h.Child("m_homeInfoPanel")));
        var rows = Fields(h, h.Get(list, "dataProvider"), "charName");
        Assert.That(rows, Has.Count.EqualTo(2));
        c.OnCallback("OnRemoveUser", Args(rows[1]));
        c.SetItemInfo("plan", First);
        rows.Add(Rt.ToString(h.Get(h.Child("m_creator", h.Child("m_homeInfoPanel")), "text")));
        rows.AddRange(Texts(h.Entity));
        return (rows, env.Sent.Select(Hex).ToList());
    }, First, Second);

    // ---- game ranking ----

    [Test, GameData]
    public void ARankingRowsMenuAndHomeVisitCarryTheRealName() => OffAndOn("game ranking", on =>
    {
        var answers = new List<string>();
        var model = Model(on);
        var c = new GameRankingDialogController
        {
            Tables = model.Tables, FeatureEnabled = _ => true, MemberPopup = (x, y, a, ch, n) => answers.Add($"popup {x} {y} {a} {ch} {n}"),
        };
        c.HomeVisitRequested += (account, character, name) => answers.Add($"home {account} {character} {name}");
        var h = Load(c, model);
        c.OnCallback("onSelectMainCategory", Args(c.Categories.First(x => x.Type == 2).Id));
        var page = new GameRankingPage(0x18, 1) { Total = 1 };
        page.Add(1, new UserTrophyRankItem { Rank = 1, CharacterId = 201, Name = First, Total = 500 });
        c.OnSearchDelivered(page);
        var drawn = Fields(h, h.Get(h.Child("m_items"), "dataProvider"), "cname");
        Assert.That(drawn, Has.Count.EqualTo(1));
        c.OnCallback("onRankingMemberPopupMenu", Args(10.0, 20.0, "123", "201", drawn[0]));
        c.OnCallback("onMoveHome", Args("5", "", drawn[0]));
        Assert.That(answers, Has.Count.EqualTo(2));
        Assert.That(c.Rows[0].Name, Is.EqualTo(First), "the row itself keeps the name");
        return (drawn, answers);
    }, First);

    // ---- guild battle ----

    [Test, GameData]
    public void ObservingAFighterByItsLabelObservesThePlayer() => OffAndOn("guild battle", on =>
    {
        var calls = new List<string>();
        var field = new Dictionary<long, GuildBattlePc> { [1] = new(1, First, "Quillonde Guild", 10, 500, 1000), [2] = new(2, Second, "Zephyrine Guild", 10, 500, 1000) };
        var c = new PvPGuildTeamDialogController
        {
            OwnGuildId = () => 100, OwnGuildName = () => "Quillonde Guild", OwnCharacterId = () => 9, FieldPc = id => field.GetValueOrDefault(id), ServerTick = () => 10_000,
            StartObserving = name => { calls.Add("watch " + name); return true; }, StopObservingPc = () => calls.Add("stop"), MassivePanel = (_, _, _) => true, Sound = _ => { },
            MemberPopup = (x, y, name) => calls.Add($"popup {x} {y} {name}"),
        };
        c.SetGuilds(new PvpGuildTeams(new PvpTeamGuild(100, "Quillonde Guild", ""), new PvpTeamGuild(200, "Zephyrine Guild", "")));
        var model = Model(on);
        var h = Load(c, model);
        c.ShowRound(new TeamPvpRound(2, 70_000, 0, new long[] { 1, 2 }, new TeamPvpScore(200, 1), new TeamPvpScore(100, 3)));
        Tick(h);
        string shown = model.ShownName(Second);
        c.OnCallback("onObserve", Args(shown));
        Assert.That(c.Observed, Is.EqualTo(Second));
        c.OnCallback("OnGuildMemberPopupMenu", Args(10.0, 20.0, shown));
        c.OnCallback("onObserve", Args(shown));
        Assert.That(c.Observed, Is.Empty, "the same fighter again stops");
        return (Texts(h.Entity).ToList(), calls);
    }, First, Second);

    // ---- wedding ----

    static WeddingManagerState Couple()
    {
        var m = new WeddingManagerState { InvitationMaxCount = () => 70 };
        m.OnPacket(new WeddingPacket(0x16) { Ticket = new WeddingHallTicket(9, 1, 1, Now + 7200, true, 5, 6, Own, First, default, 0) });
        m.OnPacket(new WeddingPacket(0)
        {
            Proxy = new WeddingProxyState(0, 1, 0, 0, new WeddingPartner(1, 2, Own, true), new WeddingPartner(3, 4, First, true), 0, "", "", "", "",
                Array.Empty<WeddingLogEntry>()),
        });
        return m;
    }

    [Test, GameData]
    public void AGuestPickedByLabelIsInvitedByName() => OffAndOn("wedding guests", on =>
    {
        var model = Model(on);
        var buddies = new BuddyBook();
        buddies.Apply(new BuddyMessage(1) { Entries = new[] { new BuddyInfo { Id = 1, AccountId = 51, CharacterId = 101, Name = Second, Level = 40, JobGroup = 2 } } });
        var c = new WeddingGuestDialogController { Manager = Couple(), Buddies = buddies, Send = _ => { }, Notice = _ => { }, ShowError = _ => { }, ProfileImagePath = (_, p) => p };
        var h = Load(c, model);
        c.OnCallback("onAddPage", Args("PageFriend"));
        Tick(h);
        c.OnCallback("onSelectCheckbox", Args(true, model.ShownName(Second)));
        Assert.That(c.Guests, Is.EqualTo(new[] { new WeddingGuest(1, 51, 101, Second) }));
        return (Texts(h.Entity).ToList(), c.Guests.Select(g => g.ToString()).ToList());
    });

    [Test, GameData]
    public void TheInvitationCardShowsLabelsAndInvitesTheGuests() => OffAndOn("wedding invitation", on =>
    {
        var model = Model(on);
        var m = Couple();
        var halls = WeddingHallTable.Load(Packs());
        int package = Enumerable.Range(1, 499).FirstOrDefault(p => halls.HallsOf(p).FirstOrDefault() is { Value.FieldId: > 0 });
        m.OnPacket(new WeddingPacket(0x16) { Ticket = m.OwnTicket with { PackageId = package, HallId = package == 0 ? 0 : halls.HallsOf(package).First().Key } });
        var sent = new List<string>();
        var c = new WeddingInvitationDialogController
        {
            Manager = m, Halls = halls, Now = () => Now, HallName = id => "map" + id, Send = p => sent.Add(Hex(p)), Notice = _ => { }, AskYesNo = (_, answer) => answer(0),
        };
        var h = Load(c, model);
        c.SetGuests(new[] { new WeddingGuest(1, 11, 12, First), new WeddingGuest(1, 21, 22, Second) });
        Tick(h);
        c.OnCallback("onClickSend", Args());
        Assert.That(sent, Has.Count.EqualTo(1));
        return (Texts(h.Entity).Append(c.Receiver).Append(c.Shown.Groom).Append(c.Shown.Bride).ToList(), sent);
    }, Own, First, Second);

    // ---- mail ----

    [Test, GameData]
    public void TheMailSendersMenuOpensForThePlayer() => OffAndOn("mail list", on =>
    {
        var model = Model(on);
        var b = new MailBook(MailTexts.Empty());
        MailInfo Mail(byte kind, long id, string sender) => new() { Kind = kind, Id = id, Sender = sender, Title = "title" + id, SentTime = id, ExpireTime = 100_000, Meso = new MailRange { Begin = 0 } };
        b.Apply(new MailMessage.Listed(new[] { Mail(1, 10, First), Mail(1, 11, Second) }), false, 0);
        b.Texts.CommonByKey = model.Tables.Common;
        var c = new MailListController(b) { ServerTime = () => 1000, Send = _ => { }, ShowBox = _ => { } };
        var h = Load(c, model);
        b.Apply(new MailMessage.EndList(), true, 0);
        c.Process();
        h.Set(h.Child("m_tab"), "selectedIndex", 1);   // the players' mails
        c.RefreshMailList();
        Tick(h);
        var menus = new List<string>();
        c.SenderMenuRequested += (name, x, y) => menus.Add($"{name} {x} {y}");
        c.OnCallback("onRClickMailSender", Args("10", model.ShownName(First), 50.0, 60.0));
        Assert.That(menus, Has.Count.EqualTo(1));
        return (Fields(h, h.Get(h.Child("m_list"), "dataProvider"), "sender"), menus);
    }, First, Second);

    /// <summary>A reply shows the sender's label as the receiver and in the quote; the mail that leaves has the name in both places. A receiver
    /// typed by hand, or picked from the labelled candidates, is sent as the name.</summary>
    [Test, GameData]
    public void AMailReplyGoesToThePlayerAndQuotesThePlayer() => OffAndOn("mail reply", on =>
    {
        var model = Model(on);
        var sent = new List<string>();
        var c = new MailSendDialogController
        {
            Send = p => sent.Add(Hex(p)), DateText = t => "D" + t, FormatId = (id, a) => id + ":" + string.Join("|", a), Names = () => new[] { First, Second },
        };
        c.SetReplyMail(new MailInfo { Kind = 1, Id = 5, Sender = First, Title = "Hi", Content = "How are you", SentTime = 77 });
        var h = Load(c, model);
        var drawn = Texts(h.Entity).ToList();
        var reply = c.OnSend();
        Assert.That(reply, Is.Not.Null);
        Assert.That((reply.Receiver, reply.Content.Contains(First, StringComparison.Ordinal)), Is.EqualTo((First, true)));
        c.OnMailError(0);       // answered: the next one may leave

        var input = h.Child("m_receiver");
        h.Set(input, "text", Second[..5]);
        h.Set(input, "focused", 1);
        c.UpdateCandidates();
        var candidates = Fields(h, h.Get(input, "m_candidate"), "label");
        Assert.That(candidates, Has.Count.EqualTo(1), "found by the real name");
        drawn.AddRange(candidates);
        h.Set(input, "text", candidates[0]);
        c.OnSend();
        c.OnMailError(0);
        h.Set(input, "text", Second);
        c.OnSend();
        return (drawn, sent);
    }, First, Second);

    // ---- merat market ----

    internal static MeratProduct Plan(long uid, string seller) => new()
    {
        Kind = 1, Key = new MeratKey(0, uid),
        Ugc = new MeratUgcProduct
        {
            Uid = uid, ItemId = 11000000, Price = 100, Title = "plan" + uid, SellerName = seller, User = new MeratUgcUser(0, 1, 2, "", seller),
            Blueprint = new MeratBlueprint(uid + 1000, 2, 2, 2, 0, 0, 1, 2, "bp" + uid),
        },
    };

    [Test, GameData]
    public void ABlueprintReportNamesTheSeller() => OffAndOn("blueprint market", on =>
    {
        var model = Model(on);
        var reports = new List<string>();
        var c = new BlueprintMarketDialogController { Send = _ => { }, PlayerName = () => Own, Report = (key, id, item, seller) => reports.Add($"{key} {id} {item} {seller}") };
        var h = Load(c, model);
        c.Tick();
        var browse = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 1, Count = 1, PerPage = 8 };
        browse.Products.Add(Plan(7, First));
        c.Held.Apply(browse);
        c.OnBrowse(browse);
        Tick(h);
        c.OnCallback("onClickReport", Args("U_7", "7", "plan7", model.ShownName(First)));
        Assert.That(reports, Has.Count.EqualTo(1));
        return (Texts(h.Entity).ToList(), reports);
    });

    [Test, GameData]
    public void AMarketSellersRowMenuAndReport() => OffAndOn("merat market", on =>
    {
        var model = Model(on);
        var answers = new List<string>();
        var c = new MeratMarketDialogController
        {
            OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => { }, PlayerName = () => Own,
            Report = (key, id, item, seller) => answers.Add($"{key} {id} {item} {seller}"),
            OpenSellerPopup = (x, y, id, name) => answers.Add($"popup {x} {y} {id} {name}"),
        };
        var h = Load(c, model, ticks: 20);
        c.Held.Registered += c.OnRegisterItem;
        var b = new MeretMarketBrowse { Mode = 0x0d };
        b.Products.Add(Plan(7, First));
        c.Held.Apply(b);
        var drawn = Fields(h, h.Get(h.Get(c.Page(4), "m_itemList"), "dataProvider"), "seller");
        Assert.That(drawn, Has.Count.EqualTo(1));
        drawn.Add((string)MeratMarketRows.SellerRow(new MeratBookMark(0, 5, Second, ""), "{0}", model)["name"]);
        c.OnCallback("onClickReport", Args("U_7", "7", "plan7", drawn[0]));
        Assert.That(answers, Has.Count.EqualTo(1));
        c.OnCallback("onClickReport", Args("U_7", "7", "plan7", model.ShownName(Own)));
        Assert.That(answers, Has.Count.EqualTo(1), "the own product is not reported");
        c.OnCallback("onChangeTab", Args(5));
        c.OnCallback("onRightClickSeller", Args(10.0, 20.0, "5", drawn[1]));
        Assert.That(answers, Has.Count.EqualTo(2));
        return (drawn, answers);
    }, First, Second);

    // ---- billboards and other places that only draw ----

    [Test, GameData]
    public void TheWeddingBillboardShowsLabels() => OffAndOn("wedding billboard", on =>
    {
        var c = new WeddingBillboardDialogController
        {
            Send = _ => { }, LocalName = () => Own, HallName = id => "map" + id, Attend = _ => { },
            Halls = WeddingHallTable.Of((1, 1, new WeddingHallTable.Hall(2000001, 2000002, 100))),
        };
        var h = Load(c, Model(on), ticks: 30);
        c.OnTickets(new WeddingBillboardMessage.List(new[] { new WeddingBillboardEntry(1, new WeddingHallTicket(5001, 1, 1, Now, true, 0, 0, First, Second, new WeddingHallFee(0, 0, 0, 0, 0), 0)) }));
        var rows = Fields(h, h.Get(h.Child("m_list"), "dataProvider"), "groomName", "brideName");
        Assert.That(rows, Has.Count.EqualTo(2));
        return (rows, new List<string>());
    }, First, Second);

    [Test, GameData]
    public void ABillboardsOwnerIsALabel() => OffAndOn("item billboard", on =>
    {
        var c = new ItemBillboardDialogController
        {
            Send = _ => { }, Banner = _ => { }, Notice = _ => { }, ShowBox = _ => { }, GmLevel = () => 0, JobName = j => "job" + j, LocalTime = t => DateTimeOffset.FromUnixTimeSeconds(t).DateTime,
            ProfilePath = (_, p) => p,
        };
        c.OnPacket(new ItemBillboardMessage.Info(new BillboardInfo(11, 22, "Account", First, 3, 10, "Bright title", "A long description", true, 1_700_000_000, 1_700_000_000 + 7200, 4455)));
        var h = Load(c, Model(on), ticks: 30);
        return (Texts(h.Entity).ToList(), new List<string>());
    }, First);

    [Test, GameData]
    public void APlayersNameIsALabelOnTheHpBar() => OffAndOn("hp bar", on =>
    {
        var c = new UpperHpBarController { LocalTargetId = 1 };
        var h = Load(c, Model(on));
        var a = c.Track(50);
        a.IsPc = true; a.Name = First; a.Level = 42; a.SubJob = 10; a.Hp = 700; a.MaxHp = 1000; a.PrevHp = 1000;
        c.Damaged(50, 1, 1);
        Assert.That(c.Shown, Is.EqualTo(50));
        Tick(h);
        return (Texts(h.Entity).ToList(), new List<string>());
    }, First);

    [Test, GameData]
    public void AMonstersNameStaysOnTheHpBar()
    {
        var c = new UpperHpBarController { LocalTargetId = 1 };
        var h = Load(c, Model(true));
        var a = c.Track(50);
        a.IsNpc = true; a.Name = "Stone Guard"; a.NpcClass = 4; a.Level = 42; a.Hp = 700; a.MaxHp = 1000; a.PrevHp = 1000;
        c.Damaged(50, 1, 1);
        Tick(h);
        Assert.That(Texts(h.Entity), Has.Some.Contains("Stone Guard"));
    }

    /// <summary>A player on a mount that shows its own name has the mount's name on the bar: no player's label, also after a switch.</summary>
    [Test, GameData]
    public void AMountsNameStaysOnTheHpBar()
    {
        var c = new UpperHpBarController { LocalTargetId = 1 };
        var h = Load(c, Model(true));
        var a = c.Track(50);
        a.IsPc = true; a.NameOfMount = true; a.Name = "Stone Horse"; a.Level = 42; a.SubJob = 10; a.Hp = 700; a.MaxHp = 1000; a.PrevHp = 1000;
        c.Damaged(50, 1, 1);
        Tick(h);
        Assert.That(Texts(h.Entity), Has.Some.Contains("Stone Horse"));
        c.OnStreamerModeChanged();
        Assert.That(Texts(h.Entity), Has.Some.Contains("Stone Horse"));
    }

    [Test, GameData]
    public void AHousesOwnerIsALabel() => OffAndOn("house mark", on =>
    {
        var c = new HouseMarkController
        {
            TickMs = () => 0, ServerTime = () => 1050, SaleWaitingTime = () => 200, PcPosition = () => new Vec3(0, 0, 1000), Project = _ => (320f, 200f), IconState = _ => (1, 0),
            SaleState = _ => (4, 1000), Address = _ => new HouseMarkController.AddressArgs(1, "Map", First, "100", "item", "Addr"), ToggleContract = _ => { }, PlaySound = _ => { },
        };
        c.Add(5, new Vec3(300, 0, 1000), true);
        var h = Load(c, Model(on));
        c.Tick();
        c.Tick();
        var drawn = new List<string>();
        h.Invoked += (_, method, args) => { if (method == "setAddress") drawn.AddRange(args.OfType<string>()); };
        h.Invoke(c.Marks[5].Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), Args("rollOver")));
        Assert.That(drawn, Is.Not.Empty);
        return (drawn, new List<string>());
    }, First);

    [Test, GameData]
    public void AWeddingsSideTalkShowsLabels() => OffAndOn("side popup", on =>
    {
        var c = new SidePopupTalkController
        {
            LoadRequested = () => { }, ReplaceObjectAndValueWords = s => s, SoundState = () => (false, 0.5f), MinimapAndQuestGuideVisible = _ => { }, PlayVoice = _ => 1,
            StopEffect = _ => { }, SystemSound = _ => { }, ServerTime = () => 1000,
        };
        Load(c, Model(on));
        c.ShowPopup(new SidePopupTalkParam(4, "", "Neirin_normal", 4000, "", "", "hello") { Extra = new[] { ("groom", First), ("bride", Second), ("weddingType", "2") } });
        return (new List<string> { Rt.ToString(c.LastPopup["groom"]), Rt.ToString(c.LastPopup["bride"]), Rt.ToString(c.LastPopup["weddingType"]) }, new List<string>());
    }, First, Second);

    [Test, GameData]
    public void AFlagsCaptionIsALabel() => OffAndOn("guild flag", on =>
    {
        var props = new Dictionary<string, LiveInteractObject>();
        foreach (int type in new[] { 1, 2, 3, 4, 5 })
        {
            var o = new LiveInteractObject
            {
                Name = "flag" + type, Kind = InteractObjectMessage.KindDisplayImage, Position = new Vec3(100, 200, 300),
                Row = new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, DisplayUrlType = type },
            };
            (o.Display.GuildName, o.Display.GuildRank, o.Display.GuildTrophy, o.Display.CharName, o.Display.CharRank) = ("Quillonde Guild", 1, 10, First, 2);
            props[o.Name] = o;
        }
        var c = new GuildFlagTooltipController { FindProp = n => props.GetValueOrDefault(n), SeasonRank = s => s / 1000, ArenaGrade = r => r / 300, Project = at => ((float)at.X, (float)at.Y) };
        var h = Load(c, Model(on));
        var drawn = new List<string>();
        foreach (string name in props.Keys)
        {
            c.OnCallback("OnEndHide", Args());
            c.ShowTooltip(name);
            Tick(h, 1);
            drawn.Add(Rt.ToString(c.LastShow.Args[0]));
        }
        return (drawn, new List<string>());
    }, First, Second);

    [Test, GameData]
    public void ADesignsAuthorIsALabel() => OffAndOn("design lab", on =>
    {
        var c = new DesignLabBrowseController { Send = _ => true, SystemMessage = _ => { }, IsGm = () => false, MyName = () => Own, Played = _ => { } };
        var h = Load(c, Model(on));
        c.OnReply(new UgdReply(UgdSub.Browse, 0, Array.Empty<UgdProjectInfo>(), 0, false, 0, 0)
        {
            Sort = 0, Page = 1, Total = 1, Entries = new[] { new UgdPublishedEntry(1, 2, "Maze", "A short run.", First, 40, 300, 5, 40, 3, 1_800_000_000, false, false, 0) },
        });
        Tick(h);
        return (Texts(h.Entity).ToList(), new List<string>());
    }, First);

    // ---- chat links and scores ----

    static MessengerController Chat(UiModel model, Action<MessengerBrowser> setUp)
    {
        var browser = new MessengerBrowser { Model = model };
        setUp(browser);
        var c = new MessengerController(null, "w", true, browser);
        _ = new UiHost(new Ms2.Avm2.Flash.Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), c, model);
        return c;
    }

    [Test, GameData]
    public void AWeddingHallLinksBoxShowsLabelsAndEntersTheHall()
    {
        var old = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = _ => "{0} + {1}";
        try
        {
            OffAndOn("wedding hall link", on =>
            {
                var boxes = new List<MessageBoxData>();
                var entered = new List<ulong>();
                var c = Chat(Model(on), b =>
                {
                    b.FeatureEnabled = id => id == MessengerBrowser.WeddingFeature;
                    b.ShowBox = boxes.Add;
                    b.Wedding = new WeddingManagerState();
                    b.WeddingFacts = () => new HomeVisitState(true, 5, false, true, false, false, false, 1, -1);
                    b.EnterWeddingHall = entered.Add;
                });
                c.GetUserData("moveToWeddingHall", Args("777", "1", "2", First, Second));
                Assert.That(boxes, Has.Count.EqualTo(1));
                return (new List<string> { boxes[0].Msg }, new List<string> { boxes[0].ArgLong(0, 0).ToString() });
            }, First, Second);
        }
        finally { MessageBoxData.CommonByKey = old; }
    }

    [Test, GameData]
    public void ATrophyLinksTooltipShowsTheSendersLabel()
    {
        var tables = new GameTables(Packs(), "en");
        string format = tables.Common("s_achieve_tooltip_user_info") ?? "";
        Assert.That(format, Does.Contain("{0}"));
        string State(bool on, string text)
        {
            var model = new UiModel(tables) { HasLocalPlayer = true, StreamerMode = () => on };
            model.Player.Name = Own;
            var c = Chat(model, b => b.AchieveTooltip = (_, _) => new AsTooltip());
            return (string)c.GetUserData("getAchieve", Args("21100012", "1", text, ""))["state"];
        }
        foreach (int id in new[] { 0x780, 0x77f })
        {
            string text = Ms2.Quest.ClientFormat.Format(format, First, tables.Common(id));
            Assert.That(State(false, text), Is.EqualTo(text).And.Contain(First));
            string label = State(true, text);
            Assert.That(label, Is.EqualTo(text.Replace(First, new UiModel(tables) { StreamerMode = () => true }.ShownName(First))));
            Assert.That(Real(label), Is.False);
        }
        Assert.That(State(true, First + " in another language"), Is.EqualTo(""), "a text of another form is left out");
        Assert.That(State(true, ""), Is.EqualTo(""));
    }

    [Test, GameData]
    public void AScoresWriterIsALabel()
    {
        string Writer(bool on, string writer)
        {
            var data = new ItemData { Id = 901, Type = 0xc, CustomNote = true };
            var it = Item.Create(data, 1);
            it.Uid = 901;
            it.Record = new EquipItem { Id = 901, Uid = 901, RemainUses = 5, HasMusic = true, MusicTitle = "t", MusicWriter = writer, MusicCategory = 7, MusicDuration = 61_999 };
            var table = InstrumentTable.Of(new[] { new InstrumentTable.Instrument(1, 7, 0, 3) }, new[] { new InstrumentTable.Category(7, 40, 0, "o5") });
            var m = new InstrumentManager { Send = _ => { }, Box = _ => { }, LocalObjectId = () => 5, FindItem = _ => it, CategoryOfInstrument = table.CategoryOfInstrument };
            var c = new PlayInstrumentDialogController { Manager = m, Table = table, FindItem = m.FindItem };
            var h = Load(c, Model(on), ticks: 1);
            return Rt.ToString(h.Get(c.ScoreInfo(it), "writer"));
        }
        Assert.That(Writer(false, First), Does.Contain(First));
        Assert.That(Writer(true, First), Is.Not.Empty.And.Not.Contain(First));
        Assert.That(Writer(true, ""), Is.EqualTo(""));
    }

    [Test, GameData]
    public void TheReservedHoursOfABannerAreLabels() => OffAndOn("the banner's hours", on =>
    {
        bool mode = false;
        var model = Model(false);
        model.StreamerMode = () => mode;
        long now = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var boxes = new List<int>();
        var reserves = new List<UgcBannerReserveRequest>();
        var mgr = new UgcManager(new UgcBannerDialogTests.EmptyFiles(), model.Tables)
        {
            HasLocalPlayer = () => true, InField = () => true, PlayerName = () => Own, CanPay = (_, _) => true, Box = (id, _, _) => boxes.Add(id),
            ToggleDialog = _ => { }, SendBannerReserve = reserves.Add, ServerTime = () => now,
        };
        var ad = model.Tables.FieldBanners.All.First(b => b.Ad == 1);
        int today = UgcReserveDate.FromUnixSeconds(now, 0).Date;
        mgr.ApplyBannerPacket(new UgcReserveBannerList(ad.Id, Enumerable.Range(today, 3).SelectMany(d => Enumerable.Range(0, 24).Where(hour => hour % 3 < 2)
            .Select(hour => new UgcReserveBannerEntry(UgcReserveDate.PackKey(d, hour), hour % 3 == 0 ? First : Second, (byte)(hour % 3)))).ToArray()));
        Assert.That(mgr.OpenBannerUpload(ad.Id, ad.Field, playerLevel: 50), Is.True);
        var c = new UgcBannerDialogController(mgr);
        // a reserved hour's text has the name in it
        var h = Load(c, model, ticks: 30, translate: k => k.StartsWith("$s_ugc_banner_lb_slot_icon") ? k[1..] + " {0}" : k.TrimStart('$'));
        mode = on;
        c.OnStreamerModeChanged();
        for (int i = 0; i < 60; i++) Tick(h);   // the new page slides in, the old one out of the frame
        c.OnCallback("onTimeReserve", Args(20, true));
        object list = h.Get(h.Get(h.Entity, "m_reserveList"), "m_list"), shown = h.Get(list, "m_right"), old = h.Get(list, "m_left");
        Assert.That(Rt.ToNumber(h.Get(old, "x")) + Rt.ToNumber(h.Get(old, "width")), Is.LessThan(Rt.ToNumber(h.Get(shown, "x"))), "the old page is beside the frame");
        return (Texts(shown).ToList(), c.PickedHours.Select(x => x.ToString()).ToList());
    }, First, Second, Own);

    [Test, GameData]
    public void ADungeonsPartyStatusTooltipHasLabels() => OffAndOn("the dungeon's party status", on =>
    {
        bool mode = false;
        var drawn = new List<string>();
        foreach (bool party in new[] { true, false })
        {
            mode = false;
            var book = new PartyBook();
            PartyUser User(long id, string name) => new() { AccountId = id + 100, CharacterId = id, Name = name, MapId = 2000001, Level = 50, Channel = 1, GearScore = 100 };
            if (party)
                book.Apply(new PartyInfo(false, 9, 1, new[] { User(1, Own), User(2, First), User(3, Second) }.Select(u => new PartyInfoMember(false, u)).ToArray(), false, 0), 1, false);
            var room = DungeonRoomPanelTests.Rooms().RoomList.First(r => r.GroupType > 0 && r.MaxUserCount > 3);
            var e = DungeonRoomPanelTests.Make(room, book: book, before: x =>
            {
                x.Model.HasLocalPlayer = true;
                x.Model.Player.Name = Own;
                x.Model.StreamerMode = () => mode;
                x.C.Hooks.MemberClearState = (_, _) => 0;
                x.C.Hooks.ClearState = _ => 0;
                x.C.Hooks.LocalName = () => Own;
            });
            mode = on;
            e.C.OnStreamerModeChanged();
            drawn.Add(e.Panel.Banner);
        }
        Assert.That(drawn[1], Is.Not.Empty, "alone: the own state");
        return (drawn, new List<string>());
    }, First, Second, Own);
}
