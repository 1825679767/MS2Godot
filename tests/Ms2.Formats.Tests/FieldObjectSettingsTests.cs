using System.Globalization;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The per-entity settings of placed objects over every map: the actors that stand still in one frame, the strength an object
/// fades to in front of the camera, the distance an effect is shown to, and the models whose controllers all loop.
/// </summary>
[DataFixture]
public class FieldObjectSettingsTests
{
    sealed class Sweep
    {
        public int Entities;
        public readonly SortedDictionary<string, int> Fade = new(StringComparer.Ordinal), Clip = new(StringComparer.Ordinal);
        public readonly List<string> Wrong = new();
        public readonly List<(string Map, FieldEntity E)> Paused = new(), Biped = new();
        public readonly Dictionary<string, int> ClipByMap = new();
        public readonly Dictionary<string, FieldEntity> ClipModels = new(StringComparer.OrdinalIgnoreCase);
        public int ClipHiddenAtLoad;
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
                if (e.LoopsControllers) s.Biped.Add((name, e));
                if (e.HasMixin("EffectMesh") && e.Number("ClippingDistance") != 0 && !e.Bool("IsVisible", true)) s.ClipHiddenAtLoad++;
                if (e.ClippingDistance is var d && d != 0)
                {
                    Add(s.Clip, d.ToString(CultureInfo.InvariantCulture));
                    Add(s.ClipByMap, name);
                    if (e.Get("NifAsset") is { } llid) s.ClipModels.TryAdd(llid, e);
                }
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

    [Test] [GameData]
    public void TheEffectsShownUpToADistance()
    {
        var s = All();
        TestContext.Progress.WriteLine($"{DataSets.Name}: distance {string.Join(", ", s.Clip.Select(k => k.Key + " x" + k.Value))}; {s.ClipHiddenAtLoad} hidden at the load; "
            + string.Join(", ", s.ClipByMap.OrderByDescending(m => m.Value).Take(8).Select(m => m.Key + " x" + m.Value)));
        Assert.That(s.Clip.Values.Sum(), Is.GreaterThan(3000));
        Assert.That(s.Clip["3000"], Is.GreaterThan(s.Clip.Values.Sum() * 9 / 10));
        Assert.That(s.Clip.Keys.Select(k => float.Parse(k, CultureInfo.InvariantCulture)), Is.All.GreaterThanOrEqualTo(3000f));
        Assert.That(s.ClipHiddenAtLoad, Is.GreaterThan(0));   // not under the rule: the list is made of what shows at the load
        // each is drawn by one of the two kinds of node the rule switches: an effect scene, or a model that moves itself
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var assets = AssetIndex.For(packs);
        var left = new List<string>();
        foreach (var (llid, e) in s.ClipModels)
        {
            var (a, en) = assets.Resolve(llid);
            if (a == null || en == null || !packs.Exists(a, en)) continue;   // no such model in the pack: nothing is drawn
            var nif = NifFile.Load(spec, packs.Read(a, en));
            var md = ModelData.Load(nif);
            if (!e.IsEffectModel(a, md) && !SelfAnimation.MovesModel(KfAnimation.PropControllers(nif), md)) left.Add($"{a}/{en}");
        }
        Assert.That(left, Is.Empty);
    }

    [Test] [GameData]
    public void EveryControllerOfASupportBipedLoopModelLoops()
    {
        var s = All();
        Assert.That(s.Biped, Has.Count.GreaterThanOrEqualTo(24));
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var assets = AssetIndex.For(packs);
        int clamped = 0;
        foreach (var g in s.Biped.GroupBy(p => p.E.Get("NifAsset"), StringComparer.OrdinalIgnoreCase))
        {
            var (a, en) = assets.Resolve(g.Key);
            var nif = NifFile.Load(spec, packs.Read(a, en));
            var own = KfAnimation.PropControllers(nif);
            Assert.That(own, Is.Not.Null, en);
            var clip = own.Looping ?? own;
            Assert.That(clip.Cycle, Is.Zero, en);
            Assert.That(clip.Channels.Keys, Is.EquivalentTo(own.Channels.Keys), en);
            if (own.Looping != null)
            {
                clamped += g.Count();
                Assert.That(own.Cycle, Is.EqualTo(2), en);   // the clip any other entity with the model plays stays clamped
            }
            else   // the clip loops by another controller: the clamped ones start again with it, so each has to fill it (or hold one key)
                foreach (var b in nif.Blocks.Where(b => b.Type == "NiTransformController" && ((b.IntOr("Flags", 0) >> 1) & 3) == 2))
                {
                    double span = b.Float("Stop Time") - b.Float("Start Time");
                    Assert.That(span < 1e-4 || Math.Abs(span - own.Duration) < 1e-3, Is.True, $"{en}: {span} of {own.Duration}");
                }
        }
        Assert.That(clamped, Is.GreaterThanOrEqualTo(17));   // the cats
    }

    /// <summary>A looping clip whose controllers differ in length runs each on its own span; the one it is made from clamps.</summary>
    [Test] [GameData]
    public void ACatKeepsMovingPastItsClipsEnd()
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var assets = AssetIndex.For(packs);
        int cats = 0;
        foreach (string llid in All().Biped.Select(p => p.E.Get("NifAsset")).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (a, en) = assets.Resolve(llid);
            if (KfAnimation.PropControllers(NifFile.Load(spec, packs.Read(a, en))) is not { Looping: { } looping } own) continue;
            int still = 0, moving = 0;
            foreach (var (name, ch) in looping.Channels)
            {
                if (ch.R == null) continue;
                var clamped = own.Channels[name];
                double after = own.Duration * 2;
                if (Enumerable.Range(1, 8).All(i => Same(At(own, clamped, own.Duration * (1 + i * 0.11)), At(own, clamped, after)))) still++;
                if (Enumerable.Range(1, 8).Any(i => !Same(At(looping, ch, own.Duration * (1 + i * 0.11)), At(looping, ch, after)))) moving++;
            }
            Assert.That(still, Is.EqualTo(looping.Channels.Count(c => c.Value.R != null)), $"{en}: at rest past the end when clamped");
            Assert.That(moving, Is.GreaterThan(0), en);
            cats++;
        }
        Assert.That(cats, Is.GreaterThan(0));
        // where a player of the clip is at that time: around again in a looping one, held at the end of a clamped one
        static Quat At(KfAnimation clip, KfChannel ch, double t) => ch.R(clip.Cycle == 0 ? t % clip.Duration : Math.Min(t, clip.Duration));
        static bool Same(Quat a, Quat b) => Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W) > 1 - 1e-6;   // the keys are floats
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

    [Test]
    public void TheNearerOfTheTwoLimitsCounts()
    {
        const int Idle = 1;
        Assert.That(ClipRange.Limit(40, Idle), Is.EqualTo(3000f));
        Assert.That(ClipRange.Limit(65, Idle), Is.EqualTo(3000f));
        Assert.That(ClipRange.Limit(66, Idle), Is.EqualTo(8000f));
        Assert.That(ClipRange.Limit(40, ClipRange.GlideState), Is.EqualTo(8000f));
        static bool At(float own, float limit, float d) => ClipRange.Shown(own, limit, d * d);
        Assert.That(At(3000, 3000, 2999), Is.True);
        Assert.That(At(3000, 3000, 3000), Is.False);
        Assert.That(At(9000, 3000, 3100), Is.False);   // its own distance is longer, the general one ends first
        Assert.That(At(9000, 8000, 7900), Is.True);
        Assert.That(At(5000, 8000, 5100), Is.False);
        Assert.That(At(55000, 8000, 8100), Is.False);
    }

    /// <summary>A camera that wavers at the border: the first step out of it hides nothing yet, one well past it does, and it
    /// shows again at the border itself.</summary>
    [Test]
    public void AnObjectAtTheBorderDoesNotFlicker()
    {
        bool shown = true;
        int changes = 0;
        void Go(float d)
        {
            bool now = ClipRange.Shown(5000, ClipRange.Near, d * d, shown);
            if (now != shown) changes++;
            shown = now;
        }
        for (int i = 0; i < 200; i++) Go(3000 + (i % 2 == 0 ? 15 : -15));
        Assert.That((shown, changes), Is.EqualTo((true, 0)));
        Go(3000 + ClipRange.Margin + 1);
        Assert.That(shown, Is.False);
        for (int i = 0; i < 200; i++) Go(3000 + ClipRange.Margin + (i % 2 == 0 ? 15 : -15));
        Assert.That((shown, changes), Is.EqualTo((false, 1)));
        Go(2999);
        Assert.That(shown, Is.True);
        Assert.That(ClipRange.Shown(0, ClipRange.Near, 0, true), Is.False);
    }

    /// <summary>Numbers no map of the data has, which an edited one can: a strength outside 0 to 1 is brought into it, and an
    /// effect without a distance has the client's 8000.</summary>
    [Test]
    public void NumbersOnlyAnEditedMapHas()
    {
        static FieldEntity Of(params (string Key, string Value)[] props)
        {
            var e = new FieldEntity { Raw = new XEntity(), Flat = new FlatModel { Name = "EffectMesh" } };
            foreach (var (k, v) in props) e.Flat.Props[k] = v;
            return e;
        }
        Assert.That(Of(("TransparencyFadeOutAlpha", "3")).FadeOutAlpha, Is.EqualTo(1f));
        Assert.That(Of(("TransparencyFadeOutAlpha", "-1")).FadeOutAlpha, Is.EqualTo(0f));
        Assert.That(Of().FadeOutAlpha, Is.EqualTo(0.3f));
        Assert.That(Of().ClippingDistance, Is.EqualTo(8000f));
        Assert.That(Of(("ClippingDistance", "0")).ClippingDistance, Is.Zero);
        Assert.That(Of(("ClippingDistance", "3000")).ClippingDistance, Is.EqualTo(3000f));
        Assert.That(Of(("IsVisible", "False")).ClippingDistance, Is.Zero);
    }
}
