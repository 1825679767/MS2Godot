using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMentoringDialog (UI id 0x4f4b, ms2/client/ms2/uimentoringrewardpage.cpp and the page files uimentoring*page.cpp): the game
/// menu's mentoring window. Its tabs (m_tab) are the pages the local mentoring role has (GetTabs @0x140e5f0a0); the movie makes the
/// selected page's clip (m_currentTab, "UIMentoringDialog_" + page) and that clip's configUI asks for it (onAddPage). The seven pages:
/// MenteeRegisterPage / MentorRegisterPage (the register box), MenteePage (the mentor and the coin line), MentorPage (three mentee
/// rows), RewardPage (the attend coins), MissionPage (seven days of mentoring quests) and BuffPage (the mentoring buff text).
/// </summary>
public sealed class MentoringDialogController : UiController
{
    public override string TypeName => "MentoringDialog";        // GetTypeName (@0x140e5e330)
    public override string Movie => "uimentoringdialog";
    protected override bool TweenEnabled => true;   // UIMentoringDialog ctor: SetTweenEnabled(1) (uimentoringrewardpage.cpp:54)
    protected override string EntityMethod => "setTabCount";

    /// <summary>vfunc_48: the dialog's UI id.</summary>
    public const int UiId = MentoringBook.MentoringDialogId;
    /// <summary>The content shutdown IsAvailable checks (CContentShutdown 0x4a).</summary>
    public const int ShutdownDialog = 0x4a;
    /// <summary>The content shutdowns the invite buttons check (0x42 the mentee page's, 0x41 the mentor page's).</summary>
    public const int ShutdownInviteMentor = 0x42, ShutdownInviteMentee = 0x41;
    /// <summary>The mentoring buff the buff page reads its lines from (UIMentoringBuffPage::vfunc_1).</summary>
    public const uint BuffId = 0x55d4d2d;

    public const string MenteeRegisterPage = "MenteeRegisterPage", MentorRegisterPage = "MentorRegisterPage", MenteePage = "MenteePage",
        MentorPage = "MentorPage", RewardPage = "RewardPage", MissionPage = "MissionPage", BuffPage = "BuffPage";
    /// <summary>The pages the constructor adds (AddPage @0x140e5f3a0, m_pages by vfunc_6).</summary>
    public static readonly string[] Pages = { MenteeRegisterPage, MentorRegisterPage, MenteePage, MentorPage, RewardPage, MissionPage, BuffPage };

    /// <summary>CMentoringManager.</summary>
    public MentoringBook Book;
    /// <summary>MentoringDataTable (FUN_1406c7610): the attend coins and the daily coin caps.</summary>
    public MentoringConfig Config;
    /// <summary>CGameEventValueManager::GetMentoring: the mentoring event (id, period, quest ids).</summary>
    public MentoringEventValue Event;
    public QuestTable Table;
    /// <summary>CQuestManager's records.</summary>
    public IQuestState State;
    /// <summary>The server time (GetServerTime), unix seconds.</summary>
    public Func<long> Now = () => 0;
    /// <summary>CContentShutdown::Get(content), wired to LiveSession.ContentShutdown (false offline).</summary>
    public Func<int, bool> IsShutdown = _ => false;
    /// <summary>FUN_140710590: the packet sent.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73c60: the message box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_141275260(text, 1, 1): the notice line.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>ToggleShopTab(tab): the system shop tab (6 the mentee coin shop, 7 the mentor's).</summary>
    public Func<int, int> ToggleShopTab = _ => 0;
    /// <summary>UIInviteMentoringDialog's ShowMentorPage (true) or ShowMenteePage (false), the dialog made first (FUN_140b6f4c0(0x4f4c)).</summary>
    public Action<bool> OpenInvite = _ => { };
    /// <summary>FUN_141a7f090 with the popup info (x, y, 3, 10, 0, ""): the character popup of a name and character id.</summary>
    public Action<float, float, string, long> PopupMenu = (_, _, _, _) => { };
    /// <summary>CPartyManager::SendPartyMode1(name).</summary>
    public Action<string> PartyInvite = _ => { };
    /// <summary>FUN_141028be0(id, picture, 1, ""): the profile picture path of a character.</summary>
    public Func<long, string, string> ProfilePath = (_, _) => "";
    /// <summary>The game menu's FUN_141938ae0(0x4f4b, 0): the menu entry's count shown again.</summary>
    public event Action MenuCountChanged;

    /// <summary>m_page: the open page's name, null when none.</summary>
    public string Page { get; private set; }
    /// <summary>m_tabs: the pages the tab bar holds (SetTabs).</summary>
    public IReadOnlyList<string> Tabs => tabs;
    readonly List<string> tabs = new();
    object pageClip;      // the page's m_script: the dialog's m_currentTab

    /// <summary>The HUD's model, read while the movie isn't loaded (the game menu's IsAvailable and click run before the dialog opens).</summary>
    public UiModel BoundModel;
    new UiModel Model => Host?.Model ?? BoundModel;

    string Str(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] args) => ClientFormat.Format(Str(key), args);
    static string Dec(long v) => v.ToString(CultureInfo.InvariantCulture);      // GetFontName / FUN_140719530

    /// <summary>IsAvailable (@0x140e5eda0): a local player, a mentoring event (id not 0) and content 0x4a not shut down.</summary>
    public bool IsAvailable() =>
        Model != null && Model.HasLocalPlayer && Event != null && Event.Id != 0 && !IsShutdown(ShutdownDialog);

    /// <summary>
    /// The game menu's mentoring entry (FUN_14193c930, uigamemenudialog.cpp:2052): no local player does nothing; no mentoring event is
    /// the season notice; content 0x4a shut down is Common 0x2f7; role 3 (a mentee waiting for a mentor) and role 6 (a mentor waiting for
    /// a mentee) are their candidate notices (the name from FUN_140b718b0 / FUN_140b71780, the candidate line when it is empty); a mentor
    /// candidate (4) or mentee candidate (1) under the level the constants ask for is that notice. Otherwise an open dialog is closed
    /// (returns true), and a closed one is asked from the server (Mentor u8 9); the dialog opens on its answer (CMentoringManager's
    /// ShowMentoring).
    /// </summary>
    public bool GameMenuClick(bool dialogOpen)
    {
        if (Model == null || !Model.HasLocalPlayer) return false;
        if (Event == null || Event.Id == 0) { Notice(Str("s_mentoring_error_season")); return false; }
        if (IsShutdown(ShutdownDialog)) { Notice(Model.Tables.Common(0x2f7) ?? ""); return false; }
        byte role = Book?.LocalRole() ?? 0;
        if (role == 3)
        {
            string name = Book.NameB();
            Notice(name.Length == 0 ? Str("s_mentoring_error_mentee_none_candidate") : Fmt("s_mentoring_error_mentee_none_mentee", Model.ShownName(name)));
            return false;
        }
        if (role == 6)
        {
            string name = Book.NameA();
            Notice(name.Length == 0 ? Str("s_mentoring_error_mentor_none_candidate") : Fmt("s_mentoring_error_mentor_none_mentor", Model.ShownName(name)));
            return false;
        }
        uint level = (uint)Model.Player.Level;
        if (role == 4 && level < Model.Tables.MentorRequireLevel) { Notice(Str("s_mentoring_error_mentor_candidate_level")); return false; }
        if (role == 1 && level < Model.Tables.MenteeRequireLevel) { Notice(Str("s_mentoring_error_mentee_candidate_level")); return false; }
        if (dialogOpen) return true;
        Send(MentoringRequest.Load());
        return false;
    }

    /// <summary>OnLoadComplete (@0x140e5e3b0): UIDialog's, then <see cref="Refresh"/>.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Refresh();
    }

    /// <summary>vfunc_67 (@0x140e5e380): UIDialog's close, then the invite dialog (0x4f4c) closed (the HUD's Unloaded handler).</summary>
    public override void Close()
    {
        ClosePage();
        base.Close();
    }

    /// <summary>Refresh (@0x140e5e8e0): the role's tabs (GetTabs) given to the tab bar (SetTabs).</summary>
    public void Refresh() => SetTabs(GetTabs(Book?.LocalRole() ?? 0));

    /// <summary>
    /// GetTabs (@0x140e5f0a0), by CMentoringManager's role (FUN_140b71580): 1 mentee register + buff, 4 mentor register + buff, 2 mentee +
    /// reward + mission + buff, 5 mentor + buff, any other none.
    /// </summary>
    public static string[] GetTabs(int role) => role switch
    {
        1 => new[] { MenteeRegisterPage, BuffPage },
        4 => new[] { MentorRegisterPage, BuffPage },
        2 => new[] { MenteePage, RewardPage, MissionPage, BuffPage },
        5 => new[] { MentorPage, BuffPage },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// SetTabs (@0x140e5ee20): m_tabs cleared; with the m_tab bar, each known page added ({page, label}, AddItem), vfunc_24(1),
    /// the first tab selected; then the counts. The client never empties the bar's provider before adding, so a second Refresh on
    /// an open dialog doubles its tabs; here the provider is emptied first (only the client's first pass is ever seen right).
    /// </summary>
    void SetTabs(string[] names)
    {
        tabs.Clear();
        if (Host?.Entity != null && Host.Child("m_tab") is { } bar)
        {
            var dp = Host.Get(bar, "dataProvider");
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
            foreach (var name in names)
            {
                if (Array.IndexOf(Pages, name) < 0) continue;
                if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(("page", name), ("label", Label(name))));
                tabs.Add(name);
            }
            Host.Invoke(bar, "invalidate");
            Host.Invoke(bar, "validateNow");
            Host.Set(bar, "selectedIndex", 0);
        }
        UpdateCounts();
    }

    /// <summary>UpdateCounts (@0x140e5ec30): with the dialog's script, setTabCount(page, its count) for each tab.</summary>
    public void UpdateCounts()
    {
        if (Host?.Entity == null) return;
        foreach (var t in tabs) Host.Invoke(Host.Entity, "setTabCount", t, PageCount(t));
    }

    /// <summary>Count (@0x140e5e940): the counts of the role's pages added up (the game menu's mentoring badge).</summary>
    public int Count()
    {
        int n = 0;
        foreach (var t in GetTabs(Book?.LocalRole() ?? 0)) n += PageCount(t);
        return n;
    }

    /// <summary>Notify (@0x140e5eba0): the counts, the open page's vfunc_9, the game menu's mentoring count.</summary>
    public void Notify()
    {
        UpdateCounts();
        if (Page != null && pageClip != null) RefreshOpenPage();
        MenuCountChanged?.Invoke();
    }

    /// <summary>OnPacket (@0x140e5f330), Mentoring 0x10a: modes 10 and 11 call <see cref="Notify"/>; OnUpdate (@0x140e5f300), the daily
    /// reset 0x10b, always.</summary>
    public void OnMentoringPacket(int mode)
    {
        if (mode is 10 or 11) Notify();
    }

    /// <summary>RefreshPage (@0x140e5ea50): the open mentor page's mentee rows (FUN_140c71ce0) or the open mentee page's mentor
    /// (RefreshMenteePage).</summary>
    public void RefreshPage()
    {
        if (Page == null || pageClip == null) return;
        if (Page == MentorPage) RefreshMentees();
        else if (Page == MenteePage) RefreshMenteePageClip();
    }

    public override void OnStreamerModeChanged() => RefreshPage();

    /// <summary>
    /// vfunc_28 (@0x140e5e520), after UIDialog's: onAddPage opens the named page (m_page, vfunc_1), onRemovePage closes it (vfunc_2,
    /// m_page = 0), each answered even for an unknown name; onClickShop toggles the mentee (roles 1, 2: tab 6) or mentor (4, 5: tab 7)
    /// coin shop and is left unanswered; else the open page's vfunc_5.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onAddPage", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 } && Array.IndexOf(Pages, Rt.ToString(args[0])) is int i and >= 0)
            {
                Page = Pages[i];
                OpenPage();
            }
            return true;
        }
        if (name.Equals("onRemovePage", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 } && Array.IndexOf(Pages, Rt.ToString(args[0])) >= 0) ClosePage();
            return true;
        }
        if (name.Equals("onClickShop", StringComparison.OrdinalIgnoreCase))
        {
            if (Model != null && Model.HasLocalPlayer)
            {
                switch (Book?.LocalRole() ?? 0)
                {
                    case 1: case 2: ToggleShopTab(6); break;
                    case 4: case 5: ToggleShopTab(7); break;
                }
            }
            return false;
        }
        return Page != null && PageCallback(name, args);
    }

    /// <summary>vfunc_45 (@0x140e5e3e0): UIObject's, then the open page's vfunc_3 (the mission page's getTabTooltip).</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        var d = base.GetUserData(name, args);
        if (d != null) return d;
        if (Page == MissionPage && pageClip != null && name == "getTabTooltip") return TabTooltip(args);      // CString operator==, case sensitive
        return null;
    }

    /// <summary>vfunc_49 (@0x140e5e470): the open page's vfunc_4 (the mission page's guide / menteeCoin tooltips).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args) => Page == MissionPage && pageClip != null ? MissionTooltip(args) : null;

    /// <summary>vfunc_o178_11 (@0x140c73ef0), the quest listener's mentoring (type 7) quest event, while the mission page is open: a quest
    /// of the selected day lists that day again; the dialog's counts and the day counts are set again.</summary>
    public void OnQuestUpdated(int id)
    {
        if (IsClosed || Page != MissionPage || pageClip == null) return;
        if (Table?.Quest(id) is not { Type: 7 } q) return;      // the dispatcher calls slot 11 for type 7 quests only
        int day = SelectedDay();
        if (q.MentoringOpeningDay != day) return;
        UpdateMissionList(day);
        UpdateCounts();
        UpdateDayCounts();
    }

    // ---- the pages: UIMentoringPage and its seven kinds ----

    /// <summary>vfunc_7 of each page: its tab label.</summary>
    string Label(string page) => page switch
    {
        MenteeRegisterPage => Str("s_mentoring_tab_register_mentee"),
        MentorRegisterPage => Str("s_mentoring_tab_register_mentor"),
        MenteePage => Str("s_mentoring_tab_mentee"),
        MentorPage => Str("s_mentoring_tab_mentor"),
        RewardPage => Str("s_mentoring_tab_reward"),
        MissionPage => Str("s_mentoring_tab_mission"),
        BuffPage => Str("s_mentoring_tab_buff"),
        _ => "",
    };

    /// <summary>vfunc_8 of each page: the reward page's 1 while the attend coin can be taken (@0x140e632b0), the mentee page's mentor
    /// count (@0x140c6f160), the mission page's complete quests (@0x140c73fe0); 0 for the rest (UIMentoringPage's).</summary>
    int PageCount(string page) => page switch
    {
        RewardPage => Book != null && Book.AttendAvailable() ? 1 : 0,
        MenteePage => Book?.MentorCount ?? 0,
        MissionPage => CompleteCount(-1),
        _ => 0,
    };

    /// <summary>
    /// UIMentoringPage::vfunc_1 (@0x140c74b00, uimentoringmentorpage.cpp:728): the owner's script, its m_currentTab the page's script
    /// (none, no page); then the page's own open.
    /// </summary>
    void OpenPage()
    {
        pageClip = Host?.Entity == null ? null : Host.Get(Host.Entity, "m_currentTab");
        if (Rt.IsNullish(pageClip)) { pageClip = null; return; }
        switch (Page)
        {
            case RewardPage: RefreshReward(); break;                                       // vfunc_1 @0x140e63100: OnInit (@0x140e62310)
            case BuffPage: OpenBuffPage(); break;                                          // @0x140c6e410
            case MenteePage: RefreshCoin(false); RefreshMenteePageClip(); break;           // @0x140c6ec00
            case MentorPage: RefreshCoin(true); RefreshMentees(); break;                   // @0x140c71780
            case MissionPage: OpenMissionPage(); break;                                    // @0x140c73590
        }
    }

    /// <summary>vfunc_2 of the open page (@0x140c74c70; the mission page's @0x140c73730 also drops the quest listener) and m_page = 0.</summary>
    void ClosePage()
    {
        pageClip = null;
        Page = null;
    }

    /// <summary>vfunc_9 of the open page: the reward page's Refresh (@0x140e62cc0), the mentee and mentor pages' coin lines
    /// (@0x140c6ea90, @0x140c71610); the others none.</summary>
    void RefreshOpenPage()
    {
        switch (Page)
        {
            case RewardPage: RefreshReward(); break;
            case MenteePage: RefreshCoin(false); break;
            case MentorPage: RefreshCoin(true); break;
        }
    }

    /// <summary>vfunc_5 of the open page.</summary>
    bool PageCallback(string name, object[] args)
    {
        switch (Page)
        {
            case MenteePage:
            case MentorPage:
                return PeoplePageCallback(Page == MentorPage, name, args);
            case MenteeRegisterPage:
            case MentorRegisterPage:
                if (!name.Equals("onRegister", StringComparison.OrdinalIgnoreCase)) return false;
                OnRegister(Page == MentorRegisterPage);
                return true;
            case MissionPage:
                if (name.Equals("onChangeOpeningDay", StringComparison.OrdinalIgnoreCase))
                {
                    if (args is { Length: > 0 }) UpdateMissionList(Rt.ToInt32(args[0]) + 1);
                }
                else if (name.Equals("onReceiveItem", StringComparison.OrdinalIgnoreCase))
                {
                    if (args is { Length: > 0 }) Send(new QuestMentoringRewardRequest((int)Rt.ToUint32(args[0])));
                }
                return false;      // vfunc_5 @0x140c73ca0 returns 0 after either
        }
        return false;
    }

    // ---- reward page (uimentoringrewardpage.cpp) ----

    /// <summary>
    /// ASMentoringRewardPage::Refresh (@0x140e62cc0): with the three attend coins, m_benefitDesc s_mentoring_reward_coin_desc(the
    /// three), m_coin the coin of the attend level (unsigned clamp to 0-2), the receive button enabled and the three effects shown while the coin can be
    /// taken. OnInit (@0x140e62310) wires m_receiveButton to OnReward.
    /// </summary>
    void RefreshReward()
    {
        if (pageClip == null) return;
        if (Host.Child("m_receiveButton", pageClip) is { } button && !listened.Contains(button))
        {
            listened.Add(button);
            Listen(button, OnReward);
        }
        var coins = Config?.AttendRewardCoins;
        if (coins is not { Count: 3 } || Book == null) return;
        Host.SetChildText("m_benefitDesc", Fmt("s_mentoring_reward_coin_desc", coins[0], coins[1], coins[2]), pageClip as AsDisplayObject);
        if (Host.Child("m_coin", pageClip) is { } coin) Host.Set(coin, "text", Dec(coins[AttendCoinIndex(Book.AttendLevel())]));
        bool available = Book.AttendAvailable();
        if (Host.Child("m_receiveButton", pageClip) is { } b) Host.Set(b, "enabled", available);
        for (int i = 1; i <= 3; i++)
            if (Host.Child("m_effect" + i, pageClip) is { } e) Host.SetVisible(e, available);
    }
    readonly HashSet<object> listened = new(ReferenceEqualityComparer.Instance);

    /// <summary>Refresh's coin index: Clamp&lt;unsigned&gt;((unsigned&amp;)level, 0, 2), so a negative attend level is a large unsigned
    /// value and takes the last coin.</summary>
    public static int AttendCoinIndex(int level) => (int)Math.Min((uint)level, 2u);

    /// <summary>OnReward (@0x140e63000): Mentor mode 0, the attend reward.</summary>
    void OnReward() => Send(MentoringRequest.Reward());

    void Listen(object target, Action a)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("mentoring click", a); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    // ---- buff page (uimentoringbuffpage.cpp) ----

    /// <summary>UIMentoringBuffPage::vfunc_1 (@0x140c6e410): the mentoring buff's level 1 tooltipDescription split at "\n"
    /// (FUN_14025a680), its first seven lines in m_benefitDesc0..6 (an empty line past the end).</summary>
    void OpenBuffPage()
    {
        string desc = Model?.Tables.AdditionalDescription(BuffId, 1, "tooltipDescription") ?? "";
        var lines = desc.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < 7; i++)
            if (Host.Child("m_benefitDesc" + i, pageClip) is { } text) Host.Set(text, "text", i < lines.Length ? lines[i] : "");
    }

    // ---- mentee and mentor pages (uimentoringmenteepage.cpp, uimentoringmentorpage.cpp) ----

    /// <summary>The coin lines: ASMentoringMenteePage::Refresh (@0x140c6ea90) and ASMentoringMentorPage::Refresh (@0x140c71610),
    /// m_coin s_mentoring_coin_info(the valid count, the role's daily coin cap).</summary>
    void RefreshCoin(bool mentor)
    {
        if (pageClip == null || Config == null || Book == null) return;
        uint cap = mentor ? Config.MaxMentorDailyRewardCoin : Config.MaxMenteeDailyRewardCoin;
        if (Host.Child("m_coin", pageClip) is { } coin) Host.Set(coin, "text", Fmt("s_mentoring_coin_info", (uint)Book.ValidCount(), cap));
    }

    /// <summary>
    /// RefreshMenteePage (@0x140c6f190): m_mentor set from the first entry (SetMenteeData); m_searchMovie shown with no entry (its
    /// m_desc s_mentoring_tab_mentee_search_desc), m_search the same, m_notifyMovie and m_mentor shown with one, m_effect with a
    /// request; setCount(the requests).
    /// </summary>
    void RefreshMenteePageClip()
    {
        if (pageClip == null || Book == null) return;
        SetUserRow("m_mentor", Book.GetMentee(0), null);
        bool none = Book.MenteeCount == 0;
        if (Host.Child("m_searchMovie", pageClip) is { } search)
        {
            Host.SetVisible(search, none);
            Host.SetChildText("m_desc", Str("s_mentoring_tab_mentee_search_desc"), search as AsDisplayObject);
        }
        if (Host.Child("m_search", pageClip) is { } button) Host.SetVisible(button, none);
        if (Host.Child("m_notifyMovie", pageClip) is { } notify) Host.SetVisible(notify, !none);
        if (Host.Child("m_mentor", pageClip) is { } mentor) Host.SetVisible(mentor, !none);
        if (Host.Child("m_effect", pageClip) is { } effect) Host.SetVisible(effect, Book.MentorCount != 0);
        Host.Invoke(pageClip, "setCount", Book.MentorCount);
    }

    /// <summary>
    /// FUN_140c71ce0: m_mentee1..3 set from the entries 0..2 (FUN_140c71ee0), each shown while there is a mentee; m_searchMovie
    /// shown with none (m_desc s_mentoring_tab_mentor_search_desc); m_search shown under three mentees.
    /// </summary>
    void RefreshMentees()
    {
        if (pageClip == null || Book == null) return;
        bool any = Book.MenteeCount != 0;
        for (int i = 0; i < 3; i++) SetUserRow("m_mentee" + (i + 1), Book.GetMentee(i), any);
        if (Host.Child("m_searchMovie", pageClip) is { } search)
        {
            Host.SetVisible(search, !any);
            Host.SetChildText("m_desc", Str("s_mentoring_tab_mentor_search_desc"), search as AsDisplayObject);
        }
        if (Host.Child("m_search", pageClip) is { } button) Host.SetVisible(button, Book.MenteeCount < 3);
    }

    /// <summary>
    /// SetMenteeData (@0x140c6f7a0) / FUN_140c71ee0: the row clip's setData with the entry's {iconPath (the profile picture), isOnline,
    /// name, extra s_mentoring_user_info(level, job name), charName, charSN} or null; the mentor page also shows the clip
    /// (<paramref name="visible"/>). SetMenteeData reads the first entry whatever row it fills (it overwrites its argument).
    /// </summary>
    void SetUserRow(string clipName, MentorEntry e, bool? visible)
    {
        if (Host.Child(clipName, pageClip) is not { } clip) return;
        object data = null;
        if (e != null)
            data = Host.Obj(("iconPath", ProfilePath(e.C, e.Guild ?? "")), ("isOnline", e.Online), ("name", ShownName(e.Name, false)),
                ("extra", Fmt("s_mentoring_user_info", e.Level, Model.Tables.JobNameOrEmpty(e.Y))), ("charName", e.Name ?? ""),
                ("charSN", Dec(e.C)));
        Host.Invoke(clip, "setData", data);
        if (visible is { } v) Host.SetVisible(clip, v);
    }

    /// <summary>
    /// UIMentoringMenteePage::vfunc_5 (@0x140c6ecf0) / UIMentoringMentorPage::vfunc_5 (@0x140c71870): onOpenInviteMenteePage (content
    /// 0x42) / onOpenInviteMentoPage (0x41) shut down gives notice 0x2f7, else the invite dialog's mentor / mentee search page;
    /// onPartyRequest the party invite of the name (left unanswered); OnPopupMenu the character popup at x, y of the name and serial.
    /// </summary>
    bool PeoplePageCallback(bool mentorPage, string name, object[] args)
    {
        if (name.Equals(mentorPage ? "onOpenInviteMentoPage" : "onOpenInviteMenteePage", StringComparison.OrdinalIgnoreCase))
        {
            if (IsShutdown(mentorPage ? ShutdownInviteMentee : ShutdownInviteMentor)) Notice(Model?.Tables.Common(0x2f7) ?? "");
            else OpenInvite(mentorPage);
            return true;
        }
        if (name.Equals("onPartyRequest", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) PartyInvite(RealName(Rt.ToString(args[0])));
            return false;
        }
        if (name.Equals("OnPopupMenu", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 3 })
            {
                float x = (float)Rt.ToNumber(args[0]), y = (float)Rt.ToNumber(args[1]);
                string who = RealName(Rt.ToString(args[2]));
                long serial = (long)Ms2.Formats.World.ReservedWords.ParseUInt64(Rt.ToString(args[3]));      // FUN_140718350
                PopupMenu(x, y, who, serial);
            }
            return true;
        }
        return false;
    }

    // ---- register pages (uimentoringmenteeregisterpage.cpp, uimentoringmentorpage.cpp:328) ----

    /// <summary>
    /// UIMentoringMentorRegisterPage::vfunc_5 (@0x140c72a80) / UIMentoringMenteeRegisterPage::vfunc_5 (@0x140c70540), onRegister: with a
    /// local player, the yes/no box s_mentoring_mentor_register_warn / s_mentoring_mentee_register_warn(the event's begin and end
    /// year, month, day in local time, the player's name) with the value words replaced, not answered by Enter; its SendMentor
    /// (@0x140c72f10) / SendMentee (@0x140c709d0) sends Mentor mode 8 / 4 on button 0.
    /// </summary>
    void OnRegister(bool mentor)
    {
        if (Model == null || !Model.HasLocalPlayer) return;
        var begin = MsTime.LocalTm(Event?.BeginTime ?? 0);
        var end = MsTime.LocalTm(Event?.EndTime ?? 0);
        string player = Model.ShownName(Model.Player.Name);
        string msg = Fmt(mentor ? "s_mentoring_mentor_register_warn" : "s_mentoring_mentee_register_warn",
            begin.Year, begin.Month, begin.Day, end.Year, end.Month, end.Day, player);
        msg = Model.Tables.ReservedWords?.ReplaceValueWords(msg, player) ?? msg;
        var box = MessageBoxQueue.CreateWithCallback(msg, 1, (button, _) =>
        {
            if (button == 0) Send(mentor ? MentoringRequest.AssignMentor() : MentoringRequest.AssignMentee());
            return true;
        });
        box.EnterAllowed = false;      // FUN_141a024a0(0)
        ShowBox(box);
    }

    // ---- mission page (uimentoringmentorpage.cpp:466-727) ----

    /// <summary>
    /// UIMentoringMissionPage::vfunc_1 (@0x140c73590): with the mission start time, the day (0-6) is the first whose next day's
    /// midnight is still ahead (else 6), setDay(day + 1) (the movie selects it, which lists it); then the day counts.
    /// </summary>
    void OpenMissionPage()
    {
        long start = MissionStartTime();
        if (start != 0)
        {
            long now = Now();
            int day = -1;
            for (int i = 0; i < 7; i++)
                if (now < TruncateToDay(start + (i + 1) * 86400L)) { day = i; break; }
            if (day == -1) day = 6;
            Host.Invoke(pageClip, "setDay", day + 1);
        }
        UpdateDayCounts();
    }

    /// <summary>CMsTime::TruncateToDay: the local midnight of the time.</summary>
    static long TruncateToDay(long t)
    {
        var tm = MsTime.LocalTm(t);
        return t - (tm.Hour * 3600 + tm.Minute * 60 + tm.Second);
    }

    /// <summary>
    /// vfunc_3 (@0x140c73790), getTabTooltip(day): that day's midnight after the start; still ahead, the text tooltip
    /// s_mentoring_remain_time_from_day(the time left) (no align).
    /// </summary>
    IDictionary<string, object> TabTooltip(object[] args)
    {
        if (args is not { Length: > 0 }) return null;
        int day = ParseInt(Rt.ToString(args[0]));      // atoi
        long tDay = TruncateToDay(MissionStartTime() + day * 86400L);
        long now = Now();
        if (tDay <= now) return null;
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(Fmt("s_mentoring_remain_time_from_day", BuffTooltip.FormatTimeSpan(Model.Tables, tDay - now, true, true, true, true))))
            return null;
        return tip;
    }

    static int ParseInt(string s)
    {
        int i = 0, sign = 1, v = 0;
        s ??= "";
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') { v = unchecked(v * 10 + (s[i] - '0')); i++; }
        return sign * v;
    }

    /// <summary>
    /// vfunc_4 (@0x140c739c0): the type and quest id; with the quest's data and a local player, "guide" the exp reward grouped
    /// (FUN_1409404f0) and "menteeCoin" the mentee coin reward grouped (FUN_140763e10), each with align 1.
    /// </summary>
    IDictionary<string, object> MissionTooltip(object[] args)
    {
        if (args is not { Length: > 1 }) return null;
        string type = Rt.ToString(args[0]);
        int id = (int)Rt.ToUint32(args[1]);
        if (Table?.Quest(id) is not { } q || Model == null || !Model.HasLocalPlayer) return null;
        string text;
        if (type == "guide") text = NumberText.Group(Exp(q).ToString(CultureInfo.InvariantCulture));
        else if (type == "menteeCoin") text = AchieveTexts.Group(Table.Rewards.MenteeCoin(q));
        else return null;
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(text)) return null;
        tip.SetTooltipAlign(1);
        return tip;
    }

    long Exp(QuestData q) => Table.Rewards.Exp(q, new QuestRewards.Context(Model.Player.Level, 0));      // FUN_140761ba0(id, 1)

    /// <summary>
    /// UpdateMissionList (@0x140c74450): m_missionList's provider cleared (FUN_1422dd1d0), a row (SetMissionData) added for each of the
    /// day's quests the character has, vfunc_24(true).
    /// </summary>
    void UpdateMissionList(int day)
    {
        if (pageClip == null || Host.Child("m_missionList", pageClip) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        foreach (var id in MissionIds(day))
        {
            if (State?.Get((int)id) is not { } rec) continue;
            var row = MissionRow(rec);
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj((row ?? new List<(string, object)>()).ToArray()));
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>
    /// SetMissionData (@0x140c74170): with the quest's data and a local player, {id, icon (the mentoring icon), desc (the first summary
    /// line, #5c2b00 made #000000), satisfied (complete), completed (rewarded), exp}; null (an empty row) otherwise.
    /// </summary>
    List<(string, object)> MissionRow(Ms2.Quest.QuestRecord rec)
    {
        if (Table?.Quest(rec.Id) is not { } q || Model == null || !Model.HasLocalPlayer) return null;
        string desc = (Table.QuestSummary(rec.Id, 0, State) ?? "").Replace("#5c2b00", "#000000", StringComparison.Ordinal);
        return new List<(string, object)>
        {
            ("id", (uint)rec.Id), ("icon", q.MentoringIcon ?? ""), ("desc", desc), ("satisfied", rec.Complete ? 1 : 0),
            ("completed", rec.IsRewarded ? 1 : 0), ("exp", (double)Exp(q)),
        };
    }

    /// <summary>GetSelectedDay (@0x140c74660): the page's m_tab selected index + 1, 0 without it.</summary>
    int SelectedDay()
    {
        if (pageClip == null || Host.Child("m_tab", pageClip) is not { } tab) return 0;
        return Rt.ToInt32(Host.Get(tab, "selectedIndex")) + 1;
    }

    /// <summary>GetMissionStartTime (@0x140c74720): the start time of the first mission quest the character has, else 0.</summary>
    long MissionStartTime()
    {
        foreach (var id in MissionIds(-1))
            if (State?.Get((int)id) is { } rec) return rec.StartTime;
        return 0;
    }

    /// <summary>GetMissionIds (@0x140c74850): the event's quest ids that have data, of the opening day (-1 any day).</summary>
    public IEnumerable<uint> MissionIds(int day)
    {
        if (Event == null) yield break;
        foreach (var id in Event.Ids)
        {
            if (Table?.Quest((int)id) is not { } q) continue;
            if (day != -1 && q.MentoringOpeningDay != day) continue;
            yield return (uint)q.Id;
        }
    }

    /// <summary>vfunc_8 (@0x140c73fe0) with -1 / vfunc_10 (@0x140c740a0) with a day: the mission quests IsQuestComplete holds for (a record
    /// in progress with its conditions met).</summary>
    int CompleteCount(int day)
    {
        int n = 0;
        foreach (var id in MissionIds(day))
            if (State?.Get((int)id) is { IsActive: true, Complete: true }) n++;
        return n;
    }

    /// <summary>UpdateDayCounts (@0x140c74970): setCount(i, day i + 1's complete count) for the seven days.</summary>
    void UpdateDayCounts()
    {
        if (pageClip == null) return;
        for (int i = 0; i < 7; i++) Host.Invoke(pageClip, "setCount", i, CompleteCount(i + 1));
    }
}
