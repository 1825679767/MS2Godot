using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The magic control skills (skill.xml basic &lt;magicControl enable&gt;, Unk_SkillBlock150::Load, skillleveldata.cpp:653-662):
/// the server's guide object of type 2 (CSkillMagicControlGuide, cubecraft_1.cpp:1278-1460) is the point their arrow magics
/// follow (CMagic::FUN_14145ec50 / FUN_1414607e0), the local player steers it (StateSkillMagicControl::vfunc_3,
/// stateskillmagiccontrol.cpp:83-100) within the row's maxDistance at its moveSpeed, and the magic ends a second after the
/// guide is gone (FUN_141463fb0) or at once on the guide's remove (RemoveCasterModels(tag, 1, 1)). Client space: z up.
/// </summary>
[DataFixture]
public class SkillMagicControlTests
{
    const int T = 1000;
    const uint IonCannon = 10600211;
    const long Tag = 0x5501;
    const int Me = 42;
    static readonly Vector3 At = new(100, 200, 30);
    static readonly Vector3 Facing = new(0, 1, 0);

    static readonly HitCandidate[] Objects =
    {
        new() { Id = Me, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1 },
    };

    static readonly MagicOwner Owner = new(Vector3.Zero, 0, true, false, false, Pc: true);

    static readonly PerDataSet<GameTables> tablesBySet = new();
    static GameTables Tables(string env) => tablesBySet.Value ??= GameTables.Shared(PackSet.Shared(DataSets.DirOf(env)), "en");

    static void Tick(OwnTagMagics m, int now, List<MagicEndEffect> fx = null) =>
        m.Tick(now, 0, Owner, Objects, null, null, null, () => 0, null, endEffects: fx);

    /// <summary>The ion cannon's first level's magic control attack (motion, attack) and the guide magic block the server's
    /// create carries for it: tag id, skill, level, motion as the source level, attack as the source index, one tag of hit 0.</summary>
    static (SkillData Skill, GuideMagic Magic, SkillAttackData Attack) Cannon(string env)
    {
        var skill = Tables(env).Skills.GetSkillData(IonCannon);
        Assert.That(skill, Is.Not.Null, "skill 10600211 is in both data sets");
        var level = skill.Levels.First();
        for (int mo = 0; mo < level.Motions.Count; mo++)
            for (int k = 0; k < level.Motions[mo].Attacks.Count; k++)
                if (level.Motions[mo].Attacks[k].MagicPathId != 0)
                    return (skill, new GuideMagic(Tag, (int)skill.Id, (short)level.Level, (byte)mo, (byte)k, new List<(long, byte)> { (0x7701, 0) }),
                        level.Motions[mo].Attacks[k]);
        Assert.Fail("no attack with a magic path");
        return default;
    }

    /// <summary>A guide of the local player at <see cref="At"/> and its magic made from a cast whose id is the guide's tag.</summary>
    static (SkillMagicGuides Guides, SkillMagicGuide Guide, OwnTagMagics Magics) Steered(string env)
    {
        var (skill, magic, attack) = Cannon(env);
        var guides = new SkillMagicGuides();
        var g = guides.Create(7, Me, true, At, Facing, magic, skill, out _);
        var m = new OwnTagMagics { Guides = guides };
        var tags = new List<SkillDamageTarget> { new(0x7701, 0, 0, Array.Empty<SkillDamageLink>()) };
        Assert.That(m.Add(skill, attack, new CastRecord { CastId = Tag, Position = At }, tags, T, Tables(env).MagicPaths,
            _ => Vector3.Zero, ownerId: Me, objects: Objects), Is.EqualTo(1), "the magic control arrow is made");
        return (guides, g, m);
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheIonCannonReadsItsMagicControlRow(string env)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS ion cannon row (enable 2, duration 5)");
        // KMS: enable 2, moveSpeed 450, duration 5, no maxDistance; GMS2: enable 1, moveSpeed 450, duration 10, maxDistance 1200
        var (skill, _, attack) = Cannon(env);
        bool kms = env == "MS2_DATA";
        Assert.That((skill.MagicControlEnable, skill.MagicControlMoveSpeed, skill.MagicControlDuration, skill.MagicControlMaxDistance),
            Is.EqualTo(kms ? (2, 450f, 5f, 0f) : (1, 450f, 10f, 1200f)));
        Assert.That(attack.ArrowRecord, Is.True, "an arrow record: its magic is made whatever the enable");
    }

    /// <summary>Whole list: every attack with a magic path row of every skill with a magicControl enable is made (an arrow
    /// record whatever the enable, any other with enable 1), none of the others of enable 2.</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryMagicControlAttackIsMadeByItsRecord(string env)
    {
        var tables = Tables(env);
        var paths = tables.MagicPaths;
        int skills = 0, arrows = 0, others = 0;
        var bad = new List<string>();
        var ids = new List<uint>();
        foreach (var skill in tables.Skills.Skills.Values)
        {
            if (skill.MagicControlEnable == 0) continue;
            skills++;
            ids.Add(skill.Id);
            foreach (var level in skill.Levels)
            foreach (var motion in level.Motions)
            foreach (var a in motion.Attacks)
            {
                if (paths.Get(a.MagicPathId, 0) == null || a.MagicPathId == 0) continue;
                var m = new OwnTagMagics();
                int made = m.Add(skill, a, new CastRecord { CastId = Tag }, new List<SkillDamageTarget> { new(1, 0, 0, Array.Empty<SkillDamageLink>()) },
                    T, paths, _ => Vector3.Zero, ownerId: Me, objects: Objects);
                int want = a.ArrowRecord || skill.MagicControlEnable != 2 ? 1 : 0;
                if (a.ArrowRecord) arrows++; else others++;
                if (made != want) bad.Add($"{skill.Id} L{level.Level} path {a.MagicPathId} arrow {a.ArrowRecord} enable {skill.MagicControlEnable}: made {made}");
            }
        }
        TestContext.Out.WriteLine($"{env}: magic control skills {skills} [{string.Join(", ", ids)}], arrow attacks {arrows}, others {others}");
        Assert.That(ids, Does.Contain(IonCannon));
        Assert.That(arrows, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheMagicFollowsTheSteeredGuideWithinMaxDistance(string env)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS ion cannon row has no maxDistance");
        var (_, g, m) = Steered(env);
        Tick(m, T);
        var east = new Vector3(1, 0, 0);
        int t = T;
        // 3 s east at 450 a second (1350): GMS2 stops short of 1200, KMS (maxDistance 0) never moves (vfunc_125 returns)
        for (int i = 0; i < 180; i++)
        {
            t += 16;
            g.Step(east, east, 0.016f);
            Tick(m, t);
        }
        float moved = Vector3.Distance(g.Position, At);
        if (env == "MS2_DATA") Assert.That(moved, Is.Zero, "no maxDistance: the guide stays at its create point");
        else
        {
            Assert.That(moved, Is.LessThan(1200f).And.GreaterThan(1190f), "stops before the planar maxDistance");
            Assert.That(g.Position.Z, Is.EqualTo(At.Z), "the origin's height");
            Assert.That(g.Forward, Is.EqualTo(east), "faces the move");
        }
        Assert.That(m.Count, Is.EqualTo(1), "the magic stays while its guide does");
        // the global client's stays the row's start offset ("0,750,600", half a turn round for a shot fired to +y) behind the guide, at the height it was fired at
        var on = env == "MS2_DATA" ? g.Position : new Vector3(g.Position.X, g.Position.Y - 750f, 600f);
        Assert.That(Vector3.Distance(m.Flight(0).Current, on), Is.LessThan(1e-2f), $"on the guide: {m.Flight(0).Current} vs {on}");
    }

    /// <summary>
    /// The global client's CMagic (@gms 0x140aeef00) asks the owner's guide slot, not the guide of its own tag: a newer guide of
    /// the same player takes the magic over, also once the older one is gone; with the slot empty the magic stays, and ends as
    /// a magic without a guide does. Another player's guide never takes it.
    /// </summary>
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void AGms2MagicFollowsTheGuideInItsOwnersSlot(string env)
    {
        var (guides, g, m) = Steered(env);
        var (skill, magic, _) = Cannon(env);
        Tick(m, T);
        Tick(m, T + 16);
        var other = guides.Create(20, 77, false, At + new Vector3(5000, 0, 0), Facing, magic with { TagId = 0x7777 }, skill, out _);
        Tick(m, T + 32);
        Assert.That(m.Flight(0).Current.X, Is.EqualTo(g.Position.X).Within(1e-2f), "another player's guide");
        var newer = guides.Create(8, Me, true, At + new Vector3(300, 40, 90), new Vector3(1, 0, 0), magic with { TagId = 0x5502 }, skill, out _);
        Tick(m, T + 48);
        Assert.That(Vector3.Distance(m.Flight(0).Current, new Vector3(newer.Position.X, newer.Position.Y - 750f, 600f)), Is.LessThan(1e-2f), "the newer guide's");
        guides.Remove(g.GuideId, Me);
        newer.Position += new Vector3(10, 0, 0);
        int t;
        for (t = T + 64; t <= T + 3000; t += 16) Tick(m, t);
        Assert.That(m.Flight(0).Current.X, Is.EqualTo(newer.Position.X).Within(1e-2f), "still, with the older guide removed");
        Assert.That(m.Flight(0).State, Is.Not.EqualTo(3));
        guides.Remove(newer.GuideId, Me);
        Tick(m, t);
        Assert.That(m.Count == 0 || m.Flight(0).State >= 3, Is.True, "no guide left: it does not stay in the field for good");
    }

    /// <summary>The exit of a magic control cast: the global client's (@gms 0x140c7b830) removes the guide, the Korean one
    /// (stateskill.cpp:512-535) releases it and leaves it to the server's remove.</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheCastsExitRemovesTheGms2GuideAndReleasesTheKoreanOne(string env)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the Korean exit");
        var (guides, g, _) = Steered(env);
        var (skill, _, _) = Cannon(env);
        Assert.That(guides.ReleaseCast(skill, 0x9999), Is.Null, "another cast's");
        Assert.That(guides.ReleaseCast(skill, Tag), Is.SameAs(g));
        Assert.That(guides.OwnCurrent(), Is.Null);
        Assert.That(guides.Find(Tag, out _, out _), Is.EqualTo(env == "MS2_DATA"), "still registered for its tag");
        Assert.That(guides.Remove(g.GuideId, Me), env == "MS2_DATA" ? Is.SameAs(g) : Is.Null, "the server's remove after it");
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheMagicEndsASecondAfterItsGuideIsGone(string env)
    {
        var (guides, _, m) = Steered(env);
        int t;
        for (t = T; t <= T + 3000; t += 16) Tick(m, t);
        Assert.That(m.Flight(0).State, Is.Not.EqualTo(3), "flying while the guide is there");
        guides.Clear();
        Tick(m, t);
        Assert.That(m.Count == 0 || m.Flight(0).State >= 3, Is.True, "its state tick is more than a second old: it ends at the next tick");
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheGuidesRemoveEndsItsMagicsAtOnce(string env)
    {
        var (guides, g, m) = Steered(env);
        Tick(m, T);
        Tick(m, T + 100);
        Assert.That(guides.Remove(g.GuideId, Me), Is.SameAs(g));
        Assert.That(m.RemoveCaster(Tag), Is.EqualTo(1));
        var fx = new List<MagicEndEffect>();
        Tick(m, T + 116, fx);
        Assert.That(m.Count, Is.Zero, "RemoveCasterModels(tag, 1, 1): gone with no destroy state");
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void AnotherPlayersGuideMakesItsMagicsAtTheGuide(string env)
    {
        var (skill, magic, _) = Cannon(env);
        var guides = new SkillMagicGuides();
        var g = guides.Create(9, 77, false, At, Facing, magic, skill, out _);
        var r = new RemoteTagMagics { Guides = guides };
        Assert.That(r.OnGuideCreate(77, skill, magic, At, Facing, Tables(env).MagicPaths, T, null, Objects), Is.EqualTo(1),
            "vfunc_127: a CMagicModel per tag of a guide that is not the local player's");
        Assert.That(g.Step(new Vector3(1, 0, 0), default, 1f), Is.False, "the local move input steers no other player's guide");
        g.Position = At + new Vector3(300, 0, 0);
        Assert.That(r.RemoveCaster(Tag), Is.EqualTo(1));
    }

    /// <summary>A steered frame (the guide's step by the move input and the magic's tick on it) allocates nothing: the least of
    /// 5 windows of 60 frames, past the first ticks' one-off allocations.</summary>
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void SteeringAllocatesNothingPerFrame(string env)
    {
        var (guides, g, m) = Steered(env);
        var east = new Vector3(1, 0, 0);
        var north = new Vector3(0, 1, 0);
        int t = T;
        for (int i = 0; i < 30; i++) { t += 16; g.Step(i % 2 == 0 ? east : north, east, 0.016f); Tick(m, t); }
        long least = long.MaxValue;
        for (int w = 0; w < 5; w++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 60; i++)
            {
                t += 16;
                g.Step(i % 2 == 0 ? east : north, east, 0.016f);
                guides.OwnCurrent();
                Tick(m, t);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(m.Count, Is.EqualTo(1), "still steering");
        Assert.That(least, Is.EqualTo(0), "the least of 5 windows of 60 frames");
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void OnlyAnEnableOneGuideMagicHitsAndSplashes(string env)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS ion cannon row is enable 2");
        // FUN_141461bd0 (magicdata.cpp:2063-2067) returns for magicControl enable 2 before any fill: the KMS ion cannon's magic
        // sits on its guide over a mob and sends nothing (no hit, so no piercing splash; explosionByDestroy 0, so no end
        // splash either); the GMS2 row (enable 1, bounceType 3, piercingAttackInterval 500) hits and splashes at the guide plus
        // its start offset, at the height it was fired at
        var (_, g, m) = Steered(env);
        var on = env == "MS2_DATA" ? g.Position : new Vector3(g.Position.X, g.Position.Y - 750f, 600f);
        var objects = new[]
        {
            Objects[0],
            new HitCandidate { Id = 900, Position = on, Body = SkillHit.PlayerBody(on, 0), Kind = HitKind.Npc, Team = 0, Hp = 100 },
        };
        var sends = new List<SkillHitRequest>();
        var splashes = new List<SkillSplashRequest>();
        for (int t = T; t <= T + 2200; t += 16)
            m.Tick(t, 0, Owner, objects, null, null, sends, () => 0, null, splashes: splashes);
        TestContext.Out.WriteLine($"{env}: enable {Tables(env).Skills.GetSkillData(IonCannon).MagicControlEnable}, hits sent {sends.Count}, splashes {splashes.Count}");
        if (env == "MS2_DATA")
        {
            Assert.That(sends, Is.Empty, "enable 2: no hit");
            Assert.That(splashes, Is.Empty, "enable 2: no splash");
        }
        else
        {
            Assert.That(sends, Is.Not.Empty, "enable 1: the arrow fill hits the mob at the guide");
            Assert.That(splashes, Has.Count.GreaterThanOrEqualTo(3), "a splash each 500 ms piercing interval");
            Assert.That(splashes.All(sp => sp.CastId == Tag && Vector3.Distance(sp.Position, on) < 1e-2f), Is.True, "at the guide plus the offset");
        }
    }

    /// <summary>
    /// A record that is not an arrow one of a magic control skill (enable 1): CMagic::FUN_14145de80 runs the same flight
    /// (FUN_14145ec50, magicdata.cpp:950-955) and end check (FUN_141463fb0, :2224-2230) for it, so it sits on the guide and
    /// ends a second after the guide is gone, as an arrow does.
    /// </summary>
    [Test]
    public void ARegionRecordOfAMagicControlSkillFollowsTheGuide()
    {
        var paths = new MagicPathTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><type id=\"9\"><move delayTime=\"0\" spawnTime=\"0\" lifeTime=\"0\" destroyTime=\"0\" vel=\"100\" distance=\"5000\"/></type></ms2>"));
        var skill = new SkillData { Id = 77, MagicControlEnable = 1 };
        var attack = new SkillAttackData { MagicPathId = 9, BrokenOffence = 0 };
        attack.Range.Shape = 1; attack.Range.Width = 100; attack.Range.Distance = 100; attack.Range.Height = 100;
        var guides = new SkillMagicGuides();
        var g = guides.Create(7, Me, true, At, Facing, new GuideMagic(Tag, 77, 1, 0, 0, new List<(long, byte)> { (0x7701, 0) }), skill, out _);
        var m = new OwnTagMagics { Guides = guides };
        var tags = new List<SkillDamageTarget> { new(0x7701, 0, 0, Array.Empty<SkillDamageLink>()) };
        Assert.That(m.Add(skill, attack, new CastRecord { CastId = Tag, Position = Vector3.Zero }, tags, T, paths, _ => Vector3.Zero,
            ownerId: Me, objects: Objects), Is.EqualTo(1), "a region record with magic control");
        int t = T;
        for (; t <= T + 500; t += 16) Tick(m, t);
        Assert.That(Vector3.Distance(m.Flight(0).Current, At), Is.LessThan(1e-3f), $"on the guide, not flying at the target: {m.Flight(0).Current}");
        g.Position = At + new Vector3(50, 0, 0);
        Tick(m, t += 16);
        Assert.That(Vector3.Distance(m.Flight(0).Current, g.Position), Is.LessThan(1e-3f), "follows the guide's move");
        for (; t <= T + 3000; t += 16) Tick(m, t);
        Assert.That(m.Flight(0).State, Is.EqualTo(2), "flying while the guide is there");
        guides.Clear();
        Tick(m, t += 16);
        Assert.That(m.Count == 0 || m.Flight(0).State >= 3, Is.True, "the guide gone a second after its state tick: it ends");
    }

    [Test]
    public void TheGuideSlotHoldsTheOwnersNewestGuide()
    {
        var skill = new SkillData { MagicControlEnable = 1, MagicControlMoveSpeed = 450, MagicControlMaxDistance = 1200 };
        var guides = new SkillMagicGuides();
        var magic = new GuideMagic(Tag, 1, 1, 0, 0, new List<(long, byte)>());
        var a = guides.Create(1, Me, true, At, Facing, magic, skill, out var none);
        Assert.That(none, Is.Null);
        var b = guides.Create(2, Me, true, At, Facing, magic with { TagId = Tag + 1 }, skill, out var released);
        Assert.That((released, a.Released, guides.Current(Me)), Is.EqualTo((a, true, b)), "vfunc_127 releases the old guide");
        Assert.That(guides.ReleaseCast(Tag), Is.Null, "the end of another cast leaves the guide");
        Assert.That(guides.ReleaseCast(Tag + 1), Is.SameAs(b), "StateSkill::vfunc_5: the cast whose id is the guide's tag");
        Assert.That(b.MoveSpeed, Is.Zero, "released: GetMoveSpeed 0");
        Assert.That(guides.Find(Tag + 1, out var p, out _) && p == At, Is.True, "still registered after the release");
    }

    [Test]
    public void EveryExitOfAMagicControlCastReleasesItsGuide()
    {
        // StateSkill::vfunc_5 (stateskill.cpp:556-561): the skill's enable and the guide's tag decide, not the next state
        var control = new SkillData { MagicControlEnable = 2, MagicControlMoveSpeed = 450, MagicControlMaxDistance = 1200 };
        var plain = new SkillData();
        var guides = new SkillMagicGuides();
        var g = guides.Create(1, Me, true, At, Facing, new GuideMagic(Tag, 1, 1, 0, 0, new List<(long, byte)>()), control, out _);
        Assert.That(guides.ReleaseCast(plain, Tag), Is.Null, "a skill without magicControl releases nothing");
        Assert.That(guides.ReleaseCast((SkillData)null, Tag), Is.Null, "no skill row");
        Assert.That(g.Released, Is.False);
        Assert.That(guides.ReleaseCast(control, Tag + 1), Is.Null, "another cast id");
        Assert.That(guides.ReleaseCast(control, Tag), Is.SameAs(g), "the exit of the cast whose id is the guide's tag");
        Assert.That(g.Released, Is.True);
    }

    /// <summary>A controller that stops at a wall line x = <see cref="WallX"/> less the radius, or lifts its feet by
    /// <see cref="Lift"/> each move (a step or a slope): what the field's sweep hands back. No allocation per move.</summary>
    sealed class FakeMover : IGuideMover
    {
        public Vector3 Feet;
        public float WallX = float.MaxValue, Lift;
        public int Places, Disposes, Moves;
        public Vector3 Push;
        public Vector3 Move(Vector3 step, float dt)
        {
            Moves++;
            step += Push;
            var next = Feet + step;
            if (next.X > WallX - 25f) next.X = MathF.Max(Feet.X, WallX - 25f);
            next.Z += Lift;
            return Feet = next;
        }
        public void Place(Vector3 feet) { Feet = feet; Places++; }
        public void Dispose() => Disposes++;
    }

    static readonly SkillData Steerable = new() { MagicControlEnable = 1, MagicControlMoveSpeed = 450, MagicControlMaxDistance = 1200 };

    static SkillMagicGuide Others(out FakeMover mover, PlayoutClock clock = null, SkillData skill = null)
    {
        var g = new SkillMagicGuides().Create(9, 77, false, At, Facing, new GuideMagic(Tag, 1, 1, 0, 0, new List<(long, byte)>()), skill ?? Steerable, out _);
        g.Mover = mover = new FakeMover { Feet = At };
        g.Received.Clock = clock;
        return g;
    }

    static SyncRecord Rec(Vector3 at, float moveX, float moveY, float rotation = 0f, float seconds = 0.1f) =>
        new() { State = 0x41, Position = at, Move = new Vector2(moveX, moveY), RotationZ = rotation, Time = seconds };

    /// <summary>StateSkillMagicControl::vfunc_3 (stateskillmagiccontrol.cpp:85-102) over a record's input: another player's guide flies on
    /// between its records with the axes it copied at its create, and stands at the release's record where that is under
    /// 100 units off (FUN_1417dbd00, statemanager.cpp:473-497).</summary>
    [Test]
    public void AnotherPlayersGuideFliesOnByItsRecords()
    {
        var g = Others(out var mover);
        Assert.That(g.Replay(0.02f), Is.False, "no record yet");
        g.Received.Push(Rec(At, 0f, 1f, rotation: 90f));
        float last = 0f;
        for (int i = 1; i <= 20; i++)
        {
            Assert.That(g.Replay(0.02f), Is.True);
            float gone = Vector3.Distance(g.Position, At);
            Assert.That(gone - last, Is.EqualTo(9f).Within(0.01f), $"frame {i}: 450 a second");
            last = gone;
        }
        Assert.That(Vector3.Distance(Vector3.Normalize(g.Position - At), RemotePcStates.MoveDirection(new Vector2(0f, 1f), g.CameraEuler)), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(g.Forward, Vector3.UnitX), Is.LessThan(1e-5f), "the record's rotation, not the input's way");
        var stood = g.Position;
        g.Received.Push(Rec(stood + new Vector3(30f, 0f, 0f), 0f, 0f));
        g.Replay(0.02f); g.Replay(0.02f);
        Assert.That((g.Position, mover.Places), Is.EqualTo((stood, 0)), "30 off: not put there");
        g.Received.Push(Rec(stood + new Vector3(100f, 0f, 0f), 0f, 0f));
        for (int i = 0; i < 10; i++) g.Replay(0.02f);
        Assert.That((g.Position, mover.Feet, mover.Places), Is.EqualTo((stood + new Vector3(100f, 0f, 0f), stood + new Vector3(100f, 0f, 0f), 1)), "100 off: put there with its body");
    }

    [Test]
    public void AnotherPlayersGuideKeepsItsRangeAndStandsOnceReleased()
    {
        var g = Others(out _);
        g.Received.Push(Rec(At, 0f, 1f));
        for (int i = 0; i < 400; i++) g.Replay(0.02f);
        Assert.That(Vector3.Distance(g.Position, At), Is.InRange(1190f, 1200f), "maxDistance 1200, with no stop record");
        g.Position = At;
        g.Released = true;
        for (int i = 0; i < 5; i++) g.Replay(0.02f);
        Assert.That(g.Position, Is.EqualTo(At), "GetMoveSpeed 0");
        var still = Others(out _, skill: new SkillData { MagicControlEnable = 1, MagicControlMoveSpeed = 450 });
        still.Received.Push(Rec(At, 0f, 1f));
        for (int i = 0; i < 5; i++) still.Replay(0.02f);
        Assert.That(still.Position, Is.EqualTo(At), "maxDistance 0: every step goes back");
    }

    /// <summary>A short steer: its start and stop records come 100 ms apart whatever the steer lasted. By the clock the
    /// guide flies the steer's own time; no allocation.</summary>
    [Test]
    public void AnotherPlayersShortSteerLastsItsOwnTime()
    {
        float Flown(PlayoutClock clock)
        {
            var g = Others(out _, clock);
            // a steer is the same from its start (the guide put back at its place): each window flies it again, the records made outside the count
            long Round()
            {
                g.Position = At;
                g.Mover.Place(At);
                g.MoveInput = Vector3.Zero;
                var go = Rec(At, 0f, 1f, seconds: 0.04f);    // out with the stop's making, 40 ms old
                var stop = Rec(At, 0f, 0f, seconds: 0.1f);   // 100 ms after its making
                long before = GC.GetAllocatedBytesForCurrentThread();
                g.Received.Push(go);
                for (int i = 0; i < 10; i++) g.Replay(0.01f);
                g.Received.Push(stop);
                for (int i = 0; i < 40; i++) g.Replay(0.01f);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Assert.That(Alloc.Least(Round), Is.Zero);
            return Vector3.Distance(g.Position, At);
        }
        Assert.That(Flown(new PlayoutClock()), Is.EqualTo(18f).Within(0.1f), "40 ms at 450 a second");
        Assert.That(Flown(null), Is.GreaterThan(40f), "the client's queue: 100 ms of flight");
    }

    static (SkillMagicGuides Guides, SkillMagicGuide Guide, FakeMover Mover) Moved()
    {
        var guides = new SkillMagicGuides();
        var g = guides.Create(1, Me, true, At, Facing, new GuideMagic(Tag, 1, 1, 0, 0, new List<(long, byte)>()), Steerable, out _);
        var mover = new FakeMover { Feet = At };
        g.Mover = mover;
        return (guides, g, mover);
    }

    [Test]
    public void AStillGuideStillTakesTheForceZonesPush()
    {
        // StateSkillMagicControl::vfunc_3 (stateskillmagiccontrol.cpp:85-100) calls vfunc_68 every frame, a zero step too, and
        // vfunc_68 adds FUN_141bc8420's push (pcbase.cpp:1771-1776): with no key held the guide drifts in a zone, and its
        // maxDistance still puts it back
        var (_, g, mover) = Moved();
        mover.Push = new Vector3(5f, 0, 0);
        Assert.That(g.Step(Vector3.Zero, default, 0.016f), Is.True, "a still guide moves by the push");
        Assert.That((mover.Moves, g.Position), Is.EqualTo((1, At + new Vector3(5f, 0, 0))), "one controller move per frame");
        var facing = g.Forward;
        for (int i = 0; i < 400; i++) g.Step(Vector3.Zero, default, 0.016f);
        Assert.That(g.Position.X - At.X, Is.LessThan(1200f), "the range holds against the push");
        Assert.That(g.Forward, Is.EqualTo(facing), "no key, no turn");
        mover.Push = Vector3.Zero;
        var held = g.Position;
        Assert.That(g.Step(Vector3.Zero, default, 0.016f), Is.False, "no zone, no key: nothing moves");
        Assert.That(g.Position, Is.EqualTo(held));
    }

    [Test]
    public void AWallStopsTheGuide()
    {
        // StateSkillMagicControl::vfunc_3 (stateskillmagiccontrol.cpp:94): the step is the controller's move
        // (PCBase::vfunc_68), so the guide ends where the sweep ends, not on the plane
        var (_, g, mover) = Moved();
        mover.WallX = At.X + 100f;
        var east = new Vector3(1, 0, 0);
        for (int i = 0; i < 60; i++) g.Step(east, east, 0.016f);
        Assert.That(g.Position.X, Is.EqualTo(At.X + 75f).Within(1e-3f), "the capsule's side stays at the wall");
        Assert.That(g.Position.Z, Is.EqualTo(At.Z), "same height");
        Assert.That(g.Step(east, east, 0.016f), Is.False, "against the wall the step moves nothing");
        Assert.That(g.Step(new Vector3(0, 1, 0), east, 0.016f), Is.True, "along the wall it still steers");
    }

    [Test]
    public void AStepUpOrDownRevertsTheGuide()
    {
        // stateskillmagiccontrol.cpp:96-99: a move that leaves the create height goes back to the old point (vfunc_19)
        var (_, g, mover) = Moved();
        var east = new Vector3(1, 0, 0);
        Assert.That(g.Step(east, east, 0.016f), Is.True, "flat ground steers");
        var flat = g.Position;
        mover.Lift = 20f;
        Assert.That(g.Step(east, east, 0.016f), Is.False, "a step up");
        Assert.That((g.Position, mover.Feet, mover.Places), Is.EqualTo((flat, flat, 1)), "back to the old point, body included");
        mover.Lift = -20f;
        Assert.That(g.Step(east, east, 0.016f), Is.False, "a drop");
        Assert.That(g.Position, Is.EqualTo(flat));
        mover.Lift = 0.5f * SkillMagicGuide.HeightSlack;
        Assert.That(g.Step(east, east, 0.016f), Is.True, "a sweep's skin is not a height change");
    }

    [Test]
    public void TheGuidesRemoveFreesItsBody()
    {
        // PCBase::vfunc_10's controller lives with the guide: its remove, a same-id create and the field's end free it
        var (guides, g, mover) = Moved();
        guides.Remove(g.GuideId, Me);
        Assert.That((mover.Disposes, g.Mover), Is.EqualTo((1, (IGuideMover)null)), "remove");
        var (guides2, g2, mover2) = Moved();
        guides2.Create(g2.GuideId, Me, true, At, Facing, new GuideMagic(Tag, 1, 1, 0, 0, new List<(long, byte)>()), Steerable, out _);
        Assert.That(mover2.Disposes, Is.EqualTo(1), "a create of the same id");
        var (guides3, _, mover3) = Moved();
        guides3.Clear();
        Assert.That(mover3.Disposes, Is.EqualTo(1), "the field's end");
    }

    /// <summary>PC::vfunc_14 (pc.cpp:1091-1105): a player who leaves takes the guide in its slot along; a guide it released before
    /// and another player's stay.</summary>
    [Test]
    public void APlayerWhoLeavesTakesItsGuideAlong()
    {
        var guides = new SkillMagicGuides();
        SkillMagicGuide Make(int id, long owner) =>
            guides.Create(id, owner, false, At, Facing, new GuideMagic(Tag + id, 1, 1, 0, 0, new List<(long, byte)>()), Steerable, out _);
        var released = Make(1, 77);
        var current = Make(2, 77);
        var others = Make(3, 78);
        FakeMover a = new(), b = new(), c = new();
        (released.Mover, current.Mover, others.Mover) = (a, b, c);
        Assert.That(released.Released, Is.True, "the second create released the first");
        Assert.That(guides.OwnerLeft(77), Is.SameAs(current));
        Assert.That((a.Disposes, b.Disposes, c.Disposes), Is.EqualTo((0, 1, 0)));
        Assert.That(guides.Find(Tag + 2, out _, out _), Is.False);
        Assert.That(guides.Find(Tag + 1, out _, out _) && guides.Find(Tag + 3, out _, out _), Is.True);
        Assert.That(guides.OwnerLeft(77), Is.Null, "its slot is empty");
    }

    [Test]
    public void SteeringThroughTheBodyAllocatesNothing()
    {
        var (_, g, mover) = Moved();
        mover.WallX = At.X + 300f;
        var east = new Vector3(1, 0, 0);
        var north = new Vector3(0, 1, 0);
        for (int i = 0; i < 30; i++) g.Step(i % 2 == 0 ? east : north, east, 0.016f);
        long least = long.MaxValue;
        for (int w = 0; w < 5; w++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 60; i++) g.Step(i % 2 == 0 ? east : north, east, 0.016f);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "the least of 5 windows of 60 frames");
    }

    /// <summary>A direction with no part along the ground moves the guide nowhere; it must not make its place NaN.</summary>
    [Test]
    public void AVerticalDirectionLeavesTheGuideInPlace()
    {
        var at = new Vector3(100, 200, 300);
        var g = new SkillMagicGuide { Local = true, Origin = at, Position = at, Forward = Vector3.UnitY, Speed = 450, MaxDistance = 1200 };
        Assert.That(g.Step(Vector3.UnitZ, Vector3.Zero, 0.1f), Is.False);
        Assert.That((g.Position, g.Forward), Is.EqualTo((at, Vector3.UnitY)));
    }
}
