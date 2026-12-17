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
    }

    void Set(GameRuleSaleEvent e)
    {
        var key = (e.Kind, e.Kind == GameRuleSaleKind.Remake ? e.ItemClass : 0);
        if (!maps.TryGetValue(key, out var rates)) maps[key] = rates = new Dictionary<int, int>();
        rates[e.Id] = e.Rate;
        keyOf[e.Id] = key;
    }

    void Remove(int id)
    {
        if (!keyOf.Remove(id, out var key)) return;
        if (maps.TryGetValue(key, out var rates) && rates.Remove(id) && rates.Count == 0) maps.Remove(key);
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
