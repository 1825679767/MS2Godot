using System.Text;
using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The cache files' CRC32C: a file written on one processor is read on another, so the processor's instruction and the
/// table give the same sum.</summary>
public class CacheFileSumTests
{
    [Test]
    public void TheKnownSum()
    {
        var b = Encoding.ASCII.GetBytes("123456789");   // the check value of CRC-32C (Castagnoli)
        Assert.That((CacheFile.Crc32C(b), CacheFile.Crc32CByTable(b)), Is.EqualTo((0xE3069283u, 0xE3069283u)));
    }

    [Test]
    public void TheInstructionAndTheTableAgreeAtEveryLengthAndOffset()
    {
        var b = new byte[4096 + 16];
        new Random(3).NextBytes(b);
        for (int at = 0; at < 9; at++)
        {
            for (int n = 0; n < 70; n++) Assert.That(CacheFile.Crc32C(b.AsSpan(at, n)), Is.EqualTo(CacheFile.Crc32CByTable(b.AsSpan(at, n))), $"{n} bytes at {at}");
            Assert.That(CacheFile.Crc32C(b.AsSpan(at, 4096)), Is.EqualTo(CacheFile.Crc32CByTable(b.AsSpan(at, 4096))), $"4096 bytes at {at}");
        }
    }
}
