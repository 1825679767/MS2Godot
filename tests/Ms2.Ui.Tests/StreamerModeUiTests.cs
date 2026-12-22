using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
[NonParallelizable]
public class StreamerModeUiTests
{
    static ChatMessage Msg(int type, string name, string text, long chr) =>
        new(11, chr, name, false, 0, text, type, false, 0, "", 0, 0, 0);

    [Test]
    [GameData]
    public void ChatHtmlAndMessengerBrowserRedactAndRefreshOnToggle()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var model = new UiModel(tables);
        model.HasLocalPlayer = true;
        model.Player.Name = "MySecretHero";

        bool streamer = false;
        var whisperNotifies = new List<string>();
        var browser = new MessengerBrowser(model)
        {
            StreamerMode = () => streamer,
            WhisperNotify = (_, text, _) => whisperNotifies.Add(text),
        };

        // Receive normal chat from other player, own party chat, whisper, and guild chat while streamer mode is OFF
        browser.OnUserChat(Msg(0, "FriendAlpha", "hello map", 201));
        browser.OnUserChat(Msg(7, "MySecretHero", "pulling boss", 101));
        browser.OnUserChat(Msg(3, "WhisperBuddy", "my secret phone 555", 202));
        browser.OnUserChat(Msg(8, "GuildMate", "secret guild raid code", 203));

        var before = browser.Logs.Select(l => l.Msg).ToArray();
        Assert.That(before[0], Does.Contain("FriendAlpha").And.Contain("hello map"));
        Assert.That(before[1], Does.Contain("MySecretHero").And.Contain("pulling boss"));
        Assert.That(before[2], Does.Contain("WhisperBuddy").And.Contain("my secret phone 555"));
        Assert.That(before[3], Does.Contain("GuildMate").And.Contain("secret guild raid code"));
        Assert.That(whisperNotifies[^1], Is.EqualTo("my secret phone 555"));

        // Toggle streamer mode ON and refresh: all existing lines re-render cleanly without leaks
        streamer = true;
        browser.RefreshStreamerMode();
        var after = browser.Logs.Select(l => l.Msg).ToArray();
        Assert.That(after[0], Does.Contain(StreamerMode.NeutralPlayerLabel).And.Contain("hello map"));
        Assert.That(after[0], Does.Not.Contain(">FriendAlpha<"));
        Assert.That(after[1], Does.Contain(StreamerMode.NeutralSelfLabel).And.Contain("pulling boss"));
        Assert.That(after[1], Does.Not.Contain(">MySecretHero<"));
        Assert.That(after[2], Does.Contain(StreamerMode.HiddenWhisperText));
        Assert.That(after[2], Does.Not.Contain("my secret phone 555"));
        Assert.That(after[3], Does.Contain(StreamerMode.HiddenGuildText));
        Assert.That(after[3], Does.Not.Contain("secret guild raid code"));

        // New whisper while streamer mode is ON masks the WhisperNotify toast too
        browser.OnUserChat(Msg(3, "WhisperBuddy", "another secret", 202));
        Assert.That(whisperNotifies[^1], Is.EqualTo(StreamerMode.HiddenWhisperText));
        Assert.That(browser.Logs.Last().Msg, Does.Not.Contain("another secret"));

        // Toggle OFF restores the real text
        streamer = false;
        browser.RefreshStreamerMode();
        var restored = browser.Logs.Select(l => l.Msg).ToArray();
        Assert.That(restored[2], Does.Contain("my secret phone 555"));
        Assert.That(restored[3], Does.Contain("secret guild raid code"));
    }

    [Test]
    public void ChatSpeakerBalloonSuppressesGuildChatWhenStreamerModeOn()
    {
        bool streamer = true;
        bool localCalled = false;
        var speaker = new ChatSpeakerBalloon(null)
        {
            StreamerMode = () => streamer,
            LocalPlayer = () => { localCalled = true; return null; },
        };
        // Suppresses guild balloon (type 8 and 0x17) immediately before even looking up local player
        Assert.That(speaker.Show("GuildMate", "secret guild", 8), Is.Zero);
        Assert.That(speaker.Show("GuildMate", "secret guild", 0x17), Is.Zero);
        Assert.That(localCalled, Is.False);

        // Normal chat still reaches LocalPlayer lookup
        speaker.Show("FriendAlpha", "hello", 0);
        Assert.That(localCalled, Is.True);
    }

    [Test]
    [GameData]
    public void ExtendedSurfacesRedactClubWeddingWhisperRefusedMinimapPartyAndInvites()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        bool streamer = true;
        var rootModel = new UiModel(tables) { StreamerMode = () => streamer, HasLocalPlayer = true };
        rootModel.Player.Name = "MySecretHero";
        var childModel = new UiModel(tables, localPlayerOf: rootModel);
        Assert.That(childModel.IsStreamerMode, Is.True, "child UiModel inherits parent StreamerMode");

        // 1) Club chat (0x14), Wedding line (0x19), and Whisper-refused (case 6)
        var notices = new List<string>();
        var browser = new MessengerBrowser(rootModel)
        {
            ClubName = _ => "SecretClubName",
            ShowSystemNotice = (text, _, _) => notices.Add(text),
        };
        browser.OnUserChat(new ChatMessage(11, 204, "ClubMate", false, 0, "secret club talk", 0x14, false, 0, "", 99, 0, 0));
        string clubLine = browser.Logs.Last().Msg;
        Assert.That(clubLine, Does.Not.Contain("SecretClubName").And.Not.Contain("secret club talk"));
        Assert.That(clubLine, Does.Contain(StreamerMode.HiddenClubLabel).And.Contain(StreamerMode.HiddenClubChatText));

        browser.OnUserChat(Msg(6, "RefusedTarget", "refused", 205));
        Assert.That(notices.Last(), Does.Not.Contain("RefusedTarget"));
        Assert.That(notices.Last(), Does.Contain(StreamerMode.NeutralPlayerLabel));

        var wedCtx = new ChatHtml.Context { Tables = tables, LocalName = "MySecretHero", StreamerMode = true };
        string wedHtml = ChatHtml.WeddingLine(
            wedCtx,
            Msg(0x19, "WeddingAnnouncer", "join us", 206),
            new WeddingChatHall(1, 1, 1, 0, "SecretBride", "SecretGroom"),
            "join us",
            12);
        Assert.That(wedHtml, Does.Not.Contain(">SecretBride<").And.Not.Contain(">SecretGroom<").And.Not.Contain(">WeddingAnnouncer<"));

        // 2) Minimap other-player tooltip redaction
        var other = new MinimapController.OtherPlayer
        {
            CharacterId = 301,
            Name = "NearbySecret",
            TodayMemo = "my discord tag 9999",
        };
        string tipHidden = MinimapController.OtherPlayerTip(tables, other, streamerMode: true);
        Assert.That(tipHidden, Does.Not.Contain("NearbySecret").And.Not.Contain("my discord tag 9999"));
        Assert.That(tipHidden, Does.Contain(StreamerMode.NeutralPlayerLabel));

        // 3) PartyController MemberObject masks names & channel when Model.IsStreamerMode is true
        var partyBook = new PartyBook();
        var partyCtrl = new PartyController { Party = partyBook, SelfCharacterId = 101 };
        var (_, partyPlayer) = TestData.Movies(TestData.Packs(DataSets.Dir())).Open(partyCtrl.Movie, r => r.Budget = 20_000_000, partyCtrl.Libraries);
        var partyHost = new UiHost(partyPlayer, partyCtrl, childModel);
        Assert.That(partyHost.Load(), Is.True);
        var selfMember = new PartyMember { User = new PartyUser { CharacterId = 101, Name = "MySecretHero", Level = 60, Job = 10, Channel = 7, MapId = 2000001 }, Leader = true };
        var otherMember = new PartyMember { User = new PartyUser { CharacterId = 202, Name = "PartyBuddy", Level = 60, Job = 20, Channel = 7, MapId = 2000001 } };
        var selfObj = partyCtrl.MemberObject(selfMember, 0xa0);
        var otherObj = partyCtrl.MemberObject(otherMember, 0xa0);
        Assert.That(selfObj["name"], Is.EqualTo(StreamerMode.NeutralSelfLabel));
        Assert.That(otherObj["name"], Is.EqualTo(StreamerMode.NeutralPlayerLabel + " 1"), "each member has a label of their own, the same in every window");
        Assert.That(otherObj["chName"], Is.EqualTo(StreamerMode.HiddenChannelLabel));

        // 4) PartyInviteBox & GuildInviteBox mask inviter and guild name when streamerMode is true
        MessageBoxQueue.Clear(0);
        var prevCommon = MessageBoxData.CommonByKey;
        try
        {
            MessageBoxData.CommonByKey = k => k == "s_msg_party_invite" ? "{0} invited you to party"
                : k == "s_msg_guild_invite" ? "{0} invited you to guild {1}" : "{0} {1}";
            // the numbered label of the other windows, so the user can tell who asks
            var names = new StreamerNames();
            names.Label("SomebodyElse", false, true);
            Func<string, string> label = n => names.Label(n, false, true);
            var pBox = PartyInviteBox.OnInvite(new PartyInvite("SecretInviter", 0), false, false, _ => { }, label);
            Assert.That(pBox.Msg, Does.Not.Contain("SecretInviter").And.Contain(StreamerMode.NeutralPlayerLabel + " 2"));
            var gBox = GuildInviteBox.Show(new GuildInviteInfo { GuildId = 1, GuildName = "SecretGuildName", Inviter = "SecretOfficer" }, label, streamerMode: true);
            Assert.That(gBox.Msg, Does.Not.Contain("SecretOfficer").And.Not.Contain("SecretGuildName").And.Contain(StreamerMode.NeutralPlayerLabel + " 3"));
        }
        finally
        {
            MessageBoxData.CommonByKey = prevCommon;
            MessageBoxQueue.Clear(0);
        }
    }
}
