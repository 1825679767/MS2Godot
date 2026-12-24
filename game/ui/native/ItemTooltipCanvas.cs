using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The item tooltips drawn natively: one node for all of them, with a few canvas items per tooltip on the screen. A tooltip is drawn
/// when it comes up and never again while it stands (<see cref="ItemTooltips.Changed"/> tells); its canvas items are kept for the next
/// one. The pictures and the text styles are the player's own movie's (<see cref="NativePictures"/>). The node lives in the tooltip
/// movie's view, so it stands in the stage's units and follows the view's size and scale.
/// </summary>
public sealed partial class ItemTooltipCanvas : Node2D, ITooltipParts
{
    const string Color = "export_renderer_color", GaugeFill = "gaugeBarWithTwoColor/m_gauge", Close = "export_btn_tooltip_close", GaugeGlow = ItemTooltipLayout.Gauge + "/m_effect";

    /// <summary>The frame of the gauge's glow its sparks start at.</summary>
    const int SparksFrom = 11;
    static readonly StringName NodeName = "ItemTooltipCanvas";
    /// <summary>How often a picture a player made is looked for again until its download is there.</summary>
    const double DownloadPoll = 0.5;
    /// <summary>The order of a tooltip's canvas items. A film's player is a node of this one, and the engine numbers those from 0 on, so
    /// what lies under the films is below 0 and what lies over them far above.</summary>
    const int UnderFilms = -1, OverFilms = 1000;

    /// <summary>The canvas items of one tooltip.</summary>
    sealed class Drawn
    {
        public Rid Root;
        public DrawLayer Body, Shine, Glow, CloseButton;
        public readonly List<VideoPlayerNode> Films = new();    // the hovered item's first, then the one's it is compared with
        public Vector2? GlowAt;       // where a gauge's glow plays
        public double GlowTime = -1;  // how long it has played, -1 once it is over
        public ItemTip Tip;
        public ItemTooltipLayout Layout;
        public bool Shines;
        public readonly List<UiAssets.ImageLoad> Pictures = new();      // the previews a worker still reads
        public string Late;     // the path of a player's picture still on its way
        public int Close = -1, Order = -1;
        public double X = double.NaN, Y = double.NaN;
        public bool Glows => GlowAt != null && GlowTime >= 0;
    }

    readonly As3View view;
    readonly ItemTooltips tips;
    readonly UiAssets assets;
    readonly string movie;
    NativeWindowArt art;
    NativePictures pics;
    TextPainter text;
    readonly Action<string> broken;
    readonly List<Drawn> drawn = new(), free = new();
    readonly List<VideoPlayerNode> idleFilms = new();               // stopped: they hold no film and no texture
    readonly Dictionary<string, Field> fields = new();              // by symbol, one behind the other

    /// <summary>A text field of a symbol. Found by its symbol's name: a key of several values would make the release build compile the
    /// dictionary of such keys at the first tooltip, it only holds the ones of classes and plain types.</summary>
    sealed record Field(string Child, int Frame, PictureText Text, Field Next);
    readonly Dictionary<PaintStyle, PaintStyle> grown = new();      // the styles at a larger text size option
    readonly Dictionary<PaintStyle, PaintStyle> wrapped = new();    // the styles of fields whose long lines break here
    readonly Dictionary<string, Func<string, string, bool>> keeps = new();
    Func<HtmlImage, TextNode.ImageBox> box;
    CanvasItemMaterial add;
    int textPercent, fontRevision;
    double untilPoll;
    bool told;

    /// <summary><paramref name="broken"/> gets what the player's UI packs lack, once.</summary>
    public ItemTooltipCanvas(As3View view, UiAssets assets, string movie, Action<string> broken)
    {
        (this.view, this.assets, this.movie, this.broken) = (view, assets, movie, broken);
        Name = NodeName;
        tips = new ItemTooltips(this);
        tips.Changed += Reconcile;
        SetProcess(false);
        SetNotifyTransform(true);
    }

    // the engine turns _Process on for a node that has one when it gets ready
    public override void _Ready() => SetProcess(false);

    /// <summary>What it draws with, given before the first tooltip.</summary>
    public void Use(NativeWindowArt made)
    {
        art = made;
        (pics, text) = (art.Pictures, art.Text);
        string home = pics.MovieOf(ItemTooltipLayout.KindsItem);
        box = im => TextNode.BoxOf(assets, home, movie, im);
        textPercent = Settings.TextSize;
        fontRevision = Settings.UiFontRevision;
        text.Follow(this);
        told = false;
        foreach (var d in free) d.Shine.Clear();        // it is drawn once, from the pictures of before
    }

    public ItemTooltips Tips => tips;
    /// <summary>The canvas items filled so far, for the checks.</summary>
    public int Fills { get; private set; }

    /// <summary>Flattens what most tooltips show, on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        const string K = ItemTooltipLayout.KindsItem;
        pics.Part(K, Unnamed, (n, c) => n == null && c != PcBang, 0, Transform2D.Identity);
        var row = new Transform2D(new Vector2((float)ItemTooltipLayout.RowPlaceX, 0), new Vector2(0, (float)ItemTooltipLayout.RowPlaceY), Vector2.Zero);
        for (int grade = 0; grade <= 6; grade++)
        {
            int rank = pics.FrameOf(K + "/m_rankIcon", "_" + grade);
            pics.Part(ItemTooltipLayout.PackageRow, Unnamed, (n, c) => n == null && c != PcBang, rank, row, "m_rankIcon");
            pics.Part(K + "/m_nameAndRank", Unnamed, (n, c) => n == null && c != PcBang, pics.FrameOf(K + "/m_nameAndRank", "_" + grade), Transform2D.Identity);
            pics.Part(K + "/m_rankIcon", Unnamed, (n, c) => n == null && c != PcBang, rank, Transform2D.Identity);
        }
        pics.Sweep(K + "/m_eff", added: true);
        pics.Get(Close);
        pics.Get(GaugeGlow, SparksFrom);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged)
        {
            if (text == null) return;
            if (text.Follow(this)) Again();
            else Relay();
        }
        // the engine draws every item again when the screen pixels per unit change without the canvas moving
        else if (what == NotificationDraw) { if (text != null && text.Follow(this)) Again(); }
        else if (what == NotificationPredelete) FreeAll();
    }

    /// <summary>The stage was resized: the tooltips on the screen are placed again.</summary>
    public void Relay()
    {
        if (view.Player is { } p) tips.Relay(p.StageW, p.StageH);
    }

    /// <summary>The font or the text size option changed.</summary>
    public void TextChanged()
    {
        if (text == null || fontRevision == Settings.UiFontRevision && textPercent == Settings.TextSize) return;
        (fontRevision, textPercent) = (Settings.UiFontRevision, Settings.TextSize);
        grown.Clear();
        Again();
    }

    void Again()
    {
        foreach (var d in drawn) d.Layout = null;
        Relay();
    }

    // ---- what is on the screen ----

    void Reconcile()
    {
        for (int i = drawn.Count - 1; i >= 0; i--)
        {
            var d = drawn[i];
            if (d.Tip.Visible && Contains(d.Tip)) continue;
            RenderingServer.CanvasItemSetVisible(d.Root, false);
            Empty(d);
            StopFilms(d, 0);
            (d.Tip, d.Layout) = (null, null);
            drawn.RemoveAt(i);
            free.Add(d);
        }
        bool late = false;        // something still to come: a download, the rest of a glow
        int order = 0;
        for (int i = 0; i < tips.Shown.Count; i++)
        {
            var tip = tips.Shown[i];
            if (!tip.Visible) continue;
            var d = Of(tip);
            if (d.Layout != tip.Layout) Fill(d);
            if (d.X != tip.X || d.Y != tip.Y)
            {
                (d.X, d.Y) = (tip.X, tip.Y);
                RenderingServer.CanvasItemSetTransform(d.Root, new Transform2D(0, new Vector2((float)tip.X, (float)tip.Y)));
            }
            if (tip.HasClose && d.Close != tip.Close) DrawClose(d);
            if (d.Order != order) RenderingServer.CanvasItemSetDrawIndex(d.Root, d.Order = order);
            order++;
            late |= d.Late != null || d.Glows;
        }
        HoldFilms();
        SetProcess(late);
        if (pics.Broken is { } what && !told)
        {
            told = true;
            Callable.From(() => broken(what)).CallDeferred();
        }
    }

    /// <summary>One film runs at a time, the hovered item's of the tooltip on top, and none while the tooltips are not seen; any other
    /// shows its first picture.</summary>
    void HoldFilms()
    {
        VideoPlayerNode plays = null;
        int top = -1;
        foreach (var d in drawn) if (d.Films.Count > 0 && d.Order > top) (plays, top) = (d.Films[0], d.Order);
        foreach (var d in drawn) foreach (var f in d.Films) f.Hold = unseen || f != plays;
    }

    /// <summary>The player hid the whole UI, the tooltips with it.</summary>
    public bool Unseen { set { if (unseen != value) { unseen = value; HoldFilms(); } } }
    bool unseen;

    bool Contains(ItemTip tip)
    {
        for (int i = 0; i < tips.Shown.Count; i++) if (tips.Shown[i] == tip) return true;
        return false;
    }

    Drawn Of(ItemTip tip)
    {
        foreach (var o in drawn) if (o.Tip == tip) return o;
        Drawn d;
        if (free.Count > 0) { d = free[^1]; free.RemoveAt(free.Count - 1); }
        else
        {
            d = new Drawn { Root = RenderingServer.CanvasItemCreate() };
            RenderingServer.CanvasItemSetParent(d.Root, GetCanvasItem());
            d.Body = new DrawLayer(d.Root, UnderFilms);
            d.Shine = new DrawLayer(d.Root, OverFilms, add ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add });
            d.Glow = new DrawLayer(d.Root, OverFilms + 1, add);
            d.CloseButton = new DrawLayer(d.Root, OverFilms + 2);
            RenderingServer.CanvasItemSetVisible(d.Shine.Id, false);
        }
        (d.Tip, d.Layout, d.Close, d.X, d.Order, d.GlowTime) = (tip, null, -1, double.NaN, -1, 0);
        RenderingServer.CanvasItemSetVisible(d.Root, true);
        drawn.Add(d);
        return d;
    }

    static void Empty(Drawn d)
    {
        foreach (var load in d.Pictures) UiAssets.DropImage(load);
        d.Pictures.Clear();
        d.Body.Clear();
        d.CloseButton.Clear();
        d.Glow.Clear();
        d.GlowAt = null;
        d.Late = null;
    }

    void Fill(Drawn d)
    {
        Empty(d);
        d.Layout = d.Tip.Layout;
        d.Close = -1;
        Fills++;
        bool shines = false;
        int films = 0;
        foreach (var p in d.Layout.Pieces)
        {
            if (p.Kind == TipKind.Shine) { shines = true; PlaceShine(d, p); }
            else if (p.Kind == TipKind.Movie) PlaceFilm(d, p, films++);
            else Draw(d, p);
        }
        StopFilms(d, films);
        TextPainter.End();
        if (d.GlowAt != null) DrawGlow(d);
        if (d.Shines != shines) RenderingServer.CanvasItemSetVisible(d.Shine.Id, d.Shines = shines);
        art.EndReads();
    }

    /// <summary>The tooltip's film of this number, from its start; one that plays already goes on (the tooltip was only laid out again).
    /// Its file is read and decoded on workers. Its sound plays at the movie volume: the VideoPlayer the original's tooltip makes sets its
    /// stream's volume to 1.</summary>
    void PlaceFilm(Drawn d, TipPiece p, int index)
    {
        VideoPlayerNode film;
        if (index < d.Films.Count) film = d.Films[index];
        else
        {
            if (idleFilms.Count > 0) { film = idleFilms[^1]; idleFilms.RemoveAt(idleFilms.Count - 1); }
            else AddChild(film = new VideoPlayerNode { ReadsInTurn = true, SoundVolume = 1, SoundBus = SoundBuses.Movie });
            d.Films.Add(film);
            film.SetProcess(true);
            // drawn with the tooltip it is in: over its box, under its close button and under the tooltips on top of it
            RenderingServer.CanvasItemSetParent(film.GetCanvasItem(), d.Root);
        }
        film.Position = new Vector2((float)p.X, (float)p.Y);
        film.Size = new Vector2((float)p.W, (float)p.H);
        film.Play(assets.Packs, p.Text, loop: true);
    }

    /// <summary>The tooltip's films from this number on are let go, with their textures; their players wait for the next ones.</summary>
    void StopFilms(Drawn d, int from)
    {
        for (int i = d.Films.Count - 1; i >= from; i--)
        {
            var film = d.Films[i];
            film.Stop();
            film.SetProcess(false);
            d.Films.RemoveAt(i);
            idleFilms.Add(film);
        }
    }

    /// <summary>The players of the films on the screen, for the checks.</summary>
    internal IEnumerable<VideoPlayerNode> Films => drawn.SelectMany(d => d.Films);

    void FreeAll()
    {
        tips.Changed -= Reconcile;
        foreach (var d in drawn.Concat(free))
        {
            Empty(d);
            d.Body.Free();
            d.Shine.Free();
            d.Glow.Free();
            d.CloseButton.Free();
            RenderingServer.FreeRid(d.Root);
        }
        drawn.Clear();
        free.Clear();
        add?.Dispose();
        add = null;
    }

    /// <summary>Runs only while a tooltip waits for the picture a player made, or a gauge's glow plays (one second).</summary>
    public override void _Process(double delta)
    {
        bool late = false, glows = false;
        foreach (var d in drawn)
        {
            late |= d.Late != null;
            if (!d.Glows) continue;
            d.GlowTime += delta;
            DrawGlow(d);
            glows |= d.Glows;
        }
        if (!late)
        {
            SetProcess(glows);
            return;
        }
        if ((untilPoll -= delta) > 0) return;
        untilPoll = DownloadPoll;
        bool came = false;
        foreach (var d in drawn)
            if (d.Late != null && view.ResolveImage(d.Late) != null) { d.Layout = null; came = true; }
        if (came) Reconcile();
    }

    // ---- the pieces ----

    void Draw(Drawn d, TipPiece p)
    {
        var l = d.Body;
        var at = new Vector2((float)p.X, (float)p.Y);
        switch (p.Kind)
        {
            case TipKind.Part when p.Symbol == ItemTooltipLayout.Swatch && p.Child == "color": DrawSwatch(l, p, at); break;
            case TipKind.Part:
            {
                var place = p.ScaleX == 1 && p.ScaleY == 1 ? Transform2D.Identity : new Transform2D(new Vector2((float)p.ScaleX, 0), new Vector2(0, (float)p.ScaleY), Vector2.Zero);
                Put(l, p.Child == null ? pics.Get(p.Symbol, p.Frame, place) : pics.Part(p.Symbol, PartKey(p.Child), Keep(p.Child), p.Frame, place, p.Within), at, Colors.White);
                break;
            }
            case TipKind.Box:
            {
                string symbol = string.IsNullOrEmpty(p.Child) ? p.Symbol : p.Symbol + "/" + p.Child;
                Put(l, p.Child == "" ? pics.Stretch(symbol, (float)p.W, (float)p.H, Unnamed, Keep("")) : pics.Stretch(symbol, (float)p.W, (float)p.H), at, Colors.White);
                break;
            }
            case TipKind.Text: DrawText(l, p, at); break;
            case TipKind.Image when p.OwnSize && As3View.PackImage(p.Text) is { } entry:
                DrawPreview(d, p, at, entry);
                break;
            case TipKind.Image:
                if (view.ResolveImage(p.Text) is { } tex) DrawPicture(l, p, at, tex);
                else if (p.Text.Contains("custom/", StringComparison.OrdinalIgnoreCase)) d.Late ??= p.Text;
                break;
            case TipKind.Gauge: DrawGauge(d, p, at); break;
            case TipKind.Band:
                if (BandColor((int)p.Value) is { } band) RenderingServer.CanvasItemAddRect(l.Id, new Rect2(at, (float)p.W, (float)p.H), band);
                break;
        }
    }

    static void DrawPicture(DrawLayer l, TipPiece p, Vector2 at, Texture2D tex)
    {
        var size = tex.GetSize();
        var (px, py, pw, ph) = p.PictureRect(size.X, size.Y);
        var place = at + new Vector2((float)(px - p.X), (float)(py - p.Y));
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(place, (float)pw, (float)ph), tex.GetRid());
        l.Pages.Add(tex);
    }

    /// <summary>The picture in the film box: at once when it was shown a short while ago, else as soon as a worker has read and decoded
    /// it. Nothing lies over the box, so a late one is only added.</summary>
    void DrawPreview(Drawn d, TipPiece p, Vector2 at, string entry)
    {
        UiAssets.ImageLoad load = null;
        var known = assets.ImageSoon(entry, tex =>
        {
            d.Pictures.Remove(load);
            if (tex != null) DrawPicture(d.Body, p, at, tex);
        }, out load);
        if (load != null) d.Pictures.Add(load);
        else if (known != null) DrawPicture(d.Body, p, at, known);
    }

    /// <summary>The previews still on their way, for the checks.</summary>
    internal int PicturesWaiting => drawn.Sum(d => d.Pictures.Count);

    static void Put(DrawLayer l, NativePicture pic, Vector2 at, Color tint)
    {
        pic.Draw(l.Id, at, tint);
        foreach (var q in pic.Quads) if (q.Tex != null && !l.Pages.Contains(q.Tex)) l.Pages.Add(q.Tex);
    }

    static Color? BandColor(int index) => index switch
    {
        1 => Color8(82, 17, 67), 2 => Color8(9, 67, 84), 3 => Color8(39, 8, 78), >= 4 and <= 7 => Color8(6, 8, 8), _ => null,
    };

    static Color Color8(byte r, byte g, byte b) => Godot.Color.Color8(r, g, b);

    static Color Rgb(uint c) => Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    /// <summary>The two halves of a dye's colour.</summary>
    void DrawSwatch(DrawLayer l, TipPiece p, Vector2 at)
    {
        // the palette's colours carry their alpha
        static Color Argb(uint c) => Rgb(c) with { A = (c >> 24) / 255f };
        if (pics.TransformOf(p.Symbol, p.Child) is not { } xf) return;
        uint first = p.Color ?? 0xffffffff;
        Put(l, pics.Part(Color, "m_colorBG", Keep("m_colorBG"), 0, xf), at, Argb(first));
        Put(l, pics.Part(Color, "m_colorBG2", Keep("m_colorBG2"), 0, xf), at, Argb((uint)p.Value));
    }

    void DrawGauge(Drawn d, TipPiece p, Vector2 at)
    {
        const string G = ItemTooltipLayout.Gauge;
        var l = d.Body;
        if (p.Child == "m_effect" && pics.PlaceOf(G, p.Child) is { } glow) d.GlowAt = at + glow;
        Put(l, pics.Part(G, Unnamed, Keep(""), 0, Transform2D.Identity), at, Colors.White);
        if (pics.PlaceOf(G, "m_gauge") is not { } inner) return;
        var on = at + inner;
        var field = FieldOf(GaugeFill, "m_bgText", 0);
        if (field != null) Line(l.Id, l, field, p.Text, on, Colors.White);
        // the mask lies in the file as wide as an empty gauge; a full one is as wide as the picture it uncovers
        if (pics.BoundsOf(GaugeFill, "m_mask") is not { } mask || pics.BoundsOf(GaugeFill, "m_slideBg") is not { } full) return;
        var part = new Rect2(on + mask.Position, (float)(full.Size.X * Math.Clamp(p.Value, 0, 100) / 100), mask.Size.Y);
        if (part.Size.X <= 0) return;
        var cut = l.Cut(part);
        var slide = pics.Part(GaugeFill, "m_slideBg", Keep("m_slideBg"), 0, Transform2D.Identity);
        slide.Draw(cut, on);
        foreach (var q in slide.Quads) if (q.Tex != null) l.Pages.Add(q.Tex);
        if (FieldOf(GaugeFill, "m_mainText", 0) is { } over) Line(cut, l, over, p.Text, on, over.Style.Color);
    }

    /// <summary>The glow and the sparks over a pet's evolution gauge: they play once when the tooltip appears.</summary>
    void DrawGlow(Drawn d)
    {
        d.Glow.Clear();
        if (d.GlowTime < 0 || d.GlowAt is not { } at) return;
        int frame = (int)(d.GlowTime * pics.Fps(GaugeGlow));
        if (frame >= pics.Timeline(GaugeGlow).Frames) { d.GlowTime = -1; return; }
        var pic = pics.Get(GaugeGlow, frame, Transform2D.Identity, Math.Max(0, frame - SparksFrom));
        pic.Draw(d.Glow.Id, at, Colors.White, true);
        foreach (var q in pic.Quads) if (q.Tex != null && !d.Glow.Pages.Contains(q.Tex)) d.Glow.Pages.Add(q.Tex);
    }

    void Line(Rid ci, DrawLayer l, PictureText t, string s, Vector2 at, Color color)
    {
        var style = StyleOf(t);
        text.Draw(ci, style, text.Rich(style, s ?? "", t.Rect.Size.X, box), new Rect2(t.Rect.Position + at, t.Rect.Size), t.Start, color, l.Pages);
    }

    void DrawText(DrawLayer l, TipPiece p, Vector2 at)
    {
        if (string.IsNullOrEmpty(p.Text) || FieldOf(p.Symbol, p.Child, p.Frame) is not { } t) return;
        var style = StyleOf(t, p.Wrap);
        var field = new Rect2(at, (float)p.W, (float)p.H);
        var color = p.Color is { } c ? Rgb(c) : style.Color;
        if (p.ScaleX != 1 || p.ScaleY != 1)
        {
            text.Draw(l.Id, style, p.Text, field, t.Start, new Vector2((float)p.ScaleX, (float)p.ScaleY), color, l.Pages);
            return;
        }
        var block = text.Rich(style, p.Text, field.Size.X, box);
        // a field whose text shrinks to fit (TextFieldEx.setTextAutoSize), or one line made larger by the text size option
        var room = field.Size - new Vector2(4, 4);
        float shrink = 1, lower = 0;
        bool grown = !p.Shrink && TextSizePolicy.ShouldAutoShrink(style.Grown, style.Multiline, style.Wrap, false, false, block.Count);
        if (p.Shrink || grown)
            shrink = (float)AsTextField.TextAutoSizeScale("shrink", block.Width, block.Height, room.X, room.Y, block.LineHeight);
        if (grown) shrink = Math.Clamp(shrink, 1 / style.Grown, 1);
        // a single-line field that shrinks its text centres it (AsTextField.FirstLineTop)
        if (p.Centred ?? (p.Shrink && !style.Multiline)) lower = Math.Max(0, (room.Y - (shrink == 1 ? MathF.Floor(block.Height + 1e-4f) : MathF.Floor(block.Height * shrink * 20 + 1e-4f) / 20)) / 2);
        HorizontalAlignment? align = p.Align switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => null };
        var over = block.Height * shrink > field.Size.Y - 3 || !style.Wrap && block.Width * shrink > field.Size.X - 3;
        text.Draw(over ? l.Cut(TextPainter.TextRect(field, Vector2.One)) : l.Id, style, block, field, t.Start, color, l.Pages, align, shrink, lower);
    }

    void PlaceShine(Drawn d, TipPiece p)
    {
        if (d.Shine.Pages.Count == 0) pics.Sweep(p.Symbol + "/" + p.Child, added: true).Draw(d.Shine);      // once: it is the same for every item
        RenderingServer.CanvasItemSetTransform(d.Shine.Id, new Transform2D(0, new Vector2((float)p.X, (float)p.Y)));
    }

    void DrawClose(Drawn d)
    {
        d.Close = d.Tip.Close;
        d.CloseButton.Clear();
        var b = tips.CloseBox;
        Put(d.CloseButton, pics.Get(Close, pics.FrameOf(Close, d.Close switch { 1 => "over", 2 => "down", _ => "up" })), new Vector2((float)b.X, (float)b.Y), Colors.White);
    }

    // ---- the parts the layout asks for ----

    const string Unnamed = "*", PcBang = "export_icon_pcbang";

    static string PartKey(string child) => child == "" ? Unnamed : child;

    Func<string, string, bool> Keep(string child)
    {
        if (keeps.TryGetValue(child, out var k)) return k;
        return keeps[child] = child == "" ? (n, c) => n == null && c != PcBang : (n, c) => n == child || n == null && c == child;
    }

    PictureText FieldOf(string symbol, string child, int frame)
    {
        fields.TryGetValue(symbol, out var first);
        for (var f = first; f != null; f = f.Next) if (f.Frame == frame && f.Child == child) return f.Text;
        var pic = child == null ? pics.Get(symbol, frame) : pics.Part(symbol, PartKey(child), Keep(child), frame, Transform2D.Identity);
        if (pic.Texts.Count == 0) pics.Fail($"no text {symbol}/{child}");
        return (fields[symbol] = new Field(child, frame, pic.Texts.Count > 0 ? pic.Texts[0] : null, first)).Text;
    }

    PaintStyle StyleOf(PictureText t, bool wrap = false)
    {
        var own = t.Style;
        if (wrap && !own.Wrap && !wrapped.TryGetValue(own, out own)) own = wrapped[t.Style] = t.Style.Wrapped();
        if (textPercent <= TextSizePolicy.DefaultPercent) return own;
        if (grown.TryGetValue(own, out var s)) return s;
        s = own;
        var size = t.Rect.Size / t.Scale;
        float k = TextSizePolicy.ComputeScale(textPercent, s.Size, size.X, size.Y, assets.LineRatios(s.FontClass).Height, s.Multiline, s.Wrap, s.Wrap, false,
            t.Name, movie, 1);
        return grown[own] = k > 1.001f ? s.Sized(k) : s;
    }

    TipBox ITooltipParts.Field(string symbol, string child, int frame) =>
        FieldOf(symbol, child, frame) is { } t ? new TipBox(t.Rect.Position.X, t.Rect.Position.Y, t.Rect.Size.X, t.Rect.Size.Y) : default;

    (double X, double Y) ITooltipParts.Place(string symbol, string child) => pics.PlaceOf(symbol, child) is { } p ? (p.X, p.Y) : default;

    string ITooltipParts.Label(string symbol, string child) => FieldOf(symbol, child, 0) is { } t ? assets.Str(t.Initial) : "";

    int ITooltipParts.Frame(string symbol, string label) => pics.FrameOf(symbol, label);

    bool ITooltipParts.Has(string symbol) => pics.Has(symbol);

    string ITooltipParts.Class(string symbol, string child) => pics.ClassOf(symbol, child) ?? "";

    (double W, double H) ITooltipParts.Measure(string symbol, string child, string html, double width, bool wrap)
    {
        if (FieldOf(symbol, child, 0) is not { } t) return default;
        var block = text.Rich(StyleOf(t, wrap), html, (float)width, box);
        return (block.Width, block.Height);
    }
}
