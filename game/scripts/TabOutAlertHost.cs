using System;
using System.IO;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Godot host for tab-out alerts (<see cref="TabOutAlerts"/>). Tracks application/window focus and minimized state,
/// calls <see cref="DisplayServer.WindowRequestAttention"/> on the main thread when flash is enabled, and dispatches
/// OS desktop notifications off the main thread when enabled. Never alerts while focused and not minimized.
/// </summary>
public static class TabOutAlertHost
{
    static bool appFocused = true;

    /// <summary>Last alert decision raised (for in-process checks).</summary>
    public static TabOutAlertDecision LastDecision { get; private set; } = TabOutAlertDecision.None;

    /// <summary>Raised after an alert decision is dispatched (even if logged via test hook).</summary>
    public static event Action<TabOutAlertEvent, TabOutAlertDecision> AlertDispatched;

    /// <summary>Updated from <see cref="Node.NotificationApplicationFocusIn"/> / <see cref="Node.NotificationApplicationFocusOut"/>
    /// and WM window focus notifications.</summary>
    public static void SetFocused(bool focused) => appFocused = focused;

    /// <summary>Whether the main window is currently focused (false if simulated unfocused by <see cref="Hook.ALERT_SIM_UNFOCUSED"/>).</summary>
    public static bool IsWindowFocused()
    {
        if (TestHooks.Env(Hook.ALERT_SIM_UNFOCUSED) is "1" or "true" or "TRUE") return false;
        try
        {
            if (!DisplayServer.WindowIsFocused()) return false;
        }
        catch { }
        return appFocused;
    }

    /// <summary>Whether the main window is currently minimized.</summary>
    public static bool IsWindowMinimized()
    {
        try
        {
            return DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Evaluates and dispatches a tab-out alert for <paramref name="ev"/>. Must be called from an existing UI prompt
    /// handler on the main thread; returns the decision made (or <see cref="TabOutAlertDecision.None"/> when suppressed).
    /// </summary>
    public static TabOutAlertDecision Notify(TabOutAlertEvent ev, string detail = null)
    {
        string safeDetail = StreamerMode.AlertDetail(detail, Settings.StreamerMode);
        var decision = TabOutAlerts.Decide(ev, IsWindowFocused(), IsWindowMinimized(), Settings.TabOutAlertConfig(), safeDetail);
        LastDecision = decision;
        if (!decision.Any) return decision;

        string logFile = TestHooks.Env(Hook.ALERT_LOG);
        if (decision.Flash)
        {
            try { DisplayServer.WindowRequestAttention(); }
            catch (Exception ex) { GD.PushWarning("tab-out alert flash: " + ex.Message); }
            if (!string.IsNullOrEmpty(logFile)) AppendLog(logFile, $"FLASH {ev} | {decision.Title} | {decision.Body}");
        }
        if (decision.DesktopNotify)
        {
            if (!string.IsNullOrEmpty(logFile))
                AppendLog(logFile, $"NOTIFY {ev} | {decision.Title} | {decision.Body}");
            else
                TabOutAlerts.DispatchDesktopNotification(decision.Title, decision.Body);
        }
        AlertDispatched?.Invoke(ev, decision);
        return decision;
    }

    static void AppendLog(string path, string line)
    {
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(path, line + "\n");
        }
        catch (Exception ex) { GD.PushWarning("tab-out alert log: " + ex.Message); }
    }
}
