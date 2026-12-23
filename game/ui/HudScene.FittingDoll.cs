using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The fitting doll window, UIFittingDollDialog (0x4e77, movie uifittingdolldialog) as <see cref="FittingDollDialogController"/>.
/// Opens from the action key (0xe, FittingDollAction::vfunc_2 @0x14095b940, actionkeyobject.cpp:2155) on a spawned
/// <see cref="FittingDollEntity"/> (or directly via <see cref="OpenFittingDoll"/>). The FittingDoll messages
/// (CSceneStateGame::OnFittingDoll @0x14172b350) update <see cref="Ms2Godot.Net.LiveSession.FittingDolls"/> and the open
/// window: equip / unequip (modes 6, 7) set DAT_143af25f8, mode 0xb shows FUN_14121b840 notices, and pose results 0x17 / 0x18
/// (mode 8, feature 0xd4) show common string boxes.
/// </summary>
public partial class HudScene
{
    FittingDollDialogController fittingDoll;
    MovieDialog fittingDollMovie;
    System.Action unwatchFittingDoll;

    bool FittingDollOpen => fittingDoll != null && !fittingDoll.IsClosed;
    const int FittingDollDialogId = 0x4e77;   // UIFittingDollDialog's eUIClassID

    /// <summary>Opens the window for a doll (UIFittingDollDialog, OpenDialog 0x4e77 with DAT_143af25f0 = the doll id).</summary>
    public void OpenFittingDoll(long dollId, System.Func<long, FittingDollView> doll)
    {
        if (FittingDollOpen) { fittingDoll.Close(); return; }
        if (fittingDollMovie != null) { fittingDollMovie.Host.Unload(); fittingDollMovie.QueueFree(); fittingDollMovie = null; }
        WatchFittingDoll();
        var live = Ms2Godot.Net.LiveSession.Instance;
        var itemsTable = hudModel.Tables.Items;
        var c = new FittingDollDialogController
        {
            DollId = dollId,
            Doll = doll ?? (id => live?.FittingDolls.Get(id)?.ToView()),
            Send = p =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } l) l.SendFittingDoll(p);
                else GD.Print($"fitting doll: {p.GetType().Name} not sent (offline)");
            },
            HasPlayer = () => GetTree().GetFirstNodeInGroup(Player.Group) is Player,
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            OwnsPlot = _ => live?.CubeMap is { Owner: not 0 } cm && live.Me.User != null && FittingDollStore.OwnsPlot(cm.Owner, live.Me.User.AccountId),
            PlayerState = () => live?.OwnCurStateIdNow ?? 0,
            CanWear = id =>
            {
                if (live == null) return (FittingDollDialogController.NoDoll, false);
                var entity = live.FittingDolls.Get(id);
                bool owns = live.CubeMap is { Owner: not 0 } cm && live.Me.User != null && FittingDollStore.OwnsPlot(cm.Owner, live.Me.User.AccountId);
                if (entity == null || live.Me.User == null) return (FittingDollDialogController.NoDoll, false);
                var models = hudModel.Tables.ItemModels;
                EquipSlot SlotOf(int itemId) => (EquipSlot)(models.Get(itemsTable.Get(itemId)?.ItemPreset ?? 0)?.FirstSlotType ?? 0);
                return FittingDollStore.CanWearEquipment(
                    entity,
                    live.Me.Dead,
                    owns,
                    EquipmentSlots.Of(entity.VisualEquips(SlotOf), null, itemsTable, models),
                    EquipmentSlots.Of(live.Me.Equips, live.Me.Outfit2, itemsTable, models),
                    models,
                    item => itemUse?.Error(item) ?? 11,
                    (item, slot) => liveEquip?.CanEquipItem(item, slot, 0) == true);
            },
            CreateBag = (bag, id, _) => BuildFittingDollBag(live, bag, id),
            FreeBag = FreeFittingDollBag,
            ShowNotice = FittingDollNoticeShown,
            LinkItem = ChatLog.LinkItem,
            ItemSound = item => PlayItemSound(item?.Data),
            Now = () => live?.ServerTime ?? 0,
            Feature = id => hudModel.IsFeatureEnabled(id),
            // DestroyDollItem (fittingdollslot_2.cpp:329): Unk_Inventory::FUN_140a66200 for the own player
            DestroyReason = item => FittingDollDemolish.DestroyReason(item?.Record, item?.Data, live?.Me.User != null, live?.Me.Dead == true,
                live?.CharacterId ?? 0, live?.TransferItemBound.Bound == true, id => live?.AccountHasCharacter(id) == true),
            HasBagRoom = item => live?.Inventory is not { } inv
                || inv.Cells(inv.TabOfItem(item.Data.Id)).Any(cell => cell.Empty),
            OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null,
            OpenInventoryDialog = OpenInventory,
            BringInventoryToFront = () => { if (inventoryMovie != null) uiRoot.MoveChild(inventoryMovie, -1); },
        };
        c.InventoryWindowPos += _ =>
        {
            if (inventory == null || inventory.IsClosed) OpenInventory();
            fittingDoll?.PlaceBesideOpenedInventory();
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (fittingDollMovie == m) fittingDollMovie = null;
        };
        fittingDoll = c; fittingDollMovie = m;
        uiRoot.AddChild(m);
        c.PlaceBesideInventory();
    }

    /// <summary>UIMessageBox::HandleDestroyDollItemButton @0x1419fc140 (uimessagebox.cpp:1416-1447) + MyPC::FUN_14152efa0
    /// (@0x14152efa0, mypc.cpp:4075-4091): verifies local player, current doll, and plot ownership, finds the worn item by
    /// uid, sends FittingDoll mode 9, and plays GetDefaultUiMaterialSound at the local player.</summary>
    void ConfirmDestroyDollItem(long itemUid)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.Me?.User == null || fittingDoll == null || fittingDoll.DollId == 0) return;
        if (live.CubeMap is not { Owner: not 0 } cm || !FittingDollStore.OwnsPlot(cm.Owner, live.Me.User.AccountId)) return;
        if (live.FittingDolls.Get(fittingDoll.DollId) is not { } doll) return;
        bool found = false;
        foreach (var kv in doll.Worn)
            if (kv.Value.Uid == itemUid) { found = true; break; }
        if (!found) return;
        live.SendFittingDoll(new FittingDollItemRequest(doll.InstanceId, itemUid));
        PlayDestroySound();
    }

    void BuildFittingDollBag(Ms2Godot.Net.LiveSession live, string bag, long dollId)
    {
        FreeFittingDollBag(bag);
        if (live?.FittingDolls.Get(dollId) is not { } doll) return;
        var table = hudModel.Tables.Items;
        foreach (var kv in doll.Worn)
        {
            var rec = kv.Value;
            var item = Item.Create(table, rec.Id, rec.Rarity);
            if (item == null) continue;
            item.Uid = rec.Uid;
            item.Record = rec;
            string key = bag + "." + kv.Key.ToString(CultureInfo.InvariantCulture);
            hudModel.ItemSlots[key] = FittingDollDialogController.WornSlot(key, item);
        }
    }

    void FreeFittingDollBag(string bag)
    {
        if (hudModel == null || string.IsNullOrEmpty(bag)) return;
        string prefix = bag + ".";
        var doomed = hudModel.ItemSlots.Keys.Where(k => k.StartsWith(prefix, System.StringComparison.Ordinal)).ToList();
        foreach (var k in doomed) hudModel.UnregisterItemSlot(k);
    }

    /// <summary>FUN_14121b840: the system notice (FUN_141275260 by string id, FUN_1412752d0 by key).</summary>
    void FittingDollNoticeShown(FittingDollNotice n)
    {
        if (n.Key != null) SystemNotice(n.Key);
        else if (n.StringId == 0x85e) SystemNoticeText(ClientFormat.Format(hudModel.Tables.Common(0x85e), n.Param));
        else SystemNoticeId(n.StringId);
    }

    void SystemNoticeId(int id)
    {
        string text = hudModel.Tables.Common(id);
        if (string.IsNullOrEmpty(text) || SystemText == null) return;
        systemNotices++; lastSystemNotice = text;
        SystemText.ShowMessage(text, SystemTextController.Warning, 0);
        ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
    }

    void WatchFittingDoll()
    {
        if (unwatchFittingDoll != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(FittingDollMessage m)
        {
            switch (m)
            {
                case FittingDollMessage.Equip or FittingDollMessage.Unequip:
                    if (FittingDollOpen) fittingDoll.EquipmentChanged = true;   // DAT_143af25f8 = 1 (modes 6 and 7)
                    break;
                case FittingDollMessage.Notice n:
                    FittingDollNoticeShown(FittingDollNotice.For(n.Id));   // mode 0xb: FUN_14121b840
                    break;
                case FittingDollMessage.Pose { Result: 0x17 or 0x18 } p when hudModel.IsFeatureEnabled(0xd4):
                    MessageBoxQueue.ShowCommon(p.Result == 0x17 ? 0x86c : 0x86d, 0, null, "");   // FUN_140d73bc0(id, 0, 0, "")
                    break;
            }
        }
        // FittingDollAction::vfunc_2 (@0x14095b940, actionkeyobject.cpp:2155-2170): refuse in cube/build mode with notice 99, else open dialog 0x4e77.
        void OnAction(long dollUid)
        {
            if (live.CubeCraft.InCubeMode) { SystemNoticeId(99); return; }
            if (live.FittingDolls.Get(dollUid) != null) OpenFittingDoll(dollUid, id => live.FittingDolls.Get(id)?.ToView());
        }
        live.FittingDollReceived += On;
        live.FittingDollActionRequested += OnAction;
        unwatchFittingDoll = () =>
        {
            live.FittingDollReceived -= On;
            live.FittingDollActionRequested -= OnAction;
            unwatchFittingDoll = null;
        };
    }
}
