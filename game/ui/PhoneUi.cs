using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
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
/// icons are made once for a size of the parts, on workers some frames after the first field is in (<see cref="Prepare"/>), so that
/// the field load stays small and no open waits; then they stay: no window makes its own.
/// Main thread.
/// </summary>
static class PhoneUi
{
    /// <summary>The windows with a phone layout, a row for each: the width it needs at the reference height and the client's pictures
    /// it shows.</summary>
    static readonly (int Width, string[] Pictures)[] Windows =
    {
        (PhoneBagWindow.LayoutWidth, PhoneBagWindow.Pictures), (PhoneQuestWindow.LayoutWidth, PhoneQuestWindow.Pictures),
        (PhoneMapWindow.LayoutWidth, PhoneMapWindow.Pictures), (PhoneSkillWindow.LayoutWidth, PhoneSkillWindow.Pictures),
        (PhoneShopWindow.LayoutWidth, PhoneShopWindow.Pictures), (PhoneMarketWindow.LayoutWidth, PhoneMarketWindow.Pictures),
        (TalkPhoneWindow.ReferenceWidth, TalkPhoneWindow.Icons.ToArray()),
        (PhoneUpgradeWindow.LayoutWidth, PhoneUpgradeWindow.Pictures),
        (PhoneCommunityWindow.LayoutWidth, PhoneCommunityWindow.Pictures), (PhoneGuildPages.LayoutWidth, [.. PhoneGuildWindow.Pictures, .. PhoneGuildHouseWindow.Pictures]),
        (PhoneMenuWindow.LayoutWidth, Array.Empty<string>()), (PhoneOptionWindow.LayoutWidth, PhoneOptionWindow.Pictures),
        (PhoneMailWindow.LayoutWidth, PhoneMailWindow.Pictures), (PhoneMailSendWindow.LayoutWidth, PhoneMailSendWindow.Pictures),
        (PhonePlayerTradeWindow.LayoutWidth, PhonePlayerTradeWindow.Pictures),
        (PhonePartySearchWindow.LayoutWidth, PhonePartySearchWindow.Pictures), (PhonePartyRegisterWindow.LayoutWidth, PhonePartyRegisterWindow.Pictures),
    };

    static readonly Dictionary<double, Task<PhoneArt>> started = new();
    static readonly Dictionary<double, (PhoneArt Art, PhoneInk Ink)> ready = new();
    /// <summary>Whether the pictures of any size are made or being made, and whether a worker is still at it. For the check.</summary>
    internal static bool Made => started.Count > 0 || ready.Count > 0;
    internal static bool Working => started.Values.Any(t => !t.IsCompleted) || code is { IsCompleted: false };
    static PhoneScreen screen;
    static UiAssets source;

    /// <summary>Whether a window that opens now takes its phone layout ([touch] touch_windows), which none does with
    /// "Original windows" on. One that is open keeps its own. The screen is measured only where that decides: on a PC the display
    /// server gives the density after its picture is out, a whole frame of waiting at each window and message box.</summary>
    public static bool Chosen(Window window)
    {
        var (mode, device) = (Settings.TouchWindows, TouchDisplay.Device);
        return WindowFit.OwnLayout(mode, device, WindowFit.BySize(mode, device) ? TouchDisplay.Read(window).ShortSideMm : 0, Settings.OriginalInventory);
    }

    /// <summary>The screen as the phone windows see it. A monitor counts as a tablet at least (<see cref="TouchLayout.ShortSideMm"/>).</summary>
    public static PhoneScreen ScreenOf(Window window)
    {
        var size = ScreenMode.PixelSize(window);
        var (_, density, insets) = TouchDisplay.Read(window);
        double dpi = Math.Max(density, Math.Min(size.X, size.Y) * 25.4 / TouchLayout.ShortSideMm);
        return new PhoneScreen(size.X, size.Y, dpi, (int)MathF.Ceiling(insets.X), (int)MathF.Ceiling(insets.Y),
            (int)MathF.Ceiling(insets.Z), (int)MathF.Ceiling(insets.W));
    }

    /// <summary>The sizes of a window that needs <paramref name="width"/> at the reference height, on the screen as it is now.</summary>
    public static PhoneMetrics MetricsFor(Window window, int width) => new(ScreenOf(window), width, Settings.TextSize / 100.0);

    /// <summary>Starts the pictures of every phone window on workers, when these windows are the chosen ones. What is chosen or
    /// changes later (the option, the text size, the screen) is made at the next open.</summary>
    public static void Prepare(UiAssets assets, Window window)
    {
        if (assets == null || !Chosen(window)) return;
        foreach (var (width, _) in Windows) Begin(assets, MetricsFor(window, width));
        code ??= Task.Run(CompileShop);
    }

    // the shop is the largest of these windows; its code and that of the shared parts was a third of its first open
    static Task code;
    static void CompileShop() => CodeAhead.Compile(typeof(PhoneTradeWindow), typeof(PhoneMarketWindow), typeof(PhoneMarketState), typeof(BlackMarketWindowState), typeof(PhoneMarketHost), typeof(PhoneMarketCanvas),
        typeof(PhoneShopWindow), typeof(PhoneShopHost), typeof(PhoneShopBag), typeof(PhoneShopBagHost), typeof(PhoneShopCanvas), typeof(ShopController),
        typeof(ShopWindow), typeof(PhoneWindow), typeof(PhoneWindowHost), typeof(PhoneKit), typeof(PhoneSheet), typeof(PhoneArea), typeof(PhonePart), typeof(PhoneList), typeof(PhoneScroll), typeof(PhoneMarkup),
        typeof(PhoneMetrics), typeof(PhoneArt), typeof(PhoneInk), typeof(PhonePainter), typeof(PhoneCanvas), typeof(NativeWindowCanvas), typeof(NativePictures), typeof(NativePicture),
        typeof(DrawLayer), typeof(TextPainter), typeof(TextNode), typeof(ShapedGlyphs), typeof(GlyphShadow), typeof(PaintStyle),
        typeof(PhoneSet), typeof(StyleBoxFlat), typeof(List<ShopPurse>), typeof(List<ShopPurse>.Enumerator), typeof(List<PhoneMoney>), typeof(List<ShopCategoryLine>), typeof(Dictionary<(int, int), int>));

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
            started[m.K] = PhoneArt.Start(assets, m, Windows.SelectMany(w => w.Pictures).Distinct());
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
            // not in every data set, nor is the home's tab
            art?.Missing.Remove(PhoneCommunityWindow.HomePicture);
            art?.Missing.Remove(PhoneGuildWindow.BonusSign);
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
