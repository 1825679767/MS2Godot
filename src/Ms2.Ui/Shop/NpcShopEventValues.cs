using System.Globalization;
using System.Xml.Linq;
using Ms2.Net.Packets;

namespace Ms2.Ui.Shop;

/// <summary>CNpcShopGivePointContextCNSpring (commonfiles/gameeventcontext.cpp:1536-1575): the point item a shop gives on a buy and
/// its percents (1/10000) of the price, normal and for label 3 products.</summary>
public sealed record NpcShopGivePoint(int Type, int GiveItemId, uint NormalPercent, uint SpecialPercent)
{
    /// <summary>CNpcShopGivePointContextBase::Create (@0x140402150, :1551): type 1 only, its xml's root giveItemID, normalPercent
    /// and specialPercent (a missing one stays 0); null for any other type, an xml that does not load or has no root.</summary>
    public static NpcShopGivePoint Create(int type, string xml)
    {
        if (type != 1 || string.IsNullOrEmpty(xml)) return null;
        XElement root;
        try { root = XDocument.Parse(xml).Root; }
        catch (System.Xml.XmlException) { return null; }
        if (root == null) return null;
        return new NpcShopGivePoint(type, (int)Attr(root, "giveItemID"), Attr(root, "normalPercent"), Attr(root, "specialPercent"));
    }

    static uint Attr(XElement e, string name) =>
        uint.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : 0;

    /// <summary>CNSpring::GetGivePoint (@0x1404020b0, :1536): 0 for a free product or a currency other than 4 and 9; else the
    /// price times the percent (the special one for label 3) / 10000, rounded up.</summary>
    public long Points(long price, int currencyType, int label)
    {
        if (price == 0) return 0;
        if (currencyType != 4 && currencyType != 9) return 0;
        uint percent = label == 3 ? SpecialPercent : NormalPercent;
        return (long)Math.Ceiling(price * percent / 10000.0);
    }

    /// <summary>CNpcShopGivePointContextBase::GetGivePoint (@0x140402390): 0 without a context; type 1 asks the CN spring one
    /// with the product's sale price (m_a0), currency type (m_88) and label (m_bc).</summary>
    public static long Points(NpcShopGivePoint context, long price, int currencyType, int label) =>
        context is { Type: 1 } ? context.Points(price, currencyType, label) : 0;
}

/// <summary>
/// CGameEventValueNpcShopGivePoint, CGameEventValueNpcShopResetPriceSale and CGameEventValueNpcShopTalk (commonfiles/gameeventvalue.cpp:
/// 1204-1265): the running GameEventNpcShopGivePoint contexts, GameEventNpcShopResetPriceSale rates and GameEventNpcShopTalk text
/// ids, by shop id. An event's OnStart sets its shop's slot (SetAt: a later one replaces it), its end (vfunc_6) removes the shop's
/// slot (gameevent.cpp:5277-5435).
/// </summary>
public sealed class NpcShopEventValues
{
    readonly Dictionary<int, NpcShopGivePoint> givePoints = new();
    readonly Dictionary<int, uint> resetSales = new();
    readonly Dictionary<int, uint> talks = new();
    readonly HeldEventContexts<NpcShopGivePointEvent> givePointEvents = new(e => e.Id);
    readonly HeldEventContexts<NpcShopResetPriceSaleEvent> resetSaleEvents = new(e => e.Id);
    readonly HeldEventContexts<NpcShopTalkEvent> talkEvents = new(e => e.Id);

    public NpcShopEventValues()
    {
        givePointEvents.Started += e =>
        {
            // OnStart: Create, then Set when it gave a context (gameevent.cpp:5360)
            if (NpcShopGivePoint.Create(e.Type, e.Xml) is { } c) givePoints[e.ShopId] = c;
        };
        givePointEvents.Ended += e => givePoints.Remove(e.ShopId);
        resetSaleEvents.Started += e => resetSales[e.ShopId] = (uint)e.Rate;
        resetSaleEvents.Ended += e => resetSales.Remove(e.ShopId);
        talkEvents.Started += e => talks[e.ShopId] = (uint)e.TextId;     // OnStart: Set(m_d0, m_d4) (gameevent.cpp:5304)
        talkEvents.Ended += e => talks.Remove(e.ShopId);                // vfunc_6: Remove(m_d0)
    }

    /// <summary>CGameEventValueNpcShopGivePoint::Get (Lookup): the shop's give-point context, null without one.</summary>
    public NpcShopGivePoint GivePoint(int shopId) => givePoints.GetValueOrDefault(shopId);

    /// <summary>CGameEventValueNpcShopResetPriceSale::Get: the shop's reset price discount (1/10000), 0 without one.</summary>
    public uint ResetPriceSale(int shopId) => resetSales.GetValueOrDefault(shopId);

    /// <summary>CGameEventValueNpcShopTalk::Get (@0x1404271c0, gameeventvalue.cpp:1224): the shop's talk text id, 0 without one.</summary>
    public uint Talk(int shopId) => talks.GetValueOrDefault(shopId);

    /// <summary>One GameEvent message: kinds 0 and 1 start, 2 ends, 3 ends the old event and starts the new one.</summary>
    public void Apply(GameEventMessage m)
    {
        if (m == null) return;
        givePointEvents.Apply(m);
        resetSaleEvents.Apply(m);
        talkEvents.Apply(m);
    }

    public void Clear()
    {
        givePointEvents.Clear();
        resetSaleEvents.Clear();
        talkEvents.Clear();
        givePoints.Clear();
        resetSales.Clear();
        talks.Clear();
    }
}
