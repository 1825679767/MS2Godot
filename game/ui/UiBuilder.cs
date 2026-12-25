using System.Text.Json.Nodes;
using Godot;

namespace Ms2Godot.Ui;

public static class UiBuilder
{
    public static Transform2D ToTransform(JsonNode m)
    {
        if (m == null) return Transform2D.Identity;
        float x = F(m["x"], 0), y = F(m["y"], 0), a = F(m["a"], 1), d = F(m["d"], 1), b = F(m["b"], 0), c = F(m["c"], 0);
        return new Transform2D(new Vector2(a, b), new Vector2(c, d), new Vector2(x, y));
    }

    public static float F(JsonNode n, float def) => n == null ? def : (float)(double)n;

    public static Rect2 Rc(JsonNode r) => r == null ? new Rect2() : new Rect2(F(r["x"], 0), F(r["y"], 0), F(r["w"], 0), F(r["h"], 0));

    public static Color ParseColor(string hex, Color def)
    {
        if (string.IsNullOrEmpty(hex)) return def;
        return Color.FromHtml(hex);
    }

    public static MovieClipNode BuildSprite(UiMovie movie, UiScope scope, int id, double sx, double sy, NineCtx nine = null)
    {
        var sym = scope.Symbol(id);
        if (sym == null) return null;
        var n = new MovieClipNode(movie, scope, sym["timeline"] as JsonObject, sym, sx, sy, nine) { SymbolId = id };
        n.Build();
        return n;
    }

    /// <summary>Builds a display object for a character id placed with the given accumulated scale.</summary>
    public static Node2D Build(UiMovie movie, UiScope scope, int id, double sx, double sy, NineCtx nine = null)
    {
        var sym = scope.Symbol(id);
        if (sym == null) return null;
        switch ((string)sym["kind"])
        {
            case "sprite": return BuildSprite(movie, scope, id, sx, sy, nine);
            case "shape": return new ShapeNode(scope, sym, nine);
            case "text": return new TextNode(scope, sym, sx, sy, nine);
            default: return null;
        }
    }
}

/// <summary>
/// Scale-9 context of a sprite placed with a non-unit scale: positions and sizes inside it are mapped piecewise so that
/// the corners and edges of the grid keep their size. <see cref="Offset"/> is where the current node's origin lies in the sprite's space.
/// </summary>
public sealed class NineCtx
{
    public Rect2 Grid, Bounds;
    public float Sx, Sy;
    public Vector2 Offset;

    /// <summary>
    /// When set, the shape's matrices up to the grid sprite (Scale9GridData::ShapeMtx, TreeCacheShapeLayer::calcMeshKey,
    /// sfr_render_03f.cpp:534) and the shape and the grid sprite keep their own matrices: Scale9GridInfo::Transform
    /// (sfr_render_05e.cpp:162) takes a point through ShapeMtx, the grid cell and back through the inverse of the grid
    /// sprite's matrix and ShapeMtx, so only the mesh changes. Unset, the shape sits <see cref="Offset"/> into a grid
    /// sprite drawn without its scale.
    /// </summary>
    public Transform2D? Chain;

    public NineCtx At(Vector2 offset) => new() { Grid = Grid, Bounds = Bounds, Sx = Sx, Sy = Sy, Offset = offset };
    public NineCtx With(Transform2D chain) => new() { Grid = Grid, Bounds = Bounds, Sx = Sx, Sy = Sy, Chain = chain };

    /// <summary><paramref name="kept"/> when it is already this context with <paramref name="chain"/>, else a new one
    /// (<see cref="With"/>): a sync that walks the same grid again makes nothing.</summary>
    public NineCtx With(Transform2D chain, NineCtx kept) => kept != null && kept.Is(Grid, Bounds, Sx, Sy, chain) ? kept : With(chain);

    /// <summary>Whether this is the chained context of these values (<see cref="Offset"/> unset).</summary>
    public bool Is(Rect2 grid, Rect2 bounds, float sx, float sy, Transform2D chain) =>
        Grid == grid && Bounds == bounds && Sx == sx && Sy == sy && Offset == default && Chain == chain;

    /// <summary>A point of the shape in the grid sprite's own space.</summary>
    public Vector2 ToGrid(Vector2 q) => Chain is { } c ? c * q : q + Offset;

    /// <summary>
    /// A point given by <see cref="MapX"/>/<see cref="MapY"/> back in the shape's space. Those keep the bounds' left and
    /// top edges where they are; the cell matrices put them through the grid sprite's scale (Bounds.x1 * Sx), so with
    /// <see cref="Chain"/> the difference is added before the scale is taken off.
    /// </summary>
    public Vector2 FromGrid(Vector2 p) => Chain is { } c
        ? c.AffineInverse() * new Vector2((p.X + Bounds.Position.X * (Sx - 1)) / Sx, (p.Y + Bounds.Position.Y * (Sy - 1)) / Sy)
        : p - Offset;

    public Vector2[] MapPoints(Vector2[] pts)
    {
        var mapped = new Vector2[pts.Length];
        for (int i = 0; i < pts.Length; i++) mapped[i] = MapPoint(pts[i]);
        return mapped;
    }

    public Vector2 MapPoint(Vector2 q)
    {
        var p = ToGrid(q);
        return FromGrid(new Vector2(MapX(p.X), MapY(p.Y)));
    }

    public float MapX(float x) => Map1(x, Bounds.Position.X, Bounds.Size.X, Grid.Position.X, Grid.End.X, Grid.Size.X, Bounds.Size.X * Sx);

    public float MapY(float y) => Map1(y, Bounds.Position.Y, Bounds.Size.Y, Grid.Position.Y, Grid.End.Y, Grid.Size.Y, Bounds.Size.Y * Sy);

    /// <summary>
    /// One axis of Scale9GridInfo's cell matrices: the bounds (b1, length bw) are drawn <paramref name="size"/> long; the
    /// margins before g1 and after g2 keep their length and the grid takes the rest. Margins that would overlap (together
    /// longer than the size) both shrink by their sum over the size plus 0.05, which leaves the grid a sliver.
    /// </summary>
    static float Map1(float x, float b1, float bw, float g1, float g2, float gw, float size)
    {
        float m1 = g1 - b1, m2 = b1 + bw - g2, s = size == 0 ? 0.001f : size, d = m1 / s + m2 / s;
        if (d <= 1)
        {
            if (x <= g1) return x;
            if (x >= g2) return x + (size - bw);
            return g1 + (x - g1) * ((size - (bw - gw)) / Math.Max(gw, 0.001f));
        }
        d += 0.05f;
        float l = m1 / d, r = m2 / d;
        // written as the unshrunk value plus the shrink's correction, so the bounds' own edges land where they did
        if (x <= g1) return m1 > 0 ? x - (x - b1) * (1 - l / m1) : x;
        if (x >= g2) return x + (size - bw) + (m2 > 0 ? (b1 + bw - x) * (1 - r / m2) : 0);
        return b1 + l + (x - g1) * (s - l - r) / Math.Max(gw, 0.001f);
    }

    /// <summary>A rect given in the current node's space, mapped, in the current node's space.</summary>
    public Rect2 Map(Rect2 local)
    {
        var r = new Rect2(local.Position + Offset, local.Size);
        float x0 = MapX(r.Position.X), x1 = MapX(r.End.X), y0 = MapY(r.Position.Y), y1 = MapY(r.End.Y);
        return new Rect2(x0 - Offset.X, y0 - Offset.Y, x1 - x0, y1 - y0);
    }
}

/// <summary>
/// A shape's drawing as <see cref="ShapeNode"/> makes it, without a node: its fill paths, its bitmap pieces under a scale-9
/// grid, and its plain bitmap fills. <see cref="Emit"/> issues the draw commands into any canvas item, so a shape node and
/// a canvas item made without a node (As3View's server path) draw the same commands.
/// </summary>
public sealed class ShapeDraw
{
    /// <summary>A grid shape's bitmap pieces in fill order (a later fill draws over an earlier one): Fill maps texels to the
    /// shape; Plain when it neither mirrors nor turns the bitmap in the grid sprite's space (axis-aligned slicing).</summary>
    internal readonly List<(Texture2D Tex, Transform2D Fill, Rect2 Src, bool Plain)> Pieces = new();
    /// <summary>The bitmap fills of a shape outside a grid, each a region drawn through its fill matrix (a node shape draws
    /// each as a <see cref="Sprite2D"/> child).</summary>
    internal readonly List<(Texture2D Tex, Rect2 Region, Transform2D Fill)> Fills = new();
    internal readonly NineCtx Nine;
    readonly List<(Color Color, Vector2[] Pts)> paths = new();

    /// <summary>Whether a fill path has alpha 0 (drawn only where it changes pixels, see <see cref="ShapeNode.ClearFillsDrawn"/>).</summary>
    internal bool HasClearFills { get; }

    internal ShapeDraw(JsonObject sym, NineCtx nine, UiScope scope, Func<int, (Texture2D Tex, Rect2 Region)?> bitmap)
    {
        Nine = nine;
        if (sym["paths"] is JsonArray ps)
            foreach (var p in ps)
            {
                var a = (JsonArray)p["pts"];
                var pts = new Vector2[a.Count / 2];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2((float)(double)a[2 * i], (float)(double)a[2 * i + 1]);
                var color = UiBuilder.ParseColor((string)p["fill"], Colors.White);
                if (color.A == 0f) HasClearFills = true;
                paths.Add((color, pts));
            }
        if (sym["bitmaps"] is not JsonArray fills) return;
        foreach (var f in fills)
        {
            var bm = scope != null ? scope.Bitmap((int)f["id"]) : bitmap?.Invoke((int)f["id"]);
            if (bm == null) continue;
            var fm = ShapeNode.FillMatrix(f["matrix"]);
            if (nine != null)
            {
                // the plain case (no turn, no mirror up to the grid sprite) keeps its axis-aligned slicing; a turn of a
                // thousandth of a twip (component_v1's tooltip frame, b = -0.001) is dropped, as it moves no pixel
                fm = Squared(fm, bm.Value.Region.Size);
                var g = nine.Chain is { } c ? c * fm : fm;
                Pieces.Add((bm.Value.Tex, fm, bm.Value.Region, g.X.Y == 0 && g.Y.X == 0 && g.X.X > 0 && g.Y.Y > 0));
                continue;
            }
            Fills.Add((bm.Value.Tex, bm.Value.Region, fm));
        }
    }

    static readonly Color[] polyColor = new Color[1];

    /// <summary>The rectangle a fill's polygon is drawn as, or null where it is drawn as a polygon.</summary>
    internal static Rect2? FillRect(Vector2[] poly) => MaskShape.AxisRect(poly, MaskShape.BoxSlack);

    /// <summary>
    /// Issues the shape's paths and grid pieces into <paramref name="ci"/> (the plain fills are left to the caller: a node
    /// shape's sprite children, or <see cref="EmitFills"/>). <paramref name="clearShows"/> is asked once, at the first fill
    /// of alpha 0. Returns whether the fills of alpha 0 were drawn (1), left out (0), or there were none (-1).
    /// </summary>
    internal int Emit(Rid ci, Func<bool> clearShows) => Emit(ci, clearShows, false);

    internal int Emit(Rid ci, bool clearShows) => Emit(ci, null, clearShows);

    int Emit(Rid ci, Func<bool> ask, bool known)
    {
        // The movies' vector fills are mostly button and slot hit areas (alpha 0 or 1/255), and nearly all are one
        // axis-aligned rectangle. Godot gives every polygon its own draw call, while rectangles of one texture batch, so such
        // a fill is drawn as a rectangle: the same pixels, and a quick slot's three hit-area layers are one draw, not three.
        // A fill of alpha 0 is not drawn where it changes no pixel (ClearFillShows): its rectangle samples the white texture,
        // so between two atlas sprites it splits their batch (six open windows: 196 such fills, some 240 draw calls).
        int clearFills = -1;
        var nine = Nine;
        foreach (var (color, pts) in paths)
        {
            if (color.A == 0f)
            {
                if (clearFills < 0) clearFills = (ask != null ? ask() : known) ? 1 : 0;
                if (clearFills == 0) continue;
            }
            var poly = nine == null ? pts : nine.MapPoints(pts);
            if (FillRect(poly) is { } r) RenderingServer.CanvasItemAddRect(ci, r.Abs(), color, false);
            else if (Geometry2D.TriangulatePolygon(poly).Length > 0) { polyColor[0] = color; RenderingServer.CanvasItemAddPolygon(ci, poly, polyColor); }
        }
        if (nine == null || Pieces.Count == 0) return clearFills;
        var g = nine.Grid;
        float[] xs = { float.NegativeInfinity, g.Position.X, g.End.X, float.PositiveInfinity };
        float[] ys = { float.NegativeInfinity, g.Position.Y, g.End.Y, float.PositiveInfinity };
        bool moved = false;   // a turned piece set the canvas transform
        foreach (var (tex, fill, src, plain) in Pieces)
        {
            if (!plain) { moved = true; DrawTurned(ci, tex, fill, src, xs, ys); continue; }
            if (moved) { RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity); moved = false; }
            var dest0 = new Rect2(fill.Origin, src.Size * new Vector2(fill.X.X, fill.Y.Y));
            // grid sprite space (an axis-aligned chain keeps the piece a rectangle)
            Vector2 c0 = nine.ToGrid(dest0.Position), c1 = nine.ToGrid(dest0.End);
            var dest = new Rect2(Math.Min(c0.X, c1.X), Math.Min(c0.Y, c1.Y), Math.Abs(c1.X - c0.X), Math.Abs(c1.Y - c0.Y));
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    float x0 = Math.Max(dest.Position.X, xs[i]), x1 = Math.Min(dest.End.X, xs[i + 1]);
                    float y0 = Math.Max(dest.Position.Y, ys[j]), y1 = Math.Min(dest.End.Y, ys[j + 1]);
                    if (x1 <= x0 || y1 <= y0) continue;
                    float fx = src.Size.X / dest.Size.X, fy = src.Size.Y / dest.Size.Y;
                    var s = new Rect2(src.Position.X + (x0 - dest.Position.X) * fx, src.Position.Y + (y0 - dest.Position.Y) * fy, (x1 - x0) * fx, (y1 - y0) * fy);
                    Vector2 d0 = nine.FromGrid(new Vector2(nine.MapX(x0), nine.MapY(y0))), d1 = nine.FromGrid(new Vector2(nine.MapX(x1), nine.MapY(y1)));
                    var d = new Rect2(d0, d1 - d0);
                    tex.DrawRectRegion(ci, d, s);
                }
        }
        if (moved) RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
        return clearFills;
    }

    /// <summary>
    /// The plain bitmap fills drawn into <paramref name="ci"/> itself, each through its fill matrix, as a node shape's
    /// <see cref="Sprite2D"/> children draw them (a region at its own size, no clip): the item takes the linear filter the
    /// sprites set (the paths before them sample only the white texture).
    /// </summary>
    internal void EmitFills(Rid ci)
    {
        if (Fills.Count == 0) return;
        foreach (var (tex, region, fm) in Fills)
        {
            RenderingServer.CanvasItemAddSetTransform(ci, fm);
            tex.DrawRectRegion(ci, new Rect2(Vector2.Zero, region.Size), region, null, false, false);
        }
        RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
    }

    /// <summary>A mirrored or turned piece: each grid cell it covers drawn through that cell's own affine map (Scale9GridInfo::Transform,
    /// sfr_render_05e.cpp:162). Leaves the canvas transform set.</summary>
    void DrawTurned(Rid ci, Texture2D tex, Transform2D fill, Rect2 src, float[] xs, float[] ys)
    {
        var nine = Nine;
        // texel to grid sprite space
        var t = nine.Chain is { } ch ? ch * fill : new Transform2D(fill.X, fill.Y, fill.Origin + nine.Offset);
        t = Squared(t, src.Size);
        if (!(t.X.Y == 0 && t.Y.X == 0 || t.X.X == 0 && t.Y.Y == 0))
        {
            // a free turn (no movie places one in a grid): the whole piece through the map of its corners
            Vector2 Mapped(Vector2 texel) { var p = t * texel; return nine.FromGrid(new Vector2(nine.MapX(p.X), nine.MapY(p.Y))); }
            Vector2 m0 = Mapped(Vector2.Zero);
            RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D((Mapped(new Vector2(src.Size.X, 0)) - m0) / src.Size.X, (Mapped(new Vector2(0, src.Size.Y)) - m0) / src.Size.Y, m0));
            tex.DrawRectRegion(ci, new Rect2(Vector2.Zero, src.Size), src);
            return;
        }
        var box = new Rect2(t * Vector2.Zero, Vector2.Zero).Expand(t * new Vector2(src.Size.X, 0)).Expand(t * new Vector2(0, src.Size.Y)).Expand(t * src.Size);
        var inv = t.AffineInverse();
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                float x0 = Math.Max(box.Position.X, xs[i]), x1 = Math.Min(box.End.X, xs[i + 1]);
                float y0 = Math.Max(box.Position.Y, ys[j]), y1 = Math.Min(box.End.Y, ys[j + 1]);
                if (x1 <= x0 || y1 <= y0) continue;
                // the cell's texels (a rectangle: t only mirrors or turns by quarters) and the cell's own map, texel to shape
                var u = new Rect2(inv * new Vector2(x0, y0), Vector2.Zero).Expand(inv * new Vector2(x1, y1));
                float kx = (nine.MapX(x1) - nine.MapX(x0)) / (x1 - x0), ky = (nine.MapY(y1) - nine.MapY(y0)) / (y1 - y0);
                Vector2 At(Vector2 texel)
                {
                    var p = t * texel;
                    return nine.FromGrid(new Vector2(nine.MapX(x0) + (p.X - x0) * kx, nine.MapY(y0) + (p.Y - y0) * ky));
                }
                Vector2 o = At(Vector2.Zero);
                RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D(At(Vector2.Right) - o, At(Vector2.Down) - o, o));
                tex.DrawRectRegion(ci, u, new Rect2(src.Position + u.Position, u.Size));
            }
    }

    /// <summary><paramref name="t"/> with the pair of terms that move a <paramref name="size"/> texel piece by under a
    /// quarter pixel set to 0, so it maps rectangles to rectangles.</summary>
    internal static Transform2D Squared(Transform2D t, Vector2 size)
    {
        if (Math.Abs(t.X.Y) * size.X < 0.25f && Math.Abs(t.Y.X) * size.Y < 0.25f) return new Transform2D(new Vector2(t.X.X, 0), new Vector2(0, t.Y.Y), t.Origin);
        if (Math.Abs(t.X.X) * size.X < 0.25f && Math.Abs(t.Y.Y) * size.Y < 0.25f) return new Transform2D(new Vector2(0, t.X.Y), new Vector2(t.Y.X, 0), t.Origin);
        return t;
    }

    /// <summary>
    /// Whether a fill of alpha 0 changes pixels under <paramref name="m"/>: mix, add and subtract scale the source by its
    /// alpha, so it leaves the target as it was; multiply (target times source colour) and premultiplied alpha do not, and
    /// neither may a shader.
    /// </summary>
    internal static bool ClearShows(Material m) => m is { } && m is not CanvasItemMaterial
    {
        BlendMode: CanvasItemMaterial.BlendModeEnum.Mix or CanvasItemMaterial.BlendModeEnum.Add or CanvasItemMaterial.BlendModeEnum.Sub,
    };
}

/// <summary>A shape with bitmap fills: each fill is a region of a DDS atlas drawn at the fill's position and scale (nine-sliced inside a scale-9 sprite).</summary>
public partial class ShapeNode : Node2D
{
    readonly ShapeDraw draw;

    /// <summary>The scale-9 context the shapes' pieces are mapped through at draw time; the gauge's in-place resize
    /// mutates its Sx, as the client's SetWidthInt re-draws the clip at a new width.</summary>
    public NineCtx Nine => draw.Nine;

    /// <summary>
    /// Where <see cref="_Draw"/> places each bitmap fill's four corners ((0,0), (w,0), (0,h), (w,h)) in this shape's local
    /// space (or each plain <see cref="Sprite2D"/> child's four corners when not sliced). Used by checks verifying drawn
    /// geometry against Scaleform's Scale9GridInfo::Transform (sfr_render_05e.cpp:162).
    /// </summary>
    internal IEnumerable<(Transform2D Fill, Vector2 Size, Vector2[] DrawnCorners)> PieceCorners()
    {
        var nine = draw.Nine;
        if (nine == null)
        {
            for (int i = 0, n = GetChildCount(); i < n; i++)
                if (GetChild(i) is Sprite2D sp)
                {
                    var fm = sp.Transform; var sz = sp.RegionRect.Size;
                    yield return (fm, sz, new[] { fm * Vector2.Zero, fm * new Vector2(sz.X, 0), fm * new Vector2(0, sz.Y), fm * sz });
                }
            yield break;
        }
        foreach (var (_, fill, src, plain) in draw.Pieces)
        {
            var sz = src.Size;
            if (plain)
            {
                var dest0 = new Rect2(fill.Origin, sz * new Vector2(fill.X.X, fill.Y.Y));
                Vector2 c0 = nine.ToGrid(dest0.Position), c1 = nine.ToGrid(dest0.End);
                Vector2 At(float gx, float gy) => nine.FromGrid(new Vector2(nine.MapX(gx), nine.MapY(gy)));
                yield return (fill, sz, new[] { At(c0.X, c0.Y), At(c1.X, c0.Y), At(c0.X, c1.Y), At(c1.X, c1.Y) });
                continue;
            }
            var t = nine.Chain is { } ch ? ch * fill : new Transform2D(fill.X, fill.Y, fill.Origin + nine.Offset);
            t = ShapeDraw.Squared(t, sz);
            Vector2 Mapped(Vector2 uv) { var p = t * uv; return nine.FromGrid(new Vector2(nine.MapX(p.X), nine.MapY(p.Y))); }
            Vector2 m00 = Mapped(Vector2.Zero), m10 = Mapped(new Vector2(sz.X, 0)), m01 = Mapped(new Vector2(0, sz.Y));
            Vector2 m11 = t.X.Y == 0 && t.Y.X == 0 || t.X.X == 0 && t.Y.Y == 0 ? Mapped(sz) : m10 + m01 - m00;
            yield return (fill, sz, new[] { m00, m10, m01, m11 });
        }
    }

    /// <summary>
    /// A bitmap fill's whole matrix, texel to shape space: x' = a*u + c*v + tx, y' = b*u + d*v + ty, a to d in twips per
    /// texel (FillStyleSwfReader::Read @0x14265adf0 reads the whole Matrix2F and keeps its inverse as the fill's
    /// ImageMatrix, sfr_gfx_08s2.cpp:443-453). A mirrored fill (the chapter book's right half, x = 1920, a = -20) or a
    /// turned one (the login backgrounds) keeps its sign and its b and c.
    /// </summary>
    public static Transform2D FillMatrix(JsonNode m) => new(
        new Vector2(UiBuilder.F(m?["a"], 1), UiBuilder.F(m?["b"], 0)) / 20f,
        new Vector2(UiBuilder.F(m?["c"], 0), UiBuilder.F(m?["d"], 1)) / 20f,
        new Vector2(UiBuilder.F(m?["x"], 0), UiBuilder.F(m?["y"], 0)));

    public ShapeNode(UiScope scope, JsonObject sym, NineCtx nine = null) : this(sym, nine, scope, null) { }

    /// <summary>A shape whose bitmap ids are looked up in <paramref name="bitmap"/> (a check's own textures, no movie).</summary>
    internal ShapeNode(JsonObject sym, NineCtx nine, Func<int, (Texture2D Tex, Rect2 Region)?> bitmap) : this(sym, nine, null, bitmap) { }

    ShapeNode(JsonObject sym, NineCtx nine, UiScope scope, Func<int, (Texture2D Tex, Rect2 Region)?> bitmap)
    {
        draw = new ShapeDraw(sym, nine, scope, bitmap);
        foreach (var (tex, region, fm) in draw.Fills)
            AddChild(new Sprite2D
            {
                Texture = tex, RegionEnabled = true, RegionRect = region, Centered = false, Transform = fm,
                TextureFilter = TextureFilterEnum.Linear,   // every DefineShape bitmap fill is Render::Sample_Linear, smooth flag or not (FillStyleSwfReader::Read @0x14265adf0, sfr_gfx_08s2.cpp:457-459)
            });
    }

    int clearFills = -1;

    /// <summary>
    /// Whether a fill of alpha 0 changes pixels under the material this node draws with (its own, or the one it takes from
    /// its parents, see <see cref="ShapeDraw.ClearShows"/>).
    /// </summary>
    bool ClearFillShows()
    {
        CanvasItem c = this;
        while (c.UseParentMaterial && c.GetParent() is CanvasItem up) c = up;
        return ShapeDraw.ClearShows(c.Material);
    }

    Func<bool> clearFillShows;

    /// <summary>The material this node draws with may have changed: a draw whose clear fills it now shows or hides is drawn again.</summary>
    internal void BlendChanged()
    {
        if (clearFills >= 0 && clearFills != (ClearFillShows() ? 1 : 0)) QueueRedraw();
    }

    /// <summary>Whether the last draw drew its fills of alpha 0 (1), left them out (0), or had none (-1).</summary>
    internal int ClearFillsDrawn => clearFills;

    public override void _Draw() => clearFills = draw.Emit(GetCanvasItem(), clearFillShows ??= ClearFillShows);
}

/// <summary>A flash text field drawn with a Godot Label. The game font is not loadable here, so a system font stands in.</summary>
public partial class TextNode : Node2D
{
    public static readonly string[] FontNames = { "Microsoft YaHei UI", "Noto Sans CJK SC", "Noto Sans CJK KR", "Noto Sans CJK JP", "Noto Sans", "DejaVu Sans", "sans-serif" };
    public Label Label;
    public Rect2 Bounds;
    public JsonNode Def;
    /// <summary>The definition's FONT size (12 without one).</summary>
    readonly float defSize;
    /// <summary>Global accessibility text scale applied to this field (1.0 when default).</summary>
    readonly float textScale;

    public TextNode(UiScope scope, JsonObject sym, double sx, double sy, NineCtx nine = null)
        : this(scope, sym["text"], UiBuilder.Rc(sym["bounds"]), (string)sym["kind"], sx, sy, nine) { }

    /// <summary>A field drawn from a text definition (<see cref="Def"/>, only read) in a box; kind is the symbol's
    /// ("staticText" is never clipped).</summary>
    public TextNode(UiScope scope, JsonNode def, Rect2 bounds, string kind, double sx, double sy, NineCtx nine = null)
    {
        Made++;
        Def = def;
        imageScope = scope;
        Readable = (bool?)Def["readable"] == true;
        Bounds = bounds;
        if (nine != null) Bounds = nine.Map(Bounds);
        lineRatios = scope.Assets.LineRatios((string)Def["fontClass"]);
        AscentRatio = scope.Assets.AscentRatio((string)Def["fontClass"]);
        DescentRatio = lineRatios.Height - AscentRatio;
        float size = defSize = UiBuilder.F(Def["size"], 12);
        textScale = UiBuilder.F(Def["textScale"], 1f);
        float asx = (float)sx, asy = (float)sy;
        // Scaleform's glyph cache rasterizes plain text (no readability AA) once at a ramp size and draws that raster scaled
        // to the screen size with linear filtering, unsnapped; the label does the same: font size = ramp, scale = screen / ramp
        // Readability text draws from a raster of its quarter-pixel screen size (CachedSize); the label keeps a whole font
        // size and the font's oversampling makes up the quarter.
        float screen = size * asy, cached = CachedSize(screen, Readable), ramp = Readable ? Math.Max(1, MathF.Round(cached)) : cached;
        RasterScale = screen / ramp;
        halfFont = !Readable && UiAssets.HalfSubpixel((int)ramp);
        // a readable font's own oversampling overrides the viewport's, so it carries the UI raster scale itself (the plain
        // fonts follow the viewport's, which is that scale while the UI is drawn at the screen's pixels)
        var font = scope.Assets.FontFor((string)Def["fontClass"], Readable,
            Readable ? Ms2.Formats.Options.UiRaster.ReadableOversampling(cached, ramp, ScreenMode.UiRasterScale) : 0, halfFont);
        ScreenScale = asy;
        labelText = engineText = scope.Assets.Str((string)Def["initial"] ?? "");
        var (lsx, lsy) = Ms2.Ui.TextRescale.LabelScale(size, ramp, asx, asy, Readable, RasterScale);
        var labelScale = new Vector2(lsx, lsy);
        Label = new Label
        {
            Position = new Vector2(Bounds.Position.X * asx, Bounds.Position.Y * asy),
            Size = new Vector2(Bounds.Size.X / lsx, Bounds.Size.Y / lsy),
            HorizontalAlignment = (string)Def["align"] switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left },
            VerticalAlignment = VerticalAlignment.Top, ClipText = false, MouseFilter = Control.MouseFilterEnum.Ignore,
            AutowrapMode = (bool)(Def["wordWrap"] ?? false) ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            LabelSettings = new LabelSettings { Font = font, FontSize = (int)ramp, FontColor = UiBuilder.ParseColor((string)Def["color"], Colors.Black) },
            Scale = labelScale, Text = engineText,
        };
        // label sits in unscaled units: position uses the scaled rect, the node scale cancels the accumulated scale
        // Scaleform puts the first baseline at the text rect top (field less its 2 px gutter) plus the line's font ascent
        // (DocView line format: BaseLineOffset = MaxFontAscent = font ascent * size / EM). Godot puts it at the label top plus
        // its line box: the line is as tall as the whole fallback chain and the primary font's line sits centred in it (whole
        // pixels of the label's raster size; measured on rendered labels). The label is moved by the difference.
        BaselineShift = 2 + scope.Assets.AscentRatio((string)Def["fontClass"]) * size - GodotBaseline(font, (int)ramp) * lsy;
        placeScale = new Vector2(asx, asy);
        builtRamp = labelFontSize = (int)ramp;
        cachedLabelScale = labelScale;
        Place();
        Label.PivotOffset = Vector2.Zero;
        ApplyLineAdvance();
        // a timeline field's static text is never clipped; an auto-sized field grows to its text (TextClip)
        Clips = kind != "staticText" && (bool?)Def["autoSize"] != true;
        ReadOnly = (bool?)Def["readOnly"] != false;
        AddChild(clip);
        clip.Inner.AddChild(snap);
        snap.AddChild(lineShift);
        lineShift.AddChild(Label);
        if (Readable) SetNotifyTransform(true);
        Label.Draw += AlignLine;
        face = new LineFace(this);
        Label.AddChild(face);
    }

    public TextNode() { }

    Vector2 placeScale;
    Vector2 cachedLabelScale;
    int labelFontSize;
    bool shrunk;

    /// <summary>Cached label raster font size (pure C# field so same-ramp shadow checks read no Godot properties).</summary>
    internal int LabelFontSize => labelFontSize;

    /// <summary>How many rescaled fields actually changed their ramp or label scale and updated their Label (tests).</summary>
    public static int RescaleLayouts;

    /// <summary>
    /// The field's accumulated scale changed and nothing else did (a clip's timeline scales its text in or out): the node is
    /// kept and only drawn from the raster of the new scale. Scaleform lays the document out once in field units (DocView::Format)
    /// and takes each frame's glyphs from the glyph cache at that frame's ramp size (GlyphCache::SnapFontSizeToRamp); a new
    /// scale formats nothing again. The label gets the ramp's font size and the scale back to field units; within one ramp
    /// a uniform scale leaves every label value as it was. False when the node holds what this does not set again
    /// (readability text, sized runs or images, a font size lowered to fit); the caller builds it again then. The caller
    /// applies the filters again (their offset and blur are in label units).
    /// </summary>
    public bool Rescale(double sx, double sy) => Rescale(sx, sy, out _);

    /// <summary>
    /// Like <see cref="Rescale(double, double)"/>, reporting in <paramref name="layoutChanged"/> whether the ramp size or
    /// label aspect ratio changed. Uniform scale changes within one ramp step leave the label's font size, scale, size,
    /// baseline and line spacing untouched (zero Godot property reads or writes and zero layout invalidation).
    /// </summary>
    public bool Rescale(double sx, double sy, out bool layoutChanged)
    {
        layoutChanged = false;
        if (Readable || HasSizedRuns || HasImages || Label == null || shrunk) return false;
        float size = defSize, asx = (float)sx, asy = (float)sy;
        float screen = size * asy, ramp = CachedSize(screen, false);
        float rasterScale = screen / ramp;
        var (lsx, lsy) = Ms2.Ui.TextRescale.LabelScale(size, ramp, asx, asy, false, rasterScale);
        var nextScale = new Vector2(lsx, lsy);
        bool sameRamp = (int)ramp == builtRamp;
        bool sameScale = nextScale == cachedLabelScale;
        if (sameRamp && sameScale)
        {
            RasterScale = rasterScale;
            ScreenScale = asy;
            placeScale = new Vector2(asx, asy);
            return true;
        }
        if (Label.LabelSettings is not { } ls) return false;
        if (ls.FontSize != builtRamp) { labelFontSize = ls.FontSize; shrunk = true; return false; }
        RasterScale = rasterScale;
        ScreenScale = asy;
        placeScale = new Vector2(asx, asy);
        if (!sameRamp)
        {
            FitHalfFont(ls, (int)ramp);
            ls.FontSize = builtRamp = labelFontSize = (int)ramp;
        }
        if (!sameScale) Label.Scale = cachedLabelScale = nextScale;
        BaselineShift = 2 + AscentRatio * size - GodotBaseline(ls.Font, (int)ramp) * lsy;
        Place();
        ApplyLineAdvance();
        layoutChanged = true;
        RescaleLayouts++;
        return true;
    }

    float appliedFilterScale;
    bool hasShadowFilter;
    bool labelShadowCleared;
    bool hardShadowApplied;
    Color cachedHardShadowColor;
    Vector2 cachedHardShadowOffset;
    Color shadowFilterColor;
    float shadowFilterBlur, shadowFilterStrength, shadowFilterDist, shadowFilterAngle;

    /// <summary>
    /// The viewport scale changed by <paramref name="factor"/> over the whole tree the field sits in: <see cref="Rescale"/> at the
    /// accumulated scale it was built (or last drawn) for times the factor, and the filters again at their scale times it. The
    /// client's Scaleform takes each glyph from the cache at the new screen size (ramp step, shadow blur and offset in screen
    /// pixels) when a movie's viewport scale changes. False when the node cannot take the new raster in place (see
    /// <see cref="Rescale"/>): it stays as it was and only scaled.
    /// </summary>
    public bool RescaleBy(double factor)
    {
        if (!Rescale(placeScale.X * factor, placeScale.Y * factor)) return false;
        RescaleFilters((float)(appliedFilterScale * factor));
        return true;
    }

    /// <summary>Updates the already-applied shadow filter for a new accumulated Y scale without re-parsing JSON or
    /// recreating the <see cref="GlyphShadow"/> node.</summary>
    public void RescaleFilters(float scale)
    {
        if (!hasShadowFilter) return;
        appliedFilterScale = scale;
        ApplyShadow(scale);
    }

    /// <summary>
    /// <see cref="RescaleBy"/> for every text field under <paramref name="root"/> (a clip built at one viewport scale, taken to
    /// another); the number of fields that could not take it.
    /// </summary>
    public static int RescaleTree(Node root, double factor)
    {
        if (root == null || Math.Abs(factor - 1) < 1e-9) return 0;
        int kept = 0;
        if (root is TextNode t) return t.RescaleBy(factor) ? 0 : 1;
        for (int i = 0, n = root.GetChildCount(); i < n; i++) kept += RescaleTree(root.GetChild(i), factor);
        return kept;
    }

    /// <summary>Refreshes the label's font from its scope's <see cref="UiAssets"/> (e.g. when <see cref="Settings.ReadableFont"/> toggles live).</summary>
    public void RefreshFont()
    {
        if (imageScope == null || Label?.LabelSettings is not { } ls) return;
        string fc = (string)Def?["fontClass"];
        float size = UiBuilder.F(Def?["size"], 12);
        float cached = CachedSize(size * placeScale.Y, Readable);
        float ramp = Readable ? Math.Max(1, MathF.Round(cached)) : cached;
        var font = imageScope.Assets.FontFor(fc, Readable,
            Readable ? Ms2.Formats.Options.UiRaster.ReadableOversampling(cached, ramp, ScreenMode.UiRasterScale) : 0, halfFont);
        if (!ReferenceEquals(ls.Font, font))
        {
            ls.Font = font;
            BaselineShift = 2 + AscentRatio * size - GodotBaseline(font, ls.FontSize) * RasterScale / placeScale.Y;
            Place();
            ApplyLineAdvance();
            face?.QueueRedraw();
        }
    }

    /// <summary>Calls <see cref="RefreshFont"/> on every <see cref="TextNode"/> under <paramref name="root"/>.</summary>
    public static void RefreshFontTree(Node root)
    {
        if (root == null) return;
        if (root is TextNode t) { t.RefreshFont(); return; }
        for (int i = 0, n = root.GetChildCount(); i < n; i++) RefreshFontTree(root.GetChild(i));
    }

    // the label's font size as built or last rescaled: a node whose size was lowered since (ShrinkToFit) is built again
    int builtRamp;

    /// <summary>
    /// The label's place and size in the field's box (<see cref="Bounds"/>). Scaleform lays every line out in the field less its
    /// 2 px gutters (DocView::SetViewRect / Format: textRect.Contract(GFX_TEXT_GUTTER, GFX_TEXT_GUTTER)): a word-wrapped field
    /// wraps inside them, a left-aligned line starts 2 px in and a right-aligned one ends 2 px in. A centred unwrapped line has
    /// the same centre either way, so it keeps the whole field. The format's left and right margins (ParagraphFormatter,
    /// sfr_render_03b.cpp:1712-1729, :1920-1922) inset the label further: a line wraps inside them, a left line starts at the
    /// left one, a right line ends at the right one and a centred line centres between them.
    /// </summary>
    void Place()
    {
        float lm = MarginLeft, rm = MarginRight;
        var sc = Label.Scale;
        scaledFrom = null;
        Label.Position = new Vector2(Bounds.Position.X + lm, Bounds.Position.Y + BaselineShift);
        if (Label.AutowrapMode != TextServer.AutowrapMode.Off || Label.HorizontalAlignment != HorizontalAlignment.Center)
        {
            Label.Position += new Vector2(2, 0);
            PlaceSize(new Vector2(Math.Max(1, Bounds.Size.X - 4 - lm - rm) / sc.X, Bounds.Size.Y / sc.Y));
        }
        else PlaceSize(new Vector2(Math.Max(1, Bounds.Size.X - lm - rm) / sc.X, Bounds.Size.Y / sc.Y));
        if (centred) CentreLines();
    }

    /// <summary>
    /// The label's size as placed (<see cref="Place"/>, <see cref="RecenterScaled"/>). Godot keeps a control at least its minimum
    /// size, and an unwrapped label that does not clip has its text's width as its minimum: a label placed in a narrower box while
    /// it still held a longer text (a kept node another field let go, a script that sets the width before the shorter text)
    /// stays as wide as that text, and a centred or right-aligned line is placed in that width. The label takes this size again
    /// whenever its text changes (<see cref="SetEngineText"/>).
    /// </summary>
    Vector2 placedSize;

    void PlaceSize(Vector2 size)
    {
        placedSize = size;
        Label.Size = size;
        // Godot's minimum size is cached until its deferred update: a label whose font size Rescale just changed was kept to
        // its text's width at the old ramp (the world map's zoom out: each name stayed as wide as its text at the zoomed-in
        // size and its centred line sat right of the banner). Taken again at the placed width, it keeps only a real minimum.
        if (Label.Size != size)
        {
            Label.UpdateMinimumSize();
            Label.Size = size;
        }
    }

    /// <summary>The format's left and right margins in field units (DefineEditText's or a script's setTextFormat), 0 when unset.</summary>
    float MarginLeft => Def?["leftMargin"] is { } v ? Math.Max(0, UiBuilder.F(v, 0)) : 0;
    float MarginRight => Def?["rightMargin"] is { } v ? Math.Max(0, UiBuilder.F(v, 0)) : 0;

    /// <summary>
    /// The field's box changed (a script set its size or place): the label is placed and sized again and keeps its text. The
    /// client's TextField::SetViewRect / DocView::SetViewRect formats the document it holds again; nothing is parsed again.
    /// The caller sets the text auto size scale and the first line again (<see cref="RecenterScaled"/>, <see cref="RefreshClip"/>).
    /// </summary>
    public void Resize(Rect2 bounds)
    {
        if (bounds == Bounds) return;
        Bounds = bounds;
        Place();
    }

    /// <summary>
    /// A CLIK Label with autoSize "center" (the uinametag NameTag sets it on m_name and m_guild): Label.alignForAutoSize takes
    /// the width ceil(textWidth + left + right + 5) (calculateWidth, left and right 0 for a text field that fills its label)
    /// and keeps the label's centre (x + oldWidth / 2 - newWidth / 2); Constraints.update then sets the text field to that
    /// width. The label's scale is reset to 1 first, so the widths are stage pixels: <paramref name="scaleX"/> is the
    /// accumulated x scale the field sits under (m_name is placed at scale 2) and the text's width is taken in it. A long name
    /// grows the field about its centre instead of being cut at both ends. The vertical alignment stays
    /// (<see cref="AlignCenter"/>).
    /// </summary>
    public void AutoSizeCenter(float scaleX)
    {
        float sx = Math.Max(scaleX, 0.001f);
        float width = (MathF.Ceiling(TextWidth * sx) + 5) / sx;
        Resize(new Rect2(Bounds.Position.X + (Bounds.Size.X - width) / 2, Bounds.Position.Y, width, Bounds.Size.Y));
        RefreshClip();
    }

    readonly Node2D lineShift = new();
    readonly Node2D snap = new();
    readonly TextClip clip = new();

    /// <summary>The node's nodes: itself, its clip, the clip's inner node, the snap and line-shift nodes, the label and the
    /// label's children (its face, a selection, a glow or shadow), without walking them.</summary>
    internal int NodeCount() => 6 + (Label != null && IsInstanceValid(Label) ? Label.GetChildCount() : 0);

    /// <summary>A dynamic field (DefineEditText, not static text) that is not auto-sized: its glyphs are cut at its text rect
    /// when the text does not fit (<see cref="TextClip"/>).</summary>
    public bool Clips;

    /// <summary>The field is not an input field (DocView::IsReadOnly): only then does text that fits go unclipped.</summary>
    public bool ReadOnly = true;

    /// <summary>
    /// The node's own transform is not the field's: a script field's node (FieldText) is moved and scaled inside the field
    /// for the vertical alignment and the text auto size, so its text rect is the field's taken back through that, and the
    /// text's size in the field is its size here times the scale.
    /// </summary>
    public bool PlacedInField;

    /// <summary>
    /// The first shown line (DocView::SetVScrollOffset, TextField.scrollV - 1): the label draws from its first unskipped line,
    /// at most the lines that fit the field (FitLines), and the lines above it are neither drawn nor laid out again.
    /// </summary>
    public int FirstLine
    {
        get => firstLine;
        set
        {
            int v = Math.Clamp(value, 0, Math.Max(0, Layout().Count - 1));
            if (v == firstLine) return;
            firstLine = v;
            AlignLine();
        }
    }

    /// <summary>The first shown line, of the whole text. The label's own LinesSkipped is this less the lines of the text it was
    /// not given (<see cref="SyncWindow"/>).</summary>
    int firstLine;

    /// <summary>The clip again for the node's place: a script field's node is moved without its text changing.</summary>
    public void RefreshClip() => UpdateClip(Layout());

    /// <summary>
    /// The clip of <see cref="TextClip"/> for the lines as laid out: Scaleform's text width (the widest line) and text height
    /// (<see cref="FlashTextHeight"/>'s, without setting the line advance) in field units, against the field's box.
    /// </summary>
    void UpdateClip(List<LayoutLine> all)
    {
        bool on = false;
        var rect = TextClip.TextRect(Bounds);
        if (Clips)
        {
            float scale = PlacedInField ? Math.Abs(Scale.X) : 1, width = 0;
            foreach (var l in all) width = Math.Max(width, l.Width.Width * Label.Scale.X);
            var (height, advance) = LineMetrics();
            float textHeight = height + (Math.Max(1, all.Count) - 1) * advance + SizedHeightMove();
            on = !TextClip.Fits(ReadOnly, width * scale, textHeight * scale, Bounds.Size);
            if (PlacedInField) rect = Transform.AffineInverse() * rect;
        }
        if (on != clip.ClipContents || (on && (clip.Position != rect.Position || clip.Size != rect.Size)))
            Callable.From(() => { if (GodotObject.IsInstanceValid(clip)) clip.Set(on, rect); }).CallDeferred();
    }

    /// <summary>
    /// Readability text (GlyphParam::OptRead: a CSMTextSettings tag, a device font or a script-made field). Its glyphs
    /// are drawn from a raster at the exact screen size (<see cref="CachedSize"/>), fitted to the pixel grid vertically
    /// (GlyphCache::RasterizeGlyph addShapeAutoFit, sfr_render_06d.cpp:949: the readable font is hinted, see
    /// UiAssets.FontFor), and the field's screen position is rounded to whole pixels (<see cref="SnapToPixel"/>).
    /// </summary>
    public bool Readable;

    /// <summary>
    /// GlyphCache::GetCachedFontSize (sfr_render_06d.cpp:1937): readability text is rasterized at its screen size in
    /// quarter pixels up to the cache's slot height, other text at <see cref="RampSize"/>.
    /// </summary>
    public static float CachedSize(float screenSize, bool readable)
        => readable ? Math.Clamp(MathF.Floor(screenSize * 4 + 0.5f) * 0.25f, 0.25f, MaxCachedSize) : RampSize(screenSize);

    /// <summary>GlyphCache maxHeight: MaxSlotHeight 48 less 2 * SlotPadding 2 (the client keeps the defaults, gfxrendersinglethread.cpp:95).</summary>
    const float MaxCachedSize = 44;

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged || what == NotificationEnterTree) SnapToPixel();
    }

    /// <summary>
    /// TreeCacheText::UpdateTransform (sfr_render_07n.cpp:192): for readability text without 3D or free rotation, the
    /// field's final matrix has its translation rounded half away from zero to whole pixels. A timeline field's matrix is
    /// this node's (MovieClipNode places it); a script field's is its FieldText's. The text is moved by the difference.
    /// </summary>
    void SnapToPixel()
    {
        if (!Readable || !IsInsideTree() || !GodotObject.IsInstanceValid(snap)) return;   // its nodes freed by a release
        var field = (GetParent() as FieldText ?? (Node2D)this).GetGlobalTransformWithCanvas();
        if (field.X.Y != 0 || field.Y.X != 0) { snap.Position = Vector2.Zero; return; }
        static float Round(float v) => MathF.Floor(v + (v < 0 ? -0.5f : 0.5f));
        var d = new Vector2(Round(field.Origin.X), Round(field.Origin.Y)) - field.Origin;
        var to = GetGlobalTransformWithCanvas().BasisXformInv(d);
        if (snap.Position != to) snap.Position = to;
    }
    LineFace face;

    /// <summary>The lines <see cref="AlignBottom"/> shows, -1 when it was not called.</summary>
    int bottomCap = -1;

    /// <summary>
    /// Scaleform places every centred or right-aligned line by its exact width: the sum of the glyph advances, each rounded
    /// to a twip (ParagraphFormatter, advance = IRound(advance * Scale), width = the running sum), at
    /// Max(0, IRound(width / 2 - lineWidth / 2)) or Max(0, IRound(width) - lineWidth) in the text rect (FinalizeLine, once
    /// per line: at each word wrap and at the paragraph end). A Godot label aligns by the line's size rounded up to a whole
    /// pixel (TextServer shaped_text_get_size) and truncates the offset to a whole pixel (Label::_get_line_rect:
    /// int(width - lineWidth) / 2, int(width - lineWidth)). A one-line label is shifted by the difference. A label of more
    /// lines hides its own face and LineFace draws each line's glyphs where the label puts them plus that line's
    /// difference; GlyphShadow follows the same per-line difference. A label that draws a plain shadow or an outline of its
    /// own keeps Godot's placement past one line (hiding its face would hide those too).
    /// </summary>
    void AlignLine()
    {
        // a released dialog's label drawn from a redraw queued before its release, after the release queue freed a child of
        // it (a label's children go first): the dialog is no longer drawn, so the label lays out nothing
        if ((face != null && !GodotObject.IsInstanceValid(face)) || (selection != null && !GodotObject.IsInstanceValid(selection))) return;
        float dx = 0;
        alignedScale = ViewScale;
        var align = Label.HorizontalAlignment;
        var ls = Label.LabelSettings;
        bool exact = align == HorizontalAlignment.Center || align == HorizontalAlignment.Right;
        SyncWindow();
        var all = Layout();
        UpdateClip(all);
        // the label draws the lines that fit the field (FitLines), the bottom alignment's count at most
        int fit = FitLines(all), cap = fit < all.Count - firstLine ? fit : -1;
        if (bottomCap >= 0) cap = cap < 0 ? bottomCap : Math.Min(cap, bottomCap);
        if (Label.MaxLinesVisible != cap) Callable.From(() => { if (GodotObject.IsInstanceValid(Label)) Label.MaxLinesVisible = cap; }).CallDeferred();
        int lines = exact ? all.Count : 0;
        bool plainFace = ls != null && ls.ShadowColor.A <= 0 && ls.OutlineSize <= 0;
        bool perLine = lines > 1 && plainFace;
        bool hardShadow = ls != null && !plainFace && ls.OutlineSize <= 0 && ls.ShadowSize <= 0;
        // more than one line at a fractional line spacing: the label would truncate it (Label::get_layout_data), each line
        // lower or higher by the fraction, so the last line leaves the text rect the client fits it in; LineFace draws the
        // lines at the layout's exact advance (ExactPitch)
        exactLines = ls != null && Ms2.Ui.LabelLines.FaceByLine(ls.OutlineSize, ls.ShadowSize, ls.ShadowColor.A, all.Count, ls.LineSpacing, ls.ParagraphSpacing);
        // the label's own wrap breaks the text elsewhere than the layout (a hanging space, a Korean word kept whole, or
        // the line counts differ): its face shows lines the layout (and the shadow drawn from it) does not have, so the face is drawn from the
        // layout as well
        if (!exactLines && ls != null && Label.IsInsideTree())
            exactLines = Ms2.Ui.LabelLines.FaceByLayout(ls.OutlineSize, ls.ShadowSize, ls.ShadowColor.A, Label.AutowrapMode != TextServer.AutowrapMode.Off,
                LayoutHung, all.Count, LayoutHung ? all.Count : Label.GetLineCount());
        // a hard drop shadow (ApplyFilters with no blur) on text with FONT-sized runs (the label could only draw the field's
        // size) or on lines at a fractional advance: the face is drawn by line, its shadow pass first (LineFace)
        faceShadow = hardShadow && ((runStyles != null && (HasSizedRuns || HasImages)) || exactLines);
        colored = (runStyles != null || HasSelection) && (plainFace || faceShadow);
        perLineDx = false;
        foreach (var l in all) l.Dx = 0;
        if (exact && lines == 1)
        {
            if (CharX(all[0], 0) is float first && ClientLineX(all[0], align) is float at)
                dx = (at - first) * Label.Scale.X;   // field units
        }
        else if (perLine)
            foreach (var l in ShownLines())
                if ((Label.VisibleCharacters < 0 || l.Start < Label.VisibleCharacters) && CharX(l) is float first && ClientLineX(l, align, true) is float at)
                {
                    l.Dx = at - first;   // label pixels
                    perLineDx = true;
                }
        if (lineShift.Position.X != dx) Callable.From(() => { if (GodotObject.IsInstanceValid(lineShift)) lineShift.Position = new Vector2(dx, 0); }).CallDeferred();
        var self = new Color(1, 1, 1, perLine || colored || exactLines ? 0 : 1);
        if (Label.SelfModulate != self) Callable.From(() => { if (GodotObject.IsInstanceValid(Label)) Label.SelfModulate = self; }).CallDeferred();
        face?.QueueRedraw();
        // the highlight's rects follow the relaid lines (a text change under a kept range, a resize)
        if (HasSelection) selection?.QueueRedraw();
    }

    /// <summary>
    /// The client's x of a line's first glyph in label pixels (FinalizeLine), null for an empty line: the line's shown
    /// characters less its trailing spaces, each run shaped at its own size, give LineWidthWithoutTrailingSpaces.
    /// </summary>
    float? ClientLineX(LayoutLine line, HorizontalAlignment align, bool visible = false)
    {
        int end = visible && Label.VisibleCharacters >= 0 ? Math.Min(line.End, Label.VisibleCharacters) : line.End;
        // an IMG char is a space code point but not a space (ParagraphFormatter: isSpace false, NumOfTrailingSpaces = 0,
        // sfr_render_03b.cpp:2128 / :2155): the trailing spaces end at it
        end = TrimTrailingSpaces(line.Start, end);
        if (end <= line.Start) return null;
        // the same shown chars of a line (a kept line keeps its text and formats) at the same label scale: shaped once
        double sum;
        if (line.ClientXLength == end - line.Start && line.ClientXScale == Label.Scale.X) sum = line.ClientXSum;
        else
        {
            sum = LineSum(line.Start, end);
            (line.ClientXLength, line.ClientXScale, line.ClientXSum) = (end - line.Start, Label.Scale.X, sum);
        }
        bool centre = align == HorizontalAlignment.Center;
        if (Recentre)
        {
            // placed again in the whole text rect after the text auto size (DocView::Format, NeedRecenterLines,
            // sfr_render_03b.cpp:2556-2571), in twips: the line's width holds the right margin (:1656-1660), LineBuffer::Scale
            // truncates it scaled (sfr_render_04d.cpp:394), and the left margin is not counted: Max(0, IRound(W / 2) - w / 2)
            // or Max(0, IRound(W) - w) from the text rect's left, which the node's scale pivots on
            float s = ViewScale, sc = Label.Scale.X;
            double rect = (Bounds.Size.X - 4) * 20.0;
            long w0 = (long)Math.Round(sum * sc * 20) + (long)Math.Round(MarginRight * 20), w = s == 1 ? w0 : (long)(w0 * (double)s);
            long at = Math.Max(0, centre ? (long)Math.Floor(rect / 2 + 0.5) - w / 2 : (long)Math.Floor(rect + 0.5) - w);
            return (at / 20f / s - (Label.Position.X - (Bounds.Position.X + 2))) / sc;
        }
        float twip = 1 / (20 * Label.Scale.X);          // a twip of the field in label pixels
        float room = Label.Size.X - (float)sum;
        return Math.Max(0, MathF.Round((centre ? room / 2 : room) / twip) * twip);
    }

    /// <summary>A line's width less its trailing spaces in label pixels (LineWidthWithoutTrailingSpaces, what
    /// <see cref="ClientLineX"/> places), 0 for an empty line.</summary>
    internal double ClientLineWidth(LayoutLine line)
    {
        int end = TrimTrailingSpaces(line.Start, line.End);
        return end <= line.Start ? 0 : LineSum(line.Start, end);
    }

    /// <summary>The end of chars <paramref name="start"/> to <paramref name="end"/> less their trailing spaces.</summary>
    int TrimTrailingSpaces(int start, int end)
    {
        while (end > start && ImageAt(end - 1) == null && CodePointAt(end - 1) is ' ' or '\t' or '\n' or '\r') end--;
        return end;
    }

    /// <summary>The width of the label's chars <paramref name="start"/> to <paramref name="end"/> in label pixels, each run
    /// shaped at its own size (LineWidthWithoutTrailingSpaces).</summary>
    double LineSum(int start, int end)
    {
        double sum = 0;
        foreach (var (a, b) in Runs(start, end))
        {
            // an IMG char: its advance, or its width when it is the line's last (LineWidthWithoutTrailingSpaces = NewLineWidth + AdjLineWidth)
            if (ImageAt(a) is ImageBox img) { sum += (b == end ? img.W : img.Advance) / Label.Scale.X; continue; }
            float size = SizeAt(a);
            var tl = new TextLine();
            tl.AddString(Substring(a, b), Label.LabelSettings.Font, ShapeSize(size));
            double run = 0;
            foreach (ref readonly var g in ShapedGlyphs.Read(TextServerManager.GetPrimaryInterface(), tl.GetRid()))
                run += g.Advance * g.Repeat;
            tl.Dispose();
            sum += run * (LabelSize(size) / ShapeSize(size));
        }
        return sum;
    }

    bool perLineDx, exactLines;

    /// <summary>True while the label's own face is hidden and LineFace draws it (lines at their own x, html colours and sizes,
    /// or lines at a fractional advance).</summary>
    public bool FaceByLine => perLineDx || colored || exactLines;

    /// <summary>
    /// The layout places lines at the exact line advance (TextLayout), as LineFace draws them past one line (a plain face or a
    /// hard shadow): true unless the label draws an outline or a soft shadow of its own, which LineFace cannot.
    /// </summary>
    static bool ExactPitch(LabelSettings ls) => Ms2.Ui.LabelLines.Exact(ls.OutlineSize, ls.ShadowSize, ls.ShadowColor.A);

    /// <summary>
    /// True while a selection shows on a label that draws its own outline or soft shadow, so its face stays the label's:
    /// LineFace then draws only the selected glyphs, in the selection's text colour, over the label's face. The client draws
    /// the shadow and outline glyphs in their own colour (TextLayer_Shadow, sfr_render_07o.cpp:1005-1019) and the text in the
    /// highlighter's colour over them, so a selected outlined glyph is white inside its outline.
    /// </summary>
    public bool SelectionOverFace => HasSelection && !FaceByLine;

    bool colored, faceShadow;

    /// <summary>LineFace draws the label's hard drop shadow too (FONT-sized text under a no-blur shadow filter).</summary>
    public bool FaceDrawsShadow => faceShadow;

    /// <summary>Screen pixels per label pixel: the glyphs are rasterized at the ramp size and drawn scaled by this.</summary>
    public float RasterScale = 1;

    /// <summary>The ascent and descent the engine's label gives a line of the shaped text: it measures the part of the text that is on
    /// the line, which counts only the faces its glyphs are from. The whole shaped text also counts faces that were tried for a glyph and
    /// did not have it, which puts Thai text lower.</summary>
    internal static (double Ascent, double Descent) LineHeights(TextServer ts, Rid shaped)
    {
        var range = ts.ShapedTextGetRange(shaped);
        var part = ts.ShapedTextSubstr(shaped, range.X, range.Y - range.X);
        var res = (ts.ShapedTextGetAscent(part), ts.ShapedTextGetDescent(part));
        ts.FreeRid(part);
        return res;
    }

    /// <summary>Distance from a Godot label's top to its first baseline, for text in the font's primary face.</summary>
    internal static float GodotBaseline(Font font, int fontSize)
    {
        var rids = font.GetRids();
        using var ridsOwner = (Godot.Collections.Array)rids;
        if (rids.Count == 0) return font.GetAscent(fontSize);
        var ts = TextServerManager.GetPrimaryInterface();
        float asc = (float)ts.FontGetAscent(rids[0], fontSize), desc = (float)ts.FontGetDescent(rids[0], fontSize);
        return asc + MathF.Floor((font.GetHeight(fontSize) - asc - desc) / 2);
    }

    /// <summary>Label top relative to the field top, in field units, that puts Godot's first baseline on Scaleform's.</summary>
    public float BaselineShift;

    static readonly int[] FontSizeRamp = { 0, 0, 2, 4, 6, 8, 12, 16, 18, 22, 26, 32, 36, 40, 45, 50, 56, 64, 72, 80, 90, 108, 128, 147, 168, 194, 222, 256 };

    /// <summary>
    /// Scaleform GlyphCache::SnapFontSizeToRamp: the whole screen size goes up a quarter (rounded up), then up to the next
    /// ramp step (255 cap). The cache rasterizes non-readability text at this size (GetCachedFontSize without OptRead).
    /// </summary>
    public static float RampSize(float screenSize)
    {
        int size = (int)Math.Floor(screenSize);
        size += (size + 3) >> 2;
        if (size > 255) return 255;
        foreach (int step in FontSizeRamp) if (step >= size) return Math.Max(1, step);
        return 255;
    }

    public string Text { get => LabelText; set { Source = value; SourceIsHtml = false; runStyles = null; runCount = 0; htmlParser = null; HasSizedRuns = false; images = null; hoverUlBegin = hoverUlEnd = 0; labelText = value ?? ""; SyncWindow(); } }

    /// <summary>How many text nodes were built (tests).</summary>
    public static int Made;

    /// <summary>The text or html last given (<see cref="Text"/>, <see cref="SetHtml"/>): a kept node given the same again
    /// already shows it.</summary>
    internal string Source;
    internal bool SourceIsHtml;

    /// <summary>A kept node given to another field: an html it is given next is not appended to the one it holds (DocView::AppendHtml
    /// goes on from a field's own html, a new field parses its html whole).</summary>
    internal void ForgetHtmlParser() => htmlParser = null;

    /// <summary>The node showed a selection once (its highlight node stays): it is not kept for another field.</summary>
    internal bool EverSelected => selection != null;

    /// <summary>The label's text, kept here: reading Label.Text copies the whole text out of the engine on every call, and the
    /// layout reads it per call (only <see cref="Text"/> and <see cref="SetHtml"/> set it).</summary>
    string LabelText => labelText ??= Label.Text;   // set from the initial text in the constructor
    string labelText;

    /// <summary>
    /// AS3 htmlText = <paramref name="html"/>: the text without its markup (FlashHtml, with the field's multiline flag), each
    /// run in its text format. Each run is laid out at its FONT size (TextNode.Layout, ParagraphFormatter's per-run layout);
    /// LineFace draws its glyphs in their colours, sizes, bold, italic and underline.
    /// </summary>
    public void SetHtml(string html)
    {
        bool multiline = Def?["multiline"] is JsonNode ml ? (bool)ml : true;
        html ??= "";
        hoverUlBegin = hoverUlEnd = 0;
        Source = html; SourceIsHtml = true;
        // an html that goes on from the one last parsed is parsed from where that ended (DocView::AppendHtml, sfr_render_03b.cpp:277 /
        // :287: only the appended string goes through StyledText::ParseHtml, sfr_render_05i.cpp:1712 / :1721); anything else is
        // parsed whole, as FlashHtml.Parse does
        var p = htmlParser;
        string add = null;
        float fieldSize = FieldSize;
        bool continues = p != null && p.Continuable && multiline == htmlMultiline && html.Length >= htmlParsed.Length && html.StartsWith(htmlParsed, StringComparison.Ordinal);
        if (!continues && Parsed.Find(html, multiline, fieldSize, textScale) is { } done)
        {
            // the same html was parsed before for a field of this size: its text and runs are taken as they were. Nothing
            // goes on from it (no parser kept): an html that goes on from this one is parsed whole.
            htmlParser = null; htmlParsed = html; htmlMultiline = multiline;
            runStyles = done.Runs; runCount = done.Count; HasSizedRuns = done.Sized; images = null;
            labelText = done.Text;
            SyncWindow();
            Label.QueueRedraw();
            return;
        }
        if (continues)
            add = html.Substring(htmlParsed.Length);
        else
        {
            p = htmlParser = new Ms2.Avm2.Flash.HtmlText.Parser(multiline, '\n', true, false, Ms2.Avm2.Flash.HtmlText.TextCapacity(html));
            htmlMultiline = multiline;
            runStyles = null; runCount = 0; HasSizedRuns = false; images = null;
            add = html;
        }
        htmlParsed = html;
        int from = p.Count;
        p.Feed(add);
        for (int i = from; i < p.Count; i++)
        {
            var f = p.Formats[i];
            Color? color = f.Color is uint rgb ? Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;
            float? runSize = f.Size is int fsz ? fsz * textScale : null;
            var st = new GlyphStyle(color, f.Bold, f.Italic, f.Underline, runSize) { Image = f.Image };
            if (st.IsPlain) continue;
            Ms2.Ui.SparseRuns.Set(ref runStyles, i, st, p.Formats.Length);   // a growth keeps this feed's earlier chars too
            if (st.Size is float z && z != fieldSize) HasSizedRuns = true;
            if (st.Image is HtmlImage im && (images ??= new()).ContainsKey(im) == false) images[im] = Box(im);
        }
        runCount = p.Count;
        // the line break the last P's end makes is not a line of its own (AsTextField.SetHtml: not in the field's text, so not in numLines)
        labelText = p.Text(EndBreak(p, html));
        // a whole parse without images is kept for the next field given the same html (an image's box is the node's own)
        if (!continues && images == null) { HtmlParses++; Parsed.Keep(html, multiline, fieldSize, textScale, new(labelText, runStyles, runCount, HasSizedRuns)); }
        SyncWindow();
        Label.QueueRedraw();
    }

    /// <summary>How many htmls without images were parsed whole (tests).</summary>
    public static int HtmlParses;

    /// <summary>An html's text and run styles as a whole parse left them; the runs are only read below <see cref="Count"/>
    /// (a node that goes on from its own parse writes past it).</summary>
    public sealed record ParsedHtml(string Text, GlyphStyle[] Runs, int Count, bool Sized);

    /// <summary>
    /// The htmls parsed whole, by html, multiline flag and field size. A hover builds a new tooltip and sets every field's
    /// html again; mostly the same htmls as the last hovers (the labels, and the item hovered again). Parsing them again was
    /// 22 MB of a 26 s hover sweep. What a parse makes depends only on these three. Bounded: past its budget of chars it
    /// starts empty again.
    /// </summary>
    public static class Parsed
    {
        const int Budget = 1 << 18;
        static readonly Dictionary<(string Html, bool Multiline, float Size, float Scale), ParsedHtml> kept = new();
        static int chars;

        public static ParsedHtml Find(string html, bool multiline, float size, float scale = 1f)
        {
            lock (kept) return kept.TryGetValue((html, multiline, size, scale), out var p) ? p : null;
        }

        public static void Keep(string html, bool multiline, float size, float scale, ParsedHtml parsed)
        {
            // a style run (about 32 bytes) counts as 16 chars, and the whole run array kept, not only the runs used
            int n = html.Length + parsed.Text.Length + (parsed.Runs?.Length ?? 0) * 16;
            if (n > Budget / 8) return;
            lock (kept)
            {
                if (chars + n > Budget) { kept.Clear(); chars = 0; }
                if (kept.TryAdd((html, multiline, size, scale), parsed)) chars += n;
            }
        }

        /// <summary>Forgets every parse (tests).</summary>
        public static void Clear() { lock (kept) { kept.Clear(); chars = 0; } }
    }

    /// <summary>True when the text and the run styles kept from the pieces fed in equal those of the html parsed whole (a check for the
    /// chat append shot; false when the text was not set from html).</summary>
    public bool SameAsWholeParse()
    {
        if (htmlParser == null || htmlParsed == null) return false;
        var whole = new Ms2.Avm2.Flash.HtmlText.Parser(htmlMultiline, '\n', true, false, Ms2.Avm2.Flash.HtmlText.TextCapacity(htmlParsed));
        whole.Feed(htmlParsed);
        if (whole.Text(EndBreak(whole, htmlParsed)) != LabelText || whole.Count != runCount) return false;
        for (int i = 0; i < whole.Count; i++)
        {
            var f = whole.Formats[i];
            Color? color = f.Color is uint rgb ? Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;
            float? runSize = f.Size is int fsz ? fsz * textScale : null;
            var st = new GlyphStyle(color, f.Bold, f.Italic, f.Underline, runSize) { Image = f.Image };
            var kept = runStyles != null && i < runStyles.Length ? runStyles[i] : default;
            if (st.IsPlain ? !kept.IsPlain : !kept.Equals(st)) return false;
        }
        return true;
    }

    /// <summary>1 when the html ends with an end P (and white space only) and the text with its line break: that break only ends the
    /// paragraph (AsTextField.SetHtml's endBreak), else 0.</summary>
    internal static int EndBreak(Ms2.Avm2.Flash.HtmlText.Parser p, string html) =>
        p.Length > 0 && p.At(p.Length - 1) == '\n' && Ms2.Avm2.Flash.AsTextField.EndsParagraph(html) ? 1 : 0;

    Ms2.Avm2.Flash.HtmlText.Parser htmlParser;
    string htmlParsed;
    bool htmlMultiline;
    int runCount;

    GlyphStyle[] runStyles;

    /// <summary>
    /// An IMG char as the client lays it out and draws it, in field units: its texture and region (none when its url
    /// names no image), its size W x H, its ascent above the baseline (its height less its descent) and its advance.
    /// TextField::ProcessImageTags (sfr_gfx_03e.cpp:1441): the url is an export name (UiAssets.ExportedImage); the size is
    /// the tag's WIDTH / HEIGHT, else the image's; BaseLineY = the image's height + VSPACE, and the desc's matrix moves the
    /// image up by it and scales it to the size, so the ascent is BaseLineY scaled by H over the image's height. An image
    /// that is not found keeps the tag's size and an identity matrix (ascent 0). ParagraphFormatter (sfr_render_03b.cpp:2124):
    /// the glyph is IRound(ScreenWidth) wide and advances 40 twips (2 px) more.
    /// </summary>
    public readonly record struct ImageBox(Texture2D Tex, Rect2 Region, float W, float H, float Ascent, bool Pad = false, Texture2D Accent = null)
    {
        public float Advance => W + 2;
    }

    Dictionary<HtmlImage, ImageBox> images;

    // the scope the IMG urls are looked up in (a field asks only when its html has an IMG; two delegates per new field were not needed)
    UiScope imageScope;

    ImageBox Box(HtmlImage im) => BoxOf(imageScope?.Assets, imageScope?.MovieKey, imageScope?.RootKey, im);

    /// <summary>
    /// The box an IMG char of a movie's html takes. Its url is an exported name, else one of
    /// the movie's image loader (GFxImageLoader::LoadProtocolImage,
    /// gfxui/gfximageloader.cpp:171). Its emoticon and icon types are given here (<see cref="UiAssets.ProtocolImage"/>,
    /// chat lines' "img://emoticon:&lt;id&gt;" and HTML tooltip icons' "img://icon:&lt;path&gt;"). The loader's other hosts never
    /// reach a text field: no code builds an "img://ugc:" url (Protocol::Parse's ugc branch, gfximageloader.cpp:85-89, has no
    /// maker in the client or in either data set's movies), and "img://keepMem:" (type 4, :178-183) comes only from
    /// Common.getKeepMemUrl, which only the world map's MapTile hands to Common.loadImage (a Loader, not an &lt;img&gt;).
    /// </summary>
    internal static ImageBox BoxOf(UiAssets assets, string movieKey, string rootKey, HtmlImage im)
    {
        if (assets?.ExportedImage(movieKey, rootKey, im.Src) is { } found && found.Region.Size.X > 0 && found.Region.Size.Y > 0)
        {
            var box = Box(im, found.Tex, found.Region);
            // a Kenney pad glyph: LineFace tints it by the text, its colour part (a d-pad's red arm) drawn over in its own colour
            return Ms2.Ui.PadPrompts.IsKenney(im.Src) ? box with { Pad = true, Accent = assets.KenneyAccent(im.Src) } : box;
        }
        if (assets?.ProtocolImage(im.Src) is { } loaded && loaded.GetWidth() > 0 && loaded.GetHeight() > 0)
            return Box(im, loaded, new Rect2(Vector2.Zero, loaded.GetSize()));
        return new ImageBox(null, default, im.Width, im.Height, 0);
    }

    static ImageBox Box(HtmlImage im, Texture2D tex, Rect2 region)
    {
        float ow = region.Size.X, oh = region.Size.Y;
        float w = im.Width > 0 ? im.Width : ow, h = im.Height > 0 ? im.Height : oh;
        return new ImageBox(tex, region, MathF.Floor(w * 20 + 0.5f) / 20, h, (oh + im.VSpace) * (h / oh));
    }

    /// <summary>True when the text has IMG chars.</summary>
    public bool HasImages => images != null;

    /// <summary>The IMG char at <paramref name="index"/>, null for text.</summary>
    public ImageBox? ImageAt(int index) => images != null && StyleAt(index).Image is HtmlImage im ? images[im] : null;

    /// <summary>The text format of the code point at <paramref name="index"/> (the field's own when it has none).</summary>
    public GlyphStyle StyleAt(int index) =>
        runStyles != null && index >= 0 && index < runCount ? runStyles[index] : default;

    /// <summary>The colour LineFace draws the code point at <paramref name="index"/> in: the selection's text colour when it is
    /// selected, else its FONT colour, else the field's.</summary>
    public Color GlyphColor(int index) => Selected(index) ? SelectionText : StyleAt(index).Color ?? Label.LabelSettings.FontColor;

    SelectionHighlight selection;   // made by the first selection shown: most fields never show one
    int selBegin, selEnd;

    /// <summary>The selection's highlight colour behind its glyphs and its glyphs' colour.</summary>
    public Color SelectionFill { get; private set; }
    public Color SelectionText { get; private set; }

    /// <summary>True while the field shows a selection: its label's face is drawn by line (LineFace) to colour the selected glyphs.</summary>
    public bool HasSelection => selEnd > selBegin;

    /// <summary>
    /// The selection the field shows (EditorKit::SetSelection @0x14261a4f0 into DocView::SetSelection): the text from
    /// <paramref name="begin"/> to <paramref name="end"/> in UTF-16 units (the runtime's indices, either order), highlighted in
    /// <paramref name="back"/> with its glyphs in <paramref name="text"/>; an empty range shows none. The highlight is drawn
    /// behind the label (<see cref="SelectionHighlight"/>), the glyphs by LineFace.
    /// </summary>
    public void SetSelection(int begin, int end, Color back, Color text)
    {
        if (end < begin) (begin, end) = (end, begin);
        if (begin == end) begin = end = 0;
        if (begin == selBegin && end == selEnd && (begin == end || (back == SelectionFill && text == SelectionText))) return;
        selBegin = begin; selEnd = end;
        SelectionFill = back; SelectionText = text;
        Label.QueueRedraw();     // AlignLine: the face by line while a selection shows
        if (selection == null && HasSelection) Label.AddChild(selection = new SelectionHighlight(this));
        selection?.QueueRedraw();
    }

    /// <summary>True when the code point at <paramref name="index"/> is in the selection.</summary>
    public bool Selected(int index)
    {
        if (selEnd <= selBegin) return false;
        int at = index < utf16.Count ? utf16[index] : LabelText.Length;
        return at >= selBegin && at < selEnd;
    }

    /// <summary>True when the UTF-16 index <paramref name="at"/> is in the selection.</summary>
    public bool SelectedUtf16(int at) => at >= selBegin && at < selEnd;

    int hoverUlBegin, hoverUlEnd;

    /// <summary>True while a clickable html event link in this field has a hover underline.</summary>
    public bool HasHoverUnderline => hoverUlEnd > hoverUlBegin;

    /// <summary>True when the code point at <paramref name="index"/> lies inside the hovered link range.</summary>
    public bool HoverUnderlined(int index)
    {
        if (hoverUlEnd <= hoverUlBegin) return false;
        int at = index < utf16.Count ? utf16[index] : LabelText.Length;
        return at >= hoverUlBegin && at < hoverUlEnd;
    }

    /// <summary>Shows or clears a subtle hover underline over UTF-16 range [<paramref name="begin"/>, <paramref name="end"/>)
    /// without mutating AS3 htmlText or re-laying out the label.</summary>
    public void SetHoverUnderline(int begin, int end)
    {
        if (end <= begin) { begin = 0; end = 0; }
        if (begin == hoverUlBegin && end == hoverUlEnd) return;
        hoverUlBegin = begin;
        hoverUlEnd = end;
        face?.QueueRedraw();
    }

    /// <summary>
    /// The font's descent per pixel of font size (DefineFont layout: the line height less the ascent), the faux italic pivot and
    /// the underline offset (LineFace).
    /// </summary>
    public float DescentRatio;

    /// <summary>Width of the current text in the field's own units (AS3 textWidth).</summary>
    public float TextWidth => TextWidths.Of(Label.LabelSettings.Font, LabelText, Label.LabelSettings.FontSize) * Label.Scale.X;

    /// <summary>Lines the text wraps to at the field width (AS3 numLines).</summary>
    public int NumLines
    {
        get
        {
            if (Label.AutowrapMode == TextServer.AutowrapMode.Off)
            {
                // a field's own text keeps its paragraphs apart with CR (AsTextField.Text), html with LF: the label breaks at both
                string t = LabelText;
                int lines = 1;
                for (int i = 0; i < t.Length; i++)
                    if (t[i] == '\n' || (t[i] == '\r' && (i + 1 == t.Length || t[i + 1] != '\n'))) lines++;
                return lines;
            }
            if (Label.IsInsideTree() || HasSizedRuns || HasImages) return Math.Max(1, Layout().Count);   // the lines as drawn (the label's own wrap at the field's size)
            var ls = Label.LabelSettings;
            using var p = new TextParagraph { Width = Label.Size.X, BreakFlags = TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive };
            p.AddString(LabelText, ls.Font, ls.FontSize);
            return Math.Max(1, p.GetLineCount());
        }
    }

    /// <summary>
    /// Scaleform line metrics in the field's own units (ParagraphFormatter::FinalizeLine): a line is
    /// IRound(ascent + descent) tall in twips, the next starts IRound(lineHeight + leading) below it, the leading being the
    /// field's own when its format sets one and the font's otherwise, and the text is as tall as the last line's offset
    /// plus its height (DocView::Format). Ascent, descent and leading are the font's DefineFont layout at the field's size.
    /// </summary>
    (float Height, float Advance) LineMetrics()
    {
        float size = defSize;
        float leading = Def["leading"] != null ? UiBuilder.F(Def["leading"], 0) : size * lineRatios.Leading;
        float height = MathF.Round(size * lineRatios.Height * 20) / 20;
        return (height, height + MathF.Round(leading * 20) / 20);
    }

    (float Height, float Leading) lineRatios = (1, 0);

    /// <summary>
    /// The label's line pitch is Scaleform's line advance: ParagraphFormatter::FinalizeLine (sfr_render_03b.cpp:1743) starts
    /// the next line IRound(lineHeight + leading) below, lineHeight = IRound(ascent + descent). Godot's own pitch is the
    /// font chain's line box, taller than that.
    /// </summary>
    void ApplyLineAdvance()
    {
        var (_, advance) = LineMetrics();
        var ls = Label.LabelSettings;
        ls.LineSpacing = Ms2.Ui.LabelLines.Spacing(advance, Label.Scale.Y, ls.Font.GetHeight(ls.FontSize));
    }

    /// <summary>AS3 textHeight and the line height and leading it is made of, unscaled (<see cref="LineMetrics"/>): what
    /// the text auto size's scale is taken from, for the vertical alignment (AsTextField.FirstLineTop).</summary>
    internal (double TextH, double Line, double Lead) FlashMetrics()
    {
        var (height, advance) = LineMetrics();
        return (height + (NumLines - 1) * advance + SizedHeightMove(), height, advance - height);
    }

    /// <summary>Sets the label's line spacing to the Scaleform line advance and returns AS3 textHeight.</summary>
    public float FlashTextHeight()
    {
        ApplyLineAdvance();
        var (height, advance) = LineMetrics();
        return height + (NumLines - 1) * advance + SizedHeightMove();
    }

    /// <summary>
    /// TextFieldEx.setVerticalAlign(VALIGN_BOTTOM): the lines that fit the text rect (the field less its 2 px gutters) end on
    /// its bottom edge, in flash line metrics; the lines past them are not shown (a 3-line caption in a 2-line field shows
    /// its first 2 lines where a 2-line caption sits).
    /// </summary>
    public void AlignBottom()
    {
        centred = false;
        var (lineHeight, advance) = LineMetrics();
        float room = Bounds.Size.Y - 4;
        FlashTextHeight();
        int lines = NumLines, fit = Math.Max(1, 1 + (int)Math.Floor((room - lineHeight) / advance));
        int shown = Math.Min(lines, fit);
        float height = lineHeight + (shown - 1) * advance;
        Label.MaxLinesVisible = bottomCap = shown;
        Label.Position = new Vector2(Label.Position.X, Bounds.Position.Y + BaselineShift + Math.Max(0, room - height));
    }

    /// <summary>
    /// TextFieldEx.setVerticalAlign(VALIGN_CENTER): the lines sit centred in the text rect (the field less its 2 px gutters),
    /// in flash line metrics; text taller than the rect starts at its top. The alignment is the field's from then on
    /// (TextFieldEx::setVerticalAlign @0x1424cbf60, sfr_as3_15.cpp:484-511: SetVAlignment on the field's document, which every
    /// format of it uses), so <see cref="Place"/> applies it again after a new scale, font or box.
    /// </summary>
    public void AlignCenter()
    {
        centred = true;
        CentreLines();
    }

    /// <summary>The field was given VALIGN_CENTER (<see cref="AlignCenter"/>).</summary>
    bool centred;

    void CentreLines()
    {
        float room = Bounds.Size.Y - 4, height = FlashTextHeight();
        Label.Position = new Vector2(Label.Position.X, Bounds.Position.Y + BaselineShift + Math.Max(0, (room - height) / 2));
    }

    /// <summary>
    /// The text auto size scale (<paramref name="tas"/> = TextFieldEx's "shrink" or "fit") of the text as laid out: its widest
    /// line with its margins and Scaleform text height in field units, in the field less its 2 px gutters
    /// (AsTextField.TextAutoSizeScale). The width is ParaWidth's (sfr_render_03b.cpp:1710, :1741): a line starts at the left
    /// margin and a centred or right-aligned line's width holds the right margin (:1656-1660); the view it is scaled into
    /// is the text rect, margins and all (maxTextRect, :2453-2462).
    /// </summary>
    public float TextAutoSizeScale(string tas)
    {
        float textH = FlashTextHeight(), textW = 0;
        foreach (var line in Layout()) textW = Math.Max(textW, line.Width.Width * Label.Scale.X);
        if (Label.AutowrapMode == TextServer.AutowrapMode.Off) textW = Math.Max(textW, TextWidth);
        if (textW > 0) textW += MarginLeft + (Label.HorizontalAlignment == HorizontalAlignment.Left ? 0 : MarginRight);
        return (float)Ms2.Avm2.Flash.AsTextField.TextAutoSizeScale(tas, textW, textH, Bounds.Size.X - 4, Bounds.Size.Y - 4,
            LineMetrics().Height);
    }

    /// <summary>
    /// After a text auto size (<paramref name="textAutoSize"/>, TextFieldEx's shrink or fit, even at scale 1) or a scale,
    /// centred and right-aligned lines are placed again in the whole text rect (DocView::Format, NeedRecenterLines,
    /// sfr_render_03b.cpp:1720-1731, :2556-2571; <see cref="ClientLineX"/>): the label of an unwrapped field is sized so its
    /// own centre or right end is there once scaled. The left margin no longer counts and the right one is part of the
    /// line's width, so a centred line's centre is the rect's less half the scaled right margin and a right line ends the
    /// scaled right margin in. A word-wrapped label keeps its width (a wider one would break its lines elsewhere).
    /// </summary>
    public void RecenterScaled(float scale, bool textAutoSize = false)
    {
        if (scaledFrom is { } w0) PlaceSize(new Vector2(w0, placedSize.Y));
        scaledFrom = null;
        // the lines that fit and their x follow the scale (VisibleRoom, ClientLineX): laid out again at the next draw
        if (alignedScale != ViewScale || recentredAuto != textAutoSize) Label.QueueRedraw();
        recentredAuto = textAutoSize;
        if (!(textAutoSize || scale != 1) || Label.AutowrapMode != TextServer.AutowrapMode.Off || Label.HorizontalAlignment == HorizontalAlignment.Left) return;
        // a centred unwrapped label starts at the left margin with no gutter and a right-aligned one 2 px further (Place);
        // the scale pivots on the gutter, the text rect's left
        bool centre = Label.HorizontalAlignment == HorizontalAlignment.Center;
        float lm = MarginLeft, rm = MarginRight, rect = Bounds.Size.X - 4;
        float field = Math.Max(1, Bounds.Size.X - lm - rm - (centre ? 0 : 4));
        float w = Math.Max(1, centre ? rect / scale + 4 - rm - 2 * lm : rect / scale - rm - lm);
        if (w == field) return;
        scaledFrom = placedSize.X;
        PlaceSize(new Vector2(placedSize.X * w / field, placedSize.Y));       // label units per field unit as built
    }
    float? scaledFrom;
    bool recentredAuto;

    /// <summary>Centred and right-aligned lines are placed in the whole text rect (<see cref="RecenterScaled"/>).</summary>
    bool Recentre => recentredAuto || ViewScale != 1;

    /// <summary>The text auto size scale a script field's node is drawn at (FieldText.ApplyTextScale sets it as the node's
    /// scale), 1 for any other node.</summary>
    float ViewScale => PlacedInField ? Math.Max(0.001f, Math.Abs(Scale.Y)) : 1;

    /// <summary>The view scale <see cref="AlignLine"/> last placed the lines at.</summary>
    float alignedScale = 1;


    /// <summary>Scaleform TEXTAUTOSZ_SHRINK: lowers the font size until the text fits the field width (2 px gutters).</summary>
    public void ShrinkToFit()
    {
        var ls = Label.LabelSettings;
        float room = (Bounds.Size.X - 4 - MarginLeft - MarginRight) / Label.Scale.X;
        int before = ls.FontSize;
        while (ls.FontSize > 1 && TextWidths.Of(ls.Font, LabelText, ls.FontSize) > room) ls.FontSize--;
        if (ls.FontSize != before) { labelFontSize = ls.FontSize; shrunk = true; FitHalfFont(ls, ls.FontSize); }
    }

    /// <summary>Overrides the label's raster font size, keeping cached rescale/shadow state in sync.</summary>
    public void SetFontSize(int size)
    {
        if (Label?.LabelSettings is not { } ls) return;
        ls.FontSize = labelFontSize = size;
        shrunk = size != builtRamp;
        FitHalfFont(ls, size);
    }

    // whether the label's font is the half-pixel grid one (plain text rasterized at most 20 px, UiAssets.HalfSubpixel)
    bool halfFont;

    /// <summary>Takes the plain font of the label's grid for raster size <paramref name="px"/> when it crosses 20 px (the
    /// same outlines and metrics: only the subpixel grid of the glyph rasters differs).</summary>
    void FitHalfFont(LabelSettings ls, int px)
    {
        bool half = !Readable && UiAssets.HalfSubpixel(px);
        if (half == halfFont || imageScope == null) return;
        halfFont = half;
        ls.Font = imageScope.Assets.FontFor((string)Def?["fontClass"], false, 0, half);
    }

    /// <summary>
    /// A text field's drop shadow or glow, drawn the way Scaleform draws it: TextFilter::LoadFilterDesc takes the filter into the
    /// field's shadow (a later shadow / glow replaces one with no colour or no distance). A blurred one (BlurX &gt; 0) is the glyph
    /// cache's per-glyph shadow (GlyphCache::RasterizeShadow, see GlyphShadow), the label then draws no shadow of its own; an
    /// unblurred one is the glyph's hard copy offset by angle and distance, the label's plain shadow.
    /// </summary>
    public void ApplyFilters(JsonNode filters, float scale)
    {
        if (filters is not JsonArray fa) return;
        JsonNode shadow = null;
        foreach (var f in fa)
        {
            if ((string)f["type"] is not ("glow" or "dropShadow")) continue;
            if (shadow == null || UiBuilder.ParseColor((string)shadow["color"], Colors.Transparent).A == 0 || UiBuilder.F(shadow["distance"], 0) == 0) shadow = f;
        }
        if (shadow == null) return;
        appliedFilterScale = scale;
        hasShadowFilter = true;
        shadowFilterBlur = UiBuilder.F(shadow["blurX"], 0);
        shadowFilterStrength = UiBuilder.F(shadow["strength"], 1);
        shadowFilterDist = UiBuilder.F(shadow["distance"], 0);
        shadowFilterAngle = UiBuilder.F(shadow["angle"], 0);
        shadowFilterColor = UiBuilder.ParseColor((string)shadow["color"], Colors.Black);
        ApplyShadow(scale);
    }

    void ApplyShadow(float scale)
    {
        float factor = Ms2.Ui.TextRescale.ShadowDistanceFactor(
            defSize, labelFontSize, builtRamp, Readable, scale, ScreenScale, RasterScale);
        var offset = shadowFilterDist == 0 ? Vector2.Zero
            : new Vector2(MathF.Cos(shadowFilterAngle), MathF.Sin(shadowFilterAngle)) * (shadowFilterDist * factor);
        if (shadowFilterBlur > 0)
        {
            if (!labelShadowCleared)
            {
                var ls = Label.LabelSettings;   // the label's own (made with it, never shared): set in place
                if (ls.ShadowSize != 0) ls.ShadowSize = 0;
                if (ls.ShadowColor != Colors.Transparent) ls.ShadowColor = Colors.Transparent;
                if (ls.ShadowOffset != Vector2.Zero) ls.ShadowOffset = Vector2.Zero;
                labelShadowCleared = true;
                hardShadowApplied = false;
            }
            float scaledBlur = shadowFilterBlur * scale;
            if (Shadow != null) Shadow.Update(shadowFilterColor, scaledBlur, shadowFilterStrength, offset);
            else
            {
                Shadow = new GlyphShadow(this, shadowFilterColor, scaledBlur, shadowFilterStrength, offset);
                Label.AddChild(Shadow);
            }
        }
        else
        {
            if (Shadow != null) { Shadow.Remove(); Shadow = null; }
            if (hardShadowApplied && cachedHardShadowColor == shadowFilterColor && cachedHardShadowOffset == offset) return;
            var ls = Label.LabelSettings;       // the label's own (made with it, never shared): set in place
            if (ls.ShadowSize != 0) ls.ShadowSize = 0;
            if (ls.ShadowColor != shadowFilterColor) ls.ShadowColor = shadowFilterColor;
            if (ls.ShadowOffset != offset) ls.ShadowOffset = offset;
            labelShadowCleared = false;
            hardShadowApplied = true;
            cachedHardShadowColor = shadowFilterColor;
            cachedHardShadowOffset = offset;
        }
    }

    /// <summary>The field's blurred shadow, if it has one.</summary>
    public GlyphShadow Shadow;

    /// <summary>Screen pixels per field unit (the field's accumulated scale).</summary>
    public float ScreenScale = 1;

    /// <summary>GlyphCache::SnapShadowSizeToRamp: the next ramp step at or above the whole screen size (no quarter added).</summary>
    internal static float ShadowRampSize(float screenSize)
    {
        int size = (int)Math.Floor(screenSize);
        if (size > 255) return 255;
        foreach (int step in FontSizeRamp) if (step >= size) return Math.Max(1, step);
        return 255;
    }

    /// <summary>
    /// GlyphCache::recursiveBlur on one row: the Young / van Vliet recursive gaussian, sigma = radius / 2, rounded to bytes.
    /// </summary>
    internal static float[] Blur(float[] img, float radius)
    {
        radius = Math.Max(radius, 0.62f);
        int n = img.Length, pad = (int)MathF.Ceiling(radius) + 3;
        float s = radius * 0.5f;
        float q = s < 2.5f ? 3.97156f - 4.14554f * MathF.Sqrt(1 - 0.26891f * s) : 0.98711f * s - 0.9633f, q2 = q * q, q3 = q2 * q;
        float b0 = 1 / (1.57825f + 2.44413f * q + 1.4281f * q2 + 0.422205f * q3);
        float b2 = 2.44413f * q + 2.85619f * q2 + 1.26661f * q3, b3 = -1.4281f * q2 - 1.26661f * q3, b4 = 0.422205f * q3;
        float b1 = 1 - (b2 + b3 + b4) * b0; b2 *= b0; b3 *= b0; b4 *= b0;
        var fw = new float[n + 2 * pad];
        float a1, a2 = 0, a3 = 0, a4 = 0;
        for (int x = 0; x < n + pad; x++)
        {
            a1 = b1 * (x < n ? img[x] : 0) + b2 * a2 + b3 * a3 + b4 * a4;
            fw[x + pad] = a1; a4 = a3; a3 = a2; a2 = a1;
        }
        var outp = new float[n];
        a2 = a3 = a4 = 0;
        for (int x = n + 2 * pad - 1; x >= 0; x--)
        {
            a1 = b1 * fw[x] + b2 * a2 + b3 * a3 + b4 * a4;
            a4 = a3; a3 = a2; a2 = a1;
            if (x >= pad && x < n + pad) outp[x - pad] = (int)(a1 + 0.5f);
        }
        return outp;
    }
}
