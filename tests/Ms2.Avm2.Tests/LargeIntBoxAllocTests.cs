using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// An int past the shared small boxes (getTimer after four seconds, a colour, an item id) read, stored as a Number and
/// coerced to a uint again and again shares one box while it is the last value of its slot: a tween library's enter frame
/// makes no object per frame.
/// </summary>
public class LargeIntBoxAllocTests
{
    [Test]
    public void ATimerValueReadStoredAndCoercedMakesNoObject()
    {
        const int now = 183_517;
        void Run()
        {
            for (int k = 0; k < 1000; k++)
            {
                object read = Rt.Box(now);                      // getTimer
                object stored = Rt.Num(Rt.ToNumber(read));      // a Number local
                object field = Rt.Uint((uint)Rt.ToNumber(stored));   // a uint field
                if (field is not int) Assert.Fail("a uint in the int range is an int");
            }
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }

    [Test]
    public void IntsOfOneSlotKeepTheirOwnValues()
    {
        // 4096 + 256 k all fall in one slot: each box holds its own value, whatever the slot held before
        for (int k = 0; k < 64; k++)
        {
            int a = 4096 + 256 * k, b = a + 256;
            object ba = Rt.Box(a), bb = Rt.Box(b), ba2 = Rt.Box(a);
            Assert.That((ba, bb, ba2), Is.EqualTo(((object)a, (object)b, (object)a)));
        }
        Assert.That(Rt.Box(-5000), Is.EqualTo(-5000));
        Assert.That(Rt.Box(int.MinValue), Is.EqualTo(int.MinValue));
        Assert.That(Rt.Box(int.MaxValue), Is.EqualTo(int.MaxValue));
        Assert.That(Rt.Num(2_000_000.0), Is.EqualTo(2_000_000));
        Assert.That(Rt.Uint(3_000_000_000u), Is.EqualTo(3_000_000_000.0));
    }
}
