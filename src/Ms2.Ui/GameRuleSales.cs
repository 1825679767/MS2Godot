using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The game rule's sale rate maps the sale windows read (Unk_GameRuleRateMap, commonfiles/gamerule.h:53-100), as
/// GameEventManagerCli (gameeventmanagercli.cpp) fills them from the GameEvent messages:
/// <list type="bullet">
/// <item>SaleGemStoneUpgrade (m_588 under key 0): SetSaleGemStoneUpgradeRate @0x140478e80, RemoveSaleGemStoneUpgradeRate
/// @0x140478ef0, <see cref="GemStoneUpgradeRate"/> = GetSaleGemStoneUpgradeRate @0x140478f60.</item>
/// <item>PetComposeSale (m_e78 under key 0): SetPetComposeSaleRate @0x14047f590, RemovePetComposeSaleRate @0x14047f600,
/// <see cref="PetComposeRate"/> = GetPetComposeSaleRate @0x14047f520, <see cref="ApplyPetComposeSale"/> @0x14047f670.</item>
/// <item>SaleRemake (m_568 under the item class): SetRemakeSaleRate @0x140478bd0, RemoveRemakeSaleRate @0x140478c50,
/// <see cref="RemakeRate"/> = GetRemakeSaleRate @0x140478db0.</item>
/// <item>BlackMarketFeeDiscount (m_690 rate, m_698 begin, m_6a0 end; one value, the last event wins): SetBlackMarketFeeDiscount
/// @0x140479510 from OnStart (gameevent.cpp:1314, only for a rate in 0..10000), (-1, 0, 0) from vfunc_6 (:1325);
/// <see cref="BlackMarketFeeDiscountRate"/> = GetBlackMarketFeeDiscountRate @0x140479560, <see cref="BlackMarketFeeDiscountBegin"/>
/// @0x140479580, <see cref="BlackMarketFeeDiscountEnd"/> @0x1404795a0.</item>
/// <item>SaleUGCDesign (m_8f0 under key 0): SetSaleUgcDesignRate @0x14047b9d0, RemoveSaleUgcDesignRate @0x14047ba40,
/// <see cref="UgcDesignRate"/> = GetSaleUgcDesignRate @0x14047bab0.</item>
/// <item>PetMastery (m_d88 and m_dd8 under key 0, one event sets both): SetPetMasteryRate @0x14047ef70 and FUN_14047f180
/// @0x14047f180, removed by RemovePetMasteryRate @0x14047efe0 and FUN_14047f1f0 @0x14047f1f0; <see cref="PetMasteryEventActive"/> =
/// IsPetMasteryEventActive @0x14047f0f0 and <see cref="PetTamingEventActive"/> = FUN_14047f300 @0x14047f300 (a rate above 0).</item>
/// </list>
/// Each key's rate is the largest of its running events' rates (Recompute @0x1404a6e40), 0 with none.
/// <para>The manager keys its events by id across every type; this holder only sees these types, so an id it shares with
/// another type's event is not skipped or replaced as in the client.</para>
/// </summary>
public sealed class GameRuleSales
{
    // (kind, item class) -> event id -> rate; the event's key is kept so a removal by id finds it (vfunc_6 knows its own m_d4)
    readonly Dictionary<(GameRuleSaleKind, int), Dictionary<int, int>> maps = new();
    readonly Dictionary<int, (GameRuleSaleKind, int)> keyOf = new();

    /// <summary>GetSaleGemStoneUpgradeRate: m_588.Get(0, 0).</summary>
    public uint GemStoneUpgradeRate => Get(GameRuleSaleKind.GemStoneUpgrade, 0);

    /// <summary>GetPetComposeSaleRate: m_e78.Get(0, 0).</summary>
    public uint PetComposeRate => Get(GameRuleSaleKind.PetCompose, 0);

    /// <summary>GetBlackMarketFeeDiscountRate: -1 (the ctor and every vfunc_6) or the rate in 0..10000.</summary>
    public int BlackMarketFeeDiscountRate { get; private set; } = -1;
    /// <summary>GetBlackMarketFeeDiscountBeginTime (an MS time).</summary>
    public long BlackMarketFeeDiscountBegin { get; private set; }
    /// <summary>GetBlackMarketFeeDiscountEndTime (an MS time).</summary>
    public long BlackMarketFeeDiscountEnd { get; private set; }

    /// <summary>GetSaleUgcDesignRate: m_8f0.Get(0, 0).</summary>
    public uint UgcDesignRate => Get(GameRuleSaleKind.UgcDesign, 0);

    /// <summary>
    /// FUN_14088df20 (@0x14088df20, unit_14088dbf0_ugcreservationdatehelpers.cpp:93-102): the value itself at rate 0, 0 at the whole
    /// (rate == total), else value * (u64)(total - rate) (64-bit, wrapping) divided by total as a signed 64-bit number. A rate past the
    /// whole wraps total - rate as an unsigned 32-bit number. The design window prices a design with (rate, 10000, sale price).
    /// </summary>
    public static long RemainingShare(uint rate, uint total, long value)
    {
        if (rate == 0) return value;
        if (rate == total) return 0;
        return unchecked(value * (long)(ulong)(total - rate) / total);
    }

    /// <summary>CGameRule::IsPetMasteryEventActive (@0x14047f0f0, gamerule.cpp:2741): the largest running pet mastery rate (m_d88) is above 0.</summary>
    public bool PetMasteryEventActive => Get(GameRuleSaleKind.PetMastery, 0) > 0;

    /// <summary>CGameRule::FUN_14047f300 (gamerule.cpp:2777): the largest running pet taming rate (m_dd8) is above 0.</summary>
    public bool PetTamingEventActive => Get(GameRuleSaleKind.PetTaming, 0) > 0;

    /// <summary>GetRemakeSaleRate(type): the larger of the class's rate and the rate of class 0 (all).</summary>
    public uint RemakeRate(int itemClass) => Math.Max(Get(GameRuleSaleKind.Remake, itemClass), Get(GameRuleSaleKind.Remake, 0));

    /// <summary>CGameRule::FUN_140478cd0 (gamerule.cpp:1208): the remake sale rate of an item, by its class: 1 armor
    /// (CItemData::FUN_14053d600, equip subtype 0xd-0x11 or 0x16), 2 accessory (FUN_14053d5c0, 0xc or 0x12-0x15), 3 pet,
    /// else 0 (itemdata.cpp:943-970).</summary>
    public uint RemakeRateOf(Items.ItemData data) => data == null ? 0 : RemakeRate(RemakeSaleClass(data));

    public static int RemakeSaleClass(Items.ItemData data) => data.EquipSubtype switch
    {
        >= 0xd and <= 0x11 or 0x16 => 1,
        0xc or (>= 0x12 and <= 0x15) => 2,
        _ => data.IsPetItem ? 3 : 0,
    };

    /// <summary>ApplyPetComposeSale: the value itself at rate 0, else (unsigned)FUN_140482050((unsigned)value, rate)
    /// (gamerule.cpp:360: (unsigned)(value * (1 - rate / 10000) + 1e-06)).</summary>
    public long ApplyPetComposeSale(long value)
    {
        uint rate = PetComposeRate;
        if (rate == 0) return value;
        return (uint)((uint)value * (1.0 - rate / 10000.0) + 1e-06);
    }

    /// <summary>GameEventManagerCli::Dispatch (:77-95) for one GameEvent message.</summary>
    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
                // Add (@0x140ceb730, :211-220): an id already held is not added again; else OnStart
                foreach (var e in m.GameRuleSaleEvents)
                    if (!keyOf.ContainsKey(e.Id)) Set(e);
                break;
            case 2:
                // Remove (@0x140ceb2a0, :223-233): a held id's vfunc_6
                foreach (int id in m.RemovedIds) Remove(id);
                break;
            case 3:
                // Update (@0x140ceba50, :236-242): the held event's vfunc_6, then OnStart
                foreach (var e in m.GameRuleSaleEvents) { Remove(e.Id); Set(e); }
                break;
        }
    }

    /// <summary>GameEventManagerCli::Clear (@0x140ceac00, :98-107): every event's vfunc_6.</summary>
    public void Clear()
    {
        maps.Clear();
        keyOf.Clear();
        ResetFeeDiscount();
    }

    void ResetFeeDiscount()
    {
        BlackMarketFeeDiscountRate = -1;
        BlackMarketFeeDiscountBegin = BlackMarketFeeDiscountEnd = 0;
    }

    void Set(GameRuleSaleEvent e)
    {
        if (e.Kind == GameRuleSaleKind.BlackMarketFeeDiscount)
        {
            // OnStart (:1314): Unk_GameEventIntRange(0, 10000); outside it the client asserts and sets nothing (the event is still held)
            keyOf[e.Id] = (e.Kind, 0);
            if (e.Rate is >= 0 and <= 10000)
            {
                BlackMarketFeeDiscountRate = e.Rate;
                BlackMarketFeeDiscountBegin = e.Begin;
                BlackMarketFeeDiscountEnd = e.End;
            }
            return;
        }
        var key = (e.Kind, e.Kind == GameRuleSaleKind.Remake ? e.ItemClass : 0);
        if (!maps.TryGetValue(key, out var rates)) maps[key] = rates = new Dictionary<int, int>();
        rates[e.Id] = e.Rate;
        keyOf[e.Id] = key;
        if (e.Kind != GameRuleSaleKind.PetMastery) return;
        // OnStart's second call: the taming rate on m_dd8, under the same event id
        var taming = (GameRuleSaleKind.PetTaming, 0);
        if (!maps.TryGetValue(taming, out var tamingRates)) maps[taming] = tamingRates = new Dictionary<int, int>();
        tamingRates[e.Id] = e.TamingRate;
    }

    void Remove(int id)
    {
        if (!keyOf.Remove(id, out var key)) return;
        if (key.Item1 == GameRuleSaleKind.BlackMarketFeeDiscount) { ResetFeeDiscount(); return; }   // vfunc_6 (:1325)
        if (maps.TryGetValue(key, out var rates) && rates.Remove(id) && rates.Count == 0) maps.Remove(key);
        if (key.Item1 != GameRuleSaleKind.PetMastery) return;
        var taming = (GameRuleSaleKind.PetTaming, 0);
        if (maps.TryGetValue(taming, out var tamingRates) && tamingRates.Remove(id) && tamingRates.Count == 0) maps.Remove(taming);
    }

    uint Get(GameRuleSaleKind kind, int itemClass)
    {
        // Recompute: the largest of the key's rates (unsigned long); a key with none is erased and Get gives 0
        if (!maps.TryGetValue((kind, itemClass), out var rates)) return 0;
        uint max = 0;
        foreach (int r in rates.Values) max = Math.Max(max, (uint)r);
        return max;
    }
}
