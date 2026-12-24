using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// What the canvases of the natively drawn windows share: one node that owns the window's canvas items (<see cref="DrawLayer"/>),
/// the parts with states and their animations, texts in the movie's own formats, item slots, and when any of it runs. A canvas
/// item is filled again only when the window marks what it shows; nothing runs while nothing changes. The pictures are the
/// player's own movie symbols (<see cref="NativePictures"/>), drawn straight from the atlas pages.
/// </summary>
public abstract partial class NativeWindowCanvas : Node2D, INativeContent
{
    protected const string Up = "export_scroll/upArrow", Down = "export_scroll/downArrow", Thumb = "export_scroll/thumb";
    protected const string SlotOver = "export_slot_over", Efc = "export_dialog_efc", Clock = "export_slot/m_cooldown";
    /// <summary>The frames of a state's animation run at the movies' speed.</summary>
    protected const double Fps = NativeWindowHost.Fps;

    /// <summary>A part with states: the animation of its state runs from the state's label to the frame it rests at.</summary>
    protected sealed class Part
    {
        public DrawLayer Layer;
        public Action<Part> Draw;
        public string Symbol, State;
        public int Index, First, Rest, Frame;
        public double Time;
        public bool Runs;
    }

    readonly NativeWindowHost shell;
    readonly IDrawn drawn;
    readonly string movie;
    readonly NativeWindowArt art;
    readonly TextPainter text;
    readonly List<DrawLayer> layers = new();
    readonly List<Part> running = new();
    readonly Dictionary<PaintStyle, PaintStyle> grown = new();      // the styles at a larger text size option
    protected readonly UiAssets assets;
    protected internal readonly NativePictures pics;
    protected readonly Func<string, Texture2D> image;
    CanvasItemMaterial add;
    int textPercent;
    bool made, closed;
    Action<string> missing;

    /// <summary>The window has been drawn once.</summary>
    protected bool Filled { get; private set; }

    /// <summary><paramref name="missing"/> hears once, after the frame, of a picture the player's UI packs do not have, or of an
    /// exception that ended the drawing (<see cref="Fails"/>); the owner shows the movie's own instead.
    /// <paramref name="host"/> is null for a part of the main display: it lies in a movie's own tree and has no window's stage.</summary>
    protected NativeWindowCanvas(string movie, NativeWindowHost host, IDrawn window, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
    {
        (this.movie, shell, drawn, this.assets, this.art, this.image, this.missing) = (movie, host, window, assets, art, image, missing);
        (pics, text) = (art.Pictures, art.Text);
        art.Script ??= GetScript().AsGodotObject();
        art.Opened();
    }

    // ---- what a window's canvas does itself

    /// <summary>Makes the window's layers and parts, in the order they are drawn.</summary>
    protected abstract void Make();
    /// <summary>Draws again what the window marked.</summary>
    protected abstract void Fill();
    /// <summary>An effect of the window's own runs.</summary>
    protected virtual bool Moves => false;
    protected virtual void Move(double delta) { }
    /// <summary>Draws one of the shown slots, and what it shows (<see cref="DrawSlotLook"/>).</summary>
    protected virtual void DrawSlot(int shown) { }
    protected virtual BagSlotLook ShownLook(int shown) => null;
    /// <summary>The light over the slot under the mouse.</summary>
    protected virtual string SlotLight => SlotOver;
    /// <summary>What an object of the host's display tree shows beside the window and the dragged item.</summary>
    protected virtual Node2D OwnContentOf(AsDisplayObject o) => null;
    /// <summary>The slot whose item is dragged, as it looks.</summary>
    protected virtual BagSlotLook DraggedLook => null;

    // ---- life

    public override void _EnterTree()
    {
        if (made) return;
        made = true;
        try { Start(); }
        catch (Exception e) { Fails(e); }
    }

    void Start()
    {
        add = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        Make();
        drawn.Changed = Wake;
        SetNotifyTransform(true);
        textPercent = Settings.TextSize;
        text.Follow(this);
        drawn.MarkAll();
        Flush();
        Filled = true;
        art.Drawn();
        TellMissing();
    }

    /// <summary>Exceptions end the drawing, not the frame's other work: the canvas hides and never runs again, the log has one
    /// error, and the owner hears of it like of a missing picture.</summary>
    void Fails(Exception e)
    {
        GD.PushError($"{movie}: its native drawing ends: {e}");
        Filled = false;
        if (drawn.Changed == Wake) drawn.Changed = null;
        art.EndReads();
        SetProcess(false);
        Visible = false;
        Tell(e.Message);
    }

    /// <summary>A picture the data lacks was found only when it was drawn: the owner hears of it once, after this frame's work.</summary>
    void TellMissing()
    {
        if (pics.Broken is { } what) Tell(what);
    }

    void Tell(string what)
    {
        if (missing is not { } tell) return;
        missing = null;
        Callable.From(() => tell(what)).CallDeferred();
    }

    public override void _Notification(int what)
    {
        // drawn again by the engine: also when the screen pixels per unit change without the canvas moving
        if (what == NotificationTransformChanged || what == NotificationDraw) { if (Filled && text.Follow(this)) drawn.MarkAll(); }
        else if (what == NotificationVisibilityChanged) { if (Filled && IsVisibleInTree()) Wake(); }
        else if (what == NotificationPredelete) Free_();
    }

    void Free_()
    {
        if (drawn != null && drawn.Changed == Wake) drawn.Changed = null;
        if (!closed) art?.Closed();
        closed = true;
        foreach (var l in layers) l.Free();
        layers.Clear();
        running.Clear();
        add?.Dispose();
        add = null;
    }

    protected void Wake() => SetProcess(true);

    /// <summary>The canvas does not run while nothing changes, so the view tells it.</summary>
    public void TextChanged()
    {
        if (!Filled) return;
        textPercent = Settings.TextSize;
        grown.Clear();
        text.Follow(this);
        drawn.MarkAll();
    }

    public override void _Process(double delta)
    {
        try { Run(delta); }
        catch (Exception e) { Fails(e); }
    }

    void Run(double delta)
    {
        if (Hosted) shell.Advance(delta);
        if (IsVisibleInTree())
        {
            Flush();
            Animate(delta);
            LookForLatePictures(delta);
            TellMissing();
        }
        // a hidden window's animations wait: being shown wakes it
        if (!Hosted && (!IsVisibleInTree() || late == 0 && running.Count == 0 && glowFrame < 0 && !Moves)) SetProcess(false);
    }

    bool Hosted => shell != null && shell.Running;

    void Flush()
    {
        if (!drawn.Dirty) return;
        try { Fill(); }
        finally { TextPainter.End(); }
    }

    // ---- canvas items

    /// <summary>A layer over the ones made before it. One <paramref name="inside"/> another moves, fades and is cut with that.</summary>
    protected DrawLayer NewLayer(bool additive = false, DrawLayer inside = null)
    {
        var l = new DrawLayer(inside?.Id ?? GetCanvasItem(), layers.Count, additive ? add : null);
        layers.Add(l);
        return l;
    }

    /// <summary>A layer that moves, shows and fades with <paramref name="under"/>.</summary>
    protected DrawLayer NewLayer(DrawLayer under, bool additive = false)
    {
        var l = new DrawLayer(under.Id, layers.Count, additive ? add : null);
        layers.Add(l);
        return l;
    }

    protected Part NewPart(string symbol, int index, Action<Part> draw, DrawLayer layer = null) => new() { Layer = layer ?? NewLayer(), Symbol = symbol, Index = index, Draw = draw };

    // ---- states

    /// <summary>Shows a part in a state: the state's animation from its start when the state is new (from its end when the window
    /// is filled the first time), and the part drawn again in any case.</summary>
    protected void Show(Part p, string state)
    {
        if (p.State != state)
        {
            bool first = p.State == null || !Filled;
            p.State = state;
            (p.First, p.Rest) = pics.State(p.Symbol, state);
            p.Frame = first ? p.Rest : p.First;
            p.Time = 0;
            if (p.Frame < p.Rest && !p.Runs) { p.Runs = true; running.Add(p); }
        }
        p.Layer.Clear();
        p.Draw(p);
    }

    protected static void Hide(Part p) { p.Layer.Clear(); p.State = null; p.Rest = p.Frame; }

    void Animate(double delta)
    {
        bool drew = false;
        for (int i = running.Count - 1; i >= 0; i--)
        {
            var p = running[i];
            p.Time += delta;
            int f = Math.Min(p.Rest, p.First + (int)(p.Time * Fps));
            if (f != p.Frame && p.State != null) { p.Frame = f; p.Layer.Clear(); p.Draw(p); drew = true; }
            if (f >= p.Rest || p.State == null) { p.Runs = false; running.RemoveAt(i); }
        }
        if (glowFrame >= 0)
        {
            glowTime += delta;
            int last = pics.Timeline(SlotLight).Frames - 1, f = Math.Min(last, (int)(glowTime * Fps));
            if (f != glowFrame) DrawGlow(f);
            if (f >= last) glowFrame = -1;   // it stays as it is
        }
        Move(delta);
        if (drew) TextPainter.End();
    }

    // ---- pictures and texts

    /// <summary><paramref name="add"/>: the pieces that are added to what is under them, for a layer that adds; else the others.</summary>
    protected internal static void DrawPicture(DrawLayer l, NativePicture p, Vector2 at, bool add = false) => p.Draw(l.Id, at, Colors.White, add);

    /// <summary>A text of a picture's field, in the field's own format; the size grows with the text size option as in the movies.
    /// A caption the movie loses words of, too wide for its field in some languages, is drawn smaller; what still has no room is
    /// cut at the field. <paramref name="whole"/>: a number whose field the movie sizes to it. <paramref name="full"/>: a line the
    /// movie lets run out of its field, which is only cut. Gives the width the line takes, 0 for a text of more lines.</summary>
    protected internal float DrawText(DrawLayer l, PictureText t, string s, Vector2 at, Color? color = null, bool whole = false, bool full = false)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        var style = StyleOf(t);
        var field = new Rect2(t.Rect.Position + at, t.Rect.Size);
        if (!whole && t.Scale == Vector2.One && s.Contains('\n')) { DrawLines(l, t, style, s, field, color ?? style.Color); return 0; }
        if (!whole && !full && !text.Fits(style, s, field, t.Scale) && text.Width(t.Style, s, t.Scale.Y) is var width
            && TextPainter.TextRect(field, t.Scale).Size.X is var room && width > room)
        {
            // the letters of a small size are not in proportion to those of a large one: the second step is what is still missing
            float part = room / width;
            style = t.Style.Sized(Math.Max(part, LeastCaption));
            if (text.Width(style, s, t.Scale.Y) is var small && small > room) style = t.Style.Sized(Math.Max(part * room / small, LeastCaption));
            // the smaller line stays in the middle of the one it would have been
            field.Position += new Vector2(0, (1 - style.Grown) / 2 * assets.LineRatios(style.FontClass).Height * t.Style.Size * t.Scale.Y);
        }
        bool fits = whole || text.Fits(style, s, field, t.Scale);
        text.Draw(fits ? l.Id : l.Cut(TextPainter.TextRect(field, t.Scale)), style, s, field, t.Start, t.Scale, color ?? style.Color, l.Pages);
        float drawn = text.Width(style, s, t.Scale.Y);
        return whole ? drawn : Math.Min(drawn, TextPainter.TextRect(field, t.Scale).Size.X);
    }

    /// <summary><see cref="DrawText"/> for a field that breaks long lines: the words that find no room go to the next line, and only
    /// the lines the field has the height for show.</summary>
    protected void DrawWrapped(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        var style = StyleOf(t);
        if (!style.Wrap || t.Scale != Vector2.One || TextWidth(t, s) <= t.Rect.Size.X - 4) { DrawText(l, t, s, at); return; }
        var block = text.Rich(style, s.Replace("&", "&amp;").Replace("<", "&lt;"), t.Rect.Size.X, static _ => default);
        var field = new Rect2(t.Rect.Position + at, t.Rect.Size);
        var room = TextPainter.TextRect(field, t.Scale);
        room.Size = new Vector2(room.Size.X, Math.Max(1, MathF.Floor(room.Size.Y / block.LineHeight)) * block.LineHeight);
        text.Draw(block.Height < room.Size.Y + block.LineHeight / 2 ? l.Id : l.Cut(room), style, block, field, t.Start, style.Color, l.Pages);
    }

    /// <summary><see cref="DrawText"/>, the letters made smaller when the text is wider than <paramref name="room"/>, but not smaller
    /// than the movies make them (then it is cut at its field); <paramref name="middle"/>: halfway down its field.</summary>
    protected void DrawTextWithin(DrawLayer l, PictureText t, string s, Vector2 at, float room, Color? color = null, bool middle = false)
    {
        var style = StyleOf(t);
        float width = string.IsNullOrEmpty(s) ? 0 : text.WholeWidth(style, s, t.Scale.Y), size = Smaller(style, width, room, t.Scale.Y);
        if (size == 1) { DrawText(l, middle ? Middle(t) : t, s, at, color); return; }
        var field = new Rect2(t.Rect.Position + at, t.Rect.Size);
        var item = width * size <= room + .1f ? l.Id : l.Cut(TextPainter.TextRect(field, t.Scale));
        if (t.Scale == Vector2.One)
        {
            // the line is laid out at its own size and made smaller as a whole, as the movie's text is
            var block = text.Rich(style, s.Replace("&", "&amp;").Replace("<", "&lt;"), OneLine, static _ => default);
            float lower = middle ? Math.Max(0, (t.Rect.Size.Y - 4 - MathF.Floor(block.Height * size * 20 + 1e-4f) / 20) / 2) : 0;
            text.Draw(item, style, block, field, t.Start, color ?? style.Color, l.Pages, null, size, lower);
            return;
        }
        if (middle) t = Middle(t, size);
        text.Draw(item, style.Sized(style.Grown * size), s, new Rect2(t.Rect.Position + at, t.Rect.Size), t.Start, t.Scale, color ?? style.Color, l.Pages);
    }

    /// <summary>How much smaller a line <paramref name="width"/> wide is drawn to fit <paramref name="room"/>, 1 when it does; a line is
    /// not made lower than six pixels (<see cref="AsTextField.TextAutoSizeScale"/>, "shrink").</summary>
    static float Smaller(PaintStyle style, float width, float room, float scale)
    {
        double high = TextMeasure.LineHeight(style.FontClass, style.Size, 0) * scale;
        return (float)AsTextField.TextAutoSizeScale("shrink", width, 0, room, 0, high);
    }

    /// <summary>The width the movies' own layout reads for a text of a field that makes it smaller to fit
    /// <paramref name="room"/> (the field's textWidth), which does not depend on the screen or the text size: for a place that goes
    /// by a text's end.</summary>
    protected static double LaidOut(PictureText t, string s, double room = double.PositiveInfinity)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        double w = TextMeasure.Width(t.Style.FontClass, t.Style.Size, s);
        float size = Smaller(t.Style, (float)w, (float)room, 1);
        return size == 1 ? w : Math.Floor(w * size * 20) / 20;
    }

    const float OneLine = 1e5f;

    /// <summary>The field moved so that its one line, drawn <paramref name="size"/> times as large, stands halfway down it
    /// (TextFieldEx.setVerticalAlign "center").</summary>
    protected PictureText Middle(PictureText t, float size = 1)
    {
        var style = StyleOf(t);
        float room = TextPainter.TextRect(t.Rect, t.Scale).Size.Y - assets.LineRatios(style.FontClass).Height * style.Size * size * t.Scale.Y;
        return room <= 0 ? t : t with { Rect = new Rect2(t.Rect.Position + new Vector2(0, room / 2), t.Rect.Size) };
    }

    /// <summary>An html text laid out in the format of a picture's field, in a room of <paramref name="width"/> (null: its lines are not
    /// broken).</summary>
    protected RichText LayOut(PictureText t, string html, float? width = null) => text.Rich(StyleOf(t), html, width ?? OneLine, static _ => default);

    /// <summary>Draws a laid out text (<see cref="LayOut"/>) in <paramref name="field"/>.</summary>
    protected void DrawText(DrawLayer l, PictureText t, RichText block, Rect2 field)
    {
        var style = StyleOf(t);
        text.Draw(l.Id, style, block, field, t.Start, style.Color, l.Pages);
    }

    /// <summary>The field moved so that its one line stands halfway down the height from <paramref name="top"/> on, that of what it
    /// labels, at any text size.</summary>
    protected PictureText Beside(PictureText t, double top, double height)
    {
        var style = StyleOf(t);
        float line = assets.LineRatios(style.FontClass).Height * style.Size * t.Scale.Y, rim = TextPainter.TextRect(t.Rect, t.Scale).Position.Y - t.Rect.Position.Y;
        return t with { Rect = new Rect2(new Vector2(t.Rect.Position.X, (float)(top + height / 2) - line / 2 - rim), t.Rect.Size) };
    }

    /// <summary>A text with markup in a picture's field.</summary>
    protected void DrawRich(DrawLayer l, PictureText t, string html, Vector2 at, Color? color = null)
    {
        if (string.IsNullOrEmpty(html)) return;
        var style = StyleOf(t);
        text.Draw(l.Id, style, text.Rich(style, html, t.Rect.Size.X, static _ => default), new Rect2(t.Rect.Position + at, t.Rect.Size), t.Start, color ?? style.Color, l.Pages);
    }

    /// <summary>A text with markup laid out in a field as wide as the picture's, for its height and its links; it is drawn with
    /// <see cref="DrawBlock"/>.</summary>
    protected internal RichText BlockOf(PictureText t, string html) => text.Rich(StyleOf(t), html, t.Rect.Size.X, inline ??= im => TextNode.BoxOf(assets, pics.MovieOf(im.Src), movie, im));
    Func<HtmlImage, TextNode.ImageBox> inline;

    /// <param name="top">Where the layer's top is on the screen, for the rows its underlines take.</param>
    /// <param name="size">How much of its size the text is drawn at, in the middle of the height it would have.</param>
    protected internal void DrawBlock(DrawLayer l, PictureText t, RichText block, Vector2 at, float top = 0, float size = 1)
    {
        var style = StyleOf(t);
        text.Draw(l.Id, style, block, new Rect2(t.Rect.Position + at, t.Rect.Size), t.Start, style.Color, l.Pages, null, size, (1 - size) / 2 * block.Height, top);
    }

    /// <summary>A text with markup as a picture's field lays it out at the text size of now. <paramref name="image"/> gives an IMG tag's picture.</summary>
    protected RichText Laid(PictureText t, string html, Func<HtmlImage, TextNode.ImageBox> image) => text.Rich(StyleOf(t), html, t.Rect.Size.X, image);

    /// <summary>A laid out text in its field, made smaller as a whole when it is wider or higher than that.</summary>
    protected void DrawLaid(DrawLayer l, PictureText t, RichText block, Vector2 at, bool shrink = false)
    {
        var style = StyleOf(t);
        var room = TextPainter.TextRect(t.Rect, Vector2.One).Size;
        float size = shrink && block.Width > 0 ? Math.Min(1, Math.Min(room.X / block.Width, room.Y / block.Height)) : 1;
        text.Draw(l.Id, style, block, new Rect2(t.Rect.Position + at, t.Rect.Size), t.Start, style.Color, l.Pages, null, size);
    }

    /// <summary>The width the movie's field says its text has, for what the movie places behind a text. It is measured finer than
    /// the drawn glyphs' pixels (<see cref="TextWidth"/>), up to half a pixel apart from them.</summary>
    protected double FieldWidth(PictureText t, string s)
    {
        var style = StyleOf(t);
        return TextMeasure.Width(style.FontClass, style.Size * t.Scale.Y, s);
    }

    /// <summary>The width a text takes in a picture's field at the text size of now.</summary>
    protected internal float TextWidth(PictureText t, string s) => string.IsNullOrEmpty(s) ? 0 : text.Width(StyleOf(t), s, t.Scale.Y);

    /// <summary>The width a movie reads of a text in such a field, which it sizes boxes by. It is measured apart from how the
    /// letters are drawn at the size of now (<see cref="TextWidth"/>), so it is a little more or less.</summary>
    protected double MovieWidth(PictureText t, string s)
    {
        var style = StyleOf(t);
        return Ms2.Avm2.Flash.TextMeasure.Width(style.FontClass, style.Size * t.Scale.Y, s);
    }

    /// <summary>A slot whose item takes no part of its own (the second slot of an item worn in two) keeps its colours at this
    /// brightness; measured against the original window.</summary>
    const float DarkLevel = 0.35f;

    /// <summary>Whether a layer shows its pictures darkened, and how much of them shows.</summary>
    protected static void SetDark(DrawLayer l, bool dark) =>
        RenderingServer.CanvasItemSetModulate(l.Id, dark ? new Color(DarkLevel, DarkLevel, DarkLevel) : Colors.White);

    /// <summary>The text size option asks for larger texts than the movie's.</summary>
    protected bool LargeText => textPercent > TextSizePolicy.DefaultPercent;

    /// <summary>The least part of the movie's size a caption is drawn at so that none of it is lost.</summary>
    const float LeastCaption = 0.6f;

    // a caption with line breaks of its own
    void DrawLines(DrawLayer l, PictureText t, PaintStyle style, string s, Rect2 field, Color color)
    {
        var room = TextPainter.TextRect(field, Vector2.One);
        var block = text.Rich(style, s.Replace("&", "&amp;").Replace("<", "&lt;"), field.Size.X, null);
        float fits = Math.Min(1, Math.Min(room.Size.X / block.Width, room.Size.Y / block.Height)), size = Math.Max(fits, LeastCaption / style.Grown);
        text.Draw(size <= fits ? l.Id : l.Cut(room), style, block, field, t.Start, color, l.Pages, null, size);
    }

    protected PaintStyle StyleOf(PictureText t)
    {
        if (!LargeText) return t.Style;
        if (grown.TryGetValue(t.Style, out var s)) return s;
        s = t.Style;
        var size = t.Rect.Size / t.Scale;
        float k = TextSizePolicy.ComputeScale(textPercent, s.Size, size.X, size.Y, assets.LineRatios(s.FontClass).Height, s.Multiline, false, false, false,
            t.Name, movie, 1);
        return grown[t.Style] = k > 1.001f ? s.Sized(k) : s;
    }

    protected static NativePicture Only(NativePictures pics, string symbol, string child) => pics.Part(symbol, child, (n, _) => n == child, 0, Transform2D.Identity);

    /// <summary>Asks for the frame each state of a part rests at (<see cref="NativeWindowArt.Start"/>).</summary>
    protected static void Rests(NativePictures pics, string symbol, Action<int> get = null)
    {
        var labels = pics.Timeline(symbol).Labels;
        if (labels.Count == 0) { if (get != null) get(0); else pics.Get(symbol, 0); return; }
        foreach (var label in labels.Keys)
        {
            int frame = pics.State(symbol, label).End;
            if (get != null) get(frame); else pics.Get(symbol, frame);
        }
    }

    /// <summary>Where most windows have the light; the others say how low theirs is.</summary>
    protected const float TitleLightY = 12;
    static Transform2D EfcPlace(float y) => new(0, new Vector2(5, y));
    protected static void AskTitleLight(NativePictures pics, float y = TitleLightY)
    {
        for (int f = pics.Timeline(Efc).Frames - 1; f >= 0; f--) pics.Get(Efc, f, EfcPlace(y));
    }

    /// <summary>The light that runs along the title bar. It is the rendering server's own flip book, so it costs no frame here.</summary>
    protected void DrawTitleLight(DrawLayer still, DrawLayer sweep, float y = TitleLightY)
    {
        int frames = pics.Timeline(Efc).Frames;
        Rect2? cut = null;
        DrawPicture(still, pics.Get(Efc, 0, EfcPlace(y)), Vector2.Zero);
        for (int f = 0; f < frames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(sweep.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            var pic = pics.Get(Efc, f, EfcPlace(y));
            pic.Draw(sweep.Id, Vector2.Zero, Colors.White, true);
            if (pic.Cut is { } c) cut = c;
        }
        // the light is a turned strip under a mask, which only the canvas item itself can cut
        RenderingServer.CanvasItemSetCustomRect(sweep.Id, cut != null, cut ?? default);
        RenderingServer.CanvasItemSetClip(sweep.Id, cut != null);
    }

    // ---- item slots

    static readonly Color DraggedMul = new(0.5f, 0.5f, 0.5f);

    /// <summary>Draws what a slot shows, in the slot's own 60 x 60 pixels.</summary>
    protected void DrawSlotLook(DrawLayer l, int shown, BagSlotLook look, bool dragged) => DrawSlotLook(l, l, l, shown, look, dragged);

    /// <summary>The same with the icon alone in a layer of its own, for a slot whose icon moves between what is under and over it.</summary>
    protected void DrawSlotLook(DrawLayer under, DrawLayer l, DrawLayer over, int shown, BagSlotLook look, bool dragged)
    {
        l.Clear();
        if (under != l) under.Clear();
        if (over != l) over.Clear();
        late &= ~(1UL << shown);
        if (look.Empty) return;
        foreach (var layer in look.Under) DrawSlotLayer(under, layer);
        var icon = image(look.Icon);
        if (icon == null && IsDownload(look.Icon)) late |= 1UL << shown;
        if (icon != null)
        {
            l.Pages.Add(icon);
            RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2((float)look.IconAt, (float)look.IconAt, (float)look.IconSize, (float)look.IconSize), icon.GetRid(), false, dragged ? DraggedMul : Colors.White);
        }
        foreach (var layer in look.Over) if (icon != null || !layer.NeedsIcon) DrawSlotLayer(over, layer);
    }

    // slots whose picture is a player's own design that is still on its way from the server
    ulong late;
    double lateTime;
    const double LateStep = 0.5;
    protected static bool IsDownload(string path) => path != null && path.Contains("custom/", StringComparison.OrdinalIgnoreCase);

    void LookForLatePictures(double delta)
    {
        if (late == 0 || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        for (int i = 0; i < 64; i++)
            if ((late & 1UL << i) != 0 && image(ShownLook(i)?.Icon) != null) DrawSlot(i);
        TextPainter.End();
    }

    void DrawSlotLayer(DrawLayer l, in BagSlotLayer layer)
    {
        var at = new Vector2((float)layer.X, (float)layer.Y);
        var pic = pics.Get(layer.Symbol, 0, layer.ScaleX == 1 ? Transform2D.Identity : new Transform2D(new Vector2((float)layer.ScaleX, 0), new Vector2(0, 1), Vector2.Zero));
        DrawPicture(l, pic, at);
        if (layer.Text == null) return;
        // the number keeps its own size and place while its plate is stretched
        var own = pics.Get(layer.Symbol, 0);
        if (own.Texts.Count > 0) DrawText(l, own.Texts[0], layer.Text, at + new Vector2((float)layer.TextX - (layer.TextX == 0 ? 0 : 2), 0), whole: true);
    }

    /// <summary>The cooldown over a slot at <paramref name="at"/>: the disc and the time left.</summary>
    protected void DrawClock(DrawLayer clocks, Vector2 at, BagSlotLook look, float remain, float total)
    {
        var disc = pics.Get(Clock, 1);   // its first frame is empty
        if (disc.Quads.Count > 0) DrawWipe(clocks, disc.Quads[0], at, BagWindow.CooldownStep(remain, total));
        if (disc.Texts.Count > 0) DrawText(clocks, disc.Texts[0], look.CooldownText(remain), at, whole: true);
    }

    readonly Vector2[] wipe = new Vector2[6], wipeAt = new Vector2[6], wipeUv = new Vector2[6];
    readonly Color[] wipeColor = new Color[1];

    /// <summary>The dark disc over a cooling slot, open clockwise from the top by the steps that passed. The movie turns two half
    /// discs behind masks; here each half is the part of its picture that is left.</summary>
    void DrawWipe(DrawLayer clocks, in PictureQuad half, Vector2 at, int step) =>
        DrawDisc(clocks, half, at, step * MathF.Tau / BagWindow.CooldownSteps, MathF.Tau);

    static readonly Vector2 IconDisc = new(60, 60);

    /// <summary>The part of the dark disc between two angles, clockwise from the top; <paramref name="half"/> is its left half.</summary>
    protected void DrawDisc(DrawLayer l, in PictureQuad half, Vector2 at, float from, float to) => DrawDisc(l, half, IconDisc, false, at, from, to);

    /// <summary>The same of a disc or gauge of another size, from the picture of its left or its right half.</summary>
    protected void DrawDisc(DrawLayer l, in PictureQuad half, Vector2 size, bool rightHalf, Vector2 at, float from, float to)
    {
        if (from < MathF.PI) Sector(l, half, size, rightHalf, at, from, MathF.Min(to, MathF.PI), true);
        if (to > MathF.PI) Sector(l, half, size, rightHalf, at, MathF.Max(from, MathF.PI), to, false);
    }

    void Sector(DrawLayer clocks, in PictureQuad half, Vector2 size, bool rightHalf, Vector2 at, float a, float b, bool right)
    {
        if (b - a < 0.001f) return;
        int n = 0;
        var middle = size / 2;
        float first = MathF.Atan2(middle.X, middle.Y);                          // the angle of the upper right corner
        wipe[n++] = Vector2.Zero;
        wipe[n++] = Edge(a, middle);
        for (int k = 0; k < 4; k++)
        {
            float corner = (k + 1) / 2 * MathF.PI + (k % 2 == 0 ? first : -first);
            if (corner > a + 0.001f && corner < b - 0.001f) wipe[n++] = Edge(corner, middle);
        }
        wipe[n++] = Edge(b, middle);
        var page = half.Tex.GetSize();
        for (int k = 0; k < n; k++)
        {
            var q = wipe[k] + middle;
            wipeAt[k] = at + q;
            if (right != rightHalf) q = size - q;                               // the other half is the picture turned over
            if (rightHalf) q.X -= middle.X;
            wipeUv[k] = (half.Src.Position + q * half.Src.Size / new Vector2(middle.X, size.Y)) / page;
        }
        clocks.Pages.Add(half.Tex);
        wipeColor[0] = half.Mul;
        RenderingServer.CanvasItemAddPolygon(clocks.Id, wipeAt.AsSpan(0, n), wipeColor, wipeUv.AsSpan(0, n), half.Tex.GetRid());
    }

    static Vector2 Edge(float angle, Vector2 middle)
    {
        var d = new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
        return d * MathF.Min(middle.X / MathF.Max(MathF.Abs(d.X), 1e-6f), middle.Y / MathF.Max(MathF.Abs(d.Y), 1e-6f));
    }

    // ---- the light of the slot under the mouse

    DrawLayer glow, glowAdd;
    int glowSlot = -1, glowFrame = -1;
    double glowTime;
    Vector2 glowAt;

    protected void MakeGlow(DrawLayer under = null) { glow = NewLayer(false, under); glowAdd = NewLayer(true, under); }

    /// <summary>The slot under the mouse (-1 none), its place and its size: its light starts when it is another one.</summary>
    protected void GlowOn(int slot, Vector2 at, float size = 1)
    {
        if (slot == glowSlot) return;
        var sized = new Transform2D(new Vector2(size, 0), new Vector2(0, size), at * (1 - size));
        RenderingServer.CanvasItemSetTransform(glow.Id, sized);
        RenderingServer.CanvasItemSetTransform(glowAdd.Id, sized);
        glowSlot = slot;
        glowAt = at;
        glow.Clear(); glowAdd.Clear();
        glowFrame = -1;
        if (slot >= 0) { glowTime = 0; DrawGlow(0); }
    }

    void DrawGlow(int f)
    {
        glowFrame = f;
        glow.Clear(); glowAdd.Clear();
        var pic = pics.Get(SlotLight, f);
        pic.Draw(glow.Id, glowAt, Colors.White);
        pic.Draw(glowAdd.Id, glowAt, Colors.White, true);
    }

    // ---- what the display tree asks for

    /// <summary>The node that shows an object of the host's display tree, null when it is not one of the window's own.</summary>
    public Node2D ContentOf(AsDisplayObject o)
    {
        if (shell == null) return null;
        if (ReferenceEquals(o, shell.Entity)) return this;
        if (ReferenceEquals(o, shell.DragSprite) && DraggedLook is { Icon: { } path } look && image(path) is { } icon)
            return new Sprite2D { Texture = icon, Centered = false, Scale = new Vector2((float)look.IconSize, (float)look.IconSize) / icon.GetSize() };
        return OwnContentOf(o);
    }

    /// <summary>The window's panel and title bar: their pictures are this canvas's.</summary>
    public virtual bool ForMouseOnly(AsDisplayObject o) => shell != null && o is AsSprite && !ReferenceEquals(o, shell.Entity) && !ReferenceEquals(o, shell.DragSprite);

    /// <summary>What of the window's pictures could not be drawn as the movie draws it (for the picture check).</summary>
    public IEnumerable<string> Missing => pics.Missing;
}
