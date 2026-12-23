using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIItemAutoUseOptionDialog (client/ms2/uiitemautouseoptiondialog.cpp; UI id 0x4ef4, type name "ItemAutoUseOptionDialog", movie
/// uiitemautouseoptiondialog): the pet's auto-use rows. Two rows, each a drag slot (the item the pet uses) beside a dropdown
/// (m_dropdownItem1/2, the use threshold: rows n * 10 for n = 9 to 0, the last row "off"). The rows start from the own pet's options
/// (<see cref="PetManager.Options"/>); OnClickOk sends them as RequestPet 5 (<see cref="PetOptionsRequest"/>).
/// <para>The rows find their items through the pet manager (CPetManager::FindItemById / CountItems: the pet bag, then the
/// inventory; the hooks <see cref="FindPetItem"/> / <see cref="CountPetItems"/>); a row whose item is not found shows as a locked
/// slot with its dropdown disabled (Slot::vfunc_8's second branch). A pet bag or inventory slot dropped on a row puts its item id
/// there (<see cref="SlotDroppedOn"/>). A row's Shift+click links its item into the chat input (<see cref="SlotShiftClick"/>);
/// the row's tooltip is the found item's (<see cref="GetSlotTooltip"/>).</para>
/// </summary>
public sealed class ItemAutoUseOptionController : UiController, IDragSlotOwner
{
    public override string Movie => "uiitemautouseoptiondialog";
    protected override bool TweenEnabled => true;   // UIItemAutoUseOptionDialog ctor: SetTweenEnabled(1) (uiitemautouseoptiondialog.cpp:498)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemAutoUseOptionDialog";

    public const int UiId = 0x4ef4;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    public const string Bag = "ItemAutoUseOptionDialog";
    /// <summary>DAT_1439ed000: the rows; DAT_1439ed004: the threshold rows.</summary>
    public const int Rows = 2, Thresholds = 10;
    /// <summary>Slot::vfunc_8: ASSlot(2) built with flags 0x1c01f.</summary>
    public const int SlotFlags = 0x1c01f;
    /// <summary>The common strings: the item caption, "off", the threshold row, the item cannot be used, the item is in another row,
    /// two rows use the same threshold, a row has an item without a valid threshold.</summary>
    public const int CaptionId = 0xc08, OffId = 0x576, ThresholdId = 0xc09, NotUsableId = 0xc1c, DuplicateItemId = 0xc1d,
        DuplicateOptionId = 0xc1e, BlockedId = 0xc1f;

    /// <summary>The pet's options (m_info.options): index = row.</summary>
    public Func<IReadOnlyList<PetOption>> Saved = () => Array.Empty<PetOption>();
    /// <summary>Sends the options (FUN_140710590 of RequestPet 5).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>The local player has a pet (PCBase::FUN_141676a10).</summary>
    public Func<bool> HasPet = () => true;
    /// <summary>CPetManager::FindItemById: the pet bag's item of an id, else the inventory's; null when neither holds one.</summary>
    public Func<int, Item> FindPetItem = _ => null;
    /// <summary>The pet inventory's item of a uid (PetSlot::GetPetItemId's lookup), null when it holds none.</summary>
    public Func<long, Item> FindPetItemByUid = _ => null;
    /// <summary>PlayItemSoundById: the item's sound.</summary>
    public Action<int> ItemSoundById = _ => { };
    /// <summary>CPetManager::CountItems(id, 0).</summary>
    public Func<int, int> CountPetItems = _ => 0;
    /// <summary>Slot::FUN_140f4f030: the row swap exchanges the two rows of the pet manager's options (<see cref="PetManager.SwapOptions"/>).</summary>
    public Action<int, int> SwapSaved = (_, _) => { };
    /// <summary>FUN_140d2cfc0 (chatlinkhelpers.cpp:578): the item linked into the chat input.</summary>
    public Action<Item> LinkItem;
    /// <summary>The box is shown (FUN_140d73bc0 / ShowMessageBox).</summary>
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);

    /// <summary>The state the rows' cooldowns are read from (<see cref="Skills.SkillSlotState"/>); null: no cooldown is told.</summary>
    public Func<Skills.SlotWorld> SlotWorld;

    readonly int[] itemOf = new int[Rows];
    readonly object[] slotObjects = new object[Rows];    // each row's bound AS slot (m_value18)
    object[] combos = new object[Rows];

    public static string SlotName(int i) => Bag + "." + i.ToString(CultureInfo.InvariantCulture);

    static bool ParseSlot(object name, out int index)
    {
        index = -1;
        return name is string n && n.StartsWith(Bag + ".", StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(Bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index)
            && index >= 0 && index < Rows;
    }

    /// <summary>The threshold of a dropdown row (m_thresholds: 90, 80 ... 0).</summary>
    public static int Threshold(int row) => (Thresholds - 1 - row) * 10;

    /// <summary>The item id the row holds (Slot::m_nItemId).</summary>
    public int ItemIdOf(int row) => itemOf[row];

    /// <summary>OnLoadComplete (@0x140f4f710): the captions, the dropdowns filled (FUN_140f50230), then RebuildSlotBag.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var saved = Saved();
        for (int i = 0; i < Rows; i++) itemOf[i] = i < saved.Count ? saved[i].Enabled : 0;
        string caption = Model?.Tables.Common(CaptionId) ?? "";
        for (int i = 0; i < Rows; i++)
        {
            if (Host.Child("m_textFieldItem" + (i + 1).ToString(CultureInfo.InvariantCulture)) is { } tf) Host.Set(tf, "text", caption);
            combos[i] = Host.Child("m_dropdownItem" + (i + 1).ToString(CultureInfo.InvariantCulture));
            FillDropdown(combos[i], i, saved);
        }
        RebuildSlotBag();
    }

    /// <summary>FUN_140f50230: the rows (label and condition), vfunc_24(true) (invalidate then validateNow, as the game option
    /// dropdowns), then the saved row's type selected, else the last row.</summary>
    void FillDropdown(object combo, int row, IReadOnlyList<PetOption> saved)
    {
        if (combo == null) return;
        var dp = Host.Get(combo, "dataProvider");
        if (!Rt.IsNullish(dp))
        {
            Host.Invoke(dp, "cleanUp");
            string format = Model?.Tables.Common(ThresholdId) ?? "";
            for (int i = 0; i < Thresholds; i++)
            {
                int cond = Threshold(i);
                string label = cond == 0 ? Model?.Tables.Common(OffId) ?? "" : ClientFormat.Format(format, (uint)cond);
                Host.Invoke(dp, "push", new Dictionary<string, object> { ["condition"] = (uint)cond, ["label"] = label });
            }
        }
        Host.Invoke(combo, "invalidate");
        Host.Invoke(combo, "validateNow");
        Host.Set(combo, "selectedIndex", row < saved.Count ? saved[row].Type : Thresholds - 1);
    }

    /// <summary>RebuildSlotBag (@0x140f50190): the bag registered with its slots, the movie's createSlotBag, then the slots pushed.</summary>
    void RebuildSlotBag()
    {
        if (Host?.Entity == null) return;
        Host.Invoke("createSlotBag");
        for (int i = 0; i < Rows; i++) Host.Push(SlotName(i));
    }

    /// <summary>vfunc_28 (@0x140f4f9c0): OnClickOk; UIDialog's OnCloseDialog is the base's.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickok": OnClickOk(); return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick": return SlotShiftClick(args);
        }
        return false;
    }

    /// <summary>NotifyDragSlot::SlotUse: button 0 pushes the slot again, button 1 is Slot::vfunc_14 (<see cref="RemoveFromSlot"/>).</summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) Host.Push(SlotName(i));
        else if (button == 1) RemoveFromSlot(i);
        return true;
    }

    /// <summary>NotifyDragSlot::SlotShiftClick, Slot::vfunc_15 (@0x140f4e340, uiitemautouseoptiondialog.cpp:277-283): the pet manager's
    /// item of the row's id (CPetManager::FindItemById) linked into the chat input (FUN_140d2cfc0), then DragSlot::vfunc_15 (the slot
    /// pushed again). A row whose item the pet no longer holds links nothing.</summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        if (FindPetItem(itemOf[i]) is { } item) LinkItem?.Invoke(item);
        Host.Push(SlotName(i));
        return true;
    }

    /// <summary>Slot::vfunc_14 (@0x140f4e300): the dropdown goes to its last row and is disabled (state 2), the slot is cleared (vfunc_11).</summary>
    public void RemoveFromSlot(int row)
    {
        if (row < 0 || row >= Rows) return;
        SetDropdownState(2, row);
        itemOf[row] = 0;
        Host.Push(SlotName(row));
    }

    /// <summary>A row's dropdown on a threshold row (the movie's own selection); false when the row has no dropdown.</summary>
    public bool SelectRow(int row, int selected)
    {
        if (row < 0 || row >= Rows || combos[row] == null) return false;
        Host.Set(combos[row], "selectedIndex", selected);
        return true;
    }

    /// <summary>SetDropdownState (@0x140f50090): 0 disabled, 1 enabled, 2 the last row selected and disabled.</summary>
    void SetDropdownState(int state, int row)
    {
        if (row < 0 || row >= Rows || combos[row] == null) return;
        if (state == 0) Host.Set(combos[row], "enabled", false);
        else if (state == 1) Host.Set(combos[row], "enabled", true);
        else if (state == 2) { Host.Set(combos[row], "selectedIndex", Thresholds - 1); Host.Set(combos[row], "enabled", false); }
    }

    /// <summary>The bind: the row keeps its AS slot, which the cooldown events call.</summary>
    public override void OnBindData(string name, object data) { if (ParseSlot(name, out int i)) slotObjects[i] = data; }

    protected internal override void OnUnload()
    {
        base.OnUnload();
        Array.Clear(slotObjects);
    }

    /// <summary>vfunc_oa0_25 (@0x140f4fa30, uiitemautouseoptiondialog.cpp:568) through the slot bag to Slot::vfunc_23 (:358): a cooldown
    /// started on <paramref name="key"/>; a row whose found item casts a skill on that key runs its slot's onCooldownStart.</summary>
    public void OnCooldownStarted(ulong key)
    {
        for (int i = 0; i < Rows; i++)
            if (RowSkill(i) is { } id && SlotWorld?.Invoke() is { } w && Skills.SkillSlotState.NotifyCooldownStart(w, id, key, out float remain, out float total))
                Host.Invoke(slotObjects[i], "onCooldownStart", (double)remain, (double)total);
    }

    /// <summary>vfunc_oa0_26 (@0x140f4fa90, :576) through the slot bag to Slot::vfunc_24 (:364): a cooldown ended.</summary>
    public void OnCooldownEnded(ulong key)
    {
        for (int i = 0; i < Rows; i++)
            if (RowSkill(i) is { } id && SlotWorld?.Invoke() is { } w && Skills.SkillSlotState.NotifyCooldownEnd(w, id, key))
                Host.Invoke(slotObjects[i], "onCooldownEnd");
    }

    /// <summary>Slot::FUN_140f4e0e0 (:217): the skill of the row's item, found through the pet manager; null for none.</summary>
    uint? RowSkill(int row) =>
        !IsClosed && Host?.Entity != null && slotObjects[row] != null && FindPetItem(itemOf[row])?.Data is { SkillId: > 0 } d ? (uint)d.SkillId : null;

    // ---- slots -------------------------------------------------------------------------------------------------------

    public override IEnumerable<string> GetBagSlotBindings(string bag)
        => bag == Bag ? Enumerable.Range(0, Rows).Select(SlotName) : Array.Empty<string>();

    /// <summary>Slot::vfunc_8 (@0x140f4ee10): a pet inventory item found by the row's id fills ASSlot(2) with flags 0x1c01f and the count
    /// (the dropdown enabled); else the saved option's item as a locked slot (SetItemById(id, 1, 0), the dropdown disabled).</summary>
    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out int row)) return base.GetBinding(name);
        if (Model == null || !Model.HasLocalPlayer) return null;
        var slot = new List<(string, object)>();
        if (FindPetItem(itemOf[row]) is { } item)
        {
            SetDropdownState(1, row);
            if (!ItemSlot.Build(slot, item, true, SlotFlags, Model, Model.ItemSlotSources)) return null;
            int count = CountPetItems(item.Data.Id);
            if (count > 0) slot.Add(("itemCount", count.ToString(CultureInfo.InvariantCulture)));
            return Host.Obj(slot.ToArray());
        }
        SetDropdownState(0, row);
        var saved = Saved();
        if (row < saved.Count && ItemSlot.BuildById(slot, saved[row].Enabled, 1, 0, Model, Model.ItemSlotSources))
        {
            slot.Add(("itemLock", 1));                                                // SetItemLock(1)
            return Host.Obj(slot.ToArray());
        }
        return null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out int row)) return base.GetSlotTooltip(name);
        if (Model == null || !Model.HasLocalPlayer) return new AsTooltip();
        var tip = new ItemTooltip(Model, 0x80) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return FindPetItem(itemOf[row]) is { } item && tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _);
    public void RefreshSlot(string name) { if (ParseSlot(name, out _)) Host.Push(name); }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>Slot::vfunc_18 (@0x140f4e410), a slot dropped on a row (needs the local player): another row exchanges the two rows'
    /// items and option rows; a pet bag slot (PetSlot) or an inventory slot (InvenSlot) gives its item id, which the pet's inventory
    /// must find (FindItemById), then already in a row 0xc1d (FUN_140f4e1c0), not an auto-use item 0xc1c, below the item's level the
    /// not-enough-level box (the source stays as it is); else the row takes the id with its item sound. The source is pushed again.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (!ParseSlot(name, out int to) || Model == null || !Model.HasLocalPlayer) { sourceOwner?.RefreshSlot(source); return; }
        if (ReferenceEquals(sourceOwner, this))
        {
            if (ParseSlot(source, out int from) && from != to)
            {
                (itemOf[from], itemOf[to]) = (itemOf[to], itemOf[from]);
                SwapSaved(to, from);                                                  // FUN_140f4f030(pFrom->GetIndex())
                Host.Push(SlotName(from));
                Host.Push(SlotName(to));
                return;
            }
        }
        else if (DroppedItemId(source, sourceOwner) is int id && FindPetItem(id) is { } item)
        {
            if (InRow(id)) Notice(DuplicateItemId);
            else if (!item.Data.IsConsumable) Notice(NotUsableId);
            else if (!item.Data.IsLevelAllowed(Model.Player.Level))
            {
                ShowData(MessageBoxQueue.Create(0, Model.Tables.Common("s_err_not_enough_level") ?? "", null, ""));
                return;
            }
            else
            {
                itemOf[to] = id;
                ItemSoundById(id);
                Host.Push(SlotName(to));
            }
        }
        sourceOwner?.RefreshSlot(source);
    }

    /// <summary>PetSlot::GetPetItemId / InvenSlot::GetItemId of the dragged slot; null for another source or an empty slot.</summary>
    int? DroppedItemId(string source, IDragSlotOwner owner)
    {
        if (owner is IPetSlotOwner pets && pets.PetSlotUid(source) is long petUid)
            return FindPetItemByUid(petUid)?.Data?.Id;
        if (owner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid && uid != 0)
            return inv.FindItem(uid)?.Data?.Id;
        return null;
    }

    /// <summary>FUN_140f4faf0: a row holds the item id and the pet's inventory has that item.</summary>
    bool InRow(int id)
    {
        for (int i = 0; i < Rows; i++)
            if (itemOf[i] == id && FindPetItem(itemOf[i]) != null) return true;
        return false;
    }

    /// <summary>The checks of an item put in a row (vfunc_18's pet-slot and item-slot branches, FUN_140f4fc40): not an auto-use item
    /// 0xc1c, already in a row 0xc1d (FUN_140f4faf0: only rows whose item the pet's inventory has), below the item's level the not-enough-level box. Returns true when it is accepted.</summary>
    public bool CheckItem(Item item)
    {
        if (item?.Data == null || Model == null) return false;
        if (!item.Data.IsConsumable) { Notice(NotUsableId); return false; }
        if (InRow(item.Data.Id)) { Notice(DuplicateItemId); return false; }
        if (!item.Data.IsLevelAllowed(Model.Player.Level))
        {
            ShowData(MessageBoxQueue.Create(0, Model.Tables.Common("s_err_not_enough_level") ?? "", null, ""));
            return false;
        }
        return true;
    }

    /// <summary>FUN_140f4fc40 (@0x140f4fc40): an item from the pet's inventory goes in the first row that has no item id, else the first
    /// row whose item the pet no longer holds, else row 0 (after <see cref="CheckItem"/>).</summary>
    public void AddFromPetInventory(Item item)
    {
        if (!CheckItem(item)) return;
        int row = Array.FindIndex(itemOf, id => id == 0);
        if (row < 0) row = Array.FindIndex(itemOf, id => FindPetItem(id) == null);
        if (row < 0) row = 0;
        itemOf[row] = item.Data.Id;
        Host.Push(SlotName(row));
    }

    void Notice(int id)
    {
        if (Model != null) ShowData(MessageBoxQueue.Create(0, Model.Tables.Common(id) ?? "", null, ""));
    }

    // ---- OK ----------------------------------------------------------------------------------------------------------

    /// <summary>OnClickOk (@0x140f50480): a pet is needed; per row the dropdown's selected index (-1: an item in the row blocks) and the
    /// row's item make the option (type, threshold as a float, item id). Two rows with an item and the same threshold other than the last
    /// row (FUN_1401ff680): 0xc1e; a blocked row: 0xc1f; else RequestPet 5 is sent and the dialog closes (vfunc_67).</summary>
    public void OnClickOk()
    {
        if (Model == null || !Model.HasLocalPlayer || !HasPet()) return;
        bool blocked = false;
        var options = new List<PetOption>();
        for (int i = 0; i < Rows; i++)
        {
            if (combos[i] == null) continue;
            int sel = Rt.ToInt32(Host.Get(combos[i], "selectedIndex"));
            if (sel > -1 && sel < Thresholds) options.Add(new PetOption(sel, Threshold(sel), itemOf[i]));
            else if (itemOf[i] != 0) blocked = true;
        }
        if (!OptionsValid(options)) { Notice(DuplicateOptionId); return; }
        if (blocked) { Notice(BlockedId); return; }
        Send(new PetOptionsRequest(options));
        Close();
    }

    /// <summary>Unk_PetOptions::FUN_1401ff680 (@0x1401ff680): the options with an item and a type other than the last row use distinct types.</summary>
    public static bool OptionsValid(IEnumerable<PetOption> options)
    {
        var seen = new HashSet<int>();
        foreach (var o in options)
        {
            if (o.Enabled == 0 || o.Type == Thresholds - 1) continue;
            if (!seen.Add(o.Type)) return false;
        }
        return true;
    }
}
