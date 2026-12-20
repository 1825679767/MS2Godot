using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The running housing sale events (GameEventSaleHousing, commonfiles/gameevent.cpp:2395-2475) and the CGameRule box map they
/// write (m_ad0, a CRBMap of event id to the event's sale cubes, gamerule.h:497): OnStart (@0x1403c3800) calls SetSaleCubes
/// (@0x14047be80, m_ad0.SetAt(id, cubes)), vfunc_6 (@0x1403c3850) calls RemoveSaleCubes (@0x14047bfc0, removes the id).
/// The cube palette (UGCCube::FUN_140def620, ugccubepalette.cpp:207) and the item tooltip (astooltip.cpp:1796) price a housing
/// item through <see cref="SalePrice"/>.
/// </summary>
public sealed class SaleHousings
{
    public readonly HeldEventContexts<SaleHousingEvent> Held = new(e => e.Id);

    // m_ad0: event id (unsigned, ascending) -> the event's cubes in their multimap order.
    readonly SortedDictionary<uint, IReadOnlyList<SaleCube>> boxes = new();

    public SaleHousings()
    {
        Held.Started += e => boxes[(uint)e.Id] = e.Cubes ?? Array.Empty<SaleCube>();
        Held.Ended += e => boxes.Remove((uint)e.Id);
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    public void Clear()
    {
        Held.Clear();
        boxes.Clear();
    }

    /// <summary>
    /// CGameRule::FUN_14047bc50 (@0x14047bc50, gamerule.cpp:1985-2003): the boxes in event id order, in each the cubes with the
    /// item's filter in their multimap order; the first cube of the item's price type prices it at
    /// <c>(long)((float)price * (1 - (float)(uint)rate / 10000) + 0.5f)</c>. No match keeps the price.
    /// </summary>
    public long SalePrice(int filter, int priceType, long price)
    {
        foreach (var cubes in boxes.Values)
            foreach (var c in cubes)
            {
                if (c.Filter != filter || c.PriceType != priceType) continue;
                return (long)((float)price * (1.0f - (float)(uint)c.Rate / 10000.0f) + 0.5f);
            }
        return price;
    }
}
