using System.Xml.Linq;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

[DataFixture]
public class BoldWordsTests
{
    static ReservedWords Words()
    {
        var w = new ReservedWords { QuestName = id => "q" + id };
        w.AddTable(ReservedWords.FieldEnterance, XDocument.Parse("<ms2><key id='7' name='dungeon seven'/></ms2>"), null);
        w.AddTable(ReservedWords.PetCollectGroupName, XDocument.Parse("<ms2><key id='3' name='group three'/></ms2>"), null);
        w.AddTable(ReservedWords.NpcName, XDocument.Parse("<ms2><key id='5' name='npc five'/></ms2>"), null);
        return w;
    }

    [Test]
    public void LinkWordsWrapTheObjectText()
    {
        var w = Words();
        Assert.That(w.ReplaceBoldWords("a $dungeonTitle:7$ b"), Is.EqualTo("a <u><a href='event:dungeon,7'><FONT color='#5c2b00'>dungeon seven</FONT></a></u> b"));
        Assert.That(w.ReplaceBoldWords("$quest:9$"), Is.EqualTo("<u><a href='event:quest,9'><FONT color='#5c2b00'>q9</FONT></a></u>"));
        Assert.That(w.ReplaceBoldWords("$petCollectGroup:3$"), Is.EqualTo("<u><a href='event:petCollectGroup,3'><FONT color='#5c2b00'>group three</FONT></a></u>"));
    }

    /// <summary>Lists ask for thousands of names, most without a word: such a text is given back itself.</summary>
    [Test]
    public void ATextWithoutAWordIsNotCopied()
    {
        var w = Words();
        string name = new('a', 3), one = "3$ a";
        Assert.That(w.ReplaceObjectWords(name), Is.SameAs(name));
        Assert.That(w.ReplaceValueWords(name), Is.SameAs(name));
        Assert.That((w.ReplaceObjectWords(null), w.ReplaceValueWords(null)), Is.EqualTo(("", "")));
        Assert.That((w.ReplaceObjectWords(one), w.ReplaceValueWords(one)), Is.EqualTo((one, one)), "a sign alone is no word");
        Assert.That(w.ReplaceObjectWords("a $npcName:5$"), Is.EqualTo("a npc five"));
    }

    [Test]
    public void ZeroIdsAndUnknownWords()
    {
        var w = Words();
        Assert.That(w.ReplaceBoldWords("$dungeonTitle:0$$quest:0$$map:0$$item:0$"), Is.Empty);
        Assert.That(w.ReplaceBoldWords("x $nothing:1$ y"), Is.EqualTo("x $nothing:1$ y"));
        Assert.That(w.ReplaceBoldWords("one $ dollar"), Is.EqualTo("one $ dollar"));
    }

    [Test]
    public void NpcsAreTextWithoutTheDictionaryFeature()
    {
        var w = Words();
        Assert.That(w.FeatureEnabled(ReservedWords.GameDictionaryFeature), Is.False);
        Assert.That(w.ReplaceBoldWords("$npcName:5$"), Is.EqualTo(w.ReplaceObjectWords("$npcName:5$")));
    }

    [Test]
    [GameData]
    public void RealQuestDescriptionHasItsWordsReplaced()
    {
        var data = DataSets.Dir();
        using var packs = new PackSet(data);
        var t = QuestTable.Load(packs, new Ms2.Formats.World.GameStrings(packs, "en").Languages, "KR", _ => true);
        string desc = t.QuestDesc(40002710);
        TestContext.Out.WriteLine(desc);
        Assert.That(desc, Is.Not.Empty);
        Assert.That(desc, Does.Not.Contain("$npcName"));
        Assert.That(desc, Does.Not.Contain("$map:"));
        Assert.That(t.QuestDesc(1), Is.Empty, "no row");
    }
}
