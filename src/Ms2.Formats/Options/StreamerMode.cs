using System.IO;

namespace Ms2.Formats.Options;

/// <summary>
/// Pure redaction rules for Streamer mode (intentional privacy extension over the original client; off by default).
/// When enabled, hides on screen: own and other player names (name tags and chat sender names shown as a neutral
/// label), whisper text, guild chat text, and server address/world name on the launcher, login, server list and
/// character select screens, while keeping party/HUD usable and showing a corner mark.
/// </summary>
public static class StreamerMode
{
    public const string NeutralSelfLabel = "You";
    public const string NeutralPlayerLabel = "Player";
    public const string HiddenWhisperText = "[Whisper hidden]";
    public const string HiddenGuildText = "[Guild chat hidden]";
    public const string HiddenServerLabel = "Hidden Server";
    public const string HiddenAddressLabel = "Hidden";
    public const string CornerBadgeText = "STREAMER MODE";

    /// <summary>Chat message types carrying whisper content (3 = received, 4 = sent; texttohtml.cpp:419).</summary>
    public static bool IsWhisperChatType(int chatType) => chatType is 3 or 4;

    /// <summary>Chat message types carrying guild chat content (8 = guild, 0x12 = guild megaphone, 0x13 = guild notice, 0x17 = guild balloon).</summary>
    public static bool IsGuildChatType(int chatType) => chatType is 8 or 0x12 or 0x13 or 0x17;

    /// <summary>Name tag display text for own or other player.</summary>
    public static string NameTagPlayer(string name, bool isSelf, bool enabled) =>
        !enabled ? (name ?? "") : (isSelf ? NeutralSelfLabel : NeutralPlayerLabel);

    /// <summary>Name tag title prefix: omitted in streamer mode so identifying titles do not leak beside the neutral label.</summary>
    public static string NameTagTitlePrefix(string titlePrefix, bool enabled) =>
        enabled ? "" : (titlePrefix ?? "");

    /// <summary>Name tag guild line: hidden in streamer mode.</summary>
    public static string NameTagGuild(string guildName, bool enabled) =>
        enabled ? "" : (guildName ?? "");

    /// <summary>Chat sender display name: neutral label in streamer mode.</summary>
    public static string ChatSender(string name, bool isSelf, bool enabled) =>
        !enabled ? (name ?? "") : (isSelf ? NeutralSelfLabel : NeutralPlayerLabel);

    /// <summary>Chat body text: masks whispers and guild chat in streamer mode; other channels stay readable.</summary>
    public static string ChatText(int chatType, string text, bool enabled)
    {
        if (!enabled) return text ?? "";
        if (IsWhisperChatType(chatType)) return HiddenWhisperText;
        if (IsGuildChatType(chatType)) return HiddenGuildText;
        return text ?? "";
    }

    /// <summary>Whisper notify toast text: hidden in streamer mode.</summary>
    public static string WhisperNotifyText(string text, bool enabled) =>
        enabled ? HiddenWhisperText : (text ?? "");

    /// <summary>Overhead chat balloon suppression: suppresses guild chat balloons in streamer mode.</summary>
    public static bool SuppressChatBalloon(int chatType, bool enabled) =>
        enabled && IsGuildChatType(chatType);

    /// <summary>Launcher server entry address (host:port): masked in streamer mode.</summary>
    public static string ServerAddress(string address, bool enabled) =>
        enabled ? HiddenAddressLabel : (address ?? "");

    /// <summary>World / server name on launcher, server list and character select screens: masked in streamer mode.</summary>
    public static string WorldName(string name, bool enabled) =>
        enabled ? HiddenServerLabel : (name ?? "");

    /// <summary>Saved login account ID prefill on the login dialog: omitted in streamer mode.</summary>
    public static string LoginSavedId(string savedId, bool enabled) =>
        enabled ? "" : (savedId ?? "");

    /// <summary>Character select list row name: neutral label in streamer mode while keeping internal CharSN intact.</summary>
    public static string LobbyCharacterName(string charName, int rowIndex, bool enabled) =>
        !enabled ? (charName ?? "") : $"{NeutralPlayerLabel} {rowIndex + 1}";

    /// <summary>Tab-out alert detail string: omitted in streamer mode so notifications do not leak player/guild names.</summary>
    public static string AlertDetail(string detail, bool enabled) =>
        enabled ? null : detail;

    /// <summary>Screenshot chat notice path: basename only in streamer mode so local OS paths/usernames do not leak.</summary>
    public static string ScreenshotNoticePath(string filePath, bool enabled) =>
        !enabled || string.IsNullOrEmpty(filePath) ? (filePath ?? "") : Path.GetFileName(filePath);
}
