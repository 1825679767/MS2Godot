using System;

namespace Ms2.Ui.Hud;

/// <summary>A picture read as a sampler reads its first mip level (tex2D): for the values a pick shader takes from a map.</summary>
public static class TexelRead
{
    /// <summary>The blue of an RGB picture (3 bytes a texel, the first row at v 0) at a texture place, 0..1: the nearest texel, or
    /// the four around it by their distance.</summary>
    public static float Blue(ReadOnlySpan<byte> rgb, int width, int height, float u, float v, bool clampU, bool clampV, bool linear)
    {
        u = clampU ? Math.Clamp(u, 0f, 1f) : u - MathF.Floor(u);
        v = clampV ? Math.Clamp(v, 0f, 1f) : v - MathF.Floor(v);
        if (!linear) return At(rgb, Math.Min((int)(u * width), width - 1), Math.Min((int)(v * height), height - 1), width);
        float x = u * width - 0.5f, y = v * height - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        int x1 = Edge(x0 + 1, width, clampU), y1 = Edge(y0 + 1, height, clampV);
        x0 = Edge(x0, width, clampU); y0 = Edge(y0, height, clampV);
        float top = At(rgb, x0, y0, width) * (1 - fx) + At(rgb, x1, y0, width) * fx;
        float bottom = At(rgb, x0, y1, width) * (1 - fx) + At(rgb, x1, y1, width) * fx;
        return top * (1 - fy) + bottom * fy;
    }

    static int Edge(int at, int size, bool clamp) => clamp ? Math.Clamp(at, 0, size - 1) : (at % size + size) % size;

    static float At(ReadOnlySpan<byte> rgb, int x, int y, int width) => rgb[(y * width + x) * 3 + 2] / 255f;
}
