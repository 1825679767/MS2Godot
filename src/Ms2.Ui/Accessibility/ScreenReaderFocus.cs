using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Accessibility;

/// <summary>What a key does to the screen reader's focus (the game maps keys and pad buttons to these).</summary>
public enum ReaderKey : byte { Next, Previous, Activate, Increase, Decrease, Repeat }

/// <summary>Where a reader key came from: a key, the Tab key (the movie's own focus key) or a pad button.</summary>
public enum KeyFrom : byte { Key, Tab, Pad }

/// <summary>
/// The screen reader's focus over one window (no Godot): the window's controls from <see cref="UiReader"/>, the focused
/// one, moving the focus, pressing the focused control and stepping a slider, with the line to speak for each. The
/// focused control is shown as the mouse being over it (its hover look), and an input field also gets the movie's text
/// focus, so typed keys go into it. While a text field has the keyboard (the reader's own field, a field the user clicked,
/// the chat line) its keys stay the field's.
/// </summary>
public sealed class ScreenReaderFocus
{
    readonly List<ReaderItem> items = new();
    readonly List<ReaderItem> fresh = new();
    UiReader reader;
    AsDisplayObject root;
    string pressedLine;
    long marks = -1;
    ulong signature;
    int wait;
    // the movie's text focus last seen (a click into a field moves the reader there)
    object followed;
    // Tab passed on to the movie from the reader's own field: the direction, and frames waited for the movie to move
    int passTab, passWait;
    // where the focus put the mouse (its hover look)
    double hoverX = double.NaN, hoverY = double.NaN;

    /// <summary>Frames between two checks of the window for changes (<see cref="Tick"/>).</summary>
    public const int PollFrames = 15;

    /// <summary>The window's controls in reading order.</summary>
    public IReadOnlyList<ReaderItem> Items => items;
    public int Index { get; private set; } = -1;
    public ReaderItem Current => Index >= 0 && Index < items.Count ? items[Index] : null;
    public string Intro { get; private set; } = "";
    public UiReader Reader => reader;
    public AsDisplayObject Root => root;
    /// <summary>Bumped whenever <see cref="Items"/> or the focus changes (the accessibility tree is updated then).</summary>
    public int Version { get; private set; }
    /// <summary>Bumped only when <see cref="Items"/> or <see cref="Intro"/> change (not on focus moves).</summary>
    public int ItemsVersion { get; private set; }

    /// <summary>Speaks a line: the text and whether it cuts off the one being spoken.</summary>
    public Action<string, bool> Speak;

    /// <summary>Takes a new window: reads it, focuses its first control, and speaks the intro and that control.</summary>
    public void Open(UiReader r, AsDisplayObject windowRoot)
    {
        LeaveInput();
        Unhover();
        reader = r;
        root = windowRoot;
        Intro = r.Read(windowRoot, items);
        signature = r.Signature(windowRoot);
        marks = r.Player.RT.DisplayMarks;
        wait = passTab = passWait = 0;
        followed = r.Player.Focus;
        Index = FirstFocusable();
        Version++;
        ItemsVersion++;
        var line = Current is { } c ? Describe(c) : "";
        Say(Intro.Length > 0 && line.Length > 0 ? Intro + ". " + line : Intro + line, true);
        Show();
    }

    /// <summary>Drops the window (closed, or the reader turned off).</summary>
    public void Close()
    {
        LeaveInput();
        Unhover();
        items.Clear();
        reader = null;
        root = null;
        Intro = "";
        Index = -1;
        pressedLine = null;
        marks = -1;
        signature = 0;
        wait = passTab = passWait = 0;
        followed = null;
        Version++;
        ItemsVersion++;
    }

    /// <summary>Reads the window again (its controls change: a talk page, an options tab). The focus stays on the same
    /// control when it is still there; a new intro (the next talk page) is spoken. Returns whether anything changed.</summary>
    public bool Refresh()
    {
        if (reader == null) return false;
        var was = Current?.Target;
        var intro = reader.Read(root, fresh);
        bool same = fresh.Count == items.Count && intro == Intro;
        for (int i = 0; same && i < fresh.Count; i++)
            same = ReferenceEquals(fresh[i].Target, items[i].Target) && fresh[i].Name == items[i].Name && fresh[i].Clipped == items[i].Clipped;
        if (same)
        {
            // the window only moved (a title drag): the new places, for the accessibility tree
            for (int i = 0; i < fresh.Count; i++) { items[i].Bounds = fresh[i].Bounds; items[i].Clip = fresh[i].Clip; }
            fresh.Clear();
            Version++;
            AfterPress();
            return false;
        }
        bool newIntro = intro != Intro;
        items.Clear();
        items.AddRange(fresh);
        fresh.Clear();
        Intro = intro;
        Index = -1;
        for (int i = 0; i < items.Count; i++) if (ReferenceEquals(items[i].Target, was)) Index = i;
        bool moved = Index < 0;
        if (moved) Index = FirstFocusable();
        Version++;
        ItemsVersion++;
        pressedLine = null;
        if (newIntro || moved)
        {
            var line = Current is { } c ? Describe(c) : "";
            Say(newIntro && Intro.Length > 0 ? (line.Length > 0 ? Intro + ". " + line : Intro) : line, true);
            if (moved) Show();
        }
        return true;
    }

    /// <summary>Called once a frame: follows the movie's text focus (a field the user clicked), and every
    /// <see cref="PollFrames"/> frames reads the window again when what the reader reads of it changed (a new talk page, an
    /// options tab, a pressed check box). An effect that only animates (a glowing frame) is not read again for: nothing is
    /// allocated then. Returns whether the controls or the intro changed.</summary>
    public bool Tick()
    {
        if (reader == null) return false;
        Follow();
        // the movie did not move its focus on the Tab passed to it: the reader moves
        if (passTab != 0 && ++passWait > 2) { int d = passTab; passTab = 0; Move(d); }
        if (++wait < PollFrames) return false;
        wait = 0;
        var m = reader.Player.RT.DisplayMarks;
        if (m == marks) return false;
        marks = m;
        var s = reader.Signature(root);
        if (s == signature)
        {
            if (pressedLine != null) AfterPress();
            return false;
        }
        signature = s;
        return Refresh();
    }

    /// <summary>
    /// Handles a reader key. Returns whether it was taken (else it goes on to the movie or the focused text field).
    /// <paramref name="typing"/>: a text field has the keyboard (the chat line, a field of the movie). While it is the
    /// reader's own focused field, only Repeat is the reader's; Tab is passed to the movie (its own field order) and the
    /// reader follows where the movie's focus goes; a pad still moves the reader. Any other field keeps every key.
    /// </summary>
    public bool Key(ReaderKey k, bool typing = false, KeyFrom from = KeyFrom.Key)
    {
        if (reader == null) return false;
        Follow();
        var c = Current;
        if (OwnField(c))
        {
            switch (k)
            {
                case ReaderKey.Repeat:
                    Say((Intro.Length > 0 ? Intro + ". " : "") + Describe(c), true);
                    return true;
                case ReaderKey.Next or ReaderKey.Previous when from == KeyFrom.Tab:
                    passTab = k == ReaderKey.Next ? 1 : -1;
                    passWait = 0;
                    return false;
                case ReaderKey.Next or ReaderKey.Previous when from == KeyFrom.Pad:
                    return Move(k == ReaderKey.Next ? 1 : -1);
                default:
                    return false;
            }
        }
        if (typing) return false;
        switch (k)
        {
            case ReaderKey.Next: return Move(1);
            case ReaderKey.Previous: return Move(-1);
            case ReaderKey.Repeat:
                Say(c == null ? Intro : (Intro.Length > 0 ? Intro + ". " : "") + Describe(c), true);
                return true;
            case ReaderKey.Increase or ReaderKey.Decrease:
                if (c == null) return false;
                if (c.Role == ReaderRole.Slider)
                {
                    var r = reader.Range(c).Value;
                    reader.SetSlider(c, r.Value + (k == ReaderKey.Increase ? r.Step : -r.Step));
                    Say(reader.Value(c), true);
                    return true;
                }
                if (c.Role == ReaderRole.TextInput) return false;   // the caret moves in the field
                return Move(k == ReaderKey.Increase ? 1 : -1);
            case ReaderKey.Activate:
                if (c == null || c.Role == ReaderRole.TextInput) return false;   // Enter in a field is the movie's (log in)
                if (!reader.Enabled(c)) { Say(Describe(c), true); return true; }
                pressedLine = Describe(c);
                var (x, y) = Centre(c);
                reader.Player.Click(x, y);
                hoverX = x; hoverY = y;
                return true;
        }
        return false;
    }

    /// <summary>The reader key of a pad button (<see cref="GamePadKeys"/>), or null.</summary>
    public static ReaderKey? OfPad(int id) => id switch
    {
        GamePadKeys.DpadDown => ReaderKey.Next,
        GamePadKeys.DpadUp => ReaderKey.Previous,
        GamePadKeys.DpadRight => ReaderKey.Increase,
        GamePadKeys.DpadLeft => ReaderKey.Decrease,
        GamePadKeys.South => ReaderKey.Activate,
        GamePadKeys.North => ReaderKey.Repeat,
        _ => null,
    };

    /// <summary>The reader key a pad button is taken as in <paramref name="window"/>, or null when the button stays the
    /// game's: every button while a notice is up in the field (<see cref="MoveKeysStayInGame"/>), and A in NPC talk when
    /// the focus is not on a choice (as Space, <see cref="SpaceIsTheMovies"/>).</summary>
    public ReaderKey? PadKeyFor(int id, UiController window, bool inField, bool engaged)
    {
        if (OfPad(id) is not { } r || MoveKeysStayInGame(window, inField, engaged)) return null;
        if (r == ReaderKey.Activate && SpaceIsTheMovies(window)) return null;
        return r;
    }

    /// <summary>In the field the movement keys (the arrows, Space to jump, the pad) stay the character's while the read
    /// window is a notice beside play (a message box that does not wait for an answer), unless the user stepped in
    /// (<paramref name="engaged"/>, Ctrl+Tab).</summary>
    public static bool MoveKeysStayInGame(UiController window, bool inField, bool engaged) =>
        inField && !engaged && window is MessageBoxController { ShownModal: false };

    /// <summary>Space in NPC talk is the movie's own (the next page) unless the focus is on a choice.</summary>
    public bool SpaceIsTheMovies(UiController window) =>
        window is TalkCinematicController && Current?.Role != ReaderRole.RadioButton;

    // the reader's focused control is an input field that has the movie's text focus
    bool OwnField(ReaderItem c) =>
        c is { Role: ReaderRole.TextInput } && reader.InputField(c) is { } tf && ReferenceEquals(reader.Player.Focus, tf);

    // the movie's text focus moved (a click into a field, the movie's own Tab): the reader goes to that control
    void Follow()
    {
        var f = reader.Player.Focus;
        if (ReferenceEquals(f, followed)) return;
        followed = f;
        if (f == null) return;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            bool field = it.Role == ReaderRole.TextInput && ReferenceEquals(reader.InputField(it), f);
            if (!field && !(passTab != 0 && ReferenceEquals(it.Target, f))) continue;
            passTab = 0;
            if (i == Index) return;
            Index = i;
            Version++;
            pressedLine = null;
            Say(Describe(it), true);
            if (!field) Show();
            return;
        }
    }

    /// <summary>After a press, the pressed control's new state (a check box checked) is spoken once the movie took it.</summary>
    void AfterPress()
    {
        if (pressedLine == null || Current is not { } c) { pressedLine = null; return; }
        var now = Describe(c);
        if (now != pressedLine) Say(now, true);
        pressedLine = null;
    }

    bool Move(int dir)
    {
        if (items.Count == 0) return false;
        int i = Index;
        for (int step = 0; step < items.Count; step++)
        {
            i = ((i + dir) % items.Count + items.Count) % items.Count;
            if (!items[i].Clipped) break;
            // a row scrolled out of its list: scrolled into view (the window is read again)
            var t = items[i].Target;
            if (Reach(i))
            {
                if (items.Count == 0) return false;
                int at = IndexOf(t);
                // the new read dropped the row: the next step goes on from its place in the new list
                if (at < 0) { i = Math.Min(i, items.Count) - (dir > 0 ? 1 : 0); continue; }
                i = at;
                if (!items[i].Clipped) break;
            }
        }
        // every row clipped and none reached: the last one tried is focused (pressing and the hover use its live centre)
        i = Math.Clamp(i, 0, items.Count - 1);
        LeaveInput();
        Index = i;
        Version++;
        pressedLine = null;
        Say(Describe(items[i]), true);
        Show();
        return true;
    }

    /// <summary>Focuses the control at <paramref name="i"/> (the system screen reader asked for it).</summary>
    public void FocusAt(int i)
    {
        if ((uint)i >= (uint)items.Count || i == Index) return;
        if (items[i].Clipped)
        {
            var t = items[i].Target;
            if (Reach(i)) i = IndexOf(t);
            if ((uint)i >= (uint)items.Count) return;
        }
        LeaveInput();
        Index = i;
        Version++;
        Show();
    }

    int IndexOf(AsInteractiveObject t)
    {
        for (int i = 0; i < items.Count; i++) if (ReferenceEquals(items[i].Target, t)) return i;
        return -1;
    }

    /// <summary>
    /// Scrolls the control at <paramref name="i"/>, outside its scroll view, into it: the mouse wheel over the view, as a
    /// user scrolls, until its centre is inside. Then the window is read again (the rows moved). Returns false when the
    /// view does not scroll by the wheel (nothing changed then).
    /// </summary>
    bool Reach(int i)
    {
        var it = items[i];
        var clip = it.Clip;
        if (clip.IsEmpty) return false;
        var p = reader.Player;
        // the wheel goes to what is under the mouse: a shown control of the same view, else the view's middle
        double mx = clip.X + clip.W / 2, my = clip.Y + clip.H / 2;
        foreach (var o in items)
        {
            if (o.Clipped || o.Target is AsTextField) continue;
            var (cx, cy) = Centre(o.Bounds);
            if (clip.Contains(cx, cy)) { mx = cx; my = cy; break; }
        }
        p.MouseMove(mx, my);
        bool moved = false;
        for (int n = 0; n < 200; n++)
        {
            var b = it.Target.GetBounds(null);
            double y = b.Y + b.H / 2;
            int d = y > clip.Y + clip.H ? -1 : y < clip.Y ? 1 : 0;
            if (d == 0) break;
            p.Wheel(d);
            if (it.Target.GetBounds(null).Y == b.Y) break;
            moved = true;
        }
        if (!moved) return false;
        Intro = reader.Read(root, items);
        signature = reader.Signature(root);
        marks = p.RT.DisplayMarks;
        ItemsVersion++;
        Version++;
        return true;
    }

    int FirstFocusable()
    {
        for (int i = 0; i < items.Count; i++) if (!items[i].Clipped && reader.Enabled(items[i])) return i;
        for (int i = 0; i < items.Count; i++) if (!items[i].Clipped) return i;
        return items.Count > 0 ? 0 : -1;
    }

    /// <summary>The spoken line of a control with its place in the window.</summary>
    public string Describe(ReaderItem it) => reader.Describe(it, items.IndexOf(it), items.Count);

    // where the control is now (the window may have moved since it was read)
    static (double, double) Centre(ReaderItem it)
    {
        var b = it.Target.GetBounds(null);
        return Centre(b.IsEmpty ? it.Bounds : b);
    }

    static (double, double) Centre(RectD b) => (b.X + b.W / 2, b.Y + b.H / 2);

    // the focused control under the mouse (its hover look shows where the focus is); an input field takes the text focus
    void Show()
    {
        if (Current is not { } c || reader == null) return;
        var p = reader.Player;
        if (c.Role == ReaderRole.TextInput && reader.InputField(c) is { } tf) { p.SetFocus(tf, "key"); followed = tf; return; }
        var (x, y) = Centre(c);
        p.MouseMove(x, y);
        hoverX = x; hoverY = y;
    }

    // the hover look the focus left (the window closes, the reader turns off): the mouse leaves, unless the user moved it
    void Unhover()
    {
        if (reader == null || double.IsNaN(hoverX)) return;
        var p = reader.Player;
        if (p.MouseX == hoverX && p.MouseY == hoverY) p.MouseMove(-1, -1);
        hoverX = hoverY = double.NaN;
    }

    void LeaveInput()
    {
        if (reader == null || Current is not { Role: ReaderRole.TextInput } c) return;
        var p = reader.Player;
        if (reader.InputField(c) is { } tf && ReferenceEquals(p.Focus, tf)) { p.SetFocus(null, "key"); followed = null; }
    }

    void Say(string text, bool interrupt)
    {
        if (!string.IsNullOrEmpty(text)) Speak?.Invoke(text, interrupt);
    }
}
