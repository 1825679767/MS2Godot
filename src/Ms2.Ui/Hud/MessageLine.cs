namespace Ms2.Ui.Hud;

/// <summary>
/// The line of news over the main bar (ours): a text with its mark comes in from below, stands, and goes out upwards while the next
/// one comes in. One run of the clip (<see cref="First"/> to <see cref="Last"/>) does both, so a text takes two runs. One text can
/// wait while a run lasts; a later one takes its place. All measured on the running bar.
/// </summary>
public sealed class MessageLine
{
    /// <summary>The frames of a run; the clip stands at 0 with nothing to show.</summary>
    public const int First = 1, Last = 73;

    /// <summary>A text and the kind of its mark; nothing with an empty text.</summary>
    public readonly record struct Line(string Text, string Kind)
    {
        public bool Empty => string.IsNullOrEmpty(Text);
    }

    readonly Reel reel = new();
    Line waiting;

    /// <summary>The line that comes in, and the one that goes out.</summary>
    public Line Coming { get; private set; }
    public Line Going { get; private set; }
    public int Frame => reel.Frame;
    public bool Running { get; private set; }

    public void Show(string text, string kind)
    {
        waiting = new(text, kind);
        if (!Running) Run();
    }

    void Run()
    {
        (Going, Coming, waiting) = (Coming, waiting, default);
        Running = !(Going.Empty && Coming.Empty);
        if (Running) reel.Play(First, Last); else reel.Stop(0);
    }

    /// <summary>What a <see cref="Step"/> changed.</summary>
    [Flags]
    public enum Change { None = 0, Frame = 1, Lines = 2 }

    /// <summary>Lets <paramref name="ms"/> pass. The next run begins in the frame after the last one's end.</summary>
    public Change Step(double ms)
    {
        if (!Running) return Change.None;
        if (reel.Moving) return reel.Step(ms) ? Change.Frame : Change.None;
        Run();
        return Change.Frame | Change.Lines;
    }
}
