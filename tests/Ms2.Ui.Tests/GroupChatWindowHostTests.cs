using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The group chats' windows and their bar drawn by us and by their movies in turn, on the same controllers (needs MS2_DATA).</summary>
[DataFixture]
public class GroupChatWindowHostTests
{
    static readonly PerDataSet<(PackSet Packs, MovieSource Movies, GameTables Tables)> sets = new();

    readonly List<IOutPacket> sent = new();
    readonly Dictionary<GroupMessengerController, UiHost> hosts = new();
    readonly Dictionary<GroupMessengerController, GroupChatWindowHost> drawn = new();
    readonly List<string> popups = new();
    UiModel model;
    GroupMessengerBrowserController browser;
    GroupChatBarHost bar;
    UiHost barHost;
    bool ours;

    [SetUp]
    public void Chats()
    {
        if (sets.Value.Packs == null)
        {
            var packs = TestData.Packs(DataSets.Dir());
            sets.Value = (packs, TestData.Movies(packs), GameTables.Shared(packs, "en"));
        }
        sent.Clear(); hosts.Clear(); drawn.Clear(); popups.Clear();
        (bar, barHost, ours) = (null, null, true);
        model = new UiModel(sets.Value.Tables);
        UiFixture.Apply(model);
        model.HasLocalPlayer = true;
        model.Player.Name = "Me";
        browser = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x} {{0}}",
            LocalName = () => "Me",
            LocalCharacterId = () => PartyFixture.SelfCharacterId,
            OpenMemberPopup = (_, _, _, _, name, _) => popups.Add(name),
        };
        browser.Names.Model = model;
        browser.Names.ServerTime = () => 0;
        browser.Book.Common = browser.Common;
        browser.Book.LocalName = browser.LocalName;
        browser.Book.Send = sent.Add;
        browser.Book.Messenger = () => browser;
        browser.Book.ShownBox = () => null;
        browser.Book.ShowBox = _ => { };
        browser.OpenWindow = w => { OpenWindow(w); return true; };
        GroupChatFixture.Apply(browser.Book, model.Player);
    }

    UiHost Load(UiController c, Player player)
    {
        if (player == null)
        {
            player = sets.Value.Movies.Open(c.Movie, r => r.Budget = 20_000_000).Item2;
            (player.StageW, player.StageH) = (1920, 1080);
        }
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, c.Movie);
        for (int i = 0; i < 30; i++) player.Tick();
        return host;
    }

    void OpenWindow(GroupMessengerController w)
    {
        if (ours)
        {
            drawn[w] = new GroupChatWindowHost(w);
            drawn[w].Window.Log.LayWith((html, room) => new LaidTalk(new LaidLine(html), room, 50));
        }
        hosts[w] = Load(w, ours ? drawn[w].Player : null);
    }

    void OpenBar()
    {
        bar = ours ? new GroupChatBarHost(browser) : null;
        barHost = Load(browser, bar?.Player);
    }

    /// <summary>The other drawing takes the bar and the open windows, as the option does while playing.</summary>
    void Switch(bool toOurs)
    {
        ours = toOurs;
        barHost.Unload();
        bar?.Release();
        foreach (var w in browser.Windows)
        {
            w.SaveTransform();
            hosts[w].Unload();
            if (drawn.Remove(w, out var d)) d.Release();
        }
        OpenBar();
        foreach (var w in browser.Windows.ToArray()) OpenWindow(w);
    }

    static (double X, double Y) Middle(ChatRect r) => (r.X + r.W / 2, r.Y + r.H / 2);

    static void Click(INativeWindow w, ChatRect r)
    {
        var (x, y) = Middle(r);
        w.MouseDown(x, y);
        w.MouseUp(x, y, false);
    }

    [Test]
    [GameData]
    public void TheWindowsShowTheirNamesMembersAndLines()
    {
        OpenBar();
        browser.Process();
        Assert.That(drawn.Count, Is.EqualTo(2));
        var w1 = browser.FindWindowByGroupId(1);
        var window = drawn[w1].Window;
        Assert.That(window.Header.Name, Is.EqualTo(w1.Name));
        Assert.That(window.Log.Entries.Count, Is.EqualTo(browser.LogsOf(1).Count).And.GreaterThan(0));
        Assert.That(window.InviteLabel, Is.EqualTo("$s_invitegroup_title"), "without text tables the key itself");

        Assert.That(window.Header.Members, Is.False);
        Click(window, window.ListButtonRect);
        Assert.That(window.Header.Members, Is.True);
        Assert.That(window.Members.Count, Is.EqualTo(browser.Book.FindChat(1).Members.Count()));
        Assert.That(window.Width, Is.EqualTo(GroupChatWindow.BaseWidth + GroupChatWindow.MembersWidth));
        Click(window, window.ListButtonRect);
        Assert.That(window.Header.Members, Is.False);
    }

    /// <summary>With the member list open a member who leaves, comes back, or goes offline changes the rows at once.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheOpenMemberListFollowsTheChat(bool own)
    {
        ours = own;
        OpenBar();
        browser.Process();
        var w = browser.FindWindowByGroupId(1);
        var host = hosts[w];
        w.OnCallback("OnShowUserList", Array.Empty<object>());
        if (!own) w.OnCallback("OnBuildScrollingList", Array.Empty<object>());
        int Rows() => own ? drawn[w].Window.Members.Count
            : (int)Rt.ToNumber(host.Get(host.Get(host.Child("m_userList"), "dataProvider"), "length"));
        Assert.That(Rows(), Is.EqualTo(3));

        var left = browser.Book.FindChat(1).FindMemberByName("FixtureArcher");
        browser.Book.Apply(new GroupChatMemberRemove(1, 0, "FixtureArcher"));
        host.Player.Tick();
        Assert.That(Rows(), Is.EqualTo(2), "a member left");
        browser.Book.Apply(new GroupChatMemberAdd(1, "Me", left));
        host.Player.Tick();
        Assert.That(Rows(), Is.EqualTo(3), "a member joined");
        if (!own) return;
        int joined = drawn[w].Window.Members.Count(m => m.Joined);
        browser.Book.Apply(new GroupChatMemberOffline(1, "FixtureArcher"));
        Assert.That(drawn[w].Window.Members.Count(m => m.Joined), Is.EqualTo(joined - 1), "the count stays, the row turns grey");
    }

    [Test]
    [GameData]
    public void TheBarListsTheWindowsAndTogglesThem()
    {
        OpenBar();
        browser.Process();
        Assert.That(bar.Bar.Windows.Select(w => w.Name), Is.EqualTo(browser.Windows.Select(w => w.Name)));
        Assert.That(bar.Bar.NewLabel, Is.EqualTo("$s_groupmessenger_addbutton"), "without text tables the key itself");
        var w1 = browser.FindWindowByGroupId(1);
        bool before = w1.Minimized;
        Click(bar.Bar, GroupChatBar.ButtonRect(0));
        Assert.That(w1.Minimized, Is.Not.EqualTo(before));
        Assert.That(bar.Bar.Windows[0].Minimized, Is.EqualTo(w1.Minimized));
        Assert.That(drawn[w1].Window.Shown, Is.EqualTo(!w1.Minimized));
        Assert.That(drawn[w1].Entity.visible, Is.EqualTo(!w1.Minimized), "out of sight it takes no mouse");
        Click(bar.Bar, GroupChatBar.ButtonRect(0));
        Assert.That(w1.Minimized, Is.EqualTo(before));

        Click(bar.Bar, GroupChatBar.ButtonRect(bar.Bar.Windows.Count));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatCreateRequest("") }));
    }

    [TestCase(true)]
    [TestCase(false)]
    [TestCase(null)]
    [GameData]
    public void TheEmoticonButtonIsThereWhenTheMovieHasIt(bool? feature)
    {
        model.FeatureEnabledByName = feature is { } on ? name => name == "ChatEmoticon" && on : null;
        ours = false;
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        bool shown = ((AsDisplayObject)((AsMovieClip)w1.FindEntity()).getChildByName("m_chatEmoticonOpen")).visible;
        Assert.That(shown, Is.EqualTo(feature == true));
        Switch(true);
        var w = drawn[w1].Window;
        Assert.That(w.EmoticonOffered, Is.EqualTo(shown));
        Assert.That(w.Field.Room, Is.EqualTo(w.FieldRect.W - 4), "the typed line ends before the button");
        int toggles = 0;
        browser.ToggleEmoticonDialog = () => toggles++;
        Click(w, w.EmoticonRect);
        Assert.That(toggles, Is.EqualTo(shown ? 1 : 0));
    }

    [Test]
    [GameData]
    public void ALineForAMinimizedWindowIsCountedInTheBar()
    {
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        w1.SetMinimized(true);
        uint before = bar.Bar.Windows[0].Unread;
        browser.QueueTalkLog(1, "Al", "hi");
        browser.Process();
        Assert.That(bar.Bar.Windows[0].Unread, Is.EqualTo(before + 1));
        browser.ShowWindow(w1.Name);
        Assert.That(bar.Bar.Windows[0].Unread, Is.Zero);
    }

    [Test]
    [GameData]
    public void TheTypedLinesPlaceFollowsTheWindowsHeight()
    {
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        w1.SetMinimized(false);
        var window = drawn[w1].Window;
        foreach (int h in new[] { 0, 400, 600 })
        {
            if (h > 0) window.SetSize(0, h);
            var b = window.Field.Field.GetBounds((AsDisplayObject)w1.FindEntity());
            var r = window.FieldRect;
            Assert.That(new[] { b.X, b.Y, b.W, b.H }, Is.EqualTo(new[] { r.X + 2, r.Y, r.W - 4, r.H }).Within(0.06), $"{h}");
        }
    }

    [Test]
    [GameData]
    public void TheTypedLineIsSentAndTheFieldEmptied()
    {
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        w1.SetMinimized(false);
        browser.Names.MakeCurrent(w1.Name);
        Assert.That(w1.OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(w1.InputActive, Is.True);
        drawn[w1].Window.InputHtml = "hello";
        Assert.That(w1.OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatTalkRequest("hello", 1) }));
        Assert.That(drawn[w1].Window.InputText, Is.Empty);
        Assert.That(w1.InputActive, Is.False);
    }

    [Test]
    [GameData]
    public void ARightClickOnAnotherMemberOpensTheMenu()
    {
        OpenBar();
        browser.Process();
        var window = drawn[browser.FindWindowByGroupId(1)].Window;
        Click(window, window.ListButtonRect);
        for (int i = 0; i < window.MemberEnd; i++)
        {
            var (x, y) = Middle(window.MemberRect(i));
            window.RightDown(x, y);
            window.RightUp(x, y);
        }
        Assert.That(popups, Is.EqualTo(window.Members.Take(window.MemberEnd).Select(m => m.Name).Where(n => n != "Me")).And.Not.Empty);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [GameData]
    public void TheNextDrawingShowsTheSameWindowsAndTheBarInItsPlace(bool before, bool after)
    {
        ours = before;
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        w1.SetMinimized(true);
        barHost.Entity.SetPublic("x", 300.0);
        barHost.Entity.SetPublic("y", 200.0);
        var names = browser.Windows.Select(w => (w.Name, w.Minimized)).ToArray();

        Switch(after);
        Assert.That(browser.Windows.Select(w => (w.Name, w.Minimized)), Is.EqualTo(names));
        Assert.That((browser.Native != null, w1.Native != null), Is.EqualTo((after, after)));
        double Side(string name) => Rt.ToNumber(barHost.Get(barHost.Entity, name));
        Assert.That((Side("x"), Side("y")), Is.EqualTo((300.0, 200.0)));
        if (after)
        {
            Assert.That(bar.Bar.Windows.Select(w => (w.Name, w.Minimized)), Is.EqualTo(names));
            Assert.That(drawn[w1].Window.Log.Entries.Count, Is.EqualTo(browser.LogsOf(1).Count));
        }
        else Assert.That(MovieLines(w1), Is.EqualTo(browser.LogsOf(1).Count).And.GreaterThan(0));
    }

    /// <summary>The lines the movie's own list of a window holds.</summary>
    int MovieLines(GroupMessengerController w) =>
        hosts[w].Get(hosts[w].Child("m_textOutput"), "dataProvider") is AsObject rows ? Rt.ToInt32(hosts[w].Get(rows, "length")) : -1;

    [Test]
    [GameData]
    public void TheMoviesWindowIsFilledAgainAfterOurs()
    {
        ours = false;
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        int before = MovieLines(w1);
        Assert.That(before, Is.GreaterThan(0));
        Switch(true);
        Switch(false);
        Assert.That(MovieLines(w1), Is.EqualTo(before));
    }

    /// <summary>The canvas draws the name as a text that reads markup, the movie as a plain one: both show it as it is written.</summary>
    [Test]
    [GameData]
    public void AMembersNameIsShownAsItIsWritten()
    {
        const string name = "<img src='a'>&lt;[x]";
        OpenBar();
        browser.Process();
        var w1 = browser.FindWindowByGroupId(1);
        browser.QueueTalkLog(1, name, "hi");
        browser.Process();
        var line = drawn[w1].Window.Log.Entries[^1];
        Assert.That(line.Line.Name, Is.EqualTo(name));
        Assert.That(ChatPlainText.Read(line.NameHtml).Text, Is.EqualTo(name));
        Switch(false);
        Assert.That(TooltipTests.TextFields(hosts[w1].Player.Root).Select(t => t.Text), Does.Contain(name));
    }
}
