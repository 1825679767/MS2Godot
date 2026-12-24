// Layouts adapted from the Maple2 server (AGPL-3.0, github.com/MS2Community/Maple2) and checked against the restored client and recorded KMS2 traffic.
using System.IO.Compression;
using System.Numerics;
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>A position in the sync records: three i16, scaled 1:1 (the server adds a 0.001 rounding offset when it widens them; here they stay raw).</summary>
public readonly record struct Vector3S(short X, short Y, short Z) {
    public Vector3 ToVector3() => new(X, Y, Z);
}

public readonly record struct Rgba(byte B, byte G, byte R, byte A);

/// <summary>The 20 byte equip color: three colors, an index (-1 for none) and a palette id.</summary>
public readonly record struct EquipColor(Rgba Primary, Rgba Secondary, Rgba Tertiary, int Index, int PaletteId)
{
    /// <summary>An item without a colour: index -1, the rest 0 (EquipColorInfo::EquipColorInfo @0x140598b80). A server takes
    /// index 0 for a palette's first row.</summary>
    public static readonly EquipColor None = new(default, default, default, -1, 0);
    /// <summary>Whether the record carries a dye of its own. A palette row's colours come with an alpha; a colour set by hand
    /// (CItemExtraData::SetSlotRgbComponent @0x140599ea0, the picker's 0xRRGGBB value) keeps alpha 0 and clears the index to -1 and the
    /// palette to 0, and the client draws it as it is (alpha is not read, util.cpp:245). An all-zero record is no dye.</summary>
    public bool IsDyed => Primary.A != 0 || Secondary.A != 0 || Tertiary.A != 0
        || (Index == -1 && PaletteId == 0 && (Rgb(Primary) | Rgb(Secondary) | Rgb(Tertiary)) != 0);
    static int Rgb(Rgba c) => c.R | c.G | c.B;
}

/// <summary>Thrown when a packet does not parse to its last byte.</summary>
public sealed class PacketLayoutException : Exception {
    public PacketLayoutException(string msg) : base(msg) { }
}

public static class ReaderExt {
    public static Vector3 ReadVec3(this ByteReader r) => new(r.ReadFloat(), r.ReadFloat(), r.ReadFloat());
    public static Vector3S ReadVec3S(this ByteReader r) => new(r.ReadShort(), r.ReadShort(), r.ReadShort());
    public static Rgba ReadRgba(this ByteReader r) => new(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
    public static EquipColor ReadEquipColor(this ByteReader r) => new(r.ReadRgba(), r.ReadRgba(), r.ReadRgba(), r.ReadInt(), r.ReadInt());
    /// <summary>EquipColorInfo::WriteToStream (@0x1405991a0 area): three colours (B, G, R, A each), the colour id and the palette id.</summary>
    public static void WriteEquipColor(this ByteWriter w, EquipColor c) {
        foreach (var g in new[] { c.Primary, c.Secondary, c.Tertiary }) { w.WriteByte(g.B); w.WriteByte(g.G); w.WriteByte(g.R); w.WriteByte(g.A); }
        w.WriteInt(c.Index); w.WriteInt(c.PaletteId);
    }
    public static ushort ReadUShort(this ByteReader r) => (ushort) r.ReadShort();
    public static uint ReadUInt(this ByteReader r) => (uint) r.ReadInt();
    public static ulong ReadULong(this ByteReader r) => (ulong) r.ReadLong();

    /// <summary>Ends a packet reader: every byte must be consumed.</summary>
    public static void ExpectEnd(this ByteReader r, string what) {
        if (r.Available != 0) throw new PacketLayoutException($"{what}: {r.Available} bytes left over");
    }

    /// <summary>What to size a list with before its entries are read: <paramref name="count"/> from the wire, but never more than the
    /// bytes left can hold (<paramref name="entryBytes"/>: the smallest entry) and 0 for a negative one. The loop that reads the entries
    /// still runs to the count and ends at the first one that is not there.</summary>
    public static int Room(this ByteReader r, int count, int entryBytes) => Math.Clamp(count, 0, r.Available / entryBytes);

    /// <summary>An i32 count of entries of at least <paramref name="entryBytes"/> each that an array is made for: a count past the bytes
    /// left is a broken packet and nothing is allocated for it; a negative one is 0 (the client's signed loop reads none).</summary>
    public static int ReadCount(this ByteReader r, int entryBytes, string what) => r.CheckCount(r.ReadInt(), entryBytes, what);

    /// <summary><see cref="ReadCount"/> for a count that is already read.</summary>
    public static int CheckCount(this ByteReader r, int n, int entryBytes, string what) {
        if (n > r.Available / entryBytes) throw new PacketLayoutException($"{what} count {n}, {r.Available} bytes left");
        return Math.Max(n, 0);
    }

    /// <summary>The most a deflated block may inflate to. The largest block the client reads (a player's worn items) is a few KB.</summary>
    public const int MaxInflated = 16 << 20;

    /// <summary>WriteDeflated: bool deflated, i32 size, then raw bytes, or (BE i32 inflated length + zlib stream). As
    /// CByteBuffer::Uncompress (commonfiles/stream.cpp:70-85): a deflated block of 4 bytes or less or with a negative length is
    /// refused, and the output never grows past the length its header gives; <see cref="MaxInflated"/> bounds that length.</summary>
    public static ByteReader ReadDeflated(this ByteReader r) {
        bool deflated = r.ReadBool();
        int size = r.ReadInt();
        if (size < 0 || size > r.Available) throw new PacketLayoutException($"deflated block size {size}");
        byte[] data = r.ReadBytes(size);
        if (!deflated) return new ByteReader(data);
        if (size <= 4) throw new PacketLayoutException($"deflated block size {size}");
        int inflated = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
        if (inflated < 0 || inflated > MaxInflated) throw new PacketLayoutException($"deflated block inflates to {inflated} bytes");
        using var zs = new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress);
        var ms = new MemoryStream(Math.Min(inflated, 4 * data.Length));
        var part = new byte[4096];
        for (int n; ms.Length <= inflated && (n = zs.Read(part)) > 0;) ms.Write(part, 0, n);
        if (ms.Length != inflated) throw new PacketLayoutException($"inflated {ms.Length} bytes{(ms.Length > inflated ? " or more" : "")}, header said {inflated}");
        return new ByteReader(ms.ToArray());
    }
}
