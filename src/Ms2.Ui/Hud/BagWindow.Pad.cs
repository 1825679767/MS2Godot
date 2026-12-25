using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The bag's places for the pad's focus, and what the pad does on them: what the mouse does there.</summary>
public sealed partial class BagWindow
{
    /// <summary>The names under the search field, else the search, the tabs, the slots, the buttons and the close button.</summary>
    internal void PadPlaces(PadParts into)
    {
        if (candidates.Length > 0)
        {
            into.Begin(FirstCandidate > 0, FirstCandidate < LastCandidate);
            for (int i = 0; i < CandidateRows; i++)
                into.Add(BagPart.Candidate, FirstCandidate + i, CandidateX, CandidateY + i * CandidateHeight, CandidateBarX - CandidateX, CandidateHeight);
            return;
        }
        into.Begin();
        into.Add(BagPart.Close, 0, CloseX, CloseY, CloseWidth, CloseHeight);
        into.Begin();
        into.Add(BagPart.Search, 0, SearchX, SearchY, GoX - SearchX, SearchHeight);
        into.Add(BagPart.SearchGo, 0, GoX, GoY, GoWidth, GoHeight);
        into.Begin();
        for (int i = 0; i < tabs.Length; i++) into.Add(BagPart.Tab, i, TabX, TabY + i * TabStep, TabWidth, TabStep);
        into.Begin(FirstRow > 0, FirstRow < LastRow);
        for (int i = 0; i < ShownSlots && SlotAt(i) is >= 0 and var slot; i++)
        {
            var (x, y) = SlotPlace(i);
            into.Add(BagPart.Slot, slot, x, y, SlotSize, SlotSize);
        }
        into.Begin();
        for (int i = 0; i < Buttons.Length; i++)
            if (!Buttons[i].Hidden && ButtonPlace(Buttons[i]) is var (bx, by)) into.Add(BagPart.Button, i, bx, by, ButtonWidth, ButtonHeight);
    }

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(BagHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
        if (SearchFocused && on.Part is not (BagPart.Search or BagPart.Candidate)) SearchFocus?.Invoke(false);
    }

    /// <summary>The typing ends; false when nothing is typed into.</summary>
    internal bool EndSearch()
    {
        if (!SearchFocused) return false;
        SearchFocus?.Invoke(false);
        return true;
    }

    /// <summary>A click on a part that is no slot: what letting go of the mouse there does.</summary>
    internal void PadClick(BagHit on)
    {
        if (on.Part == BagPart.Search) SearchFocus?.Invoke(true);
        else Click(on);
    }

    /// <summary>The shoulder buttons: the tab before or after, round at the ends.</summary>
    internal bool StepTab(int by)
    {
        if (tabs.Length < 2) return false;
        Select(((selectedTab + by) % tabs.Length + tabs.Length) % tabs.Length);
        return true;
    }

    internal bool ScrollBy(BagHit on, int rows)
    {
        int first = on.Part == BagPart.Candidate ? FirstCandidate : FirstRow;
        if (on.Part == BagPart.Candidate) SetFirstCandidate(first + rows); else SetFirstRow(first + rows);
        return first != (on.Part == BagPart.Candidate ? FirstCandidate : FirstRow);
    }

    internal bool CloseCandidates()
    {
        if (candidates.Length == 0) return false;
        SetCandidateList(Array.Empty<string>());
        return true;
    }
}
