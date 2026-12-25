using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of a guild window changed since it was last drawn.</summary>
[Flags]
/// <remarks><see cref="Look"/>: only what the mouse is on; every part is where it was.</remarks>
public enum GuildDirty { None = 0, Frame = 1, Page = 2, List = 4, Popup = 8, Time = 16, Look = 32, All = 63 }

/// <summary>The small windows over the guild window; one is open at a time.</summary>
public enum GuildPopup { None, Grades, MemberGrade, Donate, Propensity, Mail, Gift }

/// <summary>A tab: the page it opens, the name the controller knows it by, and its label.</summary>
public readonly record struct GuildTab(GuildPage Page, string Name, string Label);

/// <summary>What the player's data has for guilds. <see cref="Levels"/>: the newer guilds with levels, else the older ones.</summary>
[Flags]
public enum GuildFeatures { None = 0, Levels = 1, Championship = 2, House = 4, Storage = 8, Raid = 16 }

/// <summary>The order of the members, by its place in the list of orders.</summary>
public enum GuildSort { Grade, Name, Level, Job, Contribution, TotalContribution, Trophy, ItemLevel, Raid }

/// <summary>
/// The guild window without its places: what it shows, what a click does to it and what it reports, the same for every layout of the
/// window. It holds no guild logic: <see cref="GuildDialogController"/> (UIGuildDialog, uiguilddialog.cpp) fills it through
/// <see cref="IGuildWindow"/> with the calls the movie gets, and is told of the player's input by the movie's callback names.
/// </summary>
public abstract class GuildWindowState : IGuildWindow
{
    /// <summary>The rights of a grade the window itself looks at (the bits of the game's data).</summary>
    public const int InviteRight = 2, NoticeRight = 8, MarkRight = 0x40, MailRight = 0x80;
    /// <summary>The rights the grade window lets the master give, in its order.</summary>
    public static readonly int[] GradeRights = { InviteRight, MarkRight, NoticeRight, MailRight, 0x100, 0x200, 0x400, 0x800 };
    public const int Grades = 6, PropensityTypes = 16;
    public const int SearchKind = 1, GuildKind = 2;

    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report = static (_, _) => { };
    public Action CloseAsked;
    public Action<bool> VsGamePicked { get; set; }
    /// <summary>An item slot's members from the controller; false = no item.</summary>
    public Func<string, List<(string, object)>, bool> SlotMembers;
    /// <summary>What a storage slot ("GuildDialog_storageItems.0", ...) holds: the item, its rank, how many and its name.</summary>
    public Func<string, (int Id, int Rank, int Count, string Name)?> StorageItem = static _ => null;
    public Func<UiHost, AsObject> Opening;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>).</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    /// <summary>What the player's data has for guilds; some tabs and buttons go by it.</summary>
    public GuildFeatures Features;

    AsObject IGuildWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;
    public virtual bool StepBack()
    {
        if (Popup == GuildPopup.None) return false;
        ClosePopup();
        return true;
    }

    // ---- what a layout does about a change

    protected abstract void Mark(GuildDirty what);
    /// <summary>Another page is open.</summary>
    protected virtual void PageOpened() { }
    /// <summary>A small window opened or closed.</summary>
    protected virtual void PopupChanged() { }
    /// <summary>The rows of the open page are other ones.</summary>
    protected virtual void RowsChanged() { }
    /// <summary>The typed fields of the small window on show have other texts or other places.</summary>
    public Action FieldsDue = static () => { };
    void ClearMail() { Mail = ("", ""); FieldsDue(); }

    void Tell(string callback, params object[] args) => Report(callback, args);

    // ---- pages

    /// <summary>What the controller holds for a page of the window.</summary>
    sealed class Sheet { public GuildPage Page; public readonly Dictionary<string, string> Texts = new(); }
    readonly Dictionary<GuildPage, Sheet> sheets = new();

    static GuildPage PageOf(string linkage) => linkage switch
    {
        "guild_join_page" => GuildPage.Join,
        "guild_create_page" => GuildPage.Create,
        "guild_info_page" => GuildPage.Info,
        "guild_member_page" => GuildPage.Member,
        "guild_manage_page" => GuildPage.Manage,
        "guild_house_page" => GuildPage.House,
        "guild_storage_page" => GuildPage.Storage,
        "guild_raid_page" => GuildPage.Raid,
        "guild_champion_ship_page" => GuildPage.Championship,
        "guild_pvp_history_page" => GuildPage.History,
        "guild_accept_request_page" => GuildPage.Accept,
        "guild_skill_page" => GuildPage.Skill,          // the second one becomes MemberSkill by its setType
        "UIGuildDialog_EventPage" => GuildPage.Event,
        _ => GuildPage.None,
    };

    public object MakePage(string linkage) => PageOf(linkage) is not GuildPage.None and var page ? new Sheet { Page = page } : null;

    public void SetPageVisible(object page, bool visible)
    {
        if (page is not Sheet s || Showing(s) == visible) return;
        if (visible)
        {
            sheets[s.Page] = s;
            Page = s.Page;
            Inner = 0;
            PageOpened();
            Mark(GuildDirty.Frame | GuildDirty.Page | GuildDirty.List);
        }
        else
        {
            Page = GuildPage.None;
            Mark(GuildDirty.Frame | GuildDirty.Page | GuildDirty.List);
        }
    }
    bool Showing(Sheet s) => Page == s.Page && sheets.TryGetValue(s.Page, out var now) && now == s;

    /// <summary>The page on show; None while the controller changes it.</summary>
    public GuildPage Page { get; private set; }
    /// <summary>The open tab inside a page (search or my requests; house or its people; storage or its history; ...).</summary>
    public int Inner { get; private set; }

    static readonly string[] JoinTabs = { "$s_guild_search_tab_title1", "$s_guild_search_tab_title2" }, HouseTabs = { "$s_guild_house_title", "$s_guild_house_npc_title" },
        StorageTabs = { "$s_guild_storage_bag", "$s_guild_storage_history" }, RaidTabs = { "$s_guild_raid_menu_info", "$s_guild_raid_menu_history" },
        HistoryTabs = { "$s_guild_championship_history_current", "$s_guild_championship_history_previous" };
    /// <summary>The labels of a page's own tabs, none for a page without them.</summary>
    public static IReadOnlyList<string> InnerTabs(GuildPage page) => page switch
    {
        GuildPage.Join => JoinTabs,
        GuildPage.House => HouseTabs,
        GuildPage.Storage => StorageTabs,
        GuildPage.Raid => RaidTabs,
        GuildPage.History => HistoryTabs,
        _ => Array.Empty<string>(),
    };

    public string TextOf(GuildPage page, string name) => sheets.TryGetValue(page, out var s) && s.Texts.TryGetValue(name, out var t) ? t : "";
    public string TextOf(string name) => TextOf(Page, name);

    public void SetText(object page, string name, string text)
    {
        if (page is not Sheet s) return;
        text ??= "";
        // a page's texts come before it shows for the first time
        sheets.TryAdd(s.Page, s);
        if (s.Texts.TryGetValue(name, out var now) && now == text) return;
        s.Texts[name] = text;
        if (Page == s.Page) Mark(name == "m_history" ? GuildDirty.List : GuildDirty.Page);
    }

    /// <summary>The window is laid out anew for another screen: what the player had open and typed goes on.</summary>
    public void TakeOver(GuildWindowState was, bool letter)
    {
        if (was.Category < was.tabs.Length && Array.IndexOf(tabs, was.tabs[was.Category]) is >= 0 and var tab && tab != Category) OpenTab(tab);
        SetSort(was.Sort);
        if (was.Page != Page) return;
        PickInner(was.Inner);
        if (was.chosen is { } name) PickMember(name);
        if (was.Slot is { } slot) PickSlot(slot);
        Mail = was.Mail;
        if (letter) OpenPopup(GuildPopup.Mail);
        FieldsDue();
    }

    // ---- the calls of the controller

    static object At(object[] a, int i) => i < a.Length ? a[i] : null;
    static int Int(object[] a, int i) => At(a, i) is { } v && Rt.ToNumber(v) is var n && !double.IsNaN(n) ? (int)n : 0;
    static double Num(object[] a, int i) => GuildRows.Number(At(a, i));
    static string Str(object[] a, int i) => At(a, i) is { } v ? Rt.ToString(v) ?? "" : "";
    static bool Flag(object[] a, int i) => At(a, i) is { } v && Rt.ToBoolean(v);

    void IGuildWindow.Tell(object page, string method, object[] args)
    {
        if (page is Sheet s) TellPage(s, method, args);
        else TellRoot(method, args);
    }

    void TellRoot(string method, object[] a)
    {
        switch (method)
        {
            case "setupCategory": break;            // the flag only shows a sign that lies outside the window
            case "showGuildDialog": SetInGuild(Int(a, 0) == 1); break;
            case "ClosePopup": ClosePopup(); break;
            case "setMasterInfo": break;            // the page's own call has the name
            case "setGradeInfo": SetGrades(GuildRows.Of(At(a, 0), GuildRows.Grade)); break;
            case "buildGuildMembers": SetMembers(GuildRows.Of(At(a, 0), GuildRows.Member)); break;
            case "addOrUpdateMember": AddMember(GuildRows.Member(At(a, 0))); break;
            case "removeMember": RemoveMember(Str(a, 0)); break;
            case "setPlayer": SetPlayer(Str(a, 0)); break;
            case "setAcceptMemberCount": SetAsking(Int(a, 0)); break;
            case "showDonatePopup": OpenDonate(Int(a, 0), Int(a, 1), Str(a, 2)); break;
            case "showPropensity": OpenPropensity(Int(a, 0), Int(a, 1), Flag(a, 2)); break;
            case "closeSendMailPopup": ClearMail(); if (Popup == GuildPopup.Mail) ClosePopup(); break;
        }
    }

    void TellPage(Sheet s, string method, object[] a)
    {
        switch (method)
        {
            case "setType":
                if (Int(a, 0) == 1) s.Page = GuildPage.MemberSkill;
                break;
            // the members, the grades and who the player is are kept once: the root's calls have them
            case "buildGuildMembers" or "addGuildMember" or "removeMember" or "setGradeInfo": break;
            case "setPlayer": break;
            case "setMasterInfo": SetMaster(Str(a, 0), Str(a, 1), Str(a, 2)); break;
            case "setGuildName": SetText(s, "m_guildNameText", Str(a, 0)); break;
            case "setGuildMark" when s.Page == GuildPage.Info: SetText(s, "m_guildMarkImage", Str(a, 0)); break;
            case "setGuildMark": marks[Str(a, 0)] = Str(a, 1); if (Page == s.Page) Mark(GuildDirty.List); break;
            case "setGuildExpEvent": ExpEvent = Flag(a, 0); Mark(GuildDirty.Page); break;
            case "setGuildExp": Level = Int(a, 0); MaxLevel = Flag(a, 1); LevelRate = Math.Clamp(Num(a, 2), 0, 1); Mark(GuildDirty.Page); break;
            case "setGuildFund": SetText(s, "m_guildCommonPurseText", Str(a, 0)); break;
            case "onChangedFund": break;            // the skills are built again with it
            case "buildSearchGuild":
                (SearchPageNumber, SearchPages) = (Int(a, 0), Int(a, 1));
                Search = GuildRows.Of(At(a, 2), GuildRows.Search);
                Rows(s);
                break;
            case "buildSearchMy": MyRequests = GuildRows.Of(At(a, 0), GuildRows.Search); Rows(s); break;
            case "buildRequestMemberPage":
                (AcceptPageNumber, AcceptPages, Listed) = (Int(a, 0), Int(a, 1), Flag(a, 2));
                Requests = GuildRows.Of(At(a, 3), GuildRows.Accept);
                Rows(s);
                break;
            case "buildGuildSkill":
                Skills(s.Page).Set(Flag(a, 0), GuildRows.Of(At(a, 1), GuildRows.Skill));
                Rows(s);
                break;
            case "setSimpleActiveIcon": Skills(s.Page).Active = GuildRows.Of(At(a, 0), GuildRows.Picture); Rows(s); break;
            case "updateSkillInfo": SetSkillTimes(s, GuildRows.Of(At(a, 0), GuildRows.SkillTime)); break;
            case "buildGuildEvent": Events = GuildRows.Of(At(a, 0), GuildRows.Event); Rows(s); break;
            case "setHouseFacility": Facilities = GuildRows.Of(At(a, 0), GuildRows.Facility); Rows(s); break;
            case "setPreviewImage": SetText(s, "m_housePreviewImage", Str(a, 0)); break;
            case "setNpc": Npcs = GuildRows.Of(At(a, 0), GuildRows.Npc); Rows(s); break;
            case "setHistory": Raids = GuildRows.Of(At(a, 0), GuildRows.Raid); Rows(s); break;
            case "initItemData": KeepSlot(); Rows(s); break;
            case "onGiftPopDown": if (Popup == GuildPopup.Gift) ClosePopup(); break;
            case "SetInformArena": InformArena = Flag(a, 0); Mark(GuildDirty.Page); break;
            case "SetPvPState": PvpState = Int(a, 0); Mark(GuildDirty.Page); break;
            case "setRating": (RatingRate, RatingGrade) = (Math.Clamp(Num(a, 1), 0, 1), Int(a, 2)); SetText(s, "rating", Str(a, 3)); Mark(GuildDirty.Page); break;
            case "setSeasonResult": SetText(s, "m_totalHistory", Str(a, 0)); break;
            case "setPrevSeasonResult": SetText(s, "m_prevTotal", Str(a, 0)); break;
            case "buildHistory": Matches = GuildRows.Of(At(a, 0), GuildRows.Match); Unfolded = -1; Rows(s); break;
            case "buildPrevHistory": Seasons = GuildRows.Of(At(a, 0), GuildRows.Season); Rows(s); break;
        }
    }

    void Rows(Sheet s)
    {
        if (Page != s.Page) return;
        RowsChanged();
        Mark(GuildDirty.Page | GuildDirty.List);
    }

    // ---- the frame: the tabs and the buttons below the page

    static readonly GuildTab[] Outside =
    {
        new(GuildPage.Join, "Join", "$s_guild_main_tab_menu00"), new(GuildPage.Create, "Create", "$s_guild_main_tab_menu01"),
    };
    GuildTab[] tabs = Array.Empty<GuildTab>();
    public IReadOnlyList<GuildTab> Tabs => tabs;
    public bool InGuild { get; private set; }
    public int Category { get; private set; }
    /// <summary>The player as the member list names them, and the row of that name; null before the list has it.</summary>
    public string Player { get; private set; } = "";
    public GuildMemberRow Me { get; private set; }
    public bool IsMaster => Me is { Master: true };
    public int Rights => Me is { } me && GradeOf(me.Grade) is { } g ? g.Rights : 0;
    public bool Has(int right) => (Rights & right) != 0;
    public bool AttendOpen { get; private set; }
    /// <summary>How many ask to be taken in.</summary>
    public int Asking { get; private set; }

    public bool CanInvite => InGuild && Has(InviteRight);
    public bool CanMail => InGuild && Has(MailRight);
    public bool CanChangeNotice => Has(NoticeRight);
    public bool CanChangeMark => Has(MarkRight);

    void SetAsking(int count) { if (Asking != count) { Asking = count; Mark(GuildDirty.Frame); } }
    public void SetAttend(bool open) { if (AttendOpen != open) { AttendOpen = open; Mark(GuildDirty.Frame); } }

    void SetInGuild(bool inGuild)
    {
        InGuild = inGuild;
        Category = 0;
        SetTabs();
        Mark(GuildDirty.All);
        if (!inGuild) Tell("OnCategoryChanged", tabs[0].Name);
    }

    /// <summary>The label with the number of those who ask to be taken in, and the one for nobody.</summary>
    protected const string AskingTab = "$s_guild_main_tab_accept_member_with_count", QuietTab = "$s_guild_main_tab_menu16";
    internal const string AskingLabel = AskingTab;

    GuildTab[] TabsNow()
    {
        if (!InGuild) return Outside;
        var all = new List<GuildTab>
        {
            new(GuildPage.Info, "Info", "$s_guild_main_tab_menu10"), new(GuildPage.Member, "Member", "$s_guild_main_tab_menu11"),
            new(GuildPage.Skill, "Skill", "$s_guild_main_tab_menu12"),
        };
        if (Features.HasFlag(GuildFeatures.Levels)) all.Add(new(GuildPage.MemberSkill, "MemberSkill", "$s_guild_main_tab_menu_member_skill"));
        all.Add(new(GuildPage.Event, "Event", "$s_guild_main_tab_menu13"));
        if (Features.HasFlag(GuildFeatures.Championship))
        {
            all.Add(new(GuildPage.Championship, "ChampionShip", "$s_guild_main_tab_menu14"));
            all.Add(new(GuildPage.History, "ChampionShipHistroy", "$s_guild_main_tab_menu15"));     // the client's spelling
        }
        if (Features.HasFlag(GuildFeatures.House)) all.Add(new(GuildPage.House, "House", "$s_guild_main_tab_menu_house"));
        if (Features.HasFlag(GuildFeatures.Storage)) all.Add(new(GuildPage.Storage, "Storage", "$s_guild_main_tab_storage"));
        if (Features.HasFlag(GuildFeatures.Raid)) all.Add(new(GuildPage.Raid, "Raid", "$s_guild_main_tab_raid"));
        if (Has(InviteRight) || IsMaster) all.Add(new(GuildPage.Accept, "AcceptMember", QuietTab));
        if (IsMaster) all.Add(new(GuildPage.Manage, "Manager", "$s_guild_main_tab_menu_manage"));
        return all.ToArray();
    }

    void SetTabs()
    {
        var to = TabsNow();
        if (to.AsSpan().SequenceEqual(tabs)) return;
        var open = Category < tabs.Length ? tabs[Category].Page : GuildPage.None;
        tabs = to;
        int at = Array.FindIndex(to, t => t.Page == open);
        if (at >= 0) Category = at;
        else if (Page != GuildPage.None && open == Page) OpenTab(0);        // the open tab is gone with its right
        Mark(GuildDirty.Frame);
    }

    void OpenTab(int tab)
    {
        Category = tab;
        ClosePopup();
        Mark(GuildDirty.Frame);
        Tell("OnCategoryChanged", tabs[tab].Name);
    }

    /// <summary>A saved tab the player has no more is the first one.</summary>
    void IGuildWindow.PickCategory(int tab) => OpenTab((uint)tab < (uint)tabs.Length ? tab : 0);

    /// <summary>A click on a tab; the open one does nothing.</summary>
    public void PickTab(int tab)
    {
        if ((uint)tab >= (uint)tabs.Length || tab == Category && Page == tabs[tab].Page) return;
        OpenTab(tab);
    }

    public void PickInner(int tab)
    {
        if (tab == Inner || (uint)tab >= (uint)InnerTabs(Page).Count) return;
        Inner = tab;
        ClosePopup();
        RowsChanged();
        Mark(GuildDirty.Page | GuildDirty.List);
        if (Page == GuildPage.Storage && tab == 1) Tell("RequestStorageHistory");
    }

    public void PickInvite() { if (Free && CanInvite) Tell("onClickInviteMember"); }
    public void PickAttend() { if (Free) Tell("onClickAttend"); }
    public void PickDonate() { if (Free) Tell("onClickDonate"); }
    public void PickHouse() { if (Free) Tell("onClickEnterHouse"); }
    public void PickMail() { if (CanMail) OpenPopup(GuildPopup.Mail); }

    /// <summary>The server has not answered the last request yet: nothing else that asks it for something can be clicked.</summary>
    public bool Waiting { get; private set; }
    public bool Free => !Waiting;
    public void SetWaiting(bool waiting)
    {
        if (Waiting == waiting) return;
        Waiting = waiting;
        Mark(GuildDirty.Frame | GuildDirty.Page | GuildDirty.List | GuildDirty.Popup);
    }

    // ---- the members and the grades

    readonly List<GuildMemberRow> members = new();
    GuildMemberRow[] sorted = Array.Empty<GuildMemberRow>(), managed = Array.Empty<GuildMemberRow>();
    /// <summary>The members in the chosen order, those who are away after the others.</summary>
    public IReadOnlyList<GuildMemberRow> Members => sorted;
    /// <summary>The members of the master's page: the player first, then by grade.</summary>
    public IReadOnlyList<GuildMemberRow> Managed => managed;
    /// <summary>Those an item can be given to, by name.</summary>
    public IReadOnlyList<GuildMemberRow> Receivers => receivers;
    GuildMemberRow[] receivers = Array.Empty<GuildMemberRow>();
    public int Online => members.Count(static m => !m.Offline);
    public int MemberTotal => members.Count;
    public int Sort { get; private set; }

    public static readonly string[] SortLabels =
    {
        "$s_guild_member_sort_grade", "$s_guild_member_sort_name", "$s_guild_member_sort_level", "$s_guild_member_sort_job",
        "$s_guild_member_sort_constribute", "$s_guild_member_sort_total_constribute", "$s_guild_member_sort_trophy", "$s_guild_member_sort_item_level",
        "$s_guild_member_sort_raid",
    };
    /// <summary>The orders there are: the one by raid points, the last, comes with the raids.</summary>
    public int SortCount => Features.HasFlag(GuildFeatures.Raid) ? SortLabels.Length : SortLabels.Length - 1;

    /// <summary>The number a member's row shows on its right under an order that has one.</summary>
    public static long? SortNumber(GuildMemberRow m, GuildSort sort) => sort switch
    {
        GuildSort.Contribution => m.Contribution,
        GuildSort.TotalContribution => m.TotalContribution,
        GuildSort.Trophy => m.Trophy,
        GuildSort.ItemLevel => m.ItemLevel,
        GuildSort.Raid => m.Raid,
        _ => null,
    };

    static int ByGrade(GuildMemberRow a, GuildMemberRow b) => a.Grade != b.Grade ? a.Grade.CompareTo(b.Grade) : string.CompareOrdinal(a.Name, b.Name);
    static int Compare(GuildMemberRow a, GuildMemberRow b, GuildSort sort)
    {
        if (a.Offline != b.Offline) return a.Offline ? 1 : -1;
        int c = sort switch
        {
            GuildSort.Name => string.CompareOrdinal(a.Name, b.Name),
            GuildSort.Level => b.Level.CompareTo(a.Level),
            GuildSort.Job => a.Job.CompareTo(b.Job),
            _ when SortNumber(a, sort) is { } x && SortNumber(b, sort) is { } y => y.CompareTo(x),
            _ => a.Grade.CompareTo(b.Grade),
        };
        return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
    }

    void Arrange()
    {
        var order = (GuildSort)Sort;
        sorted = members.ToArray();
        Array.Sort(sorted, (a, b) => Compare(a, b, order));
        managed = members.ToArray();
        Array.Sort(managed, static (a, b) => a.Me != b.Me ? a.Me ? -1 : 1 : ByGrade(a, b));
        receivers = members.ToArray();
        Array.Sort(receivers, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        Me = members.Find(m => m.Name == Player);
        SetTabs();
        if (Page is GuildPage.Member or GuildPage.Manage) RowsChanged();
        Mark(GuildDirty.Frame | GuildDirty.Page | GuildDirty.List);
    }

    void SetMembers(List<GuildMemberRow> to) { members.Clear(); members.AddRange(to); KeepChosen(); Arrange(); }

    void AddMember(GuildMemberRow m)
    {
        int at = members.FindIndex(o => o.Name == m.Name);
        if (at < 0) members.Add(m);
        else if (members[at] == m) return;
        else members[at] = m;
        KeepChosen();
        Arrange();
    }

    void RemoveMember(string name)
    {
        if (members.RemoveAll(m => m.Name == name) == 0) return;
        KeepChosen();
        Arrange();
    }

    void SetPlayer(string name)
    {
        Player = name;
        Arrange();
    }

    public void SetSort(int sort)
    {
        if ((uint)sort >= SortCount || sort == Sort) return;
        Sort = sort;
        Arrange();
    }

    GuildGradeRow[] grades = Array.Empty<GuildGradeRow>();
    public IReadOnlyList<GuildGradeRow> GradeRows => grades;
    public GuildGradeRow GradeOf(int index) => Array.Find(grades, g => g.Index == index);
    void SetGrades(List<GuildGradeRow> to)
    {
        if (to.SequenceEqual(grades)) return;
        grades = to.ToArray();
        SetTabs();
        Mark(GuildDirty.All);
    }

    /// <summary>The member's menu, at a place of the stage.</summary>
    public void PickMemberMenu(string name, double x, double y) => Tell("OnGuildMemberPopupMenu", x, y, name);
    public void PickMemo() { if (Free && Me is { } me) Tell("OnClickMemoButton", me.Name); }

    // ---- the master's page

    string chosen;
    /// <summary>The member the page's buttons are about: the first row until another is clicked.</summary>
    public GuildMemberRow Chosen => members.Find(m => m.Name == chosen) ?? (managed.Length > 0 ? managed[0] : null);
    void KeepChosen() { if (chosen != null && !members.Exists(m => m.Name == chosen)) { chosen = null; if (Popup == GuildPopup.MemberGrade) ClosePopup(); } }

    public void PickMember(string name)
    {
        if (chosen == name || !members.Exists(m => m.Name == name)) return;
        chosen = name;
        Mark(GuildDirty.Page | GuildDirty.List);
    }

    public void PickExpel() { if (Free && Chosen is { } m) Tell("onExpelMember", m.Name); }
    public void PickChangeMaster() { if (Free && Chosen is { } m) Tell("onChangeMaster", m.Name); }

    // ---- the info page

    public string MasterName { get; private set; } = "";
    public string MasterInfo { get; private set; } = "";
    public string MasterPhoto { get; private set; } = "";
    void SetMaster(string name, string info, string photo) { (MasterName, MasterInfo, MasterPhoto) = (name, info, photo); Mark(GuildDirty.Page); }
    public int Level { get; private set; }
    /// <summary>There is no higher level.</summary>
    public bool MaxLevel { get; private set; }
    public double LevelRate { get; private set; }
    /// <summary>More experience for the guild runs as an event.</summary>
    public bool ExpEvent { get; private set; }

    public void PickMark() { if (CanChangeMark) Tell("OnChangeMark"); }
    public void PickNotice() { if (Free && CanChangeNotice) Tell("OnChangeNotify"); }
    public void PickPropensity() => Tell("OnChangePropensity");
    /// <summary>Only a guild without levels buys room for members.</summary>
    public bool SellsRoom => !Features.HasFlag(GuildFeatures.Levels);
    public void PickCapacity() { if (Free && IsMaster && SellsRoom) Tell("OnExtendCapacity"); }
    /// <summary>The master breaks the guild up, everyone else leaves it.</summary>
    public void PickLeave() { if (Free) Tell(IsMaster ? "onBreakGuild" : "onLeaveGuild"); }
    public void PickRank() => Tell("OnOpenGuildRank");

    // ---- without a guild

    public IReadOnlyList<GuildSearchRow> Search { get; private set; } = Array.Empty<GuildSearchRow>();
    public IReadOnlyList<GuildSearchRow> MyRequests { get; private set; } = Array.Empty<GuildSearchRow>();
    public IReadOnlyList<GuildSearchRow> JoinRows => Inner == 0 ? Search : MyRequests;
    public int SearchPageNumber { get; private set; } = 1;
    public int SearchPages { get; private set; }

    public void PickSearch() => Tell("OnSearchGuild");
    public void PickSearchByName() => Tell("OnSearchGuildByName");
    public bool CanTurn(bool on) => Page switch
    {
        GuildPage.Join => Inner == 0 && (on ? SearchPageNumber < SearchPages : SearchPageNumber > 1),
        GuildPage.Accept => on ? AcceptPageNumber < AcceptPages : AcceptPageNumber > 1,
        _ => false,
    };
    public void PickTurn(bool on)
    {
        if (!CanTurn(on)) return;
        if (Page == GuildPage.Join) Tell(on ? "OnSearchNextPage" : "OnSearchPrePage");
        else Tell(on ? "OnAcceptMemberNextPage" : "OnAcceptMemberPrevPage");
    }
    /// <summary>The row's button: asks to join, or takes the request back.</summary>
    public void PickJoin(int row)
    {
        if (!Free || (uint)row >= (uint)JoinRows.Count) return;
        var r = JoinRows[row];
        if (r.Asked) Tell("OnRequestCancelJoin", r.RequestId);
        else Tell("OnRequestJoin", r.GuildId);
    }
    public void PickMasterMenu(int row, double x, double y)
    {
        if ((uint)row < (uint)JoinRows.Count) Tell("OnSearchGuildMasterPopupMenu", x, y, JoinRows[row].Master);
    }
    public void PickCreate() { if (Free) Tell("OnClickCreateGuild"); }

    // ---- who asks to be taken in

    public IReadOnlyList<GuildAcceptRow> Requests { get; private set; } = Array.Empty<GuildAcceptRow>();
    public int AcceptPageNumber { get; private set; } = 1;
    public int AcceptPages { get; private set; }
    /// <summary>The guild is in the list others search.</summary>
    public bool Listed { get; private set; }
    public void PickAnswer(int row, bool accept)
    {
        if (Free && (uint)row < (uint)Requests.Count) Tell(accept ? "OnAcceptMemeber" : "OnRejectMember", Requests[row].RequestId);
    }
    public void SetListed(bool listed)
    {
        if (Listed == listed) return;
        Listed = listed;
        Mark(GuildDirty.Page);
    }
    public void PickListed()
    {
        if (!Free) return;
        Listed = !Listed;
        Mark(GuildDirty.Page);
        Tell("OnChageRegistSearch", Listed);
    }
    public void PickRequestMenu(int row, double x, double y)
    {
        if ((uint)row < (uint)Requests.Count) Tell("OnAcceptGuildMemeberPopupMenu", x, y, Requests[row].CharId, Requests[row].Name);
    }

    // ---- the skills

    /// <summary>The skills of one of the two pages, and the pictures of those that run.</summary>
    public sealed class SkillSet
    {
        /// <summary>False for a day after joining: nothing of the list is used or raised.</summary>
        public bool CanUse { get; private set; } = true;
        public IReadOnlyList<GuildSkillRow> Rows { get; private set; } = Array.Empty<GuildSkillRow>();
        public IReadOnlyList<string> Active { get; set; } = Array.Empty<string>();
        internal void Set(bool canUse, List<GuildSkillRow> rows) => (CanUse, Rows) = (canUse, rows);
        internal bool SetTimes(List<(int Id, int Cooldown, int Left, double Rate)> times)
        {
            var to = Rows.ToArray();
            bool changed = false;
            foreach (var t in times)
            {
                int at = Array.FindIndex(to, r => r.Id == t.Id);
                if (at < 0) continue;
                var row = to[at] with { Cooldown = t.Cooldown, Left = t.Left, Rate = t.Rate };
                if (row == to[at]) continue;
                to[at] = row;
                changed = true;
            }
            if (changed) Rows = to;
            return changed;
        }
    }
    readonly SkillSet guildSkills = new(), memberSkills = new();
    public SkillSet Skills(GuildPage page) => page == GuildPage.MemberSkill ? memberSkills : guildSkills;
    /// <summary>The time a skill in use has left, as its icon shows it.</summary>
    public Func<int, string> LeftText = static seconds => seconds.ToString(CultureInfo.InvariantCulture);
    void SetSkillTimes(Sheet s, List<(int, int, int, double)> times) { if (Skills(s.Page).SetTimes(times) && Page == s.Page) Mark(GuildDirty.Time); }

    public void PickSkill(int id, bool upgrade)
    {
        var skills = Skills(Page);
        if (!Free || !skills.CanUse || skills.Rows.FirstOrDefault(r => r.Id == id) is not { } row) return;
        if (upgrade ? !row.CanUpgrade : row.State != 0) return;
        Tell((Page == GuildPage.MemberSkill, upgrade) switch
        {
            (false, false) => "OnGuildSkillUse", (false, true) => "OnGuildSkillUpgrade",
            (true, false) => "OnGuildMemberSkillUse", (true, true) => "OnGuildMemberSkillUpgrade",
        }, id);
    }

    // ---- the events

    public IReadOnlyList<GuildEventRow> Events { get; private set; } = Array.Empty<GuildEventRow>();
    public bool VsGameOn { get; private set; }
    public bool VsGameRegistered { get; private set; }
    public void SetVsGame(bool on, bool registered) { (VsGameOn, VsGameRegistered) = (on, registered); if (Page == GuildPage.Event) Mark(GuildDirty.Page); }
    public void PickVsGame() { if (Free && VsGameOn) VsGamePicked?.Invoke(!VsGameRegistered); }
    /// <summary>The row's button: opens the event, or joins an open one.</summary>
    public void PickEvent(int id)
    {
        if (!Free || Events.FirstOrDefault(e => e.Id == id) is not { State: 0 or 1 } row) return;
        Tell(row.State == 0 ? "onEventOpen" : "onEventJoin", id);
    }

    // ---- the house, the storage, the raids

    public IReadOnlyList<(string One, string Two)> Facilities { get; private set; } = Array.Empty<(string, string)>();
    public IReadOnlyList<GuildNpcRow> Npcs { get; private set; } = Array.Empty<GuildNpcRow>();
    public IReadOnlyList<GuildRaidRow> Raids { get; private set; } = Array.Empty<GuildRaidRow>();
    public void PickUpgradeHouse() => Tell("OpenUpgradePopup");
    public void PickNpc(int type) { if (Free && Npcs.FirstOrDefault(n => n.Type == type) is { CanUpgrade: true }) Tell("OnUpgradeNpc", type); }
    public void PickDungeon() => Tell("onOpenDungeonDialog");

    /// <summary>The storage's chosen slot, null for none.</summary>
    public string Slot { get; private set; }
    (int Id, int Rank) slotItem;
    /// <summary>The storage's slots, in the order of its items.</summary>
    public Func<IReadOnlyList<string>> StorageSlots = static () => Array.Empty<string>();
    public void PickSlot(string binding)
    {
        if (Slot == binding || StorageItem(binding) is not { } item) return;
        (Slot, slotItem) = (binding, (item.Id, item.Rank));
        Mark(GuildDirty.Page | GuildDirty.List);
    }
    /// <summary>The slots are filled anew: the chosen item may lie in another one, or be gone.</summary>
    void KeepSlot()
    {
        if (Slot == null) return;
        Slot = StorageSlots().FirstOrDefault(b => StorageItem(b) is { } i && (i.Id, i.Rank) == slotItem);
        if (Slot == null) { if (Popup == GuildPopup.Gift) ClosePopup(); }
        else if (Popup == GuildPopup.Gift) TypeGiftCount(GiftCount);
    }
    readonly List<(string, object)> slotMembers = new();
    public void ReadSlot(string binding, BagSlotLook look, bool count = true)
    {
        slotMembers.Clear();
        look.Read(SlotMembers != null && SlotMembers(binding, slotMembers) ? slotMembers : null);
        if (!count) look.Over.RemoveAll(static o => o.Text != null);
    }

    // ---- the championship

    public bool InformArena { get; private set; }
    /// <summary>0 not registered, 1 registered, 2 a battle can be joined; more has no button.</summary>
    public int PvpState { get; private set; } = -1;
    public double RatingRate { get; private set; }
    public int RatingGrade { get; private set; }
    public IReadOnlyList<GuildMatchRow> Matches { get; private set; } = Array.Empty<GuildMatchRow>();
    public IReadOnlyList<GuildSeasonRow> Seasons { get; private set; } = Array.Empty<GuildSeasonRow>();
    readonly Dictionary<string, string> marks = new();
    /// <summary>The picture of a guild's mark by the guild's id, "" before it is known.</summary>
    public string MarkOf(string guild) => marks.TryGetValue(guild, out var path) ? path : "";
    /// <summary>The battle whose rounds are shown, -1 for none.</summary>
    public int Unfolded { get; private set; } = -1;
    public void PickUnfold(int row)
    {
        if ((uint)row >= (uint)Matches.Count || Matches[row].NoFight) return;
        Unfolded = Unfolded == row ? -1 : row;
        RowsChanged();
        Mark(GuildDirty.List);
    }
    public void PickInform() { InformArena = !InformArena; Mark(GuildDirty.Page); Tell("OnChangedInformArenaMatching", InformArena); }
    public void PickPvpRank() => Tell("OnViewPvpRank");
    public void PickPvp()
    {
        if (Free && PvpState is >= 0 and <= 2) Tell(PvpState switch { 0 => "OnRegistPVP", 1 => "OnUnregistPVP", _ => "OnJoinPVP" });
    }

    // ---- the small windows

    public GuildPopup Popup { get; private set; }

    void OpenPopup(GuildPopup popup)
    {
        if (Popup == popup) return;
        Popup = popup;
        PopupChanged();
        Mark(GuildDirty.Popup);
        FieldsDue();
    }
    public void ClosePopup() => OpenPopup(GuildPopup.None);

    // the grades' names and rights
    GuildGradeRow[] edited = Array.Empty<GuildGradeRow>();
    public int EditGrade { get; private set; }
    public IReadOnlyList<GuildGradeRow> Edited => edited;
    public int GradeNameMax { get; private set; }
    void IGuildWindow.SetGradeNameMax(int chars) => GradeNameMax = chars;

    public void PickGrades()
    {
        if (!IsMaster || grades.Length == 0) return;
        edited = grades.ToArray();
        EditGrade = 0;
        OpenPopup(GuildPopup.Grades);
    }
    public void PickEditGrade(int grade) { if ((uint)grade < (uint)edited.Length && grade != EditGrade) { EditGrade = grade; Mark(GuildDirty.Popup); FieldsDue(); } }
    /// <summary>The rights shown: the newer guilds have no use for the ones to the championship and to the guild's skills.</summary>
    public bool RightShown(int check) => !Features.HasFlag(GuildFeatures.Levels) || GradeRights[check] is not (0x100 or 0x200);
    /// <summary>The first grade is the master's: it keeps every right.</summary>
    public bool RightEditable => EditGrade != 0;
    public bool RightOn(int check) => EditGrade == 0 || EditGrade < edited.Length && (edited[EditGrade].Rights & GradeRights[check]) != 0;
    public void PickRight(int check)
    {
        if (!RightEditable || (uint)check >= GradeRights.Length) return;
        var g = edited[EditGrade];
        edited[EditGrade] = g with { Rights = g.Rights ^ GradeRights[check] };
        Mark(GuildDirty.Popup);
    }
    public void TypeGradeName(string name) { if (EditGrade < edited.Length) edited[EditGrade] = edited[EditGrade] with { Name = name }; }
    /// <summary>A grade without a name sends nothing.</summary>
    public void PickGradesOk()
    {
        if (Popup != GuildPopup.Grades || !Free) return;
        ClosePopup();
        if (Array.Exists(edited, static g => g.Name.Length == 0)) return;
        Tell("onChangeGrade", (object)edited.ToArray());
    }

    // the grade of the chosen member
    /// <summary>The grade picked for the member, from 1: the first is the master's.</summary>
    public int NewGrade { get; private set; } = 1;
    public void PickMemberGrade()
    {
        if (!Free || Chosen is not { } m) return;
        if (m.Me) { Tell("onChageGradeError", 2); return; }
        NewGrade = Math.Max(1, m.Grade);
        OpenPopup(GuildPopup.MemberGrade);
    }
    public void PickNewGrade(int grade) { if (grade > 0 && GradeOf(grade) != null && grade != NewGrade) { NewGrade = grade; Mark(GuildDirty.Popup); } }
    public void PickMemberGradeOk()
    {
        if (Popup != GuildPopup.MemberGrade || !Free || Chosen is not { } m) return;
        ClosePopup();
        Tell("onChangeMemberGrade", m.Name, NewGrade);
    }

    // the donation
    public string DonateText { get; private set; } = "";
    public int DonateMax { get; private set; } = 1;
    public int DonateCount { get; private set; } = 1;
    void OpenDonate(int done, int max, string text)
    {
        (DonateText, DonateMax, DonateCount) = (text, Math.Max(1, max - done), 1);
        OpenPopup(GuildPopup.Donate);
        Mark(GuildDirty.Popup);
    }
    public void PickDonateCount(int count)
    {
        count = Math.Clamp(count, 1, DonateMax);
        if (count == DonateCount) return;
        DonateCount = count;
        Mark(GuildDirty.Popup);
    }
    public void PickDonateOk()
    {
        if (Popup != GuildPopup.Donate || !Free) return;
        ClosePopup();
        Tell("onDonate", DonateCount);
    }

    // what kind of guild it is, or which kinds are searched
    public int PropensityKind { get; private set; }
    public int PropensityValue { get; private set; }
    public bool PropensityEditable { get; private set; }
    void OpenPropensity(int value, int kind, bool editable)
    {
        (PropensityValue, PropensityKind, PropensityEditable) = (value, kind, editable);
        OpenPopup(GuildPopup.Propensity);
        Mark(GuildDirty.Popup);
    }
    /// <summary>The kinds stand in three groups: 1-8, 9-12 and 13-16.</summary>
    public static int PropensityGroup(int type) => type < 8 ? 0 : type < 12 ? 1 : 2;
    public bool PropensityOn(int type) => (PropensityValue & 1 << type) != 0;
    public void PickType(int type)
    {
        if (!PropensityEditable || (uint)type >= PropensityTypes) return;
        PropensityValue ^= 1 << type;
        Mark(GuildDirty.Popup);
    }
    public void PickPropensityOk()
    {
        if (Popup != GuildPopup.Propensity || !PropensityEditable) return;
        ClosePopup();
        Tell("onSetPropensity", PropensityKind, PropensityValue);
    }

    // the letter to the guild
    public (string Title, string Body) Mail { get; private set; } = ("", "");
    public void TypeMail(string title, string body) { if (Mail != (title, body)) { Mail = (title, body); Mark(GuildDirty.Popup); } }
    public void PickSend() { if (Popup == GuildPopup.Mail && Free) Tell("onSend"); }

    // an item of the storage for a member
    public GuildMemberRow GiftTo { get; private set; }
    public int GiftCount { get; private set; } = 1;
    /// <summary>The storage's gift button works for a chosen item only.</summary>
    public bool CanGift => Slot != null && StorageItem(Slot) != null;
    public void PickGift()
    {
        if (!Free || !CanGift) return;
        (GiftTo, GiftCount) = (null, 1);
        OpenPopup(GuildPopup.Gift);
        FieldsDue();
    }
    public void PickReceiver(string name) { if (members.Find(m => m.Name == name) is { } m) { GiftTo = m; Mark(GuildDirty.Popup); } }
    public void TypeGiftCount(int count)
    {
        count = Math.Clamp(count, 1, Slot != null && StorageItem(Slot) is { } item ? Math.Max(1, item.Count) : 1);
        if (count != GiftCount) { GiftCount = count; Mark(GuildDirty.Popup); }
    }
    /// <summary>The window closes when the controller sent the gift (onGiftPopDown), not before.</summary>
    public void PickGiftOk()
    {
        if (Popup != GuildPopup.Gift || !Free || GiftTo == null || Slot == null || StorageItem(Slot) is not { } item) return;
        Tell("onGiftGuildItem", GiftTo.Name, item.Id, item.Rank, GiftCount);
    }
}
