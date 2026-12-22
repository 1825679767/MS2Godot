using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>What the dialog shows of the doll it dresses (FittingDollPC): the item the doll is made from (FUN_140967160), whether it
/// wears skins (FUN_14121c710 != 0) and the gender (PC::GetGender).</summary>
public sealed record FittingDollView(int ItemId, bool Skin, int Gender);

/// <summary>
/// The fitting doll window, UIFittingDollDialog (client/ms2/uifittingdolldialog.cpp, 0x141933270-0x141934c10; UI id 0x4e77, type
/// name "FittingDollDialog" @0x141933340): the window of a cube fitting doll the home owner dresses. It shows the doll's name,
/// description and the character / equip / emblem frames (SetDollInfo @0x141933b00), tells the movie its bag id and whether the
/// local player owns the plot (FUN_141934070 @0x141934070), opens or focuses the inventory beside it (OnLoadComplete @0x141933910,
/// vfunc_66 @0x1419337c0), highlights matching slots on inventory drag (vfunc_dl_3 @0x141933620, vfunc_dl_4 @0x141933740),
/// supports single-slot bag-to-doll equip (FittingDollSlot::vfunc_18 @0x14121d280 -> InvenSlot::FUN_141405a60 @0x141405a60) and
/// doll-to-bag unequip / right-click remove (FittingDollSlot::vfunc_14 @0x14121d1d0 -> DestroyDollItem @0x14121ddc0), and its
/// OnTransform callback (vfunc_28 @0x1419339d0) asks whether the doll can wear the worn equipment (CanWearEquipment @0x141934430).
/// </summary>
public sealed class FittingDollDialogController : UiController, IFittingDollSlotOwner
{
    public const int UiId = 0x4e77;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    /// <summary>CanWearEquipment's code for the confirm box having been asked.</summary>
    public const int ConfirmAsked = 0x16;
    /// <summary>CanWearEquipment's code with no doll, no player or no plot.</summary>
    public const int NoDoll = 0xd;
    /// <summary>The player state (GetCurStateId) the transform runs in: the button stays off while the player is in it.</summary>
    public const int TransformState = 0x22;
    /// <summary>s_strDestroyDollItem (fittingdollslot_2.cpp:120).</summary>
    public const string DestroyDollItemTag = "destroy_doll_item";

    /// <summary>FittingDollSlotBag::FittingDollSlotBag (@0x14121e7b0, fittingdollslot_3.cpp:54-87): the 12 equip slot ids
    /// for skin (codi) dolls and gear dolls.</summary>
    public static readonly int[] SkinSlots = { 6, 0xe, 0xd, 0xc, 8, 10, 9, 0x10, 7, 0xb, 5, 4 };
    public static readonly int[] GameSlots = { 6, 0xe, 0xf, 0x11, 8, 10, 9, 0x10, 7, 0xb, 5, 4 };

    public override string Movie => "uifittingdolldialog";
    protected override bool TweenEnabled => true;   // UIFittingDollDialog ctor: SetTweenEnabled(1) (uifittingdolldialog.cpp:169)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "FittingDollDialog";

    /// <summary>The id of the doll shown (DAT_143af25f0), set before the dialog opens; closing clears it.</summary>
    public long DollId;
    /// <summary>The doll's data, null with no doll (GetMyPC of the doll id).</summary>
    public Func<long, FittingDollView> Doll = _ => null;
    /// <summary>WorldService::GetLocalPlayer() != null.</summary>
    public Func<bool> HasPlayer = () => false;
    /// <summary>The local player owns the plot the doll stands on (CubeMapInformationService owner == account id).</summary>
    public Func<long, bool> OwnsPlot = _ => false;
    /// <summary>CanWearEquipment's checks (0 can, 2 not the plot's owner, 0xd none, a worn item's error code), and whether a
    /// worn item is bound (the confirm box); only the host knows the equipment.</summary>
    public Func<long, (int Result, bool Bound)> CanWear = _ => (NoDoll, false);
    /// <summary>The own player's state id (PCBase::GetCurStateId).</summary>
    public Func<int> PlayerState = () => 0;
    /// <summary>FittingDoll sends (FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_14121b840: the notice of a result code (FUN_141275260 by string id, FUN_1412752d0 by string key).</summary>
    public Action<FittingDollNotice> ShowNotice = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>CreateSlotBag / FUN_14121e760 (the slot bag the movie shows): type name, doll id, wears skins; the host adds the
    /// local player object id the client passes first.</summary>
    public Action<string, long, bool> CreateBag = (_, _, _) => { };
    public Action<string> FreeBag = _ => { };
    /// <summary>CInputKeyHandler::IsActionKeyDown(0x49406, 0, 0) (MS2DragSlot::vfunc_19, FittingDollSlot::SetEnabled(true), fittingdollslot_2.cpp:134).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>FUN_140d2cfc0 (FittingDollSlot::vfunc_15 @0x14121d1f0, fittingdollslot_2.cpp:152-158): link item into chat.</summary>
    public Action<Item> LinkItem;
    /// <summary>FittingDollSlot::vfunc_20 / vfunc_21 (@0x14121d330 / @0x14121d4a0): plays item material sound on drag start/end.</summary>
    public Action<Item> ItemSound;
    /// <summary>Server time in unix seconds (CItem::IsExpired in InvenSlot::FUN_141405a60).</summary>
    public Func<long> Now = () => 0;
    /// <summary>Feature switch lookup (feature 0xd4 in FittingDollSlot::DestroyDollItem, fittingdollslot_2.cpp:325).</summary>
    public Func<int, bool> Feature = _ => false;
    /// <summary>Optional g_143ab2a90.FUN_140a66200 check for DestroyDollItem: returns (Reason, OwnerName), Reason 0 = usable.</summary>
    public Func<Item, (int Reason, string OwnerName)> DestroyReason;
    /// <summary>FittingDollPC::FUN_14121c9d0 (@0x14121c9d0, fittingdollslot_1.cpp:502-509): true if the bag tab for the item has space.</summary>
    public Func<Item, bool> HasBagRoom = _ => true;
    /// <summary>The inventory window (0x4e2d) when open, else null (UIFittingDollDialog::OnLoadComplete / vfunc_66).</summary>
    public Func<UiController> OpenInventory = () => null;
    /// <summary>CUIService::OpenDialog(0x4e2d) when the inventory is closed on OnLoadComplete (uifittingdolldialog.cpp:277-280).</summary>
    public Action OpenInventoryDialog;
    /// <summary>pInv->FUN_1422dc450() when the inventory is already open on OnLoadComplete (uifittingdolldialog.cpp:281-286).</summary>
    public Action BringInventoryToFront;
    /// <summary>vfunc_66 with the inventory closed: the "openWindowPos" message to the inventory with this id (uifittingdolldialog.cpp:252-261).</summary>
    public event Action<int> InventoryWindowPos;

    /// <summary>m_nTransforming: the transform was sent and the button waits.</summary>
    public bool Transforming { get; private set; }
    /// <summary>DAT_143af25f8: a fitting doll's equipment changed (set by FittingDoll modes 6 and 7 and by item event 0x6200046);
    /// the next vfunc_15 rebuilds the bag and clears it.</summary>
    public bool EquipmentChanged;

    /// <summary>Slot binding name for equip slot id <paramref name="slot"/> (FittingDollSlotBag::vfunc_15 @0x14121ecb0).</summary>
    public string SlotName(int slot) => TypeName + "." + slot.ToString(CultureInfo.InvariantCulture);

    int[] ActiveSlots() => Doll(DollId) is { Skin: true } ? SkinSlots : GameSlots;

    bool ParseSlot(string name, out int slot)
    {
        slot = 0;
        if (string.IsNullOrEmpty(name) || !name.StartsWith(TypeName + ".", StringComparison.Ordinal)) return false;
        if (!int.TryParse(name.AsSpan(TypeName.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out slot)) return false;
        return Array.IndexOf(ActiveSlots(), slot) >= 0;
    }

    Item SlotItem(int slot) => Model != null && Model.ItemSlots.TryGetValue(SlotName(slot), out var s) ? s.Item : null;

    /// <summary>OnLoadComplete @0x141933910 (uifittingdolldialog.cpp:271-287): UIDialog's, SetDollInfo, FUN_141934070,
    /// and opens or brings forward the inventory dialog (0x4e2d).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        SetDollInfo();
        TellBag();
        if (OpenInventory() != null) BringInventoryToFront?.Invoke();
        else OpenInventoryDialog?.Invoke();
    }

    /// <summary>vfunc_66 @0x1419337c0 (uifittingdolldialog.cpp:246-268): with inventory open, positions the two side by side
    /// (FUN_141275c30 with ZERO offsets); with inventory closed, sends "openWindowPos" with this dialog's id (0x4e77).</summary>
    public void PlaceBesideInventory()
    {
        if (Host?.Entity == null) return;
        var place = OpenPosition();
        if (OpenInventory() is { } inv) PlaceSideBySide(this, place, inv);
        else InventoryWindowPos?.Invoke(UiId);
    }

    /// <summary>The inventory that "openWindowPos" opened places itself beside this dialog (UIInventoryDialog::OnMessage,
    /// uiinventorydialog.cpp:813-824, then its vfunc_66 @0x14199c020, :1569-1579: FUN_141275c30 with the asker found by id).
    /// The answer never comes back to this dialog's vfunc_66: an inventory that did not open (the guide refuses it, no bag yet)
    /// leaves this dialog where it is.</summary>
    public void PlaceBesideOpenedInventory()
    {
        if (Host?.Entity == null || OpenInventory() is not { } inv) return;
        PlaceSideBySide(this, OpenPosition(), inv);
    }

    /// <summary>vfunc_dl_3 @0x141933620 (uifittingdolldialog.cpp:222-235): highlights matching equip slots when an inventory
    /// item starts dragging (Invoke("onDragStart", Name_14021c050(primarySlot))).</summary>
    public void OnInventoryDragStart(Item item)
    {
        if (IsClosed || Host?.Entity == null || item == null) return;
        string slotName = ItemModelTable.SlotName(PrimaryEquipSlot(item));
        Host.Invoke(Host.Entity, "onDragStart", slotName);
    }

    /// <summary>vfunc_dl_4 @0x141933740 (uifittingdolldialog.cpp:238-243): clears drag highlights when an inventory drag ends.</summary>
    public void OnInventoryDragEnd()
    {
        if (IsClosed || Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "onDragEnd");
    }

    /// <summary>SetDollInfo @0x141933b00 (:330-365): the doll's name and description (functionDescription) and the frames
    /// "skin_N" / "game_N" (character), "_S" (equip) and "_N" (emblem), N the gender, S 1 with skins.</summary>
    public void SetDollInfo()
    {
        if (Doll(DollId) is not { } d) return;
        if (Host.Child("m_name") is { } name) Host.Set(name, "text", Model.Tables.ItemName(d.ItemId));
        if (Host.Child("m_desc") is { } desc) Host.Set(desc, "text", Model.Tables.ItemDescription(d.ItemId, "functionDescription"));
        if (Host.Child("m_character") is { } ch) Host.Invoke(ch, "gotoAndStop", $"{(d.Skin ? "skin" : "game")}_{d.Gender}");
        if (Host.Child("m_equip") is { } eq) Host.Invoke(eq, "gotoAndStop", $"_{(d.Skin ? 1 : 0)}");
        if (Host.Child("m_emblem") is { } em) Host.Invoke(em, "gotoAndStop", $"_{d.Gender}");
    }

    /// <summary>FUN_141934070 @0x141934070: the slot bag for the doll, and the movie's members bagID and owner.</summary>
    public void TellBag()
    {
        if (!HasPlayer()) return;
        if (Doll(DollId) is not { } d) return;
        bool owner = OwnsPlot(DollId);
        CreateBag(TypeName, DollId, d.Skin);
        Host.Set(Host.Entity, "bagID", TypeName);
        Host.Set(Host.Entity, "owner", owner ? 1 : 0);
        foreach (int s in ActiveSlots()) Host.Push(SlotName(s));
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "notifySlotShiftClick", StringComparison.OrdinalIgnoreCase))
        {
            // FittingDollSlot::vfunc_15 (@0x14121d1f0, fittingdollslot_2.cpp:152-158): link worn doll item into chat.
            if (args is { Length: > 0 } && args[0] is string shiftSlot && ParseSlot(shiftSlot, out int s))
            {
                if (SlotItem(s) is { } linked) LinkItem?.Invoke(linked);
                return true;
            }
            return false;
        }
        if (string.Equals(name, "notifySlotUse", StringComparison.OrdinalIgnoreCase))
        {
            if (args is not { Length: > 0 } || args[0] is not string slotName)
                return false;
            int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
            bool parsed = ParseSlot(slotName, out int slot);
            if (button == 1 && ActionKeyDown(0x49406))
            {
                Item pv = parsed ? SlotItem(slot) : null;
                if (pv == null && Model != null && Model.ItemSlots.TryGetValue(slotName, out var info)) pv = info.Item;
                if (pv != null && IsPreviewHudOn())
                {
                    PreviewItem?.Invoke(pv);
                    return true;
                }
                return parsed;
            }
            if (!parsed) return false;
            if (button == 1)
            {
                // FittingDollSlot::vfunc_14 (@0x14121d1d0, fittingdollslot_2.cpp:145-148): DestroyDollItem.
                DestroyDollItem(slot);
                return true;
            }
            return true;
        }
        if (!string.Equals(name, "OnTransform", StringComparison.OrdinalIgnoreCase)) return false;
        if (!HasPlayer()) return false;
        var (result, bound) = CanWear(DollId);
        if (result == 0 && bound)
        {
            // CanWearEquipment's own confirm box (string 0x303, type 1); its answer 0 sends
            ShowBox(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x303), 1, OnConfirmTransform));
            result = ConfirmAsked;
        }
        if (result == 0) SendTransform();
        else if (result != ConfirmAsked) ShowNotice(FittingDollNotice.For(result));
        return true;
    }

    /// <summary>InvenSlot::FUN_14140d350 (@0x14140d350, invenslot.cpp:1938-1950): the item may be put on the doll, an equipment
    /// item (FUN_14053cbc0) whose skin kind and gender FittingDollPC::FUN_14121c910 (fittingdollslot_1.cpp:490-499) accepts.</summary>
    public bool CanEquipFromInventory(Item item) =>
        item?.Data is { Type: 1 } d && Doll(DollId) is { } doll
        && d.HasSkinType == doll.Skin && d.IsGenderAllowed(doll.Gender);

    /// <summary>
    /// InvenSlot::FUN_141405a60 (@0x141405a60, invenslot.cpp:676-714): equips a single inventory item onto the fitting doll
    /// (called from FittingDollSlot::vfunc_18 on drag drop with the target slot, or InvenSlot::vfunc_14 case 4 on right-click
    /// with targetSlot = 0). Checks equip type, expiry, slot match (notice 0x10), two-handed/top-bottom canonical slot (5 / 8),
    /// and FittingDollPC::FUN_14121c910 (skin/gender), then sends FittingDoll mode 2.
    /// </summary>
    public bool EquipFromInventory(Item item, int targetSlot = 0)
    {
        if (item?.Data == null) return false;
        if (item.Data.Type != 1) return false;                                     // FUN_14053cbc0
        if (item.ExpiryTime > 0 && item.ExpiryTime <= Now()) return false;         // CItem::IsExpired
        int primary = PrimaryEquipSlot(item);
        if (primary == 0) return false;                                            // CItem::FUN_140526c30
        if (Doll(DollId) is not { } doll) return false;
        if (targetSlot != 0 && !ItemHasEquipSlot(item, targetSlot))
        {
            ShowNotice(FittingDollNotice.For(0x10));
            return false;
        }
        int slotType = targetSlot == 0 ? primary : targetSlot;
        var models = Model?.Tables.ItemModels;
        if (WornEquipment.IsTwoHanded(item.Data, models)) slotType = 5;            // FUN_14053d460
        else if (item.Data.EquipSubtype == 0x16) slotType = 8;                     // FUN_14053d2b0

        // FittingDollPC::FUN_14121c910 (@0x14121c910, fittingdollslot_1.cpp:490-499): skin kind and gender
        int err = 0;
        if (item.Data.HasSkinType != doll.Skin) err = doll.Skin ? 4 : 3;
        else if (!item.Data.IsGenderAllowed(doll.Gender)) err = doll.Gender == 0 ? 7 : 8;

        if (err == 0)
        {
            Send(new FittingDollEquipRequest(DollId, item.Uid, (byte)slotType));
            return true;
        }
        ShowNotice(FittingDollNotice.For(err));
        return false;
    }

    /// <summary>
    /// FittingDollSlot::DestroyDollItem (@0x14121ddc0, fittingdollslot_2.cpp:308-380): removes a single worn item from the
    /// fitting doll back to the player's inventory (FittingDoll mode 7), checking plot ownership, feature 0xd4 item-use rules,
    /// and inventory space (FittingDollPC::FUN_14121c9d0 -> notice 1).
    /// </summary>
    public bool DestroyDollItem(int slot)
    {
        if (!HasPlayer()) return false;
        if (Doll(DollId) == null) return false;
        if (!OwnsPlot(DollId)) return false;
        if (SlotItem(slot) is not { } item) return false;
        if (Feature(0xd4) && DestroyReason != null)
        {
            var (reason, ownerName) = DestroyReason(item);
            if (reason != 0)
            {
                string text = "";
                switch (reason)
                {
                    case 3: ShowBox(MessageBoxQueue.CreateWithCallback(Model?.Tables.Common(0xfc) ?? "", 0, null)); break;
                    case 2: ShowBox(MessageBoxQueue.CreateWithCallback(Model?.Tables.Common(0xdc) ?? "", 0, null)); break;
                    case 4: text = ClientFormat.Format(Model?.Tables.Common(0xdb) ?? "", Model?.ShownName(ownerName) ?? ""); break;
                    case 5: text = ClientFormat.Format(Model?.Tables.Common(0xde) ?? "", Model?.ShownName(ownerName) ?? ""); break;
                }
                if (!string.IsNullOrEmpty(text))
                {
                    var box = MessageBoxQueue.CreateWithCallback(text, 0x1a, null);
                    box.Extra = DestroyDollItemTag;
                    box.ItemUid = item.Uid;
                    box.SetButtonPreset(1);
                    box.MustCheck = true;
                    box.SetCheckbox0(Model?.Tables.Common(0x9d1) ?? "", false);
                    ShowBox(box);
                }
                return false;
            }
        }
        int err = HasBagRoom(item) ? 0 : 1;                                        // FittingDollPC::FUN_14121c9d0
        if (err == 0)
        {
            Send(new FittingDollUnequipRequest(DollId, (byte)slot));
            return true;
        }
        ShowNotice(FittingDollNotice.For(err));
        return false;
    }

    int PrimaryEquipSlot(Item item)
    {
        if (item?.Data == null) return 0;
        var m = item.Data.ItemPreset != 0 ? Model?.Tables.ItemModels.Get(item.Data.ItemPreset) : null;
        if (m != null && m.FirstSlotType != 0) return m.FirstSlotType;
        return ItemModelTable.SlotType(item.Data.FirstSlot);
    }

    bool ItemHasEquipSlot(Item item, int slot)
    {
        if (item?.Data == null) return false;
        var m = item.Data.ItemPreset != 0 ? Model?.Tables.ItemModels.Get(item.Data.ItemPreset) : null;
        if (m != null) return m.HasSlotType(slot);
        return ItemModelTable.SlotType(item.Data.FirstSlot) == slot;
    }

    /// <summary>
    /// The ASSlot flags of a worn doll slot: FittingDollSlot::vfunc_8 (@0x14121d810, fittingdollslot_2.cpp:243) builds it with
    /// ASSlot::SetEquipItem(item, pc, slot, 0x49), so no 0x400 (DisableDrag): the worn item is a drag source back to the bag
    /// (DragSlot -> InvenSlot::vfunc_18 / FittingDollSlot::DestroyDollItem, invenslot.cpp:1233). The usable-state marks
    /// (itemLock / disable / conditionLock, :244-253) are not part of the flags: the client sets them for the plot's owner only,
    /// and <see cref="GetBinding"/> does the same. The tooltip flags stay 0x2020.
    /// </summary>
    public const int WornSlotFlags = 0x49, WornTipFlags = 0x2020;

    /// <summary>The model entry of one worn doll item under the slot bag's <paramref name="key"/> (bag.slot).</summary>
    public static ItemInfoSlot WornSlot(string key, Item item) => new(key, item, 0, WornSlotFlags, WornTipFlags);

    // ---- IDragSlotOwner & IFittingDollSlotOwner ----------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _);

    public void RefreshSlot(string name)
    {
        if (ParseSlot(name, out _)) Host.Push(name);
    }

    /// <summary>FittingDollSlot::vfunc_20 (@0x14121d330, fittingdollslot_2.cpp:175-183): item material sound on drag start.</summary>
    public void SlotDragStarted(string name)
    {
        if (ParseSlot(name, out int slot) && SlotItem(slot) is { } item) ItemSound?.Invoke(item);
    }

    /// <summary>FittingDollSlot::vfunc_21 (@0x14121d4a0, fittingdollslot_2.cpp:187-195): item material sound on drag end.</summary>
    public void SlotDragDone(string name)
    {
        if (ParseSlot(name, out int slot) && SlotItem(slot) is { } item) ItemSound?.Invoke(item);
    }

    /// <summary>FittingDollSlot::vfunc_18 (@0x14121d280, fittingdollslot_2.cpp:162-172): bag slot dropped onto a doll slot
    /// equips the item into that slot via InvenSlot::FUN_141405a60, then refreshes the source slot.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (ParseSlot(name, out int slot) && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid)
        {
            if (inv.FindItem(uid) is { } item)
                EquipFromInventory(item, slot);
        }
        sourceOwner?.RefreshSlot(source);
    }

    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>IFittingDollSlotOwner (InvenSlot::vfunc_18, invenslot.cpp:1233): doll slot dropped onto a bag slot removes
    /// the item via DestroyDollItem (FittingDoll mode 7).</summary>
    public void FittingDollDroppedOnBag(string source)
    {
        if (ParseSlot(source, out int slot)) DestroyDollItem(slot);
    }

    /// <summary>OnConfirmTransform @0x141934c10: the answer 0 sends.</summary>
    public bool OnConfirmTransform(int result, MessageBoxData box)
    {
        if (result == 0) SendTransform();
        return true;
    }

    /// <summary>SendFittingDoll @0x141933390: FittingDoll mode 3 with the doll's id, then the button waits.</summary>
    public void SendTransform()
    {
        if (!HasPlayer()) return;
        Send(new FittingDollTransformRequest(DollId));
        if (Host.Child("m_transform") is { } button)
        {
            Transforming = true;
            Host.Set(button, "enabled", false);
        }
    }

    /// <summary>EnableTransformButton @0x141934340 (called by vfunc_15 each update): once the player has left the transform state the
    /// button is on again. Then the doll's equipment change rebuilds the bag (vfunc_15 @0x141933a90).</summary>
    public void Update()
    {
        if (Transforming && HasPlayer() && PlayerState() != TransformState && Host.Child("m_transform") is { } button)
        {
            Transforming = false;
            Host.Set(button, "enabled", true);
        }
        if (EquipmentChanged)
        {
            TellBag();
            EquipmentChanged = false;
        }
    }

    /// <summary>vfunc_33 @0x141933ad0: item event 0x6200046 marks the equipment changed.</summary>
    public void OnItemEvent(int classId)
    {
        if (classId == 0x6200046) EquipmentChanged = true;
    }

    /// <summary>vfunc_67 @0x141933510: the doll id and the slot bag go with the dialog.</summary>
    public override void Close()
    {
        if (!IsClosed)
        {
            DollId = 0;
            FreeBag(TypeName);
        }
        base.Close();
    }

    /// <summary>Slot binding keys exposed to the movie's bag (FittingDollSlotBag::vfunc_15 @0x14121ecb0, fittingdollslot_3.cpp:54-100):
    /// all 12 equip slots for the doll's skin/gear mode so both empty and occupied slots accept drags.</summary>
    public override IEnumerable<string> GetBagSlotBindings(string bag)
    {
        if (bag != TypeName) return Array.Empty<string>();
        var slots = ActiveSlots();
        var list = new List<string>(slots.Length);
        for (int i = 0; i < slots.Length; i++) list.Add(SlotName(slots[i]));
        return list;
    }

    /// <summary>FittingDollSlot::vfunc_9 (@0x14121dc90, fittingdollslot_2.cpp:281-290): sets m_strSlotType on each bound
    /// EquipSlot so empty slots render their slot frame/silhouette and match onDragStart highlights.</summary>
    public override void OnBindData(string name, object data)
    {
        if (name != null && ParseSlot(name, out int slot))
            Host.Set(data, "m_strSlotType", ItemModelTable.SlotName(slot));
    }

    public override object GetBinding(string name)
    {
        if (name != null && ParseSlot(name, out _))
        {
            if (Model == null || !Model.ItemSlots.TryGetValue(name, out var slot)) return null;
            var v = slot.Value(Host, Model, Model.ItemSlotSources);
            // vfunc_8 :244-253: only the plot's owner gets the usable-state marks (GetItemUsableState), after SetEquipItem
            if (v != null && slot.Item != null && OwnsPlot(DollId) && Model.ItemSlotSources?.UsableState is { } usable)
                switch (usable(slot.Item))
                {
                    case 1: Host.Set(v, "itemLock", 1); break;            // SetItemLock
                    case 2: Host.Set(v, "disable", 1); break;             // SetDisable
                    case 3: Host.Set(v, "itemConditionLock", 1); break;   // SetItemConditionLock
                }
            return v;
        }
        return base.GetBinding(name);
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != null && ParseSlot(name, out int slot) && SlotItem(slot) is { } item)
        {
            var tip = new ItemTooltip(Model, 0x200) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(item) ? tip.Data : new AsTooltip();
        }
        return base.GetSlotTooltip(name);
    }
}

/// <summary>A doll result's system notice: a common string id (StringId &gt; 0), or a string key (Key), with the result as the
/// parameter of the default text.</summary>
public readonly record struct FittingDollNotice(int StringId, string Key, int Param)
{
    /// <summary>FUN_14121b840 @0x14121b840 (fittingdollslot_1.cpp:201): result code to notice. An unlisted code is 0x85e with
    /// the code as its parameter.</summary>
    public static FittingDollNotice For(int result) => result switch
    {
        0xc => new(0x863, null, 0),
        2 => new(0x85c, null, 0),
        3 => new(0x85f, null, 0),
        4 => new(0x860, null, 0),
        1 => new(0x85d, null, 0),
        5 => new(0x864, null, 0),
        6 => new(0x865, null, 0),
        7 => new(0x866, null, 0),
        8 => new(0x867, null, 0),
        0x10 => new(0x868, null, 0),
        0x12 => new(0x869, null, 0),
        0x13 => new(0, "s_item_err_binditem_by_gemstone", 0),
        0xd => new(0x86a, null, 0),
        0x14 => new(0, "s_fittingdoll_failswap", 0),
        0x15 => new(0x86b, null, 0),
        _ => new(0x85e, null, result),
    };
}
