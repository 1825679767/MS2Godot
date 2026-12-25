using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The message box's places for the pad's focus. A press does what a click does, with the same pause after an answer.</summary>
public partial class MessageBoxWindow
{
    /// <summary>The rows of the open list, else every part a click does something on, a line of buttons as one area.</summary>
    internal void PadPlaces(PadParts into)
    {
        if (Laid is not { } laid || Box is not { Open: true } box) return;
        into.Begin();
        if (ListOpen)
        {
            for (int i = 0; i < box.Rows.Count; i++) { var (x, y, width) = RowPlace(i); into.Add(BoxSpot.Row, i, x, y, width, RowHeight); }
            return;
        }
        foreach (var p in laid.Places)
            if (SpotOf(p.Of.Item) is not BoxSpot.None and not BoxSpot.Button and var spot) into.Add(spot, p.Of.Index, p.X, p.Y, p.Width, p.Height);
        into.Begin();
        foreach (var p in laid.Places)
            if (SpotOf(p.Of.Item) == BoxSpot.Button) into.Add(BoxSpot.Button, p.Of.Index, p.X, p.Y, p.Width, p.Height);
    }

    /// <summary>Where the pad begins: the line to fill in; the first button where the Enter key gives it
    /// (<see cref="MessageBoxData.HasDefaultButton"/>); else the button Escape answers with, which changes nothing.</summary>
    internal BoxHit PadFirst
    {
        get
        {
            if (Box is not { } box) return default;
            if (ListOpen) return new(BoxSpot.Row, box.Chosen);
            if (box.Entries.Count > 0 && typing.Length > 0) return new(BoxSpot.Input);
            return new(BoxSpot.Button, EnterTaken && box.Data.HasDefaultButton ? 0 : Math.Max(0, box.EscapeResult));
        }
    }

    /// <summary>The Enter key answers this box (<see cref="MessageBoxData.EnterAllowed"/>): not the ones that spend or lose something.</summary>
    internal bool EnterTaken => Box is { EnterAnswers: true, Data.EnterButton: 0 };

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(BoxHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal void PadClick(BoxHit on)
    {
        FinishComposing();
        if (on.Part != BoxSpot.Input) { Click(on); return; }
        // a quantity is given with left and right, so its line answers as with the Enter key; a text is typed first
        if (Box is { Counts: true }) { if (EnterTaken) Click(new(BoxSpot.Button)); }
        else FocusEntry(on.Index);
    }

    internal bool PadCloseList()
    {
        if (!ListOpen) return false;
        SetList(false);
        return true;
    }

    internal bool ScrollBy(int rows)
    {
        int first = scroll.First;
        scroll.MoveTo(first + rows);
        return scroll.First != first;
    }
}
