using Godot;
using Ms2.Swf;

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
        /// <summary>The shape it shows through in convex pieces, null for a picture no mask covers.</summary>
        public Vector2[][] Mask;
        /// <summary>What it shows: one picture, or those of a clip with frames of its own, which plays from the frame it comes in on; null in a
        /// track the canvas draws itself (<see cref="NativePictures.Tracks"/>).</summary>
        public NativePicture[] Pictures;
        public int First;
        public NativePicture At(int frame) => Pictures[Pictures.Length == 1 ? 0 : Math.Max(0, frame - First) % Pictures.Length];
        public bool Add;
        public (Transform2D Xf, Color Mul)[] Frames;
        /// <summary>What each frame adds to the picture's colours, null when none does. <see cref="Draw"/> has no use for it: a canvas
        /// item's colour only multiplies.</summary>
        public Color[] Adds;
    }

    public readonly List<Part> Parts = new();
    public int Frames;
    public double Fps;

    /// <summary>One frame alone, for a clip that plays once: the pictures no mask covers.</summary>
    public void DrawFrame(DrawLayer layer, int frame, Vector2 at = default)
    {
        foreach (var part in Parts)
            if (part.Mask == null && frame < part.Frames.Length) DrawPart(layer, part, frame, part.At(frame), at);
    }

    /// <summary>One child in one frame of the clip, cut to its mask, showing <paramref name="picture"/>: a canvas that steps through the
    /// clip itself says which frame the child's own clip is in. <paramref name="before"/> comes ahead of each piece that is drawn.</summary>
    public static void DrawPart(DrawLayer layer, Part part, int frame, NativePicture picture, Vector2 at = default, Action before = null)
    {
        var (xf, mul) = part.Frames[frame];
        if (mul.A <= 0) return;
        foreach (var q in picture.Quads)
        {
            if (q.Tex == null) continue;
            var to = q.Turned ? xf * q.Xf : xf;
            if (part.Mask == null)
            {
                before?.Invoke();
                RenderingServer.CanvasItemAddSetTransform(layer.Id, new Transform2D(to.X, to.Y, to.Origin + at));
                q.Tex.DrawRectRegion(layer.Id, q.Dst, q.Src, mul * q.Mul);
                RenderingServer.CanvasItemAddSetTransform(layer.Id, Transform2D.Identity);
                layer.Pages.Add(q.Tex);
                continue;
            }
            var corners = new[] { to * q.Dst.Position, to * new Vector2(q.Dst.End.X, q.Dst.Position.Y), to * q.Dst.End, to * new Vector2(q.Dst.Position.X, q.Dst.End.Y) };
            foreach (var shape in part.Mask) foreach (var piece in Geometry2D.IntersectPolygons(corners, shape))
            {
                if (piece.Length < 3) continue;
                var back = to.AffineInverse();
                var size = q.Tex.GetSize();
                var uvs = new Vector2[piece.Length];
                for (int i = 0; i < piece.Length; i++)
                    uvs[i] = (q.Src.Position + (back * piece[i] - q.Dst.Position) / q.Dst.Size * q.Src.Size) / size;
                if (at != Vector2.Zero) for (int i = 0; i < piece.Length; i++) piece[i] += at;
                before?.Invoke();
                RenderingServer.CanvasItemAddPolygon(layer.Id, piece, new[] { mul * q.Mul }, uvs, q.Tex.GetRid());
                layer.Pages.Add(q.Tex);
            }
        }
    }

    /// <summary>Issues every frame into <paramref name="layer"/>, moved by <paramref name="at"/>; with <paramref name="add"/> only the
    /// parts of that blend mode, with <paramref name="child"/> only the child of that name.</summary>
    public void Draw(DrawLayer layer, Vector2 at = default, bool? add = null, string child = null)
    {
        double length = Frames / Fps;
        bool sliced = false;
        int f = 0;
        Action slice = () =>
        {
            if (!sliced) RenderingServer.CanvasItemAddAnimationSlice(layer.Id, length, f / Fps, (f + 1) / Fps);
            sliced = true;
        };
        for (; f < Frames; f++)
        {
            sliced = false;
            foreach (var part in Parts)
                if (f < part.Frames.Length && (add == null || part.Add == add) && (child == null || part.Name == child))
                    DrawPart(layer, part, f, part.At(f), at, slice);
        }
    }
}

public sealed partial class NativePictures
{
    readonly Dictionary<string, NativeSweep> sweeps = new();

    /// <summary>The symbol's moving pictures, those under a mask with its shape (<see cref="Outline"/>). With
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
        if (Found(symbol) is not { } f || f.Scope.Read(f.Id) is not { } sym) { Fail("no symbol " + symbol); return s; }
        s.Frames = Math.Max(1, sym.Frames);
        Vector2[][] mask = null;
        int over = -1, until = -1;
        foreach (var c in sym.Children)
        {
            if (c.Clip >= 0) { mask = Outline(f.Scope.Read(c.Id), NativeArt.Matrix(c.Place)); (over, until) = (c.Depth, c.Clip); continue; }
            var (scope, id, count) = (f.Scope, c.Id, 1);
            if (id < 0)         // a clip of the shared library, placed by its class: it has no script and plays its frames
            {
                if (FoundClass(c.Class) is not { } shared) { Fail(symbol + ": no class " + c.Class); continue; }
                (scope, id) = shared;
                count = Math.Max(1, scope.Read(id)?.Frames ?? 1);
            }
            var pictures = new NativePicture[count];
            for (int i = 0; i < count; i++)
            {
                var picture = pictures[i] = new NativePicture();
                // its own scale goes along for a picture with a grid, whose corners that scale leaves as they are
                Walk(new Walker { Owner = this, To = picture }, scope, id, i, Transform2D.Identity, NativeArt.Matrix(c.Place));
                if (picture.Left.Count > 0) Fail(symbol + ": " + picture.Left[0]);
            }
            var (frames, adds) = FramesOf(c, s.Frames);
            s.Parts.Add(new NativeSweep.Part { Name = c.Name, Depth = c.Depth, Mask = c.Depth > over && c.Depth <= until ? mask : null, Pictures = pictures, First = c.First, Add = c.Blend == 8, Frames = frames, Adds = adds });
        }
        return s;
    }

    /// <summary>The place and the colour a child has in each frame, up to its last, and what each adds to the colours
    /// (<see cref="NativeSweep.Part.Adds"/>).</summary>
    static ((Transform2D, Color)[] Frames, Color[] Adds) FramesOf(LayoutSymbol.Child c, int count)
    {
        var frames = new (Transform2D, Color)[Math.Min(count - 1, c.Last) + 1];
        Color[] adds = null;
        var none = new Color(0, 0, 0, 0);
        var (xf, col, plus, shown) = (NativeArt.Matrix(c.Place), NativeArt.Mul(c.Color), NativeArt.Plus(c.Color), c.Visible);
        int next = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            for (; next < c.Moves.Length && c.Moves[next].Frame <= i; next++)
            {
                if (c.Moves[next].Place is { } mx) xf = NativeArt.Matrix(mx);
                if (c.Moves[next].Color is { } mc) (col, plus) = (NativeArt.Mul(mc), NativeArt.Plus(mc));
                if (c.Moves[next].Visible is { } v) shown = v;
            }
            frames[i] = (xf, i < c.First || !shown ? Colors.Transparent : col);
            if (plus != none) (adds ??= new Color[frames.Length])[i] = plus;
        }
        return (frames, adds);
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
        if (Found(symbol) is not { } f || f.Scope.Read(f.Id) is not { } sym) { Fail("no symbol " + symbol); return s; }
        s.Frames = Math.Max(1, sym.Frames);
        foreach (var c in sym.Children)
        {
            if (c.Clip >= 0) continue;          // a mask shows nothing itself; the canvas clips
            NativePicture[] pictures = null;
            if (string.IsNullOrEmpty(c.Name) && c.Id >= 0 && (f.Scope.Read(c.Id)?.Frames ?? 1) <= 1)
            {
                var picture = new NativePicture();
                Walk(new Walker { Owner = this, To = picture }, f.Scope, c.Id, 0, Transform2D.Identity);
                if (picture.Left.Count > 0) Fail(symbol + ": " + picture.Left[0]);
                pictures = new[] { picture };
            }
            var (frames, adds) = FramesOf(c, s.Frames);
            s.Parts.Add(new NativeSweep.Part { Name = string.IsNullOrEmpty(c.Name) ? null : c.Name, Depth = c.Depth, Pictures = pictures, First = c.First, Add = c.Blend == 8, Frames = frames, Adds = adds });
        }
        return s;
    }

    /// <summary>A mask's shape in convex or simple pieces: the hull of its outline, which has far fewer corners than the outline's pixel
    /// steps. A frame is taken as the four sides round its hole, a single outline that leaves much of its hull free (the plus of a pad's
    /// cross button) as it is.</summary>
    static Vector2[][] Outline(LayoutSymbol shape, Transform2D xf)
    {
        var all = new List<Vector2>();
        var paths = shape?.Paths ?? [];
        float filled = 0;
        foreach (var p in paths)
        {
            int first = all.Count;
            foreach (var at in Points(p)) all.Add(xf * at);
            filled += Area(all, first);
        }
        var hull = Open(Geometry2D.ConvexHull(all.ToArray()));
        float full = Area(hull, 0);
        if (filled < full / 2) return Sides(hull, all);
        return new[] { paths.Length == 1 && filled < full * 0.85f ? Open(all.ToArray()) : hull };

        // closed: its first point is its last again
        static Vector2[] Open(Vector2[] line) => line.Length > 1 && line[0] == line[^1] ? line[..^1] : line;
    }

    static float Area(IReadOnlyList<Vector2> points, int first)
    {
        float twice = 0;
        for (int i = first; i < points.Count; i++) twice += points[i].Cross(points[i + 1 < points.Count ? i + 1 : first]);
        return Math.Abs(twice) / 2;
    }

    /// <summary>The sides of a frame: its outline cut along the hole, whose points are those away from the outline.</summary>
    static Vector2[][] Sides(Vector2[] hull, List<Vector2> all)
    {
        const float Far = 5000;
        Rect2? hole = null;
        foreach (var p in all)
        {
            float near = float.MaxValue;
            for (int i = 0; i < hull.Length; i++)
                near = Math.Min(near, p.DistanceTo(Geometry2D.GetClosestPointToSegment(p, hull[i], hull[(i + 1) % hull.Length])));
            if (near > 1) hole = hole?.Expand(p) ?? new Rect2(p, Vector2.Zero);
        }
        if (hole is not { } h) return new[] { hull };
        var sides = new List<Vector2[]>();
        foreach (var side in new[] { new Rect2(-Far, -Far, h.Position.X + Far, 2 * Far), new Rect2(h.End.X, -Far, Far, 2 * Far),
            new Rect2(h.Position.X, -Far, h.Size.X, h.Position.Y + Far), new Rect2(h.Position.X, h.End.Y, h.Size.X, Far) })
            sides.AddRange(Geometry2D.IntersectPolygons(hull, new[] { side.Position, new(side.End.X, side.Position.Y), side.End, new(side.Position.X, side.End.Y) }));
        return sides.ToArray();
    }
}
