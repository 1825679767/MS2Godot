using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/house_mark_line.tscn, needs a display and the game data): the sale sign mark's dashed line
/// (GitHub issue #138) drawn frame by frame through its open and close. The line grows under a morph-shape clip mask
/// (DefineMorphShape 51/54 on open, 56/57 on close, MorphInterpolator::ReadEdge @0x14262c600); per frame, no line pixel is
/// drawn above the mask's top outside the address panel's rows (the line sits behind the panel), and while it grows the
/// line is drawn between the mask's top (or the panel's bottom) and the icon.
/// MS2_SHOT_DIR set: each frame's crop around the mark is written there (f01.png ...). Quits with 0 when all hold, else 1.
/// </summary>
public partial class HouseMarkLineCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try
        {
            // mid grey like the plot under the sign: the strip's dashes are black at 31-51 % alpha (UIHouseMark_I1.dds, bitmap 52),
            // so they show as darker pixels and are invisible on black
            RenderingServer.SetDefaultClearColor(new Color(Grey, Grey, Grey));
            var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
            var model = new UiModel(GameTables.Shared(assets.Packs, assets.Language)) { HasLocalPlayer = true };
            var pc = new Vec3(0, 0, 1000);
            var c = new HouseMarkController
            {
                TickMs = () => 0, PcPosition = () => pc, Project = _ => (640f, 520f), IconState = _ => (1, 0), SaleState = _ => (4, 1000),
                Address = _ => new HouseMarkController.AddressArgs(0, "Map", "", "1,000", "", "For sale"), PlaySound = _ => { },
            };
            var movie = new MovieDialog(assets, c, model, new Vector2(1280, 720));
            movie.View.AutoPlay = false;
            AddChild(movie);
            c.Add(5, new Vec3(300, 0, 1000), true);
            await Frames(2);
            movie.Step(10);
            for (int i = 0; i < 6; i++) { c.Tick(); movie.Step(1); }
            var h = movie.Host;
            var m = c.Marks[5];
            var line = (AsMovieClip)h.Get(m.Clip, "m_lineEffect");
            var pop = (AsMovieClip)h.Get(m.Clip, "m_popup");
            var inner = (AsDisplayObject)h.Get(pop, "m_popup");
            var strip = line.Children.First(k => k.ClipDepth == null);
            var sb = strip.Matrix.Apply(strip.LocalBounds());
            double sx = sb.X + sb.W / 2;
            string dir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
            int shot = 0;

            double MaskTop()
            {
                var mk = line.Children.First(k => k.ClipDepth != null);
                double t = mk is AsMorphShape mo ? mo.Ratio : 0, top = double.NaN;
                if (mk.Symbol?["paths"] is JsonArray ps)
                    foreach (var pp in ps)
                    {
                        var a = (JsonArray)pp!["pts"]!;
                        var b = t != 0 ? pp["to"] as JsonArray : null;
                        for (int i = 1; i < a.Count; i += 2)
                        {
                            double y = (double)a[i]! + (b == null ? 0 : ((double)b[i]! - (double)a[i]!) * t);
                            top = double.IsNaN(top) ? y : Math.Min(top, y);
                        }
                    }
                return double.IsNaN(top) ? top : mk.Matrix.Apply(0, top).Y;
            }

            async System.Threading.Tasks.Task Frame(string at, bool growing)
            {
                await Frames(2);
                var img = GetViewport().GetTexture().GetImage();
                var xf = GetViewport().GetFinalTransform() * movie.View.GetGlobalTransformWithCanvas();
                Vector2 Px(double x, double y) { var (gx, gy) = line.LocalToGlobal(x, y); return xf * new Vector2((float)gx, (float)gy); }
                bool Lit(double y)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var p = Px(sx + dx, y);
                        if (p.X < 0 || p.Y < 0 || p.X >= img.GetWidth() || p.Y >= img.GetHeight()) continue;
                        var k = img.GetPixel((int)p.X, (int)p.Y);
                        if (k.R + k.G + k.B < 3 * Grey - 0.15f) return true;
                    }
                    return false;
                }
                int f = line.currentFrame;
                double top = MaskTop();
                bool shown = pop.visible && inner.visible;
                var r = inner.getBounds(line);
                double panelTop = shown ? r.y : double.PositiveInfinity, panelBottom = shown ? r.y + r.height : double.NegativeInfinity;
                // the line is drawn behind the panel (child 0 vs 6), so inside the panel's rows it may show through the
                // fading panel as in the client; everywhere else above the mask top no line pixel is drawn
                double limit = double.IsNaN(top) ? 147 : Math.Min(top, 147);
                for (double y = -40; y < limit - 1.5; y += 1)
                {
                    if (y >= panelTop - 2 && y <= panelBottom + 2) continue;
                    if (Lit(y)) { fails.Add($"{at} frame {f}: line drawn at y {y:0} above the mask top {top:0.#} (panel {panelTop:0.#}..{panelBottom:0.#})"); break; }
                }
                if (growing && !double.IsNaN(top))
                {
                    double from = Math.Max(top, panelBottom) + 2;
                    bool any = false;
                    for (double y = from; y < 145 && !any; y += 1) any = Lit(y);
                    // a dash and a gap are 15 units together: a shorter stretch may fall in a gap
                    if (from < 128 && !any) fails.Add($"{at} frame {f}: no line drawn between y {from:0} and the icon");
                }
                GD.Print($"house mark line: {at} frame {f} mask top {top:0.##} panel top {panelTop:0.##} alpha {inner.alpha:0.##}");
                if (dir != null)
                {
                    var a = Px(-150, -40);
                    var b = Px(150, 160);
                    var rect = new Rect2I((int)a.X, (int)a.Y, (int)(b.X - a.X), (int)(b.Y - a.Y)).Intersection(new Rect2I(0, 0, img.GetWidth(), img.GetHeight()));
                    img.GetRegion(rect).SavePng(System.IO.Path.Combine(dir, $"f{++shot:00}.png"));
                }
            }

            h.Invoke(m.Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "rollOver" }));
            movie.View.Sync();
            await Frame("open", true);
            for (int i = 0; i < 20; i++) { movie.Step(1); await Frame("open", line.currentFrame < 19); }
            h.Invoke(m.Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "rollOut" }));
            movie.View.Sync();
            await Frame("close", false);
            for (int i = 0; i < 16; i++) { movie.Step(1); await Frame("close", false); }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"house mark line: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    const float Grey = 0.55f;

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
