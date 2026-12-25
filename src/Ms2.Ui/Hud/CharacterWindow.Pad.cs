using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The character window's places for the pad's focus.</summary>
public sealed partial class CharacterWindow
{
    /// <summary>The rows of the open title list, else the buttons, the title, the tabs, the slots with their settings, and the stats' plus.</summary>
    internal void PadPlaces(PadParts into)
    {
        if (TitlesOpen)
        {
            into.Begin(FirstTitle > 0, FirstTitle < TitleBar.Last);
            for (int i = 0; i < ShownTitles; i++) into.Add(CharacterSpot.TitleRow, FirstTitle + i, ListX, ListY + i * ListRow, ListWidth - ListBar, ListRow);
            return;
        }
        into.Begin();
        for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
            if (Shown(b) && Enabled(b) && Box(b) is var (x, y, w, h)) into.Add(b, 0, x, y, w, h);
        if (TitlesEnabled) into.Add(CharacterSpot.Title, 0, TitleX, TitleY, TitleButtonWidth, TitleHeight);
        into.Begin();
        for (int i = 0; i < tabs.Length; i++) into.Add(CharacterSpot.Tab, i, TabX + i * TabStep, TabY, TabWidth, TabHeight);
        into.Begin();
        for (int i = 0; i < slots.Length; i++) { var (x, y) = SlotPlace(i); into.Add(CharacterSpot.Slot, i, x, y, SlotSize, SlotSize); }
        into.Begin();
        for (int i = 0; i < PointRows; i++) into.Add(CharacterSpot.StatPlus, i, PointX, PointY + i * PointStep, PlusX + PlusWidth, PlusHeight);
    }

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(CharacterHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal bool StepTab(int by)
    {
        if (tabs.Length < 2) return false;
        PickTab(((SelectedTab + by) % tabs.Length + tabs.Length) % tabs.Length);
        return true;
    }

    internal bool PadCloseTitles()
    {
        if (!TitlesOpen) return false;
        CloseTitles();
        return true;
    }

    /// <summary>The open title list, else the stat list of the wide window.</summary>
    internal bool ScrollBy(int rows)
    {
        int first = TitlesOpen ? FirstTitle : StatScroll;
        if (TitlesOpen) TitleBar.MoveTo(first + rows); else if (Wide) ScrollStats(first + rows);
        return first != (TitlesOpen ? FirstTitle : StatScroll);
    }
}
