using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>Where and when a screenshot was taken: the map's name and id (0 = none), the channel (0 = offline, no channel)
/// and the local time of the shot.</summary>
public readonly record struct ScreenshotPlace(string MapName, int MapId, int Channel, DateTimeOffset Time);

/// <summary>
/// Screenshot details (ours, not the original client's, which saves a bare YYYYMMDD_HHMMSS_NN.jpg): the map, channel and
/// time of the shot written into the image file (PNG iTXt chunks, a JPEG COM segment) and, as a further option, the map
/// name added to the file name. Off, the shot is written exactly as before (<see cref="SceneGameHotkeys.FormatScreenshotFileName"/>).
/// </summary>
public static class ScreenshotDetails
{
    /// <summary>The longest map name part of a file name, in UTF-16 units (file systems cap names at 255 bytes).</summary>
    public const int MaxNamePart = 48;
    public const string Software = "MS2Godot";

    static readonly byte[] PngSignature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

    /// <summary>The PNG text entries of a shot: Title "map (channel n)", Creation Time (ISO 8601 with offset), Software,
    /// then Map, Map Id and Channel; an empty map name or a 0 id or channel leaves its entry out.</summary>
    public static List<KeyValuePair<string, string>> Entries(ScreenshotPlace p)
    {
        var list = new List<KeyValuePair<string, string>>(6);
        string title = Title(p);
        if (title.Length > 0) list.Add(new("Title", title));
        list.Add(new("Creation Time", p.Time.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)));
        list.Add(new("Software", Software));
        if (!string.IsNullOrEmpty(p.MapName)) list.Add(new("Map", p.MapName));
        if (p.MapId != 0) list.Add(new("Map Id", p.MapId.ToString(CultureInfo.InvariantCulture)));
        if (p.Channel > 0) list.Add(new("Channel", p.Channel.ToString(CultureInfo.InvariantCulture)));
        return list;
    }

    /// <summary>"map (channel n)", the map alone offline, "" without a map name.</summary>
    public static string Title(ScreenshotPlace p)
    {
        if (string.IsNullOrEmpty(p.MapName)) return "";
        return p.Channel > 0 ? string.Create(CultureInfo.InvariantCulture, $"{p.MapName} (channel {p.Channel})") : p.MapName;
    }

    /// <summary>One line for a JPEG comment: "key: value" entries joined by "; ".</summary>
    public static string CommentText(ScreenshotPlace p)
    {
        var sb = new StringBuilder();
        foreach (var (k, v) in Entries(p))
        {
            if (sb.Length > 0) sb.Append("; ");
            sb.Append(k).Append(": ").Append(v);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The client's YYYYMMDD_HHMMSS_NN name (<see cref="SceneGameHotkeys.FormatScreenshotFileName"/>) with "_map" before the
    /// extension when <paramref name="mapName"/> leaves anything after <see cref="FileNamePart"/>.
    /// </summary>
    public static string FileName(DateTime localTime, int counter, bool png, string mapName)
    {
        string plain = SceneGameHotkeys.FormatScreenshotFileName(localTime, counter, png);
        string part = FileNamePart(mapName);
        if (part.Length == 0) return plain;
        int dot = plain.LastIndexOf('.');
        return plain.Substring(0, dot) + "_" + part + plain.Substring(dot);
    }

    /// <summary>
    /// A map name safe in a file name on Windows, macOS, Linux and Android: characters no file system takes (&lt; &gt; : " / \ | ? *,
    /// control characters) and runs of white space become one '-', leading and trailing '-', '.' and spaces go, and the
    /// result is cut to <see cref="MaxNamePart"/> without splitting a surrogate pair.
    /// </summary>
    public static string FileNamePart(string mapName)
    {
        if (string.IsNullOrEmpty(mapName)) return "";
        var sb = new StringBuilder(mapName.Length);
        bool dash = false;
        foreach (char c in mapName)
        {
            bool bad = char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*';
            if (bad)
            {
                if (!dash && sb.Length > 0) sb.Append('-');
                dash = true;
                continue;
            }
            sb.Append(c);
            dash = false;
        }
        string s = sb.ToString().Trim('-', '.', ' ');
        if (s.Length > MaxNamePart)
        {
            int cut = MaxNamePart;
            if (char.IsHighSurrogate(s[cut - 1])) cut--;
            s = s.Substring(0, cut).TrimEnd('-', '.', ' ');
        }
        return s;
    }

    /// <summary>
    /// <paramref name="png"/> with one uncompressed iTXt chunk per entry inserted before IEND (PNG 3rd edition 11.3.3.4:
    /// keyword 1-79 Latin-1 bytes, then compression flag 0, method 0, empty language tag and translated keyword, UTF-8
    /// text). The input is returned unchanged when it is not a PNG with an IEND chunk.
    /// </summary>
    public static byte[] AddPngText(byte[] png, IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        int iend = FindIend(png);
        if (iend < 0 || entries.Count == 0) return png;
        using var ms = new MemoryStream(png.Length + 64 * entries.Count);
        ms.Write(png, 0, iend);
        foreach (var (key, value) in entries)
        {
            byte[] k = Encoding.Latin1.GetBytes(key);
            if (k.Length is 0 or > 79) continue;
            byte[] v = Encoding.UTF8.GetBytes(value ?? "");
            var data = new byte[k.Length + 5 + v.Length];
            Buffer.BlockCopy(k, 0, data, 0, k.Length);   // keyword, null, flag 0, method 0, "" language, null, "" translated, null
            Buffer.BlockCopy(v, 0, data, k.Length + 5, v.Length);
            WriteChunk(ms, "iTXt"u8, data);
        }
        ms.Write(png, iend, png.Length - iend);
        return ms.ToArray();
    }

    /// <summary>The offset of the IEND chunk's length field, walking the chunks after the signature; -1 when there is none.</summary>
    public static int FindIend(byte[] png)
    {
        if (png == null || png.Length < PngSignature.Length + 12) return -1;
        for (int i = 0; i < PngSignature.Length; i++)
            if (png[i] != PngSignature[i]) return -1;
        int pos = PngSignature.Length;
        while (pos + 12 <= png.Length)
        {
            long len = (uint)(png[pos] << 24 | png[pos + 1] << 16 | png[pos + 2] << 8 | png[pos + 3]);
            if (png[pos + 4] == (byte)'I' && png[pos + 5] == (byte)'E' && png[pos + 6] == (byte)'N' && png[pos + 7] == (byte)'D') return pos;
            long next = pos + 12 + len;
            if (next > png.Length) return -1;
            pos = (int)next;
        }
        return -1;
    }

    static void WriteChunk(Stream s, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> be = stackalloc byte[4];
        WriteBigEndian(be, (uint)data.Length);
        s.Write(be);
        s.Write(type);
        s.Write(data, 0, data.Length);
        uint crc = Crc32(Crc32(0xffffffffu, type), data) ^ 0xffffffffu;
        WriteBigEndian(be, crc);
        s.Write(be);
    }

    static void WriteBigEndian(Span<byte> b, uint v)
    {
        b[0] = (byte)(v >> 24); b[1] = (byte)(v >> 16); b[2] = (byte)(v >> 8); b[3] = (byte)v;
    }

    static readonly uint[] CrcTable = MakeCrcTable();

    /// <summary>The PNG CRC-32 (ISO 3309, polynomial 0xedb88320) over <paramref name="data"/>, continuing <paramref name="crc"/>
    /// (start with 0xffffffff, finish with ^ 0xffffffff).</summary>
    public static uint Crc32(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
        return crc;
    }

    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    /// <summary>
    /// <paramref name="jpg"/> with a COM segment (0xFFFE) holding <paramref name="text"/> as UTF-8, placed after SOI and the
    /// APPn segments that follow it (JFIF needs APP0 right after SOI). Unchanged when it is not a JPEG, the text is empty,
    /// or the text is longer than one segment holds (65533 bytes).
    /// </summary>
    public static byte[] AddJpegComment(byte[] jpg, string text)
    {
        if (jpg == null || jpg.Length < 4 || jpg[0] != 0xff || jpg[1] != 0xd8 || string.IsNullOrEmpty(text)) return jpg;
        byte[] t = Encoding.UTF8.GetBytes(text);
        if (t.Length > 0xffff - 2) return jpg;
        int pos = 2;
        while (pos + 4 <= jpg.Length && jpg[pos] == 0xff && jpg[pos + 1] >= 0xe0 && jpg[pos + 1] <= 0xef)
        {
            int len = jpg[pos + 2] << 8 | jpg[pos + 3];
            if (len < 2 || pos + 2 + len > jpg.Length) return jpg;
            pos += 2 + len;
        }
        var outBytes = new byte[jpg.Length + 4 + t.Length];
        Buffer.BlockCopy(jpg, 0, outBytes, 0, pos);
        int segLen = t.Length + 2;
        outBytes[pos] = 0xff;
        outBytes[pos + 1] = 0xfe;
        outBytes[pos + 2] = (byte)(segLen >> 8);
        outBytes[pos + 3] = (byte)segLen;
        Buffer.BlockCopy(t, 0, outBytes, pos + 4, t.Length);
        Buffer.BlockCopy(jpg, pos, outBytes, pos + 4 + t.Length, jpg.Length - pos);
        return outBytes;
    }

    /// <summary>The shot's file bytes with its details: <see cref="AddPngText"/> for PNG, <see cref="AddJpegComment"/> for JPEG.</summary>
    public static byte[] WithDetails(byte[] encoded, bool png, ScreenshotPlace place) =>
        png ? AddPngText(encoded, Entries(place)) : AddJpegComment(encoded, CommentText(place));
}

/// <summary>
/// Ours: the screenshot file numbers (the NN after the time) and the scene-only (Shift) capture in flight. A number goes
/// back when its save fails and no later shot took one, so a failed save leaves no gap in the names. A scene-only capture
/// draws the field once more into its own viewport and holds a full-size image until the save ends, so only one runs at
/// a time: presses while one is busy are dropped.
/// </summary>
public sealed class ScreenshotTurns
{
    int next, capturing;

    /// <summary>The next file number (any thread).</summary>
    public int Take() => System.Threading.Interlocked.Increment(ref next) - 1;

    /// <summary>A failed save gives <paramref name="n"/> back; a no-op once a later shot took a number (any thread).</summary>
    public void GiveBack(int n) => System.Threading.Interlocked.CompareExchange(ref next, n, n + 1);

    /// <summary>True when no scene-only capture runs; the caller then owns it until <see cref="EndCapture"/>.</summary>
    public bool TryBeginCapture() => System.Threading.Interlocked.CompareExchange(ref capturing, 1, 0) == 0;

    /// <summary>The scene-only capture ended (saved, failed or dropped).</summary>
    public void EndCapture() => System.Threading.Volatile.Write(ref capturing, 0);
}
