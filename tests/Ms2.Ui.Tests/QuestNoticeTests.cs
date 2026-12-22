using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The texts a quest packet shows (CQuestManager::OnQuest @0x1416cbd90 and the quest objects' Decode / Complete / ShowExpired):
/// the story quest's completion banner (CStoryQuest::Complete @0x14180f2c0, FindMassiveEvent(0x4e4c) panel of the notify
/// effect, 3000 ms, no sound), the progress lines of the main player info and the expired and error notices, with the quest
/// sounds (<see cref="QuestSounds"/>) wired beside them as the HUD does, each sound playing exactly once per packet,
/// per quest state and over every quest of MS2_DATA (KMS2_DEV or KMS2) and MS2_GMS2_DATA (GMS2).
/// </summary>
[NonParallelizable]
[DataFixture]
public class QuestNoticeTests
{
    sealed class State : IQuestState
    {
        public QuestBook Book;
        public QuestTable Table;
        Ms2.Quest.QuestRecord Map(Ms2.Net.Packets.QuestRecord q)
        {
            var data = Table.Quest(q.Id);
            return new Ms2.Quest.QuestRecord(q.Id, q.State, q.StartTime, q.CompleteTime, q.Tracked ? 1 : 0,
                data != null && QuestRules.IsComplete(data, q.State, q.Progress), false, q.Progress);
        }
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => Book.All.OrderBy(r => r.Id).Select(Map).ToList();
        public Ms2.Quest.QuestRecord Get(int questId) => Book.Get(questId) is { } q ? Map(q) : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class Rig
    {
        public readonly QuestBook Book = new();
        public readonly QuestNotices Notices;
        public readonly List<string> Log = new();
        public int TalkEnds;
        public readonly List<(int Type, string Text, int Duration)> Banners = new();
        public Rig(QuestTable table)
        {
            var state = new State { Book = Book, Table = table };
            Notices = new QuestNotices(table, Book, () => state)
            {
                Banner = (t, s, d) => { Banners.Add((t, s, d)); Log.Add("banner"); },
                AppendMessage = (s, c) => Log.Add("feed " + c + " " + s),
                Line = (s, k) => Log.Add("line " + k),
                Notice = (s, k) => Log.Add("notice " + k + " " + s),
                MessageBox = s => Log.Add("box " + s),
                CommonById = id => "common" + id,
                EndTalk = () => TalkEnds++,
            };
            Book.ProgressDecoded += Notices.ProgressDecoded;
            Book.Rewarded += Notices.Rewarded;
            Book.Expired += Notices.Expired;
            Book.ErrorReceived += c => Notices.Error(c);
            var sounds = new QuestSounds { Data = id => table.Quest(id), Record = Book.Get };
            UiSound.Requested = (n, _) => Log.Add("sound " + n);   // parallel-ok: the enclosing fixture is [NonParallelizable] and the TearDown clears it
            sounds.Watch(Book);
        }
        public void Start(int id, params long[] progress) => Book.Apply(new QuestMessage.Start(id, 1, false, progress));
        public void Update(int id, params long[] progress) => Book.Apply(new QuestMessage.Update(id, progress));
        public void Complete(int id) => Book.Apply(new QuestMessage.Complete(id, 1, 2));
    }

    [TearDown]
    public void ClearSoundHook() => UiSound.Requested = null;

    static QuestTable Table(string variable, string region)
    {
        var d = DataSets.Dir();
        return QuestTable.Load(TestData.Packs(d), new[] { "en" }, region, _ => true);
    }

    static readonly (string Variable, string Region)[] Sets = { ("MS2_DATA", "KR"), ("MS2_GMS2_DATA", "NA") };

    [Test]
    public void NotifyEffectNamesGiveTheClientsIds()
    {
        // Parse_140219300 (commonenum.cpp:514)
        Assert.That(new[] { "lose", "gameover", "winner", "bonus", "draw", "success", "notice", "other", "", "nonsense" }
            .Select(QuestTable.ParseCompleteUiEffect), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, -1, -1, -1 }));
        Assert.That(QuestTable.ParseCompleteUiEffect("Success"), Is.EqualTo(5));
    }

    [Test]
    public void BookRaisesTheProgressAndExpiredHooksOnlyForTheirModes()
    {
        var book = new QuestBook();
        var log = new List<string>();
        book.ProgressDecoded += (id, before) => log.Add($"progress {id} [{string.Join(",", before)}]");
        book.Expired += id => log.Add("expired " + id);
        book.Rewarded += id => log.Add("rewarded " + id);
        book.Apply(new QuestMessage.Start(10, 1, false, new long[] { 1, 2 }));
        book.Apply(new QuestMessage.Start(11, 1, false, new long[0]));
        book.Apply(new QuestMessage.Update(10, new long[] { 3, 2 }));
        book.Apply(new QuestMessage.Update(99, new long[] { 3 }));         // unknown id: the client returns early
        book.Apply(new QuestMessage.Complete(10, 1, 2));
        book.Apply(new QuestMessage.Abandon(11));                           // mode 6 shows nothing
        book.Apply(new QuestMessage.Start(12, 1, false, new long[0]));
        book.Apply(new QuestMessage.Expired(new[] { 12, 77 }));             // an unknown id in the list raises nothing
        Assert.That(log, Is.EqualTo(new[] { "progress 10 [1,2]", "rewarded 10", "expired 12" }));
    }

    [Test]
    [GameData]
    public void ErrorCodesShowTheirMessages()
    {
        var table = Table("MS2_DATA", "KR");
        var r = new Rig(table);
        foreach (int code in new[] { 1, 2, 3, 4 }) r.Book.Apply(new QuestMessage.Error(code));
        r.Book.Apply(new QuestMessage.Error(5));
        r.Book.Apply(new QuestMessage.Error(7));
        r.Book.Apply(new QuestMessage.Error(6));        // not an error the client shows
        r.Book.Apply(new QuestMessage.Error(0));
        Assert.That(r.Log, Has.Count.EqualTo(6));
        Assert.That(r.Log.Take(4), Is.EqualTo(new[] { "box common1518", "box common1519", "box common1520", "box common1522" }));
        Assert.That(r.Log[4], Does.StartWith("box "));
        Assert.That(r.Log[5], Does.StartWith("notice 1 "));
        // ShowQuestErrorMessage ends with SendNpcTalkMode0 for every code, shown or not (questmanager_2.cpp:1205)
        Assert.That(r.TalkEnds, Is.EqualTo(8));
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestStateShowsWhatTheClientShows(string variable, string region)
    {
        var table = Table(variable, region);
        int bannerQuests = 0, quests = 0, progressLines = 0, expiredNotices = 0, silent = 0, missionPointLines = 0;
        var problems = new List<string>();
        foreach (var d in table.Quests)
        {
            quests++;
            bool silentType = d.Type is 3 or 5;
            if (silentType) silent++;
            var r = new Rig(table);
            string accept = d.AcceptSound.Length != 0 ? d.AcceptSound : "quest_accept";
            string reward = d.CompleteSound.Length != 0 ? d.CompleteSound : "quest_reward";

            // accept
            r.Start(d.Id, new long[d.Conditions.Count]);
            if (!r.Log.SequenceEqual(silentType ? new string[0] : new[] { "sound " + accept })) problems.Add($"{d.Id} accept: {string.Join("|", r.Log)}");

            // progress: every counted condition one step, then everything at its goal
            r.Log.Clear();
            var counts = new long[d.Conditions.Count];
            int counted = 0;
            for (int i = 0; i < counts.Length; i++)
                if (QuestBook.IsConditionTypeCounted(d.Conditions[i].Type)) { counts[i] = 1; counted++; }
            r.Update(d.Id, counts);
            // a packet that changes no count of a quest with a client-counted condition is that condition's: the client's own count sounds instead
            bool own = d.Conditions.Any(c => !QuestBook.IsConditionTypeCounted(c.Type));
            if (r.Log.Count(l => l.StartsWith("sound ")) != (silentType || own && counted == 0 ? 0 : 1)) problems.Add($"{d.Id} progress sounds: {string.Join("|", r.Log)}");
            int feeds = r.Log.Count(l => l.StartsWith("feed "));
            if (feeds > counted) problems.Add($"{d.Id} progress feeds {feeds} of {counted}");
            progressLines += feeds;
            r.Log.Clear();
            r.Update(d.Id, counts);                                         // the same counts again: no condition changed
            if (r.Log.Any(l => l.StartsWith("feed "))) problems.Add($"{d.Id} unchanged counts fed");
            if (own ? r.Log.Any(l => l.StartsWith("sound ")) : !silentType && !r.Log.Contains(r.Notices.IsComplete(d.Id) ? "sound quest_complete" : "sound quest_progress")) problems.Add($"{d.Id} progress sound: {string.Join("|", r.Log)}");

            // complete
            r.Log.Clear();
            r.Banners.Clear();
            r.Complete(d.Id);
            bool story = QuestNotices.IsStoryQuest(d.Type);
            bool banner = story && d.CompleteUiEffect != -1;
            if (banner) bannerQuests++;
            if (r.Banners.Count != (banner ? 1 : 0)) problems.Add($"{d.Id} banners {r.Banners.Count}");
            else if (banner && r.Banners[0] != (d.CompleteUiEffect, r.Notices.BannerText(d), 3000)) problems.Add($"{d.Id} banner {r.Banners[0]}");
            var expected = new List<string>();
            if (banner) expected.Add("banner");
            if (d.Type == 3 && d.GuideType is 3 or 4) { expected.Add("line " + QuestNotices.MissionPointLine); missionPointLines++; }   // CDailyMission::Complete
            if (!silentType) expected.Add("sound " + reward);   // the banner first, then the sound, as CStoryQuest::Complete / PlayRewardSound
            if (!r.Log.SequenceEqual(expected)) problems.Add($"{d.Id} complete: {string.Join("|", r.Log)}");

            // expired
            r.Log.Clear();
            r.Start(d.Id, new long[d.Conditions.Count]);
            r.Log.Clear();
            r.Book.Apply(new QuestMessage.Expired(new[] { d.Id }));
            bool notice = !(d.Type is 5 or 7 || (d.Type == 3 && d.GuideType == 2));
            if (notice) expiredNotices++;
            if (r.Log.Count(l => l.StartsWith("notice 1 ")) != (notice ? 1 : 0)) problems.Add($"{d.Id} expired: {string.Join("|", r.Log)}");

            // give up: nothing
            r.Start(d.Id, new long[d.Conditions.Count]);
            r.Log.Clear();
            r.Book.Apply(new QuestMessage.Abandon(d.Id));
            if (r.Log.Count != 0) problems.Add($"{d.Id} abandon: {string.Join("|", r.Log)}");
        }
        TestContext.Out.WriteLine($"{variable}: {quests} quests, {bannerQuests} with a completion banner, {progressLines} progress lines, {expiredNotices} expired notices, {silent} silent types, {missionPointLines} mission point lines");
        Assert.That(problems.Take(20), Is.Empty);
        Assert.That(quests, Is.GreaterThan(1000));
        Assert.That(bannerQuests, Is.EqualTo(table.Quests.Count(q => QuestNotices.IsStoryQuest(q.Type) && q.CompleteUiEffect != -1)));
        Assert.That(bannerQuests, Is.GreaterThan(0), "the data has quests with a completion effect");
        Assert.That(missionPointLines, Is.GreaterThan(0), "the data has daily pick missions");
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void ADailyPickMissionsCompleteShowsItsMissionPoints(string variable, string region)
    {
        // CDailyMission::Complete (unit_140d72a60_questmissionclasses.cpp:130-135): guide type 3 or 4 adds
        // s_daily_mission_reward_mission_point with the complete reward's missionPoint as a kind 7 chat line
        var table = Table(variable, region);
        var d = table.Quests.FirstOrDefault(q => q.Type == 3 && q.GuideType is 3 or 4 && q.Complete.MissionPoint > 0);
        Assert.That(d, Is.Not.Null, "a daily pick mission with mission points");
        var lines = new List<(string, int)>();
        var r = new Rig(table);
        r.Notices.Line = (s, k) => lines.Add((s, k));
        r.Start(d.Id, new long[d.Conditions.Count]);
        lines.Clear();
        r.Complete(d.Id);
        string expected = Ms2.Quest.ClientFormat.Format(table.Common("s_daily_mission_reward_mission_point") ?? "", d.Complete.MissionPoint);
        Assert.That(lines, Is.EqualTo(new[] { (expected, 7) }));
        Assert.That(expected, Does.Contain(d.Complete.MissionPoint.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            $"quest {d.Id}: the line carries its {d.Complete.MissionPoint} points");
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheBannerIsTheClientsChapterLine(string variable, string region)
    {
        var table = Table(variable, region);
        var d = table.Quests.First(q => QuestNotices.IsStoryQuest(q.Type) && q.CompleteUiEffect != -1);
        var r = new Rig(table);
        r.Start(d.Id, new long[d.Conditions.Count]);
        r.Complete(d.Id);
        var (type, text, duration) = r.Banners.Single();
        Assert.That(type, Is.EqualTo(5), "the notify effect success");
        Assert.That(duration, Is.EqualTo(3000));
        Assert.That(text, Is.Not.Empty);
        Assert.That(text, Does.Not.Contain("{0}"));
        Assert.That(text, Is.EqualTo(r.Notices.BannerText(d)));
    }
}
