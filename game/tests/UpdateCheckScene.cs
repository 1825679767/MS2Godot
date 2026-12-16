using System;
using System.IO;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// On-display check for the GitHub update check (res://tests/update_check_scene.tscn):
/// Expects MS2_UPDATE_FEED_URL pointing to a local fake release feed and MS2_SHELL_OPEN_LOG set.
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
        if (banner.ShownNotice is { } notice && logged != notice.Url)
            Fail($"click logged '{logged}', expected '{notice.Url}'");

        // Verify daily cache file was written under user://
        string cachePath = ProjectSettings.GlobalizePath("user://" + UpdateCheck.CacheFileName);
        if (!File.Exists(cachePath)) Fail("update_check.json cache file not written");

        launcher.QueueFree();
        await Frames(5);

        // 2) Login screen shows the same notice from session/cache
        var login = GD.Load<PackedScene>(GameFlow.LoginScene).Instantiate<LoginScene>();
        GetTree().Root.AddChild(login);
        var loginBanner = login.GetNodeOrNull<UpdateNoticeBanner>("UpdateNoticeBanner");
        if (loginBanner == null || !await Until(() => loginBanner.ShownNotice != null && login.DialogOpen, 1200))
            Fail("update notice or login dialog did not appear on LoginScene");
        await Frames(20);
        Shot("c_update_notice_login.png");

        login.QueueFree();
        await Frames(5);
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"update-check-scene: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
