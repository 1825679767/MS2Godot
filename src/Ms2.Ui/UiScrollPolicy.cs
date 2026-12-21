using System;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// Uniform mouse-wheel scroll dispatch across UI lists, scrollbars, text fields, and talk text while exempting
/// zoom/resize/slider wheel targets (world map, minimap, avatar camera, image viewer, sliders), plus faster
/// auto-repeat timing on held <c>ScrollBar</c> arrow buttons.
/// </summary>
public static class UiScrollPolicy
{
    /// <summary>
    /// Dispatches a mouse wheel notch in direction <paramref name="sign"/> (<c>&gt; 0</c> up, <c>&lt; 0</c> down) on
    /// <paramref name="player"/> using <paramref name="linesPerNotch"/> steps for scrollable targets and 1 step for
    /// zoom/resize/slider/non-scroll targets. Returns the number of wheel steps dispatched.
    /// </summary>
    public static int DispatchWheel(Player player, int sign, int linesPerNotch)
    {
        if (player == null || sign == 0) return 0;
        int dir = sign > 0 ? 1 : -1;
        int steps = IsOptionsPageTarget(player.MouseTarget(player.MouseX, player.MouseY))
            ? Math.Max(OptionsPageSteps, linesPerNotch)
            : linesPerNotch <= 1 ? 1 : EffectiveSteps(player, linesPerNotch);
        for (int i = 0; i < steps; i++)
            player.Wheel(dir);
        return steps;
    }

    /// <summary>
    /// Wheel steps per notch over a page of the options dialog. The movie's own GameOptionTab.handleScroll moves its
    /// scroll bar by one position per notch and one position is 10 px of the page (tab y = -10 * position), so a notch
    /// moves a third of one row and a long page needs dozens of notches. A page row is about 30 px, so 9 positions
    /// (90 px) is about 3 rows per notch (riyukuro/MS2Godot#243). Retail deviation, options pages only: other lists keep
    /// the client's one row per notch.
    /// </summary>
    public const int OptionsPageSteps = 9;

    /// <summary>
    /// True when <paramref name="target"/> sits on an options dialog page (GameOptionTab) or on the dialog body's panel behind it
    /// (the page's empty space between rows) and no scrollable control of
    /// its own (a list, scroll bar or text field) lies between it and the page, so the wheel scrolls the page. A slider
    /// has no wheel handler in the options movie, so the page scrolls over it as well (the wheel never changes its value).
    /// </summary>
    public static bool IsOptionsPageTarget(AsDisplayObject target)
    {
        for (AsDisplayObject cur = target; cur != null; cur = cur.Parent)
        {
            // a label has the wheel enabled but nothing to scroll: only a text field that scrolls keeps the wheel
            if (cur is AsTextField tf ? tf.mouseWheelEnabled && tf.maxScrollV > 1 : IsScrollableControl(cur)) return false;
            for (var k = cur.Class; k != null; k = k.Super)
                // the page's empty space between rows hits the dialog's own panel (the body symbol), not a page row
                if (ShortClassName(k.Name).SequenceEqual("GameOptionTab") || ShortClassName(k.Name).SequenceEqual("gameoption_dialog_body")) return true;
        }
        return false;
    }

    /// <summary>
    /// Returns <paramref name="linesPerNotch"/> when the display object under the player's cursor is a scrollable
    /// control (lists, scrollbars, text fields, talk script, option tabs, scroll panels), or <c>1</c> when it sits
    /// inside an exempt non-scroll wheel target (world map zoom, minimap resize, avatar camera zoom, image zoom,
    /// sliders, or closed dropdown buttons).
    /// </summary>
    public static int EffectiveSteps(Player player, int linesPerNotch)
    {
        if (player == null || linesPerNotch <= 1) return 1;
        var target = player.MouseTarget(player.MouseX, player.MouseY);
        if (target == null) return 1;
        return IsScrollExempt(target) ? 1 : linesPerNotch;
    }

    static readonly Name IconMapName = Name.Public("m_iconmap");
    static readonly Name ImageContainerName = Name.Public("m_imageContainer");
    static readonly Name MouseAreaName = Name.Public("m_mouseArea");

    /// <summary>
    /// True when <paramref name="target"/> belongs to a zoom, resize, slider, or closed-dropdown wheel control that
    /// must keep 1 step per wheel notch regardless of the UI scroll speed setting.
    /// </summary>
    public static bool IsScrollExempt(AsDisplayObject target)
    {
        if (target == null) return true;
        var rt = target.Class?.Runtime;
        bool sawScrollable = false;
        for (AsDisplayObject cur = target; cur != null; cur = cur.Parent)
        {
            if (IsExemptNode(rt, cur))
            {
                // An open dropdown list (CoreList / ScrollBar) nested inside a dropdown still scrolls normally;
                // world map/minimap/avatar/image zoom containers always stay 1 step.
                if (sawScrollable && IsDropdownClass(cur)) return false;
                return true;
            }
            if (IsScrollableControl(cur)) sawScrollable = true;
        }
        return false;
    }

    static ReadOnlySpan<char> ShortClassName(string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return ReadOnlySpan<char>.Empty;
        int dot = fullName.LastIndexOf('.');
        return dot >= 0 ? fullName.AsSpan(dot + 1) : fullName.AsSpan();
    }

    static bool IsExemptNode(Runtime rt, AsDisplayObject node)
    {
        string n = node.name;
        if (n is "m_iconmap" or "m_maxpanel" or "m_imageContainer" or "m_mouseArea")
            return true;
        if (rt != null && node.Parent is AsDisplayObject parent)
        {
            for (var pk = parent.Class; pk != null; pk = pk.Super)
            {
                var pShort = ShortClassName(pk.Name);
                if (pShort.SequenceEqual("WorldMapDialog"))
                {
                    if (ReferenceEquals(node, rt.GetProperty(parent, IconMapName))) return true;
                    break;
                }
                if (pShort.SequenceEqual("InteriorBuildDialog") || pShort.SequenceEqual("InteriorPreviewDialog"))
                {
                    if (ReferenceEquals(node, rt.GetProperty(parent, ImageContainerName))) return true;
                    break;
                }
                if (pShort.SequenceEqual("AvatarController"))
                {
                    if (ReferenceEquals(node, rt.GetProperty(parent, MouseAreaName))) return true;
                    break;
                }
            }
        }
        for (var k = node.Class; k != null; k = k.Super)
        {
            var shortName = ShortClassName(k.Name);
            if (shortName.SequenceEqual("Slider")
                || shortName.SequenceEqual("MinimapDialog")
                || shortName.SequenceEqual("AvatarController")
                || shortName.SequenceEqual("ImageViewer")
                || shortName.SequenceEqual("SystemDropdown")
                || shortName.SequenceEqual("GamePadDropdown"))
                return true;
        }
        return false;
    }

    static bool IsDropdownClass(AsDisplayObject node)
    {
        for (var k = node.Class; k != null; k = k.Super)
        {
            var shortName = ShortClassName(k.Name);
            if (shortName.SequenceEqual("SystemDropdown") || shortName.SequenceEqual("GamePadDropdown"))
                return true;
        }
        return false;
    }

    static bool IsScrollableControl(AsDisplayObject node)
    {
        if (node is AsTextField { mouseWheelEnabled: true }) return true;
        for (var k = node.Class; k != null; k = k.Super)
        {
            var shortName = ShortClassName(k.Name);
            if (shortName.SequenceEqual("CoreList")
                || shortName.SequenceEqual("ScrollBar")
                || shortName.SequenceEqual("ScrollPanel")
                || shortName.SequenceEqual("DungeonScrollPanel"))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Installs a single capture-phase <c>mouseDown</c> listener on <paramref name="player"/>'s stage (zero tree walk
    /// on open, zero per-frame cost) that tunes held <c>ScrollBar</c> arrow buttons right before CLIK
    /// <c>Button.handleMousePress</c> starts its repeat timer: keeps/restores retail 500 ms / 200 ms at Classic (1 line)
    /// and speeds up to <see cref="UiScrollOptions.ScrollbarRepeatDelayMs"/> /
    /// <see cref="UiScrollOptions.ScrollbarRepeatIntervalMs"/> when scroll speed is above Classic.
    /// </summary>
    public static void AttachScrollbarArrowRepeat(Player player, Func<int> scrollSpeed = null)
    {
        if (player?.Stage == null) return;
        var rt = player.RT;
        var fn = new AsPlainFunction(rt, new NativeMethod(
            "scrollbar arrow repeat",
            (_, a) => { OnStageMouseDownCapture(rt, a.Length > 0 ? a[0] : null, scrollSpeed); return null; },
            (_, ev) => { OnStageMouseDownCapture(rt, ev, scrollSpeed); return null; }));
        player.Stage.addEventListener("mouseDown", fn, useCapture: true, priority: 0, useWeakReference: false);
    }

    static readonly Name UpArrowName = Name.Public("upArrow");
    static readonly Name DownArrowName = Name.Public("downArrow");
    static readonly Name RepeatDelayName = Name.Public("repeatDelay");
    static readonly Name RepeatIntervalName = Name.Public("repeatInterval");

    static void OnStageMouseDownCapture(Runtime rt, object ev, Func<int> scrollSpeed)
    {
        if (ev is not AsEvent e || e.target is not AsDisplayObject target) return;
        for (AsDisplayObject cur = target; cur != null; cur = cur.Parent)
        {
            var parent = cur.Parent;
            if (parent == null) break;
            if (IsScrollBar(parent) && IsScrollBarArrow(rt, parent, cur))
            {
                bool faster = scrollSpeed != null && scrollSpeed() > UiScrollOptions.DefaultStep;
                TuneArrowButton(rt, cur, faster);
                return;
            }
        }
    }

    static bool IsScrollBar(AsDisplayObject node)
    {
        for (var k = node.Class; k != null; k = k.Super)
            if (ShortClassName(k.Name).SequenceEqual("ScrollBar")) return true;
        return false;
    }

    static bool IsScrollBarArrow(Runtime rt, AsDisplayObject scrollBar, AsDisplayObject child)
    {
        if (child.name is "upArrow" or "downArrow") return true;
        if (ReferenceEquals(child, rt.GetProperty(scrollBar, UpArrowName))) return true;
        if (ReferenceEquals(child, rt.GetProperty(scrollBar, DownArrowName))) return true;
        return false;
    }

    static void TuneArrowButton(Runtime rt, AsDisplayObject button, bool faster)
    {
        double targetDelay = faster ? UiScrollOptions.ScrollbarRepeatDelayMs : UiScrollOptions.RetailScrollbarRepeatDelayMs;
        double targetInterval = faster ? UiScrollOptions.ScrollbarRepeatIntervalMs : UiScrollOptions.RetailScrollbarRepeatIntervalMs;
        double delay = Rt.ToNumber(rt.GetProperty(button, RepeatDelayName));
        if (!double.IsNaN(delay) && Math.Abs(delay - targetDelay) > 0.1)
            rt.SetProperty(button, RepeatDelayName, targetDelay);
        double interval = Rt.ToNumber(rt.GetProperty(button, RepeatIntervalName));
        if (!double.IsNaN(interval) && Math.Abs(interval - targetInterval) > 0.1)
            rt.SetProperty(button, RepeatIntervalName, targetInterval);
    }
}
