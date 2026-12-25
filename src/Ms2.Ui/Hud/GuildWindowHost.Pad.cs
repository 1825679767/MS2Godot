using System.Globalization;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>
/// The guild window with the pad: the triggers go through its tabs, the shoulders through the ones of a page. What the original asks
/// (to leave, to expel, to raise a skill) asks here too; what it sends with one click though it gives or refuses something (a donation,
/// a gift, a member's grade, the rights, a refusal, an event's start) is asked by the pad.
/// </summary>
public sealed partial class GuildWindowHost
{
    static GuildHit HitOf(in PadPart p) => new((GuildSpot)p.Kind, p.Index);
    string LabelOf(GuildHit h) => Window.PartOf(h) is { Label: { } label } p ? PadMenu.Plain(p.Plain ? label : Localize(label)) : "";

    protected override bool HasPadPlaces => true;
    protected override object PadPage => Window.PadPage;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.PadFirst is var h ? ((int)h.Part, h.Index) : default;
    protected override long PadThing(in PadPart p) => Window.PadThing(HitOf(p));
    protected override int PadPlaceOf(int kind, long thing) => Window.PadPlaceOf((GuildSpot)kind, thing);
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p)
    {
        var h = HitOf(p);
        if (!Window.Takes(h)) return null;
        switch (h.Part)
        {
            case GuildSpot.Close or GuildSpot.PopupClose: return PadOwn("close");
            case GuildSpot.Tab or GuildSpot.InnerTab or GuildSpot.GradeTab or GuildSpot.MenuRow or GuildSpot.Sort or GuildSpot.NewGrade or GuildSpot.Receiver: return PadOwn("choose");
            case GuildSpot.Slot: return Window.PadThing(h) != 0 ? PadOwn("choose") : null;
            case GuildSpot.Field: return (int)Window.Focus == h.Index ? base.PadWord(p) : PadOwn("type");
            case GuildSpot.Row: return RowWord(h.Index);
            // these only explain themselves, or a direction changes them
            case GuildSpot.Gauge or GuildSpot.ExpInfo or GuildSpot.GoldInfo or GuildSpot.VsInfo or GuildSpot.Counts or GuildSpot.GradeHelp or GuildSpot.Slider: return null;
            case GuildSpot.Gift when !Window.CanGift: return null;
            case GuildSpot.EditGrades when !Window.IsMaster: return null;
            case GuildSpot.Right or GuildSpot.Type or GuildSpot.Listed or GuildSpot.Inform or GuildSpot.Unfold or GuildSpot.TurnBack or GuildSpot.TurnOn or GuildSpot.Npc: return base.PadWord(p);
            default: return LabelOf(h) is { Length: > 0 } label ? label : base.PadWord(p);
        }
    }

    string RowWord(int row)
    {
        switch (Window.Page)
        {
            case GuildPage.Event: return Window.Events[row].State is 0 or 1 && Window.Free ? LabelOf(new(GuildSpot.Event, row)) : null;
            case GuildPage.Skill or GuildPage.MemberSkill: return Window.Skills(Window.Page).Rows[row] is { State: 0 } or { CanUpgrade: true } && Window.Free ? PadOwn("choose") : null;
            default: return PadOwn("choose");
        }
    }

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var h = HitOf(p);
        if (!Window.Takes(h)) return;
        switch (h.Part)
        {
            case GuildSpot.Row when Window.Page == GuildPage.Event:
                int id = Window.Events[h.Index].Id;
                if (Window.Events[h.Index].State == 0) Ask(menu, Window.Events[h.Index].Name, LabelOf(new(GuildSpot.Event, h.Index)), h, () => Window.PickEvent(id));
                else Window.PickEvent(id);
                break;
            case GuildSpot.Row when Window.Page != GuildPage.Manage:
                PadLines(p, menu.Begin(""));
                menu.Show();
                break;
            case GuildSpot.PopupOk when Question() is { } question:
                Ask(menu, question, LabelOf(h), h, Window.PickOk);
                break;
            default: Window.PadClick(h); break;
        }
    }

    /// <summary>What the small window on show is asked by the pad, null for one that needs no question or has the original's.</summary>
    string Question() => Window.Popup switch
    {
        GuildPopup.Donate => Localize("$s_guild_main_donate") + ": " + Window.DonateCount.ToString(CultureInfo.InvariantCulture),
        GuildPopup.Gift when Window.GiftTo is { } to => Localize("$s_guild_stroage_gift") + ": " + to.Name,
        GuildPopup.MemberGrade when Window.Chosen is { } m => m.Name + ": " + LabelOf(new(GuildSpot.NewGrade)),
        GuildPopup.Grades => Localize("$s_guild_manage_button_grade_auth"),
        _ => null,
    };

    /// <summary>A question that begins on no. A yes counts only while the place still stands for the same thing in the same small window.</summary>
    void Ask(PadMenu menu, string question, string yes, GuildHit on, Action act)
    {
        long thing = Window.PadThing(on);
        object page = Window.PadPage;
        menu.Ask(question, Common("s_word_no", "no"), yes, () => { if (Window.PadPage == page && Window.PadThing(on) == thing) act(); });
    }

    // where the confirm button opens the same list, its label says it alone
    protected override bool PadHasLines(in PadPart p) => (GuildSpot)p.Kind == GuildSpot.Row && Window.Page == GuildPage.Manage && Window.Free;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if ((GuildSpot)p.Kind != GuildSpot.Row) return;
        var h = HitOf(p);
        long thing = Window.PadThing(h);
        object page = Window.PadPage;
        // the row can lie elsewhere by the time a line is chosen, or be another one's
        void Line(string label, Action<int> act) => menu.Add(label, () => { if (Window.PadPage == page && Window.PadPlaceOf(GuildSpot.Row, thing) is >= 0 and var at) act(at); });
        void Asked(string label, string who, Action<int> act) => Line(label, at => Ask(menu, label + ": " + who, label, new(GuildSpot.Row, at), () => act(at)));
        var (x, y) = Window.OnStage(p.MiddleX, p.MiddleY);
        int row = h.Index;
        switch (Window.Page)
        {
            case GuildPage.Join:
                var guild = Window.JoinRows[row];
                menu.Title = guild.Guild;
                string join = LabelOf(new(GuildSpot.Join, row));
                if (Window.Free)
                {
                    if (guild.Asked) Asked(join, guild.Guild, Window.PickJoin); else Line(join, Window.PickJoin);
                }
                PlayerLines(menu, () => Window.PickMasterMenu(row, x, y));
                break;
            case GuildPage.Accept:
                var asks = Window.Requests[row];
                menu.Title = asks.Name;
                if (Window.Free)
                {
                    Line(Localize("$s_guild_search_accept_request_join"), at => Window.PickAnswer(at, true));
                    Asked(Localize("$s_guild_search_reject_request_join"), asks.Name, at => Window.PickAnswer(at, false));
                }
                PlayerLines(menu, () => Window.PickRequestMenu(row, x, y));
                break;
            case GuildPage.Member:
                var member = Window.Members[row];
                menu.Title = member.Name;
                if (member.Me && Window.Free) Line(Localize("$s_ms2godot_guild_memo"), _ => Window.PickMemo());
                PlayerLines(menu, () => Window.PickMemberMenu(member.Name, x, y));
                break;
            case GuildPage.Manage when Window.Free:
                string name = Window.Managed[row].Name;
                menu.Title = name;
                foreach (var spot in new[] { GuildSpot.ChangeMaster, GuildSpot.MemberGrade, GuildSpot.Expel })
                    Line(LabelOf(new(spot)), at => { Window.PickMember(name); if (Window.Chosen?.Name == name) Window.PadClick(new(spot)); });
                break;
            case GuildPage.Skill or GuildPage.MemberSkill when Window.Free:
                var skill = Window.Skills(Window.Page).Rows[row];
                menu.Title = skill.Name;
                if (skill.State == 0) Line(Localize("$s_guild_skill_use_button"), _ => Window.PickSkill(skill.Id, false));
                if (skill.CanUpgrade) Line(Localize("$s_guild_house_npc_upgrade"), _ => Window.PickSkill(skill.Id, true));
                break;
        }
    }

    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadCancel() => Window.PadBack();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);

    static int Round(int at, int by, int count) => ((at + by) % count + count) % count;

    protected override bool PadHasTabs => Window.Popup == GuildPopup.Grades ? Window.Edited.Count > 1 : Window.Popup == GuildPopup.None && GuildWindowState.InnerTabs(Window.Page).Count > 1;
    protected override bool PadTab(int by)
    {
        if (!PadHasTabs) return false;
        if (Window.Popup == GuildPopup.Grades) Window.PadClick(new(GuildSpot.GradeTab, Round(Window.EditGrade, by, Window.Edited.Count)));
        else Window.PadClick(new(GuildSpot.InnerTab, Round(Window.Inner, by, GuildWindowState.InnerTabs(Window.Page).Count)));
        return true;
    }

    protected override bool PadHasCategories => Window.Popup == GuildPopup.None && Window.Tabs.Count > 1;
    protected override bool PadCategory(int by)
    {
        if (!PadHasCategories) return false;
        Window.CloseMenu();
        Window.PadClick(new(GuildSpot.Tab, Round(Window.Category, by, Window.Tabs.Count)));
        return true;
    }

    protected override bool PadAdjusts(in PadPart p) => (GuildSpot)p.Kind == GuildSpot.Slider ? Window.DonateMax > 1 : (GuildSpot)p.Kind == GuildSpot.Field && p.Index == (int)GuildField.Count;
    protected override bool PadAdjust(in PadPart p, int by)
    {
        if (!PadAdjusts(p)) return false;
        if ((GuildSpot)p.Kind == GuildSpot.Slider) Window.PickDonateCount(Window.DonateCount + by);
        else { Window.TypeGiftCount(Window.GiftCount + by); Window.FieldsDue(); }
        return true;
    }
}
