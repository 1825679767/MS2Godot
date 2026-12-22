using Ms2.Audio;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quest packet's system sounds (CQuest::PlayAcceptSound / PlayProgressSound / PlayRewardSound,
/// questmanager_1.cpp:295-314) on the live quest book.</summary>
[NonParallelizable]   // sets UiSound.Requested
[DataFixture]
public class QuestSoundsTests
{
    static List<string> Run(QuestBook book, QuestSounds sounds, params QuestMessage[] messages)
    {
        var got = new List<string>();
        var unwatch = sounds.Watch(book);
        UiSound.Requested = (n, _) => got.Add(n);
        try { foreach (var m in messages) book.Apply(m); }
        finally
        {
            UiSound.Requested = null;
            unwatch();
        }
        return got;
    }

    static QuestData Goal(int type, long goal, string accept = "", string complete = "")
    {
        var d = new QuestData { Type = type, AcceptSound = accept, CompleteSound = complete };
        d.Conditions.Add(new QuestCondition { Goal = goal });
        return d;
    }

    /// <summary>A start plays the accept sound, each count packet the progress sound until the counts reach their goals and
    /// the complete sound then, a reward the reward sound; the row's notify keys replace the accept and reward defaults.
    /// The daily and event missions (types 3, 5) and a quest without data play nothing.</summary>
    [Test]
    public void TheQuestPacketsPlayTheClientsQuestSounds()
    {
        var rows = new Dictionary<int, QuestData>
        {
            [1] = Goal(0, 3), [2] = Goal(1, 1, "s_accept_row", "s_complete_row"), [3] = Goal(3, 1), [4] = Goal(5, 1), [5] = Goal(4, 1),
        };
        var book = new QuestBook();
        var sounds = new QuestSounds { Data = id => rows.GetValueOrDefault(id), Record = book.Get };
        Assert.That(Run(book, sounds,
            new QuestMessage.Start(1, 0, true, new long[] { 0 }),
            new QuestMessage.Update(1, new long[] { 1 }),
            new QuestMessage.Update(1, new long[] { 2 }),
            new QuestMessage.Update(1, new long[] { 3 }),
            new QuestMessage.Complete(1, 1, 0)),
            Is.EqualTo(new[] { "quest_accept", "quest_progress", "quest_progress", "quest_complete", "quest_reward" }));
        Assert.That(Run(book, sounds,
            new QuestMessage.Start(2, 0, true, new long[] { 0 }),
            new QuestMessage.Update(2, new long[] { 1 }),
            new QuestMessage.Complete(2, 1, 0)),
            Is.EqualTo(new[] { "s_accept_row", "quest_complete", "s_complete_row" }));
        foreach (int id in new[] { 3, 4, 9 })
            Assert.That(Run(book, sounds,
                new QuestMessage.Start(id, 0, true, new long[] { 0 }),
                new QuestMessage.Update(id, new long[] { 1 }),
                new QuestMessage.Complete(id, 1, 0)), Is.Empty, $"quest {id}");
        // a field mission (type 4) is a CFieldMission, which keeps CQuest's sounds
        Assert.That(Run(book, sounds, new QuestMessage.Start(5, 0, true, new long[] { 0 }), new QuestMessage.Update(5, new long[] { 1 })),
            Is.EqualTo(new[] { "quest_accept", "quest_complete" }));
    }

    /// <summary>A quest whose conditions the server counts sounds on every count packet, also one that changes no count
    /// (DecodeProgress ends with PlayProgressSound either way).</summary>
    [Test]
    public void ACountPacketWithoutAChangeStillSoundsForServerCountedQuests()
    {
        var d = Goal(0, 3);
        var book = new QuestBook();
        var sounds = new QuestSounds { Data = _ => d, Record = book.Get };
        Assert.That(Run(book, sounds,
            new QuestMessage.Start(1, 0, true, new long[] { 0 }),
            new QuestMessage.Update(1, new long[] { 1 }),
            new QuestMessage.Update(1, new long[] { 1 })),
            Is.EqualTo(new[] { "quest_accept", "quest_progress", "quest_progress" }));
    }

    static QuestTable quests { get => questsBySet.Value; set => questsBySet.Value = value; }
    static readonly PerDataSet<QuestTable> questsBySet = new();
    static SystemSoundTable system { get => systemBySet.Value; set => systemBySet.Value = value; }
    static readonly PerDataSet<SystemSoundTable> systemBySet = new();

    static void Load()
    {
        var dir = DataSets.Dir();
        if (quests != null) return;
        var packs = TestData.Packs(dir);
        quests = QuestTable.Load(packs, new GameStrings(packs, "en").Languages, LobbyFeatures.LocaleOf(packs), _ => true);
        system = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
    }

    /// <summary>The first job's tutorial: picking up the trash (interact object row 10001156, whose masks name quest 20002287)
    /// counts toward the quest, and each count packet plays the progress sound, the last one the complete sound. Every
    /// default and every quest row's notify key is a system sound row.</summary>
    [Test]
    [GameData]
    public void TheTutorialTrashCountsPlayTheProgressSoundAndEveryQuestSoundIsARow()
    {
        Load();
        var trash = quests.Quest(20002287);
        Assert.That(trash, Is.Not.Null, "the tutorial's trash quest");
        Assert.That(trash.Conditions, Has.Count.GreaterThan(0));
        long goal = trash.Conditions[0].Goal;
        Assert.That(goal, Is.GreaterThan(1), "several trash objects count");
        var book = new QuestBook();
        var sounds = new QuestSounds { Data = quests.Quest, Record = book.Get };
        var messages = new List<QuestMessage> { new QuestMessage.Start(trash.Id, 0, true, new long[trash.Conditions.Count]) };
        for (long n = 1; n <= goal; n++)
        {
            var counts = new long[trash.Conditions.Count];
            counts[0] = n;
            for (int i = 1; i < counts.Length; i++) counts[i] = trash.Conditions[i].Goal;
            messages.Add(new QuestMessage.Update(trash.Id, counts));
        }
        var got = Run(book, sounds, messages.ToArray());
        var want = new List<string> { trash.AcceptSound.Length > 0 ? trash.AcceptSound : QuestSounds.Accept };
        for (long n = 1; n < goal; n++) want.Add(QuestSounds.Progressed);
        want.Add(QuestSounds.Completed);
        Assert.That(got, Is.EqualTo(want));

        foreach (var key in new[] { QuestSounds.Accept, QuestSounds.Progressed, QuestSounds.Completed, QuestSounds.Reward })
            Assert.That(system.Resolve(key), Is.Not.Null, key);
        int accept = 0, complete = 0;
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var q in quests.Quests)
        {
            if (q.AcceptSound.Length > 0) { accept++; if (system.Resolve(q.AcceptSound) == null) missing.Add(q.AcceptSound); }
            if (q.CompleteSound.Length > 0) { complete++; if (system.Resolve(q.CompleteSound) == null) missing.Add(q.CompleteSound); }
        }
        TestContext.Out.WriteLine($"{quests.Quests.Count()} quests: {accept} with an accept sound key, {complete} with a complete sound key; " +
                                  $"keys without a row: {string.Join(", ", missing)}");
    }
}
