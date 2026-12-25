using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>A part to measure: its box in the window, what of its ink counts, and where that has to be (null: not looked at).
/// The heights of a text are those of its first letter, a capital: what hangs under the line depends on the words.</summary>
public sealed record DrawnMark(string Name, Rect2 Part, double? Middle = null, double? Left = null, double? Right = null, double? Top = null, double? MiddleY = null,
    double? Line = null, bool Text = true, int Step = 60);

/// <summary>Whether the parts of a window are drawn at their places. Each is measured in the picture of the screen: labels in the middle of
/// their tabs and buttons, rows at one height, columns with one edge. The same measure over a picture with one part moved by
/// <see cref="Fault"/> pixels has to find it.</summary>
/// <param name="window">Its name in the log.</param>
/// <param name="at">Where a place of the window is on the screen.</param>
/// <param name="check">Takes what has to hold.</param>
public sealed class DrawnMarks(string window, Func<double, double, Vector2> at, Action<bool, string> check)
{
    const int Fault = 3;
    /// <summary>How far a part may stand from its place, in pixels: letters are not as wide or high as their boxes by a part of one.</summary>
    const double Loose = 1.25;
    /// <summary>The width of a capital's stem side, in units: enough to reach the line, not yet the next letter.</summary>
    const double Letter = 8;

    /// <summary>What of a name counts as one column: the word before its number.</summary>
    static string Column(string name) => name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ');

    /// <summary>Measures the parts in a picture of the screen; with <paramref name="plant"/> also in pictures with a fault.</summary>
    public void Measure(Image all, string name, List<DrawnMark> marks, bool plant)
    {
        var off = Misplaced(all, marks, name);
        foreach (string s in off) check(false, $"align {name}: {s}");
        if (!plant || off.Count > 0) return;
        int found = 0, planted = 0;
        foreach (var m in marks)
            foreach (var by in new[] { new Vector2I(Fault, 0), new Vector2I(-Fault, 0), new Vector2I(0, Fault), new Vector2I(0, -Fault) })
            {
                bool across = by.X != 0;
                if (across ? m.Middle == null && m.Left == null && m.Right == null : m.MiddleY == null && m.Top == null && m.Line == null) continue;
                using var wrong = Moved(all, m, by);
                planted++;
                if (Misplaced(wrong, marks, null).Any(s => s.StartsWith(m.Name + ":", StringComparison.Ordinal))) found++;
                else check(false, $"align {name}: {m.Name} moved by {by} is not found");
            }
        GD.Print($"{window} align {name}: {marks.Count} parts in place, {found} of {planted} faults of {Fault} pixels found");
        check(planted > 0, $"align {name}: faults were tried");
    }

    /// <summary>The picture with what is drawn in one part moved: its old place gets the ground beside it, row by row.</summary>
    Image Moved(Image all, DrawnMark m, Vector2I by)
    {
        var part = Screen(m.Part);
        var ink = (Rect2I)new DrawnInk(all).Box(part, m.Step)!.Value;
        ink = ink.Grow(1).Intersection(part);   // with the soft edge of the letters
        using var piece = all.GetRegion(ink);
        var wrong = (Image)all.Duplicate();
        int left = ink.Position.X - part.Position.X, right = part.End.X - ink.End.X;
        int beside = left >= right ? ink.Position.X - 1 : ink.End.X;
        for (int y = ink.Position.Y; y < ink.End.Y; y++) wrong.FillRect(new Rect2I(ink.Position.X, y, ink.Size.X, 1), all.GetPixel(beside, y));
        wrong.BlitRect(piece, new Rect2I(Vector2I.Zero, piece.GetSize()), ink.Position + by);
        return wrong;
    }

    /// <summary>A part of the window in the picture's own points.</summary>
    public Rect2I Screen(Rect2 part)
    {
        Vector2 a = at(part.Position.X, part.Position.Y).Round(), b = at(part.End.X, part.End.Y).Round();
        return new Rect2I((Vector2I)a, (Vector2I)(b - a));
    }

    /// <summary>The parts that are not at their place. A side given as NaN is that of the part's column: the middle one of all with
    /// the same name is right.</summary>
    List<string> Misplaced(Image picture, List<DrawnMark> marks, string print)
    {
        var ink = new DrawnInk(picture);
        var wrong = new List<string>();
        var boxes = marks.Select(m => ink.Box(Screen(m.Part), m.Step)).ToList();
        var letters = marks.Select((m, i) => !m.Text ? boxes[i] : boxes[i] is not { } b ? null :
            ink.Box(new Rect2(b.Position.X, Screen(m.Part).Position.Y, (float)Letter * Screen(m.Part).Size.X / m.Part.Size.X, Screen(m.Part).Size.Y), m.Step)).ToList();
        double Pixel(double x, double y, bool across) => across ? at(x, y).X : at(x, y).Y;
        for (int i = 0; i < marks.Count; i++)
        {
            var m = marks[i];
            if (boxes[i] is not { } b || letters[i] is not { } c) { wrong.Add(m.Name + ": nothing is drawn"); continue; }
            var peers = Enumerable.Range(0, marks.Count).Where(k => boxes[k] != null && letters[k] != null && Column(marks[k].Name) == Column(m.Name)).ToList();
            double Common(Func<int, double> of) { var v = peers.Select(of).Order().ToList(); return v[v.Count / 2]; }
            void Side(string side, double? want, double got, Func<double> column, bool across)
            {
                if (want == null) return;
                double place = double.IsNaN(want.Value) ? column() : across ? Pixel(want.Value, 0, true) : Pixel(0, want.Value, false);
                if (print != null) GD.Print($"{window} align {print}: {m.Name} {side} {got - place:+0.0;-0.0;0.0}");
                if (Math.Abs(got - place) > Loose) wrong.Add($"{m.Name}: {side} is {got - place:+0.0;-0.0} pixels off");
            }
            Side("middle", m.Middle, b.GetCenter().X, () => Common(k => boxes[k]!.Value.GetCenter().X), true);
            Side("left", m.Left, b.Position.X, () => Common(k => boxes[k]!.Value.Position.X), true);
            Side("right", m.Right, b.End.X, () => Common(k => boxes[k]!.Value.End.X), true);
            // the height of a row's text in its own row
            Side("top", m.Top, c.Position.Y - Screen(m.Part).Position.Y, () => Common(k => letters[k]!.Value.Position.Y - Screen(marks[k].Part).Position.Y), false);
            Side("line", m.Line, c.End.Y, () => Common(k => letters[k]!.Value.End.Y), false);
            // the middle of a capital over the line, without the accent the first letter may have; a text written smaller to have room stands on
            // the line of the others, not in the middle
            double cap = m.Text ? Common(k => letters[k]!.Value.Size.Y) : c.Size.Y;
            if (m.Line == null || c.Size.Y >= cap - 1) Side("height", m.MiddleY, c.End.Y - cap / 2, null, false);
        }
        return wrong;
    }
}
