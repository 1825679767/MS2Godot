using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// On-display check for the GitHub update check (res://tests/update_check_scene.tscn):
/// Answers the feed itself with one release newer than this build (MS2_UPDATE_FEED_URL is set to its own loopback address), so
/// it never asks the network. Needs MS2_SHELL_OPEN_LOG, and a user folder of its own: it writes the setting and the daily cache.
/// 1. Opens LauncherScene, verifies the non-blocking UpdateNoticeBanner appears with the newer release tag,
///    captures c_update_notice_launcher.png, clicks "Open release" and verifies MS2_SHELL_OPEN_LOG records the
///    release page URL (never auto-opened before click).
/// 2. Opens LoginScene, verifies the banner appears there too (using the cached daily result) and captures
///    c_update_notice_login.png.
/// </summary>
public partial class UpdateCheckScene : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new UpdateCheckDriver());
    }
}

public partial class UpdateCheckDriver : Node
{
    string shotDir;
    int failures;

    void Fail(string msg) { failures++; GD.Print("update-check-scene: FAIL " + msg); }
    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    void Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shotDir, name));
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--out") shotDir = args[i + 1];

        string shellLog = TestHooks.Env(Hook.SHELL_OPEN_LOG);
        if (string.IsNullOrEmpty(shellLog)) { Done("MS2_SHELL_OPEN_LOG not set"); return; }
        if (File.Exists(shellLog)) File.Delete(shellLog);

        // a result of an earlier run would be taken for today's
        string oldCache = ProjectSettings.GlobalizePath("user://" + UpdateCheck.CacheFileName);
        if (File.Exists(oldCache)) File.Delete(oldCache);

        // Verify build metadata resolved owner/name from README.md
        string repo = UpdateCheckHost.ResolveRepository();
        GD.Print($"update-check-scene: resolved repo '{repo}'");
        if (string.IsNullOrEmpty(repo) || !repo.Contains('/')) Fail($"ResolveRepository returned '{repo}'");

        // 0) Default OFF: Launcher creates no UpdateNoticeBanner node and writes no cache file
        if (Settings.UpdateCheck) Fail("Settings.UpdateCheck should default to false");
        UpdateCheckHost.ResetForTest();
        var defaultLauncher = GD.Load<PackedScene>(GameFlow.LauncherScene).Instantiate<LauncherScene>();
        GetTree().Root.AddChild(defaultLauncher);
        await Frames(10);
        if (defaultLauncher.GetNodeOrNull<UpdateNoticeBanner>("UpdateNoticeBanner") != null)
            Fail("Launcher created UpdateNoticeBanner while UpdateCheck is off");
        defaultLauncher.QueueFree();
        await Frames(5);

        // 1) Opt-in ON: Launcher screen with fake local feed
        using var feed = new FakeFeed(repo);
        System.Environment.SetEnvironmentVariable(Hook.UPDATE_FEED_URL, feed.Url);
        Settings.UpdateCheck = true;
        UpdateCheckHost.ResetForTest();
        var launcher = GD.Load<PackedScene>(GameFlow.LauncherScene).Instantiate<LauncherScene>();
        GetTree().Root.AddChild(launcher);
        var banner = launcher.GetNodeOrNull<UpdateNoticeBanner>("UpdateNoticeBanner");
        if (banner == null) { Done("Launcher missing UpdateNoticeBanner"); return; }
        if (banner.IsProcessing()) Fail("UpdateNoticeBanner should not poll per frame (_Process must be off)");

        if (!await Until(() => banner.ShownNotice != null, 600))
            Fail("update notice did not appear on Launcher");
        await Frames(15);

        // Browser must NOT open before user clicks
        if (File.Exists(shellLog) && File.ReadAllText(shellLog).Trim().Length > 0)
            Fail("browser opened before click");

        Shot("c_update_notice_launcher.png");

        // Click "Open release" -> logs URL to MS2_SHELL_OPEN_LOG
        banner.ClickOpenRelease();
        string logged = File.Exists(shellLog) ? File.ReadAllText(shellLog).Trim() : "";
        GD.Print($"update-check-scene: open click logged '{logged}'");
        if (feed.Asked == 0) Fail("the local feed was not asked");
        if (banner.ShownNotice is { } shown && shown.Tag != FakeFeed.Tag) Fail($"the notice names '{shown.Tag}', the feed lists '{FakeFeed.Tag}'");
        if (banner.ShownNotice is { } notice && logged != notice.Url)
            Fail($"click logged '{logged}', expected '{notice.Url}'");

        // Verify daily cache file was written under user://
        string cachePath = ProjectSettings.GlobalizePath("user://" + UpdateCheck.CacheFileName);
        if (!File.Exists(cachePath)) Fail("update_check.json cache file not written");

        launcher.QueueFree();
        await Frames(5);

        // 2) Login screen shows the same notice from session/cache
        // Started without the flow: data with no loginbgbgm.xml needs the backdrop picked, or the scene opens no dialog.
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        if (!packs.Exists("Xml", "table/loginbgbgm.xml")) GameFlow.SelectLoginBackdrop(packs, null, _ => 0);
        var login = GD.Load<PackedScene>(GameFlow.LoginScene).Instantiate<LoginScene>();
        GetTree().Root.AddChild(login);
        var loginBanner = login.GetNodeOrNull<UpdateNoticeBanner>("UpdateNoticeBanner");
        if (loginBanner == null || !await Until(() => loginBanner.ShownNotice != null && login.DialogOpen, 1200))
            Fail($"LoginScene: update notice {(loginBanner?.ShownNotice != null ? "shown" : "missing")}, login dialog {(login.DialogOpen ? "open" : "not open")}");
        await Frames(20);
        Shot("c_update_notice_login.png");

        login.QueueFree();
        await Frames(5);
        Done(null);
    }

    void Done(string fail)
    {
        Settings.UpdateCheck = false;
        if (fail != null) Fail(fail);
        GD.Print($"update-check-scene: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}

/// <summary>A release feed on a loopback port: every request gets one client release, published a day from now.</summary>
sealed class FakeFeed : IDisposable
{
    public const string Tag = "client-0123456789ab";
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly byte[] answer;
    volatile int asked;

    public int Asked => asked;
    public string Url => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/releases";

    public FakeFeed(string repo)
    {
        string published = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        string body = $"[{{\"tag_name\":\"{Tag}\",\"html_url\":\"https://github.com/{repo}/releases/tag/{Tag}\",\"published_at\":\"{published}\"}}]";
        answer = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
        listener.Start();
        _ = Task.Run(Serve);
    }

    async Task Serve()
    {
        var request = new byte[8192];
        while (true)
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                int n = 0, got;
                while (n < request.Length && !Encoding.ASCII.GetString(request, 0, n).Contains("\r\n\r\n")
                       && (got = await stream.ReadAsync(request.AsMemory(n))) > 0) n += got;
                asked++;
                await stream.WriteAsync(answer);
            }
            catch (IOException) { }                       // the client left
            catch (Exception) { return; }                 // the listener was stopped
        }
    }

    public void Dispose() => listener.Stop();
}
