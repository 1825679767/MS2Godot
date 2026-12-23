using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The use handlers of RegisterItemUseFuncs (unit_140d1ae30_itemfunctiondispatch.cpp:373) that check, ask or open in place
/// of the plain use request: <see cref="OwnUse"/> runs the ported ones for UseItem. The confirm boxes carry the tag
/// "use_function_item" (s_strUseFunctionItem) whose yes is <see cref="ConfirmUseFunctionItem"/>; nothing is used up here.
/// </summary>
public sealed partial class InventoryController
{
    /// <summary>The UI ids the handlers test (CUIService::IsDialogOpen): the enchant scroll window and the remake, socket
    /// and repacking scroll windows.</summary>
    public const int EnchantScrollDialogId = 0x4ee0, RemakeScrollDialogId = 0x4f09, SocketScrollDialogId = 0x4f10,
        RePackingScrollDialogId = 0x4f11;

    /// <summary>The common strings of the handlers, by key.</summary>
    public const string RemakeScrollOpenKey = "s_itemremake_scroll_already_open", SocketScrollOpenKey = "s_itemsocket_scroll_already_open",
        RePackingScrollOpenKey = "s_item_repacking_scroll_already_open",
        WithKeyNoKeyKey = "s_msg_item_open_item_box_with_key_no_key_count", WithKeyKey = "s_msg_item_open_item_box_with_key",
        TutorialLevelUpKey = "s_tutorial_levelup_item_not_use", TargetLevelKey = "s_err_cannot_already_target_level_potion",
        GuildNameKey = "s_guild_ui_change_name";

    /// <summary>s_strChangeGuildName: the guild name box's tag; its yes is UIMessageBox::HandleChangeGuildNameButton.</summary>
    public const string ChangeGuildNameTag = "changeGuildName";

    /// <summary>WorldService::GetFieldData()->HasTutorialType(): the field is a tutorial one (LevelPotion refuses there).</summary>
    public Func<bool> FieldIsTutorial = () => false;
    /// <summary>DAT_143ab2914, the local player's GM level: from 0x32 the limited quantity box has no cooldown.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>CQuestManagerCommon::IsQuestRewarded.</summary>
    public Func<int, bool> IsQuestRewarded = _ => false;
    /// <summary>CGuildManager::IsMaster of the local player's name (vfunc_77).</summary>
    public Func<bool> IsGuildMaster = () => false;
    /// <summary>GetTickCountMs2: the client's millisecond tick.</summary>
    public Func<uint> TickCount = () => (uint)Environment.TickCount;

    /// <summary>s_itemUseMap (@0x1400d1fc0): item id to the tick of its last limited quantity use; one map for the client.</summary>
    static readonly Dictionary<int, uint> lastLimitedUse = new();

    /// <summary>Empties s_itemUseMap (tests: the map outlives a controller, as the client's does).</summary>
    internal static void ClearLimitedUses() => lastLimitedUse.Clear();

    /// <summary>
    /// The ported handlers of RegisterItemUseFuncs by the item's function name: their result (UseItem returns it), or null
    /// for a name with no handler here or whose host delegate is unset (UseItem then raises notifySlotUse; the game scene wires every one, see the function sweep).
    /// </summary>
    internal bool? OwnUse(Item item)
    {
        switch (item.Data.FunctionName)
        {
            case "ResetAbilityCoolTime":
                return ResetAbilityCoolTime(item);
            case "QuestStart":          // @0x140d25eb0
                return QuestStart(item);
            case "QuestScroll":         // @0x140d21520
                return QuestScroll(item);
            case "OpenMassive": return OpenMassive(item);       // @0x140d20710
            case "ItemChangeBeauty": return ChangeBeauty(item); // @0x140d1e8d0
            case "OpenWebPage": return OpenWebPage(item);       // @0x140d21d70
            case "ChangeGuildName":
                return ChangeGuildName(item);
            case "ChangeCharName":
                return ChangeCharName(item);
            case "TreasureMap":         // RecallParty's handler @0x140d1df70: returns 1, nothing done
                return true;
            case "EnchantScroll":       // @0x140d225d0
                if (IsDialogOpen(EnchantScrollDialogId)) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0xb68), null, "")); return false; }
                return FunctionUse(item, "");
            case "ItemRemakeScroll":    // @0x140d221c0
                return ScrollUse(item, RemakeScrollDialogId, RemakeScrollOpenKey);
            case "ItemRePackingScroll": // @0x140d22090
                return ScrollUse(item, RePackingScrollDialogId, RePackingScrollOpenKey);
            case "ItemSocketScroll":    // @0x140d21c30: 1 after the use, whatever it returned
                if (IsDialogOpen(SocketScrollDialogId)) { ShowCommonBox(SocketScrollOpenKey); return false; }
                FunctionUse(item, "");
                return true;
            case "ExpandInven":
                return ExpandInven(item);
            case "ChangeGender":
                return ChangeGender(item);
            case "FestivalEvent":
                return FestivalEvent(item);
            case "ItemActiveCodiTab":
                return ItemActiveCodiTab(item);
            case "SuperWorldChat":      // @0x140d20350 (also WeddingChat's): u8 0, the item id; 1
            case "WeddingChat":
                if (SelectSuperChat == null) return null;
                SelectSuperChat(item.Data.Id);
                return true;
            case "OpenItemBoxWithKey":
                return OpenItemBoxWithKey(item);
            case "LevelPotion":
                return LevelPotion(item);
            case "OpenItemBoxLimitedQuantity":
                return OpenItemBoxLimitedQuantity(item);
            case "OpenDungeonItemBox":
                return DungeonRewardCount == null ? null : OpenDungeonItemBox(item);
            case "OpenCoupleEffectBox":
                return OpenCoupleEffectBox(item);
            case "OpenGachaBox":        // @0x140d25e10
                return OpenGachaBox == null ? null : ItemUseDialog(item, GachaBoxDialogId, OpenGachaBox);
            case "FishingRod":          // (:1326): feature 0xb, CFishingManager::ToggleFishing(rod); 1
                if (ToggleFishing == null) return null;
                if (Feature(0xb)) ToggleFishing(item);
                return true;
            case "OpenItemBoxLullu":    // @0x140d22390; OpenItemBoxLulluSimple has the same handler
            case "OpenItemBoxLulluSimple":
                return OpenLulluBox == null ? null : ItemUseDialog(item, LulluBoxDialogId, OpenLulluBox);
            case "PetExtraction":       // @0x140d21a10: only with GemPetSkin (0x6c); 1 either way
                if (OpenPetExtraction == null) return null;
                return !Model.IsFeatureEnabled(PetExtractionScrollDialogController.FeatureId)
                    || ItemUseDialog(item, PetExtractionScrollDialogController.UiId, OpenPetExtraction);
            case "UGCMapPackage":       // @0x140d224d0: the interior build dialog's FUN_140f4b4c0(item uid), 1
                return OpenInteriorBuild == null ? null : ItemUseDialog(item, InteriorBuildDialogController.UiId, OpenInteriorBuild);
            case "OpenPetBox":          // @0x140d222f0: the Lullu box's shape on UI 0x4f2c
                return OpenPetBox == null ? null : ItemUseDialog(item, ItemPetBoxDialogController.UiId, OpenPetBox);
            case "PetTraining":         // @0x140d21f50: open: box s_pet_training_dialog_already_open, 0; else SetOwner(uid), open, 1
                if (OpenPetTraining == null) return null;
                if (IsDialogOpen(ItemPetTrainingDialogController.UiId))
                {
                    ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(PetTrainingOpenKey) ?? "", null, ""));
                    return false;
                }
                OpenPetTraining(item);
                return true;
            case "ItemExchangeScroll":  // @0x140d21b90: SetScrollItem, then the open
                return OpenExchangeScroll == null ? null : ItemUseDialog(item, ExchangeScrollDialogId, OpenExchangeScroll);
            case "ItemExtraction":      // @0x140d21ad0: only with feature 0x8f; SetScrollUid, then the open; 1 either way
                if (OpenExtractionScroll == null) return null;
                return !Model.IsFeatureEnabled(ExtractionFeature) || ItemUseDialog(item, ExtractionScrollDialogId, OpenExtractionScroll);
            case "InstallBillBoard":    // @0x140d20690: the dialog (0x4f4f) checks CanInstallBillboard, then opens its form for the item; 1
                if (OpenBillboard == null) return null;
                OpenBillboard(item);
                return true;
            case "OpenInstrument":      // @0x140d23c50: the checks, the player's state 0x2f (sub-state 0x7d, the dialog), then the use request, silent (:1961-1970)
                if (OpenInstrument == null) return null;
                if (!CanOpenInstrument(item)) return false;
                if (!item.Data.HasFunction || !SendUse(item, "")) return false;
                OpenInstrument(item);
                return true;
            case "CreateReactor":       // @0x140d1ef50 (unit_140d1ae30_itemfunctiondispatch.cpp:922-929)
                return CreateReactor(item);
            default:
                return null;
        }
    }

    /// <summary>The super chat item use (@0x140d20350, unit_140d1ae30_itemfunctiondispatch.cpp:1068): SendOp::SuperWorldChat u8 0
    /// and the item id; the server's SuperWorldChat answer selects the item. Null: the item is raised as unported.</summary>
    public Action<int> SelectSuperChat;

    /// <summary>OpenInstrument's checks (feature, player state, place, dialogs open), each failure shows its notice; false refuses the use.</summary>
    public Func<Item, bool> CanOpenInstrument = _ => true;
    /// <summary>CanCreateReactor (@0x140b7a330, reactor.cpp:532-555): checks game event, player action state, and placement
    /// cell for the reactor id; returns 0 on pass, -1 for no local player (silent), or 1-6 (FUN_140b7b7a0 error code, shown
    /// through <see cref="SystemNotice"/>). Null: CreateReactor is raised as unported.</summary>
    public Func<int, int> CheckCreateReactor;
    /// <summary>MyPC::FUN_14152e0c0 (@0x14152e0c0, mypc.cpp:3641): flushes pending state sync before sending CreateReactor's
    /// ItemUse (unit_140d1ae30_itemfunctiondispatch.cpp:927).</summary>
    public Action FlushSync;
    /// <summary>OpenInstrument's state change: the player enters the play instrument state and the instrument dialog opens. Null: the item is raised as unported.</summary>
    public Action<Item> OpenInstrument;
    /// <summary>The score item's use (invenslot.cpp:800-850: the feature, the open play dialog and the pre-listening checks, the blocked action, then
    /// the write dialog for a blank score or the viewer for a written one). Null: the item is raised as unported.</summary>
    public Action<Item> OpenMusicScore;
    /// <summary>InvenSlot's double click on a cube texture item without a ugc id (invenslot.cpp:788-795): SetEditItem(uid) and
    /// OpenDialog(0x4e69) when the item design dialog is closed. Null: the item is raised as unported.</summary>
    public Action<Item> OpenUgcItemEdit;

    /// <summary>UIItemBillBoardDialog (0x4f4f): the install form for a billboard item (InstallBillBoard). Null: the item is raised as unported.</summary>
    public Action<Item> OpenBillboard;

    /// <summary>UIItemGachaBoxDialog (0x4f8b) and UIItemLulluBoxDialog (0x4f2b), the dialogs OpenGachaBox and OpenItemBoxLullu open.</summary>
    public const int GachaBoxDialogId = 0x4f8b, LulluBoxDialogId = 0x4f2b;
    /// <summary>UIItemExchangeScrollDialog (0x4f14), the dialog ItemExchangeScroll opens.</summary>
    public const int ExchangeScrollDialogId = 0x4f14;
    /// <summary>UIItemExtractionScrollDialog (0x4f49), the dialog ItemExtraction opens, and the feature its handler tests (0x8f).</summary>
    public const int ExtractionScrollDialogId = 0x4f49, ExtractionFeature = 0x8f;
    /// <summary>The couple effect box's common strings, by key.</summary>
    public const string CoupleEffectNameKey = "s_coupleeffect_recevie_name", CoupleEffectConfirmKey = "s_coupleeffect_send_confirm",
        DungeonCountKey = "s_msg_dungeon_item_open_dungeon_count", DungeonBoxKey = "s_msg_item_open_dungeon_item_box";

    /// <summary>CFishingManager::ToggleFishing(rod) (@0x140cdadb0). Null: FishingRod is raised as unported.</summary>
    public Action<Item> ToggleFishing;

    /// <summary>The gacha dialog's SetBoxItemId(item id) and open (FUN_141924680). Null: OpenGachaBox is raised as unported.</summary>
    public Action<Item> OpenGachaBox;
    /// <summary>The Lullu box dialog's SetBoxItemId(item id) and open. Null: the Lullu boxes are raised as unported.</summary>
    public Action<Item> OpenLulluBox;
    /// <summary>The pet extraction dialog's SetScrollUid(item uid) and open. Null: PetExtraction is raised as unported.</summary>
    public Action<Item> OpenPetExtraction;
    /// <summary>The interior build dialog's SetItem(item uid) and open. Null: UGCMapPackage is raised as unported.</summary>
    public Action<Item> OpenInteriorBuild;
    /// <summary>The pet box dialog's SetBoxItemId(item id) and open. Null: OpenPetBox is raised as unported.</summary>
    public Action<Item> OpenPetBox;
    /// <summary>The pet training dialog's SetOwner(item uid) and open. Null: PetTraining is raised as unported.</summary>
    public Action<Item> OpenPetTraining;
    public const string PetTrainingOpenKey = "s_pet_training_dialog_already_open";
    /// <summary>The exchange scroll dialog's SetScrollItem(item) and open. Null: ItemExchangeScroll is raised as unported.</summary>
    public Action<Item> OpenExchangeScroll;
    /// <summary>The extraction scroll dialog's SetScrollUid(item uid) and open. Null: ItemExtraction is raised as unported.</summary>
    public Action<Item> OpenExtractionScroll;
    /// <summary>OpenDungeonItemBox's record of a room id (DungeonRoomTable::GetRoom, then the local player's
    /// DungeonRecordCli of the room's GetRewardRoomID): its GetBonusRewardCountNow and GetMaxCount; null for no room. Null:
    /// the dungeon box is raised as unported.</summary>
    public Func<uint, (int Now, int Max)?> DungeonRewardCount;
    /// <summary>The couple effect receiver's name check (CBanTextChecker::FUN_140225210(name, msg, 0)): its message, null when
    /// the name passes.</summary>
    public Func<string, string> CoupleNameError = _ => null;
    /// <summary>GetMessageBoxLayer()->UpdateErrorMessage(text): the error line under the open box's input.</summary>
    public Action<string> UpdateBoxError;

    /// <summary>The dialog handlers (OpenGachaBox @0x140d25e10, OpenItemBoxLullu @0x140d22390, unit_140d1ae30_itemfunctiondispatch.cpp):
    /// GetItemUseDialog(id); FUN_141924630 (the dialog is open): 1, nothing; else SetBoxItemId(item id) and FUN_141924680 (open); 1.</summary>
    bool ItemUseDialog(Item item, int dialogId, Action<Item> open)
    {
        if (IsDialogOpen(dialogId)) return true;
        open(item);
        return true;
    }

    /// <summary>
    /// OpenDungeonItemBox @0x140d24e70 (unit_140d1ae30_itemfunctiondispatch.cpp:1596): the room MakeDungeonRoomId(arg 0, arg 1)
    /// = arg 0 * 1000 + arg 1; no room: 0. The record's bonus reward count now at or past its max count: box
    /// s_msg_dungeon_item_open_dungeon_count, 0. Else the <see cref="UseFunctionBox"/> of s_msg_item_open_dungeon_item_box
    /// (Enter answers it), 1; its yes is the plain use.
    /// </summary>
    bool OpenDungeonItemBox(Item item)
    {
        uint roomId = (uint)(item.Data.FunctionArgInt(0, 0) * 1000 + item.Data.FunctionArgInt(1, 0));
        if (DungeonRewardCount(roomId) is not var (now, max)) return false;
        if ((uint)now >= (uint)max)
        {
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(DungeonCountKey) ?? "", null, ""));
            return false;
        }
        UseFunctionBox(item, Model.Tables.Common(DungeonBoxKey) ?? "", false);
        return true;
    }

    /// <summary>
    /// OpenCoupleEffectBox @0x140d203f0 (:1080): the receiver's name box, a type 10 box of s_coupleeffect_recevie_name with
    /// SetInput(2, "", 12, 0, 0) and the item uid as argument 0, answered by <see cref="OnCoupleEffectName"/>; 1.
    /// (The client finds the inventory dialog first, 0x4e2d: the use comes from it here.)
    /// </summary>
    bool OpenCoupleEffectBox(Item item)
    {
        ShowBox(CoupleEffectNameBox(item.Uid));
        return true;
    }

    MessageBoxData CoupleEffectNameBox(long uid)
    {
        var box = MessageBoxQueue.Create(10, Model.Tables.Common(CoupleEffectNameKey) ?? "", null, "");
        box.SetInput(2, "", 12, 0, 0);
        box.Append(uid);
        box.Callback = OnCoupleEffectName;
        return box;
    }

    /// <summary>
    /// UIInventoryDialog::FUN_14199ac30 (uiinventorydialog.cpp:1324): button 0 only (any other closes). The input (the
    /// clicked tag) trimmed of ','; empty: common string 0xd as the box's error, the box stays. A name the check refuses: its
    /// message as a system notice, the box stays. No item of the uid: the box stays. Else the confirm box (type 1,
    /// s_coupleeffect_send_confirm with the name; the uid and the name as arguments), answered by
    /// <see cref="OnCoupleEffectSendConfirm"/>.
    /// </summary>
    bool OnCoupleEffectName(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        long uid = box.ArgLong(0, 0);
        string name = (box.ClickedTag ?? "").Trim(',');
        if (name.Length == 0)
        {
            UpdateBoxError?.Invoke(Model.Tables.Common(0xd) ?? "");
            return false;
        }
        if (CoupleNameError(name) is { } error)
        {
            NoticeText?.Invoke(error);
            return false;
        }
        if (FindItem(uid) == null) return false;
        var confirm = MessageBoxQueue.Create(1, ClientFormat.Format(Model.Tables.Common(CoupleEffectConfirmKey) ?? "", name), null, "");
        confirm.Append(uid);
        confirm.AddStringArg(name);
        confirm.Callback = OnCoupleEffectSendConfirm;
        ShowBox(confirm);
        return true;
    }

    /// <summary>UIInventoryDialog::OnCoupleEffectSendConfirm @0x14199b100 (:1361): no item of the uid: 0. Button 0 uses the
    /// item with the name (FUN_140a63880); any other asks for the name again (the box of <see cref="OpenCoupleEffectBox"/>); 1.</summary>
    bool OnCoupleEffectSendConfirm(int button, MessageBoxData box)
    {
        long uid = box.ArgLong(0, 0);
        string name = box.ArgString(1, "");
        if (FindItem(uid) is not { } item) return false;
        if (button == 0) FunctionUse(item, name);
        else ShowBox(CoupleEffectNameBox(uid));
        return true;
    }

    /// <summary>
    /// CreateReactor @0x140d1ef50 (unit_140d1ae30_itemfunctiondispatch.cpp:922-929): parses arg 0 as the reactor id, runs
    /// CanCreateReactor (game event, player action state, placement cell), shows FUN_140b7b7a0's notice on refusal, and on
    /// pass flushes pending state sync (MyPC::FUN_14152e0c0) and sends the plain ItemUse with an empty string.
    /// </summary>
    bool? CreateReactor(Item item)
    {
        if (CheckCreateReactor == null) return null;
        int reactorId = item.Data.FunctionArgInt(0, 0);
        int err = CheckCreateReactor(reactorId);
        if (err != 0)
        {
            if (FieldReactors.CreateErrorKey(err) is { } key) SystemNotice?.Invoke(key);
            return false;
        }
        FlushSync?.Invoke();
        return FunctionUse(item, "");
    }

    /// <summary>Unk_Inventory::FUN_140a63880 (inventory.cpp:1403): an item with a function is used with the argument
    /// (<see cref="RequestUseItem"/>); else 0.</summary>
    public bool FunctionUse(Item item, string argument) => item.Data.HasFunction && RequestUseItem(item, argument ?? "");

    /// <summary>The remake, repacking and socket scroll handlers: their window already open shows the key's box; else the
    /// plain use (the server's answer opens the window).</summary>
    bool ScrollUse(Item item, int dialogId, string openKey)
    {
        if (IsDialogOpen(dialogId)) { ShowCommonBox(openKey); return false; }
        return FunctionUse(item, "");
    }

    /// <summary>The handlers' confirm box: CreateMessageBox(0x11, text, 0, "use_function_item"), SetItemUid, FUN_141a024a0(0)
    /// when <paramref name="noEnter"/> (Enter does not answer it), SetItemEntry(item, its name, 1, 0, -1, -1, 1) when
    /// <paramref name="entry"/>, SetButtonLabelIds(0x477, 0x478, 0), shown.</summary>
    void UseFunctionBox(Item item, string text, bool noEnter, bool entry = true)
    {
        var box = MessageBoxQueue.Create(0x11, text, null, UseFunctionItemTag);
        box.ItemUid = item.Uid;
        if (noEnter) box.EnterAllowed = false;
        if (entry) box.SetItemEntry(item, ItemName(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonLabelIds(0x477, 0x478, 0);
        ShowBox(box);
    }

    /// <summary>CStringTable::GetInventoryTabName (stringtable.cpp:931): the tab's common string, "" past the 15 tabs. The
    /// extended dialect's client names its instrument and score tabs too (its hook of this function @0x180016750 of its client DLL):
    /// their common strings, or the plain labels of <see cref="TabLabel"/> on data without them.</summary>
    public static string InventoryTabName(GameTables t, int tab) => tab switch
    {
        0 => t.Common(0x259), 4 => t.Common(0x25a), 7 => t.Common(0x25b), 2 => t.Common(0x25c), 1 => t.Common(0x25d),
        6 => t.Common(0x25e), 5 => t.Common(0x25f), 3 => t.Common(0x260), 8 => t.Common(0x261), 9 => t.Common(0x262),
        10 => t.Common(0x263), 11 => t.Common(0x264), 12 => t.Common(0x265),
        13 => t.Common("s_inventory_tab_lapenshard"), 14 => t.Common("s_inventory_tab_piece"),
        ItemBook.InstrumentTab => t.Common("s_inventory_tab_instrument") ?? PlainInstrumentLabel,
        ItemBook.ScoreTab => t.Common("s_inventory_tab_score") ?? PlainScoreLabel,
        _ => t.Common(0),
    } ?? "";

    /// <summary>IsExtraSlotsMaxed (inventory.cpp:461): the tab's extra slots equal its expand maximum (FUN_140a66750).</summary>
    bool TabMaxed(int tab) => View.Capacity(tab) - BaseSlots(tab) == MaxSlots(tab);

    /// <summary>
    /// ExpandInven @0x140d23870: FUN_140a5ce30 names the tabs already at their maximum (", " between); all 15 at it: box
    /// 0x2a3, nothing sent. Else the text is BlockFormat(0x29c), or FormatStringId(0x2a6, the names) when some tab is at its
    /// maximum and the item has exactly one argument; a <see cref="UseFunctionBox"/> with the item entry.
    /// With the extended dialect's tabs (<see cref="HasExtendedTabs"/>) the instrument and score tabs count as well: they expand like
    /// the others (its client DLL's hooks give them an expand maximum @0x180015fe0 and keep their extra slots @0x180017730), so
    /// the box 0x2a3 needs them at their maximum too. No hook of this check was found in that DLL, so its own client
    /// probably looks at the stock tabs only (not proven) and refuses the item while one of the two can still grow; counting them
    /// here is on purpose.
    /// </summary>
    bool ExpandInven(Item item)
    {
        string names = "";
        int maxed = 0, count = HasExtendedTabs ? 17 : 15;
        for (int n = 0; n < count; n++)
        {
            int i = n < 15 ? n : n == 15 ? ItemBook.InstrumentTab : ItemBook.ScoreTab;
            if (!TabMaxed(i)) continue;
            if (maxed++ > 0) names += ", ";
            names += InventoryTabName(Model.Tables, i);
        }
        if (maxed >= count) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x2a3), null, "")); return false; }
        string text = ClientFormat.Format(Model.Tables.Common(0x29c) ?? "");
        if (names.Length != 0 && item.Data.FunctionArgs.Count == 1) text = ClientFormat.Format(Model.Tables.Common(0x2a6) ?? "", names);
        UseFunctionBox(item, text, noEnter: true);
        return true;
    }

    /// <summary>WeddingManager's WeddingProxy m_nState: 0 none, 5 the free state after a divorce; the others are a wedding
    /// under way or a marriage.</summary>
    public Func<int> WeddingState = () => 0;
    /// <summary>WorldService::GetFieldData()->GetFieldId(): the current field.</summary>
    public Func<int> CurrentFieldId = () => 0;
    /// <summary>GameEventManagerCli::IsEnabled of a game event type name (a held event of that name).</summary>
    public Func<string, bool> GameEventEnabled = _ => false;
    /// <summary>CGameEventValueFestival::GetAll: the m_1c use type of every running festival.</summary>
    public Func<IEnumerable<int>> FestivalUseTypes = () => Array.Empty<int>();

    /// <summary>The ChangeGender wedding box (s_change_gender_err_wedding) and the festival item's three refusal boxes.</summary>
    public const string ChangeGenderWeddingKey = "s_change_gender_err_wedding", FestivalFieldKey = "s_item_invalid_function_item_this_field",
        FestivalEventKey = "s_item_invalid_function_item_event_not_start", FestivalUseTypeKey = "s_item_invalid_function_not_use_item";

    /// <summary>
    /// ChangeGender @0x140d22dd0 (itemfunctiondispatch.cpp:1419): with feature 0x104 a wedding proxy state other than 0 or 5 is
    /// box s_change_gender_err_wedding (the box 0x2f5 for a missing WeddingManager cannot happen: it lives as long as the game
    /// scene). MyPC::FUN_14152e7f0 (mypc.cpp:3940): a shown worn item that is not a fixed body part (CItem::HasAnyEquipSlotOf,
    /// item.cpp:1373: no model group of g_ItemFunctionFlags) and whose data gender (m_n13c) is not 2 is box BlockFormat(0x2f3).
    /// Else the <see cref="UseFunctionBox"/> of FormatStringId(0x2f2, the player's name), Enter not answering it. Returns 1
    /// on every path; the yes sends the plain use. The worn items are CEquipment::CollectShownItems' (@0x1411e1b80,
    /// equipment.cpp:850: every layer's slot items whose m_bShown is set, <see cref="EquipmentSlots.Shown"/>): the record's equips
    /// and second outfit layer put in the slots as ApplyEquipItem does, so each worn item counts once by its first model group's
    /// slot, and an item that has no slot there (no model group) or whose first slot a later item took is not counted.
    /// </summary>
    bool ChangeGender(Item item)
    {
        if (Model.IsFeatureEnabled(0x104) && WeddingState() is not (0 or 5))
        {
            ShowCommonBox(ChangeGenderWeddingKey);
            return true;
        }
        bool BlocksGenderChange(Item worn) => worn.Data.GenderLimit != 2
            && !(Model.Tables.ItemModels.Get(worn.Data.ItemPreset) is { } m && MyInfoController.FixedPartGroups.Any(m.HasSlotType));
        var wearer = Wearer?.Invoke();
        if (wearer != null && EquipmentSlots.Of(wearer, Model.Tables.Items, Model.Tables.ItemModels) is { } slots && slots.Shown().Any(BlocksGenderChange))
        {
            ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(0x2f3) ?? ""), null, ""));
            return true;
        }
        UseFunctionBox(item, ClientFormat.Format(Model.Tables.Common(0x2f2) ?? "", ShownName(Pc.Name, true)), noEnter: true);
        return true;
    }

    /// <summary>ItemActiveCodiTab common string keys (unit_140d1ae30_itemfunctiondispatch.cpp:822-855).</summary>
    public const string CodiTabAlreadyLimitlessKey = "s_msg_item_active_codi_tab_already_limitless",
        CodiTabAlreadyPeriodUseLimitlessKey = "s_msg_item_active_codi_tab_already_period_use_limitless",
        CodiTabMaxKey = "s_msg_item_active_codi_tab_max",
        CodiTabAddPeriodKey = "s_msg_item_active_codi_tab_add_period",
        CodiTabLimitlessKey = "s_msg_item_active_codi_tab_limitless",
        CodiTabPeriodKey = "s_msg_item_active_codi_tab_period";

    /// <summary>
    /// ItemActiveCodiTab @0x140d1dfa0 (unit_140d1ae30_itemfunctiondispatch.cpp:807-869): reads nDays from function parameter 0
    /// (0 = limitless) and checks the local player's title layer period state (CEquipmentSlotLayerInfo::GetPeriodState
    /// @0x1411df830, equipment.cpp:432). State 0 (feature 0x8e off): returns false. State 2 (already limitless): box
    /// s_msg_item_active_codi_tab_already_limitless, returns true. State 1 (active with end): limitless asks with
    /// s_msg_item_active_codi_tab_already_period_use_limitless; otherwise adds nDays (AddDays, timeutil.cpp:285) to m_end and
    /// checks span = (m_end + nDays*86400) - m_start against GetCodiTabMaxDay() (@0x1411df8e0, equipment.cpp:2486, Constants
    /// CodiTabMaxDay): if (uint)(span / 86400) > max or equal with ATL::CTimeSpan::GetSeconds() (span % 60) > 0, refuses with
    /// s_msg_item_active_codi_tab_max, else asks with s_msg_item_active_codi_tab_add_period. States 3/4 (expired/not started):
    /// limitless asks with s_msg_item_active_codi_tab_limitless, else s_msg_item_active_codi_tab_period. Confirm box is type
    /// 0x11 (<see cref="UseFunctionBox"/>, EnterAllowed = false, labels 0x477/0x478, tag "use_function_item").
    /// </summary>
    bool ItemActiveCodiTab(Item item)
    {
        if (Wearer?.Invoke() is not { } record) return false;
        int nDays = item.Data.FunctionArgInt(0, 0);
        int state = record.GetCodiPeriodState(Feature(0x8e), View?.ServerTime() ?? 0);
        if (state == 0) return false;
        bool limitless = nDays == 0;
        string msg;
        if (state == 2)
        {
            ShowCommonBox(CodiTabAlreadyLimitlessKey);
            return true;
        }
        if (state == 1)
        {
            if (limitless)
            {
                msg = Model.Tables.Common(CodiTabAlreadyPeriodUseLimitlessKey) ?? "";
            }
            else
            {
                long spanSec = (record.CodiEnd + (long)nDays * 86400L) - record.CodiStart;
                uint spanDays = (uint)(spanSec / 86400L);
                uint maxDays = Model.Tables.CodiTabMaxDay;
                int remSec = (int)(spanSec % 60L);
                if (spanDays > maxDays || (spanDays == maxDays && remSec > 0))
                {
                    ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(CodiTabMaxKey) ?? "", maxDays), null, ""));
                    return true;
                }
                msg = ClientFormat.Format(Model.Tables.Common(CodiTabAddPeriodKey) ?? "", (uint)nDays);
            }
        }
        else if (limitless)
        {
            msg = Model.Tables.Common(CodiTabLimitlessKey) ?? "";
        }
        else
        {
            msg = ClientFormat.Format(Model.Tables.Common(CodiTabPeriodKey) ?? "", (uint)nDays);
        }
        UseFunctionBox(item, msg, noEnter: true);
        return true;
    }

    /// <summary>
    /// FestivalEvent @0x140d1f030 (itemfunctiondispatch.cpp:933): the function's fieldID list must hold 0 or the current
    /// field, else box s_item_invalid_function_item_this_field; its gameEvent must be enabled (GameEventManagerCli::IsEnabled),
    /// else box s_item_invalid_function_item_event_not_start; a running festival (CGameEventValueFestival::GetAll) whose m_1c is
    /// the itemUseType, any with itemUseType 0, else box s_item_invalid_function_not_use_item. Each refusal returns 0. Then the
    /// plain use (FUN_140a63880(item, "")), 1.
    /// </summary>
    bool FestivalEvent(Item item)
    {
        var d = item.Data;
        int field = CurrentFieldId();
        bool here = false;
        foreach (var f in d.FunctionXmlString("fieldID").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (ItemData.Atoi(f.Trim()) is var id && (id == 0 || id == field)) { here = true; break; }
        if (!here) { ShowCommonBox(FestivalFieldKey); return false; }
        if (!GameEventEnabled(d.FunctionXmlString("gameEvent"))) { ShowCommonBox(FestivalEventKey); return false; }
        int useType = d.FunctionXmlInt("itemUseType");
        if (!FestivalUseTypes().Any(t => useType == 0 || t == useType)) { ShowCommonBox(FestivalUseTypeKey); return false; }
        FunctionUse(item, "");
        return true;
    }

    /// <summary>
    /// OpenItemBoxWithKey @0x140d25430: the key id (argument 0) and the count it needs (argument 1) against the bag's count
    /// of the key (FUN_140a5f180); too few: s_msg_item_open_item_box_with_key_no_key_count (the key's name, have, need).
    /// A gender the box allows: <see cref="UseFunctionBox"/> of s_msg_item_open_item_box_with_key (the key's name);
    /// else s_warningGender and box 0x2d. Without the wearer's record the gender is not checked.
    /// </summary>
    bool OpenItemBoxWithKey(Item item)
    {
        var d = item.Data;
        int keyId = d.FunctionArgInt(0, 0), need = d.FunctionArgInt(1, 0);
        int have = keyId == 0 ? 0 : BagCount(keyId);
        string keyName = Model.Tables.ItemName(keyId) ?? "";
        if (need > have)
        {
            ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(WithKeyNoKeyKey) ?? "", keyName, have, need), null, ""));
            return true;
        }
        var record = Wearer?.Invoke();
        if (record != null && !d.IsGenderAllowed(record.Gender))
        {
            WarningSound?.Invoke(GenderWarningSound);
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x2d), null, ""));
            return true;
        }
        UseFunctionBox(item, ClientFormat.Format(Model.Tables.Common(WithKeyKey) ?? "", keyName), noEnter: false);
        return true;
    }

    /// <summary>
    /// LevelPotion @0x140d24900: a tutorial field: the notice s_tutorial_levelup_item_not_use; the xml targetLevel (0:
    /// nothing); a player already at it: box s_err_cannot_already_target_level_potion (the level); dead: box 0x54; else the
    /// plain use. Without the wearer's record the level is not checked.
    /// </summary>
    bool LevelPotion(Item item)
    {
        if (FieldIsTutorial()) { SystemNotice?.Invoke(TutorialLevelUpKey); return false; }
        int level = (ushort)item.Data.FunctionXmlInt("targetLevel");
        if (level == 0) return false;
        var record = Wearer?.Invoke();
        if (record != null && level <= record.Level)
        {
            ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(TargetLevelKey) ?? "", level), null, ""));
            return false;
        }
        if (LocalPlayerDead()) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x54), null, "")); return false; }
        return FunctionUse(item, "");
    }

    /// <summary>
    /// OpenItemBoxLimitedQuantity @0x140d25c50: the xml cooldownTime (seconds; 0 for an empty xml); with one and a GM level
    /// under 0x32, a use sooner than that since the last one of the same item id does nothing, else the tick is kept; then the
    /// plain use.
    /// </summary>
    bool OpenItemBoxLimitedQuantity(Item item)
    {
        int cooldown = item.Data.HasFunctionXml ? item.Data.FunctionXmlInt("cooldownTime") : 0;
        if (cooldown > 0 && GmLevel() < 0x32)
        {
            uint now = TickCount();
            uint last = lastLimitedUse.GetValueOrDefault(item.ItemId);
            if (now - last < (uint)(cooldown * 1000)) return false;
            lastLimitedUse[item.ItemId] = now;
        }
        FunctionUse(item, "");
        return true;
    }

    /// <summary>
    /// ResetAbilityCoolTime @0x140d22b50: the character abilities open (FUN_1401e0800 of the level: feature 0x2d and the
    /// start level) and the constant's quest (CharacterAbilityOpenQuestID) rewarded, else box 0xc63; then a type 1 box of
    /// common string 0xc62 (FUN_140d73e40) with the "use_function_item" tag and the item's uid, Enter not answering it.
    /// Without the wearer's record the level is 0 (closed).
    /// </summary>
    bool ResetAbilityCoolTime(Item item)
    {
        ushort level = Wearer?.Invoke()?.Level ?? 0;
        if (!CharacterAbilityData.IsOpen(Model.IsFeatureEnabled(Ms2.Ui.Feature.CharacterAbility), level)
            || !IsQuestRewarded((int)Model.Tables.CharacterAbilityOpenQuestID))
        {
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0xc63), null, ""));
            return false;
        }
        var box = MessageBoxQueue.Create(1, Model.Tables.Common(0xc62), null, UseFunctionItemTag);
        box.ItemUid = item.Uid;
        box.EnterAllowed = false;
        box.SetButtonLabelIds(0x477, 0x478, 0);
        ShowBox(box);
        return true;
    }

    /// <summary>
    /// ChangeGuildName @0x140d233d0: not the guild's master: the notice common 0x416. Else a type 10 box of
    /// s_guild_ui_change_name (GuildNameLengthMax) tagged "changeGuildName" with the item's uid and an empty input of that
    /// many characters (SetInput(0, "", max, 0, 0)). 0 either way.
    /// </summary>
    bool ChangeGuildName(Item item)
    {
        if (!IsGuildMaster()) { NoticeText?.Invoke(Model.Tables.Common(0x416) ?? ""); return false; }
        int max = Model.Tables.GuildNameLengthMax;
        var box = MessageBoxQueue.Create(10, ClientFormat.Format(Model.Tables.Common(GuildNameKey) ?? "", max), null, ChangeGuildNameTag);
        box.ItemUid = item.Uid;
        box.SetInput(0, "", max, 0, 0);
        ShowBox(box);
        return false;
    }

    /// <summary>ChangeCharName @0x140d236a0: action 10 blocked shows its box (FUN_140a30ad0) and stops, 1; else the name box
    /// (<see cref="CharNameChange.InputBox"/>); 1.</summary>
    /// <summary>The blocked action of a character name change (unit_140d1ae30_itemfunctiondispatch.cpp:1486).</summary>
    public const int CharNameAction = 10;

    bool ChangeCharName(Item item)
    {
        if (Model.Blocks?.BlockedBox(CharNameAction) == true) return true;    // :1486
        ShowBox(CharNameChange.InputBox(item.Uid, Model.Tables.Common));
        return true;
    }

    /// <summary>HandleConfirmChangeCharNameButton's use (uimessagebox.cpp:1624): the item of the uid used with the name
    /// (FUN_140a63880); nothing without the item.</summary>
    public void ConfirmCharName(long uid, string name)
    {
        if (Model != null && View?.FindByUid(uid) is { } e && ToItem(e, Model.Tables.Items) is { } item) FunctionUse(item, name);
    }

    /// <summary>UIMessageBox::HandleChangeGuildNameButton's use (uimessagebox.cpp:2159), after its empty name and
    /// CheckGuildName tests: the item of the box's uid is used with the name (FUN_140a63880); no such item: 0 (the box
    /// stays).</summary>
    public bool ConfirmGuildName(long uid, string name)
    {
        if (Model == null || View?.FindByUid(uid) is not { } e || ToItem(e, Model.Tables.Items) is not { } item) return false;
        FunctionUse(item, name);
        return true;
    }
}
