using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The client's name check over made-up word tables.</summary>
public class BanTextCheckerTests
{
    static string Table(params string[] names) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2>" + string.Concat(names.Select((n, i) => $"<key id=\"{i + 1}\" name=\"{n}\" />")) + "</ms2>";

    static BanTextChecker Checker() => new(file => file switch
    {
        "reserveIDAll.xml" => Table("Admin"),
        "reserveIDAny.xml" => Table("gm"),
        "banWord.xml" => Table("bad", "badword"),
        "startWithWord.xml" => Table("sys"),
        "banWordAll.xml" => Table("whole"),
        "ugcBanWord.xml" => Table("ugc"),
        _ => null,
    });

    [TestCase("Ab", 0)]
    [TestCase("A", 1)]
    [TestCase("", 1)]
    [TestCase("Abcdefghijkl", 0)]
    [TestCase("Abcdefghijklm", 2)]
    [TestCase("Ab cd", 3)]
    [TestCase(" Abcd", 3)]
    [TestCase("Ab_cd", 3)]
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8\ubc14", 0)]     // six Hangul syllables count as 12
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8\ubc14a", 2)]
    [TestCase("\u00c4bc", 3)]                                 // umlauts only for the German country
    public void Limit(string name, int expected) => Assert.That(Checker().CheckCharacterName(name, out _), Is.EqualTo(expected));

    [TestCase("admin", 5)]
    [TestCase("ADMIN", 5)]
    [TestCase("admins", 0)]
    [TestCase("TheGMx", 6)]
    [TestCase("Verybadword", 8)]
    [TestCase("Sysop", 8)]
    [TestCase("Opsys", 0)]
    [TestCase("Whole", 9)]
    [TestCase("Wholesome", 0)]
    [TestCase("ugcname", 0)]                                  // the UGC table is not in the name checks
    public void Tables(string name, int expected) => Assert.That(Checker().CheckCharacterName(name, out _), Is.EqualTo(expected));

    // CheckPetName (commonstringtable.cpp:754): options 0x91, the limit with spaces allowed and a wide character counting twice
    [TestCase("Ab", 0)]
    [TestCase("A", 1)]
    [TestCase("Abcdefghij", 0)]
    [TestCase("Abcdefghijk", 2)]
    [TestCase("Ab cd", 0)]
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8", 0)]          // five wide characters count as 10
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8\ubc14", 2)]
    [TestCase("Mybadword", 8)]
    public void PetName(string name, int expected) => Assert.That(Checker().CheckPetName(name, 2, 10, out _), Is.EqualTo(expected));

    [Test]
    public void Messages()
    {
        var c = Checker();
        c.CheckCharacterName("A", out var m);
        Assert.That(m, Is.EqualTo("Enter at least 2 letters."));
        c.CheckCharacterName("Verybadword", out m);
        Assert.That(m, Is.EqualTo("Contains a forbidden word (badword)."));
        c.CheckCharacterName("Ab cd", out m);
        Assert.That(m, Is.EqualTo("Can't use spaces or special characters."));
        c.CheckCharacterName("Whole", out m);
        Assert.That(m, Is.EqualTo("This name cannot be used."));         // 0xdf has the limit bit: all_name
        Assert.That(c.CheckClubName("Whole", out m), Is.EqualTo(9));
        Assert.That(m, Is.EqualTo("This word cannot be used."));         // 0xd8 has not: all_word
    }

    [TestCase("Hello", 0)]
    [TestCase("", 0)]                                         // 0xd8 has no limit bit: the limit is not scanned
    [TestCase("Hello there", 0)]
    [TestCase("so bad", 8)]
    [TestCase("Whole", 9)]
    public void GuildNoticeCheck(string text, int expected) => Assert.That(Checker().CheckGuildNoticeText(text, out _), Is.EqualTo(expected));

    [TestCase("My home", 0)]                                  // spaces allowed
    [TestCase("", 1)]
    [TestCase("Abcdefghijklmnop", 0)]
    [TestCase("Abcdefghijklmnopq", 2)]
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8\ubc14\uc0ac\uc544", 0)]     // eight Hangul syllables count as 16
    [TestCase("\uac00\ub098\ub2e4\ub77c\ub9c8\ubc14\uc0ac\uc544a", 2)]
    [TestCase("My_home", 3)]                                  // no punctuation
    [TestCase("Verybadword", 8)]
    public void HomeNameCheck(string name, int expected) => Assert.That(Checker().CheckHomeName(name, out _), Is.EqualTo(expected));

    [Test]
    public void MailTitleAndContentUseTheirOwnWordHitStrings()
    {
        var c = new BanTextChecker(file => file == "banWord.xml" ? Table("bad") : null, key => "<" + key + ">{0}");
        Assert.That(c.CheckMailTitleText("verybad", out var m), Is.EqualTo(8));
        Assert.That(m, Does.StartWith("<s_ban_check_title_err_any_word>"));
        Assert.That(c.CheckContentText("verybad", out m), Is.EqualTo(8));
        Assert.That(m, Does.StartWith("<s_ban_check_comment_err_any_word>"));
    }

    [Test]
    public void GermanUmlauts()
    {
        var c = Checker();
        c.ClientCountry = BanTextChecker.Country.Region2;
        Assert.That(c.CheckCharacterName("\u00c4bc", out _), Is.EqualTo(0));
    }

    // CheckMusicTitle (commonstringtable.cpp:851-866): 3 to 14 letters, spaces allowed, the title package for the limit and word errors.
    [TestCase("My song", 0, null)]
    [TestCase("Ab", 1, "<s_ban_check_title_err_min_length>3")]
    [TestCase("Abcdefghijklmn", 0, null)]
    [TestCase("Abcdefghijklmno", 2, "<s_ban_check_title_err_max_length>14")]
    [TestCase("My_song", 3, "<s_ban_check_title_err_invalid_char>")]
    [TestCase(" Mysong", 3, "<s_ban_check_title_err_invalid_char>")]
    [TestCase("Verybad", 8, "<s_ban_check_title_err_any_word>bad")]
    [TestCase("whole", 9, "<s_ban_check_err_all_name>")]          // kind 1 is not in the package: the default text
    public void MusicTitleCheck(string title, int expected, string message)
    {
        var c = new BanTextChecker(file => file switch
        {
            "banWordAll.xml" => Table("whole"),
            "banWord.xml" => Table("bad"),
            _ => null,
        }, key => "<" + key + ">{0}");
        Assert.That(c.CheckMusicTitle(title, out var m), Is.EqualTo(expected));
        Assert.That(m, Is.EqualTo(message));
    }

    static BanTextChecker MarketChecker() => new(file => file switch
    {
        "reserveIDAll.xml" => Table("Admin"),
        "reserveIDAny.xml" => Table("gm"),
        "reserveWord.xml" => Table("rsv"),
        "banWord.xml" => Table("bad"),
        "ugcBanWord.xml" => Table("ugc"),
        "startWithWord.xml" => Table("sys"),
        "banWordAll.xml" => Table("whole"),
        _ => null,
    }, key => "<" + key + ">{0}");

    // CheckMarketSearchText (FUN_1402261e0, commonstringtable.cpp:958), CheckMarketDescription (:994),
    // and CheckMarketProductName (:1002): CheckTypes(0xf8, true) checks ReserveWord|BanWord|UgcBanWord|StartWith|BanWordAll
    // (NOT Limit, ReserveIdAll, or ReserveIdAny) and allows spaces.
    [TestCase("test market score", 0, null)]
    [TestCase("admin", 0, null)]                                    // ReserveIdAll (0x02) not in 0xf8
    [TestCase("TheGMx", 0, null)]                                   // ReserveIdAny (0x04) not in 0xf8
    [TestCase("my rsv item", 7, "<s_ban_check_err_any_word>rsv")]   // ReserveWord (0x08)
    [TestCase("my bad item", 8, "<s_ban_check_err_any_word>bad")]   // BanWord (0x10)
    [TestCase("my ugc item", 8, "<s_ban_check_err_any_word>ugc")]   // UgcBanWord (0x20)
    [TestCase("sysop item", 8, "<s_ban_check_err_any_word>sys")]    // StartWith (0x40)
    [TestCase("whole", 9, "<s_ban_check_err_all_word>")]            // BanWordAll (0x80) without Limit -> all_word
    public void MarketChecksEnforce0xf8TablesAndAllowSpaces(string text, int expected, string message)
    {
        var c = MarketChecker();

        Assert.That(c.CheckMarketSearchText(text, out var searchMsg), Is.EqualTo(expected));
        Assert.That(searchMsg, Is.EqualTo(message));

        Assert.That(c.CheckMarketDescription(text, out var descMsg), Is.EqualTo(expected));
        Assert.That(descMsg, Is.EqualTo(message));

        Assert.That(c.CheckMarketProductName(text, 10, out var nameMsg), Is.EqualTo(expected));
        Assert.That(nameMsg, Is.EqualTo(message));
    }

    // CheckMarketDescription (commonstringtable.cpp:994): nMax = 200.
    // CheckMarketProductName (commonstringtable.cpp:1002): nMax = tagMax * 3 + 10 (including tagMax <= 0).
    [Test]
    public void MarketDescriptionAndProductNameEnforceClientLengthBounds()
    {
        var c = MarketChecker();

        Assert.That(c.CheckMarketDescription(new string('a', 200), out _), Is.EqualTo(0));
        Assert.That(c.CheckMarketDescription(new string('a', 201), out _), Is.EqualTo(2));

        Assert.That(c.CheckMarketProductName(new string('a', 40), 10, out _), Is.EqualTo(0));
        Assert.That(c.CheckMarketProductName(new string('a', 41), 10, out _), Is.EqualTo(2));

        Assert.That(c.CheckMarketProductName(new string('a', 10), 0, out _), Is.EqualTo(0));
        Assert.That(c.CheckMarketProductName(new string('a', 11), 0, out _), Is.EqualTo(2));

        Assert.That(c.CheckMarketProductName(new string('a', 4), -2, out _), Is.EqualTo(0));
        Assert.That(c.CheckMarketProductName(new string('a', 5), -2, out _), Is.EqualTo(2));

        Assert.That(c.CheckMarketProductName("", -4, out _), Is.EqualTo(2));
    }
}

/// <summary>CBanTextChecker::FilterBanWords / MaskBannedWords / FilterReservedWords (commonstringtable.cpp:1209-1300) over made-up tables.</summary>
public class BanFilterTests
{
    static string Table(params string[] names) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2>" + string.Concat(names.Select((n, i) => $"<key id=\"{i + 1}\" name=\"{n}\" />")) + "</ms2>";

    static BanTextChecker Checker() => new(file => file switch
    {
        "banWord.xml" => Table("bad", "worse,[x]"),
        "startWithWord.xml" => Table("sys"),
        "banWordAll.xml" => Table("whole"),
        "banUrl.xml" => Table("evil.com", "spam.net,[link]"),
        _ => null,
    });

    [TestCase("a bad day", "a *** day")]
    [TestCase("BAD", "***")]
    [TestCase("so worse", "so [x]")]                     // a "word,replacement" row replaces with its text
    [TestCase("whole", "*****")]
    [TestCase("wholesome", "wholesome")]                 // banWordAll is a whole space-separated token only
    [TestCase("a whole b", "a ***** b")]
    [TestCase("sys op", "*** op")]
    [TestCase("hello", "hello")]
    public void FilterBanWordsMasksEachTable(string text, string expected) => Assert.That(Checker().FilterBanWords(text), Is.EqualTo(expected));

    [Test]
    public void StartWithIsSkippedForCountryTwo()
    {
        var c = Checker();
        c.ClientCountry = BanTextChecker.Country.Region2;
        Assert.That(c.FilterBanWords("sys op"), Is.EqualTo("sys op"));
        Assert.That(c.FilterBanWords("bad"), Is.EqualTo("***"));
    }

    [Test]
    public void AGradeOfFiftyOrMoreIsNotFiltered()
    {
        var c = Checker();
        Assert.That(c.MaskBannedWords("bad\r&#", 0x31), Is.EqualTo("***" + "*" + "**"));       // below 0x32 every step runs
        Assert.That(c.MaskBannedWords("bad\r&#", 0x32), Is.EqualTo("bad" + "*" + "**"));   // only the word tables are skipped: the line breaks and "&#" still mask
        Assert.That(c.FilterBanWords("bad", 0x32), Is.EqualTo("bad"));
        Assert.That(c.FilterReservedWords("see evil.com", 0x32), Is.EqualTo("see evil.com"));
    }

    [Test]
    public void MaskBannedWordsAlsoMasksLineBreaksAndNumericEntities()
    {
        var c = Checker();
        Assert.That(c.MaskBannedWords("a\r\nb"), Is.EqualTo("a**b"));
        Assert.That(c.MaskBannedWords("&#65;"), Is.EqualTo("**65;"));
    }

    [Test]
    public void ServerWordListsMaskWithAStar()
    {
        var c = Checker();
        c.SetBanWords(5, new[] { "foo", "bar" });
        Assert.That(c.MaskBannedWords("a foo b bar"), Is.EqualTo("a * b *"));
        c.RemoveBanWords(5);
        Assert.That(c.MaskBannedWords("a foo"), Is.EqualTo("a foo"));
    }

    [TestCase("go evil.com now", "go ******** now")]
    [TestCase("go spam.net", "go [link]")]
    [TestCase("fine text", "fine text")]
    public void FilterReservedWordsReplacesTheBanUrlRows(string text, string expected) => Assert.That(Checker().FilterReservedWords(text), Is.EqualTo(expected));

    [Test]
    public void TheShutdownContentSkipsTheUrlFilter() =>
        Assert.That(Checker().FilterReservedWords("evil.com", 0, true), Is.EqualTo("evil.com"));

    [Test]
    public void QqAddressesSurviveWhenABanUrlRowWouldCutThem()
    {
        var c = new BanTextChecker(file => file == "banUrl.xml" ? Table("qq") : null);
        Assert.That(c.FilterReservedWords("see www.qq.com and qq"), Is.EqualTo("see www.qq.com and **"));
    }

    [Test]
    public void ACleanLineIsReturnedAsTheSameStringWithoutAllocating()
    {
        var c = Checker();
        string line = "hello there, how are you today?";
        string Run() => c.FilterReservedWords(c.MaskBannedWords(line));
        Assert.That(Run(), Is.SameAs(line));
        for (int i = 0; i < 100; i++) Run();
        long Measure(int n)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) Run();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Measure(10);
        Assert.That(Measure(20000), Is.LessThan(20000), "under a byte a call: no per-call allocation");
    }

    // UIItemBillboardDialog's title (checks 0xd8) and description: the title package and the comment package name the word
    [Test]
    public void BillboardTitleAndDescriptionRefuseABannedWord()
    {
        var c = new BanTextChecker(file => file == "banWord.xml" ? Table("bad") : null, key => "<" + key + ">{0}");
        Assert.That(c.CheckBillboardTitle("verybad", out var m), Is.EqualTo(8));
        Assert.That(m, Does.StartWith("<s_ban_check_title_err_any_word>"));
        Assert.That(c.CheckBillboardDescription("verybad", out m), Is.EqualTo(8));
        Assert.That(m, Does.StartWith("<s_ban_check_comment_err_any_word>"));
        Assert.That(c.CheckBillboardTitle("Fine wares, cheap!", out _), Is.EqualTo(0));
        Assert.That(c.CheckBillboardDescription("Fine wares, cheap!", out _), Is.EqualTo(0));
    }
}
