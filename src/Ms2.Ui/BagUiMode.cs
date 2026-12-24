namespace Ms2.Ui;

/// <summary>Who draws the windows this client has a drawing of its own for: the bag, the character window, the skill book, the
/// shop, the storage, the quest journal, the npc talk, the chat, the item tooltips, the minimap, the own buffs and the target bar
/// (ours; the original client has the movies only). One choice for all of them; the names are from when the bag was the only one.</summary>
public enum BagUiMode
{
    /// <summary>Drawn without their movies: the default.</summary>
    Native,
    /// <summary>The original movies, run as every other window (the option "Original windows").</summary>
    Classic,
}

/// <summary>
/// Reads <see cref="BagUiMode"/>: the launch argument <c>--window-ui=native|classic</c> (or <c>--bag-ui=</c>, its first name), else the
/// settings key <c>[ui] bag_mode</c>, else native. The game asks at each open, so a change counts from the next one.
/// </summary>
public static class BagUi
{
    public const string Section = "ui", Key = "bag_mode", Argument = "--window-ui=", BagArgument = "--bag-ui=";

    /// <summary>The text after the argument's = when <paramref name="arg"/> is one of the two, else null.</summary>
    public static string Value(string arg)
    {
        foreach (var name in new[] { Argument, BagArgument })
            if (arg != null && arg.StartsWith(name, System.StringComparison.OrdinalIgnoreCase)) return arg[name.Length..];
        return null;
    }

    /// <summary>The mode for these launch arguments and this settings text. The last argument that names a mode wins over the
    /// setting; a value that names none is passed over, whichever of the two it stands in.</summary>
    public static BagUiMode Mode(System.Collections.Generic.IEnumerable<string> args, string setting)
    {
        return Asked(args) ?? Parse(setting) ?? BagUiMode.Native;
    }

    /// <summary>The mode the launch arguments name (the last that names one), null when none does.</summary>
    public static BagUiMode? Asked(System.Collections.Generic.IEnumerable<string> args)
    {
        BagUiMode? asked = null;
        foreach (var a in args) asked = Parse(Value(a)) ?? asked;
        return asked;
    }

    /// <summary>The setting's text for a mode (what <see cref="Parse"/> reads).</summary>
    public static string Text(BagUiMode mode) => mode == BagUiMode.Classic ? "classic" : "native";

    /// <summary>The mode a text names, in any case; null for any other text (a number too).</summary>
    public static BagUiMode? Parse(string text) => text?.Trim().ToLowerInvariant() switch
    {
        "classic" => BagUiMode.Classic,
        "native" => BagUiMode.Native,
        _ => null,
    };
}
