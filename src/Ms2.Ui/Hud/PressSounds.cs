namespace Ms2.Ui.Hud;

/// <summary>
/// The sound each part of a window drawn by the engine asks for when the left button goes down on it. A movie's parts are CLIK
/// Buttons, whose setState asks for button_click by itself (<see cref="UiSound"/>); a window without a movie has to name it.
/// Every part clicks unless it is named here as silent or with a sound of its own (<see cref="With"/>), so a part added later
/// is heard without a line of its own.
/// </summary>
public sealed class PressSounds
{
    readonly string[] sounds;
    readonly Dictionary<string, string> why = new();

    PressSounds(int parts) => Array.Fill(sounds = new string[parts], UiSound.ButtonClick);

    /// <summary>The sounds of a window whose parts are <typeparamref name="TPart"/> (0, 1, 2, ...), and the parts that have none with the reason.</summary>
    public static PressSounds Of<TPart>(params (TPart Part, string Why)[] silent) where TPart : struct, Enum
    {
        var s = new PressSounds(Enum.GetValues<TPart>().Length);
        foreach (var (part, reason) in silent)
        {
            s.sounds[Convert.ToInt32(part)] = null;
            s.why.Add(part.ToString(), reason);
        }
        return s;
    }

    /// <summary>These parts ask for a sound of their own instead of the click (a systemsound.xml key their movie names).</summary>
    public PressSounds With<TPart>(string sound, params TPart[] parts) where TPart : struct, Enum
    {
        foreach (var part in parts) sounds[Convert.ToInt32(part)] = sound;
        return this;
    }

    /// <summary>The sound of a part by its number, null for a silent one.</summary>
    public string this[int part] => sounds[part];

    /// <summary>Every sound the parts ask for, once each.</summary>
    public IEnumerable<string> Names => sounds.Where(s => s != null).Distinct();

    /// <summary>The silent parts by name, each with its reason.</summary>
    public IReadOnlyDictionary<string, string> Silent => why;
}
