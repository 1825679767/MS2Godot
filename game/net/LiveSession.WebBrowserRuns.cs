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
}
#endif
