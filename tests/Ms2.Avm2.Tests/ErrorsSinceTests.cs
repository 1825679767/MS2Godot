using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>What a caller reads of the errors its own call made, before and after the log drops old ones.</summary>
public class ErrorsSinceTests
{
    static void Fail(Runtime rt, int n)
    {
        for (int i = 0; i < n; i++) { var text = "e" + rt.ErrorCount; rt.Guard(text, () => throw rt.MakeError("Error", "x")); }
    }

    [TestCase(0), TestCase(10), TestCase(Runtime.MaxErrors - 1), TestCase(Runtime.MaxErrors), TestCase(3000)]
    public void OnlyTheNewOnes(int before)
    {
        var rt = new Runtime();
        Fail(rt, before);
        long at = rt.ErrorCount;
        Assert.That(at, Is.EqualTo(before));
        Assert.That(rt.ErrorsSince(at), Is.Empty);
        Fail(rt, 2);
        Assert.That(rt.ErrorsSince(at).Select(e => e.Split(':')[0]), Is.EqualTo(new[] { "e" + at, "e" + (at + 1) }));
    }

    [Test]
    public void ACallWithMoreThanTheLogHoldsGivesWhatIsKept()
    {
        var rt = new Runtime();
        Fail(rt, 1000);
        Assert.That(rt.ErrorsSince(0), Is.EqualTo(rt.Errors));
        rt.Errors.Clear();
        Assert.That(rt.ErrorsSince(0), Is.Empty);
    }
}
