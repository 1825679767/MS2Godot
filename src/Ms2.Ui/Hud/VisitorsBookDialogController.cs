using Ms2.Avm2;
using Ms2.Net;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIVisitorsBookDialog (dialog 0x4ed9, vfunc_48 @0x14135bc10; uiupperhuddialog.cpp:1223-1313), the home's visitors book. The home
/// info dialog's OnVisitorsBook button toggles it. Its page is a web browser page (UIWebBrowserBase(1)) drawn into m_renderTarget,
/// which is not ported: the dialog keeps the address the client hands the browser and the news request it sends.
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

    /// <summary>The address vfunc_89 last opened in the browser; null before the first.</summary>
    public string Url { get; private set; }

    /// <summary>CWebBrowserService::SendNewsNotification(true, m_nBrowserId) from OnLoadComplete.</summary>
    public event Action<bool, int> NewsRequested;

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
        Host.Invoke(e, "setHomeOwnerName", map?.Name ?? "");
        BrowserVisible = true;                                          // vfunc_84(true)
        PendingUrl = ExpandUrlPrefix(string.Format(VisitorBookUrl, (ulong)(map?.Owner ?? 0))) ?? "";
    }

    /// <summary>UIWebBrowserBase::vfunc_89 (uiupperhuddialog.cpp:2438), the news reply (scenestategame.cpp:3816, type 1): the page
    /// is opened at the address and m_strUrl is cleared.</summary>
    public void OpenUrl(string url)
    {
        Url = url;
        PendingUrl = "";
    }
}
