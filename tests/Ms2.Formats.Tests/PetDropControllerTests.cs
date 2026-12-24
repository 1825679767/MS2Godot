using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The controllers of the pet drop models (table/itemdata.xml gradePetNif). CDropItem starts each one and sets it to LOOP
/// (dropitem.cpp:301-327); the client here plays the file's own clip, which is the same while every one is active and loops.
/// </summary>
[DataFixture]
public class PetDropControllerTests
{
    static readonly string[] Archives = { "Resource/Model/Item", "Resource/Model/Effect", "Resource/Model/Map" };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ThePetDropsRunAsTheirFilesAre(string env)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var table = new ItemDropTable(packs);
        int moving = 0;
        var names = table.Grades.Select(table.GradePetNif).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.That(names, Is.Not.Empty);
        foreach (var name in names)
        {
            string file = name.ToLowerInvariant() + ".nif";
            var at = Archives.Select(a => (a, entry: packs.Exists(a, file) ? file : packs.FindByFileName(a, file))).First(x => x.entry != null);
            var nif = NifFile.Load(spec, packs.Read(at.a, at.entry));
            foreach (var c in nif.Blocks.Where(b => b.ContainsKey("Next Controller")))
            {
                var ctl = TimeCtl.Of(c);
                Assert.That((TimeCtl.Runs(c, false), ctl.Cycle, ctl.Phase), Is.EqualTo((true, 0, 0.0)), $"{name}: {c.Type}");
            }
            if (KfAnimation.FromControllers(nif, loopWhenAnyLoops: true) is not { } own) continue;
            moving++;
            Assert.That(own.Cycle, Is.EqualTo(0), name);
            Assert.That(own.Channels.Keys, Is.EquivalentTo(KfAnimation.FromControllers(nif, loopAll: true, started: true).Channels.Keys), name);
        }
        TestContext.Out.WriteLine($"{env}: {names.Count} pet drop models, {moving} with moving nodes");
        Assert.That(moving, Is.GreaterThan(0));
    }
}
