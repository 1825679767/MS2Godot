using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The friends window used with the pad alone.</summary>
public partial class CommunityWindowTests
{
    static (Run, PadFocus) PadOn(int tab, params BuddyInfo[] all)
    {
        var r = new Run(CommunityModel.Blocked);
        r.Book.Clear();
        r.Book.Apply(new BuddyMessage(1) { Entries = all });
        r.W.Model.SelectTab(tab);
        Assert.That(r.W.Model.RowCount, Is.EqualTo(all.Length));
        return (r, PadWalk.On(r.N));
    }

    static BuddyInfo Friend(int id) => new() { Id = id, CharacterId = 100 + id, Name = "F" + id, Online = true };
    static BuddyInfo Asking(int id) => new() { Id = id, CharacterId = 100 + id, Name = "R" + id, Received = true };

    [Test]
    public void ThePadReachesEveryPlaceOfTheFriendsWindow()
    {
        var (r, f) = PadOn(CommunityModel.Friends, Enumerable.Range(1, 14).Select(Friend).ToArray());
        var all = PadWalk.Places(r.N);
        Assert.That(all.Select(p => (CommunityPart)p.Kind).Distinct(), Is.EquivalentTo(new[] { CommunityPart.Close, CommunityPart.Tab, CommunityPart.Add, CommunityPart.Row }));
        foreach (var p in all)
        {
            var hit = r.W.HitTest(p.MiddleX, p.MiddleY);
            Assert.That((hit.Part, hit.Index), Is.EqualTo(((CommunityPart)p.Kind, p.Index)), p.ToString());
        }
        PadWalk.ReachesAll(f);
        PadWalk.CostsNothing(f);
        // a list longer than its page is gone through to its end
        Assert.That(f.StandOn((int)CommunityPart.Row, r.W.Scroll.First), Is.True);
        while ((CommunityPart)f.At.Kind == CommunityPart.Row && f.At.Index < 13) f.Move(0, 1);
        Assert.That((f.At.Index, r.W.Scroll.First), Is.EqualTo((13, 14 - CommunityWindow.ShownRows)));
    }

    [Test]
    public void AnEmptyListLeavesTheTabs()
    {
        var (r, f) = PadOn(CommunityModel.Requests);
        Assert.That(((CommunityPart)f.At.Kind, f.At.Index), Is.EqualTo((CommunityPart.Tab, CommunityModel.Requests)));
        PadWalk.ReachesAll(f);
        f.Act(PadAct.TabBefore);
        Assert.That(r.W.Model.Tab, Is.EqualTo(CommunityModel.Friends));
    }

    /// <summary>A request is turned down after a question that begins on no, and once; taking it on is one line.</summary>
    [Test]
    public void ARequestIsTurnedDownAfterAQuestion()
    {
        var (r, f) = PadOn(CommunityModel.Requests, Asking(7), Asking(8));
        long asked = long.Parse(r.W.Model.Rows[f.At.Index].Id);
        void Decline() { PadWalk.Rest(f); f.Act(PadAct.Confirm); f.Move(0, 1); f.Act(PadAct.Confirm); }
        Decline();
        Assert.That((f.Menu.Open, f.Menu.At, r.Sent.Count), Is.EqualTo((true, 0, 0)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 0)), "it begins on no");
        Decline();
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.Decline(asked) }));
        // until the server says something the row takes no answer
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 1)));
    }

    /// <summary>The own request is taken back after a question; one that was answered meanwhile is not.</summary>
    [TestCase(false, 1), TestCase(true, 0)]
    public void TheOwnRequestIsTakenBackAfterAQuestion(bool answered, int sent)
    {
        var waiting = new BuddyInfo { Id = 7, CharacterId = 107, Name = "W", Waiting = true };
        var (r, f) = PadOn(CommunityModel.Friends, waiting);
        f.Act(PadAct.Confirm);
        Assert.That(f.Menu.Lines, Has.Count.EqualTo(1), "without the player's menu it is the only line");
        f.Act(PadAct.Confirm);
        f.Move(0, 1);
        if (answered) r.W.Model.UpdateRow(r.W.Model.Rows[0] with { Waiting = false });
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Is.EqualTo(Enumerable.Repeat(BuddyRequest.Cancel(7), sent)));
    }

    /// <summary>A note that is typed: confirm keeps it, cancel drops it, and going on to another row keeps it as a press elsewhere does.</summary>
    [TestCase(PadAct.Confirm, 1), TestCase(PadAct.Cancel, 0), TestCase(PadAct.None, 1)]
    public void ATypedNoteEndsWithThePad(PadAct act, int sent)
    {
        var r = new Run(CommunityModel.Blocked);
        var f = PadWalk.On(r.N);
        r.W.Model.EditMemo("3", false);
        r.W.Model.Field.SetText("seller");
        f.StandOn((int)CommunityPart.Row, 0);
        PadWalk.Rest(f);
        Assert.That(r.W.Model.Editing, Is.EqualTo("3"));
        if (act == PadAct.None) f.Move(0, 1); else f.Act(act);
        Assert.That(r.W.Model.Editing, Is.Null);
        Assert.That(r.Sent, Is.EqualTo(Enumerable.Repeat(BuddyRequest.EditMemo(3, "Bo", "seller"), sent)));
    }
}

public partial class CommunityQuestionTests
{
    /// <summary>The small window begins on the name that is missing, else on its refusal.</summary>
    [TestCase(1, "", CommunityQueryPart.Name), TestCase(2, "Dy", CommunityQueryPart.Cancel)]
    public void ThePadAnswersTheQuestion(int mode, string name, CommunityQueryPart first)
    {
        var r = new Run().Open(mode, name);
        var f = PadWalk.On(r.N);
        Assert.That((CommunityQueryPart)f.At.Kind, Is.EqualTo(first));
        foreach (var p in PadWalk.Places(r.N)) Assert.That(r.N.Window.HitTest(p.MiddleX, p.MiddleY), Is.EqualTo((CommunityQueryPart)p.Kind));
        PadWalk.ReachesAll(f);
        PadWalk.CostsNothing(f);
        if (name.Length == 0) r.Asked.Name = "Dy";
        f.StandOn((int)CommunityQueryPart.Ok, 0);
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        // a block is asked by the original's box
        if (mode == 2)
        {
            Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)));
            r.Press(0);
        }
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }
}
