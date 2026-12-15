using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The npc death push (CNpc::MakeDeadPhysXActor @0x141096f00, unit_14108e1e0_npcactorandvibrate.cpp:1695-1789, and the hit basis
/// of CNpc::vfunc_33 :1882-1890): the launch in the client's order of CRT draws, the dead action it picks again, and when our
/// body is released. Client space (z up), game units; the scene's gravity -4000 units/s² (40 m/s² down).
/// </summary>
[DataFixture]
public class NpcDeathPushTests
{
    const float Gravity = -4000f;
    static readonly Vector3 Collision = new(60, 80, 120);
    static readonly Vector3 At = new(1000, 2000, 300);

    /// <summary>A rand that returns <paramref name="values"/> in order and counts its draws.</summary>
    sealed class Draws
    {
        readonly int[] values;
        public int Count;
        public Draws(params int[] values) => this.values = values;
        public int Next() => values[Count++];
    }

    static NpcPushLaunch? Make(SkillPush? skill, int direction, Draws d, float npcUp = 1f, float npcBack = 2f, Vector3? collision = null,
        float? gravity = Gravity) =>
        NpcDeathPush.Make(skill, npcUp, npcBack, direction, Vector3.UnitX, Vector3.UnitY, At, 90f, collision ?? Collision, gravity,
            d.Next);

    [Test]
    public void AKillWithoutASkillRowHopsTheBodyAFifthOfAMetreWithNoDraw()
    {
        var d = new Draws();
        var l = Make(null, 3, d)!.Value;
        Assert.That(d.Count, Is.Zero);
        // up 0.2 m under 40 m/s²: time to the top 0.1 s, up speed 4 m/s; no back push, so no flat speed
        Assert.That(l.Velocity.X, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(l.Velocity.Y, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(l.Velocity.Z, Is.EqualTo(400f).Within(1e-2f));
        Assert.That((l.PushUp, l.HasBody), Is.EqualTo((0f, true)));
        Assert.That(l.Centre, Is.EqualTo(At + new Vector3(0, 0, 65)), "up by half the collision height + 5");
        Assert.That(l.HalfExtents, Is.EqualTo(Collision * 0.5f));
        Assert.That(l.TurnZ, Is.EqualTo(MathF.PI / 2).Within(1e-5f));
    }

    [Test]
    public void TheSkillPushTimesTheNpcsScalesAndTheRandomRateDrawsBackThenUp()
    {
        // back 200 % * 2 = 4 m times 1 + 1 * 0.1 (first draw 32767); up 100 % * 1 = 1 m times 1 - 0.1 (second draw 0);
        // direction 3: rand % 3 = 1 (30 degrees), negated by rand % 2 = 1
        var d = new Draws(32767, 0, 4, 1);
        var l = Make(new SkillPush(100, 200), 3, d)!.Value;
        Assert.That(d.Count, Is.EqualTo(4));
        Assert.That(l.PushUp, Is.EqualTo(0.9f).Within(1e-5f));
        float t = MathF.Sqrt(2f * 1.1f / 40f), flat = 4.4f / (2f * t) * 100f;
        Assert.That(l.Velocity.X, Is.EqualTo(MathF.Sin(-MathF.PI / 6) * flat).Within(0.05f));
        Assert.That(l.Velocity.Y, Is.EqualTo(MathF.Cos(-MathF.PI / 6) * flat).Within(0.05f));
        Assert.That(l.Velocity.Z, Is.EqualTo(t * 40f * 100f).Within(0.05f));
    }

    /// <summary>m_nD80 2 turns by +n * 30 degrees and 1 by -n * 30, n = rand() % 3 &gt; 1 ? rand() % 3 : 1 (a second draw only past 1);
    /// another value draws nothing and throws along forward.</summary>
    [TestCase(2, new[] { 0, 0, 2, 2 }, 4, 60f)]
    [TestCase(2, new[] { 0, 0, 0 }, 3, 30f)]
    [TestCase(1, new[] { 0, 0, 5, 1 }, 4, -30f)]
    [TestCase(1, new[] { 0, 0, 1 }, 3, -30f)]
    [TestCase(3, new[] { 0, 0, 2, 0 }, 4, 60f)]
    [TestCase(0, new[] { 0, 0 }, 2, 0f)]
    [TestCase(4, new[] { 0, 0 }, 2, 0f)]
    public void TheAttacksDirectionTurnsTheThrow(int direction, int[] draws, int count, float degrees)
    {
        var d = new Draws(draws);
        var l = Make(new SkillPush(0, 100), direction, d)!.Value;
        Assert.That(d.Count, Is.EqualTo(count));
        float a = MathF.Atan2(l.Velocity.X, l.Velocity.Y) * 180f / MathF.PI;
        Assert.That(a, Is.EqualTo(degrees).Within(1e-3f));
    }

    [Test]
    public void ANearlyZeroPushEndsBeforeTheTurnAndTheBody()
    {
        var d = new Draws(5, 5);
        Assert.That(Make(new SkillPush(0, 0), 3, d), Is.Null);
        Assert.That(d.Count, Is.EqualTo(2), "both rate draws, no turn draw");
        d = new Draws(5, 5);
        Assert.That(Make(new SkillPush(100, 100), 3, d, npcUp: 0f, npcBack: 0f), Is.Null, "an npc with no push scales");
        // one value above 1e-6 throws
        Assert.That(Make(new SkillPush(100, 0), 0, new Draws(5, 5)), Is.Not.Null);
    }

    [Test]
    public void NoSceneGravityMakesNoBodyAfterTheDraws()
    {
        var d = new Draws(5, 5, 1, 0);
        Assert.That(Make(new SkillPush(10, 10), 3, d, gravity: null), Is.Null);
        Assert.That(d.Count, Is.EqualTo(4));
        var flat = Make(null, 3, new Draws(), collision: new Vector3(60, 0, 120))!.Value;
        Assert.That((flat.HasBody, flat.Velocity), Is.EqualTo((false, Vector3.Zero)), "a box without volume has no mass");
    }

    /// <summary>vfunc_33's basis: identity for a zero hit, else right = hit x Z and forward = -(right x Z), both unit: forward
    /// is the hit's flat direction.</summary>
    [Test]
    public void TheHitBasisFacesTheHitsFlatDirection()
    {
        NpcDeathPush.Basis(Vector3.Zero, out var r, out var f);
        Assert.That((r, f), Is.EqualTo((Vector3.UnitX, Vector3.UnitY)));
        NpcDeathPush.Basis(new Vector3(3, 0, 4), out r, out f);
        Assert.That(Vector3.Distance(r, new Vector3(0, -1, 0)), Is.LessThan(1e-5f));
        Assert.That(Vector3.Distance(f, Vector3.UnitX), Is.LessThan(1e-5f));
        NpcDeathPush.Basis(new Vector3(0, -2, 0), out r, out f);
        Assert.That(Vector3.Distance(f, new Vector3(0, -1, 0)), Is.LessThan(1e-5f));
        // a throw with no turn goes along forward
        var l = NpcDeathPush.Make(new SkillPush(0, 100), 1f, 1f, 0, r, f, At, 0f, Collision, Gravity, new Draws(0, 0).Next)!.Value;
        Assert.That(l.Velocity.X, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(l.Velocity.Y, Is.LessThan(0f));
    }

    [Test]
    public void AnUpPushPicksAnUpActionTheModelHas()
    {
        var row = new NpcRow { DeadDefaultActions = new[] { "Dead_A", "Dead_B" }, DeadUpActions = new[] { "Dead_Up_A" } };
        static bool Has(string model, string name) => model.Contains(name);
        var d = new Draws(1, 0);
        Assert.That(NpcDeathPush.PickDeadAction(row, 0.5f, "Dead_Up_A", Has, d.Next), Is.EqualTo("Dead_Up_A"));
        Assert.That(d.Count, Is.EqualTo(2));
        d = new Draws(1, 0);
        Assert.That(NpcDeathPush.PickDeadAction(row, 0.5f, "none", Has, d.Next), Is.EqualTo("Dead_B"), "the model lacks it");
        d = new Draws(1);
        Assert.That(NpcDeathPush.PickDeadAction(row, 0f, "Dead_Up_A", Has, d.Next), Is.EqualTo("Dead_B"));
        Assert.That(d.Count, Is.EqualTo(1), "no up draw without an up push");
        var noUp = new NpcRow { DeadDefaultActions = new[] { "Dead_A" } };
        d = new Draws(0);
        Assert.That(NpcDeathPush.PickDeadAction(noUp, 1f, "Dead_A", Has, d.Next), Is.EqualTo("Dead_A"));
        Assert.That(d.Count, Is.EqualTo(1), "an empty up list draws nothing");
    }

    [Test]
    public void TheBodyGoesOnceItRestsOrAfterThreeSeconds()
    {
        long slow = -1;
        var moving = new Vector3(0, 0, -500);
        var resting = new Vector3(5, 5, 0);
        Assert.That(NpcDeathPush.Landed(moving, 100, 0, ref slow), Is.False);
        Assert.That(NpcDeathPush.Landed(resting, 1000, 0, ref slow), Is.False);
        Assert.That(slow, Is.EqualTo(1000));
        Assert.That(NpcDeathPush.Landed(resting, 1399, 0, ref slow), Is.False);
        Assert.That(NpcDeathPush.Landed(moving, 1400, 0, ref slow), Is.False, "a bounce starts the rest over");
        Assert.That(slow, Is.EqualTo(-1));
        Assert.That(NpcDeathPush.Landed(resting, 1500, 0, ref slow), Is.False);
        Assert.That(NpcDeathPush.Landed(resting, 1900, 0, ref slow), Is.True);
        slow = -1;
        Assert.That(NpcDeathPush.Landed(moving, 3001, 0, ref slow), Is.True, "the flight's end");
    }

    /// <summary>The launch and the rest test run per death and per flying body each frame: no allocation.</summary>
    [Test]
    public void TheLaunchAndTheRestTestAllocateNothing()
    {
        int n = 0;
        Func<int> rand = () => n++ & 0x7fff;
        long slow = -1;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                NpcDeathPush.Make(new SkillPush(50, 300), 1f, 1f, 3, Vector3.UnitX, Vector3.UnitY, At, 0f, Collision, Gravity, rand);
                NpcDeathPush.Basis(new Vector3(1, 2, 0), out _, out _);
                NpcDeathPush.Landed(new Vector3(1, 1, 1), i * 10, 0, ref slow);
            }
        });
        Assert.That(bytes, Is.Zero);
    }

    /// <summary>
    /// Whole list: the npcs whose &lt;push&gt; scales throw the body at a kill (no boss or size is left out by the client), and the
    /// skills whose levels push (basic on KMS, per level on GMS2, <see cref="SkillLevelBlockTests"/>). The counts are the report's.
    /// </summary>
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    [GameData]
    public void TheNpcsAndSkillsWithAPush(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        int npcs = 0, pushable = 0, bosses = 0, upAction = 0;
        foreach (var r in table.Rows)
        {
            npcs++;
            if (MathF.Abs(r.PushUp) < 1e-6f && MathF.Abs(r.PushBack) < 1e-6f) continue;
            pushable++;
            if (r.IsBoss) bosses++;
            if (r.DeadUpActions.Length != 0) upAction++;
        }
        var skills = GameTables.Shared(packs, "en").Skills.Skills;
        int skillCount = 0, pushing = 0, up = 0;
        foreach (var s in skills.Rows)
        {
            skillCount++;
            bool any = false, anyUp = false;
            foreach (var lv in s.Levels)
            {
                any |= lv.Push.Up != 0 || lv.Push.Back != 0;
                anyUp |= lv.Push.Up != 0;
            }
            if (any) pushing++;
            if (anyUp) up++;
        }
        TestContext.Progress.WriteLine($"{env}: {npcs} npcs, {pushable} with a push ({bosses} bosses, {upAction} with up actions); "
            + $"{skillCount} skills, {pushing} with a push ({up} up)");
        Assert.That(pushable, Is.GreaterThan(2000));
        Assert.That(bosses, Is.GreaterThan(100), "bosses push too");
        Assert.That(pushing, Is.GreaterThan(500));
        Assert.That(up, Is.GreaterThan(50));
    }
    /// <summary>The PhysX 2.8.4 scene's default filter (every group pair collides, see NpcDeathPush.BoxMask): a push box meets
    /// the other push boxes; the s_aDeadGroupMask bits (:217) keep no two corpses apart.</summary>
    [Test]
    public void BoxMeetsTheOtherBoxes()
    {
        Assert.That(NpcDeathPush.BoxGroup, Is.EqualTo(6));
        Assert.That(NpcDeathPush.BoxMeets(NpcDeathPush.BoxGroup), Is.True);
    }

    /// <summary>A push box meets every controller's proxy capsule: the pc (group 2), a live npc (4), a dead or out one (5).</summary>
    [TestCase(2)]
    [TestCase(NpcControllerGroup.Live)]
    [TestCase(NpcControllerGroup.Out)]
    public void BoxMeetsTheControllers(int group) => Assert.That(NpcDeathPush.BoxMeets(group), Is.True);

    /// <summary>A push box meets the ground's and the field's groups (the down rays' 0x389) and the vibrate debris (10).</summary>
    [TestCase(0)]
    [TestCase(3)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(9)]
    [TestCase(10)]
    public void BoxMeetsTheField(int group) => Assert.That(NpcDeathPush.BoxMeets(group), Is.True);

    /// <summary>No controller's move stops at a push box: the pc's 0x389 / 0x399, an npc's 0x38d and the cube craft's 8 hold no
    /// group 6, so the push is one way (the proxy pushes the box, the box never blocks the walker).</summary>
    [TestCase(0x389u)]
    [TestCase(0x399u)]
    [TestCase(0x38du)]
    [TestCase(8u)]
    public void ControllersWalkThroughBoxes(uint activeGroups) => Assert.That(NpcDeathPush.SweepStops(activeGroups), Is.False);
}
