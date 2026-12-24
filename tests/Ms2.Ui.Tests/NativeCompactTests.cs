using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party and the quest tracker in the corner of a phone's screen.</summary>
public partial class HudTests
{
    /// <summary>How far the panel may reach down on the two phone screens it is drawn for, in its own units.</summary>
    static readonly double[] CompactRooms = { 254, 230 };

    [Test]
    public void CompactPanel_FindsRoomForEveryPartyMissionAndVote()
    {
        var wrong = new List<string>();
        foreach (double room in CompactRooms)
        foreach (int members in Enumerable.Range(0, 11))
        foreach (double buttons in new[] { 0.0, 69, 102 })
        foreach (double vote in new[] { 0.0, 170 })
        foreach (double mission in new[] { 0.0, 90, 200 })
        foreach (bool quest in new[] { false, true })
        foreach (bool open in new[] { false, true })
        foreach (bool goals in new[] { false, true })
        foreach (bool chat in new[] { false, true })
        {
            var p = new CompactPanel { Room = room, Members = members, Buttons = buttons, Vote = vote, Mission = mission, HasQuest = quest };
            p.Restore(open, goals);
            p.Chat = chat;
            var n = p.Now;
            string what = $"room {room} members {members} buttons {buttons} vote {vote} mission {mission} quest {quest} open {open}/{goals} chat {chat}: {n}";
            double y = CompactPanel.HeightOf(members, n.Members, n.Columns);
            double below = (n.Buttons ? buttons : 0) + vote;
            if (below > 0)
            {
                if (n.BelowY < y) wrong.Add("the buttons cover the members: " + what);
                y = n.BelowY + below;
            }
            if (n.List)
            {
                if (n.QuestY < y || n.ListRoom < CompactPanel.ListLeast || n.Strip || n.Buttons || vote > 0 || chat) wrong.Add("the list: " + what);
                y = n.QuestY + n.ListRoom + (n.Mission == CompactMission.None ? 0 : CompactPanel.MissionFolded + NativeQuestGuide.BarGap);
            }
            else if (n.Strip || n.Mission != CompactMission.None)
            {
                if (n.QuestY < y) wrong.Add("the quest covers the party: " + what);
                y = n.QuestY + CompactPanel.QuestHeight(n.Mission, n.StripHigh, mission);
            }
            if (y > room) wrong.Add($"ends at {y}: " + what);
            if (vote <= 0 && members > 0 && n.Members == CompactMembers.None) wrong.Add("no members: " + what);
            if (open && quest && !chat && vote <= 0 && !n.List) wrong.Add("no list: " + what);
            if (quest && !open && !chat && vote <= 0 && buttons <= 0 && !n.Strip && n.Mission == CompactMission.None) wrong.Add("no strip: " + what);
            if (mission > 0 && !open && !chat && vote <= 0 && buttons <= 0 && n.Mission == CompactMission.None) wrong.Add("no goals: " + what);
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(12)) + $"\n{wrong.Count} in all");
    }

    [Test]
    public void CompactPanel_KeepsBarsApartInEveryColumn()
    {
        for (int members = 1; members <= 10; members++)
            for (int columns = 1; columns <= CompactPanel.MostColumns; columns++)
            {
                var at = Enumerable.Range(0, members).Select(i => CompactPanel.BarOf(i, members, columns)).ToArray();
                double high = CompactPanel.HeightOf(members, CompactMembers.Bars, columns);
                foreach (var b in at)
                {
                    Assert.That(b.X >= 0 && b.X + b.W <= CompactPanel.Width && b.Y >= 0 && b.Y + b.H <= high, $"{members} in {columns}: {b}");
                    Assert.That(at.Count(o => o.X < b.X + b.W && b.X < o.X + o.W && o.Y < b.Y + b.H && b.Y < o.Y + o.H), Is.EqualTo(1), $"{members} in {columns}: {b}");
                }
            }
    }

    [Test]
    public void CompactPanel_ShowsAMissionForEightSecondsThenItsHead()
    {
        var p = new CompactPanel { Room = 254, HasQuest = true, Mission = 120 };
        Assert.That(p.Now.Mission, Is.EqualTo(CompactMission.Folded));
        p.MissionStarts();
        p.Step(7900);
        Assert.That(p.Now.Mission, Is.EqualTo(CompactMission.Open));
        p.Step(200);
        Assert.That(p.Now.Mission, Is.EqualTo(CompactMission.Folded));
        int kept = 0;
        p.Chosen += () => kept++;
        p.TurnMission();
        p.Step(20000);
        Assert.That((p.Now.Mission, p.MissionOpen, kept), Is.EqualTo((CompactMission.Open, true, 1)), "the player's own choice has no end");
        // folded by hand while it shows itself
        p.TurnMission();
        p.MissionStarts();
        p.TurnMission();
        p.Step(100);
        Assert.That((p.Now.Mission, p.MissionOpen), Is.EqualTo((CompactMission.Folded, false)));
    }

    /// <summary>The smallest places: a mission's goals and the strip do not fit there together, its head and the lower strip may.</summary>
    [Test]
    public void CompactPanel_InASmallPlaceTheStripGivesWayToTheMission([Values(133, 129.4, 99.9)] double room)
    {
        var p = new CompactPanel { Room = room, HasQuest = true };
        Assert.That((p.Now.Strip, p.Now.Mission), Is.EqualTo((true, CompactMission.None)));
        p.Mission = 95;
        p.MissionStarts();
        Assert.That((p.Now.Strip, p.Now.Mission), Is.EqualTo((false, CompactMission.Open)));
        p.Step(8100);
        Assert.That((p.Now.StripHigh, p.Now.Mission), Is.EqualTo((room >= 2 * NativeQuestGuide.Touch ? CompactPanel.StripLow : 0, CompactMission.Folded)));
        p.TurnMission();
        Assert.That((p.Now.Mission, p.MissionOpen), Is.EqualTo((CompactMission.Open, true)), "its button opens it");
        p.Mission = 0;
        Assert.That((p.Now.Strip, p.Now.Mission), Is.EqualTo((true, CompactMission.None)));
    }

    /// <summary>Under a party the strip gets lower before it goes, and never lower than a finger needs.</summary>
    [Test]
    public void CompactPanel_TheStripGetsLowerBeforeItGoes([Values(1, 4, 5, 8, 9)] int members)
    {
        var p = new CompactPanel { HasQuest = true, Members = members };
        bool low = false;
        for (double room = 400; room >= 100; room -= 0.5)
        {
            p.Room = room;
            double full = NativeQuestGuide.Touch + CompactPanel.Gap + CompactPanel.StripHeight, least = NativeQuestGuide.Touch + CompactPanel.Gap + CompactPanel.StripLow;
            Assert.That(p.Now.StripHigh, Is.EqualTo(room >= full ? CompactPanel.StripHeight : room >= least ? CompactPanel.StripLow : 0), $"a room of {room}");
            low |= p.Now.StripHigh == CompactPanel.StripLow;
        }
        Assert.That(low, Is.True);
    }

    /// <summary>A field change takes the quests and the party away and brings them back; a restart reads the choice from the file.</summary>
    [Test]
    public void CompactPanel_KeepsTheChoiceOverAFieldChangeAndARestart()
    {
        var p = new CompactPanel { Room = 254, HasQuest = true, Mission = 90 };
        p.TurnMission();
        p.OpenList(true);
        int kept = 0;
        p.Chosen += () => kept++;
        (p.HasQuest, p.Mission, p.Members) = (false, 0, 0);
        Assert.That((p.Now.List, p.Now.Mission), Is.EqualTo((false, CompactMission.None)));
        (p.HasQuest, p.Mission) = (true, 90);
        Assert.That((p.Now.List, p.Open, p.MissionOpen, kept), Is.EqualTo((true, true, true, 0)));
        var next = new CompactPanel { Room = 254, HasQuest = true, Mission = 90 };
        next.Restore(p.Open, p.MissionOpen);
        Assert.That(next.Now, Is.EqualTo(p.Now));
        next.OpenList(false);
        Assert.That(next.Now.Mission, Is.EqualTo(CompactMission.Open));
    }

    [Test]
    public void CompactPanel_ListAndChatGiveWayToEachOther()
    {
        var p = new CompactPanel { Room = 254, HasQuest = true, Members = 4 };
        var said = new List<string>();
        p.Opened += () => said.Add("opened");
        p.Chosen += () => said.Add("chosen");
        p.OpenList(true);
        Assert.That((p.Now.List, p.Now.Members, string.Join(" ", said)), Is.EqualTo((true, CompactMembers.Bars, "opened chosen")));
        p.Chat = true;
        Assert.That((p.Now.List, p.Now.Strip, p.Now.Members), Is.EqualTo((false, false, CompactMembers.Bars)));
        p.OpenList(false);
        p.Chat = false;
        Assert.That((p.Now.List, p.Now.Strip, p.Now.Members), Is.EqualTo((false, true, CompactMembers.Rows)));
        p.OpenList(false);
        Assert.That(said, Has.Count.EqualTo(3), "nothing chosen twice");
    }

    /// <summary>The drawn tracker in a panel of its own.</summary>
    static (TrackerRig Rig, CompactPanel Panel) CompactTracker(double room = 254, int members = 0)
    {
        var rig = new TrackerRig(true);
        var panel = new CompactPanel { Room = room, Members = members };
        rig.C.Part.Compact = panel;
        return (rig, panel);
    }

    static string Shown(TrackerRig t) => string.Join(" ", t.C.Part.Rows.Select(r => r.Quest.Id));

    /// <summary>The middle of what a finger touches for something is where the finger goes.</summary>
    static void Tap(TrackerRig t, string name, int which = 0)
    {
        var hit = t.C.Part.Touches().Where(h => h.Name == name).ElementAt(which).Hit;
        var at = t.C.Part.TouchOf(hit);
        t.Click(at.X + at.W / 2, at.Y + at.H / 2);
        t.Frames(30);
    }

    [Test, GameData]
    public void CompactTracker_FoldsToTheTracedQuestElseTheNewest()
    {
        var (t, p) = CompactTracker();
        t.Frames(5);
        Assert.That(t.C.Part.Strip, Is.Null, "no quest, no strip");
        t.Build(t.Quest(1, 10), t.Quest(2, 30), t.Quest(3, 20));
        t.Frames(400);
        Assert.That((t.C.Part.Strip.Quest.Id, Shown(t)), Is.EqualTo((2u, "")));
        t.Trace(3, true);
        t.Frames(5);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(3u));
        t.Trace(3, false);
        t.Remove(2);
        t.Frames(5);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(3u));
        Assert.That(t.H.RT.Errors, Is.Empty);
        Assert.That(p.Now.Strip, Is.True);
    }

    [Test, GameData]
    public void CompactTracker_OpensToWholeQuestsAndTurnsItsPages([Values(254, 230)] double room, [Values(0, 1, 4, 5, 8, 10)] int members)
    {
        var (t, p) = CompactTracker(room, members);
        t.Build(Enumerable.Range(1, 7).Select(i => t.Quest((uint)i, i, goals: i % 3 + 1)).ToArray());
        t.Frames(300);
        Tap(t, "strip");
        Assert.That(p.Now.List, Is.True);
        var seen = new List<string>();
        var part = t.C.Part;
        for (int page = 0; ; page++)
        {
            Assert.That(part.Page, Is.EqualTo(page));
            Assert.That(part.Rows, Is.Not.Empty);
            foreach (var r in part.Rows) Assert.That(p.Now.QuestY + part.TopOf(r) + r.Height, Is.LessThanOrEqualTo(room), $"quest {r.Quest.Id} is cut");
            seen.Add(Shown(t));
            Assert.That(part.MoreFollow, Is.EqualTo(page + 1 < part.Pages));
            if (!part.MoreFollow) break;
            Tap(t, "next");
        }
        // the strip's quest first, the others in the list's order, each of them once
        var ids = string.Join(" ", seen).Split(' ');
        Assert.That(ids.Length, Is.EqualTo(7));
        Assert.That(ids.Distinct().Count(), Is.EqualTo(7));
        Assert.That(ids[0], Is.EqualTo("7"));
        Tap(t, "prev");
        Assert.That(Shown(t), Is.EqualTo(seen[^2]));
        Tap(t, "list fold");
        Assert.That((p.Now.List, p.Now.Strip), Is.EqualTo((false, true)));
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void CompactTracker_AFingerDrawnOverTheListTurnsThePage()
    {
        var (t, p) = CompactTracker();
        t.Build(Enumerable.Range(1, 7).Select(i => t.Quest((uint)i, i, goals: 2)).ToArray());
        p.OpenList(true);
        t.Frames(20);
        void Swipe(double by)
        {
            t.To(120, 100); t.Down();
            t.By(0, by); t.Let(); t.Frames(5);
        }
        Swipe(-60);
        Assert.That(t.C.Part.Page, Is.EqualTo(1));
        Swipe(-20);
        Assert.That(t.C.Part.Page, Is.EqualTo(1), "too short");
        Swipe(60);
        Swipe(60);
        Assert.That(t.C.Part.Page, Is.EqualTo(0));
        Assert.That(t.Calls, Does.Not.Contain("onLinkQuestDialog"), "a page turned is no tap");
        Assert.That(t.Place, Is.EqualTo(new TrackerRig(true).Place), "nor a move of the part");
    }

    [Test, GameData]
    public void CompactTracker_EveryCallCanBeReachedWithAFinger()
    {
        var (t, p) = CompactTracker(500);
        t.Build(t.Mission(2), false, t.Quest(1, 1, navi: true, go: new[] { "gotoDungeon", "partyFind" }), t.Quest(2, 2, go: "gotoNpc"));
        t.Frames(20);
        Tap(t, "mission fold");
        string told = t.Calls;
        p.OpenList(true);
        t.Frames(5);
        foreach (string name in new[] { "gotoDungeon", "partyFind", "gotoNpc", "trace" }) Tap(t, name);
        Tap(t, "quest");
        told += " " + t.Calls;
        // the close button comes with a finger that rests
        var row = t.C.Part.Rows[0];
        var at = t.C.Part.TouchOf(row);
        t.To(at.X + 140, at.Y + 12);
        t.Down();
        t.Frames(60);
        Assert.That(t.C.Part.Picked(row), Is.True);
        t.Let();
        Assert.That(t.Calls, Does.Not.Contain("onLinkQuestDialog"));
        t.Click(20, at.Y + 12);
        Assert.That(t.C.Part.Picked(row), Is.False, "a tap beside it only takes it away");
        t.To(at.X + 140, at.Y + 12); t.Down(); t.Frames(60); t.Let();
        Tap(t, "close");
        told += " " + t.Calls;
        foreach (string call in new[] { "onMoveDungeon", "onClickPartyFind", "onMoveField", "onTrace", "onLinkQuestDialog", "onClose" })
            Assert.That(told, Does.Contain(call));
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void CompactTracker_TouchAreasAreSevenMillimetresAndDoNotCoverEachOther([Values(false, true)] bool open)
    {
        var (t, p) = CompactTracker(500);
        t.Build(t.Mission(2), false, t.Quest(1, 1, navi: true), t.Quest(2, 2, go: new[] { "gotoDungeon", "partyFind", "gotoReEntry" }), t.Quest(3, 3, goals: 3, period: "1 day", go: "gotoNpc"));
        p.OpenList(open);
        t.Frames(20);
        AreasAreGood(t, "a large room");
        if (open) return;
        // the mission's head and the strip share what is between them in every room, also with the lower strip
        bool low = false;
        for (double room = 400; room >= 100; room -= 1)
        {
            p.Room = room;
            t.Frames(1);
            low |= p.Now is { StripHigh: CompactPanel.StripLow, Mission: not CompactMission.None };
            AreasAreGood(t, $"a room of {room}");
        }
        Assert.That(low, Is.True, "no room gave the lower strip with a mission");
    }

    static void AreasAreGood(TrackerRig t, string when)
    {
        var part = t.C.Part;
        var all = part.Touches().ToArray();
        Assert.That(all, Is.Not.Empty);
        foreach (var (name, hit) in all)
        {
            var a = part.TouchOf(hit);
            Assert.That(a.W >= NativeQuestGuide.Touch && a.H >= NativeQuestGuide.Touch, $"{when}: {name} {a}");
            // the middle belongs to it
            t.To(a.X + a.W / 2, a.Y + a.H / 2);
            if (name != "quest" && name != "mission") Assert.That(part.Hover, Is.SameAs(hit), $"{when}: {name}");
        }
        var small = all.Where(h => h.Name is not ("quest" or "mission")).Select(h => (h.Name, At: part.TouchOf(h.Hit))).ToArray();
        foreach (var (name, a) in small)
            foreach (var (other, b) in small)
                if (name != other)
                    Assert.That(a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H, Is.False, $"{when}: {name} {a} and {other} {b}");
    }

    [Test, GameData]
    public void CompactTracker_ANewGoalShowsForFourSeconds()
    {
        var (t, _) = CompactTracker();
        t.Build(t.Quest(1, 10, goals: 2, traced: true), t.Quest(2, 5, goals: 2));
        t.Trace(1, true);
        t.Frames(400);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(1u));
        t.Update(t.Quest(2, 5, goals: 3));
        t.Frames(60);
        Assert.That((t.C.Part.Strip.Quest.Id, t.C.Part.Strip.Goal), Is.EqualTo((2u, "Goal 2")));
        t.Frames(200);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(1u));
        t.Add(t.Quest(4, 1));
        t.Frames(60);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(4u));
        t.Remove(4);
        t.Frames(5);
        Assert.That(t.C.Part.Strip.Quest.Id, Is.EqualTo(1u), "a quest that is gone is no news");
    }

    [Test, GameData]
    public void CompactTracker_ALongGoalKeepsItsCount()
    {
        var (t, _) = CompactTracker();
        t.Build(t.Quest(1, 1, title: string.Concat(Enumerable.Repeat("A long title ", 9)), goal: string.Concat(Enumerable.Repeat("a longer goal ", 14)) + "(3/20)"));
        t.Frames(300);
        var s = t.C.Part.Strip;
        Assert.That(s.Title, Does.EndWith("…"));
        Assert.That(s.Goal, Does.EndWith("… (3/20)"));
        Assert.That(s.TitleY, Is.GreaterThanOrEqualTo(2));
    }

    /// <summary>The same goal on the lower strip: one line of it if two do not fit, still with its count.</summary>
    [Test, GameData]
    public void CompactTracker_ALongGoalStaysOnTheLowerStrip()
    {
        var (t, p) = CompactTracker(141, 4);
        t.Build(t.Quest(1, 1, title: "A quest", goal: string.Concat(Enumerable.Repeat("a longer goal ", 14)) + "(3/20)"));
        t.Frames(300);
        var s = t.C.Part.Strip;
        Assert.That(p.Now.StripHigh, Is.EqualTo(CompactPanel.StripLow));
        Assert.That(s.Goal, Does.EndWith("… (3/20)"));
        t.C.Part.Lines(s.Goal, NativeQuestGuide.StripTextWidth, out double high);
        Assert.That(s.GoalY + high, Is.EqualTo(CompactPanel.StripLow - s.TitleY).Within(1.01), "centred");
        Assert.That(s.TitleY, Is.GreaterThanOrEqualTo(0));
    }

    /// <summary>The quest that needs the most room, beside parties of every size and in the smallest place.</summary>
    [Test, GameData]
    public void CompactTracker_TheHighestQuestKeepsItsButtonsBesideEveryParty([Values(287, 254, 230, 129.4, 99.9)] double room, [Values(0, 1, 4, 5, 8, 10)] int members)
    {
        var (t, p) = CompactTracker(room, members);
        string title = string.Concat(Enumerable.Repeat("A long title ", 9)), goal = string.Concat(Enumerable.Repeat("a longer goal ", 14)) + "(3/20)";
        t.Build(t.Quest(1, 1, title: title, goal: goal, goals: 5, period: "12 days 23 hours", navi: true, go: new[] { "gotoDungeon", "partyFind" }), t.Quest(2, 2, title: title, goal: goal));
        t.Trace(1, true);
        t.Frames(300);
        _ = t.Calls;
        p.OpenList(true);
        t.Frames(20);
        var part = t.C.Part;
        Assert.That(p.Now.List, Is.True);
        Assert.That(Shown(t), Is.EqualTo("1"), "one quest at a time, the traced one first");
        double foot = p.Now.QuestY + part.TopOf(part.Rows[0]) + part.Rows[0].Height;
        if (room >= 230) Assert.That(foot, Is.LessThanOrEqualTo(room));
        foreach (string name in new[] { "gotoDungeon", "partyFind", "trace" }) Tap(t, name);
        string told = t.Calls;
        foreach (string call in new[] { "onMoveDungeon", "onClickPartyFind", "onTrace" }) Assert.That(told, Does.Contain(call));
        Tap(t, "next");
        Assert.That(Shown(t), Is.EqualTo("2"));
        Tap(t, "list fold");
        Assert.That(p.Now.List, Is.False);
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void CompactTracker_TheComputersFormComesBackUnchanged()
    {
        var plain = new TrackerRig(true);
        var (t, p) = CompactTracker();
        foreach (var r in new[] { plain, t }) { Six(r); r.Frames(40); }
        p.OpenList(true);
        t.Frames(20);
        t.C.Part.Compact = null;
        t.Frames(40);
        _ = plain.Calls;
        Assert.That(t.All, Is.EqualTo(plain.All));
    }

    // ---- the party

    static (PartyRig Rig, CompactPanel Panel) CompactParty(int members, double room = 254)
    {
        var rig = new PartyRig(true, members - 1);
        var panel = new CompactPanel { Room = room, HasQuest = true };
        rig.C.Part.Compact = panel;
        rig.Frames(5);
        rig.Told();
        return (rig, panel);
    }

    [Test, GameData]
    public void CompactParty_ATapOnAnyMemberOpensItsMenu([Values(4, 5, 8, 10)] int members, [Values(false, true)] bool open)
    {
        var (t, p) = CompactParty(members);
        p.OpenList(open);
        t.Frames(5);
        Assert.That(p.Members, Is.EqualTo(members));
        Assert.That(t.C.Part.Bars, Is.EqualTo(members > 4 || open));
        foreach (var r in t.C.Part.Rows)
        {
            var at = t.C.Part.PlaceOf(r);
            t.To(at.X + 40, at.Y + at.H / 2);
            t.Press(); t.Let();
            Assert.That(t.Told(), Does.Contain($",{r.Member.Id}"), $"{r.Member.Name} at {at}");
        }
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void CompactParty_ABarNamesWhoIsInNeedAndEveryoneOnTouch()
    {
        var (t, _) = CompactParty(8);
        string Names() => string.Join(" ", t.C.Part.Rows.Where(t.C.Part.Named).Select(r => r.Member.Id));
        string resting = Names();
        Assert.That(resting.Split(' '), Does.Contain("5"), "the member who is offline");
        Assert.That(resting.Split(' '), Does.Not.Contain("7"));
        t.Set(7, ("hp", 20), ("maxhp", 100));
        t.Frames(3);
        Assert.That(Names().Split(' '), Does.Contain("7"));
        var at = t.C.Part.PlaceOf(t.C.Part.RowOf("8"));
        t.To(at.X + 40, at.Y + at.H / 2);
        t.Press(); t.Frames(60);
        Assert.That(Names().Split(' '), Has.Length.EqualTo(8));
        t.Let(); t.Frames(3);
        Assert.That(Names().Split(' '), Does.Not.Contain("8"));
        Assert.That(t.Told(), Does.Not.Contain("menu"), "a finger that rested is no tap");
    }

    [Test, GameData]
    public void CompactParty_ATapInASlowFrameIsStillATap()
    {
        var (t, _) = CompactParty(8);
        var at = t.C.Part.PlaceOf(t.C.Part.RowOf("8"));
        t.To(at.X + 40, at.Y + at.H / 2);
        t.Press(); t.Frames(2); t.Stall(900); t.Let();
        Assert.That(t.Told(), Does.Contain(",8"));
    }

    [Test, GameData]
    public void CompactParty_LeavesTheTwoButtonsToTheMenuAndKeepsTheDungeons()
    {
        var (t, p) = CompactParty(4);
        t.Show((PartyButtons)15, null, false);
        t.Frames(3);
        var shown = t.C.Part.Buttons.Where(b => b.Shown).Select(b => b.Which);
        Assert.That(shown, Is.EquivalentTo(new[] { PartyButtons.EnterDungeon, PartyButtons.GiveUpDungeon }));
        Assert.That(p.Buttons, Is.EqualTo(NativeParty.TouchHigh));
        foreach (var b in t.C.Part.Buttons.Where(b => b.Shown).ToArray())
        {
            var at = t.C.Part.PlaceOf(b);
            t.To(at.X + at.W / 2, at.Y + at.H / 2);
            Assert.That(t.C.Part.Hover, Is.SameAs(b));
        }
        p.OpenList(true);
        t.Frames(3);
        Assert.That(t.C.Part.Buttons.Any(b => b.Shown), Is.False, "the list has their place");
        t.C.Part.Compact = null;
        Assert.That(t.C.Part.Buttons.Count(b => b.Shown), Is.EqualTo(4));
    }

    [Test, GameData]
    public void CompactParty_AVoteCanBeAnsweredInEveryParty([Values(1, 4, 5, 8, 10)] int members, [Values(254, 230)] double room)
    {
        foreach (int which in new[] { 0, 1 })
        {
            var (t, p) = CompactParty(members == 1 ? 4 : members, room);
            if (members == 1) foreach (long id in new long[] { 3, 4, 5 }) { t.C.RemoveMember(t.Book.Find(id)); t.Frames(60); }
            t.Show(PartyButtons.EnterDungeon, "Dungeon", true);
            t.Frames(3);
            t.Told();
            var b = which == 0 ? t.C.Part.Yes : t.C.Part.No;
            var at = t.C.Part.PlaceOf(b);
            Assert.That(at.Y + at.H, Is.LessThanOrEqualTo(room));
            t.To(at.X + at.W / 2, at.Y + at.H / 2);
            t.Press(); t.Let();
            Assert.That(t.Told(), Is.Not.Empty, $"answer {which}");
            Assert.That(p.Now.Strip, Is.False);
        }
    }

    static List<string> TextsOf(object at)
    {
        var all = new List<string>();
        if (at is Ms2.Avm2.Flash.AsTextField t) all.Add(t.text);
        if (at is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) all.AddRange(TextsOf(k));
        return all;
    }

    [Test, GameData]
    public void PartySlotMenuHasThePartysButtonsWhereThePanelLeavesThemOut()
    {
        var m = Model();
        var book = PartyFixture.Book(2000062, m.Player);
        var c = new PopupMenuController { Party = book, SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "" };
        var h = Load(c, m);
        var pressed = new List<PartyButtons>();
        c.PartyButtonChosen += pressed.Add;
        int[] Menu(long id, PartyButtons shown)
        {
            c.PartyButtonsInMenu = () => shown;
            c.OpenForPartySlot(100, 200, id, m.Player);
            var items = c.Items.Where(i => i >= PopupMenuController.SummonParty).ToArray();
            c.ClosePopup();
            return items;
        }
        foreach (long id in new[] { PartyFixture.SelfCharacterId, 3L, 5L })
        {
            Assert.That(Menu(id, PartyButtons.None), Is.Empty);
            Assert.That(Menu(id, PartyButtons.Recall), Is.EqualTo(new[] { PopupMenuController.SummonParty }));
            Assert.That(Menu(id, (PartyButtons)15), Is.EqualTo(new[] { PopupMenuController.SummonParty, PopupMenuController.CreateClub }));
        }
        c.PartyButtonsInMenu = () => (PartyButtons)15;
        foreach (int id in new[] { PopupMenuController.SummonParty, PopupMenuController.CreateClub })
        {
            c.OpenForPartySlot(100, 200, 3, m.Player);
            c.OnCallback("MenuItemClick", new object[] { (uint)id });
        }
        Assert.That(pressed, Is.EqualTo(new[] { PartyButtons.Recall, PartyButtons.CreateClub }));
        // the entries read as the buttons do
        h.Player.Translate = k => "text of " + k;
        c.ClosePopup();
        c.OpenForPartySlot(100, 200, 3, m.Player);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        foreach (string key in new[] { "$s_party_recall_button", "$s_party_createclub_button" }) Assert.That(TextsOf(h.Entity), Has.Some.EndsWith("text of " + key), string.Join(" | ", TextsOf(h.Entity)));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
