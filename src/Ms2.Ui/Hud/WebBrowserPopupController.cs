namespace Ms2.Ui.Hud;

/// <summary>
/// UIWebBrowserPopup (dialog 0x4f40, uiwebbrowserpopup.cpp; a UIWebBrowser on the same movie): the pop-up browser the community
/// pop-up's link opens (UICommunityPopup, uicommunitypopup.cpp:181). Browser id 5, which the news reply type 5 routes back here
/// (scenestategame.cpp:3828); its own size constants, always opened at the largest; the title "$s_webbrowserpopup_title2".
/// </summary>
public sealed class WebBrowserPopupController : WebBrowserDialogController
{
    protected override bool TweenEnabled => true;   // UIWebBrowserPopup: its base UIWebBrowser ctor SetTweenEnabled(1) (uiwebbrowser.cpp:97)
    public new const int UiId = 0x4f40;                               // vfunc_48 (@0x140fc2080)

    /// <summary>m_nBrowserId = 5 in the ctor (@0x140fc1e20).</summary>
    public new const int BrowserId = NewsNotificationRouter.Popup;
    public override int Browser => BrowserId;

    /// <summary>The title OnLoadComplete hands the movie's changeTitle.</summary>
    public const string Title = "$s_webbrowserpopup_title2";

    /// <summary>OnLoadInit (@0x140fc1ee0): UIWebBrowser's, then the WebBrowserPopupSize* limits, and the window at the largest size
    /// on every open.</summary>
    public override void OnLoadCompleteBeforeBase()
    {
        base.OnLoadCompleteBeforeBase();
        if (Host?.Entity == null) return;
        var t = Model?.Tables ?? GameTables.Empty;
        MinWidth = t.WebBrowserPopupSizeWidthMin;
        MinHeight = t.WebBrowserPopupSizeHeightMin;
        MaxWidth = t.WebBrowserPopupSizeWidthMax;
        MaxHeight = t.WebBrowserPopupSizeHeightMax;
        Width = MaxWidth;
        Height = MaxHeight;
    }

    /// <summary>OnLoadComplete (@0x140fc1fd0): UIWebBrowser's, then changeTitle (FUN_140e262c0).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity is { } e) Host.Invoke(e, "changeTitle", Title);
    }
}
