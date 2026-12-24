using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/text_measure.tscn) of the letter widths a native window breaks its lines by (<see cref="TextPainter.Em"/>):
/// <list type="bullet">
/// <item>breaking a text of many different letters adds little memory (the engine keeps a raster of each letter at the size it is measured at);</item>
/// <item>every letter is as wide as at the 2048 pixels of the font's own units: within half a unit in the game's fonts, one unit in the
/// readable one. A letter none of them has comes from the system's font, whose letters start at whole pixels: a letter may be a
/// pixel off, and so may a whole text, however long.</item>
/// </list>
/// Needs MS2_DATA (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class TextMeasureCheck : Node
{
    const int Units = 2048;
    /// <summary>What 300 letters may add, in MB.</summary>
    const long MostHeld = 16;
    static readonly string[] Classes = { "$Font_SD_Neo_1", "$Font_SD_Neo_3" };
    readonly List<string> fails = new();
    void Is(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"text measure check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static string Range(int first, int count, int step) => string.Concat(Enumerable.Range(0, count).Select(i => (char)(first + i * step)));

    void Run()
    {
        var assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        Settings.ReadableFont = false;
        foreach (string font in Classes) Memory(assets, font);
        foreach (string font in Classes) Widths(assets, font, font, 0.5);
        Settings.ReadableFont = true;
        try { Widths(assets, Classes[0], "the readable font", 1); }
        finally { Settings.ReadableFont = false; }
    }

    void Memory(UiAssets assets, string font)
    {
        var painter = new TextPainter(assets);
        var style = new PaintStyle(new JsonObject { ["fontClass"] = font, ["size"] = 18.0, ["wordWrap"] = true }, null);
        painter.Rich(style, "a b", 200, null);
        long before = (long)OS.GetStaticMemoryUsage();
        var block = painter.Rich(style, Range(0xAC00, 300, 28), 200, null);
        long held = (long)OS.GetStaticMemoryUsage() - before >> 20;
        Is(block.Lines.Length > 10, $"{font}: 300 letters stand in {block.Lines.Length} lines");
        Is(held <= MostHeld, $"{font}: 300 letters add {held} MB");
        GD.Print($"  {font}: 300 letters in {block.Lines.Length} lines add {held} MB");
    }

    void Widths(UiAssets assets, string font, string name, double most)
    {
        // few letters: at 2048 pixels each takes megabytes
        foreach (string text in new[] { "Quest Log: AVAWATo (0/1)", Range(0xAC00, 8, 588), Range(0x4E00, 8, 3), Range(0x3042, 8, 1), Range(0x0430, 8, 1), "\u2605\u2665\u203B\u2192\u300E\u2460" })
        {
            var own = Advances(assets.FontFor(font), text, Units);
            var small = Advances(TextPainter.MeasureFont(assets, font), text, TextPainter.Em);
            using var system = (Godot.Collections.Array)assets.Fallback.GetRids();
            const double pixel = (double)Units / TextPainter.Em;
            double off = own.Sum(l => l.Width) - small.Sum(l => l.Width);
            Is(Math.Abs(off) <= pixel, $"{name}: '{text}' is {off} units off");
            Is(own.Length > 0 && own.Length == small.Length, $"{name}: {own.Length} letters, {small.Length} at {TextPainter.Em}");
            for (int i = 0; i < Math.Min(own.Length, small.Length); i++)
            {
                bool other = system.Any(r => r.AsRid() == small[i].Font);
                double limit = other ? pixel : most;
                Is(Math.Abs(own[i].Width - small[i].Width) <= limit, $"{name}: letter {i} of '{text}' is {small[i].Width} units wide, not {own[i].Width}");
            }
        }
    }

    /// <summary>How wide each letter is, in 2048ths of the size.</summary>
    static (double Width, Rid Font)[] Advances(Font font, string text, int size)
    {
        var ts = TextServerManager.GetPrimaryInterface();
        var rid = ts.CreateShapedText();
        ts.ShapedTextAddString(rid, text, font.GetRids(), size);
        ts.ShapedTextShape(rid);
        var widths = ShapedGlyphs.Read(ts, rid).ToArray().Select(g => ((double)g.Advance * Units / size, g.FontRid)).ToArray();
        ts.FreeRid(rid);
        return widths;
    }
}
