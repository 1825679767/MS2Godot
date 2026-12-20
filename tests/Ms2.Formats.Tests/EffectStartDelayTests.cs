using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A nif part's startDelay (<see cref="EffectPart.NifStart"/>): the client's start time is now + startDelay
/// (CEffect::vfunc_3, effectservice.cpp:365) and the nif's controllers take the time since then as their phase
/// (CNifEffect::vfunc_4, nifeffectparam.cpp:867-884), so a negative delay starts the nif that far in.</summary>
[DataFixture]
public class EffectStartDelayTests
{
    [Test]
    public void APositiveDelayWaitsANegativeOneStartsThatFarIn()
    {
        Assert.That(EffectPart.NifStart(0.6f), Is.EqualTo((0.6f, 0f)));
        Assert.That(EffectPart.NifStart(-1f), Is.EqualTo((0f, 1f)));
        Assert.That(EffectPart.NifStart(0f), Is.EqualTo((0f, 0f)));
    }

    /// <summary>Every nif part with a negative startDelay; the priest's GodCross wings start 1 s in.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheNegativeDelayPartsStartIntoTheirNif(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var found = new List<string>();
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(e => e, StringComparer.Ordinal))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            foreach (var p in list.Where(p => p.StartDelay < 0))
                found.Add($"{entry} {p.Type} {p.FilePath} {p.StartDelay} {p.Duration}");
            if (entry == "effect/ch/skill/priest/eff_priest_godcross_cast_02.xml")
            {
                var b = list.Single(p => p.FilePath != null && p.FilePath.EndsWith("Eff_Priest_GodCross_Cast_02_b.nif", StringComparison.OrdinalIgnoreCase));
                Assert.That((EffectPart.NifStart(b.StartDelay), b.Duration), Is.EqualTo(((0f, 1f), 3f)), "shown from 1 s to 3 s of its nif");
            }
        }
        TestContext.Out.WriteLine($"{env}: {found.Count} parts with a negative startDelay\n" + string.Join("\n", found));
        Assert.That(found, Has.Some.Contains("Eff_Priest_GodCross_Cast_02_b.nif"));
    }

    /// <summary>What the 1 s skip leaves of the GodCross wings: the mesh their feathers are emitted from hangs under a node
    /// that shrinks to 1/100 by 1.25 s, so only its last quarter second shows, as on the client.</summary>
    [Test, GameData]
    public void TheGodCrossWingsAreGoneAQuarterSecondAfterTheSkip()
    {
        var (packs, spec) = NifEnv.Open();
        var sc = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", "ch/skill/priest/eff_priest_godcross_cast_02_b.nif")));
        var src = sc.Systems.SelectMany(s => s.Emitters).SelectMany(e => e.MeshSources).First();
        var holder = sc.Nodes[sc.Nodes[src.Node].Parent];
        Assert.That(holder.Anim?.S, Is.Not.Null, holder.Name);
        double S(double t) => holder.Anim.S(holder.AnimCtl != null ? holder.AnimCtl.Local(t) : t);
        Assert.That(S(0.5), Is.GreaterThan(0.5), "full size before the skip");
        Assert.That(S(1.25), Is.LessThan(0.02), "collapsed a quarter second after it");
    }
}
