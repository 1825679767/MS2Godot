using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The guild window's places for the pad's focus: the parts it lays out for the mouse. A row with buttons is one place, whose
/// confirm does or lists what they do; behind a small window and beside an open list there is nothing.</summary>
public sealed partial class GuildWindow
{
    /// <summary>The parts of a row, which its own place stands for.</summary>
    static bool OfRow(GuildSpot s) => s is GuildSpot.Join or GuildSpot.Accept or GuildSpot.Reject or GuildSpot.Memo or GuildSpot.UseSkill or GuildSpot.UpgradeSkill or GuildSpot.Event;

    static bool PadTakes(GuildSpot s) => !OfRow(s) && s is not (GuildSpot.None or GuildSpot.Body or GuildSpot.DragBar or GuildSpot.HousePicture or GuildSpot.Popup or GuildSpot.PopupBar
        or >= GuildSpot.ScrollUp and <= GuildSpot.ScrollTrack or >= GuildSpot.PopupUp and <= GuildSpot.PopupTrack or >= GuildSpot.MenuUp and <= GuildSpot.MenuTrack);

    /// <summary>Under the page, in one line of its own.</summary>
    static bool AtFoot(GuildSpot s) => s is GuildSpot.EnterHouse or GuildSpot.Donate or GuildSpot.Invite or GuildSpot.Mail or GuildSpot.Attend;

    internal void PadPlaces(PadParts into)
    {
        Lay();
        if (Menu != GuildMenu.None)
        {
            into.Begin(MenuBar.First > 0, MenuBar.First < MenuBar.Last);
            Area(into, GuildArea.Menu, false);
            return;
        }
        into.Begin();
        if (Popup != GuildPopup.None) { Area(into, GuildArea.Popup, false); return; }
        Area(into, GuildArea.Frame, false);
        into.Begin();
        Area(into, GuildArea.Page, false);
        into.Begin(List.First > 0, List.First < List.Last);
        Area(into, GuildArea.List, false);
        into.Begin();
        Area(into, GuildArea.Frame, true);
    }

    void Area(PadParts into, GuildArea area, bool foot)
    {
        var l = rowsLaid;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.Area != area || !PadTakes(p.Hit.Part) || AtFoot(p.Hit.Part) != foot) continue;
            // a part that is cut at the list's edge counts while its middle is seen
            if (area == GuildArea.List && (p.Y + p.Height / 2 < l.Y || p.Y + p.Height / 2 >= l.Y + l.ViewHeight)) continue;
            into.Add(p.Hit.Part, p.Hit.Index, p.X, p.Y, p.Width, p.Height);
        }
    }

    // one object for each page with its tab, small window and open list: another one is another page for the focus
    readonly Dictionary<int, object> pages = new();
    int pageNow = -1;
    GuildHit cameFrom;
    GuildPopup popupBefore;
    GuildMenu menuBefore;
    internal object PadPage
    {
        get
        {
            int page = (int)Page * 1000 + Inner * 100 + (int)Popup * 10 + (int)Menu;
            if (page != pageNow)
            {
                // back from a list to its box, and from a small window to the button that opened it
                bool same = pageNow / 100 == page / 100;
                cameFrom = !same ? GuildHit.None
                    : menuBefore != GuildMenu.None && Menu == GuildMenu.None && popupBefore == Popup
                        ? new(menuBefore switch { GuildMenu.Sort => GuildSpot.Sort, GuildMenu.Grade => GuildSpot.NewGrade, _ => GuildSpot.Receiver })
                    : popupBefore != GuildPopup.None && Popup == GuildPopup.None ? new(OpenerOf(popupBefore)) : GuildHit.None;
                (pageNow, popupBefore, menuBefore) = (page, Popup, Menu);
            }
            if (!pages.TryGetValue(page, out var o)) pages[page] = o = new object();
            return o;
        }
    }

    static GuildSpot OpenerOf(GuildPopup popup) => popup switch
    {
        GuildPopup.Grades => GuildSpot.EditGrades, GuildPopup.MemberGrade => GuildSpot.MemberGrade, GuildPopup.Donate => GuildSpot.Donate,
        GuildPopup.Propensity => GuildSpot.Propensity, GuildPopup.Mail => GuildSpot.Mail, GuildPopup.Gift => GuildSpot.Gift, _ => GuildSpot.None,
    };

    internal GuildHit PadFirst
    {
        get
        {
            if (Menu != GuildMenu.None) return new(GuildSpot.MenuRow, MenuChosen >= MenuBar.First && MenuChosen < MenuBar.First + MenuShown ? MenuChosen : MenuBar.First);
            if (cameFrom.Part != GuildSpot.None && PartOf(cameFrom) != null) return cameFrom;
            switch (Popup)
            {
                case GuildPopup.Grades: return new(GuildSpot.GradeTab, EditGrade);
                case GuildPopup.MemberGrade: return new(GuildSpot.NewGrade);
                case GuildPopup.Donate: return new(GuildSpot.Slider);
                case GuildPopup.Propensity: return new(PropensityEditable ? GuildSpot.Type : GuildSpot.PopupCancel);
                case GuildPopup.Mail: return new(GuildSpot.Field, (int)GuildField.MailTitle);
                case GuildPopup.Gift: return new(GuildSpot.Receiver);
            }
            var page = Page switch
            {
                GuildPage.Create => new(GuildSpot.Create),
                GuildPage.Info => new(GuildSpot.Rank),
                GuildPage.Championship => new(GuildSpot.Inform),
                GuildPage.Raid when Inner == 0 => new(GuildSpot.Dungeon),
                GuildPage.House when Inner == 0 => new(GuildSpot.UpgradeHouse),
                GuildPage.House => new(GuildSpot.Npc, List.First),
                GuildPage.Storage => new(GuildSpot.Slot, List.First * SlotColumns),
                GuildPage.History => new(GuildSpot.PvpRank),
                _ => new GuildHit(GuildSpot.Row, List.First),
            };
            return PartOf(page) != null ? page : InnerTabs(Page).Count > 0 ? new(GuildSpot.InnerTab, Inner) : new(GuildSpot.Tab, Category);
        }
    }

    static long Number(string text) => text == null ? 0 : text.GetHashCode() | 1L << 32;
    static long Number(int number) => (uint)number | 1L << 32;

    /// <summary>What a part stands for as a number, as <see cref="KeyOf"/> does for a press, 0 for one that is always the same. A row
    /// stands for its buttons too: another state of it is another thing.</summary>
    internal long PadThing(GuildHit h)
    {
        int i = h.Index;
        switch (h.Part)
        {
            case GuildSpot.Row:
                switch (Page)
                {
                    case GuildPage.Join: return (uint)i < (uint)JoinRows.Count ? Number(HashCode.Combine(JoinRows[i].GuildId, JoinRows[i].State)) : 0;
                    case GuildPage.Skill or GuildPage.MemberSkill:
                        var skills = Skills(Page).Rows;
                        return (uint)i < (uint)skills.Count ? Number(HashCode.Combine(skills[i].Id, skills[i].State, skills[i].CanUpgrade)) : 0;
                    case GuildPage.Event: return (uint)i < (uint)Events.Count ? Number(HashCode.Combine(Events[i].Id, Events[i].State)) : 0;
                    default: return Number(RowKey(i));
                }
            case GuildSpot.Npc: return (uint)i < (uint)Npcs.Count ? Number(HashCode.Combine(Npcs[i].Type, Npcs[i].Cost)) : 0;
            case GuildSpot.Slot: return (uint)i < (uint)StorageSlots().Count && StorageItem(StorageSlots()[i]) is { } item ? Number(HashCode.Combine(item.Id, item.Rank)) : 0;
            case GuildSpot.Tab: return (uint)i < (uint)Tabs.Count ? Number(Tabs[i].Name) : 0;
            case GuildSpot.ChangeMaster or GuildSpot.MemberGrade or GuildSpot.Expel: return Number(Chosen?.Name);
            case GuildSpot.Leave: return IsMaster ? 2 : 1;
            case GuildSpot.Pvp: return PvpState + 2;
            case GuildSpot.VsGame: return VsGameRegistered ? 2 : 1;
            case GuildSpot.MenuRow: return Menu == GuildMenu.Receiver && (uint)i < (uint)Receivers.Count ? Number(Receivers[i].Name) : 0;
            case GuildSpot.PopupOk: return Popup switch
            {
                GuildPopup.Donate => Number(HashCode.Combine(DonateCount, DonateMax)),
                GuildPopup.MemberGrade => Number(HashCode.Combine(Chosen?.Name, NewGrade)),
                GuildPopup.Gift => Number(HashCode.Combine(GiftTo?.Name, GiftCount, Slot)),
                _ => 0,
            };
            default: return 0;
        }
    }

    /// <summary>The row that shows such a thing now, -1 for none.</summary>
    internal int PadPlaceOf(GuildSpot part, long thing)
    {
        if (part is not (GuildSpot.Row or GuildSpot.Slot or GuildSpot.MenuRow)) return -1;
        int count = part == GuildSpot.Row ? ListNow.Count : part == GuildSpot.Slot ? StorageSlots().Count : MenuCount;
        for (int i = 0; i < count; i++) if (PadThing(new(part, i)) == thing) return i;
        return -1;
    }

    /// <summary>A part looks as under the mouse. A row is hit at its left end, where none of its buttons lies. What is typed is done with
    /// when the focus leaves its field.</summary>
    internal void Light(GuildHit on, double x, double y)
    {
        if (Focus != GuildField.None && on != new GuildHit(GuildSpot.Field, (int)Focus)) FieldPicked(GuildField.None);
        if (on.Part == GuildSpot.Row) x = ListNow.X + 2;
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal void PadClick(GuildHit on)
    {
        if (!Takes(on)) return;
        if (on.Part == GuildSpot.Field) FieldPicked((int)Focus == on.Index ? GuildField.None : (GuildField)on.Index);
        else Click(on);
    }

    internal bool PadBack()
    {
        if (Focus != GuildField.None) { FieldPicked(GuildField.None); return true; }
        return StepBack();
    }

    /// <summary>The open list, the letter, or the page's list.</summary>
    internal bool ScrollBy(int rows)
    {
        Lay();
        var s = Menu != GuildMenu.None ? MenuBar : Popup == GuildPopup.Mail ? Letter : Popup == GuildPopup.None ? List : null;
        if (s is not { Last: > 0 }) return false;
        int first = s.First;
        s.MoveTo(first + rows * (s == List && ListNow.Text ? TextStep : 1));
        return s.First != first;
    }
}
