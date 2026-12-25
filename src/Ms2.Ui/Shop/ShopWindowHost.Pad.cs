using Ms2.Ui.Hud;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Shop;

/// <summary>The shop used with the pad. What the original sends with the click alone is asked first here: a pad's focus is on something
/// sooner than a mouse.</summary>
public sealed partial class ShopWindowHost
{
    static ShopHit HitOf(in PadPart p) => new((ShopPart)p.Kind, p.Index);

    protected override bool HasPadPlaces => Window.Opened != null;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)ShopPart.Cell, Window.FirstCell);
    protected override long PadThing(in PadPart p) => (ShopPart)p.Kind switch
    {
        ShopPart.Cell when Window.RowAt(HitOf(p)) is { } row => (long)row.Kind << 32 | (uint)row.Serial,
        ShopPart.WornDelete => Window.Worn[p.Index].Slot + 1,
        _ => 0,
    };
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (ShopPart)p.Kind switch
    {
        ShopPart.Cell => Window.RowAt(HitOf(p)) is not { } row ? null
            : ShopWindow.ShowsOnly(row) ? Window.HasPreview(row) ? Localize(InventoryController.OfferKey + "preview") : null
            : Window.IsSoldOut(row) ? null : Common("s_word_buy", "ok"),
        ShopPart.Search => PadOwn("type"),
        ShopPart.Close => PadOwn("close"),
        ShopPart.WornDelete => Localize("$s_ms2godot_bag_take_off"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if (!Window.Enabled) return;    // it waits for an answer; cancel still closes it
        var hit = HitOf(p);
        switch (hit.Part)
        {
            case ShopPart.Cell when Window.RowAt(hit) is { } row:
                if (ShopWindow.ShowsOnly(row)) { Window.Preview(hit.Index); return; }
                void Buy() { if (Window.RowAt(hit) is { } now && now.Kind == row.Kind && now.Serial == row.Serial) Window.PadClick(new(ShopPart.Buy, hit.Index)); }
                if (controller.BuyQuestion(row) is { } question) menu.Ask(question, Common("s_word_no", "no"), Common("s_word_buy", "ok"), Buy);
                else Buy();
                return;
            case ShopPart.Reset:
                string price = controller.ResetPriceText;
                menu.Ask($"{PadOwn("restock")}  {price}", Common("s_word_no", "no"), Common("s_word_yes", "ok"),
                    () => { if (controller.ResetPriceText == price) Window.Restock(); });
                return;
            default: Window.PadClick(hit); return;
        }
    }

    protected override bool PadHasLines(in PadPart p) => (ShopPart)p.Kind == ShopPart.Cell && Window.RowAt(HitOf(p)) is { } row && !ShopWindow.ShowsOnly(row);
    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        var hit = HitOf(p);
        var row = Window.RowAt(hit);
        var place = p;
        Action For(Action<int> act) => () => { if (Window.RowAt(hit) is { } now && now.Kind == row.Kind && now.Serial == row.Serial) act(hit.Index); };
        menu.Title = Host.Model.Tables.ItemName((int)row.ItemId) ?? "";
        if (!Window.IsSoldOut(row)) menu.Add(Common("s_word_buy", "ok"), For(_ => PadPress(place, menu)));
        menu.Add(Localize(InventoryController.OfferKey + "preview"), For(Window.HasPreview(row) ? Window.Preview : Window.Use));
        menu.Add(Localize(InventoryController.OfferKey + "link"), For(Window.Link));
    }

    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.EndSearch();
    protected override bool PadScroll(in PadPart p, int rows) => (ShopPart)p.Kind == ShopPart.Cell && Window.ScrollBy(rows);
    protected override bool PadHasTabs => Window.Tabs.Count > 1;
    protected override bool PadHasCategories => Window.Lines.Count > 1;
    protected override bool PadTab(int by) => Window.StepTab(by);
    protected override bool PadCategory(int by) => Window.StepLine(by);
}
