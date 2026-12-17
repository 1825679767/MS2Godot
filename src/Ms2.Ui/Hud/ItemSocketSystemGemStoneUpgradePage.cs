using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemSocketSystemPageGemStoneUpgrade (client/ms2/uiitemsocketsystemdialog.cpp, tab 0): the gems in the bag and in the sockets
/// of the equipment, a selected gem, its ingredients and the next tier. onIndexChangeSlot stages the gem (ItemSocketSystem mode 6,
/// the server answers op 7 with the success rate); onClickAction upgrades it (mode 4, op 5) or, after a result, starts again.
/// </summary>
public sealed class GemStoneUpgradePage : ItemSocketSystemPage
{
    public const string GemsName = "GemStoneUpgradePage_gems", SelectedName = "GemStoneUpgradePage_selectedSlot",
        IngredientsName = "GemStoneUpgradePage_ingredients", NextName = "GemStoneUpgradePage_nextSlot";
    public const string ButtonSound = "System_Gemstone_button_01", UpgradeSound = "System_Gemstone_Upgrade_01";

    /// <summary>A socketed gem: the gem item built from the socket, its equipment and the slot.</summary>
    public sealed record Socketed(Item Gem, Item Equip, int Slot);

    readonly List<Item> gems = new();
    readonly List<Item> ingredients = new();
    readonly Dictionary<long, Socketed> equipped = new();
    Item selected, next;
    long selectedUid, highlightUid;
    object bag;
    /// <summary>m_state: 0 none, 1 a gem staged, 2 a result shown.</summary>
    public int State { get; private set; }
    public long SelectedUid => selectedUid;
    public IReadOnlyList<Item> Gems => gems;
    public IReadOnlyDictionary<long, Socketed> Equipped => equipped;

    GemstoneUpgradeTable Table => Model.Tables.GemstoneUpgrades;

    /// <summary>vfunc_7: m_gemStoneUpgradePage, the gem list, the bag, the debug buttons hidden (no debug mode here), the gem bag
    /// (0x415, 0x20) and the selected slot (0x405, 0x20), initData {bagId, selectedSlotId}, state 0, the item events.</summary>
    protected override void Init(object dialogRoot)
    {
        Root ??= Host.Child("m_gemStoneUpgradePage", dialogRoot);
        if (Root == null) return;
        base.Init(dialogRoot);
        BuildGems();
        bag = Host.Child("m_itemBag", Root);
        foreach (var name in new[] { "m_debugBtnAction", "m_debugBtnFillIngredient", "m_debugBtnFillIngredientUnit" })
            if (Host.Child(name, Root) is { } b) Host.SetVisible(b, false);
        CreateItemSlotBag(GemsName, gems, 0x415, 0x20);
        CreateItemInfoSlot(SelectedName, selected, 0x405, 0x20);
        Invoke("initData", Host.Obj(("bagId", GemsName), ("selectedSlotId", SelectedName)));
        State = 0;
        ClearListSelection(bag);
    }

    /// <summary>vfunc_1 and vfunc_2: the base, then FUN_140f79210 (everything dropped).</summary>
    public override void Hide() { base.Hide(); Reset(); }
    public override void Close() { base.Close(); Reset(); }

    void Reset()
    {
        ClearIngredients();
        DestroyItemSlotBag(GemsName);
        DestroyItemInfoSlot(SelectedName);
        gems.Clear();
        equipped.Clear();
        selected = null;
        selectedUid = highlightUid = 0;
        bag = null;
        State = 0;
    }

    /// <summary>FUN_140f79430: the ingredients bag and the next slot dropped.</summary>
    void ClearIngredients()
    {
        DestroyItemSlotBag(IngredientsName);
        DestroyItemInfoSlot(NextName);
        ingredients.Clear();
        next = null;
    }

    /// <summary>FUN_140f75c50: the gem category's gemstones, then each socketed gem of the equipment (the inventory's categories 0
    /// and 1, and the worn layers 0 and 1 whose socket can be used and has open slots) as a bound gem item.</summary>
    void BuildGems()
    {
        gems.Clear();
        equipped.Clear();
        foreach (var it in Owner.InventoryItems(GemCategory))
            if (it?.Data is { IsGemstone: true }) gems.Add(it);
        var equips = new List<Item>();
        equips.AddRange(Owner.InventoryItems(0));
        equips.AddRange(Owner.InventoryItems(1));
        foreach (int layer in new[] { 0, 1 })
            foreach (var w in Owner.WornItems(layer))
                if (w?.Record?.Socket is { } s && ItemSocketScroll.CanUseSocket(w, Owner.Feature) && s.Gems.Count > 0 && s.MaxSlot > 0)
                    equips.Add(w);
        foreach (var equip in equips)
        {
            var socket = equip?.Record?.Socket;
            if (socket == null || socket.Gems.Count == 0) continue;
            for (int slot = 0; slot < socket.Gems.Count; slot++)
            {
                var info = socket.Gems[slot];
                if (info == null || info.GemId == 0) continue;
                var gem = CreateGemStoneItem(info, 0, true);
                if (gem == null) continue;
                equipped[gem.Uid] = new Socketed(gem, equip, slot);
                gems.Add(gem);
            }
        }
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, IndexChangeSlotCall))
        {
            int i = IntArg(args, 0);
            if (i >= 0 && i < gems.Count) StageGem(gems[i]);
            return true;
        }
        if (Is(name, ClickActionCall))
        {
            if (State == 1) Upgrade();
            else if (State == 2) Restart();
            return true;
        }
        return false;
    }

    /// <summary>vfunc_5: the input on, then op 7 (staged), 5 (the result), 16 (the ingredients again) and 18 (the error).</summary>
    public override void OnPacket(ItemSocketSystemPacket p)
    {
        if (Root == null) return;
        SetInput(true);
        switch (p.Op)
        {
            case ItemSocketSystemOp.StageGemUpgradeResult: OnStaged(p); break;
            case ItemSocketSystemOp.GemUpgradeResult: OnResult(p); break;
            case ItemSocketSystemOp.Refresh: OnRefresh(); break;
            case ItemSocketSystemOp.Error: OnError(p); break;
        }
    }

    /// <summary>FUN_140f79e10: the record's equipment is the owner and still holds the gem in its slot (true without a record or a
    /// socket).</summary>
    bool CheckRecord(Socketed rec, Item owner)
    {
        var socket = owner?.Record?.Socket;
        if (socket == null || rec == null || rec.Equip == null || rec.Gem == null) return true;
        if (rec.Equip.Uid != owner.Uid) { Error("s_itemsocketsystem_error_invalid_target"); return false; }
        int id = rec.Slot >= 0 && rec.Slot < socket.Gems.Count ? socket.Gems[rec.Slot]?.GemId ?? 0 : 0;
        if (id != rec.Gem.ItemId) { Error("s_itemsocketsystem_error_invalid_target"); return false; }
        return true;
    }

    Socketed RecordOf(long uid) => equipped.TryGetValue(uid, out var r) ? r : null;

    /// <summary>FUN_140f764b0: the gem's owner (its equipment, or the gem in the bag); a last-tier gem only shows its max notice,
    /// else ItemSocketSystem mode 6 stages it (the equipment's uid and slot for a socketed gem, 0 and 0xff for a bag gem), the
    /// input off until the answer.</summary>
    void StageGem(Item item)
    {
        if (item == null) return;
        long uid = item.Uid;
        var rec = RecordOf(uid);
        long target = rec?.Equip?.Uid ?? uid;
        var owner = Owner.FindItem(target);
        if (owner == null) { Error("s_itemsocketsystem_error_invalid_target"); return; }
        if (!CheckRecord(rec, owner)) return;
        var row = Table.Find(item.ItemId);
        if (row == null) return;
        Owner.Sound(ButtonSound);
        if (Table.IsLastTier(row)) { SelectMax(item); return; }
        if (Owner.Send(new ItemSocketGemUpgradeRequest(true, rec != null ? owner.Uid : 0, rec != null ? (byte)rec.Slot : (byte)0xff, uid)))
            SetInput(false);
    }

    /// <summary>FUN_140f77360: a last-tier gem selected: playSelect {itemName, maxLevelNotice}, state 1.</summary>
    void SelectMax(Item item)
    {
        ClearIngredients();
        selected = item;
        SetInfoSlotItem(SelectedName, item);
        Invoke("playSelect", Host.Obj(("itemName", ColoredName(item)), ("maxLevelNotice", "$s_itemsocketsystem_gemstoneupgrade_msg_maxlevel")));
        State = 1;
        selectedUid = item.Uid;
    }

    /// <summary>OnSelectItemResult (op 7): the staged gem (a socketed one by its record), its success rate, the ingredients and the
    /// next tier; playSelect, state 1.</summary>
    void OnStaged(ItemSocketSystemPacket p)
    {
        bool valid = p.Uid > 0 && (sbyte)p.Slot >= 0;
        var item = Owner.FindItem(valid ? p.Uid : p.ItemUid);
        if (valid) selected = RecordOf(p.ItemUid) is { Equip: not null, Gem: not null } rec ? rec.Gem : item;
        else selected = item;
        if (selected == null) { Error("s_itemsocketsystem_error_invalid_target"); return; }
        SetInfoSlotItem(SelectedName, selected);
        var data = new List<(string, object)>
        {
            ("itemName", ColoredName(selected)),
            ("successProb", ClientFormat.Format(Owner.T("s_itemsocketsystem_success_prob"), p.Rate)),
        };
        FillIngredients(data);
        Invoke("playSelect", Host.Obj(data.ToArray()));
        State = 1;
        selectedUid = valid ? p.ItemUid : selected.Uid;
    }

    /// <summary>FUN_140f77950: the sale (:1933-1940), the ingredient rows with it, the next tier's slot and name, the fee and the
    /// sale text (:1955-1965: s_itemsocketsystem_gemstoneupgrade_sale_desc for the game rule's rate, ..._sa_sale_desc for the
    /// ability's, with rate * 0.01).</summary>
    void FillIngredients(List<(string, object)> data)
    {
        ClearIngredients();
        var row = Table.Find(selected.ItemId);
        if (row == null) return;
        var sale = GemStoneUpgradeSale(row.Mask);
        var rows = BuildIngredientRows(IngredientsName, row.Ingredients, row.IngredientCounts, ingredients, selected, out long fee, sale);
        data.Add(("ingredient", rows));
        next = CreateItemFromSource(row.NextItemId, 0, false, selected);
        CreateItemInfoSlot(NextName, next, 0x405, 0x20);
        data.Add(("newItemName", ColoredName(next)));
        data.Add(("newItemBinding", NextName));
        if (fee != 0) data.Add(("upgradeFee", ClientFormat.Format(Owner.T("s_itemenchant_fee"), AchieveTexts.Group(fee))));
        data.Add(("saleDesc", SaleDesc(sale)));
    }

    /// <summary>FUN_140f76970: the checks (owner, record, max tier, each ingredient: a missing meso-tag one adds its fee, another
    /// lack is lack_price; the meso covers the fee), then ItemSocketSystem mode 4.</summary>
    void Upgrade()
    {
        if (selected == null) return;
        var rec = RecordOf(selectedUid);
        long target = rec?.Equip?.Uid ?? selectedUid;
        var owner = Owner.FindItem(target);
        if (owner == null) { Error("s_itemsocketsystem_error_invalid_target"); return; }
        if (!CheckRecord(rec, owner)) return;
        var row = Table.Find(selected.ItemId);
        if (row == null || Table.IsLastTier(row)) { Error("s_itemsocketsystem_error_gemstone_maxlevel"); return; }
        var sale = GemStoneUpgradeSale(row.Mask);           // :1810-1815
        long fee = 0;
        foreach (var ing in ingredients)
        {
            int need = NeededCount((int)ing.Count, sale), have = GetOwnedItemCount(ing, selected);
            if (have >= need) continue;
            if (IsMesoTag(ing)) { fee = (long)(need - have) * FeePerUnit; continue; }
            Error("s_itemsocketsystem_error_lack_price");
            return;
        }
        if (Owner.Meso() < fee) { Error("s_itemsocketsystem_error_lack_price"); return; }
        if (Owner.Send(new ItemSocketGemUpgradeRequest(false, rec != null ? owner.Uid : 0, rec != null ? (byte)rec.Slot : (byte)0xff, selectedUid)))
            SetInput(false);
    }

    /// <summary>FUN_140f770b0 (state 2): a gem that can go on keeps its selection; else the selection cleared and playStart.</summary>
    void Restart()
    {
        var rec = RecordOf(selectedUid);
        long uid = selectedUid;
        int id = 0;
        if (rec is { Equip: not null, Gem: not null }) { uid = rec.Equip.Uid; id = rec.Gem.ItemId; }
        var owner = Owner.FindItem(uid);
        if (owner != null)
        {
            if (owner.Data is { IsGemstone: true }) id = owner.ItemId;
            if (Table.Find(id) is { } row && !Table.IsLastTier(row)) { SyncBagSelection(); return; }
        }
        selectedUid = 0;
        selected = null;
        SetInfoSlotItem(SelectedName, null);
        ClearListSelection(bag);
        Invoke("playStart");
    }

    /// <summary>FUN_140f787a0 (op 5): the gem's socket set (a socketed gem) or the bag gem taken; playSuccess with the upgrade sound
    /// or playFail; the list's gem replaced by the new tier and highlighted; a worn item marks the restore; state 2.</summary>
    void OnResult(ItemSocketSystemPacket p)
    {
        bool valid = p.Uid > 0 && (sbyte)p.Slot >= 0;
        long uid = valid ? p.Uid : p.ItemUid;
        var item = Owner.FindItem(uid);
        bool restore = item != null && !Owner.InInventory(uid);
        long resultUid = 0;
        if (item != null)
        {
            if (!valid) { selected = item; resultUid = item.Uid; }
            else
            {
                // if (!item->GetSocket()->SetGemInfo(slot, info)) return;  (CItemSocket::SetGemInfo, itemsocket.cpp:532)
                if (item.Record?.Socket is not { } socket || !socket.SetGemInfo(p.Slot, p.Gem)) return;
            }
        }
        if (resultUid == 0) selected = CreateGemStoneItem(p.Gem, p.Grade, false);
        if (selected == null) return;
        selectedUid = selected.Uid;
        string method;
        var data = new List<(string, object)>();
        if (p.Success)
        {
            method = "playSuccess";
            data.Add(("itemName", ColoredName(selected)));
            Owner.Sound(UpgradeSound);
        }
        else { method = "playFail"; resultUid = 0; }
        SetInfoSlotItem(SelectedName, selected);
        if (valid)
        {
            var found = FindItemByUid(p.ItemUid, gems, out int index);
            var upgraded = found;
            if (found != null && index >= 0 && p.Success)
            {
                upgraded = CreateGemStoneItem(p.Gem, p.Grade, true);
                if (upgraded != null)
                {
                    var old = RecordOf(found.Uid);
                    equipped.Remove(found.Uid);
                    gems[index] = upgraded;
                    if (old != null) equipped[upgraded.Uid] = old with { Gem = upgraded };
                    resultUid = upgraded.Uid;
                    RefreshInfoSlot(Idx(GemsName, index));
                }
            }
            if (upgraded != null) selectedUid = upgraded.Uid;
            if (p.Success && restore) SetRestoreInventory();
        }
        Invoke(method, Host.Obj(data.ToArray()));
        State = 2;
        ClearSelectionIfMissing();
        SetHighlightUid(resultUid);
    }

    /// <summary>FUN_140f78f30 (op 16, a GM fill): the ingredient counts again with the sale (:2088-2094).</summary>
    void OnRefresh()
    {
        if (selected == null || Owner.GmLevel() < 0x32) return;
        State = 1;
        if (Table.Find(selected.ItemId) is { } row) UpdateIngredientCounts(IngredientsName, ingredients, selected, GemStoneUpgradeSale(row.Mask));
    }

    /// <summary>OnGameEventChanged (@0x140f7a440): a "SaleGemStoneUpgrade" change with a gem staged (state 1) runs FUN_140f78110
    /// (:1969-2000): the ingredient counts again with the sale, m_content.m_saleDesc (s_itemsocketsystem_gemstoneupgrade_sale_desc
    /// with rate * 0.01 while a sale is on, else empty) and the fee (s_itemenchant_fee). The exe finds m_upgradeFee but writes the
    /// fee text into m_saleDesc, over the sale text it just set (:1993-1997); here the fee goes to m_upgradeFee and the sale text
    /// stays.</summary>
    public void OnGameEventChanged(string eventName)
    {
        if (Root == null || State != 1 || selected == null || eventName != "SaleGemStoneUpgrade") return;
        var row = Table.Find(selected.ItemId);
        if (row == null) return;
        var sale = GemStoneUpgradeSale(row.Mask);
        long fee = UpdateIngredientCounts(IngredientsName, ingredients, selected, sale);
        var content = Host.Child("m_content", Root);
        if (content == null) return;
        if (Host.Child("m_saleDesc", content) is { } desc)
            Host.Set(desc, "htmlText", sale.Enabled != 0 ? ClientFormat.Format(Owner.T("s_itemsocketsystem_gemstoneupgrade_sale_desc"), sale.Rate * 0.01f) : "");
        if (Host.Child("m_upgradeFee", content) is { } feeField)
            Host.Set(feeField, "htmlText", ClientFormat.Format(Owner.T("s_itemenchant_fee"), AchieveTexts.Group(fee)));
    }

    void ClearSelectionIfMissing()
    {
        FindItemByUid(selectedUid, gems, out int index);
        ClearListSelection(bag);
        if (index < 0) selectedUid = 0;
    }

    void SyncBagSelection()
    {
        FindItemByUid(selectedUid, gems, out int index);
        if (index < 0) { ClearListSelection(bag); selectedUid = 0; return; }
        if (bag == null) return;
        if (Host.Get(bag, "selectedIndex") is var cur && cur != null && (int)Ms2.Avm2.Rt.ToInt32(cur) == index) return;
        Host.Set(bag, "selectedIndex", index);
        Host.Invoke(bag, "invalidate");
    }

    void SetHighlightUid(long uid)
    {
        if (highlightUid != uid && highlightUid != 0)
        {
            FindItemByUid(highlightUid, gems, out int oldIndex);
            if (oldIndex >= 0) SetSlotNew(oldIndex, false);
        }
        if (uid != 0)
        {
            FindItemByUid(uid, gems, out int index);
            if (index >= 0) SetSlotNew(index, true);
        }
        highlightUid = uid;
    }

    // ---- the item events (gemstones only) -----------------------------------------------------------------------------

    public override void ItemAdded(Item item)
    {
        if (Root == null || item?.Data is not { IsGemstone: true }) return;
        if (FindItemByUid(item.Uid, gems, out _) != null) return;
        gems.Add(item);
        RefreshBag(GemsName);
    }

    public override void ItemRemoved(Item item, bool updating)
    {
        if (Root == null || updating || item?.Data is not { IsGemstone: true }) return;
        if (FindItemByUid(item.Uid, gems, out int index) == null) return;
        gems.RemoveAt(index);
        RefreshBag(GemsName);
        Host.Push(Idx(GemsName, gems.Count));
    }

    public override void ItemUpdated(Item item)
    {
        if (Root == null || item?.Data is not { IsGemstone: true }) return;
        if (FindItemByUid(item.Uid, gems, out int index) == null) return;
        gems[index] = item;
        RefreshInfoSlot(Idx(GemsName, index));
    }

    /// <summary>FUN_140f79ad0: a socketed gem's slot marks its equipment, itemEquip for a worn one, itemEquip2 for one in the bag.</summary>
    protected override void SlotExtras(string name, Item item, List<(string, object)> slot)
    {
        if (item == null || RecordOf(item.Uid) is not { Equip: { } equip }) return;
        slot.Add(Owner.InInventory(equip.Uid) ? ("itemEquip2", 1) : ("itemEquip", 1));
    }

    /// <summary>FUN_140f79c50: a socketed gem's tooltip compares its equipment with it.</summary>
    protected override bool FillTooltip(string name, Item item, ItemTooltip tip) =>
        item != null && RecordOf(item.Uid) is { Equip: { } equip } && tip.FillCompare(equip, item);
}
