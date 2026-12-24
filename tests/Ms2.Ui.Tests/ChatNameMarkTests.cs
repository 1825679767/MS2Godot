using Ms2.Formats;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The player's own name in other players' chat lines (<see cref="ChatNameMark"/>): what counts as the name and
/// what the mark changes.</summary>
public class ChatNameMarkTests
{
    const string Open = "<font color='" + ChatNameMark.Color + "'>", Close = "</font>";
    // a Korean name (nabi) and words around it
    const string Nabi = "\uB098\uBE44", Nim = "\uB2D8", Ga = "\uAC00", Hyogwa = "\uD6A8\uACFC", Beom = "\uBC94";
    const string I = "\uC774", Hante = "\uD55C\uD14C", Kkeseo = "\uAED8\uC11C", Cheoreom = "\uCC98\uB7FC";

    [TestCase("hi Alice!", true)]
    [TestCase("ALICE come here", true)]
    [TestCase("alice", true)]
    [TestCase("(Alice)", true)]
    [TestCase("Alices", false)]
    [TestCase("Malice", false)]
    [TestCase("Alice2", false)]
    [TestCase("Alice" + Nim, true)]
    [TestCase(Ga + "Alice", true)]
    [TestCase("", false)]
    public void ALatinNameIsAWordOfItsOwn(string text, bool called) => Assert.That(ChatNameMark.Names(text, "Alice"), Is.EqualTo(called));

    [TestCase(Nabi, true)]
    [TestCase(Nabi + Nim, true)]
    [TestCase(Nabi + Ga, true)]
    [TestCase(Nabi + Nim + Ga + " ?", true)]
    [TestCase(Nabi + I + Ga, true)]
    [TestCase(Nabi + I + Hante, true)]
    [TestCase(Nabi + Nim + Kkeseo, true)]
    [TestCase(Nabi + Cheoreom, true)]
    [TestCase(Nabi + I + Beom, false)]
    [TestCase(Nabi + Hyogwa, false)]
    [TestCase(Beom + Nabi, false)]
    [TestCase("x" + Nabi, false)]
    [TestCase(Nabi + "2", false)]
    public void AKoreanNameMayHaveItsEndingsBehindIt(string text, bool called) => Assert.That(ChatNameMark.Names(text, Nabi), Is.EqualTo(called));

    [Test]
    public void TagsLinksAndEntitiesAreNotText()
    {
        const string item = "<a href='event:itemTooltip,1,3,1,15000001,3'>[Alice]</a>";
        Assert.That(ChatNameMark.Names(item, "Alice"), Is.False);
        Assert.That(ChatNameMark.Names("<img src='img://Alice'/>", "Alice"), Is.False);
        Assert.That(ChatNameMark.Names("a &lt; b", "lt"), Is.False);
        Assert.That(ChatNameMark.Names("&lt;Alice&gt;", "Alice"), Is.True);
        Assert.That(ChatNameMark.Names("you & Alice", "Alice"), Is.True);
        Assert.That(ChatNameMark.Mark(item + " Alice", "Alice", ChatNameMark.Name), Is.EqualTo(item + " " + Open + "Alice" + Close));
    }

    [Test]
    public void TheMarkKeepsTheTextAsTyped()
    {
        Assert.That(ChatNameMark.Mark("alice, ALICE!", "Alice", ChatNameMark.Name), Is.EqualTo($"{Open}alice{Close}, {Open}ALICE{Close}!"));
        Assert.That(ChatNameMark.Mark("hi alice", "Alice", ChatNameMark.Line), Is.EqualTo(Open + "hi alice" + Close));
        const string text = "hi alice", other = "hi all";
        Assert.That(ChatNameMark.Mark(text, "Alice", ChatNameMark.Off), Is.SameAs(text));
        Assert.That(ChatNameMark.Mark(other, "Alice", ChatNameMark.Line), Is.SameAs(other));
        foreach (string none in new[] { null, "", "A" })
            Assert.That(ChatNameMark.Mark("A alice", none, ChatNameMark.Name), Is.EqualTo("A alice"), "no name, or one letter");
    }

    [Test]
    public void TheStoredModeReadsBack()
    {
        foreach (int mode in new[] { ChatNameMark.Off, ChatNameMark.Name, ChatNameMark.Line })
            Assert.That(ChatNameMark.Parse(mode.ToString()), Is.EqualTo(mode));
        Assert.That(ChatNameMark.Parse("off"), Is.EqualTo(ChatNameMark.Off));
        Assert.That(ChatNameMark.Parse(null), Is.EqualTo(ChatNameMark.Name));
    }
}

/// <summary>The same through the chat window's log, with the client's own chat formats and colours.</summary>
[DataFixture]
public class ChatNameMarkMovieTests
{
    static ChatMessage Line(string text, int type = 0, string from = "Alice") => new(11, 22, from, false, 0, text, type, false, 0, "", 0, 0, 0);

    [Test, GameData]
    public void OtherPlayersLinesAreMarkedAndFollowTheOption()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();      // the local player is "Me"
        var calls = new List<(int, string)>();
        c.Browser.NameCalled += (type, name) => calls.Add((type, name));
        string Last() { c.Browser.Process(); return c.Browser.Logs.Last().Msg; }

        c.Browser.OnUserChat(Line("is me here?"));
        Assert.That(Last(), Does.Contain($"<font color='{ChatNameMark.Color}'>me</font> here?"));
        Assert.That(calls, Is.EqualTo(new[] { (0, "Alice") }));
        c.Browser.SetNameMark(ChatNameMark.Line);
        Assert.That(Last(), Does.Contain($"<font color='{ChatNameMark.Color}'>is me here?</font>"), "the kept line follows the option");
        c.Browser.SetNameMark(ChatNameMark.Off);
        Assert.That(Last(), Does.Not.Contain(ChatNameMark.Color).And.Contain("is me here?"));
        c.Browser.OnUserChat(Line("me again"));
        Assert.That(calls, Has.Count.EqualTo(2), "the alert does not depend on the mark");

        c.Browser.SetNameMark(ChatNameMark.Name);
        c.Browser.OnUserChat(Line("me, myself", from: "Me"));
        Assert.That(Last(), Does.Not.Contain(ChatNameMark.Color), "the player's own line");
        c.Browser.OnUserChat(Line("hello all"));
        Assert.That(Last(), Does.Not.Contain(ChatNameMark.Color));
        Assert.That(calls, Has.Count.EqualTo(2));
        c.Browser.OnUserChat(Line("psst me", type: 3));
        Assert.That(calls, Has.Count.EqualTo(2), "a whisper has its own alert");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheMarkStandsOutFromEveryChatColour()
    {
        var t = HudTests.ChatWindow().m.Tables;
        uint mark = Convert.ToUInt32(ChatNameMark.Color[1..], 16);
        static int Far(uint a, uint b) => new[] { 16, 8, 0 }.Max(s => Math.Abs((int)(a >> s & 255) - (int)(b >> s & 255)));
        Assert.Multiple(() =>
        {
            for (int n = 0; n < GameTables.ChatColorKeys.Length; n++)
                Assert.That(Far(mark, t.ChatColor(n)), Is.GreaterThanOrEqualTo(48), $"{GameTables.ChatColorKeys[n]} #{t.ChatColor(n):x6}");
        });
    }
}
