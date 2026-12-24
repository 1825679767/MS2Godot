using System;

namespace Ms2.Ui;

/// <summary>
/// How far the picture goes up while the system's keyboard covers its lower part, so that the field being typed in stays in
/// sight. Not in the original client, which has no on-screen keyboard. A window that makes room for the keyboard itself (a
/// phone's chat) has its field clear of it and is left where it is.
/// </summary>
public sealed class KeyboardLift
{
    /// <summary>The room kept between the field and the keyboard, and between the field and the screen's top.</summary>
    public const double Margin = 8;
    /// <summary>Frames a change has to be wanted: a window that makes room itself does so one frame after the keyboard came.</summary>
    public const int Settle = 3;

    int frames;

    /// <summary>How far the picture is up now.</summary>
    public double Up { get; private set; }

    /// <summary>
    /// The lift for a field from <paramref name="top"/> to <paramref name="bottom"/> (where it stands without a lift) on a screen
    /// <paramref name="height"/> high with the lowest <paramref name="keyboard"/> covered, all in one unit. A field taller than what is
    /// left shows its top.
    /// </summary>
    public static double For(double top, double bottom, double height, double keyboard) =>
        keyboard <= 0 ? 0 : Math.Clamp(bottom + Margin - (height - keyboard), 0, Math.Max(0, top - Margin));

    /// <summary>Once a frame while a keyboard is up. True when <see cref="Up"/> changed.</summary>
    public bool Tick(double top, double bottom, double height, double keyboard)
    {
        double want = For(top, bottom, height, keyboard);
        if (Math.Abs(want - Up) < 0.5) { frames = 0; return false; }
        if (keyboard > 0 && ++frames < Settle) return false;
        frames = 0;
        Up = want;
        return true;
    }

    /// <summary>The keyboard went. True when the picture was up.</summary>
    public bool Clear()
    {
        frames = 0;
        if (Up == 0) return false;
        Up = 0;
        return true;
    }
}
