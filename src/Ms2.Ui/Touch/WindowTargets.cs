using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Touch;

/// <summary>What is at a point of a window, in its movie's units. <see cref="Row"/>: how far one wheel step moves what scrolls there,
/// 0 when nothing does. <see cref="Off"/>: a disabled button is there.</summary>
public readonly record struct WindowLook(FingerHit Hit, FingerSpot Spot, double Row = 0, bool Double = false, bool Right = false, bool Off = false);

/// <summary>
/// Port extension, not in the client: what a finger finds in a movie's window. The movies say it themselves: a button, slot or row
/// listens for the mouse, a list has a row height, a slot is an IDragSlot. A disabled button has its mouse off: it is found by itself (<see cref="OffButtonAt"/>).
/// </summary>
public static class WindowTargets
{
    /// <summary>The wheel step of a panel that does not say how far it goes.</summary>
    public const double PanelRow = 30;
    const double OptionsRow = 10;   // UiScrollPolicy.OptionsPageSteps: one position is 10 px of the page

    static readonly string[] PressEvents = { "mouseDown", "mouseUp", "click", "doubleClick", "buttonClick", "buttonPress" };
    static readonly string[] RightEvents = { "rightClick", "rightMouseDown", "rightMouseUp" };
    /// <summary>The classes that read the right button themselves (Main.useRClickEvent's list, <see cref="Player"/>).</summary>
    static readonly string[] RightClasses =
        { "RClickDropdown", "ButtonBar", "SkillRenderer", "ComponentRenderer", "GroupMessengerUserRenderer", "CubeRenderer" };
    static readonly Name RowHeight = Name.Public("rowHeight"), Container = Name.Public("container"),
        WheelMoveSize = Name.Public("wheelMoveSize"), Enabled = Name.Public("enabled");

    /// <summary>The object takes a press.</summary>
    public static bool IsTarget(AsDisplayObject o)
    {
        if (o is AsTextField { type: "input" }) return true;
        if (o is not AsInteractiveObject { mouseEnabled: true }) return false;
        return o is AsSprite { buttonMode: true } || Listens(o, PressEvents);
    }

    static bool Listens(AsDisplayObject o, string[] types)
    {
        foreach (var t in types) if (o.hasEventListener(t)) return true;
        return false;
    }

    static bool IsAny(AsDisplayObject o, string[] classes)
    {
        foreach (var c in classes) if (UiScrollPolicy.HasClass(o, c)) return true;
        return false;
    }

    // parts of a name that say so wherever they stand, and words that do so only as a whole (dropDown and token are neither)
    static readonly string[] RiskyParts =
    {
        "buy", "sell", "purchase", "delete", "remove", "destroy", "dismantle", "decompos", "charge", "merat", "confirm", "enchant", "upgrade",
        "reset", "extend", "expand", "unlock", "abandon", "giveup", "withdraw", "deposit", "disband",
        "craft", "contract", "donate", "shuffle", "gift", "price", "taxi", "paidpass", "openbutton", "randomsale", "resale", "stopsale", "repack",
        "newdraw", "rollback", "clearcontent", "exitgame", "createguild", "btnlock", "distribute", "changename", "namechange", "rename",
    };
    static readonly HashSet<string> RiskyWords = new(StringComparer.OrdinalIgnoreCase)
        { "ok", "yes", "pay", "leave", "kick", "break", "accept", "drop", "payment", "expel", "del", "init", "initialize",
          "create", "make", "merge", "action", "reject", "register", "renew", "upload", "send" };
    // in these windows every button is a decision, and their names are numbers
    static bool IsRiskyMovie(string movie) => string.Equals(movie, "uimessagebox", StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(movie, "uirevivaldialog", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of a button that spends, sells, destroys or gives something up. A finger beside it does not press it. The
    /// label is in the player's language, the object's name is not.</summary>
    public static bool IsRiskyName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var part in RiskyParts) if (name.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        for (int i = 0; i < name.Length;)
        {
            if (!char.IsLetter(name[i])) { i++; continue; }
            int from = i++;
            while (i < name.Length && char.IsLetter(name[i]) && !(char.IsUpper(name[i]) && char.IsLower(name[i - 1]))) i++;
            if (!RiskyWords.Contains(name[from..i])) continue;
            // m_dropDown is a list that opens
            if (!(name.AsSpan(from, i - from).Equals("drop", StringComparison.OrdinalIgnoreCase) && name.AsSpan(i).StartsWith("Down"))) return true;
        }
        return false;
    }

    /// <summary>The button, slot or row a press at a point of the stage reaches, null when it reaches the window's own ground.</summary>
    public static AsDisplayObject TargetAt(Player p, AsDisplayObject window, double x, double y) => TargetOf(p.MouseTarget(x, y), window);

    static AsDisplayObject TargetOf(AsDisplayObject hit, AsDisplayObject window)
    {
        RectD all = default;
        for (var o = hit; o != null && o != window; o = o.Parent)
        {
            if (!IsTarget(o)) continue;
            if (all.W <= 0) all = window.GetBounds(null);
            var b = o.GetBounds(null);
            // a panel listens for the press that brings its window to the front
            return b.W * b.H > all.W * all.H * 0.5 ? null : o;
        }
        return null;
    }

    /// <summary>What lies under the finger is the picture of a figure, not a button on it: every movie with one (AvatarController) calls it
    /// m_mouseArea and turns it with the right button.</summary>
    static bool OnFigure(AsDisplayObject hit, AsDisplayObject target, AsDisplayObject window)
    {
        for (var o = hit; o != null && o != window; o = o.Parent)
        {
            if (o.name == "m_mouseArea" && Listens(o, RightEvents)) return true;
            if (o == target) return false;
        }
        return false;
    }

    /// <summary>The object does something of its own on a double click. Every CLIK button listens for it only to take a fast second click.</summary>
    static bool HasOwnDouble(AsDisplayObject o) =>
        o.hasEventListener("doubleClick") && !UiScrollPolicy.HasClass(o, "Button") && !UiScrollPolicy.HasClass(o, "ListItemRendererExtend");

    // the one button of all movies, beside those of the scroll bars and steppers, that repeats while the mouse holds it (MyInfoDialog.m_repeatAddStatTimer)
    const string StatPlus = "myinfo_button_statpoint_plus";

    public static WindowLook At(Player p, AsDisplayObject window, string movie, double x, double y)
    {
        var hit = p.MouseTarget(x, y);
        if (hit == null || window == null) return default;
        var target = TargetOf(hit, window);
        // the left button moves the picture in the design window only
        if (OnFigure(hit, target, window))
            return new WindowLook(FingerHit.None, movie == "uiugcitemeditdialog" ? FingerSpot.TurnMove : FingerSpot.Turn);
        var slotType = p.RT.GetClass(UiStage.DragSlotInterface);
        bool handle = false, slot = false, twice = false, own = false, right = false;
        double row = 0;
        int up = 0;
        for (AsDisplayObject o = hit; o != null && up < 64; o = o.Parent, up++)
        {
            if (UiScrollPolicy.IsScrollBar(o) || UiScrollPolicy.HasClass(o, "Slider") || UiScrollPolicy.HasClass(o, "NumericStepper") || UiScrollPolicy.HasClass(o, StatPlus)) handle = true;
            if (slotType != null && p.RT.IsType(o, slotType)) slot = true;
            if (o != window && target != null)
            {
                twice |= o.hasEventListener("itemDoubleClick");
                // the list itself listens on every row it has, and tells nobody unless asked (itemDoubleClick)
                if (UiScrollPolicy.HasClass(o, "CoreList")) own = false;
                else own |= HasOwnDouble(o);
                right |= Listens(o, RightEvents) || IsAny(o, RightClasses);
            }
            if (o == window) break;
        }
        if (!handle) row = RowAt(p, hit, window);
        var risk = target == null ? FingerHit.None : IsRiskyMovie(movie) || IsRiskyName(target.name)
            ? FingerHit.Risky : FingerHit.Target;
        return new WindowLook(risk, handle ? FingerSpot.Handle : slot ? FingerSpot.Slot : FingerSpot.Plain, row,
            target != null && (slot || (twice || own) && hit is AsInteractiveObject { doubleClickEnabled: true }), target != null && (slot || right),
            target == null && OffButtonAt(p, window, hit, x, y));
    }

    /// <summary>A disabled button is shown at the point. The mouse goes through it to <paramref name="hit"/>, so what is drawn above that
    /// is searched, topmost first.</summary>
    static bool OffButtonAt(Player p, AsDisplayObject window, AsDisplayObject hit, double x, double y) => OffButton(p, window, hit, x, y) == true;

    /// <summary>True at a disabled button, false at what the mouse hits, null when neither is in <paramref name="o"/>.</summary>
    static bool? OffButton(Player p, AsDisplayObject o, AsDisplayObject hit, double x, double y)
    {
        if (!o.IsVisible || !o.CoversPoint(x, y)) return null;
        if (o is AsInteractiveObject { mouseEnabled: false } && UiScrollPolicy.HasClass(o, "Button") && !Rt.ToBoolean(p.RT.GetProperty(o, Enabled))) return true;
        if (o is AsContainer c)
            for (int i = c.numChildren - 1; i >= 0; i--)
                if (OffButton(p, c.getChildAt(i), hit, x, y) is { } found) return found;
        return o == hit ? false : null;
    }

    /// <summary>How far one wheel step moves what is under <paramref name="hit"/>, in units of the stage.</summary>
    static double RowAt(Player p, AsDisplayObject hit, AsDisplayObject window)
    {
        if (UiScrollPolicy.IsOptionsPageTarget(hit)) return High(hit, OptionsRow);
        if (UiScrollPolicy.IsScrollExempt(hit)) return 0;
        for (var o = hit; o != null; o = o.Parent)
        {
            if (o is AsTextField { mouseWheelEnabled: true } f)
            {
                if (f.maxScrollV > 1) return High(f, Math.Max(f.getLineMetrics(0)?.height ?? 0, 8));
            }
            else if (UiScrollPolicy.HasClass(o, "CoreList"))
            {
                if (RowsApart(p, o) is > 0 and var apart) return apart;
                double h = Rt.ToNumber(p.RT.GetProperty(o, RowHeight));
                return High(o, h > 1 && h < 1000 ? h : PanelRow);
            }
            else if (UiScrollPolicy.IsScrollableControl(o) || o.hasEventListener("mouseWheel")) return High(o, PanelStep(p, o));
            if (o == window) break;
        }
        return 0;
    }

    /// <summary>The wheel step a panel names itself: ScrollPanel.wheelMoveSize, and TalkScript's own m_lineHeight for the talk, whose
    /// inner container takes the wheel.</summary>
    static double PanelStep(Player p, AsDisplayObject panel)
    {
        double step = 0;
        if (UiScrollPolicy.HasClass(panel, "ScrollPanel")) step = Rt.ToNumber(p.RT.GetProperty(panel, WheelMoveSize));
        else if (panel.Parent is { } script && UiScrollPolicy.HasClass(script, "TalkScript")
            && UiController.TryFindSlot(script, "m_lineHeight", out var line)) step = Rt.ToNumber(p.RT.GetProperty(script, line));
        return step > 1 && step < 1000 ? step : PanelRow;
    }

    /// <summary>The distance between two drawn rows of a list, 0 when it shows fewer than two. The rows stand in a container that takes the
    /// list's own scale back, so the list's rowHeight under its matrix is not how far they are apart.</summary>
    static double RowsApart(Player p, AsDisplayObject list)
    {
        if (p.RT.GetProperty(list, Container) is not AsContainer { Children.Count: > 1 } rows) return 0;
        var tops = new List<double>(rows.Children.Count);
        foreach (var row in rows.Children)
            if (row.visible) tops.Add(row.ToGlobalMatrix().Apply(0, 0).Item2);
        tops.Sort();
        double apart = 0;
        for (int i = 1; i < tops.Count; i++)
            if (tops[i] - tops[i - 1] is > 1 and var gap && (apart == 0 || gap < apart)) apart = gap;
        return apart;
    }

    static double High(AsDisplayObject o, double height)
    {
        var m = o.ToGlobalMatrix();
        var (x0, y0) = m.Apply(0, 0);
        var (x1, y1) = m.Apply(0, height);
        return Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
    }
}
