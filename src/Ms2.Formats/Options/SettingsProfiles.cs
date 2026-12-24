using System.Text;

namespace Ms2.Formats.Options;

/// <summary>What a settings profile holds of the settings: everything but what is no setting (the client's own state, such as
/// whether the first setup was done) and, unless the player ticked the keys, the keys kept in settings.cfg.</summary>
public sealed record ProfileParts(bool Keys)
{
    /// <summary>The section of settings.cfg with the client's own state.</summary>
    public const string StateSection = "client";
    /// <summary>In it: the newest version of the update notes the player has seen.</summary>
    public const string NewsSeenKey = "news_seen";

    /// <summary>Whether an entry of settings.cfg is not part of the profile: saving leaves it out, loading leaves it alone.</summary>
    public bool LeavesOut(string section, string key) =>
        section.Equals(StateSection, StringComparison.OrdinalIgnoreCase)
        || !Keys && section.Equals("photo_mode", StringComparison.OrdinalIgnoreCase) && key.StartsWith("key_", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A stored settings profile: its name, whether it holds keys, and its file.</summary>
public sealed record SettingsProfile(string Name, bool Keys, string Path);

/// <summary>
/// Named sets of settings (ours; the client has none), each a <see cref="SettingsArchive"/> zip in one folder: settings.cfg and
/// GameOption.xml, the keys only when ticked, never a character's window places and chat tabs. A name is the player's own text,
/// so the file is named by its escaped form; two names that differ only in case are one profile, as some systems could not
/// keep both files.
/// </summary>
public sealed class SettingsProfiles(string folder)
{
    public const int MaxNameLength = 16;
    /// <summary>As many as the window shows without scrolling.</summary>
    public const int MaxProfiles = 8;
    const string FilePrefix = "profile-", FileSuffix = ".zip";

    public const string NoName = "Enter a name first.";
    public const string Full = "Remove a profile first.";

    /// <summary>The name as it is kept: control characters out, white space at the ends off, cut to the length; empty when nothing
    /// is left. A cut never splits a character of two code units.</summary>
    public static string CleanName(string text)
    {
        var sb = new StringBuilder();
        foreach (var rune in (text ?? "").EnumerateRunes())
            if (!Rune.IsControl(rune) && rune != Rune.ReplacementChar) sb.Append(rune);
        string name = sb.ToString().Trim();
        if (name.Length <= MaxNameLength) return name;
        int end = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..end].TrimEnd();
    }

    public static string FileNameOf(string name) => FilePrefix + Uri.EscapeDataString(name) + FileSuffix;

    /// <summary>The stored profiles by name. A file that is none of ours or that cannot be loaded is not listed.</summary>
    public List<SettingsProfile> List()
    {
        var all = new List<SettingsProfile>();
        if (!Directory.Exists(folder)) return all;
        foreach (string path in Directory.GetFiles(folder, FilePrefix + "*" + FileSuffix, SearchOption.TopDirectoryOnly))
        {
            string file = Path.GetFileName(path);
            string name = Uri.UnescapeDataString(file[FilePrefix.Length..^FileSuffix.Length]);
            if (name.Length == 0 || CleanName(name) != name) continue;
            var summary = SettingsArchive.Inspect(path);
            if (summary.Valid) all.Add(new SettingsProfile(name, summary.KeybindCount > 0, path));
        }
        all.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return all;
    }

    /// <summary>The stored profile of a name, null when there is none.</summary>
    public SettingsProfile Find(string name)
    {
        foreach (var p in List()) if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p;
        return null;
    }

    /// <summary>Why a name cannot be saved now, null when it can. A name already there is written over.</summary>
    public string Refusal(string name)
    {
        if (CleanName(name).Length == 0) return NoName;
        return List().Count >= MaxProfiles && Find(CleanName(name)) == null ? Full : null;
    }

    /// <summary>Stores the settings under a name; one already there is replaced.</summary>
    public SettingsProfile Save(string name, string settingsCfgPath, string gameOptionXmlPath, string configRootPath, IReadOnlyList<KeyBindEntry> keys)
    {
        name = CleanName(name);
        if (Refusal(name) is { } why) throw new InvalidOperationException(why);
        var old = Find(name);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FileNameOf(name));
        bool withKeys = keys is { Count: > 0 };
        SettingsArchive.Export(path, new SettingsExportOptions(settingsCfgPath, gameOptionXmlPath, configRootPath, Keybinds: keys)
        { Profile = new ProfileParts(withKeys) });
        // the same name in another case has a file of its own where the system tells them apart
        if (old != null && !old.Name.Equals(name, StringComparison.Ordinal) && File.Exists(old.Path) && !SameFile(old.Path, path)) File.Delete(old.Path);
        return new SettingsProfile(name, withKeys, path);
    }

    // On a system without case the new file took the old one's place under the old name: the folder still lists one file.
    static bool SameFile(string a, string b)
    {
        int n = 0;
        foreach (string f in Directory.GetFiles(Path.GetDirectoryName(a)))
            if (f.Equals(a, StringComparison.OrdinalIgnoreCase) || f.Equals(b, StringComparison.OrdinalIgnoreCase)) n++;
        return n < 2;
    }

    /// <summary>Removes a profile; false when it was not there.</summary>
    public bool Remove(string name)
    {
        if (Find(name) is not { } p) return false;
        File.Delete(p.Path);
        return true;
    }
}
