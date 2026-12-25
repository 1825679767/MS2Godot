using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The message boxes used with the pad.</summary>
public sealed partial class MessageBoxWindowHost
{
    static BoxHit HitOf(in PadPart p) => new((BoxSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => Window.Box is { Open: true } && !boxes.HeldByConnection;
    // a box beside the game (an invitation) leaves the pad to the field until the player goes to it
    protected override bool PadTakesAll => Window.Box is { Modal: true };
    protected override bool PadEntersByItself => PadTakesAll;
    protected override object PadPage => Window.Box;
    protected override (int Kind, int Index) PadFirst => ((int)Window.PadFirst.Part, Window.PadFirst.Index);
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);
    protected override string PadWord(in PadPart p) => (BoxSpot)p.Kind switch
    {
        BoxSpot.Slot or BoxSpot.Needed => null,
        BoxSpot.Input => Window.Box.Counts ? null : PadOwn("type"),
        BoxSpot.Button => Window.Enabled(HitOf(p)) ? Window.Box.Labels[p.Index] : null,
        _ => Window.Enabled(HitOf(p)) ? base.PadWord(p) : null,
    };
    // the time after a box took over in which its Enter is not taken either
    protected override void PadPress(in PadPart p, PadMenu menu) { if (!boxes.InputGuarded) Window.PadClick(HitOf(p)); }
    protected override bool PadHasLines(in PadPart p) => false;
    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.PadCloseList();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadAdjusts(in PadPart p) => (BoxSpot)p.Kind == BoxSpot.Input && Window.Box is { } box && box.IsNumber(p.Index);
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (!PadAdjusts(p)) return false;
        Window.Box.StepBy(p.Index, by);
        return true;
    }
}
