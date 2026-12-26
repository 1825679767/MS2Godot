using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Phone;

/// <summary>
/// The stage side of a phone window. The window counts in screen pixels, so its clip covers what the window takes the taps of
/// (<see cref="PhoneWindow.Touched"/>, the whole stage for a window that dims the screen), and the finger's place is turned from stage units into pixels (<see cref="Place"/>, set by the canvas).
/// </summary>
public abstract class PhoneWindowHost : NativeWindowHost
{
    /// <summary>What the stage gives the mouse to: the finger on the window, in pixels.</summary>
    sealed class Finger(PhoneWindow window) : INativeWindow
    {
        public double Scale = 1, X, Y;

        double Px(double x) => X + x * Scale;
        double Py(double y) => Y + y * Scale;

        public bool Pressing => window.Pressing;
        public bool Counting => window.Counting;
        // a press may begin a swipe, so a tap clicks and not the press (PhoneWindow.Click)
        public PressSounds Sounds => null;
        public string PressSound(double x, double y) => null;
        public void Advance(double dt) => window.Advance(dt);
        public void Wake() => window.Wake();
        public void MouseMove(double x, double y) => window.MouseMove(Px(x), Py(y));
        // a finger that left the window, or a window that lost the focus, chooses nothing
        public void MouseGone() { if (window.Pressing) window.Lose(); else window.MouseGone(); }
        public void MouseDown(double x, double y) => window.MouseDown(Px(x), Py(y));
        public void MouseUp(double x, double y, bool shift) => window.MouseUp(Px(x), Py(y), shift);
        public void RightDown(double x, double y) => window.RightDown(Px(x), Py(y));
        public void RightUp(double x, double y) => window.RightUp(Px(x), Py(y));
        public bool Wheel(double x, double y, int notches) => window.Wheel(Px(x), Py(y), notches);
        public void PressedOutside() => window.PressedOutside();
    }

    readonly Finger finger;
    public PhoneWindow Shown { get; }

    protected PhoneWindowHost(string movie, PhoneWindow window, double stageWidth, double stageHeight)
        : this(movie, window, new Finger(window), stageWidth, stageHeight) { }

    PhoneWindowHost(string movie, PhoneWindow window, Finger finger, double stageWidth, double stageHeight)
        : base(movie, finger, stageWidth, stageHeight)
    {
        (Shown, this.finger) = (window, finger);
        window.TouchedChanged = Resize;
    }

    /// <summary>What the window takes the taps of, in stage units; no title bar to drag it by.</summary>
    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        Shown.Dims ? (Player.StageW, Player.StageH, 0, 0) : (Shown.Touched.W / finger.Scale, Shown.Touched.H / finger.Scale, 0, 0);
    protected override (double X, double Y, double BarX, double BarY) Places =>
        Shown.Dims ? default : ((Shown.Touched.X - finger.X) / finger.Scale, (Shown.Touched.Y - finger.Y) / finger.Scale, 0, 0);

    protected override WindowLook? Finds(double x, double y) => null;

    /// <summary>Where the stage's corner lies on the screen, and the pixels of a stage unit.</summary>
    public void Place(double x, double y, double scale)
    {
        (finger.X, finger.Y, finger.Scale) = (x, y, scale > 0 ? scale : 1);
        if (!Shown.Dims) Resize();
        Placed(finger.X, finger.Y, finger.Scale);
    }

    /// <summary>What the host has on the stage follows the window's layout.</summary>
    protected void PlaceAgain() => Placed(finger.X, finger.Y, finger.Scale);

    /// <summary>The window's pixels lie elsewhere on the stage: what the host has on the stage itself (a text field) follows.</summary>
    protected virtual void Placed(double x, double y, double scale) { }

    /// <summary>The empty edge of a text field around its text.</summary>
    protected const double FieldMargin = 2;

    /// <summary>A line to write in that is seen while it has the focus; the window draws its text otherwise.</summary>
    protected PhoneTextLine WrittenLine(AsMovieClip e, string name, int size, int maxChars)
    {
        var line = new PhoneTextLine(Player, TextInput(e, name, size, maxChars));
        line.Field.visible = false;
        Listen(line.Field, "change", _ => line.Typed());
        Listen(line.Field, "focusIn", _ => line.Focusing(true));
        Listen(line.Field, "focusOut", _ => line.Focusing(false));
        return line;
    }

    /// <summary>Where a field stands so that its first letter's room begins at <paramref name="x"/> and its first line is as high as the page
    /// draws a text in the middle of a line <paramref name="high"/> pixels high.</summary>
    protected (double X, double Y) TextAt(AsTextField f, double x, double y, double high, int size)
    {
        var ink = Shown.Kit.Font;
        double ascent = TextMeasure.AscentRatio?.Invoke(f.FontClass) is { } a and > 0 ? a : 0.9;
        return (x - FieldMargin, y + (high + ink.Cap(size)) / 2 - ink.Drop(size) - ascent * size - FieldMargin);
    }

    /// <summary>Puts a text field where the window writes the same text, its capitals halfway down the box, with the text's size in the
    /// window's pixels whatever the stage's scale is.</summary>
    protected void PlaceField(AsTextField f, PhoneRect box, int size)
    {
        var (x, y) = TextAt(f, box.X - Shown.Kit.Font.Ink("H", size).Left, box.Y, box.H, size);
        f.scaleX = f.scaleY = 1 / finger.Scale;
        (f.x, f.y) = ((x - finger.X) / finger.Scale, (y - finger.Y) / finger.Scale);
        // a field's width and height are those of the box inside it, which its scale makes smaller
        (f.width, f.height) = (box.W, Math.Max(TextMeasure.LineHeight(f.FontClass, size, 0), size * 1.25) + 2 * FieldMargin);
    }
}
