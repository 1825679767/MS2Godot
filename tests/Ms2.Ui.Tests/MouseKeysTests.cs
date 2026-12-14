using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The mouse buttons as key ids (keytable.cpp:2527, ms2inputservice.cpp:415-423): the ids above 0xc8 and below 0xd0 are
/// buttons, and a button's index is the id - 200.</summary>
[TestFixture]
public class MouseKeysTests
{
    [TestCase(0xc8, false)]
    [TestCase(0xc9, true)]
    [TestCase(0xca, true)]
    [TestCase(0xcf, true)]
    [TestCase(0xd0, false)]
    [TestCase(0x20, false)]
    [TestCase(0, false)]
    public void IsMouseButtonKeyIsTheRangeAboveC8BelowD0(int id, bool want) =>
        Assert.That(MouseKeys.IsMouseButtonKey(id), Is.EqualTo(want));

    [TestCase(0xc9, 1)]
    [TestCase(0xca, 2)]
    [TestCase(0xcc, 4)]
    [TestCase(0xcf, 7)]
    [TestCase(0x20, -1)]
    public void ButtonIndexIsTheIdMinus200(int id, int want) => Assert.That(MouseKeys.ButtonIndex(id), Is.EqualTo(want));

    [Test]
    public void TheIdOfAButtonIndexRoundTrips()
    {
        for (int index = 1; index <= 7; index++)
            Assert.That(MouseKeys.ButtonIndex(MouseKeys.IdOfButtonIndex(index)), Is.EqualTo(index));
        Assert.That(MouseKeys.IdOfButtonIndex(0), Is.Zero);
        Assert.That(MouseKeys.IdOfButtonIndex(8), Is.Zero);
    }
}
