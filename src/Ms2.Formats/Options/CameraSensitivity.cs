using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Port extension: the camera sensitivity rows of the Camera page, one pair for the mouse and one for the pad. The client
/// has no camera sensitivity (its pad sensitivity rows, GameOption.GamePad SensitivityH / SensitivityV, move the pad cursor,
/// not the camera), so these live in the game's own settings ([game] camera_mouse_sensitivity, camera_mouse_invert_y,
/// camera_pad_sensitivity, camera_pad_invert_y). The mouse pair scales the wheel's zoom push and the free and photo
/// cameras' mouse look, and the invert flips that look's vertical move; the pad pair scales the zoom push of the pad keys
/// bound to the zoom actions (the right stick up and down in the shipped pad tables) and the invert swaps the right stick's
/// up and down. 100 % and not inverted is the game as it was.
/// </summary>
public static class CameraSensitivity
{
    public const int DefaultPercent = 100, MinPercent = 25, MaxPercent = 300, StepPercent = 25;

    /// <summary>The pad's right stick up and down key ids (PadInput.RightStickUp / RightStickDown).</summary>
    public const int RightStickUp = 0xa9, RightStickDown = 0xaa;

    public static int ClampPercent(int percent) => percent <= 0 ? DefaultPercent : Math.Clamp(percent, MinPercent, MaxPercent);

    public static int ParsePercent(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultPercent;
        if (int.TryParse(text.Trim().TrimEnd('%').Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            && v >= MinPercent && v <= MaxPercent)
            return v;
        known = false;
        return DefaultPercent;
    }

    /// <summary>The multiplier of <paramref name="percent"/>: exactly 1 at the default.</summary>
    public static float Scale(int percent) => percent == DefaultPercent ? 1f : ClampPercent(percent) / 100f;

    /// <summary>One mouse move (pixels) as the free camera counts it: scaled, and the vertical one flipped when inverted.</summary>
    public static float MouseDelta(float relative, int percent, bool invert) => (invert ? -relative : relative) * Scale(percent);

    /// <summary>The whole units of the counted mouse move the camera takes this frame. At the default the count starts over at
    /// 0 each frame, as before; at another scale the fraction stays for the next frame, so a slow move at a low scale still
    /// turns the camera.</summary>
    public static int TakeMouse(ref float counted, int percent)
    {
        int whole = (int)counted;
        counted = percent == DefaultPercent ? 0f : counted - whole;
        return whole;
    }

    /// <summary>The pad key read for a key the table binds: with invert, the right stick's up reads its down and the other
    /// way round; every other key reads itself.</summary>
    public static int PadKey(int id, bool invertY) => !invertY ? id : id == RightStickUp ? RightStickDown : id == RightStickDown ? RightStickUp : id;

    /// <summary>The held zoom's push multiplier: the pad's scale when only pad keys hold the zoom, else 1 (a keyboard key).</summary>
    public static float HeldZoomScale(bool padOnly, int padPercent) => padOnly ? Scale(padPercent) : 1f;
}
