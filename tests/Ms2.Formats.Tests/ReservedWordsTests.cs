using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>CReservedWordTable's scan and formatters, on made-up words and syllables.</summary>
[DataFixture]
public class ReservedWordsTests
{
    // syllables built from their code points: one open (no final consonant), one with final 1, one with final 8 (rieul)
    static readonly string Open = ((char)(0xAC00 + 28 * 3)).ToString();
    static readonly string Closed = ((char)(0xAC00 + 28 * 3 + 1)).ToString();
    static readonly string Rieul = ((char)(0xAC00 + 28 * 3 + 8)).ToString();

    static readonly Dictionary<string, ReservedWords.Word> Words = new()
    {
        ["$name"] = (_, a, _) => "<" + ReservedWords.Atoi(a) + ">",
        ["$nest"] = (_, _, _) => "[$name:7$]",
        ["$pp"] = ReservedWords.Ppr,
        ["$pp2"] = ReservedWords.Pp2,
    };

    [Test]
    public void ArgumentIsReadAsLeadingDigits()
    {
        Assert.That(ReservedWords.Replace("go to $name:11000001[gender:1]$ now", Words), Is.EqualTo("go to <11000001> now"));
        Assert.That(ReservedWords.TokenName("$name:12$"), Is.EqualTo("$name"));
        Assert.That(ReservedWords.TokenName("$MyPCName$"), Is.EqualTo("$MyPCName"));
        Assert.That(ReservedWords.TokenArgument("$name:12$"), Is.EqualTo("12"));
        Assert.That(ReservedWords.TokenArgument("$MyPCName$"), Is.EqualTo(""));
    }

    [Test]
    public void InsertedTextIsScannedAgain()
    {
        Assert.That(ReservedWords.Replace("a $nest$ b", Words), Is.EqualTo("a [<7>] b"));
    }

    [Test]
    public void UnknownTokenIsSkippedPastItsClosingDollar()
    {
        // "$x$" is unknown, so its closing "$" does not open the next token: "$ $name:3$" still resolves after it
        Assert.That(ReservedWords.Replace("$x$name:3$", Words), Is.EqualTo("$x$name:3$"));
        Assert.That(ReservedWords.Replace("$x$ $name:3$", Words), Is.EqualTo("$x$ <3>"));
        Assert.That(ReservedWords.Replace("cost 5$", Words), Is.EqualTo("cost 5$"));
    }

    /// <summary>DEPARTURE: the client pairs any two "$", and shows the word after a stray one raw.</summary>
    [Test]
    public void AStrayDollarDoesNotTakeTheNextWordsDollar()
    {
        Assert.That(ReservedWords.Replace("a$, $name:3$ b", Words), Is.EqualTo("a$, <3> b"));
        Assert.That(ReservedWords.Replace("$$name:3$", Words), Is.EqualTo("$<3>"));
        Assert.That(ReservedWords.Replace("$ $ $name:3$ $", Words), Is.EqualTo("$ $ <3> $"));
        Assert.That(ReservedWords.Replace("$$", Words), Is.EqualTo("$$"));
    }

    [Test]
    public void JosaFollowsTheWordBefore()
    {
        Assert.That(ReservedWords.Replace("x" + Open + "$pp:A,B$ y", Words), Is.EqualTo("x" + Open + "A y"));
        Assert.That(ReservedWords.Replace("x" + Closed + "$pp:A,B$ y", Words), Is.EqualTo("x" + Closed + "B y"));
        // tags and closing brackets are not part of the word; a latin word reads as open
        Assert.That(ReservedWords.Replace("<b>x" + Closed + "</b>)$pp:A,B$", Words), Is.EqualTo("<b>x" + Closed + "</b>)B"));
        Assert.That(ReservedWords.Replace("abc$pp:A,B$", Words), Is.EqualTo("abcA"));
        // digits 2, 4, 5 and 9 read as open
        Assert.That(ReservedWords.Replace("5$pp:A,B$ 3$pp:A,B$", Words), Is.EqualTo("5A 3B"));
        // $pp2 counts a final rieul as open, $pp does not
        Assert.That(ReservedWords.Replace(Rieul + "$pp:A,B$", Words), Is.EqualTo(Rieul + "B"));
        Assert.That(ReservedWords.Replace(Rieul + "$pp2:A,B$", Words), Is.EqualTo(Rieul + "A"));
    }

    [Test]
    public void JosaWithoutAWordKeepsTheTokenWithoutItsDollars()
    {
        Assert.That(ReservedWords.Replace("$pp:A,B$ x", Words), Is.EqualTo("pp:A,B x"));
        Assert.That(ReservedWords.Replace("x" + Open + "$pp:A$", Words), Is.EqualTo("x" + Open + "pp:A"));
        // the text is split at spaces too, so a token with a space in it never matches a word
        Assert.That(ReservedWords.Replace("x" + Open + "$pp:A, B$", Words), Is.EqualTo("x" + Open + "pp:A, B"));
    }

    /// <summary>The own name is never read as a word: before, "$MyPCName$" as a name was replaced by itself without end.</summary>
    [TestCase("$male:x,female:y$")]
    [TestCase("a$b")]
    [TestCase("$MyPCName$")]
    public void ThePlayersNameIsNotReadAsAWord(string name)
    {
        var rw = new ReservedWords(null, null);
        var run = Task.Run(() => rw.ReplaceValueWords("Hi $MyPCName$, $male:Sir,female:Madam$ $MyPcName$.", name, 1));
        Assert.That(run.Wait(5000), Is.True, "the scan ends");
        Assert.That(run.Result, Is.EqualTo($"Hi {name}, Madam {name}."));
    }

    [Test]
    public void GenderWordPicksThePlayersForm()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceValueWords("a $male:Sir,female:Madam$ b", "P", 0), Is.EqualTo("a Sir b"));
        Assert.That(rw.ReplaceValueWords("a $male:Sir,female:Madam$ b", "P", 1), Is.EqualTo("a Madam b"));
        Assert.That(rw.ReplaceValueWords("$female:x,male:y$", "P", 1), Is.EqualTo("x"));
        // the word name is looked up as written; the parts inside compare without case
        Assert.That(rw.ReplaceValueWords("$MALE:y$", "P", 0), Is.EqualTo("$MALE:y$"));
        Assert.That(rw.ReplaceValueWords("$male:a,FEMALE:b$", "P", 1), Is.EqualTo("b"));
        Assert.That(rw.ReplaceValueWords("$male:y$", "P", 1), Is.EqualTo(""));
        Assert.That(rw.ReplaceValueWords("$male:a:b,female:c$", "P", 0), Is.EqualTo(""));
        Assert.That(rw.ReplaceValueWords("$male:Sir,female:Madam$", null, null), Is.EqualTo(""));
    }

    // ReplaceTokensForPc / ReplaceTokensForGender (reservedwordtable.cpp:332-375)
    [TestCase("a $male:Sir,female:Madam$ b", 0, "a Sir b")]
    [TestCase("a $male:Sir,female:Madam$ b", 1, "a Madam b")]
    [TestCase("$male:Sir,female:Madam$ x $female:c,male:d$", 1, "Madam x c")]
    [TestCase("$MALE:y$", 0, "y", Description = "the word's name is not looked up")]
    [TestCase("x $item:1$ y", 0, "x  y", Description = "any other word goes too")]
    [TestCase("5$ and no more", 0, "5$ and no more")]
    [TestCase("$male:Sir,female:Madam$", null, "")]
    [TestCase("plain", null, "plain")]
    [TestCase(null, 0, "")]
    public void GenderWordsAreAllReplaced(string text, int? gender, string shown) =>
        Assert.That(ReservedWords.GenderWords(text, gender), Is.EqualTo(shown));

    [Test]
    public void NumbersParseLikeTheCrt()
    {
        Assert.That(ReservedWords.Atoi(" -12ab"), Is.EqualTo(-12));
        Assert.That(ReservedWords.Atoi("x1"), Is.EqualTo(0));
        Assert.That(ReservedWords.ParseUInt64("0831180407000001"), Is.EqualTo(831180407000001UL));
        Assert.That(ReservedWords.StripTags("<a>b<c"), Is.EqualTo("b<c"));
    }

    // Rw_ExternalWeb @0x1416ff670 / Rw_Maview @0x1416ff420: the text, url and colour come from the argument's parts at ","
    [Test]
    public void ExternalWebWordIsAnEventLink()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceObjectWords("a $externalWeb:label,http://host/path,1e90ff$ b"),
            Is.EqualTo("a <font color='#1e90ff'><a href ='event:externalWeb,http://host/path'><u>label</u></a></font></font> b"));
        // no colour: no font wrap; the parts are trimmed and empty parts are dropped
        Assert.That(rw.ReplaceObjectWords("$externalWeb: label , http://host/p ,,$"),
            Is.EqualTo("<a href ='event:externalWeb,http://host/p'><u>label</u></a></font>"));
        // fewer than two parts: the formatter leaves its output empty
        Assert.That(rw.ReplaceObjectWords("x$externalWeb:only$y"), Is.EqualTo("xy"));
        Assert.That(rw.ReplaceObjectWords("x$externalWeb$y"), Is.EqualTo("xy"));
    }

    [Test]
    public void MaviewWordIsAWebPageLinkOnTheMaviewScheme()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceObjectWords("$maview:label,http://maview.nexon.com/a/b,ffffff$"),
            Is.EqualTo("<font color='#ffffff'><a href ='event:webPage,maview:/a/b'><u>label</u></a></font></font>"));
        // a url without the scheme takes the second replacement
        Assert.That(rw.ReplaceObjectWords("$maview:label,maview.nexon.com/a$"),
            Is.EqualTo("<a href ='event:webPage,maview:/a'><u>label</u></a></font>"));
        Assert.That(rw.ReplaceObjectWords("$maview:label,http://other/a$"),
            Is.EqualTo("<a href ='event:webPage,http://other/a'><u>label</u></a></font>"));
        Assert.That(rw.ReplaceObjectWords("x$maview:label$y"), Is.EqualTo("xy"));
    }
    // Rw_MyPCHp / Rw_MyPCLevel / Rw_PenaltyPrice: "%d" of the player's value, empty without a player
    [Test]
    public void ValueWordsPrintThePlayersNumbersAndAreEmptyWithoutAPlayer()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceValueWords("a$MyPCHp$b$MyPCLevel$c$paneltyPrice$d", "P", 0), Is.EqualTo("abcd"));
        rw.LocalPlayerHp = () => 1234; rw.LocalPlayerLevel = () => 56; rw.PenaltyPrice = () => 7890;
        Assert.That(rw.ReplaceValueWords("a$MyPCHp$b$MyPCLevel$c$paneltyPrice$d", "P", 0), Is.EqualTo("a1234b56c7890d"));
        rw.LocalPlayerHp = () => null; rw.PenaltyPrice = () => null;
        Assert.That(rw.ReplaceValueWords("a$MyPCHp$b$paneltyPrice$c", "P", 0), Is.EqualTo("abc"));
    }

    // Rw_Key: the key action label by the _wtoi id
    [Test]
    public void KeyWordReadsTheKeyLabel()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceValueWords("[$key:5$]", "P", 0), Is.EqualTo("[]"));
        rw.KeyName = id => "k" + id;
        Assert.That(rw.ReplaceValueWords("[$key:5[x]$]", "P", 0), Is.EqualTo("[k5]"));
    }

    // Rw_RouletteTotal / Current / Prev: the open dialog's spin count and index, empty without the dialog
    [Test]
    public void RouletteWordsReadTheSpinCountAndIndex()
    {
        var rw = new ReservedWords(null, null);
        const string text = "$rouletteTotal$/$rouletteCurrent$/$roulettePrev$";
        Assert.That(rw.ReplaceValueWords(text, "P", 0), Is.EqualTo("//"));
        rw.Roulette = () => (10, 3);
        Assert.That(rw.ReplaceValueWords(text, "P", 0), Is.EqualTo("10/4/3"));
    }

    // Rw_Quest: id 0 is empty, else the quest's name
    [Test]
    public void QuestWordIsTheQuestNameAndEmptyForIdZero()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceObjectWords("[$quest:90000001$]"), Is.EqualTo("[]"));
        int asked = -1;
        rw.QuestName = id => { asked = id; return "q" + id; };
        Assert.That(rw.ReplaceObjectWords("[$quest:90000001$]"), Is.EqualTo("[q90000001]"));
        Assert.That(rw.ReplaceObjectWords("[$quest:0$]"), Is.EqualTo("[]"));
        Assert.That(asked, Is.EqualTo(90000001));
    }

    // $petCollectGroup, $masteryRecipe(+Plural), $job: the first row of their string table, on the KMS and the GMS2 data
    [Test, GameData]
    public void TableWordsReadTheirStringTables()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(RcGap.Data(DataSets.Var));
        var strings = new GameStrings(packs, "en");
        var rw = new ReservedWords(strings, null);
        foreach (var (word, table) in new[] { ("$petCollectGroup", "petcollectgroupname"), ("$masteryRecipe", "stringmasteryreceipename"),
                                              ("$masteryRecipePlural", "stringmasteryreceipenameplural"), ("$job", "jobname") })
        {
            var rows = strings.Table(table, "name");
            if (rows.Count == 0) continue;   // a data set without that table (the word is then empty, as the client's)
            var (id, name) = rows.First(r => int.TryParse(r.Key, out _));
            Assert.That(rw.ReplaceObjectWords($"{word}:{id}$"), Is.EqualTo(name), word);
            Assert.That(rw.ReplaceObjectWords($"{word}:0$"), Is.EqualTo(rows.TryGetValue("0", out var zero) ? zero : ""), word + " id 0");
        }
    }

    /// <summary>Two slips of the shipped talk texts read as the word they stand for; the client's case sensitive map shows them raw.</summary>
    [Test]
    public void TheMisspelledWordsOfTheShippedTextsAreRead()
    {
        var rw = new ReservedWords(null, null);
        Assert.That(rw.ReplaceValueWords("Well done, $MyPcName$!", "Mia", 0), Is.EqualTo("Well done, Mia!"));
        Assert.That(rw.ReplaceValueWords("$MYPCNAME$", "Mia", 0), Is.EqualTo("$MYPCNAME$"), "no other spelling");
        Assert.That(rw.ReplaceValueWords("$malechateado:,female:chateada$?", "Mia", 0), Is.EqualTo(rw.ReplaceValueWords("$male:chateado,female:chateada$?", "Mia", 0)));
        Assert.That(rw.ReplaceValueWords("$malechateado:,female:chateada$?", "Mia", 1), Is.EqualTo("chateada?"));
    }

    // the whole list: every registered word in every xml of the data goes through the two passes (the hooks answering) and
    // none stays raw; the words the table has no formatter for are counted and listed
    [Test, GameData]
    public void NoRegisteredWordStaysRawInTheData()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(RcGap.Data(DataSets.Var));
        var strings = new GameStrings(packs, "en");
        var rw = new ReservedWords(strings, null)
        {
            QuestName = id => "q", KeyName = id => "k", LocalPlayerHp = () => 1, LocalPlayerLevel = () => 2, PenaltyPrice = () => 3,
            Roulette = () => (4, 5),
        };
        // the shipped slip of $itemPlural reads the plural item names; Korean and Chinese read the names themselves
        var names = strings.SharedIds(GameStrings.ReadsPlurals(strings.Languages[0]) ? "itemnameplural" : "itemname");
        int plural = strings.SharedIds("itemnameplural").Keys.First(names.ContainsKey);
        Assert.That(rw.ReplaceObjectWords($"$itemPlayer:{plural}$"), Is.EqualTo(names[plural]));
        // the client's registration (CReservedWordTable's constructor, reservedwordtable.cpp:169-205): m_mapValue then m_mapObject
        var registered = new HashSet<string>(StringComparer.Ordinal)
        {
            "$MyPCHp", "$MyPCName", "$MyPCLevel", "$paneltyPrice", "$ppr", "$pp", "$pp2", "$rouletteTotal", "$rouletteCurrent",
            "$roulettePrev", "$male", "$female", "$key",
            "$item", "$itemPlural", "$map", "$skill", "$npc", "$npcTitle", "$npcName", "$npcPlural", "$npcNamePlural", "$npcFunction",
            "$achieve", "$script", "$dungeonTitle", "$maview", "$externalWeb", "$quest", "$petCollectGroup", "$masteryRecipe",
            "$masteryRecipePlural", "$job",
        };
        Assert.That(rw.ObjectWordNames.Concat(ReservedWords.ValueWordNames).ToHashSet(), Is.SupersetOf(registered));
        var tokens = new System.Text.RegularExpressions.Regex(@"\$([A-Za-z0-9_]+)(:[^$]*)?\$");
        var seen = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var unregistered = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var raw = new List<string>();
        foreach (var entry in packs.List("Xml").Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            string xml;
            try { xml = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", entry)); } catch (Exception) { continue; }
            if (xml.IndexOf('$') < 0) continue;
            foreach (System.Text.RegularExpressions.Match m in tokens.Matches(xml))
            {
                string name = "$" + m.Groups[1].Value;
                if (!registered.Contains(name)) { unregistered[name] = unregistered.GetValueOrDefault(name) + 1; continue; }
                seen[name] = seen.GetValueOrDefault(name) + 1;
                string outText = rw.ReplaceValueWords(rw.ReplaceObjectWords(m.Value), "P", 0);
                if (outText.Contains(name + "$", StringComparison.Ordinal) || outText.Contains(name + ":", StringComparison.Ordinal))
                    raw.Add($"{entry}: {m.Value} -> {outText}");
            }
        }
        TestContext.WriteLine("registered words found: " + string.Join(", ", seen.Select(kv => $"{kv.Key} {kv.Value}")));
        TestContext.WriteLine("words with no formatter: " + string.Join(", ", unregistered.Where(kv => !char.IsDigit(kv.Key[1]) && !kv.Key.StartsWith("$S_", StringComparison.Ordinal)).Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.That(raw, Is.Empty, string.Join("\n", raw.Take(10)));
        Assert.That(seen.Count, Is.GreaterThan(5));
    }
}
