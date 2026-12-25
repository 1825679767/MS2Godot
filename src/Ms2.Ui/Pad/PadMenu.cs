namespace Ms2.Ui.Pad;

/// <summary>One line of a list the pad opens over a window.</summary>
/// <param name="Do">What choosing it does; null for a line that only closes the list.</param>
/// <param name="Why">Why it cannot be chosen now; null: it can.</param>
public readonly record struct PadChoice(string Label, Action Do, string Why = null);

/// <summary>
/// The list the pad opens over a window: what can be done with an item, or a question with its answers. A question begins on its first
/// answer, which is the one that changes nothing. A list may open another one (the quick slots, a question) while it is answered.
/// </summary>
public sealed class PadMenu
{
    public readonly List<PadChoice> Lines = new();
    /// <summary>What the list is about: the item's name, or the question.</summary>
    public string Title { get => title; set => title = Plain(value); }
    string title = "";
    public int At { get; private set; }
    /// <summary>The lines shown at once, and the first of them.</summary>
    public const int Shown = 10;
    public int First { get; private set; }
    public bool Open { get; private set; }

    /// <summary>Begins a new list; it opens once it has a line (<see cref="Show"/>).</summary>
    public PadMenu Begin(string title)
    {
        Lines.Clear();
        (Title, At, First, Open) = (title, 0, 0, false);
        return this;
    }

    public PadMenu Add(string label, Action act, string why = null)
    {
        if (Plain(label) is { Length: > 0 } text) Lines.Add(new(text, act, why));
        return this;
    }

    /// <summary>A line is drawn as it is: the marks some of the game's own texts carry (a colour, a size) are left out.</summary>
    internal static string Plain(string text) => text == null || text.IndexOf('<') < 0 ? text ?? "" : Hud.ChatFileLogger.StripHtml(text);

    public bool Show() => Open = Lines.Count > 0;
    public void Close() { Open = false; Lines.Clear(); }

    /// <summary>A question: it stands on the answer that changes nothing.</summary>
    public void Ask(string question, string no, string yes, Action act) => Begin(question).Add(no, null).Add(yes, act).Show();

    /// <summary>One line up or down, round at the ends.</summary>
    public void Move(int by)
    {
        if (Lines.Count == 0) return;
        At = ((At + by) % Lines.Count + Lines.Count) % Lines.Count;
        First = Math.Clamp(First, Math.Max(0, At - Shown + 1), At);
    }

    /// <summary>Chooses the line: the list is closed first, so that what it does may open the next one. False for a line that is off.</summary>
    public bool Choose()
    {
        if (!Open || At >= Lines.Count || Lines[At] is not { Why: null } line) return false;
        Close();
        line.Do?.Invoke();
        return true;
    }
}
