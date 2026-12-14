using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary><see cref="HitRecordGate.Reached"/>: OnRegionSkillDamage (scenestategame.cpp:7793-7820) returns at a target npc
/// with property tag 0x1d and no collision anchors, so neither it nor the targets after it get a record.</summary>
public class HitRecordGateTests
{
    // 10: a player (no npc, the anchor test is false); 20: a tag 0x1d npc with two anchors; 30: a tag 0x1d npc with none;
    // 40: a player after it; 50: no object of the field
    static bool Anchors(int id, List<Vector3> into)
    {
        if (id is not (20 or 30)) return false;
        into.Clear();
        if (id == 20) { into.Add(new Vector3(1, 2, 3)); into.Add(new Vector3(4, 5, 6)); }
        return true;
    }

    static SkillDamage Packet(int mode, params int[] ids)
    {
        var d = new SkillDamage { Mode = (byte)mode, SkillId = 100, Level = 1 };
        foreach (int id in ids) d.Targets.Add(new HitTarget(id, new[] { new Hit(0, 50) }, default, default));
        return d;
    }

    [Test]
    public void ARegionPacketEndsAtATaggedNpcWithNoAnchors()
    {
        var scratch = new List<Vector3>();
        // the anchorless npc and the player after it get no record
        Assert.That(HitRecordGate.Reached(Packet(5, 10, 20, 30, 40), Anchors, scratch), Is.EqualTo(2));
        Assert.That(HitRecordGate.Reached(Packet(5, 30, 10, 20), Anchors, scratch), Is.EqualTo(0));
        // a tagged npc with anchors, a player and no object never end it
        Assert.That(HitRecordGate.Reached(Packet(5, 10, 20, 50, 40), Anchors, scratch), Is.EqualTo(4));
        // the other modes reach every target: only OnRegionSkillDamage has the test (OnSplashDamage :5730-5755 has none)
        foreach (int mode in new[] { 1, 3, 6 })
            Assert.That(HitRecordGate.Reached(Packet(mode, 10, 20, 30, 40), Anchors, scratch), Is.EqualTo(4), $"mode {mode}");
        // no anchor test: every target
        Assert.That(HitRecordGate.Reached(Packet(5, 10, 30, 40), null, scratch), Is.EqualTo(3));
        Assert.That(HitRecordGate.Reached(Packet(5), Anchors, scratch), Is.EqualTo(0));
    }

    /// <summary>The scratch list left by a tagged npc with anchors does not count for a later untagged target, whose test
    /// returns false without touching it.</summary>
    [Test]
    public void AnUntaggedTargetAfterAnAnchoredNpcDoesNotReadTheOldAnchors()
    {
        var scratch = new List<Vector3>();
        Assert.That(HitRecordGate.Reached(Packet(5, 20, 10, 50), Anchors, scratch), Is.EqualTo(3));
        Assert.That(scratch.Count, Is.EqualTo(2));
    }

    /// <summary>The early return comes before FUN_14146bc80 (scenestategame.cpp:7820), so the record consumers of vfunc_35
    /// stop there too: no NotifyDamagedMyPC (MyPC::vfunc_113), no meter record (PCBase::vfunc_113, pc.cpp:1086 and
    /// npcactorandvibrate.cpp:2001) and no taming miss (OnSplashDamageRecord / FUN_141671c20, npcactorandvibrate.cpp:1960-1963)
    /// for the anchorless npc or the own player after it; the player before it keeps all three.</summary>
    [Test]
    public void TheRecordConsumersStopAtTheAnchorlessNpc()
    {
        // region 900's skill: 100 level 2, an attack with no damage of main type 0x12 (DamageNumbersTests.Damage)
        var hits = new[] { new Hit(2, -20) };
        var d = new SkillDamage { Mode = 5, OwnerId = 77, RegionId = 900 };
        foreach (int id in new[] { 10, 30, 40 }) d.Targets.Add(new HitTarget(id, hits, default, default));
        int reached = HitRecordGate.Reached(d, Anchors, new List<Vector3>());
        Assert.That(reached, Is.EqualTo(1));

        Assert.That(MasteryEvents.SelfRecords(d, 40, _ => true, _ => true, id => id == 900, reached), Is.Empty,
            "the own player after the anchorless npc gets no NotifyDamagedMyPC");
        Assert.That(MasteryEvents.SelfRecords(d, 10, _ => true, _ => true, id => id == 900, reached), Is.EqualTo(new long[] { -20 }),
            "the target before it does");

        Assert.That(Ms2.Net.Packets.BattleRecordManager.DamageRecords(d, _ => true, _ => true, id => id == 900, reached),
            Is.EqualTo(new[] { (77, 10, hits) }), "only the target before it reaches the meters");

        var into = new List<int>();
        DamageNumbers.TamingMisses(d, DamageNumbersTests.Damage, skill => skill == 100 ? 0x12 : 0, _ => true, into,
            rid => rid == 900 ? (100, (short)2) : null, reached);
        Assert.That(into, Is.EqualTo(new[] { 10 }), "one taming miss, on the target before it");
    }
}
