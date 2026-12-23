namespace Ms2.Net;

/// <summary>
/// How a server's wire differs from the stock one of its client version. <see cref="Stock"/> is the plain KMS2 / GMS2 wire.
/// <see cref="Extended"/> is a GMS2 server whose own client build widens a few values and adds packets: the dungeon closing photo's value
/// is an i64 (24-byte entries), the emote list and learn packets come in the KMS2 entry form (26 bytes; learn 24 bytes after the mode),
/// and 0xE000-0xE00E are its own packets (0xE009 gives charges back to a recharge skill, 0xE004 lists the fields with extra drops; the rest are ignored). Outbound is stock on both.
/// </summary>
public enum ServerDialect { Stock, Extended }

/// <summary>
/// The dialect of the server being played: set at the login connect from <see cref="Select"/>, and read by each new channel's hello
/// (<see cref="Wire.MapleChannel.ReadHandshakeAsync"/>), so the game server hop (an IP from the login server) and a reconnect keep it.
/// </summary>
public static class ServerDialects
{
    static volatile int current;

    /// <summary>The dialect of the server the login went to; <see cref="ServerDialect.Stock"/> until one is picked.</summary>
    public static ServerDialect Current { get => (ServerDialect) current; set => current = (int) value; }

    /// <summary>The name the command line and settings use: <c>stock</c> or <c>extended</c>, case-insensitive; null for anything else.</summary>
    public static ServerDialect? Parse(string name) =>
        string.Equals(name, "extended", StringComparison.OrdinalIgnoreCase) ? ServerDialect.Extended :
        string.Equals(name, "stock", StringComparison.OrdinalIgnoreCase) ? ServerDialect.Stock : null;

    /// <summary>
    /// The dialect of the login host by <see cref="ServerDialectHosts.Extended"/>: the host itself or a subdomain of a listed name (case-insensitive,
    /// a trailing dot dropped); every other host, and an IP, is stock.
    /// </summary>
    public static ServerDialect ForHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return ServerDialect.Stock;
        string h = host.Trim().TrimEnd('.');
        foreach (var name in ServerDialectHosts.Extended)
            if (h.Equals(name, StringComparison.OrdinalIgnoreCase) || h.EndsWith("." + name, StringComparison.OrdinalIgnoreCase))
                return ServerDialect.Extended;
        return ServerDialect.Stock;
    }

    /// <summary>The override when one is given (<c>--server-dialect=</c>), else the host table's answer.</summary>
    public static ServerDialect Select(string host, ServerDialect? overrideDialect) => overrideDialect ?? ForHost(host);
}
