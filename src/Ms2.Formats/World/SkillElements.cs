using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace Ms2.Formats.World;

/// <summary>
/// The &lt;skill&gt; elements of a data set's skill files in one block of bytes, read back one skill at a time: a session
/// casts a few hundred of the 9,400-9,900 skills, and the files (105 MB of XML nodes on the KMS data, 1.3 GB on the GMS2 data)
/// can only be read whole. Equal elements are kept once (a skill's levels mostly repeat their motions and attacks), every name
/// and value is an index into one list of strings, and a string is made on its first use and shared from then on.
/// <para>Kept: the elements, their attributes and their order. Not kept: comments, white space and text between the elements,
/// which no reader of a skill reads. An element holds every row of the file, whatever the features pick, so the block depends
/// on the pack only.</para>
/// </summary>
/// <remarks>The block: the counts of strings and skills and the length of the strings' UTF-8 (int each), the strings' ends (int
/// each), the skills' ids (uint, rising) and elements (int, the offset in the element bytes), the strings, the element bytes.
/// An element: its name, the count of its attributes, each one's name and value, the count of its children, each one as the
/// distance back to its own element; all varints. Read by any thread.</remarks>
public sealed class SkillElements
{
    const int Head = 12;

    readonly byte[] data;
    readonly int ends, ids, roots, text, elements;
    readonly string[] strings;
    readonly XName[] names;

    /// <summary>How many skills the block holds.</summary>
    public int Count { get; }

    /// <summary>The block's size in bytes.</summary>
    public int Size => data.Length;

    /// <summary>The block <paramref name="data"/> (<see cref="Writer.End"/>'s bytes), kept, not copied.</summary>
    /// <exception cref="InvalidDataException">The parts do not fit the block.</exception>
    public SkillElements(byte[] data)
    {
        this.data = data;
        if (data.Length < Head) throw new InvalidDataException("skill elements: no head");
        int stringCount = Int(0), textLength = Int(8);
        Count = Int(4);
        if (stringCount < 0 || Count < 0 || textLength < 0 || Head + 4L * stringCount + 8L * Count + textLength > data.Length)
            throw new InvalidDataException("skill elements: the parts do not fit");
        ends = Head;
        ids = ends + 4 * stringCount;
        roots = ids + 4 * Count;
        text = roots + 4 * Count;
        elements = text + textLength;
        strings = new string[stringCount];
        names = new XName[stringCount];
    }

    int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));

    /// <summary>The <paramref name="i"/>-th skill's id, rising.</summary>
    public uint Id(int i) => (uint)Int(ids + 4 * i);

    int Find(uint id)
    {
        int lo = 0, hi = Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            uint at = Id(mid);
            if (at == id) return mid;
            if (at < id) lo = mid + 1;
            else hi = mid - 1;
        }
        return -1;
    }

    /// <summary>Whether the files hold skill <paramref name="id"/>.</summary>
    public bool Has(uint id) => Find(id) >= 0;

    /// <summary>Skill <paramref name="id"/>'s element, made anew; null for an id the files do not hold.</summary>
    public XElement Element(uint id) => Find(id) is >= 0 and var i ? Make(Int(roots + 4 * i)) : null;

    XElement Make(int offset)
    {
        int at = elements + offset;
        var e = new XElement(Name(Varint(ref at)));
        for (int n = Varint(ref at); n > 0; n--)
        {
            var name = Name(Varint(ref at));
            e.Add(new XAttribute(name, Text(Varint(ref at))));
        }
        for (int n = Varint(ref at); n > 0; n--) e.Add(Make(offset - Varint(ref at)));
        return e;
    }

    int Varint(ref int at)
    {
        int v = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = data[at++];
            v |= (b & 0x7f) << shift;
            if (b < 0x80) return v;
        }
    }

    // two threads may both make a string; either one is the string
    string Text(int i)
    {
        if (strings[i] is { } made) return made;
        int start = i == 0 ? 0 : Int(ends + 4 * (i - 1));
        return strings[i] = Encoding.UTF8.GetString(data, text + start, Int(ends + 4 * i) - start);
    }

    XName Name(int i) => names[i] ??= XName.Get(Text(i));

    /// <summary>Makes a block from the elements, given in the files' order: a later skill replaces one with the same id.</summary>
    public sealed class Writer
    {
        readonly Dictionary<string, int> index = new();
        readonly List<string> strings = new();
        readonly List<byte> elements = new();
        readonly Dictionary<Bytes, int> kept = new();
        readonly SortedDictionary<uint, int> skills = new();

        /// <summary>An element's bytes with its children as offsets from the start, compared by value.</summary>
        readonly struct Bytes(byte[] value) : IEquatable<Bytes>
        {
            readonly byte[] value = value;
            readonly int hash = HashOf(value);
            static int HashOf(byte[] value) { var h = new HashCode(); h.AddBytes(value); return h.ToHashCode(); }
            public bool Equals(Bytes other) => hash == other.hash && value.AsSpan().SequenceEqual(other.value);
            public override bool Equals(object o) => o is Bytes b && Equals(b);
            public override int GetHashCode() => hash;
        }

        /// <summary>Skill <paramref name="id"/>'s element.</summary>
        public void Add(uint id, XElement skill) => skills[id] = Offset(skill);

        int Index(string s)
        {
            if (index.TryGetValue(s, out int i)) return i;
            index.Add(s, i = strings.Count);
            strings.Add(s);
            return i;
        }

        static void Varint(List<byte> to, int v)
        {
            for (; v >= 0x80; v >>= 7) to.Add((byte)(v | 0x80));
            to.Add((byte)v);
        }

        int Offset(XElement e)
        {
            // the children first: an element's own bytes name them by their place
            var children = new List<int>();
            foreach (var c in e.Elements()) children.Add(Offset(c));
            var head = new List<byte>();
            Varint(head, Index(e.Name.ToString()));
            int count = 0;
            foreach (var _ in e.Attributes()) count++;
            Varint(head, count);
            foreach (var a in e.Attributes())
            {
                Varint(head, Index(a.Name.ToString()));
                Varint(head, Index(a.Value));
            }
            Varint(head, children.Count);
            var whole = new List<byte>(head);
            foreach (int c in children) Varint(whole, c);
            var key = new Bytes(whole.ToArray());
            if (kept.TryGetValue(key, out int offset)) return offset;
            kept.Add(key, offset = elements.Count);
            elements.AddRange(head);
            foreach (int c in children) Varint(elements, offset - c);
            return offset;
        }

        /// <summary>The block of the skills given.</summary>
        public byte[] End()
        {
            int textLength = 0;
            foreach (var s in strings) textLength += Encoding.UTF8.GetByteCount(s);
            var data = new byte[Head + 4 * strings.Count + 8 * skills.Count + textLength + elements.Count];
            int at = 0;
            void Int(int v) { BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), v); at += 4; }
            Int(strings.Count);
            Int(skills.Count);
            Int(textLength);
            int end = 0;
            foreach (var s in strings) Int(end += Encoding.UTF8.GetByteCount(s));
            foreach (uint id in skills.Keys) Int((int)id);
            foreach (int root in skills.Values) Int(root);
            foreach (var s in strings) at += Encoding.UTF8.GetBytes(s, data.AsSpan(at));
            CollectionsMarshal.AsSpan(elements).CopyTo(data.AsSpan(at));
            return data;
        }
    }
}
