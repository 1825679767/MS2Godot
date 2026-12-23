using Godot;

namespace Ms2Godot.World;

/// <summary>
/// A camera mode's setting (Unk_CameraSetting, cameramode.h:50): field of view, the depth of field's near and far
/// distances, position and rotation in MS2 axes (z up; the rotation in degrees, <see cref="Ms2.Net.CameraMath.FromEuler"/>),
/// and whether the projection is orthographic.
/// </summary>
public struct CameraSetting
{
    public float Fov, DofNear, DofFar;
    public Vector3 Position, Rotation;
    public bool Ortho;

    /// <summary>
    /// from.Scaled(1 - t).Added(to.Scaled(t)) (camera.cpp:357-413): every number moves linearly; Scaled and Added keep
    /// the left side's ortho flag, so the result has from's.
    /// </summary>
    public static CameraSetting Lerp(in CameraSetting from, in CameraSetting to, float t) => new()
    {
        Fov = from.Fov * (1f - t) + to.Fov * t,
        DofNear = from.DofNear * (1f - t) + to.DofNear * t,
        DofFar = from.DofFar * (1f - t) + to.DofFar * t,
        Position = from.Position * (1f - t) + to.Position * t,
        Rotation = from.Rotation * (1f - t) + to.Rotation * t,
        Ortho = from.Ortho,
    };

    /// <summary>The Godot camera transform of the setting: the rotation's view direction, up and right vectors
    /// (<see cref="Ms2.Net.CameraMath.FromEuler"/>) and the position, each taken from MS2 axes (x, y, z) to (x, z, -y).</summary>
    public readonly Transform3D Transform()
    {
        // the 3x3 on the stack: a shown camera is placed every frame
        System.Span<double> m = stackalloc double[9];
        Ms2.Net.CameraMath.FromEuler(Rotation.X, Rotation.Y, Rotation.Z, m);
        Vector3 Col(System.Span<double> k, int c) => new((float)k[c], (float)k[6 + c], (float)-k[3 + c]);
        var dir = Col(m, 0);
        // Godot's camera looks along -z with +y up and +x right
        return new Transform3D(new Basis(Col(m, 2), Col(m, 1), -dir), new Vector3(Position.X, Position.Z, -Position.Y));
    }
}

/// <summary>A camera move between two settings (Unk_CameraFlyBy): its interpolator kind, duration in seconds, from and to.</summary>
public struct CameraFlyBy
{
    public int Kind;
    public float Duration;
    public CameraSetting From, To;
}

/// <summary>The field's follow camera (CTargetCameraMode) as the camera manager reads it.</summary>
public interface ITargetCamera
{
    /// <summary>The mode's setting (its fov, near, far, rotation, position and ortho getters).</summary>
    CameraSetting Setting { get; }
    /// <summary>CameraMgr::SetMode (camera.cpp:2076-2081): when starting a fly-by from Target (mode 2) to Target, the
    /// camera target's current position raised by vfunc_27 plus the follow eye offset (FUN_14183c370), in MS2 axes.</summary>
    Vector3? FollowEyeAtTarget() => null;
}

/// <summary>The follow camera's side of the local camera mode (0x10, <see cref="Ms2.Ui.LocalTargetCamera"/>), in MS2 axes.</summary>
public interface ILocalCameraFollow
{
    /// <summary>What the local mode's constructor reads of the follow mode (localtargetcameramode.cpp:80-131).</summary>
    Ms2.Ui.LocalCameraPrev LocalPrev { get; }
    /// <summary>m_50: the follow mode's distance (its vfunc_7 keeps it in g_143aef240 when m_bc is set).</summary>
    float FollowDistance { get; }
    /// <summary>The local mode's vfunc_7 (FUN_14183dfe0: m_c0 = shown, m_f8 = 1) and the follow mode's vfunc_6(1) after it
    /// (targetcameramode.cpp:137-160: m_f0 = 1): the follow camera eases on from the local mode's shown camera, its own
    /// distance and turn as they were.</summary>
    void TakeShown(Ms2.Ui.CameraPose shown);
    /// <summary>CameraMgr::SetTarget(player, 1) (camera.cpp:882-899) into the follow mode's vfunc_24 (targetcameramode.cpp:
    /// 364-397): m_f0 = 0, so the follow camera is placed at once, at <paramref name="distance"/> (null: the farthest, m_54)
    /// and the field's turn (m_68 = m_48).</summary>
    void Retarget(float? distance);
    /// <summary>m_48 in radians and WorldService::GetPlayerHeight as they are now: the field's camera yaw and the height a mode of its own
    /// takes on a new target (targetlookcentercameramode.cpp:226-227).</summary>
    (float Yaw, float PlayerHeight) FieldView { get; }
    /// <summary>The follow mode's vfunc_6(1), which CameraMgr::SetMode runs on each entry into it (camera.cpp:2186,
    /// targetcameramode.cpp:136-171): unless the local mode handed it over (<see cref="TakeShown"/>), the target
    /// height goes to the farthest zoom's (the shown zoom stays) and the follow camera is placed at once, see
    /// <see cref="Ms2.Formats.World.TargetCameraZoom.Enter"/>.</summary>
    void EnterFollow();
    /// <summary>A trigger, local or reset camera just ended into the follow camera with <see cref="EnterFollow"/> or
    /// <see cref="Retarget"/>: under the [camera] smooth_camera_cuts option (not in the original) the shown camera moves
    /// from where it was to the placed follow camera over <see cref="Ms2.Ui.CameraSwitchBlend.CutSeconds"/> instead of at
    /// once. Nothing when the option is off or the follow camera eases there itself.</summary>
    void SoftenCut() { }
}

/// <summary>
/// The part of CameraMgr (camera.cpp) the camera trigger objects drive: the follow mode (2, <see cref="ITargetCamera"/>),
/// the lock mode (4, CLockCameraMode, which does nothing per frame, lockcameramode.cpp:27) and the fly-by mode (3,
/// CFlyByCameraMode, flybycameramode.cpp) between them. A mode keeps the setting it last applied, and a new one starts
/// from the previous one's (CCameraMode::FUN_140afdaa0, cameramode.cpp:277-292).
/// <see cref="Shown"/> is what the camera shows while the mode is not the follow one.
/// The action camera (mode 5, CActionCameraMode) runs an <see cref="Ms2.Formats.World.ActionCameraPath"/> when a camera
/// NIF exists (<see cref="ActionFrame"/>); the effect state is <see cref="Effects"/> (depth of field near/far is read by
/// <see cref="Ms2Bloom.DofRange"/> when the graphic option advancedEffect is on).
/// STILL-OPEN: the orthographic projection; what reads the effects flag (m_244, FUN_140aed0f0: the camera effects of a scene);
/// the PC's FUN_1416781a0 on a mode change; the fly-by's mid-point helper FUN_14121f910.
/// The local camera mode (0x10, CLocalTargetCameraMode) runs over the field's local camera setups (<see cref="Setups"/>):
/// the trigger's LocalCamera packet enters and leaves an Operate 2 setup (<see cref="EnterLocal"/>), from any mode (including
/// Lock or FlyBy via <see cref="Ms2.Ui.LocalCameraModes.FromNonTarget"/>) and with an optional NPC target (<c>objectId != 0</c>,
/// camera.cpp:1166-1190), and each frame the auto check enters an Operate 1 or 3 setup the player stands in (<see cref="AutoCheck"/>).
/// The packet's enter also runs from a local mode (the new one is built over it, <see cref="Ms2.Ui.LocalTargetCamera.AsPrev"/>).
/// STILL-OPEN (local mode): leaving a local mode that was entered from another local mode (its m_1ec is 0x10, so FUN_140aed260
/// and the move back's SetPendingMode set the local mode again with no setup started, the default Unk_CameraSetup of camera.cpp:529),
/// where the mode stays; a fly-by toward or from the local mode; the order of the auto check (WorldService's update,
/// worldservice_1.cpp:9778) against CameraMgr::Update, taken as before it.
/// </summary>
public sealed class TriggerCamera
{
    public const int Target = 2, FlyBy = 3, Lock = 4, Action = 5, LocalTarget = 0x10, BossTarget = Ms2.Ui.BossTargetCamera.ModeId,
        LookCenter = Ms2.Ui.TargetLookCenterCamera.ModeId;

    readonly ITargetCamera target;
    int mode = Target;          // the current mode's type (GetModeType, camera.h:248)
    int flyToMode;              // CFlyByCameraMode::m_nMode
    bool flyOntoFollow;         // not in the original: the fly-by kept onto the follow camera's setting (smooth_camera_cuts)
    CameraSetting modeSetting;  // the current lock / fly-by mode's m_setting
    CameraSetting setting;      // m_setting
    bool flyBy;                 // m_bFlyBy
    CameraFlyBy fly;            // m_flyBy
    int pendingMode;            // m_nPendingMode
    float interpElapsed, elapsed, duration;
    ILocalCameraFollow follow;
    Ms2.Ui.ILocalCameraTarget localTarget;
    System.Func<int, System.Numerics.Vector3, bool> localBoxContains;   // localTarget.BoxContains, made once in Bind: AutoCheck runs per frame
    Ms2.Ui.LocalTargetCamera local;
    Ms2.Ui.BossTargetCamera boss;
    /// <summary>The [camera] smooth_camera_switch option (not in the original), read each frame: an auto local camera is left
    /// <see cref="Ms2.Ui.CameraSwitchBlend.LocalExitMargin"/> past its edge, and the boss camera blends across its
    /// detachDistance. Null (tests, no field): the original.</summary>
    public System.Func<bool> SoftSwitches;
    Ms2.Ui.TargetLookCenterCamera lookCenter;
    System.Numerics.Vector3 move;   // m_138, the frame's camera move input (FUN_140a38d00)
    bool keepDistance;          // the follow mode's m_bc (FUN_14183cc80)
    float keptDistance;         // g_143aef240
    Ms2.Formats.World.ActionCameraPath actionPath;   // m_effect camera path scene (FUN_140aefb20)
    float actionTime;           // CActionCameraMode::m_fTime
    float actionSavedFov;       // m_effect.m_fFOV restored at the path's end (actioncameramode.cpp:84)
    NpcLocalTarget npcTarget;   // reused ILocalCameraTarget adapter for objectId != 0 (no per-frame alloc)
    Ms2.Formats.World.ActionCameraPath movePath;   // a cameraMove part's camera nif (m_effect.m_spScene, FUN_140af0e40)
    Node3D moveParent;          // the camera target's model root the "Camera Effect Root" hangs under
    Transform3D moveRoot;       // the root's transform on it, ending in the Godot axes of the path's setting
    float moveStart, moveTime;  // m_fStart as the start delay, and the time since the part started
    bool moveAllowed = true;    // m_108 (1 at construction, camera.cpp:753): CameraMgr::Update runs the path's frame only with it (:838-839)

    sealed class NpcLocalTarget : Ms2.Ui.ILocalCameraTarget
    {
        readonly TriggerCamera owner;
        public NpcLocalTarget(TriggerCamera owner) => this.owner = owner;
        public System.Numerics.Vector3? Position => owner.NpcTargetPosition();
        public bool IsPc => false;
        public System.Numerics.Vector3 Rotation
        {
            get => owner.ObjectPose?.Invoke(owner.NpcTargetId) is { } p ? new System.Numerics.Vector3(0, 0, p.RotZ) : default;
            set { }
        }
        public bool LocalCamerasOn => owner.LocalCamerasOn;
        public bool BoxContains(int boxId, System.Numerics.Vector3 p) => owner.localTarget?.BoxContains(boxId, p) ?? false;
        public bool BoxContains(int boxId, System.Numerics.Vector3 p, float margin) => owner.localTarget?.BoxContains(boxId, p, margin) ?? false;
    }

    System.Numerics.Vector3? NpcTargetPosition() =>
        NpcTargetId == 0 ? null : ObjectPose?.Invoke(NpcTargetId)?.Position ?? ObjectPosition?.Invoke(NpcTargetId);

    Ms2.Ui.ILocalCameraTarget ActiveLocalTarget => NpcTargetId != 0 ? (npcTarget ??= new NpcLocalTarget(this)) : localTarget;

    /// <summary>CameraMgr::m_27c: true while LocalCamera is targeting an NPC (objectId != 0, camera.cpp:1175).</summary>
    public bool HasNpcTarget { get; private set; }
    /// <summary>The NPC object id targeted by the active LocalCamera packet (0 when targeting the local player).</summary>
    public int NpcTargetId { get; private set; }
    int npcFadeSkipId;
    /// <summary>The pose (MS2 position and facing Z rotation in degrees) of a field object by id (WorldService::FUN_141bd1200).</summary>
    public System.Func<int, (System.Numerics.Vector3 Position, float RotZ)?> ObjectPose;
    /// <summary>WorldService::FUN_141bdb5a0(1/0): sets m_ae0 while LocalCamera targets an NPC.</summary>
    public System.Action<bool> SetCameraOffOwnPlayer;
    /// <summary>WorldService::FUN_141bd9e60 (enter, fade duration, skipId) / FUN_141bda050 (leave, 1.0f, skipId).</summary>
    public System.Action<bool, float, int> FadeOthers;

    /// <summary>Clears any active LocalCamera NPC target state and restores faded actors (camera.cpp:1179-1187).</summary>
    public void ClearNpcTarget()
    {
        if (!HasNpcTarget && NpcTargetId == 0 && npcFadeSkipId == 0) return;
        int prevSkip = npcFadeSkipId != 0 ? npcFadeSkipId : NpcTargetId;
        HasNpcTarget = false;
        NpcTargetId = 0;
        npcFadeSkipId = 0;
        SetCameraOffOwnPlayer?.Invoke(false);
        FadeOthers?.Invoke(false, 1f, prevSkip);
    }

    /// <summary>m_entitySetups: the field's local camera setups (WorldService::FUN_141bbd640 at the field load).</summary>
    public readonly List<Ms2.Ui.LocalCameraSetup> Setups = new();
    /// <summary>m_setups and m_290: the field's local camera variants from its camera file (Field load) and the shown one.</summary>
    public readonly Ms2.Ui.LocalCameraCycle Cycle = new();
    /// <summary>The running local mode while the mode is <see cref="LocalTarget"/>.</summary>
    public Ms2.Ui.LocalTargetCamera Local => mode == LocalTarget ? local : null;
    /// <summary>CameraMgr::FUN_140aed3e0 (camera.cpp:1369-1374): the current mode's vfunc_34, which only the local mode
    /// overrides (<see cref="Ms2.Ui.LocalTargetCamera.AllowsMove"/>); every other mode lets the own pc move (cameramode.h:173).</summary>
    public bool AllowsMove => Local?.AllowsMove ?? true;
    /// <summary>The running boss target mode while the mode is <see cref="BossTarget"/>.</summary>
    public Ms2.Ui.BossTargetCamera Boss => mode == BossTarget ? boss : null;
    /// <summary>The running look-center target mode while the mode is <see cref="LookCenter"/> (0x13).</summary>
    public Ms2.Ui.TargetLookCenterCamera LookCenterMode => mode == LookCenter ? lookCenter : null;
    /// <summary>The place of a field object by its object id (FindObjectById, then its entity's position), in MS2 axes;
    /// null when there is none. The boss target mode reads its boss through it.</summary>
    public System.Func<int, System.Numerics.Vector3?> ObjectPosition;
    /// <summary>The client constants CameraFinalLoose, CameraCurrentLoose and CameraUpdateLoose (m_1a80, m_1ad8, m_1b30),
    /// unscaled: the boss target mode's start reads them (bosstargetcamera.cpp:167-169).</summary>
    public (float Final, float Now, float Update) LooseConstants;

    /// <summary>The effect state the camera trigger objects drive: the depth of field request, the effects flag, the
    /// remembered setting's flag and the end interpolation (<see cref="Ms2.Ui.CameraEffectState"/>).</summary>
    public readonly Ms2.Ui.CameraEffectState Effects = new();
    /// <summary>The camera manager's shake queue and effects flag (m_244), the game's one by default.</summary>
    public Ms2.Formats.World.CameraEffects Shakes = Ms2Godot.Net.CameraShakes.Effects;
    CameraSetting saved;        // m_savedSetting (RememberSetting)

    /// <summary>The trigger service's FUN_1418631a0 (RunNextCameraStep), which Update calls after a pending mode.</summary>
    public System.Action RunNextCameraStep;

    public TriggerCamera(ITargetCamera target) { this.target = target; }

    /// <summary>Binds the follow camera's local-mode side and the camera target (the own player).</summary>
    public void Bind(ILocalCameraFollow f, Ms2.Ui.ILocalCameraTarget t) { follow = f; localTarget = t; localBoxContains = t != null ? t.BoxContains : null; }

    /// <summary>GetModeType: 2 follow, 3 fly-by, 4 lock, 5 action, 0x10 local, 0x12 boss target.</summary>
    public int ModeType => mode;
    /// <summary>The mode a running fly-by ends in.</summary>
    public int FlyByMode => flyToMode;
    /// <summary>The mode set after the current fly-by, applied on the next <see cref="Update"/> (0: none).</summary>
    public int PendingMode => pendingMode;
    /// <summary>The current mode's setting (the follow mode's own while it is current).</summary>
    public CameraSetting Current => mode == Target ? target.Setting : mode == LocalTarget ? LocalSetting() : mode == BossTarget ? BossSetting() : mode == LookCenter ? LookCenterSetting() : modeSetting;
    /// <summary>The current mode's setting while it is not the follow mode.</summary>
    public CameraSetting? Shown => mode == Target ? null : mode == LocalTarget ? LocalSetting() : mode == BossTarget ? BossSetting() : mode == LookCenter ? LookCenterSetting() : modeSetting;

    // the local mode's m_setting: its fov and the shown camera (vfunc_39 puts it there)
    CameraSetting LocalSetting() => new()
    {
        Fov = local.Fov, DofNear = local.PreviousSetting.DofNear, DofFar = local.PreviousSetting.DofFar,
        Position = V(local.Shown.Position), Rotation = V(local.Shown.Rotation),
    };

    // the boss mode's m_setting: the fov and depth of field it was handed, the shown camera (vfunc_39 puts it there)
    CameraSetting BossSetting() => ToSetting(boss.Setting);
    CameraSetting LookCenterSetting() => ToSetting(lookCenter.Setting);

    static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    static System.Numerics.Vector3 N(Vector3 v) => new(v.X, v.Y, v.Z);
    /// <summary>The follow mode's setting (GetTargetMode's getters).</summary>
    public CameraSetting TargetSetting => target.Setting;
    /// <summary>m_setting, the setting the next mode applies.</summary>
    public CameraSetting Setting => setting;
    public CameraFlyBy FlyByData => fly;

    /// <summary>SetPendingMode (camera.h:280): m_nPendingMode = <paramref name="n"/>; the next <see cref="Update"/> sets it.</summary>
    public void SetPendingMode(int n) => pendingMode = n;

    /// <summary>RememberSetting (@0x140aed180, camera.cpp:1304-1308): m_248 = 1 and m_savedSetting = the setting.</summary>
    public void RememberSetting(in CameraSetting s)
    {
        Effects.Remember();
        saved = s;
    }

    /// <summary>FUN_140aed1c0 (@0x140aed1c0, camera.cpp:1312-1315): m_248 = 0, forgets the remembered camera setting.</summary>
    public void ForgetSetting() => Effects.Forget();

    /// <summary>
    /// CameraMgr::FUN_140af1a90 (@0x140af1a90, camera.cpp:1658-1684), stopping the camera effects: a cameraMove part's camera
    /// node is detached and its path dropped (m_pCamera, m_spCameraNode, m_spScene, m_fMaxTime, :1660-1669), the effect
    /// state is reset (the end interpolation back to 0), the shake queue is emptied and, with a remembered setting, the
    /// current mode takes it (fov, near, far, rotation, position, ortho). Every stop goes through here: a trigger camera's
    /// start (triggeractioncli.cpp:882), the action path's end (actioncameramode.cpp:95), a new camera move (:2216-2220),
    /// the move's end or lost root (:2325, :2373), leaving the field (FUN_140aead90, :866) and the shake list running empty
    /// (FUN_140af1de0, :1700-1702: <see cref="Ms2.Formats.World.CameraEffects.Emptied"/>, which the field points here).
    /// STILL-OPEN: the follow mode taking the remembered setting (only the lock and action modes, which keep their own
    /// setting here, do).
    /// </summary>
    public void StopEffects()
    {
        movePath = null;
        moveParent = null;
        Effects.StopEffects();
        Shakes.Clear();
        actionPath = null;
        actionTime = 0f;
        if (Effects.Remembered && mode is Lock or Action) modeSetting = saved;
    }

    /// <summary>The current mode's vfunc_7 on m_108: the fly-by mode leaves it 1 unless it flew to the action mode
    /// (CFlyByCameraMode::vfunc_7, flybycameramode.cpp:149), the action mode 1 (CActionCameraMode::vfunc_7, actioncameramode.cpp:44).</summary>
    void LeaveMode()
    {
        if (mode == FlyBy) moveAllowed = flyToMode != Action;
        else if (mode == Action) moveAllowed = true;
    }

    /// <summary>
    /// CameraMgr::FUN_140aefb20 (@0x140aefb20, camera.cpp:2384-2440): binds a loaded <see cref="Ms2.Formats.World.ActionCameraPath"/>
    /// to the active camera effect state, saving the current FOV so <see cref="ActionFrame"/> restores it on completion.
    /// </summary>
    public void SetActionPath(Ms2.Formats.World.ActionCameraPath path)
    {
        actionPath = path;
        actionTime = 0f;
        actionSavedFov = Current.Fov;
        if (path != null && path.EndInterpolation >= 0f) Effects.EndInterpolation = path.EndInterpolation;
    }

    /// <summary>
    /// CameraMgr::FUN_140af0e40 (@0x140af0e40, camera.cpp:2199-2313), a cameraMove part's start with attachToNode: drops a
    /// camera effect node already there (FUN_140af1a90, <see cref="StopEffects"/>), then hangs a "Camera Effect Root" with the
    /// part's translate and rotation (FromEulerAnglesXYZ of degrees, scale 1) under the camera target's model root, the
    /// path's "Camera01" under it. Without applyNodeTransform the root's local takes the inverse of the parent's world at the
    /// start first (:2243-2249), so it stays where the part puts it in the world while the parent stands still. The start is
    /// now + startDelay (:2294). <paramref name="targetModel"/> is the model root in the nif's frame (Z-up, the frame
    /// EffectNif.ZUp turns). False (nothing starts) for a part without attachToNode (:2251-2262, the effect root with the
    /// camera axes swapped in FUN_140af1f70, :2340-2360), which no data has.
    /// STILL-OPEN: the parentNode lookup (GetObjectByName on the target's root, :2233-2235; the one data part names
    /// "Scene Root", the model root itself) and the SeparateNode the root gets when the part's update bits are not both
    /// set (:2236-2241; the data part's attachToNode="true" sets both).
    /// </summary>
    public bool StartMove(Ms2.Formats.World.EffectCameraMoveParam p, float startDelay, Ms2.Formats.World.ActionCameraPath path, Node3D targetModel)
    {
        if (p == null || path == null || !path.HasCamera || !p.AttachToNode || targetModel == null || !targetModel.IsInsideTree()) return false;
        if (movePath != null) StopEffects();
        var local = ModelBuilder.ToGodot(new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(p.Translate[0], p.Translate[1], p.Translate[2]),
            Ms2.Formats.Model.DummyWorld.EulerXyz(p.Rotation[0], p.Rotation[1], p.Rotation[2]), 1));
        moveRoot = p.ApplyNodeTransform ? local : targetModel.GlobalTransform.AffineInverse() * Ui.EffectNif.ZUp * local;
        moveRoot *= Ui.EffectNif.ZUp.AffineInverse();   // the path's setting (CameraSetting.Transform) is in Godot axes
        movePath = path;
        moveParent = targetModel;
        moveStart = startDelay;
        moveTime = 0f;
        return true;
    }

    /// <summary>A cameraMove part's camera path is running (m_effect.m_spCameraNode with its m_pCamera).</summary>
    public bool MoveOn => movePath != null;

    /// <summary>m_108: the path's frame runs (CameraMgr::Update, camera.cpp:838-839). The fly-by and action modes turn it
    /// off while they run (CFlyByCameraMode::vfunc_6, flybycameramode.cpp:112; CActionCameraMode::vfunc_6,
    /// actioncameramode.cpp:35), so a trigger camera's flight or path is not overwritten. <see cref="MoveFrame"/> then only
    /// adds up the time (the client's path time is the game clock's, :2330).</summary>
    public bool MoveAllowed => moveAllowed;

    /// <summary>What <see cref="MoveFrame"/> did: placed the camera, ended, and whether the root was detached (camera.cpp:2322-2327).</summary>
    [System.Flags] public enum MoveStep { None = 0, Placed = 1, Ended = 2, Detached = 4 }

    /// <summary>
    /// CameraMgr::FUN_140af1f70 (@0x140af1f70, camera.cpp:2318-2379), after the mode's frame (CameraMgr::Update, :838-839):
    /// with the root detached (its model left the field) the move ends at once with <see cref="MoveStep.Detached"/> so the
    /// caller runs SetTarget(local player, 1) (:2326). Before the start nothing is placed; then the
    /// path runs at min(now - start, m_fMaxTime) and the shown camera takes the "Camera01" camera's world transform
    /// (m_28, :2333-2337), the fov the path's fov controller when it has one. At m_fMaxTime the move ends (:2370-2374).
    /// An end gives back the fov (vfunc_11 of m_fFOV, the caller's) and clears the camera effects (FUN_140af1a90,
    /// <see cref="StopEffects"/>). The time is this frame's <paramref name="dt"/> added up (GetGameTime).
    /// </summary>
    public MoveStep MoveFrame(float dt, out Transform3D shown, out float? fov)
    {
        shown = default;
        fov = null;
        if (movePath == null) return MoveStep.None;
        if (!moveAllowed)
        {
            moveTime += dt;
            return MoveStep.None;
        }
        if (!GodotObject.IsInstanceValid(moveParent) || !moveParent.IsInsideTree())
        {
            StopEffects();
            return MoveStep.Ended | MoveStep.Detached;
        }
        moveTime += dt;
        if (moveTime < moveStart) return MoveStep.None;
        float t = MathF.Min(moveTime - moveStart, movePath.MaxTime);
        var (pos, rot, f) = movePath.Sample(t);
        var at = new CameraSetting { Position = new Vector3(pos.X, pos.Y, pos.Z), Rotation = new Vector3(rot.X, rot.Y, rot.Z) };
        shown = moveParent.GlobalTransform * moveRoot * at.Transform();
        fov = f;
        if (t < movePath.MaxTime) return MoveStep.Placed;
        StopEffects();
        return MoveStep.Placed | MoveStep.Ended;
    }

    /// <summary>FUN_140aed720 (camera.h:264): m_setting = setting.</summary>
    public void SetSetting(in CameraSetting s) => setting = s;

    /// <summary>The current mode is a lock, fly-by or action mode: its fov is its own m_setting.m_0 (<see cref="Current"/>),
    /// set through <see cref="SetActiveFov"/>.</summary>
    public bool RunsModeSetting => mode is Lock or FlyBy or Action;

    /// <summary>FUN_140ad4ff0 (@0x140ad4ff0, unit_140ad1860_mousecontroller.cpp:1104-1112) on an active lock, fly-by or action
    /// mode (the beauty shop's CameraEdit close, the mouse-mode fov). None of them overrides CCameraMode::vfunc_11
    /// (cameramode.cpp:157-164): m_setting.m_0 takes the fov and the camera shows it. The fly-by's next frame takes its
    /// interpolated fov again (CFlyByCameraMode::vfunc_8, flybycameramode.cpp:88); here the fly-by also ends on it, and the
    /// action path's end gives back its saved fov (actioncameramode.cpp:84).</summary>
    public void SetActiveFov(float fov)
    {
        if (mode is Lock or Action) { modeSetting.Fov = fov; if (mode == Lock) setting.Fov = fov; }
        else if (mode == FlyBy) { modeSetting.Fov = fov; fly.To.Fov = fov; }
    }

    /// <summary>MakeFlyBy (@0x140aeb1a0, camera.cpp:1252-1270): kind 1, the duration, from the current mode's setting to <paramref name="to"/>.</summary>
    public CameraFlyBy MakeFlyBy(float dur, in CameraSetting to) => new() { Kind = 1, Duration = dur, From = Current, To = to };

    /// <summary>SetFlyBy (@0x140aed580, camera.cpp:1018-1036): the next SetMode flies when the kind is not 0. Without a
    /// fly-by given, from is the current mode's setting.</summary>
    public void SetFlyBy(in CameraFlyBy? fb, int kind, float dur)
    {
        flyBy = kind != 0;
        if (fb is { } f) fly = f;
        else { fly.Kind = kind; fly.Duration = dur; fly.From = Current; }
    }

    /// <summary>
    /// SetMode (camera.cpp:1997-2185) for modes 2, 4, 5, 0x10 and 0x12 (3 and the others are ignored). With a fly-by set, a fly-by
    /// toward the mode starts from the current setting (m_setting takes it); with <paramref name="keep"/> its end takes
    /// the mode's fov, near, far, ortho and position, but not its rotation. The position is the mode's stored one
    /// (camera.cpp:2068): the follow mode's raised target plus eye offset (:2076-2083) is taken only when the current mode
    /// is already the follow mode, and this is called from the lock mode (GetModeType, camera.h:248, gives 4); the
    /// recomputed eye of :2086 is taken only without a camera target, which a field always has (its player). Without one the mode starts at once: the follow mode with its own setting (m_setting takes it), the
    /// lock mode with m_setting.
    /// </summary>
    public void SetMode(int nMode, bool keep)
    {
        if (nMode is not (Target or Lock or Action or LocalTarget or BossTarget or LookCenter)) return;
        pendingMode = 0;
        LeaveMode();
        // the old mode's vfunc_7 (localtargetcameramode.cpp:147-155): a local mode started from the follow one hands it its
        // shown and placed cameras, also when the next mode is another local mode
        if (mode == LocalTarget && local.PreviousType == Target) follow?.TakeShown(local.Shown);
        if (mode == LocalTarget && nMode != LocalTarget) ClearNpcTarget();
        if (flyBy)
        {
            setting = Current;
            if (keep)
            {
                // spNext: the follow mode, or a new lock mode, which starts from the current mode's setting.
                // CameraMgr::SetMode (camera.cpp:2074-2084): when flying from Target (2) to Target (2) with a target,
                // m_flyBy.m_to.m_c = target's current position raised by vfunc_27 + follow eye offset (FUN_14183c370).
                var next = nMode == Target ? target.Setting : Current;
                fly.To.Fov = next.Fov;
                fly.To.DofNear = next.DofNear;
                fly.To.DofFar = next.DofFar;
                fly.To.Position = nMode == Target && mode == Target && target.FollowEyeAtTarget() is { } eye ? eye : next.Position;
                fly.To.Ortho = next.Ortho;
            }
            modeSetting = Current;
            mode = FlyBy;
            flyToMode = nMode;
            flyOntoFollow = keep && nMode == Target;   // the smooth_camera_cuts option (below)
            flyBy = false;
            moveAllowed = false;   // CFlyByCameraMode::vfunc_6 (flybycameramode.cpp:112)
            // CFlyByCameraMode::vfunc_6 (flybycameramode.cpp:115-150): a new interpolator over m_flyBy
            interpElapsed = elapsed = 0;
            duration = fly.Duration;
            return;
        }
        if (nMode == Target)
        {
            bool flewOntoFollow = mode == FlyBy && flyOntoFollow;   // the smooth_camera_cuts option (below)
            mode = Target;
            setting = target.Setting;
            local = null;
            boss = null;
            lookCenter = null;
            // m_1b8: the depth of field is handed back only to the follow mode (m_spMode == m_spTargetMode, :2176-2183)
            Effects.FollowModeSet(setting.DofNear, setting.DofFar);
            follow?.EnterFollow();   // m_spMode->vfunc_6(1) (:2186): trigger, fly-by, action and reset ends
            // the smooth_camera_cuts option, not in the original; a kept fly-by into the follow mode (a same-field portal's)
            // already ends on the follow camera, so there is no cut to soften
            if (!flewOntoFollow) follow?.SoftenCut();
            return;
        }
        if (nMode == LocalTarget)
        {
            // the follow mode's vfunc_7 (targetcameramode.cpp:162-166): g_143aef240 = m_bc ? m_50 : 0
            if (mode == Target) keptDistance = keepDistance ? follow.FollowDistance : 0;
            // CLocalTargetCameraMode ctor (localtargetcameramode.cpp:80-131): CTargetCameraMode branch vs non-target branch (Lock/FlyBy/Action)
            Ms2.Ui.LocalCameraPrev prev;
            if (mode == LocalTarget) prev = local.AsPrev();
            else if (mode == BossTarget) prev = boss.AsPrev();
            else if (mode == LookCenter) prev = lookCenter.AsPrev();
            else if (mode == Target) prev = follow.LocalPrev;
            else
            {
                var cur = Current;
                var ls = new Ms2.Ui.LocalCameraSetting(cur.Fov, cur.DofNear, cur.DofFar, N(cur.Position), N(cur.Rotation));
                float near = follow?.LocalPrev.Nearest ?? 150f, far = follow?.LocalPrev.Farthest ?? 1000f;
                prev = Ms2.Ui.LocalCameraModes.FromNonTarget(mode, ls, LooseConstants, near, far);
            }
            local = new Ms2.Ui.LocalTargetCamera(prev);
            local.Aborted = Cycle.Reset;   // FUN_140d4f830 -> FUN_140aeb920
            boss = null;
            lookCenter = null;
            mode = LocalTarget;
            return;
        }
        if (nMode == LookCenter)
        {
            var prev = mode == LocalTarget ? local.AsPrev() : mode == BossTarget ? boss.AsPrev() : mode == LookCenter ? lookCenter.AsPrev() : follow?.LocalPrev ?? default;
            if (follow != null)
            {
                // the local and boss modes carry no field angle of their own here; the mode is made with the player height
                // (targetcameramode.cpp:128), and a boss or prop in range then pulls it back from its start at the farthest zoom
                if (mode is LocalTarget or BossTarget) prev.VAngleDeg = follow.LocalPrev.VAngleDeg;
                prev.ExtraDistance = follow.FieldView.PlayerHeight;
            }
            lookCenter = new Ms2.Ui.TargetLookCenterCamera(new Ms2.Ui.LocalCameraSetting(setting.Fov, setting.DofNear, setting.DofFar, N(setting.Position), N(setting.Rotation)), prev, LooseConstants);
            lookCenter.Blocked = LookCenterBlockedAt;
            local = null;
            boss = null;
            mode = LookCenter;
            return;
        }
        if (nMode == BossTarget)
        {
            // case 0x12 (camera.cpp:2160): a new CBossTargetCamera handed m_setting (vfunc_11 .. vfunc_3, :2172-2177), then
            // its vfunc_6(1) (:2190)
            // over the current mode (CCameraMode::FUN_140afdaa0 copies its distance, zoom range and heights)
            var prev = mode == LocalTarget ? local.AsPrev() : mode == BossTarget ? boss.AsPrev() : mode == LookCenter ? lookCenter.AsPrev() : follow?.LocalPrev ?? default;
            boss = new Ms2.Ui.BossTargetCamera(new Ms2.Ui.LocalCameraSetting(setting.Fov, setting.DofNear, setting.DofFar, N(setting.Position), N(setting.Rotation)), prev, LooseConstants);
            local = null;
            lookCenter = null;
            mode = BossTarget;
            boss.Start(localTarget?.Position, BossPosition());
            return;
        }
        local = null;
        boss = null;
        lookCenter = null;
        mode = nMode == Action ? Action : Lock;
        modeSetting = setting;
        if (mode == Action) moveAllowed = false;   // CActionCameraMode::vfunc_6 (actioncameramode.cpp:35)
    }

    /// <summary>CameraMgr::Update (camera.cpp:819-825): a pending mode is set (with bKeep) and the next camera step runs;
    /// then the mode's frame.</summary>
    public void Update(float dt, int zoom = 0)
    {
        AutoCheck();
        if (pendingMode != 0)
        {
            SetMode(pendingMode, true);
            pendingMode = 0;
            RunNextCameraStep?.Invoke();
        }
        if (mode == FlyBy) FlyFrame(dt);
        else if (mode == Action) ActionFrame(dt);
        else if (mode == LocalTarget)
        {
            local.ExitMargin = SoftSwitches?.Invoke() == true ? Ms2.Ui.CameraSwitchBlend.LocalExitMargin : 0f;
            local.Frame(dt, zoom, ActiveLocalTarget);
            if (local.PendingMode != 0) { pendingMode = local.PendingMode; local.PendingMode = 0; }
        }
        else if (mode == BossTarget)
        {
            boss.SoftDetach = SoftSwitches?.Invoke() == true;
            boss.Frame(dt, move, localTarget?.Position, BossPosition());
        }
        else if (mode == LookCenter) lookCenter.Frame(dt, localTarget?.Position, (uint)Time.GetTicksMsec(), LookCenterInput);
        move = default;   // FUN_140a38d90(0) after the mode's frame
        LookCenterInput = default;
    }

    /// <summary>CTriggerService::OnTargetLookCenterCamera (@0x141861c20, triggerservice.cpp:451-492): sub 0 enters
    /// mode 0x13 if not active and sets center/radii; subs 1 and 2 configure the active mode 0x13.</summary>
    public void ApplyLookCenter(Ms2.Net.Packets.TriggerLookCenterCamera cmd, uint nowMs)
    {
        if (cmd.Sub == 0 && mode != LookCenter)
        {
            SetSetting(Current);
            SetMode(LookCenter, true);
        }
        if (mode == LookCenter) lookCenter?.ApplyCommand(cmd, nowMs);
    }

    /// <summary>The look-center mode's input of this frame (its vfunc_9); cleared after the frame.</summary>
    public Ms2.Ui.TargetLookCenterCamera.Input LookCenterInput;
    /// <summary>The field's near plane test (CTargetCameraMode::vfunc_38 @0x14183cec0) of a camera and its look point in Godot axes, for the
    /// look-center mode; null never blocks.</summary>
    public Func<Transform3D, Vector3, bool> LookCenterBlocked;

    bool LookCenterBlockedAt(Ms2.Ui.CameraPose shown, System.Numerics.Vector3 look) =>
        LookCenterBlocked != null && LookCenterBlocked(
            ToSetting(lookCenter.Setting with { Position = shown.Position, Rotation = shown.Rotation }).Transform(), new Vector3(look.X, look.Z, -look.Y));

    System.Numerics.Vector3? BossPosition() => boss is { BossId: not 0 } b ? ObjectPosition?.Invoke(b.BossId) : null;

    /// <summary>FUN_140a38d50 (CameraMgr m_138): the camera move input of this frame (the keyboard's camera turn keys),
    /// which the boss target mode reads as a distance change; cleared after the frame.</summary>
    public void SetMove(System.Numerics.Vector3 m) => move = m;

    /// <summary>
    /// The boss of a field in the boss target mode (CBossTargetCamera::FUN_140a38550, :466), as CNpc sets it: when a boss
    /// npc comes into the field (CNpc::vfunc_10, npcactorandvibrate.cpp:528-533) and when a player's damage, dot or splash
    /// hits a boss (vfunc_33 :1851-1856, vfunc_34 :1917-1922, vfunc_35 :1969-1974: WorldService::FUN_141bd19d0 of the owner,
    /// its object kind, is 1, any player). Only in mode 0x12.
    /// </summary>
    public void SetBoss(int objectId)
    {
        if (mode == BossTarget) boss.BossId = objectId;
    }

    /// <summary>
    /// CameraMgr::FUN_140aec8a0(false) (@0x140aec8a0, camera.cpp:1109-1139) with the field's map camera data
    /// (<see cref="Ms2.Formats.World.BossTargetCameraData.Load"/>, null unless useFileSetting is on and the file is
    /// bosstarget): m_setting takes the manager's camera
    /// (its fov, depth of field, rotation and position: the follow camera here), no fly-by, SetMode(m_18, 1) and the new
    /// mode's vfunc_36 with the data. Only the boss target mode takes a data mode here; the follow mode's own distance and
    /// angles come from the same field values already (FUN_140af9b40 .. FUN_140af9ab0 at :1116-1119).
    /// STILL-OPEN: the data mode 2 with useFileSetting on (SetMode(2, 1) and the follow mode's vfunc_36, cameramode.cpp:420)
    /// re-presets the follow camera, which the follow camera here has from the field data already; the dummy target
    /// (m_nUseDummyTarget, FUN_140aeb730).
    /// </summary>
    public void ApplyMapCamera(Ms2.Formats.World.BossTargetCameraData data)
    {
        if (data == null) return;
        if (mode == LocalTarget) EnterLocalLeave();   // FUN_140aed260
        setting = target.Setting;
        flyBy = false;
        SetMode(BossTarget, true);
        boss?.Preset(data);
    }

    /// <summary>
    /// CameraMgr::SetTarget(target, 1) (camera.cpp:882-899) in the boss target mode (vfunc_24 @0x140a38400, :305-311) and the
    /// look-center mode (@0x140a4d380, targetlookcentercameramode.cpp:216-238): the mode starts again at the new target (the
    /// first frame takes the placed camera). Nothing in the other modes.
    /// </summary>
    public void RetargetMode()
    {
        if (mode == BossTarget) boss.Start(localTarget?.Position, BossPosition());
        else if (mode == LookCenter && follow != null)
        {
            var (yaw, height) = follow.FieldView;
            lookCenter.Retarget(localTarget?.Position, yaw, height, (uint)Time.GetTicksMsec());
        }
    }

    /// <summary>The current mode's vfunc_11 where it is CTargetCameraMode's (the local, boss target and look-center modes): its fov.
    /// False in the other modes.</summary>
    public bool SetTargetModeFov(float fov)
    {
        if (mode == LocalTarget) local.SetFov(fov);
        else if (mode == BossTarget) boss.SetFov(fov);
        else if (mode == LookCenter) lookCenter.SetFov(fov);
        else return false;
        return true;
    }

    /// <summary>The camera option page's save on the current mode (gameoption.cpp:512-528), the local, boss target and look-center modes:
    /// the fov and the loose. The follow mode has its own; the others keep neither.</summary>
    public void ApplyOption(float fov, float looseFinal, float looseNow, float looseUpdate)
    {
        if (mode == LocalTarget) local.ApplyOption(fov, looseFinal, looseNow, looseUpdate);
        else if (mode == BossTarget) boss.ApplyOption(fov, looseFinal, looseNow, looseUpdate);
        else if (mode == LookCenter) lookCenter.ApplyOption(fov, looseFinal, looseNow, looseUpdate);
    }

    /// <summary>The current mode's vfunc_19 (m_50, the fog bias of CameraMgr::Update, camera.cpp:828-829) where the mode moves it: the
    /// local, boss target and look-center modes. Null in the others, whose m_50 is the mode's before them (cameramode.cpp:277-292).</summary>
    public float? ModeDistance => mode == LocalTarget ? local.Distance : mode == BossTarget ? boss.Distance : mode == LookCenter ? lookCenter.Distance : null;

    // FUN_140aed260 (camera.cpp:1331-1346): a local mode goes back to the mode it started from
    void EnterLocalLeave()
    {
        flyBy = false;
        int n = local.PreviousType != 0 ? local.PreviousType : Target;
        setting = ToSetting(local.PreviousSetting);
        SetMode(n, true);
    }

    /// <summary>
    /// CActionCameraMode::vfunc_8 (@0x140945060, actioncameramode.cpp:60-97): advances m_fTime along the loaded
    /// <see cref="Ms2.Formats.World.ActionCameraPath"/>, sampling its camera node position, Euler rotation and optional FOV.
    /// When m_fTime reaches m_fMaxTime (or immediately when no camera path was loaded): restores m_fFOV, transitions to Lock
    /// (mode 4) if <see cref="Ms2.Formats.World.ActionCameraPath.StayLocked"/> is set, else flies to Target (mode 2) over
    /// <see cref="Ms2.Ui.CameraEffectState.EndInterpolation"/> and stops the camera effects.
    /// </summary>
    void ActionFrame(float dt)
    {
        actionTime += dt;
        float maxTime = actionPath?.MaxTime ?? 0f;
        float now = MathF.Min(actionTime, maxTime);
        if (actionPath != null && actionPath.HasCamera)
        {
            var (pos, rot, fov) = actionPath.Sample(now);
            modeSetting.Position = V(pos);
            modeSetting.Rotation = V(rot);
            if (fov is { } f) modeSetting.Fov = f;
        }
        if (now < maxTime) return;
        if (actionPath != null && actionSavedFov > 0f) modeSetting.Fov = actionSavedFov;
        if (actionPath?.StayLocked == true)
        {
            SetSetting(modeSetting);
            pendingMode = Lock;
        }
        else
        {
            if (Effects.EndInterpolation != 0f)
            {
                var fb = new CameraFlyBy { Kind = 0, Duration = Effects.EndInterpolation, From = modeSetting, To = target.Setting };
                SetFlyBy(fb, 1, 1f);
            }
            pendingMode = Target;
        }
        StopEffects();
    }

    /// <summary>FUN_140aed0d0 / m_24c: the local cameras are on (the field property kind 10 turns them off).</summary>
    public bool LocalCamerasOn = true;

    /// <summary>
    /// CameraMgr::FUN_140aecbb0 (@0x140aecbb0, camera.cpp:1143-1194), the LocalCamera packet: the first Operate 2 setup of
    /// that id (none for id 0 or an unknown id: nothing happens). In the follow mode the follow mode keeps its distance for
    /// the leave (FUN_14183cc80(1): m_bc = 1). Enter, from any mode (an auto local mode too): no fly-by, m_setting = the
    /// current mode's, the local mode (SetMode(0x10, 1) builds a new one over the current), and its Start with the setup.
    /// Leave: FUN_140aed260 (:1331-1346) back to the mode the local one started from (the follow
    /// one), then SetTarget(player, 1), which places the follow camera at once at the kept distance (m_bc with a kept
    /// distance) or the farthest. Returns false when the id names no setup.
    /// </summary>
    public bool EnterLocal(int id, int objectId, bool enter)
    {
        if (id == 0 || Ms2.Ui.LocalCameraSetup.FindTrigger(Setups, id) is not { } s) return false;
        bool wasTarget = mode == Target;
        if (wasTarget) keepDistance = true;
        if (enter)
        {
            if (mode == Target && follow == null) return true;
            ClearNpcTarget();
            if (objectId != 0)
            {
                if (ObjectPose?.Invoke(objectId) != null || ObjectPosition?.Invoke(objectId) != null)
                {
                    NpcTargetId = objectId;
                    SetCameraOffOwnPlayer?.Invoke(true);
                }
                npcFadeSkipId = objectId;
                FadeOthers?.Invoke(true, s.InterpolationTime, objectId);
                HasNpcTarget = true;
            }
            StartLocal(s);
        }
        else
        {
            HasNpcTarget = false;
            NpcTargetId = 0;
            npcFadeSkipId = 0;
            Cycle.Reset();   // m_27c = false, FUN_140aeb920 (camera.cpp:1180-1181)
            if (mode == LocalTarget) EnterLocalLeave();
            // SetTarget(player, 1): m_spMode->vfunc_24, the follow mode's when it is current
            if (mode == Target)
            {
                follow?.Retarget(keepDistance && keptDistance != 0 ? keptDistance : null);
                follow?.SoftenCut();   // the smooth_camera_cuts option, not in the original
            }
            else RetargetMode();
            SetCameraOffOwnPlayer?.Invoke(false);
            if (wasTarget) keepDistance = false;
            FadeOthers?.Invoke(false, 1f, objectId);
        }
        return true;
    }

    /// <summary>
    /// UIMusicConcertDialog::FUN_140e6ab90 (@0x140e6ab90, uimusicconcertdialog.cpp:296-310), the concert camera button: false
    /// when the mode is not the local one (the dialog shows s_music_concert_msg_cant_change_camera). Else, with a local camera
    /// id and the mode holding its setup (FUN_140af8600: m_178 clear), CameraMgr::FUN_140aeb950 (camera.cpp:1728-1764) steps
    /// the id's variant (<see cref="Ms2.Ui.LocalCameraCycle.Next"/>) and the mode jumps there (FUN_140d4fa60).
    /// </summary>
    public bool ChangeLocal()
    {
        if (mode != LocalTarget || local == null) return false;
        int id = local.Setup.LocalCameraId;
        if (id != 0 && local.Steady && Cycle.Next(id) is { } s) local.Jump(s, localTarget);
        return true;
    }

    /// <summary>
    /// CameraMgr::FUN_140aece50 (@0x140aece50, camera.cpp:1197-1238): with the local cameras on, setups held, and a mode
    /// the check runs from (<see cref="Ms2.Ui.LocalCameraModes.AutoCheckRuns"/>: not the local one, not 1 or 3-10), the first Operate 1 setup within its
    /// Scope of the player or Operate 3 setup whose trigger box holds the player starts the local mode.
    /// </summary>
    public void AutoCheck()
    {
        if (!LocalCamerasOn || Setups.Count == 0 || !Ms2.Ui.LocalCameraModes.AutoCheckRuns(mode) || follow == null) return;
        if (localTarget?.Position is not { } p) return;
        if (Ms2.Ui.LocalCameraSetup.FindAuto(Setups, p, localBoxContains) is { } s) StartLocal(s);
    }

    void StartLocal(in Ms2.Ui.LocalCameraSetup s)
    {
        flyBy = false;
        setting = Current;
        SetMode(LocalTarget, true);
        local?.Start(s, ActiveLocalTarget);
    }

    static CameraSetting ToSetting(in Ms2.Ui.LocalCameraSetting s) => new()
    {
        Fov = s.Fov, DofNear = s.DofNear, DofFar = s.DofFar, Position = V(s.Position), Rotation = V(s.Rotation),
    };

    /// <summary>
    /// CFlyByCameraMode::vfunc_8 (@0x14121f260, flybycameramode.cpp:74-89) over the interpolator of the fly-by's kind
    /// (vfunc_6: 1 linear, 2 log, 3 exp, any other linear; flybycameramode.cpp:209-277): t = elapsed / duration, eased
    /// by FUN_141b6fdb0 (util.cpp:768-779) for log and exp; past 1 the interpolator calls back (FUN_14121f9f0: m_setting
    /// takes the mode's setting, the previous frame's, and the fly-by's mode becomes pending) and gives to, else
    /// from (1 - t) + to t. The rotation instead goes by the linear ratio, at most 1, through FUN_140afdec0.
    /// </summary>
    void FlyFrame(float dt)
    {
        interpElapsed += dt;
        float t = fly.Duration > 0f ? interpElapsed / fly.Duration : 2f;
        if (fly.Kind == 2) t = Mathf.Log(t * 10f + 1f) / 2.397895f;
        else if (fly.Kind == 3) t = (Mathf.Exp(t * 5f) - 1f) / 147.41316f;
        CameraSetting data;
        if (t > 1f)
        {
            setting = modeSetting;
            pendingMode = flyToMode;
            data = fly.To;
        }
        else data = CameraSetting.Lerp(fly.From, fly.To, t);
        elapsed += dt;
        float ratio = duration > 0f ? Mathf.Min(elapsed / duration, 1f) : 1f;
        var (rx, ry, rz) = Ms2.Net.CameraMath.RotationLerp(ratio, (fly.From.Rotation.X, fly.From.Rotation.Y, fly.From.Rotation.Z),
                                                          (fly.To.Rotation.X, fly.To.Rotation.Y, fly.To.Rotation.Z));
        data.Rotation = new Vector3(rx, ry, rz);
        modeSetting = data;
    }
}
