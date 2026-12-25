using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;
using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Formats.Text;

/// <summary>
/// The Xml.m2d tables read from their bytes: one pass over the UTF-8 text writes where each element, attribute and text
/// lies into two flat arrays, and a table reads its rows from those (<see cref="Node"/>). No object per element and no
/// string per attribute: a value is a slice of the file until a reader asks for a string or a number. The answers are
/// <see cref="PackXml.Parse"/>'s for every file: this reader takes the plain XML the tables are written in, and hands
/// everything else (a document type, a namespace, a name outside ASCII, whatever an XML reader refuses) to PackXml.Parse
/// and lists its tree in the same form. Dispose gives the arrays back; no <see cref="Node"/> may be used after it.
/// </summary>
public sealed class TableXml : IDisposable
{
    // an element, or a text of its parent (NameLength is then -1 less the text's length)
    struct Item
    {
        public int Name, NameLength;     // element: its name; text: where its text lies
        public int Attr, AttrCount;      // element: its attributes; text: (0, 1 = to be decoded)
        public int Child, Next;          // the first child and the next sibling, 0 = none (0 is the root, no one's child)
    }

    struct Attr
    {
        public int Name;
        public ushort NameLength, Hash;
        public int Value, ValueLength;   // ValueLength's top bit: to be decoded (an entity or white space other than a space)
    }

    const int Escaped = int.MinValue;

    byte[] text;
    bool rented;
    Item[] items = ArrayPool<Item>.Shared.Rent(256);
    Attr[] attrs = ArrayPool<Attr>.Shared.Rent(1024);
    int itemCount, attrCount;

    TableXml() { }

    /// <summary>Whether the fast pass took the file (false: PackXml.Parse read it).</summary>
    public bool Plain { get; private set; }
    public int ElementCount { get; private set; }
    public int AttributeCount => attrCount;

    /// <summary>The root element; default (<see cref="Node.Exists"/> false) for a document without one.</summary>
    public Node Root => itemCount == 0 ? default : new Node(this, 0);

    /// <summary>How many elements and texts the file has, in document order (<see cref="At"/>).</summary>
    public int ItemCount => itemCount;

    /// <summary>The element at a place in document order, default when a text is there.</summary>
    public Node At(int i) => items[i].NameLength < 0 ? default : new Node(this, i);

    /// <summary>
    /// Where the text of <paramref name="row"/>, a child of the root, lies in the bytes that were read: a document of its own, so
    /// a reader that keeps the bytes and these places lists a row when it is asked for (<see cref="Read(byte[])"/> of the part)
    /// and does not hold the whole file's list. Default when the file was not plain or text lies between the rows.
    /// </summary>
    public (int Start, int Length) RowText(Node row)
    {
        if (!Plain || lent || kept || !row.Exists) return default;
        int start = items[row.Index].Name - 1, next = items[row.Index].Next;
        int end = next == 0 ? text.AsSpan().LastIndexOf("</"u8) : items[next].NameLength < 0 ? -1 : items[next].Name - 1;
        return end > start ? (start, end - start) : default;
    }

    /// <summary>A document already in memory in the same form (the tests); it is copied.</summary>
    public static implicit operator TableXml(XDocument doc) => doc?.Root == null ? null : Of(doc.Root);

    /// <summary>
    /// Whether a read failed on the file itself: no XML, or an entry its archive does not give back whole (a damaged or cut-off
    /// install; what is thrown depends on the byte that changed). A table passes over such a file, as the client does where its
    /// reader gives no document, and keeps the rows of the others.
    /// </summary>
    public static bool Unreadable(Exception e) =>
        e is System.Xml.XmlException or InvalidDataException or FormatException or IOException or UnauthorizedAccessException;

    public static TableXml Read(PackSet packs, string archive, string entry)
    {
        var data = packs.ReadRented(archive, entry, out int length, out bool lent);
        return Read(data, length, lent);
    }

    /// <summary>Reads <paramref name="data"/>, which must stay as it is until the reader is disposed. Throws what PackXml.Parse throws.</summary>
    public static TableXml Read(byte[] data) => Read(data, data.Length, false);

    /// <summary>A tree already in memory in the same form, for a reader of nodes that is given one.</summary>
    public static TableXml Of(XElement root)
    {
        var t = new TableXml();
        t.From(new XDocument(new XElement(root)));
        return t;
    }

    bool lent;   // text is PackSet.ReadRented's
    bool kept;   // the arrays are this object's own (Keep)

    /// <summary>
    /// For a reader that keeps the tree: the lists and the text in arrays of their own size, the rented ones given back. Without it
    /// each kept file holds the smallest rented arrays there are, 22 KB for a file of a few hundred bytes. Dispose does nothing after it.
    /// </summary>
    public TableXml Keep()
    {
        if (items == null || kept) return this;
        var (i, a, t) = (items, attrs, text);
        items = i.AsSpan(0, itemCount).ToArray();
        attrs = a.AsSpan(0, attrCount).ToArray();
        if (rented || lent) text = t.AsSpan(0, length).ToArray();
        ArrayPool<Item>.Shared.Return(i);
        ArrayPool<Attr>.Shared.Return(a);
        if (rented) ArrayPool<byte>.Shared.Return(t);
        if (lent) PackSet.Return(t);
        rented = lent = false;
        kept = true;
        return this;
    }

    /// <summary>The bytes the lists and the text take.</summary>
    internal long Held => items.LongLength * System.Runtime.CompilerServices.Unsafe.SizeOf<Item>() + attrs.LongLength * System.Runtime.CompilerServices.Unsafe.SizeOf<Attr>() + text.LongLength;

    int length;  // how much of text is used

    static TableXml Read(byte[] data, int length, bool lent)
    {
        var x = new TableXml { text = data, lent = lent, length = length };
        if (x.Scan(length)) { x.Plain = true; return x; }
        XDocument doc;
        try { doc = PackXml.Parse(data.AsSpan(0, length).ToArray()); }
        catch { x.Dispose(); throw; }
        if (lent) PackSet.Return(data);
        x.lent = false;
        x.From(doc);
        return x;
    }

    public void Dispose()
    {
        if (items == null || kept) return;
        ArrayPool<Item>.Shared.Return(items);
        ArrayPool<Attr>.Shared.Return(attrs);
        if (rented) ArrayPool<byte>.Shared.Return(text);
        if (lent) PackSet.Return(text);
        items = null; attrs = null; text = null;
    }

    // ---- the pass over the text ----------------------------------------------------------------------------------------

    const byte Space = 1, NameStart = 2, NamePart = 4, Stop = 8;   // Stop: ends the plain part of an attribute value
    static readonly byte[] Class = MakeClass();
    static byte[] MakeClass()
    {
        var c = new byte[256];
        foreach (char s in " \t\r\n") c[s] |= Space;
        for (int i = 'a'; i <= 'z'; i++) c[i] |= NameStart | NamePart;
        for (int i = 'A'; i <= 'Z'; i++) c[i] |= NameStart | NamePart;
        c['_'] |= NameStart | NamePart;
        for (int i = '0'; i <= '9'; i++) c[i] |= NamePart;
        c['-'] |= NamePart; c['.'] |= NamePart;
        foreach (char s in "\"'<&\t\r\n") c[s] |= Stop;
        return c;
    }

    static readonly SearchValues<byte> Control = SearchValues.Create(
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 11, 12, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31]);

    static ushort HashOf(ReadOnlySpan<byte> n) => (ushort)(n.Length * 0x9E5 ^ n[0] * 0x1F ^ n[n.Length >> 1] * 0x3D1 ^ n[^1] * 0x6B);

    static ushort HashOf(string n) => (ushort)(n.Length * 0x9E5 ^ (byte)n[0] * 0x1F ^ (byte)n[n.Length >> 1] * 0x3D1 ^ (byte)n[^1] * 0x6B);

    // true: every element is listed as PackXml.Parse reads it; false: the text is not plain, nothing listed counts
    bool Scan(int length)
    {
        ReadOnlySpan<byte> s = text.AsSpan(0, length);
        int p = 0;
        while (s[p..].StartsWith("\uFEFF"u8)) p += 3;
        if (s.ContainsAny(Control) || s.IndexOf("\uFFFE"u8) >= 0 || s.IndexOf("\uFFFF"u8) >= 0 || !Utf8.IsValid(s)) return false;
        ref byte cls = ref Class[0];
        if (s[p..].StartsWith("<?xml"u8))
        {
            int e = s[p..].IndexOf("?>"u8);
            if (e < 0 || !PlainDeclaration(s.Slice(p + 5, e - 5))) return false;
            p += e + 2;
        }
        Span<int> open = stackalloc int[64], last = stackalloc int[64];   // per depth: the open element, and its last child (0 = none yet)
        int depth = 0;
        bool ended = false;
        while (true)
        {
            int lt = s[p..].IndexOf((byte)'<');
            var between = lt < 0 ? s[p..] : s.Slice(p, lt);
            if (between.Length > 0 && !Blank(between))
            {
                if (depth == 0 || between.IndexOf("]]>"u8) >= 0) return false;
                int kind = Decodes(between);
                if (kind < 0) return false;
                if (kind == 0 || !BlankWithEntities(between)) AddText(p, between.Length, kind, open, last, depth);
            }
            if (lt < 0) return ended && depth == 0;
            p += lt + 1;
            if (p >= length) return false;
            byte c = s[p];
            if (c == '/')
            {
                if (depth == 0) return false;
                ref readonly var o = ref items[open[depth - 1]];
                p++;
                if (length - p <= o.NameLength || !s.Slice(p, o.NameLength).SequenceEqual(s.Slice(o.Name, o.NameLength))) return false;
                p += o.NameLength;
                while (p < length && (Unsafe.Add(ref cls, s[p]) & Space) != 0) p++;
                if (p >= length || s[p] != '>') return false;
                p++;
                if (--depth == 0) ended = true;
                continue;
            }
            if (c == '!')
            {
                if (s[p..].StartsWith("!--"u8))
                {
                    int e = s[(p + 3)..].IndexOf("--"u8);
                    if (e < 0 || p + 5 + e >= length || s[p + 5 + e] != '>') return false;   // "--" inside a comment is refused
                    p += e + 6;
                    continue;
                }
                if (depth > 0 && s[p..].StartsWith("![CDATA["u8))
                {
                    int e = s[(p + 8)..].IndexOf("]]>"u8);
                    if (e < 0) return false;
                    if (s.Slice(p + 8, e).IndexOf((byte)'\r') >= 0) return false;
                    AddText(p + 8, e, 0, open, last, depth);
                    p += e + 11;
                    continue;
                }
                return false;
            }
            if ((Unsafe.Add(ref cls, c) & NameStart) == 0 || (depth == 0 && ended)) return false;   // a processing instruction too
            int name = p;
            while (p < length && (Unsafe.Add(ref cls, s[p]) & NamePart) != 0) p++;
            if (p >= length) return false;
            int at = AddItem(depth, open, last);
            int nameLength = p - name, first = attrCount;
            ElementCount++;
            ulong seen = 0;
            bool empty;
            while (true)
            {
                int gap = p;
                while (p < length && (Unsafe.Add(ref cls, s[p]) & Space) != 0) p++;
                if (p >= length) return false;
                c = s[p];
                if (c == '>') { p++; empty = false; break; }
                if (c == '/')
                {
                    if (++p >= length || s[p] != '>') return false;
                    p++; empty = true; break;
                }
                if (gap == p || (Unsafe.Add(ref cls, c) & NameStart) == 0) return false;
                int an = p;
                while (p < length && (Unsafe.Add(ref cls, s[p]) & NamePart) != 0) p++;
                int al = p - an;
                while (p < length && (Unsafe.Add(ref cls, s[p]) & Space) != 0) p++;
                if (p >= length || s[p] != '=') return false;
                p++;
                while (p < length && (Unsafe.Add(ref cls, s[p]) & Space) != 0) p++;
                if (p >= length) return false;
                byte quote = s[p];
                if (quote != '"' && quote != '\'' || al > 255) return false;
                int v = ++p;
                bool decode = false;
                while (true)
                {
                    while (p < length && (Unsafe.Add(ref cls, s[p]) & Stop) == 0) p++;
                    if (p >= length) return false;
                    c = s[p];
                    if (c == quote) break;
                    if (c == '<') return false;
                    if (c is (byte)'"' or (byte)'\'') { p++; continue; }
                    decode = true;
                    if (c == '&') { int e = Entity(s[p..], out _); if (e == 0) return false; p += e; }
                    else p++;
                }
                var nm = s.Slice(an, al);
                if (nm.SequenceEqual("xmlns"u8)) return false;
                ushort hash = HashOf(nm);
                ulong bit = 1ul << ((hash ^ hash >> 6) & 63);
                if ((seen & bit) != 0)
                    for (int i = first; i < attrCount; i++)
                        if (attrs[i].Hash == hash && s.Slice(attrs[i].Name, attrs[i].NameLength).SequenceEqual(nm)) return false;
                seen |= bit;
                if (attrCount == attrs.Length) Grow(ref attrs, attrCount);
                attrs[attrCount++] = new Attr { Name = an, NameLength = (ushort)al, Hash = hash, Value = v, ValueLength = decode ? p - v | Escaped : p - v };
                p++;
            }
            items[at] = new Item { Name = name, NameLength = nameLength, Attr = first, AttrCount = attrCount - first };
            if (empty) { if (depth == 0) ended = true; }
            else
            {
                if (depth == open.Length) return false;
                open[depth] = at; last[depth] = 0; depth++;
            }
        }
    }

    static bool Blank(ReadOnlySpan<byte> s)
    {
        foreach (byte b in s) if ((Class[b] & Space) == 0) return false;
        return true;
    }

    // white space written as entities is white space to an XML reader: such a text between two elements is none
    static bool BlankWithEntities(ReadOnlySpan<byte> s)
    {
        for (int p = 0; p < s.Length;)
            if (s[p] != '&') { if ((Class[s[p++]] & Space) == 0) return false; }
            else
            {
                p += Entity(s[p..], out int c);
                if (c is not (' ' or '\t' or '\r' or '\n')) return false;
            }
        return true;
    }

    // a declaration an XML reader takes: version 1.0, then encoding and standalone; other forms go to PackXml.Parse
    static bool PlainDeclaration(ReadOnlySpan<byte> s)
    {
        int step = 0;
        while (true)
        {
            int p = 0;
            while (p < s.Length && (Class[s[p]] & Space) != 0) p++;
            if (p == s.Length) return step > 0;
            if (p == 0) return false;
            s = s[p..];
            int eq = s.IndexOf((byte)'=');
            if (eq < 0 || eq + 2 >= s.Length || s[eq + 1] is not ((byte)'"' or (byte)'\'')) return false;
            int end = s[(eq + 2)..].IndexOf(s[eq + 1]);
            if (end < 0) return false;
            var name = s[..eq];
            var value = s.Slice(eq + 2, end);
            if (step == 0 && name.SequenceEqual("version"u8) && value.SequenceEqual("1.0"u8)) step = 1;
            else if (step == 1 && name.SequenceEqual("encoding"u8) && (value.SequenceEqual("utf-8"u8) || value.SequenceEqual("UTF-8"u8) || value.SequenceEqual("euc-kr"u8))) step = 2;
            else if (step is 1 or 2 && name.SequenceEqual("standalone"u8) && (value.SequenceEqual("yes"u8) || value.SequenceEqual("no"u8))) step = 3;
            else return false;
            s = s[(eq + 3 + end)..];
        }
    }

    // whether a text has something to decode (1), nothing (0) or something no XML reader takes (-1)
    static int Decodes(ReadOnlySpan<byte> s)
    {
        int kind = s.IndexOf((byte)'\r') >= 0 ? 1 : 0;
        for (int p = 0; ;)
        {
            int i = s[p..].IndexOf((byte)'&');
            if (i < 0) return kind;
            int e = Entity(s[(p + i)..], out _);
            if (e == 0) return -1;
            kind = 1;
            p += i + e;
        }
    }

    // the length of the entity at the start of s and its character, or 0: not one of XML's own or a character XML allows
    static int Entity(ReadOnlySpan<byte> s, out int c)
    {
        c = 0;
        if (s.StartsWith("&amp;"u8)) { c = '&'; return 5; }
        if (s.StartsWith("&lt;"u8)) { c = '<'; return 4; }
        if (s.StartsWith("&gt;"u8)) { c = '>'; return 4; }
        if (s.StartsWith("&quot;"u8)) { c = '"'; return 6; }
        if (s.StartsWith("&apos;"u8)) { c = '\''; return 6; }
        if (!s.StartsWith("&#"u8)) return 0;
        int end = s[..Math.Min(s.Length, 12)].IndexOf((byte)';');
        if (end < 3) return 0;
        bool hex = s[2] == 'x';
        var digits = s[(hex ? 3 : 2)..end];
        if (digits.Length == 0) return 0;
        foreach (byte d in digits)
        {
            int n = d is >= (byte)'0' and <= (byte)'9' ? d - '0' : hex && (d | 32) is >= 'a' and <= 'f' ? (d | 32) - 'a' + 10 : -1;
            if (n < 0) return 0;
            c = c * (hex ? 16 : 10) + n;
            if (c > 0x10FFFF) return 0;
        }
        return c is 9 or 10 or 13 or (>= 0x20 and < 0xD800) or (>= 0xE000 and < 0xFFFE) or >= 0x10000 ? end + 1 : 0;
    }

    static void Grow<T>(ref T[] a, int count)
    {
        var b = ArrayPool<T>.Shared.Rent(a.Length * 2);
        Array.Copy(a, b, count);
        ArrayPool<T>.Shared.Return(a);
        a = b;
    }

    // a new item linked as the last child of the open element
    int AddItem(int depth, Span<int> open, Span<int> last)
    {
        if (itemCount == items.Length) Grow(ref items, itemCount);
        int at = itemCount++;
        if (depth > 0) Link(open[depth - 1], ref last[depth - 1], at);
        return at;
    }

    void Link(int parent, ref int last, int at)
    {
        if (last == 0) items[parent].Child = at; else items[last].Next = at;
        last = at;
    }

    void AddText(int start, int length, int decode, Span<int> open, Span<int> last, int depth)
    {
        int at = AddItem(depth, open, last);
        items[at] = new Item { Name = start, NameLength = -1 - length, AttrCount = decode };
    }

    // ---- a tree of PackXml.Parse in the same form -------------------------------------------------------------------------

    void From(XDocument doc)
    {
        itemCount = attrCount = ElementCount = 0;
        text = ArrayPool<byte>.Shared.Rent(4096);
        rented = true;
        int at = 0;
        if (doc.Root != null) Add(doc.Root, ref at);
        length = at;
    }

    int Put(string s, ref int at)
    {
        int n = Encoding.UTF8.GetByteCount(s);
        while (at + n > text.Length) Grow(ref text, at);
        Encoding.UTF8.GetBytes(s, text.AsSpan(at));
        at += n;
        return n;
    }

    // a name of a namespace keeps it ("{uri}name"), so a reader that asks for the plain name does not find it, as in the tree
    int Add(XElement e, ref int at)
    {
        if (itemCount == items.Length) Grow(ref items, itemCount);
        int me = itemCount++;
        ElementCount++;
        int name = at, nameLength = Put(e.Name.ToString(), ref at), first = attrCount;
        foreach (var a in e.Attributes())
        {
            int an = at, al = Put(a.Name.ToString(), ref at), v = at, vl = Put(a.Value, ref at);
            if (attrCount == attrs.Length) Grow(ref attrs, attrCount);
            attrs[attrCount++] = new Attr { Name = an, NameLength = (ushort)al, Hash = HashOf(text.AsSpan(an, al)), Value = v, ValueLength = vl };
        }
        items[me] = new Item { Name = name, NameLength = nameLength, Attr = first, AttrCount = attrCount - first };
        int last = 0;
        foreach (var n in e.Nodes())
        {
            int child;
            if (n is XElement c) child = Add(c, ref at);
            else if (n is XText t)
            {
                if (itemCount == items.Length) Grow(ref items, itemCount);
                child = itemCount++;
                int start = at;
                items[child] = new Item { Name = start, NameLength = -1 - Put(t.Value, ref at) };
            }
            else continue;
            Link(me, ref last, child);
        }
        return me;
    }

    // ---- values -------------------------------------------------------------------------------------------------------------

    // an escaped value as XML reads it: entities replaced; in an attribute each white space (and a line end of two) is a space,
    // in a text a line end is one line feed
    string Decoded(int start, int length, bool attribute)
    {
        var s = text.AsSpan(start, length);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        int n = 0;
        for (int p = 0; p < s.Length;)
        {
            byte b = s[p];
            if (b == '&')
            {
                p += Entity(s[p..], out int c);
                n += new Rune(c).EncodeToUtf8(buffer.AsSpan(n));
                continue;
            }
            p++;
            if (b == '\r') { if (p < s.Length && s[p] == '\n') p++; b = (byte)'\n'; }
            buffer[n++] = attribute && b is (byte)'\n' or (byte)'\t' ? (byte)' ' : b;
        }
        var r = Encoding.UTF8.GetString(buffer, 0, n);
        ArrayPool<byte>.Shared.Return(buffer);
        return r;
    }

    int Find(in Item e, string name)
    {
        if (e.AttrCount == 0 || name.Length == 0) return -1;
        ushort hash = HashOf(name);
        var a = attrs.AsSpan(e.Attr, e.AttrCount);
        for (int i = 0; i < a.Length; i++)
            if (a[i].Hash == hash && a[i].NameLength == name.Length && Ascii.Equals(text.AsSpan(a[i].Name, a[i].NameLength), name)) return e.Attr + i;
        return -1;
    }

    /// <summary>One element, read like the XElement it stands for; a default one (<see cref="Exists"/> false) is a missing
    /// element and answers as one without attributes and children.</summary>
    public readonly struct Node
    {
        readonly TableXml doc;
        readonly int at;
        internal Node(TableXml doc, int at) { this.doc = doc; this.at = at; }
        internal int Index => at;

        public bool Exists => doc != null;

        /// <summary>A tree as a node, for the callers that hold one (the tests); it is copied. None for no tree.</summary>
        public static implicit operator Node(XElement tree) => tree == null ? default : Of(tree).Root;

        public string Name => doc == null ? null : Encoding.UTF8.GetString(doc.text, doc.items[at].Name, doc.items[at].NameLength);
        public bool Is(string name) => doc != null && doc.items[at].NameLength == name.Length && Ascii.Equals(doc.text.AsSpan(doc.items[at].Name, name.Length), name);

        /// <summary>The attribute's value, null when missing (the string cast of an XAttribute).</summary>
        public string this[string name]
        {
            get
            {
                if (doc == null) return null;
                int i = doc.Find(doc.items[at], name);
                return i < 0 ? null : doc.ValueOf(i);
            }
        }

        public bool Has(string name) => doc != null && doc.Find(doc.items[at], name) >= 0;

        /// <summary>
        /// The attribute's bytes in the file when they are its value as they stand; false for a missing one. A value with an
        /// entity in it is decoded into bytes of its own.
        /// </summary>
        public bool TryGet(string name, out ReadOnlySpan<byte> value)
        {
            int i = doc == null ? -1 : doc.Find(doc.items[at], name);
            if (i < 0) { value = default; return false; }
            ref readonly var a = ref doc.attrs[i];
            value = a.ValueLength >= 0 ? doc.text.AsSpan(a.Value, a.ValueLength) : Encoding.UTF8.GetBytes(doc.ValueOf(i));
            return true;
        }

        public int AttributeCount => doc == null ? 0 : doc.items[at].AttrCount;
        /// <summary>The n-th attribute in file order.</summary>
        public (string Name, string Value) Attribute(int n)
        {
            int i = doc.items[at].Attr + n;
            return (Encoding.UTF8.GetString(doc.text, doc.attrs[i].Name, doc.attrs[i].NameLength), doc.ValueOf(i));
        }

        /// <summary>The first child of the name.</summary>
        public Node Element(string name)
        {
            foreach (var c in Elements(name)) return c;
            return default;
        }

        /// <summary>The children, or those of the name, in file order.</summary>
        public Children Elements(string name = null) => new(doc, doc == null ? 0 : doc.items[at].Child, name);

        /// <summary>The element as a tree of its own, for a reader that still takes one.</summary>
        public XElement ToXElement()
        {
            if (doc == null) return null;
            var e = new XElement(XName.Get(Name));
            for (int i = 0; i < AttributeCount; i++) { var (name, value) = Attribute(i); e.SetAttributeValue(XName.Get(name), value); }
            for (int c = doc.items[at].Child; c != 0; c = doc.items[c].Next)
                e.Add(doc.items[c].NameLength < 0 ? new XText(doc.TextOf(c)) : new Node(doc, c).ToXElement());
            return e;
        }

        /// <summary>Every text below the element in one (XElement.Value).</summary>
        public string Value
        {
            get
            {
                if (doc == null || doc.items[at].Child == 0) return "";
                int c = doc.items[at].Child;
                if (doc.items[c].NameLength < 0 && doc.items[c].Next == 0) return doc.TextOf(c);
                var b = new StringBuilder();
                doc.Append(at, b);
                return b.ToString();
            }
        }
    }

    string ValueOf(int i)
    {
        ref readonly var a = ref attrs[i];
        return a.ValueLength >= 0 ? Encoding.UTF8.GetString(text, a.Value, a.ValueLength) : Decoded(a.Value, a.ValueLength & int.MaxValue, true);
    }

    string TextOf(int i)
    {
        ref readonly var t = ref items[i];
        int n = -1 - t.NameLength;
        return t.AttrCount == 0 ? Encoding.UTF8.GetString(text, t.Name, n) : Decoded(t.Name, n, false);
    }

    void Append(int at, StringBuilder b)
    {
        for (int c = items[at].Child; c != 0; c = items[c].Next)
            if (items[c].NameLength < 0) b.Append(TextOf(c)); else Append(c, b);
    }

    public readonly struct Children(TableXml doc, int first, string name)
    {
        public Enumerator GetEnumerator() => new(doc, first, name);
        public bool Any() => GetEnumerator().MoveNext();
        public int Count() { int n = 0; foreach (var _ in this) n++; return n; }
        /// <summary>The children as a list, for a reader that takes a sequence.</summary>
        public List<Node> ToList() { var l = new List<Node>(); foreach (var c in this) l.Add(c); return l; }
    }

    public struct Enumerator(TableXml doc, int first, string name)
    {
        int next = first, now;
        public readonly Node Current => new(doc, now);
        public bool MoveNext()
        {
            while (next != 0)
            {
                now = next;
                next = doc.items[now].Next;
                if (doc.items[now].NameLength >= 0 && (name == null || Current.Is(name))) return true;
            }
            return false;
        }
    }
}
