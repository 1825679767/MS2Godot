using System;
using System.IO;

namespace Ms2.Formats.Options;

/// <summary>Where <see cref="NifXmlLookup.Resolve"/> found a nif.xml path.</summary>
public enum NifXmlSource
{
    None,
    Environment,
    LocalCfg,
    UserCfg,
    Submodule,
    Shipped,
    Downloaded,
}

/// <summary>
/// Lookup order for niftools nif.xml:
/// 1. MS2_NIFXML environment variable
/// 2. res://local.cfg [paths] nifxml
/// 3. user://settings.cfg [paths] nifxml
/// 4. Repo submodule next to the Godot project (../external/nifxml/nif.xml)
/// 5. Shipped copy next to the game executable (nifxml/nif.xml)
/// 6. Previously downloaded copy in the user data folder (user://nifxml/nif.xml)
/// </summary>
public static class NifXmlLookup
{
    /// <summary>Subfolder next to the game executable where release packages ship nif.xml and its LICENSE.</summary>
    public const string ShippedDirName = "nifxml";

    /// <summary>File name inside the submodule and shipped folder.</summary>
    public const string FileName = "nif.xml";

    /// <summary>Resolves nif.xml in the documented lookup order.</summary>
    public static (string Path, NifXmlSource Source) Resolve(
        string envPath,
        string localCfgPath,
        string userCfgPath,
        string projectDir,
        string executableDir,
        string downloadedPath,
        Func<string, bool> fileExists = null)
    {
        var exists = fileExists ?? File.Exists;
        if (!string.IsNullOrEmpty(envPath)) return (envPath, NifXmlSource.Environment);
        if (!string.IsNullOrEmpty(localCfgPath)) return (localCfgPath, NifXmlSource.LocalCfg);
        if (!string.IsNullOrEmpty(userCfgPath)) return (userCfgPath, NifXmlSource.UserCfg);
        var sub = SubmodulePath(projectDir, exists);
        if (sub != null) return (sub, NifXmlSource.Submodule);
        var shipped = ShippedPath(executableDir, exists);
        if (shipped != null) return (shipped, NifXmlSource.Shipped);
        if (!string.IsNullOrEmpty(downloadedPath) && exists(downloadedPath)) return (downloadedPath, NifXmlSource.Downloaded);
        return (null, NifXmlSource.None);
    }

    /// <summary>external/nifxml/nif.xml next to <paramref name="projectDir"/>, or null when absent.</summary>
    public static string SubmodulePath(string projectDir, Func<string, bool> fileExists = null)
    {
        if (string.IsNullOrEmpty(projectDir)) return null;
        var exists = fileExists ?? File.Exists;
        var f = Path.GetFullPath(Path.Combine(projectDir, "..", "external", ShippedDirName, FileName));
        return exists(f) ? f : null;
    }

    /// <summary>nifxml/nif.xml next to <paramref name="executableDir"/> (release packages), or null when absent.</summary>
    public static string ShippedPath(string executableDir, Func<string, bool> fileExists = null)
    {
        if (string.IsNullOrEmpty(executableDir)) return null;
        var exists = fileExists ?? File.Exists;
        var f = Path.GetFullPath(Path.Combine(executableDir, ShippedDirName, FileName));
        return exists(f) ? f : null;
    }

    /// <summary>The submodule or shipped copy when either exists, else null.</summary>
    public static string BundledPath(string projectDir, string executableDir, Func<string, bool> fileExists = null) =>
        SubmodulePath(projectDir, fileExists) ?? ShippedPath(executableDir, fileExists);
}
