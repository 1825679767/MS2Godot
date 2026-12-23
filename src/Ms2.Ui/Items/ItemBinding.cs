using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>The item binding checks the store withdraw and the fitting doll demolish prelude share.</summary>
public static class ItemBinding
{
    /// <summary>
    /// FUN_1406344b0 (@0x1406344b0, itemsocketsystemutil.cpp): true when the character may use the item. The transfer binding
    /// first (kind 1): the item is bound when its transfer block carries a binding id or its data's transfer type binds
    /// (FUN_14053d7c0, <see cref="ItemTradeRules.Binds"/>), and refused when the binding names another character (FUN_140635980). Then the socket
    /// (kind 2): refused when a gem is bound to another character (AllGemsUsableByCharacter, GetGemBindOwner gives the first).
    /// The refusal gives the kind, the owner and the owner's name.
    /// </summary>
    public static bool UsableBy(EquipItem rec, ItemData data, long characterId, out int kind, out long ownerId, out string ownerName)
    {
        kind = 0; ownerId = 0; ownerName = "";
        if (rec == null) { kind = 1; return false; }
        bool bound = (rec.Transfer.HasBinding && rec.Transfer.BindingId > 0) || (data != null && ItemTradeRules.Binds(data));
        if (bound && rec.Transfer.HasBinding && rec.Transfer.BindingId > 0 && rec.Transfer.BindingId != characterId)
        {
            kind = 1; ownerId = rec.Transfer.BindingId; ownerName = rec.Transfer.BindingName ?? "";
            return false;
        }
        if (rec.Socket?.Gems is { } gems)
            for (int i = 0; i < gems.Count; i++)
            {
                var g = gems[i];
                if (g != null && g.GemId != 0 && g.HasBind && g.BindCharacterId > 0 && g.BindCharacterId != characterId)
                {
                    kind = 2; ownerId = g.BindCharacterId; ownerName = g.BindName ?? "";
                    return false;
                }
            }
        return true;
    }

    /// <summary>CItemSocket::HasAnyGem: a slot holds a gem (id not 0).</summary>
    public static bool HasAnyGem(EquipItem rec) => rec?.Socket?.Gems is { } gems && gems.Exists(static g => g != null && g.GemId != 0);

    /// <summary>
    /// Unk_Inventory::FUN_140a66200 (@0x140a66200, inventory.cpp:1661-1690): whether the own player may use the item, with
    /// the reason when not (it starts at 1). No player or a dead one: refused. <see cref="UsableBy"/> passing: usable. Then the
    /// account-wide skin rule (GetGameRule()->FUN_140a6a0d0() and the item's skin type): with a gem in it reason 2, else usable.
    /// Otherwise an owner on the account's character list (DAT_143ab2a30) gives reason 3 for a transfer binding and 2 for a gem,
    /// an owner elsewhere 4 and 5. The client's no-transfer-block refusal has no case here: every parsed item carries one.
    /// </summary>
    public static bool UsableByOwnPlayer(EquipItem rec, ItemData data, bool hasPlayer, bool dead, long self, bool skinShare,
        Func<long, bool> accountHasCharacter, out int reason)
    {
        reason = 1;
        if (!hasPlayer || dead || rec == null) return false;
        if (UsableBy(rec, data, self, out int kind, out long owner, out _)) return true;
        bool allowed = skinShare && data != null && data.HasSkinType;
        bool enchanted = HasAnyGem(rec);
        if (allowed && enchanted) { reason = 2; return false; }
        if (allowed) return true;
        if (owner > 0)
        {
            if (accountHasCharacter(owner))
            {
                if (kind == 1) reason = 3;
                else if (kind == 2) reason = 2;
            }
            else
            {
                if (kind == 1) reason = 4;
                else if (kind == 2) reason = 5;
            }
        }
        return false;
    }
}
