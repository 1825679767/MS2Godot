using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// "Instant hit feedback": the ring of own hits whose feedback played at the local hit check (<see cref="PredictedHits"/>),
/// the spark played then (<see cref="DamageHitEffects.Predicted"/>) and the reply's records with those targets marked
/// (<see cref="DamageHitEffects.Records"/>'s played mask), which play nothing a second time. Client space: z up.
/// </summary>
public class PredictedHitsTests
{
    const int Self = 3, Mob = 9, Big = 10, Other = 11;
    const long Serial = 7001;
    static readonly Func<int> RandMax = () => 32767;

    static readonly Dictionary<int, DamageHitObject> Field = new()
    {
        [Self] = new DamageHitObject(new Vector3(0, 300, 0), 0f, new Vector3(0, 0, 75), 1),
        [Mob] = new DamageHitObject(new Vector3(100, 0, 0), 0f, new Vector3(0, 0, 50), 5),
        [Big] = new DamageHitObject(new Vector3(-100, 0, 0), 0f, new Vector3(0, 0, 50), 6, FixedBig: true),
        [Other] = new DamageHitObject(new Vector3(0, -100, 0), 0f, new Vector3(0, 0, 50), 5),
    };
    static bool Find(int id, out DamageHitObject o) => Field.TryGetValue(id, out o);

    static SkillAttackDamage Attack() => new() { EffectHit = "Hit.xml", EffectRemain = "Remain.xml", Rate = 1f };

    // the reply the server writes for a hit send: its serial as the cast uid, its start as the position, its rotation as the direction
    static readonly Vector3 Start = new(10.6f, 20.2f, 30.9f), Rotation = new(0, 0, 90.4f);
    static SkillDamage Reply(byte attack, params int[] targets)
    {
        var d = new SkillDamage { Mode = 1, OwnerId = Self, CastUid = Serial, AttackPoint = attack,
            Position = new Vector3S(10, 20, 30), DirectionShort = new Vector3S(0, 0, 90) };
        foreach (var t in targets) d.Targets.Add(new HitTarget(t, new[] { new Hit(0, 100) }, d.Position, default));
        return d;
    }

    static List<DamageHitEffect> Records(SkillDamage d, HitEffectThrottle t, uint now, ulong played = 0, Dictionary<int, Vector3> points = null)
    {
        var into = new List<DamageHitEffect>();
        DamageHitEffects.Records(d, Attack(), false, 3, 0f, Find, t, now, RandMax, into, hitPoints: points, played: played);
        return into;
    }

    // ---- the ring ---------------------------------------------------------------------------------------------------

    [Test]
    public void AReplyFindsItsKeyOnceAndOnlyItsOwn()
    {
        var r = new PredictedHits();
        r.Add(Serial, 0, Mob, 1000);
        Assert.That(r.Take(Serial + 1, 0, Mob, 1010), Is.False, "another hit send's serial");
        Assert.That(r.Take(Serial, 1, Mob, 1010), Is.False, "another attack point of the same send");
        Assert.That(r.Take(Serial, 0, Other, 1010), Is.False, "another target");
        Assert.That(r.Pending(1010), Is.EqualTo(1));
        Assert.That(r.Take(Serial, 0, Mob, 1010), Is.True);
        Assert.That(r.Take(Serial, 0, Mob, 1020), Is.False, "used up: a second reply for the key plays as usual");
        Assert.That(r.Pending(1020), Is.Zero);
    }

    [Test]
    public void AnUnrepliedKeyExpires()
    {
        var r = new PredictedHits();
        r.Add(Serial, 0, Mob, 1000);
        Assert.That(r.Pending(1000 + PredictedHits.TtlMs), Is.EqualTo(1), "live up to the ttl");
        Assert.That(r.Pending(1001 + PredictedHits.TtlMs), Is.Zero);
        Assert.That(r.Take(Serial, 0, Mob, 1001 + PredictedHits.TtlMs), Is.False, "a reply after the ttl plays its own feedback");
    }

    [Test]
    public void AKeyLivesAcrossTheTickWrap()
    {
        var r = new PredictedHits();
        r.Add(Serial, 0, Mob, uint.MaxValue - 10);
        Assert.That(r.Take(Serial, 0, Mob, 50), Is.True, "61 ms later across the 32 bit wrap");
    }

    [Test]
    public void TheRingWrapsOverTheOldest()
    {
        var r = new PredictedHits();
        for (int i = 0; i <= PredictedHits.Capacity; i++) r.Add(Serial + i, 0, Mob, 1000);
        Assert.That(r.Pending(1000), Is.EqualTo(PredictedHits.Capacity));
        Assert.That(r.Take(Serial, 0, Mob, 1000), Is.False, "the oldest gave way");
        for (int i = 1; i <= PredictedHits.Capacity; i++) Assert.That(r.Take(Serial + i, 0, Mob, 1000), Is.True, $"entry {i}");
        r.Add(Serial, 0, Mob, 1000);
        r.Clear();
        Assert.That(r.Pending(1000), Is.Zero);
    }

    [Test]
    public void TheRingIsEmptyOnlyWithNoLiveEntry()
    {
        // the reply reads no clock and scans nothing while it is empty (the option off), so it must not read empty with a
        // live entry, nor stay non-empty once every entry is gone
        var r = new PredictedHits();
        Assert.That(r.IsEmpty, Is.True);
        r.Add(Serial, 0, Mob, 1000);
        r.Add(Serial, 1, Mob, 1000);
        Assert.That(r.IsEmpty, Is.False);
        Assert.That(r.Take(Serial, 0, Mob, 1010), Is.True);
        Assert.That(r.IsEmpty, Is.False, "one still in flight");
        Assert.That(r.Take(Serial, 1, Mob, 1020), Is.True);
        Assert.That(r.IsEmpty, Is.True, "both taken");
        r.Add(Serial, 0, Mob, 1000);
        Assert.That(r.Take(Serial + 9, 0, Mob, 1001 + PredictedHits.TtlMs), Is.False);
        Assert.That(r.IsEmpty, Is.True, "the expired entry dropped on the way");
        for (int i = 0; i < PredictedHits.Capacity * 2; i++) r.Add(Serial + i, 0, Mob, 5000);
        for (int i = PredictedHits.Capacity; i < PredictedHits.Capacity * 2; i++) Assert.That(r.Take(Serial + i, 0, Mob, 5000), Is.True);
        Assert.That(r.IsEmpty, Is.True, "overwritten slots counted once");
        r.Add(Serial, 0, Mob, 5000);
        r.Clear();
        Assert.That(r.IsEmpty, Is.True, "cleared");
    }

    [Test]
    public void AnAttackWithoutDamageIsNotPredicted()
    {
        // the reply plays no record, flash or shake for a debuff, pull or taunt (HasDamage), so the hit check plays none either
        Assert.That(PredictedHits.Predicts(Attack()), Is.True);
        Assert.That(PredictedHits.Predicts(SkillAttackDamage.None), Is.False);
        Assert.That(PredictedHits.Predicts(null), Is.False);
        var noDamage = new SkillAttackDamage { EffectHit = "Hit.xml", EffectRemain = "Remain.xml" };
        var into = new List<DamageHitEffect>();
        Assert.That(DamageHitEffects.Predicted(Self, Mob, Start, Rotation, noDamage, false, 3, 0f, Find, new HitEffectThrottle(), 5000,
            RandMax, into), Is.Zero);
        Assert.That(into, Is.Empty);
    }

    [Test]
    public void AMarkedRecordAimsAgainOnlyForAFixedBigNumberPoint()
    {
        // the aim's rand draws and model pick ran at the hit check; a played record repeats them only where its number needs
        // the point (a fixed big target)
        int picks = 0, draws = 0;
        DamageHitTrace trace = (id, dir, pos, range) => { picks++; return pos; };
        Func<int> rand = () => { draws++; return 16000; };
        int Run(int target, ulong played, Dictionary<int, Vector3> points)
        {
            picks = draws = 0;
            DamageHitEffects.Records(Reply(0, target), Attack(), false, 3, 0f, Find, new HitEffectThrottle(), 5000, rand,
                new List<DamageHitEffect>(), hitPoints: points, trace: trace, played: played);
            return picks + draws;
        }
        Assert.That(Run(Mob, 0, new()), Is.EqualTo(2), "unmarked: one draw, one pick, as before");
        Assert.That(Run(Mob, 1, new()), Is.Zero, "marked: no second aim");
        Assert.That(Run(Big, 1, new()), Is.EqualTo(2), "marked fixed big: aimed for its number's point");
        Assert.That(Run(Big, 1, null), Is.Zero, "no number points asked: nothing to aim for");
    }

    [Test]
    public void AddingAndTakingAllocateNothing()
    {
        var r = new PredictedHits();
        r.Add(1, 0, Mob, 1); r.Take(1, 0, Mob, 2); r.Pending(3);   // jit
        long least = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { r.Add(i, (byte)(i & 3), Mob, (uint)i); r.Take(i, (byte)(i & 3), Mob, (uint)i + 1); }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
    }

    // ---- the spark: played once, at the hit check -------------------------------------------------------------------

    [Test]
    public void ThePredictedSparkIsTheOneTheReplyWouldPlay()
    {
        var predicted = new List<DamageHitEffect>();
        DamageHitEffects.Predicted(Self, Mob, Start, Rotation, Attack(), false, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, predicted);
        var reply = Records(Reply(0, Mob), new HitEffectThrottle(), 5000);
        Assert.That(predicted, Is.EqualTo(reply), "same files, point, axes and kind as the reply's records (whole-unit start and rotation)");
        Assert.That(predicted, Has.Count.EqualTo(2));
    }

    [Test]
    public void TheMarkedReplyPlaysNoSecondSparkAndKeepsTheOthers()
    {
        var throttle = new HitEffectThrottle();
        var predicted = new List<DamageHitEffect>();
        DamageHitEffects.Predicted(Self, Mob, Start, Rotation, Attack(), false, 3, 0f, Find, throttle, 5000, RandMax, predicted);
        // the reply 400 ms later (past the throttle's gaps, so an unmarked target would play again)
        var fx = Records(Reply(0, Mob, Other), throttle, 5400, played: 1UL << 0);
        Assert.That(fx.Select(f => f.ActorId == 0 ? "hit" : $"remain {f.ActorId}"), Is.EqualTo(new[] { "hit", $"remain {Other}" }),
            "the marked target plays nothing; the target the hit check did not predict plays as before");
    }

    [Test]
    public void AMarkedMissOrHitlessReplyAddsNoSecondEffect()
    {
        // the hit check played the spark; the server then said miss (flag 2, no damage) or sent the target with no hits
        // (immune or already dead): the player keeps the one spark already shown and sees the reply's miss number only
        var d = Reply(0, Mob, Other);
        d.Targets[0] = new HitTarget(Mob, new[] { new Hit(2, 0) }, d.Position, default);
        d.Targets[1] = new HitTarget(Other, System.Array.Empty<Hit>(), d.Position, default);
        Assert.That(Records(d, new HitEffectThrottle(), 5000, played: 0b11), Is.Empty);
        Assert.That(Records(d, new HitEffectThrottle(), 5000).Select(f => f.ActorId), Is.EqualTo(new[] { 0, Mob }),
            "unmarked (option off), the miss plays its spark as before and the hitless target nothing");
    }

    [Test]
    public void AMarkedFixedBigTargetKeepsItsNumberPoint()
    {
        var points = new Dictionary<int, Vector3>();
        var unmarked = new Dictionary<int, Vector3>();
        Records(Reply(0, Big), new HitEffectThrottle(), 5000, played: 1, points: points);
        Records(Reply(0, Big), new HitEffectThrottle(), 5000, played: 0, points: unmarked);
        Assert.That(points, Is.EqualTo(unmarked), "the aim still runs for the damage number's point");
        Assert.That(points.ContainsKey(Big), Is.True);
    }

    [Test]
    public void WithNothingPredictedTheReplyIsTheOriginalPath()
    {
        // option off: the mask is 0, so every record plays exactly what the call without the mask plays
        var d = Reply(0, Mob, Other, Big);
        var a = new List<DamageHitEffect>();
        var b = new List<DamageHitEffect>();
        DamageHitEffects.Records(d, Attack(), false, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, a);
        DamageHitEffects.Records(d, Attack(), false, 3, 0f, Find, new HitEffectThrottle(), 5000, RandMax, b, played: 0);
        Assert.That(b, Is.EqualTo(a));
        Assert.That(a, Has.Count.EqualTo(6));
    }

    [Test]
    public void TheWholeFlowPlaysOneSparkPerHitAndExpiresTheDroppedSend()
    {
        // two sends: the first replied, the second dropped by the server (no reply); a later send's reply is unpredicted
        var ring = new PredictedHits();
        var throttle = new HitEffectThrottle();
        int sparks = 0;
        void Predict(long serial, uint now)
        {
            var into = new List<DamageHitEffect>();
            DamageHitEffects.Predicted(Self, Mob, Start, Rotation, Attack(), false, 3, 0f, Find, throttle, now, RandMax, into);
            ring.Add(serial, 0, Mob, now);
            sparks += into.Count(f => f.ActorId == 0);
        }
        void Reply_(long serial, uint now)
        {
            var d = Reply(0, Mob); d.CastUid = serial;
            ulong played = ring.Take(serial, 0, Mob, now) ? 1UL : 0;
            sparks += Records(d, throttle, now, played).Count(f => f.ActorId == 0);
        }
        Predict(Serial, 1000);
        Reply_(Serial, 1400);   // past the throttle's gaps: only the mark keeps the reply from a second spark
        Predict(Serial + 1, 1800);
        Assert.That(ring.Pending(1800 + PredictedHits.TtlMs + 1), Is.Zero, "the dropped send's key expired");
        Reply_(Serial + 2, 5000);   // not predicted (option turned off): its own spark
        Assert.That(sparks, Is.EqualTo(3), "one spark per hit: two predicted, one from the unpredicted reply, none doubled");
    }
}
