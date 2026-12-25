using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui.Pad;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: what is seen of the pad's focus (<see cref="PadFocus"/>) over the windows: a gold frame round the
/// focused place, the list of an item or a question beside it, and under the window what the buttons do, with the pad's own pictures.
/// It draws only when something of that changes; hidden it does nothing.
/// </summary>
public sealed partial class PadFocusView : Node2D
{
    // units of the 1280 wide stage
    const float Row = 26f, Pad = 10f, Glyph = 20f, Gap = 6f, Between = 16f, StripHeight = 28f, MenuLeast = 150f, MenuMost = 420f, CarriedSize = 44f;
    const int WordSize = 14, TitleSize = 14;

    static readonly Color Back = new(0.03f, 0.04f, 0.07f, 0.90f);
    static readonly Color Rim = new(0.62f, 0.55f, 0.40f, 0.85f);
    static readonly Color PickRim = new(1.00f, 0.84f, 0.38f, 1.00f);
    static readonly Color PickGlow = new(1.00f, 0.78f, 0.25f, 0.35f);
    static readonly Color TitleInk = new(0.86f, 0.80f, 0.64f, 1.00f);
    static readonly Color Ink = new(1f, 1f, 1f, 1f), Dim = new(0.60f, 0.60f, 0.64f, 1f);
    static readonly Color Shadow = new(0f, 0f, 0f, 0.90f);

    readonly PadFocus focus;
    readonly UiAssets assets;
    readonly Func<PadSign, (string, string)> glyphs;
    readonly Func<string, string> own;
    readonly List<PadLabel> labels = new();
    Font font;
    Rect2 panel, mark;
    Vector2 size;
    int version = -1, windows;
    string carriedPath;
    Texture2D carried;

    public PadFocusView(PadFocus focus, UiAssets assets, Func<PadSign, (string, string)> glyphs)
    {
        (this.focus, this.assets, this.glyphs) = (focus, assets, glyphs);
        own = name => assets.Str(PadWords.KeyOf(name));
        Name = "PadFocusView";
        Visible = false;
    }

    /// <summary>The labels under the window as they are drawn, for the checks.</summary>
    internal IReadOnlyList<PadLabel> Labels => labels;
    internal Rect2 Mark => mark;
    /// <summary>What was drawn last: the strip of the labels, the list with its longest line's room, and whether every text had room.</summary>
    internal Rect2 LabelBox { get; private set; }
    internal Rect2 MenuBox { get; private set; }
    internal bool Whole { get; private set; }

    public void Off() { if (Visible) Visible = false; }

    /// <param name="panel">The window on the screen.</param>
    /// <param name="mark">The focused place on it, empty for none.</param>
    /// <param name="windows">How many windows the focus can go to.</param>
    /// <param name="image">Reads the picture of the carried item.</param>
    public void Sync(Rect2 panel, Rect2 mark, int windows, Func<string, Texture2D> image)
    {
        var size = GetViewportRect().Size;
        if (Visible && focus.Version == version && panel == this.panel && mark == this.mark && size == this.size && windows == this.windows) return;
        (this.panel, this.mark, this.size) = (panel, mark, size);
        if (!Visible || focus.Version != version || windows != this.windows) focus.Labels(labels, own, windows);
        (version, this.windows) = (focus.Version, windows);
        string icon = focus.Lifted == null ? null : focus.LiftedIcon;
        if (icon != carriedPath) (carriedPath, carried) = (icon, icon is { Length: > 0 } ? image(icon) : null);
        font = UiAssets.ControlFont(ThemeDB.FallbackFont);
        Visible = true;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (font == null) return;
        float u = UiScale.For(size);
        (LabelBox, MenuBox, Whole) = (default, default, true);
        if (mark.Size.X > 0)
        {
            float line = Mathf.Max(2f, 2f * u);
            DrawRect(mark.Grow(line * 2f), PickGlow, false, line * 2f);
            DrawRect(mark.Grow(line * 0.5f), PickRim, false, line);
        }
        if (focus.Menu.Open) DrawMenu(u);
        else if (focus.Lifted != null) DrawLifted(u);
        DrawLabels(u);
    }

    // the item that is carried: over the upper right corner of the place it would be put on, which stays readable
    void DrawLifted(float u)
    {
        if (mark.Size.X <= 0) return;
        if (carried != null)
        {
            var side = new Vector2(CarriedSize, CarriedSize) * u;
            DrawTextureRect(carried, new Rect2(mark.Position + new Vector2(mark.Size.X - side.X * 0.35f, -side.Y * 0.65f), side), false);
            return;
        }
        float w = 9f * u;
        var tip = new Vector2(mark.GetCenter().X, mark.Position.Y - 3f * u);
        DrawColoredPolygon(new[] { tip, tip + new Vector2(-w, -w), tip + new Vector2(w, -w) }, PickRim);
    }

    int Points(int at100, float u) => UiAssets.ScaledControlSize(Mathf.Max(8, (int)(at100 * u)));
    float Wide(string s, int points) => font.GetStringSize(s, HorizontalAlignment.Left, -1, points).X;

    void DrawLabels(float u)
    {
        if (labels.Count == 0) return;
        int points = Points(WordSize, u);
        float room = size.X - 2 * Pad * u, width = 0, line = 0;
        int lines = 1;
        foreach (var l in labels)
        {
            float w = LabelWidth(l, u, points);
            if (line > 0 && line + Between * u + w > room) { lines++; line = 0; }
            line += (line > 0 ? Between * u : 0) + w;
            width = Mathf.Max(width, line);
        }
        Whole &= width <= room + 1f;
        width += 2 * Pad * u;
        float high = Mathf.Max(StripHeight * u, font.GetHeight(points) + 6f * u);
        var box = LabelBox = new Rect2(LabelPlace(new Vector2(width, high * lines), u), new Vector2(width, high * lines));
        DrawRect(box, Back);
        DrawRect(box, Rim, false, Mathf.Max(1f, u));
        float x = box.Position.X + Pad * u, y = box.Position.Y, end = box.End.X - Pad * u + 1f;
        bool begun = false;
        foreach (var l in labels)
        {
            float w = LabelWidth(l, u, points);
            if (begun) x += Between * u;
            if (begun && x + w > end) (x, y) = (box.Position.X + Pad * u, y + high);
            begun = true;
            float word = x + Signs(l.Sign, u, new Vector2(x, y + high / 2)) + Gap * u;
            Text(l.Word, word, y, high, -1, points, Ink);
            x += w;
        }
    }

    float LabelWidth(in PadLabel l, float u, int points) => Signs(l.Sign, u, null) + Gap * u + Wide(l.Word, points);

    /// <summary>Under the window, else over it, else on its lower or upper edge: the first of them on the screen that leaves the focused
    /// place and the list free.</summary>
    Vector2 LabelPlace(Vector2 box, float u)
    {
        float x = Mathf.Clamp(panel.GetCenter().X - box.X / 2, 0, Mathf.Max(0, size.X - box.X)), low = Mathf.Max(0, size.Y - box.Y);
        for (int i = 0; i < 4; i++)
        {
            float y = i switch { 0 => panel.End.Y + 4f * u, 1 => panel.Position.Y - 4f * u - box.Y, 2 => low, _ => 0 };
            if (i < 2 && (y < 0 || y > low)) continue;
            var at = new Vector2(x, y).Round();
            var here = new Rect2(at, box);
            if (mark.Size.X > 0 && here.Intersects(mark) || MenuBox.Size.X > 0 && here.Intersects(MenuBox)) continue;
            return at;
        }
        return new Vector2(x, low).Round();
    }

    /// <summary>The pictures of a label's buttons, their width; drawn only with a place for them.</summary>
    float Signs(PadSign sign, float u, Vector2? at)
    {
        var (first, second) = glyphs(sign);
        float width = Sign(first, u, at);
        return second == null ? width : width + 2f * u + Sign(second, u, at is { } p ? p + new Vector2(width + 2f * u, 0) : null);
    }

    // the movie all key pictures are in
    const string Pictures = "component_v1";

    float Sign(string name, float u, Vector2? at)
    {
        if (name == null || assets.ExportedImage(Pictures, null, name) is not { Tex: { } tex } found || found.Region.Size.Y <= 0) return 0;
        float high = Glyph * u, width = high * found.Region.Size.X / found.Region.Size.Y;
        if (at is { } p) DrawTextureRectRegion(tex, new Rect2(p.X, p.Y - high / 2, width, high), found.Region);
        return width;
    }

    void DrawMenu(float u)
    {
        var menu = focus.Menu;
        int points = Points(WordSize, u), title = Points(TitleSize, u);
        float row = Mathf.Max(Row * u, font.GetHeight(points) + 6f * u), width = MenuLeast * u;
        // a long title goes on in a second line, an answer never does
        width = Mathf.Max(width, Mathf.Min(Wide(menu.Title, title) + 2 * Pad * u, MenuMost * u));
        foreach (var l in menu.Lines) width = Mathf.Max(width, Wide(Said(l), points) + 2 * Pad * u + 1f);
        Whole &= width <= size.X;
        width = Mathf.Min(width, size.X);
        int shown = Math.Min(PadMenu.Shown, menu.Lines.Count);
        float head = menu.Title.Length > 0 ? font.GetMultilineStringSize(menu.Title, HorizontalAlignment.Left, width - 2 * Pad * u, title).Y + 8f * u : 0;
        var all = new Vector2(width, head + shown * row + 6f * u);
        // beside the place: to the right, else to the left
        float x = mark.End.X + 8f * u;
        if (x + all.X > size.X) x = mark.Position.X - 8f * u - all.X;
        var at = new Vector2(Mathf.Clamp(x, 0, Mathf.Max(0, size.X - all.X)), Mathf.Clamp(mark.Position.Y, 0, Mathf.Max(0, size.Y - all.Y))).Round();
        MenuBox = new Rect2(at, all);
        Whole &= all.Y <= size.Y;
        DrawRect(MenuBox, Back);
        DrawRect(MenuBox, Rim, false, Mathf.Max(1f, u));
        if (head > 0) DrawMultilineString(font, at + new Vector2(Pad * u, 4f * u + font.GetAscent(title)), menu.Title, HorizontalAlignment.Left, width - 2 * Pad * u, title, -1, TitleInk);
        for (int i = 0; i < shown; i++)
        {
            var line = menu.Lines[menu.First + i];
            var place = new Rect2(at.X + 3f * u, at.Y + head + 3f * u + i * row, width - 6f * u, row);
            if (menu.First + i == menu.At)
            {
                DrawRect(place, PickGlow);
                DrawRect(place, PickRim, false, Mathf.Max(1f, 1.5f * u));
            }
            Text(Said(line), at.X + Pad * u, place.Position.Y, row, width - 2 * Pad * u, points, line.Why == null ? Ink : Dim);
        }
        // more lines above or below
        float ax = at.X + width - 12f * u, s = 4f * u;
        if (menu.First > 0) Arrow(new Vector2(ax, at.Y + head + 6f * u), s, -1);
        if (menu.First + shown < menu.Lines.Count) Arrow(new Vector2(ax, at.Y + all.Y - 6f * u), s, 1);
    }

    static string Said(in PadChoice line) => line.Why is { Length: > 0 } why ? line.Label + " (" + why + ")" : line.Label;

    void Arrow(Vector2 at, float s, int way) =>
        DrawColoredPolygon(new[] { at + new Vector2(0, s * way), at + new Vector2(-s, -s * way), at + new Vector2(s, -s * way) }, PickRim);

    void Text(string s, float x, float y, float high, float width, int points, Color ink)
    {
        if (string.IsNullOrEmpty(s)) return;
        var at = new Vector2(x, y + (high + font.GetAscent(points) - font.GetDescent(points)) / 2).Round();
        DrawString(font, at + Vector2.One, s, HorizontalAlignment.Left, width, points, Shadow);
        DrawString(font, at, s, HorizontalAlignment.Left, width, points, ink);
    }
}
