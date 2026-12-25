using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild dialog's championship and mail callbacks (uiguilddialog.cpp OnSend :753, OnRegistPVP :996, OnUnregistPVP
/// :1054, OnJoinPVP :1065, OnChangedInformArenaMatching :1073, the sendMail / unregistPvP / checkChampionGuild answers :595-620)
/// and CGuildManager's checked sends behind them (SendGuildMail guildmanager.cpp:1109, SendPVPMode3 :1179, SendPVPMode4 :1204).</summary>
public class GuildPvpMailTests
{
    static SeasonDataTable Seasons() => new(System.Xml.Linq.XDocument.Parse(
        "<ms2><Season seasonID='4' eventStart='2022-1-1-0-0-0' eventEnd='2030-1-1-0-0-0' grade1='0' grade2='100' grade3='200' grade4='300' grade5='400' grade6='500' grade7='600'/></ms2>"), "GuildPvP",
        System.Xml.Linq.XDocument.Parse("<ms2><season type='GuildPvP' id='4' name='S4'/></ms2>").Root.Elements("season"));

    /// <summary>A guild of Ma (the master, every right) and Bo (a member with right 8 only), in season 4 of the table.</summary>
    internal static GuildBook Book(List<IOutPacket> sent, List<string> notices)
    {
        var b = GuildDialogTests.InGuild();
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 40, Triple = (0, 0, 0) });
        b.Send = sent.Add;
        b.Notice += (t, _, _) => notices.Add(t);
        b.ZoneOffset = () => 0;
        b.Seasons = Seasons();
        b.ServerTime = () => SeasonDataTable.Time("2025-1-1-0-0-0");
        return b;
    }

    static void SetPvpState(GuildBook b, int state) => b.Apply(new GuildMessage((byte)0x27) { PvpState = state });

    [Test]
    public void SendMailChecksTheLengthsTheBanWordsAndTheMailRightBeforeTheSend()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        Assert.That(b.SendMail(new string('a', 101), "b"), Is.False, "title over 100");
        Assert.That(b.SendMail("t", new string('b', 2001)), Is.False, "body over 2000");
        Assert.That(b.SendMail("", "b"), Is.False);
        Assert.That(b.SendMail("t", ""), Is.False);
        Assert.That(notices, Is.EqualTo(Enumerable.Repeat("c244", 4)));
        notices.Clear();

        b.CheckMailTitle = t => t == "bad" ? "title refused" : null;
        b.CheckContent = t => t == "bad" ? "body refused" : null;
        Assert.That(b.SendMail("bad", "bad"), Is.False);
        Assert.That(b.SendMail("t", "bad"), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "title refused", "body refused" }), "the title check first, then the body's");
        notices.Clear();

        b.PlayerName = () => "Bo";
        Assert.That(b.SendMail("t", "b"), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "c415" }), "no mail right (0x80)");
        Assert.That(sent, Is.Empty);

        b.PlayerName = () => "Ma";
        Assert.That(b.SendMail(new string('a', 100), new string('b', 2000)), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildMailRequest(new string('a', 100), new string('b', 2000)) }));
    }

    [Test]
    public void JoinPvpNeedsTheMatchStateTheTargetGuildAndALivingPlayer()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        b.LocalPlayer = () => (false, false);
        Assert.That(b.JoinPvp(), Is.False);
        SetPvpState(b, 2);
        Assert.That(b.JoinPvp(), Is.False, "the target guild is another one");
        Assert.That(notices, Is.EqualTo(new[] { "c3c5", "c3c7" }));
        notices.Clear();

        b.TargetGuildId = 7;
        b.LocalPlayer = () => null;
        Assert.That(b.JoinPvp(), Is.False);
        Assert.That(notices, Is.Empty, "no player: nothing");
        b.LocalPlayer = () => (true, false);
        Assert.That(b.JoinPvp(), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "c279" }), "dead");
        Assert.That(sent, Is.Empty);

        b.LocalPlayer = () => (false, false);
        Assert.That(b.JoinPvp(), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(3) }));
    }

    /// <summary>The guild the character plays the championship for: asked for with mode 4, whose answer is no guild packet. It frees the
    /// window, and the match can be joined then.</summary>
    [Test]
    public void TheAnswerWithTheChampionGuildFreesTheWindowAndLetsTheMatchBeJoined()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        b.LocalPlayer = () => (false, false);
        SetPvpState(b, 2);
        b.SendPvp(4);
        Assert.That(b.Waiting, Is.True);
        b.AnswerTargetGuild(7, "Gd");
        Assert.That((b.Waiting, b.TargetGuildId, b.TargetGuildName), Is.EqualTo((false, 7L, "Gd")));
        Assert.That(b.JoinPvp(), Is.True);
        Assert.That(b.Waiting, Is.True);
    }

    /// <summary>A question on its way when the game is left is not answered any more: the next login's window does not wait for it.</summary>
    [Test]
    public void LeavingTheGameEndsTheWait()
    {
        var b = Book(new List<IOutPacket>(), new List<string>());
        b.SendPvp(4);
        Assert.That(b.Waiting, Is.True);
        b.LeaveGame();
        Assert.That(b.Waiting, Is.False);
    }

    /// <summary>A packet that makes the book ask again keeps the window waiting for that answer.</summary>
    [Test]
    public void ARequestSentWhileAPacketIsAppliedIsStillWaitedFor()
    {
        var b = Book(new List<IOutPacket>(), new List<string>());
        void Ask(string _, int __, bool ___) => b.SendPvp(4);
        b.Notice += Ask;
        b.SendPvp(1);
        b.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        bool asked = b.Waiting;
        b.Notice -= Ask;
        b.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        Assert.That((asked, b.Waiting), Is.EqualTo((true, false)));
    }

    [Test]
    public void RegistPvpChecksTheSeasonTheChampionshipTheRightAndTheShutdownBeforeTheSend()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        var c = new GuildDialogController(b) { PlayerName = () => "Ma", Common = b.Common };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        b.ServerTime = () => SeasonDataTable.Time("2031-1-1-0-0-0");
        Assert.That(c.OnCallback("OnRegistPVP", Array.Empty<object>()), Is.True);
        b.ServerTime = () => SeasonDataTable.Time("2025-1-1-0-0-0");
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        c.GuildChampionshipOpen = () => true;
        b.PlayerName = () => "Bo";
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        Assert.That(boxes.Select(x => (x.Type, x.Msg, x.Listener)), Is.EqualTo(new[] { (0, "c3f3", (IMessageBoxListener)null), (0, "c3f4", null), (0, "c3f2", null) }));
        b.PlayerName = () => "Ma";
        c.PvpShutdown = () => true;
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        Assert.That(notices, Is.EqualTo(new[] { "c2f7" }));
        Assert.That(sent, Is.Empty);

        c.PvpShutdown = () => false;
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(1) }), "no member count: the client sets it to 10");
        Assert.That(boxes, Has.Count.EqualTo(3));
    }

    /// <summary>The GMS2 OnRegistPVP (@0x140d68645) keeps the member count the KMS exe overwrites with 10: fewer than 3 members
    /// online at level 50 (FUN_14036dc60) or over is the box of BlockFormat(0x3ec, 50) and no send.</summary>
    [Test]
    public void TheGms2RegistCountsTheOnlineMembersAtTheChampionshipLevel()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        b.Common = id => id == 0x3ec ? "level {0}" : $"c{id:x}";
        var c = new GuildDialogController(b) { PlayerName = () => "Ma", Common = b.Common, GuildChampionshipOpen = () => true, RegistCountsMembers = () => true };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        foreach (var m in b.Info.Members) { m.Offline = 0; m.Level = 50; }
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Cy", CharId = 14, Level = 50, Offline = 1 });   // offline
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Di", CharId = 15, Level = 49, Offline = 0 });   // under 50
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        Assert.That(boxes.Select(x => (x.Type, x.Msg)), Is.EqualTo(new[] { (0, "level 50") }));
        Assert.That(sent, Is.Empty);
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Ed", CharId = 16, Level = 60, Offline = 0 });
        c.OnCallback("OnRegistPVP", Array.Empty<object>());
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new PvpRequest(1) }), "three online at 50 or over");
        Assert.That(boxes, Has.Count.EqualTo(1));
    }

    [Test]
    public void UnregistPvpAsksFirst()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        var c = new GuildDialogController(b) { PlayerName = () => "Ma", Common = b.Common };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        b.PlayerName = () => "Bo";
        Assert.That(c.OnCallback("OnUnregistPVP", Array.Empty<object>()), Is.True);
        b.PlayerName = () => "Ma";
        c.OnCallback("OnUnregistPVP", Array.Empty<object>());
        Assert.That(boxes.Select(x => (x.Type, x.Msg, x.Extra)), Is.EqualTo(new[] { (0, "c3f2", ""), (1, "c3f1", "unregistPvP") }));
        Assert.That(boxes[1].Listener, Is.SameAs(c));
        Assert.That(sent, Is.Empty, "the answers are in GuildDialogTests (a closed dialog drops them)");
    }

    [Test]
    public void JoinPvpWithoutATargetGuildAsksToTakeTheChampionship()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        b.Common = id => id == 0x3fa ? "{0} for {1}" : $"c{id:x}";
        var c = new GuildDialogController(b) { PlayerName = () => "Ma", Common = b.Common };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        Assert.That(c.OnCallback("OnJoinPVP", Array.Empty<object>()), Is.True);
        var box = boxes.Single();
        Assert.That((box.Type, box.Msg, box.Extra, box.Check0, box.Check0Selected, box.Agreement), Is.EqualTo((0x1f, "S4 for Gd", "checkChampionGuild", "c9d0", true, false)));
        Assert.That(box.Listener, Is.SameAs(c));
        Assert.That(sent, Is.Empty);

        boxes.Clear();
        b.TargetGuildId = 7;
        SetPvpState(b, 2);
        b.LocalPlayer = () => (false, false);
        c.OnCallback("OnJoinPVP", Array.Empty<object>());
        Assert.That((boxes.Count, sent.Single()), Is.EqualTo((0, (IOutPacket)new PvpRequest(3))), "a target guild: SendPVPMode3");
    }

    [Test]
    public void TheArenaMatchingCheckBoxSetsTheOption()
    {
        var b = GuildDialogTests.InGuild();
        var set = new List<bool>();
        var c = new GuildDialogController(b) { SetInformArena = set.Add };
        Assert.That(c.OnCallback("OnChangedInformArenaMatching", new object[] { false }), Is.True);
        Assert.That(c.OnCallback("OnChangedInformArenaMatching", new object[] { true }), Is.True);
        Assert.That(c.OnCallback("OnChangedInformArenaMatching", Array.Empty<object>()), Is.True);
        Assert.That(set, Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void SendWithoutTheMovieIsTheEmptyMailNotice()
    {
        var sent = new List<IOutPacket>(); var notices = new List<string>();
        var b = Book(sent, notices);
        var c = new GuildDialogController(b) { PlayerName = () => "Ma", Common = b.Common };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        Assert.That(c.OnCallback("OnSend", Array.Empty<object>()), Is.True);
        Assert.That((boxes.Count, notices.Single()), Is.EqualTo((0, "c244")));
        c.OnMessageBox(null, 0, "sendMail");
        Assert.That(sent, Is.Empty, "no movie: no mail is read");
    }
}
