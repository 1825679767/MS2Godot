using System.Globalization;
using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>One frame of the input CToolCameraMode::vfunc_9 (@0x141853780, toolcameramode.cpp:180-227) reads: the keys W (DIK 0x11),
/// S (0x1f), A (0x1e) and D (0x20), the left shift (0x2a), the mouse buttons and the mouse's move and wheel since the last frame.</summary>
public struct ToolCameraInput
{
    public bool W, S, A, D, Shift, LeftButton, RightButton;
    public int MouseX, MouseY, Wheel;
    /// <summary>CInputKeyHandler::FUN_14116d7a0(0xb) (camera.cpp:1912-1914): the loading screen is up, a text field has the focus or the
    /// typing game is on (bits 1, 2 and 8 of the mask the other callers pass as 0xf, <c>Ms2.Ui.InputBlock</c>). CameraMgr::FUN_140aea7f0
    /// then skips vfunc_9, so the move axes stay what the last frame left; vfunc_8 still runs.</summary>
    public bool InputHeld;
}

/// <summary>The player model's world bound (NiAVObject::GetWorldBound after UpdateWorldBound): the radius and the centre's height, MS2 z.</summary>
public readonly record struct ToolCameraBound(float Radius, float CenterZ);

/// <summary>
/// The free camera (CToolCameraMode, camera mode 6, toolcameramode.cpp), in MS2 axes (z up) with the pose as the camera setting
/// carries it: a position and a rotation in degrees (CameraMath.FromEuler shows it). CameraMgr::SetPendingMode(6) switches to it
/// (camera.cpp:819-824) and the home menu's free camera option asks for that (uihomemenudialog.cpp:668-684).
/// <para>vfunc_6 (@0x141852d20, :67-82): the first time it runs with a target, the rotation is (90, the field's camera hangle, -60) and
/// the camera is framed on the target (vfunc_24). vfunc_24 (@0x141852ea0, :87-126) turns the pitch to -45 (0 when the minimap edit's
/// two flags are both set, which no home does), puts the eye 200 behind the target along the view axis (600 when n = 0), and with
/// n != 0 moves it back by the target's bound radius and up by the bound centre's height over the eye; without a bound (the
/// model's node is missing) the frame stays pending and every update frames again (:114-115, :133-135).</para>
/// <para>vfunc_9 (:180-227) sets the move axes: W (+1) and S (-1) on x, A (+1) and D (-1) on y; with no key on x a wheel notch is
/// +-15 (the wheel is the speed of a notch in one frame). vfunc_8 (:131-176): both buttons held move the eye's height by -2 times
/// the mouse's vertical move; the right button alone (no shift) turns y by -dx / 512 * 90 and z by -dy / 512 * 90 degrees; the move
/// axes move the eye at 1000 units a second along the rotation matrix's columns 0 (x) and 2 (y). The matrix is FromEulerAnglesXYZ of
/// the angles in radians with their plain sign (:98-104, :158-164), where the shown camera negates them (cameramode.cpp:339): with
/// the rotation's x = 90, which this mode never changes, column 0 is the view direction in both and column 2 is the shown camera's
/// right vector negated, so A moves to the left.</para>
/// <para>CToolCameraMode::vfunc_3 (@0x141853a40, :231-250): when <see cref="LimitToBounds"/> is set (m_90, field property 0xb
/// PhotoStudio present on the world), each position write tests WorldService::FUN_141bd36f0 (worldservice_1.cpp:7072-7083)
/// against <see cref="BoundsMin"/> and <see cref="BoundsMax"/> and reverts any axis outside the field bounds to the current
/// eye coordinate. vfunc_9 is skipped when input state 0xb
/// (FUN_14116d7a0(0xb), camera.cpp:1912-1915) is set: the mask is InputBlock's bits 1, 2 and 8 (loading screen, text field focus, typing
/// game), <see cref="ToolCameraInput.InputHeld"/>, and the last move axes then stay. vfunc_8's Shift read (:139, IsKeyDown(0x2a, false, 0))
/// is not behind that mask in the client, so Shift is read as pressed; the mouse delta the skipped vfunc_9 would also keep
/// (CameraMgr::FUN_140a38d90) is zero here, as a Godot text box keeps its focus after a click in the world. The owner's zoom flag (FUN_140af8140, property 0x2310d55e, a trigger camera setting) would turn W and S
/// into a zoom factor change; it is never set here.</para>
/// </summary>
public sealed class ToolCameraMode
{
    /// <summary>The camera mode id: CameraMgr::SetMode(6, 1).</summary>
    public const int ModeId = 6;
    /// <summary>:173 the eye's speed in units a second.</summary>
    public const float Speed = 1000f;
    /// <summary>:219-221 the move axis of one wheel notch.</summary>
    public const float WheelAxis = 15f;
    /// <summary>:154-155 the turn, in degrees, of a mouse move of 512 units.</summary>
    public const float TurnDegrees = 90f;
    /// <summary>:154-155 the mouse units of that turn.</summary>
    public const float TurnUnits = 512f;
    /// <summary>Minimum allowed Photo Mode camera radius (MS2 units / cm).</summary>
    public const float MinPhotoModeRadius = 100f;
    /// <summary>Small margin (1 cube width, 150 cm) above the retail normal follow camera's max zoom distance.</summary>
    public const float PhotoModeZoomMargin = 150f;
    /// <summary>Default client-side Photo Mode maximum distance (MS2 units / cm): retail standard field
    /// <see cref="FieldCamera.Distance"/> (1100) + <see cref="TargetCameraZoom.DefaultExtraDistance"/> (200) = 1300 cm
    /// max normal zoom, plus <see cref="PhotoModeZoomMargin"/> (150 cm) = 1450 cm.</summary>
    public const float DefaultPhotoModeRadius = 1100f + TargetCameraZoom.DefaultExtraDistance + PhotoModeZoomMargin;
    /// <summary>Hard upper cap (MS2 units / cm) on client-side Photo Mode camera radius.</summary>
    public const float MaxPhotoModeRadius = DefaultPhotoModeRadius;
    /// <summary>Player head height above feet (cm) used as the Photo Mode wall-collision sphere-cast origin
    /// (matches <see cref="FieldCamera.ZoomInHeightOffset"/> = 95 cm inside the 105 cm character capsule).</summary>
    public const float PhotoModeHeadHeight = 95f;
    /// <summary>Sphere-cast radius (cm) for client-side Photo Mode wall/geometry collision so the camera never clips
    /// through terrain, cubes, walls, closed doors, floors, or ceilings.</summary>
    public const float PhotoModeCollisionRadius = 20f;

    /// <summary>The camera setting's position (m_c), MS2 axes.</summary>
    public Vector3 Position;
    /// <summary>The camera setting's rotation (m_18), degrees.</summary>
    public Vector3 Rotation;
    /// <summary>When &gt; 0, clamps <see cref="Position"/> within this radius (MS2 units) of the target each frame
    /// (Photo Mode bound; 0 keeps housing / photo studio free camera unbounded).</summary>
    public float MaxRadius;
    /// <summary>m_90 (CToolCameraMode::vfunc_6, toolcameramode.cpp:82): true when the world carries field property 0xb
    /// (PhotoStudio), enabling the field bounds position limiter in vfunc_3 (:231-248).</summary>
    public bool LimitToBounds;
    /// <summary>WorldService m_boundsMin / m_boundsMax (worldservice_1.cpp:7072-7083), MS2 axes, used when
    /// <see cref="LimitToBounds"/> is true.</summary>
    public Vector3 BoundsMin, BoundsMax;
    /// <summary>m_78: the move axes, x along the view direction and y along the matrix's column 2.</summary>
    public Vector2 Move;
    /// <summary>m_84: the first framing was done.</summary>
    public bool Framed;
    /// <summary>m_88: vfunc_24 is not finished (the target's bound is missing) and runs again at the next update.</summary>
    public bool FramePending;
    /// <summary>m_8c: vfunc_24's n.</summary>
    public int FrameN;
    /// <summary>The minimap edit's m_914 and m_915 flags (WorldService::FUN_141bd3cd0 and FUN_141bd3d10), both false in play.</summary>
    public bool MinimapEditFlag, MinimapEditRotation;

    /// <summary>
    /// vfunc_6 (:67-82) when the mode is entered: the first time with a target, the rotation is (90, <paramref name="hAngle"/>, -60) and
    /// the camera is framed on the target with n = 1. <paramref name="pos"/> and <paramref name="rot"/> are what the mode took from the
    /// previous one (CCameraMode::vfunc_6) and stay when there is no target.
    /// </summary>
    public void Enter(Vector3 pos, Vector3 rot, Vector3? target, float hAngle, ToolCameraBound? bound)
    {
        Position = pos;
        Rotation = rot;
        if (Framed || target is not { } t) return;
        Framed = true;
        Rotation = new Vector3(90f, hAngle, -60f);
        Frame(t, 1, bound);
    }

    /// <summary>vfunc_24 (:89-135).</summary>
    public void Frame(Vector3 target, int n, ToolCameraBound? bound)
    {
        FrameN = n;
        FramePending = true;
        Rotation.Z = MinimapEditFlag && MinimapEditRotation ? 0f : -45f;
        Axis(Rotation, 0, out var forward);
        float back = n == 0 ? 600f : 200f;
        var pos = target - forward * back;
        SetPosition(ClampToRadius(pos, target, MaxRadius));
        if (bound is not { } b) return;
        float height = MathF.Max(b.CenterZ - pos.Z, 0f);
        if (n != 0) SetPosition(ClampToRadius(pos - forward * b.Radius + new Vector3(0, 0, height), target, MaxRadius));
        FramePending = false;
    }

    /// <summary>CToolCameraMode::vfunc_3 (@0x141853a40, toolcameramode.cpp:231-248) with WorldService::FUN_141bd36f0
    /// (@0x141bd36f0, worldservice_1.cpp:7072-7083): reverts any axis outside [min, max] (x, y) or above max (z) back to
    /// <paramref name="prev"/>. Zero allocation.</summary>
    public static Vector3 ClampToBounds(Vector3 prev, Vector3 next, Vector3 min, Vector3 max)
    {
        if (next.X < min.X || !(next.X <= max.X)) next.X = prev.X;
        if (next.Y < min.Y || !(next.Y <= max.Y)) next.Y = prev.Y;
        if (!(next.Z <= max.Z)) next.Z = prev.Z;
        return next;
    }

    void SetPosition(Vector3 next) =>
        Position = LimitToBounds ? ClampToBounds(Position, next, BoundsMin, BoundsMax) : next;

    /// <summary>Clamps a configured Photo Mode radius into [<see cref="MinPhotoModeRadius"/>, <see cref="MaxPhotoModeRadius"/>],
    /// rejecting non-finite values (NaN, Infinity) back to <see cref="DefaultPhotoModeRadius"/>.</summary>
    public static float ClampPhotoModeRadius(float radius) =>
        float.IsFinite(radius) ? Math.Clamp(radius, MinPhotoModeRadius, MaxPhotoModeRadius) : DefaultPhotoModeRadius;

    /// <summary>Parses a configured Photo Mode radius string into [<see cref="MinPhotoModeRadius"/>, <see cref="MaxPhotoModeRadius"/>],
    /// falling back to <see cref="DefaultPhotoModeRadius"/> for invalid, NaN, or infinite values.</summary>
    public static float ParsePhotoModeRadius(string value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && float.IsFinite(r)
            ? ClampPhotoModeRadius(r)
            : DefaultPhotoModeRadius;

    /// <summary>Maximum allowed client-side Photo Mode radius for a field whose normal follow camera zooms to
    /// <paramref name="fieldCameraDistance"/> + <paramref name="extraDistance"/>: tightens on indoor/close-camera
    /// fields and never exceeds <see cref="MaxPhotoModeRadius"/> (1450 cm).</summary>
    public static float PhotoModeMaxRadiusForField(float fieldCameraDistance, float extraDistance = TargetCameraZoom.DefaultExtraDistance)
    {
        float dist = float.IsFinite(fieldCameraDistance) && fieldCameraDistance > 0f ? fieldCameraDistance : 1100f;
        float extra = float.IsFinite(extraDistance) && extraDistance >= 0f ? extraDistance : TargetCameraZoom.DefaultExtraDistance;
        return ClampPhotoModeRadius(dist + extra + PhotoModeZoomMargin);
    }

    /// <summary>Effective client-side Photo Mode radius for a field: the configured radius clamped against both
    /// [<see cref="MinPhotoModeRadius"/>, <see cref="MaxPhotoModeRadius"/>] and the field's normal zoom limit.</summary>
    public static float EffectivePhotoModeRadius(float configuredRadius, float fieldCameraDistance, float extraDistance = TargetCameraZoom.DefaultExtraDistance) =>
        MathF.Min(ClampPhotoModeRadius(configuredRadius), PhotoModeMaxRadiusForField(fieldCameraDistance, extraDistance));

    /// <summary>Resolves a wall/geometry sphere-cast from <paramref name="headOrigin"/> to <paramref name="desiredPosition"/>
    /// with safe travel fraction <paramref name="safeFraction"/> in [0, 1] (1 = unobstructed). Stops the camera at the
    /// first hit so it cannot pass through terrain, cubes, walls, closed doors, floors, or ceilings. Zero allocation.</summary>
    public static Vector3 ResolveCollision(Vector3 headOrigin, Vector3 desiredPosition, float safeFraction)
    {
        if (!float.IsFinite(safeFraction) || safeFraction >= 1f) return desiredPosition;
        float f = Math.Clamp(safeFraction, 0f, 1f);
        return headOrigin + (desiredPosition - headOrigin) * f;
    }

    /// <summary>Clamps <paramref name="position"/> within a sphere of radius <paramref name="maxRadius"/> centered at
    /// <paramref name="origin"/> (no-op when <paramref name="maxRadius"/> &lt;= 0 or non-finite). Zero allocation.</summary>
    public static Vector3 ClampToRadius(Vector3 position, Vector3 origin, float maxRadius)
    {
        if (!float.IsFinite(maxRadius) || maxRadius <= 0f) return position;
        var delta = position - origin;
        float distSq = delta.LengthSquared();
        float limitSq = maxRadius * maxRadius;
        if (distSq <= limitSq || distSq <= 1e-12f) return position;
        return origin + delta * (maxRadius / MathF.Sqrt(distSq));
    }

    /// <summary>
    /// vfunc_9 and vfunc_8 of one frame (FUN_140aea7f0, camera.cpp:1913-1915, then :826): the move axes from the keys, the pending frame,
    /// the mouse turn or lift, and the move by <paramref name="dt"/> seconds.
    /// </summary>
    public void Update(float dt, Vector3 target, ToolCameraBound? bound, in ToolCameraInput input)
    {
        if (!input.InputHeld)                                      // camera.cpp:1912-1915: held input skips vfunc_9 and keeps m_78
        {
            var keys = Vector2.Zero;
            if (input.W) keys.X = 1f;
            else if (input.S) keys.X = -1f;
            if (input.A) keys.Y = 1f;
            else if (input.D) keys.Y = -1f;
            if (keys.X == 0f)                                      // IsNearlyEqual(m_78.x, 0)
            {
                if (input.Wheel > 0) keys.X = WheelAxis;
                else if (input.Wheel < 0) keys.X = -WheelAxis;
            }
            Move = keys;
        }
        var move = Move;
        if (FramePending) Frame(target, FrameN, bound);            // :133-135
        float dx = input.MouseX, dy = input.MouseY;
        if (input.LeftButton && input.RightButton)
            SetPosition(new Vector3(Position.X, Position.Y, Position.Z - dy * 2f));
        else if (!input.Shift && input.RightButton && (!MinimapEditFlag || MinimapEditRotation))
        {
            if (dx != 0f || dy != 0f)
            {
                Rotation.Y -= dx / TurnUnits * TurnDegrees;
                Rotation.Z -= dy / TurnUnits * TurnDegrees;
            }
        }
        if (move != Vector2.Zero)
        {
            Axis(Rotation, 0, out var right);
            Axis(Rotation, 2, out var forward);
            SetPosition(Position + (right * move.X + forward * move.Y) * Speed * dt);
        }
        if (MaxRadius > 0f) Position = ClampToRadius(Position, target, MaxRadius);
    }

    /// <summary>The unit column of Matrix3::FromEulerAnglesXYZ of the degrees as plain radians (the matrix is the right-handed
    /// Rx(-x) Ry(-y) Rz(-z), CameraMath.FromEuler's with every angle negated), column 0 or 2.</summary>
    static void Axis(Vector3 rotation, int column, out Vector3 axis)
    {
        const double k = 0.0174532924;
        double a = -rotation.X * k, b = -rotation.Y * k, c = -rotation.Z * k;
        double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b), cc = Math.Cos(c), sc = Math.Sin(c);
        axis = column == 0
            ? new Vector3((float)(cb * cc), (float)(sa * sb * cc + ca * sc), (float)(-ca * sb * cc + sa * sc))
            : new Vector3((float)sb, (float)(-sa * cb), (float)(ca * cb));
        float n = axis.Length();
        axis = n > 1e-6f ? axis / n : Vector3.Zero;                // NiPoint3::Unitize
    }
}
