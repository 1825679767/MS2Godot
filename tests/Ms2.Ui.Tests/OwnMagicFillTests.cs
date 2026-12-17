using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An own magic's region fill and its send (CMagic::FUN_141464d00, magicdata.cpp:1750-1862), its start point
/// (CMagic::FUN_1414609e0, :1397) and GameObject::DirectionToYawDegrees. Client space: z up, rotation z 0 faces -y.
/// </summary>
public class OwnMagicFillTests
{
    static CastRecord Record(string attacks)
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + attacks + "</motion></level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        var d = t.GetSkillData(100);
        return new CastRecord
        {
            Skill = d, Level = d.GetLevelData(1), CastId = 0x1122334455L, Motion = 0, SendCount = 3,
            Position = new Vector3(10, 20, 30),
        };
    }

    const string Box = "<range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" applyTarget=\"1\"/>";

    static HitCandidate Mob(int id, float x, float y) => new()
    {
        Id = id, Position = new Vector3(x, y, 0), Body = SkillHit.PlayerBody(new Vector3(x, y, 0), 0),
        Kind = HitKind.Npc, Team = 0, Hp = 100,
    };

    static HitCandidate Pc(int id, float x, float y, long party) => new()
    {
        Id = id, Position = new Vector3(x, y, 0), Body = SkillHit.PlayerBody(new Vector3(x, y, 0), 0),
        Kind = HitKind.Pc, Team = 1, Hp = 1, PartyId = party,
    };

    static HitCandidate Me(long party = 0) => new()
    {
        Id = 42, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1,
        PartyId = party,
    };

    static readonly MagicOwner Owner = new(Vector3.Zero, 0, true, false, false, Pc: true);

    static List<SkillDamageTarget> Tags(params int[] targets) =>
        targets.Select((id, i) => new SkillDamageTarget(100 + i, id, (byte)i, Array.Empty<SkillDamageLink>())).ToList();

    static List<SkillHitRequest> Run(CastRecord r, IReadOnlyList<SkillDamageTarget> tags, HitCandidate[] objects,
        MagicRayBlocked ray = null, OwnTagMagics m = null)
    {
        m ??= new OwnTagMagics();
        m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, tags, 0, MagicPathTable.Empty, null);
        var sends = new List<SkillHitRequest>();
        m.Tick(0, 0, Owner, objects, KeptCastRecords.Of(r), null, sends, () => 0, ray);
        return sends;
    }

    [Test]
    public void ARegionFillPlaysAHitSoundPerHitButTheOwnPcBeforeItsSend()
    {
        // CMagic::PlayHitEffects (magicdata.cpp:1697) from FUN_141464d00 (:1838): the attack's attackMaterial; an npc with its
        // defence material, another PC with 1, the own PC (MyPC) none; nonTarget 1 so the whole region is sent
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\" brokenOffence=\"1\">" + Box
            + "<arrow nonTarget=\"1\"/><damage attackMaterial=\"3\"/></attack>");
        var mob = Mob(9, 0, -100);
        mob.DefenceMaterial = 6;
        // pkMode: another PC out of the party is hostile
        var pc = Pc(11, 0, -150, 0);
        var objects = new[] { Me(), mob, pc };
        var m = new OwnTagMagics();
        m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, Tags(9), 0, MagicPathTable.Empty, null);
        var sends = new List<SkillHitRequest>();
        var sounds = new List<MagicHitSound>();
        m.Tick(0, 0, new MagicOwner(Vector3.Zero, 0, true, false, false, Pc: true, WeaponMaterial: 8), objects, KeptCastRecords.Of(r), null, sends, () => 0, null,
            pkMode: true, hitSounds: sounds);
        Assert.That(sends.Single().Targets.Select(t => t.Id), Is.SupersetOf(new[] { 9, 11 }));
        Assert.That(sounds, Is.EquivalentTo(new[] { new MagicHitSound(3, 6, mob.Position), new MagicHitSound(3, 1, objects[2].Position) }));
    }

    [Test]
    public void ATargetedNormalAttackSendsModeOneOnePerTargetRecord()
    {
        // no brokenOffence, a targeted skill: the attack's send (1/0) then each record's magic fills and sends 1/1
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "</attack>");
        var objects = new[] { Me(), Mob(7, 0, -150), Mob(9, 0, -100) };
        long n = 0;
        var damage = SkillAttackFire.Fire(r, 0, Vector3.Zero, 0, objects, () => 0, () => ++n, new List<HitCandidate>(), new List<int>());
        Assert.That(damage.Targets.Select(t => t.TargetId), Is.EqualTo(new[] { 9, 7 }));
        var m = new OwnTagMagics();
        Assert.That(m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, damage.Targets, 1000, MagicPathTable.Empty, null), Is.EqualTo(2));
        var sends = new List<SkillHitRequest>();
        // at a tick past 0: the end check ends a magic once m_nD0 (0) < now (FUN_141463fb0)
        m.Tick(1000, 0, Owner, objects, KeptCastRecords.Of(r), new TombTagPass(), sends, () => 0, null);
        Assert.That(sends.Select(s => (s.Serial, s.Targets.Single())),
            Is.EqualTo(new[] { (1L, new SkillHitTarget(9, 0)), (2L, new SkillHitTarget(7, 0)) }),
            "each record's own target, hit byte 0, in the target records' order");
        foreach (var s in sends)
        {
            Assert.That((s.CastId, s.Attack, s.SendCount, s.Start, s.OwnerPosition, s.Rotation),
                Is.EqualTo((0x1122334455L, (byte)0, 3, new Vector3(10, 20, 30), Vector3.Zero, Vector3.Zero)));
            var w = new Maple2.PacketLib.Tools.ByteWriter();
            s.Write(w);
            Assert.That(w.Buffer.AsSpan(0, 2).ToArray(), Is.EqualTo(new byte[] { 1, 1 }));
        }
        Assert.That(m.Count, Is.EqualTo(0));
    }

    [Test]
    public void ATargetedFillWithoutItsTargetSendsNothing()
    {
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "</attack>");
        Assert.That(Run(r, Tags(9), new[] { Me(), Mob(7, 0, -150) }), Is.Empty, "the record's target left the area");
        Assert.That(Run(r, Tags(9), new[] { Me(), Mob(9, 0, 300) }), Is.Empty, "no hit");
    }

    [Test]
    public void ANonTargetArrowSendsTheHitsUpToTheTargetCount()
    {
        var r = Record("<attack point=\"Hit_01\" targetCount=\"2\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        var s = Run(r, Tags(0), new[] { Me(), Mob(7, 0, -150), Mob(8, 0, -120), Mob(9, 0, -100) }).Single();
        Assert.That(s.Targets, Is.EqualTo(new[] { new SkillHitTarget(9, 0), new SkillHitTarget(8, 0) }));
        Assert.That(s.Serial, Is.EqualTo(100));
    }

    [Test]
    public void TheRayTestDropsABlockedHit()
    {
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "<arrow nonTarget=\"1\" rayPhysxTest=\"1\"/></attack>");
        var rays = new List<(Vector3, Vector3, float)>();
        var s = Run(r, Tags(0), new[] { Me(), Mob(7, 0, -150), Mob(9, 0, -100) },
            (from, dir, len) => { rays.Add((from, dir, len)); return len > 120; }).Single();
        Assert.That(s.Targets, Is.EqualTo(new[] { new SkillHitTarget(9, 0) }));
        Assert.That(rays, Is.EqualTo(new[] { (Vector3.Zero, new Vector3(0, -1, 0), 100f), (Vector3.Zero, new Vector3(0, -1, 0), 150f) }));
        Assert.That(Run(r, Tags(0), new[] { Me(), Mob(7, 0, -150) }, (_, _, _) => true), Is.Empty, "all blocked: no hits, no send");
    }

    [Test]
    public void TheRayTestAimsAtAPartedTargetsNearestPart()
    {
        // FUN_141464d00 (magicdata.cpp:1788-1797): the ray's end is the FUN_141467100 point, the nearest posed part with z
        // capped (m_n534 0: vfunc_27's parts), not the position; the ray is flat (z 0) from the owner
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "<arrow nonTarget=\"1\" rayPhysxTest=\"1\"/></attack>");
        var mob = Mob(9, 0, -100);
        mob.Parts = true;
        mob.PartsPosed = true;
        // the part box alone is detected (basecollision.cpp:259-276), so it sits inside the 100-wide box, off the position
        mob.PartBoxes = new[] { new HitBox { Center = new Vector3(40, -100, 50), Extents = new Vector3(5, 5, 5),
            AxisX = Vector3.UnitX, AxisY = Vector3.UnitY, AxisZ = Vector3.UnitZ, MinZ = 45, MaxZ = 55 } };
        var rays = new List<(Vector3, Vector3, float)>();
        var s = Run(r, Tags(0), new[] { Me(), mob }, (from, dir, len) => { rays.Add((from, dir, len)); return false; }).Single();
        Assert.That(s.Targets, Is.EqualTo(new[] { new SkillHitTarget(9, 0) }));
        var (_, d, l) = rays.Single();
        Assert.That(Vector3.Distance(d, Vector3.Normalize(new Vector3(40, -100, 0))), Is.LessThan(1e-4f), $"dir {d}");
        Assert.That(l, Is.EqualTo(MathF.Sqrt(40 * 40 + 100 * 100)).Within(1e-3f));
    }

    [Test]
    public void ARegionFillsSendIsFlaggedForTheStateSyncFlush()
    {
        // FUN_141464d00 (magicdata.cpp:1839-1845): the local owner's state sync is flushed (MyPC::FUN_14152e0c0, or
        // Ridee::FUN_141706590 for its rider) right before the region fill's send
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        var flush = new List<bool>();
        var sends = Run(r, Tags(0), new[] { Me(), Mob(9, 0, -100) }, m: new OwnTagMagics { SendFlush = flush });
        Assert.That(sends, Has.Count.EqualTo(1));
        Assert.That(flush, Is.EqualTo(new[] { true }));
    }

    [Test]
    public void APointGroupSkipsTheTargetsItAlreadyHit()
    {
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\" pointGroupID=\"3\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        var objects = new[] { Me(), Mob(7, 0, -150), Mob(9, 0, -100) };
        Assert.That(Run(r, Tags(0), objects).Single().Targets.Count, Is.EqualTo(2));
        Assert.That((r.HasTarget(3, 7), r.HasTarget(3, 9), r.HasTarget(4, 7)), Is.EqualTo((true, true, false)));
        Assert.That(Run(r, Tags(0), objects), Is.Empty, "the group's targets dropped: none left");
        var other = Record("<attack point=\"Hit_01\" targetCount=\"5\" pointGroupID=\"3\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        other.CastId = 5;
        var m = new OwnTagMagics();
        m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, Tags(0), 0, MagicPathTable.Empty, null);
        var sends = new List<SkillHitRequest>();
        m.Tick(0, 0, Owner, objects, KeptCastRecords.Of(other), null, sends, () => 0, null);
        Assert.That(sends.Single().Targets.Count, Is.EqualTo(2), "another cast's record is not the magic's: no group");
    }

    [Test]
    public void AContinueRoundEmptiesThePointGroups()
    {
        // CSkillRecord::SendSkill (skillrecord.cpp:441-450): each held round's mode 3 empties m_targets, so the round's attack
        // hits the targets the round before already hit (GitHub issue #152: a held skill hit once, then only paid its cost)
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\" pointGroupID=\"3\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        var objects = new[] { Me(), Mob(7, 0, -150), Mob(9, 0, -100) };
        Assert.That(Run(r, Tags(0), objects).Single().Targets.Count, Is.EqualTo(2));
        var round = SkillCast.SendSkill(r, 1000);
        Assert.That((round.CastId, r.SendCount, r.HasTarget(3, 7), r.HasTarget(3, 9)), Is.EqualTo((r.CastId, 4, false, false)));
        var next = Run(r, Tags(0), objects).Single();
        Assert.That((next.Targets.Select(t => t.Id).OrderBy(i => i), next.SendCount), Is.EqualTo((new[] { 7, 9 }, 4)));
        Assert.That(Run(r, Tags(0), objects), Is.Empty, "within a round the group still drops what it hit");
    }

    [Test]
    public void EmptyingThePointGroupsEachRoundAllocatesNothingAfterTheFirst()
    {
        // a held skill empties its groups every round (CSkillRecord::SendSkill, skillrecord.cpp:450): the sets are reused
        var r = new CastRecord();
        r.AddTarget(3, 7);
        r.AddTarget(3, 9);
        r.RemoveAllTargets();
        r.AddTarget(3, 7);
        r.AddTarget(3, 9);
        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int round = 0; round < 10; round++)
            {
                r.RemoveAllTargets();
                r.AddTarget(3, 7);
                r.AddTarget(3, 9);
            }
        });
        Assert.That(bytes, Is.EqualTo(0));
        Assert.That(r.TargetGroup(3), Is.Not.Null);
        r.RemoveAllTargets();
        Assert.That(r.TargetGroup(3), Is.Null, "an emptied group reads as none");
        Assert.That(r.HasTarget(3, 7), Is.False);
    }

    [Test]
    public void AnEarlierCastsMagicKeepsItsPointGroupWhileItsRecordIsKept()
    {
        // MyPC::vfunc_102 (mypc.cpp:1214) keeps every started cast with a sequence; the fill finds the magic's cast by its id
        // (PCBase::FUN_141673e10, magicdata.cpp:1805), not the cast that runs now
        const string group = "<attack point=\"Hit_01\" targetCount=\"5\" pointGroupID=\"3\">" + Box + "<arrow nonTarget=\"1\"/></attack>";
        var first = Record(group);
        var second = Record(group);
        second.CastId = 0x1122334466L;
        var objects = new[] { Me(), Mob(7, 0, -150), Mob(9, 0, -100) };
        var kept = new KeptCastRecords();
        kept.Keep(first);

        var m = new OwnTagMagics();
        var sends = new List<SkillHitRequest>();
        m.Add(first.Skill, SkillAttackFire.AttackAt(first, 0), first, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(0, 0, Owner, objects, kept, null, sends, () => 0, null);
        Assert.That(sends.Single().Targets.Count, Is.EqualTo(2), "the first cast's first hit");

        // the second cast starts; a delayed magic of the first one fills after it
        kept.Keep(second);
        sends.Clear();
        m.Add(first.Skill, SkillAttackFire.AttackAt(first, 0), first, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(16, 0, Owner, objects, kept, null, sends, () => 0, null);
        Assert.That(sends, Is.Empty, "the first cast's group already hit both: no second hit");

        // the second cast's own group is its own
        m.Add(second.Skill, SkillAttackFire.AttackAt(second, 0), second, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(32, 0, Owner, objects, kept, null, sends, () => 0, null);
        Assert.That(sends.Single().Targets.Count, Is.EqualTo(2));

        // a server cast the list does not hold (FUN_141673ce0, pcbase.cpp:2910) empties it: the first cast's group goes with it
        var echo = Record(group);
        echo.CastId = 0x1122334477L;
        Assert.That(kept.Offer(second), Is.False, "a kept cast id and motion: nothing changes");
        Assert.That(kept.Offer(echo), Is.True);
        Assert.That((kept.Count, kept.Find(first.CastId), kept.Find(echo.CastId)), Is.EqualTo((1, (CastRecord)null, echo)));
        sends.Clear();
        m.Add(first.Skill, SkillAttackFire.AttackAt(first, 0), first, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(48, 0, Owner, objects, kept, null, sends, () => 0, null);
        Assert.That(sends.Single().Targets.Count, Is.EqualTo(2), "no record of the cast: no group");
    }

    [Test]
    public void AStunnedOwnersFillIsSpentWithoutASend()
    {
        // FUN_141464d00 (magicdata.cpp:1758-1765): the fill is marked done (m_n1CC), then an owner whose buff list is stunned
        // (AdditionalCliList::IsStunned) returns: no SkillDamage 1/1 for that magic, also once the stun ends
        const string attack = "<attack point=\"Hit_01\" targetCount=\"5\">" + Box + "<arrow nonTarget=\"1\"/></attack>";
        var r = Record(attack);
        var objects = new[] { Me(), Mob(7, 0, -150) };
        var stun = new AdditionalLevelData { Level = 1, Stun = 1 };
        var buffs = new AdditionalBuffList((id, lv) => id == 1 ? stun : null);
        buffs.Add(new BuffPacket(BuffPacket.Add, 5, 1, 7, 0, new BuffState(0, 1000, 1, 1, 1, 1), 0));
        buffs.SumIfDirty();
        if (buffs.StunEntry(true) is { } s) buffs.LatchStun(s.Stun);   // FUN_1409713b0 (additionalcli_2.cpp:829)

        var m = new OwnTagMagics();
        var sends = new List<SkillHitRequest>();
        var kept = KeptCastRecords.Of(r);
        m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(0, 0, Owner with { Stunned = buffs.IsStunned }, objects, kept, null, sends, () => 0, null);
        Assert.That(sends, Is.Empty, "stunned: no hit");

        buffs.Remove(1, 7);
        buffs.SumIfDirty();
        m.Tick(16, 0, Owner with { Stunned = buffs.IsStunned }, objects, kept, null, sends, () => 0, null);
        Assert.That(sends, Is.Empty, "the stunned fill is spent");

        m.Add(r.Skill, SkillAttackFire.AttackAt(r, 0), r, Tags(0), 0, MagicPathTable.Empty, null);
        m.Tick(32, 0, Owner with { Stunned = buffs.IsStunned }, objects, kept, null, sends, () => 0, null);
        Assert.That(sends.Single().Targets.Count, Is.EqualTo(1), "the next swing after the stun hits");
    }

    [Test]
    public void TheKeptRecordOfACastIsItsFirst()
    {
        var kept = new KeptCastRecords();
        var a = Record(Box);
        var b = Record(Box);
        b.Motion = 1;   // the same cast id, the next motion
        kept.Keep(a);
        kept.Keep(b);
        Assert.That((kept.Count, kept.Find(a.CastId), kept.Find(5)), Is.EqualTo((2, a, (CastRecord)null)));
        var c = Record(Box);
        c.Motion = 1;
        Assert.That(kept.Offer(c), Is.False, "the cast id and motion pair is kept");
        kept.Clear();
        Assert.That((kept.Count, kept.Find(a.CastId)), Is.EqualTo((0, (CastRecord)null)));
    }

    [Test]
    public void AFriendlyAttackPutsThePartyFirst()
    {
        const string friendly = "<range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" applyTarget=\"2\"/>";
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\">" + friendly + "<arrow nonTarget=\"1\"/></attack>");
        var objects = new[] { Me(party: 9), Pc(5, 0, -100, 0), Pc(6, 0, -150, 9), Pc(4, 0, -120, 0) };
        Assert.That(Run(r, Tags(0), objects).Single().Targets.Select(t => t.Id), Is.EqualTo(new[] { 6, 5, 4 }));
        objects[0] = Me();
        Assert.That(Run(r, Tags(0), objects).Single().Targets.Select(t => t.Id), Is.EqualTo(new[] { 5, 4, 6 }), "not in a party");
    }

    [Test]
    public void TheStartIsTheNodeOrTheFixedPointPlusTheTurnedOffset()
    {
        var forward = new Vector3(1, 0, 0);   // rotation z 90
        var node = new Vector3(1, 2, 3);
        Assert.That(OwnTagMagics.StartPoint(new MagicPathMove(0, 0, 0, 0), forward, node), Is.EqualTo(node));
        Assert.That(OwnTagMagics.StartPoint(new MagicPathMove(0, 0, 0, 0, FireFixed: new Vector3(7, 8, 9)), forward, node),
            Is.EqualTo(new Vector3(7, 8, 9)));
        // rotation 1: the offset turned by yaw - 180 + dirRot counter-clockwise: (0, 10) at yaw 90 goes to (10, 0)
        var p = OwnTagMagics.StartPoint(new MagicPathMove(0, 0, 0, 0, FireOffset: new Vector3(0, 10, 5)), forward, node);
        Assert.That(Vector3.Distance(p, new Vector3(11, 2, 8)), Is.LessThan(1e-4f));
        // rotation 0: only dirRotZDegree, 90 turns (10, 0) to (0, 10)
        p = OwnTagMagics.StartPoint(new MagicPathMove(0, 0, 0, 0, FireOffset: new Vector3(10, 0, 0), Rotation: 0, DirRotZ: 90), forward, node);
        Assert.That(Vector3.Distance(p, new Vector3(1, 12, 3)), Is.LessThan(1e-4f));
    }

    [Test]
    public void TheYawIsTheFacingInWholeDegrees()
    {
        Assert.That(OwnTagMagics.YawDegrees(new Vector3(0, -1, 0)), Is.EqualTo(0f));
        Assert.That(OwnTagMagics.YawDegrees(new Vector3(1, 0, 0)), Is.EqualTo(90f));
        Assert.That(OwnTagMagics.YawDegrees(new Vector3(0, 1, 0)), Is.EqualTo(180f));
        Assert.That(OwnTagMagics.YawDegrees(new Vector3(-1, 0, 5)), Is.EqualTo(270f));
        SkillHit.Axes(33.7f, out var f, out _);
        Assert.That(OwnTagMagics.YawDegrees(f), Is.EqualTo(33f), "the int part");
    }

    [Test]
    public void TheMagicPathsReadTheFireOffsetAndRotation()
    {
        var paths = new MagicPathTable(XDocument.Parse("<ms2><type id=\"1\"><move fireOffsetPosition=\"1,2,3\" dirRotZDegree=\"45\"/>"
            + "<move rotation=\"0\" fireFixedPosition=\"1,2\"/></type></ms2>"));
        Assert.That(paths.Get(1, 0), Is.EqualTo(new MagicPathMove(0, 0, 0, 0, FireOffset: new Vector3(1, 2, 3), DirRotZ: 45)));
        Assert.That(paths.Get(1, 1), Is.EqualTo(new MagicPathMove(0, 0, 0, 0, Rotation: 0)), "two floats are not a point");
    }

    [Test]
    public void AFillKeepsNoCandidateAfterItsTick()
    {
        // the candidates carry the objects' buff lists, which reach the field's layers: the magics outlive a field change, so
        // a kept candidate held the old field's whole graph until the next fill
        var (m, buffs) = FillWithBuffs();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.That(buffs.IsAlive, Is.False, "the tick's candidates are let go");
        GC.KeepAlive(m);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (OwnTagMagics, WeakReference) FillWithBuffs()
    {
        var r = Record("<attack point=\"Hit_01\" targetCount=\"5\" brokenOffence=\"1\">" + Box + "<arrow nonTarget=\"1\"/></attack>");
        var mob = Mob(9, 0, -100);
        mob.Buffs = new AdditionalBuffList((_, _) => null);
        var m = new OwnTagMagics();
        Assert.That(Run(r, Tags(9), new[] { Me(), mob }, m: m), Has.Count.EqualTo(1), "the fill found the mob");
        return (m, new WeakReference(mob.Buffs));
    }
}
