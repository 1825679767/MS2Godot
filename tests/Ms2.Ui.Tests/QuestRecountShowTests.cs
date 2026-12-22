using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CQuestManager::UpdateQuestProgress (@0x1416cef90, questmanager_2.cpp:1418-1425): a recount with silent 0 that raises a count of
/// an uncounted condition (item_exist, item_inven, meso_donation, equip_exist) shows quest-&gt;ShowProgress(i), plays
/// quest_complete / quest_progress and adds the guide trigger 0x1d (quest id, new count), in that order; a silent recount shows
/// nothing. The packet sounds are wired as in the HUD (<see cref="QuestSounds.Watch"/>), so a rise plays one sound, not one more
/// from the changed count (GitHub issue #247). Every quest with such a condition, over MS2_DATA (KMS2_DEV or KMS2) and MS2_GMS2_DATA (GMS2).
/// </summary>
[NonParallelizable]   // sets UiSound.Requested
[DataFixture]
public class QuestRecountShowTests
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

    sealed class LogWorld : GuideWorld
    {
        public List<string> Log;
        public override void GuideLog(string text) => Log.Add("guide " + text);
    }

    sealed class Rig
    {
        public readonly QuestBook Book = new();
        public readonly List<string> Log = new();
        public readonly State State;
        public readonly Action Unwatch;
        public Rig(QuestTable table)
        {
            State = new State { Book = Book, Table = table };
            Book.ConditionsOf = id => table.Quest(id) is { } d
                ? d.Conditions.Select(c => new QuestBook.ConditionRow(c.Type, c.Goal, c.Code.FirstValue, c.Code.IdCount > 0 ? c.Code.Ids : Array.Empty<long>())).ToList()
                : null;
            var notices = new QuestNotices(table, Book, () => State)
            {
                AppendMessage = (s, c) => Log.Add("feed " + c + " " + s),
                Line = (s, k) => Log.Add("line " + k),
                Notice = (s, k) => Log.Add("notice " + k),
                CommonById = id => "common" + id,
            };
            var sounds = new QuestSounds { Data = id => table.Quest(id), Record = Book.Get };
            var guide = new GuideManager(new LogWorld { Log = Log }) { Debug = true };
            UiSound.Requested = (n, _) => Log.Add("sound " + n);   // parallel-ok: the fixture is [NonParallelizable] and the TearDown clears it
            var packets = sounds.Watch(Book);
            var recount = QuestRecountShow.Watch(Book, notices, sounds, () => guide);
            Unwatch = () => { recount(); packets(); };
        }
    }

    [TearDown]
    public void ClearSoundHook() => UiSound.Requested = null;

    static QuestTable Table(string region) => QuestTable.Load(TestData.Packs(DataSets.Dir()), new[] { "en" }, region, _ => true);

    /// <summary>ShowProgress's text for the condition, as the client builds it (questmanager_1.cpp ShowProgress): the mission
    /// summary for a guide or wedding quest, the condition text otherwise, tags stripped, the first line.</summary>
    static string Feed(QuestTable table, QuestData d, int i, IQuestState state)
    {
        string category = d.Type switch { 3 => QuestNotices.GuideCategory, 10 => QuestNotices.WeddingCategory, _ => QuestNotices.QuestCategory };
        string text = d.Type is 3 or 10 ? table.QuestSummary(d.Id, i, state) : table.ConditionText(d.Id, i, state);
        text = Ms2.Formats.World.ReservedWords.StripTags(text);
        var first = (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first == null ? null : $"feed {category} {first}";
    }

    static QuestBook BookOf(Ms2.Net.Packets.QuestRecord r)
    {
        var b = new QuestBook();
        b.Apply(new QuestMessage.Start(r.Id, 1, false, (long[])r.Progress.Clone()));
        return b;
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryRecountRiseShowsTheProgressThenTheSoundThenTheGuideTrigger(string variable, string region)
    {
        var table = Table(region);
        int quests = 0, rises = 0, missionSounds = 0;
        var bad = new List<string>();
        foreach (var d in table.Quests)
        {
            var own = Enumerable.Range(0, d.Conditions.Count)
                .Where(i => !QuestBook.IsConditionTypeCounted(d.Conditions[i].Type) && d.Conditions[i].Goal >= 1).ToList();   // a goal 0 count cannot rise (:1412)
            if (own.Count == 0) continue;
            quests++;
            var r = new Rig(table);
            try
            {
                r.Book.Apply(new QuestMessage.Start(d.Id, 1, false, new long[d.Conditions.Count]));
                // a silent recount (quest list, pinned list, own pc load) shows nothing
                r.Log.Clear();
                r.Book.Recount(c => 1, silent: true);
                if (r.Log.Count != 0) bad.Add($"{d.Id} silent: {string.Join("|", r.Log)}");
                // back to 0 silently, then a rise to 1 with silent 0: one step per own condition, in condition order
                r.Book.Recount(c => 0, silent: true);
                r.Log.Clear();
                r.Book.Recount(c => 1, silent: false);
                var want = new List<string>();
                var counts = new long[d.Conditions.Count];
                foreach (int i in own)
                {
                    counts[i] = 1;                                                  // the book holds this count when the rise shows
                    var at = new Ms2.Net.Packets.QuestRecord { Id = d.Id, State = 1, Progress = counts };
                    if (d.Type != 5 && Feed(table, d, i, new State { Book = BookOf(at), Table = table }) is { } f) want.Add(f);
                    want.Add(QuestRules.IsComplete(d, 1, counts) ? "sound quest_complete" : "sound quest_progress");
                    want.Add($"guide Guide Trigger:{GuideTrigger.QuestProgress} value:{d.Id} subValue:1");
                    rises++;
                    if (QuestSounds.Silent(d.Type)) missionSounds++;
                }
                if (!r.Log.SequenceEqual(want)) bad.Add($"{d.Id}: {string.Join("|", r.Log)} != {string.Join("|", want)}");
                // a fall shows nothing
                r.Log.Clear();
                r.Book.Recount(c => 0, silent: false);
                if (r.Log.Count != 0) bad.Add($"{d.Id} fall: {string.Join("|", r.Log)}");
                // after Unwatch a rise shows nothing
                r.Unwatch();
                r.Book.Recount(c => 1, silent: false);
                if (r.Log.Count != 0) bad.Add($"{d.Id} unwatched: {string.Join("|", r.Log)}");
            }
            finally { UiSound.Requested = null; }
        }
        TestContext.Out.WriteLine($"{region}: {quests} quests, {rises} rises, {missionSounds} on daily or event missions");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(rises, Is.GreaterThan(0), "the data has quests the client counts itself");
    }

    /// <summary>One pickup for a condition the client counts, on a server that also sends its own count of it: the packet and the
    /// recount together play one sound per raised condition, whichever comes first (GitHub issue #247). A packet that raises a
    /// server-counted condition of such a quest still sounds.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void AServerCountOfAnOwnConditionAddsNoSecondSound(string variable, string region)
    {
        var table = Table(region);
        int quests = 0, mixed = 0;
        var bad = new List<string>();
        foreach (var d in table.Quests)
        {
            var own = Enumerable.Range(0, d.Conditions.Count)
                .Where(i => !QuestBook.IsConditionTypeCounted(d.Conditions[i].Type) && d.Conditions[i].Goal >= 1).ToList();
            if (own.Count == 0) continue;
            quests++;
            var sent = new long[d.Conditions.Count];
            foreach (int i in own) sent[i] = 1;
            foreach (bool packetFirst in new[] { true, false })
            {
                var r = new Rig(table);
                r.Book.Apply(new QuestMessage.Start(d.Id, 1, false, new long[d.Conditions.Count]));
                r.Log.Clear();
                if (packetFirst) r.Book.Apply(new QuestMessage.Update(d.Id, sent));
                r.Book.Recount(c => 1, silent: false);
                if (!packetFirst) r.Book.Apply(new QuestMessage.Update(d.Id, sent));
                int sounds = r.Log.Count(l => l.StartsWith("sound "));
                if (sounds != own.Count) bad.Add($"{d.Id} packet {(packetFirst ? "first" : "last")}: {sounds} sounds for {own.Count} raised");
            }
            int other = d.Conditions.FindIndex(c => QuestBook.IsConditionTypeCounted(c.Type));
            if (other < 0 || QuestSounds.Silent(d.Type)) continue;
            mixed++;
            var m = new Rig(table);
            m.Book.Apply(new QuestMessage.Start(d.Id, 1, false, new long[d.Conditions.Count]));
            m.Log.Clear();
            var raised = new long[d.Conditions.Count];
            raised[other] = 1;
            m.Book.Apply(new QuestMessage.Update(d.Id, raised));
            if (m.Log.Count(l => l.StartsWith("sound ")) != 1) bad.Add($"{d.Id} server-counted condition {other}: {string.Join("|", m.Log)}");
        }
        TestContext.Out.WriteLine($"{region}: sweep: {quests} quests with an own condition, {mixed} with a server-counted one too, {bad.Count} wrong");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(quests, Is.GreaterThan(0));
    }

    /// <summary>The recount plays its sound from the manager (s_completeSound / s_progressSound), so the daily and event missions,
    /// silent on a count packet, sound on a recount; the complete sound once every condition reaches its goal.</summary>
    [Test]
    public void TheRecountSoundIsTheManagersNotTheQuestClasss()
    {
        var rows = new Dictionary<int, QuestData>();
        foreach (var (id, type) in new[] { (1, 0), (3, 3), (5, 5) })
        {
            var d = new QuestData { Id = id, Type = type };
            d.Conditions.Add(new QuestCondition { Type = 4, Goal = 2 });
            rows[id] = d;
        }
        var book = new QuestBook();
        var sounds = new QuestSounds { Data = id => rows.GetValueOrDefault(id), Record = book.Get };
        var got = new List<string>();
        UiSound.Requested = (n, _) => got.Add(n);   // parallel-ok: the fixture is [NonParallelizable] and the TearDown clears it
        foreach (int id in rows.Keys) book.Apply(new QuestMessage.Start(id, 1, false, new long[] { 0 }));
        foreach (int id in rows.Keys) { sounds.Progress(id); sounds.Recounted(id); }
        Assert.That(got.Where(s => s != "quest_accept"), Is.EqualTo(new[] { "quest_progress", "quest_progress", "quest_progress", "quest_progress" }),
            "type 0 sounds on both paths; types 3 and 5 only on the recount");
        got.Clear();
        book.Get(3).Progress[0] = 2;
        sounds.Recounted(3);
        Assert.That(got, Is.EqualTo(new[] { "quest_complete" }));
        got.Clear();
        sounds.Recounted(99);                       // no quest object without data
        Assert.That(got, Is.Empty);
    }
}
