namespace Ms2.Net;

/// <summary>The login hosts whose servers speak <see cref="ServerDialect.Extended"/> (a name matches itself and its subdomains). Every other host is stock.</summary>
public static class ServerDialectHosts
{
    public static readonly IReadOnlyList<string> Extended = new[] { "lith.cat" };
}
