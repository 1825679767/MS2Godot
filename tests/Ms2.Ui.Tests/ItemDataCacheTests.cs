using System.Globalization;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The install cache of the item files (<see cref="ItemDataTable.BuildCache"/>): every row of every itemdata/&lt;nnn&gt;.xml read
/// back from its cache body is the parse's row field for field (Snapshot.Diff), and the cache answers the same ids.
/// </summary>
[DataFixture]
public class ItemDataCacheTests
{
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryCachedItemRowIsTheParsedRow(string env)
    {
        if (env == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS data keeps its items in itemdata/<nnn>.xml, GMS2 data does not");
        using var packs = new PackSet(DataSets.DirOf(env));
        int files = 0, rows = 0;
        var bad = new List<string>();
        foreach (var name in packs.List("Xml"))
        {
            if (!name.StartsWith("itemdata/", StringComparison.Ordinal) || !name.EndsWith(".xml", StringComparison.Ordinal)) continue;
            if (!int.TryParse(name.AsSpan(9, name.Length - 13), NumberStyles.None, CultureInfo.InvariantCulture, out int file)) continue;
            files++;
            if (ItemDataTable.CheckFile(packs, file, out int n) is { } d) bad.Add($"{name}: {d}");
            rows += n;
        }
        TestContext.Out.WriteLine($"{env}: {files} item files, {rows} rows compared");
        Assert.That(bad, Is.Empty);
        if (env == "MS2_DATA") Assert.That(rows, Is.GreaterThan(1000), "the KMS data keeps its items in itemdata/<nnn>.xml");
    }
}
