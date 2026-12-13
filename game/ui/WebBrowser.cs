using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>UIWebBrowserBase 0x4e6a Navigate(url, true) for this client: the address opens in the system browser (see <see cref="WebPage"/>).</summary>
public static class WebBrowser
{
    /// <summary>TSingleton&lt;CWebBrowserService&gt;: the maview and web api addresses the server entry sets, and the prefixes they
    /// expand. One for the process, as in the client.</summary>
    public static WebBrowserService Service { get; } = new() { Region = () => GameOptions.RegionIndex };

    /// <summary>UIWebBrowserBase::Navigate (@0x14135ec00): the address's prefix is expanded (ExpandUrlPrefix), then the page opens.</summary>
    public static void Navigate(string url)
    {
        string target = WebPage.Target(Service.ExpandUrlPrefix(url));
        if (target == null) { GD.Print($"web: nothing to open for \"{url}\""); return; }
        GD.Print($"web: {target}");
        Open(target);
    }

    /// <summary>UIObject::vfunc_45 "externalWeb" (uiobject.cpp:128) -> FUN_1418fe1c0 (uicommon.cpp:705): the external browser
    /// opens the address as given (no prefix is expanded there; callers that want one expand first). Only http and https
    /// addresses go out (<see cref="WebPage.Target"/>).</summary>
    public static void OpenExternal(string url)
    {
        string target = WebPage.Target(url);
        if (target == null) { GD.Print($"web: nothing to open for \"{url}\""); return; }
        GD.Print($"web: {target}");
        Open(target);
    }

    /// <summary>The system browser opens <paramref name="target"/>; with the environment variable MS2_SHELL_OPEN_LOG set to a
    /// file, the address is appended to that file instead and no browser starts (for a check on a display nobody watches).</summary>
    static void Open(string target)
    {
        string log = TestHooks.Env(Hook.SHELL_OPEN_LOG);
        if (!string.IsNullOrEmpty(log)) { System.IO.File.AppendAllText(log, target + "\n"); return; }
        OS.ShellOpen(target);
    }
}
