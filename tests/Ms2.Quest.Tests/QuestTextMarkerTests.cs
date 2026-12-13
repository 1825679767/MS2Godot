using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// A quest text field that is a localisation marker takes the first later language's real text: an empty field of a language
/// in between is no text (stringtable.cpp:1102 keeps no empty row), so it does not end the search with "".
/// </summary>
public class QuestTextMarkerTests
{
    [Test]
    public void AnEmptyFieldOfALaterLanguageLeavesTheMarkerForTheNextOne()
    {
        var first = new QuestDescription { Name = "QUESTDESCRIPTION_1_NAME", Desc = "QUESTDESCRIPTION_1_DESC", Manual = new[] { "QUESTDESCRIPTION_1_MANUAL" } };
        var empty = new QuestDescription { Name = "", Desc = "", Manual = System.Array.Empty<string>() };
        var real = new QuestDescription { Name = "name", Desc = "desc", Manual = new[] { "line" } };
        first.FillMarkers(empty);
        first.FillMarkers(real);
        first.ClearMarkers();
        Assert.That(first.Name, Is.EqualTo("name"));
        Assert.That(first.Desc, Is.EqualTo("desc"));
        Assert.That(first.Manual, Is.EqualTo(new[] { "line" }));
    }

    [Test]
    public void AMarkerNoLanguageHasTextForIsEmpty()
    {
        var first = new QuestDescription { Name = "QUESTDESCRIPTION_1_NAME", Manual = new[] { "QUESTDESCRIPTION_1_MANUAL" } };
        first.FillMarkers(new QuestDescription { Name = "QUESTDESCRIPTION_1_NAME:[F]Feature01" });
        first.ClearMarkers();
        Assert.That(first.Name, Is.EqualTo(""));
        Assert.That(first.Manual, Is.Empty);
    }

    [Test]
    public void AnEnglishRowReplacesKoreanTextOfAnEarlierLanguage()
    {
        var first = new QuestDescription { Name = "\uD3EC\uB8E8\uB098", Desc = "\uC124\uBA85", Complete = "\uC644\uB8CC", Manual = new[] { "\uBAA9\uD45C" } };
        var english = new QuestDescription { Name = "Runa", Desc = "text", Complete = "done", Manual = new[] { "goal" } };
        first.FillMarkers(english);
        Assert.That(first.Name, Is.EqualTo("Runa"));
        Assert.That(first.Desc, Is.EqualTo("text"));
        Assert.That(first.Complete, Is.EqualTo("done"));
        Assert.That(first.Manual, Is.EqualTo(new[] { "goal" }));
    }

    [Test]
    public void KoreanTextIsNotReplacedByKoreanTextOrAnEmptyField()
    {
        var first = new QuestDescription { Name = "\uD3EC\uB8E8\uB098", Desc = "\uC124\uBA85", Manual = new[] { "\uBAA9\uD45C" } };
        first.FillMarkers(new QuestDescription { Name = "\uB2E4\uB978", Desc = "", Manual = new[] { "\uB2E4\uB978" } });
        Assert.That(first.Name, Is.EqualTo("\uD3EC\uB8E8\uB098"));
        Assert.That(first.Desc, Is.EqualTo("\uC124\uBA85"));
        Assert.That(first.Manual, Is.EqualTo(new[] { "\uBAA9\uD45C" }));
    }

    [Test]
    public void EnglishTextIsNeverReplacedAndAParticleTokenIsNotKorean()
    {
        var english = new QuestDescription { Name = "Find $npcName:11000001$ $pp:\uC774,\uAC00$", Desc = "own" };
        english.FillMarkers(new QuestDescription { Name = "later", Desc = "later" });
        Assert.That(english.Name, Is.EqualTo("Find $npcName:11000001$ $pp:\uC774,\uAC00$"), "the token's particles are not Korean text");
        Assert.That(english.Desc, Is.EqualTo("own"));
        Assert.That(GameStrings.IsKorean("Find $pp:\uC774,\uAC00$ it"), Is.False);
        Assert.That(GameStrings.IsKorean("\uD3EC\uB8E8\uB098 $pp2:\uC744,\uB97C$"), Is.True);
    }

    [Test]
    public void KoreanTextStaysWhenKrIsTheFirstLanguage()
    {
        var first = new QuestDescription { Name = "\uD3EC\uB8E8\uB098", Desc = "\uC124\uBA85", Complete = "QUESTDESCRIPTION_1_COMPLETE", Manual = new[] { "\uBAA9\uD45C" } };
        var english = new QuestDescription { Name = "Runa", Desc = "text", Complete = "done", Manual = new[] { "goal" } };
        first.FillMarkers(english, koreanGivesWay: false);
        Assert.That(first.Name, Is.EqualTo("\uD3EC\uB8E8\uB098"), "the kr folder's own text is not replaced by the en folder's");
        Assert.That(first.Desc, Is.EqualTo("\uC124\uBA85"));
        Assert.That(first.Manual, Is.EqualTo(new[] { "\uBAA9\uD45C" }));
        Assert.That(first.Complete, Is.EqualTo("done"), "a marker still takes the next language's text");
    }
}
