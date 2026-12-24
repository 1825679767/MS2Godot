using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// <see cref="SoundLibrary.ResolveEventClips"/> and <see cref="SoundLibrary.ResolveEvent"/> called from several threads on a
/// library none of them has read yet (the field's sound reader on a pool thread while the main thread plays a first step or
/// hit): every call gives the clips a single thread gets, and none throws while the banks and event waves are first opened.
/// </summary>
[DataFixture]
public class SoundLibraryThreadTests
{
    static (string, string, int, int, double, int, int, float, bool, int) Meta(SoundClip c) => c == null ? default
        : (c.Name, c.BankFile, c.Frequency, c.Channels, c.Seconds, c.LoopStartSample, c.LoopEndSample, c.Volume, c.Loops, c.Mp3.Length);

    static List<(string, string, int, int, double, int, int, float, bool, int)[]> Resolve(SoundLibrary lib, List<string> paths)
    {
        var all = new List<(string, string, int, int, double, int, int, float, bool, int)[]>(paths.Count);
        foreach (var path in paths)
            all.Add(lib.ResolveEventClips(path)?.Select(Meta).ToArray());
        return all;
    }

    [Test]
    [GameData]
    public void FourThreadsOnAFreshLibraryResolveTheSameClips()
    {
        var dir = EventResolveCostTests.SoundDir();
        var paths = EventResolveCostTests.FootstepEvents();
        var want = Resolve(new SoundLibrary(dir), paths);
        Assert.That(want.Count(w => w != null), Is.GreaterThan(0), "no footstep event with a wave");

        for (int round = 0; round < 10; round++)
        {
            var lib = new SoundLibrary(dir);
            using var go = new ManualResetEventSlim();
            var tasks = Enumerable.Range(0, 4).Select(t => Task.Run(() =>
            {
                go.Wait();
                // each thread walks the paths from its own start, so the first opens of a bank and an event overlap
                var order = paths.Select((p, i) => i).ToList();
                int shift = t * paths.Count / 4;
                var got = new (string, string, int, int, double, int, int, float, bool, int)[paths.Count][];
                var rng = new Random(t);
                for (int k = 0; k < order.Count; k++)
                {
                    int i = order[(k + shift) % order.Count];
                    var one = lib.ResolveEvent(paths[i], rng);
                    got[i] = lib.ResolveEventClips(paths[i])?.Select(Meta).ToArray();
                    if (got[i] == null) Assert.That(one, Is.Null, paths[i]);
                    else if (one != null) Assert.That(got[i].Select(g => g.Item1), Does.Contain(one.Name), paths[i]);
                }
                return got;
            })).ToArray();
            go.Set();
            Assert.That(() => Task.WaitAll(tasks), Throws.Nothing, $"round {round}");
            foreach (var t in tasks)
                for (int i = 0; i < paths.Count; i++)
                    Assert.That(t.Result[i], Is.EqualTo(want[i]), $"round {round}: {paths[i]}");
        }
    }
}
