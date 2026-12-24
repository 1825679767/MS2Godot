using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWebBrowser (dialog 0x4e6a, uiwebbrowser.cpp; UIWebBrowserBase(0), uiupperhuddialog.cpp:2245-2460): the in-game browser window,
/// with home / back / forward / refresh buttons and a min / max size toggle. The page itself is the browser manager's
/// (<see cref="WebBrowserService.Pages"/>); without one no page draws here, and the host keeps the system browser route instead of
/// opening this dialog.
/// NavigateToGuide (@0x141b50490, a web guide button's click) is <see cref="UiController.BindWebGuideButton"/>'s: the guide row's page
/// goes through <see cref="UiModel.OpenWebPage"/> into this dialog. STILL-OPEN: the "dialog_open" / "dialog_close" logs
/// (CBigDataLogSystem::SendLog "webbrowser") are not sent; the mouse and key forward of vfunc_74 and the page texture of vfunc_25
/// belong to the page backend.
/// </summary>
public class WebBrowserDialogController : UiController
{
    public const int UiId = 0x4e6a;

    /// <summary>m_nBrowserId: <see cref="BrowserId"/> here; the pop-up's ctor sets 5.</summary>
    public virtual int Browser => BrowserId;

    /// <summary>m_nBrowserId: UIWebBrowserBase(0), the type NewsNotificationRouter.WebBrowser routes back here.</summary>
    public const int BrowserId = NewsNotificationRouter.WebBrowser;

    /// <summary>s_strMaviewOpen / s_strMaviewClose (@0x14011f490 / @0x14011f460), m_c8 / m_d0 in the ctor (@0x141b4f220).</summary>
    public const string MaviewOpenSound = "System_MaviewOpen", MaviewCloseSound = "System_MaviewClose";

    /// <summary>vfunc_84's PCBase state flag on the local player while the browser shows (Add/RemoveStateFlags(8)).</summary>
    public const uint BrowsingStateFlag = 8;

    /// <summary>FUN_141b50830's button kinds (OnLoadComplete @0x141b4f820): CWebBrowserService::FUN_141b78760's page command.</summary>
    public const int Home = 0, Forward = 1, Back = 2, Refresh = 3;

    public override string Movie => "uiwebbrowser";
    protected override bool TweenEnabled => true;   // UIWebBrowser ctor: SetTweenEnabled(1) (uiwebbrowser.cpp:97)
    protected override string EntityMethod => "setBrowserSize";        // WebBrowser's own method
    public override string TypeName => "WebBrowser";                   // GetTypeName (@0x141b4f620)
    protected override string DialogOpenSound => MaviewOpenSound;
    protected override string DialogCloseSound => MaviewCloseSound;

    /// <summary>TSingleton&lt;CWebBrowserService&gt;.</summary>
    public WebBrowserService Service = new();

    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;

    /// <summary>CUIService::GetUIScale.</summary>
    public Func<float> UiScale = () => 1f;

    /// <summary>CWebBrowserService::SendNewsNotification(true, m_nBrowserId) from OnLoadComplete.</summary>
    public event Action<bool, int> NewsRequested;

    /// <summary>vfunc_84 (@0x141b50610): the local player's state flag 8 added (true) or removed (false).</summary>
    public event Action<bool> PlayerBrowsing;

    /// <summary>FUN_141924680, the open UIWebBrowserBase::Navigate asks for when the dialog is closed (FUN_141924630).</summary>
    public event Action OpenRequested;

    /// <summary>m_b18d (1 in UIWebBrowserBase's ctor): OnLoadComplete asks the server for a token and waits for the news reply
    /// before the page opens. Navigate(url, bOnce) sets it to bOnce.</summary>
    public bool WaitsForToken { get; private set; } = true;

    /// <summary>m_strUrl: the expanded address the next vfunc_89 opens; empty for the maview home.</summary>
    public string PendingUrl { get; private set; } = "";

    /// <summary>m_strStored: the page the browser last went to (its OnNavigate, set in vfunc_89). OnLoadComplete reopens it when
    /// feature 0x5c is off and no address is pending; NotifyGameStart (OnGameStart @0x141b50420) clears it.</summary>
    public string Stored { get; private set; } = "";

    /// <summary>UIWebBrowserBase m_bVisible (vfunc_84).</summary>
    public bool BrowserVisible { get; private set; }

    /// <summary>m_nWidth / m_nHeight: the window size the movie's onBrowserResize reports (0 until OnLoadInit).</summary>
    public int Width { get; protected set; }
    public int Height { get; protected set; }

    /// <summary>The ClientConstants WebBrowserSize* and WebBrowserEnableSizingButton OnLoadInit reads, and the movie's
    /// m_textureSize.</summary>
    public int MinWidth { get; protected set; }
    public int MinHeight { get; protected set; }
    public int MaxWidth { get; protected set; }
    public int MaxHeight { get; protected set; }
    public bool Resizable { get; private set; } = true;
    public uint TextureSize { get; private set; }

    readonly Action<string> setStored;

    public WebBrowserDialogController() { setStored = url => Stored = url ?? ""; }

    /// <summary>OnGameStart (@0x141b50420), the NotifyGameStart notice: the stored page is forgotten.</summary>
    public void GameStarted() => Stored = "";

    /// <summary>
    /// UIWebBrowserBase::Navigate (@0x14135ec00): m_b18d = <paramref name="once"/>, the address expanded; with the movie loaded the
    /// browser goes there now, else it waits in m_strUrl. A closed dialog asks to be opened.
    /// </summary>
    public void Navigate(string url, bool once)
    {
        WaitsForToken = once;
        string resolved = Service.ExpandUrlPrefix(url) ?? "";
        if (Host?.Entity != null) Service.Navigate(Browser, resolved);
        else PendingUrl = resolved;
        if (IsClosed) OpenRequested?.Invoke();
    }

    /// <summary>
    /// OnLoadInit (@0x141b4f690): m_textureSize from the movie, the size limits and the sizing flag from the constants; the
    /// window starts at the largest size the first time.
    /// </summary>
    public override void OnLoadCompleteBeforeBase()
    {
        if (Host?.Entity is not { } e) return;
        TextureSize = (uint)Rt.ToNumber(Host.Get(e, "m_textureSize"));
        var t = Model?.Tables ?? GameTables.Empty;
        MinWidth = t.WebBrowserSizeWidthMin;
        MinHeight = t.WebBrowserSizeHeightMin;
        MaxWidth = t.WebBrowserSizeWidthMax;
        MaxHeight = t.WebBrowserSizeHeightMax;
        Resizable = t.WebBrowserEnableSizingButton;
        if (Width == 0 && Height == 0) { Width = MaxWidth; Height = MaxHeight; }
    }

    /// <summary>
    /// OnLoadComplete (@0x141b4f820): UIDialog's; setBrowserSize; the six buttons bound; the size buttons; the target size
    /// (m_textureSize over the UI scale); the news request while m_b18d; the position floored; the stored page when feature 0x5c
    /// is off and no address is pending; the browser shown; and without a token to wait for, the page opened now.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity is not { } e) return;
        SetBrowserSize(Width, Height);
        Bind("m_btnHome", () => Service.Command(Browser, Home));
        Bind("m_btnPrev", () => Service.Command(Browser, Back));
        Bind("m_btnNext", () => Service.Command(Browser, Forward));
        Bind("m_btnRefresh", () => Service.Command(Browser, Refresh));
        Bind("m_btnMinSize", () => Resize(MinWidth, MinHeight, 2));
        Bind("m_btnMaxSize", () => Resize(MaxWidth, MaxHeight, 1));
        UpdateSizeButtons();
        float scale = UiScale();
        uint target = (uint)(TextureSize / scale);
        Host.Set(e, "m_targetWidth", target);                         // FUN_14135eda0
        Host.Set(e, "m_targetHeight", target);
        if (WaitsForToken) NewsRequested?.Invoke(true, Browser);
        Host.Set(e, "x", Math.Floor(Rt.ToNumber(Host.Get(e, "x"))));
        Host.Set(e, "y", Math.Floor(Rt.ToNumber(Host.Get(e, "y"))));
        if (!FeatureEnabled(0x5c) && PendingUrl.Length == 0) PendingUrl = Stored;
        Show(true);
        if (!WaitsForToken) OpenPage("");
    }

    void Bind(string name, Action click)
    {
        if (Host.Child(name) is { } b)
            Host.Invoke(b, "addEventListener", "buttonClick", (Func<object[], object>)(_ => { click(); return null; }), false, 0, false);
    }

    /// <summary>
    /// vfunc_89 (@0x141b50680 -> UIWebBrowserBase @0x14135f660), the news reply's token or "" without one: OpenBrowser with m_strUrl
    /// (the maview home when empty), the token and the window type; m_strUrl cleared; loadRenderTarget; the browser sized to the
    /// view over the UI scale; vfunc_84(m_bVisible); the browser's OnNavigate set to keep m_strStored.
    /// </summary>
    public void OpenPage(string token)
    {
        Service.OpenBrowser(Browser, PendingUrl.Length > 0 ? PendingUrl : null, token ?? "", WindowType);
        PendingUrl = "";
        if (Host?.Entity is { } e)
        {
            Host.Invoke(e, "loadRenderTarget");                       // vfunc_85
            float scale = UiScale();                                  // vfunc_87
            int w = (int)Math.Floor(Rt.ToNumber(Host.Invoke(e, "getViewWidth")) / scale);
            int h = (int)Math.Floor(Rt.ToNumber(Host.Invoke(e, "getViewHeight")) / scale);
            Service.ResizeBrowser(Browser, w, h);
        }
        Show(BrowserVisible);
        Service.SetOnNavigate(Browser, setStored);
    }

    /// <summary>vfunc_88 (@0x141b503c0): the window type the browser's requests carry, 2 at the smallest width, else 1.</summary>
    public int WindowType => Width == MinWidth ? 2 : 1;

    /// <summary>vfunc_84 (@0x141b50610 -> UIWebBrowserBase @0x14135ed30): m_bVisible, ShowBrowser, the local player's flag 8.</summary>
    void Show(bool visible)
    {
        BrowserVisible = visible;
        Service.ShowBrowser(Browser, visible);
        PlayerBrowsing?.Invoke(visible);
    }

    /// <summary>
    /// vfunc_43 (@0x141b50380, uiwebbrowser.cpp:200-205): the browser takes its size before UIDialog's alignment, so the
    /// dialog is placed by the browser size on load and on every stage resize.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        SetBrowserSize(Width, Height);
        base.Layout(stageW, stageH);
    }

    /// <summary>SetBrowserSize (@0x141b507b0): the movie's setBrowserSize, which reports onBrowserResize back at once.</summary>
    void SetBrowserSize(int w, int h)
    {
        if (Host?.Entity is { } e) Host.Invoke(e, "setBrowserSize", w, h);
    }

    /// <summary>OnMinSizeClick (@0x141b50890) / OnMaxSizeClick (@0x141b50910): the size, the buttons, the window type and a reload.</summary>
    void Resize(int w, int h, int windowType)
    {
        SetBrowserSize(w, h);
        UpdateSizeButtons();
        Service.SetBrowserWindowType(Browser, windowType);
        Service.Command(Browser, Refresh);
    }

    /// <summary>UpdateSizeButtons (@0x141b509b0): both hidden without the sizing flag (vfunc_91); else the min button shows unless
    /// the window is at the smallest width, and the max button only then.</summary>
    void UpdateSizeButtons()
    {
        if (Host?.Entity == null) return;
        var min = Host.Child("m_btnMinSize");
        var max = Host.Child("m_btnMaxSize");
        bool atMin = Width == MinWidth;
        if (min != null) Host.SetVisible(min, Resizable && !atMin);
        if (max != null) Host.SetVisible(max, Resizable && atMin);
    }

    /// <summary>
    /// vfunc_28 (@0x141b50530 over UIWebBrowserBase @0x14135f1e0): onResize(w, h) sizes the browser to the mask over the UI scale;
    /// onFocusIn / onFocusOut show and hide it; onBrowserResize(w, h) keeps the window size.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onResize", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length >= 2)
            {
                float scale = UiScale();
                Service.ResizeBrowser(Browser, (int)Math.Floor((float)Rt.ToNumber(args[0]) / scale),
                    (int)Math.Floor((float)Rt.ToNumber(args[1]) / scale));
            }
            return true;
        }
        if (string.Equals(name, "onFocusIn", StringComparison.OrdinalIgnoreCase)) { Show(true); return true; }
        if (string.Equals(name, "onFocusOut", StringComparison.OrdinalIgnoreCase)) { Show(false); return true; }
        if (string.Equals(name, "onBrowserResize", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length == 2)
            {
                Width = (int)(uint)(float)Rt.ToNumber(args[0]);
                Height = (int)(uint)(float)Rt.ToNumber(args[1]);
            }
            return true;
        }
        return false;
    }

    /// <summary>UIWebBrowserBase::vfunc_67 (@0x14135f080): UIDialog's close, then CloseBrowser (@0x14135f7f0): vfunc_84(false) and
    /// the browser closed.</summary>
    public override void Close()
    {
        base.Close();
        Show(false);
        Service.CloseBrowser(Browser);
    }

    /// <summary>The window goes without its close: the own pc's browsing flag comes off.</summary>
    protected internal override void GiveKeys() { if (BrowserVisible) Show(false); }
}
