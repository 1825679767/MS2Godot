using System;

namespace Ms2.Ui;

/// <summary>
/// Inline OS IME composition (preedit) buffer and candidate-window caret rectangle helper for Scaleform input fields
/// (IMEManager::HandleFocus, sfr_as3_20.cpp:395-446; GFxManager::GetImeCompositionString / UpdateJapaneseImeComposition,
/// gfxmanager.cpp:582-613).
/// <para>Keeps the uncommitted preedit string separate from <see cref="Ms2.Avm2.Flash.AsTextField.Text"/> so ActionScript
/// observes only committed text while <c>FieldText</c> / <c>FieldNode</c> and <c>TextCaret</c> display the inline preedit,
/// underline its span and active clause, and place the OS candidate window under the caret.</para>
/// Zero allocations when inactive.
/// </summary>
public sealed class ImeComposition
{
    public string Text { get; private set; } = "";
    public int SelectionStart { get; private set; }
    public int SelectionLength { get; private set; }
    public int Version { get; private set; }

    /// <summary>True while an uncommitted OS IME composition string is active.</summary>
    public bool Active => Text.Length > 0;

    /// <summary>Applies an OS IME update (<c>DisplayServer.ImeGetText</c> / <c>ImeGetSelection</c>). Returns true when the
    /// state changed; allocates nothing on a no-op update.</summary>
    public bool Update(string text, int selectionStart, int selectionLength)
    {
        text ??= "";
        int start = Math.Clamp(selectionStart, 0, text.Length);
        int len = Math.Clamp(selectionLength, 0, text.Length - start);
        if (Text == text && SelectionStart == start && SelectionLength == len) return false;
        Text = text;
        SelectionStart = start;
        SelectionLength = len;
        Version++;
        return true;
    }

    /// <summary>Clears any active composition (focus change, window focus loss, commit, or cancel).</summary>
    public bool Clear() => Update("", 0, 0);

    /// <summary>Frames after <see cref="Finish"/> in which the system's own commit of the same text is not typed again.</summary>
    public const int FinishFrames = 10;

    string finished;
    int finishedAt, finishedFrames;

    /// <summary>
    /// Takes the composition out to be typed now (a button that sends the line was pressed): returns its text and clears it.
    /// The system is then told to drop its composition; some input methods commit it instead (IBus on a lost focus), and the
    /// characters of that commit are the ones <see cref="Repeats"/> takes.
    /// </summary>
    public string Finish()
    {
        string text = Text;
        (finished, finishedAt, finishedFrames) = (text.Length > 0 ? text : null, 0, FinishFrames);
        Clear();
        return text;
    }

    /// <summary>True for a character the system commits that <see cref="Finish"/> already gave out; it is not typed.</summary>
    public bool Repeats(char c)
    {
        if (finished == null) return false;
        if (finished[finishedAt] != c) { finished = null; return false; }
        if (++finishedAt == finished.Length) finished = null;
        return true;
    }

    /// <summary>Once a frame.</summary>
    public void Tick() { if (finished != null && --finishedFrames <= 0) finished = null; }

    /// <summary>
    /// Builds the displayed string with the active preedit inserted over [<paramref name="selBegin"/>, <paramref name="selEnd"/>)
    /// of <paramref name="committed"/>, plus the composition underline span, active clause span, and visual caret index.
    /// When inactive, returns <paramref name="committed"/> directly with zero allocations.
    /// </summary>
    public string Compose(string committed, int selBegin, int selEnd,
        out int compStart, out int compEnd, out int caretPos, out int clauseStart, out int clauseEnd)
    {
        committed ??= "";
        if (Text.Length == 0)
        {
            compStart = compEnd = clauseStart = clauseEnd = 0;
            caretPos = Math.Clamp(selEnd, 0, committed.Length);
            return committed;
        }
        int from = Math.Clamp(Math.Min(selBegin, selEnd), 0, committed.Length);
        int to = Math.Clamp(Math.Max(selBegin, selEnd), 0, committed.Length);
        compStart = from;
        compEnd = from + Text.Length;
        clauseStart = from + SelectionStart;
        clauseEnd = clauseStart + SelectionLength;
        caretPos = clauseEnd;
        if (from == 0 && to == committed.Length) return Text;
        return string.Concat(committed.AsSpan(0, from), Text.AsSpan(), committed.AsSpan(to));
    }

    /// <summary>
    /// Clamps a viewport-space caret rectangle into the window bounds [0..winW, 0..winH] for
    /// <c>DisplayServer.WindowSetImePosition</c> (at <c>(X, Y + H)</c>) and <c>DisplayServer.WindowSetImeRect</c>.
    /// </summary>
    public static (int X, int Y, int W, int H) ClampImeRect(float x, float y, float w, float h, int winW, int winH)
    {
        int maxW = Math.Max(1, winW);
        int maxH = Math.Max(1, winH);
        int rw = Math.Clamp((int)MathF.Ceiling(MathF.Max(1f, w)), 1, maxW);
        int rh = Math.Clamp((int)MathF.Ceiling(MathF.Max(1f, h)), 1, maxH);
        int rx = Math.Clamp((int)MathF.Round(x), 0, Math.Max(0, maxW - rw));
        int ry = Math.Clamp((int)MathF.Round(y), 0, Math.Max(0, maxH - rh));
        return (rx, ry, rw, rh);
    }
}
