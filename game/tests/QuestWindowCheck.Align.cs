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
/// moved by a few pixels has to find it.</summary>
public partial class QuestWindowDriver
{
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

    IEnumerable<DrawnMark> Marks()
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

    IEnumerable<DrawnMark> PanelMarks()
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

    DrawnMarks Drawn => new("quest window", (x, y) => At(x, y), Check);

    async Task Measure(string name, List<DrawnMark> marks, bool plant)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        all.Convert(Image.Format.Rgb8);
        if (shotDir != null) all.SavePng(Path.Combine(shotDir, $"align-{name}.png"));
        Drawn.Measure(all, name, marks, plant);
    }
}
