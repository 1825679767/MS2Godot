using System.Text;
using System.Xml.Linq;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// <see cref="SoundLibrary.ResolveEvent"/> on the footstep events (the sounds of the effect files every groundeffect/*.xml
/// names, which every step a player takes plays): each call's clip is the one the event's waves give for the same random draw, and
/// a call for an event already resolved reads no bank payload and makes nothing but its clip.
/// </summary>
[DataFixture]
public class EventResolveCostTests
{
    internal static string SoundDir()
    {
        var data = DataSets.Dir();
        var dir = Path.Combine(data, "Sound");
        if (!File.Exists(Path.Combine(dir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {DataSets.Var}");
        return dir;
    }

    /// <summary>The sound event paths of the effect files every groundeffect/*.xml names, in their order, once each.</summary>
    internal static List<string> FootstepEvents()
    {
        var packs = AudioData.DataPacks();
        string Read(string p) { try { return Encoding.UTF8.GetString(packs.Read("Xml", p)); } catch (Exception) { return null; } }
        var table = new GroundEffectTable(Read);
        var paths = new List<string>();
        var grounds = packs.List("Xml").Where(n => n.StartsWith("groundeffect/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
        Assert.That(grounds, Is.Not.Empty, "no groundeffect/*.xml");
        foreach (var g in grounds)
            foreach (var e in XDocument.Parse(Read(g).TrimStart('\uFEFF')).Descendants("effect"))
                foreach (var ev in table.SoundsOf((string)e.Attribute("filePath")))
                    if (!paths.Contains(ev)) paths.Add(ev);
        return paths;
    }

    [Test]
    [GameData]
    public void FootstepEventsResolveToTheirWavesWithoutReadingAgain()
    {
        var lib = new SoundLibrary(SoundDir());
        var paths = FootstepEvents();
        var played = new List<string>();
        foreach (var path in paths)
        {
            int cut = path.LastIndexOf('/');
            var ev = lib.Fev.FindEvent(path[(cut + 1)..], cut < 0 ? null : path[..cut]);
            if (ev == null || ev.Defs.Length == 0) { Assert.That(lib.ResolveEvent(path), Is.Null, path); continue; }
            var waves = lib.Fev.Defs[ev.Defs[0]].Entries.Where(w => w.Kind == 0).ToList();
            var wants = waves.Select(w => lib.FromWave(w)).ToList();
            var def = lib.Fev.Defs[ev.Defs[0]];
            bool silence = def.Entries.Any(e => e.Kind == 2);
            var rng = new Random(7);
            for (int i = 0; i < 6; i++)
            {
                var got = lib.ResolveEvent(path, rng);
                if (got == null) { Assert.That(silence || wants.All(w => w == null), Is.True, path); continue; }
                var want = wants.First(w => w?.Name == got.Name);
                Assert.That((got.Name, got.Frequency, got.Channels, got.Seconds, got.LoopStartSample, got.LoopEndSample),
                    Is.EqualTo((want.Name, want.Frequency, want.Channels, want.Seconds, want.LoopStartSample, want.LoopEndSample)), path);
                Assert.That(got.Volume, Is.InRange(ev.Volume * def.Properties.Volume * Math.Min(def.Properties.VolumeRandom, 1) - 1e-5f, ev.Volume * def.Properties.Volume + 1e-5f), path);
                Assert.That((got.Loops, got.MinDistance, got.MaxDistance, got.Event, got.Rolloff),
                    Is.EqualTo((ev.DefLoops[0], ev.MinDistance, ev.MaxDistance, ev, ev.Rolloff)), path);
                Assert.That(got.Mp3, Is.Not.Empty, path);
                Assert.That(got.Mp3, Is.EqualTo(want.Mp3), path);
            }
            played.Add(path);
        }
        TestContext.Progress.WriteLine($"footstep events: {paths.Count}, {played.Count} with a wave");
        Assert.That(played.Count, Is.GreaterThan(0), "no footstep event with a wave to check");

        // again: the events found, each call makes its clip only (a clip's payload is read when the clip's sound is decoded,
        // which the callers do once per clip and keep)
        var again = new Random(11);
        const int rounds = 50;
        long bytes = AllocatedBytes.LeastOf(5, () =>
        {
            for (int r = 0; r < rounds; r++)
                foreach (var path in played) lib.ResolveEvent(path, again);
        });
        double perCall = (double)bytes / (rounds * played.Count);
        TestContext.Progress.WriteLine($"footstep events again: {bytes} B over {rounds * played.Count} calls, {perCall:F0} B per call");
        Assert.That(perCall, Is.LessThan(256), "a resolve of a found event allocates more than its clip");
    }
}
