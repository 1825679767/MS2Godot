using System;

namespace Ms2.Ui.Touch;

/// <summary>Port extension, not in the client: how strong the compact layout's skills show. They are whole in a fight, at a hit, with
/// little health and under a finger, and go faint a while after it; what they do does not change with it.</summary>
public sealed class TouchFade
{
    /// <summary>How long they stay whole after the fight, how long the fading takes, and how strong they are then.</summary>
    public const double WaitMs = 3000, FadeMs = 500;
    public const float Least = .28f;

    double quiet;
    long health;

    public float Alpha { get; private set; } = 1f;

    /// <param name="wanted">The option is on.</param>
    /// <param name="busy">A fight, a hit, little health, or a finger on them.</param>
    /// <returns><see cref="Alpha"/> from now on.</returns>
    public float Tick(double seconds, bool wanted, bool busy)
    {
        quiet = busy || !wanted ? 0 : Math.Min(quiet + seconds * 1000, WaitMs + FadeMs);
        return Alpha = quiet <= WaitMs ? 1f : 1f - (1f - Least) * (float)((quiet - WaitMs) / FadeMs);
    }

    /// <summary>Whether the player's health fell since the last call: the server's battle stance may come after the first hit, and
    /// does not come at all with a fall or a burning floor.</summary>
    public bool Hit(long now)
    {
        bool fell = now < health;
        health = now;
        return fell;
    }
}
