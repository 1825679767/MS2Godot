using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>What a phone window is made of: the sizes for this screen, the frames and icons in those sizes, and the texts.</summary>
sealed record PhoneSet(PhoneMetrics Metrics, PhoneArt Art, PhoneInk Ink)
{
    public PhoneKit Kit() => new(Metrics, Ink);
}

/// <summary>
/// The one place that says whether a window opens in its layout for a phone, and gives what every such window needs. The frames and
/// icons are made once for a size of the parts, at the first open of a phone window and not in the field load, which must stay small;
/// then they stay: no window makes its own.
/// Main thread.
/// </summary>
static class PhoneUi
{
    /// <summary>The client's pictures that the windows with a phone layout show, a row for each window.</summary>
    static readonly string[][] Windows = { PhoneBagWindow.Pictures, PhoneQuestWindow.Pictures, TalkPhoneWindow.Icons.ToArray() };

    static readonly Dictionary<double, Task<PhoneArt>> started = new();
    static readonly Dictionary<double, (PhoneArt Art, PhoneInk Ink)> ready = new();
    /// <summary>Whether the pictures of any size are made or being made. For the check.</summary>
    internal static bool Made => started.Count > 0 || ready.Count > 0;
    static PhoneScreen screen;
    static UiAssets source;

    /// <summary>Whether a window that opens now takes its phone layout ([touch] touch_windows), which none does with
    /// "Original windows" on. One that is open keeps its own.</summary>
    public static bool Chosen(Window window)
    {
        var size = ScreenMode.PixelSize(window);
        return TouchOptions.PhoneWindows(Settings.TouchWindows, TouchScreen.Device, Math.Min(size.X, size.Y), Density(window), Settings.OriginalInventory);
    }

    /// <summary>The density in the pixels the windows are laid out in, which are larger than the screen's while the content is stretched.</summary>
    static double Density(Window window) => TouchScreen.Dpi / Stretch(window);

    static double Stretch(Window window) => Math.Max(0.01, window.GetFinalTransform().Scale.X);

    /// <summary>The screen as the phone windows see it. A monitor counts as a tablet at least (<see cref="TouchLayout.ShortSideMm"/>).</summary>
    public static PhoneScreen ScreenOf(Window window)
    {
        var size = ScreenMode.PixelSize(window);
        var insets = TouchScreen.Insets / (float)Stretch(window);
        double dpi = Math.Max(Density(window), Math.Min(size.X, size.Y) * 25.4 / TouchLayout.ShortSideMm);
        return new PhoneScreen(size.X, size.Y, dpi, (int)MathF.Ceiling(insets.X), (int)MathF.Ceiling(insets.Y),
            (int)MathF.Ceiling(insets.Z), (int)MathF.Ceiling(insets.W));
    }

    /// <summary>The sizes of a window that needs <paramref name="width"/> at the reference height, on the screen as it is now.</summary>
    public static PhoneMetrics MetricsFor(Window window, int width) => new(ScreenOf(window), width, Settings.TextSize / 100.0);

    static void Begin(UiAssets assets, PhoneMetrics m)
    {
        if (assets != source || m.Screen.Layout != screen.Layout)
        {
            // an open window holds its own set; the next one gets the new screen's
            started.Clear();
            ready.Clear();
            (source, screen) = (assets, m.Screen);
        }
        if (!ready.ContainsKey(m.K) && !started.ContainsKey(m.K))
            started[m.K] = PhoneArt.Start(assets, m, Windows.SelectMany(w => w).Distinct());
    }

    /// <summary>Starts making what a window that opens soon is made of, on a worker.</summary>
    public static void Start(UiAssets assets, Window window, int width) => Begin(assets, MetricsFor(window, width));

    /// <summary>What a window that opens now is made of; null when the player's UI packs lack a part, then the desktop's window opens.</summary>
    /// <param name="width">The width it needs between the safe edges at the reference height (<see cref="PhoneMetrics"/>).</param>
    public static PhoneSet For(UiAssets assets, Window window, int width)
    {
        var m = MetricsFor(window, width);
        Begin(assets, m);
        if (!ready.TryGetValue(m.K, out var made))
        {
            PhoneArt art = null;
            try { art = PhoneArt.Finish(started[m.K]); }
            catch (Exception e) { GD.PushWarning($"phone windows: the desktop's open, their pictures cannot be made ({e.Message})"); }
            if (art?.Missing.Count > 0)
            {
                GD.PushWarning($"phone windows: the desktop's open, the UI packs lack {string.Join(", ", art.Missing)}");
                art = null;
            }
            made = (art, art == null ? null : new PhoneInk(assets, art.Shape));
            ready[m.K] = made;
            started.Remove(m.K);
        }
        return made.Art == null ? null : new PhoneSet(m, made.Art, made.Ink);
    }
}
