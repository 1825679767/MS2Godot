using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// OnSkillSync (@0x141718150, scenestategame.cpp:3361-3406) has a branch for the cast record the actor holds in its skill
/// state (same uid and motion, state 0x10): the record rotation, vfunc_22(move) and StateSkill::FUN_1417ec630(A, B). For an
/// npc that branch needs an npc SkillSync, which retail never sends: every retail sniff carries npc SkillUse packets but no
/// SkillSync for an npc: the KMS2 ones only for players, the GMS2 ones none at all (the servers too send it only from a
/// player's own skill packet). A sync of
/// another cast than the held one starts it as SkillUse does, and the npc cast path already plays nothing for a cast it has
/// recorded (NpcLayer.CastRecorded), so the held-cast update is never reached by an npc. The census reads the data set's npc
/// rows (<see cref="RetailNpcSniffs"/>), so the bosses' casts count and a sync of an actor the field does not hold fails it.
/// Ignored without MS2_SNIFFS.
/// </summary>
[DataFixture]
public class NpcSkillSyncCensusTests
{
    [Test, GameData]
    public void RetailNeverSendsAnNpcSkillSync()
    {
        using var sniffs = new RetailNpcSniffs();
        int files = 0, npcUse = 0, bossUse = 0, npcSync = 0, pcSync = 0, unknownSync = 0, rawSync = 0;
        foreach (var f in sniffs.Files())
        {
            files++;
            var t = sniffs.Tracker();
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                if (sniffs.Profile.TryInbound(p.Opcode, out var op) && op == Inbound.SkillSync) rawSync++;
                if (!sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is SkillUsedEvent u && t.NpcIdOf(u.Use.ActorId) is var useNpc && useNpc != 0)
                    {
                        npcUse++;
                        if (sniffs.IsBoss(useNpc)) bossUse++;
                    }
                    else if (e is SkillSyncedEvent s)
                    {
                        if (t.NpcIdOf(s.Sync.ActorId) != 0) npcSync++;
                        else if (t.HasActor(s.Sync.ActorId)) pcSync++;
                        else unknownSync++;
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"{sniffs.Set}: {files} sniffs, {sniffs.AddNpcFail} FieldAddNpc unread, npc SkillUse {npcUse} ({bossUse} boss), " +
            $"SkillSync packets {rawSync}: npc {npcSync}, player {pcSync}, unknown actor {unknownSync}");
        Assert.That(sniffs.AddNpcFail, Is.Zero, "FieldAddNpc packets that did not read");
        Assert.That(npcUse, Is.GreaterThan(0), "the sniffs hold npc casts");
        Assert.That(bossUse, Is.GreaterThan(0), "the sniffs hold boss casts");
        Assert.That(npcSync + pcSync + unknownSync, Is.EqualTo(rawSync), "every SkillSync packet read");
        Assert.That(unknownSync, Is.Zero, "a SkillSync of an actor the field does not hold");
        Assert.That(npcSync, Is.Zero, "an npc SkillSync in retail");
    }
}
