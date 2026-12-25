using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// The window's IME, switched with the movies' focus as IMEManager::HandleFocus does (@0x142543f90,
/// sfr_as3_20.cpp:395: EnableIME when the new focus is a text field). Godot's window IME is also where its X11 display
/// server composes dead keys (a circumflex or an accent key, then a space or a vowel): while it is off the dead key
/// comes as a key without a character and the composed one never comes. In the client Windows composes them for every
/// focused field (WM_DEADCHAR, then the composed WM_CHAR into the Scaleform field), with the IME on or off. HandleFocus
/// enables the IME only for a field the IME may write into (TextField::IsIMEEnabled, gfx_textfield.h:275: not
/// IME-disabled, not read-only, not a password field), so here the window's IME is on while such a field has the focus
/// (<see cref="WantsIme"/>); a password field still takes the keys (<see cref="TakesText"/>).
/// On X11 the engine's IME takes the keys through a child window that holds the input focus; the engine gives the focus
/// back to the main window on a mouse press and once shortly after it first maps that child, so the window is asked
/// again after a switch on and after each mouse press (asking while it holds the focus changes nothing).
/// STILL-OPEN: with the window's IME off a password or IME-disabled field gets no dead-key composition on X11 (the
/// client's Windows composes it with the IME off). Godot's X11 display server (platform/linuxbsd/x11/display_server_x11.cpp)
/// couples X11 Compose dead-key lookup to the XIM XIC toggled by WindowSetImeActive and delivers XK_dead_* with Keycode = 0
/// and Unicode = 0 when IME is off; fixing this requires an engine change to separate dead-key compose from XIM IME.
/// </summary>
public sealed class WindowIme
{
    /// <summary>Frames after a switch on until the window is asked once more (the engine's focus move comes after
    /// the first map, about 30 ms on).</summary>
    public const int ConfirmFrames = 15;

    readonly Action<bool> set;
    readonly bool supported;
    bool on;                    // what the window was last asked
    int confirm;                // frames until it is asked again, 0: not
    bool hasRect;
    int lastX, lastY, lastW, lastH;

    /// <param name="set">Switches the window's IME (DisplayServer.WindowSetImeActive).</param>
    /// <param name="supported">Whether the display server has a window IME (DisplayServer.HasFeature). Android's has none, its
    /// on-screen keyboard composes by itself: nothing is asked of it, for each call there would print a warning.</param>
    public WindowIme(Action<bool> set, bool supported = true) => (this.set, this.supported) = (set, supported);

    /// <summary>Whether a movie's focus takes typed text: an input field still on its stage.</summary>
    public static bool TakesText(object focus) => focus is AsTextField { type: "input" } tf && tf.OnStage;

    /// <summary>Whether a movie's focus takes the window's IME: an input field the IME may write into, not a password
    /// or IME-disabled one (IMEManager::HandleFocus's EnableIME(IsIMEEnabled()), sfr_as3_20.cpp:444).</summary>
    public static bool WantsIme(object focus) => focus is AsTextField { displayAsPassword: false, ImeDisabled: false } && TakesText(focus);

    /// <summary>
    /// Once a frame: switches the window's IME when <paramref name="want"/> changed. It is not switched off while
    /// <paramref name="otherOwnsIt"/> (an engine text control has the focus and keeps its own IME on; asked only then).
    /// While on, it is asked again <see cref="ConfirmFrames"/> frames after the switch and on the frame a mouse button
    /// went down (<paramref name="mousePressed"/>).
    /// </summary>
    public void Sync(bool want, Func<bool> otherOwnsIt, bool mousePressed = false)
    {
        if (!supported) return;
        if (want != on)
        {
            on = want;
            confirm = want ? ConfirmFrames : 0;
            if (!want) hasRect = false;
            if (want || !otherOwnsIt()) set(want);
            return;
        }
        if (!on) return;
        if (mousePressed) confirm = 1;
        if (confirm > 0 && --confirm == 0) { hasRect = false; set(true); }
    }

    /// <summary>
    /// Updates the OS IME candidate popup position and exclusion rect when the focused field's caret rect changes.
    /// Zero DisplayServer calls when unchanged or while IME is inactive.
    /// </summary>
    public void SyncRect(int x, int y, int w, int h, Action<int, int> setPos, Action<int, int, int, int> setRect)
    {
        if (!on) return;
        if (hasRect && x == lastX && y == lastY && w == lastW && h == lastH) return;
        hasRect = true;
        lastX = x; lastY = y; lastW = w; lastH = h;
        setPos?.Invoke(x, y + h);
        setRect?.Invoke(x, y, w, h);
    }

    /// <summary>What the player was composing is dropped by the system (it was typed already, <see cref="ImeComposition.Finish"/>),
    /// and the window's IME stays on for the next.</summary>
    public void Drop()
    {
        if (!on) return;
        set(false);
        set(true);
        confirm = ConfirmFrames;
        hasRect = false;
    }

    /// <summary>
    /// The window gained or lost the focus: a lost focus turns the window's IME off, and one asked for while the
    /// window had no focus was not taken, so the next <see cref="Sync"/> asks again.
    /// </summary>
    public void WindowFocusChanged() { on = false; hasRect = false; }
}
