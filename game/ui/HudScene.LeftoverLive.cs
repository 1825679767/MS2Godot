#if MS2_TESTHOOKS
using System.Linq;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's small-UI-leftover hooks (MS2_LIVE_COMBAT_STEP leftover:): a right click on a tomb's body and the beauty preview's colour.</summary>
public partial class HudScene
{
    /// <summary>A right press on the screen point of the middle of the tomb's visible body (OnFieldRightMouseDown, as the player's right click);
    /// the popup's items, or null when no menu opened.</summary>
    public System.Collections.Generic.IReadOnlyList<int> TombRightClickScripted(Node3D tomb)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null || tomb == null || !IsInstanceValid(tomb)) return null;
        bool any = false;
        var box = new Aabb();
        foreach (var v in tomb.FindChildren("*", "VisualInstance3D", true, false).Cast<VisualInstance3D>())
        {
            var a = v.GlobalTransform * v.GetAabb();
            box = any ? box.Merge(a) : a;
            any = true;
        }
        var body = any ? box.GetCenter() : tomb.GlobalPosition + new Vector3(0, 40, 0);
        if (camera.IsPositionBehind(body)) return null;
        // a 7x7 grid over the body's screen rectangle: the dead PC's own collider can answer the middle, so the grid shows where the
        // tomb's own pick body answers; the click that is kept (and shot) is the topmost point that opened a menu
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        for (int c = 0; c < 8; c++)
        {
            var corner = box.Position + new Vector3((c & 1) * box.Size.X, (c >> 1 & 1) * box.Size.Y, (c >> 2 & 1) * box.Size.Z);
            if (!any || camera.IsPositionBehind(corner)) continue;
            var sp = camera.UnprojectPosition(corner);
            lo = new(Mathf.Min(lo.X, sp.X), Mathf.Min(lo.Y, sp.Y)); hi = new(Mathf.Max(hi.X, sp.X), Mathf.Max(hi.Y, sp.Y));
        }
        var centre = camera.UnprojectPosition(body);
        if (lo.X > hi.X) { lo = centre - new Vector2(20, 20); hi = centre + new Vector2(20, 20); }
        System.Collections.Generic.IReadOnlyList<int> best = null;
        var bestAt = centre;
        var map = new System.Text.StringBuilder();
        for (int r = 0; r < 7; r++)
        {
            for (int c = 0; c < 7; c++)
            {
                var at = new Vector2(Mathf.Lerp(lo.X, hi.X, (c + .5f) / 7f), Mathf.Lerp(lo.Y, hi.Y, (r + .5f) / 7f));
                bool opened = OnFieldRightMouseDown(at);
                var items = opened ? popupMenu?.Items?.ToList() : null;
                map.Append(opened ? 'O' : '.');
                if (opened && (best == null || at.Y < bestAt.Y)) { best = items; bestAt = at; }
            }
            map.Append(r < 6 ? '/' : "");
        }
        Print($"live: leftover tomb screen rect {lo} to {hi}, centre {centre}, opens (rows top to bottom) {map}");
        if (best == null) return null;
        Print($"live: leftover tomb click kept at {bestAt}");
        return OnFieldRightMouseDown(bestAt) ? popupMenu?.Items : null;
    }

    /// <summary>The open beauty shop's worn edit item and the colour its preview wears.</summary>
    public string BeautyEditColorScripted()
    {
        if (beautyFlow.Current is not { } c || c.Customize is not { EditItemId: not 0 } cu) return "no edit item";
        var item = (cu as Ms2.Ui.Hud.BeautyCustomize)?.WornEditItem();
        if (item == null) return $"item {cu.EditItemId}: not worn";
        var k = item.Color;
        return $"item {cu.EditItemId}: dyed {k.IsDyed} primary {k.Primary} palette {k.PaletteId}";
    }

    /// <summary>The open beauty shop's guide movie: the movie the host plays, whether it has a picture, and the colour spread
    /// (luma standard deviation, 0..255) and distinct-colour count of the window pixels under its box; a blank box reads 0 / 1.</summary>
    public string BeautyGuideVideoScripted()
    {
        var v = beautyGuideVideo;
        if (v == null || !IsInstanceValid(v)) return "no guide video host";
        var p = v.Player;
        string head = $"movie '{p.MovieName}', playing {p.Playing}, frame {p.HasFrame}, drawn {v.Visible}, at {p.Time:F1} s";
        if (!v.Visible || !p.HasFrame) return head;
        var xf = v.GetGlobalTransformWithCanvas();
        var a = xf * p.Position; var b = xf * (p.Position + p.Size);
        var img = GetViewport().GetTexture().GetImage();
        var shown = GetViewport().GetVisibleRect().Size;   // the image is the screen's while the UI is drawn there
        if (shown.X > 0 && shown.Y > 0) { var px = new Vector2(img.GetWidth() / shown.X, img.GetHeight() / shown.Y); a *= px; b *= px; }
        int x0 = Mathf.Clamp((int)Mathf.Min(a.X, b.X), 0, img.GetWidth() - 1), x1 = Mathf.Clamp((int)Mathf.Max(a.X, b.X), 1, img.GetWidth());
        int y0 = Mathf.Clamp((int)Mathf.Min(a.Y, b.Y), 0, img.GetHeight() - 1), y1 = Mathf.Clamp((int)Mathf.Max(a.Y, b.Y), 1, img.GetHeight());
        double sum = 0, sum2 = 0; int n = 0;
        var colors = new System.Collections.Generic.HashSet<uint>();
        for (int y = y0; y < y1; y += 2)
            for (int x = x0; x < x1; x += 2)
            {
                var c = img.GetPixel(x, y);
                double l = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) * 255;
                sum += l; sum2 += l * l; n++;
                colors.Add(c.ToRgba32() >> 4 & 0x0fff0fff);
            }
        double mean = n > 0 ? sum / n : 0, sd = n > 0 ? System.Math.Sqrt(System.Math.Max(0, sum2 / n - mean * mean)) : 0;
        return $"{head}, box ({x0},{y0})-({x1},{y1}), luma mean {mean:F1} sd {sd:F1}, {colors.Count} colours";
    }

    static void Print(string s) => GD.Print(s);
}
#endif
