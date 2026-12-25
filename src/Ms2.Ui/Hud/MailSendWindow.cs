namespace Ms2.Ui.Hud;

/// <summary>The parts of the window a letter is written in whose picture changed since it was last drawn.</summary>
[Flags]
public enum MailSendDirty { None = 0, Back = 1, Buttons = 2, Fields = 4, Bar = 8, Names = 16, Count = 32, All = 63 }

/// <summary>What the mouse can be on in it. The names lie over the rest.</summary>
public enum MailSendSpot
{
    None, Close, Send, Name, Body, DragBar, Receiver, Title, Content, TextUp, TextDown, TextThumb, TextTrack,
}

public readonly record struct MailSendHit(MailSendSpot Part, int Index = 0)
{
    public static readonly MailSendHit None = new(MailSendSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(MailSendHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The three texts of a letter being written.</summary>
public enum MailField { None, Receiver, Title, Content }

/// <summary>
/// The writing of a letter without its places: the three texts, the names that complete the receiver's and what the keys do, the same
/// for every layout. The texts themselves stand in the runtime's fields, which keep its editing, clipboard and input method;
/// <see cref="MailSendDialogController"/> checks and sends them.
/// </summary>
public abstract class MailSendState : IMailSendWindow
{
    public const int TitleMax = MailSendDialogController.TitleMax, ContentMax = MailSendDialogController.ContentMax;
    /// <summary>The letter takes this many signs by the keys. A reply's quote may be longer, up to what the send takes.</summary>
    public const int TypedMax = 1000;

    public Action<string, object[]> Report = static (_, _) => { };
    public Action CloseAsked;
    public Func<Ms2.Ui.UiHost, Ms2.Avm2.AsObject> Opening;
    public Func<int> ScrollSpeed;
    /// <summary>Reads and writes a field's text; gives a field the keys, with all of its text chosen or the caret at its end.</summary>
    public Func<MailField, string> Read = static _ => "";
    public Action<MailField, string> Write = static (_, _) => { };
    public Action<MailField, bool> Focus = static (_, _) => { };
    /// <summary>Puts html into a field, as its plain text.</summary>
    public Action<MailField, string> WriteHtml = static (_, _) => { };
    public Func<MailField, Ms2.Avm2.Flash.AsTextField> FieldOf = static _ => null;
    public Action FrontAsked;

    Ms2.Avm2.AsObject IMailSendWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;

    protected abstract void Mark(MailSendDirty what);
    /// <summary>The names are other ones.</summary>
    protected virtual void NamesChanged() { }

    // ---- the texts

    public string Receiver { get => Read(MailField.Receiver); set => Write(MailField.Receiver, value); }
    public string Title { get => Read(MailField.Title); set => Write(MailField.Title, value); }
    public string Content { get => Read(MailField.Content); set { Write(MailField.Content, value); Typed(MailField.Content); } }
    public MailField Focused { get; private set; }
    public bool ReceiverFocused => Focused == MailField.Receiver;
    /// <summary>The signs of the letter's text, told under it.</summary>
    public int Length { get; private set; }
    public string CountText => Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " + TypedMax.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public bool Full => Length >= TypedMax;

    public void SetTexts(string receiver, string title, string content)
    {
        Write(MailField.Receiver, receiver);
        WriteHtml(MailField.Title, title);
        WriteHtml(MailField.Content, content);
        CloseNames();
        Typed(MailField.Content);
        Focus(MailField.Receiver, false);
    }

    public Ms2.Avm2.Flash.AsTextField Field(MailField field) => FieldOf(field);

    bool refills;
    public void Refill(string receiver, string title, string content)
    {
        refills = true;
        try
        {
            Write(MailField.Receiver, receiver);
            Write(MailField.Title, title);
            WriteHtml(MailField.Content, content);
            Typed(MailField.Content);
        }
        finally { refills = false; }
        CloseNames();
    }

    /// <summary>A field's text is another one.</summary>
    public void Typed(MailField field)
    {
        if (field != MailField.Content) return;
        int length = Content.Length;
        if (length == Length) { Mark(MailSendDirty.Bar); return; }
        bool full = Full;
        Length = length;
        Mark(MailSendDirty.Count | MailSendDirty.Bar);
        if (Full && !full && !refills) Report("onLimitInput", Array.Empty<object>());
    }

    public void FocusChanged(MailField field, bool on)
    {
        if (on ? Focused == field : Focused != field) return;
        Focused = on ? field : MailField.None;
        Mark(MailSendDirty.Fields);
    }

    public void SelectReceiver() => Focus(MailField.Receiver, true);
    public void ToFront() => FrontAsked?.Invoke();

    // ---- the names

    public IReadOnlyList<string> Names { get; private set; } = Array.Empty<string>();
    /// <summary>The marked name, -1 for none.</summary>
    public int Marked { get; protected set; } = -1;
    public bool NamesOpen => Names.Count > 0;

    public void SetCandidates(IReadOnlyList<string> names)
    {
        // a name that is typed whole needs no completing
        if (refills || names.Count == 1 && names[0] == Receiver) names = Array.Empty<string>();
        if (Names.SequenceEqual(names)) return;
        (Names, Marked) = (names, -1);
        NamesChanged();
        Mark(MailSendDirty.Names);
    }

    public void CloseNames() => SetCandidates(Array.Empty<string>());

    public void MarkName(int name)
    {
        if (Marked == name || name >= Names.Count) return;
        Marked = name;
        Mark(MailSendDirty.Names);
    }

    public void PickName(int name)
    {
        if ((uint)name >= (uint)Names.Count) return;
        Write(MailField.Receiver, Names[name]);
        CloseNames();
        Focus(MailField.Receiver, false);
    }

    /// <summary>Up and down go through the names, round at their ends.</summary>
    public bool StepName(int by)
    {
        if (!NamesOpen) return false;
        MarkName(Marked < 0 ? by > 0 ? 0 : Names.Count - 1 : (Marked + by + Names.Count) % Names.Count);
        return true;
    }

    public virtual bool StepBack()
    {
        if (!NamesOpen) return false;
        CloseNames();
        return true;
    }

    // ---- the keys and the button

    /// <summary>Enter takes the marked name, goes from the receiver and the title to the next text, and is the field's own new line in the letter.</summary>
    public void EnterKey()
    {
        if (ReceiverFocused && Marked >= 0) { PickName(Marked); return; }
        if (Focused is MailField.Receiver or MailField.Title) TabKey();
    }

    public void TabKey()
    {
        CloseNames();
        Focus(Focused switch { MailField.Receiver => MailField.Title, MailField.Title => MailField.Content, _ => MailField.Receiver }, false);
    }

    public bool Waiting { get; private set; }
    public void SetWaiting(bool waiting)
    {
        if (Waiting == waiting) return;
        Waiting = waiting;
        Mark(MailSendDirty.Buttons);
    }

    public void PickSend()
    {
        if (Waiting) return;
        CloseNames();
        Report("onSend", Array.Empty<object>());
    }
}

/// <summary>
/// The window a letter is written in, drawn without its movie, in the original's layout (symbol mailsend_dialog_body of the player's
/// file). The texts are typed into the runtime's own fields, which <see cref="MailSendWindowHost"/> puts on it.
/// </summary>
public sealed partial class MailSendWindow : MailSendState, IDrawnWindow
{
    public const double Width = 470, Height = 596, BarHeight = 42;
    public const double BoxX = 125, BoxWidth = 324, BoxHeight = 30, ReceiverY = 57, TitleY = 93, ContentY = 138, ContentHeight = 364;
    /// <summary>From a box's edge to its text, and how wide the letter's lines are beside their scroll bar.</summary>
    public const double TextRim = 7, ContentWidth = 284;
    public const double BarX = 422, BarY = 141, BarWidth = 24, Arrow = 25, Track = 309;
    public const double NameHeight = 26, NamesY = ReceiverY + BoxHeight;
    /// <summary>The names that show at once; the wheel and the keys go to the others.</summary>
    public const int ShownNames = 5;

    public Action WindowDrag, WindowDrop;
    public Action Changed { get; set; }
    /// <summary>The letter's first shown line is another one (from 0).</summary>
    public Action<int> TextMoved;
    /// <summary>The names came or went.</summary>
    public Action NamesShown;

    public override (double Width, double Height) CentredSize => (Width, Height);

    public readonly ListScroll Text = new();
    public int FirstName { get; private set; }
    public int NamesDrawn => Math.Min(ShownNames, Names.Count);

    public MailSendWindow()
    {
        Text.Place(BarX, BarY, BarWidth, Arrow, Track);
        Text.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        Text.Moved = () => { TextMoved?.Invoke(Text.First); Mark(MailSendDirty.Bar); };
    }

    /// <summary>The letter has other lines, or shows others of them.</summary>
    public void TextLines(int lines, int shown, int first)
    {
        if ((Text.Rows, Text.ShownRows, Text.First) == (lines, shown, first)) return;
        Text.SetRows(lines, shown);
        Text.MoveTo(first);
        Mark(MailSendDirty.Bar);
        MovedUnder();
    }

    // ---- what is dirty

    MailSendDirty dirty = MailSendDirty.All;
    protected override void Mark(MailSendDirty what)
    {
        if (what == 0) return;
        if ((what & MailSendDirty.Names) != 0) ShowMarked();
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != MailSendDirty.None;
    public void MarkAll() { dirty = MailSendDirty.All; Changed?.Invoke(); }
    public MailSendDirty TakeDirty() { var d = dirty; dirty = MailSendDirty.None; return d; }

    // ---- the names

    protected override void NamesChanged()
    {
        FirstName = 0;
        if (pressed.Part == MailSendSpot.Name) LetGo();
        NamesShown?.Invoke();
        MovedUnder();
    }

    void ShowMarked()
    {
        if (Marked < 0) return;
        FirstName = Math.Clamp(FirstName, Math.Max(0, Marked - ShownNames + 1), Marked);
    }

    // ---- places

    public static (double X, double Y, double Width, double Height) Box(MailSendSpot part) => part switch
    {
        MailSendSpot.Close => (433, 11, 26, 27),
        MailSendSpot.Send => (138, 545, 186, 41),
        MailSendSpot.Receiver => (BoxX, ReceiverY, BoxWidth, BoxHeight),
        MailSendSpot.Title => (BoxX, TitleY, BoxWidth, BoxHeight),
        MailSendSpot.Content => (BoxX, ContentY, BoxWidth, ContentHeight),
        _ => default,
    };

    static bool In(double x, double y, (double X, double Y, double Width, double Height) b) => x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height;

    public MailSendHit HitTest(double x, double y)
    {
        if (!In(x, y, (0, 0, Width, Height))) return MailSendHit.None;
        if (NamesOpen && In(x, y, (BoxX, NamesY, BoxWidth, NamesDrawn * NameHeight))) return new(MailSendSpot.Name, FirstName + (int)((y - NamesY) / NameHeight));
        if (In(x, y, Box(MailSendSpot.Close))) return new(MailSendSpot.Close);
        if (In(x, y, Box(MailSendSpot.Send))) return new(MailSendSpot.Send);
        if (y < BarHeight) return new(MailSendSpot.DragBar);
        if (Text.PartAt(x, y) is not ScrollPart.None and var part)
            return new(part switch { ScrollPart.Up => MailSendSpot.TextUp, ScrollPart.Down => MailSendSpot.TextDown, ScrollPart.Thumb => MailSendSpot.TextThumb, _ => MailSendSpot.TextTrack });
        for (var f = MailSendSpot.Receiver; f <= MailSendSpot.Content; f++) if (In(x, y, Box(f))) return new(f);
        return new(MailSendSpot.Body);
    }

    // ---- the mouse

    MailSendHit hover = MailSendHit.None, pressed = MailSendHit.None;
    double mouseX, mouseY;
    bool barTaken;
    public MailSendHit Hover => hover;
    public MailSendHit Pressed => pressed;
    public bool Pressing => pressed.Part != MailSendSpot.None;
    public bool Counting => Text.Repeating;

    static MailSendDirty PartDirty(MailSendHit h) => h.Part switch
    {
        MailSendSpot.Close or MailSendSpot.Send => MailSendDirty.Buttons,
        >= MailSendSpot.Receiver and <= MailSendSpot.Content => MailSendDirty.Fields,
        >= MailSendSpot.TextUp and <= MailSendSpot.TextTrack => MailSendDirty.Bar,
        _ => MailSendDirty.None,
    };

    void MovedUnder() { if (hover.Part != MailSendSpot.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(MailSendHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
    }

    void SetPressed(MailSendHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (Text.Dragging) { Text.Drag(y); return; }
        SetHover(HitTest(x, y));
        // the mouse marks a name as the keys do
        if (hover.Part == MailSendSpot.Name) MarkName(hover.Index);
    }

    void LetGo()
    {
        SetPressed(MailSendHit.None);
        Text.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone() { SetHover(MailSendHit.None); LetGo(); }
    public void PressedOutside() => CloseNames();

    static readonly PressSounds PartSounds = PressSounds.Of(
        (MailSendSpot.None, "no part"), (MailSendSpot.Body, "the window's picture"), (MailSendSpot.DragBar, "the title bar"), (MailSendSpot.Receiver, "a text field"),
        (MailSendSpot.Title, "a text field"), (MailSendSpot.Content, "a text field"), (MailSendSpot.TextTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    public bool Enabled(MailSendHit h) => h.Part switch
    {
        MailSendSpot.Send => !Waiting,
        MailSendSpot.TextUp => Text.First > 0,
        MailSendSpot.TextDown => Text.First < Text.Last,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (hover.Part is not (MailSendSpot.Name or MailSendSpot.Receiver)) CloseNames();
        SetPressed(hover);
        switch (hover.Part)
        {
            case MailSendSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case MailSendSpot.TextUp: Text.Press(ScrollPart.Up, y); break;
            case MailSendSpot.TextDown: Text.Press(ScrollPart.Down, y); break;
            case MailSendSpot.TextThumb: Text.Press(ScrollPart.Thumb, y); break;
            case MailSendSpot.TextTrack: Text.Press(ScrollPart.Track, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part != MailSendSpot.None && hover == from) Click(from);
    }

    void Click(MailSendHit on)
    {
        switch (on.Part)
        {
            case MailSendSpot.Close: CloseAsked?.Invoke(); break;
            case MailSendSpot.Send: PickSend(); break;
            case MailSendSpot.Name: PickName(on.Index); break;
            // beside the letter's lines the box is the letter too
            case MailSendSpot.Receiver when !ReceiverFocused: Focus(MailField.Receiver, false); break;
            case MailSendSpot.Title when Focused != MailField.Title: Focus(MailField.Title, false); break;
            case MailSendSpot.Content when Focused != MailField.Content: Focus(MailField.Content, false); break;
        }
    }

    public void RightDown(double x, double y) => MouseMove(x, y);
    public void RightUp(double x, double y) { }

    bool OnNames(double x, double y) => HitTest(x, y).Part == MailSendSpot.Name && Names.Count > ShownNames;
    bool OnText(double x, double y) => HitTest(x, y).Part is >= MailSendSpot.Content and <= MailSendSpot.TextTrack;

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y, double line) => OnNames(x, y) ? NameHeight : OnText(x, y) && Text.Last > 0 ? line : 0;

    public bool Wheel(double x, double y, int steps)
    {
        if (OnNames(x, y))
        {
            FirstName = Math.Clamp(FirstName - steps, 0, Names.Count - ShownNames);
            Marked = Math.Clamp(Marked < 0 ? FirstName : Marked, FirstName, FirstName + ShownNames - 1);
            Mark(MailSendDirty.Names);
            MouseMove(x, y);
            return true;
        }
        if (!OnText(x, y)) return false;
        Text.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    public void Advance(double dt) { if (Counting) Text.Advance(dt, hover == pressed); }
}
