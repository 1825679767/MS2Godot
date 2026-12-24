using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class OutlineRowsTests
{
    /// <summary>A bow in steps, as the halves' masks are drawn: 10 wide at the ends, its left side 4 in at the middle.</summary>
    static readonly OutlineRows Bow = new([0, 10, 10, 0, 0, 4, 4, 0], [0, 0, 30, 30, 20, 20, 10, 10]);

    [TestCase(0.5, 0, 10)]
    [TestCase(9.5, 0, 10)]
    [TestCase(10.5, 4, 10)]
    [TestCase(19.5, 4, 10)]
    [TestCase(20.5, 0, 10)]
    public void ARowReachesFromSideToSide(double y, double left, double right) => Assert.That(Bow.At(y), Is.EqualTo((left, right)));

    [TestCase(-0.5)]
    [TestCase(30.5)]
    public void NothingIsAboveOrBelow(double y) => Assert.That(Bow.At(y), Is.Null);

    [Test]
    public void ASlantedSideIsMetWhereTheRowIs() => Assert.That(new OutlineRows([0, 10, 0], [0, 0, 10]).At(5), Is.EqualTo((0.0, 5.0)));
}
