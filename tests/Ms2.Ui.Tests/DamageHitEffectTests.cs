using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The hit effects of a mode 1 skill damage (CSceneStateGame::FUN_14171cdf0, FUN_14145e1a0's aim, CMagicService::FUN_14146b440
/// and FUN_14146c990's throttle) and the throttle every caller shares. Client space: z up.
/// </summary>
public class DamageHitEffectTests
{
    const int OwnerId = 5, TargetId = 9, Self = 3;
    static readonly Func<int> RandMax = () => 32767;   // FUN_14109ace0 = 1: the height times 1.2

    static SkillAttackDamage Attack(string hit = "Hit.xml", string remain = "Remain.xml", int method = 0) =>
        new() { EffectHit = hit, EffectRemain = remain, AttackMethodType = method };

    static SkillDamage Damage(int hits = 1, params int[] targets)
    {
        var d = new SkillDamage { Mode = 1, OwnerId = OwnerId, Position = new Vector3S(10, 20, 30), DirectionShort = new Vector3S(1, 0, 0) };
        foreach (var t in targets.Length == 0 ? new[] { TargetId } : targets)
        {
            var h = new Hit[hits];
            for (int i = 0; i < hits; i++) h[i] = new Hit(0, 100);
            d.Targets.Add(new HitTarget(t, h, d.Position, default));
        }
        return d;
    }

    // the owner (another PC) at the origin facing rot 0 (forward (0, -1, 0)), its box 150 high; the npc target at x 100, 100 high
    static readonly Dictionary<int, DamageHitObject> Field = new()
    {
        [OwnerId] = new DamageHitObject(Vector3.Zero, 0f, new Vector3(0, 0, 75), 3),
        [TargetId] = new DamageHitObject(new Vector3(100, 0, 0), 0f, new Vector3(0, 0, 50), 5),
        [Self] = new DamageHitObject(new Vector3(0, 300, 0), 0f, new Vector3(0, 0, 75), 1),
        [OwnPetId] = new DamageHitObject(new Vector3(100, 50, 0), 0f, new Vector3(0, 0, 25), DamageHitEffects.KindOf(false, HitKind.Pet, false, true)),
        [OtherPcId] = new DamageHitObject(new Vector3(200, 0, 0), 0f, new Vector3(0, 0, 75), 3),
    };
    const int OtherPcId = 11, OwnPetId = 12;
    static bool Find(int id, out DamageHitObject o) => Field.TryGetValue(id, out o);

    static List<DamageHitEffect> Run(SkillDamage d, SkillAttackDamage a, HitEffectThrottle t, uint now = 5000, int direction = 3,
        float moveDistance = 0f, FieldSight sight = default, bool arrowRecord = false, HitEffectSwitches switches = default)
    {
        var into = new List<DamageHitEffect>();
        DamageHitEffects.Records(d, a, arrowRecord, direction, moveDistance, Find, t, now, RandMax, into, sight, switches: switches);
        return into;
    }

    [Test]
    public void AHitPlaysTheEffectHitAtTheAimedPointAndTheRemainOnTheTarget()
    {
        var fx = Run(Damage(), Attack(), new HitEffectThrottle());
        Assert.That(fx, Has.Count.EqualTo(2));
        // the smaller extent (50) times 1.2 above the target's position; direction 3 without movedistance: the owner's forward
        Assert.That(fx[0].File, Is.EqualTo("Hit.xml"));
        Assert.That(fx[0].ActorId, Is.EqualTo(0));
        Assert.That(fx[0].At.X, Is.EqualTo(100f).Within(1e-3f));
        Assert.That(fx[0].At.Y, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(fx[0].At.Z, Is.EqualTo(60f).Within(1e-3f));
        OwnTagMagics.AlongAxes(new Vector3(0, -1, 0), out var ax, out var ay, out var az);
        Assert.That((fx[0].AxisX, fx[0].AxisY, fx[0].AxisZ), Is.EqualTo((ax, ay, az)), "the transform's axes along the aimed direction");
        Assert.That(fx[0].CasterKind, Is.EqualTo(3), "another PC's");
        Assert.That(fx[1].File, Is.EqualTo("Remain.xml"));
        Assert.That(fx[1].ActorId, Is.EqualTo(TargetId), "SetActor(target)");
        Assert.That(fx[1].CasterKind, Is.EqualTo(3), "kReq is reused");
    }

    [Test]
    public void TheLocalOwnerIsKind1AndAnNpcOwnerKind5()
    {
        var d = Damage();
        d.OwnerId = Self;
        Assert.That(Run(d, Attack(), new HitEffectThrottle())[0].CasterKind, Is.EqualTo(1));
        d.OwnerId = TargetId;
        d.Targets[0] = new HitTarget(OwnerId, d.Targets[0].Hits, d.Position, default);
        Assert.That(Run(d, Attack(), new HitEffectThrottle())[0].CasterKind, Is.EqualTo(5),
            "an npc's caster kind is 5, which SoundMusicEffectState rejects");
    }

    [Test]
    public void TheObjectKindIsVfunc58s()
    {
        Assert.That(DamageHitEffects.KindOf(true, HitKind.Pc, false), Is.EqualTo(1), "MyPC");
        Assert.That(DamageHitEffects.KindOf(false, HitKind.Pc, false), Is.EqualTo(3), "another PC");
        Assert.That(DamageHitEffects.KindOf(false, HitKind.Npc, false), Is.EqualTo(5), "an npc");
        Assert.That(DamageHitEffects.KindOf(false, HitKind.Npc, true), Is.EqualTo(6), "a boss");
    }

    [Test]
    public void APetIsKind2ForTheOwnPlayersElse4()
    {
        Assert.That(DamageHitEffects.KindOf(false, HitKind.Pet, false, petOfSelf: true), Is.EqualTo(2), "CPet::vfunc_58: owner MyPC");
        Assert.That(DamageHitEffects.KindOf(false, HitKind.Pet, false), Is.EqualTo(4), "another's or a wild pet");
        var d = Damage(1, OwnPetId);
        d.OwnerId = OwnPetId;
        Assert.That(Run(d, Attack(), new HitEffectThrottle(), sight: new FieldSight(1, Far)), Is.Empty,
            "an own pet's hit is not kind 1: outside the sight range it is culled");
        Assert.That(Run(d, Attack(), new HitEffectThrottle())[0].CasterKind, Is.EqualTo(2), "the effect's kind");
    }

    [Test]
    public void ABoundNpcsExtentIsItsOwnersOffsetUnturned()
    {
        // CNpc::vfunc_51 with m_nF20 and the owner here (unit_14108e1e0_npcactorandvibrate.cpp:2217-2222): owner minus npc, no
        // turn and no collision offsets; PCBase::vfunc_37 still adds half the box
        var bound = new Vector3(30, -20, 50);
        Assert.That(DamageHitEffects.NpcExtent(new Vector3(10, 0, 30), 90f, 40f, bound), Is.EqualTo(new Vector3(30, -20, 90)));
        Assert.That(DamageHitEffects.NpcExtent(Vector3.Zero, 0f, 0f, Vector3.Zero), Is.EqualTo(Vector3.Zero), "bound on the owner's spot");
        Assert.That(DamageHitEffects.NpcExtent(new Vector3(10, 0, 30), 0f, 40f, null).Z, Is.EqualTo(70f), "not bound: the collision offset");
    }

    [Test]
    public void TheExtentTakesTheSequenceHeightAndARidersRideeBox()
    {
        // GameObject::vfunc_51 is (0, 0, m_unk_108) (gameobject.cpp:1044-1049); CNpc::vfunc_51 adds m_unk_108 to the height
        // offset (:2231) but not to a bound npc's owner offset (:2217-2222)
        Assert.That(DamageHitEffects.NpcExtent(Vector3.Zero, 0f, 40f, null, 25f), Is.EqualTo(new Vector3(0, 0, 65)), "no offset: the lift");
        Assert.That(DamageHitEffects.NpcExtent(new Vector3(10, 0, 30), 0f, 40f, null, 25f).Z, Is.EqualTo(95f), "offset z plus the lift");
        Assert.That(DamageHitEffects.NpcExtent(Vector3.Zero, 0f, 40f, new Vector3(1, 2, 3), 25f), Is.EqualTo(new Vector3(1, 2, 43)), "bound: no lift");
        // PCBase::vfunc_37 (pcbase.cpp:958-965): vfunc_51 plus half of vfunc_26's box, a rider's being its ridee's (vfunc_26)
        var pc = new HitCandidate { Kind = HitKind.Pc, Body = SkillHit.PlayerBody(Vector3.Zero, 0), Lift = 12f };
        Assert.That(DamageHitEffects.Extent(pc, 0f), Is.EqualTo(new Vector3(0, 0, 87)), "a PC: its lift plus half of 150");
        pc.Riding = true; pc.RideeHeight = 220f;
        Assert.That(DamageHitEffects.Extent(pc, 0f), Is.EqualTo(new Vector3(0, 0, 122)), "a rider: half the ridee's box");
        pc.RideeHeight = 0f;
        Assert.That(DamageHitEffects.Extent(pc, 0f), Is.EqualTo(new Vector3(0, 0, 12)), "a ridee without a box adds no half");
        var npc = new HitCandidate { Kind = HitKind.Npc, Body = SkillHit.NpcBody(60, 60, 80, Vector3.Zero, 0), Lift = 30f };
        Assert.That(DamageHitEffects.Extent(npc, 0f), Is.EqualTo(new Vector3(0, 0, 70)), "an npc: its lift plus half its box");
    }

    [Test]
    public void AScaledNpcsExtentTakesTheBoxHeightWithoutTheScale()
    {
        // CBoxCollision::vfunc_6 @0x140adae00 returns m_ptBox.z; the pose's scale is only in the posed box
        var npc = new HitCandidate { Kind = HitKind.Npc, Body = SkillHit.NpcBody(60, 60, 80, Vector3.Zero, 0, 3f), Lift = 30f };
        Assert.That(npc.Body.MaxZ, Is.EqualTo(240f));
        Assert.That(DamageHitEffects.Extent(npc, 0f), Is.EqualTo(new Vector3(0, 0, 70)));
    }

    [Test]
    public void ACorpsesOffsetTurnsWithTheNpcNotWithItsBox()
    {
        // CNpc::vfunc_50 turns the corpse box by the corpse rotation (unit_14108e1e0_npcactorandvibrate.cpp:2183-2208);
        // vfunc_51 turns the offset by vfunc_20 alone (:2223-2231)
        var corpse = new HitCandidate
        {
            Kind = HitKind.Npc, RotZ = 90f, CollisionOffset = new Vector3(0, 100, 0),
            Body = SkillHit.CorpseBody(60, 60, 80, 0, Vector3.Zero, 90f + 45f),
        };
        var at = OwnTagMagics.Extent(corpse);
        Assert.That(Vector3.Distance(at, new Vector3(100, 0, 40)), Is.LessThan(1e-3f), $"100 to the front of an npc facing +x: {at}");
    }

    [Test]
    public void APetsExtentTakesItsCollisionOffsetAsAnNpcs()
    {
        // CPet derives from CNpc and has no vfunc_51 or vfunc_37 of its own
        var pet = new HitCandidate { Kind = HitKind.Pet, Body = SkillHit.NpcBody(60, 60, 80, Vector3.Zero, 0), CollisionOffset = new Vector3(0, 0, 25), Lift = 5f };
        Assert.That(DamageHitEffects.Extent(pet, 0f), Is.EqualTo(new Vector3(0, 0, 70)));
    }

    [Test]
    public void AnNpcsExtentTurnsItsCollisionOffset()
    {
        Assert.That(DamageHitEffects.NpcExtent(Vector3.Zero, 90f, 40f), Is.EqualTo(new Vector3(0, 0, 40)), "no offset: GameObject's");
        var e = DamageHitEffects.NpcExtent(new Vector3(10, 0, 30), 0f, 40f);
        Assert.That(e.X, Is.EqualTo(-10f).Within(1e-3f), "rotZ 0: turned by -180");
        Assert.That(e.Y, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(e.Z, Is.EqualTo(70f), "the height offset plus half the box");
        e = DamageHitEffects.NpcExtent(new Vector3(10, 0, 0), 270f, 0f);
        Assert.That(e.X, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(e.Y, Is.EqualTo(10f).Within(1e-3f), "rotZ 270: counter-clockwise by 90");
        var target = new DamageHitObject(new Vector3(100, 0, 0), 0f, new Vector3(-10, 5, 70), 5);
        var pos = Vector3.Zero;
        var dir = Vector3.Zero;
        DamageHitEffects.Aim(target, false, Field[OwnerId], 3, 0f, RandMax, ref pos, ref dir);
        Assert.That(pos, Is.EqualTo(new Vector3(90, 5, 70)), "no owner: the whole vf37 vector");
    }

    [Test]
    public void AnArrowRecordKeepsThePacketsPointAndDirection()
    {
        var fx = Run(Damage(), Attack(method: 1), new HitEffectThrottle(), arrowRecord: true);
        Assert.That(fx[0].At, Is.EqualTo(new Vector3(10, 20, 30)));
        OwnTagMagics.AlongAxes(new Vector3(1, 0, 0), out var ax, out var ay, out var az);
        Assert.That((fx[0].AxisX, fx[0].AxisY, fx[0].AxisZ), Is.EqualTo((ax, ay, az)));
    }

    [Test]
    public void AGms2ArrowEffectAttackKeepsThePacketsPointAsAnArrowRecord()
    {
        // FUN_14175acc0 by the GMS2 rule (SkillAttackData.ArrowRecord): a per-skill attack of type 0 with an arrow effect is
        // not aimed; the same attack in a skilldata row is
        foreach (var (gms2, kept) in new[] { (true, true), (false, false) })
        {
            var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
                + "<attack point=\"Hit_01\" targetCount=\"1\"><arrow effect=\"CH/Star.xml\"/></attack></motion></level></skill></ms2>");
            var data = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList(), gms2Rows: gms2)
                .GetSkillData(100).GetLevelData(1).Motions[0].Attacks[0];
            var at = Run(Damage(), Attack(), new HitEffectThrottle(), arrowRecord: data.ArrowRecord)[0].At;
            Assert.That(at == new Vector3(10, 20, 30), Is.EqualTo(kept), gms2 ? "a GMS2 row" : "a skilldata row");
        }
    }

    [Test]
    public void TheAimsDirectionFollowsTheAttacksDirection()
    {
        var target = Field[TargetId];
        var owner = Field[OwnerId];
        Vector3 Aim(int direction, float moveDistance, bool hasOwner = true)
        {
            var pos = new Vector3(10, 20, 30);
            var dir = new Vector3(0, 0, 2);
            DamageHitEffects.Aim(target, hasOwner, owner, direction, moveDistance, RandMax, ref pos, ref dir);
            return dir;
        }
        Assert.That(Aim(3, 0f), Is.EqualTo(new Vector3(0, -1, 0)), "3: the owner's forward");
        Assert.That(Aim(3, 50f), Is.EqualTo(new Vector3(0, 0, 1)), "3 with movedistance: the packet's, unit");
        Assert.That(Aim(4, 0f), Is.EqualTo(new Vector3(0, 1, 0)), "4: negated");
        Assert.That(Aim(4, 50f), Is.EqualTo(new Vector3(0, 0, -1)));
        Assert.That(Aim(1, 0f), Is.EqualTo(new Vector3(0, -1, 0)), "1: (target - owner) x up");
        Assert.That(Aim(2, 0f), Is.EqualTo(new Vector3(0, 1, 0)), "2: its negation");
        Assert.That(Aim(0, 0f), Is.EqualTo(new Vector3(0, -1, 0)), "else the forward");
        Assert.That(Aim(1, 0f, hasOwner: false), Is.EqualTo(new Vector3(0, 0, 2)), "no owner: the direction stays");
        var pos = Vector3.Zero;
        var d = Vector3.Zero;
        DamageHitEffects.Aim(target, false, owner, 3, 0f, RandMax, ref pos, ref d);
        Assert.That(pos, Is.EqualTo(new Vector3(100, 0, 50)), "no owner: the target's position plus its extent");
        DamageHitEffects.Aim(target, true, owner, 3, 0f, () => 0, ref pos, ref d);
        Assert.That(pos.Z, Is.EqualTo(40f).Within(1e-3f), "the rand draw at -1: the height times 0.8");
    }

    [Test]
    public void AnEmptyEffectHitStillGivesTheRemainAndNoHitsGiveNothing()
    {
        var fx = Run(Damage(), Attack(hit: ""), new HitEffectThrottle());
        Assert.That(fx, Has.Count.EqualTo(1));
        Assert.That(fx[0].File, Is.EqualTo("Remain.xml"));
        Assert.That(Run(Damage(hits: 0), Attack(), new HitEffectThrottle()), Is.Empty, "a record without hits");
        Assert.That(Run(Damage(1, 77), Attack(), new HitEffectThrottle()), Is.Empty, "a target not in the field");
        var d = Damage();
        d.OwnerId = 77;
        var gone = Run(d, Attack(), new HitEffectThrottle());
        Assert.That(gone, Has.Count.EqualTo(2), "an owner not in the field still plays (the pair tests only the hit object)");
        Assert.That(gone[0].CasterKind, Is.EqualTo(0), "the caster kind of no object");
        Assert.That(gone[0].At, Is.EqualTo(new Vector3(100, 0, 50)), "the aim without the owner: the target's position plus its extent");
        Assert.That(Run(Damage(), null, new HitEffectThrottle()), Is.Empty, "no attack damage (Init fails)");
        d = Damage();
        d.Mode = 0;
        Assert.That(Run(d, Attack(), new HitEffectThrottle()), Is.Empty);
    }

    [Test]
    public void TheThrottleIsTheTargetsAndSharedWithTheMagics()
    {
        var t = new HitEffectThrottle();
        Assert.That(Run(Damage(), Attack(), t), Has.Count.EqualTo(2));
        var again = Run(Damage(), Attack(), t, now: 5100);
        Assert.That(again, Has.Count.EqualTo(1), "within the object gap only the remain plays");
        Assert.That(again[0].File, Is.EqualTo("Remain.xml"));
        // an own magic's bounce-off on the same target reads the same state
        Assert.That(t.TryPlay(TargetId, "Other.xml", 5100), Is.False);
        Assert.That(Run(Damage(), Attack(), t, now: 5300), Has.Count.EqualTo(2), "past both gaps");
    }

    [Test]
    public void TheThrottleGoesWithTheObjectAndTheField()
    {
        var t = new HitEffectThrottle();
        Run(Damage(1, TargetId, OwnerId), Attack(), t);
        Assert.That(t.Count, Is.EqualTo(2));
        t.Remove(TargetId);
        Assert.That(t.Count, Is.EqualTo(1));
        Assert.That(Run(Damage(), Attack(), t, now: 5100), Has.Count.EqualTo(2), "a removed object starts over");
        t.Clear();
        Assert.That(t.Count, Is.EqualTo(0));
    }

    [Test]
    public void EveryRemoteOwnersMagicsShareTheThrottle()
    {
        var m = new RemoteTagMagics();
        m.SkillEntered(OwnerId);
        var t = new HitEffectThrottle();
        m.HitEffects = t;
        m.SkillEntered(OwnerId + 1);
        Assert.That(m.MagicsOf(OwnerId).HitEffects, Is.SameAs(t), "an owner made before");
        Assert.That(m.MagicsOf(OwnerId + 1).HitEffects, Is.SameAs(t), "an owner made after");
        var own = new OwnTagMagics { HitEffects = t };
        Assert.That(own.HitEffects, Is.SameAs(m.MagicsOf(OwnerId).HitEffects));
    }

    [Test]
    public void EveryRemoteOwnersMagicsAskTheSameOptimizer()
    {
        var m = new RemoteTagMagics();
        m.SkillEntered(OwnerId);
        Func<int, bool> hidden = _ => true;
        Func<string, bool> ignores = _ => true;
        m.OwnerHidden = hidden;
        m.IgnoresOptimize = ignores;
        m.SkillEntered(OwnerId + 1);
        foreach (int id in new[] { OwnerId, OwnerId + 1 })
            Assert.That((m.MagicsOf(id).OwnerHidden, m.MagicsOf(id).IgnoresOptimize), Is.EqualTo((hidden, ignores)), $"owner {id}");
    }

    static SkillDamage Splash(int mode, int hits = 1, params int[] targets)
    {
        var d = new SkillDamage { Mode = (byte)mode, OwnerId = mode == 5 ? OwnerId : 0 };
        foreach (var t in targets.Length == 0 ? new[] { TargetId } : targets)
            d.Targets.Add(new HitTarget(t, new Hit[hits], new Vector3S(1, 2, 3), new Vector3(0, 1, 0)));
        return d;
    }

    static List<DamageHitEffect> RunSplash(SkillDamage d, SkillAttackDamage a, HitEffectThrottle t, uint now = 5000,
        FieldSight sight = default, HitEffectSwitches switches = default)
    {
        var into = new List<DamageHitEffect>();
        DamageHitEffects.SplashRecords(d, a, Find, t, now, into, sight: sight, switches: switches);
        return into;
    }

    [Test]
    public void ASplashPlaysAtTheHitObjectWithoutRotationAndTheRemainOnIt()
    {
        var fx = RunSplash(Splash(6), Attack(), new HitEffectThrottle());
        Assert.That(fx, Has.Count.EqualTo(2));
        Assert.That(fx[0], Is.EqualTo(new DamageHitEffect("Hit.xml", 0, new Vector3(100, 0, 0), Vector3.UnitX, Vector3.UnitY,
            Vector3.UnitZ, 0)), "the hit object's position with the unit axes; mode 6 has no owner: kind 0");
        Assert.That(fx[1].File, Is.EqualTo("Remain.xml"));
        Assert.That(fx[1].ActorId, Is.EqualTo(TargetId));
        Assert.That(RunSplash(Splash(6, hits: 0), Attack(), new HitEffectThrottle()), Has.Count.EqualTo(2),
            "bc80 does not read the hits");
        Assert.That(RunSplash(Splash(6, 1, 77), Attack(), new HitEffectThrottle()), Is.Empty, "a hit object not in the field");
        Assert.That(RunSplash(Splash(6), null, new HitEffectThrottle()), Is.Empty, "no attack damage");
        Assert.That(RunSplash(Splash(1), Attack(), new HitEffectThrottle()), Is.Empty, "not a splash");
    }

    static List<DamageHitEffect> RunTagged(SkillDamage d, params Vector3[] anchorsOfTarget)
    {
        var into = new List<DamageHitEffect>();
        DamageHitEffects.SplashRecords(d, Attack(), Find, new HitEffectThrottle(), 5000, into, (id, list) =>
        {
            list.Clear();
            if (id != TargetId) return false;
            list.AddRange(anchorsOfTarget);
            return true;
        }, new List<Vector3> { new(9, 9, 9) });
        return into;
    }

    [Test]
    public void ARegionSkillOnACollisionPositionNpcPlaysAtTheAnchorNearestTheOrigin()
    {
        // the record's origin is (1, 2, 3): bc80 reads +0x78, mode 5 sets it to the nearest m_arrE68 center (0x14171e3ba)
        var fx = RunTagged(Splash(5), new Vector3(50, 0, 0), new Vector3(1, 2, 13), new Vector3(1, 2, -7));
        Assert.That(fx[0].At, Is.EqualTo(new Vector3(1, 2, 13)), "the nearest anchor, the first of equals");
        Assert.That((fx[1].File, fx[1].ActorId), Is.EqualTo(("Remain.xml", TargetId)), "the remain stays on the npc");
        Assert.That(RunTagged(Splash(5, 1, Self))[0].At, Is.EqualTo(Field[Self].Position), "an untagged object: its position");
        var stop = RunTagged(Splash(5, 1, Self, TargetId, Self));
        Assert.That(stop, Has.Count.EqualTo(2), "a tagged npc without anchors ends the packet: only the first target played");
        Assert.That(stop[0].At, Is.EqualTo(Field[Self].Position));
    }

    [Test]
    public void ASplashOnACollisionPositionNpcPlaysAtTheWorldOrigin()
    {
        // CSplashDamageRecord::Init (0x14175b1c0) never fills +0x78: the ctor's Point3::ZERO (a client quirk)
        var fx = RunTagged(Splash(6), new Vector3(50, 0, 0));
        Assert.That(fx[0].At, Is.EqualTo(Vector3.Zero));
        Assert.That(RunTagged(Splash(6))[0].At, Is.EqualTo(Vector3.Zero), "mode 6 does not read the anchors");
        Assert.That(RunTagged(Splash(6, 1, Self))[0].At, Is.EqualTo(Field[Self].Position));
    }

    [Test]
    public void ANodeBoxCenterIsTheOffsetBoxMidHeightTurnedByTheNode()
    {
        // CNpc::BuildCollision's box (0 to vz high) moved by the offset, placed by vfunc_2 (rotation, scale 1)
        var c = DamageHitEffects.NodeBoxCenter(new Vector3(250, 250, 300), new Vector3(0, -75, -150),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), new Vector3(10, 20, 30));
        Assert.That(Vector3.Distance(c, new Vector3(85, 20, 30)), Is.LessThan(1e-3f), $"got {c}");
        Assert.That(DamageHitEffects.NodeBoxCenter(new Vector3(1, 1, 40), Vector3.Zero, Quaternion.Identity, Vector3.One),
            Is.EqualTo(new Vector3(1, 1, 21)));
    }

    [Test]
    public void ARegionSkillsDamageTakesItsOwnersKindAndTheSharedThrottle()
    {
        var t = new HitEffectThrottle();
        var fx = RunSplash(Splash(5), Attack(), t);
        Assert.That(fx[0].CasterKind, Is.EqualTo(3), "the caster kind of the region skill's owner");
        Assert.That(fx[1].CasterKind, Is.EqualTo(3));
        var again = RunSplash(Splash(5), Attack(), t, now: 5100);
        Assert.That(again, Has.Count.EqualTo(1), "within the object gap only the remain plays");
        Assert.That(t.TryPlay(TargetId, "Other.xml", 5100), Is.False, "the magics' throttle state");
        var d = Splash(5);
        d.OwnerId = 77;
        Assert.That(RunSplash(d, Attack(), new HitEffectThrottle())[0].CasterKind, Is.EqualTo(0), "an owner gone: kind 0");
    }

    // the local player 1000 from the target (x 100) along y; the aimed hit point is 60 above the target
    static readonly Vector3 Far = new(100, 1000, 0);

    [Test]
    public void AHitOutsideTheSightRangePlaysNothingAndLeavesTheThrottle()
    {
        var t = new HitEffectThrottle();
        Assert.That(Run(Damage(), Attack(), t, sight: new FieldSight(999, Far)), Is.Empty,
            "an owner of kind 3 and a point farther than the range: neither the hit nor the remain");
        Assert.That(Run(Damage(), Attack(), t, sight: new FieldSight(1100, Far)), Has.Count.EqualTo(2),
            "inside the range, at the same time: the throttle was not touched");
        var d = Damage();
        d.OwnerId = Self;
        Assert.That(Run(d, Attack(), new HitEffectThrottle(), sight: new FieldSight(1, Far)), Has.Count.EqualTo(2),
            "an owner of kind 1 is never culled");
        Assert.That(Run(Damage(), Attack(), new HitEffectThrottle(), sight: new FieldSight(null, Far)), Has.Count.EqualTo(2),
            "no sight range");
        Assert.That(Run(Damage(), Attack(), new HitEffectThrottle(), sight: new FieldSight(1, null)), Has.Count.EqualTo(2),
            "no local player");
    }

    [Test]
    public void ASplashOutsideTheSightRangePlaysNothingAndLeavesTheThrottle()
    {
        var t = new HitEffectThrottle();
        Assert.That(RunSplash(Splash(6), Attack(), t, sight: new FieldSight(999, Far)), Is.Empty,
            "the hit object 1000 away, farther than 999 (mode 6: kind 0)");
        Assert.That(RunSplash(Splash(6), Attack(), t, sight: new FieldSight(1000, Far)), Has.Count.EqualTo(2),
            "as far as the range is inside; the throttle was not touched");
        Assert.That(RunSplash(Splash(5), Attack(), new HitEffectThrottle(), sight: new FieldSight(999, Far)), Is.Empty,
            "a region skill of an owner of kind 3");
    }

    [Test]
    public void TheMotionsMoveDistanceIsRead()
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\">"
            + "<motion sequenceName=\"A\" movedistance=\"150\"><attack point=\"Hit_01\" direction=\"4\"/></motion>"
            + "<motion sequenceName=\"B\"><attack point=\"Hit_01\"/></motion></level></skill></ms2>");
        var s = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList()).GetSkillData(100);
        var motions = s.GetLevelData(1).Motions;
        Assert.That(motions[0].MoveDistance, Is.EqualTo(150f));
        Assert.That(motions[1].MoveDistance, Is.EqualTo(0f));
        Assert.That(motions[0].Attacks[0].Direction, Is.EqualTo(4));
        Assert.That(motions[1].Attacks[0].Direction, Is.EqualTo(3));
    }

    [Test]
    public void TheShutdownBranchPlaysEveryHitWithoutTheThrottle()
    {
        var on = new HitEffectSwitches(Shutdown: true);
        var t = new HitEffectThrottle();
        Assert.That(Run(Damage(), Attack(), t), Has.Count.EqualTo(2));
        Assert.That(Run(Damage(), Attack(), t, now: 5010), Has.Count.EqualTo(1), "0x73 off: the throttle keeps the second hit");
        var again = Run(Damage(), Attack(), t, now: 5020, switches: on);
        Assert.That(again.Select(e => e.File), Is.EqualTo(new[] { "Hit.xml", "Remain.xml" }), "0x73 on (b440 :2790): no throttle");
        Assert.That(Run(Damage(), Attack(hit: ""), t, switches: on).Select(e => e.File), Is.EqualTo(new[] { "Remain.xml" }),
            "an empty effectHit inserts nothing");
        Assert.That(Run(Damage(), Attack(), new HitEffectThrottle(), sight: new FieldSight(999, Far), switches: on), Is.Empty,
            "the sight test stays");
        Assert.That(Run(Damage(hits: 0), Attack(), new HitEffectThrottle(), switches: on), Is.Empty, "a record without hits");
    }

    /// <summary>The global client's CMagicService holds the branch without the throttle only (@gms 0x140af54c0, 0x140af5a00), so
    /// there each hit of a crowd on one target plays; the Korean one keeps the object's 150 ms and the key's 300 ms.</summary>
    [TestCase(false, 2)]
    [TestCase(true, 20)]
    public void ACrowdsHitsOnOneTargetAllPlayInTheGlobalClientOnly(bool gms2, int played)
    {
        var sw = new HitEffectSwitches(Shutdown: DamageHitEffects.WithoutThrottle(false, gms2));
        var t = new HitEffectThrottle();
        int n = 0;
        for (uint i = 0; i < 20; i++) n += Run(Damage(), Attack(remain: ""), t, now: 5000 + i * 16, switches: sw).Count;
        Assert.That(n, Is.EqualTo(played), "20 hits of one skill in 304 ms");
        Assert.That(DamageHitEffects.WithoutThrottle(true, false), Is.True, "content 0x73 shut down: both clients");
        var s = new HitEffectThrottle();
        int splash = 0;
        for (uint i = 0; i < 20; i++) splash += RunSplash(Splash(5), Attack(remain: ""), s, now: 5000 + i * 16, switches: sw).Count;
        Assert.That(splash, Is.EqualTo(played), "the splash records likewise");
    }

    [Test]
    public void AnOwnerTheOptimizerHidesPlaysNeitherEffectAndLeavesTheThrottle()
    {
        var t = new HitEffectThrottle();
        var hidden = new HitEffectSwitches(OwnerHidden: id => id == OwnerId);
        Assert.That(Run(Damage(), Attack(), t, switches: hidden), Is.Empty, "FUN_14161ce60 nonzero: (false, false)");
        Assert.That(Run(Damage(), Attack(), t, switches: hidden with { Shutdown = true }), Is.Empty, "b440's 0x73 branch: bShow 0");
        Assert.That(Run(Damage(), Attack(), t), Has.Count.EqualTo(2), "the throttle was not touched");
        Assert.That(RunSplash(Splash(5), Attack(), new HitEffectThrottle(), switches: hidden), Is.Empty, "a splash's c990");
        var noTest = RunSplash(Splash(5), Attack(), new HitEffectThrottle(), switches: hidden with { Shutdown = true });
        Assert.That(noTest.Select(e => (e.File, e.OwnerHidden)), Is.EqualTo(new[] { ("Hit.xml", true), ("Remain.xml", true) }),
            "bc80's 0x73 branch has no owner test: both are inserted, their parts taken by the hidden owner");
    }

    // an attack whose damage keeps its effects' parts for a hidden owner
    static SkillAttackDamage Keeping(bool hit = false, bool remain = false, string hitFile = "Hit.xml") => new()
    {
        EffectHit = hitFile, EffectRemain = "Remain.xml", IgnoreOptimalHideDamageHitEffect = hit, IgnoreOptimalHideDamageRemainEffect = remain,
    };

    [TestCase(false, false, true, true)]
    [TestCase(true, false, false, true)]
    [TestCase(false, true, true, false)]
    [TestCase(true, true, false, false)]
    public void TheSplashShutdownBranchKeepsTheEffectsWithTheIgnoreFlagForAHiddenOwner(bool hitFlag, bool remainFlag, bool hitHidden, bool remainHidden)
    {
        // bc80 (magicdata.cpp:2881-2918): each request takes its own flag of the damage row (skillattackdata.cpp:265-266)
        var on = new HitEffectSwitches(Shutdown: true, OwnerHidden: id => id == OwnerId);
        Assert.That(RunSplash(Splash(5), Keeping(hitFlag, remainFlag), new HitEffectThrottle(), switches: on).Select(e => (e.File, e.OwnerHidden)),
            Is.EqualTo(new[] { ("Hit.xml", hitHidden), ("Remain.xml", remainHidden) }));
    }

    [Test]
    public void TheRemainIsHiddenWithItsHitPcOnlyWithoutAnEffectHitBeforeIt([Values] bool splash)
    {
        // the effectRemain's request names the hit object, but one the effectHit made before it is used again and names the
        // attacker (b440, bc80 with 0x73 off)
        var hidden = new HitEffectSwitches(OwnerHidden: id => id == OtherPcId);
        List<DamageHitEffect> Fx(SkillAttackDamage a, HitEffectThrottle t, HitEffectSwitches s, uint now = 5000) => splash
            ? RunSplash(Splash(5, 1, OtherPcId), a, t, now: now, switches: s) : Run(Damage(1, OtherPcId), a, t, now: now, switches: s);

        var t = new HitEffectThrottle();
        Assert.That(Fx(Keeping(), t, hidden).Select(e => (e.File, e.OwnerHidden)),
            Is.EqualTo(new[] { ("Hit.xml", false), ("Remain.xml", false) }), "after the effectHit: the attacker's, who is shown");
        Assert.That(Fx(Keeping(), t, hidden, now: 5010).Select(e => (e.File, e.OwnerHidden)),
            Is.EqualTo(new[] { ("Remain.xml", true) }), "the effectHit throttled: the hit PC's");
        Assert.That(Fx(Keeping(hitFile: ""), new HitEffectThrottle(), hidden).Single().OwnerHidden, Is.True, "no effectHit");
        Assert.That(Fx(Keeping(hitFile: "", hit: true), new HitEffectThrottle(), hidden).Single().OwnerHidden, Is.True, "the effectHit's flag is not the remain's");
        Assert.That(Fx(Keeping(hitFile: "", remain: true), new HitEffectThrottle(), hidden).Single().OwnerHidden, Is.False, "the remain's ignore flag");
        Assert.That(Fx(Keeping(hitFile: ""), new HitEffectThrottle(), default).Single().OwnerHidden, Is.False, "nobody is hidden");
    }

    [Test]
    public void WithTheShutdownOnAHitsRemainIsNeverHiddenWithItsHitPc()
    {
        // b440's 0x73 branch (:2790-2828) always names the attacker
        var on = new HitEffectSwitches(Shutdown: true, OwnerHidden: id => id == OtherPcId);
        Assert.That(Run(Damage(1, OtherPcId), Keeping(hitFile: ""), new HitEffectThrottle(), switches: on).Single().OwnerHidden, Is.False);
    }

    [Test]
    public void WithTheUpdateOffTheEffectHitPlaysOnlyForTheOwnPc()
    {
        var off = new HitEffectSwitches(UpdateOff: true);
        var t = new HitEffectThrottle();
        Assert.That(Run(Damage(), Attack(), t, switches: off).Select(e => e.File), Is.EqualTo(new[] { "Remain.xml" }),
            "an owner of kind 3 on an npc: only the remain");
        Assert.That(Run(Damage(), Attack(), t), Has.Count.EqualTo(2), "returned before the throttle (c990 :3009-3014)");
        var mine = Damage();
        mine.OwnerId = Self;
        Assert.That(Run(mine, Attack(), new HitEffectThrottle(), switches: off), Has.Count.EqualTo(2), "an owner of kind 1");
        var onMe = Damage(1, Self);
        Assert.That(Run(onMe, Attack(), new HitEffectThrottle(), switches: off), Has.Count.EqualTo(2), "a hit object of kind 1");
        Assert.That(Run(Damage(), Attack(), new HitEffectThrottle(), switches: off with { Shutdown = true }).Select(e => e.File),
            Is.EqualTo(new[] { "Remain.xml" }), "b440's 0x73 branch: the same test");
        Assert.That(RunSplash(Splash(5), Attack(), new HitEffectThrottle(), switches: off).Select(e => e.File),
            Is.EqualTo(new[] { "Remain.xml" }), "a splash");
        Assert.That(RunSplash(Splash(5), Attack(), new HitEffectThrottle(), switches: off with { Shutdown = true }).Select(e => e.File),
            Is.EqualTo(new[] { "Remain.xml" }), "bc80's 0x73 branch: the same test");
    }

    [Test]
    public void TheSplashShutdownBranchSkipsAHiddenHitPcAndHasNoSightOrThrottle()
    {
        var on = new HitEffectSwitches(Shutdown: true);
        var t = new HitEffectThrottle();
        Assert.That(RunSplash(Splash(6), Attack(), t), Has.Count.EqualTo(2));
        Assert.That(RunSplash(Splash(6), Attack(), t, now: 5010, switches: on), Has.Count.EqualTo(2), "no throttle");
        Assert.That(RunSplash(Splash(5), Attack(), new HitEffectThrottle(), sight: new FieldSight(999, Far), switches: on),
            Has.Count.EqualTo(2), "no sight test (bc80 :2881-2918)");
        var hidden = new HitEffectSwitches(OwnerHidden: id => id == OtherPcId);
        Assert.That(RunSplash(Splash(6, 1, OtherPcId), Attack(), new HitEffectThrottle(), switches: hidden with { Shutdown = true }), Is.Empty,
            "a hit PC the optimizer hides (its vfunc_25, pc.cpp:2735)");
        Assert.That(RunSplash(Splash(6, 1, OtherPcId), Attack(), new HitEffectThrottle(), switches: on), Has.Count.EqualTo(2),
            "a shown hit PC");
        Assert.That(RunSplash(Splash(6, 1, OtherPcId), Attack(), new HitEffectThrottle(), switches: hidden), Has.Count.EqualTo(2),
            "0x73 off: c990 does not test the hit PC");
    }

    [Test]
    public void PartyHitsDoNotStarveOwnOrOwnPetHitEffects()
    {
        var t = new HitEffectThrottle();
        var party = Damage(); // OwnerId = kind 3 (another PC)
        var own = Damage();
        own.OwnerId = Self;   // kind 1 (local PC)
        var pet = Damage();
        pet.OwnerId = OwnPetId; // kind 2 (local PC's pet)

        // Party members refresh the boss target every 40 ms; local player hits every 160 ms with alternating effects
        // (or same effect every 320 ms). Before the bucket split, every own hit after t=5000 fell within 40 ms of a
        // party hit and was suppressed (0% played); with isolated buckets 100% of own hits play.
        int ownPlayed = 0, ownAttempts = 0;
        for (uint now = 5000; now <= 6600; now += 40)
        {
            Run(party, Attack(hit: (now / 40) % 2 == 0 ? "PartyA.xml" : "PartyB.xml"), t, now: now);
            if ((now - 5000) % 160 == 0)
            {
                ownAttempts++;
                var fx = Run(own, Attack(hit: (ownAttempts % 2) == 0 ? "OwnA.xml" : "OwnB.xml"), t, now: now);
                if (fx.Any(e => e.ActorId == 0)) ownPlayed++;
            }
        }
        Assert.That(ownAttempts, Is.EqualTo(11));
        Assert.That(ownPlayed, Is.EqualTo(ownAttempts), "party hits must not starve local player hit effects");

        // Own hits still obey the 150 ms object gap and 300 ms key gap against self-spam
        Assert.That(Run(own, Attack(hit: "OwnC.xml"), t, now: 6700).Count(e => e.ActorId == 0), Is.EqualTo(0),
            "own bucket still keeps the 150 ms object gap");
        Assert.That(Run(own, Attack(hit: "OwnB.xml"), t, now: 6800).Count(e => e.ActorId == 0), Is.EqualTo(0),
            "own bucket still keeps the 300 ms per-key gap");
        Assert.That(Run(own, Attack(hit: "OwnC.xml"), t, now: 6750).Count(e => e.ActorId == 0), Is.EqualTo(1),
            "own bucket opens again after 150 ms");

        // Own pet (kind 2) shares the own bucket, isolated from party hits
        var t2 = new HitEffectThrottle();
        Assert.That(Run(party, Attack(hit: "Hit.xml"), t2, now: 5000).Count(e => e.ActorId == 0), Is.EqualTo(1));
        Assert.That(Run(pet, Attack(hit: "Hit.xml"), t2, now: 5040).Count(e => e.ActorId == 0), Is.EqualTo(1),
            "own pet hit is not starved by a party hit 40 ms earlier");

        // Mode 5 region skill hit from the local player is also isolated from party hits
        var t3 = new HitEffectThrottle();
        Assert.That(Run(party, Attack(hit: "Hit.xml"), t3, now: 5000).Count(e => e.ActorId == 0), Is.EqualTo(1));
        var ownRegion = Splash(5);
        ownRegion.OwnerId = Self;
        Assert.That(RunSplash(ownRegion, Attack(hit: "Hit.xml"), t3, now: 5040).Count(e => e.ActorId == 0), Is.EqualTo(1),
            "own mode 5 region skill hit is not starved by a party hit");
    }

    [Test]
    public void IsolatedThrottleSteadyStateAllocatesNothing()
    {
        var t = new HitEffectThrottle();
        t.TryPlay(TargetId, "HitA.xml", 5000, own: false);
        t.TryPlay(TargetId, "HitA.xml", 5000, own: true);
        uint now = 5400;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                t.TryPlay(TargetId, "HitA.xml", now, own: false);
                t.TryPlay(TargetId, "HitA.xml", now, own: true);
                now += 40;
            }
        });
        Assert.That(bytes, Is.EqualTo(0L));
    }
}
