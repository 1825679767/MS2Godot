using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/setup_nifxml.tscn) of <see cref="Settings.NifXml"/> lookup order, caching, and
/// <see cref="SetupScreen"/> with a shipped nif.xml present, absent, corrupt, or overridden. Uses isolated temp folders
/// and restores environment variables on exit. Quits 0 when every check passes, else 1.
/// </summary>
public partial class SetupNifXmlCheck : Node
{
    const string ValidNif = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<niftoolsxml version=\"0.9.10.0\"/>\n";

    public override void _Ready()
    {
        int rc = 0;
        var prevData = System.Environment.GetEnvironmentVariable("MS2_DATA");
        var prevNif = System.Environment.GetEnvironmentVariable("MS2_NIFXML");
        var tmp = Path.Combine(ProjectSettings.GlobalizePath("user://"), "setup-nifxml-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            System.Environment.SetEnvironmentVariable("MS2_DATA", null);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", null);
            ClearUserSettings();
            Settings.InvalidateNifXml();

            var fakeData = Path.Combine(tmp, "Data");
            Directory.CreateDirectory(Path.Combine(fakeData, "Resource", "Model"));
            File.WriteAllBytes(Path.Combine(fakeData, "Xml.m2d"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(fakeData, "Resource", "Model", "a.m2d"), new byte[] { 1 });

            var emptyProj = Path.Combine(tmp, "noproj", "game");
            Directory.CreateDirectory(emptyProj);
            var subProj = Path.Combine(tmp, "repo", "game");
            Directory.CreateDirectory(subProj);
            var subNif = WriteFile(Path.Combine(tmp, "repo", "external", "nifxml", "nif.xml"), ValidNif);

            var emptyExe = Path.Combine(tmp, "empty-exe");
            Directory.CreateDirectory(emptyExe);
            var shippedExe = Path.Combine(tmp, "release");
            var shippedNif = WriteFile(Path.Combine(shippedExe, "nifxml", "nif.xml"), ValidNif);
            var corruptExe = Path.Combine(tmp, "corrupt-release");
            WriteFile(Path.Combine(corruptExe, "nifxml", "nif.xml"), "");

            var downloadedNif = WriteFile(Path.Combine(tmp, "old-user", "nifxml", "nif.xml"), ValidNif);
            var corruptDownloaded = WriteFile(Path.Combine(tmp, "corrupt-user", "nifxml", "nif.xml"), "not xml");
            var missingDownloaded = Path.Combine(tmp, "no-user", "nifxml", "nif.xml");

            // 1. Settings.NifXml lookup order (env > local.cfg > valid submodule > valid shipped > valid settings.cfg > valid downloaded)
            Settings.UseTestNifPaths = true;
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Settings.InvalidateNifXml();
            Check(Settings.NifXml == null, "none present -> null, got " + Settings.NifXml);

            Settings.TestDownloadedNifXml = downloadedNif;
            Settings.InvalidateNifXml();
            Check(Settings.NifXml == downloadedNif, "downloaded fallback -> " + downloadedNif + ", got " + Settings.NifXml);

            var cfgNif = WriteFile(Path.Combine(tmp, "cfg", "nif.xml"), ValidNif);
            Settings.Save(null, cfgNif);
            Check(Settings.NifXml == cfgNif, "valid settings.cfg beats downloaded when no bundled copy -> " + cfgNif + ", got " + Settings.NifXml);

            // Valid shipped beats stale, corrupt, and old valid user://settings.cfg, and beats downloaded without deleting it
            Settings.TestExecutableDir = shippedExe;
            Settings.InvalidateNifXml();
            Check(Settings.ShippedNifXml == shippedNif, "ShippedNifXml -> " + shippedNif);
            Check(Settings.NifXml == shippedNif, "valid shipped beats old user://settings.cfg -> " + shippedNif + ", got " + Settings.NifXml);
            Check(File.Exists(downloadedNif), "old downloaded copy must stay on disk");

            var staleCfg = Path.Combine(tmp, "deleted", "nif.xml");
            Settings.Save(null, staleCfg);
            Check(Settings.NifXml == shippedNif, "valid shipped beats stale user://settings.cfg -> " + shippedNif + ", got " + Settings.NifXml);

            var corruptCfg = WriteFile(Path.Combine(tmp, "corrupt-cfg", "nif.xml"), "corrupt");
            Settings.Save(null, corruptCfg);
            Settings.TestDownloadedNifXml = corruptDownloaded;
            Settings.InvalidateNifXml();
            Check(Settings.NifXml == shippedNif, "valid shipped beats corrupt user:// paths -> " + shippedNif + ", got " + Settings.NifXml);

            // Valid submodule beats shipped
            Settings.TestProjectDir = subProj;
            Settings.InvalidateNifXml();
            Check(Settings.NifXml == subNif, "submodule beats shipped -> " + subNif + ", got " + Settings.NifXml);

            // MS2_NIFXML beats submodule and shipped
            var envNif = WriteFile(Path.Combine(tmp, "env", "nif.xml"), ValidNif);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", envNif);
            Settings.InvalidateNifXml();
            Check(Settings.NifXml == envNif, "MS2_NIFXML beats submodule/shipped -> " + envNif + ", got " + Settings.NifXml);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", null);
            ClearUserSettings();

            // 2. Caching: repeated Settings.NifXml reads do not re-run lookup/I/O; Save invalidates cache
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = shippedExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Settings.InvalidateNifXml();
            int loadsBefore = Settings.NifXmlLoads;
            for (int i = 0; i < 5; i++)
                Check(Settings.NifXml == shippedNif, "cached read " + i);
            Check(Settings.NifXmlLoads == loadsBefore + 1,
                $"Settings.NifXml must cache after first load (loads before={loadsBefore}, after={Settings.NifXmlLoads})");
            Settings.Save(fakeData, null);
            _ = Settings.NifXml;
            Check(Settings.NifXmlLoads == loadsBefore + 2,
                $"Settings.Save must invalidate NifXml cache (loads={Settings.NifXmlLoads})");
            ClearUserSettings();

            // 3. SetupScreen with shipped copy present (+ stale user://settings.cfg): nif.xml row is hidden
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = shippedExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Settings.Save(null, staleCfg);
            var sShipped = MountSetup();
            Check(HasButton(sShipped, "Choose folder..."), "shipped: Data folder button present");
            Check(!HasButtonPrefix(sShipped, "Download "), "shipped: Download button must be hidden");
            Check(!HasButton(sShipped, "Choose local file..."), "shipped: Choose local file button must be hidden");
            Check(!HasLabelContaining(sShipped, "nif.xml"), "shipped: nif.xml row text must be hidden");
            var startShipped = FindButton(sShipped, "Start");
            Check(startShipped != null && startShipped.Disabled, "shipped: Start disabled before Data folder chosen");
            var dirDialog = FindFirst<FileDialog>(sShipped);
            Check(dirDialog != null, "shipped: Data FileDialog present");
            dirDialog.EmitSignal(FileDialog.SignalName.DirSelected, fakeData);
            Check(!startShipped.Disabled, "shipped: Start enabled once valid Data folder is chosen");
            Unmount(sShipped);
            ClearUserSettings();

            // 4. SetupScreen with submodule present (no shipped copy): nif.xml row is hidden
            Settings.TestProjectDir = subProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Settings.InvalidateNifXml();
            var sSub = MountSetup();
            Check(!HasButtonPrefix(sSub, "Download "), "submodule: Download button must be hidden");
            Check(!HasButton(sSub, "Choose local file..."), "submodule: Choose local file button must be hidden");
            Unmount(sSub);

            // 5. SetupScreen with shipped copy absent (and no submodule): fallback nif.xml row is shown
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Settings.InvalidateNifXml();
            var sAbsent = MountSetup();
            Check(HasButton(sAbsent, "Choose folder..."), "absent: Data folder button present");
            Check(HasButtonPrefix(sAbsent, "Download "), "absent: Download button must be shown as fallback");
            Check(HasButton(sAbsent, "Choose local file..."), "absent: Choose local file button must be shown as fallback");
            var startAbsent = FindButton(sAbsent, "Start");
            var dialogs = FindAll<FileDialog>(sAbsent);
            Check(dialogs.Count == 2, "absent: expected 2 FileDialogs (Data + nif.xml), got " + dialogs.Count);
            dialogs[0].EmitSignal(FileDialog.SignalName.DirSelected, fakeData);
            Check(startAbsent.Disabled, "absent: Start stays disabled without nif.xml");
            dialogs[1].EmitSignal(FileDialog.SignalName.FileSelected, shippedNif);
            Check(!startAbsent.Disabled, "absent: Start enabled once both Data folder and nif.xml are chosen");
            Unmount(sAbsent);

            // 6. Corrupt shipped copy + valid user:// fallback: falls through to downloaded and still shows setup row
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = corruptExe;
            Settings.TestDownloadedNifXml = downloadedNif;
            Settings.InvalidateNifXml();
            Check(Settings.BundledNifXml == null, "corrupt shipped must not count as BundledNifXml");
            Check(Settings.NifXml == downloadedNif, "corrupt shipped falls through to valid downloaded copy");
            var sCorruptFallback = MountSetup();
            Check(HasButton(sCorruptFallback, "Choose local file..."), "corrupt shipped + valid downloaded: nif.xml row shown");
            Unmount(sCorruptFallback);

            // 7. Corrupt shipped copy + valid MS2_NIFXML override: row must NOT hide since bundled copy is corrupt
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", envNif);
            Settings.InvalidateNifXml();
            var sCorruptEnv = MountSetup();
            Check(HasButton(sCorruptEnv, "Choose local file..."), "corrupt shipped + valid MS2_NIFXML: nif.xml row shown");
            Unmount(sCorruptEnv);

            // 8. Valid shipped copy + invalid MS2_NIFXML env override: row shown so player sees the error
            Settings.TestExecutableDir = shippedExe;
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", Path.Combine(tmp, "missing-env", "nif.xml"));
            Settings.InvalidateNifXml();
            var sBadEnv = MountSetup();
            Check(HasButton(sBadEnv, "Choose local file..."), "invalid MS2_NIFXML: nif.xml row shown");
            Unmount(sBadEnv);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", null);

            // 9. Editor/source guard (MED #3): under the editor binary, ShippedNifXml does not probe the editor binary dir
            Settings.UseTestNifPaths = false;
            Settings.InvalidateNifXml();
            Check(Settings.ShippedNifXml == null, "editor binary must not probe ShippedNifXml");

            GD.Print("setup_nifxml: OK (validity lookup order + caching + setup screen shipped/submodule/absent/corrupt/env)");
        }
        catch (Exception e)
        {
            GD.Print("setup_nifxml: FAIL " + e);
            rc = 1;
        }
        finally
        {
            Settings.UseTestNifPaths = false;
            Settings.TestProjectDir = null;
            Settings.TestExecutableDir = null;
            Settings.TestDownloadedNifXml = null;
            Settings.InvalidateNifXml();
            ClearUserSettings();
            System.Environment.SetEnvironmentVariable("MS2_DATA", prevData);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", prevNif);
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
        GetTree().Quit(rc);
    }

    SetupScreen MountSetup()
    {
        var s = new SetupScreen();
        AddChild(s);
        return s;
    }

    static void Unmount(Node n)
    {
        n.GetParent()?.RemoveChild(n);
        n.Free();
    }

    static void ClearUserSettings()
    {
        var path = ProjectSettings.GlobalizePath(Settings.UserConfig);
        if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
    }

    static string WriteFile(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    static void Check(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("check failed: " + msg);
    }

    static List<T> FindAll<T>(Node root) where T : Node
    {
        var list = new List<T>();
        Walk(root, list);
        return list;
    }

    static void Walk<T>(Node n, List<T> list) where T : Node
    {
        if (n is T t) list.Add(t);
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) Walk(n.GetChild(i), list);
    }

    static T FindFirst<T>(Node root) where T : Node
    {
        var all = FindAll<T>(root);
        return all.Count > 0 ? all[0] : null;
    }

    static Button FindButton(Node root, string text)
    {
        foreach (var b in FindAll<Button>(root))
            if (b.Text == text) return b;
        return null;
    }

    static bool HasButton(Node root, string text) => FindButton(root, text) != null;

    static bool HasButtonPrefix(Node root, string prefix)
    {
        foreach (var b in FindAll<Button>(root))
            if (b.Text != null && b.Text.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    static bool HasLabelContaining(Node root, string needle)
    {
        foreach (var l in FindAll<Label>(root))
            if (l.Text != null && l.Text.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
