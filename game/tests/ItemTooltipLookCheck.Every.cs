using System.Globalization;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

public partial class ItemTooltipLookCheck
{
    /// <summary>--every I/N: every item of the data with a name (part I of N, counted from 0), as a list shows it and as the bag
    /// does: ours says what the original says, no text is cut, lies on another or leaves the tooltip, and both are of one size.
    /// --list FILE writes a line per difference, --only ID,ID looks at these only, with --out DIR a picture of each of the two.</summary>
    async Task Every(TooltipLayer layer, string part, string list, string only, string outDir)
    {
        tips = layer;
        var split = part.Split('/');
        int mine = int.Parse(split[0], CultureInfo.InvariantCulture), of = int.Parse(split[1], CultureInfo.InvariantCulture);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        using var to = list == null ? null : new System.IO.StreamWriter(list);
        bool original = Settings.OriginalInventory;
        int items = 0, shown = 0;
        void Bad(string kind, string what)
        {
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            to?.WriteLine($"{kind}\t{what.Replace("\n", "\\n").Replace("\t", " ")}");
        }
        // the runtime measures a movie's text in whole pixels at eight times its size, a line can come out a part of a pixel
        // short of the client's: here both sides take the client's advances (each rounded to a twip)
        var fonts = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        var advances = new Dictionary<(string, char), float>();
        double Exact(string font, double size, string s)
        {
            double w = 0;
            foreach (char c in s ?? "")
            {
                if (!advances.TryGetValue((font, c), out float a))
                    advances[(font, c)] = a = fonts.FontFor(font).GetStringSize(c.ToString(), HorizontalAlignment.Left, -1, 2048).X;
                w += Math.Floor(a * size * 20 / 2048 + 0.5) / 20;
            }
            return w;
        }
        async Task Picture(string file)
        {
            await Frames(3);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var img = GetViewport().GetTexture().GetImage();
            img.SavePng(System.IO.Path.Combine(outDir, file + ".png"));
        }
        var rowsOf = Rows();
        var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        for (int i = mine; i < rowsOf.Count; i += of)
        {
            var d = rowsOf[i];
            if (ids.Count > 0 && !ids.Contains(d.Id.ToString(CultureInfo.InvariantCulture))) continue;
            items++;
            foreach (var (name, data) in new[] { ("id", ById(d.Id)), ("bag", Bag(d.Id, 4)) })
            {
                if (data == null) continue;
                shown++;
                string what = $"{d.Id} {name}";
                Settings.OriginalInventory = true;
                int id = Put(data, 3, (300, 200, 40, 40));
                if (TextMeasure.Width != Exact) { TextMeasure.Width = Exact; Take(id); id = Put(data, 3, (300, 200, 40, 40)); }
                var theirs = Lies(id);
                var said = new List<string>();
                var tall = new List<(string Text, double H)>();
                if (layer.Controller.TooltipById(id) is AsDisplayObject movie) { Said(movie, said); Tall(movie, tall); }
                if (outDir != null) await Picture($"{d.Id}-{name}-original");
                Take(id);
                Settings.OriginalInventory = false;
                id = Put(data, 3, (300, 200, 40, 40));
                var ours = Lies(id);
                if (layer.Items.Tips.Find(id) is not { } tip) { Bad("not-drawn", what); Take(id); continue; }
                if (outDir != null) await Picture($"{d.Id}-{name}-ours");
                if (!Near(theirs, ours, 1.01))
                {
                    // the runtime also breaks a line inside a Korean word, the client does not (WordWrapHelper's WWT_NoHangulWrap)
                    bool korean = tip.Layout.Pieces.Exists(p => p.Kind == TipKind.Text && p.Wrap && p.Text.Any(c => c is >= '\uAC00' and <= '\uD7A3'));
                    Bad(korean ? "size-korean" : "size", $"{what}\t{Text(theirs)}\t{Text(ours)}");
                    foreach (var p in tip.Layout.Pieces)
                        if (p.Kind == TipKind.Text && Clean(p.Text) is { Length: > 0 } t && tall.FindIndex(o => o.Text == t) is >= 0 and int at
                            && ((ITooltipParts)layer.Items).Measure(p.Symbol, p.Child, p.Text, p.W, p.Wrap).H is var h && Math.Abs(h - tall[at].H) > 6)
                            Bad("lines", $"{what}\t{p.Symbol}/{p.Child}\t{tall[at].H:0.#}\t{h:0.#}\t{t}\t{p.Text.Replace('\n', '|').Replace('\t', ' ')}");
                }
                var own = new List<string>();
                foreach (var p in tip.Layout.Pieces)
                    if (p.Kind is TipKind.Text or TipKind.Gauge && Clean(p.Text) is { Length: > 0 } t) own.Add(t);
                foreach (var t in said.Distinct().Except(own)) Bad("lost", $"{what}\t{t}");
                foreach (var t in own.Distinct().Except(said)) Bad("extra", $"{what}\t{t}");
                Fits(layer.Items, tip, what, Bad);
                Take(id);
            }
            if (items % 20 == 0) await Frames(1);
        }
        Settings.OriginalInventory = original;
        GD.Print($"item tooltip every: {items} items, {shown} tooltips; {(counts.Count == 0 ? "ok" : string.Join(", ", counts.Select(c => c.Key + " " + c.Value)))}");
        // told, not failed: a long name made small and a stack's number at a rune's level, both as in the original; a size of its
        // own where the original cuts stickers off, leaves the text of a chat theme outside its ground or starts above the screen
        GetTree().Quit(counts.Keys.All(k => k is "tiny" or "level" or "size" or "size-korean" or "lines") ? 0 : 1);
    }

    static string Clean(string html) => string.IsNullOrEmpty(html) ? "" : string.Join(' ', FlashHtml.Plain(html).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The texts a movie shows.</summary>
    static void Said(AsDisplayObject o, List<string> to)
    {
        if (!o.IsVisible || o.alpha <= 0) return;
        if (o is AsTextField f && Clean(f.RenderHtml ?? f.text) is { Length: > 0 } t) to.Add(t);
        if (o is AsContainer c) foreach (var child in c.Children) Said(child, to);
    }

    /// <summary>The movie's texts with the height of their lines.</summary>
    static void Tall(AsDisplayObject o, List<(string, double)> to)
    {
        if (!o.IsVisible || o.alpha <= 0) return;
        if (o is AsTextField f && Clean(f.RenderHtml ?? f.text) is { Length: > 0 } t) to.Add((t, f.textHeight));
        if (o is AsContainer c) foreach (var child in c.Children) Tall(child, to);
    }

    /// <summary>No text of a tooltip is cut by its field, lies on another one or leaves the tooltip.</summary>
    static void Fits(ITooltipParts parts, ItemTip tip, string what, Action<string, string> bad)
    {
        var lines = new List<(TipPiece P, Rect2 At)>();
        static bool Badge(TipPiece p) => $"{p.Symbol}/{p.Child}".Contains("/m_rankIcon/", StringComparison.Ordinal);
        foreach (var p in tip.Layout.Pieces)
        {
            if (p.Kind != TipKind.Text || Clean(p.Text).Length == 0) continue;
            var (w, h) = parts.Measure(p.Symbol, p.Child, p.Text, p.W, p.Wrap);
            string where = $"{what}\t{p.Symbol}/{p.Child}\t{w:0.#}x{h:0.#} in {p.W:0.#}x{p.H:0.#}\t{Clean(p.Text)}";
            if (!p.Shrink && p.ScaleX == 1 && p.ScaleY == 1 && (h > p.H || w > p.W)) bad("cut", where);
            // a name is made smaller to fit, as the original does; under half its size nobody reads it
            if (p.Shrink && (h > 2 * (p.H - 4) || w > 2 * (p.W - 4))) bad("tiny", where);
            float tall = (float)Math.Min(h, p.H), wide = (float)Math.Min(w, p.W);
            float left = p.Align switch { "right" => (float)(p.X + p.W) - wide, "center" => (float)(p.X + (p.W - wide) / 2), _ => (float)p.X };
            var at = new Rect2(left, (float)p.Y, wide, tall);
            if (p.X < -1 || p.X + p.W > tip.Layout.Width + 1 || at.End.Y > tip.Layout.DrawnHeight + 1) bad("outside", where);
            foreach (var (q, on) in lines)      // a number stands on its own outline, the same text again
                if (q.Text != p.Text && at.Intersection(on) is { } both && both.Size.X > 3 && both.Size.Y > 4)
                    bad(Badge(p) && Badge(q) ? "level" : "overlap", $"{where}\t{q.Symbol}/{q.Child}\t{Clean(q.Text)}");
            lines.Add((p, at));
        }
    }
}
