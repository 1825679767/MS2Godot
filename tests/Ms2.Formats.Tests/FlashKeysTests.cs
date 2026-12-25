using System.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>korFlash.xml rows as NiGFxLocalizeManager::ParseStringXml picks them: by locale, later rows win, features ignored.</summary>
[DataFixture]
public class FlashKeysTests
{
    const string Xml = "<ms2>"
        + "<key id=\"$s_a\" value=\"first\" />"
        + "<key id=\"$s_a\" value=\"na only\" locale=\"NA\" />"
        + "<key id=\"$s_b\" value=\"x\\ny\" feature=\"SomeFeature\" />"
        + "<key id=\"$s_c\" value=\"kr only\" locale=\"KR\" />"
        + "</ms2>";

    [Test]
    public void ARowForAnotherLocaleIsSkipped()
    {
        var kr = GameStrings.FlashKeys(Encoding.UTF8.GetBytes(Xml), "KR");
        Assert.That(kr["$s_a"], Is.EqualTo("first"), "the NA row does not replace the general one");
        Assert.That(kr["$s_c"], Is.EqualTo("kr only"));
        var na = GameStrings.FlashKeys(Encoding.UTF8.GetBytes(Xml), "na");
        Assert.That(na["$s_a"], Is.EqualTo("na only"), "the later row of the client's locale wins, case-insensitive");
        Assert.That(na.ContainsKey("$s_c"), Is.False);
    }

    [Test]
    public void TheFeatureAttributeIsNotLookedAtAndEscapesBecomeLineBreaks()
    {
        Assert.That(GameStrings.FlashKeys(Encoding.UTF8.GetBytes(Xml), "KR")["$s_b"], Is.EqualTo("x\ny"));
    }

    [Test]
    public void AnEmptyLocaleAppliesAndOnlyTheWholeNameMatches()
    {
        var m = GameStrings.FlashKeys(Encoding.UTF8.GetBytes(
            "<ms2><key id=\"a\" value=\"all\" locale=\"\" /><key id=\"b\" value=\"na2\" locale=\"NA2\" /><key id=\"c\" value=\"na\" locale=\"NA\" /></ms2>"), "NA");
        Assert.That(m["a"], Is.EqualTo("all"), "an empty locale attribute is no filter");
        Assert.That(m.ContainsKey("b"), Is.False, "NA2 is not NA");
        Assert.That(m["c"], Is.EqualTo("na"));
        Assert.That(GameStrings.FlashKeys(Encoding.UTF8.GetBytes("<ms2><key id=\"b\" value=\"na2\" locale=\"NA2\" /></ms2>"), "NA2")["b"], Is.EqualTo("na2"));
    }

    [Test]
    public void ARowWithoutValueIsItsOwnKeyAndAnEmptyIdIsAdded()
    {
        var m = GameStrings.FlashKeys(Encoding.UTF8.GetBytes("<ms2><key id=\"$s_x\" /><key id=\"\" value=\"blank\" /><key value=\"again\" /></ms2>"), "KR");
        Assert.That(m["$s_x"], Is.EqualTo("$s_x"));
        Assert.That(m[""], Is.EqualTo("again"), "no id keeps the previous row's key, the later text replaces");
    }

    [Test]
    public void ThePathOfTheSubtitleTablesReadsTheNameAttribute()
    {
        // usmSubtitleText.xml and stringMovie.xml carry their text in "name" (LoadStringTables parses them with "name")
        const string movie = "<ms2><key id=\"s_Cut_Blackstar_Crash_01\" name=\"a\\nb\" npc=\"x\" /><key id=\"s_v\" value=\"only value\" /></ms2>";
        var m = GameStrings.FlashKeys(Encoding.UTF8.GetBytes(movie), "KR", "name");
        Assert.That(m["s_Cut_Blackstar_Crash_01"], Is.EqualTo("a\nb"));
        Assert.That(m["s_v"], Is.EqualTo("s_v"), "a row without the attribute is its own key");
    }

    [Test]
    public void ALocalisationMarkerTakesTheKrFoldersText()
    {
        var en = GameStrings.FlashKeys(Encoding.UTF8.GetBytes("<ms2>"
            + "<key id=\"$s_inventory_unlimited_enchant\" value=\"KORFLASH_$S_INVENTORY_UNLIMITED_ENCHANT_VALUE:[F]UnlimitedEnchant\" feature=\"UnlimitedEnchant\" />"
            + "<key id=\"$s_both\" value=\"KORFLASH_$S_BOTH_VALUE\" />"
            + "<key id=\"$s_kept\" value=\"English\" />"
            + "<key id=\"$s_only_here\" value=\"KORFLASH_$S_ONLY_HERE_VALUE\" />"
            + "</ms2>"), "KR");
        var kr = GameStrings.FlashKeys(Encoding.UTF8.GetBytes("<ms2>"
            + "<key id=\"$s_inventory_unlimited_enchant\" value=\"Limit Break\" />"
            + "<key id=\"$s_both\" value=\"KORFLASH_$S_BOTH_VALUE\" />"
            + "<key id=\"$s_kept\" value=\"Korean\" />"
            + "</ms2>"), "KR");
        GameStrings.FillUntranslated(en, kr);
        Assert.That(en["$s_inventory_unlimited_enchant"], Is.EqualTo("Limit Break"), "the marker is not shown");
        Assert.That(en["$s_kept"], Is.EqualTo("English"), "a real text of the language stays");
        Assert.That(en["$s_both"], Does.StartWith("KORFLASH_"), "a marker in both stays as the language has it");
        Assert.That(en["$s_only_here"], Does.StartWith("KORFLASH_"), "a key the kr folder lacks stays as the language has it");
    }

    /// <summary>The real data: no language's UI table shows the marker for a key the kr folder has real text for.</summary>
    [Test]
    [GameData]
    public void NoLanguageOfTheDataShowsAMarkerWhereKrHasText()
    {
        var d = DataSets.Dir();
        using var packs = new Ms2.Formats.Pack.PackSet(d);
        string locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var kr = GameStrings.FlashTable(packs, "kr", locale);
        int checkedLanguages = 0;
        foreach (var lang in new[] { "jp", "en", "cn", "fr", "de", "pt", "es" })
        {
            if (!packs.Exists("Xml", $"string/{lang}/korflash.xml")) continue;
            checkedLanguages++;
            var table = GameStrings.FlashTable(packs, lang, locale);
            var shown = table.Where(kv => GameStrings.IsUntranslated(kv.Value) && kr.TryGetValue(kv.Key, out var t) && !GameStrings.IsUntranslated(t))
                .Select(kv => kv.Key).ToList();
            Assert.That(shown, Is.Empty, $"{lang}: markers shown for keys kr has text for");
        }
        if (checkedLanguages == 0) Assert.Ignore("the data has no other language folder with korflash.xml");
    }

    [Test]
    public void FillMissingAddsOnlyAbsentKeysAndNoMarker()
    {
        var map = new Dictionary<string, string> { ["$s_have"] = "kr text" };
        GameStrings.FillMissing(map, new Dictionary<string, string>
        {
            ["$s_have"] = "en text", ["$s_new"] = "Daily Missions", ["$s_marker"] = "KORFLASH_$S_MARKER_VALUE:[F]Feature",
        });
        Assert.That(map["$s_have"], Is.EqualTo("kr text"), "a key the table has keeps its text");
        Assert.That(map["$s_new"], Is.EqualTo("Daily Missions"), "an absent key takes the fallback's text");
        Assert.That(map.ContainsKey("$s_marker"), Is.False, "a marker is not taken");
    }

    [Test]
    public void OwnFlashTextNeverReplacesAKeyTheDataHas()
    {
        const string key = "$s_inventory_unlimited_enchant";
        Assert.That(GameStrings.OwnFlashText.ContainsKey(key), Is.True);
        var map = new Dictionary<string, string> { [key] = "the data's own text" };
        GameStrings.FillMissing(map, GameStrings.OwnFlashText);
        Assert.That(map[key], Is.EqualTo("the data's own text"), "a data row wins over our own English");
        foreach (var own in GameStrings.OwnFlashText.Keys)
            Assert.That(map.ContainsKey(own), Is.True, own + ": an absent key takes our own text");
        Assert.That(map[key], Is.Not.EqualTo(GameStrings.OwnFlashText[key]));
    }

    [Test]
    public void FillMissingWithSkipHangulLeavesAKoreanTextOut()
    {
        var fallback = new Dictionary<string, string> { ["$s_en"] = "Select an option", ["$s_ko"] = "\uC635\uC158 \uC120\uD0DD", ["$s_jamo"] = "\u3131 key" };
        var map = new Dictionary<string, string>();
        GameStrings.FillMissing(map, fallback, skipHangul: true);
        Assert.That(map, Is.EquivalentTo(new Dictionary<string, string> { ["$s_en"] = "Select an option" }), "only the text without Hangul is taken");
        var kr = new Dictionary<string, string>();
        GameStrings.FillMissing(kr, fallback);
        Assert.That(kr.Count, Is.EqualTo(3), "without the flag every absent key is taken");
    }

    /// <summary>
    /// The real data: the kr folder's table (the client's) has a text for every en key that has one, so the daily mission
    /// dialog's title and points (en only in the KMS2 data) show their text, not the key.
    /// </summary>
    [Test]
    [GameData]
    public void TheKrTableHasEveryEnKeyWithAText()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", "string/kr/korflash.xml") || !packs.Exists("Xml", "string/en/korflash.xml"))
            Assert.Ignore("the data has no kr and en korflash.xml");
        string locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var kr = GameStrings.FlashTable(packs, "kr", locale);
        var en = GameStrings.FlashKeys(packs.Read("Xml", "string/en/korflash.xml"), locale);
        var missing = en.Where(kv => !GameStrings.IsUntranslated(kv.Value) && !kr.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList();
        Assert.That(missing, Is.Empty, "en keys the kr table does not have");
        foreach (var key in new[] { "$s_dailymission_title", "$s_dailymission_point", "$s_dailymission_mp_info" })
            Assert.That(kr.TryGetValue(key, out var t) && t.Length > 0 && t != key, Is.True, key);
    }

    /// <summary>
    /// The real data, the whole list: every key another language's table takes from the kr rows (keys its own three Flash files
    /// lack) is one whose kr text has no Hangul, so an English window never shows Korean the client's kr folder holds (the raw
    /// KMS2_DEV data's kr table has 11 such keys the en one lacks, the KMS2 data's 72); every kr key with a text and no Hangul
    /// is filled, so the merge option window's choice button (kr only in the restored data) shows its text, not the key.
    /// </summary>
    [Test]
    [GameData]
    public void EveryKeyTheKrFillAddsHasNoHangul()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", "string/kr/korflash.xml")) Assert.Ignore("the data has no kr korflash.xml");
        string locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var kr = GameStrings.FlashTable(packs, "kr", locale);
        var languages = packs.List("Xml").Select(e => e.Split('/')).Where(p => p.Length == 3 && p[0].Equals("string", StringComparison.OrdinalIgnoreCase)
                && p[2].Equals("korflash.xml", StringComparison.OrdinalIgnoreCase) && !p[1].Equals("kr", StringComparison.OrdinalIgnoreCase))
            .Select(p => p[1].ToLowerInvariant()).Distinct().ToList();
        if (languages.Count == 0) Assert.Ignore("the data has no other language folder with korflash.xml");
        int added = 0;
        foreach (var lang in languages)
        {
            var own = new Dictionary<string, string>();
            foreach (var (file, attr) in new[] { ("korflash.xml", "value"), ("usmsubtitletext.xml", "name"), ("stringmovie.xml", "name") })
                if (packs.List("Xml").FirstOrDefault(e => e.Equals($"string/{lang}/{file}", StringComparison.OrdinalIgnoreCase)) is { } entry)
                    GameStrings.FlashKeys(packs.Read("Xml", entry), locale, attr, own);
            var table = GameStrings.FlashTable(packs, lang, locale);
            var fill = table.Keys.Where(k => !own.ContainsKey(k)).ToList();
            added += fill.Count;
            Assert.That(fill.Where(k => GameStrings.HasHangul(table[k])).ToList(), Is.Empty, $"{lang}: added keys in Hangul");
            // the kr row, or our own English where the kr row is Hangul (the later GMS2 build's kr table carries the UnlimitedEnchant keys in
            // Korean, which another language does not take, so GameStrings.OwnFlashText fills them), or our own text in this language
            var ownWords = OwnPhoneText.Languages.GetValueOrDefault(lang);
            Assert.That(fill.Where(k => table[k] != kr[k] && ownWords?.GetValueOrDefault(k) != table[k] && !(GameStrings.OwnFlashText.TryGetValue(k, out var ours) && table[k] == ours && GameStrings.HasHangul(kr[k]))).ToList(),
                Is.Empty, $"{lang}: added keys whose text is not the kr row");
            var unfilled = kr.Where(kv => !own.ContainsKey(kv.Key) && !GameStrings.IsUntranslated(kv.Value) && !GameStrings.HasHangul(kv.Value)
                && !table.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList();
            Assert.That(unfilled, Is.Empty, $"{lang}: kr keys with an English text the table lacks");
            if (lang == "en" && kr.TryGetValue("$s_item_merge_select_option", out var text) && !GameStrings.HasHangul(text))
                Assert.That(table["$s_item_merge_select_option"], Is.EqualTo(text), "the merge choice button");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {languages.Count} languages, {added} keys added from kr");
    }
}
