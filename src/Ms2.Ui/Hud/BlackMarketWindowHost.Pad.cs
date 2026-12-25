using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The black market with the pad: the shoulders go from the search to the own listings, the triggers from the items to the mesos.
/// Buying, listing and taking back ask the original's questions. An item comes onto the counter from the bag, by its confirm there.</summary>
public sealed partial class BlackMarketWindowHost
{
    static MarketHit HitOf(in PadPart p) => new((MarketSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override object PadPage => Window.PadPage;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)Window.PadFirst.Part, Window.PadFirst.Index);
    protected override long PadThing(in PadPart p) => (MarketSpot)p.Kind switch
    {
        MarketSpot.Row => Window.PadRow(p.Index),
        MarketSpot.SaleSlot or MarketSpot.Register => Window.Sale?.Uid ?? 0,
        _ => 0,
    };
    protected override int PadPlaceOf(int kind, long thing)
    {
        if ((MarketSpot)kind == MarketSpot.Row)
            for (int i = 0; i < Window.RowCount; i++) if (Window.PadRow(i) == thing) return i;
        return -1;
    }
    protected override void PadLight(in PadPart p) { var (x, y, w, h) = PadMark(p); Window.Light(HitOf(p), x + w / 2, y + h / 2); }
    protected override (double X, double Y, double Width, double Height) PadMark(in PadPart p) => (MarketSpot)p.Kind switch
    {
        MarketSpot.Details => Window.Box(MarketSpot.Details),
        MarketSpot.Field => BlackMarketWindow.FieldBox((MarketField)p.Index),
        _ => base.PadMark(p),
    };

    protected override string PadWord(in PadPart p)
    {
        var h = HitOf(p);
        if (h.Part == MarketSpot.Row) return Window.RowEnabled(p.Index) ? PadMenu.Plain(Localize(Window.ButtonOf(p.Index))) : null;
        if (!Window.Enabled(h)) return null;
        return h.Part switch
        {
            MarketSpot.Close => PadOwn("close"),
            MarketSpot.Search or MarketSpot.MesoSearch => Localize("$s_blackmarket_btn_search"),
            MarketSpot.Register => Localize("$s_blackmarket_btn_register"),
            MarketSpot.SaleSlot => Window.Sale != null && !Window.Waiting ? PadOwn("take") : null,
            MarketSpot.Field => (int)Window.Focused == p.Index ? base.PadWord(p) : PadOwn("type"),
            MarketSpot.Box or MarketSpot.Choice => PadOwn("choose"),
            _ => base.PadWord(p),
        };
    }

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((MarketSpot)p.Kind == MarketSpot.SaleSlot) Window.PickClearSale(); else Window.PadClick(HitOf(p));
    }

    protected override bool PadHasLines(in PadPart p) => (MarketSpot)p.Kind == MarketSpot.Row ? Window.GoodsAt(p.Index) != null
        : (MarketSpot)p.Kind == MarketSpot.SaleSlot && Window.Sale != null;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        bool sale = (MarketSpot)p.Kind == MarketSpot.SaleSlot;
        int row = sale ? -1 : p.Index;
        long id = sale ? Window.Sale.Uid : Window.PadRow(row);
        Action For(Action act) => () => { if ((sale ? Window.Sale?.Uid ?? 0 : Window.PadRow(row)) == id) act(); };
        menu.Title = sale ? Window.Sale.Name : Window.GoodsAt(row).Name;
        if (sale) menu.Add(PadOwn("take"), For(Window.PickClearSale));
        else if (Window.RowEnabled(row)) menu.Add(Localize(Window.ButtonOf(row)), For(() => Window.PickButton(row)));
        if (sale || !Window.Mesos) menu.Add(Localize(InventoryController.OfferKey + "preview"), For(() => controller.Preview(sale ? "ItemGUID" : "MarketSN", sale ? id : Window.IdAt(row))));
        menu.Add(Localize(InventoryController.OfferKey + "link"), For(() => Window.Linked?.Invoke(row)));
    }

    protected override string PadItemSlot(in PadPart p) => null;

    protected override bool PadCancel()
    {
        if (Window.OpenList != MarketList.None) { Window.CloseList(); return true; }
        if (Window.Focused == MarketField.None) return false;
        Window.PadClick(new(MarketSpot.Field, (int)Window.Focused));
        return true;
    }

    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => true;
    protected override bool PadTab(int by) { Window.PickTab(!Window.Selling); return true; }
    protected override bool PadHasCategories => Window.Setup.Mesos;
    protected override bool PadCategory(int by)
    {
        if (!Window.Setup.Mesos) return false;
        Window.PickGoods(!Window.Mesos);
        return true;
    }

    protected override bool PadAdjusts(in PadPart p) => (MarketSpot)p.Kind == MarketSpot.Field && BlackMarketWindow.PadSteps((MarketField)p.Index) && Window.Enabled(HitOf(p));
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (!PadAdjusts(p)) return false;
        Window.Step((MarketField)p.Index, by);
        return true;
    }
}
