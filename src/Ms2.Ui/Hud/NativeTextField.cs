using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// One line of text entry of a native window: the text, its caret, selection and scroll, and what an input method is
/// composing in it. The committed text lives in an <see cref="AsTextField"/> on the window's clip, so the keys, the
/// clipboard, the input method, the on-screen keyboard and everything that asks "is a text field focused" treat it as they
/// treat a movie's field. That field is never drawn and takes no mouse: the window draws <see cref="Shown"/> and hands the
/// mouse over, and every x here is measured with the text as it is painted (<see cref="Pens"/>), which the text size
/// option makes different from the movie's.
/// <para><see cref="Update"/> works the drawing out and does nothing while nothing changed.</para>
/// </summary>
public sealed class NativeTextField : ITextLine
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AsTextField, NativeTextField> all = new();

    /// <summary>The entry around <paramref name="field"/> when that is one's field, or null.</summary>
    public static NativeTextField Of(object field) => field is AsTextField tf && all.TryGetValue(tf, out var one) ? one : null;

    readonly Player player;

    /// <summary>The field that holds the committed text and the focus. Its place is read by what looks for the field from outside:
    /// the on-screen keyboard, an input method's window, the screen reader.</summary>
    public AsTextField Field { get; }

    /// <summary>Where the pen stands before each character of a painted text and after its last (one more than its length),
    /// in window units from the text's start. A character that shares its picture with the one before has that one's end.</summary>
    public Func<string, double[]> Pens { get; set; }

    /// <summary>The width the text shows in, in window units.</summary>
    public double Room { get; set; }

    /// <summary>Where the window draws the text, in window units: the text's room and the field's place.</summary>
    public void Place(double x, double y, double w, double h)
    {
        Room = w;
        (Field.x, Field.y, Field.width, Field.height) = (x, y, w, h);
    }

    /// <summary>Where a text narrower than its room stands: 0 left, 0.5 in the middle, 1 right.</summary>
    public double Align { get; set; }

    /// <summary>The committed text changed by a key, the clipboard or a finished composition; not by <see cref="SetText"/>.</summary>
    public event Action Changed;
    /// <summary>The field got the keyboard focus (true) or lost it.</summary>
    public event Action<bool> FocusChanged;

    public NativeTextField(Player player, AsContainer parent, string name, int maxChars, string restrict = null)
    {
        this.player = player;
        var rt = player.RT;
        Field = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        Field.name = name;
        Field.type = "input";
        Field.maxChars = maxChars;
        if (restrict != null) Field.restrict = restrict;
        Field.mouseEnabled = false;
        Field.visible = false;      // the view makes nothing for it, no caret either
        parent.addChild(Field);
        all.Add(Field, this);
        Listen("textInput", () => { if (typed) keyboard++; typed = true; });
        Listen("change", () => { typed = false; Changed?.Invoke(); });
        Listen("focusIn", () => FocusChanged?.Invoke(true));
        Listen("focusOut", () => { dragging = false; FocusChanged?.Invoke(false); });
    }

    void Listen(string type, Action f)
    {
        var rt = player.RT;
        player.Call(Field, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod("field." + type, (_, _) => { f(); return Rt.Undef; })) });
    }

    // ---- the text

    public string Text => Field.Text;
    public bool Focused => ReferenceEquals(player.Focus, Field) && Field.OnStage;

    public void Focus(bool on)
    {
        if (on != Focused) player.SetFocus(on ? Field : null, null);
    }

    /// <summary>Replaces the text from outside of the keys, the caret at its end.</summary>
    public void SetText(string text)
    {
        text ??= "";
        if (Field.Text != text) Field.text = text;
        Select(text.Length, text.Length);
        keyboard++;
    }

    /// <summary>Replaces the text with <paramref name="html"/>, a linked item's name in its colour. The caret is the caller's.</summary>
    public void SetHtml(string html)
    {
        Field.htmlText = html;
        keyboard++;
    }

    /// <summary>Selects from <paramref name="anchor"/> to <paramref name="caret"/>, which may stand before it.</summary>
    public void Select(int anchor, int caret)
    {
        anchor = Whole(anchor); caret = Whole(caret);
        if (anchor == Anchor && caret == Field.caretIndex) return;
        Field.setSelection(anchor, caret);
        keyboard++;
    }

    int Anchor => Field.CaretAtBegin ? Field.SelEnd : Field.SelBegin;

    // never between the two halves of one character
    int Whole(int at)
    {
        var t = Field.Text;
        at = Math.Clamp(at, 0, t.Length);
        return at > 0 && at < t.Length && char.IsLowSurrogate(t[at]) && char.IsHighSurrogate(t[at - 1]) ? at + 1 : at;
    }

    /// <summary>
    /// What is being composed becomes text, as when the client sends a line with the composition at its end. The caller drops
    /// the system's composition after it (<see cref="ImeComposition.Finish"/>). True when something was put in.
    /// </summary>
    public bool Finish(ImeComposition comp)
    {
        if (comp is not { Active: true } || !Focused) return false;
        string text = comp.Finish();
        player.TypeInto(Field, text);
        keyboard++;
        return true;
    }

    /// <summary>
    /// Goes up when the text or the caret changed by anything but the keys, or a key was refused. An on-screen keyboard that
    /// edits a copy of its own (Android's does) has to be given the text again then, or its next correction deletes the
    /// wrong characters. It goes up at each press on the field as well: the player can close such a keyboard without the field
    /// losing the focus, and asks for it again with a tap.
    /// </summary>
    public int KeyboardVersion { get { if (typed) { typed = false; keyboard++; } return keyboard; } }
    /// <summary>The player tapped the field and nothing else came of it: the on-screen keyboard is wanted.</summary>
    public void AskKeyboard() => keyboard++;
    int keyboard;
    bool typed;      // a character came and the field has not said it took it

    // ---- the mouse, in window units from the room's left edge

    bool dragging, twice;
    double pressX = double.NaN;
    uint pressTime;

    /// <summary>
    /// A press on the field: it takes the focus and the caret goes to the character edge nearest <paramref name="x"/>. With
    /// Shift the selection is extended to there; a second press at the same place within
    /// <see cref="AsTextField.DoubleClickMs"/> selects the word, a third all.
    /// </summary>
    public void Press(double x, bool shift, uint timeMs)
    {
        // asked before the focus moves the text: the player aimed at what was drawn
        int at = IndexAt(x), told = keyboard;
        Focus(true);
        bool again = Math.Abs(x - pressX) < 1 && unchecked(timeMs - pressTime) <= AsTextField.DoubleClickMs;
        (pressX, pressTime) = (x, timeMs);
        if (again && twice) { twice = false; Select(0, Field.Text.Length); }
        else
        {
            twice = again;
            dragging = !again;
            if (again) { var (from, to) = WordAt(at); Select(from, to); }
            else Select(shift ? Anchor : at, at);
        }
        if (keyboard == told) keyboard++;
    }

    /// <summary>The mouse moved with the button held since <see cref="Press"/>; it may be outside of the room, and the text
    /// follows it.</summary>
    public void Drag(double x)
    {
        if (!dragging) return;
        if (Math.Abs(x - pressX) >= 1) pressX = double.NaN;
        Select(Anchor, IndexAt(x));
    }

    public void Release() => dragging = false;

    /// <summary>The button is held since a press on the field.</summary>
    public bool Dragging => dragging;

    (int From, int To) WordAt(int at)
    {
        var t = Field.Text;
        int from = at, to = at;
        while (from > 0 && char.IsLetterOrDigit(t[from - 1])) from--;
        while (to < t.Length && char.IsLetterOrDigit(t[to])) to++;
        return (from, to);
    }

    /// <summary>The character edge of the committed text nearest <paramref name="x"/>.</summary>
    public int IndexAt(double x)
    {
        int n = Field.Text.Length;
        if (n == 0 || pens == null) return 0;
        x -= Start;
        int best = 0;
        for (int i = 1; i < pens.Length; i++)
            if (Math.Abs(pens[i] - x) < Math.Abs(pens[best] - x)) best = i;
        // the characters of a composition are not in the text yet
        if (compEnd > compStart) best = best <= compStart ? best : best <= compEnd ? compStart : best - (compEnd - compStart);
        return Whole(Math.Min(best, n));
    }

    // ---- what is drawn

    /// <summary>The text as it is painted: the committed one with what is being composed in it, stars for a password.</summary>
    public string Shown { get; private set; } = "";
    /// <summary>Where the text starts, from the room's left edge: left of it once it is longer than its room.</summary>
    public double Start { get; private set; }
    /// <summary>The caret from the room's left edge.</summary>
    public double CaretX { get; private set; }
    /// <summary>The part of the text (character indexes in <see cref="Shown"/>) that is selected, and its place cut at the room.</summary>
    public (int From, int To) Selected { get; private set; }
    public (double Left, double Right) SelectedAt { get; private set; }
    /// <summary>The part being composed and the clause of it that is chosen, cut at the room; empty when there is none.</summary>
    public (double Left, double Right) Composed { get; private set; }
    public (double Left, double Right) Clause { get; private set; }
    public bool Composing => compEnd > compStart;
    /// <summary>The parts of the text with a colour of their own (a linked item's or quest's name), in the text's order.</summary>
    public int ColorCount => colors.Count;
    public (double Left, double Right, uint Rgb) ColorAt(int index)
    {
        var (from, to, rgb) = colors[index];
        var (left, right) = Cut(from, to);
        return (left, right, rgb);
    }
    readonly List<(int From, int To, uint Rgb)> colors = new();
    /// <summary>Nothing is there: the window shows the field's hint.</summary>
    public bool Empty => Shown.Length == 0;

    /// <summary>Goes up when something of the above changed, and when the caret moved (<see cref="CaretVersion"/> only then):
    /// a caret that moves is shown at once.</summary>
    public int Version { get; private set; }
    public int CaretVersion { get; private set; }

    double[] pens;
    int compStart, compEnd, compCaret;
    int seenText = -1, seenComp = -1, seenCaret = -1, seenAnchor = -1;
    double seenRoom, seenAlign;
    bool seenFocus, again;

    /// <summary>The texts are measured again: the text size, the font or the scale changed.</summary>
    public void Remeasure() => again = true;

    /// <summary>Works out what is drawn. <paramref name="comp"/> is the window's composition while this field has the input
    /// method, else null. True when something changed.</summary>
    public bool Update(ImeComposition comp)
    {
        if (comp is { Active: false }) comp = null;
        bool focused = Focused;
        int text = Field.TextVersion, ime = comp?.Version ?? 0, caret = Field.caretIndex, anchor = Anchor;
        bool textChanged = again || text != seenText || ime != seenComp || (comp != null && (caret != seenCaret || anchor != seenAnchor));
        bool caretMoved = textChanged || caret != seenCaret || anchor != seenAnchor;
        if (!caretMoved && Room == seenRoom && Align == seenAlign && focused == seenFocus) return false;
        if (Pens == null) return false;
        if (caretMoved || focused != seenFocus) CaretVersion++;
        again = false;
        (seenText, seenComp, seenCaret, seenAnchor, seenRoom, seenAlign, seenFocus) = (text, ime, caret, anchor, Room, Align, focused);
        int clauseStart = 0, clauseEnd = 0;
        if (textChanged)
        {
            string shown;
            if (comp != null) shown = comp.Compose(Field.DrawnText, Field.SelBegin, Field.SelEnd, out compStart, out compEnd, out compCaret, out clauseStart, out clauseEnd);
            else { shown = Field.DrawnText; compStart = compEnd = 0; }
            Shown = shown;
            pens = Pens(shown);
            FindColors();
        }
        int at = Math.Min(Composing ? compCaret : caret, Shown.Length);
        double whole = pens[^1], pen = pens[at], last = Room - CaretWidth;
        if (whole <= last) Start = Math.Round((last - whole) * Align);
        else
        {
            // the caret stays in the room, and no gap opens behind the text's end; without the focus its beginning shows
            double start = focused ? Math.Min(Start, 0) : 0;
            if (pen + start > last) start = last - pen;
            if (pen + start < 0 && focused) start = -pen;
            Start = focused ? Math.Max(start, last - whole) : 0;
        }
        CaretX = Start + pen;
        bool sel = focused && !Composing && Field.SelEnd > Field.SelBegin;
        Selected = sel ? (Field.SelBegin, Math.Min(Field.SelEnd, Shown.Length)) : (0, 0);
        SelectedAt = Cut(Selected.From, Selected.To);
        Composed = Cut(compStart, compEnd);
        if (textChanged) clause = (clauseStart, clauseEnd);
        Clause = Cut(clause.From, clause.To);
        Version++;
        return true;
    }

    /// <summary>The caret's width in window units; the room keeps it free behind the text.</summary>
    public const double CaretWidth = 1;

    (int From, int To) clause;

    // what is being composed stands in the text's place and has the field's colour
    void FindColors()
    {
        colors.Clear();
        int own = compEnd - compStart, taken = Composing ? Field.SelEnd - Field.SelBegin : 0;
        for (int i = 0; i < Shown.Length; i++)
        {
            if (i >= compStart && i < compEnd) continue;
            if (Field.ColorOf(i < compEnd ? i : i - own + taken) is not { } rgb) continue;
            if (colors.Count > 0 && colors[^1] is var last && last.To == i && last.Rgb == rgb) colors[^1] = (last.From, i + 1, rgb);
            else colors.Add((i, i + 1, rgb));
        }
    }

    (double Left, double Right) Cut(int from, int to) =>
        to <= from ? (0, 0) : (Math.Clamp(Start + pens[from], 0, Room), Math.Clamp(Start + pens[to], 0, Room));
}
