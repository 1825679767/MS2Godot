using System.Buffers.Binary;
using System.Text;

namespace Ms2.Formats.Nif;

/// <summary>A whole NIF / KF / KFM-free Gamebryo object file: header, decoded blocks, roots.</summary>
public sealed class NifFile
{
    public string HeaderLine;
    public uint Version, UserVersion;
    public List<string> Types = new();
    public List<NifStruct> Blocks = new();
    public List<string> Strings = new();
    public List<int> Roots = new();
    /// <summary>Each block's type name whole, as the header has it (<see cref="NifStruct.Type"/> is the part before the first
    /// '\x01'): an NiDataStream's carries its usage and access ("NiDataStream\x01usage\x01access", decimal).</summary>
    public List<string> BlockTypes = new();
    /// <summary>The file bytes and where each block lies in them (for diagnostics).</summary>
    public byte[] Raw; public List<(int start, int len)> BlockSpan = new();
    /// <summary>The "GlowModifier" float extra data the loading service adds to this copy's objects by block, from the nif's
    /// glow weight file (<see cref="Model.GlowWeights"/>); null when it has none. A value here overrides the file's own.</summary>
    public Dictionary<int, float> GlowModifiers;

    static readonly Encoding Latin1 = Encoding.Latin1;

    public static NifFile Load(NifSpec spec, byte[] b)
    {
        var n = new NifFile { Raw = b };
        int nl = Array.IndexOf(b, (byte)'\n');
        n.HeaderLine = Latin1.GetString(b, 0, nl);
        int o = nl + 1;
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)); o += 4; return v; }
        ushort U16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)); o += 2; return v; }
        byte[] Sized() { int len = (int)U32(); var s = b.AsSpan(o, len).ToArray(); o += len; return s; }

        n.Version = U32();
        o += 1;                                      // endian
        n.UserVersion = U32();
        int nb = (int)U32();
        if (n.Version >= 0x14090001u) Sized();       // metadata: only from 20.9.0.1 on (NiStream.cpp:867, :1046)
        int nt = U16();
        for (int i = 0; i < nt; i++) n.Types.Add(Latin1.GetString(Sized()));
        var idx = new ushort[nb];
        for (int i = 0; i < nb; i++) idx[i] = U16();
        var sizes = new uint[nb];
        for (int i = 0; i < nb; i++) sizes[i] = U32();
        int ns = (int)U32();
        U32();                                       // max string length
        for (int i = 0; i < ns; i++) n.Strings.Add(Latin1.GetString(Sized()));
        int ng = (int)U32();
        o += 4 * ng;
        for (int i = 0; i < nb; i++)
        {
            var raw = n.Types[idx[i] & 0x7fff];
            n.BlockTypes.Add(raw);
            var t = raw.Split('\x01')[0];
            var r = new NifReader(spec, b, o);
            var blk = r.Struct(t, null, null, t);
            if (r.Pos != o + sizes[i])
                throw new InvalidDataException($"block {i} {t}: read {r.Pos - o} of {sizes[i]} bytes");
            n.Blocks.Add(blk);
            n.BlockSpan.Add((o, (int)sizes[i]));
            o += (int)sizes[i];
        }
        int nr = (int)U32();
        for (int i = 0; i < nr; i++) { n.Roots.Add((int)U32()); }
        return n;
    }

    /// <summary>The name of the kf <paramref name="b"/>'s top object 0 when it is an NiSequenceData (its first field, a string
    /// index), the sequence an unnamed KFM row loads (NiActorManager::AddSequenceData, NiActorManager.cpp:293-329: the anim
    /// index stays 0 for KFM 2.5 and up, and GetObjectAt(0) not an NiSequenceData fails the row). Read from the header, the
    /// root list and that block's first four bytes only; null when root 0 is not an NiSequenceData or the file is not one
    /// this reader takes.</summary>
    public static string RootSequenceName(byte[] b)
    {
        try
        {
            int nl = Array.IndexOf(b, (byte)'\n');
            if (nl < 0) return null;
            int o = nl + 1;
            uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)); o += 4; return v; }
            ushort U16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)); o += 2; return v; }
            o += 4 + 1 + 4;                              // version, endian, user version
            int nb = (int)U32();
            o += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));      // metadata
            int nt = U16();
            int seqType = -1;
            for (int i = 0; i < nt; i++)
            {
                int len = (int)U32();
                var t = Latin1.GetString(b, o, len);
                int cut = t.IndexOf('\x01');
                if (seqType < 0 && (cut < 0 ? t : t[..cut]) == "NiSequenceData") seqType = i;
                o += len;
            }
            if (seqType < 0) return null;
            int idx = o;
            o += 2 * nb;
            int sizes = o;
            o += 4 * nb;
            int ns = (int)U32();
            U32();                                       // max string length
            int strings = o;
            for (int i = 0; i < ns; i++) o += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
            int ng = (int)U32();
            o += 4 * ng;
            int blocks = o;
            for (int i = 0; i < nb; i++) o += (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(sizes + 4 * i));
            if (U32() == 0) return null;                 // root count
            uint r0 = U32();
            if (r0 >= (uint)nb || (BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(idx + 2 * (int)r0)) & 0x7fff) != seqType) return null;
            int at0 = blocks;
            for (int i = 0; i < (int)r0; i++) at0 += (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(sizes + 4 * i));
            uint si = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at0));
            if (si >= (uint)ns) return null;
            int at = strings;
            for (uint k = 0; k < si; k++) at += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
            return Latin1.GetString(b, at + 4, (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)));
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { return null; }
    }

    public string Str(long i) => i < 0 || i == 0xFFFFFFFF || i >= Strings.Count ? null : Strings[(int)i];

    /// <summary>Reads a string-ish field: an index, or a struct with an Index field.</summary>
    public string StrField(NifStruct s, string field)
    {
        if (!s.TryGetValue(field, out var v)) return null;
        return v switch
        {
            long l => Str(l),
            NifStruct st when st.TryGetValue("Index", out var ix) && ix is long li => Str(li),
            _ => null,
        };
    }

    public string Name(int block) => StrField(Blocks[block], "Name");

    Dictionary<int, string> nodeNames;
    /// <summary>
    /// A scene object's name, unique in the file: a name more than one NiAVObject carries (an effect creature's
    /// mirrored leg bones named alike, a mesh named like a node) keeps it on the block GetObjectByName finds, the first in a preorder depth-first walk from the
    /// scene root (NiNode.cpp:732-750), and gets "#" + block index on the others. A controller is tied to its node
    /// block, not to the name, so both sides of a model (its bones, its controllers) use this.
    /// </summary>
    public string NodeName(int block)
    {
        if (nodeNames == null)
        {
            nodeNames = new Dictionary<int, string>();
            // the walk: each root (a block with children that no block lists as a child) in block order, then any
            // node it never reached in block order
            var kids = new Dictionary<int, long[]>();
            var isChild = new HashSet<long>();
            for (int i = 0; i < Blocks.Count; i++)
                if (Blocks[i].TryGetValue("Children", out var c) && c is long[] k) { kids[i] = k; foreach (var x in k) isChild.Add(x); }
            var order = new List<int>();
            var seenBlock = new HashSet<int>();
            void Walk(int b)
            {
                if (b < 0 || b >= Blocks.Count || !seenBlock.Add(b)) return;
                order.Add(b);
                if (kids.TryGetValue(b, out var k)) foreach (var x in k) Walk((int)x);
            }
            for (int i = 0; i < Blocks.Count; i++) if (!isChild.Contains(i) && kids.ContainsKey(i)) Walk(i);
            for (int i = 0; i < Blocks.Count; i++) if (!seenBlock.Contains(i)) order.Add(i);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (int i in order)
            {
                if (!Blocks[i].Has("Translation")) continue;           // any NiAVObject: GetObjectByName finds meshes too
                var n = Name(i);
                if (n != null && !seen.Add(n)) nodeNames[i] = n + "#" + i;
            }
        }
        return nodeNames.TryGetValue(block, out var u) ? u : Name(block);
    }
}
