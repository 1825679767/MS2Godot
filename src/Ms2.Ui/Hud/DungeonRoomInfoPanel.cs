using System.Text;
using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The data the room panel (UIDungeonRoomInfo) asks other client managers for. Each hook is optional: a hook left null means the
/// line, colour or state it feeds is not shown, never a guessed default. The panel's own helpers (the date and day texts, the score
/// text, the banner loader and the room description) are in the panel, not here.
/// </summary>
public sealed class DungeonRoomHooks
{
    /// <summary>The local player's name (vfunc_77) and character id (the party leader test).</summary>
    public Func<string> LocalName;
    public Func<long> SelfCharacterId;
    /// <summary>GetLanguage: the field order of the open period dates (FUN_14083bab0); the default language without it.</summary>
    public Func<int> Language;
    /// <summary>The global version only: DungeonRoomTable::GetCurrentSeason at the server time, null outside a season (the season rank
    /// tab's tooltip). Unset = the KMS version, which shows the common text as it is.</summary>
    public Func<Ms2.Formats.World.DungeonSeasonData> CurrentSeason;
    /// <summary>The global version only: Unk_Inventory::FindItemByTag(tag) of the bag, the found item's uid and its shown name
    /// (CItem::FUN_140527b10), null when the bag has none (the check box of the extra reward box). Unset = the KMS version, whose box has
    /// no check box.</summary>
    public Func<int, (long Uid, string Name)?> FindCoupon;
    /// <summary>pPlayer.IsVip (RefreshLimits, the VIP line).</summary>
    public Func<bool?> IsVip;
    /// <summary>AdditionalCliList::FUN_140970020(id, 0, 0, 1) on the local player's buffs (RefreshLimits :747): the player has the
    /// additional effect.</summary>
    public Func<uint, bool?> AdditionalEffectActive;
    /// <summary>MyPC::FUN_1415272b0 (mypc.cpp:1887): the player wears a weapon recommended for the job (RefreshLimits :717).</summary>
    public Func<bool?> RecommendWeaponEquipped;
    /// <summary>CGameRule::GetEventTimeLimitDungeonRanges(roomId) (RefreshLimits :727): the (start, end) seconds of the day the room may be
    /// entered, in event order (<see cref="DungeonRoomEventValues.TimeLimitRanges"/>).</summary>
    public Func<uint, IReadOnlyList<(int StartSeconds, int EndSeconds)>> TimeLimitRanges;
    /// <summary>CGameEventValueDungeonOpenPeriod::GetPeriod(tag) (RefreshLimits :761): the tag's (begin, end) CMsTime, null when no
    /// event holds it (<see cref="DungeonRoomEventValues.OpenPeriod"/>).</summary>
    public Func<string, (long Begin, long End)?> OpenPeriod;
    /// <summary>GetDungeonEnterState(roomId) of the local player (the clear state 0..18, 11 and up are limits); GetMemberClearCount of a party member.</summary>
    public Func<uint, int?> ClearState;
    public Func<long, uint, int?> MemberClearState;
    /// <summary>FUN_140d9f5d0(3) on the player's character (the solo enter of a party-only room, uidungeonroomdialog.cpp:1165, :1195):
    /// m_titles[3], the IgDun bit (FUN_140d9f600) of the titles that only OnTitlesPacket decodes (@0x140d9f200, the DebugState message
    /// 0xd9 registered at notifydebugstate.cpp:112; all three byte-matched). No server sends that message (the server fork has the opcode in
    /// its send table and no sender), so the HUD answers false.
    /// FUN_140930b40 (the enter block of the current field: a dungeon field, LiveSession.InDungeonField).</summary>
    public Func<bool?> SoloAllowed;
    public Func<bool> EnterBlocked;
    /// <summary>The achievement of limitAchieveID: CAchieveManager::IsCompleted, and its name (AchieveTexts.Name).</summary>
    public Func<int, bool?> AchieveCompleted;
    public Func<int, string> AchieveName;
    /// <summary>The trophy texts (CAchieveUIData with GetAchieveData and CAchieveManager::Find) for ShowAchieveTooltip; null offline,
    /// where no trophy book is read.</summary>
    public Func<AchieveTexts> Achieves;
    /// <summary>DungeonMissionDataTable.GetMission(id): the mission's name and top score (GameTables.DungeonMissionInfo).</summary>
    public Func<uint, (string Name, int MaxScore)?> Mission;
    /// <summary>CGameRule::FUN_14047b300(roomId, groupType) (RefreshRewardPreview :976): the custom drop boxes of the running dungeon
    /// bonus reward events (<see cref="DungeonRoomEventValues.EventBoxIds"/>); none without the hook.</summary>
    public Func<uint, int, List<uint>> EventBoxIds;
    /// <summary>The session's server speaks the global client's protocol: the preview's order and trade lines are that client's.</summary>
    public Func<bool> IsGms2;
    /// <summary>CInputKeyHandler::IsKeyDown(key, true, 0) for a client key id (RefreshRewardPreview's keys 0x2a and 0x1d, :985): whether the key is held; the panel applies the debug-only gate. None held without the hook.</summary>
    public Func<int, bool> KeyDown;
    /// <summary>CGameEventValueDungeonHelperBonus::GetBonus (RefreshFindHelper :841, (unsigned) > 0, so any bonus but 0 shows m_dungeonHelpEvent;
    /// <see cref="DungeonRoomEventValues.HelperBonus"/>).</summary>
    public Func<int> HelperBonus;
    /// <summary>The achievement dialog (UI 0x4e73, FUN_1418aa9b0(id)) and the VIP dialog (0x4f1b).</summary>
    public Action<int> OpenAchievement;
    public Action OpenVip;
}

/// <summary>
/// UIDungeonRoomInfo (client/ms2/uidungeonroomdialog.cpp:535-1827, ctor @0x1412a99a0): the panel on the movie's m_dungeonInfo that shows
/// the selected room: banner, title, description, enter buttons, party status, limits, rewards and the rank panels. Its Refresh runs in
/// the client's order. The party member frame labels ("green", "blue", "red") and the sub panels'
/// children of tabs 3 and 4 are read from the movie by their names and checked live.
/// </summary>
public sealed class DungeonRoomInfoPanel
{
    public const int SubCount = 5;
    public const int PartyMemberCount = 10;
    /// <summary>nRewardItems (:578).</summary>
    public const int RewardItemCount = 0x1c;

    readonly DungeonRoomDialogController owner;
    readonly object info;
    readonly object[] subTabs = new object[SubCount];
    readonly object[] subPanels = new object[SubCount];
    readonly object[] partyMembers = new object[PartyMemberCount];
    readonly object contents;
    /// <summary>m_rewardItems: m_rewardItem0..0x1b of sub panel 2 (ctor :578-579); a name the movie lacks stays null.</summary>
    readonly object[] rewardItems = new object[RewardItemCount];
    ItemSlotBinder slotBinder;
    readonly object scroll;
    readonly object title, desc, limitText, requireCondition, cooldownIcon, favorite, enterStatus, reset, rewardText1, rewardText2,
        addExtra, rewardIcon1, rewardIcon2, enterSolo, enterParty, partySearch, clearCount, changeExpert, findHelperStatus, helpCoinInfo,
        findHelper, findMember, helpEvent, searching, partyMembersClip, banner;
    /// <summary>m_spBannerLoader: the ASLoader the ctor adds to m_dungeonBanner (:600-601); null without the banner or the Loader class.</summary>
    readonly object bannerLoader;
    readonly RankPanel rank;
    readonly SeasonRankReward season;
    readonly LimitTextGroup limits;
    string strBanner = "";

    /// <summary>m_spRoom.</summary>
    public DungeonRoomData Room { get; private set; }
    /// <summary>GetBanner (m_strBanner): the party status tooltip text.</summary>
    public string Banner => strBanner;

    /// <summary>The packets this panel sends and the boxes it shows (as in <see cref="PartyController"/>).</summary>
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    UiHost Host => owner.Host;
    DungeonRoomHooks Hooks => owner.Hooks;
    DungeonRecordBook Records => owner.Records;
    PartyBook Party => owner.Party;
    UiModel Model => owner.Model;
    string Common(string key) => owner.CommonText(key);

    /// <summary>The constructor (@0x1412a99a0, :536-602): each child by its instance name, the click handlers and the sub panels.
    /// A missing child is noted (DR_SWF_ERROR in the client) and its feature left out.</summary>
    public DungeonRoomInfoPanel(DungeonRoomDialogController owner, object info)
    {
        this.owner = owner;
        this.info = info;
        object Need(string name, int code, object parent = null)
        {
            var c = Host.Child(name, parent ?? info);
            if (c == null) Host.RT.NoteMissing($"dungeon room panel: {name} ({code})");
            return c;
        }
        enterSolo = Need("m_enterSoloButton", 303);
        enterParty = Need("m_enterPartyButton", 304);
        partySearch = Need("m_partySearchButton", 305);
        reset = Need("m_resetButton", 306);
        addExtra = Need("m_addExtraRewardCount", 307);
        rewardIcon1 = Need("m_rewardIcon1", 308);
        rewardIcon2 = Need("m_rewardIcon2", 309);
        banner = Need("m_dungeonBanner", 310);
        scroll = Need("m_dungeonScrollInfo", 311);
        enterStatus = Need("m_enterStatusText", 312);
        findHelper = Need("m_findHelperButton", 313);
        findMember = Need("m_findMemberButton", 314);
        changeExpert = Need("m_changeExpertButton", 315);
        clearCount = Need("m_clearCount", 316);
        helpCoinInfo = Need("m_helpCoinInfo", 317);
        helpEvent = Need("m_dungeonHelpEvent", 318);
        searching = Need("m_dungeonSearching", 319);
        favorite = Need("m_favoriteMark", 320);
        title = Host.Child("m_title", info);
        findHelperStatus = Host.Child("m_findHelperStatus", info);
        rewardText1 = Host.Child("m_rewardText1", info);
        rewardText2 = Host.Child("m_rewardText2", info);
        cooldownIcon = Host.Child("m_cooldownIcon", info);
        partyMembersClip = Host.Child("m_partyMembers", info);
        contents = scroll == null ? null : Need("m_contents", 334, scroll);
        for (int i = 0; i < SubCount; i++)
        {
            subTabs[i] = Need("m_subTabButton" + i, 337, contents);
            subPanels[i] = Need("m_subPanel" + i, 340, contents);
        }
        if (subPanels[2] != null)
            for (int i = 0; i < RewardItemCount; i++) rewardItems[i] = Host.Child("m_rewardItem" + i, subPanels[2]);
        desc = subPanels[0] == null ? null : Need("m_dungeonDesc", 342, subPanels[0]);
        limitText = subPanels[1] == null ? null : Need("m_limitText", 343, subPanels[1]);
        requireCondition = subPanels[1] == null ? null : Need("m_requireCondition", 344, subPanels[1]);
        for (int i = 0; i < PartyMemberCount; i++) partyMembers[i] = partyMembersClip == null ? null : Host.Child("m_partyMember" + i, partyMembersClip);

        if (helpEvent != null) Host.SetVisible(helpEvent, false);
        foreach (var t in new[] { rewardText1, rewardText2 }) if (t != null) Host.SetTextAutoSizeShrink(t);   // SetChildTextAutoSize(..., 2): shrink, 2 is the movie id
        if (addExtra != null)
        {
            Host.Set(addExtra, "valign", "center");                                    // ASButton::SetVerticalAlign(2) @0x1422ce1f0
            Host.Invoke(addExtra, "invalidate", "data");                               // vfunc_18 @0x1422c7f40 (asuicomponent.cpp:282)
        }
        if (requireCondition != null && Host.Child("textField", requireCondition) is { } requireText)
            Host.SetTextVerticalAlign(requireText, 2);                                  // FUN_140d01340(textField, 2, 2)
        if (limitText != null && subPanels[1] != null) limits = new LimitTextGroup(Host, subPanels[1], limitText);
        rank = new RankPanel(this, subPanels.Length > 3 ? subPanels[3] : null);
        season = new SeasonRankReward(this, subPanels.Length > 4 ? subPanels[4] : null);

        for (int i = 0; i < SubCount; i++)
        {
            int tab = i;
            if (subTabs[i] != null) Click(subTabs[i], () => OnSubTab(tab));
        }
        Host.SetTooltipOffset(subTabs[3], 300, 0);   // :588 m_subTabButtons[3]->SetTooltipOffset(300, 0)
        Click(enterSolo, OnEnterSolo);
        Click(enterParty, OnEnterParty);
        Click(partySearch, OnPartySearch);
        Click(addExtra, OnAddExtraRewardCount);
        Click(changeExpert, OnChangeExpert);
        if (findHelper != null) Host.Set(findHelper, "label", Common("s_dungeonRoom_find_helper_button"));
        Click(findHelper, OnFindHelper);
        Click(findMember, OnFindMember);
        Click(requireCondition, OnRequireCondition);
        Click(reset, OnReset);
        Click(favorite, OnFavoriteMark);
        if (banner != null && Host.RT.GetClass("flash.display.Loader") is { } loaderClass)
        {
            object loader = null;
            Host.RT.Guard("create the dungeon banner loader", () => loader = Host.RT.Construct(loaderClass, Array.Empty<object>()));
            if (loader != null) Host.Invoke(banner, "addChild", loader);
            bannerLoader = loader;
        }
    }

    internal UiHost UiHost => Host;
    internal string Text(string key) => Common(key);
    internal DungeonRoomDialogController Owner => owner;
    /// <summary>m_spLimitTextGroup: the labels under the limit text.</summary>
    internal LimitTextGroup Limits => limits;

    void Click(object target, Action handler)
    {
        if (target == null) return;
        Func<object[], object> f = _ => { Host.RT.Guard("dungeon room panel click", handler); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    // ---- the text helpers (the client's SetText family) ----

    /// <summary>The text field of a clip: the object itself when it is a text field, else its "textField" child.</summary>
    object Field(object o) => o == null ? null : Host.Has(o, "htmlText") ? o : Host.Child("textField", o);
    void SetText(object o, string text) { if (Field(o) is { } f) Host.Set(f, "text", text); }
    void SetHtml(object o, string text) { if (Field(o) is { } f) Host.Set(f, "htmlText", text); }
    void Show(object o, bool visible) { if (o != null) Host.SetVisible(o, visible); }
    void SetPos(object o, double x, double y) { if (o == null) return; Host.Set(o, "x", x); Host.Set(o, "y", y); }
    double Num(object o, string member) => o == null ? 0 : Rt.ToNumber(Host.Get(o, member));
    /// <summary>FUN_14183e930: the text wrapped in a font colour.</summary>
    internal static string Colored(string text, int color) => $"<FONT color='#{color:x}'>{text}</FONT>";
    internal string F(string key, params object[] args) => ClientFormat.Format(Common(key), args);
    string Block(int id, params object[] args) => ClientFormat.Format(Model.Tables.Common(id) ?? "", args);
    long Now => Records.ServerTime();
    bool InParty => Party != null && Party.IsInParty;
    long Self => Hooks.SelfCharacterId?.Invoke() ?? Records.CharacterId();
    bool IsLeader => Party != null && Party.IsLeader(Self);
    bool Searching(DungeonRoomData room) => Party != null && Party.IsMatchSearching(QuestCommon.ClubBuffTypeOf(room.GroupType));
    internal bool FeatureOn(int id) => Model.IsFeatureEnabled(id);

    // ---- room and refresh ----

    /// <summary>SetRoom: m_spRoom.</summary>
    public void SetRoom(DungeonRoomData room) => Room = room;

    /// <summary>
    /// Refresh (@0x1412adb40, :627): the banner (:629, <see cref="LoadBanner"/>), the title, the description (string table 0x15), the cooldown icon, the favourite mark, then
    /// the sub tabs, limits, helper, enter buttons, rewards, reward preview, mission rank, reset button, helper layout, the season
    /// reward panel and the sub panel layout.
    /// </summary>
    public void Refresh()
    {
        if (Room == null || Host?.Entity == null) return;
        var room = Room;
        LoadBanner(room.DungeonBanner);
        SetText(title, owner.GetRoomListText(room, false));
        if (desc != null)
        {
            // :631: m_dungeonDesc->SetTextHTMLW(CStringTable::FUN_141811980(0x15, room id)), then the height from the text
            SetHtml(desc, Model.Tables.StringTableText(0x15, room.Id));
            Host.Set(desc, "height", Num(Field(desc), "textHeight") + 0x14);
        }
        Show(cooldownIcon, IsCooldown());
        if (favorite != null) Host.Set(favorite, "selected", Records.IsSeasonRoom(room.Id));
        RefreshSubTabVisibility();
        RefreshLimits();
        RefreshFindHelper();
        RefreshEnterButtons();
        RefreshReward();
        RefreshRewardPreview();
        RefreshMissionRank();
        RefreshResetButton();
        RefreshHelper();
        season.Refresh(room);
        LayoutSubPanels();
    }

    /// <summary>FUN_140d011c0 (@0x140d011c0, gfxutilwrappers.cpp:515) on the banner loader: unloadAndStop(true), then a load of
    /// GetIconUrl(name) ("img://icon:" + name, asurlrequest.cpp:37).</summary>
    void LoadBanner(string name)
    {
        if (bannerLoader == null) return;
        Host.Invoke(bannerLoader, "unloadAndStop", true);
        if (Host.RT.GetClass("flash.net.URLRequest") is not { } req) return;
        object r = null;
        Host.RT.Guard("create the dungeon banner url", () => r = Host.RT.Construct(req, new object[] { "img://icon:" + (name ?? "") }));
        if (r != null) Host.Invoke(bannerLoader, "load", r);
    }

    /// <summary>IsCooldown (:1798): the room limits entering (LimitType 2) and the record of its reward room cannot enter.</summary>
    public bool IsCooldown() => Room != null && Room.LimitType == 2 && !Records.CanEnter(Room.RewardRoomId);

    /// <summary>RefreshSubTabVisibility (@0x1412adfc0): tab 3 (mission rank) needs feature 0x71 and missions, tab 4 (season rank) a season rank reward id.</summary>
    void RefreshSubTabVisibility()
    {
        if (Room == null) return;
        Show(subTabs[3], FeatureOn(0x71) && Room.HasMissions);
        Show(subPanels[3], FeatureOn(0x71) && Room.HasMissions);
        bool seasonRank = Room.SeasonRankRewardId != 0;
        Show(subTabs[4], seasonRank);
        Show(subPanels[4], seasonRank);
        if (seasonRank) Host.SetTooltipText(subTabs[4], SeasonRankTooltip());   // :671
    }

    /// <summary>The season rank tab's tooltip: the common text; the global version (GMS2 uidungeonroomdialog.cpp:697-703) puts the
    /// week day the current season is counted on into it, and has no text outside a season.</summary>
    string SeasonRankTooltip()
    {
        string text = Common("s_dungeonRoom_seasonRankBar_tooltip");
        if (Hooks.CurrentSeason == null) return text;
        return Hooks.CurrentSeason() is { } season ? ClientFormat.Format(text ?? "", DayOfWeekName(season.DayOfWeeks)) : "";
    }

    // ---- limits ----

    /// <summary>
    /// RefreshLimits (@0x1412ae2b0, :678): the HTML lines of the room's limits, a line coloured white when the player meets it and red
    /// when not, into m_limitText; the additional effects as labels of the LimitTextGroup below it; the open period lines; then
    /// m_requireCondition below them (the achievement, else VIP). A line whose hook is null (the weapon, time ranges, effect, open period,
    /// achievement and VIP checks) is left out.
    /// </summary>
    void RefreshLimits()
    {
        var room = Room;
        var me = owner.LocalPlayer();
        if (room == null || me == null || limitText == null) return;
        var sb = new StringBuilder();
        void Line(string text, int? color = null) => sb.Append(color is { } c ? Colored(text, c) : text).Append('\n');
        const int Met = 0xffffff, NotMet = 0xff0000;
        if (room.LimitPlayerLevel > 0) Line(F("s_dungeonRoom_limit_Level", (int) room.LimitPlayerLevel), me.Value.Level >= room.LimitPlayerLevel ? Met : NotMet);
        if (room.GearScore > 0) Line(F("s_dungeonRoom_limit_GearScore", (int) room.GearScore), me.Value.GearScore >= room.GearScore ? Met : NotMet);
        if (room.LimitDayOfWeeks != 0)
            Line(F("s_dungeonRoom_limit_DayOfWeeks", DayOfWeekList(room.LimitDayOfWeeks)));
        if (room.MinUserCount > 0)
        {
            // :700-705: CPartyManager::GetMemberCount, the count of the party's member list (partymanager.cpp:605), 0 out of a party
            int members = Party != null && Party.IsInParty ? Party.Members.Count : 0;
            Line(F("s_dungeonRoom_limit_minUserCount", (int) room.MinUserCount), members >= room.MinUserCount ? Met : NotMet);
        }
        foreach (var id in room.LimitClearDungeon)
            Line(F("s_dungeonRoom_limit_clearDungeon", Model.Tables.FieldEnteranceName((int) id) ?? ""), Records.HasProgress(id) ? Met : NotMet);
        if (room.LimitRecommendWeapon && Hooks.RecommendWeaponEquipped?.Invoke() is { } weapon)
            Line(F(weapon ? "s_dungeonRoom_limit_recommendJobs_weapon_equip" : "s_dungeonRoom_limit_recommendJobs_weapon"), weapon ? Met : NotMet);
        if (room.IsLimitTime && Hooks.TimeLimitRanges?.Invoke(room.Id) is { } ranges)
        {
            if (ranges.Count == 0) Line(F("s_dungeonRoom_limit_cannot_enter"), NotMet);
            else
            {
                var rt = new StringBuilder();
                // :733-737: "{0:02d}:{1:02d}~{2:02d}:{3:02d} " of each range's Unk_DayTime hour (s / 3600) and minute (s % 3600 / 60, timeutil.cpp:251-253)
                foreach (var r in ranges)
                    rt.Append($"{r.StartSeconds / 3600:00}:{r.StartSeconds % 3600 / 60:00}~{r.EndSeconds / 3600:00}:{r.EndSeconds % 3600 / 60:00} ");
                Line(F("s_dungeonRoom_limit_time", rt.ToString()));
            }
        }
        Host.Set(Field(limitText), "htmlText", sb.ToString());
        double y = Num(limitText, "y");
        double nY = Num(Field(limitText), "textHeight") + y + 5;
        Host.Set(limitText, "height", nY);
        limits.Clear();
        limits.SetPosition(Num(limitText, "x"), nY);
        foreach (var id in room.LimitAdditionalEffects)
        {
            // :747-749: the name is FUN_141812290(id, 1, "name") (the level 1 additional description), the tooltip string table 0x4c;
            // the text is coloured once here and again by AddText
            if (Hooks.AdditionalEffectActive?.Invoke(id) is not { } active) continue;
            int color = active ? Met : NotMet;
            string name = Model.Tables.AdditionalDescription(id, 1, "name") ?? "";
            limits.AddText(Colored(F("s_dungeonRoom_limit_additionalEffect", name), color), color, Model.Tables.StringTableText(0x4c, id) ?? "");
        }
        if (room.OpenPeriodDateLocal != 0 && Now < room.OpenPeriodDateLocal)
            limits.AddText(F("s_dungeonRoom_limit_open_period_upcoming", YearMonthDayHour(room.OpenPeriodDateLocal)), NotMet, "");
        else if (!string.IsNullOrEmpty(room.OpenPeriodTag) && Hooks.OpenPeriod != null)
        {
            // :761-768: GetPeriod found → the begin and end dates (FUN_14083bab0 with "/") in white, else the closed text in red
            if (Hooks.OpenPeriod(room.OpenPeriodTag) is { } period)
                limits.AddText(F("s_dungeonRoom_limit_open_period", DateText(period.Begin), DateText(period.End)), Met, "");
            else limits.AddText(Common("s_dungeonRoom_limit_open_period_closed"), NotMet, "");
        }
        nY = limits.Bottom;
        if (requireCondition == null) return;
        Show(requireCondition, false);
        SetPos(requireCondition, Num(requireCondition, "x"), 0);
        if (room.LimitAchieveId != 0)
        {
            Show(requireCondition, true);
            SetPos(requireCondition, Num(requireCondition, "x"), nY + 10);
            SetText(requireCondition, Hooks.AchieveName?.Invoke(room.LimitAchieveId) ?? "");
            bool? done = Hooks.AchieveCompleted?.Invoke(room.LimitAchieveId);
            if (done != null) SetColor(requireCondition, done.Value ? Met : NotMet);
            Frame(Host.Child("icon", requireCondition), "achieve");
        }
        else if (room.LimitVip)
        {
            Show(requireCondition, true);
            SetPos(requireCondition, Num(requireCondition, "x"), nY + 10);
            SetText(requireCondition, Common("s_dungeonRoom_limit_VIP"));
            bool? vip = Hooks.IsVip?.Invoke();
            if (vip != null) SetColor(requireCondition, vip.Value ? Met : NotMet);
            Frame(Host.Child("icon", requireCondition), "VIP");
        }
    }

    /// <summary>FormatDayOfWeekList (@0x140b8f550, clientdatetimehelpers.cpp:195): the names of the set days 1..7 joined with ", ".</summary>
    internal string DayOfWeekList(byte days)
    {
        if (days == 0) return "";
        var sb = new StringBuilder();
        for (int i = 1; i < 8; i++)
        {
            if ((days & (1 << i)) == 0) continue;
            if (sb.Length != 0) sb.Append(", ");
            sb.Append(DayOfWeekName(i));
        }
        return sb.ToString();
    }

    /// <summary>GetDayOfWeekName (@0x140b8f230, clientdatetimehelpers.cpp:169): common strings 0x55c..0x562 for days 1 (Sunday) .. 7, else "".</summary>
    internal string DayOfWeekName(int day) => day is >= 1 and <= 7 ? Model.Tables.Common(0x55c + day - 1) ?? "" : "";

    /// <summary>FormatYearMonthDayHour (@0x140b8e850, clientdatetimehelpers.cpp:61): s_common_year_month_day_hour of the local time.</summary>
    internal string YearMonthDayHour(long time)
    {
        var t = MsTime.LocalTm(time);
        return ClientFormat.Format(Model.Tables.Common("s_common_year_month_day_hour") ?? "", t.Year, t.Month, t.Day, t.Hour);
    }

    /// <summary>FUN_14083bab0 (@0x14083bab0) with "/": <see cref="HomeSaveSlotDialogController.DateText"/> of the local time.</summary>
    internal string DateText(long time) =>
        HomeSaveSlotDialogController.DateText(MsTime.LocalTm(time), Hooks.Language?.Invoke() ?? NumberText.DefaultLanguage, "/");

    void SetColor(object clip, int color) { if (Field(clip) is { } f) Host.Set(f, "textColor", color); }
    void Frame(object clip, string frame) { if (clip != null) Host.Invoke(clip, "gotoAndStop", frame); }

    // ---- helper / find helper ----

    /// <summary>
    /// RefreshFindHelper (@0x1412b0110, :799): hides the helper widgets, shows the clear count of a single-round room, then, with
    /// feature 0x93: the find helper button and status for a beginner, the change-to-expert button, the helper coin info, and the find
    /// member button of the helper room (1004) with the helper reward count, both only when the helper reward is claimable (:838-860); m_dungeonHelpEvent shows while <see cref="DungeonRoomHooks.HelperBonus"/> is not 0 (:841, an unsigned test).
    /// <para>In a room of the global data (GMS2 @0x1409f8480) the find helper button has no tooltip, the change-to-expert button is there only
    /// with dungeonHelperManualChange, and the find member button (with the look for room 1004) only with isUseFindMember.</para>
    /// </summary>
    void RefreshFindHelper()
    {
        var room = Room;
        if (room == null || owner.LocalPlayer() == null) return;
        foreach (var o in new[] { findHelper, findMember, helpEvent, helpCoinInfo, changeExpert }) Show(o, false);
        SetHtml(findHelperStatus, "");
        int clears = Records.GetRoomValue5c(room.Id);
        if (room.IsSingleRound) { Show(clearCount, true); SetHtml(clearCount, F("s_dungeonRoom_clear_count", clears)); }
        else Show(clearCount, false);
        if (!FeatureOn(0x93)) return;
        bool canClaim = Records.CanClaimHelperReward(room.Id);
        int need = room.DungeonHelperRequireClearCount;
        if (need == 0) SetHtml(findHelperStatus, F("s_dungeonRoom_findHelper_dont_use"));
        else if (!canClaim)
        {
            Show(findHelper, true);
            // :832; the global client sets none, and the movie's own text there is a key that no string table has: shown empty, not as the key
            Host.SetTooltipText(findHelper, room.IsGlobal ? "" : F("s_dungeonRoom_findHelper_button_tooltip", need));
            SetHtml(findHelperStatus, F("s_dungeonRoom_findHelper_status_beginner"));
            Show(changeExpert, clears >= need && (!room.IsGlobal || room.DungeonHelperManualChange));
        }
        else
        {
            Show(helpCoinInfo, true);
            Show(helpEvent, Hooks.HelperBonus?.Invoke() is int bonus && bonus != 0);   // (unsigned)GetBonus() > 0: any bonus but 0
            // the find member button and the helper reward count belong to the claimable branch only (:843-860)
            if (!room.IsGlobal || room.IsUseFindMember)
            {
                var helperRoom = owner.Table.GetRoom1004();
                if (helperRoom == null) return;
                Show(findMember, true);
                Host.SetTooltipText(findMember, F("s_dungeonRoom_findMember_button_tooltip", (int) helperRoom.RewardCount));   // :848
            }
            var rewardCount = Host.Child("rewardCount", helpCoinInfo);
            SetHtml(rewardCount, F("s_dungeonRoom_helper_reward_count", WeeklyRewardCountText(0x3eb)));
            var icon = Host.Child("m_dungeonHelperIcon", helpCoinInfo);
            if (icon != null && rewardCount != null) SetPos(icon, (int) (Num(rewardCount, "x") + Num(Field(rewardCount), "textWidth") + 10), 0);
        }
    }

    // ---- enter buttons ----

    /// <summary>RefreshEnterButtons (@0x1412b3120): the party or the solo status.</summary>
    internal void RefreshEnterButtons()
    {
        if (Room == null) return;
        if (InParty) RefreshPartyStatus(); else RefreshSoloStatus();
    }

    /// <summary>GetCountColor (:1737): the frame label of a clear state.</summary>
    internal static string CountColor(int state) => state switch { 0 => "green", 1 => "blue", _ => "red" };

    /// <summary>
    /// GetPartyStatusTooltip (:1752): the state's text in " ({0})" (red from state 10 on) and the line s_dungeonRoom_party_status_tooltip with the
    /// member's name.
    /// </summary>
    internal string PartyStatusTooltip(int state, string name)
    {
        string text = state switch
        {
            0 => Common("s_dungeonRoom_beginner"), 1 => Common("s_dungeonRoom_expert"),
            11 => Block(0x9aa), 12 => Block(0x9ab), 13 => Block(0x9ac),
            14 => Common("s_field_enteracne_party_status_vip"), 15 => Common("s_field_enteracne_party_status_gearScore"),
            16 => Common("s_field_enteracne_party_status_clearDungeon"), 17 => Common("s_field_enteracne_party_status_additionalEffect"),
            18 => Common("s_dungeon_enter_limit_status_recommend_weapon"),
            _ => "",
        };
        if (text.Length > 0) text = Colored(ClientFormat.Format(" ({0})", text), state >= 10 ? 0xff0000 : 0xffffff);
        return F("s_dungeonRoom_party_status_tooltip", name, text);
    }

    void SetMember(int i, int? state, string name)
    {
        if (i >= PartyMemberCount || partyMembers[i] is not { } m) return;
        if (state is not { } s) { Show(m, false); return; }
        Show(m, true);
        Frame(m, CountColor(s));
        strBanner += PartyStatusTooltip(s, Model.ShownName(name));
    }

    /// <summary>RefreshSoloStatus (@0x1412b3180): status text 0x9af, the first member icon with the player's state, the rest hidden.</summary>
    void RefreshSoloStatus()
    {
        if (owner.LocalPlayer() == null || partyMembersClip == null) return;
        SetText(enterStatus, Block(0x9af));
        strBanner = "";
        for (int i = 1; i < PartyMemberCount; i++) Show(partyMembers[i], false);
        SetMember(0, Hooks.ClearState?.Invoke(Room.Id), Hooks.LocalName?.Invoke() ?? "");
    }

    /// <summary>RefreshPartyStatus (@0x1412b3430): status text 0x9b0, each party member's icon and banner line; a slot without a member hidden.</summary>
    void RefreshPartyStatus()
    {
        strBanner = "";
        SetText(enterStatus, Block(0x9b0));
        for (int i = 0; i < PartyMemberCount; i++)
        {
            if (i >= Party.Members.Count) { Show(partyMembers[i], false); continue; }
            var m = Party.Members[i];
            SetMember(i, Hooks.MemberClearState?.Invoke(m.User.CharacterId, Room.Id), m.User.Name);
        }
    }

    /// <summary>RefreshResetButton (@0x1412b3720): shown for the leader of a party in a matchmade run of this room (more than one user).</summary>
    void RefreshResetButton()
    {
        if (Room == null) return;
        Show(reset, false);
        if (Hooks.EnterBlocked?.Invoke() == true) return;
        Show(reset, InParty && Room.MaxUserCount > 1 && Party.Matchmaking && Party.DungeonId == (int) Room.Id && IsLeader);
    }

    /// <summary>RefreshHelper (@0x1412b3850): the button enabling, the layout and the searching indicator.</summary>
    void RefreshHelper()
    {
        RefreshEnterEnabled();
        LayoutEnterButtons();
        RefreshSearchingIndicator();
    }

    /// <summary>FUN_1412b3890: solo enabled when the room needs no party (or the player may solo); party enabled for the leader, or "already entered" in a matchmade run.</summary>
    void RefreshEnterEnabled()
    {
        var room = Room;
        Host.Set(enterSolo, "enabled", false);
        Host.Set(enterParty, "enabled", false);
        if (room == null || Hooks.EnterBlocked?.Invoke() == true) return;
        if (room.MinUserCount == 0 || Hooks.SoloAllowed?.Invoke() == true) Host.Set(enterSolo, "enabled", true);
        if (!InParty || room.MaxUserCount <= 1) return;
        if (Party.Matchmaking && Party.DungeonId == (int) room.Id)
        {
            Host.Set(enterParty, "enabled", true);
            Host.Set(enterParty, "label", Common("s_dungeonRoom_enterButton_already_enter"));
        }
        else if (IsLeader)
        {
            Host.Set(enterParty, "enabled", true);
            Host.Set(enterParty, "label", Common("s_dungeonRoom_enterButton_party_enter"));
        }
    }

    /// <summary>LayoutEnterButtons (@0x1412b3b40): the visible buttons spread over the left (8), centre (0x7e) and right (0xfc) places.</summary>
    void LayoutEnterButtons()
    {
        var room = Room;
        if (room == null) return;
        var list = new List<object>();
        bool solo = !room.IsPartyOnly && room.MinUserCount == 0 || Hooks.SoloAllowed?.Invoke() == true;
        Show(enterSolo, solo);
        if (solo) list.Add(enterSolo);
        Show(partySearch, room.IsUseRandomMatch);
        if (room.IsUseRandomMatch) { RefreshPartySearchButton(); list.Add(partySearch); }
        list.Add(enterParty);
        double y = Num(enterSolo, "y");
        int[] xs = list.Count switch { 1 => new[] { 0x7e }, 2 => new[] { 8, 0xfc }, _ => new[] { 8, 0x7e, 0xfc } };
        for (int i = 0; i < list.Count && i < xs.Length; i++) SetPos(list[i], xs[i], y);
    }

    /// <summary>RefreshPartySearchButton (@0x1412b3e90): selected with the cancel label while the room's group is being searched.</summary>
    public void RefreshPartySearchButton()
    {
        if (partySearch == null || Room == null || Host.Get(partySearch, "visible") is false) return;
        bool on = Searching(Room);
        Host.Set(partySearch, "selected", on);
        Host.Set(partySearch, "label", on ? "$s_dungeonSearch_cancel_button" : "$s_dungeonSearch_find_button");
    }

    /// <summary>RefreshSearchingIndicator (@0x1412b3fe0): the "searching" indicator while a random match for the room's group is running.</summary>
    public void RefreshSearchingIndicator()
    {
        if (searching == null || Room == null) return;
        if (!Room.IsUseRandomMatch) { Show(searching, false); return; }
        bool on = Searching(Room);
        if (on) LayoutSearching();
        Show(searching, on);
    }

    /// <summary>LayoutSearching (:1621): the icon left of the centred text.</summary>
    void LayoutSearching()
    {
        var area = Host.Child("textArea", searching);
        var text = Host.Child("textField", Host.Child("m_text", area));
        var icon = Host.Child("searchIcon", searching);
        if (icon == null || area == null) return;
        SetPos(icon, (int) (Num(area, "width") / 2 - (int) (Num(text, "textWidth") / 2)) - 0x30, 8);
    }

    // ---- rewards ----

    /// <summary>GetWeeklyRewardCountText (@0x140e14d70): <see cref="DungeonRecordBook.WeeklyRewardCountText"/> with the s_dungeonRoom_event_reward_count text.</summary>
    internal string WeeklyRewardCountText(uint id) => Records.WeeklyRewardCountText(id, Common("s_dungeonRoom_event_reward_count"));

    /// <summary>GetDailyRewardCountText (@0x140e14fd0): "{clears today} / {SubRewardCount}", "" without a record or room.</summary>
    internal string DailyRewardCountText(uint id)
    {
        var r = Records.Peek(id);
        var room = owner.Table.GetRoom(id);
        if (r == null || room == null) return "";
        return $"{DungeonRecordBook.ClearCount(r, Now)} / {room.SubRewardCount}";
    }

    /// <summary>GetRewardCooldownTooltip (@0x140e15130): the daily or weekly reset text of the room.</summary>
    internal string RewardCooldownTooltip(uint roomId)
    {
        var room = owner.Table.GetRoom(roomId);
        if (room == null) return "";
        if (room.CooldownType == 2) return Block(0x9b1);
        if (room.CooldownType == 1) return Block(0x9b2, DayOfWeekName(room.CooldownValue));
        return "";
    }

    /// <summary>RefreshReward (@0x1412b0d30, uidungeonroomdialog.cpp:866): the round group's or the normal reward.</summary>
    public void RefreshReward()
    {
        if (Room == null) return;
        if (Room.HasRoundGroup) RefreshRoundReward(); else RefreshNormalReward();
    }

    string UnionInfo(DungeonRoomData room, DungeonRoomData rewardRoom) =>
        room.UnionRewardId != 0 ? F("s_dungeonRoom_unionRewardInfo", Model.Tables.FieldEnteranceName((int) rewardRoom.Id) ?? "") : "";

    string Period(DungeonRoomData rewardRoom) => Common(rewardRoom.CooldownType == 2 ? "s_dungeonRoom_reward_daily" : "s_dungeonRoom_reward_weekly")
        + (rewardRoom.IsAccountReward ? Common("s_dungeonRoom_reward_account") : "");

    /// <summary>
    /// RefreshNormalReward (@0x1412b0da0): the daily and weekly reward counts of the reward room (two rows with a sub reward count), the
    /// icon tooltips with the union reward info, and the extra reward ticket button.
    /// </summary>
    void RefreshNormalReward()
    {
        var room = Room;
        var rr = owner.Table.GetRoom(room.RewardRoomId);
        if (rr == null) return;
        if (rr.SubRewardCount > 0)
        {
            SetText(rewardText1, ClientFormat.Format("{0} {1}", Common("s_dungeonRoom_reward_daily") + (rr.IsAccountReward ? Common("s_dungeonRoom_reward_account") : ""), DailyRewardCountText(rr.Id)));
            Host.SetTooltipText(rewardIcon1, Block(0x9b1) + UnionInfo(room, rr));   // :894
            SetText(rewardText2, ClientFormat.Format("{0} {1}", Common("s_dungeonRoom_reward_weekly") + (rr.IsAccountReward ? Common("s_dungeonRoom_reward_account") : ""), WeeklyRewardCountText(rr.Id)));
            Show(rewardIcon2, true);
            Host.SetTooltipText(rewardIcon2, RewardCooldownTooltip(rr.Id) + UnionInfo(room, rr));   // :904
        }
        else
        {
            SetText(rewardText1, ClientFormat.Format("{0} {1}", Period(rr), WeeklyRewardCountText(rr.Id)));
            SetText(rewardText2, "");
            Host.SetTooltipText(rewardIcon1, RewardCooldownTooltip(rr.Id) + UnionInfo(room, rr));   // :917
            Show(rewardIcon2, false);
        }
        if (rr.HasExtraRewardTicket)
        {
            Show(addExtra, true);
            int max = owner.Table.CouponMaxExtraCount(rr);
            Host.Set(addExtra, "label", max == 0 ? "$s_dungeon_room_addExtraRewardCount" : F("s_dungeonRoom_addExtraRewardCount", Records.GetRoomBonusCount(rr.Id), max));
        }
        else Show(addExtra, false);
    }

    /// <summary>RefreshRoundReward (@0x1412b1d50): the round clear count of the reward room's record.</summary>
    void RefreshRoundReward()
    {
        var room = Room;
        var rr = owner.Table.GetRoom(room.RewardRoomId);
        if (rr == null) return;
        var r = Records.Peek(rr.Id);
        if (r == null) return;
        SetText(rewardText1, F("s_dungeonRoom_reward_round", Records.BonusRewardCountNow(r), Records.MaxCount(r)));
        SetText(rewardText2, "");
        Host.SetTooltipText(rewardIcon1, RewardCooldownTooltip(rr.Id) + UnionInfo(room, rr));   // :959
        Show(rewardIcon2, false);
        Show(addExtra, false);
    }

    /// <summary>The tooltip of a reward preview slot (the binder's ItemInfoSlot, through NotifyDragSlot::GetSlotTooltip); null for another name.</summary>
    public IDictionary<string, object> SlotTooltip(string name) => slotBinder?.SlotTooltip(name);

    /// <summary>
    /// UIDungeonRoomInfo::RefreshRewardPreview (@0x1412b2250, uidungeonroomdialog.cpp:966-1054): clears the binder; with a local player
    /// and a room, takes the room's preview row (RewardPreview_dungeon.xml, <see cref="RewardPreviewTable.GetDungeon"/>) filtered by the
    /// player's job group and level (GetValidVector), or, with no row, the unique items of each of the room's reward drop boxes
    /// (<see cref="IndividualDropTable.GetUniqueBoxItems"/>, job group and gender 2 = any); sorts them with RewardPreviewItem::Compare
    /// (<see cref="RewardPreviewItem.Less"/>) and fills the 0x1c slots: none leaves "" in the slot, an item that cannot be made leaves the
    /// slot as it was, else the New or Event tag's badge, the slot shown and its binder name set. The event boxes come first
    /// (CGameRule::FUN_14047b300 with the room id and group type, <see cref="DungeonRoomHooks.EventBoxIds"/>): the unique items of each,
    /// tagged Event, before the preview row or the room's boxes.
    /// The box path counts job group 1 as 10 (:974) and also lists the items of each round of the room's round group
    /// (RewardContentsTable::GetReward at the room's dungeon level, each item kept by its percent roll, as the client rolls it on every open).
    /// With the keys 0x2a and 0x1d both held (<see cref="DungeonRoomHooks.KeyDown"/>) the preview row is dropped and the box path is taken
    /// (:984-987). Each key is read with CInputKeyHandler::IsKeyDown(key, true, 0), whose bDebugOnly flag answers false while the debug mode
    /// is off (unit_14116d540_inputkeyhandler.cpp:180, <see cref="InputKeyHandler.IsKeyDown"/>), so a normal player never takes the box path. A tradable entry's item has its trade count set to 0
    /// (SetTransferCount(0), :1040; <see cref="Item.MadeTransferCount"/>), so its tooltip shows the made item's trade lines with no count left.
    /// The global client (@0x1409f99b0) sorts nothing (the event boxes' items, then the row's) and sets no trade count; it lists nothing
    /// for a room without a preview row, where the drop boxes are still listed here.
    /// </summary>
    void RefreshRewardPreview()
    {
        slotBinder ??= new ItemSlotBinder(Model, "DungeonRoomDialog") { IconType = 0x403 };   // ctor :537-539
        slotBinder.Clear();
        if (owner.LocalPlayer() is not { } me || Room == null) return;
        var tables = Model.Tables;
        bool boxes = Hooks.KeyDown is { } down && InputKeyHandler.IsKeyDown(down(0x2a), true) && InputKeyHandler.IsKeyDown(down(0x1d), true);   // :984-987 spPreview.AssignRaw(NULL)
        bool gms2 = Hooks.IsGms2?.Invoke() == true;
        var items = PreviewItems(tables, Room, owner.LocalJobGroup(), me.Level, Hooks.EventBoxIds?.Invoke(Room.Id, Room.GroupType), boxes, sorted: !gms2);
        for (int i = 0; i < rewardItems.Length; i++)
        {
            var slot = rewardItems[i];
            if (slot == null) continue;
            if (i >= items.Count) { Host.Invoke(slot, "setData", ""); continue; }
            var item = Item.Create(tables.Items, items[i].ItemId, items[i].Rank);
            if (item == null) continue;                         // FUN_14052b130 gave none: the slot stays as it was
            if (items[i].Tradable && !gms2) item.MadeTransferCount = 0;  // :1040 SetTransferCount(0)
            if (items[i].Tag == RewardPreviewItemTag.New) item.IsNew = true;
            else if (items[i].Tag == RewardPreviewItemTag.Event) item.IsEvent = true;
            Host.SetVisible(slot, true);
            Host.Invoke(slot, "setData", slotBinder.BindItem(item));
        }
    }

    /// <summary>
    /// The items RefreshRewardPreview lists for a room, sorted (:966-1054, see <see cref="RefreshRewardPreview"/>): the room's preview row
    /// filtered by <paramref name="job"/> and <paramref name="level"/>, else the unique items of each of its reward drop boxes, after the
    /// unique items of each of <paramref name="eventBoxIds"/> (the running events' custom boxes), which carry the Event tag. The drop
    /// context's job is the job group, 10 for group 1 (:967-969), in both box paths.
    /// </summary>
    public static List<RewardPreviewItem> PreviewItems(GameTables tables, DungeonRoomData room, int job, int level, IReadOnlyList<uint> eventBoxIds = null, bool boxesOnly = false, bool sorted = true)
    {
        var items = new List<RewardPreviewItem>();
        int dropJob = job == 1 ? 10 : job;
        var drops = new List<ItemDropEntry>();
        if (eventBoxIds != null)
            foreach (var box in eventBoxIds)
            {
                drops.Clear();
                if (tables.IndividualDrops.GetUniqueBoxItems(tables.Items, (int) box, dropJob, 2, drops))
                    foreach (var d in drops)
                    {
                        var item = RewardPreviewItem.Of(d);
                        item.Tag = RewardPreviewItemTag.Event;
                        items.Add(item);
                    }
            }
        if (!boxesOnly && tables.RewardPreviews.GetDungeon((int) room.Id) is { } preview)
        {
            foreach (var i in preview) if (i.IsValid(job, level)) items.Add(i);
        }
        else
        {
            foreach (var box in room.RewardDropBoxIds)
            {
                drops.Clear();
                if (tables.IndividualDrops.GetUniqueBoxItems(tables.Items, (int) box, dropJob, 2, drops))
                    foreach (var d in drops) items.Add(RewardPreviewItem.Of(d));
            }
            if (room.RoundGroup != null)      // :1000-1010: GetReward per round at the room's dungeon level; each rolled item is listed
            {
                var rewards = new Ms2.Quest.QuestRewards.RewardResult();
                foreach (var round in room.RoundGroup.Rounds)
                    tables.RewardContents.GetReward(round.RewardId, room.DungeonLevel, rewards);
                foreach (var r in rewards.Items) items.Add(new RewardPreviewItem { ItemId = (int) r.ItemId, Rank = r.Rank });
            }
        }
        if (sorted) SortPreview(tables.Items, items);
        return items;
    }

    /// <summary>The sort of :1020 (std::sort over RewardPreviewItem::Compare); an insertion sort, as the compare is false for an item without data.</summary>
    static void SortPreview(ItemDataTable table, List<RewardPreviewItem> items)
    {
        for (int i = 1; i < items.Count; i++)
        {
            var x = items[i];
            int j = i - 1;
            while (j >= 0 && RewardPreviewItem.Less(table, x, items[j])) { items[j + 1] = items[j]; j--; }
            items[j + 1] = x;
        }
    }

    // ---- mission rank ----

    /// <summary>FUN_1412b9ec0: the rank's name key, s_dungeon_rank_reward_c..sp for 1..5.</summary>
    internal string RankName(int rank) => Common(rank switch
    {
        1 => "s_dungeon_rank_reward_c", 2 => "s_dungeon_rank_reward_b", 3 => "s_dungeon_rank_reward_a", 4 => "s_dungeon_rank_reward_s",
        5 => "s_dungeon_rank_reward_sp", _ => "s_dungeon_rank_reward_unknown",
    });

    /// <summary>RefreshMissionRank (@0x1412b2e70): tab 3's tooltip (the rank names with their scores) and the rank panel.</summary>
    void RefreshMissionRank()
    {
        var room = Room;
        if (room == null || !room.HasMissions) return;
        // the tab's tooltip is set only for a room with a rank requirement (:1060); without one the tab keeps the text it had
        var req = owner.Table.GetRankRequire(room);
        if (req != null)
        {
            var sb = new StringBuilder(Common("s_dungeonRoom_missionBar_tooltip"));
            for (int i = 0; i < req.Count; i++)
                sb.Append(F("s_dungeonRoom_missionBar_tooltip_item", RankName(i + 1), (int) req.GetScore(i)));
            Host.SetTooltipText(subTabs[3], sb.ToString());   // :1071
        }
        rank.Refresh(room);
    }

    // ---- layout, tabs ----

    /// <summary>OnSubTab (@0x1412b4b40, :1389): the tab's selected state is flipped (SetSelected(!IsSelected())) and the panels are laid
    /// out again; a selected tab is a collapsed section.</summary>
    void OnSubTab(int tab)
    {
        if (tab < 0 || tab >= SubCount || subTabs[tab] == null) return;
        Host.Set(subTabs[tab], "selected", Host.Get(subTabs[tab], "selected") is not true);
        LayoutSubPanels();
    }

    /// <summary>LayoutSubPanels (:1599): a column of tab buttons (0x22 high) each followed by its panel unless the tab is selected (collapsed).</summary>
    void LayoutSubPanels()
    {
        double y = 0;
        for (int i = 0; i < SubCount; i++)
        {
            if (subTabs[i] == null) continue;
            SetPos(subTabs[i], 0, y);
            y += 0x22;
            if (Host.Get(subTabs[i], "visible") is false) continue;
            bool collapsed = Host.Get(subTabs[i], "selected") is true;
            if (subPanels[i] == null) continue;
            if (collapsed) { Show(subPanels[i], false); continue; }
            Show(subPanels[i], true);
            SetPos(subPanels[i], 0, y);
            y += Math.Ceiling(Num(subPanels[i], "height"));
        }
        if (scroll != null) Host.Invoke(scroll, "setContentsHeight", y);
    }

    // ---- handlers ----

    /// <summary>GetClearCount (:1720): 0xb without a room, else the local player's enter state of the room (CMyCharacter::GetDungeonEnterState, fed by the game scene's ClearState hook; 0xb when unset).</summary>
    int ClearCountOfSelf => Room == null ? 0xb : Hooks.ClearState?.Invoke(Room.Id) ?? 0xb;

    /// <summary>OnEnterSolo (@0x1412b41a0): the extra ticket question, else the entry.</summary>
    public void OnEnterSolo()
    {
        if (owner.LocalPlayer() == null || Room == null) return;
        if (AskExtraTicketEnter(false)) return;
        RequestEntry(false, false);
    }

    /// <summary>OnEnterParty (@0x1412b4220): in a matchmade run of the room the dungeon id is sent (SendRoomDungeon), else the leader enters.</summary>
    public void OnEnterParty()
    {
        if (owner.LocalPlayer() == null || Room == null) return;
        if (Party != null && Party.Matchmaking && Party.DungeonId == (int) Room.Id) { Send(new RoomDungeonEnterRequest((int) Room.DungeonId)); return; }
        if (!IsLeader) return;
        if (AskExtraTicketEnter(true)) return;
        RequestEntry(true, false);
    }

    /// <summary>OnPartySearch (@0x1412b4330): not selected starts the room's search, selected cancels the group's.</summary>
    public void OnPartySearch()
    {
        if (Room == null || partySearch == null) return;
        if (Host.Get(partySearch, "selected") is not true) Send(new PartyDungeonSearchStartRequest(Room.Id));
        else Send(new PartyDungeonSearchCancelRequest((byte) QuestCommon.ClubBuffTypeOf(Room.GroupType)));
    }

    /// <summary>RequestEntry (:1702): RoomDungeon 2.</summary>
    public void RequestEntry(bool party, bool useTicket)
    {
        if (owner.LocalPlayer() == null || Room == null) return;
        Send(new RoomDungeonEntryRequest(Room.Id, party, (uint) owner.PortalId, useTicket));
    }

    /// <summary>AskExtraTicketEnter (:1675): for a room in cooldown with an extra reward ticket, a yes / no box offering to use the ticket.</summary>
    bool AskExtraTicketEnter(bool party)
    {
        var room = Room;
        if (room == null || room.ExtraRewardTicketTableId == 0 || !IsCooldown()) return false;
        uint cost = Records.GetExtraTicketCost(room);
        string item = Model.Tables.ItemName((int) owner.Table.CouponBaseItemId(room)) ?? "";
        string text = F("s_dungeonRoom_use_extra_count_item_enter", item, (int) cost, Model.Tables.FieldEnteranceName((int) room.Id) ?? "");
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) =>
        {
            if (button == 0) RequestEntry(party, true);
            return true;
        });
        box.SetButtonPreset(1);
        ShowBox(box);
        return true;
    }

    /// <summary>OnAddExtraRewardCount (@0x1412b4410): the extra reward ticket box of the reward room; no ticket gives the "cannot use" box.
    /// The global version (GMS2 @0x1412b4480, uidungeonroomdialog.cpp:1380-1430) looks for a bag item with the coupon's ticket tag; with one
    /// the box is a check box one ("checkBox": 0x18 in GMS2's numbering, 0x19 in ours, GMS2 uimessageboxdata.cpp:700-701), checked, naming
    /// the item. The answer (OnUseExtraRewardItem, :1553-1575) sends the item's uid, 0 when the box is unchecked or there is no item.</summary>
    public void OnAddExtraRewardCount()
    {
        var room = Room;
        if (room == null) return;
        var rr = owner.Table.GetRoom(room.RewardRoomId);
        if (rr == null) return;
        if (!rr.HasExtraRewardTicket)
        {
            ShowBox(MessageBoxQueue.Create(0, Common("s_room_dungeon_reward_CantUseExtraReward"), null, ""));
            return;
        }
        (long Uid, string Name)? coupon = null;
        if (Hooks.FindCoupon != null && ItemTags.ByName(owner.Table.CouponTicketTag(rr)) is var tag and not 0) coupon = Hooks.FindCoupon(tag);
        uint cost = Records.GetExtraTicketCost(rr);
        if (cost == 0) return;
        string item = Model.Tables.ItemName((int) owner.Table.CouponBaseItemId(rr)) ?? "";
        string name = Model.Tables.FieldEnteranceName((int) rr.Id) ?? "";
        string text = F(rr.CooldownType == 1 ? "s_dungeonRoom_use_extra_count_item_week" : "s_dungeonRoom_use_extra_count_item", item, (int) cost, name);
        var box = MessageBoxQueue.CreateWithCallback(text, coupon != null ? 0x19 : 1, (button, b) =>
        {
            if (button == 0) Send(new RoomDungeonUseExtraRewardRequest(rr.Id, b.Check0Selected ? b.ArgLong(1, 0) : 0));
            return true;
        });
        box.SetButtonPreset(1);
        box.Append(rr.Id);
        if (coupon is { } c)
        {
            box.Append(c.Uid);
            box.SetCheckbox0(F("s_dungeonRoom_use_extra_coupon", c.Name), true);
        }
        ShowBox(box);
    }

    /// <summary>OnChangeExpert (@0x1412b4890): the confirm box, then RoomDungeon 0x11 with the room.</summary>
    public void OnChangeExpert()
    {
        var room = Room;
        if (room == null) return;
        uint id = room.Id;
        var box = MessageBoxQueue.CreateWithCallback(Common("s_dungeonRoom_change_expert_message"), 1, (button, _) =>
        {
            if (button == 0) Send(new RoomDungeonChangeExpertRequest(id));
            return true;
        });
        box.Append(id);
        ShowBox(box);
    }

    /// <summary>OnFindHelper / OnFindMember (@0x1412b4a60 / @0x1412b4b90): need the room and CanAskHelp; a party in another dungeon is asked first.</summary>
    void OnFindHelper() => AskHelp(id => new RoomDungeonFindHelperRequest(id));
    void OnFindMember() => AskHelp(id => new RoomDungeonFindMemberRequest(id));

    void AskHelp(Func<uint, IOutPacket> request)
    {
        var room = Room;
        if (room == null || !CanAskHelp()) return;
        int partyRoom = Party?.DungeonId ?? 0;
        if (InParty && partyRoom != 0 && room.Id != partyRoom)
        {
            uint id = room.Id;
            string text = F("s_dungeonRoom_change_help_dungeon", Model.Tables.FieldEnteranceName(partyRoom) ?? "", Model.Tables.FieldEnteranceName((int) id) ?? "");
            var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) =>
            {
                if (button == 0) Send(request(id));
                return true;
            });
            box.Append(id);
            ShowBox(box);
            return;
        }
        Send(request(room.Id));
    }

    /// <summary>CanAskHelp (:1641): the leader of a party with room left, not in a matchmade run, and a clear state under 10.</summary>
    bool CanAskHelp()
    {
        if (owner.LocalPlayer() == null) return false;
        if (InParty)
        {
            if (!IsLeader) { owner.Notice("s_party_err_not_chief"); return false; }
            if (Party.Members.Count >= Room.MaxUserCount) { owner.Notice("s_dungeonRoom_cant_ask_help_full_members"); return false; }
            if (Party.Matchmaking)
            {
                ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_dungeonRoom_cant_ask_help_has_dungeon"), 1, (button, _) =>
                {
                    if (button == 0) Send(new RoomDungeonLeaveRequest());
                    return true;
                }));
                return false;
            }
        }
        int state = ClearCountOfSelf;
        if (state >= 10) { owner.ShowEnterLimitMessage(Room.Id, state); return false; }
        return true;
    }

    /// <summary>OnRequireCondition: the achievement dialog of the limit, else the VIP dialog.</summary>
    void OnRequireCondition()
    {
        if (Room == null) return;
        if (Room.LimitAchieveId != 0) Hooks.OpenAchievement?.Invoke(Room.LimitAchieveId);
        else if (Room.LimitVip) Hooks.OpenVip?.Invoke();
    }

    /// <summary>OnReset (@0x1412b5260): the leader asks to enter again (the extra ticket question first).</summary>
    void OnReset()
    {
        if (owner.LocalPlayer() == null || Room == null || !IsLeader) return;
        if (AskExtraTicketEnter(true)) return;
        RequestEntry(true, false);
    }

    /// <summary>OnFavoriteMark (@0x1412b5320): the favourite request with the mark's new state.</summary>
    void OnFavoriteMark()
    {
        if (Room == null || favorite == null) return;
        Send(new RoomDungeonFavoriteRequest(Room.Id, Host.Get(favorite, "selected") is true));
    }

    // ---- the rank panels ----

    /// <summary>RankPanel (ctor @0x1412a74a0): the mission rank of the room: its missions' labels, the rank icon and the best scores.</summary>
    sealed class RankPanel
    {
        readonly DungeonRoomInfoPanel p;
        readonly object panel, icon, summary;
        readonly List<object> labels = new();

        public RankPanel(DungeonRoomInfoPanel p, object panel)
        {
            this.p = p;
            this.panel = panel;
            if (panel == null) return;
            icon = p.Host.Child("m_missionRankIcon", panel);
            if (icon == null) p.Host.RT.NoteMissing("dungeon room panel: m_missionRankIcon (42)");
            summary = p.Host.Child("m_summaryScore", panel);
            if (summary == null) p.Host.RT.NoteMissing("dungeon room panel: m_summaryScore (43)");
        }

        /// <summary>Refresh (@0x1412a78a0, uidungeonroomdialog.cpp:316-357): feature 0x71; the mission labels, then the room's best score and
        /// rank, then the season score (GetRoomScore68 as a short, :353-355).</summary>
        public void Refresh(DungeonRoomData room)
        {
            if (panel == null || !p.FeatureOn(0x71)) return;
            Reset();
            var missions = room.Missions();
            int n = Math.Max(1, missions.Count);
            AddLabels(n);
            if (summary != null) p.SetPos(summary, 0x88, n * 0x18 + 5);
            if (missions.Count == 0)
            {
                p.Show(labels[0], true);
                p.SetText(Host.Child("titleText", labels[0]), p.Common("s_room_dungeon_empty_mission"));
                return;
            }
            for (int i = 0; i < missions.Count; i++)
            {
                var l = labels[i];
                p.Show(l, true);
                p.SetPos(l, 0x88, i * 0x18 + 5);
                if (p.Hooks.Mission?.Invoke(missions[i]) is { } m)
                {
                    p.SetText(Host.Child("titleText", l), m.Name);
                    p.SetText(Host.Child("scoreText", l), m.MaxScore.ToString());
                }
            }
            short best = p.Records.GetRoomScore60(room.Id);
            if (best >= 0)
            {
                int r = p.Owner.Table.GetRank(room, best);
                p.Frame(icon, DungeonRewardDialogController.RankName(r));   // GetRankName (@0x14031c9d0, dungeonroom.cpp:272)
                p.SetText(Host.Child("highScore", summary), ScoreText(best));
            }
            short seasonScore = (short)p.Records.GetRoomScore68(room.Id);
            if (seasonScore >= 0) p.SetText(Host.Child("seasonScore", summary), ScoreText(seasonScore));
        }

        /// <summary>FUN_140719b50 (@0x140719b50, stringconversionhelpers.cpp:204): "{0}" of the short.</summary>
        internal static string ScoreText(short v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        UiHost Host => p.Host;

        /// <summary>Reset (@0x1412a81d0).</summary>
        void Reset()
        {
            p.Frame(icon, "rank_unknown");
            foreach (var l in labels) p.Show(l, false);
            if (summary != null)
            {
                p.SetText(Host.Child("highScore", summary), "0");
                p.SetText(Host.Child("seasonScore", summary), "0");
            }
        }

        /// <summary>AddMissionLabels (@0x1412a83e0): one "UIDungeonRoom_MissionLabel" clip per missing label.</summary>
        void AddLabels(int n)
        {
            while (labels.Count < n)
            {
                object label = null;
                Host.RT.Guard("mission label", () =>
                {
                    label = Host.RT.Construct(Host.RT.GetClass("UIDungeonRoom_MissionLabel"), Array.Empty<object>());
                    Host.Invoke(panel, "addChild", label);
                });
                if (label == null) { Host.RT.NoteMissing("dungeon room panel: UIDungeonRoom_MissionLabel"); break; }
                var t = Host.Child("titleText", label);
                if (t != null) Host.SetTextAutoSizeShrink(t);               // SetChildTextAutoSize(label, "titleText", 2): shrink
                p.SetText(t, "");
                p.SetText(Host.Child("scoreText", label), "");
                labels.Add(label);
            }
        }
    }

    // ---- the season reward panel ----

    /// <summary>SeasonRankReward (ctor @0x1412a87e0): the five season rank rewards of the room (tab 4).</summary>
    sealed class SeasonRankReward
    {
        readonly DungeonRoomInfoPanel p;
        readonly object[] rewards = new object[5], ranks = new object[5], slots = new object[5];
        /// <summary>Each slot's ASItemSlot m_itemId and m_rarity (set by <see cref="SetItem"/>, read by its tooltip).</summary>
        readonly int[] itemIds = new int[5], rarities = new int[5];
        readonly bool built;

        public SeasonRankReward(DungeonRoomInfoPanel p, object panel)
        {
            this.p = p;
            if (panel == null) return;
            built = true;
            for (int i = 0; i < 5; i++)
            {
                rewards[i] = p.Host.Child("m_seasonRankReward" + i, panel);
                if (rewards[i] == null) p.Host.RT.NoteMissing($"dungeon room panel: m_seasonRankReward{i} (159)");
                ranks[i] = p.Host.Child("m_seasonRank" + i, panel);
                if (ranks[i] == null) p.Host.RT.NoteMissing($"dungeon room panel: m_seasonRank{i} (162)");
                if (rewards[i] != null) slots[i] = p.Host.Child("m_slot", rewards[i]);   // ASItemSlot(GetChildByName("m_slot"), 2)
                if (slots[i] != null) HookTooltip(i);
            }
        }

        /// <summary>
        /// The ASItemSlot ctor (@0x1409ba310): SetTooltipFunction (@0x1409ba980, the slot's "setTooltipFunction" with OnGetTooltip)
        /// then FUN_1422c6380(slot, 2), the tooltip manager's registerMouseEvent.
        /// </summary>
        void HookTooltip(int i)
        {
            var host = p.Host;
            host.Invoke(slots[i], "setTooltipFunction", new AsPlainFunction(host.RT, new NativeMethod("getTooltip", (_, _) => host.ToAs(Tooltip(i)))));
            if (host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) host.Invoke(tm, "registerMouseEvent", slots[i]);
        }

        /// <summary>
        /// ASItemSlot::OnGetTooltip (@0x1409baa20) -> vfunc_25 (@0x1409ba800): nothing for item id 0; a new item of the slot's id and
        /// rarity (FUN_14052b130(id, rarity, 0)) in ASTooltip(local player, 0x20, 2) filled by FUN_1409e0d40; null when either
        /// gives nothing. The slot never turns its preview on here (FUN_1409ba6d0 is not called), so no SetEnablePreview.
        /// </summary>
        AsTooltip Tooltip(int i)
        {
            if (itemIds[i] == 0) return null;
            if (Item.Create(p.Model.Tables.Items, itemIds[i], rarities[i]) is not { } item) return null;
            var host = p.Host;
            var tip = new ItemTooltip(p.Model, 0x20) { Localize = k => host?.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(item) ? tip.Data : null;
        }

        /// <summary>
        /// ASItemSlot::SetItem (@0x1409ba5d0) then UpdateSlotData (@0x1409ba460): an ASSlot of the item id at the rank (SetItemById, no
        /// count) sent as "setSlotData"; an id without data sends the slot only when the id is 0, as an empty slot (SetItemID(0)).
        /// </summary>
        void SetItem(int i, int itemId, int rank)
        {
            itemIds[i] = itemId; rarities[i] = rank;
            if (slots[i] == null) return;
            var data = new List<(string, object)>();
            if (!ItemSlot.BuildById(data, itemId, rank, 0, p.Model, p.Model.ItemSlotSources))
            {
                if (itemId != 0) return;
                data.Add(("itemID", 0u));
            }
            p.Host.Invoke(slots[i], "setSlotData", p.Host.Obj(data.ToArray()));
        }

        /// <summary>
        /// Refresh (@0x1412a8e20): feature 0x71, a season rank reward id with a reward table; the first MaxRank clips are placed
        /// (left 0x21 and step 0x72 under five ranks, else 0x13 and 0x5f), the others hidden, a rank up to the reward count of the
        /// record complete; each slot shows the reward table's item of its rank at the item's default rank (GetItemRank), set before
        /// the state frame (:461-464).
        /// </summary>
        public void Refresh(DungeonRoomData room)
        {
            if (!built || !p.FeatureOn(0x71) || room.SeasonRankRewardId == 0) return;
            var reward = p.Owner.Table.GetRankReward(room.SeasonRankRewardId);
            if (reward == null || reward.MaxRank <= 0) return;
            int max = reward.MaxRank;
            int left = max < 5 ? 0x21 : 0x13, step = max < 5 ? 0x72 : 0x5f;
            double rewardY = p.Num(rewards[0], "y"), rankY = p.Num(ranks[0], "y");
            int count = p.Records.GetRankRewardCount(room.SeasonRankRewardId);
            for (int i = 0; i < 5; i++)
            {
                if (i > max - 1) { p.Show(rewards[i], false); p.Show(ranks[i], false); continue; }
                p.Show(rewards[i], true);
                p.Show(ranks[i], true);
                p.SetPos(rewards[i], left + step * i, rewardY);
                p.SetPos(ranks[i], left + step * i + 0xe, rankY);
                int n = i + 1;
                int itemId = (int)reward.GetItemId(n);
                SetItem(i, itemId, ItemTooltip.ItemRank(p.Model.Tables.Items, itemId));
                p.Frame(rewards[i], n <= count ? "complete" : "normal");
                p.Frame(ranks[i], "enable" + n);
                p.Show(p.Host.Child("isComplete", ranks[i]), n <= count);
            }
        }
    }
}

/// <summary>
/// LimitTextGroup (@0x1412a94e0): the labels under the limit text. Each AddText makes a "UIDungeonRoomLimitLabel" clip in the panel at the
/// running position, with the text coloured and an optional tooltip, and moves the position down by the label's height.
/// </summary>
public sealed class LimitTextGroup
{
    readonly UiHost host;
    readonly object parent;
    readonly object anchor;
    readonly List<object> labels = new();
    double x, y;

    public LimitTextGroup(UiHost host, object parent, object anchor) { this.host = host; this.parent = parent; this.anchor = anchor; }

    /// <summary>SetPosition.</summary>
    public void SetPosition(double x, double y) { this.x = x; this.y = y; }
    /// <summary>GetBottom: the running y.</summary>
    public double Bottom => y;
    public int Count => labels.Count;
    /// <summary>The labels in AddText order.</summary>
    internal IReadOnlyList<object> Labels => labels;

    /// <summary>Clear: the labels leave the panel.</summary>
    public void Clear()
    {
        foreach (var l in labels) host.Invoke(parent, "removeChild", l);
        labels.Clear();
    }

    /// <summary>AddText (@0x1412a9630, :503): a label of the colour; a non-empty tooltip is the label's SetTooltipText (:513).</summary>
    public void AddText(string text, int color, string tooltip)
    {
        object label = null;
        host.RT.Guard("limit label", () =>
        {
            label = host.RT.Construct(host.RT.GetClass("UIDungeonRoomLimitLabel"), Array.Empty<object>());
            host.Invoke(parent, "addChild", label);
        });
        if (label == null) { host.RT.NoteMissing("dungeon room panel: UIDungeonRoomLimitLabel"); return; }
        host.Set(label, "autoSize", "none");
        var field = host.Has(label, "htmlText") ? label : host.Child("textField", label);
        host.Set(field, "htmlText", DungeonRoomInfoPanel.Colored(text, color));
        host.Set(label, "x", x);
        host.Set(label, "y", y);
        if (!string.IsNullOrEmpty(tooltip)) host.SetTooltipText(label, tooltip);
        y += Math.Ceiling(Rt.ToNumber(host.Get(field, "textHeight")));
        labels.Add(label);
    }
}
