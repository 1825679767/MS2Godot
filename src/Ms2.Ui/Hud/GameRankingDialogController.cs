using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGameRankingDialog (client/ms2/uigamerankingdialog.cpp, UI id 0x4f24, type name "GameRankingDialog", movie
/// uigamerankingdialog): the game menu's rankings window. The left list holds the categories of Table/gameRankingCategory.xml
/// (feature tested), each with its sub categories (the jobs, the boss rooms or the arcade games, AddCategory); a category's
/// tab bar is its fixed tabs (the boss, world boss, fame challenge and trophy tabs) or its seasons (GetCategoryTabs); the rank
/// info line is the own rank, the description and the job image or icon (setRankInfo). The dialog object is kept between
/// opens: SelectCategory before OpenDialog picks the category its load shows (the PvP and guild windows' ranking buttons).
/// </summary>
/// <remarks>
/// Ranking rows, own rank and searches come from <see cref="RankingClient"/> (CGameRankingCli over POST /irrq.aspx).
/// The home visit (onMoveHome) is an event: the HUD runs FUN_1418fd330's gate and the box FUN_1418fde20 with kind 0x11
/// (<see cref="HomeVisitGate.TryRequestRankingVisit"/>), whose yes moves to the row's account.
/// </remarks>
public sealed class GameRankingDialogController : UiController
{
    public override string Movie => "uigamerankingdialog";
    public override string TypeName => Name;
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uigamerankingdialog.cpp:222)
    public const string Name = "GameRankingDialog";
    public const int UiId = 0x4f24;
    /// <summary>OnLoadComplete's feature (CFeatureManager 0x3f); without it the load fills nothing.</summary>
    public const int Feature = 0x3f;
    /// <summary>vfunc_73's content shutdown kind.</summary>
    public const int ShutdownContent = 0x32;
    /// <summary>The home visit box's kind (FUN_1418fde20) and the popup's menu type (FUN_141a7f090).</summary>
    public const int HomeVisitKind = 0x11, PopupMenuType = 0x11;
    /// <summary>The ranking member popup's info (x, y, 3, 2, 0, "", 0): mode 3, flags 2, type 0.</summary>
    public const int PopupFlags = 2;
    /// <summary>The string tables: the category names (0x34 stringGameRankingCategory), the job groups (0x4d jobGroupName), the
    /// room names (0x14 stringFieldEnterance) and the arcade names (0x20 stringArcadeName).</summary>
    public const int CategoryNameTable = 0x34, JobNameTable = 0x4d, RoomNameTable = 0x14, ArcadeNameTable = 0x20;
    public const string ArcadeImageDir = "./Data/Resource/Image/Map/Arcade/";
    public const string CategoryRenderer = "export_renderer_category", SubCategoryRenderer = "export_renderer_category_low";

    /// <summary>Unk_RankCat: a category of the left list (a table row, or a sub category with its parent's id).</summary>
    public sealed class Category
    {
        public int Id, Type, Sub, Parent;
        public string Label = "", Image = "", Url = "";
    }

    /// <summary>Unk_RankTab (CreateRankTab): a tab's label, tooltip and season id.</summary>
    public sealed class Tab
    {
        public string Label = "", Tooltip = "";
        public int SeasonId;
    }

    /// <summary>CGameRankingCli web ranking client; null keeps offline/empty behaviour for tests without web.</summary>
    public GameRankingClient RankingClient;
    /// <summary>PC::GetGuildName (uigamerankingdialog.cpp:1155) for guild trophy and guild PvP rankText.</summary>
    public Func<string> GuildName = () => "";
    /// <summary>FUN_141028be0(charId, image, 1, ""): profile picture path for markURL.</summary>
    public Func<long, string, string> ProfileImagePath = (_, image) => image ?? "";
    /// <summary>_waccess(GetDownloadFilePath(5, image), 4) == 0 (uigamerankingdialog.cpp:873).</summary>
    public Func<string, bool> ProfileImageExists = _ => true;
    /// <summary>FUN_141029590(guildId, image, "", ""): guild mark path for markURL.</summary>
    public Func<long, string, string> GuildMarkPath = (_, image) => image ?? "";
    /// <summary>_waccess(GetDownloadFilePath(6, image), 4) == 0 (uigamerankingdialog.cpp:873).</summary>
    public Func<string, bool> GuildMarkExists = _ => true;

    protected override string EntityMethod => "setList";
    /// <summary>The ctor (@0x140e2cc90, uigamerankingdialog.cpp:215) has no SetTweenEnabled: m_c4 stays 0, so the dialog opens without
    /// startOpen and CloseDialog unloads it at once.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>CFeatureManager::IsEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>CGameEventValueArcadeOpen::Get(id): an event arcade is listed only while it is open.</summary>
    public Func<int, bool> ArcadeOpen = _ => false;
    /// <summary>CContentShutdown flag 0x32 (vfunc_73).</summary>
    public Func<bool> ContentShutdown = () => false;
    /// <summary>FUN_141275260(text, 1, 1): a system notice.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The server time (GetUpcoming / GetRecent's now) and CMsTime::CalcZoneOffset.</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public Func<long> ZoneOffset = () => Ms2.Net.MsTime.CalcZoneOffset;
    /// <summary>FUN_14083bdc0(t, true, "/", ":"): the date and time of a season's start or end.</summary>
    public Func<long, string> DateText = unix => MailTexts.DateString(unix, 0);
    /// <summary>The GM's UgcMapCommendation event (GetUgcMapCommendationEvent(1)): the recommender's name and account, null
    /// without the event.</summary>
    public Func<(string Name, long Account)?> UgcRecommender = () => null;
    /// <summary>onMoveHome after FUN_1418fd330: the account, character and name for the home visit box (kind 0x11).</summary>
    public event Action<long, long, string> HomeVisitRequested;
    /// <summary>onRankingMemberPopupMenu: the popup 0x4e39 at (x, y) for the account, character and name.</summary>
    public Action<float, float, long, long, string> MemberPopup = (_, _, _, _, _) => { };
    /// <summary>Monotonic image/mark download version (ProfileImages.Version + GuildMarks.Version): skips per-frame exists checks while unchanged.</summary>
    public Func<int> ImageVersion;

    /// <summary>The tables, for SelectCategory before the movie is loaded (the dialog object outlives its movie).</summary>
    public GameTables Tables;
    GameTables T => Tables ?? Host?.Model?.Tables;

    readonly List<Category> categories = new();
    readonly Dictionary<int, List<Tab>> tabs = new();
    readonly List<GameRankingRow> rows = new();
    readonly List<(bool IsGuild, string Image)> missingMarks = new();
    int lastImageVersion = int.MinValue;
    bool categoriesLoaded;

    /// <summary>m_nCategory, m_nTab and m_nPage.</summary>
    public int CategoryId { get; private set; }
    public int TabIndex { get; private set; }
    public int Page { get; private set; } = 1;
    public IReadOnlyList<Category> Categories { get { EnsureCategories(); return categories; } }
    public IReadOnlyList<GameRankingRow> Rows => rows;
    /// <summary>The last setRankInfo object, setButtonPage args and showSearchResult code, for checks.</summary>
    public IDictionary<string, object> LastRankInfo { get; private set; }
    public (int Page, int Total)? LastButtonPage { get; private set; }
    public int? LastSearchResult { get; private set; }

    string Common(int id) => T?.Common(id) ?? "";
    string Key(string key) => T?.Common(key) ?? "";
    string KeyF(string key, params object[] args) => ClientFormat.Format(Key(key), args);

    /// <summary>The ctor's LoadGameRankingCategory, done on first use (it needs the tables).</summary>
    void EnsureCategories()
    {
        if (categoriesLoaded || T == null) return;
        categoriesLoaded = true;
        LoadGameRankingCategory();
    }

    /// <summary>vfunc_73 (@0x140e2dd00): content shutdown 0x32 → notice 0x2f7 and no open.</summary>
    public bool CanOpen()
    {
        if (ContentShutdown()) { Notice(Common(0x2f7)); return false; }
        return true;
    }

    /// <summary>OnLoadComplete (:263): feature 0x3f, then the categories again, the first category when none is picked, the
    /// tabs, the hidden web guide button, the list and its selection.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        LastButtonPage = null;
        if (!FeatureEnabled(Feature)) return;
        categoriesLoaded = true;
        LoadGameRankingCategory();
        SelectFirstCategory();
        InitTabs();
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        SetList();
        SelectCategoryInList();
    }

    /// <summary>vfunc_28 (:278): always handled.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        bool any = args is { Length: > 0 };   // ASData::SetArgsIfAny
        switch (name.ToLowerInvariant())
        {
            case "onselectmaincategory":
                if (!any) return true;
                CategoryId = Rt.ToInt32(args[0]);
                if (FindCategory(CategoryId) is { } cat)
                {
                    if (HasSubCategories(cat.Id)) { ShowSearchResult(2); return true; }
                    FillTabBar(cat);
                }
                return true;
            case "onchangetab":
                if (!any) return true;
                TabIndex = Rt.ToInt32(args[0]);
                SetRankInfo(1);
                if (RankingClient != null)
                {
                    var key = BuildRankingKey(CategoryId);
                    if (RankingClient.Query(key, 1, true) is { } page) SetButtonPage(1, page.Total);
                }
                Page = 1;
                RequestPage(1, 1, "");
                return true;
            case "onchangepagerequest":
                if (!any) return true;
                Page = Rt.ToInt32(args[0]);
                RequestPage(1, 0, "");
                return true;
            case "onsearch":
                if (any) Search(Rt.ToString(args[0]));
                return true;
            case "onmovehome":
                if (args is not { Length: >= 3 }) return true;
                // FUN_140718350: the decimal strings as u64
                long account = ParseId(args[0]), character = ParseId(args[1]);
                HomeVisitRequested?.Invoke(account, character, RealName(Rt.ToString(args[2])));
                return true;
            case "onrankingmemberpopupmenu":
                if (args is not { Length: >= 5 }) return true;
                MemberPopup((float)Rt.ToNumber(args[0]), (float)Rt.ToNumber(args[1]), ParseId(args[2]), ParseId(args[3]), RealName(Rt.ToString(args[4])));
                return true;
        }
        return true;
    }

    static long ParseId(object v) => ulong.TryParse(Rt.ToString(v), out var id) ? (long)id : 0;

    /// <summary>vfunc_13 (@0x140e2da50): Enter on the top layer searches the focused m_searchInput's text.</summary>
    public bool EnterKey()
    {
        if (Host?.Entity == null || IsClosed) return false;
        if (Model.TopLayer != Host.Id) return false;
        if (Host.Child("m_searchInput") is { } input && Rt.ToBoolean(Host.Get(input, "focused")))
            Search(Rt.ToString(Host.Get(input, "text")));
        return true;
    }

    /// <summary>FUN_140e34d50 (@0x140e34d50, uigamerankingdialog.cpp:1253): nothing for an empty text; else Search, falling
    /// back to CGameRankingCli::Request with m_search set when not cached.</summary>
    void Search(string text)
    {
        if (string.IsNullOrEmpty(text) || RankingClient == null) return;
        var key = BuildRankingKey(CategoryId);
        if (RankingClient.Search(key, text, true) == null)
            RankingClient.Request(RankingClient.NewParam(key, search: text));
    }

    /// <summary>UIGameRankingDialog::vfunc_72 (@0x140e2dd60, uigamerankingdialog.cpp:422): once every missing profile/guild
    /// image of the displayed rows has arrived on disk, refresh the current page. Skips exists checks while <see cref="ImageVersion"/> is unchanged.</summary>
    public void Tick()
    {
        if (Host?.Entity == null || IsClosed || missingMarks.Count == 0) return;
        if (ImageVersion != null)
        {
            int v = ImageVersion();
            if (v == lastImageVersion) return;
            lastImageVersion = v;
        }
        foreach (var (isGuild, image) in missingMarks)
            if (!(isGuild ? GuildMarkExists(image) : ProfileImageExists(image))) return;
        missingMarks.Clear();
        RequestPage(1, 1, "");
    }

    /// <summary>UIGameRankingDialog::SetButtonPage (@0x140e34ce0, uigamerankingdialog.cpp:1246).</summary>
    public void SetButtonPage(int page, int total)
    {
        LastButtonPage = (page, total);
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "setButtonPage", page, total);
    }

    void ShowSearchResult(int code)
    {
        LastSearchResult = code;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "showSearchResult", code);
    }

    /// <summary>CGameRankingCli::DeliverRows (@0x140b2ca40, gamerankingcli.cpp:845): updates page buttons, own rank line,
    /// and loads page 1 when the board is non-empty.</summary>
    public void OnRowsDelivered(GameRankingPage page)
    {
        if (Host?.Entity == null || IsClosed || page == null) return;
        SetButtonPage(1, page.Total);
        SetRankInfo(0);
        if (page.Total != 0) RequestPage(1, 0, "");
    }

    /// <summary>CGameRankingCli::DeliverPersonal (@0x140b2cd50, gamerankingcli.cpp:886): refreshes the own rank line.</summary>
    public void OnPersonalDelivered()
    {
        if (Host?.Entity == null || IsClosed) return;
        SetRankInfo(0);
    }

    /// <summary>UIGameRankingDialog::FUN_140e34eb0 (@0x140e34eb0, uigamerankingdialog.cpp:1270): displays a search result
    /// row, or showSearchResult(0) when the returned sentinel has rank 0.</summary>
    public void OnSearchDelivered(GameRankingPage page)
    {
        if (Host?.Entity == null || IsClosed || page == null) return;
        ClearRankRows();
        var item = page.GetFirstItem();
        if (item == null) return;
        var data = RankingClient != null
            ? RankingClient.ConvertItem(page.RankType, item)
            : GameRankingCodec.Convert(page.RankType, item, DateText, FormatAttackTime, PvpGradeName);
        if (data.Rank == 0)
            ShowSearchResult(0);
        else
        {
            rows.Add(data);
            ShowSearchResult(1);
            UpdateRankRows();
        }
    }

    /// <summary>vfunc_49 (@0x140e2dc70): "m_pbname" (name, row, type) → FUN_140e355d0, the party tooltip of the row.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: >= 3 } || Rt.ToString(args[0]) != "m_pbname") return null;
        int row = Rt.ToInt32(args[1]), type = Rt.ToInt32(args[2]);
        if (row < 0 || rows.Count <= row) return null;
        var tip = new AsTooltip();
        tip["tooltip"] = "export_common_tooltip_tooltipText";
        tip["onDelay"] = 0;
        tip.SetTooltipAlign(3);
        tip["offsetX"] = 5;
        // global (@0x140e355d0 with the survival case); the Korean version has neither the case nor its texts and lists the party
        if (type == 0xd && SurvivalInfo(rows[row], Key) is { } info)
        {
            tip["text"] = info;
            return tip;
        }
        string text = Key(type == 0xc ? "s_gameranking_characterinfo" : "s_gameranking_party_member");
        foreach (var m in rows[row].Members)
            if (m != null && !string.IsNullOrEmpty(m.Name))
                text += KeyF("s_gameranking_party_member_job", m.Job, ShownName(m.Name), m.Level);
        tip["text"] = text;
        return tip;
    }

    /// <summary>A survival row's tooltip: the last game and the wins, no party. Null where the data has no such texts.</summary>
    public static string SurvivalInfo(GameRankingRow row, Func<string, string> key) =>
        string.IsNullOrEmpty(key("s_gameranking_survivalinfo_win_count")) ? null
        : key("s_gameranking_survivalinfo") + ClientFormat.Format(key("s_gameranking_survivalinfo_recent_playtime") ?? "", row.LastPlayed)
            + ClientFormat.Format(key("s_gameranking_survivalinfo_win_count"), row.Wins);

    // ---- categories --------------------------------------------------------------------------------------------------

    /// <summary>SelectCategory (@0x140e2dfc0): the first category of the type and sub; with sub categories its first sub (+10).</summary>
    public void SelectCategory(int type, int sub)
    {
        EnsureCategories();
        int id = FindCategoryId(type, sub);
        if (id == 0) return;
        if (HasSubCategories(id)) id += 10;
        CategoryId = id;
    }

    /// <summary>SelectCategoryByUrl (@0x140e2e030): a url with "/rank/" picks the first category whose url it contains.</summary>
    public void SelectCategoryByUrl(string url)
    {
        EnsureCategories();
        url = (url ?? "").ToLowerInvariant();
        if (!url.Contains("/rank/", StringComparison.Ordinal)) return;
        foreach (var c in categories)
        {
            if (c.Url.Length == 0 || !url.Contains(c.Url, StringComparison.Ordinal)) continue;
            CategoryId = HasSubCategories(c.Id) ? c.Id + 10 : c.Id;
            return;
        }
    }

    /// <summary>LoadGameRankingCategory: the &lt;gameRankingCategory&gt; rows that are available (categoryid, type, url lowercased),
    /// named by string table 0x34 of the type, through AddCategory.</summary>
    void LoadGameRankingCategory()
    {
        categories.Clear();
        if (T?.GameRankingCategoryXml?.Root is not { Name.LocalName: "ms2" } root) return;
        foreach (var e in root.Elements("gameRankingCategory"))
        {
            if (!T.ElementAvailable(e)) continue;
            var c = new Category
            {
                Id = Int(e, "categoryid"), Type = Int(e, "type"), Url = ((string)e.Attribute("url") ?? "").ToLowerInvariant(),
            };
            c.Label = T.StringTableText(CategoryNameTable, c.Type);
            AddCategory(c);
        }
    }

    static int Int(XElement e, string name) => int.TryParse((string)e.Attribute(name), out var v) ? v : 0;

    /// <summary>FUN_1402226b0: whether the server offers a job group (FUN_140222be0's filter of DAT_142cf60e0).</summary>
    bool JobOffered(int job) => job switch
    {
        1 => FeatureEnabled(0xe7),
        90 => FeatureEnabled(8),
        100 => FeatureEnabled(0x12),
        110 => FeatureEnabled(0x25),
        _ => true,
    };
    static readonly int[] JobCodes = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };

    /// <summary>AddCategory (@0x140e305a0): the jobs (3, 0xe, 0x10), the boss rooms (7, 8, 9, 0xb, 0xc, 0xf, 0x11) or the arcade
    /// games (10) as sub categories with the ids id + 10·k; a category whose list is empty is left out; other types alone.</summary>
    void AddCategory(Category c)
    {
        int subIdx = 1;
        Category Sub(int sub, string label, string image) => new()
        {
            Id = c.Id + 10 * subIdx++, Sub = sub, Label = label, Image = image, Parent = c.Id, Type = c.Type,
        };
        switch (c.Type)
        {
            case 3 or 0xe or 0x10:
            {
                var jobs = JobCodes.Where(JobOffered).ToList();
                if (jobs.Count == 0) return;
                if (c.Type == 0x10 && T.DungeonRooms.GetBossRankingRooms(0xd).Count == 0) return;
                categories.Add(c);
                foreach (int job in jobs)
                {
                    if (job is 0 or 1) continue;
                    categories.Add(Sub(job, T.StringTableText(JobNameTable, job), ""));
                }
                break;
            }
            case 7 or 8 or 9 or 0xb or 0xc or 0xf or 0x11:
            {
                int kind = c.Type switch { 8 => 3, 9 => 4, 0xb => 8, 0xc => 0xc, 0xf => 5, 0x11 => 0xe, _ => 2 };
                var rooms = T.DungeonRooms.GetBossRankingRooms(kind);
                if (rooms.Count == 0) return;
                categories.Add(c);
                foreach (var r in rooms)
                {
                    if (r == null) return;
                    string label = c.Type is 0xf or 0x11 && r.BossRankingType == 4
                        ? T.StringTableText(RoomNameTable, r.Id) : T.NpcNameWithTitle((int)r.BossRanking);   // FUN_1401aa6a0
                    categories.Add(Sub((int)r.BossRanking, label, r.BossIcon ?? ""));
                }
                break;
            }
            case 10:
            {
                var games = ArcadeGames();
                if (games.Count == 0) return;
                categories.Add(c);
                foreach (var g in games)
                {
                    if (g.TargetField == 0) continue;
                    if (g.IsEvent && !ArcadeOpen(g.Id)) continue;
                    categories.Add(Sub(g.Id, T.StringTableText(ArcadeNameTable, g.Id), ArcadeImageDir + g.Banner));
                }
                break;
            }
            default:
                categories.Add(c);
                break;
        }
    }

    List<ArcadeGame> ArcadeGames() => ArcadeGame.MainList(T);

    /// <summary>SelectFirstCategory: with no category picked, the head category (its first sub when it has subs).</summary>
    void SelectFirstCategory()
    {
        if (categories.Count == 0 || CategoryId != 0) return;
        var head = categories[0];
        CategoryId = HasSubCategories(head.Id) ? head.Id + 10 : head.Id;
    }

    public Category FindCategory(int id) => categories.FirstOrDefault(c => c.Id == id);
    int FindCategoryId(int type, int sub) => categories.FirstOrDefault(c => c.Type == type && c.Sub == sub)?.Id ?? 0;
    bool HasSubCategories(int id) => categories.Any(c => c.Parent == id);

    /// <summary>FUN_140e2e620: the fixed tabs (three boss tabs for 7/8/9/0xf/0x11, the world boss and fame challenge tabs, the
    /// trophy tabs) and the empty season lists of 3, 4, 5, 6, 10, 0xe and 0x10.</summary>
    void InitTabs()
    {
        tabs.Clear();
        List<Tab> Fixed(params string[] keys) => keys.Select(k => new Tab { Label = Key(k) }).ToList();
        string[] boss = { "s_gameranking_tab_boss_maximum_join", "s_gameranking_tab_boss_hall_of_fame", "s_gameranking_tab_boss_shortest_time" };
        tabs[3] = new();
        foreach (int t in new[] { 7, 8, 9, 0xf, 0x11 }) tabs[t] = Fixed(boss);
        tabs[0xb] = Fixed("s_gameranking_tab_worldboss_maximum_join", "s_gameranking_tab_worldboss_hall_of_fame", "s_gameranking_tab_worldboss_damage");
        tabs[0xc] = Fixed("s_gameranking_tab_famechallenge_maximum_join", "s_gameranking_tab_famechallenge_hall_of_fame",
            "s_gameranking_tab_famechallenge_shortest_time");
        foreach (int t in new[] { 10, 4, 5, 6 }) tabs[t] = new();
        tabs[1] = Fixed("s_gameranking_tab_guild_trophy");
        tabs[2] = Fixed("s_gameranking_tab_individual_trophy");
        tabs[0xe] = new();
        tabs[0x10] = new();
    }

    /// <summary>FUN_140b3f460: the season type of a category type (-1 for a type with fixed tabs).</summary>
    public static int SeasonKind(int type) => type switch { 10 => 4, 3 => 0, 5 => 2, 4 => 1, 6 => 3, 0xe => 6, 0x10 => 8, _ => -1 };

    /// <summary>CSeasonDataTable's type names (SeasonData_&lt;name&gt;.xml) of the season kinds.</summary>
    public static string SeasonTypeName(int kind) => kind switch
    {
        0 => "DarkStream", 1 => "PvP", 2 => "GuildPvP", 3 => "UgcmapCommendation", 4 => "Arcade", 6 => "WorldChampion", 8 => "BossColosseum",
        _ => null,
    };

    /// <summary>GetCategoryTabs (@0x140e33...): a fixed-tab type keeps its tabs; else its list is refilled from GetUpcoming (world
    /// champion off season: GetRecent behind s_gameranking_tab_off_season), each season labelled GetSeasonLabel with the tooltip
    /// "{start} ~ {end - 1}" (FUN_14083bdc0 without its last 3 characters).</summary>
    public IReadOnlyList<Tab> CategoryTabs(Category c)
    {
        if (c == null) return Array.Empty<Tab>();
        int kind = SeasonKind(c.Type);
        if (!tabs.TryGetValue(c.Type, out var list)) list = new();   // m_tabs.Lookup into a fresh list
        if (kind == -1) return list;
        list.Clear();
        var table = T?.SeasonTable(SeasonTypeName(kind));
        long now = Now(), zone = ZoneOffset();
        var seasons = table?.Upcoming(now, zone) ?? new List<SeasonDataTable.Season>();
        if (c.Type == 0xe && seasons.Count == 0)
        {
            seasons = table?.Recent(now, zone) ?? seasons;
            list.Add(new Tab { Label = Key("s_gameranking_tab_off_season") });
        }
        foreach (var s in seasons)
        {
            string start = Cut(DateText(s.Start(zone))), end = Cut(DateText(s.End(zone) - 1));
            list.Add(new Tab { Label = SeasonLabel(c, s, table), Tooltip = ClientFormat.Format("{0} ~ {1}", start, end), SeasonId = s.Id });
        }
        return list;
    }

    static string Cut(string s) => s.Length >= 3 ? s[..^3] : "";

    /// <summary>GetSeasonLabel (@0x140e33ae0): the UGC season (year, season), the boss colosseum season, else GetContentsName with the
    /// category's sub.</summary>
    string SeasonLabel(Category c, SeasonDataTable.Season s, SeasonDataTable table) => c.Type switch
    {
        6 => KeyF("s_gameranking_tab_ugc_season", s.Id / 100, s.Id % 100),
        0x10 => KeyF("s_gameranking_tab_bosscolosseum_season", s.Id % 100),
        _ => table?.ContentsName(s, c.Sub, id => KeyF("s_gameranking_tab_season", id)) ?? "",
    };

    /// <summary>GetRankTab (@0x140e339e0): the tab at the index of the type's list, null past its end.</summary>
    Tab RankTab(int type, int index) => tabs.TryGetValue(type, out var l) && index >= 0 && index < l.Count ? l[index] : null;

    // ---- the movie ---------------------------------------------------------------------------------------------------

    /// <summary>FUN_140e31140 (setList): the top categories as nodes (type 1 with their subs, else 0) of a type 1 root.</summary>
    void SetList()
    {
        if (Host?.Entity == null || Host.Child("m_mainCategory") is not { } list) return;
        if (Host.Get(list, "dataProvider") is { } dp && !Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");   // FUN_1422dd1d0
        var nodes = new List<object>();
        foreach (var c in categories.Where(c => c.Parent == 0))
        {
            var node = new Dictionary<string, object> { ["label"] = c.Label, ["rankType"] = c.Type };
            if (HasSubCategories(c.Id))
            {
                // FUN_140e32a00: the sub nodes
                node["type"] = 1;
                node["nodes"] = categories.Where(s => s.Parent == c.Id).Select(s => (object)new Dictionary<string, object>
                {
                    ["id"] = s.Id, ["label"] = s.Label, ["rankType"] = s.Type, ["type"] = 0, ["rendererClassName"] = SubCategoryRenderer,
                }).ToList();
            }
            else node["type"] = 0;
            node["id"] = c.Id;
            node["rendererClassName"] = CategoryRenderer;
            nodes.Add(node);
        }
        Host.Invoke(Host.Entity, "setList", new Dictionary<string, object> { ["type"] = 1, ["nodes"] = nodes });
    }

    /// <summary>SelectCategoryInList (@0x140e33e20): the category's index in the whole category list as m_mainCategory's selection
    /// and scroll position.</summary>
    void SelectCategoryInList()
    {
        if (Host.Child("m_mainCategory") is not { } list) return;
        int index = categories.FindIndex(c => c.Id == CategoryId);
        if (index < 0) return;
        Host.Set(list, "selectedIndex", index);
        Host.Set(list, "scrollPosition", index);
    }

    /// <summary>FUN_140e31510: m_tab's items (label, seasonID, the tooltip data) from the category's tabs; then selection 0 and
    /// m_nTab the bar's selection.</summary>
    void FillTabBar(Category c)
    {
        if (Host.Child("m_tab") is not { } bar) return;
        Host.Set(bar, "selectedIndex", -1);
        if (Host.Get(bar, "dataProvider") is { } old && !Rt.IsNullish(old)) Host.Invoke(old, "cleanUp");
        Host.Invoke(bar, "invalidate");
        var items = new List<object>();
        var list = CategoryTabs(c);
        for (int i = 0; i < list.Count; i++)
        {
            if (RankTab(c.Type, i) is not { } t) continue;
            items.Add(new Dictionary<string, object>
            {
                ["label"] = t.Label, ["seasonID"] = t.SeasonId,
                ["tooltipData"] = new Dictionary<string, object>
                {
                    ["className"] = "export_common_tooltip_tooltipText", ["id"] = t.Tooltip, ["align"] = "topLeft",
                },
            });
        }
        // a CLIK DataProvider: the bar listens on it, a plain Array has no addEventListener
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var item in items) Host.Invoke(dp, "push", Host.ToAs(item));
        Host.Set(bar, "dataProvider", dp);
        Host.Set(bar, "selectedIndex", 0);
        TabIndex = Rt.ToInt32(Host.Get(bar, "selectedIndex"));
    }

    /// <summary>The category's tabs as filled (RankTab of each index), for checks.</summary>
    public IReadOnlyList<Tab> TabsOf(int type) => tabs.TryGetValue(type, out var l) ? l : Array.Empty<Tab>();

    /// <summary>FUN_140e31910 (setRankInfo): the type, the own rank text (FUN_140e33fb0), the description (FUN_140e34830) and the
    /// job image or icon (FUN_140e34bb0).</summary>
    void SetRankInfo(int flag)
    {
        if (FindCategory(CategoryId) is not { } c) return;
        var info = new Dictionary<string, object> { ["type"] = c.Type };
        OwnRank(info, c, flag);
        info["desc"] = Description(c);
        switch (c.Type)
        {
            case 3 or 0xe or 0x10:
                info["jobImage"] = T?.Skills.Jobs.GetSubJob1(c.Sub) ?? 0;
                break;
            case 7 or 8 or 9 or 10 or 0xb or 0xc or 0xf or 0x11:
                info["iconPath"] = c.Image;
                break;
        }
        LastRankInfo = info;
        Host?.Invoke(Host.Entity, "setRankInfo", info);
    }

    /// <summary>
    /// FUN_140e33fb0 (@0x140e33fb0, uigamerankingdialog.cpp:1110-1189): the recommender (the GM's UgcMapCommendation event,
    /// key category 6) and the rank text from QueryPrevious by the key's category (BuildMyRankKey then Key::Category).
    /// </summary>
    void OwnRank(Dictionary<string, object> info, Category c, int flag)
    {
        var key = BuildMyRankKey(c.Id);
        var resp = RankingClient?.QueryPrevious(key, flag != 0);
        int rank = resp?.Rank ?? 0;
        int keyCategory = key.Category(RoomInfo);
        if (keyCategory == 6 && UgcRecommender() is { } r)
        {
            info["recommender"] = true;
            info["recommenderName"] = ShownName(r.Name);
            info["recommenderAccountSN"] = MailTexts.IdText(r.Account);
        }
        else info["recommender"] = false;
        switch (keyCategory)
        {
            case 2 or 3 or 4 or 6 or 7 or 8 or 9 or 10 or 11 or 0xc or 0xf or 0x10 or 0x11:
                info["rankText"] = rank != 0 ? KeyF("s_gameranking_tab_my_rank", rank) : Key("s_gameranking_tab_no_rank");
                break;
            case 1 or 5:
                if (rank != 0)
                {
                    string guild = ShownGuild(GuildName()) ?? "";
                    info["rankText"] = guild.Length == 0
                        ? Key("s_gameranking_tab_no_rank")
                        : KeyF("s_gameranking_tab_guild_rank", guild, rank);
                }
                else info["rankText"] = Key("s_gameranking_tab_no_rank");
                break;
            case 0xd or 0xe:
                if (resp is { IsPercent: true })
                    info["rankText"] = rank >= 0
                        ? Key("s_gameranking_tab_my_rank_percent_up")
                        : KeyF("s_gameranking_tab_my_rank_percent_down", -rank);
                else
                    info["rankText"] = rank != 0 ? KeyF("s_gameranking_tab_my_rank", rank) : Key("s_gameranking_tab_no_rank");
                break;
        }
    }

    (int GroupType, int GearScore)? RoomInfo(int roomId) =>
        T?.DungeonRooms.GetRoom(roomId) is { } r ? (r.GroupType, (int)r.GearScore) : null;

    string FormatAttackTime(int min, int sec) => ClientFormat.Format(Common(0x97e), min, sec);
    string PvpGradeName(int grade) => T?.StringTableText(0x2d, grade) ?? "";

    /// <summary>UIGameRankingDialog::BuildRankingKey (@0x140e351d0, uigamerankingdialog.cpp:1311).</summary>
    public GameRankingKey BuildRankingKey(int categoryId)
    {
        if (FindCategory(categoryId) is not { } cat) return default;
        if (RankTab(cat.Type, TabIndex) is not { } tab) return default;
        return RankingClient != null
            ? RankingClient.BuildKey(cat.Type, cat.Sub, TabIndex, tab.SeasonId)
            : GameRankingClient.BuildKeyFor(Now(), ZoneOffset(), cat.Type, cat.Sub, TabIndex, tab.SeasonId);
    }

    /// <summary>UIGameRankingDialog::BuildMyRankKey (@0x140e35350, uigamerankingdialog.cpp:1325).</summary>
    public GameRankingKey BuildMyRankKey(int categoryId)
    {
        if (FindCategory(categoryId) is not { } cat) return default;
        if (RankTab(cat.Type, TabIndex) is not { } tab) return default;
        return RankingClient != null
            ? RankingClient.BuildMyRankKey(cat.Type, cat.Sub, TabIndex, tab.SeasonId)
            : GameRankingClient.BuildMyRankKeyFor(Now(), ZoneOffset(), cat.Type, cat.Sub, TabIndex, tab.SeasonId);
    }

    /// <summary>FUN_140e34830: s_gameranking_tab_description(category, sub): the category is table 0x34 of the type for a sub
    /// category, else its label; the sub is the tab's label for the types with named tabs, else the category's label.</summary>
    string Description(Category c)
    {
        string category = c.Parent != 0 ? T?.StringTableText(CategoryNameTable, c.Type) ?? "" : c.Label;
        string sub = c.Label;
        if (RankTab(c.Type, TabIndex) is { } t && c.Type is 1 or 2 or 4 or 5 or 6 or 7 or 8 or 9 or 0xb or 0xc or 0xf or 0x11)
            sub = t.Label;
        return KeyF("s_gameranking_tab_description", category, sub);
    }

    /// <summary>UIGameRankingDialog::RequestPage (@0x140e32f30, uigamerankingdialog.cpp:968-1005): clears rows, reads from
    /// CGameRankingCli or dispatches a web request when forced, and requests the personal rank when absent.</summary>
    void RequestPage(int push, int force, string search)
    {
        ClearRankRows();
        var key = BuildRankingKey(CategoryId);
        ShowSearchResult(1);
        if (RankingClient == null) return;
        bool checkValid = force != 0;
        if (RankingClient.Read(key, Page, rows, search, checkValid))
        {
            if (push == 1) UpdateRankRows();
        }
        else if (force == 1 && string.IsNullOrEmpty(search))
        {
            RankingClient.Request(RankingClient.NewParam(key, search: search));
        }
        if (string.IsNullOrEmpty(search))
        {
            var myKey = BuildMyRankKey(CategoryId);
            if (RankingClient.QueryPrevious(myKey, checkValid) == null)
            {
                long ownerId = RankingClient.OwnerId(myKey.Category(RoomInfo));
                if (ownerId != 0)
                    RankingClient.Request(RankingClient.NewParam(myKey, targetId: ownerId));
            }
        }
    }

    /// <summary>UIGameRankingDialog::UpdateRankRows (@0x140e31b00, uigamerankingdialog.cpp:828-888): pushes each row in
    /// <see cref="rows"/> to m_items, records missing marks/portraits for <see cref="Tick"/>, and validates the list.</summary>
    void UpdateRankRows()
    {
        if (Host?.Entity == null || FindCategory(CategoryId) == null) return;
        if (Host.Child("m_items") is not { } items) return;
        var dp = Host.Get(items, "dataProvider");
        if (Rt.IsNullish(dp))
        {
            dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            Host.Set(items, "dataProvider", dp);
        }
        missingMarks.Clear();
        foreach (var r in rows)
        {
            var obj = new Dictionary<string, object>();
            if (r.Category != 0) obj["ranktype"] = r.Category;
            if (r.Rank != 0) obj["rank"] = r.Rank;
            if (r.Point != 0) obj["point"] = AchieveTexts.Group(r.Point);
            if (r.PvpGrade != 0) obj["pvpGrade"] = r.PvpGrade;
            if (!string.IsNullOrEmpty(r.Name)) obj["cname"] = ShownName(r.Name);
            if (!string.IsNullOrEmpty(r.PartyLeaderName)) obj["pbname"] = ShownName(r.PartyLeaderName);
            if (!string.IsNullOrEmpty(r.GuildName)) obj["gname"] = ShownGuild(r.GuildName);
            if (!string.IsNullOrEmpty(r.GuildLeaderName)) obj["gbname"] = ShownName(r.GuildLeaderName);
            if (!string.IsNullOrEmpty(r.Date)) obj["registerationDate"] = r.Date;
            if (!string.IsNullOrEmpty(r.AttackTime)) obj["attackTime"] = r.AttackTime;
            if (!string.IsNullOrEmpty(r.PvpGradeName)) obj["pvpGradeName"] = r.PvpGradeName;
            if (!string.IsNullOrEmpty(r.Image))
            {
                string url;
                if (r.GuildId != 0)
                {
                    url = GuildMarkPath(r.GuildId, r.Image);
                    if (!GuildMarkExists(r.Image)) missingMarks.Add((true, r.Image));
                }
                else
                {
                    url = ProfileImagePath(r.CharacterId, r.Image);
                    if (!ProfileImageExists(r.Image)) missingMarks.Add((false, r.Image));
                }
                obj["markURL"] = url;
            }
            if (!string.IsNullOrEmpty(r.HomeName)) obj["homename"] = ShownName(r.HomeName);
            if (r.AccountId != 0) obj["accountSN"] = MailTexts.IdText(r.AccountId);
            if (r.CharacterId != 0) obj["charSN"] = MailTexts.IdText(r.CharacterId);
            if (r.RankPoint != 0) obj["rankPoint"] = MailTexts.IdText(r.RankPoint);
            Host.Invoke(dp, "push", Host.ToAs(obj));
        }
        if (missingMarks.Count > 0) lastImageVersion = int.MinValue;
        Host.Invoke(items, "invalidate");
        Host.Invoke(items, "validateNow");
    }

    /// <summary>Streamer mode switched: the rows (none asked for again) and the own rank's recommender.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        EmptyList();
        UpdateRankRows();
        SetRankInfo(0);
    }

    /// <summary>ClearRankRows: no rows, m_items cleaned up with no selection.</summary>
    void ClearRankRows()
    {
        rows.Clear();
        if (EmptyList() is { } items) Host.Set(items, "selectedIndex", -1);
    }

    /// <summary>m_items without its rows; null without the list.</summary>
    object EmptyList()
    {
        if (Host?.Child("m_items") is not { } items) return null;
        if (Host.Get(items, "dataProvider") is { } dp && !Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        return items;
    }
}
