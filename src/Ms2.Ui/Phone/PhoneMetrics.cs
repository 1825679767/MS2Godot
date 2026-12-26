namespace Ms2.Ui.Phone;

/// <summary>A box in whole screen pixels.</summary>
public readonly record struct PhoneRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool Empty => W <= 0 || H <= 0;
    public bool Has(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
    public bool Has(PhoneRect o) => o.X >= X && o.Y >= Y && o.Right <= Right && o.Bottom <= Bottom;
    public bool Meets(PhoneRect o) => o.X < Right && X < o.Right && o.Y < Bottom && Y < o.Bottom;
    public PhoneRect Moved(int dx, int dy) => new(X + dx, Y + dy, W, H);
    /// <summary>The box less a margin on every side.</summary>
    public PhoneRect Less(int margin) => new(X + margin, Y + margin, W - 2 * margin, H - 2 * margin);
}

/// <summary>The screen a phone window opens on: its pixels, their number per inch and the edges fingers and cut-outs keep free.</summary>
public readonly record struct PhoneScreen(int Width, int Height, double Dpi, int Left = 0, int Top = 0, int Right = 0, int Bottom = 0)
{
    /// <summary>What the windows' places and sizes come from: the same for a device turned upside down, whose edges change sides.</summary>
    public (int Width, int Height, int Side, int Top, int Bottom) Layout => (Width, Height, Math.Max(Left, Right), Top, Bottom);
}

/// <summary>
/// The sizes of the phone windows in whole pixels. They are drawn for a height of <see cref="ReferenceHeight"/> pixels; another screen
/// takes them times <see cref="K"/>. One gap (<see cref="Gap"/>) stands between all parts, there are two button heights and two
/// button text sizes.
/// </summary>
public sealed class PhoneMetrics
{
    public const int ReferenceHeight = 1440, ReferenceEdge = 20;
    /// <summary>The smallest part a finger hits surely, and how far a finger moves before a press is a swipe (millimetres).</summary>
    public const double TapMm = 7, SwipeMm = 2;

    public PhoneScreen Screen { get; }
    /// <summary>Pixels per pixel of the reference.</summary>
    public double K { get; }
    /// <summary>The text size option as a factor. Texts grow with it, the parts do not.</summary>
    public double TextScale { get; }

    /// <param name="width">The width the window needs at the reference, between the safe edges.</param>
    public PhoneMetrics(PhoneScreen screen, int width, double textScale = 1)
    {
        Screen = screen;
        TextScale = Math.Clamp(textScale, 1, 2);
        K = ScaleFor(screen, width);
        // the wider edge counts on both sides: the window stays in the middle, whichever way the device is turned
        int edge = Math.Max(Math.Max(screen.Left, screen.Right), S(ReferenceEdge));
        SafeLeft = edge;
        SafeRight = screen.Width - edge;
        SafeTop = Math.Max(screen.Top, 0);
        SafeBottom = screen.Height - Math.Max(screen.Bottom, 0);
    }

    public static double ScaleFor(PhoneScreen s, int width)
    {
        int edge = Math.Max(s.Left, s.Right);
        double high = (s.Height - s.Top - s.Bottom) / (double)ReferenceHeight;
        double wide = Math.Min((s.Width - 2.0 * edge) / width, s.Width / (width + 2.0 * ReferenceEdge));
        return Math.Max(0.1, Math.Min(high, wide));
    }

    /// <summary>Whether a window is laid out alike with both.</summary>
    public bool Same(PhoneMetrics o) => Screen.Layout == o.Screen.Layout && Screen.Dpi == o.Screen.Dpi && K == o.K && TextScale == o.TextScale;

    /// <summary>A size of the reference on this screen, at least one pixel.</summary>
    public int S(double reference) => Math.Max(1, (int)Math.Floor(reference * K + 0.5));

    public int SafeLeft { get; }
    public int SafeRight { get; }
    public int SafeTop { get; }
    public int SafeBottom { get; }

    public int Gap => S(16);
    /// <summary>The height of the buttons, and of those in an area's last row. On a small screen the reference's would be too small
    /// for a finger.</summary>
    public int Button => Hit(144);
    public int Foot => Hit(154);
    /// <summary>The two text sizes of buttons.</summary>
    public int Big => S(48);
    public int Small => S(34);
    /// <summary>What a text may shrink to so that no word of it is cut, 1.6 mm. No text is smaller: what does not fit then is cut.</summary>
    public int Least => S(32);
    /// <summary>The smallest margin of a text in its button.</summary>
    public int TextMargin => S(20);
    /// <summary>The lines of the tab bars: between cells side by side, and between cells one over the other.</summary>
    public int CellGap => S(3);
    public int RowGap => Math.Max(1, S(2));
    /// <summary>How far the frame of a chosen slot reaches beyond it: half of the gap, so the frame of a slot under the edge of a
    /// list does not show.</summary>
    public int Rim => Math.Max(1, Gap / 2);
    /// <summary>A size of the reference for a part that is tapped: no smaller than a finger hits.</summary>
    public int Hit(double reference) => Math.Max(S(reference), Tap);
    public int Tap => (int)Math.Ceiling(TapMm * Screen.Dpi / 25.4);
    public double Swipe => Math.Max(4, SwipeMm * Screen.Dpi / 25.4);

    /// <summary>The size of a text that is read, not pressed.</summary>
    public int Text(double reference) => Math.Max(1, (int)Math.Floor(reference * K * TextScale + 0.5));
}
