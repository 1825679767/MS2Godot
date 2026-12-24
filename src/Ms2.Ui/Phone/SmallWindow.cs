namespace Ms2.Ui.Phone;

/// <summary>
/// A small window of ours in the middle of the screen (the client has none of these), with the parts and the look of the phone
/// windows. One layout serves every screen: only the scale differs, so a mouse, a finger and a pad find the same places. What it
/// shows and does is here; the game draws it and brings the input.
/// </summary>
public abstract class SmallWindow
{
    /// <summary>The frame's title bar and its line at the reference size.</summary>
    protected const int TitleBar = 195, Edge = 8;
    /// <summary>The sizes of the texts that are read; a label on a button has the first.</summary>
    public const int LabelSize = 52;
    protected const int NoteSize = 48, TitleSize = 60;
    /// <summary>The boxes the game draws for a choice that is ticked, and for one that is not.</summary>
    public const string TickOn = "tick on", TickOff = "tick off";

    public PhoneKit Kit { get; private set; }
    protected PhoneMetrics M => Kit.M;

    /// <summary>The size at the reference height.</summary>
    public abstract int ReferenceWidth { get; }
    public abstract int ReferenceHeight { get; }
    protected abstract string Title { get; }
    /// <summary>The rows of <see cref="Cell"/> one over the other that a finger taps, and what the texts below them can spare for them.</summary>
    protected abstract int CellRows { get; }
    protected virtual int Spare => 0;
    /// <summary>The height of the rows that are tapped, at the reference size and in pixels: on a small screen they grow to what a
    /// finger hits, as far as the screen's height allows.</summary>
    protected const int Cell = 144;
    protected int CellHeight { get; private set; }

    /// <summary>The window from its own corner.</summary>
    public PhoneRect Box { get; private set; }
    public List<PhonePart> Parts { get; } = new();
    /// <summary>A text that is longer than its room; null = the window has none.</summary>
    public PhoneList List { get; protected init; }
    /// <summary>Where the text field stands now, empty = there is none.</summary>
    public PhoneRect Field { get; protected set; }
    /// <summary>What is in the text field.</summary>
    public string FieldText = "";
    public virtual int FieldLength => 0;
    /// <summary>Enter in the text field.</summary>
    public virtual void FieldEntered() { }
    /// <summary>The keys or the pad go into the text field.</summary>
    public Action WantsField;

    /// <summary>The parts are to be laid out again.</summary>
    public bool Stale { get; private set; } = true;
    public void Mark() => Stale = true;
    /// <summary>The window wants to close.</summary>
    public Action Closed;

    /// <summary>The room between the frame's sides, and below its title bar.</summary>
    protected PhoneRect Inside { get; private set; }

    public void Lay(PhoneKit kit)
    {
        Kit = kit;
        Stale = false;
        string chosen = Focus?.Name;
        Parts.Clear();
        Field = default;
        int high = M.S(ReferenceHeight), most = Math.Max(high, M.SafeBottom - M.SafeTop), cell = M.S(Cell);
        CellHeight = Math.Min(M.Hit(Cell), cell + (most - high + M.S(Spare)) / CellRows);
        Box = new PhoneRect(0, 0, M.S(ReferenceWidth), Math.Min(most, high + CellRows * (CellHeight - cell)));
        int side = M.S(Edge) + M.Gap, top = M.S(TitleBar) + M.Gap;
        Inside = new PhoneRect(side, top, Box.W - 2 * side, Box.H - top - side);
        Parts.Add(new PhonePart { Name = "window", Kind = PhoneKind.Panel, Look = PhoneLook.Window, Box = Box });
        int b = Math.Min(M.Button, M.S(TitleBar)), y = (M.S(TitleBar) - b) / 2;
        var close = new PhoneRect(Inside.Right - b, y, b, b);
        Parts.Add(Kit.Text("title", Title, M.Text(TitleSize), PhoneKit.White, Inside.X + M.TextMargin, y + b / 2, width: close.X - Inside.X - M.TextMargin - M.Gap));
        Parts.Add(Kit.Button("close", close, null, Close, icon: "close", iconHeight: M.S(56)));
        Build();
        Focus = chosen == null ? null : Find(chosen);
    }

    protected abstract void Build();

    /// <summary>A row of the window: its top at the reference size below <see cref="Inside"/>'s.</summary>
    protected PhoneRect Row(int top, int height) => new(Inside.X, Inside.Y + M.S(top), Inside.W, M.S(height));

    /// <summary>The row one gap below another, its height in pixels: rows that each round their own place would stand unevenly.</summary>
    protected PhoneRect Below(PhoneRect above, int height) => new(Inside.X, above.Bottom + M.Gap, Inside.W, height);
    /// <summary>The box round rows of cells, with one gap on all sides and between them.</summary>
    protected PhoneRect Grid(int rows, int cell) => new(Inside.X, Inside.Y, Inside.W, rows * cell + (rows + 1) * M.Gap);
    /// <summary>What is left below the last row.</summary>
    protected PhoneRect Rest(PhoneRect above) => Below(above, Inside.Bottom - above.Bottom - M.Gap);

    public PhonePart Find(string name)
    {
        foreach (var p in Parts) if (p.Name == name) return p;
        return null;
    }

    public PhonePart At(double x, double y)
    {
        for (int i = Parts.Count - 1; i >= 0; i--) if (Parts[i].Tap != null && Parts[i].Box.Has(x, y)) return Parts[i];
        return null;
    }

    /// <summary>What a press does: the part's action, or saying why it has none now.</summary>
    public void Press(PhonePart p)
    {
        if (p == null) return;
        if (p.Off) Refused(p.Why); else p.Tap?.Invoke();
    }

    protected virtual void Refused(string why) { }

    /// <summary>Esc, a pad's B, the device's back button.</summary>
    public virtual void Back() => Close();
    /// <summary>The window goes: a question that is still open gets its no.</summary>
    public virtual void Leaving() { }
    protected void Close() => Closed?.Invoke();

    /// <summary>Time runs on for something in the window.</summary>
    public virtual bool Ticks => false;
    public virtual void Tick(double seconds) { }

    // ---- the keys' and the pad's way through the parts

    /// <summary>The part the keys or the pad stand on; null until one of them is used.</summary>
    public PhonePart Focus { get; private set; }
    public void Unfocus() => Focus = null;
    protected virtual string FirstFocus => "close";
    /// <summary>What Enter and the pad's A press while they stand nowhere; null = nothing.</summary>
    public virtual PhonePart Default => null;

    /// <summary>Moves to the nearest part that way; the first press only shows where it stands.</summary>
    public void MoveFocus(int dx, int dy)
    {
        if (Focus == null) { Focus = Find(FirstFocus) ?? Find("close"); return; }
        PhonePart best = null;
        double least = double.MaxValue;
        var from = Focus.Box;
        foreach (var p in Parts)
        {
            if (p.Tap == null || p == Focus) continue;
            // how far it lies that way, and how far beside it (nothing when the two overlap across the way)
            double along = dx > 0 ? p.Box.X - from.Right : dx < 0 ? from.X - p.Box.Right : dy > 0 ? p.Box.Y - from.Bottom : from.Y - p.Box.Bottom;
            if (along < 0) continue;
            double beside = dx != 0 ? Apart(from.Y, from.Bottom, p.Box.Y, p.Box.Bottom) : Apart(from.X, from.Right, p.Box.X, p.Box.Right);
            double off = dx != 0 ? Math.Abs(p.Box.Y + p.Box.H / 2.0 - from.Y - from.H / 2.0) : Math.Abs(p.Box.X + p.Box.W / 2.0 - from.X - from.W / 2.0);
            double far = along + 4 * beside + off / 1000;
            if (far < least) (least, best) = (far, p);
        }
        if (best != null) Focus = best;
    }

    static double Apart(int a0, int a1, int b0, int b1) => Math.Max(0, Math.Max(b0 - a1, a0 - b1));
}
