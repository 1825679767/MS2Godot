using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Swf;
using Ms2.Swf.Abc;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The "$" string tokens the UI movies ask the Flash translator for (GFxManager::Localize, korflash.xml rows read as
/// NiGFxLocalizeManager::ParseStringXml does, <see cref="GameStrings.FlashKeys"/>): every whole-key string of each movie's ABC
/// and every text field whose initial text is a key, against each string folder of the data.</summary>
[DataFixture]
public class StringKeysTests
{
    static PackSet Packs()
    {
        var d = DataSets.Dir();
        return new PackSet(d);
    }

    static readonly Regex WholeKey = new(@"^\$[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);
    static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);

    /// <summary>The movie's tokens: (token, where) for each ABC string and text field initial text that is a whole key.</summary>
    public static IEnumerable<(string Token, string Where)> Tokens(SwfMovie m)
    {
        foreach (var (name, data) in m.AbcBlocks)
        {
            AbcFile abc;
            try { abc = AbcFile.Parse(data); } catch { continue; }
            foreach (var s in abc.Strings ?? Array.Empty<string>())
                if (s != null && WholeKey.IsMatch(s)) yield return (s, "abc");
        }
        foreach (var c in m.Characters.Values)
        {
            var t = c.Text?.InitialText;
            if (string.IsNullOrEmpty(t)) continue;
            var plain = System.Net.WebUtility.HtmlDecode(Tags.Replace(t, "")).Trim();
            if (WholeKey.IsMatch(plain)) yield return (plain, "text " + c.Id);
        }
    }

    [Test, Explicit("probe")]
    [GameData]
    public void ProbeEveryMoviesTokens()
    {
        var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        var langs = packs.List("Xml").Where(e => e.StartsWith("string/") && e.EndsWith("/korflash.xml"))
            .Select(e => e.Split('/')[1]).Distinct().OrderBy(x => x).ToList();
        var kor = langs.ToDictionary(l => l, l => GameStrings.FlashKeys(packs.Read("Xml", $"string/{l}/korflash.xml"), locale));
        var flash = langs.ToDictionary(l => l, l => GameStrings.FlashTable(packs, l, locale));
        var common = langs.ToDictionary(l => l, l => new GameStrings(packs, l).CommonTables().Common);
        var movies = packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x).ToList();
        var w = new StringWriter();
        w.WriteLine($"data {packs.DataDir} locale {locale} langs {string.Join(",", langs.Select(l => l + ":" + flash[l].Count))} movies {movies.Count}");
        var missingAll = langs.ToDictionary(l => l, _ => new SortedDictionary<string, SortedSet<string>>());
        int tokens = 0;
        foreach (var e in movies)
        {
            SwfMovie m;
            try { m = SwfMovie.Parse(packs.Read("Resource/Gfx", e)); } catch (Exception ex) { w.WriteLine($"  parse {e}: {ex.Message}"); continue; }
            string key = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
            foreach (var (tok, where) in Tokens(m).Distinct())
            {
                tokens++;
                foreach (var l in langs)
                    if (!flash[l].ContainsKey(tok))
                    {
                        if (!missingAll[l].TryGetValue(tok, out var set)) missingAll[l][tok] = set = new();
                        set.Add(key + "(" + where + ")");
                    }
            }
        }
        w.WriteLine($"tokens {tokens}");
        foreach (var l in langs)
            w.WriteLine($"{l}: korflash {kor[l].Count}, whole map {flash[l].Count}; movie tokens only in the other files: " +
                string.Join(" ", missingAll[l].Keys.Count) );
        foreach (var l in langs)
        {
            w.WriteLine($"== {l}: {missingAll[l].Count} missing");
            foreach (var (tok, set) in missingAll[l])
            {
                string ci = flash[l].Keys.FirstOrDefault(k => string.Equals(k, tok, StringComparison.OrdinalIgnoreCase));
                string flags = (ci != null ? " [case:" + ci + "]" : "") + (common[l].ContainsKey(tok[1..]) ? " [common]" : "")
                    + (flash[l].Keys.Any(k => k.StartsWith(tok, StringComparison.Ordinal) && k != tok) ? " [prefix]" : "");
                w.WriteLine($"  {tok}{flags}  {string.Join(" ", set)}");
            }
        }
        var outp = Environment.GetEnvironmentVariable("MS2_SWEEP_OUT");
        if (!string.IsNullOrEmpty(outp)) File.WriteAllText(outp, w.ToString());
        TestContext.WriteLine(w.ToString());
    }

    /// <summary>The repository's src folder, found above the test's base directory (null when the tests run without it).</summary>
    static string SrcRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui"))) return d.FullName;
        return null;
    }

    static readonly Regex KeyLiteral = new("\"(\\$?s_[A-Za-z0-9_]+)\"", RegexOptions.Compiled);

    /// <summary>
    /// Every string key our src and game code look up, against the table its lookup reads: a "$s_" literal, or a plain key given to a
    /// wrapper that adds the "$" (Loc), is a GFxManager::Localize key of the Flash table (<see cref="GameStrings.FlashTable"/>); any other
    /// plain "s_" literal is a GetStringByKey / GetStringCommonByKey key of the common table (stringcommon.xml). A key that only the
    /// other table has is looked up in the wrong one (it shows as the raw key or as nothing). Keys in neither table are the data's
    /// (the client shows the same) and are not checked; neither are generated files and the list of rows with touch words. A Flash row that is only our own English
    /// (<see cref="GameStrings.OwnFlashText"/>) does not make a common lookup of the same key a wrong one.
    /// </summary>
    [Test]
    [GameData]
    public void SourceKeysAreInTheTableTheirLookupReads()
    {
        var packs = Packs();
        string root = SrcRoot();
        if (root == null) Assert.Ignore("no source tree");
        string locale = LobbyFeatures.LocaleOf(packs);
        var lits = SourceKeys(root);
        Assert.That(lits.Count, Is.GreaterThan(1000), "the sweep found the source's keys");
        var wrong = new List<string>();
        foreach (var l in Languages(packs))
        {
            var flash = GameStrings.FlashTable(packs, l, locale);
            var common = new GameStrings(packs, l).CommonTables().Common;
            foreach (var ((key, isFlash), where) in lits)
            {
                bool inFlash = flash.TryGetValue("$" + key, out var text), inCommon = common.ContainsKey(key);
                bool ours = inFlash && GameStrings.OwnFlashText.TryGetValue("$" + key, out var own) && own == text;
                if (isFlash ? !inFlash && inCommon : inFlash && !ours && !inCommon)
                    wrong.Add($"{l}: {(isFlash ? "$" : "")}{key} ({(isFlash ? "Flash lookup, common row" : "common lookup, Flash row")}) {string.Join(" ", where.Take(3))}");
            }
        }
        TestContext.WriteLine($"{lits.Count} keys");
        Assert.That(wrong, Is.Empty);
    }

    static List<string> Languages(PackSet packs) => packs.List("Xml").Where(e => e.StartsWith("string/") && e.EndsWith("/korflash.xml"))
        .Select(e => e.Split('/')[1]).Distinct().OrderBy(x => x).ToList();

    /// <summary>The source's key literals: (key without "$", whether the lookup is the Flash one) -> where.</summary>
    static SortedDictionary<(string, bool), SortedSet<string>> SourceKeys(string root)
    {
        var lits = new SortedDictionary<(string, bool), SortedSet<string>>();
        foreach (var dir in new[] { "src", "game" })
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;
            foreach (var f in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (rel.Contains("/contracts/") || rel.Contains("/obj/") || rel.Contains("/bin/") || rel.Contains("/.godot/") || rel.EndsWith(".g.cs")
                    || rel.EndsWith("/CommonStringIds.cs") || rel.EndsWith("/Gms2CommonStringIds.cs")
                    || rel.EndsWith("/TouchWords.Keys.cs")) continue;     // the names of rows whose words it changes, in every table: no lookup
                var lines = File.ReadAllLines(f);
                for (int i = 0; i < lines.Length; i++)
                    foreach (Match m in KeyLiteral.Matches(lines[i]))
                    {
                        string lit = m.Groups[1].Value;
                        bool flash = lit[0] == '$' || m.Index >= 4 && lines[i].AsSpan(m.Index - 4, 4).SequenceEqual("Loc(");
                        var k = (lit.TrimStart('$'), flash);
                        if (!lits.TryGetValue(k, out var set)) lits[k] = set = new();
                        set.Add(rel + ":" + (i + 1));
                    }
            }
        }
        return lits;
    }

    /// <summary>
    /// The bag's Limit Break button and its dialog (CFeatureManager feature UnlimitedEnchant, shown while the data's feature.xml
    /// level is within the Live row) ask the Flash table for these keys. The GMS2 data enables the feature but its string tables
    /// carry no row for any of them (the client's translator then shows the key itself, "$s_inventory_unlimited_enchant"); the
    /// KMS tables have them. Every language of every data set gives words for each.
    /// </summary>
    static readonly string[] LimitBreakKeys =
    {
        "$s_inventory_unlimited_enchant", "$s_inventory_unlimited_enchant_tooltip", "$s_inventory_unlimited_enchant_disable_tooltip",
        "$s_unlimited_enchant_dialog_title", "$s_unlimited_enchant_dialog_notice", "$s_unlimited_enchant_dialog_desc",
        "$s_unlimited_enchant_dialog_enchant", "$s_unlimited_enchant_dialog_retry",
    };

    [Test]
    [GameData]
    public void TheLimitBreakKeysHaveWordsInEveryLanguage()
    {
        var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        var bad = new List<string>();
        foreach (var l in Languages(packs))
        {
            var table = GameStrings.FlashTable(packs, l, locale);
            foreach (var key in LimitBreakKeys)
                if (!table.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text) || text == key || GameStrings.IsUntranslated(text))
                    bad.Add($"{l}: {key} -> {(table.TryGetValue(key, out var v) ? v : "(no row)")}");
        }
        Assert.That(bad, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheLimitBreakFillOnlyFillsWhatTheDataLacks()
    {
        var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        foreach (var l in Languages(packs))
        {
            var folder = GameStrings.FlashKeys(packs.Read("Xml", $"string/{l}/korflash.xml"), locale);
            var table = GameStrings.FlashTable(packs, l, locale);
            foreach (var key in LimitBreakKeys)
                if (folder.TryGetValue(key, out var own) && !GameStrings.IsUntranslated(own))
                    Assert.That(table[key], Is.EqualTo(own), $"{l}: the data's own row for {key} wins");
        }
    }

    /// <summary>One literal key, not derived from the fill code: the en subtitle row of a movie caption is only the localisation
    /// marker, so the table gives the kr folder's text for it.</summary>
    [Test]
    [GameData]
    public void ASubtitleMarkerTakesTheKrFoldersLiteralText()
    {
        var packs = Packs();
        Assume.That(packs.Exists("Xml", "string/en/usmsubtitletext.xml") && packs.Exists("Xml", "string/kr/usmsubtitletext.xml"), "the data holds both subtitle files");
        var table = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        Assert.That(table["KiliansTruth_caption1"], Is.EqualTo("Were you surprised by the reappearance of the missing hero?"));
        Assert.That(table["KiliansTruth_caption4"], Is.EqualTo("The Black Mage."));
    }

    /// <summary>The Flash table is korFlash.xml's rows, then usmSubtitleText.xml's and stringMovie.xml's by their "name" attribute
    /// (NiGFxLocalizeManager::LoadStringTables, nigfxlocalizemanager.cpp:105-134), a later row replacing an earlier one.</summary>
    [Test]
    [GameData]
    public void TheFlashTableHoldsTheThreeFilesInTheClientsOrder()
    {
        var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        foreach (var l in Languages(packs))
        {
            var table = GameStrings.FlashTable(packs, l, locale);
            var expect = new Dictionary<string, string>();
            int files = 0;
            foreach (var (file, attr) in new[] { ("korflash.xml", "value"), ("usmsubtitletext.xml", "name"), ("stringmovie.xml", "name") })
            {
                var entry = packs.List("Xml").FirstOrDefault(e => string.Equals(e, $"string/{l}/{file}", StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                files++;
                GameStrings.FlashKeys(packs.Read("Xml", entry), locale, attr, expect);
            }
            // our own words in the folder's language come before any other language's: Korean where the kr folder is mostly in Korean
            // (the kr folder of a translated data set can be in another language), the phone windows' texts in the others
            if (l == "kr" && expect.Values.Count(GameStrings.IsKorean) * 2 > expect.Count) GameStrings.FillMissing(expect, OwnKoreanText.Rows);
            if (OwnPhoneText.Languages.TryGetValue(l, out var ours)) GameStrings.FillMissing(expect, ours);
            // a row left as the localisation marker takes the kr folder's text, from its whole map (FillUntranslated)
            // (a data set without the kr folder's table, the GMS2 data, has nothing to fill from)
            var kr = packs.List("Xml").FirstOrDefault(e => string.Equals(e, "string/kr/korflash.xml", StringComparison.OrdinalIgnoreCase));
            // and takes the kr rows for the keys it lacks (FillMissing): the merge option choice button is kr only in the restored data
            if (l != "kr" && kr != null)
            {
                var krTable = GameStrings.FlashTable(packs, "kr", locale);
                GameStrings.FillUntranslated(expect, krTable);
                GameStrings.FillMissing(expect, krTable, skipHangul: true);   // but not a kr row in Hangul
            }
            // the kr folder's table takes the en folder's rows (its three files) for the keys it lacks (FillMissing)
            if (l == "kr" && Languages(packs).Contains("en"))
            {
                var en = new Dictionary<string, string>();
                foreach (var (file, attr) in new[] { ("korflash.xml", "value"), ("usmsubtitletext.xml", "name"), ("stringmovie.xml", "name") })
                    if (packs.List("Xml").FirstOrDefault(e => string.Equals(e, $"string/en/{file}", StringComparison.OrdinalIgnoreCase)) is { } enEntry)
                        GameStrings.FlashKeys(packs.Read("Xml", enEntry), locale, attr, en);
                GameStrings.FillMissing(expect, en);
            }
            // and last our own English for the keys no table holds (OwnFlashText)
            GameStrings.FillMissing(expect, GameStrings.OwnFlashText);
            Assert.That(table, Is.EqualTo(expect), l);
            Assert.That(table.Count, Is.GreaterThan(GameStrings.FlashKeys(packs.Read("Xml", $"string/{l}/korflash.xml"), locale).Count),
                l + ": the other files add rows (" + files + " files)");
        }
    }

    // keys these movies name that no string table of either data set has for its own locale: the shop drop-downs of the shared
    // component library (in most movies), the market's two page tooltips,
    // and three collection event rows only a JP client reads
    static readonly HashSet<string> NoTableHas = new(StringComparer.Ordinal)
    {
        "$s_ugcshop_dropdown_gender_female", "$s_ugcshop_dropdown_gender_male", "$s_ugcshop_dropdown_gender_total",
        "$s_ugcshop_dropdown_rank_lowprice", "$s_ugcshop_dropdown_rank_new", "$s_ugcshop_dropdown_rank_sale", "$s_ugcshop_dropdown_rank_topprice",
        "$s_meratmarket_tooltip_btn_nextlist", "$s_meratmarket_tooltip_btn_prevlist",
        "$s_collect_item_group_event_dialog_title", "$s_collect_item_group_event_dialog_desc1", "$s_collect_item_group_event_dialog_desc2",
    };

    /// <summary>No key of the wedding, mentoring and collection event windows (and of the picture upload, the side popup and the
    /// mail window, which carry wedding texts) shows raw: the GMS2 tables have no row for them, so our own wording fills them
    /// (<see cref="GameStrings.OwnFlashText"/>).</summary>
    [Test]
    [GameData]
    public void TheWeddingMentoringAndEventWindowsShowNoRawKey()
    {
        using var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        var table = GameStrings.FlashTable(packs, "en", locale);
        var raw = new SortedSet<string>(StringComparer.Ordinal);
        int movies = 0, tokens = 0;
        foreach (var e in packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            string movie = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
            bool whole = movie.StartsWith("uiwedding", StringComparison.Ordinal) || movie.Contains("mentoring", StringComparison.Ordinal)
                || movie == "uicollectitemgroupeventdialog";
            if (!whole && movie is not ("uiugcimageuploaddialog" or "uisidepopuptalk" or "uimaillistdialog")) continue;
            movies++;
            foreach (var (token, _) in Tokens(SwfMovie.Parse(packs.Read("Resource/Gfx", e))))
            {
                if (!whole && !token.Contains("wedding", StringComparison.Ordinal)) continue;
                tokens++;
                if (!NoTableHas.Contains(token) && !table.ContainsKey(token)) raw.Add($"{movie}: {token}");
            }
        }
        Assert.That(movies, Is.GreaterThanOrEqualTo(12), "the windows' movies are in the data");
        Assert.That(tokens, Is.GreaterThan(120));
        Assert.That(raw, Is.Empty, $"{DataSets.Name}: keys these windows show raw");
    }

    /// <summary>
    /// Whole-list case-sensitivity sweep across all UI movies (and option movies specifically) and string tables: counts
    /// keys that resolve on a case-insensitive pass but not on the case-sensitive one, on both KMS and GMS2 data.
    /// The client's FontTranslator::Mappings (fontconfigparser.h:129, fontconfig.cpp:315-324) and NiGFxLocalizeManager::m_strings
    /// (nigfxlocalizemanager.h:54) are case-sensitive, and the data holds 0 case-only mismatches.
    /// </summary>
    [Test]
    [GameData]
    public void NoMovieOrStringTableKeyMismatchesOnlyByCase()
    {
        using var packs = Packs();
        string locale = LobbyFeatures.LocaleOf(packs);
        var movies = packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x).ToList();
        var allTokens = new HashSet<string>(StringComparer.Ordinal);
        var optionTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in movies)
        {
            SwfMovie m;
            try { m = SwfMovie.Parse(packs.Read("Resource/Gfx", e)); } catch { continue; }
            bool isOption = e.Contains("option", StringComparison.OrdinalIgnoreCase);
            foreach (var (tok, _) in Tokens(m))
            {
                allTokens.Add(tok);
                if (isOption) optionTokens.Add(tok);
            }
        }
        var langs = Languages(packs);
        var caseOnlyHits = new List<string>();
        foreach (var l in langs)
        {
            var flash = GameStrings.FlashTable(packs, l, locale);
            var flashCi = new HashSet<string>(flash.Keys, StringComparer.OrdinalIgnoreCase);
            int allCiOnly = 0, optCiOnly = 0;
            foreach (var tok in allTokens)
                if (!flash.ContainsKey(tok) && flashCi.Contains(tok))
                {
                    allCiOnly++;
                    caseOnlyHits.Add($"{l} flash {tok}");
                }
            foreach (var tok in optionTokens)
                if (!flash.ContainsKey(tok) && flashCi.Contains(tok)) optCiOnly++;
            TestContext.Out.WriteLine($"{DataSets.Name} lang={l}: movies={movies.Count} tokens={allTokens.Count} optionTokens={optionTokens.Count} flash={flash.Count} allCiOnly={allCiOnly} optCiOnly={optCiOnly}");
        }
        Assert.That(caseOnlyHits, Is.Empty, $"{DataSets.Name}: keys resolving only case-insensitively");
    }
}
