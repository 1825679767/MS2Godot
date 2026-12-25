using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>One CGameMenuDef (placeholder/cgamemenutable.h): a menu entry's name (the movie's instance and icon name),
/// caption key, tooltip keys, key table command (m_nKeyBind), the dialog it toggles (m_nUiId) and the feature the client
/// tests before it registers the entry (0 = none). <see cref="Action"/> names the UIGameMenuDialog method bound to
/// m_onClick; <see cref="EnabledBy"/> / <see cref="NewBy"/> name the functions bound to m_isEnabled / m_hasNew.</summary>
public sealed record GameMenuDef(int Id, string Name, string Label, string Tooltip, string DisabledTooltip, int KeyBind, int UiId,
    int Feature, string Action = null, string EnabledBy = null, string NewBy = null);

/// <summary>The <see cref="GameMenuDef.Action"/> names the HUD answers itself (the rest are only logged).</summary>
public static class GameMenuActions
{
    /// <summary>The world_champion entry's handler (@0x14193d520, uigamemenudialog.cpp:2186): the world champion reward dialog's
    /// (0x4f68) SendWorldChampionMode8.</summary>
    public const string WorldChampion = "SendWorldChampionMode8";
    /// <summary>The pssbshop entry's handler, ToggleShopTab(9) (@0x14193d5c0, uigamemenudialog.cpp:2209).</summary>
    public const string ToggleSystemShop = "ToggleSystemShop";
    /// <summary>The home entry's handler (@0x14193b750, uigamemenudialog.cpp:1830-1880): the return to the own home, or in the own
    /// home its leave and mode toggles (<see cref="Ms2.Ui.HomeReturn"/>).</summary>
    public const string ReturnHome = "FUN_14193b750";
    /// <summary>The beauty_hair entry's handler (@0x14193bf70): the goto-beauty-map box for map type 1 (<see cref="GameMenuGoto.BeautyHair"/>).</summary>
    public const string BeautyHair = "FUN_14193bf70";
    /// <summary>The beauty_skin entry's handler (@0x14193bfa0): the goto-beauty-map box for map type 3.</summary>
    public const string BeautySkin = "FUN_14193bfa0";
    /// <summary>The beauty_item entry's handler (@0x14193bfd0): the goto-beauty-map box for map type 5.</summary>
    public const string BeautyItem = "FUN_14193bfd0";
    /// <summary>The epic_restart entry's handler (@0x14193c000, uigamemenudialog.cpp:1946).</summary>
    public const string EpicRestart = "FUN_14193c000";
    /// <summary>The skyFortress entry's handler (@0x14193d030, uigamemenudialog.cpp:2100).</summary>
    public const string SkyFortress = "FUN_14193d030";
    /// <summary>The learning entry's handler.</summary>
    public const string OpenLearningQuest = "OpenLearningQuestDialog";
    /// <summary>The jobchange entry's handler, ToggleDialog(0x4f6b) (@0x14193d590, uigamemenudialog.cpp:2200).</summary>
    public const string ToggleChangeJob = "FUN_14193d590";
    /// <summary>The fame entry's handler: the warn2 notice without an open alliance, else ToggleDialog(0x4f54)
    /// (@0x14193cea0, uigamemenudialog.cpp:2101).</summary>
    public const string ToggleFamePointBoard = "FUN_14193cea0";
    /// <summary>The dungeonSearch entry's handler: ToggleDialog(0x4f84) while feature 0xf9 is on, else ToggleDialog(0x4f1c)
    /// (@0x14193d5e0, uigamemenudialog.cpp:2213; the key action 400018 does the same, keytable.cpp:806-808).</summary>
    public const string ToggleDungeonSearch = "FUN_14193d5e0";
    /// <summary>The individualbattle entry's handler: ToggleDialog(0x4f04) while feature 0x4e is on, else the
    /// s_pvp_arena_close_test_season_msg box (@0x14193b670, uigamemenudialog.cpp:1821-1827).</summary>
    public const string ToggleArena = "FUN_14193b670";
    /// <summary>The pet entry's handler: ToggleDialog(0x4f38) while feature 0x8c is on (@0x14193c730,
    /// uigamemenudialog.cpp:2014).</summary>
    public const string TogglePetSystem = "FUN_14193c730";
    /// <summary>The attend entry's handler, ToggleDialog(0x4eb8) (@0x14193c630, uigamemenudialog.cpp:1997).</summary>
    public const string ToggleAttend = "FUN_14193c630";
    /// <summary>The mentoring entry's handler: the season, shutdown, candidate and level notices, else CloseDialog(0x4f4b) when it is
    /// open or the Mentor u8 9 request (@0x14193c930, uigamemenudialog.cpp:2052).</summary>
    public const string ToggleMentoring = "FUN_14193c930";
    /// <summary>The levelup_package entry's handler (@0x14193c3c0, uigamemenudialog.cpp:1970): the invalid event notice, the
    /// use item notice, else the dialog.</summary>
    public const string LevelUpPackage = "FUN_14193c3c0";
    /// <summary>The ugcshop entry's handler, ToggleDialog(0x4ec1) (@0x14193b630) once CTradeManagerEx::CanStartTrade holds.</summary>
    public const string ToggleUgcShop = "FUN_14193b630";
    /// <summary>The design entry's handler (@0x14193bbe0, uigamemenudialog.cpp:1881): close 0x4e69 when open, else open it when the ugc
    /// terms were agreed this session, else the ugc terms box (type 0x1e) whose answer 0 opens it and marks the terms agreed.</summary>
    public const string ToggleUgcDesign = "FUN_14193bbe0";
    /// <summary>The payback entry's handler: feature 0x109, the reset window and availability notices, else ToggleDialog(0x4f93)
    /// (@0x14193d700, uigamemenudialog.cpp:2238).</summary>
    public const string TogglePayback = "FUN_14193d700";
    /// <summary>The stamp entry's handler: the s_stampevent_invalid_event notice without a stamp event, else ToggleDialog(0x4f33)
    /// (UIGameMenuDialog::OpenStampEventDialog @0x14193c550, uigamemenudialog.cpp:1986).</summary>
    public const string OpenStampEvent = "OpenStampEventDialog";
    /// <summary>The timerun entry's handler: no event closes it, FUN_140ee3290 false shows the s_event_mission_timerun_invalid notice, else
    /// ToggleDialog(0x4f43) (@0x14193c800, uigamemenudialog.cpp:2005).</summary>
    public const string ToggleTimeRun = "FUN_14193c800";
    /// <summary>The rps entry's handler: the s_rpsevent_invalid_event notice without an event, else ToggleDialog(0x4f5f) (@0x14193d250).</summary>
    public const string ToggleRps = "FUN_14193d250";
    /// <summary>The coupledance entry's handler: the s_microgame_couple_dance_event_invalid_event notice without an event, else
    /// ToggleDialog(0x4f71) (@0x14193d320, uigamemenudialog.cpp:2147).</summary>
    public const string ToggleCoupleDance = "FUN_14193d320";
    /// <summary>The gallery entry's handler: the s_galleryevent_invalid_event notice without an event, else ToggleDialog(0x4f59) (@0x14193cf60).</summary>
    public const string ToggleGallery = "FUN_14193cf60";
    /// <summary>The cashAttend entry's handler: ToggleDialog(0x4eb9) (@0x14193d560).</summary>
    public const string ToggleCashAttend = "FUN_14193d560";
    /// <summary>The vip entry's handler: feature 0x4a -> ToggleDialog(0x4f1b) (@0x14193bda0, uigamemenudialog.cpp:1902).</summary>
    public const string ToggleVip = "FUN_14193bda0";
    /// <summary>The cashshop entry's handler: CCashMarketMan::GetFlag() -> ToggleDialog(0x4ebc) else box 0xa69 (@0x14193b5b0, uigamemenudialog.cpp:1805).</summary>
    public const string ToggleCashShop = "FUN_14193b5b0";
    /// <summary>The longtermattendgift entry's handler: the invalid event notice without an event, else ToggleDialog(0x4f98) (@0x14193c660, uigamemenudialog.cpp:2003).</summary>
    public const string OpenLongTermAttendGift = "OpenLongTermAttendGiftDialog";
    /// <summary>The characterSelect entry's handler, SendRequestQuit (@0x14193d3d0, uigamemenudialog.cpp:2158).</summary>
    public const string SelectCharacter = "FUN_14193d3d0";
    /// <summary>The fieldrewards entry's handler: the field rewards window toggled (<see cref="RewardDashboardDialogController"/>; it has
    /// no dialog id of its own here).</summary>
    public const string ToggleFieldRewards = "ToggleFieldRewards";
    /// <summary>The end entry's handler: the game exit box 0x288 (@0x14193d400, uigamemenudialog.cpp:2164).</summary>
    public const string GameEnd = "FUN_14193d400";
}

/// <summary>One CGameMenuItem: a table/gamemenu.xml menu or child, with its filter.</summary>
public sealed class GameMenuItem
{
    public int Id, Row, Col;
    /// <summary>m_eFilterType (ParseGameMenuFilter @0x140cf7a60): "", eventID, eventType, attendGift, cashAttend, season.</summary>
    public string FilterType = "";
    public string FilterValue = "";
    /// <summary>m_nFilterEventId: the filter value of an eventID item as a number (Load @0x140cf0970), 0 for an empty one.</summary>
    public int FilterEventId;
    public readonly List<GameMenuItem> Children = new();

    /// <summary>HasId @0x140cf0b50.</summary>
    public bool HasId(int id)
    {
        if (Id == id) return true;
        foreach (var c in Children) if (c.HasId(id)) return true;   // a loop: the guide arrow asks this every frame
        return false;
    }

    /// <summary>IsAffectedBy @0x140cf0e90: whether the change of game event <paramref name="eventId"/> of type
    /// <paramref name="eventName"/> can show or hide this item. An item with an event filter answers for itself, any other one
    /// asks its children.</summary>
    public bool IsAffectedBy(int eventId, string eventName)
    {
        switch (FilterType)
        {
            case "eventID": return FilterEventId == eventId;
            case "eventType": return FilterValue == eventName;
            case "attendGift": return eventName == "AttendGift";
            case "cashAttend": return eventName == "CashAttend";
        }
        foreach (var c in Children) if (c.IsAffectedBy(eventId, eventName)) return true;
        return false;
    }

    /// <summary>The two event filters of IsVisible (@0x140cf0bf0, gameeventmanagercli.cpp:335-342): eventID while the event of
    /// that id is held (GameEventManagerCli::Find), eventType while any event of that type is (IsEnabled).</summary>
    public bool EventFilterPasses(Ms2.Ui.GameEventStates events) => events != null && FilterType switch
    {
        "eventID" => events.Has(FilterEventId),
        "eventType" => events.IsEnabled(FilterValue),
        _ => false,
    };
}

/// <summary>
/// CGameMenuTable (client/ms2/gameeventmanagercli.cpp): the menu definitions RegisterDefs (@0x140cf1110) builds, and the
/// menu sets LoadXml (@0x140cf6ef0) reads from table/gamemenu.xml.
/// </summary>
public sealed class GameMenuTable
{
    /// <summary>Every CGameMenuDef RegisterDefs makes (gameeventmanagercli.cpp:486-692), in the order of its ids.</summary>
    public static IReadOnlyList<GameMenuDef> Defs => AllDefs;

    /// <summary>RegisterDefs in its order; an entry whose feature is off is not registered. Id 51's dialog is 0x4f67 with
    /// feature 251 on, else 0x4f87. Id 50 (the Mushking Royale lobby, the restored client's gameeventmanagercli.cpp:877-889; GMS
    /// menu loader 0x7e776d) has no click action, so a click toggles its dialog: the pass window 0x4fc1 with feature 160
    /// (SurvivalContents03) on, else the lobby 0x4fc0.</summary>
    static readonly GameMenuDef[] AllDefs =
    {
        new(1, "worldmap", "$s_gamemenu_btn_worldmap", "s_tooltip_gamemenu_worldmap", "", 400006, 0x4e42, 0),
        new(2, "mail", "$s_gamemenu_btn_mail", "s_tooltip_gamemenu_mail", "", 400013, 0x4e49, 0),
        new(3, "community", "$s_gamemenu_btn_community", "s_tooltip_gamemenu_community", "", 400012, 0x4e4d, 0),
        new(4, "guild", "$s_gamemenu_popup_guild", "s_tooltip_gamemenu_guild", "", 400014, 0x4e4f, 0),
        new(5, "levelup", "$s_gamemenu_popup_levelup", "s_tooltip_gamemenu_levelup", "", 400022, 0x4efa, 0),
        new(6, "arcade", "$s_gamemenu_popup_arcade", "s_tooltip_gamemenu_arcade", "", 400023, 0x4efd, 27),
        new(7, "option", "$s_gamemenu_btn_gameoption", "s_tooltip_gamemenu_gameoption", "", 0, 0x4e21, 0),
        new(8, "characterinfo", "$s_gamemenu_btn_userinfo", "s_tooltip_gamemenu_userinfo", "", 400002, 0x2711, 0),
        new(9, "inven", "$s_gamemenu_btn_inven", "s_tooltip_gamemenu_inven", "", 400001, 0x4e2d, 0),
        new(10, "skillbook", "$s_gamemenu_btn_skillbook", "s_tooltip_gamemenu_skillbook", "", 400005, 0x4f2d, 0),
        new(11, "quest", "$s_gamemenu_btn_quest", "s_tooltip_gamemenu_quest", "", 400007, 0x4e3e, 0),
        new(12, "achievement", "$s_gamemenu_btn_achievement", "s_tooltip_gamemenu_acheivement", "", 400009, 0x4e73, 0),
        new(13, "dungeonSearch", "$s_gamemenu_btn_dungeonSearch", "s_tooltip_gamemenu_dungeonSearch", "", 400018, 0, 0, Action: "FUN_14193d5e0"),
        new(14, "maver", "$s_gamemenu_popup_maview", "s_tooltip_gamemenu_maview", "", 400015, 0x4e6a, 59),
        new(15, "ugcshop", "$s_gamemenu_btn_ugc_shop", "s_tooltip_gamemenu_ugc_shop", "", 400016, 0x4ec1, 0, Action: GameMenuActions.ToggleUgcShop, NewBy: "CMeratMarketMan::HasBuyableAdProduct"),
        new(16, "cashshop", "$s_gamemenu_btn_cashshop", "s_tooltip_gamemenu_cashshop", "", 400017, 0x4ebc, 0, Action: "FUN_14193b5b0"),
        new(17, "beauty", "$s_gamemenu_popup_beauty", "s_tooltip_gamemenu_beauty", "", 400024, 0x4efe, 0),
        new(18, "blackmarket", "$s_gamemenu_popup_blackmarket", "s_tooltip_gamemenu_blackmarket", "", 400021, 0x4e97, 0),
        new(19, "individualbattle", "$s_gamemenu_popup_individualbattle", "s_tooltip_gamemenu_individualbattle", "", 400020, 0x4f04, 0, Action: GameMenuActions.ToggleArena),
        new(20, "characterability", "$s_gamemenu_popup_characterability", "s_tooltip_gamemenu_enable_characterability", "", 400025, 0x4f0c, 0),
        new(21, "design", "$s_gamemenu_btn_design", "s_tooltip_gamemenu_design", "", 400028, 0x4e69, 0, Action: GameMenuActions.ToggleUgcDesign),
        new(22, "home", "$s_gamemenu_btn_home", "s_tooltip_gamemenu_home", "s_returnhome_disable", 300035, 0, 0, Action: GameMenuActions.ReturnHome),
        new(23, "vip", "$s_gamemenu_btn_vip", "s_tooltip_gamemenu_vip", "", 400026, 0x4f1b, 74, Action: "FUN_14193bda0"),
        new(24, "mastery", "$s_gamemenu_btn_mastery", "s_tooltip_gamemenu_mastery", "", 400029, 0x4f1e, 0),
        new(25, "partysearch", "$s_gamemenu_btn_partysearch", "s_tooltip_gamemenu_partysearch", "", 400027, 0x4eda, 0),
        new(26, "learning", "$s_gamemenu_btn_learning", "s_tooltip_gamemenu_learning_quest", "", 400030, 0x4f18, 0, Action: GameMenuActions.OpenLearningQuest),
        new(27, "compactkey", "$s_gamemenu_btn_compactkey", "s_tooltip_gamemenu_compactkey", "", 400031, 0x4ef6, 0),
        new(28, "dictionary", "$s_gamemenu_btn_dictionary", "s_tooltip_gamemenu_dictionary", "", 400032, 0x4f0b, 0),
        new(29, "ranking", "$s_gamemenu_btn_ranking", "s_tooltip_gamemenu_ranking", "", 400033, 0x4f24, 0),
        new(30, "beauty_hair", "$s_gamemenu_btn_beauty_hair", "s_tooltip_gamemenu_beauty_hair", "", 300042, 0, 0, Action: "FUN_14193bf70"),
        new(31, "beauty_item", "$s_gamemenu_btn_beauty_item", "s_tooltip_gamemenu_beauty_item", "", 300043, 0, 0, Action: "FUN_14193bfd0"),
        new(32, "beauty_skin", "$s_gamemenu_btn_beauty_skin", "s_tooltip_gamemenu_beauty_skin", "", 300044, 0, 0, Action: "FUN_14193bfa0"),
        new(33, "club", "$s_gamemenu_btn_club", "s_tooltip_gamemenu_club", "", 400034, 0x4f25, 0),
        new(34, "epic_restart", "$s_gamemenu_btn_epic_restart", "s_tooltip_gamemenu_epic_restart", "", 0, 0, 0, Action: "FUN_14193c000"),
        new(35, "levelup_package", "$s_gamemenu_btn_levelup_package", "s_tooltip_gamemenu_levelup_package", "", 0, 0x4f2f, 0, Action: "FUN_14193c3c0", EnabledBy: "UILevelUpPackageDialog::HasOpenPackageQuest"),
        new(36, "maver", "$s_gamemenu_popup_adventurebar", "s_tooltip_gamemenu_adventurebar", "", 400015, 0x4e6a, 92),
        new(37, "stamp", "$s_gamemenu_popup_stampevent", "s_tooltip_gamemenu_stampevent", "", 0, 0x4f33, 0, Action: "OpenStampEventDialog"),
        new(38, "attend", "$s_gamemenu_popup_attendgift", "s_tooltip_gamemenu_attendgift", "", 0, 0x4eb8, 0, Action: GameMenuActions.ToggleAttend),
        new(39, "pet", "$s_gamemenu_btn_pet", "s_tooltip_gamemenu_pet", "", 400035, 0x4f38, 140, Action: GameMenuActions.TogglePetSystem),
        new(40, "live", "$s_gamemenu_btn_live_cam", "s_tooltip_gamemenu_live_cam", "", 400015, 0x4e6a, 0, Action: "FUN_14193c780"),
        new(41, "timerun", "$s_gamemenu_btn_time_run_event", "s_tooltip_gamemenu_time_run_event", "", 0, 0x4f43, 0, Action: "FUN_14193c800", EnabledBy: "UITimeRunEventDialog::FUN_140ee3290"),
        new(MentoringId, "mentoring", "$s_gamemenu_btn_mentoring", "s_tooltip_gamemenu_mentoring", "", 0, 0x4f4b, 0, Action: "FUN_14193c930", EnabledBy: "UIMentoringDialog::IsAvailable"),
        new(43, "dailymission", "$s_gamemenu_popup_dailymission", "s_tooltip_gamemenu_dailymission", "", 400036, 0x4f53, 0, EnabledBy: "UIDailyMissionDialog::FUN_140bffff0"),
        new(44, "fame", "$s_gamemenu_popup_fame", "s_tooltip_gamemenu_fame", "", 0, 0x4f54, 0, Action: "FUN_14193cea0"),
        new(45, "gallery", "$s_gamemenu_popup_galleryevent", "s_tooltip_gamemenu_gallery", "", 0, 0x4f59, 0, Action: "FUN_14193cf60"),
        new(46, "skyFortress", "$s_gamemenu_popup_sky_fortress", "s_tooltip_gamemenu_sky_fortress", "", 0, 0, 0, Action: "FUN_14193d030"),
        new(47, "rps", "$s_gamemenu_popup_rps", "s_tooltip_gamemenu_rps", "", 0, 0x4f5f, 0, Action: "FUN_14193d250"),
        new(48, "characterSelect", "$s_gamemenu_popup_characterselect", "s_tooltip_gamemenu_characterselect", "", 0, 0, 0, Action: GameMenuActions.SelectCharacter),
        new(49, "end", "$s_gamemenu_popup_end", "s_tooltip_gamemenu_end", "", 0, 0, 0, Action: GameMenuActions.GameEnd),
        // the icon symbol is export_common_menu_survival (commonResource has no export_common_menu_survivalmap; the xml id
        // "SurvivalMap" maps through Ids)
        new(50, "survival", "$s_maple_survival_title", "s_tooltip_gamemenu_survival", "", 0, 0x4fc0, 0),
        new(51, "adventure_level", "$s_gamemenu_popup_adventure_level", "s_tooltip_gamemenu_adventure_level", "", 0, 0x4f67, 0),
        new(52, "world_champion", "$s_gamemenu_popup_world_champion", "s_tooltip_gamemenu_world_champion", "", 0, 0, 199, Action: "SendWorldChampionMode8"),
        new(53, "cashAttend", "$s_gamemenu_popup_cashAttend", "s_tooltip_gamemenu_cashAttend", "", 0, 0x4eb9, 0, Action: "FUN_14193d560"),
        new(54, "jobchange", "$s_gamemenu_popup_changejob", "s_tooltip_gamemenu_changejob", "", 0, 0, 0, Action: GameMenuActions.ToggleChangeJob, EnabledBy: "UIChangeJobDialog::CanChangeJob"),
        new(55, "lapenshard", "$s_gamemenu_btn_lapenshard", "s_tooltip_gamemenu_lapenshard", "", 0, 0x4f6d, 211),
        new(57, "coupledance", "$s_gamemenu_popup_coupledance", "s_tooltip_gamemenu_coupledance", "", 0, 0x4f71, 0, Action: GameMenuActions.ToggleCoupleDance),
        new(59, "pssbshop", "$s_gamemenu_btn_pssbshop", "s_tooltip_gamemenu_pssbshop", "", 0, 0, 0, Action: GameMenuActions.ToggleSystemShop),
        new(60, "collectitemgroupevent", "$s_gamemenu_btn_collectitemgroupevent", "s_tooltip_gamemenu_collectitemgroupevent", "", 0, 0x4f81, 0),
        new(61, "bingoevent", "$s_gamemenu_btn_bingoevent", "s_tooltip_gamemenu_bingoevent", "", 0, 0x4f83, 0),
        new(62, "payback", "$s_gamemenu_btn_payback", "s_tooltip_gamemenu_payback", "", 0, 0x4f93, 0, Action: GameMenuActions.TogglePayback, EnabledBy: "UIPaybackDialog::IsPaybackAvailable"),
        new(63, "wedding", "$s_gamemenu_btn_wedding", "s_tooltip_gamemenu_wedding", "", 0, 0x4f8c, 0),
        new(64, "longtermattendgift", "$s_gamemenu_popup_longtermattendgift", "s_tooltip_gamemenu_longtermattendgift", "", 0, 0x4f98, 0, Action: "OpenLongTermAttendGiftDialog"),
        new(FieldRewardsId, "fieldrewards", "$s_gamemenu_btn_fieldrewards", "s_tooltip_gamemenu_fieldrewards", "", 0, 0, 0, Action: GameMenuActions.ToggleFieldRewards, EnabledBy: RewardDashboardDialogController.OfferedName),
        new(FishingBookId, "fishingbook", "$s_fishingbook_title", "s_tooltip_gamemenu_fishingbook", "", 0, 0x4ee6, 0),
        new(1000, "marketgroup", "$s_gamemenu_btn_market_group", "", "", 0, 0, 0),
        new(1001, "charactergroup", "$s_gamemenu_btn_character_group", "", "", 0, 0, 0),
        new(1002, "contentsgroup", "$s_gamemenu_btn_contents_group", "", "", 0, 0, 0),
        new(1004, "communitygroup", "$s_gamemenu_btn_community_group", "", "", 0, 0, 0),
        new(1003, "gamegroup", "$s_gamemenu_btn_game_group", "", "", 0, 0, 0),
        new(2000, "optiongroup_gamepad", "$s_gamemenu_btn_systemgroup", "", "", 0, 0, 0),
        new(2001, "charactergroup_gamepad", "$s_gamemenu_btn_character_group", "", "", 0, 0, 0),
        new(2002, "contentsgroup_gamepad", "$s_gamemenu_btn_contents_group", "", "", 0, 0, 0),
        new(2003, "gamegroup_gamepad", "$s_gamemenu_btn_game_group", "", "", 0, 0, 0),
        new(2004, "communitygroup_gamepad", "$s_gamemenu_btn_community_group", "", "", 0, 0, 0),
        new(2005, "marketgroup_gamepad", "$s_gamemenu_btn_market_group", "", "", 0, 0, 0),
    };

    /// <summary>
    /// The entries no stock client has: an extended server's data names them in its table/gamemenu.xml (FieldRewards, FishingBook) and brings
    /// their icons and strings. They are registered only when the table names them, so stock data keeps the stock list.
    /// </summary>
    public const int FieldRewardsId = 900, FishingBookId = 901;

    /// <summary>The mentoring window's entry.</summary>
    public const int MentoringId = 42;

    /// <summary>The names of available elements that are no entry here (a feature of the data's own server, say): they are left out.</summary>
    public IReadOnlyList<string> UnknownNames => unknown;
    readonly List<string> unknown = new();

    /// <summary>Parse_14021b830 (commonenum.cpp, the table at 0x143aac760): a menu id by its XML name, 0 for an unknown one; and the two
    /// names of an extended server's data.</summary>
    static readonly Dictionary<string, int> Ids = new(StringComparer.Ordinal)
    {
        ["WorldMap"] = 1, ["Mail"] = 2, ["Commuty"] = 3, ["Guild"] = 4, ["LevelUp"] = 5, ["Arcade"] = 6, ["Option"] = 7,
        ["Character"] = 8, ["Inventory"] = 9, ["Skill"] = 10, ["Quest"] = 11, ["Achieve"] = 12, ["DungeonSearch"] = 13,
        ["Maview"] = 14, ["MeratMarket"] = 15, ["CashShop"] = 16, ["Beauty"] = 17, ["BlackMarket"] = 18, ["IndividualBattle"] =
        19, ["CharacterAbility"] = 20, ["Design"] = 21, ["Home"] = 22, ["VIP"] = 23, ["Mastery"] = 24, ["PartySearch"] = 25,
        ["LearningQuest"] = 26, ["CompactKey"] = 27, ["Dictionary"] = 28, ["Ranking"] = 29, ["BeautyHair"] = 30, ["BeautyItem"]
        = 31, ["BeautySkin"] = 32, ["Club"] = 33, ["EpicRestart"] = 34, ["LevelUpPackage"] = 35, ["AdventureBar"] = 36,
        ["StampEvent"] = 37, ["AttendGift"] = 38, ["Pet"] = 39, ["LiveBroadCast"] = 40, ["TimeRunEvent"] = 41, ["Mentoring"] =
        42, ["DailyMission"] = 43, ["FamePointBoard"] = 44, ["GalleryEvent"] = 45, ["SkyFortress"] = 46, ["Rps"] = 47,
        ["CharacterSelect"] = 48, ["GameExit"] = 49, ["SurvivalMap"] = 50, ["AdventureLevel"] = 51, ["WorldChampion"] = 52,
        ["CashAttend"] = 53, ["ChangeJob"] = 54, ["Lapenshard"] = 55, ["MushkingRoyal"] = 56, ["CoupleDanceEvent"] = 57,
        ["MeratCharge"] = 58, ["PssbShop"] = 59, ["CollectItemGroupEvent"] = 60, ["BingoEvent"] = 61, ["Payback"] = 62,
        ["Wedding"] = 63, ["LongTermAttendGift"] = 64, ["FieldRewards"] = FieldRewardsId,
        ["FishingBook"] = FishingBookId, ["MarketGroup"] = 1000, ["CharacterGroup"] = 1001, ["ContentsGroup"] =
        1002, ["GameGroup"] = 1003, ["CommunityGroup"] = 1004, ["GamePad_SystemGroup"] = 2000, ["GamePad_CharacterGroup"] =
        2001, ["GamePad_ContentsGroup"] = 2002, ["GamePad_GameGroup"] = 2003, ["GamePad_CommunityGroup"] = 2004,
        ["GamePad_MarketGroup"] = 2005,
    };

    /// <summary>EGameMenuSet (ParseGameMenuSet @0x140cf7b30): game 0, gamePad 1, mushkingRoyal 2, mushkingRoyalPad 3.</summary>
    public const int SetGame = 0;

    readonly Dictionary<int, GameMenuDef> defs = new();
    readonly List<GameMenuDef> order = new();
    readonly List<GameMenuItem>[] sets = { new(), new(), new(), new() };

    /// <summary>Init @0x140cf10d0: RegisterDefs, then LoadXml. <paramref name="featureOn"/> is CFeatureManager by id,
    /// <paramref name="available"/> IsElementAvailable (the element's locale and feature), <paramref name="movieExists"/> whether the data
    /// has a movie (null: every one). <paramref name="global"/>: the global client's RegisterDefs (0x1406ea5c0) binds no m_isEnabled to
    /// the mentoring entry, so it shows without a mentoring event too (its click then tells why nothing opens).</summary>
    public GameMenuTable(XDocument xml, Func<int, bool> featureOn, Func<XElement, bool> available, Func<string, bool> movieExists = null,
        bool global = false)
    {
        foreach (var d in AllDefs)
        {
            if (d.Id is FieldRewardsId or FishingBookId && !Names(xml, d.Id)) continue;
            if (d.Id == FieldRewardsId && movieExists?.Invoke(RewardDashboardDialogController.MovieName) == false) continue;
            if (d.Feature != 0 && !featureOn(d.Feature)) continue;
            var def = d.Id == 51 && !featureOn(251) ? d with { UiId = 0x4f87 }
                : d.Id == 50 && featureOn(SurvivalPassFeature) ? d with { UiId = 0x4fc1 }
                : d.Id == MentoringId && global ? d with { EnabledBy = null } : d;
            defs[def.Id] = def;
            order.Add(def);
        }
        var root = xml?.Root;
        if (root == null || root.Name != "ms2") return;
        foreach (var set in root.Elements("menuSet"))
        {
            if (!available(set)) continue;
            int s = SetOf((string)set.Attribute("type"));
            foreach (var menu in set.Elements("menu"))
                if (available(menu) && Known(menu)) sets[s].Add(Load(menu, available));
        }
        // a table that has the child in the game set under its own feature and locale (the GMS2 one) decides itself
        if (featureOn(SurvivalMenuFeature) && !Names(xml, 50, SetGame)) AddSurvivalChild(sets[SetGame]);
    }

    /// <summary>Whether the table has an element of the id, available or not, in any set or in <paramref name="set"/>.</summary>
    static bool Names(XDocument xml, int id, int set = -1)
    {
        foreach (var s in xml?.Root?.Elements("menuSet") ?? Enumerable.Empty<XElement>())
        {
            if (set >= 0 && SetOf((string)s.Attribute("type")) != set) continue;
            foreach (var e in s.Descendants())
                if (Ids.TryGetValue((string)e.Attribute("id") ?? "", out int named) && named == id) return true;
        }
        return false;
    }

    /// <summary>SurvivalContents01 (gates the lobby's menu child) and SurvivalContents03 (the pass mode).</summary>
    public const int SurvivalMenuFeature = 158, SurvivalPassFeature = 160;

    /// <summary>
    /// The restored client's Init (gameeventmanagercli.cpp:408-432): table/gamemenu.xml has the SurvivalMap child only in the
    /// gamepad contents group, so with feature 158 on, every game-set ContentsGroup (1002) item that holds no id 50 gets a child 50
    /// right after its last IndividualBattle (19) child, or at its end without one.
    /// </summary>
    static void AddSurvivalChild(List<GameMenuItem> items)
    {
        foreach (var item in items)
        {
            if (item.Id != 1002 || item.HasId(50)) continue;
            int pos = item.Children.Count;
            for (int j = 0; j < item.Children.Count; j++)
                if (item.Children[j].Id == 19) pos = j + 1;
            item.Children.Insert(pos, new GameMenuItem { Id = 50 });
        }
    }

    /// <summary>The table read from the client's data (table/gamemenu.xml) with its features.</summary>
    public static GameMenuTable Load(PackSet packs, Func<int, bool> featureOn)
    {
        var xml = packs.Exists("Xml", "table/gamemenu.xml") ? GameStrings.Parse(packs.Read("Xml", "table/gamemenu.xml")) : null;
        return new GameMenuTable(xml, featureOn, e => LobbyFeatures.IsLocaleInList(packs, (string)e.Attribute("locale") ?? "")
            && LobbyFeatures.IsEnabledByName(packs, (string)e.Attribute("feature")),
            movie => packs.Exists("Resource/Gfx", movie + ".gfx"), LobbyFeatures.RegionOf(packs) == 2);
    }

    static int SetOf(string type) =>
        string.Equals(type, "gamePad", StringComparison.OrdinalIgnoreCase) ? 1
        : string.Equals(type, "mushkingRoyal", StringComparison.OrdinalIgnoreCase) ? 2
        : string.Equals(type, "mushkingRoyalPad", StringComparison.OrdinalIgnoreCase) ? 3 : SetGame;

    /// <summary>CGameMenuItem::Load @0x140cf0970: id, filterType, filterValue, row, col, and the available children.</summary>
    GameMenuItem Load(XElement e, Func<XElement, bool> available)
    {
        var item = new GameMenuItem
        {
            Id = Ids.TryGetValue((string)e.Attribute("id") ?? "", out int id) ? id : 0,
            FilterType = (string)e.Attribute("filterType") ?? "",
            FilterValue = (string)e.Attribute("filterValue") ?? "",
            FilterEventId = Int((string)e.Attribute("filterValue")),
            Row = Int((string)e.Attribute("row")),
            Col = Int((string)e.Attribute("col")),
        };
        foreach (var c in e.Elements("child"))
            if (available(c) && Known(c)) item.Children.Add(Load(c, available));
        return item;
    }

    /// <summary>Whether the element names an entry; a name that is none is kept in <see cref="UnknownNames"/> (the client gives it id 0, which
    /// shows nothing).</summary>
    bool Known(XElement e)
    {
        string name = (string)e.Attribute("id") ?? "";
        if (Ids.TryGetValue(name, out int id) && (id != FieldRewardsId || defs.ContainsKey(id))) return true;   // field rewards without its movie: no entry
        if (!unknown.Contains(name)) unknown.Add(name);
        return false;
    }

    static int Int(string s) => int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>GetTopItems @0x140cf7710.</summary>
    public IReadOnlyList<GameMenuItem> TopItems(int set = SetGame) => sets[set];

    /// <summary>IsAffectedBy @0x140cf7250: whether a game event's change can show or hide an item of the set.</summary>
    public bool IsAffectedBy(int eventId, string eventName, int set = SetGame)
    {
        foreach (var i in sets[set]) if (i.IsAffectedBy(eventId, eventName)) return true;
        return false;
    }

    /// <summary>Find @0x140cf7690.</summary>
    public GameMenuDef Find(int id) => defs.TryGetValue(id, out var d) ? d : null;

    /// <summary>FindByName @0x140cf7470: the first definition with the name, in the map's order. Two registered entries
    /// share "maver" (14 Maview, 36 the adventure bar); both toggle dialog 0x4e6a. The map's order is taken as the
    /// registration order here.</summary>
    public GameMenuDef FindByName(string name)
    {
        foreach (var d in order) if (d.Name == name) return d;
        return null;
    }

    /// <summary>FindIdByUiId @0x140cf73a0 (same order note as <see cref="FindByName"/>).</summary>
    public int FindIdByUiId(int uiId)
    {
        foreach (var d in order) if (d.UiId == uiId) return d.Id;
        return 0;
    }

    /// <summary>FindTopId @0x140cf72f0: the top item holding the id, 0 for none.</summary>
    public int FindTopId(int id, int set = SetGame)
    {
        foreach (var i in sets[set]) if (i.HasId(id)) return i.Id;
        return 0;
    }

    /// <summary>IsChild @0x140cf71f0.</summary>
    public bool IsChild(int id, int set = SetGame) => FindTopId(id, set) != id;

    /// <summary>FindTopItem @0x140cf77a0.</summary>
    public GameMenuItem FindTopItem(int id, int set = SetGame)
    {
        foreach (var i in sets[set]) if (i.Id == id) return i;
        return null;
    }
}
