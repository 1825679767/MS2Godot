using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The chat of a phone without a drawing, in pixels of a 3120x1440 screen of 512 dpi: two chat tabs and a group chat.</summary>
public class PhoneChatTests
{
    internal static readonly PhoneChatPlaces Right = new(new(2511, 471, 605, 141), new(706, 844, 524, 212), new(150, 0, 1256, 1440), 0, true, false, 1);
    static readonly PhoneChatPlaces Left = new(new(2511, 471, 605, 141), new(1890, 844, 524, 212), new(1720, 0, 1256, 1440), 0, false, false, 1);

    PhoneChat chat;
    PhoneTalkPage talk;
    PhoneGroupPage group;
    List<string> sent;
    int waiting;

    [SetUp]
    public void Make()
    {
        sent = [];
        waiting = 0;
        chat = new PhoneChat { Measure = s => s.Length * 20, Lay = html => new LaidLine(html), Translate = s => s };
        chat.GroupReport = (name, args) => { Note(name, args); if (name == "OnToggleDialog") Header(false); };
        chat.LinkPressed = (page, link) => sent.Add($"link({link})");
        chat.Place(Right);
        talk = chat.AddTalk(Note);
        talk.AddTab("Main", false, true);
        talk.AddTab("Combat", true, true);
        talk.SetAdditive(true);
        talk.SetTargets([new(0, null, "", false, 0, 0, "Local", "#ffffff"), new(7, null, "", false, 0, 0, "Party", "#8cafff"),
            new(11, "world", "", true, 30, 30, "World", "#46fdff")], () => 0);
        group = chat.AddGroup((name, args) => { Note(name, args); if (name == "OnHideDialog") Header(true); }, () => waiting);
        Header(true);
        group.ShowMembers([new(true, "", "Ann", "Lv.50"), new(false, "", "Bob", "Lv.60")]);
        chat.Advance(0);
        sent.Clear();
    }

    void Note(string name, object[] args) => sent.Add($"{name}({string.Join(",", args)})");
    void Header(bool minimized) => group.ShowHeader(new GroupChatHeader(50, minimized, false, "Friends", "2/20"));

    void Tap(double x, double y) { chat.MouseDown(x, y); chat.MouseUp(x, y, false); }
    void Tap(ChatRect r) => Tap(r.X + r.W / 2, r.Y + r.H / 2);
    void TapRow(string label)
    {
        for (int i = 0; i < chat.RowCount; i++) if (chat.Row(i).Label == label) { Tap(chat.RowRect(i)); return; }
        Assert.Fail($"no row {label}");
    }
    int GroupTab => chat.TabCount - 1;
    void OpenGroup() { chat.OpenOn(group); sent.Clear(); }
    void OpenGroupMenu() { OpenGroup(); Tap(chat.TabRect(GroupTab)); }
    void Expect(params string[] names) => Assert.That(sent, Is.EqualTo(names));

    /// <summary>Four rows need more height than the window has under its tabs while a keyboard is up: the menu goes up over the tabs.</summary>
    [TestCase(0, 1394)]
    [TestCase(780, 772)]
    public void AGroupsMenuShowsAllItsRowsAboveTheKeyboard(double keyboard, double end)
    {
        chat.Place(Right with { Room = new(150, 72, 1260, 1322), KeyboardTop = keyboard });
        OpenGroupMenu();
        Assert.That(chat.RowCount, Is.EqualTo(4));
        Assert.That(chat.ListRect.H, Is.EqualTo(4 * PhoneChatSizes.Row));
        Assert.That(chat.ListRect.Bottom, Is.LessThanOrEqualTo(end));
        Assert.That(chat.ListRect.Y, Is.GreaterThanOrEqualTo(72));
    }

    /// <summary>The list of a group's members lies over the lines and lets them through: they are not drawn while it is open, and
    /// drawn again when it closes. A menu covers a part of them only.</summary>
    [Test]
    public void TheLinesAreNotDrawnUnderTheMembers()
    {
        OpenGroupMenu();
        Assert.That(chat.LogShown);
        chat.TakeDirty();
        TapRow("$s_groupmessenger_show_userlist");
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.Members));
        Assert.That(chat.LogShown, Is.False);
        Assert.That(chat.TakeDirty() & PhoneChatDirty.Log, Is.EqualTo(PhoneChatDirty.Log));
        chat.CloseList();
        Assert.That(chat.LogShown);
        Assert.That(chat.TakeDirty() & PhoneChatDirty.Log, Is.EqualTo(PhoneChatDirty.Log));
    }

    /// <summary>A group chat's own value (100 from the start, which the original's window never shows) does not make its tab solid:
    /// the ground is the chat's, also when its option changes while the group is in sight.</summary>
    [Test]
    public void AGroupsTabIsAsSeeThroughAsTheChat()
    {
        talk.SetBackgroundAlpha(30);
        group.ShowHeader(new GroupChatHeader(100, false, false, "Friends", "2/20"));
        OpenGroup();
        Assert.That(chat.Shown, Is.SameAs(group));
        Assert.That(chat.GroundAlpha, Is.EqualTo(0.3));
        chat.TakeDirty();
        talk.SetBackgroundAlpha(70);
        Assert.That(chat.GroundAlpha, Is.EqualTo(0.7));
        Assert.That(chat.TakeDirty() & PhoneChatDirty.Frame, Is.EqualTo(PhoneChatDirty.Frame));
    }

    // ---- closed and open

    /// <summary>The line may stand beside the map, its button then in the middle of the left hand's room.</summary>
    [Test]
    public void AButtonInTheMiddleOfTheRoomIsAboveTheWindow()
    {
        chat.Place(Left with { Line = new(1913, 244, 605, 141) });
        chat.Open();
        Assert.That((chat.WindowRect.X, chat.WindowRect.Right), Is.EqualTo((1721, 2976)), "the whole room");
        Assert.That(chat.WindowRect.Y, Is.EqualTo(chat.BubbleRect.Bottom), "under the button");
        Assert.That(chat.WindowRect.Bottom, Is.EqualTo(952));
        chat.Place(Left);
        Assert.That(chat.WindowRect.Y, Is.EqualTo(260));
        Assert.That(chat.WindowRect.Right, Is.LessThanOrEqualTo(chat.BubbleRect.X), "beside the button");
    }

    [Test]
    public void ATapOnTheLineOrTheButtonOpensAndTheButtonCloses()
    {
        int opened = 0;
        chat.Opened += () => opened++;
        Assert.That(chat.IsOpen, Is.False);
        Tap(chat.StripRect);
        Assert.That(chat.IsOpen, Is.True);
        Tap(chat.BubbleRect);
        Assert.That(chat.IsOpen, Is.False);
        Tap(chat.BubbleRect);
        Assert.That((chat.IsOpen, opened), Is.EqualTo((true, 2)));
    }

    [Test]
    public void AFingerBesideTheWindowFoldsItAndEndsNothingThatIsClosed()
    {
        chat.PressedOutside();
        chat.Open();
        chat.OutsideBelongs = () => true;
        chat.PressedOutside();
        Assert.That(chat.IsOpen, Is.True, "a window of the chat was pressed");
        chat.OutsideBelongs = null;
        chat.PressedOutside();
        Assert.That(chat.IsOpen, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TheWindowStaysInItsRoomAndAboveTheKeyboard(bool rightHanded)
    {
        var places = rightHanded ? Right : Left;
        chat.Place(places);
        Assert.That((chat.WindowRect.Y, chat.WindowRect.Bottom), Is.EqualTo((260, 952)));
        chat.Place(places with { KeyboardTop = 780 });
        Assert.That((chat.WindowRect.Y, chat.WindowRect.Bottom), Is.EqualTo((260, 772)));
        Assert.That(chat.LogRect.H, Is.GreaterThanOrEqualTo(150), "three lines are seen while typing");
        Assert.That(rightHanded ? chat.WindowRect.X - places.Room.X : Math.Min(places.Room.Right, chat.BubbleRect.X) - chat.WindowRect.Right, Is.EqualTo(0));
        chat.Place(places with { KeyboardTop = 500 });
        Assert.That(chat.WindowRect.Bottom, Is.EqualTo(492));
        Assert.That(chat.LogRect.H, Is.GreaterThan(50), "a high keyboard moves the window up");
    }

    [Test]
    public void EverythingAFingerHitsIsSevenMillimetresWideAndHigh()
    {
        chat.Open();
        foreach (var places in new[] { Right, Left, Right with { KeyboardTop = 780 } })
        {
            chat.Place(places);
            var parts = new List<ChatRect> { chat.BubbleRect, chat.PlusRect, chat.TargetRect, chat.FieldRect, chat.EmoticonRect, chat.EmotionRect };
            for (int i = 0; i < chat.TabCount; i++) parts.Add(new(chat.TabRect(i).X, chat.TabsRect.Y, chat.TabRect(i).W, chat.TabsRect.H));
            Tap(chat.PlusRect);
            parts.Add(chat.RowRect(0));
            chat.CloseList();
            foreach (var r in parts) Assert.That(Math.Min(r.W, r.H), Is.GreaterThanOrEqualTo(141), r.ToString());
            foreach (var r in parts[1..^1]) Assert.That(r.X >= chat.WindowRect.X && r.Right <= chat.WindowRect.Right + 0.01
                && r.Y >= chat.WindowRect.Y && r.Bottom <= chat.WindowRect.Bottom + 0.01, r.ToString());
        }
    }

    // ---- the closed line

    [Test]
    public void TheNewestLineLosesItsMarkupAndKeepsItsColour()
    {
        chat.SetLatest("<font color='#8cafff'>[Party] <a href='event:userSelect,Ann'>[Ann]</a>: a &lt;b&gt; c</font><br>");
        Assert.That((chat.Latest, chat.LatestColor), Is.EqualTo(("[Party] [Ann]: a <b> c", 0x8CAFFFu)));
    }

    [Test]
    public void WhispersAndGroupLinesAreCountedUntilTheyAreSeen()
    {
        chat.WhisperCame();
        waiting = 2;
        group.AddLine(new GroupChatLine("other", "hi", "", "Ann", true));
        chat.Advance(0);
        Assert.That(chat.Unread, Is.EqualTo(3));
        Assert.That(chat.TabMarked(GroupTab), Is.True);
        Tap(chat.BubbleRect);
        Assert.That(chat.Unread, Is.EqualTo(2), "the whisper is in sight");
        waiting = 0;
        chat.SelectTab(GroupTab);
        Assert.That((chat.Unread, chat.TabMarked(GroupTab)), Is.EqualTo((0, false)));
        chat.WhisperCame();
        Assert.That(chat.Unread, Is.EqualTo(1), "a whisper is not seen in a group chat's tab");
    }

    [Test]
    public void FadingLinesAreFourAndGoAfterFourSeconds()
    {
        for (int i = 0; i < 5; i++) chat.AddFeed("line" + i);
        Assert.That(Enumerable.Range(0, 4).Select(chat.FeedText), Is.EqualTo(new[] { "line1", "line2", "line3", "line4" }));
        chat.Advance(3);
        Assert.That(chat.FeedAlpha(3), Is.EqualTo(1));
        chat.AddFeed("new");
        chat.Advance(0.6);
        Assert.That(chat.FeedAlpha(2), Is.EqualTo(0.5).Within(1e-6));
        chat.Advance(0.5);
        Assert.That(Enumerable.Range(0, 4).Select(chat.FeedText), Is.EqualTo(new[] { null, null, null, "new" }));
        chat.Advance(3);
        Assert.That(chat.Counting, Is.False, "nothing is left to fade");
    }

    // ---- the tabs of the chat

    [Test]
    public void AChatTabIsChosenAndItsMenuOpensWithASecondTap()
    {
        chat.Open();
        Tap(chat.TabRect(1));
        Expect("eventChangeTab(Combat)");
        sent.Clear();
        Tap(chat.TabRect(1));
        TapRow("$messenger_tab_setting");
        Tap(chat.TabRect(1));
        TapRow("$messenger_tab_delete");
        Expect("eventTabMenu(0)", "eventTabMenu(1)");
        chat.SelectTab(0);
        Tap(chat.TabRect(0));
        Assert.That(chat.RowCount, Is.EqualTo(1), "the first tab cannot be deleted");
    }

    [Test]
    public void AHeldTabOpensItsMenuOnce()
    {
        chat.Open();
        var r = chat.TabRect(0);
        chat.MouseDown(r.X + 5, r.Y + 5);
        chat.Advance(0.6);
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.TabMenu));
        chat.MouseUp(r.X + 5, r.Y + 5, false);
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.TabMenu));
    }

    /// <summary>A finger that stays on a line asks for the copy menu; null is "no link here", as the window tells it on a monitor.</summary>
    [TestCase("plain", null)]
    [TestCase("<a href='event:itemTooltip,1'>x</a>", "itemTooltip,1")]
    public void AHeldLineTellsItsLink(string html, string link)
    {
        var told = new List<string>();
        talk.LogRightClicked = (_, _, l) => told.Add(l);
        talk.ShowLines([.. Enumerable.Range(0, 30).Select(_ => new ChatViewLine(html, 0))], 17, true);
        chat.Open();
        chat.Advance(0);
        chat.MouseDown(chat.LogRect.X + 5, chat.LogRect.Y + chat.LogRect.H / 2);
        chat.Advance(0.6);
        Assert.That(told, Is.EqualTo(new[] { link }));
    }

    [Test]
    public void ManyTabsAreMovedByAFingerWhichChoosesNone()
    {
        for (int i = 0; i < 8; i++) talk.AddTab("Tab" + i, true, true);
        chat.Open();
        double x = chat.TabRect(1).X;
        chat.MouseDown(700, 350);
        chat.MouseMove(500, 350);
        chat.MouseUp(500, 350, false);
        Assert.That(chat.TabRect(1).X, Is.EqualTo(x - 200));
        Expect();
        chat.SelectTab(GroupTab);
        Assert.That(chat.TabRect(GroupTab).Right, Is.LessThanOrEqualTo(chat.TabsRect.Right + 0.01), "the chosen tab is in sight");
    }

    [Test]
    public void ThePlusMakesATabOrAGroupChat()
    {
        chat.OpenOn(group);
        sent.Clear();
        Tap(chat.PlusRect);
        TapRow("$s_groupmessenger_start_groupchat");
        Expect("OnCreateDefaultGroupMessenger()");
        sent.Clear();
        Tap(chat.PlusRect);
        TapRow("$s_tooltip_messenger_add_tab");
        Expect("OnHideDialog()", "eventAdditiveTab()");
        talk.SetAdditive(false);
        Tap(chat.PlusRect);
        Assert.That(chat.RowCount, Is.EqualTo(1), "no more tabs can be made");
    }

    [Test]
    public void TheTargetIsChosenFromItsList()
    {
        chat.Open();
        Tap(chat.TargetRect);
        Assert.That(chat.Row(2).Detail, Is.EqualTo("30"));
        TapRow("Party");
        Expect("eventPressSubjectTab()", "eventChangeTalkTarget()");
        Assert.That((talk.Chosen.Label, chat.List), Is.EqualTo(("Party", PhoneChatList.None)));
    }

    [Test]
    public void AFingerBesideAnOpenListOnlyClosesIt()
    {
        chat.Open();
        Tap(chat.TargetRect);
        sent.Clear();
        Tap(chat.EmotionRect);
        Assert.That(chat.List, Is.EqualTo(PhoneChatList.None));
        Expect();
        Tap(chat.EmotionRect);
        Expect("eventEmotion()");
    }

    [Test]
    public void LinesAreScrolledByAFingerAndALinkIsATap()
    {
        chat.Open();
        talk.ShowLines([.. Enumerable.Range(0, 30).Select(i => new ChatViewLine($"<a href='event:itemTooltip,{i}'>x</a>", 0))], 17, true);
        double x = chat.LogRect.X + 10, y = chat.LogRect.Bottom - 10;
        Assert.That(chat.ThumbRect.Bottom, Is.EqualTo(chat.LogRect.Bottom).Within(0.01));
        Tap(x, y);
        Expect("link(itemTooltip,29)");
        sent.Clear();
        chat.MouseDown(x, y - 100);
        chat.MouseMove(x, y);
        chat.MouseUp(x, y, false);
        Expect();
        Assert.That(talk.Log.FromEnd, Is.EqualTo(100));
        Assert.That(chat.ThumbRect.Bottom, Is.LessThan(chat.LogRect.Bottom));
        Tap(x, y);
        Expect("link(itemTooltip,27)");
    }

    [Test]
    public void AClosedChatLaysNoLineOut()
    {
        int laid = 0;
        chat.Lay = html => { laid++; return new LaidLine(html); };
        talk.ShowLines([new("a", 0), new("b", 0)], 17, true);
        Assert.That(laid, Is.EqualTo(0));
        chat.Open();
        Assert.That(laid, Is.EqualTo(2));
    }

    // ---- every callback of a group chat's window, and how a finger reaches it on a phone

    static readonly string[] GroupCallbacks =
    [
        "eventFocusIn", "OnHideDialog", "OnShowInviteDialog", "OnShowUserList", "OnHideUserList", "OnShowConfigDialog",
        "OnLeaveGroupMessenger", "OnBuildScrollingList", "eventTextInput", "scrollPosition", "OnPopupMenu",
        "eventChatEmoticonOpen", "eventChatEmoticonPush", "eventChatEmoticonFavorite",
    ];

    [TestCaseSource(nameof(GroupCallbacks))]
    public void AFingerReachesTheGroupCallback(string callback)
    {
        OpenGroup();
        switch (callback)
        {
            case "eventFocusIn" or "eventTextInput":
                var player = TakeField(group);
                Tap(chat.FieldRect);
                player.Key(0, 'x', true);
                Assert.That(group.InputText, Is.EqualTo("x"));
                break;
            case "OnHideDialog": Tap(chat.TabRect(0)); break;
            case "OnShowInviteDialog": OpenGroupMenu(); TapRow("$s_invitegroup_title"); break;
            case "OnShowUserList" or "OnBuildScrollingList": OpenGroupMenu(); TapRow("$s_groupmessenger_show_userlist"); break;
            case "OnHideUserList":
                OpenGroupMenu();
                TapRow("$s_groupmessenger_show_userlist");
                Tap(chat.PlusRect);
                break;
            case "OnShowConfigDialog": OpenGroupMenu(); TapRow("$s_groupmessenger_config"); break;
            case "OnLeaveGroupMessenger": OpenGroupMenu(); TapRow("$s_groupmessenger_exit"); break;
            case "scrollPosition":
                for (int i = 0; i < 30; i++) group.AddLine(new GroupChatLine("other", "hi", "", "Ann", true));
                chat.MouseDown(600, 600);
                chat.MouseMove(600, 760);
                chat.MouseUp(600, 760, false);
                break;
            case "OnPopupMenu":
                OpenGroupMenu();
                TapRow("$s_groupmessenger_show_userlist");
                TapRow("Ann");
                break;
            case "eventChatEmoticonOpen": Tap(chat.EmoticonRect); break;
            case "eventChatEmoticonPush":
                group.OpenEmoticonPreview([new(5, "a", 55, 55, false)]);
                Tap(chat.PreviewRect);
                break;
            case "eventChatEmoticonFavorite":
                group.OpenEmoticonPreview([new(5, "a", 55, 55, false)]);
                Tap(chat.PreviewRect.X + 20, chat.PreviewRect.Y + 20);
                Assert.That(sent[^1], Is.EqualTo("eventChatEmoticonFavorite(5,True)"));
                break;
        }
        Assert.That(sent.Select(s => s[..s.IndexOf('(')]), Does.Contain(callback));
    }

    static Player TakeField(PhoneChatPage page)
    {
        var p = new Player(new Runtime(), new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 3120, ["height"] = 1440 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject(),
        });
        page.TakeField(new NativeTextField(p, p.Stage, "m_input", 0)
        {
            Pens = s => [.. Enumerable.Range(0, s.Length + 1).Select(i => i * 20d)],
        });
        return p;
    }

    /// <summary>The list above is the one of the controller: a callback it takes and the list lacks has no way on a phone.</summary>
    [Test]
    public void TheListOfGroupCallbacksIsTheControllers()
    {
        string code = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ThisFile())!, "../../src/Ms2.Ui/Hud/GroupMessengerController.cs"));
        code = code[code.IndexOf("public override bool OnCallback(", StringComparison.Ordinal)..];
        code = code[..code.IndexOf("\n    }", StringComparison.Ordinal)];
        var taken = Regex.Matches(code, "case \"(\\w+)\":").Select(m => m.Groups[1].Value).ToArray();
        Assert.That(taken, Has.Length.GreaterThan(10));
        Assert.That(GroupCallbacks.Select(s => s.ToLowerInvariant()), Is.EquivalentTo(taken));
    }

    static string ThisFile([CallerFilePath] string path = null) => path;

    [Test]
    public void AFingerBesideTheWindowEndsTheTypingFirst()
    {
        TakeField(talk);
        chat.Open();
        Tap(chat.FieldRect);
        Assert.That(talk.InputFocused, Is.True);
        chat.PressedOutside();
        Assert.That((chat.IsOpen, talk.InputFocused), Is.EqualTo((true, false)));
        chat.PressedOutside();
        Assert.That(chat.IsOpen, Is.False);
    }

    [Test]
    public void AMemberIsAlsoReachedByTheNameInTheLog()
    {
        OpenGroup();
        group.AddLine(new GroupChatLine("other", "hi", "", "Ann", true));
        Tap(chat.LogRect.X + 10, chat.LogRect.Bottom - 10);
        Assert.That(sent[^1], Does.StartWith("OnPopupMenu(Ann,"));
    }

    [Test]
    public void AMemberWhoIsAwayIsShownAsSuch()
    {
        OpenGroupMenu();
        TapRow("$s_groupmessenger_show_userlist");
        Assert.That((chat.Row(0).On, chat.Row(1).On, chat.Row(1).Detail), Is.EqualTo((true, false, "Lv.60")));
    }

    [Test]
    public void OnlyTheGroupChatInSightIsNotMinimized()
    {
        Assert.That(group.Header.Minimized, Is.True);
        chat.OpenOn(group);
        Expect("OnToggleDialog(Friends)");
        sent.Clear();
        chat.Close();
        Expect("OnHideDialog()");
        sent.Clear();
        Header(false);      // its controller shows a new window by itself
        chat.Advance(0);
        Expect("OnHideDialog()");
    }

    [Test]
    public void AGroupChatThatIsLeftGivesItsPlaceToTheTabBeforeIt()
    {
        chat.OpenOn(group);
        chat.Remove(group);
        Assert.That((chat.IsOpen, chat.Shown, chat.TabCount), Is.EqualTo((true, (PhoneChatPage)talk, 2)));
    }

    [Test]
    public void ATabThatTakesTheDeletedOnesPlaceIsSeen()
    {
        talk.AddTab("Third", true, true);
        chat.SelectTab(1);
        talk.MarkWhisper(["Third"]);
        Assert.That(talk.Marked(2), Is.True);
        talk.RemoveTab(1);
        Assert.That((talk.TabLabel(talk.ChosenTab), talk.Marked(1)), Is.EqualTo(("Third", false)));
    }
}
