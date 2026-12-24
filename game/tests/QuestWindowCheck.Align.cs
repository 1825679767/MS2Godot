using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>--part align: where the native journal's texts, boxes and bars are really drawn. Each is measured in the picture: labels in
/// the middle of their tabs and buttons, rows at one height, columns with one edge. The same measure over a picture with one part
/// moved by <see cref="Fault"/> pixels has to find it.</summary>
public partial class QuestWindowDriver
{
    const int Fault = 3;
    /// <summary>How far a part may stand from its place, in pixels: letters are not as wide or high as their boxes by a part of one.</summary>
    const double Loose = 1.25;

    /// <summary>A part to measure: its box in the window, what of its ink counts, and where that has to be (null: not looked at).
    /// The heights of a text are those of its first letter, a capital: what hangs under the line depends on the words.</summary>
    sealed record Mark(string Name, Rect2 Part, double? Middle = null, double? Left = null, double? Right = null, double? Top = null, double? MiddleY = null,
        double? Line = null, bool Text = true, int Step = 60);
    /// <summary>The width of a capital's stem side, in units: enough to reach the line, not yet the next letter.</summary>
    const double Letter = 8;

    static Rect2 Unit(double x, double y, double w, double h) => new((float)x, (float)y, (float)w, (float)h);

    async Task CheckAlign()
    {
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            Vector2 middle = At(QuestWindow.Width / 2, 0), screen = GetViewport().GetVisibleRect().Size, corner = At(0, 0), end = At(QuestWindow.Width, QuestWindow.Height);
            var (cw, ch) = Win.CentredSize;
            Vector2 centre = At(cw / 2, ch / 2);
            GD.Print($"quest window align: {screen.X}x{screen.Y}, corner {corner}, end {end}, centre {centre}, a unit is {(end.X - corner.X) / QuestWindow.Width:F3} pixels");
            Check((centre - screen / 2).Abs() is { X: <= 1.5f, Y: <= 1.5f }, $"text {size}: the window opens in the middle of the screen, not at {centre}");
            Check(corner.X >= 0 && corner.Y >= 0 && end.X <= screen.X && end.Y <= screen.Y, $"text {size}: the whole window is on the screen");
            // a quest with three buttons and a name in this language
            int id = Enumerable.Range(0, Win.RowCount).Select(i => Win.Row(i)).Where(n => Quest(n) && !n.Label.TrimStart().StartsWith('(')).Select(n => (int)n.Id).First(q => q % 4 == 3 && q % 7 < 5);
            Log.SelectQuest(id); await Seconds(0.5); await Away(); await Seconds(0.5);
            await Measure($"window-{size}", Marks().ToList(), size == 100);
            await Click(At(1018, 74)); await Away(); await Seconds(0.6);
            await Measure($"options-{size}", PanelMarks().ToList(), size == 100);
            await CloseWindow();
        }
        Settings.TextSize = 100;
    }

    IEnumerable<Mark> Marks()
    {
        for (int i = 0; i < Win.Tabs; i++)
            yield return new("tab " + i, Unit(QuestWindow.TabX + i * QuestWindow.TabStep + 5, QuestWindow.TabY + 5, QuestWindow.TabWidth - 10, 22),
                Middle: QuestWindow.TabX + i * QuestWindow.TabStep + QuestWindow.TabWidth / 2, MiddleY: QuestWindow.TabY + 16.5, Line: double.NaN);
        for (int i = 0; i < Win.SubTabs; i++)
            yield return new("sub tab " + i, Unit(QuestWindow.SubX, QuestWindow.SubY + i * QuestWindow.SubStep + 5, QuestWindow.SubWidth - 5, 23), Left: double.NaN, Top: double.NaN);
        for (int i = 0; i < Math.Min(QuestWindow.ShownRows, Win.RowCount - Win.List.First); i++)
        {
            var n = Win.Row(Win.List.First + i);
            double y = QuestWindow.ListY + i * QuestWindow.RowHeight;
            if (Quest(n))
            {
                if (QuestWindowState.HasCheck(n)) yield return new("box " + i, Unit(QuestWindow.ListX + 2, y + 2, 39, 28), Middle: QuestWindow.ListX + QuestWindow.CheckX + QuestWindow.CheckSize / 2, MiddleY: y + 16, Text: false);
                // a quest without a text in this language has only its level
                if (!n.Label.TrimStart().StartsWith('(')) yield return new("name " + i, Unit(QuestWindow.ListX + 39, y + 4, 153, 24), Left: double.NaN, Top: double.NaN);
            }
            else
            {
                yield return new("chapter " + i, Unit(QuestWindow.ListX + 39, y + 4, 153, 24), Left: double.NaN, Top: double.NaN);
                if (n.Level.Length > 0) yield return new("level " + i, Unit(QuestWindow.ListX + 270, y + 4, QuestWindow.RowWidth - 272, 24), Right: double.NaN, Top: double.NaN);
            }
        }
        // more ground than box, and not as far as the paper's edge on the right or the scroll bar under it
        yield return new("filter box", Unit(QuestWindow.FilterX - 4, QuestWindow.FilterY - 5, QuestWindow.FilterSize + 9, QuestWindow.FilterSize + 11), Middle: QuestWindow.ListBarX + QuestWindow.ListBarWidth / 2, MiddleY: QuestWindow.FilterY + QuestWindow.FilterSize / 2, Step: 90, Text: false);
        yield return new("filter text", Unit(QuestWindow.FilterTextX, QuestWindow.FilterY + 1, QuestWindow.FilterTextEnd - QuestWindow.FilterTextX, 20), MiddleY: QuestWindow.FilterY + QuestWindow.FilterSize / 2);
        yield return new("title", Unit(650, 112, 294, 36), Middle: QuestWindow.ActionMiddle, Step: 80);
        yield return new("proper level", Unit(770, 151, 56, 18), Middle: QuestWindow.ActionMiddle, Step: 80);
        for (int i = 0; i < Win.Actions.Count; i++)
            yield return new("button " + i, Unit(Win.ActionX(i) + 4, QuestWindow.ActionY + 7, QuestWindow.ActionWidth - 8, 26), Middle: Win.ActionX(i) + QuestWindow.ActionWidth / 2, MiddleY: QuestWindow.ActionY + 20, Line: double.NaN, Step: 80);
    }

    IEnumerable<Mark> PanelMarks()
    {
        for (int i = 0; i < QuestWindowState.Settings; i++)
        {
            double y = QuestWindow.BoxY + QuestWindow.BoxInset + i * QuestWindow.BoxStep;
            yield return new("option box " + i, Unit(QuestWindow.BoxX - 6, y - 3, 32, 28), Left: double.NaN, Text: false);
            yield return new("option " + i, Unit(QuestWindow.BoxX + 23, y, 200, 24), Left: double.NaN, MiddleY: y + 11);
        }
        var (x, oy, w, h) = QuestWindow.Box(QuestSpot.SettingOk);
        yield return new("ok", Unit(x + 6, oy + 5, w - 12, h - 10), Middle: x + w / 2, MiddleY: oy + h / 2 - 1);   // the picture has its shadow under the button
    }

    /// <summary>What of a name counts as one column: the word before its number.</summary>
    static string Column(string name) => name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ');

    async Task Measure(string name, List<Mark> marks, bool plant)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        all.Convert(Image.Format.Rgb8);
        if (shotDir != null) all.SavePng(Path.Combine(shotDir, $"align-{name}.png"));
        var off = Misplaced(all, marks, name);
        foreach (string s in off) Check(false, $"align {name}: {s}");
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
                else Check(false, $"align {name}: {m.Name} moved by {by} is not found");
            }
        GD.Print($"quest window align {name}: {marks.Count} parts in place, {found} of {planted} faults of {Fault} pixels found");
        Check(planted > 0, $"align {name}: faults were tried");
    }

    /// <summary>The picture with what is drawn in one part moved: its old place gets the ground beside it, row by row.</summary>
    Image Moved(Image all, Mark m, Vector2I by)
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

    Rect2I Screen(Rect2 part)
    {
        Vector2 a = At(part.Position.X, part.Position.Y).Round(), b = At(part.End.X, part.End.Y).Round();
        return new Rect2I((Vector2I)a, (Vector2I)(b - a));
    }

    /// <summary>The parts that are not at their place. A side given as NaN is that of the part's column: the middle one of all with
    /// the same name is right.</summary>
    List<string> Misplaced(Image picture, List<Mark> marks, string print)
    {
        var ink = new DrawnInk(picture);
        var wrong = new List<string>();
        var boxes = marks.Select(m => ink.Box(Screen(m.Part), m.Step)).ToList();
        var letters = marks.Select((m, i) => !m.Text ? boxes[i] : boxes[i] is not { } b ? null :
            ink.Box(new Rect2(b.Position.X, Screen(m.Part).Position.Y, (float)Letter * Screen(m.Part).Size.X / m.Part.Size.X, Screen(m.Part).Size.Y), m.Step)).ToList();
        double Pixel(double x, double y, bool across) => across ? At(x, y).X : At(x, y).Y;
        for (int i = 0; i < marks.Count; i++)
        {
            var m = marks[i];
            if (boxes[i] is not { } b || letters[i] is not { } c) { wrong.Add(m.Name + ": nothing is drawn"); continue; }
            var peers = Enumerable.Range(0, marks.Count).Where(k => boxes[k] != null && letters[k] != null && Column(marks[k].Name) == Column(m.Name)).ToList();
            double Common(Func<int, double> of) { var v = peers.Select(of).Order().ToList(); return v[v.Count / 2]; }
            void Side(string side, double? want, double got, Func<double> column, bool across)
            {
                if (want == null) return;
                double at = double.IsNaN(want.Value) ? column() : across ? Pixel(want.Value, 0, true) : Pixel(0, want.Value, false);
                if (print != null) GD.Print($"quest window align {print}: {m.Name} {side} {got - at:+0.0;-0.0;0.0}");
                if (Math.Abs(got - at) > Loose) wrong.Add($"{m.Name}: {side} is {got - at:+0.0;-0.0} pixels off");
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
