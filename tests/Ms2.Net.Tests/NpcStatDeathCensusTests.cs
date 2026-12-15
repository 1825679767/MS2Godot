using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The client's OnStat only fills an npc's bar; its npc dies (CNpc::vfunc_125) on a hit record that finds the hp stat at 0
/// (CNpc::vfunc_33/34/35), on FieldDeadNpc or on the add packet's flag, and never on the stat. The census reads, for every
/// npc hp stat of 0 in the retail recordings that lands on a living npc, what reaches that npc next: a damage record naming
/// it, FieldDeadNpc, FieldRemoveNpc or nothing. Stats on an npc the client already killed (a corpse the server still sends
/// stats for) are counted apart and left out. Every living one is followed by its record but for a few KMS2 ones that a
/// FieldRemoveNpc takes away, with nothing but position blocks (state 0, sequence -1) for the npc in between: the client
/// keeps those standing until the removal, as NpcLayer.SetHp does. Ignored without MS2_SNIFFS.
/// </summary>
[DataFixture]
public class NpcStatDeathCensusTests
{
    /// <summary>The counts the SetHp note states: hp 0 stats; of them on an npc the client already killed; of the rest,
    /// next a damage record, FieldDeadNpc, FieldRemoveNpc, nothing; the removals with a block other than a position one in
    /// between.</summary>
    static readonly Dictionary<string, (int Zero, int OnCorpse, int Record, int Dead, int Removed, int None, int RemovedOtherBlock)> Expected = new()
    {
        ["kms2"] = (2330, 228, 2097, 0, 5, 0, 0),
        ["gms2"] = (13426, 3365, 10061, 0, 0, 0, 0),
    };

    [Test, GameData]
    public void RetailHpZeroStatsAndWhatKillsTheNpcAfterThem()
    {
        using var sniffs = new RetailNpcSniffs();
        int zero = 0, onCorpse = 0, record = 0, dead = 0, removed = 0, none = 0, removedOtherBlock = 0;
        foreach (var f in sniffs.Files())
        {
            var t = sniffs.Tracker();
            var pending = new HashSet<int>();     // living npcs an hp 0 stat came for, nothing reached yet
            var otherBlock = new HashSet<int>();  // pending npcs a block other than a position one came for
            var clientDead = new HashSet<int>();  // npcs the client already killed: the add packet's flag, FieldDeadNpc, a hit at hp 0
            var hpZero = new HashSet<int>();      // npcs whose hp stat is at 0
            void Close(int id, ref int kind, bool removal)
            {
                if (!pending.Remove(id)) return;
                kind++;
                if (removal && otherBlock.Contains(id)) removedOtherBlock++;
                otherBlock.Remove(id);
            }
            void Hit(int id)
            {
                Close(id, ref record, false);
                if (hpZero.Contains(id)) clientDead.Add(id);
            }
            long t0 = f.Packets.Count > 0 ? f.Packets[0].Ticks : 0;
            foreach (var p in f.Packets)
            {
                t.Time = (p.Ticks - t0) / 1e7;
                if (!p.ServerToClient || !sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is FieldEnterEvent) { none += pending.Count; pending.Clear(); otherBlock.Clear(); clientDead.Clear(); hpZero.Clear(); }
                    else if (e is NpcAddedEvent a)
                    {
                        int id = a.Npc.ObjectId;
                        if (pending.Remove(id)) none++;
                        otherBlock.Remove(id);
                        if (a.Npc.Hidden) clientDead.Add(id); else clientDead.Remove(id);
                        if (a.Npc.Stats[0].Health > 0 && a.Npc.Stats[2].Health <= 0) hpZero.Add(id); else hpZero.Remove(id);
                    }
                    else if (e is NpcMovedEvent m)
                    {
                        if (pending.Contains(m.Sync.ObjectId) && (m.Sync.State != 0 || m.Sync.Sequence != -1)) otherBlock.Add(m.Sync.ObjectId);
                    }
                    else if (e is NpcHpEvent h)
                    {
                        if (h.Max <= 0) continue;
                        if (h.Current > 0) { hpZero.Remove(h.ObjectId); continue; }
                        hpZero.Add(h.ObjectId);
                        if (pending.Contains(h.ObjectId)) continue;
                        zero++;
                        if (clientDead.Contains(h.ObjectId)) onCorpse++; else pending.Add(h.ObjectId);
                    }
                    else if (e is SkillDamageEvent d)
                    {
                        var s = d.Damage;
                        if (s.Mode == 3) Hit(s.TargetId);
                        foreach (var target in s.Targets) Hit(target.TargetId);
                        if (s.Projectiles != null) foreach (var target in s.Projectiles) Hit(target.TargetId);
                    }
                    else if (e is NpcRemovedEvent r)
                    {
                        if (r.Dead) { Close(r.ObjectId, ref dead, true); clientDead.Add(r.ObjectId); }
                        else { Close(r.ObjectId, ref removed, true); clientDead.Remove(r.ObjectId); hpZero.Remove(r.ObjectId); }
                    }
                }
            }
            none += pending.Count;
        }
        TestContext.Out.WriteLine($"{sniffs.Set}: npc hp 0 stats {zero}, on an npc the client already killed {onCorpse}; of the rest next a damage record {record}, " +
            $"FieldDeadNpc {dead}, FieldRemoveNpc {removed} (a block other than a position one {removedOtherBlock}), nothing {none}");
        Assert.That(zero - onCorpse, Is.GreaterThan(0), "the recordings hold npc deaths");
        Assert.That((zero, onCorpse, record, dead, removed, none, removedOtherBlock), Is.EqualTo(Expected[sniffs.Set]), "the counts the SetHp note states");
    }
}
