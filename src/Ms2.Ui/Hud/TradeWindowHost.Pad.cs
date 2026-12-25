using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>A trade with the pad: items come in from the bag, by its confirm or carried over; confirm takes the own ones back. The
/// lock and the last yes are for the offer that is seen: when the partner changes it, the press of that moment does nothing.</summary>
public sealed partial class TradeWindowHost
{
    static TradeHit HitOf(in PadPart p) => new((TradeSpot)p.Kind, p.Index);
    bool TakesBack(int slot) => TradeState.IsMine(slot) && Window.Editable && Window.ItemIn(slot) != 0;

    string lockWord;   // the button's text without the picture of the lock in it

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)TradeSpot.Slot, TradeState.MySlots);
    protected override long PadThing(in PadPart p) => (TradeSpot)p.Kind switch
    {
        TradeSpot.Slot => Window.ItemIn(p.Index),
        TradeSpot.Lock or TradeSpot.Confirm => 1 + Window.PartnerOffer,
        _ => 0,
    };
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p));

    protected override string PadWord(in PadPart p) => (TradeSpot)p.Kind switch
    {
        TradeSpot.Close => PadOwn("close"),
        TradeSpot.Slot => TakesBack(p.Index) ? PadOwn("take") : null,
        TradeSpot.Meso when Window.Editable => Window.Meso is { Focused: true } ? base.PadWord(p) : PadOwn("type"),
        TradeSpot.Lock when Window.CanLock => lockWord ??= Ms2.Formats.World.ReservedWords.StripTags(Localize("$s_trade_lock")).Trim(),
        TradeSpot.Confirm when Window.CanConfirm => Localize("$s_trade_confirm"),
        TradeSpot.Cancel when Window.CanCancel => Localize("$s_trade_cancel"),
        _ => null,
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        switch ((TradeSpot)p.Kind)
        {
            case TradeSpot.Slot: if (TakesBack(p.Index)) Window.Remove(p.Index); break;
            case TradeSpot.Meso: if (!Window.EndTyping()) { Window.EndSteps(); Window.TypeMeso(); } break;
            case TradeSpot.Confirm when Window.CanConfirm && controller.ConfirmsUnasked:
                int offer = Window.PartnerOffer;
                string yes = Localize("$s_trade_confirm");
                menu.Ask(yes, Common("s_word_no", "no"), yes, () => { if (Window.PartnerOffer == offer) Window.PickConfirm(); });
                break;
            default: Window.PadClick(HitOf(p)); break;
        }
    }

    protected override bool PadHasLines(in PadPart p) => (TradeSpot)p.Kind == TradeSpot.Slot && Window.ItemIn(p.Index) != 0;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        int slot = p.Index;
        long id = Window.ItemIn(slot);
        menu.Title = Window.ItemName(slot);
        if (TakesBack(slot)) menu.Add(PadOwn("take"), () => { if (Window.ItemIn(slot) == id) Window.Remove(slot); });
        menu.Add(Localize(InventoryController.OfferKey + "link"), () => { if (Window.ItemIn(slot) == id) Window.Link(slot); });
    }

    protected override bool PadCancel() => Window.EndTyping();
    protected override bool PadAdjusts(in PadPart p) => (TradeSpot)p.Kind == TradeSpot.Meso && Window.Editable;
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (!PadAdjusts(p)) return false;
        Window.EndTyping();
        Window.StepMeso(by);
        return true;
    }

    protected override string PadItemSlot(in PadPart p) => (TradeSpot)p.Kind == TradeSpot.Slot && TakesBack(p.Index) ? TradeState.BindingOf(p.Index) : null;
    protected override string PadIcon(string slot) => Window.Look(TradeState.Numbered(slot.StartsWith(TradeDialogController.SlotName(true, 0)[..^1], StringComparison.Ordinal), slot[^1] - '0')).Icon;
}
