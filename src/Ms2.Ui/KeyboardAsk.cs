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
    /// <summary>Frames the focus may be nowhere on its way from one field to the next.</summary>
    public const int CarryFrames = 6;
    /// <summary>Frames after Enter in which the window can close, move the focus or empty the field.</summary>
    public const int EnterFrames = 10;

    object field;
    bool asked;
    int away, entered;

    /// <summary>Whether <paramref name="focused"/> has just got the focus: <see cref="Tick"/> reads its "opens" for such a field only.</summary>
    public bool IsNew(object focused) => focused != null && !ReferenceEquals(focused, field);

    /// <summary>Once a frame: the field that has the keyboard now, or null. <paramref name="opens"/>: this one needs no tap.</summary>
    public object Tick(object focused, FieldPress press, bool opens)
    {
        if (focused == null)
        {
            if (field != null && ++away > CarryFrames) Clear();
            return null;
        }
        away = 0;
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
