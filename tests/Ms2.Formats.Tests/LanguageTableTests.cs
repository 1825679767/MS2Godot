using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="LanguageTable{T}"/>: a kept table of translated text follows the string language, a reader sees a whole table of
/// one language, the table is read once however many ask, and asking for the held one allocates nothing.
/// </summary>
[NonParallelizable]
public class LanguageTableTests
{
    sealed record Text(string Language, string Again);

    string dir;
    PackSet packs;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "language-table-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Resource"));   // what makes a folder a client Data folder
        packs = new PackSet(dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(dir, true);

    static LanguageTable<Text> Table(Action<string> read = null) =>
        new("test", (_, language) => { read?.Invoke(language); return new Text(language, language); });

    [Test]
    public void TheTableIsReadOncePerLanguage()
    {
        var reads = new List<string>();
        var t = Table(reads.Add);
        Assert.That(t.Language, Is.Null);
        var en = t.Get(packs, "en");
        Assert.That(t.Get(packs, "en"), Is.SameAs(en));
        Assert.That(t.Get(new PackSet(dir), "en"), Is.SameAs(en), "another pack set of the same folder reads the same rows");
        Assert.That(t.Get(packs, "de").Language, Is.EqualTo("de"));
        Assert.That(t.Language, Is.EqualTo("de"));
        Assert.That(en.Language, Is.EqualTo("en"), "a reader keeps the table it took");
        Assert.That(reads, Is.EqualTo(new[] { "en", "de" }));
    }

    [Test]
    public void ASwitchReadsTheTablesInUseAheadAndNoOther()
    {
        int main = Environment.CurrentManagedThreadId;
        var reads = new List<(string, string, bool)>();
        LanguageTable<Text> used = Table(l => reads.Add(("used", l, Environment.CurrentManagedThreadId == main))),
                            over = null, unused = Table(l => reads.Add(("unused", l, false)));
        over = new("over", (p, l) => new Text(l, used.Get(p, l).Language));
        over.Get(packs, "en");
        reads.Clear();

        LanguageTable.FollowAll(packs, "de").Wait();
        Assert.That(reads, Is.EqualTo(new[] { ("used", "de", false) }), "read once, off the caller's thread");
        Assert.That(used.TryGet("de", out _) && over.TryGet("de", out _), "the first use after the switch reads nothing");
        Assert.That(over.Get(packs, "de"), Is.EqualTo(new Text("de", "de")), "a table over another one is of one language");
        Assert.That(unused.Language, Is.Null);
        Assert.That(LanguageTable.FollowAll(packs, "de"), Is.Null, "nothing to do for the language in use");
        Assert.That(LanguageTable.All, Does.Contain(used).And.Contain(unused));
    }

    [Test]
    public void AnAskDuringTheReadWaitsForThatRead()
    {
        using var started = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        int reads = 0;
        var t = Table(l => { if (l == "de") { Interlocked.Increment(ref reads); started.Set(); go.Wait(10_000); } });
        t.Get(packs, "en");
        var follow = LanguageTable.FollowAll(packs, "de");
        Assert.That(started.Wait(10_000));
        Assert.That(t.TryGet("de", out _), Is.False);
        Assert.That(t.TryGet("en", out _), Is.False, "the old language is not given for the new one's question or kept beside it");
        var asks = Enumerable.Range(0, 4).Select(_ => Task.Run(() => t.Get(packs, "de"))).ToArray();
        go.Set();
        Task.WaitAll([.. asks, follow]);
        Assert.That(reads, Is.EqualTo(1));
        Assert.That(asks.Select(a => a.Result).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void ALanguageLeftBeforeItsTurnIsNotRead()
    {
        using var go = new ManualResetEventSlim();
        var reads = new List<string>();
        var first = Table(l => { if (l == "de") go.Wait(10_000); });
        var second = Table(reads.Add);
        first.Get(packs, "en"); second.Get(packs, "en");
        var de = LanguageTable.FollowAll(packs, "de");
        var fr = LanguageTable.FollowAll(packs, "fr");
        fr.Wait();
        go.Set();
        de.Wait();
        Assert.That(reads, Is.EqualTo(new[] { "en", "fr" }));
        Assert.That(first.Get(packs, "fr").Language, Is.EqualTo("fr"), "the late read of the left language does not replace the new one");
    }

    [Test]
    public void AFailedReadIsTriedAgain()
    {
        int fails = 2;
        var t = Table(l => { if (l == "de" && fails-- > 0) throw new IOException("busy"); });
        t.Get(packs, "en");
        LanguageTable.FollowAll(packs, "de").Wait();   // the first failure: nobody's error
        Assert.Throws<IOException>(() => t.Get(packs, "de"));
        Assert.That(t.Get(packs, "de").Language, Is.EqualTo("de"));
    }

    [Test]
    public void AnotherDataFolderHasItsOwnTable()
    {
        var other = Directory.CreateDirectory(dir + "-b");
        other.CreateSubdirectory("Resource");
        try
        {
            int reads = 0;
            var t = Table(_ => reads++);
            var a = t.Get(packs, "en");
            var b = new PackSet(other.FullName);
            LanguageTable.FollowAll(b, "de")?.Wait();
            Assert.That(reads, Is.EqualTo(1), "the switch does not read a table the new data has not used");
            Assert.That(t.Get(b, "en"), Is.Not.SameAs(a));
        }
        finally { other.Delete(true); }
    }

    [Test]
    public void ReadersDuringSwitchesSeeWholeTables()
    {
        string[] languages = ["en", "de", "fr"];
        var t = new LanguageTable<string[]>("rows", (_, l) => { var rows = new string[64]; for (int i = 0; i < rows.Length; i++) { rows[i] = l; if (i == 32) Thread.Yield(); } return rows; });
        t.Get(packs, "en");
        bool stop = false;
        int bad = 0;
        var readers = Enumerable.Range(0, 3).Select(n => Task.Run(() =>
        {
            for (int i = n; !Volatile.Read(ref stop); i++)
            {
                string l = languages[i % 3];
                if (t.Get(packs, l).Any(r => r != l)) Interlocked.Increment(ref bad);
            }
        })).ToArray();
        for (int i = 0; i < 2000; i++) LanguageTable.FollowAll(packs, languages[i % 3])?.Wait();
        Volatile.Write(ref stop, true);
        Task.WaitAll(readers);
        Assert.That(bad, Is.Zero);
    }

    [Test]
    public void TheHeldTableCostsNothing()
    {
        var t = Table();
        t.Get(packs, "en");
        Assert.That(Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 100_000; i++) { t.Get(packs, "en"); t.TryGet("en", out _); t.Prefetch(packs, "en"); }
        }), Is.Zero);
    }
}
