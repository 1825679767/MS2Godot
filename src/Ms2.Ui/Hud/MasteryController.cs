using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMasteryDialog (UI id 0x4f1e, ms2/client/ms2/uimasterydialog.cpp): the game menu's mastery dialog. The main tabs are
/// 0 gathering, 1 manufacturing, 2 housing / pet taming, and 3 magic scroll. Each main tab has sub-tabs; a sub-tab shows
/// the level control (grade bar and the grade rewards) and the list of recipes or housing categories, and a click on a row
/// opens the recipe or furniture page. The craft box asks for the count, then each craft is a cast of the casting bar that
/// ends in a Mastery packet (mode 2) or EnchantScroll (mode 4).
/// </summary>
/// <remarks>
/// Main tab 2 (FUN_140eb2460 @0x140eb2460, FUN_140eb24a0, UpdateHousingList @0x140eb2d10, FUN_140eb3010 @0x140eb3010):
/// slot 8 is housing mastery (grade bar, interior bonus categories, furniture grid with unlock/sort and "housingSlot" tooltip);
/// slot 9 (feature 0x8d) is pet taming mastery (type 0xb recipes and crafting).
/// Main tab 3 (UpdateMagicScrollList @0x140eb3460, UpdateMagicScrollPage @0x140eb4210, CraftMagicScroll @0x140eb5e60): the sub-tabs
/// are the enchant, restore, fracto and protected scroll recipe types; the slot and grade filters (onChangeFilter) pick the
/// recipes of CEnchantScrollTable; a craft sends EnchantScroll mode 4 per cast (OnCastingFinished @0x140eaf840).
/// A production recipe's state text in a house field starts with "my home" or "other's home" for types 5 and 6
/// (<see cref="HomeField"/>, <see cref="MyHome"/>). OnMastery mode 0 refreshes homemade cube loop sounds for types 5 and 6
/// (CFunctionCubeService::FUN_141232260, functioncubeobject.cpp:2925) and redoes the field's category 6 objects' state effects
/// for the production types (<see cref="MasteryEvents.OnExpChanged"/>).
/// The mode 1/2 item lists go to the reward notice (UIRewardNotify 0x4e5d, <see cref="RewardNotifyController.ShowMasteryItems"/>).
/// Mode 0's fishing, instrument and pet taming chat lines are <see cref="MasteryEvents.OnExpNotice"/> (the pet taming
/// line asks the "PetMastery" game event's rates, <see cref="GameRuleSales"/>). The client's OnMastery returns early without a
/// local player; the live session raises these messages only with the own user block (LiveSession.MasteryReceived).
/// </remarks>
public sealed class MasteryController : UiController, IMessageBoxListener, ICastingEventListener
{
    public override string TypeName => "MasteryDialog";           // GetTypeName (@0x140eae470)
    public override string Movie => "uimasterydialog";
    protected override bool TweenEnabled => true;   // UIMasteryDialog ctor: SetTweenEnabled(1) (uimasterydialog.cpp:357)
    protected override string EntityMethod => "setPage";

    /// <summary>The recipe list's row height (SetIntMember("rowHeight", 0x4c), FUN_140eb0da0:821).</summary>
    public const int ListRowHeight = 0x4c;

    /// <summary>Unk_MasteryCraft::m_nType: 0 a recipe craft (Mastery mode 2, the client's IsMagicScroll), 1 a magic scroll craft
    /// (EnchantScroll mode 4, its IsManufacturing).</summary>
    public const int CraftRecipe = 0, CraftScroll = 1;

    /// <summary>Unk_MasteryResult (masterymanager.cpp): why a craft may not run. FUN_140b6d470's values: 1 the mastery is
    /// below the recipe's, 3 none of its required quests is in progress, 2 the mesos are short (DAT_143ab2898), 4 an
    /// ingredient is short, 5 no player.</summary>
    public enum CraftBlock { None = 0, Mastery = 1, Meso = 2, Quest = 3, Item = 4, NoPlayer = 5 }

    public MasteryRecipeTable Table = MasteryRecipeTable.Empty;
    public MasteryData Data = new();
    /// <summary>The casting bar (UI 0x4e72) the crafts run on.</summary>
    public CastingBarController CastingBar;
    /// <summary>CItemInventory counts: by item id (FUN_140a5f180) and by string tag (GetItemCountByTag).</summary>
    public Func<int, int> ItemCount = _ => 0;
    public Func<int, int> ItemCountByTag = _ => 0;
    /// <summary>The bag count of an item of one rank (FUN_140a5f180(id, rank)); 0 counts every rank. The scroll recipes count by rank.</summary>
    public Func<int, int, int> ItemCountRank = (_, _) => 0;
    /// <summary>FUN_140b6d330's quest test: the quest is in progress.</summary>
    public Func<uint, bool> IsQuestActive = _ => false;
    /// <summary>CubeMapInformationService::FUN_1410d2f10 (cubemapinformationservice_3.cpp:1153): the field is a house map
    /// (CFieldData::FUN_140374410, map type 3).</summary>
    public Func<bool> HomeField = () => false;
    /// <summary>CubeMapInformationService::FUN_1410d5640 (cubemapinformationservice_3.cpp:1186): a house map, the service's f330
    /// is not 1 and its owner is the own account.</summary>
    public Func<bool> MyHome = () => false;
    /// <summary>The house is the own account's for the success rate (server MasteryManager.GatherSuccessRate:
    /// homeField.OwnerId == session.AccountId, myHome 1); false only inside another player's house. Unlike
    /// <see cref="MyHome"/> it ignores the f330 (PlotMode 1) test, which decides only the home word.</summary>
    public Func<bool> RateMyHome = () => true;
    /// <summary>The habitat text's world map link (CMasteryReceipe::HabitatText).</summary>
    public Func<long, string, string> WorldMapLink = (_, name) => name;
    /// <summary>The debug mode flag (IsDebugMode) the page shows the debug button for.</summary>
    public Func<bool> IsDebugMode = () => false;
    /// <summary>CEquipment::GetAbilityRate(type) (uimasterydialog.cpp:1640-1654, :1739-1751): production reward count
    /// (types 3-6 -> abilities 0x43, 0x47, 0x44, 0x48) and manufacturing mastery points (types 7-10 -> 0x45, 0x46, 0x49, 0x4a).</summary>
    public Func<int, float> AbilityRate = _ => 0f;
    /// <summary>ShowSystemNotice(text, 1, 1) (FUN_1412751f0): the craft result's notice, also a chat line.</summary>
    public Action<string> Notice;
    /// <summary>The count the box's text input holds (GetInputText @0x141a04da0); "" without the box's movie.</summary>
    public Func<MessageBoxData, string> CountInput = box => MessageBoxQueue.Layer?.InputText(box) ?? "";

    /// <summary>Unk_MasteryCraft's state (m_craft) for the tests: a craft is cast only once its total is set.</summary>
    public (int Type, int Total, int Done, bool Pending) CraftState => (craft.Type, craft.Total, craft.Done, craft.Pending != 0);

    /// <summary>Mastery mode 1 with the reward id (<see cref="Ms2.Net.Packets.MasteryRewardRequest"/>).</summary>
    public event Action<int> SendReward;
    /// <summary>RequestCube 0x29 with the housing grade (<see cref="Ms2.Net.Packets.HousingGradeRewardRequest"/>): main tab 2's
    /// housing sub-tab.</summary>
    public event Action<byte> SendHousingReward;
    /// <summary>FUN_140930e10: the housing grades with a reward to claim (<see cref="HousingState.ClaimableGrades"/>), 0 without a
    /// local player.</summary>
    public Func<int> HousingClaimable = () => 0;
    /// <summary>CMasteryInteriorTable for main tab 2 housing grade bar (FUN_140eb24a0 @0x140eb24a0).</summary>
    public Func<Ms2.Formats.World.MasteryInteriorTable> MasteryInterior = () => null;
    /// <summary>The player's housing state (grade, exp, rewarded grades) for main tab 2.</summary>
    public Func<HousingState> Housing = () => null;
    /// <summary>CItemDataTable::GetHousingByCategory for main tab 2 furniture page (FUN_140eb3010 @0x140eb3010).</summary>
    public Func<Ms2.Formats.World.HousingTable> HousingItems = () => null;
    /// <summary>DAT_143ab2e20.FindItemById (uimasterydialog.cpp:1036): player owns the furniture item.</summary>
    public Func<int, bool> HasOwnedFurniture = _ => false;
    /// <summary>Owned furniture item ids for GMS2 per-item category lookup (optional).</summary>
    public Func<IEnumerable<int>> OwnedFurnitureIds = () => Array.Empty<int>();
    /// <summary>CAchieveManager::IsGradeCleared (uimasterydialog.cpp:1940): trophy unlock check.</summary>
    public Func<int, int, bool> IsAchieveGradeCleared = (_, _) => false;
    /// <summary>Mastery mode 2 with the recipe id (<see cref="Ms2.Net.Packets.MasteryCraftRequest"/>).</summary>
    public event Action<int> SendCraft;
    /// <summary>EnchantScroll mode 4 with the recipe id (<see cref="Ms2.Net.Packets.EnchantScrollCraftRequest"/>).</summary>
    public event Action<int> SendScrollCraft;
    /// <summary>The chat input the debug button runs (UIMessengerBrowser::FUN_141a25770).</summary>
    public event Action<string> SendChatCommand;

    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    // ---- state ----------------------------------------------------------------------------------------------------

    const int Slots = 0xf;
    readonly int[] selectedIndex = new int[Slots];     // m_268: the selected list row per slot
    readonly int[] scroll = new int[Slots];            // m_scroll
    readonly int[] lastSelected = new int[4];          // m_lastSelectedIndex: the sub-tab per main tab
    readonly uint[] typeValue = new uint[12];          // m_310: the exp last shown per type
    int mainTab;                                       // m_nMainTab
    int scrollSlotSel, scrollGradeSel;                 // m_308, m_30c: the filters at the last scroll list
    int selected;                                      // m_nSelected: the recipe on the page
    int pendingSub, pendingList;                       // m_nPendingSub, m_nPendingList
    bool restoring;                                    // m_304
    readonly Craft craft = new();

    ItemSlotBinder reward, require, mastery;

    /// <summary>Unk_MasteryCraft: the craft in progress. A craft has a total once the count was entered.</summary>
    sealed class Craft
    {
        public int Type = 2, Total, Done, Id, Pending;
        public void Reset() { Type = 2; Total = 0; Done = 0; Id = 0; Pending = 0; }
        public bool HasTotal => Total != 0;
    }

    Func<int, Items.ItemData> ItemData => id => Manager.Tables.Items.Get(id);

    /// <summary>
    /// The model the CMasteryManager side reads before the dialog's movie is loaded (the game menu's count, FUN_141938ae0(0x4f1e)):
    /// the HUD's, whose player is WorldService::GetLocalPlayer. Once the movie is loaded it is the host's model. Read on every
    /// use: a HUD relayout builds a new model.
    /// </summary>
    public Func<UiModel> World { get; init; }
    UiModel Manager => Host?.Model ?? World?.Invoke();

    ItemSlotBinder Reward => reward ??= new ItemSlotBinder(Model, "MasteryDialog_Reward") { IconType = 0x11 };
    ItemSlotBinder Require => require ??= new ItemSlotBinder(Model, "MasteryDialog_Require") { IconType = 1 };
    ItemSlotBinder Mastery => mastery ??= new ItemSlotBinder(Model, "MasteryDialog_Mastery") { IconType = 0x11 };

    string Common(string key) => Model.Tables.Common(key) ?? "";

    // ---- lifecycle ------------------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_67 (@0x140eae520), the close: the cast bar cancelled while a craft has its total (FUN_1418e1390), the craft
    /// reset, the three binders cleared, the selection forgotten; then the movie's remembered sub-tabs (the
    /// m_lastSelectedIndex array, an int each, 0 for a non-int) and main tab read back for the next open.
    /// </summary>
    public override void Close()
    {
        if (!IsClosed && Host?.Entity != null)
        {
            if (craft.HasTotal) CastingBar?.Cancel();
            craft.Reset();
            reward?.Clear(); require?.Clear(); mastery?.Clear();
            selected = 0;
            if (Host.Get(Host.Entity, "m_lastSelectedIndex") is Ms2.Avm2.AsArray last)
                for (int i = 0; i < lastSelected.Length; i++)
                {
                    object v = i < last.Items.Count ? last.Items[i] : null;
                    lastSelected[i] = v is int n ? n : 0;            // Value::IsInt (FUN_140ebb1e0), else 0
                }
            if (Host.Child("m_mainTab") is { } tab) mainTab = Rt.ToInt32(Host.Get(tab, "selectedIndex"));
        }
        base.Close();
    }

    /// <summary>
    /// OnLoadComplete (@0x140eae8a0): UIDialog's, the web guide button hidden, the remembered sub-tabs handed to the movie
    /// (m_lastSelectedIndex), the main tab selected, the magic scroll tab hidden without feature 0x5a, the tab marks. The
    /// close button is the movie's own (m_close's click runs its onCloseDialog, which ends in OnEndClose); the client
    /// never binds it here.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        Host.Set(Host.Entity, "m_lastSelectedIndex", lastSelected.Select(i => (object)i).ToList());
        if (Host.Child("m_magicScrollControl") is { } scrollControl)
            Host.Invoke(scrollControl, "setSelectedSlotIndex", DefaultWeaponSlot() - 1);
        if (Host.Child("m_mainTab") is { } tab) Host.Invoke(tab, "setSelectedButtonByIndex", mainTab);
        if (!Model.IsFeatureEnabled(0x5a) && Host.Child("m_magicScroll") is { } scrollTab) Host.Set(scrollTab, "visible", false);
        UpdateMainTabRewards();
    }

    /// <summary>SetMainTab (@0x140eafde0 neighbour): the tab the next open selects.</summary>
    public void SetMainTab(int tab) => mainTab = tab;

    // ---- the tabs -------------------------------------------------------------------------------------------------

    /// <summary>GetMainTabIndex (uimasterydialog.cpp:1262): -1 without the movie or its m_mainTab, else the bar's
    /// selectedIndex. The guide's MasteryMainTabIndex asks it.</summary>
    public int MainTabIndex() =>
        Host?.Entity == null || Host.Child("m_mainTab") is not { } t ? -1 : Rt.ToInt32(Host.Get(t, "selectedIndex"));

    /// <summary>GetSubTabIndex: the same over m_subTab. The guide's MasterySubTabIndex asks it.</summary>
    public int SubTabIndex() =>
        Host?.Entity == null || Host.Child("m_subTab") is not { } t ? -1 : Rt.ToInt32(Host.Get(t, "selectedIndex"));

    /// <summary>FUN_140eb86b0 (@0x140eb86b0): the slot of the selected sub-tab; 0xe for none.</summary>
    int CurrentSlot()
    {
        int tab = MainTabIndex(), sub = SubTabIndex();
        if (sub < 0) return 0xe;
        var slots = new List<int>();
        switch (tab)
        {
            case 0: slots.Add(0); slots.Add(1); if (Model.IsFeatureEnabled(0x59)) { slots.Add(2); slots.Add(3); } break;
            case 1: slots.Add(5); slots.Add(4); if (Model.IsFeatureEnabled(0x59)) { slots.Add(6); slots.Add(7); } break;
            case 2: slots.Add(8); if (Model.IsFeatureEnabled(0x8d)) slots.Add(9); break;
            case 3:
                if (Model.IsFeatureEnabled(0x5a))
                {
                    if (Model.IsFeatureEnabled(0x7c)) slots.Add(10);
                    if (Model.IsFeatureEnabled(0x7d)) slots.Add(0xb);
                    if (Model.IsFeatureEnabled(0x7e)) slots.Add(0xc);
                    if (Model.IsFeatureEnabled(0x7f)) slots.Add(0xd);
                }
                break;
        }
        return sub < slots.Count ? slots[sub] : 0xe;
    }

    /// <summary>GetTypeForSlot (@0x140eb89e0).</summary>
    public static int TypeForSlot(int slot) => slot switch
    {
        0 => 3, 1 => 5, 2 => 4, 3 => 6, 4 => 8, 5 => 7, 6 => 9, 7 => 10, 9 => 0xb, _ => 0,
    };

    /// <summary>FUN_140eb8a90: the type of the selected sub-tab.</summary>
    int CurrentType() => TypeForSlot(CurrentSlot());

    /// <summary>GetMasteryTabName (@0x140eb7c50): the type's name, with the claimable reward count when there is one.</summary>
    string MasteryTabName(int type)
    {
        string name = MasteryRecipeTable.TypeName(type, Common);
        int n = ClaimableRewardLevels(type);
        return n != 0 ? ClientFormat.Format(Common("s_mastery_subtab_mastery_name_and_reward"), name, n) : name;
    }

    /// <summary>CMasteryManager::HasRewards @0x140b6d250 (masterymanager.cpp:111): the grade has rewards for the local player's
    /// job group; false without a local player.</summary>
    bool HasRewards(int type, int level) =>
        Manager is { HasLocalPlayer: true } m
        && Table.Rewards(MasteryRecipeTable.MakeID(type, level), m.Player.JobGroup, ItemData).Count > 0;

    /// <summary>CMasteryManager::CountClaimableRewardLevels @0x140b6d140 (masterymanager.cpp:87): the grades reached whose rewards
    /// were not received; 0 without a local player (GetLocalPlayer null), which is also the case with no model at all.</summary>
    public int ClaimableRewardLevels(int type)
    {
        if (Manager is not { HasLocalPlayer: true }) return 0;
        int n = 0;
        uint exp = Data.Get(type);
        for (int level = 1; level <= Table.MaxGrade(type); level++)
        {
            if (exp < Table.Value(type, level)) continue;
            if (Data.Received.TryGetValue((uint)MasteryRecipeTable.MakeID(type, level), out var got) && got != 0) continue;
            if (HasRewards(type, level)) n++;
        }
        return n;
    }

    /// <summary>CMasteryManager::GetTotalClaimableRewardLevels (masterymanager.cpp:78) + FUN_140930e10 housing grades
    /// (uigamemenudialog.cpp FUN_141938ae0(0x4f1e)): 0 without a local player.</summary>
    public int TotalClaimableRewardLevels()
    {
        if (Manager is not { HasLocalPlayer: true }) return 0;
        int n = HousingClaimable();
        for (int type = 0; type < 12; type++) n += ClaimableRewardLevels(type);
        return n;
    }

    /// <summary>
    /// UpdateSubTabs (@0x140eafde0): once the movie is loaded, the sub-tab bar emptied and one label per mastery type of the
    /// main tab (the second pair with feature 0x59); tab 2 the housing label (GetHousingTabName @0x140eb7d40) and, with
    /// feature 0x8d, type 0xb's. Tab 3 (needs feature 0x5a) has one per scroll kind its feature (0x7c to 0x7f) enables.
    /// </summary>
    public void UpdateSubTabs()
    {
        if (Host?.Entity == null || Host.Child("m_subTab") is not { } bar) return;
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        void Add(string label) => Host.Invoke(dp, "push", Host.Obj(("label", label)));
        bool more = Model.IsFeatureEnabled(0x59);
        switch (MainTabIndex())
        {
            case 0:
                Add(MasteryTabName(3)); Add(MasteryTabName(5));
                if (more) { Add(MasteryTabName(4)); Add(MasteryTabName(6)); }
                break;
            case 1:
                Add(MasteryTabName(7)); Add(MasteryTabName(8));
                if (more) { Add(MasteryTabName(9)); Add(MasteryTabName(10)); }
                break;
            case 2:
                Add(HousingTabName());
                if (Model.IsFeatureEnabled(0x8d)) Add(MasteryTabName(0xb));
                break;
            case 3:
                if (!Model.IsFeatureEnabled(0x5a)) break;
                if (Model.IsFeatureEnabled(0x7c)) Add(Common("s_mastery_magicscroll_enchant_scroll_tab"));
                if (Model.IsFeatureEnabled(0x7d)) Add(Common("s_mastery_magicscroll_restore_scroll_tab"));
                if (Model.IsFeatureEnabled(0x7e)) Add(Common("s_mastery_magicscroll_fracto_scroll_tab"));
                if (Model.IsFeatureEnabled(0x7f)) Add(Common("s_mastery_magicscroll_protected_scroll_tab"));
                break;
        }
        Host.Set(bar, "dataProvider", dp);
        Host.Invoke(bar, "validateNow");
    }

    /// <summary>GetHousingTabName (@0x140eb7d40): s_mastery_housing, with the claimable housing grade count when there is one.</summary>
    string HousingTabName()
    {
        string name = Common("s_mastery_housing");
        int n = HousingClaimable();
        return n != 0 ? ClientFormat.Format(Common("s_mastery_subtab_mastery_name_and_reward"), name, n) : name;
    }

    /// <summary>FUN_140eb7e30 (@0x140eb7e30): the red dot of each main tab (a reward to claim).</summary>
    public void UpdateMainTabRewards()
    {
        if (Host?.Entity == null) return;
        bool more = Model.IsFeatureEnabled(0x59);
        int a = ClaimableRewardLevels(3) + ClaimableRewardLevels(5) + (more ? ClaimableRewardLevels(4) + ClaimableRewardLevels(6) : 0);
        Host.Invoke("setMainTabReward", 0, a > 0);
        int b = ClaimableRewardLevels(7) + ClaimableRewardLevels(8) + (more ? ClaimableRewardLevels(9) + ClaimableRewardLevels(10) : 0);
        Host.Invoke("setMainTabReward", 1, b > 0);
        int c = HousingClaimable() + (Model.IsFeatureEnabled(0x8d) ? ClaimableRewardLevels(0xb) : 0);
        Host.Invoke("setMainTabReward", 2, c > 0);
        Host.Invoke("setMainTabReward", 3, false);
    }

    /// <summary>FUN_140eb4c10 (@0x140eb4c10): a mastery changed (OnMastery): the tabs redone on request, the page refreshed in the next frame.</summary>
    public void OnMasteryChanged(int type, bool refreshTabs)
    {
        if (Host?.Entity != null && refreshTabs)
        {
            UpdateSubTabs();
            UpdateMainTabRewards();
        }
        if (type == CurrentType()) SetPendingSub(type);
    }

    /// <summary>FUN_140eb4be0 (@0x140eb4be0): the sub-tabs and the main tab marks redone, no pending refresh (a reward was
    /// received, OnMastery mode 1).</summary>
    public void UpdateSubTabsAndRewards()
    {
        if (Host?.Entity == null) return;
        UpdateSubTabs();
        UpdateMainTabRewards();
    }

    /// <summary>SetPendingSub (@0x140eb5260): ignored while closed or for another sub-tab's type.</summary>
    public void SetPendingSub(int type)
    {
        if (IsClosed || CurrentType() != type) return;
        pendingSub = type;
    }

    /// <summary>Refreshes the open production sub-tab (types 3..6) when daily gather counts (g_143ab3150) change,
    /// e.g. UserEnv mode 8 at login or daily reset (scenestategame.cpp:4469-4478).</summary>
    public void RefreshProductionSub()
    {
        if (IsClosed) return;
        int type = CurrentType();
        if (MasteryRecipeTable.IsProductionType(type)) pendingSub = type;
    }

    /// <summary>SetPendingList (@0x140eb52c0).</summary>
    public void SetPendingList(int type)
    {
        if (IsClosed || CurrentType() != type) return;
        pendingList = type;
    }

    /// <summary>FUN_140eb6660 (the item-event listener): a changed item the tab-1 recipes use refreshes the list in the next frame (-1: an unknown item).</summary>
    public void OnItemChanged(int itemId)
    {
        int tab = MainTabIndex();
        if (tab == 3)
        {
            // the selected scroll recipe uses the item, by its string tag (HasStringTag) or its id (FUN_140eb6660); the bag event
            // of a gone item has none: -1 counts
            if (!Model.IsFeatureEnabled(0x5a) || Model.Tables.EnchantScrolls.FindRecipe(selected) is not { } rec) return;
            if (itemId < 0 || ScrollUsesItem(rec, itemId, ItemData)) UpdateMagicScrollPage(selected);
            return;
        }
        if (tab != 1) return;
        int type = CurrentType();
        if (itemId < 0 || Table.HasTypeIngredient(type, itemId, ItemData)) SetPendingList(type);   // < 0: the item is gone, unknown
    }

    /// <summary>OnDamagedMyPC (@0x140eb5320): a hit (negative total damage) cancels the craft.</summary>
    public void OnDamaged(long totalDamage)
    {
        if (totalDamage < 0) CancelCraft();
    }

    // ---- the movie's calls ----------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_28 (@0x140eaf090), after UIDialog's: onSelectCategory (sub-tabs), onSelectMastery (type), onSelectList (recipe),
    /// onReceiveItem (tabs 0 and 1: Mastery mode 1; tab 2: RequestCube 0x29 for the housing sub-tab, Mastery mode 1 for type 0xb), onCraftOk (tab 1: the craft box), onDebug (the chat command),
    /// onScrollPosition.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        bool any = args is { Length: > 0 };
        if (Is("onSelectCategory")) { if (any) UpdateSubTabs(); return true; }
        if (Is("onSelectMastery"))
        {
            if (!any) return true;
            switch (MainTabIndex())
            {
                case 0 or 1: SelectMastery(CurrentType(), false); break;
                case 2:
                    if (CurrentSlot() == 8) UpdateHousing();
                    else if (CurrentSlot() == 9) SelectMastery(CurrentType(), false);   // type 0xb (pet taming)
                    break;
                case 3: UpdateMagicScrollList(); break;
            }
            return true;
        }
        if (Is("onSelectList")) { if (any) OnSelectList(Rt.ToInt32(args[0])); return true; }
        if (Is("onReceiveItem"))
        {
            if (!any) return true;
            switch (MainTabIndex())
            {
                case 0 or 1: SendReward?.Invoke((int)Rt.ToUint32(args[0])); break;
                case 2 when CurrentSlot() == 8: SendHousingReward?.Invoke((byte)Rt.ToInt32(args[0])); break;
                case 2 when CurrentSlot() == 9: SendReward?.Invoke((int)Rt.ToUint32(args[0])); break;
            }
            return true;
        }
        if (Is("onCraftOk"))
        {
            if (!any) return true;
            int id = Rt.ToInt32(args[0]);
            if (MainTabIndex() is 1 or 2) OpenCraftBox(id);       // uimasterydialog.cpp:536-541 (FUN_140eb55e0 / FUN_140eb5e30)
            else if (MainTabIndex() == 3) CraftMagicScroll(id);
            return true;
        }
        if (Is("onDebug"))
        {
            if (any && MainTabIndex() == 1) SendChatCommand?.Invoke($"/ManufacturingMastery {Rt.ToInt32(args[0])} ");
            else if (any && MainTabIndex() == 3) SendChatCommand?.Invoke($"/ManufacturingMastery {Rt.ToInt32(args[0])} magicscroll");
            return false;
        }
        if (Is("onChangeFilter")) { UpdateMagicScrollList(); return false; }
        if (Is("onScrollPosition"))
        {
            if (restoring) return true;
            if (any) scroll[CurrentSlot()] = Rt.ToInt32(args[0]);
            return true;
        }
        return false;
    }

    /// <summary>vfunc_49 (@0x140eaed30, uimasterydialog.cpp:445-476), after UIObject's: "housingSlot" (flags 8, align 7)
    /// and "masteryRecipe" on main tab 1 (flags 0x800, align 7).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: > 1 } || !Model.HasLocalPlayer) return null;
        string kind = Rt.ToString(args[0]);
        if (kind == "housingSlot")
        {
            int itemId = (int)Rt.ToUint32(args[1]);
            int rank = ItemTooltip.ItemRank(Model.Tables.Items, itemId);
            var item = Item.CreatePlain(Model.Tables.Items, itemId, rank);
            if (item == null) return null;
            var tip = new ItemTooltip(Model, 8);
            if (!tip.Fill(item)) return null;
            tip.Data.SetTooltipAlign(7);
            return tip.Data;
        }
        if (kind == "masteryRecipe")
        {
            if (MainTabIndex() != 1) return null;
            if (Table.FirstItem(Rt.ToInt32(args[1])) is not { } first) return null;
            var item = Item.CreatePlain(Model.Tables.Items, first.ItemId, first.Rank);
            if (item == null) return null;
            var tip = new ItemTooltip(Model, 0x800);
            if (!tip.Fill(item)) return null;
            tip.Data.SetTooltipAlign(7);
            return tip.Data;
        }
        return null;
    }

    // ---- level control, list and page -----------------------------------------------------------------------------

    /// <summary>FUN_140eb05b0: the level control and the list of the selected sub-tab's type, when it is <paramref name="type"/>.</summary>
    void SelectMastery(int type, bool keep)
    {
        if (CurrentType() != type) return;
        UpdateLevelControl(type, keep);
        UpdateList(type, keep);
    }

    /// <summary>FUN_140eb0540: the page's binders cleared and the page removed.</summary>
    void ClearPage()
    {
        Reward.Clear(); Require.Clear();
        Host.Invoke("removePage");
    }

    /// <summary>FUN_140eb0610 (@0x140eb0610): the grade bar (setPcGrade, setPC) and, when the grade changed or not kept, the grade rewards.</summary>
    void UpdateLevelControl(int type, bool keep)
    {
        if (!Model.HasLocalPlayer || Host.Child("m_levelControl") is not { } level) return;
        uint old = typeValue[type], now = Data.Get(type);
        int grade = Table.Grade(type, now);
        bool max = grade == Table.MaxGrade(type);
        uint baseValue = Table.Value(type, grade), next = Table.Value(type, grade + 1);
        bool changed = now != old, gradeChanged = false;
        if (changed)
        {
            typeValue[type] = now;
            gradeChanged = grade != Table.Grade(type, old);
        }
        if (!keep || changed)
        {
            string text = ClientFormat.Format("{0} {1}", MasteryRecipeTable.TypeName(type, Common), MasteryRecipeTable.GradeName(grade, Common));
            Host.Invoke(level, "setPcGrade", (int)(now - baseValue), (int)(next - baseValue), text, max);
            if (Host.Get(level, "m_guideBar") is { } guide && !Rt.IsNullish(guide)) Host.Invoke(guide, "setPC", now);
        }
        if (!keep || gradeChanged)
        {
            Mastery.Clear();
            Host.Invoke(level, "removeGradeAll");
            var arr = new List<object>();
            for (int i = 1; i <= Table.MaxGrade(type); i++) arr.Add(GradeObject(type, i));
            Host.Invoke(level, "setGrade", arr, now);
        }
    }

    /// <summary>FUN_140eb6920 (@0x140eb6920): one grade of the level control.</summary>
    object GradeObject(int type, int index)
    {
        uint need = Table.Value(type, index);
        int id = MasteryRecipeTable.MakeID(type, index);
        bool got = Data.Received.TryGetValue((uint)id, out var flag) && flag != 0;
        string state = got || !HasRewards(type, index) ? "inactive" : Data.Get(type) >= need ? "active" : "lock";
        var fields = new List<(string, object)>
        {
            ("id", (uint)id), ("level", need), ("levelStr", MasteryRecipeTable.GradeName(index, Common)), ("state", state),
        };
        var items = Table.Rewards(id, Pc.JobGroup, ItemData);
        if (items.Count > 0) fields.Add(("binding", Mastery.BindNewItem(items[0].ItemId, items[0].Rank, items[0].Count)));
        return Host.Obj(fields.ToArray());
    }

    /// <summary>AddLevelGuide (@0x140eb0bf0): a grade pushed into the guide bar (a reward was received).</summary>
    public void AddLevelGuide(int type, int index)
    {
        if (!Model.HasLocalPlayer || Host?.Entity == null || Host.Child("m_levelControl") is not { } level) return;
        if (Host.Get(level, "m_guideBar") is { } guide && !Rt.IsNullish(guide)) Host.Invoke(guide, "addLevelGuide", GradeObject(type, index));
    }

    /// <summary>FUN_140b6d330: a recipe shows with no required quest or with one of them in progress.</summary>
    bool RecipeVisible(MasteryRecipeTable.Recipe r)
    {
        if (r.RequireQuests.Count == 0) return true;
        foreach (var q in r.RequireQuests) if (IsQuestActive(q)) return true;
        return false;
    }

    object RecipeRow(MasteryRecipeTable.Recipe r, int type, uint mastery)
    {
        var fields = new List<(string, object)>
        {
            ("id", r.Id), ("name", Model.Tables.StringTableText(0x2f, r.Id)), ("state", RecipeStateText(r)),
            ("active", mastery >= r.RequireMastery && HasRequiredLevel(r)), ("icon", r.IconPath),
        };
        if (type == 0xb && r.Rewards.Count > 0) fields.Add(("grade", r.Rewards[0].Rank));
        return Host.Obj(fields.ToArray());
    }

    /// <summary>FUN_140eb0da0 (@0x140eb0da0): the recipe list of a type; kept, the rows are redone in place.</summary>
    void UpdateList(int type, bool keep)
    {
        if (!Model.HasLocalPlayer) return;
        uint mastery = Data.Get(type);
        if (Host.Child("m_objectList") is not { } list)
        {
            if (!keep) ClearPage();
            return;
        }
        var recipes = Table.Recipes(type);
        if (keep)
        {
            int selectedRow = Rt.ToInt32(Host.Get(list, "selectedIndex"));
            if (selectedRow < recipes.Count)
            {
                int first = Rt.ToInt32(Host.Get(list, "scrollPosition"));
                var dp = Host.Get(list, "dataProvider");
                int row = 0;
                foreach (var r in recipes)
                {
                    if (!RecipeVisible(r)) continue;
                    var o = RecipeRow(r, type, mastery);
                    Host.Set(dp, row.ToString(System.Globalization.CultureInfo.InvariantCulture), o);
                    if (row >= first && row <= first + 5) Host.Invoke(list, "setRendererData", row, o);
                    row++;
                }
            }
            Host.Invoke(list, "invalidate");
            return;
        }
        ClearPage();
        var data = Host.Get(list, "dataProvider");
        Host.Invoke(data, "cleanUp");
        Host.Set(list, "itemRendererName", "UIMasteryDialog_renderer_mastery");
        Host.Set(list, "rowHeight", ListRowHeight);
        foreach (var r in recipes)
        {
            if (!RecipeVisible(r)) continue;
            Host.Invoke(data, "push", RecipeRow(r, type, mastery));
        }
        RestoreListSelection();
    }

    /// <summary>RestoreListSelection (@0x140eb8b20): the slot's selected row and scroll position back; the scroll event is ignored meanwhile.</summary>
    void RestoreListSelection()
    {
        if (Host.Child("m_objectList") is not { } list) return;
        restoring = true;
        int slot = CurrentSlot();
        Host.Set(list, "selectedIndex", -1);
        Host.Invoke(list, "validateNow");
        Host.Set(list, "selectedIndex", selectedIndex[slot]);
        Host.Invoke(list, "validateNow");
        Host.Set(list, "scrollPosition", scroll[slot]);
        Host.Invoke(list, "validateNow");
        restoring = false;
    }

    /// <summary>OnSelectList (@0x140eb5450, uimasterydialog.cpp:1340-1360): recipe page on tabs 0/1 and tab 2 slot 9,
    /// furniture page on tab 2 slot 8, scroll page on tab 3; selection kept for the slot.</summary>
    void OnSelectList(int id)
    {
        switch (MainTabIndex())
        {
            case 0 or 1: UpdateRecipePage(id, false); break;
            case 2:
                if (CurrentSlot() == 8) UpdateHousingPage(id);
                else if (CurrentSlot() == 9) UpdateRecipePage(id, false);
                break;
            case 3: UpdateMagicScrollPage(id); break;
        }
        selected = id;
        if (Host.Child("m_objectList") is { } list) selectedIndex[CurrentSlot()] = Rt.ToInt32(Host.Get(list, "selectedIndex"));
    }

    // ---- housing tab (main tab 2, slot 8) -------------------------------------------------------------------------

    /// <summary>UIMasteryDialog::FUN_140eb2460 (@0x140eb2460, uimasterydialog.cpp:923-929): refreshes housing level control
    /// and category list when slot 8 is selected.</summary>
    public void UpdateHousing()
    {
        if (Host?.Entity == null || CurrentSlot() != 8) return;
        UpdateHousingLevelControl();
        UpdateHousingList();
    }

    /// <summary>UIMasteryDialog::FUN_140eb24a0 (@0x140eb24a0, uimasterydialog.cpp:932-981): populates m_levelControl with
    /// housing grades 1..MaxGrade, job-filtered reward bindings, and setPcGrade.</summary>
    void UpdateHousingLevelControl()
    {
        if (!Model.HasLocalPlayer || Host?.Entity == null || Host.Child("m_levelControl") is not { } level) return;
        var interior = MasteryInterior();
        var h = Housing();
        if (interior == null || h == null) return;
        Mastery.Clear();
        Host.Invoke(level, "removeGradeAll");
        ushort cur = h.Grade;
        int max = interior.MaxGrade;
        int sum = 0;
        ulong sumCur = 0;
        var rows = new List<object>();
        for (int g = 1; g <= max; g++)
        {
            var jobItems = new List<Ms2.Formats.World.MasteryInteriorTable.GradeItem>();
            foreach (var it in interior.Items(g))
                if (it.ItemId != 0 && ItemData((int)it.ItemId) is { } d && d.IsJobRecommended(Pc.JobGroup))
                    jobItems.Add(it);
            if (g != 1 && jobItems.Count == 0) continue;
            int add = (int)(interior.Value(g) ?? 0);
            sum += add;
            if (g <= cur) sumCur += (ulong)add;
            bool rewarded = h.RewardedGrades.Contains(g);
            string state = rewarded ? "inactive" : cur >= g ? "active" : "lock";
            var fields = new List<(string, object)>
            {
                ("id", g), ("level", (uint)sum), ("levelStr", ClientFormat.Format(Common("s_mastery_housing_grade"), g)),
                ("state", state),
            };
            if (jobItems.Count > 0)
            {
                var first = jobItems[0];
                fields.Add(("binding", Mastery.BindNewItem((int)first.ItemId, first.Rank, first.Count)));
            }
            rows.Add(Host.Obj(fields.ToArray()));
        }
        ulong curTotal = sumCur + (ulong)Math.Max(0L, h.Exp);
        Host.Invoke(level, "setGrade", rows, (double)curTotal, 0);
        string gradeText = ClientFormat.Format("{0} {1}", Common("s_mastery_housing"),
            ClientFormat.Format(Common("s_mastery_housing_grade"), (int)cur));
        if (cur >= max && max > 0)
        {
            Host.Invoke(level, "setPcGrade", 1, 1, gradeText, 1);
        }
        else if (interior.Value(cur + 1) is { } nextVal)
        {
            Host.Invoke(level, "setPcGrade", (double)Math.Max(0L, h.Exp), nextVal, gradeText, 0);
        }
    }

    /// <summary>UIMasteryDialog::UpdateHousingList (@0x140eb2d10, uimasterydialog.cpp:984-1012): lists bonus interior
    /// categories when feature 0xdb is enabled, using UIMasteryDialog_renderer_housing (rowHeight 0x39).</summary>
    void UpdateHousingList()
    {
        if (!Model.HasLocalPlayer || Host?.Entity == null) return;
        ClearPage();
        ushort cur = Housing()?.Grade ?? 0;
        if (Host.Child("m_objectList") is not { } list) return;
        var data = Host.Get(list, "dataProvider");
        Host.Invoke(data, "cleanUp");
        Host.Set(list, "itemRendererName", "UIMasteryDialog_renderer_housing");
        Host.Set(list, "rowHeight", 0x39);
        if (Model.IsFeatureEnabled(0xdb) && Model.Tables.CubeInteriors is { } interiors)
        {
            foreach (int key in interiors.BonusCategories)
            {
                ushort reqLv = interiors.RequireLevel(key) ?? 1;
                Host.Invoke(data, "push", Host.Obj(("id", (uint)key), ("level", (int)reqLv),
                    ("name", Model.Tables.UgcCubeCategoryName(key)), ("active", cur >= reqLv)));
            }
        }
        RestoreListSelection();
    }

    /// <summary>UIMasteryDialog::FUN_140eb3010 (@0x140eb3010, uimasterydialog.cpp:1015-1046): builds the furniture page for
    /// category <paramref name="categoryId"/>, sorted by <see cref="CompareHousingItems"/> and filtered by price/ownership.</summary>
    void UpdateHousingPage(int categoryId)
    {
        if (Host?.Entity == null) return;
        ClearPage();
        if (!Model.HasLocalPlayer) return;
        var interiors = Model.Tables.CubeInteriors;
        if (interiors == null || interiors.RequireLevel(categoryId) == null) return;
        var furn = HousingPageRows(categoryId);
        if (furn == null) return;
        var page = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var row in furn)
            Host.Invoke(page, "push", Host.Obj(("id", (uint)row.ItemId), ("icon", Model.Tables.Items.Get(row.ItemId).IconPath), ("lock", !IsHousingItemUnlocked(row))));
        Host.Invoke("setPage", page);
    }

    /// <summary>FUN_140eb3010's rows (uimasterydialog.cpp:1028-1040): GetHousingByCategory sorted by
    /// <see cref="CompareHousingItems"/>, an item without data skipped, an unpriced one kept only while the furnishing storage
    /// (DAT_143ab2e20) holds it; null without a housing table.</summary>
    public List<Ms2.Formats.World.HousingTable.Row> HousingPageRows(int categoryId)
    {
        var housingTable = HousingItems() ?? Model.Tables.Housing;
        if (housingTable == null) return null;
        var furn = housingTable.ByCategory(categoryId, OwnedFurnitureIds());
        furn.Sort(CompareHousingItems);
        furn.RemoveAll(row => Model.Tables.Items.Get(row.ItemId) == null || (!row.HasPrice && !HasOwnedFurniture(row.ItemId)));
        return furn;
    }

    /// <summary>IsHousingItemUnlocked (@0x140eb8cd0, uimasterydialog.cpp:1927-1941).</summary>
    public bool IsHousingItemUnlocked(Ms2.Formats.World.HousingTable.Row r)
    {
        if (r == null) return false;
        if (r.MoneyType == 3) return true;
        ushort grade = Housing()?.Grade ?? 0;
        if (grade < r.InteriorLevel) return false;
        if (Model?.Tables.CubeInteriors?.RequireLevel(r.CategoryIndex) is not { } reqLv) return false;
        if (grade < reqLv) return false;
        if (r.TrophyId == 0) return true;
        return IsAchieveGradeCleared((int)r.TrophyId, (int)r.TrophyLevel);
    }

    /// <summary>FUN_140eb8eb0 (@0x140eb8eb0, uimasterydialog.cpp:1944-1951): money type sort key.</summary>
    static int HousingMoneySortKey(Ms2.Formats.World.HousingTable.Row r) => r.MoneyType == 1 ? 1 : r.MoneyType == 3 ? 2 : 3;

    /// <summary>UIMasteryDialog::CompareHousingItems (@0x140eb8f40, uimasterydialog.cpp:1954-1969): unlocked before locked,
    /// then money type (1, 3, other), then ascending price.</summary>
    public int CompareHousingItems(Ms2.Formats.World.HousingTable.Row a, Ms2.Formats.World.HousingTable.Row b)
    {
        bool ua = IsHousingItemUnlocked(a), ub = IsHousingItemUnlocked(b);
        if (ua != ub) return ua ? -1 : 1;
        int ka = HousingMoneySortKey(a), kb = HousingMoneySortKey(b);
        if (ka != kb) return ka > kb ? 1 : -1;
        if (a.Price != b.Price) return a.Price > b.Price ? 1 : -1;
        return a.ItemId.CompareTo(b.ItemId);
    }

    bool HasRequiredLevel(MasteryRecipeTable.Recipe r) =>
        Model.HasLocalPlayer && (r.Level == 0 || (ushort)Pc.Level >= r.Level);

    uint MyMastery(int type) => Model.HasLocalPlayer ? Data.Get(type) : 0;

    uint IngredientNeed(MasteryRecipeTable.Recipe r, MasteryRecipeTable.Ingredient ing) =>
        MasteryRecipeTable.IsProductionType(r.Type) ? (uint)ing.Count
            : MasteryRecipeTable.LuaCraftRequireItemCount((uint)ing.Count, r.RequireMastery, MyMastery(r.Type));

    int Have(MasteryRecipeTable.Ingredient ing) => ing.Tag != 0 ? ItemCountByTag(ing.Tag) : ItemCount(ing.ItemId);

    static string IngredientCountText(Func<string, string> common, int have, uint need) =>
        ClientFormat.Format(common(have < need ? "s_common_cur_max_ingredient_lack" : "s_common_cur_max_ingredient"), (uint)have, need);

    /// <summary>CalcAdjustedItemCount (@0x140eb79b0, uimasterydialog.cpp:1627-1657): reward count scaled by the production
    /// equipment ability rate (types 3->0x43, 5->0x44, 4->0x47, 6->0x48), capped at +100%, via FUN_1406198a0.</summary>
    public int AdjustedCount(MasteryRecipeTable.Recipe r, MasteryRecipeTable.Reward rew)
    {
        int count = MasteryRecipeTable.IsProductionType(r.Type)
            ? (int)MasteryRecipeTable.LuaGatheringRewardItemCount((uint)rew.Count, r.RequireMastery, MyMastery(r.Type))
            : rew.Count;
        if (!Model.HasLocalPlayer) return count;
        int ability = YieldAbilityType(r.Type);
        float stat = ability != 0 ? AbilityRate(ability) : 0f;
        return ScaleByRate(count, 1f + MathF.Min(stat, 1f));
    }

    /// <summary>FUN_140eb8120 (@0x140eb8120, uimasterydialog.cpp:1729-1754): mastery points scaled by the manufacturing
    /// equipment ability rate (types 7->0x45, 8->0x46, 9->0x49, 10->0x4a) via ScaleByRate (gamerule.cpp:366).</summary>
    public int RewardMasteryPoints(MasteryRecipeTable.Recipe r)
    {
        if (r == null || !Model.HasLocalPlayer) return 0;
        int value = Table.Factor(r.Id, Data.Get(r.Type));
        int ability = MasteryPointAbilityType(r.Type);
        float bonus = ability != 0 ? AbilityRate(ability) : 0f;
        return ScaleByRate(value, 1f + bonus);
    }

    /// <summary>SAType for CalcAdjustedItemCount (@0x140eb79b0): 3->0x43, 5->0x44, 4->0x47, 6->0x48.</summary>
    public static int YieldAbilityType(int masteryType) => masteryType switch { 3 => 0x43, 5 => 0x44, 4 => 0x47, 6 => 0x48, _ => 0 };
    /// <summary>SAType for FUN_140eb8120 (@0x140eb8120): 7->0x45, 8->0x46, 9->0x49, 10->0x4a.</summary>
    public static int MasteryPointAbilityType(int masteryType) => masteryType switch { 7 => 0x45, 8 => 0x46, 9 => 0x49, 10 => 0x4a, _ => 0 };
    /// <summary>FUN_1406198a0 (itemremakescrolldata.cpp:933) / ScaleByRate (gamerule.cpp:366): (int)(value * (double)rate + 1e-6).</summary>
    public static int ScaleByRate(int value, float rate) => (int)(value * (double)rate + 1e-6);

    /// <summary>UpdateRecipePage (@0x140eb1770): the page of a recipe; kept, only the ingredient counts are refreshed.</summary>
    void UpdateRecipePage(int id, bool keep)
    {
        if (Host?.Entity == null || !Model.HasLocalPlayer) return;
        if (keep)
        {
            if (Table.Find(id) is not { } rec) return;
            var fields = new List<(string, object)>();
            for (int i = 0; i < rec.Ingredients.Count; i++)
            {
                uint need = IngredientNeed(rec, rec.Ingredients[i]);
                fields.Add(($"require{i}", Host.Obj(("itemCnt", IngredientCountText(Common, Have(rec.Ingredients[i]), need)))));
            }
            Host.Invoke("refreshPage", Host.Obj(fields.ToArray()));
            return;
        }
        ClearPage();
        if (Table.Find(id) is not { } r) return;
        var page = new List<(string, object)>();
        bool canCraft = MyMastery(r.Type) >= r.RequireMastery && !craft.HasTotal;
        for (int i = 0; i < r.Rewards.Count; i++)
            page.Add(($"binding{i}", Reward.BindNewItem(r.Rewards[i].ItemId, r.Rewards[i].Rank, AdjustedCount(r, r.Rewards[i]))));
        bool enough = true;
        for (int i = 0; i < r.Ingredients.Count; i++)
        {
            var ing = r.Ingredients[i];
            uint need = IngredientNeed(r, ing);
            int have = Have(ing);
            if (have < need) enough = false;
            int rank = Model.Tables.Items.Get(ing.ItemId)?.Rank ?? 0;
            page.Add(($"require{i}", Host.Obj(("binding", Require.BindNewItem(ing.ItemId, rank, ing.Count)),
                ("itemCnt", IngredientCountText(Common, have, need)))));
        }
        page.Add(("id", id));
        page.Add(("name", Model.Tables.StringTableText(0x2f, id)));
        page.Add(("mastery", ClientFormat.Format(Common("s_mastery_reward_mastery"), (uint)RewardMasteryPoints(r))));
        page.Add(("desc", Model.Tables.StringTableText(0x30, id)));
        page.Add(("place", r.HabitatText(WorldMapLink)));
        page.Add(("icon", r.IconPath));
        page.Add(("meso", r.RequireMeso));
        page.Add(("enabled", canCraft && enough && HasRequiredLevel(r)));
        page.Add(("debug", IsDebugMode()));
        if (r.Type == 0xb && r.Rewards.Count > 0) page.Add(("grade", r.Rewards[0].Rank));
        Host.Invoke("setPage", Host.Obj(page.ToArray()));
    }

    /// <summary>The state texts of the first <paramref name="count"/> recipes of the type, as its list shows them (for a live check).</summary>
    public List<string> RecipeStateTexts(int type, int count) => Table.Recipes(type).Take(count).Select(RecipeStateText).ToList();

    /// <summary>GetRecipeStateText (@0x140eb71a0, uimasterydialog.cpp:1591): why the recipe is locked, else its success text
    /// (in a house field after the home word) or the craftable count.</summary>
    string RecipeStateText(MasteryRecipeTable.Recipe r)
    {
        string err = HasRequiredLevel(r) ? "" : ClientFormat.Format(Common("s_mastery_need_level"), (uint)r.Level);
        if (MyMastery(r.Type) < r.RequireMastery)
        {
            string grade = MasteryRecipeTable.GradeName(Table.Grade(r.Type, r.RequireMastery), Common);
            string need = ClientFormat.Format(Common("s_mastery_need_mastery"), grade);
            return err.Length != 0 ? ClientFormat.Format("{0}, {1}", err, need) : need;
        }
        if (err.Length > 0) return err;
        if (MasteryRecipeTable.IsProduction(r))
        {
            // Server MasteryManager.GatherSuccessRate scales limits by 0.2x when homeField.OwnerId != session.AccountId
            // (myHome = 0) for every recipe type; original client CLua::CalcGatheringObjectgSuccessProp (luautil.cpp:1116)
            // always passes 1. The rate follows the owner test (RateMyHome), the same one the marks use, so the dialog
            // shows the rate the server rolls; the home word below keeps the client's FUN_1410d5640 (MyHome).
            bool homeField = HomeField();
            bool myHome = !homeField || RateMyHome();
            string success = Table.SuccessDescription(r.Type, r.Id, true, Data.GatheringFor(r.Type, myHome), Common, myHome);
            if (!homeField) return success;
            // uimasterydialog.cpp:1609-1615: in a house field the text is "{0} {1}", the home word empty for the other types
            string home = r.Type is 5 or 6 ? Common(MyHome() ? "s_mastery_myhome" : "s_mastery_otherhome") : "";
            return ClientFormat.Format("{0} {1}", home, success);
        }
        int count = MaxCraftCount(r.Id);
        return ClientFormat.Format(Common(count == 1000 ? "s_mastery_manufacture_count_max" : "s_mastery_manufacture_count"), count);
    }

    /// <summary>GetMaxCraftCount (@0x140eb6d40) kind 1, a scroll recipe: 1000 at most, less by the mesos and by each ingredient
    /// (counted by its string tag, else by id and the item's rank); 0 for an unknown recipe.</summary>
    public int MaxScrollCraftCount(int id)
    {
        int max = 1000;
        if (Model.Tables.EnchantScrolls.FindRecipe(id) is not { } r) return 0;
        if (r.Meso != 0)
        {
            long byMeso = Pc.Mesos / r.Meso;
            if (byMeso < max) max = (int)byMeso;
        }
        foreach (var ing in r.Ingredients)
        {
            if (ing.Count == 0) continue;                 // the client divides without a zero test
            max = Math.Min(ScrollHave(ing) / ing.Count, max);
        }
        return max;
    }

    int ScrollHave(MasteryRecipeTable.Ingredient ing) =>
        ing.Tag != 0 ? ItemCountByTag(ing.Tag) : ItemCountRank(ing.ItemId, ItemTooltip.ItemRank(Model.Tables.Items, ing.ItemId));

    /// <summary>GetMaxCraftCount(kind, id): kind 0 a mastery recipe, 1 a scroll recipe.</summary>
    public int MaxCraftCount(int kind, int id) => kind == CraftScroll ? MaxScrollCraftCount(id) : MaxCraftCount(id);

    /// <summary>GetMaxCraftCount (@0x140eb6d40) for a recipe craft: 1000 at most, less by the mesos and by each ingredient.</summary>
    public int MaxCraftCount(int id)
    {
        int max = 1000;
        if (Table.Find(id) is not { } r) return 0;
        if (r.RequireMeso != 0)
        {
            long byMeso = Pc.Mesos / r.RequireMeso;
            if (byMeso < max) max = (int)byMeso;
        }
        foreach (var ing in r.Ingredients)
        {
            uint need = IngredientNeed(r, ing);
            // the client divides without a zero test (GetMaxCraftCount:1559, nCan = nHave / nNeed): a need of 0 cannot
            // happen for a real row (LuaCraftRequireItemCount returns its first argument, a recipe count >= 1), so this
            // skip only keeps C# from dividing by zero.
            if (need == 0) continue;
            max = Math.Min((int)(Have(ing) / need), max);
        }
        return max;
    }

    // ---- the magic scroll tab (main tab 3) ------------------------------------------------------------------------

    /// <summary>GetDefaultWeaponSlot (@0x140eb6870): the local player's job's defaultWeaponSlot; 0 without a player or job.</summary>
    int DefaultWeaponSlot() =>
        Manager is { HasLocalPlayer: true } m && m.Tables.Skills.Jobs.GetJobData(m.Player.JobGroup) is { } job ? job.DefaultWeaponSlot : 0;

    /// <summary>FUN_140eb8ac0 (@0x140eb8ac0): the recipe type of the selected sub-tab (slots 10 to 13 are 1 to 4), else 0.</summary>
    int ScrollRecipeType() => CurrentSlot() switch { 10 => 1, 0xb => 2, 0xc => 3, 0xd => 4, _ => 0 };

    /// <summary>The control's last slot (m_2f8: 6, or 10 with feature 0xd1).</summary>
    int ScrollSlotMax() => Model.IsFeatureEnabled(0xd1) ? 10 : 6;

    /// <summary>GetSelectedMagicScrollSlot (@0x140eb82e0): the control's slot index + 1 clamped to 0..m_2f8; 1 without the control.</summary>
    int SelectedScrollSlot()
    {
        if (Host?.Entity == null || Host.Child("m_magicScrollControl") is not { } ctrl) return 1;
        int slot = Rt.ToInt32(Host.Invoke(ctrl, "getSelectedSlotIndex")) + 1;
        return Math.Clamp(slot, 0, ScrollSlotMax());
    }

    /// <summary>GetSelectedMagicScrollGrade (@0x140eb8410): the control's grade index as the rank 4, 5 or 6; 0 for another index.</summary>
    int SelectedScrollGrade()
    {
        if (Host?.Entity == null || Host.Child("m_magicScrollControl") is not { } ctrl) return 0;
        return Rt.ToInt32(Host.Invoke(ctrl, "getSelectedGradeIndex")) switch { 0 => 4, 1 => 5, 2 => 6, _ => 0 };
    }

    string ScrollName(int id, int rank) =>
        $"<FONT color='#{Model.Tables.Items.TextColor(rank).ToString("x", System.Globalization.CultureInfo.InvariantCulture)}'>{Model.Tables.StringTableText(0x35, id)}</FONT>";

    string ScrollIcon(EnchantScrollRecipe r) => Model.Tables.Items.Get(r.Scroll.ItemId)?.IconPath ?? "";

    /// <summary>CompareEnchantScrollRecipes (@0x140eb9160): by the scroll's max level, then its grade; -1 when a scroll is unknown.</summary>
    int CompareScrollRecipes(EnchantScrollRecipe a, EnchantScrollRecipe b)
    {
        if (a.MaxLv == b.MaxLv)
        {
            var da = Model.Tables.EnchantScrolls.Find(a.ScrollId);
            var db = Model.Tables.EnchantScrolls.Find(b.ScrollId);
            if (da == null || db == null) return -1;
            return da.Grade < db.Grade ? -1 : 1;
        }
        return a.MaxLv < b.MaxLv ? -1 : 1;
    }

    /// <summary>UpdateMagicScrollList (@0x140eb3460): the filter control (the grade buttons by what the type has), the list of the
    /// recipes of the type, slot and grade; none shows a box whose OK restores the last filters.</summary>
    void UpdateMagicScrollList()
    {
        if (Host?.Entity == null || !Model.IsFeatureEnabled(0x5a)) return;
        int type = ScrollRecipeType();
        var scrolls = Model.Tables.EnchantScrolls;
        if (Host.Child("m_magicScrollControl") is { } ctrl)
        {
            if (Model.IsFeatureEnabled(0xd1)) Host.Invoke(ctrl, "setExpansion");
            bool g0 = scrolls.HasRecipe(type, 4), g1 = scrolls.HasRecipe(type, 5), g2 = scrolls.HasRecipe(type, 6);
            if (Host.Get(ctrl, "m_gradeGroup") is { } group && !Rt.IsNullish(group))
            {
                int sel = Rt.ToInt32(Host.Get(group, "selectedIndex"));
                if (!g1 && sel == 1) Host.Invoke(group, "setSelectedButtonByIndex", 0);
                if (!g2 && sel == 2) Host.Invoke(group, "setSelectedButtonByIndex", 0);
            }
            void Show(string name, bool on) { if (Host.Get(ctrl, name) is { } b && !Rt.IsNullish(b)) Host.SetVisible(b, on); }
            Show("m_grade00", g0); Show("m_grade01", g1); Show("m_grade02", g2);
        }
        if (Host.Child("m_objectList") is not { } list) return;
        var data = Host.Get(list, "dataProvider");
        Host.Invoke(data, "cleanUp");
        Host.Set(list, "itemRendererName", "UIMasteryDialog_renderer_mastery");
        Host.Set(list, "rowHeight", ListRowHeight);
        int grade = SelectedScrollGrade(), slot = SelectedScrollSlot();
        var recs = scrolls.FindRecipes(type, slot, grade);
        recs.Sort(CompareScrollRecipes);
        if (recs.Count == 0)
        {
            ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_mastery_magicscroll_no_recipe"), 0, OnRestoreScrollSelection));
            return;
        }
        foreach (var r in recs)
        {
            if (r.Slot != slot) continue;
            Host.Invoke(data, "push", Host.Obj(("id", r.Id), ("name", ScrollName(r.Id, r.Scroll.Rank)),
                ("state", ClientFormat.Format(Common("s_mastery_magicscroll_list_state"), (uint)r.MaxLv)),
                ("active", 1), ("icon", ScrollIcon(r)), ("grade", r.Scroll.Rank)));
        }
        if (Host.Child("m_magicScrollControl") is { } c2)
        {
            if (Host.Get(c2, "m_gradeGroup") is { } gg && !Rt.IsNullish(gg)) scrollGradeSel = Rt.ToInt32(Host.Get(gg, "selectedIndex"));
            if (Host.Get(c2, "m_slotGroup") is { } sg && !Rt.IsNullish(sg)) scrollSlotSel = Rt.ToInt32(Host.Get(sg, "selectedIndex"));
        }
        RestoreListSelection();
    }

    /// <summary>OnRestoreMagicScrollSelectionMsgBox (@0x140eb4e30): the OK puts the last slot and grade back and redoes the list.</summary>
    bool OnRestoreScrollSelection(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        if (Host?.Entity != null && Host.Child("m_magicScrollControl") is { } ctrl)
        {
            Host.Invoke(ctrl, "setSelectedSlotIndex", scrollSlotSel);
            Host.Invoke(ctrl, "setSelectedGradeIndex", scrollGradeSel);
        }
        UpdateMagicScrollList();
        return true;
    }

    /// <summary>UpdateMagicScrollPage (@0x140eb4210): the page of a scroll recipe: the scroll and the rewards, the ingredients with the
    /// counts (by tag, else by id), the meso, the craft button, and the weapon slot warning ("goto").</summary>
    void UpdateMagicScrollPage(int id)
    {
        if (Host?.Entity == null || !Model.IsFeatureEnabled(0x5a)) return;
        ClearPage();
        if (!Model.HasLocalPlayer) return;
        if (Model.Tables.EnchantScrolls.FindRecipe(id) is not { } r) return;
        var page = new List<(string, object)> { ("binding0", Reward.BindNewItem(r.Scroll.ItemId, r.Scroll.Rank, r.Scroll.Count)) };
        for (int i = 0; i < r.Rewards.Count; i++)
            page.Add(($"binding{i + 1}", Reward.BindNewItem(r.Rewards[i].ItemId, r.Rewards[i].Rank, r.Rewards[i].Count)));
        bool enough = true;
        for (int i = 0; i < r.Ingredients.Count; i++)
        {
            var ing = r.Ingredients[i];
            int have = ScrollHaveByIdOrTag(ing);
            if (have < ing.Count) enough = false;
            int rank = ItemTooltip.ItemRank(Model.Tables.Items, ing.ItemId);
            page.Add(($"require{i}", Host.Obj(("binding", Require.BindNewItem(ing.ItemId, rank, ing.Count)),
                ("itemCnt", IngredientCountText(Common, have, (uint)ing.Count)))));
        }
        bool warn = false;
        int slot = SelectedScrollSlot();
        if (slot is 1 or 2 or 3) warn = slot != DefaultWeaponSlot();
        page.Add(("id", id));
        page.Add(("name", ScrollName(id, r.Scroll.Rank)));
        page.Add(("icon", ScrollIcon(r)));
        page.Add(("grade", r.Scroll.Rank));
        page.Add(("meso", r.Meso));
        page.Add(("mastery", ClientFormat.Format(Common("s_mastery_magicscroll_list_state"), (uint)r.MaxLv)));
        page.Add(("enabled", enough && !craft.HasTotal));
        page.Add(("goto", warn ? "warn" : "normal"));
        page.Add(("debug", IsDebugMode()));
        Host.Invoke("setPage", Host.Obj(page.ToArray()));
    }

    /// <summary>UIMasteryDialog::FUN_140eb4ba0 (@0x140eb4ba0, uimasterydialog.cpp:1172-1177): called by CSceneStateGame::OnEnchantScroll
    /// mode 4 (scenestategame.cpp:8114) to refresh the currently selected magic scroll page when main tab 3 is active.</summary>
    public void RefreshMagicScrollPage()
    {
        if (MainTabIndex() != 3) return;
        UpdateMagicScrollPage(selected);
    }

    /// <summary>FUN_140eb6660's ingredient test: an ingredient whose string tag the item has, or whose id is the item's.</summary>
    public static bool ScrollUsesItem(EnchantScrollRecipe rec, int itemId, Func<int, Items.ItemData> item)
    {
        int tag = item(itemId) is { } d ? ItemTags.ByName(d.StringTag) : 0;
        foreach (var i in rec.Ingredients)
            if ((i.Tag != 0 && tag == i.Tag) || i.ItemId == itemId) return true;
        return false;
    }

    /// <summary>The page's count: by the string tag, else by the item id over every rank (FUN_140a5f7b0, FUN_140a5f180(id, 0)).</summary>
    int ScrollHaveByIdOrTag(MasteryRecipeTable.Ingredient ing) => ing.Tag != 0 ? ItemCountByTag(ing.Tag) : ItemCount(ing.ItemId);

    /// <summary>CraftMagicScroll (@0x140eb5e60): the craft button of a scroll recipe: short of mesos the notice 0x34; else the box (type
    /// 0x23) with the scroll, the ingredients and the count up to the craftable one; its answer is <see cref="OnScrollCraftConfirm"/>.</summary>
    public void CraftMagicScroll(int id)
    {
        if (Model.Tables.EnchantScrolls.FindRecipe(id) is not { } r) return;
        if (Pc.Mesos < r.Meso)
        {
            Notice?.Invoke(Model.Tables.Common(0x34) ?? "");
            return;
        }
        if (r.Scroll.ItemId == 0 && r.Rewards.Count == 0) return;
        var item = Item.CreatePlain(Model.Tables.Items, r.Scroll.ItemId, r.Scroll.Rank);
        if (item == null) return;
        var ingredients = r.Ingredients.Select(ing => (ing.ItemId, ItemTooltip.ItemRank(Model.Tables.Items, ing.ItemId), ing.Count)).ToList();
        var box = MessageBoxQueue.Create(0x23, Common("s_magicscroll_craft_messagebox_desc"), this, "");
        box.Append(r.Id);
        box.Title = Common("s_magicscroll_craft_messagebox_title");
        box.SetButtonLabels(Common("s_magicscroll_word_craft"), Common("s_word_cancel"), "");
        box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item) ?? "", 1, 1, MaxScrollCraftCount(r.Id), (int)r.Meso, 1,
            Model.Tables.Items.TextColor);
        box.EnterAllowed = false;
        box.SetRequiredItems(ingredients);
        box.Callback = OnScrollCraftConfirm;
        ShowBox(box);
    }

    /// <summary>OnMagicScrollCraftConfirm (@0x140eb4d40): the count typed starts the scroll craft, and the page is redone (the button off).</summary>
    bool OnScrollCraftConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        CancelCraft();
        string text = (CountInput(box) ?? "").Replace(",", "");
        craft.Type = CraftScroll;
        craft.Total = int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0;
        craft.Id = box.ArgInt(0, 0);
        craft.Done = 1;
        craft.Pending = 1;
        UpdateMagicScrollPage(craft.Id);
        return true;
    }

    // ---- crafting -------------------------------------------------------------------------------------------------

    /// <summary>
    /// CMasteryManager::FUN_140b6d470 (masterymanager.cpp:139): the craft precheck, in the client's order: no player (5),
    /// the mastery below the recipe's (1), no required quest in progress (3), the mesos short (2), an ingredient short
    /// (4). 0 when the craft may run (also for a recipe the table lacks; the caller returns before that).
    /// A manager function, not the dialog's: the field's gathering marks ask it (UIMasteryObjectMark, @0x140e5b720) with the
    /// dialog never opened, so it reads the <see cref="Manager"/> model, not the movie's host.
    /// </summary>
    public CraftBlock CraftBlocked(int id)
    {
        if (Manager is not { HasLocalPlayer: true } m) return CraftBlock.NoPlayer;
        if (Table.Find(id) is not { } r) return CraftBlock.None;
        if (r.RequireMastery != 0 && Data.Get(r.Type) < r.RequireMastery) return CraftBlock.Mastery;
        if (!RecipeVisible(r)) return CraftBlock.Quest;
        if (r.RequireMeso != 0 && m.Player.Mesos < r.RequireMeso) return CraftBlock.Meso;
        foreach (var ing in r.Ingredients)
            if (Have(ing) < ing.Count) return CraftBlock.Item;      // the raw m_c, not CalcIngredientCount
        return CraftBlock.None;
    }

    /// <summary>
    /// CMasteryManager::FUN_140b6d710 (masterymanager.cpp:176): the notice of a craft result. 1 to 4 the lack kinds, 0xc
    /// the anti-addiction text, 7 the invalid level with the value, 5 the unknown with the value; anything else an empty
    /// notice (the client shows it, too). The precheck's answer and Mastery mode 3's result (scenestategame.cpp:4047).
    /// </summary>
    public void ShowCraftResult(int result)
    {
        string text = result switch
        {
            (int) CraftBlock.Mastery => Common("s_mastery_error_lack_mastery"),
            (int) CraftBlock.Meso => Common("s_mastery_error_lack_meso"),
            (int) CraftBlock.Quest => Common("s_mastery_error_lack_quest"),
            (int) CraftBlock.Item => Common("s_mastery_error_lack_item"),
            0xc => Common("s_anti_addiction_cannot_receive"),
            7 => ClientFormat.Format(Common("s_mastery_error_invalid_level"), (uint)result),
            (int) CraftBlock.NoPlayer => ClientFormat.Format(Common("s_mastery_error_unknown"), (uint)result),
            _ => "",
        };
        Notice?.Invoke(text);
    }

    /// <summary>
    /// FUN_140eb55e0 (@0x140eb55e0): the craft button. The precheck first (FUN_140b6d470): a nonzero result shows its
    /// notice (FUN_140b6d710) and no box. The box type 0x23 shows the item, the ingredients and a count input up to the
    /// craftable count; its answer is <see cref="OnCraftCountInput"/>.
    /// </summary>
    public void OpenCraftBox(int id)
    {
        if (Table.Find(id) is not { } r) return;
        if (CraftBlocked(id) is { } block && block != CraftBlock.None)
        {
            ShowCraftResult((int)block);
            return;
        }
        if (r.Rewards.Count == 0) return;
        var first = r.Rewards[0];
        var item = Item.CreatePlain(Model.Tables.Items, first.ItemId, first.Rank);
        if (item == null) return;
        var ingredients = r.Ingredients.Select(ing =>
            (ing.ItemId, Model.Tables.Items.Get(ing.ItemId)?.Rank ?? 0, (int)IngredientNeed(r, ing))).ToList();
        var box = MessageBoxQueue.Create(0x23, Common("s_craft_messagebox_desc"), null, "");
        box.Append(r.Id);
        box.Title = Common("s_craft_messagebox_title");
        box.SetButtonLabels(Common("s_word_craft"), Common("s_word_cancel"), "");
        box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item) ?? "", 1, 1, MaxCraftCount(r.Id), (int)r.RequireMeso, 1,
            Model.Tables.Items.TextColor);
        box.EnterAllowed = false;
        box.SetRequiredItems(ingredients);
        box.Callback = OnCraftCountInput;
        ShowBox(box);
    }

    /// <summary>OnRecipeCraftCountInput (@0x140eb4c70): on the craft button the count typed (commas removed) starts the craft.</summary>
    bool OnCraftCountInput(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        CancelCraft();
        string text = (CountInput(box) ?? "").Replace(",", "");
        craft.Type = CraftRecipe;
        craft.Total = int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0;
        craft.Id = box.ArgInt(0, 0);
        craft.Done = 1;
        craft.Pending = 1;
        return true;
    }

    bool IMessageBoxListener.OnMessageBox(MessageBoxController sender, int button, string tag) => false;

    /// <summary>CancelCraft (@0x140eb6c80): the cast cancelled, the craft reset, the page redone when it is the craft's recipe.</summary>
    public void CancelCraft()
    {
        if (!craft.HasTotal) return;
        CastingBar?.Cancel();
        bool same = selected == craft.Id;
        craft.Reset();
        if (same) OnSelectList(selected);
    }

    /// <summary>OnCastingFinished (@0x140eaf840): the craft is sent; the next one is queued while the materials last.</summary>
    public void OnCastingFinished()
    {
        if (craft.Type == CraftRecipe) SendCraft?.Invoke(craft.Id);
        else if (craft.Type == CraftScroll) SendScrollCraft?.Invoke(craft.Id);
        else return;                                // the client's assert (:0x5ac)
        craft.Done++;
        if (craft.Done <= craft.Total && MaxCraftCount(craft.Type, craft.Id) != 0) craft.Pending = 1;
        else craft.Reset();
    }

    /// <summary>OnCastingCancelled (@0x140eafa10).</summary>
    public void OnCastingCancelled()
    {
        craft.Reset();
        if (Host?.Entity != null) RestoreListSelection();
    }

    /// <summary>
    /// vfunc_72 (@0x140eafa50), every frame: a pending craft starts its cast (2 s, or the recipe's gathering time) with the
    /// progress text; then a pending sub-tab or list refresh runs.
    /// </summary>
    public void Process(ulong nowMs)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (craft.HasTotal && craft.Pending != 0)
        {
            int time = 2000;
            if (craft.Type == CraftRecipe && Table.Find(craft.Id) is { } r) time = (int)r.GatheringTime;
            if (CastingBar != null)
            {
                string key = craft.Type == CraftRecipe ? "s_mastery_manufacture_progress" : "s_mastery_magicscroll_progress";
                CastingBar.StartCastingText(this, ClientFormat.Format(Common(key), craft.Done, craft.Total), time, false, true, "");
            }
            craft.Pending = 0;
        }
        if (pendingSub != 0)
        {
            SelectMastery(pendingSub, true);
            if (CurrentType() == pendingList) UpdateRecipePage(selected, true);
            pendingSub = 0; pendingList = 0;
        }
        else if (pendingList != 0)
        {
            if (CurrentType() == pendingList)
            {
                UpdateList(pendingList, true);
                UpdateRecipePage(selected, true);
            }
            pendingList = 0;
        }
    }
}
