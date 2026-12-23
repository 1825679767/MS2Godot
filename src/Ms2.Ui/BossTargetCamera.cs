using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net;

namespace Ms2.Ui;

/// <summary>
/// CBossTargetCamera (bosstargetcamera.cpp, CameraMgr mode 0x12): the camera of a field whose map camera file is
/// bosstarget (<see cref="BossTargetCameraData"/>). It looks at the player, or, once a boss is known and close enough, at the
/// boss with the height halfway between the two, from a fixed yaw and angle; the eye's distance grows with the gap. The
/// shown camera eases to the placed one at a speed that drops with the distance between them.
/// Positions are MS2 axes (z up), rotations degrees as <see cref="CameraMath.Euler(double, double, double, double, double, double)"/>
/// gives them. Nothing here allocates; the field calls <see cref="Frame"/> every frame.
/// </summary>
public sealed class BossTargetCamera
{
    /// <summary>CameraMgr's mode type of this camera (camera.cpp:2130 case 0x12).</summary>
    public const int ModeId = 0x12;

    // m_data (CBossTargetCameraData, the vfunc_36 copy)
    float distanceOffset = 500f, detachDistance = 800f, zoomOut = 2000f, viewOffsetZ = 200f;
    float lerpSpeedMin = 0.001f, lerpSpeedMax = 0.005f, lerpDelayMin = 1000f, lerpDelayMax = 2000f;

    float distance;                  // m_50
    float yaw, pitch;                // m_68, m_6c (radians)
    CameraPose shown, placed;        // m_c0, m_d8
    bool eased;                      // m_f0: false until the first frame takes the placed camera
    bool blending;                   // m_fc
    float blendTime;                 // m_100
    int bossId;                      // m_108
    LocalCameraSetting setting;      // m_setting
    float nearest, farthest;         // m_58, m_54
    float zoomOutHeight, zoomInHeight; // m_60, m_64
    float looseFinal, looseNow, looseUpdate; // m_9c, m_a0, m_a4
    readonly (float Final, float Now, float Update) looseConstants;

    /// <summary>
    /// The constructor (@0x140a376e0, :134-140: m_6c = 1.3089969, m_68 = pi, m_108 = 0) as CameraMgr::SetMode builds it
    /// (camera.cpp:2130) over the current mode <paramref name="previous"/>, whose m_50, m_54, m_58, m_60 and m_64
    /// CCameraMode::FUN_140afdaa0 copies (cameramode.cpp:277-292; CTargetCameraMode's constructor leaves m_78 at zero,
    /// targetcameramode.cpp:106-129); SetMode then hands it m_setting's fov, depth of field, rotation and position
    /// (vfunc_11, FUN_140af99d0, FUN_140af9950, vfunc_4, vfunc_3; camera.cpp:2172-2190): <paramref name="setting"/>.
    /// <paramref name="loose"/> is the client constants CameraFinalLoose, CameraCurrentLoose and CameraUpdateLoose that
    /// <see cref="Start"/> reads (m_1a80, m_1ad8, m_1b30).
    /// </summary>
    public BossTargetCamera(in LocalCameraSetting setting, in LocalCameraPrev previous = default, (float Final, float Now, float Update) loose = default)
    {
        distance = previous.Distance;
        nearest = previous.Nearest;
        farthest = previous.Farthest;
        zoomOutHeight = previous.ZoomOutHeight;
        zoomInHeight = previous.ZoomInHeight;
        pitch = 1.3089969f;
        yaw = 3.1415927f;
        this.setting = setting;
        looseConstants = loose;
        shown = placed = new CameraPose(setting.Position, setting.Rotation);
    }

    /// <summary>
    /// vfunc_36 (@0x140a38480, :321-334): the map camera data. CCameraMode::vfunc_36 (cameramode.cpp:420) sets the
    /// target mode's distance (m_54), zoom heights (m_60, m_64) and angles (m_48, m_4c) first; this camera places its eye
    /// from m_50, m_68 and m_6c alone, and the next lines replace m_68 and m_6c, so m_54 and the heights only reach a local
    /// mode built over this one (<see cref="AsPrev"/>).
    /// </summary>
    public void Preset(BossTargetCameraData data)
    {
        if (data == null) return;   // not a bosstarget file: dynamic_cast<CBossTargetCameraData*> fails, only the base preset ran
        distanceOffset = data.DistanceOffset; detachDistance = data.DetachDistance; zoomOut = data.ZoomOut;
        viewOffsetZ = data.ViewOffsetZ; lerpSpeedMin = data.LerpSpeedMin; lerpSpeedMax = data.LerpSpeedMax;
        lerpDelayMin = data.LerpDelayDistanceMin; lerpDelayMax = data.LerpDelayDistanceMax;
        pitch = data.VAngleDeg * 3.1415927f / 180f;
        yaw = data.HAngleDeg * 3.1415927f / 180f;
        // the base preset's vfunc_16 and vfunc_18 (cameramode.cpp:194-210, targetcameramode.cpp:420-425): m_54 and the zoom
        // heights, which a local mode built over this one copies.
        // With the changeCameraAngle toggle on (CameraMgr::FUN_140af01d0) vfunc_16 takes m_b0, which the client never writes
        // (uninitialised heap memory, see CameraAngleToggle): deviation, ours keeps the preset's distance.
        farthest = data.Distance;
        zoomOutHeight = data.ZoomOutHeightOffset;
        zoomInHeight = data.ZoomInHeightOffset;
    }

    /// <summary>The boss the camera frames (FUN_140a38550, :466: m_108 = id); 0 is none.</summary>
    public int BossId { get => bossId; set => bossId = value; }

    /// <summary>vfunc_27 (@0x140a38460): the height added to both look points.</summary>
    public float ViewOffsetZ => viewOffsetZ;

    /// <summary>m_50: the eye's distance from the look point.</summary>
    public float Distance => distance;

    /// <summary>m_68, m_6c in radians.</summary>
    public float Yaw => yaw;
    public float Pitch => pitch;

    /// <summary>m_c0, the camera on screen; m_d8, where it heads.</summary>
    public CameraPose Shown => shown;
    public CameraPose Placed => placed;

    /// <summary>m_setting: fov and depth of field from the mode before, position and rotation of the shown camera.</summary>
    public LocalCameraSetting Setting => setting;

    /// <summary>The [camera] smooth_camera_switch option: the boss's share of the look point and distance blends over
    /// <see cref="CameraSwitchBlend.BossBand"/> either side of detachDistance (<see cref="CameraSwitchBlend.BossWeight"/>);
    /// false, the original, jumps from the boss to the player there.</summary>
    public bool SoftDetach;

    /// <summary>
    /// FUN_140a38570 (@0x140a38570, :350-390): the look point. <paramref name="target"/> is the camera target's place
    /// (vfunc_25 then vfunc_18), <paramref name="boss"/> the boss's (FindObjectById(m_108), its property 0x6200028 entity's
    /// vfunc_18); either may be missing. With a target m_50 becomes the zoomOut distance. With a boss the gap between the two
    /// raised points plus distanceOffset is the distance; over detachDistance the target's point stays, else m_50 takes it and
    /// the point moves the whole gap across and half of it up (the boss's x and y, the height halfway between the two).
    /// </summary>
    public Vector3 LookAt(Vector3? target, Vector3? boss)
    {
        var lift = new Vector3(0, 0, viewOffsetZ);
        Vector3 ret = Vector3.Zero;
        if (target is { } t) { ret = t + lift; distance = zoomOut; }
        if (bossId == 0 || boss is not { } b) return ret;   // FindObjectById(0) finds nothing
        var other = b + lift;
        float gap = (other - ret).Length() + distanceOffset;
        float w = SoftDetach ? CameraSwitchBlend.BossWeight(gap, detachDistance) : gap > detachDistance ? 0f : 1f;
        if (w <= 0f) return ret;
        distance = w >= 1f ? gap : zoomOut + w * (gap - zoomOut);
        // Unitize then times the length: the whole vector, its z halved (:385-389)
        var dir = other - ret;
        float len = dir.Length();
        if (len > 1e-6f) dir /= len; else { dir = Vector3.Zero; len = 0; }   // NiPoint3::Unitize
        var half = dir * len;
        half.Z *= 0.5f;
        return w >= 1f ? ret + half : ret + w * half;
    }

    /// <summary>
    /// vfunc_6 (@0x140a377e0, :148-170), the mode's start (SetMode's vfunc_6(1)) and its restart on a new target (vfunc_24
    /// @0x140a38400 with snap, :305-310): the first frame takes the placed camera (m_f0 = 0); the eye goes zoomOut away
    /// whatever the boss gap (m_50 is set after the look point), and the shown camera is put there at once.
    /// The loose m_9c, m_a0, m_a4 are set to the client constants (:167-169); the ease steps m_a0 but never reads it, so
    /// they only reach a local mode built over this one (<see cref="AsPrev"/>).
    /// </summary>
    public void Start(Vector3? target, Vector3? boss)
    {
        eased = false;
        var at = LookAt(target, boss);
        distance = zoomOut;
        Place(at);
        shown = placed;
        setting = setting with { Position = shown.Position, Rotation = shown.Rotation };
        (looseFinal, looseNow, looseUpdate) = looseConstants;
    }

    /// <summary>
    /// This mode as a local mode built over it reads it (CLocalTargetCameraMode's constructor, localtargetcameramode.cpp:98-129):
    /// vfunc_1 gives 0x12; m_68, m_6c, m_50, m_setting; m_78 (vfunc_35), which nothing here sets from its zero; m_c0 and
    /// m_d8; the mode is a CTargetCameraMode, so its loose (FUN_14183d9a0); and m_54, m_58, m_60, m_64 for
    /// FUN_140afdaa0's copy.
    /// </summary>
    public LocalCameraPrev AsPrev() => new()
    {
        Type = ModeId,
        Yaw = yaw, Pitch = pitch, Distance = distance,
        Setting = setting, Center = Vector3.Zero, Shown = shown, Placed = placed,
        LooseFinal = looseFinal, LooseNow = looseNow, LooseUpdate = looseUpdate,
        Nearest = nearest, Farthest = farthest, ZoomOutHeight = zoomOutHeight, ZoomInHeight = zoomInHeight,
    };

    /// <summary>
    /// vfunc_8 (@0x140a37ac0, :174-200): one frame of <paramref name="dt"/> seconds. <paramref name="move"/> is CameraMgr's
    /// m_138 (FUN_140a38d00), the frame's camera move input, which the caller clears after (FUN_140a38d90(0)): when it is
    /// not zero, m_50 grows by move.y times min(dt, 1/15) times the largest |component|, and over detachDistance it goes back
    /// to zoomOut. Then the eye is placed and <see cref="Ease"/> runs.
    /// </summary>
    public void Frame(float dt, Vector3 move, Vector3? target, Vector3? boss)
    {
        var at = LookAt(target, boss);
        if (move != Vector3.Zero)
        {
            float step = Math.Clamp(dt, 0f, 1f / 15f);
            float max = MathF.Max(MathF.Abs(move.X), MathF.Max(MathF.Abs(move.Y), MathF.Abs(move.Z)));
            distance += move.Y * (step * max);
            if (distance > detachDistance) distance = zoomOut;
        }
        Place(at);
        Ease(dt);
    }

    /// <summary>The placed eye (:156-161, :192-197): m_50 along sin(m_68), cos(m_68) and cos(m_6c) from the look point, the
    /// rotation looking at it with UNIT_Z up (FUN_140afdd40).</summary>
    void Place(Vector3 at)
    {
        var eye = new Vector3(distance * MathF.Sin(yaw) + at.X, distance * MathF.Cos(yaw) + at.Y, distance * MathF.Cos(pitch) + at.Z);
        var (x, y, z) = CameraMath.Euler(eye.X, eye.Y, eye.Z, at.X, at.Y, at.Z);
        placed = new CameraPose(eye, new Vector3(x, y, z));
    }

    /// <summary>
    /// vfunc_39 (@0x140a37dd0, :204-301): the shown camera follows the placed one. The first pass takes it. Else, with the
    /// gap d between the two: within 10 units a 3 s blend starts (FUN_141b6fdb0 kind 3, <see cref="LocalTargetCamera.Ease"/>)
    /// that ends when the gap reaches 10 again or the time runs out (then the blend is 1). The speed is lerpSpeedMax below
    /// lerpDelayDistanceMin, lerpSpeedMin from lerpDelayDistanceMax, a linear mix between; the per-frame share at the
    /// client's 60 fps, t60 = d * speed / 60 + blend, lands when over 1 and is taken as the same share per second at any
    /// frame rate (1 - (1 - t60)^(dt * 60), matching Field.EaseCamera and <see cref="LocalTargetCamera"/>), moving position
    /// and rotation (FUN_140afdec0, <see cref="CameraMath.RotationEase"/>).
    /// </summary>
    void Ease(float dt)
    {
        if (!eased)
        {
            shown = placed;
            eased = true;
        }
        else
        {
            float dist = (placed.Position - shown.Position).Length();
            float blend = 0f;
            if (blending)
            {
                if (dist >= 10f) blending = false;
                else
                {
                    blendTime = (float)((double)blendTime + dt);
                    if (blendTime >= 3f) { blend = 1f; blending = false; }
                    else blend = LocalTargetCamera.Ease(blendTime / 3f, 3);
                }
            }
            else if (!NearlyZero(dist) && dist <= 10f) { blending = true; blendTime = 0; }
            if (NearlyZero(dist)) shown = placed;
            else
            {
                // m_a0 moves toward m_9c at |m_a4| a second (:246-258); the lerp below does not read it
                float speed = MathF.Abs(looseUpdate) * dt;
                if (looseNow != looseFinal)
                {
                    if (MathF.Abs(looseNow - looseFinal) < speed) looseNow = looseFinal;
                    else if (looseNow > looseFinal) looseNow -= speed;
                    else looseNow += speed;
                }
                float t60 = dist * LerpSpeed(dist) / 60f + blend;
                if (t60 > 1f) shown = placed;
                else
                {
                    float t = dt <= 0f ? 0f : 1f - MathF.Pow(1f - Math.Clamp(t60, 0f, 1f), dt * 60f);
                    var pos = shown.Position + t * (placed.Position - shown.Position);
                    var rot = shown.Rotation;
                    if (rot != placed.Rotation)
                    {
                        var (x, y, z) = CameraMath.RotationEase(t, (rot.X, rot.Y, rot.Z), (placed.Rotation.X, placed.Rotation.Y, placed.Rotation.Z));
                        rot = new Vector3(x, y, z);
                    }
                    shown = new CameraPose(pos, rot);
                }
            }
        }
        setting = setting with { Position = shown.Position, Rotation = shown.Rotation };
    }

    /// <summary>m_f0 = 0, as the inherited vfunc_3 sets it when a camera shake moved the eye: the next frame's
    /// <see cref="Ease"/> takes the placed camera at once.</summary>
    public void PlaceNext() => eased = false;

    /// <summary>CTargetCameraMode::vfunc_11 (@0x14183ba70, targetcameramode.cpp:402-408), inherited: m_setting.m_0. Its m_ac branch
    /// is the caller's (<see cref="CameraAngleToggle.ModeFov"/>).</summary>
    public void SetFov(float fov) => setting = setting with { Fov = fov };

    /// <summary>The camera option page's save on the current mode (gameoption.cpp:512-528): the fov and the loose (CameraMgr::
    /// FUN_140aeb880 into the inherited vfunc_29 @0x14183cca0, targetcameramode.cpp:676-681: m_9c, m_a0, m_a4).</summary>
    public void ApplyOption(float fov, float looseFinal, float looseNow, float looseUpdate)
    {
        SetFov(fov);
        (this.looseFinal, this.looseNow, this.looseUpdate) = (looseFinal, looseNow, looseUpdate);
    }

    /// <summary>vfunc_39's speed (:261-276) for the gap <paramref name="dist"/> between the shown and placed cameras:
    /// lerpSpeedMin at or past lerpDelayDistanceMax, lerpSpeedMax below lerpDelayDistanceMin, a straight mix between (a zero
    /// range keeps lerpSpeedMax).</summary>
    public float LerpSpeed(float dist)
    {
        if (dist >= lerpDelayMax) return lerpSpeedMin;
        if (lerpDelayMin > dist) return lerpSpeedMax;
        float range = lerpDelayMax - lerpDelayMin;
        if (NearlyZero(range)) return lerpSpeedMax;
        float r = (dist - lerpDelayMin) / range;
        return r * lerpSpeedMin + (1f - r) * lerpSpeedMax;
    }

    /// <summary>IsNearlyEqual(f, 0) as <see cref="LocalTargetCamera"/> reads it.</summary>
    static bool NearlyZero(float f) => MathF.Abs(f) < 1e-5f;
}
