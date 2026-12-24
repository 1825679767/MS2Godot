using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// One line of text as the native windows write it (<see cref="TextPainter"/>) beside the same line in a movie's text field
/// (<see cref="FieldText"/>), res://tests/native_text_line.tscn: Latin, Korean, Thai, Japanese, Chinese and mixed lines in the
/// interface's fonts, plain, with a drop shadow and with an outline, at a window's size of 100, 150 and 200 percent, at the larger
/// text size and shrunk again to a narrow field. Every pair stands at the same part of a pixel, so the two have to be the same
/// picture. <c>-- --out DIR</c> gets a picture per page. Quits with 1 when a line stands on another height, more than a pixel aside, or
/// when more than a twentieth of its box differs clearly.
/// </summary>
public partial class NativeTextLineCheck : Node2D
{
    static readonly Color Back = new(0.2f, 0.3f, 0.25f);
    const float W = 300, H = 30;

    static readonly (string Name, string Text)[] Lines =
    {
        ("latin", "Quick gyp 0123, jumps! (AV)"),
        ("korean", "\uac00\ub098\ub2e4 \uba54\uc774\ud50c \uc2dc\uc804 \uc911"),
        ("thai", "\u0e01\u0e33\u0e25\u0e31\u0e07\u0e23\u0e48\u0e32\u0e22 \u0e17\u0e35\u0e48\u0e19\u0e35\u0e48"),
        ("japanese", "\u30b9\u30ad\u30eb\u3092\u4f7f\u7528\u4e2d"),
        ("chinese", "\u6b63\u5728\u65bd\u653e\u6280\u80fd"),
        ("latin and korean", "Lv. 50 \uba54\uc774\ud50c (x3)"),
        ("latin and thai", "Lv. 50 \u0e17\u0e35\u0e48 (x3)"),
        ("korean and thai", "\uac00\ub098 \u0e17\u0e35\u0e48\u0e19\u0e35\u0e48"),
        ("digits", "1,234,567"),
        ("a sign no game font has", "\u2605 Star \u2192 2"),
    };

    static readonly (string Name, JsonArray Filters)[] Ways =
    {
        ("plain", null),
        ("shadow", new JsonArray(new JsonObject { ["type"] = "dropShadow", ["color"] = "#000000ff", ["blurX"] = 0.0, ["blurY"] = 0.0, ["angle"] = 0.785, ["distance"] = 1.0, ["strength"] = 1.0 })),
        ("outline", new JsonArray(new JsonObject { ["type"] = "glow", ["color"] = "#201008ff", ["blurX"] = 3.0, ["blurY"] = 3.0, ["strength"] = 10.0 })),
    };

    sealed partial class Painted : Node2D
    {
        public TextPainter Painter;
        public PaintStyle Style;
        public string Text;
        public Rect2 Field;
        DrawLayer layer;
        // as a window does it: into an item of its own, outside of the engine's drawing
        public override void _Ready()
        {
            layer = new DrawLayer(GetCanvasItem(), 0);
            Painter.Follow(this);
            var on = Painter.Fits(Style, Text, Field, Vector2.One) ? layer.Id : layer.Cut(TextPainter.TextRect(Field, Vector2.One));
            Painter.Draw(on, Style, Text, Field, Vector2.Zero, Vector2.One, Style.Color, layer.Pages);
            TextPainter.End();
        }
        public override void _ExitTree() => layer.Free();
    }

    readonly List<string> fails = new();
    int worst, pairs, off;

    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails.Take(40)) GD.Print($"native text line: FAIL {f}");
        GD.Print($"native text line: {(fails.Count == 0 ? "PASS" : "FAIL")}, {pairs} lines, {off} stand off, at most {worst} pixels differ clearly, {fails.Count} failure(s)");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        GetTree().Root.Size = new Vector2I(1920, 1080);
        GetTree().Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;     // a unit is a pixel here
        RenderingServer.SetDefaultClearColor(Back);
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var scope = new UiScope(layout, assets);
        new Ms2.Avm2.Flash.Player(rt, layout).Start();
        foreach (int text in new[] { 100, 150 })
            foreach (float zoom in new[] { 1f, 1.5f, 2f })
                foreach (string font in new[] { "$Font_SD_Neo_1", "$Font_SD_Neo_3" })
                    foreach (var way in Ways)
                    {
                        // a narrow field shows what a larger text does that no longer fits: it is drawn smaller again
                        await Page(rt, scope, assets, text, zoom, font, way.Name, way.Filters, W);
                        // the interface drawn at the pixels of a larger screen: the engine rasters the glyphs larger
                        if (text == 100)
                        {
                            GetViewport().OversamplingOverride = 1.5f;
                            await Page(rt, scope, assets, text, zoom, font, way.Name, way.Filters, W);
                            GetViewport().OversamplingOverride = 0;
                        }
                        if (text > 100 && zoom != 1.5f) await Page(rt, scope, assets, text, zoom, font, way.Name, way.Filters, 110);
                    }
    }

    async Task Page(Runtime rt, UiScope scope, UiAssets assets, int text, float zoom, string font, string way, JsonArray filters, float width)
    {
        Settings.TextSize = text;
        var hold = new Node2D { Scale = new Vector2(zoom, zoom) };
        AddChild(hold);
        var painter = new TextPainter(assets);
        var rows = new List<(string Name, Rect2I Movie, Rect2I Ours)>();
        int col = 0, row = 0;
        var rooms = new List<Node>();
        foreach (float size in new[] { 11f, 12f, 14f, 18f })
            foreach (var (name, line) in Lines)
            {
                var def = new JsonObject { ["fontClass"] = font, ["size"] = (double)size, ["color"] = "#ffe0a0ff", ["align"] = row % 3 == 0 ? "left" : row % 3 == 1 ? "center" : "right",
                    ["initial"] = "", ["multiline"] = false, ["wordWrap"] = false, ["html"] = false, ["readOnly"] = true };
                var cell = new Vector2I((int)((W + 10) * 2 * zoom), (int)((H + 14) * zoom));
                if ((row + 1) * cell.Y > 1080) { row = 0; col++; }
                if ((col + 1) * cell.X > 1920) { await Judge(); col = row = 0; }
                var at = new Vector2I(col * cell.X, row * cell.Y + (int)(8 * zoom));
                var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
                var symbol = new JsonObject { ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = (double)width, ["h"] = (double)H }, ["text"] = def };
                tf.Symbol = symbol;
                tf.FromSymbol(symbol);
                tf.PlaceFilters = filters;
                tf.width = width;
                tf.height = H;
                tf.text = line;
                var movie = new FieldText(tf, scope) { Position = (Vector2)at / zoom };
                hold.AddChild(movie);
                float grown = text == 100 ? 1 : Ms2.Ui.Accessibility.TextSizePolicy.ComputeScale(text, size, width, H, assets.LineRatios(font).Height, false, false, false, false, "", "t", 1);
                var style = new PaintStyle(def, filters);
                var ours = new Painted { Painter = painter, Style = grown > 1.001f ? style.Sized(grown) : style, Text = line, Field = new Rect2(0, 0, width, H),
                    Position = (Vector2)at / zoom + new Vector2((W + 10), 0) };
                hold.AddChild(ours);
                rooms.Add(movie); rooms.Add(ours);
                Vector2I up = new(0, (int)(8 * zoom)), room = new((int)((width + 6) * zoom), cell.Y);
                rows.Add(($"{name}, {font} {size}, {way}, window {zoom * 100:0} %, raster {GetViewport().GetOversampling()}, text {text} %, field {width:0}", new Rect2I(at - up, room),
                    new Rect2I(at - up + new Vector2I((int)((W + 10) * zoom), 0), room)));
                row++;
            }
        await Judge();
        RemoveChild(hold);
        hold.QueueFree();

        async Task Judge()
        {
            await Frames(4);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var all = GetViewport().GetTexture().GetImage();
            all.Convert(Image.Format.Rgb8);
            if (Arg("--out") is { } dir) all.SavePng($"{dir}/{text}-{zoom * 100:0}-{GetViewport().GetOversampling() * 100:0}-{font[^1]}-{way}-{width:0}.png");
            foreach (var (name, a, b) in rows)
            {
                using var p = all.GetRegion(a);
                using var q = all.GetRegion(b);
                pairs++;
                byte[] u = p.GetData(), v = q.GetData();
                int apart = 0;
                for (int i = 0; i + 2 < u.Length; i += 3)
                    if (Math.Max(Math.Abs(u[i] - v[i]), Math.Max(Math.Abs(u[i + 1] - v[i + 1]), Math.Abs(u[i + 2] - v[i + 2]))) > 24) apart++;
                worst = Math.Max(worst, apart);
                Rect2I m = Ink(u, a.Size), n = Ink(v, b.Size);
                if (m.Size.X == 0 || n.Size.X == 0) { fails.Add($"{name}: nothing is written, {m} and {n}"); continue; }
                bool same = m.Position.Y == n.Position.Y && m.End.Y == n.End.Y && Math.Abs(m.Position.X - n.Position.X) <= 1 && Math.Abs(m.End.X - n.End.X) <= 1;
                if (!same) off++;
                // a centred line of a larger window may stand half a pixel aside, which changes the edges of its letters only
                if (!same || apart > Math.Max(12, m.Area / 20)) fails.Add($"{name}: {apart} pixels differ, the movie's text covers {m}, ours {n}");
            }
            rows.Clear();
            foreach (var r in rooms) { hold.RemoveChild(r); r.QueueFree(); }
            rooms.Clear();
        }
    }

    static Rect2I Ink(byte[] p, Vector2I size)
    {
        int l = size.X, t = size.Y, r = -1, b = -1;
        for (int y = 0, i = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++, i += 3)
            {
                if (Math.Abs(p[i] - Back.R8) + Math.Abs(p[i + 1] - Back.G8) + Math.Abs(p[i + 2] - Back.B8) < 60) continue;
                (l, t, r, b) = (Math.Min(l, x), Math.Min(t, y), Math.Max(r, x), Math.Max(b, y));
            }
        return r < 0 ? default : new Rect2I(l, t, r - l + 1, b - t + 1);
    }
}
