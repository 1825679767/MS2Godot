using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>Enchanting with the pad. The button spends what the panel shows: where the original asks nothing first, the pad does.</summary>
public sealed partial class EnchantWindowHost
{
    static EnchantHit HitOf(in PadPart p) => new((EnchantPart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)EnchantPart.Item, Window.ItemScroll.First * EnchantWindow.Columns);
    protected override long PadThing(in PadPart p) => (EnchantPart)p.Kind switch
    {
        EnchantPart.Item or EnchantPart.Catalyst => EnchantWindowState.UidOf(Window.BindingOf(HitOf(p))),
        EnchantPart.Enchant => Window.PadWork,
        _ => 0,
    };
    protected override int PadPlaceOf(int kind, long thing) => Window.IndexOf((EnchantPart)kind, thing);
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (EnchantPart)p.Kind switch
    {
        EnchantPart.Item when Window.CanChoose => PadOwn("choose"),
        EnchantPart.Catalyst when Window.CanPut =>
            Window.IsPut(EnchantWindowState.UidOf(Window.BindingOf(HitOf(p)))) ? PadOwn("take") : Localize(InventoryController.OfferKey + "add"),
        EnchantPart.Enchant when Window.ButtonOn && Window.Shown != null => Localize(Window.ButtonKey),
        EnchantPart.StackUp when Window.StackUpOn => base.PadWord(p),
        EnchantPart.StackDown when Window.StackDownOn => base.PadWord(p),
        _ => null,
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        if (on.Part != EnchantPart.Enchant || Window.Phase != EnchantPhase.Chosen || controller.Book?.SendsUnasked != true) { Window.Click(on); return; }
        long work = Window.PadWork;
        menu.Ask(PadMenu.Plain(Window.Shown.ItemName), Common("s_word_no", "no"), Localize(Window.ButtonKey), () => { if (Window.PadWork == work) Window.Press(); });
    }

    // the slots are clicked, not moved
    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadScroll(in PadPart p, int rows) =>
        (EnchantPart)p.Kind is EnchantPart.Item or EnchantPart.Catalyst && Window.ScrollBy((EnchantPart)p.Kind == EnchantPart.Catalyst, rows);
}
