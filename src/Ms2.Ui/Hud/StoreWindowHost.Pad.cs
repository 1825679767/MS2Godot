using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The bank and the storages used with the pad: confirm takes the item out, as the right mouse button does. The bag beside
/// them puts items in with its own confirm; a carried item goes from one to the other.</summary>
public sealed partial class StoreWindowHost
{
    static StoreHit HitOf(in PadPart p) => new((StorePart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.Candidates.Count > 0
        ? ((int)StorePart.Candidate, Window.List.First) : ((int)StorePart.Slot, Window.Scroll.First * StoreWindow.Columns);
    protected override long PadThing(in PadPart p) => (StorePart)p.Kind == StorePart.Slot ? Window.ItemAt(p.Index) : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (StorePart)p.Kind switch
    {
        StorePart.Slot => Window.ItemAt(p.Index) != 0 ? PadOwn("take") : null,
        StorePart.Search => PadOwn("type"),
        StorePart.Close => PadOwn("close"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((StorePart)p.Kind == StorePart.Slot) Window.Use(p.Index); else Window.Click(HitOf(p));
    }

    protected override bool PadHasLines(in PadPart p) => false;
    protected override string PadIcon(string slot) => DragLook(slot)?.Icon;
    protected override string PadItemSlot(in PadPart p) =>
        (StorePart)p.Kind == StorePart.Slot && DragLook(controller.SlotOf(p.Index)) is { Empty: false, NoDrag: false } ? controller.SlotOf(p.Index) : null;
    BagSlotLook DragLook(string slot) => Window.LookOf(int.Parse(slot.AsSpan(slot.LastIndexOf('.') + 1)));

    protected override bool PadCancel() => Window.CloseCandidates() || Window.EndSearch();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(HitOf(p), rows);
}
