using System.Globalization;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>What the on-screen controls and the phone windows ask about the device: whether fingers can use it, its density and the
/// edges its cut-outs and rounded corners take.</summary>
static class TouchScreen
{
    /// <summary>A screen density for tests at a desktop (MS2_TOUCH_DPI), 0 for the screen's own.</summary>
    static readonly float TestDpi =
        float.TryParse(TestHooks.Env(Hook.TOUCH_DPI), CultureInfo.InvariantCulture, out float d) && d > 0f ? d : 0f;

    /// <summary>A safe area's insets for tests at a desktop (MS2_TOUCH_SAFE, "left,top,right,bottom" in window pixels).</summary>
    internal static Vector4 TestSafe = ParseSafe(TestHooks.Env(Hook.TOUCH_SAFE));

    static Vector4 ParseSafe(string s)
    {
        var at = Vector4.Zero;
        if (s?.Split(',') is not { Length: 4 } parts) return at;
        for (int i = 0; i < 4; i++)
            if (float.TryParse(parts[i], CultureInfo.InvariantCulture, out float v) && v > 0f) at[i] = v;
        return at;
    }

    /// <summary>A device the player touches.</summary>
    public static bool Device => OS.HasFeature("mobile") && DisplayServer.IsTouchscreenAvailable();

    /// <summary>Screen pixels per inch.</summary>
    public static float Dpi => TestDpi > 0f ? TestDpi : Mathf.Max(96f, DisplayServer.ScreenGetDpi());

    /// <summary>The edges kept free, in screen pixels: left, top, right, bottom.</summary>
    public static Vector4 Insets
    {
        get
        {
            if (!OS.HasFeature("mobile")) return TestSafe;
            var safe = DisplayServer.GetDisplaySafeArea();
            var win = DisplayServer.WindowGetSize();
            if (safe.Size.X <= 0 || safe.Size.Y <= 0) return TestSafe;
            return new Vector4(Mathf.Max(0, safe.Position.X), Mathf.Max(0, safe.Position.Y),
                Mathf.Max(0, win.X - safe.End.X), Mathf.Max(0, win.Y - safe.End.Y));
        }
    }
}
