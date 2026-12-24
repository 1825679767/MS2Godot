using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// The volume, pitch and spawn times of the sound definitions, against what the client's own fmod_event64.dll did with the
/// client's own project: the volume and the frequency of the channel over 40 starts each, and the start times of the events
/// that repeat.
/// </summary>
[NonParallelizable]
[DataFixture]
public class SoundPropertiesTests
{
    const string Root = "MS2Sound/Sound/";

    /// <summary>The definition's volume and rate on the client's channel: the lowest and highest seen.</summary>
    [TestCase("Attack/Hit/00001002", 0.8923, 0.8923, 0.9131, 1.0971)]
    [TestCase("Attack/Hit/00002017", 0.8414, 0.8414, 0.9282, 0.9602)]
    [TestCase("Attack/Hit/00012001", 0.5623, 0.5623, 0.9100, 1.0948)]
    [TestCase("Attack/Hit/00012015", 0.6310, 0.6310, 0.9097, 1.0957)]
    [TestCase("Attack/Hit/00105001", 0.5012, 0.5012, 0.9719, 1.0272)]
    [TestCase("Attack/Hit/00012002", 0.7079, 0.7079, 0.9168, 1.0891)]
    [TestCase("Attack/Swing/01000001", 0.9750, 0.9996, 0.9544, 1.0459)]
    [TestCase("Character/10200011", 0.9280, 0.9986, 0.9425, 1.0611)]
    [TestCase("Mob/06100011", 0.9665, 0.9997, 0.9673, 1.0356)]
    [GameData]
    public void ASoundPlaysAtItsDefinitionsVolumeAndPitch(string name, double softest, double loudest, double slowest, double fastest)
    {
        var lib = AudioData.Library();
        var own = AudioData.AnyClip(lib, Root + name);
        var rng = new Random(8);
        double lo = 9, hi = 0, slow = 9, fast = 0;
        for (int i = 0; i < 2000; i++)
        {
            if (lib.ResolveEvent(Root + name, rng) is not { } clip) continue;
            double volume = clip.Volume / own.Volume;
            (lo, hi) = (Math.Min(lo, volume), Math.Max(hi, volume));
            (slow, fast) = (Math.Min(slow, clip.Rate), Math.Max(fast, clip.Rate));
        }
        // 40 starts do not reach the ends of a random range that 2000 do
        Assert.That(lo, Is.InRange(softest - 0.006, softest + 0.0002));
        Assert.That(hi, Is.InRange(loudest - 0.0002, loudest + 0.002));
        Assert.That(slow, Is.InRange(slowest - 0.012, slowest + 0.0002));
        Assert.That(fast, Is.InRange(fastest - 0.0002, fastest + 0.012));
    }

    /// <summary>Every definition's record: a play mode FMOD has, volumes in 0..1, and the numbers of definitions that are not
    /// the default, which a table read from the wrong place would not give.</summary>
    [Test]
    [GameData]
    public void EveryDefinitionHasItsProperties()
    {
        var fev = AudioData.Library().Fev;
        var used = fev.AllEvents.Where(e => e.Defs.Length > 0).Select(e => fev.Defs[e.Defs[0]]).Distinct().ToList();
        Assert.That(used.All(d => d.Properties != null), Is.True);
        Assert.That(used.Select(d => d.Properties.PlayMode).Distinct(), Is.SubsetOf(new[] { 0, 1, 2, 3, 4, 8, 9, 12 }));
        int volume = used.Count(d => d.Properties.Volume != 1), softer = used.Count(d => d.Properties.VolumeRandom != 1),
            pitch = used.Count(d => d.Properties.Pitch != 0), detuned = used.Count(d => d.Properties.PitchRandom != 0);
        TestContext.Progress.WriteLine($"{DataSets.Var}: {used.Count} definitions, volume {volume}, volume random {softer}, pitch {pitch}, pitch random {detuned}");
        Assert.That(volume, Is.InRange(100, 400));
        Assert.That(softer, Is.InRange(5, 60));
        Assert.That(detuned, Is.InRange(200, 1500));
        foreach (var p in used.Select(d => d.Properties))
        {
            Assert.That(p.Volume, Is.InRange(0.2f, 1f));
            Assert.That(p.VolumeRandom, Is.InRange(0.9f, 1f));
            Assert.That(Math.Abs(p.Pitch) + p.PitchRandom, Is.LessThan(0.3f));
        }
    }

    /// <summary>The events that go on starting sounds until they are stopped, with the times between two starts; the sheep and
    /// the cat an npc and an item have, whose event plays once, do not, nor does a mob's of the same definition as one that goes on
    /// (Mob/06102301 and 06102296: the client's library started one sound of the first in 9 s, and four of the second).</summary>
    [Test]
    [GameData]
    public void TheEventsThatRepeat()
    {
        var lib = AudioData.Library();
        var got = lib.Fev.AllEvents.Where(e => lib.RepeatsOf(e.FullPath) != null).Select(e => e.FullPath[Root.Length..]
            + $" {lib.RepeatsOf(e.FullPath).SpawnMin}..{lib.RepeatsOf(e.FullPath).SpawnMax} x{lib.RepeatsOf(e.FullPath).MaxSpawned}").Order(StringComparer.OrdinalIgnoreCase).ToList();
        TestContext.Progress.WriteLine($"{DataSets.Var}: {string.Join(", ", got)}");
        Assert.That(got, Is.EquivalentTo(new[]
        {
            "AMB/11100052 2365..4298 x1", "AMB/11100076 4000..4000 x1", "AMB/11100096 5000..8000 x1", "Mob/06101633 420..2400 x4",
            "Mob/06102296 1500..3000 x1", "Skill/RuneBlader/04500093 680..680 x2",
            "Skill/RuneBlader/04500101 680..680 x2", "Skill/Wizard/03200052 10000..10000 x1", "System/02100226 5000..8000 x2",
            "Voice/ko/System/10000043 140..480 x1",
        }).IgnoreCase);
        foreach (var once in new[] { "Npc/00000004", "Item/09600094", "Item/09600145", "Mob/06102526", "Mob/06102301" })
            Assert.That(lib.RepeatsOf(Root + once), Is.Null, once);
        Assert.That(AudioData.AnyClip(lib, Root + "Mob/06102526").Loops, Is.True, "a loop has no next start");
        var sheep = lib.ResolveEvent(Root + "AMB/11100052").Repeats;
        var rng = new Random(9);
        var times = Enumerable.Range(0, 500).Select(_ => sheep.NextSpawn(rng)).ToList();
        Assert.That((times.Min() >= 2365, times.Max() <= 4298, times.Max() - times.Min() > 1500), Is.EqualTo((true, true, true)));
    }

    /// <summary>The voices a talk or a quest page names that may say nothing: four field bosses' lines, whose definitions are a
    /// third silence in the client too. The page itself shows either way (the dialog does not wait for its voice).</summary>
    [Test]
    [GameData]
    public void TheTalkVoicesThatMayBeSilent()
    {
        var lib = AudioData.Library();
        var silent = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int voices = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packs = AudioData.DataPacks();
        var rx = new System.Text.RegularExpressions.Regex("(?:voiceID|voice)\\s*=\\s*\"([^\"]+/[^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var file in packs.List("Xml").Where(f => f.StartsWith("script/", StringComparison.OrdinalIgnoreCase)))
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", file))))
            {
                if (!seen.Add(m.Groups[1].Value) || lib.FindEvent(m.Groups[1].Value) is not { } ev) continue;
                voices++;
                if (lib.Fev.Defs[ev.Defs[0]].Entries.Any(e => e.IsSilence)) silent.Add(m.Groups[1].Value);
            }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {voices} talk voices, may be silent: {string.Join(" ", silent)}");
        Assert.That(voices, Is.GreaterThan(100));
        Assert.That(silent, Is.EquivalentTo(new[] { "ko/Monster/60000453", "ko/Monster/60000455", "ko/Monster/60000457", "ko/Monster/60000529" }).IgnoreCase);
    }
}
