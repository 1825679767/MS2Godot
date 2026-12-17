using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// StateUseFurniture (state 0x29, stateusefurnituredata.cpp:130-395): sitting or lying on a placed housing furniture cube,
/// for the own and the remote PCs:
/// <list type="bullet">
/// <item>Enter (<c>vfunc_4 @0x141282ca0</c>, :167-204): the furniture cube (<c>m_spCube</c>) found by its key in
/// <see cref="FunctionCubes"/>; with it, its <c>firstEmotionID</c> (<c>m_strB8</c>), <c>firstAnimation</c>
/// (<c>m_strModel</c>) and kept <c>firstEffectStart</c> (<c>m_strC0</c>, <c>m_nEffect</c>); then the position is saved
/// (<see cref="SavedPosition"/>, <c>m_vPos</c>).</item>
/// <item>Frame (<c>vfunc_3 @0x141283340</c>, :207-284): with no cube nothing; with <c>firstUsePCMove</c> (<c>m_n90</c>)
/// the PC is placed on the cube entity's <c>firstPCBone</c> (<c>m_strStr98</c>), <see cref="ComputeBonePose"/>; a cube
/// without its scene root leaves to StateIdle (vfunc_59(1)), a root without the bone does nothing.</item>
/// <item>Input (<c>vfunc_8 @0x141283d80</c>, :287-315), own PC only, <see cref="CheckOwnInput"/>.</item>
/// <item>Exit (<c>vfunc_5 @0x141284050</c>, :318-358): the kept start effect stops, the cube's <c>firstEffectEnd</c>
/// (<c>m_strC8</c>) plays once; with the cube (found at the enter) the own PC sends FunctionCube mode 5 and any PC goes
/// back to <see cref="SavedPosition"/>; then the PC stands upright with its yaw (SetRotationAndTargetYaw((0, 0, z))).</item>
/// </list>
/// </summary>
public sealed class UseFurnitureState
{
    public const int StateId = 0x29;

    /// <summary>What <c>vfunc_8</c> does this frame (:295-314), in its order.</summary>
    public enum OwnInput
    {
        None,
        /// <summary>The up key pressed (0x30d41): MyPC::TryUseChairOrBed(1, 0), a ladder or rope.</summary>
        TakeUp,
        /// <summary>The down key pressed (0x30d42): MyPC::TryUseChairOrBed(2, 0), a ladder.</summary>
        TakeDown,
        /// <summary>On the ground (FUN_141671a30) with the jump key held (0x493e1): vfunc_59(6, 0, 0x25).</summary>
        Jump,
        /// <summary>A move direction (FUN_1416749c0): StateWalk (2).</summary>
        Move,
        /// <summary>The crawl key held (0x493e5): StateCrawl (3).</summary>
        Crawl,
        /// <summary>No key: the skill poll (vfunc_104), whose record casts from <see cref="SavedPosition"/>.</summary>
        CastPoll,
    }

    public readonly record struct EnterResult(
        bool Entered,
        bool HasCube,
        string CubeKey,
        string EmotionId,
        string Animation,
        string StartEffect);

    public readonly record struct ExitResult(
        bool WasActive,
        bool HadCube,
        string CubeKey,
        Vector3 RestorePosition,
        string EndEffect,
        int StopEffectHandle,
        bool SendEndPacket);

    /// <summary>The seated pose: the position and the full rotation (row-vector, MS2 axes: <c>kRot</c>) with its euler
    /// <c>kDir</c> in degrees (FUN_140a0b1f0, the inverse of EulerToMatrix), whose Z is the yaw.</summary>
    public readonly record struct BonePose(Vector3 Position, Matrix4x4 Rotation, Vector3 EulerDeg)
    {
        /// <summary>The position and the yaw (<c>kDir.z</c>).</summary>
        public void Deconstruct(out Vector3 position, out float yawDeg)
        {
            position = Position;
            yawDeg = EulerDeg.Z;
        }
    }

    /// <summary>The bone lookup of vfunc_3 (stateusefurnituredata.cpp:230-241): the cube entity's scene root
    /// (<c>NoNode</c> when missing), then its <c>firstPCBone</c> object (<c>NoBone</c> when missing).</summary>
    public enum BoneFind { NoNode, NoBone, Found }

    /// <summary>Finds <paramref name="bone"/> of the cube <paramref name="cubeKey"/>'s entity in the world (MS2 axes; the
    /// rotation row-vector, translation zero).</summary>
    public delegate BoneFind BoneLookup(string cubeKey, string bone, out Vector3 position, out Matrix4x4 rotation);

    /// <summary>The cube <paramref name="cubeKey"/>'s entity's active sequence time in seconds (vfunc_3, :216-222:
    /// <c>GetActorManager(m_spCube->GetEntityId())</c>, its current animation's active sequence and its offset); false for a
    /// cube with no actor or no sequence playing.</summary>
    public delegate bool SequenceTimeLookup(string cubeKey, out double seconds);

    /// <summary>
    /// The lookup of vfunc_3 (:230-241) on a cube drawn from its NIF at its rest pose: the scene root itself when its name
    /// is <paramref name="bone"/> (NiNode::GetObjectByName tests the node before its children, NiNode.cpp:732-750), else
    /// the first node with that name in the file, placed by <paramref name="placement"/> (the cube entity's transform).
    /// <c>NoNode</c> without a model. The rotation is row-vector (row i the image of axis i), translation zero.
    /// </summary>
    public static BoneFind FindModelBone(Ms2.Formats.Model.ModelData model, Ms2.Formats.Model.Xform placement, string bone,
                                         out Vector3 position, out Matrix4x4 rotation)
    {
        position = default;
        rotation = Matrix4x4.Identity;
        if (model == null) return BoneFind.NoNode;
        Ms2.Formats.Model.Xform local;
        if (bone == model.RootName) local = model.RootLocal;
        else
        {
            int i = model.Bones.FindIndex(b => (b.FileName ?? b.Name) == bone);
            if (i < 0) return BoneFind.NoBone;
            local = model.RootLocal.Compose(model.Bones[i].World);
        }
        var w = placement.Compose(local);
        position = new Vector3((float)w.T.X, (float)w.T.Y, (float)w.T.Z);
        var r = w.R;
        rotation = new Matrix4x4((float)r[0], (float)r[3], (float)r[6], 0,
                                 (float)r[1], (float)r[4], (float)r[7], 0,
                                 (float)r[2], (float)r[5], (float)r[8], 0,
                                 0, 0, 0, 1);
        return BoneFind.Found;
    }

    public bool Active { get; private set; }
    /// <summary>The cube was found at the enter (<c>m_spCube != 0</c>, :336).</summary>
    public bool HasCube { get; private set; }
    public string FurnitureKey { get; private set; } = "";
    public Vector3 SavedPosition { get; private set; }
    public string Animation { get; private set; } = "";
    public string EmotionId { get; private set; } = "";
    public string StartEffect { get; private set; } = "";
    public string EndEffect { get; private set; } = "";
    public bool UsePcMove { get; private set; }
    public string BoneName { get; private set; } = "";
    public Vector3 Translation { get; private set; }
    public Vector3 RotationDeg { get; private set; }
    public int ActiveEffectHandle { get; set; }
    /// <summary>The channel or field leave sent this state's mode 5 already (<see cref="BuildChannelLeavePacket"/>): the
    /// exit that follows sends none (the client's PC goes with the field, so no second release reaches the server).</summary>
    public bool Released { get; private set; }

    /// <summary>StateUseFurniture::vfunc_4 (@0x141282ca0, stateusefurnituredata.cpp:167-204). A PC already in the state
    /// stays as it is (CStateManager::ChangeState unforced, statemanager.cpp:297): no second entry, the first saved position
    /// and effect kept.</summary>
    public EnterResult Enter(string cubeKey, FunctionCubes cubes, Vector3 currentPos)
    {
        if (Active) return new EnterResult(false, HasCube, FurnitureKey, "", "", "");
        Active = true;
        PhaseSyncPending = false;   // m_n64 = 0 (:170)
        activationPending = false;
        FurnitureKey = cubeKey ?? "";
        SavedPosition = currentPos;
        ActiveEffectHandle = 0;
        Released = false;

        var cube = string.IsNullOrEmpty(FurnitureKey) ? null : cubes?.Find(FurnitureKey);
        var fa = cube?.Data?.FirstAnimation;
        HasCube = cube != null;
        Animation = fa?.Animation ?? "";
        EmotionId = fa?.EmotionId ?? "";
        StartEffect = fa?.EffectStart ?? "";
        EndEffect = fa?.EffectEnd ?? "";
        UsePcMove = fa != null && fa.UsePcMove != 0;
        BoneName = fa?.Bone ?? "";
        Translation = fa?.Translation is { Length: 3 } t ? new Vector3(t[0], t[1], t[2]) : Vector3.Zero;
        RotationDeg = fa?.Rotation is { Length: 3 } r ? new Vector3(r[0], r[1], r[2]) : Vector3.Zero;
        return new EnterResult(true, HasCube, FurnitureKey, EmotionId, Animation, StartEffect);
    }

    /// <summary>
    /// StateUseFurniture::vfunc_8 (@0x141283d80, stateusefurnituredata.cpp:287-315): the first of the up key, the down key,
    /// the jump on the ground, the move, the crawl key held (0x493e5, StateCrawl 3), else the skill poll.
    /// </summary>
    public OwnInput CheckOwnInput(bool upPressed, bool downPressed, bool onGround, bool jumpDown, bool moveInput, bool crawlDown)
    {
        if (!Active) return OwnInput.None;
        if (upPressed) return OwnInput.TakeUp;
        if (downPressed) return OwnInput.TakeDown;
        if (onGround && jumpDown) return OwnInput.Jump;
        if (moveInput) return OwnInput.Move;
        if (crawlDown) return OwnInput.Crawl;
        return OwnInput.CastPoll;
    }

    /// <summary>
    /// StateUseFurniture::vfunc_3 (@0x141283340, stateusefurnituredata.cpp:237-275), on the bone's world transform:
    /// <c>kRot = kXf.m_Rotate * EulerToMatrix(m_vAC)</c> (EulerToMatrix @0x140b86230, statecoupleemotion.cpp:1034-1042:
    /// MakeXRotation(-x) * MakeYRotation(-y) * MakeZRotation(-z), the counter-clockwise Rx * Ry * Rz), the axes its unit
    /// columns, <c>pos = bone + axisY * -t.y + axisX * t.x + axisZ * t.z</c>, and the facing <c>kDir</c> its euler
    /// (FUN_140a0b1f0, beameffect.cpp:223: ToEulerAnglesXYZ times -180/pi).
    /// <para>System.Numerics is row-vector (<c>v' = v * M</c>, CreateRotation*(a) the transpose of the column form), so the
    /// column product <c>B * Rx * Ry * Rz</c> is <c>Rz * Ry * Rx * B</c> here.</para>
    /// </summary>
    /// <param name="bonePos">The bone's world position (MS2 axes).</param>
    /// <param name="boneRot">The bone's world rotation, row-vector.</param>
    /// <param name="translation"><c>firstPCTranslation</c> (<c>m_vA0</c>).</param>
    /// <param name="rotationDeg"><c>firstPCRotation</c> (<c>m_vAC</c>), degrees.</param>
    public static BonePose ComputeBonePose(Vector3 bonePos, Matrix4x4 boneRot, Vector3 translation, Vector3 rotationDeg)
    {
        const float Rad = MathF.PI / 180f;
        var local = Matrix4x4.CreateRotationZ(rotationDeg.Z * Rad) * Matrix4x4.CreateRotationY(rotationDeg.Y * Rad)
                    * Matrix4x4.CreateRotationX(rotationDeg.X * Rad);
        var rot = local * boneRot;
        rot.Translation = Vector3.Zero;
        // the unit columns of the column form are the rows here (TransformNormal of the unit axes)
        var axisX = Vector3.Normalize(Row(rot, 0));
        var axisY = Vector3.Normalize(Row(rot, 1));
        var axisZ = Vector3.Normalize(Row(rot, 2));
        var pos = bonePos + axisY * (-translation.Y) + axisX * translation.X + axisZ * translation.Z;
        return new BonePose(pos, rot, EulerXyzDeg(rot));
    }

    /// <summary><see cref="ComputeBonePose(Vector3, Matrix4x4, Vector3, Vector3)"/> on a bone turned only about Z by
    /// <paramref name="boneYawDeg"/> (the cube's own placement, used while the cube has no drawn bone).</summary>
    public static BonePose ComputeBonePose(Vector3 bonePos, float boneYawDeg, Vector3 translation, Vector3 rotationDeg) =>
        ComputeBonePose(bonePos, Matrix4x4.CreateRotationZ(boneYawDeg * (MathF.PI / 180f)), translation, rotationDeg);

    /// <summary>Row <paramref name="i"/> (0-based) of a row-vector rotation: the image of unit axis i.</summary>
    public static Vector3 Row(in Matrix4x4 m, int i) => new(m[i, 0], m[i, 1], m[i, 2]);

    /// <summary>FUN_140a0b1f0 (beameffect.cpp:223): the euler (x, y, z) in degrees with
    /// <c>EulerToMatrix(e) = M</c>, i.e. the column form <c>Rx(x) * Ry(y) * Rz(z)</c> (counter-clockwise);
    /// <paramref name="rowRot"/> is that matrix's transpose. At the pole (|sin y| = 1) z is 0.</summary>
    public static Vector3 EulerXyzDeg(in Matrix4x4 rowRot)
    {
        const float Deg = 180f / MathF.PI;
        // column form m[i][j] = rowRot[j+1][i+1]
        float m02 = rowRot[2, 0], m01 = rowRot[1, 0], m00 = rowRot[0, 0], m12 = rowRot[2, 1], m22 = rowRot[2, 2];
        float sy = Math.Clamp(m02, -1f, 1f);
        float y = MathF.Asin(sy);
        float x, z;
        if (MathF.Abs(sy) < 0.99999f)
        {
            x = MathF.Atan2(-m12, m22);
            z = MathF.Atan2(-m01, m00);
        }
        else
        {
            float m21 = rowRot[1, 2], m11 = rowRot[1, 1];
            x = MathF.Atan2(m21, m11);
            z = 0f;
        }
        return new Vector3(x * Deg, y * Deg, z * Deg);
    }

    /// <summary>
    /// StateUseFurniture::vfunc_5 (@0x141284050, stateusefurnituredata.cpp:318-358) on every exit path: the start effect
    /// to stop, the end effect to play once, and, with the cube found at the enter (<c>m_spCube</c>, :336), the restore
    /// position and the own PC's mode 5.
    /// </summary>
    public ExitResult Exit(bool isOwnPc)
    {
        if (!Active)
            return new ExitResult(false, false, "", Vector3.Zero, "", 0, false);

        bool hadCube = HasCube;
        string key = FurnitureKey;
        var restore = SavedPosition;
        string endFx = hadCube ? EndEffect : "";
        int stopFx = ActiveEffectHandle;
        bool sendEnd = isOwnPc && hadCube && !Released;

        Active = false;
        Released = false;
        PhaseSyncPending = false;
        activationPending = false;
        HasCube = false;
        FurnitureKey = "";
        Animation = "";
        EmotionId = "";
        StartEffect = "";
        EndEffect = "";
        UsePcMove = false;
        BoneName = "";
        Translation = Vector3.Zero;
        RotationDeg = Vector3.Zero;
        ActiveEffectHandle = 0;

        return new ExitResult(true, hadCube, key, restore, endFx, stopFx, sendEnd);
    }

    /// <summary>The PC's furniture sequence started and its time is not yet the cube's (<c>m_n64</c>).</summary>
    public bool PhaseSyncPending { get; private set; }

    /// <summary>A started sequence waits for its transition's end to activate (<see cref="AnimationStarted"/>).</summary>
    public bool ActivationPending => activationPending;

    string startedSequence;
    double activateAt;
    bool activationPending;

    /// <summary>
    /// The PC's sequence <paramref name="sequenceName"/> (its kf's own name) was played by this state at
    /// <paramref name="now"/> with a transition of <paramref name="transitionSeconds"/> from the sequence before:
    /// NiActorManager raises AnimActivated when the transition ends (<c>m_fTime &gt;= m_fTransEndTime</c>,
    /// NiActorManager.cpp:498-507), at once for the first sequence (:592-606), so the activation waits that long
    /// (<see cref="TickActivation"/>). A play that changed nothing (the sequence already the target,
    /// animationmanager.cpp:274-275) is not a start.
    /// </summary>
    public void AnimationStarted(string sequenceName, double now, double transitionSeconds)
    {
        if (!Active || string.IsNullOrEmpty(sequenceName)) return;
        startedSequence = sequenceName;
        activateAt = now + Math.Max(0, transitionSeconds);
        activationPending = true;
    }

    /// <summary>
    /// The PC's frame: the started sequence activates (<see cref="AnimationActivated"/>) once its transition's time is over
    /// and no held BLEND destination remains (<paramref name="transitionRuns"/>); a sequence other than the started one
    /// playing by then (<paramref name="currentSequence"/>) cancels it, as the started one never activated.
    /// </summary>
    public void TickActivation(double now, string currentSequence, bool transitionRuns)
    {
        if (!activationPending) return;
        if (!string.Equals(currentSequence, startedSequence, StringComparison.Ordinal)) { activationPending = false; return; }
        if (transitionRuns || now < activateAt) return;
        activationPending = false;
        AnimationActivated(startedSequence);
    }

    /// <summary>
    /// StateUseFurniture::AnimActivated (@0x141284470, stateusefurnituredata.cpp:361-375): the PC's sequence named
    /// <paramref name="sequenceName"/> (the actor's name of the sequence id, the kf's own name) activated; when it equals the
    /// cube's <c>firstAnimation</c> (UfEqual, :121-124: efd::utf8string::compare, case kept, triggeractioncli.cpp:1381-1386)
    /// the next frame takes the cube's time. Nothing outside the state, without the cube or with a sync already pending.
    /// </summary>
    public void AnimationActivated(string sequenceName)
    {
        if (!Active || !HasCube || PhaseSyncPending || string.IsNullOrEmpty(Animation)) return;
        if (string.Equals(Animation, sequenceName, StringComparison.Ordinal)) PhaseSyncPending = true;
    }

    /// <summary>
    /// StateUseFurniture::vfunc_3's head (@0x141283340, stateusefurnituredata.cpp:212-229): with a sync pending and the cube's
    /// entity playing a sequence, its time for the PC's sequence (PCBase::FUN_14166de50 ->
    /// CAnimationManager::SetAnimationOffset, animationmanager.cpp:310-319) and the sync done; else false and the sync stays
    /// pending (a cube with no actor keeps it to the exit). Allocates nothing.
    /// </summary>
    public bool TakePhaseSync(SequenceTimeLookup cubeTime, out double seconds)
    {
        seconds = 0;
        if (!PhaseSyncPending || !HasCube || cubeTime == null || string.IsNullOrEmpty(Animation)) return false;
        if (!cubeTime(FurnitureKey, out seconds)) return false;
        PhaseSyncPending = false;
        return true;
    }

    /// <summary>The PC sequence's time for a sequence offset <paramref name="seconds"/> into it: NiControllerSequence's
    /// scaled time (ComputeScaledTime) wraps a LOOP cycle by its length and clamps a CLAMP one to its end.</summary>
    public static double SequenceTimeAt(double seconds, double length, bool loop)
    {
        if (length <= 0 || seconds <= 0) return 0;
        if (!loop) return Math.Min(seconds, length);
        double t = seconds % length;
        return t < 0 ? t + length : t;
    }

    /// <summary>
    /// MyPC::SendFunctionCube (@0x1415293b0, mypc.cpp:2839-2856): the own PC leaving the channel or field while in
    /// StateUseFurniture (0x29) sends FunctionCube mode 5 with the cube key; null otherwise.
    /// </summary>
    /// <remarks>The packet marks the state <see cref="Released"/>: the exit that follows the leave sends no second mode 5.</remarks>
    public FunctionCubeUseRequest BuildChannelLeavePacket()
    {
        if (!Active || string.IsNullOrEmpty(FurnitureKey)) return null;
        Released = true;
        return new FunctionCubeUseRequest(FurnitureKey);
    }
}
