using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The friends window used with the pad: confirm on a player opens the list of what can be done with them. Turning a request down
/// and taking back the own one are asked, which the original does at once.</summary>
public sealed partial class CommunityWindowHost
{
    static CommunityHit HitOf(in PadPart p) => new((CommunityPart)p.Kind, p.Index);
    CommunityModel Model => Window.Model;

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Model.RowCount > 0
        ? ((int)CommunityPart.Row, Window.Scroll.First) : ((int)CommunityPart.Tab, Model.Tab);
    protected override long PadThing(in PadPart p) => (CommunityPart)p.Kind == CommunityPart.Row ? Number(Model.Rows[p.Index].Id) : 0;
    protected override int PadPlaceOf(int kind, long thing)
    {
        if ((CommunityPart)kind == CommunityPart.Row)
            for (int i = 0; i < Model.RowCount; i++) if (Number(Model.Rows[i].Id) == thing) return i;
        return -1;
    }
    static long Number(string id) => long.TryParse(id, out long number) ? number : id?.GetHashCode() ?? 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p));

    bool Typing(int row) => Model.Editing is { } id && Model.Rows[row].Id == id;

    protected override string PadWord(in PadPart p) => (CommunityPart)p.Kind switch
    {
        CommunityPart.Close => PadOwn("close"),
        CommunityPart.Add => Localize(Model.AddsBlocked ? "$s_buddy_addban" : "$s_buddy_addbuddy"),
        CommunityPart.Row => !Typing(p.Index) && !Model.Rows[p.Index].Vip && Model.Tab == CommunityModel.Requests && !Model.CanAnswer(p.Index) ? null
            : Typing(p.Index) ? base.PadWord(p) : PadOwn("choose"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        if ((CommunityPart)p.Kind != CommunityPart.Row) { Window.PadClick(HitOf(p)); return; }
        if (Typing(p.Index)) { Model.FinishMemo(); return; }
        if (Model.Rows[p.Index].Vip) { Model.OpenVip(); return; }
        PadLines(p, menu.Begin(""));
        menu.Show();
    }

    // the confirm button opens the same list, so its label says it alone
    protected override bool PadHasLines(in PadPart p) => false;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if ((CommunityPart)p.Kind != CommunityPart.Row || Typing(p.Index) || Model.Rows[p.Index] is { Vip: true }) return;
        var row = Model.Rows[p.Index];
        string id = row.Id;
        int tab = Model.Tab;
        void Do(Action<int> act) { if (Model.Tab == tab && Model.IndexOf(id) is >= 0 and var at) act(at); }
        void Ask(string label, Action<int> act) => menu.Add(label, () => menu.Ask($"{label}: {row.Name}", Common("s_word_no", "no"), label, () => Do(act)));
        menu.Title = row.Name;
        if (tab == CommunityModel.Requests)
        {
            if (!Model.CanAnswer(p.Index)) return;
            menu.Add(Localize("$s_buddy_admit"), () => Do(Model.Accept));
            Ask(Localize("$s_buddy_deny"), Model.Decline);
            return;
        }
        var (x, y) = Entity.LocalToGlobal(p.MiddleX, p.MiddleY);
        PlayerLines(menu, () => Model.Menu(Model.IndexOf(id), x, y));
        if (tab == CommunityModel.Friends && row.Waiting && Model.CanAnswer(p.Index)) Ask(Localize("$s_buddy_cancelbuddy"), Model.Cancel);
    }

    protected override bool PadCancel() => Model.DropMemo();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => true;
    protected override bool PadTab(int by) { Model.PickTab((Model.Tab + by + Model.TabCount) % Model.TabCount); return true; }
}
