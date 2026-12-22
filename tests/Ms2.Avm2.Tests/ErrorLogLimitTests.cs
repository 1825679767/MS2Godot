using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>A movie whose handler fails every frame keeps only its latest errors.</summary>
public class ErrorLogLimitTests
{
    [Test]
    public void AMovieFailingEveryFrameDoesNotGrowTheLog()
    {
        var rt = new Runtime();
        for (int i = 0; i < 5000; i++)
        {
            int n = i;
            rt.Guard("frame " + i, () => throw rt.MakeError("Error", "e" + n));
        }
        Assert.That(rt.Errors.Count, Is.InRange(100, 1000));
        Assert.That(rt.Errors[^1], Does.StartWith("frame 4999: "));
        Assert.That(rt.Errors[^2], Does.StartWith("frame 4998: "));
    }
}
