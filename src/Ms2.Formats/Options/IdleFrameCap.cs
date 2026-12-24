using System;

namespace Ms2.Formats.Options;

/// <summary>
/// The idle frame cap (ours): after some minutes without any input, and with nothing going on, the game draws
/// <see cref="Fps"/> frames a second until the next input. Only the drawing slows down: a frame that takes longer moves the
/// world by the time that passed, and the server and the timers count on their own clocks.
/// </summary>
public sealed class IdleFrameCap
{
    public const string Key = "idle_frame_cap";

    /// <summary>The cap while idle. 15 keeps a frame at the 1/15 s the camera and movement steps allow at most and within the
    /// engine's eight physics steps per frame, so nothing falls behind.</summary>
    public const int Fps = 15;

    /// <summary>The choices in minutes; 0 is off.</summary>
    public static readonly int[] Minutes = { 0, 5, 10 };
    public static readonly string[] Labels = { "Off", "5 minutes", "10 minutes" };

    /// <summary>A stored text ("off" or minutes); an unknown one is off.</summary>
    public static int Parse(string text, out bool known)
    {
        known = true;
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s) || s.Equals("off", StringComparison.OrdinalIgnoreCase)) return 0;
        if (int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int m)
            && Array.IndexOf(Minutes, m) >= 0) return m;
        known = false;
        return 0;
    }

    long lastActive;
    /// <summary>Whether the low cap is in force.</summary>
    public bool Idle { get; private set; }

    public IdleFrameCap(long nowMs) => lastActive = nowMs;

    /// <summary>An input or anything else that counts as playing: the wait starts over. True when the cap was in force and
    /// has to come off now.</summary>
    public bool Wake(long nowMs)
    {
        lastActive = nowMs;
        if (!Idle) return false;
        Idle = false;
        return true;
    }

    /// <summary>The regular look: <paramref name="busy"/> is everything that must run at full rate although nobody touches
    /// anything. True when <see cref="Idle"/> changed.</summary>
    public bool Check(long nowMs, int minutes, bool busy)
    {
        if (busy || minutes <= 0) return Wake(nowMs);
        if (Idle || nowMs - lastActive < minutes * 60_000L) return false;
        Idle = true;
        return true;
    }

    /// <summary>The player who gets further than this from where they last counted as moving (a ride, a moving platform) moves.</summary>
    public const double MovedMetres = 0.5;
    double placeX, placeY, placeZ;

    /// <summary>Whether the player moved. The place stays the same until they are <see cref="MovedMetres"/> away from it, so a
    /// slow ride counts too, only not at every look.</summary>
    public bool Moved(double x, double y, double z)
    {
        double dx = x - placeX, dy = y - placeY, dz = z - placeZ;
        if (dx * dx + dy * dy + dz * dz <= MovedMetres * MovedMetres) return false;
        (placeX, placeY, placeZ) = (x, y, z);
        return true;
    }
}
