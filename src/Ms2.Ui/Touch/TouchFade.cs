using System;

namespace Ms2.Ui.Touch;

/// <summary>Port extension, not in the client: how strong the compact layout's skills show. They are whole in a fight and under a
/// finger, and go faint a while after it; what they do does not change with it.</summary>
public sealed class TouchFade
{
    /// <summary>How long they stay whole after the fight, how long the fading takes, and how strong they are then.</summary>
    public const double WaitMs = 3000, FadeMs = 500;
    public const float Least = .28f;

    double quiet;

    public float Alpha { get; private set; } = 1f;

    /// <param name="wanted">The option is on.</param>
    /// <param name="busy">A fight, or a finger on them.</param>
    /// <returns>Whether <see cref="Alpha"/> changed.</returns>
    public bool Tick(double seconds, bool wanted, bool busy)
    {
        quiet = busy || !wanted ? 0 : Math.Min(quiet + seconds * 1000, WaitMs + FadeMs);
        float now = quiet <= WaitMs ? 1f : 1f - (1f - Least) * (float)((quiet - WaitMs) / FadeMs);
        if (now == Alpha) return false;
        Alpha = now;
        return true;
    }
}
