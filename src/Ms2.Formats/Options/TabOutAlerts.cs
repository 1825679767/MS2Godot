using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Ms2.Formats.Options;

/// <summary>
/// Gameplay events that can raise a tab-out alert when the game window is unfocused or minimized.
/// The original client plays audio and opens in-game dialogs without OS taskbar flashing or desktop
/// notifications; this is an intentional quality-of-life extension hooked into the existing UI prompt
/// handlers:
/// <list type="bullet">
/// <item><see cref="Whisper"/>: UIWhisperNotifyDialog::AddWhisper (uimessenger.cpp:2886, uiwhispernotifydialog.cpp:245).</item>
/// <item><see cref="PartyInvite"/>: CPartyManager::OnPartyInvite @0x14162c8b0 (partymanager.cpp:968).</item>
/// <item><see cref="TradeRequest"/>: CTradeManagerEx::OnTradeRequest @0x14185bec0 (trademanagerex_1.cpp:384).</item>
/// <item><see cref="ReadyCheck"/>: PartyVoteReadyCli::vfunc_2 (partyvotecli.cpp:254-261), OnPartyDungeonMatchConfirm (partymanager.cpp:1344), OnPartyDungeonRoomCreate (partymanager.cpp:1503).</item>
/// <item><see cref="GuildInvite"/>: CGuildManager::FUN_1413bdbb0 (guildmanager.cpp:1606).</item>
/// <item><see cref="OwnDeath"/>: MyPC::vfunc_137 dead branch (mypc.cpp:1345-1357) and OnAutoRevive (scenestategame.cpp:4332).</item>
/// <item><see cref="ChatName"/>: another player's chat line has the player's name (UIMessengerBrowser's user chat,
/// uimessenger.cpp:2829); flashes the taskbar even with the master switch off, since it has a switch of its own.</item>
/// </list>
/// </summary>
public enum TabOutAlertEvent
{
    Whisper,
    PartyInvite,
    TradeRequest,
    ReadyCheck,
    GuildInvite,
    OwnDeath,
    ChatName,
}

/// <summary>
/// Per-event and delivery switches for tab-out alerts. Master delivery switches (taskbar flash and
/// desktop notification) default off to match the original client; per-event switches default on so
/// enabling a master switch works immediately.
/// </summary>
public readonly record struct TabOutAlertConfig(
    bool Flash = false,
    bool DesktopNotify = false,
    bool Whisper = true,
    bool PartyInvite = true,
    bool TradeRequest = true,
    bool ReadyCheck = true,
    bool GuildInvite = true,
    bool OwnDeath = true,
    bool ChatName = true)
{
    public TabOutAlertConfig() : this(false, false, true, true, true, true, true, true, true) { }
    public static readonly TabOutAlertConfig Default = new();

    public bool IsEventEnabled(TabOutAlertEvent ev) => ev switch
    {
        TabOutAlertEvent.Whisper => Whisper,
        TabOutAlertEvent.PartyInvite => PartyInvite,
        TabOutAlertEvent.TradeRequest => TradeRequest,
        TabOutAlertEvent.ReadyCheck => ReadyCheck,
        TabOutAlertEvent.GuildInvite => GuildInvite,
        TabOutAlertEvent.OwnDeath => OwnDeath,
        TabOutAlertEvent.ChatName => ChatName,
        _ => false,
    };
}

/// <summary>The action to take for one tab-out alert event.</summary>
public readonly record struct TabOutAlertDecision(bool Flash, bool DesktopNotify, string Title, string Body)
{
    public static readonly TabOutAlertDecision None = new(false, false, "", "");
    public bool Any => Flash || DesktopNotify;
}

/// <summary>
/// Pure decision logic, text sanitization, and non-blocking OS desktop notification dispatch
/// (Linux <c>notify-send</c> when present on PATH; Windows PowerShell toast/notification) for tab-out alerts.
/// </summary>
public static class TabOutAlerts
{
    public const string AppName = "MS2Godot";
    public const int MaxDetailLength = 120;

    static int linuxNotifyProbed;
    static string linuxNotifyPath;

    /// <summary>
    /// Decides whether to flash the taskbar and/or send an OS desktop notification.
    /// Never alerts while the window is focused and not minimized.
    /// </summary>
    public static TabOutAlertDecision Decide(
        TabOutAlertEvent ev,
        bool windowFocused,
        bool windowMinimized,
        TabOutAlertConfig config,
        string detail = null)
    {
        if (windowFocused && !windowMinimized) return TabOutAlertDecision.None;
        if (!config.IsEventEnabled(ev)) return TabOutAlertDecision.None;
        bool flash = config.Flash || ev == TabOutAlertEvent.ChatName;
        if (!flash && !config.DesktopNotify) return TabOutAlertDecision.None;

        var (title, body) = MessageFor(ev, detail);
        return new TabOutAlertDecision(flash, config.DesktopNotify, title, body);
    }

    /// <summary>Returns the sanitized notification title and body for <paramref name="ev"/>.</summary>
    public static (string Title, string Body) MessageFor(TabOutAlertEvent ev, string detail = null)
    {
        string clean = SanitizeText(detail, MaxDetailLength);
        return ev switch
        {
            TabOutAlertEvent.Whisper => (AppName + ": Whisper", clean.Length > 0 ? clean : "You received a whisper."),
            TabOutAlertEvent.PartyInvite => (AppName + ": Party invite", clean.Length > 0 ? $"Party invite from {clean}." : "You received a party invite."),
            TabOutAlertEvent.TradeRequest => (AppName + ": Trade request", clean.Length > 0 ? $"Trade request from {clean}." : "You received a trade request."),
            TabOutAlertEvent.ReadyCheck => (AppName + ": Ready check", clean.Length > 0 ? clean : "A party or dungeon ready check started."),
            TabOutAlertEvent.GuildInvite => (AppName + ": Guild invite", clean.Length > 0 ? $"Guild invite to {clean}." : "You received a guild invite."),
            TabOutAlertEvent.OwnDeath => (AppName + ": Character died", clean.Length > 0 ? clean : "Your character has died."),
            TabOutAlertEvent.ChatName => (AppName + ": Chat", clean.Length > 0 ? $"{clean} wrote your name in chat." : "Your name was written in chat."),
            _ => (AppName, clean),
        };
    }

    /// <summary>Strips control characters, collapses newlines to spaces, trims and truncates to <paramref name="maxLen"/>.</summary>
    public static string SanitizeText(string text, int maxLen = MaxDetailLength)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 0) return "";
        var sb = new StringBuilder(Math.Min(text.Length, maxLen));
        bool lastSpace = true;
        for (int i = 0; i < text.Length && sb.Length < maxLen; i++)
        {
            char c = text[i];
            if (c is '\r' or '\n' or '\t') c = ' ';
            if (char.IsControl(c)) continue;
            if (c == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else lastSpace = false;
            sb.Append(c);
        }
        while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    /// <summary>Escapes XML special characters for Windows toast templates.</summary>
    public static string EscapeXml(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
    }

    /// <summary>Finds <paramref name="executable"/> in a PATH-style search list; returns null when absent.</summary>
    public static string FindExecutableOnPath(string executable, string pathEnv, Func<string, bool> fileExists, char separator = '\0')
    {
        if (string.IsNullOrEmpty(executable) || string.IsNullOrEmpty(pathEnv) || fileExists == null) return null;
        char sep = separator == '\0' ? Path.PathSeparator : separator;
        foreach (var raw in pathEnv.Split(sep, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = raw.Trim();
            if (dir.Length == 0) continue;
            try
            {
                string candidate = Path.Combine(dir, executable);
                if (fileExists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>Cached lookup of <c>notify-send</c> on Linux PATH; null when absent.</summary>
    public static string ResolveLinuxNotifySend()
    {
        if (Volatile.Read(ref linuxNotifyProbed) == 0)
        {
            linuxNotifyPath = FindExecutableOnPath("notify-send", Environment.GetEnvironmentVariable("PATH"), File.Exists);
            Volatile.Write(ref linuxNotifyProbed, 1);
        }
        return linuxNotifyPath;
    }

    /// <summary>
    /// Builds a safe <see cref="ProcessStartInfo"/> (using <c>ArgumentList</c>, never shell interpolation) for the
    /// current or requested OS, or null when no notification helper is available.
    /// </summary>
    public static ProcessStartInfo BuildNotificationProcess(string title, string body, bool isLinux, bool isWindows, string linuxNotifySendPath = null)
    {
        string safeTitle = SanitizeText(title, MaxDetailLength);
        string safeBody = SanitizeText(body, MaxDetailLength);
        if (safeTitle.Length == 0) safeTitle = AppName;

        if (isLinux)
        {
            string exe = linuxNotifySendPath;
            if (string.IsNullOrEmpty(exe)) return null;
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("--app-name=" + AppName);
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(safeTitle);
            psi.ArgumentList.Add(safeBody);
            return psi;
        }

        if (isWindows)
        {
            string xmlTitle = EscapeXml(safeTitle);
            string xmlBody = EscapeXml(safeBody);
            // Windows PowerShell toast notification; passes text via XML-escaped Base64 payload to avoid quoting issues.
            string script =
                "$xml = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]::New();" +
                "$t = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String($env:MS2_NOTIFY_XML));" +
                "$xml.LoadXml($t);" +
                "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]::CreateToastNotifier('MS2Godot').Show(" +
                "[Windows.UI.Notifications.ToastNotification, Windows.UI.Notifications, ContentType = WindowsRuntime]::New($xml));";
            string toastXml = $"<toast><visual><binding template=\"ToastText02\"><text id=\"1\">{xmlTitle}</text><text id=\"2\">{xmlBody}</text></binding></visual></toast>";
            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.Environment["MS2_NOTIFY_XML"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(toastXml));
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-WindowStyle");
            psi.ArgumentList.Add("Hidden");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(script);
            return psi;
        }

        return null;
    }

    /// <summary>
    /// Fires an OS desktop notification on a background thread pool worker so the main thread is never blocked.
    /// Missing helpers or errors are ignored silently.
    /// </summary>
    public static void DispatchDesktopNotification(string title, string body)
    {
        bool isLinux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        if (!isLinux && !isWindows) return;
        string linuxExe = isLinux ? ResolveLinuxNotifySend() : null;
        if (isLinux && string.IsNullOrEmpty(linuxExe)) return;

        _ = Task.Run(() =>
        {
            try
            {
                var psi = BuildNotificationProcess(title, body, isLinux, isWindows, linuxExe);
                if (psi == null) return;
                using var proc = Process.Start(psi);
                if (proc == null) return;
                if (!proc.WaitForExit(3000))
                {
                    try { proc.Kill(); } catch { }
                }
            }
            catch { }
        });
    }
}
