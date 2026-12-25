using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The mailbox and the window a letter is written in, used with the pad alone.</summary>
public partial class MailWindowTests
{
    static (Box, MailWindowHost, PadFocus) PadOn(params MailInfo[] letters)
    {
        var b = new Box(false, letters);
        var n = (MailWindowHost)b.Native;
        return (b, n, PadWalk.On(n));
    }

    static void Settle(MailWindow w) => w.TakeDirty();

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfTheMailbox()
    {
        if (phone) return;
        var letters = Enumerable.Range(1, 12).Select(i => M(101, i, i, read: 1)).ToArray();
        With(letters[11], 0, 1, 3).Meso = new MailRange { Begin = 50 };
        var (b, n, f) = PadOn(letters);
        b.Pick(12);
        // a link in the text's second line, and a text longer than its page
        n.Window.TextHeight = _ => 900;
        n.Window.LinkAt = (x, y) => x is >= 60 and < 120 && y is >= 25 and < 45 ? "event:x" : null;
        n.Window.MarkAll();
        Settle(n.Window);
        PadWalk.Rest(f);
        var all = PadWalk.Places(n);
        Assert.That(all.Select(p => (MailSpot)p.Kind).Distinct(), Is.EquivalentTo(new[]
        {
            MailSpot.Close, MailSpot.Tab, MailSpot.MarkAll, MailSpot.Row, MailSpot.PageBack, MailSpot.PageOn, MailSpot.ReadMarked, MailSpot.TakeMarked,
            MailSpot.DeleteMarked, MailSpot.Write, MailSpot.Slot, MailSpot.Link, MailSpot.Act, MailSpot.Remove,
        }));
        foreach (var p in all)
        {
            var hit = n.Window.HitTest(p.MiddleX, p.MiddleY);
            Assert.That((hit.Part, hit.Index), Is.EqualTo(((MailSpot)p.Kind, p.Index)), p.ToString());
        }
        PadWalk.ReachesAll(f);
        Settle(n.Window);
        PadWalk.CostsNothing(f);
        // past the link the text itself is the place, down to its end; then what comes with the letter
        Assert.That(f.StandOn((int)MailSpot.Link, 0), Is.True);
        for (int i = 0; i < 80 && (MailSpot)f.At.Kind is MailSpot.Link or MailSpot.Paper; i++) f.Move(0, 1);
        Assert.That((n.Window.Text.First, (MailSpot)f.At.Kind), Is.EqualTo((n.Window.Text.Last, MailSpot.Slot)));
    }

    /// <summary>A new letter comes in over the focused one: the focus goes along, and what is chosen is the letter the player saw.</summary>
    [Test, GameData]
    public void TheFocusStaysWithItsLetter()
    {
        if (phone) return;
        var (b, n, f) = PadOn(M(101, 1, 5, read: 1), M(101, 2, 6, read: 1));
        f.StandOn((int)MailSpot.Row, 0);
        b.Answer(new MailMessage.Listed(new[] { M(101, 3, 9, read: 1) }));
        b.Answer(new MailMessage.EndList());
        Assert.That(b.W.IndexOf(2), Is.EqualTo(1));
        f.Act(PadAct.Confirm);
        Assert.That((b.W.OpenId, f.At.Index), Is.EqualTo((2L, 1)));
        // its list marks it, without opening another
        f.Act(PadAct.Menu);
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(b.W.Rows.Where(r => r.Checked).Select(r => r.Id), Is.EqualTo(new long[] { 2 }));
    }

    /// <summary>The original deletes an offer whose time is over at once; the pad's confirm asks first and begins on no.</summary>
    [Test, GameData]
    public void AnOfferThatIsOverIsDeletedAfterAQuestion()
    {
        if (phone) return;
        var offer = M(200, 9, 1, read: 1);
        (offer.AdName, offer.AdEnd) = ("offer", 500);
        var (b, _, f) = PadOn(offer);
        b.Pick(9);
        PadWalk.Rest(f);
        Assert.That(b.W.RemoveEnabled, Is.True);
        void Remove() { Assert.That(f.StandOn((int)MailSpot.Remove, 0), Is.True); PadWalk.Rest(f); f.Act(PadAct.Confirm); }
        Remove();
        Assert.That((f.Menu.Open, b.Take().Length), Is.EqualTo((true, 0)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, b.Take().Length), Is.EqualTo((false, 0)), "it begins on no");
        Remove();
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        Assert.That(b.Take(), Is.EqualTo(new[] { "delete 9" }));
    }

    /// <summary>To the right of a letter lies the open one, and down in it its buttons come before those of the whole mailbox.</summary>
    [Test, GameData]
    public void TheWayIntoTheLetterEndsOnItsButtons([Values] bool items)
    {
        if (phone) return;
        var letters = Enumerable.Range(1, 4).Select(i => M(101, i, i, read: 1)).ToArray();
        if (items) With(letters[3], 0, 1);
        var (b, n, f) = PadOn(letters);
        b.Pick(4);
        Settle(n.Window);
        PadWalk.Rest(f);
        for (int row = 0; row < 4; row++)
        {
            Assert.That(f.StandOn((int)MailSpot.Row, row), Is.True);
            f.Move(1, 0);
            Assert.That(f.At.X, Is.GreaterThan(MailWindow.PageX), $"row {row}: {(MailSpot)f.At.Kind}");
            for (int i = 0; i < 4 && (MailSpot)f.At.Kind is MailSpot.Slot or MailSpot.Paper; i++) f.Move(0, 1);
            Assert.That((MailSpot)f.At.Kind, Is.AnyOf(MailSpot.Act, MailSpot.Remove), $"row {row}");
        }
    }

    /// <summary>What a letter's button does changes under the focus: the press that was meant for the one before does nothing.</summary>
    [Test, GameData]
    public void AButtonThatBecameAnotherOneTakesNoPressAtOnce()
    {
        if (phone) return;
        var (b, n, f) = PadOn(M(1, 1, 5, read: 1, meso: 50));
        n.Window.PickTab(MailWindowState.PlayerTab);
        b.Pick(1);
        bool wrote = false;
        b.C.ReplyRequested += _ => wrote = true;
        Assert.That(f.StandOn((int)MailSpot.Act, 0), Is.True);
        PadWalk.Rest(f);
        Assert.That(b.W.Act, Is.EqualTo(MailAct.Take));
        b.Answer(new MailMessage.CollectedAll(1, 1001));
        Assert.That(b.W.Act, Is.EqualTo(MailAct.Reply));
        f.Act(PadAct.Confirm);
        Assert.That(wrote, Is.False);
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That(wrote, Is.True);
    }

    [Test, GameData]
    public void ThePadWritesALetter()
    {
        if (phone) return;
        var p = new Page(false);
        var w = (MailSendWindow)p.W;
        var f = PadWalk.On(p.Native);
        Assert.That((MailSendSpot)f.At.Kind, Is.EqualTo(MailSendSpot.Receiver));
        PadWalk.ReachesAll(f);
        PadWalk.CostsNothing(f);
        // the names lie over the other texts and are places while they show
        f.StandOn((int)MailSendSpot.Receiver, 0);
        f.Act(PadAct.Confirm);
        Assert.That(p.W.ReceiverFocused, Is.True);
        p.W.Receiver = "An";
        Assert.That(p.W.Names, Is.EqualTo(new[] { "Ann", "Anna" }));
        foreach (var part in PadWalk.Places(p.Native)) Assert.That(w.HitTest(part.MiddleX, part.MiddleY), Is.EqualTo(new MailSendHit((MailSendSpot)part.Kind, part.Index)));
        f.Move(0, 1);
        f.Move(0, 1);
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That((p.W.Receiver, p.W.NamesOpen), Is.EqualTo(("Anna", false)));
        (p.W.Title, p.W.Content) = ("Hi", "Body");
        f.StandOn((int)MailSendSpot.Send, 0);
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        Assert.That(p.Sent, Is.EqualTo(new[] { new MailSendRequest("Anna", "Hi", "Body") }));
    }
}
