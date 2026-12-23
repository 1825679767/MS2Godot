using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>GetTalkButtonSet (talkscript.cpp:866, @0x140857990) by the talk's flags on a script's last page.</summary>
public class TalkButtonSetByFlagsTests
{
    static NpcScriptTable.Script Script(int id, int pages)
    {
        var s = new NpcScriptTable.Script { Kind = "script", Id = id };
        for (int i = 0; i < pages; i++) s.Contents.Add(new NpcScriptTable.Content());
        return s;
    }

    [TestCase(2 | 0x10, 3)]      // home doctor script talk: FUN_140855cd0 -> 3
    [TestCase(0x20, 3)]
    [TestCase(4 | 0x10, 6)]      // quest talk without npc: flag 4 before 0x10, id 100 -> 6
    [TestCase(0x10, 3)]          // only 0x10 -> 3
    [TestCase(0, 0)]             // no flag -> no buttons, the talk closes
    [TestCase(8, 5)]             // flag 8 first
    public void TheLastPageSetFollowsTheFlags(int flags, int expected) =>
        Assert.That(Script(100, 1).ButtonSetByFlags(flags, 0, 3), Is.EqualTo(expected));

    [TestCase(100, 6)]
    [TestCase(150, 6)]
    [TestCase(200, 8)]
    [TestCase(300, 7)]
    public void FlagFourPicksTheQuestScriptSet(int id, int expected) =>
        Assert.That(Script(id, 1).ButtonSetByFlags(4 | 0x10, 0, 3), Is.EqualTo(expected));

    [Test]
    public void NotLastPagesChoicesAndMissingNpcFollowTheClient()
    {
        var s = Script(100, 2);
        Assert.That(s.ButtonSetByFlags(4 | 0x10, 0, 3), Is.EqualTo(4));
        Assert.That(s.ButtonSetByFlags(4 | 0x10, 1, null), Is.EqualTo(0), "no npc data: 0");
        Assert.That(s.ButtonSetByFlags(4 | 0x10, 2, 3), Is.EqualTo(0), "past the pages: 0");
        s.Contents[0].ButtonSet = 12;
        Assert.That(s.ButtonSetByFlags(4 | 0x10, 0, 3), Is.EqualTo(12), "the page's own set");
        Assert.That(s.ButtonSetByFlags(8, 0, 3), Is.EqualTo(5), "flag 8 beats the page's set");
    }

    /// <summary>talkscript.cpp:885-895: flag 1 gives the last page the npc's type group, and choices count only for a plain npc (group 3).</summary>
    [TestCase(1, 14, 0, 14)]
    [TestCase(1 | 0x10, 2, 0, 2)]
    [TestCase(1, 3, 0, 3)]
    [TestCase(1, 14, 1, 14)]
    [TestCase(1, 3, 1, 9)]
    [TestCase(2, 14, 1, 9)]
    public void FlagOneTakesTheNpcTypeGroup(int flags, int group, int choices, int expected)
    {
        var s = Script(10, 1);
        for (int i = 0; i < choices; i++) s.Contents[0].Distractors.Add(("a", new[] { 11 }));
        Assert.That(s.ButtonSetByFlags(flags, 0, group), Is.EqualTo(expected));
    }

    /// <summary>talkscript.cpp:886-890: the choices of a script the server sent (CTalkScript::Is88) take the set 0x13.</summary>
    [Test]
    public void TheChoicesOfAPacketsScriptTakeTheirOwnSet()
    {
        var s = Script(10, 1);
        s.Contents[0].Distractors.Add(("a", new[] { 11 }));
        Assert.That(s.ButtonSetByFlags(0x10, 0, 3, fromPacket: true), Is.EqualTo(0x13));
        Assert.That(s.ButtonSetByFlags(0x10, 0, 3), Is.EqualTo(9));
    }

    /// <summary>CNpcData::GetNpcTypeGroup (npcdata.cpp:904) over GetNpcType.</summary>
    [TestCase(0, 3)]
    [TestCase(12, 3)]
    [TestCase(31, 10)]
    [TestCase(0x50, 11)]
    [TestCase(0x51, 13)]
    [TestCase(0x52, 14)]
    [TestCase(0x55, 14)]
    [TestCase(0x54, 15)]
    [TestCase(0x57, 2)]
    [TestCase(0x1f5, 16)]
    public void TheTypeGroupOfAnNpcKind(int kind, int expected) => Assert.That(new NpcRow { Kind = kind }.NpcTypeGroup, Is.EqualTo(expected));

    /// <summary>LoadNpcTalks (talkscript.cpp:750-778): the pick talk always has a page, for an npc without a select too.</summary>
    [Test]
    public void AnNpcWithoutASelectHasAnEmptyPickTalk()
    {
        var n = new NpcScriptTable.Npc { Id = 1, Scripts = { Script(10, 2) } };
        Assert.That(n.PickSelect.Contents, Has.Count.EqualTo(1));
        n.Scripts.Add(new NpcScriptTable.Script { Kind = "select", Id = 5 });
        Assert.That((n.PickSelect.Id, n.PickSelect.Contents.Count), Is.EqualTo((5, 1)));
        n.Select.Contents.Add(new NpcScriptTable.Content { Text = "t" });
        Assert.That(n.PickSelect, Is.SameAs(n.Select));
    }

    /// <summary>A plain next is decided by the script alone only for a talk or quest script's next page with no choice, function, reward,
    /// redirect or movie in the way; a select talk, a job talk and the last page are the server's.</summary>
    [Test]
    public void NextPageIsPlainOnlyWhereTheScriptDecidesIt()
    {
        var s = Script(100, 3);
        Assert.That(s.NextPageIsPlain(0, 2, 0), Is.True, "a talk's page 0 to page 1");
        Assert.That(s.NextPageIsPlain(0, 4, 10001), Is.True, "a quest script");
        Assert.That(s.NextPageIsPlain(0, 0x20, 0), Is.True, "a pick talk");
        Assert.That(s.NextPageIsPlain(1, 2, 0), Is.True);
        Assert.That(s.NextPageIsPlain(2, 2, 0), Is.False, "the last page: the server ends or moves on");
        Assert.That(s.NextPageIsPlain(-1, 2, 0), Is.False);
        Assert.That(s.NextPageIsPlain(0, 8, 0), Is.False, "a select talk (every page set 5)");
        Assert.That(s.NextPageIsPlain(0, 2 | 8, 0), Is.False);
        Assert.That(s.NextPageIsPlain(0, 1, 0), Is.False, "a job talk");
        Assert.That(s.NextPageIsPlain(0, 0x10, 0), Is.False, "a component talk");
        Assert.That(s.NextPageIsPlain(0, 0, 0), Is.False);

        foreach (var (what, change) in new (string, Action<NpcScriptTable.Script>)[]
        {
            ("choices on the page left", x => x.Contents[0].Distractors.Add(("a", new[] { 1 }))),
            ("a function on the page left", x => x.Contents[0].FunctionId = 1),
            ("a reward on the page left", x => x.Contents[0].OpenTalkReward = true),
            ("a redirect on the page left", x => x.Contents[0].Redirect = 1),
            ("a button set of its own on the page left", x => x.Contents[0].ButtonSet = 3),
            ("a function on the page reached", x => x.Contents[1].FunctionId = 1),
            ("a reward on the page reached", x => x.Contents[1].OpenTalkReward = true),
            ("a redirect on the page reached", x => x.Contents[1].Redirect = 1),
            ("a movie on the page reached", x => x.Contents[1].Movie = "intro.usm"),
        })
        {
            var t = Script(100, 3);
            change(t);
            Assert.That(t.NextPageIsPlain(0, 2, 0), Is.False, what);
        }
        var withChoices = Script(100, 3);
        withChoices.Contents[1].Distractors.Add(("a", new[] { 1 }));
        Assert.That(withChoices.NextPageIsPlain(0, 2, 0), Is.True, "choices on the page reached: shown ahead, their pick waits");
    }

    /// <summary>The page before a gotoConditionTalkID's last page gets the client's next (4) but both servers' close (3); a page whose
    /// choices the client dropped as unreachable is still a choice page on the servers; a select, job or monologue script is never
    /// paced by its own pages. None of them is a plain next.</summary>
    [Test]
    public void TheServersDecideTheLastPageBeforeAGotoConditionADroppedChoiceAndOtherScriptKinds()
    {
        var g = Script(2000, 3);
        g.GotoConditionTalkIds = new[] { 30, 31 };
        Assert.That(g.NextPageIsPlain(0, 2, 0), Is.True, "a page before the second last still goes on plainly");
        Assert.That(g.NextPageIsPlain(1, 2, 0), Is.False, "the next is the last page: the servers send a close, not the client's next");

        var d = Script(10, 3);
        d.Contents[0].Distractors.Add(("a", new[] { 11 }));
        d.Contents[0].DropUnreachableChoices(_ => false);
        Assert.That(d.Contents[0].Distractors, Is.Empty);
        Assert.That(d.Contents[0].HadDistractors, Is.True);
        Assert.That(d.NextPageIsPlain(0, 2, 0), Is.False, "the servers keep the dropped choice: their set is 9, their next goes elsewhere");

        var r = Script(10, 3);
        r.Contents[1].Distractors.Add(("a", new[] { 11 }));
        r.Contents[1].DropUnreachableChoices(_ => false);
        Assert.That(r.Contents[1].Distractors, Is.Empty);
        Assert.That(r.NextPageIsPlain(0, 2, 0), Is.False, "the page reached keeps its choice on the servers: they send set 9, not the client's");

        foreach (var kind in new[] { "select", "job", "monologue" })
        {
            var k = Script(1, 3);
            k.Kind = kind;
            Assert.That(k.NextPageIsPlain(0, 2, 0), Is.False, kind);
        }
    }
}
