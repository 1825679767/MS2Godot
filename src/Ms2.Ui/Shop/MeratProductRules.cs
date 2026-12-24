using Ms2.Net.Packets;

namespace Ms2.Ui.Shop;

/// <summary>The local player and the clock the market's product checks read.</summary>
public sealed class MeratBuyer
{
    /// <summary>WorldService::GetLocalPlayer() is set.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>The local player's level (PCBase vfunc_78).</summary>
    public Func<int> Level = () => 0;
    /// <summary>CFeatureManager::GetLevelCap.</summary>
    public Func<int> LevelCap = () => 99;
    /// <summary>PC::GetJobGroupId (1 the beginner, 10 the knight ... 110).</summary>
    public Func<int> JobGroup = () => 1;
    /// <summary>GetServerTime, unix seconds.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>CAchieveManager::IsBeforeStartGrade (achievemanager.cpp:447): the achievement's start grade is past the grade.</summary>
    public Func<int, int, bool> BeforeStartGrade = (_, _) => false;
}

/// <summary>The premium product checks of the meret market (meratmarketman.cpp, uimeratmarketcommon.cpp, meratmarketbasketinfo.cpp).</summary>
public static class MeratProductRules
{
    /// <summary>FUN_14069c3e0 (meratmarketman.cpp:310): a market currency (0 meso, 1 merat, 2 red merat, 3 game merat) as the
    /// bill's pay type. The merat market, the blueprint market and the payback dialog all build their bills with it.</summary>
    public static int PayTypeOfCurrency(int c) => c switch { 0 => 1, 1 => 3, 2 => 9, 3 => 0x11, _ => 3 };

    /// <summary>The currency a market product's bill opens with: 2 for red merats, else 1.</summary>
    public static int BillCurrency(MeratProduct p) => p is { Kind: 0, Premium.Currency: 2 } ? 2 : 1;

    /// <summary>CMeratMarketProduct::GetPayCurrency (@0x1406a48d0, meratmarketbasketinfo.cpp:2195): the product's currency, 3 paid as 1.</summary>
    public static int PayCurrency(byte currency) => currency == 3 ? 1 : currency;

    /// <summary>CMeratMarketBuy::FUN_140d604c0 (@0x140d604c0, meratmarketman.cpp:3037): builds the exact BuyPacket fields.</summary>
    public static MeretMarketBuy BuildBuyPacket(MarketBillRow r, int sourceKind, int shopId, bool gift, string receiver, string message)
    {
        var p = r.MarketProduct;
        var buy = new MeretMarketBuy
        {
            Kind = sourceKind,
            PremiumId = p.Key.PremiumId,
            UgcId = p.Key.UgcId,
            Quantity = 1,
            Option = p.Kind == 0 ? r.Option : 0,
            BookmarkId = p.Kind == 1 ? r.SellerId : 0,
            ShopId = shopId,
            Gift = gift ? 1 : 0,
            Receiver = gift ? (receiver ?? "") : "",
            Message = gift ? (message ?? "") : "",
            Price = r.Price,
            StarPoint = r.StarPointText.Length > 0,
            PayType = r.PayType,
        };
        if (p.Kind == 0 && p.Premium is { } m)
        {
            if (m.Type == 6)
            {
                buy.HomeA = m.RandomArg1;
                buy.HomeB = m.RandomArg2;
                buy.HomeCount = Math.Max(0, m.LimitCount - m.HomeSoldCount);
            }
            if (m.Type is 7 or 8) buy.RandomRate = m.RandomRate;
        }
        return buy;
    }

    /// <summary>FUN_1402227e0: the job bit of a job group (200 every job).</summary>
    public static int JobBit(int job) => job switch
    {
        200 => 0xfff, 1 => 1, 10 => 2, 20 => 4, 30 => 8, 40 => 0x10, 50 => 0x20, 60 => 0x40, 70 => 0x80, 80 => 0x100, 90 => 0x200, 100 => 0x400, 110 => 0x800, _ => 0,
    };

    /// <summary>CMeratMarketMan::IsProductAvailable (@0x140d5b4c0, meratmarketman.cpp:2909): a premium product that is not hidden
    /// (m_b108); the buyer checks (level, job, achievement) when <paramref name="strict"/> or the product does not skip them (m_bf0);
    /// sold out or off sale only passes a loose check with a buy limit reset (FUN_14069ff50); in sale, its event period without the
    /// sale fails.</summary>
    public static bool IsAvailable(MeratProduct product, bool strict, MeratBuyer buyer)
    {
        if (product is not { Kind: 0, Premium: { } p }) return false;
        if (p.Flag108) return false;
        if ((strict || !p.FlagF0) && !BuyerAllowed(p, buyer)) return false;
        long now = buyer.ServerTime();
        if (IsSoldOut(p) || !IsSelling(p, now))
        {
            if (strict) return false;
            return p.BuyLimitReset != 0 && p.BuyLimitReset != 99;                                         // FUN_14069ff50
        }
        return !IsEventPeriod(p, now);
    }

    /// <summary>CMeratMarketMan::IsPushableProduct (@0x140d5b370, meratmarketman.cpp:1766-1780): premium product with
    /// ValueF4 != 0, level allowed (FUN_140ebfdd0), achievement allowed (FUN_140ebfb90), and not sold out / off sale /
    /// in event period.</summary>
    public static bool IsPushable(MeratProduct product, MeratBuyer buyer)
    {
        if (product is not { Kind: 0, Premium: { } p }) return false;
        if (p.ValueF4 == 0) return false;
        if (buyer != null)
        {
            if (buyer.HasPlayer() && !IsLevelAllowed(buyer.Level(), p, buyer.LevelCap())) return false;
            if (p.AchievementId != 0 && !buyer.BeforeStartGrade(p.AchievementId, p.AchievementRank)) return false;
        }
        long now = buyer?.ServerTime() ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (IsSoldOut(p) || !IsSelling(p, now) || IsEventPeriod(p, now)) return false;
        return true;
    }

    /// <summary>The buyer checks of a premium product: FUN_140ebfdd0 (the level), IsJobAllowed (CheckJobLimit 0xb5) and
    /// FUN_140ebfb90 (the achievement grade), as IsProductAvailable and UIMeratMarketDialog::FillBannerProducts (@0x1412fa370)
    /// run them.</summary>
    public static bool BuyerAllowed(MeratPremiumProduct p, MeratBuyer buyer)
    {
        if (buyer.HasPlayer() && !IsLevelAllowed(buyer.Level(), p, buyer.LevelCap())) return false;   // FUN_140ebfdd0
        if (!buyer.HasPlayer() || (p.JobFlags & JobBit(buyer.JobGroup())) == 0) return false;          // IsJobAllowed
        return p.AchievementId == 0 || buyer.BeforeStartGrade(p.AchievementId, p.AchievementRank);    // FUN_140ebfb90
    }

    /// <summary>IsBuyLimitReached (CMeratMarketPremiumProduct): a buy limit that the own buy count reached.</summary>
    public static bool IsBuyLimitReached(MeratPremiumProduct p) => HasLimit(p) && p.BuyLimit != 0 && p.BuyCount >= p.BuyLimitMax;

    /// <summary>IsLevelAllowed (@0x140ebfc70, uimeratmarketcommon.cpp:832): the limits read unsigned, 0 meaning 1 and the level cap.</summary>
    public static bool IsLevelAllowed(int level, MeratPremiumProduct p, int levelCap)
    {
        ushort lv = (ushort)level, min = (ushort)p.MinLevel, max = (ushort)p.MaxLevel;
        if (lv == 0 || (min == 0 && max == 0)) return true;
        if (min == 0) min = 1;
        if (max == 0) max = (ushort)levelCap;
        return lv >= min && lv <= max;
    }

    /// <summary>HasLimit (@0x1406a09c0, meratmarketbasketinfo.cpp:966).</summary>
    public static bool HasLimit(MeratPremiumProduct p) => p.Type switch
    {
        1 or 7 or 8 => p.BuyLimit != 0,
        3 or 6 => p.LimitCount != 0 || p.BuyLimit != 0,
        _ => false,
    };

    /// <summary>IsSoldOut (@0x1406a0cc0): IsBuyLimitReached, IsLimitSoldOut (type 3) or IsHomeSoldOut (type 6).</summary>
    public static bool IsSoldOut(MeratPremiumProduct p) => HasLimit(p) && (
        IsBuyLimitReached(p) ||
        (p.Type == 3 && p.LimitCount != 0 && p.SoldCount >= p.LimitCount) ||
        (p.Type == 6 && p.LimitCount != 0 && p.HomeSoldCount >= p.LimitCount));

    /// <summary>IsSelling (@0x1406a0da0): no dates, or the server time inside them.</summary>
    public static bool IsSelling(MeratPremiumProduct p, long now) =>
        (p.StartDate == 0 && p.EndDate == 0) || (now >= p.StartDate && now <= p.EndDate);

    /// <summary>IsEventPeriod (@0x1406a0ea0): inside the event dates while the product is not on sale.</summary>
    public static bool IsEventPeriod(MeratPremiumProduct p, long now) =>
        !(p.EventStart == 0 && p.EventEnd == 0) && now >= p.EventStart && now <= p.EventEnd && !IsSelling(p, now);

    /// <summary>CDBPremiumProduct::IsRandomSaleExpired (@0x1406a0090, meratmarketbasketinfo.cpp:830-837):
    /// expired when RandomSale == 0 or RandomSaleDay is not on the current server day (IsNotRecentDayChange @0x14086ace0,
    /// timeutil.cpp:344-359).</summary>
    public static bool IsRandomSaleExpired(MeratPremiumProduct p, long now) =>
        p == null || p.RandomSale == 0 || Ms2.Net.MsTime.IsNotRecentDayChange(p.RandomSaleDay, now) != 0;

    /// <summary>CDBPremiumProduct::GetPaybackPrice (@0x1406a0270) / FUN_1406a6150 (@0x1406a6150, meratmarketbasketinfo.cpp:871-877, 2683-2691):
    /// the rate percent of <paramref name="salePrice"/>, capped at 100%.</summary>
    public static long PaybackPrice(long salePrice, int rate)
    {
        if (salePrice <= 0 || rate <= 0) return 0;
        long pct = Math.Min((long)rate, 100L);
        return salePrice * pct / 100;
    }

    /// <summary>CDBPremiumProduct::GetSalePrice (@0x14069f980) for type 8 / FUN_1406a61c0 (@0x1406a61c0, meratmarketbasketinfo.cpp:689-691, 2695-2701):
    /// <paramref name="salePrice"/> less the rate percent, or 0 when price or rate is 0.</summary>
    public static long DiscountPrice(long salePrice, int rate)
    {
        if (salePrice == 0 || rate <= 0) return 0;
        long pct = 100L - Math.Min((long)rate, 100L);
        return salePrice * pct / 100;
    }

    /// <summary>CDBPremiumProduct::GetSalePrice (@0x14069f980, meratmarketbasketinfo.cpp:685-691) without shop sale events:
    /// type 8 applies DiscountPrice(SalePrice, RandomRate); every other type returns SalePrice.</summary>
    public static long DefaultSalePrice(MeratPremiumProduct p) =>
        p == null ? 0 : p.Type == 8 ? DiscountPrice(p.SalePrice, p.RandomRate) : p.SalePrice;

    /// <summary>CDBPremiumProduct::GetSellDayText (@0x1406a02c0, meratmarketbasketinfo.cpp:881-895): formats
    /// s_meratmarket_tooltip_sell_day with the server-zone year, month and day of RandomSaleDay for type 7 / 8.</summary>
    public static string RandomSellDayText(UiModel model, MeratPremiumProduct p)
    {
        if (p == null || p.Type is not (7 or 8) || p.RandomSaleDay == 0) return "";
        var tm = Ms2.Net.MsTime.LocalTm(p.RandomSaleDay);
        string fmt = model?.Tables.Common("s_meratmarket_tooltip_sell_day") ?? "";
        return string.IsNullOrEmpty(fmt) ? "" : Ms2.Quest.ClientFormat.Format(fmt, tm.Year, tm.Month, tm.Day);
    }

    /// <summary>CMeratMarketPremiumProduct::IsGiftable(0) (@0x1406a1c70, meratmarketbasketinfo.cpp:1384-1396) with
    /// FUN_1406a5840 (:2539): requires features 0x45 (Gift) and 0x47 (GiftPremium), Giftable (m_n58) != 0, BuyLimit == 0,
    /// and Type == 1; the server's shutdown of content 0x34 (FUN_1406a57a0, :2512) stops it.</summary>
    public static bool IsPremiumGiftable(MeratPremiumProduct p, Func<int, bool> feature, Func<int, bool> shutdown) =>
        p != null && IsPremiumGiftable(p.Giftable, p.BuyLimit, p.Type, feature, shutdown);

    /// <summary>The same check of a star item of the npc shop (UIShopDialog::BuyMeratItem, uishopdialog.cpp:2510).</summary>
    public static bool IsPremiumGiftable(Ms2.Net.Packets.PremiumProduct p, Func<int, bool> feature, Func<int, bool> shutdown) =>
        p != null && IsPremiumGiftable(p.Giftable, p.BuyLimit, p.Type, feature, shutdown);

    /// <summary>The contents whose shutdown stops the gift of a premium product and of a designed one (FUN_1406a57a0 and
    /// FUN_1406a57d0, meratmarketbasketinfo.cpp:2512, :2521).</summary>
    public const int PremiumGiftShutdownContent = 0x34, UgcGiftShutdownContent = 0x35;

    static bool IsPremiumGiftable(int giftable, int buyLimit, int type, Func<int, bool> feature, Func<int, bool> shutdown) =>
        shutdown?.Invoke(PremiumGiftShutdownContent) != true && feature != null && feature(0x45) && feature(0x47) && giftable != 0 && buyLimit == 0 && type == 1;

    /// <summary>CUgcMarketProduct::FUN_1408963f0 (@0x1408963f0, ugcdef.cpp:2213) with FUN_1406a5800
    /// (meratmarketbasketinfo.cpp:2530): not own UGC, content 0x35 not shut down and features 0x45 (Gift) and 0x46 (GiftUgc)
    /// enabled.</summary>
    public static bool IsUgcGiftable(bool isOwnUgc, Func<int, bool> feature, Func<int, bool> shutdown) =>
        !isOwnUgc && shutdown?.Invoke(UgcGiftShutdownContent) != true && feature != null && feature(0x45) && feature(0x46);

    /// <summary>GetStarPointText (@0x140ec05f0, uimeratmarketcommon.cpp:1047): the star points a product gives while the star point
    /// event runs, "" without the event or without points (HasPointPrice).</summary>
    public static string StarPointText(UiModel model, bool hasPoint, long point) =>
        model.Player.StarPointEvent && hasPoint && point > 0
            ? Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_meratmarket_text_add_star_point") ?? "", point) : "";

    /// <summary>GetLevelLimitText (uimeratmarketcommon.cpp:930-947): the product's level limits (read unsigned) as the key's
    /// level_only / level_range text when both are set, level_min with only the lowest, else level_max.</summary>
    public static string LevelLimitText(short minLevel, short maxLevel, string key, Func<string, object[], string> commonKey)
    {
        int min = (ushort)minLevel, max = (ushort)maxLevel;
        if (min > 0 && max > 0)
            return min == max ? commonKey(key + "level_only", new object[] { min }) : commonKey(key + "level_range", new object[] { min, max });
        return min > 0 ? commonKey(key + "level_min", new object[] { min }) : commonKey(key + "level_max", new object[] { max });
    }

    /// <summary>ItemGachaBoxTable::FUN_14059e6a0 (@0x14059e6a0, itemgachaboxtable.cpp:177): the coin item of the gacha box an item opens,
    /// or of the first gacha item among a box item's drops; 0 for none.</summary>
    public static int GachaCoinItem(int itemId, UiModel model)
    {
        var tables = model.Tables;
        if (itemId == 0 || tables.Items.Get(itemId) is not { } data) return 0;
        if (data.OpenGachaBoxParam0 != 0) return tables.GachaBoxes.Coin(data.OpenGachaBoxParam0)?.ItemId ?? 0;
        var drops = new List<Items.ItemDropEntry>();
        void Add(int box)
        {
            if (box > 0) tables.IndividualDrops.GetBoxItems(tables.Items, box, model.Player.JobGroup, model.Player.Gender, true, drops);
        }
        if (data.FunctionName == "OpenItemBox") Add(data.OpenItemBoxId);
        else if (data.FunctionName == "OpenItemBoxWithKey") Add(data.FunctionArgInt(5, 0));
        else if (data.HasFunctionXml)
            foreach (string name in new[] { "commonBoxId", "unCommonBoxId", "individualDropBoxId" }) Add(data.FunctionXmlInt(name));
        foreach (var drop in drops)
        {
            if (tables.Items.Get(drop.ItemId) is not { } d) return 0;
            if (d.OpenGachaBoxParam0 != 0) return tables.GachaBoxes.Coin(d.OpenGachaBoxParam0)?.ItemId ?? 0;
        }
        return 0;
    }

    /// <summary>
    /// CMeratMarketMan::CanBuyPremiumProduct (@0x140d5b280, meratmarketman.cpp:1745-1762) with its exact client check order
    /// and notices: IsJobAllowed (uimeratmarketcommon.cpp:899), IsLevelAllowed (:830), PC bang grade (FUN_140ebfe30, :867),
    /// achievement (FUN_140ebfb90, :814), and sold-out / selling window / event period (:1756 -> 0xa17).
    /// Shared by ShopController.CanBuyMerat and MeratMarketDialogController.ValidateCanBuyProduct.
    /// </summary>
    public static bool CheckCanBuyPremium(
        GameTables tables,
        int jobFlags, short minLevel, short maxLevel, byte pcBangLevel,
        int achieveId, int achieveRank,
        bool soldOut, bool selling, bool eventPeriod,
        int playerJobGroup, int playerLevel, int levelCap, int playerPcBangGrade,
        Func<int, int, bool> hasAchieve,
        Func<int, int, string, string> taggedAchieveTitle,
        Func<string, object[], string> commonKey,
        Func<int, object[], string> commonId,
        Action<string> notice)
    {
        if (tables == null) return false;
        // 1. IsJobAllowed (uimeratmarketcommon.cpp:899, CheckJobLimit @0x1406a59f0 meratmarketbasketinfo.cpp:2584)
        if ((jobFlags & JobBit(playerJobGroup)) == 0)
        {
            var jobNames = new List<string>();
            for (int i = 0; i < 12; i++)                                                  // FUN_140222a70 (unit_1402226b0_featureenumhelpers.cpp:136)
            {
                if ((jobFlags & (1 << i)) == 0) continue;
                int groupId = i == 0 ? 1 : i * 10;
                int subJob = tables.Skills?.Jobs?.GetSubJob1(groupId) ?? 0;
                string jName = tables.StringTableText(6, subJob);
                if (!string.IsNullOrEmpty(jName)) jobNames.Add(jName);
            }
            notice?.Invoke(commonKey("s_meratmarket_error_buy_limit_job_detail", new object[] { string.Join(", ", jobNames) }));
            return false;
        }
        // 2. IsLevelAllowed (uimeratmarketcommon.cpp:830)
        if (playerLevel != 0 && ((ushort)minLevel != 0 || (ushort)maxLevel != 0))
        {
            int min = (ushort)minLevel == 0 ? 1 : (ushort)minLevel;
            int maxRaw = (ushort)maxLevel;
            int max = maxRaw == 0 ? levelCap : maxRaw;
            if (playerLevel < min || max < playerLevel)
            {
                notice?.Invoke(LevelLimitText(minLevel, maxLevel, "s_meratmarket_error_buy_limit_", commonKey));
                return false;
            }
        }
        // 3. PC bang grade (FUN_140ebfe30, uimeratmarketcommon.cpp:867)
        if (pcBangLevel != 0)
        {
            if (playerPcBangGrade == 0) { notice?.Invoke(commonKey("s_meratmarket_error_buy_not_pcbang", Array.Empty<object>())); return false; }
            if (pcBangLevel > playerPcBangGrade) { notice?.Invoke(commonKey("s_meratmarket_error_buy_low_pcbang_level", Array.Empty<object>())); return false; }
        }
        // 4. Achievement (FUN_140ebfb90, uimeratmarketcommon.cpp:814)
        if (achieveId != 0 && !(hasAchieve?.Invoke(achieveId, achieveRank) ?? false))
        {
            string fmt = commonId(0x308, Array.Empty<object>());
            notice?.Invoke(commonId(0x5c, new object[] { taggedAchieveTitle?.Invoke(achieveId, achieveRank, fmt) ?? "" }));
            return false;
        }
        // 5. Sold-out / selling window / event period (meratmarketman.cpp:1756)
        if (soldOut || !selling || eventPeriod)
        {
            notice?.Invoke(commonId(0xa17, Array.Empty<object>()));
            return false;
        }
        return true;
    }
}
