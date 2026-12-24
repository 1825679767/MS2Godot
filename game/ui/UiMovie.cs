using System.Text.Json.Nodes;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>One movie's layout (its own, or a library movie's) with lookups by character id.</summary>
public sealed class UiScope
{
    public JsonObject Layout;
    public UiAssets Assets;
    public Dictionary<int, JsonObject> SubImages = new();
    public Dictionary<int, JsonObject> Images = new();
    /// <summary>The scope's symbols by id (a stored layout's are decoded as they are asked for).</summary>
    public Ms2.Swf.LayoutSymbols Symbols;
    /// <summary>The movie the scope's symbols are defined in (a library's own movie) and the root movie that loads it: where an
    /// IMG tag's export name is looked up (UiAssets.ExportedImage).</summary>
    public string MovieKey, RootKey;
    /// <summary>Holds every atlas <see cref="Bitmap"/> gave, while the scope's owner lives (<see cref="As3View.KeepAtlases"/>);
    /// null: only what draws an atlas holds it.</summary>
    public HashSet<Texture2D> Held;

    public UiScope(JsonObject layout, UiAssets assets)
    {
        Layout = layout; Assets = assets;
        Symbols = Ms2.Swf.LayoutSymbols.Of(layout["symbols"]) ?? Ms2.Swf.LayoutSymbols.Of(new JsonObject());
        foreach (var n in layout["images"] as JsonArray ?? new JsonArray()) Images[(int)n["id"]] = (JsonObject)n;
        foreach (var n in layout["subImages"] as JsonArray ?? new JsonArray()) SubImages[(int)n["id"]] = (JsonObject)n;
    }

    public JsonObject Symbol(int id) => Symbols.Get(id);

    /// <summary>The symbol as plain values (shared, nothing in it may be changed), null when the movie has none of that id.</summary>
    public Ms2.Swf.LayoutSymbol Read(int id) => Symbols.Read(id);

    /// <summary>The atlas file <see cref="Bitmap"/> takes a bitmap id's texture from (null when it has none), without reading it.</summary>
    public string AtlasFile(int id)
    {
        if (!SubImages.TryGetValue(id, out var sub)) return Images.TryGetValue(id, out var whole) ? (string)whole["file"] : null;
        return Images.TryGetValue((int)sub["image"], out var im) ? (string)im["file"] : null;
    }

    /// <summary>The atlas file and rectangle of a bitmap id without its texture, so any thread may ask; null for a whole image (its
    /// size is the texture's) and for an id the movie does not have.</summary>
    public (string File, Rect2 Region)? AtlasPiece(int id) =>
        SubImages.TryGetValue(id, out var sub) && AtlasFile(id) is { Length: > 0 } file ? (file, RegionOf(sub)) : null;

    static Rect2 RegionOf(JsonObject sub) => new((float)(double)sub["x"], (float)(double)sub["y"], (float)(double)sub["w"], (float)(double)sub["h"]);

    /// <summary>Texture region (atlas file and rectangle) of a bitmap id used by a shape fill.</summary>
    public (Texture2D Tex, Rect2 Region)? Bitmap(int id)
    {
        if (!SubImages.TryGetValue(id, out var sub))
        {
            // a whole image (DefineBits with its file) rather than an atlas rectangle
            if (!Images.TryGetValue(id, out var whole) || (string)whole["file"] is not string wf || Assets.Atlas(wf) is not { } wt) return null;
            Held?.Add(wt);
            return (wt, new Rect2(Vector2.Zero, wt.GetSize()));
        }
        int image = (int)sub["image"];
        if (!Images.TryGetValue(image, out var im)) return null;
        var tex = Assets.Atlas((string)im["file"]);
        if (tex == null) return null;
        Held?.Add(tex);
        return (tex, RegionOf(sub));
    }
}

/// <summary>A loaded movie: builds the node tree of its root timeline or of one of its classes.</summary>
public sealed class UiMovie
{
    public string Name;
    public UiScope Scope;
    public UiAssets Assets;
    readonly Dictionary<string, UiScope> library = new();

    public UiMovie(UiAssets assets, string name)
    {
        Assets = assets; Name = name;
        var layout = assets.LoadLayout(name);
        Scope = new UiScope(layout, assets) { MovieKey = name, RootKey = name };
        if (layout["library"] is JsonObject lib)
            foreach (var (k, v) in lib) library[k] = new UiScope(new JsonObject
            {
                ["symbols"] = Ms2.Swf.LayoutCodec.Clone(v["symbols"]), ["images"] = v["images"]?.DeepClone(), ["subImages"] = v["subImages"]?.DeepClone(),
            }, assets) { MovieKey = k, RootKey = name };
    }

    /// <summary>The atlases its pictures lie in, to be read ahead.</summary>
    public List<string> AtlasFiles()
    {
        var files = new HashSet<string>();
        foreach (var sc in library.Values.Prepend(Scope))
            foreach (int id in sc.SubImages.Keys.Concat(sc.Images.Keys))
                if (sc.AtlasFile(id) is { Length: > 0 } f) files.Add(f);
        return files.ToList();
    }

    readonly Dictionary<string, UiMovie> externals = new();

    /// <summary>Another movie of the pack loaded whole, for symbols a dialog looks up by name at run time (getDefinitionByName).</summary>
    public UiMovie External(string name)
    {
        if (!externals.TryGetValue(name, out var m)) externals[name] = m = Assets.Movie(name);
        return m;
    }

    /// <summary>The rate its timelines play at: its root movie's, not its own header's.</summary>
    public double Fps => Ms2.Ui.UiController.MovieFrameRate(Name, Scope.Layout["fps"] == null ? 30 : (double)Scope.Layout["fps"]);
    public double StageWidth => (double)Scope.Layout["stage"]["width"];
    public double StageHeight => (double)Scope.Layout["stage"]["height"];

    /// <summary>The root timeline as a movie clip. <paramref name="scale"/> is the scale the caller applies on top (for text crispness).</summary>
    public MovieClipNode BuildRoot(double scale = 1)
    {
        var root = new MovieClipNode(this, Scope, Scope.Layout["root"] as JsonObject, null, scale, scale);
        root.Build();
        return root;
    }

    public MovieClipNode BuildClass(string className, double scale = 1) => BuildClass(className, scale, scale);

    /// <summary>A class instance after setSize(w, h) (CLIK resets the scale to 1): a 9-slice symbol rebuilds its grid at
    /// that size; without a grid the clip is built as is.</summary>
    public MovieClipNode BuildClassSized(string className, double scale, float w, float h)
    {
        foreach (var sc in library.Values.Prepend(Scope))
            if (sc.Symbols.OfClass(className, out var id) is { } sym) return BuildSized(sc, id, sym, scale, w, h);
        return null;
    }

    /// <summary><see cref="BuildClassSized"/> for a symbol of this movie by id (an instance's own symbol).</summary>
    public MovieClipNode BuildSymbolSized(int id, double scale, float w, float h) =>
        Scope.Symbol(id) is { } sym ? BuildSized(Scope, id, sym, scale, w, h) : null;

    /// <summary><see cref="BuildSymbolSized(int, double, float, float)"/> for a symbol of a given scope (a library's).</summary>
    public MovieClipNode BuildSymbolSized(UiScope sc, int id, double scale, float w, float h) =>
        sc.Symbol(id) is { } sym ? BuildSized(sc, id, sym, scale, w, h) : null;

    MovieClipNode BuildSized(UiScope sc, int id, JsonNode sym, double scale, float w, float h)
    {
        NineCtx ctx = null;
        if (sym["scale9"] != null && sym["bounds"] != null)
        {
            var b = UiBuilder.Rc(sym["bounds"]);
            ctx = new NineCtx { Grid = UiBuilder.Rc(sym["scale9"]), Bounds = b, Sx = w / Math.Max(b.Size.X, 0.001f), Sy = h / Math.Max(b.Size.Y, 0.001f) };
        }
        return UiBuilder.BuildSprite(this, sc, id, scale, scale, ctx);
    }

    /// <summary>
    /// A class placement drawn at (<paramref name="csx"/>, <paramref name="csy"/>): when the class symbol (looked up as
    /// <see cref="BuildClass(string, double, double)"/> does) is a sprite with a 9-slice grid, it is built at that size with
    /// the grid, as Scaleform slices the nested clips of a scaled scale9 sprite; otherwise null.
    /// </summary>
    public MovieClipNode BuildClassNine(string className, double scale, double csx, double csy)
    {
        if (className == null || (Math.Abs(csx - 1) <= 1e-3 && Math.Abs(csy - 1) <= 1e-3)) return null;
        foreach (var sc in library.Values.Append(Scope))
            if (sc.Symbols.OfClass(className, out var id) is { } sym)
            {
                if (sym["scale9"] == null || sym["bounds"] == null || (string)sym["kind"] != "sprite") return null;
                var b = UiBuilder.Rc(sym["bounds"]);
                return BuildSized(sc, id, sym, scale, b.Size.X * (float)csx, b.Size.Y * (float)csy);
            }
        return null;
    }

    /// <summary>A class of the libraries or the movie built at (<paramref name="sx"/>, <paramref name="sy"/>). <paramref name="nine"/>
    /// is the grid context of the space it goes into (a clip added by code under a scaled scale9 sprite), null outside one.</summary>
    public MovieClipNode BuildClass(string className, double sx, double sy, NineCtx nine = null)
    {
        if (className == null) return null;
        foreach (var (key, sc) in library)
            if (sc.Symbols.OfClass(className, out var id) != null) return UiBuilder.BuildSprite(this, sc, id, sx, sy, nine);
        if (Scope.Symbols.OfClass(className, out var own) != null) return UiBuilder.BuildSprite(this, Scope, own, sx, sy, nine);
        return null;
    }
}
