using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The friends window for the mouse over its controller: the note typed in a row, and what is under the mouse.</summary>
[NonParallelizable]
public partial class CommunityWindowTests
{
    sealed class Run
    {
        public readonly BuddyBook Book = new() { Common = id => $"#{id:x}" };
        public readonly List<IOutPacket> Sent = [];
        public readonly CommunityController C;
        public readonly CommunityWindowHost N;
        public bool Streamer;
        public CommunityWindow W => N.Window;

        public Run(int tab)
        {
            Book.Apply(new BuddyMessage(1)
            {
                Entries = [new BuddyInfo { Id = 3, CharacterId = 103, Name = "Bo", Blocked = true, Memo = "spam" }, new BuddyInfo { Id = 4, CharacterId = 104, Name = "Cy", Blocked = true, Memo = "" }],
            });
            C = new CommunityController(Book) { Common = id => $"#{id:x}", Send = Sent.Add, ShowBox = _ => { } };
            N = new CommunityWindowHost(C, true);
            (N.Player.StageW, N.Player.StageH) = (1280, 960);
            N.Player.Translate = k => k.TrimStart('$');
            Assert.That(new UiHost(N.Player, C, new UiModel(null) { StreamerMode = () => Streamer }).Load(), Is.True);
            W.Model.SelectTab(tab);
            Assert.That(W.Model.RowCount, Is.EqualTo(2));
        }
    }

    [Test]
    public void AHiddenNoteIsNotLostWhenTheModeEndsWhileItIsTyped()
    {
        var r = new Run(CommunityModel.Blocked) { Streamer = true };
        r.C.OnStreamerModeChanged();
        r.W.Model.EditMemo("3", false);
        Assert.That((r.W.Model.Editing, r.W.Model.Field.Text), Is.EqualTo(("3", "")));
        r.Streamer = false;
        r.C.OnStreamerModeChanged();
        Assert.That(r.W.Model.Editing, Is.Null);
        r.W.Model.FinishMemo();
        Assert.That(r.Sent, Is.Empty, "an empty box over a hidden note is no change");
        Assert.That(r.W.Model.Rows[0].Memo, Is.EqualTo("spam"));
    }

    [Test]
    public void ANoteEndsWithItsWindowAndEnterIsFreeAgain()
    {
        var r = new Run(CommunityModel.Blocked);
        r.W.Model.EditMemo("3", false);
        r.W.Model.Field.SetText("seller");
        r.C.EndNote();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { BuddyRequest.EditMemo(3, "Bo", "seller") }));
        Assert.That((r.W.Model.Editing, r.C.OnKey(true)), Is.EqualTo(((string)null, false)));
    }

    [Test]
    public void ARowThatGoesTakesItsTooltipAlong()
    {
        var r = new Run(CommunityModel.Blocked);
        var hovers = new List<CommunityPart>();
        r.W.Hovered += (_, to) => hovers.Add(to.Part);
        var (x, y) = r.W.RowAt(1);
        r.W.MouseMove(x + 60, y + 20);
        Assert.That(hovers, Has.Count.EqualTo(1));
        r.W.Model.RemoveRow("4");
        Assert.That(hovers[^1], Is.EqualTo(CommunityPart.None));
        Assert.That(hovers, Has.Count.EqualTo(2));
    }

    [Test]
    public void TheTypedNoteMovesWithItsRow()
    {
        var r = new Run(CommunityModel.Blocked);
        r.W.Model.EditMemo("4", false);
        double before = r.W.Model.Field.Field.y;
        r.W.Model.UpdateRow(r.W.Model.Rows[0] with { Name = "Dy" });     // the one above now stands below
        Assert.That(r.W.Model.Rows[0].Id, Is.EqualTo("4"));
        Assert.That(r.W.Model.Field.Field.y, Is.EqualTo(before - CommunityWindow.RowStep));
    }
}
