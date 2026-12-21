using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/mask_move.tscn, needs the game data for the view's assets; runs headless): a sync that moves a
/// script mask (its polygons change every sync, <see cref="MaskShape.Refresh"/>) allocates less than <see cref="Bound"/>
/// bytes more than one that moves a plain object, for a one-rectangle mask (the clip rectangle) and a two-rectangle one
/// (clip_children), on both draw paths of the view (holder nodes, rendering server items). The changed polygons go into the
/// mask's own list, so a moving mask makes no list per sync. Quits with 0 when all hold, else 1.
/// STILL-OPEN: a mask of more than one polygon (or one that is not an axis-aligned rectangle) is triangulated on each change
/// to skip a polygon the server cannot fill (MaskShape.EmitPolygons, Geometry2D.TriangulatePolygon's index array, 48 B for
/// a rectangle): in the sync on the rendering server path, at the draw on the node path. That cost is allowed here
/// (<see cref="TriangulateBytes"/>).
/// </summary>
public partial class MaskMoveCheck : Node
{
    const int W = 200, H = 80;
    const long Bound = 32;
    /// <summary>The index array TriangulatePolygon returns for a rectangle (6 ints).</summary>
    const long TriangulateBytes = 48;
    Runtime rt;
    string pass;

    public override async void _Ready()
    {
        var fails = new List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add($"{pass}: {what}"); }
        try
        {
            var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
            foreach (bool rs in new[] { false, true })
            {
                pass = rs ? "rendering server items" : "nodes";
                rt = new Runtime();
                var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = W, ["height"] = H }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
                var player = new FlashPlayer(rt, layout);
                player.Start();
                var vp = new SubViewport { Size = new Vector2I(W, H) };
                AddChild(vp);
                var view = new As3View(player, assets) { AutoPlay = false, Rs = rs };
                vp.AddChild(view);
                var stage = player.Stage;

                var plain = Sprite(stage, 0, 0);                        // no mask: the move baseline
                Box(plain, 0, 0, 10, 10);
                var held = Sprite(stage, 20, 0);                        // masked by one rectangle (the clip rectangle)
                Box(held, 0, 0, 60, 40);
                var mask = Sprite(stage, 20, 0);
                Box(mask, 0, 0, 30, 30);
                held.mask = mask;
                var held2 = Sprite(stage, 100, 0);                      // masked by two rectangles (clip_children)
                Box(held2, 0, 0, 60, 40);
                var mask2 = Sprite(stage, 100, 0);
                Box(mask2, 0, 0, 20, 20);
                Box(mask2, 30, 10, 20, 20);
                held2.mask = mask2;
                view.Sync();
                for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

                long PerSync(Action<int> change)
                {
                    bool checks = view.Checks;
                    view.Checks = false;                                // the full check sync allocates by design
                    for (int i = 0; i < 20; i++) { change(i); view.Sync(); }
                    long b0 = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 200; i++) { change(i); view.Sync(); }
                    view.Checks = checks;
                    return (GC.GetAllocatedBytesForCurrentThread() - b0) / 200;
                }
                long baseline = PerSync(i => plain.x = i % 2 == 0 ? 0 : 2);
                long one = PerSync(i => mask.x = i % 2 == 0 ? 20 : 22);
                long two = PerSync(i => mask2.x = i % 2 == 0 ? 100 : 102);
                GD.Print($"mask move ({pass}): {one} B/sync moving a rectangle mask, {two} B/sync moving a two-rectangle mask, {baseline} B/sync moving a plain object");
                Is(one - baseline < Bound, $"a sync that moves a rectangle mask allocates {one} B, {one - baseline} B more than a plain move");
                long triangulate = rs ? 2 * TriangulateBytes : 0;
                Is(two - baseline - triangulate < Bound, $"a sync that moves a two-rectangle mask allocates {two} B, {two - baseline} B more than a plain move");
                vp.QueueFree();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr($"mask move: {f}");
        GD.Print(fails.Count == 0 ? "mask move: OK" : $"mask move: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    int n;
    AsSprite Sprite(AsContainer parent, double x, double y)
    {
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.name = "s" + n++;
        s.x = x; s.y = y;
        parent.addChild(s);
        return s;
    }

    static void Box(AsSprite s, double x, double y, double w, double h)
    {
        s.graphics.beginFill(0xffffff);
        s.graphics.drawRect(x, y, w, h);
    }
}
