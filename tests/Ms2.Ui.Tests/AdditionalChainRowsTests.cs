using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An additional effect level's chain rows the client's PreloadAdditional walks (skilldatatablecli.cpp:194-232): its
/// &lt;Additional&gt; rows (AdditionalActionAdditional::Load, additionalactionadditional.cpp:589) and &lt;Skill&gt; rows
/// (AdditionalActionSkill::Load :670). GMS2 additionaleffect/*.xml writes them as &lt;conditionSkill&gt; and &lt;splashSkill&gt;.
/// KMS additional/101.xml and GMS2 additionaleffect/10100121.xml, 10100051.xml carry the same rows.
/// </summary>
[DataFixture]
public class AdditionalChainRowsTests
{
    [Test]
    [GameData]
    public void TheLevelsAdditionalAndSkillRowsAreRead()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new GameTables(packs, "en").Additional;
        var chained = t.GetLevel(10100121, 1);
        Assert.That(chained, Is.Not.Null);
        Assert.That(chained.Additionals, Is.EqualTo(new (uint, ushort)[] { (10100122, 1) }));
        Assert.That(chained.Skills, Is.Empty);
        var splash = t.GetLevel(10100051, 1);
        Assert.That(splash, Is.Not.Null);
        Assert.That(splash.Skills, Is.EqualTo(new (uint, ushort)[] { (10100052, 1) }));
        Assert.That(splash.Additionals, Is.Empty);
    }
}
