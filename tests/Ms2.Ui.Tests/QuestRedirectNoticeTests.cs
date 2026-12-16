using Ms2.Net.Packets;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The story quest's redirect notices (CStoryQuest::DecodeStart stringtable.cpp:189-196, Complete :233-240): with feature 0x6e a quest
/// without conditions that starts and completes at one npc (FUN_14074b840), or one with a single following quest that starts at its
/// complete npc (FUN_14074b950), shows ShowSystemNotice(s_quest_redirect_accept / _complete with the quest's name, 3, 0), only while
/// the sub scene is the talk's (0x6200031). Every quest of the client's table, over MS2_DATA (KMS2_DEV or KMS2) and MS2_GMS2_DATA (GMS2).
/// </summary>
[NonParallelizable]
[DataFixture]
public class QuestRedirectNoticeTests
{
    sealed class State : IQuestState
    {
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => new List<Ms2.Quest.QuestRecord>();
        public Ms2.Quest.QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class Rig
    {
        public readonly QuestBook Book = new();
        public readonly List<string> Log = new();
        public readonly List<(string Text, int Kind, bool ChatLog)> Shown = new();
        public Rig(QuestTable table, int subScene, bool feature)
        {
            var state = new State();
            var n = new QuestNotices(table, Book, () => state)
            {
                ShowNotice = (text, kind, chatLog) => Shown.Add((text, kind, chatLog)),
                Notice = (text, kind) => Log.Add($"notice {kind} {text}"),
                Banner = (t, s, ms) => Log.Add("banner"),
                ChapterBookEnabled = () => false,
                QuestProgressEnabled = () => feature,
                SubScene = () => subScene,
                ShowExpToast = (e, b) => Log.Add("exp"),
                ShowMoneyToast = (m, b) => Log.Add("money"),
                ShowItemToast = (i, c) => Log.Add("item"),
                PlayerLevel = () => 50,
            };
            Notices = n;
            Book.Started += n.Started;
            Book.Rewarded += n.Rewarded;
        }
        public readonly QuestNotices Notices;
        public void Start(int id, int goals) => Book.Apply(new QuestMessage.Start(id, 1, false, new long[goals]));
        public void Complete(int id) => Book.Apply(new QuestMessage.Complete(id, 1, 2));
        public string[] Redirects => Log.Where(l => l.StartsWith("notice 3 ")).ToArray();
    }

    static QuestTable Quests(Ms2.Formats.Pack.PackSet packs, string region) => QuestTable.Load(packs, new[] { "en" }, region, _ => true);

    /// <summary>DecodeStart over every quest: a story quest without conditions that starts and completes at one npc shows the accept
    /// notice with its name in the talk's sub scene, before the reward toasts; any other quest, another sub scene or feature 0x6e off
    /// shows none.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestStartShowsTheRedirectNoticeOnlyWhenItLeadsOnAtTheSameNpc(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var quests = Quests(packs, region);
        string format = quests.Common("s_quest_redirect_accept");
        Assert.That(format, Is.Not.Null.And.Not.Empty, "the notice's text");
        var bad = new List<string>();
        int shown = 0, story = 0;
        foreach (var d in quests.Quests)
        {
            bool story1 = QuestNotices.IsStoryQuest(d.Type);
            if (story1) story++;
            bool want = story1 && d.Conditions.Count == 0 && d.StartNpc == d.CompleteNpc;
            var rig = new Rig(quests, SubSceneId.Talk, true);
            rig.Start(d.Id, d.Conditions.Count);
            var got = rig.Redirects;
            if (want)
            {
                shown++;
                string text = ClientFormat.Format(format, quests.QuestName(d.Id));
                if (!got.SequenceEqual(new[] { "notice 3 " + text })) bad.Add($"{d.Id}: {string.Join("|", got)} want {text}");
                if (!rig.Shown.SequenceEqual(new[] { (text, 3, false) })) bad.Add($"{d.Id}: ShowNotice mismatch (expected kind 3, log false)");
                int at = rig.Log.FindIndex(l => l.StartsWith("notice 3 ")), reward = rig.Log.FindIndex(l => l is "exp" or "money" or "item");
                if (reward >= 0 && reward < at) bad.Add($"{d.Id}: the notice comes after the reward toasts");
            }
            else if (got.Length != 0) bad.Add($"{d.Id}: shows {string.Join("|", got)} but does not redirect");
            var field = new Rig(quests, SubSceneId.Field, true);
            field.Start(d.Id, d.Conditions.Count);
            if (field.Redirects.Length != 0) bad.Add($"{d.Id}: shows a notice outside the talk's sub scene");
            var off = new Rig(quests, SubSceneId.Talk, false);
            off.Start(d.Id, d.Conditions.Count);
            if (off.Redirects.Length != 0) bad.Add($"{d.Id}: shows a notice with feature 0x6e off");
        }
        TestContext.Out.WriteLine($"{region}: {story} story quests, {shown} redirect on accept");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(shown, Is.GreaterThan(0), "the data has quests that redirect on accept");
    }

    /// <summary>Complete over every quest: a story quest with one following quest that starts at its complete npc shows the complete
    /// notice with its name in the talk's sub scene, before the reward toasts; any other, another sub scene or feature 0x6e off none.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestCompleteShowsTheRedirectNoticeOnlyWhenTheNextQuestStartsAtTheCompleteNpc(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var quests = Quests(packs, region);
        string format = quests.Common("s_quest_redirect_complete");
        Assert.That(format, Is.Not.Null.And.Not.Empty, "the notice's text");
        var bad = new List<string>();
        int shown = 0;
        foreach (var d in quests.Quests)
        {
            bool want = QuestNotices.IsStoryQuest(d.Type) && d.Following.Count == 1 && quests.Quest((int)d.Following[0]) is { } next && next.StartNpc == d.CompleteNpc;
            foreach (var (scene, feature) in new[] { (SubSceneId.Talk, true), (SubSceneId.Field, true), (SubSceneId.Talk, false) })
            {
                var rig = new Rig(quests, scene, feature);
                rig.Start(d.Id, d.Conditions.Count);
                rig.Log.Clear();
                rig.Shown.Clear();
                rig.Complete(d.Id);
                var got = rig.Redirects;
                bool expect = want && scene == SubSceneId.Talk && feature;
                if (expect)
                {
                    if (scene == SubSceneId.Talk && feature) shown++;
                    string text = ClientFormat.Format(format, quests.QuestName(d.Id));
                    if (!got.SequenceEqual(new[] { "notice 3 " + text })) bad.Add($"{d.Id}: {string.Join("|", got)} want {text}");
                    if (!rig.Shown.SequenceEqual(new[] { (text, 3, false) })) bad.Add($"{d.Id}: ShowNotice mismatch (expected kind 3, log false)");
                    int at = rig.Log.FindIndex(l => l.StartsWith("notice 3 ")), reward = rig.Log.FindIndex(l => l is "exp" or "money" or "item");
                    if (reward >= 0 && reward < at) bad.Add($"{d.Id}: the notice comes after the reward toasts");
                    int banner = rig.Log.IndexOf("banner");
                    if (banner > at) bad.Add($"{d.Id}: the notice comes before the banner");
                }
                else if (got.Length != 0) bad.Add($"{d.Id}: shows {string.Join("|", got)} (redirects {want}, scene {scene:x}, feature {feature})");
            }
        }
        TestContext.Out.WriteLine($"{region}: {shown} redirect on complete");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(shown, Is.GreaterThan(0), "the data has quests that redirect on complete");
    }
}
