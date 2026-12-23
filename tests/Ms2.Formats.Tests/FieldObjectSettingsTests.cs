using System.Globalization;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The per-entity settings of placed objects over every map: the strength an object fades to in front of the
/// camera.
/// </summary>
[DataFixture]
public class FieldObjectSettingsTests
{
    sealed class Sweep
    {
        public int Entities;
        public readonly SortedDictionary<string, int> Fade = new(StringComparer.Ordinal);
        public readonly List<string> Wrong = new();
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
}
