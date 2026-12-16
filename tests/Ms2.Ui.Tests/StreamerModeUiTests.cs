using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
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
}
