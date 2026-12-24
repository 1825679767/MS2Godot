using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// What a play of each event picks: a wave of its sound definition or its silence, by the definition's play mode, as FMOD's
/// event system does (fmod_event64 0x1800463d0). Every event of the data is played against <see cref="Fmod"/>, the rule
/// written down here a second time from the client's own code, and some against the numbers of the client's own library
/// playing the client's own project.
/// </summary>
[NonParallelizable]
[DataFixture]
public class EventWaveWeightTests
{
    const string Voice = "MS2Sound/Sound/Voice/ko/Normal/";

    /// <summary>The rule, step by step over the raw entries: rand() (0..32767) modulo the weights' sum, then the two repeat
    /// checks (mode bit 0: a wave may follow itself, bit 1: a silence may follow a silence).</summary>
    sealed class Fmod(int mode, (bool Silent, int Weight)[] entries, Random rng)
    {
        int last = -1;
        public int Next()
        {
            if (entries.Length == 1) return 0;
            if ((mode & 12) == 8) return last = (mode & 1) == 1 ? (last + 1) % entries.Length : 0;
            int sum = entries.Sum(e => e.Weight);
            int roll = rng.Next(0, 32768) % sum;
            int pick = 0;
            for (int below = entries[0].Weight; roll >= below; below += entries[pick].Weight) pick++;
            if (!entries[pick].Silent && pick == last && (mode & 1) == 0) pick = (pick + 1) % entries.Length;
            else if (entries[pick].Silent && last >= 0 && entries[last].Silent && (mode & 2) == 0)
                do pick = (pick + 1) % entries.Length; while (entries[pick].Silent);
            return last = pick;
        }
    }

    /// <summary>The events with more than one entry in their first definition, one per definition.</summary>
    static List<(string Path, SoundDef Def)> Choosing(SoundLibrary lib)
    {
        var seen = new HashSet<int>();
        return lib.Fev.AllEvents.Where(e => e.Defs.Length > 0 && lib.Fev.Defs[e.Defs[0]].Entries.Length > 1 && seen.Add(e.Defs[0]))
            .Select(e => (e.FullPath, lib.Fev.Defs[e.Defs[0]])).ToList();
    }

    [Test]
    [GameData]
    public void EveryEventPicksItsWavesAndItsSilenceAsFmodDoes()
    {
        var lib = AudioData.Library();
        var problems = new List<string>();
        int events = 0, silent = 0;
        foreach (var (path, def) in Choosing(lib))
        {
            var waves = lib.ResolveEventClips(path);
            if (waves == null || (def.Properties.PlayMode & 12) is 4 or 12) continue;
            events++;
            // the waves' places among the entries: the picks are counted by entry, the silences together
            var places = def.Entries.Select((e, i) => (e, i)).Where(p => p.e.Kind == 0).Select(p => p.i).ToArray();
            var entries = def.Entries.Select(e => (e.Kind == 2, e.Weight)).ToArray();
            bool speaksAlways = !entries.Any(e => e.Item1);
            if (!speaksAlways) silent++;
            // a wave of one play in 140 comes twice in a row in none of 3000 plays of one run and in two of another
            const int plays = 3000, Rare = 12;
            var got = new int[entries.Length + 1];
            var want = new int[entries.Length + 1];
            var theirs = new Fmod(def.Properties.PlayMode, entries, new Random(12));
            var rng = new Random(21);
            int before = -2, wavePairs = 0, silencePairs = 0, theirWavePairs = 0, theirSilencePairs = 0, theirBefore = -2;
            for (int i = 0; i < plays; i++)
            {
                int wave = lib.Pick(path, rng).Wave;
                int entry = wave < 0 ? entries.Length : places[wave];
                got[entry]++;
                if (entry == before) { if (wave < 0) silencePairs++; else wavePairs++; }
                before = entry;
                int their = theirs.Next();
                their = entries[their].Item1 ? entries.Length : their;
                want[their]++;
                if (their == theirBefore) { if (their == entries.Length) theirSilencePairs++; else theirWavePairs++; }
                theirBefore = their;
            }
            for (int k = 0; k <= entries.Length; k++)
                if (Math.Abs(got[k] - want[k]) > 0.055 * plays) problems.Add($"{path}: entry {k} {got[k]} of {plays}, FMOD {want[k]}");
            if (Math.Abs(wavePairs - theirWavePairs) > 0.06 * plays || wavePairs == 0 != (theirWavePairs == 0) && Math.Max(wavePairs, theirWavePairs) > Rare)
                problems.Add($"{path}: {wavePairs} waves twice in a row, FMOD {theirWavePairs}");
            if (Math.Abs(silencePairs - theirSilencePairs) > 0.06 * plays || silencePairs == 0 != (theirSilencePairs == 0) && Math.Max(silencePairs, theirSilencePairs) > Rare)
                problems.Add($"{path}: {silencePairs} silences twice in a row, FMOD {theirSilencePairs}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {events} definitions with a choice, {silent} of them with a silence, {problems.Count} problems");
        Assert.That(silent, Is.GreaterThan(500), "the definitions that may say nothing");
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(30)));
    }

    /// <summary>The shares of silence the client's own fmod_event64.dll gave over 2000 to 9000 starts of each (the weights alone
    /// would give .40, .70, .70, .70), and whether it ever said nothing twice in a row.</summary>
    [TestCase("Male/90180014", 1, 0.39, false)]
    [TestCase("Male/90000071", 2, 0.556, true)]
    [TestCase("Female/91000069", 2, 0.558, true)]
    [TestCase("Male/90120015", 3, 0.627, true)]
    [GameData]
    public void TheShareOfSilenceIsTheClientLibrarys(string name, int mode, double share, bool twice)
    {
        var lib = AudioData.Library();
        var def = lib.Fev.Defs[lib.FindEvent(Voice + name).Defs[0]];
        Assert.That(def.Properties.PlayMode, Is.EqualTo(mode));
        var rng = new Random(3);
        int nothing = 0, pairs = 0;
        bool before = false;
        const int plays = 20000;
        for (int i = 0; i < plays; i++)
        {
            bool silence = lib.ResolveEvent(Voice + name, rng) == null;
            if (silence) nothing++;
            if (silence && before) pairs++;
            before = silence;
        }
        Assert.That(nothing / (double)plays, Is.EqualTo(share).Within(0.02));
        Assert.That(pairs > 0, Is.EqualTo(twice), "a silence after a silence");
    }

    /// <summary>A silence is told from an event with no sound: the event is found, the play takes nothing.</summary>
    [Test]
    [GameData]
    public void APickedSilenceIsNotAMissingEvent()
    {
        var lib = AudioData.Library();
        var rng = new Random(4);
        int nothing = 0;
        for (int i = 0; i < 200; i++) if (lib.ResolveEvent(Voice + "Male/90120015", rng) == null) nothing++;
        Assert.That(nothing, Is.InRange(80, 170));
        Assert.That(lib.FindEvent(Voice + "Male/90120015"), Is.Not.Null);
        Assert.That(lib.FindEvent("no/such/event"), Is.Null);
        Assert.That(lib.ResolveEvent("no/such/event"), Is.Null);
        Assert.That(lib.Pick("no/such/event"), Is.EqualTo(SoundPick.Nothing));
    }

    /// <summary>A shuffled definition plays every entry once before any comes again, and a new round does not begin with the
    /// entry that ended the last.</summary>
    [Test]
    [GameData]
    public void ShuffledSoundsPlayInRounds()
    {
        var lib = AudioData.Library();
        var shuffled = Choosing(lib).Where(c => (c.Def.Properties.PlayMode & 12) == 4 && lib.FindEvent(c.Path) != null).ToList();
        Assert.That(shuffled.Select(s => s.Path[(s.Path.LastIndexOf('/') + 1)..]), Is.EquivalentTo(new[] { "90000037", "90000058" }));
        foreach (var (path, def) in shuffled)
        {
            int n = def.Entries.Length;
            var rng = new Random(6);
            for (int i = 0; i < n - 1; i++) lib.Pick(path, rng);   // the first round starts at its second entry
            int last = -5;
            for (int round = 0; round < 300; round++)
            {
                var picks = Enumerable.Range(0, n).Select(_ => lib.Pick(path, rng).Wave).ToList();
                Assert.That(picks, Is.Unique, $"{path} round {round}");
                Assert.That(picks[0], Is.Not.EqualTo(last), $"{path} round {round}");
                last = picks[^1];
            }
        }
    }

    /// <summary>In order: a definition that keeps its position goes on where it was, another begins again at each play.</summary>
    [Test]
    [GameData]
    public void OrderedSoundsPlayInOrder()
    {
        var lib = AudioData.Library();
        int keeps = 0, starts = 0;
        foreach (var (path, def) in Choosing(lib).Where(c => (c.Def.Properties.PlayMode & 12) == 8))
        {
            if (lib.FindEvent(path) == null) continue;
            bool goesOn = (def.Properties.PlayMode & 1) != 0;
            if (goesOn) keeps++; else starts++;
            int n = def.Entries.Length;
            for (int i = 0; i < 2 * n + 1; i++) Assert.That(lib.Pick(path).Wave, Is.EqualTo(goesOn ? i % n : 0), $"{path} play {i}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: in order {keeps} going on, {starts} from the start");
        Assert.That((keeps > 0, starts > 0), Is.EqualTo((true, true)));
    }

    /// <summary>A play of an event already found makes its clip only, and a kept clip's pick nothing.</summary>
    [Test]
    [GameData]
    public void APickAllocatesNothing()
    {
        var lib = AudioData.Library();
        var paths = Choosing(lib).Select(c => c.Path).Where(p => lib.FindEvent(p) != null).Take(400).ToList();
        foreach (var p in paths) lib.Pick(p);
        long bytes = AllocatedBytes.LeastOf(5, () => { foreach (var p in paths) lib.Pick(p); });
        Assert.That(bytes, Is.Zero);
    }
}
