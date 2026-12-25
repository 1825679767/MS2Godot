using Ms2.Formats.Options;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The options window used with the pad: the shoulder buttons change the bar's button, the triggers the page beside, the
/// directions move a slider. The defaults are asked for by the window itself.</summary>
public sealed partial class OptionWindowHost
{
    static OptionHit HitOf(in PadPart p) => new((OptionSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override object PadPage => Window.PadPage;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.PadFirst is var h ? ((int)h.Part, h.Index) : default;
    protected override void PadLight(in PadPart p) => Window.Light(p);

    protected override string PadWord(in PadPart p) => !Window.Enabled(HitOf(p)) ? null : (OptionSpot)p.Kind switch
    {
        OptionSpot.Close => PadOwn("close"),
        OptionSpot.Search or OptionSpot.Filter => PadOwn("type"),
        OptionSpot.Cell => PadOwn("change"),
        OptionSpot.Group or OptionSpot.Sheet or OptionSpot.Hits => PadOwn("choose"),
        OptionSpot.MenuRow => Window.MenuOwner != null || p.Index > 0 ? PadOwn("choose") : null,
        OptionSpot.Row => Window.Rows[p.Index].Kind switch
        {
            OptionKind.Slider => null,
            OptionKind.Input => PadOwn("type"),
            OptionKind.Drop or OptionKind.Radio => PadOwn("choose"),
            OptionKind.Check => PadOwn("change"),
            _ => base.PadWord(p),
        },
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu) => Window.PadClick(HitOf(p));

    protected override bool PadHasLines(in PadPart p) => Window.PadResets(HitOf(p));

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        if (!Window.PadResets(on)) return;
        var page = Window.Page;
        if (on.Part == OptionSpot.Row)
        {
            var c = Window.Rows[on.Index];
            menu.Title = Window.Form.Read(ResetRow);
            menu.Add(Common("s_word_no", "no"), null);
            menu.Add(Window.Form.Read(OptionWindow.DefaultsText), () => { if (Window.Page == page) Window.Form.Reset(c); });
        }
        else
        {
            var (row, slot) = (page.KeyRows[on.Index / 4], on.Index % 4);
            menu.Title = OptionForm.KeyOf(row, slot);
            menu.Add(Window.Form.Read(OptionWindow.UnbindText), () => { if (Window.Page == page) Window.Form.ClearKey(row, slot); });
        }
    }

    const string ResetRow = "$s_ms2godot_option_reset_row";

    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.PadCancel();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => !Window.MenuOpen;
    protected override bool PadHasCategories => !Window.MenuOpen;
    protected override bool PadTab(int by) => Window.StepGroup(by);
    protected override bool PadCategory(int by) => Window.StepSheet(by);
    protected override bool PadAdjusts(in PadPart p) => Window.PadSlider(HitOf(p)) != null;
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (Window.PadSlider(HitOf(p)) is not { } c) return false;
        Window.PadSlide(c, by);
        return true;     // at its end too: the focus does not leave a slider sideways
    }
}
