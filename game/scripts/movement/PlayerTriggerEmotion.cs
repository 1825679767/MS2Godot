using Ms2.Ui.Guide;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateTriggerEmotion (0x35, stateemotionidle.cpp:369-463, <see cref="Ms2.Ui.Guide.TriggerEmotion"/>), which
/// the trigger packet's guide type subs 7 and 8 enter (CTriggerService FUN_141863e50 / FUN_141864010). The state has no
/// frame of its own (State::vfunc_3 is empty, state.cpp:594): the body does not move and the move keys do nothing.
/// STILL-OPEN: State::vfunc_8 (state.cpp:634-640), a skill key casting from the state; State::vfunc_4's speed setup
/// (vfunc_10, state.cpp:600-611); other players in the state (their sync records); the own pc's sync record carries state
/// 0x35 sub 0 but no state data (vfunc_27, @0x1417c5680, is not read).
/// </summary>
public partial class Player
{
    readonly TriggerEmotion triggerEmotion = new();
    static readonly System.Collections.Generic.HashSet<string> MissingTriggerEmotions = new(System.StringComparer.OrdinalIgnoreCase);
    /// <summary>The body/name pairs logged as missing so far (the scene check).</summary>
    internal static int MissingTriggerEmotionsLogged => MissingTriggerEmotions.Count;
    double triggerEmotionLeft = -1;   // seconds until the played sequence ends (its EndOfSequence); below 0 none plays

    /// <summary>The state's m_nFlag while it runs (State::vfunc_16 of the current state).</summary>
    public bool TriggerEmotionWeapons => State == MoveState.TriggerEmotion && triggerEmotion.Flag != 0;

    /// <summary>
    /// vfunc_59(0x35, data, 0, bForce) on the own pc. PC::vfunc_59 (pc.cpp:1189-1194) refuses it while dead (vfunc_124);
    /// CStateManager::ChangeState (statemanager.cpp:291-314) keeps the running state when it is already 0x35 and bForce is
    /// 0 (State::vfunc_25 returns true, state.cpp:751-756). Then vfunc_4 (@0x1417c4500, stateemotionidle.cpp:384-416):
    /// SendRequestCube with a held item, the data copied, the weapons in the hands with the flag (FUN_141657c80(true)),
    /// and the first name played at speed 1 without a loop.
    /// Riding, PCBase::vfunc_59 (pcbase.cpp:1107-1110) hands 0x35 to the ridee, which registers StateTriggerEmotion
    /// (ridee.cpp:373): the one body here enters it as the mount, the names play on the mount's model (m_pOwner is the
    /// ridee), and the rider keeps StateRide, whose pose for a ridee state other than walk, swim, jump, land and idle is
    /// rideAniPC (StateRideAnim.For). The request cube and the flag's weapons stay the rider's: FUN_1417b84b0
    /// (state.cpp:824-833) gives the ridee's MyPC rider.
    /// </summary>
    public void EnterTriggerEmotion(TriggerEmotionData data)
    {
        if (DeadFlag) return;
        if (RideeRefuses(0x35)) return;
        if (State == MoveState.TriggerEmotion && !data.Force) return;
        CancelSkillSequence();                              // the vfunc_59 leaves StateSkill (State::vfunc_5): the own cast ends
        Enter(MoveState.TriggerEmotion);
        HeldStateEntered?.Invoke(Ms2.Ui.HeldItemState.TriggerEmotion);
        string first = triggerEmotion.Enter(data, (long)(gameTime * 1000));
        UpdateWeaponStance();
        PlayTriggerEmotion(first);
    }

    /// <summary>PCBase::PlayAnimation (@0x14166dd20, pcbase.cpp:1521-1527) of a body sequence by name; the time to its end
    /// is kept for EndOfSequence. A name the body has no sequence for plays nothing (CAnimationManager::PlayAnimation returns
    /// false on an invalid sequence id, animationmanager.cpp:238-244) and the body keeps the sequence it plays. Every body
    /// sequence registers END_OF_SEQUENCE (animationcallbackmanager.cpp:163-164, 345-346) and CStateManager::OnEndOfSequence
    /// (statemanager.cpp:510-514) hands any sequence's end to the running state, so the playing one's next end runs
    /// EndOfSequence as the missing name's would have. Such a name is logged once per body, so a name the port fails to
    /// find shows up; the trigger data names two the bodies lack (Hello_A, Emotion_Surprise_A).</summary>
    void PlayTriggerEmotion(string name)
    {
        triggerEmotionLeft = -1;
        if (Mount != null) { PlayMountTriggerEmotion(Mount, name); return; }
        if (string.IsNullOrEmpty(name) || Anims == null || Anim == null) return;
        string key = Anims.Sequence(name);
        if (key == null)
        {
            if (MissingTriggerEmotions.Add($"{Anims.BodyDir}/{name}"))
                Godot.GD.PushWarning($"trigger emotion: the {Anims.BodyDir} body has no sequence \"{name}\" ({Ms2.Formats.Model.BodySequences.Entry(Anims.BodyDir, name)}); the playing sequence's end moves the state on");
            triggerEmotionLeft = PlayingSequenceLeft(Anim);
            return;
        }
        PlaySequence(key, 1f, restart: true);
        triggerEmotionLeft = Anim.GetAnimation(key).Length + System.Math.Max(blendHold, 0f);
    }

    /// <summary>The ridee's PlayAnimation of the name (stateemotionidle.cpp:410-414, 446-457 with m_pOwner the ridee) on the
    /// mount's kfm, from its start, at speed 1. A kfm without the name plays nothing; the mount's playing sequence's end
    /// moves the state on, as the pc body's does.</summary>
    void PlayMountTriggerEmotion(Mount m, string name)
    {
        if (string.IsNullOrEmpty(name) || m.Anim == null) return;
        string key = m.SequenceKey(name);
        if (key == null)
        {
            if (MissingTriggerEmotions.Add($"{m.KfmEntry}/{name}"))
                Godot.GD.PushWarning($"trigger emotion: the mount kfm {m.KfmEntry} has no sequence \"{name}\"; the playing sequence's end moves the state on");
            triggerEmotionLeft = PlayingSequenceLeft(m.Anim);
            return;
        }
        m.PlayCast(key, 1f);
        triggerEmotionLeft = m.Length(key);
    }

    /// <summary>The seconds until the sequence the player plays reaches its end (its "end" text key, which a looped sequence
    /// passes each cycle); -1 when none plays, as a clamped sequence already past its end raises no more ends.</summary>
    static double PlayingSequenceLeft(Godot.AnimationPlayer a)
    {
        if (a == null || !a.IsPlaying() || string.IsNullOrEmpty(a.CurrentAnimation)) return -1;
        double len = a.CurrentAnimationLength, speed = System.Math.Abs(a.GetPlayingSpeed());
        if (len <= 0 || speed <= 0) return -1;
        double left = len - a.CurrentAnimationPosition;
        return (left > 0 ? left : len) / speed;
    }

    /// <summary>The state's frame: no move (vfunc_3 is empty). When the played sequence ends, EndOfSequence (@0x1417c47d0,
    /// stateemotionidle.cpp:431-460) plays the next name or goes back to StateIdle (vfunc_59(1)).</summary>
    void TriggerEmotionUpdate(float dt)
    {
        kVel = Godot.Vector3.Zero;
        if (triggerEmotionLeft < 0) return;
        triggerEmotionLeft -= dt;
        if (triggerEmotionLeft > 0) return;
        string next = triggerEmotion.EndOfSequence((long)(gameTime * 1000));
        if (next == null) { Enter(MoveState.Idle); return; }
        PlayTriggerEmotion(next);
    }

    /// <summary>vfunc_5 (@0x1417c4770, stateemotionidle.cpp:419-423): m_nFlag = 0.</summary>
    void TriggerEmotionExit()
    {
        triggerEmotion.Leave();
        triggerEmotionLeft = -1;
    }
}
