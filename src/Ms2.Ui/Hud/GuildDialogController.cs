using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Net.Packets;
using ReservedWords = Ms2.Formats.World.ReservedWords;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the guild dialog, UIGuildDialog (client/ms2/uiguilddialog.cpp; UI id 0x4e4f), for its movie uiguilddialog.
/// The state is <see cref="GuildBook"/> (CGuildManager). Outside a guild: the Join page (the search by propensity or by
/// name, the join requests and their cancel, this character's requests) and the Create page (the create box). In a guild:
/// the Info and Member pages, the accept page (the requests sent to the guild), the leave and disband boxes, the member
/// management (the invite, expel, grade and master change, the notice, the own memo, the propensity and the search flag), the grade edit (OnChangeGrade) and the rank buttons (the ranking dialog 0x4f24 and the web browser 0x4e6a are
/// events: neither is in this client).
/// The pages are made on first use (EnsurePageCreated) and laid on the movie root.
/// The other in-guild pages (House, Storage, Raid, ChampionShip, ChampionShipHistroy) are made on first use
/// (CreateHousePage and the following). The event buttons follow the 0x8a handler FUN_141968140 (modes 0x76/0x77, <see cref="UpdateEventButtons"/>),
/// the game menu's notify count follows the requests for the guild (UIGameMenuDialog::FUN_1419381c0, <see cref="GuildBook.GameMenuGuildRefresh"/>)
/// and the tab and member sort are kept in the character's settings file (vfunc_54 / vfunc_53, <see cref="LoadSettings"/>).
/// </summary>
public sealed class GuildDialogController : UiController, IMessageBoxListener
{
    /// <summary>The blocked action of OnClickCreateGuild (uiguilddialog.cpp:737).</summary>
    public const int CreateGuildAction = 7;
    public override string Movie => "uiguilddialog";
    protected override bool TweenEnabled => true;   // UIGuildDialog ctor: SetTweenEnabled(1) (uiguilddialog.cpp:279)
    protected override string EntityMethod => "showGuildDialog";
    /// <summary>GetTypeName (@0x1419625d0).</summary>
    public override string TypeName => "GuildDialog";

    /// <summary>The UI id (eUIClassID 0x4e4f).</summary>
    public const int UiId = 0x4e4f;
    /// <summary>IsFeatureEnabled(0x110): the championship icon of OnLoadComplete.</summary>
    public const int ChampionshipFeature = 0x110;
    /// <summary>The search page's rows (FUN_14196d0c0: 9 a page).</summary>
    public const int SearchPageSize = 9;

    public GuildBook Book { get; }

    int tab;                    // m_nTab (0 in the ctor)
    ImportedIndex importedTab, importedSort;    // ours: indices of a file replaced while the dialog is up
    int searchPage = 1;         // m_nSearchPage (1 in the ctor)
    int acceptPage = 1;         // m_nAcceptPage (1 in the ctor)
    object createPage;          // m_createPage
    object joinPage;            // m_joinPage
    object infoPage;            // m_infoPage
    object memberPage;          // m_memberPage
    object acceptRequestPage;   // m_acceptRequestPage
    object skillPage;           // m_skillPage
    object skillPage2;          // m_skillPage2
    object eventPage;           // m_eventPage
    object managePage;          // m_managePage
    object housePage;           // m_housePage
    object storagePage;         // m_storagePage
    object raidPage;            // m_raidPage
    object championshipPage;    // m_championshipPage
    object pvpHistoryPage;      // m_pvpHistoryPage
    bool loadingSeasons;        // m_bLoading: the season rows wait for the page's first info
    object eventVsGame;         // m_eventVsGame
    object eventRegisterButton, eventUnregisterButton, eventImageArea, eventLoader;   // m_button368, m_button378, m_eventImageArea, m_eventLoader
    /// <summary>m_requests (a multimap of the tick an open event stops being shown → the event id): kept in key order, equal keys in the order added.</summary>
    readonly List<(uint Expire, int Id)> requests = new();
    readonly SortedSet<int> activeSkills = new();   // m_1b0
    readonly List<int> personalActive = new();   // m_1c0: the personal skills whose own effect runs, in id order (a list: the per-frame walk allocates nothing)
    readonly Dictionary<int, int> lastPersonalRemain = new();   // the seconds UpdatePersonalSkillInfo last pushed per skill
    long lastSkillInfoSecond = long.MinValue;       // the server second UpdateSkillInfo last pushed
    int memberSort;             // m_nMemberSort (0 in the ctor)
    string masterTarget = "";   // m_strName: the member the changeMaster box names
    string expelTarget = "";    // m_strDesc: the member the expelMember box names

    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>CGuildXmlData::GetLevelByExp.</summary>
    public Func<int, int> LevelByExp = _ => 0;
    /// <summary>Client::Constants GuildCreatePrice, GuildNameLengthMin, GuildNameLengthMax.</summary>
    public Func<int> CreatePrice = () => 1000, NameLengthMin = () => 2, NameLengthMax = () => 10;
    /// <summary>The local player's name (PCBase vfunc_77), or null without a local player.</summary>
    public Func<string> PlayerName = () => null;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>FUN_141028be0(character id, code, 1, ""): the member's profile picture, the card of the master and expel boxes.</summary>
    public Func<long, string, string> ProfileImagePath = (_, _) => "";
    /// <summary>CStringTable::FUN_141811980(6, job): the job name; (3, map): the map name.</summary>
    public Func<int, string> JobName = id => id.ToString(), MapName = id => id.ToString();
    /// <summary>GetServerTime (seconds).</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The local player's character id (PCBase FUN_141656a80), or null without one.</summary>
    public Func<long?> PlayerCharId = () => null;
    /// <summary>FUN_141028be0(charId, code, 1, ""): the profile image path.</summary>
    public Func<long, string, string> ImagePath = (_, _) => "";
    /// <summary>FUN_141029590(guildId, code, "", "") (ugcimagepath.cpp:488): the guild mark image path (the downloaded file, else
    /// the no-guild image). Empty: no path known, the mark is left as it is.</summary>
    public Func<long, string, string> GuildMarkPath = (_, _) => "";
    /// <summary>CWebBrowserService::ExpandUrlPrefix (@0x141b794e0): the address of a "api:" text; null when the server sent no web api
    /// address (the request is then not made).</summary>
    public Func<string, string> ExpandWebUrl = _ => null;
    /// <summary>The GET of RequestHistoryGuildMarkToWeb (@0x141976b60, CWinHttpClient): the address, then the answer body to the callback
    /// (any thread, once); a failed request never calls it.</summary>
    public Action<string, Action<string>> WebGet = (_, _) => { };
    /// <summary>CUgcManager::OpenGuildMarkUpload (@0x14187ffe0), the "OnChangeMark" call (:761).</summary>
    public Action OpenGuildMarkUpload;
    /// <summary>CGuildXmlData::GetAccumExp and GetMaxLevel.</summary>
    public Func<int, int> AccumExp = _ => 0;
    public Func<int> MaxLevel = () => 0;
    /// <summary>FUN_140763e10: a number with the thousands separators.</summary>
    public Func<long, string> GroupText = n => Ms2.Ui.NumberText.Group(n.ToString());
    /// <summary>Client::Constants guildDonateMeso.</summary>
    public Func<int> DonateMeso = () => 10000;
    /// <summary>CReservedWordTable::ReplaceValueWords.</summary>
    public Func<string, string> ReplaceValueWords = s => s;
    /// <summary>CStringTable::FUN_141812290(effectId, level, tag): an additional effect's "name" or "tooltipDescription".</summary>
    public Func<uint, ushort, string, string> EffectText = (_, _, _) => "";
    /// <summary>The icon of an additional effect's level (SkillDataTableCli::FUN_140aafef0 then AdditionalLevelData::GetIcon); null without the row.</summary>
    public Func<uint, ushort, string> EffectIcon = (_, _) => null;
    /// <summary>FormatTimeSpan(CTimeSpan(seconds), true, true, true, false) (timeutil.cpp:371): days, hours and minutes.</summary>
    public Func<long, string> TimeSpanText = _ => "";

    /// <summary>The event table (CGuildXmlData's GuildEvent rows).</summary>
    public GuildEventTable Events;
    /// <summary>CStringTable::FUN_141811980(table, id): the string of a numbered table (3 = mapName, 0x26 = GuildEventDesc); "" when unknown.</summary>
    public Func<int, long, string> StringTableText = (_, _) => "";
    /// <summary>CFieldDataCli::Find(mapCode)->vfunc_2: the field's capacity, null when the field is unknown.</summary>
    public Func<int, int?> FieldCapacity = _ => null;
    /// <summary>GetTickCountMs2.</summary>
    public Func<uint> TickCount = () => (uint)Environment.TickCount64;

    /// <summary>FUN_14151f200: the box on show closes before the use box shows (uiguilddialog.cpp:1105).</summary>
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>FUN_140d73c60: show a message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    /// <summary>The guild each of the dialog's tagged questions was asked in, by tag.</summary>
    readonly Dictionary<string, long> askedInGuild = new();

    /// <summary>The text of a question about the whole guild. On a phone its button is as large as its neighbours: the question names the guild first.</summary>
    string AboutGuild(int common) => CoversStage && Ms2.Formats.Options.StreamerMode.GuildName(Book.GuildName, IsStreamerMode) is { Length: > 0 } name
        ? PlayerText.Escape(name) + "\n\n" + Common(common) : Common(common);

    /// <summary>Shows a question about the character's guild. A yes counts for that guild only: the client keeps no guild with its box,
    /// so a box left open while the character leaves and joins another guild would break up, leave or change the new one.</summary>
    void AskInGuild(MessageBoxData box)
    {
        long guild = Book.GuildId;
        if (box.Callback is { } answer) box.Callback = (n, b) => InOtherGuild(guild) || answer(n, b);
        else askedInGuild[box.Extra] = guild;
        ShowBox(box);
    }

    /// <summary>Asks before something is paid for. The request names no price and the server takes the one of that moment, so a yes to
    /// a price that changed while the question was open (somebody else raised the skill, a sale ended) asks again with the new one.
    /// The original sends it.</summary>
    void AskPrice(Func<MessageBoxData> question, Action pay)
    {
        if (question() is not { } box) return;
        box.Callback = (n, _) =>
        {
            if (n != 0) return true;
            if (question() is { } now && now.Msg != box.Msg) AskPrice(question, pay);
            else pay();
            return true;
        };
        AskInGuild(box);
    }

    /// <summary>The character is in a guild now, and not in the one given.</summary>
    bool InOtherGuild(long guild) => Book.InGuild && Book.GuildId != guild;

    /// <summary>The group type the guild's dungeon button sets (SetGroupType(6), uiguilddialog.cpp:1234-1241).</summary>
    public const int DungeonRoomGroupType = 6;

    /// <summary>
    /// onOpenDungeonDialog (uiguilddialog.cpp:1230-1243): OpenDialog(0x4ebd) on the dungeon room window, then, when it exists,
    /// SetGroupType(6). The host opens it with the group type given; it sets no portal id and no room.
    /// The client's guard FUN_141924630 (@0x141924630, uidialog.cpp:437) is vfunc_55() == 0, "not closed" (vfunc_55 @0x1419247d0 =
    /// m_68 and m_c0 == 2); when true it calls vfunc_68 (close request), and after SetGroupType FUN_141924680 closes the popup and
    /// reopens the dialog. The host's OpenDungeonRoom does the same sequence as one step: it closes an open dungeon room window first,
    /// then opens a fresh one with the group type set.
    /// </summary>
    public Action<int> OpenDungeonRoomDialog;

    /// <summary>CMsgBoxData::SetCharacterInfo (@0x141a022a0) with the member's record (uiguilddialog.cpp:868, :910): the name, the
    /// detail text of string 0xaa0 (level, job name) and the profile picture of the character id and picture code.</summary>
    void SetCharacterCard(MessageBoxData box, GuildMember m)
    {
        if (box == null || m == null) return;
        box.SetCharacterInfo(MemberLabel(m.Name), ClientFormat.Format(Common(0xaa0), m.Level, JobName(m.JobCode)), ProfileImagePath(m.CharId, m.Code));
    }

    /// <summary>OnSearchGuildMasterPopupMenu (uiguilddialog.cpp:1313-1342): the popup 0x4e39 at (x, y) for the master's name
    /// (Unk_PopupMenuInfo(x, y, 3, 0x3f3fe), then FUN_141a7f090 with type 0xd). The search result of that master name
    /// (FindSearchResultByName) gives the master's character id (f50), 0 when no result has it: the client opens the menu all the same.
    /// Its guild id, name and mark (SetGuildInfo) only feed the report data, which the report window here does not read.</summary>
    public event Action<float, float, long, string> PopupRequested;

    /// <summary>OpenUpgradePopup (uiguilddialog.cpp:1182): CUIService::ToggleDialog(0x4f2e), the guild house upgrade dialog
    /// (<see cref="GuildHouseUpgradeDialogController"/>).</summary>
    public event Action UpgradePopupRequested;
    /// <summary>OnGuildMemberPopupMenu (:811): a member's right click, the popup 0x4e39 at (x, y) for the member found by
    /// name (UIPopUpMenu::PopUpMenuFromGuildMember, <see cref="PopupMenuController.OpenForGuildMember"/>).</summary>
    public event Action<float, float, GuildMember> MemberPopupRequested;
    /// <summary>OnAcceptGuildMemeberPopupMenu (:1379): the join request list's right click at the movie position, the character id
    /// (ParseUInt64W of the id text) and the name, for the 0x4e39 menu's FUN_141a7f090.</summary>
    public event Action<float, float, long, string> RequestPopupRequested;
    /// <summary>IsFeatureEnabled(0x3f): the rank buttons open the ranking dialog 0x4f24.</summary>
    public const int RankingDialogFeature = 0x3f;
    /// <summary>IsFeatureEnabled(0x3b): without the dialog, the rank buttons open a maview page.</summary>
    public const int RankPageFeature = 0x3b;
    /// <summary>The page urls of the constructor (:276-278): m_strRankUrl, m_strRealtimeRankUrl, m_strPvpRankUrl.</summary>
    public const string RankUrl = "maview:/Rank/Guild", RealtimeRankUrl = "maview:/Rank/Guild?tp=realtime",
        PvpRankUrl = "maview:/Rank/GuildPVP?tp=realtime";
    /// <summary>The rank buttons with feature 0x3f: UIGameRankingDialog (FUN_140b2d030(0x4f24)) SelectCategory(category, 0)
    /// and OpenDialog(0x4f24); category 1 the guild ranks, 5 the guild PvP ranks.</summary>
    public event Action<int> RankingRequested;
    /// <summary>The rank buttons with feature 0x3b only: OpenRankPage / OpenRealtimeRankPage / OpenPvpRankPage
    /// (@0x141975500 / @0x1419754b0 / @0x141975550), Navigate(url, 1) on the web browser 0x4e6a.</summary>
    public event Action<string> RankPageRequested;

    /// <summary>OnClickOpenMayview (:718), OnOpenGuildRank (:786), OnViewPvpRank (:981): the ranking dialog with feature
    /// 0x3f, else the page with feature 0x3b; each returns 1.</summary>
    bool OpenRanks(int category, string url)
    {
        if (FeatureEnabled(RankingDialogFeature)) RankingRequested?.Invoke(category);
        else if (FeatureEnabled(RankPageFeature)) RankPageRequested?.Invoke(url);
        return true;
    }

    public GuildDialogController(GuildBook book) => Book = book;

    /// <summary>m_nTab.</summary>
    public int Tab => tab;
    /// <summary>m_nSearchPage.</summary>
    public int SearchPage => searchPage;
    /// <summary>The Join page (m_joinPage) once made.</summary>
    public object JoinPage => joinPage;
    /// <summary>The Create page (m_createPage) once made.</summary>
    public object CreatePage => createPage;
    /// <summary>The Info page (m_infoPage) once made.</summary>
    public object InfoPage => infoPage;
    /// <summary>The Member page (m_memberPage) once made.</summary>
    public object MemberPage => memberPage;
    /// <summary>The accept page (m_acceptRequestPage) once made.</summary>
    public object AcceptRequestPage => acceptRequestPage;

    /// <summary>The scripted live run: shows the accept page's page that holds the request of <paramref name="name"/> (as
    /// the page buttons do, seven rows a page) and returns that request's row on it; -1 when no request has the name.</summary>
    public int ShowAcceptRowOf(string name)
    {
        var all = Book.RequestsForGuild;
        for (int i = 0; i < all.Count; i++)
        {
            if (!string.Equals(all[i]?.Name, name, StringComparison.Ordinal)) continue;
            acceptPage = i / 7 + 1;
            OnRequestsForGuild();
            return i % 7;
        }
        return -1;
    }
    /// <summary>m_skillPage.</summary>
    public object SkillPage => skillPage;
    /// <summary>m_skillPage2.</summary>
    public object SkillPage2 => skillPage2;

    /// <summary>m_1c0 (+0x1c0): the personal skills whose own effect runs, for the tests.</summary>
    public IReadOnlyCollection<int> PersonalActiveSkills => personalActive;

    bool NoMovie => Host?.Entity == null;

    /// <summary>The window drawn by the engine; null: the movie's.</summary>
    public IGuildWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };
    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true || base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    /// <summary>What the dialog or one of its pages is told: the movie's method, or the window drawn by the engine, which takes the
    /// same calls.</summary>
    void Tell(object page, string method, params object[] args)
    {
        if (Native != null) Native.Tell(page, method, args);
        else Host.Invoke(page, method, args);
    }

    void UpdateWaiting()
    {
        Native?.SetWaiting(Book.Waiting);
        if (!Book.Waiting) UpdateListed();
    }

    /// <summary>The tick changes with the click; one that was refused, not answered or not sent goes back to what the guild has.</summary>
    void UpdateListed() => Native?.SetListed((byte)Book.PropensityFocus != 0);

    /// <summary>A clip inside a page; the window drawn by the engine has its texts at the page itself.</summary>
    object Inside(string clip, object page) => Native != null ? page : Host.Child(clip, page);

    /// <summary>OnLoadComplete (@0x141961ab0, :371).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Book.SearchRefresh -= OnSearchRefresh;
        Book.SearchRefresh += OnSearchRefresh;
        Book.MyRequestsRefresh -= BuildSearchMy;
        Book.MyRequestsRefresh += BuildSearchMy;
        Book.RequestsForGuildRefresh -= OnRequestsForGuild;
        Book.RequestsForGuildRefresh += OnRequestsForGuild;
        Book.GuildInfoRefresh -= OnGuildInfoRefresh;
        Book.GuildInfoRefresh += OnGuildInfoRefresh;
        Book.VsGameRefresh -= UpdateEventButtons;
        Book.VsGameRefresh += UpdateEventButtons;
        Book.EventsRefresh -= BuildEvents;
        Book.EventsRefresh += BuildEvents;
        Book.HouseRefresh -= SetHouseInfo;
        Book.HouseRefresh += SetHouseInfo;
        Book.NpcRefresh -= SetNpcInfo;
        Book.NpcRefresh += SetNpcInfo;
        Book.StorageRefresh -= UpdateStoragePage;
        Book.StorageRefresh += UpdateStoragePage;
        Book.StorageHistoryRefresh -= UpdateStorageHistory;
        Book.StorageHistoryRefresh += UpdateStorageHistory;
        Book.RaidRefresh -= UpdateRaid;
        Book.RaidRefresh += UpdateRaid;
        Book.ChampionshipRatingRefresh -= UpdateChampionshipRating;
        Book.ChampionshipRatingRefresh += UpdateChampionshipRating;
        Book.PvpHistoryRefresh -= UpdatePvpHistory;
        Book.PvpHistoryRefresh += UpdatePvpHistory;
        Book.PvpSeasonHistoryRefresh -= UpdatePvpSeasonHistory;
        Book.PvpSeasonHistoryRefresh += UpdatePvpSeasonHistory;
        Book.MemberRefresh -= OnMemberRefresh;
        Book.MemberRefresh += OnMemberRefresh;
        Book.MemberRemoved -= OnMemberRemoved;
        Book.MemberRemoved += OnMemberRemoved;
        Book.ExpRefresh -= OnExpRefresh;
        Book.ExpRefresh += OnExpRefresh;
        Book.FundRefresh -= OnFundRefresh;
        Book.FundRefresh += OnFundRefresh;
        Book.SkillsRefresh -= OnSkillsRefresh;
        Book.SkillsRefresh += OnSkillsRefresh;
        Book.PersonalSkillsRefresh -= OnPersonalSkillsRefresh;
        Book.PersonalSkillsRefresh += OnPersonalSkillsRefresh;
        Book.AttendRefresh -= OnAttendRefresh;
        Book.AttendRefresh += OnAttendRefresh;
        Book.GuildNameRefresh -= SetGuildName;
        Book.GuildNameRefresh += SetGuildName;
        Book.GradeRefresh -= RefreshMembersOfGrade;
        Book.GradeRefresh += RefreshMembersOfGrade;
        Book.MarkRefresh -= SetGuildMarkFromCode;
        Book.MarkRefresh += SetGuildMarkFromCode;
        Book.WaitingRefresh -= UpdateWaiting;
        Book.WaitingRefresh += UpdateWaiting;
        UpdateWaiting();
        if (!NoMovie)
        {
            InitializeGuildDialog();
            if (Book.InGuild)
            {
                if (Native != null) Native.PickCategory(tab);
                else if (Host.Child("m_category") is { } bar)
                {
                    Host.Set(bar, "focused", 1);                // SetFocused(1)
                    Host.Set(bar, "selectedIndex", tab);        // SetSelectedIndex(m_nTab)
                    Host.Invoke(bar, "invalidate");             // vfunc_24(1): invalidate, then validateNow
                    Host.Invoke(bar, "validateNow");
                    Host.Invoke(Host.Entity, "onCategoryChange");
                }
            }
            else Book.Search(true);                             // SendGuildMode87(1)
            if (FeatureEnabled(ChampionshipFeature) && Native == null && Host.Child("m_championshipIcon") is { } icon)
                Host.SetVisible(icon, GuildChampionshipOpen() && Book.InGuild);   // IsGuildChampionshipOpen && IsInGuild (uiguilddialog.cpp:395)
        }
        OnRequestsForGuild();                                   // FUN_14196da70: setAcceptMemberCount(the requests' count)
    }

    /// <summary>vfunc_54 (@0x141961e40, uiguilddialog.cpp:408-415): after UIDialog's own, the saved tab (child "Histroy", attribute
    /// lastTabIndex) and member sort (child "History", lastMemberSortindex; both spellings are the client's); a file without them
    /// keeps the values.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        importedTab.Clear();
        importedSort.Clear();
        s.Get("Histroy", "lastTabIndex", ref tab);
        s.Get("History", "lastMemberSortindex", ref memberSort);
    }

    /// <summary>vfunc_53 (@0x141961ec0, :418-431): the category bar's selected index becomes the tab and, once the member page is
    /// made, its sort dropdown's selected index the member sort; then they are written under the same two children as
    /// <see cref="LoadSettings"/> reads. The file is written when the dialog is dragged or closed (UIDialog::vfunc_4).</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        if (ShownTab() is { } shownTab) tab = importedTab.Save(tab, shownTab);
        if (ShownSort() is { } shownSort) memberSort = importedSort.Save(memberSort, shownSort);
        s.Set("Histroy", "lastTabIndex", tab);
        s.Set("History", "lastMemberSortindex", memberSort);
    }

    /// <summary>Ours: a window over the whole stage has no place to save, but its tab and order are kept as the desktop's are, in the
    /// file that has the desktop's place. Without a character's folder they are kept for the session.</summary>
    public override void SaveTransform()
    {
        base.SaveTransform();
        if (Host.Entity == null || !CoversStage && Host.Folder != null) return;
        var s = DialogSettings.Parse(TypeName, Host.Folder?.Read(TypeName + ".xml"));
        SaveSettings(s ?? new DialogSettings(TypeName));
        if (s != null) Host.Folder.Write(TypeName + ".xml", s.ToString());
    }

    int? ShownTab() => Native != null ? Native.Category : Host.Child("m_category") is { } bar ? Rt.ToInt32(Host.Get(bar, "selectedIndex")) : null;
    int? ShownSort() => memberPage != null && Native != null ? Native.Sort : memberPage != null && Host.Child("m_sortDropdown", memberPage) is { } sort ? Rt.ToInt32(Host.Get(sort, "selectedIndex")) : null;

    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        importedTab.Hold(ShownTab());
        importedSort.Hold(ShownSort());
    }

    /// <summary>vfunc_67 (:297): ClosePopup on the root, UIDialog's close, ClearSearchResults. The pages stay
    /// until the movie is dropped (vfunc_26 clears them).</summary>
    public override void Close()
    {
        if (!NoMovie) Tell(Host.Entity, "ClosePopup");
        base.Close();
        marksPending = false;       // vfunc_67 (:305)
        lock (marksLock) { marksGeneration++; marks = new(); }   // a web answer still on its way is for a request that is gone
        Book.SearchRefresh -= OnSearchRefresh;
        Book.MyRequestsRefresh -= BuildSearchMy;
        Book.RequestsForGuildRefresh -= OnRequestsForGuild;
        Book.GuildInfoRefresh -= OnGuildInfoRefresh;
        Book.VsGameRefresh -= UpdateEventButtons;
        Book.EventsRefresh -= BuildEvents;
        Book.HouseRefresh -= SetHouseInfo;
        Book.NpcRefresh -= SetNpcInfo;
        Book.StorageRefresh -= UpdateStoragePage;
        Book.StorageHistoryRefresh -= UpdateStorageHistory;
        DestroyStorageBag();
        Book.RaidRefresh -= UpdateRaid;
        Book.ChampionshipRatingRefresh -= UpdateChampionshipRating;
        Book.PvpHistoryRefresh -= UpdatePvpHistory;
        Book.PvpSeasonHistoryRefresh -= UpdatePvpSeasonHistory;
        Book.MemberRefresh -= OnMemberRefresh;
        Book.MemberRemoved -= OnMemberRemoved;
        Book.ExpRefresh -= OnExpRefresh;
        Book.FundRefresh -= OnFundRefresh;
        Book.SkillsRefresh -= OnSkillsRefresh;
        Book.PersonalSkillsRefresh -= OnPersonalSkillsRefresh;
        Book.AttendRefresh -= OnAttendRefresh;
        Book.GuildNameRefresh -= SetGuildName;
        Book.GradeRefresh -= RefreshMembersOfGrade;
        Book.MarkRefresh -= SetGuildMarkFromCode;
        Book.WaitingRefresh -= UpdateWaiting;
        Book.ClearSearchResults();
        DropPages();
    }

    /// <summary>The pages belong to the window they were made in: they go with it when it closes, and when another one takes its
    /// place while the dialog stays open.</summary>
    public void DropPages()
    {
        createPage = null;
        joinPage = null;
        infoPage = null;
        memberPage = null;
        managePage = null;
        housePage = null;
        storagePage = null;
        raidPage = null;
        championshipPage = null;
        pvpHistoryPage = null;
        loadingSeasons = false;
        acceptRequestPage = null;
        // the rest of vfunc_26 (@0x1419617e0, uiguilddialog.cpp:340-367): m_1b0, m_1c0, m_requests and the skill and event pointers
        activeSkills.Clear();
        personalActive.Clear();
        lastPersonalRemain.Clear();
        requests.Clear();
        skillPage = null;
        skillPage2 = null;
        eventPage = null;
        eventVsGame = null;
        eventLoader = null;
        eventImageArea = null;
        eventRegisterButton = null;
        eventUnregisterButton = null;
    }

    /// <summary>The loaded movie's setupCategory takes the championship flag (the KMS movie, whose client calls it). The GMS2
    /// movie's takes none and its configUI calls it.</summary>
    public bool MovieTakesCategoryFlag =>
        !NoMovie && Native == null && Host.Get(Host.Entity, "setupCategory") is AsFunction f && Convert.ToInt32(Host.Get(f, "length")) >= 1;

    /// <summary>InitializeGuildDialog (:2945).</summary>
    void InitializeGuildDialog()
    {
        // FUN_1419260d0("m_webGuideButton", 0) = UIDialog::BindWebGuideButton (uidialog.cpp:997-1026): the button shows only for a
        // Table/WebGuide.xml row named "GuildDialog" (with feature 0x5f on); else it is hidden (:1016). Neither the KMS table (no rows) nor
        // the GMS2 table (ItemLulluBoxDialog, ShopDialog) has such a row, so a retail player never sees it.
        BindWebGuideButton("m_webGuideButton");
        // SetupCategory: IsGuildChampionshipOpen && IsInGuild (the setupCategory call @0x14196b2b9). The GMS2 client has no such call
        // (InitializeGuildDialog @0x140d65034 goes from the web guide button to showGuildDialog @0x140d65097, and its exe has no
        // setupCategory string): its movie's configUI calls setupCategory() itself, with no argument. The movie decides, not
        // the session or the locale: a KMS server can run with GMS2 data and the reverse.
        // The window drawn by the engine takes the flag with either data set: without the championship the two tabs' pages stay empty.
        if (Native != null || MovieTakesCategoryFlag) Tell(Host.Entity, "setupCategory", GuildChampionshipOpen() && Book.InGuild);   // :1722-1727
        Tell(Host.Entity, "showGuildDialog", Book.InGuild ? 1 : 0); // ShowGuildDialog
        SetMasterInfo();
        SetGradeInfo();
        BuildMembers();                                                     // FUN_141975620
        SetPlayer();                                                        // FUN_14196b3a0
        UpdateAttendBackground();
    }

    /// <summary>UpdateAttendBackground (@0x141973a70, :2163): m_attendBG shown while CGuildManager::CanAttend. Also after the own
    /// type 0x24 (<see cref="OnAttendRefresh"/>) and on a day change: GuildBook.Update (FUN_1413b5e80 @0x1413b5e80, guildmanager.cpp:218-235) raises AttendRefresh.</summary>
    void UpdateAttendBackground()
    {
        if (Native != null) Native.SetAttend(Book.CanAttend);
        else if (Host.Child("m_attendBG") is { } attend) Host.SetVisible(attend, Book.CanAttend);
    }

    /// <summary>OpenCategoryPage (@0x141969040): HideAllPages, the page made, then ShowCategoryPage.</summary>
    public void OpenCategoryPage(string category)
    {
        if (NoMovie) return;
        HideAllPages();
        if (category == "Join") CreateJoinPage();
        else if (category == "Create") EnsurePageCreated("guild_create_page", ref createPage);   // CreateCreatePage
        else if (category == "Info") CreateInfoPage();
        else if (category == "Member") CreateMemberPage();
        else if (category == "AcceptMember") CreateAcceptRequestPage();
        else if (category == "Skill") CreateSkillPage();
        else if (category == "MemberSkill") CreateMemberSkillPage();
        else if (category == "Event") CreateEventPage();
        else if (category == "Manager") CreateManagePage();
        else if (category == "House") CreateHousePage();
        else if (category == "Storage") CreateStoragePage();
        else if (category == "Raid") CreateRaidPage();
        else if (category == "ChampionShip") CreateChampionshipPage();
        else if (category == "ChampionShipHistroy") CreatePvpHistoryPage();
        if (category == "Join") SetPageVisible(joinPage, true);              // ShowCategoryPage (@0x141969290)
        else if (category == "Create") SetPageVisible(createPage, true);
        else if (category == "Info") SetPageVisible(infoPage, true);
        else if (category == "Member") SetPageVisible(memberPage, true);
        else if (category == "AcceptMember") SetPageVisible(acceptRequestPage, true);
        else if (category == "Skill") SetPageVisible(skillPage, true);
        else if (category == "MemberSkill") SetPageVisible(skillPage2, true);
        else if (category == "Event") SetPageVisible(eventPage, true);
        else if (category == "Manager") SetPageVisible(managePage, true);
        else if (category == "House") SetPageVisible(housePage, true);
        else if (category == "Storage") SetPageVisible(storagePage, true);
        else if (category == "Raid") SetPageVisible(raidPage, true);
        else if (category == "ChampionShip") SetPageVisible(championshipPage, true);
        else if (category == "ChampionShipHistroy") SetPageVisible(pvpHistoryPage, true);
    }

    /// <summary>HideAllPages (@0x1419698f0).</summary>
    void HideAllPages()
    {
        SetPageVisible(joinPage, false);
        SetPageVisible(createPage, false);
        SetPageVisible(infoPage, false);
        SetPageVisible(memberPage, false);
        SetPageVisible(acceptRequestPage, false);
        SetPageVisible(skillPage, false);
        SetPageVisible(skillPage2, false);
        SetPageVisible(eventPage, false);
        SetPageVisible(managePage, false);
        SetPageVisible(housePage, false);
        SetPageVisible(storagePage, false);
        SetPageVisible(raidPage, false);
        SetPageVisible(championshipPage, false);
        SetPageVisible(pvpHistoryPage, false);
    }

    /// <summary>CreateInfoPage (@0x141969f60): made now, UpdateGuildInfo, SetMasterInfo, UpdateGuildExp, the fund and the
    /// player's rights; SetGuildMark of the guild's own mark follows UpdateGuildInfo (uiguilddialog.cpp:1571).</summary>
    void CreateInfoPage()
    {
        if (!EnsurePageCreated("guild_info_page", ref infoPage)) return;
        UpdateGuildInfo();
        SetOwnGuildMark();                       // SetGuildMark(FUN_14016a730(FUN_1404ccdb0(), 0), 1)
        SetMasterInfo();
        UpdateGuildExp();
        SetGuildFund();
        SetPlayer();
    }

    /// <summary>CreateMemberPage (@0x14196a090): made now, the members, then the sort dropdown's index.</summary>
    void CreateMemberPage()
    {
        if (!EnsurePageCreated("guild_member_page", ref memberPage)) return;
        BuildMembers();
        if (Native != null) Native.SetSort(memberSort);
        else if (Host.Child("m_sortDropdown", memberPage) is { } sort) Host.Set(sort, "selectedIndex", memberSort);
    }

    /// <summary>CreateManagePage (@0x14196a1b0, uiguilddialog.cpp:1591): made now, SetGradeInfo, then the member rows (FUN_141975620).
    /// In the NA region (IsRegionNA) the edit grade popup's grade name takes 15 characters (SetMaxChars 0xf, :1599-1609).</summary>
    void CreateManagePage()
    {
        if (!EnsurePageCreated("guild_manage_page", ref managePage)) return;
        SetGradeInfo();
        BuildMembers();
        if (Native != null) { if (RegionNA) Native.SetGradeNameMax(NaGradeNameMaxChars); }
        else if (RegionNA && Host.Child("m_editGradePopup", managePage) is { } popup && Host.Child("m_gradeName", popup) is { } gradeName)
            Host.Set(gradeName, "maxChars", (double)NaGradeNameMaxChars);
    }

    /// <summary>CFeatureManager::IsRegionNA: the NA client's grade name allows <see cref="NaGradeNameMaxChars"/> characters.</summary>
    public bool RegionNA;
    /// <summary>The NA grade name's SetMaxChars (0xf, uiguilddialog.cpp:1608).</summary>
    public const int NaGradeNameMaxChars = 15;

    /// <summary>The House feature (IsFeatureEnabled 0x5b): both parts of the House page do nothing without it.</summary>
    public const int HouseFeature = 0x5b;

    /// <summary>CreateHousePage (@0x14196b0e0, uiguilddialog.cpp:1687): made now, then the house part (FUN_141971490) and the npc part (FUN_141971ac0).</summary>
    void CreateHousePage()
    {
        if (!EnsurePageCreated("guild_house_page", ref housePage)) return;
        SetHouseInfo();
        SetNpcInfo();
    }

    /// <summary>CreateStoragePage (@0x14196b160, uiguilddialog.cpp:1698): made now, then UpdateStoragePage.</summary>
    void CreateStoragePage()
    {
        if (EnsurePageCreated("guild_storage_page", ref storagePage)) UpdateStoragePage();
    }

    /// <summary>The Storage page (m_storagePage) once made.</summary>
    public object StoragePage => storagePage;

    /// <summary>m_strStorageName (the constructor, uiguilddialog.cpp:275): the storage's item slot bag.</summary>
    public const string StorageBagId = "GuildDialog_storageItems";
    /// <summary>The storage bag's slots' icon type and flags (ItemSlotBag::CreateParam: 0xc15, 0x800).</summary>
    const int StorageIconType = 0xc15, StorageSlotFlags = 0x800;
    readonly List<string> storageSlots = new();

    /// <summary>The storage bag's slot names, in the grid's order.</summary>
    public IReadOnlyList<string> StorageSlots => storageSlots;

    /// <summary>UpdateStoragePage (@0x141972520, uiguilddialog.cpp:2640): nothing without the page. The storage's items in the order of
    /// its map (CGuildStorage f18, keyed by (item id, rank)), each a CItem of the id and rank (FUN_14052b130; an id without item data
    /// is left out) with the stored count (CItem::SetCount, not clamped); the bag m_strStorageName destroyed and made again over them
    /// (icon type 0xc15, flags 0x800) with the slot callback UpdateStorageSlotCount (@0x141976420, :3163: SetItemCountValue of the item's
    /// count), then the page's initItemData with its bagId.</summary>
    void UpdateStoragePage()
    {
        if (storagePage == null) return;
        var items = new List<Ms2.Ui.Items.Item>();
        if (Book.Info is { } info)
        {
            var sorted = new List<GuildStorageItem>(info.StorageItems);
            sorted.Sort((a, b) => a.ItemId != b.ItemId ? a.ItemId.CompareTo(b.ItemId) : a.Rank.CompareTo(b.Rank));
            foreach (var e in sorted)
            {
                if (Ms2.Ui.Items.Item.Create(Model.Tables.Items, e.ItemId, e.Rank) is not { } item) continue;
                item.Count = (uint)e.Count;
                items.Add(item);
            }
        }
        DestroyStorageBag();
        for (int i = 0; i < items.Count; i++)
        {
            string name = StorageBagId + "." + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            uint count = items[i].Count;
            Model.ItemSlots[name] = new Ms2.Ui.Items.ItemInfoSlot(name, items[i], i, StorageIconType, StorageSlotFlags)
            {
                CountText = count > 0 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
            };
            storageSlots.Add(name);
        }
        if (!NoMovie) Tell(storagePage, "initItemData", Host.Obj(("bagId", StorageBagId)));
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == StorageBagId ? storageSlots : base.GetBagSlotBindings(bag);

    /// <summary>DestroyItemSlotBag(m_strStorageName): the bag's slots unregistered (also on the dialog's close, vfunc_26 @0x1419617e0).</summary>
    void DestroyStorageBag()
    {
        foreach (var n in storageSlots) Model?.UnregisterItemSlot(n);
        storageSlots.Clear();
    }

    /// <summary>The members of a slot of the storage, for a window that draws it; false = no item.</summary>
    public bool SlotMembers(string name, List<(string, object)> members)
    {
        members.Clear();
        return Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);
    }

    /// <summary>The item in a slot of the storage, null for none.</summary>
    public (int Id, int Rank, int Count, string Name)? StorageItemOf(string name) =>
        name != null && Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item is { } i ? (i.ItemId, i.Rarity, (int)Math.Min(i.Count, int.MaxValue), Model.Tables.ItemDisplayName(i.ItemId)) : null;

    /// <summary>What the window's tabs and buttons go by, watched on the original window with each switch on and off. The championship
    /// belongs to the older system of guilds; the Korean client has a switch of its own for it too.</summary>
    public GuildFeatures Features =>
        (FeatureEnabled(GuildLevelsFeature) ? GuildFeatures.Levels : 0)
        | (!FeatureEnabled(GuildLevelsFeature) && (RegionNA || FeatureEnabled(ChampionshipFeature)) ? GuildFeatures.Championship : 0)
        | (FeatureEnabled(HouseFeature) ? GuildFeatures.House : 0) | (FeatureEnabled(StorageFeature) ? GuildFeatures.Storage : 0)
        | (FeatureEnabled(RaidFeature) ? GuildFeatures.Raid : 0);
    /// <summary>GuildSystem01: guilds have levels, and their members skills of their own.</summary>
    public const int GuildLevelsFeature = 0x73;
    /// <summary>GuildBank01.</summary>
    public const int StorageFeature = 0x85;

    /// <summary>The last history text handed to the page's text area, raised just before it is set.</summary>
    public event Action<string> StorageHistoryTextBuilt;

    /// <summary>The grade's name colour (CItemDataTable::GetTextColorString: "#" and the colour in hex).</summary>
    public Func<int, uint> ItemTextColor = _ => 0xffffff;

    /// <summary>UpdateStorageHistory (@0x1419729d0, uiguilddialog.cpp:2692): the history newest first, the lines of the last 7 days only
    /// (older ones skipped), each s_guild_storage_history_gift of the giver, the item (its name in its grade's colour), the count, the
    /// receiver and the date (s_common_date_month_min of the local year, month, day, hour, minute), joined by newlines, into
    /// m_history.m_textArea as HTML. The two names are players' text, shown as typed (<see cref="PlayerText.Escape"/>). Nothing
    /// without the page.</summary>
    void UpdateStorageHistory()
    {
        if (storagePage == null) return;
        long since = ServerTime() - 7L * 86400;
        var sb = new System.Text.StringBuilder();
        var history = Book.StorageHistory;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            var h = history[i];
            if (h.Time < since) continue;
            var t = Ms2.Net.MsTime.LocalTm(h.Time);
            string date = ClientFormat.Format(CommonByKey("s_common_date_month_min"), t.Year, t.Month, t.Day, t.Hour, t.Minute);
            string item = "<FONT color='#" + ItemTextColor(h.Item.Rank).ToString("x", System.Globalization.CultureInfo.InvariantCulture) + "'>" + StringTableText(1, h.Item.ItemId) + "</FONT>";
            string line = ClientFormat.Format(CommonByKey("s_guild_storage_history_gift"),
                PlayerText.Escape(MemberLabel(h.From.Name)),
                item, (uint)h.Item.Count,
                PlayerText.Escape(MemberLabel(h.To.Name)), date);
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }
        StorageHistoryTextBuilt?.Invoke(sb.ToString());
        if (Native != null) { Native.SetText(storagePage, "m_history", sb.ToString()); return; }
        if (Host.Child("m_history", storagePage) is not { } clip) return;
        if (Host.Child("m_textArea", clip) is not { } area) return;
        Host.Set(area, "htmlText", sb.ToString());
    }

    /// <summary>CreateRaidPage (@0x14196b1d0, uiguilddialog.cpp:1706): made now, then UpdateRaidScore and the raid history (FUN_141973220).</summary>
    void CreateRaidPage()
    {
        if (!EnsurePageCreated("guild_raid_page", ref raidPage)) return;
        UpdateRaid();
    }

    /// <summary>The Raid page (m_raidPage) once made.</summary>
    public object RaidPage => raidPage;

    /// <summary>UpdateRaidScore then FUN_141973220 (the order of the page's creation and of the raid reset packet).</summary>
    void UpdateRaid()
    {
        UpdateRaidScore();
        UpdateRaidHistory();
    }

    /// <summary>UpdateRaidScore (@0x141972fc0, uiguilddialog.cpp:2718): the local member's total raid count and the guild's total
    /// (s_guild_raid_info_score) into the m_scoreText of the page's m_info clip. Nothing without the page, the member or the clip.</summary>
    void UpdateRaidScore()
    {
        if (raidPage == null) return;
        if (Book.Me is not { } me) return;
        if (Inside("m_info", raidPage) is not { } info) return;
        SetChildText(info, "m_scoreText", ClientFormat.Format(CommonByKey("s_guild_raid_info_score"), me.RaidTotal, Book.TotalRaidCount));
    }

    /// <summary>The rows handed to setHistory, raised just before the call.</summary>
    public event Action<IReadOnlyList<object>> RaidHistoryRowsBuilt;

    /// <summary>FUN_141973220 (@0x141973220, uiguilddialog.cpp:2100): a row per raid of the table (ids ascending) to setHistory: whether the local
    /// member cleared it (a count above 0) and s_guild_raid_history_desc of the raid's name (string table 0x14), the member's name and the count.
    /// Nothing without the page or the member.</summary>
    void UpdateRaidHistory()
    {
        if (raidPage == null) return;
        if (Book.Me is not { } me) return;
        var rows = new List<object>();
        foreach (uint id in Book.Raids?.Ids() ?? Enumerable.Empty<uint>())
        {
            if (Book.Raids.Get(id) is not { } raid) continue;
            int count = me.Raid.TryGetValue((int)raid.DungeonRoomId, out var c) ? c : 0;
            string text = ClientFormat.Format(CommonByKey("s_guild_raid_history_desc"), StringTableText(0x14, raid.DungeonRoomId),
                Ms2.Formats.Options.StreamerMode.PlayerName(Book.PlayerName(), true, IsStreamerMode), count);
            rows.Add(Host.Obj(("isComplete", count > 0), ("text", text)));
        }
        RaidHistoryRowsBuilt?.Invoke(rows);
        Tell(raidPage, "setHistory", rows);
    }

    /// <summary>CGameRule::IsGuildChampionshipOpen (@0x14047e880), the flag GameEventGuildChampionship::OnStart (@0x1403c6a10, gameevent.cpp:3109) sets
    /// when feature 0x110 is on and vfunc_6 (@0x1403c6a50) clears (GameEventStates.GuildChampionshipOpen); false until the host sets it.</summary>
    public Func<bool> GuildChampionshipOpen = () => false;
    /// <summary>The game option's etc flag m_n00 (CGameOption::GetEtc, the championship page's SetInformArena).</summary>
    public Func<bool> InformArena = () => false;
    /// <summary>OnChangedInformArenaMatching (:1073): the etc flag m_n00 set, then CGameOption::SaveCharacterSettings.</summary>
    public Action<bool> SetInformArena = _ => { };
    /// <summary>Unk_GdConfig m_flags.Get(CContentShutdown 0x19): the championship content is shut down (notice 0x2f7).
    /// The host reads it from ContentShutdown.IsShutdown(0x19) (uiguilddialog.cpp:1021).</summary>
    public Func<bool> PvpShutdown = () => false;
    /// <summary>OnRegistPVP keeps its member count: the GMS2 client (@0x140d68645) does, the KMS exe overwrites it with 10
    /// (uiguilddialog.cpp:1040). The host sets it from the session's protocol profile.</summary>
    public Func<bool> RegistCountsMembers = () => false;
    /// <summary>CFeatureManager::FUN_14036dc60 (@0x14036dc60, featuremanager.cpp:980; the GMS2 exe's @0x14029a9a0 too): the
    /// member level the championship registration counts.</summary>
    public const int ChampionshipLevel = 0x32;
    /// <summary>CGuildManager::GetTargetGuildName (the guild the championship is set against, UpdateBelongGuildText): Pvp mode 4's
    /// guild (SetTargetGuildAndNotify, @0x1413bc250), empty before one.</summary>
    public Func<string> TargetGuildName = () => "";
    /// <summary>FUN_14083bdc0(CMsTime, true, "/", ":"): the date and time text of an instant.</summary>
    public Func<long, string> DateText = unix => MailTexts.DateString(unix, 0);

    /// <summary>The ChampionShip page (m_championshipPage) and the battle history page (m_pvpHistoryPage) once made.</summary>
    public object ChampionshipPage => championshipPage;
    public object PvpHistoryPage => pvpHistoryPage;

    /// <summary>The rating handed to setRating (score, fill rate, grade, text), raised just before the call.</summary>
    public event Action<int, float, int, string> ChampionshipRatingBuilt;
    /// <summary>The rows handed to buildHistory and buildPrevHistory, raised just before the call.</summary>
    public event Action<IReadOnlyList<object>> PvpHistoryRowsBuilt;
    public event Action<IReadOnlyList<object>> PvpSeasonRowsBuilt;

    /// <summary>CreateChampionshipPage (@0x14196a320, uiguilddialog.cpp:1611): only while the championship is open; made now, then
    /// UpdateChampionshipInfo and UpdateChampionshipRating.</summary>
    void CreateChampionshipPage()
    {
        if (!GuildChampionshipOpen()) return;
        if (!EnsurePageCreated("guild_champion_ship_page", ref championshipPage)) return;
        UpdateChampionshipInfo();
        UpdateChampionshipRating();
    }

    /// <summary>CreatePvpHistoryPage (@0x14196a3b0, :1620): only while the championship is open; made now, then RequestPvpHistoryAndSeason.</summary>
    void CreatePvpHistoryPage()
    {
        if (!GuildChampionshipOpen()) return;
        if (!EnsurePageCreated("guild_pvp_history_page", ref pvpHistoryPage)) return;
        Book.RequestPvpHistoryAndSeason();
    }

    /// <summary>UpdateChampionshipInfo (@0x141973610, :2130): with feature 0x110, SetInformArena, the season's name and its period
    /// ("{begin} ~ {end}", both empty without a season), UpdateBelongGuildText, then the season rows deferred by m_bLoading.</summary>
    void UpdateChampionshipInfo()
    {
        if (!FeatureEnabled(ChampionshipFeature) || championshipPage == null) return;
        Tell(championshipPage, "SetInformArena", InformArena());
        string title = "", period = "";
        var season = Book.GetSeason();
        if (season.Id != 0)
        {
            title = season.Name;
            period = ClientFormat.Format("{0} ~ {1}", DateText(season.Begin), DateText(season.End));
        }
        SetChildText(championshipPage, "m_titleText", title);
        SetChildText(championshipPage, "m_periodText", period);
        UpdateBelongGuildText();
        if (loadingSeasons)
        {
            UpdatePvpSeasonHistory();
            loadingSeasons = false;
        }
    }

    /// <summary>UpdateBelongGuildText (@0x14196cf80, :1904): string 0x3fb of the target guild's name, empty without one. Pvp mode 4
    /// (SetTargetGuildAndNotify) calls it on the open dialog.</summary>
    public void UpdateBelongGuildText()
    {
        if (championshipPage == null) return;
        string guild = Ms2.Formats.Options.StreamerMode.GuildName(TargetGuildName(), IsStreamerMode);
        SetChildText(championshipPage, "m_belongGuildText", guild.Length < 1 ? "" : ClientFormat.Format(Common(0x3fb), guild));
    }

    /// <summary>UpdateChampionshipRating (@0x14196c1d0, :1815): the PvP state, the grade of the score (string table 0x2d) and how far the
    /// score is to the next grade's points (1 at the top) to setRating, the season's result (0x3ee: total, wins, losses), the member's
    /// participation count (0x3f5) and the result on the battle page. Nothing without the page.</summary>
    void UpdateChampionshipRating()
    {
        if (championshipPage == null) return;
        int score = Book.Score;
        Tell(championshipPage, "SetPvPState", Book.PvpState);
        var season = Book.GetSeason();
        int grade = season.GetRankForScore(score);
        string strGrade = StringTableText(0x2d, grade);
        float rate = 1.0f;
        int min = season.GetRankPoints(grade), next;
        if (grade < 7 && min != (next = season.GetRankPoints(grade + 1)))
            rate = (float)(score - min) / (float)(next - min);
        if (GuildChampionshipOpen())
        {
            grade = season.GetRankForScore(score);
            strGrade = StringTableText(0x2d, grade);
            int min2 = season.GetRankPoints(grade), next2;
            if (grade < 7 && min2 != (next2 = season.GetRankPoints(grade + 1)))
                rate = (float)(score - min2) / (float)(next2 - min2);
        }
        string strScore = ClientFormat.Format(Common(0x3ed), strGrade, score);
        ChampionshipRatingBuilt?.Invoke(score, rate, grade, strScore);
        Tell(championshipPage, "setRating", score, (double)rate, grade, strScore);
        int win = Book.WinCount, lose = Book.LoseCount;
        string result = ClientFormat.Format(Common(0x3ee), win + lose, win, lose);
        SetChildText(championshipPage, "m_seasonResult", result);
        if (Book.Me is { } me) SetChildText(championshipPage, "m_participate", ClientFormat.Format(Common(0x3f5), me.Fe0));
        if (pvpHistoryPage != null) Tell(pvpHistoryPage, "setSeasonResult", result);
    }

    /// <summary>FUN_141974240 (@0x141974240, :2806): the battle rows, newest first, to buildHistory. Nothing without the battle page.
    /// Then the rows' guilds' marks are asked from the web ("api:/data/guild?guilds=" and the ascending ids, :2828-2842), and the answer is
    /// handed to the page by <see cref="Tick"/> (RequestHistoryGuildMarkToWeb @0x141976b60, FUN_141976e00 @0x141976e00, vfunc_72 @0x1419614e0).</summary>
    void UpdatePvpHistory()
    {
        if (pvpHistoryPage == null) return;
        var rows = new List<object>();
        var guildIds = new SortedSet<long>();
        foreach (var h in Book.PvpHistoryNewestFirst)
        {
            rows.Add(PvpHistoryRow(h));            // FillPvpHistoryRow always returns 1 (:3434)
            guildIds.Add(h.FirstGuildId);
            guildIds.Add(h.SecondGuildId);
        }
        PvpHistoryRowsBuilt?.Invoke(rows);
        Tell(pvpHistoryPage, "buildHistory", rows);
        if (guildIds.Count == 0) return;
        RequestHistoryGuildMarks(guildIds);
    }

    // m_marks / m_bMarksPending / m_lock: the answer comes on the request's thread, Tick applies it
    readonly object marksLock = new();
    SortedSet<(ulong Id, string Mark)> marks = new();
    bool marksPending;
    int marksGeneration;        // an answer of an earlier request (or one that came after Close) is not for the dialog's current one

    void RequestHistoryGuildMarks(SortedSet<long> guildIds)
    {
        string url = ExpandWebUrl("api:/data/guild?guilds=" + string.Join(",", guildIds.Select(i => ((ulong)i).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (string.IsNullOrEmpty(url)) return;
        int generation;
        lock (marksLock) { generation = ++marksGeneration; marks = new(); }
        marksPending = true;
        WebGet(url, body => OnGuildMarksAnswer(body, generation));
    }

    /// <summary>FUN_141976e00 (@0x141976e00, :3262): the answer "&lt;guilds&gt;&lt;guild sn=".." mark=".."/&gt;..&lt;/guilds&gt;" replaces the held
    /// marks (a guild without the attributes is id 0 and an empty mark); an answer that does not parse leaves them.</summary>
    void OnGuildMarksAnswer(string body, int generation)
    {
        var found = new SortedSet<(ulong, string)>();
        try
        {
            var root = System.Xml.Linq.XDocument.Parse(body ?? "").Root;
            if (root == null) return;
            foreach (var g in root.Elements("guild"))
            {
                ulong.TryParse((string)g.Attribute("sn"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong id);
                found.Add((id, (string)g.Attribute("mark") ?? ""));
            }
        }
        catch (System.Xml.XmlException) { return; }
        lock (marksLock) { if (generation == marksGeneration) marks = found; }
    }

    /// <summary>The marks part of vfunc_72 (@0x1419614e0, :308-338): while a request is pending and an answer is held, each (guild, mark) goes to the
    /// battle page's setGuildMark with the guild id and FUN_141029590's path; then the held marks are dropped and the request is done.</summary>
    void ApplyHistoryGuildMarks()
    {
        if (!marksPending) return;
        lock (marksLock)
        {
            if (marks.Count == 0) return;
            if (pvpHistoryPage != null)
                foreach (var (id, mark) in marks)
                    Tell(pvpHistoryPage, "setGuildMark", id.ToString(System.Globalization.CultureInfo.InvariantCulture), GuildMarkPath((long)id, mark));
            marks = new();
            marksPending = false;
        }
    }

    /// <summary>FUN_141974640 (@0x141974640, :2847): the finished seasons, newest first, to buildPrevHistory and their summed result to
    /// setPrevSeasonResult. Without the dialog's movie it only sets m_bLoading, and the first UpdateChampionshipInfo runs it.</summary>
    void UpdatePvpSeasonHistory()
    {
        if (NoMovie) { loadingSeasons = true; return; }
        if (pvpHistoryPage == null) return;
        var rows = new List<object>();
        int win = 0, lose = 0;
        foreach (var h in Book.PvpSeasonHistoryNewestFirst)
        {
            rows.Add(Host.Obj(("seasonName", h.SeasonName), ("combatHistory", ClientFormat.Format(Common(0x3ee), h.Wins + h.Losses, h.Wins, h.Losses)),
                ("rank", ClientFormat.Format(Common(0x3ef), h.Rank)), ("grade", h.Grade)));
            win += h.Wins; lose += h.Losses;
        }
        PvpSeasonRowsBuilt?.Invoke(rows);
        Tell(pvpHistoryPage, "buildPrevHistory", rows);
        Tell(pvpHistoryPage, "setPrevSeasonResult", ClientFormat.Format(Common(0x3ee), win + lose, win, lose));
    }

    /// <summary>FUN_141977050 (@0x141977050): "id,name:id,name" into the names, an entry not of two parts left out, joined with ",".
    /// <paramref name="label"/>: the name as it is drawn.</summary>
    public static string MemberMarks(string text, Func<string, string> label = null)
    {
        var marks = new List<string>();
        foreach (var entry in (text ?? "").Split(':'))
        {
            if (entry.Length < 1) continue;
            var parts = entry.Split(',');
            if (parts.Length != 2) continue;
            marks.Add(label == null ? parts[1] : label(parts[1]));
        }
        return string.Join(",", marks);
    }

    /// <summary>FillPvpHistoryRow (@0x141977b70, :3301): the battle seen from the local guild on the left (a battle of another guild mirrored:
    /// the second guild left, the rounds' wins the 'L's). The time is the days, hours or minutes since (0x3d2-0x3d4, else 0x3d5, empty when not past).</summary>
    object PvpHistoryRow(GuildPvpHistory h)
    {
        string time = "";
        long elapsed = ServerTime() - h.Time;
        if (elapsed > 0)
        {
            var span = TimeSpan.FromSeconds(elapsed);
            if (span.Days > 0) time = ClientFormat.Format(Common(0x3d2), (long)span.Days);
            else if (span.Hours > 0) time = ClientFormat.Format(Common(0x3d3), span.Hours);
            else if (span.Minutes > 0) time = ClientFormat.Format(Common(0x3d4), span.Minutes);
            else time = Common(0x3d5);
        }
        int win = 0, lose = 0;
        for (int i = 0; i < 5; i++)
        {
            if (h.RoundResults[i] == 'W') win++;
            else if (h.RoundResults[i] == 'L') lose++;
        }
        bool own = h.FirstGuildId == Book.GuildId;
        var fields = new List<(string, object)>();
        bool noFight = false, isWin = true;
        string score;
        if (own)
        {
            score = ClientFormat.Format(Common(0x3e9), win, lose);
            if (win == 0 && lose == 0)
            {
                noFight = true;
                score = Common(0x3ea);
                if (h.Result == 1) { score = Common(0x3eb); isWin = false; }
            }
        }
        else
        {
            isWin = false;
            score = ClientFormat.Format(Common(0x3e9), lose, win);
            if (win == 0 && lose == 0) { noFight = true; score = Common(0x3eb); }
        }
        fields.Add(("leftSn", (own ? h.FirstGuildId : h.SecondGuildId).ToString()));
        fields.Add(("rightSn", (own ? h.SecondGuildId : h.FirstGuildId).ToString()));
        fields.Add(("isWin", isWin));
        bool sm = IsStreamerMode;
        fields.Add(("leftGuildName", Ms2.Formats.Options.StreamerMode.GuildName(own ? h.FirstGuildName : h.SecondGuildName, sm)));
        fields.Add(("rightGuildName", Ms2.Formats.Options.StreamerMode.GuildName(own ? h.SecondGuildName : h.FirstGuildName, sm)));
        fields.Add(("score", score));
        fields.Add(("isNofight", noFight));
        for (int i = 0; i < 5; i++)
        {
            fields.Add(("left" + (i + 1), MemberMarks(own ? h.FirstMembers[i] : h.SecondMembers[i], MemberLabel)));
            fields.Add(("right" + (i + 1), MemberMarks(own ? h.SecondMembers[i] : h.FirstMembers[i], MemberLabel)));
            fields.Add(("result" + (i + 1), h.RoundResults[i] == (own ? 'W' : 'L')));
        }
        fields.Add(("time", time));
        fields.Add(("endedAt", h.Time.ToString(System.Globalization.CultureInfo.InvariantCulture)));     // only the native windows read it: which battle this is
        return Host.Obj(fields.ToArray());
    }

    /// <summary>The rows handed to setHouseFacility, raised just before the call.</summary>
    public event Action<IReadOnlyList<object>> HouseFacilityRowsBuilt;

    /// <summary>The rows handed to setNpc, raised just before the call.</summary>
    public event Action<IReadOnlyList<object>> NpcRowsBuilt;

    /// <summary>The House page (m_housePage) once made.</summary>
    public object HousePage => housePage;

    /// <summary>FUN_141971490 (@0x141971490, uiguilddialog.cpp:2452-2495): the house of the guild's level and theme. Its theme title (string table
    /// 0x36), its area (s_home_info_area) and its facility names (string table 0x37, two to a row) go to the page's "m_house" clip, the facility rows
    /// to setHouseFacility, and its image path to setPreviewImage. Nothing without the feature, the page or the house row.</summary>
    void SetHouseInfo()
    {
        if (!FeatureEnabled(HouseFeature) || housePage == null) return;
        if (Book.Houses?.Get(Book.HouseLevel, Book.HouseTheme) is not { } house) return;
        if (Inside("m_house", housePage) is not { } houseClip) return;
        SetChildText(houseClip, "m_themeTitle", StringTableText(0x36, house.StringKey));
        if (Inside("m_houseInfo", houseClip) is { } info)
        {
            SetChildText(info, "m_areaText", ClientFormat.Format(CommonByKey("s_home_info_area"), house.AreaSize));
            var rows = new List<object>();
            var ids = house.Facilities;
            for (int i = 0; i < ids.Count; i += 2)
            {
                var row = new List<(string, object)> { ("facility1", StringTableText(0x37, ids[i])) };
                if (i + 1 < ids.Count) row.Add(("facility2", StringTableText(0x37, ids[i + 1])));
                rows.Add(Host.Obj(row.ToArray()));
            }
            HouseFacilityRowsBuilt?.Invoke(rows);
            Tell(housePage, "setHouseFacility", rows);
        }
        Tell(housePage, "setPreviewImage", house.ImagePath);
    }

    /// <summary>FUN_141971ac0 (@0x141971ac0, uiguilddialog.cpp:2499-2553): a row per npc kind of the table to setNpc: its name (s_guild_ui_house_npc_name
    /// with the level, or _nolevel at level 0), the next level's conditions (the guild and house levels) and cost (a number, or _nocost), and
    /// whether the master can upgrade it (the guild and house levels reach the next row's). At the top level the row's texts are "MAX" and it
    /// cannot be upgraded. Nothing without the feature or the page.</summary>
    void SetNpcInfo()
    {
        if (!FeatureEnabled(HouseFeature) || housePage == null) return;
        bool master = Book.PlayerName() is { } me && Book.IsMaster(me);
        var rows = new List<object>();
        foreach (int kind in Book.Npcs?.Kinds() ?? Enumerable.Empty<int>())
        {
            string condition = "", cost = "", name = "";
            bool canUpgrade = true;
            int level = Book.NpcLevel(kind);
            if (Book.Npcs.Get(kind, level + 1) is not { } next)
            {
                if (Book.Npcs.Get(kind, level) is { } current)
                {
                    condition = "MAX";
                    cost = "MAX";
                    name = ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_name"), StringTableText(0x3f, current.StringKey), level);
                }
                canUpgrade = false;
            }
            else
            {
                condition = ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_condition_guildlevel"), next.RequireGuildLevel)
                    + "\n" + ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_condition_guildhouselevel"), next.RequireHouseLevel);
                cost = next.UpgradeCost == 0 ? CommonByKey("s_guild_ui_house_npc_upgrade_nocost")
                    : ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_upgrade_cost"), GroupText(next.UpgradeCost));
                name = level == 0
                    ? ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_name_nolevel"), StringTableText(0x3f, next.StringKey))
                    : ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_name"), StringTableText(0x3f, next.StringKey), level);
                if (Book.GuildLevel < next.RequireGuildLevel) canUpgrade = false;
                if (Book.HouseLevel < next.RequireHouseLevel) canUpgrade = false;
                if (!master) canUpgrade = false;
            }
            rows.Add(Host.Obj(("type", kind), ("shopName", name), ("condition", condition), ("canUpgrade", canUpgrade), ("upgradeCost", cost)));
        }
        NpcRowsBuilt?.Invoke(rows);
        Tell(housePage, "setNpc", rows);
    }

    /// <summary>The Manager page (m_managePage) once made.</summary>
    public object ManagePage => managePage;

    /// <summary>CreateAcceptRequestPage (@0x14196a440): made now, the guild info, the requests and the member count
    /// text.</summary>
    void CreateAcceptRequestPage()
    {
        if (!EnsurePageCreated("guild_accept_request_page", ref acceptRequestPage)) return;
        UpdateGuildInfo();
        OnRequestsForGuild();
        SetChildText(acceptRequestPage, "m_memberCountText", ClientFormat.Format(Common(1000), Book.MemberCount, Book.Capacity));
    }

    /// <summary>CreateSkillPage (@0x14196a590): made now, setType 0, the skill list, the fund texts.</summary>
    void CreateSkillPage()
    {
        if (!EnsurePageCreated("guild_skill_page", ref skillPage)) return;
        Tell(skillPage, "setType", 0);
        BuildGuildSkills();
        UpdateSkillFund();
    }

    /// <summary>CreateMemberSkillPage (@0x14196a640): made now, setType 1, the personal skill list.</summary>
    void CreateMemberSkillPage()
    {
        if (!EnsurePageCreated("guild_skill_page", ref skillPage2)) return;
        Tell(skillPage2, "setType", 1);
        BuildPersonalSkills();
    }

    /// <summary>The Event page (m_eventPage) once made.</summary>
    public object EventPage => eventPage;
    /// <summary>The buttons of the vs game part (m_button368 register, m_button378 unregister).</summary>
    public (object Register, object Unregister) EventButtons => (eventRegisterButton, eventUnregisterButton);
    /// <summary>How many open events wait to expire (m_requests).</summary>
    public int EventRequestCount => requests.Count;

    /// <summary>CreateEventPage (@0x14196a6f0, uiguilddialog.cpp:1668): the page made now, its vs game part and buttons found (a missing one is a
    /// GfxExceptionSwfLoad: the page stays as made and nothing more runs), the loader added to the image area, the click handlers, then the event rows
    /// (FUN_141970900) and the vs game part (FUN_141970f00).</summary>
    void CreateEventPage()
    {
        if (!EnsurePageCreated("UIGuildDialog_EventPage", ref eventPage)) return;
        if (Native != null)
        {
            eventVsGame = eventPage;
            Native.VsGamePicked = register => { if (register) OnEventRegisterClick(); else OnEventUnregisterClick(); };
            BuildEvents();
            SetVsGame();
            return;
        }
        eventVsGame = Host.Child("m_guildEventVsGame", eventPage);
        if (eventVsGame == null) return;
        eventRegisterButton = Host.Child("m_guildEventVsGameRegisterButton", eventVsGame);
        if (eventRegisterButton == null) return;
        eventUnregisterButton = Host.Child("m_guildEventVsGameUnregisterButton", eventVsGame);
        if (eventUnregisterButton == null) return;
        eventImageArea = Host.Child("m_guildEventImageArea", eventVsGame);
        if (eventImageArea == null) return;
        var loaderClass = Host.RT.GetClass("flash.display.Loader");
        if (loaderClass != null) Host.RT.Guard("create the event loader", () => eventLoader = Host.RT.Construct(loaderClass, Array.Empty<object>()));
        if (eventLoader != null) Host.Invoke(eventImageArea, "addChild", eventLoader);
        AddEventClick(eventRegisterButton, OnEventRegisterClick);
        AddEventClick(eventUnregisterButton, OnEventUnregisterClick);
        BuildEvents();
        SetVsGame();
    }

    void AddEventClick(object button, Action handler)
    {
        Func<object[], object> f = _ => { handler(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>FUN_141970900 (@0x141970900, uiguilddialog.cpp:2383): m_requests cleared, then a row per guild event to buildGuildEvent. A row whose
    /// custom event (FUN_1404d27b0) or field is missing ends the build without the invoke. An open event (IsActive) is state 1 and its row expires
    /// 30 seconds after its time.</summary>
    void BuildEvents()
    {
        if (eventPage == null) return;
        requests.Clear();
        var rows = new List<object>();
        foreach (int id in Events?.Ids() ?? Enumerable.Empty<int>())
        {
            if (Events.Get(id) is not { } ev) continue;
            if (Book.CustomEvent(ev.Id) is not { } custom) return;
            if (FieldCapacity(ev.MapCode) is not { } maxUser) return;
            int state = 0;
            bool open = false;
            if (Book.IsEventActive(custom))
            {
                state = 1;
                open = true;
                long now = Book.ServerTime();
                uint tick = TickCount();
                uint expire = (uint)(int)(tick + (30 - (now - (uint)custom.Time)) * 1000);
                int at = requests.FindLastIndex(r => r.Expire <= expire) + 1;     // multimap::insert: after the equal keys
                requests.Insert(at, (expire, ev.Id));
            }
            rows.Add(Host.Obj(("id", ev.Id), ("eventName", StringTableText(3, ev.MapCode)),
                ("maxUserText", ClientFormat.Format(CommonByKey("s_guild_ui_event_max_user_count"), maxUser)),
                ("eventDesc", StringTableText(0x26, ev.Id)), ("imgpath", ev.ImagePath), ("state", state), ("isOpenTag", open)));
        }
        EventRowsBuilt?.Invoke(rows);
        Tell(eventPage, "buildGuildEvent", rows);
    }

    /// <summary>The rows handed to the page's buildGuildEvent (the value objects of the call), raised just before it.</summary>
    public event Action<IReadOnlyList<object>> EventRowsBuilt;

    /// <summary>FUN_141970f00 (@0x141970f00, uiguilddialog.cpp:2429): the vs game part's title, user count, description (feature 0x78 on, else the
    /// closed text) and its image; m_eventInfo goes right of the title. The image: FUN_140d011c0 (@0x140d011c0, gfxutilwrappers.cpp:515) is
    /// unloadAndStop(true) and a load of GetIconUrl(path) (@0x1422e5b80, asurlrequest.cpp:37) = "img://icon:" + the path.</summary>
    void SetVsGame()
    {
        if (eventVsGame == null) return;
        SetChildText(eventVsGame, "m_eventName", CommonByKey("s_guild_ui_vsGame_title"));
        SetChildText(eventVsGame, "m_maxUserCount", CommonByKey("s_guild_ui_vsGame_userCount"));
        if (Native == null && Host.Child("m_eventName", eventVsGame) is { } name && Host.Child("m_eventInfo", eventVsGame) is { } info)
        {
            double x = Convert.ToDouble(Host.Get(name, "x") ?? 0.0), w = Convert.ToDouble(Host.Get(name, "textWidth") ?? 0.0);
            Host.Set(info, "x", (double)(uint)(x + w + 10.0));
        }
        SetChildText(eventVsGame, "m_eventDesc", CommonByKey(FeatureEnabled(VsGameFeature) ? "s_guild_ui_vsGame_description" : "s_guild_ui_vsGame_description_close"));
        if (Native != null) Native.SetText(eventPage, "m_guildEventImageArea", "img://icon:" + VsGameImage);
        else if (eventLoader != null)
        {
            // FUN_140d011c0: UnloadAndStop(true), Load(ASURLRequest(GetIconUrl(path), 2))
            Host.Invoke(eventLoader, "unloadAndStop", true);
            var req = Host.RT.GetClass("flash.net.URLRequest");
            if (req != null)
            {
                object r = null;
                Host.RT.Guard("create the event url", () => r = Host.RT.Construct(req, new object[] { "img://icon:" + VsGameImage }));
                if (r != null) Host.Invoke(eventLoader, "load", r);
            }
        }
        UpdateEventButtons();
    }

    /// <summary>The vs game feature (IsFeatureEnabled 0x78).</summary>
    public const int VsGameFeature = 0x78;
    /// <summary>The vs game's image path (FUN_141970f00).</summary>
    public const string VsGameImage = "./Data/Resource/Image/Map/GuildEvent/00000001.png";

    /// <summary>PurgeExpiredRequests (@0x1419760c0, uiguilddialog.cpp:3097): the requests whose tick passed are dropped from the front and the
    /// rows rebuilt.</summary>
    void PurgeExpiredRequests()
    {
        if (eventPage == null || requests.Count == 0) return;
        uint now = TickCount();
        int n = 0;
        while (n < requests.Count && requests[n].Expire < now) n++;
        if (n == 0) return;
        requests.RemoveRange(0, n);
        BuildEvents();
    }

    /// <summary>UpdateEventButtons (@0x1419761f0, uiguilddialog.cpp:3121): both hidden without feature 0x78, else the unregister button when
    /// the guild is registered (FUN_1404d2c60 on CGuildManager::GetInstance(), uiguilddialog.cpp:3130; ASSUMED: it reads f354, its body is not in the tree) and the register button when not. The client calls it too for the modes 0x76/0x77
    /// (FUN_141968140, :1247), here <see cref="GuildBook.VsGameRefresh"/>.</summary>
    public void UpdateEventButtons()
    {
        if (Native == null && (eventRegisterButton == null || eventUnregisterButton == null)) return;
        bool on = FeatureEnabled(VsGameFeature), registered = on && Book.VsGameRegistered;
        if (Native != null) { if (eventPage != null) Native.SetVsGame(on, registered); return; }
        Host.SetVisible(eventUnregisterButton, registered);
        Host.SetVisible(eventRegisterButton, on && !registered);
    }

    /// <summary>OnEventRegisterClick (@0x141976380): SendGuildMode115 when the player exists.</summary>
    void OnEventRegisterClick()
    {
        if (PlayerName() == null) return;
        Book.SendGuildMode115();
    }

    /// <summary>OnEventUnregisterClick (@0x1419763d0): SendGuildMode116 when the player exists.</summary>
    void OnEventUnregisterClick()
    {
        if (PlayerName() == null) return;
        Book.SendGuildMode116();
    }

    /// <summary>FUN_14196e2c0 (@0x14196e2c0): the fund and the event fund to the info page and the skill page.</summary>
    void UpdateSkillFund()
    {
        if (NoMovie) return;
        int fund = Book.Info?.Fund ?? 0, eventFund = Book.Info?.EventFund ?? 0;
        if (infoPage != null) Tell(infoPage, "setGuildFund", GroupText(fund));
        if (skillPage == null) return;
        SetChildText(skillPage, "m_guildFund", GroupText(fund));
        SetChildText(skillPage, "m_guildEventFund", GroupText(eventFund));
        Tell(skillPage, "onChangedFund", fund);
    }

    /// <summary>The guild page (FUN_14196e590, :2213) writes the duration with FormatTimeSpan; the member page (FUN_14196f830, :2324)
    /// with the short time text.</summary>
    public string SkillInfoText(GuildSkillTable.Skill s, bool personal = false)
    {
        string info = "";
        if (s.Duration > 0)
            info += ClientFormat.Format(CommonByKey("s_guild_ui_skill_duration"), personal ? ShortTimeText((uint)s.Duration) : TimeSpanText(s.Duration));
        if (s.Cooltime > 0)
        {
            if (info.Length > 0) info += ", ";
            info += ClientFormat.Format(CommonByKey("s_guild_ui_skill_cooldown"), ShortTimeText((uint)s.Cooltime));
        }
        return info;
    }

    /// <summary>The time a skill in use has left, in its largest unit.</summary>
    public string SkillLeftText(int seconds)
    {
        var (n, unit) = seconds switch { < 60 => (seconds, "s_word_sec"), < 3600 => (seconds / 60, "s_word_min"), < 86400 => (seconds / 3600, "s_word_hour"), _ => (seconds / 86400, "s_word_day") };
        return n + " " + CommonByKey(unit);
    }

    /// <summary>FUN_141b708a0 (@0x141b708a0, util.cpp:999) without the seconds: s_common ids 0x97b-0x97f.</summary>
    string ShortTimeText(uint seconds)
    {
        if (seconds < 60) return ClientFormat.Format(Common(0x97b), seconds);
        if (seconds < 3600)
        {
            uint m = seconds / 60, sec = seconds % 60;
            return sec == 0 ? ClientFormat.Format(Common(0x97c), m) : ClientFormat.Format(Common(0x97e), m, sec);
        }
        uint h = seconds / 3600, mm = seconds / 60 % 60;
        return mm == 0 ? ClientFormat.Format(Common(0x97d), h) : ClientFormat.Format(Common(0x97f), h, mm);
    }

    /// <summary>One skill's state, its text and the rate of the duration spent (FUN_14196e590, FUN_14196f830).</summary>
    (int State, string Text) SkillState(GuildSkillTable.Skill s, int remainDuration, int remainCool)
    {
        int state = 0;
        string text = "";
        if (remainDuration == 0)
        {
            if (remainCool != 0) { state = 2; text = CommonByKey("s_guild_ui_skill_waiting"); }
        }
        else { state = 3; text = CommonByKey("s_guild_ui_skill_using"); }
        if (Book.GuildLevel < s.RequireLevel)
        {
            state = 1;
            text = ClientFormat.Format(CommonByKey("s_guild_ui_skill_require_level"), s.RequireLevel);
        }
        return (state, text);
    }

    static float SkillRate(int duration, int remainDuration) => duration != 0 ? (float)(duration - remainDuration) / duration : 1f;

    /// <summary>The attendance gate of buildGuildSkill: the member's fc8 plus a day has passed.</summary>
    bool CanUseSkills() => Book.Me is { } me && Book.ServerTime() >= me.Fc8 + 86400;

    /// <summary>FUN_14196e590 (@0x14196e590): the guild skills of the skill page: the fund texts, one row per skill with a record, its
    /// row and its effect, then buildGuildSkill(bCanUse, rows), setSimpleActiveIcon and UpdateSkillInfo. The game event's sale
    /// rate is GuildBook.GuildSkillSaleRate (GuildGameEvents, gameevent.cpp:3205).</summary>
    void BuildGuildSkills()
    {
        if (NoMovie || skillPage == null) return;
        activeSkills.Clear();
        lastSkillInfoSecond = long.MinValue;
        int fund = Book.Info?.Fund ?? 0, eventFund = Book.Info?.EventFund ?? 0;
        SetChildText(skillPage, "m_guildFund", GroupText(fund));
        SetChildText(skillPage, "m_guildEventFund", GroupText(eventFund));
        bool master = Book.PlayerName() is { } me && Book.IsMaster(me);
        var rows = new List<object>();
        var active = new List<object>();
        foreach (int id in Book.SkillTable?.GuildSkillIds() ?? Enumerable.Empty<int>())
        {
            if (Book.Info?.Skills.FirstOrDefault(r => r.Id == id) is not { } rec) continue;
            if (Book.SkillTable.Get(rec.Id, rec.Level) is not { } s) continue;
            if (EffectIcon((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel) is not { } icon) continue;
            int require = Book.SkillCostWithEventDiscount(s.Id, s.Level);
            bool bEvent = Book.FromEventFund(s);
            int remainDuration = Book.RemainingDuration(rec), remainCool = Book.RemainingCooldown(rec);
            var (state, stateText) = SkillState(s, remainDuration, remainCool);
            if (state == 3) active.Add(Host.Obj(("imgpath", icon)));
            rows.Add(Host.Obj(
                ("id", s.Id), ("type", bEvent ? 2 : 0),
                ("skillName", EffectText((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel, "name")),
                ("requireFund", GroupText(require)),
                ("isEnough", (bEvent ? eventFund : fund) >= require),
                ("isMaster", master),
                ("saleRate", bEvent ? 0 : Book.GuildSkillSaleRate() / 100),
                ("skillInfo", SkillInfoText(s)),
                ("skillDesc", EffectText((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel, "tooltipDescription")),
                ("state", state), ("stateString", stateText), ("imgpath", icon),
                ("remainCoolSec", remainCool), ("remainDurationSec", remainDuration),
                ("rate", SkillRate(s.Duration, remainDuration))));
            if (remainCool > 0 || remainDuration > 0) activeSkills.Add(rec.Id);
        }
        if (Book.Me == null) return;
        Tell(skillPage, "buildGuildSkill", CanUseSkills(), rows);
        Tell(skillPage, "setSimpleActiveIcon", active);
        UpdateSkillInfo();
    }

    /// <summary>UpdateSkillInfo (@0x1419758a0): the remaining times of the timed skills to updateSkillInfo; one that ran out rebuilds the page.
    /// The client calls it from vfunc_72 each frame. The host calls <see cref="Tick"/>.</summary>
    public void UpdateSkillInfo()
    {
        if (NoMovie || activeSkills.Count == 0 || skillPage == null) return;
        // every input is a whole second (server time, duration, time), so the rows change once a second
        long now = Book.ServerTime();
        if (now == lastSkillInfoSecond) return;
        lastSkillInfoSecond = now;
        var rows = new List<object>();
        foreach (int id in activeSkills)
        {
            if (Book.SkillTable?.Get(id, Book.SkillLevel(id)) is not { } s) continue;
            if (Book.Info?.Skills.FirstOrDefault(r => r.Id == id) is not { } rec) continue;
            int remainDuration = Book.RemainingDuration(rec), remainCool = Book.RemainingCooldown(rec);
            rows.Add(Host.Obj(("id", id), ("remainCoolSec", remainCool), ("remainDurationSec", remainDuration),
                ("rate", SkillRate(s.Duration, remainDuration))));
            if (remainCool == 0 && remainDuration == 0) { BuildGuildSkills(); return; }
        }
        Tell(skillPage, "updateSkillInfo", rows);
    }

    /// <summary>The per-frame part of vfunc_72 (@0x1419614e0): UpdateSkillInfo, FUN_141975c80, PurgeExpiredRequests and the pending marks.</summary>
    public void Tick()
    {
        UpdateSkillInfo();
        UpdatePersonalSkillInfo();
        PurgeExpiredRequests();
        ApplyHistoryGuildMarks();
    }

    /// <summary>vfunc_oa0_11 (@0x141976a60, uiguilddialog.cpp:3224): the personal skill page's mesos follow the player's.</summary>
    public override void OnStatus(StatusEvent e)
    {
        base.OnStatus(e);
        if (e == StatusEvent.Meso && !NoMovie && skillPage2 != null) SetChildText(skillPage2, "m_guildFund", GroupText(Book.Mesos()));
    }

    /// <summary>FUN_14196f830 (@0x14196f830): the personal skills of the second skill page, over the player's mesos. A skill whose
    /// own effect still runs (AdditionalCli::GetRemainTicks / 1000, uiguilddialog.cpp:2334-2336) is state 3 with its icon in the
    /// active list and its id in m_1c0; the game event's sale rate is GuildBook.GuildPersonalSkillSaleRate (gameevent.cpp:3262);
    /// the ids are GetPersonalSkillIds (@0x1404d7730).</summary>
    void BuildPersonalSkills()
    {
        if (NoMovie || skillPage2 == null) return;
        personalActive.Clear();                     // m_1c0
        lastPersonalRemain.Clear();
        long meso = Book.Mesos();
        SetChildText(skillPage2, "m_guildFund", GroupText(meso));
        if (Book.Level() == null) return;           // GetLocalPlayer() == 0
        bool master = Book.PlayerName() is { } me && Book.IsMaster(me);
        var rows = new List<object>();
        var active = new List<object>();
        foreach (int id in Book.SkillTable?.PersonalSkillIds() ?? Enumerable.Empty<int>())
        {
            int level = Book.SkillLevel(id);
            if (Book.SkillTable.Get(id, level) is not { IsPersonal: true } s) continue;
            if (EffectIcon((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel) is not { } icon) continue;
            long require = Book.PersonalSkillDiscountedCost(id, level);
            int remainDuration = Book.PersonalSkillRemainSec(s);
            var (state, stateText) = SkillState(s, remainDuration, 0);
            if (remainDuration != 0) active.Add(Host.Obj(("imgpath", icon)));
            rows.Add(Host.Obj(
                ("id", id), ("type", 1),
                ("skillName", EffectText((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel, "name")),
                ("requireFund", GroupText(require)),
                ("isEnough", meso >= require),
                ("isMaster", master),
                ("saleRate", Book.GuildPersonalSkillSaleRate() / 100),
                ("skillInfo", SkillInfoText(s, true)),
                ("skillDesc", EffectText((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel, "tooltipDescription")),
                ("state", state), ("stateString", stateText), ("imgpath", icon),
                ("remainCoolSec", 0), ("remainDurationSec", remainDuration),
                ("rate", SkillRate(s.Duration, remainDuration))));
            if (remainDuration > 0) AddPersonalActive(id);
        }
        if (Book.Me == null) return;
        Tell(skillPage2, "buildGuildSkill", CanUseSkills(), rows);
        Tell(skillPage2, "setSimpleActiveIcon", active);
    }

    /// <summary>m_1c0 is a set: an id already there stays once, the ids stay in order.</summary>
    void AddPersonalActive(int id)
    {
        int at = personalActive.BinarySearch(id);
        if (at < 0) personalActive.Insert(~at, id);
    }

    /// <summary>FUN_141975c80 (@0x141975c80, called by vfunc_72 each frame): the remaining seconds of the running personal skills to
    /// the second page's updateSkillInfo; the first one that ran out rebuilds the page (FUN_14196f830) and nothing is pushed.
    /// Every input is a whole second, so the rows are pushed only when a remaining time changed.</summary>
    public void UpdatePersonalSkillInfo()
    {
        if (NoMovie || skillPage2 == null || personalActive.Count == 0) return;
        if (Book.Level() == null) return;           // GetLocalPlayer() == 0
        bool changed = false;
        for (int i = 0; i < personalActive.Count; i++)
        {
            int id = personalActive[i];
            if (Book.SkillTable?.Get(id, Book.SkillLevel(id)) is not { IsPersonal: true } s) continue;
            int remain = Book.PersonalSkillRemainSec(s);
            if (remain == 0) { BuildPersonalSkills(); return; }
            if (!lastPersonalRemain.TryGetValue(id, out int last) || last != remain) changed = true;
        }
        if (!changed) return;
        var rows = new List<object>();
        for (int i = 0; i < personalActive.Count; i++)
        {
            int id = personalActive[i];
            if (Book.SkillTable?.Get(id, Book.SkillLevel(id)) is not { IsPersonal: true } s) continue;
            int remain = Book.PersonalSkillRemainSec(s);
            lastPersonalRemain[id] = remain;
            rows.Add(Host.Obj(("id", id), ("remainCoolSec", 0), ("remainDurationSec", remain),
                ("rate", SkillRate(s.Duration, remain))));
        }
        Tell(skillPage2, "updateSkillInfo", rows);
    }

    /// <summary>FUN_14196da70 (@0x14196da70): the requests' count to the root, then (with the accept page up) its rows,
    /// a page of 7.</summary>
    void OnRequestsForGuild()
    {
        if (NoMovie) return;
        var all = Book.RequestsForGuild;
        Tell(Host.Entity, "setAcceptMemberCount", all.Count);
        if (acceptRequestPage == null) return;
        int start = (acceptPage - 1) * 7;
        if (all.Count <= start)
        {
            start = 0;
            acceptPage = 1;
        }
        int end = Math.Min(start + 7, all.Count);
        int pages = all.Count / 7 + (all.Count % 7 != 0 ? 1 : 0);
        var rows = new List<object>();
        for (int i = start; i < end; i++)
        {
            var r = all[i];
            if (r == null) continue;
            rows.Add(Host.Obj(
                ("charSn", MailTexts.IdText(r.CharId)),
                ("charname", MemberLabel(r.Name)),
                ("memberInfo", ClientFormat.Format(Common(0x402), r.Level, JobName(r.Job))),
                ("trophy", r.TrophyTotal),
                ("requestSn", MailTexts.IdText(r.Id)),
                ("imgpath", ImagePath(r.CharId, r.Picture))));
        }
        // FUN_14028d780(CGuildManager::FUN_1404d1860()) (uiguilddialog.cpp:2041): the guild's "listed in the search" flag (CGuildInfo f154), as an unsigned char
        bool bAuto = (byte)Book.PropensityFocus != 0;
        Tell(acceptRequestPage, "buildRequestMemberPage", acceptPage, pages, bAuto, rows);
    }

    void OnGuildInfoRefresh()
    {
        if (IsClosed || NoMovie || !Book.InGuild) return;
        UpdateGuildInfo();
    }

    /// <summary>A member's row drawn by FUN_141973b20 (the member's name), for the tests.</summary>
    public event Action<string> MemberRowDrawn;

    /// <summary>FUN_141973b20 (@0x141973b20, uiguilddialog.cpp:2735): one member's row to the root and the member page, then the
    /// master's info and the player's rights when the row's member is the master or the player.
    /// Deviation (a client bug, fixed): the client invokes "addOrUpdateMember" on the member and manage pages too
    /// (uiguilddialog.cpp:2749-2752), but only the root class GuildDialog defines it; GuildMemberPage and GuildManagePage (every
    /// data set's uiguilddialog movie) have no such method, so the Scaleform invoke did nothing and an open Members or Manage page
    /// kept the old rows and count after a join (OnPacketMemberJoined, guildmanager.cpp:1947) or any member update. The pages'
    /// own public add-or-update is addGuildMember (it updates the row in place when the name is listed and adds it otherwise,
    /// then onSort redraws the count field; their updateMember is protected), so that is what the pages get.</summary>
    void OnMemberRefresh(string name)
    {
        if (IsClosed || NoMovie || Book.FindMemberByName(name) is not { } m) return;
        var row = MemberRow(m);
        MemberRowDrawn?.Invoke(name);
        Tell(Host.Entity, "addOrUpdateMember", row);
        if (memberPage != null) Tell(memberPage, "addGuildMember", row);
        if (managePage != null) Tell(managePage, "addGuildMember", row);
        if (Book.IsMaster(name)) SetMasterInfo();
        if (PlayerName() == name) SetPlayer();
    }

    /// <summary>OnPacketGuildExp (guildmanager.cpp:2723) with the dialog open: UpdateGuildExp, and when the guild level changed
    /// FUN_14196e590 (the skill page) and FUN_141971ac0 (the npc info).</summary>
    void OnExpRefresh(bool levelChanged)
    {
        if (IsClosed || NoMovie) return;
        UpdateGuildExp();
        if (!levelChanged) return;
        BuildGuildSkills();
        SetNpcInfo();
    }

    /// <summary>FUN_1413c4b60 / FUN_1413c4bd0 (:2739, :2748) with the dialog open: FUN_14196e2c0.</summary>
    void OnFundRefresh()
    {
        if (IsClosed || NoMovie) return;
        UpdateSkillFund();
    }

    /// <summary>FUN_14196e590 (the guild skill page) with the dialog open: modes 0x14, 0x21, 0x36 and 0x37.</summary>
    void OnSkillsRefresh()
    {
        if (IsClosed || NoMovie) return;
        BuildGuildSkills();
    }

    /// <summary>FUN_14196f830 (the personal skill page) with the dialog open: mode 0x37 and a pending skill use's effect.</summary>
    void OnPersonalSkillsRefresh()
    {
        if (IsClosed || NoMovie) return;
        BuildPersonalSkills();
    }

    /// <summary>OnPacketMemberContribution (guildmanager.cpp:2103) of the player with the dialog open: UpdateAttendBackground.</summary>
    void OnAttendRefresh()
    {
        if (IsClosed || NoMovie) return;
        UpdateAttendBackground();
    }

    /// <summary>SetGuildName (@0x141974190, uiguilddialog.cpp:2798): the Info page's setGuildName.</summary>
    void SetGuildName(string name)
    {
        if (IsClosed || NoMovie || infoPage == null) return;
        Tell(infoPage, "setGuildName", Ms2.Formats.Options.StreamerMode.GuildName(name, IsStreamerMode));
    }

    /// <summary>RefreshMembersOfGrade (@0x141973f60, uiguilddialog.cpp:2774): SetGradeInfo, then FUN_141973b20 for each member
    /// of the grade.</summary>
    void RefreshMembersOfGrade(int grade)
    {
        if (IsClosed || NoMovie) return;
        SetGradeInfo();
        if (Book.Info == null) return;
        foreach (var m in Book.Info.Members.ToArray())
            if (m.Grade == grade) OnMemberRefresh(m.Name);
    }

    /// <summary>SetGuildMarkFromCode (@0x141974120) → SetGuildMark(code, 1) (@0x141976730, uiguilddialog.cpp:3190): with the Info
    /// page and a guild id, the page's setGuildMark with FUN_141029590's path.</summary>
    void SetGuildMarkFromCode(string code)
    {
        if (IsClosed || NoMovie || infoPage == null || Book.GuildId == 0) return;
        string path = GuildMarkPath(Book.GuildId, code);
        if (path.Length > 0) Tell(infoPage, "setGuildMark", path);
    }

    /// <summary>SetGuildMarkIfOpen (@0x141976980, uiguilddialog.cpp:3209), the guild mark upload's preview: with the dialog open,
    /// SetGuildMark(path, 0), the Info page's setGuildMark with the picked file's thumbnail path as it is.</summary>
    public void SetGuildMarkIfOpen(string path)
    {
        if (IsClosed || NoMovie || infoPage == null) return;
        Tell(infoPage, "setGuildMark", path ?? "");
    }

    /// <summary>SetOwnGuildMark (@0x1419769d0, :3218), the guild mark viewer's restore: SetGuildMark(the guild's mark code
    /// (FUN_1404ccdb0), 1).</summary>
    public void SetOwnGuildMark() => SetGuildMarkFromCode(Book.Info?.Code ?? "");

    /// <summary>
    /// OnGuildMarkReceived (@0x1419764f0, uiguilddialog.cpp:3178), CUgcDownloadGuildMark::ProcessResult's call for the open dialog
    /// (ugcmanager_2.cpp:894) once a guild's mark is downloaded: the own guild's sets the Info page's mark again (SetGuildMark(code, 1));
    /// with the battle history page, its setGuildMark gets the guild id ("%I64u", FUN_140719530) and FUN_141029590's path.
    /// </summary>
    public void OnGuildMarkReceived(long guildId, string code)
    {
        if (IsClosed || NoMovie) return;
        if (Book.GuildId == guildId) SetGuildMarkFromCode(code);
        if (pvpHistoryPage == null) return;
        string path = GuildMarkPath(guildId, code ?? "");
        Tell(pvpHistoryPage, "setGuildMark", ((ulong)guildId).ToString(System.Globalization.CultureInfo.InvariantCulture), path);
    }

    /// <summary>RemoveMember (@0x141973df0).</summary>
    void OnMemberRemoved(string name)
    {
        if (IsClosed || NoMovie) return;
        string shown = MemberLabel(name);                   // the pages keep their rows by the drawn name
        Tell(Host.Entity, "removeMember", shown);
        if (memberPage != null) Tell(memberPage, "removeMember", shown);
        if (managePage != null) Tell(managePage, "removeMember", shown);
    }

    void SetChildText(object page, string name, string text)
    {
        if (Native != null) Native.SetText(page, name, text);
        else if (Host.Child(name, page) is { } t) Host.Set(t, "text", text);
    }

    /// <summary>UpdateGuildInfo (@0x14196b620).</summary>
    void UpdateGuildInfo()
    {
        string count = ClientFormat.Format(Common(1000), Book.MemberCount, Book.Capacity);
        if (acceptRequestPage != null) SetChildText(acceptRequestPage, "m_memberCountText", count);   // :1810, with or without the info page
        if (infoPage == null) return;
        bool sm = IsStreamerMode;
        SetChildText(infoPage, "m_guildNameText", Ms2.Formats.Options.StreamerMode.GuildName(Book.GuildName, sm));
        SetChildText(infoPage, "m_createdDayText", AchieveTexts.FormatDate(Book.Info?.CreateTime ?? 0));
        SetChildText(infoPage, "m_guildMemberCountText", count);
        SetChildText(infoPage, "m_guildNotifyText", Ms2.Formats.Options.StreamerMode.GuildNotice(Book.Info?.Notice ?? "", sm));
        void Total(string clip, string icon, long value)
        {
            if (Native != null) { Native.SetText(infoPage, clip, GroupText(value)); return; }
            if (Host.Child(clip, infoPage) is not { } c) return;
            if (Host.Child("m_totalIcon", c) is { } i) Host.Invoke(i, "gotoAndStop", icon);   // vfunc_15
            SetChildText(c, "m_totalText", ClientFormat.Format("{0}", GroupText(value)));
        }
        Total("m_totalTrophy", "trophy", Book.TotalTrophy);
        Total("m_totalItemLevel", "itemLevel", Book.TotalItemLevel);
        Total("m_totalCharLevel", "charLevel", Book.TotalCharLevel);
        SetGuildExpEvent(IsGuildExpEventRunning());   // :1808
    }

    /// <summary>UIGuildDialog::IsGuildExpEventRunning (uiguilddialog.cpp:3171): CGameEventValueGuildExp::GetRate() above 0 as an unsigned value
    /// (<see cref="GuildGameEvents.ExpEventRunning"/>). Default: no event.</summary>
    public Func<bool> GuildExpEventRunning = () => false;
    bool IsGuildExpEventRunning() => GuildExpEventRunning();

    /// <summary>CGameEventValueGuildExp::GetRate (gameevent.cpp:3290), read as an unsigned value by the gauge tooltip. Default: no event.</summary>
    public Func<int> GuildExpRate = () => 0;
    /// <summary>The tooltip's raid line is added with this feature (IsFeatureEnabled(0x79)).</summary>
    public const int RaidFeature = 0x79;

    /// <summary>
    /// vfunc_45 (@0x141962650, uiguilddialog.cpp:431-562): the movie's "getTooltip" by the name of the control: campionship_grade (the
    /// seven grades' names and points of the season, none without one), member_memo (the member's memo, align 5), m_expInfo and
    /// m_goldInfo (the info texts, with the raid line under feature 0x79; align 1), m_guildLevelGauge (the exp of the level, with the
    /// event bonus; align 1) and m_participate (the local player's two counts).
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0) return null;
        switch (Rt.ToString(args[0]))
        {
            case "campionship_grade":
            {
                var obj = new AsTooltip { ["tooltip"] = "guild_champion_ship_tooltip" };
                obj.SetTooltipAlign(7);
                for (int grade = 1; grade < 8; grade++)
                {
                    var season = Book.GetSeason();
                    if (season.Id == 0) return null;
                    obj["rankName" + grade] = ClientFormat.Format("{0}", StringTableText(0x2d, grade));
                    obj["score" + grade] = ClientFormat.Format(Common(0x3f7), season.GetRankPoints(grade));
                }
                return obj;
            }
            case "member_memo":
            {
                if (args.Length < 2 || Book.FindMemberByName(RealName(Rt.ToString(args[1]))) is not { } member || member.Memo.Length < 1) return null;
                if (IsStreamerMode) return null;            // the memo is not drawn on the row either
                return TextTooltip(member.Memo, 5);
            }
            case "m_expInfo":
            {
                string text = CommonByKey("s_guild_ui_info_guild_exp_tooltip");
                if (FeatureEnabled(RaidFeature)) text += CommonByKey("s_guild_ui_info_guild_raid_tooltip");
                return TextTooltip(text, 1);
            }
            case "m_goldInfo":
            {
                if (Book.Property(Book.GuildLevel) is not { } property) return null;
                string text = ClientFormat.Format(CommonByKey("s_guild_ui_info_guild_fund_tooltip"), GroupText((int)property.FundMax));
                if (FeatureEnabled(RaidFeature)) text += CommonByKey("s_guild_ui_info_guild_raid_tooltip");
                return TextTooltip(text, 1);
            }
            case "m_guildLevelGauge": return GuildLevelGaugeTooltip();
            case "m_participate":
            {
                if (PlayerName() is not { } name || Book.FindMemberByName(name) is not { } member) return null;
                return TextTooltip(ClientFormat.Format(Common(0x3f6), member.Fe0, member.Fe4), -1);
            }
        }
        return null;
    }

    /// <summary>ASTooltip(1, 2) with the text: the align is set when given (-1: not set); none for an empty text.</summary>
    static AsTooltip TextTooltip(string text, int align)
    {
        var tip = new AsTooltip();
        if (align >= 0) tip.SetTooltipAlign(align);
        return tip.ApplyTextTooltip(text) ? tip : null;
    }

    /// <summary>The "m_guildLevelGauge" case (uiguilddialog.cpp:504-538): the exp the guild has of its level and what the level needs;
    /// with a guild exp event the bonus factor (1 + rate / 10000, one decimal unless whole) is in the text; the last level says it is the max.</summary>
    AsTooltip GuildLevelGaugeTooltip()
    {
        int exp = Book.Info?.Exp ?? 0;
        int level = LevelByExp(exp);
        if (level <= 0) return null;
        int prev = AccumExp(level - 1), next = AccumExp(level);
        int need = next - prev, have = exp - prev;
        float bonus = 1.0f + (float)(uint)GuildExpRate() / (float)GuildBook.BonusRateScale;
        string text;
        if (bonus > 1.0f)
        {
            int tenth = (int)(bonus * 10.0f);
            string shown = tenth % 10 > 0 ? bonus.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                                          : bonus.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            text = ClientFormat.Format(CommonByKey("s_guild_ui_info_guild_exp_event"), shown, have, need);
        }
        else text = ClientFormat.Format(CommonByKey("s_guild_ui_info_guild_exp"), have, need);
        if (MaxLevel() == level) text = CommonByKey("s_guild_ui_info_guild_exp_max");
        return TextTooltip(text, 1);
    }

    /// <summary>UIGuildDialog::SetGuildExpEvent (@0x14196e270, uiguilddialog.cpp:2073): "setGuildExpEvent"(show) on the Info page when it
    /// exists. CGuildManager::SetGuildExpEvent (@0x1413bd640) calls it from GameEventGuildExp::OnStart and vfunc_6 (gameevent.cpp:3350-3362).</summary>
    public void SetGuildExpEvent(bool show)
    {
        if (infoPage == null) return;
        Tell(infoPage, "setGuildExpEvent", show);
    }

    /// <summary>UpdateGuildExp (@0x14196e0a0, uiguilddialog.cpp:2046): setGuildExp(level, max, rate) on the Info page.</summary>
    void UpdateGuildExp()
    {
        if (infoPage == null) return;
        int exp = Book.Info?.Exp ?? 0;
        int level = LevelByExp(exp);
        if (level <= 0) return;
        int prev = AccumExp(level - 1), next = AccumExp(level);
        float rate = (float)(exp - prev) / (float)(next - prev);
        if (rate < 0f) rate = 0f;
        if (rate > 1f) rate = 1f;
        bool max = false;
        if (MaxLevel() == level) { max = true; rate = 1f; }
        Tell(infoPage, "setGuildExp", level, max, rate);
    }

    /// <summary>FUN_14196e2c0: the fund text on the Info page.</summary>
    void SetGuildFund()
    {
        if (NoMovie) return;
        if (infoPage != null) Tell(infoPage, "setGuildFund", GroupText(Book.Info?.Fund ?? 0));
    }

    /// <summary>FUN_14196b3a0: the player's name on the root and the player's rights on the Info page.</summary>
    void SetPlayer()
    {
        if (NoMovie || PlayerName() is not { } name) return;
        Tell(Host.Entity, "setPlayer", MemberLabel(name));    // the root reads the rights of the row with this name (haveAuth)
        if (infoPage != null)
            Tell(infoPage, "setPlayer", Book.IsMaster(name), Book.HasMemberPermission(name, 8), Book.HasMemberPermission(name, 0x40));
    }

    /// <summary>SetMasterInfo (@0x14196c860): the master's name on the root, and on the Info page the name, the rank text and the mark.</summary>
    void SetMasterInfo()
    {
        if (NoMovie || Book.MasterMember is not { } master) return;
        string grade = "";
        if (Book.GetGrade(master.Grade) is { } g)
            grade = ClientFormat.Format(Common(0x3d9), (ushort)master.Level, JobName(master.JobCode), g.Name);
        string mark = ImagePath(master.CharId, master.Code);
        Tell(Host.Entity, "setMasterInfo", MemberLabel(master.Name));
        if (infoPage != null) Tell(infoPage, "setMasterInfo", MemberLabel(master.Name), grade, mark);
    }

    /// <summary>SetGradeInfo (@0x14196cd30): the grades 0..5 to the root and the Manager page.</summary>
    void SetGradeInfo()
    {
        if (NoMovie) return;
        var rows = new List<object>();
        for (int i = 0; i < 6; i++)
        {
            if (Book.GetGrade(i) is not { } g) continue;
            rows.Add(Host.Obj(("gradeRank", i), ("gradeName", g.Name), ("gradeAuth", g.Permissions)));
        }
        Tell(Host.Entity, "setGradeInfo", rows);
        if (managePage != null) Tell(managePage, "setGradeInfo", rows);
    }

    /// <summary>FUN_141975620: the member rows to the root and the Member page.</summary>
    void BuildMembers()
    {
        if (NoMovie) return;
        var rows = new List<object>();
        foreach (var m in Book.Members) rows.Add(MemberRow(m));
        Tell(Host.Entity, "buildGuildMembers", rows);
        if (memberPage != null) Tell(memberPage, "buildGuildMembers", rows);
        if (managePage != null) Tell(managePage, "buildGuildMembers", rows);
    }

    /// <summary>FUN_1419771b0 (:3462): one member's row.</summary>
    object MemberRow(GuildMember m)
    {
        bool sm = IsStreamerMode;
        string location;
        if (m.Offline != 0)
        {
            string time;
            if (m.LastSeen == 0) time = Common(0x3d6);
            else
            {
                var span = TimeSpan.FromSeconds(ServerTime() - m.LastSeen);
                if (span.Days > 0) time = ClientFormat.Format(Common(0x3d2), (long)span.Days);
                else if (span.Hours > 0) time = ClientFormat.Format(Common(0x3d3), span.Hours);
                else if (span.Minutes > 0) time = ClientFormat.Format(Common(0x3d4), span.Minutes);
                else time = Common(0x3d5);
            }
            location = ClientFormat.Format(Common(0x3d7), time);
        }
        else if (m.Channel == 0 || sm) location = MapName(m.MapId);
        else location = ClientFormat.Format(Common(0x3d8), m.Channel, MapName(m.MapId));
        string grade = Book.GetGrade(m.Grade)?.Name ?? "";
        string info = ClientFormat.Format(Common(0x3d9), (ushort)m.Level, JobName(m.JobCode), grade);
        bool master = Book.IsMaster(m.Name);
        bool me = PlayerCharId() is { } id && id == m.CharId;
        return Host.Obj(
            ("charname", MemberLabel(m.Name)), ("location", location), ("memberInfo", info), ("trophy", m.TrophyTotal), ("level", (int)(ushort)m.Level),
            ("jobCode", m.JobCode), ("contribution", m.Contribution), ("totalContribution", (uint)m.TotalContribution),
            ("itemLevel", (uint)m.ItemLevel), ("memo", Ms2.Formats.Options.StreamerMode.MemoOrAddress(m.Memo, sm)), ("imgpath", ImagePath(m.CharId, m.Code)),
            ("master", master), ("isMe", me), ("grade", m.Grade), ("raid", m.RaidTotal), ("offline", m.Offline));
    }

    public override void OnStreamerModeChanged()
    {
        if (IsClosed || NoMovie) return;
        UpdateGuildInfo();
        UpdateStorageHistory();
        UpdateRaidHistory();
        // the rows are kept by the drawn name: the list is built again (a refresh of a row would add it a second time)
        BuildMembers();
        SetMasterInfo();
        SetPlayer();
        OnRequestsForGuild();
        BuildSearchGuild(0);
        BuildSearchMy();
        UpdateBelongGuildText();
        UpdatePvpHistory();
    }

    /// <summary>A guild player's name as the pages draw it and send it back (<see cref="UiController.RealName"/>).</summary>
    string MemberLabel(string name) => ShownName(name, PlayerName() is { } own && own == name);

    /// <summary>SetPageVisible (@0x141969870): vfunc_4.</summary>
    void SetPageVisible(object page, bool visible)
    {
        if (page == null) return;
        if (Native != null) Native.SetPageVisible(page, visible);
        else Host.SetVisible(page, visible);
    }

    /// <summary>EnsurePageCreated (@0x141969d10): false when made already; else ASUIComponent(linkage, 2) added to the movie
    /// root (m_90) at (0xa8, 0x50).</summary>
    bool EnsurePageCreated(string linkage, ref object page)
    {
        if (page != null) return false;
        if (Native != null) return (page = Native.MakePage(linkage)) != null;
        var cls = Host.RT.GetClass(linkage);
        if (cls == null) return false;
        object v = null;
        Host.RT.Guard("create " + linkage, () => v = Host.RT.Construct(cls, Array.Empty<object>()));
        if (v == null) return false;
        page = v;
        Host.Invoke(Host.Entity, "addChild", v);
        Host.Set(v, "x", 0xa8);                             // SetPositionInt(0xa8, 0x50)
        Host.Set(v, "y", 0x50);
        return true;
    }

    /// <summary>CreateJoinPage (@0x141969ee0): made now, SendGuildMode86 and FUN_14196d660.</summary>
    void CreateJoinPage()
    {
        if (EnsurePageCreated("guild_join_page", ref joinPage))
        {
            Book.SendMyRequests();
            BuildSearchMy();
        }
    }

    void OnSearchRefresh(int page)
    {
        if (!IsClosed) BuildSearchGuild(page);
    }

    /// <summary>FUN_14196d0c0 (:1926): the search results' page (9 rows) on the Join page; a page past the end is page 1.
    /// <paramref name="page"/> 0 keeps the page.</summary>
    public void BuildSearchGuild(int page)
    {
        if (joinPage == null || NoMovie) return;
        if (page != 0) searchPage = page;
        var results = Book.SearchResults;
        int start = (searchPage - 1) * SearchPageSize;
        if ((uint)results.Count <= (uint)start)            // size_t compare
        {
            start = 0;
            searchPage = 1;
        }
        int end = Math.Min(start + SearchPageSize, results.Count);
        int pages = results.Count / SearchPageSize + (results.Count % SearchPageSize != 0 ? 1 : 0);
        var rows = new List<object>();
        for (int i = start; i < end; i++)
        {
            var g = results[i];
            if (g == null) continue;
            var row = new List<(string, object)>
            {
                ("guildName", Ms2.Formats.Options.StreamerMode.GuildName(g.Name, IsStreamerMode)),
                ("guildSn", MailTexts.IdText(g.GuildId)),
                ("guildLevel", LevelByExp(g.Exp)),
                ("masterName", MemberLabel(g.MasterName)),
                ("trophy", g.TrophyTotal),
                ("capacityText", ClientFormat.Format("{0} / {1}", g.MemberCount, g.Capacity)),
            };
            if (Book.FindRequestByGuild(g.GuildId) is { } request)  // FUN_1413c8000
            {
                row.Add(("requestSn", MailTexts.IdText(request.Id)));
                row.Add(("state", 1));
            }
            else row.Add(("state", 0));
            rows.Add(Host.Obj(row.ToArray()));
        }
        Tell(joinPage, "buildSearchGuild", searchPage, pages, rows);   // FUN_141979e60
    }

    /// <summary>FUN_14196d660 (:1976): this character's join requests on the Join page.</summary>
    public void BuildSearchMy()
    {
        if (joinPage == null || NoMovie || IsClosed) return;
        var rows = new List<object>();
        foreach (var r in Book.MyRequests)
        {
            if (r == null) continue;
            rows.Add(Host.Obj(
                ("guildName", Ms2.Formats.Options.StreamerMode.GuildName(r.GuildName, IsStreamerMode)),
                ("guildSn", MailTexts.IdText(r.GuildId)),
                ("guildLevel", LevelByExp(r.Exp)),
                ("requestSn", MailTexts.IdText(r.Id)),
                ("masterName", MemberLabel(r.MasterName)),
                ("state", 1),
                ("trophy", r.TrophyTotal),
                ("capacityText", ClientFormat.Format("{0} / {1}", r.MemberCount, r.Capacity))));
        }
        Tell(joinPage, "buildSearchMy", rows);                        // InvokeWithArray
    }

    /// <summary>The master's name check of onChangeMaster, onChangeMemberGrade and onExpelMember: the master's own name
    /// (CStringW ==, case-sensitive) is the notice BlockFormat(0x3e1).</summary>
    bool IsMasterName(string name)
    {
        if (Book.MasterMember is not { } master || name != master.Name) return false;
        Book.ShowNotice(Common(0x3e1));
        return true;
    }

    /// <summary>vfunc_28 (@0x1419634e0, :652) and FUN_1419681b0 (:1261): the movie's calls.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        string Str(int i) => i < args.Length ? Rt.ToString(args[i]) ?? "" : "";
        int Int(int i) => i < args.Length ? (int)Rt.ToNumber(args[i]) : 0;
        float Float(int i) => i < args.Length ? (float)Rt.ToNumber(args[i]) : 0;
        switch (name.ToLowerInvariant())
        {
            case "oncategorychanged":
                if (args.Length > 0) OpenCategoryPage(Str(0));
                return true;
            case "onclickcreateguild":
            {
                if (Model.Blocks?.Blocked(CreateGuildAction, null) == true) return false;   // :737 FindBlockedAction(7) -> ShowBlockNotice(.., listener 0)
                var box = MessageBoxQueue.Create(5, ClientFormat.Format(Common(0x3db), CreatePrice(), NameLengthMin(), NameLengthMax()),
                    this, "createGuild");
                box.SetInput(0, "", NameLengthMax(), 0, 0);
                ShowBox(box);
                return true;
            }
            case "onsearchguild":
                if (!NoMovie) Tell(Host.Entity, "showPropensity", Book.SearchPropensity, 1, true);
                return true;
            case "onsearchguildbyname":
            {
                var box = MessageBoxQueue.Create(5, CommonByKey("s_guild_ui_search_search_name"), this, "serachGuildName");
                box.SetButtonPreset(2);
                ShowBox(box);
                return false;                   // the client falls through to its return 0
            }
            case "onsearchprepage":
                searchPage--;
                if (searchPage < 1) searchPage = 1;
                BuildSearchGuild(0);
                return true;
            case "onsearchnextpage":
                searchPage++;
                BuildSearchGuild(0);
                return true;
            case "onrequestjoin":
                if (args.Length > 0) Book.Join(unchecked((long)ReservedWords.ParseUInt64(Str(0))));          // FUN_140718350
                return true;
            case "onrequestcanceljoin":
                if (args.Length > 0) Book.CancelJoin(unchecked((long)ReservedWords.ParseUInt64(Str(0))));
                return true;
            case "onacceptmemeber":                   // the movie's spelling
                if (args.Length > 0) Book.Respond(unchecked((long)ReservedWords.ParseUInt64(Str(0))), true);
                return true;
            case "onrejectmember":
                if (args.Length > 0) Book.Respond(unchecked((long)ReservedWords.ParseUInt64(Str(0))), false);
                return true;
            case "onacceptmemberprevpage":
                acceptPage--;
                if (acceptPage < 1) acceptPage = 1;
                OnRequestsForGuild();
                return true;
            case "onacceptmembernextpage":
                acceptPage++;
                OnRequestsForGuild();
                return true;
            case "onguildskilluse":
                if (args.Length > 0) GuildSkillUseBox(Int(0));
                return true;
            case "onguildmemberskilluse":
                if (args.Length > 0) PersonalSkillUseBox(Int(0));
                return true;
            case "onguildskillupgrade":
            case "onguildmemberskillupgrade":
                if (args.Length > 0) SkillUpgradeBox(Int(0));
                return false;                   // the client's chain ends without a return 1
            case "onguildmemberpopupmenu":
                // :811: x, y, the name; FindMemberByName, then PopUpMenuFromGuildMember on the 0x4e39 menu
                if (args.Length > 2 && Book.FindMemberByName(RealName(Str(2))) is { } clicked) MemberPopupRequested?.Invoke(Float(0), Float(1), clicked);
                return true;
            case "onacceptguildmemeberpopupmenu":
                // :1379: x, y, ParseUInt64W(the id text), the name; FindPopupMenu(0x4e39), CopyOwnGuild, FUN_141a7f090(info, name, id, account, 0xd, 1)
                if (args.Length > 0) RequestPopupRequested?.Invoke(Float(0), Float(1), unchecked((long)ReservedWords.ParseUInt64(Str(2))), RealName(Str(3)));
                return true;
            case "onsearchguildmasterpopupmenu":
                // :1313: x, y, the name; FindSearchResultByName(name) gives the master's id (0 without a result)
                if (args.Length > 0)
                {
                    string masterName = RealName(Str(2));
                    PopupRequested?.Invoke(Float(0), Float(1), Book.FindSearchResultByName(masterName)?.MasterId ?? 0, masterName);
                }
                return true;
            case "onopendungeondialog":
                OpenDungeonRoomDialog?.Invoke(DungeonRoomGroupType);
                return true;
            case "onbreakguild":
                AskInGuild(MessageBoxQueue.Create(1, AboutGuild(0x3df), this, "breakGuild"));   // ShowMessageBox(BlockFormat(0x3df), 1, ...)
                return true;
            case "onleaveguild":
                ConfirmLeave();
                return true;
            case "onsetpropensity":
                if (args.Length > 0 && Int(0) == 1)
                {
                    Book.SearchPropensity = Int(1);
                    Book.Search(false);             // SendGuildMode87(false)
                }
                else if (args.Length > 0 && Int(0) == 2)
                    Book.SetPropensity(Book.PropensityFocus, Int(1));       // SendGuildMode68(FUN_1404d1860(), value)
                return true;
            case "onchageregistsearch":                 // the movie's spelling (:1423)
                if (args.Length > 0) Book.SetPropensity(Rt.ToBoolean(args[0]) ? 1 : 0, Book.Propensity);
                if (!Book.Waiting) UpdateListed();
                return true;
            case "onclickdonate":
            {
                // :680: the movie root (m_30) gets showDonatePopup(count, max, s_guild_ui_donate_popup of the meso text,
                // count and max); at the property's donationMax the box s_guild_err_donateMax instead. No member or no
                // property is the client's return 0.
                if (NoMovie) return true;
                if (PlayerName() is not { } me || Book.FindMemberByName(me) is not { } member) return false;
                if (Book.Property(Book.GuildLevel) is not { } property) return false;
                int count = Book.DonationToday(member), max = property.DonationMax;
                if (count >= max) { ShowBox(MessageBoxQueue.Create(0, CommonByKey("s_guild_err_donateMax"), null, "")); return true; }
                string text = ReplaceValueWords(ClientFormat.Format(CommonByKey("s_guild_ui_donate_popup"), GroupText(DonateMeso()), count, max));
                Tell(Host.Entity, "showDonatePopup", count, max, text);
                return true;
            }
            case "ondonate":
                if (args.Length > 0) Book.Donate(Int(0));      // :706: FUN_1413b8540(PopInt)
                return true;
            case "onclickattend":
                Book.Attend();                                  // :714: SendGuildMode15
                return true;
            case "onclickenterhouse":
                Book.EnterHouse();                              // :675: CGuildManager::FUN_1413ba4b0
                return true;
            case "oneventopen":
                if (args.Length > 0) Book.OpenEvent(Int(0));    // :1164: CGuildManager::FUN_1413ba080(PopInt)
                return false;                   // the client's chain ends without a return 1
            case "oneventjoin":
                if (args.Length > 0) Book.JoinEvent(Int(0));    // :1173: SendGuildMode100(PopInt)
                return false;
            case "openupgradepopup":
                UpgradePopupRequested?.Invoke();                // :1182: CUIService::ToggleDialog(0x4f2e)
                return true;
            case "onupgradenpc":
                if (args.Length > 0) NpcUpgradeBox(Int(0));     // :1187
                return true;
            case "onsend":
                // :753: FUN_141974ed0 (:3022, the movie with a title and a body in m_guildMail) asks sendMail with the box of
                // BlockFormat(0x238), else the notice of common 0x244
                if (MailText() is { Title.Length: > 0, Body.Length: > 0 }) AskInGuild(MessageBoxQueue.Create(1, Common(0x238), this, "sendMail"));
                else Book.NoticeId(0x244);
                return true;
            case "onextendcapacity":
                ExtendCapacityBox();
                return true;
            case "onregistpvp":
                RegistPvp();
                return true;
            case "onunregistpvp":
                // :1054: without the championship right (0x100) the box of common 0x3f2, else unregistPvP with the box of BlockFormat(0x3f1)
                if (!Book.HasMemberPermission(Book.PlayerName() ?? "", 0x100)) ShowBox(MessageBoxQueue.Create(0, Common(0x3f2), null, ""));
                else AskInGuild(MessageBoxQueue.Create(1, Common(0x3f1), this, "unregistPvP"));
                return true;
            case "onjoinpvp":
                // :1065: no target guild asks to take the championship (ShowChampionGuildConfirm), else SendPVPMode3
                if (Book.TargetGuildId == 0) ShowChampionGuildConfirm();
                else Book.JoinPvp();
                return true;
            case "onchangedinformarenamatching":
                if (args.Length > 0) SetInformArena(Rt.ToBoolean(args[0]));   // :1073: PopBool into the etc option, saved
                return true;
            case "onclickinvitemember":
            {
                // :666: CreateMessageBox(5, BlockFormat(0x3da), "addMember"), SetInput(2, "", 0, 0, 0)
                var box = MessageBoxQueue.Create(5, Common(0x3da), this, "addMember");
                box.SetInput(2, "", 0, 0, 0);
                AskInGuild(box);
                return true;
            }
            case "ongiftguilditem":
            {
                // :1210: the receiver, the item id, the rank and the count; the gift sent (all checks passed) and the page made: onGiftPopDown
                if (args.Length == 0) return true;
                var item = new GuildStorageItem(Int(1), (ushort)Int(2), Int(3), false, false, false, false);
                if (Book.SendStorageGift(item, RealName(Str(0))) && storagePage != null && !NoMovie) Tell(storagePage, "onGiftPopDown");
                return true;
            }
            case "requeststoragehistory":
                Book.SendGuildMode112();                // :1223
                return true;
            case "onchangemark":
                OpenGuildMarkUpload?.Invoke();          // :761
                return true;
            case "onchangenotify":
            {
                // :766: CreateMessageBox(0xb, BlockFormat(0x3dc), "changeNotify"), SetInput(0, GetNotice(), 300, 1, 0x14)
                var box = MessageBoxQueue.Create(0xb, Common(0x3dc), this, "changeNotify");
                // streamer mode: the notice is not drawn, so the box starts empty (an empty answer sends nothing)
                box.SetInput(0, IsStreamerMode ? "" : Book.GuildNotice, 300, 1, 0x14);
                AskInGuild(box);
                return true;
            }
            case "onchangepropensity":
            {
                // :776: showPropensity(GetPropensity(), 2, IsMaster(the local player)); nothing without a local player
                if (PlayerName() is not { } me || NoMovie) return true;
                Tell(Host.Entity, "showPropensity", Book.Propensity, 2, Book.IsMaster(me));
                return true;
            }
            case "onclickmemobutton":
            {
                // :829: only the local player's own row (CStringW !=, case-sensitive) opens the memo box; the client then
                // falls through to its return 0
                if (args.Length == 0) return false;
                if (PlayerName() is not { } me || me != RealName(Str(0))) return true;
                var box = MessageBoxQueue.Create(5, CommonByKey("s_guild_ui_memo"), this, "changeMemo");
                box.SetInput(0, "", 0x14, 0, 0);
                AskInGuild(box);
                return false;
            }
            case "onchangemaster":
            {
                // :848: not the master; a member of the name; m_strName, then the box 0x14 FormatStringId(0x3e2, name)
                if (args.Length == 0) return true;
                string target = RealName(Str(0));
                if (IsMasterName(target) || Book.FindMemberByName(target) == null) return true;
                masterTarget = target;
                var masterBox = MessageBoxQueue.Create(0x14, ClientFormat.Format(Common(0x3e2), MemberLabel(masterTarget)), this, "changeMaster");
                SetCharacterCard(masterBox, Book.FindMemberByName(target));       // :858
                AskInGuild(masterBox);
                return true;
            }
            case "onchangemembergrade":
                // :874: not the master, then SendGuildMode10(name, grade)
                if (args.Length > 0 && RealName(Str(0)) is var graded && !IsMasterName(graded)) Book.SetMemberGrade(graded, Int(1));
                return true;
            case "onexpelmember":
            {
                // :890: as onChangeMaster with m_strDesc, 0x3e3 and the tag expelMember
                if (args.Length == 0) return true;
                string target = RealName(Str(0));
                if (IsMasterName(target) || Book.FindMemberByName(target) == null) return true;
                expelTarget = target;
                var expelBox = MessageBoxQueue.Create(0x14, ClientFormat.Format(Common(0x3e3), MemberLabel(expelTarget)), this, "expelMember");
                SetCharacterCard(expelBox, Book.FindMemberByName(target));        // :910
                AskInGuild(expelBox);
                return true;
            }
            case "onclickopenmayview": return OpenRanks(1, RankUrl);
            case "onopenguildrank": return OpenRanks(1, RealtimeRankUrl);
            case "onviewpvprank": return OpenRanks(5, PvpRankUrl);
            case "onchangegrade":                       // (:931) the client falls through to return 0
            {
                if (args.Length == 0 || GradeEdits(args[0]) is not { } grades || NoMovie) return false;
                var errors = new System.Text.StringBuilder();
                foreach (var (i, gradeName, auth) in grades)
                {
                    if (Book.GetGrade(i) is not { } old) continue;
                    if (old.Name == gradeName && old.Permissions == auth) continue;
                    if (Book.CheckGradeName?.Invoke(gradeName) is { } ban)
                    {
                        if (ban.Length != 0)
                        {
                            if (errors.Length != 0) errors.Append('\n');
                            errors.Append(ClientFormat.Format(Common(0x423), old.Name, ban));
                        }
                        continue;
                    }
                    Book.SetGrade(i, new GuildGrade(old.Grade, gradeName, auth));
                }
                if (errors.Length != 0) ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Common(0x422), errors.ToString()), null, ""));
                return false;
            }
            case "onchagegradeerror":                   // the movie's spelling (:916); the client falls through to return 0
            {
                if (args.Length == 0) return false;
                int error = Int(0);
                string text = error == 1 ? Common(999) : error == 2 ? Common(0x3e1) : "";
                if (text.Length > 0) Book.ShowNotice(text);
                return false;
            }
        }
        return false;
    }

    /// <summary>The names and rights of an onChangeGrade by their place: the movie's array of objects, or the rows of the window drawn
    /// by the engine.</summary>
    List<(int Index, string Name, int Rights)> GradeEdits(object from)
    {
        var all = new List<(int, string, int)>();
        if (from is GuildGradeRow[] rows)
        {
            foreach (var g in rows) all.Add((g.Index, g.Name, g.Rights));
            return all;
        }
        if (from is not AsArray grades) return null;
        for (int i = 0; i < grades.Items.Count; i++)
            if (grades.Items[i] is AsObject row)               // FUN_1409e7dc0: an object or null
                all.Add((i, Rt.ToString(Host.Get(row, "gradeName")) ?? "", (int)Rt.ToNumber(Host.Get(row, "gradeAuth"))));     // Value::GetInt
        return all;
    }

    string SkillName(Ms2.Formats.World.GuildSkillTable.Skill s) => EffectText((uint)s.AdditionalEffectId, (ushort)s.AdditionalEffectLevel, "name");

    /// <summary>OnExtendCapacity of the global client (@0x140d66680 there), in the older guilds only: the question with the price
    /// and the places of the next step, or the refusal when there is none. The texts are by key: that client's ids (0x3f0, 0x3f1) are other
    /// texts here.</summary>
    void ExtendCapacityBox()
    {
        if (!Book.OldLevels) return;
        if (Question() == null) ShowBox(MessageBoxQueue.Create(0, CommonByKey("s_guild_ui_extend_max"), null, ""));
        else AskPrice(Question, () => Book.ExtendCapacity());

        MessageBoxData Question()
        {
            int next = OldGuildLevels.NextPlaces(Book.Capacity), price = OldGuildLevels.NextPlacesPrice(Book.Capacity);
            return next <= 0 || price <= 0 || !Book.CanExtendCapacity ? null
                : MessageBoxQueue.Create(1, ClientFormat.Format(CommonByKey("s_guild_ui_extend_member"), price, next), null, "");
        }
    }

    /// <summary>OnGuildSkillUse (uiguilddialog.cpp:1084): a type 0x1f box of s_guild_ui_skill_use_skill (the _event text for an event
    /// skill) with the cost after the sale and the skill's name, the yes / no preset, the terms check box and the skill id as
    /// its argument; yes (FUN_141974ba0 @0x141974ba0) is <see cref="GuildBook.UseSkill"/>. FUN_14151f200
    /// (<see cref="NextBox"/>) closes the open box first.</summary>
    void GuildSkillUseBox(int id)
    {
        if (GuildSkillUseQuestion(id) == null) return;
        NextBox();
        AskPrice(() => GuildSkillUseQuestion(id), () => Book.UseSkill(id));
    }

    MessageBoxData GuildSkillUseQuestion(int id)
    {
        int level = Book.SkillLevel(id);
        if (Book.SkillTable?.Get(id, level) is not { } s) return null;
        string cost = GroupText(Book.SkillCostWithEventDiscount(s.Id, s.Level));
        string msg = ClientFormat.Format(CommonByKey(Book.FromEventFund(s) ? "s_guild_ui_skill_use_skill_event" : "s_guild_ui_skill_use_skill"), cost, SkillName(s));
        var box = new MessageBoxData(0x1f) { Msg = ReplaceValueWords(msg) };
        box.SetButtonPreset(2);
        box.Append(id);
        box.SetCheckbox0(CommonByKey("s_guild_ui_skill_use_skill_term_agree"), false);
        box.SetAgreement(false);
        return box;
    }

    /// <summary>OnGuildMemberSkillUse (:1115): a yes / no box (type 1) of s_guild_ui_skill_use_personal_skill with the discounted
    /// cost and the name, for a personal skill only; yes (FUN_141974bf0) is <see cref="GuildBook.UsePersonalSkill"/>.</summary>
    void PersonalSkillUseBox(int id) => AskPrice(() => PersonalSkillUseQuestion(id), () => Book.UsePersonalSkill(id));

    MessageBoxData PersonalSkillUseQuestion(int id)
    {
        int level = Book.SkillLevel(id);
        if (Book.SkillTable?.Get(id, level) is not { IsPersonal: true } s) return null;
        string msg = ClientFormat.Format(CommonByKey("s_guild_ui_skill_use_personal_skill"),
            GroupText(Book.PersonalSkillDiscountedCost(id, level)), SkillName(s));
        var box = MessageBoxQueue.Create(1, ReplaceValueWords(msg), null, "");
        box.Append(id);
        return box;
    }

    /// <summary>OnGuildSkillUpgrade / OnGuildMemberSkillUpgrade (:1141): a yes / no box (type 1) of
    /// s_guild_ui_event_skill_upgrade_popup (s_guild_ui_skill_upgrade_popup) with the next level's upgrade cost, the name and the
    /// next level; both rows must exist. Yes (OnUpgradeSkillConfirm @0x141974c40) is <see cref="GuildBook.UpgradeSkill"/>.</summary>
    void SkillUpgradeBox(int id) => AskPrice(() => SkillUpgradeQuestion(id), () => Book.UpgradeSkill(id));

    MessageBoxData SkillUpgradeQuestion(int id)
    {
        int level = Book.SkillLevel(id);
        if (Book.SkillTable?.Get(id, level) is not { } cur || Book.SkillTable.Get(id, level + 1) is not { } next) return null;
        string msg = ClientFormat.Format(CommonByKey(Book.FromEventFund(next) ? "s_guild_ui_event_skill_upgrade_popup" : "s_guild_ui_skill_upgrade_popup"),
            GroupText(next.UpgradeCost), SkillName(cur), level + 1);
        var box = MessageBoxQueue.Create(1, msg, null, "");
        box.Append(id);
        return box;
    }

    /// <summary>OnUpgradeNpc (uiguilddialog.cpp:1187-1206): the next level's npc row must exist; a yes / no box (FUN_140d73f20(text, 1))
    /// of s_guild_ui_house_npc_upgrade_popup with the row's cost (FUN_1409404f0), its name (string table 0x3f) and the next level, or at
    /// level 0 of s_guild_ui_house_npc_upgrade_popup_first with the name. Yes (OnUpgradeNpcConfirm @0x141974c90) is
    /// <see cref="GuildBook.UpgradeNpc"/> of the kind kept in the box.</summary>
    void NpcUpgradeBox(int kind) => AskPrice(() => NpcUpgradeQuestion(kind), () => Book.UpgradeNpc(kind));

    MessageBoxData NpcUpgradeQuestion(int kind)
    {
        int level = Book.NpcLevel(kind);
        if (Book.Npcs?.Get(kind, level + 1) is not { } npc) return null;
        string name = StringTableText(0x3f, npc.StringKey);
        string msg = level == 0
            ? ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_upgrade_popup_first"), name)
            : ClientFormat.Format(CommonByKey("s_guild_ui_house_npc_upgrade_popup"), GroupText(npc.UpgradeCost), name, level + 1);
        var box = MessageBoxQueue.Create(1, msg, null, "");
        box.Append(kind);
        return box;
    }

    /// <summary>FUN_141974ed0 (@0x141974ed0, :3022) and OnSendMail's read: m_guildMail's m_title and m_content texts; null without
    /// the movie.</summary>
    (string Title, string Body)? MailText()
    {
        if (NoMovie) return null;
        if (Native != null) return Native.Mail;
        string title = "", body = "";
        if (Host.Child("m_guildMail") is { } mail)
        {
            if (Host.Child("m_title", mail) is { } t) title = Rt.ToString(Host.Get(t, "text")) ?? "";
            if (Host.Child("m_content", mail) is { } c) body = Rt.ToString(Host.Get(c, "text")) ?? "";
        }
        return (title, body);
    }

    /// <summary>OnSendMail (@0x1419751e0, :3044): the mail's title and body to SendGuildMail; sent, the movie's closeSendMailPopup.</summary>
    void SendMail()
    {
        if (MailText() is not { } mail) return;
        if (Book.SendMail(mail.Title, mail.Body)) Tell(Host.Entity, "closeSendMailPopup");
    }

    /// <summary>
    /// OnRegistPVP (:996): no running season is the box of common 0x3f3, a closed championship 0x3f4, no championship right (0x100)
    /// 0x3f2, the content shut down (0x19) the notice of common 0x2f7; then the members online (f158 0) at or over the championship
    /// level (<see cref="ChampionshipLevel"/>) are counted: 3 or more is the Pvp send of mode 1, fewer the box of
    /// BlockFormat(0x3ec, the level). The KMS exe overwrites the count with 10 (:1040), so its box never shows; the GMS2 client
    /// (@0x140d68645, <see cref="RegistCountsMembers"/>) keeps the count. The debug-mode send (CInputKeyHandler::IsDebugMode) is left out.
    /// </summary>
    void RegistPvp()
    {
        if (!Book.SeasonRunning()) { ShowBox(MessageBoxQueue.Create(0, Common(0x3f3), null, "")); return; }
        if (!GuildChampionshipOpen()) { ShowBox(MessageBoxQueue.Create(0, Common(0x3f4), null, "")); return; }
        if (!Book.HasMemberPermission(Book.PlayerName() ?? "", 0x100)) { ShowBox(MessageBoxQueue.Create(0, Common(0x3f2), null, "")); return; }
        if (PvpShutdown()) { Book.NoticeId(0x2f7); return; }
        int count = 0;
        foreach (var m in Book.Members)
            if (m != null && m.Offline == 0 && (ushort)m.Level >= ChampionshipLevel) count++;
        if (!RegistCountsMembers()) count = 10;                // the KMS exe's overwrite
        if (count >= 3) Book.SendPvp(1);
        else ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Common(0x3ec), ChampionshipLevel), null, ""));
    }

    /// <summary>ShowChampionGuildConfirm (@0x141974930, :2878): FormatStringId(0x3fa, the season's name, the guild's name) in a type
    /// 0x1f box tagged checkChampionGuild, button preset 2, check box common 0x9d0 set, no agreement.</summary>
    public void ShowChampionGuildConfirm()
    {
        var box = MessageBoxQueue.Create(0x1f, ClientFormat.Format(Common(0x3fa), Book.GetSeason().Name ?? "", Ms2.Formats.Options.StreamerMode.GuildName(Book.GuildName, IsStreamerMode)), this, "checkChampionGuild");
        box.SetButtonPreset(2);
        box.SetCheckbox0(Common(0x9d0), true);
        box.SetAgreement(false);
        AskInGuild(box);
    }

    /// <summary>The leave-guild question, ShowMessageBox(BlockFormat(0x3e0), 1, this dialog, "leaveGuild"): the dialog's own
    /// onLeaveGuild and the chat command's ConfirmLeaveGuild (usercommandcli.cpp:1992, @0x14136c880) both ask it, so the answer is
    /// this dialog's (<see cref="OnMessageBox"/>, SendGuildMode7) whether its movie is open or not.</summary>
    public void ConfirmLeave() => AskInGuild(MessageBoxQueue.Create(1, AboutGuild(0x3e0), this, "leaveGuild"));

    /// <summary>OnMessage (:560): a box's answer. The client closes the box (FUN_14151f200) unless an answer of 0
    /// with a one-part tag (which closes it first) or a two-part tag whose handler says to keep it; here the box closes
    /// through MessageBoxQueue.Next and the listener says it used the answer. No closed check, as in the client: the dialog lives with
    /// the HUD (RegisterDialog, uiservice.cpp:2474; CloseDialog keeps it registered), so a box is answered with the window closed;
    /// only the guild mail needs the movie, whose title and body it reads. A yes to a question asked in another guild
    /// (<see cref="AskInGuild"/>) only closes the box.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        bool close = true;
        var parts = (tag ?? "").Split(',', 2);   // FUN_14028cd00(tag, parts, L",", 2)
        bool otherGuild = askedInGuild.TryGetValue(parts[0], out long guild) && InOtherGuild(guild);
        if (button == 0 && !otherGuild)
        {
            if (parts.Length == 1)
            {
                MessageBoxQueue.Next();
                close = false;                  // the client closes the box first and no handler closes it again
                if (tag.StartsWith("breakGuild", StringComparison.Ordinal)) Book.Break();             // OnBreakGuild
                else if (tag.StartsWith("leaveGuild", StringComparison.Ordinal)) Book.Leave();       // SendGuildMode7
                else if (tag.StartsWith("expelMember", StringComparison.Ordinal)) { Book.Expel(expelTarget); expelTarget = ""; }      // SendGuildMode8(m_strDesc)
                else if (tag.StartsWith("changeMaster", StringComparison.Ordinal)) { Book.ChangeMaster(masterTarget); masterTarget = ""; }   // SendGuildMode63(m_strName)
                else if (tag.StartsWith("sendMail", StringComparison.Ordinal)) SendMail();                 // OnSendMail
                else if (tag.StartsWith("unregistPvP", StringComparison.Ordinal)) Book.SendPvp(2);       // SendOp::Pvp u8 2
            }
            else
            {
                string arg = parts[1];
                if (tag.StartsWith("createGuild", StringComparison.Ordinal)) close = Book.Create(arg);           // OnCreateGuild
                else if (tag.StartsWith("serachGuildName", StringComparison.Ordinal)) close = Book.SearchByName(arg);   // SendGuildMode88
                else if (tag.StartsWith("addMember", StringComparison.Ordinal)) close = arg.Length > 0 && Book.Invite(arg);           // OnAddMember @0x1419755a0
                else if (tag.StartsWith("changeNotify", StringComparison.Ordinal)) close = arg.Length > 0 && Book.SendText(1, arg);   // OnChangeNotify @0x141974df0
                else if (tag.StartsWith("changeMemo", StringComparison.Ordinal)) close = Book.SetMemo(arg);                           // OnChangeMemo @0x141974e70
                else if (tag.StartsWith("checkChampionGuild", StringComparison.Ordinal)) { Book.SendPvp(4); close = true; }   // SendPVPMode4
            }
        }
        if (close) MessageBoxQueue.Next();
        return true;
    }
}
