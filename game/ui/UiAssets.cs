using System.Text.Json.Nodes;
using System.Xml;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Swf;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// Player data for the UI runtime: layouts (built from Resource/Gfx.m2d with Ms2.Swf), DDS atlases, and the flash UI
/// string table (Xml.m2d string/&lt;language&gt;/korflash.xml with usmSubtitleText.xml and stringMovie.xml, keys such as "$s_login_msg_id").
/// </summary>
public sealed class UiAssets
{
    public PackSet Packs { get; }
    // Resource/Image textures by entry (ImageFile), held weakly as the atlases are: the nodes that draw one hold it, and
    // once none does and it has left the recent images (a left field's portraits, a long-closed dialog's tiles) a
    // collection lets it go. A null entry: the file is absent.
    readonly Dictionary<string, ImageRef> images = new(StringComparer.OrdinalIgnoreCase);
    sealed class ImageRef
    {
        public readonly WeakReference<Texture2D> Tex;
        public readonly long Bytes;     // the decoded image's size, what it weighs in the recent images
        public LinkedListNode<string> Recent;   // its place among the recent images, null when not one of them
        public Texture2D Held;          // the strong reference while it is one of them
        public ImageRef(Texture2D tex, long bytes) { Tex = new WeakReference<Texture2D>(tex); Bytes = bytes; }
    }
    /// <summary>
    /// The texture bytes the recent images keep after their last drawer lets go: a repeat open of a recently closed window
    /// (a fully drawn world map with the HUD's own images is ~17 MB; the inventory's icons less) reads and decodes nothing
    /// again. Older ones fall back to the weak map, so what a session ever showed is not kept.
    /// </summary>
    public const long RecentImageBytes = 48L << 20;
    /// <summary><see cref="RecentImageBytes"/>; a check lowers it to see the let-go half.</summary>
    internal long RecentBudget = RecentImageBytes;
    readonly LinkedList<string> recent = new();     // entries, most recently used first
    long recentBytes;
    /// <summary>The string folder (GameOptions.StringLanguage, the client's g_strLocaleDir2).</summary>
    public string Language = GameOptions.StringLanguage;

    // The fonts of a pack set, shared by all its UiAssets: each made one FontFile per class and readable size before, and
    // each FontFile held its own copy of the class's TTF. Now a class's TTF is copied into the engine once (Bases), and
    // every font of that class is a duplicate of it, which shares that copy. Main thread (the prefetch only builds bytes).
    /// <summary>Path to the shipped OFL readable sans font (Fira Sans Regular, licence beside it in res://fonts/OFL.txt).</summary>
    public const string ReadableFontPath = "res://fonts/FiraSans-Regular.ttf";

    static FontFile controlReadableFont;
    static bool controlReadableLoaded;
    static SystemFont controlFallback;

    static SystemFont ControlFallback => controlFallback ??= new SystemFont
    {
        FontNames = TextNode.FontNames,
        Antialiasing = TextServer.FontAntialiasing.Gray,
    };

    /// <summary>Shipped OFL readable font for Godot Control screens when <see cref="Settings.ReadableFont"/> is enabled;
    /// null when off (never loads the TTF when off) or when unavailable.</summary>
    public static Font ControlReadableFont()
    {
        if (!Settings.ReadableFont) return null;
        if (!controlReadableLoaded)
        {
            controlReadableLoaded = true;
            try
            {
                if (Godot.FileAccess.FileExists(ReadableFontPath))
                {
                    var bytes = Godot.FileAccess.GetFileAsBytes(ReadableFontPath);
                    if (bytes != null && bytes.Length > 0)
                    {
                        var ff = new FontFile { Data = bytes, Antialiasing = TextServer.FontAntialiasing.Gray, Hinting = TextServer.Hinting.Light, GenerateMipmaps = false };
                        ff.Fallbacks = new Godot.Collections.Array<Font> { ControlFallback };   // perf-ok: loaded once
                        controlReadableFont = ff;
                    }
                }
            }
            catch (Exception e) { GD.PushWarning($"readable font {ReadableFontPath}: {e.Message}"); }
        }
        return controlReadableFont;
    }

    /// <summary>Font for a Godot Control: the shipped readable font when <see cref="Settings.ReadableFont"/> is on, else <paramref name="fallback"/>.</summary>
    public static Font ControlFont(Font fallback) => ControlReadableFont() ?? fallback;

    /// <summary>Scales a Godot Control font size by <see cref="Settings.TextSize"/> (100% returns <paramref name="baseSize"/> unchanged).</summary>
    public static int ScaledControlSize(int baseSize)
    {
        int pct = Settings.TextSize;
        return pct > Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent
            ? Math.Max(1, (int)MathF.Round(baseSize * (pct / 100f)))
            : baseSize;
    }

    sealed class FontSet
    {
        public readonly Dictionary<string, Font> Fonts = new();
        /// <summary>Per class: the FontFile that holds the TTF, never drawn with (null: not in gfxfontlib).</summary>
        public readonly Dictionary<string, FontFile> Bases = new();
        public SystemFont Fallback;
        /// <summary>The same, being made on a worker (<see cref="ReadTextFonts"/>).</summary>
        public Task<SystemFont> FallbackSoon;
        public FontFile ReadableBase;
        public bool ReadableLoaded;
    }
    static readonly PackCache<FontSet> fontSets = new();
    FontSet fontSet;
    FontSet Fonts => fontSet ??= fontSets.GetOrCreateValue(Packs);

    /// <summary>System font used where the game font has no glyph (and when gfxfontlib is missing).</summary>
    public SystemFont Fallback
    {
        get
        {
            var set = Fonts;
            if (set.FallbackSoon is { } soon) { set.FallbackSoon = null; set.Fallback ??= soon.GetAwaiter().GetResult(); }
            return set.Fallback ??= MakeFallback();
        }
    }

    static SystemFont MakeFallback() => new() { FontNames = new[] { "Noto Sans CJK KR", "Noto Sans CJK JP", "Noto Sans", "DejaVu Sans", "sans-serif" }, Antialiasing = TextServer.FontAntialiasing.Gray };

    /// <summary>
    /// Reads the text fonts on a worker for a screen that shows soon. The system font's file is found and opened when its first line
    /// is measured (about 50 ms): the worker measures one, under the gate that keeps it out of the engine's end, and nothing else has
    /// that font before it is done. Main thread.
    /// </summary>
    internal void ReadTextFonts()
    {
        var set = Fonts;
        if (set.Fallback == null) set.FallbackSoon ??= Task.Run(() =>
        {
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return null;
                var f = MakeFallback();
                f.GetHeight(16);
                return f;
            }
        });
        Task.Run(() => { foreach (var f in FontCache.TextFonts) PrefetchFont(f); });
    }

    /// <summary>The game's UI font for a flash font class such as "$Font_SD_Neo_3", built from the glyph outlines in gfxfontlib. Falls back to a system font.</summary>
    public Font FontFor(string fontClass) => FontFor(fontClass, false);

    /// <summary>
    /// The font for readability text: the same outlines, hinted. Scaleform fits a readable glyph's lowercase and uppercase
    /// tops to whole pixels vertically (GlyphCache::RasterizeGlyph addShapeAutoFit, sfr_render_06d.cpp:949; on when the
    /// font has a layout, TextMeshProvider sfr_render_07o.cpp:953) and rasterizes small glyphs 2.5x wide, so their x is not
    /// snapped (addRasterGlyph :1795); FreeType's light hinting is vertical only, the nearest Godot setting.
    /// </summary>
    /// <paramref name="oversampling"/> &gt; 0 rasterizes the glyphs at the font size times it and draws them back at the
    /// font size: a readable label of whole font size N draws from a raster of the exact quarter-pixel size.
    /// <summary>The shipped OFL readable sans font (Fira Sans Regular) with the system CJK/Unicode fallback chain; null if
    /// unavailable (falls back to <see cref="Fallback"/>).</summary>
    FontFile ReadableBaseFont()
    {
        var set = Fonts;
        if (set.ReadableLoaded) return set.ReadableBase;
        set.ReadableLoaded = true;
        try
        {
            if (Godot.FileAccess.FileExists(ReadableFontPath))
            {
                var bytes = Godot.FileAccess.GetFileAsBytes(ReadableFontPath);
                if (bytes != null && bytes.Length > 0)
                {
                    var ff = new FontFile { Data = bytes, Antialiasing = TextServer.FontAntialiasing.Gray, Hinting = TextServer.Hinting.None, GenerateMipmaps = false };
                    ff.Fallbacks = new Godot.Collections.Array<Font> { Fallback };   // perf-ok: loaded once per pack set
                    set.ReadableBase = ff;
                }
            }
        }
        catch (Exception e) { GD.PushWarning($"readable font {ReadableFontPath}: {e.Message}"); }
        return set.ReadableBase;
    }

    /// <summary>
    /// The largest raster size whose plain text keeps a subpixel x: the engine's Auto setting rounds advances and x to whole
    /// pixels above it (one raster per glyph), and keeps a quarter (up to 16 px) or a half pixel grid below it.
    /// </summary>
    public const int HalfSubpixelMaxSize = 20;

    /// <summary>Whether plain text rasterized at <paramref name="px"/> takes the half-pixel grid font
    /// (<see cref="FontFor(string, bool, float, bool)"/> halfSubpixel).</summary>
    public static bool HalfSubpixel(float px) => px <= HalfSubpixelMaxSize;

    /// <paramref name="halfSubpixel"/>: plain text that only ever draws at a raster size of at most
    /// <see cref="HalfSubpixelMaxSize"/> gets a font whose glyphs sit on a half raster pixel grid instead of the engine's
    /// quarter grid; its advances are the Auto ones at those sizes. Larger sizes keep Auto (whole pixel advances).
    public Font FontFor(string fontClass, bool readable, float oversampling = 0, bool halfSubpixel = false)
    {
        if (Settings.ReadableFont)
        {
            var setR = Fonts;
            string keyR = readable ? "#readableFont#h" + oversampling.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                : halfSubpixel ? "#readableFont#half" : "#readableFont";
            if (setR.Fonts.TryGetValue(keyR, out var fr)) return fr;
            Font resR = Fallback;
            if (ReadableBaseFont() is { } rb)
            {
                var ff = (FontFile)rb.Duplicate();
                if (readable) { ff.Hinting = TextServer.Hinting.Light; ff.Oversampling = oversampling; }
                // the same half grid as the game fonts' body text below
                else if (halfSubpixel) ff.SubpixelPositioning = TextServer.SubpixelPositioning.OneHalf;
                resR = ff;
            }
            return setR.Fonts[keyR] = resR;
        }
        if (string.IsNullOrEmpty(fontClass)) return Fallback;
        var set = Fonts;
        string key = readable ? fontClass + "#readable" + oversampling.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : halfSubpixel ? fontClass + "#half" : fontClass;
        if (set.Fonts.TryGetValue(key, out var f)) return f;
        Font result = Fallback;
        if (BaseFont(fontClass) is { } b)
        {
            // a duplicate shares the base's TTF bytes in the engine (a Data set from C# makes a new copy)
            var ff = (FontFile)b.Duplicate();
            if (readable) { ff.Hinting = TextServer.Hinting.Light; ff.Oversampling = oversampling; }
            // Body text up to 20 px keeps a subpixel x (Scaleform draws its one cached raster at a fractional x) on a half
            // raster pixel grid, about a third of a screen pixel at the ramp scale. The engine's Auto quarter grid rasterizes
            // each glyph up to four times: at 16 px the HUD's own text then nearly fills the 256 px atlas page, a dialog's
            // few more glyphs spill onto a second page, and text mixing two pages breaks the canvas batch at every switch.
            // Above 20 px Auto already draws one raster per glyph at whole pixel advances, which a half grid would double.
            else if (halfSubpixel) ff.SubpixelPositioning = TextServer.SubpixelPositioning.OneHalf;
            result = ff;
        }
        return set.Fonts[key] = result;
    }

    // the class's TTF in the engine (null when the class is not in gfxfontlib): built once per pack set; its managed bytes
    // are let go once the engine holds them
    FontFile BaseFont(string fontClass)
    {
        var set = Fonts;
        if (set.Bases.TryGetValue(fontClass, out var b)) return b;
        try
        {
            var data = FontBytes(fontClass);
            if (data != null)
            {
                b = new FontFile { Data = data, Antialiasing = TextServer.FontAntialiasing.Gray, Hinting = TextServer.Hinting.None, GenerateMipmaps = false };
                b.Fallbacks = new Godot.Collections.Array<Font> { Fallback };   // perf-ok: once per font class and pack set
            }
            else GD.PushWarning($"UI font class {fontClass} not found in gfxfontlib");
        }
        catch (Exception e) { GD.PushWarning($"UI font {fontClass}: {e.Message}"); }
        lock (set)
        {
            set.Bases[fontClass] = b;
            if (fontData.TryGetValue(Packs, out var bytes)) bytes.TryRemove(fontClass, out _);
        }
        return b;
    }

    // The TTF of a flash font class, built from the glyph outlines in the shared font library. Pure, so it is built once per
    // pack set and a prefetch may build it on another thread; the pack set holds the cache, so it never outlives the pack set.
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<byte[]>>> fontData = new();

    byte[] FontBytes(string fontClass) => FontBytesLazy(fontClass).Value;

    // for the checks: the class's TTF bytes still held on the managed side
    internal bool FontBytesHeld(string fontClass) => fontData.TryGetValue(Packs, out var d) && d.ContainsKey(fontClass);

    // the prefetch builds the bytes of a class not built yet: after BaseFont took them they would stay for the session
    void PrefetchFont(string fontClass)
    {
        Lazy<byte[]> l;
        var set = Fonts;
        lock (set)
        {
            if (set.Bases.ContainsKey(fontClass)) return;
            l = FontBytesLazy(fontClass);
        }
        _ = l.Value;
    }

    Lazy<byte[]> FontBytesLazy(string fontClass)
    {
        var packs = Packs;
        // the install's file of the TTF (FontCache), else built from the font library
        return fontData.GetOrCreateValue(packs).GetOrAdd(fontClass, k => new Lazy<byte[]>(() => FontCache.Get(packs, k, () => BuildFontBytes(k))));
    }

    /// <summary>The TTF of a flash font class built from gfxfontlib's glyph outlines; null when the class is not there.</summary>
    internal byte[] BuildFontBytes(string fontClass)
    {
        // the kept library has no glyphs (Dependency): the font's outlines are read from a parse of that font alone,
        // dropped once its TTF is built (TtfWriter.BuildClass: in the assembly whose build keys the per-install font files)
        var packs = Packs;
        var (library, name) = FontSource(fontClass);
        return Dependency(library) is { } lib ? TtfWriter.BuildClass(lib, () => Gfx(packs, library), fontClass, name) : null;
    }

    /// <summary>The library movie a class's font is in, and the font's name when the client's font config maps the class
    /// (<see cref="Ms2.Ui.ClientFonts"/>: the Chinese client's fonts); else gfxfontlib, by the class.</summary>
    internal (string Library, string Name) FontSource(string fontClass) =>
        Ms2.Ui.ClientFonts.Of(Packs) is { } config && config.FontOf(fontClass) is { } name ? (config.Library, name) : ("gfxfontlib", null);

    /// <summary>
    /// The font's ascent per pixel of font size, as Scaleform lays out a line: DefineFont2/3 Ascent over its EM square
    /// (GFx reads the DefineFont3 ascent / 20 into a 1024 EM). The system fallback's own ascent when the class is not in gfxfontlib.
    /// </summary>
    public float AscentRatio(string fontClass) => Metrics(fontClass).Ascent;

    // a font class's layout ratios, read once: every text field made (each tooltip's) and every script text measure asks for
    // them, and each answer was a walk of the font library's characters
    // (a class value, so the dictionary runs the shared generic code the JIT already has)
    sealed class FontMetrics { public float Ascent, Height, Leading; }
    readonly Dictionary<string, FontMetrics> fontMetrics = new();

    FontMetrics Metrics(string fontClass)
    {
        fontClass ??= "";
        if (fontMetrics.TryGetValue(fontClass, out var m)) return m;
        m = new FontMetrics { Ascent = Fallback.GetAscent(100) / 100f, Height = (Fallback.GetAscent(100) + Fallback.GetDescent(100)) / 100f };
        var (library, name) = FontSource(fontClass);
        var lib = fontClass.Length == 0 ? null : Dependency(library);
        if (lib != null && TtfWriter.Find(lib, fontClass, name)?.Font is { HasLayout: true, Ascent: > 0 } f)
            m = new FontMetrics { Ascent = (float)f.Ascent / f.EmSquare, Height = (float)(f.Ascent + f.Descent) / f.EmSquare, Leading = (float)f.Leading / f.EmSquare };
        return fontMetrics[fontClass] = m;
    }

    /// <summary>
    /// The font's line height (ascent + descent) and leading per pixel of font size, from the DefineFont2/3 layout as
    /// AscentRatio reads it; the system fallback's own height and no leading when the class is not in gfxfontlib.
    /// </summary>
    public (float Height, float Leading) LineRatios(string fontClass)
    {
        var m = Metrics(fontClass);
        return (m.Height, m.Leading);
    }

    public UiAssets(PackSet packs) => Packs = packs;

    static readonly PackCache<UiAssets> sharedAssets = new();

    /// <summary>
    /// The UiAssets of the layers that live for the whole session (the HUD, the message box, tooltip and cursor layers, the
    /// field's own UI): one per pack set, so its movies, images and exported image lookups are made once for all of them.
    /// A scene that ends (login, character select) makes its own, so what only it read goes with it. Main thread.
    /// </summary>
    public static UiAssets Shared(PackSet packs) => sharedAssets.GetValue(packs, static p => new UiAssets(p));

    /// <summary>The session layers' UiAssets of <paramref name="packs"/>, when made, reads <see cref="GameOptions.StringLanguage"/>
    /// from now on (our language switch, <see cref="GameOptions.SwitchLanguageNow"/>).</summary>
    public static void FollowLanguage(PackSet packs)
    {
        if (packs != null && sharedAssets.TryGetValue(packs, out var shared)) shared.Language = GameOptions.StringLanguage;
    }

    readonly Dictionary<string, UiMovie> movies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A movie loaded once and shared (library movies such as commonresource).</summary>
    public UiMovie Movie(string name)
    {
        if (!movies.TryGetValue(name, out var m)) movies[name] = m = new UiMovie(this, name);
        return m;
    }

    /// <summary>The shared runtime library every dialog can instantiate classes from (commonresource.gfx).</summary>
    public UiMovie Common => Movie("commonresource");

    /// <summary>A table XML from the Xml pack, e.g. "table/gamemenu.xml" (null when absent).</summary>
    public System.Xml.Linq.XDocument Table(string entry)
    {
        try { return System.Xml.Linq.XDocument.Load(new MemoryStream(Packs.Read("Xml", entry))); }
        catch (Exception e) { GD.PushWarning($"UI table {entry}: {e.Message}"); return null; }
    }

    static byte[] Gfx(PackSet packs, string key) => packs.FindByFileName("Resource/Gfx", key + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null;

    // The movies dialogs open and import (the font library, shared components) are parsed once per pack set and shared by
    // every open; the parse is pure, so a prefetch may run it on another thread. Kept light (SwfMovie.ParseLight): their
    // code, imports, exports, images and font metrics, what a dialog reads once its layout exists. A layout build reads
    // the full movies (FullMovie).
    // The cache lives and dies with its pack set (the pack set holds it), so a pack set of an earlier field is never kept alive by it.
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<SwfMovie>>> dependencies = new();

    public SwfMovie Dependency(string key)
    {
        var packs = Packs;
        return dependencies.GetOrCreateValue(packs).GetOrAdd(key, k => new Lazy<SwfMovie>(() => Gfx(packs, k) is { } b ? SwfMovie.ParseLight(b) : null)).Value;
    }

    // Full parses for a layout build, kept only while something still holds them: a build is rare (a miss of the install's
    // layout files, or MS2_UICACHE=off|check) and these are the big ones (display lists, glyphs).
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, WeakReference<SwfMovie>>> fullMovies = new();

    /// <summary>A movie by key without extension, fully parsed (what a layout build reads); null when absent.</summary>
    public SwfMovie FullMovie(string key)
    {
        var cache = fullMovies.GetOrCreateValue(Packs);
        if (cache.TryGetValue(key, out var w) && w.TryGetTarget(out var m)) return m;
        m = Gfx(Packs, key) is { } b ? SwfMovie.Parse(b) : null;
        if (m != null) cache[key] = new WeakReference<SwfMovie>(m);
        return m;
    }

    // The movie source every dialog opens from: the parsed movies above, with their ABC blocks and layouts built once per
    // pack set (GFx keeps a loaded movie's definition; each open still makes its own runtime, player and display list).
    // Opened on the main thread only.
    // The dialogs' own movies, ABC and layouts are kept up to MovieBudget, the least recently opened let go past it (here
    // and in the caches above that keep them for it); the libraries every dialog imports are kept as long as the pack set.
    static readonly PackCache<Ms2.Avm2.Flash.MovieSource> sources = new();

    /// <summary>The bytes the dialogs' own movies may hold in <see cref="Movies"/> (Ms2.Avm2.Flash.MovieSource.Budget). A long
    /// session opens most of the 493 movies once (~275 MB of movies and ABC unbounded, before their layouts); a dialog let
    /// go reads its movie (light parse), ABC and layout file again on its next open.</summary>
    public const long MovieBudget = 64L << 20;

    public Ms2.Avm2.Flash.MovieSource Movies => sources.GetValue(Packs, p => { var ui = new UiAssets(p); var s = Ms2.Avm2.Flash.MovieSource.FromParsed(ui.Dependency, ui.FullMovie);
        s.Layouts = (k, withLibrary, full, plain) => LayoutCache.Get(p, k, withLibrary, full, plain);
        s.Budget = MovieBudget;
        s.Forget = k => { ForgetDependency(p, k); LayoutCache.Forget(p, k); };
        return s; });

    // a dialog movie the source let go: its light parse goes too (the cache is by the name as asked, so every case of it)
    static void ForgetDependency(PackSet packs, string key)
    {
        var cache = dependencies.GetOrCreateValue(packs);
        foreach (var k in cache.Keys)
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) cache.TryRemove(k, out _);
    }

    /// <summary>
    /// Reads the shared library movies (<paramref name="keys"/>) on a worker thread while the field loads, as a dialog that
    /// imports them reads them (their movies, code and library layouts; <see cref="Ms2.Avm2.Flash.MovieSource.WarmLibrary"/>),
    /// then on the same worker what the dialogs that open on their own in play (<paramref name="dialogs"/>) read on their
    /// first open (their movies, code and layouts; <see cref="Ms2.Avm2.Flash.MovieSource.Warm"/>), so that open makes only
    /// its runtime. One worker for both: the dialogs' imports are the movies just read. Done once per pack set; a later call
    /// finds everything cached.
    /// </summary>
    public static void Prefetch(PackSet packs, string[] keys, params string[] dialogs)
    {
        var ui = new UiAssets(packs);
        var src = ui.Movies;   // the dialogs' source, taken on the main thread
        System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var k in keys) try { src.WarmLibrary(k); } catch (Exception e) { EngineCalls.Warn($"UI prefetch {k}: {e.Message}"); }
            // the two text fonts' TTFs: each is built from a parse of that font alone (the kept library has no glyphs), so
            // the first dialog that shows one (inventory, mastery, the shared components) does not parse it on the main thread
            foreach (var f in FontCache.TextFonts) try { ui.PrefetchFont(f); } catch { }
            foreach (var k in dialogs) try { src.Warm(k); } catch (Exception e) { EngineCalls.Warn($"UI prefetch {k}: {e.Message}"); }
        });
    }

    // A movie's layout is read once per pack set (from the install's layout file, LayoutCache, else parsed), and every load
    // gets its own copy of that template: the copy is what a fresh parse would give. The template itself is never handed
    // out, so nothing a build or a dialog does to its layout reaches the next load. The movie is still built on each load.
    public JsonObject LoadLayout(string movie)
    {
        var packs = Packs;
        // a movie of the locale folder (kr/ or na/, e.g. commondamagefont) is found by its file name, as the client's
        // OpenGfxFile reads it through the file system's alternate paths (ms2memfile.cpp:521, GetFileBuffer)
        JsonObject Parse()
        {
            string entry = movie.EndsWith(".gfx") ? movie : movie + ".gfx";
            if (!packs.Exists("Resource/Gfx", entry)) entry = packs.FindByFileName("Resource/Gfx", entry) ?? entry;
            return LayoutJson.Build(SwfMovie.Parse(packs.Read("Resource/Gfx", entry)), movie, FullMovie);
        }
        // a key named with its extension builds a layout named so (not the file's)
        var template = movie.EndsWith(".gfx") ? Parse() : LayoutCache.Get(packs, movie, true, Parse, null);
        return (JsonObject)Ms2.Swf.LayoutCodec.Clone(template);
    }

    static readonly PackCache<Dictionary<string, WeakReference<JsonObject>>> readLayouts = new();

    /// <summary>
    /// The layout of <paramref name="movie"/> for readers that change nothing in it (the native windows' pictures): one copy
    /// for all of them, of any UiAssets of the pack set and on any thread, let go with the last reader that holds it. Every
    /// native window looks in the shared movies too, so a copy for each would be made at the same field load. Who builds or
    /// changes a movie takes its own (<see cref="LoadLayout"/>).
    /// </summary>
    internal JsonObject ReadLayout(string movie)
    {
        var held = readLayouts.GetValue(Packs, static _ => new Dictionary<string, WeakReference<JsonObject>>(StringComparer.OrdinalIgnoreCase));
        lock (held)
        {
            if (held.TryGetValue(movie, out var w) && w.TryGetTarget(out var layout)) return layout;
            layout = LoadLayout(movie);
            if (layout != null) held[movie] = new WeakReference<JsonObject>(layout);
            return layout;
        }
    }

    /// <summary>
    /// The image an exported name stands for, looked up as MovieImpl::FindExportedResource does for an IMG tag's url
    /// (TextField::ProcessImageTags, sfr_gfx_03e.cpp:1441; sfr_gfx_01i.cpp:2534): in the field's own movie
    /// <paramref name="movie"/> and its imports (MovieDefImpl::GetExportedResource, sfr_gfx_04.cpp:1292: its own exports
    /// by name without case, then each imported movie's in import order), then in the root movie <paramref name="root"/>
    /// that imports it. Found: the texture and its rectangle (the image's size), or no texture when the name is not an
    /// image (a sprite is not supported). Null when no movie exports the name.
    /// </summary>
    public (Texture2D Tex, Rect2 Region)? ExportedImage(string movie, string root, string name)
        => ExportedImageRegion(movie, root, name) is (var file, var region) ? (Atlas(file), region) : null;

    /// <summary>The atlas file and rectangle of <see cref="ExportedImage"/> without the texture: a text field's measure
    /// needs only the size, and must not read an atlas back in (the atlas cache holds it weakly) when no node draws it.</summary>
    public (string File, Rect2 Region)? ExportedImageRegion(string movie, string root, string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        movie ??= "";
        root ??= "";
        exportedImages.TryGetValue(name, out var known);
        for (var k = known; k != null; k = k.Next)
            if (k.Movie == movie && k.Root == root) return k.Found;
        (string, Rect2)? found;
        // a Kenney pad glyph (PadPrompts): a project file imported once at build, drawn without its transparent margin
        if (Ms2.Ui.PadPrompts.KenneyResource(name) is { } glyphFile)
            found = (glyphFile, new Rect2(Ms2.Ui.PadPrompts.KenneyMargin, Ms2.Ui.PadPrompts.KenneyMargin, Ms2.Ui.PadPrompts.KenneyDrawn, Ms2.Ui.PadPrompts.KenneyDrawn));
        else found = Exported(movie, name, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        if (found == null && root != "" && !string.Equals(root, movie, StringComparison.OrdinalIgnoreCase))
            found = Exported(root, name, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        // (of two threads that add under one name at once one entry is lost, and is looked up again when it is next asked for)
        exportedImages[name] = new ImagePlace { Movie = movie, Root = root, Found = found, Next = known };
        return found;
    }

    /// <summary>The colour part of a Kenney glyph (<see cref="Ms2.Ui.PadPrompts.KenneyAccentResource"/>, a d-pad's red arm), drawn
    /// over the glyph when it takes a dark label's colour; null for a glyph without one. Once per text image, not per frame.</summary>
    public Texture2D KenneyAccent(string name) => Ms2.Ui.PadPrompts.KenneyAccentResource(name) is { } file ? ProjectTexture(file) : null;

    // the atlas file, not its texture: the lookup must not keep an atlas no node draws (see Atlas)
    // (a native window's pictures are prepared on a worker, which asks here too)
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImagePlace> exportedImages = new();

    /// <summary>Where an image is for a movie and its root, and the next of the same name for others. By name alone the dictionary is
    /// one the runtime has compiled already, which one keyed by all three is not.</summary>
    sealed class ImagePlace
    {
        public string Movie, Root;
        public (string File, Rect2 Region)? Found;
        public ImagePlace Next;
    }

    (string, Rect2)? Exported(string movie, string name, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(movie) || !seen.Add(movie)) return null;
        var m = Dependency(movie);
        if (m == null) return null;
        // SymbolClass names are exports in an AS3 movie (the game's movies export their images that way)
        foreach (var (id, n) in m.Exports.Concat(m.SymbolClasses))
        {
            if (!string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!m.Characters.TryGetValue(id, out var c)) return (null, default);
            if (c.Kind == Ms2.Swf.CharKind.SubImage && m.Characters.TryGetValue(c.AtlasImageId ?? -1, out var atlas))
                return (atlas.ImageFile, new Rect2((float)c.AtlasRect.X, (float)c.AtlasRect.Y, (float)c.AtlasRect.W, (float)c.AtlasRect.H));
            if (c.Kind == Ms2.Swf.CharKind.Image && c.ImageFile != null)
                return (c.ImageFile, new Rect2(0, 0, c.ImageWidth, c.ImageHeight));
            return (null, default);
        }
        foreach (var g in m.Imports)
            if (Exported(System.IO.Path.GetFileNameWithoutExtension(g.Url), name, seen) is { } r) return r;
        return null;
    }

    // The atlases of a pack set, shared by its UiAssets (the HUD's, each NPC dialog's, the message boxes'...): an atlas is
    // decoded and uploaded once while something draws it, and every open meanwhile takes that texture. The cache holds it
    // weakly: the nodes that draw it hold it, and the most recently asked atlases are kept besides, up to AtlasKeepBudget
    // (a closed dialog opened again takes its atlases from there; a scene that ends lets go of the ones it asked last,
    // ReleaseKeptAtlases). Once neither does (the login backdrop after login, the atlases of dialogs closed long ago) a
    // collection lets it go, as the client unloads a closed dialog's movie heap; the next open reads it again from the
    // install's atlas cache, as its first open did (read ahead, ReadAtlases). A null entry: the file is missing.
    static readonly PackCache<Dictionary<string, WeakReference<Texture2D>>> atlases = new();

    /// <summary>
    /// The bytes of atlas textures the most recent <see cref="Atlas"/> calls of a pack set keep (4 MB of texture memory, the
    /// most the keep adds to it while the windows that asked them are closed): a dialog closed and opened again takes its
    /// atlases from here, not from the cache file again (with the weak cache alone a collection between the close and the
    /// reopen took them, and the reopen's frame read, decoded and uploaded them again: 0.1-0.9 ms for the item tooltip's and
    /// the bag's, up to 22 ms on a loaded machine). Past it the least recently asked ones are let go to the weak cache
    /// (still shared while something draws them). Settable for the checks.
    /// </summary>
    public static long AtlasKeepBudget = 4L << 20;

    /// <summary>
    /// The largest atlas kept (1 MB): the small shared ones (the tooltip's, the bag's, the common components') stay together
    /// within the budget; a bigger one (the name tags' 2 MB, the quest log's 2.9 MB, the character window's 3.4 MB, the
    /// skill book tree's 2-4 MB pages) would push them out, and is read again on its reopen. Settable for the checks.
    /// </summary>
    public static long AtlasKeepLargest = 1L << 20;

    // per pack set, under its atlases' lock: the atlases kept, by file, with their bytes, the last ask and the UiAssets that
    // asked last (its serial), and the bytes of every atlas made (one asked again after it left the keep, still drawn, joins
    // it again; one long per atlas file, so bounded by the install's atlases)
    sealed class AtlasKeep
    {
        public readonly Dictionary<string, (Texture2D Tex, long Bytes, long Asked, int Owner)> Held = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, long> Sizes = new(StringComparer.OrdinalIgnoreCase);
        public long Bytes, Clock;
    }

    static int serials;
    // this UiAssets among every one made: the owner of the kept atlases it asked last
    readonly int serial = Interlocked.Increment(ref serials);

    static readonly PackCache<AtlasKeep> kept = new();

    AtlasKeep Kept => kept.GetValue(Packs, static _ => new AtlasKeep());

    // under the atlases' lock: tex was asked now (made now: its bytes); one not kept joins, and the least recently asked go
    // past the budget
    void Keep(string file, Texture2D tex, long made)
    {
        var k = Kept;
        long now = ++k.Clock;
        if (k.Held.TryGetValue(file, out var e) && ReferenceEquals(e.Tex, tex)) { k.Held[file] = (tex, e.Bytes, now, serial); return; }
        if (made > 0) k.Sizes[file] = made;
        if (!k.Sizes.TryGetValue(file, out long bytes)) return;
        if (k.Held.Remove(file, out e)) Unkept(k, e.Bytes);
        if (bytes > Math.Min(AtlasKeepLargest, AtlasKeepBudget)) return;
        k.Held[file] = (tex, bytes, now, serial);
        k.Bytes += bytes;
        TrimKept(k, file);
    }

    // under the atlases' lock: the least recently asked go until the budget holds (the one just asked, keep, stays)
    static void TrimKept(AtlasKeep k, string keep)
    {
        while (k.Bytes > AtlasKeepBudget && k.Held.Count > (keep == null ? 0 : 1))
        {
            string oldest = null;
            long at = long.MaxValue;
            foreach (var (f, e) in k.Held)
                if (e.Asked < at && !string.Equals(f, keep, StringComparison.OrdinalIgnoreCase)) { at = e.Asked; oldest = f; }
            if (oldest == null) break;
            k.Held.Remove(oldest, out var gone);
            Unkept(k, gone.Bytes);
        }
    }

    // under the atlases' lock: one kept atlas of bytes left the keep
    static void Unkept(AtlasKeep k, long bytes) => k.Bytes -= bytes;

    /// <summary>
    /// Lets go of the kept atlases this UiAssets asked last (a scene that ends: the login, character list and create
    /// scenes' own art, the login backdrop): ones the HUD or a dialog asked after it stay kept, and ones something still
    /// draws stay shared through the weak cache. Main thread.
    /// </summary>
    public void ReleaseKeptAtlases()
    {
        var shared = SharedAtlases;
        lock (shared)
        {
            var k = Kept;
            List<string> gone = null;
            foreach (var (f, e) in k.Held)
                if (e.Owner == serial) (gone ??= new()).Add(f);
            if (gone == null) return;
            foreach (var f in gone)
                if (k.Held.Remove(f, out var e)) Unkept(k, e.Bytes);
        }
    }

    /// <summary>The bytes and count of the atlases this pack set keeps now (the checks).</summary>
    public (long Bytes, int Count) KeptAtlases
    {
        get { var shared = SharedAtlases; lock (shared) { var k = Kept; return (k.Bytes, k.Held.Count); } }
    }

    /// <summary>Lets go of the kept atlases of this pack set past <see cref="AtlasKeepBudget"/> now (the checks, after they
    /// lower it); the ones something draws stay shared through the weak cache.</summary>
    public void TrimKeptAtlases()
    {
        var shared = SharedAtlases;
        lock (shared) TrimKept(Kept, null);
    }

    Dictionary<string, WeakReference<Texture2D>> SharedAtlases => atlases.GetValue(Packs, static _ => new Dictionary<string, WeakReference<Texture2D>>(StringComparer.OrdinalIgnoreCase));

    // under the atlases' lock: made and still held by something (or known missing)
    static bool Known(Dictionary<string, WeakReference<Texture2D>> shared, string file, out Texture2D tex)
    {
        tex = null;
        if (!shared.TryGetValue(file, out var w)) return false;
        if (w == null || w.TryGetTarget(out tex) && GodotObject.IsInstanceValid(tex)) return true;
        shared.Remove(file);
        tex = null;
        return false;
    }

    // an imported project texture by path (null = no such file): the file system is asked once per glyph, not per text layout
    static readonly Dictionary<string, Texture2D> projectTextures = new();

    static Texture2D ProjectTexture(string path)
    {
        lock (projectTextures)
        {
            if (!projectTextures.TryGetValue(path, out var tex))
                projectTextures[path] = tex = ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
            return tex;
        }
    }

    /// <summary>The DDS atlas next to a movie, e.g. "UILoginDialog_I1.dds" (<see cref="AtlasCache"/>). Null when missing.</summary>
    public Texture2D Atlas(string file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        if (file.StartsWith("res://", StringComparison.Ordinal)) return ProjectTexture(file);   // an imported project texture (Kenney pad glyphs)
        var shared = SharedAtlases;
        lock (shared)
        {
            if (Known(shared, file, out var t)) { if (t != null) Keep(file, t, 0); return t; }
            Texture2D tex = null;
            long bytes = 0;
            try
            {
                double waited = 0;
                var ahead = TakeAtlasRead(file, ref waited, out bool named);
                var entry = ahead?.Entry ?? Packs.FindByFileName("Resource/Gfx", file);
                if (ahead == null && entry != null) { AtlasMainReads++; if (!named) { AtlasMainUnnamed++; AtlasMainUnnamedLast = file; } }
                // the texture holds its own copy: the image's pixels are let go now, not at a later collection
                if (entry != null && AtlasCache.Load(Packs, entry, ahead, waited) is { } img)
                    using (img) { bytes = img.GetDataSize(); tex = ImageTexture.CreateFromImage(img); }
            }
            catch (Exception e) { GD.PushWarning($"UI atlas {file}: {e.Message}"); }
            if (tex == null) GD.PushWarning($"UI atlas {file} not available");
            shared[file] = tex == null ? null : new WeakReference<Texture2D>(tex);
            if (tex != null) Keep(file, tex, Math.Max(bytes, 1));
            return tex;
        }
    }

    /// <summary>
    /// The atlases one dialog's open reads ahead (<see cref="ReadAtlases"/>): the shared readers (<see cref="AtlasReaders"/>)
    /// read and decode their cache files in the order the first sync takes them, while the frame goes on; that sync takes
    /// them (<see cref="Atlas"/>: only the image and the texture are made there), and the ones no frame took are let go at
    /// <see cref="DropAtlasReads"/>. At most <see cref="AtlasesWaiting"/> read atlases of one dialog wait for the main thread
    /// at a time (each holds a set of read buffers), and one reader at a time reads a dialog's; they go on as they are taken.
    /// </summary>
    public sealed class AtlasReads
    {
        internal readonly PackSet Packs;
        internal readonly string Name;
        internal readonly List<AtlasRead> Files = new();
        internal int Next, Waiting;
        /// <summary>A reader is reading one of them; the dialog is in the readers' queue.</summary>
        internal bool Reading, Queued, Dropped;
        /// <summary>MS2_PERF: the atlases read on a reader and the ones of them a frame took.</summary>
        internal int Read, Taken;
        /// <summary>Called on the main thread after a frame took one of them (read ahead or still queued), outside the
        /// readers' lock: the owner waits for no frame before that.</summary>
        internal Action OnTaken;
        internal AtlasReads(PackSet packs, string name) { Packs = packs; Name = name; }

        /// <summary>Every one of them taken or let go: none is held or left to read.</summary>
        internal bool AllGone
        {
            get { lock (readGate) { foreach (var r in Files) if (r.State != 3) return false; return true; } }
        }

        /// <summary>The ones read and taken so far, and the read ones held (decoded, waiting for a frame) with their bytes,
        /// under the readers' lock: a reader changes them while frames go on.</summary>
        internal (int Read, int Taken, int Held, long HeldBytes) Snapshot()
        {
            lock (readGate)
            {
                int held = 0;
                long bytes = 0;
                foreach (var r in Files)
                    if (r.State == 2) { held++; bytes += r.Pixels?.Bytes.Count ?? 0; }
                return (Read, Taken, held, bytes);
            }
        }
    }

    internal sealed class AtlasRead
    {
        public string File, Entry;
        public AtlasReads Owner;
        /// <summary>0 queued, 1 being read, 2 read (waiting in <see cref="Pixels"/>), 3 taken or let go.</summary>
        public int State;
        public AtlasCache.Pixels Pixels;
    }

    /// <summary>The atlases <see cref="Atlas"/> read on the main thread (none read ahead), and the ones of them no dialog had
    /// named to read ahead (<see cref="AtlasMainUnnamed"/>): the read-ahead check and the perf gate count them.</summary>
    public static int AtlasMainReads, AtlasMainUnnamed;
    /// <summary>The last of <see cref="AtlasMainUnnamed"/>, for the check's message.</summary>
    public static string AtlasMainUnnamedLast = "";

    /// <summary>The atlases named to read ahead, the ones of them read and no frame took (let go, their read wasted), and the
    /// most read at once: the read-ahead check counts them.</summary>
    public static int AtlasReadsNamed, AtlasReadsLetGo, AtlasReadsPeak;

    /// <summary>The read atlases of one dialog that may wait for the main thread at once (see <see cref="AtlasReads"/>).</summary>
    public const int AtlasesWaiting = 3;

    /// <summary>The readers every dialog's read-ahead shares: a burst of opens (the HUD's, under the loading screen) reads
    /// on this many pool threads, not one per open.</summary>
    public const int AtlasReaders = 2;

    // the atlases being read ahead, by file name, per pack set, the dialogs with atlases to read in open order, and the
    // readers running; every list and state change is under readGate
    static readonly object readGate = new();
    static readonly PackCache<Dictionary<string, AtlasRead>> pendingReads = new();
    static readonly List<AtlasReads> readQueue = new();
    static int readers, inFlight;

    /// <summary>
    /// Starts reading ahead the atlases of <paramref name="files"/> (the ones a dialog's first sync draws:
    /// As3View.DrawnAtlases) that this pack set has not made yet, on the shared readers: the cache file read and its decode
    /// leave the main thread (see <see cref="AtlasReads"/>). Null when there is none to read or the cache is not in use
    /// (MS2_UICACHE off or check: the atlases read as before). <paramref name="name"/> names the dialog in the perf line.
    /// </summary>
    public AtlasReads ReadAtlases(IReadOnlyList<string> files, string name)
    {
        if (files == null || files.Count == 0 || !AtlasCache.ReadsCache(Packs)) return null;
        var shared = SharedAtlases;
        var reads = new AtlasReads(Packs, name);
        lock (shared)
            lock (readGate)
            {
                var pending = pendingReads.GetOrCreateValue(Packs);
                foreach (var f in files)
                {
                    if (string.IsNullOrEmpty(f) || Known(shared, f, out _) || pending.ContainsKey(f) || Packs.FindByFileName("Resource/Gfx", f) is not { } entry) continue;
                    var r = new AtlasRead { File = f, Entry = entry, Owner = reads };
                    reads.Files.Add(r);
                    pending[f] = r;
                }
                if (reads.Files.Count == 0) return null;
                AtlasReadsNamed += reads.Files.Count;
                StartReads(reads);
            }
        return reads;
    }

    // under readGate: a queued atlas left, fewer than AtlasesWaiting waiting, not let go
    static bool Readable(AtlasReads reads)
    {
        while (reads.Next < reads.Files.Count && reads.Files[reads.Next].State != 0) reads.Next++;
        return !reads.Dropped && reads.Waiting < AtlasesWaiting && reads.Next < reads.Files.Count;
    }

    // under readGate: the dialog joins the readers' queue, and a reader starts when fewer than AtlasReaders run
    static void StartReads(AtlasReads reads)
    {
        if (!Readable(reads)) return;
        if (!reads.Queued) { reads.Queued = true; readQueue.Add(reads); }
        if (readers >= AtlasReaders) return;
        readers++;
        System.Threading.Tasks.Task.Run(RunReads);
    }

    // a reader: the next queued atlas of the first dialog in the queue that no reader is on, until none is left to read
    static void RunReads()
    {
        while (true)
        {
            AtlasRead r = null;
            AtlasReads reads = null;
            lock (readGate)
            {
                for (int i = 0; i < readQueue.Count && reads == null; i++)
                {
                    var q = readQueue[i];
                    if (!Readable(q)) { q.Queued = false; readQueue.RemoveAt(i--); }   // back in at a take (StartReads)
                    else if (!q.Reading) reads = q;
                }
                if (reads == null) { readers--; return; }
                r = reads.Files[reads.Next++];
                r.State = 1;
                reads.Reading = true;
                if (++inFlight > AtlasReadsPeak) AtlasReadsPeak = inFlight;
            }
            AtlasCache.Pixels px = null;
            try { px = AtlasCache.ReadPixels(reads.Packs, r.Entry); }
            catch (Exception) { px = null; }   // the main thread reads it again, and says what failed
            lock (readGate)
            {
                inFlight--;
                reads.Reading = false;
                reads.Read++;
                if (reads.Dropped)
                {
                    // let go: a waiting Atlas call reads the file itself
                    px?.Release();
                    r.State = 3;
                    AtlasReadsLetGo++;
                    Forget(reads.Packs, r);
                }
                else
                {
                    r.Pixels = px;
                    r.State = 2;
                    reads.Waiting++;
                }
                System.Threading.Monitor.PulseAll(readGate);
            }
        }
    }

    // under readGate
    static void Forget(PackSet packs, AtlasRead r)
    {
        if (pendingReads.TryGetValue(packs, out var pending) && pending.TryGetValue(r.File, out var had) && had == r) pending.Remove(r.File);
    }

    /// <summary>
    /// The read-ahead of <paramref name="file"/>: waits while a reader reads it, takes it when read (null when queued: the
    /// caller reads it, and the readers skip it), and lets the readers go on with the dialog's next queued atlas. Main
    /// thread, under the atlases' lock.
    /// </summary>
    AtlasCache.Pixels TakeAtlasRead(string file, ref double waitedMs, out bool named)
    {
        AtlasReads owner;
        AtlasCache.Pixels px = null;
        lock (readGate)
        {
            named = false;
            if (!pendingReads.TryGetValue(Packs, out var pending) || !pending.TryGetValue(file, out var r)) return null;
            named = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            while (r.State == 1) System.Threading.Monitor.Wait(readGate);
            waitedMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (r.State == 2)
            {
                px = r.Pixels;
                r.Pixels = null;
                r.Owner.Waiting--;
                r.Owner.Taken++;
            }
            r.State = 3;
            Forget(Packs, r);
            StartReads(r.Owner);
            owner = r.Owner;
        }
        owner.OnTaken?.Invoke();
        return px;
    }

    /// <summary>
    /// Lets go of the atlases <paramref name="reads"/> read and no frame took (their buffers go back to the spares) and of
    /// the ones still queued; one being read is let go by its reader when done. Main thread.
    /// </summary>
    public static void DropAtlasReads(AtlasReads reads)
    {
        if (reads == null) return;
        lock (readGate)
        {
            if (reads.Dropped) return;
            reads.Dropped = true;
            int left = 0;
            foreach (var r in reads.Files)
            {
                if (r.State == 1) continue;
                if (r.State == 2) { r.Pixels?.Release(); r.Pixels = null; left++; }
                if (r.State != 3) { r.State = 3; Forget(reads.Packs, r); }
            }
            reads.Waiting = 0;
            AtlasReadsLetGo += left;
            if (PerfLog.On) PerfLog.Print($"atlas read-ahead: {reads.Files.Count} named, {reads.Read} read on a worker, {reads.Taken} taken, {left} let go ({reads.Name})");
        }
    }

    /// <summary>
    /// A DDS or PNG from Resource/Image.m2d, e.g. "map/minimap/02000001.dds" (null when absent), shared while something
    /// draws it. The client reads the file again on every movie load: GFxImageLoader::LoadProtocolImage (gfximageloader.cpp:171-218)
    /// has no cache, and the Loader's ImageResource sits on the movie heap (sfr_as3_18.cpp:8374-8389), which the dialog's
    /// close unloads (UIDialog::FUN_141924330, UISwfEntity::FUN_1422dc080). The port shares one texture among the movies
    /// that show it at once and lets it go with the last of them, as the client's unload does, once it has also left the
    /// <see cref="RecentImageBytes"/> of recent images (a repeat open of a recent window reads and decodes nothing): every
    /// image a session ever showed (each field's minimap, the world map's tiles) was kept before.
    /// </summary>
    public Texture2D ImageFile(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return null;
        if (KnownImage(entry, out var t, out var known))
        {
            if (known != null) Use(entry, known, t);
            return t;
        }
        Texture2D tex = Decode(entry, out long bytes);
        var r = tex == null ? null : new ImageRef(tex, bytes);
        images[entry] = r;
        if (r != null) Use(entry, r, tex);
        return tex;
    }

    // loaded and still held by something (or known absent: r null)
    bool KnownImage(string entry, out Texture2D tex, out ImageRef r)
    {
        tex = null;
        if (!images.TryGetValue(entry, out r)) return false;
        if (r == null || r.Tex.TryGetTarget(out tex) && GodotObject.IsInstanceValid(tex)) return true;
        images.Remove(entry);
        if (r.Recent != null) { recent.Remove(r.Recent); recentBytes -= r.Bytes; }
        tex = null;
        r = null;
        return false;
    }

    // the entry goes to the front of the recent images; the oldest leave until they fit the budget again
    void Use(string entry, ImageRef r, Texture2D tex)
    {
        if (r.Recent != null) { if (r.Recent != recent.First) { recent.Remove(r.Recent); recent.AddFirst(r.Recent); } }
        else { r.Recent = recent.AddFirst(entry); r.Held = tex; recentBytes += r.Bytes; }
        while (recentBytes > RecentBudget && recent.Last is { } last)
        {   // no Dispose: a drawer may still hold it, and the weak map shares it until the last one lets go
            recent.RemoveLast();
            if (images.TryGetValue(last.Value, out var old) && old?.Recent == last) { old.Recent = null; old.Held = null; recentBytes -= old.Bytes; }
        }
    }

    /// <summary>The recent images' texture bytes, never more than <see cref="RecentImageBytes"/>: an image larger than that is not kept, and using one drops every other recent image too.</summary>
    public long RecentImageBytesHeld => recentBytes;

    /// <summary>The Resource/Image textures <see cref="ImageFile"/> made that something still holds.</summary>
    public int LiveImageCount
    {
        get
        {
            int n = 0;
            foreach (var r in images.Values)
                if (r != null && r.Tex.TryGetTarget(out var t) && GodotObject.IsInstanceValid(t)) n++;
            return n;
        }
    }

    /// <summary>The locale folder of the data (g_strLocaleDir, <see cref="TablePath.Region"/>): "kr" or "na".</summary>
    string ImageRegion => imageRegion ??= TablePath.Region(e => Packs.Exists("Xml", e));
    string imageRegion;

    /// <summary>One image a worker reads and decodes for <see cref="ImageSoon"/>, until it arrives or its owner lets it go
    /// (<see cref="DropImage"/>).</summary>
    public sealed class ImageLoad
    {
        internal string Entry;
        internal Action<Texture2D> Arrived;
        internal Image Decoded;             // read and written under the load's lock
        internal volatile bool Dropped;
    }

    /// <summary>
    /// The image <see cref="ImageFile"/> gives, without its read and decode on the main thread: a known one is returned at once
    /// (null when known to be absent) and <paramref name="load"/> is null; for any other one a worker reads and decodes the file,
    /// and <paramref name="arrived"/> gets the texture on the main thread (null when the file is absent or broken), unless
    /// <see cref="DropImage"/> let the load go before. The texture is one of the recent images from then on. One image is read and
    /// decoded at a time, and one let go before its turn not at all: the mouse passes over a bag faster than they decode. Main thread.
    /// </summary>
    public Texture2D ImageSoon(string entry, Action<Texture2D> arrived, out ImageLoad load)
    {
        load = null;
        if (string.IsNullOrEmpty(entry)) return null;
        if (KnownImage(entry, out var tex, out var known))
        {
            if (known != null) Use(entry, known, tex);
            return tex;
        }
        string region = ImageRegion, language = Language;       // read on the main thread
        var made = load = new ImageLoad { Entry = entry, Arrived = arrived };
        System.Threading.Tasks.Task.Run(() => DecodeSoon(made, region, language));
        return null;
    }

    /// <summary>Held by the worker that reads and decodes for <see cref="ImageSoon"/>.</summary>
    internal static readonly System.Threading.SemaphoreSlim ImageTurn = new(1, 1);
    /// <summary>The files <see cref="ImageSoon"/>'s workers read so far, arrived or let go (checks).</summary>
    internal int ImagesSoonRead;

    async System.Threading.Tasks.Task DecodeSoon(ImageLoad load, string region, string language)
    {
        await ImageTurn.WaitAsync();
        try { DecodeInTurn(load, region, language); }
        finally { ImageTurn.Release(); }
    }

    // on a worker: the read outside the gate, the decode and the word to the main thread inside it
    void DecodeInTurn(ImageLoad load, string region, string language)
    {
        string name = null;
        byte[] file = null;
        try
        {
            if (load.Dropped) return;
            name = ImageName(load.Entry, region, language);
            System.Threading.Interlocked.Increment(ref ImagesSoonRead);
            if (name != null) file = Packs.Read("Resource/Image", name);
        }
        catch (Exception e) { EngineCalls.Warn($"image {load.Entry}: {e.Message}"); }
        lock (EngineCalls.Gate)
        {
            if (EngineCalls.Closed || load.Dropped) return;
            Image img = null;
            try { if (file != null) img = ImageOf(name, file); }
            catch (Exception e) { EngineCalls.Warn($"image {load.Entry}: {e.Message}"); }
            lock (load)
            {
                if (load.Dropped) { img?.Dispose(); return; }
                load.Decoded = img;
            }
            Callable.From(() => Arrive(load)).CallDeferred();
        }
    }

    void Arrive(ImageLoad load)
    {
        if (load.Dropped) return;
        Image img;
        lock (load) (img, load.Decoded) = (load.Decoded, null);
        ImagesSoon++;
        if (KnownImage(load.Entry, out var tex, out var known)) { if (known != null) Use(load.Entry, known, tex); }     // another load brought it
        else
        {
            var r = img == null ? null : new ImageRef(tex = ImageTexture.CreateFromImage(img), img.GetDataSize());
            images[load.Entry] = r;
            if (r != null) Use(load.Entry, r, tex);
        }
        img?.Dispose();         // the texture copied the pixels
        load.Arrived(tex);
    }

    /// <summary>Lets go of a load nobody waits for any more: its owner hears nothing of it, a decoded image is freed, and a worker
    /// that has not come to it does nothing. Main thread.</summary>
    public static void DropImage(ImageLoad load)
    {
        if (load == null) return;
        lock (load)
        {
            load.Dropped = true;
            load.Decoded?.Dispose();
            load.Decoded = null;
        }
    }

    /// <summary>
    /// The same read as <see cref="ImageFile"/> (a DDS or PNG of Resource/Image, null when absent) without the session
    /// cache: for a caller that keeps its own small cache and draws nothing for a missing image (the debug item browser
    /// loads an icon when its cell becomes visible; many items have no icon in the data). A missing image is quiet, as
    /// <see cref="ImageFile"/>'s cache/branch is; a read error warns like it does there.
    /// </summary>
    public Texture2D ImageFileUncached(string entry) => Decode(entry, out _);

    // the read and decode of ImageFileUncached, with the decoded image's size
    Texture2D Decode(string entry, out long bytes)
    {
        bytes = 0;
        if (ReadImage(entry) is not { } img) return null;
        bytes = img.GetDataSize();
        var tex = ImageTexture.CreateFromImage(img);
        img.Dispose();   // the texture copies the pixels
        return tex;
    }

    /// <summary>
    /// The part of a Resource/Image picture that is not wholly transparent, and the picture's size (both 0 when absent). It
    /// reads the file once more: asking the texture for its pixels would make the renderer wait. For a caller that keeps the answer.
    /// </summary>
    public (Rect2I Used, Vector2I Size) ImageInk(string entry)
    {
        using var img = ReadImage(entry);
        if (img == null || (img.IsCompressed() && img.Decompress() != Error.Ok)) return default;
        return (img.GetUsedRect(), img.GetSize());
    }

    Image ReadImage(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return null;
        ImageDecodes++;
        Image img = null;
        try
        {
            var name = ImageName(entry);
            if (name != null)
            {
                var file = TakePrefetched(name);
                if (file == null) { ImageArchiveReads++; file = Packs.Read("Resource/Image", name); }
                img = ImageOf(name, file);
            }
        }
        catch (Exception e) { GD.PushWarning($"image {entry}: {e.Message}"); }
        return img;
    }

    // the decoded file of a Resource/Image entry, null when no reader takes it
    static Image ImageOf(string name, byte[] file)
    {
        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return DdsLoader.Load(file, $"Resource/Image/{name}");
        var img = new Image();
        if (img.LoadPngFromBuffer(file) == Error.Ok) return img;
        img.Dispose();
        return null;
    }

    /// <summary>
    /// The Resource/Image entry a file path names (null when absent). CPackFile::Read: the NA mode folder ("&lt;dir&gt;/na/en/"),
    /// then the data's locale folder (the GMS2 story book pages are only in "&lt;book&gt;/na/"), then the plain entry; then the
    /// same file name elsewhere, story book pages excepted.
    /// </summary>
    string ImageName(string entry) => ImageName(entry, ImageRegion, Language);

    string ImageName(string entry, string region, string language) =>
        TablePath.ImageEntry(e => Packs.Exists("Resource/Image", e), e => Packs.FindByFileName("Resource/Image", e), entry, region, language);

    // Resource/Image files read on a worker ahead of their first use (by archive entry); the read that uses one takes it
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> prefetched = new(StringComparer.OrdinalIgnoreCase);
    long prefetchedBytes;
    /// <summary>The image files this UiAssets read from the archive on the calling thread (the read-ahead check counts them).</summary>
    internal int ImageArchiveReads;
    /// <summary>The image files <see cref="PrefetchImages"/>' worker read from the archive.</summary>
    internal int ImageWorkerReads;
    /// <summary>The reads and decodes <see cref="ImageFile"/> and <see cref="ImageFileUncached"/> ran (a cache hit runs none).</summary>
    internal int ImageDecodes;
    /// <summary>The images <see cref="ImageSoon"/>'s workers read and decoded that arrived.</summary>
    internal int ImagesSoon;
    /// <summary>The most file bytes <see cref="PrefetchImages"/> keeps unused (a field's npc portraits are a few MB).</summary>
    public const long PrefetchCapBytes = 16 << 20;

    /// <summary>The files one owner had <see cref="PrefetchImages"/> read, for <see cref="DropPrefetched"/> to let go.</summary>
    public sealed class ImageReadAhead
    {
        internal volatile bool Dropped;
        internal readonly System.Collections.Concurrent.ConcurrentQueue<string> Names = new();
    }

    /// <summary>
    /// Reads the files of the image entries (as <see cref="ImageFile"/> takes them) on a worker, for their first
    /// <see cref="ImageFile"/> to take instead of reading the archive on the main thread: the npc chat balloon's portrait
    /// (a 50-150 ms read on a busy disk, in the frame the balloon first opens). Bytes only, no engine object: the decode
    /// and the texture stay where they were. Entries already loaded or read ahead are skipped; the kept bytes stop at
    /// <see cref="PrefetchCapBytes"/>, and the ones nothing took go with <see cref="DropPrefetched"/> of <paramref name="owner"/>.
    /// </summary>
    public void PrefetchImages(IReadOnlyList<string> entries, ImageReadAhead owner)
    {
        var todo = new List<string>();
        for (int i = 0; i < entries.Count; i++)
            if (entries[i] is var e && !string.IsNullOrEmpty(e) && !KnownImage(e, out _, out _) && !todo.Contains(e, StringComparer.OrdinalIgnoreCase)) todo.Add(e);
        if (todo.Count == 0 || owner.Dropped) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var e in todo)
            {
                if (owner.Dropped || Interlocked.Read(ref prefetchedBytes) >= PrefetchCapBytes) return;
                try
                {
                    if (ImageName(e) is not { } name || prefetched.ContainsKey(name)) continue;
                    var bytes = Packs.Read("Resource/Image", name);
                    Interlocked.Increment(ref ImageWorkerReads);
                    if (!prefetched.TryAdd(name, bytes)) continue;
                    Interlocked.Add(ref prefetchedBytes, bytes.Length);
                    owner.Names.Enqueue(name);
                    if (owner.Dropped) TakePrefetched(name);   // dropped meanwhile: the drop may not have seen it
                }
                catch (Exception) { }   // the main thread's read reports it
            }
        });
    }

    /// <summary>Lets go of the files <see cref="PrefetchImages"/> read for <paramref name="owner"/> that nothing took (the
    /// field they were for is gone); its later requests read nothing.</summary>
    public void DropPrefetched(ImageReadAhead owner)
    {
        owner.Dropped = true;
        while (owner.Names.TryDequeue(out var name)) TakePrefetched(name);
    }

    /// <summary>The bytes <see cref="PrefetchImages"/> read for the entry, taken (null when it has none).</summary>
    internal byte[] TakePrefetched(string name)
    {
        if (!prefetched.TryRemove(name, out var bytes)) return null;
        Interlocked.Add(ref prefetchedBytes, -bytes.Length);
        return bytes;
    }

    /// <summary>
    /// A chat emoticon url's image ("img://emoticon:&lt;id&gt;"): the image loader's type 5 (GFxImageLoader::Protocol::Parse and the
    /// image callback FUN_140a59830, <see cref="Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImagePathOfUrl"/>), the emoticon's
    /// image_path read as a Resource/Image file. Null for any other url or an emoticon the table does not have.
    /// </summary>
    public Texture2D EmoticonImage(string url)
    {
        if (string.IsNullOrEmpty(url) || url.IndexOf(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImageHost, StringComparison.Ordinal) < 0) return null;
        var path = Ms2.Ui.GameTables.Shared(Packs, Language).ChatEmoticonData.ImagePathOfUrl(url);
        return path == null ? null : ImageFile(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(path));
    }

    /// <summary>
    /// GFxImageLoader::LoadProtocolImage (gfxui/gfximageloader.cpp:171) inside an HTML TextField &lt;img&gt;:
    /// handles <c>img://emoticon:&lt;id&gt;</c> (type 5) and <c>img://icon:&lt;path&gt;</c> (type 1, e.g. sticker pack
    /// tooltip preview icons from <c>ASTooltip::FUN_1409daa30</c>).
    /// </summary>
    public Texture2D ProtocolImage(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (EmoticonImage(url) is { } emoticon) return emoticon;
        if (url.IndexOf("img://icon:", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var path = Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImageUrlPath(url);
            if (!string.IsNullOrEmpty(path)) return ImageFile(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(path));
        }
        return null;
    }

    public string Str(string key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (strings == null || stringsLanguage != Language) { strings = StringTable(Packs, Language); stringsLanguage = Language; }
        return strings.TryGetValue(key, out var v) ? Ms2.Formats.World.TouchWords.Shown(key, genderWords.ReplaceGenderForms(v), Language) : key;
    }

    /// <summary>The gender words of the movies' texts (the Portuguese table has some), in the local player's form.</summary>
    static readonly ReservedWords genderWords = new(null, null) { LocalPlayerGender = () => Ms2Godot.Net.LiveSession.Instance?.Me.User?.Gender };

    // The flash string table of a language, read once per pack set and shared by all its UiAssets (each read its own copy
    // before: the login's, the HUD's, every npc talk's); read only once made.
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Dictionary<string, string>>>> stringTables = new();
    Dictionary<string, string> strings;
    string stringsLanguage;

    /// <summary>The flash string table of <paramref name="language"/>, read at the first ask; on any thread.</summary>
    public static Dictionary<string, string> StringTable(Ms2.Formats.Pack.PackSet packs, string language)
    {
        return stringTables.GetOrCreateValue(packs).GetOrAdd(language ?? "", _ => new Lazy<Dictionary<string, string>>(() =>
        {
            Dictionary<string, string> table = null;
            // korFlash, usmSubtitleText and stringMovie (NiGFxLocalizeManager::LoadStringTables)
            try { table = GameStrings.FlashTable(packs, language, LobbyFeatures.LocaleOf(packs)); }
            catch (Exception e) { EngineCalls.Warn($"UI string table: {e.Message}"); }
            table ??= new Dictionary<string, string>();
            table.TryAdd("$", "");
            return table;
        })).Value;
    }
}

/// <summary>DDS reader for the UI images: uncompressed formats are converted by <see cref="Ms2.Formats.Pixels.DdsPixels.ToRgba"/>, block-compressed ones go through Godot.</summary>
public static class DdsLoader
{
    /// <summary>The image of DDS file <paramref name="d"/>; null when neither reader takes it (or Godot's loads it empty),
    /// warned once per <paramref name="name"/>.</summary>
    public static Image Load(byte[] d, string name)
    {
        Error err;
        if (Ms2.Formats.Pixels.DdsPixels.IsBlockCompressed(d))
        {
            var img = new Image();
            err = img.LoadDdsFromBuffer(Ms2.Formats.Pixels.DdsPixels.ForGodotReader(d));
            if (err == Error.Ok && !img.IsEmpty()) { DeviceTextures.Fit(img, d); return img; }
            img.Dispose();
            if (err == Error.Ok) err = Error.FileCorrupt;
        }
        else
        {
            var rgba = Ms2.Formats.Pixels.DdsPixels.ToRgba(d, out int w, out int h);
            if (rgba != null) return Image.CreateFromData(w, h, false, Image.Format.Rgba8, rgba);
            err = Error.FileUnrecognized;
        }
        EngineCalls.WarnOnce(name, $"dds {name}: {err}");
        return null;
    }
}
