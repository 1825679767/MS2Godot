using System.Text.Json.Nodes;
using Godot;
using Ms2.Ui;

namespace Ms2Godot.Ui.Native;

/// <summary>A movie text field's format, read once from its definition and filters.</summary>
public sealed class PaintStyle
{
    public readonly string FontClass;
    public readonly float Size;
    public readonly Color Color;
    public readonly HorizontalAlignment Align;
    /// <summary>The drop shadow or glow the field shows: its colour, blur, strength and offset in field units.</summary>
    public readonly bool Shadow;
    public readonly Color ShadowColor;
    public readonly float Blur, Strength;
    public readonly Vector2 ShadowOffset;
    /// <summary>How much larger than the movie's the text size option made it. A larger text that is wider than its field is
    /// drawn smaller again, at the least at the movie's size.</summary>
    public readonly float Grown = 1;
    /// <summary>The extra space between lines the field's format sets, null for the font's own; and whether long lines break.</summary>
    public readonly float? Leading;
    public readonly bool Multiline, Wrap;
    /// <summary>A field the player types in; the text size option has a rule of its own for these.</summary>
    public bool Input { get; private init; }
    PaintStyle input, wrapped, unbroken;

    public PaintStyle(JsonNode def, JsonNode filters)
    {
        Leading = def?["leading"] is { } lead ? UiBuilder.F(lead, 0) : null;
        Multiline = (bool)(def?["multiline"] ?? true);
        Wrap = (bool)(def?["wordWrap"] ?? false);
        FontClass = (string)def?["fontClass"];
        Size = UiBuilder.F(def?["size"], 12);
        Color = UiBuilder.ParseColor((string)def?["color"], Colors.White);
        Align = (string)def?["align"] switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        JsonNode shadow = null;      // the filter TextNode.ApplyFilters picks
        foreach (var f in filters as JsonArray ?? new JsonArray())
        {
            if ((string)f["type"] is not ("glow" or "dropShadow")) continue;
            if (shadow == null || UiBuilder.ParseColor((string)shadow["color"], Colors.Transparent).A == 0 || UiBuilder.F(shadow["distance"], 0) == 0) shadow = f;
        }
        if (shadow == null) return;
        Shadow = true;
        ShadowColor = UiBuilder.ParseColor((string)shadow["color"], Colors.Black);
        Blur = UiBuilder.F(shadow["blurX"], 0);
        Strength = UiBuilder.F(shadow["strength"], 1);
        float angle = UiBuilder.F(shadow["angle"], 0);
        ShadowOffset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * UiBuilder.F(shadow["distance"], 0);
    }

    PaintStyle(PaintStyle from, Color color, float grown, bool? wrap = null, float? own = null)
    {
        float size = own ?? from.Size / from.Grown * grown;
        Grown = grown;
        (FontClass, Size, Align, Shadow, ShadowColor, Blur, Strength, ShadowOffset) =
            (from.FontClass, size, from.Align, from.Shadow, from.ShadowColor, from.Blur, from.Strength, from.ShadowOffset);
        (Leading, Multiline, Wrap, Input) = (from.Leading, from.Multiline, wrap ?? from.Wrap, from.Input);
        Color = color;
    }

    PaintStyle(PaintStyle from, float factor, bool shadow, Color shadowColor, float blur, float strength, Vector2 offset)
    {
        (FontClass, Size, Color, Align, Grown) = (from.FontClass, from.Size * factor, from.Color, from.Align, from.Grown);
        (Shadow, ShadowColor, Blur, Strength, ShadowOffset) = (shadow, shadowColor, blur, strength, offset);
        (Leading, Multiline, Wrap) = (from.Leading * factor, from.Multiline, from.Wrap);
    }

    /// <summary>The style drawn <paramref name="factor"/> times as large, its shadow with it: text for a finger's window stays
    /// sharp, because the glyphs are read at that size.</summary>
    public PaintStyle Scaled(float factor) =>
        new(this, factor, Shadow, ShadowColor, Blur * factor, Strength, ShadowOffset * factor);
    /// <summary>The style with an even outline <paramref name="width"/> wide instead of its shadow, for text without a ground.</summary>
    public PaintStyle Outlined(Color color, float width) => new(this, 1, true, color, 2 * width + 1, 10, Vector2.Zero);

    public PaintStyle With(Color color) => new(this, color, Grown);
    /// <summary>The style with its text <paramref name="grown"/> times as large as the movie's.</summary>
    public PaintStyle Sized(float grown) => new(this, Color, grown, Wrap);
    /// <summary>The style of a field the window lets the player type in, whatever the layout calls it.</summary>
    public PaintStyle AsInput() => Input ? this : input ??= new(this, Color, Grown) { Input = true };
    /// <summary>The style with another size of its own: a text the movie sets to a size its field does not have.</summary>
    public PaintStyle OfSize(float size) => new(this, Color, 1, Wrap, size);
    /// <summary>The style with long lines broken at the field's width.</summary>
    public PaintStyle Wrapped() => Wrap ? this : wrapped ??= new(this, Color, Grown, true);
    /// <summary>The style with no line broken.</summary>
    public PaintStyle Unbroken() => Wrap ? unbroken ??= new(this, Color, Grown, false) : this;
}

/// <summary>
/// Draws the texts of a window into canvas items, without a node per text: plain lines here, html blocks in RichText.cs. The sizes, the raster ramp, the
/// baseline and the shadow are the ones <see cref="TextNode"/> gives the same field, so the two look alike.
/// </summary>
public sealed partial class TextPainter
{
    /// <summary>A field's text starts 2 pixels inside its box on each side (the Flash text field's gutter).</summary>
    internal const float Gutter = 2;
    /// <summary>Shaped lines kept: a window's texts, counts and running seconds fit several times over.</summary>
    const int MaxRuns = 512;

    sealed class Run
    {
        public ShapedGlyphs.Glyph[] Glyphs;
        public float Width, Baseline;     // the baseline under the top of the engine's line
        public float Lower;               // how much lower the line stands for the glyphs it has from another face of the chain
        public float Half;                // the half pixel the engine's label rounds away with a glyph's or a hard shadow's place, not before it
        public bool Shadowed;     // its shadow glyphs were put in the font atlas together
    }

    readonly UiAssets assets;
    // the lines of one font at one raster size; a window has a handful of these
    sealed class Lines
    {
        public string FontClass;
        public int Ramp;
        public readonly Dictionary<string, Run> Runs = new();
    }
    readonly List<Lines> fonts = new();
    int kept, fontRevision = Settings.UiFontRevision;

    public TextPainter(UiAssets assets) { this.assets = assets; }

    /// <summary>Screen pixels per window unit. A change of it asks for every text again.</summary>
    public float Scale => screen * Zoom;
    float screen = 1;

    /// <summary>How much larger the canvas item that is filled now is drawn than the window's own: its texts are shaped for that size.
    /// Set back to 1 after it.</summary>
    public float Zoom = 1;

    /// <summary>Glyph raster pixels per screen unit: a label gets it from the engine while it is drawn, a canvas filled outside
    /// of that gives it with every glyph.</summary>
    public float Oversampling { get; private set; } = 1;
    /// <summary>Screen pixels per unit.</summary>
    public float Unit => screen;

    /// <summary>Takes the scale and the viewport's font oversampling <paramref name="on"/> is drawn with. True when one of them
    /// changed: the texts drawn so far are to be drawn again.</summary>
    public bool Follow(CanvasItem on)
    {
        float scale = ScaleOf(on), over = on.IsInsideTree() ? on.GetViewport().GetOversampling() : 1;
        if (over <= 0) over = 1;
        if (scale == screen && over == Oversampling) return false;
        (screen, Oversampling) = (scale, over);
        return true;
    }

    static float ScaleOf(CanvasItem on)
    {
        float s = on.IsInsideTree() ? on.GetGlobalTransformWithCanvas().X.Length() : 1;
        return s > 0 ? s : 1;
    }

    void Clear() { fonts.Clear(); kept = 0; blocks.Clear(); blockCount = 0; }

    Run Shape(string text, string fontClass, int ramp, Font font)
    {
        Run run;
        Lines lines = null;
        // another font may have been chosen since, also while no window was open
        if (fontRevision != Settings.UiFontRevision) { fontRevision = Settings.UiFontRevision; Clear(); }
        foreach (var l in fonts) if (l.Ramp == ramp && l.FontClass == fontClass) lines = l;
        if (lines != null && lines.Runs.TryGetValue(text, out run)) return run;
        if (kept >= MaxRuns) { Clear(); lines = null; }
        if (lines == null) fonts.Add(lines = new Lines { FontClass = fontClass, Ramp = ramp });
        run = new Run { Baseline = TextNode.GodotBaseline(font, ramp) };
        using (var line = new TextLine())
        {
            line.AddString(text, font, ramp);
            var ts = TextServerManager.GetPrimaryInterface();
            run.Glyphs = ShapedGlyphs.Read(ts, line.GetRid()).ToArray();
            // glyphs of another face of the chain lower the line
            var (asc, desc) = TextNode.LineHeights(ts, line.GetRid());
            float room = (float)Math.Max(0, font.GetHeight(ramp) - asc - desc) / 2;
            run.Lower = (float)asc + MathF.Floor(room) - run.Baseline;
            run.Half = room - MathF.Floor(room);
        }
        foreach (var g in run.Glyphs) run.Width += g.Advance * g.Repeat;
        kept++;
        return lines.Runs[text] = run;
    }

    /// <summary>
    /// Draws <paramref name="text"/> into the field box <paramref name="field"/> (the canvas item's units), placed with
    /// <paramref name="scale"/>. A placement that is not square stretches the box, not the glyphs, as the client's text
    /// does. <paramref name="start"/> is the box's corner in the field's own units. <paramref name="pages"/> takes the shadow
    /// pages used, which must live as long as the drawing. A text that does not fit (<see cref="Fits"/>) runs out of its box:
    /// the caller gives it a canvas item that cuts it at <see cref="TextRect"/>.
    /// </summary>
    public void Draw(Rid ci, PaintStyle style, string text, Rect2 field, Vector2 start, Vector2 scale, Color color, List<Texture2D> pages)
    {
        if (string.IsNullOrEmpty(text) || scale.X <= 0 || scale.Y <= 0) return;
        float screen = style.Size * scale.Y * Scale;
        int ramp = (int)TextNode.CachedSize(screen, false);
        var font = assets.FontFor(style.FontClass, false, 0, UiAssets.HalfSubpixel(ramp));
        if (font == null) return;
        var run = Shape(text, style.FontClass, ramp, font);
        float k = style.Size * scale.Y / ramp;        // window units per raster pixel
        // the engine puts a label on whole units of its parent, so the movie's text stands off its exact place by that rounding
        float shrink = Shrink(style, WholePixels(run.Width) * k, field, scale);
        k *= shrink;
        float inner = field.Size.X - 2 * Gutter * scale.X, x = field.Position.X + (MathF.Floor(start.X + Gutter + 0.5f) - start.X) * scale.X;
        // one line stands at its exact place, to a twentieth of a unit, as TextNode.ClientLineX places the movie's; a text wider
        // than its field starts inside the left gutter, a centred one too
        float slack = style.Align switch { HorizontalAlignment.Center => (inner - run.Width * k) / 2, HorizontalAlignment.Right => inner - run.Width * k, _ => 0 };
        x += Math.Max(0, MathF.Round(slack / scale.X * 20) / 20 * scale.X);
        float baseline = run.Baseline * k / shrink;
        float top = start.Y + Gutter + assets.AscentRatio(style.FontClass) * style.Size - baseline / scale.Y;
        float y = (MathF.Floor(top + 0.5f) - start.Y) * scale.Y + baseline + run.Lower * k / shrink;
        // a text made smaller again shrinks towards the corner its field's text starts at
        y = field.Position.Y + Gutter * scale.Y + (y - Gutter * scale.Y) * shrink;
        var ts = TextServerManager.GetPrimaryInterface();
        RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D(new Vector2(k, 0), new Vector2(0, k), new Vector2(x, y)));
        if (style.Shadow && style.ShadowColor.A > 0)
        {
            var offset = style.ShadowOffset * (ramp / style.Size);
            if (style.Blur > 0) Soft(ci, run, style, ramp, screen, offset, scale.Y, pages);
            else Face(ts, ci, run, ramp, offset, style.ShadowColor);
        }
        Face(ts, ci, run, ramp, Vector2.Zero, color);
        RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
    }

    /// <summary>The factor a text of <paramref name="width"/> is drawn smaller by, see <see cref="PaintStyle.Grown"/>.</summary>
    internal static float Shrink(PaintStyle style, float width, Rect2 field, Vector2 scale)
    {
        float inner = field.Size.X - 2 * Gutter * scale.X;
        return style.Grown <= 1 || width <= inner ? 1 : Math.Max(inner / width, 1 / style.Grown);
    }

    /// <summary>The part of a field's box its text shows in: the box less its gutters.</summary>
    public static Rect2 TextRect(Rect2 field, Vector2 scale) => new(field.Position + Gutter * scale, field.Size - 2 * Gutter * scale);

    /// <summary>True when the text, at the size it is drawn, is not wider or higher than its field, so that it is not cut: the field's
    /// whole box counts, its gutters with it, and only in a field to type in the box less them (<see cref="TextClip.Fits"/>).</summary>
    public bool Fits(PaintStyle style, string text, Rect2 field, Vector2 scale)
    {
        float width = Width(style, text, scale.Y), shrink = Shrink(style, WholeWidth(style, text, scale.Y), field, scale);
        var room = style.Input ? TextRect(field, scale).Size : field.Size;
        return width * shrink <= room.X + 0.01f && assets.LineRatios(style.FontClass).Height * style.Size * scale.Y * shrink <= room.Y + 0.01f;
    }

    /// <summary>The width a text takes in a field placed with <paramref name="scaleY"/>, in the canvas item's units.</summary>
    public float Width(PaintStyle style, string text, float scaleY = 1)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int ramp = (int)TextNode.CachedSize(style.Size * scaleY * Scale, false);
        var font = assets.FontFor(style.FontClass, false, 0, UiAssets.HalfSubpixel(ramp));
        return font == null ? 0 : Shape(text, style.FontClass, ramp, font).Width * style.Size * scaleY / ramp;
    }

    /// <summary>Where the pen stands before each character of a line and behind its last, in the units <see cref="Width"/> has.
    /// The characters of one glyph all but the first have the place behind it.</summary>
    public double[] Pens(PaintStyle style, string text, float scaleY = 1)
    {
        var at = new double[(text?.Length ?? 0) + 1];
        if (at.Length == 1 || style == null) return at;
        int ramp = (int)TextNode.CachedSize(style.Size * scaleY * Scale, false);
        var font = assets.FontFor(style.FontClass, false, 0, UiAssets.HalfSubpixel(ramp));
        if (font == null) return at;
        double k = style.Size * scaleY / ramp, pen = 0;
        // a glyph names its characters by code point; a character of two halves is one there and two here
        int point = 0, i = 0;
        foreach (ref readonly var g in Shape(text, style.FontClass, ramp, font).Glyphs.AsSpan())
        {
            for (; point < g.End && i < text.Length; point++)
            {
                at[i] = point <= g.Start ? pen : pen + g.Advance * g.Repeat * k;
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { i++; at[i] = pen + g.Advance * g.Repeat * k; }
                i++;
            }
            pen += g.Advance * g.Repeat * k;
        }
        for (; i <= text.Length; i++) at[i] = pen;
        return at;
    }

    /// <summary><see cref="Width"/> up to whole raster pixels, as a movie's field measures a line it makes smaller to fit
    /// (<see cref="TextNode.TextAutoSizeScale"/>).</summary>
    public float WholeWidth(PaintStyle style, string text, float scaleY = 1)
    {
        float raster = style.Size * scaleY / (int)TextNode.CachedSize(style.Size * scaleY * Scale, false);
        return WholePixels(Width(style, text, scaleY) / raster) * raster;
    }

    static float WholePixels(float width) => MathF.Ceiling(width - 1e-3f);

    void Face(TextServer ts, Rid ci, Run run, int ramp, Vector2 offset, Color color)
    {
        float pen = 0;
        foreach (ref readonly var g in run.Glyphs.AsSpan())
            for (int r = 0; r < g.Repeat; r++, pen += g.Advance)
                if (g.Index != 0) ts.FontDrawGlyph(g.FontRid, ci, ramp, new Vector2(pen, run.Half) + g.Offset + offset, g.Index, color, Oversampling);
    }

    void Soft(Rid ci, Run run, PaintStyle style, int ramp, float screen, Vector2 offset, float scaleY, List<Texture2D> pages)
    {
        int shadowRamp = (int)TextNode.ShadowRampSize(screen);
        float blur = TextRescale.ShadowBlurKey(style.Blur * scaleY * Scale, shadowRamp, screen), k = (float)ramp / shadowRamp;
        if (!run.Shadowed)
        {
            foreach (ref readonly var g in run.Glyphs.AsSpan())
                if (g.Index != 0) GlyphShadow.Prepare(g.FontRid, shadowRamp, g.Index, blur, style.Strength);
            run.Shadowed = true;
        }
        float pen = 0;
        foreach (ref readonly var g in run.Glyphs.AsSpan())
            for (int r = 0; r < g.Repeat; r++, pen += g.Advance)
                if (g.Index != 0)
                    GlyphShadow.DrawOn(ci, g.FontRid, shadowRamp, g.Index, blur, style.Strength,
                        new Vector2(pen + g.Offset.X, MathF.Floor(g.Offset.Y)) + offset, k, style.ShadowColor, pages);
    }

    /// <summary>Ends a batch of <see cref="Draw"/> calls: the font atlas images read for new shadow glyphs are given back.</summary>
    public static void End() => GlyphShadow.EndDraw();
}
