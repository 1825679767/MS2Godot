using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// Every quest text the client shows has its object words replaced when the quest table loads (FUN_1416e43d0,
/// questuidata.cpp:160-172: name, complete, fame description and manual lines through ReplaceObjectWords, description and
/// summary through ReplaceBoldWords) and the chapter names the same way (questuidata.cpp:702). After that no
/// "$word:argument$" token of the client's object word map is left in a shown text.
/// </summary>
[DataFixture]
public class QuestTextWordsSweepTests
{
    /// <summary>The names of CReservedWordTable::m_mapObject (reservedwordtable.cpp:184-206, the constructor).</summary>
    static readonly string[] ObjectWordNames =
    {
        "$item", "$itemPlural", "$map", "$skill", "$npc", "$npcTitle", "$npcName", "$npcPlural", "$npcNamePlural", "$npcFunction",
        "$pp", "$pp2", "$achieve", "$script", "$dungeonTitle", "$maview", "$externalWeb", "$quest", "$petCollectGroup",
        "$masteryRecipe", "$masteryRecipePlural", "$job",
    };

    static readonly Regex Token = new(@"\$[A-Za-z0-9]+(:[^$]*)?\$", RegexOptions.Compiled);

    /// <summary>
    /// The object-word tokens still in a text, found as FUN_1416fc320 pairs them: from a "$" to the next "$", and the scan goes on
    /// after that closing "$" whether the word was known or not. A token the client's own scan would have replaced is "left".
    /// </summary>
    static IEnumerable<string> Left(string text)
    {
        text ??= "";
        int pos = 0;
        while ((pos = text.IndexOf('$', pos)) != -1)
        {
            int end = text.IndexOf('$', pos + 1);
            if (end == -1) yield break;
            string token = text.Substring(pos, end - pos + 1);
            if (ObjectWordNames.Contains(ReservedWords.TokenName(token), StringComparer.Ordinal)) yield return token;
            pos = end + 1;
        }
    }

    /// <summary>
    /// Word-shaped tokens the client's scan never reads as a word, because an earlier stray "$" in the text pairs with their
    /// opening "$" (a data typo such as "find item:30000054$ that $npc:11000110$ lost"): the client shows them as they are.
    /// </summary>
    static IEnumerable<string> ClientKeeps(string text) =>
        Token.Matches(text ?? "").Select(m => m.Value)
             .Where(t => ObjectWordNames.Contains(ReservedWords.TokenName(t), StringComparer.Ordinal))
             .Except(Left(text));

    static IEnumerable<(string Where, string Text)> ShownTexts(QuestTable t)
    {
        foreach (var d in t.Quests)
        {
            int id = (int)d.Id;
            if (t.Description(id) == null) continue;
            yield return ($"{id} name", t.QuestName(id));
            yield return ($"{id} desc", t.QuestDesc(id));
            yield return ($"{id} complete", t.CompleteText(id));
            yield return ($"{id} fame desc", t.QuestDescFameUI(id));
            for (int i = 0; i < d.Conditions.Count; i++)
            {
                yield return ($"{id} summary {i}", t.QuestSummary(id, i, null));
                yield return ($"{id} condition {i}", t.ConditionText(id, i, null));
            }
        }
        foreach (int c in t.ChapterIds)
            if (t.ChapterText(c) is { } chapter) yield return ($"chapter {c}", chapter.Name);
    }

    [Test]
    [GameData]
    public void NoShownQuestTextKeepsAnObjectWordToken([Values("en", "kr")] string language)
    {
        using var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", $"string/{language}/stringcommon.xml")) Assert.Ignore($"no {language} strings");
        var t = QuestTable.Load(packs, new[] { language }, "KR", _ => true);
        int texts = 0, rows = 0;
        var left = new List<string>();
        var kept = new SortedSet<string>(StringComparer.Ordinal);
        var byWord = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (where, text) in ShownTexts(t))
        {
            texts++;
            foreach (var k in ClientKeeps(text)) kept.Add($"{where}: {k}");
            foreach (var tok in Left(text))
            {
                rows++;
                var name = ReservedWords.TokenName(tok);
                byWord[name] = byWord.GetValueOrDefault(name) + 1;
                if (left.Count < 20) left.Add($"{where}: {tok}");
            }
        }
        TestContext.Out.WriteLine($"{language}: {texts} texts swept, {rows} tokens left: {string.Join(", ", byWord.Select(kv => kv.Key + " x" + kv.Value))}");
        TestContext.Out.WriteLine($"{language}: the client's scan reads these as they are (a stray \"$\" before them): {string.Join("; ", kept)}");
        Assert.That(texts, Is.GreaterThan(0));
        Assert.That(left, Is.Empty, string.Join("\n", left));
    }

    /// <summary>The two tracker lines a tester saw with the plural tables' marker and no English name (riyukuro/MS2Godot#248).</summary>
    [Test]
    [GameData("kms", "gms2")]     // it looks for the English words
    [TestCase(92000540, "Hunt Jellybees")]
    [TestCase(91000032, "Gather Cornelian Cherries")]
    public void TheTrackerLinesReadThePluralNames(int id, string expected)
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = QuestTable.Load(packs, new[] { "en", "kr" }, "KR", _ => true);
        if (t.Quest(id) == null) Assert.Ignore($"no quest {id} in this data");
        var state = new OneQuest(new QuestRecord(id, 1, 0, 0, 1, false, false, new long[] { 11 }));
        Assert.That(t.ConditionText(id, 0, state).Replace((char)0xa0, ' '), Is.EqualTo($"{expected} (11/{t.Quest(id).Conditions[0].Goal})"));
    }

    sealed class OneQuest(QuestRecord record) : IQuestState
    {
        public IReadOnlyList<QuestRecord> Records => new[] { record };
        public QuestRecord Get(int questId) => questId == record.Id ? record : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 60;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    /// <summary>
    /// The quest tracker, log, guide and progress notice read the quest table's word tables (ReservedWords, which the field
    /// missions share). On an English client no shown text keeps the plural tables' marker (the "Gather &lt;Korean name&gt;:s
    /// (11/20)" the data gives as it stands), and each plural row is the one the other surfaces read (GameStrings.Table):
    /// Korean only where the singular name is Korean too.
    /// </summary>
    [Test]
    [GameData]
    public void NoShownQuestTextKeepsThePluralMarker()
    {
        using var packs = new PackSet(DataSets.Dir());
        var languages = DataSets.Name == "cms2" ? new Ms2.Formats.World.GameStrings(packs, "en").Languages : new[] { "en", "kr" };
        var t = QuestTable.Load(packs, languages, "KR", _ => true);
        var missions = FieldMissions.Load(packs, languages, "KR", _ => true);
        var bad = new List<string>();
        int texts = 0, rows = 0, built = 0, korean = 0;
        foreach (var (where, text) in ShownTexts(t))
        {
            texts++;
            if (text != null && Regex.IsMatch(text, @":s(?![A-Za-z0-9])")) bad.Add($"{where}: {text}");
        }
        foreach (var (plural, singular, file) in new[] { (ReservedWords.NpcNamePlural, ReservedWords.NpcName, "npcnameplural"),
                     (ReservedWords.ItemNamePlural, ReservedWords.ItemName, "itemnameplural"), (ReservedWords.MasteryRecipeNamePlural, ReservedWords.MasteryRecipeName, "stringmasteryreceipenameplural") }
                     // the client reads the plural recipe table in every language, and the Chinese rows end in the marker themselves
                     .Where(r => DataSets.Name != "cms2" || r.Item3 != "stringmasteryreceipenameplural"))
            foreach (var id in PluralIds(packs, file, languages))
            {
                rows++;
                foreach (var w in new[] { t.Words, missions.Words })
                {
                    string name = w.Get(plural, id.Id);
                    if (name.EndsWith(":s", StringComparison.Ordinal)) bad.Add($"{file} {id.Id}: {name}");
                    else if (Ms2.Formats.World.GameStrings.HasHangul(name) && w.Get(singular, id.Id) is { Length: > 0 } s && !Ms2.Formats.World.GameStrings.HasHangul(s)) bad.Add($"{file} {id.Id}: {name}, singular {s}");
                }
                if (id.Marked && t.Words.Get(plural, id.Id).Length > 0) { if (Ms2.Formats.World.GameStrings.HasHangul(t.Words.Get(plural, id.Id))) korean++; else built++; }
            }
        TestContext.Out.WriteLine($"{DataSets.Var}: {texts} quest texts, {rows} plural rows; of the rows with a marker {built} read English, {korean} Korean (no English name in the data); {bad.Count} wrong");
        Assert.That(rows, Is.GreaterThan(10000));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    static IEnumerable<(long Id, bool Marked)> PluralIds(PackSet packs, string file, string[] languages)
    {
        var ids = new Dictionary<long, bool>();
        foreach (var lang in languages)
            if (packs.Exists("Xml", $"string/{lang}/{file}.xml"))
                foreach (var k in Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", $"string/{lang}/{file}.xml")).Descendants("key"))
                    ids.TryAdd(FieldMissions.Long((string)k.Attribute("id")), ((string)k.Attribute("name") ?? "").EndsWith(":s", StringComparison.Ordinal));
        return ids.Select(kv => (kv.Key, kv.Value));
    }

    /// <summary>
    /// The client keeps every available row with text of these tables as it stands (LoadNames, FUN_141814310,
    /// stringtable.cpp:1076-1106: no marker test) and reads only its own kr folder, which holds no localisation marker in them.
    /// The other folders do (the KMS2 en skill names hold over a thousand "SKILLNAME_&lt;id&gt;_NAME:[F]Develop"): those rows
    /// read as the next language's text or as none, the rule GameStrings.Table and AddTable follow, never the marker.
    /// </summary>
    [Test]
    [GameData]
    public void TheWordTablesNeverReadAMarker([Values("en", "kr")] string language)
    {
        using var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", $"string/{language}/stringcommon.xml")) Assert.Ignore($"no {language} strings");
        var w = new ReservedWords();
        w.AddGameStringTables(packs, new[] { language });
        var entries = packs.List("Xml").ToList();
        int markers = 0;
        var read = new List<string>();
        foreach (var (table, file) in ReservedWords.GameStringTables)
        {
            string main = $"string/{language}/{file}.xml", part = $"string/{language}/{file}_";
            foreach (var e in entries.Where(e => string.Equals(e, main, StringComparison.OrdinalIgnoreCase)
                                              || e.StartsWith(part, StringComparison.OrdinalIgnoreCase) && char.IsDigit(e[part.Length])))
                foreach (var k in System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", e)).TrimStart('\uFEFF')).Root!.Elements("key"))
                {
                    if (!Ms2.Formats.World.GameStrings.IsUntranslated((string)k.Attribute("name"))) continue;
                    markers++;
                    string now = w.Get(table, FieldMissions.Long((string)k.Attribute("id")));
                    if (Ms2.Formats.World.GameStrings.IsUntranslated(now) && read.Count < 20) read.Add($"{file} {(string)k.Attribute("id")}: {now}");
                }
        }
        TestContext.Out.WriteLine($"{language}: {markers} marker rows in the word tables");
        if (language == "kr") Assert.That(markers, Is.Zero, "the client's own folder holds a marker: it would show it");
        Assert.That(read, Is.Empty, string.Join("\n", read));
    }
}
