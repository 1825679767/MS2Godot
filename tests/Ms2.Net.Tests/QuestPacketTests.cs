using System.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class QuestPacketTests {
    static QuestMessage Read(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); return QuestMessage.Read(r); }

    [Test] public void LoadStatesThenStartUpdateCompleteAbandon() {
        var book = new QuestBook(); var seen = new List<int>(); book.Changed += seen.Add;
        // Quest.WriteTo: id, state, completion count, start, end, track, count, counters (mode 0x16 from QuestPacket.LoadQuestStates)
        book.Apply(Read(w => { w.WriteByte(0x16); w.WriteInt(2);
            w.WriteInt(1001); w.WriteInt(2); w.WriteInt(1); w.WriteLong(100); w.WriteLong(200); w.WriteBool(false); w.WriteInt(0);
            w.WriteInt(1002); w.WriteInt(1); w.WriteInt(0); w.WriteLong(300); w.WriteLong(0); w.WriteBool(true); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); }));
        Assert.That(book.Get(1001).State, Is.EqualTo(2)); Assert.That(book.Get(1002).Tracked); Assert.That(book.Get(1002).Progress, Is.EqualTo(new long[] { 3, 4 }));
        book.Apply(Read(w => { w.WriteByte(2); w.WriteInt(1003); w.WriteLong(999); w.WriteBool(true); w.WriteInt(1); w.WriteInt(0); }));
        Assert.That(book.Get(1003).State, Is.EqualTo(1)); Assert.That(book.Get(1003).StartTime, Is.EqualTo(999));
        book.Apply(Read(w => { w.WriteByte(3); w.WriteInt(1003); w.WriteInt(1); w.WriteInt(5); }));
        Assert.That(book.Get(1003).Progress, Is.EqualTo(new long[] { 5 }));
        book.Apply(Read(w => { w.WriteByte(4); w.WriteInt(1003); w.WriteInt(1); w.WriteLong(1234); }));
        Assert.That(book.Get(1003).State, Is.EqualTo(2)); Assert.That(book.Get(1003).CompleteTime, Is.EqualTo(1234));
        book.Apply(Read(w => { w.WriteByte(9); w.WriteInt(1002); w.WriteBool(false); })); Assert.That(book.Get(1002).Tracked, Is.False);
        book.Apply(Read(w => { w.WriteByte(6); w.WriteInt(1002); })); Assert.That(book.Get(1002), Is.Null);
        book.Apply(Read(w => { w.WriteByte(7); w.WriteInt(1); w.WriteInt(1001); })); Assert.That(book.Get(1001).State, Is.EqualTo(2), "RemoveQuest(id, 0) keeps a rewarded quest (questmanager_2.cpp:1065-1077)");
        Assert.That(seen, Is.EqualTo(new[] { 0, 1003, 1003, 1003, 1002, 1002, 0 }));
    }

    /// <summary>Modes 0x22 and 0x23 (questmanager_2.cpp:1159-1171): u16 alliance, told to the hud; the records stay.</summary>
    [TestCase(0x22, false)] [TestCase(0x23, true)]
    public void AllianceAcceptAllAndCompleteAllAreTold(int mode, bool complete) {
        var book = new QuestBook(); var told = new List<(bool, int)>(); book.AllianceAllDone += (c, a) => told.Add((c, a));
        book.Apply(Read(w => { w.WriteByte((byte) mode); w.WriteShort(3); }));
        Assert.That(told, Is.EqualTo(new[] { (complete, 3) }));
    }

    [Test] public void UpdateOfUnknownQuestIsIgnoredAndResetClears() {
        var book = new QuestBook();
        book.Apply(Read(w => { w.WriteByte(3); w.WriteInt(77); w.WriteInt(0); })); Assert.That(book.All, Is.Empty);
        book.Apply(Read(w => { w.WriteByte(2); w.WriteInt(5); w.WriteLong(1); w.WriteBool(false); w.WriteInt(0); }));
        book.Apply(Read(w => { w.WriteByte(0x15); w.WriteInt(9); w.WriteInt(0); }));   // the server's exploration packet resets the lists in the client
        Assert.That(book.All, Is.Empty); Assert.That(book.Group, Is.EqualTo(9));
    }

    /// <summary>The daily reset packet (0x10b, no body): CQuestManager::ResetRefreshCount (questmanager_2.cpp:766) puts the
    /// refresh count of the exploration reset back to 0 and keeps the records.</summary>
    [Test] public void DailyResetPutsTheRefreshCountBackToZero() {
        var book = new QuestBook();
        book.Apply(Read(w => { w.WriteByte(2); w.WriteInt(5); w.WriteLong(1); w.WriteBool(false); w.WriteInt(0); }));
        book.Apply(Read(w => { w.WriteByte(0x15); w.WriteInt(9); w.WriteInt(3); })); Assert.That(book.RefreshCount, Is.EqualTo(3));
        book.Apply(Read(w => { w.WriteByte(2); w.WriteInt(5); w.WriteLong(1); w.WriteBool(false); w.WriteInt(0); }));
        book.ResetRefreshCount();
        Assert.That(book.RefreshCount, Is.EqualTo(0)); Assert.That(book.Group, Is.EqualTo(9)); Assert.That(book.Get(5), Is.Not.Null);
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.DailyReset), Is.EqualTo((ushort) 0x10B));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.DailyReset), Is.EqualTo((ushort) 0x10D));
    }

    [Test] public void ResultZeroRemovesAndOtherModesAreSkipped() {
        var book = new QuestBook();
        book.Apply(Read(w => { w.WriteByte(2); w.WriteInt(5); w.WriteLong(1); w.WriteBool(false); w.WriteInt(0); }));
        book.Apply(Read(w => { w.WriteByte(5); w.WriteInt(5); w.WriteInt(1); })); Assert.That(book.Get(5), Is.Not.Null);
        book.Apply(Read(w => { w.WriteByte(5); w.WriteInt(5); w.WriteInt(0); })); Assert.That(book.Get(5), Is.Null);
        Assert.That(Read(w => w.WriteByte(0x50)), Is.EqualTo(new QuestMessage.Other(0x50)));
    }

    [Test] public void SummonPortalReadsItsThreeInts() {
        // mode 0x12 (questmanager_2.cpp:1125-1128): i32 npc id, i32 the target object, i32 the request tick
        Assert.That(Read(w => { w.WriteByte(0x12); w.WriteInt(91000010); w.WriteInt(50001); w.WriteInt(60000); }),
            Is.EqualTo(new QuestMessage.SummonPortal(91000010, 50001, 60000)));
    }

    [Test] public void ExplorationRewardSetsTheGroupAndCountsCompletedFieldMissions() {
        // mode 0x1a (questmanager_2.cpp:1108): i32 m_group, then the world map's UpdateFieldMission; CountCompletedQuests80
        // counts the field missions (questType 4) in state 2
        var book = new QuestBook();
        var table = new System.Collections.Generic.Dictionary<int, QuestBook.QuestInfoRow> { [1] = new(4, 0, 0), [2] = new(4, 0, 0), [3] = new(0, 0, 0) };
        Assert.That(Read(w => { w.WriteByte(0x1a); w.WriteInt(20); }), Is.EqualTo(new QuestMessage.ExplorationReward(20)));
        book.Apply(new QuestMessage.Load(new[] { (1, 2), (2, 1), (3, 2) }.Select(p => new QuestRecord { Id = p.Item1, State = p.Item2 }).ToList()));
        Assert.That(book.CompletedFieldMissions(), Is.EqualTo(0), "no quest table");
        book.QuestInfo = id => table.TryGetValue(id, out var r) ? r : null;
        Assert.That(book.CompletedFieldMissions(), Is.EqualTo(1), "1 only: 2 is in progress, 3 is not a field mission");
        book.Apply(Read(w => { w.WriteByte(4); w.WriteInt(2); w.WriteInt(1); w.WriteLong(5); }));
        Assert.That(book.CompletedFieldMissions(), Is.EqualTo(2));
        int rewarded = 0; book.ExplorationRewarded += () => rewarded++;
        book.Apply(Read(w => { w.WriteByte(0x1a); w.WriteInt(20); }));
        Assert.That(book.Group, Is.EqualTo(20)); Assert.That(rewarded, Is.EqualTo(1));
    }

    [Test]
    public void DailyDropRemovesOnlyTypeNineDailyUngrouped() {
        var book = new QuestBook();
        var table = new System.Collections.Generic.Dictionary<int, QuestBook.QuestInfoRow> {
            [1] = new(9, 2, 0), [2] = new(9, 3, 0), [3] = new(9, 2, 5), [4] = new(4, 2, 0) };
        book.QuestInfo = id => table.TryGetValue(id, out var r) ? r : null;
        var dropped = new System.Collections.Generic.List<int>();
        book.Dropped += dropped.Add;
        book.Apply(new QuestMessage.Load(new[] { 1, 2, 3, 4, 5 }.Select(i => new QuestRecord { Id = i, State = 1 }).ToList()));
        Assert.That(dropped, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), "mode 0x16: AddQuest replaces each listed object");
        dropped.Clear();
        book.Apply(new QuestMessage.Counts(false, false, new[] { 7 }));      // no drop byte: nothing removed
        Assert.That(book.All.Count, Is.EqualTo(5));
        Assert.That(dropped, Is.Empty);
        book.Apply(new QuestMessage.Counts(false, true, new[] { 7 }));
        Assert.That(book.All.Select(q => q.Id).OrderBy(i => i), Is.EqualTo(new[] { 2, 3, 4, 5 }));
        Assert.That(dropped, Is.EqualTo(new[] { 1 }), "only the removed quest's object goes");
        book.Apply(new QuestMessage.Counts(true, true, new int[0]));         // weekly: state 3
        Assert.That(book.All.Select(q => q.Id).OrderBy(i => i), Is.EqualTo(new[] { 3, 4, 5 }));
        Assert.That(dropped, Is.EqualTo(new[] { 1, 2 }));
    }

    static void Record(ByteWriter w, int id, int state, params int[] progress) {
        w.WriteInt(id); w.WriteInt(state); w.WriteInt(0); w.WriteLong(1); w.WriteLong(0); w.WriteBool(false);
        w.WriteInt(progress.Length); foreach (int p in progress) w.WriteInt(p);
    }

    [Test] public void LoginQuestListMisreadsAfterAnIdWithoutQuestData() {
        var w = new ByteWriter(); w.WriteByte(0x16); w.WriteInt(3);
        Record(w, 100, 2, 1); Record(w, 200, 1, 3); Record(w, 300, 1, 0);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        var load = (QuestMessage.Load) QuestMessage.Read(r, id => id == 100 || id == 300);
        // 200 has no data: its progress (count 1, value 3) is not read, so the third record starts inside it and is not quest 300
        Assert.That(load.Quests.Select(q => q.Id), Is.EqualTo(new[] { 100 }));
        Assert.That(load.Skipped.First(), Is.EqualTo(200));
        Assert.That(load.Skipped, Does.Not.Contain(300));
        // with every id known all three come through
        var all = (QuestMessage.Load) QuestMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), _ => true);
        Assert.That(all.Quests.Select(q => q.Id), Is.EqualTo(new[] { 100, 200, 300 }));
        Assert.That(all.Skipped, Is.Empty); Assert.That(all.Overrun, Is.False);
    }

    [Test] public void AMisreadProgressCountReadsOnlyToTheEnd() {
        // a progress count read from the wrong offset (here 0x7fffffff) reads ints until the packet ends, as the client's loop does
        var w = new ByteWriter(); w.WriteByte(3); w.WriteInt(100); w.WriteInt(int.MaxValue); w.WriteInt(5); w.WriteInt(6);
        Assert.That(() => QuestMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())), Throws.Exception.Not.TypeOf<OutOfMemoryException>());
    }

    /// <summary>Every recorded GMS2 quest packet (0x53): each mode this reader decodes is read to its last byte; the modes left as Other are listed (printed), and 0x1e (the client's RemoveQuestsByTypeAndState(8, 2), no body) is the only one with a body of zero.</summary>
    [Test] public void EveryRecordedGms2QuestPacketReadsWhole() {
        var other = new SortedDictionary<int, (int Count, int MaxLen)>();
        int whole = 0;
        foreach (var (file, data) in Gms2Sniffs.Inbound("gms2", 0x53)) {
            var r = new ByteReader(data);
            var m = QuestMessage.Read(r);
            if (m is QuestMessage.Other o) { other.TryGetValue(o.Mode, out var c); other[o.Mode] = (c.Count + 1, Math.Max(c.MaxLen, data.Length)); continue; }
            Assert.That(r.Available, Is.Zero, $"{file}: mode {data[0]:x2} of {data.Length} bytes");
            whole++;
        }
        TestContext.Out.WriteLine($"read whole {whole}; left as Other: " + string.Join(", ", other.Select(k => $"0x{k.Key:x2} x{k.Value.Count} (longest {k.Value.MaxLen} bytes)")));
        Assert.That(other.Keys.Except(new[] { 0x1e }), Is.Empty, "a recorded mode this reader does not decode");
        if (other.TryGetValue(0x1e, out var b)) Assert.That(b.MaxLen, Is.EqualTo(1), "mode 0x1e carries no body");
    }

}
