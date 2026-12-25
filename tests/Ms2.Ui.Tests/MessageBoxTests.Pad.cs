using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The drawn message boxes answered with the pad alone.</summary>
public partial class MessageBoxTests
{
    static PadFocus PadOn(Shown s)
    {
        var f = new PadFocus();
        s.Run(0.6);
        f.Enter(s.Shell);
        Wait(f);
        return f;
    }
    static void Wait(PadFocus f) { for (int i = 0; i < 30; i++) f.Tick(0, 0, 0, 0.016); }

    [Test, GameData]
    public void AQuestionTakesOneAnswer()
    {
        var s = Drawn();
        var l = Ask();
        var f = PadOn(s);
        Assert.That(((IPadWindow)s.Shell).TakesAll, Is.True);
        f.Move(-1, 0);
        Assert.That(((BoxSpot)f.At.Kind, f.At.Index), Is.EqualTo((BoxSpot.Button, 0)));
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag") }));
    }

    /// <summary>The pad begins on the button that changes nothing, also where the Enter key says yes (a rare item's sale, bag slots).</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void AQuestionBeginsOnNo(bool enter)
    {
        var s = Drawn();
        var l = Ask(more: b => b.EnterAllowed = enter);
        var f = PadOn(s);
        int no = s.Window.Box.EscapeResult;
        Assert.That(((BoxSpot)f.At.Kind, f.At.Index), Is.EqualTo((BoxSpot.Button, no)));
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers.Select(a => a.Item1), Is.EqualTo(new[] { no }));
        Assert.That(no, Is.Not.Zero);
    }

    /// <summary>The options' reset is a list of buttons: all pages, this page, cancel. Escape answers it with none of them.</summary>
    [Test, GameData]
    public void AListOfAnswersBeginsOnItsLastOne()
    {
        var s = Drawn();
        var l = Ask(0x18, more: b => b.SetButtonLabels("All", "This page", "Cancel"));
        var f = PadOn(s);
        Assert.That(((BoxSpot)f.At.Kind, f.At.Index), Is.EqualTo((BoxSpot.Button, 2)));
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers.Select(a => a.Item1), Is.EqualTo(new[] { 2 }));
    }

    /// <summary>Only the button the mark is on answers.</summary>
    [Test, GameData]
    public void TheOtherButtonsAnswerNoQuestion()
    {
        var s = Drawn();
        var l = Ask(more: b => b.EnterAllowed = true);
        var f = PadOn(s);
        foreach (var act in Enum.GetValues<PadAct>()) if (act is not (PadAct.None or PadAct.Confirm or PadAct.Cancel)) Assert.That(f.Act(act), Is.False, act.ToString());
        Assert.That(l.Answers, Is.Empty);
    }

    /// <summary>Closing the bank asks each time and loses nothing.</summary>
    [Test, GameData]
    public void AFreeQuestionBeginsOnYes()
    {
        var s = Drawn();
        Ask(more: b => b.YesIsFree = true);
        var f = PadOn(s);
        Assert.That(((BoxSpot)f.At.Kind, f.At.Index), Is.EqualTo((BoxSpot.Button, 0)));
    }

    [Test, GameData]
    public void TheNextQuestionBeginsAnewAndTakesNoAnswerAtOnce()
    {
        var s = Drawn();
        long now = 1000;
        s.Boxes.NowMs = () => now;
        s.Boxes.PlayerInputNow = () => true;
        var under = Ask(msg: "under");
        var top = Ask(msg: "top", more: b => b.Extra = "invite");
        now += 5000;
        var f = PadOn(s);
        f.Move(-1, 0);
        f.Act(PadAct.Confirm);
        Assert.That(top.Answers.Select(a => a.Item1), Is.EqualTo(new[] { 0 }));
        s.Run(0.6);
        for (int i = 0; i < 5; i++) { f.Tick(0, 0, 0, 0.016); f.Act(PadAct.Confirm); }
        Wait(f);
        f.Act(PadAct.Confirm);
        Assert.That(under.Answers, Is.Empty, "the same press, or one a moment later, is not for this question");
        Assert.That(f.At.Index, Is.EqualTo(1), "on its own first answer again");
        now += MessageBoxController.DefaultInputGraceMs;
        f.Act(PadAct.Confirm);
        Assert.That(under.Answers, Is.EqualTo(new[] { (1, "tag") }));
    }

    /// <summary>Left and right give the quantity; the line itself buys and sells nothing, also where Enter would.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void LeftAndRightGiveAQuantity(bool enter)
    {
        var s = Drawn();
        var l = Ask(0x12, more: b => { b.SetItem(Potion()); b.EnterAllowed = enter; });
        var f = PadOn(s);
        Assert.That((BoxSpot)f.At.Kind, Is.EqualTo(BoxSpot.Input));
        var box = s.Window.Box;
        box.Step(0);
        f.Move(1, 0);
        Assert.That(box.Amount, Is.EqualTo(Math.Min(2, box.Most)));
        f.Move(-1, 0); f.Move(-1, 0);
        Assert.That(box.Amount, Is.EqualTo(1), "not below one");
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers, Is.Empty);
        f.Move(0, 1); f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers, Has.Count.EqualTo(1));
    }

    /// <summary>How many to drop is a line of text for the keyboard; left and right change it too, up to all there are.</summary>
    [Test, GameData]
    public void LeftAndRightGiveATypedNumber()
    {
        var s = Drawn();
        var l = Ask(5, more: b => b.SetInput(1, "3", 4, 0, 0));
        var f = PadOn(s);
        Assert.That((BoxSpot)f.At.Kind, Is.EqualTo(BoxSpot.Input));
        string Now(int by) { f.Move(by, 0); return s.Window.Box.Entries[0].Text; }
        Assert.That(new[] { Now(1), Now(-1), Now(-1), Now(-1) }, Is.EqualTo(new[] { "3", "2", "1", "1" }));
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,1") }));
    }

    [TestCase(0, 1, 1000), TestCase(1000, 1, 2000), TestCase(9000, 1, 10000), TestCase(10000, 1, 20000), TestCase(25500, 1, 30000), TestCase(996838, 1, 1000000)]
    [TestCase(0, -1, 0), TestCase(500, -1, 0), TestCase(1000, -1, 0), TestCase(10000, -1, 9000), TestCase(25500, -1, 20000), TestCase(1000000, -1, 900000)]
    public void MoneyGoesByItsFirstDigit(long from, int by, long to) => Assert.That(MessageBoxContent.NextMoney(from, by), Is.EqualTo(to));
}
