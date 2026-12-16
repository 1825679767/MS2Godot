namespace Ms2.Formats.World;

/// <summary>
/// Pure geometry and idle-motion math for the 3D MS2 logo cube over the startup loading backdrop.
/// Aligns an orthographic true-isometric unit cube (yaw 45 deg, pitch -35.264 deg) to the exact painted
/// cube in the 1024x576 cover art (center (307.25, 248), vertical edge 167.70/576 of cover height) across any
/// viewport aspect ratio rendered with KeepAspectCovered.
/// </summary>
public static class StartupCubePose
{
    public const double RefWidth = 1024.0;
    public const double RefHeight = 576.0;
    public const double CoverAspect = RefWidth / RefHeight;

    /// <summary>Cube center in normalized cover coordinates: (307.25/1024, 248/576), inside the 4:3 safe area.</summary>
    public const double CenterU = 307.25 / RefWidth;
    public const double CenterV = 248.0 / RefHeight;

    /// <summary>Cube vertical edge as a fraction of the displayed cover height: 167.70/576 (215 * 0.78 / 576).</summary>
    public const double EdgeOverHeight = 167.70 / RefHeight;

    /// <summary>True isometric camera angles (yaw +45 deg, pitch -atan(1/sqrt(2)) = -35.2644 deg).</summary>
    public static readonly double IsoYawRadians = Math.PI / 4.0;
    public static readonly double IsoPitchRadians = -Math.Atan(1.0 / Math.Sqrt(2.0));

    /// <summary>Projected vertical edge length of a unit cube under true isometric orthographic projection: sqrt(2/3).</summary>
    public static readonly double IsoEdgeProjected = Math.Sqrt(2.0 / 3.0);

    /// <summary>Square SubViewport box height as a fraction of displayed cover height (headroom for bob + sway).</summary>
    public const double BoxOverHeight = 0.76;

    /// <summary>Orthographic camera vertical span so a unit cube's projected edge equals EdgeOverHeight * dispH.</summary>
    public static readonly double OrthoSize = BoxOverHeight * IsoEdgeProjected / EdgeOverHeight;

    /// <summary>Idle motion parameters: gentle bob + +-14 deg yaw sway returning smoothly through rest pose.</summary>
    public const double SwayPeriodSeconds = 7.0;
    public const double BobPeriodSeconds = 3.5;
    public const double EaseInSeconds = 0.6;
    public const double MaxYawRadians = 14.0 * Math.PI / 180.0;
    public const double MaxPitchRadians = 2.2 * Math.PI / 180.0;
    public const double MaxBobUnits = 0.055;

    public readonly record struct BoxRect(float X, float Y, float Size);
    public readonly record struct MotionSample(float YawDeltaRadians, float PitchDeltaRadians, float BobY);

    /// <summary>
    /// Computes the square overlay box in viewport logical coordinates matching a KeepAspectCovered
    /// 16:9 cover image filling <paramref name="viewportWidth"/> x <paramref name="viewportHeight"/>.
    /// </summary>
    public static BoxRect ComputeBox(double viewportWidth, double viewportHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0)
            return new BoxRect(0f, 0f, 0f);

        double scale = Math.Max(viewportWidth / RefWidth, viewportHeight / RefHeight);
        double dispW = RefWidth * scale;
        double dispH = RefHeight * scale;
        double originX = (viewportWidth - dispW) * 0.5;
        double originY = (viewportHeight - dispH) * 0.5;

        double centerX = originX + CenterU * dispW;
        double centerY = originY + CenterV * dispH;
        double boxSize = BoxOverHeight * dispH;

        return new BoxRect((float)(centerX - boxSize * 0.5), (float)(centerY - boxSize * 0.5), (float)boxSize);
    }

    /// <summary>
    /// Samples the gentle idle motion at <paramref name="timeSeconds"/>. At t &lt;= 0 returns exact rest pose (0, 0, 0)
    /// so the splash -> loading hand-off has no jump. Allocates nothing.
    /// </summary>
    public static MotionSample SampleMotion(double timeSeconds)
    {
        if (timeSeconds <= 0.0)
            return default;

        double u = Math.Clamp(timeSeconds / EaseInSeconds, 0.0, 1.0);
        double ramp = u * u * (3.0 - 2.0 * u);

        double swayPhase = 2.0 * Math.PI * timeSeconds / SwayPeriodSeconds;
        double bobPhase = 2.0 * Math.PI * timeSeconds / BobPeriodSeconds;

        float yaw = (float)(Math.Sin(swayPhase) * MaxYawRadians * ramp);
        float pitch = (float)(Math.Sin(bobPhase) * MaxPitchRadians * ramp);
        float bob = (float)(Math.Sin(bobPhase) * MaxBobUnits * ramp);
        return new MotionSample(yaw, pitch, bob);
    }
}
