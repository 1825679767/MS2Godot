using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CNifEffect fade-out (vfunc_6 @0x14154af40, vfunc_9 @0x14154a7e0, nifeffectparam.cpp:808-830, :899-918),
/// stop survival for notForceStop (vfunc_5 @0x14154aef0, vfunc_11 @0x14154b1b0, :888-893, :946-966),
/// and CRegionSkillObject::Init's optimizer m_bLocal gate (regionskillobject.cpp:104, optimizer.cpp:559-573).
/// </summary>
[DataFixture]
public class NifEffectFadeTests
{
    [Test]
    public void FadeRampsLinearlyToZeroAndFinishes()
    {
        NifEffectFade f = default;
        Assert.That(f.Active, Is.False);
        Assert.That(f.Scale, Is.EqualTo(1f));
        Assert.That(f.Step(0.1f), Is.False);
        Assert.That(f.Scale, Is.EqualTo(1f));

        f.Start(0.5f, offFadeOut: false);
        Assert.That(f.Active, Is.True);
        Assert.That(f.Scale, Is.EqualTo(1f));

        Assert.That(f.Step(0.125f), Is.False);
        Assert.That(f.Scale, Is.EqualTo(0.75f).Within(1e-5f));

        Assert.That(f.Step(0.125f), Is.False);
        Assert.That(f.Scale, Is.EqualTo(0.5f).Within(1e-5f));

        Assert.That(f.Step(0.2f), Is.False);
        Assert.That(f.Scale, Is.EqualTo(0.1f).Within(1e-5f));

        Assert.That(f.Step(0.05f), Is.True);
        Assert.That(f.Scale, Is.EqualTo(0f));

        f.Reset();
        Assert.That(f.Active, Is.False);
        Assert.That(f.Scale, Is.EqualTo(1f));
    }

    [Test]
    public void OffFadeOutIgnoresFadeAndZeroDurationEndsImmediately()
    {
        NifEffectFade ignored = default;
        ignored.Start(0.5f, offFadeOut: true);
        Assert.That(ignored.Active, Is.False);
        Assert.That(ignored.Scale, Is.EqualTo(1f));
        Assert.That(ignored.Step(10f), Is.False);

        NifEffectFade instant = default;
        instant.Start(0f, offFadeOut: false);
        Assert.That(instant.Active, Is.True);
        Assert.That(instant.Scale, Is.EqualTo(0f));
        Assert.That(instant.Step(0.016f), Is.True);
    }

    [Test]
    public void NotForceStopSurvivesOnlyWhenNotLoopingAndDetachesOnlyAttachTypeOne()
    {
        Assert.That(NifEffectFade.SurvivesStop(notForceStop: true, loop: false), Is.True);
        Assert.That(NifEffectFade.SurvivesStop(notForceStop: true, loop: true), Is.False);
        Assert.That(NifEffectFade.SurvivesStop(notForceStop: false, loop: false), Is.False);
        Assert.That(NifEffectFade.SurvivesStop(notForceStop: false, loop: true), Is.False);

        Assert.That(NifEffectFade.DetachesOnStop(0), Is.False);
        Assert.That(NifEffectFade.DetachesOnStop(1), Is.True);
        Assert.That(NifEffectFade.DetachesOnStop(2), Is.False);
        Assert.That(NifEffectFade.DetachesOnStop(3), Is.False);
        Assert.That(NifEffectFade.DetachesOnStop(4), Is.False);
    }

    [Test]
    public void EffectTableParsesNotForceStopAndOffFadeOutOnNifPartsOnly()
    {
        var doc = XDocument.Parse("""
            <ms2>
              <effect type="nif" filePath="a.nif" duration="1.0" notForceStop="1" offFadeOut="1" />
              <effect type="nif" filePath="b.nif" duration="1.0" notForceStop="true" offFadeOut="false" />
              <effect type="nif" filePath="c.nif" duration="1.0" />
              <effect type="soundEvent" group="g" event="e" notForceStop="1" offFadeOut="1" />
            </ms2>
            """);
        var parts = EffectTable.Parse(doc);
        Assert.That(parts, Has.Count.EqualTo(4));
        Assert.That((parts[0].NotForceStop, parts[0].OffFadeOut), Is.EqualTo((true, true)));
        Assert.That((parts[1].NotForceStop, parts[1].OffFadeOut), Is.EqualTo((true, false)));
        Assert.That((parts[2].NotForceStop, parts[2].OffFadeOut), Is.EqualTo((false, false)));
        Assert.That((parts[3].NotForceStop, parts[3].OffFadeOut), Is.EqualTo((false, false)));
    }

    static float RunFades(int casts)
    {
        float sum = 0f;
        for (int cast = 0; cast < casts; cast++)
        {
            NifEffectFade f = default;
            f.Start(0.3f, false);
            for (int frame = 0; frame < 30; frame++)
            {
                sum += f.Scale;
                if (f.Step(0.016f)) break;
            }
            f.Reset();
        }
        return sum;
    }

    [Test]
    public void FadeStepAllocatesZeroBytes()
    {
        float warm = RunFades(100);
        _ = GC.GetAllocatedBytesForCurrentThread();

        long before = GC.GetAllocatedBytesForCurrentThread();
        float sum = RunFades(100);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.That(sum, Is.EqualTo(warm));
        Assert.That(after - before, Is.EqualTo(0), "NifEffectFade must allocate 0 B across 100 fades");
    }

    sealed class OptFx : IRegionSkillEffects
    {
        public readonly List<string> Log = new();
        public readonly HashSet<int> Hidden = new();
        int next = 1;
        public bool Has(string effect) => !string.IsNullOrEmpty(effect);
        public bool OptimalHidden(int objectId) => Hidden.Contains(objectId);
        public int Spawn(string effect, Xform at, bool always, int randomIndex) { Log.Add("spawn " + effect); return next++; }
        public void Insert(string effect, Xform at, bool always, int randomIndex) => Log.Add("insert " + effect);
        public void FadeOut(int handle, float seconds) => Log.Add($"fade {handle} {seconds}");
    }

    [Test]
    public void OptimizerHideGatesRegionSkillLocalFlag()
    {
        var fx = new OptFx();
        fx.Hidden.Add(42);
        var pts = new[] { new Vec3(0, 0, 0) };
        var attr = new SkillMotion { MotionEffect = "a.xml", LoopEffect = "loop.xml", SplashInvokeEffect = "hit.xml" };

        var hidden = RegionSkillObject.Init(1, 42, pts, attr, 0, 0, 0, !fx.OptimalHidden(42), 0, fx);
        Assert.That(hidden.Local, Is.False);
        Assert.That(hidden.Effects, Is.Empty);
        Assert.That(fx.Log, Is.Empty);

        var visible = RegionSkillObject.Init(2, 99, pts, attr, 0, 0, 0, !fx.OptimalHidden(99), 0, fx);
        Assert.That(visible.Local, Is.True);
        Assert.That(visible.Effects, Has.Count.EqualTo(2));
        Assert.That(fx.Log, Is.EqualTo(new[] { "spawn a.xml", "spawn loop.xml" }));
    }

    /// <summary>Whole-list sweep of every effect XML in the data set (KMS and GMS2): counts nif parts with
    /// notForceStop and offFadeOut.</summary>
    [Test, GameData]
    public void SweepNotForceStopAndOffFadeOutAcrossAllEffectXmls()
    {
        var packs = PackSet.Shared(DataSets.Dir());
        var effects = EffectTable.For(packs);
        int files = 0, nifParts = 0, nfsTotal = 0, nfsNonLoop = 0, nfsLoop = 0, nfsAttach1 = 0, nfsEffectObj = 0;
        int offFadeTotal = 0, offFadeNonLoop = 0, offFadeLoop = 0;
        string sampleNfs = null, sampleNfsAttach1 = null, sampleOffFade = null;

        foreach (var entry in packs.List("Xml")
                     .Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            files++;
            string rel = entry["effect/".Length..];
            var parts = effects.Get(rel);
            if (parts == null) continue;
            foreach (var p in parts)
            {
                if (!string.Equals(p.Type, "nif", StringComparison.OrdinalIgnoreCase)) continue;
                nifParts++;
                if (p.NotForceStop)
                {
                    nfsTotal++;
                    if (p.Loop) nfsLoop++;
                    else
                    {
                        nfsNonLoop++;
                        sampleNfs ??= $"{rel} (dur={p.Duration}, attach={p.AttachKind}, file={p.FilePath})";
                        if (p.AttachKind == 1)
                        {
                            nfsAttach1++;
                            sampleNfsAttach1 ??= $"{rel} (dur={p.Duration}, file={p.FilePath})";
                        }
                    }
                    if (!string.IsNullOrEmpty(p.EffectObjectKfm)) nfsEffectObj++;
                }
                if (p.OffFadeOut)
                {
                    offFadeTotal++;
                    if (p.Loop) offFadeLoop++; else offFadeNonLoop++;
                    sampleOffFade ??= $"{rel} (dur={p.Duration}, loop={p.Loop}, file={p.FilePath})";
                }
            }
        }

        TestContext.Out.WriteLine($"{DataSets.Var}: {files} effect xmls, {nifParts} nif parts; " +
            $"notForceStop={nfsTotal} (nonLoop={nfsNonLoop}, loop={nfsLoop}, attach1={nfsAttach1}, effectObj={nfsEffectObj}); " +
            $"offFadeOut={offFadeTotal} (nonLoop={offFadeNonLoop}, loop={offFadeLoop})");
        TestContext.Out.WriteLine($"  sample notForceStop: {sampleNfs}");
        TestContext.Out.WriteLine($"  sample notForceStop attach1: {sampleNfsAttach1}");
        TestContext.Out.WriteLine($"  sample offFadeOut: {sampleOffFade}");

        Assert.That(files, Is.GreaterThan(0));
        Assert.That(nfsNonLoop, Is.GreaterThan(0), "expected non-looping notForceStop nif parts in game data");
    }

    /// <summary>Whole-list sweep of every region skill (KMS and GMS2) under optimizer hide: hidden owners spawn
    /// motion effects only when IgnoreOptimalHideCastEffect is set, never loop effects.</summary>
    [Test, GameData]
    public void SweepRegionSkillsUnderOptimizerHide()
    {
        var packs = PackSet.Shared(DataSets.Dir());
        var skills = new SkillTable(packs);
        var effects = EffectTable.For(packs);
        var pts = new[] { new Vec3(0, 0, 0) };
        int total = 0, hiddenSuppressedMotion = 0, hiddenAllowedByIgnore = 0, hiddenSuppressedLoop = 0;

        foreach (int id in skills.Ids.Order())
            foreach (var row in skills.Levels(id))
            {
                var a = skills.RegionMotion(id, row.Level);
                if (a == null) continue;
                bool hasMotion = !string.IsNullOrEmpty(a.MotionEffect) && effects.Get(a.MotionEffect) != null;
                bool hasLoop = !string.IsNullOrEmpty(a.LoopEffect) && effects.Get(a.LoopEffect) != null;
                if (!hasMotion && !hasLoop) continue;
                total++;

                var fx = new OptFx();
                fx.Hidden.Add(7);
                var o = RegionSkillObject.Init(id, 7, pts, a, 0, 0, 0, !fx.OptimalHidden(7), 0, fx);
                Assert.That(o.Local, Is.False);
                Assert.That(o.LoopEffects, Is.Empty, $"skill {id}/{row.Level}: hidden owner must never spawn loopEffect");
                if (hasLoop) hiddenSuppressedLoop++;

                int wantMotion = hasMotion && a.IgnoreOptimalHideCastEffect && !a.SplashCastEffectStartDelay ? 1 : 0;
                Assert.That(o.Effects.Count, Is.EqualTo(wantMotion), $"skill {id}/{row.Level}: unexpected motion spawn for hidden owner");
                if (hasMotion && !a.SplashCastEffectStartDelay)
                {
                    if (a.IgnoreOptimalHideCastEffect) hiddenAllowedByIgnore++;
                    else hiddenSuppressedMotion++;
                }
            }

        TestContext.Out.WriteLine($"{DataSets.Var}: {total} region skill levels swept under optimizer hide; " +
            $"suppressedMotion={hiddenSuppressedMotion}, allowedByIgnore={hiddenAllowedByIgnore}, suppressedLoop={hiddenSuppressedLoop}");
        Assert.That(total, Is.GreaterThan(0));
        Assert.That(hiddenSuppressedMotion, Is.GreaterThan(0));
    }
}
