using System;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The beauty shop dialog UIBeautyShopDialog (0x4eee) with its C++ side as <see cref="BeautyShopDialogController"/>. Live only:
/// the beauty item's use (ItemUse mode 6, <see cref="Ms2Godot.Net.LiveSession.BeautyRequested"/>) and NPC talk open it, and the
/// shop packets (inbound 0x31) go to it while open. The price text is GetFeePriceText @0x14134a220; CanPayFee @0x14134a1d0 is
/// wired, the bill is modal over the shop, BeautyCustomize's commit sends (SendColors, SendAdded, SendModified, SendRemoved)
/// are wired via <see cref="BeautyShopDialogController.WireCommit"/>, and the special hair mode-0xb style select is enabled.
/// </summary>
public partial class HudScene
{
    readonly BeautyShopFlow beautyFlow = new();
    readonly BeautyStyleFlow beautyStyleFlow = new();
    readonly ItemColoringFlow itemColoringFlow = new();
    readonly ItemEditFlow itemEditFlow = new();
    MovieVideo beautyGuideVideo;   // the hair / makeup shop's guide movie (BeautyShopGuideMovieDialog's VideoPlayer)
    MovieDialog beautyMovie, beautyStyleMovie, itemColoringMovie, itemEditMovie, beautySceneMovie;
    long beautyPreviewUid;
    BeautyTalkCommand beautyTalk;
    readonly BeautyShopScene beautyScene = new();   // UISceneGameBeautyShop's state (uiscenegame.cpp:401-697)
    Action unwatchBeauty;

    bool BeautyOpen => beautyFlow.IsOpen;

    /// <summary>
    /// SetSubScene(0x620001f) with no dialog asked: the scene's own movie, whose OnExit goes back to the field. A cube's sub scene
    /// (OpenCubeSubScene, functioncubeobject.cpp:1059-1070) sets its id first (<paramref name="cubeId"/>); the GM key 400011
    /// (CKeyTable::ExecuteActionKey, keytable.cpp:769-775) enters it with none, so its leaving sends nothing.
    /// </summary>
    void EnterBeautySceneAlone(string cubeId)
    {
        if (beautyFlow.IsOpen || beautySceneMovie != null) return;   // the scene is up already
        beautyScene.EnterFromCube(cubeId);
        MovieLayerHost.Layers.EnterSubScene(Ms2.Ui.SubSceneId.BeautyShop);
        MessageBoxQueue.Layer?.DrawOverPopupModal(beautyScene, true);
        ShowBeautySceneMovie();   // no dialog: the scene's own movie, whose OnExit is LeaveToField
        SetCameraEdit(true);
        RefreshHomeMenuOnBeautyScene();
    }

    /// <summary>The field goes under a cube's beauty scene (<see cref="EnterBeautySceneAlone"/>): the scene leaves as its exit button
    /// would, or its hold on the move keys (0x3eb) stays for the next field.</summary>
    void LeaveCubeBeautyScene()
    {
        if (beautySceneMovie != null) beautyScene.LeaveToField?.Invoke();
    }

    /// <summary>Subscribes once per scene and unsubscribes with it (the LiveSession outlives a field reload's HUD).</summary>
    void WatchBeauty()
    {
        if (unwatchBeauty != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void EnterBeautyScene(int dialogId)
        {
            // SendBeauty's SetSubScene(0x620001f) (scenestategame.cpp:8714); the dialog's leaving returns to the field's scene
            MovieLayerHost.Layers.EnterSubScene(Ms2.Ui.SubSceneId.BeautyShop);
            MessageBoxQueue.Layer?.DrawOverPopupModal(beautyScene, true);
            beautyScene.OnMessage("openDialog", dialogId);   // SendBeauty's and the talk's "openDialog" to the scene (scenestategame.cpp:8706, uitalkcinematic.cpp:1384)
            beautyScene.Enter();   // FUN_141ac8e90 + RestoreFollowCamera + SetBeautyShopCamera (uiscenegame.cpp:538,561,650)
            ShowBeautySceneMovie();   // UISceneEntity::vfunc_48 loads the scene's swf (uisceneentity.cpp:115-122)
            SetCameraEdit(true);   // the scene's open list: 0x4ef2 (uiservice.cpp:782-783)
            RefreshHomeMenuOnBeautyScene();   // then the own home's menu Refresh(true) (:784-788)
        }
        void LeaveBeautyScene()   // vfunc_49 @0x141ac8130; FUN_141ada610 closes 0x4ef2 (:1155-1156)
        {
            ReleaseItemDrag();
            live.Me.ClearHiddenSlots();
            MessageBoxQueue.Layer?.DrawOverPopupModal(beautyScene, false);
            MovieLayerHost.Layers.LeaveSubScene(Ms2.Ui.SubSceneId.BeautyShop);
            SetCameraEdit(false);
            beautyScene.Leave();
            CloseBeautySceneMovie();
        }
        beautyFlow.CreateController = () => CreateBeauty(live);
        beautyFlow.Show = c =>
        {
            EnterBeautyScene(0x4eee);
            c.Closed += LeaveBeautyScene;
            ShowBeauty(c);
        };
        beautyFlow.Log = m => GD.Print(m);
        beautyScene.Send = live.SendFunctionCube;
        beautyScene.IsInHome = () => (field ?? FindField(this))?.CameraModeId == Ms2.Formats.World.HomeCameraMode.ModeId;
        beautyScene.OnEnterPositionAndCamera = (portalId, npcId) => (field ?? FindField(this))?.EnterBeautyShopCamera(portalId, npcId);
        beautyScene.OnLeavePositionAndCamera = () => (field ?? FindField(this))?.LeaveBeautyShopCamera();
        beautyScene.DialogExit = () =>
        {
            if (beautyFlow.Current != null) beautyFlow.Current.RequestClose();   // UIBeautyShopDialog::OnMessage :651
            else if (beautyStyleFlow.Current != null) beautyStyleFlow.Current.RequestClose();
            else if (itemColoringFlow.Current != null) itemColoringFlow.Current.RequestClose();
            else if (itemEditFlow.Current != null) itemEditFlow.Current.RequestClose();
        };
        beautyScene.LeaveToField = LeaveBeautyScene;   // SetSubSceneId(0x620001d): no dialog is open, the scene alone goes back to the field
        beautyFlow.CreateCustomize = () => CreateBeautyCustomize(live);
        beautyFlow.SendOpenRequest = uid => live.SendBeauty(new BeautyOpenRequest(uid));   // SendBeauty (scenestategame.cpp:8714)
        beautyTalk = new BeautyTalkCommand
        {
            Shop = beautyFlow, Style = beautyStyleFlow, Coloring = itemColoringFlow, Edit = itemEditFlow, Log = m => GD.Print(m),
            TalkNpcId = () => live.TalkNpcRow?.Id ?? 0,   // UITalkManager::GetTalkNpcId @0x141b212f0 = CNpc::GetNpcId: the npc data id, not the field object id (the enter request carries it)
            Send = live.SendBeauty, EndTalk = () => live.EndTalk(),   // SendNpcTalkMode0
        };
        void OnRequested(BeautyReq req) => beautyFlow.OpenFor(req);
        void OnCubeSubScene(string cubeId) => EnterBeautySceneAlone(cubeId);   // OpenCubeSubScene (functioncubeobject.cpp:1059-1070)
        void OnTalkMovePlayer(int portalId, uint npcId) => beautyScene.OnMessage("moveMyPC", portalId, npcId);
        beautyStyleFlow.CreateController = () => CreateBeautyStyle(live);
        beautyStyleFlow.Show = c => { EnterBeautyScene(0x4f03); c.Closed += LeaveBeautyScene; ShowBeautyStyle(c); };
        beautyStyleFlow.Log = m => GD.Print(m);
        beautyStyleFlow.CreateCustomize = () => CreateBeautyCustomize(live);
        itemColoringFlow.CreateController = () => CreateItemColoring(live);
        itemColoringFlow.Show = c => { EnterBeautyScene(ItemColoringDialogController.UiId); c.Closed += LeaveBeautyScene; ShowItemColoring(c); };
        itemColoringFlow.Log = m => GD.Print(m);
        itemColoringFlow.CreateCustomize = () => CreateItemColoringCustomize(live);
        itemEditFlow.CreateController = () => CreateItemEdit(live);
        itemEditFlow.Show = c => { EnterBeautyScene(ItemEditDialogController.UiId); c.Closed += LeaveBeautyScene; ShowItemEdit(c); };
        itemEditFlow.Log = m => GD.Print(m);
        itemEditFlow.CreateCustomize = () => CreateBeautyCustomize(live);
        void OnBeautyPacket(byte[] body) => BeautyPacketRouter.Route(body, beautyFlow, beautyStyleFlow, m => GD.Print(m), itemColoringFlow, live.GameProfile, itemEditFlow);
        void SyncCustomizeItem(BeautyCustomize bc, int itemId)
        {
            if (bc == null) return;
            foreach (var w in live.Me.Equips) if (w.Id == itemId) bc.SyncItem(w);
            foreach (var w in live.Me.Outfit2) if (w.Id == itemId) bc.SyncItem(w);
        }
        void OnOwnItem(int itemId)   // vfunc_24 of the item event listeners (Customize first, then dialogs)
        {
            SyncCustomizeItem(beautyStyleFlow.Current?.Customize as BeautyCustomize, itemId);
            SyncCustomizeItem(itemEditFlow.Current?.Customize as BeautyCustomize, itemId);
            itemColoringFlow.Current?.Customize?.SyncItemById(itemId);   // Customize::vfunc_24 (@0x140cd3c60, customize.cpp:2201)
            itemColoringFlow.Current?.OnItemDyed(itemId);
            itemEditFlow.Current?.OnItemUpdated();   // vfunc_24 @0x1419bd210
            beautyFlow.Current?.OnItemEvent(itemId);   // vfunc_24 (uibeautyshopdialog.cpp:896-925)
        }
        // OnItemPutOn (scenestategame.cpp:3112-3123): with the beauty shop's sub scene the hub's vfunc_20 runs for slots 1, 3 and 2 only
        void OnOwnPutOn(Ms2.Net.Packets.EquipItem item)
        {
            if ((int)item.Slot is 1 or 2 or 3)
            {
                (beautyStyleFlow.Current?.Customize as BeautyCustomize)?.SyncEquipment();
                if (beautyFlow.Current is { } shop) shop.OnItemPutOn(item);
            }
        }
        void OnOwnSkinColor()   // hub slot 0 -> Customize::vfunc_25 then UIBeautyShopDialog::vfunc_25
        {
            (beautyFlow.Current?.Customize as BeautyCustomize)?.SaveColors();
            (beautyStyleFlow.Current?.Customize as BeautyCustomize)?.SaveColors();
            beautyFlow.Current?.OnItemEvent();
        }
        void OnOwnCodiTabChanged(bool active)   // NotifyChangeActiveMyCodiTab (uiitemcoloringdialog.cpp:561, uiitemeditdialog.cpp, and the two beauty windows)
        {
            itemColoringFlow.Current?.OnActiveMyCodiTabChanged(active);
            itemEditFlow.Current?.OnCodiTabChanged(active);
            beautyFlow.Current?.OnCodiTabChanged(active);        // uibeautyshopdialog.cpp:558
            beautyStyleFlow.Current?.OnCodiTabChanged(active);   // uibeautyshopstyledialog.cpp:1399
        }
        void CloseBeautyAll()
        {
            beautyFlow.Shutdown();
            beautyStyleFlow.Shutdown();
            itemColoringFlow.Shutdown();
            itemEditFlow.Shutdown();
            if (beautyScene.Active || beautyScene.KeysHeld) LeaveBeautyScene();
            live.Me.ClearHiddenSlots();
            OwnPlayer()?.LeaveWaitingSelect();
        }
        live.BeautyRequested += OnRequested;
        live.CubeSubSceneRequested += OnCubeSubScene;
        live.TalkMovePlayer += OnTalkMovePlayer;
        live.OwnItemUpdated += OnOwnItem;
        live.OwnSkinColor += OnOwnSkinColor;
        live.OwnCodiTabActiveChanged += OnOwnCodiTabChanged;
        live.Me.OwnItemPutOn += OnOwnPutOn;
        live.Me.Died += CloseBeautyAll;
        live.GameLinkLost += CloseBeautyAll;
        live.BeautyPacketReceived += OnBeautyPacket;
        unwatchBeauty = () =>
        {
            live.BeautyRequested -= OnRequested;
            live.CubeSubSceneRequested -= OnCubeSubScene;
            live.TalkMovePlayer -= OnTalkMovePlayer;
            live.OwnItemUpdated -= OnOwnItem;
            live.OwnSkinColor -= OnOwnSkinColor;
            live.OwnCodiTabActiveChanged -= OnOwnCodiTabChanged;
            live.Me.OwnItemPutOn -= OnOwnPutOn;
            live.Me.Died -= CloseBeautyAll;
            live.GameLinkLost -= CloseBeautyAll;
            live.BeautyPacketReceived -= OnBeautyPacket;
            beautyFlow.Shutdown();
            beautyStyleFlow.Shutdown();
            itemColoringFlow.Shutdown();
            itemEditFlow.Shutdown();
            // vfunc_52 / vfunc_56 (uiscenegame.cpp:481-485, 300-309): leaving the field runs vfunc_49, so a cube's scene
            // sends its close here too; a second Leave after the flow's own is a no-op
            beautyScene.Leave();
            CloseBeautySceneMovie();
            MessageBoxQueue.Layer?.DrawOverPopupModal(beautyScene, false);
            MovieLayerHost.Layers.LeaveSubScene(Ms2.Ui.SubSceneId.BeautyShop);
            SetCameraEdit(false);
            ReleaseItemDrag();
            OwnPlayer()?.LeaveWaitingSelect();
            beautyTalk = null;
            unwatchBeauty = null;
        };
    }

    // SlotOfKind (FUN_140f01070) is the controller's default.
    BeautyShopDialogController CreateBeauty(Ms2Godot.Net.LiveSession live)
    {
        var achieveLock = ItemColoringPayload.AchieveLock(live.Achieves);
        var tables = hudModel.Tables;
        BeautyShopDialogController cRef = null;
        var c = cRef = new BeautyShopDialogController
        {
            IsGms2 = live.GameProfile.IsGms2,
            CommitSendsPorted = true,
            StyleSelectPorted = true,
            CameraEnable = CameraEditEnable,   // m_1c8->SetEnableFlagIfHidden (uibeautyshopdialog.cpp:610-611)
            Sales = live.BeautySales,
            PlayerLevel = () => live.Me.User?.Level ?? 0,
            Send = live.SendBeauty,
            FeePriceText = (fee, amount) => ColoringShop(live).PriceText(fee.Type, fee.ItemId, (uint)amount, fee.IconTag),   // GetFeePriceText @0x14134a220
            NotEnough = fee => ColoringShop(live).ShowLackCurrency(fee.Type, fee.ItemId, 0),                          // FUN_14134a2e0 @0x14134a2e0
            Unavailable = () => ColoringShop(live).ShowLackCurrency(4, 0, 0),                                          // FUN_14134a120(4, 0, 0) (result 0x14)
            // packet mode 9 (uibeautyshopdialog.cpp:1538-1543): the item's name in the common string 0x996
            ItemNoticeText = id => hudModel.Tables.Common(0x996) is { Length: > 0 } t ? Ms2.Quest.ClientFormat.Format(t, hudModel.Tables.ItemName(id)) : null,
            // CanPayFee @0x14134a1d0 (unit_141347b10.cpp:574-620): the wallet of the fee's currency against the unsigned price
            CanPay = (fee, amount) => ColoringShop(live).CanPayFee(fee.Type, fee.ItemId, amount),
            CapSlotHidden = () => GemEquip.IsSlotHidden(live.Me.Gems, 0),   // PCGemEquip::IsSlotHidden (gemslot_2.cpp:219)
            IsEquipCap = () => live.Me.User != null
                && ((live.Me.Outfit2?.Any(e => e.Slot == EquipSlot.CP) ?? false) || (live.Me.Equips?.Any(e => e.Slot == EquipSlot.CP) ?? false)),
            // PC::FUN_141655e10 (pc.cpp:1364, @0x141655e10) = CEquipment::FUN_1411e1860(slot, 6, 0) (equipment.cpp:820-834): layers 5 down to 0,
            // the first item the player can use (PC::CanUseItem). Inferred, not recovered: the second outfit before the gear is the higher layer
            // winning, and the last item of each list as the top one. STILL-OPEN: the CanUseItem filter. An empty slot is 0 here as the port's
            // choice (the client dereferences the null item at uibeautyshopdialog.cpp:1848); no local player = null, as the `if (pPc)` guard at :1845.
            WornItem = slot => live.Me.User == null ? null
                : live.Me.Outfit2?.LastOrDefault(e => (int)e.Slot == slot) ?? live.Me.Equips?.LastOrDefault(e => (int)e.Slot == slot) ?? new Ms2.Net.Packets.EquipItem(),
            ItemName = id => tables.ItemName(id) ?? "",   // CStringTable::FUN_141811980(1, id) (uibeautyshopdialog.cpp:1944,2070)
            HasItemWithTag = BagHasUsableTag,             // g_143ab2a90.HasItemWithTag (IsCouponSaleActive @0x1418cbc00)
            ItemInfo = BuildBeautyItemInfo,
            HasItemData = id => tables.Items.Get(id) != null,   // FUN_14053f870
            IsFeatureEnabled = hudModel.IsFeatureEnabled,
            CurrentItemData = (id, mode, flags) => cRef.Customize is BeautyCustomize bc
                ? ItemColoringPayload.BuildBeautyItem(bc, id, mode, flags, tables, hudModel.IsFeatureEnabled, achieveLock)
                : null,
            SkinColorItem = () => WornEquipment.SkinColorItem(assets.Packs, live.Me.User?.Gender ?? 0),
            SkinColorData = id => cRef.Customize is BeautyCustomize bc
                ? ItemColoringPayload.BuildBeautySkinColor(bc, id, tables, hudModel.IsFeatureEnabled, achieveLock, cRef.ShopPalette)
                : null,
            // FUN_1418c7fe0 (uibeautyshopdialog.cpp): Customize::EquipItem @0x140cd1c90 (customize.cpp:1668) checks the gender, then equips
            // the kept item with its own colours and lengths
            EquipKept = item =>
            {
                if (item.Id == 0 || hudModel.Tables.Items.Get(item.Id) is not { } d || live.Me.User == null || !d.IsGenderAllowed(live.Me.User.Gender)) return;
                (cRef.Customize as BeautyCustomize)?.Equip(item, cRef.SlotOfKind(cRef.ShopKind));
            },
            EquipPreview = id =>
            {
                var d = hudModel.Tables.Items.Get(id);
                if (d == null || live.Me.User == null || !d.IsGenderAllowed(live.Me.User.Gender)) return;
                if (cRef.Customize is not BeautyCustomize cust) return;
                var item = cust.CreateItem(id);
                if (item != null) cust.Equip(item, cRef.SlotOfKind(cRef.ShopKind));
            },
            // CEquipment::FUN_1411e0c30 (equipment.cpp:653): an item of the id is among the player's shown items
            IsItemShown = id => live.Me.User != null
                && ((live.Me.Equips?.Any(e => e.Id == id) ?? false) || (live.Me.Outfit2?.Any(e => e.Id == id) ?? false)),
            SelectId = id => (cRef.Customize as BeautyCustomize)?.SelectId(id),   // EditItems::SelectId @0x140ccb680
            PlayHairApplyEffect = () => PlayApplyEffect(live, WaitingSelectState.SubHair),
            // Customize::ApplyPalette @0x140cd3220 / Customize::SetColors @0x140cd32f0 on the edit item
            ApplyPalette = (palette, color) => BeautyColorEdit(cRef)?.ApplyPalette(palette, color),
            SetColors = (value, slot) => BeautyColorEdit(cRef)?.SetColors(value, slot),
            // FUN_1418cae60 / FUN_1418caec0 (@0x1418c7d90): Customize::ShowSlot / HideSlot of the cap slot 6
            ApplyCapPreview = show =>
            {
                if (cRef.Customize is not BeautyCustomize cap) return;
                if (show) cap.ShowSlot((EquipSlot)6); else cap.HideSlot((EquipSlot)6);
            },
            OpenBill = data => ShowBill(live, data),
            BillIsOpen = () => BillOpen,
            CloseBill = () => { if (BillOpen) billDialog.Close(); },
            UpdateBill = price => { if (BillOpen) billDialog.UpdatePrice(price); },
            AchieveLocked = (id, grade) => live.Achieves.Find(id) != null && !live.Achieves.IsBeforeStartGrade(id, grade),
            AchieveRowLock = achieveLock,
            IsPaletteColorLocked = (pal, sn) => ItemColoringPayload.IsPaletteColorLocked(
                tables.ColorPalettes, (uint)pal, (uint)sn, achieveLock),
        };
        c.ShowNotice += SystemNoticeText;
        return c;
    }

    /// <summary>
    /// The own-avatar Customize over the live own player (<see cref="BeautyOwnAvatar"/>): the preview dresses the same lists the
    /// 3D avatar copy redraws from. Null without a worn item (CloneItems::Init @0x140ccf010 fails), so the flows stay shut as for
    /// no Customize. Commit sends (SendColors/SendAdded/SendModified/SendRemoved) are wired by <see cref="BeautyShopFlow.Open"/>
    /// via <see cref="BeautyShopDialogController.WireCommit"/>.
    /// </summary>
    BeautyCustomize CreateBeautyCustomize(Ms2Godot.Net.LiveSession live)
    {
        if (live.Me.User == null || live.Me.Equips == null || live.Me.Equips.Count + (live.Me.Outfit2?.Count ?? 0) == 0) return null;
        var tables = hudModel.Tables;
        var slots = new BeautyItemSlots(tables.Items.Get, tables.ItemModels.Get)
        {
            Customize = tables.ItemModels.CustomizeFor,
            Tables = tables,   // InitColorsFromPalette
        };
        // FUN_141420b30 over what the own player wears (unit_141420a70.cpp:39)
        EquipItem Hand(int slot, int layer, bool usable) => live.Me.Equips?.FirstOrDefault(w => (int)w.Slot == slot
            && WornEquips.Layer(w, Ms2Godot.Net.LiveSession.WornLayer) == layer && (!usable || live.CanUseOwnItem(w)));
        slots.WornPairSlot = d => slots.PairSlotOf(d, (slot, layer) => Hand(slot, layer, false), slot => Hand(slot, 1, true) ?? Hand(slot, 0, true),
            hudModel.IsFeatureEnabled(0xda), w => ItemLevels.Of(InventoryController.ToItem(w, tables.Items))?.Total ?? 0);
        var avatar = new BeautyOwnAvatar(live.Me, Ms2Godot.Net.LiveSession.WornLayer,
            id => WornEquipment.IsCustomizeKind(tables.Items.Get(id), tables.ItemModels))
        {
            TakenOff = live.AutoEquip.ExcludeFromAutoEquip,
            SkinChanged = (c0, c1) => live.PreviewOwnSkinColor(new SkinColor(UserSkinColor.UnpackRgb(c0), UserSkinColor.UnpackRgb(c1))),
        };
        return new BeautyCustomize(avatar)
        {
            IsTopBottom = i => slots.IsTopBottom(tables.Items.Get(i.Id)),
            IsTwoHanded = i => slots.IsTwoHanded(tables.Items.Get(i.Id)),
            SlotOfId = slots.SlotOfId,
            IsAvatarColorId = id => id == WornEquipment.SkinColorItem(assets.Packs, live.Me.User?.Gender ?? 0),
            NewItem = slots.NewItem,
            HasItemData = i => tables.Items.Get(i) != null,
            IsHairId = id => tables.ItemModels.ForItem(tables.Items.Get(id))?.FirstSlotType == (int)EquipSlot.HR,
            IsCapAttachId = id => tables.ItemModels.ForItem(tables.Items.Get(id))?.CapAttach == true,
            NextUid = () => --beautyPreviewUid,   // GenerateUniqueId is not recovered: a preview uid never meets a real one
            DragHost = CreateItemDragHost(live),
            DragModelOf = id => tables.ItemModels.CustomizeFor(tables.Items.Get(id)),
            DragSpeeds = ItemDragConstants(),
        };
    }

    /// <summary>The colour edit (<see cref="ItemColoringOwnCustomize"/>) over the shop's own Customize; null when the shop has none.</summary>
    ItemColoringOwnCustomize BeautyColorEdit(BeautyShopDialogController c)
    {
        if (c.Customize is not BeautyCustomize cust) return null;
        var tables = hudModel.Tables;
        return new ItemColoringOwnCustomize(cust, tables.ColorPalettes, id =>
        {
            var d = tables.Items.Get(id);
            return d != null && d.ItemPreset != 0 && tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 2;   // FUN_14053d020
        }) { OwnerPalette = c.ShopPalette };
    }

    /// <summary>
    /// The item colour dialog's Customize (<see cref="ItemColoringOwnCustomize"/>) over the same own-avatar Customize as the shop; null
    /// without a worn item. STILL-OPEN: see <see cref="ItemColoringOwnCustomize"/>.
    /// </summary>
    IItemColoringCustomize CreateItemColoringCustomize(Ms2Godot.Net.LiveSession live)
    {
        var cust = CreateBeautyCustomize(live);
        if (cust == null) return null;
        var tables = hudModel.Tables;
        return new ItemColoringOwnCustomize(cust, tables.ColorPalettes, id =>
        {
            var d = tables.Items.Get(id);
            return d != null && d.ItemPreset != 0 && tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 2;   // FUN_14053d020
        });
    }

    /// <summary>The beauty sub scene's own movie (the exit button), loaded as the scene is entered.</summary>
    void ShowBeautySceneMovie()
    {
        CloseBeautySceneMovie();
        var c = new SceneGameBeautyShopController { Scene = beautyScene };
        var m = beautySceneMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_49: ASScene::Leave, then the swf goes (FUN_1422dc080).</summary>
    void CloseBeautySceneMovie()
    {
        var m = beautySceneMovie;
        if (m == null) return;
        beautySceneMovie = null;
        (m.Host.Controller as SceneGameBeautyShopController)?.Leave();
        m.Host.Unload();
        m.QueueFree();
    }

    void ShowBeauty(BeautyShopDialogController c)
    {
        if (beautyMovie != null) { beautyMovie.Host.Unload(); beautyMovie.QueueFree(); beautyMovie = null; beautyGuideVideo = null; }
        var m = beautyMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        m.View.Blocked = () => BillOpen || c.InputOff;   // the bill is modal (UIModalDialog vfunc_8 @0x141a55380): no mouse reaches the shop, and its move and attack channels of s_keyInput are held (BillDialogController is a ModalDialogController); after a buy the root's input stays off until the answer (:1860)
        // BeautyShopDialog.initData -> m_movieGuideDialog.initData(guideCategory, guideMoviePath) puts a looped VideoPlayer (m_moviePlayer,
        // 320x200) in m_movie and plays the path (Common/Customize_Hair.usm, Customize_MakeUp.usm); the host draws its picture. close
        // stops and nulls the player (the host stops with it), and the video is the movie's child: it goes with the dialog.
        m.AddChild(beautyGuideVideo = new MovieVideo(m, assets.Packs, () => m.Host.Child("m_movieGuideDialog") is { } g ? m.Host.Get(g, "m_moviePlayer") : null));
        c.Unloaded += () => { m.Host.Unload(); m.QueueFree(); if (beautyMovie == m) { beautyMovie = null; beautyGuideVideo = null; } };
        GD.Print($"beauty shop: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>WriteItemInfo (@0x140f324f0, charactercustomizepayloadwriters.cpp:128-146) shared by BeautyShopDialog and BeautyStyleDialog.</summary>
    IReadOnlyList<(string Name, object Value)> BuildBeautyItemInfo(int id) =>
        ItemColoringPayload.BuildBeautyItemInfo(hudModel.Tables, id);

    /// <summary>The saved-styles dialog's controller with the host-set parts (UIBeautyShopStyleDialog, uibeautyshopstyledialog.cpp).
    /// The NPC talk's "BeautyStyleDialog" action opens it (<see cref="BeautyTalkCommand"/>, uitalkcinematic.cpp:1190).</summary>
    BeautyStyleDialogController CreateBeautyStyle(Ms2Godot.Net.LiveSession live)
    {
        BeautyStyleDialogController cRef = null;
        var c = cRef = new BeautyStyleDialogController
        {
            Send = live.SendBeauty,
            Sales = live.BeautySales,
            PlayerLevel = () => live.Me.User?.Level ?? 0,
            ItemName = id => hudModel.Tables.ItemName(id),
            Language = () => GameOptions.Language,   // GetLanguage
            ItemInfo = BuildBeautyItemInfo,
            CloneWorn = uid => (live.Me.Outfit2?.FirstOrDefault(e => e.Uid == uid) ?? live.Me.Equips?.FirstOrDefault(e => e.Uid == uid))?.Clone(),
            CapSlotHidden = () => GemEquip.IsSlotHidden(live.Me.Gems, 0),   // PCGemEquip::IsSlotHidden (gemslot_2.cpp:219)
            IsEquipCap = () => live.Me.User != null
                && ((live.Me.Outfit2?.Any(e => e.Slot == EquipSlot.CP) ?? false) || (live.Me.Equips?.Any(e => e.Slot == EquipSlot.CP) ?? false)),
            FeePriceText = (fee, amount) => ColoringShop(live).PriceText(fee.Type, fee.ItemId, (uint)amount, fee.IconTag),   // GetFeePriceText @0x14134a220
            CanPay = (fee, amount) => ColoringShop(live).CanPayFee(fee.Type, fee.ItemId, amount),                            // CanPayFee @0x14134a1d0
            NotEnoughFee = fee => ColoringShop(live).ShowLackCurrency(fee.Type, fee.ItemId, 0),                              // FUN_14134a2e0
            NotEnough = () => { if (cRef.Shop?.Payment is { } p) ColoringShop(live).ShowLackCurrency(p.Type, p.ItemId, 0); },
            Unavailable = () => ColoringShop(live).ShowLackCurrency(4, 0, 0),                                              // FUN_14134a120(4, 0, 0) (result 0x14)
            IsGenderAllowed = id => hudModel.Tables.Items.Get(id) is not { } d || live.Me.User == null || d.IsGenderAllowed(live.Me.User.Gender),
            // Customize::EquipItem @0x140cd1c90 (FUN_140f07a60): previews the saved style with its colours and appearance floats
            EquipSaved = saved =>
            {
                var d = hudModel.Tables.Items.Get(saved.Id);
                if (d == null || live.Me.User == null || !d.IsGenderAllowed(live.Me.User.Gender)) return false;
                if (cRef.Customize is not BeautyCustomize cust) return false;
                var item = cust.CreateItem(saved.Id);
                if (item == null) return false;
                item.Color = saved.Color;
                if (saved.Appearance is { Length: > 0 } app) item.Appearance = (float[])app.Clone();
                cust.Equip(item, BeautyStyleDialogController.SlotOfKind(cRef.ShopKind));
                return true;
            },
            SelectId = id => (cRef.Customize as BeautyCustomize)?.SelectId(id),
            PlayHairApplyEffect = () => PlayApplyEffect(live, WaitingSelectState.SubHair),
            ApplyCapPreview = show =>
            {
                if (cRef.Customize is not BeautyCustomize cap) return;
                if (show) cap.ShowSlot((EquipSlot)6); else cap.HideSlot((EquipSlot)6);
            },
            // PC::FUN_141655e10(slot): the top layer worn item of the slot, as the shop's WornItemId
            WornItemUid = slot => live.Me.User == null ? 0
                : (live.Me.Outfit2?.LastOrDefault(e => (int)e.Slot == slot) ?? live.Me.Equips?.LastOrDefault(e => (int)e.Slot == slot))?.Uid ?? 0,
            OpenBill = data => ShowBill(live, data),
            BillIsOpen = () => BillOpen,
            CloseBill = () => { if (BillOpen) billDialog.Close(); },
        };
        c.ApplyTables(hudModel.Tables);
        c.ShowNotice += SystemNoticeText;   // ShowSystemNotice(text, type, bLog)
        return c;
    }

    /// <summary>PlayHairApplyEffect (@0x140f01350, the hair sub-state 0x50) and the item edit's vfunc_24 (@0x1419bd210,
    /// uiitemeditdialog.cpp:350-371, the cap sub-state 0x4c): with a local player, state 0xe if it is not in it, the sub-state
    /// (PCBase::FUN_14166cc40), then the CommonResource +0x2e0 effect (<see cref="WaitingSelectState.CustomizingFinishEffectKey"/>) on it.</summary>
    void PlayApplyEffect(Ms2Godot.Net.LiveSession live, int subState)
    {
        if (live == null || OwnPlayer() is not { } pc) return;
        pc.EnsureWaitingSelectAndSub(subState);
        live.PlayOwnCommonEffect(WaitingSelectState.CustomizingFinishEffectKey);
    }

    void ShowBeautyStyle(BeautyStyleDialogController c)
    {
        if (beautyStyleMovie != null) { beautyStyleMovie.Host.Unload(); beautyStyleMovie.QueueFree(); beautyStyleMovie = null; }
        var m = beautyStyleMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        m.View.Blocked = () => BillOpen || c.InputOff;
        c.Unloaded += () => { m.Host.Unload(); m.QueueFree(); if (beautyStyleMovie == m) beautyStyleMovie = null; };
        GD.Print($"beauty style: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>The item colour dialog's controller with the host-set parts (uiitemcoloringdialog.cpp:707, 1050, 1085).</summary>
    ItemColoringDialogController CreateItemColoring(Ms2Godot.Net.LiveSession live)
    {
        var achieveLock = ItemColoringPayload.AchieveLock(live.Achieves);
        var tables = hudModel.Tables;
        ItemColoringDialogController cRef = null;
        var c = cRef = new ItemColoringDialogController
        {
            IsGms2 = live.GameProfile.IsGms2,
            Sales = live.BeautySales,
            PlayerLevel = () => live.Me.User?.Level ?? 0,
            Send = live.SendBeauty,
            ItemCount = id => live.ItemCount(id, 0),   // FUN_140a5f180(id, 0): the items the character can use
            CouponCountOfTag = tag => (int)Ms2.Ui.Shop.ShopController.CountItemsByTag(live.Items.All, tables.Items, tag, itemUse.Error, 0),
            GuildFund = () => live.Guilds?.Info?.Fund ?? 0,
            ItemName = id => tables.ItemName(id) ?? "",
            EquippedRows = () => OwnColoringRows(live),
            FindWornItem = uid => live.Me.EquipByUid(uid) is { } eq ? InventoryController.ToItem(eq, tables.Items) : null,   // FUN_1419afcd0 (uiitemcoloringdialog.cpp:902)
            FeePriceText = (fee, amount) => ColoringShop(live).PriceText(fee.Type, fee.ItemId, (uint)amount, fee.IconTag),   // GetFeePriceText @0x14134a220
            NotEnough = fee => ColoringShop(live).ShowLackCurrency(fee.Type, fee.ItemId, 0),                          // FUN_14134a2e0 @0x14134a2e0
            OpenBillDialog = b => ShowBill(live, new BillData
            {
                Answer = cRef.OnBillAnswer,
                Category = b.Category,
                Rows = new() { (b.Detail, b.PriceText) },
                ShopKind = 0,
                FeeType = b.Fee?.Type ?? 0,
                FeeItemId = b.Fee?.ItemId ?? 0,
                FeeIconTag = "",   // UIItemColoringDialog::OpenBill (@0x1419b0ef0, uiitemcoloringdialog.cpp:1107-1109) leaves m_40 empty
                Price = b.Total,
                Checked = b.CouponOffered,
                CheckText = b.CouponLabel ?? "",
                Warning = tables.Common(0x997) ?? "",
            }),
            CloseBillDialog = () => { if (BillOpen) billDialog.Close(); },
            UpdateBillPrice = price => { if (BillOpen) billDialog.UpdatePrice(price); },
            IsBillOpen = () => BillOpen,
            IsFeatureEnabled = hudModel.IsFeatureEnabled,
            IsPaletteColorLocked = (pal, sn) => ItemColoringPayload.IsPaletteColorLocked(tables.ColorPalettes, pal, sn, achieveLock),
            IsAchieveLocked = (id, grade) => !live.Achieves.IsBeforeStartGrade(id, grade),   // FUN_140f01800 (uibeautyshopstyledialog.cpp:581)
            // FUN_140f32290 / FUN_140f328a0 (unit_140f32290_charactercustomizepayloadwriters.cpp:99-176)
            CurrentItemData = () => cRef.Customize is ItemColoringOwnCustomize own
                ? ItemColoringPayload.BuildCurrentItem(own, tables, hudModel.IsFeatureEnabled, achieveLock)
                : null,
            ResetItemData = () => cRef.Customize is ItemColoringOwnCustomize own
                ? ItemColoringPayload.BuildResetItem(own, tables, hudModel.IsFeatureEnabled, achieveLock)
                : null,
            EnsurePoseSub = sub => OwnPlayer()?.EnsureWaitingSelectAndSub(sub),
            SetPoseSub = sub => OwnPlayer()?.SetWaitingSelectSub(sub),
            PlayDyeAppliedEffect = () => live.PlayOwnCommonEffect(WaitingSelectState.CustomizingFinishEffectKey),
            ClockMs = () => (uint)Time.GetTicksMsec(),
            CameraEnable = CameraEditEnable,              // m_2d8->SetEnableFlagIfHidden (vfunc_15 @0x1419ac940, uiitemcoloringdialog.cpp:359)
        };
        c.NoticeText += SystemNoticeText;
        c.Closed += () => { if (BillOpen) billDialog.Close(); };
        return c;
    }

    /// <summary>
    /// BuildItems' worn-item list over the live own player (<see cref="ItemColoringDialogController.WornRows"/>); the model test
    /// (CEquipItem::FUN_1411dcda0) scans the item's models for a shader-textured mesh (<see cref="Ms2Godot.Net.EquipApplier.HasModelTexture"/>).
    /// </summary>
    IReadOnlyList<ColoringRow> OwnColoringRows(Ms2Godot.Net.LiveSession live)
    {
        var t = hudModel.Tables;
        long now = live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var record = live.Me.ToPcInfo(now);
        return ItemColoringDialogController.WornRows(WornEquipment.Of(record, t.Items), record.Gender, record.CodiActive,
            hudModel.IsFeatureEnabled(0x8e), it => it.Record != null && live.CanUseOwnItem(it.Record),   // MyPC::CanUseItem (pc.cpp:4683)
            it => ColoringModels().HasModelTexture(it.ItemId, record.Gender), id => hudModel.Tables.ItemName(id) ?? "", t.Items, t.ItemModels);
    }

    ShopController ColoringShop(Ms2Godot.Net.LiveSession live) => liveShop ??= CreateShopController(live);

    Ms2Godot.Net.EquipApplier coloringModels;

    /// <summary>The item models the colouring list scans, loaded once and kept (the applier caches each file).</summary>
    Ms2Godot.Net.EquipApplier ColoringModels() => coloringModels ??=
        new Ms2Godot.Net.EquipApplier(assets.Packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), assets.Packs));

    void ShowItemColoring(ItemColoringDialogController c)
    {
        if (itemColoringMovie != null) { itemColoringMovie.Host.Unload(); itemColoringMovie.QueueFree(); itemColoringMovie = null; }
        var m = itemColoringMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        m.View.Blocked = () => BillOpen || c.InputLocked;
        c.Unloaded += () => { m.Host.Unload(); m.QueueFree(); if (itemColoringMovie == m) itemColoringMovie = null; };
        GD.Print($"item coloring: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>The item edit dialog's controller (UIItemEditDialog, uiitemeditdialog.cpp:241-402): Customize commit sends
    /// and camera edit 0x4ef2 wired via <see cref="ItemEditDialogController.WireCustomizeSends"/> and <see cref="SetCameraEdit"/>.</summary>
    ItemEditDialogController CreateItemEdit(Ms2Godot.Net.LiveSession live) => new()
    {
        Send = p => live?.SendBeauty(p),
        Talking = () => live?.IsTalking() ?? false,   // vfunc_67: SendNpcTalkMode0 while a talk is open (uiitemeditdialog.cpp:226-227)
        EndTalk = () => live?.EndTalk(),
        CameraEditOpen = SetCameraEdit,               // m_1a8 = FindCameraEditDialog(0x4ef2) (uiitemeditdialog.cpp:252)
        CameraEnable = CameraEditEnable,              // m_1a8->SetEnableFlagIfHidden (vfunc_15 @0x1419bcd90)
        PlayApplyEffect = () => PlayApplyEffect(live, WaitingSelectState.SubCap),   // vfunc_24 (:350-371)
        GuideText = () => Ms2.Ui.FeatureElements.Constants(assets.Packs).String("mirrorGuideMoviePath", ""),   // the guide movie's path (:247)
    };

    void ShowItemEdit(ItemEditDialogController c)
    {
        if (itemEditMovie != null) { itemEditMovie.Host.Unload(); itemEditMovie.QueueFree(); itemEditMovie = null; }
        var m = itemEditMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () => { m.Host.Unload(); m.QueueFree(); if (itemEditMovie == m) itemEditMovie = null; };
        GD.Print($"item edit: load={m.Loaded}");
        uiRoot.AddChild(m);
    }
}
