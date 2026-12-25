using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>An answer reaches the box it was meant for, once: also when another box moves up under the player's finger, when a key or
/// click comes twice, and when the box changes from one drawing to the other.</summary>
public partial class MessageBoxTests
{
    [Test]
    [GameData]
    public void TheBoxThatMovesUpTakesNoPressForTheGrace([Values("click", "enter", "time", "withdraw", "closed")] string how, [Values] bool native)
    {
        var s = Drawn();
        if (!native) s.Boxes.Native = null;
        long now = 1000;
        s.Boxes.NowMs = () => now;
        s.Boxes.PlayerInputNow = () => how is "click" or "enter" or "withdraw";     // the press is the player's, the box that moves up is not
        var destroy = Ask(1, "destroy");
        var invite = Ask(1, "invite", b => { b.Extra = "invite"; if (how == "time") b.SetTimer(2, 0, ""); });
        var box = MessageBoxQueue.Current();
        s.Run(0.6);
        now += 5000;
        Assert.That((box.Msg, s.Boxes.InputGuarded), Is.EqualTo(("invite", false)));
        switch (how)
        {
            case "click": if (native) s.Click(BoxItem.Button, 1); else Click(s.Movie, "m_button1"); break;
            case "enter": s.Boxes.ProcessKey("enter"); break;
            case "time": for (int i = 0; i < 300 && MessageBoxQueue.Current() == box; i++) { s.Movie.Player.AdvanceTime(17); s.Run(1 / 60.0); } break;
            case "withdraw": MessageBoxQueue.Withdraw(box); break;
            case "closed": MessageBoxQueue.Next(); break;
        }
        Assert.That(MessageBoxQueue.Current()?.Msg, Is.EqualTo("destroy"));
        Assert.That(s.Boxes.InputGuarded, Is.True, "the second press belongs to the box before");
        s.Boxes.ProcessKey("enter");
        Assert.That(destroy.Answers, Is.Empty);
        Assert.That(invite.Answers, Has.Count.EqualTo(how is "withdraw" or "closed" ? 0 : 1));
        now += MessageBoxController.DefaultInputGraceMs;
        s.Boxes.ProcessKey("enter");
        Assert.That(destroy.Answers, Is.EqualTo(new[] { (0, "tag") }));
    }

    /// <summary>The presses made while a slow box opens come after it: the grace counts from when it stands there.</summary>
    [Test]
    [GameData]
    public void ASlowOpenLeavesTheGraceWhole()
    {
        var s = Drawn();
        long now = 1000;
        s.Boxes.NowMs = () => now;
        s.Boxes.PlayerInputNow = () => false;
        s.Boxes.PlaySound = _ => now += 400;        // the box takes that long
        var l = Ask(1, "Join?", b => b.Sound = "open");
        s.Boxes.ProcessKey("enter");
        Assert.That((s.Boxes.InputGuarded, l.Answers.Count), Is.EqualTo((true, 0)));
        now += MessageBoxController.DefaultInputGraceMs;
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Has.Count.EqualTo(1));
    }

    /// <summary>The question behind an answer (is the item really to be sold), also when it comes from the server a moment later, or after
    /// the first box is gone.</summary>
    [Test]
    [GameData]
    public void TheBoxAnAnswerOpensTakesNoPressForTheGrace([Values("within", "after", "later")] string when)
    {
        var s = Drawn();
        long now = 1000;
        s.Boxes.NowMs = () => now;
        s.Boxes.PlayerInputNow = () => when != "later";
        var second = new Listener { OnAnswer = MessageBoxQueue.Next };
        void Second() => MessageBoxQueue.Show(MessageBoxQueue.Create(1, "really?", second, "really"));
        MessageBoxQueue.Show(MessageBoxQueue.CreateWithCallback("sell?", 1, (_, _) => { if (when == "within") Second(); return true; }));
        s.Run(0.6);
        now += 5000;
        s.Boxes.ProcessKey("enter");
        if (when == "later") now += 100;
        if (when != "within") Second();
        Assert.That(MessageBoxQueue.Current()?.Msg, Is.EqualTo("really?"));
        Assert.That(s.Boxes.InputGuarded, Is.True);
        s.Boxes.ProcessKey("enter");
        Assert.That(second.Answers, Is.Empty);
        now += MessageBoxController.DefaultInputGraceMs;
        s.Boxes.ProcessKey("enter");
        Assert.That(second.Answers, Is.EqualTo(new[] { (0, "really") }));
    }

    /// <summary>An invite that opens over nothing takes no Enter that was typed for the chat; the box a click opened is ready at once.</summary>
    [Test]
    [GameData]
    public void OnlyABoxThePlayerOpenedIsReadyAtOnce()
    {
        var (_, c) = Load();
        long now = 1000;
        bool input = false;
        (c.NowMs, c.PlayerInputNow) = (() => now, () => input);
        var l = Ask();
        Assert.That(c.InputGuarded, Is.True);
        c.ProcessKey("enter");
        Assert.That(l.Answers, Is.Empty);
        now += MessageBoxController.DefaultInputGraceMs;
        c.ProcessKey("enter");
        Assert.That(l.Answers, Has.Count.EqualTo(1));
        now += 5000;
        input = true;
        l = Ask();
        Assert.That(c.InputGuarded, Is.False);
        c.ProcessKey("enter");
        Assert.That(l.Answers, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ASecondEnterRightBehindTheFirstAnswersNoBoxThatStays()
    {
        var s = Drawn();
        int woken = 0;
        var l = new Listener();         // the box stays open
        var box = MessageBoxQueue.Create(5, "name", l, "tag");
        box.SetInput(0, "abc", 20, 0, 0);
        MessageBoxQueue.Show(box);
        s.Run(0.6);
        s.Window.TakeDirty();
        s.Window.Changed = () => woken++;
        s.Boxes.ProcessKey("enter");
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,abc") }));
        Assert.That((s.Window.Counting, woken > 0), Is.EqualTo((true, true)), "the canvas runs until the pause is over");
        s.Boxes.ProcessKey("escape");
        Assert.That(l.Answers, Has.Count.EqualTo(2), "Escape waits for nothing");
        s.Run(MessageBoxWindow.AnswerPause + 0.1);
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Has.Count.EqualTo(3));
        s.Shell.Player.TypeText("d");
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers[^1], Is.EqualTo((0, "tag,d")), "another text is another answer");
    }

    static readonly (string Name, int Type, Action<MessageBoxData> More)[] Changing =
    {
        ("question", 1, null),
        ("name", 5, b => b.SetInput(0, "abc", 20, 0, 0)),
        ("emptied name", 5, b => b.SetInput(0, "abc", 20, 0, 0)),
        ("money", 7, b => b.SetInput(1, "1200", 9, 0, 0)),
        ("fund", 8, b => b.SetInput(1, "", 13, 0, 0)),
        ("error", 0xa, b => b.SetInput(0, "abc", 20, 0, 0)),
        ("room", 0xc, b => b.SetInput(1, "", 3, 0, 0)),
        ("delete", 0xe, b => { b.SetInput(2, "Solo", 0, 0, 0); b.SetCheckbox0("Delete", false); }),
        ("checks", 0x19, b => { b.SetCheckbox0("First", false); b.SetCheckbox1("Second", true); }),
        ("terms", 0x1b, b => b.SetCheckbox0("I agree", false)),
        ("list", 0x16, b => b.SetChoices("Bob", new[] { "New chat", "Chat 1", "Chat 2" })),
        ("packages", 0x24, b => { b.SetButtonPreset(1); Packages(b, (60, 100, 0), (0, 55, 0), (1445, 12345, 0)); b.SetCheckbox0("Extend it", false); }),
        ("trade", 0x12, b => b.SetItem(Potion())),
        ("craft", 0x23, b => b.SetItem(Potion())),
        ("many", 0x29, b => b.SetItem(Potion())),
    };
    static IEnumerable<string> ChangingNames => Changing.Select(c => c.Name);

    /// <summary>The option of the original windows, and the screen reader's, are changed while a box is up: it is the same box in the other
    /// drawing, with what the player did in it, and answers once as it would have.</summary>
    [Test]
    [GameData]
    public void ABoxChangesItsDrawingAtOnceAndKeepsWhatWasDoneInIt([ValueSource(nameof(ChangingNames))] string name, [Values] bool toMovie)
    {
        var (_, type, more) = Changing.Single(c => c.Name == name);
        var s = Drawn();
        bool original = !toMovie;
        s.Window.CanDraw = () => !original;
        int sounds = 0;
        s.Boxes.PlaySound = _ => sounds++;
        var l = Ask(type, "Sure?", b => { b.Title = "Title"; more?.Invoke(b); });
        s.Run(0.8);
        Assert.That(s.Boxes.DrawnNative, Is.EqualTo(toMovie));

        IMessageBoxForm Form() => s.Boxes.DrawnNative ? s.Window : new MessageBoxMovieForm(() => s.Movie);
        var before = Form().StateOf(Form().Current);
        string Other(string text) => name switch { "emptied name" => "", "money" or "fund" => "3,400", "room" or "trade" or "craft" or "many" => "12", _ => "Other" };
        var done = new BoxState(before.Texts.Select(Other).ToArray(), before.Checks.Select(c => !c).ToArray(), before.Row < 0 ? -1 : 1, "");
        Form().Restore(Form().Current, done);
        if (name == "error") { s.Boxes.UpdateErrorMessage("Taken."); done = done with { Error = "Taken." }; }
        string Said(BoxState b) => $"{string.Join("|", b.Texts)} {string.Join(",", b.Checks)} {b.Row} {b.Error}";
        Assert.That(Said(Form().StateOf(Form().Current)), Is.EqualTo(Said(done)));

        sounds = 0;
        original = toMovie;
        s.Boxes.ChooseForm();
        Assert.That(s.Boxes.DrawnNative, Is.EqualTo(!toMovie));
        Assert.That(Said(Form().StateOf(Form().Current)), Is.EqualTo(Said(done)));
        Assert.That((s.Window.Box != null, Rt.ToInt32(s.Movie.Get(s.Movie.Get(s.Movie.Entity, "m_msgBoxArray"), "length"))), Is.EqualTo((!toMovie, toMovie ? 1 : 0)), "one box");
        Assert.That((l.Answers.Count, sounds), Is.EqualTo((0, 0)));
        s.Boxes.ChooseForm();       // nothing changed: nothing opens anew
        s.Run(0.8);
        if (toMovie) Click(s.Movie, "m_button0"); else s.Click(BoxItem.Button);
        string tag = name switch
        {
            "name" or "error" or "delete" => "tag,Other", "emptied name" => "tag,", "money" => "tag,3400", "fund" => "3,400:3,400", "room" => "tag,12,12", "checks" => "tag,true,false",
            "terms" => "tag,checkbox0:true", "packages" => "true,2", "trade" or "craft" or "many" => "tag,12", _ => "tag",
        };
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, tag) }));
        s.Run(0.6);
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    /// <summary>A box that another one pushes aside (a party invite over "how many to drop") comes back as the player left it, not with
    /// the number it opened with: that is the whole stack, and Enter takes it.</summary>
    [Test]
    [GameData]
    public void ABoxPushedAsideComesBackAsThePlayerLeftIt([ValueSource(nameof(ChangingNames))] string name, [Values("answer", "time", "withdraw")] string how, [Values] bool native)
    {
        var (_, type, more) = Changing.Single(c => c.Name == name);
        var s = Drawn();
        if (!native) s.Boxes.Native = null;
        IMessageBoxForm form = native ? s.Window : new MessageBoxMovieForm(() => s.Movie);
        var l = Ask(type, "Sure?", b => { b.Title = "Title"; more?.Invoke(b); });
        s.Run(0.8);
        var before = form.StateOf(form.Current);
        var done = new BoxState(before.Texts.Select(_ => type is 5 or 0xa or 0xe ? "Other" : "7").ToArray(), before.Checks.Select(c => !c).ToArray(), before.Row < 0 ? -1 : 1, "");
        form.Restore(form.Current, done);
        string Said(BoxState b) => $"{string.Join("|", b.Texts)} {string.Join(",", b.Checks)} {b.Row} {b.Error}";
        string left = Said(form.StateOf(form.Current));
        Assert.That(left, Is.EqualTo(Said(done)));

        var invite = Ask(1, "Join?", b => { b.Extra = "invite"; if (how == "time") b.SetTimer(2, 1, "<{0}>"); });
        var asked = s.Boxes.CurrentBox;
        s.Run(0.5);
        if (how == "answer") s.Boxes.ProcessKey("escape");
        else if (how == "withdraw") MessageBoxQueue.Withdraw(asked);
        else s.Run(2.2);
        s.Run(0.5);
        Assert.That(invite.Answers, Has.Count.EqualTo(how == "withdraw" ? 0 : 1));
        Assert.That(s.Boxes.CurrentBox?.Extra, Is.EqualTo("tag"));
        Assert.That(Said(form.StateOf(form.Current)), Is.EqualTo(left));
        Assert.That(l.Answers, Is.Empty);
    }

    static string PushedAsideByAnError(int inputType, bool digits, bool native)
    {
        var s = Drawn();
        if (!native) s.Boxes.Native = null;
        var (boxes, movie) = (s.Boxes, s.Movie);
        IMessageBoxForm form = native ? s.Window : new MessageBoxMovieForm(() => movie);
        var box = MessageBoxQueue.Create(10, "Which?", null, "");
        box.SetInput(inputType, "", 6, 0, 0);
        box.InputDigits = digits;
        string read = null;
        box.Callback = (_, b) =>
        {
            read = boxes.InputText(b);
            MessageBoxQueue.Show(MessageBoxQueue.Create(0, "Not that.", null, "error"));
            return false;
        };
        MessageBoxQueue.Show(box);
        s.Run(0.8);
        form.SetInputText(form.Current, "123");
        s.Boxes.OnClick(0, box.Id, box.Extra, form.Current);
        Assert.That((read, s.Boxes.CurrentBox?.Extra), Is.EqualTo(("123", "error")));
        s.Run(0.5);
        MessageBoxQueue.Withdraw(s.Boxes.CurrentBox);
        s.Run(0.5);
        Assert.That(s.Boxes.CurrentBox, Is.SameAs(box));
        return form.InputText(form.Current);
    }

    /// <summary>A password that was answered is not in its box any more when an error box has stood over it; a name is, to be put right.</summary>
    [TestCase(2, true, "")]
    [TestCase(5, false, "")]
    [TestCase(2, false, "123")]
    [GameData]
    public void AnAnsweredPasswordDoesNotComeBack(int inputType, bool digits, string back)
    {
        foreach (bool native in new[] { true, false }) Assert.That(PushedAsideByAnError(inputType, digits, native), Is.EqualTo(back), native ? "drawn" : "movie");
    }

    /// <summary>The fields stay for the next box: nothing of the last one is left in them.</summary>
    [Test]
    [GameData]
    public void AClosedBoxLeavesNothingInItsFields([Values(5, 0xc)] int type)
    {
        var s = Drawn();
        Ask(type, "Which?", b => b.SetInput(0, "", 12, 0, 0));
        s.Run(0.8);
        foreach (var f in s.Window.Fields.Take(s.Window.Box.Entries.Count)) { f.Focus(true); s.Shell.Player.TypeText("12"); }
        Assert.That(s.Window.Fields[0].Text, Is.EqualTo("12"));
        s.Boxes.ProcessKey("escape");
        s.Run(0.8);
        Assert.That(s.Window.Fields.Select(f => f.Text), Is.All.Empty);
    }

    /// <summary>The second of two quick taps comes when the box is there already: it does nothing in it, and leaves its line the keys.</summary>
    [Test]
    [GameData]
    public void ASecondTapLeavesTheNewBoxItsKeys([Values(BoxItem.Input, BoxItem.Button)] BoxItem on)
    {
        var s = Drawn(Pixel);
        var l = Ask(5, "Which?", b => b.SetInput(0, "Name", 12, 0, 0));
        s.Run(0.1);
        s.Click(on);
        Assert.That((s.Window.Fields[0].Focused, l.Answers.Count), Is.EqualTo((true, 0)));
        s.Shell.Player.TypeText("a");
        Assert.That(s.Window.Fields[0].Text, Is.EqualTo("a"), "what stood in it is selected as before");
    }

    /// <summary>A phone shows its digits for the house's password, and its letters again for the next box; every box for one text opens the keyboard.</summary>
    [Test]
    [GameData]
    public void OnlyABoxForDigitsHasTheDigitsKeyboard([Values] bool native)
    {
        var s = Drawn(Pixel);
        if (!native) s.Boxes.Native = null;
        foreach (bool digits in new[] { true, false })
        {
            Ask(10, "Which?", b => { b.SetInput(2, "", 6, 0, 0); b.InputDigits = digits; });
            s.Run(0.8);
            var field = (native ? s.Shell.Player : s.Movie.Player).Focus as AsTextField;
            Assert.That(field?.KeyboardDigits, Is.EqualTo(digits));
            s.Boxes.ProcessKey("escape");
            s.Run(0.8);
        }
        Assert.That((native ? s.Host : s.Movie).Controller.OpensKeyboard, Is.True);
    }

    [Test]
    [GameData]
    public void TheSecondsGoOnWhenABoxChangesItsDrawing([Values] bool toMovie, [Values(0, 1)] int shown)
    {
        var s = Drawn();
        bool original = !toMovie;
        s.Window.CanDraw = () => !original;
        var l = Ask(1, "invite", b => b.SetTimer(20, shown, "<{0}>"));
        void Seconds(int n) { for (int i = 0; i < n * 60; i++) { s.Movie.Player.AdvanceTime(1000 / 60.0); s.Shell.Advance(1 / 60.0); } }
        Seconds(12);
        original = toMovie;
        s.Boxes.ChooseForm();
        Seconds(6);
        Assert.That(l.Answers, Is.Empty);
        Seconds(4);
        Assert.That(l.Answers, Has.Count.EqualTo(1), "not from the start again");
    }

    /// <summary>The drawing changes at any moment around the end of the box's time: one answer.</summary>
    [Test]
    [GameData]
    public void ABoxWhoseTimeIsUpAsItChangesAnswersOnce([Values(0, 1)] int shown, [Values] bool toMovie)
    {
        var s = Drawn();
        bool original = false;
        s.Window.CanDraw = () => !original;
        void Frame() { s.Movie.Player.AdvanceTime(1000 / 60.0); s.Shell.Advance(1 / 60.0); }
        for (int at = 110; at < 200; at += 3)
        {
            original = !toMovie;
            var l = Ask(1, "invite", b => { b.Extra = "invite" + at; b.SetTimer(2, shown, "<{0}>"); });
            for (int i = 0; i < at; i++) Frame();
            original = toMovie;
            s.Boxes.ChooseForm();
            for (int i = 0; i < 90; i++) Frame();
            Assert.That(l.Answers, Has.Count.EqualTo(1), $"changed in frame {at}");
            Assert.That(s.Boxes.IsIdle, Is.True);
        }
    }

    /// <summary>A link: the place and the words are the movie's, a press opens the page and leaves the box as it is.</summary>
    [Test]
    [GameData]
    public void TheTermsDrawTheirLinkAndItIsNoAnswer([Values] bool phone)
    {
        var s = Drawn(phone ? Pixel : null);
        var pages = new List<string>();
        s.Movie.Model.OpenExternalWeb = pages.Add;
        Listener Terms(string title = "") => Ask(0x1b, "Terms", b =>
        {
            b.Title = title;
            b.SetCheckbox0("I agree", false);
            b.Flags |= 0x40;
            (b.LinkTitle, b.LinkUrl) = ("More about it", "https://example.org/terms");
        });
        s.Boxes.Native = null;
        Terms();
        s.Run(0.6);
        // one data set's movie has no such line: its terms name the page nowhere
        var link = s.Movie.Child("m_hyperLink", Box(s.Movie)) as AsDisplayObject;
        var box = (AsDisplayObject)Box(s.Movie);
        var place = link?.GetBounds(null);
        if (link is not null) Assert.That(link.visible, Is.True);
        MessageBoxQueue.Clear(1);

        s.Boxes.Native = s.Window;
        var l = Terms();
        Assert.That(s.Boxes.DrawnNative, Is.True);
        s.Run(0.8);
        var ours = s.Window.Laid.Find(BoxItem.Link);
        Assert.That(MessageBoxLayout.TextOf(ours.Of, s.Window.Box), Does.Contain("More about it").And.Contains("#0000FF"));
        if (place is { } there) Assert.That((ours.Of.X, ours.Of.Y), Is.EqualTo((there.X - box.x, there.Y - box.y)).Within(1.1));
        s.Click(BoxItem.Link);
        Assert.That(pages, Is.EqualTo(new[] { "https://example.org/terms" }));
        Assert.That(l.Answers, Is.Empty);
        s.Click(BoxItem.Check);
        s.Run(0.1);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,checkbox0:true") }));

        // with a title too, both are read
        Terms("Title");
        var title = s.Window.Laid.Places.Single(p => p.Of.Name == "m_title");
        Assert.That(s.Window.Laid.Find(BoxItem.Link).Y, Is.GreaterThanOrEqualTo(title.Y + title.Height));
        // no other kind has a place for a link: it opens all the same, as the movie's does
        MessageBoxQueue.Clear(1);
        Ask(1, "Sure?", b => { b.Flags |= 0x40; b.LinkTitle = "More"; });
        Assert.That((s.Boxes.DrawnNative, s.Window.Laid.Find(BoxItem.Link)), Is.EqualTo((true, (BoxPlace)null)));
    }

    /// <summary>The row of the check box reaches a little into the text under it. A label of two lines pushes that text down by all it needs.</summary>
    [Test]
    [GameData]
    public void ALabelOfTwoLinesKeepsClearOfTheTextUnderIt([Values(1, 2, 3)] int lines)
    {
        var s = Drawn();
        s.Window.Measure = (e, _, _) => e.Item == BoxItem.Check ? (lines * 18, 18) : (18, 18);
        Ask(0x24, "Sure?", b => { b.SetButtonPreset(1); Packages(b, (60, 100, 0), (0, 55, 0), (1445, 12345, 0)); b.SetCheckbox0("Take this one from now on", false); });
        var check = s.Window.Laid.Find(BoxItem.Check);
        var under = s.Window.Laid.Places.Single(p => p.Of.Name == "m_extraBuffDesc");
        if (lines == 1) Assert.That(under.Y - check.Y, Is.EqualTo(under.Of.Y - check.Of.Y), "one line: the original's place");
        else Assert.That(under.Y, Is.GreaterThanOrEqualTo(check.Y + check.Height));
    }

    /// <summary>The box closes at any answer, and the one that waited behind it shows: as in the original, whose bingo leaves the closing
    /// to the box and whose cube question closes it itself.</summary>
    [Test]
    [GameData]
    public void TheAnsweredQuestionGivesWayToTheNextBox([Values("bingo", "cube")] string of, [Values(0, 1)] int button)
    {
        var s = Drawn();
        long now = 1000;
        s.Boxes.NowMs = () => now;
        int removed = 0;
        Ask(1, "behind");
        MessageBoxQueue.Show(of == "bingo" ? MessageBoxQueue.Create(1, "mark it?", new BingoEventDialogController(new BingoBoard()), "3")
            : MessageBoxQueue.Create(1, "remove it?", new CubeRemoveQuestion(() => removed++), CubeRemoveQuestion.Tag));
        s.Run(0.6);
        now += 5000;
        s.Click(BoxItem.Button, button);
        Assert.That((MessageBoxQueue.Current()?.Msg, removed), Is.EqualTo(("behind", of == "cube" && button == 0 ? 1 : 0)));
    }
}
