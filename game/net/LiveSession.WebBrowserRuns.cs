#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's web browser step (MS2_LIVE_COMBAT_STEP=web, with MS2_WEB_PAGES_LOG set so the logging page backend is installed):
/// the game menu's maview entry (0x4e6a) opens the web browser, which asks the server for its news token (NewsNotification
/// request, browser 0); the reply opens browser 0 at the maview home with the token. A second toggle closes it. Then the community
/// pop-up's route (UIWebBrowserPopup 0x4f40) asks for news type 5 and, with the reply, opens browser 5. The browser calls are read
/// back from the pages log. Shots: web_browser.png, web_popup.png.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> WebBrowserStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step != "web") return false;
        if (Ui.WebHost.Pages is { } host) return await WebRendererStep(host, hud, frames, until, shot, check);
        string log = TestHooks.Env(Hook.WEB_PAGES_LOG);
        string[] Lines() => !string.IsNullOrEmpty(log) && System.IO.File.Exists(log) ? System.IO.File.ReadAllLines(log) : Array.Empty<string>();
        bool Logged(string prefix, int from) => Lines().Skip(from).Any(l => l.StartsWith(prefix));
        GD.Print($"live: web: maview home \"{Ms2Godot.Ui.WebBrowser.Service.MaviewUrl}\", api \"{Ms2Godot.Ui.WebBrowser.Service.WebApiUrl}\", "
            + $"pages backend {(Ms2Godot.Ui.WebBrowser.Service.Pages != null ? "on" : "off")}");

        int n0 = Lines().Length;
        hud.WebBrowserMenuScripted();
        await until(() => Logged("open 0 ", n0), 60 * 10);
        await frames(60);
        string[] got = Lines().Skip(n0).ToArray();
        GD.Print("live: web: menu toggle calls: " + string.Join(" | ", got));
        check("the maview menu entry opens the web browser", hud.WebBrowserOpenScripted());
        check("the server's news reply opens browser 0 with a token", got.Any(l => l.StartsWith("open 0 ") && l.Contains("token=yes")));
        shot("web_browser.png");
        int n1 = Lines().Length;
        hud.WebBrowserMenuScripted();
        await frames(60);
        check("a second toggle closes the web browser and browser 0", !hud.WebBrowserOpenScripted() && Logged("close 0", n1));

        int n2 = Lines().Length;
        hud.WebPopupNavigateScripted("maview:/Rank/Main");
        await until(() => Logged("open 5 ", n2), 60 * 10);
        await frames(60);
        got = Lines().Skip(n2).ToArray();
        GD.Print("live: web: pop-up calls: " + string.Join(" | ", got));
        check("the pop-up's news type 5 reply opens browser 5 at the page with a token",
            got.Any(l => l.StartsWith("open 5 ") && l.Contains("/Rank/Main") && l.Contains("token=yes")));
        shot("web_popup.png");
        hud.WebPopupCloseScripted();
        await frames(30);
        return true;
    }

    /// <summary>
    /// The web step with the page renderer installed (webview/ beside the game, or MS2_WEBVIEW_DIR, and CEF in the user folder;
    /// no MS2_WEB_PAGES_LOG): the maview menu entry opens the web browser, whose page the renderer draws into browser 0; the
    /// second toggle closes it and the renderer process ends. With MS2_LIVE_WEB_MEASURE=&lt;frames&gt; it prints the memory
    /// (proportional set size of the game and of the renderer's processes) and the frame times over that many frames with
    /// no browser open, with the web browser open, and after it closed. Shot: web_page.png.
    /// </summary>
    async Task<bool> WebRendererStep(Ms2.Ui.Hud.WebHostPages host, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int.TryParse(TestHooks.Env(Hook.LIVE_WEB_MEASURE), out int measure);
        GD.Print("live: web: page renderer on, maview home \"" + Ms2Godot.Ui.WebBrowser.Service.MaviewUrl + "\"");
        if (measure > 0) await Measure("no browser", measure, frames);
        hud.WebBrowserMenuScripted();
        await until(() => host.PeekFrame(0, out int w, out _) && w > 0, 60 * 20);
        check("the maview menu entry opens the web browser", hud.WebBrowserOpenScripted());
        check("the page renderer draws browser 0's page", host.PeekFrame(0, out int pw, out int ph) && pw > 0);
        GD.Print($"live: web: browser 0 frame {pw}x{ph}");
        await frames(60);
        shot("web_page.png");
        if (measure > 0) await Measure("web browser open", measure, frames);
        hud.WebBrowserMenuScripted();
        await until(() => !host.Running, 60 * 10);
        check("a second toggle closes the web browser and the page renderer ends", !hud.WebBrowserOpenScripted() && !host.Running);
        if (measure > 0) await Measure("closed again", measure, frames);
        return true;
    }

    /// <summary>The frame times over <paramref name="n"/> frames, then the proportional set size of this process and of its
    /// descendants (the page renderer and its Chromium processes), from /proc.</summary>
    static async Task Measure(string label, int n, Func<int, Task> frames)
    {
        ulong last = Time.GetTicksUsec(), start = last, max = 0;
        for (int i = 0; i < n; i++)
        {
            await frames(1);
            ulong now = Time.GetTicksUsec();
            max = Math.Max(max, now - last);
            last = now;
        }
        int self = System.Environment.ProcessId;
        var kids = Descendants(self);
        long renderer = kids.Sum(Pss);
        GD.Print($"live: web: measure {label}: frame ms {(last - start) / 1000.0 / n:F2} max {max / 1000.0:F1} over {n} frames; "
            + $"game PSS {Pss(self) / 1024} MB; renderer PSS {renderer / 1024} MB in {kids.Count} processes");
    }

    static System.Collections.Generic.List<int> Descendants(int root)
    {
        var parent = new System.Collections.Generic.Dictionary<int, int>();
        foreach (string dir in System.IO.Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(System.IO.Path.GetFileName(dir), out int pid)) continue;
            try
            {
                string stat = System.IO.File.ReadAllText(dir + "/stat");
                string[] f = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                parent[pid] = int.Parse(f[1]);
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or FormatException) { }
        }
        var found = new System.Collections.Generic.List<int>();
        var todo = new System.Collections.Generic.Queue<int>();
        todo.Enqueue(root);
        while (todo.Count > 0)
        {
            int p = todo.Dequeue();
            foreach (var (pid, pp) in parent)
                if (pp == p) { found.Add(pid); todo.Enqueue(pid); }
        }
        return found;
    }

    /// <summary>A process's proportional set size in KB (smaps_rollup), 0 when it is gone or not readable.</summary>
    static long Pss(int pid)
    {
        try
        {
            foreach (string line in System.IO.File.ReadLines($"/proc/{pid}/smaps_rollup"))
                if (line.StartsWith("Pss:", StringComparison.Ordinal))
                    return long.Parse(line[4..].Trim().Split(' ')[0]);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or FormatException) { }
        return 0;
    }
}
#endif
