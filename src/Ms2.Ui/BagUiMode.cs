namespace Ms2.Ui;

/// <summary>Which inventory window the next open of the bag builds (ours; the original client has the one window).</summary>
public enum BagUiMode
{
    /// <summary>The bag as an own window without the movie: the default.</summary>
    Native,
    /// <summary>The original bag movie, run as every other window (the option "Original inventory window").</summary>
    Classic,
}

/// <summary>
/// Reads <see cref="BagUiMode"/>: the launch argument <c>--bag-ui=native|classic</c>, else the settings key
/// <c>[ui] bag_mode</c>, else native. The game asks at each open of the bag, so a change counts from the next open.
/// </summary>
public static class BagUi
{
    public const string Section = "ui", Key = "bag_mode", Argument = "--bag-ui=";

    /// <summary>The mode for these launch arguments and this settings text. The last argument that names a mode wins over the
    /// setting; a value that names none is passed over, whichever of the two it stands in.</summary>
    public static BagUiMode Mode(System.Collections.Generic.IEnumerable<string> args, string setting)
    {
        BagUiMode? asked = null;
        foreach (var a in args)
            if (a != null && a.StartsWith(Argument, System.StringComparison.OrdinalIgnoreCase)) asked = Parse(a[Argument.Length..]) ?? asked;
        return asked ?? Parse(setting) ?? BagUiMode.Native;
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
