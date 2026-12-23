using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The movie's side of the preview's equip icons: m_charView.getContainer(kind) is the clip of the kind's UIEquipIconContainer
/// (InitAvatars, uimeratmarketdialog.cpp:2658-2669). It gets equipItem for a new icon, changeEquipItem for another item in the same
/// slot, unEquipItem and unEquipAll (uiequipiconcontainer.cpp:149, :170, :188, :108). The icon's own button sends OnUnEquip.
/// </summary>
public sealed partial class MeratMarketDialogController
{
    /// <summary>ASEquipIcon's movie clip and the icon it shows now.</summary>
    internal sealed class IconClip
    {
        public object Clip;
        public PreviewIcon Icon;
        public bool OpensProduct;
    }

    object IconContainer(int kind)
    {
        if (Host?.Entity == null || Host.Child("m_charView") is not { } view || Rt.IsNullish(view) || !Host.Has(view, "getContainer")) return null;
        var clip = Host.Invoke(view, "getContainer", kind);
        return Rt.IsNullish(clip) ? null : clip;
    }

    /// <summary>
    /// AddPreviewSlot (@0x1412efee0, uimeratmarketdialog.cpp:1698-1740): UIEquipIconContainer::EquipItem (@0x140e2a090), then the icon's
    /// tooltip (OnEquipIconTooltip @0x141306950, :4791: the product's) and, for an item the avatar plays (FUN_141b48710), the click on its slot (OnClickPreviewSlot
    /// @0x141306b20, :4807), which opens the product again.
    /// </summary>
    void ShowClip(int kind, int slot, PreviewIcon icon, IconClip before)
    {
        if (IconContainer(kind) is not { } container || IconData(icon) is not { } data) return;
        var clip = before;
        if (clip != null) Host.Invoke(container, "changeEquipItem", clip.Clip, slot.ToString(CultureInfo.InvariantCulture), data);
        else
        {
            var made = Host.Invoke(container, "equipItem", slot, data);
            if (Rt.IsNullish(made)) return;
            clip = new IconClip { Clip = made };
        }
        clip.Icon = icon;
        icon.Clip = clip;
        if (before == null)
        {
            Func<object[], object> tooltip = _ => MeratProductTooltip.Of(Model, clip.Icon.Product, Host?.Player?.Translate, plain: Tab == 4);
            Host.Invoke(clip.Clip, "setGetTooltipFunction", tooltip);
            Host.RegisterTooltip(clip.Clip);
        }
        if (clip.OpensProduct || !(icon.Pieces.Exists(p => ItemPackagePreview.IsActionItem(p.Data)) || ItemPackagePreview.IsActionItem(icon.Item?.Data))) return;
        if (Host.Get(clip.Clip, "m_slot") is not { } slotClip || Rt.IsNullish(slotClip)) return;
        clip.OpensProduct = true;
        Func<object[], object> click = _ => { PreviewProduct(clip.Icon.Product); return null; };
        Host.Invoke(slotClip, "addEventListener", "click", click, false, 0, false);
    }

    /// <summary>FUN_140ec20d0 (@0x140ec20d0, uimeratmarketcommon.cpp:1326): a limited set's grade and picture, else the slot of the
    /// product's item (FUN_1409c3860 with flags 0xd01); then the item id and the product's key.</summary>
    object IconData(PreviewIcon icon)
    {
        if (icon.Product is not { } p) return null;
        var slot = new List<(string, object)>();
        if (p is { Kind: 0, Premium: { Type: 3 } set })
        {
            slot.Add(("itemGrade", (int)set.Grade));
            slot.Add(("iconPath", set.Icon));
        }
        else ItemSlot.Build(slot, MeratProductTooltip.CreateItem(Model, p) ?? icon.Item, Model.HasLocalPlayer, ItemPreviewController.EquipSlotFlags, Model);
        int id = p.Kind == 0 ? p.Premium?.ItemId ?? 0 : p.Ugc?.ItemId ?? 0;
        slot.Add(("itemID", id.ToString(CultureInfo.InvariantCulture)));
        slot.Add(("productOID", MeratMarketRows.Key(p.Key)));
        return Host.Obj(slot.ToArray());
    }

    /// <summary>UIEquipIconContainer::UnEquipItem (@0x140e2b140).</summary>
    void HideClip(int kind, PreviewIcon icon)
    {
        if (icon.Clip is { } clip && IconContainer(kind) is { } container) Host.Invoke(container, "unEquipItem", clip.Clip);
        icon.Clip = null;
    }

    /// <summary>UIEquipIconContainer::UnEquipAll (@0x140e2a670): the container's icons go, here and in the movie.</summary>
    void ForgetIcons(int kind)
    {
        if (IconsOf(kind) is not { Count: > 0 } icons) return;
        icons.Clear();
        if (IconContainer(kind) is { } container) Host.Invoke(container, "unEquipAll");
    }
}
