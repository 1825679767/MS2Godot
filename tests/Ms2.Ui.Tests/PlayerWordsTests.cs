using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every text of the string tables with a word of the player in it ("$male:..,female:..$", "$MyPCName$": the value words of
/// CReservedWordTable), over all languages of both data sets: the titles by name and gender, and the list of the tables that
/// have one at all, each with what replaces it before a player reads it. A table that gets its first one fails the list.
/// </summary>
[DataFixture]
public class PlayerWordsTests
{
    static readonly Regex Word = new(@"\$(male|female|MyPCNam|MyPCName|MyPCLevel)\b", RegexOptions.IgnoreCase);

    // table -> what replaces the words. "names" are the tables shown as they are in the original: the gender forms are taken
    // when the text is read (NameTextWordsTests, and the titles below); the others go through ReplaceValueWords where shown.
    static readonly Dictionary<string, string> Readers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["titlename.xml"] = "GameTables.TitleName, by the gender of the title's owner",
        ["itemname.xml"] = "GameTables.ItemName",
        ["itemnameplural.xml"] = "only as an $itemPlural word inside texts that take the value words",
        ["koritemdescription.xml"] = "GameTables.ItemDescription",
        ["nametagsymboldesc.xml"] = "GameTables.NametagSymbolDesc",
        ["stringcolorpalettedesc.xml"] = "GameTables.StringTableText",
        ["stringfieldenterance.xml"] = "GameTables.StringTableText",
        ["stringcommon.xml"] = "GameTables.Common",
        ["korflash.xml"] = "UiAssets.Localize",
        ["usmsubtitletext.xml"] = "UiAssets.Localize",
        ["stringcharactercreateselect.xml"] = "CharacterCreateSelectController",
        ["maidpropertystring.xml"] = "MaidDialogController",
        ["maidmanufacturemessage.xml"] = "ManufactureDialogController",
        ["stringchapterbookdesc.xml"] = "ChapterBookController",
        ["stringgameevent.xml"] = "GameTables.GameEventString",
        ["stringfamelog.xml"] = "FameLog's Words",
        ["stringnpcai.xml"] = "NpcEmoticons and the cut scenes' TextFilter",
        ["stringsidepopupscript.xml"] = "HudScene.SidePopup",
        ["stringtrigger.xml"] = "ServerStringGroup.GetString",
        ["stringguide.xml"] = "GuideEventController",
        ["systemmailcontentna.xml"] = "MailTexts", ["systemmailcontentkr.xml"] = "MailTexts",
        ["systemmailcontentcn.xml"] = "MailTexts", ["systemmailcontentjp.xml"] = "MailTexts",
        ["attendgift.xml"] = "not read: the client has no loader for it",
    };
    // the npc and quest scripts and the quest texts, each through the talk window's or the quest log's words
    static bool Script(string file) => file.StartsWith("scriptnpc", StringComparison.OrdinalIgnoreCase) || file.StartsWith("scriptquest", StringComparison.OrdinalIgnoreCase)
                                       || file.StartsWith("questdescription", StringComparison.OrdinalIgnoreCase);

    [Test, GameData]
    public void EveryTableWithAPlayerWordHasAReader()
    {
        using var packs = new PackSet(DataSets.Dir());
        var unknown = new SortedSet<string>();
        var found = new SortedDictionary<string, int>();
        foreach (var entry in packs.List("Xml").Where(n => n.StartsWith("string/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            int n = Word.Count(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", entry)));
            if (n == 0) continue;
            string file = entry[(entry.LastIndexOf('/') + 1)..];
            found[file] = found.GetValueOrDefault(file) + n;
            if (!Readers.ContainsKey(file) && !Script(file)) unknown.Add(entry);
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {found.Values.Sum()} player words in {found.Count} tables: {string.Join(", ", found.Select(f => f.Key + " " + f.Value))}");
        Assert.That(found, Is.Not.Empty);
        Assert.That(unknown, Is.Empty, "tables with a player word and no known reader");
    }

    [Test, GameData("kms", "gms2")]
    public void EveryTitleShowsItsOwnersForm()
    {
        using var packs = new PackSet(DataSets.Dir());
        int titles = 0, words = 0;
        var bad = new List<string>();
        var entries = packs.List("Xml").Where(n => Regex.IsMatch(n, "^string/[^/]+/titlename\\.xml$", RegexOptions.IgnoreCase)).ToList();
        foreach (string entry in entries)
        {
            string lang = entry.Split('/')[1];
            var tables = new GameTables(packs, lang);
            int? self = 0;
            tables.ReservedWords.LocalPlayerGender = () => self;
            foreach (var e in GameStrings.Parse(packs.Read("Xml", entry)).Root.Elements("key"))
            {
                if (!int.TryParse((string)e.Attribute("id"), out int id) || (string)e.Attribute("name") is not { } raw) continue;
                titles++;
                string male = tables.TitleName(id, 0), female = tables.TitleName(id, 1);
                foreach (string s in new[] { male, female, tables.TitleName(id) })
                    if (s.Contains("$male", StringComparison.OrdinalIgnoreCase) || s.Contains("$female", StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {id}: {s}");
                if (!raw.Contains("$male") && !raw.Contains("$female")) continue;
                words++;
                // the owner's gender, whoever looks: another player's title does not follow the own character's
                self = 1;
                if (tables.TitleName(id, 0) != male) bad.Add($"{lang} {id}: another player's title follows the own gender");
                if (tables.TitleName(id) != female) bad.Add($"{lang} {id}: the own title does not follow the own gender");
                self = 0;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {titles} titles in {entries.Count} languages, {words} with a gender word");
        Assert.That(words, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, $"{bad.Count} titles");
    }
}
