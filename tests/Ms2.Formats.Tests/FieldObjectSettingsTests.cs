using System.Globalization;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The per-entity settings of placed objects over every map: the actors that stand still in one frame, and
/// the strength an object fades to in front of the camera.
/// </summary>
[DataFixture]
public class FieldObjectSettingsTests
{
    sealed class Sweep
    {
        public int Entities;
        public readonly SortedDictionary<string, int> Fade = new(StringComparer.Ordinal);
        public readonly List<string> Wrong = new();
        public readonly List<(string Map, FieldEntity E)> Paused = new();
    }

    static readonly PerDataSet<Sweep> swept = new();

    static Sweep All() => swept.Value ??= Read();

    static Sweep Read()
    {
        var (packs, _) = NifEnv.Open();
        using var __ = packs;
        var flats = new FlatLibrary(packs);
        var s = new Sweep();
        static void Add(IDictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int n) ? n + 1 : 1;
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            if (!SweepMap.TryLoad(packs, flats, name, out var map)) continue;
            foreach (var e in map.Entities)
            {
                s.Entities++;
                string raw = e.Get("TransparencyFadeOutAlpha");
                float want = string.IsNullOrEmpty(raw) ? 0.3f : float.Parse(raw, CultureInfo.InvariantCulture);
                if (e.FadeOutAlpha != want) s.Wrong.Add($"{name} {e.Name}: {raw} read as {e.FadeOutAlpha}");
                if (want != 0.3f) Add(s.Fade, want.ToString(CultureInfo.InvariantCulture));
                if (e.PausesActor) s.Paused.Add((name, e));
            }
        }
        return s;
    }

    [Test] [GameData]
    public void EveryObjectFadesToItsOwnStrength()
    {
        var s = All();
        TestContext.Progress.WriteLine($"{DataSets.Name}: {s.Entities} entities, fade {string.Join(", ", s.Fade.Select(k => k.Key + " x" + k.Value))}");
        Assert.That(s.Wrong, Is.Empty);
        // the whole list of strengths the maps use; 0 and 0.0001 leave nothing to draw, every other one does
        Assert.That(s.Fade.Keys, Is.EquivalentTo(new[] { "0", "0.0001", "0.1", "0.2", "0.5", "0.6", "0.7", "1" }));
        Assert.That(s.Fade.Values.Sum(), Is.GreaterThan(30000));
        Assert.That(s.Fade["0"], Is.GreaterThan(2000));
        Assert.That(s.Fade["0.7"], Is.GreaterThan(6000));
    }

    [Test] [GameData]
    public void EveryPausedActorHasItsFrameAndItsIce()
    {
        var s = All();
        Assert.That(s.Paused, Has.Count.EqualTo(61));
        var maps = s.Paused.GroupBy(p => p.Map.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
        Assert.That(maps, Is.EquivalentTo(new Dictionary<string, int>
        {
            ["02010052_bf"] = 21, ["02000353_bf"] = 19, ["52010029_qd"] = 9, ["50000006_dl"] = 6, ["02000344_bf"] = 4, ["02000085_bf"] = 1, ["02000093_bf"] = 1,
        }));
        Assert.That(s.Paused.Where(p => p.E.PauseTime < 0), Is.Empty);
        Assert.That(s.Paused.Where(p => p.Map.StartsWith("50000006", StringComparison.Ordinal)).Select(p => p.E.PauseTime).Distinct(), Is.EquivalentTo(new[] { 1200f, 1600f }));
        // one effect in the data, and only of the two kinds of part the actors' ice is made of
        var (packs, _) = NifEnv.Open();
        using var __ = packs;
        var fx = s.Paused.Select(p => p.E.PauseEffect).Where(x => x != null).Select(x => x.ToLowerInvariant()).Distinct().ToList();
        Assert.That(fx, Is.EqualTo(new[] { "bg/common/eff_ice.xml" }));
        var parts = new EffectTable(packs).Get(s.Paused.First(p => p.E.PauseEffect != null).E.PauseEffect);
        Assert.That(parts, Is.Not.Null.And.Not.Empty);
        Assert.That(parts.Select(p => p.TypeId).Distinct(), Is.EquivalentTo(new[] { EffectSkipTable.TypeChaosLight, EffectSkipTable.TypeTextureOverride }));
        Assert.That(s.Paused.Where(p => p.Map.StartsWith("52010029", StringComparison.Ordinal)).Select(p => p.E.PauseEffect), Is.All.Null);
    }

    [TestCase(0.5, 2.0, KfCycle.Run.Loop, 0.5)]
    [TestCase(1200, 7.0, KfCycle.Run.Loop, 3.0)]
    [TestCase(5, 2.0, KfCycle.Run.Clamp, 2.0)]
    [TestCase(-1, 2.0, KfCycle.Run.Clamp, 0.0)]
    [TestCase(3, 2.0, KfCycle.Run.BackAndForth, 1.0)]
    [TestCase(5, 2.0, KfCycle.Run.BackAndForth, 1.0)]
    [TestCase(1, 0.0, KfCycle.Run.Loop, 0.0)]
    public void TheFrameAPausedActorStandsIn(double time, double length, KfCycle.Run run, double at) =>
        Assert.That(KfCycle.TimeAt(time, length, run), Is.EqualTo(at).Within(1e-9));
}
