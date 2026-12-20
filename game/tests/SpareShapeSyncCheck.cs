using System;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/spare_shape_sync.tscn, needs the game data for the view's assets): a looping clip that
/// shows a different plain shape each frame (a digit clip), whose shapes the player places again (AsShape.SpareOf). The
/// view keeps a shape's holder and content node while its clip keeps the shape, so a frame of the loop makes no nodes
/// (each frame made a new holder, entry and ShapeNode): every shape keeps its node over the loops and a frame stays under
/// <see cref="Bound"/> bytes. A shape a script was handed is not placed again, and its nodes go. With the sync check on, the
/// full syncs find nothing to change. Both draw paths of the view run, each from a fresh movie (holder nodes, then
/// rendering server items, where a shape's content is its item). Quits with 0 when all hold, else 1.
/// </summary>
public partial class SpareShapeSyncCheck : Node
{
    const long Bound = 64;

    public override async void _Ready()
    {
        try
        {
            var fails = new System.Collections.Generic.List<string>();
            foreach (bool rs in new[] { false, true }) await Run(rs, fails);
            GD.Print($"spare shape sync: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
        catch (Exception e) { GD.PrintErr($"spare shape sync: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Run(bool rs, System.Collections.Generic.List<string> fails)
    {
        string pass = rs ? "rendering server items" : "nodes";
        void Is(bool ok, string what) { if (!ok) fails.Add($"{pass}: {what}"); }
        long diffs0 = As3View.CheckDiffs;
        bool record = As3View.RsRecord;
        As3View.RsRecord = true;                                  // the server path keeps what it sent, read by the url bitmap case
        JsonObject Shape(string fill) => new()
        {
            ["kind"] = "shape",
            ["paths"] = new JsonArray(new JsonObject { ["pts"] = new JsonArray(0.0, 0.0, 10.0, 0.0, 10.0, 10.0, 0.0, 10.0), ["fill"] = fill }),
        };
        JsonObject Pl(int id, int frame) => new() { ["id"] = id, ["depth"] = 1, ["first"] = frame, ["last"] = frame, ["matrix"] = new JsonObject { ["x"] = 20.0 * frame } };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["2"] = Shape("#ff0000"), ["3"] = Shape("#00ff00"), ["4"] = Shape("#0000ff") },
            ["root"] = new JsonObject { ["frames"] = 3, ["children"] = new JsonArray(Pl(2, 0), Pl(3, 1), Pl(4, 2)) },
        };
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var player = new FlashPlayer(rt, layout);
        Runtime.Current = rt;
        Is(player.Start(), "the movie did not start");
        var root = (AsMovieClip)player.Root;
        var view = new As3View(player, assets) { AutoPlay = false, Rs = rs };
        AddChild(view);
        view.Sync();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        AsDisplayObject Only() => root.Children.Count == 1 ? root.Children[0] : null;
        object ContentOf(AsDisplayObject o) => view.ContentHandleOf(o);
        void Frame() { player.Tick(); view.Sync(); }

        var shapes = new AsDisplayObject[3];
        var nodes = new object[3];
        for (int i = 0; i < 3; i++)
        {
            var s = Only();
            shapes[root.Frame] = s;
            nodes[root.Frame] = ContentOf(s);
            Frame();
        }
        for (int i = 0; i < 3; i++) Is(nodes[i] != null && view.ContentIsShape(shapes[i]), $"frame {i}'s shape is not drawn");
        for (int loop = 0; loop < 3; loop++)
            for (int i = 0; i < 3; i++)
            {
                var s = Only();
                Is(s == shapes[root.Frame], $"frame {root.Frame}'s shape was not placed again");
                Is(ContentOf(s) == nodes[root.Frame], $"frame {root.Frame}'s shape was given a new node");
                Frame();
            }

        bool checks = view.Checks;
        view.Checks = false;                                      // the full check sync allocates by design
        for (int i = 0; i < 30; i++) Frame();
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) Frame();
        long per = (GC.GetAllocatedBytesForCurrentThread() - b0) / 300;
        view.Checks = checks;
        GD.Print($"spare shape sync: {pass}: {per} B/frame");
        Is(per < Bound, $"a frame swapping shapes allocates {per} B");
        for (int i = 0; i < 3; i++) Is(ContentOf(shapes[i]) == nodes[i], $"frame {i}'s shape lost its node");

        // a shape a script holds is not kept: the timeline makes a new one, and the held one's nodes go
        while (root.Frame != 0) Frame();
        var held = root.getChildAt(0);
        var heldNode = ContentOf(held);
        bool heldShape = view.ContentIsShape(held);
        for (int i = 0; i < 3; i++) Frame();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Is(Only() != held, "a held shape was placed again");
        Is(heldNode != null && heldShape, "the held shape is not drawn");
        Is(held.Tag == null && ContentOf(held) == null, "a held shape's entry stayed after it left");
        Is(!As3View.HandleLive(heldNode), "a held shape's node stayed");
        for (int i = 0; i < 3; i++) Frame();
        Is(ContentOf(Only()) != null, "the new shape is not drawn");

        // a url bitmap shown at a size other than its image's: its content is scaled to the bitmap's size, and with the sync
        // check on, the full syncs compare that scale with the one last sent for it
        var img = ImageTexture.CreateFromImage(Image.CreateEmpty(4, 4, false, Image.Format.Rgba8));
        var img2 = ImageTexture.CreateFromImage(Image.CreateEmpty(8, 12, false, Image.Format.Rgba8));
        view.ImageLookup = url => url == "test:fit" ? img : url == "test:full" ? img2 : null;
        AsBitmapData Data(string url)
        {
            var d = (AsBitmapData)rt.GetClass("flash.display.BitmapData").Construct(Rt.Box(8), Rt.Box(12));
            d.Source = url;
            return d;
        }
        var bm = (AsBitmap)rt.GetClass("flash.display.Bitmap").Construct(Data("test:fit"));
        player.Stage.addChild(bm);
        for (int i = 0; i < 3; i++) Frame();
        Is(ContentOf(bm) != null, "a url bitmap is not drawn");
        // drawn once (node: one sprite; server path: one drawing in the holder's item, for its key), at the image's fit
        void DrawnAs(Texture2D tex, Vector2 scale, string what)
        {
            if (!rs) Is(ContentOf(bm) is Sprite2D { Scale: var sc } sp && sc == scale && sp.Texture == tex, $"{what}: not one sprite of its image at {scale}");
            else Is(view.HolderDrawnOf(bm) is { Draws: 1 } d && Equals(d.Key, view.ContentKeyOf(bm)) && d.Xf == FitXf(scale),
                $"{what}: the holder item does not hold one drawing of its content at {scale} ({view.HolderDrawnOf(bm)})");
        }
        DrawnAs(img, new Vector2(2, 3), "a url bitmap");
        // its data swapped for another image: the old drawing goes, the new one is drawn once; then for an image that does
        // not resolve, nothing stays drawn
        bm.bitmapData = Data("test:full");
        for (int i = 0; i < 3; i++) Frame();
        DrawnAs(img2, Vector2.One, "a url bitmap given new data");
        bm.bitmapData = Data("test:none");
        for (int i = 0; i < 3; i++) Frame();
        if (!rs) Is(ContentOf(bm) == null, "a url bitmap whose image is missing still has a node");
        else Is(view.HolderDrawnOf(bm) is { Draws: 0, Key: null }, $"a url bitmap whose image is missing still draws ({view.HolderDrawnOf(bm)})");
        player.Stage.removeChild(bm);
        Frame();

        if (checks) Is(As3View.CheckDiffs == diffs0, $"the full syncs found {As3View.CheckDiffs - diffs0} differences");
        Is(rt.Errors.Count == 0, "script errors");
        As3View.RsRecord = record;
        view.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static Transform2D FitXf(Vector2 f) => new(new Vector2(f.X, 0), new Vector2(0, f.Y), Vector2.Zero);
}
