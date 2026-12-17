using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/setup_nifxml.tscn) of <see cref="Settings.NifXml"/> lookup order and
/// <see cref="SetupScreen"/> with a shipped nif.xml present versus absent. Uses isolated temp folders and restores
/// environment variables on exit. Quits 0 when every check passes, else 1.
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

            var downloadedNif = WriteFile(Path.Combine(tmp, "old-user", "nifxml", "nif.xml"), ValidNif);
            var missingDownloaded = Path.Combine(tmp, "no-user", "nifxml", "nif.xml");

            // 1. Settings.NifXml lookup order (env > settings.cfg > submodule > shipped > downloaded > null)
            Settings.UseTestNifPaths = true;
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            Check(Settings.NifXml == null, "none present -> null, got " + Settings.NifXml);

            Settings.TestDownloadedNifXml = downloadedNif;
            Check(Settings.NifXml == downloadedNif, "downloaded fallback -> " + downloadedNif + ", got " + Settings.NifXml);

            Settings.TestExecutableDir = shippedExe;
            Check(Settings.ShippedNifXml == shippedNif, "ShippedNifXml -> " + shippedNif);
            Check(Settings.NifXml == shippedNif, "shipped beats downloaded -> " + shippedNif + ", got " + Settings.NifXml);
            Check(File.Exists(downloadedNif), "old downloaded copy must stay on disk");

            Settings.TestProjectDir = subProj;
            Check(Settings.NifXml == subNif, "submodule beats shipped -> " + subNif + ", got " + Settings.NifXml);

            var cfgNif = WriteFile(Path.Combine(tmp, "cfg", "nif.xml"), ValidNif);
            Settings.Save(null, cfgNif);
            Check(Settings.NifXml == cfgNif, "settings.cfg beats submodule/shipped -> " + cfgNif + ", got " + Settings.NifXml);

            var envNif = WriteFile(Path.Combine(tmp, "env", "nif.xml"), ValidNif);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", envNif);
            Check(Settings.NifXml == envNif, "MS2_NIFXML beats settings.cfg -> " + envNif + ", got " + Settings.NifXml);
            System.Environment.SetEnvironmentVariable("MS2_NIFXML", null);
            ClearUserSettings();

            // 2. SetupScreen with shipped copy present (no submodule): nif.xml row is hidden
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = shippedExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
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

            // 3. SetupScreen with submodule present (no shipped copy): nif.xml row is hidden
            Settings.TestProjectDir = subProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
            var sSub = MountSetup();
            Check(!HasButtonPrefix(sSub, "Download "), "submodule: Download button must be hidden");
            Check(!HasButton(sSub, "Choose local file..."), "submodule: Choose local file button must be hidden");
            Unmount(sSub);

            // 4. SetupScreen with shipped copy absent (and no submodule): fallback nif.xml row is shown
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = emptyExe;
            Settings.TestDownloadedNifXml = missingDownloaded;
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

            // 5. SetupScreen with shipped copy present, but settings.cfg points to a missing nif.xml override: show row
            Settings.TestProjectDir = emptyProj;
            Settings.TestExecutableDir = shippedExe;
            Settings.Save(null, Path.Combine(tmp, "deleted", "nif.xml"));
            var sBroken = MountSetup();
            Check(HasButton(sBroken, "Choose local file..."), "broken override: nif.xml row shown so player can fix it");
            Unmount(sBroken);

            GD.Print("setup_nifxml: OK (lookup order + setup screen shipped/submodule/absent/broken-override)");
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
