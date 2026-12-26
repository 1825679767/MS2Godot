using System.Reflection;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The &lt;skill&gt; elements made one by one from the files (SkillElements) and the skill tables read from them skill by skill,
/// against the same tables read from the whole files.</summary>
[NonParallelizable]
[DataFixture]
public class SkillElementsTests
{
    /// <summary>The first difference of two elements in names, attributes and child elements, in order; null when equal.</summary>
    static string Difference(XElement a, XElement b, string path = "")
    {
        path += "/" + a.Name;
        if (a.Name != b.Name) return $"{path}: {b.Name}";
        if (!a.Attributes().Select(x => (x.Name, x.Value)).SequenceEqual(b.Attributes().Select(x => (x.Name, x.Value)))) return path + ": attributes";
        using var ca = a.Elements().GetEnumerator();
        using var cb = b.Elements().GetEnumerator();
        while (true)
        {
            bool more = ca.MoveNext();
            if (more != cb.MoveNext()) return path + ": children";
            if (!more) return null;
            if (Difference(ca.Current, cb.Current, path) is { } d) return d;
        }
    }

    [Test]
    [GameData]
    public void EveryElementIsTheDocumentsOwn()
    {
        var packs = new PackSet(DataSets.Dir());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var elements = new SkillElements(packs);
        TestContext.Out.WriteLine($"{elements.Ids.Count} skills found in {clock.Elapsed.TotalMilliseconds:0} ms");
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<uint, bool>();
        var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Parallel.ForEach(SkillElements.Files(packs), new ParallelOptions { MaxDegreeOfParallelism = 6 }, path =>
        {
            foreach (var skill in SkillElements.Document(packs, path).Root.Elements("skill"))
            {
                uint id = uint.Parse((string)skill.Attribute("id"));
                if (!seen.TryAdd(id, true)) wrong.Enqueue($"skill {id} is in the files twice");
                if (Difference(skill, elements.Element(id)) is { } d) wrong.Enqueue($"skill {id}: {d}");
            }
        });
        Assert.That(wrong, Is.Empty);
        Assert.That(seen, Has.Count.EqualTo(elements.Ids.Count).And.Count.GreaterThan(9000));
        Assert.That(elements.Ids, Is.Ordered);
        Assert.That((elements.Has(3), elements.Element(3)), Is.EqualTo((false, (XElement)null)));
    }

    static readonly PropertyInfo[] damageValues = typeof(SkillAttackDamage).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    static string Text(SkillAttackDamage d) => d == null ? "none" : string.Join("|", damageValues.Select(p => p.GetValue(d) is IEnumerable<string> l ? string.Join("/", l) : p.GetValue(d)?.ToString()));

    /// <summary>The field's read ahead reaches the cast motions' table from the tables of a second language too.</summary>
    [Test]
    [GameData]
    public void TheReadAheadOfAnotherLanguageReachesTheCasts()
    {
        var stored = new PackSet(DataSets.Dir());
        _ = new GameTables(stored, "en");
        var other = new GameTables(stored, "kr");
        var motions = SkillTable.For(stored);
        other.PrefetchSkillDamage(10).Wait();
        var ids = other.Skills.Jobs.GetJobData(10).Skills.Select(s => s.SkillId).Where(other.Skills.Skills.Read).ToArray();
        int read = motions.ReadCount;
        Assert.That(ids, Has.Length.GreaterThan(20));
        Assert.That(ids.All(id => motions.Has((int)id)), Is.True);
        Assert.That(motions.ReadCount, Is.EqualTo(read), "each was there already");
    }

    [Test]
    [GameData]
    public void EveryRowReadByItselfEqualsTheWholeRead()
    {
        // the three tables the skill files fill, each skill first asked for through another of them, in a mixed order
        var files = new PackSet(DataSets.Dir());
        var wholeSkills = new SkillDataTable(() => SkillElements.Files(files).Select(p => SkillElements.Document(files, p)),
            (parent, child, key) => FeatureElements.Collect(files, parent, child, key), gms2Rows: new SkillElements(files).PerSkill);
        var wholeDamage = new SkillDamageTable(() => SkillElements.Files(files).Select(p => (TextReader)new StringReader(PerSkillFile.Wrap(p, Ms2.Formats.Text.PackXml.Text(files.Read("Xml", p))))),
            rows => FeatureElements.Collect(files, rows, r => r.Value, r => r.Feature, r => r.Locale));
        var stored = new PackSet(DataSets.Dir());
        var one = new GameTables(stored, "en");
        var (wholeRows, oneRows) = (SkillTable.For(files), SkillTable.For(stored));
        Assert.That((wholeSkills.ById, one.Skills.Skills.ById), Is.EqualTo((false, true)));
        var ids = wholeSkills.Rows.Select(s => s.Id).Order().ToArray();
        new Random(1604).Shuffle(ids);
        var damages = new HashSet<(SkillAttackDamage, SkillAttackDamage)>();
        int levels = 0, attacks = 0;
        foreach (uint id in ids)
        {
            var a = wholeSkills.GetSkillData(id);
            int first = a.Levels.Any() ? a.Levels.First().Level : 1;
            if (id % 3 == 1) one.SkillDamage.HasLevel((int)id, first);
            else if (id % 3 == 2) oneRows.Has((int)id);
            var b = one.Skills.Skills.GetSkillData(id);
            if (SameData.Diff(a, b) is { } d) Assert.Fail($"skill {id}: {d}");
            var motions = oneRows.Levels((int)id);
            if (SameData.Diff(wholeRows.Levels((int)id).ToArray(), motions.ToArray()) is { } m) Assert.Fail($"skill {id} motions: {m}");
            Assert.That((oneRows.NotKeepEffect((int)id), oneRows.Battle((int)id), oneRows.ImmediateActive((int)id), oneRows.StateMove((int)id), oneRows.ChargingSkill((int)id, 1)),
                Is.EqualTo((wholeRows.NotKeepEffect((int)id), wholeRows.Battle((int)id), wholeRows.ImmediateActive((int)id), wholeRows.StateMove((int)id), wholeRows.ChargingSkill((int)id, 1))), $"skill {id}");
            foreach (var level in a.Levels.Select(l => (int)l.Level).Append(0).Append(9999))
            {
                levels++;
                Assert.That(one.SkillDamage.HasLevel((int)id, level), Is.EqualTo(wholeDamage.HasLevel((int)id, level)), $"skill {id} level {level}");
                for (int mo = 0, misses = 0; misses < 2; mo++)
                {
                    int at = 0;
                    for (; ; at++)
                    {
                        var (x, y) = (wholeDamage.Get((int)id, level, mo, at), one.SkillDamage.Get((int)id, level, mo, at));
                        if (x == null && y == null) break;
                        attacks++;
                        if (damages.Add((x, y))) Assert.That(Text(y), Is.EqualTo(Text(x)), $"skill {id} level {level} motion {mo} attack {at}");
                    }
                    misses = at == 0 ? misses + 1 : 0;
                }
            }
        }
        TestContext.Out.WriteLine($"{ids.Length} skills, {levels} levels, {attacks} attacks");
        Assert.That(attacks, Is.GreaterThan(9000));
        Assert.That(one.Skills.Skills.Rows.Count(), Is.EqualTo(ids.Length));
        Assert.That(one.SkillDamage.SkillIds, Is.EquivalentTo(wholeDamage.SkillIds));
        Assert.That(oneRows.Ids, Is.EquivalentTo(wholeRows.Ids));
    }

    [Test]
    [GameData]
    public void ASkillReadOnceCostsItsNextLookupNothing()
    {
        var stored = new PackSet(DataSets.Dir());
        var tables = new GameTables(stored, "en");
        var times = new List<double>();
        var ids = new List<int>();
        _ = tables.Skills.Skills.GetSkillData(10000001);
        foreach (int id in Enumerable.Range(0, 200).Select(i => 10000001 + i * 100000))
        {
            long at = System.Diagnostics.Stopwatch.GetTimestamp();
            if (tables.Skills.Skills.GetSkillData((uint)id) == null) continue;
            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds);
            ids.Add(id);
        }
        times.Sort();
        TestContext.Out.WriteLine($"{ids.Count} skills read when asked for: median {times[times.Count / 2]:0.00} ms, most {times[^1]:0.00} ms");
        Assert.That(ids, Is.Not.Empty);

        // a read skill costs a lookup nothing in any of the tables
        var rows = SkillTable.For(stored);
        long after = Lookups(tables, rows, ids.ToArray());
        after = Lookups(tables, rows, ids.ToArray());
        Assert.That(after, Is.Zero);
    }

    static long Lookups(GameTables tables, SkillTable rows, int[] ids)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (int id in ids)
        {
            tables.Skills.Skills.GetSkillData((uint)id);
            tables.SkillDamage.Get(id, 1, 0, 0);
            tables.SkillDamage.HasLevel(id, 9999);
            rows.Has(id);
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Test]
    [GameData]
    public void TheFieldPrefetchReadsTheOwnJobsSkills()
    {
        // a cast of the own job reads nothing on its frame, and the prefetch does not read the other jobs' skills
        var stored = new PackSet(DataSets.Dir());
        var tables = new GameTables(stored, "en");
        var rows = SkillTable.For(stored);
        int job = tables.Skills.Jobs.AllJobs.Max(j => j.JobGroupId);
        tables.PrefetchSkillDamage(job).Wait();
        var ids = tables.Skills.Jobs.GetJobData(job).Skills.SelectMany(s => s.SubSkillIds.Append(s.SkillId)).Distinct().Select(i => (int)i).ToArray();
        Assert.That(ids, Has.Length.GreaterThan(5));
        Lookups(tables, rows, new[] { 0 });
        Assert.That(Lookups(tables, rows, ids), Is.LessThan(4096), "no skill was read by its lookup");
        Assert.That(ids.Count(rows.Has), Is.GreaterThan(5));
        int other = tables.Skills.Jobs.AllJobs.Where(j => j.JobGroupId != job).SelectMany(j => j.Skills).Select(s => (int)s.SkillId).First(i => !ids.Contains(i));
        Assert.That(Lookups(tables, rows, new[] { other }), Is.GreaterThan(1024), "another job's is read when it is looked up");
    }

    [Test]
    [GameData]
    public void LookupsFromManyThreadsGetOneRowWithItsOtherTablesFilled()
    {
        var stored = new PackSet(DataSets.Dir());
        var tables = new GameTables(stored, "en");
        var rows = SkillTable.For(stored);
        var ids = tables.Skills.Skills.Ids.Take(400).ToArray();
        var got = new SkillData[8][];
        Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = got.Length }, t =>
        {
            var mine = got[t] = new SkillData[ids.Length];
            for (int n = 0; n < ids.Length; n++)
            {
                int i = t % 2 == 0 ? n : ids.Length - 1 - n;
                if (t % 3 == 0) rows.Has((int)ids[i]);
                mine[i] = tables.Skills.Skills.GetSkillData(ids[i]);
                if (!rows.Has((int)ids[i])) throw new InvalidOperationException($"skill {ids[i]} has no motion rows");
            }
        });
        foreach (var mine in got) Assert.That(mine, Is.EqualTo(got[0]));
        Assert.That(got[0], Has.None.Null);
    }
}
