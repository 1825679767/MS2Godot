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
}
