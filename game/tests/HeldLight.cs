using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// What a button of a window looks like while the mouse is held on it, moved away and moved back: the original shows it pressed only until the
/// mouse has left it, then as any button under the mouse. Read from the picture on the screen, so it checks both windows. The pointer changes
/// too: the mouse goes to the button's right end, and what counts is the part left of it.
/// </summary>
public static class HeldLight
{
    /// <summary>Presses on <paramref name="part"/> of the screen and lets go at <paramref name="away"/>, which clicks nothing; null, or what is wrong.</summary>
    public static async Task<string> Wrong(Node scene, string what, Rect2 part, Vector2 away, Action<Vector2, bool> move, Action<bool> button)
    {
        var at = new Vector2(part.End.X - 3, part.GetCenter().Y).Round();
        var box = new Rect2I((Vector2I)part.Position.Round(), (Vector2I)(new Vector2(at.X - 2, part.End.Y) - part.Position).Round());
        async Task<Image> Screen()
        {
            await scene.ToSignal(scene.GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);
            await scene.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var all = scene.GetViewport().GetTexture().GetImage();
            return all.GetRegion(box);
        }
        async Task<Image> With(Vector2 p, bool held) { move(p, held); return await Screen(); }
        using var none = await With(away, false);
        using var over = await With(at, false);
        button(true);
        using var down = await Screen();
        using var left = await With(away, true);
        using var back = await With(at, true);
        move(away, true);
        button(false);
        using var after = await Screen();
        float lit = Apart(over, none), pressed = Apart(over, down), out1 = Apart(none, left), again = Apart(over, back), stillDown = Apart(down, back), out2 = Apart(none, after);
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot-dir") is >= 0 and var i && i + 1 < OS.GetCmdlineUserArgs().Length)
            foreach (var (name, picture) in new[] { ("none", none), ("over", over), ("down", down), ("left", left), ("back", back), ("after", after) })
                picture.SavePng($"{OS.GetCmdlineUserArgs()[i + 1]}/held-{what.Replace(' ', '-')}-{name}.png");
        GD.Print($"   held {what}: lit {lit:0.0000}, pressed {pressed:0.0000}; left {out1:0.0000}; back, from its lit look {again:0.0000}, from its pressed look {stillDown:0.0000}; let go away {out2:0.0000}");
        if (lit < 0.004f) return $"{what} has no light under the mouse";
        if (out1 > lit / 3 || out2 > lit / 3) return $"{what} stays lit after the held mouse left it";
        return again < lit / 3 ? null : $"{what} looks pressed when the held mouse comes back to it, not lit";
    }

    /// <summary>How far two pictures of one size are apart, 0..1 a pixel.</summary>
    static float Apart(Image a, Image b)
    {
        float sum = 0;
        for (int y = 0; y < a.GetHeight(); y++)
            for (int x = 0; x < a.GetWidth(); x++)
            {
                Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                sum += (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B)) / 3;
            }
        return sum / (a.GetWidth() * a.GetHeight());
    }
}
