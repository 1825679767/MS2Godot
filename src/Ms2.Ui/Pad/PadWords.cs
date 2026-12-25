namespace Ms2.Ui.Pad;

/// <summary>The pad's own words, where the game has none.</summary>
public static class PadWords
{
    /// <summary>What the names of the texts begin with.</summary>
    public const string Key = "$s_ms2godot_pad_";

    static readonly Dictionary<string, string> keys = new();
    /// <summary>The key of a word's text, made once: the words are asked for with each step of the focus.</summary>
    public static string KeyOf(string name) => keys.TryGetValue(name, out var key) ? key : keys[name] = Key + name;
}
