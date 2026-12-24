namespace Ms2.Ui;

/// <summary>
/// The state of one loading screen between UILoadingProgress::StartProgress (@uiloadingprogress.cpp:85) and the movie's
/// OnFadeInComplete (:201-209). One movie serves field after field (<see cref="FieldMoveCover"/>), so a stop, a fade and a fade's end
/// each belong to the start before them: a fade that still runs when the next move starts the screen again says nothing about the new
/// screen. In the client the lock is not tied to the movie at all: StartProgress sets the key handler's loading lock (:88), StopProgress
/// clears it first, whatever the movie does (:117), and every map change that starts the screen stops it once
/// (CUIService::FUN_141adb900 sets m_b120, uiservice.cpp:1317-1333; HideLoadingProgress asks it and clears it, :1373-1383).
/// </summary>
public sealed class LoadingScreenState
{
    int gen, fadeGen = -1;

    /// <summary>What a stop asks of the screen.</summary>
    public enum StopStep
    {
        /// <summary>The screen is stopping already.</summary>
        None,
        /// <summary>The screen is not up: there is no movie to fade, the lock is let go now.</summary>
        NotUp,
        /// <summary>The movie is told to stop without a fade.</summary>
        Now,
        /// <summary>The movie is told to fade once a frame was drawn (<see cref="FadeDue"/>).</summary>
        Fade,
    }

    /// <summary>Between the start and the end of its own stop.</summary>
    public bool Active { get; private set; }

    /// <summary>A stop was asked and its fade has not ended.</summary>
    public bool Stopping { get; private set; }

    /// <summary>StartProgress: a new screen; a stop or a fade of the one before it is over.</summary>
    public void Start()
    {
        gen++;
        fadeGen = -1;
        Active = true;
        Stopping = false;
    }

    /// <summary>StopProgress. <paramref name="ticket"/> names this stop for <see cref="FadeDue"/>.</summary>
    public StopStep Stop(bool fade, out int ticket)
    {
        ticket = gen;
        if (!Active) return StopStep.NotUp;
        if (Stopping && fade) return StopStep.None;
        Stopping = true;
        ticket = ++gen;
        fadeGen = fade ? -1 : gen;
        return fade ? StopStep.Fade : StopStep.Now;
    }

    /// <summary>The frame the fade waited for was drawn: true when the stop <paramref name="ticket"/> is still the last word, and the
    /// movie is told to fade now.</summary>
    public bool FadeDue(int ticket)
    {
        if (ticket != gen || !Active || !Stopping) return false;
        fadeGen = gen;
        return true;
    }

    /// <summary>A move starts under a screen that was asked to stop: a fade that has not begun is dropped, so it neither shows the field
    /// being left nor lets go of the lock the move just took. One that has begun runs out (<see cref="FadeEnded"/>).</summary>
    public void CancelStop()
    {
        if (!Active || !Stopping || fadeGen == gen) return;
        gen++;
        Stopping = false;
    }

    /// <summary>The movie's OnFadeInComplete: true when it ends this screen's own stop. False for a fade an earlier screen left running:
    /// the new screen stays up.</summary>
    public bool FadeEnded()
    {
        if (!Active || !Stopping || fadeGen != gen) return false;
        Active = false;
        Stopping = false;
        fadeGen = -1;
        return true;
    }
}
