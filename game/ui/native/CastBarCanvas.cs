using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The cast bar, drawn from <see cref="NativeCastBar"/>. The fill, its shine and the dark letters over it are drawn once into an item
/// that shows a part of them; while a cast runs only that part and the place of the light at its edge are set. The shine and the
/// light's sparks are played by the renderer. The pictures, their places, how they flash and fade and the text formats come from the
/// player's own movie file.
/// </summary>
public sealed partial class CastBarCanvas : NativeWindowCanvas
{
    public const string Movie = "uicastingbar";
    const string Bar = "UICastringBar", GaugeName = "m_gauge", Gauge = Bar + "/" + GaugeName, Fills = Gauge + "/m_statusbar", EdgeClip = Gauge + "/m_eff";
    const string Shine = Gauge + "/" + NativeArt.Running, Pulse = Bar + "/" + NativeArt.Running;
    // the running movie's fill, inside the gauge: where it starts, how wide it gets and how high it is
    const float FillX = 5, FillWide = 377, FillHigh = 34;
    /// <summary>The light at the edge stands this far before the fill's end.</summary>
    static readonly Vector2 EdgeAt = new(-5, -5);
    static readonly string[] Colours = { "yellow", "blue", "green", "red", "red2" };
    static readonly StringName NodeName = "CastBar";

    readonly NativeCastBar bar;
    readonly List<LayerTrack> tracks = new();
    DrawLayer fill, colour, edge, captionUnder, captionOver, timeUnder, timeOver;
    PictureText captionUnderText, captionOverText, timeUnderText, timeOverText;
    bool edgeShown = true, timeDrawn;
    float filled = -1;

    public CastBarCanvas(NativeCastBar bar, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, bar, assets, art, image, missing)
    {
        this.bar = bar;
        Name = NodeName;
    }

    /// <summary>The bar's pictures, flattened before it is made.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Tracks(Bar);
        pics.Tracks(Gauge);
        pics.Sweep(Pulse, added: true);
        pics.Sweep(Shine, added: true);
        pics.Sweep(EdgeClip);
        Back(pics);
        Texts(pics);
        foreach (string c in Colours) FillOf(pics, c);
    }

    static NativePicture Back(NativePictures pics)
    {
        int n = 0;
        return pics.Part(Gauge, "back", (name, _) => string.IsNullOrEmpty(name) && n++ == 0, 0, Transform2D.Identity);
    }

    static NativePicture Texts(NativePictures pics) =>
        pics.Part(Gauge, "texts", (name, _) => name is "m_text1" or "m_text2" or "m_timetext1" or "m_timetext2", 0, Transform2D.Identity);

    static NativePicture FillOf(NativePictures pics, string colour) =>
        pics.Get(Fills, pics.FrameOf(Fills, colour), pics.TransformOf(Gauge, "m_statusbar") ?? Transform2D.Identity);

    protected override void Make()
    {
        foreach (var t in Texts(pics).Texts)
            if (t.Name == "m_text1") captionOverText = t;
            else if (t.Name == "m_text2") captionUnderText = t;
            else if (t.Name == "m_timetext1") timeOverText = t;
            else if (t.Name == "m_timetext2") timeUnderText = t;

        var children = pics.Tracks(Bar).Parts;
        var gauge = NewLayer();
        tracks.Add(new LayerTrack(gauge, children.Find(p => p.Name == GaugeName)));
        DrawPicture(gauge, Back(pics), Vector2.Zero);
        (captionUnder, timeUnder) = (NewLayer(gauge), NewLayer(gauge));

        fill = NewLayer(gauge);
        RenderingServer.CanvasItemSetClip(fill.Id, true);
        colour = NewLayer(fill);
        var shine = pics.Tracks(Gauge).Parts.Find(p => p.Name == null && p.Pictures == null);
        pics.Sweep(Shine, added: true).Draw(NewLayer(fill, additive: true), shine.Frames[0].Xf.Origin);
        (captionOver, timeOver) = (NewLayer(fill), NewLayer(fill));

        edge = NewLayer(gauge);
        pics.Sweep(EdgeClip).Draw(edge, add: false);
        pics.Sweep(EdgeClip).Draw(NewLayer(edge, additive: true), add: true);

        // the flashes over the bar, each in the frames it has in one of the ways the bar comes and in the one it goes
        foreach (var p in children)
        {
            if (p.Name != null) continue;
            var l = NewLayer(additive: true);
            if (p.Pictures != null) DrawPicture(l, p.Pictures[0], Vector2.Zero);
            else pics.Sweep(Pulse, added: true).Draw(l);
            tracks.Add(new LayerTrack(l, p));
        }
    }

    protected override void Fill()
    {
        var what = bar.TakeMarks();
        if ((what & NativeCastBar.Marks.Frame) != 0) foreach (var t in tracks) t.Show(bar.Frame);
        if ((what & NativeCastBar.Marks.Color) != 0)
        {
            colour.Clear();
            DrawPicture(colour, FillOf(pics, bar.Color), Vector2.Zero);
        }
        if ((what & NativeCastBar.Marks.Fill) != 0) PlaceFill();
        if ((what & NativeCastBar.Marks.Texts) != 0) DrawBoth(captionUnder, captionUnderText, captionOver, captionOverText, bar.Caption, whole: false);
        if ((what & NativeCastBar.Marks.Time) != 0 && (bar.TimeShown || timeDrawn))
            DrawBoth(timeUnder, timeUnderText, timeOver, timeOverText, (timeDrawn = bar.TimeShown) ? bar.Time : null, whole: true);
        bar.Drawn();
    }

    void PlaceFill()
    {
        // a movie keeps a place in twentieths of a pixel
        float wide = MathF.Floor((float)bar.Share * FillWide * 20 + .5f) / 20;
        if (wide != filled)
        {
            filled = wide;
            RenderingServer.CanvasItemSetCustomRect(fill.Id, true, new Rect2(FillX, 0, wide, FillHigh));
            RenderingServer.CanvasItemSetVisible(fill.Id, wide > 0);
            RenderingServer.CanvasItemSetTransform(edge.Id, new Transform2D(0, EdgeAt + new Vector2(wide, 0)));
        }
        if (bar.Edge != edgeShown) RenderingServer.CanvasItemSetVisible(edge.Id, edgeShown = bar.Edge);
    }

    /// <summary>A text in light letters on the empty bar and in dark ones on the fill.</summary>
    void DrawBoth(DrawLayer under, PictureText light, DrawLayer over, PictureText dark, string s, bool whole)
    {
        under.Clear();
        over.Clear();
        DrawText(under, light, s, Vector2.Zero, whole: whole);
        DrawText(over, dark, s, Vector2.Zero, whole: whole);
    }
}
