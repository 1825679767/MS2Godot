using System;
using Godot;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot;

// The own player's death and revival states (StateDead 0xc, StateRevival 0x18), entered by the server's packets only.
public partial class Player
{
    string deadSequence;    // the sequence StateDead::vfunc_4 picked: DEAD, or the revive-in-place MODEPVP_DEAD entry
    bool deadReviveInPlace; // true while StateDead keeps the body visible (statedead.cpp:129-134)
    /// <summary>True when StateDead was entered with revive-in-place (body stays shown while shadow is disabled).</summary>
    public bool DeadReviveInPlace => deadReviveInPlace;

    /// <summary>
    /// PC::vfunc_124 (pc.cpp:1199) refuses every state but death and revival (and observer 0x3f): set by the live session from
    /// MyCharacter.DeathOnlyStates. A player the own FieldAddUser added dead (scenestategame.cpp:11185: FUN_14166ce50(1), no
    /// vfunc_59) has the flag and no state: CStateManager starts at m_nCur 0 (statemanager.cpp:195), nothing registered there.
    /// Here the body stays in the state it had and takes no other; the move, jump and click-move input is not read (MyPC's
    /// input paths return while IsDead, mypc.cpp:1346, 2210, 4518). The server's Revival clears it. The new body's load
    /// enters its first state past the flag (<see cref="EnterLoadFall"/>).
    /// </summary>
    public bool DeadFlag;

    bool loadEntry;   // the load's own ChangeState, which PC::vfunc_124 does not gate and whose exits send nothing (LoadEnter)

    /// <summary>
    /// The new body's load (pcbase.cpp:922, FUN_1416795e0 at :3557-3567) enters the state queued since the constructor, 5
    /// (m_unk_c48(5), pcbase.cpp:792), through CStateManager::ChangeState itself, for every new body: StateFall. Riding (the
    /// load mounts the packet's ride first, vfunc_120 at :921) it goes to the ridee's vfunc_59, which takes 5
    /// (ridee.cpp:365-374): the mount falls. Alive, the fall's touchdown enters StateLand (StateFall::vfunc_9's
    /// vfunc_59(4), statefall.cpp:218), whose sequence end goes on to the idle. Dead: PC::vfunc_124's refusal is only in
    /// PC::vfunc_59 (pc.cpp:1189-1193), so the load's fall goes past the flag; the body plays JUMP_FALL with the fall's
    /// gravity, and its touchdown's vfunc_59(4) is refused, so it stays in the fall on the ground until the Revival.
    /// Called by the live session for the field's own body, which is built once per field entry (no state yet); a repeat
    /// add on the same field is <see cref="EnterAddedAgain"/>. A body already in the fall (or, dead, in StateDead or
    /// StateRevival) here keeps it, as ChangeState returns for the current state (statemanager.cpp:297).
    /// </summary>
    public void EnterLoadFall()
    {
        if (State == MoveState.Fall || (DeadFlag && State is MoveState.Dead or MoveState.Revival)) return;
        if (!DeadFlag)
        {
            // the new body has no death: a StateDead or StateRevival left on this body from before is left
            deadSequence = null;
            deadReviveInPlace = false;
        }
        LoadEnter();
    }

    /// <summary>The load's ChangeState(5) on this body, past PC::vfunc_124's dead gate. The exits it runs are the old body's
    /// local cleanups only: the client drops the old body without its state's vfunc_5 (<see cref="EnterAddedAgain"/>), so
    /// what those exits send (StateJump's SendStateChange(1, 6), StateHold's ride mode 4, StateUseFurniture's mode 5) is not
    /// sent.</summary>
    void LoadEnter()
    {
        loadEntry = true;
        try { Enter(MoveState.Fall); }
        finally { loadEntry = false; }
    }

    /// <summary>
    /// A repeat of the own FieldAddUser on the same field, which keeps this body: OnAddUser makes a new MyPC for every
    /// FieldAddUser (scenestategame.cpp:11115-11120), whose load enters its queued fall (<see cref="EnterLoadFall"/>, with
    /// the dead flag already synced from the packet). WorldService::OnObjectCreated makes the new body the MyPC
    /// (worldservice_1.cpp:3126-3145) and drops the old one with its state manager, whose current state is never left
    /// through vfunc_5; the new body's manager holds only the queued fall (FUN_1416795e0, pcbase.cpp:3557-3567). So a
    /// skill (StateSkill) or an interaction (StateInteraction's animation) running on this body does not go on: both end
    /// here, before the fall, the way the body would hold neither (the session drops the interaction's cast record). The new
    /// manager starts at state 0 (statemanager.cpp:195), so its ChangeState(5) always enters the fall: from a fall it starts
    /// again (the fall start unset, JUMP_FALL from its first frame), and from StateDead or StateRevival too, dead or not
    /// (the load's ChangeState is past PC::vfunc_124's gate, pc.cpp:1189-1193): the new body was never in StateDead, so it is
    /// shown with its shadow and falls (dead, it then holds the fall until the Revival, as a body added dead does). The old
    /// body's tomb goes with it (the session's part, CBreakableObject's destructor, breakableobject.cpp:147-177).
    /// </summary>
    public void EnterAddedAgain()
    {
        CancelSkillSequence();
        StopInteractAnim();
        deadSequence = null;
        deadReviveInPlace = false;
        bool falling = State == MoveState.Fall;
        LoadEnter();
        // Enter into the current state sets the fall start again (the old fall's exit clears it) but plays nothing: the new
        // body's StateFall::vfunc_4 (statefall.cpp:93-130) starts JUMP_FALL from its first frame
        if (falling && State == MoveState.Fall) PlayAct(Act.JumpFall, restart: true, setNameFirst: true);
    }

    /// <summary>The own FieldAddUser of another channel on the body that stayed at the server's place (not the client's, whose new
    /// MyPC always falls in): what <see cref="EnterAddedAgain"/> ends of the old body ends, and it goes on standing.</summary>
    public void EnterKeptInPlace()
    {
        CancelSkillSequence();
        StopInteractAnim();
        deadSequence = null;
        deadReviveInPlace = false;
    }

    /// <summary>True in StateDead or StateRevival, or with <see cref="DeadFlag"/>: the move, jump and click-move input is not read.</summary>
    public bool DeathHoldsMove => DeadFlag || State is MoveState.Dead or MoveState.Revival;

    /// <summary>
    /// MyPC::vfunc_137's vfunc_59(0xc) (mypc.cpp:1346-1348) -> StateDead::vfunc_4 (@0x1417c2530, statedead.cpp:104-171).
    /// <paramref name="reviveInPlace"/>: a PvP point or a field with HasAutoRevivalType1 plays MODEPVP_DEAD (0x40) entry
    /// <paramref name="reviveAnim"/> (the PvP team, or the constant ShadowWorldAutoReviveDeadAction) instead of DEAD (0x34);
    /// the normal case hides the body (vfunc_23(1): PC::vfunc_23 clears the entity's IsVisible 0xa0b6b179 and hides the
    /// equipment) and the live session builds the tombstone (PC::FUN_14165cac0, <see cref="Movement.PlayerTombstone"/>); the
    /// revive-in-place case shows it (vfunc_23(0)). The state has no vfunc_8 and no exit of its own:
    /// it lasts until the server's Revival (<see cref="EnterRevival"/>). Entering it again (each DeadUser) does nothing:
    /// CStateManager::ChangeState (statemanager.cpp:297) returns for the current state, State::vfunc_25 answering true.
    /// The camera is not touched: neither the state (vfunc_4, vfunc_3, vfunc_5) nor the camera modes test the death, so the
    /// field camera keeps following the player's position (Field.UpdateCamera) with the body hidden, and zoom and rotation
    /// stay live.
    /// Both cases turn the shadow off (vfunc_31(false)); leaving StateDead turns it on (StateDead::vfunc_5, statedead.cpp:182).
    /// vfunc_23's tails and random target effect hide with the body (<see cref="BodyShownSet"/>). The live session (LiveSession.OwnDeathState) raises the guide trigger for a revival-blocked death and plays the MyPC death effect:
    /// dead_Start_MyPC once at the body's place, dead_Start_MyPC_PvP (in place) kept on the body until <see cref="DeadExit"/>.
    /// </summary>
    public void EnterDead(bool reviveInPlace, int reviveAnim)
    {
        if (State == MoveState.Dead) return;
        if (RideeRefuses(0xc)) return;  // riding: MyPC::vfunc_137's vfunc_59(0xc) goes to the ridee, which has no StateDead
        CancelSkillSequence();          // vfunc_59 leaves StateSkill (State::vfunc_5)
        StopInteractAnim();
        deadSequence = reviveInPlace ? Anims?.NameAt(Act.ModePvpDead, reviveAnim) : Anims?.Name(Act.Dead, WeaponPrefix);
        deadReviveInPlace = reviveInPlace;
        Enter(MoveState.Dead);
        kVel = Vector3.Zero;
        ClearStairSmooth();
        SetBodyShown(reviveInPlace);
        CameraSnap?.Invoke();           // not in the original: the field camera's option blends stop
        FieldShadows.SetShadowEnabled(this, false);
        if (deadSequence != null && Anim != null && Anim.HasAnimation(deadSequence)) PlaySequence(deadSequence, 1f, true);
    }

    /// <summary>StateDead::vfunc_5 (@0x1417c29b0, statedead.cpp:179-185) ran: the state was left for any other. The own death
    /// effect kept in m_nEffect is stopped there (the live session's handler).</summary>
    public event Action DeadExit;

    /// <summary>
    /// OnRevival's vfunc_59(0x18) (scenestategame.cpp:7400) -> StateRevival: vfunc_4 plays REVIVAL (0x33); the sequence's end
    /// (EndOfSequence, vfunc_59(1)) goes to StateIdle. A body without the sequence goes straight on to idle. The state has no
    /// vfunc_3: the controller does not move while it plays.
    /// </summary>
    public void EnterRevival()
    {
        if (RideeRefuses(0x18)) return;   // riding: the ridee has no StateRevival (pcbase.cpp:1107-1110, ridee.cpp:365-374)
        deadSequence = null;
        deadReviveInPlace = false;
        SetBodyShown(true);
        FieldShadows.SetShadowEnabled(this, true);   // StateDead::vfunc_5
        CancelSkillSequence();
        Enter(MoveState.Revival);
        kVel = Vector3.Zero;
        ClearStairSmooth();
        CameraSnap?.Invoke();             // not in the original: the field camera's option blends stop
        var name = Anims?.Name(Act.Revival, WeaponPrefix);
        if (name == null || Anim == null || !Anim.HasAnimation(name)) { Enter(MoveState.Idle); return; }
        PlaySequence(name, 1f, true);
    }

    /// <summary>
    /// OnUserState's vfunc_59(state) (scenestategame.cpp:5766) for a state other than 0xc and 0x18 that PC::vfunc_124
    /// (pc.cpp:1199) lets in: the death and revival states are left. The other user states have no body state here, so the
    /// body goes to idle. Outside StateDead and StateRevival it does nothing.
    /// </summary>
    public void LeaveDeath()
    {
        if (State is not (MoveState.Dead or MoveState.Revival)) return;
        deadSequence = null;
        deadReviveInPlace = false;
        SetBodyShown(true);
        FieldShadows.SetShadowEnabled(this, true);   // StateDead::vfunc_5
        Enter(MoveState.Idle);
        ClearStairSmooth();
    }

    /// <summary>PC::vfunc_23(!shown) on the body: the character root hidden or shown. Leaving StateDead shows it again
    /// (StateDead::vfunc_5, statedead.cpp:181: vfunc_23(0)), for the revival and any other next state. The equipment is
    /// tagged with the default reason on the hide (CEquipment::FUN_1411e8eb0) and untagged on the show (FUN_1411e9020,
    /// pc.cpp:4633-4638), so the worn item effects stop and start again from their start
    /// (<see cref="Look.PlayerLook.SetItemEffectsShown"/>), as for the other players' bodies. PCBase::vfunc_23
    /// (pcbase.cpp:1052-1057) passes it on to the ridee.</summary>
    void SetBodyShown(bool shown)
    {
        if (Visual != null && Visual.Visible != shown)
        {
            Visual.Visible = shown;
            Look.PlayerLook.SetItemEffectsShown(this, shown);
        }
        BodyShownSet?.Invoke(shown);
        Mount?.SetShown(shown);
    }

    /// <summary>The rest of PC::vfunc_23(!shown) (pc.cpp:4640-4653): the tails shown or hidden.</summary>
    public Action<bool> BodyShownSet;

    /// <summary>PC::vfunc_23(!shown) from a state of the own pc (StateTaxiCall's 0x67 hide and its vfunc_5 show,
    /// statetaxicalldata.cpp:268, @0x1417fd600).</summary>
    public void ShowBody(bool shown) => SetBodyShown(shown);

    /// <summary>PCBase m_unk_c08, the hide reasons (bit 2: a hideRider mount).</summary>
    int hideReasons;
    public bool IsHidden => hideReasons != 0;

    /// <summary>PCBase::AddHideReason (@0x14166ca20) / RemoveHideReason (@0x14166ca80): nothing when the bit already has that
    /// value, else ApplyHideReasons (@0x14166cb30): vfunc_23(1) while any reason is set, vfunc_23(0) when none is, the ridee
    /// with it, which reason 2 alone shows again. The simple shadow follows: SetShadowVisible(false) while hidden, (true) when
    /// shown (pcbase.cpp:1188-1203).</summary>
    public void SetHideReason(int reason, bool on)
    {
        int bit = 1 << reason;
        if (((hideReasons & bit) != 0) == on) return;
        hideReasons = on ? hideReasons | bit : hideReasons & ~bit;
        SetBodyShown(hideReasons == 0);
        if (hideReasons == 1 << HideReasonRide) Mount?.SetShown(true);
        FieldShadows.SetShadowVisible(this, hideReasons == 0);
    }

    /// <summary>The hide reason of a hideRider mount (pcbase.cpp:3331-3333).</summary>
    public const int HideReasonRide = 2;

    /// <summary>PCBase::FUN_14166cb00 (@0x14166cb00): the hide reason's bit is set.</summary>
    public bool HasHideReason(int reason) => (hideReasons & (1 << reason)) != 0;

    /// <summary>The hide reason of the field's HideMyPC property (field property 3).</summary>
    public const int HideReasonField = 1;

    /// <summary>PCBase::IsDead: <see cref="DeadFlag"/> outside StateRevival (OnRevival clears it before entering 0x18,
    /// scenestategame.cpp:7397-7401), or StateDead.</summary>
    public bool IsDead => (DeadFlag && State != MoveState.Revival) || State == MoveState.Dead;

    /// <summary>UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:195-213, called with IsDead from UINameTag::Entity::vfunc_8,
    /// uinametag.cpp:320-334): StateObserver (0x3f) always hides the name tag even while dead; otherwise a living body hidden
    /// by vfunc_23(1) (without a visible ridee) or buff-hidden (FUN_141674bc0) hides its name tag while a dead one keeps it.
    /// OnRevival clears IsDead before entering StateRevival 0x18 (scenestategame.cpp:7397-7401), so StateRevival is not dead
    /// even while DeadFlag is still waiting on the HP PlayerStat.</summary>
    public bool HidesNameTag => HudState.HidesPart;

    /// <summary>What UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:185-214) reads from the local player for every HUD part over
    /// it (the name tag, the buff balloon @0x14128ec60, the shield bar @0x140e85dd0): its client state (0x3f hides), the hide
    /// flag (FUN_14123c660: the body hidden without a visible ridee), the buff list's hide (FUN_141674bc0) and IsDead.</summary>
    public Ms2.Ui.Hud.PcHudState HudState => Ms2.Ui.Hud.PcHudState.Of(
        ClientStateId,
        IsDead,
        Visual is { Visible: false } && Mount?.Visual is not { Visible: true },
        BuffHidden);

    /// <summary>The own buff list's IsHidden (FUN_141674bc0): UIHudEntity::Entity::vfunc_8 takes the name tag away for it too,
    /// whatever the body alpha (the list tells it, <see cref="Ms2.Ui.Skills.IBuffBody.SetListHidden"/>).</summary>
    public bool BuffHidden;
    /// <summary>The buff list's scale multiplier (m_fScaleA8): the walk and run sequences' rate follows it (PCBase::vfunc_97).</summary>
    public float BuffScaleA8 = 1f;
    /// <summary>GetScale / GetScaleAC: the ratio easing to <see cref="BuffScaleA8"/> (PC::vfunc_52, pc.cpp:1121), this PC's GetScale.</summary>
    public float BuffRatio = 1f;

    /// <summary>The own PC's vfunc_26 at the client-space <paramref name="pos"/>: its body box, on a mount the ridee's
    /// (PCBase::vfunc_26, pcbase.cpp:969-974) at the ridee's scale and lift.</summary>
    public Ms2.Ui.Skills.HitBox HitBody(System.Numerics.Vector3 pos) => Mount is { Data: { } rd } mount
        ? Ms2.Ui.Skills.SkillHit.RideeBody(rd.Width, rd.Depth, rd.Height, pos, FacingRotZ, mount.BodyScale, mount.SequenceLift(mount.Current))
        : Ms2.Ui.Skills.SkillHit.PlayerBody(pos, FacingRotZ, BuffRatio, SequenceLift);

    /// <summary>FieldPropertyHideMyPCCli::vfunc_4 (@0x140b27700) / vfunc_5 (@0x140b27790), fieldpropertycli.cpp:146-171, on
    /// the local player: AddHideReason(1) or RemoveHideReason(1), then the same on its ridee when it rides.</summary>
    public void SetHideMyPC(bool on)
    {
        SetHideReason(HideReasonField, on);
        Mount?.SetHidden(on);
    }

    /// <summary>StateDead::vfunc_3 (statedead.cpp): vfunc_68(zero, t), gravity only; StateRevival: the sequence's end.</summary>
    void DeathUpdate()
    {
        kVel = Vector3.Zero;
        if (State != MoveState.Revival) return;
        var name = Anims?.Name(Act.Revival, WeaponPrefix);
        if (stateTime > 0.05f && (CurrentAnim != name || (blendHold < 0 && !Anim.IsPlaying()))) Enter(MoveState.Idle);
    }
}
