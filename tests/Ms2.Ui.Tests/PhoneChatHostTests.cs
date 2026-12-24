using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The phone's chat on the game's own controllers: what a finger does reaches the group chats, and what comes in is shown.</summary>
[DataFixture, NonParallelizable]
public class PhoneChatHostTests
{
    readonly List<IOutPacket> sent = [];
    readonly List<MessageBoxData> boxes = [];
    readonly Dictionary<GroupMessengerController, (PhoneChatPart Part, UiHost Host)> parts = [];
    UiModel model;
    GroupMessengerBrowserController browser;
    PhoneChat chat;
    PhoneChatHost phone;
    UiHost host;

    [SetUp]
    public void Make()
    {
        sent.Clear(); boxes.Clear(); parts.Clear();
        model = new UiModel(null) { HasLocalPlayer = true, FeatureEnabledByName = name => name == "ChatEmoticon" };
        browser = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x} {{0}}", LocalName = () => "Me", LocalCharacterId = () => PartyFixture.SelfCharacterId, TickMs = () => 0,
        };
        browser.Names.Model = model;
        browser.Names.ServerTime = () => 0;
        browser.Book.Common = browser.Common;
        browser.Book.Send = sent.Add;
        browser.Book.LocalName = browser.LocalName;
        browser.Book.Messenger = () => browser;
        browser.Book.ShownBox = () => null;
        browser.Book.ShowBox = boxes.Add;
        browser.OpenWindow = Open;
        chat = new PhoneChat { Measure = s => s.Length * 20, Lay = html => new LaidLine(html) };
        chat.Place(PhoneChatTests.Right);
        phone = new PhoneChatHost(browser, chat);
        host = new UiHost(phone.Player, browser, model);
        browser.Book.AddChat(new GroupChat { Oid = 1 }.With(PartyFixture.SelfCharacterId).With(101, "Bea"));
        browser.Book.AddChat(new GroupChat { Oid = 2 }.With(PartyFixture.SelfCharacterId));
        Assert.That(host.Load(), Is.True);
        Pass();
    }

    bool Open(GroupMessengerController window)
    {
        var part = new PhoneChatPart(chat, browser, window);
        var h = new UiHost(part.Player, window, model);
        if (!h.Load()) return false;
        parts[window] = (part, h);
        window.Unloaded += () => { parts.Remove(window); h.Unload(); part.Release(); };
        return true;
    }

    void Pass(double seconds = 0.02) { phone.Advance(seconds); browser.Process(); chat.Advance(seconds); }

    GroupMessengerController Window(int gid) => browser.FindWindowByGroupId(gid);
    PhoneGroupPage Page(int gid) => (PhoneGroupPage)Window(gid).Native;

    // through the stage, as a finger's press arrives
    void Tap(ChatRect r)
    {
        phone.Player.MouseMove(r.X + r.W / 2, r.Y + r.H / 2);
        phone.Player.MouseButton(true);
        phone.Player.MouseButton(false);
        Pass();
    }

    void Row(string label)
    {
        for (int i = 0; i < chat.RowCount; i++) if (chat.Row(i).Label == label) { Tap(chat.RowRect(i)); return; }
        Assert.Fail($"no row {label}: {string.Join(", ", Enumerable.Range(0, chat.RowCount).Select(i => chat.Row(i).Label))}");
    }

    void Menu(int gid) { chat.OpenOn(Page(gid)); Pass(); Tap(chat.TabRect(chat.SelectedTab)); }

    [Test]
    public void TheJoinedGroupChatsAreTabsOfTheClosedChat()
    {
        Assert.That(chat.IsOpen, Is.False);
        Assert.That(chat.PageCount, Is.EqualTo(2));
        Assert.That(chat.TabCount, Is.EqualTo(2));
        Assert.That((chat.IsGroupTab(0), chat.IsGroupTab(1)), Is.EqualTo((true, true)));
        Assert.That((Window(1).Minimized, Window(2).Minimized), Is.EqualTo((true, true)));
    }

    [Test]
    public void ALineOfAGroupChatIsShownAndCountedUntilItsTabIsSeen()
    {
        chat.SelectTab(1);
        Pass();
        Window(1).AddChatMessage("Bea", "hello");
        Pass();
        Assert.That(chat.Unread, Is.EqualTo(1));
        Assert.That(chat.Latest, Does.Contain("Bea").And.Contain("hello"));
        Assert.That((chat.TabMarked(0), chat.TabMarked(1)), Is.EqualTo((true, false)));
        Tap(chat.BubbleRect);
        Assert.That(chat.IsOpen, Is.True);
        Assert.That(chat.Unread, Is.EqualTo(1), "the other chat was looked at");
        Tap(chat.TabRect(0));
        Assert.That(chat.Unread, Is.EqualTo(0));
        Assert.That((Window(1).Minimized, Window(2).Minimized), Is.EqualTo((false, true)));
        Tap(chat.BubbleRect);
        Assert.That(chat.IsOpen, Is.False);
        Assert.That(Window(1).Minimized, Is.True);
    }

    [Test]
    public void ThePlusAsksForANewGroupChatWhichOpensOnItsTab()
    {
        chat.Open();
        Pass();
        Tap(chat.PlusRect);
        Row(chat.Localized("$s_groupmessenger_start_groupchat"));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatCreateRequest("") }));
        browser.Book.AddChat(new GroupChat { Oid = 3 }.With(PartyFixture.SelfCharacterId));
        browser.OnChatCreated(3);
        Pass();
        Assert.That(chat.Shown, Is.SameAs(Page(3)));
        Assert.That(Window(3).Minimized, Is.False);
    }

    [Test]
    public void TheTabsMenuOpensTheInviteDialogForItsChat()
    {
        var dialog = new InviteGroupDialogController(browser) { PartyMembers = () => [], Buddies = () => [], BoxShown = () => false };
        var opened = new List<int>();
        browser.FindInviteDialog = () => dialog;
        browser.OpenDialog = opened.Add;
        Menu(2);
        Row(chat.Localized("$s_invitegroup_title"));
        Assert.That(opened, Is.EqualTo(new[] { InviteGroupDialogController.UiId }));
        Assert.That(dialog.GroupId, Is.EqualTo(2));
    }

    [Test]
    public void TheMembersAreListedAndOneOpensTheMemberMenu()
    {
        var calls = new List<(long, string)>();
        browser.OpenMemberPopup = (_, _, _, character, name, _) => calls.Add((character, name));
        Menu(1);
        Row(chat.Localized("$s_groupmessenger_show_userlist"));
        Pass();
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.Members));
        Assert.That(Window(1).UserListShown, Is.True);
        Assert.That(Enumerable.Range(0, chat.RowCount).Select(i => chat.Row(i).Label), Is.EquivalentTo(new[] { "Me", "Bea" }));
        Row("Bea");
        Assert.That(calls, Is.EqualTo(new[] { (101L, "Bea") }));
        chat.CloseList();
        Pass();
        Assert.That(Window(1).UserListShown, Is.False);
    }

    [Test]
    public void TheTypedLineIsSentToItsChat()
    {
        chat.OpenOn(Page(1));
        Pass();
        Tap(chat.FieldRect);
        var (part, _) = parts[Window(1)];
        Assert.That(Page(1).InputFocused, Is.True);
        Assert.That(browser.Names.GetCurrentName(), Is.EqualTo(Window(1).Name));
        part.Player.TypeText("hi");
        Assert.That(Window(1).OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatTalkRequest("hi", 1) }));
        Assert.That(Page(1).InputText, Is.Empty);
    }

    [Test]
    public void TheStickerButtonAndPreviewWorkForTheShownChat()
    {
        int toggles = 0;
        var stickers = new List<ChatStickerRequest>();
        browser.ToggleEmoticonDialog = () => toggles++;
        browser.SendSticker = stickers.Add;
        browser.IsEmoticonUsable = _ => true;
        chat.OpenOn(Page(1));
        Pass();
        Tap(chat.EmoticonRect);
        Assert.That(toggles, Is.EqualTo(1));
        Page(1).OpenEmoticonPreview([new(5, "a", 55, 55, false)]);
        Tap(chat.PreviewRect);
        Assert.That(stickers.Select(s => (s.Mode, s.EmoticonId, s.Window)), Is.EqualTo(new[] { (ChatStickerRequest.UseInGroup, 5, Window(1).Name) }));
    }

    [Test]
    public void AChatThatIsLeftTakesItsTabAlong()
    {
        chat.OpenOn(Page(1));
        Pass();
        browser.CloseGroupWindow(1);
        Pass();
        Assert.That(chat.PageCount, Is.EqualTo(1));
        Assert.That(chat.Shown, Is.SameAs(Page(2)));
    }

    // the boxes of the settings and of leaving come from the game's box queue
    [TestCase("$s_groupmessenger_config", 0x15, GroupMessengerController.EditTag)]
    [TestCase("$s_groupmessenger_exit", 1, GroupMessengerController.ExitTag)]
    [GameData]
    public void TheTabsMenuShowsTheChatsBoxes(string row, int type, string tag)
    {
        var before = MessageBoxQueue.Layer;
        MessageBoxQueue.Clear(0);
        try
        {
            MessageBoxQueue.Layer = Boxes();
            Menu(1);
            Row(chat.Localized(row));
            var box = MessageBoxQueue.Current();
            Assert.That((box?.Type, box?.Extra), Is.EqualTo(((int?)type, tag)));
        }
        finally { MessageBoxQueue.Clear(0); MessageBoxQueue.Layer = before; }
    }

    static MessageBoxController Boxes()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var layer = new MessageBoxController();
        var (_, player) = TestData.Movies(packs).Open(layer.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1280; player.StageH = 720;
        Assert.That(new UiHost(player, layer, new UiModel(GameTables.Shared(packs, "en"))).Load(), Is.True);
        return layer;
    }

    [Test]
    public void WhatThePlayerGotFadesAndTheRestIsTheChatsLine()
    {
        ShowAll();
        browser.Names.AddLog("a notice", TalkKind.SystemNotice);
        browser.Names.AddLog("ten mesos", TalkKind.Meso);
        browser.Names.AddLog("an item", TalkKind.Item);
        browser.Names.Process();
        Assert.That(chat.Latest, Does.Contain("a notice"));
        Assert.That(Enumerable.Range(0, PhoneChat.FeedLines).Select(chat.FeedText).Where(t => t != null).ToArray(), Has.Length.EqualTo(2));
    }

    [Test]
    public void AChatMadeBeforeItHasAPlaceTakesTheFingerOnceItIsOpen()
    {
        foreach (var (part, h) in parts.Values.ToArray()) { h.Unload(); part.Release(); }
        host.Unload();
        phone.Release();
        chat = new PhoneChat { Measure = s => s.Length * 20, Lay = html => new LaidLine(html) };
        phone = new PhoneChatHost(browser, chat);
        host = new UiHost(phone.Player, browser, model);
        Assert.That(host.Load(), Is.True);
        Pass();
        ShowAll();
        chat.Place(PhoneChatTests.Right);
        Pass();
        Tap(chat.BubbleRect);
        Assert.That(chat.IsOpen, Is.True);
        Tap(chat.PlusRect);
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.Plus));
    }

    [Test]
    public void ReleaseGivesTheControllersBack()
    {
        var (talk, talkHost) = ShowAll();
        talkHost.Unload();
        talk.Release();
        foreach (var (part, h) in parts.Values.ToArray()) { h.Unload(); part.Release(); }
        var windows = browser.Windows.ToArray();
        host.Unload();
        phone.Release();
        Assert.That(windows.Select(w => w.Native), Is.All.Null);
        Assert.That(chat.PageCount, Is.EqualTo(0));
        string line = chat.Latest;
        browser.Names.AddLog("later", TalkKind.SystemNotice);
        browser.Names.Process();
        Assert.That(chat.Latest, Is.EqualTo(line));
    }

    // a chat window whose tab shows every kind of line
    (PhoneChatPart Part, UiHost Host) ShowAll()
    {
        var doc = System.Xml.Linq.XDocument.Parse("<MessengerDialog width=\"350\" height=\"270\"><Tab tabName=\"Main\" close=\"0\" detach=\"0\"/></MessengerDialog>");
        var c = new MessengerController(doc, "messengerdialog0.xml", true, browser.Names);
        var part = new PhoneChatPart(chat, c);
        var h = new UiHost(part.Player, c, model);
        Assert.That(h.Load(), Is.True);
        Assert.That(browser.Names.IsShownInAnyWindow(TalkKind.SystemNotice), Is.True);
        return (part, h);
    }

    /// <summary>What a blocked buddy says in a group chat is in no place: not in its tab, not in the closed line, not in the number.</summary>
    [Test]
    public void ABlockedBuddyIsNotHeardInAGroupChat()
    {
        browser.Names.IsBlockedBuddy = (name, id) => name == "Bea" && id == 101;
        int before = Page(1).LineCount;
        browser.QueueTalkLog(1, "Bea", "hidden");
        Pass();
        Assert.That((Page(1).LineCount, chat.Unread, chat.Latest), Is.EqualTo((before, 0, "")));
        browser.Names.IsBlockedBuddy = (_, _) => false;
        browser.QueueTalkLog(1, "Bea", "heard");
        Pass();
        Assert.That((Page(1).LineCount, chat.Unread), Is.EqualTo((before + 1, 1)));
    }

    /// <summary>A name is shown as it is written in the lines that tell who came, left or was invited.</summary>
    [TestCase("online")]
    [TestCase("offline")]
    [TestCase("left")]
    [TestCase("refused")]
    [TestCase("invited")]
    [TestCase("invites me")]
    public void AMembersNameIsNoMarkupInASystemLine(string what)
    {
        const string name = "<a href='event:externalWeb,x'>nm</a>";
        string notice = "";
        browser.ShowSystemNotice = (text, _, _) => notice = text;
        switch (what)
        {
            case "online": browser.OnGroupMemberOnline(1, name); break;
            case "offline": browser.OnGroupMemberOffline(1, name); break;
            case "left": browser.OnMemberRemoved(1, name, 0); break;
            case "refused": browser.OnMemberRemoved(1, name, 1); break;
            case "invited": browser.OnMemberInvited(1, name, "Bea"); break;
            default:
                browser.Book.AddChat(new GroupChat { Oid = 3 }.With(PartyFixture.SelfCharacterId));
                browser.OnInvited(3, name, "Me");
                Assert.That(notice, Does.Contain("&lt;a href").And.Not.Contain("<a"));
                break;
        }
        Assert.That(Page(what == "invites me" ? 3 : 1).LastLine, Does.Contain("&lt;a href").And.Not.Contain("<a"));
    }
}
