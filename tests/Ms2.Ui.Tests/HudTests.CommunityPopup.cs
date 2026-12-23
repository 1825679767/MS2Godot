using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    static HomeVisitState VisitReady() => new(HasLocalPlayer: true, OwnCharId: PartyFixture.SelfCharacterId, IsDead: false,
        InHomeField: false, IsPlotMode1: false, FieldHomeReturnable: true, HoldsLift: false, CurStateId: 1, CurSubState: 1);

    static HomeBlockBook HomeBlockFixture()
    {
        var b = new HomeBlockBook();
        b.Apply(new HomeBlockPacket.List(new[]
        {
            new HomeBlockEntry(21, 9006, 6, "FixtureMage", 40, 3, 30, "", "noisy"),
            new HomeBlockEntry(22, 9007, 7, "", 40, 3, 30, "", ""),
        }));
        return b;
    }

    [Test]
    [GameData]
    public void CommunityPopupsOpenByTabWithTheirClientKinds()
    {
        // OnBuddyPopupMenu (uibuddyeventlistener.cpp:557): the buddy tabs -> PopUpMenuForBuddy (@0x141a7f950, m_110 7, m_d0,
        // flags 0x63fe), the home block tab -> PopUpMenuForHomeBlock (@0x141a7fc50, m_d8, flags 0x20046), the nearby tab -> the
        // field player menu with 0x3f3fe and m_110 8; the 0x20000 items come from FUN_141a84cb0 (:3100)
        var m = Model();
        var buddies = new BuddyBook();
        buddies.Add(new BuddyInfo { Id = 11, CharacterId = 3, AccountId = 9003, Name = "FixtureArcher", Online = true, Level = 50,
            JobGroup = 2, Trophy = (1, 2, 3), HomeMapId = 62000000, HomePlot = 5, HomeApartment = 1 });
        buddies.Add(new BuddyInfo { Id = 12, CharacterId = 4, Name = "FixturePriest", Blocked = true, Memo = "spam" });
        var users = new Dictionary<long, UserBlock>
        {
            [6] = new() { AccountId = 9006, CharacterId = 6, Name = "FixtureMage", Level = 40 },
            [8] = new() { AccountId = 9008, CharacterId = 8, Name = "FixtureThief", Level = 41 },
            [PartyFixture.SelfCharacterId] = new() { AccountId = 9001, CharacterId = PartyFixture.SelfCharacterId, Name = m.Player.Name, Level = 50 },
        };
        bool ownHome = false;
        var c = new PopupMenuController
        {
            Buddies = buddies, HomeBlocks = HomeBlockFixture(), SelfCharacterId = PartyFixture.SelfCharacterId,
            ProfileImagePath = (id, code) => $"{id}:{code}", FieldUser = id => users.GetValueOrDefault(id), InOwnHome = () => ownHome,
            FieldUserByName = name => users.Values.FirstOrDefault(u => u.Name == name),
        };
        var h = Load(c, m);
        Assert.That(h.RT.Errors, Is.Empty);

        c.OpenForBuddy(100, 200, 11);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.MenuKind, c.BuddyId, c.HomeBlockId), Is.EqualTo((PopupMenuController.CommunityMenuKind, 11L, 0L)));
        Assert.That((c.Target.Name, c.Target.CharacterId, c.Target.Online, c.Target.Trophy, c.Target.JobGroup, c.Target.JobCode, c.Target.Image),
            Is.EqualTo(("FixtureArcher", 3L, true, 6, 2, 20, "3:")), "GetJobCode: group x 10 for a 0 code");
        Assert.That(c.Items, Does.Contain(PopupMenuController.Unfriend).And.Not.Contain(PopupMenuController.HomeBlockAdd),
            "0x63fe has no 0x20000 bit");
        c.OpenForBuddy(100, 200, 99);
        Assert.That(c.IsClosed, Is.True, "an unknown buddy id opens nothing");

        c.OpenForHomeBlock(100, 200, 21);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.MenuKind, c.HomeBlockId, c.BuddyId, c.Target.Online, c.Target.Trophy, c.Target.JobCode),
            Is.EqualTo((PopupMenuController.CommunityMenuKind, 21L, 0L, false, 0, 30)));
        Assert.That(c.Items, Does.Contain(PopupMenuController.HomeBlockRemove).And.Contain(PopupMenuController.HomeBlockMemo)
                                 .And.Not.Contain(PopupMenuController.HomeBlockAdd));
        c.OpenForHomeBlock(100, 200, 22);
        Assert.That(c.IsClosed, Is.True, "an entry with no name opens nothing");
        c.OpenForHomeBlock(100, 200, 99);
        Assert.That(c.IsClosed, Is.True);

        // nearby: a field player with a home block gets its m_d8 and the remove/memo items; one without, 0x385 only in the own home
        c.OpenForNearby(100, 200, 6);
        Assert.That((c.MenuKind, c.AccountId, c.HomeBlockId), Is.EqualTo((PopupMenuController.NearbyMenuKind, 9006L, 21L)));
        Assert.That(c.Items, Does.Contain(PopupMenuController.HomeBlockRemove).And.Contain(PopupMenuController.HomeBlockMemo));
        c.OpenForNearby(100, 200, 8);
        Assert.That((c.AccountId, c.HomeBlockId), Is.EqualTo((9008L, 0L)));
        Assert.That(c.Items, Does.Not.Contain(PopupMenuController.HomeBlockAdd).And.Not.Contain(PopupMenuController.HomeBlockRemove));
        ownHome = true;
        c.OpenForNearby(100, 200, 8);
        Assert.That(c.Items, Does.Contain(PopupMenuController.HomeBlockAdd).And.Not.Contain(PopupMenuController.HomeBlockMemo));
        c.ClosePopup();
        c.OpenForNearby(100, 200, 77);
        Assert.That(c.IsClosed, Is.True, "no proxy, nothing");

        // the own character has a proxy as well: the same menu with its kind and account, from the list, the minimap
        // (uiminimapentity.cpp:2589, m_110 9) and the guild team window (0xb)
        const long own = PartyFixture.SelfCharacterId;
        c.OpenForNearby(100, 200, own);
        Assert.That((c.IsClosed, c.MenuKind, c.AccountId, c.Target.CharacterId), Is.EqualTo((false, PopupMenuController.NearbyMenuKind, 9001L, own)));
        foreach (long id in new[] { own, 6L })
        {
            c.ClosePopup();
            c.OpenForFieldPlayerById(100, 200, id, m.Player);
            Assert.That((c.IsClosed, c.MenuKind, c.AccountId, c.Target.CharacterId), Is.EqualTo((false, 9, users[id].AccountId, id)));
            c.ClosePopup();
            c.OpenForFieldPlayerByName(100, 200, users[id].Name, m.Player);
            Assert.That((c.IsClosed, c.MenuKind, c.AccountId, c.Target.CharacterId), Is.EqualTo((false, 0xb, users[id].AccountId, id)));
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AGms2SessionsPlayerMenuHasNoHomeBlockItems()
    {
        var users = new Dictionary<long, UserBlock>
        {
            [6] = new() { AccountId = 9006, CharacterId = 6, Name = "FixtureMage" },
            [8] = new() { AccountId = 9008, CharacterId = 8, Name = "FixtureThief" },
        };
        var c = new PopupMenuController
        {
            HomeBlocks = HomeBlockFixture(), SelfCharacterId = PartyFixture.SelfCharacterId,
            ProfileImagePath = (_, _) => "", FieldUser = id => users.GetValueOrDefault(id), InOwnHome = () => true,
        };
        var h = Load(c, Model());
        int[] items = { PopupMenuController.HomeBlockAdd, PopupMenuController.HomeBlockRemove, PopupMenuController.HomeBlockMemo };
        foreach (bool gms2 in new[] { false, true })
        {
            c.IsGms2 = () => gms2;
            var shown = new List<int>();
            foreach (long id in new long[] { 6, 8 })
            {
                c.OpenForNearby(100, 200, id);
                Assert.That(c.Items, Does.Contain(PopupMenuController.Block), $"{id}: the menu is open");
                shown.AddRange(c.Items.Intersect(items));
            }
            Assert.That(shown, gms2 ? Is.Empty : Is.EquivalentTo(items), $"gms2 {gms2}");
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void CommunityPopupMemoAndHomeBlockItemsGoToTheDialogOrTheQuery()
    {
        // EditBuddyMemo (:3238) / EditHomeBlockMemo (:3515): with m_d0 / m_d8 and the community on tab 3 / 4 the community
        // movie gets editMemo / editMemoHomeBlock, else the query dialog (FUN_141a83ed0 (0, 4), FUN_141a84130 (0, 5));
        // 0x385 -> (0, 3), 0x386 -> (1, 8) (:3500, :3507)
        var m = Model();
        var buddies = new BuddyBook();
        buddies.Add(new BuddyInfo { Id = 12, CharacterId = 4, Name = "FixturePriest", Blocked = true, Memo = "spam" });
        var users = new Dictionary<long, UserBlock> { [8] = new() { AccountId = 9008, CharacterId = 8, Name = "FixtureThief" } };
        var asked = new List<string>();
        var messages = new List<string>();
        int tab = 3;
        var c = new PopupMenuController
        {
            Buddies = buddies, HomeBlocks = HomeBlockFixture(), SelfCharacterId = PartyFixture.SelfCharacterId,
            ProfileImagePath = (_, _) => "", FieldUser = id => users.GetValueOrDefault(id), InOwnHome = () => true,
            BuddyQuery = (r, k, n, b, ch) => asked.Add($"{r} {k} {n} {b} {ch}"),
            CommunityTab = () => tab, CommunityMessage = (cmd, id) => messages.Add($"{cmd} {id}"),
        };
        var h = Load(c, m);

        c.OpenForBuddy(100, 200, 12);
        c.ItemClick(PopupMenuController.EditBlockReason);
        tab = 1;
        c.ItemClick(PopupMenuController.EditBlockReason);
        Assert.That(messages, Is.EqualTo(new[] { "editMemo 12" }));
        Assert.That(asked, Is.EqualTo(new[] { "0 4 FixturePriest 12 4" }));

        messages.Clear(); asked.Clear();
        c.OpenForHomeBlock(100, 200, 21);
        tab = 4;
        c.ItemClick(PopupMenuController.HomeBlockMemo);
        tab = 3;
        c.ItemClick(PopupMenuController.HomeBlockMemo);
        c.ItemClick(PopupMenuController.HomeBlockRemove);
        Assert.That(messages, Is.EqualTo(new[] { "editMemoHomeBlock 21" }));
        Assert.That(asked, Is.EqualTo(new[] { "0 5 FixtureMage 21 6", "1 8 FixtureMage 21 6" }));

        asked.Clear();
        c.OpenForNearby(100, 200, 8);
        c.ItemClick(PopupMenuController.HomeBlockAdd);
        Assert.That(asked, Is.EqualTo(new[] { "0 3 FixtureThief 0 8" }), "no m_d8: home block id 0");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>PopUpMenu (uipartydialog.cpp:2009-2020): the menu on a player in the field keeps its account, its buddy entry and its
    /// home block, so Unfriend, Unblock, the block memo and Unblock Home name the entry.</summary>
    [Test]
    [GameData]
    public void TheFieldPlayersMenuKeepsItsAccountBuddyAndHomeBlock()
    {
        var m = Model();
        var buddies = new BuddyBook();
        buddies.Add(new BuddyInfo { Id = 12, CharacterId = 4, Name = "FixturePriest", Blocked = true, Memo = "spam" });
        var asked = new List<string>();
        var c = new PopupMenuController
        {
            Buddies = buddies, HomeBlocks = HomeBlockFixture(), SelfCharacterId = PartyFixture.SelfCharacterId,
            ProfileImagePath = (_, _) => "", WorldToMovie = w => (w.X, w.Y), MenuHeightOffset = () => 0, InOwnHome = () => true,
            BuddyQuery = (r, k, n, b, ch) => asked.Add($"{r} {k} {n} {b} {ch}"),
        };
        var h = Load(c, m);
        c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "FixturePriest", CharacterId = 4, Alive = true, World = new(100, 200, 0) });
        Assert.That((c.BuddyId, c.HomeBlockId), Is.EqualTo((12L, 0L)));
        c.ItemClick(PopupMenuController.Unblock);
        c.ItemClick(PopupMenuController.EditBlockReason);
        Assert.That(asked, Is.EqualTo(new[] { "1 7 FixturePriest 12 4", "0 4 FixturePriest 12 4" }));

        asked.Clear();
        c.OpenOnFieldPc(98, 2, new PopupMenuTarget { Name = "FixtureMage", CharacterId = 6, Alive = true, World = new(100, 200, 0) });
        Assert.That((c.BuddyId, c.HomeBlockId), Is.EqualTo((0L, 21L)), "the first player's buddy id does not stay");
        c.ItemClick(PopupMenuController.HomeBlockRemove);
        Assert.That(asked, Is.EqualTo(new[] { "1 8 FixtureMage 21 6" }));

        c.OpenOnFieldPc(97, 2, new PopupMenuTarget { Name = "FixtureThief", CharacterId = 8, AccountId = 9008, Alive = true, World = new(100, 200, 0) });
        Assert.That((c.AccountId, c.BuddyId, c.HomeBlockId), Is.EqualTo((9008L, 0L, 0L)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>UIPopUpMenu::vfunc_15, vfunc_o70_2 and vfunc_4 (uipartydialog.cpp:1845-1926): the menu closes when its player leaves the
    /// screen past the right or lower edge, when the object goes, and when the character's proxy goes.</summary>
    [Test]
    [GameData]
    public void TheFieldPlayersMenuClosesWhenThePlayerLeaves()
    {
        var m = Model();
        (bool, float, float)? at = (true, 0.5f, 0.5f);
        var c = new PopupMenuController
        {
            SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "", WorldToMovie = w => (w.X, w.Y),
            MenuHeightOffset = () => 0, ScreenPlace = key => key == 99 ? at : null,
        };
        var h = Load(c, m);
        void Open() => c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "Other", CharacterId = 4002, Alive = true, World = new(100, 200, 0) });

        Open();
        foreach (var stay in new (bool, float, float)?[] { (true, 0.5f, 0.5f), (false, 1.05f, 0.5f), (false, -0.4f, 0.5f), (false, 0.5f, -0.4f), null })
        {
            at = stay;
            c.Update();
            Assert.That(c.IsClosed, Is.False, $"{stay}");
        }
        foreach (var gone in new (bool, float, float)?[] { (false, 1.2f, 0.5f), (false, 0.5f, 1.2f) })
        {
            Open();
            at = gone;
            c.Update();
            Assert.That(c.IsClosed, Is.True, $"{gone}");
        }

        at = (true, 0.5f, 0.5f);
        Open();
        c.OnEntityRemoved(98);
        c.OnProxyRemoved(4003);
        c.OnProxyRemoved(0);
        Assert.That(c.IsClosed, Is.False, "another player's removal");
        c.OnEntityRemoved(99);
        Assert.That(c.IsClosed, Is.True);
        Open();
        c.OnProxyRemoved(4002);
        Assert.That(c.IsClosed, Is.True);
        c.OnEntityRemoved(0);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void PopupVisitHouseAsksThenMovesByTheMenuKind()
    {
        // FUN_141a86970 (:3378): FUN_1418fd330's gate, the 0x879 box; yes -> FUN_1418fd740(m_a0, m_a8, m_110), which moves by
        // the kind: 7 the buddy's home, 8 (nearby) the field proxy's home
        var m = Model();
        var buddies = new BuddyBook();
        buddies.Add(new BuddyInfo { Id = 11, CharacterId = 3, AccountId = 9003, Name = "FixtureArcher",
            HomeMapId = 62000000, HomePlot = 5, HomeApartment = 1 });
        var users = new Dictionary<long, UserBlock> { [8] = new() { AccountId = 9008, CharacterId = 8, Name = "FixtureThief" } };
        var boxes = new List<MessageBoxData>();
        var sent = new List<string>();
        var notices = new List<string>();
        var state = VisitReady();
        var c = new PopupMenuController
        {
            Buddies = buddies, SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "",
            FieldUser = id => users.GetValueOrDefault(id), ShowBox = boxes.Add, VisitState = () => state, VisitNotice = notices.Add,
            Visit = new HomeVisitMove
            {
                HasLocalPlayer = () => true, Buddies = buddies,
                FieldProxy = id => id == 8 ? new FieldProxyHome(62000001, 9, 0, "Thief house", 9008) : null,
                Send = (map, plot, apt, account) => sent.Add($"{map} {plot} {apt} {account}"),
            },
        };
        var h = Load(c, m);

        c.OpenForBuddy(100, 200, 11);
        c.ItemClick(PopupMenuController.VisitHouse);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(m.Tables.Common(HomeVisitGate.ConfirmTextId), "FixtureArcher")));
        boxes[0].Callback(1, boxes[0]);
        Assert.That(sent, Is.Empty, "no");
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.EqualTo(new[] { "62000000 5 1 9003" }));

        c.OpenForNearby(100, 200, 8);
        c.ItemClick(PopupMenuController.VisitHouse);
        boxes[^1].Callback(0, boxes[^1]);
        Assert.That(sent[^1], Is.EqualTo("62000001 9 0 9008"));

        state = state with { IsDead = true };
        c.ItemClick(PopupMenuController.VisitHouse);
        Assert.That((boxes.Count, notices.Count), Is.EqualTo((2, 1)), "dead: the 0x87a notice, no box");
        Assert.That(notices[0], Is.EqualTo(m.Tables.Common(HomeVisitGate.DeadTextId)));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
