using System.Text;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Skills;
using NUnit.Framework;
namespace Ms2.Ui.Tests;

/// <summary>
/// Typed chat commands in English on the KMS data. The emote words come from korDynamicAction.xml of the string language (the
/// client reads only that one file), so with Korean strings the English words never ran an emotion, and with English strings
/// the rows the file tags NA were dropped by the KR locale. The words of every language in the chain now follow the string
/// language's own (<see cref="GameTables.DynamicActionReserved"/>); retail deviation.
/// </summary>
[DataFixture]
public class EnglishCommandTests
{
    static string[] Uis(string set) => set == "kms" ? new[] { "kr", "en" } : new[] { "en" };

    static bool Ascii(string s) => s.All(c => c < 128);

    static bool Runs(GameTables tables, uint id, string word)
    {
        var used = new List<uint>();
        bool ran = Ms2.Ui.Hud.MessengerBrowser.ExecuteEmotionCommand(word, true,
            new[] { new Emotion { Entry = new EmoteEntry((int)id, 1, true, 0, 0, false) } }, tables.DynamicActionReserved, used.Add);
        return ran && used.Count == 1 && used[0] == id;
    }

    [Test, GameData("kms")]
    public void GreetAndHiRunTheGreetingOnKmsData()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var ui in Uis("kms"))
        {
            var tables = GameTables.Shared(packs, ui);
            foreach (var w in new[] { "/greet", "/hi", "/HELLO" })
                Assert.That(Runs(tables, 90200011, w), Is.True, $"{w} with {ui} strings runs emotion 90200011");
        }
    }

    [Test, GameData("kms")]
    public void TheStringLanguagesWordsStayFirst()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var ui in Uis("kms"))
        {
            var tables = GameTables.Shared(packs, ui);
            var chain = new GameStrings(packs, ui).Languages;
            var first = chain.First(l => packs.Exists("Xml", $"string/{l}/kordynamicaction.xml"));
            var root = GameStrings.Parse(packs.Read("Xml", $"string/{first}/kordynamicaction.xml")).Root;
            int checkedRows = 0;
            foreach (var e in FeatureElements.Collect(packs, root, "key", "skillID"))
            {
                uint id = unchecked((uint)Ms2.Formats.World.ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""));
                var own = ((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
                var got = tables.DynamicActionReserved(id);
                Assert.That(got, Is.Not.Null, $"{ui} {id}");
                for (int i = 0; i < own.Length; i++)
                    Assert.That(string.Equals(got[i], "/" + own[i], StringComparison.OrdinalIgnoreCase), Is.True, $"{ui} {id} word {i}: the file's own words come first");
                checkedRows++;
            }
            Assert.That(checkedRows, Is.GreaterThan(0));
        }
    }

    /// <summary>Whole list: every word of every row of every language in the chain runs its emotion, printed per skill.</summary>
    [Test, GameData]
    public void EveryWordOfEveryLanguageRunsItsEmotion()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var ui in Uis(DataSets.Name))
        {
            var tables = GameTables.Shared(packs, ui);
            var langs = new GameStrings(packs, ui).Languages.Where(l => packs.Exists("Xml", $"string/{l}/kordynamicaction.xml")).ToList();
            var expected = new SortedDictionary<uint, List<string>>();
            // the client's own file's words (CDynamicActionData::Load of the first language, locale filtered): another
            // language's same word on another emotion is not added, so the client's emotion keeps it
            var clientWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clientPairs = new HashSet<(string, uint)>();
            foreach (var e in FeatureElements.Collect(packs, GameStrings.Parse(packs.Read("Xml", $"string/{langs[0]}/kordynamicaction.xml")).Root, "key", "skillID"))
                foreach (var w in ((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    clientWords.Add(w);
                    clientPairs.Add((w.ToUpperInvariant(), unchecked((uint)Ms2.Formats.World.ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""))));
                }
            foreach (var l in langs)
            {
                var root = GameStrings.Parse(packs.Read("Xml", $"string/{l}/kordynamicaction.xml")).Root;
                foreach (var e in root.Elements("key"))
                {
                    if (!FeatureElements.IsAvailable(packs, "", (string)e.Attribute("feature") ?? "")) continue;
                    uint id = unchecked((uint)Ms2.Formats.World.ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""));
                    if (!expected.TryGetValue(id, out var list)) expected[id] = list = new List<string>();
                    list.AddRange(((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)
                        .Where(w => !clientWords.Contains(w) || clientPairs.Contains((w.ToUpperInvariant(), id))));
                }
            }
            var o = new StringBuilder();
            int words = 0, noEnglish = 0;
            foreach (var (id, list) in expected)
            {
                var got = tables.DynamicActionReserved(id);
                Assert.That(got, Is.Not.Null, $"{ui} {id} has a row");
                foreach (var w in list.Where(w => !w.Any(char.IsWhiteSpace)))
                {
                    Assert.That(Runs(tables, id, "/" + w), Is.True, $"{ui} {id} /{w}");
                    words++;
                }
                if (!got.Any(Ascii)) noEnglish++;
                o.AppendLine($"  {id}: {string.Join(" ", got)}");
            }
            TestContext.Out.WriteLine($"{DataSets.Name} ui={ui} languages=[{string.Join(",", langs)}]: {expected.Count} emotion rows, {words} words run their emotion, " +
                $"{noEnglish} rows with no English word (keep the file's own words)\n{o}");
            Assert.That(words, Is.GreaterThan(0));
        }
    }

    /// <summary>The emote quests: every emotion name of a type 154 condition names an emotion skill (ParamStr) that an English word runs.</summary>
    [Test, GameData("kms", "gms2")]
    public void EveryEmoteQuestCanBeDoneWithAnEnglishWord()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var ui in Uis(DataSets.Name))
        {
            var tables = GameTables.Shared(packs, ui);
            var gs = new GameStrings(packs, ui);
            var qt = QuestTable.Load(packs, gs.Languages, LobbyFeatures.LocaleOf(packs), n => LobbyFeatures.IsEnabledByName(packs, n));
            var skills = tables.Skills.Skills.Rows.Where(s => s.MainType == EmotionCast.MainTypeEmotion).ToList();
            var byName = new SortedDictionary<string, List<string>>();
            var o = new StringBuilder();
            foreach (var q in qt.Quests.OrderBy(q => q.Id))
                foreach (var c in q.Conditions.Where(c => c.Type == 154))
                {
                    foreach (var name in c.Code.Text.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var ids = skills.Where(s => string.Equals(s.ParamStr, name, StringComparison.OrdinalIgnoreCase)).Select(s => s.Id).ToList();
                        Assert.That(ids, Is.Not.Empty, $"quest {q.Id} emotion '{name}' names an emotion skill");
                        var english = ids.SelectMany(id => tables.DynamicActionReserved(id) ?? Array.Empty<string>())
                            .Where(w => Ascii(w) && !w.Any(char.IsWhiteSpace)).Distinct().ToList();
                        Assert.That(english, Is.Not.Empty, $"quest {q.Id} emotion '{name}' (skills {string.Join(",", ids)}) has an English word");
                        foreach (var id in ids)
                            if ((tables.DynamicActionReserved(id) ?? Array.Empty<string>()).FirstOrDefault(w => english.Contains(w)) is { } w)
                                Assert.That(Runs(tables, id, w), Is.True, $"quest {q.Id} {w}");
                        if (!byName.TryGetValue(name, out var l)) byName[name] = l = new List<string>();
                        l.Add(q.Id.ToString());
                        if (l.Count == 1) o.AppendLine($"  emotion '{name}': skills {string.Join(",", ids)}, English words {string.Join(" ", english)}");
                    }
                }
            foreach (var (name, qs) in byName) o.AppendLine($"  '{name}' quests ({qs.Count}): {string.Join(",", qs)}");
            TestContext.Out.WriteLine($"{DataSets.Name} ui={ui}:\n{o}");
        }
    }

    /// <summary>Chat commands (stringchatcommand): the aliases are English in every string language of the KMS data.</summary>
    [Test, GameData("kms", "gms2")]
    public void ChatCommandAliasesAreEnglish()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var ui in Uis(DataSets.Name))
        {
            var tables = GameTables.Shared(packs, ui);
            var cmds = tables.UserCommands;
            var o = new StringBuilder();
            foreach (var (alias, info) in cmds.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal))
            {
                Assert.That(Ascii(alias), Is.True, $"{ui}: alias {alias}");
                o.Append(alias).Append(' ');
            }
            Assert.That(cmds.Aliases, Is.Not.Empty);
            TestContext.Out.WriteLine($"{DataSets.Name} ui={ui}: {cmds.Aliases.Count} aliases: {o}");
        }
    }

    /// <summary>A word the client's own file gives an emotion runs that emotion with every own-row emotion valid (list order by
    /// id, the order of permanent emotions, Unk_SsEmotionLess): the words added from the other languages never take it.</summary>
    [Test, GameData]
    public void ClientFileWordsKeepTheirEmotion()
    {
        using var packs = new PackSet(DataSets.Dir());
        var bad = new List<string>();
        foreach (var ui in DataSets.Name == "kms" ? new[] { "kr", "en" } : new[] { "en", "de", "pt" })
        {
            var tables = GameTables.Shared(packs, ui);
            var langs = new GameStrings(packs, ui).Languages;
            string first = langs.First(l => packs.Exists("Xml", $"string/{l}/kordynamicaction.xml"));
            var own = new Dictionary<uint, string[]>();
            foreach (var e in FeatureElements.Collect(packs, GameStrings.Parse(packs.Read("Xml", $"string/{first}/kordynamicaction.xml")).Root, "key", "skillID"))
            {
                uint id = unchecked((uint)Ms2.Formats.World.ReservedWords.Atoi((string)e.Attribute("skillID") ?? ""));
                if (!own.ContainsKey(id)) own[id] = ((string)e.Attribute("reserved") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(w => "/" + w).ToArray();
            }
            var valid = own.Keys.OrderBy(i => i).Select(i => new Emotion { Entry = new EmoteEntry((int)i, 1, true, 0, 0, false) }).ToList();
            foreach (var w in own.Values.SelectMany(x => x).Where(w => !w.Any(char.IsWhiteSpace)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                uint client = 0, ours = 0;
                Ms2.Ui.Hud.MessengerBrowser.ExecuteEmotionCommand(w, true, valid, id => own.TryGetValue(id, out var r) ? r : null, id => client = id);
                Ms2.Ui.Hud.MessengerBrowser.ExecuteEmotionCommand(w, true, valid, tables.DynamicActionReserved, id => ours = id);
                if (client != ours) bad.Add($"{ui} {w}: client {client}, ours {ours}");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }
}
