using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// QuestKinds.Background reads the quest table columns on a pool thread: making it returns before the read ends and the read
/// never runs on the caller's thread (the lazy read it replaces parsed every quest file inside the first lookup, a long frame of
/// play); a lookup waits for the read; a failed read reports once, on the lookup's thread, and finds nothing.
/// </summary>
[DataFixture]
public class QuestKindsBackgroundTests
{
    [Test]
    public void ReadsOffTheCallersThread()
    {
        using var gate = new ManualResetEventSlim(false);
        int caller = Environment.CurrentManagedThreadId, reader = 0;
        var kinds = new QuestKinds.Background(() =>
        {
            reader = Environment.CurrentManagedThreadId;
            Assert.That(gate.Wait(TimeSpan.FromSeconds(10)), Is.True, "the test released the read");
            return new Dictionary<int, (int, int, int, int)> { [10002001] = (0, 0, 0, 0), [50100120] = (9, 2, 0, 0) };
        }, e => Assert.Fail(e.Message));

        Assert.That(kinds.Done, Is.False, "making it returned while the read was held");
        gate.Set();
        Assert.That(kinds.Get(50100120), Is.EqualTo(((int, int, int, int)?)(9, 2, 0, 0)));
        Assert.That(kinds.Get(1), Is.Null);
        Assert.That(kinds.Done, Is.True);
        Assert.That(reader, Is.Not.EqualTo(caller), "the read ran on the caller's thread");
    }

    /// <summary>The columns the quest packets use against the quest table's own read, for every quest of the data; the daily missions'
    /// reset needs each guide type.</summary>
    [Test, GameData]
    public void TheGuideTypesAreTheQuestTables()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var rows = QuestKinds.Load(packs);
        var seen = new HashSet<int>();
        var read = new HashSet<int>();
        int n = 0;
        foreach (var name in packs.List("Xml").Where(f => f.StartsWith("quest/", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            System.Xml.Linq.XDocument doc;
            try { doc = System.Xml.Linq.XDocument.Parse(Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", name))); } catch (System.Xml.XmlException) { continue; }
            foreach (var guide in doc.Descendants("guide"))
            {
                string type = ((string)guide.Attribute("guideType") ?? "").ToLowerInvariant();
                if (type.Length == 0 || !int.TryParse((string)guide.Parent?.Element("basic")?.Attribute("questID"), out int id) || !rows.TryGetValue(id, out var row) || !read.Add(id)) continue;
                if (type is "daily_pick_once" or "daily_pick_repeat" or "mission_point")
                    Assert.That(row.GuideType, Is.EqualTo(type switch { "daily_pick_once" => 3, "daily_pick_repeat" => 4, _ => 5 }), "quest " + id);
                seen.Add(row.GuideType);
                n++;
            }
        }
        Assert.That(n, Is.GreaterThan(0), "no quest of the data has a guide");
        Assert.That(seen.Any(t => t is 3 or 4 or 5), Is.True, "no daily mission in the data");
    }

    [Test]
    public void FailedReadFindsNothing()
    {
        int failed = 0, reportedOn = 0, caller = Environment.CurrentManagedThreadId;
        var kinds = new QuestKinds.Background(() => throw new InvalidOperationException("no packs"),
            _ => { Interlocked.Increment(ref failed); reportedOn = Environment.CurrentManagedThreadId; });
        Assert.That(kinds.Get(10002001), Is.Null);
        Assert.That(kinds.Get(10002002), Is.Null);
        Assert.That(failed, Is.EqualTo(1));
        // the game's report prints through the engine: on the pool thread it could run while the engine shuts down
        Assert.That(reportedOn, Is.EqualTo(caller), "the failure was reported on the pool thread");
    }
}
