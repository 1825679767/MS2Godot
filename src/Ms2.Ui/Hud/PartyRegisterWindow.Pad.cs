using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The register window's places for the pad's focus.</summary>
public sealed partial class PartyRegisterWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(RegisterSpot part) { var (x, y, w, h) = Box(part); into.Add(part, 0, x, y, part == RegisterSpot.Check ? CheckWidth : w, h); }
        into.Begin();
        if (ListOpen)
        {
            Part(RegisterSpot.Counts);
            into.Begin();
            var list = CountList;
            for (int i = 0; i < Counts.Count; i++) into.Add(RegisterSpot.CountRow, i, list.X, list.Y + 1 + i * RowHeight, list.Width, RowHeight);
            return;
        }
        Part(RegisterSpot.Close);
        into.Begin();
        Part(RegisterSpot.Title);
        Part(RegisterSpot.Counts);
        // the field reaches a little over the check box
        Part(RegisterSpot.Check);
        into.Begin();
        Part(RegisterSpot.Do);
    }

    static readonly object counts = new(), form = new();
    bool counted;
    internal object PadPage { get { counted |= ListOpen; return ListOpen ? counts : form; } }
    internal RegisterHit PadFirst => ListOpen ? new(RegisterSpot.CountRow, Math.Max(0, Chosen)) : counted ? new(RegisterSpot.Counts) : new(Listed ? RegisterSpot.Do : RegisterSpot.Title);

    internal void Light(RegisterHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (on.Part != RegisterSpot.Title) EndTyping();
        SetHover(on);
    }

    internal void PadClick(RegisterHit on)
    {
        if (!Enabled(on)) return;
        if (on.Part != RegisterSpot.Title) Click(on);
        else if (Input is { Focused: true }) EndTyping();
        else Input?.Focus(true);
    }

    internal bool PadBack()
    {
        if (Input is { Focused: true }) { EndTyping(); return true; }
        return StepBack();
    }
}

/// <summary>The window a listing is made in, with the pad.</summary>
public sealed partial class PartyRegisterWindowHost
{
    static RegisterHit HitOf(in PadPart p) => new((RegisterSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override object PadPage => Window.PadPage;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)Window.PadFirst.Part, Window.PadFirst.Index);
    // the one button makes the listing or removes it
    protected override long PadThing(in PadPart p) => (RegisterSpot)p.Kind == RegisterSpot.Do ? Window.Listed ? 2 : 1 : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => !Window.Enabled(HitOf(p)) ? null : (RegisterSpot)p.Kind switch
    {
        RegisterSpot.Close => PadOwn("close"),
        RegisterSpot.Title => Window.Input is { Focused: true } ? base.PadWord(p) : PadOwn("type"),
        RegisterSpot.Counts or RegisterSpot.CountRow => PadOwn("choose"),
        RegisterSpot.Do => Localize(Window.Listed ? "$s_partysearchregister_btn_remove" : "$s_partysearchregister_btn_memeber_search"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu) => Window.PadClick(HitOf(p));
    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.PadBack();
    protected override bool PadAdjusts(in PadPart p) => (RegisterSpot)p.Kind == RegisterSpot.Counts && !Window.Listed;
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (!PadAdjusts(p)) return false;
        Window.PickCount(Math.Clamp(Window.Chosen + by, 0, Math.Max(0, Window.Counts.Count - 1)));
        return true;
    }
}
