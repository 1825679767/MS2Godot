using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #73: a name or quest text the data holds only as a localisation marker ("NPCNAME_&lt;id&gt;_NAME:[F]&lt;Feature&gt;",
/// "QUESTDESCRIPTION_&lt;id&gt;_NAME") reached the screen as that raw key. Every surface reads the shared lookups, so each list
/// here holds no marker on either data set: a marker is filled from the next language that has real text, else it is no text.
/// </summary>
[DataFixture]
public class UnresolvedTextKeysTests
{
    static readonly string[] Chain = { "en", "kr" };

    static PackSet Open(string variable)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        return new PackSet(data);
    }

    static string Attr(PackSet packs, GameStrings strings, string name)
    {
        foreach (var lang in strings.Languages)
        {
            string entry = $"string/{lang}/{name}.xml";
            if (!packs.Exists("Xml", entry)) continue;
            var attr = GameStrings.Parse(packs.Read("Xml", entry)).Descendants("key")
                .SelectMany(r => r.Attributes().Select(a => a.Name.LocalName))
                .FirstOrDefault(a => a is not ("id" or "locale" or "feature" or "class"));
            if (attr != null) return attr;
        }
        return null;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoStringTableHoldsAMarker(string variable)
    {
        using var packs = Open(variable);
        var strings = new GameStrings(packs, "en");
        var names = new SortedSet<string>();
        foreach (var e in packs.List("Xml"))
        {
            var parts = e.Split('/');
            if (parts.Length != 3 || !parts[0].Equals("string", StringComparison.OrdinalIgnoreCase)
                || !e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string n = System.IO.Path.GetFileNameWithoutExtension(parts[2]).ToLowerInvariant();
            int us = n.LastIndexOf('_');
            if (us > 0 && n[(us + 1)..].All(char.IsDigit)) n = n[..us];
            names.Add(n);
        }
        var left = new List<string>();
        foreach (var name in names)
        {
            if (Attr(packs, strings, name) is not { } attr) continue;
            foreach (var kv in strings.Table(name, attr).Where(kv => GameStrings.IsUntranslated(kv.Value)))
                left.Add($"{name}.{attr} {kv.Key}={kv.Value}");
        }
        Assert.That(left, Is.Empty, string.Join("\n", left.Take(15)) + $"\n{left.Count} in all");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoNpcRowHoldsAMarker(string variable)
    {
        using var packs = Open(variable);
        var left = new List<string>();
        foreach (var row in new NpcTable(packs, "en").Rows)
        {
            if (GameStrings.IsUntranslated(row.Name)) left.Add($"{row.Id} name {row.Name}");
            if (GameStrings.IsUntranslated(row.Title)) left.Add($"{row.Id} title {row.Title}");
        }
        Assert.That(left, Is.Empty, string.Join("\n", left.Take(15)) + $"\n{left.Count} in all");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoQuestTextHoldsAMarker(string variable)
    {
        using var packs = Open(variable);
        var table = QuestTable.Load(packs, Chain, "en", _ => true);
        var left = new List<string>();
        foreach (var q in table.Quests)
        {
            if (table.Description(q.Id) is not { } d) continue;
            foreach (var (field, text) in new[] { ("name", d.Name), ("desc", d.Desc), ("complete", d.Complete) }
                         .Concat(d.Manual.Select(m => ("manual", m))))
                if (GameStrings.IsUntranslated(text)) left.Add($"{q.Id} {field} {text}");
            if (GameStrings.IsUntranslated(table.QuestName(q.Id))) left.Add($"{q.Id} QuestName");
        }
        Assert.That(left, Is.Empty, string.Join("\n", left.Take(15)) + $"\n{left.Count} in all");
    }

    /// <summary>The quest panel, tracker and journal words ($npcName, $npcTitle, $map ... through Ms2.Quest's ReservedWords) hold
    /// no marker either: every id any language's table has reads as text or "".</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoQuestWordHoldsAMarker(string variable)
    {
        using var packs = Open(variable);
        var table = QuestTable.Load(packs, Chain, "en", _ => true);
        var strings = new GameStrings(packs, Chain);
        var left = new List<string>();
        int ids = 0;
        foreach (var (t, file) in Ms2.Quest.ReservedWords.Tables)
        {
            var seen = new HashSet<long>();
            foreach (var lang in strings.Languages)
            {
                string entry = $"string/{lang}/{file}.xml";
                if (!packs.Exists("Xml", entry)) continue;
                foreach (var r in Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", entry), "key"))
                    if (long.TryParse(r["id"], out long id) && seen.Add(id))
                    {
                        ids++;
                        if (GameStrings.IsUntranslated(table.Words.Get(t, id))) left.Add($"{file} {id}={table.Words.Get(t, id)}");
                    }
            }
        }
        TestContext.Out.WriteLine($"{variable}: {ids} word ids, {left.Count} markers");
        Assert.That(ids, Is.GreaterThan(0));
        Assert.That(left, Is.Empty, string.Join("\n", left.Take(15)) + $"\n{left.Count} in all");
    }
}
