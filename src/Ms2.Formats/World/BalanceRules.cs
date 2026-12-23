using System.Globalization;

namespace Ms2.Formats.World;

/// <summary>
/// Which numbers a <see cref="BalanceSet"/> may hold (docs/server-extensions.md, Balance tables). A server is not trusted: a constant
/// that is not in the list, or a number the client's own types do not hold, is left out, and the client keeps its data files' one.
/// </summary>
static class BalanceRules
{
    /// <summary>The meso market's amounts, the one numbered list: its keys are this and a number.</summary>
    public const string MesoUnit = "MesoMarketProductUnit";
    const int MaxMesoUnits = 100;
    /// <summary>The highest level a server can give an experience for.</summary>
    const int MaxLevel = 999;

    enum Kind { Int, Long, Float, AboveZero }

    static readonly Dictionary<string, Kind> constants = Constants();

    static Dictionary<string, Kind> Constants()
    {
        var all = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        void Add(Kind kind, string keys)
        {
            foreach (var key in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries)) all[key] = kind;
        }
        Add(Kind.AboveZero, "AdventureLevelLvUpExp BothHandGearScorePenaltyDiv MaxChatLength");       // two divisors; an input box without a limit
        Add(Kind.Float, "IngredientFeeReduceLimit fisherBoreDuration");
        Add(Kind.Long, "BlackMarketSellMaxPrice BlackMarketSellMinPrice HabiTokenMax HonorTokenMax InventoryExpandPrice1Row KarmaTokenMax " +
            "LuTokenMax MenteeTokenMax MentorTokenMax MesoMarketBasePrice ReverseCoinMax TradeMaxMeso TradeMinMeso UGCShopAdFeeMerat " +
            "UGCShopSellMaxPrice UGCShopSellMinPrice");
        Add(Kind.Int, "AdventureLevelLvUpRewardItem AdventureLevelStartLevel BlackMarketSellEndDay ClubNameLengthMax ClubNameLengthMin " +
            "DisableSoloPlayHighLevelDungeon DungeonMatchRecommendPickCount DungeonSeasonRankMinLevel FameContentsMissionAttackCount " +
            "GlobalPortalMinLevel GuildCreateMinLevel GuildCreatePrice GuildNameLengthMax GuildNameLengthMin HomeBankCallCooltime " +
            "HomeDoctorCallCooltime ItemBoxMultiOpenMaxCount ItemUnLockTime MaidAffinityMax MaidDescLengthMax MaidNameLengthMax MailExpiryDays " +
            "MeratAirTaxiPrice MeratConsumeChannelChat MeratConsumeWorldChat NurturingEatMaxCount NurturingPlayMaxCount PartyRecallMerat " +
            "PetMaxLevel QuestRewardSAIgnoreLevel RestExpAcquireRate SellPriceArtifactMax SellPriceEliteMax SellPriceExcellentMax SellPriceLegendaryMax " +
            "SellPriceNormalMax SellPriceRareMax SkillBookTreeAddTabFeeMerat SkillPointLimitLevel1 SkillPointLimitLevel2 StatPointLimit_cap " +
            "StatPointLimit_dex StatPointLimit_hp StatPointLimit_int StatPointLimit_luk StatPointLimit_str StoreDepositMax " +
            "StoreExpandMaxSlotCount StoreExpandPrice1Row StoreWithdrawMax TamingPetMaxPoint TradeFeePercent TradeRequestDuration " +
            "UGCShopSaleDay UgcHomeSaleWaitingTime UgcNameLengthMax UgcTagLengthMax VIPServicePeriodLimitDay WeddingHallModifyLimitHour " +
            "WeddingInvitationMaxCount WeddingPromiseLimitDay WeddingProposeItemID guildDonateMeso");
        return all;
    }

    /// <summary>The constants a server can send, the numbered ones aside.</summary>
    public static IReadOnlyCollection<string> ConstantKeys => constants.Keys;

    /// <summary>True for a constant of the list with a number it can have.</summary>
    public static bool Takes(string key, string text)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal n) || n < 0)
            return false;
        if (key.StartsWith(MesoUnit, StringComparison.OrdinalIgnoreCase))
            return int.TryParse(key.AsSpan(MesoUnit.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < MaxMesoUnits && n <= long.MaxValue;
        return constants.TryGetValue(key, out var kind) && kind switch
        {
            Kind.Int => n <= int.MaxValue,
            Kind.Long => n <= long.MaxValue,
            Kind.AboveZero => n is > 0 and <= int.MaxValue,
            _ => n <= int.MaxValue,
        };
    }

    /// <summary>True for a count of the one numbered list.</summary>
    public static bool TakesCount(string list) => string.Equals(list, MesoUnit, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a row whose numbers the client's row can hold. Fields after the ones the client reads are not looked at, and
    /// rows of sections it does not know are all right (nothing reads them).</summary>
    public static bool Takes(BalanceSection id, long key, long[] n)
    {
        if (key is < 0 or > uint.MaxValue) return false;
        switch (id)
        {
            case BalanceSection.NextExp: return key is >= 1 and <= MaxLevel && Longs(n, 0, 1);
            case BalanceSection.PetExp: return Longs(n, 0, n.Length);
            case BalanceSection.Lapenshard: return Ints(n, 0, 1) && Longs(n, 1, 2) && Ints(n, 2, n.Length);
            case BalanceSection.Recipe: return UShort(n, 0) && Ints(n, 1, 2) && Longs(n, 2, 3) && Ints(n, 3, n.Length);
            case BalanceSection.VipGoods: return Ints(n, 0, 4) && (n.Length <= 4 || n[4] is >= -1 and <= int.MaxValue);
            case BalanceSection.Dungeon:
                return Ints(n, 0, 2) && Longs(n, 2, 3) && Float(n, 3) && Longs(n, 4, 5) && Ints(n, 5, 9) && UShort(n, 9) && Ints(n, 10, 12);
            case BalanceSection.GuildProperty: return Ints(n, 0, 1) && Longs(n, 1, 2) && Ints(n, 2, 3);
            case BalanceSection.GuildBuff: return Ints(n, 0, 3) && Between(n, 3, 5, int.MaxValue / 60);       // minutes the client keeps as seconds
            case BalanceSection.GuildNpc: return Ints(n, 0, 2) && Longs(n, 2, 3);
            case BalanceSection.Factor: return Float(n, 0);
            case BalanceSection.PetEvolution or BalanceSection.Gemstone or BalanceSection.GuildHouse: return Ints(n, 0, n.Length);
            default: return true;
        }
    }

    static bool Between(long[] n, int from, int to, long most)
    {
        for (int i = from; i < to && i < n.Length; i++)
            if (n[i] < 0 || n[i] > most) return false;
        return true;
    }

    static bool Ints(long[] n, int from, int to) => Between(n, from, to, int.MaxValue);
    static bool Longs(long[] n, int from, int to) => Between(n, from, to, long.MaxValue);
    static bool UShort(long[] n, int at) => Between(n, at, at + 1, ushort.MaxValue);

    /// <summary>A factor by its float bits: a number, not below 0.</summary>
    static bool Float(long[] n, int at) => at >= n.Length ||
        n[at] is >= int.MinValue and <= int.MaxValue && BitConverter.Int32BitsToSingle((int)n[at]) is >= 0 and <= float.MaxValue;
}
