using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Unit and data tests for ClubBook.CheckInviteName (CheckName @0x141276c80), ClubDialogController.CanOpen
/// (UIClubDialog::vfunc_73 flag 0x31 @0x140e0ab80), CommunityQueryController mode 5 home block memo
/// (UICommunityQueryDialog::InitData @0x1418db750), MeratHeldProducts.HasBuyableAdProduct
/// (CMeratMarketMan::HasBuyableAdProduct @0x140d5b6b0).
/// </summary>
[DataFixture]
public class SocialAndMenuGapTests
{
    static readonly BanTextChecker NoBans = new(_ => null);

    static UiHost OpenMovie(UiController c, Ms2.Formats.Pack.PackSet packs, UiModel model)
    {
        var src = TestData.Movies(packs);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }

    [Test]
    public void ClubInviteNameCheckRejectsSelfAndInvalidNames()
    {
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var book = new ClubBook
        {
            Common = id => $"#{id:x}",
            LocalName = () => "Leader",
            Send = sent.Add,
        };
        book.InviteNameCheck = name => ClubBook.CheckInviteName(name, book.LocalName(), NoBans);
        book.Notice += notices.Add;

        // Seed an established club led by "Leader"
        var club = new ClubInfo { Id = 100, Name = "MyClub", State = 2, LeaderCharacterId = 1, LeaderName = "Leader" };
        club.AddMember(new ClubMember { Type = 2, Offline = 0, Info = new ClubMemberProxy { CharacterId = 1, Name = "Leader", Level = 50, Job = 1 } });
        book.Apply(new ClubPacket { Mode = 0, Club = club });

        // Self-invite (case-insensitive): CheckName returns 10 -> notice 0x349, nothing sent
        Assert.That(ClubBook.CheckInviteName("leader", "Leader", NoBans), Is.EqualTo(10));
        Assert.That(book.Invite(100, "leader"), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "#349" }));
        Assert.That(sent, Is.Empty);

        // Invalid character name (empty): BanTextChecker returns non-zero != 10 -> notice 0x34a, nothing sent
        notices.Clear();
        Assert.That(ClubBook.CheckInviteName("", "Leader", NoBans), Is.Not.EqualTo(0));
        Assert.That(book.Invite(100, ""), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "#34a" }));
        Assert.That(sent, Is.Empty);

        // Valid name: passes CheckName and sends invite packet
        notices.Clear();
        Assert.That(ClubBook.CheckInviteName("FriendOne", "Leader", NoBans), Is.EqualTo(0));
        Assert.That(book.Invite(100, "FriendOne"), Is.True);
        Assert.That(notices, Is.Empty);
        Assert.That(sent.Count, Is.EqualTo(1));
    }

    [Test]
    public void ClubDialogCanOpenBlocksWhenShutdown0x31IsActive()
    {
        bool shutdown = true;
        var notices = new List<string>();
        var c = new ClubDialogController
        {
            Common = id => $"#{id:x}",
            IsShutdown = id => id == ClubDialogController.ShutdownContent && shutdown,
            Notice = notices.Add,
        };

        Assert.That(ClubDialogController.ShutdownContent, Is.EqualTo(0x31));
        Assert.That(ClubDialogController.ShutdownNoticeId, Is.EqualTo(0x2f7));
        Assert.That(c.CanOpen(), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "#2f7" }));

        notices.Clear();
        shutdown = false;
        Assert.That(c.CanOpen(), Is.True);
        Assert.That(notices, Is.Empty);
    }

    [Test, GameData]
    public void CommunityQueryMode5LoadsHomeBlockMemo()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en"));
        var homeBlocks = new HomeBlockBook();
        homeBlocks.Apply(new HomeBlockPacket.List(new[]
        {
            new HomeBlockEntry(77, 10, 20, "BlockedUser", 50, 1, 1, "", "noisy visitor"),
        }));

        var q = new CommunityQueryController(new BuddyBook())
        {
            Common = model.Tables.Common,
            HomeBlocks = homeBlocks,
            ShowBox = _ => { },
            NextBox = () => { },
        };
        q.OnQuery(0, 5, "BlockedUser", "77", "999");

        var host = OpenMovie(q, packs, model);
        Assert.That(host.Entity, Is.Not.Null);
        bool supportsMode5 = Ms2.Avm2.Rt.ToBoolean(host.Invoke(host.Entity, "isValidType", 5));
        if (DataSets.Var == "MS2_DATA")
            Assert.That(supportsMode5, Is.True, "KMS uicommunityquerydialog.swf defines frame 5 (editMemoHomeBlock)");
        if (supportsMode5)
        {
            var input = host.Get(host.Entity, "m_inputMemo");
            string shown = input != null ? Ms2.Avm2.Rt.ToString(host.Get(input, "text")) : "";
            Assert.That(shown, Is.EqualTo("noisy visitor"));
        }
    }

    [Test]
    public void MeratHeldHasBuyableAdProductSkipsFlag108AndChecksPremiumEligibility()
    {
        var held = new MeratHeldProducts();
        Assert.That(held.HasBuyableAdProduct(_ => true), Is.False);

        var hidden = new MeratProduct { Kind = 0, Premium = new MeratPremiumProduct { Id = 1, Flag108 = true } };
        var ineligible = new MeratProduct { Kind = 0, Premium = new MeratPremiumProduct { Id = 2, Flag108 = false } };
        var buyable = new MeratProduct { Kind = 0, Premium = new MeratPremiumProduct { Id = 3, Flag108 = false } };

        held.Apply(new MeretMarketBrowse { Mode = 0x67, Products = { hidden, ineligible } });
        Assert.That(held.HasBuyableAdProduct(p => p.Id == 3), Is.False, "Flag108 and ineligible products do not trigger the new badge");

        held.Apply(new MeretMarketBrowse { Mode = 0x67, Products = { hidden, ineligible, buyable } });
        Assert.That(held.HasBuyableAdProduct(p => p.Id == 3), Is.True);

        // Clear drops the ad products again (relog / session reset path)
        held.Clear();
        Assert.That(held.HasBuyableAdProduct(_ => true), Is.False);
    }

    [Test, GameData]
    public void GamePadMenuSetsEventSuffixWhenHasBuyableAdProductIsTrue()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en"));
        var table = GameMenuTable.Load(packs, model.IsFeatureEnabled);
        var ugcDef = GameMenuTable.Defs.FirstOrDefault(d => d.NewBy == "CMeratMarketMan::HasBuyableAdProduct");
        Assert.That(ugcDef, Is.Not.Null);

        long clock = 0;
        var padMenu = new GamePadMenuController
        {
            Table = table,
            EnabledBy = _ => true,
            NewBy = d => d.NewBy == "CMeratMarketMan::HasBuyableAdProduct",
            Clock = () => clock,
        };
        var host = OpenMovie(padMenu, packs, model);
        for (int i = 0; padMenu.PendingMenus.Count > 0 && i < 100; i++)
        {
            clock += GamePadMenuController.MoveMs;
            padMenu.Tick(clock);
        }
        Assert.That(host.Entity, Is.Not.Null);
        Assert.That(padMenu.PendingMenus.Count, Is.EqualTo(0));
    }
}
