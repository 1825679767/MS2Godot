using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// UIWebBrowser 0x4e6a (uiupperhuddialog.cpp:2245-2460): the in-client page window. It opens only when a page backend is
// installed (WebBrowser.Service.Pages); without one every address goes to the system browser as before.
public partial class HudScene
{
    WebBrowserDialogController webBrowser;
    MovieDialog webBrowserMovie;
    int webBrowserGameStart = -1;

    bool WebBrowserLoaded => webBrowser != null && webBrowserMovie != null && !webBrowser.IsClosed;

    WebBrowserDialogController WebBrowserDialog
    {
        get
        {
            if (webBrowser == null)
            {
                var c = webBrowser = new WebBrowserDialogController
                {
                    Service = WebBrowser.Service,
                    FeatureEnabled = hudModel.IsFeatureEnabled,
                    UiScale = () => u > 0 ? 1f / u : 1f,
                };
                c.OpenRequested += OpenWebBrowser;
                // CWebBrowserService::SendNewsNotification(true, browser id)
                c.NewsRequested += (flag, id) => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.NewsNotificationRequest(flag, id));
                // UIWebBrowser::Show: the own pc holds state flag 8 while the page shows
                c.PlayerBrowsing += on => Player.SetOwnStateFlags(WebBrowserDialogController.BrowsingStateFlag, on);
                // the controller stays (its stored page); each open's movie goes with the hide
                c.Unloaded += () =>
                {
                    if (webBrowserMovie is not { } m) return;
                    webBrowserMovie = null;
                    m.Host.Unload();
                    m.QueueFree();
                };
            }
            // m_strStored lives for one game start
            int start = Ms2Godot.Flow.Session.GameStarts;
            if (webBrowserGameStart != start) { webBrowserGameStart = start; webBrowser.GameStarted(); }
            return webBrowser;
        }
    }

    /// <summary>UIWebBrowserBase::Navigate(url, once) for 0x4e6a: the window opens (or its browser goes there now).</summary>
    void NavigateInClient(string url) => WebBrowserDialog.Navigate(url, true);

    /// <summary>CUIService::ShowDialog(0x4e6a): the movie loads; its OnLoadComplete asks for the news token or opens the
    /// pending page.</summary>
    void OpenWebBrowser()
    {
        if (WebBrowserLoaded) return;
        var c = WebBrowserDialog;
        if (webBrowserMovie != null)
        {
            webBrowserMovie.Host.Unload();
            webBrowserMovie.QueueFree();
            webBrowserMovie = null;
        }
        webBrowserMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(webBrowserMovie);
    }
}
