using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>What the guild window and the window of its house draw alike: texts in the fields of the file, a symbol with its labels, a
/// picture behind a frame.</summary>
public abstract partial class GuildCanvasBase : NativeWindowCanvas
{
    protected const string TextField = "textField";
    const string Viewer = "export_image_viewer";

    readonly Action markAll;

    protected GuildCanvasBase(string movie, NativeWindowHost host, IDrawnWindow window, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(movie, host, window, assets, art, image, missing) => markAll = window.MarkAll;

    /// <summary>A scroll bar's four parts.</summary>
    protected sealed record BarSet(string Symbol, float Wide)
    {
        public readonly string Up = Symbol + "/upArrow", Down = Symbol + "/downArrow", Track = Symbol + "/track", Thumb = Symbol + "/thumb";
    }

    protected static Vector2 At(double x, double y) => new((float)x, (float)y);
    protected static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    /// <summary>A player's text where markup is read.</summary>
    protected static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;");

    // ---- the pictures

    protected static readonly Func<string, string, bool> Unnamed_ = static (n, c) => n is null or TextField or "m_msg" && c != Efc;
    /// <summary>A symbol's own layers and labels, without what the window draws itself. <paramref name="within"/>: those of this child, at its place.</summary>
    protected static NativePicture Own(NativePictures p, string symbol, int frame = 0, string within = null) =>
        p.Part(symbol, within == null ? "own" : "own " + within, Unnamed_, frame, Transform2D.Identity, within);

    // ---- the fields the texts stand in

    protected PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    readonly Dictionary<(string, string), PictureText> fields = new();
    /// <summary>A named text field of a symbol, in the symbol's place.</summary>
    protected PictureText Field(string symbol, string child)
    {
        if (fields.TryGetValue((symbol, child), out var t)) return t;
        var pic = Only(pics, symbol, child);
        return fields[(symbol, child)] = pic.Texts.Count > 0 ? pic.Texts[0] : Named(pic, child);
    }

    const float MostText = 1.5f;
    /// <summary>The field around the middle of its one line, high enough for the largest text size: the line stands where the original's
    /// does and grows both ways.</summary>
    protected PictureText Line(PictureText t)
    {
        float line = assets.LineRatios(t.Style.FontClass).Height * t.Style.Size * t.Scale.Y, middle = t.Rect.Position.Y + 2 + line / 2;
        float height = Math.Max(line * MostText + 8, t.Rect.Size.Y);
        return t with { Rect = new Rect2(t.Rect.Position.X, middle - height / 2, t.Rect.Size.X, height) };
    }
    protected static PictureText Wide(PictureText t, double x, double width) => t with { Rect = new Rect2(At(x, t.Rect.Position.Y), At(width, t.Rect.Size.Y)) };

    /// <summary>One line in its field, smaller when it is wider than <paramref name="room"/> (0: than the field).</summary>
    protected void One(DrawLayer l, PictureText t, string s, Vector2 at, double room = 0, Color? color = null)
    {
        if (string.IsNullOrEmpty(s)) return;
        t = Line(t);
        float most = t.Rect.Size.X - 4;
        DrawTextWithin(l, t, s, at, room > 0 ? Math.Min(most, (float)room) : most, color, middle: true);
    }
    protected void One(DrawLayer l, string symbol, string child, string s, Vector2 at, double room = 0, Color? color = null) => One(l, Field(symbol, child), s, at, room, color);

    /// <summary>How wide <see cref="One"/> draws a text.</summary>
    protected double WidthOf(PictureText t, string s, double room = 0) => Math.Min(TextWidth(Line(t), s), room > 0 ? room : t.Rect.Size.X - 4);

    /// <summary>A text of more lines in its field, smaller until all of it fits.</summary>
    protected void Lines(DrawLayer l, PictureText t, string html, Vector2 at, bool middle = false) => DrawRich(l, t with { Style = t.Style.Wrapped() }, html, at, null, middle, shrinks: true, freely: true);

    /// <summary>The sign for dragging has no name of its own in the file.</summary>
    const string MouseDrag = "__id29_";
    protected static NativePicture ViewerFrame(NativePictures p) => p.Part(Viewer, "frame", static (n, c) => n == null && c == null, 0, Transform2D.Identity);
    protected static NativePicture ViewerHints(NativePictures p) => p.Part(Viewer, "hints", static (n, c) => n is "m_mouseBg" or "m_mouseWheel" or MouseDrag, 0, Transform2D.Identity);

    /// <summary>A symbol's own layers with its labels.</summary>
    protected void Ground(DrawLayer l, string symbol, Vector2 at)
    {
        var own = Own(pics, symbol);
        DrawPicture(l, own, at);
        foreach (var t in own.Texts) Label(l, t, at);
    }

    /// <summary>A label of the game's own text, which may be marked up: one line, or as many as its field is made for.</summary>
    protected void Label(DrawLayer l, PictureText t, Vector2 at, double room = 0)
    {
        string s = assets.Str(t.Initial);
        if (t.Style.Wrap && t.Rect.Size.Y > 2 * assets.LineRatios(t.Style.FontClass).Height * t.Style.Size && TextWidth(t, s) > t.Rect.Size.X - 4) Lines(l, t, s, at);
        else One(l, t, s, at, room);
    }

    // ---- pictures that come from the players

    protected readonly List<string> waiting = new();
    double waited;
    const double LateStep = 0.5;

    /// <summary>An image drawn at a size; one that is still on its way is drawn when it has come.</summary>
    protected void DrawImage(DrawLayer l, string path, Vector2 at, double width, double height)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (image(path) is not { } tex)
        {
            if (IsDownload(path) && !waiting.Contains(path)) { waiting.Add(path); Wake(); }
            return;
        }
        l.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(at, At(width, height)), tex.GetRid());
    }

    protected override bool Moves => waiting.Count > 0;

    protected override void Move(double delta)
    {
        if (waiting.Count == 0 || (waited += delta) < LateStep) return;
        waited = 0;
        foreach (var path in waiting)
            if (image(path) != null) { markAll(); return; }
    }

    /// <summary>A picture that is moved and enlarged behind its frame.</summary>
    protected void DrawView(DrawLayer l, PictureView view, string path)
    {
        RenderingServer.CanvasItemSetCustomRect(l.Id, true, new Rect2(At(view.X, view.Y), At(view.Width, view.Height)));
        RenderingServer.CanvasItemSetClip(l.Id, true);
        if (string.IsNullOrEmpty(path)) return;
        if (image(path) is { } tex) view.SetSize(tex.GetWidth(), tex.GetHeight());
        DrawImage(l, path, At(view.Place.X, view.Place.Y), view.Place.Width, view.Place.Height);
    }

    /// <summary>A row with two of a house's facilities.</summary>
    protected void Facilities(DrawLayer l, string symbol, (string One, string Two) row, Vector2 at)
    {
        One(l, symbol, "m_facility1", row.One, at);
        One(l, symbol, "m_facility2", row.Two, at);
    }
}
