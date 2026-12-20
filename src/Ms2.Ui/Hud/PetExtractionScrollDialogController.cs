using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pet extraction window, UIPetExtractionScrollDialog (client/ms2/uipetextractionscrolldialog.cpp, UI id 0x4f4a, type name
/// "PetExtractionScrollDialog", movie uipetextractionscrolldialog). Using a "PetExtraction" scroll opens it (PetExtraction
/// @0x140d21a10: SetScrollUid). A pet dropped from the inventory (FUN_140e71d40) shows the pet and the pet skin badge it makes
/// in the two slots of the bag named by the type name ("PetExtractionScrollDialog.0" and ".1"); onOk asks
/// s_petextraction_conform and its yes uses the scroll with the pet's uid as the argument (OnConfirmUseScroll). The server's
/// PetSkinBadge answer (<see cref="OnResult"/>) is a notice and the close.
/// </summary>
public sealed class PetExtractionScrollDialogController : UiController, IDragSlotOwner
{
    public override string Movie => "uipetextractionscrolldialog";
    protected override bool TweenEnabled => true;   // UIPetExtractionScrollDialog ctor: SetTweenEnabled(1) (uipetextractionscrolldialog.cpp:205)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "PetExtractionScrollDialog";

    public const int UiId = 0x4f4a;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    /// <summary>The GemPetSkin feature (FeatureTable id 0x6c) the answer needs.</summary>
    public const int FeatureId = 0x6c;
    /// <summary>Slot's m_nFlags (its tooltip's ASTooltip flags) and its ASSlot build flags (vfunc_8).</summary>
    public const int TooltipFlags = 0x20, SlotFlags = 0x415;
    /// <summary>The gem type of a pet skin gem (CGemBase::vfunc_1).</summary>
    public const int PetSkinGem = 11;

    /// <summary>FUN_140a63880: the scroll used with an argument (ItemUseRequest).</summary>
    public Action<long, string> UseItem = (_, _) => { };
    /// <summary>Unk_Inventory::FindItemByUid: an inventory item by uid.</summary>
    public Func<long, Item> Find = _ => null;
    /// <summary>ShowSystemNotice(text, 1, 0).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>CreateMessageBox + FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The common string of a key and the item's name (CItem::FUN_140527b10; null uses <see cref="ItemTooltip.FormatName"/>).</summary>
    public Func<string, string> Text;
    public Func<Item, string> ItemName;
    public event Action Closed;
    /// <summary>RefreshInventoryDialog (@0x140e728e0): the open inventory's UpdateButtonState and FUN_141999e00, on the load and the
    /// unload.</summary>
    public event Action InventoryButtons;

    public PetExtractionScrollDialogController()
    {
        Unloaded += () => InventoryButtons?.Invoke();     // vfunc_26 (@0x140e71970): the unload
    }

    /// <summary>m_nScrollUid (SetScrollUid).</summary>
    public long ScrollUid { get; private set; }
    /// <summary>m_nTargetUid: the dropped pet's uid, 0 before a drop.</summary>
    public long TargetUid { get; private set; }
    /// <summary>The bag's items: the pet and the badge it makes (null before a drop).</summary>
    public Item Pet { get; private set; }
    public Item Badge { get; private set; }
    bool closing;

    string T(string key) => Text != null ? Text(key) ?? key : Model?.Tables.Common(key) ?? key;
    string NameOf(Item item) => ItemName != null ? ItemName(item) ?? "" : Model != null ? ItemTooltip.FormatName(Model.Tables, item) : "";
    string SlotName(int i) => TypeName + "." + i.ToString(CultureInfo.InvariantCulture);
    Item ItemOf(string name) => name == SlotName(0) ? Pet : name == SlotName(1) ? Badge : null;
    bool IsSlot(string name) => name == SlotName(0) || name == SlotName(1);

    /// <summary>SetScrollUid (@0x140e72860): only a scroll the inventory has.</summary>
    public void SetScrollUid(long uid)
    {
        if (Find(uid) != null) ScrollUid = uid;
    }

    /// <summary>OnLoadComplete (@0x140e719a0): the inventory redraw (RefreshInventoryDialog), then the empty bag, setData
    /// {array: [{binding}, {binding}]}.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        InventoryButtons?.Invoke();
        Pet = Badge = null;
        if (Host?.Entity == null) return;
        PushSlots();
        Host.Invoke(Host.Entity, "setData", Host.Obj(("array", new object[] { Host.Obj(("binding", TypeName)), Host.Obj(("binding", TypeName)) })));
    }

    /// <summary>vfunc_67 (@0x140e71290): the bag dropped, the target forgotten.</summary>
    public override void Close()
    {
        // a close at once while the close tween runs still unloads now (UIDialog::vfunc_68, uidialog.cpp:620-633), so the
        // inventory gets its break and lock buttons back
        if (closing) { base.Close(); return; }
        closing = true;
        TargetUid = 0;
        Pet = Badge = null;
        base.Close();
        Closed?.Invoke();
    }

    /// <summary>
    /// FUN_140e71d40 (@0x140e71d40): the dropped item must be a pet item whose CPetData has enablePetExtraction; the badge is
    /// the gemPetSkinBaseItemID item at its own rank (GetItemRank), a pet skin gem holding the pet's id. Then the target is the
    /// pet, the bag holds both and setData names them in their rarity's colour. The badge's socket gets CItemSocket::InitSlots
    /// (@0x140620840) of GetMaxSocketCount(its socketDataId, its rarity) and no open slot, so its tooltip shows its slots.
    /// </summary>
    public void DropPet(long uid)
    {
        if (closing || Model == null) return;
        if (Find(uid) is not { } pet || pet.Data == null || !pet.Data.IsPetItem) return;
        int petId = pet.Data.PetId;
        if (Model.Tables.Pets.Find((uint)petId) is not { EnablePetExtraction: true }) return;
        uint gemId = Model.Tables.GemPetSkinBaseItemID;
        var data = Model.Tables.Items.Get((int)gemId);
        if (data == null) return;
        if (!data.IsGemItem) return;                       // IsGem
        var badge = Item.Create(data, data.Rank);
        badge.Record = new EquipItem { Id = (int)gemId, Rarity = badge.Rarity, GemType = PetSkinGem, GemPetId = petId };
        badge.Record.Socket.MaxSlot = (int)(Model.Tables.ItemSockets.GetMaxSocketCount(data, badge.Rarity, Model.IsFeatureEnabled));
        TargetUid = uid;
        Pet = pet;
        Badge = badge;
        if (Host?.Entity == null) return;
        PushSlots();
        Host.Invoke(Host.Entity, "setData", Host.Obj(("array", new object[]
        {
            Host.Obj(("binding", TypeName), ("name", Colored(NameOf(pet), pet.Rarity))),
            Host.Obj(("binding", TypeName), ("name", Colored(NameOf(badge), badge.Rarity))),
        })));
    }

    /// <summary>FUN_14183e9c0: the name in the rank's GetTextColor.</summary>
    string Colored(string name, int rank) =>
        $"<FONT color='#{Model.Tables.Items.TextColor(rank).ToString("x", CultureInfo.InvariantCulture)}'>{name}</FONT>";

    void PushSlots()
    {
        Host.Push(SlotName(0));
        Host.Push(SlotName(1));
    }

    // ---- the movie's commands and the answer -------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140e71cd0): onOk (OnOk @0x140e72920).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!name.Equals("onOk", StringComparison.OrdinalIgnoreCase)) return false;
        OnOk();
        return true;
    }

    /// <summary>OnOk (@0x140e72920): with the target in the inventory, CreateMessageBox(1, s_petextraction_conform, 0, "")
    /// answered by OnConfirmUseScroll.</summary>
    public void OnOk()
    {
        if (Find(TargetUid) == null) return;
        var box = MessageBoxQueue.Create(1, T("s_petextraction_conform"), null, "");
        box.Callback = (button, _) => { OnConfirmUseScroll(button); return true; };
        ShowBox(box);
    }

    /// <summary>OnConfirmUseScroll (@0x140e71880): the yes with the scroll in the inventory uses it, the argument the target's
    /// uid in decimal.</summary>
    public void OnConfirmUseScroll(int button)
    {
        if (button != 0 || Find(ScrollUid) == null) return;
        UseItem(ScrollUid, ((ulong)TargetUid).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// vfunc_79 (@0x140e712e0), only with the GemPetSkin feature: result 0 with both items in the inventory and the badge a pet
    /// skin gem takes the pet id and shows s_petextraction_success with the badge's name; 2 s_petextraction_inventoryfull; any
    /// other s_petextraction_invalid. The dialog closes either way.
    /// </summary>
    public void OnResult(PetSkinBadge p)
    {
        if (closing || p == null) return;
        if (Model == null || !Model.IsFeatureEnabled(FeatureId)) return;
        switch (p.Result)
        {
            case PetSkinBadge.Extracted:
                if (Find(p.PetUid) == null) break;
                if (Find(p.BadgeUid) is not { } badge || badge.Record is not { GemType: PetSkinGem } record) break;
                record.GemPetId = p.PetId;
                Notice(ClientFormat.Format(T("s_petextraction_success"), NameOf(badge)));
                break;
            case PetSkinBadge.InventoryFull:
                Notice(T("s_petextraction_inventoryfull"));
                break;
            default:
                Notice(T("s_petextraction_invalid"));
                break;
        }
        Close();
    }

    // ---- the slots (Slot / SlotBag) ----------------------------------------------------------------------------------

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == TypeName ? new[] { SlotName(0), SlotName(1) } : Array.Empty<string>();

    /// <summary>Slot::vfunc_8 (@0x140e70d70): none without the local player or an item; ASSlot of the item, flags 0x415.</summary>
    public override object GetBinding(string name)
    {
        if (!IsSlot(name)) return base.GetBinding(name);
        var item = ItemOf(name);
        if (item == null || Model == null || !Model.HasLocalPlayer) return null;
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    /// <summary>Slot::vfunc_0 (@0x140e70c70): the item's ASTooltip(flags 0x20).</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!IsSlot(name)) return base.GetSlotTooltip(name);
        var item = ItemOf(name);
        if (Model == null || !Model.HasLocalPlayer || item == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, TooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    /// <summary>Slot::vfunc_13 is 0: the slots are not dragged out.</summary>
    public bool IsDragSlot(string name) => IsSlot(name);
    public void RefreshSlot(string name) { if (IsSlot(name)) Host?.Push(name); }
    public void SlotDragStarted(string name) { }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>Slot::vfunc_18 (@0x140e70bd0): with the local player, an inventory slot's item uid goes to FUN_140e71d40; the
    /// source is refreshed either way (DragSlot::vfunc_10).</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsSlot(name) && Model is { HasLocalPlayer: true } && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid)
            DropPet(uid);
        sourceOwner?.RefreshSlot(source);
    }
}
