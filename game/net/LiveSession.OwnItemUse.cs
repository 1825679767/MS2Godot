using System;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    PcItemUse.Pc ownItemUsePc;
    Func<EquipItem, bool> canUseOwnItem;

    /// <summary>The own player's PC::CanUseItem inputs (MyPC, pc.cpp:4683-4707): the PC bang grade, the premium time, the wedding
    /// manager, the character id and layer-2 outfit activity (CEquipment::IsLayerActive), read again on each call into one kept object (0 B). The inventory's item requirements
    /// (invenslot.cpp:2090-2120), bag counts and <see cref="CanUseOwnItem"/> read it.</summary>
    public PcItemUse.Pc OwnItemUsePc()
    {
        var pc = ownItemUsePc ??= new PcItemUse.Pc { ServerTime = () => ServerTime };
        pc.PcBangGrade = Me.User?.PcBangGrade ?? 0;
        pc.PremiumTime = Me.PremiumTime;
        pc.Manager = Wedding;
        pc.CharacterId = CharacterId;
        pc.LayerActive = WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, ServerTime);
        return pc;
    }

    /// <summary>PC::CanUseItem (pc.cpp:4683, <see cref="PcItemUse.CanUseItem"/>) for the own player: what the quick slots' use,
    /// count and weapon reads call (MyPC::CanUseItem). Made once; 0 B per call.</summary>
    public Func<EquipItem, bool> CanUseOwnItem => canUseOwnItem ??= item => item != null && PcItemUse.CanUseItem(item, ItemDataOf(item.Id), OwnItemUsePc());
}
