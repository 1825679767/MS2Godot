using System;

namespace Ms2.Formats.Options;

/// <summary>Speed preset for UI dialog open/close motion (<c>OpenCloseTween</c>).</summary>
public enum WindowAnimationMode
{
    /// <summary>Original client timing: 240 ms open (160 ms rise + 80 ms settle, 25 px travel) and 100 ms close.</summary>
    Classic = 0,
    /// <summary>Half duration and shorter travel: 120 ms open (80 ms + 40 ms, 12 px travel) and 50 ms close.</summary>
    Snappy = 1,
    /// <summary>No open/close tween: dialogs appear immediately and close/unload synchronously in 0 ms.</summary>
    Instant = 2,
}

/// <summary>
/// Configuration helpers for the <c>window_animation</c> experimental option (<see cref="ExperimentalOptionPage"/>).
/// </summary>
public static class WindowMotionOptions
{
    public const string Key = "window_animation";

    /// <summary>Dropdown labels in index order matching <see cref="WindowAnimationMode"/>.</summary>
    public static readonly string[] Labels =
    {
        "Classic (240 ms)",
        "Snappy (120 ms)",
        "Instant (0 ms)",
    };

    /// <summary>Duration multiplier applied to open/close tweens in <see cref="WindowAnimationMode.Snappy"/> mode.</summary>
    public const double SnappyDurationScale = 0.5;

    /// <summary>Vertical travel multiplier applied to <c>m_startOffsetY</c> in <see cref="WindowAnimationMode.Snappy"/> mode (25 -> 12 px).</summary>
    public const double SnappyStartOffsetScale = 12.0 / 25.0;

    /// <summary>Overshoot multiplier applied to <c>m_topOffsetY</c> in <see cref="WindowAnimationMode.Snappy"/> mode (7 -> 3.5 px).</summary>
    public const double SnappyTopOffsetScale = 0.5;

    public static WindowAnimationMode FromIndex(int index) => index switch
    {
        1 => WindowAnimationMode.Snappy,
        2 => WindowAnimationMode.Instant,
        _ => WindowAnimationMode.Classic,
    };

    public static string Name(WindowAnimationMode mode) => mode switch
    {
        WindowAnimationMode.Snappy => "snappy",
        WindowAnimationMode.Instant => "instant",
        _ => "classic",
    };

    public static WindowAnimationMode Parse(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return WindowAnimationMode.Classic; }
        switch (raw.Trim().ToLowerInvariant())
        {
            case "classic":
            case "0":
            case "default":
                known = true;
                return WindowAnimationMode.Classic;
            case "snappy":
            case "fast":
            case "1":
                known = true;
                return WindowAnimationMode.Snappy;
            case "instant":
            case "off":
            case "none":
            case "2":
                known = true;
                return WindowAnimationMode.Instant;
            default:
                known = false;
                return WindowAnimationMode.Classic;
        }
    }

    /// <summary>The Accessibility key that makes every window open and close at its end state.</summary>
    public const string ReduceMotionKey = "reduce_ui_motion";

    /// <summary>The window animation in use: Instant while Reduce UI motion is on, else the chosen preset (the
    /// preset itself stays stored, so turning Reduce UI motion off brings it back).</summary>
    public static WindowAnimationMode Effective(WindowAnimationMode chosen, bool reduceMotion) =>
        reduceMotion ? WindowAnimationMode.Instant : chosen;
}
