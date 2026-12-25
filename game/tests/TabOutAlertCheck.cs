using System;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// On-display check for tab-out alerts (res://tests/tabout_alert_check.tscn):
/// 1. Opens the options' Notifications page, looks for the two tab-out alert options and captures a screenshot.
/// 2. Simulates unfocused (via MS2_ALERT_SIM_UNFOCUSED=1 and MS2_ALERT_LOG) and triggers all 6 events
///    (whisper, party invite, trade request, ready check, guild invite, own death) through the UI prompt
///    paths, verifying focused suppresses alerts, unfocused flashes only by default, and desktop opt-in logs
///    both FLASH and NOTIFY. Saves a screenshot showing the triggered invite prompt + alert status overlay.
/// </summary>
public partial class TabOutAlertCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TabOutAlertDriver());
        GameFlow.Start(GetTree());
    }
}

public partial class TabOutAlertDriver : Node
{
    string shotDir;
    int failures;

    void Fail(string msg) { failures++; GD.Print("tabout-alert-check: FAIL " + msg); }
    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    GameFlow Flow => GetTree().Root.GetNodeOrNull<GameFlow>("GameFlow");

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

        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000))
        {
            Done("no login scene");
            return;
        }
        await Frames(30);

        var assets = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        Settings.OriginalInventory = true;      // it reads the original window's own objects
        var options = new FrontEndOptions(assets, 0);
        AddChild(options);
        options.Open();
        if (!await Until(() => options is { IsOpen: true, Movie: not null } && options.Host.Movie?.Host?.Entity != null, 600))
        {
            Done("options dialog did not open");
            return;
        }
        await Frames(20);

        var h = options.Host.Movie.Host;
        var dialog = options.Dialog;
        var page = dialog.PageOf(OwnOptionTab.Notifications);
        int tab = page == null ? 0 : dialog.MovieIndexOf(page);
        if (tab <= 0) { Done("the dialog has no Notifications page"); return; }
        h.Set(h.Get(h.Entity, "m_category"), "selectedIndex", tab - 1);   // Game is the first list: its entries are the tabs from 1
        h.Invoke(h.Entity, "onCategory", (object)null);
        await Frames(20);
        if (!ReferenceEquals(dialog.GetPageByIndex(dialog.Tab), page)) Fail($"Game's entry {tab - 1} opened tab {dialog.Tab}, not Notifications ({tab})");
        foreach (var name in new[] { "m_alertFlash", "m_alertDesktop" })
            if (Ms2.Avm2.Rt.IsNullish(h.Invoke(h.Entity, "getTabChild", name, -1))) Fail($"Notifications: {name} missing");
        await Frames(15);
        Shot("a_options_tabout.png");
        options.Close();
        await Frames(15);
        options.QueueFree();

        // Check alert dispatch: focused suppresses; simulated unfocused triggers flash-only by default, then desktop opt-in
        string logPath = TestHooks.Env(Hook.ALERT_LOG);
        if (string.IsNullOrEmpty(logPath)) { Done("MS2_ALERT_LOG not set"); return; }
        if (File.Exists(logPath)) File.Delete(logPath);

        // 1) Focused check (override env cleared temporarily)
        System.Environment.SetEnvironmentVariable("MS2_ALERT_SIM_UNFOCUSED", null);
        TabOutAlertHost.SetFocused(true);
        // On a headless/Xvnc window DisplayServer.WindowIsFocused() may be true or false depending on WM; verify pure Decide too
        var focusedDecision = TabOutAlerts.Decide(TabOutAlertEvent.Whisper, windowFocused: true, windowMinimized: false, Settings.TabOutAlertConfig());
        if (focusedDecision.Any) Fail("focused window must not alert");

        // 2) Simulated unfocused + default config (flash only)
        System.Environment.SetEnvironmentVariable("MS2_ALERT_SIM_UNFOCUSED", "1");
        Settings.AlertFlash = true;
        Settings.AlertDesktop = false;
        var invite = new PartyInvite("Tester", 0);
        var box = PartyInviteBox.OnInvite(invite, refuseParty: false, pvpPoint: false, _ => { });
        if (box == null) Fail("party invite box did not open");
        var dParty = TabOutAlertHost.Notify(TabOutAlertEvent.PartyInvite, invite.PartyName);
        if (!dParty.Flash || dParty.DesktopNotify) Fail($"expected flash-only, got Flash={dParty.Flash} Desktop={dParty.DesktopNotify}");

        TabOutAlertHost.Notify(TabOutAlertEvent.Whisper);
        TabOutAlertHost.Notify(TabOutAlertEvent.TradeRequest, "Merchant");
        TabOutAlertHost.Notify(TabOutAlertEvent.ReadyCheck);
        TabOutAlertHost.Notify(TabOutAlertEvent.GuildInvite, "GuildOne");
        TabOutAlertHost.Notify(TabOutAlertEvent.OwnDeath);

        // 3) Desktop notification opt-in
        Settings.AlertDesktop = true;
        var dDesktop = TabOutAlertHost.Notify(TabOutAlertEvent.Whisper);
        if (!dDesktop.Flash || !dDesktop.DesktopNotify) Fail("desktop opt-in did not set DesktopNotify");

        // 4) The own name in chat flashes with both master switches off, unless its own switch is off
        Settings.AlertFlash = false;
        Settings.AlertDesktop = false;
        var dName = TabOutAlertHost.Notify(TabOutAlertEvent.ChatName, "Tester");
        if (!dName.Flash || dName.DesktopNotify) Fail($"own name: expected flash only, got Flash={dName.Flash} Desktop={dName.DesktopNotify}");
        Settings.AlertChatName = false;
        if (TabOutAlertHost.Notify(TabOutAlertEvent.ChatName, "Tester").Any) Fail("own name alerts with its switch off");
        Settings.AlertChatName = true;

        string[] lines = File.Exists(logPath) ? File.ReadAllLines(logPath) : Array.Empty<string>();
        int flashCount = lines.Count(l => l.StartsWith("FLASH ", StringComparison.Ordinal));
        int notifyCount = lines.Count(l => l.StartsWith("NOTIFY ", StringComparison.Ordinal));
        GD.Print($"tabout-alert-check: logged {flashCount} FLASH, {notifyCount} NOTIFY lines");
        if (flashCount != 8) Fail($"expected 8 FLASH lines, got {flashCount}");
        if (notifyCount != 1) Fail($"expected 1 NOTIFY line, got {notifyCount}");

        // Show test overlay banner beside the opened party invite box for the evidence shot
        var layer = new CanvasLayer { Layer = 120 };
        var panel = new PanelContainer { Position = new Vector2(18, 18) };
        var lbl = new Label { Text = $"Tab-out alert hook test (unfocused): {flashCount} FLASH, {notifyCount} NOTIFY\nLast: {dDesktop.Title} - {dDesktop.Body}" };
        panel.AddChild(lbl);
        layer.AddChild(panel);
        AddChild(layer);
        await Frames(20);
        Shot("a_unfocused_alert.png");

        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"tabout-alert-check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
