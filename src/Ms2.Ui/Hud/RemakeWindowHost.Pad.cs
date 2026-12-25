using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>Changing attributes with the pad. The change spends the materials and the set that is not kept is lost: where the original
/// asks nothing first, the pad does.</summary>
public sealed partial class RemakeWindowHost
{
    static RemakeHit HitOf(in PadPart p) => new((RemakePart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)RemakePart.Item, Window.ItemScroll.First * RemakeWindow.Columns);
    protected override long PadThing(in PadPart p) => (RemakePart)p.Kind switch
    {
        RemakePart.Item => EnchantWindowState.UidOf(Window.BindingOf(HitOf(p))),
        RemakePart.Change => Window.PadWork,
        RemakePart.Lock or RemakePart.Set => Window.Uid,
        _ => 0,
    };
    protected override int PadPlaceOf(int kind, long thing) => (RemakePart)kind == RemakePart.Item ? Window.IndexOf(thing) : -1;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (RemakePart)p.Kind switch
    {
        RemakePart.Item when Window.CanChoose => PadOwn("choose"),
        RemakePart.Lock when Window.HasLocks => base.PadWord(p),
        RemakePart.Set when Window.Selected != p.Index => PadOwn("choose"),
        RemakePart.Change when Window.ButtonOn && Window.Uid != 0 => Localize(Window.ButtonKey),
        _ => null,
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        string question = on.Part != RemakePart.Change ? null : Window.Phase switch
        {
            RemakePhase.Chosen when Window.Locked < 0 && controller.SendsUnasked(Window.Uid) => PadMenu.Plain(Window.Shown.ItemName),
            RemakePhase.Choice => Window.SetName(Window.Selected),
            _ => null,
        };
        if (question == null) { Window.PadClick(on); return; }
        long work = Window.PadWork;
        menu.Ask(question, Common("s_word_no", "no"), Localize(Window.ButtonKey), () => { if (Window.PadWork == work) Window.Press(); });
    }

    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadScroll(in PadPart p, int rows) => (RemakePart)p.Kind == RemakePart.Item && Window.ScrollBy(rows);
}
