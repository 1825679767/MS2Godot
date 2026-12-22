namespace Ms2.Ui;

/// <summary>Which inventory window the next open of the bag builds (ours; the original client has the one window).</summary>
public enum BagUiMode
{
    /// <summary>The bag movie as every other window runs it: the default.</summary>
    Classic,
    /// <summary>The same bag movie on the lighter open path.</summary>
    Direct,
    /// <summary>The bag as an own window without the movie.</summary>
    Native,
}

/// <summary>
/// Reads <see cref="BagUiMode"/>: the launch argument <c>--bag-ui=classic|direct|native</c>, else the settings key
/// <c>[ui] bag_mode</c>, else classic. The game asks again at each open of the bag, so a change needs no restart.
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
        return asked ?? Parse(setting) ?? BagUiMode.Classic;
    }

    /// <summary>The mode a text names, in any case; null for any other text (a number too).</summary>
    public static BagUiMode? Parse(string text) => text?.Trim().ToLowerInvariant() switch
    {
        "classic" => BagUiMode.Classic,
        "direct" => BagUiMode.Direct,
        "native" => BagUiMode.Native,
        _ => null,
    };
}
