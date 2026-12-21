using Ms2.Avm2.Flash;

namespace Ms2.Ui.Accessibility;

/// <summary>What a key does to the screen reader's focus (the game maps keys and pad buttons to these).</summary>
public enum ReaderKey : byte { Next, Previous, Activate, Increase, Decrease, Repeat }

/// <summary>
/// The screen reader's focus over one window (no Godot): the window's controls from <see cref="UiReader"/>, the focused
/// one, moving the focus, pressing the focused control and stepping a slider, with the line to speak for each. The
/// focused control is shown as the mouse being over it (its hover look), and an input field also gets the movie's text
/// focus, so typed keys go into it.
/// </summary>
public sealed class ScreenReaderFocus
{
    readonly List<ReaderItem> items = new();
    readonly List<ReaderItem> fresh = new();
    UiReader reader;
    AsDisplayObject root;
    string pressedLine;
    long marks = -1;
    int wait;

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
        reader = r;
        root = windowRoot;
        Intro = r.Read(windowRoot, items);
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
        items.Clear();
        reader = null;
        root = null;
        Intro = "";
        Index = -1;
        pressedLine = null;
        marks = -1;
        wait = 0;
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
        if (same) { AfterPress(); return false; }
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

    /// <summary>Called once a frame: every <see cref="PollFrames"/> frames, reads the window again when its movie's display
    /// list changed since the last read (a new talk page, an options tab, a pressed check box). Nothing is allocated when
    /// nothing changed. Returns whether the controls or the intro changed.</summary>
    public bool Tick()
    {
        if (reader == null || ++wait < PollFrames) return false;
        wait = 0;
        var m = reader.Player.RT.DisplayMarks;
        if (m == marks) return false;
        marks = m;
        return Refresh();
    }

    /// <summary>Handles a reader key. Returns whether it was taken (else it goes on to the movie).</summary>
    public bool Key(ReaderKey k)
    {
        if (reader == null) return false;
        var c = Current;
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
                return true;
        }
        return false;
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
        int n = items.Count, i = Index;
        for (int step = 0; step < n; step++)
        {
            i = ((i + dir) % n + n) % n;
            if (!items[i].Clipped) break;
        }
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
        LeaveInput();
        Index = i;
        Version++;
        Show();
    }

    int FirstFocusable()
    {
        for (int i = 0; i < items.Count; i++) if (!items[i].Clipped && reader.Enabled(items[i])) return i;
        for (int i = 0; i < items.Count; i++) if (!items[i].Clipped) return i;
        return items.Count > 0 ? 0 : -1;
    }

    /// <summary>The spoken line of a control with its place in the window.</summary>
    public string Describe(ReaderItem it) => reader.Describe(it, items.IndexOf(it), items.Count);

    static (double, double) Centre(ReaderItem it) => (it.Bounds.X + it.Bounds.W / 2, it.Bounds.Y + it.Bounds.H / 2);

    // the focused control under the mouse (its hover look shows where the focus is); an input field takes the text focus
    void Show()
    {
        if (Current is not { } c || reader == null) return;
        var p = reader.Player;
        if (c.Role == ReaderRole.TextInput && reader.InputField(c) is { } tf) { p.SetFocus(tf, "key"); return; }
        var (x, y) = Centre(c);
        p.MouseMove(x, y);
    }

    void LeaveInput()
    {
        if (reader == null || Current is not { Role: ReaderRole.TextInput } c) return;
        var p = reader.Player;
        if (reader.InputField(c) is { } tf && ReferenceEquals(p.Focus, tf)) p.SetFocus(null, "key");
    }

    void Say(string text, bool interrupt)
    {
        if (!string.IsNullOrEmpty(text)) Speak?.Invoke(text, interrupt);
    }
}
