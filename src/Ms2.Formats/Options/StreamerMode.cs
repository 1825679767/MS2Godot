using System.IO;

namespace Ms2.Formats.Options;

/// <summary>
/// Shared redaction rules for Streamer mode (intentional privacy extension over the original client; off by default).
/// When enabled, masks player names, channels, private/guild/club/group chat, guild/club names and notices, server
/// addresses/world names, and local paths across all HUD and lobby surfaces while keeping party/HUD usable and showing
/// a corner mark.
/// </summary>
public static class StreamerMode
{
    public const string NeutralSelfLabel = "You";
    public const string NeutralPlayerLabel = "Player";
    public const string HiddenWhisperText = "[Whisper hidden]";
    public const string HiddenGuildText = "[Guild chat hidden]";
    public const string HiddenClubChatText = "[Club chat hidden]";
    public const string HiddenGroupChatText = "[Group chat hidden]";
    public const string HiddenNoticeText = "[Hidden in Streamer Mode]";
    public const string HiddenServerLabel = "Hidden Server";
    public const string HiddenAddressLabel = "Hidden";
    public const string HiddenChannelLabel = "Ch. ?";
    public const string HiddenGuildLabel = "Guild";
    public const string HiddenClubLabel = "Club";
    public const string CornerBadgeText = "STREAMER MODE";

    /// <summary>Chat message types carrying whisper content (3 = received, 4 = sent; texttohtml.cpp:419).</summary>
    public static bool IsWhisperChatType(int chatType) => chatType is 3 or 4;

    /// <summary>Chat message types carrying guild chat content (8 = guild, 0x12 = guild megaphone, 0x13 = guild notice, 0x17 = guild balloon).</summary>
    public static bool IsGuildChatType(int chatType) => chatType is 8 or 0x12 or 0x13 or 0x17;

    /// <summary>Chat message type carrying private club chat (0x14 = club talk).</summary>
    public static bool IsClubChatType(int chatType) => chatType == 0x14;

    /// <summary>Unified player name redaction (name tags, chat senders, party/DPS/guild/club/community/trade/invite/profile).</summary>
    public static string PlayerName(string name, bool isSelf, bool enabled) =>
        !enabled ? (name ?? "") : (isSelf ? NeutralSelfLabel : NeutralPlayerLabel);

    /// <summary>Name tag display text for own or other player.</summary>
    public static string NameTagPlayer(string name, bool isSelf, bool enabled) =>
        PlayerName(name, isSelf, enabled);

    /// <summary>Name tag title prefix: omitted in streamer mode so identifying titles do not leak beside the neutral label.</summary>
    public static string NameTagTitlePrefix(string titlePrefix, bool enabled) =>
        enabled ? "" : (titlePrefix ?? "");

    /// <summary>Name tag guild line: hidden in streamer mode.</summary>
    public static string NameTagGuild(string guildName, bool enabled) =>
        enabled ? "" : (guildName ?? "");

    /// <summary>Guild name in windows/invites/championships: neutral label when non-empty in streamer mode.</summary>
    public static string GuildName(string guildName, bool enabled) =>
        !enabled ? (guildName ?? "") : (string.IsNullOrEmpty(guildName) ? "" : HiddenGuildLabel);

    /// <summary>Guild notice or private announcement: redacted in streamer mode.</summary>
    public static string GuildNotice(string notice, bool enabled) =>
        !enabled || string.IsNullOrEmpty(notice) ? (notice ?? "") : HiddenNoticeText;

    /// <summary>Club or private group chat name: neutral label when non-empty in streamer mode.</summary>
    public static string ClubName(string clubName, bool enabled) =>
        !enabled ? (clubName ?? "") : (string.IsNullOrEmpty(clubName) ? "" : HiddenClubLabel);

    /// <summary>Channel display label (minimap, system menu, party): masked to a neutral label in streamer mode.</summary>
    public static string ChannelLabel(string label, bool enabled) =>
        enabled ? HiddenChannelLabel : (label ?? "");

    /// <summary>Channel group prefix (minimap, system menu): omitted in streamer mode.</summary>
    public static string ChannelGroup(string groupName, bool enabled) =>
        enabled ? "" : (groupName ?? "");

    /// <summary>Personal memos, home addresses, and status messages: omitted in streamer mode.</summary>
    public static string MemoOrAddress(string text, bool enabled) =>
        enabled ? "" : (text ?? "");

    /// <summary>Chat sender display name: neutral label in streamer mode.</summary>
    public static string ChatSender(string name, bool isSelf, bool enabled) =>
        PlayerName(name, isSelf, enabled);

    /// <summary>Chat body text: masks whispers, guild chat, and club chat in streamer mode; other channels stay readable.</summary>
    public static string ChatText(int chatType, string text, bool enabled)
    {
        if (!enabled) return text ?? "";
        if (IsWhisperChatType(chatType)) return HiddenWhisperText;
        if (IsGuildChatType(chatType)) return HiddenGuildText;
        if (IsClubChatType(chatType)) return HiddenClubChatText;
        return text ?? "";
    }

    /// <summary>Private group messenger chat text: masked in streamer mode.</summary>
    public static string GroupMessage(string text, bool enabled) =>
        enabled ? HiddenGroupChatText : (text ?? "");

    /// <summary>Whisper/talk quick-reply prefill target: omitted in streamer mode so input bar does not reveal prior target.</summary>
    public static string WhisperReplyTarget(string target, bool enabled) =>
        enabled ? "" : (target ?? "");

    /// <summary>Whisper notify toast text: hidden in streamer mode.</summary>
    public static string WhisperNotifyText(string text, bool enabled) =>
        enabled ? HiddenWhisperText : (text ?? "");

    /// <summary>Overhead chat balloon suppression: suppresses guild and club chat balloons in streamer mode.</summary>
    public static bool SuppressChatBalloon(int chatType, bool enabled) =>
        enabled && (IsGuildChatType(chatType) || IsClubChatType(chatType));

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
