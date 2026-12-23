using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>Writes the raw bytes of a <see cref="BalanceSet"/> as a server does (docs/server-extensions.md, Balance tables).</summary>
public sealed class BalanceBytes
{
    readonly List<(string Key, string Value)> texts = new();
    readonly SortedDictionary<byte, List<(long Key, long[] Fields)>> sections = new();

    public BalanceBytes Text(string key, string value) { texts.Add((key, value)); return this; }

    public BalanceBytes Row(BalanceSection section, long key, params long[] fields) => Row((byte)section, key, fields);

    public BalanceBytes Row(byte section, long key, params long[] fields)
    {
        if (!sections.TryGetValue(section, out var rows)) sections[section] = rows = new();
        rows.Add((key, fields));
        return this;
    }

    public byte[] Raw(byte version = 1)
    {
        var to = new MemoryStream();
        to.WriteByte(version);
        Varint(to, (ulong)texts.Count);
        foreach (var (key, value) in texts) { Text(to, key); Text(to, value); }
        Varint(to, (ulong)sections.Count);
        foreach (var (id, rows) in sections)
        {
            to.WriteByte(id);
            Varint(to, (ulong)rows.Count);
            foreach (var (key, fields) in rows)
            {
                Number(to, key);
                Varint(to, (ulong)fields.Length);
                foreach (long field in fields) Number(to, field);
            }
        }
        return to.ToArray();
    }

    public BalanceSet Set() => BalanceSet.Read(Raw());

    public BalanceOverlay Overlay()
    {
        var overlay = new BalanceOverlay();
        overlay.Set(Set());
        return overlay;
    }

    public static byte[] Hash(byte[] raw) => SHA256.HashData(raw);

    public static byte[] Deflate(byte[] raw)
    {
        var to = new MemoryStream();
        using (var deflate = new DeflateStream(to, CompressionLevel.Optimal)) deflate.Write(raw);
        return to.ToArray();
    }

    static void Varint(Stream to, ulong value)
    {
        for (; value >= 0x80; value >>= 7) to.WriteByte((byte)(value | 0x80));
        to.WriteByte((byte)value);
    }

    static void Number(Stream to, long value) => Varint(to, (ulong)(value << 1) ^ (ulong)(value >> 63));

    static void Text(Stream to, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        Varint(to, (ulong)bytes.Length);
        to.Write(bytes);
    }
}
