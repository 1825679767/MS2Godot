namespace Ms2.Ui.Items;

/// <summary>The parts of the item tooltip whose rule the GMS2 client has changed: the bind line, the socket transfer flag, the
/// worn item's trade line and the main stat. A KMS item (<see cref="ItemData.Gms2"/> null) keeps the KMS client's.</summary>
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

    /// <summary>The GMS2 client's extra test in CanTradeItem (@0x1403ae220) and FUN_1409dfae0 (@0x140545070, astooltip.cpp:5178): a worn
    /// item cannot be traded, and has no trades-left line while locked, when wearing it takes a trade or when it is a pet type that is not
    /// traded.</summary>
    bool Gms2WornTakesTrade(Item item)
    {
        if (item.Data.Gms2 is not { } g) return false;
        if (!item.IsEquipped && OwnerWearsUid?.Invoke(item.Record?.Uid ?? 0) != true) return false;
        return (g.TradableCount > 0 && g.TradableCountDeduction > 0) || (item.Data.TransferType == 7 && Gms2PetTradeOff(item.Rarity));
    }

    /// <summary>
    /// The GMS2 client's main stat (FUN_1409d1d80 @0x140538520, the compact FUN_1409d26d0 @0x140538fa0): the row of the stat the item file
    /// names (<see cref="Gms2ItemRules.RepresentOption"/>), of its constant group and in the full layout its static group too. The attack
    /// (0x1b, 0x1c) is one row from the minimum to the maximum; it and stat 0x14 grow by the enchant's and the limit break's rate, and every
    /// other stat has those rates added to its own. A rate shows as a percentage, else the value, and a stat without either has no row.
    /// True when the file names a stat, which ends the block.
    /// </summary>
    bool SetGms2MainStat(Item item)
    {
        int stat = item.Data.Gms2.RepresentOption;
        if (stat >= Gms2ItemRules.NoStat) return false;
        var rec = RecordOf(item);
        bool full = (Flags & 0x800) == 0;
        (long Value, float Rate) Base(int s)
        {
            var (v, r) = OptionOf(rec, 0, s);
            if (!full) return (v, r);
            var (sv, sr) = OptionOf(rec, 1, s);
            return (sv + v, sr + r);
        }
        var (min, minRate) = Base(stat);
        var (max, maxRate) = (min, minRate);
        if (stat is 0x1b or 0x1c)
        {
            min = Grown(Base(0x1b).Value, GrowthRate(rec, 0x1b));
            max = Grown(Base(0x1c).Value, GrowthRate(rec, 0x1c));
        }
        else if (stat == 0x14) min = max = Grown(min, GrowthRate(rec, stat));
        else minRate = maxRate = minRate + GrowthRate(rec, stat);
        bool rate = minRate != 0 || maxRate != 0;
        if (rate || min != 0 || max != 0)
            Data["statDescription"] = new Dictionary<string, object>
            {
                ["type"] = 2, ["title"] = Tables.StatName(stat), ["extraup"] = 0,
                ["min"] = rate ? RatePercent(minRate) : IntText((int)min), ["max"] = rate ? RatePercent(maxRate) : IntText((int)max),
            };
        return true;

        static long Grown(long value, float rate) => (long)((rate + 1.0f) * (double)value + 0.5);
    }

    /// <summary>CItemStatus::GetStatValue / GetStatRate(stat, 0, group) (itemsocketsystemutil.cpp:2247): an option's value and rate. A block
    /// without the rates (a new item's, <see cref="MadeRecord"/>) holds a rate stat in thousandths and has no static group.</summary>
    (long Value, float Rate) OptionOf(Ms2.Net.Packets.EquipItem rec, int group, int stat)
    {
        var o = rec.Options;
        if (o == null || group >= o.Stat.Length || !o.Stat[group].TryGetValue(stat, out int v)) return default;
        if (o.Stat.Length > 5) return (v, o.StatRate[group].TryGetValue(stat, out float r) ? r : 0);
        return Tables.ItemOptions.IsStatRate(stat) ? (0, v / 1000.0f) : (v, 0);
    }

    /// <summary>CItemStatus::GetStatRate(stat, 2, 0) + GetStatRate(stat, 1, 0): the limit break's and the enchant's rate of a stat.</summary>
    static float GrowthRate(Ms2.Net.Packets.EquipItem rec, int stat) =>
        (rec.LimitBreak.StatRate.TryGetValue(stat, out float l) ? l : 0) + (rec.Enchant.OptionRates.TryGetValue(stat, out float e) ? e : 0);
}
