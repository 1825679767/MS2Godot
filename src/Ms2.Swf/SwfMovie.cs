using System.IO.Compression;

namespace Ms2.Swf;

/// <summary>
/// A parsed SWF / Scaleform GFX movie: the definitions and display lists that matter for rebuilding the layout
/// in another UI toolkit. Shape outlines, glyphs and ActionScript bytecode are not decoded.
/// </summary>
public sealed class SwfMovie
{
    public string Signature;                    // FWS CWS ZWS GFX CFX
    public int Version;
    public Rect Stage;
    public double FrameRate;
    public int FrameCount;
    public Rgba Background;
    public bool? ActionScript3;
    public int ExporterVersion, ExporterBitmapFormat;
    public string ExporterName;
    public Timeline Root = new();
    public Dictionary<int, Character> Characters = new();
    public List<ImportGroup> Imports = new();
    public Dictionary<int, string> FontNames = new();
    public Dictionary<int, string> SymbolClasses = new();
    public Dictionary<int, string> Exports = new();
    public List<(string Name, int Scene)> Scenes = new();
    public SortedDictionary<int, TagStat> Stats = new();
    public List<string> Problems = new();
    public int AbcBytes;
    /// <summary>Raw ABC blocks (DoABC tags) in file order.</summary>
    public List<(string Name, byte[] Data)> AbcBlocks = new();
    /// <summary>The root timeline's stream sound (SoundStreamHead + SoundStreamBlock), or null.</summary>
    public SoundStream SoundStream;

    public static SwfMovie Load(string path) => Parse(File.ReadAllBytes(path));

    public static SwfMovie Parse(byte[] file) => Parse(file, false, -1);

    /// <summary>
    /// The movie without what only a layout build reads: no display lists, shapes, text fields, sprites, buttons, static or
    /// morph text, stream sound, and fonts with their metrics and no glyphs (no outlines, codes or advances), except the font
    /// <paramref name="glyphsOf"/> (a character id) when given. Kept: the ABC blocks, imports, exports, symbol classes, images
    /// (bitmaps, sub-images, external images), font names and metrics, scenes and the header fields. What a movie holds
    /// once its layout is built (the per-install layout files): for the UI libraries, about
    /// a third of what the full parse holds, most of it their parsed code.
    /// </summary>
    public static SwfMovie ParseLight(byte[] file, int glyphsOf = -1) => Parse(file, true, glyphsOf);

    // a light parse skips these tags (see ParseLight); the rest are read as in a full parse
    bool light;
    int glyphsOf = -1;

    /// <summary>True for a <see cref="ParseLight"/> movie: it holds no display list, shapes, sprites or text, so a layout
    /// cannot be built from it.</summary>
    public bool IsLight => light;

    readonly object abcLock = new();
    List<(string Name, Abc.AbcFile Abc)> abc;

    /// <summary>
    /// The ABC blocks parsed, once per movie (every runtime that loads this movie's code shares them; nothing changes a
    /// parsed block). A light movie is read for its code only, so its raw blocks are released here: the parse copies
    /// what it keeps (each body's code), the rest of a raw block is pools and traits already read.
    /// </summary>
    public List<(string Name, Abc.AbcFile Abc)> ParsedAbc()
    {
        lock (abcLock)
        {
            if (abc != null) return abc;
            abc = AbcBlocks.Select(b => (b.Name, Abc.AbcFile.Parse(b.Data))).ToList();
            if (light) AbcBlocks = new();
            return abc;
        }
    }

    static bool LayoutOnly(int code) => code is 1 or 4 or 26 or 70 or 5 or 28 or 43 or 2 or 22 or 32 or 83 or 37 or 39 or 7 or 34
        or 74 or 78 or 11 or 33 or 46 or 84 or 18 or 45 or 19;

    static SwfMovie Parse(byte[] file, bool light, int glyphsOf)
    {
        if (file.Length < 8) throw new InvalidDataException("too short for a SWF header");
        var m = new SwfMovie { Signature = new string(new[] { (char)file[0], (char)file[1], (char)file[2] }), Version = file[3], light = light, glyphsOf = glyphsOf };
        byte[] body;
        switch (m.Signature)
        {
            case "FWS": case "GFX": body = file; break;
            case "CWS": case "CFX":
            {
                using var z = new ZLibStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress);
                var ms = new MemoryStream();
                z.CopyTo(ms);
                body = new byte[8 + ms.Length];
                Array.Copy(file, body, 8);
                ms.ToArray().CopyTo(body, 8);
                break;
            }
            default: throw new NotSupportedException($"unsupported signature {m.Signature}");
        }
        // The declared length can be shorter than the decompressed buffer (zlib padding): stop at it.
        int declared = (int)BitConverter.ToUInt32(file, 4);
        int end = declared > 8 && declared <= body.Length ? declared : body.Length;
        var r = new SwfReader(body, 8, end);
        m.Stage = ReadRect(r);
        m.FrameRate = r.Fixed8();
        m.FrameCount = r.U16();
        m.ParseTags(r, m.Root, top: true);
        m.Root.FrameCount = m.FrameCount;
        m.Finish();
        return m;
    }

    // ---- primitives -------------------------------------------------------------------------------------

    public static Rect ReadRect(SwfReader r)
    {
        int n = (int)r.UB(5);
        int x0 = r.SB(n), x1 = r.SB(n), y0 = r.SB(n), y1 = r.SB(n);
        r.Align();
        return new Rect(x0 / 20.0, y0 / 20.0, (x1 - x0) / 20.0, (y1 - y0) / 20.0);
    }

    static Matrix ReadMatrix(SwfReader r)
    {
        double a = 1, d = 1, b = 0, c = 0;
        if (r.Bit()) { int n = (int)r.UB(5); a = r.FB(n); d = r.FB(n); }
        if (r.Bit()) { int n = (int)r.UB(5); b = r.FB(n); c = r.FB(n); }
        int nt = (int)r.UB(5);
        int tx = r.SB(nt), ty = r.SB(nt);
        r.Align();
        return new Matrix(a, b, c, d, tx / 20.0, ty / 20.0);
    }

    static ColorXform ReadColorXform(SwfReader r, bool alpha)
    {
        bool hasAdd = r.Bit(), hasMul = r.Bit();
        int n = (int)r.UB(4);
        double rm = 1, gm = 1, bm = 1, am = 1; int ra = 0, ga = 0, ba = 0, aa = 0;
        if (hasMul) { rm = r.SB(n) / 256.0; gm = r.SB(n) / 256.0; bm = r.SB(n) / 256.0; if (alpha) am = r.SB(n) / 256.0; }
        if (hasAdd) { ra = r.SB(n); ga = r.SB(n); ba = r.SB(n); if (alpha) aa = r.SB(n); }
        r.Align();
        return new ColorXform(rm, gm, bm, am, ra, ga, ba, aa);
    }

    static Rgba ReadRgb(SwfReader r) => new(r.U8(), r.U8(), r.U8(), 255);
    static Rgba ReadRgba(SwfReader r) => new(r.U8(), r.U8(), r.U8(), r.U8());

    void Stat(int code, int kind)
    {
        if (!Stats.TryGetValue(code, out var s)) Stats[code] = s = new TagStat();
        if (kind == 0) s.Parsed++; else if (kind == 1) s.Skipped++; else s.Failed++;
    }

    // ---- tag loop ---------------------------------------------------------------------------------------

    void ParseTags(SwfReader r, Timeline tl, bool top)
    {
        var ops = new List<TimelineOp>();
        while (r.Remaining >= 2)
        {
            int h = r.U16();
            int code = h >> 6, len = h & 63;
            if (len == 63) len = (int)r.U32();
            int start = r.Position;
            // A damaged file's length can read as negative: its end lies before the tag and the loop would never leave it.
            if (len < 0 || len > r.End - start) { Problems.Add($"tag {code} at {start} overruns the movie"); Stat(code, 2); break; }
            if (code == 0) { Stat(0, 0); break; }
            int end = start + len;
            var tr = new SwfReader(r.Buffer, start, end);
            int kind;
            try { kind = HandleTag(code, tr, tl, ops, top); }
            catch (Exception e)
            {
                kind = 2;
                Problems.Add($"tag {code} at {start} len {len}: {e.GetType().Name}: {e.Message}");
            }
            Stat(code, kind);
            r.Seek(end);
        }
        if (ops.Count > 0) tl.Frames.Add(ops);
    }

    /// <returns>0 parsed, 1 skipped (nothing layout-relevant in it)</returns>
    int HandleTag(int code, SwfReader r, Timeline tl, List<TimelineOp> ops, bool top)
    {
        if (light && LayoutOnly(code)) { SkipCharacter(code, r); return 1; }
        switch (code)
        {
            case 1: // ShowFrame
                tl.Frames.Add(new List<TimelineOp>(ops)); ops.Clear(); return 0;
            case 4: case 26: case 70: ops.Add(new TimelineOp { Place = ReadPlace(r, code) }); return 0;
            case 5: r.U16(); ops.Add(new TimelineOp { RemoveDepth = r.U16() }); return 0;
            case 28: ops.Add(new TimelineOp { RemoveDepth = r.U16() }); return 0;
            case 43: // FrameLabel
                tl.Labels.Add(new FrameLabel { Frame = tl.Frames.Count, Name = r.CString() }); return 0;
            case 9: Background = ReadRgb(r); return 0;
            case 69: { uint f = r.U32(); ActionScript3 = (f & 8) != 0; return 0; }
            case 2: case 22: case 32: case 83: ReadShape(r, code); return 0;
            case 37: ReadEditText(r); return 0;
            case 39: ReadSprite(r); return 0;
            case 7: case 34: ReadButton(r, code); return 0;
            case 56: { int n = r.U16(); for (int i = 0; i < n; i++) { int id = r.U16(); Exports[id] = r.CString(); } return 0; }
            case 76: { int n = r.U16(); for (int i = 0; i < n; i++) { int id = r.U16(); SymbolClasses[id] = r.CString(); } return 0; }
            case 57: case 71: ReadImport(r, code); return 0;
            // CSMTextSettings: any settings mark the text for readability (GFx's loader, sfr_gfx_01g.cpp:196)
            case 74: Get(r.U16(), CharKind.Other, code).AaReadable = true; return 0;
            case 78: { int id = r.U16(); Get(id, CharKind.Other, code).Scale9 = ReadRect(r); return 0; }
            case 86: ReadSceneData(r); return 0;
            case 48: case 75: ReadFont(r, code); return 0;
            case 88: { int id = r.U16(); FontNames[id] = r.CString(); return 0; }
            case 10: case 91: Register(r.U16(), CharKind.Font, code); return 0;
            case 6: case 21: case 35: case 90: Register(r.U16(), CharKind.Image, code); return 0;
            case 20: case 36: { var c = Register(r.U16(), CharKind.Image, code); r.U8(); c.ImageWidth = r.U16(); c.ImageHeight = r.U16(); return 0; }
            case 11: case 33: { var c = Register(r.U16(), CharKind.StaticText, code); c.Bounds = ReadRect(r); return 0; }
            case 46: case 84: ReadMorphShape(r, code); return 0;
            case 60: Register(r.U16(), CharKind.Video, code); return 0;
            case 14: Register(r.U16(), CharKind.Sound, code); return 0;
            case 18: case 45:   // SoundStreamHead / SoundStreamHead2: the stream format
            {
                if (!top) return 1;
                int play = r.U8(), stream = r.U8();
                SoundStream = new SoundStream
                {
                    Codec = stream >> 4, Rate = new[] { 5512, 11025, 22050, 44100 }[(stream >> 2) & 3],
                    Bits16 = (stream & 2) != 0, Stereo = (stream & 1) != 0, SamplesPerFrame = r.U16(),
                };
                return 0;
            }
            case 19: // SoundStreamBlock
                if (!top || SoundStream == null) return 1;
                SoundStream.Blocks.Add((tl.Frames.Count, r.Bytes(r.Remaining)));
                return 0;
            case 87: Register(r.U16(), CharKind.Binary, code); return 0;
            case 82: { r.U32(); var n = r.CString(); AbcBytes += r.Remaining; AbcBlocks.Add((n, r.Bytes(r.Remaining))); return 1; }
            case 72: AbcBytes += r.Remaining; AbcBlocks.Add(("", r.Bytes(r.Remaining))); return 1;
            case 1000: ReadExporterInfo(r); return 0;
            case 1008: ReadSubImage(r); return 0;
            case 1009: ReadExternalImage(r); return 0;
            default: return 1;   // DoAction, JPEGTables, sound streams, font glyph tables, metadata, ...
        }
    }

    Character Get(int id, CharKind kind, int code)
    {
        if (!Characters.TryGetValue(id, out var c))
        {
            // a skipped definition of that id came first: the full parse would hold it with that kind
            if (skipped != null && skipped.TryGetValue(id, out var k)) (kind, code) = k;
            Characters[id] = c = new Character { Id = id, Kind = kind, TagCode = code };
        }
        return c;
    }

    // A light parse skips the shape, sprite, text and button definitions, but an external image (1009) or sub image (1008)
    // may share the id of one: the full parse keeps that character's kind (Register sets it, Get keeps it) with the image
    // file on it, so an export of that name stays a sprite, never an image (UiAssets.ExportedImage). The skipped kinds are
    // kept by id while the movie is parsed, and given to such a character.
    Dictionary<int, (CharKind, int)> skipped;

    void SkipCharacter(int code, SwfReader r)
    {
        CharKind? kind = code switch
        {
            2 or 22 or 32 or 83 => CharKind.Shape, 37 => CharKind.EditText, 39 => CharKind.Sprite, 7 or 34 => CharKind.Button,
            11 or 33 => CharKind.StaticText, 46 or 84 => CharKind.MorphShape, _ => null,
        };
        if (kind == null || r.Remaining < 2) return;
        int id = r.U16();
        if (Characters.TryGetValue(id, out var c)) { c.Kind = kind.Value; c.TagCode = code; }
        else (skipped ??= new())[id] = (kind.Value, code);
    }

    Character Register(int id, CharKind kind, int code)
    {
        var c = Get(id, kind, code);
        c.Kind = kind; c.TagCode = code;
        return c;
    }

    // ---- placement --------------------------------------------------------------------------------------

    Placement ReadPlace(SwfReader r, int code)
    {
        var p = new Placement();
        if (code == 4)
        {
            p.CharacterId = r.U16(); p.Depth = r.U16(); p.Matrix = ReadMatrix(r);
            if (r.Remaining > 0) p.Color = ReadColorXform(r, false);
            return p;
        }
        int f = r.U8();
        int f3 = code == 70 ? r.U8() : 0;
        p.Depth = r.U16();
        p.Move = (f & 1) != 0;
        if (code == 70 && (f3 & 8) != 0) p.ClassName = r.CString();   // the HasImage bit (16) is set by the GFx exporter without a class name
        if ((f & 2) != 0) p.CharacterId = r.U16();
        if ((f & 4) != 0) p.Matrix = ReadMatrix(r);
        if ((f & 8) != 0) p.Color = ReadColorXform(r, true);
        if ((f & 16) != 0) p.Ratio = r.U16();
        if ((f & 32) != 0) p.Name = r.CString();
        if ((f & 64) != 0) p.ClipDepth = r.U16();
        if (code == 70)
        {
            if ((f3 & 1) != 0) p.Filters = ReadFilters(r);
            if ((f3 & 2) != 0) p.BlendMode = r.U8();
            if ((f3 & 4) != 0) p.CacheAsBitmap = r.U8() != 0;
            if ((f3 & 32) != 0) p.Visible = r.U8() != 0;
            // background colour and clip actions are not needed
        }
        return p;
    }

    static readonly string[] FilterNames = { "dropShadow", "blur", "glow", "bevel", "gradientGlow", "convolution", "colorMatrix", "gradientBevel" };

    static List<FilterInfo> ReadFilters(SwfReader r)
    {
        int n = r.U8();
        var list = new List<FilterInfo>();
        for (int i = 0; i < n; i++)
        {
            int t = r.U8();
            string name = t < FilterNames.Length ? FilterNames[t] : "unknown" + t;
            string color = null; double bx = 0, by = 0, angle = 0, dist = 0, strength = 1; int flags = 1; double[] matrix = null;
            switch (t)
            {
                case 0: color = ReadRgba(r).Hex; bx = r.Fixed16(); by = r.Fixed16(); angle = r.Fixed16(); dist = r.Fixed16(); strength = r.Fixed8(); flags = r.U8(); break;
                case 1: bx = r.Fixed16(); by = r.Fixed16(); flags = r.U8() >> 3; break;
                case 2: color = ReadRgba(r).Hex; bx = r.Fixed16(); by = r.Fixed16(); strength = r.Fixed8(); flags = r.U8(); break;
                case 3: color = ReadRgba(r).Hex; r.Skip(4); bx = r.Fixed16(); by = r.Fixed16(); r.Skip(4 + 4 + 2 + 1); break;
                case 4: case 7: { int c = r.U8(); r.Skip(c * 5); bx = r.Fixed16(); by = r.Fixed16(); r.Skip(4 + 4 + 2 + 1); break; }
                case 5: { int mx = r.U8(), my = r.U8(); r.Skip(8 + 4 * mx * my + 4 + 1); break; }
                // ColorMatrixFilter: 20 FLOATs, row-major (R' = m0 R + m1 G + m2 B + m3 A + m4, the offsets in 0..255)
                case 6: matrix = new double[20]; for (int k = 0; k < 20; k++) matrix[k] = r.F32(); break;
                default: throw new InvalidDataException("filter type " + t);
            }
            // drop shadow / glow flags: inner 0x80, knockout 0x40, composite source 0x20, passes in the low 5 bits (blur: passes << 3)
            if (t is 0 or 2) list.Add(new FilterInfo(name, color, bx, by, angle, dist, strength, flags & 0x1f, (flags & 0x80) != 0, (flags & 0x40) != 0));
            else if (t == 1) list.Add(new FilterInfo(name, color, bx, by, Passes: flags & 0x1f));
            else if (t == 6) list.Add(new FilterInfo(name, color, bx, by, Matrix: matrix));
            else list.Add(new FilterInfo(name, color, bx, by));
        }
        return list;
    }

    // ---- sprites, buttons, text ---------------------------------------------------------------------------

    void ReadSprite(SwfReader r)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();   // a damaged movie can nest sprites as deep as it is long
        int id = r.U16();
        var c = Register(id, CharKind.Sprite, 39);
        c.Timeline = new Timeline { FrameCount = r.U16() };
        ParseTags(new SwfReader(r.Buffer, r.Position, r.End), c.Timeline, top: false);
    }

    void ReadButton(SwfReader r, int code)
    {
        var c = Register(r.U16(), CharKind.Button, code);
        c.Button = new List<ButtonRecord>();
        if (code == 34) { c.ButtonTrackAsMenu = (r.U8() & 1) != 0; r.U16(); }
        while (r.Remaining > 0)
        {
            int f = r.U8();
            if (f == 0) break;
            var b = new ButtonRecord { Up = (f & 1) != 0, Over = (f & 2) != 0, Down = (f & 4) != 0, Hit = (f & 8) != 0 };
            b.CharacterId = r.U16(); b.Depth = r.U16(); b.Matrix = ReadMatrix(r);
            if (code == 34)
            {
                b.Color = ReadColorXform(r, true);
                if ((f & 0x10) != 0) ReadFilters(r);
                if ((f & 0x20) != 0) r.U8();
            }
            c.Button.Add(b);
        }
    }

    void ReadEditText(SwfReader r)
    {
        var c = Register(r.U16(), CharKind.EditText, 37);
        c.Bounds = ReadRect(r);
        int f1 = r.U8(), f2 = r.U8();
        var t = c.Text = new EditText
        {
            WordWrap = (f1 & 64) != 0, Multiline = (f1 & 32) != 0, Password = (f1 & 16) != 0, ReadOnly = (f1 & 8) != 0,
            AutoSize = (f2 & 64) != 0, NoSelect = (f2 & 16) != 0, Border = (f2 & 8) != 0, Html = (f2 & 2) != 0, UseOutlines = (f2 & 1) != 0,
        };
        if ((f1 & 1) != 0) t.FontId = r.U16();
        if ((f2 & 128) != 0) t.FontClass = r.CString();
        if ((f1 & 1) != 0 || (f2 & 128) != 0) t.Size = r.U16() / 20.0;
        if ((f1 & 4) != 0) t.Color = ReadRgba(r);
        if ((f1 & 2) != 0) t.MaxLength = r.U16();
        t.Align = "left";
        if ((f2 & 32) != 0)
        {
            t.Align = r.U8() switch { 1 => "right", 2 => "center", 3 => "justify", _ => "left" };
            t.LeftMargin = r.U16() / 20.0; t.RightMargin = r.U16() / 20.0; t.Indent = r.U16() / 20.0; t.Leading = r.S16() / 20.0;
        }
        t.Variable = r.CString();
        if ((f1 & 128) != 0) t.InitialText = r.CString();
        if (string.IsNullOrEmpty(t.Variable)) t.Variable = null;
    }

    void ReadImport(SwfReader r, int code)
    {
        var g = new ImportGroup { Url = r.CString() };
        if (code == 71) { r.U8(); r.U8(); }
        int n = r.U16();
        for (int i = 0; i < n; i++) { int id = r.U16(); g.Assets.Add((id, r.CString())); }
        Imports.Add(g);
    }

    void ReadSceneData(SwfReader r)
    {
        // Scenes and frame labels use variable-length 32-bit integers (encoded u32).
        uint Enc() { uint v = 0; int s = 0; while (true) { byte b = r.U8(); v |= (uint)(b & 0x7f) << s; if ((b & 0x80) == 0) break; s += 7; if (s > 35) throw new InvalidDataException("bad encoded u32"); } return v; }
        uint n = Enc();
        for (uint i = 0; i < n; i++) { int off = (int)Enc(); Scenes.Add((r.CString(), off)); }
        // frame labels are already in the FrameLabel tags; nothing to add
    }

    // ---- fonts ------------------------------------------------------------------------------------------

    void ReadFont(SwfReader r, int code)
    {
        int id = r.U16(); int flags = r.U8(); r.U8();
        var name = r.String8().TrimEnd('\0');
        FontNames[id] = name;
        var c = Register(id, CharKind.Font, code); c.FontName = name;
        var f = new FontData { Name = name, HasLayout = (flags & 0x80) != 0, Bold = (flags & 1) != 0, Italic = (flags & 2) != 0, EmSquare = code == 75 ? 20480 : 1024 };
        bool wideOffsets = (flags & 8) != 0, wideCodes = (flags & 4) != 0 || code == 75;
        int n = r.U16();
        int tableStart = r.Position;
        var offs = new int[n];
        for (int i = 0; i < n; i++) offs[i] = wideOffsets ? (int)r.U32() : r.U16();
        int codeTable = wideOffsets ? (int)r.U32() : r.U16();
        // a light parse reads the metrics only (they follow the code table), unless this is the font asked for
        bool glyphs = !light || id == glyphsOf;
        if (glyphs)
            for (int i = 0; i < n; i++)
            {
                var g = new Glyph();
                var gr = new SwfReader(r.Buffer, tableStart + offs[i], r.End);
                ReadGlyph(gr, g);
                f.Glyphs.Add(g);
            }
        r.Seek(tableStart + codeTable);
        if (glyphs) for (int i = 0; i < n; i++) f.Glyphs[i].Code = wideCodes ? r.U16() : r.U8();
        else r.Skip(n * (wideCodes ? 2 : 1));
        if (f.HasLayout)
        {
            f.Ascent = r.S16(); f.Descent = r.S16(); f.Leading = r.S16();
            if (glyphs) for (int i = 0; i < n; i++) f.Glyphs[i].Advance = r.S16();
        }
        c.Font = f;
    }

    /// <summary>Glyph outline: a SHAPE without styles. Curved edges give an off-curve control point then the anchor.</summary>
    static void ReadGlyph(SwfReader r, Glyph g)
    {
        int nf = (int)r.UB(4); r.UB(4);
        int x = 0, y = 0;
        List<(int, int, bool)> cur = null;
        void Flush()
        {
            if (cur != null && cur.Count >= 3)
            {
                if (cur[^1].Item1 == cur[0].Item1 && cur[^1].Item2 == cur[0].Item2 && cur[^1].Item3) cur.RemoveAt(cur.Count - 1);
                if (cur.Count >= 3) g.Contours.Add(cur);
            }
            cur = null;
        }
        while (true)
        {
            if (r.UB(1) == 1)
            {
                cur ??= new List<(int, int, bool)> { (x, y, true) };
                if (r.UB(1) == 1)
                {
                    int n = (int)r.UB(4) + 2; int dx = 0, dy = 0;
                    if (r.Bit()) { dx = r.SB(n); dy = r.SB(n); } else if (r.Bit()) dy = r.SB(n); else dx = r.SB(n);
                    x += dx; y += dy; cur.Add((x, y, true));
                }
                else
                {
                    int n = (int)r.UB(4) + 2;
                    int cx = x + r.SB(n), cy = y + r.SB(n); x = cx + r.SB(n); y = cy + r.SB(n);
                    cur.Add((cx, cy, false)); cur.Add((x, y, true));
                }
                continue;
            }
            uint fl = r.UB(5);
            if (fl == 0) break;
            if ((fl & 1) != 0) { Flush(); int n = (int)r.UB(5); x = r.SB(n); y = r.SB(n); }
            if ((fl & 2) != 0) r.UB(nf);
            if ((fl & 4) != 0) r.UB(nf);
            if ((fl & 8) != 0) r.UB(0);
            if ((fl & 16) != 0) throw new InvalidDataException("new styles in a glyph");
        }
        Flush();
    }

    // ---- GFx extension tags ---------------------------------------------------------------------------------

    void ReadExporterInfo(SwfReader r)
    {
        ExporterVersion = r.U16();
        if (ExporterVersion >= 0x10a) r.U32();
        ExporterBitmapFormat = r.U16();
        r.String8();                      // prefix
        ExporterName = r.String8();
    }

    void ReadExternalImage(SwfReader r)
    {
        // 1009: id, flags, bitmap format, width, height, export name (u8 string), file name (u8 string)
        var c = Get(r.U16(), CharKind.Image, 1009);   // image ids share the number space with characters: keep a character that has the same id
        r.U16(); r.U16();
        c.ImageWidth = r.U16(); c.ImageHeight = r.U16();
        r.String8();
        c.ImageFile = r.String8();
    }

    void ReadSubImage(SwfReader r)
    {
        // 1008: id, atlas image id, x0, y0, x1, y1 (pixels in the atlas)
        var c = Register(r.U16(), CharKind.SubImage, 1008);
        c.AtlasImageId = r.U16();
        int x0 = r.U16(), y0 = r.U16(), x1 = r.U16(), y1 = r.U16();
        c.AtlasRect = new Rect(x0, y0, x1 - x0, y1 - y0);
        c.Bounds = new Rect(0, 0, x1 - x0, y1 - y0);
    }

    // ---- shapes -----------------------------------------------------------------------------------------

    void ReadShape(SwfReader r, int code)
    {
        int ver = code switch { 2 => 1, 22 => 2, 32 => 3, _ => 4 };
        var c = Register(r.U16(), CharKind.Shape, code);
        c.Bounds = ReadRect(r);
        if (ver == 4) { ReadRect(r); r.U8(); }
        c.BitmapFills = new List<BitmapFill>();
        var table = new List<Rgba> { null };           // fill style table, 1-based; null for non-solid fills
        ReadFillStyles(r, ver, c, table);
        ReadLineStyles(r, ver, c);
        int nf = (int)r.UB(4), nl = (int)r.UB(4);
        // vector fills, one closed outline per fill style and shape layer. A shape record's edge run between two style
        // changes carries the fill on its left (fill0) and right (fill1); an outline is the runs that have the fill on one
        // side, a run that has it on the left taken backwards, chained end to start (SwfShapeDecoder::ReadPathInfo
        // @0x14265d210 reads the runs, sfr_gfx_08s2.cpp:221-330; a new style table, flag 0x10, starts a new layer). A run
        // that already closes on itself with one fill side is its own outline, point for point. Only solid fills are kept.
        var runs = new List<(float[] Pts, int X0, int Y0, int X1, int Y1, int F0, int F1, int Layer, List<Rgba> Table)>();
        var cur = new List<float>();
        int x = 0, y = 0, f0 = 0, f1 = 0, sx = 0, sy = 0, layer = 0;
        void Flush()
        {
            if (cur.Count >= 4 && (f0 != 0 || f1 != 0)) runs.Add((cur.ToArray(), sx, sy, x, y, f0, f1, layer, table));
            cur.Clear();
        }
        void Pt(int px, int py) { cur.Add(px / 20f); cur.Add(py / 20f); }
        while (true)
        {
            if (r.UB(1) == 1)
            {
                if (cur.Count == 0) { Pt(x, y); sx = x; sy = y; }
                if (r.UB(1) == 1)       // straight edge
                {
                    int n = (int)r.UB(4) + 2;
                    int dx = 0, dy = 0;
                    if (r.Bit()) { dx = r.SB(n); dy = r.SB(n); }
                    else if (r.Bit()) dy = r.SB(n);
                    else dx = r.SB(n);
                    x += dx; y += dy; Pt(x, y);
                }
                else
                {
                    int n = (int)r.UB(4) + 2;
                    int cx = x + r.SB(n), cy = y + r.SB(n), ax = cx + r.SB(n), ay = cy + r.SB(n);
                    for (int k = 1; k <= 6; k++)
                    {
                        float t = k / 6f, u = 1 - t;
                        Pt((int)(u * u * x + 2 * u * t * cx + t * t * ax), (int)(u * u * y + 2 * u * t * cy + t * t * ay));
                    }
                    x = ax; y = ay;
                }
                continue;
            }
            uint fl = r.UB(5);
            if (fl == 0) break;
            bool restyle = (fl & (2 | 4 | 16)) != 0;
            if ((fl & 1) != 0) { Flush(); int n = (int)r.UB(5); x = r.SB(n); y = r.SB(n); }
            else if (restyle) Flush();
            if ((fl & 2) != 0) f0 = (int)r.UB(nf);
            if ((fl & 4) != 0) f1 = (int)r.UB(nf);
            if ((fl & 8) != 0) r.UB(nl);
            if ((fl & 16) != 0)
            {
                r.Align();
                table = new List<Rgba> { null }; f0 = f1 = 0; layer++;
                ReadFillStyles(r, ver, c, table);
                ReadLineStyles(r, ver, c);
                nf = (int)r.UB(4); nl = (int)r.UB(4);
            }
        }
        Flush();
        var paths = new List<VectorPath>();
        for (int i = 0; i < runs.Count;)
        {
            int j = i;
            while (j < runs.Count && runs[j].Layer == runs[i].Layer) j++;
            ShapeLayerOutlines(runs, i, j, paths);
            i = j;
        }
        if (paths.Count > 0) c.Paths = paths;
        if (c.BitmapFills.Count == 0) c.BitmapFills = null;
    }

    // ---- morph shapes -----------------------------------------------------------------------------------

    /// <summary>One edge or style record of a morph shape side: an edge from (X0, Y0) through the control (Cx, Cy) to
    /// (X1, Y1), or (<see cref="Edge"/> false) a style change, its fill sides -1 when it does not set them.</summary>
    readonly record struct MorphRec(bool Edge, bool Quad, int X0, int Y0, int Cx, int Cy, int X1, int Y1, int F0, int F1);

    /// <summary>DefineMorphShape / DefineMorphShape2 (MorphCharacterDef::Read @0x14265f0b0, sfr_gfx_08s3.cpp:122): the
    /// start and the end shape with their edges paired in order (ShapeMeshProvider::ShapeMeshProvider @0x142629fa0
    /// createMorphData, render/sfr_render_03d.cpp:286-430). Each solid fill's outline keeps the start points
    /// (<see cref="VectorPath.Points"/>) and the paired end points (<see cref="VectorPath.To"/>), point for point; the shape
    /// at a ratio is the lerp of the two (MorphInterpolator::ReadEdge @0x14262c600). A straight edge paired with a curve
    /// is a curve with its control halfway along (createMorphData), so both sides flatten to the same points. Fills take
    /// the start side's styles.</summary>
    void ReadMorphShape(SwfReader r, int code)
    {
        var c = Register(r.U16(), CharKind.MorphShape, code);
        c.Bounds = ReadRect(r);
        ReadRect(r);                                   // end bounds
        if (code == 84) { ReadRect(r); ReadRect(r); r.U8(); }
        int offset = (int)r.U32();
        int endAt = r.Position + offset;
        var table = new List<Rgba> { null };           // 1-based; null for non-solid fills
        int n = r.U8();
        if (n == 0xFF) n = r.U16();
        for (int i = 0; i < n; i++) ReadMorphFillStyle(r, table);
        n = r.U8();
        if (n == 0xFF) n = r.U16();
        for (int i = 0; i < n; i++)
        {
            r.U16(); r.U16();                          // start and end width
            if (code == 84)
            {
                int lf = r.U8(); r.U8();
                if (((lf >> 4) & 3) == 2) r.U16();     // miter limit
                if ((lf & 8) != 0) { ReadMorphFillStyle(r, null); continue; }
            }
            ReadRgba(r); ReadRgba(r);
        }
        // MorphCharacterDef::Read (sfr_gfx_08s3.cpp:229-255): an end shape offset that points back into the styles gives
        // two empty shapes; one past the tag cannot be read either. Only the bounds stay.
        if (endAt < r.Position || endAt > r.End) return;
        var from = ReadMorphRecords(r);
        r.Seek(endAt);
        var to = ReadMorphRecords(r);

        // pair the start side's edges with the end side's in order; a style change on the start side starts a new run
        var runs = new List<(float[] Pts, float[] To, int F0, int F1, (long, long) A, (long, long) B)>();
        var cur = new List<float>();
        var curTo = new List<float>();
        int f0 = 0, f1 = 0, j = 0;
        (long, long) a = default, b = default;
        void Flush()
        {
            if (cur.Count >= 4 && (f0 != 0 || f1 != 0)) runs.Add((cur.ToArray(), curTo.ToArray(), f0, f1, a, b));
            cur.Clear(); curTo.Clear();
        }
        static void Pt(List<float> l, float px, float py) { l.Add(px / 20f); l.Add(py / 20f); }
        static void Curve(List<float> l, MorphRec e, bool quad)
        {
            int cx = quad ? e.Cx : (e.X0 + e.X1) / 2, cy = quad ? e.Cy : (e.Y0 + e.Y1) / 2;
            for (int k = 1; k <= 6; k++)
            {
                float t = k / 6f, u = 1 - t;
                Pt(l, (int)(u * u * e.X0 + 2 * u * t * cx + t * t * e.X1), (int)(u * u * e.Y0 + 2 * u * t * cy + t * t * e.Y1));
            }
        }
        foreach (var e in from)
        {
            if (!e.Edge)
            {
                Flush();
                if (e.F0 >= 0) f0 = e.F0;
                if (e.F1 >= 0) f1 = e.F1;
                continue;
            }
            // a new path on the end side alone ends the run on both sides (createMorphData, edge2 == Edge_EndPath,
            // render/sfr_render_03d.cpp:364-382): the next run starts at the start side's pen and the end side's new
            // point (e.X0, d.X0), with the start side's fills
            if (j < to.Count && !to[j].Edge)
            {
                Flush();
                while (j < to.Count && !to[j].Edge) j++;
            }
            if (j >= to.Count) throw new InvalidDataException($"morph {c.Id}: the end shape has fewer edges");
            var d = to[j++];
            if (cur.Count == 0) { Pt(cur, e.X0, e.Y0); Pt(curTo, d.X0, d.Y0); a = (Key(e.X0, e.Y0), Key(d.X0, d.Y0)); }
            if (!e.Quad && !d.Quad) { Pt(cur, e.X1, e.Y1); Pt(curTo, d.X1, d.Y1); }
            else { Curve(cur, e, e.Quad); Curve(curTo, d, d.Quad); }
            b = (Key(e.X1, e.Y1), Key(d.X1, d.Y1));
        }
        Flush();

        // per solid fill, its directed runs (forwards with the fill on the right, backwards on the left) chained into
        // closed outlines; a point is the same only when both its start and its end point are
        var paths = new List<VectorPath>();
        var fills = new List<int>();
        foreach (var q in runs)
            if (q.F0 != q.F1)
                foreach (int f in new[] { q.F1, q.F0 })
                    if (f > 0 && f < table.Count && table[f] != null && !fills.Contains(f)) fills.Add(f);
        foreach (int f in fills)
        {
            var segs = new List<(float[] Pts, float[] To, (long, long) A, (long, long) B)>();
            foreach (var q in runs)
            {
                if (q.F0 == q.F1) continue;
                if (q.F1 == f) segs.Add((q.Pts, q.To, q.A, q.B));
                else if (q.F0 == f) segs.Add((Reversed(q.Pts), Reversed(q.To), q.B, q.A));
            }
            var used = new bool[segs.Count];
            for (int s0 = 0; s0 < segs.Count; s0++)
            {
                if (used[s0]) continue;
                var pts = new List<float>(segs[s0].Pts);
                var tos = new List<float>(segs[s0].To);
                used[s0] = true;
                var end = segs[s0].B;
                while (end != segs[s0].A)
                {
                    int next = -1;
                    for (int i = 0; i < segs.Count; i++) if (!used[i] && segs[i].A == end) { next = i; break; }
                    if (next < 0) break;               // an outline that does not close: closed by a straight line
                    used[next] = true;
                    pts.AddRange(segs[next].Pts.AsSpan(2).ToArray());
                    tos.AddRange(segs[next].To.AsSpan(2).ToArray());
                    end = segs[next].B;
                }
                if (pts.Count >= 6) paths.Add(new VectorPath(table[f], pts.ToArray(), 0, tos.ToArray()));
            }
        }
        if (paths.Count > 0) c.Paths = paths;

        static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
        static float[] Reversed(float[] p)
        {
            var o = new float[p.Length];
            for (int i = 0; i < p.Length; i += 2) { o[p.Length - 2 - i] = p[i]; o[p.Length - 1 - i] = p[i + 1]; }
            return o;
        }
    }

    /// <summary>One side's shape records. The end side's style changes only move the pen.</summary>
    static List<MorphRec> ReadMorphRecords(SwfReader r)
    {
        int nf = (int)r.UB(4), nl = (int)r.UB(4);
        var l = new List<MorphRec>();
        int x = 0, y = 0;
        while (true)
        {
            if (r.UB(1) == 1)
            {
                bool straight = r.UB(1) == 1;
                int n = (int)r.UB(4) + 2;
                if (straight)
                {
                    int dx = 0, dy = 0;
                    if (r.Bit()) { dx = r.SB(n); dy = r.SB(n); }
                    else if (r.Bit()) dy = r.SB(n);
                    else dx = r.SB(n);
                    l.Add(new MorphRec(true, false, x, y, 0, 0, x + dx, y + dy, 0, 0));
                    x += dx; y += dy;
                }
                else
                {
                    int cx = x + r.SB(n), cy = y + r.SB(n), ax = cx + r.SB(n), ay = cy + r.SB(n);
                    l.Add(new MorphRec(true, true, x, y, cx, cy, ax, ay, 0, 0));
                    x = ax; y = ay;
                }
                continue;
            }
            uint fl = r.UB(5);
            if (fl == 0) break;
            if ((fl & 1) != 0) { int n = (int)r.UB(5); x = r.SB(n); y = r.SB(n); }
            int f0 = -1, f1 = -1;
            if ((fl & 2) != 0) f0 = (int)r.UB(nf);
            if ((fl & 4) != 0) f1 = (int)r.UB(nf);
            if ((fl & 8) != 0) r.UB(nl);
            if ((fl & 16) != 0) throw new InvalidDataException("morph shape record with new styles");
            l.Add(new MorphRec(false, false, x, y, 0, 0, x, y, f0, f1));
        }
        return l;
    }

    /// <summary>A morph fill style (ReadMorphFillStyle @0x14265fbb0): the start and the end of each value. Solid fills go
    /// in <paramref name="table"/> by their start colour, others as null.</summary>
    static void ReadMorphFillStyle(SwfReader r, List<Rgba> table)
    {
        int t = r.U8();
        switch (t)
        {
            case 0x00: { var col = ReadRgba(r); ReadRgba(r); table?.Add(col); return; }
            case 0x10: case 0x12: case 0x13:
            {
                ReadMatrix(r); ReadMatrix(r);
                int cnt = r.U8() & 15;
                for (int i = 0; i < cnt; i++) { r.U8(); ReadRgba(r); r.U8(); ReadRgba(r); }
                if (t == 0x13) { r.U16(); r.U16(); }
                break;
            }
            case 0x40: case 0x41: case 0x42: case 0x43: r.U16(); ReadMatrix(r); ReadMatrix(r); break;
            default: throw new InvalidDataException("morph fill style type 0x" + t.ToString("x"));
        }
        table?.Add(null);
    }

    /// <summary>The outlines of one shape layer's runs [<paramref name="from"/>, <paramref name="to"/>): each fill style's runs
    /// chained into closed loops; a run that closes on itself with the fill on one side only is kept as it is.</summary>
    static void ShapeLayerOutlines(List<(float[] Pts, int X0, int Y0, int X1, int Y1, int F0, int F1, int Layer, List<Rgba> Table)> runs,
        int from, int to, List<VectorPath> paths)
    {
        var table = runs[from].Table;
        int layer = runs[from].Layer;
        int first = paths.Count;
        bool Solid(int f) => f > 0 && f < table.Count && table[f] != null;
        var fills = new List<int>();
        var keptLeft = new List<bool>();   // a kept run whose fill is on its fill0 side runs with the fill on its left
        for (int i = from; i < to; i++)
        {
            var q = runs[i];
            if (q.X0 == q.X1 && q.Y0 == q.Y1 && (q.F0 == 0) != (q.F1 == 0))
            {
                int f = q.F1 != 0 ? q.F1 : q.F0;
                if (Solid(f) && q.Pts.Length >= 6) { paths.Add(new VectorPath(table[f], q.Pts, layer)); keptLeft.Add(q.F1 == 0); }
                continue;
            }
            if (q.F1 != q.F0)
            {
                if (Solid(q.F1) && !fills.Contains(q.F1)) fills.Add(q.F1);
                if (Solid(q.F0) && !fills.Contains(q.F0)) fills.Add(q.F0);
            }
        }
        foreach (int f in fills)
        {
            // the fill's directed runs: forwards where it is on the right, backwards where it is on the left
            var segs = new List<(float[] Pts, long A, long B)>();
            for (int i = from; i < to; i++)
            {
                var q = runs[i];
                if (q.X0 == q.X1 && q.Y0 == q.Y1 && (q.F0 == 0) != (q.F1 == 0)) continue;
                if (q.F0 == q.F1) continue;
                long a = Key(q.X0, q.Y0), b = Key(q.X1, q.Y1);
                if (q.F1 == f) segs.Add((q.Pts, a, b));
                else if (q.F0 == f) segs.Add((Reversed(q.Pts), b, a));
            }
            var byStart = new Dictionary<long, List<int>>();
            for (int i = 0; i < segs.Count; i++)
            {
                if (!byStart.TryGetValue(segs[i].A, out var l)) byStart[segs[i].A] = l = new List<int>();
                l.Add(i);
            }
            var used = new bool[segs.Count];
            for (int s0 = 0; s0 < segs.Count; s0++)
            {
                if (used[s0]) continue;
                // walk from s0, splitting a loop off whenever the walk comes back to a point it passed
                var chain = new List<int>();
                var at = new Dictionary<long, int> { [segs[s0].A] = 0 };
                int sIdx = s0;
                while (true)
                {
                    used[sIdx] = true; chain.Add(sIdx);
                    long end = segs[sIdx].B;
                    if (at.TryGetValue(end, out int k))
                    {
                        Emit(segs, chain, k, table[f], layer, paths);
                        for (int m = k; m < chain.Count; m++) at.Remove(segs[chain[m]].A);
                        chain.RemoveRange(k, chain.Count - k);
                        if (chain.Count == 0) break;
                        at[end] = k;
                    }
                    else at[end] = chain.Count;
                    int next = -1;
                    if (byStart.TryGetValue(end, out var l)) foreach (int c in l) if (!used[c]) { next = c; break; }
                    if (next < 0)
                    {
                        // an outline that does not close: its runs are filled as they stand, closed by a straight line
                        Emit(segs, chain, 0, table[f], layer, paths);
                        break;
                    }
                    sIdx = next;
                }
            }
        }
        BridgeHoles(paths, first, keptLeft);
        if (fills.Count > 0) DrawOrder(paths, first);

        static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
        static float[] Reversed(float[] p)
        {
            var o = new float[p.Length];
            for (int i = 0; i < p.Length; i += 2) { o[p.Length - 2 - i] = p[i]; o[p.Length - 1 - i] = p[i + 1]; }
            return o;
        }
        static void Emit(List<(float[] Pts, long A, long B)> segs, List<int> chain, int k, Rgba col, int layer, List<VectorPath> paths)
        {
            var pts = new List<float>();
            for (int m = k; m < chain.Count; m++)
            {
                var p = segs[chain[m]].Pts;
                pts.AddRange(m == k ? p : p.AsSpan(2).ToArray());
            }
            if (pts.Count >= 6) paths.Add(new VectorPath(col, pts.ToArray(), layer));
        }
    }

    /// <summary>Cuts each hole of a layer's outlines [<paramref name="first"/>, end) into the smallest outline of the same
    /// colour around it, joined by a two-way bridge. A hole is an outline with its fill on the outside: outlines run with
    /// the fill on their right (a run that closes on itself with the fill on its fill0 side, <paramref name="keptLeft"/>,
    /// on its left), so the fill is outside when the outline turns the other way. Every outline is drawn as one filled
    /// polygon and a mask clips to their union, so a hole left as its own outline would be drawn filled; the bridged
    /// outline has the same even-odd inside as the outline and its hole together, so the hit test is unchanged.</summary>
    static void BridgeHoles(List<VectorPath> paths, int first, List<bool> keptLeft)
    {
        int n = paths.Count - first;
        if (n < 2) return;
        var box = new (float X0, float Y0, float X1, float Y1)[n];
        var area = new double[n];
        for (int i = 0; i < n; i++)
        {
            var p = paths[first + i].Points;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int k = 0; k < p.Length; k += 2)
            {
                x0 = Math.Min(x0, p[k]); x1 = Math.Max(x1, p[k]); y0 = Math.Min(y0, p[k + 1]); y1 = Math.Max(y1, p[k + 1]);
            }
            box[i] = (x0, y0, x1, y1);
            area[i] = Area(p);
        }
        // the fill is inside an outline whose area is positive with the fill on its right
        bool FillInside(int i) => (area[i] > 0) != (i < keptLeft.Count && keptLeft[i]);
        var parent = new int[n];
        bool any = false;
        for (int i = 0; i < n; i++)
        {
            parent[i] = -1;
            if (area[i] == 0 || FillInside(i)) continue;
            for (int j = 0; j < n; j++)
            {
                if (j == i || area[j] == 0 || !FillInside(j) || paths[first + j].Color != paths[first + i].Color) continue;
                var (a, b) = (box[i], box[j]);
                if (a.X0 < b.X0 || a.Y0 < b.Y0 || a.X1 > b.X1 || a.Y1 > b.Y1 || Math.Abs(area[j]) <= Math.Abs(area[i])) continue;
                if (parent[i] >= 0 && Math.Abs(area[j]) >= Math.Abs(area[parent[i]])) continue;
                if (Inside(paths[first + i].Points, paths[first + j].Points)) parent[i] = j;
            }
            any |= parent[i] >= 0;
        }
        if (!any) return;
        var holes = new List<int>[n];
        for (int i = 0; i < n; i++)
            if (parent[i] >= 0) (holes[parent[i]] ??= new List<int>()).Add(i);
        var outp = new List<VectorPath>(n);
        for (int i = 0; i < n; i++)
        {
            if (parent[i] >= 0) continue;
            var pp = paths[first + i];
            if (holes[i] == null) { outp.Add(pp); continue; }
            var poly = new List<(float X, float Y)>(pp.Points.Length / 2);
            for (int k = 0; k < pp.Points.Length; k += 2) poly.Add((pp.Points[k], pp.Points[k + 1]));
            Open(poly);
            var rest = new List<List<(float X, float Y)>>();
            var left = new List<VectorPath>();
            var src = new Dictionary<List<(float X, float Y)>, VectorPath>();
            foreach (int h in holes[i])
            {
                var hp = paths[first + h].Points;
                var hl = new List<(float X, float Y)>(hp.Length / 2);
                for (int k = 0; k < hp.Length; k += 2) hl.Add((hp[k], hp[k + 1]));
                Open(hl);
                if (area[h] * area[i] > 0) hl.Reverse();   // a hole runs the other way round, so the bridged outline stays simple
                rest.Add(hl);
                src[hl] = paths[first + h];
            }
            // right-most holes first, each bridged to the nearest outline point it can see through which the game's
            // triangulation still cuts the outline; a hole no such bridge serves stays its own outline, as before
            if (!EarClips(poly)) { foreach (var hl in rest) left.Add(src[hl]); rest.Clear(); }
            rest.Sort((p, q) => q.Max(v => v.X).CompareTo(p.Max(v => v.X)));
            while (rest.Count > 0)
            {
                var hl = rest[0];
                rest.RemoveAt(0);
                int m = 0;
                for (int k = 1; k < hl.Count; k++) if (hl[k].X > hl[m].X) m = k;
                var mp = hl[m];
                List<(float X, float Y)> done = null;
                int tried = 0;
                foreach (int c in Enumerable.Range(0, poly.Count).OrderBy(k => D2(poly[k], mp)))
                {
                    if (D2(poly[c], mp) != 0 && !Sees(mp, poly[c], poly, hl, rest)) continue;
                    var joined = new List<(float X, float Y)>(poly.Count + hl.Count + 2);
                    joined.AddRange(poly.Take(c + 1));
                    for (int k = 0; k <= hl.Count; k++) joined.Add(hl[(m + k) % hl.Count]);
                    joined.Add(poly[c]);
                    joined.AddRange(poly.Skip(c + 1));
                    if (EarClips(joined)) { done = joined; break; }
                    if (++tried == 8) break;
                }
                if (done != null) poly = done;
                else left.Add(src[hl]);
            }
            var flat = new float[poly.Count * 2];
            for (int k = 0; k < poly.Count; k++) { flat[2 * k] = poly[k].X; flat[2 * k + 1] = poly[k].Y; }
            outp.Add(left.Count == holes[i].Count ? pp : new VectorPath(pp.Color, flat, pp.Layer));
            outp.AddRange(left);
        }
        paths.RemoveRange(first, n);
        paths.AddRange(outp);

        // Godot's polygon triangulation (core/math/triangulate.cpp, Geometry2D.TriangulatePolygon, which DrawColoredPolygon
        // and the mask outline use): ear clipping with a strict pass, then a relaxed one that allows flat ears and points
        // on an ear's edge; false where it gives up, so the outline would not be drawn
        static bool EarClips(List<(float X, float Y)> q)
        {
            int n = q.Count;
            if (n < 3) return false;
            float a2 = 0;
            for (int p = n - 1, k = 0; k < n; p = k++) a2 += q[p].X * q[k].Y - q[k].X * q[p].Y;
            var v = new int[n];
            for (int k = 0; k < n; k++) v[k] = a2 > 0 ? k : n - 1 - k;
            bool relaxed = false;
            int nv = n, count = 2 * nv;
            for (int w0 = nv - 1; nv > 2;)
            {
                if (0 >= count--)
                {
                    if (relaxed) return false;
                    count = 2 * nv; relaxed = true;
                }
                int u = w0; if (nv <= u) u = 0;
                w0 = u + 1; if (nv <= w0) w0 = 0;
                int w = w0 + 1; if (nv <= w) w = 0;
                if (!Snip(q, u, w0, w, nv, v, relaxed)) continue;
                Array.Copy(v, w0 + 1, v, w0, nv - w0 - 1);
                nv--; count = 2 * nv;
            }
            return true;
        }
        static bool Snip(List<(float X, float Y)> q, int u, int v, int w, int n, int[] idx, bool relaxed)
        {
            var (a, b, c) = (q[idx[u]], q[idx[v]], q[idx[w]]);
            float threshold = relaxed ? -1e-5f : 1e-5f;
            if (threshold > (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) return false;
            float ax = c.X - b.X, ay = c.Y - b.Y, bx = a.X - c.X, by = a.Y - c.Y, cx = b.X - a.X, cy = b.Y - a.Y;
            for (int p = 0; p < n; p++)
            {
                if (p == u || p == v || p == w) continue;
                var pt = q[idx[p]];
                float ab = ax * (pt.Y - b.Y) - ay * (pt.X - b.X), ca = cx * (pt.Y - a.Y) - cy * (pt.X - a.X), bc = bx * (pt.Y - c.Y) - by * (pt.X - c.X);
                if (relaxed ? ab > 0 && bc > 0 && ca > 0 : ab >= 0 && bc >= 0 && ca >= 0) return false;
            }
            return true;
        }
        // a written-out closing point would sit next to the bridge as an edge of no length, which the triangulation rejects
        static void Open(List<(float X, float Y)> q) { if (q.Count > 3 && q[0] == q[^1]) q.RemoveAt(q.Count - 1); }
        static double D2((float X, float Y) a, (float X, float Y) b) => (double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y);
        // a point of p that is not a point of q decides whether p lies inside q (same-colour outlines do not cross)
        static bool Inside(float[] p, float[] q)
        {
            var qs = new HashSet<(float, float)>();
            for (int k = 0; k < q.Length; k += 2) qs.Add((q[k], q[k + 1]));
            for (int k = 0; k < p.Length; k += 2)
                if (!qs.Contains((p[k], p[k + 1]))) return InPoly(p[k], p[k + 1], q);
            return false;
        }
        static bool InPoly(double x, double y, IReadOnlyList<float> q)
        {
            bool c = false;
            for (int i = 0, j = q.Count - 2; i < q.Count; j = i, i += 2)
                if ((q[i + 1] > y) != (q[j + 1] > y) && x < (q[j] - q[i]) * (y - q[i + 1]) / (q[j + 1] - q[i + 1]) + q[i]) c = !c;
            return c;
        }
        static bool InList(double x, double y, List<(float X, float Y)> q)
        {
            bool c = false;
            for (int i = 0, j = q.Count - 1; i < q.Count; j = i++)
                if ((q[i].Y > y) != (q[j].Y > y) && x < (q[j].X - q[i].X) * (y - q[i].Y) / (q[j].Y - q[i].Y) + q[i].X) c = !c;
            return c;
        }
        static double Cross((float X, float Y) o, (float X, float Y) a, (float X, float Y) b) =>
            (double)(a.X - o.X) * (b.Y - o.Y) - (double)(a.Y - o.Y) * (b.X - o.X);
        static bool Crosses((float X, float Y) a, (float X, float Y) b, List<(float X, float Y)> q)
        {
            for (int i = 0, j = q.Count - 1; i < q.Count; j = i++)
            {
                double d1 = Cross(a, b, q[j]), d2 = Cross(a, b, q[i]), d3 = Cross(q[j], q[i], a), d4 = Cross(q[j], q[i], b);
                if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
            }
            return false;
        }
        // the bridge from hole point a to outline point b crosses no edge and runs through the filled part
        static bool Sees((float X, float Y) a, (float X, float Y) b, List<(float X, float Y)> poly, List<(float X, float Y)> hole,
            List<List<(float X, float Y)>> rest)
        {
            if (Crosses(a, b, poly) || Crosses(a, b, hole)) return false;
            foreach (var r in rest) if (Crosses(a, b, r)) return false;
            double mx = (a.X + (double)b.X) / 2, my = (a.Y + (double)b.Y) / 2;
            if (!InList(mx, my, poly) || InList(mx, my, hole)) return false;
            foreach (var r in rest) if (InList(mx, my, r)) return false;
            return true;
        }
    }

    static double Area(float[] p)
    {
        double a = 0;
        for (int i = 0, j = p.Length - 2; i < p.Length; j = i, i += 2) a += (double)p[j] * p[i + 1] - (double)p[i] * p[j + 1];
        return a / 2;
    }

    /// <summary>Puts a layer's outlines [<paramref name="first"/>, end) in drawing order, larger first: each outline is drawn
    /// as a filled polygon, so a fill that lies in another fill's hole is drawn over it; of two equal ones the hole goes
    /// first (a hole runs the other way round from its fill's largest outline). The hit test does not depend on the order.</summary>
    static void DrawOrder(List<VectorPath> paths, int first)
    {
        var outer = new Dictionary<Rgba, double>();
        var keyed = new List<(VectorPath P, double Abs, bool Hole, int Index)>();
        for (int i = first; i < paths.Count; i++)
        {
            double a = Area(paths[i].Points);
            if (!outer.TryGetValue(paths[i].Color, out var o) || Math.Abs(a) > Math.Abs(o)) outer[paths[i].Color] = a;
        }
        for (int i = first; i < paths.Count; i++)
        {
            double a = Area(paths[i].Points);
            keyed.Add((paths[i], Math.Abs(a), a * outer[paths[i].Color] < 0, i));
        }
        keyed.Sort((p, q) => p.Abs != q.Abs ? q.Abs.CompareTo(p.Abs) : p.Hole != q.Hole ? (p.Hole ? -1 : 1) : p.Index.CompareTo(q.Index));
        for (int i = 0; i < keyed.Count; i++) paths[first + i] = keyed[i].P;
    }

    void ReadFillStyles(SwfReader r, int ver, Character c, List<Rgba> table = null)
    {
        int n = r.U8();
        if (n == 0xFF && ver >= 2) n = r.U16();
        for (int i = 0; i < n; i++) ReadFillStyle(r, ver, c, table);
    }

    void ReadFillStyle(SwfReader r, int ver, Character c, List<Rgba> table = null)
    {
        int t = r.U8();
        if (t != 0x00) table?.Add(null);
        switch (t)
        {
            case 0x00: { var col = ver >= 3 ? ReadRgba(r) : ReadRgb(r); c.SolidFill ??= col; table?.Add(col); break; }
            case 0x10: case 0x12: case 0x13:
            {
                ReadMatrix(r);
                int cnt = r.U8() & 15;   // spread and interpolation in the high bits
                for (int i = 0; i < cnt; i++) { r.U8(); if (ver >= 3) ReadRgba(r); else ReadRgb(r); }
                if (t == 0x13) r.Fixed8();
                break;
            }
            case 0x40: case 0x41: case 0x42: case 0x43:
            {
                int id = r.U16();
                var m = ReadMatrix(r);
                if (id != 0xFFFF) c.BitmapFills.Add(new BitmapFill(id, m, FillSampling.Linear(t, morph: false), t == 0x40 || t == 0x42));
                break;
            }
            default: throw new InvalidDataException("fill style type 0x" + t.ToString("x"));
        }
    }

    void ReadLineStyles(SwfReader r, int ver, Character c)
    {
        int n = r.U8();
        if (n == 0xFF && ver >= 2) n = r.U16();
        for (int i = 0; i < n; i++)
        {
            r.U16();                                   // width
            if (ver < 4) { if (ver >= 3) ReadRgba(r); else ReadRgb(r); continue; }
            int f1 = r.U8(), f2 = r.U8();
            if (((f1 >> 4) & 3) == 2) r.U16();         // miter limit
            if ((f1 & 8) != 0) ReadFillStyle(r, ver, c); else ReadRgba(r);
        }
    }

    // ---- post processing ----------------------------------------------------------------------------------

    void Finish()
    {
        foreach (var (id, name) in SymbolClasses) if (Characters.TryGetValue(id, out var c)) c.ClassName = name;
        foreach (var (id, name) in Exports) if (Characters.TryGetValue(id, out var c)) c.ExportName = name;
        foreach (var c in Characters.Values)
            if (c.Text?.FontId is int fid && FontNames.TryGetValue(fid, out var fn)) c.Text.FontName = fn;
        if (SymbolClasses.TryGetValue(0, out var rootClass)) RootClass = rootClass;
        skipped = null;
        if (light) return;   // no sprite or button of a light movie has its definition (SkipCharacter)
        var memo = new Dictionary<int, Rect>(); var busy = new HashSet<int>();
        foreach (var c in Characters.Values) if (c.Kind is CharKind.Sprite or CharKind.Button) c.Bounds = BoundsOf(c.Id, memo, busy);
    }

    public string RootClass;

    /// <summary>Union of every placement a sprite ever makes (all frames), in the sprite's own space.</summary>
    Rect BoundsOf(int id, Dictionary<int, Rect> memo, HashSet<int> busy)
    {
        if (memo.TryGetValue(id, out var r)) return r;
        if (!Characters.TryGetValue(id, out var c)) return null;
        if (c.Kind is not (CharKind.Sprite or CharKind.Button)) return c.Bounds;
        if (!busy.Add(id)) return null;                // cycle
        Rect u = null;
        if (c.Kind == CharKind.Button)
        {
            foreach (var b in c.Button) u = Rect.Union(u, b.Matrix.Transform(BoundsOf(b.CharacterId, memo, busy)));
        }
        else
        {
            // a move without a new matrix keeps the old one, so track the last matrix per depth
            var chars = new Dictionary<int, int>();
            var mats = new Dictionary<int, Matrix>();
            foreach (var f in c.Timeline.Frames)
                foreach (var op in f)
                {
                    if (op.Place == null) { chars.Remove(op.RemoveDepth); mats.Remove(op.RemoveDepth); continue; }
                    var p = op.Place;
                    if (p.CharacterId is int cid) { chars[p.Depth] = cid; if (!p.Move) mats[p.Depth] = Matrix.Identity; }
                    if (p.Matrix != null) mats[p.Depth] = p.Matrix;
                    if (p.ClipDepth != null) continue;   // masks do not add to the visible extent
                    if (chars.TryGetValue(p.Depth, out var ch))
                        u = Rect.Union(u, (mats.TryGetValue(p.Depth, out var mm) ? mm : Matrix.Identity).Transform(BoundsOf(ch, memo, busy)));
                }
        }
        busy.Remove(id);
        memo[id] = u;
        return u;
    }
}
