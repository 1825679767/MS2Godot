using System.Collections.Generic;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Another PC's StateGlide (0x1e, stateglide.cpp) on its sync records: StateGlideData's skill, level and glide id
/// (state.cpp:2089-2093), the rows of vfunc_38 (:290-301), the enter's pose and idle effect (:109-155), the run / idle swap of
/// vfunc_9 by the record's sub 99 / 100 (:229-265), the move and the landing of vfunc_3 (:158-185), the exit (:188-207) and
/// the glide id test of vfunc_28 (:268-273).
/// </summary>
public class RemoteGlideStateTests
{
    sealed class RemoteBody : IRemotePc
    {
        public Vector3 Position { get; set; }
        public float RotationZ { get; set; }
        public bool OnGround { get; set; }
        public bool OnWater => false;
        public bool Rising => false;
        public float JumpApexTime => 0.35f;
        public int FallTimeMs => 0;
        public bool InAirFor(int ms) => false;
        public bool Jumping => false;
        public void StopJump() { }
        public void ClearHits() { }
        public void StartJump(float height, Vector3 dir, float speed) { }
        public void SetVelocity(Vector3 v) => Velocity = v;
        public void Move(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude) { Position += move; LastExclude = exclude; LastNoVelocity = noVelocity; }
        public uint LastExclude; public bool LastNoVelocity; public Vector3 Velocity;
        public readonly List<string> Played = new();
        public void LandRefresh() { }
        public void RefreshGround() { }
        public void PlayEffects(string action) { }
        public bool IsAction(int action) => false;
        public bool HasAction(int action) => true;
        public bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false) => true;
        public float Gait(float speed, float run, float walk, out bool isRun) { isRun = false; return 1f; }
        public float WalkSpeed => 120f;
        public float RunSpeed => 350f;
        public float SwimSpeed => 350f;
        public bool WaterRunner => false;
        public float RowRunSpeed => 350f;
        public float RunXSpeed => 520f;
        public float MoveSpeedRate => 1f;
        public float ScaleAnimRate => 1f;
        public float AnimSpeed { get; set; } = 1f;
        public float Gravity => -3460.2074f;
        public float JumpHeight => 100f;
        public float AirSpeedScale => 1f;
        public float TurnSpeed => 1800f;
        public bool BattleStance => false;
        public bool CarriesGuide2 => false;
        public HoldTarget FindHoldTarget(int id, string node) => default;
        public HoldTarget FindGrabTarget(int id, string node) => default;
        public bool PlaySequence(string name, float rate) { Played.Add(name); return true; }
        public void SeekCast(float time) { }
        public bool Pushed => false;
        public float CastKeyTime(string key) => -1f;
        public bool LedgeAhead(Vector3 dir, float dist, float height, float up) => false;
    }

    const int Skill = 10200001, Level = 1, GlideId = 7;

    static GlideData Row(string extra = "") => GlideData.Load(XElement.Parse(
        $"<glide id=\"{GlideId}\" gravity=\"1\" horizontalVelocity=\"5\" effectIdle=\"idle.xml\" effectRun=\"run.xml\" " +
        $"aniIdle=\"Glide_Idle_A\" aniRun=\"Glide_Run_A\" nameTagOffset=\"40\" {extra}/>"));

    static StateSync Sync(byte state, byte sub, int glideId = GlideId)
    {
        var s = new StateSync { State = state, SubState = sub, SyncNumber = 0x7fffffff, Unknown1 = 2 };
        if (state == RemotePcStates.StateGlide)
        {
            s.Flags |= StateSync.Flag.Flag1 | StateSync.Flag.Flag2 | StateSync.Flag.Flag3;
            s.Flag1Value = Skill; s.Flag2Value = glideId; s.Flag3Value = Level;
        }
        return s;
    }

    sealed class Rig
    {
        public readonly RemoteBody Body = new() { Position = new Vector3(0, 0, 3000) };
        public readonly RemotePcStates States;
        public readonly List<string> Kept = new();
        public readonly List<int> Stopped = new();
        int next;

        public Rig(GlideData row)
        {
            States = new RemotePcStates(Body)
            {
                Glide = new RemoteGlide((id, _, _) => row != null && id == row.Id ? row : null, (s, l) => s == Skill && l == Level, () => 1e6f),
                GroundDistance = _ => null,
            };
            States.GlideEffect = fx => { Kept.Add(fx); return ++next; };
            States.StopEffect = Stopped.Add;
            States.Spawn();
            States.Update(0.5f);
            Body.OnGround = false;
        }

        public void Record(byte state, byte sub, int glideId = GlideId)
        {
            var r = SyncRecord.From(Sync(state, sub, glideId));
            r.Position = Body.Position;
            States.Push(r);
            States.Update(0.1f);
        }
    }

    [Test]
    public void AGlideRecordEntersTheGlideWithItsPoseAndIdleEffectAndMovesTheBody()
    {
        var rig = new Rig(Row());
        rig.Record(RemotePcStates.StateGlide, 99);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateGlide));
        Assert.That(rig.Body.Played[^1], Is.EqualTo("Glide_Idle_A"), "vfunc_4: PlayAnimation(aniIdle)");
        Assert.That(rig.Kept, Is.EqualTo(new[] { "idle.xml" }), "vfunc_4: the effectIdle kept as m_nEffect");
        Assert.That(rig.States.GlideEffectId, Is.Not.Zero);
        float z = rig.Body.Position.Z;
        rig.States.Update(0.1f);
        Assert.That(rig.Body.Position.Z, Is.LessThan(z), "UpdateGlide: the gravity's move");
        Assert.That((rig.Body.LastExclude, rig.Body.LastNoVelocity), Is.EqualTo((0x10u, true)), "vfunc_68(kMove, t, 0, 0x10, 1)");
        Assert.That(rig.States.Speed, Is.EqualTo(500f), "FUN_141671960(GetHorizontalVelocity())");
    }

    /// <summary>The GMS2 glide's row is the record's skill and level (StateGlide::Set @gms 0x140c66400), whatever the glide id says.</summary>
    [Test]
    public void TheRowIsAskedByTheRecordsGlideIdSkillAndLevel()
    {
        var asked = new List<(int, int, int)>();
        var row = Row();
        row.HpBarOffset = 55;
        var glide = new RemoteGlide((id, skill, level) => { asked.Add((id, skill, level)); return row; }, (_, _) => true, () => 1e6f);
        Assert.That(glide.HpBarOffset, Is.Zero, "no row yet");
        var body = new RemoteBody { Position = new Vector3(0, 0, 3000) };
        var states = new RemotePcStates(body) { Glide = glide, GroundDistance = _ => null };
        states.Spawn();
        states.Update(0.5f);
        states.Push(SyncRecord.From(Sync(RemotePcStates.StateGlide, 99)));
        states.Update(0.1f);
        Assert.That(asked, Is.Not.Empty);
        Assert.That(asked, Is.All.EqualTo((GlideId, Skill, Level)));
        Assert.That((glide.NameTagOffset, glide.HpBarOffset), Is.EqualTo((40, 55)), "the name tag and the HP bar have their own offset");
    }

    [Test]
    public void TheRecordsSub100SwapsToTheRunPoseAndEffectAnd99Back()
    {
        var rig = new Rig(Row());
        rig.Record(RemotePcStates.StateGlide, 99);
        int idle = rig.States.GlideEffectId;
        rig.Record(RemotePcStates.StateGlide, 100);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateGlide));
        Assert.That(rig.Body.Played[^1], Is.EqualTo("Glide_Run_A"));
        Assert.That(rig.Kept, Is.EqualTo(new[] { "idle.xml", "run.xml" }));
        Assert.That(rig.Stopped, Is.EqualTo(new[] { idle }), "vfunc_9: FUN_1411a6060(m_nEffect) before the new one");
        rig.Record(RemotePcStates.StateGlide, 99);
        Assert.That(rig.Body.Played[^1], Is.EqualTo("Glide_Idle_A"));
        Assert.That(rig.Kept[^1], Is.EqualTo("idle.xml"));
    }

    [Test]
    public void TheNextStatesRecordEndsTheGlideAndStopsItsEffect()
    {
        var rig = new Rig(Row());
        rig.Record(RemotePcStates.StateGlide, 99);
        int id = rig.States.GlideEffectId;
        rig.Record((byte)RemotePcStates.StateFall, 0);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateFall));
        Assert.That(rig.Stopped, Does.Contain(id), "vfunc_5: FUN_1411a6060(m_nEffect)");
        Assert.That(rig.States.GlideEffectId, Is.Zero);
        Assert.That(rig.States.Speed, Is.EqualTo(rig.Body.RunSpeed), "StateMoveSkill::vfunc_5: the run speed back");
    }

    [Test]
    public void AnotherGlideIdReentersTheSameIdDoesNot()
    {
        var rig = new Rig(Row());
        rig.Record(RemotePcStates.StateGlide, 99);
        rig.Record(RemotePcStates.StateGlide, 99);
        Assert.That(rig.Kept.Count, Is.EqualTo(1), "vfunc_28: the same row id, no forced change");
        rig.Record(RemotePcStates.StateGlide, 99, glideId: 8);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateIdle),
            "vfunc_28 forces the change; vfunc_38 finds no row 8: the fallback StateFall, then StateIdle");
        Assert.That(rig.Stopped.Count, Is.EqualTo(1));
    }

    [Test]
    public void WithoutARowTheGlideFallsBackToIdle()
    {
        var rig = new Rig(null);
        rig.Record(RemotePcStates.StateGlide, 99);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(rig.States.Prev, Is.EqualTo(RemotePcStates.StateFall), "StateMoveSkill::FUN_1417df370's StateFall first");
        Assert.That(rig.Kept, Is.Empty);
    }

    [Test]
    public void OnGroundDisableLandsOnTheGroundOrNearIt()
    {
        var rig = new Rig(Row("onGroundDisable=\"1\""));
        rig.Record(RemotePcStates.StateGlide, 99);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateGlide));
        rig.States.GroundDistance = probe => probe == 200f ? 99f : null;
        rig.States.Update(0.05f);
        Assert.That(rig.States.Cur, Is.EqualTo(RemotePcStates.StateIdle), "GetGroundDistance(200) under 100");

        var rig2 = new Rig(Row());
        rig2.Record(RemotePcStates.StateGlide, 99);
        rig2.Body.OnGround = true;
        rig2.States.Update(0.05f);
        Assert.That(rig2.States.Cur, Is.EqualTo(RemotePcStates.StateGlide), "no onGroundDisable: the ground does not end it");
        rig2.States.GlideNoFly = () => true;
        rig2.States.Update(0.05f);
        Assert.That(rig2.States.Cur, Is.EqualTo(RemotePcStates.StateIdle), "FUN_140970a00: the no-fly buff");
    }

    [Test]
    public void TheRecordsCellSetsTheStartHeight()
    {
        var row = Row("heightLimit=\"100\"");
        var glide = new RemoteGlide((id, _, _) => id == GlideId ? row : null, (s, l) => true, () => 1e6f);
        var body = new RemoteBody { Position = new Vector3(0, 0, 3000) };
        var st = new RemotePcStates(body) { Glide = glide };
        st.Spawn();
        st.Update(0.5f);
        var s = Sync(RemotePcStates.StateGlide, 99);
        s.SyncNumber = 20 << 16;      // cell z 20: 3000
        var r = SyncRecord.From(s);
        r.Position = body.Position;
        st.Push(r);
        st.Update(0.1f);
        Assert.That(st.StandCell, Is.EqualTo(20 << 16), "FUN_141678300(m_nA0)");
        Assert.That(glide.Motion.StartZ, Is.EqualTo(3000f));
    }

    /// <summary>GetVerticalVelocity (@0x1417c9ad0, stateglide.cpp:326-335): the row's verticalVelocity times 1 + the PC's
    /// FUN_141662930(0x73), read each frame.</summary>
    [Test]
    public void TheVerticalVelocityTakesThePcsSpecialAbilityRate()
    {
        var row = Row("verticalVelocity=\"4\"");
        float bonus = 0.5f;
        Vector3 Climb(System.Func<float> b)
        {
            var glide = new RemoteGlide((id, _, _) => id == GlideId ? row : null, (s, l) => true, () => 1e6f, b);
            Assert.That(glide.Load(Skill, Level, GlideId), Is.True);
            glide.Start(0x7fffffff, false, 0f);
            return glide.Step(0.1f, Vector3.Zero, 0f, out _);   // (vertical + horizontal) * dt * 100
        }
        var none = Climb(null);
        var with = Climb(() => bonus);
        Assert.That(with.Z - none.Z, Is.EqualTo(20f).Within(1e-3f), "4 * 0.5 m/s more climb over 0.1 s");
        bonus = 0f;
        Assert.That(Climb(() => bonus).Z, Is.EqualTo(none.Z).Within(1e-6f));
    }

    /// <summary>OnAddUser's FUN_141678300(int) (scenestategame.cpp:11288): a glide record with no cell of its own starts at
    /// the height of the cell the add gave.</summary>
    [Test]
    public void TheAddsCellSetsTheStartHeightWhenTheRecordHasNone()
    {
        var row = Row("heightLimit=\"100\"");
        var glide = new RemoteGlide((id, _, _) => id == GlideId ? row : null, (s, l) => true, () => 1e6f);
        var body = new RemoteBody { Position = new Vector3(0, 0, 3000) };
        var st = new RemotePcStates(body) { Glide = glide };
        st.SetStandCell(20 << 16);    // cell z 20: 3000
        st.Spawn();
        st.Update(0.5f);
        var s = Sync(RemotePcStates.StateGlide, 99);
        s.SyncNumber = 0x7fffffff;
        var r = SyncRecord.From(s);
        r.Position = body.Position;
        st.Push(r);
        st.Update(0.1f);
        Assert.That(st.StandCell, Is.EqualTo(20 << 16));
        Assert.That(glide.Motion.StartZ, Is.EqualTo(3000f));
    }

    /// <summary>StateGlide::vfunc_4 (stateglide.cpp:118-120) reads the cell without a test for the unset one (0x7fffffff,
    /// pcbase.cpp:789), whose height byte is -1: the limit counts from -150, as for the own glide, and is not left out.</summary>
    [Test]
    public void AnUnsetCellCountsTheLimitFromBelowTheField()
    {
        var row = Row("heightLimit=\"100\" verticalVelocity=\"4\"");
        var glide = new RemoteGlide((id, _, _) => id == GlideId ? row : null, (s, l) => true, () => 1e6f);
        Assert.That(glide.Load(Skill, Level, GlideId), Is.True);
        glide.Start(0x7fffffff, false, 3000f);
        Assert.That(glide.Motion.StartZ, Is.EqualTo(-150f));
        Assert.That(glide.Step(0.1f, Vector3.Zero, 3000f, out _).Z, Is.EqualTo(0f), "over the limit: no climb");
        Assert.That(glide.Motion.HeightErr, Is.True);
    }

    /// <summary>The first records of a glide come in one burst (the server paused): the glide's clock starts late here, and
    /// the climb and the sway stay apart from the sender's. The height follows the records, without a jump in what is drawn.</summary>
    [TestCase(1.6f, 0.0)]
    [TestCase(1.6f, 0.05)]
    public void AGlideWhoseFirstRecordsCameLateIsDrawnNearTheSendersHeight(float held, double lateness)
    {
        const float dt = 1 / 30f;
        var row = Row("heightLimit=\"2600\" verticalVelocity=\"2.5\" verticalVibrateAmplitude=\"2.1\" verticalVibrateFrequency=\"3\"");
        var rig = new Rig(row);
        var clock = new PlayoutClock();
        for (int i = 0; i < PlayoutClock.Window; i++) clock.Sample(lateness);
        for (int i = 0; i < 60; i++) clock.Tick(dt);
        rig.States.Playout = clock;
        rig.States.SetStandCell(0);
        var own = new GlideMotion();
        own.Start(row, 0f, false, 100f, 1e6f);
        float z = 100f, worst = 0f, jump = 0f, drawnBefore = float.NaN;
        rig.Body.Position = new Vector3(0, 0, z);
        var waiting = new List<SyncRecord>();
        for (int n = 0; n < 300; n++)
        {
            float t = n * dt;
            var r = SyncRecord.From(Sync(RemotePcStates.StateGlide, 99));
            r.Position = new Vector3(0, 0, (short)z);
            r.Time = dt;
            waiting.Add(r);
            z += own.Step(dt, Vector3.Zero, z, 1e6f, out _, out _).Z;
            if (t >= held) { foreach (var w in waiting) rig.States.Receive(w); waiting.Clear(); }
            rig.States.Update(dt);
            if (rig.States.Cur != RemotePcStates.StateGlide) continue;
            float drawn = rig.Body.Position.Z + rig.States.DrawOffset.Z;
            if (t > held + 1f) worst = System.Math.Max(worst, System.Math.Abs(drawn - z));
            if (!float.IsNaN(drawnBefore)) jump = System.Math.Max(jump, System.Math.Abs(drawn - drawnBefore));
            drawnBefore = drawn;
        }
        TestContext.Out.WriteLine($"worst {worst:0.0} units off, largest step {jump:0.0}");
        Assert.That(worst, Is.LessThan(100f), "near the sender's height a second after the burst");
        Assert.That(jump, Is.LessThan(60f), "no jump in the drawn height");
    }

    [Test]
    public void TheGlideRecordsSkillLevelAndGlideIdAreRead()
    {
        var kms = SyncRecord.From(Sync(RemotePcStates.StateGlide, 99), ProtocolProfile.Kms2525);
        Assert.That((kms.SkillId, kms.Level, kms.GlideId), Is.EqualTo((Skill, Level, GlideId)));
        var g = new StateSync { State = RemotePcStates.StateGlide, SubState = 100, SyncNumber = 0x7fffffff, Flags = StateSync.Flag.Flag1, Flag1Value = Skill, Flag3Value = 2 };
        var gms = SyncRecord.From(g, ProtocolProfile.Gms2);
        Assert.That((gms.SkillId, gms.Level, gms.GlideId), Is.EqualTo((Skill, 2, Skill)), "GMS2 bit 0: skill + level, the rows keyed by skill");
    }

    /// <summary>StateGlide::~StateGlide (stateglide.cpp:99-106): FUN_1411a6060(m_nEffect) when it is set, so a PC freed
    /// mid-glide (it leaves the field, or is added again) stops its kept glide effect.</summary>
    [Test]
    public void FreeingTheActorMidGlideStopsTheKeptGlideEffect()
    {
        var rig = new Rig(Row());
        rig.Record(RemotePcStates.StateGlide, 99);
        int id = rig.States.GlideEffectId;
        Assert.That(id, Is.Not.Zero);
        rig.States.FreeStateEffects();
        Assert.That(rig.Stopped, Does.Contain(id), "~StateGlide: FUN_1411a6060(m_nEffect)");
        Assert.That(rig.States.GlideEffectId, Is.Zero);
    }
}
