using System;
using System.Collections.Generic;

namespace Ms2.Formats.World;

/// <summary>
/// The status lines of the setup and of the start (the per-install build, the graphics of the first field). The code that works
/// names its step in English (<see cref="GameStrings.OwnFlashText"/>, the keys starting <see cref="Prefix"/>); what the player reads
/// is the same line in the language of the client's files.
/// </summary>
public static class SetupTexts
{
    public const string Prefix = "$s_ms2godot_setup_";

    static readonly Dictionary<string, string> keyOf = Keys();

    static Dictionary<string, string> Keys()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, text) in GameStrings.OwnFlashText)
            if (key.StartsWith(Prefix, StringComparison.Ordinal)) map[text] = key;
        return map;
    }

    /// <summary>The line <paramref name="english"/> in the language of <paramref name="table"/> (<see cref="GameStrings.FlashTable"/>;
    /// null: not read yet); as it is when no row has it.</summary>
    public static string Shown(string english, IReadOnlyDictionary<string, string> table)
        => english != null && table != null && keyOf.TryGetValue(english, out string key) && table.TryGetValue(key, out string text) ? text : english;
}
