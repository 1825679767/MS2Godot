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
/// icons are made once for a size of the parts, on a worker (<see cref="Prepare"/>), and stay: no window makes its own.
/// Main thread.
/// </summary>
static class PhoneUi
{
    /// <summary>The windows with a phone layout: the width they need at the reference height, and the client's pictures they show.</summary>
    static readonly (int Width, string[] Icons)[] Windows =
    {
        (PhoneBagWindow.LayoutWidth, PhoneBagWindow.Pictures), (PhoneQuestWindow.LayoutWidth, PhoneQuestWindow.Pictures),
        (TalkPhoneWindow.ReferenceWidth, TalkPhoneWindow.Icons.ToArray()),
    };

    static readonly Dictionary<double, Task<PhoneArt>> started = new();
    static readonly Dictionary<double, (PhoneArt Art, PhoneInk Ink)> ready = new();
    static PhoneScreen screen;
    static UiAssets source;

    /// <summary>Whether a window that opens now takes its phone layout ([touch] touch_windows). One that is open keeps its own.</summary>
    public static bool Chosen(Window window)
    {
        var size = ScreenMode.PixelSize(window);
        return TouchOptions.PhoneWindows(Settings.TouchWindows, TouchScreen.Device, Math.Min(size.X, size.Y), Density(window));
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

    /// <summary>Starts the frames and icons of all phone windows on a worker, when phone windows are chosen. Asking again does nothing.</summary>
    public static void Prepare(UiAssets assets, Window window)
    {
        if (assets == null || !Chosen(window)) return;
        foreach (var (width, _) in Windows) Begin(assets, MetricsFor(window, width));
    }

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
            started[m.K] = PhoneArt.Start(assets, m, Windows.SelectMany(w => w.Icons).Distinct());
    }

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
