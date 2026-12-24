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
}
