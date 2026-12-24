using System;
using System.Collections.Generic;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class TabOutAlertsTests
{
    [Test]
    public void DefaultsAreOptInMasterOffAndEventsReady()
    {
        var cfg = TabOutAlertConfig.Default;
        Assert.That(cfg.Flash, Is.False, "master flash switch defaults off");
        Assert.That(cfg.DesktopNotify, Is.False, "desktop notify defaults off");
        foreach (TabOutAlertEvent ev in Enum.GetValues<TabOutAlertEvent>())
        {
            Assert.That(cfg.IsEventEnabled(ev), Is.True, $"per-event toggle ready when master enabled: {ev}");
            Assert.That(TabOutAlerts.Decide(ev, windowFocused: false, windowMinimized: false, cfg, "PlayerA").Any,
                Is.EqualTo(ev == TabOutAlertEvent.ChatName), $"by default only the own name in chat alerts: {ev}");
        }
        Assert.That(ExperimentalOptionPage.DefaultOf("alert_flash"), Is.False);
        Assert.That(ExperimentalOptionPage.DefaultOf("alert_desktop"), Is.False);
    }

    [Test]
    public void FocusedAndNotMinimizedNeverAlerts()
    {
        var cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true);
        foreach (TabOutAlertEvent ev in Enum.GetValues<TabOutAlertEvent>())
        {
            var d = TabOutAlerts.Decide(ev, windowFocused: true, windowMinimized: false, cfg, "Alice");
            Assert.That(d.Any, Is.False, ev.ToString());
            Assert.That(d.Flash, Is.False);
            Assert.That(d.DesktopNotify, Is.False);
        }
    }

    [Test]
    public void UnfocusedOrMinimizedAlertsForEveryEvent()
    {
        var cfg = TabOutAlertConfig.Default with { Flash = true };
        foreach (TabOutAlertEvent ev in Enum.GetValues<TabOutAlertEvent>())
        {
            var unfocused = TabOutAlerts.Decide(ev, windowFocused: false, windowMinimized: false, cfg, "PlayerA");
            Assert.That(unfocused.Flash, Is.True, $"unfocused {ev}");
            Assert.That(unfocused.DesktopNotify, Is.False, $"default desktop off {ev}");
            Assert.That(unfocused.Title, Does.StartWith("MS2Godot:"));
            Assert.That(unfocused.Body, Is.Not.Empty);

            var minimized = TabOutAlerts.Decide(ev, windowFocused: true, windowMinimized: true, cfg, "PlayerA");
            Assert.That(minimized.Flash, Is.True, $"minimized {ev}");
            Assert.That(minimized.DesktopNotify, Is.False);
        }
    }

    [Test]
    public void PerEventTogglesSuppressOnlyThatEvent()
    {
        var cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, Whisper: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.Whisper, false, false, cfg).Any, Is.False);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.PartyInvite, false, false, cfg).Any, Is.True);

        cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, PartyInvite: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.PartyInvite, false, false, cfg).Any, Is.False);

        cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, TradeRequest: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.TradeRequest, false, false, cfg).Any, Is.False);

        cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, ReadyCheck: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.ReadyCheck, false, false, cfg).Any, Is.False);

        cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, GuildInvite: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.GuildInvite, false, false, cfg).Any, Is.False);

        cfg = new TabOutAlertConfig(Flash: true, DesktopNotify: true, OwnDeath: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.OwnDeath, false, false, cfg).Any, Is.False);
    }

    [Test]
    public void TheOwnNameInChatFlashesWithoutTheMasterSwitchButNotifiesOnlyWithIt()
    {
        var d = TabOutAlerts.Decide(TabOutAlertEvent.ChatName, false, false, TabOutAlertConfig.Default, "Alice");
        Assert.That((d.Flash, d.DesktopNotify, d.Body), Is.EqualTo((true, false, "Alice wrote your name in chat.")));
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.ChatName, true, false, TabOutAlertConfig.Default).Any, Is.False, "in front");
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.ChatName, false, false, new TabOutAlertConfig(true, true, ChatName: false)).Any, Is.False, "its own switch");
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.ChatName, false, false, TabOutAlertConfig.Default with { DesktopNotify = true }).DesktopNotify, Is.True);
        Assert.That(ExperimentalOptionPage.DefaultOf("alert_chat_name"), Is.True);
    }

    [Test]
    public void DesktopNotifyOptInAndFlashOff()
    {
        var cfg = new TabOutAlertConfig(Flash: false, DesktopNotify: true);
        var d = TabOutAlerts.Decide(TabOutAlertEvent.ReadyCheck, false, false, cfg);
        Assert.That(d.Flash, Is.False);
        Assert.That(d.DesktopNotify, Is.True);

        var off = new TabOutAlertConfig(Flash: false, DesktopNotify: false);
        Assert.That(TabOutAlerts.Decide(TabOutAlertEvent.ReadyCheck, false, false, off).Any, Is.False);
    }

    [Test]
    public void LinuxAndWindowsNotificationProcessUseSafeArguments()
    {
        var linuxMissing = TabOutAlerts.BuildNotificationProcess("Title", "Body", isLinux: true, isWindows: false, linuxNotifySendPath: null);
        Assert.That(linuxMissing, Is.Null, "missing notify-send skips silently");

        var linux = TabOutAlerts.BuildNotificationProcess("MS2Godot: Whisper", "hello\n$(rm -rf /)", isLinux: true, isWindows: false, linuxNotifySendPath: "/usr/bin/notify-send");
        Assert.That(linux, Is.Not.Null);
        Assert.That(linux.UseShellExecute, Is.False);
        Assert.That(linux.FileName, Is.EqualTo("/usr/bin/notify-send"));
        Assert.That(linux.ArgumentList, Is.EqualTo(new[] { "--app-name=MS2Godot", "--", "MS2Godot: Whisper", "hello $(rm -rf /)" }));

        var win = TabOutAlerts.BuildNotificationProcess("MS2Godot: Trade", "<Alice & Bob>", isLinux: false, isWindows: true);
        Assert.That(win, Is.Not.Null);
        Assert.That(win.UseShellExecute, Is.False);
        Assert.That(win.FileName, Is.EqualTo("powershell.exe"));
        Assert.That(win.Environment.ContainsKey("MS2_NOTIFY_XML"), Is.True);
        string decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(win.Environment["MS2_NOTIFY_XML"]));
        Assert.That(decoded, Does.Contain("&lt;Alice &amp; Bob&gt;"));
    }

    [Test]
    public void FindExecutableOnPathResolvesOrReturnsNull()
    {
        var existing = new HashSet<string> { "/usr/local/bin/notify-send" };
        Assert.That(TabOutAlerts.FindExecutableOnPath("notify-send", "/bin:/usr/local/bin:/usr/bin", existing.Contains, ':'),
            Is.EqualTo("/usr/local/bin/notify-send"));
        Assert.That(TabOutAlerts.FindExecutableOnPath("notify-send", "/bin:/usr/bin", existing.Contains, ':'), Is.Null);
        Assert.That(TabOutAlerts.FindExecutableOnPath("notify-send", "", existing.Contains, ':'), Is.Null);
    }

    [Test]
    public void SanitizeStripsControlCharsAndTruncates()
    {
        Assert.That(TabOutAlerts.SanitizeText("  hi\r\n\t\x01there  "), Is.EqualTo("hi there"));
        Assert.That(TabOutAlerts.SanitizeText(new string('a', 200), 10), Is.EqualTo(new string('a', 10)));
    }
}
