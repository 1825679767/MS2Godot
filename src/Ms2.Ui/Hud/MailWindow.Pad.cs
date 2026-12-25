using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The mailbox's places for the pad's focus. A letter is one place of the list: its mark and its sender's menu are lines of the
/// place's list. The open letter's text is a place itself while no link of it shows: it can be scrolled, and the way from the rows to
/// the letter's buttons goes over it.</summary>
public sealed partial class MailWindow
{
    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        PadBox(into, MailSpot.Close);
        into.Begin();
        for (int i = 0; i < Tabs; i++) into.Add(MailSpot.Tab, i, TabX + i * TabWidth, TabY, TabWidth, TabHeight);
        into.Begin();
        PadBox(into, MailSpot.MarkAll);
        into.Begin();
        for (int i = 0; i < Rows.Count; i++) into.Add(MailSpot.Row, i, ListX, ListY + i * RowHeight, RowWidth, RowHeight);
        into.Begin();
        PadBox(into, MailSpot.PageBack);
        PadBox(into, MailSpot.PageOn);
        into.Begin();
        PadBox(into, MailSpot.ReadMarked);
        PadBox(into, MailSpot.TakeMarked);
        PadBox(into, MailSpot.DeleteMarked);
        PadBox(into, MailSpot.Write);
        if (Letter == null) return;
        Place();
        if (SlotTop > 0)
        {
            into.Begin();
            for (int i = 0; i < Math.Min(SlotCount, Letter.Slots); i++)
            {
                var (x, y) = SlotPlace(i);
                into.Add(MailSpot.Slot, i, x, y, SlotSize, SlotSize);
            }
        }
        var (textY, height) = TextPlace;
        if (height > 0)
        {
            into.Begin(Text.First > 0, Text.First < Text.Last);
            FindLinks();
            int before = into.Count;
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                double y = PageY + textY + l.Top - Text.First, middle = y + (l.Bottom - l.Top) / 2;
                if (middle > PageY + textY && middle < PageY + textY + height) into.Add(MailSpot.Link, i, PageX + TextX + l.Left, y, l.Right - l.Left, l.Bottom - l.Top);
            }
            if (into.Count == before) into.Add(MailSpot.Paper, 0, PageX + TextX, PageY + textY, TextWidth, height);
        }
        into.Begin();
        if (OfferLabel == null) { var (x, y, w, h) = ActBox; into.Add(MailSpot.Act, 0, x, y, w, h); }
        var (removeX, removeY, removeWidth, removeHeight) = RemoveBox;
        into.Add(MailSpot.Remove, 0, removeX, removeY, removeWidth, removeHeight);
    }

    static void PadBox(PadParts into, MailSpot part)
    {
        var (x, y, w, h) = Box(part);
        into.Add(part, 0, x, y, w, h);
    }

    readonly PadLinks links = new();

    void FindLinks()
    {
        if (links.Known) return;
        links.Clear();
        if (LinkAt == null) return;
        links.Find((_, x, y) => LinkAt(x, y), 0, 0, 0, TextWidth, TextHeight(Letter.Content));
        // a text not drawn yet has no links yet
        links.Known = !Dirty;
    }

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(MailHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on.Part == MailSpot.Link ? new(MailSpot.Link) : on);
    }

    /// <summary>What letting go of the mouse on a part does.</summary>
    internal void PadClick(MailHit on) => Click(on, on.Part == MailSpot.Link ? links.AddressOf(on.Index) : null);

    /// <summary>The letter's text, wherever the focus is: the list has no more than its page.</summary>
    internal bool ScrollBy(int rows)
    {
        if (Letter == null) return false;
        int first = Text.First;
        Text.MoveTo(first + rows * TextStep);
        return Text.First != first;
    }
}
