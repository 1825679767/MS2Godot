using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The global inventory's (g_143ab2a90, Unk_Inventory) equip request: RequestEquipItem and CanEquipItem with their boxes and
/// the bind-on-equip box's yes. The client has one inventory whatever window is open; the bag dialog
/// (<see cref="InventoryController"/>), the bind box's answer and the auto-equip (<see cref="AutoEquip"/>) all go through it,
/// so one without the bag dialog open still asks and sends. What it reads comes from its owner: the HUD model, the live bag
/// view, the own character's record and the box and notice outputs.
/// </summary>
public sealed class InventoryEquip
{
    /// <summary>The HUD model: features, tables, the local player's name and WorldService::GetLocalPlayer.</summary>
    public Func<UiModel> Model = () => null;
    /// <summary>The bag view (FindItemByUid, the server time, the equip send); null without a bag.</summary>
    public Func<InventoryView> View = () => null;
    /// <summary>The wearer's record (gender, job, level and the worn items), null when not known.</summary>
    public Func<PcInfo> Wearer = () => null;
    /// <summary>The own player's GetItemRequirementError states (<see cref="ItemUse.InPcBang"/>, <see cref="ItemUse.IsVip"/>,
    /// <see cref="ItemUse.WeddingInProgress"/>), read at each request; null: not checked.</summary>
    public Func<ItemUse> PlayerItemUse = () => null;
    /// <summary>PCBase::IsDead of the local player.</summary>
    public Func<bool> LocalPlayerDead = () => false;
    /// <summary>ShowSystemNotice of a common string, by its key.</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>FUN_141275260(id, 1, 1): the system notice of a common string, by its id.</summary>
    public Action<int> SystemNoticeId = _ => { };
    /// <summary>PlaySystemSound for FUN_140a65e30 warning sounds (s_warningLevel/Gender/Class, inventory.cpp:1633-1643).</summary>
    public Action<string> WarningSound = _ => { };

    /// <summary>The item's material sound (PlayItemSound), played after the equip request.</summary>
    public Action<Item> ItemSound = _ => { };
    /// <summary>The message box layer's show.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_140a661e0 of an item id (<see cref="SurvivalItemRule"/>): refused, its notice shown.</summary>
    public Func<int, bool> SurvivalRefused = _ => false;

    bool Feature(int id) => Model()?.IsFeatureEnabled(id) == true;

    /// <summary>
    /// Unk_Inventory::RequestEquipItem(item, slot, layer, skipBinding) (inventory.cpp:1236); 1 when the request went out or the
    /// bind box was shown (the caller's "asked" result), else 0. While the guide restricts putting items on
    /// (CGuideManager::IsRestricted(4), :1237): notice 2185 (<see cref="Guide.GuideManager.ItemPutOnOffNotice"/>), 0; no item
    /// or no local player, 0; a dead local player (IsDead, :1241), box 66 (<see cref="MyInfoController.DeadKey"/>), 0.
    /// FUN_140a65e30 (:1630) on GetItemUseError (:1572): an expired item (CItem::IsExpired, server time) without a maid id:
    /// box 225 (FUN_140d73bc0: ShowMessageBox(GetStringCommon(id), 0)); GetItemRequirementError (:1586) on the wearer's
    /// record: gender box 45, job box 232 for an equipment item else 233, level box 224; each 0. A slot of 0 is
    /// <see cref="WornEquipment.EquipSlotFor"/> (FUN_141420a70; worn items usable as PC::CanUseItem's expiry,
    /// CItem::FUN_140528980 (item.cpp:1717: expired, not a pet and no maid id), and codi-layer parts). CanEquipItem (:1418)
    /// refusing: 0. Unless <paramref name="skipBinding"/>, an item that binds on equip and is not bound asks first
    /// (:1245-1256): box 17 with s_msg_transfer_bind_when_equip and the player's name, tag
    /// <see cref="InventoryController.BindOnEquipBox"/>, the slot asked for and the layer appended, the item uid and entry,
    /// yes / no; 1. Its yes comes back as <see cref="ConfirmBindEquip"/>, which asks again with the skip. FUN_140a661e0 is
    /// always 1; then the send (ItemEquip 0x16 mode 0), with the layer mapped as FUN_1401fb870 (2 only with feature 142);
    /// 1. Nothing is put on here: the server's equip packets do.
    /// GetItemRequirementError's PC bang test (error 6, box 226) before the gender and its VIP and wedding tests (error 7, the
    /// s_item_err_puton_vip box for both) after the level read <see cref="PlayerItemUse"/>'s states.
    /// The music score part of FUN_140528980 (a score item needs an empty custom score or a use left, a custom-note score its music
    /// block in state 0 or 1) is <see cref="ItemUse.IsUsable"/>, read above. The warning sounds (s_warningLevel, s_warningGender,
    /// s_warningClass) play through <see cref="WarningSound"/> (FUN_140a65e30, inventory.cpp:1633-1643). The equip request is followed by the
    /// item's material sound (<see cref="ItemSound"/>, inventory.cpp:1270-1274). Without the wearer's record the requirement
    /// checks are skipped (the client always has the player).
    /// </summary>
    public int RequestEquipItem(Item item, int slot, int layer, bool skipBinding = false)
    {
        if (Guide.GuideManager.Current?.IsRestricted(Guide.GuideLimit.ItemPutOn) == true)
        { SystemNotice(Guide.GuideManager.ItemPutOnOffNotice); return 0; }
        var model = Model();
        var view = View();
        if (item?.Data == null || model == null || view == null || !model.HasLocalPlayer) return 0;
        if (LocalPlayerDead()) { ShowCommonBox(MyInfoController.DeadKey); return 0; }      // inventory.cpp:1241
        var d = item.Data;
        long now = view.ServerTime();
        bool expired = item.ExpiryTime > 0 && item.ExpiryTime <= now;
        if (expired && !d.HasMaidId) { ShowCommonBox(InventoryController.ExpiredKey); return 0; }
        var record = Wearer();
        var use = PlayerItemUse();
        // GetItemRequirementError (:1594) error 6: FUN_140a65e30's box 226 (0xe2, :1646)
        if (use != null && d.PCBang && !use.InPcBang) { ShowCommonBox(InventoryController.PcBangBoxId); return 0; }
        if (record != null && !d.IsGenderAllowed(record.Gender))
        { WarningSound(InventoryController.GenderWarningSound); ShowCommonBox(InventoryController.GenderKey); return 0; }
        if (record != null && !d.IsJobAllowed(record.JobGroup))
        { WarningSound(InventoryController.ClassWarningSound); ShowCommonBox(d.Type == 1 ? InventoryController.EquipJobKey : InventoryController.DisabledJobKey); return 0; }
        if (record != null && !d.IsLevelAllowed(record.Level))
        { WarningSound(InventoryController.LevelWarningSound); ShowCommonBox(InventoryController.LowLevelKey); return 0; }
        // :1598-1599 error 7, the VIP box for both (FUN_140a65e30 :1647)
        if (use != null && (d.Vip && !use.IsVip || d.Wedding && !use.WeddingInProgress)) { ShowCommonBox(InventoryController.VipKey); return 0; }
        if (!ItemUse.IsUsable(item, expired)) return 0;   // error 10 (:1584, :1648)
        var models = model.Tables.ItemModels;
        var worn = WornEquipment.Of(record, model.Tables.Items) ?? WornEquipment.Of(new PcInfo { Equips = new List<EquipItem>() }, model.Tables.Items);
        bool CanUse(Item w) => ItemLevels.Usable(w, now) && (record?.CodiActive == true || !IsLayer2(w));
        bool IsLayer2(Item w) => record?.Outfit2?.Any(o => o.Uid == w.Uid) == true;
        int selected = slot == 0 ? worn.EquipSlotFor(item, models, Feature, CanUse, w => ItemLevels.Of(w)?.Total) : slot;
        if (!CanEquipItem(item, selected, layer)) return 0;      // inventory.cpp:1244: the slot picked, not the one asked for
        if (!skipBinding && InventoryController.NeedsBindConfirm(item))
        {
            // inventory.cpp:1245-1256: the box keeps the slot asked for (0: chosen again on the yes) and the layer
            var box = BindBox(model, item, InventoryController.BindOnEquipKey, InventoryController.BindOnEquipBox);
            box.Append((uint)slot);
            box.Append((uint)layer);
            ShowBox(box);
            return 1;
        }
        if (SurvivalRefused(d.Id)) return 0;                     // FUN_140a661e0, inventory.cpp:1483
        byte mode = layer switch { 1 => 1, 2 => Feature(142) ? (byte)2 : (byte)1, _ => 0 };
        view.RequestEquip?.Invoke(item.Uid, (byte)selected, mode);
        ItemSound(item);      // "ms2sound/sound/item" + GetMaterialSoundName, inventory.cpp:1270-1274
        return 1;
    }

    /// <summary>
    /// Unk_Inventory::CanEquipItem @0x140a63950 (inventory.cpp:1418-1555). Not an equipment item with model groups none of type
    /// 0 (FUN_14053c710): false. Layer 2 without feature 0x8e or a skin type: box s_item_err_Invalid_slot_codi; layer 1 without
    /// a skin type: box 0xd3 (211). Then by the wearer's equipment (CEquipment's slots, <see cref="EquipmentSlots"/>: a
    /// two-hander fills RH and LH, a top-and-bottom outfit CL and PA; layer 0 the game items, 1 the skins, 2 the variant-2
    /// outfits, read only with feature 0x8e):
    /// a skin or layer-2 weapon (FUN_14053d2f0) must fit the base weapon PC::vfunc_132 names (<see cref="SkinCategory"/>) and the
    /// gender (CItem::FUN_140525e50, <see cref="WornEquipment.Fits"/>), else box 0xd2 (210). A game two-hander (FUN_14053d460):
    /// the worn RH and LH skins must be usable (CItem::FUN_140528980, <see cref="ItemLevels.Usable"/>) and fit its subtype, else
    /// box 0xd4 (212); the layer-2 pair the same with box s_item_err_codi_slot. Another game weapon: a two-handed RH skin, box
    /// 0xd4 (layer 2: s_item_err_codi_slot); then the skin in the target slot must be usable and fit, the same boxes. Any game
    /// item put in RH or LH while a two-hander is the game item there: a skin in the other hand (or, with 0x8e, a layer-2 item
    /// there) gives box 0xd6 (214).
    /// With no empty cell in the item's tab (FUN_140a61430 of FUN_140a617f0): a two-hander while RH and LH hold two different
    /// items, or a top-and-bottom outfit (FUN_14053d2b0, equip subtype 0x16) while CL and PA do, at the item's layer
    /// (CItem::FUN_14052a170: 1 with a skin type, 2 for a variant-2 outfit with 0x8e, else 0): system notice 0x43, false (the
    /// swap would need a free cell for the second item). Without the wearer's record the equipment checks see nothing worn.
    /// That notice plays the bag warning sound (PlaySystemSound(DAT_143ab78e8) = s_warningBag, :1540 and :1549) through
    /// <see cref="WarningSound"/>.
    /// Last, an item with a cube texture mesh while action 4 is blocked: ShowBlockNotice, false (:1555; the block notice has no
    /// sound).
    /// </summary>
    public bool CanEquipItem(Item item, int slot, int layer)
    {
        var model = Model();
        var d = item?.Data;
        if (model == null || d == null) return false;
        var models = model.Tables.ItemModels;
        if (d.Type != 1 || models.Get(d.ItemPreset) is not { SlotTypes.Count: > 0 } m || m.SlotTypes.Contains(0)) return false;
        bool codi = Feature(0x8e);
        if (layer == 2 && (!codi || !d.HasSkinType)) { ShowCommonBox(InventoryController.InvalidCodiSlotKey); return false; }
        if (layer == 1 && !d.HasSkinType) { ShowCommonBox(InventoryController.InvalidSlotKey); return false; }
        var record = Wearer();
        int gender = record?.Gender ?? 2;
        var slots = EquipmentSlots.Of(record, model.Tables.Items, models);
        Item At(int s, int l) => slots?.At(s, l);
        long now = View()?.ServerTime() ?? 0;
        bool Accepts(Item worn, int kind) => ItemLevels.Usable(worn, now) && WornEquipment.Fits(worn.Data, gender, kind, models);
        if (layer == 2 || d.HasSkinType)
        {
            // :1435-1440
            if (WornEquipment.IsWeapon(d, models) && !WornEquipment.Fits(d, gender, SkinCategory(d, slot, layer == 2, At, models), models))
            { ShowCommonBox(SkinMismatchBoxId); return false; }
        }
        else
        {
            int kind = d.EquipSubtype;
            if (WornEquipment.IsTwoHanded(d, models))
            {
                // :1443-1474
                foreach (int s in new[] { 5, 4 })
                    if (At(s, 1) is { } w && !Accepts(w, kind)) { ShowCommonBox(SkinBlocksBoxId); return false; }
                if (codi)
                    foreach (int s in new[] { 5, 4 })
                        if (At(s, 2) is { } w && !Accepts(w, kind)) { ShowCommonBox(CodiSlotKey); return false; }
            }
            else
            {
                if (WornEquipment.IsWeapon(d, models))
                {
                    // :1477-1505
                    if (At(5, 1) is { } rh && WornEquipment.IsTwoHanded(rh.Data, models)) { ShowCommonBox(SkinBlocksBoxId); return false; }
                    if (codi && At(5, 2) is { } rh2 && WornEquipment.IsTwoHanded(rh2.Data, models)) { ShowCommonBox(CodiSlotKey); return false; }
                    if (At(slot, 1) is { } cur && !Accepts(cur, kind)) { ShowCommonBox(SkinBlocksBoxId); return false; }
                    if (codi && At(slot, 2) is { } cur2 && !Accepts(cur2, kind)) { ShowCommonBox(CodiSlotKey); return false; }
                }
                // :1507-1524
                if (slot is 5 or 4 && At(slot, 0) is { } baseItem && WornEquipment.IsTwoHanded(baseItem.Data, models))
                {
                    int other = slot == 5 ? 4 : 5;
                    if (At(other, 1) != null || codi && At(other, 2) != null) { ShowCommonBox(PairSkinBoxId); return false; }
                }
            }
        }
        var view = View();
        if (view != null && !view.HasEmptyCell(view.TabOfItem(d.Id)))
        {
            // :1527-1546
            int pairLayer = codi && IsLayer2(record, item) ? 2 : d.HasSkinType ? 1 : 0;
            bool Split(int a, int b) => At(a, pairLayer) is { } x && At(b, pairLayer) is { } y && !ReferenceEquals(x, y);
            if (WornEquipment.IsTwoHanded(d, models) && Split(4, 5) || d.EquipSubtype == 0x16 && Split(8, 9))
            { SystemNoticeId(BagFullNoticeId); WarningSound(InventoryController.BagWarningSound); return false; }
        }
        if (d.HasCubeTextureMesh && Model()?.Blocks?.Blocked(CubeTextureAction) == true) return false;    // :1555
        return true;
    }

    /// <summary>The blocked action of putting on an item with a cube texture mesh (inventory.cpp:1555).</summary>
    public const int CubeTextureAction = 4;

    /// <summary>
    /// PC::vfunc_132 @0x141657e20 (pc.cpp:1688) for a weapon put on as a skin (or at layer 2, <paramref name="force"/>): the
    /// equip subtype of the game (layer 0) weapon it has to match, 0 for any. A two-hander: the RH item's, else the LH one's; a
    /// dual-wield kind (FUN_14053d510, subtypes 0x1f / 0x22): the target slot's; another one-handed weapon (FUN_14053d340): RH's
    /// when its model has an RH group, else LH's. Not a weapon, or a game item without force: 0.
    /// </summary>
    public static int SkinCategory(ItemData d, int slot, bool force, Func<int, int, Item> at, ItemModelTable models)
    {
        if (!(force || d.HasSkinType) || !WornEquipment.IsWeapon(d, models)) return 0;
        int Kind(int s) => at(s, 0)?.Data.EquipSubtype ?? 0;
        if (WornEquipment.IsTwoHanded(d, models)) { int k = Kind(5); return k != 0 ? k : Kind(4); }
        if (WornEquipment.IsDualWieldWeapon(d)) return Kind(slot);
        if (WornEquipment.IsOneSlotWeapon(d, models)) return Kind(models.Get(d.ItemPreset)?.HasSlotType(5) == true ? 5 : 4);
        return 0;
    }

    /// <summary>CItem::FUN_14052a170 (item.cpp:1629) is 2: the item is one of the wearer's variant-2 outfits.</summary>
    static bool IsLayer2(PcInfo record, Item item) => record?.Outfit2?.Any(o => o.Uid == item.Uid) == true;

    /// <summary>CanEquipItem's boxes (FUN_140d73bc0(id, 0, null, "")): 0xd2 a skin weapon that does not fit the game weapon,
    /// 0xd4 a game weapon the worn skins do not fit, 0xd6 the other hand's skin under a two-hander.</summary>
    public const int SkinMismatchBoxId = 0xd2, SkinBlocksBoxId = 0xd4, PairSkinBoxId = 0xd6;
    /// <summary>The layer-2 (codi) form of box 0xd4.</summary>
    public const string CodiSlotKey = "s_item_err_codi_slot";
    /// <summary>FUN_141275260(0x43, 1, 1): the bag has no room.</summary>
    public const int BagFullNoticeId = 0x43;

    /// <summary>HandleUseBindEquipItemButton @0x1419fdf80 (uimessagebox.cpp:1885), the yes: FindItemByUid of the box's item
    /// uid, then RequestEquipItem(item, arg 0, arg 1, 1), the slot and mode the box kept; its result. Null when the inventory
    /// no longer has the item (the handler's 0).</summary>
    public int? ConfirmBindEquip(long uid, uint slot, uint mode)
    {
        var model = Model();
        if (View()?.FindByUid(uid) is not { } e || model == null) return null;
        var item = InventoryController.ToItem(e, model.Tables.Items);
        if (item == null) return null;
        return RequestEquipItem(item, (int)slot, (int)mode, true);
    }

    /// <summary>
    /// The bind box of RequestEquipItem (inventory.cpp:1245-1256) and UseItem (unit_140d1ae30_itemfunctiondispatch.cpp:509-518):
    /// CreateMessageBox(0x11 / 17, the key's text with the player's name, no listener, the tag), SetItemUid, SetItemEntry(item,
    /// FUN_140527b10 (the item's name), 1, 0, -1, -1, 1), SetButtonLabelIds(0x477, 0x478, 0). The equip box appends its slot
    /// and mode first.
    /// </summary>
    internal static MessageBoxData BindBox(UiModel model, Item item, string key, string tag)
    {
        string text = Ms2.Quest.ClientFormat.Format(model.Tables.Common(key) ?? "", model.ShownName(model.Player.Name));
        var box = MessageBoxQueue.Create(0x11, text, null, tag);
        box.ItemUid = item.Uid;
        box.SetItemEntry(item, new ItemTooltip(model, 0).Name(item), 1, 0, -1, -1, 1, model.Tables.Items.TextColor);
        box.SetButtonLabelIds(0x477, 0x478, 0);
        return box;
    }

    void ShowCommonBox(string key) => ShowBox(MessageBoxQueue.Create(0, Model()?.Tables.Common(key) ?? "", null, ""));
    void ShowCommonBox(int id) => ShowBox(MessageBoxQueue.Create(0, Model()?.Tables.Common(id) ?? "", null, ""));
}
