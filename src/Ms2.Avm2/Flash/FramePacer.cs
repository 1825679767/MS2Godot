using System;

namespace Ms2.Avm2.Flash;

/// <summary>How many movie frames a game frame plays: the time since the last one over the movie's frame time, the rest carried.</summary>
public struct FramePacer
{
    /// <summary>The most movie frames one game frame runs. The time over it is dropped, so a slow frame is not made slower by
    /// the catch-up. The client runs them all: one frame, then the rest of the time with the rest of the frames as its
    /// catch-up count (gfxmovie.cpp:164-185). So a movie keeps its speed down to a game frame rate of a quarter of its own
    /// (15 for a movie at 60) and is slower than the client's below that.</summary>
    public const int MaxFrames = 4;

    double time;

    public int Take(double seconds, double frameRate)
    {
        time += seconds;
        double step = 1.0 / Math.Max(1, frameRate);
        int n = 0;
        while (time >= step && n < MaxFrames) { time -= step; n++; }
        if (time > step) time = 0;
        return n;
    }
}
