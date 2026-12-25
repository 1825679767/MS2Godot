using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>One GameEventShutdownInteractObjectId (commonfiles/gameevent.cpp:4254-4335): the event id, then the
/// (field id, interact object id) pairs it shuts down.</summary>
public sealed record ShutdownInteractObjectEvent(int Id, IReadOnlyList<(uint FieldId, int ObjectId)> Objects);

/// <summary>One GameEventSAHotTime or GameEventPCBangSAHotTime (commonfiles/gameevent.cpp:653-726): the event id, whether it
/// is the PC bang one (its m_e8 = 1), and vfunc_4's first two strings (:705-706), the "," lists of special ability ids
/// (m_68) and values (m_70) vfunc_2 parses, and the fourth string (m_80, :707): the text the scrolling notice and the hot time tooltip
/// show (the ticker takes it as it is, the tooltip's m_e0 with the literal "\n" turned into a line break, :687-688).</summary>
public sealed record SpecialAbilityHotTimeEvent(int Id, bool PcBang, string Ids, string Values, string Text = "")
{
    /// <summary>GMS2 only (else null): the event's third list, the flat values. The GMS2 event has the rates and the flat
    /// values in two lists (@0x1402bb170), where the KMS one has a single list for both kinds.</summary>
    public string Flats { get; init; }
}

/// <summary>One GameEventStringBoard (commonfiles/gameeventstringboard.cpp:70, GameEventStringBoardCli in gameeventcli.cpp:900-921): the
/// event id, the StringBoardText table id (m_d0; 0 = none) and the text (m_d8) sent with it. OnStart gives the scrolling notice
/// the table's text for a non-zero string id, else the sent text.</summary>
public sealed record StringBoardEvent(int Id, int StringId, string Text);

/// <summary>One GameEventStringBoardLink (gameeventstringboard.cpp:109): the event id and the address (m_d0) a click on the scrolling
/// notice opens (OnStart sets CGameRule's link, vfunc_6 clears it).</summary>
public sealed record StringBoardLinkEvent(int Id, string Link);

/// <summary>One GameEventPremiumMarketSale (commonfiles/gameevent.cpp:1415-1438): the event id, the discount rate in 1/10000
/// (m_d0), the covered ids (m_d8; 0 covers everything) and the currency item id (m_e8) the context holds (OnStart :1439).</summary>
public sealed record PremiumMarketSaleEvent(int Id, int Rate, IReadOnlyList<int> Ids, int Currency);

/// <summary>One GameEventStarShop (commonfiles/gameevent.cpp:4997, vfunc_4 @0x1403cdb10): event id and the star shop npc (m_d0) OnStart
/// sets in CGameEventValueStarShop (:5005); its end (vfunc_6) sets 0.</summary>
public sealed record StarShopEvent(int Id, int NpcId);

/// <summary>One GameEventNpcShopGivePoint (commonfiles/gameevent.cpp:5340-5385): event id, the shop (m_d0), the context type (m_d4)
/// and its xml (m_d8). OnStart builds the context (CNpcShopGivePointContextBase::Create) and keeps it under the shop id in
/// CGameEventValueNpcShopGivePoint; its end (vfunc_6) removes the shop's one.</summary>
public sealed record NpcShopGivePointEvent(int Id, int ShopId, byte Type, string Xml);

/// <summary>One GameEventNpcShopResetPriceSale (commonfiles/gameevent.cpp:5400-5435): event id, the shop (m_d0) and the reset price
/// discount (m_d4, 1/10000) OnStart keeps under the shop id in CGameEventValueNpcShopResetPriceSale; its end removes it.</summary>
public sealed record NpcShopResetPriceSaleEvent(int Id, int ShopId, int Rate);

/// <summary>One GameEventNpcShopTalk (commonfiles/gameevent.cpp:5277-5326): event id, the shop (m_d0) and its talk text id (m_d4,
/// string table 0x40) OnStart keeps under the shop id in CGameEventValueNpcShopTalk; its end (vfunc_6) removes the shop's one.</summary>
public sealed record NpcShopTalkEvent(int Id, int ShopId, int TextId);

/// <summary>One GameEventSaleEnchant (commonfiles/gameevent.cpp:1183): event id and sale rate (CGameRule::SetSaleEnchantRate, /10000).</summary>
public sealed record SaleEnchantEvent(int Id, int Rate);
/// <summary>One GameEventGuildSkillSale (commonfiles/gameevent.cpp:3218, vfunc_4 @0x1403c7090): event id and the rate (m_d0, 1/10000) OnStart
/// gives CGameEventValueGuildSkillSale; its end (vfunc_6) sets 0.</summary>
public sealed record GuildSkillSaleEvent(int Id, int Rate);
/// <summary>One GameEventGuildPersonalSkillSale (gameevent.cpp:3264, vfunc_4 @0x1403c7300): as <see cref="GuildSkillSaleEvent"/> for the personal skills.</summary>
public sealed record GuildPersonalSkillSaleEvent(int Id, int Rate);
/// <summary>One GameEventGuildExp (gameevent.cpp:3318): event id and the guild exp bonus rate (m_d0, 1/10000); OnStart and vfunc_6 (:3350-3362)
/// then tell the guild dialog whether a rate above 0 runs (CGuildManager::SetGuildExpEvent).</summary>
public sealed record GuildExpEvent(int Id, int Rate);
/// <summary>One GameEventGuildFund (gameevent.cpp:3325-3372, vfunc_4 @0x1403c7850): event id and the fund bonus rate of a guild donation
/// (m_d0, 1/10000) OnStart gives CGameEventValueGuildFund; its end (vfunc_6) sets 0.</summary>
public sealed record GuildFundEvent(int Id, int Rate);
/// <summary>One GameEventEnchantRate (commonfiles/gameevent.cpp:3021): event id, target enchant level (m_1c) and bonus rate percent (m_20, CGameRule::FUN_14047e370).</summary>
public sealed record EnchantRateEvent(int Id, int Level, int Rate);

/// <summary>One GameEventSaleBeautyShop (commonfiles/gameevent.cpp:787-805): the event id, the beauty shop sale event id
/// (m_d0), the discount rate in 1/10000 (m_d4) and the flag (m_d8) that picks the game rule's list: OnStart / vfunc_6 use list
/// 1 when it is 0 and list 0 otherwise (SetBeautyShopSaleEvent, RemoveBeautyShopSaleEvent).</summary>
public sealed record BeautyShopSaleEvent(int Id, int SaleEventId, int Rate, byte Flag);

/// <summary>One GameEventMesoRevival (commonfiles/gameevent.cpp:869-913): the event id and the bool m_d0 (vfunc_4 :901-905)
/// OnStart (:908-913) puts in the game rule's MesoRevivalEventContext m_18.</summary>
public sealed record MesoRevivalEvent(int Id, bool Flag);

/// <summary>One GameEventSnowman (SnowmanContext::Read @0x1403ffc00, commonfiles/gameeventcontext.cpp:1160): the event id, the context's event id and the
/// title the TaskEvent promotion lines and the snowman dialog name their images and strings by, the snowmen (Snowman rows: the limits of snowflakes,
/// daily completes and accumulated completes, the first of the reward items and of the bonus items), the end time and the layout path the entry ends with
/// (GameEventSnowman m_e0).</summary>
public sealed record SnowmanEvent(int Id, int EventId, string Title, IReadOnlyList<SnowmanRow> Snowmen = null, long EndTime = 0, string Layout = "")
{
    public IReadOnlyList<SnowmanRow> Snowmen { get; init; } = Snowmen ?? Array.Empty<SnowmanRow>();
}

/// <summary>One SnowmanContext::Snowman (gameeventcontext.cpp:1165): m_18 snowflakes, m_1c daily completes and m_20 accumulated completes to the
/// maximum, the reward items (m_items) and the bonus items (m_bonusItems).</summary>
public sealed record SnowmanRow(int MaxSnowflake, int MaxDaily, int MaxAccum, IReadOnlyList<GuildStorageItem> Items, IReadOnlyList<GuildStorageItem> BonusItems);

/// <summary>One GameEventBingoEvent (BingoContext::Read @0x1404069d0, commonfiles/gameeventcontext.cpp:2398): the event id, the eight rewards (item lists,
/// the reward of the line count index + 1; the last needs all twelve lines) and the free and the cash item that mark a number.</summary>
public sealed record BingoEvent(int Id, IReadOnlyList<IReadOnlyList<GuildStorageItem>> Rewards, int FreeItemId, int CashItemId);

/// <summary>One reward row of the rock paper scissors event (RpsContext::RewardData, gameeventcontext.cpp:1312): the play count that earns it
/// (m_count) and its items (ItemEntity list).</summary>
public sealed record RpsReward(int Count, IReadOnlyList<GuildStorageItem> Items);

/// <summary>One GameEventEpicRestart (@0x1403c3f30, commonfiles/gameevent.cpp:2476-2540) as CGameRule::SetEpicRestart keeps it
/// (@0x14047c020, gamerule.cpp:2029): the event id (m_18), the end time (m_20) and the fields the restart may not start from (m_58, the
/// third text split at commas, <see cref="Split"/>). The first two texts are kept as read (only their first two numbers, m_78 and m_7c,
/// are stored by the game rule and nothing in the menu reads them).</summary>
public sealed record EpicRestartEvent(int Id, long EndTime, IReadOnlyList<uint> ExcludedFields, string First = "", string Second = "")
{
    /// <summary>CGameRule::FUN_14047c530 (@0x14047c530): the restart may start from the field when it is not one of the excluded ones.</summary>
    public bool FieldAllowed(int fieldId) => !ExcludedFields.Contains((uint)fieldId);

    /// <summary>XmlSplit(text, array, ","): the unsigned numbers of a comma separated text (blanks around a number ignored, an empty text gives none).</summary>
    public static IReadOnlyList<uint> Split(string text)
    {
        var list = new List<uint>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var part in text.Split(','))
            if (uint.TryParse(part.Trim(), out uint v)) list.Add(v);
        return list;
    }
}

/// <summary>One GameEventGallery (GalleryContext::Read @0x1403ff0a0, commonfiles/gameeventcontext.cpp:4831): the event id, the card quest ids (m_cards,
/// u16 count), the board reward items (m_items, ItemEntity list), how many cards may be opened (m_60), the title (the illustration's name) and the end time.</summary>
public sealed record GalleryEvent(int Id, IReadOnlyList<int> Cards, IReadOnlyList<GuildStorageItem> Items, int OpenLimit, string Title, long EndTime);

/// <summary>One GameEventCollectItemGroup (CollectItemGroupContext::Read @0x1404058e0, commonfiles/gameeventcontext.cpp:2183): the entry id, the
/// event id (m_eventId, the key of the received user value 0x898), the name (a game event string key), the begin and end times, the items to
/// collect (m_conditions) and the reward item (m_result).</summary>
public sealed record CollectItemGroupEvent(int Id, int EventId, string Name, long Begin, long End, IReadOnlyList<GuildStorageItem> Conditions,
                                           GuildStorageItem Result);

/// <summary>One GameEventRps (RpsContext::Read @0x1404008c0, commonfiles/gameeventcontext.cpp:1312): the event id, the title (m_strTitle), the
/// reward rows, the ticket item id (m_20: the rps state's FUN_140b883c0 counts it in the inventory; the dialog reads only m_48), the key (m_48) the play count (user value 0x708) and the received list (0x709) are held under, and the end time.</summary>
public sealed record RpsEvent(int Id, string Title, IReadOnlyList<RpsReward> Rewards, int UnreadValue, int Key, long EndTime);

/// <summary>One GameEventBurningLevelup (BurningLevelupContext::Read @0x140404920, commonfiles/gameeventcontext.cpp:2022; the class at gameevent.h:194-230):
/// the game event's id, the event id (m_eventId, the key of the attend values 2000-2004), the end time, the burning level range (m_beginLevel and
/// m_endLevel, read as i32 and kept as u16), the bonus (m_burningBonus) and additional effect, the four popup string keys, the name tag symbol the
/// event lends (m_equipNametagSymbolId), the target set (m_28), the reward items, and the jumping item with its target level (m_8c, u16), the
/// tutorial end field and its three string keys (all empty and 0 when the bool before them is false).</summary>
public sealed record BurningLevelupEvent(int Id, int EventId, long EndTime, int BeginLevel, int EndLevel, int BurningBonus, int AdditionalEffectId,
    string SetCharacterPopupKey, string SetCharacterPopupBottomKey, string DescPopupKey, string RewardUiTitleKey, short EquipNametagSymbolId,
    IReadOnlyList<int> Targets, IReadOnlyList<GuildStorageItem> RewardItems, GuildStorageItem? JumpingItem, int TargetLevel, int TutorialEndFieldId,
    string JumpingItemDescPopupKey, string JumpingItemNotifyKey, string JumpingCompleteKey);

/// <summary>One GameEventGameMenuPopup (commonfiles/gameevent.cpp:1456-1495, vfunc_4 @0x1403bf3c0): the base id, the game menu id whose
/// entry gets the popup (an i16 widened to int) and the popup text.</summary>
public sealed record GameMenuPopupEvent(int Id, int MenuId, string Text);

/// <summary>One SaleCube of a GameEventSaleHousing (gameevent.h:1756, read by vfunc_4 @0x1403c39d0, gameevent.cpp:2459-2471): the
/// housing filter it discounts (m_18, the multimap key), the price type it matches (m_1c, an ItemHousing priceCount) and the
/// rate in 1/10000 (m_20). Both i16 fields are read sign-extended.</summary>
public readonly record struct SaleCube(int Filter, int PriceType, int Rate);

/// <summary>One GameEventSaleHousing (commonfiles/gameevent.cpp:2395-2475): the base id and its sale cubes in wire order (the
/// CRBMultiMap keeps equal keys in insertion order).</summary>
public sealed record SaleHousingEvent(int Id, IReadOnlyList<SaleCube> Cubes);

/// <summary>One GameEventFieldEffect (commonfiles/gameevent.cpp:6240-6300, FieldEffectContext::Read @0x140405610, gameeventcontext.cpp:2149):
/// the base id, the fields the event dresses (u8 count of i32 field ids) and the effect XML that replaces their map effect.</summary>
public sealed record FieldEffectEvent(int Id, IReadOnlyList<int> FieldIds, string Effect)
{
    /// <summary>FieldEffectContext::HasField (@0x1404054d0): the field id is one of the event's.</summary>
    public bool HasField(int fieldId)
    {
        foreach (int f in FieldIds) if (f == fieldId) return true;
        return false;
    }
}

/// <summary>One GameEventCashAttend (gameeventcontext.cpp:497): the event id, its begin and end (unix times), the AttendGiftData table whose
/// groups are its days, the icon item (its name is the event's name, the button's slot shows it) and the description the tooltip shows.</summary>
public sealed record CashAttendEvent(int Id, long Begin, long End, int TableId, int IconItem, string Desc);

/// <summary>One reward row of a long term attendance event (LongTermAttendGiftContext, gameevent.h:1941): the attended day it is for and its two items.</summary>
public readonly record struct LongTermAttendReward(int Count, GuildStorageItem Item1, GuildStorageItem Item2);

/// <summary>One GameEventLongTermAttendGift (LongTermAttendGiftContext::Read @0x140407580, gameeventcontext.cpp:2486): the event id, the tag
/// the movie's frames are named by, the reward rows, begin and end (unix times), the title (a format of the two dates), the merat price of
/// one catch up day and the number of days the event runs.</summary>
public sealed record LongTermAttendEvent(int Id, string Tag, IReadOnlyList<LongTermAttendReward> Rewards, long Begin, long End, string Title, int Merat, int MaxAttendance);

/// <summary>One reward row of a DTReward event (EventStruct::DTReward, BuildContext @0x14041b6e0 reads nine unsigned ints a..i): B is the
/// seconds the step takes, D/E/F the item id, its count and its rarity (UIDTEventDialog::vfunc_84 @0x140f36620).</summary>
public readonly record struct DtRewardStep(uint A, uint B, uint C, uint D, uint E, uint F, uint G, uint H, uint I);

/// <summary>One GameEventDTReward (DTRewardEventContext, gameeventdtreward.cpp:93 BuildContext): the event id, the timed reward steps, the level
/// the player must reach (the level text's second part), the first level part (<c>Shown</c>; false sets the event's flag 3), the second flag text
/// (m_b32) and the "last" flag (m_b33) that picks the second user value list.</summary>
public sealed record DtRewardEvent(int Id, IReadOnlyList<DtRewardStep> Rewards, bool Shown, int Level, bool B32, bool B33)
{
    /// <summary>BuildContext (@0x14041b6e0): the rewards text is rows split at ";" (no rows, no context), each row nine "," separated
    /// unsigned ints (a row of another count is skipped); the level text is "shown,level", the flag text "b32", the last text the m_b33 flag.</summary>
    public static DtRewardEvent Build(int id, string rewards, string levels, string flags, string last)
    {
        var rows = (rewards ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (rows.Length == 0) return null;
        var steps = new List<DtRewardStep>(rows.Length);
        foreach (var row in rows)
        {
            var f = row.Split(',');
            if (f.Length != 9) continue;
            var v = new uint[9];
            for (int i = 0; i < 9; i++) v[i] = (uint)Atoi(f[i]);
            steps.Add(new DtRewardStep(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8]));
        }
        var lv = (levels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var fl = (flags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        return new DtRewardEvent(id, steps, lv.Length >= 1 && ParseBool(lv[0]), lv.Length >= 2 ? (ushort)Atoi(lv[1]) : 0,
                                 fl.Length >= 1 && ParseBool(fl[0]), ParseBool(last));
    }

    /// <summary>ParseBoolW (packetlogger.cpp:183): true when the text has any of "1oOtT".</summary>
    public static bool ParseBool(string s) => !string.IsNullOrEmpty(s) && s.IndexOfAny(TrueChars) >= 0;
    static readonly char[] TrueChars = { '1', 'o', 'O', 't', 'T' };

    /// <summary>_wtoi: leading blanks, a sign, then the digits.</summary>
    static int Atoi(string s)
    {
        int i = 0, n = s.Length;
        while (i < n && (s[i] == ' ' || (s[i] >= '\t' && s[i] <= '\r'))) i++;
        bool neg = false;
        if (i < n && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        long v = 0;
        for (; i < n && s[i] >= '0' && s[i] <= '9'; i++) v = unchecked(v * 10 + (s[i] - '0'));
        return unchecked((int)(neg ? -v : v));
    }
}

/// <summary>One quest of a time run event (TimeRunEventContext::QuestContext, commonfiles/gameevent.h): the quest, the distance it earns
/// and the day (the wire's u16 "openingDay") the quest opens on.</summary>
public readonly record struct TimeRunQuest(int QuestId, int Distance, int Day);

/// <summary>One GameEventTimeRunEvent (TimeRunEventContext::Read @0x1403fe520, commonfiles/gameeventcontext.cpp:895): the event id
/// (GameEvent::vfunc_4), the value, the sum of the quests' distances (m_1c, the final reward's goal), the quests (a hash map in the client; here in
/// packet order), the final reward item and the distance rewards by their distance key (a sorted map, so ascending here).</summary>
public sealed record TimeRunEvent(int Id, int Value, int TotalDistance, IReadOnlyList<TimeRunQuest> Quests, GuildStorageItem FinalItem,
                                  IReadOnlyList<(int Key, GuildStorageItem Item)> Rewards)
{
    /// <summary>GetNextRewardKey (@0x1403fe8f0): the first reward key above <paramref name="value"/>, 0 when there is none.</summary>
    public int NextRewardKey(int value)
    {
        foreach (var (key, _) in Rewards)
            if ((uint)key > (uint)value) return key;
        return 0;
    }
}

/// <summary>One GameEventFinishPayback: only the event id (GameEvent::vfunc_4). A held one is what GameEventManagerCli::IsEnabled("FinishPayback")
/// answers for the merat payback (PaybackManagerClient::IsEnabled, paybackmanagerclient.cpp:200).</summary>
public sealed record FinishPaybackEvent(int Id);

/// <summary>One GameEventMapleSurvivalPassBundle (the restored client's maplesurvival.cpp, ported from the GMS 2019 client, vftable
/// 0x170d8bc; KMS registers the name nowhere): the event id, the pass price without the bundle (m_a), the bundle's price (m_b) and
/// the bonus item the bundle adds (m_c). OnStart publishes the three for GetMapleSurvivalPassBundle, the end clears them.</summary>
public sealed record MapleSurvivalPassBundleEvent(int Id, long DefaultPrice, long BundlePrice, int BonusItemId);

/// <summary>One GameEventArcadeOpen (gameevent.cpp:6692 -> ArcadeOpenContext::Read @0x140405c90, gameeventcontext.cpp:2225):
/// event id and opened arcade id (CGameEventValueArcadeOpen::Get, gameeventvalue.cpp:1771).</summary>
public sealed record ArcadeOpenEvent(int Id, int ArcadeId);

/// <summary>One GameEventFestival: the event id, then FestivalContext::Read (gameeventcontext.cpp:2105) two bytes, m_18 and m_1c (the
/// use type the festival items' itemUseType names). CGameEventValueFestival keeps the held ones by id.</summary>
public sealed record FestivalEvent(int Id, int Value, int UseType);

/// <summary>One GameEventUgcMapCommendationGM (vfunc_4 @0x1403c9980, commonfiles/gameevent.cpp:3935-3941): the event id (GameEvent::vfunc_4),
/// then m_d0 (the key CGameRule holds it under), m_d8 (the recommender's account) and m_e0 (the recommender's name).</summary>
public sealed record UgcMapCommendationEvent(int Id, int Key, long Account, string Name);

/// <summary>One GameEventBattlePetSpawn (vfunc_4 @0x1403cca30, commonfiles/gameevent.cpp:4759-4765): the event id (GameEvent::vfunc_4),
/// the mode byte (m_d0: 0 spawn -> AddSpawn/RemoveSpawn, 1 improve -> AddImprove/RemoveImprove) and the XML values string
/// (m_d8, parsed by CXmlData in CGameEventValueBattlePetSpawn).</summary>
public sealed record BattlePetSpawnEvent(int Id, byte Mode, string Values);

/// <summary>One GameEventItemBox (ItemBoxEventContext::Read @0x1403fdf70, commonfiles/gameeventcontext.cpp:857): the event id (GameEvent::vfunc_4),
/// the field it runs in, the box item, the title, the description, the banner path and the key (m_3c) of the per-user attend value 0x578 that
/// says on which day the box was last opened.</summary>
public sealed record ItemBoxEvent(int Id, int FieldId, int BoxItemId, string Title, string Description, string BannerPath, int Key);

/// <summary>One GameEventShutdownFunctionItem (<paramref name="Skill"/> false, vfunc_4 gameevent.cpp:4385) or GameEventShutdownSkillItem
/// (true, :4466): the event id, then the item ids it shuts down (i32 count, count x i32; a set, so a repeated id counts once).</summary>
public sealed record ShutdownItemEvent(int Id, bool Skill, IReadOnlyList<int> ItemIds);

/// <summary>One GameEventSaleItemsRestricted (vfunc_4 @0x1403c9630, commonfiles/gameevent.cpp:3872-3877): the event id, then the item ids that
/// no shop buys while it runs (i32 count, count x i32).</summary>
public sealed record SaleItemsRestrictedEvent(int Id, IReadOnlyList<int> ItemIds);

/// <summary>One GameEventQuestAdditionalReward (commonfiles/gameevent.cpp:3121-3177): the event id, the quest type and subtype it applies to
/// (two u16, vfunc_4 :3170-3177), then QuestAdditionalRewardContext::Read (gameeventcontext.cpp:984): the eight rates (exp, meso, guild fund,
/// guild exp, guild coin, lu, karma, mentee coin; 1/10000) and the item rows (item id, rate). OnStart (:3152) hands them to
/// CGameRule::SetQuestAdditionalReward; vfunc_6 (:3156) removes the (type, subtype) key.</summary>
public sealed record QuestAdditionalRewardEvent(int Id, int Type, int Subtype, IReadOnlyList<uint> Rates, IReadOnlyList<(uint ItemId, uint Rate)> ItemRates);

/// <summary>One stamp of a stamp event (StampEventContext::Stamp, gameeventcontext.cpp:1000-1010): the quest id and whether it is a special stamp
/// (m_bStamped, a byte on the wire; GetStampFlag answers it) and the stamp's place on the board (m_20 x, m_24 y, two i32).</summary>
public readonly record struct StampRow(int Quest, bool Special, int X = 0, int Y = 0);

/// <summary>One reward of a stamp event (StampEventContext::Reward, gameeventcontext.cpp:1012-1030, read at :680-690): the stamp count that
/// earns it (i32), whether it is for the special stamps (m_bReceived, a byte), and its two items (two ItemEntity).</summary>
public readonly record struct StampReward(int Count, bool Special, GuildStorageItem Item1, GuildStorageItem Item2);

/// <summary>One GameEventStampEvent or GameEventStampEventChar (gameevent.cpp:2733, StampEventContext::Read @0x1403fd060): the event id, the title tag
/// (m_strTitle, the "tag event" attribute), the attend table key (m_98, the key CGameRule::AddStampEvent holds it under) and the stamps in packet order.</summary>
public sealed record StampEventEvent(int Id, string Tag, int Key, IReadOnlyList<StampRow> Stamps)
{
    /// <summary>m_b9c (a byte after the key): picks the attend table list the reward state is read from (true = the first list).</summary>
    public bool FirstList { get; init; }
    /// <summary>m_endTime (an i64 after the title).</summary>
    public long EndTime { get; init; }
    /// <summary>The rewards in packet order (the i32 count after the stamps).</summary>
    public IReadOnlyList<StampReward> Rewards { get; init; } = Array.Empty<StampReward>();
    /// <summary>The reward for every stamp (the last ItemEntity).</summary>
    public GuildStorageItem CompleteItem { get; init; }
}

/// <summary>One GameEventMasteryReduce (commonfiles/gameevent.cpp:3571-3613): the event id and the rate m_d0 (vfunc_4 :3610-3614)
/// OnStart (:3594) sets on CGameEventValueMasteryReduce (SetRate); vfunc_6 (:3598) sets it to 0.</summary>
public sealed record MasteryReduceEvent(int Id, int Rate);

/// <summary>One GameEventSaleLapenshardUpgradeRGB (commonfiles/gameevent.cpp:6906-6926): the event id and the rate m_d0 read as
/// GameEventSale (vfunc_4 :1952); OnStart (:6921) sets it on CGameRule::SetLapenshardUpgradeSaleRate, vfunc_6 (:6925) removes it.</summary>
public sealed record LapenshardUpgradeSaleEvent(int Id, int Rate);

/// <summary>The CGameRule rate map a <see cref="GameRuleSaleEvent"/> sets.</summary>
public enum GameRuleSaleKind
{
    /// <summary>GameEventSaleGemStoneUpgrade (commonfiles/gameevent.cpp:2023-2034): SetSaleGemStoneUpgradeRate (m_588).</summary>
    GemStoneUpgrade,
    /// <summary>GameEventPetComposeSale (gameevent.cpp:4149-4161): SetPetComposeSaleRate (m_e78).</summary>
    PetCompose,
    /// <summary>GameEventSaleRemake (gameevent.cpp:1959-2010): SetRemakeSaleRate (m_568) under the item class.</summary>
    Remake,
    /// <summary>GameEventBlackMarketFeeDiscount (gameevent.cpp:1271-1325): SetBlackMarketFeeDiscount(rate, begin, end) (m_690,
    /// m_698, m_6a0), one value for the whole rule; vfunc_6 sets (-1, 0, 0).</summary>
    BlackMarketFeeDiscount,
    /// <summary>GameEventSaleUGCDesign (gameevent.cpp:2259-2282): OnStart (@0x1403c2c90) SetSaleUgcDesignRate (@0x14047b9d0, m_8f0
    /// under key 0), vfunc_6 (@0x1403c2cd0) RemoveSaleUgcDesignRate (@0x14047ba40).</summary>
    UgcDesign,
    /// <summary>GameEventPetMastery (gameevent.cpp:4048-4069): OnStart sets m_d0 on SetPetMasteryRate (m_d88) and m_d4 on
    /// FUN_14047f180 (m_dd8, the pet taming rate); one event holds both.</summary>
    PetMastery,
    /// <summary>The pet taming rate map m_dd8 (CGameRule::FUN_14047f180); only a <see cref="PetMastery"/> event fills it.</summary>
    PetTaming,
    /// <summary>GameEventSaleChat (gameevent.cpp:579-642): OnStart (@0x1403bb790) SetChatMeratRates (@0x140477020) sets m_d0 on the super
    /// chat map (m_290), m_d4 on the world chat map (m_2b0) and m_d8 on the channel chat map (m_2d0), all under key 0; vfunc_6
    /// (@0x1403bb7e0) RemoveChatMeratRates (@0x1404770e0) removes the three. One event holds all three.</summary>
    SuperChat,
    /// <summary>The world chat rate map m_2b0 (GetWorldChatMeratCost @0x140477210); only a <see cref="SuperChat"/> event fills it.</summary>
    WorldChat,
    /// <summary>The channel chat rate map m_2d0 (GetChannelChatMeratCost @0x1404772a0); only a <see cref="SuperChat"/> event fills it.</summary>
    ChannelChat,
    /// <summary>GameEventSaleAutoFishing (gameevent.cpp:1550-1606): OnStart (@0x1403bf990) sets m_d0 on CGameRule::FUN_1404798e0 (m_6f4, the
    /// sale in hundredths of a percent) and m_d8 on SetAutoFishingName (m_6f8); vfunc_6 (@0x1403bfa10) sets 0 and "". One value for the whole
    /// rule: the last start wins, any stop clears it.</summary>
    AutoFishing,
    /// <summary>GameEventSaleAutoPlayInstrument (gameevent.cpp:1608-1665): as <see cref="AutoFishing"/> on FUN_140479a00 (m_700) and
    /// SetAutoPlayInstrumentName (m_708).</summary>
    AutoPlayInstrument,
    /// <summary>GameEventMasteryReward (gameevent.cpp:3417-3478): vfunc_4 (@0x1403c7dc0) reads the mastery type m_d0 (carried in
    /// <see cref="GameRuleSaleEvent.Rate"/>) and the field list xml m_d8 (<see cref="GameRuleSaleEvent.Name"/>); OnStart (@0x1403c7ca0)
    /// hands both to CGameEventValueMasteryReward::Load (a type of 0 is skipped), vfunc_6 (@0x1403c7d10) removes the event's rates.</summary>
    MasteryReward,
    /// <summary>GameEventMeratMarketOpenTab (gameevent.cpp:3480-3523): vfunc_4 (@0x1403c8060) reads the tab name m_d0 (<see cref="GameRuleSaleEvent.Name"/>);
    /// OnStart (@0x1403c80f0) SetTab(m_d0) on CGameEventValueMeratMarketOpenTab, vfunc_6 (@0x1403c8140) SetTab(""). One value, the last start wins.</summary>
    MeratMarketOpenTab,
}

/// <summary>GameEventCustomTriggerString (commonfiles/gameevent.cpp:5520-5582): the event id and its map m_d0 of trigger string key
/// to text, in wire order (a repeated key keeps its last text when applied, as CRBMap::SetAt).</summary>
public sealed record CustomTriggerStringEvent(int Id, IReadOnlyList<KeyValuePair<string, string>> Strings);

/// <summary>GameEventWorldmapIcon (commonfiles/gameevent.cpp:3525-3570): the event id and its icon xml m_d0, a root element whose
/// children each place one world map event tag (GameEventWorldmapIconCli::OnStart @0x140ce4e00, client/ms2/gameeventcli.cpp:859).</summary>
public sealed record WorldmapIconEvent(int Id, string Xml);

/// <summary>GameEventOntime (commonfiles/gameevent.cpp:1131): the event id and its end m_38 in unix seconds, the time the on-time notice
/// counts down to (GameEventOntimeCli::OnStart @0x140ce28a0, client/ms2/gameeventcli.cpp:203).</summary>
public sealed record OntimeEvent(int Id, long End);

/// <summary>GameEventUpdateString (commonfiles/gameevent.cpp:2625): the event id and an xml of string table rows m_d0
/// (GameEventUpdateStringCli::OnStart @0x140ce4a20, client/ms2/gameeventcli.cpp:798).</summary>
public sealed record UpdateStringEvent(int Id, string Xml);

/// <summary>One sale event the game rule keeps a rate of: the event id, the rate m_d0 (out of 10000) and, for SaleRemake, the
/// item class m_d4 (vfunc_4 :1995 reads the rate then the class byte; 0 all, 1 armour, 2 accessory, 3 pet). A PetMastery event
/// reads two ints (:4069): m_d0 is <paramref name="Rate"/>, m_d4 the <paramref name="TamingRate"/>. A
/// BlackMarketFeeDiscount also carries its begin and end times (m_28, m_38, vfunc_4 :1304-1311). A SaleChat event (:618-622) holds
/// three rates: m_d0 is <paramref name="Rate"/> (the constructor's 10000, never on the wire), m_d4 the <paramref name="WorldRate"/> and
/// m_d8 the <paramref name="ChannelRate"/>. A SaleAutoFishing or SaleAutoPlayInstrument event (:1580, :1639) reads the sale m_d0 (<paramref name="Rate"/>)
/// and the smart push package name m_d8 (<paramref name="Name"/>). A MasteryReward event (:3467) reads the mastery type m_d0
/// (<paramref name="Rate"/>) and the field list xml m_d8 (<paramref name="Name"/>); a MeratMarketOpenTab event (:3506) the tab name (<paramref name="Name"/>).</summary>
public sealed record GameRuleSaleEvent(GameRuleSaleKind Kind, int Id, int Rate, int ItemClass = 0, int TamingRate = 0, long Begin = 0, long End = 0,
    int WorldRate = 0, int ChannelRate = 0, string Name = "");

/// <summary>One GameEventUGCMapContractSale or GameEventUGCMapExtensionSale (commonfiles/gameevent.cpp:3617-3712): the event id
/// and the rate m_d0 (per 10000). OnStart sets it on CGameRule::SetUgcMapContractSaleRate / SetUgcMapExtensionSaleRate
/// (@0x140479640 / @0x140479790, gamerule.cpp:1389-1440); vfunc_6 removes it.</summary>
public sealed record UgcMapSaleEvent(int Id, int Rate, bool Extension);

/// <summary>One GameEventTransferItemBound (commonfiles/gameevent.cpp:3788-3836): the event id and the bool m_d0 (vfunc_4
/// @0x1403c9350). OnStart (@0x1403c93b0) sets CGameRule::SetTransferItemBound(m_d0), vfunc_6 (@0x1403c93e0) sets it to !m_d0.</summary>
public sealed record TransferItemBoundEvent(int Id, bool Bound);

/// <summary>GameEventExchangeScrollSale (client/ms2/gameevent.cpp:6313-6358): vfunc_4 reads the rate (per 10000) and the
/// exchange scroll row ids (i32 n x i32); OnStart sets each id's rate on CGameEventValueExchangeScrollSale::Set, vfunc_6
/// removes them (gameeventvalue.cpp:1580-1600).</summary>
public sealed record ExchangeScrollSaleEvent(int Id, int Rate, IReadOnlyList<int> Ids);

/// <summary>One GameEventEventFieldPopup (commonfiles/gameevent.cpp:1498-1540): the event id and the field m_d0 (vfunc_4 :1529) whose
/// entry button GameEventEventFieldPopupCli::OnStart (@0x140ce2c50) opens; vfunc_6 (@0x140ce2cd0) clears it.</summary>
public sealed record EventFieldPopupEvent(int Id, int FieldId);

/// <summary>One entry of a GameEventDungeonExtraReward's map (vfunc_4 @0x1403c0ce0, commonfiles/gameevent.cpp:1899-1905, the map's key then
/// DungeonExtraRewardCountCtx's operator>> @0x1403fd7e0, gameeventcontext.cpp:724-732): <paramref name="Key"/> is the room id
/// OnStart adds the context under (:1912), the context's own dungeon id is read and not used; <paramref name="EventId"/> is its m_18
/// (the event that owns the count) and <paramref name="Count"/> its m_count.</summary>
public sealed record DungeonExtraRewardCount(uint Key, int EventId, uint Count);

/// <summary>One GameEventDungeonExtraReward (commonfiles/gameevent.cpp:1860-1928): the event id and the room counts it holds (m_d0, in
/// packet order); OnStart (@0x1403c0d30, :1908) hands them to the game rule, vfunc_6 (@0x1403c0ea0, :1920) takes back the ones whose owner it is.</summary>
public sealed record DungeonExtraRewardEvent(int Id, IReadOnlyList<DungeonExtraRewardCount> Counts);

/// <summary>One GameEventDungeonOpenPeriod (vfunc_4 @0x1403c0460, commonfiles/gameevent.cpp:1771-1777): the event id, the room tag
/// (m_d0, unicode) and the begin and end times (m_28, m_38; CMsTime i64) OnStart (:1781-1790) hands to CGameEventValueDungeonOpenPeriod::Add.</summary>
public sealed record DungeonOpenPeriodEvent(int Id, string Tag, long Begin, long End);

/// <summary>One EventTimeLimitDungeonContext (Read @0x1403fcc00, commonfiles/gameeventcontext.cpp:623-629): m_eventId, m_dungeonId and the
/// day-time range (m_rangeTime: the start and end as seconds of the day).</summary>
public sealed record DungeonEnterTimeLimitRange(int EventId, uint DungeonId, int StartSeconds, int EndSeconds);

/// <summary>One GameEventDungeonEnterTimeLimit (vfunc_4 @0x1403c3170, commonfiles/gameevent.cpp:2362-2366): the event id and its
/// contexts (m_d0, in packet order) OnStart (:2346) hands to CGameRule::AddEventTimeLimitDungeons.</summary>
public sealed record DungeonEnterTimeLimitEvent(int Id, IReadOnlyList<DungeonEnterTimeLimitRange> Ranges);

/// <summary>One GameEventFindDungeonHelperBonus (vfunc_4 @0x1403cc0e0, commonfiles/gameevent.cpp:4599-4603): the event id and the bonus
/// (m_d0) OnStart (:4583) adds to CGameEventValueDungeonHelperBonus and vfunc_6 (:4587) takes off again.</summary>
public sealed record DungeonHelperBonusEvent(int Id, int Bonus);

/// <summary>One GameEventAdventureLevelBonusExpRate (commonfiles/gameevent.cpp:5876-5895, vfunc_4 @0x1403d1890: the event id, i32 rate in
/// ten-thousandths): OnStart gives it to CGameRule::SetAdventureLevelBonusExpRate, vfunc_6 takes it back.</summary>
public sealed record AdventureLevelBonusExpRateEvent(int Id, int Rate);

/// <summary>One GameEventLevelUpPackage (vfunc_4 @0x1403c4350, commonfiles/gameevent.cpp:2577-2582): the event id, the level up
/// package's number (m_d0, OnStart @0x1403c4260 gives it to CGameRule::SetLevelUpPackage, which keeps it as m_b40) and the
/// comma separated ids of the package's quests (m_d8; SetLevelUpPackage @0x14047c740 splits it into m_b48). vfunc_6 clears both.</summary>
public sealed record LevelUpPackageEvent(int Id, int Package, string QuestIds);

/// <summary>One reward of a GameEventBlueMarble (vfunc_4 @0x1403c27c0, commonfiles/gameevent.cpp:2234-2246): the round it is given for
/// (0 is the reward of every round), the item id, its rank and the count.</summary>
public sealed record BlueMarbleReward(int Round, int ItemId, byte Rank, int Count);

/// <summary>One GameEventBlueMarble: the event id and its reward table (BlueMarbleEventContext::m_rewards, a map keyed by round).</summary>
public sealed record BlueMarbleEvent(int Id, IReadOnlyList<BlueMarbleReward> Rewards);

/// <summary>One GameEventDungeonBonusReward (vfunc_4 @0x1403bd270, commonfiles/gameevent.cpp:1019-1030): the event id and its
/// DungeonBonusRewardCtx (Read @0x1403fda90, commonfiles/gameeventcontext.cpp:775-783): dungeon id, group type (a byte), meso rate, exp
/// rate, item rolls and the custom drop box ids. OnStart (@0x1403bd2c0) hands the context to CGameRule::AddDungeonBonusReward, vfunc_6
/// (@0x1403bd330) takes it back.</summary>
public sealed record DungeonBonusRewardEvent(int Id, uint DungeonId, int GroupType, float MesoRate, float ExpRate, int ItemRolls, IReadOnlyList<uint> CustomDropBoxIds);

/// <summary>One GameEventMassiveConstructionEvent (commonfiles/gameevent.cpp:2926-2944): the event id, the field ids (m_d0),
/// the channel (m_f0) and the account ids (m_f8) OnStart (:2946-2958) puts in the game rule.</summary>
public sealed record MassiveConstructionEvent(int Id, IReadOnlyList<uint> FieldIds, int Channel, IReadOnlyList<long> AccountIds);

/// <summary>One GameEventIgnoreConstructionLockEvent (commonfiles/gameevent.cpp:4939-4948): the event id and the account ids
/// (m_d0) OnStart (:4952-4958) adds to the game rule's ignored construction lock ids.</summary>
public sealed record IgnoreConstructionLockEvent(int Id, IReadOnlyList<long> AccountIds);

/// <summary>One GameEventLobbyMap (commonfiles/gameeventlobbymap.cpp:86): the event id and the map (m_mapId) OnStart (@0x14041c3a0)
/// sets as the game rule's lobby map.</summary>
public sealed record LobbyMapEvent(int Id, int MapId);

/// <summary>One GameEventItemBuff (commonfiles/gameevent.cpp:961): the event id and the user value type (m_d0) its xml names.</summary>
public sealed record ItemBuffEvent(int Id, int ValueType);

/// <summary>One GameEventCharacterCountRestricted (commonfiles/gameeventlobbymap.cpp:155-191): the event id and the number of
/// characters (m_limit) OnStart hands to the lobby.</summary>
public sealed record CharacterCountEvent(int Id, int Limit);

/// <summary>GameEventTrafficOptimizerCli (gameeventcli.cpp:665-695): the event's id and its m_values, the 7 parts of the
/// CTrafficOptimizer map (0 guide object, 1-2 mount idle / moving, 3-4 pc field part, 5-6 pc idle / moving).</summary>
public sealed record TrafficOptimizerEvent(int Id, IReadOnlyList<int> Values);

/// <summary>GameEventConstructShowItem::vfunc_4 (@0x1403c8ea0, gameevent.cpp:3754-3766): the event's id, the menu's string table
/// 0x32 name id (m_d0), the menu's name (m_d8; when empty the id names it), its order (m_e0, a u16) and the item ids its box
/// lists (m_e8).</summary>
public sealed record ConstructShowItemEvent(int Id, int NameId, string Name, int Order, IReadOnlyList<int> Items);

/// <summary>
/// CoupleDanceContext::Read (gameeventcontext.cpp:1486, @0x140401a80): the event id (m_eventId), the begin and end times, the daily
/// reward items (item id, rarity, count per day; the event window's step rewards), the good end count, the rounds a game plays
/// (m_maxRound, a byte), the dance animation names, the step action and message pairs and the start field id.
/// </summary>
public sealed record CoupleDanceEvent(int Id, int EventId, long Begin, long End, IReadOnlyList<(int ItemId, int Rarity, int Count)> DailyItems, int GoodEndCount, int MaxRound,
    IReadOnlyList<string> Dances, IReadOnlyList<(string Action, string Message)> Steps, int FieldId);

/// <summary>
/// One GameEventReturnUser (vfunc_4 @0x14041cd50, commonfiles/gameeventreturnuser.cpp:62): the event id (GameEvent::vfunc_4), then
/// MentoringContext::Read (gameeventcontext.cpp:1069): the mentoring id (m_18), the begin and end times (m_20, m_28; CMsTime i64)
/// and the quest ids (i32 count, each a u32 into m_ids).
/// </summary>
public sealed record MentoringEvent(int Id, int MentoringId, long Begin, long End, IReadOnlyList<uint> QuestIds);

/// <summary>
/// One GameEventUserCondition (vfunc_4, commonfiles/gameevent.cpp:848): the event id (GameEvent::vfunc_4), the i32 value (m_d0, the
/// userConditionEvent.xml gameEventID it serves) and the wide text (m_d8, the page the system mail popup's detail button opens).
/// </summary>
public sealed record UserConditionGameEvent(int Id, int Value, string Text);

/// <summary>One GameEventReactor (vfunc_4 @0x1403cff10, commonfiles/gameevent.cpp:5498): the event id, then its ReactorContext
/// (Read @0x140402640, gameeventcontext.cpp:1602-1613): m_eventId (the reactor.xml gameEventId it serves), m_28 (the reward
/// count limit), m_endTime, and the field ids it runs in (m_30).</summary>
public sealed record ReactorEvent(int Id, int EventId, int MaxCount, long EndTime, IReadOnlyList<uint> FieldIds);

/// <summary>One step of a tree watering event: the step number and the time range it runs in (TreeWateringContext::GetStep).</summary>
public sealed record TreeWateringStep(int Step, long Begin, long End);

/// <summary>One resource row of a tree watering event: an id and an ascii name.</summary>
public sealed record TreeWateringResource(int Id, string Name);

/// <summary>
/// GameEventTreeWatering's TreeWateringContext (TreeWateringContext::Read @0x140402d20, gameevent.cpp:5651): the base id, the
/// event id the user values are kept under (0x777 the waterings, 0x778 the bonuses), the steps, the emotion days (begin, end),
/// the daily limit and its three neighbours, the bonus limit and its three neighbours, the resources, an int, then the tree's
/// entity name, the water item, the two state animations and one more string. All kept; the action key reads the named ones.
/// </summary>
public sealed record TreeWateringEvent(int Id, int EventId, IReadOnlyList<TreeWateringStep> Steps, IReadOnlyList<(long Begin, long End)> EmotionDays,
    int DailyLimit, int DailyValue1, byte DailyFlag, int DailyValue2, int BonusLimit, int BonusValue1, byte BonusFlag, int BonusValue2,
    IReadOnlyList<TreeWateringResource> Resources, int Value, string TreeName, int WaterItemId, string StateWater, string StateBonus,
    string Extra)
{
    /// <summary>TreeWateringContext::IsInEmotionDay: some emotion day has begin &lt; now &lt; end (server seconds).</summary>
    public bool IsInEmotionDay(long now)
    {
        foreach (var d in EmotionDays)
            if (d.Begin < now && now < d.End) return true;
        return false;
    }
}

/// <summary>
/// One GameEventAttendGift (vfunc_4 @0x1403fb770, commonfiles/gameeventcontext.cpp:424-443), in packet order: the event id (GameEvent::vfunc_4),
/// the begin and end times (m_28, m_38; CMsTime i64), the name (unicode, m_strName), the description (an ASCII string, m_strDesc),
/// <see cref="Disabled"/> (m_b124), <see cref="UsePoints"/> (m_b125, true until a packet says otherwise: the constructor @0x1403fb4b0),
/// <see cref="PopupLimit"/> (m_i120), <see cref="Kind"/> (m_i114: 1 needs the user value <see cref="ValueId"/>, 2 an item event the user
/// starts, 3 needs the user value missing; FUN_1403fbde0 @0x1403fbde0), <see cref="ValueId"/> (m_i118), <see cref="PayType"/> (m_i100,
/// a byte; when it is not 0, <see cref="MaxPayAttends"/> (m_i104), <see cref="PayCost"/> (m_i108, i64) and <see cref="CouponItemId"/>
/// (m_i110) follow) and the gifts (ReadItemGifts @0x1403fbe50: u32 count, each ItemEntity::Read, commonstruct_wa.cpp:94).
/// </summary>
public sealed record AttendGiftEvent(int Id, long Begin, long End, string Name, string Description, bool Disabled, bool UsePoints,
    int PopupLimit, byte Kind, int ValueId, byte PayType, int MaxPayAttends, long PayCost, int CouponItemId,
    IReadOnlyList<GuildStorageItem> Gifts);

/// <summary>
/// Inbound GameEvent (RecvOp 0xB2, commonfiles/opcodes.h:185), GameEventManagerCli::Dispatch (@0x140ceab50,
/// gameeventmanagercli.cpp:77): a u8 kind, then
/// 0 (Packet0, the list) and 1 (Packet1, added): i32 count; each: the type name as a unicode string (Create makes
///   GameEvent{name}Cli or GameEvent{name}, :248-255), then that type's vfunc_4 body; each is Added (:211-220);
/// 2 (Packet2, removed): i32 count; each: i32 event id (:171-185);
/// 3 (Packet3, replaced): as 0, each Updated (:236-242).
/// Every entry is read in packet order with its type's vfunc_4 layout (<see cref="ReadBody"/>); kept are
/// GameEventShutdownInteractObjectId's content (vfunc_4, gameevent.cpp:4306-4317: i32 count; each: u32 field id,
/// i32 object id) and the types listed on the init properties. A name no class is registered under makes Create fail: the client asserts and returns with the rest of
/// the packet unread (:144-147); the reader stops there too and sets Truncated. A body that does not read throws out of the client's
/// decode (commonfiles/packet.cpp:412) after the events before it were Added: the reader keeps those, drops that one and the rest, and
/// sets Truncated. The GMS2 and KMS clients register different class sets (the gms2 argument of <see cref="Read"/>).
/// </summary>
public sealed record GameEventMessage(byte Kind, IReadOnlyList<ShutdownInteractObjectEvent> Shutdowns, IReadOnlyList<int> RemovedIds,
    bool Truncated)
{
    public const string ShutdownInteractObjectName = "ShutdownInteractObjectId";

    /// <summary>The SAHotTime and PCBangSAHotTime events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<SpecialAbilityHotTimeEvent> HotTimes { get; init; } = Array.Empty<SpecialAbilityHotTimeEvent>();

    /// <summary>The PremiumMarketSale events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<PremiumMarketSaleEvent> SaleEvents { get; init; } = Array.Empty<PremiumMarketSaleEvent>();

    /// <summary>The MassiveConstructionEvent and IgnoreConstructionLockEvent events of a kind 0, 1 or 3 message, in packet
    /// order (the two types share the list so their order against each other is kept).</summary>
    public IReadOnlyList<object> ConstructionEvents { get; init; } = Array.Empty<object>();

    /// <summary>The SaleBeautyShop events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<BeautyShopSaleEvent> BeautySaleEvents { get; init; } = Array.Empty<BeautyShopSaleEvent>();

    /// <summary>The Reactor events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<ReactorEvent> ReactorEvents { get; init; } = Array.Empty<ReactorEvent>();

    /// <summary>The TreeWatering events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<TreeWateringEvent> TreeWateringEvents { get; init; } = Array.Empty<TreeWateringEvent>();

    /// <summary>The MesoRevival events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<MesoRevivalEvent> MesoRevivalEvents { get; init; } = Array.Empty<MesoRevivalEvent>();

    /// <summary>The MasteryReduce events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<MasteryReduceEvent> MasteryReduceEvents { get; init; } = Array.Empty<MasteryReduceEvent>();

    /// <summary>The SaleLapenshardUpgradeRGB events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<LapenshardUpgradeSaleEvent> LapenshardUpgradeSaleEvents { get; init; } = Array.Empty<LapenshardUpgradeSaleEvent>();

    /// <summary>The SaleGemStoneUpgrade, PetComposeSale, SaleRemake and SaleUGCDesign events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<GameRuleSaleEvent> GameRuleSaleEvents { get; init; } = Array.Empty<GameRuleSaleEvent>();

    /// <summary>The UGCMapContractSale and UGCMapExtensionSale events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<UgcMapSaleEvent> UgcMapSaleEvents { get; init; } = Array.Empty<UgcMapSaleEvent>();

    /// <summary>The TransferItemBound events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<TransferItemBoundEvent> TransferItemBoundEvents { get; init; } = Array.Empty<TransferItemBoundEvent>();

    /// <summary>The ExchangeScrollSale events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<ExchangeScrollSaleEvent> ExchangeScrollSaleEvents { get; init; } = Array.Empty<ExchangeScrollSaleEvent>();

    /// <summary>The EventFieldPopup events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<EventFieldPopupEvent> EventFieldPopupEvents { get; init; } = Array.Empty<EventFieldPopupEvent>();

    /// <summary>The DungeonExtraReward events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<DungeonExtraRewardEvent> DungeonExtraRewardEvents { get; init; } = Array.Empty<DungeonExtraRewardEvent>();
    /// <summary>The DungeonOpenPeriod, DungeonEnterTimeLimit and FindDungeonHelperBonus events of a kind 0, 1 or 3 message, in packet
    /// order (the three types share the list so their order against each other is kept).</summary>
    public IReadOnlyList<object> DungeonRoomEvents { get; init; } = Array.Empty<object>();
    /// <summary>The ShutdownFunctionItem and ShutdownSkillItem events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<ShutdownItemEvent> ShutdownItemEvents { get; init; } = Array.Empty<ShutdownItemEvent>();
    /// <summary>The ItemBox events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<ItemBoxEvent> ItemBoxEvents { get; init; } = Array.Empty<ItemBoxEvent>();
    /// <summary>The event contexts of a kind 0, 1 or 3 message the event dialogs keep (<see cref="SnowmanEvent"/>), in packet order.</summary>
    public IReadOnlyList<object> EventContexts { get; init; } = Array.Empty<object>();
    /// <summary>The (id, type name) of every event a kind 0, 1 or 3 message reads, in packet order: GameEventManagerCli's m_states counts
    /// the held events per name (Add/Remove, gameeventmanagercli.cpp:219, :230); MeratMarketNotice has no id (0).</summary>
    public IReadOnlyList<(int Id, string Name)> Names { get; init; } = Array.Empty<(int, string)>();
    /// <summary>The QuestAdditionalReward events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<QuestAdditionalRewardEvent> QuestAdditionalRewardEvents { get; init; } = Array.Empty<QuestAdditionalRewardEvent>();

    /// <summary>The StampEvent and StampEventChar events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<StampEventEvent> StampEvents { get; init; } = Array.Empty<StampEventEvent>();
    /// <summary>The LevelUpPackage events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<LevelUpPackageEvent> LevelUpPackageEvents { get; init; } = Array.Empty<LevelUpPackageEvent>();
    /// <summary>The BlueMarble events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<BlueMarbleEvent> BlueMarbleEvents { get; init; } = Array.Empty<BlueMarbleEvent>();
    /// <summary>The AttendGift events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<AttendGiftEvent> AttendGiftEvents { get; init; } = Array.Empty<AttendGiftEvent>();
    /// <summary>The ReturnUser events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<MentoringEvent> MentoringEvents { get; init; } = Array.Empty<MentoringEvent>();
    /// <summary>The CoupleDance events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<CoupleDanceEvent> CoupleDanceEvents { get; init; } = Array.Empty<CoupleDanceEvent>();
    /// <summary>The UserCondition events of a kind 0, 1 or 3 message, in packet order.</summary>
    public IReadOnlyList<UserConditionGameEvent> UserConditionEvents { get; init; } = Array.Empty<UserConditionGameEvent>();

    /// <param name="gms2">The GMS2 client's class set (<see cref="Gms2OnlyNames"/>, <see cref="KmsOnlyNames"/>); the KMS one otherwise.</param>
    public static GameEventMessage Read(ByteReader r, bool gms2 = false)
    {
        byte kind = r.ReadByte();
        var shutdowns = new List<ShutdownInteractObjectEvent>();
        var removed = new List<int>();
        var hotTimes = new List<SpecialAbilityHotTimeEvent>();
        var saleEvents = new List<PremiumMarketSaleEvent>();
        var construction = new List<object>();
        var beautySales = new List<BeautyShopSaleEvent>();
        var reactors = new List<ReactorEvent>();
        var mesoRevivals = new List<MesoRevivalEvent>();
        var masteryReduces = new List<MasteryReduceEvent>();
        var extraRewards = new List<DungeonExtraRewardEvent>();
        var attendGifts = new List<AttendGiftEvent>();
        var dungeonRoom = new List<object>();
        var shutdownItems = new List<ShutdownItemEvent>();
        var questRewards = new List<QuestAdditionalRewardEvent>();
        var stampEvents = new List<StampEventEvent>();
        var eventFields = new List<EventFieldPopupEvent>();
        var lapenshardSales = new List<LapenshardUpgradeSaleEvent>();
        var ruleSales = new List<GameRuleSaleEvent>();
        var ugcMapSales = new List<UgcMapSaleEvent>();
        var transferBounds = new List<TransferItemBoundEvent>();
        var mentorings = new List<MentoringEvent>();
        var coupleDances = new List<CoupleDanceEvent>();
        var userConditions = new List<UserConditionGameEvent>();
        var itemBoxes = new List<ItemBoxEvent>();
        var levelUpPackages = new List<LevelUpPackageEvent>();
        var treeWaterings = new List<TreeWateringEvent>();
        var exchangeSales = new List<ExchangeScrollSaleEvent>();
        var blueMarbles = new List<BlueMarbleEvent>();
        var contexts = new List<object>();
        var names = new List<(int, string)>();
        bool truncated = false;
        switch (kind)
        {
            case 0:
            case 1:
            case 3:
            {
                int n = r.ReadInt();
                System.Collections.IList[] lists = { shutdowns, hotTimes, saleEvents, construction, beautySales, reactors, mesoRevivals, masteryReduces,
                    extraRewards, attendGifts, dungeonRoom, shutdownItems, questRewards, stampEvents, eventFields, lapenshardSales, mentorings,
                    userConditions, itemBoxes, levelUpPackages, treeWaterings, exchangeSales, blueMarbles, coupleDances, contexts, ugcMapSales,
                    transferBounds, ruleSales };
                int[] counts = new int[lists.Length];
                for (int i = 0; i < n; i++)
                {
                    string name;
                    // the name is read before Create (:136): a packet that ends inside it throws there, with the events Added so far held
                    try { name = r.ReadUnicodeString(); }
                    catch (Exception) { truncated = true; break; }
                    names.Add((BodyName(name) != "MeratMarketNotice" && r.Position + 4 <= r.Buffer.Length ? BitConverter.ToInt32(r.Buffer, r.Position) : 0, name));
                    for (int l = 0; l < lists.Length; l++) counts[l] = lists[l].Count;
                    bool read;
                    // Packet0/Packet1 (gameeventmanagercli.cpp:131-170) Add each event once its vfunc_4 returns; a body that runs past the
                    // packet throws out of DecodeBuffer (commonfiles/packet.cpp:412, :449) to CNetworkService::ProcessPacket's catch
                    // (networkservice.cpp:571), so the events read before it stay held and only it and the ones after it are lost
                    try { read = ReadBody(name, r, shutdowns, hotTimes, saleEvents, construction, beautySales, reactors, mesoRevivals, masteryReduces, extraRewards, attendGifts, dungeonRoom, shutdownItems, questRewards, stampEvents, eventFields, lapenshardSales, mentorings, userConditions, itemBoxes, levelUpPackages, treeWaterings, exchangeSales, blueMarbles, coupleDances, contexts, ugcMapSales, transferBounds, ruleSales, gms2); }
                    catch (Exception) { read = false; }
                    if (!read)
                    {
                        truncated = true;     // Create failed (:144-147): the client returns here
                        names.RemoveAt(names.Count - 1);
                        for (int l = 0; l < lists.Length; l++)
                            while (lists[l].Count > counts[l]) lists[l].RemoveAt(lists[l].Count - 1);
                        break;
                    }
                }
                break;
            }
            case 2:
            {
                int n = r.ReadInt();
                // Packet2 (gameeventmanagercli.cpp:176-189) removes each id as it reads it: a list cut short keeps the removals before the cut
                try { for (int i = 0; i < n; i++) removed.Add(r.ReadInt()); }
                catch (Exception) { truncated = true; }
                break;
            }
        }
        if (!truncated) r.ExpectEnd("GameEvent");
        return new GameEventMessage(kind, shutdowns, removed, truncated) { HotTimes = hotTimes, SaleEvents = saleEvents, ConstructionEvents = construction, BeautySaleEvents = beautySales,
            ReactorEvents = reactors, MesoRevivalEvents = mesoRevivals, MasteryReduceEvents = masteryReduces,
            DungeonExtraRewardEvents = extraRewards, AttendGiftEvents = attendGifts, DungeonRoomEvents = dungeonRoom, ShutdownItemEvents = shutdownItems,
            QuestAdditionalRewardEvents = questRewards, StampEvents = stampEvents,
            EventFieldPopupEvents = eventFields, LapenshardUpgradeSaleEvents = lapenshardSales, MentoringEvents = mentorings,
            UserConditionEvents = userConditions, ItemBoxEvents = itemBoxes,
            LevelUpPackageEvents = levelUpPackages, TreeWateringEvents = treeWaterings,
            ExchangeScrollSaleEvents = exchangeSales, BlueMarbleEvents = blueMarbles,
            CoupleDanceEvents = coupleDances, EventContexts = contexts, UgcMapSaleEvents = ugcMapSales,
            TransferItemBoundEvents = transferBounds, GameRuleSaleEvents = ruleSales, Names = names };
    }

    /// <summary>
    /// Every name <see cref="ReadBody"/> reads a body for, as its case labels spell it. CreateClassObject (@0x1401f7f50,
    /// commonfiles/classobject.cpp:24-30) looks the class up in a case-insensitive map, so GameEventManagerCli::Create
    /// (@0x140cebb30, gameeventmanagercli.cpp:248-257) builds the same class for a name in any case and keeps the name as sent
    /// (SetName). The Maple2 server writes its own type names, two of them in another case than the class: SaleUgcDesign
    /// (GameEventSaleUGCDesign) and RPS (GameEventRps).
    /// </summary>
    public static readonly IReadOnlyList<string> BodyNames = new[]
    {
        "AdventureLevelBonusExpRate", "ArcadeOpen", "AttendGift", "BattlePetSpawn", "BingoEvent", "BlackMarketFeeDiscount",
        "BlueMarble", "BurningLevelup", "CashAttend", "CharacterCountRestricted", "ChatFiltering", "CollectItemGroup",
        "ConstructShowItem", "CoupleDance", "CustomTriggerString", "DeleteUrlCache", "DTReward", "DungeonBonusReward",
        "DungeonEnterTimeLimit", "DungeonExtraReward", "DungeonHelpBonusReward", "DungeonOpenPeriod", "DungeonRoomShutdown",
        "EnchantRate", "EpicRestart", "EventFieldPopup", "ExchangeScrollSale", "Festival", "FieldBossReward", "FieldEffect",
        "FieldShutdown", "FindDungeonHelperBonus", "FinishPayback", "FreeAirTaxi", "Gallery", "GameMenuPopup", "GuildChampionship",
        "GuildCoin", "GuildEventFund", "GuildExp", "GuildFund", "GuildPartyDungeonReward", "GuildPersonalSkillSale", "GuildSkillSale",
        "GuildVsGameOpen", "IDIP", "IgnoreConstructionLockEvent", "ItemBox", "ItemBuff", "ItemTradeRestriction", "LevelUpPackage",
        "LimitedQuantity", "LobbyMap", "LoginNotice", "LongTermAttendGift", "LuckyChance", "MapleSurvivalPassBundle",
        "MassiveConstructionEvent", "MasteryReduce", "MasteryReward", "MeratMarketNotice", "MeratMarketOpenTab",
        "MeratMarketRecommendSwap", "MesoRevival", "MiniGameReward", "NpcEventDrop", "NpcShopGivePoint",
        "NpcShopPremiumItemBonusCount", "NpcShopResetPriceSale", "NpcShopShowItem", "NpcShopTalk", "OnlinePatch", "Ontime",
        "PCBangSAHotTime", "PetBattleExp", "PetComposeSale", "PetMastery", "PremiumMarketSale", "PublicTest", "QuestAdditionalReward",
        "QuestTag", "RankDuel", "RankDuelReward", "Reactor", "ReturnUser", "Rps", "SAHotTime", "SaleAutoFishing",
        "SaleAutoPlayInstrument", "SaleBeautyShop", "SaleChat", "SaleEnchant", "SaleGemStoneUpgrade", "SaleHousing",
        "SaleItemsRestricted", "SaleLapenshardUpgradeRGB", "SalePetCrystal", "SaleRemake", "SaleSkillUpgrade", "SaleUGCDesign",
        "Shutdown", "ShutdownBillboard", "ShutdownCoupleEmotion", "ShutdownDesignersMarket", "ShutdownDropId", "ShutdownDummy",
        "ShutdownDungeonMatch", "ShutdownEnchantScroll", "ShutdownFunctionItem", "ShutdownItemRemakeOption",
        "ShutdownItemSocketTarget", "ShutdownItemSocketTargetGemStone", "ShutdownItemTransfer", "ShutdownMapleSurvival",
        "ShutdownMapleSurvivalPass", "ShutdownMapleSurvivalSquad", "ShutdownMastery", "ShutdownMasteryReward",
        "ShutdownMusicScoreMarket", "ShutdownNoParam", "ShutdownNpcTalk", "ShutdownQuest", "ShutdownShop", "ShutdownSkillItem",
        "ShutdownSurvivalObserver", "ShutdownUGCBanner", "ShutdownUGCDownload", "ShutdownUGCUpload", "ShutdownWedding", "Snowman",
        "StampEvent", "StampEventChar", "StarShop", "StringBoard", "StringBoardLink", "SurvivalBox", "SurvivalDoubleHotField",
        "SurvivalHotField", "SurvivalHotTime", "SurvivalKillExp", "SurvivalMonster", "SurvivalPlayRewards", "SurvivalTimeExp",
        "TimeRunEvent", "TrafficOptimizer", "TransferItemBound", "TreeWatering", "UgcMapCommendationGM", "UGCMapContractSale",
        "UGCMapExtensionSale", "UGCMapSaleCoupon", "UpdateString", "UserCondition", "WorldmapIcon"
    };

    static readonly Dictionary<string, string> bodyNameOf = BodyNameMap();

    static Dictionary<string, string> BodyNameMap()
    {
        var m = new Dictionary<string, string>(BodyNames.Count, StringComparer.OrdinalIgnoreCase);
        foreach (string n in BodyNames) m.Add(n, n);
        return m;
    }

    /// <summary>The case label of a sent name (<see cref="BodyNames"/>), the name itself when no class has it.</summary>
    public static string BodyName(string name) => name != null && bodyNameOf.TryGetValue(name, out string n) ? n : name;

    /// <summary>
    /// The vfunc_4 body of the class registered as "GameEvent" + <paramref name="name"/> (ClassObjectRegistrar: 125 names, and 21 Cli classes Create tries first, of which only TrafficOptimizerCli has its own vfunc_4).
    /// Reader slots (stream.h): ReadStringA is ReadUnicodeStringA, a unicode string on the wire; ReadString (DecodeStrA) is
    /// an ASCII string. Every body but MeratMarketNotice's starts with GameEvent::vfunc_4's i32 id (gameeventbase.cpp:196).
    /// Returns false for a name no class is registered under in the client <paramref name="gms2"/> picks.
    /// </summary>
    internal static bool ReadBody(string name, ByteReader r, List<ShutdownInteractObjectEvent> shutdowns,
                                  List<SpecialAbilityHotTimeEvent> hotTimes = null, List<PremiumMarketSaleEvent> saleEvents = null,
                                  List<object> construction = null, List<BeautyShopSaleEvent> beautySales = null,
                                  List<ReactorEvent> reactors = null, List<MesoRevivalEvent> mesoRevivals = null,
                                  List<MasteryReduceEvent> masteryReduces = null, List<DungeonExtraRewardEvent> extraRewards = null,
                                  List<AttendGiftEvent> attendGifts = null, List<object> dungeonRoom = null,
                                  List<ShutdownItemEvent> shutdownItems = null, List<QuestAdditionalRewardEvent> questRewards = null, List<StampEventEvent> stampEvents = null,
                                  List<EventFieldPopupEvent> eventFields = null, List<LapenshardUpgradeSaleEvent> lapenshardSales = null,
                                  List<MentoringEvent> mentorings = null, List<UserConditionGameEvent> userConditions = null,
                                  List<ItemBoxEvent> itemBoxes = null, List<LevelUpPackageEvent> levelUpPackages = null,
                                  List<TreeWateringEvent> treeWaterings = null,
                                  List<ExchangeScrollSaleEvent> exchangeSales = null,
                                  List<BlueMarbleEvent> blueMarbles = null,
                                  List<CoupleDanceEvent> coupleDances = null, List<object> contexts = null,
                                  List<UgcMapSaleEvent> ugcMapSales = null, List<TransferItemBoundEvent> transferBounds = null,
                                  List<GameRuleSaleEvent> ruleSales = null, bool gms2 = false)
    {
        name = BodyName(name);
        if ((gms2 ? KmsOnlyNames : Gms2OnlyNames).Contains(name)) return false;   // no class of that name in this client
        switch (name)
        {
            // GameEvent::vfunc_4 only (gameeventbase.cpp:196), the types that don't override it or call only it
            // (FreeAirTaxi gameevent.cpp:1061, OnlinePatch gameeventlobbymap.cpp:184)
            case "DungeonRoomShutdown": case "FieldShutdown": case "GuildChampionship":
            case "GuildEventFund": case "GuildVsGameOpen": case "LoginNotice": case "NpcEventDrop": case "PublicTest":
            case "Shutdown": case "ShutdownBillboard": case "ShutdownDungeonMatch": case "ShutdownNoParam":
            case "ShutdownUGCBanner": case "ShutdownUGCUpload": case "ShutdownShop": case "ShutdownNpcTalk":
            case "ShutdownMastery": case "ShutdownMasteryReward": case "ShutdownEnchantScroll":
            case "ShutdownItemSocketTarget": case "ShutdownItemSocketTargetGemStone": case "ShutdownDesignersMarket":
            case "ShutdownMusicScoreMarket": case "OnlinePatch": case "FreeAirTaxi":
                r.ReadInt();
                return true;

            // GameEventMapleSurvivalSwitch<0..3> (the restored client's maplesurvival.cpp, from the GMS 2019 client): GameEvent::vfunc_4
            // only; OnStart holds the id in the kind's set, IsMapleSurvivalShutdown(kind) is that set not empty, which is
            // GameEventManagerCli::IsEnabled of the name while the manager holds the event
            case "ShutdownMapleSurvival": case "ShutdownMapleSurvivalSquad": case "ShutdownMapleSurvivalPass":
            case "ShutdownSurvivalObserver":
                r.ReadInt();
                return true;

            // GameEventMapleSurvivalPassBundle::vfunc_4 (the restored client's maplesurvival.cpp): id, i64, i64, i32
            case "MapleSurvivalPassBundle":
            {
                int id = r.ReadInt();
                long defaultPrice = r.ReadLong(), bundlePrice = r.ReadLong();
                contexts?.Add(new MapleSurvivalPassBundleEvent(id, defaultPrice, bundlePrice, r.ReadInt()));
                return true;
            }

            // GameEvent::vfunc_4 only (gameeventbase.cpp:196), kept: GameEventManagerCli::IsEnabled("FinishPayback") (gameeventmanagercli.cpp:121)
            // is what PaybackManagerClient::IsEnabled asks (paybackmanagerclient.cpp:200)
            case "FinishPayback":
                contexts?.Add(new FinishPaybackEvent(r.ReadInt()));
                return true;

            // GameEventTrafficOptimizerCli::vfunc_4 (gameeventcli.cpp:690): id, 7 x i32
            // (@0x140ce42b0); OnStart puts the 7 values in CTrafficOptimizer
            case "TrafficOptimizer":
            {
                int id = r.ReadInt();
                var values = new int[7];
                for (int i = 0; i < 7; i++) values[i] = r.ReadInt();
                contexts?.Add(new TrafficOptimizerEvent(id, values));
                return true;
            }

            // id, 4 x W: DTReward (gameeventdtreward.cpp:82)
            case "DTReward":
            {
                int id = r.ReadInt();
                string rewards = r.ReadUnicodeString(), levels = r.ReadUnicodeString(), flags = r.ReadUnicodeString(), last = r.ReadUnicodeString();
                if (DtRewardEvent.Build(id, rewards, levels, flags, last) is { } dt) contexts?.Add(dt);
                return true;
            }
            // id, 4 x W: SAHotTime and PCBangSAHotTime (gameevent.cpp:701-710): the ids and values kept
            case "SAHotTime": case "PCBangSAHotTime":
            {
                int id = r.ReadInt();
                string ids = r.ReadUnicodeString(), values = r.ReadUnicodeString();
                string third = r.ReadUnicodeString();   // m_78; GMS2: the flat values
                string text = r.ReadUnicodeString();   // m_80
                hotTimes?.Add(new SpecialAbilityHotTimeEvent(id, name == "PCBangSAHotTime", ids, values, text) { Flats = gms2 ? third : null });
                return true;
            }

            // AttendGift (vfunc_4 @0x1403fb770, gameeventcontext.cpp:424-443): all kept
            case "AttendGift":
            {
                int id = r.ReadInt();
                long begin = r.ReadLong(), end = r.ReadLong();
                string eventName = r.ReadUnicodeString(), desc = r.ReadString();
                bool disabled = r.ReadBool(), usePoints = r.ReadBool();
                int popup = r.ReadInt();
                byte kind = r.ReadByte();
                int valueId = r.ReadInt();
                byte payType = r.ReadByte();
                int maxPay = 0, coupon = 0;
                long cost = 0;
                if (payType != 0) { maxPay = r.ReadInt(); cost = r.ReadLong(); coupon = r.ReadInt(); }
                uint n = (uint)r.ReadInt();
                var gifts = new List<GuildStorageItem>();
                for (uint i = 0; i < n; i++) gifts.Add(GuildStorageItem.Read(r));
                attendGifts?.Add(new AttendGiftEvent(id, begin, end, eventName, desc, disabled, usePoints, popup, kind, valueId, payType, maxPay, cost, coupon, gifts));
                return true;
            }
            // CashAttend (gameeventcontext.cpp:497): id, L, L, I, I, W
            case "CashAttend":
            {
                int id = r.ReadInt();
                long begin = r.ReadLong(), end = r.ReadLong();
                int table = r.ReadInt(), icon = r.ReadInt();
                contexts?.Add(new CashAttendEvent(id, begin, end, table, icon, r.ReadUnicodeString()));
                return true;
            }
            // ShutdownUGCDownload (gameeventshutdown.cpp:296): id, W
            case "ShutdownUGCDownload":
                r.ReadInt(); W(r);
                return true;
            // ReturnUser (gameeventreturnuser.cpp:62), MentoringContext::Read: id, I, L, L, i32 n x I
            case "ReturnUser":
            {
                int id = r.ReadInt(), mentoringId = r.ReadInt();
                long begin = r.ReadLong(), end = r.ReadLong();
                uint n = r.ReadUInt();       // unsigned count (:1074)
                var ids = new List<uint>();
                for (uint i = 0; i < n; i++) ids.Add(r.ReadUInt());
                mentorings?.Add(new MentoringEvent(id, mentoringId, begin, end, ids));
                return true;
            }

            // id, I: LobbyMap (gameeventlobbymap.cpp:86), CharacterCountRestricted (:178), ItemBuff (gameevent.cpp:961),
            // UGCMapSaleCoupon (:1359), the types read as GameEventSale
            // (:1952),
            // GuildCoin (:3410), UGCMapContractSale (:3648), UGCMapExtensionSale (:3694),
            // PetBattleExp (:4103), PetComposeSale (:4149),
            // SalePetCrystal (:6621)
            case "SaleEnchant":   // gameevent.cpp:1183: id, I rate (CGameRule::SetSaleEnchantRate)
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new SaleEnchantEvent(id, rate));
                return true;
            }
            case "GuildSkillSale":   // gameevent.cpp:3218: id, I rate
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new GuildSkillSaleEvent(id, rate));
                return true;
            }
            case "GuildPersonalSkillSale":   // :3264
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new GuildPersonalSkillSaleEvent(id, rate));
                return true;
            }
            case "GuildExp":   // :3318
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new GuildExpEvent(id, rate));
                return true;
            }
            case "GuildFund":   // :3367
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new GuildFundEvent(id, rate));
                return true;
            }
            case "LobbyMap":   // GameEventLobbyMap::vfunc_4 (gameeventlobbymap.cpp:86): the id and the map OnStart puts in the game rule
            {
                int id = r.ReadInt(), map = r.ReadInt();
                contexts?.Add(new LobbyMapEvent(id, map));
                return true;
            }
            case "ItemBuff":   // GameEventItemBuff::vfunc_4 (@0x1403bcee0, gameevent.cpp:961)
            {
                int id = r.ReadInt(), type = r.ReadInt();
                contexts?.Add(new ItemBuffEvent(id, type));
                return true;
            }
            case "CharacterCountRestricted":
            {
                int id = r.ReadInt(), limit = r.ReadInt();
                contexts?.Add(new CharacterCountEvent(id, limit));
                return true;
            }
            case "UGCMapSaleCoupon":
            case "GuildCoin":
            case "PetBattleExp":
            case "SalePetCrystal":
                r.ReadInt(); r.ReadInt();
                return true;
            case "ArcadeOpen":   // :6692, ArcadeOpenContext::Read (@0x140405c90, gameeventcontext.cpp:2225): id, i32 arcadeId
            {
                int id = r.ReadInt();
                contexts?.Add(new ArcadeOpenEvent(id, r.ReadInt()));
                return true;
            }
            case "StarShop":   // :4997 (vfunc_4 @0x1403cdb10): id, I npc id
            {
                int id = r.ReadInt();
                contexts?.Add(new StarShopEvent(id, r.ReadInt()));
                return true;
            }
            case "AdventureLevelBonusExpRate":   // :5876-5895 (vfunc_4 @0x1403d1890): id, I rate
            {
                int id = r.ReadInt();
                dungeonRoom?.Add(new AdventureLevelBonusExpRateEvent(id, r.ReadInt()));
                return true;
            }
            case "FindDungeonHelperBonus":   // :4599-4603: id, I
            {
                int id = r.ReadInt();
                dungeonRoom?.Add(new DungeonHelperBonusEvent(id, r.ReadInt()));
                return true;
            }

            // UserCondition (gameevent.cpp:848): id, I value, W text (OnStart :856 hands them to CGameRule::SetUserConditionText)
            case "UserCondition":
            {
                int id = r.ReadInt(), value = r.ReadInt();
                userConditions?.Add(new UserConditionGameEvent(id, value, r.ReadUnicodeString()));
                return true;
            }
            // id, I string id, W text: StringBoard (gameeventstringboard.cpp:70), kept for the scrolling notice
            case "StringBoard":
            {
                int id = r.ReadInt(), stringId = r.ReadInt();
                contexts?.Add(new StringBoardEvent(id, stringId, r.ReadUnicodeString()));
                return true;
            }
            // id, I sale, W package name: SaleAutoFishing (vfunc_4 @0x1403bf8d0, gameevent.cpp:1580), SaleAutoPlayInstrument (@0x1403bfc60, :1639)
            case "SaleAutoFishing": case "SaleAutoPlayInstrument":
            {
                int id = r.ReadInt(), sale = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(name == "SaleAutoFishing" ? GameRuleSaleKind.AutoFishing : GameRuleSaleKind.AutoPlayInstrument,
                    id, sale, Name: r.ReadUnicodeString()));
                return true;
            }
            // id, I, W: MasteryReward (:3467), the mastery type and the field list xml OnStart hands to the value manager
            case "MasteryReward":
            {
                int id = r.ReadInt();
                int type = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.MasteryReward, id, type, Name: r.ReadUnicodeString()));
                return true;
            }
            // id, W: MeratMarketOpenTab (:3506), the tab name the market opens on while the event runs
            case "MeratMarketOpenTab":
            {
                int id = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.MeratMarketOpenTab, id, 0, Name: r.ReadUnicodeString()));
                return true;
            }

            case "LevelUpPackage":   // :2577-2582: id, i32 package, W quest ids
            {
                int id = r.ReadInt();
                int package = r.ReadInt();
                levelUpPackages?.Add(new LevelUpPackageEvent(id, package, r.ReadUnicodeString()));
                return true;
            }

            // id, W: StringBoardLink (gameeventstringboard.cpp:109), kept for the scrolling notice's click
            case "StringBoardLink":
            {
                int id = r.ReadInt();
                contexts?.Add(new StringBoardLinkEvent(id, r.ReadUnicodeString()));
                return true;
            }
            // id, W: UpdateString (gameevent.cpp:2625), an xml of string table rows
            case "UpdateString":
            {
                int id = r.ReadInt();
                contexts?.Add(new UpdateStringEvent(id, r.ReadUnicodeString()));
                return true;
            }
            // id, W: RankDuel (:3075)
            case "RankDuel":
                r.ReadInt(); W(r);
                return true;

            case "WorldmapIcon":          // vfunc_4 @0x1403c8370 (:3564-3570): id, W xml (m_d0)
            {
                int id = r.ReadInt();
                contexts?.Add(new WorldmapIconEvent(id, r.ReadUnicodeString()));
                return true;
            }

            // id, I, I: NpcShopTalk (:5321), NpcShopResetPriceSale (:5425)
            case "EnchantRate":   // gameevent.cpp:3021: id, I level (m_1c), I rate (m_20)
            {
                int id = r.ReadInt(), lvl = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new EnchantRateEvent(id, lvl, rate));
                return true;
            }
            case "PetMastery":   // gameevent.cpp:4069: id, I m_d0 (the pet mastery rate), I m_d4 (the pet taming rate)
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.PetMastery, id, rate, TamingRate: r.ReadInt()));
                return true;
            }
            case "SaleChat":   // vfunc_4 @0x1403bb700 (:618-622): id, I m_d4 (world), I m_d8 (channel); m_d0 stays the constructor's 10000
            {
                int id = r.ReadInt(), world = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.SuperChat, id, 10000, WorldRate: world, ChannelRate: r.ReadInt()));
                return true;
            }
            case "NpcShopTalk":   // :5324: id, I shop id (m_d0), I text id (m_d4)
            {
                int id = r.ReadInt(), shop = r.ReadInt(), text = r.ReadInt();
                contexts?.Add(new NpcShopTalkEvent(id, shop, text));
                return true;
            }
            case "NpcShopResetPriceSale":   // :5425: id, I shop id (m_d0), I rate (m_d4)
            {
                int id = r.ReadInt(), shop = r.ReadInt(), rate = r.ReadInt();
                contexts?.Add(new NpcShopResetPriceSaleEvent(id, shop, rate));
                return true;
            }

            case "SaleBeautyShop":      // :787: id, I, I, B
            {
                int id = r.ReadInt(), saleEventId = r.ReadInt(), rate = r.ReadInt();
                beautySales?.Add(new BeautyShopSaleEvent(id, saleEventId, rate, r.ReadByte()));
                return true;
            }
            case "SaleRemake":          // :1995: id, I (rate), B (item class)
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.Remake, id, rate, r.ReadByte()));
                return true;
            }
            case "SaleGemStoneUpgrade":   // a GameEventSale (gameevent.h:1260), read as it (:1952): id, I
            case "PetComposeSale":        // :4149-4153: id, I
            case "SaleUGCDesign":         // a GameEventSale (gameevent.h:1344), read as it: id, I
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                var kind = name switch
                {
                    "PetComposeSale" => GameRuleSaleKind.PetCompose,
                    "SaleUGCDesign" => GameRuleSaleKind.UgcDesign,
                    _ => GameRuleSaleKind.GemStoneUpgrade,
                };
                ruleSales?.Add(new GameRuleSaleEvent(kind, id, rate));
                return true;
            }
            case "EventFieldPopup":     // :1529: id, I (the field)
            {
                int id = r.ReadInt();
                eventFields?.Add(new EventFieldPopupEvent(id, r.ReadInt()));
                return true;
            }
            case "UGCMapContractSale":          // vfunc_4 @0x1403c8800: id, I
            case "UGCMapExtensionSale":         // vfunc_4 @0x1403c8a70: id, I
            {
                int id = r.ReadInt();
                ugcMapSales?.Add(new UgcMapSaleEvent(id, r.ReadInt(), name == "UGCMapExtensionSale"));
                return true;
            }
            case "SaleLapenshardUpgradeRGB":    // read as GameEventSale (:1952): id, I
            {
                int id = r.ReadInt();
                lapenshardSales?.Add(new LapenshardUpgradeSaleEvent(id, r.ReadInt()));
                return true;
            }
            case "MasteryReduce":       // :3610-3614: id, I
            {
                int id = r.ReadInt();
                masteryReduces?.Add(new MasteryReduceEvent(id, r.ReadInt()));
                return true;
            }
            case "MesoRevival":         // :900: id, B (ReadBool: nonzero is true)
            {
                int id = r.ReadInt();
                mesoRevivals?.Add(new MesoRevivalEvent(id, r.ReadByte() != 0));
                return true;
            }
            case "TransferItemBound":   // :3823
            {
                int id = r.ReadInt();
                transferBounds?.Add(new TransferItemBoundEvent(id, r.ReadByte() != 0));
                return true;
            }
            // id, B: DeleteUrlCache (:3984)
            case "DeleteUrlCache":
                r.ReadInt(); r.ReadByte();
                return true;
            case "DungeonBonusReward":  // :1019, DungeonBonusRewardCtx::Read: id, I, B, F, F, I, i32 n x I
            {
                int id = r.ReadInt();
                uint dungeonId = (uint)r.ReadInt();
                int group = r.ReadByte();
                float meso = r.ReadFloat(), exp = r.ReadFloat();
                int rolls = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var boxes = new List<uint>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) boxes.Add((uint)r.ReadInt());
                dungeonRoom?.Add(new DungeonBonusRewardEvent(id, dungeonId, group, meso, exp, rolls, boxes));
                return true;
            }
            // id, L: Ontime (:1131), its end time
            case "Ontime":
            {
                int id = r.ReadInt();
                contexts?.Add(new OntimeEvent(id, r.ReadLong()));
                return true;
            }
            // id, L: ShutdownDummy (:6563)
            case "ShutdownDummy":
                r.ReadInt(); r.ReadLong();
                return true;
            case "QuestTag":            // :1245: id, W, L, L
                r.ReadInt(); W(r); r.ReadLong(); r.ReadLong();
                return true;
            case "DungeonOpenPeriod":   // :1771-1777: id, W, L, L
            {
                int id = r.ReadInt();
                string tag = r.ReadUnicodeString();
                long begin = r.ReadLong();
                dungeonRoom?.Add(new DungeonOpenPeriodEvent(id, tag, begin, r.ReadLong()));
                return true;
            }
            case "BlackMarketFeeDiscount":   // :1304: id, I (rate), L (begin), L (end)
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                long begin = r.ReadLong();
                ruleSales?.Add(new GameRuleSaleEvent(GameRuleSaleKind.BlackMarketFeeDiscount, id, rate, Begin: begin, End: r.ReadLong()));
                return true;
            }
            case "PremiumMarketSale":   // :1415: id, I, i32 n x I, I
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                int n = r.ReadInt();                    // signed (:1420): a negative count is no ids
                var ids = new List<int>(r.Room(n, 4));
                for (int i = 0; i < n; i++) ids.Add(r.ReadInt());
                saleEvents?.Add(new PremiumMarketSaleEvent(id, rate, ids, r.ReadInt()));
                return true;
            }
            case "GameMenuPopup":       // :1482, vfunc_4 @0x1403bf3c0: id, i16 (sign-extended), W
            {
                int id = r.ReadInt();
                int menuId = r.ReadShort();
                string text = r.ReadUnicodeString();
                contexts?.Add(new GameMenuPopupEvent(id, menuId, text));
                return true;
            }
            case "DungeonExtraReward":  // :1899-1905: id, CAtlMap i32 n x (i32 key, I, I, I)
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var counts = new List<DungeonExtraRewardCount>();
                for (uint i = 0; i < n; i++)
                {
                    uint key = (uint)r.ReadInt();
                    r.ReadInt();                         // the context's own dungeon id
                    int owner = r.ReadInt();
                    counts.Add(new DungeonExtraRewardCount(key, owner, (uint)r.ReadInt()));
                }
                extraRewards?.Add(new DungeonExtraRewardEvent(id, counts));
                return true;
            }
            case "SaleSkillUpgrade":    // :2077: id, 3 x ReadStringA (unicode), W
                r.ReadInt(); W(r); W(r); W(r); W(r);
                return true;
            case "BlueMarble":          // :2234: id, i32 n x (round I, item id I, rank B, count I)
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var rewards = new List<BlueMarbleReward>();
                for (uint i = 0; i < n; i++) rewards.Add(new BlueMarbleReward(r.ReadInt(), r.ReadInt(), r.ReadByte(), r.ReadInt()));
                blueMarbles?.Add(new BlueMarbleEvent(id, rewards));
                return true;
            }
            case "MeratMarketNotice":   // :2312: W only, no id
                W(r);
                return true;
            case "DungeonEnterTimeLimit":    // :2362, EventTimeLimitDungeonContext::Read: id, i32 n x (I, I, I, I)
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var ranges = new List<DungeonEnterTimeLimitRange>();
                for (uint i = 0; i < n; i++)
                {
                    int eventId = r.ReadInt();
                    uint dungeonId = (uint)r.ReadInt();
                    int start = r.ReadInt();
                    ranges.Add(new DungeonEnterTimeLimitRange(eventId, dungeonId, start, r.ReadInt()));
                }
                dungeonRoom?.Add(new DungeonEnterTimeLimitEvent(id, ranges));
                return true;
            }
            case "SaleHousing":         // vfunc_4 @0x1403c39d0 (:2459): id, i32 n x (i16 filter, i16 price type, i32 rate)
            {
                int id = r.ReadInt();
                int n = r.ReadInt();
                var cubes = new List<SaleCube>(Math.Clamp(n, 0, 256));
                for (int i = 0; i < n; i++)
                {
                    int filter = r.ReadShort(), type = r.ReadShort();
                    cubes.Add(new SaleCube(filter, type, r.ReadInt()));
                }
                contexts?.Add(new SaleHousingEvent(id, cubes));
                return true;
            }
            case "EpicRestart":         // :2523: id, L, 3 x ReadStringA (unicode); OnStart is SetEpicRestart(id, end, m_d0, m_e0, m_d8)
            {
                int id = r.ReadInt();
                long end = r.ReadLong();
                string first = r.ReadUnicodeString(), second = r.ReadUnicodeString(), excluded = r.ReadUnicodeString();
                contexts?.Add(new EpicRestartEvent(id, end, EpicRestartEvent.Split(excluded), first, second));
                return true;
            }
            case "StampEvent": case "StampEventChar":     // :2733, StampEventContext::Read
            {
                int id = r.ReadInt();
                string tag = r.ReadUnicodeString();
                long end = r.ReadLong();
                uint n = (uint)r.ReadInt();
                int key = r.ReadInt();
                bool first = r.ReadByte() != 0;
                var stamps = new List<StampRow>();
                for (uint i = 0; i < n; i++)
                {
                    int quest = r.ReadInt();
                    bool special = r.ReadByte() != 0;
                    int x = r.ReadInt(), y = r.ReadInt();
                    stamps.Add(new StampRow(quest, special, x, y));
                }
                n = (uint)r.ReadInt();
                var rewards = new List<StampReward>();
                for (uint i = 0; i < n; i++)
                {
                    int count = r.ReadInt();
                    bool special = r.ReadByte() != 0;
                    rewards.Add(new StampReward(count, special, GuildStorageItem.Read(r), GuildStorageItem.Read(r)));
                }
                var complete = GuildStorageItem.Read(r);
                stampEvents?.Add(new StampEventEvent(id, tag, key, stamps) { FirstList = first, EndTime = end, Rewards = rewards, CompleteItem = complete });
                return true;
            }
            case "TimeRunEvent":        // :2807, TimeRunEventContext::Read
            {
                int id = r.ReadInt(), value = r.ReadInt(), total = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var quests = new List<TimeRunQuest>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) quests.Add(new TimeRunQuest(r.ReadInt(), r.ReadInt(), (ushort)r.ReadShort()));
                var final = GuildStorageItem.Read(r);
                n = (uint)r.ReadInt();
                var rewards = new List<(int, GuildStorageItem)>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) rewards.Add((r.ReadInt(), GuildStorageItem.Read(r)));
                rewards.Sort((a, b) => ((uint)a.Item1).CompareTo((uint)b.Item1));       // CRBMap<unsigned, ...>
                contexts?.Add(new TimeRunEvent(id, value, total, quests, final, rewards));
                return true;
            }
            case "MassiveConstructionEvent":  // :2926: id, i32 n x I, I, i32 n x L; all kept
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var fields = new List<uint>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) fields.Add((uint)r.ReadInt());
                int channel = r.ReadInt();
                n = (uint)r.ReadInt();
                var accounts = new List<long>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) accounts.Add(r.ReadLong());
                construction?.Add(new MassiveConstructionEvent(id, fields, channel, accounts));
                return true;
            }
            case "QuestAdditionalReward":     // :3170: id, u16 type, u16 subtype, QuestAdditionalRewardContext::Read
            {
                int id = r.ReadInt();
                int type = (ushort)r.ReadShort(), subtype = (ushort)r.ReadShort();
                var rates = new uint[8];
                for (int i = 0; i < rates.Length; i++) rates[i] = (uint)r.ReadInt();
                uint n = (uint)r.ReadInt();
                var items = new List<(uint, uint)>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) { uint item = (uint)r.ReadInt(); items.Add((item, (uint)r.ReadInt())); }
                questRewards?.Add(new QuestAdditionalRewardEvent(id, type, subtype, rates, items));
                return true;
            }
            case "ConstructShowItem":   // :3754-3766: id, I (m_d0), W (m_d8), u16 (m_e0), u16 n x I
            {
                int id = r.ReadInt(), nameId = r.ReadInt();
                string boxName = r.ReadUnicodeString();
                int order = (ushort)r.ReadShort();
                int n = (ushort)r.ReadShort();
                var items = new int[n];
                for (int i = 0; i < n; i++) items[i] = r.ReadInt();
                contexts?.Add(new ConstructShowItemEvent(id, nameId, boxName, order, items));
                return true;
            }
            // id, i32 n x I: SaleItemsRestricted (:3873), ShutdownFunctionItem (:4385), ShutdownSkillItem (:4466)
            case "SaleItemsRestricted":
            {
                int id = r.ReadInt();
                int n = r.ReadInt();
                var ids = new List<int>(r.Room(n, 4));
                for (int i = 0; i < n; i++) ids.Add(r.ReadInt());
                contexts?.Add(new SaleItemsRestrictedEvent(id, ids));
                return true;
            }
            case "ShutdownFunctionItem": case "ShutdownSkillItem":
            {
                int id = r.ReadInt();
                int n = r.ReadInt();                    // signed (:4389): a negative count is no ids
                var ids = new List<int>(r.Room(n, 4));
                for (int i = 0; i < n; i++) ids.Add(r.ReadInt());
                shutdownItems?.Add(new ShutdownItemEvent(id, name == "ShutdownSkillItem", ids));
                return true;
            }
            case "UgcMapCommendationGM":  // :3935: id, I, L, W
            {
                int id = r.ReadInt(), key = r.ReadInt();
                long account = r.ReadLong();
                contexts?.Add(new UgcMapCommendationEvent(id, key, account, r.ReadUnicodeString()));
                return true;
            }
            case "ItemBox":             // :4209, ItemBoxEventContext::Read: id, I, I, W, W, W, I
            {
                int id = r.ReadInt(), field = r.ReadInt(), box = r.ReadInt();
                string title = r.ReadUnicodeString(), desc = r.ReadUnicodeString(), banner = r.ReadUnicodeString();
                itemBoxes?.Add(new ItemBoxEvent(id, field, box, title, desc, banner, r.ReadInt()));
                return true;
            }
            case ShutdownInteractObjectName:  // :4306-4317
                shutdowns.Add(ReadShutdown(r));
                return true;
            // :4675-4701: id, i32 n x W. The client keeps the words per event id (CBanTextChecker::SetBanWords) and MaskBannedWords
            // masks them with "*"; BanTextChecker.SetBanWords / RemoveBanWords are that store. Unreachable on both servers: the event's
            // name on the wire is the server's GameEventType name and that enum has no ChatFiltering member (no event row can carry
            // it), so the words are read and dropped.
            case "ChatFiltering":
            {
                r.ReadInt();
                uint n = (uint)r.ReadInt();
                for (uint i = 0; i < n; i++) W(r);
                return true;
            }
            case "BattlePetSpawn":      // :4759 (vfunc_4 @0x1403cca30): id, B mode (0 spawn, 1 improve), W xml values
            {
                int id = r.ReadInt();
                byte mode = r.ReadByte();
                contexts?.Add(new BattlePetSpawnEvent(id, mode, r.ReadUnicodeString()));
                return true;
            }
            case "Gallery":             // :4831, GalleryContext::Read @0x1403ff0a0
            {
                int id = r.ReadInt();
                int n = (ushort)r.ReadShort();
                var cards = new List<int>(n);
                for (int i = 0; i < n; i++) cards.Add(r.ReadInt());
                n = (ushort)r.ReadShort();
                var items = new List<GuildStorageItem>(n);
                for (int i = 0; i < n; i++) items.Add(GuildStorageItem.Read(r));
                int openLimit = r.ReadInt();
                string title = r.ReadUnicodeString();
                long end = r.ReadLong();
                contexts?.Add(new GalleryEvent(id, cards, items, openLimit, title, end));
                return true;
            }
            case "IgnoreConstructionLockEvent":   // :4939: id, i32 n x L; all kept
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var accounts = new List<long>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++) accounts.Add(r.ReadLong());
                construction?.Add(new IgnoreConstructionLockEvent(id, accounts));
                return true;
            }
            case "Snowman":             // :5072, SnowmanContext::Read
            {
                int eventId = r.ReadInt(); int snowmanEventId = r.ReadInt(); string title = r.ReadUnicodeString();
                int n = (ushort)r.ReadShort();
                var rows = new List<SnowmanRow>(n);
                for (int i = 0; i < n; i++)
                {
                    int maxSnowflake = r.ReadInt(), maxDaily = r.ReadInt(), maxAccum = r.ReadInt();
                    int m = (ushort)r.ReadShort();
                    var items = new List<GuildStorageItem>(m);
                    for (int j = 0; j < m; j++) items.Add(GuildStorageItem.Read(r));
                    m = (ushort)r.ReadShort();
                    var bonus = new List<GuildStorageItem>(m);
                    for (int j = 0; j < m; j++) bonus.Add(GuildStorageItem.Read(r));
                    rows.Add(new SnowmanRow(maxSnowflake, maxDaily, maxAccum, items, bonus));
                }
                long end = r.ReadLong();
                string layout = r.ReadUnicodeString();      // :5075: m_e0, after the context
                contexts?.Add(new SnowmanEvent(eventId, snowmanEventId, title, rows, end, layout));
                return true;
            }
            case "Rps":                 // :5210, RpsContext::Read @0x1404008c0: title, the rewards, m_20, the event id the user values are under, the end time
            {
                int id = r.ReadInt();
                string title = r.ReadUnicodeString();
                int n = r.ReadInt();
                var rewards = new List<RpsReward>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++)
                {
                    int count = r.ReadInt();
                    int m = r.ReadInt();
                    var items = new List<GuildStorageItem>(m > 0 && m < 4096 ? m : 0);
                    for (int j = 0; j < m; j++) items.Add(GuildStorageItem.Read(r));
                    rewards.Add(new RpsReward(count, items));
                }
                int m20 = r.ReadInt();
                int key = r.ReadInt();
                long end = r.ReadLong();
                contexts?.Add(new RpsEvent(id, title, rewards, m20, key, end));
                return true;
            }
            case "NpcShopGivePoint":    // :5380: id, I shop id (m_d0), B context type (m_d4), W xml (m_d8)
            {
                int id = r.ReadInt(), shop = r.ReadInt();
                byte type = r.ReadByte();
                contexts?.Add(new NpcShopGivePointEvent(id, shop, type, r.ReadUnicodeString()));
                return true;
            }
            case "Reactor":             // :5498, ReactorContext::Read: id, I, I, L, i32 n x I; all kept
            {
                int id = r.ReadInt();
                int eventId = r.ReadInt();
                int max = r.ReadInt();
                long end = r.ReadLong();
                int n = r.ReadInt();
                var fields = new List<uint>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++) fields.Add((uint)r.ReadInt());
                reactors?.Add(new ReactorEvent(id, eventId, max, end, fields));
                return true;
            }
            case "CustomTriggerString":  // vfunc_4 @0x1403d03a0 (:5577): id, CRBMap i32 n x (W key, W text), SetAt each
            {
                int id = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var strings = new List<KeyValuePair<string, string>>(n < 4096 ? (int)n : 0);
                for (uint i = 0; i < n; i++)
                {
                    string key = r.ReadUnicodeString();
                    strings.Add(new(key, r.ReadUnicodeString()));
                }
                contexts?.Add(new CustomTriggerStringEvent(id, strings));
                return true;
            }
            case "TreeWatering":        // :5651, TreeWateringContext::Read; all kept
            {
                int id = r.ReadInt();
                int eventId = r.ReadInt();
                int n = r.ReadInt();
                var steps = new List<TreeWateringStep>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++) steps.Add(new TreeWateringStep(r.ReadInt(), r.ReadLong(), r.ReadLong()));
                n = r.ReadInt();
                var days = new List<(long, long)>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++) days.Add((r.ReadLong(), r.ReadLong()));
                int dailyLimit = r.ReadInt(), daily1 = r.ReadInt();
                byte dailyFlag = r.ReadByte();
                int daily2 = r.ReadInt();
                int bonusLimit = r.ReadInt(), bonus1 = r.ReadInt();
                byte bonusFlag = r.ReadByte();
                int bonus2 = r.ReadInt();
                n = r.ReadInt();
                var resources = new List<TreeWateringResource>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++) resources.Add(new TreeWateringResource(r.ReadInt(), r.ReadString()));
                int value = r.ReadInt();
                string tree = r.ReadString();
                int waterItem = r.ReadInt();
                string stateWater = r.ReadString(), stateBonus = r.ReadString(), extra = r.ReadString();
                treeWaterings?.Add(new TreeWateringEvent(id, eventId, steps, days, dailyLimit, daily1, dailyFlag, daily2, bonusLimit, bonus1,
                    bonusFlag, bonus2, resources, value, tree, waterItem, stateWater, stateBonus, extra));
                return true;
            }
            case "BurningLevelup":      // :6042 (GameEventBurningLevelup::vfunc_4 @0x1403d2800): the base id, then BurningLevelupContext::Read
            {
                int id = r.ReadInt();
                int eventId = r.ReadInt();
                long endTime = r.ReadLong();
                int beginLevel = (ushort)r.ReadInt(), endLevel = (ushort)r.ReadInt();
                int bonus = r.ReadInt(), effect = r.ReadInt();
                string setPopup = r.ReadUnicodeString(), setPopupBottom = r.ReadUnicodeString(), descPopup = r.ReadUnicodeString(), rewardTitle = r.ReadUnicodeString();
                short symbol = r.ReadShort();
                int n = (ushort)r.ReadShort();
                var targets = new List<int>(n);
                for (int i = 0; i < n; i++) targets.Add(r.ReadInt());
                uint m = (uint)r.ReadInt();
                var rewards = new List<GuildStorageItem>(m < 4096 ? (int)m : 0);
                for (uint i = 0; i < m; i++) rewards.Add(GuildStorageItem.Read(r));
                GuildStorageItem? jumping = null;
                int targetLevel = 0, tutorialEndField = 0;
                string jumpingDesc = "", jumpingNotify = "", jumpingComplete = "";
                if (r.ReadBool())
                {
                    jumping = GuildStorageItem.Read(r);
                    targetLevel = (ushort)r.ReadInt();
                    tutorialEndField = r.ReadInt();
                    jumpingDesc = r.ReadUnicodeString(); jumpingNotify = r.ReadUnicodeString(); jumpingComplete = r.ReadUnicodeString();
                }
                contexts?.Add(new BurningLevelupEvent(id, eventId, endTime, beginLevel, endLevel, bonus, effect, setPopup, setPopupBottom, descPopup,
                    rewardTitle, symbol, targets, rewards, jumping, targetLevel, tutorialEndField, jumpingDesc, jumpingNotify, jumpingComplete));
                return true;
            }
            case "Festival":            // :6100, FestivalContext::Read: id, B, B
            {
                int id = r.ReadInt();
                byte value = r.ReadByte(), useType = r.ReadByte();
                contexts?.Add(new FestivalEvent(id, value, useType));
                return true;
            }
            case "CoupleDance":         // :6224, CoupleDanceContext::Read (gameeventcontext.cpp:1486)
            {
                int id = r.ReadInt(), eventId = r.ReadInt();
                long begin = r.ReadLong(), end = r.ReadLong();
                uint days = (uint)r.ReadInt();
                var daily = new List<(int, int, int)>();
                for (uint i = 0; i < days; i++)
                {
                    uint m = (uint)r.ReadInt();
                    (int, int, int) first = default;   // the dialog binds begin() of each day's list
                    for (uint j = 0; j < m; j++)
                    {
                        int itemId = ItemReader.Name(r.ReadInt()), rarity = r.ReadShort(), count = r.ReadInt();
                        r.ReadBool(); r.ReadBool(); r.ReadBool(); r.ReadBool();
                        if (j == 0) first = (itemId, rarity, count);
                    }
                    daily.Add(first);
                }
                int goodEnd = (ushort)r.ReadShort();
                uint n = (uint)r.ReadInt();
                for (uint i = 0; i < n; i++) Item(r);
                int maxRound = r.ReadByte();
                n = (uint)r.ReadInt();
                var dances = new List<string>();
                for (uint i = 0; i < n; i++) dances.Add(r.ReadUnicodeString());
                n = (uint)r.ReadInt();
                var steps = new List<(string, string)>();
                for (uint i = 0; i < n; i++) { string action = r.ReadUnicodeString(); steps.Add((action, r.ReadUnicodeString())); }
                int fieldId = r.ReadInt();
                coupleDances?.Add(new CoupleDanceEvent(id, eventId, begin, end, daily, goodEnd, maxRound, dances, steps, fieldId));
                return true;
            }
            case "FieldEffect":         // :6292, FieldEffectContext::Read @0x140405610 (gameeventcontext.cpp:2149): id, u8 n x I, W
            {
                int id = r.ReadInt();
                int n = r.ReadByte();
                var fields = new List<int>(n);
                for (int i = 0; i < n; i++) fields.Add(r.ReadInt());
                string effect = r.ReadUnicodeString();
                contexts?.Add(new FieldEffectEvent(id, fields, effect));
                return true;
            }
            case "ExchangeScrollSale":  // :6349: id, I (the rate), i32 n x I (the row ids)
            {
                int id = r.ReadInt(), rate = r.ReadInt();
                uint n = (uint)r.ReadInt();
                var ids = new List<int>((int)Math.Min(n, (uint)Math.Max(0, r.Available / 4)));
                for (uint i = 0; i < n; i++) ids.Add(r.ReadInt());
                exchangeSales?.Add(new ExchangeScrollSaleEvent(id, rate, ids));
                return true;
            }
            case "ItemTradeRestriction":  // :6441: id, I, u16 n x W, u16 n x I
            {
                r.ReadInt(); r.ReadInt();
                int n = (ushort)r.ReadShort();
                for (int i = 0; i < n; i++) W(r);
                n = (ushort)r.ReadShort();
                for (int i = 0; i < n; i++) r.ReadInt();
                return true;
            }
            case "CollectItemGroup":    // :6515, CollectItemGroupContext::Read @0x1404058e0
            {
                int id = r.ReadInt();
                int eventId = r.ReadInt();
                string title = r.ReadUnicodeString();
                long begin = r.ReadLong(), end = r.ReadLong();
                int n = r.ReadInt();
                var conditions = new List<GuildStorageItem>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++) conditions.Add(GuildStorageItem.Read(r));
                var result = GuildStorageItem.Read(r);
                contexts?.Add(new CollectItemGroupEvent(id, eventId, title, begin, end, conditions, result));
                return true;
            }
            case "BingoEvent":          // :6760, BingoContext::Read @0x1404069d0
            {
                int id = r.ReadInt();
                int n = r.ReadInt();
                var rewards = new List<IReadOnlyList<GuildStorageItem>>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n; i++)
                {
                    int m = r.ReadInt();
                    var items = new List<GuildStorageItem>(m > 0 && m < 4096 ? m : 0);
                    for (int j = 0; j < m; j++) items.Add(GuildStorageItem.Read(r));
                    rewards.Add(items);
                }
                int free = r.ReadInt(), cash = r.ReadInt();
                contexts?.Add(new BingoEvent(id, rewards, free, cash));
                return true;
            }
            case "LongTermAttendGift":  // :6898, LongTermAttendGiftContext::Read (gameeventcontext.cpp:2486-2560)
            {
                int id = r.ReadInt();
                string tag = r.ReadUnicodeString();
                r.ReadLong(); r.ReadInt(); r.ReadByte();            // m_40, m_48, m_4c: not used by the dialog
                uint n = (uint)r.ReadInt();
                var rewards = new List<LongTermAttendReward>((int)Math.Min(n, 4096u));
                for (uint i = 0; i < n; i++)
                {
                    int count = r.ReadInt();
                    r.ReadByte();                                    // m_1c
                    rewards.Add(new LongTermAttendReward(count, GuildStorageItem.Read(r), GuildStorageItem.Read(r)));
                }
                long begin = r.ReadLong(), end = r.ReadLong();
                string title = r.ReadUnicodeString();
                int merat = r.ReadInt(), max = r.ReadInt();
                contexts?.Add(new LongTermAttendEvent(id, tag, rewards, begin, end, title, merat, max));
                return true;
            }

            // The GMS2 client's own classes (Gms2OnlyNames), read as its vfunc_4 does; none of them drives a dialog of ours.
            // GameEvent::vfunc_4 only: the id
            case "DungeonHelpBonusReward": case "FieldBossReward": case "GuildPartyDungeonReward": case "LuckyChance":
            case "MiniGameReward": case "NpcShopPremiumItemBonusCount": case "NpcShopShowItem": case "RankDuelReward":
            case "ShutdownCoupleEmotion": case "ShutdownDropId": case "ShutdownItemRemakeOption": case "ShutdownItemTransfer":
            case "ShutdownQuest": case "ShutdownWedding": case "SurvivalPlayRewards":
                r.ReadInt();
                return true;
            // id, i32: IDIP, SurvivalKillExp, SurvivalTimeExp
            case "IDIP": case "SurvivalKillExp": case "SurvivalTimeExp":
                r.ReadInt(); r.ReadInt();
                return true;
            // MeratMarketRecommendSwap (GMS2 @0x1402c8650): id, 3 x i32
            case "MeratMarketRecommendSwap":
                r.ReadInt(); r.ReadInt(); r.ReadInt(); r.ReadInt();
                return true;
            // LimitedQuantity (GMS2 @0x1402d6ee0 -> @0x1402e3450): id, i32, i32, i32 n, n x (i32, i32)
            case "LimitedQuantity":
            {
                r.ReadInt(); r.ReadInt(); r.ReadInt();
                uint n = (uint)r.ReadInt();
                for (uint i = 0; i < n; i++) { r.ReadInt(); r.ReadInt(); }
                return true;
            }
            // SurvivalBox and SurvivalMonster (GMS2 -> @0x1402e0b20): id, 4 int lists (@0x1402d71e0: i32 n, n x i32);
            // SurvivalHotField, SurvivalHotTime and SurvivalDoubleHotField (-> @0x1402e0990): id, 3 int lists, then an i32
            case "SurvivalBox": case "SurvivalMonster": case "SurvivalHotField": case "SurvivalHotTime": case "SurvivalDoubleHotField":
            {
                bool four = name is "SurvivalBox" or "SurvivalMonster";
                r.ReadInt();
                for (int i = four ? 4 : 3; i > 0; i--) Ints(r);
                if (!four) r.ReadInt();
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>Classes only the GMS2 client registers (ClassObjectRegistrar of the GMS2 x64 client): the KMS client has no class for
    /// them, so Create fails there and the list ends (gameeventmanagercli.cpp:144-147).</summary>
    static readonly HashSet<string> Gms2OnlyNames = new(StringComparer.Ordinal)
    {
        "DungeonHelpBonusReward", "FieldBossReward", "GuildPartyDungeonReward", "IDIP", "LimitedQuantity", "LuckyChance",
        "MeratMarketRecommendSwap", "MiniGameReward", "NpcShopPremiumItemBonusCount", "NpcShopShowItem", "RankDuelReward",
        "ShutdownCoupleEmotion", "ShutdownDropId", "ShutdownItemRemakeOption", "ShutdownItemTransfer", "ShutdownQuest",
        "ShutdownWedding", "SurvivalBox", "SurvivalDoubleHotField", "SurvivalHotField", "SurvivalHotTime", "SurvivalKillExp",
        "SurvivalMonster", "SurvivalPlayRewards", "SurvivalTimeExp",
    };

    /// <summary>Classes only the KMS client registers: the GMS2 client has neither the class nor the name, so its list ends there.</summary>
    static readonly HashSet<string> KmsOnlyNames = new(StringComparer.Ordinal)
    {
        "GuildEventFund", "LongTermAttendGift", "SaleLapenshardUpgradeRGB", "ShutdownSkillItem",
    };

    static void W(ByteReader r) => r.ReadUnicodeString();

    /// <summary>CAtlArray/std::vector&lt;unsigned&gt; operator>> (gameevent.cpp:460-555): i32 n, n x i32.</summary>
    static void Ints(ByteReader r)
    {
        uint n = (uint)r.ReadInt();
        for (uint i = 0; i < n; i++) r.ReadInt();
    }

    /// <summary>ItemEntity::Read (commonstruct_wa.cpp:94-102): i32 id, i16 rank, i32 count, 4 bools.</summary>
    static void Item(ByteReader r)
    {
        r.ReadInt(); r.ReadShort(); r.ReadInt();
        r.ReadBool(); r.ReadBool(); r.ReadBool(); r.ReadBool();
    }

    static ShutdownInteractObjectEvent ReadShutdown(ByteReader r)
    {
        int id = r.ReadInt();
        int n = r.ReadInt();
        var objects = new List<(uint, int)>();
        for (int i = 0; i < n; i++)
        {
            uint field = (uint)r.ReadInt();
            int obj = r.ReadInt();
            objects.Add((field, obj));
        }
        return new ShutdownInteractObjectEvent(id, objects);
    }
}
