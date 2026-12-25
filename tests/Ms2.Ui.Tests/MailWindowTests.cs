using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The mailbox and the window a letter is written in, drawn by the engine, in both layouts over their real controllers: every
/// action is sent once, and a letter shows what the server said is in it.</summary>
[DataFixture(Source = nameof(Layouts))]
public partial class MailWindowTests
{
    readonly bool phone;
    public MailWindowTests(bool phone) => this.phone = phone;
    public static bool[] Layouts => [false, true];

    static PhoneKit Kit(int width) => new(new PhoneMetrics(PhonePartsTests.Phone, width), new PhonePartsTests.Letters());

    static MailInfo M(byte kind, long id, long sent, long expire = 100_000, long read = 0, long meso = 0) => new()
    {
        Kind = kind, Id = id, Sender = $"s{id}", Title = $"t{id}", Content = $"c{id}", SentTime = sent, ExpireTime = expire, ReadTime = read,
        Meso = new MailRange { Begin = meso },
    };

    static MailInfo With(MailInfo m, params int[] slots)
    {
        foreach (int s in slots) m.Attachments[s] = new MailAttachment { ItemId = 20000004, Uid = 700 + s, Slot = (byte)s, Rarity = 1, Amount = 1, Item = new EquipItem { Id = 20000004, Uid = 700 + s, Amount = 1, Rarity = 1 } };
        return m;
    }

    sealed class Box
    {
        public readonly MailBook Book = new(MailTexts.Empty());
        public readonly MailListController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public long Now = 1000, Ms;
        public UiHost Host;
        public NativeWindowHost Native;
        public PhoneMailWindow Page;
        public MailWindowState W => (MailWindowState)C.Native;
        readonly GameTables tables;

        public Box(bool phone, params MailInfo[] letters)
        {
            tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
            Book.Texts.CommonByKey = tables.Common;
            Book.Apply(new MailMessage.Listed(letters), false, 0);
            C = new MailListController(Book) { ServerTime = () => Now, Milliseconds = () => Ms, Send = Sent.Add, ShowBox = Boxes.Add };
            Open(phone);
        }

        public void Open(bool phone)
        {
            C.Native = null;
            var host = Native = phone ? new PhoneMailHost(C, Page = new PhoneMailWindow(Kit(PhoneMailWindow.LayoutWidth))) : new MailWindowHost(C);
            (host.Player.StageW, host.Player.StageH) = (1920, 1080);
            Host = new UiHost(host.Player, C, new UiModel(tables) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True);
            Answer(new MailMessage.EndList());
            Sent.Clear();
        }

        /// <summary>What the server says, and the frame after it.</summary>
        public void Answer(MailMessage m) { Book.Apply(m, true, Now); C.Process(); }
        public string[] Take() { var s = Sent.Select(p => p is MailDeleteRequest d ? "delete " + string.Join("+", d.Ids) : p is MailReadListRequest r ? "read " + string.Join("+", r.Ids) : p is MailCollectListRequest l ? "take " + string.Join("+", l.Ids) : p.ToString()).ToArray(); Sent.Clear(); return s; }
        public void Say(int button) { var b = Boxes.Single(); Boxes.Clear(); b.Callback(button, b); }
        public void Pick(long id) => W.PickRow(W.IndexOf(id));
    }

    static readonly string[] Nothing = Array.Empty<string>();

    /// <summary>A kind of currency without a sign has no text (as in the original); the ones after it are shown.</summary>
    [Test, GameData]
    public void AnAmountWithoutATextHidesNoOther()
    {
        var m = M(101, 1, 5);
        foreach (byte type in new byte[] { 3, 7, 4 }) m.Benefits.Add(new MailBenefit { Type = type, Sub = 0, Amount = 40 });
        var b = new Box(phone, m);
        b.Pick(1);
        Assert.That(b.W.Amounts.Select(a => a.Text), Is.EqualTo(new[] { b.C.PriceText(3, 40), b.C.PriceText(4, 40) }));
    }

    [Test, GameData]
    public void TakingAsksOnceAndShowsNothingAsTakenBeforeTheAnswer()
    {
        var b = new Box(phone, With(M(101, 1, 5, read: 1, meso: 50), 0, 2));
        b.Pick(1);
        b.W.PickAct(); b.W.PickAct();
        Assert.That(b.Take(), Is.EqualTo(new[] { new MailCollectRequest(1).ToString() }));
        Assert.That((b.W.Waiting, b.W.ActEnabled, b.W.RemoveEnabled, b.W.Letter.Holds, b.W.Letter.Slots, b.W.Amounts.Count), Is.EqualTo((true, false, false, true, 2, 1)));
        b.Answer(new MailMessage.CollectedAll(1, 1001));
        Assert.That((b.W.Waiting, b.W.ActEnabled, b.W.RemoveEnabled, b.W.Letter.Holds, b.W.Letter.Slots, b.W.Amounts.Count), Is.EqualTo((false, false, true, false, 0, 0)));
        b.W.PickAct();
        Assert.That(b.Take(), Is.EqualTo(Nothing), "an empty letter asks for nothing");
    }

    [Test, GameData]
    public void ARefusalLeavesTheLetterAsItIsAndCanBeTriedAgain()
    {
        var b = new Box(phone, With(M(101, 1, 5, read: 1), 0, 1));
        b.Pick(1);
        b.W.PickAct();
        b.Take();
        b.Answer(new MailMessage.Error(0, 0xb));      // the bag is full
        Assert.That((b.W.Waiting, b.W.Letter.Holds, b.W.Letter.Slots), Is.EqualTo((false, true, 2)));
        b.W.PickAct();
        Assert.That(b.Take(), Has.Length.EqualTo(1));
    }

    [Test, GameData]
    public void AnAnswerThatComesLateIsShownAndNothingIsSentForIt()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50));
        b.Pick(1);
        b.W.PickAct();
        b.Take();
        b.Ms += MailListController.AnswerMs - 1; b.C.Process();
        Assert.That(b.W.Waiting, Is.True);
        b.Ms++; b.C.Process();
        Assert.That((b.W.Waiting, b.W.ActEnabled, b.W.Letter.Holds), Is.EqualTo((false, true, true)), "no answer in that time: it can be asked for again");
        b.Answer(new MailMessage.CollectedAll(1, 1001));
        Assert.That((b.W.Letter.Holds, b.W.ActEnabled), Is.EqualTo((false, false)));
        Assert.That(b.Take(), Is.EqualTo(Nothing));
    }

    /// <summary>One slot after the other: what is left stays, and the letter still counts as one with something in it.</summary>
    [Test, GameData]
    public void APartlyTakenLetterShowsWhatIsLeft()
    {
        var b = new Box(phone, With(M(101, 1, 5, read: 1), 0, 1));
        b.Pick(1);
        b.W.PickAct();
        b.Answer(new MailMessage.Collected(1, true, 0, 1001));
        Assert.That((b.W.Letter.Holds, b.W.Letter.Slots, b.W.Rows[0].Holds), Is.EqualTo((true, 1, true)));
        b.Answer(new MailMessage.Collected(1, true, 1, 1001));
        Assert.That((b.W.Letter.Holds, b.W.Letter.Slots, b.W.Rows[0].Holds, b.W.Waiting), Is.EqualTo((false, 0, false, false)));
    }

    /// <summary>The items after a taken one move up: the details of the slot they stood in would be those of another item.</summary>
    [Test, GameData]
    public void OnAPhoneTheDetailsOfAnItemCloseWhenTheItemsMoveUp()
    {
        if (!phone) return;
        var b = new Box(true, With(M(101, 1, 5, read: 1), 0, 1, 2));
        b.Pick(1);
        b.Page.Settle();
        b.Page.LetterArea.Find("item 1").Tap();
        b.Page.Settle();
        Assert.That(b.Page.PopupName, Is.EqualTo("item"));
        b.Answer(new MailMessage.Collected(1, true, 0, 1001));
        b.Page.Settle();
        Assert.That((b.W.Letter.Slots, b.Page.PopupName), Is.EqualTo((2, (string)null)));
    }

    /// <summary>A title may have 100 letters, more than the line over the letter has room for.</summary>
    [Test, GameData]
    public void OnAPhoneATitleThatIsCutStandsWholeOverTheText()
    {
        if (!phone) return;
        string title = string.Join(" ", Enumerable.Range(1, 25).Select(i => $"w{i:00}"));
        var cut = M(1, 1, 5, read: 1);
        cut.Title = title;
        var b = new Box(true, cut, M(1, 2, 6, read: 1));
        string Shown(long id)
        {
            b.Pick(id);
            b.Page.Settle();
            return string.Join(" ", b.Page.LetterArea.List.Parts.Where(p => p.Name.StartsWith("line ")).Select(p => string.Concat(p.Texts.Select(t => t.Text)).Trim()));
        }
        b.W.PickTab(MailWindowState.PlayerTab);
        Assert.That(b.W.Rows, Has.Count.EqualTo(2));
        Assert.That(Shown(1), Is.EqualTo(title + " c1"));
        Assert.That(Shown(2), Is.EqualTo("c2"), "one that fits is not said twice");
    }

    /// <summary>The answer for one letter does not open it over another one that is read meanwhile.</summary>
    [Test, GameData]
    public void AnAnswerForAnotherLetterLeavesTheOpenOne()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50), M(101, 2, 6, read: 1, meso: 70));
        b.Pick(1);
        b.W.PickAct();
        b.Pick(2);
        b.Answer(new MailMessage.CollectedAll(1, 1001));
        Assert.That((b.W.OpenId, b.W.Letter.Holds, b.W.Rows[b.W.IndexOf(1)].Holds, b.W.Rows[b.W.IndexOf(2)].Holds), Is.EqualTo((2L, true, false, true)));
    }

    [Test, GameData]
    public void ALetterThatIsGoneOrOverCloses()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50), M(101, 2, 6, expire: 2000, read: 1, meso: 70));
        b.Pick(1);
        b.Answer(new MailMessage.Deleted(1));
        Assert.That((b.W.OpenId, b.W.IndexOf(1), b.W.Act), Is.EqualTo((0L, -1, MailAct.None)));
        b.Pick(2);
        b.Now = 1999; b.C.Process();
        Assert.That(b.W.OpenId, Is.EqualTo(2));
        b.Now = 2000; b.C.Process();
        Assert.That((b.W.OpenId, b.W.IndexOf(2), b.W.Act), Is.EqualTo((0L, -1, MailAct.None)));
        b.W.PickAct(); b.W.PickRemove();
        Assert.That((b.Take().Length, b.Boxes.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>A letter with something inside is deleted after the original's question only; no and Escape delete nothing.</summary>
    [TestCase(0, 1), TestCase(1, 0), TestCase(-1, 0), GameData]
    public void DeletingAsksFirst(int button, int requests)
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50));
        b.Pick(1);
        b.W.PickRemove();
        Assert.That(b.Take(), Is.EqualTo(Nothing));
        Assert.That(b.Boxes.Single().Msg, Is.EqualTo(b.Book.Texts.Common(0x237)), "it says that something is inside");
        b.Say(button);
        Assert.That(b.Take(), Is.EqualTo(Enumerable.Repeat("delete 1", requests)));
        Assert.That((b.W.Waiting, b.W.OpenId), Is.EqualTo((requests > 0, 1L)), "it is there until the server took it away");
        b.W.PickRemove();
        Assert.That(b.Boxes, Has.Count.EqualTo(1 - requests), "no second question while the answer is out");
    }

    /// <summary>The marked letters: those with something inside stay unless the question's box is ticked.</summary>
    [TestCase("", "delete 2"), TestCase("true", "delete 3+2+1"), GameData]
    public void TheMarkedLettersAreDeletedAsTheQuestionSays(string tag, string sent)
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50), M(101, 2, 6, read: 1), With(M(101, 3, 7, read: 1), 0));
        b.W.PickAll();
        Assert.That((b.W.AllMarked, b.W.MarkedEnabled), Is.EqualTo((true, true)));
        b.W.PickDeleteMarked();
        b.Boxes.Single().ClickedTag = tag;
        b.Say(0);
        Assert.That(b.Take(), Is.EqualTo(new[] { sent }));
        Assert.That(b.W.MarkedEnabled, Is.False, "the buttons wait");
        b.W.PickReadMarked(); b.W.PickTakeMarked(); b.W.PickDeleteMarked();
        Assert.That((b.Boxes.Count, b.Take().Length), Is.EqualTo((0, 0)));
    }

    [Test, GameData]
    public void AMarkOpensItsLetterAndAnOfferHasNone()
    {
        var offer = M(200, 9, 1, read: 1);
        (offer.AdName, offer.AdEnd) = ("offer", 50_000);
        var b = new Box(phone, offer, M(101, 1, 5, read: 1), M(101, 2, 6, read: 1));
        Assert.That(b.W.Rows.Select(r => r.Id), Is.EqualTo(new long[] { 9, 2, 1 }));
        b.W.PickMark(0);
        Assert.That((b.W.AnyMarked, b.W.OpenId), Is.EqualTo((false, 0L)));
        b.W.PickMark(1);
        Assert.That((b.W.Rows[1].Checked, b.W.OpenId, b.W.AllMarked), Is.EqualTo((true, 2L, false)));
        b.W.PickMark(2);
        Assert.That((b.W.OpenId, b.W.AllMarked), Is.EqualTo((1L, true)));
        b.W.PickMark(2);
        Assert.That((b.W.Rows[2].Checked, b.W.AllMarked), Is.EqualTo((false, false)));
        b.W.PickReadMarked();
        b.Say(0);
        Assert.That(b.Take(), Is.EqualTo(new[] { "read 2" }));
    }

    [Test, GameData]
    public void TheTabsAndPagesShowTheirLetters()
    {
        var b = new Box(phone, Enumerable.Range(1, 20).Select(i => M(101, i, i, read: 1)).Append(M(1, 100, 1)).ToArray());
        Assert.That((b.W.Rows.Count, b.W.CanGoBack, b.W.CanGoOn, b.W.PageNumber), Is.EqualTo((14, false, true, 1)));
        b.Pick(20);
        b.W.PickPage(true);
        Assert.That((b.W.Rows.Count, b.W.CanGoBack, b.W.CanGoOn, b.W.PageNumber, b.W.OpenId), Is.EqualTo((6, true, false, 2, 0L)));
        b.W.PickPage(true);
        Assert.That(b.W.PageNumber, Is.EqualTo(2));
        b.W.PickTab(MailWindowState.PlayerTab);
        Assert.That((b.W.Rows.Single().Id, b.W.PageNumber, b.W.Unread(MailWindowState.PlayerTab)), Is.EqualTo((100L, 1, 1)));
        b.Pick(100);
        Assert.That((b.W.Act, b.W.ActEnabled), Is.EqualTo((MailAct.Reply, true)));
    }

    /// <summary>"Original windows" and another screen put another window in the place of the open one: it shows the same.</summary>
    [Test, GameData]
    public void AWindowInThePlaceOfAnotherShowsTheSame()
    {
        var b = new Box(phone, Enumerable.Range(1, 20).Select(i => M(101, i, i, read: 1)).ToArray());
        b.W.PickPage(true);
        b.Pick(3);
        foreach (bool next in new[] { !phone, phone })
        {
            var was = b.C.Shown;
            b.Host.Unload();
            b.Open(next);
            b.C.ShowAgain(was);
            Assert.That((b.W.Tab, b.W.PageNumber, b.W.OpenId, b.W.Rows.Count), Is.EqualTo((0, 2, 3L, 6)));
            Assert.That(b.Take(), Is.EqualTo(Nothing));
        }
    }

    /// <summary>A request on its way and the marks go along: a second window is no way to take or delete twice.</summary>
    [Test, GameData]
    public void AWindowInThePlaceOfAnotherWaitsAndKeepsTheMarks()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50), M(101, 2, 6, read: 1), M(101, 3, 7, read: 1));
        b.W.PickMark(b.W.IndexOf(2));
        b.Pick(1);
        b.W.PickAct();
        Assert.That(b.Take(), Has.Length.EqualTo(1));
        b.Ms += 1000;
        var was = b.C.Shown;
        b.Host.Unload();
        b.Open(!phone);
        b.C.ShowAgain(was);
        Assert.That((b.W.Waiting, b.W.ActEnabled), Is.EqualTo((true, false)));
        Assert.That(b.W.Rows.Where(r => r.Checked).Select(r => r.Id), Is.EqualTo(new[] { 2L }));
        b.W.PickAct();
        Assert.That(b.Take(), Is.EqualTo(Nothing));
        b.Ms += MailListController.AnswerMs - 1000; b.C.Process();
        Assert.That(b.W.Waiting, Is.False, "the wait is as long as it was");
    }

    /// <summary>A question that was open while another request went out sends no second one.</summary>
    [Test, GameData]
    public void AQuestionAnsweredDuringARequestSendsNothing()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1), M(101, 2, 6, read: 1, meso: 50));
        b.Pick(1);
        b.W.PickRemove();
        Assert.That(b.Boxes, Has.Count.EqualTo(1));
        b.Pick(2);
        b.W.PickAct();
        Assert.That(b.Take(), Has.Length.EqualTo(1));
        b.Say(0);
        Assert.That(b.Take(), Is.EqualTo(Nothing));
    }

    /// <summary>The mark for all says what the page's marks say, also after the list was written again.</summary>
    [Test, GameData]
    public void TheMarkForAllFollowsTheList()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1), M(101, 2, 6, read: 1));
        b.W.PickAll();
        Assert.That(b.W.AllMarked, Is.True);
        b.C.RefreshMailList();
        Assert.That((b.W.AllMarked, b.W.Rows.All(r => r.Checked)), Is.EqualTo((true, true)));
        b.Answer(new MailMessage.Listed(new[] { M(101, 3, 7) }));
        b.Answer(new MailMessage.EndList());
        Assert.That((b.W.AllMarked, b.W.Rows.Count(r => r.Checked)), Is.EqualTo((false, 2)));
    }

    /// <summary>The refusal of a letter that is sent is no answer to a request of the list.</summary>
    [Test, GameData]
    public void ARefusedLetterIsNoAnswerToATake()
    {
        var b = new Box(phone, M(101, 1, 5, read: 1, meso: 50));
        b.Pick(1);
        b.W.PickAct();
        b.Answer(new MailMessage.Error(0, 1));
        Assert.That(b.W.Waiting, Is.True);
        b.Answer(new MailMessage.Error(0, 0x10));
        Assert.That(b.W.Waiting, Is.False);
    }

    // ---- writing

    sealed class Page
    {
        public readonly MailSendDialogController C;
        public readonly List<MailSendRequest> Sent = new();
        public readonly List<string> Notices = new();
        public long Ms;
        public NativeWindowHost Native;
        public PhoneMailSendWindow Finger;
        public UiHost Host;
        readonly GameTables tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        public MailSendState W => (MailSendState)C.Native;

        public Page(bool phone, MailInfo reply = null)
        {
            C = new MailSendDialogController
            {
                Send = p => Sent.Add((MailSendRequest)p), DateText = t => "D" + t, Milliseconds = () => Ms, Names = () => new[] { "Ann", "Anna", "Bob" },
                FormatId = (id, a) => id == 0x805 ? "Re: " + a[0] : $"<br><font color=\"#808080\">{a[0]} wrote:<br>{a[3]}</font>",
            };
            C.NoticeText += Notices.Add;
            C.SetReplyMail(reply);
            Open(phone);
        }

        public void Open(bool phone)
        {
            C.Native = null;
            Finger = null;
            if (phone) Native = new PhoneMailSendHost(C, Finger = new PhoneMailSendWindow(Kit(PhoneMailSendWindow.LayoutWidth))); else Native = new MailSendWindowHost(C);
            (Native.Player.StageW, Native.Player.StageH) = (1920, 1080);
            Host = new UiHost(Native.Player, C, new UiModel(tables) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True);
            Native.Player.Tick();
        }

        /// <summary>What "Original windows" and another screen do.</summary>
        public void Replace(bool phone)
        {
            var was = C.Typed;
            Host.Unload();
            Open(phone);
            C.TypeAgain(was);
        }

        public uint?[] Colors() { var f = W.Field(MailField.Content); return Enumerable.Range(0, f.text.Length).Select(f.ColorOf).ToArray(); }
        public void Fill(string receiver, string title, string content) => (W.Receiver, W.Title, W.Content) = (receiver, title, content);
    }

    [Test, GameData]
    public void ALetterIsSentOnce()
    {
        var p = new Page(phone);
        p.W.PickSend();
        Assert.That((p.Sent.Count, p.Notices.Count, p.W.Waiting), Is.EqualTo((0, 1, false)), "an empty letter is refused with its words");
        p.Fill("Ann", "Hi", "Body");
        p.W.PickSend(); p.W.PickSend(); p.C.OnSend();
        Assert.That(p.Sent, Is.EqualTo(new[] { new MailSendRequest("Ann", "Hi", "Body") }));
        Assert.That(p.W.Waiting, Is.True);
        p.C.OnMailError(1);
        Assert.That((p.W.Waiting, p.W.ReceiverFocused, p.W.Receiver, p.W.Content), Is.EqualTo((false, true, "Ann", "Body")), "a refusal keeps what was written and marks the receiver");
        p.W.PickSend();
        Assert.That(p.Sent, Has.Count.EqualTo(2));
        p.Ms += MailSendDialogController.AnswerMs;
        p.C.OnSend();
        Assert.That(p.Sent, Has.Count.EqualTo(3), "no answer in that time");
    }

    [Test, GameData]
    public void TheKeysGoThroughTheTextsAndEnterSendsNothing()
    {
        var p = new Page(phone);
        Assert.That(p.W.Focused, Is.EqualTo(MailField.Receiver), "it opens with the receiver");
        p.C.OnKeyCode(MailSendDialogController.EnterKey);
        Assert.That(p.W.Focused, Is.EqualTo(MailField.Title));
        p.C.OnKeyCode(MailSendDialogController.TabKey);
        Assert.That(p.W.Focused, Is.EqualTo(MailField.Content));
        p.Fill("Ann", "Hi", "one");
        p.W.Focus(MailField.Content, false);
        p.C.OnKeyCode(MailSendDialogController.EnterKey);
        Assert.That((p.W.Content, p.W.Focused), Is.EqualTo(("one", MailField.Content)), "the line break is the field's own, the window adds no second one");
        Assert.That(p.Sent, Is.Empty);
        p.C.OnKeyCode(MailSendDialogController.TabKey);
        Assert.That(p.W.Focused, Is.EqualTo(MailField.Receiver));
    }

    [Test, GameData]
    public void TheNamesCompleteTheReceiver()
    {
        var p = new Page(phone);
        p.W.Receiver = "an";
        p.C.UpdateCandidates();
        Assert.That(p.W.Names, Is.EqualTo(new[] { "Ann", "Anna" }));
        Assert.That(p.C.EscapeKey(), Is.True);
        Assert.That((p.W.NamesOpen, p.C.IsClosed), Is.EqualTo((false, false)), "Escape closes the names first");
        p.W.Receiver = "ann";
        p.C.UpdateCandidates();
        p.W.StepName(-1);
        p.C.OnKeyCode(MailSendDialogController.EnterKey);
        Assert.That((p.W.Receiver, p.W.NamesOpen, p.W.Focused), Is.EqualTo(("Anna", false, MailField.Receiver)));
    }

    [Test, GameData]
    public void AReplyQuotesInGrayAndSendsPlainText()
    {
        var p = new Page(phone, new MailInfo { Kind = 1, Id = 7, Sender = "Ann", Title = "Hi", Content = "words", SentTime = 5 });
        Assert.That((p.W.Receiver, p.W.Title), Is.EqualTo(("Ann", "Re: Hi")));
        Assert.That(p.W.Content, Does.Contain("Ann wrote:").And.Contain("words").And.Not.Contain("<"));
        Assert.That(p.W.Length, Is.EqualTo(p.W.Content.Length));
        if (p.Finger == null) return;
        var lines = p.Finger.Lines(PhoneKit.White);
        Assert.That(lines[0], Is.Empty, "the answer goes over the quote");
        Assert.That(lines.Skip(1).SelectMany(l => l).Select(r => r.Color), Is.Not.Empty.And.All.EqualTo(0x808080u));
    }

    [Test, GameData]
    public void AnotherWindowHasTheDraftWithItsColoursAndTheCaret()
    {
        var p = new Page(phone, new MailInfo { Kind = 1, Id = 7, Sender = "Ann", Title = "Hi", Content = "a < b & c\nwords", SentTime = 5 });
        p.W.Focus(MailField.Content, false);
        p.W.Field(MailField.Content).setSelection(4, 2);
        var (text, colors) = (p.W.Content, p.Colors());
        Assert.That(colors, Has.Some.EqualTo(0x808080u).Or.Some.EqualTo(0xff808080u));
        foreach (bool next in new[] { !phone, phone })
        {
            p.Replace(next);
            Assert.That(p.W.Content, Is.EqualTo(text));
            Assert.That(p.Colors(), Is.EqualTo(colors));
            var f = p.W.Field(MailField.Content);
            Assert.That((p.W.Focused, f.selectionBeginIndex, f.selectionEndIndex, f.caretIndex), Is.EqualTo((MailField.Content, 2, 4, 2)));
        }
    }

    [Test, GameData]
    public void AnotherWindowWaitsForTheSameLetter()
    {
        var p = new Page(phone);
        p.Fill("Ann", "Hi", "Body");
        p.W.PickSend();
        p.Replace(!phone);
        Assert.That(p.W.Waiting, Is.True);
        p.W.PickSend(); p.C.OnSend();
        Assert.That(p.Sent, Has.Count.EqualTo(1));
        p.C.OnMailError(0x10);
        Assert.That(p.W.Waiting, Is.True, "a letter that cannot be taken from says nothing about the one that is sent");
        p.C.OnMailError(0x18);
        Assert.That(p.W.Waiting, Is.False);
    }

    /// <summary>What was typed before is not typed again: no names open over it and the full letter is not told once more.</summary>
    [Test, GameData]
    public void AnotherWindowOpensNoNamesAndTellsNothing()
    {
        var p = new Page(phone);
        p.Fill("an", "Hi", new string('x', 3000));
        p.C.UpdateCandidates();
        Assert.That(p.W.NamesOpen, Is.True);
        p.Notices.Clear();
        p.Replace(!phone);
        Assert.That((p.W.NamesOpen, p.Notices.Count, p.W.Receiver), Is.EqualTo((false, 0, "an")));
    }

    /// <summary>Escape reaches the window before the key does: no names again for it.</summary>
    [Test, GameData]
    public void EscapeLeavesTheNamesClosed()
    {
        var p = new Page(phone);
        Assert.That(new[] { 'a', 8, 0x1b }.Any(c => p.C.KeyTyped(c)), Is.False, "the drawn field tells its own changes");
    }

    /// <summary>While the letter is typed it stands between the title bar and the keyboard; the other two texts stay in sight for themselves.</summary>
    [Test, GameData]
    public void TheKeyboardLeavesTheTextThatIsTyped()
    {
        if (!phone) return;
        var p = new Page(true);
        var w = p.Finger;
        int free = PhonePartsTests.Phone.Height - 700, all = w.BoxOf(MailField.Content).Bottom;
        w.Keyboard = 700;
        Assert.That(w.BoxOf(MailField.Content).Bottom, Is.LessThanOrEqualTo(free));
        Assert.That(w.BoxOf(MailField.Receiver).Bottom, Is.LessThan(w.BoxOf(MailField.Content).Y));
        p.W.Focus(MailField.Content, false);
        w.Settle();
        Assert.That(w.BoxOf(MailField.Content).Y, Is.EqualTo(w.BoxOf(MailField.Receiver).Y));
        Assert.That(w.Page.Find("receiver"), Is.Null);
        w.Keyboard = 0;
        w.Settle();
        Assert.That(w.BoxOf(MailField.Content).Bottom, Is.EqualTo(all));
        Assert.That(w.Page.Find("receiver"), Is.Not.Null);
    }
}

/// <summary>A text's own lines, for a page that draws them.</summary>
public class PhoneParagraphTests
{
    [Test]
    public void TheEmptyLinesOfALetterStay()
    {
        var lines = PhoneMarkup.Paragraphs("one<br><br><font color=\"#ff0000\">two</font> three\n- four", PhoneKit.White);
        Assert.That(lines.Select(l => string.Concat(l.Select(r => r.Text))), Is.EqualTo(new[] { "one", "", "two three", "- four" }));
        Assert.That((lines[2][0].Color == PhoneKit.White, lines[2][^1].Color == PhoneKit.White), Is.EqualTo((false, true)));
    }
}
