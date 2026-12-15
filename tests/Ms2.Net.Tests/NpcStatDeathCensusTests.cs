using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The client's OnStat only fills an npc's bar; its npc dies on the next hit record that finds the hp stat at 0
/// (CNpc::vfunc_33/34/35), on FieldDeadNpc or on the add packet's flag. The census reads, for every npc hp stat of 0 in the
/// retail recordings (times from each packet's capture time), what reaches that npc next: a damage record naming it,
/// FieldDeadNpc, FieldRemoveNpc or nothing, and how long after the stat. A record comes at the stat's own time for most and
/// at the latest 0.638 s (KMS2) / 0.436 s (GMS2) after it, inside NpcLayer.StatDeathWait (1 s). A removal comes 59 ms (GMS2) / 453 ms
/// (KMS2) to 15.2 s / 10.0 s later, with nothing but position blocks (state 0, sequence -1) for the npc in between, so the
/// client never runs a death on it: NpcLayer.StatDeaths lays such an npc down without the dead effect and sound.
/// Ignored without MS2_SNIFFS.
/// </summary>
[DataFixture]
public class NpcStatDeathCensusTests
{
    /// <summary>The counts the SetHp note states: hp 0 stats; next a record, FieldDeadNpc, FieldRemoveNpc (with the record
    /// just before the stat), nothing; at the stat's own time (within 1 ms); the latest record after its stat, the soonest
    /// and the latest removal after its stat (ms); the removals with a block other than a position one in between.</summary>
    static readonly Dictionary<string, (int Zero, int Record, int Dead, int Removed, int RemovedHitBefore, int None, int SameTime,
        int RecordLatestMs, int RemovedSoonestMs, int RemovedLatestMs, int RemovedOtherBlock)> Expected = new()
    {
        ["kms2"] = (2263, 2102, 0, 159, 87, 2, 2083, 638, 453, 10014, 0),
        ["gms2"] = (12971, 10072, 0, 2873, 1820, 26, 9155, 436, 59, 15180, 0),
    };

    /// <summary>NpcLayer.StatDeathWait in ms: the latest record after its stat must come within it.</summary>
    const int StatDeathWaitMs = 1000;

    [Test, GameData]
    public void RetailHpZeroStatsAndWhatKillsTheNpcAfterThem()
    {
        using var sniffs = new RetailNpcSniffs();
        int zero = 0, record = 0, dead = 0, removed = 0, none = 0, sameTime = 0, removedHitBefore = 0, removedOtherBlock = 0;
        double recordLatest = 0, removedSoonest = double.MaxValue, removedLatest = 0;
        foreach (var f in sniffs.Files())
        {
            var t = sniffs.Tracker();
            var pending = new Dictionary<int, double>();   // npc object id -> time of its hp 0 stat
            var hitAt = new Dictionary<int, double>();     // npc object id -> time of the last damage record naming it
            var hitBeforeStat = new HashSet<int>();
            var otherBlock = new HashSet<int>();           // pending npcs a block other than a position one came for
            void Close(int id, double time, ref int kind, bool removal)
            {
                if (!pending.Remove(id, out double at)) return;
                kind++;
                double gap = time - at;
                if (gap <= 0.001) sameTime++;
                if (removal)
                {
                    removedSoonest = Math.Min(removedSoonest, gap); removedLatest = Math.Max(removedLatest, gap);
                    if (otherBlock.Contains(id)) removedOtherBlock++;
                }
                else recordLatest = Math.Max(recordLatest, gap);
                otherBlock.Remove(id);
            }
            long t0 = f.Packets.Count > 0 ? f.Packets[0].Ticks : 0;
            foreach (var p in f.Packets)
            {
                t.Time = (p.Ticks - t0) / 1e7;
                if (!p.ServerToClient || !sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is FieldEnterEvent) { none += pending.Count; pending.Clear(); hitAt.Clear(); hitBeforeStat.Clear(); otherBlock.Clear(); }
                    else if (e is NpcAddedEvent a)
                    {
                        if (pending.Remove(a.Npc.ObjectId)) none++;
                        hitAt.Remove(a.Npc.ObjectId); hitBeforeStat.Remove(a.Npc.ObjectId); otherBlock.Remove(a.Npc.ObjectId);
                    }
                    else if (e is NpcMovedEvent m)
                    {
                        if (pending.ContainsKey(m.Sync.ObjectId) && (m.Sync.State != 0 || m.Sync.Sequence != -1)) otherBlock.Add(m.Sync.ObjectId);
                    }
                    else if (e is NpcHpEvent h)
                    {
                        if (h.Current <= 0 && h.Max > 0 && !pending.ContainsKey(h.ObjectId))
                        {
                            zero++; pending[h.ObjectId] = h.Time;
                            if (hitAt.TryGetValue(h.ObjectId, out double hit) && h.Time - hit <= 0.001) hitBeforeStat.Add(h.ObjectId); else hitBeforeStat.Remove(h.ObjectId);
                        }
                    }
                    else if (e is SkillDamageEvent d)
                    {
                        var s = d.Damage;
                        if (s.Mode == 3) hitAt[s.TargetId] = e.Time;
                        foreach (var target in s.Targets) hitAt[target.TargetId] = e.Time;
                        if (s.Projectiles != null) foreach (var target in s.Projectiles) hitAt[target.TargetId] = e.Time;
                        if (s.Mode == 3) Close(s.TargetId, e.Time, ref record, false);
                        foreach (var target in s.Targets) Close(target.TargetId, e.Time, ref record, false);
                        if (s.Projectiles != null) foreach (var target in s.Projectiles) Close(target.TargetId, e.Time, ref record, false);
                    }
                    else if (e is NpcRemovedEvent r)
                    {
                        if (r.Dead) Close(r.ObjectId, e.Time, ref dead, true);
                        else { if (pending.ContainsKey(r.ObjectId) && hitBeforeStat.Contains(r.ObjectId)) removedHitBefore++; Close(r.ObjectId, e.Time, ref removed, true); }
                    }
                }
            }
            none += pending.Count;
        }
        static int Ms(double s) => s == double.MaxValue ? -1 : (int)Math.Round(s * 1000);
        TestContext.Out.WriteLine($"{sniffs.Set}: npc hp 0 stats {zero}: next a damage record {record} (latest {Ms(recordLatest)} ms after), FieldDeadNpc {dead}, " +
            $"FieldRemoveNpc {removed} ({Ms(removedSoonest)} to {Ms(removedLatest)} ms after, a damage record just before the stat {removedHitBefore}, " +
            $"a block other than a position one {removedOtherBlock}), nothing {none}; at the stat's own time {sameTime}");
        Assert.That(zero, Is.GreaterThan(0), "the recordings hold npc deaths");
        Assert.That((zero, record, dead, removed, removedHitBefore, none, sameTime, Ms(recordLatest), Ms(removedSoonest), Ms(removedLatest), removedOtherBlock),
            Is.EqualTo(Expected[sniffs.Set]), "the counts the SetHp note states");
        Assert.That(Ms(recordLatest), Is.LessThan(StatDeathWaitMs), "a retail record came after NpcLayer.StatDeathWait");
        Assert.That(Ms(removedSoonest), Is.GreaterThan(50), "a retail removal came within 50 ms of its stat");
    }
}
