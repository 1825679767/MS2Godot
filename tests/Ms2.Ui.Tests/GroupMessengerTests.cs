using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIGroupMessengerBrowser / UIGroupMessenger (GroupMessengerBrowserController, GroupMessengerController): the window
/// slots and their cap, the talk logs' counts, the leave box, and with the movies (needs MS2_DATA) the fixture's windows,
/// the keys of the current window only, the typed line's send and an item link into the current window.
/// Texts are common ids ("c&lt;id&gt; {0}") or fixture names, so no language's strings.
/// </summary>
[DataFixture]
public class GroupMessengerTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static KeyTable keys { get => keysBySet.Value; set => keysBySet.Value = value; }
    static readonly PerDataSet<KeyTable> keysBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiModel Model()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
            keys = new KeyTable(packs, "en");
        }
        var m = new UiModel(tables) { Keys = keys };
        UiFixture.Apply(m);
        m.HasLocalPlayer = true;
        m.Player.Name = "Me";
        m.ServerTime = () => new DateTime(2026, 1, 1, 9, 5, 0);
        return m;
    }

    // per set: the two sets' builds run side by side, and one build's [SetUp] must not clear the other's errors
    static List<string> loadErrors => loadErrorsBySet.Value ??= new();
    static readonly PerDataSet<List<string>> loadErrorsBySet = new();

    static UiHost Load(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        loadErrors.AddRange(rt.Errors);
        return h;
    }

    readonly List<IOutPacket> sent = new();

    [SetUp]
    public void Reset() { sent.Clear(); loadErrors.Clear(); }

    GroupMessengerBrowserController Browser(UiModel m, Func<GroupMessengerController, bool> open = null)
    {
        var b = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x} {{0}}",
            LocalName = () => "Me",
            LocalCharacterId = () => PartyFixture.SelfCharacterId,
        };
        b.Names.Model = m;
        b.Names.ServerTime = () => 0;
        b.Book.Common = b.Common;
        b.Book.Send = sent.Add;
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.Book.ShownBox = () => null;
        b.Book.ShowBox = _ => { };
        b.OpenWindow = open ?? (_ => true);
        return b;
    }

    static GroupChat Chat(int oid) => new GroupChat { Oid = oid }.With(PartyFixture.SelfCharacterId);

    [Test]
    public void WindowsKeepToThreeSlotsAndReuseAFreedOne()
    {
        var b = Browser(new UiModel(null) { HasLocalPlayer = true });
        for (int oid = 1; oid <= 3; oid++) b.Book.AddChat(Chat(oid));
        b.OpenJoinedChatWindows();
        Assert.That(b.Windows.Select(w => (w.GroupId, w.Index)), Is.EqualTo(new[] { (1, 0), (2, 1), (3, 2) }));
        Assert.That(b.Windows.Select(w => w.Name), Is.EqualTo(new[] { "c5d0 {0} 1", "c5d0 {0} 2", "c5d0 {0} 3" }));
        Assert.That(b.OpenChatWindow(1, false, false), Is.False, "three windows: none more, the old one kept");
        Assert.That(b.FindWindowByGroupId(1), Is.Not.Null);
        b.CloseGroupWindow(2);
        Assert.That(b.FindWindowByGroupId(2), Is.Null);
        Assert.That(b.OpenChatWindow(9, false, false), Is.False, "no such chat");
        Assert.That(b.OpenChatWindow(2, false, false), Is.True);
        Assert.That(b.FindWindowByGroupId(2).Index, Is.EqualTo(1));
        // a window that did not open is not kept
        var refused = Browser(new UiModel(null) { HasLocalPlayer = true }, _ => false);
        refused.Book.AddChat(Chat(1));
        Assert.That(refused.OpenChatWindow(1, false, false), Is.False);
        Assert.That(refused.Windows, Is.Empty);
        // no local player: OpenJoinedChatWindows opens nothing
        var none = Browser(new UiModel(null));
        none.Book.AddChat(Chat(1));
        none.OpenJoinedChatWindows();
        Assert.That(none.Windows, Is.Empty);
    }

    /// <summary>The browser loads again when its drawing changes while playing: an open window stays the one it is.</summary>
    [Test]
    public void AnotherLoadKeepsTheOpenWindows()
    {
        int opened = 0;
        var b = Browser(new UiModel(null) { HasLocalPlayer = true }, _ => { opened++; return true; });
        b.Book.AddChat(Chat(1));
        b.Book.AddChat(Chat(2));
        b.OpenJoinedChatWindows();
        var before = b.Windows.ToArray();
        b.OpenJoinedChatWindows();
        Assert.That(b.Windows, Is.EqualTo(before));
        Assert.That(opened, Is.EqualTo(2), "no window was opened twice");
    }

    [Test]
    public void TalkLogsCountTheMinimizedLinesAndKeepFiftyOneReportLines()
    {
        var b = Browser(new UiModel(null) { HasLocalPlayer = true });
        b.Book.AddChat(Chat(1));
        b.OpenJoinedChatWindows();
        b.AddTalkLog(9, "a", "x", false, true);                       // no log: nothing
        Assert.That(b.LogsOf(9), Is.Empty);
        b.AddTalkLog(1, "a", "x", false, true);
        b.AddTalkLog(1, "a", "y", false, true);
        b.AddTalkLog(1, "a", "z", true, false);
        Assert.That(b.GetReadLineCount(1), Is.EqualTo(2));
        Assert.That(b.GetUnreadLineCount(1), Is.EqualTo(1));
        b.MarkChatRead(1);
        Assert.That(b.GetReadLineCount(1), Is.EqualTo(0));
        Assert.That(b.GetUnreadLineCount(1), Is.EqualTo(3));
        for (int i = 0; i < 60; i++) b.AddTalkLog(1, "a", "m" + i, false, false);
        Assert.That(b.LogsOf(1).Count, Is.EqualTo(63));
        Assert.That(b.LinesOf(1).Count, Is.EqualTo(51));
        Assert.That(b.LinesOf(1)[0], Does.EndWith("][Group][a] m9\n"));
        Assert.That(b.LinesOf(1).Last(), Does.Match(@"^\[[ \d]{2}:[ \d]{2}:[ \d]{2}\]\[Group\]\[a\] m59\n$"));
    }

    /// <summary>FUN_14194ce40 (uigroupmessenger.cpp:1287): a refused name is the checker's message in an OK box, before the test
    /// for another window of the name.</summary>
    [Test, NonParallelizable]
    [GameData]
    public void ARefusedWindowNameShowsTheCheckersMessage()
    {
        var before = MessageBoxQueue.Layer;
        MessageBoxQueue.Clear(0);
        var layer = new MessageBoxController();
        Load(layer, Model());
        MessageBoxQueue.Layer = layer;
        try { RefusedName(); }
        finally { MessageBoxQueue.Clear(0); MessageBoxQueue.Layer = before; }
    }

    void RefusedName()
    {
        var b = Browser(new UiModel(null) { HasLocalPlayer = true });
        b.CheckName = name => name == "bad" ? "refused" : null;
        b.Book.AddChat(Chat(7));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        Assert.That(w.NameTaken("good"), Is.False);
        Assert.That(MessageBoxQueue.Current(), Is.Null);
        Assert.That(w.NameTaken("bad"), Is.True);
        Assert.That((MessageBoxQueue.Current()?.Type, MessageBoxQueue.Current()?.Msg), Is.EqualTo(((int?)0, "refused")));
    }

    [Test]
    public void TheLeaveBoxSendsTheLeaveOnlyOnItsFirstButton()
    {
        var b = Browser(new UiModel(null) { HasLocalPlayer = true });
        b.Book.AddChat(Chat(7));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        Assert.That(w.OnMessageBox(null, 0, GroupMessengerController.ExitTag), Is.False, "msg 0 takes no tag");
        w.OnGroupMessage(null, GroupMessengerController.ExitTag, 1, null);
        Assert.That(sent, Is.Empty);
        w.OnGroupMessage(null, GroupMessengerController.ExitTag, 0, null);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatLeaveRequest(7, 0) }));
        w.OnGroupMessage(null, "groupList", 0, null);
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void AChatWindowTakesKeysOnlyAsTheCurrentName()
    {
        var m = Model();
        var log = new MessengerBrowser { Model = m };
        var c = new MessengerController(m.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, log);
        Load(c, m);
        log.MakeCurrent("another window");                             // a group window's focus (FUN_141482c80)
        Assert.That(c.OnKey(MessengerController.DikReturn, false), Is.False);
        log.MakeCurrent(c.Name);
        Assert.That(c.OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(loadErrors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMemberPopupOpensOnlyForAnotherMemberWithTheChatHistory()
    {
        // UIGroupMessenger::vfunc_28 (uigroupmessenger.cpp:694) OnPopupMenu(name, x, y) -> OpenMemberPopupMenu (@0x14194b440,
        // :981): the own name does nothing; a member gets the menu with the log's lines newest first, StripTags'd, ended
        // before the line that would take the text over 2000 characters; a name that is no member does nothing; returns 0
        var m = Model();
        var b = Browser(m);
        var chat = Chat(7);
        chat.AddMember(new GroupChatMember { State = 1, User = new PartyUser { Name = "Bea", AccountId = 900, CharacterId = 101 } });
        b.Book.AddChat(chat);
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        b.AddTalkLog(7, "Bea", "one", false, false);
        b.AddTalkLog(7, "Bea", "<font color='#ff0000'>two</font>", false, false);
        var calls = new List<(float X, float Y, long Account, long Character, string Name, string History)>();
        b.OpenMemberPopup = (x, y, account, character, name, history) => calls.Add((x, y, account, character, name, history));
        Assert.That(w.OnCallback("OnPopupMenu", new object[] { "Me", 1.0, 2.0 }), Is.False);
        Assert.That(w.OnCallback("OnPopupMenu", new object[] { "Nobody", 1.0, 2.0 }), Is.False);
        Assert.That(calls, Is.Empty, "the own name and a stranger open nothing");
        Assert.That(w.OnCallback("onpopupmenu", new object[] { "Bea", 30.0, 40.0 }), Is.False);
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That((calls[0].X, calls[0].Y, calls[0].Account, calls[0].Character, calls[0].Name), Is.EqualTo((30f, 40f, 900L, 101L, "Bea")));
        string two = b.LinesOf(7)[1].Replace("<font color='#ff0000'>", "").Replace("</font>", "");
        Assert.That(calls[0].History, Is.EqualTo(two + b.LinesOf(7)[0]), "newest line first, tags out");
        for (int i = 0; i < 30; i++) b.AddTalkLog(7, "Bea", new string('x', 100), false, false);
        calls.Clear();
        w.OnCallback("OnPopupMenu", new object[] { "Bea", 0.0, 0.0 });
        Assert.That(calls[0].History.Length, Is.LessThanOrEqualTo(2000).And.GreaterThan(1800), "the line over 2000 ends the history");
    }

    [Test]
    [GameData]
    public void TheEmoticonEventsToggleTheDialogAndSendTheStickerPackets()
    {
        // UIGroupMessenger::vfunc_28: eventChatEmoticonOpen = ToggleDialog(0x4f80); eventChatEmoticonPush = SendMessengerMode4
        // (ChatSticker 4 with the window's name); eventChatEmoticonFavorite = SetEmoticonFavorite (ChatSticker 5 / 6); an
        // emoticon the player cannot use sends nothing; each returns 0
        var m = Model();
        var b = Browser(m);
        b.Book.AddChat(Chat(7));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        var stickers = new List<ChatStickerRequest>();
        b.SendSticker = stickers.Add;
        int toggles = 0;
        Assert.That(w.OnCallback("eventChatEmoticonOpen", Array.Empty<object>()), Is.False, "no hook: nothing");
        b.ToggleEmoticonDialog = () => toggles++;
        Assert.That(w.OnCallback("eventChatEmoticonOpen", Array.Empty<object>()), Is.False);
        Assert.That(toggles, Is.EqualTo(1));
        Assert.That(w.OnCallback("eventChatEmoticonPush", new object[] { 5.0 }), Is.False);
        Assert.That(w.OnCallback("eventChatEmoticonFavorite", new object[] { 5.0, true }), Is.False);
        Assert.That(stickers, Is.Empty, "not usable");
        b.IsEmoticonUsable = id => id == 5;
        w.OnCallback("eventChatEmoticonPush", new object[] { 5.0 });
        w.OnCallback("eventChatEmoticonPush", new object[] { 6.0 });
        w.OnCallback("eventChatEmoticonFavorite", new object[] { 5.0, true });
        w.OnCallback("eventChatEmoticonFavorite", new object[] { 5.0, false });
        Assert.That(stickers.Select(s => (s.Mode, s.EmoticonId)), Is.EqualTo(new[] { (ChatStickerRequest.UseInGroup, 5), (ChatStickerRequest.Favorite, 5), (ChatStickerRequest.Unfavorite, 5) }));
        Assert.That(stickers[0].Window, Is.EqualTo(w.Name));
    }

    [Test]
    [GameData]
    public void TheGroupStampAnswerSendsTheEmoticonImageLineToItsWindow()
    {
        // CChatEmoticonCli::OnEmoticonSentInGroupMessenger (@0x140a39940): ChatStamp 4 names the window; FindWindowByName,
        // then its SendEmoticonImage (@0x14194afc0) sends "<img src='img://emoticon:id' vspace='v' size />" (size =
        // "width='w' height='h'" when either is set, else "") as GroupChat mode 10; an unknown emoticon or window sends nothing
        var m = Model();
        var b = Browser(m, w => { Load(w, m); return true; });
        b.Book.AddChat(Chat(7));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        var state = new Ms2.Ui.ChatEmoticons.ChatEmoticonState(m.Tables.ChatEmoticonData);
        var link = new Ms2.Ui.ChatEmoticons.ChatEmoticonLink(state, _ => { }, (_, _, _) => { }, null,
            (window, id) => b.FindWindowByName(window)?.SendEmoticonImage(id));
        link.Hook();
        var emos = m.Tables.ChatEmoticonData.Emoticons.ToList();
        var plain = emos.First(e => e.Width == 0 && e.Height == 0);   // the data sets' emoticons give no size
        state.Apply(new ChatStampMessage.GroupSent(plain.Id, w.Name));
        state.Apply(new ChatStampMessage.GroupSent(plain.Id, "no such window"));
        state.Apply(new ChatStampMessage.GroupSent(0xffffffff, w.Name));
        var expected = new List<IOutPacket> { new GroupChatTalkRequest($"<img src='img://emoticon:{plain.Id}' vspace='{plain.VSpace}'  />", 7) };
        if (emos.FirstOrDefault(e => e.Width != 0 || e.Height != 0) is { } sized)
        {
            state.Apply(new ChatStampMessage.GroupSent(sized.Id, w.Name));
            expected.Add(new GroupChatTalkRequest(
                $"<img src='img://emoticon:{sized.Id}' vspace='{sized.VSpace}' width='{sized.Width}' height='{sized.Height}' />", 7));
        }
        Assert.That(sent, Is.EqualTo(expected));
        link.Unhook();
        state.Apply(new ChatStampMessage.GroupSent(plain.Id, w.Name));
        Assert.That(sent, Has.Count.EqualTo(expected.Count), "unhooked");
    }

    [Test]
    [GameData]
    public void APickForTheWindowShowsThePreviewAndPutsTheWindowOnTop()
    {
        // UIGroupMessenger::OnChatEmoticonSelected (@0x14194a6f0): a usable pick for this window opens the preview
        // (OpenEmoticonPreview) and then SetTopMostLayer, whose movie side sends OnTopMostLayer; an unusable one does nothing
        var m = Model();
        var hosts = new Dictionary<GroupMessengerController, UiHost>();
        var b = Browser(m, w => { hosts[w] = Load(w, m); return true; });
        b.Book.AddChat(Chat(7));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        var p = hosts[w].Player;
        var inner = p.External;
        int topMost = 0;
        p.External = (ev, a) => { if (a.Length > 0 && Rt.ToString(a[0]) == "OnTopMostLayer") topMost++; return inner(ev, a); };
        var state = new Ms2.Ui.ChatEmoticons.ChatEmoticonState(m.Tables.ChatEmoticonData) { Now = () => 1000 };
        b.ChatEmoticons = state;
        var e = m.Tables.ChatEmoticonData.Emoticons.First();
        w.OnChatEmoticonSelected(w.Name, e.Id);
        Assert.That(topMost, Is.EqualTo(0), "not owned: nothing");
        state.AddGroup(e.GroupId, 5000);
        w.OnChatEmoticonSelected(w.Name, e.Id);
        Assert.That(topMost, Is.EqualTo(1));
        Assert.That(loadErrors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMemberPopupIsMenuTypeSixWithTheHistoryAndTheReportItem()
    {
        // UIPopUpMenu::OpenForUserEntry (@0x141a7f890): m_108 = the history; FUN_141a7f090 with the info (mode 3, 0x635e, 0,
        // ""): no local player, nothing; m_110 = 6 (ReportUser reads it for CUserReportData 1 with the history); then
        // OpenFromCharName, whose mode 2 takes the member as online, so the report item is listed for an offline one too
        var m = Model();
        var c = new PopupMenuController { SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "" };
        Load(c, m);
        c.OpenForGroupMember(10, 20, 900, 101, "Bea", "two\none", null);
        Assert.That(c.IsClosed, Is.True, "no local player");
        c.OpenForGroupMember(10, 20, 900, 101, "Bea", "two\none", m.Player);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.MenuKind, c.ReportHistory, c.Target.Name, c.Target.CharacterId, c.Target.Online),
            Is.EqualTo((PopupMenuController.GroupMemberMenuKind, "two\none", "Bea", 101L, true)));
        Assert.That(c.Items, Does.Contain(PopupMenuController.Report));
        c.ClosePopup();
        Assert.That(loadErrors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheEmotionButtonTogglesTheDynamicActionDialog()
    {
        // UIMessenger::vfunc_28 (uimessenger.cpp:4052-4055): eventEmotion is CUIService::ToggleDialog(0x4e7a), then return 0
        var m = Model();
        var log = new MessengerBrowser { Model = m };
        var c = new MessengerController(m.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, log);
        Assert.That(c.OnCallback("eventEmotion", Array.Empty<object>()), Is.False);       // no hook: nothing
        int toggles = 0;
        log.ToggleDynamicAction = () => toggles++;
        Assert.That(c.OnCallback("eventEmotion", Array.Empty<object>()), Is.False);
        Assert.That(toggles, Is.EqualTo(1));
    }

    /// <summary>
    /// The browser's place through window resizes, against the client's arithmetic worked out from the movie's height h alone:
    /// UIGroupMessengerBrowser::vfunc_43 (uigroupmessenger.cpp:1513) places the dialog by its align type and offsets (align 7 is
    /// (0, stage height - h), offsets added), then UIDialog::FUN_141926620 (uidialog.cpp:1056) takes the align type and offsets back
    /// from the place by the quadrant against half the stage. The opening offset (0, -300) keeps the dialog in the lower half of a
    /// 1920x1080 stage but not of a 1280x720 one (y 326 against 360), so there the align turns to 5 with offset (0, 326); the
    /// 960x540 step reads the same y as the lower half again (align 7, offset y + h - 540), and growing back to 1280x720 then
    /// puts it lower than the first 1280x720 place. That is the client's own result, not a drift of the port: h does not change.
    /// </summary>
    [Test]
    [GameData]
    public void TheBrowserKeepsTheClientsPlaceThroughResizes()
    {
        var m = Model();
        var b = Browser(m);
        var h = Load(b, m);
        double Num(string n) => Rt.ToNumber(h.Get(h.Entity, n));
        b.LayoutAndClear(1920, 1080);
        int height = (int)Math.Ceiling(Num("height"));
        Assert.That(height, Is.GreaterThan(0));
        Assert.That(Num("height"), Is.EqualTo(height), "a whole height, so the placing and the re-deriving read the same h");
        // the client's model: the align type and offset, and the y the align puts the dialog at
        int align = 7; double offY = -300;
        double ow = 1920, oh = 1080;
        var places = new List<string>();
        foreach (var (w, sh) in new[] { (1920.0, 1080.0), (1280.0, 720.0), (960.0, 540.0), (1280.0, 720.0), (1920.0, 1080.0) })
        {
            h.Player.StageW = w; h.Player.StageH = sh;
            b.RestoreDevice(ow, oh, w, sh);
            b.LayoutAndClear(w, sh);
            ow = w; oh = sh;
            double y = (align == 5 ? 0 : sh - height) + offY;                  // vfunc_2: top for 5, bottom for 7 (x stays at 0)
            Assert.That(Num("x"), Is.Zero, $"{w}x{sh} x");
            Assert.That(Num("y"), Is.EqualTo(y), $"{w}x{sh} y with align {align}, offset {offY}");
            Assert.That(Num("height"), Is.EqualTo(height), $"{w}x{sh} height");
            align = y <= sh * 0.5 ? 5 : 7;                                     // FUN_141926620 with x = 0: the top or the bottom half
            offY = align == 5 ? y : y + height - sh;
            places.Add($"{w}x{sh}: y {y}, then align {align} offset {offY}");
        }
        // the shrink to 1280x720 flips the quadrant: the 960x540 step flips it back, so the way back up ends below the first 1280x720 place
        Assert.That(places[1], Does.Contain("align 5"), string.Join("; ", places));
        Assert.That(places[2], Does.Contain("align 7"), string.Join("; ", places));
    }

    [Test]
    [GameData]
    public void TheFrameProcessCopiesNoQueue()
    {
        // Process runs every frame: past each line's own colouring and window lookup it allocates nothing (no copy of the queue)
        var m = Model();
        var b = Browser(m);
        Load(b, m);
        const int lines = 200;
        void Queue() { for (int i = 0; i < lines; i++) b.QueueTalkLog(99, "Al", "hi"); }   // no window for chat 99
        Queue(); b.Process();                                          // warm up
        long colour = Alloc.Least(() => { for (int i = 0; i < lines; i++) { b.ColorItemLinks("hi"); b.FindWindowByGroupId(99); } });
        long QueuedProcess()                                           // the queue is filled outside the count
        {
            Queue();
            long start = GC.GetAllocatedBytesForCurrentThread();
            b.Process();
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
        long process = Alloc.Least(QueuedProcess);
        Assert.That(process, Is.LessThanOrEqualTo(colour + 256), $"Process {process} B, per-line work {colour} B");
        Assert.That(Alloc.Least(() => { b.Process(); }), Is.Zero, "an empty queue");
    }

    [Test]
    [GameData]
    public void TheFixtureWindowsLoadShowTheirLinesAndSendTheTypedLine()
    {
        var m = Model();
        var hosts = new Dictionary<GroupMessengerController, UiHost>();
        var b = Browser(m, w => { hosts[w] = Load(w, m); return true; });
        GroupChatFixture.Apply(b.Book, m.Player);
        var bh = Load(b, m);
        Assert.That(b.Windows.Select(w => w.GroupId), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(hosts.Count, Is.EqualTo(2));
        b.Process();                                                   // the queued lines to their windows
        Assert.That(b.LogsOf(1).Select(l => l.Text), Is.EqualTo(new[] { "1", "2", "3" }));
        Assert.That(b.LogsOf(2).Select(l => l.Text), Is.EqualTo(new[] { "4" }));
        // the window list: one row per window
        Assert.That(b.Windows.Select(w => w.Name), Is.EqualTo(new[] { "c5d0 {0} 1", "c5d0 {0} 2" }));

        var w1 = b.FindWindowByGroupId(1);
        var w2 = b.FindWindowByGroupId(2);
        var h1 = hosts[w1];
        var input = (AsObject)h1.Child("m_textInput");
        Assert.That(input, Is.Not.Null);
        b.Names.MakeCurrent(w2.Name);
        Assert.That(w1.OnKey(MessengerController.DikReturn, false), Is.False, "not the current window");
        b.Names.MakeCurrent(w1.Name);
        Assert.That(w1.OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(w1.InputActive, Is.True);
        h1.Set(h1.Get(input, "textField"), "text", "  hello <b> ");
        Assert.That(w1.OnKey(MessengerController.DikReturn, false), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatTalkRequest("hello &lt;b&gt;", 1) }));
        Assert.That(w1.InputActive, Is.False);

        // an item link from the chat log (FUN_140d2d060) reaches the current group window only (FUN_141953660)
        b.Names.GroupLink = b.LinkToCurrent;
        b.Names.MakeCurrent(w2.Name);
        b.Names.LinkItem(15000001, 1, 7);
        Assert.That(w2.InputHistory.Count, Is.EqualTo(1));
        Assert.That(w1.InputHistory, Is.Empty);
        Assert.That(Rt.ToString(hosts[w2].Get(hosts[w2].Child("m_textInput"), "text")), Does.EndWith("] "));

        // the leave answer: the chat's removal closes its window
        b.Book.Apply(new GroupChatRemove(2));
        Assert.That(b.FindWindowByGroupId(2), Is.Null);
        Assert.That(b.ListedWindowCount, Is.EqualTo(1));

        // a chat made after the browser loaded (OnChatCreated): its window's load lists it in the browser
        b.Book.AddChat(Chat(6));
        b.OnChatCreated(6);
        Assert.That(b.FindWindowByGroupId(6), Is.Not.Null);
        Assert.That(b.ListedWindowCount, Is.EqualTo(2));
        Assert.That(bh.RT.Errors, Is.Empty);
        Assert.That(loadErrors, Is.Empty);
    }

    /// <summary>Another member's line is shown as typed: its markup (a web link) is no live link, a server item link stays.</summary>
    [Test]
    [GameData]
    public void AMembersMarkupInAGroupLineIsShownAsText()
    {
        var m = Model();
        var hosts = new Dictionary<GroupMessengerController, UiHost>();
        var b = Browser(m, w => { hosts[w] = Load(w, m); return true; });
        b.Book.AddChat(Chat(1));
        var bh = Load(b, m);
        b.OpenJoinedChatWindows();
        b.QueueTalkLog(1, "Other", "<a href='event:externalWeb,http://example.invalid/x'>click</a> and " +
            "<A HREF=\"event:itemTooltip,1,2,3\">[Thing]</A>");
        b.QueueTalkLog(1, "<a href='event:externalWeb,http://example.invalid/n'>nm</a>", "plain words");
        b.Process();
        var h = hosts[b.FindWindowByGroupId(1)];
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(PlayerTextTests.Foreign(h.Player.Root), Is.Empty, "no web link in the group window");
        Assert.That(PlayerTextTests.LinkEvents(h.Player.Root), Does.Contain("itemTooltip"), "the item link stays live");
        Assert.That(PlayerTextTests.TypedFields(h.Player.Root), Is.Not.Empty, "the markup is drawn as text");
    }

    // ---- UIInviteGroupDialog -----------------------------------------------------------------------------------------

    readonly List<PartyMember> party = new();
    readonly List<BuddyInfo> friends = new();
    readonly List<int> opened = new();
    readonly List<MessageBoxData> boxes = new();

    static PartyMember PartyOf(long id, string name, bool offline) =>
        new() { User = new PartyUser { CharacterId = id, Name = name, Level = 10 }, Offline = offline };
    static BuddyInfo FriendOf(long id, string name, bool online) => new() { CharacterId = id, Name = name, Online = online, Level = 20 };

    /// <summary>Chat 1 of this character and character 100; the party has this character, 101 (offline) and 102, the
    /// friends 102 again, 100, 103 and 104 (offline).</summary>
    (GroupMessengerBrowserController, InviteGroupDialogController) Invite(UiModel m, Func<GroupMessengerController, bool> open = null)
    {
        party.Clear(); friends.Clear(); opened.Clear(); boxes.Clear();
        var b = Browser(m, open);
        b.Book.ShownBox = () => boxes.LastOrDefault();
        b.Book.ShowBox = boxes.Add;
        b.Book.AddChat(Chat(1).With(100, "Al"));
        party.AddRange(new[] { PartyOf(PartyFixture.SelfCharacterId, "Me", false), PartyOf(101, "Bea", true), PartyOf(102, "Cy", false) });
        friends.AddRange(new[] { FriendOf(102, "Cy", true), FriendOf(100, "Al", true), FriendOf(103, "Di", true), FriendOf(104, "Ed", false) });
        var d = new InviteGroupDialogController(b) { PartyMembers = () => party, Buddies = () => friends, BoxShown = () => false };
        b.FindInviteDialog = () => d;
        b.OpenDialog = opened.Add;
        b.OpenJoinedChatWindows();
        return (b, d);
    }

    [Test]
    [GameData]
    public void TheInviteDialogsCloseButtonClosesIt()
    {
        var m = Model();
        var (b, d) = Invite(m);
        UiHost h = null;
        b.OpenDialog = id => { opened.Add(id); h = Load(d, m); };
        b.FindWindowByGroupId(1).OnCallback("OnShowInviteDialog", Array.Empty<object>());
        var x = (AsDisplayObject)h.Child("m_close");
        var (px, py) = x.LocalToGlobal(x.width / 2, x.height / 2);
        h.Player.Click(px, py);
        for (int i = 0; i < 60; i++) h.Player.Tick();
        Assert.That(d.IsClosed, Is.True);
        Assert.That(d.GroupId, Is.EqualTo(0), "closed: the chat is forgotten");
    }

    [Test]
    public void TheWindowOpensTheInviteDialogForItsChatWhichListsThePartyThenFriendsNotInIt()
    {
        var (b, d) = Invite(new UiModel(null) { HasLocalPlayer = true });
        var w = b.FindWindowByGroupId(1);
        Assert.That(w.IsGroupMember(100), Is.True);
        Assert.That(w.IsGroupMember(101), Is.False);
        // no chat yet (m_180 0): only an id already listed is skipped
        Assert.That(d.CollectEntries().Select(e => e.Id), Is.EqualTo(new long[] { PartyFixture.SelfCharacterId, 101, 102, 100, 103, 104 }));
        Assert.That(w.OnCallback("OnShowInviteDialog", Array.Empty<object>()), Is.True);
        Assert.That(d.GroupId, Is.EqualTo(1));
        Assert.That(opened, Is.EqualTo(new[] { InviteGroupDialogController.UiId }));
        var entries = d.CollectEntries();
        Assert.That(entries.Select(e => (e.Id, e.Kind)), Is.EqualTo(new[] { (101L, 0), (102L, 1), (103L, 1), (104L, 0) }));
        Assert.That(entries.Select(e => e.Name), Is.EqualTo(new[] { "Bea", "Cy", "Di", "Ed" }));
        Assert.That(entries.Select(e => e.Info), Is.EqualTo(new[] { "c20 10", "c20 10", "c20 20", "c20 20" }));
        // the movie's OnInvite: one invite to the chat each
        Assert.That(d.OnCallback("OnInvite", new object[] { "Di" }), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatInviteRequest("Di", 1) }));
        // no invite dialog made: the window's call does nothing more
        b.FindInviteDialog = () => null;
        opened.Clear();
        Assert.That(w.OnCallback("OnShowInviteDialog", Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheInviteDialogListsTheOnlineRowsLimitsTheCountAndRefreshesWhileOpen()
    {
        var m = Model();
        UiHost h = null;
        InviteGroupDialogController d = null;
        var (b, dialog) = Invite(m);
        d = dialog;
        b.OpenDialog = id => { opened.Add(id); h = Load(d, m); };
        b.FindWindowByGroupId(1).OnCallback("OnShowInviteDialog", Array.Empty<object>());
        Assert.That(h, Is.Not.Null);
        object Rows() => h.Get(h.Get(h.Child("m_userList"), "dataProvider"), "length");
        Assert.That(Rt.ToNumber(Rows()), Is.EqualTo(2), "only kind 1: Cy and Di");
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_userList"), "rowCount")), Is.EqualTo(2));
        Assert.That(Rt.ToString(h.Get(h.Child("m_userCount"), "text")), Is.EqualTo("c48a 0"));

        // the checked rows and the chat's two members over 20: the button off and the box once
        var button = h.Child("m_inviteFromComunity");
        Assert.That(d.OnCallback("OnChangeUserCount", new object[] { 19u }), Is.False);
        Assert.That(Rt.ToString(h.Get(h.Child("m_userCount"), "text")), Is.EqualTo("c48a 19"));
        Assert.That(h.Get(button, "enabled"), Is.False);
        d.OnCallback("OnChangeUserCount", new object[] { 19u });
        Assert.That(boxes.Select(x => (x.Msg, x.Extra)), Is.EqualTo(new[] { ("c814 {0}", "c814 {0}") }));
        d.OnCallback("OnChangeUserCount", new object[] { 18u });
        Assert.That(h.Get(button, "enabled"), Is.True);

        // Enter invites the typed name
        Assert.That(d.OnKey(false), Is.False);
        h.Set(h.Child("m_textInput"), "text", "Fay");
        Assert.That(d.OnKey(true), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatInviteRequest("Fay", 1) }));
        // a player's streamer mode label in the field invites that player; "You" is a name someone may have
        sent.Clear();
        h.Set(h.Child("m_textInput"), "text", h.Model.StreamerNames.Label("Fay", false, true));
        Assert.That(d.OnKey(true), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatInviteRequest("Fay", 1) }));
        h.Set(h.Child("m_textInput"), "text", "Fay");
        d.BoxShown = () => true;
        Assert.That(d.OnKey(true), Is.True, "the input is focused");
        h.Set(h.Child("m_textInput"), "focused", false);
        Assert.That(d.OnKey(true), Is.False, "a box is shown and the input is not focused");
        Assert.That(sent.Count, Is.EqualTo(2));
        d.BoxShown = () => false;

        // an invite sent and a member online refresh the list
        friends.Add(FriendOf(105, "Fay", true));
        b.Book.Apply(new GroupChatInviteSent("Me", "Fay", 1));
        Assert.That(Rt.ToNumber(Rows()), Is.EqualTo(3));
        friends.Add(FriendOf(106, "Gus", true));
        b.OnGroupMemberOnline(1, "Al");
        Assert.That(Rt.ToNumber(Rows()), Is.EqualTo(4));

        // closed: the chat id cleared and no refresh
        d.Close();
        for (int i = 0; i < 60; i++) h.Player.Tick();
        Assert.That(d.GroupId, Is.EqualTo(0));
        Assert.That(d.IsClosed, Is.True);
        friends.Add(FriendOf(107, "Hal", true));
        b.OnMemberInvited(1, "Me", "Hal");
        Assert.That(Rt.ToNumber(Rows()), Is.EqualTo(4));
        Assert.That(loadErrors, Is.Empty);
    }

    [Test]
    public void CollectGuildMembersOrdersBetweenPartyAndFriendsAndSkipsDuplicates()
    {
        var (b, d) = Invite(new UiModel(null) { HasLocalPlayer = true });
        b.FindWindowByGroupId(1).OnCallback("OnShowInviteDialog", Array.Empty<object>());
        // Guild has: 100 (in chat -> skip), 102 (in party -> skip), 201 (online), 202 (offline), 103 (also in friends -> guild wins)
        var guild = new[]
        {
            new GuildMember { CharId = 100, Name = "Al", Level = 30, Offline = 0, Code = "a.png" },
            new GuildMember { CharId = 102, Name = "Cy", Level = 30, Offline = 0, Code = "c.png" },
            new GuildMember { CharId = 201, Name = "GuildOn", Level = 45, Offline = 0, F14 = 10, Code = "g1.png" },
            new GuildMember { CharId = 202, Name = "GuildOff", Level = 46, Offline = 1, F14 = 20, Code = "g2.png" },
            new GuildMember { CharId = 103, Name = "Di", Level = 50, Offline = 0, F14 = 10, Code = "d.png" },
        };
        d.GuildMembers = () => guild;
        d.ProfileImagePath = (id, code) => string.IsNullOrEmpty(code) ? "" : $"{id}:{code}";

        var entries = d.CollectEntries();
        // Order: party (101, 102), then guild (201, 202, 103), then remaining friends (104)
        Assert.That(entries.Select(e => (e.Id, e.Kind, e.Name)), Is.EqualTo(new[]
        {
            (101L, 0, "Bea"),
            (102L, 1, "Cy"),
            (201L, 1, "GuildOn"),
            (202L, 0, "GuildOff"),
            (103L, 1, "Di"),
            (104L, 0, "Ed"),
        }));
        Assert.That(entries[2].Image, Is.EqualTo("201:g1.png"));
        Assert.That(entries[2].Info, Is.EqualTo("c20 45"));
        Assert.That(entries[4].Info, Is.EqualTo("c20 50"), "guild entry precedes friend entry for id 103");
    }

    /// <summary>With nobody to invite the movie divides by the empty list's height and sets an infinite scale, which the
    /// client ignores (DisplayObjectBase::SetYScale, sfr_gfx_06.cpp:1272): the dialog's buttons still take the mouse.</summary>
    [Test]
    [GameData]
    public void TheInviteDialogWithNobodyToInviteStillClosesByItsButton()
    {
        var m = Model();
        var (b, d) = Invite(m);
        party.Clear();
        friends.Clear();
        UiHost h = null;
        b.OpenDialog = id => { opened.Add(id); h = Load(d, m); };
        b.FindWindowByGroupId(1).OnCallback("OnShowInviteDialog", Array.Empty<object>());
        Assert.That(d.CollectEntries(), Is.Empty);
        for (int i = 0; i < 60; i++) h.Player.Tick();
        var x = (AsDisplayObject)h.Child("m_close");
        var (px, py) = x.LocalToGlobal(x.width / 2, x.height / 2);
        h.Player.Click(px, py);
        for (int i = 0; i < 60; i++) h.Player.Tick();
        Assert.That(d.IsClosed, Is.True);
    }
}

static class GroupChatTestExtensions
{
    public static GroupChat With(this GroupChat c, long characterId, string name = "Me")
    {
        c.AddMember(new GroupChatMember { State = 1, User = new PartyUser { Name = name, CharacterId = characterId } });
        return c;
    }
}
