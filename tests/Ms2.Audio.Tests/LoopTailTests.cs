using System.Text.RegularExpressions;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>A looping sound's data under Godot's WAV mixer (<see cref="LoopTail"/>): every pass is the loop itself, and no
/// read leaves the data.</summary>
public class LoopTailTests
{
    /// <summary>AudioStreamPlaybackWAV::_mix_internal's forward loop over 16-bit frames (audio_stream_wav.cpp), in calls of
    /// <paramref name="chunk"/> frames: the frame numbers it reads.</summary>
    static List<int> Mixed(int begin, int end, int frames, int chunk)
    {
        var read = new List<int>();
        long offset = 0;
        while (read.Count < frames)
            for (int todo = chunk; todo > 0;)
            {
                if (offset >= end) offset = begin + (offset - end);
                int target = (int)Math.Min(end - offset + 1, todo);
                todo -= target;
                for (; target > 0; target--) read.Add((int)offset++);
            }
        return read;
    }

    [TestCase(1, 0, 40)]
    [TestCase(2, 0, 40)]
    [TestCase(2, 7, 47)]
    [TestCase(1, 3, 4)]
    public void EveryPassIsTheLoop(int channels, int begin, int end)
    {
        int frameBytes = channels * 2;
        var pcm = new byte[end * frameBytes];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (byte)(i * 37 + 11);
        var data = new byte[LoopTail.Size(pcm.Length, frameBytes, end)];
        Assert.That(LoopTail.Write(pcm, data, frameBytes, begin, end), Is.EqualTo(data.Length));
        Assert.That(data[..pcm.Length], Is.EqualTo(pcm));
        foreach (int chunk in new[] { 1, 2, 5, 39, 40, 41, 128, 512 })
        {
            var read = Mixed(begin, end, 700, chunk);
            Assert.That((read.Max() + 1) * frameBytes, Is.LessThanOrEqualTo(data.Length));
            if (chunk == 512) Assert.That(read, Does.Contain(end));   // a long call reads the frame at the loop's end, one past the sound's own
            for (int i = 0; i < read.Count; i++)
            {
                int want = i < end ? i : begin + (i - end) % (end - begin);
                Assert.That(pcm.AsSpan(want * frameBytes, frameBytes).SequenceEqual(data.AsSpan(read[i] * frameBytes, frameBytes)), $"chunk {chunk}, frame {i}: read {read[i]}, want {want}");
            }
        }
    }

    [TestCase(0, 11)]
    [TestCase(-1, 10)]
    [TestCase(10, 10)]
    public void ALoopOutsideTheSoundIsRefused(int begin, int end) =>
        Assert.That(() => LoopTail.Write(new byte[40], new byte[64], 4, begin, end), Throws.InstanceOf<ArgumentOutOfRangeException>());

    /// <summary>PCM goes to the engine as it is only with the loop's first frame after its end.</summary>
    [Test]
    public void TheFrameIsSeenOnlyWhereItIs()
    {
        byte[] pcm = [1, 2, 3, 4, 5, 6, 7, 8], with = [.. pcm, 3, 4];
        Assert.That(LoopTail.Has(with, 2, 1, 4), Is.True);
        Assert.That(LoopTail.Has(with, 2, 0, 4), Is.False, "another frame there");
        Assert.That(LoopTail.Has(pcm, 2, 1, 4), Is.False, "none there");
        Assert.That(LoopTail.Has(with.AsSpan(0, 9), 2, 1, 4), Is.False, "half of it");
        Assert.That(LoopTail.Has(with, 2, -1, 4), Is.False);
        Assert.That(LoopTail.Has(with, 2, 4, 4), Is.False);
    }

    /// <summary>The game makes a WAV stream loop in one place, WavData.SetLoop, which sees to that frame.</summary>
    [Test]
    public void EveryLoopingStreamIsMadeInOnePlace()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "game", "project.godot"))) root = root.Parent;
        if (root == null) Assert.Ignore("source tree not found");
        var game = Path.Combine(root!.FullName, "game");
        // a loop mode by its name, but not one that is compared; or set by the property's name
        var write = new Regex(@"(?<!==\s*|!=\s*|\bis\s+)\b(AudioStreamWav\.)LoopModeEnum\.(Forward|Pingpong|Backward)\b|AudioStreamWav\.(PropertyName\.LoopMode|MethodName\.SetLoopMode)\b");
        var found = Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path: f, Name: Path.GetRelativePath(game, f).Replace(Path.DirectorySeparatorChar, '/')))
            .Where(f => !f.Name.StartsWith(".godot/", StringComparison.Ordinal))
            .Where(f => File.ReadLines(f.Path).Any(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && write.IsMatch(l)))
            .Select(f => f.Name);
        Assert.That(found, Is.EqualTo(new[] { "audio/WavData.cs" }), "set a looping stream with WavData.SetLoop");
    }
}
