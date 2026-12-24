using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The item lock: CItemLockManager (the session's <see cref="ItemLockBook"/>, the ItemLock packets 0xDB) and its dialog
/// UIItemLockDialog (0x4f08) with its C++ side as <see cref="ItemLockDialogController"/>. Live only: the inventory's lock
/// button opens it, docks it beside the inventory (vfunc_43 / vfunc_66), syncs inventory buttons/seals on load, unload and
/// tab change, refreshes slots on lock packets, and runs vfunc_15 per frame. The shop sell and trade add run
/// CanUseItem (ItemTradeRules.NotLocked in ShopController.CanSellItem and InventoryController.TryAddToTrade).
/// </summary>
public partial class HudScene
{
    ItemLockDialogController itemLock;       // from open until the close
    MovieDialog itemLockMovie;               // the movie, from open until the unload

    bool ItemLockOpen => itemLock != null && !itemLock.IsClosed;

    /// <summary>CUIService::ToggleDialog(0x4f08).</summary>
    void ToggleItemLock()
    {
        if (GivesItem(itemLock, uid => itemLock.Pick(uid))) return;
        if (ItemLockOpen) { itemLock.Close(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item lock: needs the live session"); return; }
        if (itemLockMovie != null) { itemLockMovie.Host.Unload(); itemLockMovie.QueueFree(); itemLockMovie = null; }
        var book = live.LockBook;
        book.Send = live.SendLock;
        book.Find = live.Items.Get;
        book.CanBeLocked = rec => ItemLockDialogController.CanBeItemLocked(rec, hudModel.Tables.Items.Get(rec.Id));
        var c = new ItemLockDialogController
        {
            FirstItem = ChangeItem,
            Book = book,
            Now = () => live.GameSession?.ServerTime ?? 0,
            FindItem = uid => live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, hudModel.Tables.Items) : null,
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            LinkItem = ChatLog.LinkItem,
            OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null,
        };
        c.InventoryWindowPos += _ =>
        {
            if (inventory == null || inventory.IsClosed) OpenInventory();
            itemLock?.PlaceBesideOpenedInventory();
        };
        c.Button += name => GD.Print($"item lock: {name} is not ported");
        c.NoticeText += SystemNoticeText;
        c.InventoryButtons += InventoryButtonsAndFlags;
        c.InventoryReset += () => { if (inventory is { IsClosed: false }) inventory.AddFlags(); };
        c.InventorySlotRefresh += uid => inventory?.RefreshItemSlot(uid);
        c.Unloaded += () =>
        {
            itemLockMovie?.Host.Unload(); itemLockMovie?.QueueFree(); itemLockMovie = null;
        };
        itemLock = c;
        itemLockMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item lock: load={itemLockMovie.Loaded}");
        uiRoot.AddChild(itemLockMovie);
        c.PlaceBesideInventory();
    }
}
