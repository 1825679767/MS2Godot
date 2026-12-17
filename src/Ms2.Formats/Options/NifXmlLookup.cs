using System;
using System.IO;

namespace Ms2.Formats.Options;

/// <summary>Where <see cref="NifXmlLookup.Resolve(string, string, string, string, string, string, Func{string, bool}, Func{string, bool})"/> found a nif.xml path.</summary>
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
/// 1. MS2_NIFXML environment variable (explicit per-run override; returned as-is)
/// 2. res://local.cfg [paths] nifxml (explicit dev override; returned as-is)
/// 3. Valid repo submodule next to the Godot project (../external/nifxml/nif.xml)
/// 4. Valid shipped copy next to the game executable (nifxml/nif.xml)
/// 5. Valid user://settings.cfg [paths] nifxml
/// 6. Valid previously downloaded copy in the user data folder (user://nifxml/nif.xml)
/// 7. Fallback when nothing valid exists: invalid user://settings.cfg path if set, else existing downloaded copy
///    (so the setup screen surfaces the exact problem), else None.
/// </summary>
public static class NifXmlLookup
{
    /// <summary>Subfolder next to the game executable where release packages ship nif.xml and its LICENSE.</summary>
    public const string ShippedDirName = "nifxml";

    /// <summary>File name inside the submodule and shipped folder.</summary>
    public const string FileName = "nif.xml";

    /// <summary>True when <paramref name="path"/> exists on disk and starts with a niftools XML header.</summary>
    public static bool IsValidNifXml(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        try
        {
            using var r = new StreamReader(path);
            var head = new char[400];
            int n = r.Read(head, 0, head.Length);
            return new string(head, 0, n).Contains("<niftoolsxml", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Resolves nif.xml lazily in the documented lookup order so later config/filesystem probes are skipped once an earlier source matches.</summary>
    public static (string Path, NifXmlSource Source) Resolve(
        Func<string> getEnvPath,
        Func<string> getLocalCfgPath,
        Func<string> getUserCfgPath,
        Func<string> getProjectDir,
        Func<string> getExecutableDir,
        Func<string> getDownloadedPath,
        Func<string, bool> isValid = null,
        Func<string, bool> fileExists = null)
    {
        var valid = isValid ?? IsValidNifXml;
        var exists = fileExists ?? File.Exists;

        var envPath = getEnvPath?.Invoke();
        if (!string.IsNullOrEmpty(envPath)) return (envPath, NifXmlSource.Environment);

        var localCfgPath = getLocalCfgPath?.Invoke();
        if (!string.IsNullOrEmpty(localCfgPath)) return (localCfgPath, NifXmlSource.LocalCfg);

        var sub = SubmodulePath(getProjectDir?.Invoke(), valid);
        if (sub != null) return (sub, NifXmlSource.Submodule);

        var shipped = ShippedPath(getExecutableDir?.Invoke(), valid);
        if (shipped != null) return (shipped, NifXmlSource.Shipped);

        var userCfgPath = getUserCfgPath?.Invoke();
        if (!string.IsNullOrEmpty(userCfgPath) && valid(userCfgPath)) return (userCfgPath, NifXmlSource.UserCfg);

        var downloadedPath = getDownloadedPath?.Invoke();
        if (!string.IsNullOrEmpty(downloadedPath) && valid(downloadedPath)) return (downloadedPath, NifXmlSource.Downloaded);

        if (!string.IsNullOrEmpty(userCfgPath)) return (userCfgPath, NifXmlSource.UserCfg);
        if (!string.IsNullOrEmpty(downloadedPath) && exists(downloadedPath)) return (downloadedPath, NifXmlSource.Downloaded);
        return (null, NifXmlSource.None);
    }

    /// <summary>Resolves nif.xml in the documented lookup order.</summary>
    public static (string Path, NifXmlSource Source) Resolve(
        string envPath,
        string localCfgPath,
        string userCfgPath,
        string projectDir,
        string executableDir,
        string downloadedPath,
        Func<string, bool> isValid = null,
        Func<string, bool> fileExists = null) =>
        Resolve(
            () => envPath,
            () => localCfgPath,
            () => userCfgPath,
            () => projectDir,
            () => executableDir,
            () => downloadedPath,
            isValid,
            fileExists);

    /// <summary>Valid external/nifxml/nif.xml next to rooted <paramref name="projectDir"/>, or null when absent/invalid.</summary>
    public static string SubmodulePath(string projectDir, Func<string, bool> isValid = null)
    {
        if (string.IsNullOrEmpty(projectDir) || !Path.IsPathRooted(projectDir)) return null;
        var valid = isValid ?? IsValidNifXml;
        var f = Path.GetFullPath(Path.Combine(projectDir, "..", "external", ShippedDirName, FileName));
        return valid(f) ? f : null;
    }

    /// <summary>Valid nifxml/nif.xml next to rooted <paramref name="executableDir"/> (release packages), or null when absent/invalid.</summary>
    public static string ShippedPath(string executableDir, Func<string, bool> isValid = null)
    {
        if (string.IsNullOrEmpty(executableDir) || !Path.IsPathRooted(executableDir)) return null;
        var valid = isValid ?? IsValidNifXml;
        var f = Path.GetFullPath(Path.Combine(executableDir, ShippedDirName, FileName));
        return valid(f) ? f : null;
    }

    /// <summary>The valid submodule or shipped copy when either exists, else null.</summary>
    public static string BundledPath(string projectDir, string executableDir, Func<string, bool> isValid = null) =>
        SubmodulePath(projectDir, isValid) ?? ShippedPath(executableDir, isValid);
}
