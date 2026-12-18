using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2Godot.Ui;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/mask_nine.tscn, no game data): a clip mask whose symbol has a scale-9 grid keeps its corners
/// at their drawn size when the symbol is stretched, as the render tree draws the shape under a grid sprite (only the mesh
/// goes through the grid: TreeShape::NodeData::updateCache sfr_render_03f.cpp:183, Scale9GridInfo::Transform
/// sfr_render_05e.cpp:162). The minimap's mask is a 188 x 39 symbol with the grid (16, 6, 156, 16) and a 15 px chamfer in
/// the bottom left corner; the dialog stretches it to every pane size from the minimum to 80% of the stage height. Its
/// polygons ignored the grid, so the corner was stretched with the pane and the map was cut off there (GitHub issue #156).
/// Checks the polygons at every pane size step of 4 stage heights, with the mask inside a scaled ancestor, under a plain
/// container, and at unit scale, and that refreshing an unchanged mask, plain or stretched, allocates nothing. Quits with 0 when all hold, else 1.
/// </summary>
public partial class MaskNineCheck : Node
{
    // the chamfer path of the minimap's mask symbol (0, 0, 188, 39): its left edge ends at y 23.95, its bottom edge starts at x 15
    static readonly double[] Pts =
    {
        0,1.05,0,5.95,0,22.05,0,23.95,1.05,23.95,1.05,25,2.1,25,2.1,25.95,3.05,25.95,3.05,26.95,4.05,26.95,4.05,27.9,5.05,27.9,5.05,28.95,
        6.05,28.95,6.05,30,7.1,30,7.1,30.95,8.05,30.95,8.05,31.95,9.05,31.95,9.05,32.95,10.1,32.95,10.1,33.95,11.1,33.95,11.1,35,12.1,35,
        12.1,36,13.05,36,13.05,37.1,14,37.1,14,38.05,15,38.05,15,39,15.95,39,172.05,39,187,39,187,38,188,38,188,22.05,188,5.95,188,1.05,
        187,1.05,187,0,172.05,0,15.95,0,1.05,0,1.05,1.05,0,1.05,
    };
    const double SymW = 188, SymH = 39, LeftEnd = 23.95, BottomStart = 15;

    public override void _Ready()
    {
        var fails = new List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add(what); }
        var r = new Runtime();
        var p = new FlashPlayer(r, new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() });
        p.Start();

        // every pane size step (MinimapDialog: m_wheelStep 4 steps from the minimum pane to 80% of the stage height, the
        // width following the aspect), the mask stretched to the pane
        const double minW = 288, minH = 221;
        int sizes = 0;
        foreach (double stageH in new[] { 600.0, 720.0, 1080.0, 1440.0 })
        {
            double maxH = Math.Max(minH, stageH * 0.8);
            for (int k = 0; k <= 4; k++)
            {
                double h = minH + (maxH - minH) * k / 4, w = h * (minW / minH);
                var (mask, _) = Build(r, w, h, null);
                var polys = MaskShape.Polygons(mask, Mat.Identity);
                Corner(polys, w, h, 1, 1, 0, 0, $"stage {stageH} step {k} ({w:0.#} x {h:0.#})", Is);
                sizes++;
            }
        }

        // a stretched mask inside a container without a grid, and the same mask asked for in the space of a scaled ancestor
        {
            double w = 400, h = 300;
            var (mask, holder) = Build(r, w, h, "container");
            Corner(MaskShape.Polygons(holder, Mat.Identity), w, h, 1, 1, 0, 0, "grid sprite under a container", Is);
            var (mask2, _) = Build(r, w, h, null);
            Corner(MaskShape.Polygons(mask2, new Mat(2, 0, 0, 2, 10, 20)), w, h, 2, 2, 10, 20, "mask in a scaled space", Is);
        }

        // unit scale: the symbol as drawn
        {
            var (mask, _) = Build(r, SymW, SymH, null);
            var poly = MaskShape.Polygons(mask, Mat.Identity).Single();
            Is(poly.Length == Pts.Length / 2, "unit scale: point count changed");
            for (int i = 0; i < poly.Length && i * 2 + 1 < Pts.Length; i++)
                if (Math.Abs(poly[i].X - Pts[i * 2]) > 0.01 || Math.Abs(poly[i].Y - Pts[i * 2 + 1]) > 0.01) { Is(false, $"unit scale: point {i} moved to {poly[i]}"); break; }
        }

        // a stretched mask whose symbol has no grid scales linearly, as before
        {
            var (pmask, _) = Build(r, 400, 300, null);
            pmask.Symbol.Remove("scale9");
            var pv = MaskShape.Polygons(pmask, Mat.Identity).Single();
            double pLeft = pv.Where(q => Math.Abs(q.X) < 0.01).Max(q => q.Y);
            double pBottom = pv.Where(q => Math.Abs(q.Y - 300) < 0.01).Min(q => q.X);
            Is(Math.Abs(pLeft - LeftEnd * 300 / SymH) < 0.05 && Math.Abs(pBottom - BottomStart * 400 / SymW) < 0.05,
                $"plain mask without scale9: left edge ends at y {pLeft:0.##} (want {LeftEnd * 300 / SymH:0.##}), bottom edge starts at x {pBottom:0.##} (want {BottomStart * 400 / SymW:0.##})");
        }

        // a collapsed axis (a gauge mask at 0%, a pane growing from nothing) and a collapsed child matrix under the grid: finite
        // points that stay the same from one refresh to the next, so the mask is not redrawn every frame
        foreach (var (zw, zh, how) in new[] { (0.0, 300.0, "zero width"), (400.0, 0.0, "zero height") })
        {
            var (zmask, _) = Build(r, zw, zh, null);
            Finite(zmask, how, Is);
        }
        {
            var (zmask, _) = Build(r, 400, 300, null);
            var inner = (AsSprite)r.GetClass("flash.display.Sprite").Construct();
            inner.scaleX = 0;
            var ishape = (AsShape)zmask.getChildAt(0);
            zmask.removeChild(ishape);
            inner.addChild(ishape);
            zmask.addChild(inner);
            Finite(zmask, "a child scaled to zero under the grid", Is);
        }

        // the runtime drawing under a grid sprite takes the matrix only, its box fills and its triangles alike (a mesh drawn as
        // the node draws it, with no grid)
        {
            var (gmask, _) = Build(r, 400, 300, null);
            var gshape = (AsShape)r.GetClass("flash.display.Shape").Construct();
            gshape.Symbol = new JsonObject { ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = 50.0, ["h"] = 20.0 } };
            gshape.graphics.beginFill(0, 1);
            gshape.graphics.drawRect(0, 0, 50, 20);
            gshape.graphics.beginFill(0, 1);
            gshape.graphics.moveTo(0, 0); gshape.graphics.lineTo(50, 0); gshape.graphics.lineTo(0, 20); gshape.graphics.lineTo(0, 0);
            gmask.removeChild(gmask.getChildAt(0));
            gmask.addChild(gshape);
            var gp = MaskShape.Polygons(gmask, Mat.Identity);
            double wantX = 50 * 400 / SymW;
            var box = gp.Where(v => v.Length == 4).ToList();
            var tri = gp.Where(v => v.Length == 3).ToList();
            Is(box.Count == 1 && tri.Count == 1, $"drawing under a grid: {box.Count} boxes and {tri.Count} triangles");
            Is(box.Count == 1 && Math.Abs(box[0].Max(q => q.X) - wantX) < 0.05, $"drawing under a grid: its box ends at x {box.FirstOrDefault()?.Max(q => q.X):0.##}, want {wantX:0.##}");
            Is(tri.Count == 1 && Math.Abs(tri[0].Max(q => q.X) - wantX) < 0.05, $"drawing under a grid: its triangle ends at x {tri.FirstOrDefault()?.Max(q => q.X):0.##}, want {wantX:0.##}");
        }

        // refreshing an unchanged scale-9 mask allocates no more than refreshing an unchanged plain one
        {
            long Alloc(double w, double h)
            {
                var (mask, _) = Build(r, w, h, null);
                var ms = new MaskShape();
                AddChild(ms);
                for (int i = 0; i < 20; i++) ms.Refresh(mask, Mat.Identity);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) ms.Refresh(mask, Mat.Identity);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            long plain = Alloc(SymW, SymH), stretched = Alloc(400, 300);
            Is(stretched <= plain, $"refresh of an unchanged scale-9 mask allocates {stretched} bytes in 100 calls, a plain one {plain}");
            // a clip mask is refreshed every frame its dialog syncs: an unchanged one makes no object (its path list is
            // walked by index, as a JsonArray's enumerator is boxed)
            Is(plain == 0 && stretched == 0, $"refresh of an unchanged mask allocates: plain {plain}, scale-9 {stretched} bytes in 100 calls");
        }

        GD.Print($"mask nine: {(fails.Count == 0 ? $"ok ({sizes} pane sizes)" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The points are finite and an unchanged mask is not redrawn by the next refresh.</summary>
    void Finite(AsSprite mask, string what, Action<bool, string> Is)
    {
        try
        {
            var polys = MaskShape.Polygons(mask, Mat.Identity);
            Is(polys.All(v => v.All(q => float.IsFinite(q.X) && float.IsFinite(q.Y))), $"{what}: a point is not finite");
            var ms = new MaskShape();
            AddChild(ms);
            ms.Refresh(mask, Mat.Identity);
            Is(!ms.Refresh(mask, Mat.Identity), $"{what}: an unchanged mask is changed again by the next refresh");
        }
        catch (Exception e) { Is(false, $"{what}: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>The corner of the polygon in the space scaled by (<paramref name="sx"/>, <paramref name="sy"/>) and moved by (ox, oy):
    /// the left edge's lower end sits 15.05 above the bottom and the bottom edge's left end 15 right of the left side, as drawn,
    /// whatever the size; the mask covers the pane.</summary>
    static void Corner(List<Vector2[]> polys, double w, double h, double sx, double sy, double ox, double oy, string what, Action<bool, string> Is)
    {
        if (polys.Count != 1) { Is(false, $"{what}: {polys.Count} polygons"); return; }
        var v = polys[0];
        double minX = v.Min(q => q.X), maxX = v.Max(q => q.X), minY = v.Min(q => q.Y), maxY = v.Max(q => q.Y);
        Is(Math.Abs(minX - ox) < 0.05 && Math.Abs(minY - oy) < 0.05 && Math.Abs(maxX - (ox + w * sx)) < 0.05 && Math.Abs(maxY - (oy + h * sy)) < 0.05,
            $"{what}: covers ({minX:0.##}, {minY:0.##})-({maxX:0.##}, {maxY:0.##}), not the pane");
        double leftEnd = v.Where(q => Math.Abs(q.X - minX) < 0.01).Max(q => q.Y);
        double bottomStart = v.Where(q => Math.Abs(q.Y - maxY) < 0.01).Min(q => q.X);
        double wantLeft = oy + (h - (SymH - LeftEnd)) * sy, wantBottom = ox + BottomStart * sx;
        Is(Math.Abs(leftEnd - wantLeft) < 0.05, $"{what}: left edge ends at y {leftEnd:0.##}, want {wantLeft:0.##} (chamfer {(maxY - leftEnd) / sy:0.#} high)");
        Is(Math.Abs(bottomStart - wantBottom) < 0.05, $"{what}: bottom edge starts at x {bottomStart:0.##}, want {wantBottom:0.##} (chamfer {(bottomStart - minX) / sx:0.#} wide)");
    }

    /// <summary>The mask clip with the minimap mask's symbol and grid, stretched to (<paramref name="w"/>, <paramref name="h"/>) at
    /// the origin, holding its shape; with <paramref name="wrap"/> the clip sits in a plain container (returned second).</summary>
    static (AsSprite mask, AsSprite holder) Build(Runtime r, double w, double h, string wrap)
    {
        var mask = (AsSprite)r.GetClass("flash.display.Sprite").Construct();
        mask.Symbol = new JsonObject
        {
            ["scale9"] = new JsonObject { ["x"] = 16.0, ["y"] = 6.0, ["w"] = 156.0, ["h"] = 16.0 },
            ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = SymW, ["h"] = SymH },
        };
        mask.scaleX = w / SymW; mask.scaleY = h / SymH;
        var shape = (AsShape)r.GetClass("flash.display.Shape").Construct();
        shape.Symbol = new JsonObject
        {
            ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = SymW, ["h"] = SymH },
            ["paths"] = new JsonArray(new JsonObject { ["fill"] = "#000000", ["pts"] = new JsonArray(Pts.Select(d => (JsonNode)JsonValue.Create(d)).ToArray()) }),
        };
        mask.addChild(shape);
        if (wrap == null) return (mask, mask);
        var holder = (AsSprite)r.GetClass("flash.display.Sprite").Construct();
        holder.addChild(mask);
        return (mask, holder);
    }
}
