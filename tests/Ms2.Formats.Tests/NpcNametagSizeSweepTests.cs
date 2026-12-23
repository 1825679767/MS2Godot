using System.Text;
using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The name tags draw every npc's name at the name line's own size, 18. The KMS client hands setData that size for every npc
/// (NpcDataCli @0x140a7c950); the GMS2 client hands the npc file's nametagSize (CNpc::vfunc_82 @0x141090030; 0 keeps the line's own).
/// The files with another size (24 on 15 npcs) all have nametag 0, and an npc without nametag gets no tag, so none of them is
/// ever drawn. This holds the data to that: an npc with a tag of another size needs the size read.
/// </summary>
[DataFixture]
public class NpcNametagSizeSweepTests
{
    static readonly Regex Tag = new("\\bnametag=\"(\\d+)\""), Size = new("\\bnametagSize=\"(\\d+)\"");

    [Test]
    [GameData]
    public void NoNpcWithANameTagNamesAnotherSize()
    {
        using var packs = new PackSet(DataSets.Dir());
        int files = 0;
        var hidden = new List<string>();
        var shown = new List<string>();
        foreach (var entry in packs.List("Xml").Where(e => (e.StartsWith("npc/", StringComparison.Ordinal) || e.StartsWith("npcdata/", StringComparison.Ordinal))
                     && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            files++;
            var text = Encoding.UTF8.GetString(packs.Read("Xml", entry));
            if (!Size.Matches(text).Any(m => m.Groups[1].Value is not ("0" or "18"))) continue;
            (Tag.Matches(text).Any(m => m.Groups[1].Value != "0") ? shown : hidden).Add(entry);
        }
        TestContext.Progress.WriteLine($"nametagSize ({DataSets.Name}): {files} files, another size without a tag {hidden.Count}, with one {shown.Count}");
        Assert.That(files, Is.GreaterThan(0));
        Assert.That(shown, Is.Empty);
    }
}
