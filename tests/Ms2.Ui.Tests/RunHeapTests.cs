using NUnit.Framework;

namespace Ms2Godot.Tests;

[TestFixture]
public class RunHeapTests
{
    const long MB = 1L << 20, Limit = 6144 * MB;

    [Test]
    public void TheRunSaysItsPeakAgainstTheLimit()
    {
        var lines = RunHeap.Lines(3072 * MB, Limit, 900, "HudTests");
        Assert.That(lines, Is.EqualTo(new[] { "HEAP peak 3072 MB alive of 6144 MB (50 %), 900 full collections, highest after HudTests" }));
    }

    [Test]
    public void APeakPast85PercentOfTheLimitAddsAWarningLine()
    {
        Assert.That(RunHeap.Lines(Limit * 85 / 100, Limit, 1, ""), Has.Length.EqualTo(1), "at 85 %");
        var lines = RunHeap.Lines(Limit * 86 / 100, Limit, 1, "");
        Assert.That(lines, Has.Length.EqualTo(2), "above it");
        Assert.That(lines[1], Does.StartWith("HEAP NEAR ITS LIMIT: over 85 %"));
    }
}
