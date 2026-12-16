using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Unit and game-data tests for opt-in accessibility text-to-speech (<see cref="TtsSpeaker"/>, <see cref="TalkTts"/>,
/// <see cref="TalkCinematicController.PageTextShown"/>, <see cref="MessengerBrowser.UserChatReceived"/>).
/// </summary>
public class TtsSpeakerTests
{
    public sealed record Spoken(string Text, string VoiceId, int Volume, float Pitch, float Rate, long Id, bool Interrupt);

    sealed class FakeBackend : ITtsBackend
    {
        public List<TtsVoice> VoiceList { get; } = new();
        public List<Spoken> Calls { get; } = new();
        public int Stops { get; private set; }
        public bool Available => VoiceList.Count > 0;
        public IReadOnlyList<TtsVoice> Voices => VoiceList;

        public void Speak(string text, string voiceId, int volume, float pitch, float rate, long utteranceId, bool interrupt) =>
            Calls.Add(new Spoken(text, voiceId, volume, pitch, rate, utteranceId, interrupt));

        public void Stop() => Stops++;
    }

    static FakeBackend BilingualBackend()
    {
        var b = new FakeBackend();
        b.VoiceList.Add(new TtsVoice("en-us-1", "English One", "en-US"));
        b.VoiceList.Add(new TtsVoice("en-gb-2", "English Two", "en-GB"));
        b.VoiceList.Add(new TtsVoice("ko-kr-1", "Korean One", "ko-KR"));
        return b;
    }

    [Test]
    public void OffByDefaultNeverSpeaks()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b);
        Assert.That(tts.Enabled, Is.False);
        Assert.That(tts.ReadNotices, Is.False);
        Assert.That(tts.ReadChat, Is.False);
        Assert.That(tts.SpeakTalkPage("Guide", "Welcome adventurer!", false), Is.False);
        Assert.That(tts.SpeakNotice("Maintenance in 5 minutes."), Is.False);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeWhisperIn, "Alice", "Hello"), Is.False);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeParty, "Bob", "Ready?"), Is.False);
        Assert.That(b.Calls, Is.Empty);
    }

    [Test]
    public void StripsMarkupAndReadsSpeakerPlusBody()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b) { Enabled = true, Rate = 1.25f };
        bool spoke = tts.SpeakTalkPage("<font color='#ffcc00'>Mint</font>",
            "<p>Welcome to <b>Tria</b>!<br/>Please visit the &lt;Hall&gt;\\nsoon.</p>", gameVoicePlaying: false);
        Assert.That(spoke, Is.True);
        Assert.That(b.Calls, Has.Count.EqualTo(1));
        Assert.That(b.Calls[0].Text, Is.EqualTo("Mint: Welcome to Tria! Please visit the <Hall> soon."));
        Assert.That(b.Calls[0].VoiceId, Is.EqualTo("en-us-1"));
        Assert.That(b.Calls[0].Rate, Is.EqualTo(1.25f));
        Assert.That(b.Calls[0].Interrupt, Is.True);
    }

    [Test]
    public void NeverReadsWhileGameNpcVoicePlays()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b) { Enabled = true };
        Assert.That(tts.SpeakTalkPage("Mint", "Hello there!", gameVoicePlaying: true), Is.False);
        Assert.That(b.Calls, Is.Empty);
    }

    [Test]
    public void PicksEnglishAndKoreanVoicesAndRespectsExplicitChoice()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b) { Enabled = true, VoiceId = TtsSpeaker.AutoVoice };
        // Korean greeting (Hangul syllables via \u escapes: an-nyeong-ha-se-yo)
        string ko = "\uC548\uB155\uD558\uC138\uC694";
        Assert.That(TtsSpeaker.DetectLanguage("Hello world"), Is.EqualTo("en"));
        Assert.That(TtsSpeaker.DetectLanguage(ko), Is.EqualTo("ko"));

        tts.SpeakTalkPage("NPC", "Hello world", false);
        tts.SpeakTalkPage("NPC", ko, false);
        Assert.That(b.Calls[0].VoiceId, Is.EqualTo("en-us-1"));
        Assert.That(b.Calls[1].VoiceId, Is.EqualTo("ko-kr-1"));

        // Explicit English voice choice is honored for English, while Korean text still picks a Korean voice
        tts.VoiceId = "en-gb-2";
        tts.SpeakTalkPage("NPC", "Good day", false);
        tts.SpeakTalkPage("NPC", ko, false);
        Assert.That(b.Calls[2].VoiceId, Is.EqualTo("en-gb-2"));
        Assert.That(b.Calls[3].VoiceId, Is.EqualTo("ko-kr-1"));
    }

    [Test]
    public void NoticesAndWhisperOrPartyChatAreOptInAndFiltered()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b) { Enabled = true };
        Assert.That(tts.SpeakNotice("Server notice"), Is.False);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeWhisperIn, "Alice", "Hey"), Is.False);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeParty, "Bob", "Pulling"), Is.False);

        tts.ReadNotices = true;
        tts.ReadChat = true;
        Assert.That(tts.SpeakNotice("<font color='#ff0000'>Boss</font> appeared!"), Is.True);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeWhisperIn, "Alice", "Hey there"), Is.True);
        Assert.That(tts.SpeakChat(TtsSpeaker.ChatTypeParty, "Bob", "Pulling now"), Is.True);
        // Plain local chat (0) and outgoing whisper (4) are ignored
        Assert.That(tts.SpeakChat(0, "Charlie", "Local chat"), Is.False);
        Assert.That(tts.SpeakChat(4, "Alice", "My reply"), Is.False);

        Assert.That(b.Calls.Select(c => (c.Text, c.Interrupt)), Is.EqualTo(new[]
        {
            ("Boss appeared!", false),
            ("Whisper Alice: Hey there", false),
            ("Party Bob: Pulling now", false),
        }));
    }

    [Test]
    public void MessengerBrowserRoutesWhispersAndPartyChatAndDropsBlocked()
    {
        var b = BilingualBackend();
        var tts = new TtsSpeaker(b) { Enabled = true, ReadChat = true };
        var browser = new MessengerBrowser(new UiModel(GameTables.Empty))
        {
            IsBlinded = name => name == "Spammer",
        };
        browser.UserChatReceived += (type, sender, text) => tts.SpeakChat(type, sender, text);

        browser.OnUserChat(new ChatMessage(1, 10, "Alice", false, 0, "Secret whisper", 3, false, 0, "", 0, 0, 0));
        browser.OnUserChat(new ChatMessage(2, 20, "Bob", false, 0, "Party up!", 7, false, 0, "", 0, 0, 0));
        browser.OnUserChat(new ChatMessage(3, 30, "Spammer", false, 0, "Blocked whisper", 3, false, 0, "", 0, 0, 0));
        browser.OnUserChat(new ChatMessage(4, 40, "Other", false, 0, "Local message", 0, false, 0, "", 0, 0, 0));

        Assert.That(b.Calls.Select(c => c.Text), Is.EqualTo(new[]
        {
            "Whisper Alice: Secret whisper",
            "Party Bob: Party up!",
        }));
    }

    [Test]
    public void UnavailableBackendReportsNotAvailableAndNeverSpeaks()
    {
        var b = new FakeBackend();
        var tts = new TtsSpeaker(b) { Enabled = true, ReadNotices = true, ReadChat = true };
        Assert.That(tts.Available, Is.False);
        Assert.That(tts.SpeakTalkPage("Mint", "Hi", false), Is.False);
        Assert.That(b.Calls, Is.Empty);
    }

    [Test]
    public void RateChoicesParseAndNormalize()
    {
        Assert.That(TtsSpeaker.ParseRate("1.5"), Is.EqualTo(1.5f));
        Assert.That(TtsSpeaker.ParseRate("invalid"), Is.EqualTo(1.0f));
        Assert.That(TtsSpeaker.ParseRate("99"), Is.EqualTo(2.5f));
        Assert.That(TtsSpeaker.NormalizeRateChoice("1.24"), Is.EqualTo("1.25"));
        Assert.That(TtsSpeaker.NormalizeRateChoice(""), Is.EqualTo("1.0"));
    }
}

/// <summary>Game-data integration test for <see cref="TalkTts"/> with <see cref="TalkCinematicController"/> and
/// <see cref="TalkVoice"/> on both KMS and GMS2 packs: reads an unvoiced NPC talk page with speaker + stripped text,
/// suppresses TTS on a voiced page (no double voice), and stops on next page and close.</summary>
[DataFixture]
public class TtsTalkDataTests
{
    sealed class FakeBackend : ITtsBackend
    {
        public List<TtsVoice> VoiceList { get; } = new()
        {
            new("en-1", "English", "en-US"),
            new("ko-1", "Korean", "ko-KR"),
        };
        public List<(string Text, string VoiceId, float Rate, bool Interrupt)> Calls { get; } = new();
        public int Stops { get; private set; }
        public bool Available => VoiceList.Count > 0;
        public IReadOnlyList<TtsVoice> Voices => VoiceList;
        public void Speak(string text, string voiceId, int volume, float pitch, float rate, long utteranceId, bool interrupt) =>
            Calls.Add((text, voiceId, rate, interrupt));
        public void Stop() => Stops++;
    }

    [Test]
    [GameData]
    public void TalkDialogReadsUnvoicedPageSkipsVoicedPageAndStopsOnNextAndClose()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var movies = TestData.Movies(packs);
        string lang = packs.Exists("Xml", "string/en/korflash.xml") ? "en" : "kr";
        var scripts = NpcScriptTable.Load(packs, lang);
        var tables = GameTables.Shared(packs, lang);

        // Pick a real NPC talk content without a voice and one with a voice from the data set
        NpcScriptTable.Npc unvoicedNpc = null;
        NpcScriptTable.Content unvoiced = null;
        NpcScriptTable.Content voiced = null;
        foreach (var npc in scripts.AllNpcs())
        {
            foreach (var s in npc.Scripts)
                foreach (var c in s.Contents)
                {
                    if (unvoiced == null && string.IsNullOrEmpty(c.VoiceId) && TtsSpeaker.PlainText(c.Text).Length > 0)
                    { unvoicedNpc = npc; unvoiced = c; }
                    if (voiced == null && !string.IsNullOrEmpty(c.VoiceId) && TtsSpeaker.PlainText(c.Text).Length > 0)
                        voiced = c;
                    if (unvoiced != null && voiced != null) break;
                }
            if (unvoiced != null && voiced != null) break;
        }
        Assert.That(unvoiced, Is.Not.Null, "data set has an unvoiced talk page");
        Assert.That(voiced, Is.Not.Null, "data set has a voiced talk page");

        var backend = new FakeBackend();
        var speaker = new TtsSpeaker(backend) { Enabled = true, Rate = 1.25f };
        int voiceHandle = 0;

        var ctrl = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = unvoicedNpc.Id,
            Content = TalkCinematicController.TalkContent.Of(unvoiced, s => scripts.Resolve(s, "Hero")),
            ButtonSet = 4,
            NpcName = id => scripts.NpcDisplayName(id),
            NpcIllust = _ => "",
            FileExists = _ => false,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 1.43,
        };
        var talkVoice = new TalkVoice(ctrl, v => string.IsNullOrEmpty(v) ? 0 : ++voiceHandle, _ => { });
        var talkTts = new TalkTts(ctrl, speaker, () => talkVoice.Count > 0);
        ctrl.SendNext += _ => { };
        ctrl.SendEnd += () => { };

        var (_, player) = movies.Open(ctrl.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1837; player.StageH = 1034;
        var host = new UiHost(player, ctrl, new UiModel(tables));
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 60 && !ctrl.IsLoaded; i++) player.Tick();
        Assert.That(ctrl.IsLoaded, Is.True);

        // Page 1 (unvoiced): TTS spoke speaker + stripped body in the script's language
        Assert.That(backend.Calls, Has.Count.EqualTo(1), "unvoiced talk page is read aloud");
        string expectedBody = TtsSpeaker.PlainText(ctrl.Content.Script);
        string expectedSpeaker = TtsSpeaker.PlainText(scripts.NpcDisplayName(unvoicedNpc.Id));
        string expectedText = expectedSpeaker.Length > 0 ? $"{expectedSpeaker}: {expectedBody}" : expectedBody;
        Assert.That(backend.Calls[0].Text, Is.EqualTo(expectedText));
        Assert.That(backend.Calls[0].VoiceId, Is.EqualTo(TtsSpeaker.DetectLanguage(expectedText) == "ko" ? "ko-1" : "en-1"));
        Assert.That(backend.Calls[0].Rate, Is.EqualTo(1.25f));
        Assert.That(backend.Calls[0].Interrupt, Is.True);

        // Complete typing, advance to page 2 (voiced): previous speech stopped, no double voice on voiced page
        ctrl.OnCallback("OnTalkComplete", Array.Empty<object>());
        int stopsBeforeNext = backend.Stops;
        ctrl.OnServerPage(TalkCinematicController.TalkContent.Of(voiced, s => scripts.Resolve(s, "Hero")), 3);
        Assert.That(talkVoice.Count, Is.EqualTo(1), "game NPC voice started for voiced page");
        Assert.That(backend.Stops, Is.GreaterThan(stopsBeforeNext), "previous TTS stopped on next page");
        Assert.That(backend.Calls, Has.Count.EqualTo(1), "no TTS call while game NPC voice plays");

        // Close stops speech cleanly
        int stopsBeforeClose = backend.Stops;
        ctrl.EndTalk();
        Assert.That(backend.Stops, Is.GreaterThan(stopsBeforeClose), "TTS stopped on talk close");
        talkTts.Stop();
    }
}
