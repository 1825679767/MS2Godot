using System.Text.Json.Nodes;
using Godot;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// A masking figure that is no box (the tiles a title bar's light shines on). A canvas item can only be cut to a rectangle, so the
/// figure becomes one small picture of its pixels, and the light's canvas item draws through a material that reads it: no work per
/// frame on our side, and nothing of the light itself is made anew.
/// </summary>
public sealed class NativeMask
{
    /// <summary>The figure's place in the picture, with one empty pixel around it, so that nothing shows beside it.</summary>
    public readonly Rect2I Box;
    readonly byte[] dots;
    ShaderMaterial material;
    ImageTexture texture;

    static readonly StringName pMask = "mask", pBox = "box";
    static Shader shader;

    // A centred window can stand on half pixels: a pixel's middle then lies between two dots of the figure. The small step takes the
    // dot the original window's outlines take there, the right one and the lower one.
    const string Code = """
        shader_type canvas_item;
        render_mode blend_add;
        uniform sampler2D mask : filter_nearest, repeat_disable;
        uniform vec4 box;
        varying vec2 at;
        void vertex() { at = (VERTEX - box.xy + vec2(0.02)) / box.zw; }
        void fragment() { COLOR.a *= texture(mask, at).r; }
        """;

    /// <summary>This class's shader, for the compile check.</summary>
    internal static IEnumerable<(string Name, string Code)> ShaderForms() { yield return ("NativeMask.add", Code); }

    /// <summary>A pixel belongs to the figure when its middle lies inside: an odd number of the outlines' edges is left of it.</summary>
    internal NativeMask(IReadOnlyList<Vector2[]> outlines)
    {
        Rect2 all = default;
        bool any = false;
        foreach (var o in outlines)
            foreach (var p in o) { all = any ? all.Expand(p) : new Rect2(p, Vector2.Zero); any = true; }
        var from = (Vector2I)all.Position.Floor() - Vector2I.One;
        Box = new Rect2I(from, (Vector2I)all.End.Ceil() + Vector2I.One - from);
        dots = new byte[Box.Size.X * Box.Size.Y];
        var edges = new List<float>();
        for (int y = 0; y < Box.Size.Y; y++)
        {
            float line = from.Y + y + 0.5f;
            edges.Clear();
            foreach (var o in outlines)
                for (int i = 0; i < o.Length; i++)
                {
                    Vector2 a = o[i], b = o[(i + 1) % o.Length];
                    if (a.Y <= line != b.Y <= line) edges.Add(a.X + (line - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                }
            edges.Sort();
            for (int i = 0; i + 1 < edges.Count; i += 2)
                for (int x = Math.Max(0, (int)MathF.Ceiling(edges[i] - from.X - 0.5f)); x < Box.Size.X && from.X + x + 0.5f < edges[i + 1]; x++)
                    dots[y * Box.Size.X + x] = 255;
        }
    }

    /// <summary>The adding material of a canvas item whose pictures show through the figure only.</summary>
    public Material Light()
    {
        if (material != null) return material;
        texture = ImageTexture.CreateFromImage(Image.CreateFromData(Box.Size.X, Box.Size.Y, false, Image.Format.R8, dots));
        material = new ShaderMaterial { Shader = shader ??= new Shader { Code = Code } };
        material.SetShaderParameter(pMask, texture);
        material.SetShaderParameter(pBox, new Vector4(Box.Position.X, Box.Position.Y, Box.Size.X, Box.Size.Y));
        return material;
    }

    /// <summary>Issues a picture's added pieces. Their corners are given where they stand, not through a transform: the material
    /// finds a point's place in the figure by them.</summary>
    public static void Draw(DrawLayer layer, NativePicture picture)
    {
        foreach (var q in picture.Quads)
        {
            if (!q.Add || q.Tex == null || q.Mul.A <= 0) continue;
            var (d, s, size) = (q.Dst, q.Src, q.Tex.GetSize());
            var to = q.Turned ? q.Xf : Transform2D.Identity;
            RenderingServer.CanvasItemAddPrimitive(layer.Id,
                [to * d.Position, to * new Vector2(d.End.X, d.Position.Y), to * d.End, to * new Vector2(d.Position.X, d.End.Y)],
                [q.Mul, q.Mul, q.Mul, q.Mul],
                [s.Position / size, new Vector2(s.End.X, s.Position.Y) / size, s.End / size, new Vector2(s.Position.X, s.End.Y) / size], q.Tex.GetRid());
            layer.Pages.Add(q.Tex);
        }
    }
}

public sealed partial class NativePictures
{
    readonly Dictionary<(string, Vector2), NativeMask> figures = new();

    /// <summary>The figure a symbol's own mask shows its pictures through, the symbol standing at <paramref name="at"/>; null when it
    /// has none or it is a plain box, which the pictures are cut to anyway.</summary>
    public NativeMask Mask(string symbol, Vector2 at)
    {
        if (figures.TryGetValue((symbol, at), out var known)) return known;
        NativeMask made = null;
        if (Found(symbol) is { } f && f.Scope.Symbol(f.Id) is { } sym)
            foreach (var c in Kids(sym))
            {
                if (c.Clip < 0 || f.Scope.Symbol(c.Id)?["paths"] is not JsonArray paths) continue;
                var outlines = new List<Vector2[]>();
                foreach (var p in paths)
                {
                    var a = (JsonArray)p["pts"];
                    var o = new Vector2[a.Count / 2];
                    for (int i = 0; i < o.Length; i++) o[i] = at + c.Xf * new Vector2(NativeArt.Num(a[2 * i], 0), NativeArt.Num(a[2 * i + 1], 0));
                    outlines.Add(o);
                }
                if (outlines.Count == 0 || outlines.Count == 1 && ShapeDraw.FillRect(outlines[0]) != null) continue;
                made = new NativeMask(outlines);
                break;
            }
        return figures[(symbol, at)] = made;
    }
}
