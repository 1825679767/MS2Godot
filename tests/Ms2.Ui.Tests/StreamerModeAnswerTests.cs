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
}
