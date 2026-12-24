using Godot;
using Ms2.Ui.Hud;
using RectD = Ms2.Avm2.Flash.RectD;

namespace Ms2Godot.Ui.Native;

// the picture of the player's own pins (ours): a pin with its point on the place, in a colour no mark of the game has
public sealed partial class MinimapCanvas
{
    const string Pin = MinimapController.PinIcon;
    static readonly RectD PinBox = new(-9, -24, 18, 24);
    /// <summary>Pixels of the picture for one of the window.</summary>
    const int PinDetail = 2;

    Texture2D pinArt;

    void DrawPin(DrawLayer l)
    {
        pinArt ??= PaintPin();
        pinArt.DrawRectRegion(l.Id, new Rect2(-9, -24, 18, 24), new Rect2(0, 0, 18 * PinDetail, 24 * PinDetail), Colors.White);
        l.Pages.Add(pinArt);
    }

    static ImageTexture PaintPin()
    {
        const int w = 18 * PinDetail, h = 24 * PinDetail;
        const float head = 7.8f, point = .6f, length = 14.3f, rim = 1.5f, hole = 2.9f;
        var middle = new Vector2(9, 8.5f);
        Color edge = new(.23f, .04f, .16f), body = new(1, .31f, .63f), white = Colors.White;
        using var image = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = new Vector2((x + .5f) / PinDetail, (y + .5f) / PinDetail) - middle;
                float d = Drop(p, head, point, length);
                float Inside(float distance) => Mathf.Clamp(.5f - distance * PinDetail, 0, 1);
                var c = edge.Lerp(body, Inside(d + rim)).Lerp(white, Inside(p.Length() - hole));
                image.SetPixel(x, y, new Color(c, Inside(d)));
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>How far a point is from the edge of a drop: a round head, and below it a narrow round point (negative inside).</summary>
    static float Drop(Vector2 p, float head, float point, float length)
    {
        p.X = Mathf.Abs(p.X);
        float b = (head - point) / length, a = Mathf.Sqrt(1 - b * b), k = a * p.Y - b * p.X;
        if (k < 0) return p.Length() - head;
        return k > a * length ? p.DistanceTo(new Vector2(0, length)) - point : a * p.X + b * p.Y - head;
    }
}
