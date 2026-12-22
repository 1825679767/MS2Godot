using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ms2.Formats.Options;

/// <summary>One published client release from the GitHub releases API.</summary>
public readonly record struct UpdateNotice(string Tag, string Url, string PublishedAt);

/// <summary>Cached daily check state stored in <c>user://update_check.json</c>.</summary>
public readonly record struct UpdateCache(long CheckedUnix, string LatestTag, string LatestUrl, string LatestPublishedAt);

/// <summary>
/// Opt-in daily GitHub releases update check (intentional QoL addition over the original client; default off,
/// no telemetry, no user data, no auto-download or executable replacement). Sends a plain GET with generic
/// <c>User-Agent: MS2Godot-update-check</c> off the main thread and stays silent on offline, error, or rate limit.
/// </summary>
public static class UpdateCheck
{
    public const string UserAgent = "MS2Godot-update-check";
    public const string CacheFileName = "update_check.json";
    public const long CacheTtlSeconds = 24 * 60 * 60;
    public const long CommitTimestampSlackSeconds = 60;
    /// <summary>The cap of one page of the feed (<see cref="ReleasesPerPage"/> releases with their notes).</summary>
    public const int MaxResponseBytes = 256 * 1024;
    /// <summary>The releases asked for per request; a page with fewer is the feed's last.</summary>
    public const int ReleasesPerPage = 10;
    /// <summary>The most pages one check reads. The first page has a client release unless the engine and runtime releases
    /// after it fill the page, so a check is one request but for those.</summary>
    public const int MaxPages = 10;

    static readonly Regex ReadmeReleasesRegex = new(
        @"https://github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)/releases\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex RepoSlugRegex = new(
        @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex ClientTagRegex = new(
        @"^client-([0-9a-fA-F]{7,40})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Extracts <c>owner/repo</c> from the project README's Releases URL; returns null if not found or invalid.</summary>
    public static string ParseRepoFromReadme(string readmeText)
    {
        if (string.IsNullOrEmpty(readmeText)) return null;
        var m = ReadmeReleasesRegex.Match(readmeText);
        if (!m.Success) return null;
        string slug = m.Groups[1].Value;
        return IsValidRepoSlug(slug) ? slug : null;
    }

    public static bool IsValidRepoSlug(string slug) =>
        !string.IsNullOrEmpty(slug) && RepoSlugRegex.IsMatch(slug);

    /// <summary>GitHub REST API releases endpoint for <paramref name="repoSlug"/> (<c>owner/repo</c>).</summary>
    public static string ReleasesApiUrl(string repoSlug) =>
        IsValidRepoSlug(repoSlug) ? $"https://api.github.com/repos/{repoSlug}/releases?per_page={ReleasesPerPage}" : null;

    /// <summary>Page <paramref name="page"/> (from 1) of <paramref name="feedUrl"/>; the first is the URL as it is.</summary>
    static string PageUrl(string feedUrl, int page) =>
        page <= 1 ? feedUrl : feedUrl + (feedUrl.Contains('?') ? "&" : "?") + "page=" + page.ToString(CultureInfo.InvariantCulture);

    /// <summary>Returns true when no fresh cache entry exists within the 24-hour window.</summary>
    public static bool ShouldFetch(UpdateCache? cache, long nowUnix)
    {
        if (cache == null) return true;
        long delta = nowUnix - cache.Value.CheckedUnix;
        return delta < 0 || delta >= CacheTtlSeconds;
    }

    /// <summary>
    /// Parses a GitHub releases API JSON array (or single release object) and selects the newest non-draft client
    /// release (ignoring <c>engine-*</c> and <c>satori-*</c> tags). Returns null on malformed JSON or no matching release.
    /// </summary>
    public static UpdateNotice? ParseLatestClientRelease(string json, string repoSlug = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            UpdateNotice? best = null;
            DateTimeOffset bestTime = DateTimeOffset.MinValue;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in root.EnumerateArray())
                    Consider(el, repoSlug, ref best, ref bestTime);
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                Consider(root, repoSlug, ref best, ref bestTime);
            }
            return best;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>How many releases of any kind a page of the feed lists (0 for anything but a JSON array).</summary>
    static int CountReleases(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException) { return 0; }
    }

    static void Consider(JsonElement el, string repoSlug, ref UpdateNotice? best, ref DateTimeOffset bestTime)
    {
        if (el.ValueKind != JsonValueKind.Object) return;
        if (el.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True) return;

        string tag = el.TryGetProperty("tag_name", out var tagProp) && tagProp.ValueKind == JsonValueKind.String
            ? tagProp.GetString()?.Trim() ?? "" : "";
        string url = el.TryGetProperty("html_url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String
            ? urlProp.GetString()?.Trim() ?? "" : "";
        string published = el.TryGetProperty("published_at", out var pubProp) && pubProp.ValueKind == JsonValueKind.String
            ? pubProp.GetString()?.Trim() ?? "" : "";
        if (published.Length == 0 && el.TryGetProperty("created_at", out var creProp) && creProp.ValueKind == JsonValueKind.String)
            published = creProp.GetString()?.Trim() ?? "";

        if (tag.Length == 0 || !IsSafeReleaseUrl(url, repoSlug) || !IsClientReleaseTag(tag)) return;

        DateTimeOffset ts = DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed : DateTimeOffset.MinValue;
        if (best == null || ts > bestTime)
        {
            best = new UpdateNotice(tag, url, published);
            bestTime = ts;
        }
    }

    /// <summary>Excludes infrastructure tags (<c>engine-*</c>, <c>satori-*</c>) so only client builds/releases trigger notices.</summary>
    public static bool IsClientReleaseTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        if (tag.StartsWith("engine-", StringComparison.OrdinalIgnoreCase)) return false;
        if (tag.StartsWith("satori-", StringComparison.OrdinalIgnoreCase)) return false;
        return ClientTagRegex.IsMatch(tag) || TryParseSemver(tag, out _);
    }

    /// <summary>Accepts only <c>https://github.com/&lt;owner&gt;/&lt;repo&gt;/releases/...</c> URLs.</summary>
    public static bool IsSafeReleaseUrl(string url, string repoSlug = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

        string path = uri.AbsolutePath;
        if (!string.IsNullOrWhiteSpace(repoSlug))
            return path.StartsWith("/" + repoSlug.Trim('/') + "/releases/", StringComparison.OrdinalIgnoreCase);

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4
            && string.Equals(parts[2], "releases", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Accepts only <c>https://api.github.com/repos/&lt;owner&gt;/&lt;repo&gt;/releases...</c> for production feeds.
    /// When <paramref name="allowLoopbackTestOverride"/> is true (test-only hook), also permits loopback HTTP/HTTPS.
    /// </summary>
    public static bool IsSafeFeedUrl(string url, string repoSlug = null, bool allowLoopbackTestOverride = false)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        if (allowLoopbackTestOverride && uri.IsLoopback
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort) return false;

        string path = uri.AbsolutePath;
        if (!string.IsNullOrWhiteSpace(repoSlug))
            return path.StartsWith("/repos/" + repoSlug.Trim('/') + "/releases", StringComparison.OrdinalIgnoreCase);

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4
            && string.Equals(parts[0], "repos", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[3], "releases", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Compares <paramref name="release"/> against the running build's informational version (<c>1.0.0+&lt;sha&gt;</c>)
    /// and commit unix timestamp. Supports both <c>client-&lt;sha&gt;</c> pre-releases and semver tags (<c>vX.Y.Z</c>).
    /// </summary>
    public static bool IsNewer(UpdateNotice release, string informationalVersion, long buildCommitUnix = 0, string repoSlug = null)
    {
        if (string.IsNullOrWhiteSpace(release.Tag) || !IsSafeReleaseUrl(release.Url, repoSlug)) return false;

        SplitInformationalVersion(informationalVersion, out string currentVerStr, out string currentSha);

        // 1) client-<sha> pre-release tag (published by tools/release/publish.sh)
        var clientMatch = ClientTagRegex.Match(release.Tag);
        if (clientMatch.Success)
        {
            string relSha = clientMatch.Groups[1].Value;
            if (!string.IsNullOrEmpty(currentSha) && SameCommitPrefix(currentSha, relSha))
                return false;
            if (buildCommitUnix > 0
                && DateTimeOffset.TryParse(release.PublishedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var relTime))
            {
                return relTime.ToUnixTimeSeconds() > buildCommitUnix + CommitTimestampSlackSeconds;
            }
            // Without commit timestamp (e.g. archive build or test fixture without buildCommitUnix), a different commit tag is newer.
            return !string.IsNullOrEmpty(relSha);
        }

        // 2) Semantic / dotted version tag (e.g. v1.2.0 or 1.2.0-rc1)
        if (TryParseSemver(release.Tag, out var relVer))
        {
            if (!TryParseSemver(currentVerStr, out var curVer)) return true;
            return relVer > curVer;
        }

        return false;
    }

    /// <summary>Splits <c>"1.0.0+abcdef123456-dirty"</c> into version <c>"1.0.0"</c> and clean commit prefix <c>"abcdef123456"</c>.</summary>
    public static void SplitInformationalVersion(string info, out string version, out string commit)
    {
        version = "";
        commit = "";
        if (string.IsNullOrWhiteSpace(info)) return;
        int plus = info.IndexOf('+');
        if (plus < 0)
        {
            version = info.Trim();
            return;
        }
        version = info[..plus].Trim();
        string rest = info[(plus + 1)..].Trim();
        int dash = rest.IndexOf('-');
        commit = dash >= 0 ? rest[..dash] : rest;
    }

    static bool SameCommitPrefix(string a, string b)
    {
        if (a.Length < 7 || b.Length < 7) return false;
        int n = Math.Min(a.Length, b.Length);
        return string.Compare(a, 0, b, 0, n, StringComparison.OrdinalIgnoreCase) == 0;
    }

    public static bool TryParseSemver(string tag, out Version version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int dash = s.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) s = s[..dash];
        if (!s.Contains('.')) return false;
        return Version.TryParse(s, out version);
    }

    /// <summary>Loads the cached daily update check from <paramref name="path"/>; returns null if missing or corrupt.</summary>
    public static UpdateCache? LoadCache(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            if (!r.TryGetProperty("checked_unix", out var cu) || !cu.TryGetInt64(out long checkedUnix)) return null;
            string tag = r.TryGetProperty("tag", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() ?? "" : "";
            string url = r.TryGetProperty("url", out var up) && up.ValueKind == JsonValueKind.String ? up.GetString() ?? "" : "";
            string pub = r.TryGetProperty("published_at", out var pp) && pp.ValueKind == JsonValueKind.String ? pp.GetString() ?? "" : "";
            return new UpdateCache(checkedUnix, tag, url, pub);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Saves the daily update check cache atomically to <paramref name="path"/>; ignores IO errors silently.</summary>
    public static void SaveCache(string path, UpdateCache cache)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return;
            string json = JsonSerializer.Serialize(new
            {
                checked_unix = cache.CheckedUnix,
                tag = cache.LatestTag ?? "",
                url = cache.LatestUrl ?? "",
                published_at = cache.LatestPublishedAt ?? "",
            });
            AtomicFile.Write(path, json, flush: false);
        }
        catch { }
    }

    /// <summary>
    /// Reads <paramref name="feedUrl"/> with plain GET requests, generic <see cref="UserAgent"/> and no telemetry or user
    /// data, page after page (newest first) until one lists a client release, the feed ends or <see cref="MaxPages"/> were
    /// read: engine and runtime releases share the feed and can fill its first page. Enforces <see cref="IsSafeFeedUrl"/>
    /// and caps each page at <see cref="MaxResponseBytes"/>. Returns null silently on offline, timeout, rate limit
    /// (403/429), oversized body, or invalid JSON.
    /// </summary>
    public static async Task<(UpdateNotice? Latest, bool RateLimitedOrOk)> FetchAsync(
        string feedUrl,
        HttpClient client,
        string repoSlug = null,
        bool allowLoopbackTestOverride = false,
        CancellationToken ct = default)
    {
        if (!IsSafeFeedUrl(feedUrl, repoSlug, allowLoopbackTestOverride) || client == null) return (null, false);
        try
        {
            for (int page = 1; page <= MaxPages; page++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, PageUrl(feedUrl, page));
                req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                int code = (int)resp.StatusCode;
                if (code == 403 || code == 429) return (null, true);   // rate-limited: silent, do not retry today
                if (!resp.IsSuccessStatusCode) return (null, false);
                if (resp.Content.Headers.ContentLength is long cl && cl > MaxResponseBytes) return (null, false);
                string body = await ReadBoundedStringAsync(resp.Content, MaxResponseBytes, ct).ConfigureAwait(false);
                if (body == null) return (null, false);
                if (ParseLatestClientRelease(body, repoSlug) is { } found) return (found, true);
                if (CountReleases(body) < ReleasesPerPage) break;   // the feed's last page
            }
            return (null, true);
        }
        catch
        {
            return (null, false);
        }
    }

    static async Task<string> ReadBoundedStringAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return System.Text.Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    /// <summary>
    /// Full daily check orchestration: returns cached or freshly fetched <see cref="UpdateNotice"/> when newer than the
    /// running build, else null (silent on offline, rate limit, or up-to-date).
    /// </summary>
    public static async Task<UpdateNotice?> CheckAsync(
        string feedUrl,
        string cachePath,
        string informationalVersion,
        long buildCommitUnix,
        long nowUnix,
        HttpClient client,
        bool bypassCache = false,
        string repoSlug = null,
        bool allowLoopbackTestOverride = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(feedUrl)) return null;
        var cached = bypassCache ? null : LoadCache(cachePath);
        UpdateNotice? latest;

        if (!ShouldFetch(cached, nowUnix))
        {
            latest = !string.IsNullOrEmpty(cached!.Value.LatestTag)
                && IsSafeReleaseUrl(cached.Value.LatestUrl, repoSlug)
                ? new UpdateNotice(cached.Value.LatestTag, cached.Value.LatestUrl, cached.Value.LatestPublishedAt)
                : null;
        }
        else
        {
            var (fetched, shouldRecord) = await FetchAsync(feedUrl, client, repoSlug, allowLoopbackTestOverride, ct).ConfigureAwait(false);
            latest = fetched;
            if (shouldRecord && !string.IsNullOrEmpty(cachePath))
            {
                SaveCache(cachePath, new UpdateCache(
                    nowUnix,
                    fetched?.Tag ?? "",
                    fetched?.Url ?? "",
                    fetched?.PublishedAt ?? ""));
            }
        }

        return latest is { } n && IsNewer(n, informationalVersion, buildCommitUnix, repoSlug) ? n : null;
    }
}
