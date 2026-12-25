using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the register window whose picture changed since it was last drawn.</summary>
[Flags]
public enum RegisterDirty { None = 0, Back = 1, Title = 2, Counts = 4, List = 8, Check = 16, Buttons = 32, All = 63 }

/// <summary>
/// The window a listing is made in, without its places: its title, the member count, whether anyone may join, and the one button for
/// making or removing it. <see cref="PartySearchRegisterDialogController"/> checks and sends.
/// </summary>
public abstract class PartyRegisterState : IPartyRegisterWindow
{
    /// <summary>The most characters of a title.</summary>
    public const int TitleChars = 28;

    public Action CloseAsked, RegisterAsked, RemoveAsked;
    public Func<UiHost, AsObject> Opening;

    AsObject IPartyRegisterWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;

    protected abstract void Mark(RegisterDirty what);

    /// <summary>The member counts to choose from, as they are written.</summary>
    public IReadOnlyList<string> Counts { get; private set; } = [];
    public int Chosen { get; private set; } = -1;
    public bool AutoJoin { get; private set; }
    /// <summary>The player's listing is shown: nothing in it can be changed, only removed.</summary>
    public bool Listed { get; private set; }

    /// <summary>The title's line.</summary>
    public ITextLine Line { get; private set; }
    /// <summary>What is written, as it is.</summary>
    public string Written => Line?.Text ?? "";
    public string Title { get { if (Line is { Focused: true }) Finish(); return Written; } }
    /// <summary>What is being composed in the field becomes text.</summary>
    protected virtual void Finish() { }

    public void TakeField(ITextLine field)
    {
        Line = field;
        field.Changed += () => Mark(RegisterDirty.Title);
        field.FocusChanged += _ => Mark(RegisterDirty.Title);
    }

    public void Show(IReadOnlyList<int> counts, int chosen, string title, bool autoJoin, bool listed)
    {
        Counts = [.. counts.Select(c => c.ToString(CultureInfo.InvariantCulture))];
        (Chosen, AutoJoin, Listed) = (chosen, autoJoin, listed);
        Line?.SetText(title ?? "");
        Mark(RegisterDirty.All);
    }

    public void PickCount(int row)
    {
        if (Listed || (uint)row >= (uint)Counts.Count || row == Chosen) return;
        Chosen = row;
        Mark(RegisterDirty.Counts | RegisterDirty.List);
    }

    public void PickAutoJoin()
    {
        if (Listed) return;
        AutoJoin = !AutoJoin;
        Mark(RegisterDirty.Check);
    }

    /// <summary>The one button: makes the listing, or asks whether to remove it.</summary>
    public void PickDo()
    {
        EndTyping();
        if (Listed) RemoveAsked?.Invoke(); else RegisterAsked?.Invoke();
    }

    /// <summary>The keys are the game's again; what is written stays in the field.</summary>
    protected void EndTyping()
    {
        if (Line is not { Focused: true } line) return;
        Finish();
        line.Focus(false);
    }

    public virtual bool StepBack() => false;
    public virtual bool Key(bool enter) => false;
}

/// <summary>What the mouse can be on in the register window.</summary>
public enum RegisterSpot { None, Body, DragBar, Close, Title, Counts, CountRow, Check, Do }

public readonly record struct RegisterHit(RegisterSpot Part, int Index = 0)
{
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(RegisterHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The register window drawn without its movie, in the original's layout (symbol UIPartySearchRegisterDialog of the player's
/// file).</summary>
public sealed partial class PartyRegisterWindow : PartyRegisterState, IDrawnWindow
{
    public const double Width = 516, Height = 369, BarHeight = 55;
    /// <summary>The open list of member counts under its field, and its rows.</summary>
    public const double ListY = 266, RowHeight = 26;
    /// <summary>The title's text in its field.</summary>
    public const double TextX = 5, TextY = 4, TextWidth = 350, TextHeight = 22;

    public NativeTextField Input => (NativeTextField)Line;
    /// <summary>What is being composed in the field becomes text.</summary>
    public Action<NativeTextField> FinishTyping = static _ => { };
    protected override void Finish() => FinishTyping(Input);

    public Action WindowDrag, WindowDrop;
    public Action Changed { get; set; }
    public Func<bool> ShiftDown = static () => false;
    public Func<uint> Now = static () => (uint)Environment.TickCount;
    /// <summary>How far the check box's text reaches. The canvas sets it.</summary>
    public double CheckWidth = 331;

    public override (double Width, double Height) CentredSize => (Width, Height);

    RegisterDirty dirty = RegisterDirty.All;
    protected override void Mark(RegisterDirty what)
    {
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void Wake() => Changed?.Invoke();
    public bool Dirty => dirty != RegisterDirty.None;
    public void MarkAll() { dirty = RegisterDirty.All; Changed?.Invoke(); }
    public RegisterDirty TakeDirty() { var d = dirty; dirty = RegisterDirty.None; return d; }

    // ---- places

    public static (double X, double Y, double Width, double Height) Box(RegisterSpot part) => part switch
    {
        RegisterSpot.Close => (479, 11, 26, 27),
        RegisterSpot.Title => (135, 204, 360, 30),
        RegisterSpot.Counts => (135, 236, 90, 30),
        RegisterSpot.Check => (129.6, 269.4, 331, 31),
        RegisterSpot.Do => (165, 319, 186, 42),
        _ => default,
    };
    public (double X, double Y, double Width, double Height) CountList => (Box(RegisterSpot.Counts).X, ListY, Box(RegisterSpot.Counts).Width, Counts.Count * RowHeight + 2);

    static bool In(double x, double y, (double X, double Y, double Width, double Height) b) => x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height;

    public RegisterHit HitTest(double x, double y)
    {
        if (ListOpen && In(x, y, CountList)) return new(RegisterSpot.CountRow, Math.Clamp((int)((y - ListY - 1) / RowHeight), 0, Counts.Count - 1));
        if (!In(x, y, (0, 0, Width, Height))) return default;
        if (In(x, y, Box(RegisterSpot.Close))) return new(RegisterSpot.Close);
        if (y < BarHeight) return new(RegisterSpot.DragBar);
        if (In(x, y, Box(RegisterSpot.Title))) return new(RegisterSpot.Title);
        if (In(x, y, Box(RegisterSpot.Counts))) return new(RegisterSpot.Counts);
        if (In(x, y, Box(RegisterSpot.Check) with { Width = CheckWidth })) return new(RegisterSpot.Check);
        return new(In(x, y, Box(RegisterSpot.Do)) ? RegisterSpot.Do : RegisterSpot.Body);
    }

    public bool ListOpen { get; private set; }
    void ShowList(bool on)
    {
        if (on == ListOpen) return;
        ListOpen = on;
        Mark(RegisterDirty.Counts | RegisterDirty.List);
    }

    public override bool StepBack()
    {
        if (!ListOpen) return false;
        ShowList(false);
        if (hover.Part != RegisterSpot.None) SetHover(HitTest(mouseX, mouseY));
        return true;
    }

    // ---- the mouse

    RegisterHit hover, pressed;
    double mouseX, mouseY;
    bool barTaken;
    public RegisterHit Hover => hover;
    public RegisterHit Pressed => pressed;
    public bool Pressing => pressed.Part != RegisterSpot.None;
    public bool Counting => false;
    public void Advance(double dt) { }

    static RegisterDirty PartDirty(RegisterHit h) => h.Part switch
    {
        RegisterSpot.Close or RegisterSpot.Do => RegisterDirty.Buttons,
        RegisterSpot.Title => RegisterDirty.Title,
        RegisterSpot.Counts => RegisterDirty.Counts,
        RegisterSpot.CountRow => RegisterDirty.List,
        RegisterSpot.Check => RegisterDirty.Check,
        _ => RegisterDirty.None,
    };

    void SetHover(RegisterHit to)
    {
        if (to == hover) return;
        Mark(PartDirty(hover) | PartDirty(to));
        hover = to;
    }

    void SetPressed(RegisterHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (RegisterSpot.None, "no part"), (RegisterSpot.Body, "the window's picture"), (RegisterSpot.DragBar, "the title bar"), (RegisterSpot.Title, "a text field"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    public bool Enabled(RegisterHit h) => !Listed || h.Part is not (RegisterSpot.Title or RegisterSpot.Counts or RegisterSpot.CountRow or RegisterSpot.Check);

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (Input is { Dragging: true } f) { f.Drag(InField(x)); return; }
        SetHover(HitTest(x, y));
    }

    static double InField(double x) => x - Box(RegisterSpot.Title).X - TextX - MessageBoxWindow.TextInset;

    void LetGo()
    {
        SetPressed(default);
        Input?.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone() { SetHover(default); LetGo(); }
    public void PressedOutside() { ShowList(false); EndTyping(); }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (hover.Part != RegisterSpot.Title) EndTyping();
        if (ListOpen && hover.Part is not (RegisterSpot.Counts or RegisterSpot.CountRow)) { ShowList(false); if (hover.Part != RegisterSpot.DragBar) return; }
        SetPressed(hover);
        switch (hover.Part)
        {
            case RegisterSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case RegisterSpot.Title when !Listed: Input?.Press(InField(x), ShiftDown(), Now()); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == RegisterSpot.None || hover != from || !Enabled(from)) return;
        Click(from);
    }

    void Click(RegisterHit from)
    {
        switch (from.Part)
        {
            case RegisterSpot.Close: CloseAsked?.Invoke(); break;
            case RegisterSpot.Counts: ShowList(!ListOpen); break;
            case RegisterSpot.CountRow: ShowList(false); PickCount(from.Index); SetHover(HitTest(mouseX, mouseY)); break;
            case RegisterSpot.Check: PickAutoJoin(); break;
            case RegisterSpot.Do: PickDo(); break;
        }
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public bool Wheel(double x, double y, int steps) => false;
}
