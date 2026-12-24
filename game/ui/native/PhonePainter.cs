using Godot;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws the looks and the icons of the parts (<see cref="PhonePart"/>) with the client's art in the size of this screen.</summary>
public sealed class PhonePainter
{
    readonly PhoneArt art;
    readonly PhoneMetrics m;
    readonly StyleBoxFlat ground, dark, thumb;

    /// <param name="art">Null: only what needs no picture is drawn.</param>
    public PhonePainter(PhoneArt art, PhoneMetrics m)
    {
        (this.art, this.m) = (art, m);
        ground = Box(PhoneArt.Rgb(0x1d232c), m.S(14));
        dark = Box(new Color(0, 0, 0, 0.8f), m.S(16));
        thumb = Box(PhoneArt.Rgb(0xd8b566), m.S(3));
    }

    public static StyleBoxFlat Box(Color fill, float radius, float line = 0, Color? edge = null)
    {
        var b = new StyleBoxFlat { BgColor = fill, DrawCenter = fill.A > 0, AntiAliasing = true, CornerDetail = 8 };
        b.SetCornerRadiusAll((int)radius);
        b.SetBorderWidthAll((int)line);
        if (edge is { } e) b.BorderColor = e;
        return b;
    }

    public static Rect2 R(in PhoneRect r) => new(r.X, r.Y, r.W, r.H);

    public void Thumb(DrawLayer l, Rect2 r) => thumb.Draw(l.Id, r);

    /// <summary>Returns whether the look's picture was there.</summary>
    public bool Look(DrawLayer l, PhoneLook look, PhoneRect box)
    {
        if (box.Empty) return true;
        var r = R(box);
        switch (look)
        {
            case PhoneLook.None: return true;
            // drawn past the screen's edges: the opening motion moves it
            case PhoneLook.Dim: RenderingServer.CanvasItemAddRect(l.Id, r.Grow(m.S(200)), new Color(0, 0, 0, 0.5f), false); return true;
            case PhoneLook.Divider: RenderingServer.CanvasItemAddRect(l.Id, r, PhoneArt.Rgb(0x8a6a3c), false); return true;
            case PhoneLook.Thumb: Thumb(l, r); return true;
            case PhoneLook.Clear: dark.Draw(l.Id, r); return true;
            case PhoneLook.Window:
                ground.Draw(l.Id, r);
                RenderingServer.CanvasItemAddRect(l.Id, new Rect2(r.Position.X + m.S(8), r.Position.Y + m.S(195), r.Size.X - 2 * m.S(8), r.Size.Y - m.S(195) - m.S(8)), PhoneArt.Rgb(0x262d37), false);
                break;
        }
        if (art?.Of(look) is not { } f) return false;
        if (f.Line > 0)
        {
            RenderingServer.CanvasItemAddRect(l.Id, r, f.LineColor, false);
            r = r.Grow(-f.Line);
            if (f.Texture is not { } inside) { RenderingServer.CanvasItemAddRect(l.Id, r, f.Ground, false); return true; }
            l.Pages.Add(inside);
            RenderingServer.CanvasItemAddTextureRect(l.Id, r, inside.GetRid(), false);
            return true;
        }
        if (f.Shadowed) Nine(l, f, new Rect2(r.Position + new Vector2(0, m.S(5)), r.Size), new Color(0, 0, 0, 0.6f));
        Nine(l, f, r, Colors.White);
        return true;
    }

    static void Nine(DrawLayer l, PhoneArt.Stretched f, Rect2 r, Color color)
    {
        var t = f.Texture;
        l.Pages.Add(t);
        RenderingServer.CanvasItemAddNinePatch(l.Id, r, new Rect2(Vector2.Zero, t.GetSize()), t.GetRid(), f.TopLeft, f.BottomRight, modulate: color);
    }

    /// <summary>A picture in its box, moved by <paramref name="at"/>.</summary>
    public static void Icon(DrawLayer l, Texture2D t, in PhoneRect box, uint color, Vector2 at)
    {
        if (t == null) return;
        l.Pages.Add(t);
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(box.X + at.X, box.Y + at.Y, box.W, box.H), t.GetRid(), false, PhoneArt.Rgb(color));
    }

    public void Dispose()
    {
        ground.Dispose();
        dark.Dispose();
        thumb.Dispose();
    }
}
