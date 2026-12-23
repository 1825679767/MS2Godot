using Maple2.PacketLib.Tools;

namespace Ms2.Net.Wire;

/// <summary>
/// Features beyond the original client that a connection turns on only when the server offered them and this client asked
/// (docs/server-extensions.md). The number is the bit in the extension block.
/// </summary>
public enum ServerExtension {
    /// <summary>Per-channel load in the channel lists (extension command ChannelLoad).</summary>
    ChannelLoad = 0,
    /// <summary>Other players' movement records at the time they are made (extension command RemoteMotion).</summary>
    RemoteMotion = 2,
    /// <summary>Session resume: the server keeps a character whose connection broke in the field for a while and takes the player back
    /// for a proof made from exchanged keys (extension command SessionResume), through the original client's own reconnect packets.</summary>
    SessionResume = 5,
    /// <summary>Smaller packets: the server's packets come as one compressed stream once the character is logged in (extension command
    /// Compressed); <see cref="MapleChannel"/> unpacks them, so everything above it reads the packets as ever.</summary>
    PacketCompression = 6,
    /// <summary>A channel change on the same open field without a loading screen (extension command SeamlessChannel).</summary>
    SeamlessChannel = 7,
    /// <summary>Login by HTTPS ticket: the login server sends an https address (extension command WebLogin) and the password goes
    /// there, never into a game packet (Ms2.Net.WebLogin).</summary>
    WebLogin = 8,
    /// <summary>The numbers the server uses where this client shows its own data files' (extension command BalanceTables).</summary>
    BalanceTables = 9,
    /// <summary>The Design Lab scripts: the server sends the owner's stored project script (extension command DesignLabScript), and an
    /// empty script in a Save is a wanted erase.</summary>
    DesignLabScript = 10,
}

/// <summary>A set of extension bits. Bits past 63 are dropped: none is defined, and a reader ignores bits it does not know.</summary>
public readonly record struct ExtensionSet(ulong Bits) {
    public static readonly ExtensionSet Empty = new(0);

    /// <summary>The extensions this client build has: what it asks a server that offers extensions for.</summary>
    public static readonly ExtensionSet Implemented =
        Of(ServerExtension.ChannelLoad, ServerExtension.RemoteMotion, ServerExtension.SessionResume, ServerExtension.PacketCompression,
            ServerExtension.SeamlessChannel, ServerExtension.WebLogin, ServerExtension.BalanceTables, ServerExtension.DesignLabScript);

    public bool IsEmpty => Bits == 0;

    public bool Has(ServerExtension extension) => (Bits & Bit(extension)) != 0;

    public ExtensionSet Intersect(ExtensionSet other) => new(Bits & other.Bits);

    public ExtensionSet Without(ExtensionSet other) => new(Bits & ~other.Bits);

    public static ExtensionSet Of(params ServerExtension[] extensions) {
        ulong bits = 0;
        foreach (var extension in extensions) bits |= Bit(extension);
        return new ExtensionSet(bits);
    }

    static ulong Bit(ServerExtension extension) => (int) extension is >= 0 and < 64 ? 1UL << (int) extension : 0;
}

/// <summary>
/// The extension block: a server with extensions appends it to its hello after the 19 bytes every client reads, and this client
/// answers with one after ResponseVersion, only then. u32 magic, u16 block version, u16 n, then n bytes of bits (bit i = byte i / 8,
/// bit i % 8). A later block version keeps this start and may add fields after the bits, which are skipped.
/// </summary>
public static class ExtensionBlock {
    public const uint Magic = 0x5845324D;   // "M2EX"
    public const ushort Version = 1;
    const int HeaderSize = 8;

    public static void Write(ByteWriter w, ExtensionSet set) {
        int n = BitBytes(set);
        w.WriteInt((int) Magic);
        w.WriteShort((short) Version);
        w.WriteShort((short) n);
        for (int i = 0; i < n; i++) w.WriteByte((byte) (set.Bits >> (i * 8)));
    }

    /// <summary>
    /// A block at the start of <paramref name="data"/>. False (and an empty set) when the bytes are too few, the magic differs, the
    /// block version is 0 or the bits run past the end: the connection then has no extensions. <paramref name="consumed"/> is the
    /// header and the bits; fields a later version adds after them are left to the caller.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> data, out ExtensionSet set, out int consumed) {
        set = ExtensionSet.Empty; consumed = 0;
        if (data.Length < HeaderSize || BitConverter.ToUInt32(data) != Magic) return false;
        ushort version = BitConverter.ToUInt16(data.Slice(4));
        int n = BitConverter.ToUInt16(data.Slice(6));
        if (version < 1 || data.Length - HeaderSize < n) return false;
        ulong bits = 0;
        for (int i = 0; i < Math.Min(n, 8); i++) bits |= (ulong) data[HeaderSize + i] << (i * 8);
        set = new ExtensionSet(bits);
        consumed = HeaderSize + n;
        return true;
    }

    static int BitBytes(ExtensionSet set) {
        int n = 1;
        while (n < 8 && set.Bits >> (n * 8) != 0) n++;
        return n;
    }
}
