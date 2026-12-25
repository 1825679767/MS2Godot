namespace Ms2.Ui.Hud;

/// <summary>A line somebody writes in, whoever draws it: <see cref="NativeTextField"/> with a mouse, <see cref="Phone.PhoneTextLine"/> on a
/// phone.</summary>
public interface ITextLine
{
    string Text { get; }
    bool Focused { get; }
    /// <summary>Replaces the text from outside of the keys, the caret at its end.</summary>
    void SetText(string text);
    void Focus(bool on);
    event Action Changed;
    /// <summary>The line got the keyboard focus (true) or lost it.</summary>
    event Action<bool> FocusChanged;
}
