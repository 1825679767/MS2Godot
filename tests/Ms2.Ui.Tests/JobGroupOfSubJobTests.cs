using System.Xml.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary><see cref="PlayerState.JobGroupOfSubJob"/> (the offline HUD's job group from its sub job) against the data set's own
/// pairs, read straight from the files: KMS table/job.xml &lt;job jobGroupID subJob1 subJob2&gt; and GMS2 table/jobgroup.xml
/// &lt;JobGroup jobCode subJobCode&gt;.</summary>
[DataFixture]
public class JobGroupOfSubJobTests
{
    [Test]
    public void TheBeginnerAndEachClassesTwoSubJobsGiveTheirGroup()
    {
        Assert.That(new[] { 10, 100, 101, 400, 401, 1100, 1101 }.Select(PlayerState.JobGroupOfSubJob),
            Is.EqualTo(new[] { 1, 10, 10, 40, 40, 110, 110 }));
    }

    [Test]
    [GameData]
    public void EverySubJobOfTheJobTablesGivesItsGroup()
    {
        var packs = TestData.Packs(DataSets.Dir());
        XDocument Doc(string path) => packs.Exists("Xml", path) ? Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", path)) : null;
        var pairs = new List<(int Group, int SubJob)>();
        foreach (var j in Doc("table/job.xml")?.Root?.Elements("job") ?? Enumerable.Empty<XElement>())
        {
            if (j.Attribute("jobGroupID") is not { } g) continue;
            foreach (var a in new[] { "subJob1", "subJob2" })
                if (j.Attribute(a) is { } s && int.Parse((string)s) != 0) pairs.Add((int.Parse((string)g), int.Parse((string)s)));
        }
        foreach (var r in Doc("table/jobgroup.xml")?.Root?.Elements("JobGroup") ?? Enumerable.Empty<XElement>())
            pairs.Add((int.Parse((string)r.Attribute("jobCode")), int.Parse((string)r.Attribute("subJobCode"))));
        var wrong = pairs.Where(p => PlayerState.JobGroupOfSubJob(p.SubJob) != p.Group).ToList();
        TestContext.WriteLine($"pairs {pairs.Count}, groups {pairs.Select(p => p.Group).Distinct().Count()}; wrong {string.Join(", ", wrong.Take(10))}");
        Assert.That(pairs.Select(p => p.Group).Distinct().Count(), Is.GreaterThanOrEqualTo(12), "every class and the beginner");
        Assert.That(wrong, Is.Empty);
    }
}
