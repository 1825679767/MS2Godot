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
    /// zoom/resize/slider/non-scroll targets; over an options page <see cref="OptionsPageNotchSteps"/> steps. The pointer
    /// is hit-tested once per notch here (and once more per further options page step). Returns the number of wheel steps
    /// dispatched.
    /// </summary>
    public static int DispatchWheel(Player player, int sign, int linesPerNotch)
    {
        if (player == null || sign == 0) return 0;
        int dir = sign > 0 ? 1 : -1;
        var target = player.MouseTarget(player.MouseX, player.MouseY);
        if (IsOptionsPageTarget(target)) return DispatchOptionsPage(player, dir, linesPerNotch);
        int steps = linesPerNotch <= 1 ? 1 : EffectiveSteps(target, linesPerNotch);
        for (int i = 0; i < steps; i++)
            player.Wheel(dir);
        return steps;
    }

    /// <summary>
    /// Wheel steps per notch over a page of the options dialog at the Classic, 2 and 3 line speeds. The movie's own
    /// GameOptionTab.handleScroll moves its scroll bar by one position per notch and one position is 10 px of the page
    /// (tab y = -10 * position), so a notch moves a third of one row and a long page needs dozens of notches. A page row
    /// is about 30 px, so 9 positions (90 px) is about 3 rows per notch (riyukuro/MS2Godot#243). Retail deviation,
    /// options pages only: other lists keep the client's one row per notch.
    /// </summary>
    public const int OptionsPageSteps = 9;

    /// <summary>Scroll bar positions in one row of an options page (a row is about 30 px, a position 10 px).</summary>
    public const int OptionsRowPositions = 3;

    /// <summary>
    /// Wheel steps per notch over an options page at <paramref name="linesPerNotch"/>: the chosen lines as page rows,
    /// never fewer than <see cref="OptionsPageSteps"/> (Classic, 2 and 3 lines give 3 rows, 5 lines give 5 rows).
    /// </summary>
    public static int OptionsPageNotchSteps(int linesPerNotch) => Math.Max(OptionsPageSteps, OptionsRowPositions * linesPerNotch);

    // Each step moves the page under the pointer; once a list, scroll bar or text field of the page (or nothing of the
    // dialog) comes under it, the rest of the notch stops, so that control never takes the page's step.
    static int DispatchOptionsPage(Player player, int dir, int linesPerNotch)
    {
        int steps = OptionsPageNotchSteps(linesPerNotch);
        player.Wheel(dir);
        int sent = 1;
        while (sent < steps && IsOptionsPageTarget(player.MouseTarget(player.MouseX, player.MouseY)))
        {
            player.Wheel(dir);
            sent++;
        }
        return sent;
    }

    /// <summary>
    /// True when <paramref name="target"/> sits on an options dialog page (a GameOptionTab, the client's or one of our
    /// own) or elsewhere on the options dialog (GameOptionDialog: the page's empty space between rows hits the dialog's
    /// own body symbol, not a row) and no scrollable control of its own (a list, scroll bar or text field) lies between it
    /// and the page or dialog, so the wheel scrolls the page. The dialog's own scroll bar beside the page counts as the
    /// page while the page drives it: its notch takes the page step too. Off the page (the side lists, the buttons) the
    /// movie's handleScroll drops each step on its hitTestPoint check, as it drops the client's single step. A slider has
    /// no wheel handler in the options movie, so the page scrolls over it as well (the wheel never changes its value).
    /// </summary>
    public static bool IsOptionsPageTarget(AsDisplayObject target)
    {
        for (var cur = target; cur != null; cur = cur.Parent) if (pages.TryGetValue(cur, out var there)) return there();
        for (AsDisplayObject cur = target; cur != null; cur = cur.Parent)
        {
            // a label has the wheel enabled but nothing to scroll: only a text field that scrolls keeps the wheel
            if (cur is AsTextField tf ? tf.mouseWheelEnabled && tf.maxScrollV > 1 : IsScrollableControl(cur))
                return IsOptionsDialogScrollBar(cur);
            if (IsOptionsPageClass(cur)) return true;
        }
        return false;
    }

    // GameOptionTab is a page, GameOptionDialog the dialog around it
    static bool IsOptionsPageClass(AsDisplayObject node)
    {
        for (var k = node.Class; k != null; k = k.Super)
        {
            var shortName = ShortClassName(k.Name);
            if (shortName.SequenceEqual("GameOptionTab") || shortName.SequenceEqual("GameOptionDialog")) return true;
        }
        return false;
    }

    static readonly Name FocusTargetName = Name.Public("focusTarget");

    // The options dialog's own scroll bar (its m_scrollBar, beside the page) moves the page while the page drives it: a
    // notch over it then takes the page step, as a notch over the page does (riyukuro/MS2Godot#243). The bar's own
    // MOUSE_WHEEL handler moves it one position per step and the page follows it. The movie hands the same bar to the
    // Controls key list (its focusTarget is then m_keyList, else the shown GameOptionTab): there it scrolls the list and
    // keeps the list's step. A scroll bar of any other dialog keeps its client step.
    static bool IsOptionsDialogScrollBar(AsDisplayObject node) =>
        node.Parent is { } parent && node.name == "m_scrollBar" && IsScrollBar(node) && HasClass(parent, "GameOptionDialog")
        && node.Class?.Runtime?.GetProperty(node, FocusTargetName) is AsDisplayObject owner && HasClass(owner, "GameOptionTab");

    internal static bool HasClass(AsDisplayObject node, string shortClassName)
    {
        for (var k = node.Class; k != null; k = k.Super)
            if (ShortClassName(k.Name).SequenceEqual(shortClassName)) return true;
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
        return EffectiveSteps(player.MouseTarget(player.MouseX, player.MouseY), linesPerNotch);
    }

    static int EffectiveSteps(AsDisplayObject target, int linesPerNotch)
    {
        if (target == null || linesPerNotch <= 1) return 1;
        return IsScrollExempt(target) ? 1 : linesPerNotch;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AsDisplayObject, Func<bool>> zooming = new(), pages = new();

    /// <summary>An options window drawn by the game: <paramref name="there"/> says whether a page of rows is under the mouse.</summary>
    public static void PagesWhere(AsDisplayObject window, Func<bool> there) => pages.AddOrUpdate(window, there);

    /// <summary>A window drawn by the game is one object for its lists and what zooms: <paramref name="zooms"/> says whether the wheel zooms
    /// where the mouse is, which keeps 1 step per notch.</summary>
    public static void ZoomsWhere(AsDisplayObject window, Func<bool> zooms) => zooming.AddOrUpdate(window, zooms);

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

    internal static ReadOnlySpan<char> ShortClassName(string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return ReadOnlySpan<char>.Empty;
        int dot = fullName.LastIndexOf('.');
        return dot >= 0 ? fullName.AsSpan(dot + 1) : fullName.AsSpan();
    }

    static bool IsExemptNode(Runtime rt, AsDisplayObject node)
    {
        if (zooming.TryGetValue(node, out var zooms) && zooms()) return true;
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

    internal static bool IsScrollableControl(AsDisplayObject node)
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

    public static bool IsScrollBar(AsDisplayObject node)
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
