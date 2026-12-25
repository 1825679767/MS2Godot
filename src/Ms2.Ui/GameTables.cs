using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// The game tables the HUD controllers read: table/nextexp.xml (CExpTable), string/&lt;lang&gt;/jobname.xml (string table 6)
/// and stringcommon.xml (GetStringCommonByKey). Read from the client's own Xml.m2d; <see cref="Empty"/> without data.
/// </summary>
public sealed partial class GameTables
{
    readonly BalanceView<Dictionary<int, long>> nextExp;
    readonly IReadOnlyDictionary<string, string> jobNames = new Dictionary<string, string>();
    readonly IReadOnlyDictionary<string, string> mapNames = new Dictionary<string, string>();
    readonly Dictionary<string, string> mapTileDescs = new(), interactNames = new(), raceNames = new();
    readonly IReadOnlyDictionary<string, string> npcFunctionNames = new Dictionary<string, string>();
    readonly Func<string, string> common = _ => null;
    readonly Dictionary<string, string> titleNames = new();
    readonly IReadOnlyDictionary<string, string> itemNames = new Dictionary<string, string>();
    /// <summary>A table text with its object words replaced, by the text read: the rewrite is kept here and not written back
    /// into the table rows, which several threads may read at once (the Ui tests share one GameTables per data set).</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> objectWordTexts = new(StringComparer.Ordinal);
    string ObjectWords(string text) => objectWordTexts.GetOrAdd(text, ReservedWords.ReplaceObjectWords);
    readonly Dictionary<int, string> statNames = new(), specialNames = new(), statOptions = new();

    /// <summary>
    /// TextToHtml's chat colours s_color0 .. s_color24 (FUN_14183e690, texttohtml.cpp:285): the Client::Constants colour
    /// values from +0xb528 in steps of 0x58 (clientconstants.h:682-706), read from table/colorconstants.xml (Define defaults
    /// 0xffffff, unit_1402ab440_constantsblocks.cpp:1416-1440). Declared before <see cref="Empty"/>, which reads it.
    /// </summary>
    public static readonly string[] ChatColorKeys =
    {
        "chatUserNormal", "chatUserNotice", "chatUserWhisper", "chatUserMapNotice", "chatUserParty", "chatUserGuild",
        "chatUserSuper", "chatUserWorld", "chatUserChannel", "chatUserClub",
        "chatTextNormal", "chatTextNotice", "chatTextMapNotice", "chatTextWhisperTo", "chatTextWhisperFail", "chatTextWhisperFrom",
        "chatTextParty", "chatTextGuild", "chatTextSuper", "chatTextWorld", "chatTextChannel", "chatTextSystemMessage",
        "chatTextMinorSystemMessage", "chatTextGMColor", "chatTextClub",
    };
    public static readonly GameTables Empty = new();

    // the client reads its tables once (each table singleton loads at startup or on first use) and every window reads the
    // same ones; nothing changes a GameTables after it is built (but the cube category menus, which ConstructShowItem events
    // add and remove on the main thread, as the client's UGCCubeCategoryTable), so the windows' models share one per pack set and language
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, GameTables>> shared = new();

    /// <summary>The tables of <paramref name="packs"/> in <paramref name="language"/>, made on the first call. The tables are
    /// read on first use, also off the main thread (the field's prefetch, the setup screen); each is built whole and then
    /// published, so threads that read one for the first time at once each get every row.</summary>
    public static GameTables Shared(PackSet packs, string language) =>
        shared.GetOrCreateValue(packs).GetOrAdd(language, l => new GameTables(packs, l)).WithServerConstants();

    // a table set made off the main thread while the server's numbers came could hold the constants of before
    GameTables WithServerConstants()
    {
        if (!ReferenceEquals(constantsOf, balance.Current)) ReadServerConstants();
        return this;
    }

    /// <summary>The client's locale this data is (<see cref="LobbyFeatures.LocaleOf"/>); "KR" for a table set without packs.</summary>
    public string Locale => LobbyFeatures.LocaleOf(packs);

    readonly int languageId = NumberText.DefaultLanguage;
    /// <summary>Client language id (GetLanguage @0x1406516a0, localepath.cpp:388: 0 KR, 1 JP, 2 EN, 3 CN, 4 FR, 5 DE,
    /// 6 PT, 7 ES) of the loaded string table; determines GetDigitGroupSize (localepath.cpp:406).</summary>
    public int LanguageId => languageId;

    int englishNumberTable = -1;
    /// <summary>The language whose digit grouping (<see cref="NumberText.DigitGroupSize"/>) fits the loaded
    /// s_number_string_* templates for the client language <see cref="LanguageId"/>: see <see cref="NumberLanguageFor"/>.</summary>
    public int NumberLanguage => NumberLanguageFor(languageId);

    /// <summary>The language whose digit grouping fits the loaded s_number_string_* templates for client language
    /// <paramref name="lang"/> (GetLanguage @0x1406516a0, localepath.cpp:388): <paramref name="lang"/>, or EN (2) when
    /// <paramref name="lang"/> groups by 4 but the loaded table holds the English templates. The client takes the group size
    /// from GetLanguage (localepath.cpp:406) and the templates from the language's own table (KR "{1}\uB9CC {0}" for 4-digit
    /// groups, EN "{1},{0}" for 3-digit groups); the GMS2 client runs EN with the English table. A KMS data set whose "kr"
    /// folder carries the English text would join 4-digit groups with the English commas (37035 as "3,7,035"), so the
    /// English table takes the English grouping, whichever language id the caller passes. The table is read once.</summary>
    public int NumberLanguageFor(int lang)
    {
        if (NumberText.DigitGroupSize(lang) == NumberText.DigitGroupSize(NumberText.EnglishLanguage)) return lang;
        int e = englishNumberTable;
        if (e < 0) englishNumberTable = e = ReadEnglishNumberTable() ? 1 : 0;
        return e == 1 ? NumberText.EnglishLanguage : lang;
    }

    /// <summary>The number language of a dialog: its client language hook (GetLanguage), else the tables' language, through
    /// <see cref="NumberLanguageFor"/> of the loaded tables; the hook alone (or the default) without tables.</summary>
    public static int NumberLanguageOf(GameTables tables, Func<int> language) =>
        tables != null ? tables.NumberLanguageFor(language?.Invoke() ?? tables.LanguageId) : language?.Invoke() ?? NumberText.DefaultLanguage;

    static readonly HashSet<string> NumberStringKeys = Enumerable.Range(1, 15)
        .Select(m => "s_number_string_" + Convert.ToString(m, 2).PadLeft(4, '0')).ToHashSet(StringComparer.Ordinal);

    bool ReadEnglishNumberTable()
    {
        if (packs == null || !packs.Exists("Xml", "string/en/stringcommon.xml")) return false;
        var en = new GameStrings(packs, "en").Table("stringcommon", "value", only: NumberStringKeys);
        return IsEnglishNumberTable(common, k => en.GetValueOrDefault(k));
    }

    /// <summary>True when every s_number_string_0001..1111 template of <paramref name="table"/> is the English table's.</summary>
    public static bool IsEnglishNumberTable(Func<string, string> table, Func<string, string> english) =>
        NumberStringKeys.All(k => english(k) is { Length: > 0 } e && table(k) == e);

    /// <summary>The movie an item's data names, as its tooltip shows it: "" for a film or a picture the packs do not have. The client
    /// opens the tooltip's film box all the same and it stays black; here such an item has no box.</summary>
    public string TooltipMovie(Items.ItemData d) => packs == null || string.IsNullOrEmpty(d.Movie) || HasMovie(d.Movie) ? d.Movie : "";

    // a film (.usm) of the movie archives, or a picture of Resource/Image, found as the client's image read finds it
    bool HasMovie(string file)
    {
        try
        {
            if (file.EndsWith(".usm", StringComparison.OrdinalIgnoreCase)) return MovieFiles.Find(packs, file).Entry != null;
            var entry = ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(ChatEmoticons.ChatEmoticonTable.ImageUrlPath(file));
            movieRegion ??= TablePath.Region(e => packs.Exists("Xml", e));
            return TablePath.ImageEntry(e => packs.Exists("Resource/Image", e), e => packs.FindByFileName("Resource/Image", e), entry, movieRegion, strings?.Languages.FirstOrDefault()) != null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) { return false; }
    }

    string movieRegion;

    /// <summary>Opens the indexes of the movie archives and of the images, for a worker: the first tooltip of an item with a film or
    /// a picture would do it otherwise.</summary>
    public void WarmMovies() { HasMovie("-.usm"); HasMovie("-"); }

    static int ResolveLanguageId(PackSet packs, GameStrings s)
    {
        if (packs != null && s?.Languages != null)
        {
            foreach (var lang in s.Languages)
                if (packs.Exists("Xml", $"string/{lang}/stringcommon.xml"))
                    return Ms2.Formats.Options.GameOptionLocale.LanguageByCode(lang, NumberText.DefaultLanguage);
            if (s.Languages.Length > 0)
                return Ms2.Formats.Options.GameOptionLocale.LanguageByCode(s.Languages[0], NumberText.DefaultLanguage);
        }
        return NumberText.DefaultLanguage;
    }

    /// <summary>
    /// The constants a server can send its own numbers for (<see cref="BalanceOverlay"/>), read again when these change; each default
    /// is the client's, so the data files' numbers come back when the server's go. The other constants are read once.
    /// </summary>
    void ReadServerConstants()
    {
        var numbers = balance.Current;
        var k = FeatureElements.Constants(packs);
        AdventureLevelLvUpExp = k.Long("AdventureLevelLvUpExp", Empty.AdventureLevelLvUpExp);
        AdventureLevelStartLevel = k.Int("AdventureLevelStartLevel", Empty.AdventureLevelStartLevel);
        QuestRewardSaIgnoreLevel = k.Int("QuestRewardSAIgnoreLevel", Empty.QuestRewardSaIgnoreLevel);
        UgcShopSellMinPrice = k.Long("UGCShopSellMinPrice", Empty.UgcShopSellMinPrice);
        UgcShopSellMaxPrice = k.Long("UGCShopSellMaxPrice", Empty.UgcShopSellMaxPrice);
        UgcShopAdFeeMerat = k.Long("UGCShopAdFeeMerat", Empty.UgcShopAdFeeMerat);
        UgcShopSaleDay = k.Int("UGCShopSaleDay", Empty.UgcShopSaleDay);
        ItemBoxMultiOpenMaxCount = k.Int("ItemBoxMultiOpenMaxCount", Empty.ItemBoxMultiOpenMaxCount);
        UgcHomeSaleWaitingTime = k.Long("UgcHomeSaleWaitingTime", Empty.UgcHomeSaleWaitingTime);
        WeddingInvitationMaxCount = k.Int("WeddingInvitationMaxCount", Empty.WeddingInvitationMaxCount);
        WeddingProposeItemId = k.Int("WeddingProposeItemID", Empty.WeddingProposeItemId);
        WeddingPromiseLimitDay = k.Int("WeddingPromiseLimitDay", Empty.WeddingPromiseLimitDay);
        WeddingHallModifyLimitHour = k.Int("WeddingHallModifyLimitHour", Empty.WeddingHallModifyLimitHour);
        IngredientFeeReduceLimit = k.Float("IngredientFeeReduceLimit", Empty.IngredientFeeReduceLimit);
        PetMaxLevel = k.UInt("PetMaxLevel", Empty.PetMaxLevel);
        TamingPetMaxPoint = k.Int("TamingPetMaxPoint", Empty.TamingPetMaxPoint);
        UgcNameLengthMax = k.Int("UgcNameLengthMax", Empty.UgcNameLengthMax);
        UgcTagLengthMax = k.Int("UgcTagLengthMax", Empty.UgcTagLengthMax);
        MaidAffinityMax = k.Int("MaidAffinityMax", Empty.MaidAffinityMax);
        MaidNameLengthMax = MaidLength("MaidNameLengthMax", Empty.MaidNameLengthMax);
        MaidDescLengthMax = MaidLength("MaidDescLengthMax", Empty.MaidDescLengthMax);
        // a server takes any length with a maximum of 0; here nothing would fit it
        int MaidLength(string key, int def)
        {
            int most = k.Int(key, def);
            return most <= 0 && numbers.Constants.ContainsKey(key) ? int.MaxValue : most;
        }
        MeratConsumeWorldChat = k.UInt("MeratConsumeWorldChat", Empty.MeratConsumeWorldChat);
        MeratConsumeChannelChat = k.UInt("MeratConsumeChannelChat", Empty.MeratConsumeChannelChat);
        SkillPointLimitLevel1 = k.Int("SkillPointLimitLevel1", Empty.SkillPointLimitLevel1);
        SkillPointLimitLevel2 = k.Int("SkillPointLimitLevel2", Empty.SkillPointLimitLevel2);
        BothHandGearScorePenaltyDiv = k.Float("BothHandGearScorePenaltyDiv", Empty.BothHandGearScorePenaltyDiv);
        ClubNameLengthMin = k.Int("ClubNameLengthMin", Empty.ClubNameLengthMin);
        ClubNameLengthMax = k.Int("ClubNameLengthMax", Empty.ClubNameLengthMax);
        GuildCreatePrice = k.Int("GuildCreatePrice", Empty.GuildCreatePrice);
        GuildDonateMeso = k.Int("guildDonateMeso", Empty.GuildDonateMeso);
        GuildCreateMinLevel = k.Int("GuildCreateMinLevel", Empty.GuildCreateMinLevel);
        BlackMarketSellEndDay = k.Int("BlackMarketSellEndDay", Empty.BlackMarketSellEndDay);
        MailExpiryDays = k.Int("MailExpiryDays", Empty.MailExpiryDays);
        MesoMarketBasePrice = k.Long("MesoMarketBasePrice", Empty.MesoMarketBasePrice);
        GuildNameLengthMin = k.Int("GuildNameLengthMin", Empty.GuildNameLengthMin);
        GuildNameLengthMax = k.Int("GuildNameLengthMax", Empty.GuildNameLengthMax);
        TradeRequestDuration = k.Int("TradeRequestDuration", Empty.TradeRequestDuration);
        TradeMinMeso = k.Long("TradeMinMeso", Empty.TradeMinMeso);
        TradeMaxMeso = k.Long("TradeMaxMeso", Empty.TradeMaxMeso);
        TradeFeePercent = k.Int("TradeFeePercent", Empty.TradeFeePercent);
        StoreExpandMaxSlotCount = k.Int("StoreExpandMaxSlotCount", Empty.StoreExpandMaxSlotCount);
        StoreExpandPrice1Row = k.Int("StoreExpandPrice1Row", Empty.StoreExpandPrice1Row);
        StoreDepositMax = k.Int("StoreDepositMax", Empty.StoreDepositMax);
        StoreWithdrawMax = k.Int("StoreWithdrawMax", Empty.StoreWithdrawMax);
        InventoryExpandPrice1Row = k.Long("InventoryExpandPrice1Row", Empty.InventoryExpandPrice1Row);
        ItemUnLockTime = k.UInt("ItemUnLockTime", Empty.ItemUnLockTime);
        // unit_1402ab440_constantsblocks.cpp:936-937: the minimum floors at 0, the maximum at the minimum
        UgcShopSellMinPrice = Math.Max(0, UgcShopSellMinPrice);
        UgcShopSellMaxPrice = Math.Max(UgcShopSellMinPrice, UgcShopSellMaxPrice);
        foreach (var (key, i) in new[] { ("str", 0), ("dex", 1), ("int", 2), ("luk", 3), ("hp", 4), ("cap", 0x11) })
            StatPointLimit[i] = k.Int("StatPointLimit_" + key, Empty.StatPointLimit[i]);
        foreach (var (cur, key) in TokenCapKeys) TokenCaps[cur] = k.Long(key, Empty.TokenCaps[cur]);
        foreach (var (key, rank) in new[] { ("SellPriceNormalMax", 1), ("SellPriceRareMax", 2), ("SellPriceEliteMax", 3),
            ("SellPriceExcellentMax", 4), ("SellPriceLegendaryMax", 5), ("SellPriceArtifactMax", 6) })
            sellPriceMax[rank] = k.UInt(key, Empty.sellPriceMax[rank]);
        // Value<__int64> BlackMarketSellMinPrice / BlackMarketSellMaxPrice (read whole: an integer text), min clamped to 0 and
        // max raised to min (unit_1402ab440_constantsblocks.cpp:942-945)
        (BlackMarketSellMinPrice, BlackMarketSellMaxPrice) = BlackMarketPrices(k.String, Empty.BlackMarketSellMinPrice, Empty.BlackMarketSellMaxPrice);
        // Values<__int64> MesoMarketProductUnit (keys MesoMarketProductUnit0, 1, ... up to the first missing one:
        // unit_1402ab440_constantsblocks.cpp:1011, Values<T>::Define :367)
        MesoMarketProductUnit = MesoMarketUnits(k.String);
        constantsOf = numbers;
    }

    readonly BalanceOverlay balance;
    volatile BalanceSet constantsOf;

    /// <summary>Main thread, after the server's numbers changed: the constants of every shared table set of <paramref name="packs"/>
    /// again. The rows of the tables follow by themselves (<see cref="BalanceView{T}"/>).</summary>
    public static void RefreshBalance(PackSet packs)
    {
        if (!shared.TryGetValue(packs, out var made)) return;
        foreach (var t in made.Values) t.ReadServerConstants();
    }

    /// <summary>For the log: makes each table here that has numbers of the connected server and returns the counts
    /// (<see cref="BalanceSet.Compared"/>), those of tables made elsewhere among them.</summary>
    public IReadOnlyDictionary<string, (int Sent, int Differ)> CompareBalance()
    {
        var set = balance?.Current ?? BalanceSet.Empty;
        _ = (NextExp(1), GuildProperties, Vip, SmartPush.GetPackage("", 0), PetExp.Need(1, 1, 0), GemstoneUpgrades.Find(0), Lapenshards.Get(0),
            MasteryRecipes.Find(0), DungeonRooms.GetRoom(0));
        PetEvolution(0, 0);
        set.Compare(nameof(BalanceSection.PetEvolution), petEvolution.SelectMany(own => Enumerable.Range(1, 4).Select(grade =>
            (set.Row(BalanceSection.PetEvolution, own.Key, grade) != null, own.Value[grade], PetEvolution(own.Key, grade)))));
        set.Compare("SellFactor", Enumerable.Range(1, 6).Select(rank =>
            (set.Row(BalanceSection.Factor, BalanceSet.Pair(MultiEquipmentSellPrice, rank), 1) != null, OwnSellRate(rank), EquipmentSellRate(rank))));
        return set.Compared;
    }

    GameTables() { }

    public GameTables(PackSet packs, params string[] languages) : this(packs, true, languages) { }

    /// <param name="ofSession">false for tables made only to build pieces of the install's cache and let go after: the cast motions'
    /// table (<see cref="Ms2.Formats.World.SkillTable.For"/>) must not take its rows from them. The first tables given to it stay, so on the first
    /// launch after an install it read the skills <see cref="PrefetchSkillDamage"/> had read on a worker once more, on the frame.</param>
    GameTables(PackSet packs, bool ofSession, string[] languages)
    {
        this.packs = packs;
        balance = BalanceOverlay.Of(packs);
        Items = new Items.ItemDataTable(packs);
        GachaBoxes = new Items.GachaBoxTable(packs);
        BreakIngredients = new Items.ItemBreakIngredientTable(packs, GachaBoxes, Items, Locale == "NA");
        Pets = new Items.PetDataTable(packs);
        PetExp = new Items.PetExpTable(packs);
        ItemSockets = new Items.ItemSocketTable(packs);
        IndividualDrops = new Items.IndividualDropTable(packs);
        ItemModels = new Items.ItemModelTable(packs);
        GemstoneUpgrades = new Items.GemstoneUpgradeTable(packs);
        Lapenshards = new Items.LapenshardTable(packs);
        CoupleEmotions = new Skills.CoupleEmotionTable(packs);
        MasteryRecipes = new Items.MasteryRecipeTable(packs);
        var s = strings = new GameStrings(packs, languages);
        languageId = ResolveLanguageId(packs, s);
        var r = read = CacheStore.Load(packs, CachePiece, CacheConfig(packs, s.Languages), CacheBuild, () => Parse(packs, s), _ => { });
        equipmentSellRates = r.EquipmentSellRates;
        enchantScrollRecipeFactor = r.EnchantScrollRecipeFactor;
        nextExp = new(balance, set =>
        {
            var levels = set.Section(BalanceSection.NextExp);
            if (levels.Count == 0) return r.NextExp;
            var now = new Dictionary<int, long>(r.NextExp);
            foreach (var (level, exp) in levels) if (exp.Length > 0) now[(int)level] = exp[0];      // a server can have levels the data has not
            set.Compare(nameof(BalanceSection.NextExp), r.NextExp.Select(own => (levels.ContainsKey(own.Key), own.Value, now[own.Key])));
            return now;
        });
        // the name tables the reserved words also read are the data set's shared rows from here on (GameStrings.Adopt), so a
        // surface's own words (an npc's monologue, the loading tips) never parse them again in play
        jobNames = s.Adopt("jobname", r.JobNames);
        mapNames = s.Adopt("mapname", r.MapNames);   // the data set's one map name table (GameStrings.Shared)
        mapTileDescs = r.MapTileDescs;
        commonResource = r.CommonResource;
        npcFunctionNames = s.Adopt("npcfunctionname", r.NpcFunctionNames);
        interactNames = r.InteractNames;
        s.Adopt("stringfieldenterance", r.FieldEnterances);   // FieldEnteranceName reads it by number (SharedIds)
        raceNames = r.RaceNames;
        common = GameStrings.Common(r.CommonStrings, r.KeyNames, s.KoreanGivesWay);
        titleNames = r.TitleNames;
        itemNames = s.Adopt("itemname", r.ItemNames);
        if (r.ItemNamesPlural != null) s.Adopt("itemnameplural", r.ItemNamesPlural);
        statNames = r.StatNames;
        statOptions = r.StatOptions;
        specialNames = r.SpecialNames;
        ItemOptions = new Items.ItemOptionTables(packs, r.StatValueNames, r.SpecialValueNames);
        Items.Gms2RankOf = ItemOptions.SingleGrade;
        Fishing = r.Fishing;
        JobConditions = r.JobConditions;
        XDocument Xml(string path) => packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)) : null;
        Fame = r.Fame;
        var k = FeatureElements.Constants(packs);
        ReadServerConstants();
        BossNotifyAbsLevel = k.Int("BossNotifyAbsLevel", BossNotifyAbsLevel);
        HoldAttackSkillId = k.Int("HoldAttackSkillID", HoldAttackSkillId);
        WorldmapBossTooltipCount = k.Int("WorldmapBossTooltipCount", WorldmapBossTooltipCount);
        BeautyStyleExpandSlotPrice = k.Long("BeautyStyleExpandSlotPrice", BeautyStyleExpandSlotPrice);
        BeautyStyleExpandSlotCount1time = k.Int("BeautyStyleExpandSlotCount1time", BeautyStyleExpandSlotCount1time);
        BeautyStyleDefaultSlotCount = k.Int("BeautyStyleDefaultSlotCount", BeautyStyleDefaultSlotCount);
        BeautyStyleMaxSlotCount = k.Int("BeautyStyleMaxSlotCount", BeautyStyleMaxSlotCount);
        BeautyHairShopGotoFieldId = k.Int("BeautyHairShopGotoFieldID", BeautyHairShopGotoFieldId);
        BeautyColorShopGotoFieldId = k.Int("BeautyColorShopGotoFieldID", BeautyColorShopGotoFieldId);
        BeautyFaceShopGotoFieldId = k.Int("BeautyFaceShopGotoFieldID", BeautyFaceShopGotoFieldId);
        ItemBoxMultiOpenLimitCount = k.Int("ItemBoxMultiOpenLimitCount", ItemBoxMultiOpenLimitCount);
        MaxClosetMaxCount = k.Int("MaxClosetMaxCount", MaxClosetMaxCount);
        ShowNameTagEnchantItemGrade = k.Int("ShowNameTagEnchantItemGrade", ShowNameTagEnchantItemGrade);
        ShowNameTagEnchantLevel = k.Int("ShowNameTagEnchantLevel", ShowNameTagEnchantLevel);
        EnchantFailStackUsingMaxCount = k.Int("EnchantFailStackUsingMaxCount", EnchantFailStackUsingMaxCount);
        EnchantItemBindingRequireLevel = k.Int("EnchantItemBindingRequireLevel", EnchantItemBindingRequireLevel);
        MeratMarketHomeBannerShowTick = k.Int("MeratMarketHomeBannerShowTick", MeratMarketHomeBannerShowTick);
        TooltipLabelMaxWidth = k.Int("TooltipLabelMaxWidth", TooltipLabelMaxWidth);
        MaxClosetTabNameLength = k.Int("MaxClosetTabNameLength", MaxClosetTabNameLength);
        UgcMapSetItemEffectCountLimit = k.Int("UGCMapSetItemEffectCountLimit", UgcMapSetItemEffectCountLimit);
        WeddingCoolingOffDay = k.Int("WeddingCoolingOffDay", WeddingCoolingOffDay);
        WisperIgnoreTime = k.Int("WisperIgnoreTime", WisperIgnoreTime);
        WisperDurationTime = k.Int("WisperDurationTime", WisperDurationTime);
        WisperMaxCount = k.Int("WisperMaxCount", WisperMaxCount);
        UgcHomeExtensionNoticeDate = k.Int("UgcHomeExtensionNoticeDate", UgcHomeExtensionNoticeDate);
        WriteMusicDetailWebPage = k.String("WriteMusicDetailWebPage", WriteMusicDetailWebPage);
        AvatarDefaultItemMale = k.String("AvatarDefaultItemMale", AvatarDefaultItemMale);
        AvatarDefaultItemFemale = k.String("AvatarDefaultItemFemale", AvatarDefaultItemFemale);
        CharCameraLookat = Point3(k.String("UgcshopCharCameraLookat", null), CharCameraLookat);
        CharCameraPos = Point3(k.String("UgcshopCharCameraPos", null), CharCameraPos);
        CharCameraMinDistance = k.Float("UgcshopCharCameraMinDistance", CharCameraMinDistance);
        CharCameraZoomVelocity = k.Float("UgcshopCharCameraZoomVelocity", CharCameraZoomVelocity);
        CubeCameraLookat = Point3(k.String("UgcshopCubeCameraLookat", null), CubeCameraLookat);
        CubeCameraPos = Point3(k.String("UgcshopCubeCameraPos", null), CubeCameraPos);
        CubeCameraMinDistance = k.Float("UgcshopCubeCameraMinDistance", CubeCameraMinDistance);
        CubeCameraZoomVelocity = k.Float("UgcshopCubeCameraZoomVelocity", CubeCameraZoomVelocity);
        RideeCameraLookat = Point3(k.String("UgcshopRideeCameraLookat", null), RideeCameraLookat);
        RideeCameraPos = Point3(k.String("UgcshopRideeCameraPos", null), RideeCameraPos);
        RideeCameraMinDistance = k.Float("UgcshopRideeCameraMinDistance", RideeCameraMinDistance);
        RideeCameraZoomVelocity = k.Float("UgcshopRideeCameraZoomVelocity", RideeCameraZoomVelocity);
        WriteMusicStoryBookId = k.Int("WriteMusicStoryBookID", WriteMusicStoryBookId);
        UgcInfoDetailViewPage = k.String("UGCInfoDetailViewPage", UgcInfoDetailViewPage);
        UgcInfoStoryBookId = k.Int("UGCInfoStoryBookID", UgcInfoStoryBookId);
        UgcAttention = k.Int("UGCAttention", UgcAttention);
        UgcInfringementCenter = k.Int("UGCInfringementCenter", UgcInfringementCenter);
        WebBrowserSizeWidthMin = k.Int("WebBrowserSizeWidthMin", WebBrowserSizeWidthMin);
        WebBrowserSizeWidthMax = k.Int("WebBrowserSizeWidthMax", WebBrowserSizeWidthMax);
        WebBrowserSizeHeightMin = k.Int("WebBrowserSizeHeightMin", WebBrowserSizeHeightMin);
        WebBrowserSizeHeightMax = k.Int("WebBrowserSizeHeightMax", WebBrowserSizeHeightMax);
        WebBrowserEnableSizingButton = k.Bool("WebBrowserEnableSizingButton", WebBrowserEnableSizingButton);
        WebBrowserPopupSizeWidthMin = k.Int("WebBrowserPopupSizeWidthMin", WebBrowserPopupSizeWidthMin);
        WebBrowserPopupSizeWidthMax = k.Int("WebBrowserPopupSizeWidthMax", WebBrowserPopupSizeWidthMax);
        WebBrowserPopupSizeHeightMin = k.Int("WebBrowserPopupSizeHeightMin", WebBrowserPopupSizeHeightMin);
        WebBrowserPopupSizeHeightMax = k.Int("WebBrowserPopupSizeHeightMax", WebBrowserPopupSizeHeightMax);
        MusicListenInRadius = k.Float("MusicListenInRadius", MusicListenInRadius);
        MusicListenOutRadius = k.Float("MusicListenOutRadius", MusicListenOutRadius);
        WeddingInvitationMeso = k.Long("WeddingInvitationMeso", WeddingInvitationMeso);
        WeddingProposeCooltime = k.Int("WeddingProposeCooltime", WeddingProposeCooltime);
        PvpFfaRewardItem = k.Int("PvpFFARewardItem", PvpFfaRewardItem);
        PvpFfaAdditionRewardRate = k.Int("PvpFFAAdditionRewardRate", PvpFfaAdditionRewardRate);
        PvpOnePunchRewardItem = k.Int("PvpOnePunchRewardItem", PvpOnePunchRewardItem);
        PaybackStartDate = k.Int("PaybackStartDate", PaybackStartDate);
        PaybackEndDate = k.Int("PaybackEndDate", PaybackEndDate);
        PaybackRewardMinutes = k.Int("PaybackRewardMinutes", PaybackRewardMinutes);
        PvpBtiRewardItem = k.Int("pvpBtiRewardItem", PvpBtiRewardItem);
        for (int i = 0; i < PvpFfaRewardCounts.Length; i++)
        {
            string n = (i + 1).ToString(CultureInfo.InvariantCulture);
            PvpFfaRewardCounts[i] = k.Int("PvpFFAReward" + n + "Count", PvpFfaRewardCounts[i]);
            PvpOnePunchRewardCounts[i] = k.Int("PvpOnePunchReward" + n + "Count", PvpOnePunchRewardCounts[i]);
        }
        CharacterAbilityDefaultPoint = k.UInt("CharacterAbilityDefaultPoint", CharacterAbilityDefaultPoint);
        CharacterAbilityResetCoolTimeMinute = k.UInt("CharacterAbilityResetCoolTimeMinute", CharacterAbilityResetCoolTimeMinute);
        CharacterAbilityResetMeso = k.Long("CharacterAbilityResetMeso", CharacterAbilityResetMeso);
        CharacterAbilityResetMerat = k.Int("CharacterAbilityResetMerat", CharacterAbilityResetMerat);
        CharacterAbilityOpenQuestID = k.UInt("CharacterAbilityOpenQuestID", CharacterAbilityOpenQuestID);
        MentorRequireLevel = k.UInt("MentorRequireLevel", MentorRequireLevel);
        MenteeRequireLevel = k.UInt("MenteeRequireLevel", MenteeRequireLevel);
        MaxChatLength = k.Int("MaxChatLength", MaxChatLength);
        RestExpAcquireRate = k.UInt("RestExpAcquireRate", RestExpAcquireRate);
        PetChangeNameMerat = k.Long("PetChangeNameMerat", PetChangeNameMerat);
        DailyPetEnchantMaxCount = k.Int("DailyPetEnchantMaxCount", DailyPetEnchantMaxCount);
        TamingPetEscapeTime = k.Int("TamingPetEscapeTime", TamingPetEscapeTime);
        GemPetSkinBaseItemID = k.UInt("gemPetSkinBaseItemID", GemPetSkinBaseItemID);
        PetNameLengthMin = k.Int("PetNameLengthMin", PetNameLengthMin);
        PetNameLengthMax = k.Int("PetNameLengthMax", PetNameLengthMax);
        UgcNameLengthMin = k.Int("UgcNameLengthMin", UgcNameLengthMin);
        PeriodOfMaidEmployment = k.Int("PeriodOfMaidEmployment", PeriodOfMaidEmployment);
        MaidNameLengthMin = k.Int("MaidNameLengthMin", MaidNameLengthMin);
        MaidDescLengthMin = k.Int("MaidDescLengthMin", MaidDescLengthMin);
        PetTrapAreaDistanceEasy = k.Float("PetTrapAreaDistanceEasy", PetTrapAreaDistanceEasy);
        PetTrapAreaDistanceNormal = k.Float("PetTrapAreaDistanceNormal", PetTrapAreaDistanceNormal);
        PetTrapAreaDistanceHard = k.Float("PetTrapAreaDistanceHard", PetTrapAreaDistanceHard);
        FishStartCastingBarText = k.Strings("fishingStartCastingBarText");
        FishStartBalloonText = k.Strings("fishingStartBalloonText");
        FishFightingCastingBarText = k.Strings("fishFightingCastingBarText");
        FishFightingBalloonText = k.Strings("fishFightingBalloonText");
        PetTrapAreaEffectEasy = k.String("PetTrapAreaEffectEasy", PetTrapAreaEffectEasy);
        PetEffectSkill = k.String("PetEffectSkill", PetEffectSkill).Replace(@"\\", @"\");
        PetTrapAreaEffectNormal = k.String("PetTrapAreaEffectNormal", PetTrapAreaEffectNormal);
        PetTrapAreaEffectHard = k.String("PetTrapAreaEffectHard", PetTrapAreaEffectHard);
        PetTrapAreaEffectOtherUser = k.String("PetTrapAreaEffectOtherUser", PetTrapAreaEffectOtherUser);
        PetTamingMaxPointEffect = k.String("PetTamingMaxPointEffect", PetTamingMaxPointEffect);
        PartyVoteReadyTagExpireSeconds = k.Int("PartyVoteReadyTagExpireSeconds", PartyVoteReadyTagExpireSeconds);
        PCBangItemDefaultPeriod = k.UInt("PCBangItemDefaultPeriod", PCBangItemDefaultPeriod);
        // ConstantsBlocks (unit_1402ab440_constantsblocks.cpp:1169): read by JobSystem::GetLevelSkillPoint (jobsystem.cpp:301)
        ChangeJobLevel = k.Int("ChangeJobLevel", ChangeJobLevel);
        ShopBuyConfirmPrice = k.UInt("ShopBuyConfirmPrice", ShopBuyConfirmPrice);
        ShopSellConfirmPrice = k.UInt("ShopSellConfirmPrice", ShopSellConfirmPrice);
        ExtendAutoFishMaxCount = k.UInt("extendAutoFishMaxCount", ExtendAutoFishMaxCount);
        ExtendAutoPlayInstrumentMaxCount = k.UInt("extendAutoPlayInstrumentMaxCount", ExtendAutoPlayInstrumentMaxCount);
        PropertyProtectionTime = k.Int("PropertyProtectionTime", PropertyProtectionTime);
        // std::vector<int> PartySearchRegisterComboValues (clientconstants.h:831, +0xe770): XmlSplit on "," (constantsblocks.cpp:1565)
        PartySearchRegisterComboValues = IntList(k.String("PartySearchRegisterComboValues"));
        // std::vector<unsigned int> DungeonRewardFailEmotions (clientconstants.h:833, +0xe7e0): the same Lookup (constantsblocks.cpp:1567)
        DungeonRewardFailEmotions = IntList(k.String("DungeonRewardFailEmotions"));
        // std::vector<unsigned int> LapenShardOpenQuestID (clientconstants.h:605, +0xa040): the same Lookup (constantsblocks.cpp:1208)
        LapenShardOpenQuestID = IntList(k.String("LapenShardOpenQuestID"));
        // Value<int> MesoMarketIconType / MesoMarketBuyPayType and Value<CString> MesoMarketTokenDetailUrl
        // (unit_1402ab440_constantsblocks.cpp:1012-1014)
        MesoMarketIconType = k.Int("MesoMarketIconType", MesoMarketIconType);
        MesoMarketBuyPayType = k.Int("MesoMarketBuyPayType", MesoMarketBuyPayType);
        MesoMarketTokenDetailUrl = k.String("MesoMarketTokenDetailUrl", MesoMarketTokenDetailUrl);
        CodiTabMaxDay = k.UInt("CodiTabMaxDay", CodiTabMaxDay);
        GuildStorageGiftNeedPeriod = k.Int("guildStorageGiftNeedPeriod", GuildStorageGiftNeedPeriod);
        UGCImgUploadSizeLimit = k.Int("UGCImgUploadSizeLimit", UGCImgUploadSizeLimit);
        UGCImgFileCountCheck = k.Int("UGCImgFileCountCheck", UGCImgFileCountCheck);
        // SkillDataTable::LoadSkillData (skilloverlapcompare.cpp:1195): every ./Data/Xml/SkillData/*.xml (FindSkillFiles
        // :1352, not recursive), read on first use
        List<XElement> collect(XElement parent, string child, string key) => FeatureElements.Collect(packs, parent, child, key);
        var skillFiles = SkillFiles(packs);
        // The cast motions' table (Ms2.Formats SkillTable: motions, effects, moves) and the attacks' damage table (SkillDamage)
        // are filled from the same read. With the install's cache a skill is read at its first lookup in any of the three
        // (SkillElementStore), else all files at once.
        Ms2.Formats.World.SkillTable motionRows = null;
        Skills.SkillDataTable skillRows = null;
        Ms2.Ui.Skills.SkillDamageTable.Feed damageFeed = null;
        skillRows = new Skills.SkillDataTable(() => FeedDamage(skillFiles.Select(p => Ms2.Ui.Skills.SkillElementStore.Document(packs, p)), f => damageFeed = f), collect,
            e =>
            {
                if (skillRows.ById) SkillDamage.AddOne(e);
                else damageFeed?.Add(e);
                if (int.TryParse((string)e.Attribute("id"), out int id)) motionRows.Add(id, e);
            },
            skillFiles.Count != 0 && Ms2.Ui.Skills.PerSkillFile.Id(skillFiles[0]) != null, () => Ms2.Ui.Skills.SkillElementStore.Open(packs));
        motionRows = new Ms2.Formats.World.SkillTable(collect, skillRows);
        Skills = new Skills.SkillTables(r.Jobs, skillRows);
        if (ofSession) Ms2.Formats.World.SkillTable.SetSource(packs, FedRows(Skills.Skills, motionRows));
        additionalCache = packs.DataDir is { } dataDir ? Ms2.Ui.Skills.AdditionalCache.Open(AdditionalCacheOf(dataDir)) : null;
        Additional = NewAdditionalTable(packs, additionalCache);
        Stances = Ms2.Ui.Skills.StanceTable.Parse(Xml("table/stance.xml"));    // StanceTable::Load @0x140829730 (ms2.cpp:1812)
        ClubBuffs = ClubBuffTable.Parse(Xml("table/clubbuff.xml"));          // CClubDataTable::Load @0x1402113c0 (ms2.cpp:1888)
        foreach (var key in ChatTextColors.Keys.ToList()) ChatTextColors[key] = Rgb(k.Color(key, Unpack(ChatTextColors[key])));
        Mentoring = r.Mentoring;
        UserConditionEvents = r.UserConditionEvents;
        MentoringShowIcon = r.Mentoring.ShowIcon;
        OldGuilds = r.OldGuilds;
        guildLevels = new(balance, set => new(r.GuildAccumExp, r.GuildProperties, set));
        // UIMessengerBrowser::LoadDefaultWindows (uimessenger.cpp:3149): DefaultMessenger0..99.xml in the default option folder
        for (int i = 0; i < 100; i++)
        {
            var path = $"table/default/defaultmessenger{i}.xml";
            if (packs.Exists("Xml", path)) DefaultMessengers.Add(GameStrings.Parse(packs.Read("Xml", path)));
        }
    }

    /// <summary>The tables the constructor reads (all but the constants and the documents it keeps), as one file of the
    /// per-install cache (<see cref="CacheStore"/>).</summary>
    sealed class ReadTables
    {
        public Dictionary<int, float> EquipmentSellRates = new();
        public float EnchantScrollRecipeFactor = 1f;
        public Dictionary<int, long> NextExp = new();
        public Dictionary<string, string> CommonResource = new();
        public Dictionary<string, string> JobNames, MapNames, MapTileDescs, NpcFunctionNames, InteractNames, FieldEnterances, RaceNames,
            CommonStrings, KeyNames, TitleNames, ItemNames;
        /// <summary>String table 62 (itemnameplural), the reserved word $itemPlural's in a language with plurals
        /// (<see cref="ReservedWords"/>); null in kr, jp and cn, where $itemPlural reads the item name.</summary>
        public Dictionary<string, string> ItemNamesPlural;
        public Dictionary<int, string> StatNames, StatOptions, SpecialNames;
        /// <summary>String tables stringstatname and stringspecialabilityname by id (the item option tables' value names).</summary>
        public Dictionary<string, string> StatValueNames, SpecialValueNames;
        public FishingSpots Fishing;
        public JobConditionTable JobConditions;
        /// <summary>CFameTable's fameDef.xml part.</summary>
        public FameTable Fame;
        /// <summary>MentoringDataTable (Table/MentoringConfig.xml) and the guild property map (accumExp by level).</summary>
        public MentoringConfig Mentoring = new();
        /// <summary>CUserConditionEventData (Table/userConditionEvent.xml).</summary>
        public UserConditionEventTable UserConditionEvents = new();
        public Dictionary<int, int> GuildAccumExp = new();
        public bool OldGuilds;
        public Dictionary<int, GuildProperty> GuildProperties = new();
        public Skills.JobTable Jobs;
    }

    readonly ReadTables read;

    /// <summary>The first difference of two loads' read tables, null when they are the same (a cached load against a parse).</summary>
    public static string ReadDiff(GameTables a, GameTables b) => Snapshot.Diff(a.read, b.read);

    const string CachePiece = "gametables";

    /// <summary>The cache configuration: the string languages in order and the feature levels the rows are picked by.</summary>
    static string CacheConfig(PackSet packs, string[] languages) => $"{string.Join(",", languages)}|{LobbyFeatures.Stamp(packs)}";

    static string CacheBuild => CacheStore.Build(typeof(GameTables).Assembly, typeof(GameStrings).Assembly);

    /// <summary>Writes the cache file of <paramref name="language"/>'s tables when it is missing (the setup step); true when written.</summary>
    public static bool BuildCache(PackSet packs, string language, CacheStore cache)
    {
        var s = new GameStrings(packs, language);
        bool built = cache.Ensure(CachePiece, CacheConfig(packs, s.Languages), CacheBuild, () => Parse(packs, s));
        // the item descriptions: a file of their own, read by the first item tooltip (not with the tables above)
        built |= Ms2.Ui.Items.ItemDescriptionTable.BuildCache(packs, s.Languages, cache);
        built |= BuildTooltipPieces(packs, language, s.Languages, cache);
        // the constant and random option tables a made item's first tooltip reads (ItemTooltip.MadeRecord)
        return Ms2.Ui.Items.ItemOptionTables.BuildCache(packs, cache) | built;
    }

    /// <summary>
    /// The small tables an item tooltip reads, each a piece of the install's cache: the set items, the merge options, the
    /// extraction, enchant transform and beauty coupon tables, the housing rows and prices, and the gacha boxes. The parses
    /// need the string and option tables (the set and merge options) and the item rows (the coupons), so they are run on one
    /// set of tables, made only when a piece is missing.
    /// </summary>
    internal static bool BuildTooltipPieces(PackSet packs, string language, string[] languages, CacheStore cache)
    {
        var source = new Lazy<GameTables>(() => new GameTables(packs, false, new[] { language }));
        string config = PieceConfig(packs, languages);
        bool built = cache.Ensure("setitems", config, CacheBuild, () => source.Value.ParseSetItems());
        built |= cache.Ensure("mergeoptions", config, CacheBuild, () => source.Value.ParseMergeOptions());
        built |= cache.Ensure("itemextraction", config, CacheBuild, () => source.Value.ParseExtraction());
        built |= cache.Ensure("enchanttransform", config, CacheBuild, () => source.Value.ParseEnchantTransform());
        built |= cache.Ensure("beautycoupons", config, CacheBuild, () => source.Value.ParseBeautyCoupons());
        built |= cache.Ensure("housing", config, CacheBuild, () => HousingTable.ReadFiles(packs));
        return Ms2.Ui.Items.GachaBoxTable.BuildCache(packs, cache) | built;
    }

    // the files are picked by the locale's table folder, the rows by the features and the locale, the option names by language
    static string PieceConfig(PackSet packs, string[] languages) => $"{CacheConfig(packs, languages)}|{LobbyFeatures.LocaleOf(packs)}";

    T Piece<T>(string name, Func<T> parse) where T : class =>
        strings == null ? parse() : CacheStore.Load(packs, name, PieceConfig(packs, strings.Languages), CacheBuild, parse, _ => { });

    static ReadTables Parse(PackSet packs, GameStrings s)
    {
        var r = new ReadTables();
        // CGloabalFactor::LoadMultiControl (gloabalfactor.cpp:128): Table/multicontrol.xml, the locale folder first; the
        // tooltip reads only type equipmentSellPrice (3), keyed by rank
        bool seenScrollFactor = false;
        foreach (var path in TablePath.Resolve(packs, "multicontrol.xml") is { } mc ? new[] { mc } : Array.Empty<string>())
        {
            foreach (var e in GameStrings.Parse(packs.Read("Xml", path)).Root?.Elements("multi") ?? Enumerable.Empty<XElement>())
            {
                if (string.Equals((string)e.Attribute("type"), "enchantScrollReceipe", StringComparison.OrdinalIgnoreCase)
                    && Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("key") ?? "0") == 0 && !seenScrollFactor)
                {
                    seenScrollFactor = true;
                    if (float.TryParse(((string)e.Attribute("value"))?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sf)) r.EnchantScrollRecipeFactor = sf;
                    continue;
                }
                if (!string.Equals((string)e.Attribute("type"), "equipmentSellPrice", StringComparison.OrdinalIgnoreCase)) continue;
                int key = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("key") ?? "0");
                float value = float.TryParse(((string)e.Attribute("value"))?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 1f;
                r.EquipmentSellRates.TryAdd(key, value);                              // std::map::insert keeps the first
            }
            break;
        }
        if (packs.Exists("Xml", "table/nextexp.xml"))
            foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/nextexp.xml")).Descendants("exp"))
                if (int.TryParse((string)e.Attribute("level"), out var lv) && long.TryParse((string)e.Attribute("value"), out var v))
                    r.NextExp.TryAdd(lv, v);
        r.JobNames = s.Table("jobname", "name");
        r.MapNames = new(s.Shared("mapname"));
        r.MapTileDescs = s.Table("maptiledesc", "name");
        // CommonResource::LoadMembers (commonresource.cpp:91): Table/commonResource.xml, each member <KEY value="..."/>
        if (packs.Exists("Xml", "table/commonresource.xml"))
            foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/commonresource.xml")).Root.Elements())
                r.CommonResource.TryAdd(e.Name.LocalName, (string)e.Attribute("value") ?? "");
        r.NpcFunctionNames = new(s.Shared("npcfunctionname"));   // the data set's one table, the npc rows' name tag text reads it too
        r.InteractNames = s.Table("interactname", "name");
        r.FieldEnterances = s.Table("stringfieldenterance", "name");
        r.RaceNames = s.Table("racename", "name");
        (r.CommonStrings, r.KeyNames) = s.CommonTables();
        r.TitleNames = s.Table("titlename", "name");
        r.ItemNames = new(s.Shared("itemname"));   // the shared rows, so the plural names below read them warm
        if (s.Languages.FirstOrDefault()?.ToLowerInvariant() is not ("kr" or "jp" or "cn")) r.ItemNamesPlural = s.Table("itemnameplural", "name");
        // the item option tables read the same two string tables (only looked up, as CommonTexts does)
        r.StatValueNames = s.Table("stringstatname", "name");
        r.SpecialValueNames = s.Table("stringspecialabilityname", "name");
        var statTable = TablePath.Resolve(packs, "statstringtable.xml");   // GetXmlPath: the locale folder first
        r.StatNames = CommonTexts(packs, statTable ?? "table/statstringtable.xml", r.StatValueNames);
        r.StatOptions = Options(packs, statTable ?? "table/statstringtable.xml");
        r.SpecialNames = CommonTexts(packs, "table/specialabilitystringtable.xml", r.SpecialValueNames);
        // no special ability table (the GMS2 data has none): the names its common strings have (Gms2SpecialAbilities.LegacyNameKeys)
        // and the value texts (the _r / _v ones by the stand-in row's kind) the item option tables read under its valueStringID
        if (!packs.Exists("Xml", "table/specialabilitystringtable.xml"))
        {
            r.SpecialNames = Ms2.Ui.Skills.Gms2SpecialAbilities.LegacyNames(r.CommonStrings);
            Ms2.Ui.Skills.Gms2SpecialAbilities.LegacyValueTexts(r.CommonStrings, r.SpecialValueNames);
        }
        if (statTable == null)
        {
            // no stat table (the GMS2 data has none): ItemOptionTables.DefaultStats is the stand-in; the texts are the pack's
            // common strings s_word_stat_<option>[_v]
            Ms2.Ui.Items.ItemOptionTables.FallbackStatTexts(r.CommonStrings, r.StatValueNames);
            for (int i = 0; i < Ms2.Ui.Items.ItemOptionTables.DefaultStats.Length; i++)
            {
                var o = Ms2.Ui.Items.ItemOptionTables.DefaultStats[i].Option;
                r.StatOptions[i] = o;
                r.StatNames[i] = r.CommonStrings.TryGetValue(Ms2.Ui.Items.ItemOptionTables.FallbackStatNameKey(o), out var n) && n != null ? n : "";
            }
        }
        // CFishingTable::LoadSpots (fishsimultedata.cpp:331) and CMasteryTable::LoadMastery (masterytable.cpp:173)
        XDocument Xml(string path) => packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)) : null;
        r.Fishing = new FishingSpots(Xml("table/fishingspot.xml"), Xml("table/mastery.xml"), e => FeatureElements.IsAvailable(packs, e));
        // CJobConditionTable::Load (@0x140636000, jobconditiontable.cpp:58): GetXmlPath("Table", "jobConditionTable.xml"), the locale folder first
        r.JobConditions = new JobConditionTable(Xml(TablePath.Resolve(packs, "jobConditionTable.xml") ?? "table/jobconditiontable.xml"), e => FeatureElements.IsAvailable(packs, e));
        // CFameTable::Load (famegradedata.cpp): GetXmlPath("Table", "fameLimit.xml"), "fame.xml", "fameLog.xml" and "fameDef.xml"
        r.Fame = new FameTable(Xml("table/famedef.xml"), Xml("table/fame.xml"), Xml("table/famelog.xml"), Xml("table/famelimit.xml"),
            e => FeatureElements.IsAvailable(packs, e));
        // MentoringDataTable::Load (mentoringdatatable.cpp:55): GetXmlPath("Table", "MentoringConfig.xml"), <ms2>, <MentoringConfig>
        r.Mentoring = MentoringConfig.Read(Xml("table/mentoringconfig.xml"));
        // CUserConditionEventData::Load (@0x1408d2640, userconditioneventdata.cpp:100): GetXmlPath("Table", "userConditionEvent.xml")
        r.UserConditionEvents = TablePath.Resolve(packs, "userConditionEvent.xml") is { } uce ? UserConditionEventTable.Read(Xml(uce)) : new();
        // CGuildXmlData::LoadGuildProperty (@0x1404d5a50, guilddef_2.cpp:489): Table/GuildProperty.xml, <ms2>, the
        // <property> elements collected by level (FUN_14028faa0), each read by GuildProperty::FUN_1404d4990 ("level" f18,
        // "accumExp" f1c, "capacity" f20, "fundMax" f28, "donationMax" f30) into a map by level
        if (Xml("table/guildproperty.xml")?.Root is { Name.LocalName: "ms2" } guildRoot)
            foreach (var e in FeatureElements.Collect(packs, guildRoot, "property", "level"))
            {
                int.TryParse((string)e.Attribute("level"), out int level);
                int.TryParse((string)e.Attribute("accumExp"), out int accumExp);
                long.TryParse((string)e.Attribute("fundMax"), out long fundMax);
                int.TryParse((string)e.Attribute("donationMax"), out int donationMax);
                int.TryParse((string)e.Attribute("capacity"), out int capacity);
                r.GuildAccumExp[level] = accumExp;
                r.GuildProperties[level] = new GuildProperty(fundMax, donationMax, capacity);
            }
        r.OldGuilds = LobbyFeatures.RegionOf(packs) == 2 && !LobbyFeatures.IsEnabled(packs, "GuildSystem01");
        if (r.OldGuilds) r.GuildAccumExp = OldGuildLevels.Levels(Xml("table/guildexp.xml"));
        // JobTable::Load (jobtable.cpp:309): table/job.xml
        // (GMS2: and each job skill's requirements from its skill/<nn>/<id>.xml)
        r.Jobs = new Skills.JobTable(Xml("table/job.xml"), (parent, child, key) => FeatureElements.Collect(packs, parent, child, key), Xml("table/jobgroup.xml"),
            id => Xml(Ms2.Ui.Skills.JobTable.Gms2SkillFile(id)));
        return r;
    }

    /// <summary>LoadStatDefinitions (stat.cpp:172) / LoadSpecialAbilityStringTable (specialability.cpp:170): per &lt;key id&gt; of
    /// the table, the name string whose id is its commonStringID (std::map operator[]: "" for a missing one).</summary>
    static Dictionary<int, string> CommonTexts(PackSet packs, string table, Dictionary<string, string> names)
    {
        var d = new Dictionary<int, string>();
        if (!packs.Exists("Xml", table)) return d;
        foreach (var e in GameStrings.Parse(packs.Read("Xml", table)).Root.Elements("key"))
            if (int.TryParse((string)e.Attribute("id"), out int id))
                d[id] = names.TryGetValue((string)e.Attribute("commonStringID") ?? "", out var n) && n != null ? n : "";
        return d;
    }

    /// <summary>LoadStatDefinitions (stat.cpp:172): per &lt;key id&gt; its "option" (the StatDefinition's name).</summary>
    static Dictionary<int, string> Options(PackSet packs, string table)
    {
        var d = new Dictionary<int, string>();
        if (!packs.Exists("Xml", table)) return d;
        foreach (var e in GameStrings.Parse(packs.Read("Xml", table)).Root.Elements("key"))
            if (int.TryParse((string)e.Attribute("id"), out int id)) d[id] = (string)e.Attribute("option") ?? "";
        return d;
    }

    /// <summary>GetStatName (stat.cpp:271): the stat's option name, "" past 0x23 or without one.</summary>
    public string StatOption(int stat) => (uint)stat < 0x23 && statOptions.TryGetValue(stat, out var n) ? n : "";
    /// <summary>GetStatCommonText (stat.cpp:280): the stat's common text, "" past 0x23 or without one.</summary>
    public string StatName(int stat) => (uint)stat < 0x23 && statNames.TryGetValue(stat, out var n) ? n : "";
    /// <summary>GetSATypeName (itemsocketsystemutil.cpp:2132): the special ability's common text (SpecialAbilityInfo m_strName).</summary>
    public string SpecialAbilityName(int type) => specialNames.TryGetValue(type, out var n) ? n : "";
    /// <summary>CStringTable::FUN_141811980(0x16, id): the title name (table/string.xml 22 = titleName), "" when unknown, its
    /// "$male:..,female:..$" words in the form of <paramref name="gender"/>, the title's player (FUN_141b720b0 of a PC and
    /// FUN_141b72150 of a gender, util.cpp:1439-1456). Null is the local player (Rw_GenderOf of no PC, reservedwordtable.cpp:862).</summary>
    public string TitleName(int id, int? gender = null) => titleNames.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) && n != null
        ? n.Contains('$') ? ReservedWords.GenderWords(n, gender ?? ReservedWords.LocalPlayerGender?.Invoke()) : n : "";

    static (float, float, float) Unpack(uint c) => (((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f);
    static uint Rgb((float r, float g, float b) c)
        => ((uint)MathF.Round(c.r * 255) << 16) | ((uint)MathF.Round(c.g * 255) << 8) | (uint)MathF.Round(c.b * 255);

    readonly Dictionary<string, string> commonResource = new();

    /// <summary>The fishing spots and fishing mastery grades (CFishingTable, CMasteryTable type 1); empty without data.</summary>
    public FishingSpots Fishing { get; } = new(null, null, _ => true);
    /// <summary>CJobConditionTable (the job change and shadow gate npcs' move fields); empty without data.</summary>
    public JobConditionTable JobConditions { get; } = new(null, _ => true);
    /// <summary>CFameTable's fameDef.xml part (the officer npcs' alliance symbols); empty without data.</summary>
    public FameTable Fame { get; } = FameTable.Empty;

    DungeonCategoryTable dungeonCategories;
    /// <summary>The sub tabs of the dungeon finder (UIDungeonCategoryTable, Table/dungeonCategory.xml), read on the first use; empty without data.</summary>
    public DungeonCategoryTable DungeonCategories => dungeonCategories ??= DungeonCategoryTable.Load(packs);
    BalanceView<VipTable> vip;
    /// <summary>CVIPTable (commonfiles/vipgoods.cpp): VIP goods, benefit items, benefit effects and goods names; empty without data.</summary>
    public VipTable Vip => packs == null ? VipTable.Empty : (vip ??= VipInUse(VipTable.Load(packs, strings?.Languages))).Value;
    BalanceView<VipTable> VipInUse(VipTable own) => new(balance, own.With);
    SmartRecommendShopTable smartRecommend;
    /// <summary>CSmartRecommendShopTable (smartrecommendshoptable.cpp): table/smartrecommendshop.xml; empty without rows.</summary>
    public SmartRecommendShopTable SmartRecommend => smartRecommend ??= SmartRecommendShopTable.Load(packs);
    string premiumShopSampleChord;
    /// <summary>LoadSampleScore's chord (UIMeratMarketDialog @0x1413077f0): CommonResource MUSIC_SCORE_PREMIUM_SHOP_SAMPLE's
    /// <c>&lt;ms2&gt;&lt;harmony chord&gt;</c> with spaces, line breaks and tabs removed, read on the first use; "" without it.</summary>
    public string PremiumShopSampleChord => premiumShopSampleChord ??= ReadSampleChord(CommonResource("MUSIC_SCORE_PREMIUM_SHOP_SAMPLE"));

    string ReadSampleChord(string path)
    {
        const string prefix = "./Data/Xml/";
        if (packs == null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "";
        string entry = path.Substring(prefix.Length).Replace('\\', '/').ToLowerInvariant();
        if (!packs.Exists("Xml", entry)) return "";
        if (GameStrings.Parse(packs.Read("Xml", entry)).Root is not { Name.LocalName: "ms2" } root) return "";
        var chord = (string)root.Element("harmony")?.Attribute("chord") ?? "";
        return chord.Replace(" ", "").Replace("\n", "").Replace("\t", "");
    }

    InstrumentTable instruments;
    /// <summary>The instrument and instrument category tables (CInstrumentDataTable), read on the first use; empty without data.</summary>
    public InstrumentTable Instruments => instruments ??= packs == null
        ? InstrumentTable.Of(Array.Empty<InstrumentTable.Instrument>(), Array.Empty<InstrumentTable.Category>())
        : InstrumentTable.Load(packs);
    DungeonRoomTable dungeonRooms;
    /// <summary>The dungeon room tables (CDungeonRoomTable: dungeonroom.cpp, dungeonrewardcoupon.cpp), read on the first use; empty without data.</summary>
    public DungeonRoomTable DungeonRooms => dungeonRooms ??= packs == null
        ? new DungeonRoomTable(_ => null, null, null, null)
        : new DungeonRoomTable(packs, FeatureElements.Constants(packs));

    Ms2.Quest.QuestRewards rewardContents;
    /// <summary>RewardContentsTable (rewardcontentstable.cpp) with the exp tables it reads (CExpTable): meso, exp and items of a reward id at a level.
    /// Read on the first use; empty without data.</summary>
    public Ms2.Quest.QuestRewards RewardContents => rewardContents ??= packs == null
        ? new Ms2.Quest.QuestRewards()
        : Ms2.Quest.QuestRewards.Load(packs, LobbyFeatures.LocaleOf(packs), e => FeatureElements.IsAvailable(packs, e), withItems: true);

    DungeonMissionTable dungeonMissions;
    /// <summary>The dungeon mission table (DungeonMissionDataTable, Table/DungeonMission.xml), read on the first use; empty without data.</summary>
    public DungeonMissionTable DungeonMissions => dungeonMissions ??= packs == null
        ? new DungeonMissionTable(null, null)
        : new DungeonMissionTable(packs);

    /// <summary>The name of a dungeon mission (string table 0x3c, dungeonMissionName.xml, by the mission id), "" when unknown.</summary>
    public string DungeonMissionName(uint id) => StringTableText(DungeonMissionData.NameTable, id);
    /// <summary>The goal text of a dungeon room (string table 0x45, dungeonGoal.xml, by the room id; UIQuestGuideDialog::FillDungeonMissionEntity @0x141aae150), "" when unknown.</summary>
    public string DungeonGoal(uint roomId) => StringTableText(0x45, roomId);

    /// <summary>DungeonMissionDataTable.GetMission(id) as the room panel's mission label reads it (uidungeonroomdialog.cpp Refresh @0x1412a78a0):
    /// the mission's name (string table 0x3c) and its top score; null for an id the table lacks.</summary>
    public (string Name, int MaxScore)? DungeonMissionInfo(uint id) => DungeonMissions.GetMission(id) is { } m ? (DungeonMissionName(id), m.MaxScore) : null;

    /// <summary>CStringTable::FUN_141811980(1, id): the item name (string table 1, itemname.xml), "" when unknown; names
    /// holding "$" get the object words (e.g. "$map:02000302$ Treasure Key"), as CStringTable::Load @0x141810f70 does for
    /// every table at load (stringtable.cpp:640).</summary>
    /// <summary>Every item name in the table (the tests' longest-name checks).</summary>
    internal IEnumerable<string> ItemNames => itemNames.Values;

    public string ItemName(int id)
    {
        var key = id.ToString(CultureInfo.InvariantCulture);
        if (!itemNames.TryGetValue(key, out var n) || n == null) return "";
        return ReservedWords.ReplaceGenderForms(n);
    }
    /// <summary>GetItemDisplayName (@0x141425950, itemugcmesh.cpp:1014): the item name, but for a pet item (type 0xb) the name of its
    /// pet id (string table 1) as common 0xcd6 s_word_battle_pet for a type 1 pet of CPetDataTable, 0xcd5 s_word_pet for another
    /// one, and unformatted when the pet has no row; an id without item data keeps its name.</summary>
    public string ItemDisplayName(int id)
    {
        if (Items.Get(id) is not { IsPetItem: true } d) return ItemName(id);
        string pet = ItemName(d.PetId);
        string format = Pets.TypeOf((uint)d.PetId) switch { 1 => Common(0xcd6), int => Common(0xcd5), null => null };
        return format == null ? pet : format.Replace("{0}", pet);
    }

    IReadOnlyList<int> itemNameIds;
    /// <summary>CItemDataTable::LoadItemNameIds (itemdatatable.cpp:927): the item name file's ids in file order, read on first
    /// use (the GM item create window's OnLoadInit).</summary>
    public IReadOnlyList<int> ItemNameIds() => itemNameIds ??= strings?.ItemNameIds() ?? new List<int>();

    /// <summary>A CommonResource member by its commonResource.xml key (e.g. HDR_PATH); "" when absent.</summary>
    public string CommonResource(string key) => commonResource.TryGetValue(key, out var v) ? v : "";

    /// <summary>Exp needed from <paramref name="level"/> to the next level; 0 = unknown level.</summary>
    public long NextExp(int level) => nextExp != null && nextExp.Value.TryGetValue(level, out var v) ? v : 0;
    public int MaxLevel => nextExp == null || nextExp.Value.Count == 0 ? 0 : nextExp.Value.Keys.Max();
    MapleSurvivalTable mapleSurvival;
    /// <summary>CMapleSurvivalTable (Mushking Royale levels, level rewards, season periods), read on the first use; the level rewards
    /// are skipped while feature SurvivalContents03 (the pass mode) is on.</summary>
    public MapleSurvivalTable MapleSurvival =>
        mapleSurvival ??= new MapleSurvivalTable(packs, packs != null && LobbyFeatures.IsEnabled(packs, "SurvivalContents03"));
    /// <summary>The constant MapleSurvivalSeasonRewardUrl of table/constants.xml ("" without it).</summary>
    public string MapleSurvivalSeasonRewardUrl => MapleSurvivalTable.SeasonRewardUrl(packs);
    Dictionary<string, string> survivalSkinNames, survivalSkinDescs;
    /// <summary>CStringTable 0x51 (mapleSurvivalSkinName, string/&lt;language&gt;/maplesurvivalskinname.xml "name"): a Mushking Royale
    /// skin's name, read on first use ("" when the table has no row).</summary>
    public string MapleSurvivalSkinName(int id) =>
        (survivalSkinNames ??= strings?.Table("maplesurvivalskinname", "name") ?? new()).TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var v) ? v : "";
    /// <summary>CStringTable 0x52 (mapleSurvivalSkinDescription): a skin's description, read on first use ("" without a row).</summary>
    public string MapleSurvivalSkinDescription(int id) =>
        (survivalSkinDescs ??= strings?.Table("maplesurvivalskindescription", "name") ?? new()).TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var v) ? v : "";
    /// <summary>The job's display name by sub job code (string table 6); the code as text when unknown.</summary>
    public string JobName(int subJob) => jobNames.TryGetValue(subJob.ToString(CultureInfo.InvariantCulture), out var n) && n != null ? n : subJob.ToString(CultureInfo.InvariantCulture);
    /// <summary>CStringTable::FUN_141811980(6, id): the job name of a sub job code, "" when unknown.</summary>
    public string JobNameOrEmpty(int subJob) => jobNames.TryGetValue(subJob.ToString(CultureInfo.InvariantCulture), out var n) && n != null ? n : "";
    /// <summary>CStringTable::FUN_141811980(0x4f, id): string table 79 "stringChangeJobDesc", "" when unknown.</summary>
    public string ChangeJobDesc(int id) => Lazy(ref changeJobDescs, "stringchangejobdesc", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> changeJobDescs;
    /// <summary>CStringTable::FUN_141811980(0x39, id): string table 57 "stringChapterBookName", "" when unknown; the object words are replaced at load (GameStrings.Table, stringtable.cpp:631-647).</summary>
    public string ChapterBookName(int id) => Lazy(ref chapterBookNames, "stringchapterbookname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) && n != null ? n : "";
    Dictionary<string, string> chapterBookNames;
    /// <summary>CStringTable::FUN_141811980(0x3a, id): string table 58 "stringChapterBookDesc", "" when unknown, the object words replaced at load as for the name.</summary>
    public string ChapterBookDesc(int id) => Lazy(ref chapterBookDescs, "stringchapterbookdesc", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) && n != null ? n : "";
    Dictionary<string, string> chapterBookDescs;
    ChapterBookTable chapterBooks;
    /// <summary>CChapterBookTable::GetInstance, read on first use (no rows without packs).</summary>
    public ChapterBookTable ChapterBooks => chapterBooks ??= packs == null ? new ChapterBookTable(Array.Empty<System.Xml.Linq.XElement>()) : new ChapterBookTable(packs);
    Ms2.Formats.World.FieldWarDataTable fieldWars;
    /// <summary>FieldWarDataTable::GetInstance, read on first use (no rows without packs).</summary>
    public Ms2.Formats.World.FieldWarDataTable FieldWars => fieldWars ??= packs == null
        ? new Ms2.Formats.World.FieldWarDataTable(Array.Empty<System.Xml.Linq.XElement>())
        : new Ms2.Formats.World.FieldWarDataTable(packs);
    StoryBookTable storyBooks;
    /// <summary>CStoryBookTable::GetInstance, read on first use (no rows without packs): the image root is IMAGE_PATH and the
    /// page texts get ReplaceObjectWords (storybooktable.cpp:139).</summary>
    public StoryBookTable StoryBooks => storyBooks ??= packs == null
        ? new StoryBookTable(Array.Empty<System.Xml.Linq.XElement>(), "", null)
        : new StoryBookTable(packs, CommonResource("IMAGE_PATH"), s => ReservedWords.ReplaceObjectWords(s));
    public string Common(string key) => ReservedWords.ReplaceGenderForms(updated is { } u && key != null && u.Common.TryGetValue(key, out var v) ? v : common(key));
    /// <summary>GetStringCommon (commonutil.cpp:860): the common string of the id (CommonString::RegisterIds keys); "" when
    /// the id or its key is unknown.</summary>
    public string Common(int id) => Ms2.Formats.Text.CommonStringIds.Key(id) is { } key ? Common(key) ?? "" : "";
    Hud.ServerStringGroup triggerStrings;
    /// <summary>CServerString m_trigger: string/&lt;language&gt;/stringtrigger.xml, read on first use.</summary>
    public Hud.ServerStringGroup TriggerStrings => triggerStrings ??= packs == null ? Hud.ServerStringGroup.CreateEmpty()
        : Hud.ServerStringGroup.Load(packs, strings.Languages, "stringtrigger.xml", e => FeatureElements.IsAvailable(packs, e), ReservedWords.ReplaceObjectWords);
    Hud.ServerStringGroup gameEventStrings;
    /// <summary>CServerString m_gameEvent (@0x14087f3b0): string/&lt;language&gt;/stringgameevent.xml, read on first use; GameEventAttendGiftCli's
    /// vfunc_10 (@0x140ce3480) maps the event's name through it.</summary>
    public Hud.ServerStringGroup GameEventStrings => gameEventStrings ??= packs == null ? Hud.ServerStringGroup.CreateEmpty()
        : Hud.ServerStringGroup.Load(packs, strings.Languages, "stringgameevent.xml", e => FeatureElements.IsAvailable(packs, e), ReservedWords.ReplaceObjectWords);
    Hud.ServerStringGroup npcAiStrings;
    /// <summary>CServerString m_npcAi: string/&lt;language&gt;/stringnpcai.xml, read on first use.</summary>
    public Hud.ServerStringGroup NpcAiStrings => npcAiStrings ??= packs == null ? Hud.ServerStringGroup.CreateEmpty()
        : Hud.ServerStringGroup.Load(packs, strings.Languages, "stringnpcai.xml", e => FeatureElements.IsAvailable(packs, e), ReservedWords.ReplaceObjectWords);
    Hud.SidePopupTalkTable sidePopupTalk;
    /// <summary>CSidePopupTalkTable (Init @0x140e8e020): Table/SidePopupTalk.xml's popups, read on first use.</summary>
    public Hud.SidePopupTalkTable SidePopupTalk => sidePopupTalk ??= TableXml("sidepopuptalk.xml")?.Root is { Name.LocalName: "ms2" } root
        ? new Hud.SidePopupTalkTable(FeatureElements.Collect(packs, root, "popup", "id")) : Hud.SidePopupTalkTable.Empty;
    /// <summary>CStringTable 0x44 (stringSidePopupScript): a side popup's script text (UISidePopupTalk::AddPopup @0x140e88010).</summary>
    public string SidePopupScript(int id) => ReservedWords.Lookup("stringsidepopupscript", id);
    /// <summary>CServerStringGroup::GetString (@0x14087ede0) as the client calls it: the key's text with ReplaceValueWords
    /// (CReservedWordTable, the local player's name) applied inside the lookup, as the npc notice (OnNpcNotice,
    /// scenestategame.cpp:9148-9213) and the trigger notices read their text.</summary>
    public string ServerText(Hud.ServerStringGroup group, string key, string playerName) =>
        group.GetString(key, t => ReservedWords.ReplaceValueWords(t, playerName));
    Hud.UserCommands userCommands;
    /// <summary>CUserCommandCli: Table/chatCommand.xml with string table 0x38 (string/&lt;language&gt;/stringchatcommand.xml
    /// "name"), read on first use.</summary>
    public Hud.UserCommands UserCommands => userCommands ??= packs == null ? new Hud.UserCommands()
        : new Hud.UserCommands(packs, strings?.Table("stringchatcommand", "name"), common);
    /// <summary>CItemDataTable, read per file on first use.</summary>
    public readonly Items.ItemDataTable Items = Ms2.Ui.Items.ItemDataTable.Empty;
    /// <summary>ItemGachaBoxTable (table/gacha_info.xml), read on first use.</summary>
    public readonly Items.GachaBoxTable GachaBoxes = Ms2.Ui.Items.GachaBoxTable.Empty;
    /// <summary>CItemBreakIngredientTable (table/itembreakingredient.xml and the gacha boxes' coins), read on first use.</summary>
    public readonly Items.ItemBreakIngredientTable BreakIngredients = Ms2.Ui.Items.ItemBreakIngredientTable.Empty;
    /// <summary>CPetDataTable (table/petproperty.xml), read on first use.</summary>
    public readonly Items.PetDataTable Pets = Ms2.Ui.Items.PetDataTable.Empty;
    /// <summary>CExpTable's pet part (table/petExp.xml, GetPetExp), read on first use.</summary>
    public readonly Items.PetExpTable PetExp = Ms2.Ui.Items.PetExpTable.Empty;
    /// <summary>table/itemSocket.xml (CItemSocketTable); empty without data.</summary>
    public readonly Items.ItemSocketTable ItemSockets = Ms2.Ui.Items.ItemSocketTable.Empty;
    /// <summary>table/individualItemDrop_Final.xml (ItemDropTable's individual boxes), read on first use; empty without data.</summary>
    public readonly Items.IndividualDropTable IndividualDrops = Ms2.Ui.Items.IndividualDropTable.Empty;

    Ms2.Ui.Items.RewardPreviewTable rewardPreviews;
    /// <summary>CRewardPreviewTable's dungeon rows (table/RewardPreview_dungeon.xml), read on the first use; empty without data.</summary>
    public Ms2.Ui.Items.RewardPreviewTable RewardPreviews => rewardPreviews ??= packs == null ? Ms2.Ui.Items.RewardPreviewTable.Empty : new Ms2.Ui.Items.RewardPreviewTable(packs);
    /// <summary>The stat and special ability definitions, CItemOptionTable's random and variation rows and
    /// CItemEnchantLimitTable; empty without data.</summary>
    public readonly Items.ItemOptionTables ItemOptions = Ms2.Ui.Items.ItemOptionTables.Empty;
    /// <summary>itemmodel/*.xml (CItemDataTable::GetModel); empty without data.</summary>
    public readonly Items.ItemModelTable ItemModels = Ms2.Ui.Items.ItemModelTable.Empty;
    readonly Dictionary<int, float> equipmentSellRates = new();
    /// <summary>CGloabalFactor::GetMultiControlFactor(1, 0): the enchantScrollReceipe factor of the recipes' meso, 1 when none.</summary>
    float enchantScrollRecipeFactor = 1f;
    const int MultiEquipmentSellPrice = 3;
    float OwnSellRate(int rank) => equipmentSellRates.TryGetValue(rank, out var v) ? v : 1f;
    /// <summary>CGloabalFactor::GetMultiControlFactor(3, rank) (gloabalfactor.cpp:189): the equipmentSellPrice rate, 1 when none;
    /// the connected server's (<see cref="BalanceSet.Factor"/>) when it sent one.</summary>
    public float EquipmentSellRate(int rank) =>
        (balance?.Current ?? BalanceSet.Empty).Factor(MultiEquipmentSellPrice, rank, OwnSellRate(rank));

    readonly uint[] sellPriceMax = new uint[7];
    /// <summary>Client::Constants SellPriceNormalMax .. SellPriceArtifactMax (Define defaults 0u,
    /// unit_1402ab440_constantsblocks.cpp:1185-1207) by rank 1 .. 6; 0 for another rank.</summary>
    public uint SellPriceMax(int rank) => rank >= 1 && rank < sellPriceMax.Length ? sellPriceMax[rank] : 0;

    /// <summary>
    /// CItemData::GetSellPrice (@0x14053ea00, itemdata.cpp:1508), what one item of <paramref name="rarity"/> sells for: the item's own
    /// price; an equipment item without a skin and without a price takes its rank's constant (<see cref="SellPriceMax"/>) from level
    /// 57, and every equipment price is multiplied by the rank's rate in float and cut. No stat of the seller is in it.
    /// </summary>
    public long SellPrice(Items.ItemData data, int rarity)
    {
        if (data == null) return 0;
        long price = data.PropertySellPrice(rarity);
        if (!data.IsEquipItem) return price;
        if (price == 0 && !data.HasSkinType && (ushort)data.LevelLimit >= 0x39) price = SellPriceMax(rarity);
        return (long)(price * EquipmentSellRate(rarity));
    }
    /// <summary>Table/itemGemstoneUpgrade.xml (CItemGemStoneUpgradeTable); empty without data.</summary>
    public readonly Items.GemstoneUpgradeTable GemstoneUpgrades = Ms2.Ui.Items.GemstoneUpgradeTable.Empty;
    /// <summary>Table/masteryReceipe.xml (CMasteryTable's recipes); empty without data.</summary>
    public readonly Items.MasteryRecipeTable MasteryRecipes = Ms2.Ui.Items.MasteryRecipeTable.Empty;
    /// <summary>Table/itemLapenshardUpgrade.xml (CItemLapenshardTable); empty without data.</summary>
    public readonly Items.LapenshardTable Lapenshards = Ms2.Ui.Items.LapenshardTable.Empty;
    /// <summary>Table/coupleEmotion.xml (CCoupleEmotionTable); empty without data.</summary>
    public readonly Skills.CoupleEmotionTable CoupleEmotions = Ms2.Ui.Skills.CoupleEmotionTable.Empty;
    /// <summary>Client::Constants AdventureLevelLvUpExp / AdventureLevelStartLevel (table/constants.xml; the Define defaults
    /// 15000 and 50, unit_1402ab440_constantsblocks.cpp:1155, :1157).</summary>
    public long AdventureLevelLvUpExp = 15000;
    /// <summary>Client::Constants PetMaxLevel (+0x84c0, default 50: clientconstants.h:516, constantsblocks.cpp:1110).</summary>
    public uint PetMaxLevel = 50;
    // Client::Constants pet block (clientconstants.h; the defaults are Define's, unit_1402ab440_constantsblocks.cpp:1070-1217)
    /// <summary>PetChangeNameMerat (i64, default 100): the merat a pet rename costs.</summary>
    public long PetChangeNameMerat = 100;
    /// <summary>DailyPetEnchantMaxCount (default 10).</summary>
    public int DailyPetEnchantMaxCount = 10;
    /// <summary>TamingPetMaxPoint (default 10000).</summary>
    public int TamingPetMaxPoint = 10000;
    /// <summary>TamingPetEscapeTime (default 150).</summary>
    public int TamingPetEscapeTime = 150;
    /// <summary>gemPetSkinBaseItemID (default 70100000).</summary>
    public uint GemPetSkinBaseItemID = 70100000;
    /// <summary>PetNameLengthMin / PetNameLengthMax (defaults 2 and 12).</summary>
    public int PetNameLengthMin = 2, PetNameLengthMax = 12;
    /// <summary>UgcNameLengthMin / UgcNameLengthMax (defaults 3 and 14, constants +0x9ec0 / +0x9f18): the item rename's and the blueprint
    /// name's length bounds (CBanTextChecker::FUN_140225630).</summary>
    public int UgcNameLengthMin = 3, UgcNameLengthMax = 14;
    /// <summary>UgcTagLengthMax (default 6, constants +0x9f70, constantsblocks.cpp:1199): the merat market register dialog's tag input
    /// limit (GetTagInputLimit @0x14131ca80, MrdTagLimitValue).</summary>
    public int UgcTagLengthMax = 6;
    /// <summary>PetTrapAreaDistanceEasy / Normal / Hard (defaults 150, 300, 600).</summary>
    public float PetTrapAreaDistanceEasy = 150f, PetTrapAreaDistanceNormal = 300f, PetTrapAreaDistanceHard = 600f;
    /// <summary>fishFightingCastingBarText (+0xd910) and fishFightingBalloonText (+0xd980), Values&lt;CString&gt; (unit_1402ab440_constantsblocks.cpp:1520):
    /// the casting bar caption and the chat balloon of the float game (CFishingManager::Update picks one of each).</summary>
    public string[] FishFightingCastingBarText = Array.Empty<string>(), FishFightingBalloonText = Array.Empty<string>();
    /// <summary>fishingStartCastingBarText (+0xd830) and fishingStartBalloonText (+0xd8a0), Values&lt;CString&gt; (unit_1402ab440_constantsblocks.cpp:1518):
    /// the casting bar caption and the chat balloon of a bite (CFishingManager::FUN_140cdd1f0 picks one of each).</summary>
    public string[] FishStartCastingBarText = Array.Empty<string>(), FishStartBalloonText = Array.Empty<string>();

    /// <summary>PetEffectSkill (clientconstants.h:501, +0x7f48; define unit_1402ab440_constantsblocks.cpp:1095): the effect a
    /// SkillUse with the pet flag plays on the PC's pet. Both data sets write it with a doubled backslash
    /// (Pet\\Eff_Pet_Skill.xml), which is taken as one separator (the file is effect/pet/eff_pet_skill.xml).</summary>
    public string PetEffectSkill = "Pet/Eff_Pet_Skill.xml";
    /// <summary>PetTrapAreaEffectEasy / Normal / Hard (the Pet/Eff_Pet_TrapInstallArea_* files; clientconstants.h:507-510, +0x8170 /
    /// +0x81d0 / +0x8230, FUN_140291c10's grade 1 / 2 / 3) and PetTrapAreaEffectOtherUser (+0x8290, empty).</summary>
    public string PetTrapAreaEffectEasy = "Pet/Eff_Pet_TrapInstallArea_easy.xml",
        PetTrapAreaEffectNormal = "Pet/Eff_Pet_TrapInstallArea_normal.xml",
        PetTrapAreaEffectHard = "Pet/Eff_Pet_TrapInstallArea_hard.xml",
        PetTrapAreaEffectOtherUser = "";
    /// <summary>PetTamingMaxPointEffect (clientconstants.h:511, +0x82f0; define unit_1402ab440_constantsblocks.cpp:1105): the
    /// effect CPet::UpdateTamingEffects keeps on a pet the local player has tamed to TamingPetMaxPoint.</summary>
    public string PetTamingMaxPointEffect = "Item/PetTaming/Eff_Item_PetTamingCandy_Max_01.xml";
    Dictionary<int, uint[]> petEvolution;
    /// <summary>CExpTable::GetPetEvolution (exptable.cpp:480): the evolution points a pet of an item level and grade needs; 0
    /// for none. LoadPetEvolution (:333) reads Table/petEvolution.xml's available &lt;petEvolution&gt; rows by
    /// requireItemLevel (u16), the grades 0 and 5 being 0 and 1 to 4 the Grade1..Grade4 attributes. Read on first use.</summary>
    public uint PetEvolution(int itemLevel, int grade)
    {
        if (petEvolution == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, uint[]>();
            if (TableXml("petevolution.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("petEvolution"))
                {
                    if (!FeatureElements.IsAvailable(packs, e)) continue;
                    int level = (ushort)Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("requireItemLevel") ?? "");
                    uint G(string a) => (uint)Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute(a) ?? "");
                    built[level] = new[] { 0u, G("Grade1"), G("Grade2"), G("Grade3"), G("Grade4"), 0u };
                }
            petEvolution = built;
        }
        if (grade is >= 1 and <= 4 && petEvolution.ContainsKey((ushort)itemLevel)
            && balance?.Current.Row(BalanceSection.PetEvolution, (ushort)itemLevel, grade) is { } server) return (uint)server[grade - 1];
        return petEvolution.TryGetValue((ushort)itemLevel, out var g) && (uint)grade < g.Length ? g[grade] : 0;
    }
    public int AdventureLevelStartLevel = 50;
    /// <summary>Client::Constants QuestRewardSAIgnoreLevel (+0x59c0, default 10: constantsblocks.cpp:991): the quest level from which the
    /// exp toast adds the hot time bonus (CQuest::ShowRewards).</summary>
    public int QuestRewardSaIgnoreLevel = QuestNotices.DefaultSaIgnoreLevel;
    /// <summary>Client::Constants BossNotifyAbsLevel (+0xcf88, default 5: constantsblocks.cpp:1491): the level gap within which a
    /// field boss under level 50 is announced (the boss notice's option check, FUN_14125c5d0).</summary>
    public int BossNotifyAbsLevel = 5;
    /// <summary>Client::Constants HoldAttackSkillID (+0x9a94, default 10700252: constantsblocks.cpp:1182): the skill the attack
    /// key casts from a hold on an npc (StateHold::FUN_1417cce10) and chains while held (StateSkill::FUN_1417f0230).</summary>
    public int HoldAttackSkillId = Ms2.Ui.Skills.SkillCast.HoldAttackSkillDefault;
    /// <summary>Client::Constants WorldmapBossTooltipCount (default 9: constantsblocks.cpp:1490): the channels a world map boss
    /// tooltip lists (GetBossIconTooltip).</summary>
    public int WorldmapBossTooltipCount = 9;
    /// <summary>Client::Constants BeautyStyleExpandSlotPrice (+0x64b8, default 790: GetExtendPrice), BeautyStyleExpandSlotCount1time
    /// (+0x6518, default 3: the slots one extend adds), BeautyStyleDefaultSlotCount (+0x6570, default 1) and BeautyStyleMaxSlotCount
    /// (+0x65c8, default 12: the extra slots on top of the default); clientconstants.h:428-431, constantsblocks.cpp:1023-1026.</summary>
    public long BeautyStyleExpandSlotPrice = 790;
    public int BeautyStyleExpandSlotCount1time = 3, BeautyStyleDefaultSlotCount = 1, BeautyStyleMaxSlotCount = 12;
    /// <summary>Client::Constants BeautyHairShopGotoFieldID (+0x61f8), BeautyColorShopGotoFieldID (+0x62a8) and BeautyFaceShopGotoFieldID
    /// (+0x6358) (clientconstants.h:420-424): the salon maps UIBeautyListDialog::IsSalonMap compares the field with (0 = not set).</summary>
    public int BeautyHairShopGotoFieldId, BeautyColorShopGotoFieldId, BeautyFaceShopGotoFieldId;
    /// <summary>Client::Constants UGCShopSellMinPrice / UGCShopSellMaxPrice (the register dialog's default price range, MrdMinPriceValue /
    /// MrdMaxPriceValue), UGCShopAdFeeMerat (MrdFeeValue, the advertising fee) and UGCShopSaleDay (MrdSaleDayValue, the default sale days).</summary>
    public long UgcShopSellMinPrice = 10, UgcShopSellMaxPrice = 50000, UgcShopAdFeeMerat = 100;

    /// <summary>The constants block's clamp (unit_1402ab440_constantsblocks.cpp:935-937): the minimum at least 0, the maximum at least
    /// the minimum.</summary>
    internal static (long Min, long Max) ClampUgcShopSellPrices(long min, long max)
    {
        min = Math.Max(0, min);
        return (min, Math.Max(min, max));
    }
    public int UgcShopSaleDay = 30;
    /// <summary>Client::Constants ItemBoxMultiOpenMaxCount (the batch one RequestItemBox carries, UIItemMultiOpenBoxDialog::vfunc_15
    /// min(m_194, it)) and ItemBoxMultiOpenLimitCount (the clamp of the bag count in the use dispatch, +0xa340): the Define
    /// defaults 20 and 1000, unit_1402ab440_constantsblocks.cpp:1220, :1221.</summary>
    public int ItemBoxMultiOpenMaxCount = 20, ItemBoxMultiOpenLimitCount = 1000;
    /// <summary>The closet's tab limit (Client::Constants MaxClosetMaxCount) and its tab name length (MaxClosetTabNameLength), read by UIClosetDialog.</summary>
    public int MaxClosetMaxCount = 5, MaxClosetTabNameLength = 10;
    /// <summary>Client::Constants UGCMapSetItemEffectCountLimit (clientconstants.h:616, +0xa288; default 3,
    /// unit_1402ab440_constantsblocks.cpp:1218): how many of one set piece effect play at once in a house
    /// (<see cref="CubeSetEffects"/>, cubemapinformationservice_3.cpp:2927-2929).</summary>
    public int UgcMapSetItemEffectCountLimit = 3;
    /// <summary>The name tag enchant condition's least rarity and enchant level (Client::Constants ShowNameTagEnchantItemGrade,
    /// ShowNameTagEnchantLevel; constantsblocks.cpp:1497-1498).</summary>
    public int EnchantFailStackUsingMaxCount = 10;
    /// <summary>Client::Constants EnchantItemBindingRequireLevel (+0x99e0, default 1: constantsblocks.cpp:1179;
    /// UIItemEnchantDialog::FUN_1419c89b0 uiitemenchantdialog.cpp:1877).</summary>
    public int EnchantItemBindingRequireLevel = 1;
    public int ShowNameTagEnchantItemGrade = 4, ShowNameTagEnchantLevel = 7;
    /// <summary>ClientConstants MeratMarketHomeBannerShowTick (Define default 6000, unit_1402ab440_constantsblocks.cpp:1499): the
    /// merat market home's banner turn (LoadTab of the home tab: homeBannerShowTick).</summary>
    public int MeratMarketHomeBannerShowTick = 6000;
    /// <summary>Client::Constants TooltipLabelMaxWidth (+0xe540, Define default 0: unit_1402ab440_constantsblocks.cpp:1555):
    /// the movies' Common.m_tooltipLabelMaxWidth (CUIService's common callback, uiservice.cpp:3205).</summary>
    public int TooltipLabelMaxWidth;

    /// <summary>ClientConstants WeddingCoolingOffDay (Define default 7, unit_1402ab440_constantsblocks.cpp:1228): the days after the
    /// divorce request time that WeddingProxy::GetDivorceTime adds.</summary>
    public int WeddingCoolingOffDay = 7;
    /// <summary>ClientConstants WisperIgnoreTime, WisperDurationTime and WisperMaxCount (Define defaults 10000, 2000 and 3,
    /// unit_1402ab440_constantsblocks.cpp:914-916): the whisper notice's ms before a sender's next whisper shows again
    /// (UIWhisperNotifyDialog's m_nCooldown), and the movie's init row time (ms) and row count.</summary>
    public int WisperIgnoreTime = DefaultWisperIgnoreTime, WisperDurationTime = DefaultWisperDurationTime, WisperMaxCount = DefaultWisperMaxCount;
    public const int DefaultWisperIgnoreTime = 10000, DefaultWisperDurationTime = 2000, DefaultWisperMaxCount = 3;
    /// <summary>ClientConstants UgcHomeExtensionNoticeDate and UgcHomeSaleWaitingTime (Define defaults 10 and 0,
    /// unit_1402ab440_constantsblocks.cpp:924, :920): the days before expiry the plot window allows a renewal, and the seconds a
    /// given-up plot waits before it is on sale again (uirealestatedialog.cpp:279, :374).</summary>
    public int UgcHomeExtensionNoticeDate = 10;
    public long UgcHomeSaleWaitingTime;
    /// <summary>ClientConstants WriteMusicDetailWebPage and WriteMusicStoryBookID (Define defaults "http://maplestory2.nexon.com/" and 0,
    /// unit_1402ab440_constantsblocks.cpp:1504-1505): the write music dialog's help page (empty hides its button) and its story book.</summary>
    public string WriteMusicDetailWebPage = "http://maplestory2.nexon.com/";

    /// <summary>ClientConstants AvatarDefaultItemMale / AvatarDefaultItemFemale (unit_1402ab440_constantsblocks.cpp:927-928, Define
    /// defaults "10200032" and "10200033"; m_cfgMale / m_cfgFemale): the item ids, split by ", ", CreatePreviewAvatar
    /// (avatarpc.cpp:404-460) puts on the default body of a gender (male for gender 0, else female).</summary>
    public string AvatarDefaultItemMale = "10200032", AvatarDefaultItemFemale = "10200033";

    /// <summary>ClientConstants UgcshopCharCameraLookat / Pos / MinDistance / ZoomVelocity and the UgcshopCubeCamera ones
    /// (unit_1402ab440_constantsblocks.cpp:1454-1461, Define defaults zero points, 0 and 100), read by ApplyCharCamera and
    /// ApplyCubeCamera (uiugcitemeditdialog.cpp:2270-2286): the character and cube model views' target, eye offset from the
    /// target, closest zoom and zoom speed.</summary>
    public (float X, float Y, float Z) CharCameraLookat, CharCameraPos, CubeCameraLookat, CubeCameraPos;
    public float CharCameraMinDistance, CharCameraZoomVelocity = 100f, CubeCameraMinDistance, CubeCameraZoomVelocity = 100f;

    /// <summary>ClientConstants UgcshopRideeCameraLookat / Pos / MinDistance / ZoomVelocity (unit_1402ab440_constantsblocks.cpp:1462-1465,
    /// Define defaults zero points, 0 and 100), read by ApplyRideeCamera (uiugcitemeditdialog.cpp:2290-2296): the ridee and pet
    /// model views' target, eye offset from the target, closest zoom and zoom speed.</summary>
    public (float X, float Y, float Z) RideeCameraLookat, RideeCameraPos;
    public float RideeCameraMinDistance, RideeCameraZoomVelocity = 100f;

    /// <summary>An efd::Point3 constant's "x,y,z" text, <paramref name="def"/> when it is missing or not three numbers.</summary>
    internal static (float X, float Y, float Z) Point3(string text, (float X, float Y, float Z) def)
    {
        if (string.IsNullOrEmpty(text)) return def;
        var p = text.Split(',');
        return p.Length == 3
            && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
            && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
            && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ? (x, y, z) : def;
    }

    public int WriteMusicStoryBookId;
    /// <summary>ClientConstants UGCInfoDetailViewPage and UGCInfoStoryBookID (Define defaults "http://maplestory2.nexon.com/" and 0,
    /// unit_1402ab440_constantsblocks.cpp:1502-1503): the UGC terms box's web page and story book (<see cref="Hud.UgcTermsGuide"/>).</summary>
    public string UgcInfoDetailViewPage = "http://maplestory2.nexon.com/";
    public int UgcInfoStoryBookId;
    /// <summary>ClientConstants UGCAttention (+0xdf30) and UGCInfringementCenter (+0xdf88) (Define defaults 1 and 1,
    /// unit_1402ab440_constantsblocks.cpp:1537-1538): the UGC terms box shows its story book and web page buttons when they are set
    /// (CMsgBoxData::FillUgcNoticeObj @0x141a058c0, MessageBoxUgcTerms.setBoxType).</summary>
    public int UgcAttention = 1, UgcInfringementCenter = 1;
    /// <summary>ClientConstants WebBrowserSizeWidthMin / WidthMax / HeightMin / HeightMax and WebBrowserEnableSizingButton (Define
    /// defaults 438, 1700, 708, 1003 and true, unit_1402ab440_constantsblocks.cpp:1114-1118): the web browser window's small and large
    /// sizes and whether its size buttons show (UIWebBrowser::OnLoadInit @0x141b4f690).</summary>
    public int WebBrowserSizeWidthMin = 438, WebBrowserSizeWidthMax = 1700, WebBrowserSizeHeightMin = 708, WebBrowserSizeHeightMax = 1003;
    public bool WebBrowserEnableSizingButton = true;
    /// <summary>ClientConstants WebBrowserPopupSizeWidthMin / WidthMax / HeightMin / HeightMax (Define defaults 800, 850, 1000, 1003,
    /// unit_1402ab440_constantsblocks.cpp:1123-1126): the pop-up browser's sizes (UIWebBrowserPopup::OnLoadInit @0x140fc1ee0).</summary>
    public int WebBrowserPopupSizeWidthMin = 800, WebBrowserPopupSizeWidthMax = 850, WebBrowserPopupSizeHeightMin = 1000,
        WebBrowserPopupSizeHeightMax = 1003;
    /// <summary>ClientConstants MusicListenInRadius / MusicListenOutRadius (Define defaults 900 and 2200,
    /// unit_1402ab440_constantsblocks.cpp:1506-1507): CInstrumentManager::UpdateVolume distance falloff (instrumentmanager.cpp:1294-1340).</summary>
    public float MusicListenInRadius = 900f, MusicListenOutRadius = 2200f;
    /// <summary>ClientConstants WeddingInvitationMaxCount (Define default 70, unit_1402ab440_constantsblocks.cpp:1223; GetWeddingInvitationMaxCount
    /// @0x140900f00) and WeddingInvitationMeso (default 1000, :1226; GetWeddingInvitationMeso @0x140900da0, the price of one invitation).</summary>
    public int WeddingInvitationMaxCount = 70;
    public long WeddingInvitationMeso = 1000;
    /// <summary>ClientConstants WeddingProposeItemID (Define default 11600482, unit_1402ab440_constantsblocks.cpp:1222): the propose item
    /// WeddingManager::ShowError names for result 0x1f.</summary>
    public int WeddingProposeItemId = 11600482;
    /// <summary>ClientConstants WeddingProposeCooltime (Define default 2 days, unit_1402ab440_constantsblocks.cpp:1224): the days after
    /// divorce before another proposal is allowed (WeddingProxy::IsProposeCooldownOver @0x140900610).</summary>
    public int WeddingProposeCooltime = 2;
    /// <summary>ClientConstants WeddingPromiseLimitDay and WeddingHallModifyLimitHour (Define defaults 7 and 3,
    /// unit_1402ab440_constantsblocks.cpp:1229-1230): WeddingProxy's hall reservation limits.</summary>
    public int WeddingPromiseLimitDay = 7, WeddingHallModifyLimitHour = 3;
    WeddingHallTable weddingHalls;
    /// <summary>The wedding packages and halls (weddingpackage.xml, weddinghall.xml), read on first use.</summary>
    public WeddingHallTable WeddingHalls => weddingHalls ??= WeddingHallTable.Load(packs);
    WeddingTable wedding;
    /// <summary>WeddingTable's grades, rewards and skills, read on first use.</summary>
    public WeddingTable Wedding => wedding ??= WeddingTable.Load(packs);
    /// <summary>ClientConstants PvpFFARewardItem, PvpFFAAdditionRewardRate and PvpOnePunchRewardItem (Define default 0,
    /// unit_1402ab440_constantsblocks.cpp:954-955, :1242): the field PvP reward item of the free for all (mode 2) and one punch
    /// (mode 5) modes (CPvPInfo::GetRewardItemId, pvpinfo.cpp:139) and the extra count per kill of the free for all.</summary>
    public int PvpFfaRewardItem, PvpFfaAdditionRewardRate, PvpOnePunchRewardItem;
    /// <summary>ClientConstants PaybackStartDate, PaybackEndDate (yyyymmdd, Define default 0 = unset) and PaybackRewardMinutes (default 5;
    /// unit_1402ab440_constantsblocks.cpp:1232-1234): the merat payback's period and the minutes after a month's midnight its reset lasts.</summary>
    public int PaybackStartDate, PaybackEndDate, PaybackRewardMinutes = 5;
    PaybackTable payback;
    /// <summary>PaybackTable (Table/PaybackTable.xml and the period constants), read on first use. The caller checks feature 0x109.</summary>
    public PaybackTable Payback => payback ??= packs == null || !packs.Exists("Xml", "table/paybacktable.xml")
        ? new PaybackTable(null, _ => true, PaybackStartDate, PaybackEndDate, PaybackRewardMinutes)
        : new PaybackTable(Xml("table/paybacktable.xml"), e => FeatureElements.IsAvailable(packs, e), PaybackStartDate, PaybackEndDate, PaybackRewardMinutes);
    /// <summary>ClientConstants pvpBtiRewardItem (+0x4f70, Define default 90000006, constantsblocks.cpp:961): the team PvP result's
    /// reward item (UIPvPTeamResultDialog::FUN_1413457f0).</summary>
    public int PvpBtiRewardItem = 90000006;
    /// <summary>ClientConstants PvpFFAReward{1..10}Count and PvpOnePunchReward{1..10}Count (default 0, constantsblocks.cpp:956-959,
    /// :1243-1246): the reward count of ranks 1 to 10 (the result dialog's rewardCount).</summary>
    public readonly int[] PvpFfaRewardCounts = new int[10], PvpOnePunchRewardCounts = new int[10];
    IndividualArenaTable individualArenas;
    /// <summary>CIndividualArenaDataTable (table/IndividualArena.xml), read on first use.</summary>
    public IndividualArenaTable IndividualArenas => individualArenas ??= packs == null ? new IndividualArenaTable((XDocument)null) : new IndividualArenaTable(packs);
    ServerListTable serverList;
    /// <summary>CServerListTable (table/serverlist.xml, serverlisttable.cpp:54-79), read on first use.</summary>
    public ServerListTable ServerList => serverList ??= ServerListTable.Load(packs, Common);
    IReadOnlyDictionary<int, string> individualArenaTexts;
    /// <summary>StringManager category 4 (StringIndividualArena.xml): the arena names and details by string id, read on first use.</summary>
    public IReadOnlyDictionary<int, string> IndividualArenaTexts => individualArenaTexts ??= packs == null || strings == null
        ? new Dictionary<int, string>() : IndividualArenaTable.Texts(strings.Table(IndividualArenaTable.StringFile, "name"));
    IReadOnlyDictionary<int, string> pvpTexts;
    /// <summary>StringManager category 3 (stringPVP.xml, stringidinterfacebase.cpp:221): PvP notice strings by PVPStringId, read on first use.</summary>
    public IReadOnlyDictionary<int, string> PvpTexts => pvpTexts ??= packs == null || strings == null
        ? new Dictionary<int, string>() : Ms2.Formats.Text.PvpStringIds.Texts(strings.Table(Ms2.Formats.Text.PvpStringIds.StringFile, "name"), Locale == "NA");
    /// <summary>StringManager::GetText(StringXmlCategory(3), PVPStringId(id)) (stringidinterface.cpp:114).</summary>
    public string Pvp(int id) => PvpTexts.TryGetValue(id, out var text) ? text ?? "" : "";
    /// <summary>ClientConstants IngredientFeeReduceLimit (+0x90fc, default 0.5, constantsblocks.cpp:1146): the cap of a remake
    /// ingredient discount (GetDiscountedIngredientCount @0x140616d40).</summary>
    public float IngredientFeeReduceLimit = 0.5f;
    /// <summary>Client::Constants CharacterAbilityDefaultPoint, CharacterAbilityResetCoolTimeMinute, CharacterAbilityResetMeso,
    /// CharacterAbilityResetMerat, CharacterAbilityOpenQuestID (table/constants.xml; the Define defaults 10, 120, 2500, 100 and
    /// 90000060, unit_1402ab440_constantsblocks.cpp:1045-1049).</summary>
    public uint CharacterAbilityDefaultPoint = 10, CharacterAbilityResetCoolTimeMinute = 120, CharacterAbilityOpenQuestID = 90000060;
    public long CharacterAbilityResetMeso = 2500;
    /// <summary>Client::Constants MentorRequireLevel (+0x8c10) and MenteeRequireLevel (+0x8c68): the levels the game menu's mentoring
    /// entry (UIGameMenuDialog::FUN_14193c930) asks of a mentor (role 4) and a mentee (role 1) candidate (table/constants.xml; the
    /// Define defaults 50 and 30, unit_1402ab440_constantsblocks.cpp:1131-1132).</summary>
    public uint MentorRequireLevel = 50, MenteeRequireLevel = 30;
    public int CharacterAbilityResetMerat = 100;
    /// <summary>Client::Constants StatPointLimit[35] (+0x9100, clientconstants.h:553), the cap of the points put into each stat:
    /// zeroed, then GetOr (int) of StatPointLimit_str, _dex, _int, _luk, _hp and _cap into keys 0-4 and 0x11 with the defaults
    /// 100, 100, 100, 100, 50 and 50 (unit_1402ab440_constantsblocks.cpp:1147-1153).</summary>
    public readonly int[] StatPointLimit = DefaultStatPointLimit();
    static int[] DefaultStatPointLimit()
    {
        var a = new int[35];
        a[0] = a[1] = a[2] = a[3] = 100;
        a[4] = a[0x11] = 50;
        return a;
    }
    /// <summary>Client::Constants MaxChatLength, MeratConsumeWorldChat, MeratConsumeChannelChat (Define defaults 50, 5, 2:
    /// unit_1402ab440_constantsblocks.cpp:1121, :970, :971).</summary>
    public int MaxChatLength = 50;
    /// <summary>Client::Constants RestExpAcquireRate (Define default 0: unit_1402ab440_constantsblocks.cpp:1041): the rested bonus in
    /// hundredths of a percent.</summary>
    public uint RestExpAcquireRate;
    /// <summary>PartyVoteReadyTagExpireSeconds (+0xe608, default 10): how long the ready marks stay after a ready check ends.</summary>
    public int PartyVoteReadyTagExpireSeconds = 10;
    /// <summary>Client::Constants PCBangItemDefaultPeriod in minutes (Define default 1440: unit_1402ab440_constantsblocks.cpp:981).</summary>
    public uint PCBangItemDefaultPeriod = 1440;
    public uint MeratConsumeWorldChat = 5, MeratConsumeChannelChat = 2;
    /// <summary>Client::Constants SkillPointLimitLevel1 / SkillPointLimitLevel2 (defaults 80, 100).</summary>
    public int SkillPointLimitLevel1 = 80, SkillPointLimitLevel2 = 100;
    /// <summary>Client::Constants ChangeJobLevel (Define default 14, unit_1402ab440_constantsblocks.cpp:1200): the least level
    /// CChangeJobTable::CanChange takes.</summary>
    public int ChangeJobLevel = 14;
    /// <summary>Client::Constants BothHandGearScorePenaltyDiv (default 4.0, unit_1402ab440_constantsblocks.cpp:1248): the
    /// divisor of the main-hand item level with one one-handed weapon (PC::vfunc_126, pc.cpp:4235).</summary>
    public float BothHandGearScorePenaltyDiv = 4.0f;
    /// <summary>Client::Constants ClubNameLengthMin / ClubNameLengthMax (Define defaults 2, 12:
    /// unit_1402ab440_constantsblocks.cpp:1195, :1196), read by UIPartyDialog::OnCreateClubClick and the club name check.</summary>
    public int ClubNameLengthMin = 2, ClubNameLengthMax = 12;
    /// <summary>Client::Constants GuildCreatePrice / GuildCreateMinLevel (Define defaults 1000, 0:
    /// unit_1402ab440_constantsblocks.cpp:947, :948) and GuildNameLengthMin / GuildNameLengthMax (2, 10: :1193, :1194), read by
    /// the guild create box (UIGuildDialog::OnClickCreateGuild), the create send (CGuildManager::FUN_1413b6d10) and
    /// CBanTextChecker::CheckGuildName.</summary>
    public int GuildCreatePrice = 1000, GuildCreateMinLevel = 0, GuildNameLengthMin = 2, GuildNameLengthMax = 10;
    /// <summary>Client::Constants guildStorageGiftNeedPeriod (Define default 7: unit_1402ab440_constantsblocks.cpp:952): the days a
    /// member must have been in the guild for a gift out of its storage (guildmanager.cpp:2972).</summary>
    public int GuildStorageGiftNeedPeriod = 7;
    /// <summary>Client::Constants guildDonateMeso (Define default 10000: unit_1402ab440_constantsblocks.cpp:951): the meso of
    /// one guild donation (CGuildManager::FUN_1413b8540, UIGuildDialog's onClickDonate).</summary>
    public int GuildDonateMeso = 10000;
    /// <summary>Client::Constants PropertyProtectionTime (+0x6aa8, Define default 0: unit_1402ab440_constantsblocks.cpp:1040),
    /// shown by the black market's result 37 (CBlackMarketMan::FUN_140a21ca0).</summary>
    public int PropertyProtectionTime = 0;
    /// <summary>Constants PartySearchRegisterComboValues: the party search listing's member counts, the register dialog's combo rows
    /// (UIPartySearchRegisterDialog m_e770 reads); empty when the constant is missing.</summary>
    public IReadOnlyList<int> PartySearchRegisterComboValues { get; private set; } = Array.Empty<int>();
    /// <summary>Constants DungeonRewardFailEmotions: the emotion skills the result window's avatar picks one of at random after a
    /// loss (UIDungeonRewardDialog::vfunc_25 @0x140e21dc0); empty when the constant is missing (no emotion).</summary>
    public IReadOnlyList<int> DungeonRewardFailEmotions { get; private set; } = Array.Empty<int>();
    /// <summary>Constants LapenShardOpenQuestID (+0xa040): the quests that open the lapenshard window (KMS: two, the epic one first; GMS2: the epic one alone)
    /// (UILapenshardSystemDialog::vfunc_73 @0x140c62000 wants exactly two); empty when the constant is missing.</summary>
    public IReadOnlyList<int> LapenShardOpenQuestID { get; private set; } = Array.Empty<int>();

    /// <summary>XmlSplit(s, out, ","): the comma-split ints; parts that do not parse are skipped.</summary>
    internal static IReadOnlyList<int> IntList(string s) =>
        string.IsNullOrWhiteSpace(s) ? Array.Empty<int>()
        : s.Split(',').Select(x => int.TryParse(x.Trim(), out var v) ? (int?)v : null).Where(v => v.HasValue).Select(v => v.Value).ToArray();
    /// <summary>Client::Constants ShopBuyConfirmPrice (+0xc188) and ShopSellConfirmPrice (+0xc130, Define defaults 0u:
    /// unit_1402ab440_constantsblocks.cpp:1451-1452), the meso thresholds that pop a confirmation box in
    /// UIShopDialog::ShowPurchaseBill (uishopdialog.cpp:3175) and SellItem (uimessagebox.cpp:680).</summary>
    public uint ShopBuyConfirmPrice = 0, ShopSellConfirmPrice = 0;
    /// <summary>Client::Constants extendAutoFishMaxCount (+0xdd20) and extendAutoPlayInstrumentMaxCount (+0xdd78, Define
    /// defaults 8u: unit_1402ab440_constantsblocks.cpp:1531-1532; uisystemshopdialog.cpp:280/:332).</summary>
    public uint ExtendAutoFishMaxCount = 8, ExtendAutoPlayInstrumentMaxCount = 8;
    /// <summary>Client::Constants BlackMarketSellMinPrice / BlackMarketSellMaxPrice (Define defaults 10 and 9900000000, the
    /// min at least 0 and the max at least the min: unit_1402ab440_constantsblocks.cpp:942-945), the register price limits
    /// (BlackMarketPageItemRegister::OnClickRegister), and BlackMarketSellEndDay (7: :1002), the sale days its texts show.</summary>
    public long BlackMarketSellMinPrice = 10, BlackMarketSellMaxPrice = 9900000000;

    /// <summary>
    /// The Value&lt;__int64&gt; reads of BlackMarketSellMinPrice / BlackMarketSellMaxPrice: the integer text read whole (a
    /// float would round 9900000000 to 9900000256), the default when the tables do not set it; then min clamped to 0 and
    /// max raised to min (unit_1402ab440_constantsblocks.cpp:942-945).
    /// </summary>
    /// <param name="text">The constant's text, or null when it is not in the tables.</param>
    public static (long min, long max) BlackMarketPrices(Func<string, string> text, long defMin, long defMax)
    {
        long read(string key, long def)
        {
            string s = text(key);
            if (s == null) return def;
            if (long.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long v)) return v;
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? (long)d : def;
        }
        long min = Math.Max(0, read("BlackMarketSellMinPrice", defMin));
        return (min, Math.Max(min, read("BlackMarketSellMaxPrice", defMax)));
    }
    public int BlackMarketSellEndDay = 7;
    /// <summary>Client::Constants MailExpiryDays (Define default 30: unit_1402ab440_constantsblocks.cpp:1003), the days a
    /// mail is kept; the meso register terms text shows it.</summary>
    public int MailExpiryDays = 30;
    /// <summary>Client::Constants MesoMarketBasePrice (+0x6018, Define default 10000000: unit_1402ab440_constantsblocks.cpp:1010),
    /// the mesos of one base unit: the market price and the rows' unit price are per base unit.</summary>
    public long MesoMarketBasePrice = 10000000;
    /// <summary>Client::Constants MesoMarketProductUnit (+0x6078, no default: :1011), the mesos amounts the meso pages offer;
    /// the search page's first search asks for the first one (uiblackmarketpagemeso.cpp:153).</summary>
    public IReadOnlyList<long> MesoMarketProductUnit { get; private set; } = Array.Empty<long>();
    /// <summary>Client::Constants MesoMarketIconType (+0x60e8, default 0: :1012) and MesoMarketBuyPayType (+0x6140, default 3:
    /// :1013), the currency whose icon the rows' token price shows (FillCommonRow @0x140d6db30).</summary>
    public int MesoMarketIconType = 0, MesoMarketBuyPayType = 3;
    /// <summary>Client::Constants MesoMarketTokenDetailUrl (+0x6198, default "": :1014).</summary>
    public string MesoMarketTokenDetailUrl = "";

    /// <summary>
    /// Values&lt;__int64&gt;::Define (unit_1402ab440_constantsblocks.cpp:367) for MesoMarketProductUnit: the values of the keys
    /// MesoMarketProductUnit0, 1, ... up to the first key the tables do not have, each read whole.
    /// </summary>
    /// <param name="text">The constant's text, or null when it is not in the tables.</param>
    public static IReadOnlyList<long> MesoMarketUnits(Func<string, string> text)
    {
        var list = new List<long>();
        for (int i = 0; text("MesoMarketProductUnit" + i) is { } s; i++)
        {
            if (long.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long v)) list.Add(v);
            else list.Add(double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? (long)d : 0);
        }
        return list;
    }
    /// <summary>CGuildXmlData's property map: the accumulated exp (accumExp) by guild level, in level order.</summary>
    public SortedDictionary<int, int> GuildAccumExp => (guildLevels?.Value ?? GuildLevels.None).AccumExp;
    /// <summary>CGuildXmlData::GetProperty (by guild level): the property's fundMax (f28) and donationMax (f30).</summary>
    public Dictionary<int, GuildProperty> GuildProperties => (guildLevels?.Value ?? GuildLevels.None).Properties;

    /// <summary>The global client without feature GuildSystem01: the older guild levels (<see cref="OldGuildLevels"/>).</summary>
    public readonly bool OldGuilds;

    readonly BalanceView<GuildLevels> guildLevels;

    /// <summary>The guild levels, the connected server's numbers over the data's: experience, funds and donations at most.</summary>
    sealed class GuildLevels
    {
        public static readonly GuildLevels None = new(new(), new(), BalanceSet.Empty);
        public readonly SortedDictionary<int, int> AccumExp;
        public readonly Dictionary<int, GuildProperty> Properties;

        public GuildLevels(Dictionary<int, int> accumExp, Dictionary<int, GuildProperty> properties, BalanceSet set)
        {
            AccumExp = new(accumExp);
            Properties = new(properties);
            foreach (int level in properties.Keys)
                if (set.Row(BalanceSection.GuildProperty, level, 3) is { } n)
                    (AccumExp[level], Properties[level]) = ((int)n[0], Properties[level] with { FundMax = n[1], DonationMax = (int)n[2] });
            set.Compare(nameof(BalanceSection.GuildProperty), properties.Select(own => (set.Row(BalanceSection.GuildProperty, own.Key, 3) != null,
                (accumExp.GetValueOrDefault(own.Key), own.Value), (AccumExp.GetValueOrDefault(own.Key), Properties[own.Key]))));
        }
    }

    /// <summary>CGuildXmlData::GetLevelByExp (@0x1404d7130, guilddef_2.cpp:621): 0 without the table; the level of the first
    /// entry, in level order, whose accumExp is above <paramref name="exp"/>; else GetMaxLevel, the last level.</summary>
    public int GuildLevelByExp(int exp)
    {
        if (GuildAccumExp.Count == 0) return 0;
        foreach (var (level, accumExp) in GuildAccumExp)
            if (exp < accumExp) return level;
        return GuildAccumExp.Keys.Last();
    }
    /// <summary>Client::Constants UGCImgUploadSizeLimit / UGCImgFileCountCheck (Define defaults 1024, 300:
    /// unit_1402ab440_constantsblocks.cpp:772, :773): the largest width and height a UGC image may have, and the file count
    /// at which CUgcManager::RefreshLocalFiles warns (ugcmanager_4.cpp:2794).</summary>
    public int UGCImgUploadSizeLimit = 1024, UGCImgFileCountCheck = 300;
    /// <summary>Client::Constants TradeRequestDuration in seconds (Define default 20: unit_1402ab440_constantsblocks.cpp:891):
    /// the timer of the trade request box (CTradeManagerEx::OnTradeRequest, trademanagerex_1.cpp:385).</summary>
    public int TradeRequestDuration = 20;
    /// <summary>Client::Constants TradeMinMeso / TradeMaxMeso (Define defaults 100 and 300000000:
    /// unit_1402ab440_constantsblocks.cpp:1007, :1008): GetMinMesoOffer / GetMaxMesoOffer
    /// (unit_14087d0c0_trademesolimits.cpp, +0x5f00 / +0x5f60).</summary>
    public long TradeMinMeso = 100, TradeMaxMeso = 300000000;
    /// <summary>Client::Constants TradeFeePercent (Define default 10: unit_1402ab440_constantsblocks.cpp:1009):
    /// GetTradeFeePercent (+0x5fc0).</summary>
    public int TradeFeePercent = 10;
    /// <summary>Client::Constants StoreExpandMaxSlotCount (+0x44a8), StoreExpandPrice1Row (+0x4500), StoreDepositMax (+0x4558) and
    /// StoreWithdrawMax (+0x45b0), all Define default 0 (unit_1402ab440_constantsblocks.cpp:929-932): the bank's most extra slots,
    /// the price of an expansion and the most mesos one deposit / withdrawal moves.</summary>
    public int StoreExpandMaxSlotCount, StoreExpandPrice1Row, StoreDepositMax, StoreWithdrawMax;
    /// <summary>Client::Constants InventoryExpandPrice1Row (+0x6ee8, Define default 390: unit_1402ab440_constantsblocks.cpp:1055):
    /// the merets of a bag expand (Unk_Inventory::FUN_140a5d0f0).</summary>
    public long InventoryExpandPrice1Row = 390;
    /// <summary>Client::Constants ItemUnLockTime (Define default 259200, constantsblocks.cpp:1027): seconds an unlock request waits; the lock dialog shows it in hours.</summary>
    public uint ItemUnLockTime = 259200;
    /// <summary>Client::Constants CodiTabMaxDay (+0x88f0, Define default 999: unit_1402ab440_constantsblocks.cpp:1122):
    /// CEquipmentSlotLayerInfo::GetCodiTabMaxDay (@0x1411df8e0, equipment.cpp:2486), max days an outfit tab period may span.</summary>
    public uint CodiTabMaxDay = 999;
    /// <summary>table/job.xml and skilldata/*.xml (JobTable, SkillDataTable); empty without data.</summary>
    public readonly Skills.SkillTables Skills = Ms2.Ui.Skills.SkillTables.Empty;
    /// <summary>additional/*.xml (SkillDataTableCli GetAdditional / FUN_140aafef0); empty without data.</summary>
    public readonly Skills.AdditionalTable Additional = Ms2.Ui.Skills.AdditionalTable.Empty;
    readonly Ms2.Ui.Skills.AdditionalCache additionalCache;
    /// <summary>Table/stance.xml (StanceTable, stanceleveldata.cpp:137); empty without the file (the GMS2 data has none).</summary>
    public readonly Skills.StanceTable Stances = Ms2.Ui.Skills.StanceTable.Empty;
    /// <summary>Table/clubBuff.xml (CClubDataTable, clubcommon.cpp:1410): the club buffs; empty without the file.</summary>
    public readonly ClubBuffTable ClubBuffs = ClubBuffTable.Empty;

    Skills.JobPreviewTable jobPreviews;
    /// <summary>
    /// UIJobChangeDialog::LoadTables (@0x1419db600): Table/jobPreview.xml and korJobDescription.xml of the string folder
    /// (FUN_14071ae20; with several string languages the first whose file is there, as <see cref="DynamicActionReserved"/>),
    /// read on the first ask.
    /// </summary>
    public Skills.JobPreviewTable JobPreviews => jobPreviews ??= LoadJobPreviews();

    Skills.JobPreviewTable LoadJobPreviews()
    {
        if (packs == null) return Ms2.Ui.Skills.JobPreviewTable.Empty;
        XDocument Xml(string path) => packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)) : null;
        XDocument desc = null;
        foreach (var lang in strings?.Languages ?? Array.Empty<string>())
            if ((desc = Xml($"string/{lang}/korjobdescription.xml")) != null) break;
        return Ms2.Ui.Skills.JobPreviewTable.Parse(Xml("table/jobpreview.xml"), desc);
    }

    /// <summary>The per-install <see cref="Ms2.Ui.Skills.AdditionalCache"/> file of a data folder (the game sets it: user://uigen/KEY/...);
    /// null = none, the additional tables parse their XML on first use.</summary>
    public static Func<string, string> AdditionalCacheOf = _ => null;

    /// <summary>SkillDataTableCli's additional effects: ./Data/Xml/Additional/*.xml (not recursive), feature selected.
    /// The GMS2 data has no additional/: its effects are one file per id in additionaleffect/ (<see cref="Ms2.Ui.Skills.AdditionalTable.Gms2Folder"/>).</summary>
    internal static Ms2.Ui.Skills.AdditionalTable NewAdditionalTable(PackSet packs, Ms2.Ui.Skills.AdditionalCache cache = null)
    {
        List<string> files = null;
        List<string> In(string folder) => packs.List("Xml").Where(n => n.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && n.IndexOf('/', folder.Length) < 0 && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return new Ms2.Ui.Skills.AdditionalTable(
            () => files ??= In("additional/") is { Count: > 0 } kms ? kms : In(Ms2.Ui.Skills.AdditionalTable.Gms2Folder),
            path => packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)) : null,
            e => LobbyFeatures.IsEnabledByName(packs, (string)e.Attribute("feature")), cache, SpecialAbilityTypes(packs));
    }

    /// <summary>
    /// The &lt;SpecialAbility&gt; type names of the additional effects: GetSATypeByName @0x14081d2f0 over g_mapSANameToType,
    /// which FUN_14081c880 (specialability.cpp:101) fills from the rows 1-0xce of LoadSpecialAbilityStringTable (:131,
    /// table/specialAbilityStringTable.xml &lt;key id option valueType&gt;) by case-insensitive option name, a name's first row
    /// kept (std::map insert). The resolver gives 0 for an unknown name and for a row whose valueType is 0 (the
    /// m_bAllowAdditional test, additionalactionadditional.cpp:1240). A pack without the table (the GMS2 data) takes all rows of
    /// <see cref="Ms2.Ui.Skills.Gms2SpecialAbilities.DefaultRows"/>, those past the client's numbers too.
    /// </summary>
    internal static Func<string, int> SpecialAbilityTypes(PackSet packs)
    {
        const string table = "table/specialabilitystringtable.xml";
        return SpecialAbilityTypes(packs.Exists("Xml", table) ? GameStrings.Parse(packs.Read("Xml", table))
            : Ms2.Ui.Skills.Gms2SpecialAbilities.DefaultTable(), packs.Exists("Xml", table) ? 0xcf : Ms2.Ui.Skills.Gms2SpecialAbilities.DefaultRows.Length + 1);
    }

    /// <summary>The names of the rows with an id below <paramref name="end"/>: 0xcf for the client's table.</summary>
    internal static Func<string, int> SpecialAbilityTypes(XDocument doc, int end = 0xcf)
    {
        var rows = new Dictionary<int, (string Option, int ValueType)>();
        if (doc?.Root != null)
            foreach (var e in doc.Root.Elements("key"))
                if (int.TryParse((string)e.Attribute("id"), out int id) && id > 0 && id < end)
                    rows[id] = ((string)e.Attribute("option") ?? "", Ms2.Ui.Skills.Xml.Int(e, "valueType"));
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < end; i++)
            byName.TryAdd(rows.TryGetValue(i, out var r) ? r.Option : "", i);
        return name => byName.TryGetValue(name, out int t) && rows.TryGetValue(t, out var r) && r.ValueType != 0 ? t : 0;
    }

    /// <summary>FUN_14081dcd0 (specialability.cpp:467): whether the special ability's row (DAT_143ab1a40[id], filled by
    /// LoadSpecialAbilityStringTable at the row's id, :185-195) has valueType 2; false for an id without a row.</summary>
    public static Func<int, bool> SpecialAbilityPerMille(PackSet packs)
    {
        const string table = "table/specialabilitystringtable.xml";
        return SpecialAbilityPerMille(packs.Exists("Xml", table) ? GameStrings.Parse(packs.Read("Xml", table)) : null);
    }

    public static Func<int, bool> SpecialAbilityPerMille(XDocument doc)
    {
        var rows = new Dictionary<int, int>();
        if (doc?.Root != null)
            foreach (var e in doc.Root.Elements("key"))
                if (int.TryParse((string)e.Attribute("id"), out int id))
                    rows[id] = Ms2.Ui.Skills.Xml.Int(e, "valueType");
        return id => rows.TryGetValue(id, out int t) && t == 2;
    }

    /// <summary>One language's stringAdditionalDescription.xml as LoadLevelDescFiles reads it (see
    /// <see cref="AdditionalDescription"/>): per id, per level, the ParseSkillDesc tags; null without the file.
    /// The GMS2 data (its effects in additionaleffect/, no additional/) has no such file: its rows are split over
    /// string/&lt;lang&gt;/koradditionaldescription*.xml (13 files), read as one file.</summary>
    internal static Dictionary<uint, SortedDictionary<ushort, Dictionary<string, string>>> LevelDescFile(PackSet packs, string lang)
    {
        string entry = $"string/{lang}/stringadditionaldescription.xml";
        XElement root;
        if (packs.Exists("Xml", entry)) root = GameStrings.Parse(packs.Read("Xml", entry)).Root;
        else if (Gms2AdditionalDescFiles(packs, lang) is { Count: > 0 } split)
            root = new XElement("ms2", split.SelectMany(n => GameStrings.Parse(packs.Read("Xml", n)).Root?.Elements() ?? Enumerable.Empty<XElement>()));
        else return null;
        if (root?.Name != "ms2") return null;
        var file = new Dictionary<uint, SortedDictionary<ushort, Dictionary<string, string>>>();
        foreach (var e in FeatureElements.Collect(packs, root, "key", "id", "level"))
        {
            uint key = (uint)ReservedWords.Atoi((string)e.Attribute("id") ?? "");
            ushort lv = e.Attribute("level") is { } la ? (ushort)ReservedWords.Atoi((string)la) : (ushort)1;
            var desc = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in SkillDescTags)
                if ((string)e.Attribute(t) is { Length: > 0 } v) desc[t] = v.Replace("\\n", "\n");
            if (!file.TryGetValue(key, out var levels)) file[key] = levels = new SortedDictionary<ushort, Dictionary<string, string>>();
            levels[lv] = desc;
        }
        return file;
    }

    /// <summary>The GMS2 data's split additional descriptions of a language (string/&lt;lang&gt;/koradditionaldescription*.xml), in
    /// name order; empty for data with an additional/ folder (the KMS data, whose koradditionaldescription files are not read).</summary>
    internal static List<string> Gms2AdditionalDescFiles(PackSet packs, string lang)
    {
        var names = packs.List("Xml");
        if (names.Any(n => n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase))) return new List<string>();
        string prefix = $"string/{lang}/koradditionaldescription";
        return names.Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            && n.IndexOf('/', prefix.Length) < 0).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// CStringTable::FUN_141812290 (stringtable.cpp:774): the <paramref name="tag"/> text of an additional effect's level in
    /// stringAdditionalDescription.xml. LoadLevelDescFiles (:1171) reads the available &lt;key&gt; rows one per id and level
    /// (FUN_14028fd90: a later one replaces the kept one when SelectFeatureElement picks it), each with the ParseSkillDesc
    /// tags (:1289; non-empty, "\n" as a line break). FUN_141815160 (:1216) takes the level's row, else FUN_141815330: the
    /// row of the highest level not above it ("" when the first is higher). The text's object words are replaced on first
    /// use (CDesc::FUN_141813a30, :574). "tooltipDescription" is then filled with the level's comma separated stringParam
    /// (FUN_141813790, :984), and "name" gets "$level$" replaced by the level (ReplaceLevelToken). With several string
    /// languages, the first language that has the effect is used (the client loads one language's file).
    /// </summary>
    public string AdditionalDescription(uint id, ushort level, string tag)
    {
        var langs = strings?.Languages ?? Array.Empty<string>();
        SortedDictionary<ushort, Dictionary<string, string>> byLevel = null;
        if (additionalCache?.Valid == true)
        {
            // the cache: the first language whose file has the id, decoded once; two threads that decode it at once keep the
            // first copy (GameTables.Shared)
            var descs = LazyInitializer.EnsureInitialized(ref levelDescs, () => new());
            if (!descs.TryGetValue(id, out byLevel))
            {
                foreach (var lang in langs)
                    if ((byLevel = additionalCache.ReadDesc(lang.ToLowerInvariant(), id)) != null) break;
                byLevel = descs.GetOrAdd(id, byLevel);
            }
        }
        else
        {
            if (levelDescs == null)
            {
                // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
                var built = new System.Collections.Concurrent.ConcurrentDictionary<uint, SortedDictionary<ushort, Dictionary<string, string>>>();
                foreach (var lang in langs)
                    if (LevelDescFile(packs, lang) is { } file)
                        foreach (var (k, v) in file) built.TryAdd(k, v);
                levelDescs = built;
            }
            levelDescs.TryGetValue(id, out byLevel);
        }
        byLevel = WithUpdatedLevels(id, byLevel);
        string text = "";
        if (byLevel != null)
        {
            Dictionary<string, string> d = null;
            if (!byLevel.TryGetValue(level, out d))
                foreach (var (lv, row) in byLevel)
                {
                    if (level < lv) break;
                    d = row;
                }
            if (d != null && d.TryGetValue(tag, out var t))
            {
                if (t.Contains('$')) t = ObjectWords(t);
                text = t;
            }
        }
        if (string.Equals(tag, "tooltipDescription", StringComparison.OrdinalIgnoreCase)
            && Additional.GetLevel(id, level) is { StringParam.Length: > 0 } lvData)
            text = Ms2.Quest.ClientFormat.Format(text, lvData.StringParam.Split(',').Cast<object>().ToArray());
        if (string.Equals(tag, "name", StringComparison.OrdinalIgnoreCase))
            text = text.Replace("$level$", level.ToString(CultureInfo.InvariantCulture));
        return text;
    }
    /// <summary>ParseSkillDesc (stringtable.cpp:1289): "name" (read first by FUN_141815650) and its tags.</summary>
    static readonly string[] SkillDescTags = { "name", "uiDescription", "mainDescription", "functionDescription", "tooltipDescription", "guideDescription" };
    System.Collections.Concurrent.ConcurrentDictionary<uint, SortedDictionary<ushort, Dictionary<string, string>>> levelDescs;

    /// <summary>CStringTable::FUN_141811980(4, id): the skill's name (string table 4 "skillName"); "" when unknown.</summary>
    public string SkillName(uint id) => Lazy(ref skillNames, "skillname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";

    /// <summary>
    /// CDynamicActionData::Find (@0x140347050, dynamicactiondata.cpp) for the skill: the row's "reserved" action paths,
    /// each "/" + one part of the attribute split at "|" (FUN_14025a680, CStringW::Tokenize: empty parts skipped);
    /// null when no row has the skill. The rows are CDynamicActionData::Load's (@0x140347180): korDynamicAction.xml of
    /// the string folder (FUN_14071ae20), the &lt;key&gt; children of &lt;ms2&gt; picked by FUN_14028faa0(root, "key",
    /// "skillID"), and Find takes the first row in that order. With several string languages, the first language whose
    /// file loads is the client's (it loads one language's file); the words of the other languages' files in the chain
    /// (the string language, English, Korean) follow it, so a word typed in any of them runs the emotion
    /// (<see cref="AddOtherLanguageWords"/>). The first word stays the string language's, which is the one the UI shows.
    /// Retail deviation: the client reads only its own language's file.
    /// </summary>
    public IReadOnlyList<string> DynamicActionReserved(uint skillId)
    {
        if (dynamicActions == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<uint, string[]>();
            foreach (var lang in strings?.Languages ?? Array.Empty<string>())
            {
                string entry = $"string/{lang}/kordynamicaction.xml";
                if (!packs.Exists("Xml", entry)) continue;
                var root = GameStrings.Parse(packs.Read("Xml", entry)).Root;
                if (root == null || root.Name.LocalName != "ms2") break;      // no <ms2>: Load returns with no rows
                foreach (var e in FeatureElements.Collect(packs, root, "key", "skillID"))
                {
                    uint id = unchecked((uint)ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""));
                    if (built.ContainsKey(id)) continue;      // Find: the first row with the id
                    string[] parts = ((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++) parts[i] = "/" + parts[i];
                    built[id] = parts;
                }
                break;
            }
            AddOtherLanguageWords(built);
            dynamicActions = built;
        }
        return dynamicActions.TryGetValue(skillId, out var r) ? r : null;
    }
    Dictionary<uint, string[]> dynamicActions;

    /// <summary>
    /// The reserved words of every string language in the chain (the string language, English, Korean) added after the
    /// client's own file's words, "/"-prefixed and without a word the row already has (CompareNoCase, the way the typed
    /// command is matched); a skill the client's file has no row for gets a row of them. A row of another locale than the
    /// client's is read here too: the English file tags the words of many emotions NA ("hi|hello|greet|wave" of 90200011), which a
    /// KR client's IsElementAvailable drops. Retail deviation: the client reads one language's file only, so on KMS data
    /// the English words typed in chat did nothing there. A word the client's own file gives an emotion is not added to another
    /// emotion: the typed command takes the first valid emotion in list order that has the word, so an added word on an earlier
    /// emotion would take it over.
    /// </summary>
    void AddOtherLanguageWords(Dictionary<uint, string[]> built)
    {
        var added = new Dictionary<uint, List<string>>();
        // a word the client's own file gives an emotion stays that emotion's: added to an earlier emotion of the list it would
        // run that one instead (kr "wave" = 90200046, en "wave" also on 90200011)
        var clientWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var words in built.Values) clientWords.UnionWith(words);
        foreach (var lang in strings?.Languages ?? Array.Empty<string>())
        {
            string entry = $"string/{lang}/kordynamicaction.xml";
            if (!packs.Exists("Xml", entry)) continue;
            var root = GameStrings.Parse(packs.Read("Xml", entry)).Root;
            if (root == null || root.Name.LocalName != "ms2") continue;
            foreach (var e in root.Elements("key"))
            {
                if (!FeatureElements.IsAvailable(packs, "", (string)e.Attribute("feature") ?? "")) continue;
                uint id = unchecked((uint)ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""));
                if (!added.TryGetValue(id, out var list))
                {
                    added[id] = list = new List<string>();
                    if (built.TryGetValue(id, out var own)) list.AddRange(own);
                }
                foreach (var part in ((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string word = "/" + part;
                    if (!clientWords.Contains(word) && !list.Exists(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) list.Add(word);
                }
            }
        }
        foreach (var (id, list) in added) built[id] = list.ToArray();
    }

    /// <summary>WeddingEmotionTable (Table/weddingEmotion.xml, weddingemotiondata.cpp:68), loaded on first use.</summary>
    public WeddingEmotionTable WeddingEmotions => weddingEmotions ??= WeddingEmotionTable.Load(packs);
    WeddingEmotionTable weddingEmotions;

    /// <summary>The chat emoticon tables (ChatEmoticonCachedData, chatemoticontable.cpp), loaded on first use.</summary>
    public Ms2.Ui.ChatEmoticons.ChatEmoticonTable ChatEmoticonData => chatEmoticons ??= Ms2.Ui.ChatEmoticons.ChatEmoticonTable.Load(packs, strings?.Languages);
    Ms2.Ui.ChatEmoticons.ChatEmoticonTable chatEmoticons;
    /// <summary>CStringTable::FUN_141811980(7, id): string table 7 "popupMenu" (a popup menu item's label); "" when unknown.</summary>
    /// <summary>CStringTable::FUN_141811980(0x2f, id): stringMasteryReceipeName, empty when none.</summary>
    public string MasteryRecipeName(int id) => Lazy(ref masteryRecipeNames, "stringmasteryreceipename", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> masteryRecipeNames;
    /// <summary>CStringTable::FUN_141811980(0x48, id): stringColorPalette, a palette colour's name; empty when none.</summary>
    public string ColorPaletteName(int id) => Lazy(ref colorPaletteNames, "stringcolorpalette", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> colorPaletteNames;
    /// <summary>CStringTable::FUN_141811980(0x32, id): string table 50 "stringUgcCubeCategory", a housing category's name;
    /// empty when none.</summary>
    public string UgcCubeCategoryName(int id) => Lazy(ref ugcCubeCategoryNames, "stringugccubecategory", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> ugcCubeCategoryNames;
    /// <summary>CItemDataTable's colour palettes by colorSN, loaded on first use (a test may set its own).</summary>
    public Ms2.Ui.Items.ColorPaletteTable ColorPalettes
    {
        get => colorPalettes ??= packs == null ? Ms2.Ui.Items.ColorPaletteTable.Empty : new Ms2.Ui.Items.ColorPaletteTable(packs);
        set => colorPalettes = value;
    }
    Ms2.Ui.Items.ColorPaletteTable colorPalettes;
    public string PopupMenuName(int id) => Lazy(ref popupMenuNames, "popupmenu", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    /// <summary>CStringTable::FUN_141811980(8, id): string table 8 "slotName" (a weapon kind's name); "" when unknown.</summary>
    Dictionary<string, string> setItemNames;
    /// <summary>CStringTable::GetSetItemName(id, "name") (stringtable.cpp:827): SetItemName.xml.</summary>
    public string SetItemName(int id) => Lazy(ref setItemNames, "setitemname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> ugcMapSetItemNames;
    /// <summary>CStringTable::GetUGCMapSetItemName(id, "name") (stringtable.cpp:840): UGCMapSetItemName.xml.</summary>
    public string UgcMapSetItemName(int id) => Lazy(ref ugcMapSetItemNames, "ugcmapsetitemname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    public string SlotName(int id) => Lazy(ref slotNames, "slotname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    /// <summary>The "name" text of the skill's row in stringSkillDescription.xml (CStringTable::GetSkillDescription
    /// @stringtable.cpp:750 reads the tag "name"); null when the skill has no row.</summary>
    public string SkillDescriptionText(uint id) => updated is { } u && u.SkillNames.TryGetValue((int)id, out var now) ? now : Lazy(ref skillDescs, "stringskilldescription", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : null;

    /// <summary>
    /// The GMS2 data's skill description of a level: it has no stringSkillDescription.xml in any language, only
    /// string/&lt;lang&gt;/korskilldescription*.xml (13 files) with a &lt;key id level uiDescription&gt; row per skill level, the text
    /// already filled (no {n} field in any of the 5943 rows). The available rows (one per id and level, as LoadLevelDescFiles
    /// keeps them) are read as one file; only the level's own row is taken (CStringTable::FUN_141815160 of the global client
    /// has no fall back to a lower level, stringtable.cpp:1526); "\n" is a line break. Null for data with a stringSkillDescription.xml
    /// (the KMS data, whose korskilldescription files the client does not read) and for a skill or level without a row.
    /// The tooltip asks for the tag "uiDescription" (ASTooltip::SetSkillDescription @gms 0x1405413a0; "name" in the Korean one).
    /// </summary>
    public string Gms2SkillDescription(uint id, ushort level)
    {
        if (gms2SkillDescs == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<uint, Dictionary<ushort, string>>();
            var langs = strings?.Languages ?? Array.Empty<string>();
            if (packs != null && !langs.Any(l => packs.Exists("Xml", $"string/{l}/stringskilldescription.xml")))
                foreach (var lang in langs)
                {
                    string prefix = $"string/{lang}/korskilldescription";
                    var files = packs.List("Xml").Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', prefix.Length) < 0).OrderBy(n => n, StringComparer.Ordinal).ToList();
                    if (files.Count == 0) continue;
                    var root = new XElement("ms2", files.SelectMany(n => GameStrings.Parse(packs.Read("Xml", n)).Root?.Elements() ?? Enumerable.Empty<XElement>()));
                    var file = new Dictionary<uint, Dictionary<ushort, string>>();
                    foreach (var e in FeatureElements.Collect(packs, root, "key", "id", "level"))
                    {
                        if ((string)e.Attribute("uiDescription") is not { Length: > 0 } text) continue;
                        uint key = (uint)ReservedWords.Atoi((string)e.Attribute("id") ?? "");
                        ushort lv = e.Attribute("level") is { } la ? (ushort)ReservedWords.Atoi((string)la) : (ushort)1;
                        if (!file.TryGetValue(key, out var levels)) file[key] = levels = new Dictionary<ushort, string>();
                        levels[lv] = text.Replace("\\n", "\n");
                    }
                    foreach (var (k, v) in file) built.TryAdd(k, v);    // the first language that has the skill
                }
            gms2SkillDescs = built;
        }
        if (!gms2SkillDescs.TryGetValue(id, out var byLevel)) return null;
        return byLevel.GetValueOrDefault(level);
    }
    Dictionary<uint, Dictionary<ushort, string>> gms2SkillDescs;

    /// <summary>
    /// CStringTable::GetItemDescription (stringtable.cpp:737): the <paramref name="tag"/> text of the item's row in
    /// korItemDescription.xml (<see cref="ItemDescriptions"/>), "" without one. The text is returned with its object words
    /// replaced (CDesc::FUN_141813a30, :574: ReplaceObjectWords on first use); a text read once is kept. The words for a finger
    /// (<see cref="TouchWords"/>, ours) come after that, so what is kept is the data's.
    /// </summary>
    public string ItemDescription(int id, string tag)
    {
        int t = Array.IndexOf(Ms2.Ui.Items.ItemDescriptionTable.Tags, tag);
        if (t < 0) return "";
        long key = (long)id << 3 | (uint)t;
        lock (itemDescTexts)
            if (itemDescTexts.TryGetValue(key, out var kept)) return TouchWords.Shown(ReservedWords.ReplaceGenderForms(kept));
        var up = updated;
        string text = (up != null && up.Items.TryGetValue(id, out var row) ? row.GetValueOrDefault(tag) : ItemDescriptions.Text(id, t)) ?? "";
        if (text.Contains('$')) text = ReservedWords.ReplaceObjectWords(text);
        lock (itemDescTexts) if (up == updated && !itemDescTexts.TryAdd(key, text)) text = itemDescTexts[key];
        return TouchWords.Shown(ReservedWords.ReplaceGenderForms(text));
    }
    readonly Dictionary<long, string> itemDescTexts = new();
    Ms2.Ui.Items.ItemDescriptionTable itemDescriptions;
    /// <summary>Gives these tables the item descriptions to use before the first read, for the tests (a table of their
    /// own: the shared one is left as it is).</summary>
    internal void UseItemDescriptions(Ms2.Ui.Items.ItemDescriptionTable rows) => System.Threading.Volatile.Write(ref itemDescriptions, rows);
    /// <summary>The item description rows of the string languages (<see cref="Ms2.Ui.Items.ItemDescriptionTable"/>): the install's
    /// cache file, read on first use (the field's prefetch, <see cref="PrefetchItemTooltip"/>).</summary>
    public Ms2.Ui.Items.ItemDescriptionTable ItemDescriptions => Once(ref itemDescriptions,
        () => packs == null ? Ms2.Ui.Items.ItemDescriptionTable.Empty : Ms2.Ui.Items.ItemDescriptionTable.Load(packs, strings?.Languages ?? Array.Empty<string>()));

    /// <summary>The tables an item tooltip reads, read once each: a thread that asks for one while another reads it waits
    /// for that read instead of reading the files again (the field's prefetch reads them on a worker).</summary>
    readonly object tooltipGate = new();
    T Once<T>(ref T field, Func<T> make) where T : class
    {
        var v = System.Threading.Volatile.Read(ref field);
        if (v != null) return v;
        lock (tooltipGate)
        {
            if (field == null) System.Threading.Volatile.Write(ref field, make());
            return field;
        }
    }
    readonly PackSet packs;
    /// <summary>The data set the tables are read from; null for tables made without one.</summary>
    internal PackSet DataPacks => packs;
    ReservedWords reservedWords;
    /// <summary>The reserved word table for value words (CReservedWordTable), over these string tables.</summary>
    public ReservedWords ReservedWords => reservedWords ??= new ReservedWords(strings, null);

    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords (@0x1416fb300, reservedwordtable.cpp:253): expands object
    /// words ($item:, $map:, ...) then value words ($MyPCName$, ...) on <paramref name="text"/>.</summary>
    public string ReplaceObjectAndValueWords(string text, string playerName = null) =>
        string.IsNullOrEmpty(text) ? text ?? "" : ReservedWords.ReplaceValueWords(ReservedWords.ReplaceObjectWords(text), playerName);

    GameStrings strings;
    Dictionary<string, string> skillNames, slotNames, skillDescs, popupMenuNames;
    /// <summary>CStringTable::FUN_141811980(13, id): string table 13 "categoryName", a shop tab's name (CShopCategoryTable
    /// TabInfo::GetName, shopcategorytable.cpp:152); "" when unknown.</summary>
    public string CategoryName(int id) => Lazy(ref categoryNames, "categoryname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    /// <summary>CStringTable::FUN_141811980(0x53, id): string table 83 "stringShopTitle", a shop's title by shop id; "" when unknown.</summary>
    public string ShopTitle(int id) => Lazy(ref shopTitles, "stringshoptitle", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> categoryNames, shopTitles;
    /// <summary>CStringTable::FUN_141811980(0x40, id): string table 64 "StringBoardText" (an npc shop's event talk, GetTalk); "" when
    /// unknown.</summary>
    public string StringBoardText(int id) => Lazy(ref boardTexts, "stringboardtext", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> boardTexts;
    /// <summary>CStringTable::FUN_141811980(0x4d, id): string table 77 "jobGroupName", a job group's name (1 Beginner, 10
    /// Knight ... 110, 999); "" when unknown.</summary>
    public string JobGroupName(int id) => Lazy(ref jobGroupNames, "jobgroupname", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> jobGroupNames;
    /// <summary>CStringTable::FUN_141811980(0x27, id): string table 39 "nametagSymbolTitle", a name tag symbol's name; ""
    /// when unknown.</summary>
    public string NametagSymbolTitle(int id) => Lazy(ref nametagSymbolTitles, "nametagsymboltitle", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> nametagSymbolTitles, nametagSymbolDescs;
    /// <summary>CStringTable::FUN_141811980(0x28, id): string table 40 "nametagSymbolDesc", how a name tag symbol is unlocked; ""
    /// when unknown.</summary>
    public string NametagSymbolDesc(int id) => Lazy(ref nametagSymbolDescs, "nametagsymboldesc", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n)
        ? ReservedWords.ReplaceGenderForms(n) ?? "" : "";

    /// <summary>CStringTable::FUN_141811980(2, id): the npc name (string table 2, npcname.xml), "" when unknown.</summary>
    public string NpcName(int id) => (npcNames ??= SharedOrEmpty("npcname")).TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    /// <summary>CStringTable::FUN_141811980(0x13, id): the npc title (string table 0x13, npctitle.xml), "" when unknown.</summary>
    public string NpcTitle(int id) => (npcTitles ??= SharedOrEmpty("npctitle")).TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    /// <summary>FUN_1401aa6a0 (arcademaindata.cpp:62): "&lt;title&gt; &lt;name&gt;", or the name alone when the npc has no title.</summary>
    public string NpcNameWithTitle(int id) => NpcTitle(id) is { Length: > 0 } t ? t + " " + NpcName(id) : NpcName(id);
    IReadOnlyDictionary<string, string> npcNames, npcTitles;

    IReadOnlyDictionary<string, string> SharedOrEmpty(string table) => strings?.Shared(table) ?? new Dictionary<string, string>();
    /// <summary>CStringTable::FUN_141811980(0x47, id): the quest dispatch box text (string table 71 QuestDispatchScript,
    /// questdispatchscript.xml), "" when unknown.</summary>
    public string QuestDispatchScript(int id) => Lazy(ref questDispatchScripts, "questdispatchscript", "name").TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) ? n ?? "" : "";
    Dictionary<string, string> questDispatchScripts;
    /// <summary>CStringTable::FUN_141811980(0x23 / 0x24 / 0x25, id): string tables 35 "recommendContentsName", 36
    /// "recommendContentsSearch" and 37 "recommendContentsTooltip", a level-up guide row's label, world map search text and
    /// tooltip; "" when unknown.</summary>
    public string RecommendContentsName(int id) => Recommend(ref recommendNames, "recommendcontentsname", id);
    public string RecommendContentsSearch(int id) => Recommend(ref recommendSearches, "recommendcontentssearch", id);
    public string RecommendContentsTooltip(int id) => Recommend(ref recommendTooltips, "recommendcontentstooltip", id);
    /// <summary>A recommend-contents string; texts holding "$" get the object words, as CStringTable::Load @0x141810f70
    /// does for every table at load.</summary>
    string Recommend(ref Dictionary<string, string> d, string table, int id)
    {
        var t = Lazy(ref d, table, "name");
        if (!t.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var n) || n == null) return "";
        if (n.Contains('$')) n = ObjectWords(n);
        return n;
    }
    Dictionary<string, string> recommendNames, recommendSearches, recommendTooltips;
    NametagSymbols nametagSymbols;
    FishTable fish;
    TitleTags titleTags;
    Ms2.Ui.Skills.MagicPathTable magicPaths;
    /// <summary>CSkillSetTable (Table/skillSet.xml): the skill sets a mount (and other content) puts on the quick slots.</summary>
    public Ms2.Ui.Skills.SkillSetTable SkillSets => skillSets ??= packs == null ? new Ms2.Ui.Skills.SkillSetTable() : Ms2.Ui.Skills.SkillSetTable.Load(packs);
    Ms2.Ui.Skills.SkillSetTable skillSets;

    /// <summary>The magic paths (LoadMagicPath, Table/magicPath.xml, no feature filter), read on first use.</summary>
    public Ms2.Ui.Skills.MagicPathTable MagicPaths => magicPaths ??= packs == null ? Ms2.Ui.Skills.MagicPathTable.Empty
        : new Ms2.Ui.Skills.MagicPathTable(Xml("table/magicpath.xml"));
    /// <summary>CFishingTable's fish and habitat maps (Table/fish.xml, fishHabitat.xml), read on first use.</summary>
    public FishTable Fish => fish ??= packs == null ? FishTable.Empty
        : new FishTable(Xml("table/fish.xml"), Xml("table/fishhabitat.xml"), e => FeatureElements.IsAvailable(packs, e));
    /// <summary>CTitleTable's tags (Table/titleTag.xml), read on first use.</summary>
    public TitleTags TitleTags => titleTags ??= packs == null ? TitleTags.Empty
        : new TitleTags(Xml("table/titletag.xml"), e => FeatureElements.IsAvailable(packs, e));
    Hud.SmartPushTable smartPush;
    /// <summary>CSmartPushTable (Table/smartPush.xml, smartpushtable.cpp:105), read on first use. GetXmlPath looks in the locale
    /// folder first, as for multicontrol above; the packs hold the file only as table/kr/smartpush.xml.</summary>
    public Hud.SmartPushTable SmartPush => smartPush ??= packs == null ? Hud.SmartPushTable.Empty
        : new Hud.SmartPushTable(
            Xml(TablePath.Resolve(packs, "smartpush.xml") ?? "table/smartpush.xml"),
            e => FeatureElements.IsAvailable(packs, e),
            Xml(TablePath.Resolve(packs, "autoactionpricepackage.xml") ?? "table/autoactionpricepackage.xml"), balance);
    Ms2.Ui.Items.ItemEnchantTransformTable enchantTransform;
    /// <summary>CItemEnchantTransformTable (GetXmlPath("Table", "ItemEnchantTransform.xml"), the locale folder first as for
    /// smartPush above), read on first use.</summary>
    public Ms2.Ui.Items.ItemEnchantTransformTable EnchantTransform => Once(ref enchantTransform, () => packs == null ? Ms2.Ui.Items.ItemEnchantTransformTable.Empty
        : Piece("enchanttransform", ParseEnchantTransform));
    Ms2.Ui.Items.ItemEnchantTransformTable ParseEnchantTransform() => new(Xml(TablePath.Resolve(packs, "itemenchanttransform.xml") ?? "table/itemenchanttransform.xml"), e => FeatureElements.IsAvailable(packs, e));
    /// <summary>Internal so a test can give a table when the data set ships no Table/enchantScrollRecipe.xml.</summary>
    internal Ms2.Ui.Items.EnchantScrollTable enchantScrolls;
    /// <summary>CEnchantScrollTable's scrolls (GetXmlPath("Table", "enchantScroll.xml"), the locale folder first), read on
    /// first use.</summary>
    public Ms2.Ui.Items.EnchantScrollTable EnchantScrolls => enchantScrolls ??= packs == null ? Ms2.Ui.Items.EnchantScrollTable.Empty
        : new Ms2.Ui.Items.EnchantScrollTable(TableXml("enchantscroll.xml"), e => FeatureElements.IsAvailable(packs, e),
            TableXml("enchantscrollrecipe.xml"), id => Items.Get(id), enchantScrollRecipeFactor);
    Ms2.Ui.Items.ItemExtractionTable extraction;
    /// <summary>CItemExtractionTable (GetXmlPath("Table", "itemExtraction.xml"), the locale folder first), read on first use.</summary>
    public Ms2.Ui.Items.ItemExtractionTable Extraction => Once(ref extraction, () => packs == null ? Ms2.Ui.Items.ItemExtractionTable.Empty
        : Piece("itemextraction", ParseExtraction));
    Ms2.Ui.Items.ItemExtractionTable ParseExtraction() => new(Xml(TablePath.Resolve(packs, "itemextraction.xml") ?? "table/itemextraction.xml"));
    Ms2.Ui.Items.SetItemTable setItems;
    /// <summary>SetItemTable (GetXmlPath("Table", "SetItemInfo.xml"), the locale folder first), read on first use, with GMS2's
    /// table/setitemoption.xml parts.</summary>
    public Ms2.Ui.Items.SetItemTable SetItems => Once(ref setItems, () => packs == null ? Ms2.Ui.Items.SetItemTable.Empty
        : Piece("setitems", ParseSetItems));
    Ms2.Ui.Items.SetItemTable ParseSetItems() => new(Xml(TablePath.Resolve(packs, "setiteminfo.xml") ?? "table/setiteminfo.xml"),
            (p, c, k) => FeatureElements.Collect(packs, p, c, k), e => FeatureElements.IsAvailable(packs, e), StatOption, k => ItemOptions.SpecialOption(k),
            Xml(TablePath.Resolve(packs, "setitemoption.xml") ?? "table/setitemoption.xml"));
    HousingTable housing;
    /// <summary>CItemDataTable::GetHousing: the install items' housing rows (<see cref="HousingTable"/>), read on first use;
    /// null without packs.</summary>
    public HousingTable Housing => Once(ref housing, () => packs == null ? null : new HousingTable(packs, () => Piece("housing", () => HousingTable.ReadFiles(packs))));
    CubeInteriorTable cubeInteriors;
    /// <summary>UGCCubeCategoryTable's interiors (GetInterior(category)->m_nRequireLevel, <see cref="CubeInteriorTable"/>),
    /// read on first use; null without packs.</summary>
    public CubeInteriorTable CubeInteriors => cubeInteriors ??= packs == null ? null : new CubeInteriorTable(packs);
    CubeCategoryTable cubeCategories;
    /// <summary>UGCCubeCategoryTable's menus, sorts and tabs (<see cref="CubeCategoryTable"/>, IsElementAvailable through
    /// <see cref="FeatureElements"/>), read on first use; null without packs.</summary>
    public CubeCategoryTable CubeCategories => cubeCategories ??= packs == null ? null
        : new CubeCategoryTable(packs, e => FeatureElements.IsAvailable(packs, e));

    readonly Dictionary<int, Ms2.Formats.World.ObjectData> objectData = new();
    /// <summary>GetObjectData(objCode) (@0x140704ec0, <see cref="Ms2.Formats.World.ObjectData"/>): null for id 0, without
    /// packs or without the file. Cached by id.</summary>
    public Ms2.Formats.World.ObjectData ObjectDataOf(int objCode)
    {
        if (objCode == 0 || packs == null) return null;
        lock (objectData)
        {
            if (!objectData.TryGetValue(objCode, out var d))
                objectData[objCode] = d = Ms2.Formats.World.ObjectData.Load(packs, (uint)objCode);
            return d;
        }
    }

    /// <summary>
    /// <see cref="ObjectDataOf"/> as read by HasStateChangePermission (objectdata.cpp:541: StateChangeActionPermissionType
    /// == 1) and IsTriggerControlEnabled (:523: enableTriggerControl != 0); both false for id 0, with no file or no
    /// FunctionCube.
    /// </summary>
    public (bool StateChange, bool TriggerControl) ObjectCubeRights(int objCode) =>
        ObjectDataOf(objCode)?.Cube is { Enabled: true } cube ? (cube.StateChangePermission == 1, cube.EnableTriggerControl != 0) : default;

    Ms2.Ui.Items.BankTable banks;
    /// <summary>CBankTable's bank rows (GetXmlPath("Table", "bankType.xml"), the locale folder first), read on first use.</summary>
    public Ms2.Ui.Items.BankTable Banks => banks ??= packs == null ? Ms2.Ui.Items.BankTable.Empty
        : new Ms2.Ui.Items.BankTable(Xml(TablePath.Resolve(packs, "banktype.xml") ?? "table/banktype.xml"));

    /// <summary>GetBankSlotCount (@0x1408b6200) of an item id: 0 for 0 or an item without data.</summary>
    public int BankSlotCount(int itemId) => itemId == 0 ? 0 : Banks.SlotCountOf(Items.Get(itemId));

    Ms2.Ui.Items.UgcDesignTable ugcDesigns;
    /// <summary>CUGCDesignTable (GetXmlPath("Table", "UGCDesign.xml"), the locale folder first), read on first use.</summary>
    public Ms2.Ui.Items.UgcDesignTable UgcDesigns => ugcDesigns ??= packs == null ? Ms2.Ui.Items.UgcDesignTable.Empty
        : new Ms2.Ui.Items.UgcDesignTable(packs, Xml(TablePath.Resolve(packs, "ugcdesign.xml") ?? "table/ugcdesign.xml"), UgcShopSellMaxPrice);
    Ms2.Ui.Items.UgcMapSetItemTable ugcMapSetItems;
    /// <summary>CUGCMapSetItemTable (GetXmlPath("Table", "UGCMapSetItem.xml"), the locale folder first), read on first use.</summary>
    public Ms2.Ui.Items.UgcMapSetItemTable UgcMapSetItems => ugcMapSetItems ??= packs == null ? Ms2.Ui.Items.UgcMapSetItemTable.Empty
        : new Ms2.Ui.Items.UgcMapSetItemTable(Xml(TablePath.Resolve(packs, "ugcmapsetitem.xml") ?? "table/ugcmapsetitem.xml"));
    Ms2.Ui.Items.ItemMergeOptionTable mergeOptions;
    /// <summary>CItemMergeOptionTable (GetXmlPath("Table", "itemMergeOptionBase.xml"), the locale folder first, and the GMS2
    /// data's itemMergeOptionMaterial.xml where it has one), read on first use.</summary>
    public Ms2.Ui.Items.ItemMergeOptionTable MergeOptions => Once(ref mergeOptions, () => packs == null ? Ms2.Ui.Items.ItemMergeOptionTable.Empty
        : Piece("mergeoptions", ParseMergeOptions));
    Ms2.Ui.Items.ItemMergeOptionTable ParseMergeOptions() => new(Xml(TablePath.Resolve(packs, "itemmergeoptionbase.xml") ?? "table/itemmergeoptionbase.xml"),
            (p, c, k) => FeatureElements.Collect(packs, p, c, k), ItemOptions.FindStatByName, ItemOptions.FindSpecialByName,
            TablePath.Resolve(packs, Ms2.Ui.Items.ItemMergeOptionTable.MaterialFile) is { } material ? Xml(material) : null);
    Ms2.Ui.Skills.SkillTierOptionTable skillTiers;
    /// <summary>The item skill level-up tiers (LoadItemOptionSkillTier @0x14080bc00: GetXmlPath("Table",
    /// "itemOptionSkillTier.xml"), the locale folder first), read on first use.</summary>
    public Ms2.Ui.Skills.SkillTierOptionTable SkillTiers => skillTiers ??= packs == null ? Ms2.Ui.Skills.SkillTierOptionTable.Empty
        : new Ms2.Ui.Skills.SkillTierOptionTable(Xml(TablePath.Resolve(packs, "itemoptionskilltier.xml") ?? "table/itemoptionskilltier.xml"),
            e => FeatureElements.IsAvailable(packs, e), Skills.Jobs);
    Dictionary<int, Ms2.Ui.Items.ItemRemakeScrollData> remakeScrolls;
    /// <summary>CItemRemakeScrollTable::GetData (itemremakescrolldata.cpp:200): Load (@0x140615700, :148) reads
    /// Table/itemRemakeScroll.xml's &lt;remakeScroll&gt; rows whose feature is on (IsElementFeatureEnabled), id not 0: minLv and
    /// maxLv as unsigned shorts, the rank, slot and item lists split at ',' (XmlTokenList), onlyPet, representOpValue, addOpKind
    /// and addOpValue (XmlValue, the number); the last row of an id kept; null for no row. Read on first use.</summary>
    public Ms2.Ui.Items.ItemRemakeScrollData RemakeScroll(int id)
    {
        if (remakeScrolls == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, Ms2.Ui.Items.ItemRemakeScrollData>();
            if (TableXml("itemremakescroll.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("remakeScroll"))
                {
                    if (!FeatureElements.IsAvailable(packs, "", (string)e.Attribute("feature") ?? "")) continue;
                    int key = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("id") ?? "");
                    if (key == 0) continue;
                    static uint[] List(string s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => (uint)Ms2.Ui.Items.ItemData.Atoi(t)).ToArray();
                    int Num(string name) => Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute(name) ?? "");
                    built[key] = new Ms2.Ui.Items.ItemRemakeScrollData((ushort)Num("minLv"), (ushort)Num("maxLv"),
                        List((string)e.Attribute("rank")), List((string)e.Attribute("slot")), Num("onlyPet"),
                        List((string)e.Attribute("item")), Num("representOpValue"), Num("addOpKind"), Num("addOpValue"));
                }
            remakeScrolls = built;
        }
        return remakeScrolls.TryGetValue(id, out var r) ? r : null;
    }
    Dictionary<int, Ms2.Ui.Items.ItemSocketScrollData> socketScrolls;
    /// <summary>CItemSocketScrollTable::GetData (itemsocketscrolldata.cpp): Load (@0x140624cc0, :136) reads
    /// Table/itemSocketScroll.xml's &lt;scroll&gt; rows that IsElementAvailable keeps (the locale and the feature), id not 0, with
    /// CItemSocketScrollData::Read (@0x140624810): type (XmlValue, the number), minLv and maxLv as unsigned shorts, the slot and
    /// rank lists split at ',' (XmlTokenList), tradableCountDeduction (XmlGetAttr's bool, QueryBoolAttribute: "true", "yes" or
    /// "1"); the last row of an id kept (SetAt); null for no row. Read on first use.</summary>
    public Ms2.Ui.Items.ItemSocketScrollData SocketScroll(int id)
    {
        if (socketScrolls == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, Ms2.Ui.Items.ItemSocketScrollData>();
            if (TableXml("itemsocketscroll.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("scroll"))
                {
                    if (!FeatureElements.IsAvailable(packs, e)) continue;
                    int key = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("id") ?? "");
                    if (key == 0) continue;
                    static uint[] List(string s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => (uint)Ms2.Ui.Items.ItemData.Atoi(t)).ToArray();
                    int Num(string name) => Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute(name) ?? "");
                    bool deduction = ((string)e.Attribute("tradableCountDeduction"))?.ToLowerInvariant() is "true" or "yes" or "1";
                    built[key] = new Ms2.Ui.Items.ItemSocketScrollData(Num("type"), (ushort)Num("minLv"), (ushort)Num("maxLv"),
                        List((string)e.Attribute("slot")), List((string)e.Attribute("rank")), deduction);
                }
            socketScrolls = built;
        }
        return socketScrolls.TryGetValue(id, out var r) ? r : null;
    }
    Dictionary<int, Ms2.Ui.Items.ItemRepackingScrollData> repackingScrolls;
    /// <summary>CItemRePackingScrollTable::GetData (itemrepackingscrolldata.cpp): Load (@0x14061d130, :83) reads
    /// Table/itemRePackingScroll.xml's &lt;rePackingScroll&gt; rows that IsElementAvailable keeps (the locale and the feature):
    /// id, minLv and maxLv as unsigned shorts, the rank and slot lists split at ',' (XmlTokenList), petType (XmlGetBool, tinyxmlhelper.cpp:218,
    /// m_nPet 1 when it reads 1); the last row of an id kept (SetAt); null for no row. Read on first use.</summary>
    public Ms2.Ui.Items.ItemRepackingScrollData RepackingScroll(int id)
    {
        if (repackingScrolls == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, Ms2.Ui.Items.ItemRepackingScrollData>();
            if (TableXml("itemrepackingscroll.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("rePackingScroll"))
                {
                    if (!FeatureElements.IsAvailable(packs, e)) continue;
                    static uint[] List(string s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => (uint)Ms2.Ui.Items.ItemData.Atoi(t)).ToArray();
                    int Num(string name) => Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute(name) ?? "");
                    bool pet = Ms2.Ui.Skills.Xml.GetBool(e, "petType", false);
                    int key = Num("id");
                    built[key] = new Ms2.Ui.Items.ItemRepackingScrollData(key, (ushort)Num("minLv"), (ushort)Num("maxLv"),
                        List((string)e.Attribute("rank")), List((string)e.Attribute("slot")), pet);
                }
            repackingScrolls = built;
        }
        return repackingScrolls.TryGetValue(id, out var r) ? r : null;
    }
    Dictionary<int, Ms2.Ui.Items.ItemExchangeScrollData> exchangeScrolls;
    /// <summary>CItemExchangeScrollTable::GetData (@0x140595750, itemexchangescrolltable.cpp): Load (@0x1405951f0) reads
    /// Table/itemExchangeScrollTable.xml's &lt;exchange&gt; rows that IsElementAvailable keeps: id, type (Parse_14021a270),
    /// maxGrade, tradableCountDeduction; the first receipe, exchange and requireEquip children (id, rank, count); the first require
    /// child's meso and its item ids (FUN_14026b9d0); the last row of an id kept (SetAt); null for no row. Read on first use.</summary>
    public Ms2.Ui.Items.ItemExchangeScrollData ExchangeScroll(int id)
    {
        if (exchangeScrolls == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, Ms2.Ui.Items.ItemExchangeScrollData>();
            if (TableXml("itemexchangescrolltable.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("exchange"))
                {
                    if (!FeatureElements.IsAvailable(packs, e)) continue;
                    static int Num(System.Xml.Linq.XElement x, string name) => x == null ? 0 : Ms2.Ui.Items.ItemData.Atoi((string)x.Attribute(name) ?? "");
                    static Ms2.Ui.Items.ExchangeItemRef Ref(System.Xml.Linq.XElement x) => new(Num(x, "id"), Num(x, "rank"), Num(x, "count"));
                    var req = e.Element("require");
                    long meso = long.TryParse((string)req?.Attribute("meso"), out long m) ? m : 0;
                    var items = new List<Ms2.Ui.Items.MasteryRecipeTable.Ingredient>();
                    if (req != null)
                        foreach (var it in req.Elements("item"))
                            if (Ms2.Ui.Items.MasteryRecipeTable.ParseIngredient((string)it.Attribute("id")) is { } ing) items.Add(ing);
                    int key = Num(e, "id");
                    built[key] = new Ms2.Ui.Items.ItemExchangeScrollData(key, Ms2.Ui.Items.ItemExchangeScroll.ParseType((string)e.Attribute("type")),
                        Num(e, "maxGrade"), Num(e, "tradableCountDeduction"), Ref(e.Element("receipe")), Ref(e.Element("exchange")),
                        Ref(e.Element("requireEquip")), meso, items);
                }
            exchangeScrolls = built;
        }
        return exchangeScrolls.TryGetValue(id, out var r) ? r : null;
    }
    Dictionary<int, (int SalaryType, int Salary)> maidInfos;
    /// <summary>CMaidInfoTable::Find (maid.cpp:447): Load (:420) reads Table/MaidProperty.xml's &lt;Property&gt; rows by MaidID,
    /// each with its salary from CPriceTable::GetSalary (pricetable.cpp:66; LoadSalary :143 reads Table/MaidSalary.xml's
    /// &lt;key id SalaryType SalaryAmount&gt; rows, 0 and 0 for none); null for no row. Read on first use.</summary>
    public (int SalaryType, int Salary)? MaidInfo(int maidId)
    {
        if (maidInfos == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, (int SalaryType, int Salary)>();
            var salaries = new Dictionary<int, (int, int)>();
            var npcs = new Dictionary<int, int>();
            if (TableXml("maidsalary.xml")?.Root is { Name.LocalName: "ms2" } sr)
                foreach (var e in sr.Elements("key"))
                    salaries[Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("id") ?? "")] = (Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("SalaryType") ?? ""),
                        Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("SalaryAmount") ?? ""));
            if (TableXml("maidproperty.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("Property"))
                {
                    int id = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("MaidID") ?? "");
                    built[id] = salaries.GetValueOrDefault(id);
                    npcs[id] = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("NPCID") ?? "");
                }
            maidNpcs = npcs;
            maidInfos = built;
        }
        return maidInfos.TryGetValue(maidId, out var r) ? r : null;
    }

    Dictionary<int, int> maidNpcs;
    /// <summary>MaidInfo::npcId (maid.h:96, "NPCID", maid.cpp:437): the npc a MaidProperty row shows; null for no row.</summary>
    public int? MaidNpcId(int maidId)
    {
        if (MaidInfo(maidId) is null) return null;
        return maidNpcs.TryGetValue(maidId, out var n) ? n : null;
    }

    Dictionary<int, string> maidSpecialties;
    /// <summary>CMaidDescTable::Find's specialty (maid.cpp:470): the string folder's MaidPropertyString.xml (FUN_14071ae20)
    /// &lt;Desc&gt; rows by MaidID, "Specialty"; null for no row. With several string languages the first that has the row is
    /// used. Read on first use.</summary>
    public string MaidSpecialty(int maidId)
    {
        if (maidSpecialties == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, string>();
            foreach (var lang in strings?.Languages ?? Array.Empty<string>())
            {
                string entry = $"string/{lang}/maidpropertystring.xml";
                if (packs == null || !packs.Exists("Xml", entry)) continue;
                if (Xml(entry)?.Root is not { Name.LocalName: "ms2" } root) continue;
                foreach (var e in root.Elements("Desc"))
                    built.TryAdd(Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("MaidID") ?? ""), (string)e.Attribute("Specialty") ?? "");
            }
            maidSpecialties = built;
        }
        return maidSpecialties.TryGetValue(maidId, out var s) ? s : null;
    }

    /// <summary>Table/gameRankingCategory.xml (UIGameRankingDialog::LoadGameRankingCategory), null without data.</summary>
    public XDocument GameRankingCategoryXml => TableXml("gamerankingcategory.xml");
    /// <summary>Table/arcadeGame.xml (CArcadeDataTable::LoadMainData, arcademaindata.cpp:103), null without data.</summary>
    public XDocument ArcadeGameXml => TableXml("arcadegame.xml");
    /// <summary>Table/arcadeGameRecord.xml (CArcadeDataTable::LoadRecord, arcademaindata.cpp:170), null without data.</summary>
    public XDocument ArcadeGameRecordXml => TableXml("arcadegamerecord.xml");
    /// <summary>IsElementAvailable: a row's feature and locale (<see cref="FeatureElements.IsAvailable(PackSet, XElement)"/>).</summary>
    public bool ElementAvailable(XElement e) => packs != null && FeatureElements.IsAvailable(packs, e);

    readonly Dictionary<string, SeasonDataTable> seasonTables = new();
    /// <summary>CSeasonDataTable's category of a type name ("PvP", "WorldChampion"), with the seasonName names; read on first use.</summary>
    public SeasonDataTable SeasonTable(string type)
    {
        lock (seasonTables)
        {
            if (!seasonTables.TryGetValue(type, out var t))
                seasonTables[type] = t = packs == null ? new SeasonDataTable((XDocument)null, type) : new SeasonDataTable(packs, type, strings);
            return t;
        }
    }

    /// <summary>GetXmlPath("Table", file): the locale's table folder first, else the shared one (<see cref="TablePath.Resolve"/>).</summary>
    XDocument TableXml(string file) => packs != null && TablePath.Resolve(packs, file) is { } path ? Xml(path) : null;
    AttendGiftDataTable attendGiftData;
    /// <summary>AttendGiftData (Table/attendgiftdata.xml, the locale's folder first), read on first use: the day groups of the cash attendance events.</summary>
    public AttendGiftDataTable AttendGiftData => attendGiftData ??= new AttendGiftDataTable(TableXml("attendgiftdata.xml"));
    Ms2.Ui.Skills.SkillCompactControlTable skillCompactControl;
    /// <summary>CSkillCompactControlTable (Table/SkillCompactControl.xml), read on first use; empty with feature 0x10
    /// (CompactControl) off, as Load @0x140dca800 reads nothing then.</summary>
    public Ms2.Ui.Skills.SkillCompactControlTable SkillCompactControl => skillCompactControl ??= packs == null
        ? Ms2.Ui.Skills.SkillCompactControlTable.Empty
        : new Ms2.Ui.Skills.SkillCompactControlTable(Xml("table/skillcompactcontrol.xml"), e => FeatureElements.IsAvailable(packs, e),
            LobbyFeatures.IsEnabled(packs, "CompactControl"));
    XDocument Xml(string path) => packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)) : null;
    TextReader XmlText(string path) => packs.Exists("Xml", path) ? Ms2.Formats.Text.PackXml.Reader(packs.OpenRead("Xml", path)) : null;
    internal static List<string> SkillFiles(PackSet packs)
    {
        var files = packs.List("Xml").Where(n => n.StartsWith("skilldata/", StringComparison.OrdinalIgnoreCase)
            && n.IndexOf('/', 10) < 0 && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (files.Count > 0) return files;
        // the recorded GMS2 client's data keeps one file per skill, skill/<first two digits of the 8-digit id>/<id>.xml
        return packs.List("Xml").Where(n => Ms2.Ui.Skills.PerSkillFile.Id(n) != null).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    string SkillText(string entry)
    {
        return Ms2.Ui.Skills.PerSkillFile.Wrap(entry, Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", entry)));
    }
    /// <summary>The skill table's documents, with <see cref="SkillDamage"/> fed from the same read (<paramref name="set"/> gives
    /// the feed to the skill table's each while they are read): stored when every document was given.</summary>
    IEnumerable<XDocument> FeedDamage(IEnumerable<XDocument> docs, Action<Ms2.Ui.Skills.SkillDamageTable.Feed> set)
    {
        var feed = SkillDamage.BeginFeed();
        set(feed);
        try
        {
            foreach (var d in docs) yield return d;
            feed?.End();
        }
        finally { set(null); }
    }
    TextReader SkillReader(string path) => Ms2.Ui.Skills.PerSkillFile.Id(path) == null ? XmlText(path) : packs.Exists("Xml", path) ? new StringReader(SkillText(path)) : null;
    Ms2.Ui.Skills.SkillDamageTable skillDamage;
    object skillDamageLock;
    /// <summary>The skill attacks' &lt;damage&gt; blocks (SkillDamage::Load, from the same SkillData files as
    /// <see cref="Skills"/>), read on first use or by <see cref="PrefetchSkillDamage"/>; one table for every thread.</summary>
    public Ms2.Ui.Skills.SkillDamageTable SkillDamage => System.Threading.Volatile.Read(ref skillDamage) ?? MakeSkillDamage();

    // apart from the property: its delegate is made only here and not at every lookup
    Ms2.Ui.Skills.SkillDamageTable MakeSkillDamage() => System.Threading.LazyInitializer.EnsureInitialized(ref skillDamage, ref skillDamageLock,
        () => { if (packs == null) return Ms2.Ui.Skills.SkillDamageTable.Empty; var files = SkillFiles(packs);
            return new Ms2.Ui.Skills.SkillDamageTable(() => Ms2.Ui.Skills.SkillDamageTable.DeferExisting(files, n => packs.Exists("Xml", n), SkillReader),
                rows => FeatureElements.Collect(packs, rows, r => r.Value, r => r.Feature, r => r.Locale),
                i => Ms2.Ui.Skills.PerSkillFile.Id(files[i]) == null
                    ? Ms2.Formats.Text.PackXml.Reader(new MemoryStream(packs.Read("Xml", files[i]), false))
                    : new StringReader(SkillText(files[i])), Skills?.Skills); });
    /// <summary>The source SkillTable.For takes <paramref name="rows"/> from: they are full once <paramref name="read"/> has read
    /// the files (For waits for a read under way), or fill skill by skill with it. A read that failed (the prefetch's) is not tried again here, on the cast's
    /// frame: null, and For reads the files itself.</summary>
    internal static Func<Ms2.Formats.World.SkillTable> FedRows(Skills.SkillDataTable read, Ms2.Formats.World.SkillTable rows) => () =>
    {
        if (read.Failed) return null;
        try { if (!read.ById) read.Load(); return rows; } catch { return null; }
    };
    /// <summary>Makes <see cref="SkillDamage"/> and the skill table ready on a worker thread while the field builds, so the first hit's damage event
    /// (a skill damage with mode 1 reads the attack's damage) does not read the skilldata files on the frame: with the install's saved
    /// elements (<see cref="Skills.SkillElementStore"/>) it opens them and reads the skills of <paramref name="jobCode"/>'s tree, and any other skill is read
    /// at its first lookup; without, it reads every file.</summary>
    /// <param name="jobCode">The own character's job (a user block's JobCode, the job group); 0 when it is not known (the first job's then: the readers' code is compiled here and not at the
    /// first lookup on the frame, 20-40 ms).</param>
    /// <remarks>Named for the damage table it was made for; it reads the skill table too, and with it the cast motions' rows
    /// (Ms2.Formats SkillTable.For), and the skill descriptions the first skill tooltip reads (<see cref="SkillDescriptionText"/>,
    /// and on GMS2 data the 13 korskilldescription files of <see cref="Gms2SkillDescription"/>, which took that tooltip's frame).</remarks>
    public System.Threading.Tasks.Task PrefetchSkillDamage(int jobCode = 0) => System.Threading.Tasks.Task.Run(() =>
    {
        bool byId = false;
        try { byId = Skills.Skills.ById; if (!byId) Skills.Skills.Load(); } catch { }
        try { if (byId) ReadJobSkills(jobCode); else SkillDamage.Load(); } catch { }
        try { SkillDescriptionText(0); Gms2SkillDescription(0, 0); } catch { }
    });
    void ReadJobSkills(int jobCode)
    {
        var job = Skills.Jobs.GetJobData(jobCode) ?? Skills.Jobs.GetJobData(1);
        if (job == null) return;
        // the cast motions' table is these tables' own, but after a change of the language it stays the first language's
        var motions = Ms2.Formats.World.SkillTable.For(packs);
        void Read(uint id)
        {
            if (Skills.Skills.Read(id)) motions.Has((int)id);
        }
        foreach (var s in job.Skills)
        {
            Read(s.SkillId);
            foreach (var sub in s.SubSkillIds) Read(sub);
        }
    }
    /// <summary>
    /// Reads the data of the worn items <paramref name="ids"/> on a worker (the field's prefetch, once the own look is known):
    /// an equipment tooltip compares the hovered item with the worn one of its slot (WornEquipment.Of), and on the KMS data
    /// each worn item's data is a whole itemdata prefix file (2.5 MB of XML for a starter look, GitHub issue #12).
    /// </summary>
    public System.Threading.Tasks.Task PrefetchItems(IReadOnlyList<int> ids) => System.Threading.Tasks.Task.Run(() =>
    {
        foreach (var id in ids)
            try { Items.Get(id); } catch { }
    });
    /// <summary>
    /// Reads the tables the first item tooltip reads, on a worker (the field's prefetch): the item descriptions (the install's
    /// cache file), the merge option, extraction, set, housing, enchant transform and gemstone tables, and the option constants.
    /// Read on the frame of the first hover, they took it to 290-505 ms (GitHub issue #12). Only the first call reads (each
    /// field load calls it; the tables outlive the field); a later one returns a finished task.
    /// </summary>
    public System.Threading.Tasks.Task PrefetchItemTooltip() =>
        System.Threading.Interlocked.Exchange(ref itemTooltipPrefetched, 1) != 0 ? System.Threading.Tasks.Task.CompletedTask : System.Threading.Tasks.Task.Run(() =>
    {
        try { _ = ItemDescriptions; } catch { }
        try { _ = MergeOptions; } catch { }
        try { _ = Extraction; } catch { }
        try { _ = SetItems; } catch { }
        try { _ = Housing; } catch { }
        try { _ = EnchantTransform; } catch { }
        try { GemstoneUpgrades.Find(0); } catch { }
        try { ItemOptions.Prefetch(); } catch { }
    });
    int itemTooltipPrefetched;
    /// <summary>
    /// Reads the tables the shop, market, character and skill windows read on their first open; the caller is a worker (the
    /// field's loading step). Each read here took part of that open's frame before. Another language has its own
    /// <see cref="GameTables"/>, so its texts are read by the next field load.
    /// </summary>
    public void ReadWindowTables(Action<string, Action> read)
    {
        read("shop categories", () => Shop.ShopCategoryTable.Of(packs));
        read("shop titles", () => ShopTitle(0));
        read("category names", () => CategoryName(0));
        read("item grades", () => { Items.TextColor(0); Items.TagItemId(""); });
        read("black market", () => _ = BlackMarket);
        read("black market items", () => _ = BlackMarketSearchable);
        read("colour palettes", () => _ = ColorPalettes);
        read("npc titles", () => NpcTitle(0));
        read("name tag symbols", () => NametagSymbolTitle(0));
        read("skill presets", () => Ms2.Ui.Skills.AutoDistributeTable.Load(packs));
        read("number format", () => NumberLanguageFor(0));   // 0 (KR) groups by 4 digits: the case that reads the English table
    }
    /// <summary>CNametagSymbolTable (Table/nametagSymbol.xml), read on first use.</summary>
    public NametagSymbols NametagSymbols => nametagSymbols ??= packs == null ? NametagSymbols.Empty : new NametagSymbols(packs)
    {
        EnchantItemGrade = ShowNameTagEnchantItemGrade, EnchantLevel = ShowNameTagEnchantLevel, MentoringShowIcon = MentoringShowIcon,
    };
    BeautyCouponTable beautyCoupons;
    /// <summary>The beauty coupon table (Table/shop_beautyCoupon.xml), read on first use. A coupon box's tooltip reads it: from its
    /// piece of the install's cache, since the parse looks every coupon up in the item files.</summary>
    public BeautyCouponTable BeautyCoupons => Once(ref beautyCoupons, () => packs == null || !packs.Exists("Xml", "table/shop_beautycoupon.xml")
        ? BeautyCouponTable.Empty : Piece("beautycoupons", ParseBeautyCoupons));
    BeautyCouponTable ParseBeautyCoupons() => !packs.Exists("Xml", "table/shop_beautycoupon.xml") ? BeautyCouponTable.Empty
        : new(Xml("table/shop_beautycoupon.xml"), e => FeatureElements.IsAvailable(packs, e), id => Items.Get((int) id) != null);
    BlackMarketTable blackMarket;
    /// <summary>CBlackMarketTable (Table/blackMarketTable.xml), read on first use.</summary>
    public BlackMarketTable BlackMarket => Once(ref blackMarket, () => packs == null || !packs.Exists("Xml", "table/blackmarkettable.xml")
        ? BlackMarketTable.Empty
        : new BlackMarketTable(GameStrings.Parse(packs.Read("Xml", "table/blackmarkettable.xml")),
            f => LobbyFeatures.IsEnabledByName(packs, f), CategoryName, ItemOptions.FindStatByName, ItemOptions.FindSpecialByName,
            StatName, SpecialAbilityName));
    BlackMarketSearchable blackMarketSearchable;
    /// <summary>CItemDataTable::GetBlackMarketSearchable (Table/blackMarketSearchableItemID.xml, named by string table 1), read on first use.
    /// Data with a file per item has no such table: its list is collected from the item files in the background
    /// (<see cref="BlackMarketItemIds"/>) and holds no name until it is there. A collection that failed is tried again at the
    /// next use (the next time the window opens).</summary>
    public BlackMarketSearchable BlackMarketSearchable
    {
        get
        {
            if (System.Threading.Volatile.Read(ref blackMarketSearchable) is { Failed: true } failed)
                System.Threading.Interlocked.CompareExchange(ref blackMarketSearchable, null, failed);
            return Once(ref blackMarketSearchable, ReadBlackMarketSearchable);
        }
    }

    BlackMarketSearchable ReadBlackMarketSearchable()
    {
        if (packs == null) return BlackMarketSearchable.Empty;
        if (TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") is { } entry)
            return new BlackMarketSearchable(GameStrings.Parse(packs.Read("Xml", entry)), ItemName);
        var items = Items;
        return BlackMarketSearchable.Collect(() => BlackMarketItemIds.Of(packs, items), ItemName, (_, stopped) =>
        {
            if (stopped == null) return;
            CacheStore.Logged?.Invoke(new CacheStore.Outcome { Piece = BlackMarketItemIds.Piece, Source = "none", Diff = stopped.GetType().Name + ": " + stopped.Message });
        });
    }

    /// <summary>
    /// CStringTable::FUN_141811980(table, id) for the tables of table/string.xml the trophy dialog reads: 3 mapName, 38 GuildEventDesc, 1 itemName, 4 skillName,
    /// 11 stringInteractObjectAction, 14 actionName (the talk key's caption by npc), 15 mapNamePortalTooltip, 20 stringFieldEnterance (0x15: its uiDescription), 24 achieveName, 29 stringFishName, 30 stringFishDesc, 31 stringFishDetailDesc, 49 stringRideeName, 51 stringUgc, 59 petName, 67 stringFameLog (the fame point board's log), 72 stringColorPalette, 73 stringColorPaletteDesc, 74 achieveCategoryName, 54 GuildHouseName, 55 stringGuildHouseFacilityName, 63 GuildNpcName, 64 StringBoardText (the scrolling notice), 34 stringRankDuelGradeName, 77 jobGroupName (the rank duel lobby), and 80
    /// specialQuestType (string/&lt;lang&gt;/specialquesttype.xml, the character ability dialog's); "" for an unknown id or
    /// another table.
    /// </summary>
    public string StringTableText(int table, long id)
    {
        if (table == 3) return MapName((int)id) ?? "";   // mapName
        if (table == 4) return id is >= 0 and <= uint.MaxValue ? SkillName((uint)id) : "";   // skillName (the dynamic action rewards)
        string file = table switch
        {
            0x26 => "guildeventdesc",
            1 => "itemname", 0x2f => "stringmasteryreceipename", 0x30 => "stringmasteryreceipedesc", 0x14 => "stringfieldenterance", 0x18 => "achievename", 0x1d => "stringfishname", 0x1e => "stringfishdesc", 0x1f => "stringfishdetaildesc",
            0xb => "stringinteractobjectaction", 0xe => "actionname", 0xf => "mapnameportaltooltip",
            0x3b => "petname", 0x41 => "petcollectgroupname", 0x31 => "stringrideename", 0x33 => "stringugc", 0x48 => "stringcolorpalette", 0x49 => "stringcolorpalettedesc", 0x4a => "achievecategoryname", 0x50 => "specialquesttype",
            0x3c => "dungeonmissionname", 0x45 => "dungeongoal",
            0x43 => "stringfamelog", 0x36 => "guildhousename", 0x37 => "stringguildhousefacilityname", 0x3f => "guildnpcname",
            0x40 => "stringboardtext",   // the scrolling notice's texts (GameEventStringBoardCli::OnStart, gameeventcli.cpp:907)
            0x22 => "stringrankduelgradename", 0x4d => "jobgroupname",   // the rank duel lobby (uirankpvpdialog.cpp:285, :373)
            0x20 => "stringarcadename", 0x34 => "stringgamerankingcategory",   // the rankings window (uigamerankingdialog.cpp:495, AddCategory)
            _ => null,
        };
        string attr = "name";
        if (table == 0x15) { file = "stringfieldenterance"; attr = "uiDescription"; }   // the room's description (uidungeonroomdialog.cpp:631)
        if (file == null) return "";
        string cache = attr == "name" ? file : file + "/" + attr;
        var d = numberedTables.GetOrAdd(cache, _ => strings?.Table(file, attr) ?? new Dictionary<string, string>());
        string key = id.ToString(CultureInfo.InvariantCulture);
        if (!d.TryGetValue(key, out var n))
        {
            // actionName and mapNamePortalTooltip key their ids in 8 digits ("02040998")
            key = id.ToString("D8", CultureInfo.InvariantCulture);
            if (!d.TryGetValue(key, out n)) return "";
        }
        if (n == null) return "";
        // CStringTable::Load @0x141810f70 runs the object words over every table at load (stringtable.cpp:640), the name
        // tables too (achievename's "$map:61000001$ Participant")
        if (n.Contains('$')) n = ReservedWords.ReplaceGenderForms(ObjectWords(n));
        return n.Replace("\\n", "\n");   // FUN_141814310, LoadRaceNames: each text's written \n is a line break (stringtable.cpp:1066, :1104)
    }
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, string>> numberedTables = new(StringComparer.Ordinal);

    Dictionary<string, string> Lazy(ref Dictionary<string, string> d, string table, string attr)
        => d ??= strings?.Table(table, attr) ?? new Dictionary<string, string>();
    /// <summary>The token caps by currency (GetCurrencyAmountAndCap, uicommon.cpp): Client::Constants HonorTokenMax,
    /// KarmaTokenMax, LuTokenMax, HabiTokenMax, ReverseCoinMax, MentorTokenMax, MenteeTokenMax (Define default 4000 each,
    /// unit_1402ab440_constantsblocks.cpp:972-978); 0xf and 0x10 have no cap.</summary>
    public readonly Dictionary<int, long> TokenCaps = new() { [4] = 4000, [5] = 4000, [6] = 4000, [7] = 4000, [0xc] = 4000, [0xd] = 4000, [0xe] = 4000, [0xf] = 0, [0x10] = 0 };
    static readonly (int, string)[] TokenCapKeys =
    {
        (4, "HonorTokenMax"), (5, "KarmaTokenMax"), (6, "LuTokenMax"), (7, "HabiTokenMax"), (0xc, "ReverseCoinMax"),
        (0xd, "MentorTokenMax"), (0xe, "MenteeTokenMax"),
    };
    /// <summary>The chat colours by key (<see cref="ChatColorKeys"/>).</summary>
    public readonly Dictionary<string, uint> ChatTextColors = ChatColorKeys.ToDictionary(k => k, _ => 0xffffffu);
    /// <summary>s_color25, the dungeon help lines' colour: no constant sets it (FUN_14183e690 @0x14183e690 writes s_color0 .. 24
    /// only), so it keeps the exe's initial value (texttohtml.cpp:62).</summary>
    public const uint DungeonHelpColor = 0xa493fe;
    /// <summary>s_color<paramref name="n"/> (<see cref="ChatColorKeys"/>; 25 = <see cref="DungeonHelpColor"/>).</summary>
    public uint ChatColor(int n) => n == 25 ? DungeonHelpColor : ChatTextColors[ChatColorKeys[n]];
    /// <summary>MentoringDataTable m_bShowIcon (+0x30, mentoringdatatable.cpp:37 default true): table/MentoringConfig.xml
    /// &lt;ms2&gt;&lt;MentoringConfig isShowIcon&gt; (LoadConfig :77, XmlGetAttr bool).</summary>
    public bool MentoringShowIcon = true;
    /// <summary>MentoringDataTable: the attend reward coins, the daily coin caps and the mentor reward (Table/MentoringConfig.xml).</summary>
    public MentoringConfig Mentoring { get; private set; } = new();
    /// <summary>CUserConditionEventData: the user condition events by id (Table/userConditionEvent.xml, the locale folder first).</summary>
    public UserConditionEventTable UserConditionEvents { get; private set; } = new();
    /// <summary>The default messenger windows' documents (table/default/defaultmessenger&lt;i&gt;.xml), in order.</summary>
    public readonly List<System.Xml.Linq.XDocument> DefaultMessengers = new();
    /// <summary>The world map's field description (string table 0x4b, string/&lt;lang&gt;/maptiledesc.xml); null = none.</summary>
    public string MapTileDesc(int mapId) => mapTileDescs.TryGetValue(mapId.ToString("D8", CultureInfo.InvariantCulture), out var n) ? n : null;
    /// <summary>An npc's function title (string table 10 "npcFunctionName", table/string.xml); null = none.</summary>
    public string NpcFunctionName(int npcId) => npcFunctionNames.TryGetValue(npcId.ToString("D8", CultureInfo.InvariantCulture), out var n) ? n : null;
    /// <summary>An interact object's name (string table 16 "interactName", table/string.xml, by the 8-digit object id); null = none.</summary>
    public string InteractName(int objectId) => interactNames.TryGetValue(objectId.ToString("D8", CultureInfo.InvariantCulture), out var n) ? n : null;
    /// <summary>A dungeon room's name (string table 20 "stringFieldEnterance", by room id); null = none. CStringTable::FUN_141811980(0x14, id)
    /// keys the table by the number the id parses to, so a row written "1006" (a union reward room) is found as well as an 8-digit one;
    /// the loader skips empty rows and the later of two rows with the same number wins (<see cref="GameStrings.SharedIds"/>).</summary>
    public string FieldEnteranceName(int roomId) => strings != null && strings.SharedIds("stringfieldenterance").TryGetValue(roomId, out var n) ? n : null;
    /// <summary>A race's name (string table 17 "raceName", parser raceName: by <see cref="Ms2.Formats.World.NpcTable.RaceKeys"/>); null = none.</summary>
    public string RaceName(int race) => Ms2.Formats.World.NpcTable.RaceName(raceNames, race);
    /// <summary>The map's display name (string table mapname, id = 8-digit map id); null when unknown.</summary>
    public string MapName(int mapId) => mapNames.TryGetValue(mapId.ToString("D8", CultureInfo.InvariantCulture), out var n) ? n : null;
}
