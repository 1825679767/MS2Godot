using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The drawn window that asks for a name and a line of text: every answer the player gives it, and every answer of the
/// server, does its work once.</summary>
[NonParallelizable]
public partial class CommunityQuestionTests
{
    sealed class Run
    {
        public readonly BuddyBook Book = new() { Common = id => $"#{id:x}" };
        public readonly List<IOutPacket> Sent = [];
        public readonly List<string> Notices = [];
        public readonly List<MessageBoxData> Boxes = [];
        /// <summary>The boxes nobody has answered yet.</summary>
        public readonly List<MessageBoxData> Up = [];
        public readonly CommunityQueryController C;
        public readonly CommunityQueryWindowHost N;
        public CommunityQueryModel Asked => N.Window.Model;

        public Run()
        {
            Book.Apply(new BuddyMessage(1)
            {
                Entries = [new BuddyInfo { Id = 2, CharacterId = 102, Name = "Bo", Memo = "old" }, new BuddyInfo { Id = 3, CharacterId = 103, Name = "Cy", Blocked = true, Memo = "spam" }],
            });
            C = new CommunityQueryController(Book) { Common = id => $"#{id:x}", Checker = new(_ => null), SelfName = () => "Me", Send = Sent.Add, ShowBox = Boxes.Add, NextBox = () => { }, BoxWaits = Up.Contains };
            C.ShowBox = b => { Boxes.Add(b); Up.Add(b); };
            C.SystemNotice += Notices.Add;
            N = new CommunityQueryWindowHost(C, true);
            (N.Player.StageW, N.Player.StageH) = (1280, 720);
            N.Player.Translate = k => k.TrimStart('$');
        }

        /// <summary>The newest box is answered: 0 is its yes.</summary>
        public void Press(int button)
        {
            var box = Boxes[^1];
            Up.Remove(box);
            C.OnMessageBox(null, button, box.Extra);
        }

        public readonly UiModel Model = new(null);

        public Run Open(int mode, string name = "", string id = "")
        {
            C.OnQuery(0, mode, name, id);
            var h = new UiHost(N.Player, C, Model);
            Assert.That(h.Load(), Is.True);
            for (int i = 0; i < 60 && N.Running; i++) N.Advance(0.05);
            Assert.That(N.Player.RT.Errors, Is.Empty);
            return this;
        }

        /// <summary>The window's closing motion runs to its end.</summary>
        public bool Gone()
        {
            for (int i = 0; i < 60 && !C.IsClosed; i++) { N.Advance(0.05); N.Player.Tick(); }
            return C.IsClosed;
        }

        public void Answer(byte protocol, int result, string name = "") => C.OnPacket(new BuddyMessage(protocol) { Result = result, Name = name });
    }

    [Test]
    public void ARequestGoesOutOnceUntilItIsAnswered([Values] bool enter)
    {
        var r = new Run().Open(1);
        (r.Asked.Name, r.Asked.Memo) = ("Eve", " hi ");
        void Ok() { if (enter) r.C.OnKey(true, false); else r.Asked.Ok(); }
        Ok(); Ok(); Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Invite("Eve", "hi") }));
        Assert.That(r.Asked.Waiting, Is.True);
        r.Answer(2, 0);
        Assert.That((r.Gone(), r.Notices.Count), Is.EqualTo((true, 0)), "an accepted request closes the window");
        r.Answer(2, 0);
        Assert.That((r.Sent.Count, r.Notices.Count), Is.EqualTo((1, 0)), "the same answer again does nothing");
    }

    [Test]
    public void ARefusedRequestSaysWhyOnceAndCanBeSentAgain()
    {
        var r = new Run().Open(1);
        (r.Asked.Name, r.Asked.Memo) = ("Eve", "hi");
        r.Asked.Ok();
        r.Answer(2, 1);
        Assert.That(r.Notices, Is.EqualTo(new[] { "#614" }));
        Assert.That((r.C.IsClosed, r.Asked.Waiting, r.Asked.Name, r.Asked.Memo), Is.EqualTo((false, false, "Eve", "hi")), "what was typed stays");
        r.Asked.Name = "Fay";
        r.Asked.Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Invite("Eve", "hi"), BuddyRequest.Invite("Fay", "hi") }));
    }

    [Test]
    public void ARequestNobodyAnswersFreesTheButtonAgain()
    {
        var r = new Run().Open(1);
        r.Asked.Name = "Eve";
        r.Asked.Ok();
        r.Asked.Advance(CommunityQueryModel.AnswerSeconds - 0.1);
        r.Asked.Ok();
        Assert.That((r.Asked.Waiting, r.Sent.Count), Is.EqualTo((true, 1)));
        r.Asked.Advance(0.2);
        r.Asked.Ok();
        Assert.That(r.Sent, Has.Count.EqualTo(2));
    }

    [Test]
    public void AnAnswerAfterTheWindowWasClosedStillSaysWhatWentWrong()
    {
        var r = new Run().Open(1);
        r.Asked.Name = "Eve";
        r.Asked.Ok();
        r.Asked.Cancel();
        Assert.That(r.Gone(), Is.True);
        r.Answer(2, 1);
        Assert.That((r.Gone(), r.Sent.Count), Is.EqualTo((true, 1)));
        Assert.That(r.Notices, Is.EqualTo(new[] { "#614" }));
    }

    [Test]
    public void ARefusedNameSendsNothingAndLeavesTheButtonFree()
    {
        var r = new Run().Open(1);
        foreach (string name in new[] { "", "me", "Bo" })
        {
            r.Asked.Name = name;
            r.Asked.Ok();
            Assert.That((r.Asked.Waiting, r.C.IsClosed), Is.EqualTo((false, false)), name);
        }
        Assert.That((r.Sent.Count, r.Notices.Count), Is.EqualTo((0, 3)));
    }

    /// <summary>The box after OK: 0 is its yes.</summary>
    [Test]
    public void ABlockGoesOutOnlyWithYes([Values(0, 1)] int answer)
    {
        var r = new Run().Open(2, "Eve");
        Assert.That(r.Asked.NameTyped, Is.False);
        r.Asked.Memo = "rude";
        r.Asked.Ok();
        Assert.That((r.Boxes.Single().Extra, r.Sent.Count), Is.EqualTo(("banBuddy", 0)));
        r.C.OnMessageBox(null, answer, "banBuddy");
        Assert.That(r.Sent, Is.EqualTo(answer == 0 ? new IOutPacket[] { BuddyRequest.Block(0, "Eve", "rude") } : []));
        Assert.That((r.Asked.Waiting, r.C.IsClosed), Is.EqualTo((answer == 0, false)));
        r.Asked.Cancel();
        Assert.That((r.Gone(), r.Sent.Count), Is.EqualTo((true, answer == 0 ? 1 : 0)));
    }

    [Test]
    public void ANoteIsSentOnceAndCancelSendsNothing()
    {
        var r = new Run().Open(4, "Cy", "3");
        Assert.That((r.Asked.Name, r.Asked.Memo, r.Asked.Question), Is.EqualTo(("Cy", "spam", CommunityQuestion.EditNote)));
        r.Asked.Memo = "seller";
        r.Asked.Ok(); r.Asked.Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.EditMemo(3, "Cy", "seller") }));
        r = new Run().Open(4, "Cy", "3");
        r.Asked.Memo = "seller";
        r.Asked.Cancel();
        Assert.That((r.Gone(), r.Sent.Count), Is.EqualTo((true, 0)));
    }

    [Test]
    public void NothingIsSentWhileTheWindowFadesOut([Values] bool enter)
    {
        var r = new Run().Open(1);
        r.Asked.Name = "Eve";
        r.Asked.Cancel();
        if (enter) r.C.OnKey(true, false); else r.Asked.Ok();
        Assert.That((r.Gone(), r.Sent.Count, r.Notices.Count), Is.EqualTo((true, 0, 0)));
        r.Open(1);
        (r.Asked.Name, r.Asked.Memo) = ("Eve", "hi");
        r.Asked.Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Invite("Eve", "hi") }), "opened again it sends");
    }

    [Test]
    public void ARefusedBlockStillKnowsItsPlayer()
    {
        // the client forgets the player with the refusal, and the next OK goes out for nobody
        var r = new Run().Open(4, "Cy", "3");
        r.Asked.Memo = "seller";
        r.Asked.Ok();
        r.Answer(10, 1);
        Assert.That((r.C.Mode, r.Asked.Waiting, r.C.IsClosed), Is.EqualTo((4, false, false)));
        r.Asked.Memo = "spammer";
        r.Asked.Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.EditMemo(3, "Cy", "seller"), BuddyRequest.EditMemo(3, "Cy", "spammer") }));
    }

    [Test]
    public void AYesMeansThePlayerTheBoxNamed()
    {
        var r = new Run();
        r.C.OnQuery(1, 6, "Bo", "2");
        r.Open(4, "Cy", "3");                       // another question while the box is up
        r.Press(0);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Remove(2) }));
        Assert.That((r.Asked.Name, r.C.Mode), Is.EqualTo(("Cy", 4)), "the open question stays about its own player");

        r = new Run().Open(2, "Eve", "9");
        r.Asked.Memo = "rude";
        r.Asked.Ok();
        r.C.Close();                                // the window goes while the box is up
        r.Press(0);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Block(9, "Eve", "rude") }));
    }

    [Test]
    public void AskedTwiceThereIsOneBoxAndOneAnswer([Values(6, 7)] int mode)
    {
        var r = new Run();
        r.C.OnQuery(1, mode, "Bo", "2");
        r.C.OnQuery(1, mode, "Bo", "2");
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Press(0);
        r.C.OnMessageBox(null, 0, r.Boxes[0].Extra);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        r.C.OnQuery(1, mode, "Bo", "2");
        Assert.That(r.Boxes, Has.Count.EqualTo(2), "after its answer it can be asked again");
    }

    [Test]
    public void AnAnswerToAnotherRequestLeavesTheOpenQuestion()
    {
        var r = new Run().Open(1);
        (r.Asked.Name, r.Asked.Memo) = ("Eve", "hi");
        r.Answer(10, 0);                            // a note changed in the list before
        r.C.OnHomeBlockResult(5);
        Assert.That((r.C.CloseAsked, r.Asked.Name), Is.EqualTo((false, "Eve")));
        r.Asked.Ok();
        r.Answer(12, 0);
        Assert.That((r.C.CloseAsked, r.Asked.Waiting), Is.EqualTo((false, true)));
        r.Answer(12, 1);
        Assert.That((r.Asked.Waiting, r.Notices.Count), Is.EqualTo((true, 1)), "its refusal is told and does not free this question's button");
        r.Answer(2, 0);
        Assert.That(r.Gone(), Is.True);
    }

    [Test]
    public void ASecondQuestionLeavesTheOpenOneItsPlayer()
    {
        var r = new Run().Open(4, "Cy", "3");
        r.C.OnQuery(0, 4, "Bo", "2");
        r.Asked.Memo = "seller";
        r.Asked.Ok();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.EditMemo(3, "Cy", "seller") }));
    }

    /// <summary>The letters of the name go into the box, not to the game's hotkeys.</summary>
    [Test]
    public void TheBoxToTypeInHasTheKeysAtOnce()
    {
        var r = new Run().Open(1);
        Assert.That(r.N.Player.Focus, Is.SameAs(r.Asked.NameField));
        Assert.That((r.C.HoldsLetters, r.Asked.NameHinted), Is.EqualTo((true, true)), "the empty box still tells what belongs into it");
        r.N.Window.TakeDirty();
        r.Asked.NameField.Compose("k", 1);
        Assert.That((r.Asked.NameHinted, r.N.Window.TakeDirty()), Is.EqualTo((false, true)), "not under the letters of an input method");
        r.Asked.NameField.EndCompose();
        Assert.That((r.Asked.NameHinted, r.N.Window.TakeDirty()), Is.EqualTo((true, true)));
        r.Asked.Name = "k";
        Assert.That(r.Asked.NameHinted, Is.False);
        r.Asked.Cancel();
        Assert.That((r.Gone(), r.C.HoldsLetters), Is.EqualTo((true, false)));
        r = new Run().Open(4, "Cy", "3");
        var note = r.Asked.MemoField;
        Assert.That(r.N.Player.Focus, Is.SameAs(note));
        Assert.That((note.selectionBeginIndex, note.selectionEndIndex), Is.EqualTo((4, 4)), "the first letter does not type over the note");
    }

    /// <summary>Another kind of window in the place of the open one (the original windows option, a turned phone).</summary>
    [Test]
    public void TheWordsTypedSoFarPassToAnotherWindow()
    {
        var r = new Run().Open(1);
        (r.Asked.Name, r.Asked.Memo) = ("Eve", "come with us");
        r.N.Player.SetFocus(r.Asked.MemoField, null);
        r.Asked.MemoField.setSelection(5, 9);
        r.Asked.Ok();
        r.Asked.Advance(1);
        var was = r.C.Typed;
        r.N.Release();
        var other = new CommunityQueryWindowHost(r.C, true);
        (other.Player.StageW, other.Player.StageH) = (1280, 720);
        other.Player.Translate = k => k;
        Assert.That(new UiHost(other.Player, r.C, r.Model).Load(), Is.True);
        r.C.TypeAgain(was);
        var now = other.Window.Model;
        Assert.That((now.Name, now.Memo), Is.EqualTo(("Eve", "come with us")));
        Assert.That(other.Player.Focus, Is.SameAs(now.MemoField));
        Assert.That((now.MemoField.selectionBeginIndex, now.MemoField.selectionEndIndex), Is.EqualTo((5, 9)));
        now.Ok();
        Assert.That((r.Sent.Count, now.Waiting), Is.EqualTo((1, true)), "the request on its way stays the only one");
        now.Advance(CommunityQueryModel.AnswerSeconds - 0.9);
        Assert.That(now.Waiting, Is.False);
        r.Answer(2, 0);
        Assert.That(r.C.CloseAsked, Is.True, "and its answer closes the new window");
    }
}
