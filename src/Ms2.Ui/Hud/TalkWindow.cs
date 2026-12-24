using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the talk window the mouse can be on. A choice and a reward item carry their index.</summary>
public enum TalkSpot { None, Panel, Choice, End, Next, Item, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack }

/// <summary>A place on the talk window.</summary>
public readonly record struct TalkHit(TalkSpot Part, int Index = 0);

/// <summary>
/// The npc talk (<see cref="TalkStage"/>) as the original window looks and behaves on a PC: where its page stands, the focus, the
/// scrolling and what the mouse does. The places are measured on the running window.
/// </summary>
public class TalkWindow : TalkStage, ITalkWindow, IDrawnWindow
{
    /// <summary>The panel: the strip at the bottom that takes the mouse, and the name's field that reaches over its edge.</summary>
    public const double PanelX = -1.45, PanelY = 862.85, PanelWidth = 1922, PanelHeight = 338;
    public const double NameX = 472, NameY = 835, NameWidth = 800, NameHeight = 60;
    /// <summary>The shown part of the text and the choices, and where the text starts in it.</summary>
    public const double ViewX = 374, ViewY = 894, ViewWidth = 1088, ViewHeight = 230, TextX = 474, TextWidth = 980;
    /// <summary>The text and the choices move by lines of this height, of which the view holds <see cref="ShownRows"/>.</summary>
    public const double RowHeight = 46;
    public const int ShownRows = 5;
    /// <summary>A choice, from the text's left edge.</summary>
    public const double ChoiceX = 34, ChoiceWidth = 954;
    public const double ButtonY = 1131, ButtonWidth = 168, ButtonHeight = 76, NextX = 1294, EndBesideX = 1124;
    public const double ScrollX = 1460, ScrollY = 894, ScrollWidth = 25, ScrollArrow = 25, ScrollTrack = 188, ScrollThumb = 94;
    /// <summary>The reward starts this far under the text's last line; its values, items and a maid's lines stand in it.</summary>
    public const double RewardGap = 2, ValueY = 59, ManyValuesY = 21.5, ValuePitch = 37.5, ItemsX = 320, ItemPitch = 76, ItemY = 58, MaidItemY = 15, MaidY = 16, MaidPitch = 35;
    public const double SlotX = 6, SlotY = 5, SlotSize = 60;
    /// <summary>From this many amounts on the reward has no title.</summary>
    const int ManyValues = 3;

    // ---- what the host gives

    /// <summary>A choice was clicked: the controller picks it when one click is enough.</summary>
    public Action<int> Clicked;
    public Func<int> ScrollSpeed { set => scroll.ScrollSpeed = value; }
    /// <summary>The rows a text takes, and how far it reaches below the last of them, as the canvas lays it out; without a canvas its line
    /// breaks count.</summary>
    public Func<string, (int Rows, double Over)> Measure;
    /// <summary>The mouse came to another part.</summary>
    public Action<TalkHit, TalkHit> Hovered;

    // ---- the page

    /// <summary>The choice with the focus.</summary>
    public int Focus { get; private set; }
    /// <summary>The end button stands left of the next button, and in its place when it is the only one.</summary>
    public double EndX => NextText != null ? EndBesideX : NextX;
    /// <summary>The rows the text takes.</summary>
    public int Lines { get; private set; } = 1;
    /// <summary>The height of the text, below which the choices or the reward begin: its rows, and what a larger text has more.</summary>
    public double TextHeight { get; private set; } = RowHeight;

    // ---- the text's lines

    protected override void Filled(bool page)
    {
        if (page) Focus = 0;   // another text hides the choices, the focus stays where it was
        Remeasure();
        scroll.MoveTo(0);
        MouseChanged();
    }
    protected override void PlacesChanged() => MouseChanged();
    protected override void Leaving() => MouseGone();

    /// <summary>The text is laid out anew (another text size).</summary>
    public void Remeasure()
    {
        var (rows, over) = Measure?.Invoke(Script) ?? (BreaksIn(Script), 0);
        Lines = Math.Max(1, rows);
        TextHeight = Lines * RowHeight + Math.Max(0, over);
        double height = TextHeight + (Reward != null ? RewardGap + RewardHeight : ChoiceCount * RowHeight);
        scroll.SetRows(ShownRows + (int)Math.Max(0, Math.Ceiling((height - ViewHeight) / RowHeight)), ShownRows);
    }

    static int BreaksIn(string text)
    {
        int lines = 1;
        foreach (char c in text) if (c == '\n') lines++;
        return lines;
    }

    readonly ListScroll scroll = new() { MinThumb = ScrollThumb, MaxThumb = ScrollThumb };
    /// <summary>The scroll bar, there when the text and the choices do not fit.</summary>
    public ListScroll Scroll => scroll;
    public bool HasScroll => scroll.Last > 0;
    /// <summary>The first shown row.</summary>
    public int FirstRow => scroll.First;

    public TalkWindow()
    {
        scroll.Place(ScrollX, ScrollY, ScrollWidth, ScrollArrow, ScrollTrack);
        scroll.Moved = () => { Mark(TalkDirty.Scroll); MouseChanged(); };
    }

    /// <summary>The top of a choice in the window.</summary>
    public double ChoiceY(int at) => ViewY + TextHeight + (at - FirstRow) * RowHeight;

    // ---- keys

    public void MoveFocus(int step)
    {
        if (PickCount == 0) { scroll.MoveTo(scroll.First + step); return; }
        if (step > 0)
        {
            // the focus waits until its choice is in view; hidden choices all count as the row below the text
            if (Lines + (ChoiceCount > 0 ? Focus : 0) >= scroll.First + ShownRows) { scroll.MoveTo(scroll.First + 1); return; }
            FocusChoice(Math.Min(Focus + 1, PickCount - 1));
            if (Lines + Focus >= scroll.First + ShownRows) scroll.MoveTo(scroll.First + 1);
        }
        else
        {
            bool first = Focus == 0;
            FocusChoice(Math.Max(0, Focus - 1));
            if (first || Lines + Focus < scroll.First) scroll.MoveTo(scroll.First - 1);
        }
    }

    public void FocusChoice(int at)
    {
        if (at == Focus || (uint)at >= (uint)PickCount) return;
        Focus = at;
        Mark(TalkDirty.Choices);
    }

    public void PickFocused() { if (PickCount > 0) Report?.Invoke("onSelect", new object[] { Focus }); }

    // ---- the reward

    public bool ManyLines => Values.Count >= ManyValues;
    public bool HasTitle => Reward is { ByMaid: false } && !ManyLines;
    public double ItemX(int at) => (Reward.ByMaid || Values.Count == 0 ? 0 : ItemsX) + at * ItemPitch;
    public double ItemTop => Reward?.ByMaid == true ? MaidItemY : ItemY;
    /// <summary>Where a line of the reward stands in it.</summary>
    public double LineY(int at) => Reward.ByMaid ? MaidY + at * MaidPitch : (ManyLines ? ManyValuesY : ValueY) + at * ValuePitch;
    /// <summary>The top of the reward in the window.</summary>
    public double RewardY => ViewY + TextHeight - FirstRow * RowHeight + RewardGap;
    double RewardHeight => Reward.ByMaid ? 88.5 : ManyLines ? ManyValuesY + (Values.Count - 1) * ValuePitch + 27 : 134;

    // ---- the mouse

    public bool Counting => Moving || scroll.Repeating;
    public bool Pressing => Pressed.Part != TalkSpot.None;

    public override void Advance(double dt)
    {
        if (scroll.Repeating) scroll.Advance(dt, Hover == Pressed);
        base.Advance(dt);
    }

    public TalkHit Hover { get; private set; }
    public TalkHit Pressed { get; private set; }
    double mouseX = double.NaN, mouseY;
    TalkHit released;    // what the last press and release were both on

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && x < left + width && y >= top && y < top + height;

    public TalkHit HitTest(double x, double y)
    {
        if (!Ready) return default;
        if (ButtonsShown && EndText != null && In(x, y, EndX, ButtonY, ButtonWidth, ButtonHeight)) return new(TalkSpot.End);
        if (ButtonsShown && NextText != null && In(x, y, NextX, ButtonY, ButtonWidth, ButtonHeight)) return new(TalkSpot.Next);
        if (HasScroll && scroll.PartAt(x, y) is var part and not ScrollPart.None)
            return new(part switch { ScrollPart.Up => TalkSpot.ScrollUp, ScrollPart.Down => TalkSpot.ScrollDown, ScrollPart.Thumb => TalkSpot.ScrollThumb, _ => TalkSpot.ScrollTrack });
        if (In(x, y, ViewX, ViewY, ViewWidth, ViewHeight))
        {
            if (ChoiceCount > 0 && x >= TextX + ChoiceX && x < TextX + ChoiceX + ChoiceWidth && (int)Math.Floor((y - ChoiceY(0)) / RowHeight) is var row && (uint)row < (uint)ChoiceCount)
                return new(TalkSpot.Choice, row);
            for (int i = 0; i < ItemCount; i++)
                if (Reward.Items[i] != null && ItemShown(i) && ItemPlace(i) is var p && In(x, y, p.X, p.Y, SlotSize, SlotSize)) return new(TalkSpot.Item, i);
        }
        return In(x, y, PanelX, PanelY, PanelWidth, PanelHeight) || In(x, y, NameX, NameY, NameWidth, NameHeight) ? new(TalkSpot.Panel) : default;
    }

    /// <summary>An item's slot at rest.</summary>
    public (double X, double Y) ItemPlace(int at) => (TextX + ItemX(at) + SlotX, RewardY + ItemTop + SlotY);

    /// <summary>What lies under the resting mouse changed.</summary>
    void MouseChanged() { if (!double.IsNaN(mouseX)) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(TalkHit hit)
    {
        if (hit == Hover) return;
        var from = Hover;
        Hover = hit;
        Mark(TalkDirty.Hover);
        Hovered?.Invoke(from, hit);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (scroll.Dragging) { scroll.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    public void MouseGone()
    {
        mouseX = double.NaN;
        scroll.Release();
        Press(default);
        SetHover(default);
    }

    void Press(TalkHit hit)
    {
        if (hit == Pressed) return;
        Pressed = hit;
        Mark(TalkDirty.Hover);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (TalkSpot.None, "no part"), (TalkSpot.Panel, "the window's picture and its texts"), (TalkSpot.Item, "an item of the reward, which only explains itself"),
        (TalkSpot.ScrollTrack, "the bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h.Part) ? PartSounds[(int)h.Part] : null;
    /// <summary>An arrow at its end of the list is off.</summary>
    public bool Enabled(TalkSpot part) => part switch { TalkSpot.ScrollUp => FirstRow > 0, TalkSpot.ScrollDown => FirstRow < scroll.Last, _ => true };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        released = default;
        Press(Hover);
        if (PartOf(Hover.Part) is var part and not ScrollPart.None) scroll.Press(part, y);
    }

    static ScrollPart PartOf(TalkSpot part) => part switch
    {
        TalkSpot.ScrollUp => ScrollPart.Up, TalkSpot.ScrollDown => ScrollPart.Down, TalkSpot.ScrollThumb => ScrollPart.Thumb, TalkSpot.ScrollTrack => ScrollPart.Track, _ => ScrollPart.None,
    };

    public void MouseUp(double x, double y, bool shift)
    {
        var pressed = Pressed;
        scroll.Release();
        Press(default);
        MouseMove(x, y);
        released = Hover == pressed ? pressed : default;
    }

    /// <summary>The press and the release were a click: on a choice it gives the focus, on a button it is the button's.</summary>
    public void Click()
    {
        if (!Ready) return;
        switch (released.Part)
        {
            case TalkSpot.Choice: FocusChoice(released.Index); Clicked?.Invoke(released.Index); break;
            case TalkSpot.End: Report?.Invoke("onEnd", Array.Empty<object>()); break;
            // beside a list the button picks the choice with the focus
            case TalkSpot.Next when PickCount > 0: PickFocused(); break;
            case TalkSpot.Next: Report?.Invoke("onNext", Array.Empty<object>()); break;
        }
    }

    /// <summary>The second click of two on one spot: it picks a choice. A button takes it as another click.</summary>
    public void DoubleClick()
    {
        if (Ready && released.Part == TalkSpot.Choice) { FocusChoice(released.Index); PickFocused(); }
        else Click();
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside() { }

    public bool Wheel(double x, double y, int notches)
    {
        if (!Ready || !HasScroll) return false;
        scroll.Wheel(notches);
        return true;
    }
}
