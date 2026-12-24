using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// UIWebBrowser 0x4e6a and UIWebBrowserPopup 0x4f40 (uiupperhuddialog.cpp:2245-2460, uiwebbrowserpopup.cpp): the in-client page
// windows. They open only when a page backend is installed (WebBrowser.Service.Pages); without one every address goes to the
// system browser as before.
public partial class HudScene
{
    WebBrowserDialogController webBrowser;
    MovieDialog webBrowserMovie;
    int webBrowserGameStart = -1;

    WebBrowserPopupController webPopup;
    MovieDialog webPopupMovie;
    int webPopupGameStart = -1;

    bool WebBrowserLoaded => webBrowser != null && webBrowserMovie != null && !webBrowser.IsClosed;
    bool WebPopupLoaded => webPopup != null && webPopupMovie != null && !webPopup.IsClosed;

    WebBrowserDialogController WebBrowserDialog
    {
        get
        {
            webBrowser ??= WireBrowser(new WebBrowserDialogController(), OpenWebBrowser, () => { var m = webBrowserMovie; webBrowserMovie = null; return m; });
            // m_strStored lives for one game start
            int start = Ms2Godot.Flow.Session.GameStarts;
            if (webBrowserGameStart != start) { webBrowserGameStart = start; webBrowser.GameStarted(); }
            return webBrowser;
        }
    }

    WebBrowserPopupController WebPopupDialog
    {
        get
        {
            webPopup ??= WireBrowser(new WebBrowserPopupController(), OpenWebPopup, () => { var m = webPopupMovie; webPopupMovie = null; return m; });
            int start = Ms2Godot.Flow.Session.GameStarts;
            if (webPopupGameStart != start) { webPopupGameStart = start; webPopup.GameStarted(); }
            return webPopup;
        }
    }

    /// <summary>The wiring both UIWebBrowser dialogs share: the process's browser service, the news request, the own pc's state
    /// flag 8 while the page shows, and the movie freed with the hide (the controller stays, with its stored page).</summary>
    T WireBrowser<T>(T c, System.Action open, System.Func<MovieDialog> takeMovie) where T : WebBrowserDialogController
    {
        c.Service = WebBrowser.Service;
        c.FeatureEnabled = hudModel.IsFeatureEnabled;
        c.UiScale = () => MovieDialog.UnitsPerPixel(c, u);
        c.OpenRequested += open;
        // CWebBrowserService::SendNewsNotification(true, browser id)
        c.NewsRequested += (flag, id) => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.NewsNotificationRequest(flag, id));
        // UIWebBrowser::vfunc_84: the own pc holds state flag 8 while the page shows
        c.PlayerBrowsing += on => Player.SetOwnStateFlags(WebBrowserDialogController.BrowsingStateFlag, on);
        c.Unloaded += () =>
        {
            if (takeMovie() is not { } m) return;
            m.Host.Unload();
            m.QueueFree();
        };
        return c;
    }

    /// <summary>UIWebBrowserBase::Navigate(url, once) for 0x4e6a: the window opens (or its browser goes there now).</summary>
    void NavigateInClient(string url) => WebBrowserDialog.Navigate(url, true);

    /// <summary>UICommunityPopup's link (uicommunitypopup.cpp:181): GetWebBrowserPopup(0x4f40)->Navigate(url, 1) with a page
    /// backend, else the system browser.</summary>
    void NavigatePopup(string url)
    {
        if (WebBrowser.Service.Pages != null) WebPopupDialog.Navigate(url, true);
        else WebBrowser.NavigateOutside(url);
    }

    /// <summary>CUIService::ToggleDialog(0x4e6a): game menu entries 14 / 36 "maver", key row 400015 (keytable.cpp:796) and the notice's
    /// maview button (uinoticedialog.cpp:260). With a page backend the window opens or closes; without one the maview home the
    /// server sent opens in the system browser.</summary>
    void ToggleWebBrowser()
    {
        if (WebBrowser.Service.Pages == null)
        {
            if (WebBrowser.Service.MaviewUrl.Length > 0) WebBrowser.OpenExternal(WebBrowser.Service.MaviewUrl);
            else GD.Print("web: no maview address from the server");
            return;
        }
        if (WebBrowserLoaded) webBrowser.Close();
        else OpenWebBrowser();
    }

    /// <summary>CUIService::ShowDialog(0x4e6a): the movie loads; its OnLoadComplete asks for the news token or opens the
    /// pending page.</summary>
    void OpenWebBrowser()
    {
        if (WebBrowserLoaded) return;
        webBrowserMovie = LoadBrowserMovie(WebBrowserDialog, webBrowserMovie);
    }

    /// <summary>CUIService::ShowDialog(0x4f40), as <see cref="OpenWebBrowser"/>.</summary>
    void OpenWebPopup()
    {
        if (WebPopupLoaded) return;
        webPopupMovie = LoadBrowserMovie(WebPopupDialog, webPopupMovie);
    }

    internal void WebBrowserMenuScripted() => GameMenuToggle(WebBrowserDialogController.UiId);
    internal bool WebBrowserOpenScripted() => WebBrowserLoaded;
    internal void WebPopupNavigateScripted(string url) => NavigatePopup(url);
    internal void WebPopupCloseScripted() { if (WebPopupLoaded) webPopup.Close(); }

    MovieDialog LoadBrowserMovie(WebBrowserDialogController c, MovieDialog old)
    {
        if (old != null)
        {
            old.Host.Unload();
            old.QueueFree();
        }
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        if (WebHost.Pages != null) WebHostNode.Attach(m, c.Browser);
        uiRoot.AddChild(m);
        return m;
    }

    /// <summary>The page renderer turned itself off: the page windows close (their pages went to the system browser).</summary>
    void CloseWebWindows()
    {
        if (WebBrowserLoaded) webBrowser.Close();
        if (WebPopupLoaded) webPopup.Close();
    }
}
