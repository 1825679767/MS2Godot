using Godot;
using Ms2.Ui;

namespace Ms2Godot;

/// <summary>
/// Own-PC StateUseFurniture (state 0x29, stateusefurnituredata.cpp:156-395): sitting or lying on a housing furniture cube.
/// Entered by <see cref="EnterUseFurniture"/> on FunctionCube mode 6 (<c>UseAction.UseFurniture</c>); each frame the input
/// (<c>vfunc_8</c>, <see cref="UseFurnitureState.CheckOwnInput"/>) and the pose on the cube's bone (<c>vfunc_3</c>,
/// <see cref="UseFurniturePose"/>); every exit runs <see cref="UseFurnitureExit"/> (<c>vfunc_5</c>) from
/// <see cref="Enter(MoveState)"/>.
/// </summary>
public partial class Player
{
    public readonly UseFurnitureState Furniture = new();

    /// <summary>Leaving StateUseFurniture with the cube found at the enter: FunctionCube mode 5 with its key
    /// (stateusefurnituredata.cpp:336-347).</summary>
    public event Action<string> FurnitureExited;

    /// <summary>Starts the kept <c>firstEffectStart</c> on the PC (:198); returns its handle for the stop.</summary>
    public Func<string, int> StartFurnitureEffect;
    /// <summary>Stops the kept start effect (FUN_1411a6060, :322).</summary>
    public Action<int> StopFurnitureEffect;
    /// <summary>Plays <c>firstEffectEnd</c> once on the PC (InsertEffect, :325-332).</summary>
    public Action<string> InsertFurnitureEffect;

    /// <summary>The cube entity's <c>firstPCBone</c> in the world (<c>pNode->GetObjectByName(m_strStr98)</c>, :237-241),
    /// from the field's cube layer; <see cref="UseFurnitureState.BoneFind.NoNode"/> for a cube the layer does not draw.</summary>
    public UseFurnitureState.BoneLookup FurnitureBone;

    /// <summary>The cube entity's active sequence time (vfunc_3, :216-222), from the field's cube layer; false for a cube
    /// with no actor.</summary>
    public UseFurnitureState.SequenceTimeLookup FurnitureCubeTime;

    /// <summary>
    /// vfunc_59(0x29) with the cube key (StateUseFurnitureData, FunctionCube mode 6 flag 1, functioncubeobject.cpp:2453):
    /// CStateManager::ChangeState (statemanager.cpp:297) is not forced, so a PC already in 0x29 stays as it is; then
    /// StateUseFurniture::vfunc_4 (@0x141282ca0, stateusefurnituredata.cpp:167-204).
    /// </summary>
    public bool EnterUseFurniture(string cubeKey, FunctionCubes cubes)
    {
        if (State == MoveState.UseFurniture) return false;
        if (DeadFlag || RideeRefuses(UseFurnitureState.StateId)) return false;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.UseFurniture);
        var gp = GlobalPosition;
        var enter = Furniture.Enter(cubeKey, cubes, new System.Numerics.Vector3(gp.X, -gp.Z, gp.Y));
        if (!string.IsNullOrEmpty(enter.EmotionId))
            PlayFace(enter.EmotionId, true);
        if (!string.IsNullOrEmpty(enter.Animation))
            PlayFurnitureAnimation(enter.Animation);
        if (!string.IsNullOrEmpty(enter.StartEffect) && StartFurnitureEffect != null)
            Furniture.ActiveEffectHandle = StartFurnitureEffect(enter.StartEffect);
        return true;
    }

    /// <summary>
    /// <c>PlayAnimation(m_strModel /*firstAnimation*/, 1.0f, false, false)</c> (stateusefurnituredata.cpp:188-190):
    /// PCBase::PlayAnimation (@0x14166dd20, pcbase.cpp:1521) to CAnimationManager::PlayAnimation (animationmanager.cpp:238-290),
    /// which takes the weapon prefix plus the name first, else the bare name, and returns false without a play for the
    /// sequence already the target (bForce false, :274-275). The body's clips are keyed by the lower-case kf name and loaded
    /// on first use (<see cref="ActionAnims.Played"/>), so the data's mixed-case name is resolved, not played as given. A
    /// sequence that starts activates when its transition from the sequence before ends (NiActorManager's AnimActivated,
    /// StateUseFurniture::AnimActivated :361-375), which arms the sync to the cube's time. Returns the key, null when the
    /// body lacks the name (the client's false: the pose stays).
    /// </summary>
    public string PlayFurnitureAnimation(string name)
    {
        if (Anims == null || Anim == null) return null;
        string key = Anims.Played(name, WeaponPrefix);
        if (key == null) return null;
        if (key == CurrentAnim && Anim.IsPlaying()) return key;
        // PlaySequence's transition: none for the first sequence or the same one
        var tr = string.IsNullOrEmpty(CurrentAnim) || key == CurrentAnim ? null : Anims.Transition(CurrentAnim, key) ?? Anims.DefaultTransition;
        PlaySequence(key, 1f, restart: false);
        Furniture.AnimationStarted(Anims.SequenceName(key), gameTime, tr?.Duration ?? 0);
        return key;
    }

    /// <summary>
    /// StateUseFurniture::vfunc_3's head (stateusefurnituredata.cpp:212-229), once after the furniture sequence activated:
    /// the PC's active sequence takes the cube entity's sequence time (PCBase::FUN_14166de50 ->
    /// CAnimationManager::SetAnimationOffset, animationmanager.cpp:310-319, NiControllerSequence::SetOffset), so the body
    /// and the cube play in phase. The sequence activates when its transition ends (a BLEND's held first frame,
    /// NiControllerSequence.cpp:398-406, then AnimActivated, NiActorManager.cpp:498-507), so the sync follows the hold. A
    /// sync taken under a new held blend changes nothing (that blend's end sets the offset again). Nothing allocated; the time is the
    /// cube clip's position in its cycle (STILL-OPEN: the client's offset is the cube sequence's whole run; the two agree
    /// while the cube's cycle is the PC sequence's).
    /// </summary>
    void SyncFurniturePhase()
    {
        // a stopped clip keeps the sync pending (nothing to offset yet)
        if (Anim != null && Anim.IsPlaying() && Furniture.TakePhaseSync(FurnitureCubeTime, out double seconds) && blendHold < 0 && !string.IsNullOrEmpty(CurrentAnim))
        {
            double len = Anim.CurrentAnimationLength;
            bool loop = len > 0 && Anim.GetAnimation(CurrentAnim) is { } a && a.LoopMode != Animation.LoopModeEnum.None;
            Anim.Seek(UseFurnitureState.SequenceTimeAt(seconds, len, loop), true);
        }
        // the activation after the sync: the client's actor manager raises it after the state's frame, the sync is the next
        if (Furniture.ActivationPending) Furniture.TickActivation(gameTime, Anims?.SequenceName(CurrentAnim), blendHold >= 0);
    }

    /// <summary>vfunc_59(1) from StateUseFurniture: the server's flag 0 for the own PC (functioncubeobject.cpp:2453-2456), the
    /// field or character leave.</summary>
    public void LeaveUseFurniture()
    {
        if (State == MoveState.UseFurniture) Enter(MoveState.Idle);
    }

    /// <summary>
    /// StateUseFurniture::vfunc_8 (@0x141283d80, stateusefurnituredata.cpp:287-315): a pressed up key takes a ladder or rope
    /// (TryUseChairOrBed(1)), a pressed down key a ladder (TryUseChairOrBed(2)), a pressed key ending the input either way;
    /// the jump key on the ground (FUN_141671a30) jumps (vfunc_59(6, 0, 0x25)); a move goes to StateWalk; the crawl key held
    /// (0x493e5) to StateCrawl (:302-303); else the skill
    /// poll, whose cast starts from the saved position (<see cref="FurnitureCastFrom"/>, the HUD's own cast). Then
    /// vfunc_3's pose (<see cref="UseFurniturePose"/>).
    /// </summary>
    void UseFurnitureUpdate(Vector2 input, bool upPressed, bool downPressed, Vector3 dir, bool hasInput)
    {
        kVel = Vector3.Zero;
        Velocity = Vector3.Zero;
        switch (Furniture.CheckOwnInput(input.Y > 0 && upPressed, input.Y < 0 && downPressed, Grounded, JumpHeld, hasInput, CrawlHeld))
        {
            case UseFurnitureState.OwnInput.TakeUp:
                if (TryLadder(1) || TryRope(1)) return;
                break;
            case UseFurnitureState.OwnInput.TakeDown:
                if (TryLadder(2)) return;
                break;
            case UseFurnitureState.OwnInput.Jump:
                StartJump(dir, hasInput, 0x25);
                return;
            case UseFurnitureState.OwnInput.Move:
                Enter(MoveState.Walk);
                return;
            case UseFurnitureState.OwnInput.Crawl:
                TakeCrawl();
                return;
        }
        UseFurniturePose();
    }

    /// <summary>
    /// StateUseFurniture::vfunc_3 (@0x141283340, stateusefurnituredata.cpp:207-284): with the cube and
    /// <c>firstUsePCMove</c>, the PC on the cube entity's bone (<see cref="UseFurnitureState.ComputeBonePose"/>, its full
    /// rotation as vfunc_21(kDir)); a cube no longer in the field (its scene root gone) leaves to StateIdle (:278-283), a
    /// root without the bone does nothing. Stand-in: a cube the layer does not draw here (no node to ask) is posed on its own
    /// placement instead of leaving, since its missing node is the port's, not the field's.
    /// </summary>
    void UseFurniturePose()
    {
        SyncFurniturePhase();
        if (!Furniture.HasCube || !Furniture.UsePcMove) return;
        var cube = Cubes?.Cells?.Functions.Find(Furniture.FurnitureKey);
        if (cube == null) { Enter(MoveState.Idle); return; }
        System.Numerics.Vector3 bonePos = default;
        System.Numerics.Matrix4x4 boneRot = default;
        var find = FurnitureBone != null
            ? FurnitureBone(Furniture.FurnitureKey, Furniture.BoneName, out bonePos, out boneRot)
            : UseFurnitureState.BoneFind.NoNode;
        if (find == UseFurnitureState.BoneFind.NoBone) return;
        var pose = find == UseFurnitureState.BoneFind.Found
            ? UseFurnitureState.ComputeBonePose(bonePos, boneRot, Furniture.Translation, Furniture.RotationDeg)
            : UseFurnitureState.ComputeBonePose(cube.Position, cube.Rotation, Furniture.Translation, Furniture.RotationDeg);
        GlobalPosition = new Vector3(pose.Position.X, pose.Position.Z, -pose.Position.Y);
        FaceFurniture(pose);
    }

    /// <summary>vfunc_21(kDir) with the bone's full rotation (:274): the facing turns by its pitch and roll too; the yaw is
    /// its Z, which a fixed Z rotation replaces (PCBase::vfunc_21, pcbase.cpp:930-936) before EulerToMatrix. StateUseFurniture
    /// never calls vfunc_68 (pcbase.cpp:1864-1870), so no turn step runs on the client while the furniture is in use; and
    /// PCBase::TurnTowardTargetYaw (pcbase.cpp:1390-1414) starts from vfunc_20() and changes only its Z, so the pitch and roll
    /// stay. Here the frame's turn (<see cref="TurnTowardTargetYaw"/>) keeps this whole rotation as it keeps HoldPlace's, and
    /// the state's exit (<see cref="Enter(MoveState)"/>) turns the body by its yaw alone again.</summary>
    void FaceFurniture(in UseFurnitureState.BonePose pose)
    {
        yawDeg = FixRotZ(targetYawDeg = pose.EulerDeg.Z);
        var rot = pose.Rotation;
        if (yawDeg != pose.EulerDeg.Z)   // EulerXyzDeg's column form Rx * Ry * Rz, transposed (row-vector)
        {
            const float Rad = Mathf.Pi / 180f;
            rot = System.Numerics.Matrix4x4.CreateRotationZ(yawDeg * Rad) * System.Numerics.Matrix4x4.CreateRotationY(pose.EulerDeg.Y * Rad)
                * System.Numerics.Matrix4x4.CreateRotationX(pose.EulerDeg.X * Rad);
        }
        nodeTurnRotation = Ms2Rotation(rot).GetRotationQuaternion();
        nodeTurn = true;
        var v = Mount?.Visual ?? Visual;
        if (v != null) v.Quaternion = nodeTurnRotation;
    }

    /// <summary>An MS2 rotation (row-vector, Z up) as a Godot basis: Godot (x, y, z) = MS2 (x, z, -y), so the basis
    /// columns are the images of MS2 X, Z and -Y.</summary>
    public static Basis Ms2Rotation(in System.Numerics.Matrix4x4 r) => new(
        new Vector3(r[0, 0], r[0, 2], -r[0, 1]),
        new Vector3(r[2, 0], r[2, 2], -r[2, 1]),
        new Vector3(-r[1, 0], -r[1, 2], r[1, 1]));

    /// <summary>The seated skill poll (stateusefurnituredata.cpp:307-313): the record's position (<c>m_vPos50</c>) and the
    /// PC's (vfunc_19) are the saved one before vfunc_102. False while not seated.</summary>
    public bool FurnitureCastFrom(out System.Numerics.Vector3 position)
    {
        position = Furniture.SavedPosition;
        if (State != MoveState.UseFurniture || !Furniture.Active) return false;
        GlobalPosition = new Vector3(position.X, position.Z, -position.Y);
        return true;
    }

    /// <summary>StateUseFurniture::vfunc_5 (@0x141284050, stateusefurnituredata.cpp:318-358): the kept start effect stops,
    /// the end effect plays once; with the cube the own PC sends mode 5 and goes back to the saved position; then upright
    /// with its current yaw (SetRotationAndTargetYaw((0, 0, vfunc_20().z))). The face is not rested here: the furniture's
    /// emotion stays until StateIdle's entry rests it (FUN_14166f8f0(0, 1), stateidle.cpp:190) or its timer ends.</summary>
    void UseFurnitureExit()
    {
        var r = Furniture.Exit(isOwnPc: true);
        if (!r.WasActive) return;
        if (r.StopEffectHandle != 0) StopFurnitureEffect?.Invoke(r.StopEffectHandle);
        if (!string.IsNullOrEmpty(r.EndEffect)) InsertFurnitureEffect?.Invoke(r.EndEffect);
        if (r.SendEndPacket && !loadEntry) FurnitureExited?.Invoke(r.CubeKey);   // not by the load's entry (LoadEnter)
        if (r.HadCube)
            GlobalPosition = new Vector3(r.RestorePosition.X, r.RestorePosition.Z, -r.RestorePosition.Y);
        FaceRotZ(yawDeg);
    }
}
