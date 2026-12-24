using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>PCBase::vfunc_99 (@0x141671b70, pcbase.cpp:2544-2556): a delay of 0 or less is 100 ms.</summary>
public class FallDelayTests {
    [TestCase(0, 0.05f, false)]
    [TestCase(0, 0.1f, false)]
    [TestCase(0, 0.11f, true)]
    [TestCase(-5, 0.05f, false)]
    [TestCase(-5, 0.11f, true)]
    [TestCase(300, 0.11f, false)]
    [TestCase(300, 0.31f, true)]
    [TestCase(20, 0.03f, true)]
    public void ADelayOfZeroOrLessIsAHundredMs(int delayMs, float air, bool passed) {
        Assert.That(FallDelay.PassedMs(air, delayMs), Is.EqualTo(passed), "ms");
        Assert.That(FallDelay.Passed(air, delayMs * 0.001f), Is.EqualTo(passed), "seconds");
    }
}
