namespace Ms2.Ui.Phone;

/// <summary>What a part is drawn with.</summary>
public enum PhoneLook
{
    None, Window, Panel, Grey, Yellow, Off, Cell, CellOn, Field, Slot, Dim, Divider, Thumb, Clear,
    /// <summary>A row of a list: one to choose, the head of a group, the chosen one.</summary>
    Card, CardHead, CardOn,
}

public enum PhoneAlign { Left, Middle, Right }

/// <summary>What a part is, for the finger and for the check of the drawn window.</summary>
public enum PhoneKind { Button, Tab, Slot, Field, Text, Panel, Line, Picture }

/// <summary>A piece of a line in one colour (0xRRGGBB).</summary>
public readonly record struct PhoneRun(string Text, uint Color, string Icon = null);

/// <summary>A text at its place: the middle of its capitals, and the left, middle or right of its ink.</summary>
public readonly record struct PhoneText(string Text, int Size, uint Color, int X, int Y, PhoneAlign Align = PhoneAlign.Left, int Outline = 0);

/// <summary>A picture in its box.</summary>
public readonly record struct PhoneIcon(string Name, PhoneRect Box, uint Color = 0xffffff)
{
    /// <summary>No picture: the box filled with the colour.</summary>
    public const string Fill = "fill";
}

/// <summary>What the layout asks of the font and the pictures. Sizes are pixels.</summary>
public interface IPhoneInk
{
    /// <summary>The height of the capitals.</summary>
    double Cap(int size);
    /// <summary>How far under the line of the text the capitals reach.</summary>
    double Drop(int size);
    /// <summary>Where the ink of a text begins and ends, from the place its first letter is set at.</summary>
    (double Left, double Right) Ink(string text, int size);
    /// <summary>The size of a picture's visible part, width over height; 0 when there is no such picture.</summary>
    double Shape(string icon);
}

/// <summary>One part of a phone window. The layout sets it, the canvas draws it, the finger finds it and the alignment check
/// measures it: there is one box for all of them.</summary>
public sealed class PhonePart
{
    public string Name;
    public PhoneKind Kind;
    public PhoneLook Look;
    public PhoneRect Box;
    /// <summary>The parts of one row have the same top, height, gap and text size.</summary>
    public string Row;
    public readonly List<PhoneText> Texts = new();
    public readonly List<PhoneIcon> Icons = new();
    /// <summary>What a tap does; null = the part takes none.</summary>
    public Action Tap;
    /// <summary>A field that clicks as a button does.</summary>
    public bool Clicks;
    /// <summary>What the tap acts on, where the name alone does not say it (the button of an item): when it changes under the finger,
    /// the release does nothing.</summary>
    public string Key;
    /// <summary>Quick taps on it all count (a digit, a step). Of any other part only the first of two quick taps does.</summary>
    public bool Again;
    /// <summary>Why the part cannot be used now: it looks switched off, and a tap says this.</summary>
    public string Why;
    /// <summary>A long press.</summary>
    public Action Hold;
    /// <summary>What a finger that stays on the part does again and again, in place of the tap (a step, a point);
    /// <see cref="RepeatEnd"/>: the finger left it after that.</summary>
    public Action Repeat, RepeatEnd;
    /// <summary>The finger lies or moves on it: where, 0 at its left end to 1 at its right one. In a list it follows a finger that goes
    /// sideways, or a tap; one that goes up or down moves the list.</summary>
    public Action<double> Slide;
    /// <summary>The number of the slot the owner draws the content of, -1 for none.</summary>
    public int Slot = -1;
    /// <summary>The slot's contents: a list of several kinds of slots tells them apart by it.</summary>
    public string Binding;
    /// <summary>The frame of the chosen slot; <see cref="Marked"/>: the white one of its counterpart; <see cref="Lit"/>: a place
    /// that can take what is being placed.</summary>
    public bool Chosen, Marked, Lit;
    /// <summary>Its content begins where that of the others in its column does (<see cref="PhoneKit.LineUp"/>).</summary>
    public bool Lined;
    /// <summary>A round part: a finger hits it only inside its circle, and its frames are round.</summary>
    public bool Round;
    /// <summary>A tap on it works while a place is waited for, and the wait goes on (<see cref="PhoneWindow.IsPlacing"/>): it leads
    /// to more places.</summary>
    public bool Keeps;
    /// <summary>A dot at the top right corner: something new is in there.</summary>
    public bool Dot;
    /// <summary>The label as it was asked for, with its text size (0 = no label).</summary>
    public string Label;
    public int LabelSize;

    public bool Off => Why != null;

    /// <summary>The point lies on the part.</summary>
    public bool Takes(double x, double y)
    {
        if (!Box.Has(x, y)) return false;
        if (!Round) return true;
        double dx = (2 * (x - Box.X) - Box.W) / Box.W, dy = (2 * (y - Box.Y) - Box.H) / Box.H;
        return dx * dx + dy * dy <= 1;
    }
}

/// <summary>A list in an area: its view, and its parts in the list's own coordinates (from the view's corner, before it moved).</summary>
public sealed class PhoneList
{
    public PhoneRect View;
    public readonly PhoneScroll Scroll = new();
    public readonly List<PhonePart> Parts = new();
    public int Content, Row;
    /// <summary>How far beyond its view it is still drawn, for the frame around a chosen slot at its edge.</summary>
    public int Rim;
    /// <summary>Where its scroll bar stands; no width = none.</summary>
    public PhoneRect Bar;

    public PhonePart Find(string name)
    {
        for (int i = 0; i < Parts.Count; i++) if (Parts[i].Name == name) return Parts[i];
        return null;
    }

    public void Clear() { Parts.Clear(); Rim = 0; }
    public void Sized() => Scroll.Size(Content, View.H, Row);

    public PhonePart At(double x, double y)
    {
        if (!View.Has(x, y)) return null;
        double lx = x - View.X, ly = y - View.Y + Scroll.Offset;
        PhonePart at = null;
        for (int i = Parts.Count - 1; i >= 0; i--)
        {
            if (!Parts[i].Takes(lx, ly)) continue;
            if (Parts[i].Tap != null || Parts[i].Slide != null) return Parts[i];
            at ??= Parts[i];        // a picture lying on a card: the card takes the finger
        }
        return at;
    }

    /// <summary>Moves the list so that a part shows whole.</summary>
    public void Show(PhonePart p)
    {
        int offset = Scroll.Offset;
        if (p.Box.Y < offset) Scroll.Jump(p.Box.Y);
        else if (p.Box.Bottom > offset + View.H)
            Scroll.Jump(Row > 0 ? (p.Box.Bottom - View.H + Row - 1) / Row * Row : p.Box.Bottom - View.H);
    }
}

/// <summary>A panel of a window with its parts and at most one list.</summary>
public sealed class PhoneArea
{
    public readonly string Name;
    public PhoneRect Box;
    public PhoneLook Look = PhoneLook.Panel;
    public readonly List<PhonePart> Parts = new();
    public readonly PhoneList List;
    /// <summary>Not shown, and takes no finger.</summary>
    public bool Hidden;
    /// <summary>It lies over the others: a tap beside it closes it.</summary>
    public bool Popup;
    /// <summary>What is darkened behind a popup.</summary>
    public PhoneRect Behind;
    /// <summary>Its parts are to be laid out again (<see cref="PhoneWindow.Settle"/>), and then drawn.</summary>
    public bool Stale = true;
    /// <summary>What the canvas has to draw again: everything, the frames of its slots, or the slots of <see cref="ChangedSlots"/>.</summary>
    public bool Dirty = true, Reframed;
    public readonly List<int> ChangedSlots = new();

    public PhoneArea(string name, bool list = false) { Name = name; if (list) List = new PhoneList(); }

    public PhonePart At(double x, double y)
    {
        for (int i = Parts.Count - 1; i >= 0; i--) if ((Parts[i].Tap != null || Parts[i].Slide != null) && Parts[i].Takes(x, y)) return Parts[i];
        return List?.At(x, y);
    }

    // asked for with every move of the finger: no closure
    public PhonePart Find(string name) => Named(Parts, name) ?? List?.Find(name);

    static PhonePart Named(List<PhonePart> parts, string name)
    {
        for (int i = 0; i < parts.Count; i++) if (parts[i].Name == name) return parts[i];
        return null;
    }
}
