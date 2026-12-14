using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// StateWalkNPC's rate pair (<see cref="NpcWalkRate"/>, statewalk.cpp:441-469): the entry keeps 1 and 1, each tick plays the current
/// sequence again at 1 when the npc's move-speed rate or scale rate is not the kept pair.
/// </summary>
public class NpcWalkRateTests
{
    [Test]
    public void TheFirstWalkTickPlaysTheSequenceAgainAtOne()
    {
        var w = NpcWalkRate.Enter();
        float move = MoveSpeedRate.Pc(0);   // an npc without a movement speed stat
        Assert.That(move, Is.EqualTo(0.07f));
        Assert.That(w.Tick(move, 1f), Is.True, "the entry's 1, 1 against 0.07, 1");
        Assert.That(w.Tick(move, 1f), Is.False, "kept");
        Assert.That(NpcWalkRate.ReplaySpeed, Is.EqualTo(1f));
    }

    [Test]
    public void AScaleChangeWhileWalkingPlaysItAgain()
    {
        var w = NpcWalkRate.Enter();
        float move = MoveSpeedRate.Pc(0);
        w.Tick(move, 1f);
        Assert.That(w.Tick(move, 0.75f), Is.True, "a scale buff on (ScaleRate 0.75 at 1.5 times the model scale)");
        Assert.That(w.Tick(move, 0.75f), Is.False);
        Assert.That(w.Tick(move, 1f), Is.True, "and off");
        Assert.That(w.Tick(MoveSpeedRate.Pc(120), 1f), Is.True, "a movement speed stat");
    }

    [Test]
    public void AnNpcWithItsMoveRateAtOneAndNoScaleBuffDoesNotReplay()
    {
        var w = NpcWalkRate.Enter();
        Assert.That(w.Tick(MoveSpeedRate.Pc(100), 1f), Is.False);
    }

    [Test]
    public void OnlyAnEntryFromAnotherStateSetsThePairAnew()
    {
        Assert.That(NpcWalkRate.Enters(1, 2), Is.True);
        Assert.That(NpcWalkRate.Enters(0x10, 2), Is.True);
        Assert.That(NpcWalkRate.Enters(2, 2), Is.False, "State::vfunc_25 keeps the state");
        Assert.That(NpcWalkRate.Enters(2, 1), Is.False);
    }

    /// <summary>The retail npc blocks: how often an npc enters the walk state (each entry plays its sequence again at 1), and the
    /// npc Stat packets of the movement speed stat (none: every npc's move-speed rate is calc_msiR(0)). Ignored without MS2_SNIFFS.</summary>
    [TestCase("kms2"), TestCase("gms2")]
    public void RetailNpcsEnterTheWalkStateWithoutAMoveSpeedStat(string set)
    {
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        string dir = Path.Combine(root, set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {set}-sniffs folder");
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int files = 0, blocks = 0, entries = 0, moveStats = 0, addMoveStats = 0;
        foreach (var path in Directory.GetFiles(dir, "*.msb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            MsbFile f;
            try { f = MsbFile.Read(path); } catch (Exception) { continue; }
            if (set == "kms2" && f.Build < 2520) continue;
            files++;
            var t = new FieldTracker { Profile = profile };
            var state = new Dictionary<int, (byte State, ushort Serial)>();
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                try { t.Inbound(new RawPacket(p.Opcode, p.Data)); } catch (Exception) { continue; }
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is NpcAddedEvent a) { state[a.Npc.ObjectId] = (1, 0); if (a.Npc.OneStat == MoveSpeedRate.MovementSpeedStat) addMoveStats++; }
                    else if (e is NpcMoveSpeedEvent) moveStats++;
                    else if (e is NpcMovedEvent m && state.TryGetValue(m.Sync.ObjectId, out var s) && m.Sync.Serial != s.Serial)
                    {
                        blocks++;
                        if (NpcWalkRate.Enters(s.State, m.Sync.State)) entries++;
                        state[m.Sync.ObjectId] = (m.Sync.State == 0 ? s.State : m.Sync.State, m.Sync.Serial);
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"{set}: {files} sniffs, {blocks} npc blocks with a new serial, {entries} walk entries, movement speed stats: {moveStats} Stat, {addMoveStats} FieldAddNpc");
        Assert.That(entries, Is.GreaterThan(0), "npcs enter the walk state");
        Assert.That(moveStats + addMoveStats, Is.Zero, "an npc movement speed stat in retail");
    }
}
