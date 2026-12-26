using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>The menu of a player asked for with the pad has the lines of the mouse's menu, which stays closed.</summary>
    [Test, GameData]
    public void APlayersMenuGoesIntoThePadsList()
    {
        var m = Model();
        var book = new BuddyBook();
        book.Apply(new BuddyMessage(1) { Entries = [new BuddyInfo { Id = 11, CharacterId = 3, AccountId = 9003, Name = "FixtureArcher", Online = true, Level = 50 }] });
        var asked = new List<(int, string)>();
        var c = new PopupMenuController
        {
            Buddies = book, SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "",
            BuddyQuery = (_, kind, name, _, _) => asked.Add((kind, name)),
        };
        var h = Load(c, m);
        c.OpenForBuddy(0, 0, 11);
        var lines = c.Items.Select(id => m.Tables.PopupMenuName(id)).Where(s => s.Length > 0).ToArray();
        int unfriend = Array.IndexOf(lines, m.Tables.PopupMenuName(PopupMenuController.Unfriend));
        c.ClosePopup();
        Assert.That(unfriend, Is.GreaterThanOrEqualTo(0));

        var friends = new CommunityController(book) { Common = id => $"#{id:x}", Send = _ => { }, ShowBox = _ => { } };
        friends.PopupRequested += (x, y, id, _) => c.OpenForBuddy(x, y, id);
        var n = new CommunityWindowHost(friends, true);
        (n.Player.StageW, n.Player.StageH) = (1280, 960);
        n.Player.Translate = k => k.TrimStart('$');
        Assert.That(new UiHost(n.Player, friends, new UiModel(null)).Load(), Is.True);
        n.Window.Model.SelectTab(CommunityModel.Friends);
        var f = PadWalk.On(n);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Title, c.IsClosed), Is.EqualTo(("FixtureArcher", true)));
        Assert.That(f.Menu.Lines.Select(l => l.Label), Is.EqualTo(lines));
        for (int i = 0; i < unfriend; i++) f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(asked, Is.EqualTo(new[] { (6, "FixtureArcher") }));
        Assert.That((c.IsClosed, h.RT.Errors.Count), Is.EqualTo((true, 0)));

        // a friend no more when the line is chosen: it does nothing
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        for (int i = 0; i < unfriend; i++) f.Move(0, 1);
        book.Clear();
        f.Act(PadAct.Confirm);
        Assert.That(asked, Has.Count.EqualTo(1));
    }

    /// <summary>The lines the original sends at once although they end something are asked by the pad.</summary>
    [Test, GameData]
    public void LeavingThePartyIsAskedByThePad()
    {
        var m = Model();
        var sent = new List<object>();
        var c = new PopupMenuController { Party = PartyFixture.Book(2000062, m.Player), SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "", Send = sent.Add };
        Load(c, m);
        var menu = new PadMenu();
        void Open()
        {
            menu.Begin("");
            PopupMenuController.ForPad(new(menu, "No"), () => c.OpenForPartySlot(0, 0, PartyFixture.SelfCharacterId, m.Player));
            Assert.That(menu.Show(), Is.True);
            menu.Move(menu.Lines.FindIndex(l => l.Label == m.Tables.PopupMenuName(PopupMenuController.LeaveParty)));
            Assert.That(menu.Choose() && menu.Open, Is.True);
        }
        Open();
        Assert.That(menu.Choose(), Is.True);
        Assert.That((menu.Open, sent.Count), Is.EqualTo((false, 0)), "it begins on no");
        Open();
        menu.Move(1);
        menu.Choose();
        Assert.That(sent, Is.EqualTo(new object[] { new PartyLeaveRequest() }));
    }
}
