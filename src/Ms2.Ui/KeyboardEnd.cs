namespace Ms2.Ui;

/// <summary>
/// When a text field loses the focus because the player closed the system's keyboard, so that the next tap on it opens the keyboard
/// again. Not in the original client, which has no on-screen keyboard. The keyboard also goes and comes when the field changes, so it
/// has to stay away for a while, and only the field it was up for ends: one that was pressed since is waiting for its own keyboard.
/// </summary>
public sealed class KeyboardEnd
{
    /// <summary>The time the keyboard is down before its field loses the focus.</summary>
    public const double Seconds = 0.3;

    object field;
    int version;
    double gone;

    /// <summary>Once a frame. <paramref name="focused"/> is the field with the focus or null, <paramref name="version"/> changes when it
    /// asks for the keyboard again, <paramref name="up"/> says that a keyboard is there. True when the field has to lose the focus.</summary>
    public bool Tick(object focused, int version, bool up, double delta)
    {
        if (up)
        {
            (field, this.version, gone) = (focused, version, 0);
            return false;
        }
        if (field == null) return false;
        bool waits = ReferenceEquals(focused, field) && version == this.version;
        if (waits && (gone += delta) < Seconds) return false;
        field = null;
        return waits;
    }
}
