using Godot;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>The screen as the touch controls and the large windows measure it, in units of the viewport's visible rectangle.</summary>
public static class TouchDisplay
{
    /// <summary>Its size, pixels per inch, and the safe area's insets (left, top, right, bottom).</summary>
    public readonly record struct Measure(Vector2 Size, float Dpi, Vector4 Insets)
    {
        public float PxPerMm => WindowFit.PxPerMm(Size.X, Size.Y, Dpi);
        public float ShortSideMm => Mathf.Min(Size.X, Size.Y) / PxPerMm;
        public FitBox Area => WindowFit.Area(Size.X, Size.Y, Insets.X, Insets.Y, Insets.Z, Insets.W, PxPerMm);
    }

    /// <summary>A check at a desktop stands in for a phone or a tablet.</summary>
    public static bool TestDevice;

    /// <summary>The on-screen controls are possible here: a phone or tablet with a touch screen.</summary>
    public static bool Device => TestDevice || TestRun.Device || (OS.HasFeature("mobile") && DisplayServer.IsTouchscreenAvailable());

    /// <summary>Apart from the others, for it is asked before a check has set those.</summary>
    static class TestRun
    {
        /// <summary>A desktop stands in for a phone or a tablet through a whole run (MS2_TOUCH_DEVICE=1).</summary>
        internal static readonly bool Device = TestHooks.Env(Hook.TOUCH_DEVICE) == "1";
    }

    /// <summary>Read when first asked for: a check sets the variables in its own start.</summary>
    static class Test
    {
        /// <summary>A screen density for tests at a desktop (MS2_TOUCH_DPI), 0 for the screen's own.</summary>
        internal static readonly float Dpi =
            float.TryParse(TestHooks.Env(Hook.TOUCH_DPI), System.Globalization.CultureInfo.InvariantCulture, out float d) && d > 0f ? d : 0f;

        /// <summary>A safe area's insets for tests at a desktop (MS2_TOUCH_SAFE, "left,top,right,bottom" in window pixels).</summary>
        internal static Vector4 Safe = Insets(TestHooks.Env(Hook.TOUCH_SAFE));

        static Vector4 Insets(string s)
        {
            var at = Vector4.Zero;
            if (s?.Split(',') is not { Length: 4 } parts) return at;
            for (int i = 0; i < 4; i++)
                if (float.TryParse(parts[i], System.Globalization.CultureInfo.InvariantCulture, out float v) && v > 0f) at[i] = v;
            return at;
        }
    }

    /// <summary>The safe area's insets that a check changes while a window is open.</summary>
    internal static Vector4 TestSafe { get => Test.Safe; set => Test.Safe = value; }

    /// <summary>The height a check gives the phone's keyboard, in the viewport's units.</summary>
    public static float TestKeyboard;

    /// <summary>The phone's keyboard's height at the lower edge, 0 while it is closed.</summary>
    public static float Keyboard(Viewport vp) => TestKeyboard > 0f ? TestKeyboard :
        FrontEndPadLayer.NativeKeyboard ? DisplayServer.VirtualKeyboardGetHeight() / Mathf.Max(0.01f, vp.GetFinalTransform().Scale.X) : 0f;

    public static Measure Read(Viewport vp)
    {
        float scale = Mathf.Max(0.01f, vp.GetFinalTransform().Scale.X);
        float dpi = (Test.Dpi > 0f ? Test.Dpi : Mathf.Max(96f, DisplayServer.ScreenGetDpi())) / scale;
        Vector4 insets = Test.Safe / scale;
        if (OS.HasFeature("mobile"))
        {
            var safe = DisplayServer.GetDisplaySafeArea();
            var win = DisplayServer.WindowGetSize();
            if (safe.Size.X > 0 && safe.Size.Y > 0)
                insets = new Vector4(Mathf.Max(0, safe.Position.X), Mathf.Max(0, safe.Position.Y),
                    Mathf.Max(0, win.X - safe.End.X), Mathf.Max(0, win.Y - safe.End.Y)) / scale;
        }
        return new Measure(vp.GetVisibleRect().Size, dpi, insets);
    }
}
