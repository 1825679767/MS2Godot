using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class StreamerModeTests
{
    [Test]
    public void OffPreservesAllValues()
    {
        Assert.That(StreamerMode.NameTagPlayer("HeroName", isSelf: true, enabled: false), Is.EqualTo("HeroName"));
        Assert.That(StreamerMode.NameTagPlayer("OtherPlayer", isSelf: false, enabled: false), Is.EqualTo("OtherPlayer"));
        Assert.That(StreamerMode.NameTagTitlePrefix("Champion ", enabled: false), Is.EqualTo("Champion "));
        Assert.That(StreamerMode.NameTagGuild("MyGuild", enabled: false), Is.EqualTo("MyGuild"));
        Assert.That(StreamerMode.ChatSender("HeroName", isSelf: true, enabled: false), Is.EqualTo("HeroName"));
        Assert.That(StreamerMode.ChatText(3, "secret whisper", enabled: false), Is.EqualTo("secret whisper"));
        Assert.That(StreamerMode.ChatText(8, "secret guild", enabled: false), Is.EqualTo("secret guild"));
        Assert.That(StreamerMode.SuppressChatBalloon(8, enabled: false), Is.False);
        Assert.That(StreamerMode.ServerAddress("play.example.com:20001", enabled: false), Is.EqualTo("play.example.com:20001"));
        Assert.That(StreamerMode.WorldName("NA East", enabled: false), Is.EqualTo("NA East"));
        Assert.That(StreamerMode.LoginSavedId("myaccount", enabled: false), Is.EqualTo("myaccount"));
        Assert.That(StreamerMode.ScreenshotNoticePath("/home/alice/shots/2026.jpg", enabled: false), Is.EqualTo("/home/alice/shots/2026.jpg"));
    }

    [Test]
    public void OnRedactsNamesWhispersGuildChatAndServerInfo()
    {
        Assert.That(StreamerMode.NameTagPlayer("HeroName", isSelf: true, enabled: true), Is.EqualTo(StreamerMode.NeutralSelfLabel));
        Assert.That(StreamerMode.NameTagPlayer("OtherPlayer", isSelf: false, enabled: true), Is.EqualTo(StreamerMode.NeutralPlayerLabel));
        Assert.That(StreamerMode.NameTagTitlePrefix("Champion ", enabled: true), Is.EqualTo(""));
        Assert.That(StreamerMode.NameTagGuild("MyGuild", enabled: true), Is.EqualTo(""));

        Assert.That(StreamerMode.ChatSender("HeroName", isSelf: true, enabled: true), Is.EqualTo(StreamerMode.NeutralSelfLabel));
        Assert.That(StreamerMode.ChatSender("OtherPlayer", isSelf: false, enabled: true), Is.EqualTo(StreamerMode.NeutralPlayerLabel));

        // Whisper received (3) and sent (4) hidden
        Assert.That(StreamerMode.ChatText(3, "secret whisper", enabled: true), Is.EqualTo(StreamerMode.HiddenWhisperText));
        Assert.That(StreamerMode.ChatText(4, "secret reply", enabled: true), Is.EqualTo(StreamerMode.HiddenWhisperText));
        Assert.That(StreamerMode.WhisperNotifyText("secret whisper", enabled: true), Is.EqualTo(StreamerMode.HiddenWhisperText));

        // Guild chat (8), guild megaphone (0x12), guild notice (0x13), guild balloon (0x17) hidden
        Assert.That(StreamerMode.ChatText(8, "secret guild", enabled: true), Is.EqualTo(StreamerMode.HiddenGuildText));
        Assert.That(StreamerMode.ChatText(0x12, "guild mega", enabled: true), Is.EqualTo(StreamerMode.HiddenGuildText));
        Assert.That(StreamerMode.ChatText(0x13, "guild line", enabled: true), Is.EqualTo(StreamerMode.HiddenGuildText));
        Assert.That(StreamerMode.SuppressChatBalloon(8, enabled: true), Is.True);
        Assert.That(StreamerMode.SuppressChatBalloon(0x17, enabled: true), Is.True);

        // Normal (0) and Party (7) chat text remain readable so Party/HUD stay usable
        Assert.That(StreamerMode.ChatText(0, "hello world", enabled: true), Is.EqualTo("hello world"));
        Assert.That(StreamerMode.ChatText(7, "ready for boss", enabled: true), Is.EqualTo("ready for boss"));
        Assert.That(StreamerMode.SuppressChatBalloon(0, enabled: true), Is.False);
        Assert.That(StreamerMode.SuppressChatBalloon(7, enabled: true), Is.False);

        // Server / login / character select / alerts / screenshot paths
        Assert.That(StreamerMode.ServerAddress("play.example.com:20001", enabled: true), Is.EqualTo(StreamerMode.HiddenAddressLabel));
        Assert.That(StreamerMode.WorldName("NA East", enabled: true), Is.EqualTo(StreamerMode.HiddenServerLabel));
        Assert.That(StreamerMode.LoginSavedId("myaccount", enabled: true), Is.EqualTo(""));
        Assert.That(StreamerMode.LobbyCharacterName("MyMain", 0, enabled: true), Is.EqualTo("Player 1"));
        Assert.That(StreamerMode.AlertDetail("PrivateSender", enabled: true), Is.Null);
        Assert.That(StreamerMode.ScreenshotNoticePath("/home/alice/shots/20260101_000000_00.jpg", enabled: true), Is.EqualTo("20260101_000000_00.jpg"));

        // Club chat (0x14), private group chat, channel/guild/club/memo/reply helpers
        Assert.That(StreamerMode.ChatText(0x14, "club secret", enabled: true), Is.EqualTo(StreamerMode.HiddenClubChatText));
        Assert.That(StreamerMode.SuppressChatBalloon(0x14, enabled: true), Is.True);
        Assert.That(StreamerMode.GroupMessage("private group secret", enabled: true), Is.EqualTo(StreamerMode.HiddenGroupChatText));
        Assert.That(StreamerMode.ChannelLabel("Ch. 7", enabled: true), Is.EqualTo(StreamerMode.HiddenChannelLabel));
        Assert.That(StreamerMode.ChannelGroup("Tria Group", enabled: true), Is.EqualTo(""));
        Assert.That(StreamerMode.GuildName("TopSecretGuild", enabled: true), Is.EqualTo(StreamerMode.HiddenGuildLabel));
        Assert.That(StreamerMode.GuildNotice("Discord invite xyz", enabled: true), Is.EqualTo(StreamerMode.HiddenNoticeText));
        Assert.That(StreamerMode.ClubName("PrivateClub", enabled: true), Is.EqualTo(StreamerMode.HiddenClubLabel));
        Assert.That(StreamerMode.MemoOrAddress("123 Maple St", enabled: true), Is.EqualTo(""));
        Assert.That(StreamerMode.WhisperReplyTarget("SecretBuddy", enabled: true), Is.EqualTo(""));
    }

    [Test]
    public void ExperimentalOptionPageDefaultsStreamerModeOff()
    {
        Assert.That(ExperimentalOptionPage.DefaultOf("streamer_mode"), Is.False);
    }
}
