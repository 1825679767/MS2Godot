using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Accessibility;

/// <summary>One system text-to-speech voice reported by the engine (Godot <c>DisplayServer.TtsGetVoices()</c>).</summary>
public readonly record struct TtsVoice(string Id, string Name, string Language);

/// <summary>Platform text-to-speech output behind <see cref="TtsSpeaker"/> (Godot <c>DisplayServer.Tts*</c> in game code, a
/// recording fake in unit tests).</summary>
public interface ITtsBackend
{
    /// <summary>Whether the platform reported at least one usable voice.</summary>
    bool Available { get; }
    /// <summary>Available voices in platform order.</summary>
    IReadOnlyList<TtsVoice> Voices { get; }
    /// <summary>Speaks <paramref name="text"/> using <paramref name="voiceId"/> at <paramref name="rate"/> (1.0 = normal).</summary>
    void Speak(string text, string voiceId, int volume, float pitch, float rate, long utteranceId, bool interrupt);
    /// <summary>Stops the current utterance and clears queued utterances.</summary>
    void Stop();
}

/// <summary>
/// Opt-in text-to-speech for accessibility (deliberate addition not present in the original client): reads NPC dialogue
/// pages (<see cref="TalkCinematicController"/> speaker name + page text with Flash HTML markup stripped), and optionally
/// system notices and incoming whispers / party chat. Stops on page advance or close, never reads a talk page while an NPC
/// voice line from the game is already playing for that page, and picks an English or Korean voice matching the utterance's
/// script when one exists.
/// </summary>
public sealed class TtsSpeaker
{
    /// <summary>Value for automatic language-matched voice selection.</summary>
    public const string AutoVoice = "auto";
    /// <summary>Default speaking volume (Godot DisplayServer.TtsSpeak scale 0..100).</summary>
    public const int DefaultVolume = 50;
    /// <summary>Supported rate choices for the Experimental options dropdown.</summary>
    public static readonly (string Value, string Label)[] RateChoices =
    {
        ("0.75", "0.75x"),
        ("1.0", "1.0x (Normal)"),
        ("1.25", "1.25x"),
        ("1.5", "1.5x"),
        ("1.75", "1.75x"),
        ("2.0", "2.0x"),
    };

    /// <summary>ChatMessage.Type values spoken when <see cref="ReadChat"/> is on: incoming whisper (3, uimessenger.cpp:2865)
    /// and party chat (7, ChatHtml.Line case 7 / TalkKind.PartyChat).</summary>
    public const int ChatTypeWhisperIn = 3, ChatTypeParty = 7;

    readonly ITtsBackend backend;
    long nextUtteranceId;
    bool active;

    /// <summary>Optional callback checked before speaking notices or chat so they never speak over a playing game NPC voice line.</summary>
    public Func<bool> IsGameVoicePlaying;

    public TtsSpeaker(ITtsBackend backend)
    {
        this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public ITtsBackend Backend => backend;
    public bool Available => backend.Available;

    /// <summary>Master opt-in toggle (off by default).</summary>
    public bool Enabled { get; set; }
    /// <summary>Optionally read system notices when <see cref="Enabled"/> is on.</summary>
    public bool ReadNotices { get; set; }
    /// <summary>Optionally read incoming whispers and party chat when <see cref="Enabled"/> is on.</summary>
    public bool ReadChat { get; set; }
    /// <summary>Preferred voice id, or <see cref="AutoVoice"/> / empty to pick by text language.</summary>
    public string VoiceId { get; set; } = AutoVoice;
    /// <summary>Speaking rate multiplier (clamped to 0.5..2.5; 1.0 is normal).</summary>
    public float Rate
    {
        get => rate;
        set => rate = Math.Clamp(float.IsFinite(value) ? value : 1.0f, 0.5f, 2.5f);
    }
    float rate = 1.0f;

    /// <summary>Parses a stored rate string into a clamped speaking rate (1.0 when invalid).</summary>
    public static float ParseRate(string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && float.IsFinite(r)
            ? Math.Clamp(r, 0.5f, 2.5f) : 1.0f;

    /// <summary>Normalizes a stored rate string to the nearest preset choice value.</summary>
    public static string NormalizeRateChoice(string text)
    {
        float r = ParseRate(text);
        string best = "1.0";
        float bestDiff = float.MaxValue;
        for (int i = 0; i < RateChoices.Length; i++)
        {
            float c = ParseRate(RateChoices[i].Value);
            float d = MathF.Abs(c - r);
            if (d < bestDiff) { bestDiff = d; best = RateChoices[i].Value; }
        }
        return best;
    }

    /// <summary>Dropdown options for the voice selector: Auto first, then each available system voice.</summary>
    public IReadOnlyList<(string Value, string Label)> VoiceChoices()
    {
        var voices = backend.Voices;
        var list = new List<(string, string)>(1 + voices.Count) { (AutoVoice, "Auto (match language)") };
        for (int i = 0; i < voices.Count; i++)
        {
            var v = voices[i];
            if (string.IsNullOrEmpty(v.Id)) continue;
            string name = string.IsNullOrEmpty(v.Name) ? v.Id : v.Name;
            string label = string.IsNullOrEmpty(v.Language) ? name : $"{name} ({v.Language})";
            list.Add((v.Id, label));
        }
        return list;
    }

    /// <summary>Strips Flash HTML markup and literal \n escapes from <paramref name="raw"/> and collapses whitespace.</summary>
    public static string PlainText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string stripped = HtmlText.Parse(raw, true, '\n', literalNewLines: true).Text;
        var sb = new StringBuilder(stripped.Length);
        bool space = true;
        for (int i = 0; i < stripped.Length; i++)
        {
            char c = stripped[i];
            if (char.IsWhiteSpace(c))
            {
                if (!space) { sb.Append(' '); space = true; }
            }
            else
            {
                sb.Append(c);
                space = false;
            }
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    /// <summary>Detects whether <paramref name="text"/> is Korean ("ko"), Chinese ("zh") or English/other ("en"): Hangul code
    /// points (syllables U+AC00..U+D7A3 and Jamo U+1100..U+11FF, U+3130..U+318F) make it Korean, else an ideograph
    /// (U+3400..U+9FFF) makes it Chinese.</summary>
    public static string DetectLanguage(string text)
    {
        if (string.IsNullOrEmpty(text)) return "en";
        bool ideograph = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c >= '\u3400' && c <= '\u9FFF') ideograph = true;
            if ((c >= '\uAC00' && c <= '\uD7A3') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F'))
                return "ko";
        }
        return ideograph ? "zh" : "en";
    }

    static bool MatchesLanguage(string voiceLang, string targetLang)
    {
        if (string.IsNullOrEmpty(voiceLang) || string.IsNullOrEmpty(targetLang)) return false;
        if (voiceLang.Equals(targetLang, StringComparison.OrdinalIgnoreCase)) return true;
        return voiceLang.Length > targetLang.Length
            && voiceLang.StartsWith(targetLang, StringComparison.OrdinalIgnoreCase)
            && (voiceLang[targetLang.Length] == '-' || voiceLang[targetLang.Length] == '_');
    }

    /// <summary>Picks a voice id for <paramref name="text"/>: respects <paramref name="preferredVoiceId"/> when it matches
    /// the text's language (or when no voice for that language exists), otherwise selects a voice matching the text's
    /// language ("ko", "zh" or "en") when one exists, falling back to the first available voice.</summary>
    public static string PickVoice(IReadOnlyList<TtsVoice> voices, string preferredVoiceId, string text)
    {
        if (voices == null || voices.Count == 0) return "";
        string lang = DetectLanguage(text);
        bool hasPref = !string.IsNullOrEmpty(preferredVoiceId)
            && !preferredVoiceId.Equals(AutoVoice, StringComparison.OrdinalIgnoreCase);
        TtsVoice? pref = null;
        if (hasPref)
        {
            for (int i = 0; i < voices.Count; i++)
                if (voices[i].Id == preferredVoiceId) { pref = voices[i]; break; }
            if (pref is { } pv && MatchesLanguage(pv.Language, lang)) return pv.Id;
        }
        for (int i = 0; i < voices.Count; i++)
            if (MatchesLanguage(voices[i].Language, lang)) return voices[i].Id;
        if (pref is { } fallbackPref) return fallbackPref.Id;
        return voices[0].Id;
    }

    /// <summary>Reads an NPC dialogue page (speaker name + body text, markup stripped), interrupting any prior talk utterance.
    /// Stops any active prior utterance and returns false when a game NPC voice line is playing for that page (no double voice).
    /// Does nothing when disabled, unavailable, or empty.</summary>
    public bool SpeakTalkPage(string speaker, string rawScript, bool gameVoicePlaying)
    {
        if (gameVoicePlaying) { Stop(); return false; }
        if (!Enabled || !Available) return false;
        string body = PlainText(rawScript);
        if (body.Length == 0) return false;
        string who = PlainText(speaker);
        string utterance = who.Length > 0 ? $"{who}: {body}" : body;
        return SpeakInternal(utterance, interrupt: true);
    }

    /// <summary>Reads a system notice when <see cref="Enabled"/> and <see cref="ReadNotices"/> are on and no game NPC voice is playing.</summary>
    public bool SpeakNotice(string rawText)
    {
        if (!Enabled || !ReadNotices) return false;
        if (IsGameVoicePlaying?.Invoke() == true) return false;
        if (!Available) return false;
        string body = PlainText(rawText);
        if (body.Length == 0) return false;
        return SpeakInternal(body, interrupt: false);
    }

    /// <summary>Reads an incoming whisper (<see cref="ChatTypeWhisperIn"/>) or party chat line (<see cref="ChatTypeParty"/>)
    /// when <see cref="Enabled"/> and <see cref="ReadChat"/> are on and no game NPC voice is playing.</summary>
    public bool SpeakChat(int chatType, string sender, string rawText)
    {
        if (!Enabled || !ReadChat) return false;
        if (chatType != ChatTypeWhisperIn && chatType != ChatTypeParty) return false;
        if (IsGameVoicePlaying?.Invoke() == true) return false;
        if (!Available) return false;
        string body = PlainText(rawText);
        if (body.Length == 0) return false;
        string who = PlainText(sender);
        string prefix = chatType == ChatTypeWhisperIn ? "Whisper" : "Party";
        string utterance = who.Length > 0 ? $"{prefix} {who}: {body}" : $"{prefix}: {body}";
        return SpeakInternal(utterance, interrupt: false);
    }

    /// <summary>Reads a screen-reader line (the focused menu control). Independent of <see cref="Enabled"/>: the screen reader
    /// option is its own switch. A new line cuts off the last one when <paramref name="interrupt"/> is set.</summary>
    public bool SpeakUi(string text, bool interrupt)
    {
        if (string.IsNullOrEmpty(text) || !Available) return false;
        return SpeakInternal(text, interrupt);
    }

    /// <summary>Stops any active or queued speech started by this speaker; does nothing (and never queries the backend)
    /// when idle or when TTS has not spoken.</summary>
    public void Stop()
    {
        if (!active) return;
        active = false;
        if (Available) backend.Stop();
    }

    bool SpeakInternal(string utterance, bool interrupt)
    {
        string voice = PickVoice(backend.Voices, VoiceId, utterance);
        if (string.IsNullOrEmpty(voice)) return false;
        active = true;
        backend.Speak(utterance, voice, DefaultVolume, 1.0f, rate, ++nextUtteranceId, interrupt);
        return true;
    }
}

/// <summary>
/// Wires a <see cref="TalkCinematicController"/>'s dialogue pages to a <see cref="TtsSpeaker"/>: reads each shown or
/// modified page (speaker + text) when no game voice line is playing for that page, and stops reading when the player
/// advances, starts a new page, or closes the talk dialog.
/// </summary>
public sealed class TalkTts
{
    readonly TalkCinematicController talk;
    readonly Func<bool> isEnabled;
    readonly Func<TtsSpeaker> getSpeaker;
    readonly Func<bool> hasGameVoice;
    TtsSpeaker speaker;
    bool disposed;

    public TalkTts(TalkCinematicController talk, TtsSpeaker speaker, Func<bool> hasGameVoice)
        : this(talk, () => speaker.Enabled, () => speaker, hasGameVoice)
    {
        if (speaker == null) throw new ArgumentNullException(nameof(speaker));
        this.speaker = speaker;
    }

    /// <summary>Lazy binding: when <paramref name="isEnabled"/> is false (default), never constructs the speaker or touches
    /// the platform TTS backend while NPC talk dialogs open, advance, or close.</summary>
    public TalkTts(TalkCinematicController talk, Func<bool> isEnabled, Func<TtsSpeaker> getSpeaker, Func<bool> hasGameVoice)
    {
        this.talk = talk ?? throw new ArgumentNullException(nameof(talk));
        this.isEnabled = isEnabled ?? throw new ArgumentNullException(nameof(isEnabled));
        this.getSpeaker = getSpeaker ?? throw new ArgumentNullException(nameof(getSpeaker));
        this.hasGameVoice = hasGameVoice ?? (() => false);
        talk.SendNext += OnSendNext;
        talk.PageStarted += OnStop;
        talk.TalkReset += OnStop;
        talk.PageTextShown += OnPageTextShown;
    }

    void OnSendNext(int _) => speaker?.Stop();
    void OnStop() => speaker?.Stop();

    void OnPageTextShown(string who, string script)
    {
        bool voicePlaying = hasGameVoice();
        if (voicePlaying) { speaker?.Stop(); return; }
        if (!isEnabled()) return;
        speaker ??= getSpeaker();
        speaker.SpeakTalkPage(who, script, gameVoicePlaying: false);
    }

    /// <summary>Stops reading and detaches from the talk controller (e.g. on dialog teardown or field exit).</summary>
    public void Stop()
    {
        speaker?.Stop();
        if (disposed) return;
        disposed = true;
        talk.SendNext -= OnSendNext;
        talk.PageStarted -= OnStop;
        talk.TalkReset -= OnStop;
        talk.PageTextShown -= OnPageTextShown;
    }
}
