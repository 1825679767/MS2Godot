using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>vfunc_84's routing of a user's chat line (MessengerBrowser.OnUserChat), TextToHtml's helpers and the
/// report log.</summary>
public class ChatTests
{
    static ChatMessage Msg(int type, string text = "hi", long chr = 22, int commonId = 0, byte img = 0) =>
        new(11, chr, "name", false, commonId, text, type, false, 0, "win", 0, 0, img);

    sealed class Sinks
    {
        public readonly List<string> Calls = new();
        public MessengerBrowser Browser(bool wedding = false) => new()
        {
            ShowSystemNotice = (t, type, log) => Calls.Add($"notice {type} {log} {t}"),
            SystemSound = s => Calls.Add($"sound {s}"),
            WhisperNotify = (c, t, w) => Calls.Add($"whisper {c} {t} {w}"),
            UserCommand = t => Calls.Add($"command {t}"),
            FieldStringNotice = () => Calls.Add("field"),
            ChatBalloon = (n, t, type) => Calls.Add($"balloon {type}"),
            FeatureEnabled = id => wedding && id == MessengerBrowser.WeddingFeature,
            ServerTime = () => 100,
        };
    }

    [Test]
    public void Routing()
    {
        var s = new Sinks();
        var b = s.Browser();
        b.OnUserChat(Msg(3));
        Assert.That(s.Calls, Is.EqualTo(new[] { "whisper 22 hi win", $"sound {MessengerBrowser.WhisperSound}", "balloon 3" }));
        Assert.That(b.Logs.Single().Kind, Is.EqualTo(4));

        s.Calls.Clear();
        b.OnUserChat(Msg(0x11));
        Assert.That(s.Calls, Is.EqualTo(new[] { "notice 1 True hi", "balloon 17" }));

        s.Calls.Clear();
        b.OnUserChat(Msg(0xd, commonId: 0x35));
        Assert.That(s.Calls[0], Is.EqualTo("field"));

        s.Calls.Clear();
        b.OnUserChat(Msg(0x12));
        Assert.That(s.Calls, Is.EqualTo(new[] { "balloon 18", $"notice {SystemTextController.GuildMegaphone} False ", $"sound {MessengerBrowser.GuildMegaphoneSound}" }));
        Assert.That(b.Logs.Last().Kind, Is.EqualTo(0x18));

        s.Calls.Clear();
        int logs = b.Logs.Count;
        b.OnUserChat(Msg(10, "/cmd"));
        Assert.That(s.Calls, Is.EqualTo(new[] { "command /cmd" }));
        b.OnUserChat(Msg(0xf));                        // "hi" is no announcement (fewer than 4 fields): dropped
        b.OnUserChat(Msg(0x19));                       // no wedding feature: dropped
        b.OnUserChat(Msg(0, "<FONT size='12'></FONT>"));   // empty once the tags are gone
        Assert.That(b.Logs.Count, Is.EqualTo(logs));
    }

    [Test]
    public void BlocksEndIt()
    {
        var s = new Sinks();
        var b = s.Browser();
        b.IsBlinded = n => n == "name";
        b.OnUserChat(Msg(0));
        b.IsBlinded = _ => false;
        b.IsBlockedBuddy = (n, c) => c == 22;
        b.OnUserChat(Msg(0));
        Assert.That(b.Logs, Is.Empty);
        b.OnUserChat(Msg(4));                          // a whisper sent is not checked against the block list
        Assert.That(b.Logs.Single().Kind, Is.EqualTo(4));
        var sent = new List<UserChatRequest>();
        b.SendPacket = sent.Add;
        b.RefuseWhispers = () => true;
        b.IsBlockedBuddy = (_, _) => false;
        s.Calls.Clear();
        b.OnUserChat(Msg(3));
        Assert.That(s.Calls, Is.Empty, "a refused whisper is not shown");
        Assert.That(sent, Is.EqualTo(new[] { new UserChatRequest(6, "", "name", 0) }), "CommandChat kind 6 to the sender");
    }

    [Test]
    public void WeddingLineNeedsTheFeature()
    {
        var b = new Sinks().Browser(wedding: true);
        bool read = false;
        b.OnUserChat(Msg(0x19), () => { read = true; return null; });
        Assert.That(read, Is.True);
        Assert.That(b.Logs.Single().Kind, Is.EqualTo(0x17));
    }

    [Test]
    public void RemoveHtmlTag()
    {
        Assert.That(MessengerBrowser.RemoveHtmlTag("a<FONT size='12'>b</font>c", "FONT"), Is.EqualTo("abc"));
        Assert.That(MessengerBrowser.RemoveHtmlTag("a<p>b", "P"), Is.EqualTo(""));            // no close
        Assert.That(MessengerBrowser.RemoveHtmlTag("a<p b", "P"), Is.EqualTo(""));            // no '>'
        Assert.That(MessengerBrowser.RemoveHtmlTag("plain", "P"), Is.EqualTo("plain"));
        Assert.That(MessengerBrowser.RemoveChatTags("<P><FONT>x</FONT></P><BR></BR>"), Is.EqualTo("x"));
    }

    [Test]
    public void ReportLine()
    {
        var b = new MessengerBrowser { ServerTime = () => 5 };
        Assert.That(b.ReportLine("n", "h", 0x14), Is.False);
        Assert.That(b.ReportLine("n", "h", 1), Is.True);
        Assert.That(b.TimedLogs.Single(), Is.EqualTo((5L, "[Normal][n] h")));
        for (int i = 0; i < 60; i++) b.ReportLine("n", "h" + i, 0x1a);
        Assert.That(b.TimedLogs.Count, Is.EqualTo(0x33));
        Assert.That(b.Reports.Count, Is.EqualTo(61));
    }

    [Test]
    public void HtmlHelpers()
    {
        Assert.That(ChatHtml.Kind(0x10), Is.EqualTo(0x17));
        Assert.That(ChatHtml.Kind(0xc), Is.EqualTo(0x16));
        Assert.That(ChatHtml.Kind(7), Is.EqualTo(2));
        Assert.That(ChatHtml.Kind(0), Is.EqualTo(1));
        Assert.That(ChatHtml.FixColor("<FONT COLOR=\"#FFFFFE\">", 0xabc), Is.EqualTo("<FONT COLOR='#ABC'>"));
        Assert.That(ChatHtml.FixColor("color=\"#fffffe\"", 0xabc), Is.EqualTo("color=\"#fffffe\""));
        Assert.That(ChatHtml.ReplaceFontSize(20, "size='12' SIZE=\"18\" size='24' size='25'"), Is.EqualTo("size='20' SIZE=\"20\" size='20' size='25'"));
        Assert.That(ChatHtml.Wcstoi64Hex(" 0xff"), Is.EqualTo(255));
        Assert.That(ChatHtml.Wcstoi64Hex("-10"), Is.EqualTo(-16));
        Assert.That(ChatHtml.Wcstoi64Hex("zz"), Is.EqualTo(0));
        Assert.That(ChatHtml.Wcstoi64Hex("ffffffffffffffffff"), Is.EqualTo(long.MaxValue));
        var t = GameTables.Empty;
        Assert.That(ChatHtml.OwnColor(t, false, false, 7), Is.EqualTo(7));
        Assert.That(ChatHtml.OwnColor(t, true, true, 7), Is.EqualTo(7));
        Assert.That(ChatHtml.HasImage(t, Msg(0, img: 1)), Is.EqualTo(t.MentoringShowIcon));
        Assert.That(ChatHtml.HasImage(t, Msg(5, img: 1)), Is.False);
        Assert.That(ChatHtml.HasImage(t, Msg(0, img: 0)), Is.False);
        Assert.That(ChatHtml.Line(new ChatHtml.Context(), Msg(0x15), "x", 12), Is.EqualTo(""));
    }

    [Test]
    public void BindClubsWiresClubChatAndLookup()
    {
        var clubs = new ClubBook();
        clubs.AddClub(new ClubInfo { Id = 77, Name = "StarClub", State = 2 });
        clubs.AddClub(new ClubInfo { Id = 88, Name = "StagedClub", State = 1 });
        var b = new MessengerBrowser();
        b.BindClubs(clubs);

        Assert.That(b.ClubName(77), Is.EqualTo("StarClub"));
        Assert.That(b.ClubName(99), Is.EqualTo(""));
        Assert.That(b.ClubIdByName("StarClub"), Is.EqualTo(77));
        Assert.That(b.ClubIdByName("StagedClub"), Is.EqualTo(0), "only established clubs (state 2) resolve by name");
        Assert.That(b.HasClub(77), Is.True);
        Assert.That(b.HasClub(88), Is.True);
        Assert.That(b.HasClub(99), Is.False);

        // ChatHtml.Line for type 0x14 (texttohtml.cpp:571) passes ClubName(m.ClubId) as format arg {3}
        var sent = new List<UserChatRequest>();
        b.SendPacket = sent.Add;
        b.Model = new UiModel(GameTables.Empty) { HasLocalPlayer = true };
        var win = new MessengerController(null, "w", true, b);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, b.Model);
        win.SendChat(0x14, "hello club", "", 77);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That((sent[0].Kind, sent[0].Message, sent[0].Value), Is.EqualTo((0x14, "hello club", 77L)));
        Assert.That(b.TalkTarget, Is.EqualTo("StarClub"));

        // Unknown club id sends nothing and leaves TalkTarget unchanged
        win.SendChat(0x14, "no club", "", 99);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(b.TalkTarget, Is.EqualTo("StarClub"));

        b.BindClubs(null);
        Assert.That((b.ClubName(77), b.ClubIdByName("StarClub"), b.HasClub(77)), Is.EqualTo(("", 0L, false)));
    }
}

public class ChatGuildGateTests
{
    [Test]
    public void BindGuildWiresTheGuildChatGates()
    {
        var b = new MessengerBrowser();
        Assert.That((b.IsInGuild(), b.HasGuildPermission("Ma", 0x800)), Is.EqualTo((false, false)));

        var guild = new GuildBook();
        b.BindGuild(guild);
        Assert.That(b.IsInGuild(), Is.False, "no guild yet");

        var info = new GuildInfo { Id = 7, Name = "Gd", MaxMembers = 50, MasterCharId = 12 };
        info.Members.Add(new GuildMember { Mode = 3, Name = "Ma", CharId = 12, Grade = 0 });
        info.Members.Add(new GuildMember { Mode = 3, Name = "bo", CharId = 13, Grade = 1 });
        info.Grades.Add(new GuildGrade(0, "Master", 4095));
        info.Grades.Add(new GuildGrade(1, "Member", 8));
        guild.Apply(new GuildMessage((byte)0) { GuildId = 7, Info = info });
        Assert.That(b.IsInGuild(), Is.True);
        Assert.That((b.HasGuildPermission("Ma", 0x800), b.HasGuildPermission("bo", 0x800), b.HasGuildPermission("zz", 0x800)),
            Is.EqualTo((true, false, false)), "the megaphone bit 0x800: the master has it, a plain member does not");

        b.BindGuild(null);
        Assert.That((b.IsInGuild(), b.HasGuildPermission("Ma", 0x800)), Is.EqualTo((false, false)));
    }
}

[DataFixture]
public class ChatTestsClubHtml
{
    [Test, GameData]
    public void ClubChatType14RendersClubNameAndClearsOnUnbind()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var clubs = new ClubBook();
        clubs.AddClub(new ClubInfo { Id = 77, Name = "StarClub", State = 2 });
        var b = new MessengerBrowser { Model = new UiModel(tables) { HasLocalPlayer = true } };
        b.BindClubs(clubs);

        var msg = new ChatMessage(11, 22, "Alice", false, 0, "hello club", 0x14, false, 0, "", 77, 0, 0);
        string boundLine = ChatHtml.Line(new ChatHtml.Context { Tables = tables, ClubName = b.ClubName }, msg, "hello club", 12);
        Assert.That(boundLine, Does.Contain("StarClub"));

        b.OnUserChat(msg);
        Assert.That(b.Logs, Has.Count.EqualTo(1));
        Assert.That(b.Logs.Last().Msg, Does.Contain("StarClub").And.Contain("hello club"));

        b.BindClubs(null);
        string unboundLine = ChatHtml.Line(new ChatHtml.Context { Tables = tables, ClubName = b.ClubName }, msg, "hello club", 12);
        Assert.That(unboundLine, Does.Not.Contain("StarClub"));

        b.OnUserChat(msg);
        Assert.That(b.Logs, Has.Count.EqualTo(2));
        Assert.That(b.Logs.Last().Msg, Does.Not.Contain("StarClub"));
    }

    /// <summary>
    /// A type 0x19 line with feature 0x104 is the wedding line (FUN_141841180, texttohtml.cpp:588-635): the user/home links, the
    /// megaphone and move-to-house icons, then the hall link with its id, package, hall and texts, the wedding time and the hall's
    /// map name (KMS; the GMS2 data has no hall rows, so no name).
    /// </summary>
    [Test, GameData]
    public void WeddingLineHasTheHallLinkTimeAndMap()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        int package = 0, hall = 0;
        for (int pid = 1; pid < 500 && package == 0; pid++)
            if (tables.WeddingHalls.HallsOf(pid).FirstOrDefault() is { Value.FieldId: > 0 } h) (package, hall) = (pid, h.Key);
        var b = new MessengerBrowser
        {
            Model = new UiModel(tables) { HasLocalPlayer = true },
            FeatureEnabled = id => id == MessengerBrowser.WeddingFeature,
            DateText = unix => $"T{unix}",
        };
        const long noon = 1_780_000_000;
        var wed = new WeddingChatHall(987654321, package, hall, noon, "Groom", "Bride");
        b.OnUserChat(new ChatMessage(11, 22, "Alice", false, 0, "come", 0x19, false, 0, "", 0, 0, 0), () => wed);
        string html = b.Logs.Single().Msg;
        Assert.That(b.Logs.Single().Kind, Is.EqualTo(0x17));
        Assert.That(html, Does.Contain("event:userSelect,Alice,11,22").And.Contain("event:moveToHome,Alice,11,22"));
        Assert.That(html, Does.Contain(ChatHtml.IconMegaphone6).And.Contain(ChatHtml.IconMoveToHouse).And.Contain("come"));
        if (tables.Common(0x67f).Length == 0)
        {
            // the GMS2 data has neither the hall line's format (s_html_chat_wedding) nor wedding halls: no hall part
            Assert.That(html, Does.Not.Contain("moveToWeddingHall"));
            Assert.That(tables.WeddingHalls.Count, Is.Zero);
            return;
        }
        Assert.That(package, Is.Not.Zero);
        Assert.That(html, Does.Contain($"event:moveToWeddingHall,987654321,{package},{hall},Groom,Bride"));
        Assert.That(html, Does.Contain($"T{noon}").And.Contain("Groom"));
        int field = tables.WeddingHalls.FieldId(package, hall, WeddingHallTable.IsNight(noon));
        Assert.That(tables.MapName(field), Is.Not.Empty);
        Assert.That(html, Does.Contain(tables.MapName(field)));
    }
}
