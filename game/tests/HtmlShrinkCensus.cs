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
/// when the movie sets that name's htmlText else "text", and optionally "w=N": the width the script gives the field before the
/// shrink; the name may be a path, see Placed: the census of the shrink sites on a script's locals and arguments), --out FILE,
/// --plain (the summary counts the plain fields' cases too); windowed only: --shots DIR (a shot of each box),
/// --only movie:symbol:initial|long|paras,... and --scale S (the cases taken), --check (with --only: quits with 1 unless each
/// listed case is taken and "ok" at each scale; the pitch cases are uimainplayerinfo.gfx:397:initial|long,
/// uiitemenchantdialog.gfx:228:initial (225 on GMS2 data) and uitimeruneventdialog.gfx:48:long). A field is html when its symbol is or the
/// movie sets its htmlText. Each text symbol placed under one of those names in its movie is built as a script field
/// with the shrink and the align, under a layer scaled 1 (1280x720) and 1.5 (1920x1080), once with its own initial text
/// (translated) and once with a text about twice what its box holds, and once with three short paragraphs (plain fields
/// too: "lines" counts them). Per field and case it writes the lines laid out and drawn, the last drawn line's bottom
/// (its client line box) against the box's bottom, and how far a centred line's centre is off the client's (the box's
/// centre less half the scaled right margin, or the text rect's left edge for a line wider than the rect). The summary counts the html fields with a line hidden, a last line below
/// the box, or a centred line more than 2 units off, apart from the texts held at the 6 px line ("clamped") and the
/// fields whose line count differs from their label's ("lines"). Quits with 0 (see --check).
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

    /// <summary>The text symbols placed under each name: an instance name on any timeline of the movie, a dotted path (its
    /// first name on any timeline, each next one on the timeline of the symbol before: a script's this.m_a.m_b) or
    /// "@Class.path" (from the symbols linked to Class, by its last name segment, in the movie or its library: a clip the
    /// script makes from a library class; a class without a symbol, the document class, starts the rest of the path on any
    /// timeline; "#..." after a path only tells two sites of one field apart). A library symbol's id is "library key:id".</summary>
    static IEnumerable<(string Id, JsonObject Sym, string Name)> Placed(JsonObject layout, IEnumerable<string> names)
    {
        var scopes = new List<(string Key, Ms2.Swf.LayoutSymbols Syms)> { ("", Ms2.Swf.LayoutSymbols.Of(layout["symbols"])) };
        if (layout["library"] is JsonObject lib)
            foreach (var (key, node) in lib)
                if (Ms2.Swf.LayoutSymbols.Of(node?["symbols"]) is { } ls) scopes.Add((key + ":", ls));
        // a class name ending in * takes every class it starts (a script's getDefinitionByName("prefix" + n))
        static bool Is(string c, string want) => c != null && (want.EndsWith('*') ? c[(c.LastIndexOf('.') + 1)..].StartsWith(want[..^1]) : c == want || c.EndsWith("." + want));
        static IEnumerable<(string Name, string Id)> Kids(JsonNode tl)
        {
            if (tl?["children"] is JsonArray kids)
                foreach (var c in kids)
                    if ((string)c?["name"] is { } n && c["id"]?.ToString() is { } id) yield return (n, id);
        }
        var seen = new HashSet<string>();
        foreach (var name in names)
        {
            var path = name.Split('#')[0].Split('.');
            var cur = new List<(int S, string Id)>();
            if (path[0].StartsWith('@'))
                for (int s = 0; s < scopes.Count; s++)
                    if (scopes[s].Syms != null)
                        foreach (var n in scopes[s].Syms.Named)
                            if (Is(n.Class, path[0][1..]) || Is(n.Export, path[0][1..])) cur.Add((s, n.Id.ToString()));
            // a class with no symbol of its own (the movie's document class: its members are on the root) takes the rest of the path
            if (path[0].StartsWith('@') && cur.Count == 0 && path.Length > 1) path = path[1..];
            if (!path[0].StartsWith('@') && scopes[0].Syms != null)
            {
                foreach (var (n, id) in Kids(layout["root"])) if (n == path[0]) cur.Add((0, id));
                foreach (var kv in scopes[0].Syms)
                    foreach (var (n, id) in Kids(kv.Value?["timeline"])) if (n == path[0]) cur.Add((0, id));
            }
            for (int i = 1; i < path.Length; i++)
            {
                string want = path[i];
                cur = cur.SelectMany(c => Kids(scopes[c.S].Syms.Get(c.Id)?["timeline"]).Where(k => k.Name == want).Select(k => (c.S, k.Id))).Distinct().ToList();
            }
            foreach (var (s, id) in cur.Distinct())
                if (scopes[s].Syms.Get(id) is JsonObject sym && (string)sym["kind"] == "text" && seen.Add(scopes[s].Key + id + "/" + name))
                    yield return (scopes[s].Key + id, sym, name);
        }
    }

    async System.Threading.Tasks.Task Run()
    {
        string sites = null, outFile = null, shots = null;
        HashSet<string> only = null;
        bool check = OS.GetCmdlineUserArgs().Contains("--check");
        var failed = new List<string>();
        var taken = new HashSet<string>();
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
        if (sites == null || outFile == null)
        {
            GD.Print("html shrink census: SKIPPED, a census by hand: it needs --sites FILE and --out FILE");
            GetTree().Quit(0);
            return;
        }
        bool plain = args.Contains("--plain");
        var byMovie = new Dictionary<string, Dictionary<string, (string Valign, bool HtmlSet, double Width)>>();
        foreach (var line in File.ReadLines(sites))
            if (line.Split('\t') is [var mv, var name, var va, var set, .. var more])
                (byMovie.TryGetValue(mv, out var d) ? d : byMovie[mv] = new())[name] = (va, set == "html",
                    more is [var w, ..] && w.StartsWith("w=") ? double.Parse(w[2..], System.Globalization.CultureInfo.InvariantCulture) : 0);

        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var empty = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var player = new Ms2.Avm2.Flash.Player(rt, empty);
        player.Translate = key => assets.Str(key);
        player.Start();
        // the runtime's line metrics are the game fonts' (As3View installs them, as a dialog's view does in the game)
        new As3View(player, assets).Free();

        var rows = new List<string> { "movie\tname\tsymbol\thtml\tmultiline\twrap\talign\tvalign\ttext\tscale\tlines\tshown\tlastBottom\tboxBottom\tdx\tverdict\tnodeScale\tscaleInfo\tbox\tmargins" };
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
            foreach (var (id, sym, name) in Placed(layout, names.Keys).ToList())
            {
                var t = sym["text"] as JsonObject;
                var (va, htmlSet, width) = names[name];
                bool html = htmlSet || ((bool?)t?["html"] ?? false), multi = (bool?)t?["multiline"] ?? false, wrap = (bool?)t?["wordWrap"] ?? false;
                string align = (string)t?["align"] ?? "left";
                fields++;
                if (html) htmlFields++;
                var b = sym["bounds"];
                double bw = width > 0 ? width : (double?)b?["w"] ?? 0, bh = (double?)b?["h"] ?? 0, size = (double?)t?["size"] ?? 12;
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
                        if (width > 0) tf.Box = new RectD(tf.Box.X, tf.Box.Y, width, tf.Box.H);
                        if (which == "long") { if (html) tf.htmlText = stress; else tf.text = stress; }
                        // three short paragraphs: html content keeps CR and LF breaks (condenseWhite off), a plain text its own CR
                        if (which == "paras") { if (html) tf.htmlText = "One\rTwo\nThree"; else tf.text = "One\nTwo\nThree"; }
                        if (string.IsNullOrWhiteSpace(tf.text)) { layer.QueueFree(); continue; }
                        tf.TextAutoSize = "shrink";
                        if (va != "none") tf.VerticalAlign = va;
                        var ft = new FieldText(tf, scope);
                        if (shots != null)
                        {
                            // windowed: the box drawn 40 px in from the window's corner on a plain light backing of its size (the
                            // dialogs' dark text colours, #404040 here, vanish on a dark one)
                            layer.Position = new Vector2(40 - (float)tf.Box.X * scale, 40 - (float)tf.Box.Y * scale);
                            layer.AddChild(new ColorRect { Color = new Color(0.93f, 0.91f, 0.86f), Position = new Vector2((float)tf.Box.X, (float)tf.Box.Y), Size = new Vector2((float)tf.Box.W, (float)tf.Box.H) });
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
                        // a centred line after the text auto size: its width holds the right margin and it is centred in the
                        // whole text rect (NeedRecenterLines, sfr_render_03b.cpp:1656-1660, :2556-2571), the left margin not counted
                        double bottom = tf.Box.Y + tf.Box.H, lastBottom = double.NaN, dx = 0;
                        foreach (var l in shown)
                        {
                            var (top, bot) = node.ClientLineBox(l);
                            var a = toField * new Vector2(l.LabelX + l.Dx, top);
                            var z = toField * new Vector2(l.LabelX + l.Dx + l.Width.Width, bot);
                            lastBottom = z.Y;
                            if (label.HorizontalAlignment == HorizontalAlignment.Center && !string.IsNullOrWhiteSpace(l.Text))
                            {
                                // the line's width less its trailing spaces (LineWidthWithoutTrailingSpaces) is what the client centres;
                                // a line wider than the rect starts at its left edge (Max(0, ...), :2566-2571)
                                double rect = tf.Box.W - 4, w = toField.BasisXform(new Vector2((float)node.ClientLineWidth(l), 0)).X + tf.MarginRight * node.Scale.Y;
                                dx = Math.Max(dx, Math.Abs(a.X - (tf.Box.X + 2 + Math.Max(0, (rect - w) / 2))));
                            }
                        }
                        if (shots != null)
                        {
                            await Frames(2);
                            var img = GetViewport().GetTexture().GetImage();
                            // the window's pixels per canvas unit (the canvas items stretch of a window above 1280x720)
                            float k = img.GetWidth() / GetViewport().GetVisibleRect().Size.X;
                            var rect = new Rect2I(0, 0, (int)(((float)tf.Box.W * scale + 120) * k), (int)(((float)tf.Box.H * scale + 120) * k)).Intersection(new Rect2I(Vector2I.Zero, img.GetSize()));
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
                        taken.Add($"{movie}:{id}:{which}");
                        if (verdicts.Count != 0) failed.Add($"{movie}:{id}:{which}/{scale} {v}");
                        rows.Add(row + $"\t{all.Count}\t{shown.Count}\t{lastBottom:0.0}\t{bottom:0.0}\t{dx:0.0}\t{v}\t{node.Scale.Y:0.###}\t{ft.DebugScaleInfo()}\t{tf.Box.Y:0.#}+{tf.Box.H:0.#}\t{tf.MarginLeft:0.#}/{tf.MarginRight:0.#}");
                        if (html || which == "paras" || plain)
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
        if (check && only != null)
        {
            failed.AddRange(only.Where(c => !taken.Contains(c)).Select(c => c + " not taken"));
            foreach (var f in failed) GD.Print("html shrink census: FAIL " + f);
            GD.Print($"html shrink census: check {(failed.Count == 0 ? "OK" : "FAIL")} {only.Count} cases");
            GetTree().Quit(failed.Count == 0 ? 0 : 1);
            return;
        }
        GetTree().Quit(0);
    }
}
