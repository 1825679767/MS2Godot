using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The merat market preview's equip icons: m_spEquipIcons, one UIEquipIconContainer per slot kind (SlotKindOf @0x1412f8ea0: 0 the
/// player's avatar, 1 the other gender's body, 2 the cube, 3 the ridee, 4 the pet, 5 a score, 6 an item of type 0x16), each icon
/// with the product it was previewed from. "Buy all" (OnClickBuyEquipAll @0x141300470, uimeratmarketdialog.cpp:3898) bills the
/// icons of the shown avatar's container only, so an icon has to go when its item leaves the avatar:
/// <list type="bullet">
/// <item>ShowEquipIcons (@0x1412f7800, :2487): a set (icon 0x7a) goes when another product is previewed in its container; the
/// containers of the cube, the ridee and the pet hold one icon.</item>
/// <item>An equip on a slot a box dressed (FUN_1418bd350, :1931-1937) takes the whole box off; a new box (:1975-2022) the box before
/// it and the icons of the slots it dresses (FUN_1418bd510).</item>
/// <item>UIEquipIconContainer::EquipItem (@0x140e2a090, uiequipiconcontainer.cpp:46): one icon per slot; of the pairs 8 / 9 (suit,
/// pants) and 4 / 5 (the hands) the other icon goes when its item is no longer worn.</item>
/// </list>
/// The client leaves an icon in the container of another kind although the same avatar no longer wears its item (a box shown for
/// its score, then "unequip all"); here it goes too, so nothing is billed that is not on the avatar.
/// The movie's icons follow them (<c>MeratMarketDialogController.IconClips.cs</c>).
/// </summary>
public sealed partial class MeratMarketDialogController
{
    // FUN_140ec1950 (@0x140ec1950, uimeratmarketcommon.cpp:1260) and the preview paths' AddPreviewSlot events
    const int IconBox = 0x79, IconSet = 0x7a, IconScore = 0x7c;

    /// <summary>One icon (ASEquipIcon with its ASMeratMarketEquipData): the item, its product, the seller it was found under.</summary>
    public sealed class PreviewIcon
    {
        public Item Item { get; init; }
        public MeratProduct Product { get; init; }
        public long SellerId { get; init; }
        /// <summary>What the icon's product put on the avatar: the item, or the pieces of a set or box.</summary>
        internal List<Item> Pieces { get; init; } = new();
        /// <summary>The movie's icon that shows it; null without the movie's container.</summary>
        internal IconClip Clip;
        /// <summary>That icon's display object.</summary>
        public object ShownClip => Clip?.Clip;

        public void Deconstruct(out Item item, out MeratProduct product, out long sellerId) =>
            (item, product, sellerId) = (Item, Product, SellerId);
    }

    static readonly IReadOnlyDictionary<int, PreviewIcon> noIcons = new Dictionary<int, PreviewIcon>();
    readonly SortedDictionary<int, PreviewIcon>[] previewIcons = NewIcons();
    /// <summary>m_70 of each container: the hand the last dual-wield item went to.</summary>
    readonly int[] lastHand = new int[7];
    /// <summary>The icon of the shown item (m_spItem).</summary>
    PreviewIcon shownIcon;

    static SortedDictionary<int, PreviewIcon>[] NewIcons()
    {
        var all = new SortedDictionary<int, PreviewIcon>[7];
        for (int i = 0; i < all.Length; i++) all[i] = new();
        return all;
    }

    /// <summary>GetEquipIcon(kind): the container, null for a kind that has none (7).</summary>
    SortedDictionary<int, PreviewIcon> IconsOf(int kind) => kind >= 0 && kind < previewIcons.Length ? previewIcons[kind] : null;

    /// <summary>The slot kind of the shown avatar and item (SlotKindOf(FindPreview(m_spAvatar), m_spItemData)).</summary>
    int ShownIconKind => SlotKindOf(ModelIndex, previewItemData);

    /// <summary>The icons of the shown avatar's container, by slot (an equip's slot, else its class 0x79..0x80).</summary>
    public IReadOnlyDictionary<int, PreviewIcon> PreviewEquip => IconsOf(ShownIconKind) ?? noIcons;

    /// <summary>The PC avatar whose items a container's icons show; null for the cube, the ridee and the pet.</summary>
    ShopAvatarPreview PcOfKind(int kind) => kind switch { 0 or 5 or 6 => AvatarPreview, 1 => MyAvatarPreview, _ => null };

    void ClearAllIcons()
    {
        for (int kind = 0; kind < previewIcons.Length; kind++) ForgetIcons(kind);
        Array.Clear(lastHand);
        shownIcon = null;
    }

    /// <summary>The icons of one container go, and what they put on the avatar.</summary>
    void ClearIcons(int kind)
    {
        if (IconsOf(kind) is not { Count: > 0 } icons) return;
        foreach (var icon in icons.Values) Undress(kind, icon);
        ForgetIcons(kind);
    }

    /// <summary>The icons of every container the avatar <paramref name="index"/> dresses go, after its own items were put back or
    /// all were taken off.</summary>
    void DropIconsOf(int index)
    {
        if (index == 0) { ForgetIcons(0); ForgetIcons(5); ForgetIcons(6); }
        else ForgetIcons(SlotKindOf(index, null));
    }

    void RemoveIcon(int kind, int slot)
    {
        if (IconsOf(kind) is not { } icons || !icons.Remove(slot, out var icon)) return;
        Undress(kind, icon);
        HideClip(kind, icon);
    }

    void Undress(int kind, PreviewIcon icon)
    {
        if (PcOfKind(kind) is not { } pc) return;
        foreach (var piece in icon.Pieces)
            if (Contains(pc, piece)) pc.Unequip(piece.Uid);
    }

    /// <summary>ShowEquipIcons for a product that is no set: the container's set goes; the cube, ridee and pet containers empty.</summary>
    void MakeRoomFor(int kind)
    {
        if (kind is 2 or 3 or 4) ClearIcons(kind);
        else RemoveIcon(kind, IconSet);
    }

    /// <summary>PreviewBoxProduct's clearing (:1975-2022): the container's set or single icon, and the box before.</summary>
    void MakeRoomForBox(int kind)
    {
        MakeRoomFor(kind);
        RemoveIcon(kind, IconBox);
    }

    /// <summary>
    /// The icons whose items <paramref name="item"/> on <paramref name="slot"/> takes off the avatar go: a box or set with a piece
    /// there, the icon of the other slot of a pair both cover. The icon of the slot itself stays when it is of the same item (the
    /// avatar keeps it on), or when it is the icon (<paramref name="keepKind"/>, <paramref name="keepKey"/>) the item takes over (UIEquipIconContainer::
    /// EquipItem's ChangeEquipIcon), and else goes with its item.
    /// </summary>
    void RemoveCovered(ShopAvatarPreview pc, Item item, int slot, int keepKind, int keepKey)
    {
        var covers = new HashSet<int>(pc.CoveredSlots(item)) { slot };
        for (int kind = 0; kind < previewIcons.Length; kind++)
        {
            if (!ReferenceEquals(PcOfKind(kind), pc)) continue;
            List<int> gone = null;
            foreach (var (key, icon) in previewIcons[kind])
                foreach (var piece in icon.Pieces)
                {
                    if (!Contains(pc, piece)) continue;
                    bool same = piece.Slot == slot;
                    if (same && key is not (IconBox or IconSet) && piece.ItemId == item.ItemId) continue;
                    if (same && kind == keepKind && key == keepKey) continue;
                    if (!same && !(IsPair(piece.Slot, slot) && pc.CoveredSlots(piece).Any(covers.Contains))) continue;
                    (gone ??= new()).Add(key);
                    break;
                }
            if (gone != null)
                foreach (int key in gone) RemoveIcon(kind, key);
        }
    }

    static bool IsPair(int a, int b) => (a, b) is (8, 9) or (9, 8) or (4, 5) or (5, 4);

    /// <summary>
    /// AddPreviewSlot's EquipItem: the icon of <paramref name="slot"/> is new or replaced. What the replaced one had put on goes
    /// unless the new one shows it.
    /// </summary>
    void SetIcon(int kind, int slot, Item item, MeratProduct product, long sellerId, List<Item> pieces)
    {
        if (IconsOf(kind) is not { } icons) return;
        var icon = new PreviewIcon { Item = item, Product = product, SellerId = sellerId, Pieces = pieces };
        if (icons.TryGetValue(slot, out var old) && PcOfKind(kind) is { } pc)
            foreach (var piece in old.Pieces)
                if (!pieces.Contains(piece) && Contains(pc, piece)) pc.Unequip(piece.Uid);
        icons[slot] = icon;
        ShowClip(kind, slot, icon, old?.Clip);
        if (slot is 4 or 5 && item?.Data?.EquipSubtype is 0x1f or 0x22) lastHand[kind] = slot;
        shownIcon = icon;
    }

    /// <summary>An item put on <paramref name="pc"/> on its slot (<paramref name="hand"/> for a dual-wield item, 0 for its own) after
    /// the icons it covers went; the worn item, or the one of the same id already on. An item with an icon of its own gives the icon's
    /// container and its key (0: the item's slot).</summary>
    Item PutOn(ShopAvatarPreview pc, Item item, int hand = 0, int iconKind = -1, int iconKey = 0)
    {
        item.Slot = hand != 0 ? hand : pc.IsItemWorn(item) ? WornOrSelf(pc, item).Slot : pc.SlotOf(item.Data);
        RemoveCovered(pc, item, item.Slot, iconKind, iconKey != 0 ? iconKey : item.Slot);
        return pc.TryOnItem(item, hand, out var worn) ? worn ?? item : WornOrSelf(pc, item);
    }

    /// <summary>
    /// OnClickBuyEquipAll (@0x141300470, uimeratmarketdialog.cpp:3898-3985): the icons of the shown avatar's container; none, no
    /// bill. A limited set (type 3) opens its own bill (ShowBuyBill @0x1413061b0, :4691: type 3, source 1), or the refusal box when
    /// it sells for either merat (currency 3); a home product with coupon flag 1 that does is refused too. Outside the CN region a
    /// score container bills one product only, one the player can pay (CheckProduct). Then one bill of every icon with a product,
    /// type 6 left out; the products are checked when the bill is bought, not here.
    /// The client takes the first icon of a hash map; here it is the one of the lowest slot.
    /// </summary>
    void OnClickBuyEquipAll()
    {
        int kind = ShownIconKind;
        if (IconsOf(kind) is not { Count: > 0 } icons) return;
        var first = icons.Values.First();
        if (first.Product is { Kind: 0, Premium: { } m } p)
        {
            if (m.Type == 3)
            {
                if (m.Currency == 3) RefuseBuyAll("s_meratmarket_error_buy_equipall_limited");
                else OpenBuyBill(new[] { (p, first.SellerId, MeratProductRules.BillCurrency(p)) }, 3, 1);
                return;
            }
            if (m.Currency == 3 && (m.CouponFlags & 1) != 0)
            {
                RefuseBuyAll("s_meratmarket_error_buy_equipall_home");
                return;
            }
        }
        if (Region() != 3 && kind == 5)
        {
            if (icons.Count > 1 || first.Product is not { } score) return;
            long price = score.Kind == 1 ? score.Ugc?.Price ?? 0 : SalePrice(score.Premium);
            if (!CanAfford(MeratProductRules.PayTypeOfCurrency(MeratProductRules.BillCurrency(score)), price, IsMusic(score))) return;
        }
        var items = new List<(MeratProduct, long, int)>();
        foreach (var icon in icons.Values)
        {
            if (icon.Product == null || icon.Product is { Kind: 0, Premium.Type: 6 }) continue;
            items.Add((icon.Product, icon.SellerId, MeratProductRules.BillCurrency(icon.Product)));
        }
        if (items.Count == 0) return;
        OpenBuyBill(items, 1, 3, validate: false);
    }

    void RefuseBuyAll(string key) => ShowData(MessageBoxQueue.Create(0, CommonKey(key), null, ""));
}
