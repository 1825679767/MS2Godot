using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Unit tests for optional terrain-conforming enemy AoE telegraph footprints, detonation fill-ring lifecycle,
/// enemy/onGround eligibility gating, NIF base colour extraction, Experimental "Combat" option wiring, and 0 B/tick
/// allocation.
/// </summary>
public class RegionTelegraphTests
{
    [Test]
    public void FootprintFromRange_Box_MatchesCBoxCollision()
    {
        // Centered 150x150 cube (Blue Rook ball attack cube: width 150, distance 75, addY 75)
        var cube = new SkillRegionRange(1, Distance: 75f, Width: 150f, EndWidth: 0f, Height: 200f, 0f, 75f, 200f, 0f, 0f, 0f, 0f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(cube, out var fp), Is.True);
        Assert.That(fp.Shape, Is.EqualTo(RegionTelegraphShape.Box));
        Assert.That(fp.Width, Is.EqualTo(150f).Within(1e-3f));
        Assert.That(fp.Depth, Is.EqualTo(150f).Within(1e-3f));
        Assert.That(fp.CenterForwardOffset, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(fp.FromSkillRange, Is.True);

        // Forward asymmetric rectangle (width 200, distance 400, addY 100 -> depth 500, center fwd +150)
        var rect = new SkillRegionRange(1, Distance: 400f, Width: 200f, EndWidth: 0f, Height: 160f, 0f, 100f, 0f, 0f, 0f, 0f, 45f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(rect, out var fp2), Is.True);
        Assert.That(fp2.Shape, Is.EqualTo(RegionTelegraphShape.Box));
        Assert.That(fp2.Width, Is.EqualTo(200f).Within(1e-3f));
        Assert.That(fp2.Depth, Is.EqualTo(500f).Within(1e-3f));
        Assert.That(fp2.CenterForwardOffset, Is.EqualTo(150f).Within(1e-3f));
        Assert.That(fp2.YawOffsetDeg, Is.EqualTo(45f).Within(1e-3f));
    }

    [Test]
    public void FootprintFromRange_Cylinder_MatchesCCylinderCollision()
    {
        var cyl = new SkillRegionRange(2, Distance: 450f, Width: 0f, EndWidth: 0f, Height: 250f, 0f, 0f, 50f, 0f, 0f, 0f, 0f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(cyl, out var fp), Is.True);
        Assert.That(fp.Shape, Is.EqualTo(RegionTelegraphShape.Cylinder));
        Assert.That(fp.Width, Is.EqualTo(900f).Within(1e-3f));
        Assert.That(fp.Depth, Is.EqualTo(900f).Within(1e-3f));
        Assert.That(fp.CenterForwardOffset, Is.EqualTo(0f).Within(1e-3f));
    }

    [Test]
    public void FootprintFromRange_Frustum_MatchesCFrustumCollision()
    {
        var fru = new SkillRegionRange(3, Distance: 1000f, Width: 200f, EndWidth: 800f, Height: 300f, 0f, 100f, 0f, 0f, 0f, 0f, 15f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(fru, out var fp), Is.True);
        Assert.That(fp.Shape, Is.EqualTo(RegionTelegraphShape.Frustum));
        Assert.That(fp.Width, Is.EqualTo(800f).Within(1e-3f));
        Assert.That(fp.Depth, Is.EqualTo(1100f).Within(1e-3f));
        Assert.That(fp.CenterForwardOffset, Is.EqualTo(450f).Within(1e-3f));
        Assert.That(fp.NearRatio, Is.EqualTo(0.25f).Within(1e-4f));
        Assert.That(fp.FarRatio, Is.EqualTo(1.0f).Within(1e-4f));
        Assert.That(fp.YawOffsetDeg, Is.EqualTo(15f).Within(1e-3f));
    }

    [Test]
    public void FootprintFromRange_HoleCylinder_MatchesCHoleCylinderCollision()
    {
        var ring = new SkillRegionRange(4, Distance: 0f, Width: 450f, EndWidth: 600f, Height: 250f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(ring, out var fp), Is.True);
        Assert.That(fp.Shape, Is.EqualTo(RegionTelegraphShape.HoleCylinder));
        Assert.That(fp.Width, Is.EqualTo(1200f).Within(1e-3f));
        Assert.That(fp.Depth, Is.EqualTo(1200f).Within(1e-3f));
        Assert.That(fp.InnerRatio, Is.EqualTo(0.75f).Within(1e-4f));
    }

    [Test]
    public void FootprintFromNifBounds_DistinguishesSquareFromCircle()
    {
        // Square tile [-75..75, -75..75] has corner radius 75 * sqrt(2) = 106.066 -> Box
        Assert.That(RegionTelegraphFootprint.TryFromNifBounds(-75f, 75f, -75f, 75f, 106.066f, out var sq), Is.True);
        Assert.That(sq.Shape, Is.EqualTo(RegionTelegraphShape.Box));
        Assert.That(sq.Width, Is.EqualTo(150f).Within(1e-3f));
        Assert.That(sq.Depth, Is.EqualTo(150f).Within(1e-3f));
        Assert.That(sq.FromSkillRange, Is.False);

        // Circle ring [-450..450, -450..450] has maxRadius 450 -> Cylinder
        Assert.That(RegionTelegraphFootprint.TryFromNifBounds(-450f, 450f, -450f, 450f, 450f, out var circ), Is.True);
        Assert.That(circ.Shape, Is.EqualTo(RegionTelegraphShape.Cylinder));
        Assert.That(circ.Width, Is.EqualTo(900f).Within(1e-3f));
        Assert.That(circ.Depth, Is.EqualTo(900f).Within(1e-3f));
        Assert.That(circ.FromSkillRange, Is.False);
    }

    [Test]
    public void FillRing_OnlyAppearsWhenStartDelayKnownAndClearsAtDetonationOrCancel()
    {
        // Unknown / immediate start: no fill ring
        var none0 = RegionTelegraphFill.Start(serverTick: 5000, startTick: 0, splashCastEffectStartDelay: false);
        Assert.That(none0.Active, Is.False);
        Assert.That(none0.Progress, Is.LessThan(0f));

        var noneEq = RegionTelegraphFill.Start(serverTick: 5000, startTick: 5000, splashCastEffectStartDelay: true);
        Assert.That(noneEq.Active, Is.False);
        Assert.That(noneEq.Progress, Is.LessThan(0f));

        // Known 1500 ms delay window: fills 0 -> 100% and clears at end
        var fill = RegionTelegraphFill.Start(serverTick: 10000, startTick: 11500, splashCastEffectStartDelay: false);
        Assert.That(fill.Active, Is.True);
        Assert.That(fill.Update(10000), Is.EqualTo(0f).Within(1e-4f));
        Assert.That(fill.Update(10750), Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(fill.Update(11485), Is.EqualTo(0.99f).Within(1e-3f));
        Assert.That(fill.Update(11500), Is.LessThan(0f));
        Assert.That(fill.Active, Is.False);

        // Clears immediately at detonation (PlayHit)
        var det = RegionTelegraphFill.Start(serverTick: 20000, startTick: 22000, splashCastEffectStartDelay: true);
        Assert.That(det.Update(21000), Is.EqualTo(0.5f).Within(1e-4f));
        det.OnDetonate();
        Assert.That(det.Active, Is.False);
        Assert.That(det.Progress, Is.LessThan(0f));
        Assert.That(det.Update(21500), Is.LessThan(0f));

        // Clears immediately at cancel (Remove)
        var cancel = RegionTelegraphFill.Start(serverTick: 30000, startTick: 32000, splashCastEffectStartDelay: false);
        Assert.That(cancel.Update(30500), Is.EqualTo(0.25f).Within(1e-4f));
        cancel.OnCancel();
        Assert.That(cancel.Active, Is.False);
        Assert.That(cancel.Progress, Is.LessThan(0f));

        // Wrap-safe across uint.MaxValue
        uint wrapSpawn = uint.MaxValue - 400;
        uint wrapStart = unchecked(wrapSpawn + 1000);
        var wrap = RegionTelegraphFill.Start(wrapSpawn, wrapStart, splashCastEffectStartDelay: false);
        Assert.That(wrap.Active, Is.True);
        Assert.That(wrap.Update(unchecked(wrapSpawn + 500)), Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(wrap.Update(wrapStart), Is.LessThan(0f));
    }

    [Test]
    public void Eligibility_OnlyProjectsHostileEnemyOnGroundWhenOptionEnabled()
    {
        // Boss (OwnerKind 6) + onGround + option ON -> true
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(6, false), true), Is.True);
        // Hostile monster (OwnerKind 5, hostile) + onGround + option ON -> true
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(5, true), true), Is.True);

        // Option OFF -> never projected
        Assert.That(RegionTelegraphRules.ShouldProject(false, ReadabilityOptions.IsEnemyDanger(6, true), true), Is.False);
        // Not onGround -> never projected
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(6, true), false), Is.False);
        // Friendly NPC (OwnerKind 5, not hostile) -> never projected
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(5, false), true), Is.False);
        // Own PC (1), other PC (3), system (0) -> never projected
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(1, true), true), Is.False);
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(3, true), true), Is.False);
        Assert.That(RegionTelegraphRules.ShouldProject(true, ReadabilityOptions.IsEnemyDanger(0, true), true), Is.False);
    }

    [Test]
    public void ExtractBaseRgb_KeepsSaturatedBossHueAndFallsBackForNeutralMesh()
    {
        var cyanScene = new EffectScene();
        cyanScene.Meshes.Add(new EffectMesh { Mesh = new ModelMesh { Emissive = new[] { 0.19f, 0.51f, 0.87f } } });
        var (cr, cg, cb) = RegionTelegraphRules.ExtractBaseRgb(cyanScene);
        Assert.That(cb, Is.GreaterThan(cg).And.GreaterThan(cr));
        Assert.That(cb, Is.EqualTo(0.95f).Within(0.02f));

        var neutralScene = new EffectScene();
        neutralScene.Meshes.Add(new EffectMesh { Mesh = new ModelMesh { Emissive = new[] { 0f, 0f, 0f }, Diffuse = new[] { 0.5f, 0.5f, 0.5f } } });
        var def = RegionTelegraphRules.ExtractBaseRgb(neutralScene);
        Assert.That(def, Is.EqualTo(RegionTelegraphRules.DefaultDangerRgb));
    }

    [Test]
    public void ExperimentalOptionPage_HasCombatGroupWithAoeTelegraphOptionDefaultOff()
    {
        var combatSection = ExperimentalOptionPage.Sections.FirstOrDefault(s => s.Header == "Combat");
        Assert.That(combatSection.Options, Is.Not.Null.And.Not.Empty, "Combat section missing on ExperimentalOptionPage");
        var opt = combatSection.Options.FirstOrDefault(o => o.Key == "aoe_telegraph_projection");
        Assert.That(opt.Key, Is.EqualTo("aoe_telegraph_projection"));
        Assert.That(opt.Control, Is.EqualTo("m_aoeTelegraphProjection"));
        Assert.That(opt.Note, Does.EndWith("Applies at once."));

        var store = new FakeStore();
        var slice = new OwnOptionSlice(OwnOptionTab.Combat, store);
        Assert.That(slice.Value("aoe_telegraph_projection"), Is.False);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static float RunFillTicks(ref RegionTelegraphFill fill, uint start, int count)
    {
        float sum = 0f;
        for (int i = 0; i < count; i++) sum += fill.Update(start + (uint)i);
        return sum;
    }

    [Test]
    public void FillUpdate_AllocatesZeroBytesPerTick()
    {
        var fill = RegionTelegraphFill.Start(1000, 100000, false);
        // Warm up JIT / tiered compilation before measuring
        RunFillTicks(ref fill, 1000u, 1000);
        // the clock of the fill runs on: its 10000 ticks are cut into 5 parts, not run again from the start
        float sum = 0f;
        long bytes = Alloc.LeastOfParts(5, k => sum += RunFillTicks(ref fill, 2000u + (uint)(k * 2000), 2000));
        Assert.That(sum, Is.GreaterThan(0f));
        Assert.That(bytes, Is.EqualTo(0), "RegionTelegraphFill.Update must allocate 0 bytes per tick");
    }

    [Test]
    public void AoeTelegraphShader_HasNoDerivativesAfterDiscard()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root not found");
        string src = File.ReadAllText(Path.Combine(dir.FullName, "game", "scripts", "world", "AoeTelegraphProjector.cs"));
        int start = src.IndexOf("public const string ShaderCode = @\"", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0));
        int bodyStart = src.IndexOf('\n', start) + 1;
        int bodyEnd = src.IndexOf("\";", bodyStart, StringComparison.Ordinal);
        Assert.That(bodyEnd, Is.GreaterThan(bodyStart));
        string shader = src[bodyStart..bodyEnd];
        // Strip single-line comments so comments mentioning derivative functions are ignored.
        var clean = System.Text.RegularExpressions.Regex.Replace(shader, "//.*", "");
        int firstDiscard = clean.IndexOf("discard", StringComparison.Ordinal);
        Assert.That(firstDiscard, Is.GreaterThan(0), "expected discard in projection shader");
        string afterDiscard = clean[firstDiscard..];
        var hit = System.Text.RegularExpressions.Regex.Match(afterDiscard, @"\b(dFdx|dFdy|fwidth)\b");
        Assert.That(hit.Success, Is.False, $"Derivative call '{hit.Value}' found after discard in AoeTelegraphProjector.ShaderCode");
    }

    [Test]
    public void TryFromRange_PreservesPlanarRangeOffset()
    {
        var cyl = new SkillRegionRange(2, 250f, 150f, 0f, 0f, 0f, 0f, 0f, 40f, 300f, -300f, 0f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(cyl, out var fp), Is.True);
        Assert.That(fp.RangeOffsetX, Is.EqualTo(40f));
        Assert.That(fp.RangeOffsetY, Is.EqualTo(300f));

        var box = new SkillRegionRange(1, 200f, 150f, 100f, 0f, 0f, 50f, 0f, -25f, -150f, 0f, 45f);
        Assert.That(RegionTelegraphFootprint.TryFromRange(box, out var bfp), Is.True);
        Assert.That(bfp.RangeOffsetX, Is.EqualTo(-25f));
        Assert.That(bfp.RangeOffsetY, Is.EqualTo(-150f));
        Assert.That(bfp.YawOffsetDeg, Is.EqualTo(45f));
    }

    sealed class FakeStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Values = new();
        public bool Get(string key) => Values.GetValueOrDefault(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) Values[k] = v;
        }
    }
}
