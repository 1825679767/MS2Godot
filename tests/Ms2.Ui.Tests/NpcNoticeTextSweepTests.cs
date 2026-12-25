using System.Text.RegularExpressions;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The text of an NpcNotice (CSceneStateGame::OnNpcNotice @0x141738430, scenestategame.cpp:9145-9215): modes 0 and 3 read it
/// through CServerStringGroup::GetString (@0x14087ede0) of the npc AI group, which applies ReplaceValueWords inside the lookup.
/// The list is every key of stringNpcAi.xml on every data set (the boss announce keys among them).
/// </summary>
[DataFixture]
public class NpcNoticeTextSweepTests
{
    static readonly Regex Word = new(@"\$[A-Za-z0-9]+", RegexOptions.Compiled);

    [Test, GameData]
    public void EveryNpcAiStringReadsAsTheClientsLookup()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = new GameTables(packs, DataSets.Var == "MS2_DATA" ? "kr" : "en");
        string path = new[] { "kr", "en", "cn" }.Select(l => $"string/{l}/stringnpcai.xml").FirstOrDefault(p => packs.Exists("Xml", p));
        Assert.That(path, Is.Not.Null, DataSets.Var);
        var group = tables.NpcAiStrings;
        var doc = GameStrings.Parse(packs.Read("Xml", path));
        var ids = doc.Root.Elements("key").Select(k => (string)k.Attribute("id")).Where(i => !string.IsNullOrEmpty(i)).Distinct().ToList();
        int withWords = 0, rawLeft = 0, notice = 0, again = 0;
        var missing = new List<string>();
        var bad = new List<string>();
        foreach (var id in ids)
        {
            string raw = group.GetString($"${id}$");
            string text = tables.ServerText(group, $"${id}$", "Kim");
            if (raw.StartsWith("NO KEY") || text.StartsWith("NO KEY")) { missing.Add(id); continue; }
            if (raw.Contains('$')) withWords++;
            if (Word.IsMatch(raw)) rawLeft++;
            if (text.Contains("$MyPCName")) bad.Add($"{id}: the name word is left: {text}");
            if (raw.Contains("$MyPCName") && !text.Contains("Kim")) bad.Add($"{id}: the name is not in: {text}");
            // the system text and the chat line replace again: the second pass changes nothing the first left
            if (tables.ReservedWords.ReplaceValueWords(text, "Kim") != text) again++;
            if (id.EndsWith("_Grab", StringComparison.Ordinal) || id.Contains("Boss", StringComparison.Ordinal)) notice++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {ids.Count} npc AI strings ({path}); {withWords} carry a $ word before the replacement ({rawLeft} a value word); " +
            $"{notice} boss keys; {again} change on a second replacement; {missing.Count} the lookup cannot read");
        Assert.That(ids.Count, Is.GreaterThan(0));
        Assert.That(missing, Is.Empty);
        Assert.That(again, Is.Zero, "the system text and the chat line replace the words again: a second pass must change nothing");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    /// <summary>A key that is not in the group gives the client's "NO KEY" text, and a plain text is returned as it is.</summary>
    [Test, GameData]
    public void LookupKeepsPlainTextAndFlagsAnUnknownKey()
    {
        var tables = new GameTables(TestData.Packs(DataSets.Dir()), DataSets.Var == "MS2_DATA" ? "kr" : "en");
        var group = tables.NpcAiStrings;
        Assert.That(tables.ServerText(group, "plain line", "Kim"), Is.EqualTo("plain line"));
        Assert.That(tables.ServerText(group, "$NoSuchKey$", "Kim"), Is.EqualTo("NO KEY : $NoSuchKey$"));
        group.SetString("Hello", "Hi $MyPCName$");
        Assert.That(tables.ServerText(group, "$Hello$", "Kim"), Is.EqualTo("Hi Kim"));
    }
}
