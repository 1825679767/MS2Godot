using Godot;
using Ms2.Ui.Hud;
using Marks = Ms2.Ui.Hud.NativeExpBar.Marks;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The exp bar or the prestige bar, drawn from <see cref="NativeExpBar"/>. Each part is laid down once on an item of its own: exp
/// that comes in moves the fill's cut and the line on its edge, a wider window lays the bar's grounds down again. The part still to
/// come goes bright and dark through its items' colour. The pictures, their places and the text format come from the player's own
/// movie files.
/// </summary>
public sealed partial class ExpBarCanvas : NativeWindowCanvas
{
    public const string ExpMovie = "uiexpbar", PrestigeMovie = "uiadventurelevelexpbar";

    static readonly StringName[] NodeNames = ["ExpBarCanvas", "PrestigeBarCanvas"];

    /// <summary>The names of a movie's parts.</summary>
    sealed record Names(string Bar, string Split, string RestBack, string Rest, string Pin);
    static readonly Names Exp = new("expbar_entity_body", "expbar_status_split", "m_restBg", "m_restBar", "m_restPin"),
        PrestigeNames = new("adventure_expbar_entity_body", "adventure_expbar_status_split", "m_notPenaltyBg", "m_notPenaltyBar", "m_notPenaltyPin");

    const string FillPart = "/m_bar/m_bg", Bubble = "/m_tooltipPoint", Edge = "/m_eff";
    /// <summary>The fill's picture ends as far from the bar's right end as it begins from the left, and the marks' upper end.</summary>
    const float FillMargin = 8, MarksY = 2;

    /// <summary>A clip of the part still to come: its pictures, each on an item of its own under the clip's.</summary>
    sealed class Pulse
    {
        public DrawLayer Clip;
        public DrawLayer[] Layers;
        public NativeSweep Look;
        /// <summary>A picture whose colours are raised as well draws through a colour map, the others through their item's colour.</summary>
        public ShaderMaterial[] Maps;
        public Vector2 At;
        public float Natural;
        public int Shown = -1;
    }

    readonly NativeExpBar bar;
    readonly Names names;
    DrawLayer ground, fill, line, light, bubble, marks, label;
    Pulse restBack, rest, pin;
    Rid cut;
    Rect2 mask;
    Transform2D lightAt;
    PictureText words;
    NativePicture edge;
    float wide = -1, lineY, bubbleY, labelY;

    public ExpBarCanvas(NativeExpBar bar, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(MovieOf(bar.Prestige), null, bar, assets, art, image, missing)
    {
        this.bar = bar;
        names = NamesOf(bar.Prestige);
        Name = NodeNames[bar.Prestige ? 1 : 0];
    }

    public static string MovieOf(bool prestige) => prestige ? PrestigeMovie : ExpMovie;
    static Names NamesOf(bool prestige) => prestige ? PrestigeNames : Exp;

    /// <summary>The bar's pictures, flattened before it is drawn. Its grounds follow at the window's width.</summary>
    public static void Ask(NativePictures pics, bool prestige)
    {
        var n = NamesOf(prestige);
        Ground(pics, n, 1920);
        FillOf(pics, n, 1920);
        foreach (string part in new[] { n.RestBack, n.Rest, n.Pin }) pics.Sweep(n.Bar + "/" + part);
        pics.Get(n.Split, 0);
        Line(pics, n);
        Words(pics, n);
        if (prestige) pics.Get(n.Bar + Bubble, 0);
        for (int f = 0; f < (prestige ? 1 : pics.Timeline(n.Bar + Edge).Frames); f++) pics.Get(n.Bar + Edge, f);
    }

    static NativePicture Ground(NativePictures pics, Names n, float width) => pics.Stretch(n.Bar + "/m_bg", width, NativeExpBar.Height);
    static NativePicture FillOf(NativePictures pics, Names n, float width) =>
        pics.Stretch(n.Bar + FillPart, width - FillMargin, pics.BoundsOf(n.Bar + "/m_bar", "m_bg")?.Size.Y ?? 1);
    static NativePicture Line(NativePictures pics, Names n) => pics.Get(n.Bar + "/m_split", 0);
    static NativePicture Words(NativePictures pics, Names n) => pics.Get(n.Bar + "/m_point", 0);

    protected override void Make()
    {
        ground = NewLayer();
        restBack = NewPulse(names.RestBack);
        fill = NewLayer();
        line = NewLayer();
        light = NewLayer(true);
        rest = NewPulse(names.Rest);
        pin = NewPulse(names.Pin);
        if (bar.Prestige) bubble = NewLayer();
        marks = NewLayer();
        label = NewLayer();

        DrawPicture(line, Line(pics, names), Vector2.Zero);
        if (bubble != null) DrawPicture(bubble, pics.Get(names.Bar + Bubble, 0), Vector2.Zero);
        lightAt = pics.TransformOf(names.Bar, "m_eff") ?? Transform2D.Identity;
        // the fill shows through a box that is moved with its value; both stand in the clip m_bar
        var clip = pics.PlaceOf(names.Bar, "m_bar") ?? Vector2.Zero;
        mask = pics.BoundsOf(names.Bar + "/m_bar", "m_mask") ?? default;
        mask.Position += clip;
        lineY = pics.PlaceOf(names.Bar, "m_split")?.Y ?? 0;
        bubbleY = pics.PlaceOf(names.Bar, "m_tooltipPoint")?.Y ?? 0;
        labelY = pics.PlaceOf(names.Bar, "m_point")?.Y ?? 0;
        words = Words(pics, names).Texts.Find(t => t.Name == "textField");
        RenderingServer.CanvasItemSetModulate(label.Id, new Color(1, 1, 1, pics.PlaceAt(names.Bar, "m_point", 0)?.Alpha ?? 1));
    }

    Pulse NewPulse(string part)
    {
        var look = pics.Sweep(names.Bar + "/" + part);
        var p = new Pulse
        {
            Clip = NewLayer(), Look = look, Layers = new DrawLayer[look.Parts.Count], Maps = new ShaderMaterial[look.Parts.Count],
            At = pics.PlaceOf(names.Bar, part) ?? Vector2.Zero, Natural = pics.BoundsOf(names.Bar, part)?.Size.X ?? 1,
        };
        for (int i = 0; i < p.Layers.Length; i++)
        {
            var one = look.Parts[i];
            var l = p.Layers[i] = NewLayer(p.Clip, one.Add);
            if (one.Adds != null)
            {
                p.Maps[i] = new ShaderMaterial { Shader = ColorMap.ShaderOf(one.Add ? 1 : 0) };
                RenderingServer.CanvasItemSetMaterial(l.Id, p.Maps[i].GetRid());
            }
            DrawPicture(l, one.Picture, Vector2.Zero);       // the part's own blend is its layer's
            SetPulse(p, i, 0);
        }
        return p;
    }

    protected override void Fill()
    {
        var what = bar.TakeMarks();
        float width = (float)bar.Width;
        if ((what & Marks.Width) != 0 && wide != width) LayDown(width);
        if ((what & (Marks.Width | Marks.Fill)) != 0)
        {
            RenderingServer.CanvasItemSetCustomRect(cut, true, new Rect2(mask.Position, (float)bar.Fill, mask.Size.Y));
            Put(line, (float)bar.SplitX, lineY);
            RenderingServer.CanvasItemSetTransform(light.Id, new Transform2D(lightAt.X, lightAt.Y, new Vector2((float)bar.EdgeX, lightAt.Origin.Y)));
            if (bubble != null) Put(bubble, (float)bar.BubbleX, bubbleY);
        }
        if ((what & (Marks.Width | Marks.Fill | Marks.Rest)) != 0) PlaceRest();
        if ((what & (Marks.Pulse | Marks.Rest)) != 0 && bar.HasRest) { Pulsate(restBack); Pulsate(rest); Pulsate(pin); }
        if ((what & Marks.Edge) != 0) DrawEdge();
        if ((what & (Marks.Width | Marks.Text)) != 0)
        {
            label.Clear();
            if (bar.TextShown && words != null) DrawText(label, words, bar.Text, new Vector2((float)bar.TextX, labelY));
        }
        bar.Drawn();
    }

    /// <summary>The parts whose pictures go with the bar's width.</summary>
    void LayDown(float width)
    {
        wide = width;
        ground.Clear();
        DrawPicture(ground, Ground(pics, names, width), pics.PlaceOf(names.Bar, "m_bg") ?? Vector2.Zero);
        fill.Clear();
        cut = fill.Cut(default);
        var picture = FillOf(pics, names, width);
        var at = (pics.PlaceOf(names.Bar, "m_bar") ?? Vector2.Zero) + (pics.PlaceOf(names.Bar + "/m_bar", "m_bg") ?? Vector2.Zero);
        picture.Draw(cut, at);
        foreach (var q in picture.Quads) if (q.Tex != null && !fill.Pages.Contains(q.Tex)) fill.Pages.Add(q.Tex);
        marks.Clear();
        var mark = pics.Get(names.Split, 0);
        for (int i = 1; i <= NativeExpBar.Splits; i++) DrawPicture(marks, mark, new Vector2((float)bar.SplitMarkX(i), MarksY));
    }

    static void Put(DrawLayer l, float x, float y) => RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, new Vector2(x, y)));

    static void Put(Pulse p, bool shown, float x, float scale)
    {
        RenderingServer.CanvasItemSetVisible(p.Clip.Id, shown);
        if (shown) RenderingServer.CanvasItemSetTransform(p.Clip.Id, new Transform2D(new Vector2(scale, 0), Vector2.Down, new Vector2(x, p.At.Y)));
    }

    void PlaceRest()
    {
        bool shown = bar.HasRest;
        Put(restBack, shown, restBack.At.X, (float)bar.GroundScale);
        Put(rest, shown && bar.RestWidth > 0, (float)bar.RestX, (float)bar.RestWidth / rest.Natural);
        Put(pin, shown, (float)bar.PinX, 1);
    }

    void Pulsate(Pulse p)
    {
        for (int i = 0; i < p.Layers.Length; i++) SetPulse(p, i, bar.PulseFrame % Math.Max(1, p.Look.Frames));
        p.Shown = bar.PulseFrame % Math.Max(1, p.Look.Frames);
    }

    static void SetPulse(Pulse p, int i, int frame)
    {
        var (id, part) = (p.Layers[i].Id, p.Look.Parts[i]);
        if (frame >= part.Frames.Length) return;
        var (xf, mul) = part.Frames[frame];
        bool first = p.Shown < 0 || p.Shown >= part.Frames.Length;
        var (oldXf, oldMul) = part.Frames[first ? 0 : p.Shown];
        if (first || xf != oldXf) RenderingServer.CanvasItemSetTransform(id, xf);
        if (p.Maps[i] is { } map)
        {
            var add = part.Adds[frame];
            if (first || mul != oldMul || add != part.Adds[p.Shown])
                ColorMap.Set(map, new ColorMap(new(mul.R, 0, 0, 0), new(0, mul.G, 0, 0), new(0, 0, mul.B, 0), new(0, 0, 0, mul.A), new(add.R, add.G, add.B, add.A)));
        }
        else if (first || mul != oldMul) RenderingServer.CanvasItemSetModulate(id, mul);
    }

    /// <summary>The light on the fill's edge: its pictures stay for a few frames each, and only another one is drawn.</summary>
    void DrawEdge()
    {
        var picture = pics.Get(names.Bar + Edge, bar.EdgeFrame);
        if (edge != null && SameLook(edge, picture)) return;
        edge = picture;
        light.Clear();
        DrawPicture(light, picture, Vector2.Zero);
    }

    static bool SameLook(NativePicture a, NativePicture b)
    {
        if (a.Quads.Count != b.Quads.Count) return false;
        for (int i = 0; i < a.Quads.Count; i++)
        {
            var (x, y) = (a.Quads[i], b.Quads[i]);
            if (x.Tex != y.Tex || x.Src != y.Src || x.Dst != y.Dst || x.Xf != y.Xf || x.Mul != y.Mul) return false;
        }
        return true;
    }

    protected override bool Moves => bar.Moving;
    protected override void Move(double delta) => bar.Step(delta * 1000);
}
