using System.Diagnostics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The reserved words of every surface read the data set's shared string tables (<see cref="GameStrings.SharedIds"/>), and
/// <see cref="GameTables"/> shares the name tables its per-install cache holds: an npc's monologue resolved in play ($script
/// words that hold $item, $itemPlural, $map, $npc) reads no string table again once the tables are built. Before, the npc
/// scripts' own words parsed itemname and itemnameplural on the first monologue in play (a 298 ms frame). Each test opens its
/// own pack set: the read counts and the shared rows are per pack set, and the fixtures that run beside this one build their
/// tables on the shared one.
/// </summary>
[DataFixture]
public class ReservedWordsSharedTablesTests
{
    static readonly string[] Names = { "itemname", "itemnameplural", "mapname", "npcname", "npctitle", "jobname", "npcfunctionname", "stringfieldenterance" };

    [Test]
    [GameData]
    public void MonologuesReadNoTableAfterTheGameTables()
    {
        using var packs = new PackSet(DataSets.Dir());
        GameTables.Shared(packs, "en");
        var npcs = new NpcTable(packs, "en");   // the field's npc table
        Assert.That(npcs.Rows.First(), Is.Not.Null);   // the first npc a field loads reads the npc names, titles and function names
        var before = Names.ToDictionary(n => n, n => GameStrings.Reads(packs, n));
        var scripts = new NpcScriptTable(packs, new GameStrings(packs, "en"), e => FeatureElements.IsAvailable(packs, e));
        int texts = 0, words = 0;
        var sw = Stopwatch.StartNew();
        foreach (var row in npcs.Rows)
            foreach (var s in scripts.Monologues(row.Id) ?? Array.Empty<NpcScriptTable.Script>())
                foreach (var c in s.Contents)
                {
                    texts++;
                    if (c.Text?.Contains('$') == true) words++;
                    scripts.Resolve(c.Text ?? "", "x", 0);
                }
        TestContext.Out.WriteLine($"{DataSets.Var}: {texts} monologue texts ({words} with words) resolved in {sw.ElapsedMilliseconds} ms");
        Assert.That(words, Is.GreaterThan(1000), "the monologues hold reserved words");
        foreach (var n in Names)
            Assert.That(GameStrings.Reads(packs, n) - before[n], Is.EqualTo(0), n + ": read again after the game tables");
    }

    [Test]
    [GameData]
    public void SharedItemNamesAreTheTableRows()
    {
        using var packs = new PackSet(DataSets.Dir());
        GameTables.Shared(packs, "en");
        var strings = new GameStrings(packs, "en");
        var words = new ReservedWords(new GameStrings(packs, "en"), null);
        // and the dungeon room names (GameTables.FieldEnteranceName reads them by number: "1006" and "00001006" are one room)
        foreach (var n in new[] { "itemname", "itemnameplural", "stringfieldenterance" })
        {
            var table = strings.Table(n, "name");
            // the client's int view (CStringTable FUN_141814310): empty rows skipped, SetAt by the number the id parses to, the
            // later row winning. Two rows of one number have one text (KMS npcname: 02040998 and 2040998), so the rows' order
            // never changes a name
            var ids = new Dictionary<int, string>();
            List<string> same = new(), differ = new();
            foreach (var (k, v) in table)
            {
                if (string.IsNullOrEmpty(v) || !int.TryParse(k, out int id)) continue;
                if (ids.TryGetValue(id, out var had)) (had == v ? same : differ).Add(k);
                ids[id] = v;   // SetAt: the later row
            }
            if (same.Count != 0) TestContext.Out.WriteLine($"{DataSets.Name}: {n} rows whose number an earlier row with the same text has: {string.Join(" ", same)}");
            Assert.That(differ, Is.Empty, n + ": ids that parse to a number an earlier row with another text has");
            Assert.That(ids, Is.Not.Empty, n);
            var shared = strings.SharedIds(n);
            Assert.That(shared.Count, Is.EqualTo(ids.Count), n);
            foreach (var (id, v) in ids)
                if (!shared.TryGetValue(id, out var sv) || sv != v) Assert.Fail($"{n} {id}: shared row differs");
            foreach (var id in ids.Keys.Take(500)) Assert.That(words.Lookup(n, id), Is.EqualTo(ids[id]), $"{n} {id}");
        }
    }
}
