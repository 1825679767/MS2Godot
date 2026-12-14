using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The cast's motion controller (StateSkill::vfunc_4, FUN_1417edc20, motioncontroller.cpp) that the remote PCs and the own
/// PC both run: the position after N ticks for each movetype, the move keys that start the record's move time, the
/// loop restart's re-arm (FUN_1417f1a90), and the move input (stateAttr moveType 2 / 3).
/// </summary>
public class SkillMotionTests
{
    sealed class Owner : ISkillMotionOwner
    {
        public Vector3 Position { get; set; }
        public bool Air, Jumping, Ledge;
        public int AirMs = -1, LastProbe = -1;   // the fall timer's ms (-1: not running), the last vfunc_99 probe asked
        public readonly Dictionary<string, float> Keys = new();
        public bool InAirFor(int ms) { LastProbe = ms; return Air || AirMs > ms; }
        bool ISkillMotionOwner.Jumping => Jumping;
        public float CastKeyTime(string key) => Keys.TryGetValue(key, out var t) ? t : -1f;
        public bool LedgeAhead(Vector3 dir, float dist, float height, float up) => Ledge;
    }

    static Owner Keys(params (string key, float t)[] keys)
    {
        var o = new Owner();
        foreach (var (k, t) in keys) o.Keys[k] = t;
        return o;
    }

    static CastMove Move(int motionType, float keyMove = 300f, float distance = 0f, int skillMoveType = 0, bool inMoveKey = false,
        bool magicControl = false) =>
        new(motionType, keyMove, distance, 0f, skillMoveType, inMoveKey, magicControl, new Vector3(1, 0, 0));

    static SkillMotion Start(Owner o, CastMove m, float rotZ = 0f, bool holding = false)
    {
        var s = new SkillMotion();
        s.Record(m, 1f, rotZ);
        s.Enter(o, holding);
        return s;
    }

    static Vector3 Run(SkillMotion s, Owner o, int ticks, Vector3 input = default)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < ticks; i++)
        {
            s.Step(o, 0.1f, input);
            sum += s.Displacement;
        }
        return sum;
    }

    static void Near(Vector3 a, Vector3 b, string what) =>
        Assert.That(Vector3.Distance(a, b), Is.LessThan(0.01f), $"{what}: {a} vs {b}");

    [Test]
    public void TheLinearMoveSpendsKeyMoveOverTheMoveKeysSpan()
    {
        // CLinearMotionController::vfunc_5: keyMove (units) over m_fDuration = move1 - move0, along the record's m_kStart
        var o = Keys(("move0", 0.1f), ("move1", 0.6f));
        var s = Start(o, Move(0));
        Near(Run(s, o, 3), Vector3.Zero, "no move time before the move0 key");
        Assert.That(s.TextKey(o, "move0"), Is.True);
        Assert.That(s.Duration, Is.EqualTo(0.5f).Within(1e-6f));
        Near(Run(s, o, 2), new Vector3(120, 0, 0), "two of five steps");
        Near(Run(s, o, 5), new Vector3(180, 0, 0), "the rest, then nothing past the duration");
        Assert.That(s.TextKey(o, "move0"), Is.False, "a phase starts once");
    }

    [Test]
    public void TheLinearMoveStopsInTheAirAndAtALedge()
    {
        var o = Keys(("move0", 0f), ("move1", 0.5f));
        var s = Start(o, Move(0));
        s.TextKey(o, "move0");
        o.Air = true;
        Near(Run(s, o, 1), Vector3.Zero, "in the air");
        o.Air = false; o.Jumping = true;
        Near(Run(s, o, 1), Vector3.Zero, "jumping");
        o.Jumping = false; o.Ledge = true;
        Near(Run(s, o, 1), Vector3.Zero, "over a ledge");
        Assert.That((s.Duration, s.Elapsed), Is.EqualTo((0f, 0f)), "the ledge clears the record's move time");
    }

    [Test]
    public void TheHitPausesAirTimeLengthensTheLinearAirProbe()
    {
        // CLinearMotionController::vfunc_5 (motioncontroller.cpp:297-301): the air probe is 100 ms plus the record's m_f80
        // in ms, the time a feature 0xca hit pause held the PC in the air (FUN_1417edc20, stateskill.cpp:2849-2853)
        var o = Keys(("move0", 0f), ("move1", 0.5f), ("move2", 0.2f), ("move3", 0.4f));
        var s = Start(o, Move(0));
        s.TextKey(o, "move0");
        o.AirMs = 250;
        Near(Run(s, o, 1), Vector3.Zero, "250 ms in the air passes the 100 ms probe");
        Assert.That(o.LastProbe, Is.EqualTo(100));
        s.HitPauseStep(o, 0.125f);
        s.HitPauseStep(o, 0.125f);
        Assert.That(s.PausedAir, Is.EqualTo(0.25f));
        Assert.That(Run(s, o, 1).X, Is.GreaterThan(0f), "250 ms in the air is inside 100 + 250 ms");
        Assert.That(o.LastProbe, Is.EqualTo(350));
        o.AirMs = 1;
        s.HitPauseStep(o, 0.125f);
        Assert.That(s.PausedAir, Is.EqualTo(0.25f), "vfunc_99(1): 1 ms is not past it");
        // the ledge branch (:321-323) and a move key (stateskill.cpp:963, 973) clear it
        o.Ledge = true;
        Run(s, o, 1);
        Assert.That(s.PausedAir, Is.EqualTo(0f), "the ledge clears m_f80");
        o.Ledge = false; o.AirMs = 5;
        s.HitPauseStep(o, 0.125f);
        Assert.That(s.TextKey(o, "move2"), Is.True);
        Assert.That(s.PausedAir, Is.EqualTo(0f), "move2 clears m_f80");
        // CMoveMotionController::vfunc_5 (:381) keeps vfunc_99(0)
        var m = Start(o, Move(3));
        m.TextKey(o, "move0");
        m.HitPauseStep(o, 0.125f);
        o.AirMs = -1;
        Run(m, o, 1, new Vector3(1, 0, 0));
        Assert.That(o.LastProbe, Is.EqualTo(0));
    }

    [Test]
    public void TheArcLaysA04SecondCurveToMoveDistanceAlongTheRotation()
    {
        // CArcMotionController: start at the feet, end movedistance along (sin z, -cos z), control point 100 higher halfway
        var o = new Owner { Position = new Vector3(10, 20, 0) };
        var s = Start(o, Move(1, distance: 200f));
        Near(Run(s, o, 2), new Vector3(0, -100, 50), "half way: the bezier's middle");
        Near(Run(s, o, 2), new Vector3(0, -100, -50), "the end");
        Near(Run(s, o, 3), Vector3.Zero, "nothing after 0.4 s");

        var turned = Start(o, Move(1, distance: 200f), rotZ: 90f);
        Near(Run(turned, o, 4), new Vector3(200, 0, 0), "rotation z 90: +x");
    }

    [Test]
    public void StepReturnsTheControllersMovedFlag()
    {
        // StateSkill's m_bMoved = the controller's vfunc_5 | vfunc_68's bMoved (stateskill.cpp:2859-2865): vfunc_5 is true from
        // the arc always (motioncontroller.cpp:269), from the linear and move controllers once past the in-air, speed and
        // direction tests whether the ledge probe let the step through or not (:324-325, 404-405), false from the base and blink
        var o = Keys(("move0", 0f), ("move1", 0.5f));
        var lin = Start(o, Move(0));
        Assert.That(lin.Step(o, 0.1f, default), Is.False, "linear: no speed before the move key");
        lin.TextKey(o, "move0");
        o.Air = true;
        Assert.That(lin.Step(o, 0.1f, default), Is.False, "linear: in the air");
        o.Air = false; o.Jumping = true;
        Assert.That(lin.Step(o, 0.1f, default), Is.False, "linear: jumping");
        o.Jumping = false;
        Assert.That(lin.Step(o, 0.1f, default), Is.True, "linear: a step");
        o.Ledge = true;
        Assert.That(lin.Step(o, 0.1f, default), Is.True, "linear: the ledge refuses the step, the controller still moved");
        Assert.That(lin.Displacement, Is.EqualTo(Vector3.Zero));
        Assert.That(lin.Step(o, 0.1f, default), Is.False, "linear: the ledge cleared the move time, no speed");

        var arc = Start(new Owner(), Move(1, distance: 0f));
        for (int i = 0; i < 8; i++)
        {
            Assert.That(arc.Step(o, 0.1f, default), Is.True, $"arc step {i}");
            if (i >= 4) Assert.That(arc.Displacement, Is.EqualTo(Vector3.Zero), "past 0.4 s the arc gives no move");
        }

        o.Ledge = false;
        var mv = Start(o, Move(3));
        mv.TextKey(o, "move0");
        Assert.That(mv.Step(o, 0.1f, default), Is.False, "move: no input");
        Assert.That(mv.Step(o, 0.1f, new Vector3(0, 1, 0)), Is.True, "move: along the input");
        o.Ledge = true;
        Assert.That(mv.Step(o, 0.1f, new Vector3(0, 1, 0)), Is.True, "move: the ledge refuses the step");

        foreach (int type in new[] { 2, 7 })
        {
            var b = Start(o, Move(type));
            b.TextKey(o, "move0");
            Assert.That(b.Step(o, 0.1f, default), Is.False, $"movetype {type}: the base vfunc_5");
        }
    }

    [Test]
    public void TheBlinkAndUnknownTypesMoveNothing()
    {
        foreach (int type in new[] { 2, 7 })
        {
            var o = Keys(("move0", 0f), ("move1", 0.5f));
            var s = Start(o, Move(type));
            s.TextKey(o, "move0");
            Near(Run(s, o, 5), Vector3.Zero, $"movetype {type}");
            Assert.That(s.Elapsed, Is.EqualTo(0.5f).Within(1e-5f), "the record's time still runs");
        }
    }

    [Test]
    public void TheMoveControllerFollowsTheInput()
    {
        // CMoveMotionController::vfunc_5: the linear step along the move input; no input, no move
        var o = Keys(("move0", 0f), ("move1", 0.5f));
        var s = Start(o, Move(3));
        s.TextKey(o, "move0");
        Near(Run(s, o, 2, new Vector3(0, 1, 0)), new Vector3(0, 120, 0), "along the input");
        Near(Run(s, o, 1), Vector3.Zero, "no input");
        o.Air = true;
        Near(Run(s, o, 1, new Vector3(0, 1, 0)), Vector3.Zero, "any fall time stops it (the owner in the air)");
    }

    [Test]
    public void OnlyStateAttrMoveType2Or3TakesTheInputAndAMoveKeySkillOnlyInItsTime()
    {
        var o = Keys(("move0", 0f), ("move1", 0.2f));
        Assert.That(Start(o, Move(0, skillMoveType: 0)).TakesInput, Is.False);
        Assert.That(Start(o, Move(0, skillMoveType: 3)).TakesInput, Is.True);
        var s = Start(o, Move(0, skillMoveType: 2, inMoveKey: true));
        Assert.That(s.TakesInput, Is.False, "movingInMovekey before its move key");
        s.TextKey(o, "move0");
        Assert.That(s.Duration, Is.EqualTo(0.25f).Within(1e-6f), "movingInMovekey: 0.05 s longer");
        Assert.That(s.TakesInput, Is.True);
        Run(s, o, 3);
        Assert.That(s.TakesInput, Is.False, "the move time ran out");
    }

    [Test]
    public void AStateAttrMoveType2Or3SkillKeepsTheMoveDirectionAfterItsMoveTime()
    {
        var o = Keys(("move0", 0f), ("move1", 0.2f));
        Assert.That(Start(o, Move(0, skillMoveType: 0)).ReadsMoveDirection, Is.False, "the enter's zero stays");
        Assert.That(Start(o, Move(0, skillMoveType: 3)).ReadsMoveDirection, Is.True);
        var s = Start(o, Move(0, skillMoveType: 2, inMoveKey: true));
        Assert.That(s.ReadsMoveDirection, Is.True, "before its move key, unlike the move itself");
        s.TextKey(o, "move0");
        Run(s, o, 3);
        Assert.That(s.TakesInput, Is.False);
        Assert.That(s.ReadsMoveDirection, Is.True, "vfunc_8 still sets m_pos98 after the move time ran out");
    }

    [Test]
    public void MagicControlWithoutAHeldActorMovesNothing()
    {
        var o = new Owner();
        Assert.That(Start(o, Move(0, magicControl: true)).NoMove, Is.True);
        Assert.That(Start(o, Move(0, magicControl: true), holding: true).NoMove, Is.False);
        Assert.That(Start(o, Move(0)).NoMove, Is.False);
    }

    [Test]
    public void TheKeyWindowFeedsTheKeysThePlayPassedAndALoopRestartRearmsThem()
    {
        var keys = new List<(double, string)> { (0.05, "loopstart"), (0.1, "move0"), (0.4, "move1"), (0.7, "loopend") };
        var o = Keys(("loopstart", 0.05f), ("move0", 0.1f), ("move1", 0.4f), ("loopend", 0.7f));
        var s = Start(o, Move(0));
        s.TextKeys(o, keys, -1, 0.1 - 1e-9);
        Assert.That(s.Duration, Is.EqualTo(0f), "move0 not reached");
        s.TextKeys(o, keys, 0.1 - 1e-9, 0.2);
        Assert.That(s.Duration, Is.EqualTo(0.3f).Within(1e-6f), "move0 passed");
        Run(s, o, 3);
        s.TextKeys(o, keys, 0.2, 0.7);
        // the loop seeks back to loopstart: FUN_1417f1a90 arms move0 again and clears the time; the next pass starts it
        s.ArmMovePhases(o);
        Assert.That((s.Duration, s.Elapsed), Is.EqualTo((0f, 0f)));
        s.TextKeys(o, keys, 0.05, 0.15);
        Assert.That(s.Duration, Is.EqualTo(0.3f).Within(1e-6f), "the re-armed move0 starts the move time again");
        Near(Run(s, o, 3), new Vector3(300, 0, 0), "and the move runs again");
    }

    [Test]
    public void AForcedRestartReadsTheKeysFromTheSequenceStartUpToTheNewTime()
    {
        // StateSkill's SetTargetAnimation(seq, speed, true) + Update + SetOffset(loopstart + charge tick): the sequence is
        // activated again, so its next update throws the keys from 0 (a move0 before the new time too), not on from there
        var keys = new List<(double, string)> { (0.05, "loopstart"), (0.1, "move0"), (0.4, "move1"), (0.7, "loopend") };
        var o = Keys(("loopstart", 0.05f), ("move0", 0.1f), ("move1", 0.4f), ("loopend", 0.7f));
        var s = Start(o, Move(0));
        s.ReadKeys(o, keys, 0.7);
        Assert.That(s.KeyMark, Is.EqualTo(0.7));
        s.Restarted(o, true);
        Assert.That((s.Duration, s.Elapsed), Is.EqualTo((0f, 0f)), "FUN_1417f1a90 cleared the move time");
        s.ReadKeys(o, keys, 0.21);
        Assert.That(s.Duration, Is.EqualTo(0.3f).Within(1e-6f), "move0 at 0.1 is thrown again after the seek to 0.2");
        // the charging release's skip is the same forced restart (without the move phases)
        s.Restarted(o, false);
        Assert.That(s.KeyMark, Is.EqualTo(SkillMotion.KeysFromStart));
        s.ReadKeys(o, keys, 0.5);
        s.Record(Move(0), 1f, 0f);
        Assert.That(s.KeyMark, Is.EqualTo(SkillMotion.KeysFromStart), "a new record's sequence starts from 0");
    }

    [Test]
    public void AMovePhaseSpanningTheLoopTakesItsDurationAtTheRestart()
    {
        var o = Keys(("loopstart", 0.1f), ("move0", 0.1f), ("move1", 0.5f), ("loopend", 0.5f));
        var s = Start(o, Move(0));
        s.ArmMovePhases(o);
        Assert.That(s.Duration, Is.EqualTo(0.4f).Within(1e-6f));
    }

    [Test]
    public void TheStepsAllocateNothing()
    {
        var keys = new List<(double, string)> { (0.0, "move0"), (0.5, "move1") };
        var o = Keys(("move0", 0f), ("move1", 0.5f));
        var lin = Start(o, Move(0));
        var arc = Start(o, Move(1, distance: 200f));
        var mv = Start(o, Move(3));
        long least = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                lin.TextKeys(o, keys, -1, 0.1);
                lin.Step(o, 0.016f, Vector3.Zero);
                arc.Step(o, 0.016f, Vector3.Zero);
                mv.Step(o, 0.016f, Vector3.UnitX);
                lin.ArmMovePhases(o);
                _ = lin.TakesInput;
            }
        });
        Assert.That(least, Is.EqualTo(0));
    }
}
