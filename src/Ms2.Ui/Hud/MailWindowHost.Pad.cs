using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The mailbox used with the pad. Each removal is asked: the original asks for all but an offer whose time is over.</summary>
public sealed partial class MailWindowHost
{
    static MailHit HitOf(in PadPart p) => new((MailSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.Rows.Count > 0
        ? ((int)MailSpot.Row, Math.Max(0, Window.IndexOf(Window.OpenId))) : ((int)MailSpot.Tab, Window.Tab);
    protected override long PadThing(in PadPart p) => (MailSpot)p.Kind switch
    {
        MailSpot.Row => Window.Rows[p.Index].Id,
        MailSpot.Act => Window.OpenId << 2 | (long)Window.Act,
        MailSpot.Remove or MailSpot.Link or MailSpot.Slot => Window.OpenId,
        _ => 0,
    };
    protected override int PadPlaceOf(int kind, long thing) => (MailSpot)kind == MailSpot.Row ? Window.IndexOf(thing) : -1;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => !Window.Enabled(HitOf(p)) ? null : (MailSpot)p.Kind switch
    {
        MailSpot.Close => PadOwn("close"),
        MailSpot.Row => PadOwn("choose"),
        MailSpot.MarkAll => PadOwn(Window.AllMarked ? "unmark" : "mark"),
        MailSpot.Slot or MailSpot.Paper => null,
        MailSpot.Act => Localize(MailWindowState.ActLabel(Window.Act)),
        MailSpot.Remove => Localize(MailWindowState.RemoveLabel),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        if (on.Part == MailSpot.Remove && Window.Letter is { Ad: true, AdExpired: true, Id: var id } && Window.RemoveEnabled)
        {
            string label = Localize(MailWindowState.RemoveLabel);
            menu.Ask($"{label}: {Window.Letter.Title}", Common("s_word_no", "no"), label, () => { if (Window.OpenId == id) Window.PadClick(on); });
        }
        else Window.PadClick(on);
    }

    protected override bool PadHasLines(in PadPart p) => (MailSpot)p.Kind == MailSpot.Row;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        var row = Window.Rows[p.Index];
        long id = row.Id;
        Action For(Action<int> act) => () => { if (Window.IndexOf(id) is >= 0 and var at) act(at); };
        menu.Title = row.Title;
        menu.Add(PadOwn("choose"), For(Window.PickRow));
        if (Window.CanMark(p.Index)) menu.Add(PadOwn(row.Checked ? "unmark" : "mark"), For(Window.PickMark));
        var (x, y) = Window.OnStage(p.MiddleX, p.MiddleY);
        PlayerLines(menu, () => Window.AskSender(id, x, y));
    }

    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => true;
    protected override bool PadTab(int by) { Window.PickTab((Window.Tab + by + MailWindowState.Tabs) % MailWindowState.Tabs); return true; }
}
