using System;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Tests;

/// <summary>What the mouse lights in the shop, read from the picture on the screen, so the same steps check both windows.</summary>
public partial class ShopWindowDriver
{
    async Task<Image> Screen()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return GetViewport().GetTexture().GetImage();
    }

    Rect2I OnScreen(Rect2 box)
    {
        Vector2 from = At(box.Position.X, box.Position.Y), to = At(box.End.X, box.End.Y);
        return new Rect2I((Vector2I)from.Round(), (Vector2I)(to - from).Round());
    }

    /// <summary>How far two pictures are apart in a box, 0..1 a pixel; <paramref name="ring"/>: only in the outer pixels of the box.</summary>
    static float Apart(Image a, Image b, Rect2I box, int ring = 0)
    {
        float sum = 0;
        int n = 0;
        for (int y = 0; y < box.Size.Y; y++)
            for (int x = 0; x < box.Size.X; x++)
            {
                if (ring > 0 && x >= ring && y >= ring && x < box.Size.X - ring && y < box.Size.Y - ring) continue;
                Color p = a.GetPixel(box.Position.X + x, box.Position.Y + y), q = b.GetPixel(box.Position.X + x, box.Position.Y + y);
                sum += (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B)) / 3;
                n++;
            }
        return sum / n;
    }

    static float Brightness(Image a, Rect2I box)
    {
        float sum = 0;
        for (int y = 0; y < box.Size.Y; y++)
            for (int x = 0; x < box.Size.X; x++) sum += a.GetPixel(box.Position.X + x, box.Position.Y + y).Luminance;
        return sum / (box.Size.X * box.Size.Y);
    }

    /// <summary>The frame around a product: lit while the mouse is on the product and while it is on its price, out after it left.</summary>
    async Task CellFrame(Rect2 cell)
    {
        var box = OnScreen(cell);
        async Task<Image> With(double x, double y) { Move(At(x, y)); await Seconds(0.8); return await Screen(); }
        double middle = cell.Position.X + cell.Size.X / 2;
        using var none = await With(5, 5);
        using var body = await With(middle, cell.Position.Y + cell.Size.Y / 3);
        using var price = await With(middle, cell.End.Y - 20);
        using var left = await With(5, 5);
        float lit = Apart(none, body, box, 5), onPrice = Apart(body, price, box, 5), after = Apart(none, left, box, 5);
        GD.Print($"   frame of the product: lit {lit:0.000}, on its price {onPrice:0.000}, after {after:0.000}");
        Check(lit > 0.02f, "the product under the mouse has its frame");
        Check(onPrice < lit / 4, "the product keeps its frame while the mouse is on its price");
        Check(after < lit / 8, "the frame goes with the mouse");
    }

    /// <summary>A price or restock button pressed and let go: its light goes out for a moment, is back with the price in its place
    /// while the button is still held, and stays when it is let go. The restock button (<paramref name="spent"/>) is let go into the look it
    /// has with the mouse away, and keeps it until the server has answered and the mouse comes to it again. The pointer changes too: point
    /// at the button's right end, what counts is the part left of it. Time runs slowly, so a busy machine sees the moments too.</summary>
    async Task PressLight(double x, double y, bool spent)
    {
        var box = OnScreen(new Rect2((float)x - 100, (float)y - 11, 96, 22));
        Move(At(5, 300));
        await Seconds(1);
        using var away = await Screen();
        Move(At(x, y));
        await Seconds(1);
        using var over = await Screen();
        Button(MouseButton.Left, true);
        float pressed = await Darkest(box, 0.7);
        await Seconds(1);
        using var held = await Screen();
        float rest = Brightness(held, box);
        Button(MouseButton.Left, false);
        float letGo = await Darkest(box, 0.4);
        await Seconds(0.3);
        using var after = await Screen();
        float moved = Apart(held, after, box);
        if (spent)
        {
            Move(At(x + 3, y));
            await Seconds(0.5);
            using var small = await Screen();
            Move(At(5, 300));
            await Seconds(0.5);
            Move(At(x, y));
            await Seconds(1);
            using var back = await Screen();
            Move(At(5, 300));
            Field<ShopController>("shop").ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 1, 1, false));
            await Seconds(0.5);
            Move(At(x, y));
            await Seconds(1);
            using var asked = await Screen();
            float lit = Apart(away, over, box), let = Apart(away, after, box), still = Apart(away, small, box), again = Apart(away, back, box), later = Apart(over, asked, box);
            GD.Print($"   light of the button: {rest:0.000}, pressed {pressed:0.000}; from its look without the mouse: lit {lit:0.0000}, let go {let:0.0000}, moved {still:0.0000}; back {again:0.0000}; after the answer, from its lit look {later:0.0000}");
            Check(pressed < rest - 0.02f, "the light of a pressed button goes out for a moment");
            Check(lit > 0.01f && let < lit / 4 && still < lit / 4, "the restock button is dark after its click");
            Check(again < lit / 4, "the restock button stays dark while the shop waits, also when the mouse comes back");
            Check(later < lit / 4, "the restock button is lit again when the mouse comes to it after the answer");
            return;
        }
        Field<ShopController>("shop").ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 1, 1, false));
        float answered = await Darkest(box, 0.4);
        GD.Print($"   light of the button: {rest:0.000}, pressed {pressed:0.000}, held apart by {moved:0.0000}, let go {letGo:0.000}, answered {answered:0.000}");
        Check(pressed < rest - 0.02f, "the light of a pressed button goes out for a moment");
        Check(moved < 0.02f, "a button still held looks as it does when it is let go");
        Check(Math.Min(letGo, answered) > rest - 0.01f, "the light stays when the button is let go");
    }

    /// <summary>The look of the button in this box of the window while it is held, left and met again.</summary>
    async Task Held(string what, Rect2 box)
    {
        var part = new Rect2(At(box.Position.X, box.Position.Y), At(box.End.X, box.End.Y) - At(box.Position.X, box.Position.Y));
        var wrong = await HeldLight.Wrong(this, what, part, At(200, 8), (p, _) => Move(p), down => Button(MouseButton.Left, down));
        Check(wrong == null, wrong);
    }

    /// <summary>The square of the check box is seen whole, whatever stands beside it.</summary>
    async Task Dark(Rect2 square)
    {
        using var now = await Screen();
        float light = Brightness(now, OnScreen(square));
        Check(light < 0.3f, $"the square of the check box is covered: brightness {light:0.00}");
    }

    async Task<float> Darkest(Rect2I box, double seconds)
    {
        const double Slow = 0.1;
        Engine.TimeScale = Slow;
        float darkest = 1;
        for (double t = 0; t < seconds; t += GetProcessDeltaTime())
        {
            using var now = await Screen();
            darkest = Math.Min(darkest, Brightness(now, box));
            await Frames(1);
        }
        Engine.TimeScale = 1;
        return darkest;
    }
}
