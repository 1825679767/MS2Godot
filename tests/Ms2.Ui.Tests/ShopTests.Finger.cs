using System.Linq;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class ShopTests
{
    /// <summary>A finger finds in each part of the shop what it finds in the original's, and a product is never bought by a tap beside its button.</summary>
    [Test]
    [GameData]
    public void AFingerFindsInTheNativeShopWhatItFindsInTheOriginal([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var movie = HostSide(false, type, out _);
        var native = HostSide(true, type, out var host);
        var looks = FingerLooks.Compare(movie, new ShopController().Movie, native, host, SoundPlaces(host.Window), Own);
        var buys = looks.Where(l => l.What.StartsWith("Buy")).ToList();
        Assert.That(buys, Is.Not.Empty);
        Assert.That(buys.Select(l => l.Native.Hit), Is.All.EqualTo(FingerHit.Risky));
        Assert.That(looks.Where(l => l.What.StartsWith("Cell")).Select(l => (l.Native.Hit, l.Native.Row > 10)), Is.All.EqualTo((FingerHit.Target, true)), "a drag on a product scrolls");
    }

    /// <summary>Where the native shop answers in its own way: a tab does nothing on the right button, the categories do not scroll the
    /// products, the character is turned at once, and the coins only have a tooltip.</summary>
    static bool Own(string what, WindowLook movie, WindowLook native) => what.Split(' ')[0] switch
    {
        "Tab" => movie with { Right = false } == native,
        "Category" => movie with { Row = 0 } == native,
        "Figure" => movie with { Spot = FingerSpot.Handle, Right = false } == native,
        "Coins" => movie with { Hit = FingerHit.None } == native,
        _ => false,
    };
}
