using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The trade window's places for the pad's focus.</summary>
public sealed partial class TradeWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(TradeSpot part) { var (x, y, w, h) = Box(part); into.Add(part, 0, x, y, w, h); }
        into.Begin();
        Part(TradeSpot.Close);
        for (int side = 0; side < AllSlots; side += Slots)
        {
            into.Begin();
            for (int i = side; i < side + Slots; i++) { var (x, y) = RowPlace(i); into.Add(TradeSpot.Slot, i, x, y, RowWidth, RowHeight); }
        }
        into.Begin();
        Part(TradeSpot.Meso);
        // it stays while it is locked: the focus must not fall on the button that ends the trade
        Part(TradeSpot.Lock);
        into.Begin();
        Part(TradeSpot.Confirm);
        Part(TradeSpot.Cancel);
    }

    /// <summary>A part looks as under the mouse. My mesos are done with when the focus leaves them, as with a press elsewhere.</summary>
    internal void Light(TradeHit on)
    {
        SetHover(on);
        if (on.Part == TradeSpot.Meso) return;
        EndMeso();
        EndSteps();
    }

    internal void PadClick(TradeHit on) => Click(on);
}
