using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The gacha shop's own ItemPreview (UIShopDialog's m_spPreview, <c>new ItemPreview(pMyPC, this, 1)</c>, uishopdialog.cpp:888): the
/// client's ItemPreview in mode 1, a list of items worn on a copy of the player's own avatar (itempreview.cpp). The class holds the
/// item list m_items and answers what the copy wears: the player's own equipment, with the slots the preview items cover taken off
/// (UIAvatarPC::UnequipSlot, uiavatarbase.cpp) and the preview items on top (UIAvatarPC::EquipItem). The avatar's render target is the
/// host's (AvatarView); <see cref="Changed"/> tells it to dress again.
/// <list type="bullet">
/// <item><see cref="InitWithItems"/> (@0x140d3c3c0, :80): the list again from the main items, each through FUN_141b48950 (not expired, not
/// DoNotPreview), CreatePreviewItem, IsGenderAllowed and a generated uid.</item>
/// <item><see cref="TryOnItem"/> (@0x140d3f400): an item whose id is already worn (IsItemWorn @0x140d3fda0) is refused; else
/// ApplyItemToAvatar and AddWornItem (@0x140d3fea0: the item of the same slot is replaced).</item>
/// <item><see cref="ResetAvatarOutfit"/> (@0x140d3f9a0, Unequip All): the list is cleared and the slots the preview items covered stay bare
/// (UIAvatarPC::ClearPreview takes off only what was not the player's own, uiavatarbase.cpp:1214, customize.cpp:1315);
/// <see cref="ShowMyEquip"/> (@0x140d3fa30): the list is cleared and the player's own equipment is put back (RestoreAll, customize.cpp:1753).
/// Both reset the camera (ResetCamera @0x140d3e130).</item>
/// <item><see cref="Unequip"/> (@0x140d3fac0): an equipment item is taken off the avatar and the list (the player's own item of the slot
/// shows again); any other kind rebuilds from the list (InitWithItems).</item>
/// </list>
/// <para>ApplyItemToAvatar's glide, emotion, instrument and ride branches (FUN_1418bced0, FUN_1418bce80, FUN_1418bcfc0, FUN_1418bd050)
/// are <see cref="ActionItem"/>, which the host plays on the avatar. InitWithItem's cube and pet avatars (itempreview.cpp:141-146) are
/// unreachable in the shop: PreviewGachaItem calls InitWithItem only for the kinds FUN_141b487f0 refuses an action list
/// (uishopdialog.cpp:3464-3470: the action items and gems of type 5, 8 or 6), all of them FUN_140d3de80 kinds that get the PC avatar;
/// a cube or pet product goes through TryOnItem onto the PC avatar's equipment branch, which has no model group to show, as in the
/// client.</para>
/// <para>STILL-OPEN: ApplyItemToAvatar's gem and package branches (FUN_1418bc110, FUN_1418bb2a0 + ApplyToPCAvatar) are not ported: such
/// an item stays in the list and has its icon, the avatar shows nothing for it. CreatePreviewItem's ItemChangeBeauty package and the
/// gem's CreateGem are not ported (no preview item is made). The exact UIAvatarPC::ApplyItem result when a preview item is taken off (FUN_1418bc380)
/// is taken as the own item showing again. ItemPreview::SetupCameraForItem (itempreview.cpp:364-447) is ported as
/// <see cref="Hud.ItemPreviewCamera"/> (the shop turns its avatar by it, the action items' steps done have no avatar here). Unequip of an item the preview rebuilt through
/// InitWithItems (new uids, FUN_140d3fac0 :752-790) and of a non-equipment kind (the avatar rebuilt) keep the uids here. The hand slot of a dual-wield item (UIEquipIconContainer::GetHandSlot, :133) follows the icons
/// the list would hold.</para>
/// </summary>
public sealed class ShopAvatarPreview
{
    readonly ItemModelTable models;
    readonly List<Item> items = new();
    /// <summary>The slots Unequip All took the preview items' coverage off and left bare until Show My Equip or a new avatar
    /// (the own items UIAvatarPC::UnequipSlot took off stay off, uiavatarbase.cpp:1198).</summary>
    readonly HashSet<int> stripped = new();
    long nextUid = 1L << 40;
    /// <summary>m_spData: the data of the item InitWithItem or TryOnItem was last given (InitWithItems leaves it).</summary>
    ItemData data;
    /// <summary>m_spPreview: the last preview item InitWithItem, TryOnItem or InitWithItems made (null when InitWithItem or
    /// TryOnItem could make none).</summary>
    Item preview;

    /// <summary>The player's gender (the PC the avatar is a copy of).</summary>
    public Func<int> Gender = () => 1;
    /// <summary>The server time (CItem::IsExpired in FUN_141b48950).</summary>
    public Func<long> Now = () => 0;

    public ShopAvatarPreview(ItemModelTable models) { this.models = models; }

    /// <summary>m_items: the items on the avatar, in the order they were put on.</summary>
    public IReadOnlyList<Item> Items => items;

    /// <summary>
    /// The list's last item ApplyItemToAvatar plays an action for (<see cref="Hud.ItemPreviewAction.IsAction"/>: glide, emotion,
    /// instrument, ride), or null. InitWithItem makes a new PC avatar and applies its one item (itempreview.cpp:116-155); the shop's
    /// avatar load runs ApplyItemToAvatar per list item (FUN_140d3d0d0, itempreview.cpp:310-352, from vfunc_25 @0x141af8070), so the
    /// last action applied is the one the avatar shows. Show My Equip and Unequip All clear the list and ReapplyPose
    /// (@0x140d3fa30, @0x140d3f9a0): no action.
    /// </summary>
    public Item ActionItem
    {
        get
        {
            for (int i = items.Count - 1; i >= 0; i--)
                if (Hud.ItemPreviewAction.IsAction(items[i].Data)) return items[i];
            return null;
        }
    }

    /// <summary>
    /// ItemPreview::GetPreviewData (@0x140d3ce10, itempreview.cpp:258): m_spData, else m_spPreview's data. The shop's avatar-ready
    /// call (UIShopDialog::vfunc_o178_1 @0x141af7e10) gives the movie showActionList from it. InitWithItems sets neither m_spData nor
    /// clears it (itempreview.cpp:158-180), so after a ride was previewed a new avatar of the main items still hides the pose list,
    /// as in the client.
    /// </summary>
    public ItemData PreviewData => data ?? preview?.Data;

    /// <summary>The slots left bare by Unequip All.</summary>
    public IReadOnlyCollection<int> BareSlots => stripped;

    /// <summary>Raised when what the avatar wears changed.</summary>
    public event Action Changed;

    /// <summary>ItemPreview::ResetCamera (@0x140d3e130) ran: the view's angle and zoom go back to their start.</summary>
    public event Action CameraReset;

    /// <summary>
    /// ItemPreview::InitWithItems (@0x140d3c3c0): the list again from <paramref name="source"/>. The player's avatar is made new, so the
    /// list starts empty; an item that fails FUN_141b48950 (expired, DoNotPreview), CreatePreviewItem or IsGenderAllowed is left out.
    /// </summary>
    public void InitWithItems(IReadOnlyList<Item> source)
    {
        items.Clear();
        stripped.Clear();                    // CreatePcAvatar: the copy of the player starts again
        if (source != null)
            foreach (var item in source)
            {
                if (item?.Data == null || !IsPreviewable(item)) continue;
                var shown = CreatePreviewItem(item);
                if (shown == null || !shown.Data.IsGenderAllowed(Gender())) continue;
                shown.Uid = nextUid++;
                items.Add(shown);
                preview = shown;
            }
        Changed?.Invoke();
    }

    /// <summary>FUN_141b48950 (uiugcitemeditdialog.cpp:2337): not expired and DoNotPreview == 0 (:2325).</summary>
    public bool IsPreviewable(Item item) =>
        item?.Data != null && item.Data.DoNotPreview == 0 && !(item.ExpiryTime > 0 && item.ExpiryTime <= Now());

    /// <summary>
    /// ItemPreview::CreatePreviewItem (@0x140d3c640): a copy of the item (CItem::Clone) with its slot (CItem::FUN_140523c40: 5 for a
    /// dual-wield item, else the model's first group type). The ItemChangeBeauty package and the gem's CreateGem are not ported: null.
    /// </summary>
    public Item CreatePreviewItem(Item item)
    {
        if (item?.Data == null || item.Data.FunctionName == "ItemChangeBeauty" || item.Data.IsGemItem) return null;
        var copy = item.Clone();
        copy.Slot = SlotOf(item.Data);
        return copy;
    }

    /// <summary>The slot CItem::FUN_140523c40 sets (item.cpp:2783): 5 for FUN_14053d510 (dual-wield OH, equip subtype 0x1f / 0x22),
    /// else FUN_140527a20, the model's first group type (0 without a model).</summary>
    public int SlotOf(ItemData d)
    {
        if (d.EquipSubtype is 0x1f or 0x22) return 5;
        int type = models.ForItem(d)?.FirstSlotType ?? 0;
        return type == 0x13 ? 5 : type;      // ApplyItemToAvatar sets slot 5 for an OH group (itempreview.cpp:595-653) before AddWornItem
    }

    /// <summary>The kinds ApplyItemToAvatar's last branch dresses: the ones with no special path (STILL-OPEN above) and a model. The
    /// emotion and instrument kinds through the data-set aware tests (a GMS2 emotion item is type 2 with an empty slot model).</summary>
    public bool IsDressed(ItemData d) =>
        d != null && !d.IsEmotionItem && !Hud.ItemPreviewCamera.IsInstrumentItem(d) && d.Type != 0x19
        && !d.IsSkillItem && !d.IsRideItem && !d.IsGemItem
        && models.ForItem(d) is { SlotTypes.Count: > 0 };

    /// <summary>ItemPreview::IsItemWorn (@0x140d3fda0): an item of this id is in the list.</summary>
    public bool IsItemWorn(Item item)
    {
        if (item?.Data == null) return false;
        foreach (var worn in items)
            if (worn.ItemId == item.ItemId) return true;
        return false;
    }

    /// <summary>
    /// ItemPreview::TryOnItem (@0x140d3f400): false for an item already worn (same id) or one no preview item can be made of; else the
    /// item is put on and the list replaces the item of its slot (AddWornItem).
    /// </summary>
    public bool TryOnItem(Item item) => TryOnItem(item, out _);

    /// <summary>
    /// TryOnItem with the item the icon is made of (<paramref name="shown"/>): the preview copy, or the product itself when no preview
    /// item can be made of it: the client returns true after the IsItemWorn check then (itempreview.cpp:685-720) and
    /// PreviewGachaItem adds the product's icon with nothing on the avatar.
    /// </summary>
    public bool TryOnItem(Item item, out Item shown)
    {
        shown = null;
        if (item?.Data == null || IsItemWorn(item)) return false;
        data = item.Data;
        preview = CreatePreviewItem(item);
        if (preview == null) { shown = item; return true; }
        preview.Uid = nextUid++;
        AddWornItem(preview);
        shown = preview;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// ItemPreview::InitWithItem (@0x140d3bc90) for an item the PC avatar shows: the list is that one item (mode 0 and the shop's mode 1
    /// alike; the shop never reaches the cube and pet avatars, see above).
    /// </summary>
    public bool InitWithItem(Item item)
    {
        items.Clear();
        stripped.Clear();
        if (item?.Data != null) data = item.Data;
        preview = CreatePreviewItem(item);
        if (preview != null) { preview.Uid = nextUid++; AddWornItem(preview); }
        Changed?.Invoke();
        return preview != null;
    }

    /// <summary>ItemPreview::AddWornItem (@0x140d3fea0): the item of the same slot (FUN_140526c30) leaves the list, then the item is added.</summary>
    void AddWornItem(Item item)
    {
        int at = items.FindIndex(i => i.Slot == item.Slot);
        if (at >= 0) items.RemoveAt(at);
        items.Add(item);
    }

    /// <summary>ItemPreview::ResetAvatarOutfit (@0x140d3f9a0, onClickUnequipAll): ClearPreview, the pose again, ResetCamera, m_items cleared.
    /// ClearPreview takes off the preview items only (Equipment::ClearPreview, customize.cpp:1315): the player's own items the preview items
    /// had covered stay off, so those slots are bare until <see cref="ShowMyEquip"/>.</summary>
    public void ResetAvatarOutfit()
    {
        foreach (var item in items)
            foreach (int s in CoveredSlots(item)) stripped.Add(s);
        items.Clear();
        CameraReset?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>ItemPreview::FUN_140d3fa30 (@0x140d3fa30, onClickShowMyEquip): RestoreAll (the player's own items on again), the pose again,
    /// the camera reset, m_items cleared.</summary>
    public void ShowMyEquip()
    {
        items.Clear();
        stripped.Clear();
        CameraReset?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// ItemPreview::FUN_140d3fac0 (@0x140d3fac0, UIShopDialog::Unequip, uishopdialog.cpp:3507): the item of this uid leaves the list and
    /// the avatar (FUN_1418bc380); false when none has it. For a kind that is not an equipment item (FUN_14053cbc0, type 1) the client
    /// rebuilds the avatar from the list without it (InitWithItems: a new avatar, <paramref name="newAvatar"/>), which here is the same
    /// list without it, the copy of the player started again and m_spPreview its last item.
    /// </summary>
    public bool Unequip(long uid, out bool newAvatar)
    {
        newAvatar = false;
        int at = items.FindIndex(i => i.Uid == uid);
        if (at < 0) return false;
        newAvatar = !items[at].Data.IsEquip;
        items.RemoveAt(at);
        if (newAvatar)
        {
            stripped.Clear();
            if (items.Count > 0) preview = items[^1];
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary><see cref="Unequip(long, out bool)"/> without the rebuild flag.</summary>
    public bool Unequip(long uid) => Unequip(uid, out _);

    /// <summary>
    /// UIEquipIconContainer::GetHandSlot (@0x140e2a7e0, uiequipiconcontainer.cpp:133) for the icons of slots 4 and 5 taken or free:
    /// 0 for an item that is not dual-wield (FUN_14053d510); 5 with both free; 4 when only 4 is free; 5 when only 5 is free; with both
    /// taken the one the container did not use last (<paramref name="lastHand"/>, m_70).
    /// </summary>
    public static int HandSlot(ItemData d, bool slot4Taken, bool slot5Taken, int lastHand)
    {
        if (d == null || d.EquipSubtype is not (0x1f or 0x22)) return 0;
        if (!slot4Taken && !slot5Taken) return 5;
        if (!slot4Taken) return 4;
        if (!slot5Taken) return 5;
        return lastHand == 4 ? 5 : 4;
    }

    /// <summary>
    /// The slots the item takes off the avatar's own equipment (UnequipSlot per model group, ApplyItemToAvatar :624-638): each group's
    /// type, an OH group (0x13) as slot 5. Empty for an item that is not dressed.
    /// </summary>
    public IEnumerable<int> CoveredSlots(Item item)
    {
        if (!IsDressed(item.Data)) yield break;
        foreach (int t in models.ForItem(item.Data).SlotTypes) yield return t == 0x13 ? 5 : t;
    }

    /// <summary>
    /// What the avatar wears: <paramref name="own"/> without the items of the slots the preview items cover and the slots Unequip All left
    /// bare (<see cref="BareSlots"/>), then the preview items in
    /// the order they were put on, each as an equip record of its slot, uid and rarity with the colour <paramref name="colour"/> gives.
    /// </summary>
    public List<EquipItem> Dress(IReadOnlyList<EquipItem> own, Func<Item, EquipColor> colour)
    {
        var covered = new HashSet<int>(stripped);
        foreach (var item in items)
            foreach (int s in CoveredSlots(item)) covered.Add(s);
        var worn = new List<EquipItem>(own?.Count ?? 0);
        if (own != null)
            foreach (var e in own)
                if (!covered.Contains((int)e.Slot)) worn.Add(e);
        foreach (var item in items)
            if (IsDressed(item.Data))
                worn.Add(new EquipItem { Id = item.ItemId, Uid = item.Uid, Slot = (EquipSlot)item.Slot, Rarity = item.Rarity, Color = colour?.Invoke(item) ?? default });
        return worn;
    }
}
