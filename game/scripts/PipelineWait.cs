namespace Ms2Godot;

/// <summary>
/// A bounded wait on the engine's pipeline compiles (the rendering server's not-ready bit
/// <c>PathTracer.PipelineCompilation</c>, read once a frame): it goes on while a compile was seen and fewer than
/// <see cref="QuietFrames"/> frames in a row have had none, and never past <see cref="CapFrames"/> frames or
/// <see cref="CapMs"/>. Any draw can start a new specialization (animated materials, particles, the day cycle), so a
/// plain wait until idle could hold forever; a wait that saw no compile at all ends at once, so a load whose pipelines
/// all come from the cache waits for nothing. A wait made with <see cref="PipelineWait(int, double)"/> has its own caps
/// (setup's warm-up, which runs once behind a cover). Godot-free: tests drive it with made-up bits and clocks.
/// </summary>
public struct PipelineWait
{
    public const int QuietFrames = 10, CapFrames = 300;
    public const double CapMs = 5000;

    readonly int capFrames;
    readonly double capMs;
    int frames, idle, compiling;
    bool seen;

    /// <summary>A wait capped at <paramref name="capFrames"/> frames and <paramref name="capMs"/> instead of
    /// <see cref="CapFrames"/> and <see cref="CapMs"/>.</summary>
    public PipelineWait(int capFrames, double capMs)
    {
        this.capFrames = capFrames;
        this.capMs = capMs;
    }

    /// <summary>Frames read so far.</summary>
    public readonly int Frames => frames;

    /// <summary>Frames read with a compile in flight.</summary>
    public readonly int Compiling => compiling;

    /// <summary>A compile was seen.</summary>
    public readonly bool Seen => seen;

    /// <summary>The wait ended on its cap with compiles still coming.</summary>
    public bool Capped { readonly get; private set; }

    /// <summary>One frame's bit, <paramref name="elapsedMs"/> since the wait's first frame: true while the wait goes on.</summary>
    public bool Step(bool inFlight, double elapsedMs)
    {
        frames++;
        if (inFlight) { seen = true; idle = 0; compiling++; }
        else idle++;
        if (!seen || idle >= QuietFrames) return false;
        if (frames < (capFrames > 0 ? capFrames : CapFrames) && elapsedMs < (capMs > 0 ? capMs : CapMs)) return true;
        Capped = true;
        return false;
    }

    /// <summary><see cref="Step"/> for a wait started before its field's first draw (setup's warm-up starts at the load's
    /// end, and the compiles start with the frame after it): it also goes on until <see cref="QuietFrames"/> frames were
    /// read, so a frame without a compile cannot end it before the field has drawn.</summary>
    public bool StepFromFirstDraw(bool inFlight, double elapsedMs) => Step(inFlight, elapsedMs) || frames < QuietFrames;

    /// <summary>Starts the wait over with its own caps: for frames in which nothing is drawn (a minimized window), and so
    /// nothing compiles, which would otherwise read as idle.</summary>
    public void Restart() => this = new PipelineWait(capFrames, capMs);
}
