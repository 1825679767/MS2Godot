using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's bag hooks (<see cref="Ms2Godot.Net.LiveSession.CombatRun"/>): each goes through the handler a click,
/// a drag or an answered box reaches.</summary>
public partial class HudScene
{
    /// <summary>The bag open on the tab of <paramref name="itemId"/>, and the slot name of its first stack there; null without it.</summary>
    public string BagSlotScripted(int itemId, int tab)
    {
        if (!OpenInventoryScripted() || !inventory.ShowTab(tab)) return null;
        inventory.Process();
        return inventory.SlotNameOfItem(itemId);
    }

    /// <summary>The dismantle dialog (the break type) opened as its interact object opens it; true when it is open.</summary>
    public bool OpenItemBreakScripted() => OpenInteractDialog("ItemBreakDialog", "") == Ms2.Ui.Hud.ItemBreakDialogController.UiId;

    /// <summary>The open dismantle or donation dialog: its id (0 closed), how many items are listed, whether a break runs, and the result
    /// rows as "binding+" with an icon in the row's slot, "binding-" without.</summary>
    public (int Id, int Listed, bool Running, string[] Rows) ItemBreakStateScripted()
    {
        if (!ItemBreakOpen || itemBreakMovie?.Host is not { } h) return (0, 0, false, System.Array.Empty<string>());
        var rows = new System.Collections.Generic.List<string>();
        if (h.Child("m_resultTileCacheList") is { } list && Ms2.Avm2.Rt.ToBoolean(h.Get(list, "visible")))
        {
            int count = Ms2.Avm2.Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length"));
            for (int i = 0; i < count; i++)
            {
                var row = h.Invoke(list, "getRendererAt", i);
                if (Ms2.Avm2.Rt.IsNullish(row)) continue;
                var tile = h.Get(row, "m_slot");
                var data = h.Get(tile, "data");
                bool icon = !Ms2.Avm2.Rt.IsNullish(data) && !string.IsNullOrEmpty(Ms2.Avm2.Rt.ToString(h.Get(data, "iconPath")));
                rows.Add(Ms2.Avm2.Rt.ToString(h.Get(tile, "binding")) + (icon ? "+" : "-"));
            }
        }
        int listed = Enumerable.Range(0, ItemBreakManager.Slots).Count(i => itemBreak.Mgr.Uid(i) != 0);
        return (itemBreak.Id, listed, itemBreak.InProgress, rows.ToArray());
    }

    /// <summary>A click on the dialog's break button (m_break's CLICK: the break, or over a result the reset).</summary>
    public bool ItemBreakPressScripted()
    {
        if (!ItemBreakOpen || itemBreakMovie?.Host is not { } h || h.Child("m_break") is not { } button || !Ms2.Avm2.Rt.ToBoolean(h.Get(button, "enabled"))) return false;
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }

    /// <summary>Closes the open dismantle or donation dialog.</summary>
    public void ItemBreakCloseScripted() { if (ItemBreakOpen) itemBreak.Close(); }

    /// <summary>The first <paramref name="count"/> equipment ids of a fixed rank from <paramref name="low"/> to <paramref name="high"/> that
    /// may be dismantled, without a skin type.</summary>
    public int[] BreakableEquipScripted(int count, int low, int high) => Enumerable.Range(11300002, 2000)
        .Where(i => !string.IsNullOrEmpty(hudModel.Tables.ItemName(i)) && hudModel.Tables.Items.Get(i) is { EnableBreak: not 0, HasSkinType: false, PCBang: false, IsEquip: true } d
            && d.Rank >= low && d.Rank <= high)
        .Take(count).ToArray();

    /// <summary>The open bag slot <paramref name="slot"/> draws the red seal mark (its itemSeal binding).</summary>
    public bool BagSlotSealedScripted(string slot) =>
        slot != null && inventory is { IsClosed: false } && inventory.GetBindingUnrecorded(slot) is { } b && Ms2.Avm2.Rt.ToNumber(inventory.Host.Get(b, "itemSeal")) == 1;

    /// <summary>The viewport point over the open bag (its tab bar's middle), or null when it is shut.</summary>
    public Vector2? BagScreenPoint()
    {
        if (inventory is not { IsClosed: false } || inventoryMovie?.View is not { } view) return null;
        if (NativeBag is { } bag)
            return view.GetGlobalTransformWithCanvas() * BagPoint(Ms2.Ui.Hud.BagWindow.TabX, Ms2.Ui.Hud.BagWindow.TabY, Ms2.Ui.Hud.BagWindow.TabWidth, bag.Tabs.Count * Ms2.Ui.Hud.BagWindow.TabStep);
        if (inventoryMovie.Host.Child("m_tab") is not AsDisplayObject tabs) return null;
        var b = tabs.GetBounds(null);
        return view.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
    }

    /// <summary>The bag's window when it is the one drawn natively, null for the movie.</summary>
    Ms2.Ui.Hud.BagWindow NativeBag => inventory?.Native as Ms2.Ui.Hud.BagWindow;

    /// <summary>The middle of a part of the native bag window, in the movie's stage units.</summary>
    Vector2 BagPoint(double x, double y, double width, double height)
    {
        var e = (AsDisplayObject)inventoryMovie.Host.Entity;
        return new((float)(e.x + (x + width / 2) * e.scaleX), (float)(e.y + (y + height / 2) * e.scaleY));
    }

    /// <summary>The middle of the native bag window's slot of the name, null when it is not shown.</summary>
    Vector2? NativeSlotPoint(Ms2.Ui.Hud.BagWindow bag, string slot)
    {
        if (slot == null || !int.TryParse(slot.AsSpan(slot.LastIndexOf('.') + 1), out int i) || bag.ShownOf(i) is not (>= 0 and var shown)) return null;
        var (x, y) = bag.SlotPlace(shown);
        return BagPoint(x, y, Ms2.Ui.Hud.BagWindow.SlotSize, Ms2.Ui.Hud.BagWindow.SlotSize);
    }

    /// <summary>The bag's own end of a drag that left the slot <paramref name="name"/> on no slot (the movie's notifySlotDragEnd with no
    /// target, NotifyDragSlot::SlotDragEnd): the cursor's UI hit decides between the item's return and its leaving the bag.</summary>
    public bool BagDragEndScripted(string name)
    {
        if (inventory is not { IsClosed: false }) return false;
        Ms2.Ui.NotifyDragSlot.SlotDragEnd(inventoryMovie.Host.DragSlots, new object[] { name, null });
        return true;
    }

    /// <summary>The cursor's UI hit as the drag end reads it (GFxManager::FUN_1422aeed0(2)).</summary>
    public bool CursorOverUiNow() => As3View.AnyMouseOverUi(GetViewport());

    /// <summary>A box the bag showed answered as its button is (UIMessageBox FUN_1419f9410 with the clicked tag: "drop,&lt;count&gt;",
    /// "destroy_item", "expandSlot"), so it closes as it does after a click.</summary>
    public bool BagBoxAnswerScripted(Ms2.Ui.Hud.MessageBoxData box, int button, string tag)
    {
        if (box == null || MessageBoxLayer.Instance?.Controller is not { } boxes) return false;
        boxes.OnClick(button, box.Id, tag, boxes.MovieBox());   // the real click hands the callback the movie's box (GetInputText reads its m_textInput)
        return true;
    }

    /// <summary>The dialog's sort button (OnClickSort).</summary>
    public bool BagSortScripted() => inventory is { IsClosed: false } && inventory.OnCallback("OnClickSort", System.Array.Empty<object>());

    /// <summary>The expand button (onClickSlotExpand) with the shown tab's name; its box is answered by <see cref="BagBoxAnswerScripted"/>.</summary>
    public bool BagExpandScripted() => inventory is { IsClosed: false } && inventory.OnCallback("onClickSlotExpand", new object[] { "tab" });

    /// <summary>The search button with <paramref name="text"/> in the input (OnItemSearch with the input's text).</summary>
    public bool BagSearchScripted(string text)
    {
        if (inventory is not { IsClosed: false }) return false;
        if (NativeBag is { } bag) { bag.SearchTextSet(text); bag.SearchChanged(text); }
        else if (inventoryMovie.Host.Child("m_inputSearch") is { } input) inventoryMovie.Host.Set(input, "text", text);
        else return false;
        return inventory.OnCallback("OnItemSearch", new object[] { text });
    }

    /// <summary>The name the bag shows for the item in <paramref name="slot"/> (CItem::FUN_140527b10), null for none.</summary>
    public string BagItemName(string slot)
    {
        if (slot == null || inventory?.View is not { } view || !int.TryParse(slot.AsSpan(slot.LastIndexOf('.') + 1), out int i)) return null;
        return view.ItemAt(view.Tab, i) is { } e && inventory.FindItem(e.Uid) is { } item ? new Ms2.Ui.Items.ItemTooltip(hudModel, 0).Name(item) : null;
    }

    /// <summary>The slot's updateIconSearchOn as its binding has it, and m_itemBagEx's scrollPosition (-1 without it).</summary>
    public (bool Marked, int Scroll) BagSearchState(string slot)
    {
        var host = inventoryMovie.Host;
        bool marked = Ms2.Avm2.Rt.ToBoolean(host.Get(inventory.GetBindingUnrecorded(slot), "updateIconSearchOn"));
        int scroll = NativeBag is { } bag ? bag.FirstRow : host.Child("m_itemBagEx") is { } list ? (int)Ms2.Avm2.Rt.ToNumber(host.Get(list, "scrollPosition")) : -1;
        return (marked, scroll);
    }

    System.Action<Ms2.Ui.Hud.MessageBoxData> bagBoxWatch;
    Ms2.Ui.Hud.InventoryController bagBoxWrapped;

    /// <summary>Every box the bag (opened here) shows also given to <paramref name="watch"/> (null: no longer).</summary>
    public void WatchBagBoxes(System.Action<Ms2.Ui.Hud.MessageBoxData> watch)
    {
        bagBoxWatch = watch;
        if (watch == null || !OpenInventoryScripted() || bagBoxWrapped == inventory) return;
        var show = inventory.ShowBox;
        inventory.ShowBox = b => { bagBoxWatch?.Invoke(b); show(b); };
        bagBoxWrapped = inventory;
    }

    /// <summary>The double click of the bag slot <paramref name="slot"/> (the movie's notifySlotUse with button 0,
    /// NotifyDragSlot::SlotUse).</summary>
    public bool BagUseScripted(string slot) =>
        slot != null && inventory is { IsClosed: false } && inventory.OnCallback("notifySlotUse", new object[] { slot, 0 });

    /// <summary>The right click of the bag slot <paramref name="slot"/> (notifySlotUse with button 1, InvenSlot::vfunc_14).</summary>
    public bool BagRightClickScripted(string slot) =>
        slot != null && inventory is { IsClosed: false } && inventory.OnCallback("notifySlotUse", new object[] { slot, 1 });

    /// <summary>The open bag's slot holding the item uid on the shown tab, or with uid 0 its first empty cell below the tab's
    /// capacity; null without one.</summary>
    public string BagSlotOfUidScripted(long uid)
    {
        if (inventory is not { IsClosed: false, View: { } view }) return null;
        int cap = view.Capacity(view.Tab);
        for (int i = 0; i < cap; i++)
        {
            var e = view.ItemAt(view.Tab, i);
            if (uid == 0 ? e == null : e?.Uid == uid) return Ms2.Ui.Hud.InventoryController.SlotName(i);
        }
        return null;
    }

    /// <summary>The item uid the open bag's slot draws (a move waiting for its answer, else the bag's; 0 for an empty cell);
    /// null when the bag is shut or the name is no bag slot.</summary>
    public long? BagShownUidScripted(string slot) => slot != null && inventory is { IsClosed: false } c ? c.InvenSlotUid(slot) : null;

    /// <summary>A drag from the slot <paramref name="src"/> ended on the slot <paramref name="dst"/> (the movie's
    /// notifySlotDragEnd with a target, NotifyDragSlot::SlotDragEnd): the destination's vfunc_18 with the source.</summary>
    public bool DragEndOnScripted(string src, string dst)
    {
        if (inventory is not { IsClosed: false } || src == null || dst == null) return false;
        Ms2.Ui.NotifyDragSlot.SlotDragEnd(inventoryMovie.Host.DragSlots, new object[] { src, dst });
        return true;
    }

    /// <summary>The character window's gem bag slot of the worn gem with the item id (by its gem type); null when none is worn
    /// or the window is shut.</summary>
    public string WornGemSlotScripted(int itemId)
    {
        if (myInfo == null || myInfoMovie == null) return null;
        var gem = myInfo.LocalGems?.Invoke()?.FirstOrDefault(g => g.Id == itemId);
        int index = gem == null ? -1 : Ms2.Ui.Hud.MyInfoController.GemSlotIndex(gem.GemType);
        return index < 0 ? null : Ms2.Ui.Hud.MyInfoController.GemBag + "." + index;
    }

    /// <summary>The character window shown on its gem tab (onChangeTab 2).</summary>
    public bool CharGemTabScripted() => myInfo != null && myInfo.OnCallback("onChangeTab", new object[] { 2 });

    /// <summary>The right click of the character window's slot <paramref name="slot"/> (notifySlotUse with button 1).</summary>
    public bool CharRightClickScripted(string slot) =>
        slot != null && myInfo != null && myInfo.OnCallback("notifySlotUse", new object[] { slot, 1 });

    System.Action<string> bagNoticeWatch;

    /// <summary>Every notice the bag gives (a text, or a common string key) also given to <paramref name="watch"/> (null: no
    /// longer).</summary>
    public void WatchBagNotices(System.Action<string> watch)
    {
        if (inventory == null) return;
        if (bagNoticeWatch != null) { inventory.NoticeText -= bagNoticeWatch; inventory.SystemNotice -= bagNoticeWatch; }
        bagNoticeWatch = watch;
        if (watch != null) { inventory.NoticeText += watch; inventory.SystemNotice += watch; }
    }

    /// <summary>The message box on screen, null when none.</summary>
    public Ms2.Ui.Hud.MessageBoxData ShownBoxScripted() => MessageBoxLayer.Instance?.Controller?.CurrentBox;

    /// <summary>The open select item box's rewards (the list's rows in order) with its picks and box from the item's function, or
    /// null when the dialog is not open.</summary>
    public (System.Collections.Generic.IReadOnlyList<Ms2.Ui.Items.ItemDropEntry> Rewards, int Picks, int Box)? SelectItemBoxScripted()
    {
        if (!SelectItemBoxOpen || selectItemBox.FindItem(selectItemBox.ItemUid)?.Data is not { } d) return null;
        return (selectItemBox.State.Rewards, d.SelectItemBoxCount, d.SelectItemBoxDropBoxId);
    }

    /// <summary>A click on the select item box's list row <paramref name="row"/>: MultiSelectTileCacheList.onListItemClick selects
    /// the row's renderer, then the dialog's itemClick handler (FUN_140f9a5f0) refreshes the picks.</summary>
    public bool SelectItemBoxPickScripted(int row)
    {
        if (!SelectItemBoxOpen || selectItemBoxMovie?.Host is not { } host) return false;
        var renderer = host.Invoke(host.Child("m_selectItemList"), "getRendererAt", row);
        if (Ms2.Avm2.Rt.IsNullish(renderer)) return false;
        host.Set(renderer, "selected", true);
        selectItemBox.Refresh();
        return true;
    }

    /// <summary>The select item box's OK button (its buttonClick handler, FUN_140f9a230).</summary>
    public bool SelectItemBoxOkScripted()
    {
        if (!SelectItemBoxOpen) return false;
        selectItemBox.OnOk();
        return true;
    }

    /// <summary>The select item box's close button (BindCloseButton's handler).</summary>
    public bool SelectItemBoxCloseScripted()
    {
        if (!SelectItemBoxOpen) return false;
        selectItemBox.Close();
        return true;
    }

    /// <summary>The open gacha machine: its box item, sent, the result slots bound; null when it is not open.</summary>
    public (int Box, bool Sent, int Slots)? GachaBoxScripted() => GachaBoxOpen ? (gachaBox.BoxItemId, gachaBox.Sent, gachaBox.SlotBinds.Count) : null;

    /// <summary>The capsule machine item of a gacha item's function (its second argument), 0 when none.</summary>
    public int GachaMachineScripted(int itemId) => hudModel.Tables.Items.Get(itemId)?.FunctionArgInt(1, 0) ?? 0;

    /// <summary>The machine's open buttons: onCanOpenBox(multi) as the movie calls it; the movie's onOpenBox plays and ends on
    /// onSendOpenBox.</summary>
    public bool GachaBoxOpenScripted(bool multi)
    {
        if (!GachaBoxOpen) return false;
        gachaBox.OnCallback("onCanOpenBox", new object[] { multi });
        return true;
    }

    /// <summary>The machine's close button.</summary>
    public bool GachaBoxCloseScripted()
    {
        if (!GachaBoxOpen) return false;
        gachaBox.Close();
        return true;
    }

    /// <summary>The key and box items of a Lullu box item's function (the first item of each tag), 0 when none.</summary>
    public (int Key, int Box) LulluItemsScripted(int itemId)
    {
        var t = hudModel.Tables;
        if (t.Items.Get(itemId) is not { } d) return (0, 0);
        int Tag(string k) => d.HasFunctionXmlKey(k) ? t.Items.TagItemId(Ms2.Ui.Items.ItemTags.ByName(d.FunctionXmlString(k))) : 0;
        return (Tag("keyItemTag"), Tag("boxItemTag"));
    }

    /// <summary>The open Lullu box: its box item, sent, the result slots bound; null when it is not open.</summary>
    public (int Box, bool Sent, int Slots)? LulluBoxScripted() => LulluBoxOpen ? (lulluBox.BoxItemId, lulluBox.Sent, lulluBox.SlotBinds.Count) : null;

    /// <summary>The Lullu box's single (0) or multi (1) open button (its buttonClick handler, OnSelectMode).</summary>
    public bool LulluBoxOpenScripted(int mode)
    {
        if (!LulluBoxOpen) return false;
        lulluBox.OnSelectMode(mode);
        return true;
    }

    /// <summary>The Lullu box's close button.</summary>
    public bool LulluBoxCloseScripted()
    {
        if (!LulluBoxOpen) return false;
        lulluBox.Close();
        return true;
    }

    /// <summary>The open treasure map dialog: its state, free flag, the bag's map uids, the picked map's uid (0: none) and the
    /// shown slot's item id (0: none); null when it is not open.</summary>
    public (int State, bool Free, System.Collections.Generic.List<long> Maps, long Target, int Shown)? TreasureMapScripted() =>
        TreasureMapOpen ? (treasureMap.State, treasureMap.Free, treasureMap.Items.Select(i => i.Uid).ToList(), treasureMap.Target?.Uid ?? 0,
            hudModel.ItemSlots.TryGetValue(Ms2.Ui.Hud.ItemTreasureMapDialogController.Bind, out var shown) ? shown.Item?.ItemId ?? 0 : 0) : null;

    /// <summary>The treasure map bag's row <paramref name="row"/> picked (its selectedIndex, which fires listIndexChange).</summary>
    public bool TreasureMapPickScripted(int row)
    {
        if (!TreasureMapOpen) return false;
        treasureMap.SelectRow(row);
        return true;
    }

    /// <summary>The treasure map dialog's m_submit button (its click handler, OnSubmitClick).</summary>
    public bool TreasureMapSubmitScripted()
    {
        if (!TreasureMapOpen) return false;
        treasureMap.OnSubmitClick();
        return true;
    }

    /// <summary>The treasure map dialog's close button.</summary>
    public bool TreasureMapCloseScripted()
    {
        if (!TreasureMapOpen) return false;
        treasureMap.Close();
        return true;
    }

    /// <summary>A common string as the boxes show it.</summary>
    public string CommonText(int id) => hudModel.Tables.Common(id) ?? "";

    public long WalletMerat => hudModel.HasLocalPlayer ? Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) : 0;
}
