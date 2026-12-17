using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/font_subpixel.tscn) of the half-pixel grid body font (<see cref="UiAssets.HalfSubpixel"/>):
/// <list type="bullet">
/// <item>at every raster size 6-45 px the font a plain text field gets lays out bit-identical to the engine's Auto setting
/// (each glyph's advance and the line width);</item>
/// <item>up to 20 px it is the half grid font, above it the Auto font itself;</item>
/// <item>drawn at quarter-pixel x steps, its 16 px raster cache holds at most two variants per glyph (Auto: up to four) and
/// stays on one 256 px atlas page, as do 26 and 32 px (the 1080p ramp sizes of 12-14 px text).</item>
/// <item>the same for the readable UI font setting (Fira Sans).</item>
/// </list>
/// Needs MS2_DATA (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class FontSubpixelCheck : Node
{
    static readonly string[] Classes = { "$Font_SD_Neo_1", "$Font_SD_Neo_3" };
    static readonly string[] Lines =
    {
        "Show the camera behind your character while moving.",
        "Quest Log: Talk to Lennon at Tria Royal Palace (0/1)",
        "Mesos 1,234,567  Merets 89  Level 70  HP 12,480",
        "Zoom out in one go; smooth follow & collision pull-in",
        "Press [Q] to jump. Exit? Yes / No - Back",
    };

    readonly List<string> fails = new();
    void Is(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"font subpixel check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        Settings.ReadableFont = false;
        foreach (var fc in Classes)
        {
            Is(assets.FontFor(fc) is FontFile, $"{fc} is a game font");
            if (assets.FontFor(fc) is not FontFile plain) continue;
            Is(plain.SubpixelPositioning == TextServer.SubpixelPositioning.Auto, $"{fc}: plain font is {plain.SubpixelPositioning}, not Auto");
            Check(fc, plain, px => assets.FontFor(fc, false, 0, UiAssets.HalfSubpixel(px)));
        }
        // the readable UI font setting (Fira Sans for every class) takes the same grid
        Settings.ReadableFont = true;
        try
        {
            Is(assets.FontFor(Classes[0]) is FontFile, "the readable UI font is a font file");
            if (assets.FontFor(Classes[0]) is FontFile fira)
            {
                Is(fira.SubpixelPositioning == TextServer.SubpixelPositioning.Auto, $"readable UI font: plain font is {fira.SubpixelPositioning}, not Auto");
                Check("Fira Sans", fira, px => assets.FontFor(Classes[0], false, 0, UiAssets.HalfSubpixel(px)));
            }
        }
        finally { Settings.ReadableFont = false; }
    }

    /// <summary>The gated font of <paramref name="gated"/> against an Auto copy of <paramref name="plain"/>.</summary>
    void Check(string name, FontFile plain, Func<int, Font> gated)
    {
        var auto = (FontFile)plain.Duplicate();
        auto.SubpixelPositioning = TextServer.SubpixelPositioning.Auto;
        for (int px = 6; px <= 45; px++)
        {
            var font = gated(px);
            bool half = font is FontFile ff && ff.SubpixelPositioning == TextServer.SubpixelPositioning.OneHalf;
            Is(half == (px <= UiAssets.HalfSubpixelMaxSize), $"{name} {px} px: half grid {half}");
            if (px > UiAssets.HalfSubpixelMaxSize) Is(ReferenceEquals(font, plain), $"{name} {px} px: not the Auto font");
            foreach (var line in Lines)
            {
                var a = Advances(auto, line, px);
                var g = Advances(font, line, px);
                Is(a.Length == g.Length, $"{name} {px} px: {g.Length} glyphs vs Auto {a.Length} in \"{line}\"");
                for (int i = 0; i < Math.Min(a.Length, g.Length); i++)
                    if (a[i] != g[i]) { fails.Add($"{name} {px} px: glyph {i} of \"{line}\" advances {g[i]} vs Auto {a[i]}"); break; }
                float wa = auto.GetStringSize(line, HorizontalAlignment.Left, -1, px).X, wg = font.GetStringSize(line, HorizontalAlignment.Left, -1, px).X;
                Is(wa == wg, $"{name} {px} px: \"{line}\" is {wg} wide vs Auto {wa}");
            }
        }
        // the raster caches, drawn at x steps of a quarter pixel
        var (g16, p16) = Raster(gated(16), 16);
        var (a16, _) = Raster(auto, 16);
        int distinct = Distinct();
        Is(g16 <= 2 * (distinct + 1) && g16 < a16, $"{name} 16 px: {g16} glyph rasters (Auto {a16}, {distinct} glyphs)");
        Is(p16 == 1, $"{name} 16 px: {p16} atlas pages");
        foreach (int px in new[] { 26, 32 })
        {
            var (g, p) = Raster(gated(px), px);
            Is(p == 1, $"{name} {px} px: {p} atlas pages ({g} glyph rasters)");
            Is(g <= distinct + 1, $"{name} {px} px: {g} glyph rasters for {distinct} glyphs and the space");
        }
        GD.Print($"{name}: 16 px {g16} rasters (Auto {a16}) on {p16} page(s), {distinct} glyphs");
    }

    static int Distinct()
    {
        var set = new HashSet<char>();
        foreach (var line in Lines) foreach (var c in line) if (c != ' ') set.Add(c);
        return set.Count;
    }

    static float[] Advances(Font font, string text, int px)
    {
        var ts = TextServerManager.GetPrimaryInterface();
        var rid = ts.CreateShapedText();
        try
        {
            ts.ShapedTextAddString(rid, text, font.GetRids(), px);
            ts.ShapedTextShape(rid);
            var glyphs = ShapedGlyphs.Read(ts, rid);
            var adv = new float[glyphs.Length];
            for (int i = 0; i < glyphs.Length; i++) adv[i] = glyphs[i].Advance;
            return adv;
        }
        finally { ts.FreeRid(rid); }
    }

    /// <summary>Draws every line at x offsets of 0, 1/4, 1/2 and 3/4 px; the font's glyph rasters and atlas pages at <paramref name="px"/>.</summary>
    static (int Glyphs, int Pages) Raster(Font font, int px)
    {
        var ts = TextServerManager.GetPrimaryInterface();
        var canvas = RenderingServer.CanvasItemCreate();
        var shaped = ts.CreateShapedText();
        try
        {
            foreach (var line in Lines)
            {
                ts.ShapedTextClear(shaped);
                ts.ShapedTextAddString(shaped, line, font.GetRids(), px);
                ts.ShapedTextShape(shaped);
                var glyphs = ShapedGlyphs.Read(ts, shaped).ToArray();
                for (int q = 0; q < 4; q++)
                {
                    float x = q * 0.25f;
                    foreach (var g in glyphs)
                    {
                        ts.FontDrawGlyph(g.FontRid, canvas, px, new Vector2(x + g.Offset.X, px + g.Offset.Y), g.Index, Colors.White);
                        x += g.Advance;
                    }
                }
            }
            var rid = font.GetRids()[0];
            var size = new Vector2I(px, 0);
            return (ts.FontGetGlyphList(rid, size).Length, (int)ts.FontGetTextureCount(rid, size));
        }
        finally
        {
            ts.FreeRid(shaped);
            RenderingServer.FreeRid(canvas);
        }
    }
}
