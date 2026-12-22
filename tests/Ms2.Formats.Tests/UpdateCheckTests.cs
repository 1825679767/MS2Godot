using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class UpdateCheckTests
{
    [Test]
    public void ParsesPublicRepoOwnerAndNameFromProjectReadme()
    {
        string readme = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "README.md"));
        Assert.That(File.Exists(readme), Is.True, "README.md present in repo root");
        string slug = UpdateCheck.ParseRepoFromReadme(File.ReadAllText(readme));
        Assert.That(slug, Is.Not.Null.And.Contains("/"));
        Assert.That(UpdateCheck.ReleasesApiUrl(slug), Does.StartWith("https://api.github.com/repos/").And.EndWith("/releases?per_page=10"));
    }

    [Test]
    public void ParsesClientPreReleaseAndIgnoresEngineAndDrafts()
    {
        const string json = """
        [
          {"tag_name":"engine-4.8-stable-ms2","draft":false,"prerelease":false,"published_at":"2026-12-15T20:00:00Z","html_url":"https://github.com/org/repo/releases/tag/engine-4.8-stable-ms2"},
          {"tag_name":"satori-10.0","draft":false,"prerelease":false,"published_at":"2026-12-15T21:00:00Z","html_url":"https://github.com/org/repo/releases/tag/satori-10.0"},
          {"tag_name":"client-fffffffff","draft":true,"prerelease":true,"published_at":"2026-12-16T00:00:00Z","html_url":"https://github.com/org/repo/releases/tag/client-fffffffff"},
          {"tag_name":"client-111111111","draft":false,"prerelease":true,"published_at":"2026-12-10T12:00:00Z","html_url":"https://github.com/org/repo/releases/tag/client-111111111"},
          {"tag_name":"client-abcdef123","draft":false,"prerelease":true,"published_at":"2026-12-15T18:00:00Z","html_url":"https://github.com/org/repo/releases/tag/client-abcdef123"}
        ]
        """;
        var latest = UpdateCheck.ParseLatestClientRelease(json);
        Assert.That(latest, Is.Not.Null);
        Assert.That(latest!.Value.Tag, Is.EqualTo("client-abcdef123"));
        Assert.That(latest.Value.Url, Is.EqualTo("https://github.com/org/repo/releases/tag/client-abcdef123"));
    }

    [Test]
    public void RejectsUnsafeReleaseUrlsAndMalformedJson()
    {
        Assert.That(UpdateCheck.ParseLatestClientRelease("not json"), Is.Null);
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"file:///etc/passwd"}]"""), Is.Null);
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"javascript:alert(1)"}]"""), Is.Null);
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"http://github.com/org/repo/releases/tag/client-abcdef123"}]"""), Is.Null, "plaintext http rejected");
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"https://evil.example/org/repo/releases/tag/client-abcdef123"}]"""), Is.Null, "non-github host rejected");
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"https://github.com/other/repo/releases/tag/client-abcdef123"}]""", "org/repo"), Is.Null, "mismatched repo slug rejected");
        Assert.That(UpdateCheck.ParseLatestClientRelease("""[{"tag_name":"client-abcdef123","draft":false,"html_url":"https://github.com/org/repo/issues/1"}]""", "org/repo"), Is.Null, "non-releases path rejected");

        Assert.That(UpdateCheck.IsSafeReleaseUrl("https://github.com/org/repo/releases/tag/client-abcdef123", "org/repo"), Is.True);
        Assert.That(UpdateCheck.IsSafeFeedUrl("https://api.github.com/repos/org/repo/releases?per_page=10", "org/repo"), Is.True);
        Assert.That(UpdateCheck.IsSafeFeedUrl("http://api.github.com/repos/org/repo/releases", "org/repo"), Is.False);
        Assert.That(UpdateCheck.IsSafeFeedUrl("https://evil.example/repos/org/repo/releases", "org/repo"), Is.False);
    }

    [Test]
    public async Task RejectsOversizedResponseBodyAndTamperedCacheUrl()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "ms2-update-cap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string cacheFile = Path.Combine(tmpDir, UpdateCheck.CacheFileName);
        try
        {
            long t0 = new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            long buildTime = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

            // Oversized > 256 KB body is silently ignored
            string huge = "[{\"tag_name\":\"client-fedcba987\",\"draft\":false,\"prerelease\":true,\"published_at\":\"2026-12-15T18:00:00Z\",\"html_url\":\"https://github.com/org/repo/releases/tag/client-fedcba987\",\"body\":\""
                + new string('A', UpdateCheck.MaxResponseBytes + 4096) + "\"}]";
            var handler = new FakeHandler { Body = huge };
            using var client = new HttpClient(handler);
            var over = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0, client, repoSlug: "org/repo");
            Assert.That(over, Is.Null, "oversized response must be rejected silently");

            // Tampered cache with non-GitHub URL is ignored even within TTL
            UpdateCheck.SaveCache(cacheFile, new UpdateCache(t0, "client-fedcba987", "https://evil.example/stealer", "2026-12-15T18:00:00Z"));
            var tampered = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0 + 60, client, repoSlug: "org/repo");
            Assert.That(tampered, Is.Null, "tampered non-GitHub cached URL must be rejected");
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Test]
    public void ComparesClientCommitTagsAndSemverVersions()
    {
        var clientRel = new UpdateNotice("client-abcdef123", "https://github.com/org/repo/releases/tag/client-abcdef123", "2026-12-15T18:00:00Z");
        long olderCommit = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long newerCommit = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        // Same commit (with or without -dirty) is never newer
        Assert.That(UpdateCheck.IsNewer(clientRel, "1.0.0+abcdef123456", olderCommit), Is.False);
        Assert.That(UpdateCheck.IsNewer(clientRel, "1.0.0+abcdef123456-dirty", olderCommit), Is.False);
        // Older local build sees the newer pre-release
        Assert.That(UpdateCheck.IsNewer(clientRel, "1.0.0+000000000000", olderCommit), Is.True);
        // Newer local build does not nag for an older release
        Assert.That(UpdateCheck.IsNewer(clientRel, "1.0.0+999999999999", newerCommit), Is.False);

        // Semver release tags
        var semverRel = new UpdateNotice("v1.2.0", "https://github.com/org/repo/releases/tag/v1.2.0", "2026-12-15T18:00:00Z");
        Assert.That(UpdateCheck.IsNewer(semverRel, "1.0.0+abcdef123456", newerCommit), Is.True);
        Assert.That(UpdateCheck.IsNewer(semverRel, "1.2.0+abcdef123456", olderCommit), Is.False);
        Assert.That(UpdateCheck.IsNewer(semverRel, "2.0.0+abcdef123456", olderCommit), Is.False);
    }

    sealed class FakeHandler : HttpMessageHandler
    {
        public int Calls;
        public string LastUserAgent;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "[]";
        public Exception ThrowError;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUserAgent = request.Headers.UserAgent.ToString();
            if (ThrowError != null) throw ThrowError;
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json"),
            });
        }
    }

    [Test]
    public async Task DailyCacheRateLimitAndOfflineAreHandledSilently()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "ms2-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string cacheFile = Path.Combine(tmpDir, UpdateCheck.CacheFileName);
        try
        {
            const string feedJson = """[{"tag_name":"client-fedcba987","draft":false,"prerelease":true,"published_at":"2026-12-15T18:00:00Z","html_url":"https://github.com/org/repo/releases/tag/client-fedcba987"}]""";
            var handler = new FakeHandler { Body = feedJson };
            using var client = new HttpClient(handler);
            long t0 = new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            long buildTime = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

            // First check fetches once with generic User-Agent and caches result
            var first = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0, client);
            Assert.That(first, Is.Not.Null);
            Assert.That(first!.Value.Tag, Is.EqualTo("client-fedcba987"));
            Assert.That(handler.Calls, Is.EqualTo(1));
            Assert.That(handler.LastUserAgent, Is.EqualTo(UpdateCheck.UserAgent));

            // Second check within 24 hours uses cache (no HTTP request)
            var cached = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0 + 3600, client);
            Assert.That(cached, Is.EqualTo(first));
            Assert.That(handler.Calls, Is.EqualTo(1));

            // After 24 hours, fetches again
            var refreshed = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0 + UpdateCheck.CacheTtlSeconds, client);
            Assert.That(refreshed, Is.EqualTo(first));
            Assert.That(handler.Calls, Is.EqualTo(2));

            // Rate limited (403) is silent and records cache so it does not hammer the API
            File.Delete(cacheFile);
            handler.Status = HttpStatusCode.Forbidden;
            var rl = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0, client);
            Assert.That(rl, Is.Null);
            Assert.That(File.Exists(cacheFile), Is.True);

            // Offline (HttpRequestException) is silent and does not throw
            File.Delete(cacheFile);
            handler.ThrowError = new HttpRequestException("offline");
            var offline = await UpdateCheck.CheckAsync("https://api.github.com/repos/org/repo/releases", cacheFile, "1.0.0+000000000000", buildTime, t0, client);
            Assert.That(offline, Is.Null);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    /// <summary>A releases feed as the API pages it: newest first, <c>per_page</c> releases from <c>page</c>.</summary>
    sealed class PagedFeed : HttpMessageHandler
    {
        public readonly List<string> Tags = new();
        public readonly List<string> Asked = new();
        /// <summary>The status of a page (from 1); null is OK.</summary>
        public Func<int, HttpStatusCode?> StatusOf = _ => null;
        /// <summary>Releases left out of their page, which is so many shorter.</summary>
        public readonly HashSet<string> Withheld = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.PathAndQuery);
            var query = request.RequestUri.Query.TrimStart('?').Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => int.Parse(p[1]));
            int per = query["per_page"], page = query.GetValueOrDefault("page", 1);
            if (StatusOf(page) is { } status) return Task.FromResult(new HttpResponseMessage(status));
            var newest = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
            var items = Tags.Select((tag, i) => (tag, json: $"{{\"tag_name\":\"{tag}\",\"draft\":false,\"published_at\":\"{newest.AddHours(-i):yyyy-MM-ddTHH:mm:ssZ}\","
                + $"\"html_url\":\"https://github.com/org/repo/releases/tag/{tag}\"}}")).Skip((page - 1) * per).Take(per).Where(r => !Withheld.Contains(r.tag)).Select(r => r.json);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[" + string.Join(",", items) + "]", Encoding.UTF8, "application/json"),
            });
        }
    }

    [TestCase(0, 1)]
    [TestCase(9, 1)]
    [TestCase(10, 2)]
    [TestCase(37, 4)]
    public async Task NewestClientReleaseIsFoundBehindEngineReleases(int engineReleases, int requests)
    {
        var feed = new PagedFeed();
        for (int i = 0; i < engineReleases; i++) feed.Tags.Add($"engine-4.8-ms2.{engineReleases - i}");
        feed.Tags.Add("client-abcdef123");
        for (int i = 0; i < 25; i++) feed.Tags.Add($"client-{i:x9}");
        using var client = new HttpClient(feed);
        var (latest, ok) = await UpdateCheck.FetchAsync(UpdateCheck.ReleasesApiUrl("org/repo"), client, "org/repo");
        Assert.That(latest?.Tag, Is.EqualTo("client-abcdef123"));
        Assert.That(ok, Is.True);
        Assert.That(feed.Asked, Has.Count.EqualTo(requests), string.Join(" ", feed.Asked));
    }

    [Test]
    public async Task AShortPageDoesNotEndTheSearch()
    {
        var feed = new PagedFeed();
        for (int i = 0; i < UpdateCheck.ReleasesPerPage; i++) feed.Tags.Add($"engine-{i}");
        feed.Tags.Add("client-abcdef123");
        feed.Withheld.Add("engine-3");
        using var client = new HttpClient(feed);
        var (latest, ok) = await UpdateCheck.FetchAsync(UpdateCheck.ReleasesApiUrl("org/repo"), client, "org/repo");
        Assert.That(latest?.Tag, Is.EqualTo("client-abcdef123"));
        Assert.That(ok, Is.True);
        Assert.That(feed.Asked, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task FeedWithoutClientReleasesEndsTheCheck()
    {
        var feed = new PagedFeed();
        using var client = new HttpClient(feed);
        string url = UpdateCheck.ReleasesApiUrl("org/repo");
        // the feed ends at its first empty page
        for (int i = 0; i < 12; i++) feed.Tags.Add($"engine-{i}");
        Assert.That(await UpdateCheck.FetchAsync(url, client, "org/repo"), Is.EqualTo(((UpdateNotice?)null, true)));
        Assert.That(feed.Asked, Has.Count.EqualTo(3));
        // a feed that goes on: a bounded number of requests
        for (int i = 0; i < 500; i++) feed.Tags.Add($"satori-{i}");
        feed.Asked.Clear();
        Assert.That(await UpdateCheck.FetchAsync(url, client, "org/repo"), Is.EqualTo(((UpdateNotice?)null, true)));
        Assert.That(feed.Asked, Has.Count.EqualTo(UpdateCheck.MaxPages));
        // a later page rate limited is recorded like a first one, one that fails is asked again at the next start
        feed.StatusOf = page => page == 2 ? HttpStatusCode.Forbidden : null;
        Assert.That(await UpdateCheck.FetchAsync(url, client, "org/repo"), Is.EqualTo(((UpdateNotice?)null, true)));
        feed.StatusOf = page => page == 2 ? HttpStatusCode.BadGateway : null;
        Assert.That(await UpdateCheck.FetchAsync(url, client, "org/repo"), Is.EqualTo(((UpdateNotice?)null, false)));
    }

    [Test]
    public void ExperimentalOptionPageDefaultsUpdateCheckOff()
    {
        Assert.That(ExperimentalOptionPage.DefaultOf("update_check"), Is.False);
    }
}
