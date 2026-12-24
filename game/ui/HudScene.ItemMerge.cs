using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The item merge window: UIItemMergeOptionDialog (0x4e68) as <see cref="ItemMergeOptionDialogController"/>, fed by the ItemMerge
/// packets (0x74). Modes 0, 1, 2 and 4 go to the dialog; mode 5 reads the item body into the inventory item of the uid and shows
/// the result (or the error), as CSceneStateGame::OnItemFusion does. The npc talk's open-dialog action ("ItemMergeOptionDialog",
/// OpenOrQueueDialog uitalkcinematic.cpp:1250) and the inventory's onClickItemMerge (the merge smith's talk without the npc, then the
/// same action, uiinventorydialog.cpp:920-943) open it. Live only. STILL-OPEN: the revert dialog 0x4f3d (mode 6 only refreshes the
/// item).
/// </summary>
public partial class HudScene
{
    ItemMergeOptionDialogController itemMerge;   // from open until the close
    MovieDialog itemMergeMovie;                  // the movie, from open until the unload

    bool ItemMergeOpen => itemMerge != null && !itemMerge.IsClosed;

    /// <summary>CClientConstants MergeSmithScriptID (constantsblocks.cpp:1038, 10) and the merge smith npc the inventory's
    /// onClickItemMerge talks as (uiinventorydialog.cpp:936).</summary>
    const int MergeSmithScriptId = 10, MergeSmithNpc = 0xa7e618;

    /// <summary>onClickItemMerge (uiinventorydialog.cpp:920-943) past its notices: the talk script begins without the npc and the
    /// window opens through the talk route; with no script nothing opens.</summary>
    void InventoryItemMerge()
    {
        if (GivesItem(itemMerge, uid => itemMerge.Pick(uid))) return;
        long item = ChangeItem;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.BeginScriptTalk?.Invoke(MergeSmithNpc, MergeSmithScriptId) == true) OpenChange(ItemMergeOptionDialogController.Name, "", item);
        else GD.Print("inventory: onclickitemmerge has no talk script");
    }

    /// <summary>CUIService::ToggleDialog(0x4e68).</summary>
    void ToggleItemMerge()
    {
        if (ItemMergeOpen) { itemMerge.Close(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item merge: needs the live session"); return; }
        if (itemMergeMovie != null) { itemMergeMovie.Host.Unload(); itemMergeMovie.QueueFree(); itemMergeMovie = null; }
        var tables = hudModel.Tables;
        EquipItem Raw(long uid) => live.Items.Get(uid) ?? live.Me.Equips?.FirstOrDefault(e => e.Uid == uid);
        Item ItemOf(EquipItem e) => e == null ? null : InventoryController.ToItem(e, tables.Items);
        var c = new ItemMergeOptionDialogController
        {
            FirstItem = TakeItemToChange(),
            TalkWindow = () => Ms2Godot.World.NpcTalk.Current is { } talk ? (talk.LowerCutGlobalY, talk.IllustGlobalX) : null,
            Send = p => live.SendItemMerge(p),
            Find = uid => ItemOf(Raw(uid)),                              // FUN_1419be700: inventory or equipped
            FindBag = uid => ItemOf(live.Items.Get(uid)),                // Unk_Inventory::FindItemByUid: the inventory only
            BagItems = () => live.Items.All.Where(e => live.Items.TabOf?.Invoke(e.Id) == 0).Select(ItemOf).Where(i => i != null),
            EquippedItems = () => (live.Me.Equips ?? Array.Empty<EquipItem>()).Select(ItemOf).Where(i => i != null),
            Meso = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            CountById = BagCountOf,                                     // FUN_140a5f180(id, 0) (uiitemmergeoptiondialog.cpp:676, :1070)
            CountByTag = BagCountOfTag,                                 // GetItemCountByTag(tag, 0) (uiitemmergeoptiondialog.cpp:674, :1065)
            Notice = SystemNoticeText,
            MissingBox = text => MessageBoxQueue.Show(MessageBoxQueue.Create(0, text, null, "")),
            ChatLine = text => ChatLog.AddSystemLine(text, TalkKind.SystemNotice),
            Text = key => tables.Common(key) ?? key,
            ItemName = id => tables.ItemName(id) ?? "",
            TalkActive = () => live.TalkWithoutNpc(),                    // RequestResultTalk: FUN_141b213c0, a talk without an npc
            TalkNpcId = () => live.TalkNpcDataId,                        // GetTalkNpcId @0x141b212f0: the npc data id or m_nSpecialNpc
            IsGms2 = live.GameProfile.IsGms2,
        };
        c.Unloaded += () =>
        {
            itemMergeMovie?.Host.Unload(); itemMergeMovie?.QueueFree(); itemMergeMovie = null;
        };
        itemMerge = c;
        BindBoxAnswers();
        itemMergeMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item merge: load={itemMergeMovie.Loaded}");
        uiRoot.AddChild(itemMergeMovie);
    }

    Action unwatchItemMerge;

    /// <summary>
    /// CSceneStateGame::OnItemFusion (scenestategame.cpp:5906), for the session: the packets are applied whether or not a dialog is
    /// open. Modes 0, 1, 2 and 4 go to the open merge dialog; mode 5 reads the item body into the inventory or equipped item and
    /// shows the result (or the error); mode 6 reads it into the inventory item and tells the revert dialog.
    /// A mode 5 on a worn item also takes the worn abilities again (FUN_1411e7660, :5961-5966). The bag's added and updated items go
    /// to the open dialog, which is an item event listener (<see cref="ItemMergeOptionDialogController.OnBagItemAddedOrUpdated"/>).
    /// </summary>
    void WatchItemMerge()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(ItemMergePacket p, Maple2.PacketLib.Tools.ByteReader r)
        {
            var items = hudModel.Tables.Items;
            if (p.IsResult)
            {
                if (p.Error != 0) { if (ItemMergeOpen) itemMerge.ShowMergeError(p.Error); return; }
                if ((live.Items.Get(p.Uid) ?? live.Me.Equips?.FirstOrDefault(x => x.Uid == p.Uid)) is { } e)
                {
                    ItemReader.ReadBodyInto(r, e, live.GameProfile);
                    if (ItemMergeOpen) itemMerge.ShowMergeResult(InventoryController.ToItem(e, items));
                    if (live.Items.Get(p.Uid) == null) RefreshOwnWorn();
                }
                return;
            }
            if (p.IsRevert)
            {
                if (live.Items.Get(p.Uid) is { } inv)
                {
                    ItemReader.ReadBodyInto(r, inv, live.GameProfile);
                    if (ItemRevertOpen) itemRevert.ShowReverted(InventoryController.ToItem(inv, items));
                }
                return;
            }
            if (ItemMergeOpen) itemMerge.OnPacket(p);
        }
        void OnBagItem(EquipItem _) { if (ItemMergeOpen) itemMerge.OnBagItemAddedOrUpdated(); }
        live.ItemMergeReceived += On;
        live.Items.Added += OnBagItem;
        live.Items.Updated += OnBagItem;
        unwatchItemMerge = () =>
        {
            live.ItemMergeReceived -= On;
            live.Items.Added -= OnBagItem;
            live.Items.Updated -= OnBagItem;
        };
    }
    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool ItemMergeOpenScripted() => ItemMergeOpen && itemMergeMovie?.Loaded == true;

    /// <summary>The inventory's merge button as the player clicks it (onClickItemMerge, its shutdown and battle checks); with the
    /// inventory closed its talk route past the checks.</summary>
    public void ItemMergeInventoryScripted()
    {
        if (inventory is { IsClosed: false }) inventory.OnCallback("onClickItemMerge", System.Array.Empty<object>());
        else if (!ItemMergeOpen) InventoryItemMerge();
    }

    /// <summary>A movie command as the movie raises it (onMergeItemSelect uid, onMaterialItemSelect uid, onMerge,
    /// onMergeSelectOption bool, onResetDialog).</summary>
    public bool ItemMergeCallScripted(params object[] call)
    {
        if (!ItemMergeOpenScripted()) return false;
        itemMergeMovie.Player.External?.Invoke(itemMergeMovie.Host.Id, call);
        return true;
    }

    /// <summary>A click on the bag tile of the uid (the merge bag, or the material bag) as the player clicks it.</summary>
    public bool ItemMergeClickScripted(long uid, bool material) => ItemMergeOpenScripted() && itemMerge.ClickBagTile(uid, material);

    /// <summary>A click on the window's merge button (m_merge's CLICK, the movie's onClickMerge: onMerge, the option choice, or
    /// after a result the reset that picks the same item again).</summary>
    public bool ItemMergePressScripted()
    {
        if (!ItemMergeOpenScripted() || itemMergeMovie.Host.Child("m_merge") is not { } button) return false;
        var h = itemMergeMovie.Host;
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }

    /// <summary>A click on the choice panel's old or new option radio (m_mold.fusionOptionSelect.oldOption / newOption, the
    /// movie's "UIItemMergeOptionDialog_OptionGroup"); the merge button then sends onMergeSelectOption(selectedIndex == 1).</summary>
    public bool ItemMergeChooseScripted(bool keepNew)
    {
        if (!ItemMergeOpenScripted()) return false;
        var h = itemMergeMovie.Host;
        var radio = h.Get(h.Get(h.Get(h.Entity, "m_mold"), "fusionOptionSelect"), keepNew ? "newOption" : "oldOption");
        if (Ms2.Avm2.Rt.IsNullish(radio)) return false;
        h.Set(radio, "selected", true);
        return true;
    }

    /// <summary>The movie's m_merging: set by onMerge, cleared when the result animation ends (onShowResult).</summary>
    public bool ItemMergeBusyScripted() =>
        ItemMergeOpenScripted() && Ms2.Avm2.Rt.ToBoolean(itemMergeMovie.Host.Get(itemMergeMovie.Host.Entity, "m_merging"));

    /// <summary>The window's state for the run's log: open, the phase, the picked item and material, the mode 1 material uids,
    /// the preview's meso and ingredient count, and whether the picked item holds merged options.</summary>
    public (bool Open, int Phase, long Item, long Material, long[] Materials, long Meso, int Ingredients, bool Merged) ItemMergeStateScripted() =>
        ItemMergeOpen
            ? (true, itemMerge.Phase, itemMerge.ItemUid, itemMerge.MaterialUid, itemMerge.MaterialUids.ToArray(), itemMerge.Proxy.Meso,
                itemMerge.Proxy.Ingredients.Length, ItemMergeOptionDialogController.HasMergedOptions(itemMerge.Find?.Invoke(itemMerge.ItemUid)))
            : default;

    /// <summary>The preview's ingredients (id, count) and the two bags' slot counts, for the run's log.</summary>
    public (int Id, int Count)[] ItemMergeIngredientsScripted()
    {
        if (!ItemMergeOpen) return System.Array.Empty<(int, int)>();
        bool isGms2 = Ms2Godot.Net.LiveSession.Instance?.GameProfile.IsGms2 == true;
        return itemMerge.Proxy.Ingredients.Select(i => (i.A != 0 ? i.A : hudModel.Tables.Items.TagItemId(ItemTags.FromWire(i.B, isGms2)), i.C)).ToArray();
    }
    public string ItemMergeBagsScripted() => ItemMergeOpen
        ? $"{itemMerge.GetBagSlotBindings(itemMerge.MergeBag).Count()}/{itemMerge.GetBagSlotBindings(itemMerge.MaterialBag).Count()} (fusionable bag items {itemMerge.BagItems().Count(i => i.Data?.Fusionable != 0)} of {itemMerge.BagItems().Count()})"
        : "";

    /// <summary>The window closed as its close button closes it.</summary>
    public void ItemMergeCloseScripted() { if (ItemMergeOpen) itemMerge.Close(); }
}
