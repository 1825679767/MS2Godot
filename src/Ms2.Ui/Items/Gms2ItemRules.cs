using Ms2.Formats.Text;

namespace Ms2.Ui.Items;

/// <summary>
/// What a GMS2 item file says about trading and about the tooltip's main stat, and the GMS2 client's rules over it. The KMS
/// files have none of these attributes but enableSocketTransfer, and the KMS client none of the rules, so a KMS item has no
/// such block (<see cref="ItemData.Gms2"/> is null) and keeps its own.
/// </summary>
public sealed class Gms2ItemRules
{
    /// <summary>The id of no stat: ItemProperty::Load (@0x140351960, itemdatastruct.cpp:3275) keeps a representOption of -1 as this.</summary>
    public const int NoStat = 0x23;

    /// <summary>limit@tradeLimitRank (ItemLimit::Load @0x140350210, itemdatastruct.cpp:2850): the rarity from which the item cannot be
    /// traded freely, 4 when the file does not write it.</summary>
    public int TradeLimitRank = 4;
    /// <summary>property@tradableCount: how often the item can be traded, and what a new item starts with.</summary>
    public int TradableCount;
    /// <summary>property@tradableCountDeduction: wearing the item takes a trade.</summary>
    public int TradableCountDeduction;
    /// <summary>property@representOption: the stat of the tooltip's main row, <see cref="NoStat"/> for none.</summary>
    public int RepresentOption = NoStat;
    /// <summary>property@disableDrop: the item is not dragged out of the bag, not even to be destroyed.</summary>
    public bool DisableDrop;
    /// <summary>limit@enableSocketTransfer, on when the file does not write it.</summary>
    public bool SocketTransfer = true;

    /// <summary>
    /// ItemLimit::Load and ItemProperty::Load over the item's environment. Each attribute has a "global" form that replaces it with
    /// feature 0x92 GlobalTransferType, and two an "NA" form that replaces that one with feature 0x93 GlobalTransferTypeNA:
    /// globalTransferTypeNA (read inside the first feature's block, itemdatastruct.cpp:2866) and globalTradableCountNA (read beside it,
    /// :3352). <paramref name="transferType"/> holds the limit's transferType, its global form already taken.
    /// </summary>
    internal static Gms2ItemRules Load(TableXml.Node env, bool globalTransferType, bool globalTransferTypeNA, ref int transferType)
    {
        var r = new Gms2ItemRules();
        if (env.Element("limit") is { Exists: true } l)
        {
            if (globalTransferType && globalTransferTypeNA) ItemData.Int(l, "globalTransferTypeNA", ref transferType);
            ItemData.Int(l, "tradeLimitRank", ref r.TradeLimitRank);
            ItemData.Bool(l, "enableSocketTransfer", ref r.SocketTransfer);
        }
        if (env.Element("property") is { Exists: true } p)
        {
            ItemData.Int(p, "representOption", ref r.RepresentOption);
            if (r.RepresentOption == -1) r.RepresentOption = NoStat;
            ItemData.Int(p, "tradableCount", ref r.TradableCount);
            ItemData.Int(p, "tradableCountDeduction", ref r.TradableCountDeduction);
            ItemData.Bool(p, "disableDrop", ref r.DisableDrop);
            if (globalTransferType)
            {
                ItemData.Int(p, "globalTradableCount", ref r.TradableCount);
                ItemData.Int(p, "globalTradableCountDeduction", ref r.TradableCountDeduction);
            }
            if (globalTransferTypeNA) ItemData.Int(p, "globalTradableCountNA", ref r.TradableCount);
        }
        return r;
    }

    /// <summary>
    /// CItemTransfer::ComputeRule (@0x1403afb20, itemsocketsystemutil.cpp:3381): the rule bits of a transfer type for an item of a rarity:
    /// 4 can be traded, 0x10 can be traded a counted number of times, 8 binds, 2 can be dropped.
    /// </summary>
    public int ComputeRule(int transferType, int rarity)
    {
        bool free = rarity < TradeLimitRank, counted = TradableCount > 0;
        int rule = transferType switch
        {
            0 => free ? 4 : counted ? 0x10 : 0,
            1 => counted ? 0x10 : 0,
            2 or 3 or 4 or 5 or 7 => 8 | (counted ? 0x10 : free ? 4 : 0),
            6 => TradableCount == 0 || free ? 4 : counted ? 0x10 : 0,
            _ => 0,
        };
        return free && (rule & 4) != 0 ? rule | 2 : rule;
    }

    /// <summary>ItemProperty::FUN_140352150 (@0x140352150, itemdatastruct.cpp:3377) of the constant group: the stat is the one the main
    /// row shows, which the option rows leave out. The minimum and the maximum attack (0x1b, 0x1c) are one row.</summary>
    public bool IsMainStat(int stat) =>
        stat == RepresentOption || (stat == 0x1b && RepresentOption == 0x1c) || (stat == 0x1c && RepresentOption == 0x1b);
}
