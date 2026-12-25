namespace Ms2.Ui.Hud;

public enum CommunityQueryPart { None, Panel, Bar, Name, Memo, Ok, Cancel }

/// <summary>
/// The small friend window drawn without its movie, in the original's layout (symbol buddy_dialog_msgbox): what stands where and what
/// the mouse does (<see cref="CommunityQueryModel"/> holds the question). It has no engine reference.
/// </summary>
public sealed partial class CommunityQueryWindow : IDrawnWindow
{
    /// <summary>The place the window takes on the stage, without the shade of its frame.</summary>
    const double Width = 356, Height = 226;
    public static readonly ChatRect Bar = new(24, 14, 313, 30), NameBox = new(21, 66, 318, 34);
    public const double MemoHeight = 52, MemoLines = 38;

    /// <summary>How much higher the second box is for two lines of a larger text.</summary>
    public double Extra { get; private set; }
    /// <summary>The height of the warning under the boxes, 0 without one.</summary>
    public double Warning { get; private set; }
    /// <summary>How far the buttons stand below their place in the smallest window.</summary>
    double Drop => Extra + (Warning > 0 ? Warning + 1 : 0);

    public ChatRect MemoBox => new(21, 104, 318, MemoHeight + Extra);
    public ChatRect Panel => new(24, 14, 313, 206 + Drop);
    public ChatRect Ok => new(73, 176 + Drop, 106, 42);
    public ChatRect Cancel => new(179, 176 + Drop, 106, 42);
    /// <summary>The window's ground, and the lighter one inside it.</summary>
    public ChatRect Ground => new(0, 0, 358, (Warning > 0 ? 227 + Warning : 226.1) + Extra);
    public ChatRect Inside => Warning > 0 ? new(7, 47, 344, 124 + Warning + Extra) : new(7, 43.2, 344, 131.4 + Extra);
    public double WarningY => 158 + Extra;

    /// <summary>What the texts need: the second box's two lines, the warning.</summary>
    public void Fit(double memoLines, double warning)
    {
        double extra = Math.Max(0, Math.Ceiling(memoLines - MemoLines));
        if (extra == Extra && warning == Warning) return;
        (Extra, Warning) = (extra, warning);
        Resized?.Invoke();
    }

    public Action Resized;

    /// <summary>The box that has the keys, or None.</summary>
    public CommunityQueryPart Focused { get; private set; }

    public void FocusChanged(CommunityQueryPart box, bool on)
    {
        if (on) Focused = box;
        else if (Focused == box) Focused = CommunityQueryPart.None;
        MarkAll();
    }

    bool barTaken;

    public CommunityQueryWindow(bool homeBlocks) => Model = new(homeBlocks)
    {
        // the stage it is centred on takes the rim of the original's picture with it
        Size = () => (Width + 3, Height + 2 + Extra),
        Changed = MarkAll,
    };

    public CommunityQueryModel Model { get; }
    public Action Changed { get; set; }
    public Action WindowDrag, WindowDrop;
    public CommunityQueryPart Hover { get; private set; }
    public CommunityQueryPart Pressed { get; private set; }

    public bool Dirty { get; private set; } = true;
    public void MarkAll() { Dirty = true; Changed?.Invoke(); }
    public bool TakeDirty() { bool was = Dirty; Dirty = false; return was; }
    public void Wake() => MarkAll();

    public bool Pressing => Pressed != CommunityQueryPart.None || barTaken;
    public bool Counting => Model.Counting;
    public void Advance(double dt) => Model.Advance(dt);

    public CommunityQueryPart HitTest(double x, double y) =>
        Ok.Has(x, y) ? CommunityQueryPart.Ok
        : Cancel.Has(x, y) ? CommunityQueryPart.Cancel
        : NameBox.Has(x, y) ? CommunityQueryPart.Name
        : MemoBox.Has(x, y) ? CommunityQueryPart.Memo
        : Bar.Has(x, y) ? CommunityQueryPart.Bar
        : Panel.Has(x, y) ? CommunityQueryPart.Panel : CommunityQueryPart.None;

    /// <summary>A button's look: 0 up, 1 over, 2 down, 3 resting.</summary>
    public int StateOf(CommunityQueryPart p) =>
        p == CommunityQueryPart.Ok && Model.Waiting ? 3 : Hover != p ? 0 : Pressed == p ? 2 : 1;

    void Look(CommunityQueryPart hover, CommunityQueryPart pressed)
    {
        if (hover == Hover && pressed == Pressed) return;
        (Hover, Pressed) = (hover, pressed);
        MarkAll();
    }

    public void MouseMove(double x, double y)
    {
        Look(HitTest(x, y), Pressed);
    }

    public void MouseGone() { EndPress(); Look(CommunityQueryPart.None, CommunityQueryPart.None); }

    void EndPress()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        Look(Hover, CommunityQueryPart.None);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (CommunityQueryPart.None, "no part"), (CommunityQueryPart.Panel, "the window's picture"), (CommunityQueryPart.Bar, "the title bar"),
        (CommunityQueryPart.Name, "a text field"), (CommunityQueryPart.Memo, "a text field"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) =>
        HitTest(x, y) is var p && !(p == CommunityQueryPart.Ok && Model.Waiting) ? PartSounds[(int)p] : null;

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        Look(Hover, Hover);
        if (Hover == CommunityQueryPart.Bar) { barTaken = true; WindowDrag?.Invoke(); }
    }

    public void PressedOutside() => EndPress();

    public void MouseUp(double x, double y, bool shift = false)
    {
        var from = Pressed;
        EndPress();
        MouseMove(x, y);
        if (Hover == from) Click(from);
    }

    void Click(CommunityQueryPart on)
    {
        if (on == CommunityQueryPart.Ok) Model.Ok();
        else if (on == CommunityQueryPart.Cancel) Model.Cancel();
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public bool Wheel(double x, double y, int steps) => false;
}
