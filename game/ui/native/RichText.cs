using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;

namespace Ms2Godot.Ui.Native;

/// <summary>An html text laid out in a field of one width: its lines, and its size in the field's units.</summary>
public sealed class RichText : Ms2.Ui.Hud.ILaidText
{
    internal struct Glyph
    {
        public Rid Font;
        public long Index;
        public int Raster;                 // the size it is rasterized at
        public float Size, K;              // its text size, and field units per raster pixel
        public float X, OffsetX, OffsetY;  // from the line's start and baseline
        public Color? Color;               // null: the field's
        public bool Underline;
        public float Advance;
        public Vector2 Faux;
        public TextNode.ImageBox? Image;
        public int At;                     // its char in the block's text
    }

    internal sealed class Line
    {
        public Glyph[] Glyphs;
        public float Width, Baseline;      // the baseline under the first line's top
        public float Bottom;               // where it ends under the first line's top, without its leading
        public float Drop;                 // how much lower a field that draws its lines itself puts the baseline
        public float Shown;                // the width a centred or right-aligned line is placed by: no spaces at its end
        public float Top, Height;          // its place in the block, without the room under it
        public int From, To;               // its chars in the block's text
    }

    /// <summary>The part of a link that stands on one line.</summary>
    internal readonly record struct Link(int Line, float From, float To, string Url);

    internal Line[] Lines;
    internal TextPainter.BlockKey For;         // what it was laid out for, and the next block of the same text
    internal RichText Next;
    internal bool Shadowed;
    internal bool Formatted, Sized, Uneven;   // runs of their own look; of their own size or images; lines a part of a raster pixel apart

    /// <summary>
    /// Whether the movie's field draws this text's glyphs itself (LineFace) and leaves none to its label: runs of their own
    /// look, lines a part of a pixel apart, or several lines placed to the twip. Its baseline is then not on a whole pixel.
    /// </summary>
    internal bool ByLine(bool hardShadow, bool leftAligned, bool partOfMore)
    {
        bool uneven = Uneven && (partOfMore || Lines.Length > 1);
        return uneven || Formatted && (!hardShadow || Sized) || !leftAligned && Lines.Length > 1 && !hardShadow;
    }

    /// <summary>How much lower than its field's font alone the first line is drawn: letters of another font (accents the first one lacks) push it down.</summary>
    internal float Lower(PaintStyle style) =>
        Lines.Length > 0 && ByLine(style.Shadow && style.ShadowColor.A > 0 && style.Blur <= 0, style.Align == HorizontalAlignment.Left, false) ? Lines[0].Drop : 0;

    public int Count => Lines.Length;
    int Ms2.Ui.Hud.ILaidText.LineCount => Lines.Length;
    float Ms2.Ui.Hud.ILaidText.TopOf(int line) => Lines[line].Top;
    float Ms2.Ui.Hud.ILaidText.HeightOf(int line) => Lines[line].Height;
    int Ms2.Ui.Hud.ILaidText.FirstChar(int line) => Lines[line].From;
    /// <summary>What a text field reports for the text: its widest line, and its lines without the gutters.</summary>
    public float Width { get; internal set; }
    public float Height { get; internal set; }
    /// <summary>The height of its first line.</summary>
    public float LineHeight { get; internal set; }
    /// <summary>From one line to the next, with the gap between them; of a single line its height.</summary>
    public float Pitch => Lines.Length > 1 ? Lines[1].Baseline - Lines[0].Baseline : LineHeight;
    /// <summary>How far under this block's top the next one starts when both stand in one field.</summary>
    public float Advance { get; internal set; }
    /// <summary>Its text without the markup.</summary>
    public string Text { get; internal set; } = "";
    internal Link[] Links = System.Array.Empty<Link>();

    /// <summary>Where its last line with room in <paramref name="height"/> ends. A text field draws a line only whole, half a
    /// gutter over its room at most; its first line always shows.</summary>
    internal float WholeLines(float height)
    {
        int n = 1;
        while (n < Lines.Length && Lines[n].Bottom <= height + 1) n++;
        return Lines[n - 1].Bottom;
    }

    /// <summary>The line at <paramref name="y"/> under the block's top, the nearest one beside it; -1 without lines.</summary>
    public int LineAt(float y)
    {
        for (int i = 1; i < Lines.Length; i++) if (y < Lines[i].Top) return i - 1;
        return Lines.Length - 1;
    }

    /// <summary>The link under a point of a left-aligned block, from the corner of its text; null beside every link.</summary>
    public string LinkAt(float x, float y)
    {
        foreach (var link in Links)
        {
            var line = Lines[link.Line];
            if (x >= link.From && x < link.To && y >= line.Top && y < line.Top + line.Height) return link.Url;
        }
        return null;
    }

    /// <summary>The address of the link at a place of a left-aligned field, from the field's corner; null for none.</summary>
    public string FieldLinkAt(double x, double y) => LinkAt((float)x - TextPainter.Gutter, (float)y - TextPainter.Gutter);

    /// <summary>The links of a left-aligned field in reading order, each with the middle of its first char from the field's corner.
    /// A link that goes on in the next line is one.</summary>
    public List<(string Url, Vector2 At)> LinkPoints()
    {
        var found = new List<(string, Vector2)>();
        string last = null;
        int line = 0;
        foreach (var link in Links)
        {
            bool goesOn = link.Url == last && link.Line == line + 1 && link.From <= 0;
            (last, line) = (link.Url, link.Line);
            if (goesOn) continue;
            foreach (ref readonly var g in Lines[line].Glyphs.AsSpan())
            {
                if (g.X < link.From) continue;
                found.Add((link.Url, new Vector2(TextPainter.Gutter + g.X + g.Advance / 2, TextPainter.Gutter + Lines[line].Baseline + LineHeight / 2)));
                break;
            }
        }
        return found;
    }

    /// <summary>From where to where a link goes, from its line's left end; null without that link.</summary>
    public Vector2? SpanOf(string url)
    {
        foreach (var link in Links) if (link.Url == url) return new(link.From, link.To);
        return null;
    }

    /// <summary>The char edge nearest to a point of a left-aligned block.</summary>
    public int CharAt(float x, float y)
    {
        int at = LineAt(y);
        if (at < 0) return 0;
        var line = Lines[at];
        foreach (ref readonly var g in line.Glyphs.AsSpan()) if (x < g.X + g.Advance / 2) return g.At;
        return line.To;
    }

    /// <summary>Where the char <paramref name="index"/> starts on <paramref name="line"/>, the line's end behind its last one.</summary>
    internal float PenOf(int line, int index)
    {
        foreach (ref readonly var g in Lines[line].Glyphs.AsSpan()) if (g.At >= index) return g.X;
        return Lines[line].Width;
    }
}

public sealed partial class TextPainter
{
    /// <summary>Blocks kept: the texts of a few dozen tooltips.</summary>
    const int MaxBlocks = 512;

    /// <summary>What a text's layout depends on beside the text.</summary>
    internal readonly struct BlockKey(PaintStyle style, float room, int ramp)
    {
        readonly string fontClass = style.FontClass;
        readonly float size = style.Size, grown = style.Grown, leading = style.Leading ?? float.MinValue, room = room;
        readonly bool multiline = style.Multiline;
        readonly int ramp = ramp;

        public bool Is(in BlockKey o) => size == o.size && grown == o.grown && leading == o.leading && room == o.room && multiline == o.multiline
            && ramp == o.ramp && fontClass == o.fontClass;
    }

    // Blocks are found by their text, a text's layouts one behind the other. Lists and dictionaries of structs of ours are left out here:
    // the release build does not hold their code, so the first tooltip would wait for it to be compiled.
    readonly Dictionary<string, RichText> blocks = new();
    int blockCount;
    RichText.Glyph[] glyphs = new RichText.Glyph[64];       // the line being laid out
    int glyphCount;

    void Put(in RichText.Glyph g)
    {
        if (glyphCount == glyphs.Length)
        {
            var more = new RichText.Glyph[glyphCount * 2];
            System.Array.Copy(glyphs, more, glyphCount);
            glyphs = more;
        }
        glyphs[glyphCount++] = g;
    }

    RichText.Glyph[] TakeGlyphs()
    {
        var own = new RichText.Glyph[glyphCount];
        System.Array.Copy(glyphs, own, glyphCount);
        glyphCount = 0;
        return own;
    }

    /// <summary>
    /// Lays out <paramref name="html"/> as the field of <paramref name="style"/> shows it (<see cref="TextNode"/>'s layout: the
    /// client's line breaks over the advances at the raster size, its line heights). <paramref name="width"/> is the field's; lines
    /// break in it when the field wraps. <paramref name="image"/> gives an IMG char's box.
    /// </summary>
    public RichText Rich(PaintStyle style, string html, float width, Func<HtmlImage, TextNode.ImageBox> image)
    {
        if (fontRevision != Settings.UiFontRevision) { fontRevision = Settings.UiFontRevision; Clear(); }
        html ??= "";
        float screen = style.Size * Scale;
        int ramp = (int)TextNode.CachedSize(screen, false);
        float room = style.Wrap ? width - 2 * Gutter : -1;
        var key = new BlockKey(style, room, ramp);
        blocks.TryGetValue(html, out var last);
        for (var b = last; b != null; b = b.Next) if (b.For.Is(key)) return b;
        if (blockCount >= MaxBlocks) { blocks.Clear(); blockCount = 0; last = null; }
        var block = Lay(style, html, room, ramp, image);
        block.For = key;
        block.Next = last;
        blockCount++;
        return blocks[html] = block;
    }

    /// <summary>The size a paragraph is shaped at to find its line breaks. The fonts are built with 2048 units to the em (TtfWriter), and the
    /// engine measures to 1/64 pixel, so a char's advance is exact there, two of those to a unit, with a font whose advances are not rounded to
    /// whole pixels (<see cref="MeasureFont"/>). The engine keeps a raster of every glyph it shapes: at 2048 pixels that was up to 8 MB for each.
    /// The client rounds the advance to a twip (GlyphAdvance = GetAdvance * size / 1024, ParagraphFormatter::Format, sfr_render_03b.cpp).</summary>
    internal const int Em = 64;

    /// <summary>The font a paragraph is measured with at <see cref="Em"/>.</summary>
    internal static Font MeasureFont(UiAssets assets, string fontClass) => assets.FontFor(fontClass, false, 0, true);

    static float Whole(float twips) => MathF.Floor(twips + 0.5f);

    RichText Lay(PaintStyle style, string html, float room, int ramp, Func<HtmlImage, TextNode.ImageBox> image)
    {
        var parser = new HtmlText.Parser(style.Multiline, '\n', true, false, HtmlText.TextCapacity(html));
        parser.Feed(html);
        string text = parser.Text(TextNode.EndBreak(parser, html));
        var formats = parser.Formats;
        var font = assets.FontFor(style.FontClass, false, 0, UiAssets.HalfSubpixel(ramp));
        if (font == null || text.Length == 0) return new RichText { Lines = System.Array.Empty<RichText.Line>() };

        float k = style.Size / ramp;               // field units per pixel of the field's raster
        float ascRatio = assets.AscentRatio(style.FontClass);
        var ratios = assets.LineRatios(style.FontClass);
        float SizeAt(int i) => i < formats.Length && formats[i].Size is int s ? s * style.Grown : style.Size;
        int ShapeSize(float size) => size == style.Size ? ramp : Math.Max(1, (int)MathF.Round(ramp * size / style.Size));

        var ts = TextServerManager.GetPrimaryInterface();
        var fontRids = font.GetRids();
        using var fontRidsOwner = (Godot.Collections.Array)fontRids;
        using var features = font.GetOpentypeFeatures();
        string lang = TranslationServer.GetLocale();
        var images = new Dictionary<HtmlImage, TextNode.ImageBox>();
        TextNode.ImageBox? ImageAt(int i)
        {
            if (i >= formats.Length || formats[i].Image is not { } im) return null;
            if (!images.TryGetValue(im, out var box)) images[im] = box = image?.Invoke(im) ?? new TextNode.ImageBox(null, default, im.Width, im.Height, 0);
            return box;
        }

        var lines = new List<RichText.Line>();
        var links = System.Array.Empty<RichText.Link>();
        int linkCount = 0;
        // a link's chars that stand side by side on the line being laid out are one part
        void Linked(string url, float from, float to)
        {
            if (string.IsNullOrEmpty(url) || to <= from) return;
            if (linkCount > 0 && links[linkCount - 1] is var last && last.Line == lines.Count && last.Url == url && last.To >= from - 0.01f)
            {
                links[linkCount - 1] = last with { To = to };
                return;
            }
            if (linkCount == links.Length) System.Array.Resize(ref links, Math.Max(4, linkCount * 2));
            links[linkCount++] = new RichText.Link(lines.Count, from, to, url);
        }
        var ranges = new List<(int First, int Last)>();
        var units = new List<int>();
        int[] chars = System.Array.Empty<int>();
        float[] advances = System.Array.Empty<float>(), widths = advances;
        float fontHeight = font.GetHeight(ramp), engineBaseline = TextNode.GodotBaseline(font, ramp);
        bool sized = false, formatted = false;
        for (int i = 0; i < text.Length && i < formats.Length; i++)
        {
            ref readonly var f = ref formats[i];
            sized |= f.Image != null || SizeAt(i) != style.Size;
            formatted |= f.Image != null || f.Size != null || f.Color != null || f.Bold || f.Italic || f.Underline;
        }
        // how far under the engine's first baseline the line's own is: the room the font's height leaves over the glyphs is
        // halved exactly, the engine halves it to a whole pixel (TextNode.Layout). Every run counts at the field's size.
        float Drop(Rid line, int from, int to)
        {
            TextLine plain = null;
            if (sized) (plain = new TextLine()).AddString(text.Substring(from, Math.Max(0, to - from)), font, ramp);
            var rid = plain?.GetRid() ?? line;
            var (tall, deep) = TextNode.LineHeights(ts, rid);
            float asc = (float)tall, desc = (float)deep;
            plain?.Dispose();
            return (asc + Math.Max(0, fontHeight - asc - desc) / 2 - engineBaseline) * k;
        }
        // adds the text from start to end to a shaped paragraph, each run at its raster size or all at one size
        void Shape(Rid rid, int start, int end, Godot.Collections.Array<Rid> faces, int all)
        {
            int runStart = start;
            for (int i = start + 1; i <= end; i++)
                if (i == end || SizeAt(i) != SizeAt(runStart) || ImageAt(i) != null || ImageAt(runStart) != null)
                {
                    if (ImageAt(runStart) is { } box)
                    {
                        ts.ShapedTextAddObject(rid, runStart, new Vector2(box.Advance / k, box.H / k), InlineAlignment.Center, 1);
                        if (i == end) ts.ShapedTextAddString(rid, "\u200B", faces, all > 0 ? all : ramp, features, lang);
                    }
                    else ts.ShapedTextAddString(rid, i == end ? text.Substring(runStart, i - runStart) + "\u200B" : text.Substring(runStart, i - runStart),
                        faces, all > 0 ? all : ShapeSize(SizeAt(runStart)), features, lang);
                    runStart = i;
                }
            if (start == end) ts.ShapedTextAddString(rid, "\u200B", faces, all > 0 ? all : ShapeSize(SizeAt(Math.Min(end, text.Length - 1))), features, lang);
        }
        // the advance of each char of a shaped paragraph in field units, and their sum
        float Advances(Rid rid, int all)
        {
            int count = units.Count - 1;
            float sum = 0;
            System.Array.Clear(advances, 0, count);
            foreach (ref readonly var g in ShapedGlyphs.Read(ts, rid))
            {
                if (g.Start < 0 || g.Start >= count) continue;      // the mark that ends the paragraph
                float size = SizeAt(units[g.Start]);
                float by = ImageAt(units[g.Start]) is { } box ? box.Advance
                    : all > 0 ? Whole(g.Advance * g.Repeat * size * 20 / all) / 20 : g.Advance * g.Repeat * size / ShapeSize(size);
                advances[g.Start] += by;
                sum += by;
            }
            return sum;
        }
        float fieldAscent = ascRatio * style.Size, top = 0, bottom = 0, widest = 0, firstHeight = 0;
        for (int start = 0; start <= text.Length;)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            var rid = ts.CreateShapedText();
            ts.ShapedTextSetDirection(rid, TextServer.Direction.Ltr);
            // the engine counts code points, the formats UTF-16 units
            units.Clear();
            for (int i = start; i < end; i += char.IsSurrogatePair(text, i) ? 2 : 1) units.Add(i);
            units.Add(end);
            Shape(rid, start, end, fontRids, 0);

            ranges.Clear();
            int count = units.Count - 1;
            if (room < 0 || count == 0) ranges.Add((0, count));
            else
            {
                if (chars.Length < count) (chars, advances, widths) = (new int[count * 2], new float[count * 2], new float[count * 2]);
                for (int i = 0; i < count; i++) chars[i] = ImageAt(units[i]) != null ? 0 : text[units[i]];
                // the advances at the raster size are rounded to a part of a pixel, over a line that adds up: a paragraph
                // that may break is measured again in the font's own units, each advance rounded to a twip as the client does
                if (Advances(rid, 0) > room - 2)
                {
                    using var plain = (Godot.Collections.Array)MeasureFont(assets, style.FontClass).GetRids();
                    var big = ts.CreateShapedText();
                    ts.ShapedTextSetDirection(big, TextServer.Direction.Ltr);
                    Shape(big, start, end, new Godot.Collections.Array<Rid>(plain), Em);
                    Advances(big, Em);
                    ts.FreeRid(big);
                }
                for (int i = 0; i < count; i++) widths[i] = ImageAt(units[i]) is { } box ? box.W : advances[i];
                LineWrap.Lines(chars.AsSpan(0, count), advances.AsSpan(0, count), widths.AsSpan(0, count), room, ranges);
            }
            foreach (var (first, last) in ranges)
            {
                int from = units[first], to = units[last];
                // the line's height as the client takes it: its highest ascent and lowest descent, in twips
                float asc = 0, desc = 0, lead = 0;
                for (int i = from; i < to; i++)
                {
                    if (ImageAt(i) is { } box) { asc = Math.Max(asc, box.Ascent * 20); desc = Math.Max(desc, (box.H - box.Ascent) * 20); continue; }
                    float s = SizeAt(i) * 20;
                    asc = Math.Max(asc, ascRatio * s); desc = Math.Max(desc, (ratios.Height - ascRatio) * s); lead = Math.Max(lead, ratios.Leading * s);
                }
                if (to <= from)
                {
                    float s = SizeAt(Math.Min(from, text.Length - 1)) * 20;
                    asc = ascRatio * s; desc = (ratios.Height - ascRatio) * s; lead = ratios.Leading * s;
                }
                float height = Whole(asc + desc), advance = Whole(height + Whole(style.Leading is { } set ? set * 20 : lead));

                glyphCount = 0;
                var line = ts.ShapedTextSubstr(rid, first, last - first + (last == count ? 1 : 0));
                float pen = 0, shown = 0;
                foreach (ref readonly var g in ShapedGlyphs.Read(ts, line))
                {
                    if (g.Start >= units.Count - 1) continue;      // the mark that ends the paragraph
                    int at = Math.Min(units[Math.Clamp(g.Start, 0, units.Count - 1)], text.Length - 1);
                    var f = at < formats.Length ? formats[at] : default;
                    if (g.Index == 0 && g.Count > 0 && ImageAt(at) is { } box)
                    {
                        Put(new RichText.Glyph { X = pen, Image = box, Advance = box.Advance, At = at });
                        Linked(f.Url, pen, pen + box.Advance);
                        shown = pen + box.W;
                        pen += box.Advance;
                        continue;
                    }
                    float size = SizeAt(at), shaped = size / ShapeSize(size);
                    int raster = size == style.Size ? ramp : (int)MathF.Max(1, MathF.Round(TextNode.CachedSize(size * Scale, false)));
                    var (face, shift) = FauxStyle.Font(font, g.FontRid, f.Bold, f.Italic, raster, (ratios.Height - ascRatio) * raster);
                    Linked(f.Url, pen, pen + g.Advance * g.Repeat * shaped);
                    for (int r = 0; r < g.Repeat; r++, pen += g.Advance * shaped)
                        if (g.Index != 0 || f.Underline)
                            Put(new RichText.Glyph
                            {
                                Font = face, Index = g.Index, Raster = raster, Size = size, K = size / raster, X = pen, OffsetX = g.Offset.X * shaped,
                                OffsetY = g.Offset.Y * shaped, Advance = g.Advance * shaped, Faux = shift, Underline = f.Underline, At = at,
                                Color = f.Color is uint c ? Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c) : null,
                            });
                    if (text[at] != ' ') shown = pen;
                }
                float drop = Drop(line, from, to);
                ts.FreeRid(line);
                lines.Add(new RichText.Line { Glyphs = TakeGlyphs(), Width = pen, Shown = shown, Drop = drop, Baseline = top + asc / 20 - fieldAscent,
                    Top = top, Height = height / 20, Bottom = top + height / 20, From = from, To = to });
                widest = Math.Max(widest, pen);
                bottom = top + height / 20;
                if (firstHeight == 0) firstHeight = height / 20;
                top += advance / 20;
            }
            ts.FreeRid(rid);
            start = end + 1;
        }
        float fieldAdvance = Whole(Whole(style.Size * ratios.Height * 20) + Whole((style.Leading ?? style.Size * ratios.Leading) * 20)) / 20;
        System.Array.Resize(ref links, linkCount);
        float spacing = LabelLines.Spacing(fieldAdvance, k, fontHeight);
        return new RichText
        {
            Lines = lines.ToArray(), Width = widest, Height = bottom, LineHeight = firstHeight, Advance = top, Text = text, Links = links,
            Formatted = formatted, Sized = sized, Uneven = spacing != MathF.Truncate(spacing),
        };
    }

    /// <summary>Draws a block into its field. <paramref name="start"/> is the field's corner in its own units, <paramref name="align"/>
    /// the field's own alignment when not given. <paramref name="shrink"/> makes the laid out lines smaller towards the corner of
    /// the text's room, <paramref name="lower"/> moves them down; <paramref name="stretch"/> is the field's own scale, which
    /// stretches the block as a whole. <paramref name="top"/> is where the item's own top is on the screen, in its pixels, when that is
    /// not a whole one: an underline is one row of the screen. <paramref name="partOfMore"/>: the
    /// block is one of several the movie has in one field, which places one line as it places many.</summary>
    public void Draw(Rid ci, PaintStyle style, RichText block, Rect2 field, Vector2 start, Color color, List<Texture2D> pages,
        HorizontalAlignment? align = null, float shrink = 1, float lower = 0, Vector2? stretch = null, float top = 0, bool partOfMore = false)
    {
        if (block.Lines.Length == 0) return;
        int ramp = (int)TextNode.CachedSize(style.Size * Scale, false);
        var font = assets.FontFor(style.FontClass, false, 0, UiAssets.HalfSubpixel(ramp));
        if (font == null) return;
        // the engine puts a label on whole units of its parent (Draw of one line, above): every line is placed from there, its
        // glyphs on whole raster pixels under it
        float k = style.Size / ramp, engine = TextNode.GodotBaseline(font, ramp) * k;
        var room = new Vector2(Gutter, Gutter);
        var label = new Vector2(MathF.Floor(start.X + Gutter + 0.5f) - start.X,
            MathF.Floor(start.Y + Gutter + assets.AscentRatio(style.FontClass) * style.Size - engine + 0.5f) - start.Y);
        var to = align ?? style.Align;
        bool shadow = style.Shadow && style.ShadowColor.A > 0, exact = block.Lines.Length == 1 || !shadow || style.Blur > 0;
        bool byLine = block.ByLine(shadow && style.Blur <= 0, to == HorizontalAlignment.Left, partOfMore);
        var own = stretch ?? Vector2.One;
        var at = new Placed(ci, field.Position + (room + (label - room) * shrink + new Vector2(0, lower)) * own, shrink * own, engine, byLine, top, pages);
        float inner = (field.Size.X / own.X - 2 * Gutter) / shrink;
        // the movie moves the label of a single line as a whole (TextNode's lineShift): its glyphs keep their steps from each other
        bool whole = block.Lines.Length == 1 && !byLine;
        if (whole) at = at with { At = at.At + new Vector2(Slack(block.Lines[0], to, inner, 0) * at.Size.X, 0) };
        float Start(RichText.Line line) => whole ? 0 : Slack(line, to, inner, exact ? 0 : k);
        var ts = TextServerManager.GetPrimaryInterface();
        if (shadow)
        {
            foreach (var line in block.Lines)
                Pass(ts, at, block, line, style, Start(line), style.ShadowColor, true);
            block.Shadowed = true;
        }
        foreach (var line in block.Lines)
            Pass(ts, at, block, line, style, Start(line), color, false);
        RenderingServer.CanvasItemAddSetTransform(ci, Transform2D.Identity);
    }

    /// <summary>
    /// Where the chars from <paramref name="first"/> up to <paramref name="end"/> stand in a line of a block drawn into
    /// <paramref name="field"/>: from X to Y on the baseline Z; null when the line has none of them.
    /// </summary>
    public Vector3? SpanOf(PaintStyle style, RichText block, int line, int first, int end, Rect2 field, HorizontalAlignment? align = null, float lower = 0)
    {
        var l = block.Lines[line];
        float from = float.MaxValue, to = 0;
        foreach (ref readonly var g in l.Glyphs.AsSpan())
            if (g.At >= first && g.At < end) { from = Math.Min(from, g.X); to = Math.Max(to, g.X + g.Advance); }
        if (to <= from) return null;
        float x = field.Position.X + Gutter + Slack(l, align ?? style.Align, field.Size.X - 2 * Gutter, 0);
        return new Vector3(x + from, x + to, field.Position.Y + Gutter + assets.AscentRatio(style.FontClass) * style.Size + l.Baseline + lower);
    }

    /// <summary>Where a block is drawn: its label's corner, how large along each side, and the first line's baseline under the corner.</summary>
    readonly record struct Placed(Rid Item, Vector2 At, Vector2 Size, float Baseline, bool ByLine, float Top, List<Texture2D> Pages);

    /// <summary>A line's x: to the twip as the client places it (TextNode.ClientLineX), or in whole raster pixels
    /// (<paramref name="k"/>) as a label places the lines of a text with a hard shadow.</summary>
    static float Slack(RichText.Line line, HorizontalAlignment align, float inner, float k)
    {
        if (align is not (HorizontalAlignment.Center or HorizontalAlignment.Right)) return 0;
        float slack = inner - line.Shown;
        if (align == HorizontalAlignment.Center) slack /= 2;
        return Math.Max(0, k > 0 ? (int)(slack / k) * k : MathF.Round(slack * 20) / 20);
    }

    /// <summary>
    /// A glyph's place in raster pixels, back on the 1/64 the engine's advances are whole in when only the way through the field's
    /// units took it off. The engine draws a glyph at the half or quarter pixel under its place, and most places are on one: a hair
    /// less moved the glyph, and with it the rest of the line, a step to the left of the original's.
    /// </summary>
    static float OnGrid(float x)
    {
        float near = MathF.Round(x * 64) / 64;
        return Math.Abs(x - near) < 0.002f ? near : x;
    }

    void Pass(TextServer ts, in Placed to, RichText block, RichText.Line line, PaintStyle style, float x, Color color, bool shadow)
    {
        var ci = to.Item;
        float set = 0, y = to.Baseline + line.Baseline + (to.ByLine ? line.Drop : 0);                      // set: the scale the item's transform holds now
        Vector2 corner = to.At, size = to.Size;
        void Units(float units) => RenderingServer.CanvasItemAddSetTransform(ci, new Transform2D(new Vector2(units * size.X, 0), new Vector2(0, units * size.Y), corner));
        foreach (ref readonly var g in line.Glyphs.AsSpan())
        {
            if (g.Image is { } image)
            {
                if (shadow || image.Tex == null) continue;
                Units(1);
                set = 0;
                Image(to, image, x + g.X, y, color);
                continue;
            }
            var ink = shadow ? color : g.Color ?? color;
            if (g.Underline && !shadow)
            {
                Units(1);
                set = 0;
                float descent = (assets.LineRatios(style.FontClass).Height - assets.AscentRatio(style.FontClass)) * g.Size, one = 1 / (Scale * size.Y);
                float under = (MathF.Floor(to.Top + (corner.Y + (y + descent / 2) * size.Y) * Scale) - to.Top) / Scale;
                RenderingServer.CanvasItemAddRect(ci, new Rect2(x + g.X, (under - corner.Y) / size.Y, g.Advance, one), ink);
            }
            if (g.Index == 0) continue;
            if (set != g.K) Units(set = g.K);
            // the row too: a sum that is a hair under one counts as that one
            var at = new Vector2(OnGrid((x + g.X + g.OffsetX) / g.K), OnGrid((y + g.OffsetY) / g.K));
            if (!shadow) { ts.FontDrawGlyph(g.Font, ci, g.Raster, at + g.Faux, g.Index, ink, Oversampling); continue; }
            var offset = style.ShadowOffset / g.K;
            if (style.Blur <= 0) { ts.FontDrawGlyph(g.Font, ci, g.Raster, at + offset + g.Faux, g.Index, ink, Oversampling); continue; }
            float screen = g.Size * Scale;
            int shadowRamp = (int)TextNode.ShadowRampSize(screen);
            float blur = TextRescale.ShadowBlurKey(style.Blur * Scale, shadowRamp, screen);
            if (!block.Shadowed) GlyphShadow.Prepare(g.Font, shadowRamp, g.Index, blur, style.Strength);
            GlyphShadow.DrawOn(ci, g.Font, shadowRamp, g.Index, blur, style.Strength, new Vector2(at.X, MathF.Floor(at.Y)) + offset + g.Faux,
                (float)g.Raster / shadowRamp, ink, to.Pages);
        }
    }

    /// <summary>An IMG char's image: its left edge on a whole screen pixel, its ascent above the baseline (LineFace).</summary>
    void Image(in Placed to, TextNode.ImageBox image, float x, float y, Color text)
    {
        float left = MathF.Floor((to.At.X + x * to.Size.X) * Scale + 0.5f) / Scale;
        var rect = new Rect2((left - to.At.X) / to.Size.X, y - image.Ascent, image.W, image.H);
        to.Pages.Add(image.Tex);
        bool tinted = image.Pad && PadPrompts.GlyphFollowsText(text.R, text.G, text.B);
        RenderingServer.CanvasItemAddTextureRectRegion(to.Item, rect, image.Tex.GetRid(), image.Region, tinted ? text : Colors.White);
        if (!tinted || image.Accent == null) return;
        to.Pages.Add(image.Accent);
        RenderingServer.CanvasItemAddTextureRectRegion(to.Item, rect, image.Accent.GetRid(), image.Region, new Color(1, 1, 1, text.A));
    }
}
