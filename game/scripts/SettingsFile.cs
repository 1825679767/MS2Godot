using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The player's settings.cfg opened to change values in it: <see cref="Open"/>, <c>Config.SetValue</c>, <see cref="Save"/>.
/// Every writer of the file goes through here. The engine's ConfigFile stops at the first line it cannot read and gives
/// nothing after it, so a plain load, set and save of a damaged file kept only what stood before the damage; here the rest is
/// read entry by entry, the damaged file is copied beside it before it is replaced (<see cref="AtomicFile.KeepDamaged"/>), and
/// the write is whole or not at all (<see cref="AtomicFile"/>). A file that is there but cannot be read is never written over.
/// </summary>
public sealed class SettingsFile
{
    readonly string path;
    bool damaged, unread;

    public ConfigFile Config { get; } = new();

    SettingsFile(string path) => this.path = path;

    /// <summary>The file as it is on disk; a missing one is empty.</summary>
    public static SettingsFile Open(string path = Settings.UserConfig)
    {
        var f = new SettingsFile(ProjectSettings.GlobalizePath(path));
        if (!System.IO.File.Exists(f.path)) return f;
        try
        {
            var bytes = System.IO.File.ReadAllBytes(f.path);
            f.damaged = f.Config.Load(path) != Error.Ok || ConfigSalvage.HasNul(bytes) || HasBrokenSection(f.Config);
            if (f.damaged) Salvage(f.Config, bytes);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"settings: {path} cannot be read: {e.Message}");
            f.unread = true;
        }
        return f;
    }

    /// <summary>How many writes of files with settings failed since the start, this one's and <see cref="GameOptions"/>'.</summary>
    public static int FailedWrites { get; internal set; }

    /// <summary>Writes the values back. An error leaves the file on disk as it was. A check scene does not write the player's file
    /// (<see cref="CheckProfile"/>; <paramref name="quiet"/> for a write the game does by itself).</summary>
    public Error Save(bool quiet = false)
    {
        var err = Write(quiet);
        if (err != Error.Ok) FailedWrites++;
        return err;
    }

    Error Write(bool quiet)
    {
        if (unread) return Error.FileCantRead;
        if (CheckProfile.Refuses(path, quiet)) return Error.Unauthorized;
        try
        {
            if (damaged)
            {
                GD.PushWarning($"settings: {path} was damaged; the old file is kept as {AtomicFile.KeepDamaged(path)}");
                damaged = false;
            }
            AtomicFile.Write(path, Config.EncodeToText());
            return Error.Ok;
        }
        catch (UnauthorizedAccessException e)
        {
            GD.PushWarning("settings: " + e.Message);
            return Error.FileNoPermission;
        }
        catch (System.IO.IOException e)
        {
            GD.PushWarning("settings: " + e.Message);
            return Error.FileCantWrite;
        }
    }

    /// <summary>
    /// Loads <paramref name="path"/> into <paramref name="cfg"/> to read values from it; false when there is no file to read.
    /// The player's settings.cfg gives what can be read of it when it is damaged, so a start on a damaged file has the values
    /// the next save will keep; any other file (res://local.cfg) reads whole or not at all. Writes nothing.
    /// </summary>
    public static bool Read(ConfigFile cfg, string path)
    {
        var err = cfg.Load(path);
        if (path != Settings.UserConfig) return err == Error.Ok;
        if (err == Error.Ok && !HasBrokenSection(cfg)) return true;
        if (err == Error.FileNotFound) return false;
        try
        {
            Salvage(cfg, System.IO.File.ReadAllBytes(ProjectSettings.GlobalizePath(path)));
            return true;
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A section line that lost its closing bracket: the engine takes everything up to the next one as the section's
    /// name and reports no error, so the section's values stand under a name nobody asks for.</summary>
    static bool HasBrokenSection(ConfigFile cfg) => Array.Exists(cfg.GetSections(), IsBroken);

    static bool IsBroken(string section) => section.AsSpan().IndexOfAny('\n', '[') >= 0;

    /// <summary>Puts every entry that reads on its own into <paramref name="cfg"/>, over what the engine read before the damage.</summary>
    static void Salvage(ConfigFile cfg, byte[] bytes)
    {
        foreach (var section in cfg.GetSections())
            if (IsBroken(section)) cfg.EraseSection(section);
        using var one = new ConfigFile();
        ConfigSalvage.Read(ConfigSalvage.Text(bytes), (section, entry) =>
        {
            one.Clear();
            if (one.Parse(section.Length == 0 ? entry : $"[{section}]\n{entry}") != Error.Ok || !one.HasSection(section)) return false;
            foreach (var key in one.GetSectionKeys(section)) cfg.SetValue(section, key, one.GetValue(section, key));
            return true;
        });
    }
}
