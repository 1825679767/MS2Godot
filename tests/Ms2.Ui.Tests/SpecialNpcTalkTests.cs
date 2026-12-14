using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>NpcTalk mode 10 (uitalkcinematic.cpp:1046-1076): sub 1 is the balloon, every other sub is the special npc's talk page.</summary>
public class SpecialNpcTalkTests
{
    [TestCase(1, 1, false, true, SpecialNpcTalk.Action.Balloon)]
    [TestCase(1, 0, false, true, SpecialNpcTalk.Action.None, TestName = "sub 1 with no content returns (:1052)")]
    [TestCase(1, 1, false, false, SpecialNpcTalk.Action.None, TestName = "sub 1 with no such npc shows nothing")]
    [TestCase(1, 1, true, true, SpecialNpcTalk.Action.Balloon, TestName = "a balloon does not touch an open talk")]
    [TestCase(2, 2, false, true, SpecialNpcTalk.Action.Start)]
    [TestCase(0, 1, false, true, SpecialNpcTalk.Action.Start)]
    [TestCase(2, 2, false, false, SpecialNpcTalk.Action.None, TestName = "FUN_141b200d0 needs the npc on the field")]
    [TestCase(2, 2, true, false, SpecialNpcTalk.Action.ShowPage, TestName = "an open talk shows the page, whatever the npc")]
    [TestCase(2, 0, true, true, SpecialNpcTalk.Action.None, TestName = "a script with no page leaves the open talk alone (ShowCurrentPage finds no page)")]
    [TestCase(2, 0, false, true, SpecialNpcTalk.Action.None)]
    public void TheBranchOfTheHandler(short sub, int contents, bool talking, bool npcOnField, SpecialNpcTalk.Action expected) =>
        Assert.That(SpecialNpcTalk.Decide(sub, contents, talking, npcOnField), Is.EqualTo(expected));

    [Test]
    public void ThePacketNpcIsWhereTheTalkSoundsPlayWhenTheTalkHasNoNpcOfItsOwn()
    {
        var talkNpc = new object();
        var packetNpc = new object();
        Assert.That(SpecialNpcTalk.SoundNpc(null, packetNpc), Is.SameAs(packetNpc), "a mode 10 talk: start sound, end sound and voice at the packet's npc");
        Assert.That(SpecialNpcTalk.SoundNpc(talkNpc, packetNpc), Is.SameAs(talkNpc), "a talk with its own npc keeps it");
        Assert.That(SpecialNpcTalk.SoundNpc<object>(null, null), Is.Null, "no npc at all: the voice falls back to the player");
    }

    [Test]
    public void ThePacketScriptRunsAsTheClientsOwnScript()
    {
        var p = new NpcTalkMessage.NpcTalkScript { NpcId = 11000012, PopupState = 3, PopupProp = 40, RandomPick = true };
        var page = new NpcTalkMessage.NpcTalkScript.Content { Kind = 0, Text = "hello", Voice = "v1", Illust = "ill", ButtonSet = 9 };
        page.Choices.Add(("yes", "51, 52", ""));
        page.Choices.Add(("no", "bad,,7", ""));
        p.Contents.Add(page);
        p.Contents.Add(new NpcTalkMessage.NpcTalkScript.Content { Kind = 1, Text = "line" });
        var s = SpecialNpcTalk.ToScript(p);
        Assert.That(s.Contents, Has.Count.EqualTo(2));
        Assert.That((s.RandomPick, s.PopupState, s.PopupProp), Is.EqualTo((true, 3, 40)));
        var c = s.Contents[0];
        Assert.That((c.Text, c.VoiceId, c.Illust, c.ButtonSet), Is.EqualTo(("hello", "v1", "ill", 9)));
        Assert.That(c.Distractors[0].Goto, Is.EqualTo(new[] { 51, 52 }));
        Assert.That(c.Distractors[1].Goto, Is.EqualTo(new[] { 7 }), "a goto that is not a number is dropped");
        Assert.That(s.Contents[1].Text, Is.EqualTo("line"));
    }
}
