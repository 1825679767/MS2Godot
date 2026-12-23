using System;
using System.Collections.Generic;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// How far the drawn contents of the desktop windows' buttons and tabs are from the middle of their boxes. Those windows keep the
/// original's places, so this is a report, not a check.
/// </summary>
static class DesktopAlignment
{
    /// <summary>How much a letter's colour differs from its row's ground, and how much of a box's rim is left out.</summary>
    const int Far = 70, Rim = 5;

    public static List<string> Bag(BagWindow w, MovieDialog m, Image picture)
    {
        var lines = new List<string>();
        for (int i = 0; i < w.Tabs.Count; i++)
            Line(lines, "bag / tab " + i, m, picture, BagWindow.TabX, BagWindow.TabY + i * BagWindow.TabStep, BagWindow.TabWidth, BagWindow.TabStep);
        foreach (var b in w.Buttons)
        {
            if (b.Hidden) continue;
            var (x, y) = w.ButtonPlace(b);
            Line(lines, "bag / " + b.Name, m, picture, x, y, BagWindow.ButtonWidth, BagWindow.ButtonHeight);
        }
        return lines;
    }

    public static List<string> Character(CharacterWindow w, MovieDialog m, Image picture)
    {
        var lines = new List<string>();
        for (int i = 0; i < w.Tabs.Count; i++)
            Line(lines, "character / tab " + i, m, picture, CharacterWindow.TabX + i * CharacterWindow.TabStep, CharacterWindow.TabY, CharacterWindow.TabWidth, CharacterWindow.TabHeight);
        for (var spot = CharacterSpot.Close; spot <= CharacterSpot.Reset; spot++)
        {
            if (!w.Shown(spot)) continue;
            var (x, y, width, height) = w.Box(spot);
            Line(lines, "character / " + spot, m, picture, x, y, width, height);
        }
        return lines;
    }

    static void Line(List<string> lines, string name, MovieDialog m, Image picture, double x, double y, double w, double h)
    {
        var e = (AsDisplayObject)m.Host.Entity;
        var stage = m.View.GetGlobalTransformWithCanvas();
        Vector2 a = stage * new Vector2((float)(e.x + x), (float)(e.y + y)), b = stage * new Vector2((float)(e.x + x + w), (float)(e.y + y + h));
        int left = Mathf.RoundToInt(a.X), top = Mathf.RoundToInt(a.Y), right = Mathf.RoundToInt(b.X), bottom = Mathf.RoundToInt(b.Y);
        if (left < 0 || top < 0 || right > picture.GetWidth() || bottom > picture.GetHeight()) { lines.Add(name + ": outside of the screen"); return; }
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int py = top + Rim; py < bottom - Rim; py++)
        {
            var ground = picture.GetPixel(left + Rim, py);
            for (int px = left + Rim; px < right - Rim; px++)
            {
                var c = picture.GetPixel(px, py);
                if (255 * Math.Max(Math.Abs(c.R - ground.R), Math.Max(Math.Abs(c.G - ground.G), Math.Abs(c.B - ground.B))) < Far) continue;
                (minX, maxX, minY, maxY) = (Math.Min(minX, px), Math.Max(maxX, px), Math.Min(minY, py), Math.Max(maxY, py));
            }
        }
        lines.Add(maxX < 0 ? name + ": nothing seen"
            : $"{name}: {(minX + maxX + 1 - left - right) / 2.0:+0.0;-0.0;0.0} across, {(minY + maxY + 1 - top - bottom) / 2.0:+0.0;-0.0;0.0} down, in {right - left}x{bottom - top}");
    }
}
