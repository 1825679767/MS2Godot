using Godot;
using System.Text.Json.Nodes;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// A looping clip whose moving pictures show through a masking shape (the shine over a tooltip's item type mark). A canvas item can
/// clip to a rectangle only, so each frame's picture is cut to the shape as a polygon here; the frames are slices of one canvas item
/// that the renderer plays, with no work per frame on our side. A moving picture no mask covers is drawn whole.
/// </summary>
public sealed class NativeSweep
{
    public sealed class Part
    {
        /// <summary>The child's instance name, null when it has none, and its depth.</summary>
        public string Name;
        public int Depth;
        /// <summary>The shape it shows through, null for a picture no mask covers.</summary>
        public Vector2[] Mask;
        /// <summary>What it shows: one picture, or those of a clip with frames of its own, which plays from the frame it comes in on; null in a
        /// track the canvas draws itself (<see cref="NativePictures.Tracks"/>).</summary>
        public NativePicture[] Pictures;
        public int First;
        public NativePicture At(int frame) => Pictures[Pictures.Length == 1 ? 0 : Math.Max(0, frame - First) % Pictures.Length];
        public bool Add;
        public (Transform2D Xf, Color Mul)[] Frames;
    }

    public readonly List<Part> Parts = new();
    public int Frames;
    public double Fps;

    /// <summary>One frame alone, for a clip that plays once: the pictures no mask covers.</summary>
    public void DrawFrame(DrawLayer layer, int frame, Vector2 at = default)
    {
        foreach (var part in Parts)
        {
            if (part.Mask != null || frame >= part.Frames.Length) continue;
            var (xf, mul) = part.Frames[frame];
            if (mul.A <= 0) continue;
            foreach (var q in part.At(frame).Quads)
                if (q.Tex != null) Whole(layer, q, q.Turned ? xf * q.Xf : xf, mul, at);
        }
    }

    static void Whole(DrawLayer layer, in PictureQuad q, Transform2D to, Color mul, Vector2 at)
    {
        RenderingServer.CanvasItemAddSetTransform(layer.Id, new Transform2D(to.X, to.Y, to.Origin + at));
        q.Tex.DrawRectRegion(layer.Id, q.Dst, q.Src, mul * q.Mul);
        RenderingServer.CanvasItemAddSetTransform(layer.Id, Transform2D.Identity);
        layer.Pages.Add(q.Tex);
    }

    /// <summary>Issues every frame into <paramref name="layer"/>, moved by <paramref name="at"/>; with <paramref name="add"/> only the
    /// parts of that blend mode.</summary>
    public void Draw(DrawLayer layer, Vector2 at = default, bool? add = null)
    {
        double length = Frames / Fps;
        for (int f = 0; f < Frames; f++)
        {
            bool sliced = false;
            foreach (var part in Parts)
            {
                if (f >= part.Frames.Length || add is { } only && part.Add != only) continue;
                var (xf, mul) = part.Frames[f];
                if (mul.A <= 0) continue;
                foreach (var q in part.At(f).Quads)
                {
                    if (q.Tex == null) continue;
                    var to = q.Turned ? xf * q.Xf : xf;
                    if (part.Mask == null)
                    {
                        Slice();
                        Whole(layer, q, to, mul, at);
                        continue;
                    }
                    var corners = new[] { to * q.Dst.Position, to * new Vector2(q.Dst.End.X, q.Dst.Position.Y), to * q.Dst.End, to * new Vector2(q.Dst.Position.X, q.Dst.End.Y) };
                    foreach (var piece in Geometry2D.IntersectPolygons(corners, part.Mask))
                    {
                        if (piece.Length < 3) continue;
                        var back = to.AffineInverse();
                        var size = q.Tex.GetSize();
                        var uvs = new Vector2[piece.Length];
                        for (int i = 0; i < piece.Length; i++)
                            uvs[i] = (q.Src.Position + (back * piece[i] - q.Dst.Position) / q.Dst.Size * q.Src.Size) / size;
                        if (at != Vector2.Zero) for (int i = 0; i < piece.Length; i++) piece[i] += at;
                        Slice();
                        RenderingServer.CanvasItemAddPolygon(layer.Id, piece, new[] { mul * q.Mul }, uvs, q.Tex.GetRid());
                        layer.Pages.Add(q.Tex);
                    }
                }
            }

            void Slice()
            {
                if (!sliced) RenderingServer.CanvasItemAddAnimationSlice(layer.Id, length, f / Fps, (f + 1) / Fps);
                sliced = true;
            }
        }
    }
}

public sealed partial class NativePictures
{
    readonly Dictionary<string, NativeSweep> sweeps = new();

    /// <summary>The symbol's moving pictures, those under a mask with its shape. A mask is taken as its outline's hull. With
    /// <paramref name="added"/> every part must be an added one: the caller draws them all into one additive layer.</summary>
    public NativeSweep Sweep(string symbol, bool added = false)
    {
        if (!sweeps.TryGetValue(symbol, out var s)) sweeps[symbol] = s = ReadSweep(symbol);
        if (added && s.Parts.Exists(p => !p.Add)) Fail(symbol + ": a picture that is not added");
        if (!preparing) foreach (var part in s.Parts) foreach (var p in part.Pictures)
        {
            if (!p.Ready) p.TakeTextures(Page);
            if (p.Left.Count > 0) Fail(symbol + ": " + p.Left[0]);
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
            var (scope, id, count) = (f.Scope, c.Id, 1);
            if (id < 0)         // a clip of the shared library, placed by its class: it has no script and plays its frames
            {
                if (FoundClass(c.Class) is not { } shared) { Fail(symbol + ": no class " + c.Class); continue; }
                (scope, id) = shared;
                count = Math.Max(1, (int?)scope.Symbol(id)?["timeline"]?["frames"] ?? 1);
            }
            var pictures = new NativePicture[count];
            for (int i = 0; i < count; i++)
            {
                var picture = pictures[i] = new NativePicture();
                new Walker { Owner = this, To = picture }.Symbol(scope, id, i, Transform2D.Identity, Transform2D.Identity, Colors.White, false, null, null, 0);
                if (picture.Left.Count > 0) Fail(symbol + ": " + picture.Left[0]);
            }
            s.Parts.Add(new NativeSweep.Part { Name = c.Name, Depth = c.Depth, Mask = c.Depth <= until ? mask : null, Pictures = pictures, First = c.First, Add = c.Add, Frames = FramesOf(c, s.Frames) });
        }
        return s;
    }

    /// <summary>The place and the colour a child has in each frame, up to its last.</summary>
    static (Transform2D, Color)[] FramesOf(Kid c, int count)
    {
        var frames = new (Transform2D, Color)[Math.Min(count - 1, c.Last) + 1];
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
        return frames;
    }

    readonly Dictionary<string, NativeSweep> tracks = new();

    /// <summary>How each child of the symbol moves and fades, for a canvas that steps through the frames itself. A child without a
    /// name that is one still picture comes with it; the others (<see cref="NativeSweep.Part.Pictures"/> null) the canvas draws.</summary>
    public NativeSweep Tracks(string symbol)
    {
        if (!tracks.TryGetValue(symbol, out var s)) tracks[symbol] = s = ReadTracks(symbol);
        if (!preparing) foreach (var p in s.Parts)
        {
            if (p.Pictures == null) continue;
            if (!p.Pictures[0].Ready) p.Pictures[0].TakeTextures(Page);
            if (p.Pictures[0].Left.Count > 0) Fail(symbol + ": " + p.Pictures[0].Left[0]);
        }
        return s;
    }

    NativeSweep ReadTracks(string symbol)
    {
        var s = new NativeSweep { Fps = art.Fps(movie, symbol) };
        if (Found(symbol) is not { } f || f.Scope.Symbol(f.Id) is not { } sym) { Fail("no symbol " + symbol); return s; }
        s.Frames = Math.Max(1, (int?)sym["timeline"]?["frames"] ?? 1);
        foreach (var c in Kids(sym))
        {
            NativePicture[] pictures = null;
            if (string.IsNullOrEmpty(c.Name) && c.Id >= 0 && ((int?)f.Scope.Symbol(c.Id)?["timeline"]?["frames"] ?? 1) == 1)
            {
                var picture = new NativePicture();
                new Walker { Owner = this, To = picture }.Symbol(f.Scope, c.Id, 0, Transform2D.Identity, Transform2D.Identity, Colors.White, false, null, null, 0);
                if (picture.Left.Count > 0) Fail(symbol + ": " + picture.Left[0]);
                pictures = new[] { picture };
            }
            s.Parts.Add(new NativeSweep.Part { Name = string.IsNullOrEmpty(c.Name) ? null : c.Name, Depth = c.Depth, Pictures = pictures, First = c.First, Add = c.Add, Frames = FramesOf(c, s.Frames) });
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
