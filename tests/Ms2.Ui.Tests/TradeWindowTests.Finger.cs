using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class TradeWindowTests
{
    static PressGestures.Side Side(Table t)
    {
        double now = 60000;
        var p = t.Host.Player;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); t.Pass(1 / 60.0); } }
        Wait(60);
        return new(p, (AsDisplayObject)t.Host.Entity, () => Wait(2), t.Host, Wait);
    }

    /// <summary>A finger finds in each part of the trade window what it finds in the original's, before the locks and with both: a button
    /// that is off is found as such, so a tap on it never goes to the one beside it.</summary>
    [Test, GameData]
    public void AFingerFindsInTheNativeTradeWhatItFindsInTheOriginal([Values] bool locked)
    {
        Table Laid(bool movie)
        {
            var t = new Table(movie);
            t.C.SetTradeSlotItem(true, 1, Offered(11, 5));
            t.C.SetTradeSlotItem(false, 2, Offered(12));
            if (locked) t.BothLock();
            return t;
        }
        Table movie = Laid(true), native = Laid(false);
        var places = PressGestures.Places(native.Pc.HitTest, 0, 0, TradeWindow.Width, TradeWindow.Height)
            .Where(p => p.Hit.Part is not (TradeSpot.None or TradeSpot.Body)).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
        double icon = TradeWindow.IconInset + TradeWindow.IconSize / 2;
        places.Add(("Icon 1, mine", TradeWindow.MyX + icon, TradeWindow.RowsY + TradeWindow.RowStep + icon));
        places.Add(("Icon 2, the partner's", TradeWindow.PartnerX + icon, TradeWindow.RowsY + 2 * TradeWindow.RowStep + icon));
        var looks = FingerLooks.Compare(Side(movie), movie.C.Movie, Side(native), native.Stage, places, Own);
        WindowLook Of(TradeSpot spot) => looks.Single(l => l.What.StartsWith(spot.ToString())).Native;
        Assert.That((Of(TradeSpot.Confirm).Hit, Of(TradeSpot.Confirm).Off), Is.EqualTo(locked ? (FingerHit.Risky, false) : (FingerHit.None, true)));
        Assert.That(looks.Any(l => l.What.StartsWith("Lock")), Is.EqualTo(!locked), "a sign once it is locked, no button");
        Assert.That(looks.Where(l => l.What.StartsWith("Icon")).Select(l => l.Native.Right), Is.EqualTo(new[] { !locked, false }), "mine until it is locked, never the partner's");
    }

    /// <summary>Where the native trade answers in its own way: its five rows do not scroll; a row is the item's slot over its whole width, the
    /// original's is one on the picture only; a double click, which only draws the slot again there, is none; and the right button is offered
    /// where it takes an item back.</summary>
    static bool Own(string what, WindowLook movie, WindowLook native) =>
        what.StartsWith("Icon") ? movie with { Row = 0, Double = false, Right = native.Right } == native
        : what.StartsWith("Slot") && movie.Hit == FingerHit.None && !movie.Off && native is { Hit: FingerHit.Target, Spot: FingerSpot.Slot, Double: false, Off: false };
}
