using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// A quest text shows its English row wherever one exists in any language source. The KMS data's en folder holds the
/// quest rows in Korean while the patched kr/final table holds English for the same quest; the language loop of
/// QuestTable.Load took the en folder's Korean row because only a localisation marker was replaced by a later language.
/// </summary>
[DataFixture]
public class QuestEnglishRowTests
{
    static readonly string[] Fields = { "name", "desc", "complete", "descFameUI", "manual" };

    static string Field(QuestDescription d, string f) => f switch
    {
        "name" => d.Name,
        "desc" => d.Desc,
        "complete" => d.Complete,
        "descFameUI" => d.DescFameUI,
        _ => string.Join("|", d.Manual),
    };

    static bool Real(string t) => !string.IsNullOrEmpty(t) && !GameStrings.IsUntranslated(t);

    /// <summary>The rows of every language source, the loop's order: language, then file name.</summary>
    static Dictionary<uint, List<QuestDescription>> RawRows(PackSet packs, string[] languages, QuestTable table)
    {
        var rows = new Dictionary<uint, List<QuestDescription>>();
        var entries = packs.List("Xml").ToList();
        foreach (var lang in languages)
        {
            var perLang = new Dictionary<uint, QuestDescription>();
            foreach (var e in entries.Where(n => n.StartsWith($"string/{lang}/questdescription", StringComparison.OrdinalIgnoreCase)
                                              && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
            {
                XDocument doc;
                try { doc = PackXml.Parse(packs.Read("Xml", e)); } catch (System.Xml.XmlException) { continue; }
                foreach (var q in doc.Root?.Elements("quest") ?? Enumerable.Empty<XElement>())
                    if (table.Available(q) && uint.TryParse((string)q.Attribute("questID"), out uint id)) perLang[id] = QuestDescription.Read(q);
            }
            foreach (var (id, d) in perLang)
            {
                if (!rows.TryGetValue(id, out var l)) rows[id] = l = new();
                l.Add(d);
            }
        }
        return rows;
    }

    /// <summary>The loader's old rule: only a marker field takes a later language's real text.</summary>
    static QuestDescription OldRule(List<QuestDescription> langs)
    {
        var d = Clone(langs[0]);
        foreach (var later in langs.Skip(1))
        {
            bool Marked(string t) => GameStrings.IsUntranslated(t);
            if (Marked(d.Name) && Real(later.Name)) { d.Name = later.Name; d.Summary = later.Summary; }
            if (Marked(d.Desc) && Real(later.Desc)) d.Desc = later.Desc;
            if (Marked(d.Complete) && Real(later.Complete)) d.Complete = later.Complete;
            if (Marked(d.DescFameUI) && Real(later.DescFameUI)) d.DescFameUI = later.DescFameUI;
            if (d.Manual.Any(Marked) && later.Manual.Length > 0 && !later.Manual.Any(Marked)) d.Manual = later.Manual;
        }
        d.ClearMarkers();
        return d;
    }

    static QuestDescription Clone(QuestDescription s) => new()
    {
        Name = s.Name, Summary = s.Summary, Desc = s.Desc, Complete = s.Complete, DescFameUI = s.DescFameUI,
        Manual = s.Manual.ToArray(), Counts = s.Counts,
    };

    static (QuestTable table, string[] languages) Load(PackSet packs, string first = "en")
    {
        string locale = RcGap.IsKr(packs) ? "KR" : "NA";
        var languages = new GameStrings(packs, first).Languages;   // an English client: en folder first, then kr; the game's own order: kr first
        return (QuestTable.Load(packs, languages, locale, _ => true), languages);
    }

    /// <summary>
    /// Every quest field of the data set: no Hangul text where any language source has a real row without Hangul. Fails before
    /// the change on KMS data (the en folder's Korean row won), holds on GMS2 data (no Korean rows there).
    /// </summary>
    [Test, GameData]
    public void NoQuestTextIsKoreanWhereAnEnglishRowExists()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var (table, languages) = Load(packs);
        var raw = RawRows(packs, languages, table);
        var bad = new List<string>();
        int checkedRows = 0;
        foreach (var (id, langs) in raw)
        {
            var d = table.Description((int)id);
            if (d == null) continue;
            checkedRows++;
            foreach (var f in Fields)
            {
                var text = f == "manual" ? d.Manual : new[] { Field(d, f) };
                if (!text.Any(GameStrings.IsKorean)) continue;
                bool english = langs.Any(l => f == "manual"
                    ? l.Manual.Length > 0 && !l.Manual.Any(GameStrings.IsUntranslated) && !l.Manual.Any(GameStrings.IsKorean)
                    : Real(Field(l, f)) && !GameStrings.IsKorean(Field(l, f)));
                if (english) bad.Add($"{id} {f}");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {checkedRows} quest rows, {bad.Count} Korean fields with an English row");
        Assert.That(checkedRows, Is.GreaterThan(0));
        Assert.That(bad.Take(20), Is.Empty, $"{bad.Count} fields in Hangul where an English row exists (first 20 listed)");
    }

    /// <summary>
    /// GMS2 data has no Korean rows, so the Korean-over-English rule changes nothing there: every quest field equals what the
    /// marker-only rule gave (the rule the loader had before).
    /// </summary>
    [Test, GameData("gms2")]
    public void Gms2DataIsUnchangedByTheKoreanRule()
    {
        using var packs = new PackSet(DataSets.Dir());
        var (table, languages) = Load(packs);
        int compared = 0;
        var changed = new List<string>();
        foreach (var (id, langs) in RawRows(packs, languages, table))
        {
            var d = table.Description((int)id);
            if (d == null) continue;
            var old = OldRule(langs);
            compared++;
            foreach (var f in Fields)
                if (Field(d, f) != Field(old, f)) changed.Add($"{id} {f}");
        }
        TestContext.Out.WriteLine($"gms2: {compared} quest rows compared with the marker-only rule, {changed.Count} differ");
        Assert.That(compared, Is.GreaterThan(0));
        Assert.That(changed.Take(20), Is.Empty);
    }

    /// <summary>
    /// The game's own order, kr first: its folder is the one it reads, so no en row replaces a kr text. Every quest field equals what
    /// the marker-only rule gave (the loader's rule before the Korean-row change), on both data sets.
    /// </summary>
    [Test, GameData("kms", "gms2")]     // it reads the Korean folder
    public void QuestTextsFollowTheMarkerOnlyRuleWhenKrIsFirst()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var (table, languages) = Load(packs, "kr");
        Assert.That(languages[0], Is.EqualTo("kr"));
        int compared = 0;
        var changed = new List<string>();
        foreach (var (id, langs) in RawRows(packs, languages, table))
        {
            var d = table.Description((int)id);
            if (d == null) continue;
            var old = OldRule(langs);
            compared++;
            foreach (var f in Fields)
                if (Field(d, f) != Field(old, f)) changed.Add($"{id} {f}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}, kr first: {compared} quest rows compared with the marker-only rule, {changed.Count} differ");
        Assert.That(compared, Is.GreaterThan(0));
        Assert.That(changed.Take(20), Is.Empty);
    }
}
