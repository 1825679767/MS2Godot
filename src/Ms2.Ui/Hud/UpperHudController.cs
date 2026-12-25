using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>UIUpperHudDialog (ms2/client/ms2/uiupperhuddialog.cpp): the top bar with clock, meso, merat and the buttons.</summary>
public sealed class UpperHudController : UiController
{
    protected override bool IsDialog => false;          // UIHeadUpDisplay is a UIObject, not a UIDialog (uiheadupdisplay.h)
    public override int LoadLayer => CommonDepth.UpperHud;   // m_2c = 0xb (uiupperhuddialog.cpp:228)
    public override string TypeName => "UpperHudDialog";    // GetTypeName @0x141353e80 (uiupperhuddialog.cpp:245)
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiupperhuddialog.cpp:227)

    public override string Movie => "uiupperhuddialog";
    public override bool OpensKeyboard => true;     // its search button shows the field
    protected override string EntityMethod => "arrangePos";

    /// <summary>CMouseController::HasMode, the game pad mode, PC bang grade (-1 = none), the scrolling notice.</summary>
    public bool MouseMode, GamePadMode;
    public int PcBangGrade = -1;
    public int PcBangReceivable;
    /// <summary>The party book whose search permissions drive m_searchDungeon (CPartyManager::IsAnySearching, partymanager.cpp:557).</summary>
    public Ms2.Net.Packets.PartyBook Party;
    bool PartySearching => Party?.IsAnySearching ?? false;

    /// <summary>UpdateSearchDungeon (uiupperhuddialog.cpp:810), run by every Party packet (0x53, OnSearchDungeonPacket :679):
    /// the icon shows while the party or a dungeon match search is registered.</summary>
    public void UpdateSearchDungeon()
    {
        if (Host?.Entity == null) return;
        Host.SetVisible(Host.Child("m_searchDungeon"), PartySearching);
    }
    /// <summary>m_nMaidReady: the maids with a finished craft, the badge of the maid button (<see cref="UpdateMaidReadyCount"/>).</summary>
    public int MaidReady { get; private set; }
    /// <summary>The own maids and their crafts (CUserMaidManager, CManufactureManager).</summary>
    public Func<MaidBook> Maids = () => null;
    /// <summary>GetServerTime.</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>s_maidFinish (uiupperhuddialog.cpp:122): the system sound of a craft that got ready.</summary>
    public const string MaidFinishSound = "maid_Finish";

    /// <summary>
    /// The short commit a non-release build was made from, shown in m_version, the field the development client's watermark
    /// uses; "" (the default) in a release build, which shows what the retail client shows there: nothing, the field the
    /// movie hides stays hidden unless the watermark feature (0xc9) is on.
    /// </summary>
    public string BuildCommit = "";

    /// <summary>Client language index for <see cref="MailTexts.DateString"/> (FUN_14083bdc0, uiupperhuddialog.cpp:660).</summary>
    public Func<int> Language = () => 0;

    int hour = -1, minute = -1;

    AsDisplayObject Root => Host.Entity as AsDisplayObject;

    /// <summary>GFxManager::Localize: the Flash table's text of a "$" key (the key itself when it has none).</summary>
    string Localize(string key) => Host.Player.Translate?.Invoke(key) ?? key;

    /// <summary>OnLoadComplete (uiupperhuddialog.cpp:250).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        // :255-259: m_eventText with its textField (m_noticeText); the notice's Y is the field's own, a click opens the link
        noticeText = Host.Child("textField", Host.Child("m_eventText"));
        if (noticeText != null)
        {
            noticeY = (int)Rt.ToNumber(Host.Get(noticeText, "y"));
            Listen(Host.Child("m_eventText"), "click", OpenEventBrowser);
        }
        if (Host.Child("m_searchButton") is { } search)
        {
            if (Model.IsFeatureEnabled(Feature.SearchTooltip))
                Host.Invoke(search, "changeTooltipText", Localize("$s_gamedictionary_tooltip_search"));   // GFxManager::Localize (:277)
            Listen(search, "buttonClick", OnSearchClick);                          // AddClickHandler(OnSearchClick)
        }
        if (Host.Child("m_tokenPocketButton") is { } tokenPocket)
            Listen(tokenPocket, "buttonClick", () => ToggleTokenPocket?.Invoke());     // AddClickHandler(OnTokenPocketClick)
        if (Host.Child("m_maidStatusButton") is { } maidStatus)
            Listen(maidStatus, "buttonClick", () => ToggleMaidStatus?.Invoke());       // AddClickHandler(OnMaidStatusClick, :262-263)
        if (Host.Child("m_fishingBookButton") is { } fishingBook)
            Listen(fishingBook, "buttonClick", () => ToggleFishingBook?.Invoke());   // AddClickHandler(OnFishingBookClick)
        if (Host.Child("m_keyboardGuideButton") is { } keyboardGuide)
            Listen(keyboardGuide, "buttonClick", () => ToggleKeyboardGuide?.Invoke());   // AddClickHandler(OnKeyboardGuideClick) (:272-273)
        foreach (string name in new[] { "m_pcBangButton", "m_pcBangButtonCn1", "m_pcBangButtonCn2" })
            if (Host.Child(name) is { } pcBang)
                Listen(pcBang, "buttonClick", () => PcBangClick?.Invoke());              // AddClickHandler(SendPcBangBonus) on all three (uiupperhuddialog.cpp:267-269)
        if (Host.Child("m_searchInput") is { } searchInput)
        {
            Listen(searchInput, "focusOut", OnSearchInputFocusOut);                 // AddFocusOutListener(FUN_141357050)
            Host.SetVisible(searchInput, false);
        }
        if (Model.IsFeatureEnabled(Feature.InputMode))
        {
            // UIUpperHudDialog::OnLoadComplete (uiupperhuddialog.cpp:285-297) & OnInputModeClick (:519-522)
            if (Host.Child("m_keyboardMode") is { } kb)
            {
                Listen(kb, "buttonClick", () => ToggleKeySettingSelect?.Invoke());
                Host.SetVisible(kb, !MouseMode);
            }
            if (Host.Child("m_mouseMode") is { } ms)
            {
                Listen(ms, "buttonClick", () => ToggleKeySettingSelect?.Invoke());
                Host.SetVisible(ms, MouseMode);
            }
        }
        if (Model.IsFeatureEnabled(Feature.GamePad))
        {
            // OnGamePadOnClick / OnGamePadOffClick (uiupperhuddialog.cpp:525-534): the lit button turns the pad off, the other on
            if (Host.Child("m_gamePadOn") is { } padOn) Listen(padOn, "buttonClick", () => GamePadClick?.Invoke(false));
            if (Host.Child("m_gamePadOff") is { } padOff) Listen(padOff, "buttonClick", () => GamePadClick?.Invoke(true));
            ShowGamePadMode();
        }
        bool watermark = Model.IsFeatureEnabled(Feature.VersionText);
        if (watermark && Host.Child("m_version") is { } ver)
        {
            Host.SetVisible(ver, true);
            Host.Set(ver, "htmlText", Model.Tables.Common("s_upper_hud_version") ?? "");
        }
        // After the watermark branch, the development client (uiupperhuddialog.cpp:316-322) also shows the field and makes
        // it multiline with or without 0xc9, so the movie's own hidden text ("version") shows. The retail client has no such
        // block (the GMS2 x64 build reads m_version only in its watermark branch, @0x140a6612e), so the field stays hidden there. A
        // non-release build of ours is the development client's case, with the build's commit in place of the movie's text.
        if (BuildCommit.Length > 0 && Host.Child("m_version") is { } version)
        {
            Host.SetVisible(version, true);
            Host.Set(version, "multiline", true);
            Host.Set(version, "htmlText", watermark ? (Model.Tables.Common("s_upper_hud_version") ?? "") + "\n" + BuildCommit : BuildCommit);
        }
        MaidReady = 0;                  // the unload's (uiupperhuddialog.cpp:371)
        if (Host.Child("m_maidStatusButton") is AsDisplayObject maid) Host.SetChildVisible("badge", false, maid);
        UpdateMoney();
        UpdateHotTime(true);
        ShowPendingNotice();
        ResetClock();
        RefreshPcBang();
        UpdateSearchDungeon();
        RefreshNotice();
        Host.Invoke("arrangePos");
        UpdateMaidReadyCount(true);
        Shown();
    }

    /// <summary>CUIService::ToggleDialog(0x4f0b), the dictionary, from the search button.</summary>
    public event Action ToggleDictionary;

    /// <summary>OnTokenPocketClick (@0x141356cd0, uiupperhuddialog.cpp:479): CUIService::ToggleDialog(0x4ece), the token pocket.</summary>
    public event Action ToggleTokenPocket;

    /// <summary>OnMaidStatusClick (@0x141356d00, uiupperhuddialog.cpp:485): CUIService::ToggleDialog(0x4ec9), UIManufactureStatus.</summary>
    public event Action ToggleMaidStatus;

    /// <summary>OnFishingBookClick (@uiupperhuddialog.cpp:507): CUIService::ToggleDialog(0x4ee6), the fishing book.</summary>
    public event Action ToggleFishingBook;

    /// <summary>SendPcBangBonus (@0x141356d30, uiupperhuddialog.cpp:491): closes 0x4ecf or sends PcBangBonus(0, 1).</summary>
    public event Action PcBangClick;

    /// <summary>OnKeyboardGuideClick (@0x141356df0, uiupperhuddialog.cpp:513-516): CUIService::ToggleDialog(0x4f0f), UIKeyboardGuideDialog.</summary>
    public event Action ToggleKeyboardGuide;

    /// <summary>OnInputModeClick (@0x141356e20, uiupperhuddialog.cpp:519-522): CUIService::ToggleDialog(0x4f65), UIKeySettingSelectDialog.</summary>
    public event Action ToggleKeySettingSelect;

    /// <summary>The pad button's click, with the mode it asks for.</summary>
    public event Action<bool> GamePadClick;

    void ShowGamePadMode()
    {
        Host.SetVisible(Host.Child("m_gamePadOn"), GamePadMode);
        Host.SetVisible(Host.Child("m_gamePadOff"), !GamePadMode);
    }

    /// <summary>UIUpperHudDialog::SetGamePadMode (@0x1413574a0, uiupperhuddialog.cpp:630-638): returns without the pad feature (0xb5).</summary>
    public void SetGamePadMode(bool mode)
    {
        GamePadMode = mode;
        if (Model.IsFeatureEnabled(Feature.GamePad)) ShowGamePadMode();
    }

    /// <summary>UIUpperHudDialog::OnSkillSetMode @0x141357330 (uiupperhuddialog.cpp:602-612), the NotifySkillSetMode listener: the
    /// keyboard and mouse mode buttons (bound with feature 0xaf, :285-297) are off while a skill set fills the quick slots.</summary>
    public void OnSkillSetMode(bool mode)
    {
        if (Host?.Entity == null || !Model.IsFeatureEnabled(Feature.InputMode)) return;
        if (Host.Child("m_keyboardMode") is { } kb) Host.Set(kb, "enabled", !mode);
        if (Host.Child("m_mouseMode") is { } ms) Host.Set(ms, "enabled", !mode);
    }

    /// <summary>UIUpperHudDialog::SetInputMode (uiupperhuddialog.cpp:641-647, called from FUN_14125bd20): updates the visible keyboard/mouse mode indicator.</summary>
    public void SetMouseMode(bool mouseMode)
    {
        MouseMode = mouseMode;
        if (Host?.Entity == null || !Model.IsFeatureEnabled(Feature.InputMode)) return;
        Host.SetVisible(Host.Child("m_keyboardMode"), !MouseMode);
        Host.SetVisible(Host.Child("m_mouseMode"), MouseMode);
    }

    /// <summary>Formats UIUpperHudDialog::SetVersionText (@0x141357640, uiupperhuddialog.cpp:657-665):
    /// "{0}\n{1}\t{2:+#}" when feature 0xc9 is enabled, else "{0}\t{1:+#}".</summary>
    public static string FormatVersionText(string header, long serverTime, long bonus, int lang, bool includeHeader)
    {
        string date = MailTexts.DateString(serverTime, lang);
        return includeHeader
            ? Ms2.Quest.ClientFormat.Format("{0}\n{1}\t{2:+#}", header ?? "", date, bonus)
            : Ms2.Quest.ClientFormat.Format("{0}\t{1:+#}", date, bonus);
    }

    /// <summary>UIUpperHudDialog::SetVersionText (@0x141357640, uiupperhuddialog.cpp:650-666): updates m_version htmlText when visible.</summary>
    public void SetVersionText(long serverTime, long bonus)
    {
        if (Host?.Entity == null || Host.Child("m_version") is not AsDisplayObject ver || !ver.visible) return;
        bool watermark = Model.IsFeatureEnabled(Feature.VersionText);
        Host.Set(ver, "htmlText", FormatVersionText(Model.Tables.Common("s_upper_hud_version"), serverTime, bonus, Language(), watermark));
    }

    /// <summary>UIUpperHudDialog::ToggleVersionText (@0x1413579d0, uiupperhuddialog.cpp:669-676): toggles m_version visibility and returns the new state.</summary>
    public bool ToggleVersionText()
    {
        if (Host?.Entity == null || Host.Child("m_version") is not AsDisplayObject ver) return false;
        bool next = !ver.visible;
        Host.SetVisible(ver, next);
        return next;
    }

    void Listen(object target, string type, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(target, "addEventListener", type, f, false, 0, false);
    }

    /// <summary>OnSearchClick @0x141356f90: the dictionary with feature 0x2f; without it the search input shows, focused,
    /// and the button is disabled until the input loses focus.</summary>
    void OnSearchClick()
    {
        if (Model.IsFeatureEnabled(Feature.SearchTooltip)) { ToggleDictionary?.Invoke(); return; }
        if (Host.Child("m_searchInput") is { } input)
        {
            Host.Set(input, "focused", 1);                                          // SetFocused(1)
            Host.SetVisible(input, true);                                           // vfunc_3(1)
        }
        if (Host.Child("m_searchButton") is { } search) Host.Set(search, "enabled", false);
    }

    /// <summary>FUN_141357050 (uiupperhuddialog.cpp:561): the shown search input that lost focus hides, emptied, and the
    /// search button is enabled again.</summary>
    void OnSearchInputFocusOut()
    {
        if (Host.Child("m_searchInput") is not { } input || !Rt.ToBoolean(Host.Get(input, "visible"))) return;
        if (Rt.ToNumber(Host.Get(input, "focused")) != 0) return;
        Host.SetVisible(input, false);
        Host.Set(input, "text", "");                                                // SetTextW(L"")
        Host.Invoke(input, "invalidate");                                           // vfunc_24(1)
        Host.Invoke(input, "validateNow");
        if (Host.Child("m_searchButton") is { } search) Host.Set(search, "enabled", true);
    }

    /// <summary>vfunc_46 (uiupperhuddialog.cpp:462), when the HUD is shown: m_marat hides without feature 0x3d, then arrangePos.</summary>
    void Shown()
    {
        if (!Model.IsFeatureEnabled(Feature.Merat)) Host.SetVisible(Host.Child("m_marat"), false);
        Host.Invoke("arrangePos");
    }

    ulong lastTick, lastFrame;
    /// <summary>vfunc_15 (uiupperhuddialog.cpp:424): once a second (m_timer.Check(1000)) the clock, the maid badge and the
    /// hot time; the notice scroll every frame (UpdateNoticeScroll, by the time since the last call).</summary>
    public void Process(ulong nowMs)
    {
        if (Host?.Entity == null) return;
        double delta = lastFrame == 0 ? 0 : (nowMs - lastFrame) / 1000.0;
        lastFrame = nowMs;
        if (nowMs - lastTick >= 1000)
        {
            lastTick = nowMs;
            UpdateClock();
            UpdateMaidReadyCount(false);
            UpdateHotTime(false);
        }
        lastNoticeDelta = (float)delta;
        UpdateNoticeScroll(lastNoticeDelta);
    }

    /// <summary>SetChildText(root, "mesoText" / "maratText", number) (uiupperhuddialog.cpp:325; status events 8 and 11).</summary>
    void UpdateMoney()
    {
        Host.SetChildText("mesoText", Thousands(Pc.Mesos), Root);
        Host.SetChildText("maratText", Thousands(Pc.Merats), Root);
    }

    /// <summary>UpdateHotTime (uiupperhuddialog.cpp:744): m_effectHotTime shows (and its "eff" plays) while the game rule has a hot
    /// time for the local player (CGameRule::HasHotTime(PC bang)), once per change unless forced.</summary>
    void UpdateHotTime(bool force)
    {
        bool hot = HotTimes?.HasHotTime(PcBangGrade > 0) ?? false;
        if (!force && hot == hotTime) return;
        hotTime = hot;
        var effect = Host.Child("m_effectHotTime");
        Host.SetVisible(effect, hot);
        if (hot && Host.Child("eff", effect) is { } eff) Host.Invoke(eff, "play");   // vfunc_12(1)
    }
    bool hotTime;

    /// <summary>The game rule's hot time events (CGameRule m_38), the hot time flag and tooltip.</summary>
    public SpecialAbilityHotTimes HotTimes;

    /// <summary>The game rule's scrolling notice texts (CGameRule m_c18), what ShowPendingNotice pulls.</summary>
    public GameNotices Notices;

    void ResetClock() { hour = minute = -1; UpdateClock(); }

    /// <summary>UpdateClock (uiupperhuddialog.cpp:693): the server time as "HH:mm" in m_time's timeText.</summary>
    public void UpdateClock()
    {
        var t = Model.Now;
        if (t.Hour == hour && t.Minute == minute) return;
        hour = t.Hour; minute = t.Minute;
        if (Host.Child("m_time") is AsDisplayObject time) Host.SetChildText("timeText", $"{hour:00}:{minute:00}", time);
        if (Host.FindNamed("m_clockIcon", Root) is { } icon) Host.Invoke(icon, "gotoAndStop", "clock");
    }

    /// <summary>RefreshPcBang / SetPcBangState (uiupperhuddialog.cpp:795, 972): KR shows m_pcBangButton once Info
    /// arrived, CN one button for the grades 1 to 3 and another for 0 and 4. NA shows none of its own; the badge is the KR button's.</summary>
    public void RefreshPcBang()
    {
        if (Host?.Entity == null) return;
        var btn = Host.Child("m_pcBangButton");
        bool cn = Model.Tables.IsRegionCn;
        Host.SetVisible(btn, !cn && PcBangGrade >= 0);
        if (btn is AsDisplayObject pcBangBtn)
        {
            Host.SetChildVisible("badge", PcBangReceivable > 0, pcBangBtn);
            Host.SetChildText("badgeCount", PcBangReceivable.ToString(), pcBangBtn);
        }
        Host.SetVisible(Host.Child("m_pcBangButtonCn1"), cn && PcBangGrade is >= 1 and <= 3);
        Host.SetVisible(Host.Child("m_pcBangButtonCn2"), cn && PcBangGrade is 0 or 4);
    }

    // The scrolling notice (uiupperhuddialog.cpp:615-626, :770-840): the field scrolls left at m_fNoticeSpeed pixels a second from
    // the right edge, the text repeated enough times to fill the bar.
    object noticeText;
    string notice = "";
    bool noticeOnce;
    float noticeSpeed = 50f, noticePos;
    int noticeY, noticeWidth, noticeBoxWidth;
    float lastNoticeDelta;   // the last frame's time, which RefreshNotice applies again (uiupperhuddialog.cpp:840)
    int lastNoticeX = int.MinValue;

    /// <summary>The start x of a notice (0x1d6) and the gap the repeated text is padded by.</summary>
    const int NoticeStartX = 470;

    /// <summary>The text the notice shows (m_strNotice).</summary>
    public string Notice => notice;

    /// <summary>The notice's scroll position (m_fNoticePos) and speed.</summary>
    public float NoticePosition => noticePos;
    public float NoticeSpeed => noticeSpeed;

    /// <summary>SetNoticeSpeed (:615), the SetEventBoardTextSpeed item command.</summary>
    public void SetNoticeSpeed(float speed) => noticeSpeed = speed;

    /// <summary>SetNotice (:621): a notice set while another scrolls lets that one scroll out first (m_bNoticeOnce).</summary>
    public void SetNotice(string text)
    {
        notice = text ?? "";
        noticeOnce = true;
        if (noticeWidth == 0) RefreshNotice();
    }

    /// <summary>ShowPendingNotice (:956): the game rule's joined texts, once they changed.</summary>
    public void ShowPendingNotice()
    {
        if (Notices != null && Notices.TryTakePending(out var text)) SetNotice(text);
    }

    /// <summary>OpenEventBrowser (:537): the web browser 0x4e6a goes to the game rule's link; nothing without one.</summary>
    void OpenEventBrowser()
    {
        string url = Notices?.Link ?? "";
        if (url.Length > 0) OpenLink?.Invoke(url);
    }

    /// <summary>UIWebBrowserBase::Navigate(url, once) of the web browser 0x4e6a.</summary>
    public event Action<string> OpenLink;

    /// <summary>RefreshNotice (uiupperhuddialog.cpp:819): no notice hides m_eventText; else the field takes the text, then the
    /// text repeated so the run is wider than the bar, and starts at the right edge.</summary>
    void RefreshNotice()
    {
        if (noticeText == null || Host?.Entity == null) return;
        var ev = Host.Child("m_eventText");
        if (notice.Length == 0)
        {
            noticeWidth = 0;
            Host.SetVisible(ev, false);
            return;
        }
        Host.SetVisible(ev, true);
        Host.Set(noticeText, "htmlText", notice);
        noticeWidth = (int)Rt.ToNumber(Host.Get(noticeText, "textWidth"));
        if (noticeWidth <= 0) return;   // an empty run measures nothing (the client would divide by zero)
        int count = (noticeWidth + NoticeStartX) / noticeWidth + 1;
        var repeat = new System.Text.StringBuilder(notice.Length * count);
        for (int i = 0; i < count; i++) repeat.Append(notice);
        Host.Set(noticeText, "htmlText", repeat.ToString());
        noticeBoxWidth = (int)(Rt.ToNumber(Host.Get(noticeText, "textWidth")) + 20.0);
        Host.Set(noticeText, "width", noticeBoxWidth);
        Host.Set(noticeText, "y", noticeY);   // the field keeps its own y; only x scrolls
        noticePos = NoticeStartX;
        noticeOnce = false;
        lastNoticeX = int.MinValue;
        UpdateNoticeScroll(lastNoticeDelta);
    }

    /// <summary>UpdateNoticeScroll (:770): moves the field left by the speed times the frame time; a field that scrolled out its
    /// own width starts over from 0 (the repeated text is seamless), a pending notice refreshes once the old one is gone.</summary>
    void UpdateNoticeScroll(float delta)
    {
        if (noticeText == null || noticeWidth == 0) return;
        noticePos -= noticeSpeed * delta;
        int x = (int)noticePos;
        if (!noticeOnce)
        {
            if (x < -noticeWidth) { noticePos = 0f; x = 0; }
            PlaceNotice(x);
        }
        else if (x > -noticeBoxWidth) PlaceNotice(x);   // -(int)ceil(width): the box width is an integer
        else RefreshNotice();
    }

    void PlaceNotice(int x)
    {
        if (x == lastNoticeX) return;
        lastNoticeX = x;
        Host.Set(noticeText, "x", Rt.Box(x));   // the runtime's cached box: a bare int would box a new object per moved pixel
    }

    /// <summary>UpdateMaidReadyCount (@0x141357d90, uiupperhuddialog.cpp:710-740): a changed count goes to the badge
    /// (SetButtonBadge), a higher one plays <see cref="MaidFinishSound"/> except for the count the HUD loads with
    /// (<paramref name="quiet"/>, :337).</summary>
    void UpdateMaidReadyCount(bool quiet)
    {
        int ready = Maids()?.CountReady(hasMaidRecipe ??= id => Model.Tables.MaidRecipe(id) != null, ServerTime()) ?? 0;
        if (ready == MaidReady) return;
        if (ready > MaidReady && !quiet) UiSound.Play(MaidFinishSound);
        MaidReady = ready;
        if (Host.Child("m_maidStatusButton") is not AsDisplayObject maid) return;
        Host.SetChildVisible("badge", MaidReady > 0, maid);
        Host.SetChildText("badgeCount", MaidReady.ToString(), maid);
    }

    Func<int, bool> hasMaidRecipe;

    /// <summary>vfunc_49 @0x1413565c0 (uiupperhuddialog.cpp:386): the token pocket, hot time and merat tooltips.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args) => Ms2.Avm2.Rt.ToString(args.ElementAtOrDefault(0)) switch
    {
        "m_tokenPocketButton" => TokenPocketTooltip(),
        "m_effectHotTime" => HotTimeTooltip(),
        "m_marat" => MeratTooltip(),
        _ => null,
    };

    /// <summary>A text tooltip shown at once (ASTooltip(1, 2), SetTooltipClass tooltipText, SetOnDelay(0), align 7).</summary>
    static AsTooltip TextTooltip(string text, int offsetX, int offsetY)
    {
        var tip = new AsTooltip();
        tip["tooltip"] = "export_common_tooltip_tooltipText";
        tip["onDelay"] = 0;
        tip.SetTooltipAlign(7);
        tip["offsetX"] = offsetX;
        tip["offsetY"] = offsetY;
        tip["text"] = text;
        return tip;
    }

    /// <summary>FUN_1413586c0 (uiupperhuddialog.cpp:845): s_upper_hud_token_pocket and a line per token currency, each
    /// behind its feature (the star point line while the star point event runs).</summary>
    AsTooltip TokenPocketTooltip()
    {
        var text = new System.Text.StringBuilder(Model.Tables.Common("s_upper_hud_token_pocket") ?? "");
        if (Model.IsFeatureEnabled(Feature.PvPRankingDuelMode)) text.Append(CurrencyLine(4));
        if (Model.IsFeatureEnabled(Feature.ItemSocketSystem)) text.Append(CurrencyLine(5));
        text.Append(CurrencyLine(6));
        if (Model.IsFeatureEnabled(Feature.HabiToken)) text.Append(CurrencyLine(7));
        if (Model.IsFeatureEnabled(Feature.ReverseRaid01)) text.Append(CurrencyLine(0xc));
        if (Model.IsFeatureEnabled(Feature.Mentoring)) { text.Append(CurrencyLine(0xd)); text.Append(CurrencyLine(0xe)); }
        if (Pc.StarPointEvent) text.Append(CurrencyLine(0xf));
        if (Model.IsFeatureEnabled(Feature.MesoMarketToken)) text.Append(CurrencyLine(0x10));
        return TextTooltip(text.ToString(), 5, 0x16);
    }

    /// <summary>FUN_141900120(currency, icon, newline) (uicommon.cpp): "\n&lt;img src='icon' vspace='v'/&gt; amount[ / cap]",
    /// the amount and cap from GetCurrencyAmountAndCap (uicommon.cpp), the icon from FUN_1418fe870.</summary>
    string CurrencyLine(int currency)
    {
        if (!Model.Tables.TokenCaps.ContainsKey(currency)) return "";
        var (icon, vspace) = TokenCurrency.Icon(currency);
        return $"\n<img src='{icon}' vspace='{vspace}'/> " + TokenCurrency.AmountText(Model, currency);
    }

    /// <summary>GetHotTimeTooltip @0x141358b20 (uiupperhuddialog.cpp:877): the game rule's hot time event texts joined by
    /// line breaks (<see cref="SpecialAbilityHotTimes.Tooltip"/>); none, no tooltip.</summary>
    AsTooltip HotTimeTooltip()
    {
        string text = HotTimes?.Tooltip(PcBangGrade > 0) ?? "";
        return text.Length == 0 ? null : TextTooltip(text, 0x16, 8);
    }

    /// <summary>GetMeratTooltip @0x141358df0 (uiupperhuddialog.cpp:913): s_upper_hud_merat around one
    /// s_upper_hud_merat_raw line for the free name with cash + free, one per non-zero market / event kind, and with
    /// red merats (feature 0x43) s_common_meratname_red with s_common_redmerat.</summary>
    AsTooltip MeratTooltip()
    {
        string Common(string key) => Model.Tables.Common(key) ?? "";
        string line = Common("s_upper_hud_merat_raw"), fmt = Common("s_common_merat");
        string Kind(int k) => k switch
        {
            0 => Common("s_common_meratname_cash"), 1 => Common("s_common_meratname_free"),
            2 => Common("s_common_meratname_market"), 3 => Common("s_common_meratname_event"), _ => "",
        };
        string Line(string name, string value) => Ms2.Quest.ClientFormat.Format(line, name, value);
        var w = Pc.MeratWallet;
        var list = new System.Text.StringBuilder(Line(Kind(1), Ms2.Quest.ClientFormat.Format(fmt, Thousands(w[0] + w[1]))));
        for (int i = 2; i < w.Length; i++)
            if (w[i] != 0) list.Append(Line(Kind(i), Ms2.Quest.ClientFormat.Format(fmt, Thousands(w[i]))));
        if (Model.IsFeatureEnabled(Feature.RedMerat))
            list.Append(Line(Common("s_common_meratname_red"), Ms2.Quest.ClientFormat.Format(Common("s_common_redmerat"), Thousands(Pc.RedMerat))));
        return TextTooltip(Ms2.Quest.ClientFormat.Format(Common("s_upper_hud_merat"), list.ToString()), 5, 0x19);
    }

    public override void OnStatus(StatusEvent e)
    {
        // vfunc_oa0_11 / vfunc_oa0_14 (uiupperhuddialog.cpp:437, 446): the merat text only with feature 0x3d
        if (e is StatusEvent.Merat && !Model.IsFeatureEnabled(Feature.Merat)) return;
        if (e is StatusEvent.Meso or StatusEvent.Merat) { UpdateMoney(); Host.Invoke("arrangePos"); }
        // vfunc_oa0_14 (:454-458): a gain plays the merat icon's effect
        if (e is StatusEvent.Merat && Model.StatusDelta > 0) PlayEffect("m_effectMerat");
        // OnTokenMoneyChanged @0x1413571f0 (:585-592): a token gain plays the token pocket icon's effect
        if (e is StatusEvent.TokenMoney && Model.StatusDelta > 0) PlayEffect("m_effectTokenPocket");
    }

    /// <summary>SetChildVisible(root, name, 1) then FUN_140cffef0(root, name, "1") (@0x140cffef0, gfxutilwrappers): the clip is shown and
    /// FUN_140d00050 plays the label "1" on it and, recursively, on every display object inside it (a frame number in the movies
    /// here: the clip restarts from its first frame).</summary>
    void PlayEffect(string name)
    {
        if (Host.Child(name) is not { } clip) return;
        Host.SetVisible(clip, true);
        PlayFromStart(clip);
    }

    void PlayFromStart(object clip)
    {
        if (clip is not AsDisplayObject) return;
        if (Rt.ToString(Host.Get(clip, "name")).Length == 0) return;                    // GetName().IsEmpty()
        if (clip is AsMovieClip) Host.Invoke(clip, "gotoAndPlay", 1.0);
        if (!Host.Has(clip, "numChildren") || !Host.Has(clip, "getChildAt")) return;   // FUN_140d00050 (gfxutilwrappers.cpp:289)
        int n = Rt.ToInt32(Host.Get(clip, "numChildren"));
        for (int i = 0; i < n; i++) PlayFromStart(Host.Invoke(clip, "getChildAt", (double)i));
    }
}
