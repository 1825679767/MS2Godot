using System;
using System.IO;
using System.Linq;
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
/// recorded (NpcLayer.CastRecorded), so the held-cast update is never reached by an npc. Ignored without MS2_SNIFFS.
/// </summary>
public class NpcSkillSyncCensusTests
{
    [TestCase("kms2"), TestCase("gms2")]
    public void RetailNeverSendsAnNpcSkillSync(string set)
    {
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        string dir = Path.Combine(root, set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {set}-sniffs folder");
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int files = 0, npcUse = 0, npcSync = 0, pcSync = 0, rawSync = 0;
        foreach (var path in Directory.GetFiles(dir, "*.msb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            MsbFile f;
            try { f = MsbFile.Read(path); } catch (Exception) { continue; }
            if (set == "kms2" && f.Build < 2520) continue;
            files++;
            var t = new FieldTracker { Profile = profile };
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                if (profile.TryInbound(p.Opcode, out var op) && op == Inbound.SkillSync) rawSync++;
                try { t.Inbound(new RawPacket(p.Opcode, p.Data)); } catch (Exception) { continue; }
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is SkillUsedEvent u && t.NpcIdOf(u.Use.ActorId) != 0) npcUse++;
                    else if (e is SkillSyncedEvent s)
                    {
                        if (t.NpcIdOf(s.Sync.ActorId) != 0) npcSync++;
                        else pcSync++;
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"{set}: {files} sniffs, npc SkillUse {npcUse}, SkillSync packets {rawSync}: npc {npcSync}, player {pcSync}");
        Assert.That(npcUse, Is.GreaterThan(0), "the sniffs hold npc casts");
        Assert.That(npcSync + pcSync, Is.EqualTo(rawSync), "every SkillSync packet read");
        Assert.That(npcSync, Is.Zero, "an npc SkillSync in retail");
    }
}
