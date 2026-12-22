using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot;

/// <summary>
/// Engine-side text-to-speech host (<see cref="TtsSpeaker"/> over Godot's <see cref="DisplayServer.TtsGetVoices"/>,
/// <see cref="DisplayServer.TtsSpeak"/> and <see cref="DisplayServer.TtsStop"/>: speech-dispatcher on Linux, SAPI on Windows).
/// Synced with <see cref="Settings"/>; opt-in and off by default. When no system voices exist, <see cref="Available"/> is false
/// and the Experimental options page greys the TTS rows with a reason.
/// </summary>
public static class GameTts
{
    public const string UnavailableReason = "No system text-to-speech voices found.";

    static TtsSpeaker speaker;
    static ITtsBackend backend;
    static Func<bool> gameVoiceGate;

    static ITtsBackend Backend => backend ??= CreateBackend();

    /// <summary>Registers the active NPC talk voice-playing check so system notices and chat never speak over a playing game voice line.</summary>
    public static void SetGameVoiceGate(Func<bool> isPlaying)
    {
        gameVoiceGate = isPlaying;
        if (speaker != null) speaker.IsGameVoicePlaying = isPlaying;
    }

    /// <summary>The shared <see cref="TtsSpeaker"/> synced with <see cref="Settings"/>.</summary>
    public static TtsSpeaker Speaker
    {
        get
        {
            if (speaker == null)
            {
                speaker = new TtsSpeaker(Backend) { IsGameVoicePlaying = gameVoiceGate };
                ApplySettings();
            }
            return speaker;
        }
    }

    /// <summary>Whether the host platform has at least one TTS voice (or a test hook backend is installed).</summary>
    public static bool Available => Speaker.Available;

    /// <summary>Dropdown options for the Experimental options voice selector.</summary>
    public static IReadOnlyList<(string Value, string Label)> VoiceChoices() => Speaker.VoiceChoices();

    /// <summary>Copies the current <see cref="Settings"/> TTS values into <see cref="Speaker"/>.</summary>
    public static void ApplySettings()
    {
        if (speaker == null) return;
        bool wasOn = speaker.Enabled;
        speaker.Enabled = Settings.Tts;
        speaker.ReadNotices = Settings.TtsNotices;
        speaker.ReadChat = Settings.TtsChat;
        speaker.VoiceId = Settings.TtsVoice;
        speaker.Rate = TtsSpeaker.ParseRate(Settings.TtsRate);
        speaker.IsGameVoicePlaying = gameVoiceGate;
        if (wasOn && !speaker.Enabled) speaker.Stop();
    }

    /// <summary>Attaches <see cref="TalkTts"/> lazily to a talk dialog controller: when <see cref="Settings.Tts"/> is off
    /// (default), never constructs <see cref="Speaker"/> or queries the platform TTS backend; when on, suppresses TTS while a
    /// game NPC voice line is playing for that page (<paramref name="hasGameVoice"/>).</summary>
    public static TalkTts BindTalk(TalkCinematicController talk, Func<bool> hasGameVoice) =>
        new(talk, () => Settings.Tts, () => Speaker, hasGameVoice);

    /// <summary>Reads a system notice aloud when TTS and system-notice reading are enabled (zero cost when off).</summary>
    public static void SpeakNotice(string text)
    {
        if (!Settings.Tts || !Settings.TtsNotices) return;
        Speaker.SpeakNotice(text);
    }

    /// <summary>Reads an incoming whisper or party chat line when TTS and chat reading are enabled (zero cost when off).</summary>
    public static void SpeakChat(int chatType, string sender, string text)
    {
        if (!Settings.Tts || !Settings.TtsChat) return;
        Speaker.SpeakChat(chatType, sender, text);
    }

    /// <summary>Speaks a screen-reader line through the system voice (used when no system screen reader is running).</summary>
    public static void SpeakUi(string text, bool interrupt) => Speaker.SpeakUi(text, interrupt);

    /// <summary>Stops any active speech (no-op when TTS was never started).</summary>
    public static void Stop() => speaker?.Stop();

#if MS2_TESTHOOKS
    /// <summary>Installs a custom backend for Godot scene checks (null restores the default backend).</summary>
    internal static void SetBackendForCheck(ITtsBackend custom)
    {
        backend = custom;
        speaker = null;
    }
#endif

    static ITtsBackend CreateBackend()
    {
        var real = new GodotTtsBackend();
#if MS2_TESTHOOKS
        if (TestHooks.Env(Hook.TTS_LOG) is { Length: > 0 } logPath)
            return new LoggingTtsBackend(real, logPath);
#endif
        return real;
    }

    sealed class GodotTtsBackend : ITtsBackend
    {
        const ulong RetryMs = 5000;   // a speech service that has not started yet lists no voice: asked again, but not at every line

        IReadOnlyList<TtsVoice> cached;
        ulong askAgainAt;

        public IReadOnlyList<TtsVoice> Voices
        {
            get
            {
                if (cached is { Count: > 0 }) return cached;
                ulong now = Time.GetTicksMsec();
                if (cached != null && now < askAgainAt) return cached;
                cached = ReadVoices();
                askAgainAt = now + RetryMs;
                return cached;
            }
        }
        public bool Available => Voices.Count > 0;

        static IReadOnlyList<TtsVoice> ReadVoices()
        {
            if (DisplayServer.GetName() == "headless") return Array.Empty<TtsVoice>();
            try
            {
                using var raw = (Godot.Collections.Array)DisplayServer.TtsGetVoices();   // perf-ok: queried at first TTS use, and every 5 s at most while there is no voice
                if (raw == null || raw.Count == 0) return Array.Empty<TtsVoice>();
                var list = new List<TtsVoice>(raw.Count);
                for (int i = 0; i < raw.Count; i++)
                {
                    using var v = raw[i];
                    if (v.VariantType != Variant.Type.Dictionary) continue;
                    using var d = v.AsGodotDictionary();
                    string id = ReadField(d, "id");
                    string name = ReadField(d, "name");
                    string lang = ReadField(d, "language");
                    if (!string.IsNullOrEmpty(id)) list.Add(new TtsVoice(id, name, lang));
                }
                return list;
            }
            catch (Exception e)
            {
                GD.PushWarning($"tts: TtsGetVoices failed: {e.Message}");
                return Array.Empty<TtsVoice>();
            }
        }

        static string ReadField(Godot.Collections.Dictionary d, string key)
        {
            using var k = Variant.From(key);
            if (!d.ContainsKey(k)) return "";
            using var val = d[k];
            return val.VariantType == Variant.Type.String ? val.AsString() : "";
        }

        public void Speak(string text, string voiceId, int volume, float pitch, float rate, long utteranceId, bool interrupt)
        {
            if (!Available) return;
            DisplayServer.TtsSpeak(text, voiceId, volume, pitch, rate, utteranceId, interrupt);
        }

        public void Stop()
        {
            if (!Available) return;
            DisplayServer.TtsStop();
        }
    }

#if MS2_TESTHOOKS
    /// <summary>Records every TTS call to a log file (and stdout) for automated checks when MS2_TTS_LOG is set. Uses
    /// synthetic English + Korean voices when the host has no system TTS daemon so talk-page reads can be verified in CI.</summary>
    sealed class LoggingTtsBackend : ITtsBackend
    {
        static readonly TtsVoice[] SyntheticVoices =
        {
            new("test-en", "Test English", "en-US"),
            new("test-ko", "Test Korean", "ko-KR"),
        };

        readonly ITtsBackend inner;
        readonly string path;
        readonly IReadOnlyList<TtsVoice> voices;

        public LoggingTtsBackend(ITtsBackend inner, string path)
        {
            this.inner = inner;
            this.path = path;
            voices = inner.Available ? inner.Voices : SyntheticVoices;
        }

        public bool Available => voices.Count > 0;
        public IReadOnlyList<TtsVoice> Voices => voices;

        public void Speak(string text, string voiceId, int volume, float pitch, float rate, long utteranceId, bool interrupt)
        {
            string line = FormattableString.Invariant($"SPEAK id={utteranceId} voice={voiceId} rate={rate:0.##} interrupt={interrupt} text={text}");
            Write(line);
            if (inner.Available) inner.Speak(text, voiceId, volume, pitch, rate, utteranceId, interrupt);
        }

        public void Stop()
        {
            Write("STOP");
            if (inner.Available) inner.Stop();
        }

        void Write(string line)
        {
            GD.Print("tts: " + line);
            try
            {
                if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } dir) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(path, line + "\n");
            }
            catch (Exception e) { GD.PushWarning($"tts log: {e.Message}"); }
        }
    }
#endif
}
