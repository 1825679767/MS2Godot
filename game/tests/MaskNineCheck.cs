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
/// Checks the polygons at every pane size step of both stage heights, with the mask inside a scaled ancestor, under a plain
/// container, and at unit scale, and that refreshing an unchanged stretched mask allocates no more than a plain one. Quits with 0 when all hold, else 1.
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
        }

        GD.Print($"mask nine: {(fails.Count == 0 ? $"ok ({sizes} pane sizes)" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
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
