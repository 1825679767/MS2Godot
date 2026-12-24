using Ms2.Avm2;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMapleSurvivalBuyBundleDialog (the restored client's maplesurvivalbuybundledialog.cpp, ported from the GMS 2019 client
/// 0x79ea20-0x79f200; UI id 0x4fc2, type name "MapleSurvivalBuyBundleDialog", movie uimaplesurvivalbuybundledialog): the
/// Mushking Royale pass bought alone or as the bundle with a bonus item, opened by the pass window's buy while the pass bundle game
/// event runs (<see cref="MapleSurvivalPassDialogController.OpenBuyBundle"/>). Both buttons show their price, the bonus slot the
/// event's item, and the bundle button's m_originPrice the plain price when that is the lower one; a buy sends BuyPass and closes.
/// </summary>
public sealed class MapleSurvivalBuyBundleDialogController : UiController
{
    public MapleSurvivalBuyBundleDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uimaplesurvivalbuybundledialog";
    protected override bool TweenEnabled => true;   // UIMapleSurvivalBuyBundleDialog ctor (GMS2): SetTweenEnabled(1) (call @0x14068f083)
    /// <summary>The movie's dialog class adds no method of its own (toString only), so the root is found by its class.</summary>
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass("scaleform.ms2.controls.dialog.Survival.MapleSurvivalBuyBundleDialog");
    public override string TypeName => Name;                 // GetTypeName (GMS 0x79ea20)
    public const string Name = "MapleSurvivalBuyBundleDialog";
    public const int UiId = 0x4fc2;

    public MapleSurvivalManager Survival { get; }

    /// <summary>GetMapleSurvivalPassBundle (<see cref="MapleSurvivalPassBundle.Get"/>); null: never set.</summary>
    public MapleSurvivalPassBundle Bundle;
    /// <summary>The price of the period whose pass is on sale, 0 without one (the global client: <see cref="Ms2.Formats.World.MapleSurvivalTable.OnSale"/>).</summary>
    public Func<long> SeasonPrice = () => 0;
    /// <summary>The global client's wallet check before a buy.</summary>
    public Func<long, bool> HasMerets = _ => true;
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, kind, 1).</summary>
    public Action<string, int> SystemNotice = (_, _) => { };

    object buyDefault, buyBundle, bonusItem;
    long defaultPrice, bundlePrice, originPrice;
    int bonusItemId;

    /// <summary>m_defaultPrice, m_bundlePrice, m_bonusItemId as last filled.</summary>
    public long DefaultPrice => defaultPrice;
    public long BundlePrice => bundlePrice;
    public int BonusItemId => bonusItemId;

    bool GetBundle(out long a, out long b, out int c)
    {
        a = b = 0;
        c = 0;
        originPrice = 0;
        if (Bundle == null || !Bundle.Get(out a, out b, out c)) return false;
        // The global event carries the bundle's price, then its price before the discount; the plain price is the running period's.
        if (Survival.Gms2()) (a, b, originPrice) = (SeasonPrice(), a, b);
        return true;
    }

    /// <summary>
    /// OnLoadComplete (GMS 0x79f200): closes without the movie, or unless the bundle runs with both prices and the item set; else
    /// the close button and drag bar, the two buy buttons' clicks, the bonus item slot, then <see cref="Refresh"/>.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) { Close(); return; }
        if (!GetBundle(out defaultPrice, out bundlePrice, out int item) || defaultPrice == 0 || bundlePrice == 0 || item == 0)
        {
            Close();
            return;
        }
        if (Host.Child("m_closeButton") is { } close) Click(close, "bundle close", Close);
        if (Host.Child("m_dragBar") is { } bar) Host.Invoke(Host.Entity, "setDragBar", bar);
        bonusItemId = item;
        buyDefault = Host.Child("m_buyDefault");
        buyBundle = Host.Child("m_buyBundle");
        if (buyDefault != null) Click(buyDefault, "bundle buy default", OnBuyDefault);
        if (buyBundle != null) Click(buyBundle, "bundle buy bundle", OnBuyBundle);
        bonusItem = Host.Child("m_bonusItemSlot");
        Refresh();
    }

    /// <summary>The close hook (GMS 0x79ec70): the children and the bundle forgotten.</summary>
    public override void Close()
    {
        if (IsClosed) return;
        buyDefault = buyBundle = bonusItem = null;
        defaultPrice = bundlePrice = originPrice = 0;
        bonusItemId = 0;
        base.Close();
    }

    /// <summary>
    /// Refresh (GMS 0x79f200 body, and MushkingUI::BuyBundle_OnBundle on an open window): nothing before the movie; closes once the
    /// bundle ended; else each button's label is its price (%I64d), the bonus slot holds the item (SetItem(id, 1, 1)) and the bundle
    /// button's m_originPrice.m_textField the plain price when it is below the bundle's, else empty.
    /// </summary>
    public void Refresh()
    {
        if (Host?.Entity == null) return;
        if (!GetBundle(out long a, out long b, out int item)) { Close(); return; }
        defaultPrice = a;
        bundlePrice = b;
        bonusItemId = item;
        bool global = Survival.Gms2();
        if (buyDefault != null) Host.Set(buyDefault, "label", Price(defaultPrice));
        if (buyBundle != null) Host.Set(buyBundle, "label", Price(bundlePrice));
        if (bonusItem != null)
        {
            var data = new List<(string, object)>();
            int rank = global && Model?.Tables.Items.Get(bonusItemId)?.Rank is int r and > 0 ? r : 1;
            if (!ItemSlot.BuildById(data, bonusItemId, rank, 1, Model, Model.ItemSlotSources)) data.Add(("itemID", 0u));
            Host.Invoke(bonusItem, "setSlotData", Host.Obj(data.ToArray()));
        }
        if (global) SetOrigin(buyDefault, "");
        long origin = global ? originPrice > bundlePrice ? originPrice : 0 : defaultPrice < bundlePrice ? defaultPrice : 0;
        SetOrigin(buyBundle, origin != 0 ? Price(origin) : "");
    }

    /// <summary>A price: with thousands separators on the global client (FUN_1409404f0), plain digits on the Korean one.</summary>
    string Price(long price) => price.ToString(Survival.Gms2() ? "N0" : "D", System.Globalization.CultureInfo.InvariantCulture);

    void SetOrigin(object button, string text)
    {
        if (button != null && Host.Get(button, "m_originPrice") is AsObject origin && Host.Get(origin, "m_textField") is AsObject field)
            Host.Set(field, "text", text);
    }

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    void Click(object button, string name, Action a) =>
        Host.Invoke(button, "addEventListener", "buttonClick", Handler(name, a), false, 0, false);

    /// <summary>OnBuyDefault (GMS 0x79ed70): BuyPass(false, the plain price), then close. The client's wallet check before the send
    /// is left out as in the restored client: the server checks the price. The global client (@0x14068f0c0 on) buys only at the
    /// running period's price, checks the merets and closes in every case.</summary>
    public void OnBuyDefault()
    {
        if (Host?.Entity == null || defaultPrice == 0) return;
        if (!Survival.Gms2() || SeasonPrice() == defaultPrice) Buy(false, defaultPrice);
        Close();
    }

    void Buy(bool bundle, long price)
    {
        if (Survival.Gms2() && !HasMerets(price)) SystemNotice(CommonByKey("s_err_lack_merat"), 1);
        else Survival.BuyPass(bundle, price);
    }

    /// <summary>OnBuyBundle (GMS 0x79efe0): BuyPass(true, the bundle price), then close.</summary>
    public void OnBuyBundle()
    {
        if (Host?.Entity == null || bundlePrice == 0) return;
        if (!Survival.Gms2() || SeasonPrice() != 0) Buy(true, bundlePrice);
        Close();
    }

    /// <summary>The struck-through plain price on the bundle button (tests, the live log).</summary>
    public string OriginPriceText =>
        buyBundle != null && Host.Get(buyBundle, "m_originPrice") is AsObject origin && Host.Get(origin, "m_textField") is AsObject field
            ? Rt.ToString(Host.Get(field, "text")) : null;

    /// <summary>A buy button's label (tests, the live log).</summary>
    public string Label(bool bundle) => (bundle ? buyBundle : buyDefault) is { } b ? Rt.ToString(Host.Get(b, "label")) : null;
}
