using System.Runtime.CompilerServices;
using Godot;
using Ms2.Swf;

namespace Ms2Godot.Ui.Native;

/// <summary>One atlas rectangle of a flattened symbol. <see cref="Xf"/> only counts when <see cref="Turned"/> (a turned or
/// mirrored placement); a plain one is baked into <see cref="Dst"/>, so neighbouring pieces stay in one batch.
/// A piece without a texture is a filled rectangle.</summary>
public struct PictureQuad
{
    public Texture2D Tex;
    /// <summary>The atlas page the piece lies in, for a piece found before its texture is asked for.</summary>
    public string File;
    public Rect2 Src, Dst;
    public Transform2D Xf;
    /// <summary><see cref="Grey"/>: the movie takes its colours out; a canvas that shows such a state draws it with a material.</summary>
    public bool Turned, Add, Grey;
    public Color Mul;
    /// <summary>A filled outline instead of a rectangle, in the picture's place; <see cref="Dst"/> is the box around it.</summary>
    public Vector2[] Outline;
}

/// <summary>A text field of a flattened symbol: its rect in the picture's space, its placement scale and its format.</summary>
public sealed record PictureText(string Name, Rect2 Rect, Vector2 Start, Vector2 Scale, PaintStyle Style, string Initial)
{
    /// <summary>A field that stands turned: its own box and how it is placed; <see cref="Rect"/> is only the box around it.</summary>
    public (Rect2 Box, Transform2D Place)? Turned { get; init; }
    /// <summary>The room the field's format keeps free left and right of its text, in the field's own units. A window that draws
    /// such a field takes <see cref="Inside"/>.</summary>
    public Vector2 Margins { get; init; }
    /// <summary>The field without its margins.</summary>
    public PictureText Inside => Margins == Vector2.Zero ? this : this with
    {
        Rect = new Rect2(Rect.Position + new Vector2(Margins.X * Scale.X, 0), Rect.Size - new Vector2((Margins.X + Margins.Y) * Scale.X, 0)),
        Start = Start + new Vector2(Margins.X, 0),
        Margins = Vector2.Zero,
    };
}

/// <summary>
/// One frame of a movie symbol as a flat list of atlas rectangles, for a window that draws itself. Nothing is baked into a
/// new texture and no node is made: the rectangles name the player's own atlas pages, so all of a window's art draws from
/// the textures that are loaded anyway. Scale-9 sprites come out as their cells at the placed size, masks as cut rectangles.
/// Text fields are listed in <see cref="Texts"/>, not drawn.
/// </summary>
public sealed class NativePicture
{
    public readonly List<PictureQuad> Quads = new();
    public readonly List<PictureText> Texts = new();

    /// <summary>What the flattening could not express (a turned mask, an outline a mask cuts), for the scene test.</summary>
    public readonly List<string> Left = new();

    /// <summary>The box a mask cuts turned pieces to, in the picture's place: a rectangle cannot be cut there, so the canvas item
    /// that draws the picture has to.</summary>
    public Rect2? Cut;

    /// <summary>Its pieces have their textures (they are made on the main thread only).</summary>
    internal bool Ready;
    /// <summary>It has a whole image as a piece, whose size only the texture tells.</summary>
    internal bool NeedsTexture;
    /// <summary>Whether the symbol had a child the picture was to show.</summary>
    internal bool Took;

    internal void TakeTextures(Func<string, Texture2D> page)
    {
        Ready = true;
        int kept = 0;
        for (int i = 0; i < Quads.Count; i++)
        {
            var q = Quads[i];
            if (q.Tex == null && q.File != null && (q.Tex = page(q.File)) == null) { Left.Add("no bitmap"); continue; }
            Quads[kept++] = q;
        }
        if (kept < Quads.Count) Quads.RemoveRange(kept, Quads.Count - kept);
    }

    /// <summary>Holds no texture until it is asked for again (<see cref="TakeTextures"/>).</summary>
    internal void LetGoTextures()
    {
        Ready = false;
        for (int i = 0; i < Quads.Count; i++)
        {
            var q = Quads[i];
            q.Tex = null;
            Quads[i] = q;
        }
    }

    public bool HasAdd
    {
        get { foreach (var q in Quads) if (q.Add) return true; return false; }
    }

    public Rect2 Bounds
    {
        get
        {
            Rect2 r = default;
            bool any = false;
            foreach (var q in Quads)
            {
                var d = q.Turned ? q.Xf * q.Dst : q.Dst;
                r = any ? r.Merge(d) : d;
                any = true;
            }
            return r;
        }
    }

    static readonly Color[] fill = new Color[1];

    /// <summary>Issues the quads of one blend mode into <paramref name="ci"/>, moved by <paramref name="at"/>.</summary>
    public void Draw(Rid ci, Vector2 at, Color modulate, bool add = false)
    {
        for (int i = 0; i < Quads.Count; i++)
        {
            var q = Quads[i];
            if (q.Add != add) continue;
            var color = q.Mul * modulate;
            if (color.A <= 0) continue;
            var dst = q.Dst;
            if (q.Outline != null)
            {
                fill[0] = color;
                RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D(0, at));
                RenderingServer.CanvasItemAddPolygon(ci, q.Outline, fill);
                RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
                continue;
            }
            if (q.Turned) RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D(q.Xf.X, q.Xf.Y, q.Xf.Origin + at));
            else dst.Position += at;
            if (q.Tex != null) q.Tex.DrawRectRegion(ci, dst, q.Src, color);
            else RenderingServer.CanvasItemAddRect(ci, dst, color, false);
            if (q.Turned) RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
        }
    }

    public void Draw(Rid ci, Vector2 at) => Draw(ci, at, Colors.White);
}

/// <summary>Makes <see cref="NativePicture"/>s from the layouts <see cref="NativeArt"/> finds symbols in, and keeps them. One thread at a
/// time: a window's pictures can be flattened on a worker (<see cref="Prepare"/>) before the main thread has any use for them.</summary>
public sealed partial class NativePictures
{
    readonly NativeArt art;
    readonly string movie;
    readonly Dictionary<(string Symbol, int Frame, Transform2D Place, int Nested, string Part, string Within, int Outer), NativePicture> cache = new();
    readonly List<PictureQuad> pieces = new();      // the ones of the picture being flattened

    public NativePictures(NativeArt art, string movie) { this.art = art; this.movie = movie; }

    /// <summary>The symbol's frame placed by <paramref name="place"/>; an empty picture when the data has no such symbol.
    /// <paramref name="nested"/> is the frame of the clips inside it (they loop on their own).</summary>
    public NativePicture Get(string symbol, int frame, Transform2D place, int nested = 0) => Get(symbol, frame, place, nested, "", null);

    /// <summary>Some of the symbol's own children only: those <paramref name="keep"/> takes by instance name and class
    /// (<paramref name="part"/> names the choice, for the cache). With <paramref name="within"/> the choice and the frame are
    /// those of that child, drawn where the symbol has it and through the symbol's grid. <paramref name="from"/> and
    /// <paramref name="to"/> take the children of these depths only: what lies under or over something the window draws itself.
    /// <paramref name="nested"/> is the frame of the clips inside, as in Get; <paramref name="outer"/> is the symbol's own frame
    /// while <paramref name="frame"/> is the child's.</summary>
    public NativePicture Part(string symbol, string part, Func<string, string, bool> keep, int frame, Transform2D place, string within = null,
        int from = int.MinValue, int to = int.MaxValue, int outer = 0, int nested = 0) =>
        Get(symbol, frame, place, nested, part, keep, within, from, to, outer);

    NativePicture Get(string symbol, int frame, Transform2D place, int nested, string part, Func<string, string, bool> keep, string within = null,
        int from = int.MinValue, int to = int.MaxValue, int outer = 0)
    {
        var key = (symbol, frame, place, nested, part, within, outer);
        if (!cache.TryGetValue(key, out var p))
        {
            p = Flatten(symbol, frame, place, nested, keep, within, from, to, null, outer);
            if (!preparing) Late.Add(symbol);
            else if (p.NeedsTexture) return p;      // the main thread flattens it when it is first drawn
            cache[key] = p;
        }
        if (!p.Ready && !preparing) p.TakeTextures(Page);
        if (p.Left.Count > 0) Fail(symbol + ": " + p.Left[0]);
        return p;
    }

    /// <summary>The first thing the window needs that the player's UI packs do not have, null when nothing was missed so far. A
    /// window with such a gap is not shown: the movie's own window opens instead.</summary>
    public string Broken { get; private set; }
    public void Fail(string what) => Broken ??= what;

    bool preparing;
    /// <summary>The symbols flattened when they were drawn, not by <see cref="Prepare"/>.</summary>
    public readonly List<string> Late = new();
    /// <summary>The pictures made so far (for the scene test).</summary>
    internal IEnumerable<(string Name, NativePicture Picture)> Made =>
        cache.Select(p => ($"{p.Key.Symbol} {p.Key.Frame} {p.Key.Place} {p.Key.Nested} {p.Key.Part} {p.Key.Within} {p.Key.Outer}", p.Value));

    /// <summary>How many of them there are, without making their names.</summary>
    public int MadeCount => cache.Count;

    /// <summary>Runs <paramref name="ask"/>, which asks for the pictures a window will draw, without making a texture.</summary>
    public void Prepare(Action<NativePictures> ask)
    {
        preparing = true;
        try
        {
            ask(this);
            ask(this);      // finds every picture made: a release build compiles the finding here too, not at the first open
        }
        finally { preparing = false; }
    }

    /// <summary>The atlas files the pictures made so far lie in.</summary>
    public List<string> AtlasFiles()
    {
        var files = new List<string>();
        foreach (var p in AllPictures())
            foreach (var q in p.Quads)
                if (!string.IsNullOrEmpty(q.File) && !files.Contains(q.File)) files.Add(q.File);
        return files;
    }

    IEnumerable<NativePicture> AllPictures() =>
        cache.Values.Concat(StretchedPictures()).Concat(sweeps.Values.Concat(tracks.Values).SelectMany(s => s.Parts.Where(q => q.Pictures != null).SelectMany(q => q.Pictures)));

    /// <summary>The files of the pages the pictures hold now.</summary>
    internal List<string> HeldFiles() => pages.Keys.ToList();

    /// <summary>Lets go of every page: the pictures stay flattened and take their pages again when they are asked for. A page
    /// something else draws stays loaded (<see cref="UiAssets.Atlas"/> shares it).</summary>
    internal void LetGoPages()
    {
        foreach (var p in AllPictures()) p.LetGoTextures();
        pages.Clear();
    }

    // the pages the pictures lie in; a picture keeps its page's texture as long as this one does
    readonly Dictionary<string, Texture2D> pages = new();
    Texture2D Page(string file)
    {
        if (pages.TryGetValue(file, out var t)) return t;
        t = art.Assets.Atlas(file);
        if (t != null) pages[file] = t;
        return t;
    }

    /// <summary>How many times a symbol was walked into a picture so far (for the cost check).</summary>
    internal int Flattened { get; private set; }

    NativePicture Flatten(string symbol, int frame, Transform2D place, int nested, Func<string, string, bool> keep, string within, int from, int to,
        Vector2? fit = null, int outer = 0)
    {
        var p = new NativePicture();
        if (Found(symbol) is { } f)
            Walk(new Walker { Owner = this, To = p, Nested = nested, Keep = keep, Within = within, From = from, UpTo = to, Frame = frame, Fit = fit }, f.Scope, f.Id, within == null ? frame : outer, place);
        else p.Left.Add("no symbol " + symbol);
        return p;
    }

    /// <summary>Walks the symbol into the walker's picture, whose list is then as long as its pieces.
    /// <paramref name="own"/> is the scale the symbol's grid works by, <paramref name="place"/>'s when null.</summary>
    void Walk(Walker w, UiScope scope, int id, int frame, Transform2D place, Transform2D? own = null)
    {
        Flattened++;
        pieces.Clear();
        w.Symbol(scope, id, frame, place, own ?? place, Colors.White, false, null, null, 0);
        w.To.Quads.AddRange(pieces);
    }

    LayoutSymbol Read(string symbol) => Found(symbol) is { } f ? f.Scope.Read(f.Id) : null;
    static string ClassOf(UiScope scope, LayoutSymbol.Child k) => k.Class ?? (k.Id < 0 ? null : scope.Read(k.Id)?.Class);

    readonly Dictionary<string, (UiScope Scope, int Id)?> found = new();
    (UiScope Scope, int Id)? Found(string symbol) => found.TryGetValue(symbol, out var f) ? f : found[symbol] = art.Find(movie, symbol);
    readonly Dictionary<string, (UiScope Scope, int Id)?> classes = new();
    (UiScope Scope, int Id)? FoundClass(string cls) => cls == null ? null : classes.TryGetValue(cls, out var f) ? f : classes[cls] = art.FindClass(movie, cls);

    public NativePicture Get(string symbol, int frame = 0) => Get(symbol, frame, Transform2D.Identity);

    /// <summary>Where the symbol's first frame has a child, null when it has none of that name.</summary>
    public Vector2? PlaceOf(string symbol, string child) => TransformOf(symbol, child)?.Origin;

    /// <summary>How the symbol's first frame places a child, null when it has none of that name.</summary>
    public Transform2D? TransformOf(string symbol, string child)
    {
        foreach (var k in Read(symbol)?.Children ?? [])
            if (k.Name == child && k.First == 0) return NativeArt.Matrix(k.Place);
        return null;
    }

    /// <summary>How a frame of the symbol (from 0) places a child, null when that frame has none of that name.</summary>
    public Transform2D? TransformAt(string symbol, string child, int frame) => PlaceAt(symbol, child, frame)?.At;

    /// <summary>How a frame of the symbol (from 0) places a child and how much of it shows (0 to 1), null when that frame has none of
    /// that name. Of several with one name, or with none (null), <paramref name="index"/> counts from the bottom.</summary>
    public (Transform2D At, float Alpha)? PlaceAt(string symbol, string child, int frame, int index = 0)
    {
        foreach (var k in Read(symbol)?.Children ?? [])
        {
            if (k.Name != child || k.First > frame || k.Last < frame || index-- > 0) continue;
            var (xf, alpha, visible) = (k.Place, k.Color.MulA, k.Visible);
            foreach (var mv in k.Moves)
            {
                if (mv.Frame > frame) break;
                if (mv.Place is { } to) xf = to;
                if (mv.Color is { } color) alpha = color.MulA;
                if (mv.Visible is { } shown) visible = shown;
            }
            return (NativeArt.Matrix(xf), visible ? alpha : 0);
        }
        return null;
    }

    /// <summary>The outline of the first shape that masks other children of the symbol, in the symbol's coordinates; null without one.
    /// A mask that is a sprite (a fill's sliding box) does not count.</summary>
    public Vector2[] MaskOf(string symbol)
    {
        if (Found(symbol) is not { } f) return null;
        foreach (var k in f.Scope.Read(f.Id)?.Children ?? [])
        {
            if (k.Clip < 0 || k.Id < 0 || f.Scope.Read(k.Id) is not { Kind: LayoutSymbol.Kinds.Shape, Paths.Length: > 0 } mask) continue;
            var pts = Points(mask.Paths[0]);
            var xf = NativeArt.Matrix(k.Place);
            for (int i = 0; i < pts.Length; i++) pts[i] = xf * pts[i];
            return pts;
        }
        return null;
    }

    /// <summary>The colour a frame of the symbol (from 0) gives a child, null when that frame has none of that name.</summary>
    public Color? ColorAt(string symbol, string child, int frame)
    {
        if (Read(symbol) is not { } sym) return null;
        foreach (var k in sym.Children)
        {
            if (k.Name != child || k.First > frame || k.Last < frame) continue;
            var color = k.Color;
            foreach (var mv in k.Moves)
                if (mv.Frame <= frame && mv.Color is { } to) color = to;
            return NativeArt.Mul(color);
        }
        return null;
    }

    /// <summary>The colour the symbol gives its first child that is a <paramref name="cls"/>, null when it has none.</summary>
    public Color? ColorOf(string symbol, string cls)
    {
        if (Found(symbol) is { } f)
            foreach (var k in f.Scope.Read(f.Id)?.Children ?? [])
                if (ClassOf(f.Scope, k) == cls) return NativeArt.Mul(k.Color);
        return null;
    }

    /// <summary>The box a child of the symbol's first frame takes, null when it has none of that name.</summary>
    public Rect2? BoundsOf(string symbol, string child)
    {
        if (Found(symbol) is { } f)
            foreach (var k in f.Scope.Read(f.Id)?.Children ?? [])
                if (k.Name == child && k.First == 0 && k.Id >= 0) return NativeArt.Matrix(k.Place) * NativeArt.Box(f.Scope.Read(k.Id)?.Bounds);
        return null;
    }

    /// <summary>The number of frames of a child of the symbol's first frame, 0 when it has none of that name. A child without a class
    /// of its own can only be reached this way.</summary>
    public int FramesOf(string symbol, string child)
    {
        if (Found(symbol) is { } f)
            foreach (var k in f.Scope.Read(f.Id)?.Children ?? [])
                if (k.Name == child && k.First == 0) return k.Id < 0 ? Timeline(k.Class).Frames : f.Scope.Read(k.Id)?.Frames ?? 1;
        return 0;
    }

    /// <summary>The class of a named child, null when it has none: the number in a generated name differs between the data sets.</summary>
    public string ClassOf(string symbol, string child)
    {
        if (Found(symbol) is { } f)
            foreach (var k in f.Scope.Read(f.Id)?.Children ?? [])
                if (k.Name == child && ClassOf(f.Scope, k) is { } c) return c;
        return null;
    }

    public bool Has(string symbol) => Found(symbol) != null;

    /// <summary>The movie a symbol is defined in: an IMG tag's name in its texts is looked up there first.</summary>
    public string MovieOf(string symbol) => Found(symbol)?.Scope.MovieKey ?? movie;

    /// <summary>The frame rate of the window's own movie: everything on its stage runs at it.</summary>
    public double Rate => art.Fps(movie);

    /// <summary>The rate a symbol plays at in this movie (<see cref="NativeArt.Fps"/>).</summary>
    public double Fps(string symbol) => art.Fps(movie, symbol);

    /// <summary>The frame of a label, 0 when the symbol has none of that name.</summary>
    public int FrameOf(string symbol, string label) => Timeline(symbol).Labels.TryGetValue(label, out int f) ? f : 0;

    const int MaxStretched = 128;
    int stretchedCount;
    readonly Dictionary<string, Stretched> stretched = new();     // by symbol, the last made first

    /// <summary>A symbol at one size. By the symbol's name alone, so that the release build holds the dictionary's code.</summary>
    sealed record Stretched(string Part, int Frame, float W, float H, NativePicture Picture, Stretched Next);

    IEnumerable<NativePicture> StretchedPictures()
    {
        foreach (var last in stretched.Values)
            for (var s = last; s != null; s = s.Next) yield return s.Picture;
    }

    /// <summary>The symbol stretched to a size, its grid's corners kept: a box whose size follows its content. The last sizes stay
    /// made. <paramref name="keep"/> as in <see cref="Part"/>, <paramref name="frame"/> the symbol's own.</summary>
    public NativePicture Stretch(string symbol, float w, float h, string part = "", Func<string, string, bool> keep = null, int frame = 0)
    {
        stretched.TryGetValue(symbol, out var last);
        NativePicture p = null;
        for (var s = last; s != null && p == null; s = s.Next) if (s.W == w && s.H == h && s.Frame == -1 - frame && s.Part == part) p = s.Picture;
        if (p == null)
        {
            if (stretchedCount >= MaxStretched) { stretched.Clear(); stretchedCount = 0; last = null; }
            var natural = NativeArt.Box(Read(symbol)?.Bounds) is var b && b.Size.X > 0 && b.Size.Y > 0 ? b.Size : new Vector2(w, h);
            p = Flatten(symbol, frame, new Transform2D(new Vector2(w / natural.X, 0), new Vector2(0, h / natural.Y), Vector2.Zero), 0, keep, null, int.MinValue, int.MaxValue);
            stretched[symbol] = new Stretched(part, -1 - frame, w, h, p, last);
            stretchedCount++;
        }
        if (!p.Ready && !preparing) p.TakeTextures(Page);
        if (p.Left.Count > 0) Fail(symbol + ": " + p.Left[0]);
        return p;
    }

    /// <summary>One child of the symbol's frame alone, made as large as <paramref name="size"/> through its own grid, from the
    /// picture's corner: what a window does that sets the child's width and height. The last sizes stay made.</summary>
    /// <param name="within">The child whose own child it is; it is then drawn where the symbol's first frame has that one.</param>
    public NativePicture Fitted(string symbol, string child, int frame, Vector2 size, string within = null)
    {
        stretched.TryGetValue(symbol, out var last);
        NativePicture p = null;
        for (var s = last; s != null && p == null; s = s.Next) if (s.W == size.X && s.H == size.Y && s.Frame == frame && s.Part == child) p = s.Picture;
        if (p == null)
        {
            if (stretchedCount >= MaxStretched) { stretched.Clear(); stretchedCount = 0; last = null; }
            p = Flatten(symbol, frame, Transform2D.Identity, 0, (n, _) => n == child, within, int.MinValue, int.MaxValue, size);
            stretched[symbol] = new Stretched(child, frame, size.X, size.Y, p, last);
            stretchedCount++;
        }
        if (!p.Ready && !preparing) p.TakeTextures(Page);
        if (p.Left.Count > 0) Fail(symbol + ": " + p.Left[0]);
        return p;
    }

    /// <summary>What of the pictures made so far could not be drawn.</summary>
    public IEnumerable<string> Missing => cache.SelectMany(p => p.Value.Left.Select(l => p.Key.Symbol + ": " + l)).Distinct();

    /// <summary>The parts asked of a symbol that has children, where no picture made so far took one of them: a name the symbol does not
    /// have (for the scene test).</summary>
    internal IEnumerable<string> Unknown => cache.Where(p => p.Key.Part != null && Read(p.Key.Symbol) is { Children.Length: > 0 })
        .GroupBy(p => (p.Key.Symbol, p.Key.Part, p.Key.Within)).Where(g => !g.Any(p => p.Value.Took)).Select(g => $"{g.Key.Symbol} {g.Key.Part} {g.Key.Within}".TrimEnd())
        .Concat(stretched.Where(p => Read(p.Key) is { Children.Length: > 0 }).SelectMany(p => Fits(p.Value).GroupBy(s => s.Part).Where(g => !g.Any(s => s.Picture.Took)).Select(g => p.Key + " " + g.Key)));

    // the pictures of one child alone
    static IEnumerable<Stretched> Fits(Stretched last)
    {
        for (var s = last; s != null; s = s.Next) if (s.Frame >= 0) yield return s;
    }

    /// <summary>The frames of a part's state: the label's, and the one its animation rests at.</summary>
    public sealed record StateSpan(int First, int End);
    readonly Dictionary<string, Dictionary<string, StateSpan>> states = new();

    /// <summary>The frames of a state of the symbol; a "selected_" state the symbol does not have is the plain one, any other its first frame.</summary>
    public StateSpan State(string symbol, string state)
    {
        if (!states.TryGetValue(symbol, out var spans)) states[symbol] = spans = new();
        if (spans.TryGetValue(state, out var span)) return span;
        var (labels, frames) = Timeline(symbol);
        if (labels.TryGetValue(state, out int first)) span = new(first, Math.Max(first, NativeArt.RestFrame(labels, frames, state)));
        else span = state.StartsWith("selected_") ? State(symbol, state["selected_".Length..]) : new(0, 0);
        return spans[state] = span;
    }

    readonly Dictionary<string, (Dictionary<string, int> Labels, int Frames)> timelines = new();
    public (Dictionary<string, int> Labels, int Frames) Timeline(string symbol)
    {
        if (!timelines.TryGetValue(symbol, out var t)) timelines[symbol] = t = art.Timeline(movie, symbol);
        return t;
    }

    /// <summary>A shape's paths as rectangles in their colours and its fills' matrices, worked out once for every picture (of any
    /// window) that has the shape in it. A path that no rectangle draws has no box (<see cref="PictureQuad.Outline"/>).</summary>
    sealed class Filled
    {
        public (Color Color, Rect2? Box)[] Paths;
        public Transform2D[] Fills;

        static readonly ConditionalWeakTable<LayoutSymbol, Filled> made = new();
        public static Filled Of(LayoutSymbol shape) => made.GetValue(shape, static s => new Filled
        {
            Paths = Array.ConvertAll(s.Paths, static p => (UiBuilder.ParseColor(p.Fill, Colors.White), ShapeDraw.FillRect(Points(p)))),
            Fills = Array.ConvertAll(s.Fills, static f => new Transform2D(new Vector2(f.Place.A, f.Place.B) / 20f, new Vector2(f.Place.C, f.Place.D) / 20f,
                new Vector2(f.Place.X, f.Place.Y))),
        });
    }

    static Vector2[] Points(in LayoutSymbol.Path p)
    {
        var pts = new Vector2[p.Points.Length / 2];
        for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(p.Points[2 * i], p.Points[2 * i + 1]);
        return pts;
    }

    /// <summary>What a symbol's timeline does with one of its children, for a window that keeps the child in a layer of its own and
    /// moves that instead of drawing the symbol again.</summary>
    public sealed class Placed
    {
        readonly LayoutSymbol.Child kid;
        internal Placed(LayoutSymbol.Child kid) { this.kid = kid; Symbol = "#" + kid.Id; }
        /// <summary>The child's symbol, for <see cref="Get(string, int)"/>.</summary>
        public string Symbol { get; }
        public string Name => kid.Name;
        public bool Add => kid.Blend == 8;   // SWF blend mode 8: add
        /// <summary>Where a frame has the child, and how strong; a strength of 0 where it has none.</summary>
        public (Transform2D Place, float Alpha) At(int frame)
        {
            var (place, color, visible) = (kid.Place, kid.Color, kid.Visible);
            if (frame < kid.First || frame > kid.Last) return (NativeArt.Matrix(place), 0);
            foreach (var mv in kid.Moves)
            {
                if (mv.Frame > frame) break;
                if (mv.Place is { } to) place = to;
                if (mv.Color is { } c) color = c;
                if (mv.Visible is { } v) visible = v;
            }
            return (NativeArt.Matrix(place), visible ? NativeArt.Mul(color).A : 0);
        }
    }

    /// <summary>The children a symbol's timeline places by their id, from the back to the front.</summary>
    public Placed[] PlacedIn(string symbol)
    {
        if (Read(symbol) is { } sym) return sym.Children.Where(k => k.Id >= 0).Select(k => new Placed(k)).ToArray();
        Fail("no symbol " + symbol);
        return [];
    }

    /// <summary>A scale-9 sprite's grid at one placement: the placement's lengths stretch the grid, its turn stays outside.</summary>
    sealed class Grid
    {
        public NineCtx Nine;
        public Transform2D Outer;      // the grid sprite's turn and place, over the stretched size
        public Vector2 Shift;          // from the mapped point to the point the placement gives
        public Transform2D Inner = Transform2D.Identity;   // content to the grid sprite
        public Vector2 Point(float x, float y) => new Vector2(Nine.MapX(x), Nine.MapY(y)) + Shift;
        /// <summary>The points of an outline and those where it goes over a line of the grid: between two of them the grid stretches
        /// all alike, so the edges stay straight.</summary>
        public List<Vector2> Parted(Vector2[] points, int count)
        {
            var g = Nine.Grid;
            var all = new List<Vector2>(count + 8);
            Span<float> cuts = stackalloc float[4];
            for (int i = 0; i < count; i++)
            {
                Vector2 a = Inner * points[i], b = Inner * points[(i + 1) % count];
                cuts[0] = (g.Position.X - a.X) / (b.X - a.X);
                cuts[1] = (g.End.X - a.X) / (b.X - a.X);
                cuts[2] = (g.Position.Y - a.Y) / (b.Y - a.Y);
                cuts[3] = (g.End.Y - a.Y) / (b.Y - a.Y);
                cuts.Sort();
                all.Add(a);
                float last = 0;
                foreach (float t in cuts) if (t > last + 1e-4f && t < 1 - 1e-4f) { all.Add(a.Lerp(b, t)); last = t; }
            }
            return all;
        }
    }

    sealed class Walker
    {
        public NativePictures Owner;
        public NativePicture To;
        public int Nested;
        public Func<string, string, bool> Keep;
        /// <summary>The one child to draw, <see cref="Keep"/> and <see cref="Frame"/> are then its; null for the symbol itself.</summary>
        public string Within;
        /// <summary>The depths <see cref="Keep"/> chooses from.</summary>
        public int From, UpTo;
        public int Frame;
        /// <summary>The size the symbol's own children get instead of their placement; null leaves them where they are.</summary>
        public Vector2? Fit;
        bool grey;

        /// <summary>Deeper than any symbol of the game's movies nests; a loop in broken data ends here.</summary>
        const int MaxDepth = 24;

        public void Symbol(UiScope scope, int id, int frame, Transform2D xf, Transform2D own, Color mul, bool add, Grid grid, Rect2? clip, int depth)
        {
            var sym = scope.Read(id);
            if (sym == null || depth > MaxDepth) return;
            if (NativeArt.Box(sym.Scale9) is var g && g.Size.X > 0 && g.Size.Y > 0)
            {
                var b = NativeArt.Box(sym.Bounds);
                // as in the view: a grid ends the reach of the grid around it, and maps by its sprite's own scale only
                grid = null;
                float sx = own.X.Length(), sy = own.Y.Length();
                if (Math.Abs(sx - 1) > 1e-4f || Math.Abs(sy - 1) > 1e-4f)
                    grid = new Grid
                    {
                        Nine = new NineCtx { Grid = g, Bounds = b, Sx = sx, Sy = sy },
                        Outer = new Transform2D(sx > 0 ? xf.X / sx : Vector2.Right, sy > 0 ? xf.Y / sy : Vector2.Down, xf.Origin),
                        Shift = b.Position * new Vector2(sx, sy) - b.Position,
                    };
            }
            switch (sym.Kind)
            {
                case LayoutSymbol.Kinds.Shape: Shape(sym, scope, xf, mul, add, grid, clip); break;
                case LayoutSymbol.Kinds.Sprite: Sprite(sym, scope, frame, xf, mul, add, grid, clip, depth); break;
            }
        }

        void Sprite(LayoutSymbol sym, UiScope scope, int frame, Transform2D xf, Color mul, bool add, Grid grid, Rect2? clip, int depth)
        {
            List<(int Until, Rect2 Rect)> masks = null;
            foreach (var c in sym.Children)
            {
                if (c.First > frame || c.Last < frame) continue;
                if (depth == 0 && Within != null && c.Name != Within) continue;
                if (depth == (Within == null ? 0 : 1))
                {
                    if (Keep != null && (c.Depth < From || c.Depth > UpTo || !Keep(c.Name, c.Class))) continue;
                    To.Took = true;
                }
                var placed = c.Place;
                var col = c.Color;
                bool visible = c.Visible, lights = c.Blend == 8, takes = c.Grey, before = grey;
                foreach (var mv in c.Moves)
                {
                    if (mv.Frame > frame) break;
                    if (mv.Place is { } mx) placed = mx;
                    if (mv.Color is { } mc) col = mc;
                    if (mv.Visible is { } v) visible = v;
                    if (mv.Blend is { } a) lights = a == 8;
                    if (mv.Grey is { } g) takes = g;
                }
                var m = NativeArt.Matrix(placed);
                var childScope = scope;
                int id = c.Id;
                // an image a movie exports, placed by its name (the "new" mark's icon_new.png): the sprite's own movie is asked
                // first, then the window's (As3View does the same); or one of the sprite's own movie, placed by its id
                (string File, Rect2 Region)? image = null;
                if (id < 0)
                {
                    if (Owner.FoundClass(c.Class) is { } r) (childScope, id) = r;
                    else if (c.Class != null && Owner.art.Assets.ExportedImageRegion(scope.MovieKey, Owner.movie, c.Class) is { File: not null } named) image = named;
                    else { if (c.Class != null) To.Left.Add("no class " + c.Class); continue; }
                }
                var cs = image == null ? childScope.Read(id) : null;
                if (cs == null && image == null && (image = childScope.AtlasPiece(id)) == null) continue;
                if (depth == (Within == null ? 0 : 1) && Fit is { } fit && cs != null && NativeArt.Box(cs.Bounds) is var natural && natural.HasArea())
                {
                    var k = fit / natural.Size;
                    m = new Transform2D(new Vector2(k.X, 0), new Vector2(0, k.Y), -natural.Position * k);
                }
                var at = xf * m;
                if (c.Clip >= 0)
                {
                    Rect2? box = image is { } mask ? new Rect2(Vector2.Zero, mask.Region.Size) : cs.Bounds != null ? NativeArt.Box(cs.Bounds) : null;
                    if (box is not { } mb || !Straight(at)) { To.Left.Add("mask"); continue; }
                    (masks ??= new()).Add((c.Clip, (at * mb).Abs()));
                    continue;
                }
                if (!visible || col.MulA <= 0) continue;
                bool childAdd = add || lights;       // SWF blend mode 8: add
                // an additive light painted over by one colour: the lights of the packs are white, so that colour is what is left
                if (childAdd && col is { MulR: 0, MulG: 0, MulB: 0, AddA: 0 }) col = new(col.AddR / 255, col.AddG / 255, col.AddB / 255, col.MulA, 0, 0, 0, 0);
                if (col.AddR != 0 || col.AddG != 0 || col.AddB != 0 || col.AddA != 0) To.Left.Add(c.Name is { Length: > 0 } ? $"colour offset on {c.Name}" : $"colour offset at depth {c.Depth}");
                var tint = mul * NativeArt.Mul(col);
                var cut = clip;
                if (masks != null)
                    foreach (var (until, rect) in masks)
                        if (c.Depth <= until) cut = cut is { } old ? old.Intersection(rect) : rect;
                if (cs is { Kind: LayoutSymbol.Kinds.Text })
                {
                    if (cs.Bounds == null) continue;
                    var tb = NativeArt.Box(cs.Bounds);
                    To.Texts.Add(new PictureText(c.Name, at * tb, tb.Position, new Vector2(at.X.Length(), at.Y.Length()), new PaintStyle(cs.Text, c.Filters), (string)cs.Text?["initial"] ?? "")
                    {
                        Turned = at.X.Y != 0 || at.Y.X != 0 ? (tb, at) : null,
                        Margins = new Vector2(UiBuilder.F(cs.Text?["leftMargin"], 0), UiBuilder.F(cs.Text?["rightMargin"], 0)),
                    });
                    continue;
                }
                var inner = grid == null ? null : new Grid { Nine = grid.Nine, Outer = grid.Outer, Shift = grid.Shift, Inner = grid.Inner * m };
                grey |= takes;
                if (image is { } im) { Bitmap(null, im.File, im.Region, Transform2D.Identity, at, tint, childAdd, inner, cut); grey = before; continue; }
                int frames = Nested == 0 ? 1 : cs.Frames;
                Symbol(childScope, id, depth == 0 && Within != null ? Frame : frames > 1 ? Nested % frames : 0, at, m, tint, childAdd, inner, cut, depth + 1);
                grey = before;
            }
        }

        static bool Straight(Transform2D t) => Math.Abs(t.X.Y) < 1e-4f && Math.Abs(t.Y.X) < 1e-4f;

        void Shape(LayoutSymbol sym, UiScope scope, Transform2D xf, Color mul, bool add, Grid grid, Rect2? clip)
        {
            var filled = Filled.Of(sym);
            for (int n = 0; n < filled.Paths.Length; n++)
            {
                var (fill, box) = filled.Paths[n];
                var color = fill * mul;
                if (color.A < 1.5f / 255) continue;      // hit areas
                if (box is not { } r) { Outline(Points(sym.Paths[n]), xf, color, add, grid, clip); continue; }
                r = r.Abs();
                if (grid != null)
                {
                    var gr = (grid.Inner * r).Abs();
                    Vector2 p0 = grid.Point(gr.Position.X, gr.Position.Y), p1 = grid.Point(gr.End.X, gr.End.Y);
                    Put(null, null, default, new Rect2(p0, p1 - p0), grid.Outer, color, add, clip);
                }
                else Put(null, null, default, r, xf, color, add, clip);
            }
            for (int i = 0; i < sym.Fills.Length; i++)
            {
                int id = sym.Fills[i].Bitmap;
                Texture2D tex = null;
                string file = null;
                Rect2 region;
                if (scope.AtlasPiece(id) is { } piece) (file, region) = piece;
                else if (Owner.preparing) { To.NeedsTexture = true; continue; }
                else if (scope.Bitmap(id) is { } whole)
                {
                    (tex, region) = whole;
                    Owner.pages[file = scope.AtlasFile(id)] = tex;
                }
                else { To.Left.Add("no bitmap"); continue; }
                Bitmap(tex, file, region, filled.Fills[i], xf, mul, add, grid, clip);
            }
        }

        /// <summary>A path that is no rectangle: its points at their places, through a grid as well; not where a mask cuts it.</summary>
        void Outline(Vector2[] points, Transform2D xf, Color color, bool add, Grid grid, Rect2? clip)
        {
            int count = points.Length;
            if (count > 1 && points[0].IsEqualApprox(points[count - 1])) count--;    // closed by its first point again
            if (count < 3) { To.Left.Add("polygon of two points"); return; }
            Vector2[] at;
            if (grid != null)
            {
                var parted = grid.Parted(points, count);
                at = new Vector2[parted.Count];
                for (int i = 0; i < at.Length; i++) at[i] = grid.Outer * grid.Point(parted[i].X, parted[i].Y);
            }
            else
            {
                at = new Vector2[count];
                for (int i = 0; i < count; i++) at[i] = xf * points[i];
            }
            var box = new Rect2(at[0], Vector2.Zero);
            foreach (var p in at) box = box.Expand(p);
            if (clip is { } c && !c.Encloses(box)) { To.Left.Add("polygon cut by a mask"); return; }
            Owner.pieces.Add(new PictureQuad { Dst = box, Mul = color, Add = add, Grey = grey, Outline = at });
        }

        void Bitmap(Texture2D tex, string file, Rect2 region, Transform2D fm, Transform2D xf, Color mul, bool add, Grid grid, Rect2? clip)
        {
            var size = region.Size;
            if (grid == null) { Put(tex, file, region, new Rect2(Vector2.Zero, size), xf * fm, mul, add, clip); return; }
            var inGrid = grid.Inner * fm;
            // a turn that moves no pixel over the bitmap is dropped, as the shape drawing does
            if (Math.Abs(inGrid.X.Y) * size.X > 0.5f || Math.Abs(inGrid.Y.X) * size.Y > 0.5f) { To.Left.Add("turned grid piece"); return; }
            Cells(tex, file, region, new Rect2(inGrid.Origin, size * new Vector2(inGrid.X.X, inGrid.Y.Y)), grid, mul, add, clip);
        }

        /// <summary>A grid shape's bitmap cut at the grid's lines, each cell at its stretched place.</summary>
        void Cells(Texture2D tex, string file, Rect2 src, Rect2 dest, Grid grid, Color mul, bool add, Rect2? clip)
        {
            var g = grid.Nine.Grid;
            Span<float> xs = stackalloc float[] { float.NegativeInfinity, g.Position.X, g.End.X, float.PositiveInfinity };
            Span<float> ys = stackalloc float[] { float.NegativeInfinity, g.Position.Y, g.End.Y, float.PositiveInfinity };
            bool mx = dest.Size.X < 0, my = dest.Size.Y < 0;
            var d = dest.Abs();
            float fx = src.Size.X / d.Size.X, fy = src.Size.Y / d.Size.Y;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    float x0 = Math.Max(d.Position.X, xs[i]), x1 = Math.Min(d.End.X, xs[i + 1]);
                    float y0 = Math.Max(d.Position.Y, ys[j]), y1 = Math.Min(d.End.Y, ys[j + 1]);
                    if (x1 <= x0 || y1 <= y0) continue;
                    float u = mx ? d.End.X - x1 : x0 - d.Position.X, v = my ? d.End.Y - y1 : y0 - d.Position.Y;
                    var s = new Rect2(src.Position.X + u * fx, src.Position.Y + v * fy, (x1 - x0) * fx, (y1 - y0) * fy);
                    Vector2 p0 = grid.Point(x0, y0), p1 = grid.Point(x1, y1);
                    var size = p1 - p0;
                    // a mirrored bitmap: the cell drawn through a mirror about its own far edge
                    var turn = new Transform2D(new Vector2(mx ? -1 : 1, 0), new Vector2(0, my ? -1 : 1), new Vector2(mx ? p1.X : p0.X, my ? p1.Y : p0.Y));
                    Put(tex, file, s, new Rect2(Vector2.Zero, size), grid.Outer * turn, mul, add, clip);
                }
        }

        void Put(Texture2D tex, string file, Rect2 src, Rect2 local, Transform2D xf, Color mul, bool add, Rect2? clip)
        {
            bool plain = Straight(xf) && xf.X.X > 0 && xf.Y.Y > 0;
            var q = new PictureQuad { Tex = tex, File = file, Src = src, Mul = mul, Add = add, Grey = grey, Turned = !plain, Xf = xf, Dst = local };
            if (plain) q.Dst = new Rect2(xf.Origin + local.Position * new Vector2(xf.X.X, xf.Y.Y), local.Size * new Vector2(xf.X.X, xf.Y.Y));
            if (clip is { } c)
            {
                if (!plain) { if (!c.Encloses(xf * local)) To.Cut = To.Cut is { } old ? old.Merge(c) : c; }
                else
                {
                    var d = q.Dst.Intersection(c);
                    if (d.Size.X <= 0 || d.Size.Y <= 0) return;
                    var k = src.Size / q.Dst.Size;
                    q.Src = new Rect2(src.Position + (d.Position - q.Dst.Position) * k, d.Size * k);
                    q.Dst = d;
                }
            }
            if (q.Dst.Size.X != 0 && q.Dst.Size.Y != 0) Owner.pieces.Add(q);
        }
    }
}
