using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The party search's places for the pad's focus. A listing is one place; while the list of sorts is open there is nothing
/// beside it.</summary>
public sealed partial class PartySearchWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(PartySpot part) { var (x, y, w, h) = Box(part); into.Add(part, 0, x, y, w, h); }
        into.Begin();
        if (SortOpen)
        {
            Part(PartySpot.Sort);
            into.Begin();
            var list = SortList;
            for (int i = 0; i < Sorts.Count; i++) into.Add(PartySpot.SortRow, i, list.X, list.Y + 1 + i * SortRowHeight, list.Width, SortRowHeight);
            return;
        }
        Part(PartySpot.Close);
        into.Begin();
        Part(PartySpot.Sort);
        // the button to search lies in the field's right end
        var search = Box(PartySpot.Search);
        into.Add(PartySpot.Search, 0, search.X, search.Y, Box(PartySpot.SearchGo).X - search.X, search.Height);
        Part(PartySpot.SearchGo);
        into.Begin();
        for (int i = 0; i < Rows.Count; i++) into.Add(PartySpot.Row, i, ListX, RowY(i), RowWidth, RowHeight);
        into.Begin();
        Part(PartySpot.Refresh);
        Part(PartySpot.PageBack);
        Part(PartySpot.PageOn);
        Part(PartySpot.Register);
    }

    internal int IndexOf(long id)
    {
        for (int i = 0; i < Rows.Count; i++) if (Rows[i].Id == id) return i;
        return -1;
    }

    static readonly object sorts = new(), list = new();
    bool sorted;
    /// <summary>The page for the focus: it goes into the list of sorts that opens, and back to its field.</summary>
    internal object PadPage { get { sorted |= SortOpen; return SortOpen ? sorts : list; } }
    internal PartyHit PadFirst => SortOpen ? new(PartySpot.SortRow, Sort) : sorted ? new(PartySpot.Sort) : Rows.Count > 0 ? new(PartySpot.Row) : new(PartySpot.Register);

    /// <summary>A part looks as under the mouse. What is typed is done with when the focus leaves its line.</summary>
    internal void Light(PartyHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (on.Part != PartySpot.Search) EndTyping();
        SetHover(on);
    }

    internal void PadClick(PartyHit on)
    {
        if (on.Part == PartySpot.Search)
        {
            if (Search is { Focused: true }) EndTyping(); else Search?.Focus(true);
        }
        else if (Enabled(on)) Click(on);
    }

    internal bool PadBack()
    {
        if (Search is { Focused: true }) { EndTyping(); return true; }
        return StepBack();
    }
}

/// <summary>The party search with the pad: a listing's list has what its buttons and its leader's menu have.</summary>
public sealed partial class PartySearchWindowHost
{
    static PartyHit HitOf(in PadPart p) => new((PartySpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override object PadPage => Window.PadPage;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)Window.PadFirst.Part, Window.PadFirst.Index);
    protected override long PadThing(in PadPart p) => (PartySpot)p.Kind == PartySpot.Row ? Window.Rows[p.Index].Id : 0;
    protected override int PadPlaceOf(int kind, long thing) => (PartySpot)kind == PartySpot.Row ? Window.IndexOf(thing) : -1;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => !Window.Enabled(HitOf(p)) ? null : (PartySpot)p.Kind switch
    {
        PartySpot.Close => PadOwn("close"),
        PartySpot.Row or PartySpot.Sort or PartySpot.SortRow => PadOwn("choose"),
        PartySpot.Search => Window.Search is { Focused: true } ? base.PadWord(p) : PadOwn("type"),
        PartySpot.Refresh => Localize("$s_partysearch_btn_refresh"),
        PartySpot.Register => Localize(Window.Listed ? "$s_partysearch_btn_modify_memebersearch" : "$s_partysearch_btn_register_membersearch"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((PartySpot)p.Kind != PartySpot.Row) { Window.PadClick(HitOf(p)); return; }
        PadLines(p, menu.Begin(""));
        menu.Show();
    }

    protected override bool PadHasLines(in PadPart p) => (PartySpot)p.Kind == PartySpot.Row;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        var row = Window.Rows[p.Index];
        long id = row.Id;
        menu.Title = row.Title;
        // the listing can be on another row by the time a line is chosen
        if (PartySearchState.CanJoin(row)) menu.Add(Localize("$s_partysearch_btn_join_party"), () => Window.PickJoin(Window.IndexOf(id)));
        var (x, y) = Window.OnStage(p.MiddleX, p.MiddleY);
        int before = menu.Lines.Count;
        PlayerLines(menu, () => Window.PickLeader(Window.IndexOf(id), x, y));
        // the leader's own menu has a whisper too
        if (!row.Mine && menu.Lines.Count == before) menu.Add(Localize("$s_partysearch_btn_whisper"), () => Window.PickWhisper(Window.IndexOf(id)));
    }

    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.PadBack();
    protected override bool PadHasTabs => Window.CanGoBack || Window.CanGoOn;
    protected override bool PadTab(int by)
    {
        if (!(by > 0 ? Window.CanGoOn : Window.CanGoBack)) return false;
        Window.PickPage(by > 0);
        return true;
    }
}
