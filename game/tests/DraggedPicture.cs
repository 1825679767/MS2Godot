using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Where the picture of a dragged item hangs: its middle is under the mouse, whatever point of the slot was pressed. Read from the picture on
/// the screen, so it checks both windows. The pointer covers the right and lower side; what counts is the part left of the mouse and above it.
/// </summary>
public static class DraggedPicture
{
    /// <summary>Picks up what is at <paramref name="from"/> of the screen, holds it over <paramref name="to"/>, a still place that lights up for
    /// nothing, and lets go where it was; null, or what is wrong. <paramref name="unit"/> is the window's unit in screen pixels.</summary>
    public static async Task<string> Wrong(Node scene, string what, Vector2 from, Vector2 to, float unit, Action<Vector2, bool> move, Action<bool> button)
    {
        var tree = scene.GetTree();
        var corner = (Vector2I)(to - new Vector2(22, 22) * unit).Round();
        var box = new Rect2I(corner, (Vector2I)(new Vector2(16, 16) * unit).Round());
        async Task<Image> Screen()
        {
            await scene.ToSignal(tree.CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);
            await scene.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var all = scene.GetViewport().GetTexture().GetImage();
            return all.GetRegion(box);
        }
        async Task Go(Vector2 p, bool held) { move(p, held); for (int i = 0; i < 2; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame); }
        await Go(to, false);
        using var none = await Screen();
        await Go(from, false);
        button(true);
        for (int i = 1; i <= 8; i++) await Go(from.Lerp(to, i / 8f), true);
        using var held = await Screen();
        for (int i = 1; i <= 8; i++) await Go(to.Lerp(from, i / 8f), true);
        button(false);
        int changed = 0;
        for (int y = 0; y < box.Size.Y; y++)
            for (int x = 0; x < box.Size.X; x++)
            {
                Color p = none.GetPixel(x, y), q = held.GetPixel(x, y);
                if (Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B))) > 0.1f) changed++;
            }
        float share = changed / (float)(box.Size.X * box.Size.Y);
        GD.Print($"   dragged {what}: {share:0.00} of the place left of the mouse and above it shows the picture");
        return share > 0.3f ? null : $"the picture of the dragged {what} does not hang from the mouse by its middle";
    }
}
