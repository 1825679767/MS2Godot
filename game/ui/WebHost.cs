using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The in-client page renderer (CWebBrowserService's offscreen browsers): the optional page renderer process (engine/webhost)
/// over the Chromium Embedded Framework a player installs with webview/setup-webview.sh. It is installed only on Linux, with
/// the renderer shipped beside the game (webview/) and the CEF build it was made for installed in the user folder
/// (cef/&lt;version&gt;); otherwise nothing is installed and every page opens in the system browser, as before.
/// </summary>
public static class WebHost
{
    const string HostName = "ms2-webhost";
    const string PinName = "cef-pin.txt";

    /// <summary>The backend, while installed.</summary>
    public static WebHostPages Pages { get; private set; }
    /// <summary>The backend turned itself off: the in-client page windows have nothing to show any more.</summary>
    public static Action Off;

    /// <summary>The page renderer installed when it can run here (see the class summary); the returned node polls it and
    /// draws its pages (to be added to the tree by the caller), null when nothing was installed.</summary>
    public static Node Install()
    {
        if (Pages != null || WebBrowser.Service.Pages != null || OS.GetName() != "Linux") return null;
        string shipped = TestHooks.Env(Hook.WEBVIEW_DIR);
        if (string.IsNullOrEmpty(shipped)) shipped = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "webview");
        string version = PinnedVersion(Path.Combine(shipped, PinName));
        string host = Path.Combine(shipped, HostName);
        if (version == null || !File.Exists(host)) return null;
        string user = ProjectSettings.GlobalizePath("user://");
        string cef = Path.Combine(user, "cef", version);
        if (!File.Exists(Path.Combine(cef, "libcef.so"))) return null;   // not set up: the system browser, without a word
        string run = Path.Combine(cef, HostName);
        try { CopyIfDifferent(host, run); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.Print("web: in-client pages off, the page renderer could not be put in place (" + e.Message + ")");
            return null;
        }
        string frames = System.Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrEmpty(frames) || !Directory.Exists(frames)) frames = user;
        string prefix = Path.Combine(frames, "ms2godot-web-" + System.Environment.ProcessId + "-");
        string cache = Path.Combine(user, "cef", "cache");
        string log = Path.Combine(user, "logs", "webview.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log));
        var pages = new WebHostPages(WebBrowser.Service, () => ProcessLink.Start(run, cef, cache, log), id => prefix + id + ".frame")
        {
            Login = Login,
            OpenExternal = WebBrowser.OpenExternal,
            Log = GD.Print,
        };
        pages.Unavailable += open =>
        {
            WebBrowser.Service.Pages = null;
            Pages = null;
            Off?.Invoke();
            foreach (var (_, url) in open) WebBrowser.OpenExternal(url);
        };
        Pages = pages;
        WebBrowser.Service.Pages = pages;
        GD.Print("web: in-client pages through the page renderer (CEF " + version + ")");
        return new WebHostNode(pages);
    }

    /// <summary>The "version" line of the pin file shipped beside the renderer: the CEF build it was made for.</summary>
    static string PinnedVersion(string pin)
    {
        if (!File.Exists(pin)) return null;
        foreach (string line in File.ReadLines(pin))
            if (line.StartsWith("version ", StringComparison.Ordinal))
            {
                string v = line[8..].Trim();
                return v.Length > 0 && v.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !v.Contains("..") ? v : null;
            }
        return null;
    }

    /// <summary>The renderer runs from the CEF folder (it finds its resources and ICU data next to itself); the shipped one is
    /// copied there when the two differ.</summary>
    static void CopyIfDifferent(string from, string to)
    {
        var a = new FileInfo(from);
        var b = new FileInfo(to);
        if (b.Exists && a.Length == b.Length && File.ReadAllBytes(from).AsSpan().SequenceEqual(File.ReadAllBytes(to))) return;
        string tmp = to + ".new";
        File.Copy(from, tmp, true);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.Move(tmp, to, true);
    }

    /// <summary>SetLoginInfo's player: the own pc's name, job group and level and its guild; none outside a game.</summary>
    static WebLogin Login()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.Me.User is not { } me) return WebLogin.None with { AccountId = live?.OwnAccountId ?? 0 };
        var g = live.Guilds;
        return new WebLogin(live.OwnAccountId, live.CharacterId, me.Name ?? "", me.JobCode, me.Level,
            g?.GuildId ?? 0, g?.GuildName ?? "");
    }

    /// <summary>One run of the renderer process: its standard input takes the commands, its standard output's lines are the
    /// events (read on a pool thread into a queue the game thread drains), its standard error is drained and dropped (CEF
    /// logs to the log file).</summary>
    sealed class ProcessLink : IWebHostLink
    {
        readonly Process process;
        readonly ConcurrentQueue<string> lines = new();
        volatile bool ended;

        ProcessLink(Process p) { process = p; }

        public static ProcessLink Start(string exe, string cefDir, string cache, string log)
        {
            // one run per log file: the last run's is kept as webview.old.log, so the logs never grow past two runs
            try { File.Move(log, Path.ChangeExtension(log, ".old.log"), true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            var info = new ProcessStartInfo(exe)
            {
                WorkingDirectory = cefDir,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.ArgumentList.Add("--cef-dir=" + cefDir);
            info.ArgumentList.Add("--cache-dir=" + cache);
            info.ArgumentList.Add("--log-file=" + log);
            info.Environment["LD_LIBRARY_PATH"] = cefDir;
            var p = new Process { StartInfo = info };
            var link = new ProcessLink(p);
            p.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) link.ended = true;
                else link.lines.Enqueue(e.Data);
            };
            p.ErrorDataReceived += (_, _) => { };
            if (!p.Start()) return null;
            p.StandardInput.AutoFlush = true;
            p.StandardInput.NewLine = "\n";
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return link;
        }

        public void Send(string line)
        {
            if (ended) return;
            try { process.StandardInput.WriteLine(line); }
            catch (IOException) { }   // the renderer ended; its end comes through Exited
        }

        public bool TryReceive(out string line) => lines.TryDequeue(out line);

        /// <summary>Its output closed, so every line it wrote is queued.</summary>
        public bool Exited => ended;

        /// <summary>The renderer is given a moment to finish a quit, then stopped.</summary>
        public void Dispose()
        {
            try
            {
                if (!process.WaitForExit(ended ? 2000 : 1500)) process.Kill(true);
            }
            catch (InvalidOperationException) { }
            process.Dispose();
        }
    }
}
