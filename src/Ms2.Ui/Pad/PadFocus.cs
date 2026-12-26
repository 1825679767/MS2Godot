namespace Ms2.Ui.Pad;

/// <summary>What the pad asks of the focused window in one frame.</summary>
public enum PadAct { None, Confirm, Cancel, Menu, Lift, TabBefore, TabAfter, CategoryBefore, CategoryAfter }

/// <summary>The buttons a label names; the game knows which key of the pad each one is.</summary>
public enum PadSign { Confirm, Adjust, Cancel, Menu, Lift, Tabs, Categories, Window }
public readonly record struct PadLabel(PadSign Sign, string Word);

/// <summary>
/// Port extension, not in the client (whose dialogs are used with the pad's mouse cursor; only its pad menu, its question boxes and the
/// npc talk take the d-pad): the place of the pad's focus in the windows drawn by the engine. One for all of them: it moves the focus over
/// the places a window names, keeps it on its place while the window scrolls or is filled again, opens the list of an item, carries an
/// item from slot to slot and calls the window's own methods (<see cref="IPadWindow"/>). It draws nothing: <see cref="Version"/> goes up
/// when what is seen of it changes. A frame without a change costs no memory.
/// </summary>
public sealed class PadFocus
{
    /// <summary>The window with the focus, null for none.</summary>
    public IPadWindow Window { get; private set; }
    /// <summary>The place the focus is on. Not there (<see cref="On"/>) in a window without a place.</summary>
    public PadPart At { get; private set; }
    public bool On { get; private set; }
    /// <summary>The mark shows. The mouse or a finger hides it; the pad's next press brings it back where it was.</summary>
    public bool Shown { get; private set; }
    /// <summary>The list over the window.</summary>
    public readonly PadMenu Menu = new();
    /// <summary>Goes up when the mark, the list, the carried item or the words of the buttons change.</summary>
    public int Version { get; private set; }

    /// <summary>The slot an item is carried from (null: none), and the window it is of.</summary>
    public string Lifted { get; private set; }
    public IPadWindow LiftedFrom { get; private set; }
    /// <summary>The picture of the carried item.</summary>
    public string LiftedIcon { get; private set; }
    long liftedItem;

    object page;
    /// <summary>The place the focus had in the window it left while that stayed open (for a question, or to go to the next one).</summary>
    (IPadWindow Window, object Page, PadPart At) stood;
    /// <summary>A question that came by itself takes no answer for this long: the press was meant for what was there before.</summary>
    public const double AnswerWait = 0.35;
    double deaf;
    /// <summary>What the player saw on the focused place. When something else comes there, or the place goes and the focus with it to
    /// another one, a press of that moment was meant for what was there: for <see cref="AnswerWait"/> nothing is confirmed or picked up.</summary>
    long thing;
    double strange;
    // what the player has just put on the focused place: its coming is no surprise
    long coming = -1;
    // nothing was done in the window yet: when what it is for comes after it (the letters of the mailbox), the focus goes there
    bool untouched;

    readonly PadParts parts = new();
    readonly PadRepeat steps = new(), scrolls = new();

    public void Changed() => Version++;

    // ---- which window

    /// <summary>The focus goes into a window: back on its place there when it only left it for another one, else on its first.</summary>
    /// <param name="shown">The mark shows at once; else the pad's next press brings it.</param>
    /// <param name="asked">The player sent it there; else the first moment takes no confirm (<see cref="AnswerWait"/>).</param>
    public void Enter(IPadWindow window, bool shown = true, bool asked = false)
    {
        if (window == Window) { if (shown) Show(); return; }
        Release();
        var back = window != null && window == stood.Window ? stood : default;
        // a question is not come back to, and the window under it is
        if (Window is { TakesAll: false }) stood = On && Window.TakesPad ? (Window, page, At) : default;
        Window = window;
        On = false;
        Shown = shown && window != null;
        steps.Rest();
        scrolls.Rest();
        Version++;
        if (window == null) { PutBack(); return; }
        // a question is answered with empty hands
        if (window.TakesAll) PutBack();
        if (shown) window.BringForward();
        page = window.Page;
        deaf = window.TakesAll ? AnswerWait : 0;
        strange = asked ? 0 : AnswerWait;
        List();
        var (kind, index) = window.FirstPlace;
        int at = parts.Find(kind, index);
        if (back.Window != null && Equals(back.Page, page) && parts.Count > 0)
            at = parts.Find(back.At.Kind, back.At.Index) is >= 0 and var there ? there : parts.InsteadOf(back.At);
        untouched = back.Window == null;
        if (at < 0 && parts.Count > 0) at = 0;
        if (at >= 0) Stand(parts[at]);
    }

    /// <summary>No window has the focus. What was carried stays where it was.</summary>
    public void Leave() => Enter(null);

    void Release()
    {
        Menu.Close();
        if (Window != null && Shown) Window.FocusGone();
    }

    /// <summary>The mouse, a finger or a key is used: the mark goes at once, the place is kept.</summary>
    public void Hide()
    {
        if (!Shown) return;
        Menu.Close();
        PutBack();
        Shown = false;
        Version++;
        Window?.FocusGone();
    }

    /// <summary>The pad is used again. True when the mark was hidden: that press only brings it back.</summary>
    public bool Show()
    {
        if (Shown || Window == null) return false;
        Shown = true;
        steps.Rest();
        scrolls.Rest();
        Version++;
        Window.BringForward();
        Refresh();
        if (On) Window.FocusOn(At);
        return true;
    }

    /// <summary>What a tooltip compares with has changed: the focused place shows its own anew.</summary>
    public void Renew()
    {
        if (!Shown || !On || Lifted != null) return;
        Window.FocusGone();
        Window.FocusOn(At);
    }

    // ---- the places

    void List() { parts.Clear(); Window.ListPlaces(parts); }

    /// <summary>Asks the window for its places again: the focus stays on its place where that went, or goes to the nearest one when
    /// the window has it no longer.</summary>
    public void Refresh()
    {
        if (Window == null) return;
        if (Window.Page is var now && now != page)
        {
            Menu.Close();
            (page, On, deaf) = (now, false, Window.TakesAll ? AnswerWait : 0);
        }
        List();
        if (parts.Count == 0)
        {
            if (!On) return;
            On = false;
            Version++;
            Window.FocusGone();
            return;
        }
        if (!On)
        {
            var (kind, index) = Window.FirstPlace;
            Stand(parts[Math.Max(0, parts.Find(kind, index))]);
            return;
        }
        if (untouched && Window.FirstPlace is var first && first.Kind != At.Kind && parts.Find(first.Kind, first.Index) is >= 0 and var come)
        {
            strange = AnswerWait;
            Stand(parts[come]);
            return;
        }
        int at = parts.Find(At.Kind, At.Index);
        long holds = at >= 0 ? Window.ThingAt(parts[at]) : 0;
        if (at < 0 || holds != thing)
        {
            Menu.Close();
            if (thing != 0 && Window.PlaceOf(At.Kind, thing) is >= 0 and var moved && parts.Find(At.Kind, moved) is >= 0 and var there)
            {
                Stand(parts[there]);
                return;
            }
            strange = at >= 0 && holds == coming ? 0 : AnswerWait;
            if (at < 0) { Stand(parts[parts.InsteadOf(At)]); return; }
            thing = holds;
            Version++;
        }
        if (parts[at] == At) return;
        Take(parts[at]);        // it moved: the same place, so its light and tooltip stay
        Version++;
        if (Shown) Window.FocusOn(At);
    }

    void Stand(PadPart place, bool onTheWay = false)
    {
        aimed &= onTheWay;
        At = place;
        On = true;
        Version++;
        thing = Window.ThingAt(place);
        coming = -1;
        if (!Shown) return;
        Window.FocusOn(place);
        // the window may have gone there
        List();
        if (parts.Find(place.Kind, place.Index) is >= 0 and var at) Take(parts[at]);
    }

    // the row or column a way began in, and whether that way goes up and down
    double aim;
    bool aimUp, aimed;

    /// <summary>The focused place as it lies now.</summary>
    void Take(in PadPart now)
    {
        aim += aimUp ? now.MiddleX - At.MiddleX : now.MiddleY - At.MiddleY;
        At = now;
    }

    /// <summary>Puts the focus on a place by name, for a window that opens something of its own.</summary>
    public bool StandOn(int kind, int index)
    {
        untouched = false;
        if (Window == null) return false;
        List();
        if (parts.Find(kind, index) is not (>= 0 and var at)) return false;
        Stand(parts[at]);
        return true;
    }

    /// <summary>Moves the focus one place: in its area, scrolling it along, then to another area, then round to the far side.</summary>
    public bool Move(int dx, int dy)
    {
        untouched = false;
        if (Menu.Open) { if (dy != 0) { Menu.Move(dy); Version++; } return dy != 0; }
        if (Window == null) return false;
        Refresh();
        if (!On) return false;
        if (dx != 0 && Lifted == null && Window.Adjust(At, dx)) { Refresh(); Version++; return true; }
        var from = At;
        if (!aimed || aimUp != (dy != 0)) (aim, aimUp, aimed) = (dy != 0 ? from.MiddleX : from.MiddleY, dy != 0, true);
        int next = parts.Next(from, dx, dy, true, aim);
        if (next < 0 && dy != 0)
        {
            var area = parts.AreaOf(from.Area);
            if (dy > 0 ? area.Below : area.Above)
            {
                if (!Window.Scroll(from, dy)) return false;
                // the row that came in is one step on from where the focus stood
                List();
                if (parts.Find(from.Kind, from.Index) is >= 0 and var stood) next = parts.Next(parts[stood], dx, dy, true, aim);
                if (next < 0) next = parts.Nearest(from.MiddleX, from.MiddleY, from.Area);
            }
        }
        if (next < 0) next = parts.Next(from, dx, dy, false, aim);
        if (next < 0) next = parts.Around(from, dx, dy);
        if (next < 0) return false;
        Stand(parts[next], true);
        return true;
    }

    /// <summary>The right stick: the rows move, the focus stays among those that show.</summary>
    public bool Roll(int rows)
    {
        untouched = false;
        if (Menu.Open) { Menu.Move(rows); Version++; return true; }
        if (Window == null || !On || !Window.Scroll(At, rows)) return false;
        // where the same place on the screen is now
        var from = At;
        List();
        int at = parts.Nearest(from.MiddleX, from.MiddleY, Math.Min(from.Area, parts.Areas - 1));
        if (at >= 0) Stand(parts[at]);
        return true;
    }

    // ---- the buttons

    /// <summary>One press of a button. True: it did something here. A cancel that is not taken closes the window as the game's cancel does.</summary>
    public bool Act(PadAct act)
    {
        untouched = false;
        if (Window is not { } window) return false;
        if (Menu.Open)
        {
            bool done = act switch
            {
                PadAct.Confirm => Menu.Choose(),
                PadAct.Cancel or PadAct.Menu => Close(),
                _ => false,
            };
            Version++;
            return done || act == PadAct.Cancel;
        }
        Refresh();
        switch (act)
        {
            case PadAct.Cancel:
                if (Lifted != null) { PutBack(); return true; }
                if (deaf > 0) return true;
                if (!window.Cancel()) return false;
                Version++;
                return true;
            case PadAct.Confirm:
                if (!On || deaf > 0 || strange > 0) return false;
                if (Lifted != null) return Put();
                if (window.WordFor(At) == null) return false;
                window.Confirm(At, Menu);
                Version++;
                return true;
            case PadAct.Menu:
                if (!On || Lifted != null) return false;
                window.FillMenu(At, Menu.Begin(""));
                Version++;
                return Menu.Show();
            case PadAct.Lift:
                if (!On || strange > 0) return false;
                return Lifted != null ? Put() : PickUp();
            case PadAct.TabBefore or PadAct.TabAfter:
                return Stepped(window.StepTab(act == PadAct.TabAfter ? 1 : -1));
            case PadAct.CategoryBefore or PadAct.CategoryAfter:
                return Stepped(window.StepCategory(act == PadAct.CategoryAfter ? 1 : -1));
        }
        return false;
    }

    bool Close() { Menu.Close(); return true; }
    // the player asked for the other page: what lies on the place there is no surprise
    bool Stepped(bool done)
    {
        if (!done) return false;
        Version++;
        double before = strange;
        Refresh();
        strange = before;
        return true;
    }

    // ---- an item carried from slot to slot

    bool PickUp()
    {
        if (Window.ItemSlot(At) is not { } slot || Window.ItemIn(slot) is not (not 0 and var item)) return false;
        (Lifted, LiftedFrom, liftedItem, LiftedIcon) = (slot, Window, item, Window.IconIn(slot));
        Window.Lift(slot);
        Version++;
        return true;
    }

    /// <summary>Puts the carried item on the focused slot. Its slot must still hold it: another item that took its place stays.</summary>
    bool Put()
    {
        if (Window.DropSlot(At) is not { } to) return false;
        var (from, window, item) = (Lifted, LiftedFrom, liftedItem);
        PutBack();
        if ((from != to || window != Window) && window.TakesPad && window.ItemIn(from) == item)
        {
            coming = item;
            Window.PutDown(from, to);
        }
        return true;
    }

    void PutBack()
    {
        if (Lifted == null) return;
        var from = LiftedFrom;
        (Lifted, LiftedFrom, liftedItem) = (null, null, 0);
        from.Lift(null);
        Version++;
    }

    // ---- the labels

    // what the labels said of the focused place last, and the window's drawing that was looked at for it
    (string Word, bool Adjusts, bool Menu) said;
    int drawings;

    (string, bool, bool) Says() => On ? (Window.WordFor(At), Window.Adjusts(At), Window.HasMenu(At)) : default;

    /// <summary>The place is the same, but a button on it stopped working or works again: the labels are to say so. The words are asked
    /// for only after the window was drawn anew.</summary>
    void Reword()
    {
        if (Window.Drawings == drawings) return;
        drawings = Window.Drawings;
        if (Says() != said) Version++;
    }

    /// <summary>What the buttons do now, in the order they are shown.</summary>
    /// <param name="own">A word of the pad's own.</param>
    /// <param name="windows">How many windows the focus can go to.</param>
    public void Labels(List<PadLabel> into, Func<string, string> own, int windows)
    {
        into.Clear();
        if (Window is not { } window || !Shown) return;
        said = Says();
        if (Menu.Open)
        {
            if (Menu.Lines[Menu.At].Why == null) into.Add(new(PadSign.Confirm, own("choose")));
            into.Add(new(PadSign.Cancel, own("back")));
            return;
        }
        if (Lifted != null)
        {
            if (On && window.DropSlot(At) != null) into.Add(new(PadSign.Confirm, own("put")));
            into.Add(new(PadSign.Cancel, own("back")));
        }
        else
        {
            if (On && window.WordFor(At) is { Length: > 0 } word) into.Add(new(PadSign.Confirm, word));
            if (On && window.Adjusts(At)) into.Add(new(PadSign.Adjust, own("change")));
            into.Add(new(PadSign.Cancel, own(window.TakesAll ? "back" : "close")));
            if (On && window.HasMenu(At)) into.Add(new(PadSign.Menu, own("more")));
            if (On && window.ItemSlot(At) is { } slot && window.ItemIn(slot) != 0) into.Add(new(PadSign.Lift, own("move")));
        }
        if (window.HasTabs) into.Add(new(PadSign.Tabs, own("tabs")));
        if (window.HasCategories) into.Add(new(PadSign.Categories, own("categories")));
        if (windows > 1 && !window.TakesAll) into.Add(new(PadSign.Window, own("window")));
    }

    // ---- a frame

    /// <summary>One frame with the focus shown: the held direction and the right stick repeat, the place follows the window.</summary>
    /// <param name="dx">The held direction, -1, 0 or 1.</param>
    /// <param name="roll">The right stick up or down: rows a step, -1, 0 or 1.</param>
    public void Tick(int dx, int dy, int roll, double seconds)
    {
        if (Window == null || !Shown) return;
        // a long frame is no time to look at what came
        double seen = Math.Min(seconds, FrontEndPad.NavMaxFrame);
        if (deaf > 0) deaf -= seen;
        if (strange > 0) strange -= seen;
        if (Lifted != null && (!LiftedFrom.TakesPad || LiftedFrom.ItemIn(Lifted) != liftedItem)) PutBack();
        if (steps.Step(dx + 4 * dy, seconds)) Move(dy == 0 ? dx : 0, dy);
        if (scrolls.Step(roll, seconds)) Roll(roll);
        Refresh();
        Reword();
    }
}

/// <summary>A held direction: at once, after a wait, then again and again (<see cref="FrontEndPad"/>'s times).</summary>
public sealed class PadRepeat
{
    int held;
    double wait;
    bool resting;

    /// <summary>What is held now does nothing until it is let go: it was pressed for something else.</summary>
    public void Rest() => (held, resting) = (0, true);

    public bool Step(int direction, double seconds)
    {
        if (resting && direction != 0) return false;
        resting = false;
        if (direction == 0) { held = 0; return false; }
        if (direction != held) { (held, wait) = (direction, FrontEndPad.NavInitialDelay); return true; }
        wait -= Math.Min(seconds, FrontEndPad.NavMaxFrame);
        if (wait > 0) return false;
        wait += FrontEndPad.NavRepeatInterval;
        return true;
    }
}
