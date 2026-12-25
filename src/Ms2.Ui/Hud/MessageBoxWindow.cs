using Ms2.Avm2;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The parts of a message box the mouse can be on. A button, a check box, a slot, a page and a row of the list carry their index.</summary>
public enum BoxSpot { None, Panel, Button, Check, Slot, Page, Retract, Step, Needed, Radio, List, Row, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack, Input, Link }

/// <summary>A place on a message box.</summary>
public readonly record struct BoxHit(BoxSpot Part, int Index = 0);

/// <summary>What of the box has to be drawn again.</summary>
[Flags]
public enum BoxDirty { None = 0, Box = 1, Hover = 2, Scroll = 4, All = 7 }

/// <summary>
/// The message boxes the engine draws, one at a time: the form <see cref="MessageBoxController"/> opens and closes them through, and
/// the window of the PC with its places, its scrolling and what the mouse and the keys do. The answers are the content's
/// (<see cref="MessageBoxContent"/>).
/// </summary>
public partial class MessageBoxWindow : IMessageBoxForm, IDrawnWindow
{
    /// <summary>What a box says to its controller (OnClick, OnChangeTime, OnPopupTimerComplete, OnEndClose).</summary>
    public Action<string, object[]> Report;
    public Func<string, string> Translate;
    /// <summary>An empty object of the movies' kind: the text field a shop writes its price into.</summary>
    public Func<AsObject> NewField;
    /// <summary>The stage the box stands in the middle of.</summary>
    public Func<(double Width, double Height)> Stage;
    /// <summary>The room a text needs, as the canvas lays it out.</summary>
    public MessageBoxLayout.Measure Measure;
    /// <summary>The width of a button's label; without it the buttons keep the width of their type.</summary>
    public Func<BoxElement, double> LabelWidth;
    /// <summary>The box opened, or its size changed: its clip follows.</summary>
    public Action Opened, Resized;
    /// <summary>The box starts to move out.</summary>
    public Action Leaving;
    /// <summary>The box is gone.</summary>
    public Action Gone;
    public Action<bool> Shown;
    public Func<int> ScrollSpeed { set => scroll.ScrollSpeed = value; }
    public Action<BoxHit, BoxHit> Hovered;
    /// <summary>The box is taken by its picture, and let go.</summary>
    public Action WindowDrag, WindowDrop;
    /// <summary>Whether the canvas can draw at all; until it can the movie shows the boxes.</summary>
    public Func<bool> CanDraw;
    /// <summary>A box is left to the movie: told once for each type.</summary>
    public Action<int> Refused;
    readonly HashSet<int> refused = new();

    /// <summary>The box on the screen, also while it moves out.</summary>
    public MessageBoxContent Box { get; private set; }
    public MessageBoxLayout Layout { get; private set; }
    public MessageBoxLayout.Laid Laid { get; private set; }
    /// <summary>The box has its answer and moves out.</summary>
    public bool Closing => Box is { Open: false };

    public MessageBoxWindow()
    {
        scroll.Moved = () => { Mark(BoxDirty.Scroll); MouseChanged(); };
    }

    // ---- the form

    /// <summary>A box this window knows every part of. One with a kind of text entry it does not know is the movie's.</summary>
    protected virtual bool Knows(MessageBoxData box) =>
        MessageBoxLayout.Of(box.Type) != null && (TakesQuantities || !MessageBoxContent.CountsIn(box.Type))
        && (MessageBoxContent.Asks(box.Type) ? TakesTexts : (box.Flags & 2) == 0);
    /// <summary>A quantity is typed, or chosen with its buttons, which are enough on a phone.</summary>
    protected virtual bool TakesQuantities => Phone != null || TakesTexts;
    protected virtual bool TakesTexts => typing.Length > 0;

    /// <summary>How the boxes are drawn on a phone: the same pictures, larger and with more room for a finger.</summary>
    /// <param name="Fit">How large a box is drawn on the stage.</param>
    /// <param name="Side">What stays free left and right, in the stage's units.</param>
    /// <param name="Edge">What stays free over and under it, in the stage's units.</param>
    /// <param name="Widest">How wide a box may become for a long text, in its own units.</param>
    /// <param name="Finger">The least width and height a finger needs, in the box's own units.</param>
    public sealed record PhoneSize(double Fit, double Side, double Edge, double Widest, double Finger)
    {
        /// <summary>The width a long text may take before its box grows higher.</summary>
        public const double LongText = 760;

        /// <summary>A button is as high as a finger needs, and no box is smaller than on the PC.</summary>
        /// <param name="unit">The screen's pixels in a unit of the stage.</param>
        public static PhoneSize For(PhoneScreen screen, double unit)
        {
            var phone = new PhoneMetrics(screen, 1);
            double fit = Math.Max(1, phone.Tap / MessageBoxLayout.ButtonHeight / unit);
            // a movie's stage begins a pixel outside the window on every side (gfxmovie.cpp:146), and a box takes its room from the stage
            return new(fit, (phone.SafeLeft + 1) / unit, (Math.Max(screen.Top, screen.Bottom) + 1) / unit, LongText, phone.Tap / unit / fit);
        }
    }
    /// <summary>The sizes on a phone as its screen is now, null on the PC. Asked for when a box opens and when it is laid out anew.</summary>
    public Func<PhoneSize> Sizes;
    public PhoneSize Phone { get; private set; }

    public bool Takes(MessageBoxData box)
    {
        if (CanDraw?.Invoke() == false) return false;
        Phone = Sizes?.Invoke();
        if (Knows(box)) return true;
        if (refused.Add(box.Type)) Refused?.Invoke(box.Type);
        return false;
    }

    public void Open(MessageBoxData data, Dictionary<string, object> fields, bool keyHints)
    {
        EndClosing();
        var box = Box = new MessageBoxContent(data, fields, keyHints, Translate, NewField);
        Layout = MessageBoxLayout.For(box);
        box.Report = (name, args) => { if (Box == box) Report?.Invoke(name, args); };
        box.Changed = () => { if (Box == box) Remeasure(); };
        box.EntrySet = at => { if (Box == box) ShowEntry(at); };
        ListOpen = false;
        (deaf, fresh) = (0, Phone != null ? SecondTap : 0);
        StartTyping(data.InputDigits);
        Remeasure(true);
        scroll.MoveTo(0);
        Opened?.Invoke();
        // on a phone the keyboard would hide the buttons that give a quantity
        if (box.Entries.Count > 0 && !(box.Counts && Phone != null)) FocusEntry(0);
        MouseChanged();
        Mark(BoxDirty.All);
    }

    public object Close(long id, int result)
    {
        if (Box is not { Open: true } box || box.Id != id) return null;
        (closed, closedAt) = (box, PlaceOf(box));
        box.Close();
        ListOpen = false;
        EndTyping();
        MouseGone();
        if (result == 0) Leaving?.Invoke();
        else Drop();
        return box;
    }

    public void CloseAll(int result)
    {
        if (Box is not { Open: true } box) return;
        box.Escape();
        if (Box == box) Close(box.Id, result);
    }

    public void EndClosing() { if (Closing) Drop(); }

    /// <summary>The closing movement came to its end.</summary>
    public void EndClose()
    {
        if (!Closing) return;
        Drop();
        Report?.Invoke("OnEndClose", Array.Empty<object>());
    }

    void Drop()
    {
        EndTyping();
        Box = null;
        foreach (var f in typing) f.SetText("");        // the fields stay for the next box, a password does not
        Laid = null;
        MouseGone();
        Gone?.Invoke();
        Mark(BoxDirty.All);
    }

    public void SetVisible(bool visible) => Shown?.Invoke(visible);
    public void SetMessage(string text) { if (!Closing) Box?.SetMessage(text); }
    public void SetError(string text)
    {
        if (Box is not { Open: true } box) return;
        box.SetError(text);
        if (box.Error.Length > 0) FocusEntry(0);
    }

    public void Key(string method)
    {
        if (Box is not { Open: true } box) return;
        if (ListOpen)
        {
            switch (method)
            {
                case "onEnterKey" or "onEscapeKey": SetList(false); return;
                case "onUpKey": box.Choose(box.Chosen - 1); return;
                case "onDownKey": box.Choose(box.Chosen + 1); return;
            }
        }
        switch (method)
        {
            // without the keys in its line the first Enter only gives them back, as in the movie, where only the box with a check to set and the one with two amounts answer at once
            case "onEnterKey" when box.Type != MessageBoxContent.InputChecked && box.Entries.Count == 1 && typing.Length > 0 && !typing[0].Focused:
                typing[0].Focus(true);
                break;
            // a box that stays open takes no second Enter right after the first, as it takes no second click
            case "onEnterKey" when deaf > 0: break;
            case "onEnterKey":
                if (box.EnterAnswers) { deaf = AnswerPause; Wake(); }
                box.Enter();
                break;
            case "onEscapeKey": box.Escape(); break;
            case "onUpKey": scroll.MoveTo(scroll.First - 1); break;
            case "onDownKey": scroll.MoveTo(scroll.First + 1); break;
            case "onTabKey" when box.Entries.Count > 1 && typing.Length > 1:
                var next = typing[typing[0].Focused ? 1 : 0];
                next.Focus(true);
                next.Select(next.Text.Length, next.Text.Length);
                break;
        }
    }

    public object Current => Closing ? null : Box;
    /// <summary>Where the box's clip stands and how far it is seen, as its host moves it.</summary>
    public Func<(double X, double Y, double Alpha)> Standing;
    /// <summary>The box closed last, whose place its controller asks for afterwards.</summary>
    MessageBoxContent closed;
    (double X, double Y) closedAt;
    public (double X, double Y) PlaceOf(object box) =>
        box != null && box == closed ? closedAt : box == Box && box != null && Standing?.Invoke() is { } at ? (at.X, at.Y) : (0, 0);
    public double AlphaOf(object box) => box != null && box == Box ? Standing?.Invoke().Alpha ?? 1 : 0;
    public string InputText(object box) => box is MessageBoxContent { Entries: { Count: 1 } entries } ? entries[0].Text : null;
    public void SetInputText(object box, string text)
    {
        if (box != Box || Box is not { Open: true, Entries.Count: 1 } shown) return;
        shown.Put(0, shown.Typed(0, text ?? "").Text);
        ShowEntry(0);
    }
    public bool? Checked(object box, int n) => (box as MessageBoxContent)?.Checks[n]?.On;
    public string Choice(object box, string list) => list != "m_dropdown" || box is not MessageBoxContent { Rows.Count: > 0 } b ? null : b.Rows[b.Chosen].Label;

    public BoxState StateOf(object box) => box is MessageBoxContent b
        ? new(b.Entries.ConvertAll(static e => e.Text).ToArray(), Array.ConvertAll(b.Checks, static c => c?.On), b.Chosen, b.Error)
        : new([], new bool?[2], -1, "");
    public void Restore(object box, BoxState state)
    {
        if (box != Box || Box is not { Open: true } shown) return;
        for (int i = 0; i < Math.Min(state.Texts.Length, shown.Entries.Count); i++) { shown.Put(i, shown.Typed(i, state.Texts[i]).Text); ShowEntry(i); }
        for (int n = 0; n < 2; n++) if (state.Checks[n] is { } on && shown.Checks[n] is { } check && check.On != on) shown.Toggle(n);
        shown.Choose(state.Row);
        if (state.Error.Length > 0) SetError(state.Error);
    }

    // ---- what is typed

    NativeTextField[] typing = [];
    /// <summary>The field that had the keys last: a press takes them from it before this window hears of it.</summary>
    NativeTextField last;
    /// <summary>The fields the boxes type into, the first entry's first.</summary>
    public IReadOnlyList<NativeTextField> Fields => typing;
    /// <summary>What is being composed in a field becomes text.</summary>
    public Action<NativeTextField> FinishTyping;
    public Func<bool> ShiftDown;
    public Func<uint> Now = static () => (uint)Environment.TickCount;
    /// <summary>The field in the picture of a text entry, and how far in it its text starts.</summary>
    public const double FieldX = 5, FieldY = 4, FieldHeight = 22, TextInset = 2;
    /// <summary>The coin at the end of a line for mesos, which its number leaves free.</summary>
    const double Coin = 20;
    public static double FieldWidth(BoxPlace p) => p.Width - 2 * FieldX - (p.Of.Symbol is MessageBoxLayout.MoneyInput or MessageBoxLayout.MeretInput ? Coin : 0);

    public void Give(params NativeTextField[] fields)
    {
        typing = fields;
        for (int i = 0; i < fields.Length; i++)
        {
            int at = i;
            var f = fields[i];
            f.Changed += () => Typed(at);
            f.FocusChanged += on => { if (on) last = f; Mark(BoxDirty.Hover); };
        }
    }

    /// <param name="digits"><see cref="MessageBoxData.InputDigits"/>.</param>
    void StartTyping(bool digits)
    {
        last = null;
        for (int i = 0; i < Math.Min(typing.Length, Box.Entries.Count); i++)
        {
            var (f, e) = (typing[i], Box.Entries[i]);
            (f.Field.maxChars, f.Field.restrict, f.Align) = (e.MaxChars, e.Restrict, e.Align);
            f.Field.KeyboardDigits = digits;
            f.SetText(e.Text);
        }
    }

    void EndTyping()
    {
        foreach (var f in typing) { f.Release(); f.Focus(false); }
        last = null;
    }

    /// <summary>Gives a line the keys, all of it selected.</summary>
    void FocusEntry(int at)
    {
        if (at < 0 || at >= typing.Length) return;
        typing[at].Focus(true);
        typing[at].Select(0, typing[at].Text.Length);
    }

    void ShowEntry(int at)
    {
        if (at < typing.Length) typing[at].SetText(Box.Entries[at].Text);
    }

    void Typed(int at)
    {
        if (Box is not { Open: true } box || at >= box.Entries.Count) return;
        var f = typing[at];
        string typed = f.Text;
        int behind = 0;
        for (int i = f.Field.caretIndex; i < typed.Length; i++) if (typed[i] != ',') behind++;
        deaf = 0;       // another text is another answer
        var (text, all) = box.Typed(at, typed);
        if (text != typed)
        {
            f.SetText(text);
            // the caret keeps the digits that were behind it; the commas between them move
            int caret = text.Length;
            for (; behind > 0 && caret > 0; caret--) if (text[caret - 1] != ',') behind--;
            f.Select(caret, caret);
        }
        if (all) f.Select(0, text.Length);
    }

    /// <summary>The place of a line of text entry.</summary>
    public BoxPlace EntryPlace(int at) => Laid?.Find(BoxItem.Input, at) ?? (at == 0 ? Laid?.Find(BoxItem.Amount) : null);

    void PlaceFields()
    {
        for (int i = 0; i < typing.Length; i++)
            if (EntryPlace(i) is { } p)
                (typing[i].Field.x, typing[i].Field.y, typing[i].Field.width, typing[i].Field.height) = (p.X + FieldX, p.Y + FieldY, FieldWidth(p), FieldHeight);
    }

    bool PressField(double x)
    {
        if (Hover.Part != BoxSpot.Input || Hover.Index >= typing.Length || EntryPlace(Hover.Index) is not { } p) return false;
        var f = typing[Hover.Index];
        // a finger does not aim at a digit: the first tap on a quantity selects it, so that the next digit begins a new one
        bool whole = Phone != null && Box.Counts && !(Math.Min(f.Field.SelBegin, f.Field.SelEnd) == 0 && Math.Max(f.Field.SelBegin, f.Field.SelEnd) == f.Text.Length);
        f.Press(x - p.X - FieldX - TextInset, ShiftDown?.Invoke() == true, Now());
        if (whole) { f.Release(); f.Select(0, f.Text.Length); }
        return true;
    }

    // ---- places

    /// <summary>The texts are laid out anew: another message, another text size, another stage.</summary>
    public void Remeasure() => Remeasure(false);

    /// <summary>How wide a box may become for a long text, 0 for the width of its type.</summary>
    protected virtual double Widest => Phone?.Widest ?? 0;
    /// <summary>How large the box is drawn where the stage has room for that.</summary>
    protected virtual double Fit => Phone?.Fit ?? 1;
    /// <summary>The part of the stage a box may take.</summary>
    protected virtual (double Width, double Height) Room
    {
        get
        {
            var (width, height) = Stage?.Invoke() ?? (1280, 720);
            return Phone is { } p ? (Math.Max(1, width - 2 * p.Side), Math.Max(1, height - 2 * p.Edge)) : (width, height);
        }
    }
    /// <summary>How large the box is drawn: smaller than <see cref="Fit"/> only when the stage is too small for it.</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>Under this part of its size on a phone a box only becomes smaller, with its rows as they are.</summary>
    const double SmallestFit = 0.6;
    /// <summary>What a finger needs in the box's own units, as large as the box is drawn now; 0 with a mouse.</summary>
    double Finger => Phone is { } p ? p.Finger * p.Fit / Scale : 0;

    void Remeasure(bool first)
    {
        if (Box is not { } box) return;
        Phone = Sizes?.Invoke();
        var (width, height, scale) = Laid is { } old ? (old.Width, old.Height, Scale) : (0, 0, 0);
        var (roomX, roomY) = Room;
        double fit = Fit;
        Scale = fit;
        for (int tries = 0; ; tries++)
        {
            Laid = Layout.Lay(box, Measure ?? Unmeasured, roomY / Scale, Math.Min(Widest, roomX / Scale), Finger, LabelWidth);
            // drawn smaller, the box needs more of its own units for a finger: it is laid out again for that size
            double free = Phone != null && !Layout.Painted && !Layout.Staged ? 2 * MessageBoxLayout.Edge : 0;
            double fits = Math.Min(Scale, Math.Min(roomX / Laid.Width, roomY / (Laid.Height + free)));
            bool done = Phone == null || fits > Scale * 0.999 || fits < fit * SmallestFit && !Layout.Staged || tries == 8;
            Scale = fits;
            if (done) break;
        }
        PlaceScroll();
        PlaceFields();
        Mark(BoxDirty.All);
        if (first) return;
        if (Laid.Width != width || Laid.Height != height || Scale != scale) Resized?.Invoke();
        MouseChanged();
    }

    /// <summary>Without a canvas a text has a line for each of its breaks.</summary>
    static (double, double) Unmeasured(BoxElement element, string text, double width) => (22 * (1 + text.Count(c => c == '\n')), 22);

    readonly ListScroll scroll = new() { MinThumb = 25 };
    public ListScroll Scroll => scroll;
    public bool HasScroll => Laid?.Scroll != null;
    /// <summary>How far the message is scrolled: by whole lines, and at the end until the last one is seen whole (a text may have lines
    /// of another height).</summary>
    public double Offset => !HasScroll ? 0 : Math.Max(scroll.First * Laid.Line, scroll.First > 0 && scroll.First == scroll.Last ? Laid.Message.Content + MessageBoxLayout.TextTop - Laid.Message.Height : 0);

    void PlaceScroll()
    {
        if (Laid.Scroll is not { } bar) { scroll.SetRows(0, 1); return; }
        double arrow = MessageBoxLayout.ScrollArrow * Layout.BarBy;
        scroll.Place(bar.X, bar.Y, bar.Width, arrow, Math.Max(0, bar.Height - 2 * arrow));
        double line = Math.Max(1, Laid.Line);
        int shown = MessageBoxLayout.LinesIn(Laid.Message.Height, line);
        // a part of a line's height is the gap between lines, which the last one does not have
        scroll.SetRows(Math.Max(shown, (int)Math.Ceiling(Laid.Message.Content / line - 0.05)), shown);
    }

    // ---- the list

    /// <summary>The list of choices is open over the box.</summary>
    public bool ListOpen { get; private set; }
    const double ListRowHeight = 26;
    /// <summary>The height of a row of the open list.</summary>
    public double RowHeight => Math.Max(ListRowHeight, Finger);
    BoxPlace List => Laid?.Find(BoxItem.DropDown);
    /// <summary>Where a row of the open list stands.</summary>
    public (double X, double Y, double Width) RowPlace(int at) => List is { } l ? (l.X, l.Y + l.Height + at * RowHeight, l.Width) : default;

    void SetList(bool open)
    {
        if (open == ListOpen) return;
        ListOpen = open;
        Mark(BoxDirty.All);
        MouseChanged();
    }

    // ---- what is drawn again

    public Action Changed { get; set; }
    BoxDirty dirty;
    public bool Dirty => dirty != 0;
    public BoxDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    protected void Mark(BoxDirty what)
    {
        bool first = dirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void MarkAll() => Mark(BoxDirty.All);
    public void Wake() => Changed?.Invoke();

    // ---- the mouse

    public bool Counting => scroll.Repeating || deaf > 0 || fresh > 0 || Box is { Counting: true };
    public bool Pressing => Pressed.Part != BoxSpot.None;

    public void Advance(double dt)
    {
        if (scroll.Repeating) scroll.Advance(dt, Hover == Pressed);
        if (deaf > 0) deaf -= dt;
        if (fresh > 0) fresh -= dt;
        Box?.Advance(dt);
    }

    /// <summary>After a click that answers, a box that stays open takes no other for this long (as the original does): a double click answers once.</summary>
    public const double AnswerPause = 0.5;
    /// <summary>On a phone a box takes no press for this long after it opened: the second of two quick taps belongs to what the first one was put on.</summary>
    public const double SecondTap = 0.35;
    double deaf, fresh;
    static bool Answers(BoxSpot part) => part is BoxSpot.Button or BoxSpot.Page or BoxSpot.Retract;

    public BoxHit Hover { get; private set; }
    public BoxHit Pressed { get; private set; }
    double mouseX = double.NaN, mouseY;

    /// <summary>The part at a place, in the box's own units.</summary>
    public BoxHit HitTest(double x, double y)
    {
        if (Laid is not { } laid || Box is not { Open: true } box) return default;
        if (ListOpen)
        {
            var (left, top, width) = RowPlace(0);
            if (x >= left && x < left + width && (int)Math.Floor((y - top) / RowHeight) is var row && (uint)row < (uint)box.Rows.Count) return new(BoxSpot.Row, row);
        }
        if (HasScroll && scroll.PartAt(x, y) is var part and not ScrollPart.None)
            return new(part switch { ScrollPart.Up => BoxSpot.ScrollUp, ScrollPart.Down => BoxSpot.ScrollDown, ScrollPart.Thumb => BoxSpot.ScrollThumb, _ => BoxSpot.ScrollTrack });
        foreach (var p in laid.Places)
            if (SpotOf(p.Of.Item) is var spot and not BoxSpot.None && p.Holds(x, y)) return new(spot, p.Of.Index);
        if (!(x >= 0 && x < laid.Width && y >= 0 && y < laid.Height)) return default;
        return Finger > 0 ? Nearest(x, y, Finger) : new(BoxSpot.Panel);
    }

    BoxSpot SpotOf(BoxItem item) => item switch
    {
        BoxItem.Button => BoxSpot.Button, BoxItem.Check => BoxSpot.Check, BoxItem.Slot => BoxSpot.Slot, BoxItem.Page => BoxSpot.Page, BoxItem.Retract => BoxSpot.Retract,
        BoxItem.Step => BoxSpot.Step, BoxItem.Needed => BoxSpot.Needed, BoxItem.Radio => BoxSpot.Radio, BoxItem.DropDown => BoxSpot.List,
        BoxItem.Link => BoxSpot.Link,
        BoxItem.Input or BoxItem.Amount when typing.Length > 0 => BoxSpot.Input, _ => BoxSpot.None,
    };

    /// <summary>A part smaller than a finger, at the size the box is drawn, is also taken beside it, as far as it lacks; between two the
    /// nearer one.</summary>
    BoxHit Nearest(double x, double y, double finger)
    {
        var hit = new BoxHit(BoxSpot.Panel);
        double least = double.MaxValue;
        foreach (var p in Laid.Places)
        {
            var spot = SpotOf(p.Of.Item);
            if (spot is BoxSpot.None or BoxSpot.Slot or BoxSpot.Needed) continue;
            double beside = Math.Max(0, Math.Max(p.X - x, x - (p.X + p.Width))), over = Math.Max(0, Math.Max(p.Y - y, y - (p.Y + p.Height)));
            if (beside > Math.Max(0, finger - p.Width) / 2 || over > Math.Max(0, finger - p.Height) / 2 || beside + over >= least) continue;
            least = beside + over;
            hit = new(spot, p.Of.Index);
        }
        return hit;
    }

    /// <summary>The binding of the item under a place, null for none.</summary>
    public string SlotOf(BoxHit hit) => hit.Part switch
    {
        BoxSpot.Slot => Box?.Slot(hit.Index), BoxSpot.Needed when Box != null && (uint)hit.Index < (uint)Box.Required.Count => Box.Required[hit.Index], _ => null,
    };
    public BoxPlace PlaceOf(BoxHit hit) => Laid?.Find(hit.Part == BoxSpot.Needed ? BoxItem.Needed : BoxItem.Slot, hit.Index);

    /// <summary>What lies under the resting mouse changed.</summary>
    void MouseChanged() { if (!double.IsNaN(mouseX)) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(BoxHit hit)
    {
        if (hit == Hover) return;
        var from = Hover;
        Hover = hit;
        Mark(BoxDirty.Hover);
        Hovered?.Invoke(from, hit);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        for (int i = 0; i < typing.Length; i++)
            if (typing[i].Dragging && EntryPlace(i) is { } p) { typing[i].Drag(x - p.X - FieldX - TextInset); return; }
        if (scroll.Dragging) { scroll.Drag(y); return; }
        if (pulled is { } from) { scroll.MoveTo(from.Row + (int)Math.Round((from.Y - y) / Math.Max(1, Laid?.Line ?? 1))); return; }
        SetHover(HitTest(x, y));
    }

    /// <summary>A finger pulls the message up and down: the line it was at, and where the finger went down.</summary>
    (int Row, double Y)? pulled;
    bool taken;
    void LetGo()
    {
        pulled = null;
        foreach (var f in typing) f.Release();
        if (!taken) return;
        taken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone()
    {
        LetGo();
        mouseX = double.NaN;
        scroll.Release();
        Press(default);
        SetHover(default);
    }

    void Press(BoxHit hit)
    {
        if (hit == Pressed) return;
        Pressed = hit;
        Mark(BoxDirty.Hover);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (BoxSpot.None, "no part"), (BoxSpot.Panel, "the box's picture and its texts"), (BoxSpot.Slot, "an item, which only explains itself"), (BoxSpot.Needed, "an item, which only explains itself"), (BoxSpot.ScrollTrack, "the bar's track"),
        (BoxSpot.Input, "a line of text entry"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => fresh <= 0 && HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>Whether a press on a part does something now.</summary>
    public bool Enabled(BoxHit hit) => hit.Part switch
    {
        BoxSpot.Button => Box.Ready(hit.Index), BoxSpot.Retract => Box.CanRetract, BoxSpot.Step => hit.Index == 0 ? Box.Amount > 1 : Box.Amount < Box.Most, BoxSpot.ScrollUp => scroll.First > 0,
        BoxSpot.ScrollDown => scroll.First < scroll.Last, _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (fresh > 0)
        {
            // A line of text answers nothing: it has the press, and the phone's keyboard again when the player had closed that. Any
            // other press took the keys from the line the box opened with, and with them the keyboard.
            bool onLine = Hover.Part == BoxSpot.Input && Hover.Index < typing.Length;
            if (onLine || last != null) FocusEntry(onLine ? Hover.Index : Array.IndexOf(typing, last));
            if (onLine) typing[Hover.Index].AskKeyboard();
            return;
        }
        Press(Hover);
        if (PressField(x)) return;
        FinishComposing();
        // beside an open list a press only closes it
        if (ListOpen && Hover.Part is not (BoxSpot.Row or BoxSpot.List)) { Press(default); SetList(false); return; }
        if (PartOf(Hover.Part) is var part and not ScrollPart.None) scroll.Press(part, y);
        if (Hover.Part != BoxSpot.Panel || ((Layout.Painted || Layout.Staged) && Phone == null)) return;
        LetGo();
        if (Phone != null && HasScroll && scroll.Last > 0 && Laid.Message.Holds(x, y)) { pulled = (scroll.First, y); return; }
        if (Layout.Painted || Layout.Staged) return;
        taken = true;
        WindowDrag?.Invoke();
    }

    /// <summary>What was being composed belongs to the answer.</summary>
    void FinishComposing()
    {
        if (last is not { Composing: true } composing) return;
        composing.Focus(true);
        FinishTyping?.Invoke(composing);
        composing.Focus(false);
    }

    static ScrollPart PartOf(BoxSpot part) => part switch
    {
        BoxSpot.ScrollUp => ScrollPart.Up, BoxSpot.ScrollDown => ScrollPart.Down, BoxSpot.ScrollThumb => ScrollPart.Thumb, BoxSpot.ScrollTrack => ScrollPart.Track, _ => ScrollPart.None,
    };

    /// <summary>A part answers when the button is let go where it went down.</summary>
    public void MouseUp(double x, double y, bool shift)
    {
        var pressed = Pressed;
        LetGo();
        scroll.Release();
        Press(default);
        MouseMove(x, y);
        if (Hover == pressed) Click(pressed);
    }

    /// <summary>What a click on a part does.</summary>
    void Click(BoxHit pressed)
    {
        if (Box is not { Open: true } box) return;
        if (Answers(pressed.Part) && Enabled(pressed))
        {
            if (deaf > 0) return;
            deaf = AnswerPause;
        }
        switch (pressed.Part)
        {
            case BoxSpot.Button: box.Press(pressed.Index); break;
            case BoxSpot.Check: box.Toggle(pressed.Index); break;
            case BoxSpot.Page: box.OpenPage(pressed.Index); break;
            case BoxSpot.Retract: box.Retract(); break;
            case BoxSpot.Step: box.Step(pressed.Index); break;
            case BoxSpot.Radio: box.Choose(pressed.Index); break;
            case BoxSpot.List: SetList(!ListOpen); break;
            case BoxSpot.Link: box.OpenLink(); break;
            case BoxSpot.Row: SetList(false); box.Choose(pressed.Index); break;
        }
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside()
    {
        LetGo();
        if (ListOpen) SetList(false);
    }

    public bool Wheel(double x, double y, int notches)
    {
        if (!HasScroll || scroll.Last == 0 || Closing) return false;
        scroll.Wheel(notches);
        return true;
    }
}
