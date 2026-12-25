using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Text;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// The reads of the reserved word tables and of the item and dictionary files from their bytes give what the document
/// reads (the code before them, kept here as the reference) gave: on synthetic files and on every table of the data.
/// </summary>
[DataFixture]
public class ReservedWordsReadTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    static T Field<T>(ReservedWords w, string name) => (T)typeof(ReservedWords).GetField(name, Private)!.GetValue(w)!;

    static Dictionary<int, Dictionary<long, string>> Tables(ReservedWords w) => Field<Dictionary<int, Dictionary<long, string>>>(w, "tables");

    static void AssertSameTables(ReservedWords dom, ReservedWords rows)
    {
        var a = Tables(dom); var b = Tables(rows);
        Assert.That(b.Keys, Is.EquivalentTo(a.Keys));
        foreach (var (t, d) in a)
        {
            // key by key (NUnit's EquivalentTo is quadratic on the 100k-row tables)
            Assert.That(b[t].Count, Is.EqualTo(d.Count), $"table {t}");
            foreach (var (id, text) in d)
                if (!b[t].TryGetValue(id, out var other) || other != text) Assert.Fail($"table {t} id {id}: \"{text}\" vs \"{other}\"");
        }
    }

    static bool Avail(string loc, string feature) =>
        (string.IsNullOrEmpty(loc) || loc.Equals("NA", StringComparison.OrdinalIgnoreCase)) && feature != "Off";

    static bool AvailX(XElement e) => Avail((string)e.Attribute("locale"), (string)e.Attribute("feature"));
    static bool NodeAvail(TableXml.Node e) => Avail(e["locale"], e["feature"]);

    [Test]
    public void ARowTableMatchesTheDocumentTable()
    {
        string[] files =
        {
            "﻿<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2><key id='1' name='one\\nline'/><key id='00002' name='two'/>"
                + "<key id='3' name='kr only' locale='KR'/><key id='4' name='off' feature='Off'/><key id='5' name='na' locale='na'/>"
                + "<key id='1' name='one again'/><other id='6' name='not a key'/><key id='7'/><group><key id='8' name='nested'/></group>"
                + "<key id='4294967297' name='wraps'/></ms2>",
            "<ms2><key id='2' name='second language'/><key id='9' name='filled'/></ms2>",
        };
        foreach (bool fillOnly in new[] { false, true })
        {
            var dom = new ReservedWords(); var rows = new ReservedWords();
            foreach (var f in files)
            {
                dom.AddTable(ReservedWords.NpcName, XDocument.Parse(f.TrimStart('﻿')), NodeAvail, fillOnly);
                rows.AddTable(ReservedWords.NpcName, Encoding.UTF8.GetBytes(f), Avail, fillOnly);
            }
            AssertSameTables(dom, rows);
        }
        var w = new ReservedWords();
        w.AddTable(ReservedWords.NpcName, Encoding.UTF8.GetBytes(files[0]), null);
        Assert.That(w.Get(ReservedWords.NpcName, 1), Is.EqualTo("wraps"), "ids are kept as uint: 4294967297 is 1, the last row of id 1");
        Assert.That(w.Get(ReservedWords.NpcName, 3), Is.EqualTo("kr only"), "no availability test without one");
    }

    /// <summary>
    /// A row with no text is not kept (stringtable.cpp:1102), so an empty row of the first language does not hide the text a later
    /// language has for the id: the quest panel, tracker and journal get the npc's title from that later language.
    /// </summary>
    [Test]
    public void AnEmptyRowOfTheFirstLanguageDoesNotHideALaterLanguagesText()
    {
        string first = "<ms2><key id='1' name=''/><key id='2' name='first'/><key id='3'/></ms2>";
        string second = "<ms2><key id='1' name='later'/><key id='2' name='second'/><key id='3' name='also later'/></ms2>";
        var dom = new ReservedWords(); var rows = new ReservedWords();
        foreach (var f in new[] { first, second })
        {
            dom.AddTable(ReservedWords.NpcTitle, XDocument.Parse(f), null, true);
            rows.AddTable(ReservedWords.NpcTitle, Encoding.UTF8.GetBytes(f), null, true);
        }
        foreach (var w in new[] { dom, rows })
        {
            Assert.That(w.Get(ReservedWords.NpcTitle, 1), Is.EqualTo("later"));
            Assert.That(w.Get(ReservedWords.NpcTitle, 2), Is.EqualTo("first"));
            Assert.That(w.Get(ReservedWords.NpcTitle, 3), Is.EqualTo("also later"));
        }
    }

    /// <summary>
    /// A localisation marker is no text either (the rule GameStrings.Table follows): a marker of the first language takes a
    /// later language's text, and an id only a marker stands for has no word, never the raw key.
    /// </summary>
    [Test]
    public void AMarkerRowTakesALaterLanguagesTextOrNone()
    {
        string first = "<ms2><key id='1' name='NPCNAME_1_NAME:[F]Feature01'/><key id='2' name='NPCTITLE_2_NAME'/><key id='3' name='first'/></ms2>";
        string second = "<ms2><key id='1' name='later'/><key id='2' name='NPCTITLE_2_NAME:[F]Feature01'/><key id='3' name='second'/></ms2>";
        var dom = new ReservedWords(); var rows = new ReservedWords();
        foreach (var f in new[] { first, second })
        {
            dom.AddTable(ReservedWords.NpcName, XDocument.Parse(f), null, true);
            rows.AddTable(ReservedWords.NpcName, Encoding.UTF8.GetBytes(f), null, true);
        }
        foreach (var w in new[] { dom, rows })
        {
            Assert.That(w.Get(ReservedWords.NpcName, 1), Is.EqualTo("later"));
            Assert.That(w.Get(ReservedWords.NpcName, 2), Is.EqualTo(""));
            Assert.That(w.Get(ReservedWords.NpcName, 3), Is.EqualTo("first"));
        }
    }

    // ---- the data ---------------------------------------------------------------------------------------------------

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs()
    {
        var d = DataSets.Dir();
        return packs ??= new PackSet(d);
    }

    static string Text(byte[] b) => Encoding.UTF8.GetString(b).TrimStart('﻿');

    [Test]
    [GameData]
    public void EveryDataTableMatches()
    {
        var p = Packs();
        var dom = new ReservedWords(); var rows = new ReservedWords();
        int files = 0;
        foreach (var (table, file) in ReservedWords.Tables)
            foreach (var lang in new[] { "en", "kr", "cn" })
            {
                if (lang == "cn" && DataSets.Name != "cms2") continue;
                string entry = $"string/{lang}/{file}.xml";
                if (!p.Exists("Xml", entry)) continue;
                var bytes = p.Read("Xml", entry);
                dom.AddTable(table, XDocument.Parse(Text(bytes)), NodeAvail, fillOnly: true);
                rows.AddTable(table, bytes, Avail, fillOnly: true);
                files++;
            }
        Assert.That(files, Is.GreaterThan(10));
        AssertSameTables(dom, rows);
    }

    /// <summary>An item exists for the words when its row in the item files has an available environment.</summary>
    [Test]
    [GameData("kms")]
    public void AnItemExistsWhenOneOfItsEnvironmentsIsAvailable()
    {
        using var p = new PackSet(RcGap.KmsData());
        var w = new ReservedWords();
        w.WireBold(p, Avail);
        int items = 0, without = 0;
        foreach (var entry in p.List("Xml").Where(n => n.StartsWith("itemdata/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)))
            foreach (var i in XDocument.Parse(Text(p.Read("Xml", entry))).Root!.Elements("item").GroupBy(i => FieldMissions.Long((string)i.Attribute("id"))))
            {
                bool there = i.Any(row => row.Elements("environment").Any(AvailX));
                Assert.That(w.ItemExists(i.Key), Is.EqualTo(there), $"{entry} {i.Key}");
                items++;
                if (!there) without++;
            }
        TestContext.WriteLine($"items {items}, {without} without an available environment");
        Assert.That(items, Is.GreaterThan(1000));
        Assert.That(w.ItemExists(99_999_999), Is.False);
    }

    [TestCase("monsterwebfinder_npc.xml")]
    [TestCase("monsterwebfinder_mob.xml")]
    [TestCase("itemwebfinder.xml")]
    [GameData]
    public void EveryDictionaryFileMatches(string file)
    {
        var p = Packs();
        string entry = TablePath.Resolve(p, file);
        Assert.That(entry, Is.Not.Null, file + " is not in the data");
        var bytes = p.Read("Xml", entry);
        var dom = XDocument.Parse(Text(bytes)).Root!.Elements("key").Where(k => FieldMissions.Int((string)k.Attribute("value")) != 0)
            .Select(k => FieldMissions.Int((string)k.Attribute("id"))).ToHashSet();
        var w = new ReservedWords();
        w.LoadBold(p, (_, _) => true, new Dictionary<int, int>());
        var read = file switch { "monsterwebfinder_npc.xml" => w.DictionaryNpcs, "monsterwebfinder_mob.xml" => w.DictionaryMobs, _ => w.DictionaryItems };
        Assert.That(read.Select(e => e.Id).ToHashSet().SetEquals(dom), Is.True);
    }
}
