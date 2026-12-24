using System.Reflection;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The saved &lt;skill&gt; elements (SkillElements) and the skill tables read from them skill by skill, against the same
/// tables read from the whole files.</summary>
[NonParallelizable]
[DataFixture]
public class SkillElementStoreTests
{
    string dir;
    CacheStore store;
    PackSet stored;
    readonly List<CacheStore.Outcome> outcomes = new();
    (Func<PackSet, CacheStore> Of, Action<CacheStore.Outcome> Logged) was;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "ms2-skillelements-" + Guid.NewGuid().ToString("N"));
        store = new CacheStore(dir);
        stored = null;
        outcomes.Clear();
        was = (CacheStore.Of, CacheStore.Logged);
        CacheStore.Of = p => p == stored ? store : null;
        CacheStore.Logged = outcomes.Add;
    }

    [TearDown]
    public void TearDown()
    {
        (CacheStore.Of, CacheStore.Logged) = was;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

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
    public void AnElementReadsBackAsItWasWritten()
    {
        var one = XElement.Parse("<skill id=\"7\" name=\"a&amp;b \u00e9\u2603\" b=\"\"><basic/><level value=\"1\"><motion a=\"1\"/><motion a=\"1\"/></level><level value=\"2\"><motion a=\"1\"/></level></skill>");
        var two = XElement.Parse("<skill id=\"4000000000\"><level value=\"1\"><motion a=\"1\"/><!-- c --><motion b=\"1\"/></level></skill>");
        var w = new SkillElements.Writer();
        w.Add(4000000000, two);
        w.Add(7, two);
        w.Add(7, one);
        var s = new SkillElements(w.End());
        Assert.That((s.Count, s.Id(0), s.Id(1)), Is.EqualTo((2, 7u, 4000000000u)));
        Assert.That(Difference(one, s.Element(7)), Is.Null);
        Assert.That(Difference(two, s.Element(4000000000)), Is.Null);
        Assert.That((s.Element(8), s.Has(8), s.Has(7)), Is.EqualTo(((XElement)null, false, true)));
        Assert.That(s.Element(7), Is.Not.SameAs(s.Element(7)), "an element of its own for each reader");
    }

    [Test]
    public void ACutBlockIsRefused()
    {
        var w = new SkillElements.Writer();
        w.Add(7, XElement.Parse("<skill id=\"7\" name=\"abcdef\"/>"));
        var b = w.End();
        Assert.Throws<InvalidDataException>(() => _ = new SkillElements(b[..8]));
        Assert.Throws<InvalidDataException>(() => _ = new SkillElements(b[..20]));
        Assert.That(new SkillElements(new SkillElements.Writer().End()).Has(7), Is.False);
    }

    [Test]
    [GameData]
    public void EveryElementOfTheFilesReadsBack()
    {
        var packs = new PackSet(DataSets.Dir());
        var bytes = SkillElementStore.Block(packs);
        var saved = new SkillElements(bytes);
        var seen = new HashSet<uint>();
        foreach (var path in GameTables.SkillFiles(packs))
            foreach (var skill in SkillElementStore.Document(packs, path).Root.Elements("skill"))
            {
                uint id = uint.Parse((string)skill.Attribute("id"));
                Assert.That(seen.Add(id), Is.True, $"skill {id} is in the files twice");
                if (Difference(skill, saved.Element(id)) is { } d) Assert.Fail($"skill {id}: {d}");
            }
        TestContext.Out.WriteLine($"{seen.Count} skills in {bytes.Length / 1048576.0:F2} MB");
        Assert.That(seen, Has.Count.EqualTo(saved.Count).And.Count.GreaterThan(9000));
        Assert.That(bytes, Has.Length.LessThan(24 << 20), "the block is held for the session");
    }

    static readonly PropertyInfo[] damageValues = typeof(SkillAttackDamage).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    static string Text(SkillAttackDamage d) => d == null ? "none" : string.Join("|", damageValues.Select(p => p.GetValue(d) is IEnumerable<string> l ? string.Join("/", l) : p.GetValue(d)?.ToString()));

    /// <summary>The cast motions' table takes its rows from the session's tables, also when the same launch built the install's cache (which
    /// makes tables of its own first): a skill read ahead is there for the cast.</summary>
    [Test]
    [GameData]
    public void TheTablesThatBuildTheCacheDoNotFeedTheCasts()
    {
        stored = new PackSet(DataSets.Dir());
        Assert.That(GameTables.BuildTooltipPieces(stored, "en", new[] { "en" }, store), Is.True);
        var tables = new GameTables(stored, "en");
        var motions = SkillTable.For(stored);
        Assert.That((tables.Skills.Skills.ById, motions.ReadCount), Is.EqualTo((true, 0)));
        Assert.That(tables.Skills.Skills.Read(10100001), Is.True);
        Assert.That(motions.ReadCount, Is.EqualTo(1));
    }

    /// <summary>The field's read ahead reaches the cast motions' table from the tables of a second language too.</summary>
    [Test]
    [GameData]
    public void TheReadAheadOfAnotherLanguageReachesTheCasts()
    {
        stored = new PackSet(DataSets.Dir());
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
        var whole = new GameTables(files, "en");
        stored = new PackSet(DataSets.Dir());
        var one = new GameTables(stored, "en");
        var (wholeRows, oneRows) = (SkillTable.For(files), SkillTable.For(stored));
        Assert.That((whole.Skills.Skills.ById, one.Skills.Skills.ById), Is.EqualTo((false, true)));
        var ids = whole.Skills.Skills.Rows.Select(s => s.Id).Order().ToArray();
        new Random(1604).Shuffle(ids);
        var damages = new HashSet<(SkillAttackDamage, SkillAttackDamage)>();
        int levels = 0, attacks = 0;
        foreach (uint id in ids)
        {
            var a = whole.Skills.Skills.GetSkillData(id);
            int first = a.Levels.Any() ? a.Levels.First().Level : 1;
            if (id % 3 == 1) one.SkillDamage.HasLevel((int)id, first);
            else if (id % 3 == 2) oneRows.Has((int)id);
            var b = one.Skills.Skills.GetSkillData(id);
            if (Snapshot.Diff(a, b) is { } d) Assert.Fail($"skill {id}: {d}");
            var motions = oneRows.Levels((int)id);
            if (Snapshot.Diff(wholeRows.Levels((int)id).ToArray(), motions.ToArray()) is { } m) Assert.Fail($"skill {id} motions: {m}");
            Assert.That((oneRows.NotKeepEffect((int)id), oneRows.Battle((int)id), oneRows.ImmediateActive((int)id), oneRows.StateMove((int)id), oneRows.ChargingSkill((int)id, 1)),
                Is.EqualTo((wholeRows.NotKeepEffect((int)id), wholeRows.Battle((int)id), wholeRows.ImmediateActive((int)id), wholeRows.StateMove((int)id), wholeRows.ChargingSkill((int)id, 1))), $"skill {id}");
            foreach (var level in a.Levels.Select(l => (int)l.Level).Append(0).Append(9999))
            {
                levels++;
                Assert.That(one.SkillDamage.HasLevel((int)id, level), Is.EqualTo(whole.SkillDamage.HasLevel((int)id, level)), $"skill {id} level {level}");
                for (int mo = 0, misses = 0; misses < 2; mo++)
                {
                    int at = 0;
                    for (; ; at++)
                    {
                        var (x, y) = (whole.SkillDamage.Get((int)id, level, mo, at), one.SkillDamage.Get((int)id, level, mo, at));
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
        Assert.That(one.SkillDamage.SkillIds, Is.EquivalentTo(whole.SkillDamage.SkillIds));
        Assert.That(oneRows.Ids, Is.EquivalentTo(wholeRows.Ids));
    }

    [Test]
    [GameData]
    public void ASessionReadsTheSkillsItAsksForAndNoFile()
    {
        stored = new PackSet(DataSets.Dir());
        Assert.That((SkillElementStore.BuildCache(stored, store), SkillElementStore.BuildCache(stored, store)), Is.EqualTo((true, false)), "built once");
        var tables = new GameTables(stored, "en");
        outcomes.Clear();
        var ids = Enumerable.Range(0, 200).Select(i => 10000001 + i * 100000).Where(i => tables.Skills.Skills.GetSkillData((uint)i) != null).ToArray();
        Assert.That(outcomes.Where(o => o.Piece == "skillelements").Select(o => o.Source), Is.EqualTo(new[] { "cache" }));
        Assert.That(ids, Is.Not.Empty);

        var again = new GameTables(stored, "en");
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (int id in ids) again.Skills.Skills.GetSkillData((uint)id);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Out.WriteLine($"{ids.Length} skills: {bytes / 1048576.0:F2} MB with the block");
        Assert.That(bytes, Is.LessThan(48 << 20), "the block and the skills asked for; every file is 227 MB (KMS) or 1.5 GB (GMS2)");

        // a read skill costs a lookup nothing in any of the tables
        var rows = SkillTable.For(stored);
        long after = Lookups(tables, rows, ids);
        after = Lookups(tables, rows, ids);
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
        stored = new PackSet(DataSets.Dir());
        SkillElementStore.BuildCache(stored, store);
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
        stored = new PackSet(DataSets.Dir());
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

    [Test]
    [GameData]
    public void WithTheCacheOffTheFilesAreRead()
    {
        var mode = Environment.GetEnvironmentVariable("MS2_UICACHE");
        try
        {
            Environment.SetEnvironmentVariable("MS2_UICACHE", "off");
            stored = new PackSet(DataSets.Dir());
            Assert.That(SkillElementStore.Open(stored), Is.Null);
            Assert.That(SkillElementStore.Open(new PackSet(DataSets.Dir())), Is.Null);
        }
        finally { Environment.SetEnvironmentVariable("MS2_UICACHE", mode); }
    }
}
