using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Godot host for the opt-out daily GitHub release update check (<see cref="UpdateCheck"/>).
/// Runs HTTP off the main thread once per session at launcher/login start, reads the public repo owner/name from
/// build metadata stamped from README.md (or README.md directly in a source checkout), caches at most once per day
/// under <c>user://update_check.json</c>, and stays completely silent when offline, rate-limited, or disabled.
/// </summary>
public static class UpdateCheckHost
{
    static readonly System.Net.Http.HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    static int started;
    static bool dismissed;
    static UpdateNotice? available;

    /// <summary>The newer release found in this session, if any and not dismissed.</summary>
    public static UpdateNotice? Available => dismissed ? null : available;

    /// <summary>Raised on the main thread when a newer release notice becomes available.</summary>
    public static event Action<UpdateNotice> NoticeReady;

    /// <summary>Dismisses the update notice for the rest of this session.</summary>
    public static void Dismiss() => dismissed = true;

    /// <summary>Resets session state (for automated tests only).</summary>
    internal static void ResetForTest()
    {
        Interlocked.Exchange(ref started, 0);
        dismissed = false;
        available = null;
    }

    /// <summary>Reads <c>owner/repo</c> from build metadata stamped from README.md, or from README.md beside res://.</summary>
    public static string ResolveRepository()
    {
        var asm = typeof(UpdateCheckHost).Assembly;
        foreach (var attr in asm.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (attr.Key == "Ms2Repository" && UpdateCheck.IsValidRepoSlug(attr.Value))
                return attr.Value;
        }
        try
        {
            string res = ProjectSettings.GlobalizePath("res://");
            if (!string.IsNullOrEmpty(res))
            {
                string readme = Path.GetFullPath(Path.Combine(res, "..", "README.md"));
                if (File.Exists(readme))
                    return UpdateCheck.ParseRepoFromReadme(File.ReadAllText(readme));
            }
        }
        catch { }
        return null;
    }

    static string BuildInformationalVersion() =>
        typeof(UpdateCheckHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    static long BuildCommitUnix()
    {
        foreach (var attr in typeof(UpdateCheckHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (attr.Key == "Ms2CommitUnix" && long.TryParse(attr.Value, out long unix))
                return unix;
        }
        return 0;
    }

    /// <summary>
    /// Starts the background update check once per session (when <see cref="Settings.UpdateCheck"/> is on).
    /// Safe to call from Launcher and Login <c>_Ready</c>; never blocks the main thread.
    /// </summary>
    public static void StartOnce()
    {
        if (!Settings.UpdateCheck) return;
        if (Interlocked.CompareExchange(ref started, 1, 0) != 0) return;

        string feedUrl = TestHooks.Env(Hook.UPDATE_FEED_URL);
        if (string.IsNullOrEmpty(feedUrl))
        {
            string repo = ResolveRepository();
            feedUrl = UpdateCheck.ReleasesApiUrl(repo);
        }
        if (string.IsNullOrEmpty(feedUrl)) return;

        string cachePath = ProjectSettings.GlobalizePath("user://" + UpdateCheck.CacheFileName);
        string infoVer = BuildInformationalVersion();
        long commitUnix = BuildCommitUnix();
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        _ = Task.Run(async () =>
        {
            try
            {
                var found = await UpdateCheck.CheckAsync(feedUrl, cachePath, infoVer, commitUnix, nowUnix, SharedHttp)
                    .ConfigureAwait(false);
                if (found is { } notice)
                {
                    available = notice;
                    Callable.From(() => PublishOnMainThread(notice)).CallDeferred();
                }
            }
            catch { }
        });
    }

    static void PublishOnMainThread(UpdateNotice notice)
    {
        if (dismissed || !Settings.UpdateCheck) return;
        NoticeReady?.Invoke(notice);
    }
}
