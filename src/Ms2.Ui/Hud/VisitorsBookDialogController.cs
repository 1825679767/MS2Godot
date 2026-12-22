using Ms2.Avm2;
using Ms2.Net;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIVisitorsBookDialog (dialog 0x4ed9, vfunc_48 @0x14135bc10; uiupperhuddialog.cpp:1223-1313), the home's visitors book. The home
/// info dialog's OnVisitorsBook button toggles it. Its page is a web browser page (UIWebBrowserBase(1)) drawn into m_renderTarget:
/// the browser calls go to the browser manager (<see cref="Service"/>), whose page backend draws it; without one no page shows.
/// </summary>
public sealed class VisitorsBookDialogController : UiController
{
    /// <summary>vfunc_48 (@0x14135bc10).</summary>
    public const int UiId = HomeInfoDialogController.VisitorsBookUiId;

    /// <summary>UIWebBrowserBase's ctor (uiupperhuddialog.cpp:2245) has no SetTweenEnabled: no open / close tween.</summary>
    protected override bool TweenEnabled => false;
    public override string Movie => "uivisitorsbookdialog";
    protected override string EntityMethod => "setHomeOwnerName";      // VisitorsBookDialog's own method
    public override string TypeName => "VisitorsBookDialog";          // GetTypeName (@0x14135b5c0)
    public override bool KeysWhileTextFocused => true;                // FUN_1422dc3b0(1) in the ctor (:1226)

    /// <summary>m_nBrowserId: UIWebBrowserBase(1), the browser id NewsNotificationRouter.VisitorsBook routes back here.</summary>
    public const int BrowserId = NewsNotificationRouter.VisitorsBook;

    /// <summary>TSingleton&lt;CWebBrowserService&gt;.</summary>
    public WebBrowserService Service = new();

    /// <summary>CUIService::GetUIScale.</summary>
    public Func<float> UiScale = () => 1f;

    /// <summary>vfunc_87 (@0x14135b920): the page size the browser takes, 0x230 x 700.</summary>
    public const int PageWidth = 0x230, PageHeight = 700;

    /// <summary>The VisitorBookURL constant (Define "maview:/Guestbook?s={0}", unit_1402ab440_constantsblocks.cpp:1071).</summary>
    public string VisitorBookUrl = "maview:/Guestbook?s={0}";

    /// <summary>The CubeMapInformationService: the home's name (FUN_1410c31d0, s1c8) and owner (FUN_1410c3180, f1c0); null for none.</summary>
    public Func<CubeMapInfo> CubeMap = () => null;

    /// <summary>UIWebBrowserBase m_bVisible (vfunc_84, uiupperhuddialog.cpp:2271).</summary>
    public bool BrowserVisible { get; private set; }

    /// <summary>CWebBrowserService::ExpandUrlPrefix (<see cref="WebBrowserService.ExpandUrlPrefix"/>); the address as given without one.</summary>
    public Func<string, string> ExpandUrlPrefix = url => url;

    /// <summary>m_strUrl, the address OnLoadComplete formats and expands (ExpandUrlPrefix, uiupperhuddialog.cpp:1264).</summary>
    public string PendingUrl { get; private set; } = "";

    /// <summary>The address vfunc_89 last opened in the browser (m_strUrl, or the maview home when empty); null before the first.</summary>
    public string Url { get; private set; }

    /// <summary>The news reply's token vfunc_89 last opened the page with; null before the first.</summary>
    public string Token { get; private set; }

    /// <summary>CWebBrowserService::SendNewsNotification(true, m_nBrowserId) from OnLoadComplete.</summary>
    public event Action<bool, int> NewsRequested;

    /// <summary>Streamer mode switched: the home's owner again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "setHomeOwnerName", ShownName(CubeMap()?.Name));
    }

    /// <summary>
    /// OnLoadComplete (@0x14135b610): UIDialog's, the browser size (not ported), the news request, the position floored,
    /// setHomeOwnerName with the home's name, the browser shown and m_strUrl from VisitorBookURL with the owner's account id.
    /// Feature 0x5c is read with an empty body (no branch in the exe).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        NewsRequested?.Invoke(true, BrowserId);
        var e = Host.Entity;
        Host.Set(e, "x", Math.Floor(Rt.ToNumber(Host.Get(e, "x"))));
        Host.Set(e, "y", Math.Floor(Rt.ToNumber(Host.Get(e, "y"))));
        var map = CubeMap();
        Host.Invoke(e, "setHomeOwnerName", ShownName(map?.Name));
        ShowBrowser(true);                                              // vfunc_84(true)
        PendingUrl = ExpandUrlPrefix(string.Format(VisitorBookUrl, (ulong)(map?.Owner ?? 0))) ?? "";
    }

    /// <summary>UIWebBrowserBase::vfunc_89 (@0x14135f660), the news reply (scenestategame.cpp:3816, type 1) with its token:
    /// OpenBrowser with m_strUrl (the maview home when empty), the token and window type 0 (vfunc_88); m_strUrl cleared;
    /// loadRenderTarget (vfunc_85); the browser sized to <see cref="PageWidth"/> x <see cref="PageHeight"/>; the visibility applied
    /// again.</summary>
    public void OpenUrl(string token)
    {
        Url = PendingUrl.Length > 0 ? PendingUrl : Service.MaviewUrl;
        Token = token ?? "";
        Service.OpenBrowser(BrowserId, PendingUrl.Length > 0 ? PendingUrl : null, Token, 0);
        PendingUrl = "";
        if (Host?.Entity is { } e)
        {
            Host.Invoke(e, "loadRenderTarget");
            Service.ResizeBrowser(BrowserId, PageWidth, PageHeight);
        }
        ShowBrowser(BrowserVisible);
    }

    /// <summary>UIWebBrowserBase::vfunc_84 (@0x14135ed30): m_bVisible, then CWebBrowserService::ShowBrowser.</summary>
    void ShowBrowser(bool visible)
    {
        BrowserVisible = visible;
        Service.ShowBrowser(BrowserId, visible);
    }

    /// <summary>vfunc_28 (@0x14135b8d0 -> UIWebBrowserBase @0x14135f1e0): onResize(w, h) sizes the browser to the mask over the UI
    /// scale; onFocusIn / onFocusOut show and hide it.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onResize", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length >= 2)
            {
                float scale = UiScale();
                Service.ResizeBrowser(BrowserId, (int)Math.Floor((float)Rt.ToNumber(args[0]) / scale),
                    (int)Math.Floor((float)Rt.ToNumber(args[1]) / scale));
            }
            return true;
        }
        if (string.Equals(name, "onFocusIn", StringComparison.OrdinalIgnoreCase)) { ShowBrowser(true); return true; }
        if (string.Equals(name, "onFocusOut", StringComparison.OrdinalIgnoreCase)) { ShowBrowser(false); return true; }
        return base.OnCallback(name, args);
    }

    /// <summary>UIWebBrowserBase::vfunc_67 (@0x14135f080): UIDialog's close, then CloseBrowser (@0x14135f7f0): vfunc_84(false)
    /// and the browser closed.</summary>
    public override void Close()
    {
        base.Close();
        ShowBrowser(false);
        Service.CloseBrowser(BrowserId);
    }
}
