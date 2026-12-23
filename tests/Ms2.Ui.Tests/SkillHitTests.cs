using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A skill attack's data (SkillAttackData::Load, Unk_RangeProperty::LoadElement, SkillArrow::Load), its area pick
/// (CBaseCollision::TestShape / Detect @0x1409fe460 / @0x1409fc6c0, StateSkill::FUN_1417e95a0) and the target records
/// (StateSkill::PickAttackTargets @0x1417f3180). Client space: z up, a caster at rotation z 0 faces -y.
/// </summary>
public class SkillHitTests
{
    static SkillAttackData Attack(string attack)
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + attack + "</motion></level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        return t.GetSkillData(100).GetLevelData(1).Motions[0].Attacks[0];
    }

    const string Box = "<attack point=\"Hit_01\" targetCount=\"5\"><range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\"/></attack>";

    static HitCandidate Pc(int id, float x, float y, bool owner = false) =>
        new() { Id = id, Position = new Vector3(x, y, 0), Body = SkillHit.PlayerBody(new Vector3(x, y, 0), 0), IsOwner = owner };

    static List<int> Detect(SkillAttackData a, float rotZ, params HitCandidate[] objs)
    {
        var rot = new Vector3(0, 0, rotZ);
        SkillHit.AreaPose(a, Vector3.Zero, rot, out var pos, out var r);
        var shape = SkillHitShape.Pose(a.Range, 0, pos, r);
        var list = new List<int>();
        SkillHit.Detect(shape, pos, r, a.Direction, a.Range.IncludeCaster != 0, false, objs, () => 0, list);
        return list;
    }

    [Test]
    public void TheAttackReadsItsPointRangeAndArrow()
    {
        var a = Attack("<attack point=\"Hit_01\" targetCount=\"3\" direction=\"5\" attackMethodType=\"1\">"
            + "<range rangeType=\"cylinder\" distance=\"200\" height=\"100\" width=\"50\" endWidth=\"60\" rangeAdd=\"0,10,5\""
            + " rangeOffset=\"1,50\" rangeZRotateDegree=\"45\" includeCaster=\"1\" applyTarget=\"2\" castTarget=\"4\"/>"
            + "<arrow overlap=\"1\" nonTarget=\"1\" bounceType=\"2\" bounceCount=\"3\" bounceRadius=\"150\" bounceOverlap=\"0\"/></attack>");
        Assert.That((a.Point, a.TargetCount, a.Direction, a.AttackMethodType), Is.EqualTo(("Hit_01", 3, 5, 1)));
        var r = a.Range;
        Assert.That((r.Shape, r.Distance, r.Height, r.Width, r.EndWidth), Is.EqualTo((2, 200f, 100f, 50f, 60f)));
        Assert.That(r.Add, Is.EqualTo(new Vector3(0, 10, 5)));
        Assert.That(r.Offset, Is.EqualTo(Vector3.Zero), "two parts: FUN_14028f060 gives the zero vector");
        Assert.That((r.ZRotateDegree, r.IncludeCaster, r.ApplyTarget, r.CastTarget), Is.EqualTo((45f, 1, 2, 4)));
        var w = a.Arrow;
        Assert.That((w.Overlap, w.IsNonTargetOne, w.BounceType, w.BounceCount, w.BounceRadius, w.BounceOverlap),
            Is.EqualTo((1, true, 2, 3, 150f, 0)));
        var d = Attack("<attack point=\"Hit_02\"/>");
        Assert.That((d.Direction, d.Range.Shape, d.Arrow.BounceOverlap), Is.EqualTo((3, 0, 1)), "the ctor defaults");
    }

    [Test]
    public void TheBoxHitsWhatIsInFrontNearestFirst()
    {
        // box 100 wide, 200 deep in front (-y); player bodies are 70 x 70 centred on their position
        var hits = Detect(Attack(Box), 0, Pc(4, 0, -230), Pc(2, 0, 150), Pc(3, 0, -260), Pc(1, 0, -150), Pc(5, 80, -100));
        Assert.That(hits, Is.EqualTo(new[] { 5, 1, 4 }), "sort mode 3: front distance up; 2 behind, 3 past the end, 5 overlaps the side");
    }

    [Test]
    public void TheBoxTurnsWithTheCaster()
    {
        // rotation z 90: forward is +x
        var hits = Detect(Attack(Box), 90, Pc(1, 0, -150), Pc(2, 150, 0));
        Assert.That(hits, Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void TheOffsetRunsAlongTheCastersForward()
    {
        var a = Attack("<attack><range rangeType=\"box\" distance=\"100\" height=\"100\" width=\"100\" rangeOffset=\"0,300,0\"/></attack>");
        SkillHit.AreaPose(a, new Vector3(10, 20, 30), new Vector3(0, 0, 90), out var pos, out _);
        Assert.That(Vector3.Distance(pos, new Vector3(310, 20, 30)), Is.LessThan(1e-3f));
        Assert.That(Detect(a, 0, Pc(1, 0, -150), Pc(2, 0, -350)), Is.EqualTo(new[] { 2 }), "the area starts 300 ahead");
        var keep = Attack("<attack attackMethodType=\"1\"><range rangeType=\"box\" distance=\"100\" rangeOffset=\"0,300,0\"/></attack>");
        SkillHit.AreaPose(keep, Vector3.Zero, Vector3.Zero, out pos, out _);
        Assert.That(pos, Is.EqualTo(Vector3.Zero), "attackMethodType 1 keeps the area at the caster");
    }

    [Test]
    public void TheCasterIsSkippedUnlessTheRangeIncludesIt()
    {
        Assert.That(Detect(Attack(Box), 0, Pc(9, 0, 0, owner: true), Pc(1, 0, -150)), Is.EqualTo(new[] { 1 }));
        var inc = Attack("<attack><range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" includeCaster=\"1\"/></attack>");
        Assert.That(Detect(inc, 0, Pc(1, 0, -150), Pc(9, 0, 900, owner: true)), Is.EqualTo(new[] { 9, 1 }),
            "the caster goes first without its own hit test");
    }

    [Test]
    public void TheCylinderHitsByDistanceToTheBodyNearestFirst()
    {
        var a = Attack("<attack><range rangeType=\"cylinder\" distance=\"100\" height=\"100\"/></attack>");
        // body half width 35: 120 away is 85 from the box, 150 away is 115
        var hits = Detect(a, 0, Pc(3, 0, 150), Pc(1, 120, 0), Pc(2, 0, 50));
        Assert.That(hits, Is.EqualTo(new[] { 2, 1 }));
        var high = new HitCandidate { Id = 4, Body = SkillHit.PlayerBody(new Vector3(0, 0, 200), 0) };
        Assert.That(Detect(a, 0, high), Is.Empty, "the body's bottom is above the cylinder's top");
    }

    [Test]
    public void ARidingPlayerIsHitByItsRideeBox()
    {
        // PCBase::vfunc_26 answers the ridee's box while riding (pcbase.cpp:969-974): a mount's collision row, not the
        // player's own 70 wide box
        var a = Attack("<attack><range rangeType=\"cylinder\" distance=\"100\" height=\"100\"/></attack>");
        var at = new Vector3(200, 0, 0);
        var walking = new HitCandidate { Id = 1, Position = at, Body = SkillHit.PlayerBody(at, 0) };
        Assert.That(Detect(a, 0, walking), Is.Empty, "the player's box side is 165 away");
        var riding = new HitCandidate { Id = 1, Position = at, Body = SkillHit.RideeBody(300, 200, 250, at, 0) };
        Assert.That(Detect(a, 0, riding), Is.EqualTo(new[] { 1 }), "a 300 wide ridee box's side is 50 away");
        var turned = SkillHit.RideeBody(300, 200, 250, at, 90);
        var npc = SkillHit.NpcBody(300, 200, 250, at, 90);
        Assert.That((turned.Center, turned.Extents, turned.MinZ, turned.MaxZ), Is.EqualTo((npc.Center, npc.Extents, npc.MinZ, npc.MaxZ)),
            "Ridee::vfunc_10 builds the box as an npc's: (width, depth / 2, height), add (0, depth / 2, 0)");
    }

    static Ms2.Formats.World.NpcRow BoxRow(int width, int depth, int height, int widthOffset = 0, int depthOffset = 0, int heightOffset = 0) => new()
    {
        Id = 1, CollisionShape = "box", CollisionWidth = width, CollisionDepth = depth, CollisionHeight = height,
        CollisionWidthOffset = widthOffset, CollisionDepthOffset = depthOffset, CollisionHeightOffset = heightOffset,
    };

    static HitCandidate NpcAt(Ms2.Formats.World.NpcRow row, Vector3 at, float rotZ = 0, float scale = 1f, Vector3? bound = null, float lift = 0f) =>
        new() { Id = row.Id, Position = at, Kind = HitKind.Npc, Body = SkillHit.NpcBody(row, at, rotZ, scale, bound, lift) };

    const string Reach100 = "<attack><range rangeType=\"cylinder\" distance=\"100\" height=\"100\"/></attack>";

    [Test]
    public void AScaledNpcIsHitByItsScaledBox()
    {
        // GameObject::vfunc_50 (gameobject.cpp:1030) poses the box at GetScale: CBoxCollision::vfunc_3 scales the bounds' extents
        var row = BoxRow(100, 100, 100);
        var at = new Vector3(200, 0, 0);
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, at)), Is.Empty, "scale 1: the side is 150 away");
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, at, scale: 3f)), Is.EqualTo(new[] { 1 }), "scale 3: the side is 50 away");
        var b = SkillHit.NpcBody(row, at, 0, 3f, null, 0f);
        Assert.That((b.Extents, b.Center, b.MinZ, b.MaxZ), Is.EqualTo((new Vector3(150, 150, 150), new Vector3(200, 0, 150), 0f, 300f)),
            "the box grows from the feet");
        Assert.That(b.Height, Is.EqualTo(100f), "vfunc_6: the height without the scale");
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, new Vector3(140, 0, 0))), Is.EqualTo(new[] { 1 }), "scale 1: 90 away");
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, new Vector3(140, 0, 0), scale: 0.5f)), Is.Empty, "scale 0.5: 115 away");
        Assert.That(SkillHit.NpcBody(row, at, 0, 0.5f, null, 0f).Extents, Is.EqualTo(new Vector3(25, 25, 25)), "a small npc's box shrinks");
    }

    [Test]
    public void AnNpcsCollisionOffsetsMoveItsBoxAndAreNotScaled()
    {
        // CNpc::vfunc_51 (unit_14108e1e0_npcactorandvibrate.cpp:2231): turned by rotZ - 180 degrees
        var row = BoxRow(100, 100, 100, widthOffset: 120, heightOffset: 40);
        var at = new Vector3(200, 0, 0);
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, at)), Is.EqualTo(new[] { 1 }), "facing 0 the offset is -x: the side is 30 away");
        Assert.That(Detect(Attack(Reach100), 0, NpcAt(row, at, rotZ: 180)), Is.Empty, "turned round it is +x: 270 away");
        var b = SkillHit.NpcBody(row, at, 0, 2f, null, 0f);
        Assert.That(b.Center.X, Is.EqualTo(80f).Within(1e-3f), "the scale leaves the offset as it is");
        Assert.That((b.MinZ, b.MaxZ), Is.EqualTo((40f, 240f)), "the height offset is not scaled either");
        b = SkillHit.NpcBody(BoxRow(100, 100, 100, depthOffset: 60), Vector3.Zero, 0, 1f, null, 0f);
        Assert.That(b.Center.Y, Is.EqualTo(-60f).Within(1e-3f), "a depth offset is to the front (-y at 0 degrees)");
    }

    [Test]
    public void ABoundNpcsBoxIsAtItsOwner()
    {
        // CNpc::vfunc_51 (:2217-2222): the owner's position minus the npc's, unturned, without offsets and lift
        var row = BoxRow(100, 100, 100, widthOffset: 500);
        var at = new Vector3(900, 0, 0);
        var npc = NpcAt(row, at, rotZ: 90, bound: new Vector3(-850, 0, 10), lift: 70f);
        Assert.That(Detect(Attack(Reach100), 0, npc), Is.EqualTo(new[] { 1 }), "hit where its owner is");
        Assert.That((npc.Body.Center.X, npc.Body.MinZ), Is.EqualTo((50f, 10f)));
    }

    [Test]
    public void ALiftedNpcsBoxIsLifted()
    {
        // m_unk_108, the sequence's height, is in vfunc_51's z with offsets and without
        var up = NpcAt(BoxRow(100, 100, 100), new Vector3(50, 0, 0), lift: 150f);
        Assert.That(Detect(Attack(Reach100), 0, up), Is.Empty, "150 up it is above the 100 high area");
        Assert.That((up.Body.MinZ, up.Body.MaxZ), Is.EqualTo((150f, 250f)));
        var b = SkillHit.NpcBody(BoxRow(100, 100, 100, heightOffset: -30), Vector3.Zero, 0, 2f, null, 150f);
        Assert.That((b.MinZ, b.MaxZ), Is.EqualTo((120f, 320f)), "the lift adds to the height offset, unscaled");
    }

    [Test]
    public void AScaledRideesBoxIsScaled()
    {
        // Ridee's GetScale is its riding row's (ridee.cpp:434) times the buff list's
        var b = SkillHit.RideeBody(100, 60, 80, new Vector3(10, 0, 5), 0, 1.5f);
        Assert.That((b.Extents, b.MinZ, b.MaxZ), Is.EqualTo((new Vector3(75, 45, 60), 5f, 125f)));
    }

    [Test]
    public void ARideesBoxIsLiftedByTheRideesSequence()
    {
        // GameObject::vfunc_51 (gameobject.cpp:1044-1049) on the ridee: its own m_unk_108, not scaled
        var b = SkillHit.RideeBody(100, 60, 80, new Vector3(10, 0, 5), 0, 1.5f, 40f);
        Assert.That((b.MinZ, b.MaxZ, b.Center.X), Is.EqualTo((45f, 165f, 10f)));
    }

    [Test]
    public void APlayersBoxHasItsBuffScaleAndItsLift()
    {
        // PC::vfunc_52 (pc.cpp:1121) sets GetScale and GameObject::vfunc_50 poses the box with it and vfunc_51's lift
        var b = SkillHit.PlayerBody(new Vector3(200, 0, 10), 0, 2f, 30f);
        Assert.That((b.Extents, b.MinZ, b.MaxZ), Is.EqualTo((new Vector3(70, 70, 150), 40f, 340f)));
        Assert.That(b.Height, Is.EqualTo(150f), "vfunc_6: the height without the scale");
        var at = new Vector3(160, 0, 0);
        var small = new HitCandidate { Id = 1, Position = at, Body = SkillHit.PlayerBody(at, 0) };
        var big = new HitCandidate { Id = 1, Position = at, Body = SkillHit.PlayerBody(at, 0, 2f) };
        Assert.That(Detect(Attack(Reach100), 0, small), Is.Empty, "the side is 125 away");
        Assert.That(Detect(Attack(Reach100), 0, big), Is.EqualTo(new[] { 1 }), "at scale 2 it is 90 away");
    }

    [Test]
    public void ABodysLineStandsInItsBox()
    {
        var at = new Vector3(100, 200, 30);
        SkillHit.BodyLine(NpcAt(BoxRow(100, 100, 100, depthOffset: 60), at, scale: 2f, lift: 25f), out var foot, out var head);
        Assert.That(Vector3.Distance(foot, new Vector3(100, 140, 55)), Is.LessThan(1e-3f), $"moved 60 to the front and lifted 25: {foot}");
        Assert.That(Vector3.Distance(head, new Vector3(100, 140, 255)), Is.LessThan(1e-3f), $"{head}");
        SkillHit.BodyLine(NpcAt(BoxRow(100, 100, 100, heightOffset: -500), at), out foot, out head);
        Assert.That((foot.Z, head.Z), Is.EqualTo((30f, 80f)), "a box under the ground: 50 units up from the position");
    }

    [Test]
    public void SideSortAndFacingSortOrderTheHits()
    {
        string wide = "<range rangeType=\"box\" distance=\"300\" height=\"100\" width=\"600\"/>";
        // right axis at rotation 0 is -x
        var left = Detect(Attack("<attack direction=\"1\">" + wide + "</attack>"), 0, Pc(1, -100, -100), Pc(2, 100, -100), Pc(3, 0, -100));
        Assert.That(left, Is.EqualTo(new[] { 2, 3, 1 }), "mode 1: the side distance up");
        var right = Detect(Attack("<attack direction=\"2\">" + wide + "</attack>"), 0, Pc(1, -100, -100), Pc(2, 100, -100), Pc(3, 0, -100));
        Assert.That(right, Is.EqualTo(new[] { 1, 3, 2 }));
        var facing = Detect(Attack("<attack direction=\"5\">" + wide + "</attack>"), 0, Pc(1, 200, -50), Pc(2, 0, -200), Pc(3, 100, -100));
        Assert.That(facing, Is.EqualTo(new[] { 2, 3, 1 }), "mode 5: the most in front first");
    }

    [Test]
    public void SortModeZeroShufflesFromTheEnd()
    {
        var a = Attack("<attack direction=\"0\"><range rangeType=\"box\" distance=\"300\" height=\"100\" width=\"600\"/></attack>");
        SkillHit.AreaPose(a, Vector3.Zero, Vector3.Zero, out var pos, out var r);
        var shape = SkillHitShape.Pose(a.Range, 0, pos, r);
        var list = new List<int>();
        var rolls = new Queue<int>(new[] { 0, 0 });
        SkillHit.Detect(shape, pos, r, 0, false, false, new[] { Pc(1, -100, -100), Pc(2, 0, -100), Pc(3, 100, -100) },
            rolls.Dequeue, list);
        // i 2 swaps with 0, then i 1 swaps with 0
        Assert.That(list, Is.EqualTo(new[] { 2, 3, 1 }));
    }

    static List<(int Target, byte Hit)> Pick(SkillAttackData a, IReadOnlyList<int> hits, params int[] rolls)
    {
        long serial = 0;
        var q = new Queue<int>(rolls);
        var tags = new List<SkillDamageTarget>();
        SkillHit.PickTargets(a, a.ArrowRecord, hits, q.Dequeue, () => ++serial, tags);
        Assert.That(tags.Select(t => t.Serial), Is.EqualTo(Enumerable.Range(1, tags.Count).Select(i => (long)i)), "a new serial each");
        return tags.Select(t => (t.TargetId, t.Hit)).ToList();
    }

    [Test]
    public void TheTargetCountCutsTheHitsAndOverlapRepeatsThem()
    {
        Assert.That(Pick(Attack("<attack targetCount=\"2\"/>"), new[] { 7, 8, 9 }),
            Is.EqualTo(new[] { (7, (byte)0), (8, (byte)1) }));
        Assert.That(Pick(Attack("<attack targetCount=\"4\"><arrow overlap=\"1\"/></attack>"), new[] { 7, 8 }, 5, 2),
            Is.EqualTo(new[] { (7, (byte)0), (8, (byte)1), (8, (byte)2), (7, (byte)3) }), "rand() % 2 picks the repeats");
        Assert.That(Pick(Attack("<attack targetCount=\"3\"/>"), new[] { 7 }), Is.EqualTo(new[] { (7, (byte)0) }));
    }

    [Test]
    public void TargetlessRecordsFillTheCountOrStandForANonTargetArrow()
    {
        Assert.That(Pick(Attack("<attack targetCount=\"3\" attackMethodType=\"1\"/>"), new[] { 7 }),
            Is.EqualTo(new[] { (7, (byte)0), (0, (byte)1), (0, (byte)2) }));
        Assert.That(Pick(Attack("<attack targetCount=\"3\"><arrow nonTarget=\"1\"/></attack>"), null),
            Is.EqualTo(new[] { (0, (byte)0) }));
    }

    static HitCandidate Foe(int id, float x, float y) =>
        new() { Id = id, Position = new Vector3(x, y, 0), Body = SkillHit.PlayerBody(new Vector3(x, y, 0), 0), Team = 1, Hp = 100 };

    static SkillAttackData Bouncer(string arrow) =>
        Attack("<attack targetCount=\"1\"><range applyTarget=\"1\"/><arrow bounceCount=\"3\" bounceRadius=\"300\" " + arrow + "/></attack>");

    static List<SkillDamageTarget> PickChain(SkillAttackData a, int[] hits, HitCandidate[] objects, params int[] rolls)
    {
        long serial = 0;
        var q = new Queue<int>(rolls);
        var tags = new List<SkillDamageTarget>();
        SkillHit.PickTargets(a, a.ArrowRecord, hits, q.Dequeue, () => ++serial, tags, objects);
        return tags;
    }

    static (long, int, byte)[] Links(SkillDamageTarget t) => t.Links.Select(l => (l.Serial, l.TargetId, l.Bounce)).ToArray();

    [Test]
    public void TheBounceChainHopsToTheNearestTargetNotYetHit()
    {
        var me = new HitCandidate { Id = 1, IsOwner = true, Position = new Vector3(0, 1000, 0), Hp = 100 };
        // from 10: 11 is 100 away, 12 150, 13 350 (out); from 12, 13 is 200 away; 14 is out of every radius
        var objs = new[] { me, Foe(10, 0, 0), Foe(11, 100, 0), Foe(12, -150, 0), Foe(13, -350, 0), Foe(14, 2000, 0) };
        var tags = PickChain(Bouncer("bounceType=\"1\""), new[] { 10 }, objs);
        Assert.That(tags.Count, Is.EqualTo(1));
        Assert.That(Links(tags[0]), Is.EqualTo(new[] { (2L, 11, (byte)1), (3L, 12, (byte)2), (4L, 13, (byte)3) }),
            "the root takes serial 1, each bounce the next; no target is hit twice");
        Assert.That(tags[0].Links.All(l => l.Hit == 0));
        var none = PickChain(Bouncer("bounceType=\"1\""), new[] { 14 }, objs);
        Assert.That(none[0].Links, Is.Empty, "nothing else within the radius");
    }

    [Test]
    public void BounceTypeZeroWithOverlapMayHitTheLastTargetAgain()
    {
        var me = new HitCandidate { Id = 1, IsOwner = true, Position = new Vector3(0, 1000, 0), Hp = 100 };
        var objs = new[] { me, Foe(10, 0, 0), Foe(11, 100, 0) };
        // type 0, overlap 1: nothing is removed, the nearest found (the last hit itself, distance 0) comes first
        var tags = PickChain(Bouncer(""), new[] { 10 }, objs);
        Assert.That(Links(tags[0]).Select(l => l.Item2), Is.EqualTo(new[] { 10, 10, 10 }));
        var no = PickChain(Bouncer("bounceOverlap=\"0\""), new[] { 10 }, objs);
        Assert.That(Links(no[0]).Select(l => l.Item2), Is.EqualTo(new[] { 11 }), "overlap 0 drops the chain's targets");
    }

    [Test]
    public void BounceTypeTwoStartsOverWhenEveryFoundTargetIsInTheChain()
    {
        var me = new HitCandidate { Id = 1, IsOwner = true, Position = new Vector3(0, 1000, 0), Hp = 100 };
        var objs = new[] { me, Foe(10, 0, 0), Foe(11, 100, 0), Foe(12, 150, 0) };
        // bounce 1: 11; bounce 2 from 11: 12; bounce 3 from 12: all found are in the chain, so the chain empties, 12 is
        // dropped and [11, 10] (by distance) is shuffled: i 0 swaps with 1 % 2 = 1, i 1 with 0 % 2 = 0, giving [11, 10]
        var tags = PickChain(Bouncer("bounceType=\"2\""), new[] { 10 }, objs, 1, 0);
        Assert.That(Links(tags[0]).Select(l => l.Item2), Is.EqualTo(new[] { 11, 12, 11 }));
        var one = new[] { me, Foe(10, 0, 0), Foe(11, 100, 0) };
        var t1 = PickChain(Bouncer("bounceType=\"2\""), new[] { 10 }, one, 0);
        Assert.That(Links(t1[0]).Select(l => l.Item2), Is.EqualTo(new[] { 11, 10, 11 }),
            "from 11 both found are in the chain: start over without 11, so 10; then the chain is [10] and 11 is new again");
    }

    [Test]
    public void ChainsTakeSerialsBeforeTheTargetlessRecords()
    {
        var me = new HitCandidate { Id = 1, IsOwner = true, Position = new Vector3(0, 1000, 0), Hp = 100 };
        var objs = new[] { me, Foe(10, 0, 0), Foe(11, 100, 0), Foe(20, 0, 5000), Foe(21, 100, 5000) };
        var a = Attack("<attack targetCount=\"3\" attackMethodType=\"1\"><range applyTarget=\"1\"/>"
            + "<arrow bounceType=\"1\" bounceCount=\"1\" bounceRadius=\"300\"/></attack>");
        var tags = PickChain(a, new[] { 10, 20 }, objs);
        Assert.That(tags.Select(t => (t.Serial, t.TargetId)), Is.EqualTo(new[] { (1L, 10), (2L, 20), (5L, 0) }));
        Assert.That(Links(tags[0]), Is.EqualTo(new[] { (3L, 11, (byte)1) }));
        Assert.That(Links(tags[1]), Is.EqualTo(new[] { (4L, 21, (byte)1) }));
    }

    const string Frustum = "<attack point=\"Hit_01\" targetCount=\"5\"><range rangeType=\"frustum\" distance=\"800\" height=\"150\" width=\"150\" endWidth=\"300\" applyTarget=\"1\"/></attack>";

    [Test]
    public void TheFrustumHitsWhatIsAheadWithinItsConeAndNotWhatIsBehindOrBeside()
    {
        var a = Attack(Frustum);
        Assert.That(a.Range.Shape, Is.EqualTo(3));
        // a caster at rotation z 0 faces -y; the cone opens from half width 75 at the caster to 150 at 800 ahead
        var hit = Detect(a, 0, Pc(10, 0, -70), Pc(11, 0, -700), Pc(12, 0, 70), Pc(13, 400, -300), Pc(14, 0, -900), Pc(15, 100, -400));
        Assert.That(hit, Is.EquivalentTo(new[] { 10, 11, 15 }), "ahead on the line and inside the widening cone; behind, beside and beyond the depth are out");
        Assert.That(Detect(a, 90, Pc(20, 70, 0), Pc(21, -70, 0)), Is.EqualTo(new[] { 20 }),
            "turned a quarter, the cone follows the facing");
    }

    [Test]
    public void TheFrustumsZSpanSeedsItsMaxWithTheSmallestPositiveFloat()
    {
        var r = Attack(Frustum).Range;
        // posed 1000 below z 0 with a body at 0: every frustum corner is below zero, the client's GetMaxZ reads FLT_MIN
        // there (above the body's bottom at 0) and the z test passes
        var shape = SkillHitShape.Pose(r, 0, new Vector3(0, 0, -1000), Vector3.Zero);
        Assert.That(shape.Intersects(SkillHit.PlayerBody(new Vector3(0, -70, 0), 0)), Is.True);
    }

    [Test]
    public void TheFrustumTakesRangeAddAndMissesABodyAboveOrBelowItsHeight()
    {
        var r = Attack(Frustum).Range;
        var body = SkillHit.PlayerBody(new Vector3(0, -70, 0), 0);
        Assert.That(SkillHitShape.Pose(r, 0, Vector3.Zero, Vector3.Zero).Intersects(body), Is.True);
        Assert.That(SkillHitShape.Pose(r, 0, new Vector3(0, 0, 1000), Vector3.Zero).Intersects(body), Is.False, "the frustum is far above the body");
        Assert.That(SkillHitShape.Pose(r, 0, new Vector3(0, 0, -1000), Vector3.Zero).Intersects(body), Is.True,
            "below z 0 the client's max z is FLT_MIN, still above the body's bottom at 0: the z test passes, as in the client");
        // rangeAdd.y moves the near plane back by 200: a body 100 behind the caster is inside now, and not without it
        var behind = SkillHit.PlayerBody(new Vector3(0, 100, 0), 0);
        var add = Attack(Frustum.Replace("applyTarget", "rangeAdd=\"0,200,0\" applyTarget")).Range;
        Assert.That(SkillHitShape.Pose(r, 0, Vector3.Zero, Vector3.Zero).Intersects(behind), Is.False);
        Assert.That(SkillHitShape.Pose(add, 0, Vector3.Zero, Vector3.Zero).Intersects(behind), Is.True);
    }

    [Test]
    public void TheHoleCylinderHitsTheRingAndNotTheHoleOrWhatIsOutside()
    {
        var a = Attack("<attack point=\"Hit_01\" targetCount=\"5\"><range rangeType=\"hole_cylinder\" distance=\"0\" height=\"100\" width=\"300\" endWidth=\"600\" applyTarget=\"1\"/></attack>");
        Assert.That(a.Range.Shape, Is.EqualTo(4));
        // the ring is 300 to 600 from the caster; a player body is a box 70 wide
        var hit = Detect(a, 0, Pc(10, 0, -450), Pc(11, 450, 0), Pc(13, 0, -100), Pc(14, 0, -900), Pc(15, 0, -310));
        Assert.That(hit, Is.EquivalentTo(new[] { 10, 11, 15 }), "inside the ring on any side; the hole and beyond the outer radius are out");
    }

    [Test]
    public void TheHoleCylinderSegmentBranchAndTheCentredBody()
    {
        var a = Attack("<attack point=\"Hit_01\" targetCount=\"5\"><range rangeType=\"hole_cylinder\" distance=\"0\" height=\"100\" width=\"300\" endWidth=\"600\" applyTarget=\"1\"/></attack>");
        // 640 and 660 from the ring centre: the body (70 wide) has no corner inside the 600 outer radius, so only the segment test
        // can take it: 5 and 25 from the outer end, squared against min(150, 300) = 150
        var hit = Detect(a, 0, Pc(20, 640, 0), Pc(21, 660, 0), Pc(22, 0, 0));
        Assert.That(hit, Is.EquivalentTo(new[] { 20, 22 }), "the near body by the segment test, the centred body by the zero axis; 660 is out");
    }

    [Test]
    public void ANodeBoxTakesItsRowOffsetAfterTheFlippedCentreAndTurnsWithItsNode()
    {
        // CNpc::BuildCollision (npcactorandvibrate.cpp:1659-1671): size (vx, vy/2, vz), add (0, vy/2, 0), m_ptDir the offset;
        // CBoxCollision::vfunc_2 (boxcollision.cpp:30-49): centre (0, 0, vz/2) with y negated, plus m_ptDir, turned, plus the node
        var b = SkillHit.NodeBox(new Vector3(100, 60, 200), new Vector3(0, -75, -150), new Vector3(10, 20, 30),
            Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        Assert.That((b.Center, b.Extents, b.MinZ, b.MaxZ), Is.EqualTo((new Vector3(10, -55, -20), new Vector3(50, 30, 100), -120f, 80f)));
        var turned = SkillHit.NodeBox(new Vector3(100, 60, 200), new Vector3(0, -75, -150), new Vector3(10, 20, 30),
            Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ);
        Assert.That(turned.Center, Is.EqualTo(new Vector3(85, 20, -20)), "the offset turns with the node");
    }

    [Test]
    public void ACorpseBoxRunsFromMinusAddedToItsDepthAndTurnsByTheRotationOfItsDeathSequence()
    {
        // CNpc::vfunc_125 (:2136-2143): FUN_141670fd0(size(width, depth, height), offset(0, added, 0)), the same box maker as the
        // body box's (BuildCollision :1650: depth / 2 with offset depth / 2), so the box runs from -added to depth on its y
        // (front -y); vfunc_50 (:2180-2197) poses it at the npc turned by the rotation entry
        var box = SkillHit.CorpseBody(500, 470, 150, 115, new Vector3(10, 20, 30), 0);
        Assert.That((box.Center, box.Extents), Is.EqualTo((new Vector3(10, -157.5f, 105), new Vector3(250, 292.5f, 75))));
        var turned = SkillHit.CorpseBody(500, 470, 150, 115, new Vector3(10, 20, 30), 180);
        Assert.That(Vector3.Distance(turned.Center, new Vector3(10, 197.5f, 105)), Is.LessThan(1e-3f), $"turned {turned.Center}");
        var body = SkillHit.NpcBody(500, 470, 150, new Vector3(10, 20, 30), 0);
        Assert.That((body.Center.Y, body.Extents.Y), Is.EqualTo((20f, 235f)), "the body box is centred on the npc");
        // the rotation entry: Dead_A 0, Dead_B 1, Dead_C 2, any other 0, clamped to the last; none placed for an empty list
        int[] rot = { 345, 10, 20 };
        Assert.That(new[] { "Dead_A", "Dead_B", "Dead_C", "Dead_Idle_A", null }.Select(a => SkillHit.CorpseRotation(rot, a)),
            Is.EqualTo(new int?[] { 345, 10, 20, 345, 345 }));
        Assert.That(SkillHit.CorpseRotation(new[] { 345 }, "Dead_C"), Is.EqualTo(345), "clamped to the only entry");
        Assert.That(SkillHit.CorpseRotation(System.Array.Empty<int>(), "Dead_A"), Is.Null, "an empty list places nothing");
    }

    [Test]
    public void ACorpseBoxIsLiftedByThePlayingSequencesHeightAndNotPlacedWithoutARotationList()
    {
        // CNpc::vfunc_50 (:2183-2208): vfunc_3(pos + (0, 0, m_unk_108), rot + (0, 0, nRot)); nCount 0 returns first
        var row = new Ms2.Formats.World.NpcRow { CorpseHitAble = true, CorpseWidth = 500, CorpseDepth = 470, CorpseHeight = 150, CorpseAdded = 115, CorpseRotation = new[] { 345, 10 } };
        var pos = new Vector3(10, 20, 30);
        var flat = SkillHit.CorpsePlaced(row, "Dead_A", pos, 0, 0);
        var lifted = SkillHit.CorpsePlaced(row, "Dead_A", pos, 0, 40);
        Assert.That(flat.HasValue && lifted.HasValue, "a row with a rotation list places its box");
        Assert.That(lifted.Value.Center - flat.Value.Center, Is.EqualTo(new Vector3(0, 0, 40)), "lifted by the height on z only");
        Assert.That((lifted.Value.MinZ, lifted.Value.MaxZ), Is.EqualTo((70f, 220f)));
        Assert.That(Vector3.Distance(SkillHit.CorpsePlaced(row, "Dead_B", pos, 0, 0)!.Value.Center,
            SkillHit.CorpseBody(500, 470, 150, 115, pos, 10).Center), Is.LessThan(1e-3f), "Dead_B turns by the second entry");
        // a synthetic row with <corpse hitAble> and an empty rotation list: no box for any death sequence or lift
        var bare = new Ms2.Formats.World.NpcRow { CorpseHitAble = true, CorpseWidth = 500, CorpseDepth = 470, CorpseHeight = 150, CorpseAdded = 115 };
        Assert.That(new[] { "Dead_A", "Dead_B", "Dead_C", null }.Select(a => SkillHit.CorpsePlaced(bare, a, pos, 90, 40).HasValue),
            Is.All.False, "an empty rotation list places nothing");
    }

    [Test]
    public void ASequencesHeightFromGroundIsItsFirstNonZeroHeightKey()
    {
        // AddItemText (animationcallbackmanager.cpp:275-309): while the height is 0, a text starting "HeightFromGround_" sets
        // it to atof of the rest; "start" and "end" are skipped, the keys are walked in key order (not time order)
        (double, string)[] K(params string[] t) => t.Select((x, n) => (n * 0.1, x)).ToArray();
        Assert.That(SkillHit.HeightFromGround(K("start", "HeightFromGround_0", "HeightFromGround_35.5", "HeightFromGround_80", "end")), Is.EqualTo(35.5f));
        Assert.That(SkillHit.HeightFromGround(new[] { (0.9, "HeightFromGround_-12"), (0.1, "HeightFromGround_50") }), Is.EqualTo(-12f), "key order, not time order");
        Assert.That(SkillHit.HeightFromGround(K("HeightFromGround_ 20cm")), Is.EqualTo(20f), "atof: leading space, the number prefix");
        Assert.That(SkillHit.HeightFromGround(K("HeightFromGround_1e2")), Is.EqualTo(100f));
        Assert.That(SkillHit.HeightFromGround(K("heightfromground_30", "xHeightFromGround_30", "HeightFromGround_abc", "Attack")), Is.EqualTo(0f), "case and prefix match, no number: 0");
        Assert.That(SkillHit.HeightFromGround(null), Is.EqualTo(0f));
    }

    [Test]
    public void ACorpseHitPlaysTheDamageSequenceOfItsDeathSequence()
    {
        // StateDeadNPC::vfunc_6 (statedead.cpp:273-283)
        Assert.That(new[] { "Dead_A", "Dead_Idle_A", "Dead_B", "Dead_C", "Dead_Idle_B", null }.Select(SkillHit.CorpseHitSequence),
            Is.EqualTo(new[] { "Dead_Damg_A", "Dead_Damg_A", "Dead_Damg_B", null, null, null }));
    }

    static HitCandidate NodeNpc(int id, float x, float y, params Vector3[] parts) => new()
    {
        Id = id, Position = new Vector3(x, y, 0), Body = SkillHit.NpcBody(50, 50, 100, new Vector3(x, y, 0), 0), Kind = HitKind.Npc,
        Parts = parts != null, PartsPosed = parts != null,
        PartBoxes = parts?.Select(p => SkillHit.NodeBox(new Vector3(20, 20, 100), Vector3.Zero, p, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ)).ToArray(),
    };

    [Test]
    public void AnNpcWithPosedPartsIsHitByThemAndNotByItsBody()
    {
        // CBaseCollision::Detect (basecollision.cpp:259-276): vfunc_27's boxes when there are any, a miss when none is hit;
        // the body box (vfunc_26) only without them
        var far = new Vector3(1000, 1000, 0);
        var hit = Detect(Attack(Box), 0,
            NodeNpc(1, 0, -100, far),                       // body in the area, its part out
            NodeNpc(2, 1000, 1000, new Vector3(0, -100, 0)), // body out, its part in
            NodeNpc(3, 0, -100, new Vector3[0]),            // posed, but no node found: nothing to hit
            NodeNpc(4, 0, -100, far) with { PartsPosed = false }); // not posed (a placeholder): the body stands in
        Assert.That(hit, Is.EquivalentTo(new[] { 2, 4 }));
    }

    [Test]
    public void ThePartHitGivesTheSortMetric()
    {
        // kHit's metric is the box TestShape hit (basecollision.cpp:268-271): sort mode 3 orders by the part's front distance
        var a = Attack("<attack direction='3' targetCount='5'><range rangeType='box' distance='300' height='100' width='100'/></attack>");
        var near = NodeNpc(5, 0, -50, new Vector3(0, -200, 0));
        var deep = NodeNpc(6, 0, -200, new Vector3(0, -60, 0));
        Assert.That(Detect(a, 0, near, deep), Is.EqualTo(new[] { 6, 5 }));
        Assert.That(Detect(a, 0, near with { PartsPosed = false }, deep with { PartsPosed = false }), Is.EqualTo(new[] { 5, 6 }),
            "by their bodies without the parts");
    }
}
