namespace Ms2.Formats.Options;

/// <summary>What an imported set of settings still waits for before all of it is in force.</summary>
[Flags]
public enum SettingsWait
{
    None = 0,
    /// <summary>A setting the field reads when it builds.</summary>
    NextMap = 1,
    /// <summary>The language: used from the next scene (login, character select, entering the game).</summary>
    NextScene = 2,
    /// <summary>A setting read once at the start of the game.</summary>
    Restart = 4,
    /// <summary>The keys of a character who is not in the game: used when it enters.</summary>
    NextEntry = 8,
}

/// <summary>
/// Finds which imported settings are not in force yet and says so. Ours: the client has no settings import; its options
/// dialog tells the player about a later change the same way (<see cref="ExperimentalOptionPage.OptionApplies"/>).
/// </summary>
public static class SettingsWaits
{
    /// <summary>The check-box rows of our own option pages that do not apply at once.</summary>
    public static IEnumerable<ExperimentalOptionPage.Option> LaterOptions =>
        ExperimentalOptionPage.Options.Where(o => o.Applies != ExperimentalOptionPage.OptionApplies.Now);

    /// <summary>The values of <see cref="LaterOptions"/> the game runs with.</summary>
    public static Dictionary<string, bool> Snapshot(Func<string, bool> value) =>
        LaterOptions.ToDictionary(o => o.Key, o => value(o.Key));

    /// <summary>What the changed <see cref="LaterOptions"/> wait for. <paramref name="usable"/>: the row is shown and the
    /// player may change it; any other row has no effect here, so nothing is said about it.</summary>
    public static SettingsWait OfOptions(IReadOnlyDictionary<string, bool> running, Func<string, bool> saved, Func<string, bool> usable)
    {
        var wait = SettingsWait.None;
        foreach (var o in LaterOptions)
        {
            if (!running.TryGetValue(o.Key, out bool now) || now == saved(o.Key) || !usable(o.Key)) continue;
            wait |= o.Applies == ExperimentalOptionPage.OptionApplies.Restart ? SettingsWait.Restart : SettingsWait.NextMap;
        }
        return wait;
    }

    /// <summary>What the player is told, one line each; empty when everything is in force.</summary>
    public static string Text(SettingsWait wait)
    {
        var lines = new List<string>();
        if ((wait & SettingsWait.NextMap) != 0) lines.Add(OptionText.Text("Some display settings apply on the next map."));
        if ((wait & SettingsWait.NextScene) != 0) lines.Add(OptionText.Text("The language changes at the next login or character select."));
        if ((wait & SettingsWait.NextEntry) != 0) lines.Add(OptionText.Text("The keys apply when the character enters the game."));
        if ((wait & SettingsWait.Restart) != 0) lines.Add(OptionText.Text("Restart the game to use all imported settings."));
        return string.Join("\n", lines);
    }
}
