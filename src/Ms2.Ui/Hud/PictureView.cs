namespace Ms2.Ui.Hud;

/// <summary>A picture behind a frame of a window, moved by dragging and enlarged with the wheel up to its own size; it always fills the
/// frame.</summary>
public sealed class PictureView
{
    /// <summary>The turns of the wheel from the whole picture to its own size.</summary>
    const int Turns = 10;

    public readonly double X, Y, Width, Height;
    public Action Moved;

    public PictureView(double x, double y, double width, double height) => (X, Y, Width, Height) = (x, y, width, height);

    double wide, high, scale = 1, left, top, grabX, grabY;
    bool held;

    public bool Has(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
    /// <summary>Where the picture is drawn, in the window; what lies outside the frame is cut.</summary>
    public (double X, double Y, double Width, double Height) Place => (X + left, Y + top, wide * scale, high * scale);

    double Least => wide <= 0 || high <= 0 ? 1 : Math.Max(Width / wide, Height / high);

    /// <summary>The size of the picture, once it is known: when it is drawn, so nobody is told of the new place.</summary>
    public void SetSize(double width, double height)
    {
        if (wide == width && high == height) return;
        (wide, high) = (width, height);
        Whole();
    }

    /// <summary>The picture as a whole, in the middle.</summary>
    public void Reset() { Whole(); Moved?.Invoke(); }

    void Whole()
    {
        held = false;
        scale = Least;
        Put((Width - wide * scale) / 2, (Height - high * scale) / 2);
    }

    void Put(double x, double y) => (left, top) = (Math.Clamp(x, Math.Min(0, Width - wide * scale), 0), Math.Clamp(y, Math.Min(0, Height - high * scale), 0));
    void Set(double x, double y) { Put(x, y); Moved?.Invoke(); }

    public void Take(double x, double y) => (held, grabX, grabY) = (true, x - left, y - top);
    public void Drag(double x, double y) { if (held) Set(x - grabX, y - grabY); }
    public void Release() => held = false;

    /// <summary>Larger or smaller around the middle of the frame.</summary>
    public void Zoom(int steps)
    {
        double least = Least, most = Math.Max(least, 1), to = Math.Clamp(scale + steps * (most - least) / Turns, least, most), by = to / scale;
        if (Math.Abs(by - 1) < 1e-9) return;
        var (x, y) = (left, top);
        scale = to;
        Put(Width / 2 - (Width / 2 - x) * by, Height / 2 - (Height / 2 - y) * by);
        // a picture that is held goes on from where it is now
        (grabX, grabY) = (grabX + x - left, grabY + y - top);
        Moved?.Invoke();
    }
}
