using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CTargetLookCenterCameraMode (mode 0x13, targetlookcentercameramode.cpp @0x140a4c470-0x140a4e660):
/// orbits around the player while facing a configured ring center (or a fixed yaw) when outside the allowed ring.
/// Driven by Trigger type 6 (<see cref="TriggerLookCenterCamera"/>, triggerservice.cpp:451-492).
/// Its vfunc_8 (:89-206) is CTargetCameraMode's (targetcameramode.cpp:186-306) with the yaw step added, so the zoom coast, the
/// passes of a blocked view and the distance limits are the follow camera's own class (<see cref="TargetCameraZoom"/>).
/// Every pass turns the yaw (<see cref="ITargetCameraView.Turn"/>), as the client's does: a blocked view turns faster.
/// </summary>
public sealed class TargetLookCenterCamera : ITargetCameraView
{
    /// <summary>One frame's input, CTargetCameraMode::vfunc_9's (targetcameramode.cpp:310-331): the held zoom actions and the
    /// wheel as the follow camera takes them (<see cref="TargetCameraZoom.Update"/>), the debug turn keys (yaw, pitch), and the
    /// player's own zoom options, live as on the follow camera (<see cref="TargetCameraZoom.PassFarthest"/>,
    /// <see cref="TargetCameraZoom.ZoomOutScale"/>).</summary>
    public readonly record struct Input(int Zoom = 0, int Wheel = 0, float WheelScale = 1f, float HeldScale = 1f, float Yaw = 0f, float Pitch = 0f,
        bool PassFarthest = false, float ZoomOutScale = 1f);

    public const int ModeId = 0x13;
    const float TwoPi = 6.2831855f;
    const float YawTurnSpeed = 3.0f;
    const uint YawLockDurationMs = 1500;

    bool hasCenter;                       // m_110
    Vector3 center = new(850f, -1150f, 1950f);   // m_114
    float innerRadius;                    // m_120
    float outerRadius;                    // m_124
    float fixedYaw;                       // m_128
    bool innerCheck;                      // m_12c
    bool useFixedYaw;                     // m_12d
    uint yawLockStart;                    // m_130
    float prevYaw;                        // m_13c

    // CTargetCameraMode part
    float yaw;                            // m_68
    readonly TargetCameraZoom zoom = new();   // m_50, m_54, m_60, m_64, m_6c, m_84, m_88, m_f4
    Vector3 lookPoint;                    // m_78
    uint frameMs;
    Vector3 at;                           // the target of the frame's passes
    float keyYaw, keyPitch;               // the turn keys' step, until a pass has taken it
    CameraPose shown, placed;             // m_c0, m_d8
    float looseFinal, looseNow, looseUpdate;
    bool eased, blending;                 // m_f0, m_fc
    float blendTime;                      // m_100
    LocalCameraSetting setting;

    public LocalCameraSetting Setting => setting;
    public CameraPose Shown => shown;
    public CameraPose Placed => placed;
    public bool HasCenter => hasCenter;
    public Vector3 Center => center;
    public float OuterRadius => outerRadius;
    public float InnerRadius => innerRadius;
    public bool InnerCheck => innerCheck;
    public bool UseFixedYaw => useFixedYaw;
    public float FixedYaw => fixedYaw;
    public float Yaw => yaw;
    /// <summary>m_50 and m_6c: the eye's distance in the ground plane and its angle from the up axis.</summary>
    public float Distance => zoom.Distance;
    public float Pitch => zoom.PlacedPitch;

    /// <summary>m_b4: the extra distance over the farthest zoom.</summary>
    public float ExtraDistance => zoom.ExtraDistance;

    /// <summary>The world update's extra distance (worldservice_1.cpp:9844-9870): the client's class derives from
    /// CTargetCameraMode, so the rule and the glide are the follow camera's (<see cref="TargetCameraZoom.SetExtra"/>).</summary>
    public void SetExtra(float best, float playerHeight, float scale) => zoom.SetExtra(best, playerHeight, scale);

    /// <summary>vfunc_38 (CTargetCameraMode's, @0x14183cec0): whether the shown camera's near plane is blocked from the look
    /// point (MS2 axes); the next pass then pushes the eye out. Null (no field) never blocks.</summary>
    public Func<CameraPose, Vector3, bool> Blocked;

    public TargetLookCenterCamera(in LocalCameraSetting startSetting, in LocalCameraPrev prev,
        (float Final, float Now, float Update) loose)
    {
        // SetMode ends in the mode's vfunc_6(1) (camera.cpp:2186; @0x140a4c610 runs CTargetCameraMode's, targetcameramode.cpp:
        // 137-171) with m_f8 0: m_50 takes m_54, the farthest zoom, the shown camera takes the placed one on the first frame
        // (m_f0 0), and the loose starts at the client's constants. The yaw and the angle stay as CCameraMode::FUN_140afdaa0
        // copied them (cameramode.cpp:277-292).
        setting = startSetting;
        yaw = prev.Yaw;
        zoom.Setting = new FieldCamera
        {
            Distance = prev.Farthest > 0f ? prev.Farthest : 1000f, VAngleDeg = prev.VAngleDeg > 0f ? prev.VAngleDeg : 30f,
            ZoomOutHeightOffset = prev.ZoomOutHeight, ZoomInHeightOffset = prev.ZoomInHeight,
        };
        if (prev.ExtraDistance is { } extra) zoom.ExtraDistance = extra;
        zoom.Reset();
        zoom.Pitch = zoom.PlacedPitch = prev.Pitch > 0f ? prev.Pitch : 0.7853982f;
        lookPoint = prev.Center;
        shown = prev.Shown;
        placed = prev.Placed;
        looseFinal = loose.Final > 0f ? loose.Final : (prev.LooseFinal > 0f ? prev.LooseFinal : 2f);
        looseNow = loose.Now > 0f ? loose.Now : (prev.LooseNow > 0f ? prev.LooseNow : 2f);
        looseUpdate = loose.Update > 0f ? loose.Update : (prev.LooseUpdate > 0f ? prev.LooseUpdate : 1f);
    }

    public LocalCameraPrev AsPrev() => new()
    {
        Type = ModeId,
        Yaw = yaw,
        Pitch = zoom.PlacedPitch,
        Distance = zoom.Distance,
        Setting = setting,
        Center = lookPoint,
        Shown = shown,
        Placed = placed,
        LooseFinal = looseFinal,
        LooseNow = looseNow,
        LooseUpdate = looseUpdate,
        Nearest = TargetCameraZoom.Nearest,
        Farthest = zoom.MaxZoom,
        ZoomOutHeight = zoom.Setting.ZoomOutHeightOffset,
        ZoomInHeight = zoom.Setting.ZoomInHeightOffset,
        VAngleDeg = zoom.Setting.VAngleDeg,
        ExtraDistance = zoom.ExtraDistance,
    };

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

    /// <summary>vfunc_24 (@0x140a4d380, targetlookcentercameramode.cpp:216-238), CameraMgr::SetTarget on this mode: the farthest
    /// distance with its own angle, the field's yaw <paramref name="fieldYaw"/> (m_48, radians) and then the yaw step with no
    /// time (a yaw transition under way does not move it), the player height as it is now, and the camera placed at once.</summary>
    public void Retarget(Vector3? targetPos, float fieldYaw, float extraDistance, uint nowMs)
    {
        if (targetPos is not { } tp) return;
        eased = false;
        blending = false;
        blendTime = 0f;
        zoom.ExtraDistance = extraDistance;
        zoom.SetView(zoom.MaxZoom, null);
        yaw = fieldYaw;
        TurnYaw(0f, tp, nowMs);
        zoom.Place(new Vector3(tp.X, tp.Z, -tp.Y), zoom.Distance, yaw, out var eye, out var look, out _);
        PlaceAt(eye, look);
        setting = setting with { Position = placed.Position, Rotation = placed.Rotation };
    }

    /// <summary>Applies a Trigger type 6 command (OnTargetLookCenterCamera, triggerservice.cpp:451-492).</summary>
    public void ApplyCommand(TriggerLookCenterCamera cmd, uint nowMs)
    {
        switch (cmd.Sub)
        {
            case 0:
                // FUN_140a4e0d0, SetOuterRadius, SetInnerRadius (targetlookcentercameramode.cpp:365-397)
                hasCenter = true;
                center = cmd.Center;
                outerRadius = cmd.OuterRadius;
                innerRadius = cmd.InnerRadius;
                break;
            case 1:
                // FUN_140a4e180 (@0x140a4e180, targetlookcentercameramode.cpp:387-392)
                if (!innerCheck && cmd.Flag) yawLockStart = nowMs;
                innerCheck = cmd.Flag;
                break;
            case 2:
                // FUN_140a4e110, SetUseFixedYaw (targetlookcentercameramode.cpp:373-404)
                fixedYaw = cmd.Radian;
                yawLockStart = nowMs;
                useFixedYaw = cmd.Flag;
                break;
        }
    }

    /// <summary>CTargetLookCenterCameraMode::IsInsideAllowedRing (@0x140a4e240, targetlookcentercameramode.cpp:415-434).</summary>
    public bool IsInsideAllowedRing(Vector3 target)
    {
        float dx = target.X - center.X, dy = target.Y - center.Y;
        float distSq = dx * dx + dy * dy;
        if (outerRadius != 0f && distSq > outerRadius * outerRadius) return false;
        if (!innerCheck) return true;
        if (innerRadius != 0f && distSq < innerRadius * innerRadius) return true;
        return false;
    }

    /// <summary>CTargetLookCenterCameraMode::IsYawLockExpired (@0x140a4e370, targetlookcentercameramode.cpp:437-443):
    /// true while inside the 1500 ms yaw-transition window.</summary>
    public bool IsYawTransitionActive(uint nowMs) => nowMs < yawLockStart + YawLockDurationMs;

    /// <summary>CTargetLookCenterCameraMode::WrapAngle (@0x140a4e490, targetlookcentercameramode.cpp:473-479).</summary>
    public static void WrapAngle(ref float angle)
    {
        while (angle > TwoPi) angle -= TwoPi;
        while (angle < 0f) angle += TwoPi;
    }

    /// <summary>CTargetLookCenterCameraMode::FUN_140a4e3e0 (@0x140a4e3e0, targetlookcentercameramode.cpp:454-470):
    /// true when increasing the angle is the shorter arc from <paramref name="prev"/> to <paramref name="cur"/>.</summary>
    static bool ShorterArcPositive(float prev, float cur)
    {
        float a, b;
        if (cur < prev) { a = (TwoPi - prev) + cur; b = prev - cur; }
        else { a = cur - prev; b = (TwoPi - cur) + prev; }
        return a < b;
    }

    /// <summary>CTargetLookCenterCameraMode::vfunc_8 (@0x140a4c660) + FUN_140a4d5f0 (@0x140a4d5f0) + vfunc_39 (@0x140a4da10).
    /// The turn keys' step is clamp(dt, 0, 1/15) (:164-170); the yaw one only lasts inside the allowed ring, as the yaw step
    /// that follows sets the yaw everywhere else (:196). The passes run in <see cref="TargetCameraZoom.Update"/>.</summary>
    public void Frame(float dt, Vector3? targetPos, uint nowMs, in Input input = default)
    {
        if (targetPos is not { } tp) return;
        frameMs = nowMs;
        float step = Math.Clamp(dt, 0f, 1f / 15f);
        at = tp;
        keyYaw = input.Yaw * step;
        keyPitch = input.Pitch * step;
        zoom.WheelScale = input.WheelScale;
        zoom.HeldScale = input.HeldScale;
        zoom.PassFarthest = input.PassFarthest;
        if (zoom.ZoomOutScale != input.ZoomOutScale)
        {
            zoom.ZoomOutScale = input.ZoomOutScale;
            if (zoom.Distance > zoom.FarthestZoom) zoom.SetView(zoom.FarthestZoom, zoom.Pitch);   // as the follow camera's when the option falls
        }
        zoom.Update(new Vector3(tp.X, tp.Z, -tp.Y), yaw, dt, input.Zoom, this, input.Wheel);   // Godot axes (y up)
    }

    /// <summary>One pass's turn (vfunc_8 :162-198): the yaw step, then in the frame's first pass the turn keys and the yaw step
    /// again. Deviation: at the nearest or the farthest distance the client shows the keys' turn a pass later (:189); ours at once.</summary>
    bool ITargetCameraView.Turn(ref float passYaw, float dt)
    {
        TurnYaw(dt, at, frameMs);
        bool keys = keyYaw != 0f || keyPitch != 0f;
        if (keys)
        {
            yaw += keyYaw;
            zoom.Pitch = Math.Clamp(zoom.PlacedPitch - keyPitch, 0.15f, 1.57f);
            keyYaw = keyPitch = 0f;   // FUN_140a38d90(0)
            TurnYaw(dt, at, frameMs);
        }
        if (!keys && yaw == passYaw) return false;
        passYaw = yaw;
        return true;
    }

    /// <summary>One pass's shown camera (vfunc_39): the placed camera of the zoom's pass in MS2 axes, the ease, the near plane.</summary>
    bool ITargetCameraView.Show(Vector3 eye, Vector3 look, Vector3 offset, float dt)
    {
        PlaceAt(eye, look);
        bool first = !eased;
        UpdateShown(dt, frameMs);
        return !first && Blocked != null && Blocked(shown, lookPoint);   // the first frame sets m_f4 0 (:358-363)
    }

    // m_78 and m_d8 from the zoom's eye and look point (Godot axes)
    void PlaceAt(Vector3 eye, Vector3 look)
    {
        lookPoint = new Vector3(look.X, -look.Z, look.Y);
        var e = new Vector3(eye.X, -eye.Z, eye.Y);
        var (rx, ry, rz) = CameraMath.Euler(e.X, e.Y, e.Z, lookPoint.X, lookPoint.Y, lookPoint.Z);
        placed = new CameraPose(e, new Vector3(rx, ry, rz));
    }

    /// <summary>The yaw part of FUN_140a4d5f0 (@0x140a4d5f0, :240-277). FUN_1409f25a0 is sinf and FUN_1409f2310 cosf (their calls
    /// end at those imports): the eye stands on the far side of the player from the center, so the camera looks over the player
    /// at the center.</summary>
    void TurnYaw(float dt, Vector3 at, uint nowMs)
    {
        var dir = new Vector3(at.X - center.X, at.Y - center.Y, 0f);
        float len = dir.Length();
        if (len > 1e-6f) dir /= len; else dir = Vector3.Zero;

        prevYaw = yaw;
        if (hasCenter)
        {
            if (useFixedYaw) yaw = fixedYaw;
            else if (!IsInsideAllowedRing(at)) yaw = MathF.Atan2(dir.X, dir.Y);
        }
        WrapAngle(ref yaw);

        if (IsYawTransitionActive(nowMs) && dt > 0f && MathF.Abs(prevYaw - yaw) > 0.01f)
        {
            yaw = ShorterArcPositive(prevYaw, yaw)
                ? prevYaw + dt * YawTurnSpeed
                : prevYaw - dt * YawTurnSpeed;
            WrapAngle(ref yaw);
        }
    }

    void UpdateShown(float dt, uint nowMs)
    {
        if (eased)
        {
            float dist = Vector3.Distance(placed.Position, shown.Position);
            float blend = 0f;
            if (blending)
            {
                if (dist >= 10f) blending = false;
                else
                {
                    blendTime += dt;
                    if (blendTime >= 3f) { blend = 1f; blending = false; }
                    else blend = (MathF.Exp(blendTime / 3f * 5f) - 1f) / 147.41316f;
                }
            }
            else if (dist > 1e-4f && dist <= 10f)
            {
                blending = true;
                blendTime = 0f;
            }
            if (dist <= 1e-4f) shown = placed;
            else
            {
                float speed = MathF.Abs(looseUpdate) * dt;
                if (looseNow != looseFinal)
                {
                    if (MathF.Abs(looseNow - looseFinal) < speed) looseNow = looseFinal;
                    else looseNow += looseNow > looseFinal ? -speed : speed;
                }
                // CTargetLookCenterCameraMode::vfunc_39 (@0x140a4da10, targetlookcentercameramode.cpp:343-353):
                // per-frame share at 60 fps (t60 = dist * looseNow / 60 + blend), scaled as 1 - (1 - t60)^(dt * 60)
                // so easing and the t60 > 0.5 snap threshold match the client's 60 fps behavior at any frame rate.
                float t60 = dist * looseNow / 60f + blend;
                if (t60 > 0.5f && !IsYawTransitionActive(nowMs)) shown = placed;
                else
                {
                    float t = dt <= 0f ? 0f : 1f - MathF.Pow(1f - Math.Clamp(t60, 0f, 1f), dt * 60f);
                    var p = shown.Position + (placed.Position - shown.Position) * t;
                    var r = shown.Rotation;
                    if (shown.Rotation != placed.Rotation)
                    {
                        var (rx, ry, rz) = CameraMath.RotationEase(t,
                            (shown.Rotation.X, shown.Rotation.Y, shown.Rotation.Z),
                            (placed.Rotation.X, placed.Rotation.Y, placed.Rotation.Z));
                        r = new Vector3(rx, ry, rz);
                    }
                    shown = new CameraPose(p, r);
                }
            }
        }
        else
        {
            shown = placed;
            eased = true;
        }
        setting = setting with { Position = shown.Position, Rotation = shown.Rotation };
    }
}
