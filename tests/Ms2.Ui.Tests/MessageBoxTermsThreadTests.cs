using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The agreed terms set (g_143ac2fb8) is one set for the process, and test fixtures that answer terms boxes run on
/// parallel threads. Writes from many threads at once must neither throw nor lose a bit. The bits used here are far above
/// any terms bit the client has, so no other test sees them.
/// </summary>
public class MessageBoxTermsThreadTests
{
    [Test]
    public void AgreeingFromManyThreadsKeepsEveryBit()
    {
        const int first = 1_000_000, count = 200_000;
        Assert.DoesNotThrow(() => Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => MessageBoxQueue.Agree(first + i)));
        int missing = Enumerable.Range(first, count).Count(b => !MessageBoxQueue.IsAgreed(b));
        Assert.That(missing, Is.Zero);
    }
}
