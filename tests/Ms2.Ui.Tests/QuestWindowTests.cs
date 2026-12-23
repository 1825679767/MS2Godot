using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quest journal without a movie (<see cref="QuestWindow"/>): where its parts are, what the mouse does to them, and
/// what is drawn again. That it does so as the movie is <see cref="QuestWindowMovieTests"/>.</summary>
[TestFixture]
public class QuestWindowTests
{
    static QuestLogNode Quest(uint id, bool progress = true, int regist = 0, int force = 0) =>
        new() { Renderer = QuestWindowState.QuestRow, Id = id, Label = "quest " + id, Progress = progress, Regist = regist, ForceRegist = force, Icon = "satisfied" };

    static QuestLogNode Chapter(int id, bool open, params QuestLogNode[] quests) =>
        new() { Renderer = QuestWindowState.ChapterRow, Chapter = id, Label = "chapter " + id, Level = "", Type = open ? QuestLogTree.TypeOpen : QuestLogTree.TypeClosed, Nodes = quests.ToList() };

    static QuestLogNode Root(params QuestLogNode[] nodes) => new() { Type = QuestLogTree.TypeOpen, Nodes = nodes.ToList() };

    static QuestInfoObject Object(params (string Name, object Value)[] members)
    {
        var o = new QuestInfoObject();
        foreach (var (name, value) in members) o.Set(name, value);
        return o;
    }

    static QuestInfoObject Detail(uint id, bool progress = true, int goals = 2, int items = 2, int buttons = 2) => Object(
        ("id", id), ("title", "t" + id), ("level", "1"), ("main", true), ("date", ""), ("story", "a story"), ("progress", progress),
        ("gotoButton", new List<object> { "giveup", "gotoNpc", "gotoDungeon" }.Take(buttons).ToList()),
        ("summary", Enumerable.Range(0, goals).Select(i => (object)Object(("condition", "goal " + i), ("binding", i == 1 ? "S.1" : ""))).ToList()),
        ("reward", Object(("exp", "100"), ("meso", 20L), ("items", Enumerable.Range(0, items).Select(i => (object)("R." + i)).ToList()))));

    sealed class Win
    {
        public readonly QuestWindow W = new();
        public readonly List<string> Sent = new();
        public bool Room = true;
        public int Wakes;

        public Win(int quests = 30)
        {
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.CanTrack = () => { Sent.Add("CanAdd"); return Room; };
            W.LinkAsked = a => Sent.Add("link " + a);
            W.CloseAsked = () => Sent.Add("close");
            W.GuideAsked = () => Sent.Add("guide");
            W.WindowDrag = () => Sent.Add("bar down");
            W.WindowDrop = () => Sent.Add("bar up");
            W.TextHeight = (story, _) => story ? 400 : 19;
            W.LinkAt = (text, x, y) => text == -1 && x < 50 && y < 20 ? "event:quest,5" : null;
            W.Changed = () => Wakes++;
            W.SetGuide(true);
            W.SetList(Root(Chapter(1, true, Enumerable.Range(1, quests).Select(i => Quest((uint)i)).ToArray()), Chapter(2, false, Quest(100))));
            Drawn();
        }

        public (QuestDirty Parts, uint Rows) Drawn() { Wakes = 0; return (W.TakeDirty(), W.TakeRows()); }
        public void Click(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public string Take() { string s = string.Join(" ", Sent); Sent.Clear(); return s; }
    }

    const double RowX = QuestWindow.ListX + 200, BoxX = QuestWindow.ListX + QuestWindow.CheckX + 10;
    static double RowY(int shown) => QuestWindow.ListY + shown * QuestWindow.RowHeight + 16;

    [Test]
    public void EveryPartIsFoundAtItsPlace()
    {
        var c = new Win();
        c.W.SetDetail(Detail(1));
        QuestHit At(double x, double y) => c.W.HitTest(x, y);
        Assert.Multiple(() =>
        {
            Assert.That(At(-1, 5), Is.EqualTo(QuestHit.None));
            Assert.That(At(300, 20).Part, Is.EqualTo(QuestSpot.DragBar));
            foreach (var b in new[] { QuestSpot.Close, QuestSpot.WebGuide, QuestSpot.Settings })
            {
                var (x, y, w, h) = QuestWindow.Box(b);
                Assert.That(At(x + w / 2, y + h / 2).Part, Is.EqualTo(b));
            }
            for (int i = 0; i < 3; i++) Assert.That(At(QuestWindow.TabX + i * QuestWindow.TabStep + 60, 80), Is.EqualTo(new QuestHit(QuestSpot.Tab, i)));
            Assert.That(At(QuestWindow.TabX + 3 * QuestWindow.TabStep + 60, 80).Part, Is.EqualTo(QuestSpot.Body), "no category for the faction quests without their feature");
            for (int i = 0; i < 3; i++) Assert.That(At(70, QuestWindow.SubY + i * QuestWindow.SubStep + 10), Is.EqualTo(new QuestHit(QuestSpot.SubTab, i)));
            Assert.That(At(549, 113).Part, Is.EqualTo(QuestSpot.Filter));
            Assert.That(At(RowX, RowY(3)), Is.EqualTo(new QuestHit(QuestSpot.Row, 3)));
            Assert.That(At(BoxX, RowY(3)), Is.EqualTo(new QuestHit(QuestSpot.Check, 3)));
            Assert.That(At(BoxX, RowY(0)), Is.EqualTo(new QuestHit(QuestSpot.Row, 0)), "a chapter has no box");
            Assert.That(At(549, 140).Part, Is.EqualTo(QuestSpot.ListUp));
            Assert.That(At(993, 210).Part, Is.EqualTo(QuestSpot.DetailUp));
            Assert.That(At(c.W.ActionX(1) + 50, 600), Is.EqualTo(new QuestHit(QuestSpot.Action, 1)));
            Assert.That(At(QuestWindow.ContentX + 5, QuestWindow.ContentY + 5), Is.EqualTo(new QuestHit(QuestSpot.Link, -1)));
            Assert.That(At(QuestWindow.ContentX + 100, QuestWindow.ContentY + 5).Part, Is.EqualTo(QuestSpot.Detail));
        });
        c.W.Wheel(800, 400, -100);
        var goal = new QuestHit(QuestSpot.Goal, 1);
        var reward = new QuestHit(QuestSpot.Reward, 1);
        foreach (var slot in new[] { goal, reward }) { var (x, y) = c.W.SlotPlace(slot); Assert.That(At(x + 30, y + 30), Is.EqualTo(slot)); }
        Assert.That((c.W.Binding(goal), c.W.Binding(reward)), Is.EqualTo(("S.1", "R.1")));
    }

    [Test]
    public void TheFactionQuestsHaveACategoryWithTheirFeature()
    {
        var c = new Win();
        c.W.Factions = true;
        Assert.That(c.Drawn().Parts, Is.EqualTo(QuestDirty.Tabs));
        c.Click(QuestWindow.TabX + 3 * QuestWindow.TabStep + 60, 80);
        Assert.That((c.W.Tab, c.W.SubTabs, c.Take()), Is.EqualTo((3, 2, "OnChangeTab()")));
    }

    /// <summary>A quest whose name its row cuts explains itself with the whole name, at its row; a chapter and a name that fits do not.</summary>
    [Test]
    public void ACutNameIsToldWhole()
    {
        var c = new Win();
        QuestHit row = new(QuestSpot.Row, 2), box = new(QuestSpot.Check, 2);
        Assert.That(c.W.TooltipText(row), Is.Null, "without fonts nothing is cut");
        c.W.NameWidth = name => name == c.W.Row(2).Label ? 296 : 295;
        Assert.That((c.W.TooltipText(row), c.W.TooltipText(box)), Is.EqualTo((c.W.Row(2).Label, c.W.Row(2).Label)));
        Assert.That((c.W.TooltipText(new(QuestSpot.Row, 0)), c.W.TooltipText(new(QuestSpot.Row, 3))), Is.EqualTo(((string)null, (string)null)));
        c.W.Wheel(RowX, 300, -1);
        Assert.That((c.W.TooltipPlace(row).X, c.W.TooltipPlace(row).Y), Is.EqualTo((QuestWindow.ListX, QuestWindow.ListY + (2 - c.W.List.First) * QuestWindow.RowHeight)));
    }

    /// <summary>A goal of one line takes a field's least height, whatever the font's.</summary>
    [Test]
    public void GoalsStandAsFarApartInEveryFont()
    {
        double Pitch(double text)
        {
            var c = new Win();
            c.W.TextHeight = (_, _) => text;
            c.W.SetDetail(Detail(1, goals: 1));
            return c.W.GoalPlace(0).Height;
        }
        Assert.That((Pitch(16), Pitch(19), Pitch(40)), Is.EqualTo((24, 24, 45)));
    }

    [Test]
    public void EachPartReportsItsClick()
    {
        var c = new Win();
        c.W.SetDetail(Detail(7, buttons: 3));
        c.Click(1017, 29); c.Click(968, 29); c.Click(300, 20);
        c.Click(QuestWindow.ContentX + 5, QuestWindow.ContentY + 5);
        for (int i = 0; i < 3; i++) c.Click(c.W.ActionX(i) + 50, 600);
        Assert.That(c.Take(), Is.EqualTo("close guide bar down bar up link event:quest,5 onGiveUpQuest(7) onGotoNpc(7) onGotoDungeon(7)"));
        c.W.MouseDown(1017, 29); c.W.MouseUp(900, 400, false);
        Assert.That(c.Take(), Is.Empty, "let go beside the button");
    }

    [Test]
    public void AQuestThatMustBeTrackedKeepsItsMark()
    {
        var c = new Win();
        c.W.SetList(Root(Quest(1, force: 1), Quest(2, progress: false)));
        c.Click(BoxX, RowY(0));
        Assert.That(c.Take(), Is.EqualTo("OnSelectQuest(1)"));
        Assert.That(QuestWindowState.Checked(c.W.Row(0)), Is.True);
        c.Click(BoxX, RowY(1));
        Assert.That(c.Take(), Is.EqualTo("OnSelectQuest(2)"), "a quest that is not in progress has no box");
    }

    /// <summary>A refused quest is told so and stays as it was; the tracking packet carries that.</summary>
    [Test]
    public void OneQuestTooManyIsNotTracked()
    {
        var c = new Win { Room = false };
        c.Click(BoxX, RowY(2));
        Assert.That(c.Take(), Is.EqualTo("CanAdd ShowLimitMessage() onRegister(2,False) OnSelectQuest(2)"));
        Assert.That(QuestWindowState.Checked(c.W.Row(2)), Is.False);
    }

    [Test]
    public void TheSelectionGoesWithItsQuestWhenTheRowsMove()
    {
        var c = new Win();
        c.Click(RowX, RowY(5));
        uint id = c.W.Row(c.W.Selected).Id;
        c.W.SetList(Root(Quest(90), Quest(91), Chapter(1, true, Quest(3), Quest(id))));
        Assert.That(c.W.Row(c.W.Selected).Id, Is.EqualTo(id));
        c.W.SetList(Root(Quest(90)));
        Assert.That(c.W.Selected, Is.EqualTo(-1), "it is gone");
    }

    static QuestLogNode Two(params QuestLogNode[] quests) => Root(Chapter(1, true, quests));

    /// <summary>A server's answer while the button is held can put another quest into the pressed row: letting go picks or tracks nothing.
    /// The same quest at the same place keeps its press.</summary>
    [Test]
    public void AHeldRowIsForTheQuestItBeganOn()
    {
        foreach (double x in new[] { RowX, BoxX })
        {
            var c = new Win();
            c.W.SetList(Two(Quest(1), Quest(2), Quest(3)));
            c.W.MouseDown(x, RowY(2));
            c.W.SetList(Two(Quest(2), Quest(3)));
            Assert.That(c.W.Pressing, Is.False);
            c.W.MouseUp(x, RowY(2), false);
            Assert.That(c.Take(), Is.Empty);

            c.W.MouseDown(x, RowY(2));
            c.W.SetList(Two(Quest(2), Quest(3), Quest(4)));
            c.W.MouseUp(x, RowY(2), false);
            Assert.That(c.Take(), Does.EndWith("OnSelectQuest(3)"));
        }
    }

    /// <summary>The same for a held button of the shown quest: neither the button that took its place nor another quest's is pressed.</summary>
    [Test]
    public void AHeldButtonIsForWhatItSaid()
    {
        QuestInfoObject With(uint id, params object[] buttons)
        {
            var d = Detail(id);
            d.Set("gotoButton", buttons.ToList());
            return d;
        }
        var c = new Win();
        void Hold() => c.W.MouseDown(c.W.ActionX(1) + 50, 600);
        void LetGo() => c.W.MouseUp(c.W.ActionX(1) + 50, 600, false);
        c.W.SetDetail(With(1, "giveup", "partyFind"));
        Hold(); c.W.SetDetail(With(1, "giveup", "partyFindCancel")); LetGo();
        Assert.That(c.Take(), Is.Empty, "the search began while Find Party was held");
        c.W.SetDetail(With(1, "giveup", "partyFind"));
        Hold(); c.W.SetDetail(With(2, "giveup", "partyFind")); LetGo();
        Assert.That(c.Take(), Is.Empty, "another quest");
        Hold(); c.W.SetDetail(With(2, "giveup", "partyFind")); LetGo();
        Assert.That(c.Take(), Is.EqualTo("onGotoFindParty(2)"), "filled again with the same");
        // a held bar of the pane belongs to its quest too
        c.W.MouseDown(993, c.W.Content.ThumbY + 5);
        c.W.SetDetail(With(3, "giveup", "partyFind"));
        c.W.MouseMove(993, c.W.Content.ThumbY + 80);
        Assert.That(c.W.Content.First, Is.Zero);
    }

    /// <summary>The mouse rests while the shown quest changes: what lies under it now explains itself anew.</summary>
    [Test]
    public void TheTooltipFollowsTheShownQuest()
    {
        var c = new Win();
        var told = new List<(QuestHit, QuestHit)>();
        c.W.SetDetail(Detail(1, goals: 0, buttons: 3));
        c.W.Hovered = (from, to) => told.Add((from, to));
        c.W.MouseMove(c.W.ActionX(1) + 50, 600);
        var button = new QuestHit(QuestSpot.Action, 1);
        Assert.That(told, Is.EqualTo(new[] { (QuestHit.None, button) }));
        c.W.SetDetail(Detail(2, goals: 0, buttons: 3));
        Assert.That(told.Skip(1), Is.EqualTo(new[] { (button, button) }));
        c.W.TextHeight = (_, _) => 19;
        c.W.SetDetail(Detail(3, goals: 0));
        var slot = new QuestHit(QuestSpot.Reward, 0);
        var (x, y) = c.W.SlotPlace(slot);
        c.W.MouseMove(x + 30, y + 30);
        told.Clear();
        c.W.SetDetail(Detail(4, goals: 0));
        Assert.That(told, Is.EqualTo(new[] { (slot, slot) }));
        c.W.SetDetail(new QuestInfoObject());
        Assert.That(c.W.Hover.Part, Is.EqualTo(QuestSpot.Body), "no quest, nothing to say");
    }

    /// <summary>Hundreds of done quests: a step of the list draws the rows it has places for, and a move over it draws two.</summary>
    [Test]
    public void ALongListDrawsOnlyItsShownRows()
    {
        var c = new Win(900);
        Assert.That(c.W.RowCount, Is.EqualTo(902));
        c.W.Wheel(RowX, 300, -1);
        c.W.Wheel(RowX, 300, -1);
        Assert.That(c.Wakes, Is.EqualTo(1), "one redraw for both");
        Assert.That(System.Numerics.BitOperations.PopCount(c.Drawn().Rows), Is.EqualTo(QuestWindow.ShownRows));
        c.W.MouseMove(RowX, RowY(4)); c.Drawn();
        c.W.MouseMove(RowX, RowY(6));
        Assert.That(c.Drawn(), Is.EqualTo((QuestDirty.None, 1u << 4 | 1u << 6)));
        c.W.MouseMove(RowX + 5, RowY(6));
        Assert.That((c.Wakes, c.W.Dirty), Is.EqualTo((0, false)));
    }

    [Test]
    public void ScrollingTheDetailMovesItWithoutDrawingItAgain()
    {
        var c = new Win();
        c.W.SetDetail(Detail(1)); c.Drawn();
        c.W.Wheel(800, 400, -1);
        Assert.That((c.W.Content.First, c.Drawn().Parts), Is.EqualTo((QuestWindow.DetailStep, QuestDirty.DetailPlace)));
        c.W.SetDetail(Detail(2));
        Assert.That(c.W.Content.First, Is.Zero, "another quest begins at its top");
    }

    [Test]
    public void AHeldArrowGoesOnUntilTheEndAndNoFurther()
    {
        var c = new Win();
        c.W.MouseDown(549, 595);
        for (int i = 0; i < 400; i++) c.W.Advance(1.0 / 60);
        Assert.That((c.W.List.First, c.W.List.Last), Is.EqualTo((17, 17)));
        c.W.MouseUp(549, 595, false);
        Assert.That(c.W.Counting, Is.False);
    }

    /// <summary>The right button has no part in the window: the host tells one that is pressed beside it as let go at (-1, -1), which
    /// moves neither a bar the left button holds nor the light under the mouse.</summary>
    [Test]
    public void TheRightButtonBesideTheWindowMovesNoBar()
    {
        var c = new Win();
        double y = c.W.List.ThumbY + 5;
        c.W.MouseDown(549, y);
        c.W.MouseMove(549, y + 150);
        int first = c.W.List.First;
        Assert.That(first, Is.GreaterThan(0));
        c.W.RightUp(-1, -1);
        Assert.That(c.W.List.First, Is.EqualTo(first));
        c.W.MouseUp(549, y + 150, false);
        c.W.MouseMove(RowX, RowY(3));
        c.Drawn();
        c.W.RightUp(-1, -1);
        Assert.That(c.Drawn(), Is.EqualTo((QuestDirty.None, 0u)));
    }

    /// <summary>A quest that was done while it still counted as new has the sign of a done one and no mark.</summary>
    [TestCase(1, true, true)]
    [TestCase(1, false, false)]
    [TestCase(0, true, false)]
    public void OnlyAQuestInProgressHasTheNewMark(int isNew, bool progress, bool mark)
        => Assert.That(QuestWindowState.HasNew(new QuestLogNode { IsNew = isNew, Progress = progress }), Is.EqualTo(mark));

    /// <summary>More rewards than a row holds stand in a second one, inside the pane.</summary>
    [Test]
    public void ManyRewardsWrap()
    {
        var c = new Win();
        c.W.SetDetail(Detail(1, items: 7));
        var places = Enumerable.Range(0, 7).Select(i => c.W.Rewards.SlotPlace(i)).ToList();
        Assert.That(places.Select(p => p.X).Max() + QuestWindow.SlotSize, Is.LessThanOrEqualTo(c.W.Rewards.Width));
        Assert.That(places.Distinct().Count(), Is.EqualTo(7));
        Assert.That(places[5], Is.EqualTo((0, places[0].Y + 66)));
        for (int i = 0; i < 7; i++) Assert.That(c.W.Rewards.SlotAt(places[i].X + 30, places[i].Y + 30), Is.EqualTo(i));
    }

    [Test]
    public void MovingOverTheWindowAllocatesNothing()
    {
        var c = new Win(900);
        c.W.SetDetail(Detail(1, items: 5));
        void Sweep() { for (int y = 5; y < 660; y += 7) for (int x = 5; x < 1040; x += 9) c.W.MouseMove(x, y); c.W.Wheel(RowX, 300, -1); c.W.Wheel(800, 300, -1); c.W.Advance(0.1); }
        Sweep(); c.Drawn();
        // the smallest of a few: a collection another test starts counts the thread's unused allocation buffer as allocated
        long least = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Sweep();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
    }
}
