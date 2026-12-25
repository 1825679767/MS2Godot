using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Measures a drawn phone window: that every text and picture is on the screen where the layout has it, whole, and that the layout
/// keeps the rules: contents centred, rows and gaps equal, edges shared, margins kept, nothing over another thing, nothing too small
/// for a finger. Every fault names the area and the part.
/// </summary>
public sealed class PhoneMeasure
{
    /// <summary>How far a middle or an edge may be off, in pixels.</summary>
    const double Off = 1.01;
    /// <summary>The same for the edges of a drawn text: the tip of a slanted letter fills less than half of its last pixel.</summary>
    const double Thin = 1.5;

    readonly PhoneWindow window;
    readonly PhoneMetrics m;
    readonly PhoneInk ink;
    readonly PhoneArt art;
    readonly byte[] pixels;
    readonly int width, height;
    public readonly List<string> Faults = new();
    /// <summary>What was measured, so that a check that measured nothing does not pass.</summary>
    public int Texts, Pictures, Buttons, Rows;

    /// <summary>How far around a place it is looked for, and how much a picture's colour differs from the ground to be seen.</summary>
    const int Room = 6, Far = 40;

    /// <summary>The free texts, buttons and places of the area being measured, where they are on the screen.</summary>
    readonly List<(PhonePart Part, Rect2 Box)> free = new();

    readonly Func<string, bool> file;

    /// <summary>What cuts the part: a list's view, else nothing.</summary>
    readonly record struct Seen(PhoneArea Area, PhonePart Part, PhoneRect Box, int Dx, int Dy, PhoneRect View = default);
    /// <summary>Where the measured picture's corner stands on the screen.</summary>
    Vector2I corner;
    /// <summary>Where on the screen a part that is pressed may stand.</summary>
    PhoneRect safe;

    PhoneMeasure(PhoneWindow window, PhoneMetrics m, PhoneInk ink, PhoneArt art, Image picture, Func<string, bool> file = null)
    {
        (this.window, this.m, this.ink, this.art, this.file) = (window, m, ink, art, file);
        using var rgb = (Image)picture.Duplicate();
        rgb.Convert(Image.Format.Rgb8);
        (pixels, width, height) = (rgb.GetData(), rgb.GetWidth(), rgb.GetHeight());
        safe = new PhoneRect(m.SafeLeft, m.SafeTop, m.SafeRight - m.SafeLeft, m.SafeBottom - m.SafeTop);
    }

    /// <param name="file">Whether the data has a picture file; those it has must be drawn.</param>
    public static PhoneMeasure Of(PhoneWindow window, PhoneInk ink, PhoneArt art, Image picture, Func<string, bool> file = null)
    {
        var c = new PhoneMeasure(window, window.M, ink, art, picture, file);
        c.Run();
        return c;
    }

    /// <summary>The view of a small window's list, which is the window's own and not its area's.</summary>
    PhoneRect smallView;

    /// <summary>Measures one of the small windows of ours, whose corner is at <paramref name="corner"/> on the screen.</summary>
    public static PhoneMeasure Of(SmallWindow small, Vector2I corner, bool touch, PhoneInk ink, PhoneArt art, Image screen)
    {
        using var own = screen.GetRegion(new Rect2I(corner, new Vector2I(small.Box.W, small.Box.H)));
        var c = new PhoneMeasure(null, small.Kit.M, ink, art, own) { corner = corner };
        // a desktop's screen has no edge to keep clear of, and its metrics know only the height
        if (!touch) c.safe = new PhoneRect(0, 0, screen.GetWidth(), screen.GetHeight());
        var a = new PhoneArea("window") { Box = small.Box };
        var parts = small.Parts.Select(p => new Seen(a, p, p.Box, 0, 0)).ToList();
        List<Seen> listed = null;     // with the ones the view cuts: they are neighbours too
        if (small.List is { } list)
        {
            c.smallView = list.View;
            int dx = list.View.X, dy = list.View.Y - list.Scroll.Offset;
            listed = list.Parts.Select(p => new Seen(a, p, p.Box.Moved(dx, dy), dx, dy, list.View)).Where(s => list.View.Meets(s.Box)).ToList();
            parts.AddRange(listed.Where(s => list.View.Has(s.Box) && s.Part.Texts.All(t => Whole(list.View, t.Y + s.Dy, PhoneKit.LinePitch(t.Size)))));
        }
        foreach (var s in parts) c.Measure(s.View.Empty ? s : s with { View = Alone(s, listed) });
        c.Row(a, parts);
        c.Overlaps(a, parts);
        c.Margins(a, parts);
        if (c.Texts == 0 || c.Buttons == 0) c.Faults.Add("window: nothing to measure");
        return c;
    }

    /// <summary>A line of text around its middle is not cut by the view: letters reach further than the box of their part.</summary>
    static bool Whole(PhoneRect view, int middle, int pitch) => middle - pitch / 2 >= view.Y && middle + pitch / 2 <= view.Bottom;

    /// <summary>The room around a text or picture of a list in which only its own pixels are looked for: up to half of the way to the
    /// lines and pictures next to it, which stand closer than <see cref="Room"/> in a list of small text.</summary>
    static PhoneRect Alone(in Seen s, List<Seen> parts)
    {
        var (b, v) = (s.Box, s.View);
        int x0 = v.X, y0 = v.Y, x1 = v.Right, y1 = v.Bottom;
        foreach (var o in parts)
        {
            if (o.Part == s.Part || o.View.Empty || o.Box.Empty) continue;
            var q = o.Box;
            bool level = q.Y < b.Bottom && b.Y < q.Bottom;
            if (level && q.Right <= b.X) x0 = Math.Max(x0, (q.Right + b.X) / 2);
            else if (level && q.X >= b.Right) x1 = Math.Min(x1, (b.Right + q.X + 1) / 2);
            else if (q.Bottom <= b.Y) y0 = Math.Max(y0, (q.Bottom + b.Y) / 2);
            else if (q.Y >= b.Bottom) y1 = Math.Min(y1, (b.Bottom + q.Y + 1) / 2);
        }
        return new PhoneRect(x0, y0, x1 - x0, y1 - y0);
    }

    void Fault(PhoneArea a, string part, string what) => Faults.Add($"{a.Name} / {part}: {what}");

    // ---- pixels

    (int R, int G, int B) At(int x, int y)
    {
        x = Math.Clamp(x, 0, width - 1); y = Math.Clamp(y, 0, height - 1);
        int i = (y * width + x) * 3;
        return (pixels[i], pixels[i + 1], pixels[i + 2]);
    }

    static int Differ((int R, int G, int B) a, (int R, int G, int B) b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    /// <summary>The box of what stands out from its ground around a place: of each row, more than half of the way from the colour at
    /// the row's left to <paramref name="color"/>, or without a colour more than <see cref="Far"/> from it. <paramref name="faint"/>: half
    /// of that is enough, for what never gets its full colour (the dots of a small text) or has nearly the ground's (a dark edge).</summary>
    (double X, double Y, double Right, double Bottom)? Drawn(double left, double top, double right, double bottom, PhoneRect within, uint? color, bool faint = false)
    {
        int x0 = Math.Max(within.X, (int)Math.Floor(left) - Room), x1 = Math.Min(within.Right, (int)Math.Ceiling(right) + Room);
        int y0 = Math.Max(within.Y, (int)Math.Floor(top) - Room), y1 = Math.Min(within.Bottom, (int)Math.Ceiling(bottom) + Room);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = y0; y < y1; y++)
        {
            var ground = At(Math.Min(x0, (int)Math.Floor(left) - 2), y);     // a part may begin at the very edge of its list
            for (int x = x0; x < x1; x++)
            {
                var p = At(x, y);
                bool on;
                if (color is { } c)
                {
                    int r = (int)(c >> 16 & 255) - ground.R, g = (int)(c >> 8 & 255) - ground.G, b = (int)(c & 255) - ground.B;
                    int full = r * r + g * g + b * b;
                    on = full > 900 && (faint ? 4 : 2) * ((p.R - ground.R) * r + (p.G - ground.G) * g + (p.B - ground.B) * b) > full;
                }
                else on = Differ(p, ground) > (faint ? Far / 2 : Far);
                if (!on) continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
        }
        return maxX < 0 ? null : (minX, minY, maxX + 1, maxY + 1);
    }

    // ---- the window

    static string NameOf(PhonePart p) => string.IsNullOrEmpty(p.Label) || p.Label == p.Name ? p.Name : $"{p.Name} \"{p.Label}\"";

    /// <summary>The parts on the screen: those of a list where it stands, without the ones its view cuts.</summary>
    List<Seen> Shown(PhoneArea a)
    {
        var all = a.Parts.Select(p => new Seen(a, p, p.Box, 0, 0)).ToList();
        if (a.List is not { } list || list.View.Empty) return all;
        int dx = list.View.X, dy = list.View.Y - list.Scroll.Offset;
        foreach (var p in list.Parts)
        {
            var box = p.Box.Moved(dx, dy);
            if (list.View.Has(box) || p.Box.Empty) all.Add(new Seen(a, p, box, dx, dy, list.View));
        }
        return all;
    }

    void Run()
    {
        bool under = !window.Popup.Hidden && !window.Popup.Behind.Empty;     // what a dimmed window shows is measured without its box
        var areas = window.Areas.Where(a => !a.Hidden && a != window.Frame).ToList();
        foreach (var a in areas)
        {
            if (under && a != window.Popup && a != window.Note) continue;
            var parts = Shown(a);
            if (!window.Note.Hidden && a != window.Note)
                parts.RemoveAll(s => window.Note.Parts.Any(n => n.Box.Meets(s.Box)));
            if (!window.Popup.Hidden && a != window.Popup) parts.RemoveAll(s => window.Popup.Box.Meets(s.Box));
            free.Clear();
            foreach (var s in parts)
                if (s.Part.Kind is PhoneKind.Button or PhoneKind.Tab or PhoneKind.Slot && s.Part.Look != PhoneLook.None) free.Add((s.Part, new Rect2(s.Box.X, s.Box.Y, s.Box.W, s.Box.H)));
                else if (s.Part.Kind == PhoneKind.Text) foreach (var t in s.Part.Texts)
                    if (!string.IsNullOrWhiteSpace(t.Text)) free.Add((s.Part, ink.Where(t with { X = t.X + s.Dx, Y = t.Y + s.Dy }).Box));
            lined.Clear();
            foreach (var s in parts) Measure(s);
            Lines();
            Row(a, parts);
            Overlaps(a, parts);
            AtRest(a, parts);
            if (a != window.Bar && a != window.Note) Margins(a, parts);
        }
        Areas(areas.Where(a => a != window.Bar && !a.Popup && a != window.Note).ToList());
        TitleBar(areas);
        if (!under) Frames();
        if (Texts == 0 || Buttons == 0 && !under) Faults.Add("window: nothing to measure");
    }

    /// <summary>The room of one text or picture of a part: it ends where the next one above or below begins, of the part or of the
    /// free texts, buttons and places around it, and beside the next one of its line. What lies over another is a fault of its own.</summary>
    PhoneRect Between(in Seen s, PhoneRect room, double left, double top, double right, double bottom)
    {
        int from = room.Y, to = room.Bottom, start = room.X, end = room.Right;
        void Other(double l, double t, double r, double b, bool text = false)
        {
            if (text && r + 1 <= left - 1) r++;      // the soft edge of a letter, or the ground would be taken from it
            // on the side it is farthest away: a tail that hangs a pixel into this line at the row's other end cuts nothing above it
            double over = top - b, under = t - bottom, before = left - r, after = l - right;
            double most = Math.Max(Math.Max(over, under), Math.Max(before, after));
            if (most < -1) return;
            if (most == over) from = Math.Max(from, (int)Math.Ceiling(b));
            else if (most == under) to = Math.Min(to, (int)Math.Floor(t));
            else if (most == before) start = Math.Max(start, (int)Math.Ceiling(r));
            else end = Math.Min(end, (int)Math.Floor(l));
        }
        foreach (var t in s.Part.Texts)
        {
            if (string.IsNullOrWhiteSpace(t.Text)) continue;
            var (e, _) = ink.Where(t with { X = t.X + s.Dx, Y = t.Y + s.Dy });
            Other(e.Position.X, e.Position.Y, e.End.X, e.End.Y, true);
        }
        var self = s.Part;
        foreach (var (part, b) in free) if (part != self) Other(b.Position.X, b.Position.Y, b.End.X, b.End.Y);
        foreach (var i in s.Part.Icons) if (PhoneArt.Owns(i.Name)) Other(i.Box.X + s.Dx, i.Box.Y + s.Dy, i.Box.Right + s.Dx, i.Box.Bottom + s.Dy);
        return new PhoneRect(start, from, end - start, to - from);
    }

    void Measure(in Seen s)
    {
        var (a, p, box) = (s.Area, s.Part, s.Box);
        bool button = p.Kind is PhoneKind.Button or PhoneKind.Tab;
        // a list cuts what it shows
        var room = s.View.Empty ? new PhoneRect(0, 0, width, height) : s.View;
        if (!a.Box.Empty && a.Box.Less(Line) is var inner && inner.Has(box)) room = Common(room, inner);      // the area's own line is not what is in it
        if (button) room = box;
        else if (p.Kind == PhoneKind.Slot && p.Look != PhoneLook.None) room = box.Less(m.S(4));      // its frame is not what is in it
        else if (p.Kind == PhoneKind.Picture && p.Look == PhoneLook.Field) room = box.Less(m.S(4));      // a bar's field neither
        if (button && p.Look != PhoneLook.None) { Buttons++; Body(s); }
        if (p.Chosen) Ring(s);
        if (p.Kind == PhoneKind.Slot) InSlot(s);
        if (button || p.Tap != null && p.Look != PhoneLook.None)
        {
            if (box.W < m.Tap || box.H < m.Tap) Fault(a, NameOf(p), $"{box.W}x{box.H} is less than 7 mm ({m.Tap})");
            var on = box.Moved(corner.X, corner.Y);
            if (!safe.Has(on)) Fault(a, NameOf(p), $"{box} leaves the safe part of the screen");
        }
        double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, bottom = double.MinValue;
        double drawnLeft = double.MaxValue, drawnRight = double.MinValue;
        void Hold(double l, double t, double r, double b, double dl, double dr)
        {
            left = Math.Min(left, l); right = Math.Max(right, r); top = Math.Min(top, t); bottom = Math.Max(bottom, b);
            drawnLeft = Math.Min(drawnLeft, dl); drawnRight = Math.Max(drawnRight, dr);
        }
        foreach (var i in p.Icons)
        {
            var at = i.Box.Moved(s.Dx, s.Dy);
            if (!PhoneArt.Owns(i.Name) && file?.Invoke(i.Name) == true && Drawn(at.X, at.Y, at.Right, at.Bottom, at, null) == null) Fault(a, NameOf(p), $"its picture {i.Name} is not drawn");
            // an item's icon is a file's picture, and a second colour lies in the first one's box
            if (i.Name is SmallWindow.TickOn or SmallWindow.TickOff)
            {
                Pictures++;
                // its label begins close beside it
                var beside = new PhoneRect(box.X, box.Y, at.Right + 3 - box.X, box.H);
                if (Drawn(at.X, at.Y, at.Right, at.Bottom, beside, null) is not { } t) Fault(a, NameOf(p), "its tick box is not drawn");
                else if (Math.Abs(t.X - at.X) > 2 * Off || Math.Abs(t.Right - at.Right) > 2 * Off || Math.Abs(t.Y - at.Y) > 2 * Off || Math.Abs(t.Bottom - at.Bottom) > 2 * Off)
                    Fault(a, NameOf(p), $"its tick box is drawn at {t}, not at {at}");
                Hold(at.X, at.Y, at.Right, at.Bottom, at.X, at.Right);
                continue;
            }
            if (!PhoneArt.Owns(i.Name) || (i.Name == PhoneIcon.Fill && i != p.Icons[0])) continue;
            Pictures++;
            var clear = Between(s, room, at.X, at.Y, at.Right, at.Bottom);
            var seen = Drawn(at.X, at.Y, at.Right, at.Bottom, clear, null);
            if (seen is not { } d) { Fault(a, NameOf(p), $"its picture {i.Name} is not drawn"); continue; }
            // a dark edge is not seen on a dark ground: what is seen of the same picture on the same ground
            int from = Math.Min(Math.Max(clear.X, at.X - Room), at.X - 2);
            Rect2I? Expected(int far) => art.Seen(i.Name, at.W, at.H, PhoneArt.Rgb(i.Color), y => { var g = At(from, at.Y + y); return Color.Color8((byte)g.R, (byte)g.G, (byte)g.B); }, far);
            bool Beside((double X, double Y, double Right, double Bottom) d, Rect2I e) => Math.Abs(d.X - at.X - e.Position.X) > Off || Math.Abs(d.Right - at.X - e.End.X) > Off
                || Math.Abs(d.Y - at.Y - e.Position.Y) > Off || Math.Abs(d.Bottom - at.Y - e.End.Y) > Off;
            if (i.Name == PhoneIcon.Fill)
            {
                if (Math.Abs(d.X - at.X) > Off || Math.Abs(d.Right - at.Right) > Off || Math.Abs(d.Y - at.Y) > Off || Math.Abs(d.Bottom - at.Bottom) > Off)
                    Fault(a, NameOf(p), $"its fill is drawn at {d}, not at {at}");
            }
            else if (Expected(Far) is not { } e)
                Fault(a, NameOf(p), $"nothing is seen of its picture {i.Name} on this ground");
            else if (Beside(d, e) && !(Drawn(at.X, at.Y, at.Right, at.Bottom, clear, null, faint: true) is { } fd
                && Expected(Far / 2) is { } fe && !Beside(fd, fe)))
                Fault(a, NameOf(p), $"its picture {i.Name} is drawn at {d}, not at ({at.X + e.Position.X}, {at.Y + e.Position.Y}, {at.X + e.End.X}, {at.Y + e.End.Y})");
            Hold(at.X, at.Y, at.Right, at.Bottom, d.X, d.Right);
        }
        double cap = 0;
        foreach (var t in p.Texts)
        {
            if (string.IsNullOrWhiteSpace(t.Text)) continue;
            Texts++;
            var (e, middle) = ink.Where(t with { X = t.X + s.Dx, Y = t.Y + s.Dy });
            if (s.Dx != 0 || s.Dy != 0)
            {
                // a list cuts what hangs under the letters of its last line
                var view = a.List?.View ?? smallView;
                float from = Math.Max(e.Position.Y, view.Y), to = Math.Min(e.End.Y, view.Bottom);
                e = new Rect2(e.Position.X, from, e.Size.X, Math.Max(0, to - from));
            }
            cap = ink.Cap(t.Size);
            if (t.Text.Contains("$s_") || t.Text.Contains("</") || t.Text.Contains("{0}")) Fault(a, NameOf(p), $"\"{t.Text}\" is a key or markup, not a text");
            if (t.Size < m.Least) Fault(a, NameOf(p), $"text of {t.Size} is too small to read");
            var seen = Drawn(e.Position.X, e.Position.Y, e.End.X, e.End.Y, Between(s, room, e.Position.X, e.Position.Y, e.End.X, e.End.Y), t.Color);
            bool Beside((double X, double Y, double Right, double Bottom) d) => Math.Abs(d.X - e.Position.X) > Thin || Math.Abs(d.Right - e.End.X) > Thin
                || Math.Abs(d.Y - e.Position.Y) > Thin || Math.Abs(d.Bottom - e.End.Y) > Thin + 0.25;      // the tail of a small letter fades out
            if (seen is not { } d) Fault(a, NameOf(p), $"\"{t.Text}\" is not drawn");
            else
            {
                if (Beside(d) && !(Drawn(e.Position.X, e.Position.Y, e.End.X, e.End.Y, Between(s, room, e.Position.X, e.Position.Y, e.End.X, e.End.Y), t.Color, faint: true) is { } f && !Beside(f)))
                    Fault(a, NameOf(p), $"\"{t.Text}\" is drawn at {d}, not at ({e.Position.X:0.0}, {e.Position.Y:0.0}, {e.End.X:0.0}, {e.End.Y:0.0})");
                Hold(e.Position.X, middle - cap / 2, e.End.X, middle + cap / 2, d.X, d.Right);
            }
            if (!button && a.Box is { Empty: false } ab && (e.Position.X < ab.X + 2 * m.Gap - Off || e.End.X > ab.Right - 2 * m.Gap + Off))
                Fault(a, NameOf(p), $"\"{t.Text}\" is {Math.Min(e.Position.X - ab.X, ab.Right - e.End.X):0.0} from its area's edge, not {2 * m.Gap}");
        }
        if (!button || left > right) return;
        if (p.Lined) lined.Add((s, left - box.X, box.Right - right));
        else if (Math.Abs(left - box.X - (box.Right - right)) > 2 * Off) Fault(a, NameOf(p), $"not in the middle across: {left - box.X:0.0} left, {box.Right - right:0.0} right");
        else if (Math.Abs(drawnLeft - box.X - (box.Right - drawnRight)) > 2 * Off + 2) Fault(a, NameOf(p), $"not drawn in the middle across: {drawnLeft - box.X:0.0} left, {box.Right - drawnRight:0.0} right");
        bool column = p.Icons.Count > 0 && p.Texts.Count > 0 && p.Icons[0].Box.Bottom <= p.Texts[0].Y - cap / 2 + 1;
        if (p.Icons.Count > 0 && p.Texts.Count > 0 && !column)
        {
            var i = p.Icons[0].Box.Moved(s.Dx, s.Dy);
            Middle(s, "its picture", i.Y, i.Bottom);
            if (p.Texts.Count == 1) Middle(s, "its text", ink.Where(p.Texts[0] with { Y = p.Texts[0].Y + s.Dy }).Middle);
        }
        else Middle(s, "its content", top, bottom);
        if (column)
            foreach (var i in p.Icons)
                if (Math.Abs(i.Box.X + i.Box.Right + 2 * s.Dx - box.X - box.Right) > 2 * Off) Fault(a, NameOf(p), "its picture is not in the middle across");
        if (left - box.X < m.S(16) || box.Right - right < m.S(16)) Fault(a, NameOf(p), $"its content is {Math.Min(left - box.X, box.Right - right):0.0} from its side");
        if (top - box.Y < m.S(12) || box.Bottom - bottom < m.S(12)) Fault(a, NameOf(p), $"its content is {Math.Min(top - box.Y, box.Bottom - bottom):0.0} from its top or bottom");
    }

    /// <summary>The buttons of the area whose contents begin at the same place, with the room at both sides.</summary>
    readonly List<(Seen Part, double Left, double Right)> lined = new();

    void Lines()
    {
        if (lined.Count == 0) return;
        var wide = lined.MinBy(l => l.Right);
        if (Math.Abs(wide.Left - wide.Right) > 2 * Off) Fault(wide.Part.Area, NameOf(wide.Part.Part), $"not in the middle across: {wide.Left:0.0} left, {wide.Right:0.0} right");
        foreach (var l in lined)
            if (Math.Abs(l.Left - wide.Left) > Off) Fault(l.Part.Area, NameOf(l.Part.Part), $"begins {l.Left - wide.Left:+0.0;-0.0} from the others of its column");
    }

    /// <summary>How thick an area's line can be.</summary>
    int Line => Math.Max(3, m.S(4));

    static PhoneRect Common(PhoneRect a, PhoneRect b)
    {
        int x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        return new PhoneRect(x, y, Math.Min(a.Right, b.Right) - x, Math.Min(a.Bottom, b.Bottom) - y);
    }

    /// <summary>A picture that is cut to <paramref name="box"/> ends inside it: at its sides there is only the ground
    /// that lies beside <paramref name="free"/>.</summary>
    public void Whole(PhoneArea a, string name, PhoneRect box, PhoneRect free)
    {
        void Side(string side, int inside, int beside)
        {
            int cut = 0;
            for (int y = box.Y; y < box.Bottom; y++) if (Differ(At(inside, y), At(beside, y)) > Far) cut++;
            if (cut > 1) Fault(a, name, $"cut off at the {side} in {cut} rows");
        }
        Side("left", box.X + 1, free.X - 2);
        Side("right", box.Right - 2, free.Right + 1);
    }

    void Middle(in Seen s, string what, double top, double bottom) => Middle(s, what, (top + bottom) / 2);

    void Middle(in Seen s, string what, double middle)
    {
        double at = s.Box.Y + s.Box.H / 2.0;
        if (Math.Abs(middle - at) > Off) Fault(s.Area, NameOf(s.Part), $"{what} is {middle - at:+0.0;-0.0} from the middle down");
    }

    /// <summary>The body of a button reaches all four edges of its box.</summary>
    void Body(in Seen s)
    {
        var b = s.Box;
        int x = b.X + b.W / 2, y = b.Y + b.H / 2;
        const int Out = 2;
        int reach = Math.Max(4, m.S(8));
        bool Edge(int dx, int dy)
        {
            int ex = dx < 0 ? b.X : dx > 0 ? b.Right - 1 : b.X + m.S(30), ey = dy < 0 ? b.Y : dy > 0 ? b.Bottom - 1 : b.Y + m.S(30);
            var before = At(ex + dx * Out, ey + dy * Out);
            for (int i = 0; i <= reach; i++) if (Differ(At(ex - dx * i, ey - dy * i), before) > 8) return true;
            return false;
        }
        if (!Edge(-1, 0)) Fault(s.Area, NameOf(s.Part), "its body does not reach the left of its box");
        if (!Edge(1, 0)) Fault(s.Area, NameOf(s.Part), "its body does not reach the right of its box");
        if (!Edge(0, -1)) Fault(s.Area, NameOf(s.Part), "its body does not reach the top of its box");
        if (!Edge(0, 1)) Fault(s.Area, NameOf(s.Part), "its body does not reach the bottom of its box");
    }

    /// <summary>The lines of the panels stand where the layout says, and the buttons under and beside them have at most two heights,
    /// besides those that stand in a row of slots and have the slots' height.</summary>
    void Frames()
    {
        foreach (var p in window.Frame.Parts.Where(p => p.Look == PhoneLook.Panel)) Body(new Seen(window.Frame, p, p.Box, 0, 0));
        var heights = window.Areas.Where(a => !a.Hidden && !a.Popup).SelectMany(a => a.Parts.Where(p => p.Kind == PhoneKind.Button && p.Look is not (PhoneLook.None or PhoneLook.Cell)
            && !a.Parts.Any(s => s.Kind == PhoneKind.Slot && s.Box.Y == p.Box.Y && s.Box.H == p.Box.H))).Select(p => p.Box.H).Distinct().ToList();
        if (heights.Count > 2) Faults.Add($"window: buttons of {heights.Count} heights: {string.Join(", ", heights)}");
    }

    /// <summary>A mark or a number in a slot keeps away from the slot's edge.</summary>
    void InSlot(in Seen s)
    {
        int room = m.S(8);
        foreach (var i in s.Part.Icons)
            if (PhoneArt.Owns(i.Name) && i.Box.W * 2 < s.Part.Box.W && (i.Box.X - s.Part.Box.X < room || i.Box.Y - s.Part.Box.Y < room || s.Part.Box.Right - i.Box.Right < room || s.Part.Box.Bottom - i.Box.Bottom < room))
                Fault(s.Area, NameOf(s.Part), $"its mark {i.Name} is nearer than {room} to its edge");
        foreach (var t in s.Part.Texts)
        {
            var (e, _) = ink.Where(t);
            var b = s.Part.Box;
            if (e.Position.X < b.X + room - Off || e.End.X > b.Right - room + Off || e.Position.Y < b.Y + room - Off || e.End.Y > b.Bottom - room + Off)
                Fault(s.Area, NameOf(s.Part), $"\"{t.Text}\" is nearer than {room} to its edge");
        }
    }

    /// <summary>The frame of what is chosen shows on all four sides.</summary>
    void Ring(in Seen s)
    {
        var b = s.Box;
        int reach = m.Rim;
        bool Side(int dx, int dy)
        {
            int x = dx < 0 ? b.X - 1 : dx > 0 ? b.Right : b.X + b.W / 2, y = dy < 0 ? b.Y - 1 : dy > 0 ? b.Bottom : b.Y + b.H / 2, seen = 0;
            for (int i = 0; i < reach; i++) { var p = At(x + dx * i, y + dy * i); if (p.R - p.B > 100) seen++; }
            return seen >= reach / 2;
        }
        if (!Side(-1, 0)) Fault(s.Area, NameOf(s.Part), "its frame is cut at the left");
        if (!Side(1, 0)) Fault(s.Area, NameOf(s.Part), "its frame is cut at the right");
        if (!Side(0, -1)) Fault(s.Area, NameOf(s.Part), "its frame is cut at the top");
        if (!Side(0, 1)) Fault(s.Area, NameOf(s.Part), "its frame is cut at the bottom");
    }

    // ---- what stands together

    /// <summary>The lines of a row: itself, or each row and each column of a grid.</summary>
    static IEnumerable<(string Name, List<Seen> Line)> Lines(IGrouping<string, Seen> row)
    {
        var rows = row.GroupBy(s => s.Box.Y).ToList();
        var columns = row.GroupBy(s => s.Box.X).ToList();
        // a grid fills its rows from the left, so each has a part in the first column
        bool grid = rows.Count > 1 && columns.Count > 1 && columns.Any(c => c.Count() == rows.Count) && rows.Any(r => r.Count() == columns.Count);
        if (!grid) return new[] { (row.Key, row.ToList()) };
        return rows.Select((r, i) => ($"{row.Key} row {i}", r.ToList())).Concat(columns.Select((c, i) => ($"{row.Key} column {i}", c.ToList())));
    }

    void Row(PhoneArea a, List<Seen> parts)
    {
        foreach (var (name, line) in parts.Where(s => s.Part.Row != null).GroupBy(s => s.Part.Row).SelectMany(Lines))
        {
            var row = line;
            if (row.Count < 2) continue;
            Rows++;
            bool down = row[1].Box.Y >= row[0].Box.Bottom;
            row = (down ? row.OrderBy(s => s.Box.Y) : row.OrderBy(s => s.Box.X)).ToList();
            var first = row[0].Box;
            int least = int.MaxValue, most = int.MinValue;
            for (int i = 1; i < row.Count; i++)
            {
                var (b, before) = (row[i].Box, row[i - 1].Box);
                if (down ? b.X != first.X || b.W != first.W : b.Y != first.Y || b.H != first.H) Fault(a, NameOf(row[i].Part), $"not in line with {NameOf(row[0].Part)} ({b} and {first})");
                int gap = down ? b.Y - before.Bottom : b.X - before.Right;
                least = Math.Min(least, gap); most = Math.Max(most, gap);
            }
            if (a != window?.Bar && most - least > 1) Fault(a, name, $"gaps from {least} to {most}");
            // the main button's text is larger than its neighbours', also while it is greyed, and so is a number between its steps
            var sizes = row.Where(s => s.Part.Texts.Count > 0 && s.Part.Look != PhoneLook.Yellow && !(s.Part.Look == PhoneLook.Off && row.All(o => o.Part == s.Part || o.Box.W < s.Box.W)) && s.Part.Kind != PhoneKind.Field).Select(s => s.Part.Texts[0].Size).Distinct().ToList();
            if (a != window?.Bar && sizes.Count > 1) Fault(a, name, $"texts of {string.Join(" and ", sizes)} pixels in one row");
        }
    }

    void Overlaps(PhoneArea a, List<Seen> parts)
    {
        var solid = parts.Where(s => s.Part.Kind is PhoneKind.Button or PhoneKind.Tab or PhoneKind.Slot || s.Part.Kind == PhoneKind.Field && s.Part.Look != PhoneLook.None).ToList();
        for (int i = 0; i < solid.Count; i++)
            for (int k = i + 1; k < solid.Count; k++)
                if (solid[i].Box.Meets(solid[k].Box) && !(solid[i].Part.Kind == PhoneKind.Field && solid[i].Box.Has(solid[k].Box)))
                    Fault(a, NameOf(solid[i].Part), $"lies over {NameOf(solid[k].Part)}");
        var free = parts.Where(s => s.Part.Kind == PhoneKind.Text && s.Part.Texts.Count > 0).Select(s => (s.Part, Box: ink.Where(s.Part.Texts[0] with { X = s.Part.Texts[0].X + s.Dx, Y = s.Part.Texts[0].Y + s.Dy }).Box)).ToList();
        for (int i = 0; i < free.Count; i++)
        {
            foreach (var s in solid)
            {
                var (box, solidBox) = (free[i].Box, new Rect2(s.Box.X, s.Box.Y, s.Box.W, s.Box.H));
                if (s.Part.Kind == PhoneKind.Field && solidBox.Encloses(box)) continue;     // the lines typed into a field of several lines
                if (box.Intersects(solidBox)) Fault(a, NameOf(free[i].Part), $"runs over {NameOf(s.Part)}");
            }
            for (int k = i + 1; k < free.Count; k++)
                if (free[i].Box.Intersects(free[k].Box)) Fault(a, NameOf(free[i].Part), $"runs over {NameOf(free[k].Part)}");
        }
    }

    /// <summary>A list that rests cuts none of its buttons and slots, and shows nothing outside its view but the frames of those in it.</summary>
    void AtRest(PhoneArea a, List<Seen> shown)
    {
        if (a.List is not { } list || list.View.Empty || list.Row <= 0 || list.Scroll.Running || list.Scroll.Held) return;
        var view = list.View;
        foreach (var p in list.Parts)
        {
            if (p.Kind == PhoneKind.Text || p.Look == PhoneLook.None) continue;
            var box = p.Box.Moved(view.X, view.Y - list.Scroll.Offset);
            if (box.Meets(view) && !view.Has(box)) Fault(a, NameOf(p), $"cut by its list: {box} in {view}");
        }
        if (list.Rim == 0) return;
        var framed = list.Parts.Where(p => p.Chosen || p.Lit || p.Marked).Select(p => p.Box.Moved(view.X, view.Y - list.Scroll.Offset)).Where(b => b.Meets(view)).Select(b => b.Less(-m.Gap)).ToList();      // also one under the note, but none that lies outside the view
        int air = m.Gap > 8 ? 2 : 1;      // a small screen's gap has only a few rows
        foreach (var (from, to) in new[] { (view.Y - m.Gap + air, view.Y - 1), (view.Bottom + 1, view.Bottom + m.Gap - air) })
            for (int y = from; y < to; y += air)
            {
                // the ground beside the list: near it, the frame of a wide area is wider; further out where a slot's own frame is there
                var ground = At(view.X - (framed.Any(b => b.Has(view.X - m.Rim / 2, y)) ? m.Rim : m.Rim / 2), y);
                for (int x = view.X; x < view.Right; x += 2)
                {
                    if (Differ(At(x, y), ground) <= Far || framed.Any(b => b.Has(x, y)) || a.Parts.Any(p => p.Box.Has(x, y))) continue;
                    Fault(a, "list", $"something of it shows at ({x}, {y}), outside {view}");
                    return;
                }
            }
    }

    /// <summary>The buttons and slots of an area keep the same margin to its left and right.</summary>
    void Margins(PhoneArea a, List<Seen> parts)
    {
        var solid = parts.Where(s => s.Part.Kind is PhoneKind.Button or PhoneKind.Tab or PhoneKind.Slot).ToList();
        if (solid.Count == 0 || a.Box.Empty) return;
        int left = solid.Min(s => s.Box.X) - a.Box.X, right = a.Box.Right - solid.Max(s => s.Box.Right);
        var first = solid.MinBy(s => s.Box.X).Part;
        // a row of slots that is not full ends where its last slot does
        bool open = solid.All(s => s.Part.Kind == PhoneKind.Slot) && left <= m.Gap + 1;
        bool middle = Math.Abs(left - (a.Box.Right - first.Box.Right)) <= 1;     // one button in the middle of the window
        // the buttons at the end of a heading
        if (right == m.Gap && solid.All(s => s.Box.Y == solid[0].Box.Y) && parts.Any(s => s.Part.Kind == PhoneKind.Text && s.Box.X < solid.Min(b => b.Box.X)
            && s.Box.Y < solid[0].Box.Bottom && s.Box.Bottom > solid[0].Box.Y)) return;
        if (right == m.Gap && solid.All(s => s.Box.Right == a.Box.Right - m.Gap)) return;       // the button at the end of a heading, and those at the ends of the lines
        // words left of the buttons at the foot: they end the line there
        if (right == m.Gap && left > right && parts.Any(s => s.Part.Kind == PhoneKind.Text && s.Box.Right <= a.Box.X + left && s.Box.Y < solid[0].Box.Bottom && s.Box.Bottom > solid[0].Box.Y)) return;
        if (open ? right < left - 1 : Math.Abs(left - right) > 1 && !middle) Fault(a, NameOf(first), $"margins of {left} left and {right} right");
        int top = solid.Min(s => s.Box.Y) - a.Box.Y, bottom = a.Box.Bottom - solid.Max(s => s.Box.Bottom);
        if (left < 0 || top < 0 || bottom < 0) Fault(a, NameOf(first), "leaves its area");
    }

    /// <summary>The areas that lie on no other one fill the window's width, one under the other.</summary>
    bool Stacked(IEnumerable<PhoneArea> areas) =>
        areas.Where(a => a.Box.X == window.Inside.X && a.Box.Right == window.Inside.Right && !a.Box.Empty).Skip(1).Any();

    void Under(List<PhoneArea> areas)
    {
        var all = window.Inside;
        var rows = areas.Where(a => a.Box.X == all.X && a.Box.Right == all.Right).OrderBy(a => a.Box.Y).ToList();
        for (int i = 1; i < rows.Count; i++)
            if (rows[i].Box.Y - rows[i - 1].Box.Bottom != m.Gap) Fault(rows[i], "area", $"{rows[i].Box.Y - rows[i - 1].Box.Bottom} below {rows[i - 1].Name}, not {m.Gap}");
        if (rows[0].Box.Y != all.Y) Fault(rows[0], "area", $"begins at {rows[0].Box.Y}, the window at {all.Y}");
        if (rows[^1].Box.Bottom != all.Bottom) Fault(rows[^1], "area", $"ends at {rows[^1].Box.Bottom}, the window at {all.Bottom}");
        // a panel over one of them lies at its right end and is as high
        foreach (var a in areas.Except(rows))
            if (!rows.Any(r => a.Box.Right == r.Box.Right && a.Box.Y == r.Box.Y && a.Box.Bottom == r.Box.Bottom && a.Box.X > r.Box.X)) Fault(a, "area", $"{a.Box} is not the right end of another one");
    }

    /// <summary>Over one wide area the title bar's fields and buttons follow each other, tabs edge to edge and all else a gap apart, to its end.</summary>
    void BarRow()
    {
        var parts = window.Bar.Parts.Where(p => p.Look != PhoneLook.None && p.Kind is PhoneKind.Field or PhoneKind.Button or PhoneKind.Tab).OrderBy(p => p.Box.X).ToList();
        for (int i = 1; i < parts.Count; i++)
        {
            int apart = parts[i].Box.X - parts[i - 1].Box.Right;
            bool tabs = parts[i].Kind == PhoneKind.Tab && parts[i - 1].Kind == PhoneKind.Tab;
            if (apart != m.Gap && !(tabs && apart >= 0 && apart < m.Gap)) Fault(window.Bar, NameOf(parts[i]), $"{apart} from {NameOf(parts[i - 1])}, not {m.Gap}");
        }
        if (parts.Count > 0 && parts[^1].Box.Right != window.Inside.Right) Fault(window.Bar, NameOf(parts[^1]), $"ends at {parts[^1].Box.Right}, the window at {window.Inside.Right}");
    }

    /// <summary>Areas of the same width, one under the other a gap apart, count as the one that they fill.</summary>
    List<PhoneArea> Columns(List<PhoneArea> areas)
    {
        var columns = new List<PhoneArea>();
        foreach (var column in areas.GroupBy(a => (a.Box.X, a.Box.W)).OrderBy(c => c.Key.X))
        {
            var parts = column.OrderBy(a => a.Box.Y).ToList();
            for (int i = 1; i < parts.Count; i++)
                if (parts[i].Box.Y - parts[i - 1].Box.Bottom != m.Gap) Fault(parts[i], "area", $"{parts[i].Box.Y - parts[i - 1].Box.Bottom} below {parts[i - 1].Name}, not {m.Gap}");
            columns.Add(parts.Count == 1 ? parts[0] : new PhoneArea(string.Join(" and ", parts.Select(a => a.Name))) { Box = parts[0].Box with { H = parts[^1].Box.Bottom - parts[0].Box.Y } });
        }
        return columns;
    }

    void Areas(List<PhoneArea> areas)
    {
        if (Stacked(areas)) { Under(areas); return; }
        areas = Columns(areas);
        for (int i = 1; i < areas.Count; i++)
        {
            var (a, b) = (areas[i - 1], areas[i]);
            if (a.Box.Y != b.Box.Y || a.Box.H != b.Box.H) Fault(b, "area", $"not in line with {a.Name} ({b.Box} and {a.Box})");
            if (b.Box.X - a.Box.Right != m.Gap) Fault(b, "area", $"{b.Box.X - a.Box.Right} from {a.Name}, not {m.Gap}");
        }
        if (areas.Count == 0) return;
        var all = window.Inside;
        if (areas[0].Box.X != all.X) Fault(areas[0], "area", $"begins at {areas[0].Box.X}, the window at {all.X}");
        if (areas[^1].Box.Right != all.Right) Fault(areas[^1], "area", $"ends at {areas[^1].Box.Right}, the window at {all.Right}");
    }

    /// <summary>Whether the part is one of several that fill the width over an area, or from one of its tabs or fields on, a gap between each two;
    /// or of several as wide as each other that end where an area does, between the title and the close button.</summary>
    bool Shares(PhoneArea below, PhoneRect part) => Row(below.Box.Right, part) ||
        Shares(below.Box, below.Box.X, part) || below.Parts.Any(p => p.Kind is PhoneKind.Tab or PhoneKind.Field && Shares(below.Box, p.Box.X, part));

    bool Row(int right, PhoneRect part)
    {
        var row = window.Bar.Parts.Where(p => p.Kind == PhoneKind.Button && p.Name != "close" && p.Look != PhoneLook.None && p.Box.Right <= right).Select(p => p.Box).OrderBy(b => b.X).ToArray();
        if (row.Length < 3 || row[^1].Right != right || !row.Contains(part)) return false;
        for (int i = 1; i < row.Length; i++) if (row[i].X - row[i - 1].Right != m.Gap || Math.Abs(row[i].W - row[0].W) > 1) return false;
        return true;
    }

    bool Shares(PhoneRect area, int x, PhoneRect part)
    {
        bool found = false;
        foreach (var b in window.Bar.Parts.Where(p => p.Kind is PhoneKind.Field or PhoneKind.Button && p.Look != PhoneLook.None && p.Box.X >= x && p.Box.Right <= area.Right
            && !window.Bar.Parts.Any(o => o.Kind == PhoneKind.Field && o != p && o.Box.X <= p.Box.X && o.Box.Right >= p.Box.Right)).Select(p => p.Box).OrderBy(b => b.X))
        {
            if (b.X != x) return false;
            found |= b == part;
            x = b.Right + m.Gap;
        }
        return found && x == area.Right + m.Gap;
    }

    /// <summary>What stands in the title bar has the edges of the areas below it, and as much bar above it as below.</summary>
    void TitleBar(List<PhoneArea> areas)
    {
        var bar = window.TitleBar;
        var below = areas.Where(a => a != window.Bar && !a.Popup && a != window.Note).ToList();
        bool stacked = Stacked(below);
        if (stacked) BarRow();
        foreach (var p in window.Bar.Parts)
        {
            if (p.Look == PhoneLook.None && p.Kind != PhoneKind.Picture) continue;
            var b = p.Box;
            if (p.Kind is PhoneKind.Field or PhoneKind.Button)
            {
                // the close button may have its own width where the last area is wider than a button should be
                if (!stacked)
                {
                bool begins = below.Any(a => a.Box.X == b.X) || p.Name == "close" && b.W == m.S(248);
                if ((!begins || !below.Any(a => a.Box.Right == b.Right)) && !below.Any(a => Shares(a, b))) Fault(window.Bar, NameOf(p), $"{b.X} to {b.Right} are not the edges of an area");
                }
                if (b.Y - bar.Y != bar.Bottom - b.Bottom) Fault(window.Bar, NameOf(p), $"{b.Y - bar.Y} above and {bar.Bottom - b.Bottom} below");
            }
            if (p.Kind != PhoneKind.Field) continue;
            var ends = p.Icons.Select(i => (Left: (double)i.Box.X, Right: (double)i.Box.Right, Middle: i.Box.Y + i.Box.H / 2.0))
                .Concat(p.Texts.Select(t => { var (e, middle) = ink.Where(t); return (Left: (double)e.Position.X, Right: (double)e.End.X, Middle: middle); })).OrderBy(e => e.Left).ToList();
            for (int i = 0; i < ends.Count; i++)
            {
                if (Math.Abs(ends[i].Middle - b.Y - b.H / 2.0) > Off) Fault(window.Bar, NameOf(p), $"its content {i + 1} is {ends[i].Middle - b.Y - b.H / 2.0:+0.0;-0.0} from the middle down");
                if (i > 0 && ends[i].Left - ends[i - 1].Right < m.S(14)) Fault(window.Bar, NameOf(p), $"its contents {i} and {i + 1} are {ends[i].Left - ends[i - 1].Right:0.0} apart");
            }
            if (ends.Count == 0) continue;
            double left = ends[0].Left - b.X, right = b.Right - ends[^1].Right;
            if (left < m.S(20) || right < m.S(20)) Fault(window.Bar, NameOf(p), $"its content is {Math.Min(left, right):0.0} from its end");
            // amounts stand in the middle; a search text begins at the left
            if (p.Tap == null && Math.Abs(left - right) > 2 * Off + 1) Fault(window.Bar, NameOf(p), $"not in the middle across: {left:0.0} left, {right:0.0} right");
        }
    }
}
