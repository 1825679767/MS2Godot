namespace Ms2.Ui.Items;

/// <summary>The parts of the item tooltip whose rule the GMS2 client has changed: the bind line, the socket transfer flag and
/// the worn item's trade line. A KMS item (<see cref="ItemData.Gms2"/> null) keeps the KMS client's.</summary>
public sealed partial class ItemTooltip
{
    /// <summary>
    /// The bind line of an item that is not bound yet, by its transfer type. KMS (FUN_1409e6120, astooltip.cpp:5398): 2 on pickup, 3 and
    /// 4 by what the item is. GMS2 (@0x14054dd90, astooltip.cpp:6239): 3 when worn, 4 when used, 5 when traded and 7 as a pet, the last only
    /// where the pet can be traded at all (<see cref="Gms2PetTradeOff"/>); any other type the plain line.
    /// </summary>
    string BindText(ItemData d, int rarity)
    {
        if (d.Gms2 != null)
            return Common(d.TransferType switch
            {
                2 => "s_word_item_limit_bind_get",
                3 => "s_word_item_limit_bind_equip",
                4 => "s_word_item_limit_bind_use",
                5 => "s_word_item_limit_bind_trade",
                7 when !Gms2PetTradeOff(rarity) => "s_word_item_limit_bind_pet",
                _ => "s_word_item_limit_bind",
            });
        return Common(d.TransferType switch
        {
            2 => "s_word_item_limit_bind_get",
            3 or 4 => d.IsPetItem ? "s_word_item_limit_bind_pet" : d.IsEquipItem ? "s_word_item_limit_bind_equip" : "s_word_item_limit_bind_use",
            _ => "s_word_item_limit_bind",
        });
    }

    /// <summary>A transfer type 7 item the GMS2 client does not trade: under rarity 3 without PetTrade01, from rarity 4 with PetTradeKR01
    /// (its features 0xa8 and 0xb4; the KMS table has no PetTradeKR01, so it is asked by name).</summary>
    bool Gms2PetTradeOff(int rarity) =>
        (rarity < 3 && !model.IsFeatureEnabled(0x98)) || (rarity >= 4 && model.FeatureEnabledByName?.Invoke("PetTradeKR01") == true);

    /// <summary>CItemTransfer::InitFromItem's socket transfer flag: KMS asks the socket table (CItemSocketTable::FUN_14062d980 with the
    /// rarity), GMS2 the item file (itemsocketsystemutil.cpp:3455).</summary>
    bool NewSocketTransfer(ItemData d, int rarity) =>
        d.Gms2?.SocketTransfer ?? Tables.ItemSockets.SocketCanGrow(d, rarity, model.IsFeatureEnabled);

    /// <summary>The GMS2 client's extra test in FUN_1409dfae0 (@0x140545070, astooltip.cpp:5178): a locked item that is worn has no
    /// trades-left line when wearing it takes a trade, or when it is a pet type that is not traded.</summary>
    bool Gms2WornTakesTrade(Item item)
    {
        if (item.Data.Gms2 is not { } g) return false;
        if (!item.IsEquipped && OwnerWearsUid?.Invoke(item.Record?.Uid ?? 0) != true) return false;
        return (g.TradableCount > 0 && g.TradableCountDeduction > 0) || (item.Data.TransferType == 7 && Gms2PetTradeOff(item.Rarity));
    }
}
