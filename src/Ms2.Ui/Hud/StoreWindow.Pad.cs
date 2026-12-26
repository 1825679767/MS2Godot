using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The places of the bank and storage windows for the pad's focus.</summary>
public sealed partial class StoreWindow
{
    /// <summary>The names under the search field, else the close button, the search, the slots and the buttons.</summary>
    internal void PadPlaces(PadParts into)
    {
        if (Candidates.Count > 0)
        {
            into.Begin(List.First > 0, List.First < List.Last);
            for (int i = 0; i < CandidateRows; i++) into.Add(StorePart.Candidate, List.First + i, CandidateX, CandidateY + i * CandidateHeight, CandidateBarX - CandidateX, CandidateHeight);
            return;
        }
        into.Begin();
        into.Add(StorePart.Close, 0, CloseX, CloseY, CloseWidth, CloseHeight);
        into.Begin();
        if (Bank)
        {
            into.Add(StorePart.Search, 0, SearchX, SearchY, GoX - SearchX, SearchHeight);
            into.Add(StorePart.SearchGo, 0, GoX, GoY, GoWidth, GoHeight);
        }
        into.Begin(Scroll.First > 0, Scroll.First < Scroll.Last);
        for (int i = 0; i < ShownSlots && SlotAt(i) is >= 0 and var slot; i++)
        {
            var (x, y) = SlotPlace(i);
            into.Add(StorePart.Slot, slot, x, y, SlotSize, SlotSize);
        }
        into.Begin();
        if (Bank) for (int i = 0; i < Buttons.Length; i++) into.Add(StorePart.Button, i, Buttons[i].X, ButtonY, IconSize, IconSize);
    }

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(StoreHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
        if (on.Part is not (StorePart.Search or StorePart.Candidate)) EndSearch();
    }

    internal bool EndSearch()
    {
        if (!SearchFocused) return false;
        SearchFocus?.Invoke(false);
        return true;
    }

    internal bool ScrollBy(StoreHit on, int rows)
    {
        var bar = on.Part == StorePart.Candidate ? List : Scroll;
        int first = bar.First;
        bar.MoveTo(first + rows);
        return first != bar.First;
    }

    internal bool CloseCandidates()
    {
        if (Candidates.Count == 0) return false;
        SetCandidateList(Array.Empty<string>());
        return true;
    }
}
