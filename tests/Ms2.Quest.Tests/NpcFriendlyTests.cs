using System.Linq;
using System.Runtime.CompilerServices;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>The npc table's rows and the npc files agree on what the Bold words take from them.</summary>
[DataFixture]
public class NpcFriendlyTests
{
    /// <summary>
    /// Every GMS2 npc file: the friendly value the npc table holds is the one the Bold words read from the file's picked environment
    /// (the GMS2 exe's npc reader @0x1403fd8a0 reads friendly from the environment's &lt;basic&gt;, 0x1403fde2c), so taking it from the
    /// table changes no Bold word.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void TheNpcTableHoldsTheFriendlyValueOfEveryNpcFile()
    {
        using var packs = new PackSet(DataSets.Dir());
        var rows = PerFileTable.Rows(packs, "npc/", "npc");
        Assert.That(rows, Is.Not.Null, "GMS2 has npc/<id>.xml files");
        var table = NpcTable.For(packs, "en");
        Assert.That(NpcTable.Held(packs), Is.SameAs(table), "the held table is the one For built");
        int files = 0, missing = 0, differ = 0;
        var examples = new List<string>();
        foreach (var n in rows.Root.Elements("npc"))
        {
            files++;
            long id = long.Parse((string)n.Attribute("id"));
            var env = n.Element("environment");
            int friendly = FieldMissions.Int((string)(env?.Element("basic")?.Attribute("friendly") ?? env?.Attribute("friendly")));
            var row = id <= int.MaxValue ? table.Find((int)id) : null;
            if (row == null) { missing++; if (examples.Count < 5) examples.Add($"{id}: no row"); }
            else if (row.Friendly != friendly) { differ++; if (examples.Count < 5) examples.Add($"{id}: file {friendly}, table {row.Friendly}"); }
        }
        TestContext.Out.WriteLine($"{files} npc files, {missing} without a table row, {differ} with another friendly value");
        Assert.That(files, Is.GreaterThan(10000));
        Assert.That(missing + differ, Is.Zero, string.Join("; ", examples));
    }
}
