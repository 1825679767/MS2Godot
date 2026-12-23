namespace Ms2.Ui;

/// <summary>
/// The line that says a channel change runs while no loading screen does (docs/server-extensions.md, SeamlessChannel): the client's
/// own line of that loading screen ($s_loading_movechannel_message), without its markup. Data without it gets this client's own words.
/// </summary>
public static class ChannelNotice
{
    public const string Own = "Changing the channel...";

    /// <param name="movies">The movies' string table (Flash), where the loading screen's movie reads the line; an unknown key comes back as null or as itself.</param>
    public static string Text(Func<string, string> movies)
    {
        const string Key = "$s_loading_movechannel_message";
        string text = Hud.ChatFileLogger.StripHtml(movies?.Invoke(Key));
        return text.Length == 0 || text == Key ? Own : text;
    }
}
