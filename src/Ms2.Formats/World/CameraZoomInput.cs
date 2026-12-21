namespace Ms2.Formats.World;

/// <summary>
/// The zoom axis the target and home camera modes read each frame (CTargetCameraMode::vfunc_9 targetcameramode.cpp:322-325,
/// CHomeCameraMode::vfunc_9 homecameramode.cpp:321-324): action 300008 held is +1 (zoom in), else 300009 held is -1, else 0.
/// The wheel is one of the keys bound to those actions, so a wheel notch and a held key arrive as the same axis; zoom in wins.
/// </summary>
public static class CameraZoomInput
{
    /// <summary>The key table's zoom in action (300008) and zoom out action (300009).</summary>
    public const long ZoomInAction = 300008, ZoomOutAction = 300009;

    /// <summary>The axis from the wheel's notch this frame (+1 in, -1 out, 0 none) and the held actions.</summary>
    public static int Axis(int wheel, bool zoomInHeld, bool zoomOutHeld)
        => wheel > 0 || zoomInHeld ? 1 : wheel < 0 || zoomOutHeld ? -1 : 0;

    /// <summary>The frame's wheel notches (+ in, - out) from the wheel's axis this frame (<paramref name="wheel"/>, as for
    /// <see cref="Axis"/>) and the notches counted in and out: the in notches when the wheel reads as zoom in, else the
    /// out notches; 0 when a held zoom in key wins over a wheel turned out (the axis then zooms in as the client's does).
    /// Each notch pushes the zoom on its own (<see cref="HomeCameraMode.WheelImpulse"/>).</summary>
    public static int Notches(int wheel, int notchesIn, int notchesOut, bool zoomInHeld = false)
        => wheel > 0 ? Math.Max(notchesIn, 1) : wheel < 0 && !zoomInHeld ? -Math.Max(notchesOut, 1) : 0;

    /// <summary>The frame's zoom push: the wheel's notches (<see cref="HomeCameraMode.WheelImpulse"/>) times
    /// <paramref name="wheelScale"/>, else the held axis (<see cref="HomeCameraMode.ZoomImpulse"/>) times
    /// <paramref name="heldScale"/>. The scales are the camera sensitivity options' (<see cref="Options.CameraSensitivity"/>);
    /// at 1 this is the plain push.</summary>
    public static float Push(int zoom, int wheel, float dt, float wheelScale = 1f, float heldScale = 1f)
        => wheel != 0 ? HomeCameraMode.WheelImpulse(wheel) * wheelScale : HomeCameraMode.ZoomImpulse(zoom, dt) * heldScale;
}
