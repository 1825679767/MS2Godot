using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class PartTrackTests
{
    sealed class Rising : IPartPlaces
    {
        public PartPlace? At(string symbol, string part, int frame) =>
            part == "slot" && frame < 3 ? new PartPlace(10, 50 - frame, Alpha: frame / 2.0) : null;
        public int Frames(string symbol) => symbol == "list" ? 5 : 0;
    }

    [Test]
    public void EveryFrameHasThePartsPlace()
    {
        var t = PartTrack.Of(new Rising(), "list", "slot");
        Assert.That(t.Frames, Is.EqualTo(5));
        Assert.That(t[1], Is.EqualTo(new PartPlace(10, 49, 1, 1, .5)));
        Assert.That(t[9], Is.EqualTo(new PartPlace(10, 48, 1, 1, 0)), "gone, where it stood last");
    }

    [Test]
    public void APartTheFileLacksHasNoTrack()
    {
        Assert.That(PartTrack.Of(new Rising(), "list", "other"), Is.Null);
        Assert.That(PartTrack.Of(new Rising(), "nothing", "slot"), Is.Null);
    }

    [Test]
    public void APartStandsInItsParentsSize() =>
        Assert.That(new PartPlace(100, 10, 2, 2, .5).Then(new PartPlace(5, 3, .5, .5, .5)), Is.EqualTo(new PartPlace(110, 16, 1, 1, .25)));
}
