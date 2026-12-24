using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// G24 — split skill/additional strings (D9): GMS2 has skillname.xml (854 keys) plus skillname_1.xml.. and
/// korskilldescription_1.xml (a filled uiDescription per skill level), and no stringskilldescription.xml. GMS2
/// skillname_1.xml has 10000001 "Hammer Blow" and koradditionaldescription_1.xml 10000031 level 1 "Headbutt". KMS
/// skillname.xml drops no names. GameTables reads the split names and additional descriptions, and the skill tooltip's
/// description takes the GMS2 level's row (GameTables.Gms2SkillDescription).
/// </summary>
[DataFixture]
public class RcG24StringSplitTests
{
    [Test]
    [GameData("kms")]
    public void TheKmsSkillNameIsUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        Assert.That(GameTables.Shared(packs, "en").SkillName(10000001), Is.Not.Empty, "kms string/en/skillname.xml");
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2SplitNamesAndDescriptionsLoad()
    {
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        Assert.That(g.SkillName(10000001), Is.EqualTo("Hammer Blow"), "gms string/en/skillname_1.xml");
        Assert.That(g.SkillDescriptionText(10000001), Is.Null, "the GMS2 data has no stringskilldescription.xml");
        Assert.That(Ms2.Ui.Skills.SkillTooltip.Description(g, 10000001, 1), Is.EqualTo(Raw(packs, "korskilldescription_1.xml", 10000001, 1)).And.Not.Empty,
            "gms string/en/korskilldescription_1.xml level 1");
        // each level has its own filled text (the KMS text is one template filled from the level's stringParam)
        Assert.That(Ms2.Ui.Skills.SkillTooltip.Description(g, 10500001, 2), Is.EqualTo(Raw(packs, "korskilldescription_50.xml", 10500001, 2))
            .And.Not.EqualTo(Ms2.Ui.Skills.SkillTooltip.Description(g, 10500001, 1)));
        Assert.That(g.AdditionalDescription(10000031, 1, "name"), Is.EqualTo("Headbutt"), "gms string/en/koradditionaldescription_1.xml");
    }

    /// <summary>The global tooltip reads "uiDescription" (ASTooltip::SetSkillDescription @gms 0x1405413a0) of exactly the level
    /// asked for (CStringTable::FUN_141815160, stringtable.cpp:1526: no fall back to a lower level, as the Korean one has); the
    /// Korean tooltip reads "name" of the skill's one row, filled for the level.</summary>
    [Test]
    [GameData]
    public void EverySkillLevelShowsItsClientsDescription()
    {
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        bool gms2 = DataSets.Name == "gms2";
        var rows = new Dictionary<(uint, int), string>();
        if (gms2)
            foreach (var n in packs.List("Xml").Where(n => n.StartsWith("string/en/korskilldescription", StringComparison.OrdinalIgnoreCase)))
                foreach (var e in Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", n)).Root.Elements("key"))
                    if (uint.TryParse((string)e.Attribute("id"), out uint id) && (string)e.Attribute("uiDescription") is { Length: > 0 } text)
                        rows[(id, (int?)e.Attribute("level") ?? 1)] = text.Replace("\\n", "\n");
        int shown = 0, none = 0;
        var wrong = new List<string>();
        foreach (var s in g.Skills.Skills.Values)
            foreach (var lv in s.Levels)
            {
                string text = Ms2.Ui.Skills.SkillTooltip.Description(g, s.Id, lv.Level);
                if (text.Length != 0) shown++; else none++;
                if (gms2 ? text != rows.GetValueOrDefault((s.Id, lv.Level), "") : text.Length != 0 && string.IsNullOrEmpty(g.SkillDescriptionText(s.Id)))
                    wrong.Add($"{s.Id}/{lv.Level}");
            }
        TestContext.Out.WriteLine($"{shown} levels with a text, {none} without, {wrong.Count} wrong");
        Assert.That(shown, Is.GreaterThan(500));
        Assert.That(wrong, Is.Empty, string.Join(", ", wrong.Take(20)));
    }

    /// <summary>The raw uiDescription of a GMS2 row ("\\n" as a line break), "" without one.</summary>
    static string Raw(PackSet packs, string file, uint id, int level) =>
        ((string)Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", "string/en/" + file)).Root.Elements("key")
            .FirstOrDefault(e => (string)e.Attribute("id") == id.ToString() && (string)e.Attribute("level") == level.ToString())?.Attribute("uiDescription") ?? "")
            .Replace("\\n", "\n");
}
