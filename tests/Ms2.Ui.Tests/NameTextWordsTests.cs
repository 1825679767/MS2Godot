using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Names and descriptions that go to a window as the string table has them. The German and Portuguese texts have the player's
/// gender in them ("Titel: $male:Fischer,female:Fischerin$") and the Korean ones a particle after a name; the original shows
/// the gender words as written, here they are shown in their form.
/// </summary>
[DataFixture]
public class NameTextWordsTests
{
    static readonly Regex FormWord = new(@"\$(male|female|ppr|pp2|pp):");

    /// <summary>The ids of a string file's rows whose text has a form word.</summary>
    static List<int> Rows(PackSet packs, string lang, string file, string attr)
    {
        string entry = $"string/{lang}/{file}.xml";
        if (!packs.Exists("Xml", entry)) return new();
        return GameStrings.Parse(packs.Read("Xml", entry)).Root.Elements("key")
            .Where(e => FormWord.IsMatch((string)e.Attribute(attr) ?? ""))
            .Select(e => int.TryParse((string)e.Attribute("id"), out int id) ? id : 0).Where(id => id != 0).Distinct().ToList();
    }

    [Test, GameData]
    public void NoTextShowsAGenderOrParticleWord()
    {
        using var packs = new PackSet(DataSets.Dir());
        var bad = new List<string>();
        int read = 0;
        foreach (string lang in new[] { "de", "pt", "en", "kr", "jp", "cn" })
        {
            if (!packs.Exists("Xml", $"string/{lang}/itemname.xml")) continue;
            var tables = new GameTables(packs, lang);
            int? gender = null;
            tables.ReservedWords.LocalPlayerGender = () => gender;
            var forms = new Dictionary<string, string>();
            void All(string file, string attr, Func<int, string> text)
            {
                foreach (int id in Rows(packs, lang, file, attr))
                    foreach (int? g in new int?[] { null, 0, 1 })
                    {
                        gender = g;
                        string shown = text(id);
                        read++;
                        if (FormWord.IsMatch(shown)) bad.Add($"{lang} {file} {id}: {shown}");
                        if (g == null) forms[file + id] = shown;                    // no player yet: the first form, never a hole
                        else if (g == 0) Assert.That(shown, Is.EqualTo(forms[file + id]), $"{lang} {file} {id}");
                    }
            }
            All("itemname", "name", tables.ItemName);
            All("itemname", "name", id => tables.StringTableText(1, id));
            All("nametagsymboldesc", "name", tables.NametagSymbolDesc);
            All("stringfieldenterance", "uiDescription", id => tables.StringTableText(0x15, id));
            All("stringcolorpalettedesc", "name", id => tables.StringTableText(0x49, id));
            All("achievename", "name", id => tables.StringTableText(0x18, id));
            All("koritemdescription", "guideDescription", id => tables.ItemDescription(id, "guideDescription"));
            All("koritemdescription", "tooltipDescription", id => tables.ItemDescription(id, "tooltipDescription"));
            string common = $"string/{lang}/stringcommon.xml";
            foreach (var key in GameStrings.Parse(packs.Read("Xml", common)).Root.Elements("key").Select(e => (string)e.Attribute("id")).Where(k => k != null).Distinct())
                foreach (int g in new[] { 0, 1 })
                {
                    gender = g;
                    string shown = tables.Common(key) ?? "";
                    if (shown.Contains("$male") || shown.Contains("$female")) bad.Add($"{lang} stringcommon {key}: {shown}");
                }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {read} texts with a form word read");
        Assert.That(read, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, $"{bad.Count} texts");
    }

    [Test]
    public void OnlyTheGenderWordsAreReplaced()
    {
        var rw = new ReservedWords(null, null);
        const string text = "$male:Fischer,female:Fischerin$ $MyPCName$ $key:57$";
        Assert.That(rw.ReplaceGenderForms(text), Is.EqualTo("Fischer $MyPCName$ $key:57$"));
        rw.LocalPlayerGender = () => 1;
        Assert.That(rw.ReplaceGenderForms(text), Is.EqualTo("Fischerin $MyPCName$ $key:57$"));
        Assert.That(rw.ReplaceGenderForms("no word"), Is.EqualTo("no word"));
        // a particle after a value that is still to be filled in waits for the value
        Assert.That(rw.ReplaceGenderForms("{0}$pp:a,b$"), Is.EqualTo("{0}$pp:a,b$"));
    }
}
