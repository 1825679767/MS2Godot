using Ms2.Ui.Hud;

namespace Ms2.Ui.Phone;

/// <summary>The window of a host that shows nothing itself: its part of the screen is another window's.</summary>
sealed class NoWindow : INativeWindow
{
    public bool Pressing => false;
    public bool Counting => false;
    public PressSounds Sounds => null;
    public string PressSound(double x, double y) => null;
    public void Advance(double dt) { }
    public void Wake() { }
    public void MouseMove(double x, double y) { }
    public void MouseGone() { }
    public void MouseDown(double x, double y) { }
    public void MouseUp(double x, double y, bool shift) { }
    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public bool Wheel(double x, double y, int notches) => false;
    public void PressedOutside() { }
}
