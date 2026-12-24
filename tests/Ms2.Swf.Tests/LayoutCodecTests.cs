using System.Text.Json.Nodes;
using Ms2.Formats.Pack;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

/// <summary>
/// The stored layout (<see cref="LayoutCodec"/>) of every movie of the player's Gfx.m2d is the built one: read back it
/// equals <see cref="LayoutJson.Build"/> (every symbol decoded and compared, the class lists too), read without its
/// library it equals the build a movie used as a library gets, and writing the read layout gives the same bytes.
/// Skipped when MS2_DATA is not set.
/// </summary>
[DataFixture]
public class LayoutCodecTests
{
    [Test]
    [GameData]
    public void EveryMovieRoundTrips()
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var parsed = new Dictionary<string, SwfMovie>(StringComparer.OrdinalIgnoreCase);
        SwfMovie Movie(string k)
        {
            if (parsed.TryGetValue(k, out var m)) return m;
            var e = packs.FindByFileName("Resource/Gfx", k + ".gfx");
            return parsed[k] = e == null ? null : SwfMovie.Parse(packs.Read("Resource/Gfx", e));
        }
        var keys = packs.List("Resource/Gfx").Where(n => n.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.That(keys, Is.Not.Empty);
        var bad = new List<string>();
        int symbols = 0;
        foreach (var k in keys)
        {
            var m = Movie(k);
            var built = LayoutJson.Build(m, k, Movie);
            var bin = LayoutCodec.Write(built);
            var back = LayoutCodec.Read(bin);
            if (LayoutCodec.Diff(built, back) is { } d1) bad.Add($"{k}: {d1}");
            if (LayoutCodec.Diff(LayoutJson.Build(m, k, null), LayoutCodec.Read(bin, false)) is { } d2) bad.Add($"{k} (as a library): {d2}");
            if (!LayoutCodec.Write(back).AsSpan().SequenceEqual(bin)) bad.Add($"{k}: written again, the bytes differ");
            // the same symbols as plain values, from the bytes and from the built layout
            if (LayoutSymbols.Of(built["symbols"]) is { } json && LayoutSymbols.Of(back["symbols"]) is { } plain)
            {
                foreach (var (id, sym) in json)
                    if (PlainDiff(sym, plain.Read(int.Parse(id))) is { } d4) bad.Add($"{k} symbol {id} as plain values: {d4}");
                if (json.Count > 0 && PlainDiff(json.First().Value, json.Read(int.Parse(json.First().Key))) is { } d5) bad.Add($"{k} (built) as plain values: {d5}");
                symbols += json.Count;
                foreach (var name in json.Named.Select(n => n.Class).Where(c => c != null).Distinct())
                {
                    json.OfClass(name, out var want);
                    if (plain.IdOf(name) != want) bad.Add($"{k}: class {name} is symbol {plain.IdOf(name)}, not {want}");
                }
            }
            // a clone is a layout of its own: decoding or changing it leaves the template as it was
            var c = (JsonObject)LayoutCodec.Clone(back);
            if (LayoutCodec.Diff(back, c) is { } d3) bad.Add($"{k} (clone): {d3}");
            if (LayoutSymbols.Of(c["symbols"]) is { Count: > 0 } cs && LayoutSymbols.Of(back["symbols"]) is { } bs)
            {
                var first = cs.First().Key;
                cs.Get(first)["probe"] = 1;
                if (bs.Get(first)["probe"] != null) bad.Add($"{k}: a clone's symbol change reached the template");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(symbols, Is.GreaterThan(10_000), "symbols compared as plain values");
    }

    /// <summary>The first difference between a symbol's JSON tree and its plain values, null for none.</summary>
    static string PlainDiff(JsonObject j, LayoutSymbol s)
    {
        if (s == null) return "missing";
        string Say(string what, object want, object got) => Equals(want, got) ? null : $"{what}: {want ?? "null"} read as {got ?? "null"}";
        string Same(string what, JsonNode want, JsonNode got) => JsonNode.DeepEquals(want, got) ? null : what + " differs";
        var tl = j["timeline"] as JsonObject;
        var kind = (string)j["kind"] switch
        {
            "shape" => LayoutSymbol.Kinds.Shape, "sprite" => LayoutSymbol.Kinds.Sprite, "text" => LayoutSymbol.Kinds.Text, _ => LayoutSymbol.Kinds.Other,
        };
        var d = Say("kind", kind, s.Kind) ?? Say("class", (string)j["class"], s.Class) ?? Say("bounds", BoxOf(j["bounds"]), s.Bounds)
            ?? Say("scale9", BoxOf(j["scale9"]), s.Scale9) ?? Say("frames", (int?)tl?["frames"] ?? 1, s.Frames) ?? Same("text", j["text"], s.Text);
        if (d != null) return d;

        var labels = List(tl?["labels"]);
        if (labels.Length != s.Labels.Length) return "label count";
        for (int i = 0; i < labels.Length; i++)
            if (Say($"label {i}", ((string)labels[i]["name"], (int)labels[i]["frame"]), s.Labels[i]) is { } l) return l;

        var children = List(tl?["children"]).Select((c, i) => (Json: c, Order: i)).OrderBy(c => (int?)c.Json["depth"] ?? 0).ToArray();
        if (children.Length != s.Children.Length) return "child count";
        for (int i = 0; i < children.Length; i++)
        {
            var (c, order) = children[i];
            var k = s.Children[i];
            var at = $"child {i} ";
            d = Say(at + "order", order, k.Order) ?? Say(at + "name", (string)c["name"], k.Name) ?? Say(at + "class", (string)c["class"], k.Class)
                ?? Say(at + "id", (int?)c["id"] ?? -1, k.Id) ?? Say(at + "depth", (int?)c["depth"] ?? 0, k.Depth) ?? Say(at + "first", (int?)c["first"] ?? 0, k.First)
                ?? Say(at + "last", (int?)c["last"] ?? int.MaxValue, k.Last) ?? Say(at + "clip", (int?)c["clipDepth"] ?? -1, k.Clip)
                ?? Say(at + "visible", (bool?)c["visible"] != false, k.Visible) ?? Say(at + "blend", (int?)c["blend"] ?? 0, k.Blend)
                ?? Say(at + "matrix", MatrixOf(c["matrix"]), k.Place) ?? Say(at + "color", TintOf(c["color"]) ?? LayoutSymbol.Tint.None, k.Color)
                ?? Same(at + "filters", c["filters"], k.Filters)
                ?? Say(at + "grey", Greys(c["filters"]) == true, k.Grey);
            if (d != null) return d;
            var moves = List(c["moves"]);
            if (moves.Length != k.Moves.Length) return at + "move count";
            for (int m = 0; m < moves.Length; m++)
            {
                var v = moves[m];
                var want = new LayoutSymbol.Move((int)v["frame"], (bool?)v["hasMatrix"] == true ? MatrixOf(v["matrix"]) : null, TintOf(v["color"]), (bool?)v["visible"], Greys(v["filters"]));
                if (Say($"{at}move {m}", want, k.Moves[m]) is { } md) return md;
            }
        }

        var paths = List(j["paths"]);
        if (paths.Length != s.Paths.Length) return "path count";
        for (int i = 0; i < paths.Length; i++)
        {
            if (Say($"path {i} fill", (string)paths[i]["fill"], s.Paths[i].Fill) is { } pd) return pd;
            if (!List(paths[i]["pts"]).Select(v => Num(v, 0)).SequenceEqual(s.Paths[i].Points)) return $"path {i} points";
        }
        var fills = List(j["bitmaps"]);
        if (fills.Length != s.Fills.Length) return "bitmap count";
        for (int i = 0; i < fills.Length; i++)
            if (Say($"bitmap {i}", new LayoutSymbol.Fill((int)fills[i]["id"], MatrixOf(fills[i]["matrix"])), s.Fills[i]) is { } fd) return fd;
        return null;

        static JsonNode[] List(JsonNode n) => (n as JsonArray)?.ToArray() ?? [];
        // through its text, whatever number type a built layout's value has
        static float Num(JsonNode n, float none) => n == null ? none : (float)double.Parse(n.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
        // a colour matrix among the filters whose rows for red, green and blue are the same
        static bool? Greys(JsonNode n) => n == null ? null : List(n).Any(f => (string)f["type"] == "colorMatrix"
            && List(f["matrix"]).Select(v => Num(v, 0)).ToArray() is { Length: 20 } m && m[..5].SequenceEqual(m[5..10]) && m[..5].SequenceEqual(m[10..15]));
        static LayoutSymbol.Box? BoxOf(JsonNode n) => n == null ? null : new(Num(n["x"], 0), Num(n["y"], 0), Num(n["w"], 0), Num(n["h"], 0));
        static LayoutSymbol.Matrix MatrixOf(JsonNode n) => n == null ? LayoutSymbol.Matrix.Identity
            : new(Num(n["a"], 1), Num(n["b"], 0), Num(n["c"], 0), Num(n["d"], 1), Num(n["x"], 0), Num(n["y"], 0));
        static LayoutSymbol.Tint? TintOf(JsonNode n)
        {
            if (n == null) return null;
            float At(string what, int i, float none) => n[what] is JsonArray a ? Num(a[i], none) : none;
            return new(At("mul", 0, 1), At("mul", 1, 1), At("mul", 2, 1), At("mul", 3, 1), At("add", 0, 0), At("add", 1, 0), At("add", 2, 0), At("add", 3, 0));
        }
    }

    [Test]
    public void DamagedBodyIsRejected()
    {
        var layout = new JsonObject
        {
            ["movie"] = "probe",
            ["symbols"] = new JsonObject { ["1"] = new JsonObject { ["kind"] = "sprite", ["class"] = "A" } },
        };
        var bin = LayoutCodec.Write(layout);
        Assert.That(LayoutCodec.Diff(layout, LayoutCodec.Read(bin)), Is.Null);
        Assert.Throws<InvalidDataException>(() => LayoutCodec.Read(bin[..^1]));
        var wrongMagic = (byte[])bin.Clone();
        wrongMagic[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => LayoutCodec.Read(wrongMagic));
    }

    [Test]
    public void PlainSymbolIsSharedAndAWrongOneIsRejected()
    {
        JsonObject Layout(JsonNode timeline) => new()
        {
            ["symbols"] = new JsonObject { ["7"] = new JsonObject { ["kind"] = "sprite", ["class"] = "A", ["timeline"] = timeline } },
        };
        LayoutSymbols Stored(JsonNode timeline) => LayoutSymbols.Of(LayoutCodec.Read(LayoutCodec.Write(Layout(timeline)))["symbols"]);
        var good = Stored(new JsonObject { ["frames"] = 3 });
        Assert.That(good.Read(7).Frames, Is.EqualTo(3));
        Assert.That(good.Read(7), Is.SameAs(good.Read(7)));
        Assert.That(good.Read(8), Is.Null);
        Assert.That((good.IdOf("A"), good.IdOf("B")), Is.EqualTo((7, -1)));
        // a value of another type than the layout has there
        Assert.Throws<InvalidDataException>(() => Stored(new JsonArray()).Read(7));
        Assert.Throws<InvalidDataException>(() => Stored(new JsonObject { ["frames"] = "3" }).Read(7));
        Assert.Throws<InvalidDataException>(() => Stored(new JsonObject { ["children"] = 1 }).Read(7));
    }
}
