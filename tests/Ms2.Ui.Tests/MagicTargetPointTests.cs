using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CMagic::UpdateTargetPosition (magicdata.cpp:1459-1493): the point a magic follows on its target entity. With collision
/// parts (vfunc_27, an npc's &lt;nodeCollisions&gt; boxes) the nearest part (FUN_141467100); without, an attack with a cube path
/// (cubeMagicPathID) takes the position plus extent (vfunc_37) when the path row has traceTargetOffsetPos, else the target's
/// ground point (PCBase::FUN_141678710), its position when that is zero; any other attack the position plus extent.
/// Client space: z up.
/// </summary>
[DataFixture]
public class MagicTargetPointTests
{
    const int T = 1000;
    const int Target = 9;
    const float Yaw = 30f;
    static readonly Vector3 At = new(300, -250, 40);
    static readonly Vector3 GroundAt = new(300, -250, -60);
    static readonly Vector3 Offset = new(12, -20, 8);

    /// <summary>An npc 300 off the facing line, turned 30 degrees, with a collision offset and a ground point under it.</summary>
    static HitCandidate Mob(bool parts = false, Vector3 ground = default) => new()
    {
        Id = Target, Position = At, RotZ = Yaw, Body = SkillHit.NpcBody(100, 80, 120, At, Yaw), Kind = HitKind.Npc, Hp = 100,
        CollisionOffset = Offset, Ground = ground, Parts = parts,
    };

    static readonly HitCandidate Me = new()
    {
        Id = 42, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1,
    };

    static readonly Vector3 Extent = DamageHitEffects.NpcExtent(Offset, Yaw, 60f);

    static Vector3 Aim(SkillAttackData attack, MagicPathTable paths, HitCandidate mob, int hit = 0)
    {
        var m = new OwnTagMagics();
        var tags = new List<SkillDamageTarget> { new(7, Target, (byte)hit, Array.Empty<SkillDamageLink>()) };
        var objects = new[] { Me, mob };
        Assert.That(m.Add(null, attack, new CastRecord { CastId = 5 }, tags, T, paths, _ => Vector3.Zero, ownerId: 42, objects: objects),
            Is.EqualTo(1));
        return m.Flight(0).Target;
    }

    static SkillAttackData Attack(int cube, int method = 1)
    {
        var a = new SkillAttackData { AttackMethodType = method, MagicPathId = 600, CubeMagicPathId = cube };
        a.Range.Shape = 1; a.Range.Width = 100; a.Range.Distance = 200; a.Range.Height = 100;
        return a;
    }

    static MagicPathTable Paths(string move) =>
        new(XDocument.Parse("<ms2><type id=\"600\"><move vel=\"1800\" distance=\"810\" " + move + "/></type></ms2>"));

    [Test]
    public void TraceTargetOffsetPosReads()
    {
        Assert.That(Paths("traceTargetOffsetPos=\"1\"").Get(600, 0).TraceTargetOffsetPos, Is.True);
        Assert.That(Paths("").Get(600, 0).TraceTargetOffsetPos, Is.False, "XmlGetBool keeps the ctor's 0");
    }

    [Test]
    public void ATargetWithoutPartsIsFollowedAtItsPositionPlusExtent()
    {
        // magicdata.cpp:1481-1485: no cube path, FUN_141467100 finds no part: vf18 + vf37
        var p = Aim(Attack(0), Paths(""), Mob(ground: GroundAt));
        Assert.That(Vector3.Distance(p, At + Extent), Is.LessThan(1e-2f), $"{p} vs {At + Extent}");
    }

    [Test]
    public void ACubePathFollowsTheGroundPointUnlessTheRowTracesTheOffset()
    {
        // magicdata.cpp:1468-1478: a cube path attack without parts: traceTargetOffsetPos vf18 + vf37, else FUN_141678710
        // (the shadow ground point), its position when that is zero
        Assert.That(Aim(Attack(3), Paths(""), Mob(ground: GroundAt)), Is.EqualTo(GroundAt));
        Assert.That(Aim(Attack(3), Paths(""), Mob()), Is.EqualTo(At), "no ground point: the position");
        var p = Aim(Attack(3), Paths("traceTargetOffsetPos=\"1\""), Mob(ground: GroundAt));
        Assert.That(Vector3.Distance(p, At + Extent), Is.LessThan(1e-2f));
    }

    [Test]
    public void ATargetWithPartsIsFollowedAtItsPartCappedInHeight()
    {
        // FUN_141467100: the part's z at most the start's z plus the range's height and add z (parts not posed: the body centre stands in)
        var mob = Mob(parts: true, ground: GroundAt);
        var c = mob.Body.Center;
        var want = new Vector3(c.X, c.Y, MathF.Min(c.Z, 100f));
        foreach (int cube in new[] { 0, 3 })
            Assert.That(Vector3.Distance(Aim(Attack(cube), Paths("traceTargetOffsetPos=\"1\""), mob), want), Is.LessThan(1e-3f));
    }

    [Test]
    public void APosedTargetIsFollowedAtItsNearestPartWithZCappedBeforeMeasuring()
    {
        // FUN_141467100 (magicdata.cpp:2433-2449): each posed part centre, z capped first (here at 0 + 100), measured from
        // m_ptCurrent; the nearest wins. The high part is the nearest only once capped (900 -> 100); the body centre is none.
        var high = new Vector3(100, -80, 900);
        var parts = new[]
        {
            new HitBox { Center = At + new Vector3(0, 0, 30) },
            new HitBox { Center = high },
            new HitBox { Center = new Vector3(-600, 400, 10) },
        };
        var mob = Mob(parts: true, ground: GroundAt);
        mob.PartsPosed = true;
        mob.PartBoxes = parts;
        var want = new Vector3(high.X, high.Y, 100f);
        foreach (int cube in new[] { 0, 3 })
        {
            var p = Aim(Attack(cube), Paths("traceTargetOffsetPos=\"1\""), mob);
            Assert.That(Vector3.Distance(p, want), Is.LessThan(1e-3f), $"cube {cube}: {p} vs {want}");
        }
        // parts listed but not posed: the body centre stands in (STILL-OPEN in PartPoint)
        mob.PartsPosed = false;
        var c = mob.Body.Center;
        Assert.That(Vector3.Distance(Aim(Attack(0), Paths(""), mob), new Vector3(c.X, c.Y, MathF.Min(c.Z, 100f))), Is.LessThan(1e-3f));
    }

    /// <summary>
    /// Whole list: every skill attack of the data with a magic path, at each of its path's rows, aimed at an npc without
    /// parts: the point is the client's for its cube path and the row's traceTargetOffsetPos. Counted: the attacks, those
    /// with a cube path, the rows with traceTargetOffsetPos and the magics a magicControl skill does not make.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryAttacksMagicFollowsTheClientsTargetPoint(string env)
    {
        var packs = TestData.Packs(DataSets.DirOf(env));
        var tables = GameTables.Shared(packs, "en");
        var paths = tables.MagicPaths;
        int attacks = 0, cube = 0, offset = 0, cubeOffset = 0, skipped = 0, made = 0;
        var bad = new List<string>();
        var mob = Mob(ground: GroundAt);
        foreach (var skill in tables.Skills.Skills.Values)
        foreach (var level in skill.Levels)
        foreach (var motion in level.Motions)
        foreach (var a in motion.Attacks)
        {
            var first = paths.Get(a.MagicPathId, 0);
            if (first == null) continue;
            attacks++;
            if (a.CubeMagicPathId != 0) cube++;
            int control = skill.MagicControlEnable;
            if (!a.ArrowRecord && control == 2) { skipped++; continue; }
            for (int hit = 0; hit < 64; hit++)
            {
                var d = paths.Get(a.MagicPathId, hit);
                if (hit > 0 && ReferenceEquals(d, first)) break;
                if (d.TraceTargetOffsetPos) { offset++; if (a.CubeMagicPathId != 0) cubeOffset++; }
                var m = new OwnTagMagics();
                var tags = new List<SkillDamageTarget> { new(7, Target, (byte)hit, Array.Empty<SkillDamageLink>()) };
                if (m.Add(skill, a, new CastRecord { CastId = 5 }, tags, T, paths, _ => Vector3.Zero, ownerId: 42,
                        objects: new[] { Me, mob }) != 1) { bad.Add($"{skill.Id}: no magic"); continue; }
                made++;
                var want = a.CubeMagicPathId == 0 || d.TraceTargetOffsetPos ? At + Extent : GroundAt;
                var got = m.Flight(0).Target;
                if (Vector3.Distance(got, want) > 1e-2f) bad.Add($"{skill.Id} {a.MagicPathId}/{hit} cube {a.CubeMagicPathId}: {got} vs {want}");
            }
        }
        TestContext.Out.WriteLine($"{env}: attacks with a path {attacks}, cube {cube}, offsetPos rows {offset} (on cube {cubeOffset}), " +
            $"magicControl skipped {skipped}, magics {made}, wrong {bad.Count}");
        Assert.That(attacks, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
