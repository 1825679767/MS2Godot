using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// StateSummonExpire (0x31, a CPet state: unit_140b0f4c0_petactor.cpp:225-227) is entered only from a pet's sync block of that
/// state. The retail sniffs: how many pet blocks of each state with a new serial, and none of 0x31. Ignored without MS2_SNIFFS.
/// </summary>
public class PetExpireStateCensusTests
{
    [TestCase("kms2"), TestCase("gms2")]
    public void RetailNeverSendsAPetExpireBlock(string set)
    {
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        string dir = Path.Combine(root, set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {set}-sniffs folder");
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int files = 0, pets = 0, petFiles = 0;
        var states = new SortedDictionary<byte, int>();
        foreach (var path in Directory.GetFiles(dir, "*.msb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            MsbFile f;
            try { f = MsbFile.Read(path); } catch (Exception) { continue; }
            if (set == "kms2" && f.Build < 2520) continue;
            files++;
            var t = new FieldTracker { Profile = profile };
            var serial = new Dictionary<int, ushort>();
            bool any = false;
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                try { t.Inbound(new RawPacket(p.Opcode, p.Data)); } catch (Exception) { continue; }
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is NpcAddedEvent a) { if (a.Pet != null) { serial[a.Npc.ObjectId] = 0; pets++; any = true; } else serial.Remove(a.Npc.ObjectId); }
                    else if (e is NpcMovedEvent m && serial.TryGetValue(m.Sync.ObjectId, out var s) && m.Sync.Serial != s)
                    {
                        serial[m.Sync.ObjectId] = m.Sync.Serial;
                        states[m.Sync.State] = states.GetValueOrDefault(m.Sync.State) + 1;
                    }
                }
            }
            if (any) petFiles++;
        }
        TestContext.Out.WriteLine($"{set}: {files} sniffs, {petFiles} with pets, {pets} FieldAddPet; pet block states: " +
            string.Join(", ", states.Select(kv => $"0x{kv.Key:x}={kv.Value}")));
        Assert.That(states.Values.Sum(), Is.GreaterThan(0), "the sniffs hold pet blocks");
        Assert.That(states.GetValueOrDefault((byte)0x31), Is.Zero, "a pet block of StateSummonExpire in retail");
    }
}
