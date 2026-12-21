using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the cursor size option (res://tests/mouse_cursor_size.tscn; needs a display, the cursor is drawn by the
/// renderer). The drawn hand at 1x, 1.5x and 2x: its size on screen grows by the factor and it grows about one fixed point,
/// the clip's origin at the mouse (the hotspot scales with the art). Then the system cursor option at 2x and 1x: the shapes
/// are drawn again at each size, the 2x hand is twice the 1x one, its hotspot twice as far into the image, and the 2x hand is
/// the size the movie draws. Size and option back to the defaults: the clip's scale is 1 and the hand is its first size.
/// Run at any window size (checked at 1280x800 and 3840x2160). Args after "--": --out DIR saves the screens and the hand shapes.
/// Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MouseCursorSizeCheck : Node
{
    int step, wait, failures, checks;
    ulong startMs;
    string outDir;
    MouseCursorLayer layer;
    readonly Rect2I[] boxes = new Rect2I[3];
    Rect2I firstBox;
    Vector2I hand2x, hot2x;
    Vector2 mouseAt;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--out") outDir = args[i + 1];
        if (outDir != null) DirAccess.MakeDirRecursiveAbsolute(outDir);
        startMs = Time.GetTicksMsec();
        Settings.SystemCursor = false;
        Settings.CursorSize = CursorSizeOptions.DefaultPercent;
        layer = MouseCursorLayer.Ensure(this);
    }

    void Expect(bool ok, string what)
    {
        checks++;
        GD.Print($"mouse cursor size: {what} -> {(ok ? "ok" : "FAIL")}");
        if (!ok) failures++;
    }

    void Shot(string name)
    {
        if (outDir == null) return;
        using var img = GetViewport().GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(outDir, name));
    }

    /// <summary>The box of what the screen shows besides the clear colour (only the cursor movie is drawn), in screen pixels.</summary>
    Rect2I ShownBox()
    {
        using var img = GetViewport().GetTexture().GetImage();
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        int w = img.GetWidth(), h = img.GetHeight();
        var px = img.GetData();
        int br = px[0], bg = px[1], bb = px[2];
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int i = row + x * 4;
                if (System.Math.Abs(px[i] - br) + System.Math.Abs(px[i + 1] - bg) + System.Math.Abs(px[i + 2] - bb) <= 30) continue;
                if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
            }
        }
        return maxX < 0 ? new Rect2I() : new Rect2I(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// <summary>The size of a shape's pixels at least half opaque.</summary>
    static Vector2I OpaqueSize(Image img)
    {
        if (img == null) return Vector2I.Zero;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < img.GetHeight(); y++)
            for (int x = 0; x < img.GetWidth(); x++)
                if (img.GetPixel(x, y).A >= 0.5f) { minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y); }
        return maxX < 0 ? Vector2I.Zero : new Vector2I(maxX - minX + 1, maxY - minY + 1);
    }

    static bool Near(float a, float b, float tol) => Mathf.Abs(a - b) <= tol;

    static readonly int[] Sizes = { 100, 150, 200 };

    void SetSize(int pct)
    {
        Settings.CursorSize = pct;
        layer.ApplyCursorSize();
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 180_000) { failures++; GD.Print("mouse cursor size: FAIL timed out at step " + step); Finish(); return; }
        if (++wait < 4) return;
        wait = 0;
        var c = MouseCursorLayer.Cursor;
        switch (step)
        {
            case 0:
                if (c == null) return;
                var vis = GetViewport().GetVisibleRect().Size;
                GD.Print($"mouse cursor size: window {GetWindow().Size}, viewport {vis}, shown scale {layer.ShownScale}");
                mouseAt = (vis * 0.4f).Floor();
                Input.ParseInputEvent(new InputEventMouseMotion { Position = mouseAt });
                c.ChangeType(MouseCursorController.Hand);
                Expect(c.Scale == 1f, $"default size: the clip's scale is 1 ({c.Scale})");
                step = 1; return;
            case 1: case 2: case 3:
            {
                int i = step - 1;
                boxes[i] = ShownBox();
                if (i == 0) firstBox = boxes[0];
                Shot($"screen_{Sizes[i]}.png");
                GD.Print($"mouse cursor size: {Sizes[i]} % drawn hand box {boxes[i]}");
                if (i > 0)
                {
                    float f = Sizes[i] / 100f;
                    Expect(c.Scale == f, $"{Sizes[i]} %: the clip's scale is {c.Scale}");
                    Expect(Near(boxes[i].Size.X, boxes[0].Size.X * f, 3) && Near(boxes[i].Size.Y, boxes[0].Size.Y * f, 3),
                        $"{Sizes[i]} %: the hand {boxes[i].Size} is {f}x the 1x hand {boxes[0].Size}");
                }
                if (i == 2)
                {
                    // grown about a fixed point: the corner moves (f - 1) times the 1x corner's offset from it
                    Vector2 d15 = boxes[1].Position - boxes[0].Position, d2 = boxes[2].Position - boxes[0].Position;
                    Vector2 fixedAt = boxes[0].Position - d2;
                    Expect(Near(d2.X, 2 * d15.X, 2) && Near(d2.Y, 2 * d15.Y, 2),
                        $"the hand grows about one point (corner moves {d15} at 1.5x, {d2} at 2x; the point at {fixedAt})");
                    Expect(Near(fixedAt.X, mouseAt.X, 3) && Near(fixedAt.Y, mouseAt.Y, 3),
                        $"the point it grows about {fixedAt} is the mouse {mouseAt} (the hotspot stays on it)");
                }
                if (i < 2) SetSize(Sizes[i + 1]);
                else
                {
                    Settings.SystemCursor = true;
                    layer.ApplySystemCursor();
                }
                step++; return;
            }
            case 4:
                if (layer.Drawing || layer.Shapes == null || layer.ShapesCursorScale != 2f) return;
                var hand = layer.Shapes[MouseCursorController.Hand];
                hand2x = OpaqueSize(hand);
                hot2x = (Vector2I)layer.Hotspots[MouseCursorController.Hand];
                if (outDir != null && hand != null) hand.SavePng(System.IO.Path.Combine(outDir, "shape_hand_200.png"));
                Expect(hand != null && hand.GetWidth() <= SystemCursorShapes.MaxSize && hand.GetHeight() <= SystemCursorShapes.MaxSize,
                    $"system cursor 2x: the hand shape drawn ({hand?.GetWidth()}x{hand?.GetHeight()}, hotspot {hot2x})");
                // the shape counts pixels at least half opaque, the screen every pixel off the clear colour: a soft edge apart
                float edge = 3 * Mathf.Max(1f, layer.ShownScale);
                Expect(Near(hand2x.X, boxes[2].Size.X, edge) && Near(hand2x.Y, boxes[2].Size.Y, edge),
                    $"system cursor 2x: the hand shape {hand2x} is the size the movie draws at 2x {boxes[2].Size}");
                Expect(layer.CustomType == MouseCursorController.Hand, $"system cursor 2x: the OS cursor shows it (os shape {layer.CustomType})");
                SetSize(CursorSizeOptions.DefaultPercent);
                step = 5; return;
            case 5:
                if (layer.Drawing || layer.Shapes == null || layer.ShapesCursorScale != 1f) return;
                var hand1 = layer.Shapes[MouseCursorController.Hand];
                var size1 = OpaqueSize(hand1);
                var hot1 = layer.Hotspots[MouseCursorController.Hand];
                if (outDir != null && hand1 != null) hand1.SavePng(System.IO.Path.Combine(outDir, "shape_hand_100.png"));
                Expect(Near(hand2x.X, size1.X * 2, 4) && Near(hand2x.Y, size1.Y * 2, 4),
                    $"system cursor: the 2x hand {hand2x} is twice the 1x hand {size1}");
                // the cut keeps the drawn art's bounds: the hotspot's offset into the art doubles with it (a pixel each way)
                Expect(Near(hot2x.X, hot1.X * 2, 2) && Near(hot2x.Y, hot1.Y * 2, 2),
                    $"system cursor: the 2x hotspot {hot2x} is twice the 1x hotspot {hot1}");
                Settings.SystemCursor = false;
                layer.ApplySystemCursor();
                step = 6; return;
            case 6:
                var back = ShownBox();
                Expect(c.Scale == 1f && back.Size == firstBox.Size && back.Position == firstBox.Position,
                    $"defaults again: the clip's scale {c.Scale}, the drawn hand {back} as at first {firstBox}");
                Finish(); return;
        }
    }

    void Finish()
    {
        Settings.SystemCursor = false;
        Settings.CursorSize = CursorSizeOptions.DefaultPercent;
        layer?.ApplyCursorSize();
        GD.Print($"mouse cursor size: {checks} steps checked, {failures} failed");
        GetTree().Quit(failures == 0 && checks >= 13 ? 0 : 1);
    }
}
