using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A nif part's bipedLoop (CNifEffectParam::vfunc_1, nifeffectparam.cpp:375; CNifEffect::vfunc_9 @0x14154a7e0, :831-843):
/// which parts have it, and the clip of a nif whose controllers all start again each period.</summary>
[DataFixture]
public class EffectBipedLoopTests
{
    const string Archive = "Resource/Model/Effect";

    static List<(string Xml, EffectPart Part)> Rows(PackSet packs)
    {
        var rows = new List<(string, EffectPart)>();
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            foreach (var p in list) if (p.BipedLoop) rows.Add((entry["effect/".Length..], p));
        }
        return rows;
    }

    [Test]
    public void OnlyALoopingPartWithADurationHasAPeriod()
    {
        Assert.That(new EffectPart { BipedLoop = true, Loop = true, Duration = 2.8f }.LoopPeriod, Is.EqualTo(2.8f));
        Assert.That(new EffectPart { BipedLoop = true, Duration = 2.8f }.LoopPeriod, Is.Zero, "it ends with its first period");
        Assert.That(new EffectPart { BipedLoop = true, Loop = true }.LoopPeriod, Is.Zero);
        Assert.That(new EffectPart { Loop = true, Duration = 2.8f }.LoopPeriod, Is.Zero);
    }

    /// <summary>Every bipedLoop part loops with a duration. In the clip of its period each controller runs its own time from 0:
    /// a node that moves in the first round moves again in the next, also one whose last key is before the period's end.</summary>
    [GameData]
    [DataCase("MS2_DATA", 90, 55)]
    [DataCase("MS2_GMS2_DATA", 55, 35)]
    public void EveryPartStartsAgainEachPeriod(string env, int atLeast, int moving)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var rows = Rows(packs);
        int clips = 0, held = 0, cut = 0;
        var seen = new HashSet<(string, float)>();
        foreach (var (xml, p) in rows)
        {
            Assert.That(p.LoopPeriod, Is.EqualTo(p.Duration).And.GreaterThan(0), xml);
            if (string.IsNullOrEmpty(p.FilePath)) continue;      // an effect object's part (Vision Torrent's keep)
            string entry = p.FilePath.Replace('\\', '/').ToLowerInvariant();
            if (!seen.Add((entry, p.LoopPeriod)) || !packs.Exists(Archive, entry)) continue;
            var nif = NifFile.Load(spec, packs.Read(Archive, entry));
            var once = KfAnimation.FromControllers(nif);
            var loop = KfAnimation.FromControllers(nif, period: p.LoopPeriod);
            if (once == null) { Assert.That(loop, Is.Null, entry); continue; }
            clips++;
            Assert.That((loop.Duration, loop.Cycle), Is.EqualTo(((double)p.LoopPeriod, 0)), entry);
            Assert.That(loop.Channels.Keys, Is.EquivalentTo(once.Channels.Keys), entry);
            var ctls = nif.Blocks.Where(c => c.Type == "NiTransformController" && c.Has("Target") && c.Int("Target") >= 0)
                .GroupBy(c => nif.NodeName((int)c.Int("Target")) ?? "").ToDictionary(g => g.Key, g => TimeCtl.Of(g.Last()));
            if (ctls.Values.Any(c => c.Cycle == 2 && c.Stop < p.LoopPeriod - 0.01)) held++;
            if (ctls.Values.Any(c => c.Stop > p.LoopPeriod + 0.01)) cut++;
            foreach (var (node, ch) in loop.Channels)
            {
                var tc = ctls[node];
                if (tc.Freq <= 0) tc.Freq = 1;
                var own = once.Channels[node];
                // a clamped controller's first round is the nif's own (whose clip starts with its earliest controller)
                if (tc.Cycle != 2 || ch.T == null || ctls.Values.Any(c => c.Start != 0)) continue;
                for (int i = 0; i < 8; i++)
                {
                    double u = p.LoopPeriod * i / 8;
                    var off = ch.T(u) - own.T(u);
                    if (off.X * off.X + off.Y * off.Y + off.Z * off.Z > 1e-4) Assert.Fail($"{entry} {node} at {u:0.###}: {ch.T(u)}, the nif has {own.T(u)}");
                }
            }
        }
        TestContext.Out.WriteLine($"{env}: {rows.Count} bipedLoop parts, {clips} nif and period pairs with moving nodes, {held} with a clamped controller that ends before the period, {cut} with one that runs past it");
        Assert.That(rows, Has.Count.GreaterThanOrEqualTo(atLeast));
        Assert.That(clips, Is.GreaterThanOrEqualTo(moving));
        Assert.That(held, Is.GreaterThan(0));
    }

    /// <summary>The body animations that play with a bipedLoop effect (a face emotion's first animation and its effect files, a
    /// glide row's idle and run ones): over five rounds of the body the effect's period drifts by five times their difference.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheirPeriodIsTheBodysAnimation(string env)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var rows = Rows(packs).GroupBy(r => r.Xml).ToDictionary(g => g.Key, g => g.Select(r => r.Part.LoopPeriod).Distinct().ToArray());
        var pairs = new HashSet<(string Anim, string Effect)>();
        void Pair(string anim, string file)
        {
            string fx = (file ?? "").Replace('\\', '/').ToLowerInvariant();
            if (!string.IsNullOrEmpty(anim) && rows.ContainsKey(fx)) pairs.Add((anim, fx));
        }
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("emotion/common/", StringComparison.Ordinal)))
            foreach (var d in PackXml.Parse(packs.Read("Xml", entry)).Descendants("emotion").Select(e => EmotionData.Read(packs, e)).Where(d => d != null))
                foreach (var file in d.Effects) Pair(d.Animation(0), file);
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("table/", StringComparison.Ordinal) && e.EndsWith("/glidedata.xml", StringComparison.Ordinal)))
            foreach (var g in PackXml.Parse(packs.Read("Xml", entry)).Descendants("glide"))
            {
                Pair((string)g.Attribute("aniIdle"), (string)g.Attribute("effectIdle"));
                Pair((string)g.Attribute("aniRun"), (string)g.Attribute("effectRun"));
            }
        const string Character = "Resource/Model/Character";
        var drift = new List<(double, string)>();
        foreach (var body in new[] { "female", "male" })
        {
            var kfm = KfmFile.Load(packs, Character, $"{body}/{body}.kfm");
            foreach (var (anim, fx) in pairs)
            {
                if (kfm.ByName(anim) is not { } s) continue;
                string entry = KfmFile.Resolve($"{body}/{body}.kfm", s.KfPath);
                if (!packs.Exists(Character, entry)) continue;
                double len = KfAnimation.Load(NifFile.Load(spec, packs.Read(Character, entry)), s.Name).Duration;
                foreach (float p in rows[fx]) drift.Add((5 * Math.Abs(p - len), $"{body} {anim} {len:0.###} s, {fx} {p:0.###} s"));
            }
        }
        foreach (var (d, what) in drift.OrderByDescending(x => x.Item1)) TestContext.Out.WriteLine($"{env}: {d:0.###} s apart after 5 rounds: {what}");
        Assert.That(drift, Has.Count.GreaterThan(20));
        Assert.That(drift.Count(x => x.Item1 < 0.05), Is.GreaterThan(drift.Count / 2), "most periods are the body's own length");
    }
}
