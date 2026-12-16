using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Data-sweep verification on both KMS and GMS2 data sets: for every enemy/boss onGround region skill,
/// <see cref="RegionTelegraphFootprint"/> derived from <see cref="SkillTable.RegionMotion"/> matches the real
/// <see cref="SkillAttackData.Range"/> in <see cref="SkillDataTable"/> (CSkillCollisionManager::Create @0x1417551b0,
/// skillcollisionmanager.cpp:239-287), and skills without an attack range fall back cleanly to NIF planar bounds.
/// </summary>
[DataFixture]
public class RegionTelegraphRangeTests
{
    static bool HasOnGroundNif(EffectTable fx, string xml, out EffectPart ogPart)
    {
        ogPart = null;
        if (string.IsNullOrEmpty(xml)) return false;
        var parts = fx.Get(xml);
        if (parts == null) return false;
        foreach (var p in parts)
        {
            if (p.Type == "nif" && p.OnGround && !string.IsNullOrEmpty(p.FilePath))
            {
                ogPart = p;
                return true;
            }
        }
        return false;
    }

    static readonly PerDataSet<NifSpec> cachedSpec = new();

    static NifSpec LoadNifSpec()
    {
        if (cachedSpec.Value != null) return cachedSpec.Value;
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
        {
            for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "MS2Godot.sln")))
                {
                    var f = System.IO.Path.Combine(d.FullName, "external", "nifxml", "nif.xml");
                    if (System.IO.File.Exists(f)) { nx = f; break; }
                }
        }
        return !string.IsNullOrEmpty(nx) && System.IO.File.Exists(nx) ? cachedSpec.Value = new NifSpec(nx) : null;
    }

    [Test]
    [GameData]
    public void EnemyOnGroundRegionSkills_FootprintMatchesSkillAttackRange()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var st = SkillTable.For(packs);
        var fx = EffectTable.For(packs);
        var sdt = GameTables.Shared(packs, "en").Skills.Skills;
        var spec = LoadNifSpec();

        int totalOnGround = 0, matchedRange = 0, fallbackNif = 0, skippedNoGeom = 0;
        var mismatches = new List<string>();
        var sampledBossIds = new HashSet<int>();
        // Key boss onGround region skills present in both KMS and GMS2 (plus KMS-only Blue Rook 50003510),
        // including nonzero rangeOffset skills 60085031 (off=(0,300,-300)) and 99900422 (off=(0,-150,0)).
        int[] requiredBoth = { 99999703, 99999694, 50001376, 50001378, 50100747, 50100763, 99999888, 60085031, 99900422 };

        foreach (int id in st.Ids.Order())
        {
            if (id < 50000000) continue;
            var row = st.Levels(id).FirstOrDefault();
            if (row == null) continue;
            var mo = st.RegionMotion(id, row.Level);
            if (mo == null) continue;
            if (!HasOnGroundNif(fx, mo.MotionEffect, out var ogPart) && !HasOnGroundNif(fx, mo.LoopEffect, out ogPart))
                continue;

            totalOnGround++;

            var sd = sdt.GetSkillData((uint)id);
            var sl = sd?.GetLevelData(row.Level);
            var sm = sl?.Motions.Count > 0 ? sl.Motions[0] : null;
            var atk = sm?.Attacks.FirstOrDefault(a => a.Range.Shape is >= 1 and <= 4);

            if (atk != null)
            {
                var r = atk.Range;
                if (!RegionTelegraphFootprint.TryFromRange(mo.AttackRange, out var fp))
                {
                    mismatches.Add($"{id}/{row.Level}: TryFromRange failed (SkillDataTable shape={r.Shape} d={r.Distance} w={r.Width} ew={r.EndWidth})");
                    continue;
                }
                if (!fp.FromSkillRange)
                    mismatches.Add($"{id}/{row.Level}: expected FromSkillRange=true");

                // Cross-check exact dimensions and world-space rangeOffset against SkillAttackData.Range
                // (server FieldSkill.Fire -> SkillUtils.GetRegionPrism adds rangeOffset to each region point at hit time).
                CheckClose(id, row.Level, "RangeOffsetX", fp.RangeOffsetX, r.Offset.X, mismatches);
                CheckClose(id, row.Level, "RangeOffsetY", fp.RangeOffsetY, r.Offset.Y, mismatches);
                switch (r.Shape)
                {
                    case 1: // Box
                        CheckClose(id, row.Level, "Box.Shape", (int)fp.Shape, (int)RegionTelegraphShape.Box, mismatches);
                        CheckClose(id, row.Level, "Box.Width", fp.Width, r.Width, mismatches);
                        CheckClose(id, row.Level, "Box.Depth", fp.Depth, r.Distance + r.Add.Y, mismatches);
                        CheckClose(id, row.Level, "Box.Fwd", fp.CenterForwardOffset, (r.Distance - r.Add.Y) * 0.5f, mismatches);
                        CheckClose(id, row.Level, "Box.Yaw", fp.YawOffsetDeg, r.ZRotateDegree, mismatches);
                        break;
                    case 2: // Cylinder
                        CheckClose(id, row.Level, "Cyl.Shape", (int)fp.Shape, (int)RegionTelegraphShape.Cylinder, mismatches);
                        CheckClose(id, row.Level, "Cyl.Diameter", fp.Width, r.Distance * 2f, mismatches);
                        CheckClose(id, row.Level, "Cyl.Depth", fp.Depth, r.Distance * 2f, mismatches);
                        break;
                    case 3: // Frustum
                        float maxW = MathF.Max(r.Width, r.EndWidth);
                        CheckClose(id, row.Level, "Fru.Shape", (int)fp.Shape, (int)RegionTelegraphShape.Frustum, mismatches);
                        CheckClose(id, row.Level, "Fru.Width", fp.Width, maxW, mismatches);
                        CheckClose(id, row.Level, "Fru.Depth", fp.Depth, r.Distance + r.Add.Y, mismatches);
                        CheckClose(id, row.Level, "Fru.Fwd", fp.CenterForwardOffset, (r.Distance - r.Add.Y) * 0.5f, mismatches);
                        CheckClose(id, row.Level, "Fru.NearRatio", fp.NearRatio, r.Width / maxW, mismatches);
                        CheckClose(id, row.Level, "Fru.FarRatio", fp.FarRatio, r.EndWidth / maxW, mismatches);
                        break;
                    case 4: // HoleCylinder
                        CheckClose(id, row.Level, "Hole.Shape", (int)fp.Shape, (int)RegionTelegraphShape.HoleCylinder, mismatches);
                        CheckClose(id, row.Level, "Hole.OuterDiam", fp.Width, r.EndWidth * 2f, mismatches);
                        CheckClose(id, row.Level, "Hole.InnerRatio", fp.InnerRatio, r.EndWidth > 0f ? Math.Clamp(r.Width, 0f, r.EndWidth) / r.EndWidth : 0f, mismatches);
                        break;
                }
                matchedRange++;
                sampledBossIds.Add(id);
            }
            else
            {
                // No attack range: verify NIF planar bounds fallback
                string nifEntry = ogPart.FilePath.Replace('\\', '/').ToLowerInvariant();
                if (spec != null && packs.Exists("Resource/Model/Effect", nifEntry))
                {
                    var sc = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", nifEntry)));
                    if (RegionTelegraphFootprint.Resolve(mo.AttackRange, sc, ogPart.Scale, ogPart.Translate[0], ogPart.Translate[1], out var fp))
                    {
                        Assert.That(fp.FromSkillRange, Is.False);
                        Assert.That(fp.Valid, Is.True);
                        fallbackNif++;
                    }
                    else skippedNoGeom++;
                }
                else skippedNoGeom++;
            }
        }

        TestContext.Out.WriteLine($"{DataSets.Var}: enemy onGround region skills={totalOnGround}, matched SkillAttack range={matchedRange}, NIF fallback={fallbackNif}, no static mesh={skippedNoGeom}");
        Assert.That(totalOnGround, Is.GreaterThan(100), "expected >100 enemy onGround region skills");
        Assert.That(matchedRange, Is.GreaterThan(100), "expected >100 range-matched enemy onGround region skills");
        foreach (int req in requiredBoth)
            Assert.That(sampledBossIds, Does.Contain(req), $"missing required boss skill {req} in {DataSets.Var}");
        if (DataSets.Var == "MS2_DATA")
            Assert.That(sampledBossIds, Does.Contain(50003510), "missing Blue Rook ball attack cube skill 50003510 on KMS");
        Assert.That(mismatches, Is.Empty, string.Join("\n", mismatches.Take(20)));
    }

    static void CheckClose(int id, int level, string field, float got, float want, List<string> bad)
    {
        if (MathF.Abs(got - want) > 1e-3f)
            bad.Add($"{id}/{level} {field}: got {got:F4}, want {want:F4}");
    }
}
