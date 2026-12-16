using Godot;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the cursor's shapes (res://tests/mouse_cursor_shapes.tscn; needs a display, the system cursor's shapes are drawn
/// by the renderer). Steps: a release over a mouse pick keeps interact (the field's hover check found one) and one with
/// none sets the hand, through the layer's own input; then the system cursor option on: the twelve shapes are drawn, each
/// cursor type sets the OS cursor to its own shape, talk and interact keep the movie for the hint with the movie's art
/// hidden; the window inactive gives the OS arrow back and active the shape again; the option off brings the drawn cursor
/// back with its art. Args after "--": --out DIR saves each shape (shape_NN_name.png) and the screen with the option off
/// and on (screen_off.png, screen_on.png). Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MouseCursorShapesCheck : Node
{
    static readonly string[] Names =
        { "hand", "disable", "move", "text", "rotate", "drag", "resizeLT", "resizeRT", "sell", "talk", "gamepad", "interact" };

    int step, wait, failures, checks, type;
    Vector2I shownSize;
    ulong startMs, drawStartMs;
    string outDir;
    MouseCursorLayer layer;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--out") outDir = args[i + 1];
        if (outDir != null) DirAccess.MakeDirRecursiveAbsolute(outDir);
        startMs = Time.GetTicksMsec();
        Settings.SystemCursor = false;
        layer = MouseCursorLayer.Ensure(this);
    }

    void Expect(bool ok, string what)
    {
        checks++;
        GD.Print($"mouse cursor shapes: {what} -> {(ok ? "ok" : "FAIL")}");
        if (!ok) failures++;
    }

    static void Release()
    {
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(400, 300) });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(400, 300) });
    }

    void Shot(string name)
    {
        if (outDir == null) return;
        using var img = GetViewport().GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(outDir, name));
    }

    /// <summary>The size of what the screen shows besides the clear colour (only the cursor movie is drawn): the
    /// drawn cursor's size in window pixels.</summary>
    Vector2I ShownCursorSize()
    {
        using var img = GetViewport().GetTexture().GetImage();
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        var bg = img.GetPixel(2, 2);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < img.GetHeight(); y++)
            for (int x = 0; x < img.GetWidth(); x++)
            {
                var p = img.GetPixel(x, y);
                if (Mathf.Abs(p.R - bg.R) + Mathf.Abs(p.G - bg.G) + Mathf.Abs(p.B - bg.B) <= 30f / 255f) continue;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
        return maxX < 0 ? Vector2I.Zero : new Vector2I(maxX - minX + 1, maxY - minY + 1);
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

    /// <summary>The movie's talk art (m_talk's children but bg and textField) is shown.</summary>
    bool TalkArtShown()
    {
        if (layer.Movie?.Player?.Stage is not { } stage || MouseCursorLayer.Find(stage, "m_talk") is not Ms2.Avm2.Flash.AsContainer talk) return true;
        for (int i = 0; i < talk.numChildren; i++)
        {
            var c = talk.getChildAt(i);
            if (System.Array.IndexOf(SystemCursor.HintParts, c.name) < 0 && !c.visible) return false;
        }
        return true;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 180_000) { failures++; GD.Print("mouse cursor shapes: FAIL timed out at step " + step); Finish(); return; }
        if (++wait < 4) return;
        wait = 0;
        var c = MouseCursorLayer.Cursor;
        switch (step)
        {
            case 0:
                if (c == null) return;
                GD.Print($"mouse cursor shapes: window {GetViewport().GetVisibleRect().Size}, cursor ready at {Time.GetTicksMsec() - startMs} ms");
                Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(400, 300) });
                c.ChangeType(MouseCursorController.Interact);
                c.HoverKind = 1;
                Release();
                step = 1; return;
            case 1:
                Expect(c.GetCursorType() == MouseCursorController.Interact, $"release over a pick keeps interact (type {c.GetCursorType()})");
                c.HoverKind = 0;
                Release();
                step = 2; return;
            case 2:
                Expect(c.GetCursorType() == MouseCursorController.Hand, $"release over nothing sets the hand (type {c.GetCursorType()})");
                Expect(Input.MouseMode == Input.MouseModeEnum.Hidden && layer.Movie.Visible && layer.CustomType == -1,
                    $"option off: drawn cursor (mouse mode {Input.MouseMode}, movie {layer.Movie.Visible}, os shape {layer.CustomType})");
                Shot("screen_off.png");
                shownSize = ShownCursorSize();
                Settings.SystemCursor = true;
                drawStartMs = Time.GetTicksMsec();
                layer.ApplySystemCursor();
                step = 3; return;
            case 3:
                if (layer.Drawing || layer.Shapes == null) return;
                GD.Print($"mouse cursor shapes: drawn in {Time.GetTicksMsec() - drawStartMs} ms");
                for (int t = 0; t < SystemCursorShapes.Count; t++)
                {
                    var img = layer.Shapes[t];
                    Expect(img != null && img.GetWidth() > 4 && img.GetHeight() > 4 && img.GetWidth() <= 256 && img.GetHeight() <= 256,
                        $"shape {t} {Names[t]} drawn ({img?.GetWidth()}x{img?.GetHeight()})");
                    if (img != null && outDir != null) img.SavePng(System.IO.Path.Combine(outDir, $"shape_{t:00}_{Names[t]}.png"));
                }
                var handSize = OpaqueSize(layer.Shapes[MouseCursorController.Hand]);
                Expect(Mathf.Abs(handSize.X - shownSize.X) <= 3 && Mathf.Abs(handSize.Y - shownSize.Y) <= 3,
                    $"the hand shape {handSize} is the size of the hand the movie draws on screen {shownSize}");
                type = 0;
                c.ChangeType(type);
                step = 4; return;
            case 4:
                bool hint = SystemCursorShapes.KeepsMovie(type);
                Expect(c.GetCursorType() == type && layer.CustomType == type && Input.MouseMode == Input.MouseModeEnum.Visible
                    && layer.Movie.Visible == hint && TalkArtShown() == !hint,
                    $"option on, {Names[type]}: os shape {layer.CustomType}, mouse mode {Input.MouseMode}, movie {layer.Movie.Visible}, talk art {TalkArtShown()}");
                if (type == 0) Shot("screen_on.png");
                if (++type < SystemCursorShapes.Count) { c.ChangeType(type); return; }
                c.ChangeType(MouseCursorController.Hand);
                layer._Notification((int)NotificationApplicationFocusOut);
                step = 5; return;
            case 5:
                Expect(layer.CustomType == -1 && Input.MouseMode == Input.MouseModeEnum.Visible && !layer.Movie.Visible,
                    $"inactive: os arrow (os shape {layer.CustomType}, movie {layer.Movie.Visible})");
                layer._Notification((int)NotificationApplicationFocusIn);
                step = 6; return;
            case 6:
                Expect(layer.CustomType == MouseCursorController.Hand && !layer.Movie.Visible, $"active again: the hand shape (os shape {layer.CustomType})");
                c.ChangeType(MouseCursorController.Interact);
                step = 7; return;
            case 7:
                Expect(!TalkArtShown(), "interact with the option: the movie's art hidden");
                Settings.SystemCursor = false;
                layer.ApplySystemCursor();
                step = 8; return;
            case 8:
                Expect(layer.CustomType == -1 && Input.MouseMode == Input.MouseModeEnum.Hidden && layer.Movie.Visible && TalkArtShown(),
                    $"option off again: drawn cursor with its art (os shape {layer.CustomType}, mouse mode {Input.MouseMode}, movie {layer.Movie.Visible}, art {TalkArtShown()})");
                Finish(); return;
        }
    }

    void Finish()
    {
        GD.Print($"mouse cursor shapes: {checks} steps checked, {failures} failed");
        GetTree().Quit(failures == 0 && checks >= 31 ? 0 : 1);
    }
}
