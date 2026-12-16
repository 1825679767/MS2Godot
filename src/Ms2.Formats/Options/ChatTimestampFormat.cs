using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Local-time prefix shown before chat and system lines in the chat window (off by default, matching the original
/// client; our own experimental QoL option in user://settings.cfg [chat] timestamps).
/// </summary>
public enum ChatTimestampMode
{
    Off = 0,
    HourMinute = 1,
    HourMinuteSecond = 2,
}

/// <summary>
/// Parses, serializes and formats <see cref="ChatTimestampMode"/> for user://settings.cfg and chat output.
/// </summary>
public static class ChatTimestampFormat
{
    /// <summary>Parses a [chat] timestamps value ("off", "hh:mm", "hh:mm:ss", and short aliases); unknown values fall back to Off.</summary>
    public static ChatTimestampMode Parse(string v, out bool known)
    {
        known = true;
        switch (v?.Trim().ToLowerInvariant())
        {
            case null or "" or "off" or "none" or "0" or "false": return ChatTimestampMode.Off;
            case "hh:mm" or "hm" or "1" or "true": return ChatTimestampMode.HourMinute;
            case "hh:mm:ss" or "hms" or "2": return ChatTimestampMode.HourMinuteSecond;
            default:
                known = false;
                return ChatTimestampMode.Off;
        }
    }

    /// <summary>The canonical config string written to user://settings.cfg [chat] timestamps.</summary>
    public static string Name(ChatTimestampMode mode) => mode switch
    {
        ChatTimestampMode.HourMinute => "hh:mm",
        ChatTimestampMode.HourMinuteSecond => "hh:mm:ss",
        _ => "off",
    };

    /// <summary>Formats the local timestamp prefix ("[HH:MM] " or "[HH:MM:SS] "), or "" when off.</summary>
    public static string FormatPrefix(DateTime localTime, ChatTimestampMode mode) => mode switch
    {
        ChatTimestampMode.HourMinute => localTime.ToString("[HH:mm] ", CultureInfo.InvariantCulture),
        ChatTimestampMode.HourMinuteSecond => localTime.ToString("[HH:mm:ss] ", CultureInfo.InvariantCulture),
        _ => "",
    };
}
