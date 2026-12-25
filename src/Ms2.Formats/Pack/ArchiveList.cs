using System.Buffers.Binary;
using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using Maple2.File.IO.Crypto.Common;

namespace Ms2.Formats.Pack;

/// <summary>
/// The file list of an archive read straight from its .m2h, as the client opens it (CPackFile::Open @0x1406af680): the stream's
/// header after the magic, then two coded blocks, the names ("index,hash,name" or "index,name" lines, CMS2FileString::Load) and the
/// table with one fixed header per file, joined by index. The headers are the client's structs (ms2filestring.h). The hash is the name
/// of the part file an entry of version 3 or 4 lies in (<see cref="PackIndex.IsSplit"/>); versions 1 and 2 have one file and no use for it.
/// </summary>
static class ArchiveList
{
    // the blocks' coding, not in the file: the client sets it (flags 9, 0, 0, 0xee: base64 over AES over zlib)
    const Encryption Coding = (Encryption)0xee000009;

    /// <summary>The entries by index, the order the package's reader has. Null for a list that is not laid out as the client's
    /// archives are (the caller asks the package's reader then).</summary>
    public static PackIndex.Entry[] Read(string m2h)
    {
        var file = File.ReadAllBytes(m2h);
        var version = (PackVersion)BinaryPrimitives.ReadUInt32LittleEndian(file);
        // the header's size, the place of the table's compressed size (its encoded size, then the list's three follow) and of the table's size
        int size, sizes, tableSizeAt, row;
        switch ((uint)version)
        {
            case PackIndex.MagicV1: size = 0x3c; sizes = 4; tableSizeAt = 0x34; row = 0x30; break;
            case PackIndex.MagicV2: size = 0x34; sizes = 4; tableSizeAt = 0x2c; row = 0x24; break;
            case PackIndex.MagicV3: case PackIndex.MagicV4: size = 0x38; sizes = 8; tableSizeAt = 0x30; row = 0x28; break;
            default: return null;
        }
        bool split = row == 0x28;
        ulong At(int i) => BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(4 + i));
        ulong tablePacked = At(sizes), tableCoded = At(sizes + 8), listLength = At(sizes + 16), listPacked = At(sizes + 24), listCoded = At(sizes + 32);
        ulong tableLength = At(tableSizeAt);
        ulong left = (ulong)(file.Length - 4 - size);
        if (listCoded > left || tableCoded > left - listCoded || tableLength % (ulong)row != 0 || listLength > int.MaxValue || tableLength > int.MaxValue) return null;
        var list = Block(version, file, 4 + size, (int)listCoded, listPacked, (int)listLength);
        var table = Block(version, file, 4 + size + (int)listCoded, (int)tableCoded, tablePacked, (int)tableLength);
        if (list == null || table == null) return null;

        int count = table.Length / row;
        var names = new string[count];
        var parts = split ? new string[count] : null;
        string part = "";
        int found = 0;
        for (var rest = list.AsSpan(); rest.Length > 0;)
        {
            int end = rest.IndexOf("\r\n"u8);
            var line = end < 0 ? rest : rest[..end];
            rest = end < 0 ? default : rest[(end + 2)..];
            if (line.Length == 0) continue;
            int comma = line.IndexOf((byte)',');
            if (comma < 0 || !Utf8Parser.TryParse(line[..comma], out int index, out int used) || used != comma) return null;
            var name = line[(comma + 1)..];
            int second = name.IndexOf((byte)',');
            if (split)
            {
                // the entries of a part mostly follow each other: one string for them
                var of = second < 0 ? default : name[..second];
                if (!Ascii.Equals(of, part))
                {
                    part = Encoding.UTF8.GetString(of);
                    if (!PartNameFits(part)) return null;
                }
            }
            if (second >= 0) name = name[(second + 1)..];
            if (name.Contains((byte)',') || index < 1 || index > count || names[index - 1] != null) return null;
            name.Replace((byte)'\\', (byte)'/');
            names[index - 1] = Encoding.UTF8.GetString(name);
            if (split) parts[index - 1] = part;
            found++;
        }
        if (found != count) return null;

        var entries = new PackIndex.Entry[count];
        for (int i = 0; i < count; i++)
        {
            var h = table.AsSpan(i * row, row);
            uint U(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadUInt32LittleEndian(s[o..]);
            ulong L(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadUInt64LittleEndian(s[o..]);
            int index = (int)U(h, 4);
            if (index < 1 || index > count || entries[index - 1] != null) return null;
            entries[index - 1] = row switch
            {
                0x30 => Made(U(h, 8), L(h, 0x10), U(h, 0x18), L(h, 0x20), L(h, 0x28)),
                0x24 => Made(U(h, 0), L(h, 0x1c), U(h, 8), L(h, 0xc), L(h, 0x14)),
                _ => Made(U(h, 0), L(h, 0x20), U(h, 8), L(h, 0x10), L(h, 0x18)),
            };
            PackIndex.Entry Made(uint flags, ulong offset, uint coded, ulong packed, ulong length) => new()
            {
                Name = names[index - 1], Ordinal = index - 1, Version = version, BufferFlag = (Encryption)flags, FileIndex = index,
                Offset = offset, EncodedFileSize = coded, CompressedFileSize = packed, FileSize = length, Part = parts?[index - 1] ?? "",
            };
        }
        return entries;
    }

    /// <summary>A part's name goes into a file name: letters and digits only (the Chinese files' are digits), so that no list names a file
    /// outside its folder.</summary>
    static bool PartNameFits(string name)
    {
        foreach (char c in name) if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) return false;
        return name.Length <= 200;
    }

    /// <summary>One coded block, decoded in place and inflated; null when it does not give <paramref name="length"/> bytes.</summary>
    static byte[] Block(PackVersion version, byte[] file, int at, int coded, ulong packed, int length)
    {
        int n = PackSet.Decode(version, packed, Coding, file.AsSpan(at, coded));
        if (n < 0 || length > n * (long)PackSet.MaxInflate) return null;   // no buffer by a length the block can not give
        var body = new byte[length];
        using var z = new ZLibStream(new MemoryStream(file, at, n, false), CompressionMode.Decompress);
        // the read past the last byte is what checks the stream's checksum
        return z.ReadAtLeast(body, length, throwOnEndOfStream: false) == length && z.ReadByte() < 0 ? body : null;
    }
}
