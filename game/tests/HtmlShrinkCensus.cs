using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless census (res://tests/html_shrink_census.tscn, needs the game data) of the text fields the movies shrink to
/// their box (TextFieldEx.setTextAutoSize(field, TEXTAUTOSZ_SHRINK)). Args after --: --sites FILE (tab separated:
/// movie, the shrunk field's instance name, its vertical align from the movie's own setVerticalAlign or "none", "html"
/// when the movie sets that name's htmlText else "text"), --out FILE; windowed only: --shots DIR (a shot of each box),
/// --only movie:symbol:initial|long|paras,... and --scale S (the cases taken). A field is html when its symbol is or the
/// movie sets its htmlText. Each text symbol placed under one of those names in its movie is built as a script field
/// with the shrink and the align, under a layer scaled 1 (1280x720) and 1.5 (1920x1080), once with its own initial text
/// (translated) and once with a text about twice what its box holds, and once with three short paragraphs (plain fields
/// too: "lines" counts them). Per field and case it writes the lines laid out and drawn, the last drawn line's bottom
/// (its client line box) against the box's bottom, and how far a centred line's centre is off the box's. The summary
/// counts the html fields with a line hidden, a last line below the box, or a centred line more than 2 units off, apart
/// from the texts held at the 6 px line ("clamped") and the fields whose line count differs from their label's
/// ("lines"). Quits with 0.
/// </summary>
public partial class HtmlShrinkCensus : Node
{
    const string Words = "Lock the item to keep it safe from being sold, dismantled or traded by mistake. ";

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"html shrink census: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static IEnumerable<(string Id, JsonObject Sym, string Name)> Placed(JsonObject layout, HashSet<string> names)
    {
        var syms = Ms2.Swf.LayoutSymbols.Of(layout["symbols"]);
        var seen = new HashSet<string>();
        IEnumerable<JsonNode> Timelines()
        {
            if (layout["root"] is { } r) yield return r;
            foreach (var kv in syms) if (kv.Value?["timeline"] is { } t) yield return t;
        }
        foreach (var tl in Timelines())
            if (tl["children"] is JsonArray kids)
                foreach (var c in kids)
                {
                    string name = (string)c?["name"], id = c?["id"]?.ToString();
                    if (name == null || id == null || !names.Contains(name) || syms.Get(id) is not JsonObject s || (string)s["kind"] != "text") continue;
                    if (seen.Add(id + "/" + name)) yield return (id, s, name);
                }
    }

    async System.Threading.Tasks.Task Run()
    {
        string sites = null, outFile = null, shots = null;
        HashSet<string> only = null;
        float[] scales = { 1f, 1.5f };
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--sites") sites = args[i + 1];
            if (args[i] == "--out") outFile = args[i + 1];
            if (args[i] == "--shots") shots = args[i + 1];
            if (args[i] == "--only") only = new HashSet<string>(args[i + 1].Split(','));
            if (args[i] == "--scale") scales = new[] { float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture) };
        }
        var byMovie = new Dictionary<string, Dictionary<string, (string Valign, bool HtmlSet)>>();
        foreach (var line in File.ReadLines(sites))
            if (line.Split('\t') is [var mv, var name, var va, var set])
                (byMovie.TryGetValue(mv, out var d) ? d : byMovie[mv] = new())[name] = (va, set == "html");

        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var empty = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var player = new Ms2.Avm2.Flash.Player(rt, empty);
        player.Translate = key => assets.Str(key);
        player.Start();
        // the runtime's line metrics are the game fonts' (As3View installs them, as a dialog's view does in the game)
        new As3View(player, assets).Free();

        var rows = new List<string> { "movie\tname\tsymbol\thtml\tmultiline\twrap\talign\tvalign\ttext\tscale\tlines\tshown\tlastBottom\tboxBottom\tdx\tverdict\tnodeScale\tscaleInfo\tbox" };
        int fields = 0, htmlFields = 0, noLayout = 0;
        var bad = new Dictionary<string, int>();
        var badFields = new Dictionary<string, HashSet<string>>();
        void Count(string key, string field)
        {
            bad[key] = bad.GetValueOrDefault(key) + 1;
            (badFields.TryGetValue(key, out var s) ? s : badFields[key] = new()).Add(field);
        }

        foreach (var (movie, names) in byMovie.OrderBy(k => k.Key))
        {
            JsonObject layout;
            try { layout = assets.LoadLayout(movie.EndsWith(".gfx") ? movie[..^4] : movie); }
            catch { noLayout++; continue; }
            var scope = new UiScope(layout, assets);
            foreach (var (id, sym, name) in Placed(layout, new HashSet<string>(names.Keys)).ToList())
            {
                var t = sym["text"] as JsonObject;
                var (va, htmlSet) = names[name];
                bool html = htmlSet || ((bool?)t?["html"] ?? false), multi = (bool?)t?["multiline"] ?? false, wrap = (bool?)t?["wordWrap"] ?? false;
                string align = (string)t?["align"] ?? "left";
                fields++;
                if (html) htmlFields++;
                var b = sym["bounds"];
                double bw = (double?)b?["w"] ?? 0, bh = (double?)b?["h"] ?? 0, size = (double?)t?["size"] ?? 12;
                // about twice what the box holds: its lines at the font's size, each about 0.5 em a character
                int chars = (int)Math.Clamp(2 * (bw / (size * 0.5)) * Math.Max(1, Math.Floor(bh / (size * 1.2))), 20, 2000);
                string stress = string.Concat(Enumerable.Repeat(Words, chars / Words.Length + 1))[..chars];
                foreach (var which in new[] { "initial", "long", "paras" })
                    foreach (float scale in scales)
                    {
                        if (only != null && !only.Contains($"{movie}:{id}:{which}")) continue;
                        var layer = new Node2D { Scale = new Vector2(scale, scale) };
                        AddChild(layer);
                        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
                        tf.Symbol = sym;
                        tf.FromSymbol(sym);
                        if (which == "long") { if (html) tf.htmlText = stress; else tf.text = stress; }
                        // three short paragraphs: html content keeps CR and LF breaks (condenseWhite off), a plain text its own CR
                        if (which == "paras") { if (html) tf.htmlText = "One\rTwo\nThree"; else tf.text = "One\nTwo\nThree"; }
                        if (string.IsNullOrWhiteSpace(tf.text)) { layer.QueueFree(); continue; }
                        tf.TextAutoSize = "shrink";
                        if (va != "none") tf.VerticalAlign = va;
                        var ft = new FieldText(tf, scope);
                        if (shots != null)
                        {
                            // windowed: the box drawn 40 px in from the window's corner on a plain backing of its size
                            layer.Position = new Vector2(40 - (float)tf.Box.X * scale, 40 - (float)tf.Box.Y * scale);
                            layer.AddChild(new ColorRect { Color = new Color(0.25f, 0.25f, 0.28f), Position = new Vector2((float)tf.Box.X, (float)tf.Box.Y), Size = new Vector2((float)tf.Box.W, (float)tf.Box.H) });
                        }
                        layer.AddChild(ft);
                        await Frames(2);
                        ft.Sync();
                        string row = $"{movie}\t{name}\t{id}\t{html}\t{multi}\t{wrap}\t{align}\t{va}\t{which}\t{scale}";
                        if (ft.Node?.Label is not { } label) { rows.Add(row + "\t\t\t\t\t\tno label"); layer.QueueFree(); continue; }
                        var node = ft.Node;
                        var all = node.Layout();
                        var shown = node.ShownLines();
                        var toField = ft.GetGlobalTransform().AffineInverse() * label.GetGlobalTransform();
                        double bottom = tf.Box.Y + tf.Box.H, centre = tf.Box.X + tf.Box.W / 2, lastBottom = double.NaN, dx = 0;
                        foreach (var l in shown)
                        {
                            var (top, bot) = node.ClientLineBox(l);
                            var a = toField * new Vector2(l.LabelX + l.Dx, top);
                            var z = toField * new Vector2(l.LabelX + l.Dx + l.Width.Width, bot);
                            lastBottom = z.Y;
                            if (label.HorizontalAlignment == HorizontalAlignment.Center && !string.IsNullOrWhiteSpace(l.Text))
                                dx = Math.Max(dx, Math.Abs((a.X + z.X) / 2 - centre));
                        }
                        if (shots != null)
                        {
                            await Frames(2);
                            var img = GetViewport().GetTexture().GetImage();
                            var rect = new Rect2I(0, 0, (int)(tf.Box.W * scale) + 80, (int)(tf.Box.H * scale) + 80).Intersection(new Rect2I(Vector2I.Zero, img.GetSize()));
                            Directory.CreateDirectory(shots);
                            img.GetRegion(rect).SavePng(Path.Combine(shots, $"{movie[..^4]}-{id}-{which}-{scale}.png"));
                        }
                        var verdicts = new List<string>();
                        // a shrunk text has room for every line (DocView::Format scales it until it fits, sfr_render_03b.cpp:2282+),
                        // unless the scale stopped at the 6 px line (GFX_MIN_LINE_HEIGHT_FOR_AUTOSIZE): then the client's lines
                        // overflow too. "lines": the field counts other lines than its label lays out (not a pitch case).
                        bool clamped = node.Scale.Y < 1 && node.Scale.Y * TextMeasure.LineHeight(tf.FontClass, tf.FontSize, 0) <= 6.05;
                        if (node.NumLines != all.Count) verdicts.Add("lines");
                        else if (clamped) verdicts.Add("clamped");
                        else
                        {
                            if (shown.Count < all.Count) verdicts.Add("hidden");
                            if (lastBottom > bottom + 0.5) verdicts.Add("below");
                        }
                        if (dx > 2) verdicts.Add("offcentre");
                        string v = verdicts.Count == 0 ? "ok" : string.Join(",", verdicts);
                        rows.Add(row + $"\t{all.Count}\t{shown.Count}\t{lastBottom:0.0}\t{bottom:0.0}\t{dx:0.0}\t{v}\t{node.Scale.Y:0.###}\t{ft.DebugScaleInfo()}\t{tf.Box.Y:0.#}+{tf.Box.H:0.#}");
                        if (html || which == "paras")
                            foreach (var k in verdicts) Count($"{which}/{(html ? "" : "plain/")}{scale}/{k}", $"{movie}:{name}");
                        layer.RemoveChild(ft);
                        ft.QueueFree();
                        layer.QueueFree();
                    }
            }
        }
        File.WriteAllLines(outFile, rows);
        GD.Print($"html shrink census: movies {byMovie.Count} (no layout {noLayout}), shrunk text fields {fields}, html {htmlFields}");
        foreach (var k in bad.Keys.OrderBy(k => k))
            GD.Print($"html shrink census: {k} cases {bad[k]} fields {badFields[k].Count}");
        GD.Print("html shrink census: done");
        GetTree().Quit(0);
    }
}
