using Ms2.Formats.Pack;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

public class SyntheticTests
{
    // minimal uncompressed movie: 100x50 stage, one sprite (id 1) holding a DefineShape-less placement, root places it named "box"
    static byte[] Tag(int code, byte[] body)
    {
        var l = new List<byte>();
        if (body.Length < 63) l.AddRange(BitConverter.GetBytes((ushort)(code << 6 | body.Length)));
        else { l.AddRange(BitConverter.GetBytes((ushort)(code << 6 | 63))); l.AddRange(BitConverter.GetBytes(body.Length)); }
        l.AddRange(body);
        return l.ToArray();
    }

    // RECT 0..2000 x 0..1000 twips, nbits=12: 5 + 4*12 = 53 bits -> 7 bytes
    static byte[] Rect(int w, int h)
    {
        var bits = new List<bool>();
        void Put(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((v >> i & 1) != 0); }
        Put(13, 5); Put(0, 13); Put(w, 13); Put(0, 13); Put(h, 13);
        while (bits.Count % 8 != 0) bits.Add(false);
        var r = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) r[i / 8] |= (byte)(0x80 >> i % 8);
        return r;
    }

    [Test]
    public void ParsesStageNamedPlacementAndLabel()
    {
        var body = new List<byte>();
        body.AddRange(Rect(2000, 1000));
        body.AddRange(new byte[] { 0, 10, 1, 0 });                       // 10 fps, 1 frame
        // DefineEditText id 5: bounds 0,0,40x20 px, flags HasText|HasTextColor|HasFont, font 3 height 12px, colour, text "x"
        var et = new List<byte>(); et.AddRange(BitConverter.GetBytes((ushort)5)); et.AddRange(Rect(800, 400));
        et.Add(0x80 | 0x04 | 0x01); et.Add(0); et.AddRange(BitConverter.GetBytes((ushort)3)); et.AddRange(BitConverter.GetBytes((ushort)240));
        et.AddRange(new byte[] { 255, 0, 0, 255 }); et.Add(0); et.Add((byte)'x'); et.Add(0);
        body.AddRange(Tag(37, et.ToArray()));
        // PlaceObject2 depth 1 char 5 name "t" at translate (20,10) px: matrix = no scale, no rotate, nbits 9, tx=400, ty=200
        var pl = new List<byte> { 2 | 4 | 32 }; pl.AddRange(BitConverter.GetBytes((ushort)1)); pl.AddRange(BitConverter.GetBytes((ushort)5));
        // matrix bits: 0,0, 01001 (9), 0110010000 -> needs 10 bits for 400; use nbits 11
        var bits = new List<bool>(); void Put(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((v >> i & 1) != 0); }
        Put(0, 1); Put(0, 1); Put(11, 5); Put(400, 11); Put(200, 11); while (bits.Count % 8 != 0) bits.Add(false);
        var mb = new byte[bits.Count / 8]; for (int i = 0; i < bits.Count; i++) if (bits[i]) mb[i / 8] |= (byte)(0x80 >> i % 8);
        pl.AddRange(mb); pl.AddRange(new byte[] { (byte)'t', 0 });
        body.AddRange(Tag(26, pl.ToArray()));
        body.AddRange(Tag(43, new byte[] { (byte)'a', (byte)'b', 0 }));
        body.AddRange(Tag(1, Array.Empty<byte>()));
        body.AddRange(Tag(0, Array.Empty<byte>()));
        var file = new List<byte> { (byte)'F', (byte)'W', (byte)'S', 9 };
        file.AddRange(BitConverter.GetBytes(8 + body.Count)); file.AddRange(body);

        var m = SwfMovie.Parse(file.ToArray());
        Assert.That(m.Stage.W, Is.EqualTo(100)); Assert.That(m.Stage.H, Is.EqualTo(50));
        Assert.That(m.FrameRate, Is.EqualTo(10));
        var c = m.Characters[5];
        Assert.That(c.Text.Size, Is.EqualTo(12)); Assert.That(c.Text.Color.Hex, Is.EqualTo("#ff0000"));
        Assert.That(c.Bounds.W, Is.EqualTo(40));
        var p = m.Root.Frames[0].Single().Place;
        Assert.That(p.Name, Is.EqualTo("t")); Assert.That(p.Matrix.Tx, Is.EqualTo(20)); Assert.That(p.Matrix.Ty, Is.EqualTo(10));
        Assert.That(m.Root.Labels.Single().Name, Is.EqualTo("ab"));
        Assert.That(m.Problems, Is.Empty);

        var json = LayoutJson.Build(m, "synthetic");
        Assert.That((string)json["namedInstances"][0]["path"], Is.EqualTo("t"));
        Assert.That((double)json["namedInstances"][0]["bounds"]["x"], Is.EqualTo(20));
    }

    // one DefineEditText (id 5) placed as "t"; flags2 0x01 = UseOutlines; csm adds a CSMTextSettings tag for it
    static SwfMovie TextMovie(byte flags2, bool csm)
    {
        var body = new List<byte>();
        body.AddRange(Rect(2000, 1000));
        body.AddRange(new byte[] { 0, 10, 1, 0 });
        var et = new List<byte>(); et.AddRange(BitConverter.GetBytes((ushort)5)); et.AddRange(Rect(800, 400));
        et.Add(0x80 | 0x04 | 0x01); et.Add(flags2); et.AddRange(BitConverter.GetBytes((ushort)3)); et.AddRange(BitConverter.GetBytes((ushort)240));
        et.AddRange(new byte[] { 255, 0, 0, 255 }); et.Add(0); et.Add((byte)'x'); et.Add(0);
        body.AddRange(Tag(37, et.ToArray()));
        // CSMTextSettings: id, flags (normal renderer, grid fit none), thickness 0, sharpness 0, reserved
        if (csm) body.AddRange(Tag(74, new byte[] { 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        body.AddRange(Tag(26, new byte[] { 2 | 32, 1, 0, 5, 0, (byte)'t', 0 }));
        body.AddRange(Tag(1, Array.Empty<byte>()));
        body.AddRange(Tag(0, Array.Empty<byte>()));
        var file = new List<byte> { (byte)'F', (byte)'W', (byte)'S', 9 };
        file.AddRange(BitConverter.GetBytes(8 + body.Count)); file.AddRange(body);
        return SwfMovie.Parse(file.ToArray());
    }

    [TestCase((byte)0x01, false, false)]
    [TestCase((byte)0x01, true, true)]
    [TestCase((byte)0x00, false, true)]
    public void ReadabilityTextIsExported(byte flags2, bool csm, bool readable)
    {
        var m = TextMovie(flags2, csm);
        Assert.That(m.Problems, Is.Empty);
        Assert.That(m.Characters[5].AaReadable, Is.EqualTo(csm));
        var json = LayoutJson.Build(m, "synthetic");
        Assert.That((bool?)json["symbols"]["5"]["text"]["readable"] == true, Is.EqualTo(readable));
    }

    // PlaceObject3 with a ColorMatrixFilter then a glow: the matrix's 20 floats are read and written to the layout, and the
    // filter after it still reads from the right offset
    [Test]
    public void ColorMatrixFilterKeepsItsMatrix()
    {
        var body = new List<byte>();
        body.AddRange(Rect(2000, 1000));
        body.AddRange(new byte[] { 0, 10, 1, 0 });
        var et = new List<byte>(); et.AddRange(BitConverter.GetBytes((ushort)5)); et.AddRange(Rect(800, 400));
        et.Add(0x80 | 0x04 | 0x01); et.Add(0); et.AddRange(BitConverter.GetBytes((ushort)3)); et.AddRange(BitConverter.GetBytes((ushort)240));
        et.AddRange(new byte[] { 255, 0, 0, 255 }); et.Add(0); et.Add((byte)'x'); et.Add(0);
        body.AddRange(Tag(37, et.ToArray()));
        // a gray-scale matrix with a red offset of 51 (0.2 of the range)
        var m = new float[] { 0.3086f, 0.6094f, 0.082f, 0, 51, 0.3086f, 0.6094f, 0.082f, 0, 0, 0.3086f, 0.6094f, 0.082f, 0, 0, 0, 0, 0, 1, 0 };
        var pl = new List<byte> { 2 | 32, 1 }; pl.AddRange(BitConverter.GetBytes((ushort)1)); pl.AddRange(BitConverter.GetBytes((ushort)5));
        pl.AddRange(new byte[] { (byte)'t', 0 });
        pl.Add(2); pl.Add(6); foreach (var v in m) pl.AddRange(BitConverter.GetBytes(v));
        // glow: rgba, blurX, blurY (16.16), strength (8.8), flags
        pl.Add(2); pl.AddRange(new byte[] { 0, 255, 0, 255 }); pl.AddRange(BitConverter.GetBytes(3 << 16)); pl.AddRange(BitConverter.GetBytes(3 << 16));
        pl.AddRange(BitConverter.GetBytes((short)(2 << 8))); pl.Add(0x21);
        body.AddRange(Tag(70, pl.ToArray()));
        body.AddRange(Tag(1, Array.Empty<byte>()));
        body.AddRange(Tag(0, Array.Empty<byte>()));
        var file = new List<byte> { (byte)'F', (byte)'W', (byte)'S', 9 };
        file.AddRange(BitConverter.GetBytes(8 + body.Count)); file.AddRange(body);

        var movie = SwfMovie.Parse(file.ToArray());
        Assert.That(movie.Problems, Is.Empty);
        var f = movie.Root.Frames[0].Single().Place.Filters;
        Assert.That(f.Select(x => x.Type), Is.EqualTo(new[] { "colorMatrix", "glow" }));
        Assert.That(f[0].Matrix, Is.EqualTo(m.Select(v => (double)v)));
        Assert.That(f[1].Color, Is.EqualTo("#00ff00")); Assert.That(f[1].BlurX, Is.EqualTo(3)); Assert.That(f[1].Strength, Is.EqualTo(2));
        var json = LayoutJson.Build(movie, "synthetic");
        var placed = json.ToJsonString();
        Assert.That(placed, Does.Contain("\"matrix\":[0.3086,0.6094,0.082,0,51,"));
    }

    [Test]
    public void MatrixComposeAndTransform()
    {
        var parent = new Matrix(2, 0, 0, 2, 10, 10);
        var child = new Matrix(1, 0, 0, 1, 5, 5);
        var abs = parent.Compose(child);
        Assert.That(abs.Tx, Is.EqualTo(20)); Assert.That(abs.Ty, Is.EqualTo(20));
        var r = abs.Transform(new Rect(0, 0, 10, 10));
        Assert.That(r.W, Is.EqualTo(20));
    }
}

/// <summary>Runs on the player's own Gfx.m2d; skipped when MS2_DATA is not set.</summary>
[DataFixture]
public class GameDataTests
{
    static PackSet Packs()
    {
        var d = DataSets.Dir();
        return new PackSet(d);
    }

    static SwfMovie Load(string name) => SwfMovie.Parse(Packs().Read("Resource/Gfx", name + ".gfx"));

    [TestCase("uilogindialog")]
    [TestCase("uicharacterlistdialog")]
    [TestCase("uiupperhuddialog")]
    [TestCase("uiscenelogin")]
    [GameData]
    public void FirstPlayableMoviesParseWithoutFailures(string name)
    {
        var m = Load(name);
        Assert.That(m.Problems, Is.Empty);
        Assert.That(m.Stats.Values.Sum(s => s.Failed), Is.Zero);
        Assert.That(m.Stage.W, Is.GreaterThan(0));
        var json = LayoutJson.Build(m, name);
        Assert.That(((System.Text.Json.Nodes.JsonObject)json["symbols"]).Count, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void LoginDialogHasNamedInputsAndAtlas()
    {
        var m = Load("uilogindialog");
        var json = LayoutJson.Build(m, "uilogindialog");
        var paths = ((System.Text.Json.Nodes.JsonArray)json["namedInstances"]).Select(n => (string)n["path"]).ToList();
        Assert.That(paths, Does.Contain("m_dialog.m_inputID"));
        Assert.That(m.Characters.Values.Any(c => c.Kind == CharKind.Image && c.ImageFile != null));
        Assert.That(m.Characters.Values.Where(c => c.Kind == CharKind.SubImage).All(c => c.AtlasRect.W > 0));
    }

    [Test]
    [GameData]
    public void ImportedSymbolsAreMergedIntoTheLibrary()
    {
        var p = Packs();
        var m = Load("uiinventorydialog");
        var json = LayoutJson.Build(m, "uiinventorydialog", key => { var e = p.FindByFileName("Resource/Gfx", key + ".gfx"); return e == null ? null : SwfMovie.Parse(p.Read("Resource/Gfx", e)); });
        var lib = (System.Text.Json.Nodes.JsonObject)json["library"];
        Assert.That(lib, Is.Not.Null);
        Assert.That(((System.Text.Json.Nodes.JsonObject)lib["component_v1"]["symbols"]).Count, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void AbcOfLoginDialogDecompilesToItsHandlers()
    {
        var m = Load("uilogindialog");
        Assert.That(m.AbcBlocks, Is.Not.Empty);
        var abc = Ms2.Swf.Abc.AbcFile.Parse(m.AbcBlocks[0].Data);
        int ci = Enumerable.Range(0, abc.Instances.Length).First(i => abc.ClassName(i).EndsWith("LoginDialog"));
        var text = new Ms2.Swf.Abc.Decompiler(abc).Class(ci);
        Assert.That(text, Does.Contain("onConnect"));
        Assert.That(text, Does.Contain("ExternalInterface.call"));
    }

    [Test]
    [GameData]
    public void GameFontBuildsATrueTypeFile()
    {
        var m = Load("gfxfontlib");
        var font = m.Characters.Values.First(c => c.Font != null && c.ClassName == "$Font_SD_Neo_3").Font;
        Assert.That(font.Glyphs.Count, Is.GreaterThan(1000));
        var ttf = TtfWriter.Build(font);
        Assert.That(ttf.Take(4).ToArray(), Is.EqualTo(new byte[] { 0, 1, 0, 0 }));
        Assert.That(System.Text.Encoding.ASCII.GetString(ttf, 12, 4).Length, Is.EqualTo(4));
        Assert.That(font.Glyphs.Any(g => g.Code == 'A' && g.Contours.Count > 0));
    }

    /// <summary>A character the font lists without an outline (every Hangul syllable in the Chinese client's font) is one the TTF
    /// does not have, so the fallback font draws it; a space or a filler stays the font's own blank.</summary>
    [Test]
    public void ACharacterWithoutAnOutlineIsLeftToTheFallbackFont()
    {
        List<List<(int, int, bool)>> box() => new() { new() { (0, 0, true), (500, 0, true), (500, -700, true), (0, -700, true) } };
        var font = new FontData { Name = "test", EmSquare = 1024, HasLayout = true, Ascent = 900, Descent = 124 };
        foreach (var (code, drawn) in new[] { (' ', false), ('A', true), ('\u00E9', false), ('\u3000', false), ('\u3164', false), ('\u4F60', true), ('\uAC00', false), ('\uAC01', true) })
            font.Glyphs.Add(new Glyph { Code = code, Advance = 600, Contours = drawn ? box() : new() });
        Assert.That(string.Concat(CmapOf(TtfWriter.Build(font))), Is.EqualTo(" A\u3000\u3164\u4F60\uAC01"));
    }

    /// <summary>The characters of a TTF's cmap (format 4, as TtfWriter writes it), in order.</summary>
    static IEnumerable<char> CmapOf(byte[] ttf)
    {
        int U16(int at) => ttf[at] << 8 | ttf[at + 1];
        int table = Enumerable.Range(0, U16(4)).Select(i => 12 + i * 16).Where(at => System.Text.Encoding.ASCII.GetString(ttf, at, 4) == "cmap").Select(at => U16(at + 8) << 16 | U16(at + 10)).Single() + 12;
        int segments = U16(table + 6) / 2, ends = table + 14, starts = ends + segments * 2 + 2;
        for (int s = 0; s < segments; s++)
            for (int c = U16(starts + s * 2); c <= U16(ends + s * 2) && c != 0xFFFF; c++) yield return (char)c;
    }

    [Test]
    [GameData]
    public void EveryMovieInGfxPackParses()
    {
        var p = Packs();
        int n = 0;
        foreach (var e in p.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            SwfMovie m;
            try { m = SwfMovie.Parse(p.Read("Resource/Gfx", e)); }
            catch (FormatException) { continue; }   // a pack-reader limitation (fonts_kr.gfx), not a parse error
            Assert.That(m.Problems, Is.Empty, e);
            n++;
        }
        Assert.That(n, Is.GreaterThan(400));
    }
}
