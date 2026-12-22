using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Ms2.Ui.Shop;

/// <summary>
/// Bounded web banner image download and cache coordinator for CUgcDownloadBannerAdvertise (ugcmanager_2.cpp:1049),
/// CBannerUrlGetter (bannerurlgetter.cpp:111, kind 0xcd), and UIAdPushLimitedDialog (kind 0xcf).
/// Mirrors <see cref="ProfileImages"/>: validates URLs and safe filenames, caps concurrent downloads and cache size,
/// and resets state on logout.
/// </summary>
public sealed class BannerImages
{
    /// <summary>Virtual folder passed to Flash movies (Common.getUgcUrl / setImage).</summary>
    public const string Folder = "./Custom/Download/Banner";
    /// <summary>Maximum downloaded banner file size (2 MiB).</summary>
    public const int MaxDownloadSize = 2 * 1024 * 1024;
    /// <summary>Maximum decoded banner side in pixels.</summary>
    public const int MaxBannerSide = 2048;
    /// <summary>Maximum GPU textures held in the LRU cache.</summary>
    public const int TextureCacheSize = 32;
    /// <summary>Maximum concurrent banner downloads in flight.</summary>
    public const int MaxInFlight = 4;

    /// <summary>Checks whether <paramref name="fileName"/> already exists in the local banner cache folder.</summary>
    public Func<string, bool> Exists = _ => false;

    /// <summary>Raised when a banner download should begin: (ugcKind, url, safeFileName).</summary>
    public event Action<int, string, string> DownloadRequested;

    /// <summary>NotifyUgcDownloadComplete equivalent: (ugcKind, url, moviePath).</summary>
    public event Action<int, string, string> Ready;

    readonly Dictionary<(int Kind, string Url), string> inFlight = new();
    readonly Queue<(int Kind, string Url)> waiting = new();   // asked for while MaxInFlight downloads ran, in order
    bool starting;

    public int InFlightCount => inFlight.Count;
    /// <summary>Requests that wait for a download to end.</summary>
    public int WaitingCount => waiting.Count;

    /// <summary>
    /// Validates that <paramref name="url"/> is a public http/https web URL without userinfo,
    /// rejecting loopback, private, link-local, CGNAT, any-address, local/internal hostnames, and IPv4-mapped forms.
    /// </summary>
    public static bool IsAllowedUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        string host = uri.DnsSafeHost;
        if (string.IsNullOrEmpty(host)) return false;
        string trimmed = host.TrimEnd('.').ToLowerInvariant();
        if (trimmed.Length == 0
            || trimmed == "localhost"
            || trimmed.EndsWith(".localhost", StringComparison.Ordinal)
            || trimmed.EndsWith(".local", StringComparison.Ordinal)
            || trimmed.EndsWith(".internal", StringComparison.Ordinal))
            return false;

        if (IPAddress.TryParse(host, out var ip))
            return IsPublicIp(ip);

        return true;
    }

    static bool IsPublicIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return IsPublicIPv4(ip.GetAddressBytes());
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast)
                return false;
            // Deprecated IPv4-compatible IPv6 (::w.x.y.z)
            var b = ip.GetAddressBytes();
            bool prefixZero = true;
            for (int i = 0; i < 12; i++) if (b[i] != 0) { prefixZero = false; break; }
            if (prefixZero) return IsPublicIPv4(new[] { b[12], b[13], b[14], b[15] });
            return true;
        }
        return false;
    }

    static bool IsPublicIPv4(byte[] b)
    {
        if (b[0] == 0) return false;                                 // 0.0.0.0/8
        if (b[0] == 10) return false;                                // 10.0.0.0/8
        if (b[0] == 100 && (b[1] & 0xc0) == 64) return false;        // 100.64.0.0/10 (CGNAT)
        if (b[0] == 127) return false;                               // 127.0.0.0/8 (loopback)
        if (b[0] == 169 && b[1] == 254) return false;                // 169.254.0.0/16 (link-local)
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;   // 172.16.0.0/12 (private)
        if (b[0] == 192 && b[1] == 168) return false;                // 192.168.0.0/16 (private)
        if (b[0] >= 224) return false;                               // multicast / reserved
        return true;
    }

    /// <summary>Maps a banner URL to a deterministic safe file name (SHA-256 prefix + image extension).</summary>
    public static string FileName(string url)
    {
        if (!IsAllowedUrl(url)) return "";
        string ext = ".png";
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            string lower = uri.AbsolutePath.ToLowerInvariant();
            if (lower.EndsWith(".jpg", StringComparison.Ordinal) || lower.EndsWith(".jpeg", StringComparison.Ordinal))
                ext = ".jpg";
        }
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        string name = Convert.ToHexString(hash, 0, 12).ToLowerInvariant() + ext;
        return UgcPaths.SafeFileName(name) ? name : "";
    }

    /// <summary>Movie-facing path for a banner URL ("./Custom/Download/Banner/&lt;file&gt;"), or "" if invalid.</summary>
    public static string BannerPath(string url)
    {
        string name = FileName(url);
        return name.Length == 0 ? "" : Folder + "/" + name;
    }

    /// <summary>Extracts the cached filename from a movie path under Custom/Download/Banner/, else null.</summary>
    public static string FileOfPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string p = path.Replace('\\', '/');
        const string folder = "custom/download/banner/";
        int at = p.IndexOf(folder, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        string name = p[(at + folder.Length)..];
        return UgcPaths.SafeFileName(name) ? name : null;
    }

    /// <summary>FUN_141029ed0(kind, url): returns the cached movie path if already downloaded, else "".</summary>
    public string CachedPath(string url)
    {
        string name = FileName(url);
        return name.Length > 0 && Exists(name) ? Folder + "/" + name : "";
    }

    /// <summary>
    /// Requests a banner image for <paramref name="kind"/> and <paramref name="url"/>.
    /// Returns the movie path immediately if already cached, else returns "" and starts the download, or with
    /// <see cref="MaxInFlight"/> running keeps the request until one ends.
    /// </summary>
    public string Request(int kind, string url)
    {
        string cached = CachedPath(url);
        if (cached.Length > 0) return cached;
        string name = FileName(url);
        if (name.Length == 0) return "";
        var key = (kind, url);
        if (inFlight.ContainsKey(key) || waiting.Contains(key)) return "";
        waiting.Enqueue(key);
        StartWaiting();
        return "";
    }

    /// <summary>Starts waiting requests while there is room. A download that fails at once reports <see cref="Completed"/> from
    /// inside the event; that call only frees its place, and this loop goes on.</summary>
    void StartWaiting()
    {
        if (starting) return;
        starting = true;
        try
        {
            while (inFlight.Count < MaxInFlight && waiting.TryDequeue(out var key))
            {
                string name = FileName(key.Url);
                inFlight[key] = name;
                DownloadRequested?.Invoke(key.Kind, key.Url, name);
            }
        }
        finally { starting = false; }
    }

    /// <summary>Reports completion of a requested download; raises <see cref="Ready"/> on success only if still in-flight (not cleared by logout),
    /// then starts the next waiting request.</summary>
    public void Completed(int kind, string url, bool ok)
    {
        if (!inFlight.Remove((kind, url))) return;
        if (ok)
        {
            string path = BannerPath(url);
            if (path.Length > 0) Ready?.Invoke(kind, url, path);
        }
        StartWaiting();
    }

    /// <summary>Releases all in-flight tracking and the waiting requests on logout.</summary>
    public void Clear()
    {
        waiting.Clear();
        inFlight.Clear();
    }
}

/// <summary>
/// Generation gate coordinating off-thread image decodes with logout (<c>CancelAndDrop(leavingTree: false)</c>) and
/// tree exit (<c>CancelAndDrop(leavingTree: true)</c>) under a caller-supplied lock (e.g. <c>EngineCalls.Gate</c>).
/// Ensures a worker that finishes reading bytes after logout never allocates or leaks a decoded image wrapper.
/// </summary>
public sealed class BannerDecodeGate
{
    int generation;
    bool dropped;

    /// <summary>Reads the current decode generation under <paramref name="gate"/>.</summary>
    public int Current(object gate)
    {
        lock (gate) return generation;
    }

    /// <summary>Returns true when <paramref name="gen"/> is stale or the gate has been permanently dropped.</summary>
    public bool IsStale(int gen, object gate)
    {
        lock (gate) return dropped || gen != generation;
    }

    /// <summary>Advances the generation, optionally marks dropped, and runs <paramref name="disposeQueued"/> under <paramref name="gate"/>.</summary>
    public void Cancel(bool permanent, object gate, Action disposeQueued)
    {
        lock (gate)
        {
            generation++;
            if (permanent) dropped = true;
            disposeQueued?.Invoke();
        }
    }

    /// <summary>
    /// Runs <paramref name="decode"/> under <paramref name="gate"/> only if <paramref name="gen"/> is still current,
    /// not dropped, and <paramref name="closed"/> returns false. Returns false without calling <paramref name="decode"/>
    /// when stale or closed.
    /// </summary>
    public bool TryDecode<T>(int gen, object gate, Func<bool> closed, Func<T> decode, Action<T> store)
    {
        lock (gate)
        {
            if (dropped || closed() || gen != generation) return false;
            store(decode());
            return true;
        }
    }
}
