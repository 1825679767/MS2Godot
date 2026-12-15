using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public sealed class PlayInstrumentStateTests
{
    static readonly InstrumentAnimations DemoAnims = new(
        "Piano_Ready_A",
        "Piano_Play_Idle_A",
        "Piano_Play_Lv1_A",
        "Piano_Play_Lv2_A",
        "Piano_Play_Lv3_A",
        "Piano_Play_Lv4_A");

    /// <summary>FUN_140ddfc00 (stateplayinstrumentdata.cpp:481-587): the state effect's CommonResource key by sub (cheap or EXPENSIVE,
    /// MUTE_ for a buddy), none for the ready sub 0x7d; the row's ready effect for 0x7d and 0x80, its play effect for 0x7e, 0x7f, 0x81.</summary>
    [Test]
    public void TheStateEffectKeyAndTheRowEffectFollowTheSub()
    {
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubIdle, false, false), Is.Null);
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubNotes, false, false), Is.EqualTo("EFFECT_INSTRUMENT_PLAY_DIRECT"));
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubNotes, true, true), Is.EqualTo("EFFECT_INSTRUMENT_MUTE_DIRECT_EXPENSIVE"));
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubScore, false, false), Is.EqualTo("EFFECT_INSTRUMENT_PLAY_SCORE_SOLO"));
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubScore, true, false), Is.EqualTo("EFFECT_INSTRUMENT_PLAY_SCORE_SOLO_EXPENSIVE"));
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubEnsemble, false, true), Is.EqualTo("EFFECT_INSTRUMENT_WAIT_SCORE_ENSEMBLE"), "waiting has no mute variant");
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubRemote, false, true), Is.EqualTo("EFFECT_INSTRUMENT_MUTE_SCORE_ENSEMBLE"));
        Assert.That(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubRemote, true, false), Is.EqualTo("EFFECT_INSTRUMENT_PLAY_SCORE_ENSEMBLE_EXPENSIVE"));
        Assert.That(PlayInstrumentState.StateEffectKey(0, false, false), Is.Null);
        Assert.That(PlayInstrumentState.RowEffect(PlayInstrumentState.SubIdle, "ready", "play"), Is.EqualTo("ready"));
        Assert.That(PlayInstrumentState.RowEffect(PlayInstrumentState.SubEnsemble, "ready", "play"), Is.EqualTo("ready"));
        Assert.That(PlayInstrumentState.RowEffect(PlayInstrumentState.SubNotes, "ready", "play"), Is.EqualTo("play"));
        Assert.That(PlayInstrumentState.RowEffect(PlayInstrumentState.SubScore, "ready", "play"), Is.EqualTo("play"));
        Assert.That(PlayInstrumentState.RowEffect(PlayInstrumentState.SubRemote, "ready", null), Is.EqualTo(""));
        Assert.That(PlayInstrumentState.RowEffect(0, "ready", "play"), Is.EqualTo(""));
        Assert.That(PlayInstrumentState.StartMusicKey, Is.EqualTo("EFFECT_INSTRUMENT_START_MUSIC"));
    }

    [Test]
    public void EnterSubChangesMotionEventsAndMasteryGatingMatchClient()
    {
        var s = new PlayInstrumentState();
        Assert.That(s.Enter(34000001, 1, DemoAnims, new Vector3(100, 200, 300)), Is.EqualTo("Piano_Ready_A"));
        Assert.That(s.Active, Is.True);
        Assert.That(s.ItemId, Is.EqualTo(34000001));
        Assert.That(s.Sub, Is.EqualTo(PlayInstrumentState.SubIdle));
        Assert.That(s.AnimSpeed, Is.EqualTo(1.0f));

        // Same sub returns null (stateplayinstrumentdata.cpp:440)
        Assert.That(s.SetSub(PlayInstrumentState.SubIdle), Is.Null);

        // Transition to score play (0x7f) plays PlayIdle and clears m_bA0
        Assert.That(s.SetSub(PlayInstrumentState.SubScore), Is.EqualTo("Piano_Play_Idle_A"));
        Assert.That(s.Sub, Is.EqualTo(PlayInstrumentState.SubScore));
        Assert.That(s.HasEventMotion, Is.False);

        // PlayLevelAnimation mastery gates (stateplayinstrumentdata.cpp:641-657)
        Assert.That(s.PlayLevelAnimation(0, 4), Is.EqualTo("Piano_Ready_A"));
        Assert.That(s.PlayLevelAnimation(1, 1), Is.EqualTo("Piano_Play_Idle_A"));
        Assert.That(s.PlayLevelAnimation(2, 1), Is.EqualTo("Piano_Play_Lv1_A"));
        Assert.That(s.PlayLevelAnimation(3, 1), Is.EqualTo("Piano_Play_Idle_A"), "level 3 requires mastery grade >= 2");
        Assert.That(s.PlayLevelAnimation(3, 2), Is.EqualTo("Piano_Play_Lv2_A"));
        Assert.That(s.PlayLevelAnimation(4, 2), Is.EqualTo("Piano_Play_Idle_A"), "level 4 requires mastery grade >= 3");
        Assert.That(s.PlayLevelAnimation(4, 3), Is.EqualTo("Piano_Play_Lv3_A"));
        Assert.That(s.PlayLevelAnimation(5, 3), Is.EqualTo("Piano_Play_Idle_A"), "level 5 requires mastery grade >= 4");
        Assert.That(s.PlayLevelAnimation(5, 4), Is.EqualTo("Piano_Play_Lv4_A"));
        Assert.That(s.PlayLevelAnimation(8, 4), Is.EqualTo("Piano_Play_Idle_A"), "random 6..10 falls back to PlayIdle");

        // EndOfSequence without M-event rolls random level
        Assert.That(s.OnEndOfSequence(4, (_, _) => 5), Is.EqualTo("Piano_Play_Lv4_A"));

        // M-event sets HasEventMotion (m_bA0); subsequent EndOfSequence replays LastAnim without re-rolling
        Assert.That(s.OnScoreMotionEvent(2, 1), Is.EqualTo("Piano_Play_Lv1_A"));
        Assert.That(s.HasEventMotion, Is.True);
        Assert.That(s.OnEndOfSequence(4, (_, _) => 5), Is.EqualTo("Piano_Play_Lv1_A"));

        // Tempo speed sync & reset on exit
        Assert.That(s.SetTempoSpeed(180f / 120f), Is.EqualTo(1.5f));
        Assert.That(s.AnimSpeed, Is.EqualTo(1.5f));

        // Transition back to ensemble ready (0x80) clears m_bA0 and plays Ready
        Assert.That(s.SetSub(PlayInstrumentState.SubEnsemble), Is.EqualTo("Piano_Ready_A"));
        Assert.That(s.HasEventMotion, Is.False);
        Assert.That(s.OnEndOfSequence(4, (_, _) => 2), Is.EqualTo("Piano_Ready_A"));

        // Exit clears everything and resets AnimSpeed to 1.0f
        s.Exit();
        Assert.That(s.Active, Is.False);
        Assert.That(s.AnimSpeed, Is.EqualTo(1.0f));
        Assert.That(s.ItemId, Is.EqualTo(0));
    }

    [Test]
    public void OwnTickExitsOnFallOrDisplacementOver50Units()
    {
        var s = new PlayInstrumentState();
        s.Enter(34000001, 1, DemoAnims, new Vector3(100, 200, 300));

        Assert.That(s.CheckOwnTick(new Vector3(149, 200, 300), falling: false), Is.EqualTo(PlayInstrumentState.OwnExit.None));
        Assert.That(s.CheckOwnTick(new Vector3(151, 200, 300), falling: false), Is.EqualTo(PlayInstrumentState.OwnExit.Idle));
        Assert.That(s.CheckOwnTick(new Vector3(100, 200, 300), falling: true), Is.EqualTo(PlayInstrumentState.OwnExit.Fall));
        Assert.That(s.RecordDiffers(PlayInstrumentState.SubIdle), Is.False);
        Assert.That(s.RecordDiffers(PlayInstrumentState.SubScore), Is.True);
    }

    [Test]
    public void RemotePcStatesHandlesState0x2fEntrySubChangeAndCleanExit()
    {
        var body = new FakeRemotePc();
        var states = new RemotePcStates(body);
        var log = new List<string>();
        states.PlayInstrumentEntered = (itemId, sub) => log.Add($"enter:{itemId}:0x{sub:x}");
        states.PlayInstrumentSubChanged = sub => log.Add($"sub:0x{sub:x}");
        states.PlayInstrumentLeft = () => log.Add("exit");

        // Record 1: enter state 0x2f sub 0x7d with instrument item id 34000001 in Flag1Value (m_n64)
        var rec1 = SyncRecord.From(new StateSync
        {
            State = PlayInstrumentState.StateId,
            SubState = PlayInstrumentState.SubIdle,
            Flags = StateSync.Flag.Flag1,
            Flag1Value = 34000001,
        });
        states.Push(rec1);
        states.Update(0.05f);
        Assert.That(states.Cur, Is.EqualTo(PlayInstrumentState.StateId));
        Assert.That(states.Sub, Is.EqualTo(PlayInstrumentState.SubIdle));
        Assert.That(states.PlayInstrumentItemId, Is.EqualTo(34000001));
        Assert.That(log, Is.EqualTo(new[] { "enter:34000001:0x7d" }));

        // Tempo speed set during playback
        body.AnimSpeed = 1.5f;

        // Record 2: sub-state transitions to 0x7f (solo score) without re-entering
        var rec2 = SyncRecord.From(new StateSync
        {
            State = PlayInstrumentState.StateId,
            SubState = PlayInstrumentState.SubScore,
            Flags = StateSync.Flag.Flag1,
            Flag1Value = 34000001,
        });
        states.Push(rec2);
        states.Update(0.05f);
        Assert.That(states.Cur, Is.EqualTo(PlayInstrumentState.StateId));
        Assert.That(states.Sub, Is.EqualTo(PlayInstrumentState.SubScore));
        Assert.That(log, Is.EqualTo(new[] { "enter:34000001:0x7d", "sub:0x7f" }));

        // Record 3: exit back to StateIdle resets AnimSpeed to 1f and fires PlayInstrumentLeft
        var rec3 = SyncRecord.From(new StateSync { State = RemotePcStates.StateIdle });
        states.Push(rec3);
        states.Update(0.05f);
        Assert.That(states.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(body.AnimSpeed, Is.EqualTo(1.0f));
        Assert.That(log, Is.EqualTo(new[] { "enter:34000001:0x7d", "sub:0x7f", "exit" }));
    }

    [Test]
    public void RemotePcStatesPlayInstrumentEntersState0x2fAndResetsAnimSpeedOnExit()
    {
        var body = new FakeRemotePc();
        var states = new RemotePcStates(body);

        // StatePlayInstrument = 0x2f, sub 0x7d (client/ms2/stateplayinstrumentdata.cpp:227)
        states.Push(SyncRecord.From(new StateSync { State = 0x2f, SubState = 0x7d, Flags = StateSync.Flag.Flag1, Flag1Value = 34000001 }));
        states.Update(0.05f);
        Assert.That(states.Cur, Is.EqualTo(0x2f));
        Assert.That(states.Sub, Is.EqualTo(0x7d));

        // Leaving state 0x2f to a state that does not touch AnimSpeed must still reset AnimSpeed to 1.0f
        // (StatePlayInstrument::vfunc_5 -> PC::FUN_14165ebb0(1.0f), stateplayinstrumentdata.cpp:365)
        body.AnimSpeed = 1.6f;
        states.Push(SyncRecord.From(new StateSync { State = RemotePcStates.StateMicroGameRps, SubState = 0 }));
        states.Update(0.05f);
        Assert.That(states.Cur, Is.EqualTo(RemotePcStates.StateMicroGameRps));
        Assert.That(body.AnimSpeed, Is.EqualTo(1.0f), "Leaving state 0x2f must reset AnimSpeed to 1.0f");
    }

    sealed class FakeRemotePc : IRemotePc
    {
        public Vector3 Position { get; set; }
        public float RotationZ { get; set; }
        public bool OnGround => true;
        public bool OnWater => false;
        public bool Rising => false;
        public float JumpApexTime => 0f;
        public int FallTimeMs => 0;
        public void StopJump() { }
        public void ClearHits() { }
        public void StartJump(float height, Vector3 dir, float speed) { }
        public void SetVelocity(Vector3 v) { }
        public void Move(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude) { }
        public void LandRefresh() { }
        public void RefreshGround() { }
        public void PlayEffects(string action) { }
        public bool IsAction(int action) => false;
        public bool HasAction(int action) => false;
        public bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false) => true;
        public float Gait(float speed, float run, float walk, out bool isRun) { isRun = false; return 1f; }
        public float WalkSpeed => 200f;
        public float RunSpeed => 450f;
        public float SwimSpeed => 200f;
        public bool WaterRunner => false;
        public float RowRunSpeed => 450f;
        public float RunXSpeed => 450f;
        public float MoveSpeedRate => 1f;
        public float ScaleAnimRate => 1f;
        public float AnimSpeed { get; set; } = 1f;
        public float Gravity => -2000f;
        public float JumpHeight => 300f;
        public float AirSpeedScale => 1f;
        public float TurnSpeed => 720f;
        public bool BattleStance => false;
        public bool CarriesGuide2 => false;
        public HoldTarget FindHoldTarget(int id, string node) => default;
        public HoldTarget FindGrabTarget(int id, string node) => default;
        public bool PlaySequence(string name, float rate) => true;
        public void SeekCast(float time) { }
        public bool Pushed => false;
        public bool Falling => false;
        public bool Jumping => false;
        public bool InJump => false;
        public bool FallingOver(int ms) => false;
        public bool InAirFor(int ms) => false;
        public float CastKeyTime(string key) => -1f;
        public bool LedgeAhead(Vector3 dir, float dist, float height, float up) => false;
        public float Scale => 1f;
        public void CastStep(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude) { }
        public void StopFall() { }
    }
}
