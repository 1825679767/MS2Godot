using Godot;

namespace Ms2Godot;

/// <summary>
/// Keeps a check scene (res://tests) out of the player's own settings. The settings, option and key files of the user folder are the
/// player's on a machine where the game is played, and every other check reads them too, so a check that saves needs a user folder of its
/// own (XDG_DATA_HOME, which tools/scenes/scenes.tsv gives it). Without one nothing is written, and the line in the log fails the scene
/// in run-all.sh. The release ships no check scene, so nothing is refused there.
/// </summary>
public static class CheckProfile
{
    /// <summary>What a refused write logs; tools/scenes/run-all.sh looks for it.</summary>
    public const string Refusal = "check profile: REFUSED";

    /// <summary>Whether this run is a check scene in the user folder it shares with the game.</summary>
    public static bool Shared { get; } = IsShared();

    static bool IsShared()
    {
#if MS2_TESTHOOKS
        if (OS.GetName() != "Linux" || !string.IsNullOrEmpty(OS.GetEnvironment("XDG_DATA_HOME"))) return false;
        return Array.Exists(OS.GetCmdlineArgs(), IsCheck) || IsCheck(OS.GetEnvironment("MS2_CHECK_SCENE"));
#else
        return false;
#endif
    }

    static bool IsCheck(string scene) => scene.EndsWith(".tscn", StringComparison.Ordinal)
        && (scene.StartsWith("res://tests/", StringComparison.Ordinal) || scene.StartsWith("tests/", StringComparison.Ordinal));

    /// <summary>Whether a file must not be written or deleted by this run: a check scene's in the shared user folder.
    /// <paramref name="quiet"/> for what the game writes by itself at a start, which no check asked for.</summary>
    public static bool Refuses(string path, bool quiet = false)
    {
        if (!Shared || path == null) return false;
        string root = System.IO.Path.GetFullPath(OS.GetUserDataDir()) + System.IO.Path.DirectorySeparatorChar;
        string full = System.IO.Path.GetFullPath(path.StartsWith("user://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : path);
        if (!full.StartsWith(root, StringComparison.Ordinal)) return false;
        if (!quiet) GD.Print($"{Refusal} to write the shared {full[root.Length..]}: this check needs a user folder of its own (XDG_DATA_HOME)");
        return true;
    }
}
