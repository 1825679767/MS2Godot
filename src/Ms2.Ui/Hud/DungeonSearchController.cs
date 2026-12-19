using Ms2.Avm2;
using Ms2.Net.Wire;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>The room sets of the search dialog's two pages (UIDungeonSearchPage::m_rooms, std::set so ascending). The client's dialog
/// object outlives its windows, so the owner keeps one of these for the session and gives it to every open; NotifyGameStart clears it
/// (<see cref="Clear"/>, RefreshPages).</summary>
public sealed class DungeonSearchRooms
{
    public readonly SortedSet<uint> Custom = new(), Random = new();

    /// <summary>GetPage(nPage): 1 is the custom page, anything else the random one.</summary>
    public SortedSet<uint> Of(int page) => page == 1 ? Custom : Random;

    /// <summary>RefreshPages (the NotifyGameStart notify): ClearRooms on both pages.</summary>
    public void Clear() { Custom.Clear(); Random.Clear(); }

    int gameStart = -1;

    /// <summary>The NotifyGameStart notify, posted once per game start: the first call of a new start clears both pages, later calls of the
    /// same start keep the sets (the dialog object lives on across field scenes).</summary>
    public void GameStart(int start)
    {
        if (start == gameStart) return;
        gameStart = start;
        Clear();
    }
}

/// <summary>
/// The dungeon finder's old window, UIDungeonSearchDialog (uidungeonsearchdialog.cpp; UI id 0x4f1c, movie uidungeonsearchdialog,
/// GetTypeName "DungeonSearchDialog"). The game menu's dungeonSearch entry and the key action 400018 open it while feature 0xf9 is off
/// (FUN_14193d5e0). It has two pages (UIDungeonSearchPage, "m_mainPage0" for the custom page 1 and "m_mainPage1" for the random page 2) with a
/// title, a setting button that opens the room picker (<see cref="DungeonSearchSelectController"/>), a find and a cancel button; the
/// united weekly reward panel (<see cref="DungeonUnitedReward"/> on "m_unitedReward"); and a sub panel of twelve shortcut buttons shown
/// by feature.
/// The setting button's opener (FUN_140e19380: GetDungeonSearchSelectDialog FUN_140e1cfe0 = FindObject(0x4f22), InitSelection, open) is
/// <see cref="OpenSelect"/>. The sub labels (m_subLabel0..11, Unk_DsLabel) are plain display objects the client only shows and hides with
/// their button (SetSubButtonVisibleByFeature :733, HideSubButtonByFeature :744); it adds no tooltip to them, so there is none to port.
/// "m_webGuideButton" (FUN_1419260d0) is hidden as the client does.
/// </summary>
public sealed class DungeonSearchController : UiController
{
    public const int UiId = 0x4f1c;
    /// <summary>The room dialog's UI id (GetDungeonRoomDialog).</summary>
    public const int RoomDialogUiId = 0x4ebd;
    /// <summary>The party search window's UI id (ToggleDialog(0x4eda)).</summary>
    public const int PartySearchUiId = 0x4eda;
    /// <summary>The chat line kind of FUN_1412751b0(s_dungeonSearch_success_united_reward_reset, 0x14).</summary>
    public const int ResetChatKind = DungeonPopupRewardController.ResetChatKind;
    /// <summary>The sub panel's button count (m_subButton0..11, m_subLabel0..11).</summary>
    public const int SubCount = 12;

    public override string Movie => "uidungeonsearchdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "DungeonSearchDialog";
    protected override bool TweenEnabled => true;

    /// <summary>The sub button's room group for the room dialog (SetGroupType), -1 where the button does something else.</summary>
    public static int GroupOfSubButton(int i) => i switch { 0 => 8, 2 => 0, 7 => 9, 5 => 10, 1 => 7, 6 => 11, 9 => 12, _ => -1 };

    /// <summary>The RoomDungeon u8 the sub button sends, -1 where it sends nothing.</summary>
    public static int LobbyOfSubButton(int i) => i switch { 4 => 4, 8 => 0xc, 10 => 0xe, 11 => 0xd, _ => -1 };

    /// <summary>The feature that shows the sub button (UpdateSubButtonVisibility), -1 for a button no feature shows.</summary>
    public static int FeatureOfSubButton(int i) => i switch
    {
        1 => 5, 5 => 0x4b, 4 => 0x80, 6 => 0x55, 7 => 0x4c, 8 => 0x76, 0 => 0xaa, 9 => 0xab, 10 => 0xcb, 11 => 0xf0, _ => -1,
    };

    readonly PartyBook book;
    readonly DungeonRewardEnv env;
    readonly DungeonSearchRooms rooms;
    readonly object[] pageClip = new object[3];       // [1] and [2]: the page's clip (m_movie)
    readonly object[] settingButton = new object[3], findButton = new object[3], cancelButton = new object[3];
    object subPanel;
    DungeonUnitedReward reward;

    public DungeonSearchController(PartyBook book, DungeonRewardEnv env, DungeonSearchRooms rooms = null)
    {
        this.book = book; this.env = env; this.rooms = rooms ?? new DungeonSearchRooms();
    }

    /// <summary>The page room sets (m_rooms of both pages).</summary>
    public DungeonSearchRooms Rooms => rooms;
    /// <summary>m_unitedReward: the panel (null until the load and after the close).</summary>
    public DungeonUnitedReward Reward => reward;

    /// <summary>The local player's level and gear score (FUN_14152ea50); null without a local player.</summary>
    public Func<(ushort Level, uint GearScore)?> LocalPlayer = () => null;
    public Func<long> SelfCharacterId = () => 0;
    /// <summary>CMyCharacter::GetDungeonEnterState.</summary>
    public Func<uint, int?> ClearState = _ => null;
    /// <summary>CPartyMember::counters.Get.</summary>
    public Func<long, uint, int?> MemberClearState = (_, _) => null;
    /// <summary>FUN_140930b40.</summary>
    public Func<bool> SessionBlocksDungeon = () => false;
    /// <summary>CFeatureManager::IsFeatureEnabled; the model's after the load.</summary>
    public Func<int, bool> IsFeatureEnabled;
    /// <summary>FUN_140e1cfe0(0x4f22) with InitSelection(page, ids, picked) and the open (FUN_141924680).</summary>
    public Action<int, IReadOnlyCollection<uint>, IReadOnlyCollection<uint>> OpenSelect = (_, _, _) => { };
    /// <summary>The sub buttons' room dialog: close the open one, SetGroupType(group), open it.</summary>
    public Action<int> OpenRoomGroup = _ => { };
    /// <summary>ToggleDialog(0x4eda).</summary>
    public Action TogglePartySearch = () => { };

    bool Feature(int id) => IsFeatureEnabled != null ? IsFeatureEnabled(id) : Host != null && Model.IsFeatureEnabled(id);
    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>TranslateEnumDungeonGroup: s_enum_dungeon_group_&lt;key&gt;, "" outside the list.</summary>
    string GroupName(int type) => type > 0 && type < AchieveController.DungeonGroupKeys.Length
        ? Common("s_enum_dungeon_group_" + AchieveController.DungeonGroupKeys[type]) : "";

    // ---- the party rules ----

    /// <summary>FUN_140e146a0 (@0x140e146a0): the find component's enabled flag: false while FUN_140930b40, or in a party without being its leader.</summary>
    public bool FindEnabled() =>
        !SessionBlocksDungeon() && !(book != null && book.IsInParty && !book.IsLeader(SelfCharacterId()));

    /// <summary>CPartyManager::CanEnterDungeonRoom (<see cref="DungeonPartyRules.CanEnterDungeonRoom"/>).</summary>
    public bool CanEnterDungeonRoom(uint roomId) => DungeonPartyRules.CanEnterDungeonRoom(book, roomId, ClearState, MemberClearState);

    /// <summary>GetAvailableRooms (@0x140e199b0): GetMatchRooms of the list level (the lowest member's in a party), the rooms the party can
    /// enter that are not hidden (m_bHidden is the room row's isDisableRandomMatch). Empty without a local player.</summary>
    public List<DungeonRoomData> GetAvailableRooms()
    {
        var res = new List<DungeonRoomData>();
        if (Host == null) return res;
        if (DungeonPartyRules.ListLevel(book, LocalPlayer) is not { } lv) return res;
        foreach (var room in Model.Tables.DungeonRooms.GetMatchRooms(lv.Level, lv.GearScore))
            if (CanEnterDungeonRoom(room.Id) && !room.IsDisableRandomMatch) res.Add(room);
        return res;
    }

    // ---- load ----

    /// <summary>
    /// OnLoadComplete (@0x140e19fb0): UIDialog's, the drag bar, BindCloseButton("m_closeButton"), "m_webGuideButton" hidden, both pages' Init
    /// (the load ends when one fails), the united reward on "m_unitedReward", the sub panel with its twelve buttons and labels (the load
    /// ends without one), then RefreshTitle on both pages, the reward's Refresh and UpdateSubButtonVisibility. The 0x53 and 0x1a handlers the
    /// client registers here are <see cref="OnPartyApplied"/> and <see cref="OnRewardPacket"/> (the owner feeds them).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        BindCloseButton("m_closeButton");
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        for (int n = 1; n <= 2; n++)
            if (!InitPage(n)) return;
        reward = new DungeonUnitedReward(Host, Model, env);
        if (!reward.Init(Host.Child("m_unitedReward")))
        {
            Host.RT.NoteMissing("dungeon search: m_unitedReward");
            reward = null;
            return;
        }
        if (!InitSubPanel()) return;
        for (int n = 1; n <= 2; n++) RefreshTitle(n);
        reward.Refresh();
        UpdateSubButtonVisibility();
    }

    void BindCloseButton(string name)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("dungeon search: " + name); return; }
        Func<object[], object> f = _ => { Close(); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
    }

    void OnClick(object target, string what, Action act)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("dungeon search " + what, act); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>UIDungeonSearchPage::Init (@0x140e18790): the page clip "m_mainPage0" or "m_mainPage1", its m_settingButton, m_findButton and
    /// m_cancelButton (a missing one throws SwfLoadError there), their click handlers and the title's autosize 2.</summary>
    bool InitPage(int n)
    {
        var clip = Host.Child("m_mainPage" + (n - 1));
        if (clip == null) { Host.RT.NoteMissing("dungeon search: m_mainPage" + (n - 1)); return false; }
        var setting = Host.Child("m_settingButton", clip);
        var find = Host.Child("m_findButton", clip);
        var cancel = Host.Child("m_cancelButton", clip);
        if (setting == null || find == null || cancel == null) { Host.RT.NoteMissing("dungeon search: page " + n + " buttons"); return false; }
        pageClip[n] = clip; settingButton[n] = setting; findButton[n] = find; cancelButton[n] = cancel;
        OnClick(find, "find", () => OnClickFind(n));
        OnClick(cancel, "cancel", SendPartyMode34);
        OnClick(setting, "setting", () => OnClickSetting(n));
        if (Host.Child("m_title", clip) is { } title) Host.SetTextAutoSizeShrink(title);   // SetChildTextAutoSize(page, "m_title", 2)
        return true;
    }

    /// <summary>The sub panel (m_subPanel with m_subButton0..11 and m_subLabel0..11) and the buttons' click handlers (@0x140e19fb0 :0x9f-0xcc).</summary>
    bool InitSubPanel()
    {
        subPanel = Host.Child("m_subPanel");
        if (subPanel == null) { Host.RT.NoteMissing("dungeon search: m_subPanel"); return false; }
        for (int i = 0; i < SubCount; i++)
        {
            if (Host.Child("m_subButton" + i, subPanel) is not { } button || Host.Child("m_subLabel" + i, subPanel) == null)
            {
                Host.RT.NoteMissing("dungeon search: sub button or label " + i);
                return false;
            }
            int index = i;
            OnClick(button, "sub " + i, () => OnSubButton(index));
        }
        return true;
    }

    /// <summary>vfunc_26: UIDialog's close, the pages' controls, the sub panel and the reward released (the rooms stay with the dialog object).</summary>
    public override void Close()
    {
        Array.Clear(pageClip); Array.Clear(settingButton); Array.Clear(findButton); Array.Clear(cancelButton);
        subPanel = null;
        reward = null;
        base.Close();
    }

    // ---- the page ----

    /// <summary>RefreshTitle (@0x140e18f90): the title is s_dungeonSearch_title_random of the page's group name while the page has no rooms,
    /// else s_dungeonSearch_title_custom; then the buttons' state (<see cref="UpdateButtons"/>).</summary>
    public void RefreshTitle(int n)
    {
        if (pageClip[n] == null) return;
        string key = rooms.Of(n).Count == 0 ? "s_dungeonSearch_title_random" : "s_dungeonSearch_title_custom";
        if (Host.Child("m_title", pageClip[n]) is { } title)
            Host.Set(title, "htmlText", ClientFormat.Format(Common(key), GroupName(n)));
        UpdateButtons(n);
    }

    /// <summary>
    /// FUN_140e19770: the progress icon and its background show while IsMatchSearching(1); the find button shows while not and the cancel
    /// button while so; all three buttons are enabled, and disabled when <see cref="FindEnabled"/> says so.
    /// </summary>
    public void UpdateButtons(int n)
    {
        if (pageClip[n] == null) return;
        bool searching = book != null && book.IsMatchSearching(1);
        if (Host.Child("m_progressIcon", pageClip[n]) is { } icon) Host.SetVisible(icon, searching);
        if (Host.Child("m_progressBg", pageClip[n]) is { } bg) Host.SetVisible(bg, searching);
        Host.SetVisible(findButton[n], !searching);
        Host.SetVisible(cancelButton[n], searching);
        bool enabled = FindEnabled();
        Host.Set(findButton[n], "enabled", enabled);
        Host.Set(cancelButton[n], "enabled", enabled);
        Host.Set(settingButton[n], "enabled", enabled);
    }

    /// <summary>SetPageRooms: the page's room set is replaced (UIDungeonSearchPage::SetRooms) and its title refreshed. False without a
    /// loaded dialog.</summary>
    public bool SetPageRooms(int page, IEnumerable<uint> ids)
    {
        var set = rooms.Of(page);
        var copy = ids.ToList();
        set.Clear();
        foreach (uint id in copy) set.Add(id);
        RefreshTitle(page == 1 ? 1 : 2);
        return true;
    }

    /// <summary>OnClickFind (@0x140e192d0): the match request when <see cref="CanStartSearch"/> allows.</summary>
    public void OnClickFind(int n)
    {
        if (CanStartSearch(n)) SendPartyMode32(n, true);
    }

    /// <summary>
    /// CanStartSearch (@0x140e194f0): true with rooms picked. Else with no available room the box s_dungeonMatch_error_notFoundDungeon
    /// (false); else true while the weekly record (0x3ee) can be entered; else the yes / no box s_dungeonSearch_no_more_reward_dungeon whose
    /// yes sends the match without start (OnNoMoreRewardConfirm), false.
    /// </summary>
    public bool CanStartSearch(int n)
    {
        if (rooms.Of(n).Count > 0) return true;
        if (GetAvailableRooms().Count == 0)
        {
            env.ShowBox(MessageBoxQueue.Create(0, Common("s_dungeonMatch_error_notFoundDungeon"), null, ""));
            return false;
        }
        if (env.Records.CanEnter(DungeonUnitedReward.WeeklyRecordRoom)) return true;
        env.ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_dungeonSearch_no_more_reward_dungeon"), 1, (button, _) =>
        {
            if (button == 0) SendPartyMode32(n, false);       // OnNoMoreRewardConfirm (@0x140e19290)
            return true;
        }));
        return false;
    }

    /// <summary>SendPartyMode32 (@0x140e196e0): Party u8 0x20, u8 1, the page's room set, bStart.</summary>
    public void SendPartyMode32(int n, bool start) => env.Send(new PartyDungeonMatchRequest(rooms.Of(n).ToArray(), start));

    /// <summary>SendPartyMode34 (@0x140e19310): Party u8 0x22, u8 1.</summary>
    public void SendPartyMode34() => env.Send(new PartyDungeonMatchCancelRequest());

    /// <summary>FUN_140e19380 (@0x140e19380): the ids of GetAvailableRooms go to the room picker with the page and its picked rooms.</summary>
    public void OnClickSetting(int n) =>
        OpenSelect(n, GetAvailableRooms().Select(r => r.Id).ToHashSet().OrderBy(x => x).ToArray(), rooms.Of(n).ToArray());

    // ---- the sub panel ----

    /// <summary>
    /// The sub buttons' click handlers (@0x140e19fb0): 0, 2, 7, 5, 1, 6 and 9 open the room dialog on a group (the open one is closed
    /// first); 3 toggles the party search window; 4, 8, 10 and 11 send RoomDungeon with their lobby.
    /// </summary>
    public void OnSubButton(int i)
    {
        if (GroupOfSubButton(i) is var g and >= 0) OpenRoomGroup(g);
        else if (i == 3) TogglePartySearch();
        else if (LobbyOfSubButton(i) is var lobby and >= 0) env.Send(new RoomDungeonLobbyRequest((byte)lobby));
    }

    /// <summary>UpdateSubButtonVisibility: each button and its label show while the feature of <see cref="FeatureOfSubButton"/> is on; with
    /// feature 0xf0 on, button 8 and its label are hidden.</summary>
    public void UpdateSubButtonVisibility()
    {
        if (subPanel == null) return;
        for (int i = 0; i < SubCount; i++)
        {
            int feature = FeatureOfSubButton(i);
            if (feature < 0) continue;
            SetSub(i, Feature(feature));
        }
        if (Feature(0xf0)) SetSub(8, false);
    }

    void SetSub(int i, bool visible)
    {
        if (Host.Child("m_subButton" + i, subPanel) is { } b) Host.SetVisible(b, visible);
        if (Host.Child("m_subLabel" + i, subPanel) is { } l) Host.SetVisible(l, visible);
    }

    // ---- packets ----

    /// <summary>The 0x53 handler: the Party modes 2, 3, 7, 8, 9 and 0x1e refresh both pages' titles.</summary>
    public void OnPartyApplied(PartyMessage message)
    {
        if (message.Mode is 2 or 3 or 7 or 8 or 9 or 0x1e) for (int n = 1; n <= 2; n++) RefreshTitle(n);
    }

    /// <summary>The 0x1a handler: the RoomDungeon command 0x17 writes the reset success line (kind 0x14) and refreshes the reward panel.</summary>
    public void OnRewardPacket(int command)
    {
        if (command != 0x17 || reward == null) return;
        env.ChatLine(Common("s_dungeonSearch_success_united_reward_reset"), ResetChatKind);
        reward.Refresh();
    }
}
