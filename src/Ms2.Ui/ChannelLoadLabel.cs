namespace Ms2.Ui;

/// <summary>
/// The channel load word in the in-game channel lists (minimap, system menu): server extension ChannelLoad
/// (docs/server-extensions.md). Only the dropdown label gets it (the system menu movie copies that one into its row label);
/// with no load for a channel the label stays the client's. The login server list's movie writes its rows from the ids alone.
/// The original client has no such word, so the text is this client's own.
/// </summary>
public static class ChannelLoadLabel
{
    public const string Quiet = "Quiet";
    public const string Normal = "Normal";
    public const string Busy = "Busy";

    /// <summary>The word for a load percent: quiet below 34, normal below 67, busy from 67.</summary>
    public static string Word(int percent) => percent < 34 ? Quiet : percent < 67 ? Normal : Busy;

    /// <summary>"{label} ({word})" when the channel has a load, else the label as it is.</summary>
    public static string Decorate(string label, int? percent) => percent is int p ? $"{label} ({Word(p)})" : label;
}

/// <summary>
/// The last channel load a server sent (Extension ChannelLoad), by channel. Empty until an answer comes, so the lists read as the
/// original client's on a server without the extension. Read and written on the game thread.
/// </summary>
public sealed class ChannelLoads
{
    IReadOnlyDictionary<int, int> percent = new Dictionary<int, int>();

    /// <summary>The channel's load percent, null when the last answer did not name it (or none came).</summary>
    public int? Percent(int channel) => percent.TryGetValue(channel, out int p) ? p : null;

    public bool IsEmpty => percent.Count == 0;

    public void Set(IReadOnlyDictionary<int, int> loads) => percent = loads ?? new Dictionary<int, int>();

    public void Clear() => percent = new Dictionary<int, int>();
}
