using System.Diagnostics;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the drawn quest tracker and party frames do when something changes under the player's hand, and what they cost.</summary>
public partial class HudTests
{
    /// <summary>A quest that was recommended, was accepted without the tracker and is put on it by the player is a quest like the
    /// others from then on: neither the next level nor another epic quest turns it back or takes it off.</summary>
    [Test, GameData]
    public void NativeTracker_AnAcceptedQuestIsNoLongerTheRecommendedOne()
    {
        var (c, state, _) = RecommendGuide(null, () => 10);
        var h = InForm(c, NativeQuestGuide.NewHost(c), Model(), new Folder());
        Assert.That(c.Frames.Find(11)?.Progress, Is.EqualTo(0), "recommended");
        state.Set(Running(11, tracking: 0));
        c.OnQuestStarted(11);
        c.Tick();
        state.Set(Running(11));
        c.OnQuestTracking(11);
        c.Tick();
        Assert.That(c.Frames.Find(11)?.Progress, Is.EqualTo(1), "accepted");
        state.Level = 11;
        c.OnChangeMyLevel();
        Assert.That(c.Frames.Find(11)?.Icon, Is.EqualTo("progress"), "a new level");
        c.OnQuestRemoved(12);
        c.Tick();
        Assert.That(c.Frames.Find(11), Is.Not.Null, "another epic quest is gone");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The server's word on a quest comes between the press and the release: it is still a click.</summary>
    [Test, GameData]
    public void NativeTracker_AButtonThatIsHeldStaysWhenItsQuestChanges()
    {
        var t = new TrackerRig(true);
        t.Build(t.Quest(1, 1, go: "gotoNpc"));
        t.Frames(40);
        var at = t.C.Part.PlaceOf(t.C.Part.Rows[0].Goto[0]);
        t.To(at.X + at.W / 2, at.Y + at.H / 2);
        t.Down();
        t.Update(t.Quest(1, 1, goal: "Goal (1/3)", go: "gotoNpc"));
        t.Let();
        Assert.That(t.Calls, Does.Contain("onMoveField"));
        t.Down();
        t.Update(t.Quest(1, 1, go: "gotoDungeon"));
        t.Let();
        Assert.That(t.Calls, Does.Not.Contain("onMove"), "it is another button now");
    }

    [Test, GameData]
    public void CompactTracker_AButtonOfAQuestCutToItsRoomStaysWhenAnotherQuestChanges()
    {
        var (t, p) = CompactTracker(230);
        t.Build(t.Quest(1, 9, goals: 9, go: "gotoNpc"), t.Quest(2, 2));
        p.OpenList(true);
        t.Frames(20);
        var row = t.C.Part.Rows[0];
        Assert.That(row.Left, Is.GreaterThan(0));
        var at = t.C.Part.TouchOf(row.Goto[0]);
        t.To(at.X + at.W / 2, at.Y + at.H / 2);
        t.Down();
        t.Update(t.Quest(2, 2, goal: "Goal (1/3)"));
        t.Let();
        Assert.That(t.Calls, Does.Contain("onMoveField"));
    }

    /// <summary>The list is made anew while a quest's close button shows: the button is gone, and nothing is under the finger there
    /// that the player does not see.</summary>
    [Test, GameData]
    public void CompactTracker_NoCloseButtonStaysBehindWhenTheListIsMadeAnew()
    {
        var (t, p) = CompactTracker();
        object[] Two() => new[] { t.Quest(1, 1), t.Quest(2, 2) };
        t.Build(Two());
        p.OpenList(true);
        t.Frames(20);
        var row = t.C.Part.Rows[0];
        var at = t.C.Part.TouchOf(row);
        t.To(at.X + 140, at.Y + 12);
        t.Down(); t.Frames(60); t.Let();
        Assert.That(t.C.Part.Picked(row), Is.True);
        var close = t.C.Part.TouchOf(row.Close);
        t.Build(Two());
        t.Frames(5);
        _ = t.Calls;
        t.Click(close.X + close.W / 2, close.Y + close.H / 2 + 8);
        Assert.That(t.Calls, Does.Contain("onLinkQuestDialog").And.Not.Contain("onClose"));
    }

    /// <summary>A quest with one goal gives way with its texts alone, and has them back when there is room.</summary>
    [Test, GameData]
    public void CompactTracker_AQuestWithOneGoalIsWholeAgainInALargerRoom()
    {
        var (t, p) = CompactTracker(100);
        string title = string.Concat(Enumerable.Repeat("A long title ", 9)).Trim(), goal = string.Concat(Enumerable.Repeat("a longer goal ", 14)).Trim();
        t.Build(t.Quest(1, 1, title: title, goal: goal, period: "12 days"));
        p.OpenList(true);
        t.Frames(5);
        var row = t.C.Part.Rows[0];
        Assert.That(row.Title, Does.EndWith("…"));
        Assert.That(row.ShowsPeriod, Is.False);
        p.Room = 900;
        t.Frames(5);
        row = t.C.Part.Rows[0];
        Assert.That((row.Title, row.GoalText.SingleOrDefault(), row.ShowsPeriod), Is.EqualTo((title, goal, true)));
    }

    /// <summary>The strip shows another quest's news: a tap on it opens the list where that quest is.</summary>
    [Test, GameData]
    public void CompactTracker_ATapOnTheNewsOpensTheListAtThatQuest()
    {
        var (t, p) = CompactTracker();
        t.Build(Enumerable.Range(1, 9).Select(i => t.Quest((uint)i, i, goals: 2)).ToArray());
        t.Frames(300);
        t.Update(t.Quest(8, 8, goals: 3));
        t.Frames(10);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(8u));
        Tap(t, "strip");
        Assert.That(Shown(t).Split(' '), Does.Contain("8"));
        Tap(t, "list fold");
        t.Frames(300);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(9u));
        Tap(t, "strip");
        Assert.That(Shown(t), Does.StartWith("9"), "without news at the first");
    }

    /// <summary>A mission's goals and the strip's news show for a time the player can see them in: neither one long frame nor the time
    /// behind a loading screen or a scene counts.</summary>
    [Test, GameData]
    public void CompactTracker_WhatShowsForAWhileWaitsForThePlayer()
    {
        var (t, p) = CompactTracker();
        t.Build(t.Mission(2), false, t.Quest(1, 10), t.Quest(2, 5));
        t.Update(t.Quest(2, 5, goals: 2));
        t.Frames(3);
        t.Stall(9000);
        Assert.That((p.Now.Mission, t.C.Part.Strip?.Quest.Id), Is.EqualTo((CompactMission.Open, (uint?)2)), "a long frame");
        p.Hidden = true;
        t.Frames(900);
        p.Hidden = false;
        Assert.That((p.Now.Mission, t.C.Part.Strip?.Quest.Id), Is.EqualTo((CompactMission.Open, (uint?)2)), "not to be seen");
        t.Frames(260);
        Assert.That((p.Now.Mission, t.C.Part.Strip?.Quest.Id), Is.EqualTo((CompactMission.Open, (uint?)1)));
        t.Frames(260);
        Assert.That(p.Now.Mission, Is.EqualTo(CompactMission.Folded));
    }

    /// <summary>A member who joins without health, or is new in the frames with little of it, loses the name on the bar once well.</summary>
    [Test, GameData]
    public void CompactParty_TheNameLeavesTheBarOfAMemberWhoIsWellAgain([Values(0, 10)] int hp)
    {
        var (t, _) = CompactParty(8);
        var m = PartyRig.Other(40);
        (m.User.Hp, m.User.MaxHp) = (hp, hp == 0 ? 0 : 100);
        t.C.AddMember(m);
        t.Frames(40);
        var part = t.C.Part;
        var row = part.RowOf("40");
        Assert.That(part.Bars && part.Named(row), Is.True);
        row.TakeMarks();
        t.Set(40, ("hp", 90), ("maxhp", 100));
        Assert.That(part.Named(row), Is.False);
        Assert.That(row.Marked.HasFlag(NativeParty.RowMarks.Body), Is.True, "the bar is drawn again without the name");
        row.TakeMarks();
        t.Set(40, ("hp", 80));
        Assert.That(row.Marked, Is.EqualTo(NativeParty.RowMarks.Hp), "only the health");
    }
}
