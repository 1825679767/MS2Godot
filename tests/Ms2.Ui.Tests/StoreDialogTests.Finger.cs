using System.Linq;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class StoreDialogTests
{
    /// <summary>A finger finds in each part of the bank what it finds in the original's, also in the list of names under the search field.
    /// A slot's small menu has the item's use, and an empty slot has none.</summary>
    [Test]
    [GameData]
    public void AFingerFindsInTheNativeBankWhatItFindsInTheOriginal([Values] bool names)
    {
        Packs();
        string typed = names ? CommonLetter() : null;
        var movie = HostSide(false, typed, out _);
        var native = HostSide(true, typed, out var host);
        var looks = FingerLooks.Compare(movie, new StoreDialogController().Movie, native, host, SoundPlaces(host.Window, names), Own(host.Window));
        if (names) return;
        Assert.That(looks.Where(l => l.What.StartsWith("Button")).Select(l => l.Native.Hit),
            Is.EqualTo(new[] { FingerHit.Risky, FingerHit.Risky, FingerHit.Target, FingerHit.Risky }), "mesos in, mesos out, sort, more room");
        Assert.That(looks.Where(l => l.What.StartsWith("Slot")).Select(l => (l.Native.Double, l.Native.Right)),
            Is.EqualTo(new[] { (false, true), (false, true), (false, false) }), "two items and an empty slot");
    }

    /// <summary>Where the native store answers in its own way.</summary>
    internal static System.Func<string, WindowLook, WindowLook, bool> Own(StoreWindow window) => (what, movie, native) =>
    {
        // a list that shows everything has no step
        if (window.Scroll.Last == 0 && native.Row == 0) movie = movie with { Row = 0 };
        bool rows = System.Math.Abs(movie.Row - native.Row) < 0.5;
        (movie, native) = (movie with { Row = 0 }, native with { Row = 0 });
        return rows && what.Split(' ')[0] switch
        {
            // a movie does not tell which slots have an item, nor that a double click does nothing in a store
            "Slot" => movie with { Double = false, Right = false } == native with { Double = false, Right = false },
            // the names listen for every button, and only the left one picks
            "Candidate" or "CandidateUp" or "CandidateDown" or "CandidateThumb" or "CandidateTrack" =>
                movie with { Double = false, Right = false } == native,
            // the count of slots only has a tooltip
            "Count" => native == new WindowLook(FingerHit.None, FingerSpot.Plain),
            // the grip is pulled at once
            "Grip" => movie with { Spot = FingerSpot.Handle } == native,
            _ => movie == native,
        };
    };
}
