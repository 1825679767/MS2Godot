using System;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Where something is really drawn: the box of the pixels of one part of a screen picture that stand out from its ground. For the scene
/// checks that measure whether icons and texts are centred, stand in one row and keep off their edges.
/// </summary>
public sealed class DrawnInk
{
    readonly byte[] rgb;
    readonly int width, height;

    public DrawnInk(Image screen)
    {
        screen.Convert(Image.Format.Rgb8);
        rgb = screen.GetData();
        width = screen.GetWidth();
        height = screen.GetHeight();
    }

    /// <summary>The box of the pixels in <paramref name="part"/> (screen pixels) that differ by more than <paramref name="step"/> in a colour
    /// from the part's middle colour, or null when there are none.</summary>
    public Rect2? Box(Rect2 part, int step = 60)
    {
        int x0 = Math.Clamp((int)MathF.Round(part.Position.X), 0, width), y0 = Math.Clamp((int)MathF.Round(part.Position.Y), 0, height);
        int x1 = Math.Clamp((int)MathF.Round(part.End.X), 0, width), y1 = Math.Clamp((int)MathF.Round(part.End.Y), 0, height);
        Span<int> ground = stackalloc int[3];
        Span<int> counts = stackalloc int[256];
        for (int c = 0; c < 3; c++)
        {
            counts.Clear();
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) counts[rgb[(y * width + x) * 3 + c]]++;
            int half = (x1 - x0) * (y1 - y0) / 2, seen = 0;
            for (int v = 0; v < 256; v++) if ((seen += counts[v]) > half) { ground[c] = v; break; }
        }
        int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int at = (y * width + x) * 3;
                if (Math.Abs(rgb[at] - ground[0]) <= step && Math.Abs(rgb[at + 1] - ground[1]) <= step && Math.Abs(rgb[at + 2] - ground[2]) <= step) continue;
                l = Math.Min(l, x); r = Math.Max(r, x + 1); t = Math.Min(t, y); b = Math.Max(b, y + 1);
            }
        return r < 0 ? null : new Rect2(l, t, r - l, b - t);
    }
}
