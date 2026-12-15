namespace Ms2.Avm2.Flash;

/// <summary>
/// A script drawing (flash.display.Graphics) as the client keeps it: a port of GFx::DrawingContext
/// (sfr_gfx_06e.cpp:173-560). Coordinates are twips; every point is stored truncated to a whole twip, as the packed
/// shape encoder writes them (ShapeDataPackedEncoder, Multiplier 1, render_shapedata.h:909-960). Paths are recorded
/// into the open shape; <see cref="UpdateRenderNode"/> closes it into a finished shape (a TreeShape) the way the
/// client does before every bound, hit test and render, so the bounds, the hit test and the drawn mesh all read the
/// same finished shapes.
/// <para>Fills hit and draw even-odd per shape layer (HitTestFill @0x1425fd750); strokes are drawn as polylines with
/// round-joined bounds (ComputeBoundsFillAndStrokesSimplified, render_boundbox.h:231).</para>
/// <para>A gradient or bitmap fill is a <see cref="ComplexFill"/> on its fill or stroke style (CreateNewComplexFill
/// @0x1425feff0, CreateLineComplexFill @0x1425fee30, BeginBitmapFill @0x1425fe480); the style's own colour is 0.</para>
/// <para>STILL-OPEN: caps, joins and miter limits are not drawn (Godot polylines have butt ends); two different fills
/// of one layer that overlap are drawn one over the other, each even-odd, where the client tessellates the layer as a
/// whole.</para>
/// </summary>
public sealed class Drawing
{
    // DrawingContext::States (gfx_drawingcontext.h)
    const byte NewShapeFlag = 1, FreshLineStyle = 2, FreshFillStyle = 4, NeedEndPath = 8, NeedClosePath = 0x10, DirtyState = 0x80;
    const float FltMin = 1.17549435E-38f;

    /// <summary>A stroke style (StrokeStyleType): width in twips, ARGB colour, the hinting / scaling / cap / join flags
    /// and a gradient (lineGradientStyle) when it has one.</summary>
    public struct StrokeStyle { public float Width; public uint Argb; public uint Flags; public float Miter; public ComplexFill Fill; }
    /// <summary>One path: its styles (1-based into the style lists, 0 = none), start point and edges.</summary>
    public struct PathData { public bool NewLayer; public int Fill0, Fill1, Stroke, StartX, StartY, FirstEdge, EdgeCount; }
    /// <summary>A line (Quad false) or a quadratic curve to (X, Y) through the control point (Cx, Cy), whole twips.</summary>
    public struct EdgeData { public bool Quad; public int Cx, Cy, X, Y; }
    // a finished shape (TreeShape + ShapeMeshProvider): its paths and identity bounds
    struct Finished { public int FirstPath, PathCount; public float X1, Y1, X2, Y2; }

    readonly List<uint> fills = new();
    // the complex fill of each fill style (FillStyleType::pFill), null for a solid one
    readonly List<ComplexFill> fillComplex = new();
    readonly List<StrokeStyle> strokes = new();
    readonly List<PathData> paths = new();
    readonly List<EdgeData> edges = new();
    readonly List<Finished> finished = new();
    // the open shape (the PackedShape being written) starts at these indices
    int openPath, openStroke;
    byte states = NewShapeFlag;
    float ex, ey, stX = FltMin, stY = FltMin;
    int strokeStyle, fillStyle0, fillStyle1;
    uint fillColor;        // mFillStyle.Color (a complex fill leaves it 0)
    StrokeStyle lineStyle; // mLineStyle
    int lastX, lastY;      // ShapePosInfo::LastX / LastY

    /// <summary>Counts every change of the recorded paths; the mesh and a renderer redraw on a new value.</summary>
    public int Version { get; private set; }
    /// <summary>Any path recorded since the last clear (the drawing has something to bound, hit or draw).</summary>
    public bool HasPaths => paths.Count > 0;
    public IReadOnlyList<PathData> Paths => paths;
    public IReadOnlyList<EdgeData> Edges => edges;
    public IReadOnlyList<uint> FillStyles => fills;
    /// <summary>The gradient or bitmap of each fill style, null for a solid colour.</summary>
    public IReadOnlyList<ComplexFill> FillComplex => fillComplex;
    public IReadOnlyList<StrokeStyle> StrokeStyles => strokes;

    bool IsEmpty => paths.Count == openPath;

    // int(x * Multiplier): cvttss2si gives 0x80000000 for NaN and out-of-range values
    static int Twip(float v) => v is >= -2147483648f and < 2147483648f ? (int)v : int.MinValue;

    void Mutated() { states |= DirtyState; Version++; }

    // ---- DrawingContext ----

    /// <summary>DrawingContext::Clear @0x1425feb50.</summary>
    public void Clear()
    {
        fills.Clear(); fillComplex.Clear(); strokes.Clear(); paths.Clear(); edges.Clear(); finished.Clear();
        openPath = openStroke = 0;
        states = NewShapeFlag;
        ex = ey = 0;
        stX = stY = FltMin;
        strokeStyle = fillStyle0 = fillStyle1 = 0;
        Mutated();
    }

    /// <summary>DrawingContext::AcquirePath @0x1425fe1c0: ends the open path (closing a fill on a new shape).</summary>
    public bool AcquirePath(bool newShape)
    {
        if (IsEmpty) return false;
        states |= DirtyState;
        if (newShape && (states & NeedClosePath) != 0) FinishPath();
        if ((states & NeedEndPath) != 0) states &= unchecked((byte)~NeedEndPath);
        if (newShape) states |= NewShapeFlag; else states &= unchecked((byte)~NewShapeFlag);
        return true;
    }

    /// <summary>DrawingContext::BeginFill @0x1425fe860.</summary>
    public void BeginFill()
    {
        if ((states & NeedClosePath) != 0) EndFill();
        states |= NeedClosePath | FreshFillStyle;
    }

    /// <summary>DrawingContext::BeginSolidFill @0x1425fe8f0.</summary>
    public void BeginSolidFill(uint argb)
    {
        fillColor = argb;
        fills.Add(argb);
        fillComplex.Add(null);
        fillStyle0 = fills.Count;
        fillStyle1 = 0;
        BeginFill();
    }

    // SetNewFill @0x142600550: a new fill style of colour 0 (mFillStyle), its index
    int SetNewFill()
    {
        fillColor = 0;
        fills.Add(0);
        fillComplex.Add(null);
        fillStyle0 = fills.Count;
        fillStyle1 = 0;
        return fillStyle0;
    }

    /// <summary>DrawingContext::CreateNewComplexFill @0x1425feff0: a new fill style holding a new complex fill (the
    /// caller fills it in and begins the fill).</summary>
    public ComplexFill CreateNewComplexFill()
    {
        int idx = SetNewFill();
        var cf = new ComplexFill();
        fillComplex[idx - 1] = cf;
        return cf;
    }

    /// <summary>DrawingContext::CreateLineComplexFill @0x1425fee30: the line style (a new entry unless it was just set)
    /// takes a new complex fill.</summary>
    public ComplexFill CreateLineComplexFill()
    {
        if ((states & FreshLineStyle) == 0)
        {
            strokes.Add(lineStyle);
            strokeStyle = strokes.Count;
        }
        var cf = new ComplexFill();
        var ls = strokes[strokeStyle - 1];
        ls.Fill = cf;
        strokes[strokeStyle - 1] = ls;
        return cf;
    }

    /// <summary>
    /// DrawingContext::BeginBitmapFill @0x1425fe480: a new fill style drawing <paramref name="image"/> through the inverse
    /// of the matrix scaled to twips (sx shx tx / shy sy ty in pixels), repeated or clamped, filtered or point sampled.
    /// </summary>
    public void BeginBitmapFill(AsBitmapData image, bool repeat, bool smooth, float sx, float shx, float tx, float shy, float sy, float ty)
    {
        int idx = SetNewFill();
        var cf = new ComplexFill { Image = image, Repeat = repeat, Smooth = smooth };
        // m.AppendScaling(20) scales the translation too; ImageMatrix = m.GetInverse()
        (cf.Sx, cf.Shx, cf.Tx, cf.Shy, cf.Sy, cf.Ty) = ComplexFill.Inverse(sx * 20, shx * 20, tx * 20, shy * 20, sy * 20, ty * 20);
        fillComplex[idx - 1] = cf;
        BeginFill();
    }

    /// <summary>DrawingContext::ChangeLineStyle @0x1425fe950; <paramref name="width"/> in twips.</summary>
    public void ChangeLineStyle(float width, uint argb, bool hinting, uint scaling, uint caps, uint joins, float miter)
    {
        if ((argb & 0xFF000000) != 0)
        {
            if (width <= 0) width = 1.0f / 20.0f; // TwipsToPixels(1)
            if (!SameLineStyle(width, argb, hinting, scaling, caps, joins, miter))
            {
                AcquirePath(false);
                // SetLineStyle @0x1426004f0
                lineStyle = new StrokeStyle { Flags = (hinting ? 1u : 0u) | scaling | caps | joins, Width = width, Miter = miter, Argb = argb };
                strokes.Add(lineStyle);
                strokeStyle = strokes.Count;
                states |= FreshLineStyle;
            }
        }
        else if (!NoLine())
        {
            AcquirePath(false);
            // SetNoLine @0x1426005c0
            strokeStyle = 0;
            states &= unchecked((byte)~FreshLineStyle);
        }
    }

    // NoLine @0x1425ff820: the open shape has no stroke styles or none is set
    bool NoLine() => strokes.Count == openStroke || strokeStyle == 0;

    // SameLineStyle @0x1426003e0
    bool SameLineStyle(float width, uint argb, bool hinting, uint scaling, uint caps, uint joins, float miter)
    {
        if (strokes.Count == openStroke || strokeStyle == 0) return false;
        var ls = strokes[strokeStyle - 1];
        if (ls.Fill != null) return false;
        return ls.Argb == argb && Twip(ls.Width * 20) == Twip(width * 20)
            && ls.Flags == ((hinting ? 1u : 0u) | scaling | caps | joins) && Twip(ls.Miter * 20) == Twip(miter * 20);
    }

    /// <summary>DrawingContext::MoveTo @0x1425ff680.</summary>
    public void MoveTo(float x, float y)
    {
        if ((states & FreshFillStyle) == 0 && (states & NeedClosePath) != 0 && (ex != stX || ey != stY))
            LineTo(stX, stY);
        NewPath(x, y);
        stX = x;
        stY = y;
        states &= unchecked((byte)~FreshFillStyle);
    }

    /// <summary>DrawingContext::LineTo @0x1425ff590.</summary>
    public void LineTo(float x, float y)
    {
        if ((states & NeedEndPath) == 0) NewPath(ex, ey);
        int ix = Twip(x), iy = Twip(y);
        edges.Add(new EdgeData { X = ix, Y = iy });
        Grow();
        lastX = ix; lastY = iy;
        states &= unchecked((byte)~FreshLineStyle);
        ex = x;
        ey = y;
        Mutated();
    }

    /// <summary>DrawingContext::CurveTo @0x1425ff150.</summary>
    public void CurveTo(float cx, float cy, float ax, float ay)
    {
        if ((states & NeedEndPath) == 0) NewPath(ex, ey);
        int ix = Twip(ax), iy = Twip(ay);
        edges.Add(new EdgeData { Quad = true, Cx = Twip(cx), Cy = Twip(cy), X = ix, Y = iy });
        Grow();
        lastX = ix; lastY = iy;
        states &= unchecked((byte)~FreshLineStyle);
        ex = ax;
        ey = ay;
        Mutated();
    }

    void Grow() { var p = paths[^1]; p.EdgeCount++; paths[^1] = p; }

    // NewPath @0x1425ff780
    void NewPath(float x, float y)
    {
        AcquirePath((states & NewShapeFlag) != 0);
        lastX = Twip(x); lastY = Twip(y);
        paths.Add(new PathData
        {
            NewLayer = (states & NewShapeFlag) != 0, Fill0 = fillStyle0, Fill1 = fillStyle1, Stroke = strokeStyle,
            StartX = lastX, StartY = lastY, FirstEdge = edges.Count,
        });
        states &= unchecked((byte)~NewShapeFlag);
        states |= NeedEndPath;
        ex = x;
        ey = y;
        Mutated();
    }

    /// <summary>DrawingContext::EndFill @0x1425ff3e0.</summary>
    public void EndFill()
    {
        FinishPath();
        fillStyle0 = fillStyle1 = 0;
        stX = stY = FltMin;
    }

    // FinishPath @0x1425ff460: a fill path is closed back to its start
    void FinishPath()
    {
        if ((states & NeedClosePath) == 0) return;
        states &= unchecked((byte)~NeedClosePath);
        if (ex != stX || ey != stY) LineTo(stX, stY);
    }

    /// <summary>
    /// DrawingContext::UpdateRenderNode @0x1426006a0: the open shape becomes a finished one (its fill closed) and an
    /// open fill or line style goes on in a new shape. The client runs it before every bound (ComputeBound
    /// @0x1425fec60), hit test (DefPointTestLocal @0x1425ff270) and render.
    /// </summary>
    public void UpdateRenderNode()
    {
        states &= unchecked((byte)~DirtyState);
        if (IsEmpty) return;
        int stroke = strokeStyle, fill0 = fillStyle0;
        AcquirePath(true);
        var f = new Finished { FirstPath = openPath, PathCount = paths.Count - openPath };
        ShapeBounds(ref f);
        finished.Add(f);
        openPath = paths.Count;
        openStroke = strokes.Count;
        if (fill0 != 0)
        {
            // mFillStyle: a complex fill goes on as colour 0 without its gradient or bitmap
            fills.Add(fillColor);
            fillComplex.Add(null);
            fillStyle0 = fills.Count;
            BeginFill();
        }
        if (stroke != 0)
        {
            strokes.Add(lineStyle);
            strokeStyle = strokes.Count;
            states |= FreshLineStyle;
        }
        Version++;
    }

    /// <summary>Copies another drawing (Graphics.copyFrom has no client native; the paths and state are taken over).</summary>
    public void CopyFrom(Drawing o)
    {
        fills.Clear(); fills.AddRange(o.fills);
        fillComplex.Clear(); fillComplex.AddRange(o.fillComplex);
        strokes.Clear(); strokes.AddRange(o.strokes);
        paths.Clear(); paths.AddRange(o.paths);
        edges.Clear(); edges.AddRange(o.edges);
        finished.Clear(); finished.AddRange(o.finished);
        openPath = o.openPath; openStroke = o.openStroke; states = o.states;
        ex = o.ex; ey = o.ey; stX = o.stX; stY = o.stY;
        strokeStyle = o.strokeStyle; fillStyle0 = o.fillStyle0; fillStyle1 = o.fillStyle1;
        fillColor = o.fillColor; lineStyle = o.lineStyle; lastX = o.lastX; lastY = o.lastY;
        Mutated();
    }

    // ---- bounds ----

    static void Expand(ref Finished b, float x, float y)
    {
        if (x < b.X1) b.X1 = x;
        if (x > b.X2) b.X2 = x;
        if (y < b.Y1) b.Y1 = y;
        if (y > b.Y2) b.Y2 = y;
    }

    // ExpandBoundsToPath (render_boundbox.h:23): the points and the curve extrema
    void PathBounds(in PathData p, ref Finished b)
    {
        float lx = p.StartX, ly = p.StartY;
        Expand(ref b, lx, ly);
        for (int e = p.FirstEdge, end = p.FirstEdge + p.EdgeCount; e < end; e++)
        {
            var d = edges[e];
            if (d.Quad)
            {
                float cx = d.Cx, cy = d.Cy, ax = d.X, ay = d.Y;
                float t = QuadExtremum(lx, cx, ax);
                if (t > 0 && t < 1) Expand(ref b, QuadAt(lx, cx, ax, t), QuadAt(ly, cy, ay, t));
                t = QuadExtremum(ly, cy, ay);
                if (t > 0 && t < 1) Expand(ref b, QuadAt(lx, cx, ax, t), QuadAt(ly, cy, ay, t));
            }
            lx = d.X; ly = d.Y;
            Expand(ref b, lx, ly);
        }
    }

    // Math2D::QuadCurveExtremum (render_math2d.h:44)
    static float QuadExtremum(float x1, float x2, float x3)
    {
        float den = 2 * x2 - x1 - x3;
        return den == 0 ? -1 : (x2 - x1) / den;
    }

    // Math2D::PointOnQuadCurve (render_math2d.h:14), one coordinate
    static float QuadAt(float x1, float x2, float x3, float t)
    {
        float a = x1 + t * (x2 - x1), b = x2 + t * (x3 - x2);
        return a + t * (b - a);
    }

    // ComputeBoundsFillAndStrokesSimplified (render_boundbox.h:231): the outer fill paths, then every stroked path
    // grown by half its width (round joins and caps)
    void ShapeBounds(ref Finished f)
    {
        f.X1 = f.Y1 = 1e30f; f.X2 = f.Y2 = -1e30f;
        int end = f.FirstPath + f.PathCount;
        for (int i = f.FirstPath; i < end; i++)
        {
            var p = paths[i];
            if ((p.Fill0 == 0) != (p.Fill1 == 0)) PathBounds(p, ref f);
        }
        if (strokes.Count == openStroke) return; // the shape has no stroke styles
        for (int i = f.FirstPath; i < end; i++)
        {
            var p = paths[i];
            if (p.Stroke == 0) continue;
            var s = new Finished { X1 = 1e30f, Y1 = 1e30f, X2 = -1e30f, Y2 = -1e30f };
            PathBounds(p, ref s);
            if (s.X2 >= s.X1 && s.Y2 >= s.Y1)
            {
                float w = strokes[p.Stroke - 1].Width / 2;
                Expand(ref f, s.X1 - w, s.Y1 - w);
                Expand(ref f, s.X2 + w, s.Y2 + w);
            }
        }
    }

    /// <summary>DrawingContext::ComputeBound @0x1425fec60 in pixels: the union of the finished shapes' bounds, none
    /// when nothing filled or stroked was drawn.</summary>
    public RectD Bounds
    {
        get
        {
            UpdateRenderNode();
            if (finished.Count == 0) return RectD.None;
            float x1 = 1e30f, y1 = 1e30f, x2 = -1e30f, y2 = -1e30f;
            foreach (var f in finished)
            {
                x1 = f.X1 < x1 ? f.X1 : x1; y1 = f.Y1 < y1 ? f.Y1 : y1;
                x2 = f.X2 > x2 ? f.X2 : x2; y2 = f.Y2 > y2 ? f.Y2 : y2;
            }
            if (!(x2 >= x1 && y2 >= y1)) return RectD.None;
            float px1 = x1 / 20f, py1 = y1 / 20f, px2 = x2 / 20f, py2 = y2 / 20f;
            return new RectD(px1, py1, (double)px2 - px1, (double)py2 - py1);
        }
    }

    // ---- hit test ----

    /// <summary>
    /// DrawingContext::DefPointTestLocal @0x1425ff270 at a point in pixels: the first finished shape whose bounds hold
    /// the point decides, by its fill (HitTestFill) when <paramref name="testShape"/> is set, else by the bounds. Strokes
    /// do not hit, as in the client.
    /// </summary>
    public bool PointTest(double x, double y, bool testShape)
    {
        UpdateRenderNode();
        float px = (float)(x * 20.0), py = (float)(y * 20.0);
        foreach (var f in finished)
        {
            if (px <= f.X2 && px >= f.X1 && py <= f.Y2 && py >= f.Y1)
                return !testShape || HitTestFill(f, px, py);
        }
        return false;
    }

    // HitTestFill @0x1425fd750 (sfr_gfx_06e.cpp:49): even-odd crossings of the outer paths, layer by layer
    bool HitTestFill(in Finished f, float x, float y)
    {
        int count = 0;
        for (int i = f.FirstPath, end = f.FirstPath + f.PathCount; i < end; i++)
        {
            var p = paths[i];
            if (p.NewLayer)
            {
                if (count != 0) return true;
                count = 0;
            }
            if ((p.Fill0 == 0) == (p.Fill1 == 0)) continue;
            float lx = p.StartX, ly = p.StartY;
            for (int e = p.FirstEdge, ee = p.FirstEdge + p.EdgeCount; e < ee; e++)
            {
                var d = edges[e];
                if (!d.Quad)
                {
                    float x1 = lx, y1 = ly, x2 = d.X, y2 = d.Y;
                    if (y1 > y2) { (x1, x2) = (x2, x1); (y1, y2) = (y2, y1); }
                    if (y >= y1 && y < y2 && Cross(x1, y1, x2, y2, x, y) > 0) count ^= 1;
                }
                else count = CheckQuadraticIntersection(count, lx, ly, d.Cx, d.Cy, d.X, d.Y, x, y);
                lx = d.X; ly = d.Y;
            }
        }
        return count != 0;
    }

    // Math2D::CrossProduct (render_math2d.h:77)
    static float Cross(float x1, float y1, float x2, float y2, float x, float y) => (x - x2) * (y2 - y1) - (y - y2) * (x2 - x1);

    // CheckQuadraticIntersection @0x14267a680 (sfr_render_05g.cpp:277)
    internal static int CheckQuadraticIntersection(int count, float x1, float y1, float x2, float y2, float x3, float y3, float x, float y)
    {
        if (y1 > y3) { (x1, x3) = (x3, x1); (y1, y3) = (y3, y1); }
        if (CheckQuadIntersection(x1, y1, x2, y2, x3, y3, x, y)) count ^= 1;
        return count;
    }

    // CheckQuadIntersection @0x14267a420: split at the y extremum into two monotonic halves
    static bool CheckQuadIntersection(float x1, float y1, float x2, float y2, float x3, float y3, float x, float y)
    {
        if (y2 >= y1 && y3 >= y2) return CheckMonoQuadIntersection(x1, y1, x2, y2, x3, y3, x, y);
        float den = 2 * y2 - y1 - y3;
        float t = den == 0 ? -1.0f : (y2 - y1) / den;
        // SubdivideQuadCurve (render_hittest.h:84)
        float x12 = x1 + t * (x2 - x1), y12 = y1 + t * (y2 - y1);
        float x23 = x2 + t * (x3 - x2), y23 = y2 + t * (y3 - y2);
        float x123 = x12 + t * (x23 - x12), y123 = y12 + t * (y23 - y12);
        float ax1 = x1, ay1 = y1, ax3 = x123, ay3 = y123;
        if (ay1 > ay3) { (ax1, ax3) = (ax3, ax1); (ay1, ay3) = (ay3, ay1); }
        float bx1 = x123, by1 = y123, bx3 = x3, by3 = y3;
        if (by1 > by3) { (bx1, bx3) = (bx3, bx1); (by1, by3) = (by3, by1); }
        return CheckMonoQuadIntersection(ax1, ay1, x12, y12, ax3, ay3, x, y)
             ^ CheckMonoQuadIntersection(bx1, by1, x23, y23, bx3, by3, x, y);
    }

    // CheckMonoQuadIntersection @0x14267a1d0
    static bool CheckMonoQuadIntersection(float x1, float y1, float x2, float y2, float x3, float y3, float x, float y)
    {
        if (!(y >= y1 && y < y3)) return false;
        bool r1 = Cross(x1, y1, x2, y2, x, y) > 0, r2 = Cross(x2, y2, x3, y3, x, y) > 0, r3 = Cross(x1, y1, x3, y3, x, y) > 0;
        if (r1 & r2 & r3) return true;
        if (!r1 & !r2 & !r3) return false;
        float den = y1 - 2 * y2 + y3;
        float t = -1;
        if (den == 0)
        {
            den = y3 - y1;
            if (den != 0) t = (y - y1) / den;
        }
        else
        {
            t = -y1 * (y3 - y) + y2 * y2 - 2 * y * y2 + y * y3;
            t = t > 0 ? MathF.Sqrt(t) : 0;
            t = (t + y1 - y2) / den;
        }
        // CalcPointOnQuadCurve1D
        float a = x1 + t * (x2 - x1), b = x2 + t * (x3 - x2);
        return a + t * (b - a) < x;
    }

    // ---- mesh ----

    DrawingMesh mesh;
    int meshVersion = -1;

    /// <summary>
    /// The drawing as triangles and polylines in pixels, rebuilt only when <see cref="Version"/> moved, so a static
    /// drawing tessellates once. Order per shape layer as ShapeMeshProvider::createDrawLayers (@0x14262fe10): the fills
    /// first (each fill style in order of first use, even-odd), then each stroke style in order of first use.
    /// </summary>
    public DrawingMesh Mesh()
    {
        UpdateRenderNode();
        if (mesh != null && meshVersion == Version) return mesh;
        mesh = MeshBuilder.Build(this);
        meshVersion = Version;
        return mesh;
    }

    internal int FinishedCount => finished.Count;
    internal (int First, int Count) FinishedPaths(int i) => (finished[i].FirstPath, finished[i].PathCount);

    static void DescribeFill(System.Text.StringBuilder sb, ComplexFill cf)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (cf.Gradient is { } g)
        {
            sb.Append('[').Append(g.Type).Append(g.LinearRGB ? " linearRGB" : "");
            if (g.Type == GradientType.FocalPoint) sb.Append(" focal ").Append(g.FocalRatio.ToString("0.###", inv));
            for (int i = 0; i < g.RecordCount; i++) sb.Append(' ').Append(g.Ratios[i]).Append(':').Append(g.Colors[i].ToString("x8"));
        }
        else sb.Append("[bitmap").Append(cf.Repeat ? " repeat" : "").Append(cf.Smooth ? " smooth" : "");
        sb.Append(" m ").AppendJoin(' ', new[] { cf.Sx, cf.Shx, cf.Tx, cf.Shy, cf.Sy, cf.Ty }.Select(v => v.ToString("0.#######", inv))).Append(']');
    }

    /// <summary>A text form of the recorded paths (twips), for tests and sync checks.</summary>
    public string Describe()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in paths)
        {
            sb.Append(p.NewLayer ? "| " : "").Append("f").Append(p.Fill0 == 0 ? "-" : fills[p.Fill0 - 1].ToString("x8"));
            if (p.Fill0 != 0 && fillComplex[p.Fill0 - 1] is { } cf) DescribeFill(sb, cf);
            sb.Append(" s").Append(p.Stroke == 0 ? "-" : $"{strokes[p.Stroke - 1].Argb:x8}/{strokes[p.Stroke - 1].Width:0.##}");
            if (p.Stroke != 0 && strokes[p.Stroke - 1].Fill is { } sf) DescribeFill(sb, sf);
            sb.Append(" M").Append(p.StartX).Append(',').Append(p.StartY);
            for (int e = p.FirstEdge; e < p.FirstEdge + p.EdgeCount; e++)
            {
                var d = edges[e];
                if (d.Quad) sb.Append(" Q").Append(d.Cx).Append(',').Append(d.Cy).Append(' ').Append(d.X).Append(',').Append(d.Y);
                else sb.Append(" L").Append(d.X).Append(',').Append(d.Y);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>A drawing's mesh in pixels: fill triangles (three points each) and stroke polylines, in draw order.</summary>
public sealed class DrawingMesh
{
    /// <summary>One draw: a fill's triangles or one stroked path's polyline, a range of <see cref="Points"/>.</summary>
    public struct Part
    {
        public bool Stroke;
        /// <summary>The style's colour (0 for a gradient or bitmap one).</summary>
        public uint Argb;
        /// <summary>The style's gradient or bitmap, null for a solid colour.</summary>
        public ComplexFill Fill;
        /// <summary>Anything to draw: a complex fill, or a colour with alpha.</summary>
        public readonly bool Drawn => Fill != null || (Argb >> 24) != 0;
        /// <summary>The stroke width in pixels (the client's hairline width below a pixel).</summary>
        public float Width;
        public int First, Count;
    }
    /// <summary>x, y pairs.</summary>
    public float[] Points = Array.Empty<float>();
    public Part[] Parts = Array.Empty<Part>();
}

/// <summary>Flattens the finished shapes of a <see cref="Drawing"/> and tessellates their fills even-odd.</summary>
static class MeshBuilder
{
    // curves are cut until a chord is within this many twips of the curve
    const float Tolerance = 1f;
    // past this many fill segments in one style, crossings are not split (quadratic pair search)
    const int MaxCrossingSegments = 1024;

    public static DrawingMesh Build(Drawing d)
    {
        var pts = new List<float>();
        var parts = new List<DrawingMesh.Part>();
        var segs = new List<float>();
        var line = new List<float>();
        var paths = d.Paths;
        for (int s = 0; s < d.FinishedCount; s++)
        {
            var (first, count) = d.FinishedPaths(s);
            int end = first + count;
            for (int a = first; a < end;)
            {
                int b = a + 1;
                while (b < end && !paths[b].NewLayer) b++;
                // the fills of the layer, one style at a time in order of first use
                for (int i = a; i < b; i++)
                {
                    int style = FillOf(paths[i]);
                    if (style == 0 || Seen(paths, a, i, style, false)) continue;
                    segs.Clear();
                    for (int j = i; j < b; j++)
                    {
                        if (FillOf(paths[j]) != style) continue;
                        line.Clear();
                        Flatten(d, paths[j], line);
                        for (int k = 2; k < line.Count; k += 2) AddSeg(segs, line[k - 2], line[k - 1], line[k], line[k + 1]);
                    }
                    int start = pts.Count / 2;
                    Tessellate(segs, pts);
                    if (pts.Count / 2 > start)
                        parts.Add(new DrawingMesh.Part { Argb = d.FillStyles[style - 1], Fill = d.FillComplex[style - 1], First = start, Count = pts.Count / 2 - start });
                }
                // then each stroke style, a polyline per path
                for (int i = a; i < b; i++)
                {
                    int style = paths[i].Stroke;
                    if (style == 0 || Seen(paths, a, i, style, true)) continue;
                    var ss = d.StrokeStyles[style - 1];
                    for (int j = i; j < b; j++)
                    {
                        if (paths[j].Stroke != style || paths[j].EdgeCount == 0) continue;
                        line.Clear();
                        Flatten(d, paths[j], line);
                        int start = pts.Count / 2;
                        foreach (var v in line) pts.Add(v / 20f);
                        parts.Add(new DrawingMesh.Part { Stroke = true, Argb = ss.Argb, Fill = ss.Fill, Width = ss.Width / 20f, First = start, Count = line.Count / 2 });
                    }
                }
                a = b;
            }
        }
        return new DrawingMesh { Points = pts.ToArray(), Parts = parts.ToArray() };
    }

    // the fill a path draws (HitTestFill and the bounds take only paths with one side filled)
    static int FillOf(in Drawing.PathData p) => (p.Fill0 == 0) == (p.Fill1 == 0) ? 0 : p.Fill0 != 0 ? p.Fill0 : p.Fill1;

    static bool Seen(IReadOnlyList<Drawing.PathData> paths, int from, int to, int style, bool stroke)
    {
        for (int i = from; i < to; i++)
            if ((stroke ? paths[i].Stroke : FillOf(paths[i])) == style) return true;
        return false;
    }

    // the path's points in twips, curves cut into chords
    static void Flatten(Drawing d, in Drawing.PathData p, List<float> o)
    {
        float lx = p.StartX, ly = p.StartY;
        o.Add(lx); o.Add(ly);
        for (int e = p.FirstEdge, end = p.FirstEdge + p.EdgeCount; e < end; e++)
        {
            var g = d.Edges[e];
            float x = g.X, y = g.Y;
            if (g.Quad)
            {
                float cx = g.Cx, cy = g.Cy;
                float ddx = lx - 2 * cx + x, ddy = ly - 2 * cy + y;
                int n = (int)MathF.Ceiling(MathF.Sqrt(MathF.Sqrt(ddx * ddx + ddy * ddy) / (4 * Tolerance)));
                n = n < 1 || n > 64 ? (n < 1 ? 1 : 64) : n; // NaN casts land below 1
                for (int k = 1; k < n; k++)
                {
                    float t = (float)k / n, u = 1 - t;
                    o.Add(u * u * lx + 2 * u * t * cx + t * t * x);
                    o.Add(u * u * ly + 2 * u * t * cy + t * t * y);
                }
            }
            o.Add(x); o.Add(y);
            lx = x; ly = y;
        }
    }

    static void AddSeg(List<float> s, float x0, float y0, float x1, float y1)
    {
        if (!(y0 != y1)) return; // horizontal (or NaN) edges cross no scanline
        if (y0 > y1) { (x0, x1) = (x1, x0); (y0, y1) = (y1, y0); }
        s.Add(x0); s.Add(y0); s.Add(x1); s.Add(y1);
    }

    /// <summary>
    /// Even-odd fill of a set of segments (twips, y0 &lt; y1) as trapezoids between the distinct heights of the end
    /// points and crossings; within a band the segments do not cross, so sorted by x they pair into filled spans. The
    /// spans match the HitTestFill parity: a point is inside when an odd number of segments lies to its left.
    /// </summary>
    static void Tessellate(List<float> s, List<float> o)
    {
        int n = s.Count / 4;
        if (n < 2) return;
        var ys = new List<float>(n * 2);
        for (int i = 0; i < n; i++) { ys.Add(s[i * 4 + 1]); ys.Add(s[i * 4 + 3]); }
        if (n <= MaxCrossingSegments)
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double ax0 = s[i * 4], ay0 = s[i * 4 + 1], ax1 = s[i * 4 + 2], ay1 = s[i * 4 + 3];
                    double bx0 = s[j * 4], by0 = s[j * 4 + 1], bx1 = s[j * 4 + 2], by1 = s[j * 4 + 3];
                    if (ay1 <= by0 || by1 <= ay0) continue;
                    double rx = ax1 - ax0, ry = ay1 - ay0, qx = bx1 - bx0, qy = by1 - by0;
                    double den = rx * qy - ry * qx;
                    if (den == 0) continue;
                    double ta = ((bx0 - ax0) * qy - (by0 - ay0) * qx) / den, tb = ((bx0 - ax0) * ry - (by0 - ay0) * rx) / den;
                    if (ta > 0 && ta < 1 && tb > 0 && tb < 1) ys.Add((float)(ay0 + ta * ry));
                }
        ys.Sort();
        var xa = new float[n]; var xb = new float[n]; var xm = new float[n];
        for (int k = 0; k + 1 < ys.Count; k++)
        {
            float y0 = ys[k], y1 = ys[k + 1];
            if (!(y1 > y0)) continue;
            float ym = (y0 + y1) * 0.5f;
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                float sy0 = s[i * 4 + 1], sy1 = s[i * 4 + 3];
                if (!(sy0 <= ym && ym < sy1)) continue;
                float sx0 = s[i * 4], sx1 = s[i * 4 + 2];
                double k0 = (y0 - sy0) / (double)(sy1 - sy0), k1 = (y1 - sy0) / (double)(sy1 - sy0), km = (ym - sy0) / (double)(sy1 - sy0);
                float a = (float)(sx0 + (sx1 - sx0) * k0), b = (float)(sx0 + (sx1 - sx0) * k1), c = (float)(sx0 + (sx1 - sx0) * km);
                // insertion by the middle x
                int at = m++;
                while (at > 0 && xm[at - 1] > c) { xa[at] = xa[at - 1]; xb[at] = xb[at - 1]; xm[at] = xm[at - 1]; at--; }
                xa[at] = a; xb[at] = b; xm[at] = c;
            }
            for (int i = 0; i + 1 < m; i += 2)
            {
                float l0 = xa[i] / 20f, r0 = xa[i + 1] / 20f, l1 = xb[i] / 20f, r1 = xb[i + 1] / 20f, py0 = y0 / 20f, py1 = y1 / 20f;
                if (r0 > l0) { Tri(o, l0, py0, r0, py0, r1, py1); }
                if (r1 > l1) { Tri(o, l0, py0, r1, py1, l1, py1); }
            }
        }
    }

    static void Tri(List<float> o, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        o.Add(x0); o.Add(y0); o.Add(x1); o.Add(y1); o.Add(x2); o.Add(y2);
    }
}
