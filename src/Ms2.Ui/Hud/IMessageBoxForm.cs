namespace Ms2.Ui.Hud;

/// <summary>What the player did in a box that waits for its answer: every line that was typed into, the two check boxes (null for one
/// that is not there), the chosen row (-1 for a box without a list) and the error that is written in it.</summary>
public readonly record struct BoxState(string[] Texts, bool?[] Checks, int Row, string Error);

/// <summary>
/// What draws the message boxes for <see cref="MessageBoxController"/>: the original movie (<see cref="MessageBoxMovieForm"/>) or the
/// engine's own window. The controller keeps the queue, the keys and what an answer does; a form shows one box, says what was
/// pressed through the controller's callbacks (OnClick, OnChangeTime, OnPopupTimerComplete, onHyperLinkClick, OnEndClose) and is
/// asked for what stands in the box. A box is an opaque object of its form: the one a click hands over.
/// </summary>
public interface IMessageBoxForm
{
    /// <summary>The form draws this box; one that does not leaves it to the movie.</summary>
    bool Takes(MessageBoxData box);
    /// <summary>The box opens; <paramref name="fields"/> is what <see cref="MessageBoxData.FillObj"/> made of it.</summary>
    void Open(MessageBoxData box, Dictionary<string, object> fields, bool keyHints);
    /// <summary>The box with this number closes: with its closing movement for the result 0, else at once. Returns the closed box,
    /// null when it was not there.</summary>
    object Close(long id, int result);
    /// <summary>Every box closes with an answer.</summary>
    void CloseAll(int result);
    /// <summary>Boxes that still move out are gone.</summary>
    void EndClosing();
    void SetVisible(bool visible);
    void SetMessage(string text);
    void SetError(string text);
    /// <summary>One of onEnterKey, onEscapeKey, onUpKey, onDownKey, onLeftKey, onRightKey, onTabKey.</summary>
    void Key(string method);

    /// <summary>The shown box, null for none.</summary>
    object Current { get; }
    (double X, double Y) PlaceOf(object box);
    double AlphaOf(object box);
    /// <summary>What was typed, null for a box without an input.</summary>
    string InputText(object box);
    void SetInputText(object box, string text);
    /// <summary>Whether check box 0 or 1 is checked, null for a box without it.</summary>
    bool? Checked(object box, int n);
    /// <summary>The chosen row of the list with this name, "" for none and null for a box without the list.</summary>
    string Choice(object box, string list);

    BoxState StateOf(object box);
    /// <summary>Puts a state into the same box, opened anew.</summary>
    void Restore(object box, BoxState state);
}
