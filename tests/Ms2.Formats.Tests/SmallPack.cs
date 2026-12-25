using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Maple2.File.IO.Crypto.Common;
using Ms2.Formats.Pack;

namespace Ms2.Formats.Tests;

/// <summary>
/// A client Data folder of a few entries, written by the test (no game data): an archive of the first layout with its list and
/// its entries coded as the client's are, so a test can damage a byte of one entry or of the list and see what the readers do.
/// </summary>
sealed class SmallPack : IDisposable
{
    const uint Coded = 0xee000009;
    readonly string dir = Path.Combine(Path.GetTempPath(), "ms2-small-" + Guid.NewGuid().ToString("N"));
    readonly Dictionary<string, (int At, int Length)> places = new();

    public string List => Path.Combine(dir, "Xml.m2h");
    public string Body => Path.Combine(dir, "Xml.m2d");

    public SmallPack(params (string Name, string Text)[] entries)
    {
        Directory.CreateDirectory(Path.Combine(dir, "Resource"));
        using var body = new MemoryStream();
        using var table = new MemoryStream();
        var names = new StringBuilder();
        for (int i = 0; i < entries.Length; i++)
        {
            var plain = Encoding.UTF8.GetBytes(entries[i].Text);
            var (coded, packed) = Code(plain);
            var row = new byte[0x30];
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(4), i + 1);
            BinaryPrimitives.WriteUInt32LittleEndian(row.AsSpan(8), Coded);
            BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(0x10), body.Length);
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(0x18), coded.Length);
            BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(0x20), packed);
            BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(0x28), plain.Length);
            table.Write(row);
            places[entries[i].Name] = ((int)body.Length, coded.Length);
            body.Write(coded);
            names.Append($"{i + 1},{entries[i].Name}\r\n");
        }
        File.WriteAllBytes(Body, body.ToArray());

        var list = Encoding.UTF8.GetBytes(names.ToString());
        var (listCoded, listPacked) = Code(list);
        var (tableCoded, tablePacked) = Code(table.ToArray());
        var head = new byte[4 + 0x3c];
        BinaryPrimitives.WriteUInt32LittleEndian(head, PackIndex.MagicV1);
        void Put(int at, long v) => BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(4 + at), v);
        Put(4, tablePacked); Put(12, tableCoded.Length); Put(20, list.Length); Put(28, listPacked); Put(36, listCoded.Length);
        Put(44, entries.Length); Put(0x34, table.Length);
        File.WriteAllBytes(List, [.. head, .. listCoded, .. tableCoded]);
    }

    /// <summary>zlib, the archive's cipher, base64. The cipher is its own inverse, and the reader's decode undoes a base64 first.</summary>
    static (byte[] Coded, int Packed) Code(byte[] plain)
    {
        using var z = new MemoryStream();
        using (var d = new ZLibStream(z, CompressionLevel.Optimal, true)) d.Write(plain);
        var block = Encoding.ASCII.GetBytes(Convert.ToBase64String(z.GetBuffer(), 0, (int)z.Length));
        int n = PackSet.Decode(PackVersion.MS2F, (ulong)z.Length, (Encryption)Coded, block);
        return (Encoding.ASCII.GetBytes(Convert.ToBase64String(block, 0, n)), (int)z.Length);
    }

    public PackSet Open() => new(dir);

    /// <summary>Changes the entry's coded bytes in the archive file.</summary>
    public SmallPack Damage(string entry, Action<Memory<byte>> change) => Change(Body, places[entry].At, places[entry].Length, change);

    /// <summary>Changes the list file's bytes.</summary>
    public SmallPack DamageList(Action<Memory<byte>> change) => Change(List, 0, (int)new FileInfo(List).Length, change);

    SmallPack Change(string file, int at, int length, Action<Memory<byte>> change)
    {
        var all = File.ReadAllBytes(file);
        change(all.AsMemory(at, length));
        File.WriteAllBytes(file, all);
        return this;
    }

    public void Dispose() => Directory.Delete(dir, true);
}
