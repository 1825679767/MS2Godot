using System.Text;

namespace Ms2.Avm2;

/// <summary>
/// escape, encodeURI, encodeURIComponent and their reverse as the client writes them (ASUtils::AS3::Formatter,
/// sfr_gfx_05e.cpp:168). A character past U+00FF is %uXXXX, not its UTF-8 bytes: the movies count text width by the
/// "%u" in escape(text) (CommonTextField.getStringLength).
/// </summary>
static class UriText
{
    /// <summary>Bit c % 32 of word c / 32: the 7-bit character c is copied as it is.</summary>
    public static readonly uint[] Escape = [0x00000000, 0x03FFEC00, 0x87FFFFFF, 0x07FFFFFE];
    public static readonly uint[] Uri = [0x00000000, 0xAFFFFFDA, 0x87FFFFFF, 0x47FFFFFE];
    public static readonly uint[] UriComponent = [0x00000000, 0x03FF6782, 0x87FFFFFE, 0x47FFFFFE];

    /// <summary>EscapeWithMask @0x1425e3a50. A character past U+FFFF keeps only its low 16 bits, as there.</summary>
    public static string Encode(string s, uint[] mask)
    {
        int at = 0;
        while (at < s.Length && Copied(s[at], mask)) at++;
        if (at == s.Length) return s;
        var sb = new StringBuilder(s, 0, at, s.Length + 16);
        foreach (var r in s.AsSpan(at).EnumerateRunes())
        {
            int ch = r.Value;
            if (Copied(ch, mask)) { sb.Append((char)ch); continue; }
            sb.Append('%');
            if ((ch & 0xFF00) != 0) { sb.Append('u'); Hex(sb, ch >> 12); Hex(sb, ch >> 8); }
            Hex(sb, ch >> 4); Hex(sb, ch);
        }
        return sb.ToString();
    }

    static bool Copied(int ch, uint[] mask) => ch < 128 && (mask[ch >> 5] & 1u << (ch & 31)) != 0;
    static void Hex(StringBuilder sb, int v) => sb.Append("0123456789ABCDEF"[v & 15]);

    /// <summary>
    /// Unescape @0x1425e4e30: %XX is the character U+00XX (not a UTF-8 byte). A '%' without two hex digits stops it, and so
    /// does every %uXXXX (ReadHex starts at the 'u'); false then, with <paramref name="text"/> the part the client's
    /// 512-byte buffer had already handed over.
    /// </summary>
    public static bool Decode(string s, out string text)
    {
        var src = Encoding.UTF8.GetBytes(s);
        var dst = new byte[src.Length];   // three bytes in, at most two out
        int n = 0, given = 0;
        for (int i = 0; i < src.Length;)
        {
            byte c = src[i++];
            if (n - given + 7 >= BufferSize) given = n;
            if (c != '%') { dst[n++] = c; continue; }
            int hi = i + 1 < src.Length ? Digit(src[i]) : -1, lo = hi < 0 ? -1 : Digit(src[i + 1]);
            if (lo < 0) { text = Encoding.UTF8.GetString(dst, 0, given); return false; }
            i += 2;
            int ch = hi << 4 | lo;
            if (ch < 0x80) dst[n++] = (byte)ch;
            else { dst[n++] = (byte)(0xC0 | ch >> 6); dst[n++] = (byte)(0x80 | ch & 0x3F); }
        }
        text = Encoding.UTF8.GetString(dst, 0, n);
        return true;
    }

    const int BufferSize = 511;   // Endp: one byte stays for the closing zero
    static int Digit(byte c) => c is >= (byte)'0' and <= (byte)'9' ? c - '0' : (c | 0x20) is >= 'a' and <= 'f' ? (c | 0x20) - 'a' + 10 : -1;
}
