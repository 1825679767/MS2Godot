using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A hit npc with property tag 0x11 (fixed_big_monster): FUN_14145e1a0's attach branch (magicdata.cpp:866-905) aims from the
/// packet's point, and FUN_14171cdf0 keeps the aimed point as the record's m_kPos (scenestategame.cpp:5645), the point its damage
/// number appears at. Client space, z up.
/// </summary>
public class FixedBigMonsterHitTests
{
    const int OwnerId = 5, BigId = 9, PlainId = 10;
    static readonly Func<int> RandMax = () => 32767;   // FUN_14109ace0 = 1: the height times 1.2

    // the owner (a PC) at the origin facing rot 0 (forward (0, -1, 0)), extent z 75; an npc with the tag and one without
    static readonly Dictionary<int, DamageHitObject> Field = new()
    {
        [OwnerId] = new DamageHitObject(Vector3.Zero, 0f, new Vector3(0, 0, 75), 3),
        [BigId] = new DamageHitObject(new Vector3(100, 0, 0), 0f, new Vector3(0, 0, 50), 6, FixedBig: true),
        [PlainId] = new DamageHitObject(new Vector3(100, 0, 0), 0f, new Vector3(0, 0, 50), 5),
    };
    static bool Find(int id, out DamageHitObject o) => Field.TryGetValue(id, out o);

    static SkillDamage Packet(params int[] targets)
    {
        var d = new SkillDamage { Mode = 1, OwnerId = OwnerId, Position = new Vector3S(10, 20, 30), DirectionShort = new Vector3S(1, 0, 0),
            SkillId = 100, Level = 1 };
        foreach (var t in targets) d.Targets.Add(new HitTarget(t, new[] { new Hit(0, 100) }, d.Position, default));
        return d;
    }

    [Test]
    public void TheAttachBranchStartsAtThePacketsPointAndGoesUpAndAlongTheOwnersForward()
    {
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(Field[BigId], true, Field[OwnerId], 3, 0f, RandMax, ref pos, ref dir);
        // the owner's extent z 75 times 1.2 above the packet's point, then 100 along its forward (0, -1, 0)
        Assert.That(dir, Is.EqualTo(new Vector3(0, -1, 0)));
        Assert.That(pos.X, Is.EqualTo(10f).Within(1e-3f));
        Assert.That(pos.Y, Is.EqualTo(-80f).Within(1e-3f));
        Assert.That(pos.Z, Is.EqualTo(120f).Within(1e-3f));
        pos = new Vector3(10, 20, 30);
        DamageHitEffects.Aim(Field[BigId], true, Field[OwnerId], 3, 0f, () => 0, ref pos, ref dir);
        Assert.That(pos.Z, Is.EqualTo(30f + 75f * 0.8f).Within(1e-3f), "rand 0 is -1: the height times 0.8");
    }

    [Test]
    public void TheAttachBranchWithoutAnOwnerKeepsThePacketsPointAndDirection()
    {
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(Field[BigId], false, default, 3, 0f, RandMax, ref pos, ref dir);
        Assert.That((pos, dir), Is.EqualTo((new Vector3(10, 20, 30), new Vector3(1, 0, 0))));
    }

    [Test]
    public void AnNpcWithoutTheTagAimsFromItsOwnPosition()
    {
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(Field[PlainId], true, Field[OwnerId], 3, 0f, RandMax, ref pos, ref dir);
        Assert.That(pos, Is.EqualTo(new Vector3(100, 0, 60)).Using<Vector3>((a, b) => Vector3.Distance(a, b) < 1e-3f ? 0 : 1));
    }

    [Test]
    public void OnlyTheTaggedTargetsHitPointIsKept()
    {
        var points = new Dictionary<int, Vector3>();
        var into = new List<DamageHitEffect>();
        var attack = new SkillAttackDamage { EffectHit = "Hit.xml", EffectRemain = "" };
        DamageHitEffects.Records(Packet(BigId, PlainId), attack, false, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, into,
            default, points);
        Assert.That(points.Keys, Is.EquivalentTo(new[] { BigId }));
        Assert.That(points[BigId].Y, Is.EqualTo(-80f).Within(1e-3f));
        Assert.That(into[0].At, Is.EqualTo(points[BigId]), "the effect plays at the same aimed point");
        points.Clear();
        DamageHitEffects.Records(Packet(BigId), attack, true, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, into, default, points);
        Assert.That(points[BigId], Is.EqualTo(new Vector3(10, 20, 30)), "an arrow record keeps the packet's point");
    }

    [Test]
    public void TheNumbersCarryTheKeptPointAndOtherTargetsHaveNone()
    {
        var points = new Dictionary<int, Vector3> { [BigId] = new Vector3(10, -80, 120) };
        var list = new List<DamageNumber>();
        DamageNumbers.Records(Packet(BigId, PlainId), list, null, DamageNumbersTests.Damage, hitPoints: points);
        Assert.That(list, Is.EqualTo(new[]
        {
            new DamageNumber(BigId, 100, 0, OwnerId, new Vector3(10, -80, 120)), new DamageNumber(PlainId, 100, 0, OwnerId),
        }));
    }

    /// <summary>The trace (GameObject::vfunc_38 on the target's model) the aim calls: each call's id, direction, point and
    /// range, and the point it returns.</summary>
    sealed class Traces
    {
        public readonly List<(int Id, Vector3 Dir, Vector3 Pos, float Range)> Calls = new();
        public Func<Vector3, Vector3> Result = p => p;
        public Vector3 Trace(int id, Vector3 dir, Vector3 pos, float range)
        {
            Calls.Add((id, dir, pos, range));
            return Result(pos);
        }
    }

    [Test]
    public void AFixedBigTraceHitIsThePointWithNoStepAlong()
    {
        var tr = new Traces { Result = p => p + new Vector3(0, -40, 0) };
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(BigId, Field[BigId], true, Field[OwnerId], 3, 0f, RandMax, tr.Trace, ref pos, ref dir);
        // traced from the raised packet point along the owner's forward with range 0: the hit itself, not 100 further
        Assert.That(tr.Calls, Has.Count.EqualTo(1));
        Assert.That(tr.Calls[0].Id, Is.EqualTo(BigId));
        Assert.That(tr.Calls[0].Range, Is.EqualTo(0f));
        Assert.That(tr.Calls[0].Dir, Is.EqualTo(new Vector3(0, -1, 0)));
        Assert.That(Vector3.Distance(tr.Calls[0].Pos, new Vector3(10, 20, 120)), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(pos, new Vector3(10, -20, 120)), Is.LessThan(1e-3f));
    }

    [Test]
    public void AFixedBigTraceMissStepsAHundredAlong()
    {
        var tr = new Traces();
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(BigId, Field[BigId], true, Field[OwnerId], 3, 0f, RandMax, tr.Trace, ref pos, ref dir);
        Assert.That(tr.Calls, Has.Count.EqualTo(1));
        Assert.That(Vector3.Distance(pos, new Vector3(10, -80, 120)), Is.LessThan(1e-3f), "a miss returns the start: 100 along");
    }

    [Test]
    public void ATargetsTraceRunsFromItsBodyHeightWithRange2000AndGivesThePoint()
    {
        var tr = new Traces { Result = p => p + new Vector3(-30, 0, 0) };
        var pos = new Vector3(10, 20, 30);
        var dir = new Vector3(1, 0, 0);
        DamageHitEffects.Aim(PlainId, Field[PlainId], true, Field[OwnerId], 3, 0f, RandMax, tr.Trace, ref pos, ref dir);
        // the height min(50, 75) times 1.2 over the target, along the owner's forward (0, -1, 0)
        Assert.That(tr.Calls, Has.Count.EqualTo(1));
        Assert.That(tr.Calls[0].Id, Is.EqualTo(PlainId));
        Assert.That(tr.Calls[0].Range, Is.EqualTo(2000f));
        Assert.That(tr.Calls[0].Dir, Is.EqualTo(new Vector3(0, -1, 0)));
        Assert.That(Vector3.Distance(tr.Calls[0].Pos, new Vector3(100, 0, 60)), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(pos, new Vector3(70, 0, 60)), Is.LessThan(1e-3f));
    }

    [Test]
    public void WithoutAnOwnerNoTraceRuns()
    {
        var tr = new Traces { Result = p => p + new Vector3(-30, 0, 0) };
        foreach (int id in new[] { BigId, PlainId })
        {
            var pos = new Vector3(10, 20, 30);
            var dir = new Vector3(1, 0, 0);
            DamageHitEffects.Aim(id, Field[id], false, default, 3, 0f, RandMax, tr.Trace, ref pos, ref dir);
        }
        Assert.That(tr.Calls, Is.Empty);
    }

    [Test]
    public void TheRecordsTakeTheTracedPoint()
    {
        var tr = new Traces { Result = p => p + new Vector3(-30, 0, 0) };
        var into = new List<DamageHitEffect>();
        var attack = new SkillAttackDamage { EffectHit = "Hit.xml", EffectRemain = "" };
        DamageHitEffects.Records(Packet(PlainId), attack, false, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, into, default, null,
            trace: tr.Trace);
        Assert.That(tr.Calls, Has.Count.EqualTo(1));
        Assert.That(into.Exists(e => e.ActorId == 0 && Vector3.Distance(e.At, new Vector3(70, 0, 60)) < 1e-3f),
            $"no effect at the traced point: {string.Join(", ", into.Select(e => e.At))}");
    }
}
