using Godot;
using Ms2.Formats.Pixels;
using Ms2.Ui;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// What the phone windows are drawn with: the client's own window, button and field art, made larger once to the size it is drawn at
/// on this screen, and the icons as clean shapes. Made on a worker (<see cref="Start"/>); the textures are made when they are first drawn.
/// </summary>
public sealed class PhoneArt
{
    /// <summary>A stretched picture: the client's sprite, what of its edges keeps its shape (top, right, bottom, left), and how wide
    /// these edges are drawn at the plan's size.</summary>
    readonly record struct Frame(string Sprite, int Top, int Side, int DrawnTop, int DrawnSide, bool Steel = false, bool Shadowed = false);

    static readonly Dictionary<PhoneLook, Frame> Frames = new()
    {
        [PhoneLook.Window] = new("component_v1#export_dialog_bg", 53, 8, 195, 16, Steel: true),
        [PhoneLook.Panel] = new("component_v1#export_image_viewer", 1, 1, 3, 3),
        [PhoneLook.Grey] = new("component_v1#export_btn_type_a_168_54", 9, 7, 18, 14, Shadowed: true),
        [PhoneLook.Yellow] = new("component_v1#export_btn_type_b_168_54", 9, 7, 18, 14, Shadowed: true),
        [PhoneLook.Off] = new("component_v1#export_btn_type_b_168_54@50", 8, 8, 16, 16),
        [PhoneLook.Field] = new("component_v1#export_input_token", 8, 8, 16, 16),
        [PhoneLook.Slot] = new("component_v1#export_renderer_edititem/m_bg", 8, 8, 14, 14),
    };

    /// <summary>How an icon's shape is found: its dark or light strokes on a ground, or what is not transparent.</summary>
    enum Cut { Own, Dark, Light, Alpha }

    /// <summary>The icons the windows' shared parts use. Any other name is a sprite's (<see cref="Sprite"/>), with ":dark", ":light" or ":alpha" when
    /// only its shape is wanted, or ":all" when it is made of several that lie on each other (a box and its tick), ":still" for those without the
    /// lights that shine over them, and "/down" after
    /// it for a shape that points right and has to point down.</summary>
    static readonly Dictionary<string, string> Names = new()
    {
        ["close"] = "component_v1#export_btn_close_40x40@9:dark", ["search"] = "component_v1#export_btn_search:dark", ["lock"] = "component_v1#export_slot_condition_lock:light",
        ["arrow"] = "component_v1#export_btn_page_next:alpha", ["down"] = "component_v1#export_btn_page_next:alpha/down", ["back"] = "component_v1#export_lobbyicon_prev2:alpha", ["gear"] = "component_v1#export_lobbyicon_option:alpha",
        // the signs of the money inside the texts
        ["export_common_icon_meso"] = "component_v1#export_icon_meso", ["export_common_icon_meso_h21"] = "component_v1#export_icon_meso", ["export_common_icon_merat"] = "component_v1#export_icon_merat",
    };

    /// <summary>An engine call the worker makes too: not beside the quit, and none after it.</summary>
    static T Gated<T>(Func<T> make)
    {
        lock (EngineCalls.Gate) return EngineCalls.Closed ? throw new OperationCanceledException() : make();
    }

    /// <summary>Straight-alpha pixels, 4 bytes each.</summary>
    sealed record Pixels(int W, int H, byte[] D)
    {
        public Pixels Crop(int x, int y, int w, int h)
        {
            (w, h) = (Math.Max(1, w), Math.Max(1, h));
            var d = new byte[w * h * 4];
            for (int r = 0; r < h; r++)
                for (int c = 0; c < w; c++)
                    if (x + c >= 0 && x + c < W && y + r >= 0 && y + r < H) Buffer.BlockCopy(D, ((y + r) * W + x + c) * 4, d, (r * w + c) * 4, 4);
            return new Pixels(w, h, d);
        }

        /// <summary>A quarter turn: what points right points down.</summary>
        public Pixels Turned()
        {
            var d = new byte[D.Length];
            for (int r = 0; r < H; r++)
                for (int c = 0; c < W; c++) Buffer.BlockCopy(D, (r * W + c) * 4, d, (c * H + H - 1 - r) * 4, 4);
            return new Pixels(H, W, d);
        }

        /// <summary>Without the rows and columns at its edges that nothing is seen of.</summary>
        public Pixels Trim(int seen)
        {
            int x0 = W, y0 = H, x1 = -1, y1 = -1;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (D[(y * W + x) * 4 + 3] >= seen) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = y; }
            return x1 < 0 ? this : Crop(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        public Image ToImage() => Gated(() => Image.CreateFromData(W, H, false, Image.Format.Rgba8, D));

        public Pixels Sized(int w, int h, Image.Interpolation how)
        {
            (w, h) = (Math.Max(1, w), Math.Max(1, h));
            if (w == W && h == H) return this;
            var d = (byte[])D.Clone();
            // the colour of a transparent pixel must not run into its neighbours
            for (int i = 0; i < d.Length; i += 4) for (int c = 0; c < 3; c++) d[i + c] = (byte)((d[i + c] * d[i + 3] + 127) / 255);
            d = Gated(() =>
            {
                using var img = Image.CreateFromData(W, H, false, Image.Format.Rgba8, d);
                img.Resize(w, h, how);
                return img.GetData();
            });
            for (int i = 0; i < d.Length; i += 4) if (d[i + 3] is > 0 and < 255) for (int c = 0; c < 3; c++) d[i + c] = (byte)Math.Min(255, (d[i + c] * 255 + d[i + 3] / 2) / d[i + 3]);
            return new Pixels(w, h, d);
        }

        public double Light(int i) => 0.299 * D[i] + 0.587 * D[i + 1] + 0.114 * D[i + 2];
    }

    /// <summary>A frame as it is drawn: its texture and the edges that keep their size, or a line of one colour around a ground.</summary>
    public sealed class Stretched
    {
        internal Image Made;
        /// <summary>The line's width in pixels; 0 = the frame is a texture with edges.</summary>
        public int Line;
        /// <summary>The colours of the line and of the ground; a texture that is there is the ground.</summary>
        public Color LineColor, Ground;
        internal bool Shadowed;
        Texture2D texture;
        public Vector2 TopLeft, BottomRight;
        public Texture2D Texture
        {
            get
            {
                if (texture != null || Made == null) return texture;
                texture = ImageTexture.CreateFromImage(Made);
                Made.Dispose();
                Made = null;
                return texture;
            }
        }
    }

    readonly UiAssets assets;
    readonly NativeArt layouts;
    readonly PhoneMetrics m;
    readonly Dictionary<string, NativePictures> movies = new();
    readonly Dictionary<string, Pixels> pages = new();
    readonly Dictionary<PhoneLook, Stretched> frames = new();
    readonly Dictionary<string, Pixels> icons = new();       // by the name that a window gives; null = there is none
    readonly Dictionary<(string, int, int), Texture2D> drawn = new();
    /// <summary>The pictures inside the slots, as the bag's window draws them.</summary>
    public NativeWindowArt Slots { get; private set; }
    /// <summary>The sprites the player's data lacks.</summary>
    public readonly List<string> Missing = new();
    /// <summary>The icons nobody named to <see cref="Start"/>, made when they were drawn.</summary>
    public readonly List<string> Late = new();

    /// <summary>The movie whose shared symbols the slots show.</summary>
    const string SlotMovie = "uiinventorydialog";
    static void AskSlots(NativePictures pics) { foreach (var s in Ms2.Ui.Hud.BagSlotLook.Symbols) pics.Get(s, 0); }

    PhoneArt(UiAssets assets, PhoneMetrics m, IEnumerable<string> names)
    {
        (this.assets, this.m) = (assets, m);
        layouts = new NativeArt(assets);
        foreach (var (look, f) in Frames) frames[look] = Make(f);
        frames[PhoneLook.Cell] = new Stretched { Line = m.S(3), LineColor = Rgb(0x08090b), Ground = Rgb(0x2c2f34) };
        frames[PhoneLook.CellOn] = Glowing();
        frames[PhoneLook.Card] = new Stretched { Line = m.S(3), LineColor = Rgb(0x3c434d), Ground = Rgb(0x23272d) };
        frames[PhoneLook.CardHead] = new Stretched { Line = m.S(3), LineColor = Rgb(0x4a525e), Ground = Rgb(0x343a43) };
        frames[PhoneLook.CardOn] = new Stretched { Line = m.S(3), LineColor = Rgb(PhoneKit.Gold), Ground = Rgb(0x4a3d12) };
        icons[PhoneIcon.Fill] = new Pixels(1, 1, new byte[] { 255, 255, 255, 255 });
        foreach (var n in Names.Keys.Concat(names).SelectMany(Whole)) Master(n);
        pages.Clear();
        movies.Clear();
    }

    readonly List<string> groups = new();

    /// <summary>"movie#name*": every sprite of the movie that begins so, for a picture whose name the game's data gives.</summary>
    IEnumerable<string> Whole(string name)
    {
        if (!name.EndsWith('*')) return new[] { name };
        string all = name[..^1], movie = all[..(all.IndexOf('#') + 1)];
        groups.Add(all);
        return layouts.ClassesOf(movie[..^1], all[movie.Length..]).Distinct().Select(c => movie + c).ToList();
    }

    public PhoneMetrics Metrics => m;

    /// <summary>Makes the art for this screen on a worker. <paramref name="icons"/>: the icons the window shows beside the shared ones.
    /// <paramref name="slots"/>: the window shows items.</summary>
    public static Task<PhoneArt> Start(UiAssets assets, PhoneMetrics m, IEnumerable<string> icons, bool slots = true)
    {
        var pictures = slots ? NativeWindowArt.Start(assets, SlotMovie, AskSlots) : null;
        if (!slots) NativeWindowArt.CountWindow();
        var names = icons.ToArray();
        return AheadTask.Run(() => new PhoneArt(assets, m, names) { startedSlots = pictures });
    }

    Task<NativeWindowArt> startedSlots;

    /// <summary>The art for the window that opens now. Main thread.</summary>
    public static PhoneArt Finish(Task<PhoneArt> started)
    {
        var art = AheadTask.Take(started);
        if (art.startedSlots != null) art.Slots ??= NativeWindowArt.Finish(art.startedSlots, art.assets, SlotMovie, AskSlots);
        art.startedSlots = null;
        return art;
    }

    public static Color Rgb(uint c, float a = 1) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a);

    public Stretched Of(PhoneLook look) => frames.GetValueOrDefault(look);

    // ---- the client's sprites

    static bool Signs(string symbol) => symbol.StartsWith("export_common_icon_", StringComparison.Ordinal) || symbol == "export_icon_guild_fund";

    /// <summary>A sprite of the client: "movie#symbol", "movie#symbol@frame" or "movie#symbol@state" (a button's state at rest), the symbol by its class, or a
    /// child of it as "class/child"
    /// (the classes are the same in every data set, the sprites' numbers are not).</summary>
    Pixels Sprite(string name, bool all = false, bool still = false)
    {
        int at = name.IndexOf('#'), end = name.IndexOf('@');
        string movie = name[..at], symbol = end < 0 ? name[(at + 1)..] : name[(at + 1)..end];
        string when = end < 0 ? "" : name[(end + 1)..];
        bool state = when.Length > 0 && !char.IsAsciiDigit(when[0]);
        int frame = when.Length == 0 || state ? 0 : int.Parse(when, System.Globalization.CultureInfo.InvariantCulture);
        if (Signs(symbol))
        {
            // one of the client's signs for its currencies is a picture by itself; a text can do without the sign
            if (assets.ExportedImageRegion(movie, null, symbol) is not (var sheet, var place) || Page(sheet) is not { } whole) return null;
            return whole.Crop((int)Math.Round(place.Position.X), (int)Math.Round(place.Position.Y), (int)Math.Round(place.Size.X), (int)Math.Round(place.Size.Y));
        }
        if (!movies.TryGetValue(movie, out var pics)) movies[movie] = pics = new NativePictures(layouts, movie);
        NativePicture pic = null;
        pics.Prepare(p => pic = p.Get(symbol, state ? p.State(symbol, when).End : frame));
        if ((pic == null || pic.Quads.Count == 0) && Exported(movie, symbol) is { } inText) return inText;        // an image the movie has for its texts
        if (pic == null || pic.Quads.Count == 0 || pic.Quads[0].File is not { } file || Page(file) is not { } page) { Missing.Add(name); return null; }
        if (all)
        {
            if (Together(still ? pic.Quads.Where(q => !q.Add).ToList() : pic.Quads) is { } whole) return whole;
            Missing.Add(name);       // a layer of it alone would show the wrong thing
            return null;
        }
        // a symbol with a grid gives its sprite in parts, which lie to each other in the picture as they do in the file
        var (src, first) = (pic.Quads[0].Src, pic.Quads[0]);
        foreach (var q in pic.Quads)
        {
            if (q.File != file || q.Xf != first.Xf) break;
            var apart = q.Src.Position - first.Src.Position - (q.Dst.Position - first.Dst.Position);
            if (Math.Abs(apart.X) > 1 || Math.Abs(apart.Y) > 1) break;
            src = src.Merge(q.Src);
        }
        return page.Crop((int)Math.Round(src.Position.X), (int)Math.Round(src.Position.Y), (int)Math.Round(src.Size.X), (int)Math.Round(src.Size.Y));
    }

    /// <summary>All pieces of a picture on each other, a unit of it as a pixel; null when one of them adds its light or lacks its page.</summary>
    Pixels Together(List<PictureQuad> pieces)
    {
        if (pieces.Count == 0) return null;
        var places = pieces.Select(q => q.Turned ? q.Xf * q.Dst : q.Dst).ToList();
        var edges = places.Aggregate((a, b) => a.Merge(b));
        int w = (int)Math.Ceiling(edges.Size.X), h = (int)Math.Ceiling(edges.Size.Y);
        if (w <= 0 || h <= 0) return null;
        var d = new byte[w * h * 4];
        for (int k = 0; k < places.Count; k++)
        {
            var (q, to) = (pieces[k], places[k]);
            if (q.Add || q.File == null || Page(q.File) is not { } page) return null;
            var part = page.Crop((int)Math.Round(q.Src.Position.X), (int)Math.Round(q.Src.Position.Y), (int)Math.Round(q.Src.Size.X), (int)Math.Round(q.Src.Size.Y))
                .Sized((int)Math.Round(q.Dst.Size.X), (int)Math.Round(q.Dst.Size.Y), Image.Interpolation.Lanczos);
            if (q.Turned) part = Placed(part, q, to);
            int left = (int)Math.Round(to.Position.X - edges.Position.X), top = (int)Math.Round(to.Position.Y - edges.Position.Y);
            for (int y = Math.Max(0, -top); y < part.H && top + y < h; y++)
                for (int x = Math.Max(0, -left); x < part.W && left + x < w; x++)
                {
                    int i = (y * part.W + x) * 4, o = ((top + y) * w + left + x) * 4;
                    double a = part.D[i + 3] / 255.0 * q.Mul.A, under = d[o + 3] / 255.0 * (1 - a), sum = a + under;
                    if (sum <= 0) continue;
                    byte Mix(int c, float tint) => (byte)Math.Clamp(Math.Round((part.D[i + c] * tint * a + d[o + c] * under) / sum), 0, 255);
                    (d[o], d[o + 1], d[o + 2]) = (Mix(0, q.Mul.R), Mix(1, q.Mul.G), Mix(2, q.Mul.B));
                    d[o + 3] = (byte)Math.Round(sum * 255);
                }
        }
        return new Pixels(w, h, d);
    }

    /// <summary>A turned or slanted piece as it stands in its picture, in the box around it.</summary>
    static Pixels Placed(Pixels part, in PictureQuad q, Rect2 box)
    {
        int w = Math.Max(1, (int)Math.Ceiling(box.Size.X)), h = Math.Max(1, (int)Math.Ceiling(box.Size.Y));
        var d = new byte[w * h * 4];
        var back = q.Xf.AffineInverse();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var at = (back * (box.Position + new Vector2(x + 0.5f, y + 0.5f)) - q.Dst.Position) / q.Dst.Size * new Vector2(part.W, part.H) - new Vector2(0.5f, 0.5f);
                int left = (int)MathF.Floor(at.X), top = (int)MathF.Floor(at.Y);
                float r = 0, g = 0, b = 0, sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    int px = left + (k & 1), py = top + (k >> 1);
                    if (px < 0 || py < 0 || px >= part.W || py >= part.H) continue;
                    int i = (py * part.W + px) * 4;
                    float a = part.D[i + 3] * (1 - Math.Abs(at.X - px)) * (1 - Math.Abs(at.Y - py));
                    (r, g, b, sum) = (r + part.D[i] * a, g + part.D[i + 1] * a, b + part.D[i + 2] * a, sum + a);
                }
                if (sum <= 0) continue;
                int o = (y * w + x) * 4;
                (d[o], d[o + 1], d[o + 2], d[o + 3]) = ((byte)MathF.Round(r / sum), (byte)MathF.Round(g / sum), (byte)MathF.Round(b / sum), (byte)MathF.Round(Math.Min(sum, 255)));
            }
        return new Pixels(w, h, d);
    }

    /// <summary>An atlas page's pixels, read past the caches of the main thread.</summary>
    Pixels Page(string file)
    {
        if (pages.TryGetValue(file, out var p)) return p;
        var entry = assets.Packs.FindByFileName("Resource/Gfx", file);
        if (entry != null)
        {
            var d = assets.Packs.Read("Resource/Gfx", entry);
            if (DdsPixels.IsBlockCompressed(d))
            {
                p = Gated(() =>
                {
                    using var img = new Image();
                    if (img.LoadDdsFromBuffer(DdsPixels.ForGodotReader(d)) != Error.Ok) return null;
                    img.ClearMipmaps();
                    if (img.IsCompressed()) img.Decompress();
                    img.Convert(Image.Format.Rgba8);
                    return new Pixels(img.GetWidth(), img.GetHeight(), img.GetData());
                });
            }
            else if (DdsPixels.ToRgba(d, out int w, out int h) is { } rgba) p = new Pixels(w, h, rgba);
        }
        return pages[file] = p;
    }

    // ---- frames

    Stretched Make(Frame f)
    {
        var s = Sprite(f.Sprite)?.Trim(128);
        if (s == null) return null;
        if (f.Steel) Steel(s);
        if (f.Shadowed) s = s.Crop(1, 0, s.W - 1, s.H - 3);     // the sprite's own shadow is drawn apart, at the screen's size
        int top = m.S(f.DrawnTop), side = m.S(f.DrawnSide), cw = Math.Max(1, s.W - 2 * f.Side), ch = Math.Max(1, s.H - f.Top - f.Side);
        // the bottom edge is as wide as the sides
        int[] x = { 0, f.Side, f.Side + cw, s.W }, y = { 0, f.Top, f.Top + ch, s.H }, w = { side, cw, side }, h = { top, ch, side };
        int W = 2 * side + cw, H = top + ch + side;
        var made = new Pixels(W, H, new byte[W * H * 4]);
        for (int r = 0, dy = 0; r < 3; dy += h[r++])
            for (int c = 0, dx = 0; c < 3; dx += w[c++])
            {
                var piece = s.Crop(x[c], y[r], x[c + 1] - x[c], y[r + 1] - y[r]).Sized(w[c], h[r], Image.Interpolation.Cubic);
                for (int row = 0; row < piece.H; row++) Buffer.BlockCopy(piece.D, row * piece.W * 4, made.D, ((dy + row) * W + dx) * 4, piece.W * 4);
            }
        return new Stretched { Made = made.ToImage(), Shadowed = f.Shadowed, TopLeft = new(side, top), BottomRight = new(side, side) };
    }

    /// <summary>The bright window art in the phone windows' dark steel.</summary>
    static void Steel(Pixels s)
    {
        for (int i = 0; i < s.D.Length; i += 4)
        {
            double t = Math.Pow(Math.Clamp((s.Light(i) - 140) / 115, 0, 1), 1.5);
            (s.D[i], s.D[i + 1], s.D[i + 2]) = ((byte)Math.Round(17 + (92 - 17) * t), (byte)Math.Round(22 + (103 - 22) * t), (byte)Math.Round(30 + (118 - 30) * t));
        }
    }

    Stretched Glowing()
    {
        const int Steps = 256;
        var d = new Pixels(1, Steps, new byte[Steps * 4]);
        for (int y = 0; y < Steps; y++)
        {
            float t = y / (float)(Steps - 1);
            Set(d, 0, y, t < 0.55f ? Rgb(0xffdf3f).Lerp(Rgb(0xffc900), t / 0.55f) : Rgb(0xffc900).Lerp(Rgb(0xffcb00), (t - 0.55f) / 0.45f));
        }
        return new Stretched { Made = d.ToImage(), Line = m.S(3), LineColor = Rgb(0xfff3a0) };
    }

    static void Set(Pixels d, int x, int y, Color c)
    {
        int i = (y * d.W + x) * 4;
        (d.D[i], d.D[i + 1], d.D[i + 2], d.D[i + 3]) = ((byte)c.R8, (byte)c.G8, (byte)c.B8, (byte)c.A8);
    }

    // ---- icons

    /// <summary>An icon as large as it can be drawn from, without anything around it: its own colours, or its shape in white.</summary>
    Pixels Master(string name)
    {
        if (icons.TryGetValue(name, out var p)) return p;
        string s = Names.GetValueOrDefault(name, name);
        if (string.IsNullOrEmpty(s) || !Owns(s)) return icons[name] = null;
        if (s.IndexOf('#') < 0)
        {
            // the texts name the shared pictures without their movie: one that is exported by itself, as a token's sign is, or a sprite
            if (Exported("component_v1", s) is { } sign) return icons[name] = sign.Trim(64);
            s = "component_v1#" + s;
        }
        bool turned = s.EndsWith("/down", StringComparison.Ordinal);
        if (turned) s = s[..^5];
        int colon = s.IndexOf(':');
        string how = colon < 0 ? "" : s[(colon + 1)..];
        var cut = how switch { "" or "all" or "still" => Cut.Own, "dark" => Cut.Dark, "light" => Cut.Light, _ => Cut.Alpha };
        p = Sprite(colon < 0 ? s : s[..colon], how is "all" or "still", how == "still");
        if (p != null) p = cut == Cut.Own ? p.Trim(64) : Shaped(p, cut).Trim(64);
        if (turned) p = p?.Turned();
        return icons[name] = p;
    }

    /// <summary>An image of a movie by the name it is exported under; null = it exports none.</summary>
    Pixels Exported(string movie, string name) =>
        assets.ExportedImageRegion(movie, "", name) is ({ } file, var at) && at.HasArea() && Page(file) is { } page
            ? page.Crop((int)at.Position.X, (int)at.Position.Y, (int)at.Size.X, (int)at.Size.Y) : null;

    static Pixels Shaped(Pixels s, Cut cut)
    {
        if (cut != Cut.Alpha)
        {
            s = s.Trim(128);
            int edge = (int)Math.Round(s.W * 0.16);
            s = s.Crop(edge, edge, s.W - 2 * edge, s.H - 2 * edge);
            double lo = 255, hi = 0;
            for (int i = 0; i < s.D.Length; i += 4) { double v = s.Light(i); lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            double span = Math.Max(1, hi - lo);
            for (int i = 0; i < s.D.Length; i += 4) { double v = s.Light(i); s.D[i + 3] = (byte)Math.Clamp(255 * (cut == Cut.Dark ? hi - v : v - lo) / span, 0, 255); }
        }
        for (int i = 0; i < s.D.Length; i += 4) s.D[i] = s.D[i + 1] = s.D[i + 2] = s.D[i + 3];      // the size change blends the shape as a colour
        for (int i = 3; i < s.D.Length; i += 4) s.D[i] = 255;
        // the shape's edge is drawn anew between its pixels, so it stays sharp when it is drawn larger
        var big = s.Sized(s.W * 12, s.H * 12, Image.Interpolation.Cubic);
        for (int i = 0; i < big.D.Length; i += 4)
        {
            byte a = (byte)Math.Clamp(255 * (big.D[i] - 100) / 56.0, 0, 255);
            (big.D[i], big.D[i + 1], big.D[i + 2], big.D[i + 3]) = (255, 255, 255, a);
        }
        return big;
    }

    Pixels Known(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (icons.TryGetValue(name, out var p)) return p;
        // all of a group are there already: the data names one that the movie has not
        foreach (string g in groups) if (name.StartsWith(g, StringComparison.Ordinal)) return icons[name] = null;
        Late.Add(name);
        p = Master(name);
        pages.Clear();
        return p;
    }

    /// <summary>The icon's width as a part of its height; 0 = there is none.</summary>
    public double Shape(string name) => Known(name) is { } p ? p.W / (double)p.H : 0;

    /// <summary>The box of what is seen of an icon at the size it is drawn at, in a colour on a ground (by the row): the pixels that
    /// differ from the ground by more than <paramref name="than"/>. For the checks; null = nothing is seen of it.</summary>
    public Rect2I? Seen(string name, int w, int h, Color color, Func<int, Color> ground, int than)
    {
        if (Known(name) is not { } p) return null;
        p = p.Sized(w, h, Image.Interpolation.Lanczos);
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
        {
            var g = ground(y);
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                double a = p.D[i + 3] / 255.0;
                double Off(byte c, float tint, float under) => Math.Abs(a * (c * tint - 255 * under));
                if (Math.Max(Off(p.D[i], color.R, g.R), Math.Max(Off(p.D[i + 1], color.G, g.G), Off(p.D[i + 2], color.B, g.B))) <= than) continue;
                (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), y);
            }
        }
        return x1 < 0 ? null : new Rect2I(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>Whether the name is a sprite's; else it is a picture file's (an item's icon).</summary>
    public static bool Owns(string name) => name.IndexOf('#') >= 0 || name.AsSpan().IndexOfAny('/', '\\') < 0;

    /// <summary>The icon at the size it is drawn at.</summary>
    public Texture2D Icon(string name, int w, int h)
    {
        if (drawn.TryGetValue((name, w, h), out var t)) return t;
        if (Known(name) is { } p)
        {
            using var img = p.Sized(w, h, Image.Interpolation.Lanczos).ToImage();
            t = ImageTexture.CreateFromImage(img);
        }
        return drawn[(name, w, h)] = t;
    }
}
