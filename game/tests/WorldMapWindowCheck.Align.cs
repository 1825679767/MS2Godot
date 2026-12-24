using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Accessibility;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part align: where the native map window's texts and boxes are really drawn. Each is measured in the picture: labels in
/// the middle of their tabs and buttons, rows at one height, columns with one edge. The same measure over a picture with one part
/// moved by <see cref="Fault"/> pixels has to find it.</summary>
public partial class WorldMapWindowDriver
{
    int Fault => (int)Math.Ceiling(3 * Math.Max(1, Unit));
    /// <summary>How far a part may stand from its place, in units, and pixels at a scale below 1: letters are not as wide or high as their boxes by a part of one.</summary>
    const double Loose = 1.45;   // two whole pixels from 1.38 pixels per unit on

    /// <summary>A part to measure: its box in the window, what of its ink counts, and where that has to be (null: not looked at, NaN: where
    /// its column is). The heights of a text are those of its first letter, a capital: what hangs under the line depends on the words.</summary>
    sealed record Spot(string Name, Rect2 Part, double? Middle = null, double? Left = null, double? Top = null, double? MiddleY = null, double? Line = null, bool Text = true, int Step = 60);
    /// <summary>The width of a capital's stem side, in units: enough to reach the line, not yet the next letter.</summary>
    const double Letter = 8;

    static Rect2 Units(double x, double y, double w, double h) => new((float)x, (float)y, (float)w, (float)h);

    async Task CheckAlign()
    {
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            Vector2 screen = GetViewport().GetVisibleRect().Size, corner = At(0, 0), end = At(WorldMapWindow.Width, WorldMapWindow.Height);
            GD.Print($"world map window align: {screen.X}x{screen.Y}, corner {corner}, end {end}, a unit is {Unit:F3} pixels");
            Check(((corner + end) / 2 - screen / 2).Abs().X <= 1.5f, $"text {size}: the window opens in the middle of the screen, not at {(corner + end) / 2}");
            Check(corner.X >= 0 && corner.Y >= 0 && end.X <= screen.X && end.Y <= screen.Y, $"text {size}: the whole window is on the screen");
            int letters = ((WorldMapCanvas)Movie.View.Native).TextPercent;
            Check(letters * Unit >= 100 * WorldMapCanvas.LeastLetters - 1e-3 || letters == TextSizePolicy.MaxPercent, $"text {size}: the letters stay readable, {letters} % at {Unit:F3} pixels a unit");
            await Away(); await Seconds(0.5);
            await Measure($"window-{size}", Spots().ToList(), size == 100);
            await Click(On(WorldMapSpot.Settings)); await Away(); await Seconds(0.6);
            await Measure($"options-{size}", PanelSpots().ToList(), size == 100);
            CheckFilterTexts(size);
            await CloseWindow();
        }
        Settings.TextSize = 100;
    }

    float[] filterWidths;

    /// <summary>The settings' lines end as far before the panel's right edge as their boxes stand behind its left one, and grow alike.</summary>
    void CheckFilterTexts(int size)
    {
        using var all = GetViewport().GetTexture().GetImage();
        all.Convert(Image.Format.Rgb8);
        var ink = new DrawnInk(all);
        const double from = WorldMapWindow.FilterX + 34, edge = WorldMapWindow.PanelX + WorldMapWindow.PanelWidth;
        // up to the panel's rim
        var lines = Enumerable.Range(0, WorldMapState.Filters).Select(i =>
            ink.Box(Screen(Units(from, WorldMapWindow.FilterY + i * WorldMapWindow.FilterStep + 1, edge - 3 - from, 26)), 60) ?? default).ToList();
        float end = At(edge - 9, 0).X;
        for (int i = 0; i < lines.Count; i++)
            Check(lines[i].Size.X > 0 && lines[i].End.X <= end, $"text {size}: the settings' line {i} ends at {lines[i].End.X}, not after {end}");
        var widths = lines.Select(l => (float)l.Size.X).ToArray();
        if (filterWidths != null)
        {
            var grown = widths.Zip(filterWidths, (now, then) => now / then).ToList();
            Check(grown.Max() - grown.Min() <= .04f, $"text {size}: the settings' lines have one size, they grew {string.Join(" and ", grown.Select(g => g.ToString("F2")))} times");
        }
        filterWidths = widths;
    }

    IEnumerable<Spot> Spots()
    {
        for (int i = 0; i < Win.Islands; i++)
            // the name alone, not the picture at the right
            yield return new("tab " + i, Units(WorldMapWindow.TabX + i * WorldMapWindow.TabStep + 37, WorldMapWindow.TabY + 8, 122, 23),
                Middle: WorldMapWindow.TabX + i * WorldMapWindow.TabStep + WorldMapWindow.TabWidth / 2, Line: double.NaN, Step: 120);
        for (int i = 0; i < Math.Min(WorldMapWindow.ShownRows, Win.Rows.Count - Win.List.First); i++)
        {
            var row = Win.Rows[Win.List.First + i];
            double y = WorldMapWindow.ListY + i * WorldMapWindow.RowHeight;
            // rows of one kind have one column and one height
            // a heading's sign stands before its text, and each sign has another height
            double sign = row.Sign != null ? 22 : 0;
            yield return new($"{row.Line} {i}", Units(WorldMapWindow.ListX + 4 + sign, y + 3, WorldMapWindow.RowButtonX - 8 - sign, WorldMapWindow.RowHeight - 5), Left: double.NaN, Top: double.NaN);
        }
        var (tx, ty, tw, th) = Win.Box(new(WorldMapSpot.MissionToggle));
        // two lines: the height of both, not of the first letter
        yield return new("goals", Units(tx + 6, ty + 6, tw - 12, th - 12), Middle: tx + tw / 2, MiddleY: ty + th / 2, Text: false, Step: 150);
        yield return new("rate", Units(WorldMapWindow.MissionX + WorldMapWindow.MissionWidth / 2 - 28, WorldMapWindow.MissionY + 84, 56, 30), Middle: WorldMapWindow.MissionX + WorldMapWindow.MissionWidth / 2, Step: 120);
        yield return new("take", Units(WorldMapWindow.TakeX + 8, WorldMapWindow.TakeY + 5, WorldMapWindow.TakeWidth - 16, WorldMapWindow.TakeHeight - 10),
            Middle: WorldMapWindow.TakeX + WorldMapWindow.TakeWidth / 2, MiddleY: WorldMapWindow.TakeY + WorldMapWindow.TakeHeight / 2 - 1, Step: 40);
    }

    IEnumerable<Spot> PanelSpots()
    {
        for (int i = 0; i < WorldMapState.Filters; i++)
        {
            double y = WorldMapWindow.FilterY + i * WorldMapWindow.FilterStep;
            yield return new("filter box " + i, Units(WorldMapWindow.FilterX + 2, y, 28, 30), Left: double.NaN, Text: false, Step: 8);
            yield return new("filter " + i, Units(WorldMapWindow.FilterX + 34, y + 1, 200, 26), Left: double.NaN);
        }
        var (x, oy, w, h) = Win.Box(new(WorldMapSpot.FilterOk));
        yield return new("ok", Units(x + 6, oy + 5, w - 12, h - 10), Middle: x + w / 2, MiddleY: oy + h / 2 - 1);
    }

    /// <summary>What of a name counts as one column: the word before its number.</summary>
    static string Column(string name) => name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ');

    async Task Measure(string name, List<Spot> marks, bool plant)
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
                if (by.X != 0 ? m.Middle == null && m.Left == null : m.MiddleY == null && m.Top == null && m.Line == null) continue;
                // a column of one has nothing beside it to be measured by
                if (m.Middle == null && m.MiddleY == null && marks.Count(o => Column(o.Name) == Column(m.Name)) < 3) continue;
                using var wrong = Moved(all, m, by);
                planted++;
                if (Misplaced(wrong, marks, null).Any(s => s.StartsWith(m.Name + ":", StringComparison.Ordinal))) found++;
                else Check(false, $"align {name}: {m.Name} moved by {by} is not found");
            }
        GD.Print($"world map window align {name}: {marks.Count} parts in place, {found} of {planted} faults of {Fault} pixels found");
        Check(planted > 0, $"align {name}: faults were tried");
    }

    /// <summary>The picture with what is drawn in one part moved: its old place gets the ground beside it, row by row.</summary>
    Image Moved(Image all, Spot m, Vector2I by)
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
    List<string> Misplaced(Image picture, List<Spot> marks, string print)
    {
        var ink = new DrawnInk(picture);
        var wrong = new List<string>();
        var boxes = marks.Select(m => ink.Box(Screen(m.Part), m.Step)).ToList();
        var letters = marks.Select((m, i) => !m.Text ? boxes[i] : boxes[i] is not { } b ? null :
            ink.Box(new Rect2(b.Position.X, Screen(m.Part).Position.Y, (float)Letter * Screen(m.Part).Size.X / m.Part.Size.X, Screen(m.Part).Size.Y), m.Step)).ToList();
        for (int i = 0; i < marks.Count; i++)
        {
            var m = marks[i];
            if (boxes[i] is not { } b || letters[i] is not { } c) { wrong.Add(m.Name + ": nothing is drawn"); continue; }
            var peers = Enumerable.Range(0, marks.Count).Where(k => boxes[k] != null && letters[k] != null && Column(marks[k].Name) == Column(m.Name)).ToList();
            double Common(Func<int, double> of) { var v = peers.Select(of).Order().ToList(); return v[v.Count / 2]; }
            void Side(string side, double? want, double got, Func<double> column, bool across)
            {
                if (want == null) return;
                double at = double.IsNaN(want.Value) ? column() : across ? At(want.Value, 0).X : At(0, want.Value).Y;
                if (print != null) GD.Print($"world map window align {print}: {m.Name} {side} {got - at:+0.0;-0.0;0.0}");
                if (Math.Abs(got - at) > Loose * Math.Max(1, Unit)) wrong.Add($"{m.Name}: {side} is {got - at:+0.0;-0.0} pixels off");
            }
            Side("middle", m.Middle, b.GetCenter().X, null, true);
            Side("left", m.Left, b.Position.X, () => Common(k => boxes[k]!.Value.Position.X), true);
            // the height of a row's text in its own row
            Side("top", m.Top, c.Position.Y - Screen(m.Part).Position.Y, () => Common(k => letters[k]!.Value.Position.Y - Screen(marks[k].Part).Position.Y), false);
            Side("line", m.Line, c.End.Y, () => Common(k => letters[k]!.Value.End.Y), false);
            Side("height", m.MiddleY, c.End.Y - c.Size.Y / 2, null, false);
        }
        return wrong;
    }
}
