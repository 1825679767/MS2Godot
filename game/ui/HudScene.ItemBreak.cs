using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The item dismantle: CItemBreakManager (the session's <see cref="ItemBreakManager"/>, the ItemDismantle packets 0x96) and its
/// dialogs UIItemBreakDialog (0x4e8d) and UIItemBreakDonationDialog (0x4e8e) as <see cref="ItemBreakDialogController"/>.
/// Live only: the inventory's break button opens the break dialog, and a UI interact object opens either
/// (<see cref="OpenInteractDialog"/>).
/// </summary>
public partial class HudScene
{
    ItemBreakDialogController itemBreak;     // from open until the close
    MovieDialog itemBreakMovie;              // the movie, from open until the unload

    bool ItemBreakOpen => itemBreak != null && !itemBreak.IsClosed;

    /// <summary>
    /// A UI interact object's dialog (CInteractUIObject::vfunc_2, interactobject.cpp:1045-1056): GetUISwfEntity finds it by
    /// its type name, trimmed, without case (uiswfentitymanager.cpp:693-727), a non-empty value is given to it (m_170) and
    /// CUIService::OpenDialog opens it (an open one stays). The swf names the interact rows use are ItemBreakDialog,
    /// ItemBreakDonationDialog, WorldmapDialog with "missionAttack", BlueMarbleGameDialog, CardReverseGameDialog,
    /// GameMakerMainDialog and WeddingBillboardDialog. Returns its ui class id, or 0 when nothing opens.
    /// </summary>
    int OpenInteractDialog(string swf, string value)
    {
        string name = (swf ?? "").Trim();
        bool donation = name.Equals("ItemBreakDonationDialog", StringComparison.OrdinalIgnoreCase);
        if (donation || name.Equals("ItemBreakDialog", StringComparison.OrdinalIgnoreCase))
        {
            int id = donation ? ItemBreakDialogController.DonationUiId : ItemBreakDialogController.UiId;
            if (!(ItemBreakOpen && itemBreak.Id == id)) ToggleItemBreak(donation);
            return ItemBreakOpen && itemBreak.Id == id ? id : 0;
        }
        if (name.Equals("WorldmapDialog", StringComparison.OrdinalIgnoreCase))
        {
            if (!WorldMapOpen) OpenWorldMap(value);
            return WorldMapOpen ? WorldMapController.UiId : 0;
        }
        if (name.Equals("WeddingBillboardDialog", StringComparison.OrdinalIgnoreCase)) return OpenWeddingBillboard();
        if (OpenMinigameDialog(name) is var mini and not 0) return mini;
        NotApplied.Print($"interact dialog '{name}' value '{value}': not ported (STILL-OPEN)");
        return 0;
    }

    bool InteractDialogClosed(int id) =>
        id == WorldMapController.UiId ? !WorldMapOpen
        : id is BlueMarbleGameDialogController.UiId or CardReverseGameDialogController.UiId or GameMakerMainDialogController.UiId ? MinigameDialogClosed(id)
        : id == WeddingBillboardDialogController.UiId ? !WeddingBillboardOpen
        : id is not (ItemBreakDialogController.UiId or ItemBreakDialogController.DonationUiId) || !ItemBreakOpen || itemBreak.Id != id;

    void CloseInteractDialog(int id)
    {
        if (id == WorldMapController.UiId) { if (WorldMapOpen) worldMapSide.Close(); return; }
        if (id is BlueMarbleGameDialogController.UiId or CardReverseGameDialogController.UiId or GameMakerMainDialogController.UiId) { CloseMinigameDialog(id); return; }
        if (id == WeddingBillboardDialogController.UiId) { if (WeddingBillboardOpen) weddingBillboard.Close(); return; }
        if (id == InventoryController.UiId) { CloseInventoryScripted(); return; }   // OnResponseCube 0x20 (scenestategame.cpp:10383)
        if (!InteractDialogClosed(id)) itemBreak.Close();
    }

    Ms2Godot.Net.LiveSession wiredBreakLive;

    /// <summary>Wires CItemBreakManager's eligibility, skin-reward, gem, gacha, pet, and high-option checks once per HUD+session.</summary>
    ItemBreakManager WireBreakManager(Ms2Godot.Net.LiveSession live)
    {
        if (ReferenceEquals(wiredBreakLive, live)) return live.BreakManager;
        wiredBreakLive = live;
        return live.BreakManager.EnsureWired(this, (this, live), static (mgr, s) => s.Item1.ApplyBreakManagerWiring(mgr, s.live));
    }

    void ClearWiredBreakManager()
    {
        wiredBreakLive?.BreakManager.ClearWired(this);
        wiredBreakLive = null;
    }

    void ApplyBreakManagerWiring(ItemBreakManager mgr, Ms2Godot.Net.LiveSession live)
    {
        var tables = hudModel.Tables;
        bool isNa = live.GameProfile.IsGms2 || tables.Locale == "NA";
        mgr.Find = uid => live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, tables.Items) : null;
        mgr.Exists = uid => live.Items.Get(uid) != null;      // RemoveMissingItems runs per frame: no Item built
        mgr.Send = p => live.SendItemDismantle(p);
        mgr.Text = key => tables.Common(key) ?? key;
        mgr.Common = id => tables.Common(id) ?? "";
        mgr.ServerTime = () => live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        mgr.NoticeKey = SystemNotice;
        mgr.NoticeId = (id, arg) =>
        {
            string text = tables.Common(id);
            SystemNoticeText(arg == int.MinValue ? text : ClientFormat.Format(text, arg));
        };
        mgr.NoticeCount = (id, min, max) => SystemNoticeText(ClientFormat.Format(tables.Common(id), min, max));
        mgr.ShowBox = MessageBoxQueue.Show;
        mgr.InputText = d => MessageBoxLayer.Instance?.Controller?.InputText(d) ?? "";
        mgr.Sound = key => FieldAudio.Instance?.PlayUi(key);
        mgr.ItemName = item => ItemTooltip.FormatName(tables, item);
        mgr.TextColor = tables.Items.TextColor;
        mgr.SummonedPetUid = () => live.SummonedPetUid;
        mgr.CanUseItem = item => ItemTradeRules.NotLocked(item, mgr.ServerTime(), out _);
        mgr.HasIngredients = id => tables.BreakIngredients.BreakItem(id) is { Count: > 0 };
        mgr.SkinHasReward = item => ItemBreakIngredientTable.HasMeratSkinBreakReward(item?.Data, item?.Rarity ?? 0, isNa);
        mgr.GemsBreakable = ItemBreakManager.AreGemsBreakable;
        mgr.SkinFeature = () => hudModel.IsFeatureEnabled(0x3a);
        mgr.BlockAdd = item => item?.Record != null && ItemEnchantBook.NeedsRefund(item.Record);
        mgr.HighSaOption = item => ItemBreakManager.HighSaOptionText(item, hudModel);
        mgr.GachaBox = item => ItemBreakManager.IsGachaBoxBreakable(item, tables.GachaBoxes, tables.Items);
        mgr.Shutdown = live.ContentShutdown.IsShutdown;
    }

    /// <summary>CUIService::ToggleDialog(0x4e8d / 0x4e8e): one of the two at a time (<see cref="ItemBreakDialogController.Toggle"/>).</summary>
    void ToggleItemBreak(bool donation)
    {
        switch (ItemBreakDialogController.Toggle(ItemBreakOpen ? itemBreak.Id : 0, donation ? ItemBreakDialogController.DonationUiId : ItemBreakDialogController.UiId))
        {
            case ItemBreakDialogController.ToggleAnswer.Close: itemBreak.Close(); return;
            case ItemBreakDialogController.ToggleAnswer.Refuse: return;
        }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item break: needs the live session"); return; }
        if (ItemLockOpen) { GD.Print("item break: refused while the item lock dialog is open"); return; }
        if (itemBreakMovie != null) { itemBreakMovie.Host.Unload(); itemBreakMovie.QueueFree(); itemBreakMovie = null; }
        var mgr = WireBreakManager(live);
        var c = new ItemBreakDialogController(donation)
        {
            Mgr = mgr,
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            LinkItem = ChatLog.LinkItem,
            ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),
            PreviewItem = item => OpenItemPreview(item, 0),
            OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null,
        };
        c.InventoryWindowPos += _ =>
        {
            // the inventory's "openWindowPos": it opens beside the asking dialog
            if (inventory == null || inventory.IsClosed) OpenInventory();
            itemBreak?.PlaceBesideOpenedInventory();
        };
        c.Button += name => GD.Print($"item break: {name} is not ported");
        void OnPacket(ItemDismantlePacket p) => mgr.OnPacket(p);
        live.ItemDismantleReceived += OnPacket;
        c.Sound += key => FieldAudio.Instance?.PlayUi(key);
        c.InventoryButtons += InventoryButtonsAndFlags;
        c.InventoryReset += () => { if (inventory is { IsClosed: false }) inventory.AddFlags(); };
        c.InventorySlotRefresh += uid => inventory?.RefreshItemSlot(uid);
        c.Unloaded += () =>
        {
            live.ItemDismantleReceived -= OnPacket;
            itemBreakMovie?.Host.Unload(); itemBreakMovie?.QueueFree(); itemBreakMovie = null;
        };
        itemBreak = c;
        BindBoxAnswers();
        itemBreakMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item break: load={itemBreakMovie.Loaded}");
        uiRoot.AddChild(itemBreakMovie);
        c.PlaceBesideInventory();
    }

    /// <summary>--uigen-open itembreak: the dialog on a local manager with one item in the bag, for the gallery (no server).</summary>
    void OpenItemBreakShot()
    {
        int id = new[] { 11300001, 12000001, 20000001 }.FirstOrDefault(i => !string.IsNullOrEmpty(hudModel.Tables.ItemName(i)));
        if (id == 0) { GD.Print("item break shot: no item"); return; }
        var item = Item.Create(hudModel.Tables.Items, id, 3);
        item.Uid = 1; item.Rarity = 3;
        item.Record = new EquipItem { Id = id, Uid = 1 };
        var mgr = new ItemBreakManager { Send = _ => { }, Find = u => u == 1 ? item : null, ShowBox = MessageBoxQueue.Show };
        mgr.Text = key => hudModel.Tables.Common(key) ?? key;
        mgr.ItemName = i => ItemTooltip.FormatName(hudModel.Tables, i);
        mgr.TextColor = hudModel.Tables.Items.TextColor;
        var c = new ItemBreakDialogController(false) { Mgr = mgr };
        c.Unloaded += () => { itemBreakMovie?.Host.Unload(); itemBreakMovie?.QueueFree(); itemBreakMovie = null; };
        itemBreak = c;
        itemBreakMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(itemBreakMovie);
        mgr.OnPacket(new ItemDismantlePacket(1) { Uid = 1, Slots = new[] { new DismantleSlot(0, 1, 1) } });
    }

    /// <summary>The item break and lock dialogs' load and unload (uiinventorydialog.cpp:2340-2362, uiitemlockdialog.cpp:160-185):
    /// the inventory's UpdateButtonState, then FUN_141999e00 (m_19c = 7).</summary>
    void InventoryButtonsAndFlags()
    {
        inventory?.ItemDialogChanged();
    }
}
