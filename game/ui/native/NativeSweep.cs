using Godot;
using System.Text.Json.Nodes;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// A looping clip whose moving pictures show through a masking shape (the shine over a tooltip's item type mark). A canvas item can
/// clip to a rectangle only, so each frame's picture is cut to the shape as a polygon here; the frames are slices of one canvas item
/// that the renderer plays, with no work per frame on our side.
/// </summary>
public sealed class NativeSweep
{
    public sealed class Part
    {
        public Vector2[] Mask;
        public NativePicture Picture;
        public (Transform2D Xf, Color Mul)[] Frames;
    }

    public readonly List<Part> Parts = new();
    public int Frames;
    public double Fps;

    /// <summary>Issues every frame into <paramref name="layer"/>.</summary>
    public void Draw(DrawLayer layer)
    {
        double length = Frames / Fps;
        for (int f = 0; f < Frames; f++)
        {
            bool sliced = false;
            foreach (var part in Parts)
            {
                if (f >= part.Frames.Length) continue;
                var (xf, mul) = part.Frames[f];
                if (mul.A <= 0) continue;
                foreach (var q in part.Picture.Quads)
                {
                    if (q.Tex == null) continue;
                    var to = q.Turned ? xf * q.Xf : xf;
                    var corners = new[] { to * q.Dst.Position, to * new Vector2(q.Dst.End.X, q.Dst.Position.Y), to * q.Dst.End, to * new Vector2(q.Dst.Position.X, q.Dst.End.Y) };
                    foreach (var piece in Geometry2D.IntersectPolygons(corners, part.Mask))
                    {
                        if (piece.Length < 3) continue;
                        var back = to.AffineInverse();
                        var size = q.Tex.GetSize();
                        var uvs = new Vector2[piece.Length];
                        for (int i = 0; i < piece.Length; i++)
                            uvs[i] = (q.Src.Position + (back * piece[i] - q.Dst.Position) / q.Dst.Size * q.Src.Size) / size;
                        if (!sliced) RenderingServer.CanvasItemAddAnimationSlice(layer.Id, length, f / Fps, (f + 1) / Fps);
                        sliced = true;
                        RenderingServer.CanvasItemAddPolygon(layer.Id, piece, new[] { mul * q.Mul }, uvs, q.Tex.GetRid());
                        layer.Pages.Add(q.Tex);
                    }
                }
            }
        }
    }
}

public sealed partial class NativePictures
{
    readonly Dictionary<string, NativeSweep> sweeps = new();

    /// <summary>The symbol's masked moving pictures. A mask is taken as its outline's hull.</summary>
    public NativeSweep Sweep(string symbol)
    {
        if (!sweeps.TryGetValue(symbol, out var s)) sweeps[symbol] = s = ReadSweep(symbol);
        if (!preparing) foreach (var p in s.Parts)
        {
            if (!p.Picture.Ready) p.Picture.TakeTextures(Page);
            if (p.Picture.Left.Count > 0) Fail(symbol + ": " + p.Picture.Left[0]);
        }
        return s;
    }

    NativeSweep ReadSweep(string symbol)
    {
        var s = new NativeSweep { Fps = art.Fps(movie, symbol) };
        if (Found(symbol) is not { } f || f.Scope.Symbol(f.Id) is not { } sym) { Fail("no symbol " + symbol); return s; }
        s.Frames = Math.Max(1, (int?)sym["timeline"]?["frames"] ?? 1);
        Vector2[] mask = null;
        int until = -1;
        foreach (var c in Kids(sym))
        {
            if (c.Clip >= 0) { mask = Outline(f.Scope.Symbol(c.Id), c.Xf); until = c.Clip; continue; }
            if (c.Id < 0 || mask == null || c.Depth > until) { Fail(symbol + ": no mask"); continue; }
            if (!c.Add) { Fail(symbol + ": a picture that is not added"); continue; }      // the layer is drawn additive
            var picture = new NativePicture();
            new Walker { Owner = this, To = picture }.Symbol(f.Scope, c.Id, 0, Transform2D.Identity, Transform2D.Identity, Colors.White, false, null, null, 0);
            if (picture.Left.Count > 0) Fail(symbol + ": " + picture.Left[0]);
            var frames = new (Transform2D, Color)[Math.Min(s.Frames, c.Last + 1)];
            var (xf, col, shown) = (c.Xf, c.Color.Mul, c.Visible);
            int next = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                for (; next < c.Moves.Length && c.Moves[next].Frame <= i; next++)
                {
                    if (c.Moves[next].Xf is { } mx) xf = mx;
                    if (c.Moves[next].Color is { } mc) col = mc.Mul;
                    if (c.Moves[next].Visible is { } v) shown = v;
                }
                frames[i] = (xf, i < c.First || !shown ? Colors.Transparent : col);
            }
            s.Parts.Add(new NativeSweep.Part { Mask = mask, Picture = picture, Frames = frames });
        }
        return s;
    }

    static Vector2[] Outline(JsonObject shape, Transform2D xf)
    {
        var all = new List<Vector2>();
        foreach (var p in shape?["paths"] as JsonArray ?? new JsonArray())
        {
            var a = (JsonArray)p["pts"];
            for (int i = 0; i + 1 < a.Count; i += 2) all.Add(xf * new Vector2(NativeArt.Num(a[i], 0), NativeArt.Num(a[i + 1], 0)));
        }
        var hull = Geometry2D.ConvexHull(all.ToArray());        // closed: its first point is its last again
        return hull.Length > 1 && hull[0] == hull[^1] ? hull[..^1] : hull;
    }
}
