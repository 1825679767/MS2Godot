using System.Numerics;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CTargetLookCenterCameraMode (mode 0x13, targetlookcentercameramode.cpp @0x140a4c470-0x140a4e660):
/// orbits around the player while facing a configured ring center (or a fixed yaw) when outside the allowed ring.
/// Driven by Trigger type 6 (<see cref="TriggerLookCenterCamera"/>, triggerservice.cpp:451-492).
/// </summary>
public sealed class TargetLookCenterCamera
{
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
    float distance, yaw, pitch;           // m_50, m_68, m_6c
    readonly float nearest, farthest, zoomOutHeight, zoomInHeight;
    Vector3 lookPoint;                    // m_78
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

    public TargetLookCenterCamera(in LocalCameraSetting startSetting, in LocalCameraPrev prev,
        (float Final, float Now, float Update) loose)
    {
        // SetMode ends in the mode's vfunc_6(1) (camera.cpp:2186; @0x140a4c610 runs CTargetCameraMode's, targetcameramode.cpp:
        // 137-171) with m_f8 0: m_50 takes m_54, the farthest zoom, the shown camera takes the placed one on the first frame
        // (m_f0 0), and the loose starts at the client's constants. The yaw and the angle stay as CCameraMode::FUN_140afdaa0
        // copied them (cameramode.cpp:277-292).
        setting = startSetting;
        yaw = prev.Yaw;
        pitch = prev.Pitch > 0f ? prev.Pitch : 0.7853982f;
        nearest = prev.Nearest > 0f ? prev.Nearest : 150f;
        farthest = prev.Farthest > 0f ? prev.Farthest : 1000f;
        zoomOutHeight = prev.ZoomOutHeight;
        zoomInHeight = prev.ZoomInHeight;
        lookPoint = prev.Center;
        shown = prev.Shown;
        placed = prev.Placed;
        looseFinal = loose.Final > 0f ? loose.Final : (prev.LooseFinal > 0f ? prev.LooseFinal : 2f);
        looseNow = loose.Now > 0f ? loose.Now : (prev.LooseNow > 0f ? prev.LooseNow : 2f);
        looseUpdate = loose.Update > 0f ? loose.Update : (prev.LooseUpdate > 0f ? prev.LooseUpdate : 1f);
        distance = farthest;
    }

    public LocalCameraPrev AsPrev() => new()
    {
        Type = ModeId,
        Yaw = yaw,
        Pitch = pitch,
        Distance = distance,
        Setting = setting,
        Center = lookPoint,
        Shown = shown,
        Placed = placed,
        LooseFinal = looseFinal,
        LooseNow = looseNow,
        LooseUpdate = looseUpdate,
        Nearest = nearest,
        Farthest = farthest,
        ZoomOutHeight = zoomOutHeight,
        ZoomInHeight = zoomInHeight,
    };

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

    /// <summary>CTargetLookCenterCameraMode::vfunc_8 (@0x140a4c660) + FUN_140a4d5f0 (@0x140a4d5f0) + vfunc_39 (@0x140a4da10).</summary>
    public void Frame(float dt, Vector3? targetPos, uint nowMs)
    {
        if (targetPos is not { } tp) return;
        lookPoint = tp;
        float span = farthest - nearest;
        float heightOffset = span > 1e-4f
            ? zoomInHeight + (zoomOutHeight - zoomInHeight) * Math.Clamp((distance - nearest) / span, 0f, 1f)
            : zoomOutHeight;
        lookPoint.Z += heightOffset;

        UpdatePlaced(dt, nowMs);
        UpdateShown(dt, nowMs);
    }

    void UpdatePlaced(float dt, uint nowMs)
    {
        var dir = new Vector3(lookPoint.X - center.X, lookPoint.Y - center.Y, 0f);
        float len = dir.Length();
        if (len > 1e-6f) dir /= len; else dir = Vector3.Zero;

        prevYaw = yaw;
        if (hasCenter)
        {
            if (useFixedYaw) yaw = fixedYaw;
            else if (!IsInsideAllowedRing(lookPoint)) yaw = MathF.Atan2(dir.X, dir.Y);
        }
        WrapAngle(ref yaw);

        if (IsYawTransitionActive(nowMs) && dt > 0f && MathF.Abs(prevYaw - yaw) > 0.01f)
        {
            yaw = ShorterArcPositive(prevYaw, yaw)
                ? prevYaw + dt * YawTurnSpeed
                : prevYaw - dt * YawTurnSpeed;
            WrapAngle(ref yaw);
        }

        // FUN_1409f25a0 is sinf and FUN_1409f2310 cosf (their calls end at those imports): the eye stands on the far side of the
        // player from the center, so the camera looks over the player at the center
        var eye = new Vector3(
            distance * MathF.Sin(yaw) + lookPoint.X,
            distance * MathF.Cos(yaw) + lookPoint.Y,
            distance * MathF.Cos(pitch) + lookPoint.Z);
        var (rx, ry, rz) = CameraMath.Euler(eye.X, eye.Y, eye.Z, lookPoint.X, lookPoint.Y, lookPoint.Z);
        placed = new CameraPose(eye, new Vector3(rx, ry, rz));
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
