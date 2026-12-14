using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// NpcLayer.BeginCast takes a cast rotation of exactly zero as "unset" and snaps to the npc's latest sync yaw instead of turning
/// it to yaw 0. The census backs that with the retail recordings: an npc SkillUse whose rotation z is 0 while the npc's previous
/// yaw (its FieldAddNpc rotation or its latest sync block's) is more than 1 degree off 0 is rare, so retail sends the real yaw
/// and a zero there is a server that left it unset. It reads the data set's npc rows (<see cref="RetailNpcSniffs"/>), so the
/// bosses' casts count. Ignored without MS2_SNIFFS.
/// </summary>
[DataFixture]
public class NpcCastRotationCensusTests
{
    /// <summary>The counts the BeginCast note states: npc SkillUse packets and the zero ones whose previous yaw was off 0.</summary>
    static readonly Dictionary<string, (int Casts, int ZeroOff)> Expected = new()
    {
        ["kms2"] = (10748, 1),
        ["gms2"] = (65562, 24),
    };

    [Test, GameData]
    public void RetailZeroCastRotationsKeepTheSyncYaw()
    {
        using var sniffs = new RetailNpcSniffs();
        int npcUse = 0, zero = 0, zeroOff = 0;
        foreach (var f in sniffs.Files())
        {
            var t = sniffs.Tracker();
            var yaw = new Dictionary<int, float>();
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient || !sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is NpcAddedEvent a) yaw[a.Npc.ObjectId] = a.Npc.Rotation.Z;
                    else if (e is NpcMovedEvent m) yaw[m.Sync.ObjectId] = m.Sync.RotationZ;
                    else if (e is SkillUsedEvent u && t.NpcIdOf(u.Use.ActorId) != 0)
                    {
                        npcUse++;
                        if (u.Use.Rotation.Z != 0f) continue;
                        zero++;
                        if (yaw.TryGetValue(u.Use.ActorId, out var y) && OffZero(y) > 1f) zeroOff++;
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"{sniffs.Set}: {sniffs.AddNpcFail} FieldAddNpc unread, npc SkillUse {npcUse}, rotation z 0 {zero}, " +
            $"of those with the previous yaw more than 1 degree off 0 {zeroOff}");
        Assert.That(sniffs.AddNpcFail, Is.Zero, "FieldAddNpc packets that did not read");
        Assert.That(npcUse, Is.GreaterThan(0), "the sniffs hold npc casts");
        Assert.That(zeroOff * 100, Is.LessThan(npcUse), "zero casts that would turn an npc off its yaw: under 1 in 100");
        Assert.That((npcUse, zeroOff), Is.EqualTo(Expected[sniffs.Set]), "the counts the BeginCast note states");
    }

    /// <summary>The distance of a yaw in degrees from 0, wrapped to 0..180.</summary>
    static float OffZero(float deg)
    {
        float d = deg % 360f;
        if (d < 0f) d += 360f;
        return d > 180f ? 360f - d : d;
    }
}
