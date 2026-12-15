using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The client's OnStat only fills an npc's bar; its npc dies on the next hit record that finds the hp stat at 0
/// (CNpc::vfunc_33/34/35), on FieldDeadNpc or on the add packet's flag. The census reads, for every npc hp stat of 0 in the
/// retail recordings, what reaches that npc next: a damage record naming it, FieldDeadNpc, FieldRemoveNpc or nothing, and how
/// long after the stat. Nearly all come in the stat's own tick, and every removal but 2 has its damage record just before the
/// stat, so the client takes those npcs away standing: NpcLayer.SetHp's death waits for the end of the frame's packets.
/// Ignored without MS2_SNIFFS.
/// </summary>
[DataFixture]
public class NpcStatDeathCensusTests
{
    /// <summary>The counts the SetHp note states: hp 0 stats; next a record, FieldDeadNpc, FieldRemoveNpc (with the record
    /// just before the stat), nothing; at the stat's own time.</summary>
    static readonly Dictionary<string, (int Zero, int Record, int Dead, int Removed, int RemovedHitBefore, int None, int SameTime)> Expected = new()
    {
        ["kms2"] = (2263, 2102, 0, 159, 157, 2, 2261),
        ["gms2"] = (12971, 10072, 0, 2873, 2873, 26, 12945),
    };

    [Test, GameData]
    public void RetailHpZeroStatsAndWhatKillsTheNpcAfterThem()
    {
        using var sniffs = new RetailNpcSniffs();
        int zero = 0, record = 0, dead = 0, removed = 0, none = 0, sameTime = 0, removedHitBefore = 0;
        double worst = 0;
        foreach (var f in sniffs.Files())
        {
            var t = sniffs.Tracker();
            var pending = new Dictionary<int, double>();   // npc object id -> time of its hp 0 stat
            var hitAt = new Dictionary<int, double>();     // npc object id -> time of the last damage record naming it
            var hitBeforeStat = new HashSet<int>();
            void Close(int id, double time, ref int kind)
            {
                if (!pending.Remove(id, out double at)) return;
                kind++;
                double gap = time - at;
                if (gap <= 0.001) sameTime++;
                if (gap > worst) worst = gap;
            }
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient || !sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is NpcHpEvent h)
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
                        if (s.Mode == 3) Close(s.TargetId, e.Time, ref record);
                        foreach (var target in s.Targets) Close(target.TargetId, e.Time, ref record);
                        if (s.Projectiles != null) foreach (var target in s.Projectiles) Close(target.TargetId, e.Time, ref record);
                    }
                    else if (e is NpcRemovedEvent r)
                    {
                        if (r.Dead) Close(r.ObjectId, e.Time, ref dead);
                        else { if (pending.ContainsKey(r.ObjectId) && hitBeforeStat.Contains(r.ObjectId)) removedHitBefore++; Close(r.ObjectId, e.Time, ref removed); }
                    }
                }
            }
            none += pending.Count;
        }
        TestContext.Out.WriteLine($"{sniffs.Set}: npc hp 0 stats {zero}: next a damage record {record}, FieldDeadNpc {dead}, " +
            $"FieldRemoveNpc {removed} (a damage record just before the stat {removedHitBefore}), nothing {none}; at the stat's own time {sameTime}, longest gap {worst:0.###} s");
        Assert.That(zero, Is.GreaterThan(0), "the recordings hold npc deaths");
        Assert.That((zero, record, dead, removed, removedHitBefore, none, sameTime), Is.EqualTo(Expected[sniffs.Set]), "the counts the SetHp note states");
    }
}
