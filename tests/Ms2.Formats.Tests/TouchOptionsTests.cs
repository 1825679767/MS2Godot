using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class TouchOptionsTests
{
    [TestCase(TouchOptions.Mode.Auto, true, 71f, true, TestName = "Auto on a phone")]
    [TestCase(TouchOptions.Mode.Auto, true, 135f, false, TestName = "Auto on a tablet")]
    [TestCase(TouchOptions.Mode.On, true, 135f, true, TestName = "On on a tablet")]
    [TestCase(TouchOptions.Mode.Off, true, 71f, false, TestName = "Off on a phone")]
    [TestCase(TouchOptions.Mode.On, false, 71f, false, TestName = "without the touch controls")]
    public void TheCompactChatIsForPhones(TouchOptions.Mode mode, bool touch, float shortSideMm, bool compact) =>
        Assert.That(TouchOptions.CompactChat(mode, touch, shortSideMm), Is.EqualTo(compact));
}
