using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The message box movie (uimessagebox) run by its own ActionScript with UIMessageBox's C++ side and the message
/// box queue (needs MS2_DATA).</summary>
[NonParallelizable]
[DataFixture]
public partial class MessageBoxTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static IEnumerable<object> errors { get => errorsBySet.Value; set => errorsBySet.Value = value; }
    static readonly PerDataSet<IEnumerable<object>> errorsBySet = new();

    sealed class Listener : IMessageBoxListener
    {
        public readonly List<(int, string)> Answers = new();
        public bool Handled = true;
        public Action OnAnswer;
        public bool OnMessageBox(MessageBoxController sender, int button, string tag)
        {
            Answers.Add((button, tag));
            OnAnswer?.Invoke();
            return Handled;
        }
    }

    sealed class TimerListener : IMessageBoxListener, IMessageBoxTimerListener
    {
        public readonly List<string> Timed = new();
        public bool OnMessageBox(MessageBoxController sender, int button, string tag) => false;
        public void OnTimerComplete(MessageBoxController sender, string extra) => Timed.Add(extra);
    }

    static IEnumerable<TestCaseData> ClickOnlyBoxes()
    {
        yield return new TestCaseData("club create", (Func<Action<int>, MessageBoxData>)(a => ClubAnswerBox.Create("Create?", a)));
        yield return new TestCaseData("club invite", (Func<Action<int>, MessageBoxData>)(a => ClubAnswerBox.Create("Join?", a)));
        foreach (var tag in new[] { MicrogameManager.RpsRequestTag, MicrogameManager.DanceRequestTag })
            yield return new TestCaseData(tag, (Func<Action<int>, MessageBoxData>)(a => new MicrogameBox(tag, "Play?", "p", 0, 9, 20, 0).Create(a, "")));
        yield return new TestCaseData(MicrogameManager.BannerCloseTag,
            (Func<Action<int>, MessageBoxData>)(a => new MicrogameBox(MicrogameManager.BannerCloseTag, "Close?", "", 0, 0, 0, 0).Create(a, "")));
        foreach (int type in new[] { 1, 0x1a })   // the enchant, merge, gem and screenshot boxes' types
            yield return new TestCaseData("type " + type, (Func<Action<int>, MessageBoxData>)(a =>
            {
                var b = MessageBoxQueue.Create(type, "Sure?", null, "");
                b.Callback = (button, _) => { a(button); return true; };
                b.EnterAllowed = false;
                return b;
            }));
    }

    /// <summary>FUN_140d74b20: the terms box with the voucher check box (type 0x1c, the movie's MessageBoxTermsCoupon): both
    /// check boxes with their labels, the voucher's checked; its answer comes with the voucher's check.</summary>
    [Test]
    [GameData]
    public void TheCouponTermsBoxHasBothCheckBoxes()
    {
        var (h, c) = Load();
        int answer = -1;
        MessageBoxQueue.Agree(30);
        var box = MessageBoxQueue.ShowTermsCouponWithCallback(30, "T", "use it", "text", (b, _) => { answer = b; return true; });
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(box));
        Assert.That((box.Type, box.Title, box.Msg, box.Extra), Is.EqualTo((0x1c, "T", "text", "terms")));
        Assert.That((box.Check0, box.Check1), Is.EqualTo((MessageBoxData.Common(0x9d0), "use it")));
        var voucher = h.Get(Box(h), "m_checkbox1");
        Assert.That(voucher, Is.Not.Null, "the box with two check boxes");
        Assert.That((Rt.ToBoolean(h.Get(h.Get(Box(h), "m_checkbox0"), "selected")), Rt.ToBoolean(h.Get(voucher, "selected"))), Is.EqualTo((true, true)));
        h.Set(voucher, "selected", false);
        Click(h, "m_button0");
        Assert.That((answer, box.Check1Selected), Is.EqualTo((0, false)));
        Assert.That(errors, Is.Empty);
    }

    /// <summary>vfunc_13 @0x1419f7560 (uimessagebox.cpp:435-480): with Enter off the enter key, and so the pad's confirm button, is used
    /// up without an answer; the buttons (a mouse click, or the pad's cursor) and the cancel key still answer.</summary>
    [TestCaseSource(nameof(ClickOnlyBoxes))]
    [GameData]
    public void ABoxWithEnterOffIsAnsweredByItsButtonsAndByCancelOnly(string name, Func<Action<int>, MessageBoxData> make)
    {
        var (h, c) = Load();
        var got = new List<int>();
        void Answer(int button) { got.Add(button); MessageBoxQueue.Next(); }
        void Ticks(int n) { for (int i = 0; i < n; i++) h.Player.Tick(); }

        MessageBoxQueue.Show(make(Answer));
        Ticks(3);
        Assert.That(c.ProcessKey("enter"), Is.True, name);
        Assert.That(c.ProcessAction(KeyTable.ConfirmAction), Is.True, name);
        Assert.That(c.ProcessAction(KeyTable.InteractAction), Is.True, name);
        Ticks(3);
        Assert.That(got, Is.Empty, name + ": no confirm key answers");
        Assert.That(c.IsIdle, Is.False);
        Click(h, "m_button0");
        Ticks(3);
        Assert.That(got, Is.EqualTo(new[] { 0 }), name + ": the click on yes");

        got.Clear();
        MessageBoxQueue.Show(make(Answer));
        Ticks(3);
        Assert.That(c.ProcessAction(KeyTable.CancelAction), Is.True, name);
        Ticks(5);
        Assert.That(got, Is.EqualTo(new[] { 1 }), name + ": cancel is no");
    }

    /// <summary>UIBingoEventDialog::OnMessage (uibingoeventdialog.cpp:470-495) returns 0 on every path: its question goes on either
    /// answer, and the box waiting behind it is shown.</summary>
    [TestCase("m_button0"), TestCase("m_button1")]
    [GameData]
    public void TheBingoQuestionClosesOnEitherAnswer(string button)
    {
        var (h, _) = Load();
        var bingo = new BingoEventDialogController(new BingoBoard());
        var waiting = MessageBoxQueue.Create(1, "Behind it", null, "");
        MessageBoxQueue.Show(waiting);
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "Mark 5?", bingo, "0"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Click(h, button);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(waiting), "the question is still up");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>The movie draws a box on its popup canvas, beside its empty entity: what is measured, and where a finger looks for a
    /// button, is the box.</summary>
    [Test]
    [GameData]
    public void TheShownPartIsTheBoxNotTheEmptyEntity()
    {
        var (h, c) = Load();
        Assert.That(c.ShownPart, Is.Null, "no box is shown");
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "Sure?", null, ""));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(((AsDisplayObject)h.Entity).GetBounds(null).IsEmpty, "the entity stays empty");
        var box = Touch.WindowBounds.Shown(c.ShownPart, h.Player.StageW, h.Player.StageH);
        Assert.That(box.W, Is.GreaterThan(200.0));
        Assert.That(box.H, Is.GreaterThan(100.0));
        var own = c.ShownBounds();
        Assert.That((own.Width, own.Height), Is.Not.EqualTo((0.0, 0.0)));
        foreach (var name in new[] { "m_button0", "m_button1" })
        {
            var b = ((AsDisplayObject)h.Get(c.ShownPart, name)).GetBounds(null);
            double x = b.X + b.W / 2, y = b.Y + b.H / 2;
            Assert.That(Touch.WindowTargets.At(h.Player, c.ShownPart, c.Movie, x, y).Hit, Is.EqualTo(Touch.FingerHit.Risky), name);
            Assert.That(x, Is.InRange(own.X, own.X + own.Width), name);
            Assert.That(y, Is.InRange(own.Y, own.Y + own.Height), name);
        }
    }

    [Test]
    [GameData]
    public void ThePopupTimerCompleteGoesToATimerListenerWithTheExtraText()
    {
        var (h, c) = Load();
        var l = new TimerListener();
        var box = MessageBoxQueue.Create(0, "x", l, "leaveInField");
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnCallback("OnPopupTimerComplete", System.Array.Empty<object>());
        Assert.That(l.Timed, Is.EqualTo(new[] { "leaveInField" }));
    }

    [Test]
    public void TheCharacterBoxCarriesTheCardAndOtherTypesDoNot()
    {
        var box = MessageBoxQueue.Create(0x14, "x", new Listener(), "");
        box.SetCharacterInfo("Bo", "Lv 20 Job", "pic.png");
        var o = box.FillObj(false);
        Assert.That((o["charName"], o["charDetail"], o["profile"]), Is.EqualTo(("Bo", "Lv 20 Job", "pic.png")));
        var plain = MessageBoxQueue.Create(0, "x", new Listener(), "");
        plain.SetCharacterInfo("Bo", "d", "p");
        Assert.That(plain.FillObj(false).ContainsKey("charName"), Is.False);
    }

    [Test]
    [GameData]
    public void TheHyperLinkClickOpensTheBoxLinkInTheExternalBrowser()
    {
        var (h, c) = Load();
        var opened = new List<string>();
        h.Model.OpenExternalWeb = opened.Add;
        Assert.That(c.OnCallback("onHyperLinkClick", System.Array.Empty<object>()), Is.False, "no box: 0");
        var box = MessageBoxQueue.Create(0, "x", new Listener(), "");
        box.Flags |= 0x40;
        box.LinkTitle = "help";
        box.LinkUrl = "https://example.invalid/help";
        var obj = box.FillObj(false);
        Assert.That((obj["hyperLinkTitle"], obj["hyperLinkUrl"]), Is.EqualTo(("help", "https://example.invalid/help")));
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Assert.That(c.OnCallback("onHyperLinkClick", System.Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { "https://example.invalid/help" }));
        box.LinkUrl = "";
        Assert.That(c.OnCallback("onHyperLinkClick", System.Array.Empty<object>()), Is.True, "an empty link is taken and opens nothing");
        Assert.That(opened, Has.Count.EqualTo(1));
    }

    static (UiHost, MessageBoxController) Load(Func<string, string> translate = null, Func<string, bool> features = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var common = new GameStrings(packs, "en").Common();
        MessageBoxData.CommonByKey = common;
        var c = new MessageBoxController();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        errors = rt.Errors;
        p.StageW = 1280; p.StageH = 720;
        p.Translate = translate;
        var h = new UiHost(p, c, new UiModel(tables) { FeatureEnabledByName = features });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        MessageBoxQueue.Clear(0);
        // the load may have shown a box: these tests start with no layer held
        KeyInput.ReleaseAll();
        MessageBoxQueue.Layer = c;
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c);
    }

    Func<string, string> commonByKeyBefore;

    [SetUp]
    public void KeepCommonByKey() => commonByKeyBefore = MessageBoxData.CommonByKey;

    [TearDown]
    [GameData]
    public void Drop()
    {
        MessageBoxData.CommonByKey = commonByKeyBefore;
        foreach (var e in errors ?? Array.Empty<object>()) TestContext.WriteLine("  error: " + e);
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Layer = null;
        MessageBoxData.ClearModalessPosition();
        KeyInput.ReleaseAll();
    }

    /// <summary>MessageBoxFactory.getCurMsgBox: the last of m_msgBoxArray.</summary>
    static object Box(UiHost h)
    {
        var a = h.Get(h.Entity, "m_msgBoxArray");
        int n = Rt.ToInt32(h.Get(a, "length"));
        return n == 0 ? null : h.Get(a, (n - 1).ToString());
    }

    /// <summary>A click on the box's button with no frame after it (Click runs 5, past the 100 ms close tween).</summary>
    static void Press(UiHost h, string button)
    {
        var b = ((AsDisplayObject)h.Child(button, Box(h))).GetBounds(null);
        h.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
    }

    static void Click(UiHost h, string button)
    {
        var b = ((AsDisplayObject)h.Child(button, Box(h))).GetBounds(null);
        h.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        for (int i = 0; i < 5; i++) h.Player.Tick();
    }

    /// <summary>The imageYesNo box's text: m_contents' textField (MessageBoxImageYesNo.setBoxType).</summary>
    static string Text(UiHost h) => Rt.ToString(h.Get(h.Invoke(h.Child("m_contents", Box(h)), "getChildByName", "textField"), "text"));

    /// <summary>UIGroupMessengerBrowser FUN_141951f70 (uigroupmessenger.cpp:1784) and OnMessage's "groupList" (:1532), run by
    /// the box movie: with no chat the name makes one at once; with chats box 0x16 lists GetStringCommon(0x5d1) then the
    /// windows (FillGroupListObj's dropdownList), and its OK reaches the browser as UIMsg 0x7d1 (uimessagebox.cpp:872-890):
    /// a window's label invites the name to that chat, the first row makes a new one, a cancel sends nothing.</summary>
    [Test]
    [GameData]
    public void TheGroupListBoxInvitesTheNameToTheChosenChatOrMakesANewOne()
    {
        var (h, c) = Load();
        var sent = new List<IOutPacket>();
        var b = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x}", LocalName = () => "Me", LocalCharacterId = () => PartyFixture.SelfCharacterId,
        };
        b.Book.Common = b.Common;
        b.Book.Send = sent.Add;
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.OpenWindow = _ => true;
        b.Names.Model = new UiModel(null) { HasLocalPlayer = true };

        b.InviteOrCreate("Bo");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatCreateRequest("Bo") }), "no chat: Create");
        Assert.That(MessageBoxQueue.Current(), Is.Null);

        b.Book.AddChat(new GroupChat { Oid = 7 }.With(PartyFixture.SelfCharacterId));
        b.Book.AddChat(new GroupChat { Oid = 9 }.With(PartyFixture.SelfCharacterId));
        b.OpenJoinedChatWindows();
        var names = b.Windows.Select(w => w.Name).ToList();
        Assert.That(names, Has.Count.EqualTo(2));

        object Dropdown() => h.Get(Box(h), "m_dropdown");
        void Ask(int row)
        {
            sent.Clear();
            b.InviteOrCreate("Bo");
            var box = MessageBoxQueue.Current();
            Assert.That((box.Type, box.Msg, box.Extra, box.DefaultChoice), Is.EqualTo((0x16, "c81a", "groupList", "Bo")));
            Assert.That(box.Choices, Is.EqualTo(new[] { "c5d1" }.Concat(names)));
            for (int i = 0; i < 5; i++) h.Player.Tick();
            var dd = Dropdown();
            Assert.That(Rt.IsNullish(dd), Is.False, "the groupList box has m_dropdown");
            Assert.That(Rt.ToInt32(h.Get(h.Get(dd, "dataProvider"), "length")), Is.EqualTo(3));
            h.Set(dd, "selectedIndex", row);
            Assert.That(c.DropdownLabel(Box(h), "m_dropdown"), Is.EqualTo(row == 0 ? "c5d1" : names[row - 1]));
        }

        Ask(2);
        Click(h, "m_button0");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatInviteRequest("Bo", b.FindWindowByName(names[1]).GroupId) }),
            "a window's row invites the name to its chat");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "the box closed");

        Ask(0);
        Click(h, "m_button0");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatCreateRequest("Bo") }), "the first row makes a new chat");

        Ask(1);
        Click(h, "m_button1");
        Assert.That(sent, Is.Empty, "a cancel sends nothing");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "and closes the box");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>A group chat's name is free text, so one chat may be named like another one's streamer mode label ("Club 1"): the
    /// rename, the chosen row of the groupList box and the chat bar's toggle still mean the chat that was drawn.</summary>
    [Test]
    [GameData]
    public void AChatNamedLikeAnotherChatsLabelIsStillItself()
    {
        var (h, c) = Load();
        bool on = true;
        var sent = new List<IOutPacket>();
        var b = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x}", LocalName = () => "Me", LocalCharacterId = () => PartyFixture.SelfCharacterId,
        };
        b.Book.Common = b.Common;
        b.Book.Send = sent.Add;
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.OpenWindow = _ => true;
        b.Names.Model = new UiModel(null) { HasLocalPlayer = true, StreamerMode = () => on };
        b.Book.AddChat(new GroupChat { Oid = 7 }.With(PartyFixture.SelfCharacterId));
        b.Book.AddChat(new GroupChat { Oid = 9 }.With(PartyFixture.SelfCharacterId));
        b.OpenJoinedChatWindows();
        var first = b.FindWindowByGroupId(7);
        var second = b.FindWindowByGroupId(9);
        string firstName = first.Name, label = b.Names.Model.StreamerNames.GroupLabel(first.Name, true);

        void Edit(string text)
        {
            second.OnCallback("onShowConfigDialog", System.Array.Empty<object>());
            for (int i = 0; i < 5; i++) h.Player.Tick();
            if (text != null) Assert.That(c.SetInputText(MessageBoxQueue.Current(), text), Is.True);
            Click(h, "m_button0");
            Assert.That(MessageBoxQueue.Current(), Is.Null, "OK closes the edit box");
        }
        void InviteTo(int row, bool toggle)
        {
            sent.Clear();
            b.InviteOrCreate("Bo");
            for (int i = 0; i < 5; i++) h.Player.Tick();
            h.Set(h.Get(Box(h), "m_dropdown"), "selectedIndex", row);
            if (toggle) on = !on;
            Click(h, "m_button0");
        }

        string secondName = second.Name;
        Edit(null);
        Assert.That(second.Name, Is.EqualTo(secondName), "the drawn label left as it is keeps the name");
        Edit(label);
        Assert.That(second.Name, Is.EqualTo(label), "a typed name is that name");

        foreach (bool mode in new[] { false, true })
            foreach (bool toggle in new[] { false, true })
                foreach (var (row, gid) in new[] { (1, 7), (2, 9) })
                {
                    on = mode;
                    InviteTo(row, toggle);
                    Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatInviteRequest("Bo", gid) }), $"row {row}, mode {mode}, switched {toggle}");
                }

        on = false;
        bool was = first.Minimized;
        b.OnCallback("OnToggleDialog", new object[] { second.Name });
        Assert.That((first.Minimized, second.Minimized), Is.EqualTo((was, true)), "the bar's toggle");
        on = true;
        b.OnCallback("OnToggleDialog", new object[] { label });
        Assert.That((first.Minimized, second.Minimized), Is.EqualTo((!was, true)), "the same text is the other chat's label with the mode on");
        Assert.That(first.Name, Is.EqualTo(firstName));
        Assert.That(errors, Is.Empty);
    }

    /// <summary>UIGroupMessenger OnMessage (uigroupmessenger.cpp:555 @0x141949130): msg 0 takes no tag, so the edit box
    /// (0x15 "groupEdit") and the leave box (1 "groupExit") are answered as UIMsg 0x7d1 (uimessagebox.cpp:872-890), and
    /// each answer ends with FUN_14151f200: OK and Cancel both close the box; OK renames the window, a leave OK sends
    /// the leave.</summary>
    [Test]
    [GameData]
    public void TheGroupEditAndLeaveBoxesCloseOnEitherButton()
    {
        var (h, c) = Load();
        var sent = new List<IOutPacket>();
        var b = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x} {{0}}", LocalName = () => "Me", LocalCharacterId = () => PartyFixture.SelfCharacterId,
        };
        b.Book.Common = b.Common;
        b.Book.Send = sent.Add;
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.OpenWindow = _ => true;
        b.Names.Model = new UiModel(null) { HasLocalPlayer = true };
        b.Book.AddChat(new GroupChat { Oid = 7 }.With(PartyFixture.SelfCharacterId));
        b.OpenJoinedChatWindows();
        var w = b.FindWindowByGroupId(7);
        string before = w.Name;

        void Open(string callback)
        {
            w.OnCallback(callback, System.Array.Empty<object>());
            for (int i = 0; i < 5; i++) h.Player.Tick();
            Assert.That(MessageBoxQueue.Current(), Is.Not.Null, callback + " shows its box");
        }

        Open("onShowConfigDialog");
        Assert.That(MessageBoxQueue.Current().Extra, Is.EqualTo(GroupMessengerController.EditTag));
        Click(h, "m_button1");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "Cancel closes the edit box");
        Assert.That(w.Name, Is.EqualTo(before));

        Open("onShowConfigDialog");
        Assert.That(c.SetInputText(MessageBoxQueue.Current(), "Renamed"), Is.True);
        Click(h, "m_button0");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "OK closes the edit box");
        Assert.That(w.Name, Is.EqualTo("Renamed"));

        Open("onLeaveGroupMessenger");
        Click(h, "m_button1");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "No closes the leave box");
        Assert.That(sent, Is.Empty);
        Open("onLeaveGroupMessenger");
        Click(h, "m_button0");
        Assert.That(MessageBoxQueue.Current(), Is.Null, "Yes closes the leave box");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GroupChatLeaveRequest(7, 0) }));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void TypesTakeTheirButtonPresets()
    {
        MessageBoxData.CommonByKey = k => "#" + k;
        Assert.That(new MessageBoxData(1) is var y && (y.Btn0, y.Btn1) == ("#s_word_yes", "#s_word_no"));
        Assert.That(new MessageBoxData(0) is var o && (o.Btn0, o.Btn1, o.Sound) == ("#s_word_ok", "", "system_notice_error"));
        Assert.That(new MessageBoxData(0x17) is var x && (x.Btn0, x.Btn1, x.Sound) == ("#s_word_exit_yes", "#s_word_exit_no", "system_notice_confirm"));
        var obj = new MessageBoxData(0x18) { Extra = "t" }.FillObj(true);
        Assert.That(obj["boxType"], Is.EqualTo("vertical"));
        Assert.That(obj["extra"], Is.EqualTo("t"));
        Assert.That(obj.ContainsKey("textAlign"), Is.False, "align 4 sends none");
    }

    [Test]
    [GameData]
    public void ExitBoxOpensAndYesQuits()
    {
        var (h, c) = Load();
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "visible")), Is.False, "configUI hides the layer");
        int quit = 0;
        c.GameExit += () => quit++;
        var box = MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, null, "gameexit");
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "visible")), Is.True);
        Assert.That(Box(h), Is.Not.Null, "the factory made msgbox_imageYesNo");
        TestContext.WriteLine("box: " + Box(h) + " msg: " + Text(h));
        Assert.That(Text(h), Does.Contain("Exit the game?"));
        Click(h, "m_button1");
        Assert.That(quit, Is.EqualTo(0), "no keeps playing");
        Assert.That(c.IsIdle, Is.True, "HandleGameexitButton(1) uses the box up and it closes");
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, null, "gameexit");
        Click(h, "m_button0");
        Assert.That(quit, Is.EqualTo(1));
    }

    /// <summary>The field rename's quit box (CSceneStateGame::OnCharacterList @0x141731b20, scenestategame.cpp:6509-6529): common
    /// string 0x27 tagged "startbypass". Its OK in the login scene (UIMessageBox::HandleStartbypassButton @0x1419fb500,
    /// uimessagebox.cpp:1241-1262) shows the 0x20f box of common string 0xd28, as no BypassKey is kept; elsewhere it only closes.</summary>
    [Test]
    [GameData]
    public void TheFieldRenameBoxOkInTheLoginSceneShowsTheDisconnectBox()
    {
        var (h, c) = Load();
        int scene = Ms2.Ui.Hud.QuitFlow.LoginSceneId;
        c.SceneId = () => scene;
        string notice = MessageBoxData.Common(FieldRenameQuit.NoticeStringId);
        string next = FieldRenameQuit.NoBypassKeyText(MessageBoxData.Common);
        Assert.That(notice, Is.Not.Empty);
        Assert.That(next, Does.Contain(MessageBoxData.Common(FieldRenameQuit.SocketErrorStringId)));
        MessageBoxQueue.ShowCommon(FieldRenameQuit.NoticeStringId, 0, null, FieldRenameQuit.Tag);
        h.Player.Tick();
        Assert.That(c.CurrentBox?.Extra, Is.EqualTo(FieldRenameQuit.Tag));
        Assert.That(c.CurrentBox.Msg, Is.EqualTo(notice));
        Click(h, "m_button0");
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.Not.Null, "the OK shows the next box");
        Assert.That(c.CurrentBox.Msg, Is.EqualTo(next));
        Assert.That(c.CurrentBox.Extra, Is.Empty);
        Click(h, "m_button0");
        Assert.That(c.IsIdle, Is.True);

        scene = Ms2.Ui.Hud.QuitFlow.LobbySceneId;
        MessageBoxQueue.ShowCommon(FieldRenameQuit.NoticeStringId, 0, null, FieldRenameQuit.Tag);
        h.Player.Tick();
        Click(h, "m_button0");
        Assert.That(c.IsIdle, Is.True, "outside the login scene the OK only closes the box");
    }

    [Test]
    public void OnlyModeSevenResultOneQuitsTheField()
    {
        for (int mode = 0; mode < 256; mode++)
            foreach (int result in new[] { 0, 1, 2, 6, -1 })
                Assert.That(FieldRenameQuit.Quits((byte) mode, result), Is.EqualTo(mode == 7 && result == 1), $"mode {mode} result {result}");
    }

    /// <summary>UIMessageBox::vfunc_47 (@0x1419f7f00, uimessagebox.cpp:549) called by vfunc_8: a shown box takes the move channel
    /// (no move, jump, cast or pickup key) and the attack channel (the action keys), each unless the box and every queued one
    /// have the setting that frees it (m_20c for the move channel, modaless for the attack channel).</summary>
    [Test]
    [GameData]
    public void AShownBoxHoldsTheMoveAndAttackKeysAndGivesThemBack()
    {
        var (h, c) = Load();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)));
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, null, "gameexit");
        h.Player.Tick();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true)), "the box is up");
        Click(h, "m_button1");
        Assert.That(c.IsIdle, Is.True);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "closed: the keys are back");
    }

    static RequestFieldEnter FieldEnterPacket(int map, byte error = 0) => new(error, map, 0, 0, 0, 0, default, default, 0);

    /// <summary>A same-server field change closes nothing: the field load's UI call (UISceneEntity::vfunc_53) only forwards.</summary>
    [Test]
    [GameData]
    public void ANewFieldKeepsTheShownBoxAndItsKeys()
    {
        var (h, c) = Load();
        var l = new Listener();
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, l, "gameexit");
        h.Player.Tick();
        var entry = new Ms2.Net.FieldEntry();
        var r = FieldEnter.Take(entry, FieldEnterPacket(2000001), new BreakableObjects(), new LiftableObjects(), new LiftableTargetBoxes());
        Assert.That(r, Is.EqualTo(FieldEnterResult.NewField));
        h.Player.Tick();
        Assert.That(c.IsIdle, Is.False, "the field change leaves the box");
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true)), "the box still holds the keys");
        Assert.That(l.Answers, Is.Empty, "the listener heard nothing");
    }

    /// <summary>The scene changes (the state manager's switch, the game scene's OnLeave) close the shown box with the queue behind it.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void ASceneChangeClosesTheShownBoxAndTheQueue(bool stateChange)
    {
        var (h, c) = Load();
        var l = new Listener();
        MessageBoxQueue.ShowMessageBox("Second", 0x17, null, "second");
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, l, "gameexit");   // the one shown now (the newer box shows first)
        h.Player.Tick();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true)), "the box is up");
        if (stateChange) SceneChange.StateChanged(); else SceneChange.GameSceneLeft();
        h.Player.Tick();
        Assert.That(c.IsIdle, Is.True, "the box is closed");
        Assert.That(MessageBoxQueue.IsIdle, Is.True, "the queue is empty");
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "the keys are back");
        // FUN_14151f460(1) -> CloseAll(1): the movie's closeAll calls back OnClick for the shown box, so its listener hears button 1
        Assert.That(l.Answers, Is.EqualTo(new[] { (1, "gameexit") }), "the listener hears the close");
    }

    [Test]
    [GameData]
    public void ARefusedOrRepeatedFieldEnterKeepsTheShownBox()
    {
        var (h, c) = Load();
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, null, "gameexit");
        h.Player.Tick();
        var entry = new Ms2.Net.FieldEntry();
        Assert.That(FieldEnter.Take(entry, FieldEnterPacket(2000062, 5), new BreakableObjects(), new LiftableObjects(), new LiftableTargetBoxes()), Is.EqualTo(FieldEnterResult.Refused));
        Assert.That(c.IsIdle, Is.False, "a refused field enter leaves the box");
        MessageBoxQueue.Clear(1);
        Assert.That(FieldEnter.Take(entry, FieldEnterPacket(2000062), new BreakableObjects(), new LiftableObjects(), new LiftableTargetBoxes()), Is.EqualTo(FieldEnterResult.NewField));
        MessageBoxQueue.ShowMessageBox("Exit the game?", 0x17, null, "gameexit");
        h.Player.Tick();
        Assert.That(FieldEnter.Take(entry, FieldEnterPacket(2000062), new BreakableObjects(), new LiftableObjects(), new LiftableTargetBoxes()), Is.EqualTo(FieldEnterResult.LoadingAlready));
        Assert.That(c.IsIdle, Is.False, "a field enter while the field loads leaves the box");
    }

    [Test]
    [GameData]
    public void ABoxThatIsNotBlockingAndModalessHoldsNoKey()
    {
        var (h, c) = Load();
        var box = MessageBoxQueue.Create(1, "x", null, "tagA");
        box.NoInputBlock = true;                 // FUN_141a02460(1)
        box.Modaless = true;                     // SetModaless(1)
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "a party invite style box leaves the keys");
    }

    [Test]
    [GameData]
    public void AModalessBoxStillHoldsTheMoveKeysAndANoBlockBoxStillHoldsTheActionKeys()
    {
        var (h, c) = Load();
        var modaless = MessageBoxQueue.Create(1, "x", null, "tagB");
        modaless.Modaless = true;
        MessageBoxQueue.Show(modaless);
        h.Player.Tick();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, false)), "modaless frees the action keys only");
        MessageBoxQueue.Clear(0);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "CloseAll gives both back");
        var noBlock = MessageBoxQueue.Create(1, "y", null, "tagC");
        noBlock.NoInputBlock = true;
        MessageBoxQueue.Show(noBlock);
        h.Player.Tick();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, true)), "m_20c frees the move keys only");
    }

    [Test]
    [GameData]
    public void AReplacedBoxIsJudgedBeforeItJoinsTheQueueAndTheOldOneTakesTheKeysBackWhenItReturns()
    {
        var (h, c) = Load();
        MessageBoxQueue.ShowMessageBox("one", 0x17, null, "one");
        h.Player.Tick();
        var free = MessageBoxQueue.Create(1, "two", null, "two");
        free.NoInputBlock = true; free.Modaless = true;
        MessageBoxQueue.Show(free);                     // FUN_14151f150: ShowNow first, the replaced box joins the queue after
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(free));
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "the empty queue and a free box: no key held");
        MessageBoxQueue.Next();                          // FUN_14151f200: the shown box closes and the queued one is shown again
        Assert.That(c.CurrentBox?.Extra, Is.EqualTo("one"));
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true)), "the returning blocking box holds the keys");
    }

    [Test]
    [GameData]
    public void ABoxGivesItsKeysBackWhenTheBoxItWaitedOnWasTakenOutOfTheQueue()
    {
        var (h, c) = Load();
        MessageBoxData Free(string tag)
        {
            var b = MessageBoxQueue.Create(1, tag, null, tag);
            b.NoInputBlock = true; b.Modaless = true;
            return b;
        }
        var blocking = MessageBoxQueue.Create(0x17, "one", null, "one");
        MessageBoxQueue.Show(blocking);
        h.Player.Tick();
        MessageBoxQueue.Show(Free("two"));
        h.Player.Tick();
        MessageBoxQueue.Show(Free("three"));             // judged with "one" in the queue: the keys are held
        h.Player.Tick();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true)));
        MessageBoxQueue.Remove(blocking);                 // its owner takes it back (a request withdrawn, a field left)
        for (int i = 0; i < 4 && !c.IsIdle; i++) { MessageBoxQueue.Next(); h.Player.Tick(); }
        Assert.That(c.IsIdle, Is.True);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "no box shows: no key is held");
    }

    [Test]
    [GameData]
    public void ABoxWhoseMovieGoesGivesItsKeysBack()
    {
        var (h, _) = Load();
        MessageBoxQueue.ShowMessageBox("one", 0x17, null, "one");
        h.Player.Tick();
        Assert.That(KeyInput.Shared.MoveHeld, Is.True);
        h.Unload();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)));
    }

    /// <summary>The key pass over the panes (UISwfEntityManager::FUN_1422d1c20): the movie pane (layer 2) before the cinematic pane (layer 4).
    /// An opening has the cinematic's key mode on while its usm plays; Esc has to reach the movie's exit box and not only the cinematic's skip.</summary>
    [Test]
    public void TheMoviePaneAsksItsKeyBeforeTheCinematicPane()
    {
        var asked = new List<string>();
        Assert.That(FieldEsc.CutScenePanesKey(() => { asked.Add("movie"); return true; }, () => { asked.Add("cinematic"); return true; }), Is.True);
        Assert.That(asked, Is.EqualTo(new[] { "movie" }), "the movie takes the key; the cinematic is not asked");
        asked.Clear();
        Assert.That(FieldEsc.CutScenePanesKey(() => { asked.Add("movie"); return false; }, () => { asked.Add("cinematic"); return true; }), Is.True);
        Assert.That(asked, Is.EqualTo(new[] { "movie", "cinematic" }), "without the movie's box the cinematic's skip gets it");
    }

    /// <summary>UICutSceneMovie::vfunc_13 (@0x14190f510) and OnMessage (@0x14190f980): Esc asks box 0x88c while the exit
    /// button shows and no box is up; only its first button runs Exit (the Trigger request); the button stays visible.</summary>
    [Test]
    [GameData]
    public void EscAtACutSceneMovieAsksTheExitBoxAndOnlyYesSends()
    {
        var (h, c) = Load();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var movie = new CutSceneMovie(sent.Add);
        Assert.That(movie.AskExitOnEsc(), Is.False, "no movie, no box");
        movie.Start("Common/Common_Opening.usm", 7);
        Assert.That(movie.AskExitOnEsc(), Is.True);
        h.Player.Tick();
        Assert.That(c.IsIdle, Is.False, "the box is up");
        Assert.That(sent, Is.Empty, "nothing is sent before the answer");
        Assert.That(movie.AskExitOnEsc(), Is.False, "a box is up: the key is not taken");
        Click(h, "m_button1");
        Assert.That(sent, Is.Empty, "no: nothing is sent");
        Assert.That(movie.IsPlaying && movie.ExitShown, Is.True);
        Assert.That(c.IsIdle, Is.True);
        Assert.That(movie.AskExitOnEsc(), Is.True);
        h.Player.Tick();
        Click(h, "m_button0");
        Assert.That(sent.Count, Is.EqualTo(1), "yes: Exit sends the Trigger request");
        Assert.That(sent[0], Is.TypeOf<Ms2.Net.Packets.CutSceneExitTrigger>());
        Assert.That(movie.ExitShown, Is.True, "m_exit->vfunc_3(1): the button stays visible (it plays its hide)");
        Assert.That(c.IsIdle, Is.True);
        Assert.That(movie.IsPlaying, Is.True, "it plays on until the server's stop");
        Assert.That(movie.AskExitOnEsc(), Is.True, "the visible button asks again");
        movie.Stop();
        Assert.That(movie.AskExitOnEsc(), Is.False, "the stop takes the button with the movie");
        movie.PlayDefaultScene("Common/GoldusElevatorUP.usm");      // no id: the yes stops it at once
        Assert.That(movie.AskExitOnEsc(), Is.True);
        h.Player.Tick();
        Click(h, "m_button0");
        Assert.That((movie.IsPlaying, movie.ExitShown, sent.Count), Is.EqualTo((false, false, 1)), "no button is left without a movie");
    }

    /// <summary>Whole list: every swf cut scene the trigger scripts play (KMS and GMS2 data alike) skips with Esc and with the exit
    /// button. The pane's own m_exit shows once the movie plays; Esc (vfunc_13 @0x14190f510) and the button's onExit (vfunc_28
    /// @0x14190f840) ask box 0x88c; no sends nothing, yes sends the one Trigger request (Exit @0x141910220).</summary>
    [Test]
    [GameData]
    public void EveryTriggerSwfMovieSkipsWithEscAndTheExitButton()
    {
        var cutPacks = CutSceneMovieSwfTests.Open();
        var (h, box) = Load();
        var bad = new List<string>();
        foreach (var path in CutSceneMovieSwfTests.SwfPaths(cutPacks.packs))
        {
            var gfx = System.IO.Path.ChangeExtension(System.IO.Path.GetFileName(path), ".gfx").ToLowerInvariant();
            if (cutPacks.packs.FindByFileName("Resource/Gfx", gfx) == null) continue;     // not shipped: the loader errors, no pane to skip
            var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(cutPacks.src, cutPacks.packs);
            state.Start(path, 9);
            c.Play(path);
            for (int i = 0; i < 5; i++) p.Tick();
            MessageBoxQueue.Clear(0);
            h.Player.Tick();
            if (!state.AskExitOnEsc()) { bad.Add($"{path}: Esc is not taken while the button shows"); continue; }
            h.Player.Tick();
            if (box.IsIdle) { bad.Add($"{path}: Esc raised no box"); continue; }
            if (sent.Count != 0) bad.Add($"{path}: sent before the answer");
            Click(h, "m_button1");
            if (sent.Count != 0 || !box.IsIdle) bad.Add($"{path}: no sent {sent.Count} or left the box up");
            state.AskExitOnEsc(); h.Player.Tick();
            Click(h, "m_button0");
            if (sent.Count != 1 || sent[0] is not Ms2.Net.Packets.CutSceneExitTrigger) bad.Add($"{path}: Esc + yes sent {sent.Count}");
            // the button: onExit from the movie
            c.OnCallback("onExit", System.Array.Empty<object>()); h.Player.Tick();
            if (box.IsIdle) bad.Add($"{path}: onExit raised no box");
            else
            {
                Click(h, "m_button0");
                if (sent.Count != 2) bad.Add($"{path}: the button + yes sent {sent.Count} in all");
            }
            if (rt.Errors.Count > 0) bad.Add($"{path}: {rt.Errors.Count} errors, e.g. {rt.Errors[0]}");
            TestContext.Out.WriteLine($"{path}: Esc and onExit ask box 0x88c, yes sends {sent.Count} in all");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    [Test]
    [GameData]
    public void PricedSmartPushBoxHasARealNoButton()
    {
        // CSmartPush::vfunc_3 (smartpush.cpp:296-301): yes / no; only yes answers (FUN_140dcf800)
        var (h, c) = Load();
        var t = new SmartPushTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><push id='2' content='SafeWaterRiding' actionType='additionalEffect' actionValue='70000002' requireMerat='300' imgPath='w.png'/></ms2>"),
            _ => true);
        var sent = new List<(int, int, bool)>();
        var boxes = new List<MessageBoxData>();
        var n = new SmartPushNotices(t, k => k, (_, _) => "") { SendAnswer = (i, k, a) => sent.Add((i, k, a)), ShowBox = boxes.Add };
        var m = new SmartPushManager(t, n, k => k, new SmartPushField());
        m.OnPushClicked(2);                       // SafeWaterRiding costs 300 merat: base vfunc_3 0x20 box
        Assert.That(boxes.Count, Is.EqualTo(1));
        MessageBoxQueue.Show(boxes[0]);
        h.Player.Tick();
        Click(h, "m_button1");
        Assert.That(sent, Is.Empty, "no: nothing is sent, merat not spent");
        Assert.That(c.IsIdle, Is.True);
        MessageBoxQueue.Show(boxes[0]);
        Click(h, "m_button0");
        Assert.That(sent, Is.EqualTo(new[] { (2, 0, false) }), "yes answers");
    }

    [Test]
    public void WindowCloseOnTheLauncherQuitsAtOnce()
    {
        // the launcher is MS2Godot's own page before Logo: no confirm box there
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.LauncherSceneId), Is.False);
        int directQuits = 0;
        Assert.That(QuitFlow.HandleWindowClose(QuitFlow.LauncherSceneId, _ => "Quit now?", true, () => { }, () => directQuits++), Is.True);
        Assert.That(directQuits, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void WindowCloseConfirmsOutsideLoginAndQuitsOnYes()
    {
        // WindowService WM_CLOSE (windowservice.cpp:772-784): Login and Logo quit directly; Lobby/Create/Game confirm
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.LoginSceneId), Is.False);
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.LogoSceneId), Is.False);
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.LobbySceneId), Is.True);
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.CreateSceneId), Is.True);
        Assert.That(QuitFlow.ConfirmOnWindowClose(QuitFlow.GameSceneId), Is.True);

        var (h, c) = Load();
        int restores = 0, directQuits = 0, boxQuits = 0;
        c.GameExit += () => boxQuits++;

        // In-game WM_CLOSE restores display mode and opens the "gameexit" confirm box instead of quitting immediately
        bool closed = QuitFlow.HandleWindowClose(QuitFlow.GameSceneId, _ => "Quit now?", true, () => restores++, () => directQuits++);
        Assert.That(closed, Is.False);
        Assert.That(restores, Is.EqualTo(1));
        Assert.That(directQuits, Is.EqualTo(0));
        Assert.That(c.CurrentBox?.Extra, Is.EqualTo(QuitFlow.ExitTag));
        Assert.That(c.CurrentBox?.Type, Is.EqualTo(QuitFlow.ExitBoxType));

        // Repeated WM_CLOSE while the exit box is already shown does not stack a second exit box
        Assert.That(QuitFlow.HandleWindowClose(QuitFlow.GameSceneId, _ => "Quit now?", true, () => restores++, () => directQuits++), Is.False);
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(0));

        // Clicking No closes the box and stays in game
        Click(h, "m_button1");
        Assert.That(boxQuits, Is.EqualTo(0));
        Assert.That(c.IsIdle, Is.True);

        // WM_CLOSE again, then clicking Yes fires GameExit (SendRequestQuitAndDisconnect + exit)
        Assert.That(QuitFlow.HandleWindowClose(QuitFlow.GameSceneId, _ => "Quit now?", true, () => restores++, () => directQuits++), Is.False);
        Click(h, "m_button0");
        Assert.That(boxQuits, Is.EqualTo(1));

        // Login scene WM_CLOSE restores display mode and quits directly without a confirm box
        bool loginClosed = QuitFlow.HandleWindowClose(QuitFlow.LoginSceneId, _ => "Quit now?", true, () => restores++, () => directQuits++);
        Assert.That(loginClosed, Is.True);
        Assert.That(directQuits, Is.EqualTo(1));

        // Outside Login without a message box layer the client has no quit path: nothing runs
        Assert.That(QuitFlow.HandleWindowClose(QuitFlow.LobbySceneId, _ => "Quit now?", false, () => restores++, () => directQuits++), Is.False);
        Assert.That(directQuits, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ListenerAnswerClosesAndTheQueuedBoxReturns()
    {
        var (h, c) = Load();
        var first = new Listener();
        var second = new Listener();
        first.OnAnswer = MessageBoxQueue.Next;          // UIGameOptionDialog::OnMessage calls FUN_14151f200 first
        second.OnAnswer = MessageBoxQueue.Next;
        var a = MessageBoxQueue.ShowMessageBox("first", 1, first, "OnSave");
        var b = MessageBoxQueue.ShowMessageBox("second", 1, second, "OnClose");
        Assert.That(c.CurrentBox, Is.SameAs(b));
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(1), "the replaced box waits");
        Click(h, "m_button1");
        Assert.That(second.Answers, Is.EqualTo(new[] { (1, "OnClose") }));
        Assert.That(c.CurrentBox, Is.SameAs(a), "FUN_14151f200 shows the queued box again");
        Click(h, "m_button0");
        Assert.That(first.Answers, Is.EqualTo(new[] { (0, "OnSave") }));
        Assert.That(c.IsIdle, Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "visible")), Is.False);
    }

    [Test]
    [GameData]
    public void SameTagIsNotOpenedTwice()
    {
        var (h, c) = Load();
        var a = MessageBoxQueue.ShowMessageBox("x", 1, null, "t");
        MessageBoxQueue.ShowMessageBox("y", 1, null, "t");
        Assert.That(c.CurrentBox, Is.SameAs(a));
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ResetBoxHasThreeButtonsAndKeysReachTheMovie()
    {
        var (h, c) = Load();
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };
        var box = MessageBoxQueue.Create(0x18, "", l, "");
        box.SetButtonLabels("All", "This page", "Cancel");
        box.Title = "Reset";
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        foreach (var n in new[] { "m_button0", "m_button1", "m_button2" })
            TestContext.WriteLine(n + ": " + Rt.ToString(h.Get(h.Child(n, Box(h)), "label")));
        Assert.That(Rt.ToString(h.Get(h.Child("m_button2", Box(h)), "label")), Is.EqualTo("Cancel"));
        Assert.That(c.ProcessKey("escape"), Is.True);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        TestContext.WriteLine("escape answers: " + string.Join(",", l.Answers));
        Assert.That(l.Answers, Has.Count.EqualTo(1), "onEscapeKey answers the box");
        Assert.That(c.IsIdle, Is.True);
    }

    /// <summary>
    /// The AlreadyLogin box (CNetworkService::OnLoginResult 4 or 5, networkservice.cpp:1033-1036): type 0, tag alreadyReconnect, no
    /// listener. Its one button and Escape both reach HandleAlreadyReconnectButton (uimessagebox.cpp:1572-1577); the box can only
    /// be answered with the button the handler takes as the OK, so the login again always follows.
    /// </summary>
    [Test]
    [GameData]
    public void TheAlreadyLoginBoxAnswersItsOkToEveryKeyAndClick()
    {
        foreach (var how in new[] { "escape", "enter", "click" })
        {
            var (h, c) = Load();
            var answered = new List<int>();
            c.AlreadyReconnect += () => answered.Add(0);
            var box = LoginRefusalBox.Build(4, 0, "x");
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 3; i++) h.Player.Tick();
            if (how == "click") Click(h, "m_button0");
            else c.ProcessKey(how);
            for (int i = 0; i < 5; i++) h.Player.Tick();
            TestContext.WriteLine($"{how}: reconnects {answered.Count}, idle {c.IsIdle}");
            Assert.That(c.IsIdle, Is.True, how + " closes the box");
            Assert.That(answered, Has.Count.EqualTo(1), how + " answers the OK: the login again");
            MessageBoxQueue.Clear(0);
        }
    }

    /// <summary>
    /// GitHub issue 13: a focused field of the box holds the hotkeys and the move keys (CUIService::IsTextFieldFocused,
    /// uiservice.cpp:1364, asks main.gfx's IME manager, sfr_as3_20.cpp:347, which has no visibility test). The layer's movie stays
    /// drawn while idle, so every way a name box goes away has to take the focus with it, or the keys stay held after it.
    /// </summary>
    [Test]
    [GameData]
    public void EveryCloseOfANameBoxTakesItsFieldsFocus()
    {
        foreach (var how in new[] { "escape", "enter", "ok", "cancel", "clear", "replaced" })
        {
            var (h, c) = Load();
            var l = new Listener { OnAnswer = MessageBoxQueue.Next };
            var box = MessageBoxQueue.Create(5, "name", l, "t");
            box.SetInput(0, "", 16, 0, 0);
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 3; i++) h.Player.Tick();
            var tf = h.Get(h.Get(Box(h), "m_textInput"), "textField") as AsTextField;
            Assert.That(tf, Is.Not.Null, how + ": the box's field");
            h.Player.Stage.focus = tf;
            for (int i = 0; i < 3; i++) h.Player.Tick();
            h.Set(h.Get(Box(h), "m_textInput"), "text", "abc");
            for (int i = 0; i < 3; i++) h.Player.Tick();
            Assert.That(UiStage.TakesIme(h.Player.Focus), Is.True, how + ": the field has the focus");
            switch (how)
            {
                case "escape": case "enter": c.ProcessKey(how); break;
                case "ok": Click(h, "m_button0"); break;
                case "cancel": Click(h, "m_button1"); break;
                case "clear": MessageBoxQueue.Clear(0); break;
                case "replaced": MessageBoxQueue.ShowMessageBox("notice", 0, null, ""); break;
            }
            for (int i = 0; i < 8; i++) h.Player.Tick();      // past the 100 ms close tween
            TestContext.WriteLine($"{how}: idle {c.IsIdle}, focus {h.Player.Focus?.GetType().Name} onstage {(h.Player.Focus as AsDisplayObject)?.OnStage}");
            Assert.That(UiStage.TakesIme(h.Player.Focus), Is.False, how + ": the field kept the focus after the box went");
            MessageBoxQueue.Clear(0);
        }
    }

    /// <summary>UICharacterListDialog's delete box (uicharacterlistdialog.cpp:2239): CreateMessageBox(0xe, text, this,
    /// "deletePC"), SetInput(2, "", 0, 0, 0), SetCheckbox0(BlockFormat(7), 0). OnMessage @0x1418eb540 splits the answer's
    /// tag into "deletePC" and the typed name.</summary>
    [Test]
    [GameData]
    public void DeleteConfirmAnswersWithTheTypedName()
    {
        var (h, c) = Load();
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };
        var box = MessageBoxQueue.Create(0xe, "Delete the character Solo?", l, "deletePC");
        box.SetInput(2, "", 0, 0, 0);
        box.SetCheckbox0("Delete this character and their inventory", false);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        var mb = Box(h);
        TestContext.WriteLine("box: " + mb);
        h.Set(h.Get(mb, "m_textInput"), "text", "Solo");
        h.Set(h.Get(mb, "m_checkbox0"), "selected", true);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Click(h, "m_button0");
        TestContext.WriteLine("answers: " + string.Join(",", l.Answers));
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "deletePC,Solo") }));
        Assert.That(c.IsIdle, Is.True);
    }

    /// <summary>UICharacterCreateDialog's name box (uicameraeditdialog.cpp:2127): FUN_140d73e40(10, 1, 0, ""), SetInput(2,
    /// "", 12, 0, 0) and a callback; the callback reads the name with GetInputText, an empty name gets UpdateErrorMessage
    /// and keeps the box (the callback returns false).</summary>
    [Test]
    [GameData]
    public void NameBoxCallbackReadsTheInput()
    {
        var (h, c) = Load();
        var names = new List<string>();
        var box = MessageBoxQueue.CreateWithCallback("Enter a name", 10, (n, d) =>
        {
            var name = c.InputText(d);
            names.Add(n + ":" + name);
            if (n == 0 && name.Length == 0) { c.UpdateErrorMessage("Enter a name."); return false; }
            return true;
        });
        box.SetInput(2, "", 12, 0, 0);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Click(h, "m_button0");
        Assert.That(c.CurrentBox, Is.SameAs(box), "an empty name keeps the box");
        h.Set(h.Get(Box(h), "m_textInput"), "text", "Tester01");
        // the buttons' ButtonDelayTimer drops a click within 500 ms of the last one (MessageBoxBase, ButtonDelayTimer.onClickButton)
        for (int i = 0; i < h.Player.FrameRate; i++) h.Player.Tick();
        Click(h, "m_button0");
        Assert.That(names, Is.EqualTo(new[] { "0:", "0:Tester01" }));
        Assert.That(c.IsIdle, Is.True);
    }

    /// <summary>The forced rename box (FUN_1418f13f0, OnLoginToGame 0x31): no listener, so its "changeInvalidCharName,<typed>"
    /// answer goes to HandleChangeInvalidCharNameButton (uimessagebox.cpp:2119-2156): an empty name gets common string 0xd
    /// under the input and keeps the box, a name the checker refuses its message, a good one the request with the box's
    /// character id; any other button cancels.</summary>
    [Test]
    [GameData]
    public void TheRenameBoxChecksTheNameThenSendsIt()
    {
        var (h, c) = Load();
        var sent = new List<(long, string)>();
        int cancels = 0;
        c.CharacterNameError = n => n == "Bad" ? "This name cannot be used." : null;
        c.RenameInvalidName += (id, n) => sent.Add((id, n));
        c.RenameInvalidNameCancelled += () => cancels++;
        var box = InvalidNameRename.Create(20000000042, MessageBoxData.CommonByKey);
        Assert.That(box.Msg, Is.Not.Empty, "s_char_rename_input");
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        void Wait() { for (int i = 0; i < h.Player.FrameRate; i++) h.Player.Tick(); }

        Click(h, "m_button0");
        Assert.That(c.CurrentBox, Is.SameAs(box), "an empty name keeps the box");
        TestContext.WriteLine($"empty: '{SafeError(h)}'");
        h.Set(h.Get(Box(h), "m_textInput"), "text", "Bad");
        Wait();
        Click(h, "m_button0");
        Assert.That(c.CurrentBox, Is.SameAs(box), "a refused name keeps the box");
        Assert.That(sent, Is.Empty);
        h.Set(h.Get(Box(h), "m_textInput"), "text", "Neu");
        Wait();
        Click(h, "m_button0");
        Assert.That(sent, Is.EqualTo(new[] { (20000000042L, "Neu") }));
        Assert.That(cancels, Is.Zero);
        Assert.That(c.IsIdle, Is.True);

        var again = InvalidNameRename.Create(7, MessageBoxData.CommonByKey);
        MessageBoxQueue.Show(again);
        h.Player.Tick();
        Wait();
        Click(h, "m_button1");
        Assert.That(cancels, Is.EqualTo(1));
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(c.IsIdle, Is.True);
    }

    static string SafeError(UiHost h)
    {
        try { return Rt.ToString(h.Get(h.Get(Box(h), "m_errorMsg"), "text")); } catch (Exception e) { return e.GetType().Name; }
    }

    /// <summary>The name box's field takes any character: CommonTextField.setInpuCharName gives it the restrict set
    /// CommonTextField.init built, and the client runs that init (Main.addedToStage, CommonInit.init) after Common.init
    /// cleared m_getFormatFunction and before main registers it (gfxmoviemain.cpp:106-114), so the translator's
    /// "$s_common_text_restrict" is not read and the set is null. The name box's maxChars of 12 still holds.</summary>
    [Test]
    [GameData]
    public void NameBoxTakesAnyCharacter()
    {
        var (h, _) = Load(k => k == "$s_common_text_restrict" ? "0-9a-zA-Z" : k);
        var box = MessageBoxQueue.CreateWithCallback("Enter a name", 10, (n, d) => true);
        box.SetInput(2, "", 12, 0, 0);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        var input = h.Get(Box(h), "m_textInput");
        var tf = (AsTextField)h.Get(input, "textField");
        for (int i = 0; i < h.Player.FrameRate; i++) h.Player.Tick();
        h.Player.TypeInto(tf, "ab1_C d");
        h.Player.TypeInto(tf, "0123456789");
        // GetInputText, what the create callback reads, is m_textInput's text
        Assert.That((tf.restrict, tf.text, h.Get(input, "text")), Is.EqualTo(((string)null, "ab1_C d01234", "ab1_C d01234")));
    }

    /// <summary>The game shell runs Common.init (Main.addedToStage, CommonInit.init): it turns on the tooltip over a
    /// drop-down item whose text is cut (SHOW_TOOLTIP_FOR_LONG_TEXT), so registerDropDownForLongText hooks the item's
    /// mouse-over. The members the game's common callback sets after it (the format, meso and numeric functions, the
    /// feature list, the stage margins and the tooltip label width) stay the host's.</summary>
    [Test]
    [GameData]
    public void CommonInitTurnsOnLongTextTooltipsAndKeepsTheHostMembers()
    {
        Func<string, bool> features = n => n == FeatureTable.Names[0] || n == FeatureTable.Names[StageMargins.AdventureLevelFeature - 1];
        var (h, _) = Load(features: features);
        var rt = h.Player.RT;
        var common = rt.GetClass("scaleform.ms2.common.Common");
        Assert.That(rt.GetProperty(common, Name.Public("SHOW_TOOLTIP_FOR_LONG_TEXT")), Is.EqualTo(true));
        foreach (var m in new[] { "m_getFormatFunction", "m_getMesoTextFunction", "m_getNumericFunction" })
            Assert.That(rt.GetProperty(common, Name.Public(m)), Is.Not.Null, m);
        string list = FeatureTable.EnabledString(features);
        Assert.That(list, Is.Not.Empty);
        Assert.That(Rt.ToString(rt.GetProperty(common, Name.Public("m_currentFeatureByString"))), Is.EqualTo(list), "the feature list");
        Assert.That(Rt.ToNumber(rt.GetProperty(common, Name.Public("m_bottomMarginOfStage"))), Is.EqualTo(StageMargins.BottomOfStage(true)).And.GreaterThan(0));
        Assert.That(Rt.ToNumber(rt.GetProperty(common, Name.Public("m_bottomMarginOfGamePlayScene"))), Is.EqualTo(StageMargins.BottomOfGamePlayScene(true)));
        TestContext.Out.WriteLine($"TooltipLabelMaxWidth {tables.TooltipLabelMaxWidth}");
        Assert.That(Rt.ToNumber(rt.GetProperty(common, Name.Public("m_tooltipLabelMaxWidth"))), Is.EqualTo(tables.TooltipLabelMaxWidth));
        var item = rt.GetClass("flash.display.MovieClip").Construct();
        rt.CallProperty(common, Name.Public("registerDropDownForLongText"), new object[] { item });
        Assert.That(rt.CallProperty(item, Name.Public("hasEventListener"), new object[] { "mouseOver" }), Is.EqualTo(true));
    }

    [Test]
    [GameData]
    public void PartyInviteRefusesOrShowsItsBoxAndAnswers()
    {
        var answers = new List<int>();
        var invite = new Ms2.Net.Packets.PartyInvite("Inviter", 77);
        Assert.That(PartyInviteBox.OnInvite(invite, true, false, answers.Add), Is.Null);
        Assert.That(PartyInviteBox.OnInvite(invite, false, true, answers.Add), Is.Null);
        Assert.That(answers, Is.EqualTo(new[] { 0x14, 0x15 }), "the refuse option, then a PvP point");
        answers.Clear();

        var (h, c) = Load();
        c.AnswerPartyInvite = answers.Add;
        var box = PartyInviteBox.OnInvite(invite, false, false, answers.Add);
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That((box.Type, box.Extra, box.Listener), Is.EqualTo((1, "partyinvite_77", (IMessageBoxListener)null)));
        Assert.That((box.Modaless, box.NoInputBlock, box.EnterAllowed), Is.EqualTo((true, true, false)));
        Assert.That(box.Msg, Does.Contain("Inviter"), "s_msg_party_invite with the inviter's name");
        TestContext.WriteLine("invite: " + Box(h) + " / " + h.Child("m_contents", Box(h)) + " / " + box.Msg);
        Click(h, "m_button1");
        Assert.That(answers, Is.EqualTo(new[] { 9 }), "no declines");
        Assert.That(c.IsIdle, Is.True);
        PartyInviteBox.OnInvite(invite, false, false, answers.Add);
        Click(h, "m_button0");
        Assert.That(answers, Is.EqualTo(new[] { 9, 1 }), "yes accepts");
        Assert.That(c.IsIdle, Is.True);
        // the 20 s countdown: a button the timer pressed (OnPopupTimerComplete) answers 12
        box = PartyInviteBox.OnInvite(invite, false, false, answers.Add);
        Assert.That((box.HasTimer, box.Timer.Sec, box.Timer.ShowFormat), Is.EqualTo((true, 0x14, 1)));
        h.Player.Tick();
        Assert.That(c.OnCallback("OnPopupTimerComplete", System.Array.Empty<object>()), Is.False, "no listener: falls through");
        Assert.That(box.Timer.Button, Is.EqualTo(1));
        Click(h, "m_button1");
        Assert.That(answers, Is.EqualTo(new[] { 9, 1, 12 }), "the timer's decline");
    }

    [Test]
    [GameData]
    public void GuildInviteShowsItsBoxAndAnswers()
    {
        var answers = new List<bool>();
        var invite = new Ms2.Net.Packets.GuildInviteInfo { GuildId = 9, GuildName = "Guildy", Inviter = "Inviter", Invitee = "Me" };
        var (h, c) = Load();
        c.AnswerGuildInvite = answers.Add;
        var box = GuildInviteBox.Show(invite);
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That((box.Type, box.Extra, box.Listener), Is.EqualTo((1, "guildinvite", (IMessageBoxListener)null)));
        Assert.That((box.Modaless, box.NoInputBlock, box.EnterAllowed), Is.EqualTo((true, true, false)));
        Assert.That((box.HasTimer, box.Timer.Sec, box.Timer.ShowFormat), Is.EqualTo((true, 0x14, 1)));
        Assert.That(box.Msg, Does.Contain("Inviter").And.Contain("Guildy"), "common 0x38c with the inviter and the guild");
        TestContext.WriteLine("guild invite: " + box.Msg);
        Click(h, "m_button1");
        Assert.That(answers, Is.EqualTo(new[] { false }), "no declines");
        Assert.That(c.IsIdle, Is.True);
        GuildInviteBox.Show(invite);
        Click(h, "m_button0");
        Assert.That(answers, Is.EqualTo(new[] { false, true }), "yes accepts");
    }

    /// <summary>The names in an invite are another player's text: shown as typed, never as a link.</summary>
    [Test]
    [GameData]
    public void APlayersMarkupInAPartyOrGuildInviteIsShownAsText()
    {
        const string Markup = "<a href='event:externalWeb,http://example.invalid/x'>click</a>";
        var (h, c) = Load();
        var party = PartyInviteBox.OnInvite(new Ms2.Net.Packets.PartyInvite(Markup, 77), false, false, _ => { });
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That(party.Msg, Does.Not.Contain("<a href"), "the party invite text is escaped");
        Assert.That(PlayerTextTests.Foreign((AsDisplayObject)Box(h)), Is.Empty, "no web link in the party invite");
        Assert.That(PlayerTextTests.TypedFields((AsDisplayObject)Box(h)), Is.Not.Empty, "the markup is drawn as text");
        Click(h, "m_button1");

        var guild = GuildInviteBox.Show(new Ms2.Net.Packets.GuildInviteInfo { GuildId = 9, GuildName = Markup, Inviter = Markup, Invitee = "Me" });
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That(guild.Msg, Does.Not.Contain("<a href"), "the guild invite text is escaped");
        Assert.That(PlayerTextTests.Foreign((AsDisplayObject)Box(h)), Is.Empty, "no web link in the guild invite");
        Assert.That(PlayerTextTests.TypedFields((AsDisplayObject)Box(h)), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void CoupleEmotionInviteShowsItsBoxAndAnswers()
    {
        // OnBuddyEmote mode 0 (networkservice.cpp:1124-1127) and HandleCoupleEmotionButton (uimessagebox.cpp:2273)
        var answers = new List<(int, uint, long)>();
        var (h, c) = Load();
        c.AnswerCoupleEmotion = (b, e, id) => answers.Add((b, e, id));
        var box = CoupleEmotionInviteBox.Show(90220001, 4002, "Asker", "Hug", 20);
        h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That((box.Type, box.Extra, box.Listener), Is.EqualTo((1, "coupleEmotion", (IMessageBoxListener)null)));
        Assert.That((box.Modaless, box.NoInputBlock, box.EnterAllowed), Is.EqualTo((true, true, false)));
        Assert.That((box.HasTimer, box.Timer.Sec, box.Timer.ShowFormat), Is.EqualTo((true, 20, 1)));
        Assert.That(box.Args, Is.EqualTo(new[] { "90220001", "4002", "Asker" }));
        Assert.That(box.ArgString(2, null), Is.EqualTo("Asker"));
        Assert.That(box.Msg, Does.Contain("Asker").And.Contain("Hug"), "common 0xce5 with the asker and the emotion");
        TestContext.WriteLine("couple invite: " + box.Msg);
        Click(h, "m_button1");
        Assert.That(answers, Is.EqualTo(new[] { (1, 90220001u, 4002L) }));
        Assert.That(c.IsIdle, Is.True);
        CoupleEmotionInviteBox.Show(90220001, 4002, "Asker", "Hug", 20);
        Click(h, "m_button0");
        Assert.That(answers[1], Is.EqualTo((0, 90220001u, 4002L)), "yes is button 0");
    }

    [Test]
    [GameData]
    public void RecallInviteShowsItsBoxAndAnswers()
    {
        // OnRecallUser (scenestategame.cpp:4733): mode 4 opens the confirm box of common 0x902 once; a second invite while one is
        // pending is answered with SendRecallUserText (the name, flag 4); the box's yes / no is SendRecallUserReply (u8 4, id, accept)
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var notices = new List<string>();
        var recall = new RecallUserBox { Send = sent.Add, Notice = notices.Add };
        var (h, c) = Load();
        c.AnswerRecallUser = recall.Answer;
        var box = recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Invite(1, "Caller", 77));
        h.Player.Tick();
        Assert.That(recall.Pending, Is.EqualTo(77));
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Assert.That((box.Type, box.Extra, box.Listener), Is.EqualTo((1, "recallconfirm", (IMessageBoxListener)null)));
        Assert.That((box.Modaless, box.NoInputBlock, box.EnterAllowed), Is.EqualTo((true, true, false)));
        Assert.That((box.HasTimer, box.Timer.Sec, box.Timer.ShowFormat), Is.EqualTo((true, 0x14, 1)));
        Assert.That(box.Msg, Does.Contain("Caller"), "common 0x902 with the caller's name");
        Assert.That(recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Invite(1, "Other", 78)), Is.Null);
        Assert.That(sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new Ms2.Net.Packets.RecallUserText("Other", 4) }), "the second invite is refused by text");
        Assert.That(recall.Pending, Is.EqualTo(77));
        Click(h, "m_button0");
        Assert.That(sent[^1], Is.EqualTo(new Ms2.Net.Packets.RecallUserReply(77, true)), "yes accepts the pending invite");
        Assert.That((recall.Pending, c.IsIdle), Is.EqualTo((0, true)));
        recall.Answer(true);
        Assert.That(sent, Has.Count.EqualTo(2), "no invite pending: nothing is sent");
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Invite(1, "Caller", 79));
        Click(h, "m_button1");
        Assert.That(sent[^1], Is.EqualTo(new Ms2.Net.Packets.RecallUserReply(79, false)), "no declines");
        // the chat lines of modes 5 to 7
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Progress("A", 0));
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Progress("A", 9));
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Recalled("B"));
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Failure("C", 4));
        Assert.That(notices, Has.Count.EqualTo(3), "result 9 of mode 5 shows nothing");
        Assert.That(notices[0], Does.Contain("A")); Assert.That(notices[1], Does.Contain("B")); Assert.That(notices[2], Does.Contain("C"));
        TestContext.WriteLine("recall: " + box.Msg + " | " + string.Join(" | ", notices));
    }

    [Test]
    [GameData]
    public void InStreamerModeTheRecallAndCoupleEmotionBoxesDrawThePlayersLabelAndSendTheName()
    {
        var names = new StreamerNames();
        string caller = names.Label("Caller", false, true), asker = names.Label("Asker", false, true);
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var notices = new List<string>();
        var recall = new RecallUserBox { Send = sent.Add, Notice = notices.Add, ShownName = n => names.Label(n, false, true) };
        Load();
        var box = recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Invite(1, "Caller", 77));
        Assert.That(box.Msg, Does.Not.Contain("Caller").And.Contain(caller));
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Invite(1, "Other", 78));
        Assert.That(sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new Ms2.Net.Packets.RecallUserText("Other", 4) }), "the refusal goes to the name");
        recall.Apply(new Ms2.Net.Packets.RecallUserPacket.Recalled("Caller"));
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices[0], Does.Not.Contain("Caller").And.Contain(caller));

        var couple = CoupleEmotionInviteBox.Show(90220001, 4002, "Asker", "Hug", 20, n => names.Label(n, false, true));
        Assert.That(couple.Msg, Does.Not.Contain("Asker").And.Contain(asker));
        Assert.That(couple.Args, Does.Contain("Asker"), "the answer's argument stays the name");
    }

    [Test]
    [GameData]
    public void TheStickerPackItemBoxYesUsesItsItem()
    {
        // ChatEmoticonAdd @0x140d1fba0: box 0x11 (itemNotify) with the item entry, tag use_function_item, yes / no 0x477 / 0x478;
        // its yes reaches UIMessageBox::FUN_1419fc810 with the box's item uid
        var (h, c) = Load();
        var used = new List<long>();
        c.UseFunctionItem = used.Add;
        var box = MessageBoxQueue.Create(0x11, "pack", null, Ms2.Ui.Hud.InventoryController.UseFunctionItemTag);
        box.ItemUid = 4242;
        var item = Ms2.Ui.Items.Item.Create(tables.Items, 20000001, 1);
        if (item != null) box.SetItemEntry(item, "item", 1, 0, -1, -1, 1, tables.Items.TextColor);
        box.SetButtonLabelIds(0x477, 0x478, 0);
        MessageBoxQueue.Show(box);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(box));
        Click(h, "m_button0");
        Assert.That(used, Is.EqualTo(new long[] { 4242 }), "the yes uses the box's item");
        Assert.That(c.IsIdle, Is.True);
    }

    [Test]
    public void TheBoxCountdownKeepsItsSecondsLeft()
    {
        long now = 1000;
        var clock = MessageBoxTimer.Clock;
        MessageBoxTimer.Clock = () => now;
        try
        {
            var box = new MessageBoxData(1) { Msg = "m" };
            box.SetTimer(20, 1, "<{0}>");
            var o = box.FillObj(false);
            Assert.That((o["time"], o["msg"]), Is.EqualTo((20, "m\n<20>")));
            Assert.That(box.IsLive, Is.True, "a timed box with seconds left");
            string line = null;
            box.OnChangeTime(true, 15, t => line = t);
            Assert.That((line, box.Timer.Armed), Is.EqualTo(("m\n<15>", 15)));
            box.OnChangeTime(false, 14, t => line = t);
            Assert.That(box.Timer.Armed, Is.EqualTo(15), "not shown: ignored");
            box.ReArm();                    // closed mid-countdown: the 15 s go on running
            now += 6000;
            Assert.That(box.IsLive, Is.True);
            o = box.FillObj(false);
            Assert.That((o["time"], box.Timer.Armed), Is.EqualTo((9, -1)), "shown again with the seconds left");
            box.OnChangeTime(true, 9, _ => { });
            box.ReArm();
            now += 9000;
            Assert.That(box.IsLive, Is.False, "the countdown ran out while queued");
            Assert.That(new MessageBoxData(1).IsLive, Is.True, "no timer");
        }
        finally { MessageBoxTimer.Clock = clock; }
    }
    /// <summary>GitHub issue #65: the first entry's trigger enters the cut scene sub scene (its key mode) before the movie, which hides
    /// the box's own layer (25). The skip box a playing cut scene movie asks is drawn with the movie's pane (the cut scene layer, never
    /// hidden there); the box is back in its own layer once the movie stops, whichever way it stops.</summary>
    [Test]
    [GameData]
    public void TheCutSceneMoviesSkipBoxIsDrawnInTheCutSceneSubScene()
    {
        var (h, c) = Load();
        var layers = new MovieLayers();
        layers.EnterCutScene();
        Assert.That(layers.IsVisible(c.DrawLayer), Is.False, "the sub scene hides the box's own layer");
        var movie = new CutSceneMovie(_ => { }) { Layers = layers };
        try
        {
            movie.Start("common/Common_Opening.usm", 1);
            Assert.That(movie.AskExitOnEsc(), Is.True);
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.False, "box 0x88c is up");
            Assert.That(layers.IsVisible(c.DrawLayer), Is.True, "and drawn over the movie");
            c.CloseBox();
            movie.Stop();
            Assert.That(c.DrawLayer, Is.EqualTo(c.LoadLayer), "the stop puts the box back in its own layer");
            movie.Start("common/Common_Opening.usm", 2);
            movie.StopIfCutScene(2);
            Assert.That(c.DrawLayer, Is.EqualTo(c.LoadLayer), "so does the server's stop");
        }
        finally { movie.Stop(); layers.LeaveCutScene(); }
    }

    /// <summary>GitHub issue #65: vfunc_53 (@0x14190ed50, uicutscenemovie.cpp:114) runs FUN_14151f200, so a skip box still open when
    /// the movie ends (or the server stops it) closes with the movie; it does not stay up, holding the keys, in the box's own layer that
    /// the cut scene sub scene hides.</summary>
    [Test]
    [GameData]
    public void TheMoviesStopClosesTheSkipBoxStillOpen()
    {
        var (h, c) = Load();
        var layers = new MovieLayers();
        layers.EnterCutScene();
        var movie = new CutSceneMovie(_ => { }) { Layers = layers };
        try
        {
            movie.Start("common/Common_Opening.usm", 1);
            Assert.That(movie.AskExitOnEsc(), Is.True);
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.False, "box 0x88c is up");
            movie.Stop();      // the usm's end, vfunc_31 "end"
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.True, "the movie's stop closes the box");
            movie.Start("common/Common_Opening.usm", 2);
            Assert.That(movie.AskExitOnEsc(), Is.True);
            h.Player.Tick();
            movie.StopIfCutScene(2);
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.True, "so does the server's stop");
        }
        finally { movie.Stop(); layers.LeaveCutScene(); }
    }

    static CutSceneCinematic SkippableCinematic(MovieLayers layers)
    {
        var cine = new CutSceneCinematic { Layers = layers, SendTrigger = () => { } };
        cine.ShowSkipBox = (_, answer) => MessageBoxQueue.ShowWithCallback("skip?", 1, (button, _) => { answer(button); return true; });
        cine.Apply(new Ms2.Net.Packets.CinematicPacket.KeyMode(true));
        cine.Apply(new Ms2.Net.Packets.CinematicPacket.SetSkip(2, "a"));
        return cine;
    }

    /// <summary>GitHub issue #65, the cinematic's side: the cinematic's skip box (UICutSceneCinematic::RequestSkip @0x141908fc0) is asked
    /// in the cut scene sub scene, which hides the box's own layer (25). It is drawn in the cut scene layer while it is up and goes back
    /// to its own layer once it is answered, whichever button answers.</summary>
    [Test]
    [GameData]
    public void TheCinematicsSkipBoxIsDrawnInTheCutSceneSubScene()
    {
        var (h, c) = Load();
        var layers = new MovieLayers();
        var cine = SkippableCinematic(layers);
        int skipped = 0;
        cine.Skipped += () => skipped++;
        Assert.That(layers.InCutScene && !layers.IsVisible(c.LoadLayer), Is.True, "the sub scene hides the box's own layer");
        cine.RequestSkip();
        h.Player.Tick();
        Assert.That(c.IsIdle, Is.False, "the skip box is up");
        Assert.That(layers.IsVisible(c.DrawLayer), Is.True, "and drawn in the sub scene");
        Click(h, "m_button1");
        Assert.That((c.DrawLayer, skipped), Is.EqualTo((c.LoadLayer, 0)), "the answer puts the box layer back, a no skips nothing");
        cine.RequestSkip();
        h.Player.Tick();
        Assert.That(layers.IsVisible(c.DrawLayer), Is.True, "asked again, drawn again");
        Click(h, "m_button0");
        Assert.That((c.DrawLayer, skipped), Is.EqualTo((c.LoadLayer, 1)), "a yes skips");
    }

    /// <summary>The sub scene's end (the key mode off, the field's unload) while the skip box is still up puts the box layer back
    /// too, and a cut scene movie's stop in the same sub scene does not take the cinematic's hold away.</summary>
    [Test]
    [GameData]
    public void TheCinematicsSkipBoxLayerIsKeptByTheMovieAndGivenBackWithTheSubScene()
    {
        var (h, c) = Load();
        var layers = new MovieLayers();
        var cine = SkippableCinematic(layers);
        var movie = new CutSceneMovie(_ => { }) { Layers = layers };
        try
        {
            cine.RequestSkip();
            movie.Start("common/Common_Opening.usm", 1);
            movie.Stop();
            Assert.That(c.DrawLayer, Is.Not.EqualTo(c.LoadLayer), "the movie's stop leaves the cinematic's skip box where it is");
            cine.Apply(new Ms2.Net.Packets.CinematicPacket.KeyMode(false));
            Assert.That(c.DrawLayer, Is.EqualTo(c.LoadLayer), "the sub scene's end puts it back");
        }
        finally { movie.Stop(); layers.LeaveCutScene(); }
    }

    /// <summary>UIMessageBox::HandleGuildArenaJoinButton (@0x1419fc710, uimessagebox.cpp:935,1494-1499):
    /// "guildArenaJoin" yes calls SendGuildArenaJoin (CGuildManager::SendPVPMode3); no sends nothing.</summary>
    [Test]
    [GameData]
    public void GuildArenaJoinBoxYesSendsPvpMode3()
    {
        var (h, c) = Load();
        int sent = 0;
        c.SendGuildArenaJoin = () => sent++;
        var box = MessageBoxQueue.Create(1, "Join guild arena?", null, MessageBoxController.GuildArenaJoinTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Click(h, "m_button1");
        Assert.That(sent, Is.EqualTo(0));
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Click(h, "m_button0");
        Assert.That(sent, Is.EqualTo(1));
    }

    /// <summary>Wedding ceremony PartnerName (0x0e) vow box during cutscene (0x6200041): uimessagebox AS3
    /// MessageBoxBase.popUpByData calls PopUpManager.showModal for every modal box, placing it in CommonDepth.PopupModal
    /// (34 = 0x22), which CUIService::FUN_141adb4c0(0) (uiservice.cpp:1808-1844) never hides in 0x6200041; closing or
    /// cancelling returns DrawLayer to LoadLayer (25), while a modaless box remains in LoadLayer (hidden in cutscene).</summary>
    [Test]
    [GameData]
    public void WeddingCeremonyVowBoxDrawsInPopupModalDuringCutScene()
    {
        var (h, c) = Load();
        var layers = new MovieLayers();
        layers.EnterCutScene();
        try
        {
            Assert.That(layers.IsVisible(c.LoadLayer), Is.False, "cutscene hides CommonDepth.Dialog (25)");
            Assert.That(layers.IsVisible(c.DrawLayer), Is.False, "idle message box stays on hidden layer 25");

            var state = new WeddingManagerState();
            var flow = new WeddingFlowController
            {
                Manager = state,
                ShowBox = MessageBoxQueue.Show,
            };
            state.Applied += m => flow.HandlePacket(m);
            state.OnPacket(new Ms2.Net.Packets.WeddingPacket(0x1E) { Result = 3, Name = "Partner" });
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.False, "0x0e PartnerName vow box is open");
            Assert.That(c.CurrentBox?.Type, Is.EqualTo(0x0E));
            Assert.That(c.DrawLayer, Is.EqualTo(CommonDepth.PopupModal), "modal box elevates to PopupModal (34)");
            Assert.That(layers.IsVisible(c.DrawLayer), Is.True, "vow box is visible over cutscene 0x6200041");

            // Cancelling via mode 0x1F closes the box and restores DrawLayer to LoadLayer (25)
            state.OnPacket(new Ms2.Net.Packets.WeddingPacket(0x1F) { Result = 3 });
            h.Player.Tick();
            Assert.That(c.IsIdle, Is.True);
            Assert.That(c.DrawLayer, Is.EqualTo(c.LoadLayer), "closing the modal box returns to LoadLayer");

            // Modaless box stays in LoadLayer (not PopupModal), hidden during cutscene
            var modaless = MessageBoxQueue.Create(0, "modaless notice", null, "");
            modaless.Modaless = true;
            MessageBoxQueue.Show(modaless);
            h.Player.Tick();
            Assert.That(c.DrawLayer, Is.EqualTo(c.LoadLayer), "modaless box does not elevate to PopupModal");
            Assert.That(layers.IsVisible(c.DrawLayer), Is.False, "modaless box stays hidden during cutscene");
            c.CloseBox();
        }
        finally { layers.LeaveCutScene(); }
    }

    /// <summary>
    /// UIMessageBox::vfunc_13 (@0x1419f7560, uimessagebox.cpp:435-480) + CInputKeyHandler::IsEnterPressed (@0x14116d890)
    /// + CMsgBoxData::HasDefaultButton (@0x141a030b0): sweeps all 43 box kinds (0..0x2a). The 38 kinds with a default button
    /// accept Interact (0x493e2, Space) as Enter when no text field is focused; the 5 free-text input kinds (5, 6, 10, 11, 15)
    /// ignore it. Confirm (0x49408) always enters, Cancel (0x49409) always escapes, and move actions (0x30d41..0x30d44)
    /// navigate when no text field is focused.
    /// </summary>
    [Test]
    [GameData]
    public void ActionKeysConfirmDefaultButtonBoxesAndNavigateEveryBoxKind()
    {
        var (h, c) = Load();
        int withDefault = 0, withoutDefault = 0;
        for (int type = 0; type <= 0x2a; type++)
        {
            bool expectedDefault = type is not (5 or 6 or 10 or 11 or 15);
            var box = MessageBoxQueue.Create(type, "kind " + type, null, "");
            if (type is 5 or 6 or 10 or 11 or 15) box.SetInput(0, "", 16, 0, 0);
            if (type == 6) box.Values["inputList"] = new object[] { "opt" };
            if (type == 0x24)
            {
                box.Values["packageCount"] = 1;
                box.Values["autoActionMinute0"] = 60;
                box.Values["autoActionMerat0"] = 0;
                box.Values["autoActionMeso0"] = 1000;
                box.Values["saleRate"] = 0;
                box.Values["actionName"] = "auto";
            }
            Assert.That(box.HasDefaultButton, Is.EqualTo(expectedDefault), $"type 0x{type:x} HasDefaultButton");
            MessageBoxQueue.Show(box);
            h.Player.Tick();
            if (expectedDefault) withDefault++; else withoutDefault++;

            Assert.That(c.ActionKeyName(KeyTable.InteractAction, textFieldFocused: false),
                Is.EqualTo(expectedDefault ? "enter" : null), $"type 0x{type:x} InteractAction without text focus");
            Assert.That(c.ActionKeyName(KeyTable.InteractAction, textFieldFocused: true),
                Is.Null, $"type 0x{type:x} InteractAction with text focus");
            Assert.That(c.ActionKeyName(KeyTable.ConfirmAction, textFieldFocused: false), Is.EqualTo("enter"),
                $"type 0x{type:x} ConfirmAction");
            Assert.That(c.ActionKeyName(KeyTable.CancelAction, textFieldFocused: false), Is.EqualTo("escape"),
                $"type 0x{type:x} CancelAction");
            Assert.That(c.ActionKeyName(KeyTable.MoveUpAction, textFieldFocused: false), Is.EqualTo("up"));
            Assert.That(c.ActionKeyName(KeyTable.MoveLeftAction, textFieldFocused: false), Is.EqualTo("left"));
            Assert.That(c.ActionKeyName(KeyTable.MoveDownAction, textFieldFocused: false), Is.EqualTo("down"));
            Assert.That(c.ActionKeyName(KeyTable.MoveRightAction, textFieldFocused: false), Is.EqualTo("right"));
            Assert.That(c.ActionKeyName(KeyTable.MoveUpAction, textFieldFocused: true), Is.Null);
            Assert.That(c.ActionKeyName(KeyTable.MoveLeftAction, textFieldFocused: true), Is.Null);
            Assert.That(c.ActionKeyName(KeyTable.MoveDownAction, textFieldFocused: true), Is.Null);
            Assert.That(c.ActionKeyName(KeyTable.MoveRightAction, textFieldFocused: true), Is.Null);
            MessageBoxQueue.Clear(0);
        }
        Assert.That((withDefault, withoutDefault), Is.EqualTo((38, 5)), "all 43 message box kinds swept");
        Assert.That(h.RT.Errors, Is.Empty, "no AS3 errors across all 43 box kinds");

        // Type 1 (Yes/No confirm): InteractAction (Space) confirms button 0 and closes the box
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };
        var confirm = MessageBoxQueue.Create(1, "Confirm travel?", l, "confirm");
        MessageBoxQueue.Show(confirm);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.ProcessAction(KeyTable.MoveUpAction), Is.True, "move up handled");
        Assert.That(c.ProcessAction(KeyTable.MoveLeftAction), Is.True, "move left handled");
        Assert.That(c.ProcessAction(KeyTable.MoveDownAction), Is.True, "move down handled");
        Assert.That(c.ProcessAction(KeyTable.MoveRightAction), Is.True, "move right handled");
        Assert.That(c.IsIdle, Is.False, "directional actions keep box open");
        Assert.That(c.ProcessAction(KeyTable.InteractAction), Is.True, "InteractAction confirms type-1 box");
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "confirm") }), "Space confirms button 0");
        Assert.That(c.IsIdle, Is.True);

        // EnterAllowed = false: InteractAction is consumed without submitting (vfunc_13 returns 1)
        l.Answers.Clear();
        var blocked = MessageBoxQueue.Create(1, "No enter", l, "noenter");
        blocked.EnterAllowed = false;
        MessageBoxQueue.Show(blocked);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.ProcessAction(KeyTable.InteractAction), Is.True, "EnterAllowed=false consumes InteractAction");
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(l.Answers, Is.Empty, "EnterAllowed=false does not submit on InteractAction");
        Assert.That(c.IsIdle, Is.False);
        Assert.That(c.ProcessAction(KeyTable.CancelAction), Is.True, "CancelAction escapes");
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(l.Answers, Is.EqualTo(new[] { (1, "noenter") }));
        Assert.That(c.IsIdle, Is.True);

        // Type 5 (text input, HasDefaultButton=false): InteractAction is ignored so Space types into the field
        l.Answers.Clear();
        var inputBox = MessageBoxQueue.Create(5, "Type here", l, "txt");
        inputBox.SetInput(0, "", 20, 0, 0);
        MessageBoxQueue.Show(inputBox);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.ProcessAction(KeyTable.InteractAction), Is.False, "type-5 box does not submit on Space");
        Assert.That(c.IsIdle, Is.False);
        Assert.That(l.Answers, Is.Empty);
        MessageBoxQueue.Clear(0);

        // Global text focus (InputBlock.TextFieldFocused, e.g. chat/search input while a modaless box is shown):
        // InteractAction and Move*Action are suppressed even when the box itself has no focused text field; Confirm/Cancel still work.
        l.Answers.Clear();
        var modaless = MessageBoxQueue.Create(1, "Party invite?", l, "invite");
        modaless.Modaless = true;
        MessageBoxQueue.Show(modaless);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var savedFocus = InputBlock.TextFieldFocused;
        try
        {
            InputBlock.TextFieldFocused = () => true;
            Assert.That(c.ActionKeyName(KeyTable.InteractAction, textFieldFocused: false), Is.Null, "global text focus blocks InteractAction");
            Assert.That(c.ProcessAction(KeyTable.InteractAction, textFieldFocused: false), Is.False, "Space does not confirm modaless box while typing in chat/search");
            Assert.That(c.ProcessAction(KeyTable.MoveUpAction, textFieldFocused: false), Is.False, "WASD/move up not swallowed while typing");
            Assert.That(c.ProcessAction(KeyTable.MoveLeftAction, textFieldFocused: false), Is.False, "WASD/move left not swallowed while typing");
            Assert.That(c.ProcessAction(KeyTable.MoveDownAction, textFieldFocused: false), Is.False, "WASD/move down not swallowed while typing");
            Assert.That(c.ProcessAction(KeyTable.MoveRightAction, textFieldFocused: false), Is.False, "WASD/move right not swallowed while typing");
            Assert.That(c.IsIdle, Is.False);
            Assert.That(l.Answers, Is.Empty);
            Assert.That(c.ActionKeyName(KeyTable.ConfirmAction, textFieldFocused: false), Is.EqualTo("enter"), "ConfirmAction still maps to enter");
            Assert.That(c.ActionKeyName(KeyTable.CancelAction, textFieldFocused: false), Is.EqualTo("escape"), "CancelAction still maps to escape");
        }
        finally { InputBlock.TextFieldFocused = savedFocus; }
        MessageBoxQueue.Clear(0);
    }

    /// <summary>
    /// Source-wiring guard for MessageBoxLayer and FieldContents:
    /// - MessageBoxLayer._Input checks MoveInput.IsAppActive (g_bAppActive) and As3View.ImeComposing (UISwfEntityManager bInput) before ResolveKey;
    /// - MessageBoxLayer checks InputBlock.TextFieldFocused() (CUIService::IsTextFieldFocused) and UiFocus.IsTyping alongside the box movie focus;
    /// - MessageBoxLayer latches ConsumedInteract on InteractAction and FieldContents routes action-key polling through ActionKeyGate.
    /// </summary>
    [Test]
    public void MessageBoxLayerAndFieldContentsGuardFocusImeAndInteractLeak()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");

        string layer = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "MessageBoxLayer.cs"));
        int inputStart = layer.IndexOf("public override void _Input(InputEvent e)", StringComparison.Ordinal);
        int resolveCall = layer.IndexOf("ResolveKey(", inputStart, StringComparison.Ordinal);
        Assert.That(inputStart, Is.GreaterThan(0));
        Assert.That(resolveCall, Is.GreaterThan(inputStart));
        string inputHead = layer[inputStart..resolveCall];
        Assert.That(inputHead, Does.Contain("MoveInput.IsAppActive"), "MessageBoxLayer._Input gates on IsAppActive");
        Assert.That(inputHead, Does.Contain("As3View.ImeComposing"), "MessageBoxLayer._Input gates on ImeComposing");
        Assert.That(layer, Does.Contain("InputBlock.TextFieldFocused()"), "MessageBoxLayer checks global AS3 text focus");
        Assert.That(layer, Does.Contain("UiFocus.IsTyping"), "MessageBoxLayer checks Godot LineEdit/TextEdit focus");
        Assert.That(layer, Does.Contain("ConsumedInteract = true"), "MessageBoxLayer latches consumed InteractAction");

        string field = File.ReadAllText(Path.Combine(dir.FullName, "game", "scripts", "world", "FieldContents.cs"));
        Assert.That(field, Does.Contain("actionKeyGate.Step("), "FieldContents polls action key through ActionKeyGate");
        Assert.That(field, Does.Contain("actionKeyGate.Reset("), "FieldContents seeds ActionKeyGate on field start");
        Assert.That(field, Does.Contain("MessageBoxLayer.ConsumedInteract"), "FieldContents passes box-consumed latch to ActionKeyGate");
    }

    /// <summary>UIMessageBox::FUN_1419f9250 (uimessagebox.cpp:793-797) + CMsgBoxData::SaveModalessPosition / FillObj
    /// (uimessageboxdata.cpp:120-128, 337-349): closing a modaless box remembers its (x, y) and stage size so the next
    /// modaless box reopens there (scaling proportionally when the stage size changes); modal boxes neither save nor read it.</summary>
    [Test]
    [GameData]
    public void ModalessBoxSavesAndRestoresPositionAcrossOpens()
    {
        var (h, c) = Load();
        // Advance the player clock enough for OpenCloseTween (160 ms + 80 ms) to finish so y is at its resting position
        void Settle()
        {
            for (int i = 0; i < 20; i++) { h.Player.AdvanceTime(34); h.Player.Tick(); }
        }

        // Open modaless box 1, move it to (240, 130) on 1280x720, and close it
        var box1 = MessageBoxQueue.Create(0, "modaless 1", null, "m1");
        box1.Modaless = true;
        MessageBoxQueue.Show(box1);
        Settle();
        var clip1 = Box(h);
        Assert.That(clip1, Is.Not.Null);
        h.Set(clip1, "x", 240.0);
        h.Set(clip1, "y", 130.0);
        c.CloseBox();
        Assert.That(c.IsIdle, Is.True);

        // A modal box must not get modalessPosData and closing it must not overwrite the saved modaless position
        var modal = MessageBoxQueue.Create(0, "modal", null, "mod");
        Assert.That(modal.FillObj(true).ContainsKey("modalessPosData"), Is.False);
        MessageBoxQueue.Show(modal);
        Settle();
        var clipModal = Box(h);
        Assert.That(clipModal, Is.Not.Null);
        h.Set(clipModal, "x", 50.0);
        h.Set(clipModal, "y", 60.0);
        c.CloseBox();

        // Next modaless box on the same stage (1280x720) reopens at (240, 130)
        var box2 = MessageBoxQueue.Create(0, "modaless 2", null, "m2");
        box2.Modaless = true;
        Assert.That(box2.FillObj(true).ContainsKey("modalessPosData"), Is.True);
        MessageBoxQueue.Show(box2);
        Settle();
        var clip2 = Box(h);
        Assert.That(clip2, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(clip2, "x")), Is.EqualTo(240.0).Within(1.0));
        Assert.That(Rt.ToNumber(h.Get(clip2, "y")), Is.EqualTo(130.0).Within(1.0));
        c.CloseBox();

        // Resized stage (1920x1080 = 1.5x) scales the saved position proportionally: (360, 195)
        h.Player.StageW = 1920;
        h.Player.StageH = 1080;
        var box3 = MessageBoxQueue.Create(0, "modaless 3", null, "m3");
        box3.Modaless = true;
        MessageBoxQueue.Show(box3);
        Settle();
        var clip3 = Box(h);
        Assert.That(clip3, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(clip3, "x")), Is.EqualTo(360.0).Within(1.0));
        Assert.That(Rt.ToNumber(h.Get(clip3, "y")), Is.EqualTo(195.0).Within(1.0));
        c.CloseBox();
        Assert.That(errors, Is.Empty);
    }

    /// <summary>A box that takes over a shown one (MessageBoxQueue.Show while a box is up) drops Enter for
    /// MessageBoxController.InputGraceMs and takes it from then on; Escape is never held. The client has no wait (an
    /// addition of this port), so a party invite that lands as the player confirms a shop box cannot take that Enter.</summary>
    [Test]
    [GameData]
    public void ABoxThatTakesOverDropsEnterForTheGraceOnly()
    {
        var (h, c) = Load();
        long now = 1000;
        c.NowMs = () => now;
        var first = new Listener { OnAnswer = MessageBoxQueue.Next };
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "shop", first, "shop"));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.InputGuarded, Is.False, "a box the player opened on an idle layer gets no grace");

        var invite = new Listener { OnAnswer = MessageBoxQueue.Next };
        var inviteBox = MessageBoxQueue.Create(1, "invite", invite, "invite");
        MessageBoxQueue.Show(inviteBox);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(inviteBox));
        Assert.That(c.InputGuarded, Is.True, "the box that took over is guarded");
        Assert.That(c.ProcessKey("enter"), Is.True, "the Enter is used up by the grace");
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That((invite.Answers.Count, first.Answers.Count), Is.EqualTo((0, 0)), "the Enter answered no box");
        Assert.That(c.CurrentBox, Is.SameAs(inviteBox));

        now += MessageBoxController.DefaultInputGraceMs - 1;
        Assert.That(c.InputGuarded, Is.True, "1 ms before the grace ends");
        now += 1;
        Assert.That(c.InputGuarded, Is.False, "the grace is over");
        Assert.That(c.ProcessKey("enter"), Is.True);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(invite.Answers, Has.Count.EqualTo(1), "Enter answers the box after the grace");
        Assert.That(c.CurrentBox?.Extra, Is.EqualTo("shop"), "the replaced box comes back from the queue");
        Assert.That(c.InputGuarded, Is.True, "the box the queue gives back takes no second Enter");
    }

    /// <summary>The grace never holds Escape or a box with the grace off; the box an answer opened has one.</summary>
    [Test]
    [GameData]
    public void TheGraceSkipsEscapeAndTheOffSetting()
    {
        var (h, c) = Load();
        long now = 1000;
        c.NowMs = () => now;
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "a", new Listener { OnAnswer = MessageBoxQueue.Next }, "a"));
        h.Player.Tick();
        var b = new Listener { OnAnswer = MessageBoxQueue.Next };
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "b", b, "b"));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.InputGuarded, Is.True);
        Assert.That(c.ProcessKey("escape"), Is.True);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(b.Answers, Has.Count.EqualTo(1), "Escape is not held by the grace");
        MessageBoxQueue.Clear(0);

        c.InputGraceMs = 0;
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "a", new Listener(), "a"));
        h.Player.Tick();
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "b", new Listener(), "b"));
        h.Player.Tick();
        Assert.That(c.InputGuarded, Is.False, "grace 0: no wait, as the client");
        MessageBoxQueue.Clear(0);

        c.InputGraceMs = MessageBoxController.DefaultInputGraceMs;
        MessageBoxData followUp = null;
        MessageBoxQueue.Show(MessageBoxQueue.CreateWithCallback("sell", 1, (_, _) =>
        {
            followUp = MessageBoxQueue.Create(1, "sure?", new Listener(), "sure");
            MessageBoxQueue.Show(followUp);
            return true;
        }));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        now += 5000;
        Assert.That(c.ProcessKey("enter"), Is.True);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(c.CurrentBox, Is.SameAs(followUp), "the answer opened the follow-up box");
        Assert.That(c.InputGuarded, Is.True, "nor does the box an Enter on the first one opened");
    }

    /// <summary>A box that takes over while the player's own key or click came in just now anywhere in the UI (the host's
    /// MessageBoxController.PlayerInputNow: a confirm from another dialog's button while an invite is up) is the player's
    /// and gets no grace; one that takes over with no player input (a server's invite or notice) keeps it.</summary>
    [Test]
    [GameData]
    public void ABoxThePlayersInputElsewhereOpenedGetsNoGrace()
    {
        var (h, c) = Load();
        long now = 1000;
        c.NowMs = () => now;
        bool input = false;
        c.PlayerInputNow = () => input;
        var invite = MessageBoxQueue.Create(1, "invite", new Listener { OnAnswer = MessageBoxQueue.Next }, "invite");
        invite.Modaless = true;
        MessageBoxQueue.Show(invite);
        h.Player.Tick();
        input = true;
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "revive?", new Listener { OnAnswer = MessageBoxQueue.Next }, "revive"));
        h.Player.Tick();
        Assert.That(c.InputGuarded, Is.False, "the player's own click opened the confirm: no grace");
        MessageBoxQueue.Clear(0);

        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "shop", new Listener { OnAnswer = MessageBoxQueue.Next }, "shop"));
        h.Player.Tick();
        input = false;
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "invite", new Listener { OnAnswer = MessageBoxQueue.Next }, "invite"));
        h.Player.Tick();
        Assert.That(c.InputGuarded, Is.True, "a box with no player input behind it keeps the grace");
        MessageBoxQueue.Clear(0);
        c.PlayerInputNow = null;
        Assert.That(errors, Is.Empty);
    }

    /// <summary>MessageBoxController.CloseFade (an addition of this port; the client hides the layer in the close call): a box
    /// closed with no box replacing it stays drawn through the movie's 100 ms close tween, with the layer idle and the
    /// keys given back at once, and the layer hides at the movie's OnEndClose. A box that opens in the fade takes the
    /// layer as it is, and a replaced box leaves at the movie's open of the new one (endClosingAll) with no fade of the layer. With CloseFade off the
    /// layer hides at once and the box leaves the stage in the close call (the movie puts the box clip on a stage canvas,
    /// not under the layer's root, so the root's hide alone left its tween drawn).</summary>
    [Test]
    [GameData]
    public void AClosedBoxFadesOutBeforeTheLayerHides()
    {
        var (h, c) = Load();
        c.CloseFade = true;
        var fades = new List<bool>();
        c.FadingChanged += f => fades.Add(f);
        bool Visible() => Rt.ToBoolean(h.Get(h.Entity, "visible"));
        var a = new Listener { OnAnswer = MessageBoxQueue.Next };
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "a", a, "a"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var clip = Box(h);
        Assert.That(Rt.ToNumber(h.Get(clip, "alpha")), Is.EqualTo(1).Within(1e-6), "the open tween is over");
        int drawLayer = c.DrawLayer;
        Press(h, "m_button0");
        Assert.That(a.Answers, Has.Count.EqualTo(1));
        Assert.That((c.IsIdle, c.Fading, Visible()), Is.EqualTo((true, true, true)), "idle at once, still drawn for the tween");
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false)), "the keys are back at once");
        Assert.That(c.DrawLayer, Is.EqualTo(drawLayer), "the draw layer stays until the hide");
        h.Player.Tick();
        double alpha = Rt.ToNumber(h.Get(clip, "alpha"));
        Assert.That(alpha, Is.GreaterThan(0).And.LessThan(1), "the box fades");
        int ticks = 1;
        while (c.Fading && ticks < 20) { h.Player.Tick(); ticks++; }
        Assert.That(ticks, Is.InRange(6, 8), "the 100 ms tween at main.gfx's 60 fps");
        Assert.That(Visible(), Is.False, "OnEndClose hides the layer");
        Assert.That(fades, Is.EqualTo(new[] { true, false }));

        var b = new Listener { OnAnswer = MessageBoxQueue.Next };
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "b", b, "b"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Press(h, "m_button0");
        Assert.That(c.Fading, Is.True);
        var next = MessageBoxQueue.Create(1, "next", new Listener(), "next");
        MessageBoxQueue.Show(next);
        Assert.That((c.Fading, c.CurrentBox, Visible()), Is.EqualTo((false, next, true)), "a box opened in the fade takes the layer");
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That((c.CurrentBox, Visible()), Is.EqualTo((next, true)), "the old box's tween end does not hide the new box");
        fades.Clear();
        var nextClip = Box(h);
        var replacing = MessageBoxQueue.Create(1, "replacing", new Listener(), "replacing");
        c.ShowMessage(replacing);
        Assert.That(fades, Is.Empty, "a replaced box starts no fade of the layer");
        Assert.That(((AsDisplayObject)nextClip).OnStage, Is.False, "the movie's open ends the replaced box's close tween (endClosingAll)");
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "m_closingMsgbox")), Is.False, "no box left closing");
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That((c.Fading, c.CurrentBox, Visible()), Is.EqualTo((false, replacing, true)));
        MessageBoxQueue.Clear(0);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That((c.Fading, Visible()), Is.EqualTo((false, false)), "CloseAll closes at once (result 1: no tween)");

        c.CloseFade = false;
        fades.Clear();
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "c", new Listener { OnAnswer = MessageBoxQueue.Next }, "c"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var cClip = (AsDisplayObject)Box(h);
        Assert.That(cClip.OnStage, Is.True);
        Press(h, "m_button0");
        Assert.That((c.IsIdle, c.Fading, Visible()), Is.EqualTo((true, false, false)), "off: hidden in the close call, as the client");
        Assert.That(cClip.OnStage, Is.False, "off: the box leaves the stage in the close call, no tween is drawn");
        Assert.That(fades, Is.Empty);
        Assert.That(errors, Is.Empty);
    }

    /// <summary>OnEndClose carries no box: the fade only ends when the box that fades has ended its own close tween, so a
    /// box closed earlier whose tween ends late (its OnEndClose) cannot cut the next box's fade short.</summary>
    [Test]
    [GameData]
    public void AnEarlierBoxsEndCloseDoesNotCutTheNextFade()
    {
        var (h, c) = Load();
        c.CloseFade = true;
        bool Visible() => Rt.ToBoolean(h.Get(h.Entity, "visible"));
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "a", new Listener { OnAnswer = MessageBoxQueue.Next }, "a"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var aClip = Box(h);
        Press(h, "m_button0");
        Assert.That(c.Fading, Is.True, "a fades");
        h.Player.Tick();
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "b", new Listener { OnAnswer = MessageBoxQueue.Next }, "b"));
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var bClip = Box(h);
        Press(h, "m_button0");
        Assert.That(c.Fading, Is.True, "b fades");
        // a's close tween, if the movie still runs one, or a late call: its OnEndClose comes while b's tween runs
        c.OnCallback("OnEndClose", System.Array.Empty<object>());
        Assert.That((c.Fading, Visible()), Is.EqualTo((true, true)), $"a stale OnEndClose keeps b's fade (same clip {ReferenceEquals(aClip, bClip)})");
        h.Player.Tick();
        Assert.That(Rt.ToNumber(h.Get(bClip, "alpha")), Is.GreaterThan(0).And.LessThan(1), "b's tween still runs");
        int ticks = 0;
        while (c.Fading && ticks < 20) { h.Player.Tick(); ticks++; }
        Assert.That((c.Fading, Visible()), Is.EqualTo((false, false)), "b's own OnEndClose hides the layer");
        Assert.That(Rt.ToNumber(h.Get(bClip, "alpha")), Is.EqualTo(0).Within(1e-6), "at b's tween end");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>A fade whose OnEndClose never comes hides at MessageBoxController.CloseFadeLimitMs (the host's timer).</summary>
    [Test]
    [GameData]
    public void AFadeWithNoEndCloseHidesAtTheLimit()
    {
        var (h, c) = Load();
        long now = 1000;
        c.NowMs = () => now;
        c.CloseFade = true;
        var modal = MessageBoxQueue.Create(1, "a", new Listener { OnAnswer = MessageBoxQueue.Next }, "a");
        modal.Modaless = false;
        MessageBoxQueue.Show(modal);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var clip = (AsDisplayObject)Box(h);
        Press(h, "m_button0");
        Assert.That(c.Fading, Is.True);
        Assert.That(clip.OnStage, Is.True, "the box is drawn for its tween (the host ticks no frame here: no OnEndClose)");
        now += MessageBoxController.CloseFadeLimitMs - 1;
        c.EndOverdueFade();
        Assert.That(c.Fading, Is.True, "not yet due");
        now += 1;
        c.EndOverdueFade();
        Assert.That((c.Fading, Rt.ToBoolean(h.Get(h.Entity, "visible"))), Is.EqualTo((false, false)));
        Assert.That(clip.OnStage, Is.False, "the overdue hide ends the movie's close: the box and its modal backdrop leave the stage");
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "m_closingMsgbox")), Is.False, "nothing left closing");
    }

    /// <summary>A non-modal banner (the first-run scale banner) hides while a box shows and syncs only on
    /// MessageBoxQueue.ShownChanged with MessageBoxQueue.IsIdle: the event comes when the box opens and again when it closes,
    /// with the close fade off, with the fade on (the box goes idle into its tween, and the hide at OnEndClose), and on a fade
    /// whose OnEndClose never comes (EndOverdueFade).</summary>
    [Test]
    [GameData]
    public void ABannerHiddenByABoxComesBackAfterItsClose()
    {
        var (h, c) = Load();
        long now = 1000;
        c.NowMs = () => now;
        bool banner = MessageBoxQueue.IsIdle;
        void Sync() => banner = MessageBoxQueue.IsIdle;
        MessageBoxQueue.ShownChanged += Sync;
        try
        {
            Assert.That(banner, Is.True, "no box at the start");
            void Open(string id)
            {
                MessageBoxQueue.Show(MessageBoxQueue.Create(1, id, new Listener { OnAnswer = MessageBoxQueue.Next }, id));
                for (int i = 0; i < 10; i++) h.Player.Tick();
                Assert.That(banner, Is.False, id + ": hidden while the box shows");
            }

            c.CloseFade = true;
            Open("faded");
            Press(h, "m_button0");
            Assert.That((c.Fading, banner), Is.EqualTo((true, true)), "faded: back once the box is idle in its tween");
            int ticks = 0;
            while (c.Fading && ticks < 20) { h.Player.Tick(); ticks++; }
            Assert.That((c.Fading, banner), Is.EqualTo((false, true)), "faded: still back after OnEndClose hides the layer");

            c.CloseFade = false;
            Open("off");
            Press(h, "m_button0");
            Assert.That((c.Fading, banner), Is.EqualTo((false, true)), "fade off: back in the close call");

            c.CloseFade = true;
            Open("overdue");
            Press(h, "m_button0");
            Assert.That(c.Fading, Is.True);
            banner = false;    // only an event can bring it back from here
            now += MessageBoxController.CloseFadeLimitMs;
            c.EndOverdueFade();
            Assert.That((c.Fading, banner), Is.EqualTo((false, true)), "overdue fade: back at the host's hide");
        }
        finally
        {
            MessageBoxQueue.ShownChanged -= Sync;
        }
        Assert.That(errors, Is.Empty);
    }

    /// <summary>The key hints (MessageBoxController.KeyHints, this port's option, off by default) go on the button each key
    /// answers, as the movie's box classes do: Enter submits button 0 (MessageBoxBase.onEnterKey and every override; an
    /// input_textarea box keeps its Enter for the text), Escape submits 0 with one button, 1 with two and 2 with three
    /// (MessageBoxBase.onEscapeKey), button 1 on imageYesNo, itemlock_confirm and ugcterms, 0 on itemlock_notify, and none on
    /// clubbuff and vertical (submit(-1)). imageYesNo extends MessageBox, whose onEnterKey does nothing: no Enter hint.
    /// itemlock_confirm and itemlock_notify draw their symbols' own labels (setButton does nothing), so an empty label in the
    /// box does not take their hints. A key the box refuses (EnterAllowed, NoEscape) gets no hint.</summary>
    [TestCase(1, "a", "b", "", true, false, 0, 1)]
    [TestCase(0, "a", "", "", true, false, 0, 0)]
    [TestCase(3, "a", "b", "c", true, false, 0, 2)]
    [TestCase(0x17, "a", "b", "", true, false, -1, 1)]
    [TestCase(0x21, "a", "b", "", true, false, 0, 1)]
    [TestCase(0x21, "OK", "", "", true, false, 0, 1)]
    [TestCase(0x22, "", "", "", true, false, 0, 0)]
    [TestCase(0x1e, "a", "b", "", true, false, 0, 1)]
    [TestCase(0x22, "a", "b", "", true, false, 0, 0)]
    [TestCase(0x25, "a", "b", "", true, false, 0, -1)]
    [TestCase(0x18, "a", "b", "", true, false, 0, -1)]
    [TestCase(0xb, "a", "b", "", true, false, -1, 1)]
    [TestCase(1, "a", "b", "", false, false, -1, 1)]
    [TestCase(1, "a", "b", "", true, true, 0, -1)]
    [TestCase(1, "", "b", "", true, false, -1, 1)]
    public void KeyHintsGoOnTheButtonEachKeyAnswers(int type, string b0, string b1, string b2, bool enter, bool noEscape, int enterButton, int escapeButton)
    {
        var box = new MessageBoxData(type) { Btn0 = b0, Btn1 = b1, Btn2 = b2, EnterAllowed = enter, NoEscape = noEscape };
        Assert.That((box.EnterButton, box.EscapeButton), Is.EqualTo((enterButton, escapeButton)));
    }

    static double Lines(UiHost h, int i) => Rt.ToNumber(h.Get(h.Get(h.Child("m_button" + i, Box(h)), "textField"), "numLines"));

    /// <summary>The buttons keep their size: a hint that wraps the label onto another line of the button's text field (the
    /// next line is cut off) is cut back to " [Enter]" on a button both keys answer, else to the box's own label.</summary>
    [Test]
    [GameData]
    public void KeyHintsThatDoNotFitTheButtonAreCutBack()
    {
        var (h, c) = Load();
        c.InputGraceMs = 0;      // one box right behind the other
        c.KeyHints = true;
        string Label(int i) => Rt.ToString(h.Get(h.Child("m_button" + i, Box(h)), "label"));
        foreach (var (type, b0, b1) in new[] { (1, "Accept the long request", "Decline the long request"), (0, "OK", "") })
        {
            var l = new Listener { OnAnswer = MessageBoxQueue.Next };
            var box = MessageBoxQueue.Create(type, "x", l, "t");
            box.Btn0 = b0; box.Btn1 = b1; box.Btn2 = "";
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 10; i++) h.Player.Tick();
            if (type == 1)
            {
                Assert.That((Label(0), Label(1)), Is.EqualTo((b0, b1)), "long labels keep no hint");
                Assert.That(Rt.ToString(h.Get(h.Get(h.Child("m_button0", Box(h)), "textField"), "text")), Is.EqualTo(b0), "the field shows the label");
            }
            else
            {
                Assert.That(Label(0), Is.AnyOf("OK [Enter] [Esc]", "OK [Enter]"), "one button: both keys, or Enter alone");
                Assert.That(Lines(h, 0), Is.EqualTo(1));
            }
            Assert.That(c.ProcessKey("enter"), Is.True);
            for (int i = 0; i < 5; i++) h.Player.Tick();
            Assert.That(l.Answers.Select(a => a.Item1), Is.EqualTo(new[] { 0 }));
        }
    }

    /// <summary>With the hints on, the shown box's buttons carry them, and the hinted button is the one the key answers in the
    /// movie (ProcessKey); off, the labels are the box's own.</summary>
    [Test]
    [GameData]
    public void KeyHintsLabelTheButtonsTheKeysPress([Values(0, 1, 3)] int type)
    {
        var (h, c) = Load();
        c.InputGraceMs = 0;      // one box right behind the other
        string Label(int i) => h.Child("m_button" + i, Box(h)) is { } b ? Rt.ToString(h.Get(b, "label")) : null;
        foreach (var key in new[] { "enter", "escape" })
        {
            foreach (bool on in new[] { false, true })
            {
                c.KeyHints = on;
                var l = new Listener { OnAnswer = MessageBoxQueue.Next };
                var box = MessageBoxQueue.Create(type, "x", l, "t");
                box.Btn0 = "b0"; box.Btn1 = type == 0 ? "" : "b1"; box.Btn2 = type == 3 ? "b2" : "";
                MessageBoxQueue.Show(box);
                for (int i = 0; i < 10; i++) h.Player.Tick();
                int buttons = type == 0 ? 1 : type == 3 ? 3 : 2;
                for (int i = 0; i < buttons; i++)
                {
                    string own = i == 0 ? "b0" : i == 1 ? "b1" : "b2";
                    string want = own + (on && i == box.EnterButton ? " [Enter]" : "") + (on && i == box.EscapeButton ? " [Esc]" : "");
                    // The one button both keys answer is cut back to " [Enter]" when " [Enter] [Esc]" would wrap its label.
                    string cut = on && i == box.EnterButton && i == box.EscapeButton ? own + " [Enter]" : want;
                    Assert.That(Label(i), Is.AnyOf(want, cut), $"type {type} button {i} hints {on}");
                    Assert.That(Lines(h, i), Is.EqualTo(1), $"type {type} button {i} label on one line");
                }
                Assert.That(c.ProcessKey(key), Is.True);
                for (int i = 0; i < 5; i++) h.Player.Tick();
                Assert.That(l.Answers, Has.Count.EqualTo(1), $"{key} answers the box");
                Assert.That(l.Answers[0].Item1, Is.EqualTo(key == "enter" ? box.EnterButton : box.EscapeButton), $"{key} presses the hinted button");
                Assert.That(c.IsIdle, Is.True);
            }
        }
    }

    /// <summary>The hints follow the movie's own box classes: imageYesNo (the game exit box) takes no Enter hint and Enter
    /// leaves it open; itemlock_confirm and itemlock_notify keep the labels their symbols draw (setButton does nothing there)
    /// and the hint goes after them, on the button Escape answers too.</summary>
    [Test]
    [GameData]
    public void KeyHintsKeepTheMoviesOwnLabelsAndKeys()
    {
        var (h, c) = Load();
        string Field(int i) => h.Child("m_button" + i, Box(h)) is { } b ? Rt.ToString(h.Get(h.Get(b, "textField"), "text")) : null;
        string[] Open(int type, bool hints)
        {
            c.KeyHints = hints;
            var box = MessageBoxQueue.Create(type, "x", new Listener { OnAnswer = MessageBoxQueue.Next }, "t");
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 10; i++) h.Player.Tick();
            return new[] { Field(0), Field(1) };
        }
        foreach (int type in new[] { 0x21, 0x22 })
        {
            var own = Open(type, false);
            MessageBoxQueue.Clear(0);
            Assert.That(own[0], Is.Not.Empty, $"type {type:x}: the symbol's own label");
            var hinted = Open(type, true);
            MessageBoxQueue.Clear(0);
            string want0 = type == 0x22 ? " [Enter] [Esc]" : " [Enter]";
            Assert.That(hinted[0], Is.AnyOf(own[0] + want0, own[0] + " [Enter]", own[0]), $"type {type:x}: button 0 keeps its own label");
            Assert.That(hinted[0], Does.StartWith(own[0]));
            if (type == 0x21) Assert.That(hinted[1], Is.AnyOf(own[1] + " [Esc]", own[1]), "itemlock_confirm: Escape's hint on button 1");
            else Assert.That(hinted[1], Is.EqualTo(own[1]));
        }
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };
        c.KeyHints = true;
        var exit = MessageBoxQueue.Create(0x17, "x", l, "t");
        exit.Btn0 = "Yes"; exit.Btn1 = "No"; exit.Btn2 = "";
        MessageBoxQueue.Show(exit);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        Assert.That(Field(0), Does.Not.Contain("[Enter]"), "imageYesNo: Enter does not answer, no hint");
        c.ProcessKey("enter");
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That((l.Answers.Count, c.CurrentBox), Is.EqualTo((0, exit)), "Enter leaves imageYesNo open");
        MessageBoxQueue.Clear(0);
        Assert.That(errors, Is.Empty);
    }

    /// <summary>Covers the plain tags of UIMessageBox::HandlePlainTag (@0x1419f9ba0, uimessagebox.cpp:899-1089):
    /// forcelogin (lobby quits + keeps box; other scenes return to login), unlockcash, itemlock_confirm, studyBindPet
    /// (silent no-op matching exe), bannerClose, rpsGameRequest, and coupleDanceRequest.</summary>
    [Test]
    [GameData]
    public void PlainTagsForceLoginUnlockCashItemLockBannerAndMicrogameRouteWithoutUnported()
    {
        var (h, c) = Load();
        var unported = new List<(int, string)>();
        c.UnportedTag += (b, t) => unported.Add((b, t));

        int exits = 0, forceReturns = 0, unlockCash = 0, lockConfirms = 0, bannerCloses = 0;
        var rps = new List<(int, string)>();
        var dance = new List<(int, uint, long)>();
        int sceneId = QuitFlow.LobbySceneId;
        c.SceneId = () => sceneId;
        c.GameExit += () => exits++;
        c.ForceLoginReturn += () => forceReturns++;
        c.UnlockCash = () => unlockCash++;
        c.ItemLockConfirm = () => lockConfirms++;
        c.BannerClose = () => bannerCloses++;
        c.AnswerRpsRequest = (b, name) => rps.Add((b, name));
        c.AnswerCoupleDanceRequest = (b, round, id) => dance.Add((b, round, id));

        // forcelogin on character select (0x620000d): quits and returns false (keeps box on non-type-0, or HandlePlainTag false)
        var box = MessageBoxQueue.Create(0, "version", null, MessageBoxController.ForceLoginTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Assert.That(c.HandlePlainTag(0, MessageBoxController.ForceLoginTag), Is.False);
        Assert.That((exits, forceReturns), Is.EqualTo((1, 0)));
        MessageBoxQueue.Next();

        // forcelogin on login scene (0x6200009): invokes ForceLoginReturn and returns true
        sceneId = QuitFlow.LoginSceneId;
        box = MessageBoxQueue.Create(0, "version", null, MessageBoxController.ForceLoginTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MessageBoxController.ForceLoginTag, null);
        Assert.That((exits, forceReturns, c.IsIdle), Is.EqualTo((1, 1, true)));

        // unlockcash: button 0 invokes UnlockCash, button 1 does not
        box = MessageBoxQueue.Create(1, "unlock", null, MessageBoxController.UnlockCashTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(1, box.Id, MessageBoxController.UnlockCashTag, null);
        Assert.That((unlockCash, c.IsIdle), Is.EqualTo((0, true)));
        box = MessageBoxQueue.Create(1, "unlock", null, MessageBoxController.UnlockCashTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MessageBoxController.UnlockCashTag, null);
        Assert.That((unlockCash, c.IsIdle), Is.EqualTo((1, true)));

        // itemlock_confirm: button 0 confirms, button 1 cancels
        box = MessageBoxQueue.Create(ItemLockDialogController.ConfirmBoxType, "", null, ItemLockDialogController.ConfirmTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(1, box.Id, ItemLockDialogController.ConfirmTag, null);
        Assert.That((lockConfirms, c.IsIdle), Is.EqualTo((0, true)));
        box = MessageBoxQueue.Create(ItemLockDialogController.ConfirmBoxType, "", null, ItemLockDialogController.ConfirmTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, ItemLockDialogController.ConfirmTag, null);
        Assert.That((lockConfirms, c.IsIdle), Is.EqualTo((1, true)));

        // studyBindPet: exe does nothing (returns false), and must not report UnportedTag
        box = MessageBoxQueue.Create(1, "pet", null, MessageBoxController.StudyBindPetTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Assert.That(c.HandlePlainTag(0, MessageBoxController.StudyBindPetTag), Is.False);
        MessageBoxQueue.Clear(0);

        // bannerClose: button 0 closes banner, button 1 does not
        box = MessageBoxQueue.Create(1, "close", null, MicrogameManager.BannerCloseTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(1, box.Id, MicrogameManager.BannerCloseTag, null);
        Assert.That((bannerCloses, c.IsIdle), Is.EqualTo((0, true)));
        box = MessageBoxQueue.Create(1, "close", null, MicrogameManager.BannerCloseTag);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MicrogameManager.BannerCloseTag, null);
        Assert.That((bannerCloses, c.IsIdle), Is.EqualTo((1, true)));

        // rpsGameRequest: forwards button and arg 0 (requester name)
        box = MessageBoxQueue.Create(1, "rps", null, MicrogameManager.RpsRequestTag);
        box.AddStringArg("Challenger");
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MicrogameManager.RpsRequestTag, null);
        Assert.That(rps, Is.EqualTo(new[] { (0, "Challenger") }));

        // coupleDanceRequest: forwards button, arg 0 (round) and arg 1 (requester id)
        box = MessageBoxQueue.Create(1, "dance", null, MicrogameManager.DanceRequestTag);
        box.Append(3u);
        box.Append(9876543210L);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(1, box.Id, MicrogameManager.DanceRequestTag, null);
        Assert.That(dance, Is.EqualTo(new[] { (1, 3u, 9876543210L) }));

        Assert.That(unported, Is.Empty, "none of the retail plain tags should raise UnportedTag");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>Covers the two-token tags of UIMessageBox::FUN_1419fa910 (@0x1419fa910, uimessagebox.cpp:1165-1200):
    /// use_function_item_ask (including arg 0 != 0 overflow prompt), currency_overflow_ask, and destroy_doll_item
    /// (gated by feature 0xd4 and checkbox token).</summary>
    [Test]
    [GameData]
    public void TwoTokenTagsUseFunctionAskCurrencyOverflowAskAndDestroyDollItem()
    {
        var (h, c) = Load();
        var unported = new List<(int, string)>();
        c.UnportedTag += (b, t) => unported.Add((b, t));

        int savedFuncAsk = 0, savedCurrencyAsk = 0;
        var used = new List<long>();
        var overflowPrompts = new List<(long, string, long)>();
        var destroyedDolls = new List<long>();
        bool featD4 = false;
        c.SaveDontAskFuncItem = () => savedFuncAsk++;
        c.SaveDontAskCurrencyOverflow = () => savedCurrencyAsk++;
        c.UseFunctionItem = uid => used.Add(uid);
        c.OpenCurrencyOverflowAsk = (uid, name, amt) => overflowPrompts.Add((uid, name, amt));
        c.FeatureEnabled = id => id == 0xd4 && featD4;
        c.DestroyDollItem = uid => destroyedDolls.Add(uid);

        // use_function_item_ask,true button 0 with arg 0 == 0: saves dont-ask and uses item
        var box = MessageBoxQueue.Create(0x1a, "open", null, MessageBoxController.UseFunctionItemAskTag);
        box.ItemUid = 101L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MessageBoxController.UseFunctionItemAskTag + ",true", null);
        Assert.That((savedFuncAsk, used.Count, overflowPrompts.Count), Is.EqualTo((1, 1, 0)));
        Assert.That(used[0], Is.EqualTo(101L));

        // use_function_item_ask,true button 1 (cancel): does not save or use
        box = MessageBoxQueue.Create(0x1a, "open", null, MessageBoxController.UseFunctionItemAskTag);
        box.ItemUid = 102L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(1, box.Id, MessageBoxController.UseFunctionItemAskTag + ",true", null);
        Assert.That((savedFuncAsk, used.Count), Is.EqualTo((1, 1)));

        // use_function_item_ask,false button 0 with arg 0 != 0: does not save dont-ask, opens currency overflow box
        box = MessageBoxQueue.Create(0x1a, "open", null, MessageBoxController.UseFunctionItemAskTag);
        box.ItemUid = 103L;
        box.Append(1);
        box.AddStringArg("Rue");
        box.Append(500L);
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MessageBoxController.UseFunctionItemAskTag + ",false", null);
        Assert.That((savedFuncAsk, used.Count), Is.EqualTo((1, 1)));
        Assert.That(overflowPrompts, Is.EqualTo(new[] { (103L, "Rue", 500L) }));

        // currency_overflow_ask,1 button 0: saves currency dont-ask and uses item
        box = MessageBoxQueue.Create(0x1a, "overflow", null, MessageBoxController.CurrencyOverflowAskTag);
        box.ItemUid = 104L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, MessageBoxController.CurrencyOverflowAskTag + ",1", null);
        Assert.That((savedCurrencyAsk, used.Count), Is.EqualTo((1, 2)));
        Assert.That(used[1], Is.EqualTo(104L));

        // destroy_doll_item,true with feature 0xd4 OFF: returns false, does not destroy
        box = MessageBoxQueue.Create(0x1a, "doll", null, FittingDollDialogController.DestroyDollItemTag);
        box.ItemUid = 201L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        Assert.That(c.HandleArgTag(0, FittingDollDialogController.DestroyDollItemTag + ",true"), Is.False);
        Assert.That(destroyedDolls, Is.Empty);
        MessageBoxQueue.Clear(0);

        // destroy_doll_item,false with feature 0xd4 ON: checkbox unchecked, does not destroy
        featD4 = true;
        box = MessageBoxQueue.Create(0x1a, "doll", null, FittingDollDialogController.DestroyDollItemTag);
        box.ItemUid = 202L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, FittingDollDialogController.DestroyDollItemTag + ",false", null);
        Assert.That(destroyedDolls, Is.Empty);

        // destroy_doll_item,true with feature 0xd4 ON and button 0: destroys doll item
        box = MessageBoxQueue.Create(0x1a, "doll", null, FittingDollDialogController.DestroyDollItemTag);
        box.ItemUid = 203L;
        MessageBoxQueue.Show(box);
        h.Player.Tick();
        c.OnClick(0, box.Id, FittingDollDialogController.DestroyDollItemTag + ",true", null);
        Assert.That(destroyedDolls, Is.EqualTo(new[] { 203L }));

        Assert.That(unported, Is.Empty, "none of the retail two-token tags should raise UnportedTag");
        Assert.That(errors, Is.Empty);
    }

    static UiModel FeatureModel(params int[] on)
    {
        var m = new UiModel(null);
        m.Features.Clear();
        foreach (int f in on) m.Features.Add(f);
        return m;
    }

    [Test]
    public void TheGroupEditBoxCarriesTheGroupNameAndAlpha()
    {
        // FillGroupObj @0x141a05470 (uimessageboxdata.cpp:459-465): groupName = argument 0, alpha = argument 1
        var box = new MessageBoxData(0x15);
        box.Args.Add("friends");
        box.Args.Add("3");
        var o = box.FillObj(false);
        Assert.That((o["groupName"], o["alpha"]), Is.EqualTo(("friends", 3)));
        o = new MessageBoxData(0x15).FillObj(false);
        Assert.That((o["groupName"], o["alpha"]), Is.EqualTo(("", 0)), "no arguments");
        Assert.That(new MessageBoxData(0x16).FillObj(false).ContainsKey("groupName"), Is.False, "other types");
    }

    [Test]
    public void TheItemLockConfirmBoxDescribesTheLockByTheFeatures()
    {
        // FillItemLockConfirmObj @0x141a05930 (uimessageboxdata.cpp:515-528)
        static string L(string k) => "<" + k[1..] + ">";
        string Desc(UiModel m) => (string)new MessageBoxData(0x21).FillObj(false, false, m, L)["itemLockConfirmDesc"];
        Assert.That(Desc(FeatureModel()), Is.EqualTo("<s_itemlock_msgbox_lock_desc_enable>\n\n<s_itemlock_msgbox_lock_desc_disable>"
            + "<s_itemlock_msgbox_lock_desc_disable_remakeoption>"));
        Assert.That(Desc(FeatureModel(0x38, 0x2e)), Is.EqualTo("<s_itemlock_msgbox_lock_desc_enable><s_itemlock_msgbox_lock_desc_enable_repacking>"
            + "\n\n<s_itemlock_msgbox_lock_desc_disable><s_itemlock_msgbox_lock_desc_disable_socket><s_itemlock_msgbox_lock_desc_disable_remakeoption>"));
        Assert.That(Desc(FeatureModel(0x2e)), Does.Contain("_disable><s_itemlock_msgbox_lock_desc_disable_socket>").And.Not.Contain("repacking"));
        Assert.That(new MessageBoxData(1).FillObj(false).ContainsKey("itemLockConfirmDesc"), Is.False);
    }

    [Test]
    public void TheInputResetBoxListsTheKeyboardAndThePadOfItsKind()
    {
        // FillInputSelectList @0x141a06250 (uimessageboxdata.cpp:582-600)
        var box = new MessageBoxData(6);
        box.Args.Add("1");
        string[] pads = { null, "$s_gameoption_input_select_xbox", "$s_gameoption_input_select_ps", "$s_gameoption_input_select_steam", null };
        for (int kind = 0; kind < pads.Length; kind++)
        {
            var o = box.FillObj(false, false, FeatureModel(Feature.GamePad), null, kind);
            var want = new List<object> { "$s_gameoption_input_select_keyboard" };
            if (pads[kind] != null) want.Add(pads[kind]);
            Assert.That((o["index"], o["inputList"]), Is.EqualTo(("1", want)), "pad kind " + kind);
        }
        var off = box.FillObj(false, false, FeatureModel(), null, 1);
        Assert.That(off["inputList"], Is.EqualTo(new List<object> { "$s_gameoption_input_select_keyboard" }), "feature 0xb5 off");
        Assert.That(new MessageBoxData(6).FillObj(false).ContainsKey("index"), Is.False, "no argument, no index");
        Assert.That(new MessageBoxData(5).FillObj(false).ContainsKey("inputList"), Is.False, "other types");
    }

    [Test]
    [GameData]
    public void EveryPerTypeBoxTextOfTheDataResolves()
    {
        // the keys FillItemLockConfirmObj localizes and FillInputSelectList lists, in the data set's flash table (UiAssets.Str)
        var d = DataSets.Dir();
        var set = TestData.Packs(d);
        var flash = GameStrings.FlashTable(set, "en", LobbyFeatures.LocaleOf(set));
        var model = new UiModel(null) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(set, f) };
        string[] keys =
        {
            "$s_itemlock_msgbox_lock_desc_enable", "$s_itemlock_msgbox_lock_desc_enable_repacking", "$s_itemlock_msgbox_lock_desc_disable",
            "$s_itemlock_msgbox_lock_desc_disable_socket", "$s_itemlock_msgbox_lock_desc_disable_remakeoption",
            "$s_gameoption_input_select_keyboard", "$s_gameoption_input_select_xbox", "$s_gameoption_input_select_ps", "$s_gameoption_input_select_steam",
        };
        var missing = keys.Where(k => !flash.ContainsKey(k)).ToList();
        TestContext.Out.WriteLine($"{DataSets.Name}: {keys.Length} keys, {keys.Length - missing.Count} in the flash table; missing: {string.Join(", ", missing)}; "
            + $"features 0x38 {model.IsFeatureEnabled(0x38)}, 0x2e {model.IsFeatureEnabled(0x2e)}, 0xb5 {model.IsFeatureEnabled(Feature.GamePad)}");
        string desc = (string)new MessageBoxData(0x21).FillObj(false, false, model, k => flash.TryGetValue(k, out var v) ? v : k)["itemLockConfirmDesc"];
        TestContext.Out.WriteLine("  itemLockConfirmDesc: " + desc.Replace("\n", " / "));
        Assert.That(desc, Does.Not.Contain("$s_itemlock"), "every text the data set's features use resolves");
    }

    /// <summary>A question that names an item in a FONT tag (its rarity's colour) shows the name in that colour, without the tag.</summary>
    [Test]
    [GameData]
    public void AQuestionShowsTheColourOfAnItemNameInIt()
    {
        var (h, _) = Load();
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "Keep <FONT color='#ff8000'>Sword</FONT>?", null, ""));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        static IEnumerable<AsTextField> Fields(AsDisplayObject o)
        {
            if (o is AsTextField t) yield return t;
            if (o is AsContainer c) foreach (var k in c.Children.ToList()) foreach (var f in Fields(k)) yield return f;
        }
        var field = Fields((AsDisplayObject)Box(h)).First(f => f.Text.Contains("Sword"));
        Assert.That(field.Text, Does.StartWith("Keep Sword?"));
        int at = field.Text.IndexOf("Sword");
        Assert.That(Rt.ToNumber(field.getTextFormat(at, at + 5).color), Is.EqualTo(0xff8000));
        Assert.That(Rt.ToNumber(field.getTextFormat(0, 4).color), Is.Not.EqualTo(0xff8000));
    }
}
