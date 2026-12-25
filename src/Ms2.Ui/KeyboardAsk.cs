namespace Ms2.Ui;

/// <summary>Where the last press was, seen from the field that has the focus now; None when there was none lately.</summary>
public enum FieldPress { None, On, Beside }

/// <summary>
/// Whether the field with the focus gets a phone's keyboard. Not in the original client, which has no on-screen keyboard. Many windows
/// give a field the focus as they open, and a keyboard over half the screen would hide what the player opened. So a field is quiet
/// until the player taps it. It needs no tap when the window is there to type one text or a pad is in use, nor when the focus came from
/// a field that had the keyboard, as Tab and Enter move it.
/// </summary>
public sealed class KeyboardAsk
{
    /// <summary>The focus may be nowhere for this time on its way from one field to the next, and for these frames where they are long. Later it
    /// is another window's, which gave its field the focus itself.</summary>
    public const int CarryMs = 100, CarryFrames = 3;
    /// <summary>Frames after Enter in which the window can close, move the focus or empty the field.</summary>
    public const int EnterFrames = 10;

    /// <summary>A press counts for these frames, and for this time where the frames are short.</summary>
    public const int PressFrames = 12, PressMs = 250;
    /// <summary>A movie reads the mouse every 50 ms, and a large window has a finger's press a frame after the finger. The keyboard moves the
    /// picture, so before that the press would land beside the field, which then loses the focus.</summary>
    public const int TakenFrames = 3, TakenMs = 80;

    object field;
    bool asked;
    int away, entered;
    ulong left;

    /// <summary>Once a frame before anything is asked about <paramref name="focused"/>, the field with the focus or null: forgets the last one
    /// when the focus was nowhere for too long. <paramref name="ms"/>: the time now.</summary>
    public void Look(object focused, ulong ms)
    {
        if (focused == null && field != null && ++away == 1) left = ms;
        // the first frame it has the focus again counts to the time without
        if (away > CarryFrames && ms - left > CarryMs) Clear();
        if (focused != null) away = 0;
    }

    /// <summary>After <see cref="Look"/>: the focus is nowhere, but may be on its way to the next field. The keyboard stays for it: one sent away and
    /// asked for again needs most of a second on a phone, and a large window takes that for the player's own closing.</summary>
    public bool Carries => asked && away > 0;

    /// <summary>Whether <paramref name="focused"/> has just got the focus: <see cref="Tick"/> reads its "opens" for such a field only.</summary>
    public bool IsNew(object focused) => focused != null && !ReferenceEquals(focused, field);

    /// <summary>What a press of this age says about <paramref name="focused"/>, <paramref name="where"/> as its place says. For a field
    /// that had the focus before it, a press counts when the window has taken it; one that got the focus has it from the press.</summary>
    public FieldPress Press(object focused, FieldPress where, ulong frames, ulong ms) =>
        frames > PressFrames && ms > PressMs ? FieldPress.None
        : where == FieldPress.On && !IsNew(focused) && (frames < TakenFrames || ms < TakenMs) ? FieldPress.None : where;

    /// <summary>Once a frame after <see cref="Look"/>: the field that has the keyboard now, or null. <paramref name="opens"/>: this one needs no tap.</summary>
    public object Tick(object focused, FieldPress press, bool opens)
    {
        if (focused == null) return null;
        if (IsNew(focused))
        {
            asked = opens || press == FieldPress.On || asked && press == FieldPress.None;
            (field, entered) = (focused, 0);
        }
        else if (press == FieldPress.On) (asked, entered) = (true, 0);
        else if (entered > 0 && --entered == 0) asked = false;
        return asked ? focused : null;
    }

    /// <summary>Enter in a line whose keyboard is up. The device ends its entry with it, so a field that keeps the focus and is not
    /// shown the keyboard again (<see cref="Shown"/>) is quiet after <see cref="EnterFrames"/>.</summary>
    public void Enter() { if (asked) entered = EnterFrames; }

    /// <summary>The keyboard was shown: its entry begins anew.</summary>
    public void Shown() => entered = 0;

    /// <summary>The field stays quiet although it was asked for: the player types on real keys.</summary>
    public void Quiet() => (asked, entered) = (false, 0);

    public void Clear() => (field, asked, away, entered) = (null, false, 0, 0);
}
