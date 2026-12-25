using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The friends window's places for the pad's focus. A row is one place: what its buttons and its player's menu do are the lines of
/// one list.</summary>
public sealed partial class CommunityWindow
{
    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        into.Add(CommunityPart.Close, 0, Close.X, Close.Y, Close.W, Close.H);
        into.Begin();
        for (int i = 0; i < Model.TabCount; i++) { var t = TabRect(i); into.Add(CommunityPart.Tab, i, t.X, t.Y, t.W, t.H); }
        if (Model.CanAdd) { into.Begin(); into.Add(CommunityPart.Add, 0, Add.X, Add.Y, Add.W, Add.H); }
        into.Begin(Scroll.First > 0, Scroll.First < Scroll.Last);
        for (int i = Scroll.First; i < Math.Min(Model.RowCount, Scroll.First + ShownRows); i++)
        {
            var (x, y) = RowAt(i - Scroll.First);
            into.Add(CommunityPart.Row, i, x, y, List.W, RowHeight);
        }
    }

    /// <summary>A part looks as under the mouse. A note that is being typed is kept when the focus leaves its row, as with a press elsewhere.</summary>
    internal void Light(CommunityHit on)
    {
        SetHover(on);
        if (Model.Editing is { } id && (on.Part != CommunityPart.Row || IdAt(on.Index) != id)) Model.FinishMemo();
    }

    internal void PadClick(CommunityHit on) => Click(on);

    internal bool ScrollBy(int rows)
    {
        int first = Scroll.First;
        Scroll.MoveTo(first + rows);
        return Scroll.First != first;
    }
}
