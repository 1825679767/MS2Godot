using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The character window used with the pad: confirm on a slot takes its item off, as the right mouse button does.</summary>
public sealed partial class CharacterWindowHost
{
    static CharacterHit HitOf(in PadPart p) => new((CharacterSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.TitlesOpen ? ((int)CharacterSpot.TitleRow, Math.Max(Window.SelectedTitle, Window.FirstTitle)) : ((int)CharacterSpot.Slot, 0);
    protected override long PadThing(in PadPart p) => (CharacterSpot)p.Kind == CharacterSpot.Slot ? ItemIn(Window.Binding(p.Index)) : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (CharacterSpot)p.Kind switch
    {
        // another player's things cannot be taken off
        CharacterSpot.Slot => !controller.PcInfoDialog && ItemIn(Window.Binding(p.Index)) != 0 ? Localize("$s_ms2godot_bag_take_off") : null,
        CharacterSpot.StatPlus => Window.Point(p.Index).CanAdd ? "+1" : null,
        CharacterSpot.Close => PadOwn("close"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        switch ((CharacterSpot)p.Kind)
        {
            case CharacterSpot.Tab: Window.PickTab(p.Index); break;
            case CharacterSpot.Slot: Window.TakeOff(p.Index); break;
            case CharacterSpot.StatPlus: Window.AddPoint(p.Index); break;
            case CharacterSpot.TitleRow: Window.PickTitle(p.Index); break;
            // the reset of the points has the original's own question
            case var button: Window.Press(button); break;
        }
    }

    protected override bool PadHasLines(in PadPart p) => (CharacterSpot)p.Kind == CharacterSpot.Slot && Window.LookOf(p.Index)?.Config == true;
    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        int slot = p.Index;
        long id = ItemIn(Window.Binding(slot));
        bool Still() => slot < Window.SlotCount && ItemIn(Window.Binding(slot)) == id;
        menu.Add(Common("s_option_category_menu", "more"), () => { if (Still()) Window.Configure(slot); });
        if (PadWord(p) is { } off) menu.Add(off, () => { if (Still()) Window.TakeOff(slot); });
    }

    protected override string PadItemSlot(in PadPart p) =>
        !controller.PcInfoDialog && (CharacterSpot)p.Kind == CharacterSpot.Slot && ItemIn(Window.Binding(p.Index)) != 0 ? Window.Binding(p.Index) : null;
    protected override string PadIcon(string slot) => Window.SlotOf(slot) is >= 0 and var i ? Window.LookOf(i).Item.Icon : null;
    protected override bool PadCancel() => Window.PadCloseTitles();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => Window.Tabs.Count > 1;
    protected override bool PadTab(int by) => Window.StepTab(by);
}
