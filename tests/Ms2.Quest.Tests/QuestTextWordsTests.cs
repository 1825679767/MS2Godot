using System.Xml.Linq;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// The words a quest text takes from the string tables are replaced the way the client does when its quest table loads
/// (FUN_1416e43d0, questuidata.cpp:160-172) and its string tables load (stringtable.cpp:640).
/// </summary>
public class QuestTextWordsTests
{
    static QuestTable Table()
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_replace_item" ? "I[{0}]" : "" };
        t.AddQuests(XDocument.Parse(@"<ms2><quest id=""1""><basic />
              <condition type=""item_exist"" code=""41"" value=""2"" /></quest></ms2>"));
        t.BuildIndexes();
        t.Words.AddTable(ReservedWords.SkillName, XDocument.Parse(@"<ms2><key id=""10900031"" name=""Slash"" /><key id=""10900151"" name=""Dash"" /></ms2>"), null);
        t.Words.AddTable(ReservedWords.JobName, XDocument.Parse(@"<ms2><key id=""100"" name=""Knight"" /></ms2>"), null);
        t.Words.AddTable(ReservedWords.NpcFunctionName, XDocument.Parse(@"<ms2><key id=""5"" name=""Shop"" /></ms2>"), null);
        t.Words.AddTable(ReservedWords.NpcName, XDocument.Parse(@"<ms2><key id=""40000022"" name=""Cavan"" /></ms2>"), null);
        t.Words.AddTable(ReservedWords.ItemName, XDocument.Parse(@"<ms2><key id=""41"" name=""$npcName:40000022$'s Satchel"" /></ms2>"), null);
        t.Words.ResolveTables();
        t.AddDescriptions(XDocument.Parse(@"<ms2>
            <quest questID=""1"" name=""Practice using the $skill:10900031$ or $skill:10900151$"" desc=""A $job:100$ asks"" descFameUI=""Use $skill:10900031$, see $npcFunction:5$"" /></ms2>"));
        return t;
    }

    [Test]
    public void TheSummaryTakesItsSkillWords()
    {
        Assert.That(Table().QuestSummary(1, 0, null), Is.EqualTo("Practice using the Slash or Dash"));
    }

    [Test]
    public void TheDescriptionsTakeJobAndFunctionWords()
    {
        var t = Table();
        Assert.That(t.QuestDesc(1), Is.EqualTo("A Knight asks"));
        Assert.That(t.QuestDescFameUI(1), Is.EqualTo("Use Slash, see Shop"));
    }

    /// <summary>Rw_ItemPlural, Rw_NpcPlural and Rw_NpcNamePlural (reservedwordtable.cpp:575-630 and 847-851): Korean, Japanese and Chinese
    /// read the names themselves, whatever the plural tables hold.</summary>
    [TestCase("jp", "Snail", "Leaf")]
    [TestCase("cn", "Snail", "Leaf")]
    [TestCase("en", "Snails", "Leaves")]
    [TestCase("de", "Snails", "Leaves")]
    [TestCase("kr", "Snails", "Leaves")]      // Korean files with English text in their kr folder
    public void ThePluralWordsReadTheNamesWhereALanguageHasNoPlurals(string language, string npc, string item)
    {
        var words = new ReservedWords();
        words.AddTable(ReservedWords.NpcName, XDocument.Parse(@"<ms2><key id=""7"" name=""Snail"" /></ms2>"), null);
        words.AddTable(ReservedWords.NpcNamePlural, XDocument.Parse(@"<ms2><key id=""7"" name=""Snails"" /></ms2>"), null);
        words.AddTable(ReservedWords.ItemName, XDocument.Parse(@"<ms2><key id=""8"" name=""Leaf"" /></ms2>"), null);
        words.AddTable(ReservedWords.ItemNamePlural, XDocument.Parse(@"<ms2><key id=""8"" name=""Leaves"" /></ms2>"), null);
        words.BuildPlurals([language]);
        words.ResolveTables();
        Assert.That(words.ReplaceObjectWords("$npcNamePlural:7$ $itemPlural:8$"), Is.EqualTo(npc + " " + item));
    }

    /// <summary>With Korean text the names themselves, whatever stands in the plural tables: the name with the marker, the marker alone,
    /// a row in English, or none.</summary>
    [Test]
    public void ThePluralWordsReadTheNamesOfKoreanText()
    {
        const string Name = "\uB2EC\uD33D\uC774";
        var words = new ReservedWords();
        words.AddTable(ReservedWords.NpcName, XDocument.Parse($@"<ms2><key id=""1"" name=""{Name}"" /><key id=""2"" name=""{Name}"" /><key id=""3"" name=""{Name}"" /><key id=""4"" name=""{Name}"" /></ms2>"), null);
        words.AddTable(ReservedWords.NpcNamePlural, XDocument.Parse($@"<ms2><key id=""1"" name=""{Name}:s"" /><key id=""2"" name="":s"" /><key id=""3"" name=""Snails"" /></ms2>"), null);
        words.BuildPlurals(["kr"]);
        words.ResolveTables();
        Assert.That(words.ReplaceObjectWords("$npcNamePlural:1$ $npcNamePlural:2$ $npcNamePlural:3$ $npcNamePlural:4$"), Is.EqualTo($"{Name} {Name} {Name} {Name}"));
    }

    [Test]
    public void ARowNamingItselfEndsWithThatWordEmpty()
    {
        var w = new ReservedWords();
        w.AddTable(ReservedWords.ItemName, XDocument.Parse(@"<ms2><key id=""7"" name=""Box of $item:7$"" /></ms2>"), null);
        w.ResolveTables();
        Assert.That(w.Get(ReservedWords.ItemName, 7), Is.EqualTo("Box of "));
    }

    [Test]
    public void AnItemNameHoldingAWordReadsReplaced()
    {
        Assert.That(Table().ConditionText(1, 0, null), Is.EqualTo("I[Cavan's Satchel]"));
    }
}
