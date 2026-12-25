using System.Buffers.Binary;

namespace Ms2.Formats.Nif;

/// <summary>
/// A decoded struct or block: field name -> value, in file order.
/// Values: long (integer basics), float (float/hfloat), NifStruct, long[]/float[] (basic arrays),
/// <see cref="RawBytes"/> (binary arrays), <see cref="KeyRows"/> (animation keys), object[] (other arrays of structs or of rows).
/// </summary>
public sealed class NifStruct : Dictionary<string, object>
{
    public string Type;

    public NifStruct() { }
    public NifStruct(int capacity) : base(capacity) { }

    public long Int(string k) => this[k] switch { long l => l, float f => (long)f, _ => throw new InvalidCastException(k) };
    public float Float(string k) => this[k] switch { float f => f, long l => l, _ => throw new InvalidCastException(k) };
    public NifStruct Struct(string k) => (NifStruct)this[k];
    public long[] Ints(string k) => this[k] as long[] ?? Array.Empty<long>();
    public float[] Floats(string k) => this[k] as float[] ?? Array.Empty<float>();
    public NifStruct[] Structs(string k) => this[k] switch { object[] a => a.Cast<NifStruct>().ToArray(), KeyRows r => r.Structs(), _ => Array.Empty<NifStruct>() };
    public byte[] Bytes(string k) => this[k] switch { byte[] b => b, RawBytes r => r.Span.ToArray(), long[] l => l.Select(x => (byte)x).ToArray(), _ => throw new InvalidCastException(k) };
    /// <summary><see cref="Bytes"/> without a copy where the value is still in the file's bytes.</summary>
    public ReadOnlySpan<byte> ByteSpan(string k) => this[k] is RawBytes r ? r.Span : Bytes(k);
    public bool Has(string k) => ContainsKey(k);
    public long IntOr(string k, long def) => TryGetValue(k, out var v) && v is long l ? l : def;
}

/// <summary>A binary array where it lies in the file's bytes (which the file holds anyway, <see cref="NifFile.Raw"/>).</summary>
public sealed class RawBytes
{
    readonly byte[] file;
    readonly int start;
    public int Length { get; }
    public ReadOnlySpan<byte> Span => file.AsSpan(start, Length);
    public RawBytes(byte[] file, int start, int length) { _ = file.AsSpan(start, length); this.file = file; this.start = start; Length = length; }
}

/// <summary>
/// A Key or QuatKey array of floats where it lies in the file's bytes: a row a key (Time, Value, then Forward and Backward of a
/// quadratic one or the TBC of a TBC one). A model exported with its animation holds tens of thousands of them, and most readers of
/// the file ask for none; one that wants them as structs gets them from <see cref="Structs"/>.
/// </summary>
public sealed class KeyRows
{
    readonly byte[] file;
    readonly int start;
    readonly Func<NifReader, NifStruct> read;
    readonly NifSpec spec;
    public int Count { get; }
    /// <summary>Floats a key.</summary>
    public int Width { get; }
    internal KeyRows(NifSpec spec, byte[] file, int start, int count, int width, Func<NifReader, NifStruct> read)
    {
        if ((long)count * width * 4 > file.Length - start) throw new ArgumentException("the keys go past the end of the file");
        this.spec = spec; this.file = file; this.start = start; this.read = read; Count = count; Width = width;
    }
    public float At(int key, int k) => BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(start + (key * Width + k) * 4));
    public NifStruct[] Structs()
    {
        var r = new NifReader(spec, file, start);
        var o = new NifStruct[Count];
        for (int i = 0; i < o.Length; i++) o[i] = read(r);
        return o;
    }
}

/// <summary>Reads nif.xml-described structs from a byte buffer (little endian).</summary>
public sealed class NifReader
{
    readonly NifSpec spec;
    readonly byte[] b;
    public int Pos;

    public NifReader(NifSpec spec, byte[] buf, int pos) { this.spec = spec; b = buf; Pos = pos; }

    static readonly Dictionary<string, (char fmt, int size)> Basic = new()
    {
        ["uint64"] = ('Q', 8), ["int64"] = ('q', 8), ["ulittle32"] = ('I', 4), ["uint"] = ('I', 4), ["int"] = ('i', 4),
        ["ushort"] = ('H', 2), ["short"] = ('h', 2), ["char"] = ('B', 1), ["sbyte"] = ('b', 1), ["byte"] = ('B', 1),
        ["normbyte"] = ('B', 1), ["bool"] = ('B', 1), ["BlockTypeIndex"] = ('H', 2), ["FileVersion"] = ('I', 4),
        ["float"] = ('f', 4), ["hfloat"] = ('e', 2), ["Ptr"] = ('i', 4), ["Ref"] = ('i', 4), ["StringOffset"] = ('I', 4),
        ["NiFixedString"] = ('I', 4),
    };

    public static bool IsBasic(string t) => Basic.ContainsKey(t);

    bool IsFloat(char f) => f == 'f' || f == 'e';

    long ReadInt(char f)
    {
        var s = b.AsSpan(Pos);
        long v = f switch
        {
            'Q' => (long)BinaryPrimitives.ReadUInt64LittleEndian(s),
            'q' => BinaryPrimitives.ReadInt64LittleEndian(s),
            'I' => BinaryPrimitives.ReadUInt32LittleEndian(s),
            'i' => BinaryPrimitives.ReadInt32LittleEndian(s),
            'H' => BinaryPrimitives.ReadUInt16LittleEndian(s),
            'h' => BinaryPrimitives.ReadInt16LittleEndian(s),
            'B' => s[0],
            'b' => (sbyte)s[0],
            _ => throw new InvalidOperationException(f.ToString()),
        };
        return v;
    }

    float ReadFloat(char f) => f == 'f'
        ? BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(Pos))
        : (float)BinaryPrimitives.ReadHalfLittleEndian(b.AsSpan(Pos));

    object ReadBasic(string t, int? n, bool binary)
    {
        var (f, size) = Basic[t];
        return ReadBasic(f, size, n, binary);
    }

    /// <summary>The basic read of a resolved storage type: its format and size, for a field that knows them.</summary>
    internal static bool BasicOf(string storage, out char fmt, out int size)
    {
        if (storage != null && Basic.TryGetValue(storage, out var fs)) { (fmt, size) = fs; return true; }
        fmt = '\0'; size = 0;
        return false;
    }

    object ReadBasic(char f, int size, int? n, bool binary)
    {
        if (n is null)
        {
            object v = IsFloat(f) ? (object)ReadFloat(f) : (object)ReadInt(f);
            Pos += size;
            return v;
        }
        int cnt = n.Value;
        if (binary)
        {
            var bytes = new RawBytes(b, Pos, cnt);
            Pos += cnt;
            return bytes;
        }
        if (IsFloat(f))
        {
            var a = new float[cnt];
            for (int i = 0; i < cnt; i++) { a[i] = ReadFloat(f); Pos += size; }
            return a;
        }
        var l = new long[cnt];
        for (int i = 0; i < cnt; i++) { l[i] = ReadInt(f); Pos += size; }
        return l;
    }

    object Value(string t, string tmpl, Dictionary<string, double> args, int? n, bool binary, string btype)
    {
        if (t == "#T#") t = tmpl;
        t = spec.Storage(t);
        if (Basic.ContainsKey(t)) return ReadBasic(t, n, binary);
        if (n is not null)
        {
            var a = new object[n.Value];
            for (int i = 0; i < a.Length; i++) a[i] = Struct(t, tmpl, args, btype);
            return a;
        }
        return Struct(t, tmpl, args, btype);
    }

    /// <summary>Value of a field whose own type is not the template: its storage, basic format and struct fields were resolved
    /// once (NifSpec.Fields), so this reads what Value(t, ...) reads without looking the type up again.</summary>
    object Value(NifField a, string t, string tmpl, Dictionary<string, double> args, int? n, bool binary, string btype)
    {
        if (a.Store == null) return Value(t, tmpl, args, n, binary, btype);
        if (a.Fmt != '\0') return ReadBasic(a.Fmt, a.Size, n, binary);
        var fields = a.Sub ??= spec.Fields(a.Store);
        if (n is not null)
        {
            if (n > 1 && a.Store is "Key" or "QuatKey" && Rows(fields, a.Store, tmpl, args, n.Value, btype) is { } rows) return rows;
            var arr = new object[n.Value];
            for (int i = 0; i < arr.Length; i++) arr[i] = Struct(fields, a.Store, tmpl, args, btype);
            return arr;
        }
        return Struct(fields, a.Store, tmpl, args, btype);
    }

    /// <summary>The key array left in the file's bytes (<see cref="KeyRows"/>), or null when its keys are not all floats: every key has the
    /// first one's fields, as what a key holds hangs on the array's key type alone.</summary>
    KeyRows Rows(List<NifField> fields, string name, string tmpl, Dictionary<string, double> args, int n, string btype)
    {
        int from = Pos, width = 0;
        var first = Struct(fields, name, tmpl, args, btype);
        int size = Pos - from;
        bool Floats(NifStruct s)
        {
            foreach (var v in s.Values)
                if (v is float) width++;
                else if (v is not NifStruct t || !Floats(t)) return false;
            return true;
        }
        Pos = from;
        if (!Floats(first) || width * 4 != size || size == 0) return null;
        var rows = new KeyRows(spec, b, from, n, width, r => r.Struct(fields, name, tmpl, args, btype));
        Pos = from + n * size;
        return rows;
    }

    internal static double ToNum(object o) => o switch
    {
        long l => l, float f => f, null => 0,
        Array a => a.Length != 0 ? 1 : 0,
        RawBytes r => r.Length != 0 ? 1 : 0,
        KeyRows k => k.Count != 0 ? 1 : 0,
        NifStruct s => s.Count != 0 ? 1 : 0,
        _ => 0,
    };

    public NifStruct Struct(string name, string tmpl, Dictionary<string, double> args, string btype) =>
        Struct(spec.Fields(name), name, tmpl, args, btype);

    NifStruct Struct(List<NifField> fields, string name, string tmpl, Dictionary<string, double> args, string btype)
    {
        var d = new NifStruct(fields.Count) { Type = name };
        var scope = new NifScope(d, args, spec);
        for (int fi = 0; fi < fields.Count; fi++)
        {
            var a = fields[fi];
            if (a.OnlyT != null && !spec.IsA(btype, a.OnlyT)) continue;
            if (a.ExcludeT != null && spec.IsA(btype, a.ExcludeT)) continue;
            if (a.Cond != null && a.Cond.Eval(scope) == 0) continue;
            Dictionary<string, double> sub = null;
            if (a.Args.Length > 0)
            {
                sub = new Dictionary<string, double>();
                foreach (var (k, e) in a.Args) sub[k] = e.Eval(scope);
            }
            var t = a.Type == "#T#" ? tmpl : a.Type;
            var ft = a.Template == "#T#" ? tmpl : a.Template;
            object v;
            if (a.Length != null)
            {
                int n = (int)a.Length.Eval(scope);
                if (a.Width != null)
                {
                    int[] widths;
                    var st = spec.Storage(t);
                    if (IsBasic(st) && d.TryGetValue(a.WidthName, out var wl) && wl is long[] arr)
                    {
                        widths = new int[arr.Length];
                        for (int i = 0; i < widths.Length; i++) widths[i] = (int)arr[i];
                    }
                    else
                    {
                        widths = new int[n];
                        Array.Fill(widths, (int)a.Width.Eval(scope));
                    }
                    var rows = new object[widths.Length];
                    for (int i = 0; i < rows.Length; i++) rows[i] = Value(a, t, ft, sub, widths[i], a.Binary, btype);
                    v = rows;
                }
                else v = Value(a, t, ft, sub, n, a.Binary, btype);
            }
            else v = Value(a, t, ft, sub, null, false, btype);
            d[a.Name] = v;
        }
        return d;
    }
}

/// <summary>
/// What a compiled expression's names resolve against while a struct is read: the fields read so far, the template
/// arguments and the file version. The order is the reader's: Version, User Version, BS Header*, #ARG*, then a field
/// (a\b walks sub-structs); a missing field is 0, an array or struct is 1 when not empty.
/// </summary>
internal readonly struct NifScope
{
    internal enum Kind : byte { Version, UserVersion, BsVersion, Arg, Field, Path }

    readonly NifStruct d;
    readonly Dictionary<string, double> args;
    readonly NifSpec spec;

    public NifScope(NifStruct d, Dictionary<string, double> args, NifSpec spec) { this.d = d; this.args = args; this.spec = spec; }

    internal static Kind Classify(string name) => name switch
    {
        "Version" => Kind.Version,
        "User Version" => Kind.UserVersion,
        _ when name.StartsWith("BS Header", StringComparison.Ordinal) => Kind.BsVersion,
        _ when name.StartsWith("#ARG", StringComparison.Ordinal) => Kind.Arg,
        _ when name.IndexOf('\\') < 0 => Kind.Field,
        _ => Kind.Path,
    };

    internal double Get(Kind kind, string name, string argKey, string[] path)
    {
        switch (kind)
        {
            case Kind.Version: return spec.Version;
            case Kind.UserVersion: return spec.UserVersion;
            case Kind.BsVersion: return spec.BsVersion;
            case Kind.Arg: return args[argKey];
            case Kind.Field: return d.TryGetValue(name, out var v) ? NifReader.ToNum(v) : 0;
        }
        object cur = d;
        foreach (var k in path)
            cur = cur is NifStruct s && s.TryGetValue(k, out var v) ? v : 0L;
        return NifReader.ToNum(cur);
    }
}
