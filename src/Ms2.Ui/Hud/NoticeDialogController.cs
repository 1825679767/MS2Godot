using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UINoticeDialog (ms2/client/ms2/uinoticedialog.cpp; UI id 0x4ee9), the C++ side of uinoticedialog: the notice banner
/// tab on the left edge. The client opens it with the field's HUD when the NoticeDialogUrl constant is set
/// (CUIService, uiservice.cpp:742). Its page is a web browser page drawn into m_renderTarget (UIWebBrowserBase): the browser
/// calls go to the browser manager (<see cref="Service"/>), whose page backend draws it into the render target image the
/// dialog's loader shows (vfunc_85); without one no page shows.
/// </summary>
public sealed class NoticeDialogController : UiController
{
    /// <summary>The ctor (@0x1410084b0) and UIWebBrowserBase's (uiupperhuddialog.cpp:2245) have no SetTweenEnabled: m_c4 stays
    /// 0, no open / close tween.</summary>
    protected override bool TweenEnabled => false;

    public override string Movie => "uinoticedialog";

    /// <summary>UINoticeDialog's ctor sets the flag 0 (uinoticedialog.cpp:86): vfunc_56, an always-on one.</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4ee9, when the notice URL is set).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => ctx.HasNoticeDialogUrl;
    protected override string EntityMethod => "alignment";        // GameEntity's; the dialog is the movie's only GameEntity
    public override string TypeName => "NoticeDialog";            // GetTypeName (:96)
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uinoticedialog.cpp:85)

    object mainWindow, showButton, maviewButton, hitArea;
    uint hideAt;                                                  // m_nHideAt (+0x1f8): tick (ms) to hide at, 0 = none

    /// <summary>UIWebBrowserBase m_bVisible, set by vfunc_84 (uiupperhuddialog.cpp:2271), which shows the browser page.</summary>
    public bool BrowserVisible { get; private set; }

    /// <summary>m_nBrowserId (uinoticedialog.cpp): the browser id the dialog's page has in the browser service.</summary>
    public const int BrowserId = NewsNotificationRouter.Notice;

    /// <summary>TSingleton&lt;CWebBrowserService&gt;.</summary>
    public WebBrowserService Service = new();

    object renderTarget;
    object image;                                                 // m_spImage: the ASLoader of the page image in m_renderTarget

    /// <summary>The NoticeDialogUrl constant NavigateToNoticeUrl reads (:271); empty means no navigation.</summary>
    public string NoticeUrl = "";

    /// <summary>CWebBrowserService::ExpandUrlPrefix (<see cref="WebBrowserService.ExpandUrlPrefix"/>); the address as given without one.</summary>
    public Func<string, string> ExpandUrlPrefix = url => url;

    /// <summary>m_strUrl, the address NavigateToNoticeUrl expands (ExpandUrlPrefix, uinoticedialog.cpp:283).</summary>
    public string PendingUrl { get; private set; } = "";

    /// <summary>The address vfunc_89 last opened in the browser (m_strUrl, or the maview home when empty); null before the first.</summary>
    public string Url { get; private set; }

    /// <summary>The news reply's token vfunc_89 last opened the page with; null before the first.</summary>
    public string Token { get; private set; }

    /// <summary>CWebBrowserService::SendNewsNotification(flag, id) from NavigateToNoticeUrl (:278): flag 1, the browser id.</summary>
    public event Action<bool, int> NewsRequested;

    /// <summary>UIWebBrowserBase::vfunc_89 (@0x14135f660), the news reply (scenestategame.cpp:3822, type 2) with its token:
    /// OpenBrowser with m_strUrl (the maview home when empty), the token and window type 0 (vfunc_88); m_strUrl cleared; the
    /// browser sized to m_renderTarget (vfunc_87 @0x1410093f0, GetWidthCeil / GetHeightCeil); the visibility applied again.</summary>
    public void OpenUrl(string token)
    {
        Url = PendingUrl.Length > 0 ? PendingUrl : Service.MaviewUrl;
        Token = token ?? "";
        Service.OpenBrowser(BrowserId, PendingUrl.Length > 0 ? PendingUrl : null, Token, 0);
        PendingUrl = "";
        LoadRenderTarget();
        if (Host?.Entity != null && renderTarget != null)
            Service.ResizeBrowser(BrowserId, (int)Math.Ceiling(Rt.ToNumber(Host.Get(renderTarget, "width"))),
                (int)Math.Ceiling(Rt.ToNumber(Host.Get(renderTarget, "height"))));
        ShowBrowser(BrowserVisible);
    }

    /// <summary>NavigateToNoticeUrl (@0x141009870): with a NoticeDialogUrl set, it becomes m_strUrl and the news request goes out.</summary>
    void NavigateToNoticeUrl()
    {
        if (string.IsNullOrEmpty(NoticeUrl)) return;
        PendingUrl = ExpandUrlPrefix(NoticeUrl) ?? "";
        NewsRequested?.Invoke(true, BrowserId);
    }

    /// <summary>OnMaviewButtonClick (@0x1410097a0): CUIService::ToggleDialog(0x4e6a), the in-game web browser.</summary>
    public event Action ToggleWebBrowser;

    /// <summary>vfunc_43 (:146): ASDisplayObject::vfunc_2(3, 0, 0), left edge, vertically centred.</summary>
    public override void Layout(double stageW, double stageH) => Host.Align(Host.Entity, 3, 0, 0);

    /// <summary>
    /// OnLoadComplete (:107): UIDialog's, then gotoAndStop("hideComplete") (ASDisplayObject vfunc_15), the children bound
    /// with the show and maview buttons' click handlers (ASButton::AddClickHandler, "buttonClick") and the hit area made
    /// focusable with focusIn / focusOut listeners, unfocused, and the browser shown by its focus; a pending hide time
    /// shows the notice.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Host.Invoke(Host.Entity, "gotoAndStop", "hideComplete");
        image = null;                                             // a new movie: vfunc_26 dropped the old one's image (:137)
        mainWindow = Host.Child("m_mainWindow");
        if (mainWindow != null)
        {
            showButton = Host.Child("m_showButton", mainWindow);
            if (showButton != null) Host.Invoke(showButton, "addEventListener", "buttonClick", Handler(ToggleShowHide), false, 0, false);
            maviewButton = Host.Child("m_maviewButton", mainWindow);
            if (maviewButton != null) Host.Invoke(maviewButton, "addEventListener", "buttonClick", Handler(() => ToggleWebBrowser?.Invoke()), false, 0, false);
            hitArea = Host.Child("m_hitArea", mainWindow);
            renderTarget = Host.Child("m_renderTarget", mainWindow);
        }
        if (hitArea != null)
        {
            Host.Set(hitArea, "focusable", true);                                                      // ASUIComponent::SetFocusable
            Host.Invoke(hitArea, "addEventListener", "focusIn", Handler(() => ShowBrowser(true)), false, 0, false);
            Host.Invoke(hitArea, "addEventListener", "focusOut", Handler(() => ShowBrowser(false)), false, 0, false);
            Host.Set(hitArea, "focused", 0);                                                           // ASUIComponent::SetFocused(0)
            ShowBrowser(Rt.ToNumber(Host.Get(hitArea, "focused")) != 0);
        }
        if (hideAt != 0) Show();
    }

    static Func<object[], object> Handler(Action a) => _ => { a(); return null; };

    /// <summary>vfunc_85 (@0x141008fa0): the old page image unloaded, a new ASLoader loading
    /// "img://&lt;manager key&gt;:webBrowser/&lt;w&gt;/&lt;h&gt;" (m_renderTarget's GetWidthCeil / GetHeightCeil) added to
    /// m_renderTarget, and the page's keyboard turned off (SetBrowserKeyboard(m_nBrowserId, 0)): the notice takes no keys.</summary>
    void LoadRenderTarget()
    {
        if (Host?.Entity == null || renderTarget == null) return;
        UnloadRenderTarget();
        if (Host.RT.GetClass("flash.display.Loader") is { } loaderClass && Host.RT.GetClass("flash.net.URLRequest") is { } req)
        {
            int w = (int)Math.Ceiling(Rt.ToNumber(Host.Get(renderTarget, "width")));
            int h = (int)Math.Ceiling(Rt.ToNumber(Host.Get(renderTarget, "height")));
            object loader = null, r = null;
            Host.RT.Guard("create the notice page loader", () =>
            {
                loader = Host.RT.Construct(loaderClass, Array.Empty<object>());
                r = Host.RT.Construct(req, new object[] { $"img://{Host.Id}:webBrowser/{w}/{h}" });
            });
            if (loader != null && r != null)
            {
                Host.Invoke(loader, "load", r);
                Host.Invoke(renderTarget, "addChild", loader);
                image = loader;
            }
        }
        Service.SetBrowserKeyboard(BrowserId, false);
    }

    /// <summary>vfunc_86 (@0x1410092a0): the page image's loader unloadAndStop(true) and taken off m_renderTarget.</summary>
    void UnloadRenderTarget()
    {
        if (image == null) return;
        Host.Invoke(image, "unloadAndStop", true);
        if (renderTarget != null) Host.Invoke(renderTarget, "removeChild", image);
        image = null;
    }

    /// <summary>UIWebBrowserBase::vfunc_84 (@0x14135ed30): m_bVisible, then CWebBrowserService::ShowBrowser.</summary>
    void ShowBrowser(bool visible)
    {
        BrowserVisible = visible;
        Service.ShowBrowser(BrowserId, visible);
    }

    /// <summary>UIWebBrowserBase::CloseBrowser (@0x14135f7f0): vfunc_84(false) and the browser closed.</summary>
    void CloseBrowser()
    {
        ShowBrowser(false);
        Service.CloseBrowser(BrowserId);
    }

    /// <summary>UIWebBrowserBase::vfunc_67 (@0x14135f080): UIDialog's close, then CloseBrowser.</summary>
    public override void Close()
    {
        base.Close();
        CloseBrowser();
    }

    /// <summary>
    /// OnNoticeDialog (:224), the NoticeDialog packet: flag 0 on an open dialog sets the hide time
    /// (NoticeDialogOpenSeconds, added to the millisecond tick) and shows the notice.
    /// </summary>
    public void OnNoticeDialog(int flag, uint nowMs, uint openTicks)
    {
        if (flag != 0 || IsClosed) return;
        hideAt = nowMs + openTicks;          // SetHideAt @0x141009950
        Show();
    }

    /// <summary>vfunc_72 (:154), each frame: past the hide time the notice hides.</summary>
    public void Update(uint nowMs)
    {
        if (Host?.Entity == null) return;
        if (hideAt != 0 && nowMs > hideAt) Hide();
    }

    /// <summary>ToggleShowHide (@0x1410097d0): "show" as the current label hides, anything else shows.</summary>
    public void ToggleShowHide()
    {
        if (Host.Entity == null) return;
        if (Rt.ToString(Host.Get(Host.Entity, "currentLabel")) == "show") Hide();
        else Show();
    }

    /// <summary>
    /// Show (@0x141009980): NavigateToNoticeUrl, gotoAndPlay("show"), the show button selected,
    /// the browser shown; SetTopMostLayer has one movie per window here.
    /// </summary>
    void Show()
    {
        if (Host.Entity == null) return;
        NavigateToNoticeUrl();
        Host.Invoke(Host.Entity, "gotoAndPlay", "show");
        Host.Set(showButton, "selected", true);                    // ASButton::SetSelected
        ShowBrowser(true);
    }

    /// <summary>Hide (@0x141009a60): the browser hidden, gotoAndPlay("hide"), the show button unselected, the browser closed,
    /// no hide time.</summary>
    void Hide()
    {
        if (Host.Entity == null) return;
        ShowBrowser(false);
        Host.Invoke(Host.Entity, "gotoAndPlay", "hide");
        Host.Set(showButton, "selected", false);
        CloseBrowser();
        hideAt = 0;
    }
}
