using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

public sealed partial class RemoteLayer
{
    /// <summary>
    /// A player's transparency gem (CGemTransparency, itemgem.cpp:300-346) hides these slots: the look leaves them out
    /// (<see cref="LookOf"/>) and the model is dressed again. False when the player is not here.
    /// </summary>
    public bool SetGemTransparency(int objectId, IReadOnlyCollection<EquipSlot> slots)
    {
        CatchUp(objectId, npc: false);
        if (!users.TryGetValue(objectId, out var r)) return false;
        r.GemHidden = slots.Count == 0 ? null : new HashSet<EquipSlot>(slots);
        Redress(r);
        return true;
    }

    /// <summary>The name tag gem's skin on another player (<see cref="LiveNameTags.SetSkin"/>); false when the player is not here.</summary>
    public bool SetNameTagSkin(int objectId, string skin)
    {
        CatchUp(objectId, npc: false);
        return users.TryGetValue(objectId, out var r) && tags.SetSkin(r.Root, skin);
    }
}
