using Ms2.Ui.Items;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The bag used with the pad: confirm does what the item's main click does (<see cref="InventoryController.MainOffer"/>), the list
/// what its other clicks, drags and the buttons below the slots do. The rules are the bag's; here is only which of them applies.</summary>
public sealed partial class BagWindowHost
{
    readonly List<BagChange> changes = new();

    static BagHit HitOf(in PadPart p) => new((BagPart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.Candidates.Count > 0
        ? ((int)BagPart.Candidate, Window.FirstCandidate) : ((int)BagPart.Slot, Window.FirstRow * BagWindow.Columns);
    protected override long PadThing(in PadPart p) => (BagPart)p.Kind == BagPart.Slot ? Window.ItemAt(p.Index) : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p)
    {
        switch ((BagPart)p.Kind)
        {
            case BagPart.Slot: return controller.MainOffer(controller.SlotItem(p.Index)) is { None: false } offer ? offer.Label : null;
            case BagPart.Close: return PadOwn("close");
            case BagPart.Button: return Window.Buttons[p.Index].Enabled ? base.PadWord(p) : null;
            case BagPart.Search: return PadOwn("type");
            default: return base.PadWord(p);
        }
    }

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((BagPart)p.Kind != BagPart.Slot) { Window.PadClick(HitOf(p)); return; }
        int slot = p.Index;
        if (controller.SlotItem(slot) is not { } item || controller.MainOffer(item) is not { None: false } offer) return;
        long id = item.Uid;
        void Click()
        {
            // asked once more: the slot has another item by now, or a window opened or closed and the same click does another thing
            if (Window.ItemAt(slot) != id || controller.MainOffer(controller.SlotItem(slot)).Act != offer.Act) return;
            Send("notifySlotUse", InventoryController.SlotName(slot), InventoryController.ClickOf(offer.Act));
        }
        if (offer.Act == BagMain.Sell && offer.Why == null && controller.SellsUnasked(item))
            menu.Ask(offer.Label + ": " + NameOf(item), Common("s_word_no", "no"), offer.Label, Click);
        else Click();
    }

    static string NameOf(Item item, InventoryController bag) => new ItemTooltip(bag.Model, 0).Name(item) ?? "";
    string NameOf(Item item) => NameOf(item, controller);

    protected override bool PadHasLines(in PadPart p) => (BagPart)p.Kind == BagPart.Slot && Window.ItemAt(p.Index) != 0;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if ((BagPart)p.Kind != BagPart.Slot || controller.SlotItem(p.Index) is not { } item) return;
        int slot = p.Index;
        long id = item.Uid;
        var place = p;
        bool Still() => Window.ItemAt(slot) == id;
        Action For(Action act) => () => { if (Still()) act(); };
        string Bag(string name) => Localize(InventoryController.OfferKey + name);

        menu.Title = NameOf(item);
        var offer = controller.MainOffer(item);
        if (!offer.None) menu.Add(offer.Label, For(() => PadPress(place, menu)), offer.Why);
        controller.Changes(item, changes);
        foreach (var change in changes)
        {
            string call = InventoryController.ChangeCall(change);
            menu.Add(controller.ChangeLabel(change), For(() => controller.WithItem(id, () => Window.Report?.Invoke(call, Array.Empty<object>()))));
        }
        if (controller.OffersQuickSlot(item)) QuickLine(menu, InventoryController.SlotName(slot), Still);
        if (controller.OffersLock(item)) menu.Add(Localize("$s_inventory_item_lock"), For(() => controller.WithItem(id, () => Window.Report?.Invoke("onClickItemLock", Array.Empty<object>()))));
        if (controller.OffersPreview(item)) menu.Add(Bag("preview"), For(() => controller.PreviewItem(item)));
        if (controller.LinkItem != null) menu.Add(Bag("link"), For(() => controller.LinkItem(item)));
        menu.Add(Bag("drop"), For(() => controller.DragOut(InventoryController.SlotName(slot), asked =>
            menu.Ask(Bag("drop") + ": " + NameOf(asked), Common("s_word_no", "no"), Bag("drop"), For(() => controller.DragOut(InventoryController.SlotName(slot)))))));
    }

    protected override bool PadCancel() => Window.CloseCandidates() || Window.EndSearch();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(HitOf(p), rows);
    protected override bool PadHasTabs => Window.Tabs.Count > 1;
    protected override bool PadTab(int by) => Window.StepTab(by);
    protected override string PadIcon(string slot) => Window.LookOf(SlotOf(slot)).Icon;
    protected override string PadItemSlot(in PadPart p) =>
        (BagPart)p.Kind == BagPart.Slot && Window.LookOf(p.Index) is { Empty: false, NoDrag: false } ? InventoryController.SlotName(p.Index) : null;
}
