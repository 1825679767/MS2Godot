using System.Diagnostics;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>
/// Recast can refuse a field's geometry (three bonus maps did, with more than 62 layers in a cell, until the generated cubes
/// got the server's half-height face). Such a build ran on every visit, up to tens of seconds of CPU and some 500 MB of
/// allocations thrown away, and the loading screen waits for the navmesh. A failed build is recorded with the load's inputs
/// and the builder's identity: a later load with the same inputs and builder fails at once, and another builder (a Recast
/// change) builds again. No field fails now, so the test's build throws the way Recast does.
/// </summary>
[DataFixture]
[NonParallelizable]   // swaps the process-wide FieldNavigation.BuildMesh for its tests
public class NavBuildFailureTests
{
    const string Field = "02000001_tw_tria";

    [Test]
    [GameData]
    public void AFailedBuildIsNotRunAgain()
    {
        var data = DataSets.Dir();
        var xml = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(data)) Assert.Ignore("MS2_DATA is not set");
        if (string.IsNullOrEmpty(xml) || !File.Exists(xml)) Assert.Ignore("MS2_NIFXML is not set");
        var packs = new PackSet(data);
        if (FieldData.FindByXBlock(packs, Field) == null) Assert.Ignore($"{Field} is not in this data");
        var spec = new NifSpec(xml);
        var assets = AssetIndex.For(packs);
        var flats = new FlatLibrary(packs);
        var dir = Path.Combine(Path.GetTempPath(), "ms2nav-test-" + Guid.NewGuid().ToString("N"));
        var build = FieldNavigation.BuildMesh;
        int builds = 0;
        FieldNavigation.BuildMesh = _ => { builds++; throw new Exception("rcBuildCompactHeightfield: Heightfield has too many layers 108 (max: 62)"); };
        try
        {
            var sw = Stopwatch.StartNew();
            Assert.That(() => FieldNavigation.Load(packs, assets, spec, flats, Field, dir, default, "test-inputs"), Throws.Exception);
            Assert.That(builds, Is.EqualTo(1));
            var first = sw.Elapsed.TotalMilliseconds;
            Assert.That(File.Exists(Path.Combine(dir, Field + ".inputs")), Is.True, "the failure is recorded");
            sw.Restart();
            Assert.That(() => FieldNavigation.Load(packs, assets, spec, flats, Field, dir, default, "test-inputs"),
                Throws.InvalidOperationException.With.Message.Contains("not built again"));
            var again = sw.Elapsed.TotalMilliseconds;
            Assert.That(builds, Is.EqualTo(1), "the recorded failure is not built again");
            TestContext.Out.WriteLine($"{Field}: failed build {first:0} ms, recorded failure {again:0} ms");
            Assert.That(again, Is.LessThan(1000), "the second load reads the record, not the geometry and Recast");
            Assert.That(FieldNavigation.Current(Field, dir, "test-inputs"), Is.True);
            Assert.That(FieldNavigation.Current(Field, dir, "other-inputs"), Is.False, "other inputs (a data patch) build again");

            // the same inputs failed by another builder (a Recast or builder change, or a record without the builder's
            // identity) build again: the record must not hide a build that would now succeed
            var rec = Path.Combine(dir, Field + ".inputs");
            var line = File.ReadAllText(rec).TrimEnd('\n');
            int tab = line.IndexOf('\t');
            Assert.That(line[(tab + 1)..], Does.StartWith("!").And.Length.GreaterThan(1), "the failure names the builder");
            foreach (var other in new[] { "!", "!0000000000000000" })
            {
                File.WriteAllText(rec, $"{line[..tab]}\t{other}\n");
                Assert.That(FieldNavigation.Current(Field, dir, "test-inputs"), Is.False, $"a failure recorded as '{other}' is another builder's");
            }
        }
        finally
        {
            FieldNavigation.BuildMesh = build;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
