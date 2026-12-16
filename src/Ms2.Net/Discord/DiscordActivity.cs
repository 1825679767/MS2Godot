namespace Ms2.Net.Discord;

/// <summary>High-level location state shown in Discord Rich Presence.</summary>
public enum DiscordPresenceKind
{
    Menus,
    Field,
    Dungeon,
}

/// <summary>
/// Inputs used to format a Discord Rich Presence activity. By construction, contains no character name,
/// guild name, account ID, or server address so none of those can ever be transmitted.
/// </summary>
public readonly record struct DiscordPresenceInput(
    DiscordPresenceKind Kind,
    int MapId = 0,
    int DungeonRoomId = 0,
    string MapName = null,
    string DungeonName = null,
    int Level = 0,
    string JobName = null,
    int PartySize = 0,
    int PartyMax = 0,
    bool HideMap = false,
    string LargeImage = DiscordPresenceFormatter.DefaultLargeImage)
{
    public bool SameAs(in DiscordPresenceInput other) =>
        Kind == other.Kind
        && MapId == other.MapId
        && DungeonRoomId == other.DungeonRoomId
        && Level == other.Level
        && PartySize == other.PartySize
        && PartyMax == other.PartyMax
        && HideMap == other.HideMap
        && string.Equals(MapName, other.MapName, StringComparison.Ordinal)
        && string.Equals(DungeonName, other.DungeonName, StringComparison.Ordinal)
        && string.Equals(JobName, other.JobName, StringComparison.Ordinal)
        && string.Equals(LargeImage, other.LargeImage, StringComparison.Ordinal);
}

/// <summary>Formatted activity payload ready for Discord IPC <c>SET_ACTIVITY</c>.</summary>
public sealed record DiscordActivity(
    string Details,
    string State,
    long StartUnixSeconds,
    int PartySize,
    int PartyMax,
    string PartyId,
    string LargeImage = null,
    string LargeText = null);

/// <summary>Formats <see cref="DiscordPresenceInput"/> into a <see cref="DiscordActivity"/>.</summary>
public static class DiscordPresenceFormatter
{
    public const int MaxTextLength = 128;
    public const string DungeonPartyId = "ms2-dungeon";
    public const string DefaultLargeImage = "logo";
    public const string DefaultLargeText = "MS2Godot";

    public static DiscordActivity Format(in DiscordPresenceInput input, long startUnixSeconds)
    {
        string largeImage = Clamp(FirstNonEmpty(input.LargeImage, null));
        string largeText = largeImage != null ? DefaultLargeText : null;

        switch (input.Kind)
        {
            case DiscordPresenceKind.Menus:
                return new DiscordActivity("In menus", null, startUnixSeconds, 0, 0, null, largeImage, largeText);

            case DiscordPresenceKind.Dungeon:
            {
                string name = FirstNonEmpty(input.DungeonName, input.MapName);
                string details = input.HideMap || name == null ? "In a dungeon" : $"In dungeon {name}";
                string state = FormatLevelJob(input.Level, input.JobName) ?? "In party";
                int size = Math.Max(1, input.PartySize);
                int max = Math.Max(size, input.PartyMax > 0 ? input.PartyMax : 4);
                return new DiscordActivity(Clamp(details), Clamp(state), startUnixSeconds, size, max, DungeonPartyId, largeImage, largeText);
            }

            case DiscordPresenceKind.Field:
            default:
            {
                string name = FirstNonEmpty(input.MapName, null);
                string details = input.HideMap || name == null ? "In game" : $"In {name}";
                string state = FormatLevelJob(input.Level, input.JobName);
                return new DiscordActivity(Clamp(details), Clamp(state), startUnixSeconds, 0, 0, null, largeImage, largeText);
            }
        }
    }

    public static string FormatLevelJob(int level, string jobName)
    {
        string job = FirstNonEmpty(jobName, null);
        if (level > 0 && job != null) return $"Lv. {level} {job}";
        if (level > 0) return $"Lv. {level}";
        return job;
    }

    static string FirstNonEmpty(string a, string b)
    {
        if (!string.IsNullOrWhiteSpace(a)) return a.Trim();
        if (!string.IsNullOrWhiteSpace(b)) return b.Trim();
        return null;
    }

    static string Clamp(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= MaxTextLength) return s;
        return s[..MaxTextLength];
    }
}
