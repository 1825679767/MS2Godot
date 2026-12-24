using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The chat send path's ban filter (uimessenger.cpp:4214-4217 MaskBannedWords + FilterReservedWords, the whisper target's
/// CheckCharacterName) over the data set's own banWord / banWordAll / startWithWord tables (string/en/*.xml).
/// </summary>
[DataFixture]
public class ChatBanFilterTests
{
    static List<string> Words(PackSet packs, string file)
    {
        var xml = PackXml.Text(packs.Read("Xml", "string/en/" + file));
        return XDocument.Parse(xml).Root.Elements("key").Select(k => ((string)k.Attribute("name") ?? "").ToLowerInvariant())
            .Where(n => n.Length >= 3 && n.All(char.IsAsciiLetter)).ToList();
    }

    static MessengerController Chat(PackSet packs, List<UserChatRequest> sent, out MessengerBrowser b)
    {
        b = new MessengerBrowser { Checker = BanTextChecker.FromPacks(packs, "en"), SendPacket = sent.Add };
        b.Model = new UiModel(GameTables.Empty) { HasLocalPlayer = true };
        var win = new MessengerController(null, "w", true, b);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, b.Model);
        return win;
    }

    [Test, GameData]
    public void ABannedWordFromTheDataIsMaskedInTheSentChatLine()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        string word = Words(packs, "banword.xml").First(w => checker.MaskBannedWords("a " + w + " b") == "a " + new string('*', w.Length) + " b");
        var sent = new List<UserChatRequest>();
        var win = Chat(packs, sent, out var b);

        win.SendChat(0x0, "say " + word + " now", "", 0);

        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Message, Is.EqualTo("say " + new string('*', word.Length) + " now"));
    }

    [Test, GameData]
    public void ABanWordAllEntryIsMaskedOnlyAsAWholeToken()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        var all = Words(packs, "banwordall.xml");
        string word = all.First(w => checker.FilterBanWords("a " + w + " b") == "a " + new string('*', w.Length) + " b"
            && checker.FilterBanWords("x" + w + "x") == "x" + w + "x");
        Assert.That(checker.FilterBanWords("hi " + word), Is.EqualTo("hi " + new string('*', word.Length)));
        Assert.That(checker.FilterBanWords("x" + word + "x"), Is.EqualTo("x" + word + "x"));
    }

    [Test, GameData]
    public void AStartWithEntryIsMaskedUnlessTheCountryIsTwo()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        string word = Words(packs, "startwithword.xml").First();
        string masked = new('*', word.Length);
        checker.ClientCountry = BanTextChecker.Country.Korea;           // the data's own region is tested in TheCheckersCountryIsTheDataRegion
        Assert.That(checker.FilterBanWords(word + " rest"), Does.StartWith(masked));
        checker.ClientCountry = BanTextChecker.Country.Region2;
        Assert.That(checker.FilterBanWords(word + " rest"), Does.Not.StartWith(masked));
    }

    [Test, GameData]
    public void AGameMasterGradeSendsTheLineAsTyped()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        string word = Words(packs, "banword.xml").First(w => checker.FilterBanWords(w) != w);
        var sent = new List<UserChatRequest>();
        var win = Chat(packs, sent, out var b);
        b.GmLevel = () => 0x32;

        win.SendChat(0x0, word, "", 0);

        Assert.That(sent[0].Message, Is.EqualTo(word));
    }

    // field kind (1 solo, 2 squad), out of the game -> the chat kinds sent
    [TestCase(0, false, new[] { 0, 4, 7, 0xb })]
    [TestCase(1, false, new[] { 0, 4, 0xb })]
    [TestCase(2, false, new[] { 0, 4, 7, 0xb })]
    [TestCase(1, true, new[] { 4, 0xb })]
    [TestCase(2, true, new[] { 4, 7, 0xb })]
    public void ASurvivalFieldLimitsTheChatKinds(int field, bool outOfGame, int[] sentKinds)
    {
        var sent = new List<UserChatRequest>();
        var b = new MessengerBrowser { SendPacket = sent.Add, Model = new UiModel(GameTables.Empty) { HasLocalPlayer = true } };
        b.SurvivalField = () => field;
        b.OutOfGame = () => outOfGame;
        foreach (int kind in new[] { 0, 4, 7, 0xb }) b.SendUserChat(new UserChatRequest(kind, "hello", "Someone", 0));
        Assert.That(sent.Select(c => c.Kind), Is.EqualTo(sentKinds));

        sent.Clear();
        b.GmLevel = () => 0x32;
        foreach (int kind in new[] { 0, 4, 7, 0xb }) b.SendUserChat(new UserChatRequest(kind, "hello", "Someone", 0));
        Assert.That(sent, Has.Count.EqualTo(4), "a game master's lines always go out");
    }

    [Test, GameData]
    public void ACleanLineIsSentWithoutAllocatingForTheFilter()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        string line = "hello there, how are you today?";
        string Run() => checker.FilterReservedWords(checker.MaskBannedWords(line));
        Assert.That(Run(), Is.SameAs(line));
        long Measure(int n)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) Run();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Measure(10);
        long few = Measure(1000), many = Measure(20000);
        TestContext.Out.WriteLine($"ALLOC 1000 runs={few} B, 20000 runs={many} B");
        // a per-call allocation costs 24 bytes or more a run (480000 here); the few hundred bytes of a tiered-JIT step are not per call
        Assert.That(many, Is.LessThan(20000));
    }

    [Test, GameData]
    public void AWhisperTargetThatTheNameCheckRefusesSendsNothing()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        string word = Words(packs, "banword.xml").First(w => w.Length <= 10 && checker.CheckCharacterName(w, out _, false) != 0);
        var b = new MessengerBrowser { Checker = checker };
        Assert.That(b.TargetCheck(word), Is.Not.EqualTo(0));
        Assert.That(b.TargetCheck("Zqxv"), Is.EqualTo(0));
        Assert.That(new MessengerBrowser().TargetCheck(word), Is.EqualTo(0), "no checker: nothing refused");
    }

    /// <summary>GetXmlPath("Table", "banUrl.xml") finds the locale folder's file (table/kr/ on KMS, table/na/ on GMS2).</summary>
    [Test, GameData]
    public void TheBanUrlTableOfTheDataMasksItsEntriesAndAKnownSiteSurvives()
    {
        using var packs = new PackSet(DataSets.Dir());
        string entry = TablePath.Resolve(packs, "banUrl.xml");
        if (entry == null) { Assert.Ignore("the data has no banUrl.xml"); return; }
        var keys = XDocument.Parse(PackXml.Text(packs.Read("Xml", entry))).Root.Elements("key")
            .Select(k => ((string)k.Attribute("name") ?? "").ToLowerInvariant()).Where(n => n.Length >= 3 && n.All(c => char.IsAsciiLetter(c) || c == '.')).ToList();
        if (keys.Count == 0) { Assert.Ignore("the data's banUrl.xml has no entries"); return; }
        var checker = BanTextChecker.FromPacks(packs, "en");
        string e = keys[0];
        string masked = checker.FilterReservedWords("go x" + e + " now");
        Assert.That(masked, Does.Not.Contain(e), "the table's entry is masked");
        Assert.That(masked, Does.StartWith("go x").And.EndWith(" now"));
        Assert.That(checker.FilterReservedWords("see www.qq.com now"), Is.EqualTo("see www.qq.com now"), "the hashed allow-list entry stays");
    }

    /// <summary>The checker's country is the data's region (DAT_143ab0248): KMS data 0 (the start-with words mask), GMS2 data 2 (they do
    /// not, and a character name may hold the European letters).</summary>
    [Test, GameData]
    public void TheCheckersCountryIsTheDataRegion()
    {
        using var packs = new PackSet(DataSets.Dir());
        var checker = BanTextChecker.FromPacks(packs, "en");
        Assert.That((int)checker.ClientCountry, Is.EqualTo(LobbyFeatures.RegionOf(packs)));
        if (LobbyFeatures.RegionOf(packs) != 2) return;
        string word = Words(packs, "startwithword.xml").First();
        Assert.That(checker.FilterBanWords(word + " rest"), Does.Not.StartWith(new string('*', word.Length)), "no start-with pass on GMS2");
        var b = new MessengerBrowser { Checker = checker };
        Assert.That(b.TargetCheck("M\u00fcller"), Is.EqualTo(0));
        Assert.That(b.TargetCheck("Jo\u00e3o"), Is.EqualTo(0));
    }
}
